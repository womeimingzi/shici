using System;
using System.Collections.Generic;
using System.Globalization;
using System.Speech.Synthesis;

namespace Shici
{
    /// <summary>Offline Windows (SAPI) voices. Created on the UI thread so completion events return there.</summary>
    internal sealed class Speaker : IDisposable
    {
        internal const int MaxLength = 5000;
        private SpeechSynthesizer synth;
        private Prompt current;
        internal event Action<bool> SpeakingChanged;
        internal bool Speaking { get { return current != null; } }

        internal static List<string> EnglishVoices()
        {
            var names = new List<string>();
            try
            {
                using (var probe = new SpeechSynthesizer())
                    foreach (var voice in probe.GetInstalledVoices())
                        if (voice.Enabled && voice.VoiceInfo.Culture.Name.StartsWith("en", StringComparison.OrdinalIgnoreCase))
                            names.Add(voice.VoiceInfo.Name);
            }
            catch { }
            return names;
        }

        /// <summary>Preferred voice when installed, else the first voice of the text's language (en-US before other English).</summary>
        internal static string ChooseVoice(IList<KeyValuePair<string, string>> installed, string preferred, bool chinese)
        {
            if (!chinese && !string.IsNullOrEmpty(preferred))
                foreach (var voice in installed) if (voice.Key == preferred && voice.Value.StartsWith("en", StringComparison.OrdinalIgnoreCase)) return voice.Key;
            string[] cultures = chinese ? new[] { "zh-CN", "zh" } : new[] { "en-US", "en" };
            foreach (string culture in cultures)
                foreach (var voice in installed) if (voice.Value.StartsWith(culture, StringComparison.OrdinalIgnoreCase)) return voice.Key;
            return null;
        }

        internal void Speak(string text, string preferredVoice, int rate)
        {
            Stop();
            if (string.IsNullOrWhiteSpace(text)) return;
            if (text.Length > MaxLength) text = text.Substring(0, MaxLength);
            if (synth == null)
            {
                synth = new SpeechSynthesizer();
                synth.SetOutputToDefaultAudioDevice();
                synth.SpeakCompleted += (s, e) => { if (e.Prompt == current) { current = null; Raise(); } };
            }
            bool chinese = Languages.IsMostlyChinese(text);
            var installed = new List<KeyValuePair<string, string>>();
            foreach (var voice in synth.GetInstalledVoices())
                if (voice.Enabled) installed.Add(new KeyValuePair<string, string>(voice.VoiceInfo.Name, voice.VoiceInfo.Culture.Name));
            string name = ChooseVoice(installed, preferredVoice, chinese);
            if (name == null)
                throw new InvalidOperationException(chinese ? "没有找到中文语音。" : "没有找到英文语音。请在 Windows 设置 › 时间和语言 › 语音 中添加英语（美国）语音。");
            synth.SelectVoice(name);
            synth.Rate = Math.Max(-10, Math.Min(10, rate * 2));
            current = synth.SpeakAsync(text);
            Raise();
        }

        internal void Stop()
        {
            if (synth == null || current == null) return;
            current = null;
            synth.SpeakAsyncCancelAll();
            Raise();
        }

        private void Raise() { var handler = SpeakingChanged; if (handler != null) handler(Speaking); }

        public void Dispose()
        {
            if (synth == null) return;
            current = null;
            try { synth.SpeakAsyncCancelAll(); } catch { }
            synth.Dispose(); synth = null;
        }
    }
}
