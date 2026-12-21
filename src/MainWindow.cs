using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Shici
{
    internal sealed class MainWindow : Window
    {
        internal const string WindowTitle = "拾词 · AI 划词翻译";
        private readonly FrameworkElement view;
        private readonly Forms.NotifyIcon tray;
        private readonly Icon trayIcon;
        private HwndSource source;
        private IntPtr handle;
        private bool registered, busy, quitting, translating, settingsOpen;
        private string original = "";
        private string translated = "";
        private int generation;
        private readonly TranslationClient translator = new TranslationClient();
        private readonly SettingsStore settingsStore = new SettingsStore();
        private TranslatorSettings settings;
        private CancellationTokenSource translationCancellation;
        private string settingsNotice;
        private readonly WindowPreferencesStore windowStore = new WindowPreferencesStore();
        private readonly WindowPreferences windowPreferences;
        private readonly DispatcherTimer windowSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        private bool changingWindow, presentationReady;
        // Text actually sent to the model (after optional tidying); the bilingual view pairs against it.
        private string sentSource = "";
        private string sentTarget;
        private readonly Speaker speaker = new Speaker();
        private readonly DispatcherTimer selectionTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
        private readonly Dictionary<string, string> modelPhonetics = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private CancellationTokenSource phoneticCancellation;
        private int phoneticGeneration;
        private string phoneticWord, bilingualKey;
        private List<BilingualPair> bilingualPairs = new List<BilingualPair>();
        private bool bilingualAligned = true;
        private WordMarker marker;
        private T Find<T>(string name) where T : FrameworkElement { return (T)view.FindName(name); }

        internal MainWindow()
        {
            Title = WindowTitle;
            windowPreferences = windowStore.Load();
            ResizeMode = ResizeMode.CanResizeWithGrip;
            WindowStyle = WindowStyle.SingleBorderWindow;
            FontFamily = new System.Windows.Media.FontFamily("Microsoft YaHei UI");
            WindowStartupLocation = windowPreferences.Current.HasPosition ? WindowStartupLocation.Manual : WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(245, 247, 246));
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Shici.Main.xaml"))
                view = (FrameworkElement)XamlReader.Load(stream);
            Content = view;
            settings = settingsStore.Load(out settingsNotice);
            ApplyWindowLayout();
            Topmost = windowPreferences.AlwaysOnTop;
            Find<CheckBox>("PinWindow").IsChecked = windowPreferences.AlwaysOnTop;
            Find<CheckBox>("FixedPosition").IsChecked = windowPreferences.FixedPosition;
            trayIcon = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
            Icon = Imaging.CreateBitmapSourceFromHIcon(trayIcon.Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
            tray = new Forms.NotifyIcon { Icon = trayIcon, Text = "拾词 · Alt + E 翻译", Visible = true };
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("打开取词窗口", null, (s, e) => Dispatcher.Invoke(new Action(ShowTool)));
            menu.Items.Add("设置", null, (s, e) => Dispatcher.Invoke(new Action(OpenSettings)));
            menu.Items.Add("退出拾词", null, (s, e) => Dispatcher.Invoke(new Action(RequestExit)));
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += (s, e) => Dispatcher.Invoke(new Action(ShowTool));
            Find<Button>("HideButton").Click += (s, e) => HideTool();
            Find<Button>("ModeButton").Click += (s, e) => ToggleWindowMode();
            Find<Button>("CopyButton").Click += (s, e) => CopyDisplayed();
            Find<Button>("PasteButton").Click += (s, e) => PasteOriginal();
            Find<Button>("RetryHotkeyButton").Click += (s, e) => RegisterShortcut();
            Find<Button>("SettingsButton").Click += (s, e) => OpenSettings();
            Find<Button>("TranslateButton").Click += (s, e) => { if (translating) CancelTranslation(true); else StartTranslation(); };
            Find<RadioButton>("TranslationTab").Checked += (s, e) => RefreshText();
            Find<RadioButton>("BilingualTab").Checked += (s, e) => RefreshText();
            Find<RadioButton>("OriginalTab").Checked += (s, e) => RefreshText();
            Find<RadioButton>("PreviewTab").Checked += (s, e) => RefreshText();
            Find<Button>("SpeakButton").Click += (s, e) => ToggleSpeech();
            Find<Button>("SayWordButton").Click += (s, e) => { if (!string.IsNullOrEmpty(phoneticWord)) Speak(phoneticWord); };
            marker = new WordMarker(Find<Canvas>("WordMarks"), Find<Border>("HoverMark"), Find<Border>("ActiveMark"), Find<TextBox>("RawText"), Find<RichTextBox>("BilingualText"));
            Find<Button>("CloseWordButton").Click += (s, e) => HidePhonetic();
            Find<Border>("PhoneticBar").SizeChanged += (s, e) => UpdateCardPadding();
            Find<Border>("PhoneticBar").IsVisibleChanged += (s, e) => UpdateCardPadding();
            Find<TextBox>("RawText").SelectionChanged += (s, e) => ScheduleSelectionLookup();
            Find<RichTextBox>("BilingualText").SelectionChanged += (s, e) => ScheduleSelectionLookup();
            // A plain click (no drag selection) on an English word opens its card.
            Find<TextBox>("RawText").PreviewMouseLeftButtonUp += (s, e) => ClickWord(e, Find<TextBox>("RawText"));
            Find<RichTextBox>("BilingualText").PreviewMouseLeftButtonUp += (s, e) => ClickWord(e, Find<RichTextBox>("BilingualText"));
            selectionTimer.Tick += (s, e) => LookupSelection();
            speaker.SpeakingChanged += speaking =>
            {
                Find<TextBlock>("SpeakIcon").Text = speaking ? "" : "";
                Find<TextBlock>("SpeakLabel").Text = speaking ? "停止" : "朗读";
            };
            Find<CheckBox>("PinWindow").Checked += (s, e) => { Topmost = true; windowPreferences.AlwaysOnTop = true; SaveWindowPreferences(); };
            Find<CheckBox>("PinWindow").Unchecked += (s, e) => { Topmost = false; windowPreferences.AlwaysOnTop = false; SaveWindowPreferences(); };
            Find<CheckBox>("FixedPosition").Checked += (s, e) => { windowPreferences.FixedPosition = true; SaveWindowPreferences(); };
            Find<CheckBox>("FixedPosition").Unchecked += (s, e) => { windowPreferences.FixedPosition = false; SaveWindowPreferences(); };
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { CancelTranslation(true); speaker.Stop(); HideTool(); e.Handled = true; } };
            windowSaveTimer.Tick += (s, e) => SaveWindowPreferences();
            LocationChanged += (s, e) => ScheduleWindowSave();
            SizeChanged += (s, e) => ScheduleWindowSave();
            StateChanged += (s, e) => ScheduleWindowSave();
            ContentRendered += (s, e) =>
            {
                if (presentationReady) return;
                changingWindow = true;
                RestoreWindowPosition();
                if (windowPreferences.Current.Maximized) WindowState = WindowState.Maximized;
                changingWindow = false;
                presentationReady = true;
            };
            SourceInitialized += (s, e) =>
            {
                handle = new WindowInteropHelper(this).Handle;
                source = HwndSource.FromHwnd(handle);
                source.AddHook(WindowMessage);
                RegisterShortcut();
                if (settingsNotice != null) SetStatus(settingsNotice, true);
                else if (registered && !settings.Ready) SetStatus("先打开右上角「设置」填写 API Key；也可直接按 Alt + E 验证取词。", false);
            };
            Closing += OnClosing;
            Closed += (s, e) =>
            {
                windowSaveTimer.Stop(); selectionTimer.Stop();
                CancelPhonetic(); speaker.Dispose();
                if (registered) Native.UnregisterHotKey(handle, Native.HotkeyId);
                if (source != null) source.RemoveHook(WindowMessage);
                tray.Visible = false; tray.ContextMenuStrip.Dispose(); tray.Dispose(); trayIcon.Dispose();
                CancelTranslation(false); translator.Dispose();
                Application.Current.Shutdown();
            };
        }

        private void RegisterShortcut()
        {
            if (registered) Native.UnregisterHotKey(handle, Native.HotkeyId);
            registered = Native.RegisterHotKey(handle, Native.HotkeyId, Native.HotkeyModifiers, Native.HotkeyKey);
            Find<Button>("RetryHotkeyButton").Visibility = registered ? Visibility.Collapsed : Visibility.Visible;
            SetStatus(registered ? "准备好了  ·  在其他窗口选中文字，按 Alt + E" : "快捷键 Alt + E 被其他程序占用。释放后点击下方按钮重试。", !registered);
        }

        private IntPtr WindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == Native.WM_HOTKEY && wParam.ToInt32() == Native.HotkeyId)
            {
                handled = true;
                if (!busy && !quitting && !settingsOpen) BeginCapture();
            }
            else if (message == Native.WM_SHOWAPP) { handled = true; ShowTool(); }
            return IntPtr.Zero;
        }

        private async void BeginCapture()
        {
            IntPtr target = Native.GetForegroundWindow();
            if (target == IntPtr.Zero || Native.ProcessId(target) == (uint)Process.GetCurrentProcess().Id)
            {
                SetStatus("请先切换到 Chrome 或 Zotero，选中文字后再按快捷键。", true);
                return;
            }
            Native.Point cursor; Native.GetCursorPos(out cursor);
            Native.MaskAltMenu(target);
            CancelTranslation(false);
            speaker.Stop(); HidePhonetic(); sentSource = ""; sentTarget = null;
            Phonetics.Preload(); WordDictionary.Preload(); // Warm the offline dictionaries while the selection is being read.
            // Readers who chose the bilingual view stay in it; it lists the source paragraphs until the translation arrives.
            bool keepBilingual = Find<RadioButton>("BilingualTab").IsChecked == true;
            busy = true;
            Find<Button>("SettingsButton").IsEnabled = false;
            Find<Button>("CopyButton").IsEnabled = false;
            // Clear prior output immediately: a failed capture must not appear to have reused it.
            original = ""; translated = ""; RefreshText();
            Find<TextBlock>("SourceText").Text = "正在读取当前窗口的选区…";
            Find<TextBlock>("ClipboardText").Text = "";
            SetStatus("正在取词，请稍候…", false);
            tray.Text = "拾词 · 正在取词";
            try
            {
                var result = await CaptureEngine.Capture(target, cursor, handle, settings.CaptureMode);
                original = result.Success ? result.Text : "";
                if (!keepBilingual) Find<RadioButton>("OriginalTab").IsChecked = true;
                RefreshText();
                SetStatus(result.Success ? "已取得原文  ·  请与选中的内容核对" : result.Error ?? "未取得选中文字，请重新划选后再试。", !result.Success);
                Find<TextBlock>("SourceText").Text = result.Source + "  ·  " + result.Method + "  ·  取词 " + result.Milliseconds + " ms";
                Find<TextBlock>("ClipboardText").Text = result.ClipboardNote ?? "剪贴板未被本工具修改";
                if (!quitting)
                {
                    if (Native.GetForegroundWindow() == target) ShowNear(cursor);
                    else tray.ShowBalloonTip(2500, "拾词", result.Success ? "取词完成，双击托盘图标查看原文。" : "取词未完成，双击托盘图标查看原因。", Forms.ToolTipIcon.Info);
                }
            }
            catch (Exception ex)
            {
                original = ""; RefreshText();
                SetStatus("取词失败：" + ex.Message, true);
                if (!quitting && Native.GetForegroundWindow() == target) ShowNear(cursor);
            }
            finally
            {
                busy = false; Find<Button>("SettingsButton").IsEnabled = true;
                RefreshText();
                tray.Text = "拾词 · Alt + E 翻译";
                if (quitting) Close();
            }
            if (!quitting && Phonetics.Candidate(original) != null) ShowWord(original, settings.SpeakOnLookup);
            if (!quitting && original.Length > 0 && settings.AutoTranslate && settings.Ready) StartTranslation();
            else if (!quitting && original.Length > 0 && !settings.Ready) SetStatus("已取得原文。打开「设置」填写 API Key 后，即可开始翻译。", false);
        }

        private void RefreshText()
        {
            bool preview = Find<RadioButton>("PreviewTab").IsChecked == true;
            bool translation = Find<RadioButton>("TranslationTab").IsChecked == true;
            bool bilingual = Find<RadioButton>("BilingualTab").IsChecked == true;
            string shown = translation ? translated : preview ? TextTools.Normalize(original) : bilingual ? "" : original;
            if (Find<TextBox>("RawText").Text != shown) Find<TextBox>("RawText").Text = shown;
            Find<TextBox>("RawText").Visibility = bilingual ? Visibility.Collapsed : Visibility.Visible;
            Find<RichTextBox>("BilingualText").Visibility = bilingual ? Visibility.Visible : Visibility.Collapsed;
            if (bilingual) RenderBilingual();
            bool empty = bilingual ? original.Length == 0 : shown.Length == 0;
            Find<StackPanel>("EmptyState").Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            Find<TextBlock>("EmptyTitle").Text = translating ? "正在生成译文…" : original.Length > 0 ? "原文已经准备好了" : "先去划选一段文字";
            Find<TextBlock>("EmptyDescription").Text = translating ? "模型开始输出后，译文会逐步显示。" : settings.Ready ? "按 Alt + E 取词，或点击下方「翻译」。" : "首次使用，请在右上角设置模型与 API Key。";
            Find<TextBlock>("CountText").Text = original.Length == 0 ? "等待取词" : original.Length.ToString("N0") + " 字符";
            Find<TextBlock>("PreviewNote").Text = translation ? settings.Model + "  ·  " + DirectionText() + "  ·  不保存翻译历史"
                : bilingual ? (translated.Length == 0 ? "尚未翻译，先按段落列出原文。翻译后译文会显示在每段原文下方。"
                    : bilingualAligned ? "按段落对照：灰色为原文，深色为译文。单击英文单词可看释义并朗读。"
                    : "译文与原文的段落数不一致，无法逐段对应，已改为整体对照。")
                : preview ? "仅保守合并换行和软连字符；普通连字符、列表及公式保留。原始文本不会改变。"
                : "原始文本未经整理；可切换预览，对比 PDF 的换行。单击英文单词可看释义并朗读。";
            Find<Button>("CopyButton").Content = translation ? "复制译文" : preview ? "复制预览" : bilingual ? "复制对照" : "复制原文";
            Find<Button>("CopyButton").IsEnabled = !empty && !busy;
            Find<Button>("PasteButton").IsEnabled = !busy;
            Find<Button>("SpeakButton").IsEnabled = !busy && (original.Length > 0 || translated.Length > 0);
            Find<Button>("TranslateButton").Content = translating ? "停止" : "翻译";
            Find<Button>("TranslateButton").IsEnabled = original.Length > 0 && !busy;
        }

        private void PasteOriginal()
        {
            if (busy) return;
            try
            {
                // Deliberate button click only; the global hotkey never reads old content.
                string text = Clipboard.GetText(TextDataFormat.UnicodeText);
                if (string.IsNullOrWhiteSpace(text)) { SetStatus("剪贴板没有文字。请先在原页面选中文字并按 Ctrl+C。", true); return; }
                if (text.Length > TextTools.MaxLength) { SetStatus("原文超过 10 万字符，请缩小选择范围。", true); return; }
                CancelTranslation(false);
                speaker.Stop(); HidePhonetic();
                original = text; translated = ""; sentSource = ""; sentTarget = null;
                if (Find<RadioButton>("BilingualTab").IsChecked != true) Find<RadioButton>("OriginalTab").IsChecked = true;
                RefreshText();
                Find<TextBlock>("SourceText").Text = "手动粘贴  ·  请确认显示的原文就是需要翻译的选区";
                Find<TextBlock>("ClipboardText").Text = "剪贴板未修改";
                SetStatus("已粘贴原文。核对后点击「翻译」。", false);
                if (Phonetics.Candidate(original) != null) ShowWord(original, false);
            }
            catch { SetStatus("暂时无法读取剪贴板，请稍后重试。", true); }
        }

        private void OpenSettings()
        {
            if (busy || settingsOpen) return;
            CancelTranslation(true); ShowTool(); settingsOpen = true;
            try
            {
                var dialog = new SettingsWindow(settings, settingsStore) { Owner = this };
                if (dialog.ShowDialog() == true)
                {
                    settings = dialog.Saved; translator.ClearCache(); modelPhonetics.Clear();
                    translated = ""; RefreshText();
                    SetStatus(settings.Ready ? "设置已保存。重新划词，或点击「翻译」使用当前原文。" : "设置已保存。填入 API Key 后可使用翻译；取词功能已可用。", false);
                }
            }
            finally { settingsOpen = false; }
        }

        private void CancelTranslation(bool explain)
        {
            generation++;
            if (translationCancellation != null) { translationCancellation.Cancel(); translationCancellation = null; }
            bool wasTranslating = translating; translating = false;
            if (explain && wasTranslating) SetStatus("已停止翻译，已显示的内容可能不完整。", false);
            RefreshText();
        }

        private async void StartTranslation()
        {
            if (busy || string.IsNullOrWhiteSpace(original)) return;
            if (!settings.Ready) { OpenSettings(); return; }
            CancelTranslation(false);
            int currentGeneration = generation;
            var cancellation = new CancellationTokenSource();
            translationCancellation = cancellation;
            var requestSettings = settings.Clone();
            string text = requestSettings.PrepareText ? TextTools.Normalize(original) : original;
            translating = true; translated = "";
            sentSource = text; sentTarget = Languages.Resolve(requestSettings.TargetLanguage, text);
            // Keep the bilingual view if the user chose it; otherwise show the translation as before.
            if (Find<RadioButton>("BilingualTab").IsChecked != true) Find<RadioButton>("TranslationTab").IsChecked = true;
            RefreshText();
            SetStatus("正在翻译  ·  " + requestSettings.Model + "  ·  " + DirectionText(), false);
            try
            {
                var result = await translator.Translate(requestSettings, text, value => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (generation != currentGeneration || quitting || !translating) return;
                    translated = value; RefreshText();
                })), cancellation.Token);
                if (generation != currentGeneration || quitting) return;
                translated = result.Text; RefreshText();
                SetStatus(result.FromCache ? "翻译完成  ·  命中本次会话缓存，无需再次请求模型" : "翻译完成  ·  首段 " + (result.FirstTextMilliseconds / 1000.0).ToString("0.00") + " s  ·  总计 " + (result.TotalMilliseconds / 1000.0).ToString("0.00") + " s", false);
            }
            catch (OperationCanceledException) { if (generation == currentGeneration && !quitting) SetStatus("已停止翻译，当前内容可能不完整。", false); }
            catch (Exception ex) { if (generation == currentGeneration && !quitting) SetStatus("翻译失败：" + ex.Message, true); }
            finally
            {
                cancellation.Dispose();
                if (generation == currentGeneration)
                {
                    translationCancellation = null; translating = false;
                    if (!quitting) RefreshText();
                }
            }
        }

        private void SetStatus(string message, bool error)
        {
            Find<TextBlock>("StatusText").Text = message;
            Find<TextBlock>("StatusText").Foreground = new SolidColorBrush(error ? System.Windows.Media.Color.FromRgb(150, 77, 44) : System.Windows.Media.Color.FromRgb(71, 100, 82));
            Find<Border>("StatusPanel").Background = new SolidColorBrush(error ? System.Windows.Media.Color.FromRgb(251, 237, 225) : System.Windows.Media.Color.FromRgb(234, 240, 236));
        }
        private string DirectionText()
        {
            string target = sentTarget ?? Languages.Resolve(settings.TargetLanguage, settings.PrepareText ? TextTools.Normalize(original) : original);
            return (settings.TargetLanguage == Languages.Auto ? "自动译成" : "译成") + Languages.ShortName(target);
        }

        private void RenderBilingual()
        {
            string source = sentSource.Length > 0 && translated.Length > 0 ? sentSource : settings.PrepareText ? TextTools.Normalize(original) : original;
            string key = source + "\u0001" + translated + "\u0001" + translating;
            if (key == bilingualKey) return;
            bilingualKey = key;
            bilingualPairs = Bilingual.Pair(source, translated, !translating, out bilingualAligned);
            var box = Find<RichTextBox>("BilingualText");
            double offset = box.VerticalOffset;
            double size = Find<TextBox>("RawText").FontSize;
            var document = new FlowDocument { PagePadding = new Thickness(2, 4, 6, 4), FontFamily = new System.Windows.Media.FontFamily("Microsoft YaHei UI"), FontSize = size, LineHeight = size * 1.55 };
            var sourceBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(107, 123, 113));
            var ruleBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(207, 224, 214));
            var targetBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(45, 63, 53));
            foreach (var pair in bilingualPairs)
            {
                document.Blocks.Add(new Paragraph(new Run(pair.Source))
                {
                    Foreground = sourceBrush, FontSize = size - 1.5, BorderBrush = ruleBrush, BorderThickness = new Thickness(2, 0, 0, 0),
                    Padding = new Thickness(9, 1, 0, 1), Margin = new Thickness(0, 0, 0, 6)
                });
                string target = pair.Target.Length > 0 ? pair.Target : translating ? "…" : "";
                document.Blocks.Add(new Paragraph(new Run(target)) { Foreground = targetBrush, Padding = new Thickness(11, 0, 0, 0), Margin = new Thickness(0, 0, 0, 18) });
            }
            box.Document = document;
            marker.Refresh(); // A rebuilt document drops the mark of the old one.
            // Rebuilding during streaming must not throw the reader back to the top.
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => box.ScrollToVerticalOffset(offset)));
        }

        private string CurrentSelection()
        {
            if (Find<RadioButton>("BilingualTab").IsChecked == true) return Find<RichTextBox>("BilingualText").Selection.Text;
            return Find<TextBox>("RawText").SelectedText;
        }

        private void ScheduleSelectionLookup() { selectionTimer.Stop(); selectionTimer.Start(); }

        private void LookupSelection()
        {
            selectionTimer.Stop();
            // Wait until the mouse is released so dragging across a sentence does not flicker the card.
            if (Mouse.LeftButton == MouseButtonState.Pressed) { selectionTimer.Start(); return; }
            string selection = CurrentSelection();
            if (Phonetics.Candidate(selection) != null && Phonetics.Candidate(selection) != phoneticWord) ShowWord(selection, false);
        }

        private void HidePhonetic()
        {
            if (marker != null) marker.ClearActive();
            CancelPhonetic();
            phoneticWord = null;
            Find<Border>("PhoneticBar").Visibility = Visibility.Collapsed;
        }

        private void CancelPhonetic()
        {
            phoneticGeneration++;
            if (phoneticCancellation != null) { phoneticCancellation.Cancel(); phoneticCancellation = null; }
        }

        /// <summary>Single click on an English word (no drag selection): open its card and, if enabled, read it.</summary>
        private void ClickWord(MouseButtonEventArgs e, Control box)
        {
            var text = box as TextBox;
            if (text != null && text.SelectionLength > 0) return;
            var rich = box as RichTextBox;
            if (rich != null && !rich.Selection.IsEmpty) return;
            // Same lookup as the hover highlight, so the highlighted word is the one that opens.
            WordSpot spot = WordMarker.Locate(box, e.GetPosition(box));
            if (spot == null) return;
            // Float the card on the half the reader is not looking at, so it never covers the clicked word.
            var area = (FrameworkElement)box.Parent;
            ShowWord(spot.Word, settings.SpeakOnLookup, e.GetPosition(area).Y > area.ActualHeight * 0.5);
            marker.SetActive(spot);
        }

        /// <summary>
        /// The card floats over the text instead of pushing it down, so clicked words stay under the pointer.
        /// At the bottom it reserves the same height as padding, letting the last lines scroll clear of it.
        /// </summary>
        private void UpdateCardPadding()
        {
            var bar = Find<Border>("PhoneticBar");
            double extra = bar.Visibility == Visibility.Visible && bar.VerticalAlignment == VerticalAlignment.Bottom ? bar.ActualHeight + 8 : 0;
            Find<TextBox>("RawText").Padding = new Thickness(2, 10, 10, 10 + extra);
            Find<RichTextBox>("BilingualText").Padding = new Thickness(0, 6, 8, 6 + extra);
        }

        private void PlaceWordCard(bool top)
        {
            var bar = Find<Border>("PhoneticBar");
            bar.VerticalAlignment = top ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            // Leave the scrollbar uncovered so the reader can still scroll past the card.
            double scrollbar = SystemParameters.VerticalScrollBarWidth + 2;
            bar.Margin = top ? new Thickness(0, 2, scrollbar, 0) : new Thickness(0, 0, scrollbar, 2);
            var shadow = bar.Effect as System.Windows.Media.Effects.DropShadowEffect;
            if (shadow != null) shadow.Direction = top ? 270 : 90;
            UpdateCardPadding();
        }

        private async void ShowWord(string text, bool speak, bool top = false)
        {
            string word = Phonetics.Candidate(text);
            if (word == null) return;
            if (speak) Speak(word);
            // A click marks its word right after this; selections and captures have their own highlight.
            marker.ClearActive();
            PlaceWordCard(top);
            // Clicking the word already shown only reads it again.
            if (word == phoneticWord && Find<Border>("PhoneticBar").Visibility == Visibility.Visible) return;
            CancelPhonetic();
            int current = phoneticGeneration;
            phoneticWord = word;
            Find<TextBlock>("PhoneticWord").Text = word;
            Find<TextBlock>("PhoneticIpa").Text = "";
            Find<TextBlock>("PhoneticSource").Text = "正在查词典…";
            Find<TextBlock>("WordNote").Text = "";
            Find<TextBlock>("WordMeaning").Visibility = Visibility.Collapsed;
            Find<Border>("PhoneticBar").Visibility = Visibility.Visible;
            Dictionary<string, string> cmu = null;
            WordDictionary meanings = null;
            try { cmu = await Phonetics.Load(); } catch { }
            try { meanings = await WordDictionary.Load(); } catch { }
            if (current != phoneticGeneration) return;
            var card = WordCard.Describe(cmu, meanings, word);
            if (card == null) { HidePhonetic(); return; }
            var meaning = Find<TextBlock>("WordMeaning");
            Find<TextBlock>("PhoneticWord").Text = card.Text;
            Find<TextBlock>("PhoneticIpa").Text = card.Ipa ?? "";
            Find<TextBlock>("PhoneticSource").Text = card.IpaSource ?? (card.NeedsModelIpa ? "未收录音标" : "");
            Find<TextBlock>("WordNote").Text = card.Note ?? "";
            meaning.Text = card.Meanings.Length > 0 ? string.Join("\n", card.Meanings, 0, Math.Min(3, card.Meanings.Length))
                : cmu == null && meanings == null ? "词典无法加载，仍可点右侧按钮听发音。" : "词典未收录释义。";
            meaning.ToolTip = card.Meanings.Length > 0 ? string.Join("\n", card.Meanings) : null;
            meaning.Foreground = new SolidColorBrush(card.Meanings.Length > 0 ? System.Windows.Media.Color.FromRgb(52, 72, 61) : System.Windows.Media.Color.FromRgb(138, 151, 142));
            meaning.Visibility = Visibility.Visible;
            if (!card.NeedsModelIpa || !settings.CanAskPhonetics) return;
            string cached;
            if (modelPhonetics.TryGetValue(word, out cached))
            {
                Find<TextBlock>("PhoneticIpa").Text = cached;
                Find<TextBlock>("PhoneticSource").Text = "模型推测，仅供参考";
                return;
            }
            Find<TextBlock>("PhoneticSource").Text = "未收录音标 · 正在请模型推测…";
            var cancellation = new CancellationTokenSource();
            phoneticCancellation = cancellation;
            try
            {
                string ipa = await translator.LookupPhonetic(settings.Clone(), word, cancellation.Token);
                if (current != phoneticGeneration) return;
                if (ipa != null) modelPhonetics[word] = ipa;
                Find<TextBlock>("PhoneticIpa").Text = ipa ?? "";
                Find<TextBlock>("PhoneticSource").Text = ipa != null ? "模型推测，仅供参考" : "未收录音标";
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (current == phoneticGeneration) Find<TextBlock>("PhoneticSource").Text = "未收录音标；" + ex.Message; }
            finally { if (phoneticCancellation == cancellation) phoneticCancellation = null; cancellation.Dispose(); }
        }

        private void Speak(string text)
        {
            try { speaker.Speak(text, settings.SpeechVoice, settings.SpeechRate); }
            catch (Exception ex) { SetStatus("朗读失败：" + ex.Message, true); }
        }

        /// <summary>Selected text first; otherwise whichever side is not Chinese (the English to listen to).</summary>
        private void ToggleSpeech()
        {
            if (speaker.Speaking) { speaker.Stop(); return; }
            string text = CurrentSelection();
            if (string.IsNullOrWhiteSpace(text))
            {
                string source = TextTools.Normalize(original);
                text = source.Length > 0 && !Languages.IsMostlyChinese(source) ? source
                    : translated.Length > 0 && !translating && !Languages.IsMostlyChinese(translated) ? translated
                    : source;
            }
            if (string.IsNullOrWhiteSpace(text)) { SetStatus("没有可以朗读的内容。", false); return; }
            if (text.Length > Speaker.MaxLength) SetStatus("内容较长，只朗读前 " + Speaker.MaxLength.ToString("N0") + " 个字符。", false);
            Speak(text);
        }

        private void CopyDisplayed()
        {
            try
            {
                bool bilingual = Find<RadioButton>("BilingualTab").IsChecked == true;
                System.Windows.Clipboard.SetText(bilingual ? Bilingual.PlainText(bilingualPairs) : Find<TextBox>("RawText").Text);
                Find<TextBlock>("ClipboardText").Text = "已按你的操作复制当前文本到剪贴板";
            }
            catch { SetStatus("剪贴板正被其他软件占用，请稍后再点击复制。", true); }
        }
        private void ShowTool()
        {
            Show();
            RestoreIfMinimized();
            KeepWindowReachable();
            Activate();
        }
        private void ShowNear(Native.Point point)
        {
            changingWindow = true;
            ShowActivated = false;
            Show();
            RestoreIfMinimized();
            if (windowPreferences.FollowCursor(WindowState == WindowState.Maximized))
                PositionWindow(point, point.X + 18, point.Y + 20, true);
            else KeepWindowReachable();
            ShowActivated = true; Activate();
            changingWindow = false;
            SaveWindowPreferences();
        }
        private void RestoreIfMinimized()
        {
            if (WindowState == WindowState.Minimized)
                WindowState = windowPreferences.Current.Maximized ? WindowState.Maximized : WindowState.Normal;
        }
        private void ApplyWindowLayout()
        {
            MinWidth = windowPreferences.Compact ? 340 : 600;
            MinHeight = windowPreferences.Compact ? 340 : 520;
            Width = windowPreferences.Current.Width;
            Height = windowPreferences.Current.Height;
            WindowLayout.Apply(view, windowPreferences.Compact);
        }
        private void ToggleWindowMode()
        {
            SaveWindowPreferences();
            var previous = windowPreferences.Current;
            changingWindow = true;
            windowPreferences.Compact = !windowPreferences.Compact;
            var next = windowPreferences.Current;
            if (!next.HasPosition && previous.HasPosition)
            {
                next.Left = previous.Left; next.Top = previous.Top; next.HasPosition = true;
            }
            WindowState = WindowState.Normal;
            ApplyWindowLayout();
            RestoreWindowPosition();
            if (next.Maximized) WindowState = WindowState.Maximized;
            changingWindow = false;
            RefreshText();
            SaveWindowPreferences();
        }
        private void RestoreWindowPosition()
        {
            var geometry = windowPreferences.Current;
            if (geometry.HasPosition)
                PositionWindow(new Native.Point { X = geometry.Left, Y = geometry.Top }, geometry.Left, geometry.Top, true);
        }
        private void KeepWindowReachable()
        {
            if (WindowState != WindowState.Normal || handle == IntPtr.Zero) return;
            Native.Rect rect;
            if (Native.GetWindowRect(handle, out rect))
                PositionWindow(new Native.Point { X = rect.Left, Y = rect.Top }, rect.Left, rect.Top, false);
        }
        private void PositionWindow(Native.Point point, int proposedLeft, int proposedTop, bool moveMonitor)
        {
            if (handle == IntPtr.Zero) return;
            var info = new Native.MonitorInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.MonitorInfo)) };
            if (Native.GetMonitorInfo(Native.MonitorFromPoint(point, 2), ref info))
            {
                // Move first only when changing monitors; fixed windows avoid this jump.
                if (moveMonitor && Native.MonitorFromWindow(handle, 2) != Native.MonitorFromPoint(point, 2))
                    Native.SetWindowPos(handle, IntPtr.Zero, info.Work.Left, info.Work.Top, 0, 0, 0x15);
                UpdateLayout();
                Native.Rect rect;
                if (!Native.GetWindowRect(handle, out rect)) return;
                int left = WindowPreferences.ClampPosition(proposedLeft, rect.Right - rect.Left, info.Work.Left, info.Work.Right);
                int top = WindowPreferences.ClampPosition(proposedTop, rect.Bottom - rect.Top, info.Work.Top, info.Work.Bottom);
                if (left != rect.Left || top != rect.Top)
                    Native.SetWindowPos(handle, IntPtr.Zero, left, top, 0, 0, 0x15); // Preserve the user's size.
            }
        }
        private void ScheduleWindowSave()
        {
            if (!presentationReady || changingWindow || !IsVisible) return;
            CaptureWindowGeometry();
            windowSaveTimer.Stop(); windowSaveTimer.Start();
        }
        private void SaveWindowPreferences()
        {
            windowSaveTimer.Stop();
            if (!presentationReady || changingWindow) return;
            CaptureWindowGeometry();
            try { windowStore.Save(windowPreferences); }
            catch { Find<CheckBox>("FixedPosition").ToolTip = "当前设置已在本次运行生效，但未能保存到磁盘；请检查用户目录是否可写。"; }
        }
        private void CaptureWindowGeometry()
        {
            var geometry = windowPreferences.Current;
            if (WindowState == WindowState.Normal)
            {
                Native.Rect rect;
                if (Native.GetWindowRect(handle, out rect))
                {
                    geometry.Left = rect.Left; geometry.Top = rect.Top; geometry.HasPosition = true;
                    geometry.Width = Width; geometry.Height = Height;
                }
                geometry.Maximized = false;
            }
            else if (WindowState == WindowState.Maximized) geometry.Maximized = true;
        }
        private void HideTool()
        {
            speaker.Stop();
            SaveWindowPreferences();
            Hide();
        }
        private void RequestExit()
        {
            CancelTranslation(false);
            quitting = true;
            if (busy) SetStatus("正在结束本次取词，等待剪贴板处理完成后退出…", false);
            else Close();
        }
        private void OnClosing(object sender, CancelEventArgs e)
        {
            SaveWindowPreferences();
            if (!quitting) { e.Cancel = true; CancelTranslation(true); HideTool(); }
        }
    }
}
