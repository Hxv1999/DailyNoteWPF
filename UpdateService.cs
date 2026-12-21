// 检查更新与下载：GitHub Releases API（仿 OTP Lite）
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;

namespace DailyNote
{
    public class ReleaseItem
    {
        public string Tag { get; set; } = "";
        public string Name { get; set; } = "";
        public string Body { get; set; } = "";
        public string PageUrl { get; set; } = "";
        public string SetupUrl { get; set; } = "";
        public DateTime Published { get; set; }
        public Version Ver { get; set; }
        public string Badge { get; set; } = "";
    }

    public static class UpdateService
    {
        public const string DefaultApi = "https://api.github.com/repos/Hxv1999/DailyNoteWPF/releases";
        public const string DefaultPage = "https://github.com/Hxv1999/DailyNoteWPF/releases";
        // 界面展示用版本号（可带后缀，如 1.0.3-02）；比较版本仍用 AssemblyVersion。
        public const string DisplayVersion = "1.0.3-03";

        private static bool checking;
        private static readonly object Gate = new object();

        public static List<ReleaseItem> Items { get; private set; } = new List<ReleaseItem>();
        public static string Error { get; private set; }
        public static bool HasNew { get; private set; }
        public static bool Checked { get; private set; }

        public static string UiPath { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui.json"); } }

        public static string ApiUrl()
        {
            try
            {
                if (File.Exists(UiPath))
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(UiPath));
                    if (doc.RootElement.TryGetProperty("updateUrl", out var u) &&
                        u.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(u.GetString()))
                        return u.GetString();
                }
            }
            catch { }
            return DefaultApi;
        }

        public static void SaveApiUrl(string url)
        {
            try
            {
                File.WriteAllText(UiPath,
                    "{\"updateUrl\":" + JsonSerializer.Serialize(url ?? "") + "}",
                    new System.Text.UTF8Encoding(false));
            }
            catch { }
        }

        public static Version CurrentVersion()
        {
            return Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0, 0);
        }

        public static string ShortVersion(Version v = null)
        {
            v = v ?? CurrentVersion();
            return v.Major + "." + v.Minor + "." + v.Build;
        }

        private static Version Normalize(Version v)
        {
            return new Version(Math.Max(0, v.Major), Math.Max(0, v.Minor),
                Math.Max(0, v.Build), Math.Max(0, v.Revision));
        }

        private static Version ParseVersion(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag)) return null;
            string s = tag.Trim().TrimStart('v', 'V');
            int dash = s.IndexOf('-');
            if (dash >= 0) s = s.Substring(0, dash);
            Version v;
            return Version.TryParse(s, out v) ? Normalize(v) : null;
        }

        private static string BuildSetupUrl(string tag)
        {
            return DefaultPage + "/download/" + tag + "/DailyNoteWPF-" + tag + "-setup.exe";
        }

        /// <summary>清洗 GitHub Release 正文用于界面显示：去掉 Markdown 粗体星号，
        /// 并移除「下载下方…安装即可」这类在界面上无对应入口的提示（下载已改为每条日志的独立链接）。</summary>
        private static string CleanBody(string body)
        {
            if (string.IsNullOrEmpty(body)) return body;
            string s = body.Replace("**", "");
            var kept = new List<string>();
            foreach (string line in s.Split('\n'))
            {
                string t = line.Trim();
                if (t.StartsWith("下载下方") && t.Contains("安装即可")) continue;
                kept.Add(line);
            }
            return string.Join("\n", kept).TrimEnd();
        }

        private static List<ReleaseItem> Parse(string json)
        {
            var list = new List<ReleaseItem>();
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            IEnumerable<JsonElement> arr = root.ValueKind == JsonValueKind.Array
                ? root.EnumerateArray() : new[] { root };

            foreach (var el in arr)
            {
                // 跳过预发布/草稿版本，避免被更旧的标记误导为「有新版本」
                if (el.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True) continue;
                if (el.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) continue;
                var item = new ReleaseItem();
                if (el.TryGetProperty("tag_name", out var t) && t.ValueKind == JsonValueKind.String)
                    item.Tag = t.GetString() ?? "";
                if (el.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String)
                    item.Name = n.GetString() ?? "";
                if (el.TryGetProperty("body", out var b) && b.ValueKind == JsonValueKind.String)
                    item.Body = CleanBody(b.GetString() ?? "");
                if (el.TryGetProperty("html_url", out var h) && h.ValueKind == JsonValueKind.String)
                    item.PageUrl = h.GetString() ?? "";
                if (el.TryGetProperty("published_at", out var p) && p.ValueKind == JsonValueKind.String)
                {
                    DateTime pub;
                    if (DateTime.TryParse(p.GetString(), out pub)) item.Published = pub;
                }

                if (el.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                {
                    string firstExe = null;
                    foreach (var a in assets.EnumerateArray())
                    {
                        if (!a.TryGetProperty("browser_download_url", out var d)) continue;
                        string url = d.GetString();
                        if (string.IsNullOrEmpty(url) ||
                            !url.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                        if (firstExe == null) firstExe = url;
                        if (url.IndexOf("setup", StringComparison.OrdinalIgnoreCase) >= 0) break;
                    }
                    item.SetupUrl = firstExe;
                }
                if (string.IsNullOrEmpty(item.SetupUrl) && !string.IsNullOrEmpty(item.Tag))
                    item.SetupUrl = BuildSetupUrl(item.Tag);
                item.Ver = ParseVersion(item.Tag);
                list.Add(item);
            }

            list = list.OrderByDescending(x => x.Ver != null).ThenByDescending(x => x.Ver).ToList();
            Version cur = Normalize(CurrentVersion());
            HasNew = list.Count > 0 && list[0].Ver != null && list[0].Ver > cur;
            for (int i = 0; i < list.Count; i++)
            {
                if (i == 0 && HasNew) list[i].Badge = "最新";
                else if (list[i].Ver == cur) list[i].Badge = "当前版本";
            }
            return list;
        }

        public static void Check(Action done)
        {
            lock (Gate)
            {
                if (checking) return;
                checking = true;
            }
            Task.Run(() =>
            {
                try
                {
                    using var http = new HttpClient();
                    http.Timeout = TimeSpan.FromSeconds(12);
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("DailyNoteWPF/" + ShortVersion());
                    http.DefaultRequestHeaders.Accept.Add(
                        new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
                    string json = http.GetStringAsync(ApiUrl()).GetAwaiter().GetResult();
                    var list = Parse(json);
                    lock (Gate)
                    {
                        Items = list; Error = null; Checked = true;
                    }
                }
                catch (Exception ex)
                {
                    lock (Gate) { Error = ex.Message; Checked = true; }
                }
                finally
                {
                    lock (Gate) { checking = false; }
                    if (done != null && Application.Current != null)
                        Application.Current.Dispatcher.BeginInvoke(done);
                }
            });
        }

        public static void OpenReleases()
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(DefaultPage)
                { UseShellExecute = true });
            }
            catch { }
        }

        /// <summary>下载更新包，返回安装器路径；失败返回 null。</summary>
        public static string Download(string url, Action<int> progress)
        {
            if (string.IsNullOrWhiteSpace(url)) return null;
            try
            {
                string temp = Path.Combine(Path.GetTempPath(),
                    "DailyNoteWPF-setup-" + DateTime.Now.ToString("yyyyMMddHHmmss") + ".exe");
                using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("DailyNoteWPF/" + ShortVersion());
                    using var resp = http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
                    resp.EnsureSuccessStatusCode();
                    long total = resp.Content.Headers.ContentLength ?? 0;
                    using var src = resp.Content.ReadAsStreamAsync().GetAwaiter().GetResult();
                    using var dst = new FileStream(temp, FileMode.Create, FileAccess.Write);
                    var buf = new byte[81920];
                    long read = 0;
                    int n;
                    while ((n = src.Read(buf, 0, buf.Length)) > 0)
                    {
                        dst.Write(buf, 0, n);
                        read += n;
                        if (progress != null && total > 0)
                            progress((int)(read * 100 / total));
                    }
                }
                if (new FileInfo(temp).Length < 100000) throw new Exception("下载文件不完整");
                return temp;
            }
            catch
            {
                return null;
            }
        }
    }
}
