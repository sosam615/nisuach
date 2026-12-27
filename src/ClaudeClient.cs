using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Nisuach
{
    class RewriteResult
    {
        public bool Ok;
        public string Text = "";
        public string Error = "";
        public bool AuthError;
        public double Seconds;
        public string Model = "";
    }

    /// Talks to Claude Code headless (claude.exe -p, stream-json) using the user's subscription login.
    /// One process is always kept started and idle in the background ("warm"), so a rewrite only costs
    /// the model time (~1s) instead of process startup (~3s). Each process serves exactly one request,
    /// then a fresh warm one is started, so requests never share conversation history.
    static class ClaudeClient
    {
        static readonly object gate = new object();
        static Process warm;
        static DateTime warmSince;
        static string cached;
        static Timer recycle;
        static readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        public static string WorkDir
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Nisuach", "work");
                Directory.CreateDirectory(d);
                return d;
            }
        }

        public static string FindClaude()
        {
            if (!string.IsNullOrEmpty(Settings.ClaudePath) && File.Exists(Settings.ClaudePath)) return Settings.ClaudePath;
            if (cached != null && File.Exists(cached)) return cached;

            string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin", "claude.exe");
            if (File.Exists(local)) return cached = local;

            // Claude desktop app bundles the CLI under %LOCALAPPDATA%\Claude-Data\claude_*\claude-code\<version>\<hash>\claude.exe
            var found = new List<FileInfo>();
            string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Claude-Data");
            try
            {
                if (Directory.Exists(data))
                    foreach (var app in Directory.GetDirectories(data, "claude_*"))
                    {
                        string cc = Path.Combine(app, "claude-code");
                        if (!Directory.Exists(cc)) continue;
                        foreach (var ver in Directory.GetDirectories(cc))
                        {
                            string direct = Path.Combine(ver, "claude.exe");
                            if (File.Exists(direct)) found.Add(new FileInfo(direct));
                            foreach (var sub in Directory.GetDirectories(ver))
                            {
                                string f = Path.Combine(sub, "claude.exe");
                                if (File.Exists(f)) found.Add(new FileInfo(f));
                            }
                        }
                    }
            }
            catch { }
            if (found.Count > 0) return cached = found.OrderByDescending(f => f.LastWriteTimeUtc).First().FullName;

            foreach (var p in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                try
                {
                    string f = Path.Combine(p.Trim(), "claude.exe");
                    if (File.Exists(f)) return cached = f;
                }
                catch { }
            }
            return null;
        }

        // ---------- warm process management ----------

        /// Call once at app start: starts the background process and recycles it every 20 minutes when idle.
        public static void Start()
        {
            ThreadPool.QueueUserWorkItem(_ => { lock (gate) EnsureWarmLocked(); });
            recycle = new Timer(_ =>
            {
                lock (gate)
                {
                    if (warm != null && (DateTime.UtcNow - warmSince).TotalMinutes > 20)
                    {
                        Kill(warm);
                        warm = null;
                        EnsureWarmLocked();
                    }
                }
            }, null, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(5));
        }

        public static void Shutdown()
        {
            lock (gate)
            {
                if (warm != null) Kill(warm);
                warm = null;
            }
        }

        static void EnsureWarmLocked()
        {
            if (Ai.Provider != "claude") return;
            if (warm != null && !warm.HasExited) return;
            try { warm = Spawn(); warmSince = DateTime.UtcNow; }
            catch { warm = null; }
        }

        static Process TakeProcess()
        {
            lock (gate)
            {
                Process p = warm;
                warm = null;
                if (p == null || p.HasExited) p = Spawn();
                return p;
            }
        }

        static void WarmNextAsync()
        {
            ThreadPool.QueueUserWorkItem(_ => { lock (gate) EnsureWarmLocked(); });
        }

        static string SystemPromptFile()
        {
            string f = Path.Combine(WorkDir, "system-prompt.txt");
            File.WriteAllText(f, Prompts.System, new UTF8Encoding(false));
            return f;
        }

        static Process Spawn()
        {
            string exe = FindClaude();
            if (exe == null) throw new FileNotFoundException("claude.exe");
            var psi = new ProcessStartInfo(exe)
            {
                Arguments = "-p --model " + Settings.Model +
                            " --input-format stream-json --output-format stream-json --verbose" +
                            " --tools \"\" --no-session-persistence --strict-mcp-config --disable-slash-commands" +
                            " --setting-sources \"\" --system-prompt-file \"" + SystemPromptFile() + "\"",
                WorkingDirectory = WorkDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            // Drop variables inherited from a Claude session so the CLI uses its own saved login.
            var drop = new List<string>();
            foreach (DictionaryEntry e in psi.EnvironmentVariables)
            {
                string k = (string)e.Key;
                if (k.StartsWith("CLAUDE", StringComparison.OrdinalIgnoreCase) || k.StartsWith("ANTHROPIC", StringComparison.OrdinalIgnoreCase))
                    drop.Add(k);
            }
            foreach (var k in drop) psi.EnvironmentVariables.Remove(k);
            // Long-lived subscription token (login.ps1 / "התחבר ל-Claude"): does not expire every few days like a normal login.
            string token = Secrets.LoadToken();
            if (token != null) psi.EnvironmentVariables["CLAUDE_CODE_OAUTH_TOKEN"] = token;

            var p = new Process { StartInfo = psi };
            var err = new StringBuilder();
            p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (err) err.AppendLine(e.Data); };
            p.Start();
            p.BeginErrorReadLine();
            lock (errors) errors[p.Id] = err;
            return p;
        }

        static readonly Dictionary<int, StringBuilder> errors = new Dictionary<int, StringBuilder>();

        // ---------- requests ----------

        public static Task<RewriteResult> RewriteAsync(string userMessage, CancellationToken ct)
        {
            return RewriteAsync(userMessage, null, ct);
        }

        /// image: optional JPEG of the user's window, sent before the text.
        public static Task<RewriteResult> RewriteAsync(string userMessage, byte[] image, CancellationToken ct)
        {
            return Task.Run(() => Run(userMessage, image, ct));
        }

        static RewriteResult Run(string userMessage, byte[] image, CancellationToken ct)
        {
            var r = new RewriteResult();
            var sw = Stopwatch.StartNew();
            Process p = null;
            try
            {
                try { p = TakeProcess(); }
                catch (FileNotFoundException)
                {
                    r.Error = "לא נמצא Claude Code במחשב. פתח את אפליקציית Claude פעם אחת ונסה שוב.";
                    return r;
                }

                object content = userMessage;
                if (image != null && image.Length > 0)
                {
                    content = new object[] {
                        new Dictionary<string, object> {
                            { "type", "image" },
                            { "source", new Dictionary<string, object> {
                                { "type", "base64" }, { "media_type", "image/jpeg" }, { "data", Convert.ToBase64String(image) } } }
                        },
                        new Dictionary<string, object> { { "type", "text" }, { "text", userMessage } }
                    };
                }
                var msg = new Dictionary<string, object> {
                    { "type", "user" },
                    { "message", new Dictionary<string, object> { { "role", "user" }, { "content", content } } }
                };
                byte[] bytes = new UTF8Encoding(false).GetBytes(json.Serialize(msg) + "\n");
                p.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                p.StandardInput.BaseStream.Flush();

                // read events on a worker so we can honour cancel / timeout
                Dictionary<string, object> result = null;
                string model = "";
                var reader = Task.Run(() =>
                {
                    string line;
                    while ((line = p.StandardOutput.ReadLine()) != null)
                    {
                        Dictionary<string, object> ev;
                        try { ev = json.DeserializeObject(line) as Dictionary<string, object>; }
                        catch { continue; }
                        if (ev == null) continue;
                        string type = Str(ev, "type");
                        if (type == "system" && Str(ev, "subtype") == "init") model = Str(ev, "model");
                        if (type == "result") { result = ev; break; }
                    }
                });

                while (!reader.Wait(100))
                {
                    if (ct.IsCancellationRequested) { Kill(p); r.Error = "בוטל"; return r; }
                    if (sw.Elapsed.TotalSeconds > 60) { Kill(p); r.Error = "לקח יותר מדי זמן. נסה שוב."; return r; }
                }
                try { p.StandardInput.Close(); } catch { }

                r.Seconds = sw.Elapsed.TotalSeconds;
                if (result != null)
                {
                    var usage = result.ContainsKey("modelUsage") ? result["modelUsage"] as Dictionary<string, object> : null;
                    if (usage != null && usage.Count > 0) model = usage.Keys.First();
                    r.Model = model;
                    string text = Str(result, "result").Trim();
                    bool isError = result.ContainsKey("is_error") && result["is_error"] is bool && (bool)result["is_error"];
                    if (!isError && text.Length > 0)
                    {
                        r.Ok = true;
                        r.Text = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
                        return r;
                    }
                    return Fail(r, text);
                }

                // process ended without a result: look at stderr
                p.WaitForExit(2000);
                StringBuilder err;
                string errText; lock (errors) errText = errors.TryGetValue(p.Id, out err) ? err.ToString() : "";
                return Fail(r, errText);
            }
            catch (Exception ex)
            {
                r.Error = ex.Message;
                return r;
            }
            finally
            {
                if (p != null)
                {
                    try { lock (errors) errors.Remove(p.Id); } catch { }
                    ThreadPool.QueueUserWorkItem(_ => { try { if (!p.WaitForExit(5000)) Kill(p); p.Dispose(); } catch { } });
                }
                WarmNextAsync();
            }
        }

        static RewriteResult Fail(RewriteResult r, string msg)
        {
            msg = (msg ?? "").Trim();
            // the CLI's own error text (no user text in it): needed to tell why a login is refused
            Log.Write("claude error: " + (msg.Length > 200 ? msg.Substring(0, 200) : msg).Replace("\r", " ").Replace("\n", " "));
            if (msg.IndexOf("auth", StringComparison.OrdinalIgnoreCase) >= 0 ||
                msg.IndexOf("login", StringComparison.OrdinalIgnoreCase) >= 0 ||
                msg.IndexOf("OAuth", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                r.AuthError = true;
                r.Error = "צריך להתחבר מחדש ל-Claude (קליק ימני על האייקון ליד השעון ← התחבר ל-Claude).";
            }
            else r.Error = msg.Length > 0 ? msg : "לא התקבלה תשובה. נסה שוב.";
            return r;
        }

        static string Str(Dictionary<string, object> d, string k)
        {
            object v;
            return d.TryGetValue(k, out v) && v != null ? v.ToString() : "";
        }

        static void Kill(Process p)
        {
            try { if (!p.HasExited) p.Kill(); } catch { }
        }

        public static string Pretty(string model)
        {
            if (string.IsNullOrEmpty(model)) return "Claude";
            if (model.IndexOf('/') >= 0) return model.Substring(model.IndexOf('/') + 1);   // OpenRouter id: maker/model
            if (model.Contains("haiku")) return "Haiku 5.5";
            if (model.Contains("sonnet")) return "Sonnet";
            if (model.Contains("opus")) return "Opus";
            if (model.StartsWith("gemini-"))   // gemini-3.5-flash-lite -> Gemini 3.5 Flash Lite
                return string.Join(" ", model.Split('-').Select(w => w.Length > 0 ? char.ToUpper(w[0]) + w.Substring(1) : w).ToArray());
            return model;
        }
    }
}
