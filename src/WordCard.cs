using System;
using System.Collections.Generic;

namespace Shici
{
    /// <summary>What the word card shows: pronunciation from CMU (US) or ECDICT, Chinese meanings from ECDICT.</summary>
    internal sealed class WordCard
    {
        internal string Text, Ipa, IpaSource, Note;
        internal string[] Meanings = new string[0];
        internal bool SingleWord;
        internal bool NeedsModelIpa { get { return SingleWord && Ipa == null; } }

        private static bool Letter(char c) { return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z'); }
        private static bool Apostrophe(char c) { return c == '\'' || c == '’'; }

        /// <summary>
        /// The English word containing <paramref name="index"/> (or ending just before it, as caret hit-testing
        /// may land after the last letter). Hyphens split words, so a click on "ultrasound" in "near-ultrasound" finds "ultrasound".
        /// </summary>
        internal static string WordAt(string text, int index)
        {
            int start, length;
            return WordSpan(text, index, out start, out length) ? text.Substring(start, length) : null;
        }

        /// <summary>Start and length of the word that <see cref="WordAt"/> would return, for highlighting it.</summary>
        internal static bool WordSpan(string text, int index, out int start, out int length)
        {
            start = length = 0;
            if (string.IsNullOrEmpty(text) || index < 0 || index > text.Length) return false;
            if (index == text.Length || !Letter(text[index]))
            {
                if (index > 0 && Letter(text[index - 1])) index--;
                else return false;
            }
            int first = index, end = index + 1;
            while (first > 0 && (Letter(text[first - 1]) || (Apostrophe(text[first - 1]) && first >= 2 && Letter(text[first - 2])))) first--;
            while (end < text.Length && (Letter(text[end]) || (Apostrophe(text[end]) && end + 1 < text.Length && Letter(text[end + 1])))) end++;
            start = first; length = end - first;
            return true;
        }

        internal static WordCard Describe(Dictionary<string, string> cmu, WordDictionary ecdict, string text)
        {
            string value = Phonetics.Candidate(text);
            if (value == null) return null;
            var card = new WordCard { Text = value, SingleWord = value.IndexOf(' ') < 0 && value.IndexOf('-') < 0 };
            var phonetic = cmu == null ? null : Phonetics.Lookup(cmu, value);
            if (phonetic != null && phonetic.Ipa != null && (phonetic.Complete || !card.SingleWord))
            {
                card.Ipa = phonetic.Ipa;
                card.IpaSource = phonetic.Complete ? "美式" : "部分词未收录";
            }
            WordEntry entry = ecdict == null ? null : ecdict.Find(value);
            // Hyphenated compounds often have no entry; fall back to the last part ("near-ultrasound" -> "ultrasound").
            if (entry == null && ecdict != null && value.IndexOf('-') > 0 && value.IndexOf(' ') < 0)
            {
                string tail = value.Substring(value.LastIndexOf('-') + 1);
                entry = ecdict.Find(tail);
                if (entry != null) card.Note = "按「" + tail + "」查得";
            }
            if (entry != null)
            {
                card.Meanings = entry.Meanings;
                if (card.Ipa == null && entry.BaseOf == null && card.SingleWord)
                {
                    card.Ipa = WordDictionary.Ipa(entry.Phonetic);
                    if (card.Ipa != null) card.IpaSource = "英式 · ECDICT";
                }
                string lemma = WordDictionary.Lemma(entry);
                if (entry.BaseOf != null) card.Note = "原形 " + entry.Word;
                else if (lemma != null && !string.Equals(lemma, entry.Word, StringComparison.OrdinalIgnoreCase)) card.Note = "原形 " + lemma;
            }
            return card;
        }
    }
}
