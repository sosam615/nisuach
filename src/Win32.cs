using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Nisuach
{
    static class Win32
    {
        public const int WM_HOTKEY = 0x0312;
        public const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_NOREPEAT = 0x4000;
        const uint KEYEVENTF_KEYUP = 0x2;
        const byte VK_CONTROL = 0x11, VK_MENU = 0x12, VK_SHIFT = 0x10, VK_LWIN = 0x5B, VK_RWIN = 0x5C;

        [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int cmd);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int max);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();

        public static string WindowTitle(IntPtr h)
        {
            var sb = new StringBuilder(512);
            GetWindowText(h, sb, sb.Capacity);
            return sb.ToString();
        }

        public static string ProcessName(IntPtr h)
        {
            try
            {
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                return Process.GetProcessById((int)pid).ProcessName;
            }
            catch { return ""; }
        }

        static bool Down(byte vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }

        static bool AnyModifierDown()
        {
            return Down(VK_CONTROL) || Down(VK_MENU) || Down(VK_SHIFT) || Down(VK_LWIN) || Down(VK_RWIN);
        }

        /// Wait until the user lets go of Ctrl/Alt/Shift (from the hotkey) so our Ctrl+C is clean.
        public static async Task WaitModifiersReleased()
        {
            for (int i = 0; i < 100 && AnyModifierDown(); i++) await Task.Delay(15);
            if (AnyModifierDown())
            {
                foreach (byte vk in new byte[] { VK_MENU, VK_SHIFT, VK_LWIN, VK_RWIN, VK_CONTROL })
                    if (Down(vk)) keybd_event(vk, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            }
        }

        public static void SendCtrl(Keys key)
        {
            byte k = (byte)key;
            keybd_event(VK_CONTROL, 0, 0, UIntPtr.Zero);
            keybd_event(k, 0, 0, UIntPtr.Zero);
            keybd_event(k, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            keybd_event(VK_CONTROL, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        }

        public static void Focus(IntPtr h)
        {
            if (h == IntPtr.Zero || !IsWindow(h)) return;
            if (IsIconic(h)) ShowWindow(h, 9); // SW_RESTORE
            SetForegroundWindow(h);
        }
    }

    /// Hidden window that receives WM_HOTKEY.
    class HotkeyWindow : NativeWindow, IDisposable
    {
        public event Action<int> Pressed;

        public HotkeyWindow() { CreateHandle(new CreateParams()); }

        public bool Register(int id, uint mods, Keys key)
        {
            return Win32.RegisterHotKey(Handle, id, mods | Win32.MOD_NOREPEAT, (uint)key);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Win32.WM_HOTKEY && Pressed != null) Pressed(m.WParam.ToInt32());
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            Win32.UnregisterHotKey(Handle, 1);
            Win32.UnregisterHotKey(Handle, 2);
            Win32.UnregisterHotKey(Handle, 3);
            DestroyHandle();
        }
    }
}
