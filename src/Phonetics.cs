using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Shici
{
    internal sealed class PhoneticResult
    {
        internal string Text;      // The word or phrase as shown to the user.
        internal string Ipa;       // "/…/" possibly several variants joined by "  ", or null.
        internal bool Complete;    // Every word was found.
        internal string Source;    // Shown next to the IPA.
    }

    /// <summary>
    /// Offline American-English phonetics from the CMU Pronouncing Dictionary (data/cmudict.dict.gz, BSD licence).
    /// ARPAbet is converted to IPA in a Cambridge-dictionary US style familiar to Chinese learners.
    /// </summary>
    internal static class Phonetics
    {
        internal const string ResourceName = "Shici.cmudict.dict.gz";
        internal const int MaxWords = 4;
        private static Task<Dictionary<string, string>> loading;
        private static readonly object gate = new object();

        internal static void Preload() { Load(); }

        internal static Task<Dictionary<string, string>> Load()
        {
            lock (gate)
            {
                if (loading == null || loading.IsFaulted)
                    loading = Task.Run(() =>
                    {
                        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName))
                        {
                            if (stream == null) throw new InvalidOperationException("程序缺少发音词典资源。");
                            return Parse(stream);
                        }
                    });
                return loading;
            }
        }

        internal static Dictionary<string, string> Parse(Stream compressed)
        {
            var result = new Dictionary<string, string>(140000, StringComparer.Ordinal);
            using (var gzip = new GZipStream(compressed, CompressionMode.Decompress))
            using (var reader = new StreamReader(gzip, Encoding.UTF8))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    int comment = line.IndexOf('#');
                    if (comment >= 0) line = line.Substring(0, comment);
                    int space = line.IndexOf(' ');
                    if (space <= 0) continue;
                    string word = line.Substring(0, space);
                    int variant = word.IndexOf('(');
                    if (variant > 0) word = word.Substring(0, variant);
                    string phones = line.Substring(space + 1).Trim();
                    if (phones.Length == 0) continue;
                    // Variants share one string separated by '|' to keep the resident dictionary small.
                    string existing;
                    result[word] = result.TryGetValue(word, out existing) ? existing + "|" + phones : phones;
                }
            }
            return result;
        }

        private static readonly Dictionary<string, string> consonants = new Dictionary<string, string>
        {
            { "B", "b" }, { "CH", "tʃ" }, { "D", "d" }, { "DH", "ð" }, { "F", "f" }, { "G", "ɡ" }, { "HH", "h" }, { "JH", "dʒ" },
            { "K", "k" }, { "L", "l" }, { "M", "m" }, { "N", "n" }, { "NG", "ŋ" }, { "P", "p" }, { "R", "r" }, { "S", "s" },
            { "SH", "ʃ" }, { "T", "t" }, { "TH", "θ" }, { "V", "v" }, { "W", "w" }, { "Y", "j" }, { "Z", "z" }, { "ZH", "ʒ" }
        };
        // Stressed form, unstressed form.
        private static readonly Dictionary<string, string[]> vowels = new Dictionary<string, string[]>
        {
            { "AA", new[] { "ɑː", "ɑ" } }, { "AE", new[] { "æ", "æ" } }, { "AH", new[] { "ʌ", "ə" } }, { "AO", new[] { "ɔː", "ɔ" } },
            { "AW", new[] { "aʊ", "aʊ" } }, { "AY", new[] { "aɪ", "aɪ" } }, { "EH", new[] { "e", "e" } }, { "ER", new[] { "ɝː", "ɚ" } },
            { "EY", new[] { "eɪ", "eɪ" } }, { "IH", new[] { "ɪ", "ɪ" } }, { "IY", new[] { "iː", "i" } }, { "OW", new[] { "oʊ", "oʊ" } },
            { "OY", new[] { "ɔɪ", "ɔɪ" } }, { "UH", new[] { "ʊ", "ʊ" } }, { "UW", new[] { "uː", "u" } }
        };
        // Consonant clusters that may begin an English syllable; stress marks go before the longest one.
        private static readonly HashSet<string> clusters = new HashSet<string>
        {
            "P L", "B L", "K L", "G L", "F L", "S L", "P R", "B R", "T R", "D R", "K R", "G R", "F R", "TH R", "SH R",
            "S P", "S T", "S K", "S M", "S N", "S W", "S F", "T W", "D W", "K W", "G W", "TH W",
            "P Y", "B Y", "K Y", "G Y", "M Y", "F Y", "V Y", "HH Y", "N Y",
            "S P L", "S P R", "S T R", "S K R", "S K W", "S P Y", "S K Y"
        };

        private static bool LegalOnset(string[] phones, int start, int end)
        {
            if (end - start == 1) return phones[start] != "NG";
            return clusters.Contains(string.Join(" ", phones, start, end - start));
        }

        internal static string ToIpa(string arpabet)
        {
            string[] tokens = arpabet.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var bases = new string[tokens.Length];
            var stress = new int[tokens.Length];
            int vowelCount = 0;
            for (int i = 0; i < tokens.Length; i++)
            {
                string t = tokens[i];
                char last = t[t.Length - 1];
                if (last >= '0' && last <= '2') { bases[i] = t.Substring(0, t.Length - 1); stress[i] = last - '0'; vowelCount++; }
                else { bases[i] = t; stress[i] = -1; }
            }
            var marks = new string[tokens.Length + 1];
            if (vowelCount > 1)
            {
                for (int i = 0; i < tokens.Length; i++)
                {
                    if (stress[i] != 1 && stress[i] != 2) continue;
                    int start = i;
                    while (start > 0 && stress[start - 1] < 0 && LegalOnset(bases, start - 1, i)) start--;
                    marks[start] = stress[i] == 1 ? "ˈ" : "ˌ";
                }
            }
            var text = new StringBuilder();
            for (int i = 0; i < tokens.Length; i++)
            {
                if (marks[i] != null) text.Append(marks[i]);
                string value;
                string[] vowel;
                if (stress[i] >= 0 && vowels.TryGetValue(bases[i], out vowel)) text.Append(stress[i] == 0 ? vowel[1] : vowel[0]);
                else if (consonants.TryGetValue(bases[i], out value)) text.Append(value);
                else text.Append(bases[i].ToLowerInvariant());
            }
            return text.ToString();
        }

        private static readonly Regex candidate = new Regex(@"^[A-Za-z][A-Za-z'’\-]*(?:\s+[A-Za-z][A-Za-z'’\-]*){0,3}$");

        /// <summary>A short English word or phrase, trimmed of surrounding punctuation; null if the text is not one.</summary>
        internal static string Candidate(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > 80) return null;
            string value = Regex.Replace(text.Trim(), @"\s+", " ");
            value = value.Trim('"', '\'', '“', '”', '‘', '’', '(', ')', '[', ']', '{', '}', ',', '.', ';', ':', '!', '?', '-', '—', '–', ' ');
            return value.Length > 0 && value.Length <= 60 && candidate.IsMatch(value) ? value : null;
        }

        private static string[] Find(Dictionary<string, string> dictionary, string word)
        {
            string key = word.ToLowerInvariant().Replace('’', '\'');
            string found;
            if (dictionary.TryGetValue(key, out found)
                || (key.EndsWith("'s") && dictionary.TryGetValue(key.Substring(0, key.Length - 2), out found))
                || (key.EndsWith("'") && dictionary.TryGetValue(key.TrimEnd('\''), out found)))
                return found.Split('|');
            return null;
        }

        internal static PhoneticResult Lookup(Dictionary<string, string> dictionary, string text)
        {
            string value = Candidate(text);
            if (value == null) return null;
            string[] words = value.Split(' ');
            var result = new PhoneticResult { Text = value, Complete = true, Source = "美式 · CMU 词典" };
            if (words.Length == 1 && value.IndexOf('-') < 0)
            {
                var found = Find(dictionary, value);
                if (found == null) { result.Complete = false; return result; }
                var variants = new List<string>();
                foreach (string phones in found)
                {
                    string ipa = "/" + ToIpa(phones) + "/";
                    if (!variants.Contains(ipa)) variants.Add(ipa);
                    if (variants.Count == 3) break;
                }
                result.Ipa = string.Join("  ", variants);
                return result;
            }
            // Phrases and hyphenated compounds: first pronunciation of each part.
            var parts = new List<string>();
            foreach (string word in words)
            {
                var pieces = new List<string>();
                foreach (string piece in word.Split(new[] { '-' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var found = Find(dictionary, piece);
                    if (found == null) { pieces.Add("?"); result.Complete = false; }
                    else pieces.Add(ToIpa(found[0]));
                }
                parts.Add(string.Join("-", pieces));
            }
            result.Ipa = "/" + string.Join(" ", parts) + "/";
            if (!result.Complete) result.Source = "部分词未收录";
            return result;
        }

        private static readonly Regex modelIpa = new Regex(@"/[^/\r\n]{1,60}/");
        internal static string CleanModelAnswer(string answer)
        {
            if (string.IsNullOrWhiteSpace(answer)) return null;
            var match = modelIpa.Match(answer);
            if (!match.Success) return null;
            string value = match.Value;
            if (value == "/?/" || Regex.IsMatch(value, @"[㐀-鿿0-9<>{}=]")) return null;
            return value;
        }
    }
}
