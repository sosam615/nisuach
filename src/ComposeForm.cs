using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace Nisuach
{
    /// The main window: "what should I write?" -> 3 versions -> press 1 / 2 / 3 to put it where you were typing.
    class ComposeForm : Form
    {
        internal static readonly Color Bg = Color.FromArgb(247, 246, 242);
        internal static readonly Color Ink = Color.FromArgb(34, 38, 41);
        internal static readonly Color Muted = Color.FromArgb(112, 117, 122);
        internal static readonly Color Accent = Color.FromArgb(31, 95, 108);
        internal static readonly Color Line = Color.FromArgb(214, 212, 205);

        readonly Capture cap;
        Ctx ctx;
        string lang;
        string style;
        bool done;
        readonly Dictionary<string, Button> styleBtns = new Dictionary<string, Button>();

        TextBox input;
        Label status;
        LinkLabel loginLink;
        FlowLayoutPanel results;
        readonly List<OptionButton> options = new List<OptionButton>();
        readonly Dictionary<Ctx, Button> ctxBtns = new Dictionary<Ctx, Button>();
        readonly Dictionary<string, Button> langBtns = new Dictionary<string, Button>();
        Button shortBtn, fullBtn;
        Label examples, keysHint, header;
        DraftView draft;
        bool free;

        CancellationTokenSource cts;
        int reqId;
        System.Windows.Forms.Timer spin;
        DateTime started;

        public ComposeForm(Capture capture)
        {
            cap = capture;
            ctx = ContextDetector.Detect(cap.Title, cap.Proc);
            lang = Settings.Language == "he" ? "he" : "en";
            style = Settings.Style ?? "";
            free = Settings.FreeMode;

            Text = "מנסח";
            Font = new Font("Segoe UI", 10f);
            BackColor = Bg;
            ForeColor = Ink;
            RightToLeft = RightToLeft.Yes;
            RightToLeftLayout = true;
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;   // the permanent taskbar button already represents the app
            TopMost = true;
            KeyPreview = true;
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.Manual;
            ClientSize = new Size(620, Math.Min(820, Screen.PrimaryScreen.WorkingArea.Height - 60));
            MinimumSize = new Size(480, 420);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            BuildUi();
            PlaceNearCursor();

            spin = new System.Windows.Forms.Timer { Interval = 200 };
            spin.Tick += delegate { status.Text = "כותב... " + (DateTime.Now - started).TotalSeconds.ToString("0") + " שנ׳"; };

            Shown += delegate { Activate(); input.Focus(); };
            FormClosed += delegate
            {
                if (cts != null) cts.Cancel();
                spin.Stop();
                if (dictLimit != null) dictLimit.Stop();
                if (Program.WindowRecording) { Program.WindowRecording = false; Recorder.Cancel(); }
                if (!done) Program.RestoreClipboard(cap.Saved);
            };
        }

        // ---------- UI ----------

        void BuildUi()
        {
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(14, 10, 14, 12), BackColor = Bg };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            header = new Label { AutoSize = true, ForeColor = Muted, Font = new Font("Segoe UI", 9f), Margin = new Padding(0, 0, 0, 4) };
            ShowHeader();
            root.Controls.Add(header);

            var modeRow = Flow();
            modeRow.Controls.Add(Caption("מה לקבל:"));
            shortBtn = Chip("3 ניסוחים קצרים");
            fullBtn = Chip("ניסוח חופשי – טקסט מלא");
            shortBtn.Click += delegate { SetMode(false); };
            fullBtn.Click += delegate { SetMode(true); };
            modeRow.Controls.Add(shortBtn);
            modeRow.Controls.Add(fullBtn);
            var modelsLink = new LinkLabel { AutoSize = true, Text = "מודלים ומחירים", LinkColor = Accent, Margin = new Padding(10, 9, 0, 0) };
            modelsLink.LinkClicked += delegate { OpenRouterForm.Open(); };
            modeRow.Controls.Add(modelsLink);
            root.Controls.Add(modeRow);

            var langRow = Flow();
            langRow.Controls.Add(Caption("תענה ב:"));
            AddLang(langRow, "en", "אנגלית");
            AddLang(langRow, "he", "עברית");
            root.Controls.Add(langRow);

            var styleRow = Flow();
            styleRow.Controls.Add(Caption("סגנון:"));
            foreach (var s in Prompts.Styles)
            {
                string key = s[0];
                var b = Chip(s[1]);
                b.Click += delegate
                {
                    style = key; Settings.Style = key; Settings.Save(); Repaint();
                    if (input.Text.Trim().Length > 0 || cap.Text.Trim().Length > 0) Run();
                };
                styleBtns[key] = b;
                styleRow.Controls.Add(b);
            }
            root.Controls.Add(styleRow);

            var ctxRow = Flow();
            ctxRow.Controls.Add(Caption("לאן:"));
            foreach (var c in Prompts.All)
            {
                var cc = c;
                var b = Chip(Prompts.Label(c));
                b.Click += delegate { ctx = cc; Repaint(); if (input.Text.Trim().Length > 0) Run(); };
                ctxBtns[c] = b;
                ctxRow.Controls.Add(b);
            }
            root.Controls.Add(ctxRow);

            root.Controls.Add(new Label
            {
                AutoSize = true, Margin = new Padding(0, 10, 0, 0), Font = new Font("Segoe UI Semibold", 10.5f),
                Text = "מה לכתוב?"
            });
            examples = new Label { AutoSize = true, ForeColor = Muted, Font = new Font("Segoe UI", 8.5f), Margin = new Padding(0, 0, 0, 2) };
            root.Controls.Add(examples);

            input = new TextBox
            {
                Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.White, Font = new Font("Segoe UI", 11.5f), AcceptsReturn = true, Height = 74,
                Margin = new Padding(0, 2, 0, 0)
            };
            input.TextChanged += delegate { SetDir(input); };
            root.Controls.Add(input);

            if (cap.Text.Trim().Length > 0)
            {
                string sel = cap.Text.Trim().Replace("\r", " ").Replace("\n", " ");
                if (sel.Length > 90) sel = sel.Substring(0, 87) + "...";
                root.Controls.Add(new Label { AutoSize = true, ForeColor = Muted, Font = new Font("Segoe UI", 8.5f), Margin = new Padding(0, 4, 0, 0), Text = "טקסט מסומן: " + sel });
            }

            var statusRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0, 8, 0, 2) };
            var go = Primary("כתוב  (Enter)");
            go.Click += delegate { Run(); };
            status = new Label { AutoSize = true, ForeColor = Muted, Margin = new Padding(12, 8, 0, 0) };
            loginLink = new LinkLabel { AutoSize = true, Visible = false, LinkColor = Accent, Margin = new Padding(8, 8, 0, 0) };
            loginLink.LinkClicked += delegate
            {
                if (Ai.Provider == "openrouter") OpenRouterForm.Open();
                else GeminiKeyForm.Open();   // a working Gemini key also gets around a refused Claude login
            };
            statusRow.Controls.Add(go);
            dictBtn = new Button
            {
                Text = DictIdle, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Color.White, ForeColor = Ink,
                Padding = new Padding(10, 4, 10, 4), Margin = new Padding(8, 0, 0, 0), Cursor = Cursors.Hand, TabStop = false,
                Font = new Font("Segoe UI Semibold", 10f)
            };
            dictBtn.FlatAppearance.BorderColor = Accent;
            dictBtn.Click += delegate { ToggleDictate(); };
            statusRow.Controls.Add(dictBtn);
            statusRow.Controls.Add(status);
            statusRow.Controls.Add(loginLink);
            root.Controls.Add(statusRow);

            results = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true,
                Margin = new Padding(0, 4, 0, 0), Padding = new Padding(0)
            };
            results.Resize += delegate { LayoutOptions(); };
            root.Controls.Add(results);

            keysHint = new Label { AutoSize = true, ForeColor = Muted, Font = new Font("Segoe UI", 8.5f), Margin = new Padding(0, 6, 0, 0) };
            root.Controls.Add(keysHint);

            root.RowCount = root.Controls.Count;
            for (int i = 0; i < root.RowCount; i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles[root.Controls.GetChildIndex(results)] = new RowStyle(SizeType.Percent, 100);
            Controls.Add(root);
            Repaint();
        }

        // ---------- dictation: the "הכתב" button (same recorder and Gemini speech-to-text as Ctrl+Alt+V) ----------

        const string DictIdle = "הכתב";
        Button dictBtn;
        bool dictBusy;
        System.Windows.Forms.Timer dictLimit;

        /// First click: start recording. Second click: stop, turn the speech into text and add it to the box.
        public async void ToggleDictate()
        {
            if (dictBusy) return;
            dictBusy = true;
            try
            {
                if (!Recorder.Active)
                {
                    if (!Secrets.HasGeminiKey)
                    {
                        status.Text = "הכתבה צריכה מפתח Gemini.";
                        GeminiKeyForm.Open();
                        return;
                    }
                    string err = Recorder.Start();
                    if (err != null)
                    {
                        Log.Write("voice start failed (window): " + err);
                        status.Text = "לא הצלחתי להקליט: " + err;
                        return;
                    }
                    Program.WindowRecording = true;
                    Program.SetMic(MicButton.Mode.Recording);
                    System.Media.SystemSounds.Asterisk.Play();
                    dictBtn.Text = "סיים הקלטה";
                    dictBtn.BackColor = Color.FromArgb(150, 52, 44);
                    dictBtn.ForeColor = Color.White;
                    status.Text = "● מקליט... דבר עברית או אנגלית, ולחץ שוב לסיום";
                    if (dictLimit == null)
                    {
                        dictLimit = new System.Windows.Forms.Timer { Interval = 5 * 60 * 1000 };   // a forgotten recording stops after 5 minutes
                        dictLimit.Tick += delegate { dictLimit.Stop(); if (Recorder.Active) ToggleDictate(); };
                    }
                    dictLimit.Stop(); dictLimit.Start();
                    input.Focus();
                    return;
                }

                if (dictLimit != null) dictLimit.Stop();
                Program.WindowRecording = false;
                double secs = Recorder.Seconds;
                string e2;
                byte[] wav = Recorder.Stop(out e2);
                dictBtn.Text = DictIdle;
                dictBtn.BackColor = Color.White;
                dictBtn.ForeColor = Ink;
                if (wav == null) { status.Text = "ההקלטה נכשלה: " + e2; return; }
                if (secs < 0.6) { status.Text = "ההקלטה קצרה מדי"; return; }

                dictBtn.Enabled = false;
                Program.SetMic(MicButton.Mode.Working);
                status.Text = "● מתמלל...";
                var r = await GeminiClient.TranscribeAsync(wav, CancellationToken.None);
                Log.Write("voice(window) ok=" + r.Ok + " model=" + r.Model + " audioSecs=" + secs.ToString("0.0") + " secs=" + r.Seconds.ToString("0.00") +
                          " len=" + (r.Text == null ? 0 : r.Text.Length) + (r.Ok ? "" : " error=" + r.Error));
                if (IsDisposed) return;
                if (!r.Ok) { status.Text = r.Error; return; }
                string t = r.Text.Replace("\r\n", " ").Replace("\n", " ").Trim();
                if (t.Length == 0) { status.Text = "לא שמעתי דיבור"; return; }
                bool needSpace = input.TextLength > 0 && !char.IsWhiteSpace(input.Text[input.TextLength - 1]);
                input.AppendText((needSpace ? " " : "") + t);
                input.Focus();
                status.Text = "✓ הוכתב · " + r.Seconds.ToString("0.0") + " שנ׳  ·  Enter = כתוב";
            }
            finally
            {
                dictBusy = false;
                if (!Recorder.Active) Program.SetMic(MicButton.Mode.Idle);
                if (!IsDisposed) dictBtn.Enabled = true;
            }
        }

        void ShowHeader()
        {
            string where = string.IsNullOrEmpty(cap.Title) ? "" : ContextDetector.Source(cap.Title, cap.Proc);
            header.Text = (where.Length > 0 ? "איפה: " + where + (cap.Shot != null ? "  ·  רואה את המסך" : "") + "   ·   " : "") + Ai.Name;
        }

        void SetMode(bool full)
        {
            if (free == full) return;
            free = full; Settings.FreeMode = full; Settings.Save();
            if (cts != null) cts.Cancel();
            reqId++;
            spin.Stop();
            status.Text = "";
            ClearOptions();
            Repaint();
            input.Focus();
        }

        FlowLayoutPanel Flow() { return new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = new Padding(0, 1, 0, 1) }; }

        Label Caption(string t) { return new Label { Text = t, AutoSize = true, ForeColor = Muted, Margin = new Padding(6, 9, 0, 0) }; }

        Button Chip(string t)
        {
            var b = new Button
            {
                Text = t, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlatStyle = FlatStyle.Flat,
                Padding = new Padding(6, 1, 6, 1), Margin = new Padding(3), Cursor = Cursors.Hand, TabStop = false
            };
            b.FlatAppearance.BorderColor = Line;
            return b;
        }

        void AddLang(FlowLayoutPanel row, string key, string label)
        {
            var b = Chip(label);
            b.Font = new Font("Segoe UI Semibold", 10.5f);
            b.Padding = new Padding(12, 2, 12, 2);
            b.Click += delegate
            {
                lang = key; Settings.Language = key; Settings.Save(); Repaint();
                if (input.Text.Trim().Length > 0) Run();
            };
            langBtns[key] = b;
            row.Controls.Add(b);
        }

        Button Primary(string t)
        {
            var b = new Button
            {
                Text = t, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Accent, ForeColor = Color.White,
                Padding = new Padding(14, 4, 14, 4), Margin = new Padding(0), Cursor = Cursors.Hand, TabStop = false,
                Font = new Font("Segoe UI Semibold", 10f)
            };
            b.FlatAppearance.BorderColor = Accent;
            return b;
        }

        static void PaintChip(Button b, bool on)
        {
            b.BackColor = on ? Accent : Color.White;
            b.ForeColor = on ? Color.White : Ink;
            b.FlatAppearance.BorderColor = on ? Accent : Line;
        }

        void Repaint()
        {
            foreach (var kv in ctxBtns) PaintChip(kv.Value, kv.Key == ctx);
            foreach (var kv in langBtns) PaintChip(kv.Value, kv.Key == lang);
            foreach (var kv in styleBtns) PaintChip(kv.Value, kv.Key == style);
            // spelling fix keeps the text's own language, so the language choice doesn't apply
            foreach (var kv in langBtns) kv.Value.Enabled = free || style != "spell";
            PaintChip(shortBtn, !free);
            PaintChip(fullBtn, free);
            examples.Text = free
                ? "למשל: \"תכתוב לי מייל להצעת מחיר לשיפוץ מטבח\" · \"מכתב ביטול מנוי\" · \"פוסט על העסק שלי\""
                : "למשל: \"תכתוב תגובה שאני מסכים\" · \"תענה לו שאני מגיע מחר\" · \"מייל שמבקש הנחה\" · או פשוט הטיוטה שלך";
            keysHint.Text = free
                ? "אפשר לתקן את הטקסט כאן לפני ההכנסה (למשל מה שבסוגריים)  ·  Ctrl+Enter = הכנס  ·  Esc סוגר"
                : "בחר 1 / 2 / 3 (או קליק) – הטקסט נכנס איפה שכתבת  ·  Esc סוגר  ·  Shift+Enter = שורה חדשה";
        }

        static void SetDir(TextBox tb)
        {
            var want = HasHebrew(tb.Text) || tb.Text.Length == 0 ? RightToLeft.Yes : RightToLeft.No;
            if (tb.RightToLeft != want) tb.RightToLeft = want;
        }

        internal static bool HasHebrew(string s)
        {
            foreach (char ch in s) if (ch >= '֐' && ch <= '׿') return true;
            return false;
        }

        void PlaceNearCursor()
        {
            var pt = Cursor.Position;
            var wa = Screen.FromPoint(pt).WorkingArea;
            int x = Math.Max(wa.Left, Math.Min(pt.X - Width / 2, wa.Right - Width));
            int y = Math.Max(wa.Top, Math.Min(pt.Y - Height / 2, wa.Bottom - Height));
            Location = new Point(x, y);
        }

        void LayoutOptions()
        {
            // always leave room for the vertical scrollbar so a horizontal one never appears
            int w = results.Width - SystemInformation.VerticalScrollBarWidth - 6;
            if (w < 100) return;
            results.SuspendLayout();
            foreach (var o in options) o.FitTo(w);
            if (draft != null) draft.FitTo(w, results.Height - 8);
            results.ResumeLayout();
        }

        // ---------- behavior ----------

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            Keys k = keyData & Keys.KeyCode;
            bool ctrl = (keyData & Keys.Control) != 0;
            int n = k >= Keys.D1 && k <= Keys.D3 ? k - Keys.D0 : (k >= Keys.NumPad1 && k <= Keys.NumPad3 ? k - Keys.NumPad0 : 0);
            if (n > 0 && options.Count >= n && (ctrl || !input.Focused || input.Text.Length == 0)) { Choose(n - 1); return true; }
            if (keyData == Keys.Escape) { Close(); return true; }
            if (keyData == Keys.Enter && input.Focused) { Run(); return true; }
            if (keyData == (Keys.Control | Keys.Enter) && draft != null) { Insert(draft.Body); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        async void Run()
        {
            string req = input.Text.Trim();
            if (req.Length == 0 && cap.Text.Trim().Length > 0) req = style == "spell" && !free ? "תתקן את הטקסט המסומן" : "תשפר את הטקסט המסומן";
            bool full = free;
            if (req.Length == 0) { status.Text = "כתוב מה לנסח"; input.Focus(); return; }

            if (cts != null) cts.Cancel();
            cts = new CancellationTokenSource();
            int my = ++reqId;

            ClearOptions();
            loginLink.Visible = false;
            started = DateTime.Now;
            spin.Start();

            RewriteResult r;
            ShowHeader();
            try { r = await Ai.RewriteAsync(Prompts.BuildCompose(ctx, lang, style, req, cap, false, full), cap.Shot, cts.Token); }
            catch (Exception ex) { r = new RewriteResult { Error = ex.Message }; }

            if (my != reqId || IsDisposed) return;
            spin.Stop();
            Log.Write("compose ok=" + r.Ok + " model=" + r.Model + " secs=" + r.Seconds.ToString("0.00") + " shot=" + (cap.Shot != null) +
                      (r.Ok ? "" : " error=" + r.Error));

            if (!r.Ok)
            {
                status.Text = r.Error.Length > 140 ? r.Error.Substring(0, 140) + "..." : r.Error;
                loginLink.Text = Ai.Provider == "openrouter" ? "הגדרות OpenRouter"
                               : Ai.Provider == "gemini" ? "הגדר מפתח Gemini" : "אפשר להשתמש ב-Gemini";
                loginLink.Visible = r.AuthError;
                return;
            }
            if (full)
            {
                draft = new DraftView(r.Text);
                draft.InsertClicked += delegate { Insert(draft.Body); };
                draft.CopyClicked += delegate(string t)
                {
                    Program.SetClipboardText(t);
                    done = true;   // keep it on the clipboard when the window closes
                    status.Text = "✓ הועתק";
                };
                results.Controls.Add(draft);
                LayoutOptions();
                status.Text = "✓ " + ClaudeClient.Pretty(r.Model) + " · " + r.Seconds.ToString("0.0") + " שנ׳";
                return;
            }
            var versions = Prompts.SplitVersions(r.Text);
            for (int i = 0; i < versions.Length && i < 3; i++)
            {
                int idx = i;
                var o = new OptionButton(i + 1, versions[i]);
                o.Click += delegate { Choose(idx); };
                options.Add(o);
                results.Controls.Add(o);
            }
            LayoutOptions();
            status.Text = "✓ " + ClaudeClient.Pretty(r.Model) + " · " + r.Seconds.ToString("0.0") + " שנ׳  ·  " +
                          (options.Count == 1 ? "Enter או 1 להכנסה" : "בחר 1 / 2 / 3");
            if (options.Count > 0) options[0].Focus();
        }

        void ClearOptions()
        {
            foreach (var o in options) o.Dispose();
            options.Clear();
            if (draft != null) { draft.Dispose(); draft = null; }
            results.Controls.Clear();
        }

        void Choose(int i)
        {
            if (i < 0 || i >= options.Count) return;
            Insert(options[i].Body);
        }

        void Insert(string t)
        {
            done = true;
            Hide();
            if (cap.Hwnd == IntPtr.Zero)
            {
                Program.SetClipboardText(t);
                Toast.Pop("✓ הועתק – הדבק עם Ctrl+V", 2500);
            }
            else Program.PasteInto(cap.Hwnd, t, null);   // the chosen text stays on the clipboard too
            Close();
        }
    }

    /// A full free-written text: editable, with the email subject (if there is one) in its own line.
    class DraftView : Panel
    {
        readonly TextBox subject, body;
        readonly Label subjectCaption;
        readonly Button insert, copy, copySubject;

        public event Action InsertClicked;
        public event Action<string> CopyClicked;

        public string Body { get { return body.Text; } }

        public DraftView(string text)
        {
            Margin = new Padding(0);
            string subj = "", rest = text.Trim();
            var m = System.Text.RegularExpressions.Regex.Match(rest, "^(Subject|נושא)\\s*:\\s*([^\r\n]*)(\r?\n)*");
            if (m.Success) { subj = m.Groups[2].Value.Trim(); rest = rest.Substring(m.Length); }

            if (subj.Length > 0)
            {
                subjectCaption = new Label { Text = "נושא:", AutoSize = true, ForeColor = ComposeForm.Muted };
                subject = Box(subj, false);
                copySubject = Btn("העתק נושא", false);
                copySubject.Click += delegate { if (CopyClicked != null) CopyClicked(subject.Text); };
                Controls.Add(subjectCaption); Controls.Add(subject); Controls.Add(copySubject);
            }
            body = Box(rest, true);
            insert = Btn("הכנס לשם  (Ctrl+Enter)", true);
            insert.Click += delegate { if (InsertClicked != null) InsertClicked(); };
            copy = Btn("העתק", false);
            copy.Click += delegate { if (CopyClicked != null) CopyClicked(body.Text); };
            Controls.Add(body); Controls.Add(insert); Controls.Add(copy);
        }

        static TextBox Box(string text, bool multi)
        {
            return new TextBox
            {
                Text = text, Multiline = multi, AcceptsReturn = multi, ScrollBars = multi ? ScrollBars.Vertical : ScrollBars.None,
                BorderStyle = BorderStyle.FixedSingle, BackColor = Color.White, Font = new Font("Segoe UI", 11f),
                RightToLeft = ComposeForm.HasHebrew(text) ? RightToLeft.Yes : RightToLeft.No
            };
        }

        static Button Btn(string text, bool primary)
        {
            var b = new Button
            {
                Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
                Padding = new Padding(8, 2, 8, 2), Margin = new Padding(0),
                BackColor = primary ? ComposeForm.Accent : Color.White, ForeColor = primary ? Color.White : ComposeForm.Ink
            };
            b.FlatAppearance.BorderColor = primary ? ComposeForm.Accent : ComposeForm.Line;
            return b;
        }

        /// The parent window is right-to-left (mirrored), so x grows from the right edge.
        public void FitTo(int width, int height)
        {
            height = Math.Max(220, height);
            Size = new Size(width, height);
            int y = 0;
            if (subject != null)
            {
                subjectCaption.Location = new Point(0, y + 5);
                copySubject.Location = new Point(width - copySubject.Width, y);
                int left = subjectCaption.Width + 6;
                subject.SetBounds(left, y + 2, Math.Max(80, width - left - copySubject.Width - 8), subject.Height);
                y += Math.Max(subject.Height, copySubject.Height) + 8;
            }
            int btnH = Math.Max(insert.Height, copy.Height);
            body.SetBounds(0, y, width, Math.Max(80, height - y - btnH - 8));
            insert.Location = new Point(0, body.Bottom + 8);
            copy.Location = new Point(insert.Width + 8, body.Bottom + 8);
        }
    }

    /// One numbered version. Click / Enter / its number = use it.
    class OptionButton : Button
    {
        public readonly string Body;
        readonly int num;
        readonly bool rtl;
        static readonly Font BodyFont = new Font("Segoe UI", 11f);
        static readonly Font NumFont = new Font("Segoe UI Semibold", 11f);
        const int Pad = 12, Badge = 28;

        public OptionButton(int n, string body)
        {
            num = n; Body = body; rtl = ComposeForm.HasHebrew(body);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderColor = ComposeForm.Line;
            BackColor = Color.White;
            Cursor = Cursors.Hand;
            Margin = new Padding(0, 0, 0, 8);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        public void FitTo(int width)
        {
            int textW = Math.Max(60, width - Badge - Pad * 3);
            var sz = TextRenderer.MeasureText(Body, BodyFont, new Size(textW, 10000), Flags());
            Size = new Size(width, Math.Max(Badge + Pad * 2, sz.Height + Pad * 2));
        }

        TextFormatFlags Flags()
        {
            var f = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix;
            if (rtl) f |= TextFormatFlags.RightToLeft | TextFormatFlags.Right;
            return f;
        }

        bool hot;
        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            bool on = hot || Focused;
            g.Clear(on ? Color.FromArgb(236, 244, 245) : Color.White);
            using (var pen = new Pen(on ? ComposeForm.Accent : ComposeForm.Line, on ? 2f : 1f))
                g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);

            // number badge on the right (Hebrew UI), text to its left
            var badge = new Rectangle(Width - Pad - Badge, Pad, Badge, Badge);
            using (var b = new SolidBrush(ComposeForm.Accent)) g.FillEllipse(b, badge);
            TextRenderer.DrawText(g, num.ToString(), NumFont, badge, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            var textRect = new Rectangle(Pad, Pad, Width - Badge - Pad * 3, Height - Pad * 2);
            TextRenderer.DrawText(g, Body, BodyFont, textRect, ComposeForm.Ink, Flags());
        }
    }
}
