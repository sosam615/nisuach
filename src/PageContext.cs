using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Automation;

namespace Nisuach
{
    /// Where the user is and what the page is about: browser URL (via UI Automation) and, for public pages,
    /// a short excerpt of the article / post (fetched directly from the site, cached per URL).
    class PageInfo
    {
        public string Url = "";
        public string Excerpt = "";
    }

    static class PageContext
    {
        static readonly Dictionary<string, string> cache = new Dictionary<string, string>();
        static readonly Dictionary<string, PageInfo> byWindow = new Dictionary<string, PageInfo>();   // hwnd|title -> info
        static readonly HttpClient http;
        static readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        // Pages behind a login (or the user's own private content): use only the window title.
        static readonly string[] privateHosts = {
            "mail.google.", "outlook.", "facebook.com", "messenger.com", "whatsapp.com", "linkedin.com",
            "docs.google.", "drive.google.", "instagram.com", "x.com", "twitter.com", "web.telegram.", "localhost", "127.0.0.1"
        };

        static PageContext()
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
            http = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate });
            http.Timeout = TimeSpan.FromSeconds(4);
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36");
            http.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "he-IL,he;q=0.9,en;q=0.8");
        }

        public static bool IsBrowser(string proc)
        {
            string p = (proc ?? "").ToLowerInvariant();
            return p == "chrome" || p == "msedge" || p == "brave" || p == "opera" || p == "vivaldi";
        }

        /// Starts gathering context for the window the user is in. Never throws.
        public static Task<PageInfo> GatherAsync(IntPtr hwnd, string proc, string title)
        {
            string key = hwnd.ToInt64() + "|" + title;
            lock (byWindow)
            {
                PageInfo hit;
                if (byWindow.TryGetValue(key, out hit)) return Task.FromResult(hit);
            }
            return Task.Run(async () =>
            {
                var info = new PageInfo();
                try
                {
                    if (!IsBrowser(proc)) return info;
                    info.Url = BrowserUrl(hwnd);
                    if (info.Url.Length == 0) return info;
                    string cached;
                    lock (cache) if (cache.TryGetValue(info.Url, out cached)) { info.Excerpt = cached; return info; }
                    if (IsPrivate(info.Url)) return info;
                    info.Excerpt = await Fetch(info.Url);
                    lock (cache) { if (cache.Count > 200) cache.Clear(); cache[info.Url] = info.Excerpt; }
                }
                catch (Exception ex) { Log.Write("context error: " + ex.GetType().Name + " " + ex.Message); }
                lock (byWindow) { if (byWindow.Count > 300) byWindow.Clear(); byWindow[key] = info; }
                return info;
            });
        }

        static bool IsPrivate(string url)
        {
            string u = url.ToLowerInvariant();
            if (!u.StartsWith("http")) return true;
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return true;
            string host = uri.Host.ToLowerInvariant();
            return privateHosts.Any(h => host.Contains(h));
        }

        /// Reads the address bar of a Chromium browser window (the first edit box in its tree is the omnibox).
        static string BrowserUrl(IntPtr hwnd)
        {
            try
            {
                var root = AutomationElement.FromHandle(hwnd);
                var edit = root.FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
                if (edit == null) return "";
                object vp;
                if (!edit.TryGetCurrentPattern(ValuePattern.Pattern, out vp)) return "";
                string v = ((ValuePattern)vp).Current.Value.Trim();
                if (v.Length == 0 || v.Contains(" ")) return "";
                if (!v.Contains("://")) v = "https://" + v;
                return v;
            }
            catch { return ""; }
        }

        static async Task<string> Fetch(string url)
        {
            Uri uri = new Uri(url);
            if (uri.Host.Contains("reddit.com") && uri.AbsolutePath.Contains("/comments/"))
                return await FetchReddit(uri);

            var resp = await http.GetAsync(uri);
            if (!resp.IsSuccessStatusCode) return "";
            string type = resp.Content.Headers.ContentType != null ? resp.Content.Headers.ContentType.MediaType ?? "" : "";
            if (type.Length > 0 && !type.Contains("html")) return "";
            byte[] bytes = await resp.Content.ReadAsByteArrayAsync();
            string html = Decode(bytes, resp.Content.Headers.ContentType != null ? resp.Content.Headers.ContentType.CharSet : null);
            return ExtractText(html);
        }

        static string Decode(byte[] bytes, string charset)
        {
            Encoding enc = null;
            try { if (!string.IsNullOrEmpty(charset)) enc = Encoding.GetEncoding(charset.Trim('"')); } catch { }
            if (enc == null)
            {
                string head = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 3000));
                var m = Regex.Match(head, "charset=[\"']?([A-Za-z0-9_\\-]+)", RegexOptions.IgnoreCase);
                try { if (m.Success) enc = Encoding.GetEncoding(m.Groups[1].Value); } catch { }
            }
            return (enc ?? Encoding.UTF8).GetString(bytes);
        }

        static string Meta(string html, string name)
        {
            var m = Regex.Match(html, "<meta[^>]+(?:property|name)=[\"']" + Regex.Escape(name) + "[\"'][^>]*content=[\"']([^\"']*)", RegexOptions.IgnoreCase);
            if (!m.Success)
                m = Regex.Match(html, "<meta[^>]+content=[\"']([^\"']*)[\"'][^>]*(?:property|name)=[\"']" + Regex.Escape(name) + "[\"']", RegexOptions.IgnoreCase);
            return m.Success ? WebUtility.HtmlDecode(m.Groups[1].Value).Trim() : "";
        }

        static string Clean(string s)
        {
            s = Regex.Replace(s, "<[^>]+>", " ");
            s = WebUtility.HtmlDecode(s);
            return Regex.Replace(s, "\\s+", " ").Trim();
        }

        static string ExtractText(string html)
        {
            var sb = new StringBuilder();
            string title = Meta(html, "og:title");
            string desc = Meta(html, "og:description");
            if (desc.Length == 0) desc = Meta(html, "description");
            if (title.Length > 0) sb.AppendLine("Title: " + title);
            if (desc.Length > 0) sb.AppendLine("Summary: " + desc);

            string body = Regex.Replace(html, "<(script|style|noscript|svg|nav|footer|header|form|aside)[\\s\\S]*?</\\1>", " ", RegexOptions.IgnoreCase);
            var art = Regex.Match(body, "<article[\\s\\S]*?</article>", RegexOptions.IgnoreCase);
            if (art.Success && art.Length > 500) body = art.Value;

            var parts = new List<string>();
            foreach (Match m in Regex.Matches(body, "<(h1|h2|p|li)[^>]*>([\\s\\S]*?)</\\1>", RegexOptions.IgnoreCase))
            {
                string t = Clean(m.Groups[2].Value);
                if (t.Length >= 25) parts.Add(t);
            }
            string text = string.Join("\n", parts.Distinct());
            if (text.Length > 3500) text = text.Substring(0, 3500) + "...";
            if (text.Length > 0) sb.AppendLine(text);
            return sb.ToString().Trim();
        }

        static async Task<string> FetchReddit(Uri uri)
        {
            string url = uri.GetLeftPart(UriPartial.Path).TrimEnd('/') + ".json?limit=6&depth=1&raw_json=1";
            string body = await http.GetStringAsync(url);
            var arr = json.DeserializeObject(body) as object[];
            if (arr == null || arr.Length == 0) return "";
            var sb = new StringBuilder();
            var post = Child(arr[0], 0);
            if (post != null)
            {
                sb.AppendLine("Subreddit: r/" + Get(post, "subreddit"));
                sb.AppendLine("Post title: " + Get(post, "title"));
                string self = Get(post, "selftext");
                if (self.Length > 2000) self = self.Substring(0, 2000) + "...";
                if (self.Length > 0) sb.AppendLine("Post: " + self);
            }
            if (arr.Length > 1)
            {
                for (int i = 0; i < 5; i++)
                {
                    var c = Child(arr[1], i);
                    if (c == null) break;
                    string b = Get(c, "body");
                    if (b.Length > 400) b = b.Substring(0, 400) + "...";
                    if (b.Length > 0) sb.AppendLine("Comment: " + b);
                }
            }
            return sb.ToString().Trim();
        }

        static Dictionary<string, object> Child(object listing, int i)
        {
            var l = listing as Dictionary<string, object>;
            if (l == null || !l.ContainsKey("data")) return null;
            var data = l["data"] as Dictionary<string, object>;
            if (data == null || !data.ContainsKey("children")) return null;
            var children = data["children"] as object[];
            if (children == null || i >= children.Length) return null;
            var ch = children[i] as Dictionary<string, object>;
            return ch != null && ch.ContainsKey("data") ? ch["data"] as Dictionary<string, object> : null;
        }

        static string Get(Dictionary<string, object> d, string k)
        {
            object v;
            return d != null && d.TryGetValue(k, out v) && v != null ? v.ToString() : "";
        }
    }
}
