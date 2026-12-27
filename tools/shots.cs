// Renders the README screenshots from the real windows, filled with made-up demo text.
// Run with tools\shots.ps1. No key, no network call to a model, nothing from the user's data.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Nisuach
{
    static class Shots
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
        static string outDir;

        static object Get(object o, string name) { return o.GetType().GetField(name, Any).GetValue(o); }

        static void Pump(int ms)
        {
            var until = DateTime.Now.AddMilliseconds(ms);
            while (DateTime.Now < until) { Application.DoEvents(); Thread.Sleep(15); }
        }

        static void Save(Control c, string name)
        {
            Pump(400);
            using (var bmp = new Bitmap(c.Width, c.Height))
            {
                c.DrawToBitmap(bmp, new Rectangle(0, 0, c.Width, c.Height));
                bmp.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png);
            }
        }

        static ComposeForm Compose(bool free, string request, string[] versions, string draftText)
        {
            Settings.FreeMode = free;
            var f = new ComposeForm(new Capture { Title = "Inbox - Gmail - Google Chrome", Proc = "chrome" });
            f.Show();
            f.Location = new Point(-4000, 20);
            f.ClientSize = new Size(f.ClientSize.Width, free ? 940 : 1010);
            ((TextBox)Get(f, "input")).Text = request;
            ((TextBox)Get(f, "input")).Select(0, 0);
            var results = (FlowLayoutPanel)Get(f, "results");
            if (versions != null)
            {
                var options = (List<OptionButton>)Get(f, "options");
                for (int i = 0; i < versions.Length; i++)
                {
                    var o = new OptionButton(i + 1, versions[i]);
                    options.Add(o);
                    results.Controls.Add(o);
                }
            }
            else
            {
                var d = new DraftView(draftText);
                typeof(ComposeForm).GetField("draft", Any).SetValue(f, d);
                results.Controls.Add(d);
            }
            typeof(ComposeForm).GetMethod("LayoutOptions", Any).Invoke(f, null);
            ((Label)Get(f, "status")).Text = versions != null ? "✓ Qwen 4 35B · 2.6 שנ׳  ·  בחר 1 / 2 / 3" : "✓ Qwen 4 35B · 3.9 שנ׳";
            return f;
        }

        [STAThread]
        static void Main(string[] args)
        {
            outDir = args[0];
            Directory.CreateDirectory(outDir);
            SetProcessDPIAware();
            Settings.Provider = "openrouter";
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            var f = Compose(false, "תענה לו שאני מאשר את ההצעה ורוצה להתחיל ביום חמישי", new[] {
                "Hi Sam,\r\n\r\nThanks for sending the proposal. I'm happy to approve it, and I'd like to get started on Thursday.\r\n\r\nBest,",
                "Hi Sam, the proposal is approved. Can we start on Thursday?",
                "Hello Sam,\r\n\r\nThe proposal looks good to me, so let's go ahead. Thursday works well for me as a starting day.\r\n\r\nThanks,"
            }, null);
            Save(f, "compose");
            f.Close();

            f = Compose(true, "תכתוב מייל עם הצעת מחיר לשיפוץ מטבח עבור Sam", null,
                "נושא: הצעת מחיר לשיפוץ המטבח\r\n\r\nהיי Sam,\r\n\r\nתודה על הפנייה. להלן הצעת המחיר לשיפוץ המטבח:\r\n\r\n" +
                "• פירוק המטבח הקיים ופינוי הפסולת\r\n• התקנת ארונות ומשטח עבודה חדשים\r\n• עבודות אינסטלציה וחשמל\r\n\r\n" +
                "מחיר: [מחיר]\r\nלוח זמנים: [משך העבודה]\r\nתנאי תשלום: [תנאי תשלום]\r\nההצעה בתוקף עד [תאריך].\r\n\r\nאשמח לתאם ביקור קצר לפני שמתחילים.\r\n\r\nבברכה,");
            Save(f, "free-writing");
            f.Close();

            var gem = (Form)Activator.CreateInstance(typeof(GeminiKeyForm), true);
            gem.StartPosition = FormStartPosition.Manual;
            gem.Location = new Point(-4000, 20);
            gem.Show();
            gem.Location = new Point(-4000, 20);
            Save(gem, "gemini-key");
            gem.Close();

            var or = (Form)Activator.CreateInstance(typeof(OpenRouterForm), true);
            or.StartPosition = FormStartPosition.Manual;
            or.Location = new Point(-4000, 20);
            or.Show();
            or.Location = new Point(-4000, 20);
            var list = (ListView)Get(or, "list");
            for (int i = 0; i < 200 && list.Items.Count == 0; i++) Pump(100);
            ((TextBox)Get(or, "search")).Text = "qwen";
            Save(or, "openrouter");
            or.Close();

            typeof(Program).GetMethod("BuildTray", Any).Invoke(null, null);
            var tray = (NotifyIcon)typeof(Program).GetField("tray", Any).GetValue(null);
            var menu = tray.ContextMenuStrip;
            tray.Visible = false;
            menu.Show(new Point(60, 60));
            Pump(500);
            using (var bmp = new Bitmap(menu.Width, menu.Height))
            {
                menu.DrawToBitmap(bmp, new Rectangle(0, 0, menu.Width, menu.Height));
                bmp.Save(Path.Combine(outDir, "tray-menu.png"), ImageFormat.Png);
            }
            menu.Close();
            tray.Dispose();

            using (var sheet = new Bitmap(520, 150))
            {
                using (var g = Graphics.FromImage(sheet))
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    g.Clear(Color.FromArgb(240, 238, 232));
                    var modes = new[] { MicButton.Mode.Idle, MicButton.Mode.Recording, MicButton.Mode.Working };
                    var labels = new[] { "מוכן", "מקליט", "מתמלל" };
                    var font = new Font("Segoe UI", 11f);
                    var sf = new StringFormat(StringFormatFlags.DirectionRightToLeft) { Alignment = StringAlignment.Center };
                    for (int i = 0; i < 3; i++)
                    {
                        var b = new MicButton();
                        b.Location = new Point(-4000, 20);
                        b.Show();
                        b.SetMode(modes[i]);
                        Pump(150);
                        using (var one = new Bitmap(b.Width, b.Height))
                        {
                            b.DrawToBitmap(one, new Rectangle(0, 0, b.Width, b.Height));
                            int x = 340 - i * 165;
                            var clip = new System.Drawing.Drawing2D.GraphicsPath();
                            clip.AddEllipse(x + 30, 20, 80, 80);
                            g.SetClip(clip);
                            g.DrawImage(one, x + 30, 20, 80, 80);
                            g.ResetClip();
                            g.DrawString(labels[i], font, Brushes.Black, new RectangleF(x, 108, 140, 30), sf);
                        }
                        b.Close();
                    }
                }
                sheet.Save(Path.Combine(outDir, "mic-button.png"), ImageFormat.Png);
            }
        }
    }
}
