using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace Nisuach
{
    /// Where the user pastes their Gemini API key. It is tested, then saved encrypted for this Windows user.
    class GeminiKeyForm : Form
    {
        const string KeyPage = "https://aistudio.google.com/apikey";

        static readonly string[][] Models = {
            new[] { "gemini-4-hydrogen", "איכות  ·  Gemini 4 Hydrogen" },
            new[] { "gemini-3.5-flash-lite", "מהיר  ·  Gemini 3.5 Flash-Lite" },
            new[] { "gemini-3.8-flash", "Gemini 3.8 Flash" }
        };

        static GeminiKeyForm open;

        readonly TextBox key;
        readonly ComboBox model;
        readonly CheckBox shot;
        readonly Label status;
        readonly Button save;

        public static void Open()
        {
            if (open == null || open.IsDisposed) open = new GeminiKeyForm();
            open.Show();
            open.Activate();
        }

        GeminiKeyForm()
        {
            Text = "מנסח – מפתח Gemini";
            Font = new Font("Segoe UI", 10f);
            BackColor = ComposeForm.Bg;
            ForeColor = ComposeForm.Ink;
            RightToLeft = RightToLeft.Yes;
            RightToLeftLayout = true;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            TopMost = true;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(540, 500);
            AutoScroll = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var root = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(16, 12, 16, 12) };
            const int W = 500;

            root.Controls.Add(Note("1. לוחצים על הקישור ויוצרים מפתח (Create API key).\n2. מדביקים אותו כאן ולוחצים \"בדוק ושמור\".\nהמפתח נשמר מוצפן במחשב הזה בלבד.", W, ComposeForm.Ink));

            var link = new LinkLabel { AutoSize = true, Text = "קבלת מפתח מ-Google AI Studio", LinkColor = ComposeForm.Accent, Margin = new Padding(3, 4, 3, 8) };
            link.LinkClicked += delegate { OpenInChrome(KeyPage); };
            root.Controls.Add(link);

            key = new TextBox { Width = W, UseSystemPasswordChar = true, RightToLeft = RightToLeft.No, Font = new Font("Segoe UI", 11f) };
            root.Controls.Add(key);

            var reveal = new CheckBox { Text = "הצג את מה שהודבק", AutoSize = true, Margin = new Padding(3, 4, 3, 0) };
            reveal.CheckedChanged += delegate { key.UseSystemPasswordChar = !reveal.Checked; };
            root.Controls.Add(reveal);

            model = new ComboBox { Width = 300, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(3, 8, 3, 3) };
            foreach (var m in Models) model.Items.Add(m[1]);
            int current = Array.FindIndex(Models, m => m[0] == Settings.GeminiModel);
            model.SelectedIndex = current < 0 ? 0 : current;
            root.Controls.Add(model);

            shot = new CheckBox { Text = "שלח גם צילום של החלון (כדי לענות להודעה שעל המסך)", AutoSize = true, Checked = Settings.SendScreenshot, Margin = new Padding(3, 10, 3, 0) };
            root.Controls.Add(shot);
            root.Controls.Add(Note("שים לב: במפתח חינמי Google משתמשת בתוכן שנשלח (טקסט וצילום) לשיפור המוצרים שלה, ובודקים אנושיים עשויים לראות אותו. במסלול בתשלום לא. אל תשלח כך דברים רגישים.", W, ComposeForm.Muted));

            var row = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 10, 0, 0) };
            save = new Button { Text = "בדוק ושמור", AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = ComposeForm.Accent, ForeColor = Color.White, Padding = new Padding(14, 4, 14, 4) };
            save.Click += delegate { TestAndSave(); };
            row.Controls.Add(save);
            if (Secrets.HasGeminiKey)
            {
                var forget = new Button { Text = "מחק את המפתח השמור", AutoSize = true, FlatStyle = FlatStyle.Flat, Padding = new Padding(8, 4, 8, 4), Margin = new Padding(10, 3, 3, 3) };
                forget.Click += delegate
                {
                    Secrets.DeleteGeminiKey();
                    Settings.Provider = "claude"; Settings.Save();
                    status.Text = "המפתח נמחק. חזרנו ל-Claude.";
                    forget.Enabled = false;
                };
                row.Controls.Add(forget);
            }
            root.Controls.Add(row);

            status = Note(Secrets.HasGeminiKey ? "כבר שמור מפתח. אפשר להשאיר ריק ולשנות רק את ההגדרות." : "", W, ComposeForm.Ink);
            root.Controls.Add(status);

            Controls.Add(root);
            AcceptButton = save;
            Shown += delegate { Activate(); key.Focus(); };
        }

        static Label Note(string text, int width, Color color)
        {
            return new Label { Text = text, AutoSize = true, MaximumSize = new Size(width, 0), ForeColor = color, Margin = new Padding(3, 4, 3, 2) };
        }

        async void TestAndSave()
        {
            string typed = key.Text.Trim().Trim('"', '\'', '`').Trim();
            Settings.GeminiModel = Models[model.SelectedIndex][0];
            Settings.SendScreenshot = shot.Checked;

            if (typed.Length == 0 && Secrets.HasGeminiKey)
            {
                Settings.Provider = "gemini"; Settings.Save();
                Close();
                return;
            }
            if (typed.Length < 20 || typed.Any(c => c <= ' ' || c > '~'))
            {
                status.Text = "זה לא נראה כמו מפתח. הדבק את המפתח המלא, בלי רווחים.";
                return;
            }

            save.Enabled = false;
            status.Text = "בודק...";
            var r = await GeminiClient.RewriteAsync("You are a connection test.", "Reply with the single word OK.", null, CancellationToken.None, typed);
            if (IsDisposed) return;
            save.Enabled = true;
            Log.Write("gemini key test ok=" + r.Ok + " model=" + r.Model + " secs=" + r.Seconds.ToString("0.00"));
            if (!r.Ok)
            {
                // only the length and the first 4 characters, so a wrong paste is easy to recognise
                status.Text = r.Error + "\n(הודבקו " + typed.Length + " תווים, מתחיל ב-\"" + typed.Substring(0, 4) +
                              "\". מפתח Gemini רגיל מתחיל ב-AIza ואורכו כ-39 תווים.)";
                return;
            }

            try { Secrets.SaveGeminiKey(typed); }
            catch (Exception ex) { status.Text = "לא הצלחתי לשמור: " + ex.Message; return; }
            Settings.Provider = "gemini";
            Settings.Save();
            ClaudeClient.Shutdown();   // no need to keep a Claude process waiting
            key.Clear();
            Close();
            Toast.Pop("✓ Gemini מחובר ועובד (" + ClaudeClient.Pretty(r.Model) + ")", 3500);
        }

        /// The user's own Chrome profile ("Default"), not whichever browser/profile Windows would pick.
        internal static void OpenInChrome(string url)
        {
            string[] roots = {
                Environment.GetEnvironmentVariable("ProgramW6432"),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            };
            try
            {
                foreach (var r in roots)
                {
                    if (string.IsNullOrEmpty(r)) continue;
                    string exe = Path.Combine(r, "Google", "Chrome", "Application", "chrome.exe");
                    if (File.Exists(exe)) { Process.Start(exe, "--profile-directory=Default " + url); return; }
                }
                Process.Start(url);
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "מנסח"); }
        }
    }
}
