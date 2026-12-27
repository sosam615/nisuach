using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Nisuach
{
    /// A small round microphone button that floats on top of every window and never takes focus,
    /// so the text box the user is in keeps the cursor. Click = start dictating, click again = type the text there.
    /// Drag to move it; right-click to hide it.
    class MicButton : Form
    {
        public enum Mode { Idle, Recording, Working }

        const int S = 48;
        Mode mode = Mode.Idle;
        bool pulse;
        Point downCursor, downLocation;
        bool dragging, down, hover;
        readonly System.Windows.Forms.Timer timer;
        readonly ToolTip tip = new ToolTip();

        public MicButton()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(S, S);
            DoubleBuffered = true;
            BackColor = Color.FromArgb(31, 95, 108);
            var path = new GraphicsPath();
            path.AddEllipse(0, 0, S, S);
            Region = new Region(path);
            Cursor = Cursors.Hand;
            tip.SetToolTip(this, "הקלדה בקול: לחץ, דבר, ולחץ שוב  (Ctrl+Alt+V)\nגרור כדי להזיז · קליק ימני להסתיר");

            var wa = Screen.PrimaryScreen.WorkingArea;
            Point p = Settings.MicX == int.MinValue || Settings.MicY == int.MinValue
                ? new Point(wa.Right - S - 24, wa.Bottom - S - 90)
                : new Point(Settings.MicX, Settings.MicY);
            Location = Clamp(p);

            timer = new System.Windows.Forms.Timer { Interval = 450 };
            timer.Tick += delegate { pulse = !pulse; Invalidate(); };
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

        public void SetMode(Mode m)
        {
            if (mode == m) return;
            mode = m;
            if (m == Mode.Recording) { pulse = true; timer.Start(); }
            else timer.Stop();
            Invalidate();
        }

        static Point Clamp(Point p)
        {
            var wa = Screen.FromPoint(p).WorkingArea;
            return new Point(Math.Max(wa.Left, Math.Min(p.X, wa.Right - S)), Math.Max(wa.Top, Math.Min(p.Y, wa.Bottom - S)));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                down = true; dragging = false;
                downCursor = Cursor.Position; downLocation = Location;
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (down)
            {
                var c = Cursor.Position;
                int dx = c.X - downCursor.X, dy = c.Y - downCursor.Y;
                if (!dragging && Math.Abs(dx) + Math.Abs(dy) > 6) dragging = true;
                if (dragging) Location = Clamp(new Point(downLocation.X + dx, downLocation.Y + dy));
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && down)
            {
                down = false;
                if (dragging) { Settings.MicX = Location.X; Settings.MicY = Location.Y; Settings.Save(); }
                else Program.OnMicClick();
            }
            else if (e.Button == MouseButtons.Right)
            {
                var m = new ContextMenuStrip { RightToLeft = RightToLeft.Yes };
                m.Items.Add("הסתר את כפתור המיקרופון (אפשר להחזיר מהאייקון ליד השעון)", null, delegate { Program.ShowMic(false); });
                m.Show(Cursor.Position);
            }
            base.OnMouseUp(e);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color bg = mode == Mode.Recording ? (pulse ? Color.FromArgb(196, 55, 46) : Color.FromArgb(150, 52, 44))
                     : mode == Mode.Working ? Color.FromArgb(176, 122, 30)
                     : hover ? Color.FromArgb(38, 116, 132) : Color.FromArgb(31, 95, 108);
            using (var b = new SolidBrush(bg)) g.FillEllipse(b, 0, 0, S - 1, S - 1);
            float cx = S / 2f;
            using (var white = new SolidBrush(Color.White))
            using (var pen = new Pen(Color.White, 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                if (mode == Mode.Recording)
                {
                    g.FillRectangle(white, cx - 7, cx - 7, 14, 14);   // stop
                }
                else if (mode == Mode.Working)
                {
                    for (int i = -1; i <= 1; i++) g.FillEllipse(white, cx + i * 9 - 2.5f, cx - 2.5f, 5, 5);
                }
                else
                {
                    g.FillEllipse(white, cx - 5, 9, 10, 10);              // microphone capsule
                    g.FillRectangle(white, cx - 5, 14, 10, 8);
                    g.FillEllipse(white, cx - 5, 17, 10, 10);
                    g.DrawArc(pen, cx - 9, 12, 18, 18, 0, 180);           // cradle
                    g.DrawLine(pen, cx, 30, cx, 36);
                    g.DrawLine(pen, cx - 5, 36, cx + 5, 36);
                }
            }
            base.OnPaint(e);
        }
    }
}
