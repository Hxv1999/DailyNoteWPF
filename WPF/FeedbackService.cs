// 意见反馈：提交到 GitHub Issues。
// GitHub 官方 API 不允许匿名创建 Issue，因此有两条「用户免登录」通道：
//   1) feedbackEndpoint：Cloudflare Worker 中转（推荐公开发布使用，令牌只存在服务端）
//   2) feedbackToken：本机配置 GitHub 细粒度令牌（仅 Issues 读写，适合个人自用，切勿提交到仓库）
// 两者都未配置时退化为「打开浏览器预填 GitHub Issue 页面」，用户登录 GitHub 后点提交即可。
using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace DailyNote
{
    public class FeedbackInput
    {
        public string Type { get; set; } = "bug";      // bug / feature / other
        public string Title { get; set; } = "";
        public string Description { get; set; } = "";
        public string Contact { get; set; } = "";
        public string Meta { get; set; } = "";
        public string Repo { get; set; } = "";
    }

    public class FeedbackResult
    {
        public bool Ok { get; set; }
        public bool Fallback { get; set; }
        public string IssueUrl { get; set; } = "";
        public int IssueNumber { get; set; }
        public string Error { get; set; } = "";
        public string Mode { get; set; } = "";         // endpoint / token / fallback
    }

    public static class FeedbackService
    {
        public const string DefaultRepo = "Hxv1999/DailyNoteWPF";
        public const string DefaultIssuesUrl = "https://github.com/Hxv1999/DailyNoteWPF/issues";

        private class FeedbackConfig
        {
            public string endpoint = "";
            public string token = "";
            public string repo = "";
        }

        private static readonly HttpClient Http = CreateHttp();
        private static HttpClient CreateHttp()
        {
            var c = new HttpClient { Timeout = TimeSpan.FromSeconds(18) };
            c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "DailyNoteWPF-Feedback/1.0");
            return c;
        }

        public static string ConfigPathLocal
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "DailyNoteWPF", "feedback.json");
            }
        }

        public static string ConfigPathUi { get { return UpdateService.UiPath; } }

        private static string ReadString(JsonElement root, params string[] names)
        {
            if (root.ValueKind != JsonValueKind.Object) return "";
            foreach (var n in names)
            {
                if (root.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String)
                {
                    string s = v.GetString();
                    if (!string.IsNullOrWhiteSpace(s)) return s.Trim();
                }
            }
            return "";
        }

        private static void ReadConfigFile(string path, FeedbackConfig cfg)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                var r = doc.RootElement;
                if (string.IsNullOrEmpty(cfg.endpoint))
                    cfg.endpoint = ReadString(r, "endpoint", "feedbackEndpoint", "feedback_endpoint");
                if (string.IsNullOrEmpty(cfg.token))
                    cfg.token = ReadString(r, "token", "feedbackToken", "feedback_token");
                if (string.IsNullOrEmpty(cfg.repo))
                    cfg.repo = ReadString(r, "repo", "feedbackRepo", "feedback_repo");
            }
            catch { }
        }

        private static FeedbackConfig LoadConfigInternal()
        {
            var cfg = new FeedbackConfig
            {
                endpoint = (Environment.GetEnvironmentVariable("DN_FEEDBACK_ENDPOINT") ?? "").Trim(),
                token = (Environment.GetEnvironmentVariable("DN_FEEDBACK_TOKEN") ?? "").Trim(),
                repo = (Environment.GetEnvironmentVariable("DN_FEEDBACK_REPO") ?? "").Trim(),
            };
            ReadConfigFile(ConfigPathLocal, cfg);
            ReadConfigFile(ConfigPathUi, cfg);
            if (string.IsNullOrEmpty(cfg.repo)) cfg.repo = DefaultRepo;
            return cfg;
        }

        /// <summary>当前是否配置了免登录直达通道（Worker 中转或本机 GitHub 令牌）。</summary>
        public static bool HasDirectChannel
        {
            get
            {
                var cfg = LoadConfigInternal();
                return !string.IsNullOrEmpty(cfg.endpoint) || !string.IsNullOrEmpty(cfg.token);
            }
        }

        public static string TypeLabel(string type)
        {
            switch ((type ?? "").Trim().ToLowerInvariant())
            {
                case "bug": return "问题反馈";
                case "feature": return "功能建议";
                default: return "其他";
            }
        }

        public static string FullTitle(FeedbackInput input)
        {
            string t = (input.Title ?? "").Trim();
            string desc = (input.Description ?? "").Trim();
            if (t.Length == 0)
            {
                string first = desc;
                int nl = first.IndexOfAny(new[] { '\r', '\n' });
                if (nl >= 0) first = first.Substring(0, nl);
                first = first.Trim();
                t = first.Length > 24 ? first.Substring(0, 24) + "…" : first;
            }
            if (t.Length == 0) t = "未填写标题";
            string full = "[" + TypeLabel(input.Type) + "] " + t;
            return full.Length > 120 ? full.Substring(0, 120) : full;
        }

        public static string BuildIssueBody(FeedbackInput input)
        {
            var sb = new StringBuilder();
            sb.Append("### 反馈类型\n").Append(TypeLabel(input.Type)).Append("\n\n");
            sb.Append("### 详细描述\n").Append((input.Description ?? "").Trim()).Append("\n\n");
            string contact = (input.Contact ?? "").Trim();
            if (contact.Length > 0) sb.Append("### 联系方式\n").Append(contact).Append("\n\n");
            string meta = (input.Meta ?? "").Trim();
            if (meta.Length > 0) sb.Append("### 环境信息\n```\n").Append(meta).Append("\n```\n\n");
            sb.Append("---\n*通过「每日速记」桌面端内置反馈窗口提交*");
            return sb.ToString();
        }

        public static string BuildPrefillUrl(FeedbackInput input, string repo = null)
        {
            if (string.IsNullOrWhiteSpace(repo)) repo = LoadConfigInternal().repo;
            if (string.IsNullOrWhiteSpace(repo)) repo = DefaultRepo;
            string url = "https://github.com/" + repo + "/issues/new?title=" +
                         Uri.EscapeDataString(FullTitle(input)) +
                         "&body=" + Uri.EscapeDataString(BuildIssueBody(input));
            if (url.Length <= 7500) return url;
            // URL 过长时截断描述，避免浏览器/服务器拒绝
            var copy = new FeedbackInput
            {
                Type = input.Type, Title = input.Title, Contact = input.Contact,
                Description = ((input.Description ?? "").Trim() is string d && d.Length > 1200 ? d.Substring(0, 1200) + "\n\n…（内容过长已截断）" : input.Description),
                Meta = input.Meta
            };
            return "https://github.com/" + repo + "/issues/new?title=" +
                   Uri.EscapeDataString(FullTitle(copy)) +
                   "&body=" + Uri.EscapeDataString(BuildIssueBody(copy));
        }

        private static string ExtractGhMessage(string body)
        {
            if (string.IsNullOrWhiteSpace(body)) return "";
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String)
                    return m.GetString() ?? "";
            }
            catch { }
            return "";
        }

        public static async Task<FeedbackResult> SubmitAsync(FeedbackInput input)
        {
            var cfg = LoadConfigInternal();
            if (!string.IsNullOrWhiteSpace(cfg.endpoint)) return await SubmitViaEndpoint(cfg, input);
            if (!string.IsNullOrWhiteSpace(cfg.token)) return await SubmitViaToken(cfg, input);
            return new FeedbackResult { Fallback = true, Error = "not_configured", Mode = "fallback" };
        }

        private static async Task<FeedbackResult> SubmitViaEndpoint(FeedbackConfig cfg, FeedbackInput input)
        {
            try
            {
                var payload = new
                {
                    type = string.IsNullOrWhiteSpace(input.Type) ? "other" : input.Type,
                    title = (input.Title ?? "").Trim(),
                    description = (input.Description ?? "").Trim(),
                    contact = (input.Contact ?? "").Trim(),
                    meta = (input.Meta ?? "").Trim(),
                    website = "",
                };
                string json = JsonSerializer.Serialize(payload);
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                using var resp = await Http.PostAsync(cfg.endpoint, content);
                string text = await resp.Content.ReadAsStringAsync();
                JsonDocument doc = null;
                try { doc = JsonDocument.Parse(text); } catch { }
                if (doc != null)
                {
                    var r = doc.RootElement;
                    bool ok = r.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
                    if (ok)
                    {
                        string issueUrl = r.TryGetProperty("issue_url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() ?? "" : "";
                        int num = 0;
                        if (r.TryGetProperty("issue_number", out var n) && n.ValueKind == JsonValueKind.Number) n.TryGetInt32(out num);
                        return new FeedbackResult { Ok = true, IssueUrl = issueUrl, IssueNumber = num, Mode = "endpoint" };
                    }
                    string msg = r.TryGetProperty("message", out var me) && me.ValueKind == JsonValueKind.String ? me.GetString() ?? "" : "";
                    string err = r.TryGetProperty("error", out var ee) && ee.ValueKind == JsonValueKind.String ? ee.GetString() ?? "" : "";
                    if (msg.Length == 0) msg = err.Length > 0 ? err : ("HTTP " + (int)resp.StatusCode);
                    return new FeedbackResult { Error = msg, Mode = "endpoint" };
                }
                doc?.Dispose();
                return new FeedbackResult { Error = "反馈服务返回异常（HTTP " + (int)resp.StatusCode + "）", Mode = "endpoint" };
            }
            catch (TaskCanceledException)
            {
                return new FeedbackResult { Error = "提交超时，请检查网络后重试", Mode = "endpoint" };
            }
            catch (Exception ex)
            {
                return new FeedbackResult { Error = "无法连接反馈服务：" + ex.Message, Mode = "endpoint" };
            }
        }

        private static async Task<FeedbackResult> SubmitViaToken(FeedbackConfig cfg, FeedbackInput input)
        {
            try
            {
                string url = "https://api.github.com/repos/" + cfg.repo + "/issues";
                string json = JsonSerializer.Serialize(new { title = FullTitle(input), body = BuildIssueBody(input) });
                using var req = new HttpRequestMessage(HttpMethod.Post, url);
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.token);
                req.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
                req.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
                req.Content = new StringContent(json, Encoding.UTF8, "application/json");
                using var resp = await Http.SendAsync(req);
                string text = await resp.Content.ReadAsStringAsync();
                if (resp.IsSuccessStatusCode)
                {
                    using var doc = JsonDocument.Parse(text);
                    var r = doc.RootElement;
                    string issueUrl = r.TryGetProperty("html_url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() ?? "" : "";
                    int num = 0;
                    if (r.TryGetProperty("number", out var n) && n.ValueKind == JsonValueKind.Number) n.TryGetInt32(out num);
                    return new FeedbackResult { Ok = true, IssueUrl = issueUrl, IssueNumber = num, Mode = "token" };
                }
                int code = (int)resp.StatusCode;
                string ghMsg = ExtractGhMessage(text);
                string friendly = code == 401 ? "GitHub 令牌无效或已过期"
                    : code == 403 ? "GitHub 令牌权限不足或触发限流"
                    : code == 404 ? "找不到仓库或令牌无权访问该仓库"
                    : code == 422 ? "GitHub 拒绝了反馈内容"
                    : ("GitHub 返回 HTTP " + code);
                if (ghMsg.Length > 0) friendly += "（" + ghMsg + "）";
                return new FeedbackResult { Error = friendly, Mode = "token" };
            }
            catch (TaskCanceledException)
            {
                return new FeedbackResult { Error = "提交超时，请检查网络后重试", Mode = "token" };
            }
            catch (Exception ex)
            {
                return new FeedbackResult { Error = "无法连接 GitHub：" + ex.Message, Mode = "token" };
            }
        }
    }
}