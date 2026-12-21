using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Shici
{
    internal static class UiSmoke
    {
        internal static void Render()
        {
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", ".."));
            FrameworkElement view;
            using (var input = File.OpenRead(Path.Combine(root, "ui", "Main.xaml"))) view = (FrameworkElement)XamlReader.Load(input);
            view.SetValue(TextElement.FontFamilyProperty, new FontFamily("Microsoft YaHei UI"));
            view.SetValue(TextElement.FontSizeProperty, 13.0);
            WindowLayout.Apply(view, false);
            Save(view, 750, 635, "main-empty.png");
            ((TextBox)view.FindName("RawText")).Text = "忠实的翻译始于准确的原文。\n\n本研究表明，保留上下文、技术术语和数字信息，对于准确理解论文中的结论至关重要。模型不应补充原文未包含的内容。\n\n这是用于检查布局的演示文本，不是真实模型返回结果。";
            ((StackPanel)view.FindName("EmptyState")).Visibility = Visibility.Collapsed;
            ((TextBlock)view.FindName("StatusText")).Text = "界面演示  ·  流式译文区域";
            ((TextBlock)view.FindName("SourceText")).Text = "chrome  ·  自动复制  ·  取词耗时将在这里显示";
            Save(view, 750, 635, "main-translation.png");
            Save(view, 580, 480, "main-small.png");
            CheckFits(view, "SettingsButton", "ModeButton", "PasteButton", "HideButton", "FixedPosition", "RawText", "SpeakButton", "PreviewTab");
            string originalText = ((TextBox)view.FindName("RawText")).Text;

            // Hover/click targeting on laid-out English text: the point over a word finds that word, blanks find nothing.
            var raw = (TextBox)view.FindName("RawText");
            raw.Text = "Faithful translation begins with an accurate source text.";
            Save(view, 750, 635, "main-hover.png");
            int wordIndex = raw.Text.IndexOf("accurate");
            Rect charRect = raw.GetRectFromCharacterIndex(wordIndex + 2);
            var spot = WordMarker.Locate(raw, new Point(charRect.Left + 2, charRect.Top + charRect.Height / 2));
            if (spot == null || spot.Word != "accurate") throw new Exception("Hover did not locate the word under the pointer");
            Rect blank = raw.GetRectFromCharacterIndex(raw.Text.IndexOf(" an ") );
            if (WordMarker.Locate(raw, new Point(blank.Left + 1, blank.Top + blank.Height / 2)) != null) throw new Exception("Blank space highlighted a neighbouring word");
            var marker = new WordMarker((Canvas)view.FindName("WordMarks"), (Border)view.FindName("HoverMark"), (Border)view.FindName("ActiveMark"), raw, (RichTextBox)view.FindName("BilingualText"));
            marker.SetActive(spot);
            var mark = (Border)view.FindName("ActiveMark");
            if (mark.Visibility != Visibility.Visible || mark.Width < 20) throw new Exception("Clicked word mark not placed");
            Save(view, 750, 635, "main-hover.png");
            marker.ClearActive();
            raw.Text = originalText;

            // Phonetic card and bilingual view, with layout sample text (not a real model result).
            ((Border)view.FindName("PhoneticBar")).Visibility = Visibility.Visible;
            ((TextBlock)view.FindName("PhoneticWord")).Text = "epitome";
            ((TextBlock)view.FindName("PhoneticIpa")).Text = "/ɪˈpɪtəmi/";
            ((TextBlock)view.FindName("PhoneticSource")).Text = "美式";
            ((TextBlock)view.FindName("WordMeaning")).Text = "n. 典型, 缩影, 摘要\n[网络] 缩影；典范；概括";
            ((TextBlock)view.FindName("WordMeaning")).Visibility = Visibility.Visible;
            ((RadioButton)view.FindName("BilingualTab")).IsChecked = true;
            ((TextBox)view.FindName("RawText")).Visibility = Visibility.Collapsed;
            var box = (RichTextBox)view.FindName("BilingualText");
            box.Visibility = Visibility.Visible;
            bool aligned;
            var document = new FlowDocument { PagePadding = new Thickness(2, 4, 6, 4), FontSize = 15, LineHeight = 23 };
            foreach (var pair in Bilingual.Pair(
                "Faithful translation begins with an accurate source text.\n\nKeeping context, technical terms and numbers is the epitome of careful reading.",
                "忠实的翻译始于准确的原文。\n\n保留上下文、技术术语和数字，是细致阅读的典范。", true, out aligned))
            {
                document.Blocks.Add(new Paragraph(new Run(pair.Source)) { Foreground = new SolidColorBrush(Color.FromRgb(107, 123, 113)), FontSize = 13.5, BorderBrush = new SolidColorBrush(Color.FromRgb(207, 224, 214)), BorderThickness = new Thickness(2, 0, 0, 0), Padding = new Thickness(9, 1, 0, 1), Margin = new Thickness(0, 0, 0, 6) });
                document.Blocks.Add(new Paragraph(new Run(pair.Target)) { Padding = new Thickness(11, 0, 0, 0), Margin = new Thickness(0, 0, 0, 18) });
            }
            box.Document = document;
            ((TextBlock)view.FindName("PreviewNote")).Text = "按段落对照：灰色为原文，深色为译文。单击英文单词可看释义并朗读。";
            Save(view, 750, 635, "main-bilingual.png");
            CheckFits(view, "PhoneticBar", "SayWordButton", "CloseWordButton", "WordMeaning", "BilingualText", "SpeakButton");
            if (box.ActualHeight < 100) throw new Exception("Bilingual viewport is too small with the phonetic card open");

            WindowLayout.Apply(view, true);
            Save(view, 400, 380, "main-compact-bilingual.png");
            CheckFits(view, "PhoneticBar", "SayWordButton", "CloseWordButton", "SpeakButton", "PreviewTab", "BilingualText");
            if (((TextBlock)view.FindName("WordMeaning")).ActualHeight > 41) throw new Exception("Compact meaning should be limited to two lines");
            ((RadioButton)view.FindName("TranslationTab")).IsChecked = true;
            ((Border)view.FindName("PhoneticBar")).Visibility = Visibility.Collapsed;
            box.Visibility = Visibility.Collapsed;
            ((TextBox)view.FindName("RawText")).Visibility = Visibility.Visible;
            Save(view, 400, 340, "main-compact.png");
            Save(view, 320, 300, "main-compact-small.png");
            CheckFits(view, "SettingsButton", "ModeButton", "PasteButton", "HideButton", "FixedPosition", "RawText", "SpeakButton", "PreviewTab");
            if (((TextBox)view.FindName("RawText")).ActualHeight < 50) throw new Exception("Compact text viewport is too small");
            WindowLayout.Apply(view, false);
            if (((TextBox)view.FindName("RawText")).Text != originalText) throw new Exception("Switching mode discarded translation");
            if (((FrameworkElement)view.FindName("Hero")).Visibility != Visibility.Visible) throw new Exception("Normal mode did not restore layout");
            var settings = new TranslatorSettings { ApiKey = "fake-ui-test-key" };
            string testRoot = @"Software\Shici-Checks-" + Guid.NewGuid().ToString("N");
            var window = new SettingsWindow(settings, new SettingsStore(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui-unused.json")),
                new Autostart(testRoot + @"\Run", testRoot + @"\Approved"), @"D:\Apps\拾词.exe");
            Save((FrameworkElement)window.Content, 600, 740, "settings.png");
            Save((FrameworkElement)window.Content, 600, 1250, "settings-full.png");
            // Walk this in-memory test view, without opening or operating any desktop window.
            var panel = (StackPanel)((ScrollViewer)window.Content).Content;
            ComboBox preset = null; PasswordBox key = null;
            foreach (UIElement item in panel.Children)
            {
                if (preset == null && item is ComboBox) preset = (ComboBox)item;
                if (item is PasswordBox) key = (PasswordBox)item;
            }
            preset.SelectedIndex = 1;
            if (key.Password != "fake-ui-test-key") throw new Exception("Changing model within same provider lost key");
            preset.SelectedIndex = 2;
            if (key.Password.Length != 0) throw new Exception("Switching provider retained previous key");
        }
        private static void CheckFits(FrameworkElement view, params string[] names)
        {
            foreach (string name in names)
            {
                var element = (FrameworkElement)view.FindName(name);
                var origin = element.TranslatePoint(new Point(), view);
                if (origin.X < 0 || origin.Y < 0 || origin.X + element.ActualWidth > view.ActualWidth + 1 || origin.Y + element.ActualHeight > view.ActualHeight + 1)
                    throw new Exception("Control is clipped: " + name);
            }
        }
        private static void Save(FrameworkElement view, int width, int height, string name)
        {
            view.Width = width; view.Height = height;
            view.Measure(new Size(width, height)); view.Arrange(new Rect(0, 0, width, height)); view.UpdateLayout();
            var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); image.Render(view);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
            using (var output = File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, name))) encoder.Save(output);
        }
    }
}
