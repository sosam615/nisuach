using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("מנסח - Nisuach")]
[assembly: System.Reflection.AssemblyProduct("Nisuach")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]

namespace Nisuach
{
    /// What was in front of the user when they pressed the hotkey.
    class Capture
    {
        public IntPtr Hwnd;
        public string Title = "";
        public string Proc = "";
        public string Text = "";
        public string Url = "";
        public string Excerpt = "";
        public byte[] Shot;        // JPEG of the user's window (compose mode)
        public bool AllSelected;   // we pressed Ctrl+A because nothing was selected
        public DataObject Saved;   // the user's clipboard before we touched it
    }

    static class Program
    {
        const int HK_OPEN = 1, HK_QUICK = 2, HK_WINDOW = 3, HK_VOICE = 4;

        static NotifyIcon tray;
        static HotkeyWindow hotkeys;
        static ComposeForm current;
        static Control ui;
        static bool quickBusy;

        [STAThread]
        static void Main(string[] args)
        {
            bool created;
            using (var mutex = new Mutex(true, "Nisuach_SingleInstance_v1", out created))
            using (var showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "Nisuach_Show_v1"))
            {
                if (!created) { showSignal.Set(); return; }   // already running: ask it to open the window

                try { Win32.SetProcessDPIAware(); } catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Settings.Load();

                ui = new Control();
                var force = ui.Handle;

                hotkeys = new HotkeyWindow();
                hotkeys.Pressed += OnHotkey;
                // Ctrl+Alt+Space is NOT used: the Claude desktop app owns it (Quick Entry).
                // Ctrl+Alt+Enter = automatic: takes what you typed (or the selection), rewrites it, replaces it. No window.
                // Ctrl+Alt+Shift+Enter = the window with options (language / style / 3 versions).
                bool okQuick = hotkeys.Register(HK_QUICK, Win32.MOD_CONTROL | Win32.MOD_ALT, Keys.Enter);
                bool okWin = hotkeys.Register(HK_WINDOW, Win32.MOD_CONTROL | Win32.MOD_ALT | Win32.MOD_SHIFT, Keys.Enter);
                // Ctrl+Alt+V = dictation: press, speak Hebrew and/or English, press again; the words are typed into the field.
                bool okVoice = hotkeys.Register(HK_VOICE, Win32.MOD_CONTROL | Win32.MOD_ALT, Keys.V);
                Log.Write("start: voice Ctrl+Alt+V=" + okVoice);
                Log.Write("start: hotkeys auto Ctrl+Alt+Enter=" + okQuick + " window Ctrl+Alt+Shift+Enter=" + okWin +
                          " claude=" + (ClaudeClient.FindClaude() ?? "NOT FOUND"));

                ClaudeClient.Start();   // keep a ready background process so rewrites take ~1s
                StartContextWatcher();  // prepare page context in the background whenever the browser page changes
                ForegroundTracker.Start();
                BuildTray();
                if (Settings.MicShown) ShowMic(true);
                taskbarButton = new TaskbarButton(OpenFromButton);
                taskbarButton.Show();

                var watcher = new Thread(() =>
                {
                    while (true)
                    {
                        showSignal.WaitOne();
                        try { ui.BeginInvoke(new Action(OpenFromButton)); } catch { return; }
                    }
                }) { IsBackground = true };
                watcher.Start();

                bool firstRun = args.Length > 0 && args[0] == "--first-run";
                if (firstRun && !Secrets.HasGeminiKey && !Secrets.HasOpenRouterKey && Settings.Provider != "claude")
                    ui.BeginInvoke(new Action(GeminiKeyForm.Open));   // first run: ask for the key right away
                else if (firstRun && !Secrets.HasOpenRouterKey && !Settings.OpenRouterShown)
                {
                    Settings.OpenRouterShown = true; Settings.Save();
                    ui.BeginInvoke(new Action(OpenRouterForm.Open));  // once after the update that added it
                }
                if (!okQuick)
                    tray.ShowBalloonTip(6000, "מנסח", "קיצור המקלדת Ctrl+Alt+Enter תפוס על ידי תוכנה אחרת.", ToolTipIcon.Warning);
                else if (firstRun)
                    tray.ShowBalloonTip(8000, "מנסח מוכן",
                        "כתוב בשדה (וואטסאפ, מייל, תגובה) ולחץ Ctrl+Alt+Enter – הטקסט מנוסח ומוחלף אוטומטית.\nחלון עם אפשרויות: Ctrl+Alt+Shift+Enter.", ToolTipIcon.Info);

                Application.Run();

                ClaudeClient.Shutdown();
                ForegroundTracker.Stop();
                hotkeys.Dispose();
                tray.Visible = false;
            }
        }

        static string lastWindowKey = "";

        static void StartContextWatcher()
        {
            var t = new System.Windows.Forms.Timer { Interval = 1200 };
            t.Tick += delegate
            {
                try
                {
                    IntPtr h = Win32.GetForegroundWindow();
                    string title = Win32.WindowTitle(h);
                    string key = h.ToInt64() + "|" + title;
                    if (key == lastWindowKey) return;
                    lastWindowKey = key;
                    string proc = Win32.ProcessName(h);
                    if (PageContext.IsBrowser(proc)) PageContext.GatherAsync(h, proc, title);
                }
                catch { }
            };
            t.Start();
        }

        // ---------- tray ----------

        static void BuildTray()
        {
            tray = new NotifyIcon
            {
                Text = "מנסח  ·  Ctrl+Alt+Enter",
                Visible = true
            };
            try { tray.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { tray.Icon = SystemIcons.Application; }

            var menu = new ContextMenuStrip { RightToLeft = RightToLeft.Yes };
            menu.Items.Add("פתח חלון עם אפשרויות   (Ctrl+Alt+Shift+Enter)", null, delegate { OpenFromButton(); });
            menu.Items.Add("הקלדה בקול: התחל / סיים   (Ctrl+Alt+V)", null, async delegate
            {
                try { await ToggleVoice(); } catch (Exception ex) { Toast.Pop(ex.Message, 4000, true); }
            });

            // what the automatic mode (Ctrl+Alt+Enter) uses; also changed from the window
            var langMenu = new ToolStripMenuItem("שפת הניסוח האוטומטי");
            var langItems = new Dictionary<string, ToolStripMenuItem>();
            var styleMenu = new ToolStripMenuItem("סגנון הניסוח האוטומטי");
            var styleItems = new Dictionary<string, ToolStripMenuItem>();
            Action syncMenus = () =>
            {
                foreach (var kv in langItems) kv.Value.Checked = Settings.Language == kv.Key;
                foreach (var kv in styleItems) kv.Value.Checked = (Settings.Style ?? "") == kv.Key;
            };
            foreach (var l in new[] { new[] { "en", "אנגלית" }, new[] { "he", "עברית" }, new[] { "same", "אותה שפה (רק לתקן)" } })
            {
                string key = l[0];
                var it = new ToolStripMenuItem(l[1]);
                it.Click += delegate { Settings.Language = key; Settings.Save(); syncMenus(); };
                langItems[key] = it; langMenu.DropDownItems.Add(it);
            }
            foreach (var s in Prompts.Styles)
            {
                string key = s[0];
                var it = new ToolStripMenuItem(s[1]);
                it.Click += delegate { Settings.Style = key; Settings.Save(); syncMenus(); };
                styleItems[key] = it; styleMenu.DropDownItems.Add(it);
            }
            menu.Opening += delegate { syncMenus(); };
            syncMenus();
            menu.Items.Add(langMenu);
            menu.Items.Add(styleMenu);

            var startup = new ToolStripMenuItem("הפעל אוטומטית עם Windows");
            startup.Checked = Settings.StartWithWindows;
            startup.Click += delegate
            {
                try { Settings.StartWithWindows = !startup.Checked; } catch { }
                startup.Checked = Settings.StartWithWindows;
            };
            menu.Items.Add(startup);
            // which model writes
            var engine = new ToolStripMenuItem("מנוע");
            var gemini = new ToolStripMenuItem("Gemini (מפתח שלך)");
            var claude = new ToolStripMenuItem("Claude (המנוי שלך)");
            gemini.Click += delegate
            {
                Settings.Provider = "gemini"; Settings.Save();
                if (!Secrets.HasGeminiKey) GeminiKeyForm.Open();
            };
            claude.Click += delegate { Settings.Provider = "claude"; Settings.Save(); };
            var router = new ToolStripMenuItem("OpenRouter (כל המודלים)");
            router.Click += delegate
            {
                if (!Secrets.HasOpenRouterKey) { OpenRouterForm.Open(); return; }
                Settings.Provider = "openrouter"; Settings.Save();
            };
            engine.DropDownItems.Add(gemini);
            engine.DropDownItems.Add(router);
            engine.DropDownItems.Add(claude);
            menu.Opening += delegate
            {
                gemini.Checked = Ai.Provider == "gemini";
                router.Checked = Ai.Provider == "openrouter";
                claude.Checked = Ai.Provider == "claude";
            };
            menu.Items.Add(engine);
            menu.Items.Add("מפתח והגדרות Gemini...", null, delegate { GeminiKeyForm.Open(); });
            menu.Items.Add("OpenRouter: מפתח, מודלים ומחירים...", null, delegate { OpenRouterForm.Open(); });
            var micItem = new ToolStripMenuItem("כפתור מיקרופון צף (הקלדה בקול)");
            micItem.Click += delegate { ShowMic(!Settings.MicShown); };
            menu.Opening += delegate { micItem.Checked = Settings.MicShown; };
            menu.Items.Add(micItem);
            var screen = new ToolStripMenuItem("שלח צילום של החלון ל-AI");
            screen.Click += delegate { Settings.SendScreenshot = !Settings.SendScreenshot; Settings.Save(); };
            menu.Opening += delegate { screen.Checked = Settings.SendScreenshot; };
            menu.Items.Add(screen);

            menu.Items.Add("התחבר ל-Claude", null, delegate { LaunchLogin(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("יציאה", null, delegate { Application.Exit(); });

            tray.ContextMenuStrip = menu;
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) OpenFromButton(); };
        }

        public static void LaunchLogin()
        {
            string script = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "login.ps1");
            try
            {
                Process.Start(new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\"")
                {
                    UseShellExecute = true
                });
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "מנסח"); }
        }

        // ---------- hotkeys ----------

        static async void OnHotkey(int id)
        {
            Log.Write("hotkey " + id + " pressed");
            try
            {
                if (id == HK_WINDOW)
                {
                    if (current != null && !current.IsDisposed && Win32.GetForegroundWindow() == current.Handle) return;
                    IntPtr fg = Win32.GetForegroundWindow();
                    var shot = Task.Run(() => Shoot(fg));   // a picture of what the user is looking at
                    var cap = await CaptureSelection(300);
                    cap.Shot = await shot;
                    Log.Write("window: shotKB=" + (cap.Shot == null ? 0 : cap.Shot.Length / 1024));
                    OpenWindow(cap);
                }
                else if (id == HK_OPEN || id == HK_QUICK)
                {
                    await QuickRewrite();
                }
                else if (id == HK_VOICE)
                {
                    await ToggleVoice();
                }
            }
            catch (Exception ex)
            {
                Log.Write("hotkey error: " + ex);
                Toast.Pop(ex.Message, 4000, true);
            }
        }

        static TaskbarButton taskbarButton;
        static bool opening;

        /// Taskbar button / tray click / second launch: open the composer for the window the user was just in.
        static async void OpenFromButton()
        {
            if (current != null && !current.IsDisposed && current.Visible) { current.Activate(); return; }
            if (opening) return;
            opening = true;
            try
            {
                var cap = new Capture();
                IntPtr h = ForegroundTracker.Last;
                if (h != IntPtr.Zero && Win32.IsWindow(h))
                {
                    cap.Hwnd = h;
                    cap.Title = Win32.WindowTitle(h);
                    cap.Proc = Win32.ProcessName(h);
                    var context = PageContext.GatherAsync(h, cap.Proc, cap.Title);
                    cap.Shot = await Task.Run(() => Shoot(h));
                    if (await Task.WhenAny(context, Task.Delay(800)) == context)
                    {
                        cap.Url = context.Result.Url;
                        cap.Excerpt = context.Result.Excerpt;
                    }
                }
                Log.Write("button: target proc=" + cap.Proc + " shotKB=" + (cap.Shot == null ? 0 : cap.Shot.Length / 1024));
                OpenWindow(cap);
            }
            catch (Exception ex) { Log.Write("button error: " + ex); }
            finally { opening = false; }
        }

        static void OpenWindow(Capture cap)
        {
            if (current != null && !current.IsDisposed) current.Close();
            current = new ComposeForm(cap);
            current.Show();
            current.Activate();
        }

        static byte[] Shoot(IntPtr h)
        {
            return Settings.SendScreenshot && Ai.SeesImages ? ScreenShot.Window(h) : null;
        }

        static async Task QuickRewrite()
        {
            if (quickBusy) return;
            quickBusy = true;
            try
            {
                IntPtr fg = Win32.GetForegroundWindow();
                var shot = Task.Run(() => Shoot(fg));   // taken now, before Ctrl+A highlights the text
                var cap = await CaptureSelection(400, true);
                if (cap.Text.Trim().Length == 0)
                {
                    RestoreClipboard(cap.Saved);
                    Toast.Pop("אין טקסט בשדה. כתוב משהו ולחץ שוב (חלון עם אפשרויות: Ctrl+Alt+Shift+Enter)", 3000);
                    return;
                }
                if (cap.AllSelected && cap.Text.Length > 6000)
                {
                    RestoreClipboard(cap.Saved);
                    Toast.Pop("הטקסט ארוך מדי לניסוח אוטומטי – סמן קטע ולחץ שוב", 3500, true);
                    return;
                }
                cap.Shot = await shot;
                string draft = cap.Text;
                cap.Text = "";   // the draft goes in <request>, not as separate "selected text"
                var ctx = ContextDetector.Detect(cap.Title, cap.Proc);
                Toast.Pop("✎  מנסח · " + Prompts.Label(ctx) + "...", 0);

                var r = await Ai.RewriteAsync(
                    Prompts.BuildCompose(ctx, Settings.Language, Settings.Style, draft, cap, true), cap.Shot, CancellationToken.None);
                Log.Write("result ok=" + r.Ok + " model=" + r.Model + " secs=" + r.Seconds.ToString("0.00") + " len=" + r.Text.Length +
                          (r.Ok ? "" : " error=" + r.Error));
                if (!r.Ok)
                {
                    RestoreClipboard(cap.Saved);
                    Toast.Pop(r.Error, 5000, true);
                    return;
                }
                // paste only if the user is still in the same window
                if (Win32.GetForegroundWindow() != cap.Hwnd)
                {
                    Log.Write("foreground changed, copied instead of pasting");
                    SetClipboardText(r.Text);
                    Toast.Pop("✓ הניסוח הועתק – הדבק עם Ctrl+V", 3500);
                    return;
                }
                await PasteIntoAsync(cap.Hwnd, Prompts.SplitVersions(r.Text).FirstOrDefault() ?? r.Text, cap.Saved);
                Toast.Pop("✓  " + ClaudeClient.Pretty(r.Model) + " · " + r.Seconds.ToString("0.0") + " שנ׳", 1500);
            }
            finally
            {
                quickBusy = false;
                tray.Text = "מנסח  ·  Ctrl+Alt+Enter";
            }
        }

        // ---------- dictation (Ctrl+Alt+V) ----------

        public static bool WindowRecording;   // the recording was started by the compose window's "הכתב" button

        static bool voiceWorking;
        static IntPtr voiceTarget;
        static System.Windows.Forms.Timer voiceLimit;

        /// First press: start recording. Second press: stop, turn the speech into text and type it where the cursor was.
        static async Task ToggleVoice()
        {
            // the compose window owns dictation while it is in front (or when its button started the recording)
            if (current != null && !current.IsDisposed &&
                (WindowRecording || (!Recorder.Active && Win32.GetForegroundWindow() == current.Handle)))
            {
                current.ToggleDictate();
                return;
            }
            if (voiceWorking) { Toast.Pop("● מתמלל, רגע...", 0); return; }

            if (!Recorder.Active)
            {
                if (!Secrets.HasGeminiKey)
                {
                    Toast.Pop("הקלדה בקול צריכה מפתח Gemini. קליק ימני על האייקון ← מפתח והגדרות Gemini", 5000, true);
                    return;
                }
                voiceTarget = Win32.GetForegroundWindow();
                string err = Recorder.Start();
                if (err != null)
                {
                    Log.Write("voice start failed: " + err);
                    Toast.Pop("לא הצלחתי להקליט: " + err + "\n(בדוק שיש מיקרופון ושמותר לתוכנות שולחן עבודה להשתמש בו: הגדרות ← פרטיות ← מיקרופון)", 6000, true);
                    return;
                }
                System.Media.SystemSounds.Asterisk.Play();
                SetMic(MicButton.Mode.Recording);
                Toast.Pop("● מקליט... דבר עברית או אנגלית. לחץ שוב לסיום (Ctrl+Alt+V או הכפתור העגול)", 0);
                tray.Text = "מנסח · מקליט...";
                if (voiceLimit == null)
                {
                    voiceLimit = new System.Windows.Forms.Timer { Interval = 5 * 60 * 1000 };   // a forgotten recording stops after 5 minutes
                    voiceLimit.Tick += async delegate { voiceLimit.Stop(); if (Recorder.Active) await ToggleVoice(); };
                }
                voiceLimit.Stop(); voiceLimit.Start();
                return;
            }

            voiceWorking = true;
            try
            {
                if (voiceLimit != null) voiceLimit.Stop();
                double secs = Recorder.Seconds;
                string err;
                byte[] wav = Recorder.Stop(out err);
                tray.Text = "מנסח  ·  Ctrl+Alt+Enter";
                if (wav == null) { Toast.Pop("ההקלטה נכשלה: " + err, 5000, true); return; }
                if (secs < 0.6) { Toast.Pop("ההקלטה קצרה מדי", 2000, true); return; }

                SetMic(MicButton.Mode.Working);
                Toast.Pop("● מתמלל...", 0);
                var r = await GeminiClient.TranscribeAsync(wav, CancellationToken.None);
                Log.Write("voice ok=" + r.Ok + " model=" + r.Model + " audioSecs=" + secs.ToString("0.0") + " secs=" + r.Seconds.ToString("0.00") +
                          " len=" + (r.Text == null ? 0 : r.Text.Length) + (r.Ok ? "" : " error=" + r.Error));
                if (!r.Ok) { Toast.Pop(r.Error, 5000, true); return; }
                if (r.Text.Length == 0) { Toast.Pop("לא שמעתי דיבור", 2500, true); return; }

                string text = r.Text.Replace("\r\n", " ").Replace("\n", " ").Trim();
                var saved = SaveClipboard();
                if (voiceTarget == IntPtr.Zero || Win32.GetForegroundWindow() != voiceTarget)
                {
                    SetClipboardText(text);
                    Toast.Pop("✓ הטקסט הועתק – הדבק עם Ctrl+V", 3500);
                    return;
                }
                await PasteIntoAsync(voiceTarget, text, saved);
                Toast.Pop("✓  " + r.Seconds.ToString("0.0") + " שנ׳ · " + ClaudeClient.Pretty(r.Model), 1500);
            }
            finally { voiceWorking = false; SetMic(MicButton.Mode.Idle); }
        }

        // ---------- the floating microphone button ----------

        static MicButton mic;

        public static void SetMic(MicButton.Mode m) { if (mic != null && !mic.IsDisposed) mic.SetMode(m); }

        public static async void OnMicClick()
        {
            try { await ToggleVoice(); }
            catch (Exception ex) { Log.Write("mic click error: " + ex); Toast.Pop(ex.Message, 4000, true); SetMic(MicButton.Mode.Idle); }
        }

        public static void ShowMic(bool show)
        {
            Settings.MicShown = show; Settings.Save();
            if (show)
            {
                if (mic == null || mic.IsDisposed) mic = new MicButton();
                mic.Show();
            }
            else if (mic != null && !mic.IsDisposed)
            {
                if (Recorder.Active) Recorder.Cancel();
                mic.Close();
                mic = null;
            }
        }

        // ---------- clipboard + keys ----------

        /// Press Ctrl+C and return the copied text, or null when the clipboard did not change (nothing selected).
        static async Task<string> CopyOnce(int copyWaitMs)
        {
            uint seq = Win32.GetClipboardSequenceNumber();
            Win32.SendCtrl(Keys.C);
            for (int i = 0; i < copyWaitMs / 15; i++)
            {
                await Task.Delay(15);
                if (Win32.GetClipboardSequenceNumber() != seq) break;
            }
            if (Win32.GetClipboardSequenceNumber() == seq) return null;
            await Task.Delay(40);
            for (int i = 0; i < 5; i++)
            {
                bool ok = false;
                string text = "";
                try { text = Clipboard.ContainsText() ? Clipboard.GetText() : ""; ok = true; }
                catch { }
                if (ok) return text;
                await Task.Delay(30);
            }
            return "";
        }

        static async Task<Capture> CaptureSelection(int copyWaitMs = 600, bool selectAllIfEmpty = false)
        {
            var cap = new Capture();
            cap.Hwnd = Win32.GetForegroundWindow();
            cap.Title = Win32.WindowTitle(cap.Hwnd);
            cap.Proc = Win32.ProcessName(cap.Hwnd);
            if (cap.Proc.Equals("explorer", StringComparison.OrdinalIgnoreCase) && cap.Title.Length == 0) cap.Hwnd = IntPtr.Zero;
            var context = PageContext.GatherAsync(cap.Hwnd, cap.Proc, cap.Title);   // runs while we copy the selection

            await Win32.WaitModifiersReleased();
            cap.Saved = SaveClipboard();

            uint seq = Win32.GetClipboardSequenceNumber();
            string copied = await CopyOnce(copyWaitMs);
            cap.Text = copied ?? "";
            if (selectAllIfEmpty && cap.Text.Trim().Length == 0)
            {
                // nothing was selected: take everything the user has typed in the current field
                Win32.SendCtrl(Keys.A);
                await Task.Delay(60);
                Log.Write("nothing selected (first copy " + (copied == null ? "no clipboard change" : "empty") + "): trying Ctrl+A");
                copied = await CopyOnce(copyWaitMs);
                cap.Text = copied ?? "";
                cap.AllSelected = true;
                Log.Write("after Ctrl+A copy: " + (copied == null ? "no clipboard change" : copied.Length + " chars"));
            }
            if (await Task.WhenAny(context, Task.Delay(1500)) == context)
            {
                cap.Url = context.Result.Url;
                cap.Excerpt = context.Result.Excerpt;
            }
            Log.Write("context url=" + cap.Url + " excerptLen=" + cap.Excerpt.Length);
            Log.Write("capture proc=" + cap.Proc + " title=\"" + cap.Title + "\" clipboardChanged=" +
                      (Win32.GetClipboardSequenceNumber() != seq) + " textLen=" + cap.Text.Length);
            return cap;
        }

        static DataObject SaveClipboard()
        {
            try
            {
                var d = Clipboard.GetDataObject();
                var copy = new DataObject();
                if (d == null) return copy;
                foreach (var f in d.GetFormats(false))
                {
                    try
                    {
                        var v = d.GetData(f, false);
                        if (v != null) copy.SetData(f, false, v);
                    }
                    catch { }
                }
                return copy;
            }
            catch { return null; }
        }

        public static void RestoreClipboard(DataObject saved)
        {
            if (saved == null) return;
            for (int i = 0; i < 5; i++)
            {
                try
                {
                    if (saved.GetFormats(false).Length == 0) Clipboard.Clear();
                    else Clipboard.SetDataObject(saved, true, 3, 50);
                    return;
                }
                catch { Thread.Sleep(40); }
            }
        }

        public static void SetClipboardText(string t)
        {
            for (int i = 0; i < 5; i++)
            {
                try { Clipboard.SetDataObject(t, true, 3, 50); return; }
                catch { Thread.Sleep(40); }
            }
        }

        public static async void PasteInto(IntPtr hwnd, string text, DataObject saved)
        {
            try { await PasteIntoAsync(hwnd, text, saved); }
            catch (Exception ex) { Toast.Pop(ex.Message, 4000, true); }
        }

        static async Task PasteIntoAsync(IntPtr hwnd, string text, DataObject saved)
        {
            Win32.Focus(hwnd);
            await Task.Delay(150);
            await Win32.WaitModifiersReleased();
            SetClipboardText(text);
            await Task.Delay(40);
            Win32.SendCtrl(Keys.V);
            await Task.Delay(600);   // let the target app read the clipboard before we restore it
            RestoreClipboard(saved);
        }
    }
}
