using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Shici
{
    internal sealed class BilingualPair
    {
        internal string Source, Target;
    }

    /// <summary>
    /// Pairs source and translation by paragraph, then by line. Nothing is guessed:
    /// when the counts differ the whole texts are shown as one pair and the caller says so.
    /// </summary>
    internal static class Bilingual
    {
        internal static List<string> Paragraphs(string text)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(text)) return list;
            foreach (string part in Regex.Split(text.Replace("\r\n", "\n").Replace('\r', '\n'), @"\n[ \t]*\n+"))
                if (part.Trim().Length > 0) list.Add(part.Trim());
            return list;
        }

        internal static List<string> Lines(string text)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(text)) return list;
            foreach (string part in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
                if (part.Trim().Length > 0) list.Add(part.Trim());
            return list;
        }

        /// <param name="complete">False while the translation is still streaming: the last pieces may be missing.</param>
        internal static List<BilingualPair> Pair(string source, string translation, bool complete, out bool aligned)
        {
            aligned = true;
            var s = Paragraphs(source);
            var t = Paragraphs(translation);
            if (t.Count == 0) return Zip(s, t);
            if (s.Count > 1 && (s.Count == t.Count || (!complete && t.Count < s.Count))) return Zip(s, t);
            // One paragraph (or paragraphs that do not match): PDF lines and lists often still pair line by line.
            var sl = Lines(source);
            var tl = Lines(translation);
            if (sl.Count > 1 && (sl.Count == tl.Count || (!complete && tl.Count < sl.Count))) return Zip(sl, tl);
            if (s.Count == 1 && t.Count == 1) return Zip(s, t);
            aligned = false;
            return new List<BilingualPair> { new BilingualPair { Source = (source ?? "").Trim(), Target = (translation ?? "").Trim() } };
        }

        private static List<BilingualPair> Zip(List<string> source, List<string> target)
        {
            var pairs = new List<BilingualPair>();
            for (int i = 0; i < source.Count; i++)
                pairs.Add(new BilingualPair { Source = source[i], Target = i < target.Count ? target[i] : "" });
            return pairs;
        }

        internal static string PlainText(List<BilingualPair> pairs)
        {
            var text = new StringBuilder();
            foreach (var pair in pairs)
            {
                if (text.Length > 0) text.Append("\n\n");
                text.Append(pair.Source);
                if (pair.Target.Length > 0) text.Append('\n').Append(pair.Target);
            }
            return text.ToString();
        }
    }
}
