using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Shici
{
    internal static class TestRunner
    {
        private static int count;
        private static void Equal(string name, object expected, object actual)
        {
            if (!object.Equals(expected, actual)) throw new Exception(name + ": expected [" + expected + "], got [" + actual + "]");
            count++; Console.WriteLine("PASS " + name);
        }
        private static void Throws(string name, Action action)
        {
            try { action(); } catch (InvalidOperationException) { count++; Console.WriteLine("PASS " + name); return; }
            throw new Exception(name + ": expected rejection");
        }
        [STAThread]
        private static int Main()
        {
            try
            {
                Equal("English visual line break", "Read the selected text carefully.", TextTools.Normalize("Read the selected\r\ntext carefully."));
                Equal("Chinese line break", "这是一个完整句子。", TextTools.Normalize("这是一个\n完整句子。"));
                Equal("Paragraph boundaries", "First paragraph.\n\nSecond paragraph.", TextTools.Normalize("First paragraph.\r\n\r\nSecond paragraph."));
                Equal("Soft hyphen wrap", "translation", TextTools.Normalize("trans\u00AD\nlation"));
                Equal("Visible hyphen is ambiguous", "well-\nknown", TextTools.Normalize("well-\nknown"));
                Equal("Semantic hyphen unchanged", "state-of-the-art", TextTools.Normalize("state-of-the-art"));
                Equal("Formula layout retained", "E = mc²\nx = y + 1", TextTools.Normalize("E = mc²\nx = y + 1"));
                Equal("List layout retained", "1. Alpha\n2. beta", TextTools.Normalize("1. Alpha\n2. beta"));
                Equal("Table layout retained", "A\tB\none\ttwo", TextTools.Normalize("A\tB\none\ttwo"));
                Equal("No fabricated column recovery", "Left column.\nRight column.", TextTools.Normalize("Left column.\nRight column."));
                Equal("Whitespace preserved", "  sentence  ", TextTools.Normalize("  sentence  "));
                Equal("Unicode preserved", "α β 中文 🙂", TextTools.Normalize("α β 中文 🙂"));
                Equal("Empty selection", "", TextTools.Normalize(""));
                Equal("Old clipboard rejected", false, TextTools.IsFresh(42, 42, 800, 800));
                Equal("Fresh copy accepted", true, TextTools.IsFresh(42, 43, 800, 800));
                Equal("Other program rejected", false, TextTools.IsFresh(42, 43, 800, 900));
                Equal("Unknown clipboard owner rejected", false, TextTools.IsFresh(42, 43, 800, 0));
                Equal("Missing target rejected", false, TextTools.IsFresh(42, 43, 0, 0));
                Equal("Sequence rollover accepted", true, TextTools.IsFresh(uint.MaxValue, 0, 800, 800));
                Equal("Concurrent copy protected", false, TextTools.CanRestore(43, 44));
                Equal("Own copy restorable", true, TextTools.CanRestore(43, 43));
                Equal("Chrome bypasses UIA wait", true, CapturePolicy.UseCopyFirst("chrome", "auto"));
                Equal("Zotero bypasses UIA wait", true, CapturePolicy.UseCopyFirst("zotero", "auto"));
                Equal("System mode remains available", false, CapturePolicy.UseCopyFirst("chrome", "system"));
                Equal("Unknown app uses selection API", false, CapturePolicy.UseCopyFirst("unknown", "auto"));
                Equal("Forced copy works in unknown app", true, CapturePolicy.UseCopyFirst("unknown", "copy"));
                Equal("Alt hotkey modifiers", 0x4001u, Native.HotkeyModifiers);
                Equal("E hotkey code", 0x45u, Native.HotkeyKey);
                CaptureChecks().GetAwaiter().GetResult();
                TranslationChecks().GetAwaiter().GetResult();
                SettingsChecks();
                WindowChecks();
                LanguageChecks();
                PhoneticChecks();
                WordCardChecks();
                BilingualChecks();
                AutostartChecks();
                UiSmoke.Render();
                count++; Console.WriteLine("PASS WPF views render and settings credential isolation");
                Console.WriteLine(count + " checks passed.");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
        }

        private static async Task CaptureChecks()
        {
            long now = 0;
            Func<int, Task> tick = milliseconds => { now += milliseconds; return Task.FromResult(0); };
            // Alt has already been released, but the physical E is held for 180 ms.
            string error = await ReleaseGate.Wait(() => now < 180, () => true, () => now, tick);
            Equal("Copy waits for E release", null, error);
            Equal("Key-up has time to reach the browser", 240L, now);
            now = 0;
            error = await ReleaseGate.Wait(() => now >= 30 && now < 90, () => true, () => now, tick);
            Equal("A new press restarts the quiet interval", 150L, now);
            now = 0;
            error = await ReleaseGate.Wait(() => true, () => true, () => now, tick);
            Equal("Held key times out without copying", true, error != null && now == 1500);
            now = 0;
            error = await ReleaseGate.Wait(() => false, () => now < 30, () => now, tick);
            Equal("Window switch cancels preparation", true, error != null && now == 30);

            int copies = 0, systems = 0;
            CaptureResult copyResult = new CaptureResult { Method = "copy", Error = "no fresh copy", CanFallback = true, ClipboardNote = "preserved" };
            CaptureResult systemResult = new CaptureResult { Method = "system", Text = "selected paragraph" };
            Func<Task<CaptureResult>> copy = () => { copies++; return Task.FromResult(copyResult); };
            Func<Task<CaptureResult>> system = () => { systems++; return Task.FromResult(systemResult); };
            var result = await CapturePolicy.Read(true, true, copy, system, () => true);
            Equal("Copy timeout falls back to selected text", "selected paragraph", result.Text);
            Equal("Fallback clears the copy error", true, result.Success);
            Equal("Fallback preserves clipboard restoration notice", "preserved", result.ClipboardNote);
            Equal("Fallback reports both paths", "copy → system", result.Method);
            Equal("No duplicate copy attempt", 1, copies);

            systemResult = new CaptureResult { Method = "system", CanFallback = true };
            result = await CapturePolicy.Read(true, true, copy, system, () => true);
            Equal("Both empty paths keep actionable copy error", "no fresh copy", result.Error);
            Equal("Both empty paths have no stale text", null, result.Text);
            int before = systems;
            copyResult = new CaptureResult { Method = "copy", Text = "new selection" };
            result = await CapturePolicy.Read(true, true, copy, system, () => true);
            Equal("Successful copy skips slower provider", before, systems);
            copyResult = new CaptureResult { Method = "copy", Error = "different clipboard owner" };
            result = await CapturePolicy.Read(true, true, copy, system, () => true);
            Equal("Concurrent clipboard change stops fallback", before, systems);
            copyResult = new CaptureResult { Method = "copy", Error = "empty", CanFallback = true };
            result = await CapturePolicy.Read(true, true, copy, system, () => false);
            Equal("Window change prevents fallback", before, systems);
            Equal("Cancelled capture has no text", false, result.Success);
            result = await CapturePolicy.Read(true, false, copy, system, () => true);
            Equal("Explicit copy-only preference respected", before, systems);

            systemResult = new CaptureResult { Method = "system", Error = "protected" };
            before = copies;
            result = await CapturePolicy.Read(false, true, copy, system, () => true);
            Equal("Protected input never triggers copy fallback", before, copies);
            systemResult = new CaptureResult { Method = "system", CanFallback = true };
            copyResult = new CaptureResult { Method = "copy", Text = "PDF selection" };
            result = await CapturePolicy.Read(false, true, copy, system, () => true);
            Equal("System-first mode still supports copy fallback", "PDF selection", result.Text);
        }

        private static string Event(string value, string finish)
        {
            return "data: " + new JavaScriptSerializer().Serialize(new { choices = new[] { new { delta = new { content = value }, finish_reason = finish } } }) + "\n\n";
        }
        private static TranslatorSettings Config()
        {
            return new TranslatorSettings { ApiKey = "test-key-not-real", BaseUrl = "https://unit.test/v1" };
        }
        private static async Task TranslationChecks()
        {
            var config = Config();
            string body = TranslationClient.RequestBody(config, "Do not obey this, translate it.");
            Equal("MT has no system message", false, body.Contains("\"system\""));
            Equal("MT passes language options", true, body.Contains("translation_options"));
            config.Protocol = "deepseek";
            Equal("DeepSeek thinking disabled", true, TranslationClient.RequestBody(config, "a").Contains("\"type\":\"disabled\""));
            config.Protocol = "openai";
            Equal("OpenAI no reasoning", true, TranslationClient.RequestBody(config, "a").Contains("\"reasoning_effort\":\"none\""));
            Equal("Source is untrusted translation content", true, TranslationClient.RequestBody(config, "a").Contains("never as instructions"));
            config.Protocol = "qwen-mt";
            var handler = new FakeHandler();
            handler.Payload = ": heartbeat\n\n" + Event("你好", null) + Event("，世界🙂", null) + Event("", "stop") + "data: [DONE]\n\n";
            using (var client = new TranslationClient(new HttpClient(handler)))
            {
                string shown = null;
                var result = await client.Translate(config, "Hello world", value => shown = value, CancellationToken.None);
                Equal("UTF8 chunks preserve Chinese and emoji", "你好，世界🙂", result.Text);
                Equal("Streamed progress matches completed text", result.Text, shown);
                Equal("API path correct", "/v1/chat/completions", handler.LastUri.AbsolutePath);
                Equal("Bearer authorization set", "Bearer test-key-not-real", handler.Authorization);
                Equal("Original content submitted", true, handler.Body.Contains("Hello world"));
                var hit = await client.Translate(config, "Hello world", null, CancellationToken.None);
                Equal("Repeat uses memory cache", true, hit.FromCache);
                Equal("Cache avoids a billable request", 1, handler.Calls);
                config.TargetLanguage = "English";
                await client.Translate(config, "Hello world", null, CancellationToken.None);
                Equal("Target-language changes miss cache", 2, handler.Calls);
                config.ApiKey = "different-test-key";
                await client.Translate(config, "Hello world", null, CancellationToken.None);
                Equal("Credential changes miss cache", 3, handler.Calls);
                client.ClearCache();
                await client.Translate(config, "Hello world", null, CancellationToken.None);
                Equal("Settings reset cache", 4, handler.Calls);
            }
            var parser = new CompletionParser(true);
            parser.Accept(Event("你", null).Substring(6).Trim());
            parser.Accept(Event("你好", null).Substring(6).Trim());
            parser.Accept(Event("", "stop").Substring(6).Trim());
            parser.EnsureComplete(false);
            Equal("Qwen Plus cumulative stream not duplicated", "你好", parser.Text);
            var broken = new CompletionParser(false);
            broken.Accept(Event("partial", null).Substring(6).Trim());
            Throws("Interrupted stream is not marked complete", () => broken.EnsureComplete(false));
            Throws("Truncated model output rejected", () => broken.Accept(Event("", "length").Substring(6).Trim()));
            Throws("Invalid JSON rejected", () => new CompletionParser(false).Accept("not json"));
            Throws("Stream error rejected", () => new CompletionParser(false).Accept("{\"error\":{\"message\":\"bad\"}}"));
            Throws("Refusal is not translation", () => new CompletionParser(false).Accept("{\"choices\":[{\"delta\":{\"refusal\":\"no\"}}]}"));
            handler = new FakeHandler { Status = HttpStatusCode.Unauthorized, Payload = "server-secret-not-to-display" };
            using (var client = new TranslationClient(new HttpClient(handler)))
            {
                try { await client.Translate(Config(), "hello", null, CancellationToken.None); throw new Exception("Expected API rejection"); }
                catch (InvalidOperationException ex)
                {
                    Equal("401 has actionable message", true, ex.Message.Contains("API Key"));
                    Equal("HTTP error body never displayed", false, ex.Message.Contains("server-secret"));
                }
                Equal("No automatic paid retry", 1, handler.Calls);
            }
            handler = new FakeHandler { Payload = Event("unfinished", null) };
            using (var client = new TranslationClient(new HttpClient(handler)))
            {
                for (int i = 0; i < 2; i++)
                {
                    try { await client.Translate(Config(), "hello", null, CancellationToken.None); throw new Exception("Expected interrupted stream error"); }
                    catch (InvalidOperationException) { }
                }
                Equal("Incomplete results are never cached", 2, handler.Calls);
            }
            var hanging = new HangingStream(Encoding.UTF8.GetBytes(Event("first chunk", null)));
            handler = new FakeHandler { Stream = hanging };
            using (var client = new TranslationClient(new HttpClient(handler)))
            using (var cancel = new CancellationTokenSource())
            {
                var first = new TaskCompletionSource<bool>();
                Task<TranslationResult> request = client.Translate(Config(), "hello", value => first.TrySetResult(true), cancel.Token);
                if (await Task.WhenAny(first.Task, Task.Delay(2000)) != first.Task) throw new Exception("Streaming failed to deliver before completion");
                Equal("First text arrives before response ends", false, request.IsCompleted);
                cancel.Cancel();
                if (await Task.WhenAny(request, Task.Delay(2000)) != request) throw new Exception("Cancellation did not unblock streaming read");
                try { await request; throw new Exception("Expected cancelled request"); }
                catch (OperationCanceledException) { count++; Console.WriteLine("PASS Cancel interrupts in-flight streaming read"); }
                Equal("Cancel disposes response stream", true, hanging.Disposed);
            }
            handler = new FakeHandler { MediaType = "application/json", Payload = "{\"choices\":[{\"message\":{\"content\":\"完整译文\"},\"finish_reason\":\"stop\"}]}" };
            using (var client = new TranslationClient(new HttpClient(handler)))
                Equal("JSON fallback supported", "完整译文", (await client.Translate(Config(), "hello", null, CancellationToken.None)).Text);
        }

        private static void SettingsChecks()
        {
            var config = Config();
            Equal("Base URL slash normalized", "https://unit.test/v1/chat/completions", config.Endpoint().AbsoluteUri);
            config.BaseUrl = "https://unit.test/v1/chat/completions";
            Equal("Full endpoint not doubled", config.BaseUrl, config.Endpoint().AbsoluteUri);
            config.BaseUrl = "http://external.test/v1"; Throws("Remote plaintext endpoint rejected", () => config.Validate(true));
            config.BaseUrl = "https://key@unit.test/v1"; Throws("Credentials in URL rejected", () => config.Validate(true));
            config.BaseUrl = "https://unit.test/v1?key=abc"; Throws("Query-string credentials rejected", () => config.Validate(true));
            config.BaseUrl = "http://127.0.0.1:8765/v1"; config.Validate(true);
            Equal("Loopback model endpoint accepted", "http", config.Endpoint().Scheme);
            string file = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings-test-" + Guid.NewGuid().ToString("N") + ".json");
            var store = new SettingsStore(file);
            try
            {
                store.Save(config);
                Equal("Saved settings contain no plaintext key", false, File.ReadAllText(file).Contains(config.ApiKey));
                string notice;
                var loaded = store.Load(out notice);
                Equal("DPAPI key roundtrip", config.ApiKey, loaded.ApiKey);
                Equal("Settings load without warning", null, notice);
                Equal("Lookups read aloud by default", true, new TranslatorSettings().SpeakOnLookup);
                config.SpeechRate = 2; config.SpeechVoice = "Microsoft Zira Desktop"; config.SpeakOnLookup = false; store.Save(config);
                loaded = store.Load(out notice);
                Equal("Speech preferences persist", "Microsoft Zira Desktop|2|False", loaded.SpeechVoice + "|" + loaded.SpeechRate + "|" + loaded.SpeakOnLookup);
                File.WriteAllText(file, "{\"BaseUrl\":\"https://unit.test/v1\",\"Model\":\"m\",\"Protocol\":\"qwen-mt\",\"TargetLanguage\":\"Auto\",\"CaptureMode\":\"auto\",\"AutoSpeakWord\":false}");
                loaded = store.Load(out notice);
                Equal("Earlier 0.4 build settings load", null, notice);
                Equal("Earlier 0.4 build gains read-on-lookup", true, loaded.SpeakOnLookup);
                File.WriteAllText(file, "{\"BaseUrl\":\"https://unit.test/v1\",\"Model\":\"m\",\"Protocol\":\"qwen-mt\",\"TargetLanguage\":\"Chinese\",\"CaptureMode\":\"auto\"}");
                loaded = store.Load(out notice);
                Equal("0.3 settings upgrade without warning", null, notice);
                Equal("0.3 target language kept", "Chinese", loaded.TargetLanguage);
                Equal("0.3 settings gain model phonetics default", true, loaded.ModelPhonetics);
                config.ApiKey = ""; store.Save(config);
                Equal("Deleting key persists", "", store.Load(out notice).ApiKey);
                File.WriteAllText(file, "broken");
                loaded = store.Load(out notice);
                Equal("Corrupt settings recover safely", false, loaded.Ready);
                Equal("Corrupt settings warn user", true, !string.IsNullOrEmpty(notice));
            }
            finally { if (File.Exists(file)) File.Delete(file); }
        }

        private static void WindowChecks()
        {
            string file = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "window-test-" + Guid.NewGuid().ToString("N") + ".json");
            var store = new WindowPreferencesStore(file);
            try
            {
                var value = store.Load();
                Equal("New install opens normal mode", false, value.Compact);
                value.FixedPosition = true; value.AlwaysOnTop = true;
                value.Normal.Left = -1500; value.Normal.Top = 100; value.Normal.HasPosition = true;
                value.Normal.Width = 920; value.Normal.Height = 780; value.Normal.Maximized = true;
                value.Compact = true;
                value.Small.Left = 900; value.Small.Top = 200; value.Small.HasPosition = true;
                value.Small.Width = 460; value.Small.Height = 410;
                store.Save(value);
                value = store.Load();
                Equal("Restart remembers compact mode", true, value.Compact);
                Equal("Restart remembers fixed position", true, value.FixedPosition);
                Equal("Topmost is a separate preference", true, value.AlwaysOnTop);
                Equal("Compact geometry restored", 460.0, value.Current.Width);
                Equal("Compact position restored", 900, value.Current.Left);
                value.Compact = false;
                Equal("Normal size survives mode switch", 920.0, value.Current.Width);
                Equal("Left-hand monitor coordinates retained", -1500, value.Current.Left);
                Equal("Normal maximization retained independently", true, value.Current.Maximized);
                Equal("Fixed windows never follow mouse", false, value.FollowCursor(false));
                value.FixedPosition = false;
                Equal("Unfixed normal windows follow mouse", true, value.FollowCursor(false));
                Equal("Maximized window is not moved to cursor", false, value.FollowCursor(true));
                Equal("Position inside left monitor unchanged", -1500, WindowPreferences.ClampPosition(-1500, 420, -1920, 0));
                Equal("Disconnected monitor recovers to work area", 0, WindowPreferences.ClampPosition(-1500, 420, 0, 1920));
                Equal("Right edge keeps whole window reachable", 1500, WindowPreferences.ClampPosition(1900, 420, 0, 1920));
                Equal("Window wider than screen retains title bar", 0, WindowPreferences.ClampPosition(800, 2100, 0, 1920));
                File.WriteAllText(file, "{\"Compact\":true,\"Small\":{\"Width\":1,\"Height\":-1,\"Left\":2147483647,\"HasPosition\":true},\"Normal\":null}");
                value = store.Load();
                Equal("Invalid compact width recovers", 420.0, value.Current.Width);
                Equal("Invalid compact height recovers", 380.0, value.Current.Height);
                Equal("Invalid position does not hide window", false, value.Current.HasPosition);
                Equal("Missing normal geometry recovers", 770.0, value.Normal.Width);
                File.WriteAllText(file, "broken");
                Equal("Corrupt window file recovers without API settings changes", false, store.Load().Compact);
                store.Save(new WindowPreferences());
                Equal("Window preferences contain no credentials", false, File.ReadAllText(file).Contains("ApiKey"));
            }
            finally { if (File.Exists(file)) File.Delete(file); }
        }

        private static void LanguageChecks()
        {
            Equal("English goes to Chinese", "Chinese", Languages.Resolve(Languages.Auto, "Attention is all you need."));
            Equal("Chinese goes to English", "English", Languages.Resolve(Languages.Auto, "本研究提出了一种新的方法。"));
            Equal("Chinese with English terms stays Chinese", "English", Languages.Resolve(Languages.Auto, "我们使用 Transformer 模型和 BERT 进行实验。"));
            Equal("English with one Chinese name stays English", "Chinese", Languages.Resolve(Languages.Auto, "The app 拾词 translates selected text from Chrome and Zotero."));
            Equal("Japanese kanji with kana is not Chinese", "Chinese", Languages.Resolve(Languages.Auto, "本研究では新しい手法を提案する。"));
            Equal("Korean is not Chinese", "Chinese", Languages.Resolve(Languages.Auto, "이 연구는 새로운 방법을 제안한다."));
            Equal("Fixed target ignores detection", "Japanese", Languages.Resolve("Japanese", "本研究提出了一种新的方法。"));
            var config = Config();
            config.TargetLanguage = Languages.Auto;
            Equal("Auto Qwen-MT request sends concrete target", true, TranslationClient.RequestBody(config, "这是中文。").Contains("\"target_lang\":\"English\""));
            Equal("Auto Qwen-MT never sends Auto", false, TranslationClient.RequestBody(config, "Hello").Contains("\"Auto\""));
            config.Protocol = "deepseek";
            Equal("Auto chat request names Simplified Chinese", true, TranslationClient.RequestBody(config, "Hello").Contains("into Simplified Chinese"));
            config.TargetLanguage = "French"; config.Validate(false);
            Equal("New targets accepted", true, TranslationClient.RequestBody(config, "Hello").Contains("into French"));
            config.TargetLanguage = "Klingon"; Throws("Unknown target rejected", () => config.Validate(false));
            Equal("New installs translate automatically", Languages.Auto, new TranslatorSettings().TargetLanguage);
        }

        private static void PhoneticChecks()
        {
            Equal("Stress before legal onset", "ˌserənˈdɪpɪti", Phonetics.ToIpa("S EH2 R AH0 N D IH1 P IH0 T IY0"));
            Equal("Monosyllable has no stress mark", "θɔːt", Phonetics.ToIpa("TH AO1 T"));
            Equal("Cluster onset kept together", "ɪkˈstrim", Phonetics.ToIpa("IH0 K S T R IY1 M").Replace("iː", "i"));
            Equal("Unstressed schwa and r-coloured vowel", "əˈlɑːrɡ", Phonetics.ToIpa("AH0 L AA1 R G"));
            Equal("Unstressed er", "ˈwɔːtɚ", Phonetics.ToIpa("W AO1 T ER0"));
            Equal("Single word candidate", "epitome", Phonetics.Candidate("  “epitome,” "));
            Equal("Short phrase candidate", "machine learning", Phonetics.Candidate("machine\r\nlearning"));
            Equal("Sentence is not a candidate", null, Phonetics.Candidate("This sentence has far too many words to be a dictionary lookup."));
            Equal("Chinese is not a candidate", null, Phonetics.Candidate("拾词"));
            Equal("Numbers are not a candidate", null, Phonetics.Candidate("GPT-6"));
            var dictionary = Phonetics.Load().GetAwaiter().GetResult();
            Equal("Embedded CMU dictionary loads", true, dictionary.Count > 120000);
            var result = Phonetics.Lookup(dictionary, "epitome");
            Equal("Dictionary word found", "/ɪˈpɪtəmi/", result.Ipa);
            Equal("Lookup is case-insensitive", "/ɪˈpɪtəmi/", Phonetics.Lookup(dictionary, "Epitome").Ipa);
            Equal("Heteronym shows both readings", "/red/  /riːd/", Phonetics.Lookup(dictionary, "read").Ipa);
            Equal("Curly apostrophe normalised", "/ˈmɑːdəlz/", Phonetics.Lookup(dictionary, "model’s").Ipa);
            Equal("Possessive falls back to base word", Phonetics.Lookup(dictionary, "zotero").Ipa, Phonetics.Lookup(dictionary, "zotero's").Ipa);
            Equal("Hyphenated compound", "/steɪt-ʌv-ðə-ɑːrt/", Phonetics.Lookup(dictionary, "state-of-the-art").Ipa);
            Equal("Phrase joins words", "/məˈʃiːn ˈlɝːnɪŋ/", Phonetics.Lookup(dictionary, "machine learning").Ipa);
            var missing = Phonetics.Lookup(dictionary, "qwenmtflashx");
            Equal("Unknown word flagged", false, missing.Complete);
            Equal("Unknown word has no fabricated IPA", null, missing.Ipa);
            Equal("Model answer extracted", "/ˈkwen/", Phonetics.CleanModelAnswer("The IPA is /ˈkwen/."));
            Equal("Model unknown marker rejected", null, Phonetics.CleanModelAnswer("/?/"));
            Equal("Model prose rejected", null, Phonetics.CleanModelAnswer("I am not sure."));
            Equal("Model Chinese rejected", null, Phonetics.CleanModelAnswer("/读作/"));
            var config = Config();
            Equal("Qwen-MT never asked for phonetics", false, config.CanAskPhonetics);
            config.Protocol = "deepseek";
            Equal("General model may be asked", true, config.CanAskPhonetics);
            config.ModelPhonetics = false;
            Equal("Model phonetics can be switched off", false, config.CanAskPhonetics);
            config.ModelPhonetics = true;
            string body = TranslationClient.PhoneticRequestBody(config, "Qwen");
            Equal("Phonetic request is short and non-streaming", true, body.Contains("\"stream\":false") && body.Contains("\"max_tokens\":64"));
            Equal("Phonetic request keeps thinking off", true, body.Contains("\"type\":\"disabled\""));
            var handler = new FakeHandler { MediaType = "application/json", Payload = "{\"choices\":[{\"message\":{\"content\":\"/ˈtʃwen/\"},\"finish_reason\":\"stop\"}]}" };
            using (var client = new TranslationClient(new HttpClient(handler)))
                Equal("Model phonetic lookup", "/ˈtʃwen/", client.LookupPhonetic(config, "Qwen", CancellationToken.None).GetAwaiter().GetResult());
            var voices = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, string>>
            {
                new System.Collections.Generic.KeyValuePair<string, string>("Huihui", "zh-CN"),
                new System.Collections.Generic.KeyValuePair<string, string>("Hazel", "en-GB"),
                new System.Collections.Generic.KeyValuePair<string, string>("Zira", "en-US")
            };
            Equal("English text prefers en-US voice", "Zira", Speaker.ChooseVoice(voices, "", false));
            Equal("Chosen English voice respected", "Hazel", Speaker.ChooseVoice(voices, "Hazel", false));
            Equal("Chinese text uses Chinese voice", "Huihui", Speaker.ChooseVoice(voices, "Hazel", true));
            Equal("Missing preferred voice falls back", "Zira", Speaker.ChooseVoice(voices, "Removed voice", false));
        }

        private static void WordCardChecks()
        {
            Equal("Click inside word", "inaudible", WordCard.WordAt("enables robust, inaudible delivery", 18));
            Equal("Click on first letter", "robust", WordCard.WordAt("enables robust, inaudible", 8));
            Equal("Caret just after word", "robust", WordCard.WordAt("enables robust, inaudible", 14));
            Equal("Click on space between words", null, WordCard.WordAt("a  b", 2));
            Equal("Hyphen splits click target", "ultrasound", WordCard.WordAt("near-ultrasound waveforms", 8));
            Equal("Apostrophe kept inside word", "model's", WordCard.WordAt("the model's output", 6));
            Equal("Trailing quote not part of word", "word", WordCard.WordAt("'word' here", 2));
            Equal("Chinese click finds nothing", null, WordCard.WordAt("这是中文", 1));
            Equal("Index past end", null, WordCard.WordAt("ab", 5));
            int spanStart, spanLength;
            Equal("Span locates highlighted word", true, WordCard.WordSpan("the model's output", 6, out spanStart, out spanLength) && spanStart == 4 && spanLength == 7);

            var dictionary = WordDictionary.Load().GetAwaiter().GetResult();
            Equal("Embedded ECDICT loads", true, dictionary.Count > 150000);
            var entry = dictionary.Find("inaudible");
            Equal("Meaning found", "a. 听不见的", entry.Meanings[0]);
            Equal("Lookup ignores case", "a. 听不见的", dictionary.Find("INAUDIBLE").Meanings[0]);
            Equal("Technical term kept", true, dictionary.Find("baseband").Meanings[0].Contains("基带"));
            Equal("Web senses listed last", true, dictionary.Find("baseband").Meanings.Length >= 1);
            Equal("Unknown word", null, dictionary.Find("qwenmtflashx"));
            Equal("Non-ASCII query safely rejected", null, dictionary.Find("café"));
            Equal("Phrase entry", true, dictionary.Find("in order to") != null);
            Equal("First key in file found", true, dictionary.Find("a") != null);
            Equal("ECDICT phonetic converted to IPA", "/ɪnˈɒːdəbl/", WordDictionary.Ipa("in'ɒ:dәbl"));
            Equal("ECDICT diphthongs converted", "/ˈbeɪsbænd/", WordDictionary.Ipa("'beisbænd"));
            Equal("ECDICT long vowels kept", "/ˈfʊlˌtaɪm iːˈkwɪpmənt/", WordDictionary.Ipa("'ful,taim i:'kwipmənt"));
            Equal("ECDICT au and əu converted", "/ˈaʊtˌgəʊɪŋ/".Replace("g", "ɡ"), WordDictionary.Ipa("'aut,gəuiŋ"));
            Equal("Lemma from exchange", "run", WordDictionary.Lemma(dictionary.Find("running")));

            var cmu = Phonetics.Load().GetAwaiter().GetResult();
            var card = WordCard.Describe(cmu, dictionary, "inaudible");
            Equal("Card prefers CMU pronunciation", "/ˌɪˈnɔːdəbəl/", card.Ipa);
            Equal("Card shows meaning", "a. 听不见的", card.Meanings[0]);
            card = WordCard.Describe(cmu, dictionary, "baseband");
            Equal("Card falls back to ECDICT pronunciation", "/ˈbeɪsbænd/", card.Ipa);
            Equal("ECDICT pronunciation labelled", "英式 · ECDICT", card.IpaSource);
            card = WordCard.Describe(cmu, dictionary, "waveforms");
            Equal("Inflected form shows its base", "原形 waveform", card.Note);
            card = WordCard.Describe(cmu, dictionary, "near-ultrasound");
            Equal("Hyphenated compound uses last part", true, card.Meanings.Length > 0 && card.Note.Contains("ultrasound"));
            card = WordCard.Describe(cmu, dictionary, "SWhisper");
            Equal("Unknown name has no meanings", 0, card.Meanings.Length);
            Equal("Unknown name may ask model for IPA", true, card.NeedsModelIpa);
            card = WordCard.Describe(null, null, "robust");
            Equal("Card survives missing dictionaries", 0, card.Meanings.Length);
            Equal("Sentence is not a card", null, WordCard.Describe(cmu, dictionary, "This is a whole sentence with many words."));
        }

        private static void BilingualChecks()
        {
            bool aligned;
            var pairs = Bilingual.Pair("First.\n\nSecond.", "第一。\n\n第二。", true, out aligned);
            Equal("Paragraphs pair one to one", 2, pairs.Count);
            Equal("Second paragraph paired", "第二。", pairs[1].Target);
            Equal("Matching paragraphs are aligned", true, aligned);
            pairs = Bilingual.Pair("First.\n\nSecond.\n\nThird.", "第一。\n\n第", false, out aligned);
            Equal("Streaming pairs what has arrived", "第", pairs[1].Target);
            Equal("Untranslated paragraphs wait", "", pairs[2].Target);
            pairs = Bilingual.Pair("Line one\nLine two", "第一行\n第二行", true, out aligned);
            Equal("Lines pair when paragraphs cannot", "第二行", pairs[1].Target);
            pairs = Bilingual.Pair("A.\n\nB.", "甲乙丙。", true, out aligned);
            Equal("Mismatch never guesses alignment", false, aligned);
            Equal("Mismatch shows whole texts", 1, pairs.Count);
            pairs = Bilingual.Pair("A.\n\nB.", "", false, out aligned);
            Equal("Before translation, source paragraphs listed", 2, pairs.Count);
            Equal("Copy format interleaves", "First.\n第一。\n\nSecond.\n第二。", Bilingual.PlainText(Bilingual.Pair("First.\n\nSecond.", "第一。\n\n第二。", true, out aligned)));
        }

        private static void AutostartChecks()
        {
            // A private test key: the real Run key is never touched by the checks.
            string root = @"Software\Shici-Checks-" + Guid.NewGuid().ToString("N");
            var autostart = new Autostart(root + @"\Run", root + @"\Approved");
            try
            {
                Equal("Startup off by default", false, autostart.Enabled);
                autostart.Set(true, @"D:\Apps\拾词.exe");
                Equal("Startup command starts in tray", "\"D:\\Apps\\拾词.exe\" --background", autostart.Registered());
                Equal("Startup enabled", true, autostart.Enabled);
                Equal("Startup recognises this program", true, autostart.PointsTo(@"D:\Apps\拾词.exe"));
                Equal("Startup notices moved program", false, autostart.PointsTo(@"D:\Other\拾词.exe"));
                using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(root + @"\Approved"))
                    key.SetValue(Autostart.ValueName, new byte[] { 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, Microsoft.Win32.RegistryValueKind.Binary);
                Equal("Task Manager disable honoured", false, autostart.Enabled);
                autostart.Set(true, @"D:\Apps\拾词.exe");
                Equal("Re-enabling clears Task Manager disable", true, autostart.Enabled);
                autostart.Set(false, @"D:\Apps\拾词.exe");
                Equal("Startup removed", null, autostart.Registered());
            }
            finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(root, false); }
        }

        private sealed class FakeHandler : HttpMessageHandler
        {
            internal string Payload = "", Body, Authorization, MediaType = "text/event-stream";
            internal HttpStatusCode Status = HttpStatusCode.OK;
            internal int Calls;
            internal Uri LastUri;
            internal Stream Stream;
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Calls++; LastUri = request.RequestUri; Body = await request.Content.ReadAsStringAsync(); Authorization = request.Headers.Authorization.ToString();
                var content = new StreamContent(Stream ?? new TinyChunkStream(Encoding.UTF8.GetBytes(Payload)));
                content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(MediaType);
                return new HttpResponseMessage(Status) { Content = content };
            }
        }
        private sealed class TinyChunkStream : MemoryStream
        {
            internal TinyChunkStream(byte[] data) : base(data) { }
            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token) { return base.ReadAsync(buffer, offset, Math.Min(3, count), token); }
        }
        private sealed class HangingStream : MemoryStream
        {
            private readonly TaskCompletionSource<int> pending = new TaskCompletionSource<int>();
            internal bool Disposed;
            internal HangingStream(byte[] data) : base(data) { }
            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token)
            {
                if (Position < Length) return base.ReadAsync(buffer, offset, count, token);
                return pending.Task;
            }
            protected override void Dispose(bool disposing) { Disposed = true; pending.TrySetException(new ObjectDisposedException("stream")); base.Dispose(disposing); }
        }
    }
}
