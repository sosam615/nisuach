using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Nisuach
{
    /// Takes a picture of the window the user is in, so the model can see the chat / email / post being answered.
    static class ScreenShot
    {
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);

        const int MaxWidth = 1400;

        /// JPEG bytes of the window, or null. Never throws.
        public static byte[] Window(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return null;
            try
            {
                RECT r;
                if (DwmGetWindowAttribute(hwnd, 9 /*DWMWA_EXTENDED_FRAME_BOUNDS*/, out r, Marshal.SizeOf(typeof(RECT))) != 0)
                    GetWindowRect(hwnd, out r);
                var rect = Rectangle.FromLTRB(r.L, r.T, r.R, r.B);
                // keep only the part that is actually on a screen
                var screens = System.Windows.Forms.Screen.AllScreens.Select(s => s.Bounds).ToArray();
                Rectangle vis = Rectangle.Empty;
                foreach (var s in screens) { var i = Rectangle.Intersect(rect, s); if (i.Width * i.Height > vis.Width * vis.Height) vis = i; }
                if (vis.Width < 200 || vis.Height < 150) return null;

                using (var full = new Bitmap(vis.Width, vis.Height, PixelFormat.Format24bppRgb))
                {
                    using (var g = Graphics.FromImage(full)) g.CopyFromScreen(vis.Location, Point.Empty, vis.Size);
                    Bitmap img = full;
                    if (vis.Width > MaxWidth)
                    {
                        int h = (int)Math.Round(vis.Height * (double)MaxWidth / vis.Width);
                        img = new Bitmap(MaxWidth, h, PixelFormat.Format24bppRgb);
                        using (var g = Graphics.FromImage(img))
                        {
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.DrawImage(full, 0, 0, MaxWidth, h);
                        }
                    }
                    try
                    {
                        var codec = ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg");
                        var p = new EncoderParameters(1);
                        p.Param[0] = new EncoderParameter(Encoder.Quality, 78L);
                        using (var ms = new MemoryStream()) { img.Save(ms, codec, p); return ms.ToArray(); }
                    }
                    finally { if (img != full) img.Dispose(); }
                }
            }
            catch (Exception ex) { Log.Write("screenshot error: " + ex.Message); return null; }
        }
    }
}
