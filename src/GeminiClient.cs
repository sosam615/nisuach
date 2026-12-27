using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Nisuach
{
    /// Which model writes the text: Gemini or OpenRouter (the user's own API key) or Claude Code (subscription).
    static class Ai
    {
        public static string Provider
        {
            get
            {
                string p = Settings.Provider;
                if (p == "gemini" || p == "claude" || p == "openrouter") return p;
                return Secrets.HasGeminiKey ? "gemini" : "claude";
            }
        }

        /// false for a text-only OpenRouter model: no screenshot is taken or sent.
        public static bool SeesImages
        {
            get { return Provider != "openrouter" || Settings.OpenRouterVision; }
        }

        public static string Name
        {
            get
            {
                if (Provider == "gemini") return ClaudeClient.Pretty(Settings.GeminiModel);
                if (Provider == "openrouter") return ClaudeClient.Pretty(Settings.OpenRouterModel) + " (OpenRouter)";
                return "Haiku 5.5";
            }
        }

        public static Task<RewriteResult> RewriteAsync(string message, byte[] image, CancellationToken ct)
        {
            if (Provider == "gemini") return GeminiClient.RewriteAsync(Prompts.System, message, image, ct, null);
            if (Provider == "openrouter")
                return OpenRouterClient.RewriteAsync(Prompts.System, message, SeesImages ? image : null, ct, null,
                                                     Settings.OpenRouterModel, Settings.OpenRouterPrivate);
            return ClaudeClient.RewriteAsync(message, image, ct);
        }
    }

    /// Plain HTTPS calls to the Gemini API (generateContent).
    static class GeminiClient
    {
        const string Base = "https://generativelanguage.googleapis.com/v1beta/models/";

        // tried in this order when the chosen model is unavailable or out of free quota
        static readonly string[] Fallbacks = { "gemini-4-hydrogen", "gemini-3.8-flash", "gemini-3.5-flash-lite" };

        static readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        static readonly HttpClient http = Create();

        static HttpClient Create()
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
            return new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        }

        /// key: null = the saved one (the key window passes a new one to test it).
        public static Task<RewriteResult> RewriteAsync(string system, string message, byte[] image, CancellationToken ct, string key)
        {
            return Task.Run(() => Run(system, message, image, ct, key ?? Secrets.LoadGeminiKey()));
        }

        static async Task<RewriteResult> Run(string system, string message, byte[] image, CancellationToken ct, string key)
        {
            var r = new RewriteResult();
            var sw = Stopwatch.StartNew();
            if (key == null)
            {
                r.AuthError = true;
                r.Error = "לא הוגדר מפתח Gemini (קליק ימני על האייקון ליד השעון ← מפתח Gemini).";
                return r;
            }

            var models = new List<string> { Settings.GeminiModel };
            foreach (var m in Fallbacks) if (!models.Contains(m)) models.Add(m);

            try
            {
                foreach (var model in models)
                {
                    bool lowThinking = true;   // rewriting needs little reasoning; keeps it fast
                    while (true)
                    {
                        var req = new HttpRequestMessage(HttpMethod.Post, Base + model + ":generateContent");
                        req.Headers.TryAddWithoutValidation("x-goog-api-key", key);
                        req.Content = new StringContent(Body(system, message, image, "image/jpeg", lowThinking), Encoding.UTF8, "application/json");

                        int code;
                        string text;
                        using (req)
                        using (var resp = await http.SendAsync(req, ct))
                        {
                            code = (int)resp.StatusCode;
                            text = await resp.Content.ReadAsStringAsync();
                        }
                        r.Seconds = sw.Elapsed.TotalSeconds;

                        if (code == 200)
                        {
                            string answer = Answer(text).Trim();
                            if (answer.Length == 0) { r.Error = "Gemini לא החזיר טקסט. נסה לנסח את הבקשה אחרת."; return r; }
                            r.Ok = true;
                            r.Model = model;
                            r.Text = answer.Replace("\r\n", "\n").Replace("\n", "\r\n");
                            return r;
                        }

                        string error = ErrorMessage(text);
                        Log.Write("gemini " + model + " http=" + code + " " + Short(error));
                        if (code == 400 && lowThinking && error.IndexOf("thinking", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            lowThinking = false;
                            continue;
                        }
                        if (code == 401 || code == 403 || (code == 400 && error.IndexOf("API key", StringComparison.OrdinalIgnoreCase) >= 0))
                        {
                            r.AuthError = true;
                            r.Error = "מפתח Gemini לא התקבל: " + Short(error);
                            return r;
                        }
                        r.Error = code == 429 ? "נגמרה המכסה החינמית של Gemini לרגע זה. נסה שוב בעוד דקה." : "שגיאה מ-Gemini (" + code + "): " + Short(error);
                        if (code == 404 || code == 429 || code >= 500) break;   // try the next model
                        return r;
                    }
                }
                return r;
            }
            catch (OperationCanceledException)
            {
                r.Error = ct.IsCancellationRequested ? "בוטל" : "לקח יותר מדי זמן. נסה שוב.";
                return r;
            }
            catch (Exception ex)
            {
                var inner = ex.GetBaseException();
                Log.Write("gemini request failed: " + inner.GetType().Name);
                r.Error = "אין חיבור ל-Gemini: " + Short(inner.Message);
                return r;
            }
        }

        /// Speech to text: the recorded WAV goes to a fast Gemini model with a "write exactly what was said" prompt.
        /// Each attempt gets 25s, then the next model is tried (a busy model must not hold a dictation for a minute).
        public static Task<RewriteResult> TranscribeAsync(byte[] wav, CancellationToken ct)
        {
            return Task.Run(() => RunTranscribe(wav, ct, Secrets.LoadGeminiKey()));
        }

        const string TranscribeSystem = "You are a speech-to-text transcriber for an Israeli who speaks Hebrew and English, often mixing both in one sentence.";
        const string TranscribeTask = "Transcribe the audio exactly as spoken. Write Hebrew words in Hebrew letters and English words in English letters " +
                                      "(do not translate and do not transliterate). Add natural punctuation. Output only the transcript: no quotes, labels or comments. " +
                                      "If nobody is speaking, output nothing.";

        static async Task<RewriteResult> RunTranscribe(byte[] wav, CancellationToken ct, string key)
        {
            var r = new RewriteResult();
            var sw = Stopwatch.StartNew();
            if (key == null)
            {
                r.AuthError = true;
                r.Error = "הקלדה בקול צריכה מפתח Gemini (קליק ימני על האייקון ליד השעון ← מפתח Gemini).";
                return r;
            }
            var models = new List<string> { Settings.VoiceModel };
            foreach (var m in Fallbacks) if (!models.Contains(m)) models.Add(m);
            try
            {
                foreach (var model in models)
                {
                    bool lowThinking = true;
                    while (true)
                    {
                        int code; string text;
                        using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                        {
                            cts.CancelAfter(TimeSpan.FromSeconds(25));
                            var req = new HttpRequestMessage(HttpMethod.Post, Base + model + ":generateContent");
                            req.Headers.TryAddWithoutValidation("x-goog-api-key", key);
                            req.Content = new StringContent(Body(TranscribeSystem, TranscribeTask, wav, "audio/wav", lowThinking), Encoding.UTF8, "application/json");
                            try
                            {
                                using (req)
                                using (var resp = await http.SendAsync(req, cts.Token))
                                {
                                    code = (int)resp.StatusCode;
                                    text = await resp.Content.ReadAsStringAsync();
                                }
                            }
                            catch (OperationCanceledException)
                            {
                                if (ct.IsCancellationRequested) { r.Error = "בוטל"; return r; }
                                Log.Write("gemini " + model + " transcribe timeout 25s");
                                r.Error = "התמלול לקח יותר מדי זמן.";
                                break;   // next model
                            }
                        }
                        r.Seconds = sw.Elapsed.TotalSeconds;
                        if (code == 200)
                        {
                            r.Ok = true;
                            r.Model = model;
                            r.Text = Answer(text).Trim();
                            return r;
                        }
                        string error = ErrorMessage(text);
                        Log.Write("gemini " + model + " transcribe http=" + code + " " + Short(error));
                        if (code == 400 && lowThinking && error.IndexOf("thinking", StringComparison.OrdinalIgnoreCase) >= 0) { lowThinking = false; continue; }
                        if (code == 401 || code == 403 || (code == 400 && error.IndexOf("API key", StringComparison.OrdinalIgnoreCase) >= 0))
                        {
                            r.AuthError = true;
                            r.Error = "מפתח Gemini לא התקבל: " + Short(error);
                            return r;
                        }
                        r.Error = code == 429 ? "נגמרה המכסה החינמית של Gemini לרגע זה. נסה שוב בעוד דקה." : "שגיאה מ-Gemini (" + code + "): " + Short(error);
                        if (code == 404 || code == 429 || code >= 500) break;
                        return r;
                    }
                }
                return r;
            }
            catch (Exception ex)
            {
                r.Error = "אין חיבור ל-Gemini: " + Short(ex.GetBaseException().Message);
                return r;
            }
        }

        static string Body(string system, string message, byte[] image, string mime, bool lowThinking)
        {
            var parts = new List<object>();
            if (image != null && image.Length > 0)
                parts.Add(Obj("inlineData", Obj("mimeType", mime, "data", Convert.ToBase64String(image))));
            parts.Add(Obj("text", message));

            var body = Obj(
                "systemInstruction", Obj("parts", new object[] { Obj("text", system) }),
                "contents", new object[] { Obj("role", "user", "parts", parts.ToArray()) });
            if (lowThinking) body["generationConfig"] = Obj("thinkingConfig", Obj("thinkingLevel", "low"));
            return json.Serialize(body);
        }

        static Dictionary<string, object> Obj(params object[] pairs)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i + 1 < pairs.Length; i += 2) d[(string)pairs[i]] = pairs[i + 1];
            return d;
        }

        /// candidates[0].content.parts[*].text, without the model's "thought" parts
        static string Answer(string response)
        {
            var root = json.DeserializeObject(response) as Dictionary<string, object>;
            var candidates = Get(root, "candidates") as IList;
            if (candidates == null || candidates.Count == 0) return "";
            var content = Get(candidates[0] as Dictionary<string, object>, "content") as Dictionary<string, object>;
            var parts = Get(content, "parts") as IList;
            if (parts == null) return "";
            var sb = new StringBuilder();
            foreach (var o in parts)
            {
                var p = o as Dictionary<string, object>;
                if (p == null || true.Equals(Get(p, "thought"))) continue;
                var t = Get(p, "text") as string;
                if (t != null) sb.Append(t);
            }
            return sb.ToString();
        }

        static string ErrorMessage(string response)
        {
            try
            {
                var root = json.DeserializeObject(response) as Dictionary<string, object>;
                var err = Get(root, "error") as Dictionary<string, object>;
                var m = Get(err, "message") as string;
                if (m != null) return m;
            }
            catch { }
            return response ?? "";
        }

        static object Get(Dictionary<string, object> d, string k)
        {
            object v;
            return d != null && d.TryGetValue(k, out v) ? v : null;
        }

        static string Short(string s)
        {
            s = (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            return s.Length > 160 ? s.Substring(0, 160) + "..." : s;
        }
    }
}
