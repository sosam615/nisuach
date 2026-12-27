using System;
using System.Drawing;
using System.Windows.Forms;

namespace Nisuach
{
    /// Small pill near the mouse that never takes focus: "מנסח..." → "✓ Haiku 5.5 · 1.0s".
    class Toast : Form
    {
        static Toast instance;
        readonly Label label;
        readonly Timer hide;

        Toast()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(31, 95, 108);
            Padding = new Padding(12, 6, 12, 6);
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            RightToLeft = RightToLeft.Yes;
            label = new Label
            {
                AutoSize = true,
                ForeColor = Color.White,
                Font = new Font("Segoe UI Semibold", 10f),
                MaximumSize = new Size(420, 0),
                Margin = Padding.Empty
            };
            Controls.Add(label);
            hide = new Timer();
            hide.Tick += delegate { hide.Stop(); Hide(); };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x08000000 /*WS_EX_NOACTIVATE*/ | 0x00000080 /*WS_EX_TOOLWINDOW*/ | 0x00000008 /*WS_EX_TOPMOST*/;
                return cp;
            }
        }

        public static void Pop(string text, int ms, bool error = false)
        {
            if (instance == null || instance.IsDisposed) instance = new Toast();
            var t = instance;
            t.BackColor = error ? Color.FromArgb(150, 52, 44) : Color.FromArgb(31, 95, 108);
            t.label.Text = text;
            t.PerformLayout();
            var pt = Cursor.Position;
            var wa = Screen.FromPoint(pt).WorkingArea;
            var size = t.PreferredSize;
            int x = Math.Max(wa.Left, Math.Min(pt.X + 14, wa.Right - size.Width));
            int y = Math.Max(wa.Top, Math.Min(pt.Y + 22, wa.Bottom - size.Height));
            t.Location = new Point(x, y);
            if (!t.Visible) t.Show();
            t.hide.Stop();
            if (ms > 0) { t.hide.Interval = ms; t.hide.Start(); }
        }

        public static void HideNow()
        {
            if (instance != null && !instance.IsDisposed) instance.Hide();
        }
    }
}
