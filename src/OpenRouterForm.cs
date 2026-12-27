using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Nisuach
{
    /// OpenRouter key + the whole model list with prices, cheapest first.
    class OpenRouterForm : Form
    {
        const string KeyPage = "https://openrouter.ai/keys";

        static readonly string[][] Picks = {
            new[] { "google/gemma-4-31b-it:free", "חינם: Gemma 4" },
            new[] { "anthropic/claude-haiku-5.5", "משתלם: Claude Haiku 5.5" },
            new[] { "google/gemini-2.5-flash-lite", "Gemini 2.5 Flash-Lite" },
            new[] { "openai/gpt-4.1-nano", "GPT-4.1 nano" },
            new[] { "google/gemini-3.5-flash-lite", "Gemini 3.5 Flash-Lite" }
        };

        readonly Dictionary<string, string> times = new Dictionary<string, string>();
        readonly Button measure;
        readonly Button bench;

        static OpenRouterForm open;

        readonly TextBox key, search;
        readonly CheckBox visionOnly, freeOnly, onlyPrivate, shot;
        readonly ListView list;
        readonly Label status;
        readonly Button save;
        readonly FlowLayoutPanel picks;
        List<OrModel> models = new List<OrModel>();
        string selected = Settings.OpenRouterModel;
        bool filling;

        public static void Open()
        {
            if (open == null || open.IsDisposed) open = new OpenRouterForm();
            open.Show();
            open.Activate();
        }

        OpenRouterForm()
        {
            Text = "מנסח – OpenRouter";
            Font = new Font("Segoe UI", 10f);
            BackColor = ComposeForm.Bg;
            ForeColor = ComposeForm.Ink;
            RightToLeft = RightToLeft.Yes;
            RightToLeftLayout = true;
            MinimizeBox = false;
            TopMost = true;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(720, Math.Min(720, Screen.PrimaryScreen.WorkingArea.Height - 60));
            MinimumSize = new Size(640, 560);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(16, 10, 16, 10) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            root.Controls.Add(Note("יוצרים מפתח ב-OpenRouter, מדביקים כאן, בוחרים מודל ולוחצים \"בדוק ושמור\". המפתח נשמר מוצפן במחשב הזה בלבד.", ComposeForm.Ink));
            var link = new LinkLabel { AutoSize = true, Text = "קבלת מפתח מ-OpenRouter", LinkColor = ComposeForm.Accent };
            link.LinkClicked += delegate { GeminiKeyForm.OpenInChrome(KeyPage); };
            root.Controls.Add(link);

            var keyRow = Row();
            key = new TextBox { Width = 440, UseSystemPasswordChar = true, RightToLeft = RightToLeft.No, Font = new Font("Segoe UI", 11f) };
            var reveal = new CheckBox { Text = "הצג", AutoSize = true, Margin = new Padding(8, 5, 0, 0) };
            reveal.CheckedChanged += delegate { key.UseSystemPasswordChar = !reveal.Checked; };
            keyRow.Controls.Add(key);
            keyRow.Controls.Add(reveal);
            root.Controls.Add(keyRow);

            picks = Row();
            picks.Controls.Add(new Label { Text = "בחירה מהירה:", AutoSize = true, ForeColor = ComposeForm.Muted, Margin = new Padding(3, 9, 3, 0) });
            root.Controls.Add(picks);

            var filterRow = Row();
            filterRow.Controls.Add(new Label { Text = "חיפוש:", AutoSize = true, ForeColor = ComposeForm.Muted, Margin = new Padding(3, 6, 3, 0) });
            search = new TextBox { Width = 200, RightToLeft = RightToLeft.No };
            visionOnly = new CheckBox { Text = "רק כאלה שרואים את המסך", AutoSize = true, Checked = Settings.SendScreenshot, Margin = new Padding(10, 4, 3, 0) };
            freeOnly = new CheckBox { Text = "רק חינמיים", AutoSize = true, Margin = new Padding(10, 4, 3, 0) };
            search.TextChanged += delegate { Fill(); };
            visionOnly.CheckedChanged += delegate { Fill(); };
            freeOnly.CheckedChanged += delegate { Fill(); };
            filterRow.Controls.Add(search);
            filterRow.Controls.Add(visionOnly);
            filterRow.Controls.Add(freeOnly);
            root.Controls.Add(filterRow);

            list = new ListView
            {
                Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false,
                RightToLeft = RightToLeft.No, BackColor = Color.White
            };
            list.Columns.Add("מודל", 260);
            list.Columns.Add("ל-1,000 ניסוחים", 110);
            list.Columns.Add("קלט $/M", 65);
            list.Columns.Add("פלט $/M", 65);
            list.Columns.Add("רואה מסך", 65);
            list.Columns.Add("מהירות", 90);
            list.SelectedIndexChanged += delegate
            {
                if (!filling && list.SelectedItems.Count > 0) { selected = list.SelectedItems[0].Text; ShowSelected(); }
            };
            root.Controls.Add(list);

            root.Controls.Add(Note("המחיר הוא הערכה בדולרים (ניסוח = טקסט קצר + צילום חלון). הזול ביותר לא תמיד טוב בעברית, כדאי לנסות.", ComposeForm.Muted));

            onlyPrivate = new CheckBox { Text = "רק ספקים שלא שומרים את התוכן (מודלים חינמיים בדרך כלל לא עובדים עם זה)", AutoSize = true, Checked = Settings.OpenRouterPrivate };
            shot = new CheckBox { Text = "שלח גם צילום של החלון (כדי לענות להודעה שעל המסך)", AutoSize = true, Checked = Settings.SendScreenshot };
            root.Controls.Add(onlyPrivate);
            root.Controls.Add(shot);

            var buttons = Row();
            save = new Button { Text = "בדוק ושמור", AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = ComposeForm.Accent, ForeColor = Color.White, Padding = new Padding(14, 4, 14, 4) };
            save.Click += delegate { TestAndSave(); };
            buttons.Controls.Add(save);
            measure = new Button { Text = "מדוד מהירות", AutoSize = true, FlatStyle = FlatStyle.Flat, Padding = new Padding(8, 4, 8, 4), Margin = new Padding(10, 3, 3, 3) };
            measure.Click += delegate { Measure(); };
            buttons.Controls.Add(measure);
            bench = new Button { Text = "בנצ'מרק: כל המודלים עד $0.5 למיליון", AutoSize = true, FlatStyle = FlatStyle.Flat, Padding = new Padding(8, 4, 8, 4), Margin = new Padding(10, 3, 3, 3) };
            bench.Click += delegate { Bench(); };
            buttons.Controls.Add(bench);
            if (Secrets.HasOpenRouterKey)
            {
                var forget = new Button { Text = "מחק את המפתח השמור", AutoSize = true, FlatStyle = FlatStyle.Flat, Padding = new Padding(8, 4, 8, 4), Margin = new Padding(10, 3, 3, 3) };
                forget.Click += delegate
                {
                    Secrets.DeleteOpenRouterKey();
                    Settings.Provider = ""; Settings.Save();
                    status.Text = "המפתח נמחק.";
                    forget.Enabled = false;
                };
                buttons.Controls.Add(forget);
            }
            root.Controls.Add(buttons);

            status = Note(Secrets.HasOpenRouterKey ? "כבר שמור מפתח. אפשר להשאיר ריק ורק להחליף מודל." : "", ComposeForm.Ink);
            status.MinimumSize = new Size(0, 40);
            root.Controls.Add(status);

            root.RowCount = root.Controls.Count;
            for (int i = 0; i < root.RowCount; i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles[root.Controls.GetChildIndex(list)] = new RowStyle(SizeType.Percent, 100);
            Controls.Add(root);
            AcceptButton = save;
            Shown += delegate { Activate(); key.Focus(); Load_(); };
        }

        static FlowLayoutPanel Row()
        {
            return new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = new Padding(0, 2, 0, 2) };
        }

        static Label Note(string text, Color color)
        {
            return new Label { Text = text, AutoSize = true, MaximumSize = new Size(680, 0), ForeColor = color, Margin = new Padding(3, 3, 3, 2) };
        }

        async void Load_()
        {
            status.Text = "טוען את רשימת המודלים...";
            try
            {
                models = await OpenRouterClient.ListModelsAsync();
                if (IsDisposed) return;
                foreach (var p in Picks)
                {
                    var m = models.FirstOrDefault(x => x.Id == p[0]);
                    if (m == null) continue;
                    var b = new Button { Text = p[1] + "  ·  " + Cost(m), AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Color.White };
                    b.FlatAppearance.BorderColor = ComposeForm.Line;
                    b.Click += delegate { Pick(m); };
                    picks.Controls.Add(b);
                }
                int saved = LoadSavedTimes();
                Fill();
                status.Text = models.Count + " מודלים, מהזול ליקר." + (Secrets.HasOpenRouterKey ? " המפתח כבר שמור." : "") +
                              (saved > 0 ? "\nבעמודה \"מהירות\" מוצגים " + saved + " זמנים שמורים מהבנצ'מרק האחרון. אין צורך להריץ שוב." : "");
            }
            catch (Exception ex)
            {
                if (!IsDisposed) status.Text = "לא הצלחתי לטעון את רשימת המודלים: " + ex.GetBaseException().Message;
            }
        }

        static string Cost(OrModel m)
        {
            if (m.Free) return "חינם";
            return "$" + m.Per1000.ToString(m.Per1000 < 10 ? "0.00" : "0", CultureInfo.InvariantCulture);
        }

        void Pick(OrModel m)
        {
            selected = m.Id;
            search.Text = "";
            freeOnly.Checked = false;
            if (m.Free) onlyPrivate.Checked = false;
            Fill();
            ShowSelected();
        }

        void ShowSelected()
        {
            var m = models.FirstOrDefault(x => x.Id == selected);
            if (m != null) status.Text = "נבחר: " + m.Id + "  ·  " + Cost(m) + (m.Free ? "" : " ל-1,000 ניסוחים");
        }

        void Fill()
        {
            filling = true;
            list.BeginUpdate();
            list.Items.Clear();
            string q = search.Text.Trim();
            foreach (var m in models)
            {
                if (visionOnly.Checked && !m.Vision) continue;
                if (freeOnly.Checked && !m.Free) continue;
                if (q.Length > 0 && m.Id.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                string t;
                var it = new ListViewItem(new[] {
                    m.Id, Cost(m),
                    m.InPerM.ToString("0.###", CultureInfo.InvariantCulture),
                    m.OutPerM.ToString("0.###", CultureInfo.InvariantCulture),
                    m.Vision ? "כן" : "לא",
                    times.TryGetValue(m.Id, out t) ? t : ""
                });
                list.Items.Add(it);
                if (m.Id == selected) it.Selected = true;
            }
            list.EndUpdate();
            if (list.SelectedItems.Count > 0) list.SelectedItems[0].EnsureVisible();
            filling = false;
        }

        string Typed() { return key.Text.Trim().Trim('"', '\'', '`').Trim(); }

        /// The key to use: the one pasted now, else the saved one. null (with a message) when there is none.
        string KeyToUse()
        {
            string typed = Typed();
            string use = typed.Length > 0 ? typed : Secrets.LoadOpenRouterKey();
            if (use == null || use.Length < 20 || use.Any(c => c <= ' ' || c > '~'))
            {
                status.Text = "הדבק את המפתח המלא מ-OpenRouter (מתחיל ב-sk-or-).";
                return null;
            }
            return use;
        }

        /// A realistic request (system prompt + a screenshot-sized picture) to the chosen model and the quick picks, timed.
        async void Measure()
        {
            string use = KeyToUse();
            if (use == null) return;
            var ids = new List<string>();
            foreach (var id in new[] { selected }.Concat(Picks.Select(p => p[0])))
            {
                var m = models.FirstOrDefault(x => x.Id == id);
                if (m != null && m.Vision && !ids.Contains(id)) ids.Add(id);
            }
            if (ids.Count == 0) { status.Text = "בחר מודל שרואה מסך (או חכה שהרשימה תיטען)."; return; }

            measure.Enabled = false;
            save.Enabled = false;
            status.Text = "מודד " + ids.Count + " מודלים עם צילום מסך, כמה שניות...";
            byte[] img = SampleShot();
            string message = Prompts.BuildCompose(Ctx.WhatsApp, "en", "", "תענה לו שאני מגיע מחר", new Capture { Shot = img }, true);
            bool priv = onlyPrivate.Checked;
            var results = await Task.WhenAll(ids.Select(id =>
                OpenRouterClient.RewriteAsync(Prompts.System, message, img, CancellationToken.None, use, id, priv)).ToArray());
            if (IsDisposed) return;

            var lines = new List<KeyValuePair<double, string>>();
            for (int i = 0; i < ids.Count; i++)
            {
                var r = results[i];
                Log.Write("openrouter speed " + ids[i] + " ok=" + r.Ok + " secs=" + r.Seconds.ToString("0.00"));
                times[ids[i]] = r.Ok ? r.Seconds.ToString("0.0") + " שנ׳" : "נכשל";
                lines.Add(new KeyValuePair<double, string>(r.Ok ? r.Seconds : 1e9,
                    ids[i] + "  ·  " + (r.Ok ? r.Seconds.ToString("0.0") + " שנ׳" : "נכשל: " + r.Error)));
            }
            lines.Sort((a, b) => a.Key.CompareTo(b.Key));
            if (lines[0].Key < 1e9)
            {
                selected = lines[0].Value.Substring(0, lines[0].Value.IndexOf("  ·  "));
                status.Text = "המהיר ביותר: " + selected + " (נבחר, לחץ \"בדוק ושמור\")\n" +
                              string.Join("\n", lines.Select(l => l.Value).ToArray());
            }
            else status.Text = string.Join("\n", lines.Select(l => l.Value).ToArray());
            Fill();
            measure.Enabled = true;
            save.Enabled = true;
        }

        /// The speeds from the last full benchmark (bench.txt, written by Bench) so they show without running it again.
        int LoadSavedTimes()
        {
            int n = 0;
            try
            {
                string f = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Nisuach", "bench.txt");
                if (!System.IO.File.Exists(f)) return 0;
                var rx = new System.Text.RegularExpressions.Regex(@"^=== (\S+)\s+en=(\S+?)s\s+he=(\S+?)s\s*$");
                foreach (var line in System.IO.File.ReadAllLines(f, System.Text.Encoding.UTF8))
                {
                    var m = rx.Match(line);
                    if (!m.Success || times.ContainsKey(m.Groups[1].Value)) continue;
                    double a, b;
                    if (double.TryParse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out a) &&
                        double.TryParse(m.Groups[3].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out b))
                        times[m.Groups[1].Value] = ((a + b) / 2).ToString("0.0") + " שנ׳";
                    else times[m.Groups[1].Value] = "נכשל";
                    n++;
                }
            }
            catch { }
            return n;
        }

        static readonly System.Text.RegularExpressions.Regex BenchSkip = new System.Text.RegularExpressions.Regex(
            @"guard|safeguard|mythomax|lunaris|unslopnemo|cydonia|hy-mt|ui-tars|voxtral|schematron|ternary|lfm|reka-flash|^~|:tee|:free|embed|tts|whisper|omni",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// Times every non-free model up to $0.5 per million tokens on two fixed Hebrew samples (text only, made-up
        /// text, nothing of the user's) and saves the answers to bench.txt so the Hebrew quality can be read.
        async void Bench()
        {
            string use = KeyToUse();
            if (use == null) return;
            var list_ = models.Where(m => !m.Free && m.InPerM <= 0.5 && m.OutPerM <= 0.5 && !BenchSkip.IsMatch(m.Id)).ToList();
            if (list_.Count == 0) { status.Text = "הרשימה עוד לא נטענה."; return; }

            measure.Enabled = false; bench.Enabled = false; save.Enabled = false;
            string email = Prompts.BuildUser(Ctx.Email, "en", "", "היי דני, רציתי לבדוק אם קיבלת את ההצעה ששלחתי אתמול. אשמח לשמוע מה דעתך עד יום חמישי כי אנחנו צריכים לסגור את התקציב לפני סוף החודש.", null);
            string hebrew = Prompts.BuildUser(Ctx.WhatsApp, "he", "", "אני לא יכול להגיע היום לפגישה בגלל שהילד חולה אז אפשר לדחות למחר בבוקר אם זה מתאים לך", null);
            bool priv = onlyPrivate.Checked;
            var sem = new SemaphoreSlim(6);
            int done = 0;
            var rows = new List<string[]>();   // id, secs en, secs he, answer en, answer he
            string partial = "";
            try
            {
                string dir0 = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Nisuach");
                System.IO.Directory.CreateDirectory(dir0);
                partial = System.IO.Path.Combine(dir0, "bench-partial.txt");
                System.IO.File.WriteAllText(partial, "", new System.Text.UTF8Encoding(true));
            }
            catch { partial = ""; }
            var tasks = list_.Select(async m =>
            {
                await sem.WaitAsync();
                try
                {
                    var a = await OpenRouterClient.RewriteAsync(Prompts.System, email, null, CancellationToken.None, use, m.Id, priv);
                    var b = await OpenRouterClient.RewriteAsync(Prompts.System, hebrew, null, CancellationToken.None, use, m.Id, priv);
                    Log.Write("openrouter bench " + m.Id + " en=" + a.Ok + "/" + a.Seconds.ToString("0.00") + " he=" + b.Ok + "/" + b.Seconds.ToString("0.00"));
                    lock (rows)
                    {
                        var row = new[] { m.Id,
                            a.Ok ? a.Seconds.ToString("0.00", CultureInfo.InvariantCulture) : "FAIL", b.Ok ? b.Seconds.ToString("0.00", CultureInfo.InvariantCulture) : "FAIL",
                            a.Ok ? a.Text : a.Error, b.Ok ? b.Text : b.Error };
                        rows.Add(row);
                        if (partial.Length > 0)
                        {
                            try
                            {
                                System.IO.File.AppendAllText(partial,
                                    "=== " + row[0] + "  en=" + row[1] + "s  he=" + row[2] + "s\r\n[EN] " + row[3].Replace("\r", "").Replace("\n", " ⏎ ") +
                                    "\r\n[HE] " + row[4].Replace("\r", "").Replace("\n", " ⏎ ") + "\r\n", new System.Text.UTF8Encoding(true));
                            }
                            catch { }
                        }
                    }
                    if (a.Ok && b.Ok) times[m.Id] = ((a.Seconds + b.Seconds) / 2).ToString("0.0") + " שנ׳";
                    else times[m.Id] = "נכשל";
                }
                finally
                {
                    sem.Release();
                    int n = Interlocked.Increment(ref done);
                    if (!IsDisposed) status.Text = "בנצ'מרק: " + n + " מתוך " + list_.Count + "...";
                }
            }).ToArray();
            await Task.WhenAll(tasks);
            if (IsDisposed) return;

            string path = "";
            try
            {
                string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Nisuach");
                System.IO.Directory.CreateDirectory(dir);
                path = System.IO.Path.Combine(dir, "bench.txt");
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("BENCH " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + "  (sample en = email Hebrew->English, he = WhatsApp Hebrew->Hebrew)");
                foreach (var r in rows.OrderBy(x => x[1] == "FAIL" ? 1e9 : double.Parse(x[1], CultureInfo.InvariantCulture)))
                {
                    sb.AppendLine("=== " + r[0] + "  en=" + r[1] + "s  he=" + r[2] + "s");
                    sb.AppendLine("[EN] " + r[3].Replace("\r", "").Replace("\n", " ⏎ "));
                    sb.AppendLine("[HE] " + r[4].Replace("\r", "").Replace("\n", " ⏎ "));
                }
                System.IO.File.WriteAllText(path, sb.ToString(), new System.Text.UTF8Encoding(true));
            }
            catch (Exception ex) { path = "(לא הצלחתי לשמור: " + ex.Message + ")"; }

            var ok = rows.Where(x => x[1] != "FAIL" && x[2] != "FAIL")
                         .OrderBy(x => (double.Parse(x[1], CultureInfo.InvariantCulture) + double.Parse(x[2], CultureInfo.InvariantCulture)) / 2).ToList();
            status.Text = "הסתיים: " + ok.Count + " הצליחו, " + (rows.Count - ok.Count) + " נכשלו. המהירים ביותר:\n" +
                          string.Join("\n", ok.Take(8).Select(x => x[0] + "  ·  " + ((double.Parse(x[1], CultureInfo.InvariantCulture) + double.Parse(x[2], CultureInfo.InvariantCulture)) / 2).ToString("0.0") + " שנ׳").ToArray()) +
                          "\nהתשובות המלאות נשמרו ב: " + path;
            Fill();
            measure.Enabled = true; bench.Enabled = true; save.Enabled = true;
        }

        /// A picture about the size of a real window screenshot, with chat-like text.
        static byte[] SampleShot()
        {
            using (var bmp = new Bitmap(1400, 800))
            {
                using (var g = Graphics.FromImage(bmp))
                using (var f = new Font("Segoe UI", 16f))
                {
                    g.Clear(Color.White);
                    g.FillRectangle(new SolidBrush(Color.FromArgb(240, 242, 245)), 0, 0, 380, 800);
                    string[] lines = { "Hi! Can you send me the price for the kitchen renovation?", "I need it before Thursday if possible.", "Thanks, Sam" };
                    for (int i = 0; i < lines.Length; i++)
                        g.DrawString(lines[i], f, Brushes.Black, 420, 120 + i * 80);
                }
                using (var ms = new System.IO.MemoryStream())
                {
                    bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Jpeg);
                    return ms.ToArray();
                }
            }
        }

        async void TestAndSave()
        {
            string typed = Typed();
            string use = KeyToUse();
            if (use == null) return;
            var m = models.FirstOrDefault(x => x.Id == selected);
            if (m == null) { status.Text = "בחר מודל מהרשימה."; return; }

            save.Enabled = false;
            status.Text = "בודק את " + m.Id + "...";
            var r = await OpenRouterClient.RewriteAsync("You are a connection test.", "Reply with the single word OK.", null,
                                                        CancellationToken.None, use, m.Id, onlyPrivate.Checked);
            if (IsDisposed) return;
            save.Enabled = true;
            Log.Write("openrouter test ok=" + r.Ok + " model=" + m.Id + " secs=" + r.Seconds.ToString("0.00"));
            if (!r.Ok)
            {
                status.Text = r.Error + (r.AuthError ? "\n(הודבקו " + use.Length + " תווים, מתחיל ב-\"" + use.Substring(0, 6) + "\")" : "");
                return;
            }

            try { if (typed.Length > 0) Secrets.SaveOpenRouterKey(typed); }
            catch (Exception ex) { status.Text = "לא הצלחתי לשמור: " + ex.Message; return; }
            Settings.Provider = "openrouter";
            Settings.OpenRouterModel = m.Id;
            Settings.OpenRouterVision = m.Vision;
            Settings.OpenRouterPrivate = onlyPrivate.Checked;
            Settings.SendScreenshot = shot.Checked;
            Settings.Save();
            ClaudeClient.Shutdown();   // no need to keep a Claude process waiting
            key.Clear();
            Close();
            Toast.Pop("✓ OpenRouter מחובר ועובד (" + ClaudeClient.Pretty(m.Id) + ")", 3500);
        }
    }
}
