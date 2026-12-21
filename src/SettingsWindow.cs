using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Shici
{
    internal sealed class SettingsWindow : Window
    {
        private readonly ComboBox preset = new ComboBox(), protocol = new ComboBox(), language = new ComboBox(), capture = new ComboBox(), voice = new ComboBox(), rate = new ComboBox();
        private readonly TextBox endpoint = new TextBox(), model = new TextBox();
        private readonly PasswordBox key = new PasswordBox();
        private readonly CheckBox auto = new CheckBox { Content = "取词后自动翻译", Margin = new Thickness(0, 8, 0, 8) };
        private readonly CheckBox prepare = new CheckBox { Content = "翻译前保守整理 PDF 换行（原文仍保留）", Margin = new Thickness(0, 0, 0, 14) };
        private readonly CheckBox autoSpeak = new CheckBox { Content = "查词时自动朗读（单击英文单词，或取到单个单词时）", Margin = new Thickness(0, 4, 0, 8) };
        private readonly CheckBox modelPhonetics = new CheckBox { Content = "词典未收录时请模型推测音标（仅 DeepSeek / OpenAI / 通用接口，每次约几十 token）", Margin = new Thickness(0, 0, 0, 14) };
        private readonly CheckBox startup = new CheckBox { Content = "登录 Windows 后在托盘启动拾词", Margin = new Thickness(0, 4, 0, 4) };
        private readonly TextBlock startupNote = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, FontSize = 11, Margin = new Thickness(0, 0, 0, 14) };
        private static readonly int[] rates = { -4, -2, 0, 2, 4 };
        private readonly TextBlock hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 8, 0, 8), FontSize = 12 };
        private readonly TextBlock error = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Firebrick, Margin = new Thickness(0, 8, 0, 8) };
        private string keyAuthority;
        internal TranslatorSettings Saved;

        internal SettingsWindow(TranslatorSettings current, SettingsStore store) : this(current, store, new Autostart(), System.Reflection.Assembly.GetExecutingAssembly().Location) { }
        internal SettingsWindow(TranslatorSettings current, SettingsStore store, Autostart autostart, string executable)
        {
            Title = "拾词 · 设置"; Width = 620; Height = 775; MinWidth = 540; MinHeight = 580;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            FontFamily = new FontFamily("Microsoft YaHei UI"); FontSize = 13;
            Background = new SolidColorBrush(Color.FromRgb(245, 247, 246));
            var panel = new StackPanel { Margin = new Thickness(27, 22, 27, 22) };
            Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = Background, Foreground = Brushes.Black, FontFamily = FontFamily, FontSize = FontSize };
            panel.Children.Add(new TextBlock { Text = "选择你的翻译模型", FontSize = 24, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 15) });
            foreach (var item in ModelPreset.All) preset.Items.Add(item);
            AddField(panel, "模型预设", preset);
            panel.Children.Add(hint);
            AddField(panel, "接口地址（Base URL，可修改地域或业务空间域名）", endpoint);
            AddField(panel, "模型名称", model);
            protocol.Items.Add("Qwen-MT 专用翻译"); protocol.Items.Add("DeepSeek · 关闭思考"); protocol.Items.Add("OpenAI · 关闭思考"); protocol.Items.Add("通用 Chat Completions");
            AddField(panel, "请求协议", protocol);
            AddField(panel, "API Key（仅在本机当前账户下加密保存）", key);
            foreach (string label in Languages.Labels) language.Items.Add(label);
            AddField(panel, "翻译成", language);
            capture.Items.Add("自动 · Chrome / Zotero 优先直接复制（推荐）"); capture.Items.Add("始终直接复制"); capture.Items.Add("优先系统选区 · 失败后复制");
            AddField(panel, "取词方式", capture);
            panel.Children.Add(auto); panel.Children.Add(prepare);
            panel.Children.Add(new TextBlock { Text = "翻译会将本次选中的文字发送到上方接口，按服务商规则计费。不会发送整份 PDF 或网页，也不保存原文/译文历史。\n价格参考日期：2026-10-05，实际以服务商控制台为准。", TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 6) });

            AddHeading(panel, "朗读与音标");
            var voices = Speaker.EnglishVoices();
            voice.Items.Add("自动 · 优先英语（美国）");
            foreach (string name in voices) voice.Items.Add(name);
            AddField(panel, "英文语音（Windows 自带，离线朗读）", voice);
            foreach (string label in new[] { "很慢", "较慢", "正常", "较快", "很快" }) rate.Items.Add(label);
            AddField(panel, "朗读速度", rate);
            panel.Children.Add(autoSpeak); panel.Children.Add(modelPhonetics);

            AddHeading(panel, "启动");
            panel.Children.Add(startup); panel.Children.Add(startupNote);
            panel.Children.Add(error);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = new Button { Content = "取消", Padding = new Thickness(20, 8, 20, 8), Margin = new Thickness(0, 0, 12, 0), IsCancel = true };
            var save = new Button { Content = "保存设置", Padding = new Thickness(20, 8, 20, 8), Background = new SolidColorBrush(Color.FromRgb(24, 92, 69)), Foreground = Brushes.White, IsDefault = true };
            buttons.Children.Add(cancel); buttons.Children.Add(save); panel.Children.Add(buttons);

            endpoint.Text = current.BaseUrl; model.Text = current.Model; key.Password = current.ApiKey ?? "";
            keyAuthority = Authority(endpoint.Text);
            protocol.SelectedIndex = ProtocolIndex(current.Protocol);
            language.SelectedIndex = Languages.IndexOf(current.TargetLanguage);
            capture.SelectedIndex = current.CaptureMode == "copy" ? 1 : current.CaptureMode == "system" ? 2 : 0;
            auto.IsChecked = current.AutoTranslate; prepare.IsChecked = current.PrepareText;
            int voiceIndex = voices.IndexOf(current.SpeechVoice ?? "");
            voice.SelectedIndex = voiceIndex < 0 ? 0 : voiceIndex + 1;
            int rateIndex = Array.IndexOf(rates, current.SpeechRate);
            rate.SelectedIndex = rateIndex < 0 ? 2 : rateIndex;
            if (voices.Count == 0) { voice.IsEnabled = false; voice.ToolTip = "没有找到英文语音。可在 Windows 设置 › 时间和语言 › 语音 中添加。"; }
            autoSpeak.IsChecked = current.SpeakOnLookup; modelPhonetics.IsChecked = current.ModelPhonetics;
            bool startupWas = false;
            try
            {
                startupWas = autostart.Enabled;
                string registered = autostart.Registered();
                startupNote.Text = registered == null
                    ? "写入当前用户的启动项，启动后只显示托盘图标。随时可在这里或任务管理器的「启动应用」中关闭。"
                    : autostart.DisabledByWindows() ? "启动项已在任务管理器中被禁用；勾选并保存会重新启用。"
                    : autostart.PointsTo(executable) ? "已启用：" + executable
                    : "已启用，但指向另一个位置：" + registered + "。保存时会改为当前程序。";
            }
            catch { startup.IsEnabled = false; startupNote.Text = "无法读取启动项设置。"; }
            startup.IsChecked = startupWas;
            int selected = ModelPreset.All.Length - 1;
            for (int i = 0; i < ModelPreset.All.Length; i++) if (ModelPreset.All[i].Model == current.Model && ModelPreset.All[i].Protocol == current.Protocol) { selected = i; break; }
            preset.SelectedIndex = selected; hint.Text = ModelPreset.All[selected].Hint;
            preset.SelectionChanged += (s, e) =>
            {
                var value = (ModelPreset)preset.SelectedItem;
                hint.Text = value.Hint; protocol.SelectedIndex = ProtocolIndex(value.Protocol);
                if (value.Model.Length > 0) { endpoint.Text = value.BaseUrl; model.Text = value.Model; }
            };
            endpoint.TextChanged += (s, e) =>
            {
                string authority = Authority(endpoint.Text);
                if (!string.Equals(authority, keyAuthority, StringComparison.OrdinalIgnoreCase))
                {
                    key.Password = ""; keyAuthority = authority;
                    error.Text = "接口服务地址已改变，请填写对应服务商的 API Key。";
                }
            };
            save.Click += (s, e) =>
            {
                try
                {
                    var value = new TranslatorSettings
                    {
                        BaseUrl = endpoint.Text.Trim().TrimEnd('/'), Model = model.Text.Trim(), ApiKey = key.Password.Trim(),
                        Protocol = new[] { "qwen-mt", "deepseek", "openai", "compatible" }[protocol.SelectedIndex],
                        TargetLanguage = Languages.Codes[language.SelectedIndex],
                        CaptureMode = new[] { "auto", "copy", "system" }[capture.SelectedIndex],
                        AutoTranslate = auto.IsChecked == true, PrepareText = prepare.IsChecked == true,
                        SpeechVoice = voice.SelectedIndex > 0 ? (string)voice.SelectedItem : "",
                        SpeechRate = rates[Math.Max(0, rate.SelectedIndex)],
                        SpeakOnLookup = autoSpeak.IsChecked == true, ModelPhonetics = modelPhonetics.IsChecked == true
                    };
                    value.Validate(false);
                    bool wantStartup = startup.IsChecked == true;
                    if (startup.IsEnabled && (wantStartup != startupWas || (wantStartup && !autostart.PointsTo(executable))))
                    {
                        try { autostart.Set(wantStartup, executable); }
                        catch { throw new InvalidOperationException("无法修改开机启动项，其他设置尚未保存。请稍后重试。"); }
                    }
                    store.Save(value); Saved = value; DialogResult = true;
                }
                catch (Exception ex) { error.Text = ex.Message; }
            };
        }
        private static int ProtocolIndex(string value) { return value == "qwen-mt" ? 0 : value == "deepseek" ? 1 : value == "openai" ? 2 : 3; }
        private static string Authority(string value) { Uri uri; return Uri.TryCreate(value, UriKind.Absolute, out uri) ? uri.GetLeftPart(UriPartial.Authority) : ""; }
        private static void AddHeading(Panel panel, string text)
        {
            panel.Children.Add(new TextBlock { Text = text, FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 6) });
        }
        private static void AddField(Panel panel, string label, Control input)
        {
            panel.Children.Add(new TextBlock { Text = label, Foreground = Brushes.DarkSlateGray, FontSize = 12, Margin = new Thickness(0, 5, 0, 5) });
            input.Padding = new Thickness(8, 6, 8, 6); input.Margin = new Thickness(0, 0, 0, 8); input.MinHeight = 32;
            panel.Children.Add(input);
        }
    }
}
