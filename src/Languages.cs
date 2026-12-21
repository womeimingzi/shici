using System;

namespace Shici
{
    internal static class Languages
    {
        internal const string Auto = "Auto";
        // Codes are the English names that Qwen-MT accepts as target_lang.
        internal static readonly string[] Codes = { Auto, "Chinese", "English", "Japanese", "Korean", "French", "German", "Spanish" };
        internal static readonly string[] Labels = { "自动 · 中文译成英文，其他语言译成中文", "简体中文", "英语", "日语", "韩语", "法语", "德语", "西班牙语" };

        internal static bool IsSupported(string code) { return Array.IndexOf(Codes, code) >= 0; }
        internal static int IndexOf(string code) { int i = Array.IndexOf(Codes, code); return i < 0 ? 0 : i; }

        internal static string ShortName(string code)
        {
            switch (code)
            {
                case Auto: return "自动";
                case "Chinese": return "简体中文";
                case "English": return "英语";
                case "Japanese": return "日语";
                case "Korean": return "韩语";
                case "French": return "法语";
                case "German": return "德语";
                case "Spanish": return "西班牙语";
                default: return code;
            }
        }

        /// <summary>Concrete target for a request. "Auto" sends Chinese text to English and everything else to Chinese.</summary>
        internal static string Resolve(string target, string text)
        {
            if (target != Auto) return target;
            return IsMostlyChinese(text) ? "English" : "Chinese";
        }

        /// <summary>
        /// Han characters outweigh Latin words. Kana or Hangul mean Japanese/Korean, never Chinese.
        /// A Chinese sentence with a few English terms counts as Chinese; English with one Chinese name does not.
        /// </summary>
        internal static bool IsMostlyChinese(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            int han = 0, kana = 0, hangul = 0, latinWords = 0;
            bool inWord = false;
            int limit = Math.Min(text.Length, 4000);
            for (int i = 0; i < limit; i++)
            {
                char c = text[i];
                bool latin = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= 'À' && c <= 'ɏ');
                if (latin && !inWord) latinWords++;
                inWord = latin;
                if (c >= '㐀' && c <= '鿿') han++;
                else if (c >= '぀' && c <= 'ヿ') kana++;
                else if (c >= '가' && c <= '힯') hangul++;
            }
            if (kana > 0 && kana * 10 >= han) return false;
            if (hangul > han) return false;
            return han > 0 && han >= latinWords;
        }
    }
}
