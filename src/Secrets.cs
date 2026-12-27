using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Nisuach
{
    /// Secrets are stored encrypted for this Windows user only (DPAPI):
    /// the long-lived Claude subscription token (from `claude setup-token`), the Gemini and the OpenRouter API keys.
    static class Secrets
    {
        static string TokenFile { get { return Path.Combine(Settings.Dir, "token.dat"); } }
        static string GeminiFile { get { return Path.Combine(Settings.Dir, "gemini.dat"); } }

        public static string LoadToken() { return Load(TokenFile); }
        public static string LoadGeminiKey() { return Load(GeminiFile); }
        public static bool HasGeminiKey { get { return File.Exists(GeminiFile); } }

        public static void SaveGeminiKey(string key) { Save(GeminiFile, key); }
        public static void DeleteGeminiKey() { Delete(GeminiFile); }

        static string OpenRouterFile { get { return Path.Combine(Settings.Dir, "openrouter.dat"); } }
        public static string LoadOpenRouterKey() { return Load(OpenRouterFile); }
        public static bool HasOpenRouterKey { get { return File.Exists(OpenRouterFile); } }
        public static void SaveOpenRouterKey(string key) { Save(OpenRouterFile, key); }
        public static void DeleteOpenRouterKey() { Delete(OpenRouterFile); }

        static void Save(string file, string secret)
        {
            Directory.CreateDirectory(Settings.Dir);
            File.WriteAllBytes(file, ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), null, DataProtectionScope.CurrentUser));
        }

        static void Delete(string file)
        {
            try { File.Delete(file); } catch { }
        }

        static string Load(string file)
        {
            try
            {
                if (!File.Exists(file)) return null;
                byte[] raw = ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser);
                string t = Encoding.UTF8.GetString(raw).Trim();
                return t.Length > 20 ? t : null;
            }
            catch (Exception ex) { Log.Write("secret load failed: " + ex.GetType().Name); return null; }
        }
    }
}
