using System;
using System.IO;
using System.Text;

namespace Nisuach
{
    /// Tiny diagnostic log: %LOCALAPPDATA%\Nisuach\log.txt (kept under ~200 KB). Never logs the text itself.
    static class Log
    {
        static readonly object gate = new object();

        static string FilePath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Nisuach", "log.txt"); }
        }

        public static void Write(string msg)
        {
            try
            {
                lock (gate)
                {
                    var fi = new FileInfo(FilePath);
                    if (fi.Exists && fi.Length > 200 * 1024) fi.Delete();
                    File.AppendAllText(FilePath, DateTime.Now.ToString("HH:mm:ss.fff") + "  " + msg + Environment.NewLine, new UTF8Encoding(false));
                }
            }
            catch { }
        }
    }
}
