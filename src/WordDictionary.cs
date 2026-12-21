using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;

namespace Shici
{
    internal sealed class WordEntry
    {
        internal string Word, Phonetic, Exchange;
        internal string[] Meanings;
        internal string BaseOf; // Set when the clicked word is an inflected form reached through a pointer or ECDICT's lemma field.
    }

    /// <summary>
    /// Offline English-Chinese meanings from ECDICT (data/ecdict-lite.tsv.gz, MIT; built by tools/build-ecdict.py).
    /// The decompressed file stays as UTF-8 bytes with a line index and is searched in place,
    /// which keeps about 10 MB resident instead of hundreds of thousands of strings.
    /// </summary>
    internal sealed class WordDictionary
    {
        internal const string ResourceName = "Shici.ecdict-lite.tsv.gz";
        private static Task<WordDictionary> loading;
        private static readonly object gate = new object();
        private readonly byte[] data;
        private readonly int[] lines;

        internal int Count { get { return lines.Length; } }

        private WordDictionary(byte[] data)
        {
            this.data = data;
            var starts = new List<int>(170000);
            for (int i = 0; i < data.Length; i++)
                if ((i == 0 || data[i - 1] == (byte)'\n') && data[i] != (byte)'\n') starts.Add(i);
            lines = starts.ToArray();
        }

        internal static void Preload() { Load(); }

        internal static Task<WordDictionary> Load()
        {
            lock (gate)
            {
                if (loading == null || loading.IsFaulted)
                    loading = Task.Run(() =>
                    {
                        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName))
                        {
                            if (stream == null) throw new InvalidOperationException("程序缺少英汉词典资源。");
                            return Parse(stream);
                        }
                    });
                return loading;
            }
        }

        internal static WordDictionary Parse(Stream compressed)
        {
            using (var gzip = new GZipStream(compressed, CompressionMode.Decompress))
            using (var memory = new MemoryStream())
            {
                gzip.CopyTo(memory);
                return new WordDictionary(memory.ToArray());
            }
        }

        private static byte Lower(byte b) { return b >= (byte)'A' && b <= (byte)'Z' ? (byte)(b + 32) : b; }

        /// <summary>Compares the key of line <paramref name="index"/> with an ASCII query, ignoring case.</summary>
        private int CompareKey(int index, byte[] query)
        {
            int p = lines[index];
            for (int i = 0; ; i++, p++)
            {
                bool keyEnd = p >= data.Length || data[p] == (byte)'\t' || data[p] == (byte)'\n';
                bool queryEnd = i >= query.Length;
                if (keyEnd || queryEnd) return keyEnd && queryEnd ? 0 : keyEnd ? -1 : 1;
                int diff = Lower(data[p]) - Lower(query[i]);
                if (diff != 0) return diff;
            }
        }

        private string Line(int index)
        {
            int start = lines[index], end = start;
            while (end < data.Length && data[end] != (byte)'\n') end++;
            return Encoding.UTF8.GetString(data, start, end - start);
        }

        /// <summary>All lines whose key equals <paramref name="word"/> ignoring case; exact-case lines first.</summary>
        private List<string> Raw(string word)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(word) || word.Length > 60) return result;
            foreach (char c in word) if (c > 127) return result;
            byte[] query = Encoding.ASCII.GetBytes(word);
            int low = 0, high = lines.Length - 1, found = -1;
            while (low <= high)
            {
                int mid = (low + high) >> 1;
                int cmp = CompareKey(mid, query);
                if (cmp == 0) { found = mid; high = mid - 1; } // leftmost match
                else if (cmp < 0) low = mid + 1;
                else high = mid - 1;
            }
            if (found < 0) return result;
            for (int i = found; i < lines.Length && CompareKey(i, query) == 0; i++) result.Add(Line(i));
            result.Sort((a, b) => (a.StartsWith(word + "\t", StringComparison.Ordinal) ? 0 : 1) - (b.StartsWith(word + "\t", StringComparison.Ordinal) ? 0 : 1));
            return result;
        }

        private static WordEntry FromLine(string line)
        {
            string[] f = line.Split('\t');
            if (f.Length < 3) return null;
            var meanings = new List<string>();
            var web = new List<string>();
            foreach (string part in f[2].Split(new[] { "\\n" }, StringSplitOptions.RemoveEmptyEntries))
            {
                string value = part.Trim();
                if (value.Length == 0) continue;
                if (value.StartsWith("[网络]", StringComparison.Ordinal)) web.Add(value); else meanings.Add(value);
            }
            meanings.AddRange(web); // Web senses are the least reliable; show them last.
            return new WordEntry { Word = f[0], Phonetic = f[1], Meanings = meanings.ToArray(), Exchange = f.Length > 3 ? f[3] : "" };
        }

        internal WordEntry Find(string word)
        {
            if (string.IsNullOrWhiteSpace(word)) return null;
            string key = word.Trim().Replace('’', '\'');
            var raw = Raw(key);
            if (raw.Count == 0 && key.EndsWith("'s", StringComparison.OrdinalIgnoreCase)) raw = Raw(key.Substring(0, key.Length - 2));
            if (raw.Count == 0) return null;
            string[] f = raw[0].Split('\t');
            if (f.Length == 2 && f[1].StartsWith("@", StringComparison.Ordinal))
            {
                string baseWord = f[1].Substring(1);
                foreach (string line in Raw(baseWord))
                {
                    var entry = FromLine(line);
                    if (entry != null) { entry.BaseOf = f[0]; return entry; }
                }
                return null;
            }
            return FromLine(raw[0]);
        }

        /// <summary>Base word from ECDICT's exchange field ("0:run/1:i"), or null when the entry is itself the base.</summary>
        internal static string Lemma(WordEntry entry)
        {
            if (entry == null || string.IsNullOrEmpty(entry.Exchange)) return null;
            foreach (string part in entry.Exchange.Split('/'))
                if (part.StartsWith("0:", StringComparison.Ordinal) && part.Length > 2) return part.Substring(2);
            return null;
        }

        /// <summary>
        /// ECDICT's phonetics are British and use the older Chinese-textbook (DJ) notation with ASCII stand-ins:
        /// ' and , for stress, : for length, Cyrillic ә for schwa, ei/ai/au/əu/ɔi for diphthongs and bare i/u for ɪ/ʊ.
        /// Converted to the same IPA style as the CMU pronunciations.
        /// </summary>
        internal static string Ipa(string phonetic)
        {
            if (string.IsNullOrWhiteSpace(phonetic)) return null;
            string value = phonetic.Trim().Replace('\'', 'ˈ').Replace(',', 'ˌ').Replace(':', 'ː').Replace('ә', 'ə').Replace('g', 'ɡ').Replace('ε', 'e');
            value = value.Replace("ei", "eɪ").Replace("ai", "aɪ").Replace("ɔi", "ɔɪ").Replace("au", "aʊ").Replace("əu", "əʊ")
                .Replace("iə", "ɪə").Replace("uə", "ʊə").Replace("eə", "eə");
            value = System.Text.RegularExpressions.Regex.Replace(value, "i(?!ː)", "ɪ");
            value = System.Text.RegularExpressions.Regex.Replace(value, "u(?!ː)", "ʊ");
            return "/" + value + "/";
        }
    }
}
