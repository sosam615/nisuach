using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace Nisuach
{
    /// Remembers the last real window the user worked in (WhatsApp, Chrome, Word...), so that clicking our
    /// taskbar button - which takes the focus away - still knows where to look and where to paste.
    static class ForegroundTracker
    {
        delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);

        const uint EVENT_SYSTEM_FOREGROUND = 3;
        static WinEventProc proc;   // keep alive
        static IntPtr hook;
        static readonly uint myPid = (uint)Process.GetCurrentProcess().Id;

        public static IntPtr Last { get; private set; }

        static readonly string[] shellClasses = {
            "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow", "TaskListThumbnailWnd", "TaskSwitcherWnd",
            "MultitaskingViewFrame", "XamlExplorerHostIslandWindow", "ForegroundStaging", "Windows.UI.Core.CoreWindow",
            "Progman", "WorkerW", "#32768", "tooltips_class32"
        };

        public static void Start()
        {
            proc = OnEvent;
            hook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, proc, 0, 0, 0 /*OUTOFCONTEXT*/);
            Consider(Win32.GetForegroundWindow());
        }

        public static void Stop() { if (hook != IntPtr.Zero) UnhookWinEvent(hook); }

        static void OnEvent(IntPtr h, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time) { Consider(hwnd); }

        static void Consider(IntPtr hwnd)
        {
            try
            {
                if (hwnd == IntPtr.Zero) return;
                IntPtr top = GetAncestor(hwnd, 2 /*GA_ROOT*/);
                if (top != IntPtr.Zero) hwnd = top;
                uint pid; GetWindowThreadProcessId(hwnd, out pid);
                if (pid == myPid) return;
                var cls = new StringBuilder(128); GetClassName(hwnd, cls, 128);
                string c = cls.ToString();
                foreach (var s in shellClasses) if (c == s) return;
                if (Win32.WindowTitle(hwnd).Length == 0) return;
                Last = hwnd;
            }
            catch { }
        }
    }

    /// A permanent button on the Windows taskbar: click it to open the "what to write?" window.
    /// It is a minimized, invisible window; clicking it (restore) opens the composer instead of restoring.
    class TaskbarButton : Form
    {
        const int WM_SYSCOMMAND = 0x0112, SC_RESTORE = 0xF120, SC_MAXIMIZE = 0xF030;
        readonly Action clicked;

        public TaskbarButton(Action onClick)
        {
            clicked = onClick;
            Text = "מנסח";
            ShowInTaskbar = true;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MinimizeBox = true;
            MaximizeBox = false;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(-32000, -32000);
            Size = new Size(10, 10);
            Opacity = 0;
            WindowState = FormWindowState.Minimized;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_SYSCOMMAND)
            {
                int cmd = m.WParam.ToInt32() & 0xFFF0;
                if (cmd == SC_RESTORE || cmd == SC_MAXIMIZE)
                {
                    BeginInvoke(clicked);
                    return;   // stay minimized
                }
            }
            base.WndProc(ref m);
        }

        // fallback: if Windows restored us without WM_SYSCOMMAND, go back to the taskbar and open the composer
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (IsHandleCreated && WindowState != FormWindowState.Minimized)
            {
                WindowState = FormWindowState.Minimized;
                BeginInvoke(clicked);
            }
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            if (WindowState != FormWindowState.Minimized) WindowState = FormWindowState.Minimized;
        }
    }
}
