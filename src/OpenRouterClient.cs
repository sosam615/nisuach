using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Nisuach
{
    /// One model from OpenRouter's public list, with its price.
    class OrModel
    {
        public string Id = "";
        public bool Vision;
        public double InPerM, OutPerM;   // dollars per million tokens

        public bool Free { get { return InPerM == 0 && OutPerM == 0; } }

        /// Estimated dollars for 1,000 rewrites: ~2,000 input tokens (text + screenshot) and ~400 output tokens each.
        public double Per1000 { get { return (2000 * InPerM + 400 * OutPerM) / 1000.0; } }
    }

    /// OpenRouter: one API key for many models (OpenAI-style chat completions).
    static class OpenRouterClient
    {
        const string Base = "https://openrouter.ai/api/v1/";

        static readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        static readonly HttpClient http = Create();

        static HttpClient Create()
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
            return new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        }

        /// The public model list (no key needed), cheapest first. Only models that answer in plain text, in real time.
        public static Task<List<OrModel>> ListModelsAsync()
        {
            return Task.Run(async () =>
            {
                var root = json.DeserializeObject(await http.GetStringAsync(Base + "models")) as Dictionary<string, object>;
                var list = new List<OrModel>();
                var data = Get(root, "data") as IList;
                if (data == null) return list;
                foreach (var o in data)
                {
                    var m = o as Dictionary<string, object>;
                    string id = Get(m, "id") as string;
                    // ":batch" answers hours later; scaledown/* only summarize or extract
                    if (id == null || id.EndsWith(":batch") || id.StartsWith("scaledown/")) continue;
                    var arch = Get(m, "architecture") as Dictionary<string, object>;
                    var output = Get(arch, "output_modalities") as IList;
                    if (output == null || output.Count != 1 || (output[0] as string) != "text") continue;
                    var price = Get(m, "pricing") as Dictionary<string, object>;
                    double input, completion;
                    if (!Price(price, "prompt", out input) || !Price(price, "completion", out completion)) continue;
                    if (input < 0 || completion < 0) continue;   // variable pricing (auto routers)
                    var inputs = Get(arch, "input_modalities") as IList;
                    list.Add(new OrModel
                    {
                        Id = id,
                        Vision = inputs != null && inputs.Contains("image"),
                        InPerM = input * 1e6,
                        OutPerM = completion * 1e6
                    });
                }
                return list.OrderBy(x => x.Per1000).ThenBy(x => x.Id).ToList();
            });
        }

        static bool Price(Dictionary<string, object> d, string k, out double v)
        {
            v = 0;
            var s = Get(d, k);
            return s != null && double.TryParse(Convert.ToString(s, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
        }

        /// key: null = the saved one (the settings window passes a new one to test it).
        public static Task<RewriteResult> RewriteAsync(string system, string message, byte[] image, CancellationToken ct,
                                                       string key, string model, bool onlyPrivate)
        {
            return Task.Run(() => Run(system, message, image, ct, key ?? Secrets.LoadOpenRouterKey(), model, onlyPrivate));
        }

        static async Task<RewriteResult> Run(string system, string message, byte[] image, CancellationToken ct,
                                             string key, string model, bool onlyPrivate)
        {
            var r = new RewriteResult();
            var sw = Stopwatch.StartNew();
            if (key == null)
            {
                r.AuthError = true;
                r.Error = "לא הוגדר מפתח OpenRouter (קליק ימני על האייקון ליד השעון ← מפתח OpenRouter).";
                return r;
            }

            try
            {
                object content = message;
                if (image != null && image.Length > 0)
                    content = new object[] {
                        Obj("type", "text", "text", message),
                        Obj("type", "image_url", "image_url", Obj("url", "data:image/jpeg;base64," + Convert.ToBase64String(image)))
                    };
                var body = Obj(
                    "model", model,
                    "max_tokens", 4000,
                    "messages", new object[] { Obj("role", "system", "content", system), Obj("role", "user", "content", content) });
                // route only to providers that don't store or train on what is sent
                if (onlyPrivate) body["provider"] = Obj("data_collection", "deny");

                var req = new HttpRequestMessage(HttpMethod.Post, Base + "chat/completions");
                req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
                req.Headers.TryAddWithoutValidation("X-Title", "Nisuach");
                req.Content = new StringContent(json.Serialize(body), Encoding.UTF8, "application/json");

                int code;
                string text;
                using (req)
                using (var resp = await http.SendAsync(req, ct))
                {
                    code = (int)resp.StatusCode;
                    text = await resp.Content.ReadAsStringAsync();
                }
                r.Seconds = sw.Elapsed.TotalSeconds;

                Dictionary<string, object> root = null;
                try { root = json.DeserializeObject(text) as Dictionary<string, object>; }
                catch { }
                var err = Get(root, "error") as Dictionary<string, object>;

                if (code == 200 && err == null)
                {
                    string answer = Answer(root).Trim();
                    if (answer.Length == 0) { r.Error = "המודל לא החזיר טקסט. נסה שוב או בחר מודל אחר."; return r; }
                    r.Ok = true;
                    r.Model = model;
                    r.Text = answer.Replace("\r\n", "\n").Replace("\n", "\r\n");
                    return r;
                }

                string error = Short((Get(err, "message") as string) ?? text);
                Log.Write("openrouter " + model + " http=" + code + " " + error);
                if (code == 401) { r.AuthError = true; r.Error = "מפתח OpenRouter לא התקבל: " + error; }
                else if (code == 402) { r.AuthError = true; r.Error = "אין מספיק יתרה ב-OpenRouter. אפשר להטעין יתרה או לבחור מודל חינמי."; }
                else if (code == 429) r.Error = "המודל עמוס או שנגמרה המכסה שלו לרגע זה. נסה שוב או בחר מודל אחר.";
                else if (onlyPrivate && error.IndexOf("data policy", StringComparison.OrdinalIgnoreCase) >= 0)
                    r.Error = "למודל הזה אין ספק שלא שומר תוכן. בטל את הסימון \"רק ספקים שלא שומרים\" או בחר מודל אחר.";
                else r.Error = "שגיאה מ-OpenRouter (" + code + "): " + error;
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
                Log.Write("openrouter request failed: " + inner.GetType().Name);
                r.Error = "אין חיבור ל-OpenRouter: " + Short(inner.Message);
                return r;
            }
        }

        static string Answer(Dictionary<string, object> root)
        {
            var choices = Get(root, "choices") as IList;
            if (choices == null || choices.Count == 0) return "";
            var msg = Get(choices[0] as Dictionary<string, object>, "message") as Dictionary<string, object>;
            return (Get(msg, "content") as string) ?? "";
        }

        static Dictionary<string, object> Obj(params object[] pairs)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i + 1 < pairs.Length; i += 2) d[(string)pairs[i]] = pairs[i + 1];
            return d;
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
