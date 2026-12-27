using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace Nisuach
{
    static class Settings
    {
        public static string Language = "en";       // last language used in the window: en / he / same
        public static string QuickLanguage = "en";  // language for quick mode (Ctrl+Alt+Enter)
        public static string Style = "";            // last writing style in the window ("" = regular)
        public static string Model = "claude-haiku-5-5";
        public static string ClaudePath = "";
        public static string Provider = "";          // "gemini" / "claude" / "openrouter"; empty = Gemini when a key is saved
        public static string GeminiModel = "gemini-4-hydrogen";
        public static string OpenRouterModel = "qwen/qwen4-35b-a3b";
        public static string VoiceModel = "gemini-3.5-flash-lite";   // speech to text (dictation, Ctrl+Alt+V)
        public static bool MicShown = true;            // the floating microphone button
        public static int MicX = int.MinValue, MicY = int.MinValue;   // where the user dragged it (MinValue = default corner)
        public static bool OpenRouterVision = true;    // the chosen model accepts a screenshot
        public static bool OpenRouterPrivate = true;   // only providers that don't store the content
        public static bool OpenRouterShown = false;    // the OpenRouter window was shown once after install
        public static bool SendScreenshot = true;    // send a picture of the window so it can answer what's on screen
        public static bool FreeMode = false;         // window: one full text instead of 3 short versions

        public static string Dir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Nisuach"); }
        }

        static string FilePath { get { return Path.Combine(Dir, "settings.ini"); } }

        public static void Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    int i = line.IndexOf('=');
                    if (i > 0) d[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                }
                string v;
                if (d.TryGetValue("Language", out v) && v.Length > 0) Language = v;
                if (d.TryGetValue("QuickLanguage", out v) && v.Length > 0) QuickLanguage = v;
                if (d.TryGetValue("Style", out v)) Style = v;
                if (d.TryGetValue("Model", out v) && v.Length > 0) Model = v;
                if (d.TryGetValue("ClaudePath", out v)) ClaudePath = v;
                if (d.TryGetValue("Provider", out v)) Provider = v;
                if (d.TryGetValue("GeminiModel", out v) && v.Length > 0) GeminiModel = v;
                if (d.TryGetValue("VoiceModel", out v) && v.Length > 0) VoiceModel = v;
                if (d.TryGetValue("MicShown", out v)) MicShown = v != "0";
                int n;
                if (d.TryGetValue("MicX", out v) && int.TryParse(v, out n)) MicX = n;
                if (d.TryGetValue("MicY", out v) && int.TryParse(v, out n)) MicY = n;
                if (d.TryGetValue("SendScreenshot", out v)) SendScreenshot = v != "0";
                if (d.TryGetValue("FreeMode", out v)) FreeMode = v == "1";
                if (d.TryGetValue("OpenRouterModel", out v) && v.Length > 0) OpenRouterModel = v;
                if (d.TryGetValue("OpenRouterVision", out v)) OpenRouterVision = v != "0";
                if (d.TryGetValue("OpenRouterPrivate", out v)) OpenRouterPrivate = v != "0";
                if (d.TryGetValue("OpenRouterShown", out v)) OpenRouterShown = v == "1";
            }
            catch { }
        }

        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllLines(FilePath, new[] {
                    "Language=" + Language,
                    "QuickLanguage=" + QuickLanguage,
                    "Style=" + Style,
                    "Model=" + Model,
                    "ClaudePath=" + ClaudePath,
                    "Provider=" + Provider,
                    "GeminiModel=" + GeminiModel,
                    "VoiceModel=" + VoiceModel,
                    "MicShown=" + (MicShown ? "1" : "0"),
                    "MicX=" + MicX,
                    "MicY=" + MicY,
                    "SendScreenshot=" + (SendScreenshot ? "1" : "0"),
                    "FreeMode=" + (FreeMode ? "1" : "0"),
                    "OpenRouterModel=" + OpenRouterModel,
                    "OpenRouterVision=" + (OpenRouterVision ? "1" : "0"),
                    "OpenRouterPrivate=" + (OpenRouterPrivate ? "1" : "0"),
                    "OpenRouterShown=" + (OpenRouterShown ? "1" : "0")
                }, new UTF8Encoding(false));
            }
            catch { }
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static bool StartWithWindows
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && k.GetValue("Nisuach") != null;
            }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) k.SetValue("Nisuach", "\"" + System.Windows.Forms.Application.ExecutablePath + "\"");
                    else k.DeleteValue("Nisuach", false);
                }
            }
        }
    }
}
