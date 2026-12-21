// 配置与数据持久化：settings.json + 数据文件夹/日期.txt + .caret.json
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Windows.Documents;

namespace DailyNote
{
    public static class Store
    {
        // 每项：纸张底色 / 标题栏色 / 标题栏hover / 边框色 / 正文文字色 / 提示文字色
        public static readonly Dictionary<string, string[]> PaperColors = new Dictionary<string, string[]>
        {
            { "经典", new[]{ "#fffdf5", "#6b8e6b", "#7ea07e", "#c9b98a", "#2b2b2b", "#4f704f" } },
            { "奶油白",   new[]{ "#fffcf2", "#c2a15a", "#d4b56e", "#e2d4ac", "#3a3222", "#8a6d2f" } },
            { "米杏色",   new[]{ "#fdf6ec", "#c98f6a", "#dba07c", "#e6c9ad", "#3d3025", "#9c6238" } },
            { "樱花粉",   new[]{ "#fff5f5", "#c98898", "#dc9aa9", "#edc8cf", "#3d2a2f", "#a35a6c" } },
            { "薄荷绿",   new[]{ "#f3faf6", "#6fa08a", "#82b49c", "#bcdcc9", "#24352c", "#3f7a5f" } },
            { "雾霾蓝",   new[]{ "#f4f8fd", "#6e90b8", "#82a3c8", "#c3d5ea", "#26313d", "#41628c" } },
            { "薰衣草",   new[]{ "#f8f5fd", "#9285b8", "#a497c9", "#d5cbe9", "#2f2a3d", "#655793" } },
            { "浅灰纸",   new[]{ "#f7f7f5", "#7d878c", "#909a9f", "#d3d6d4", "#2b2f31", "#556064" } },
        };

        public class Settings
        {
            public string theme { get; set; } = "acrylic";          // paper / acrylic
            public string paper_color { get; set; } = "经典";
            public int transparency { get; set; } = 95;              // 亚克力透明度百分比 0~100，越大越透
            public string color_mode { get; set; } = Theme.Light;    // light / dark / system
            public bool minimize_to_tray { get; set; } = true;      // 最小化时缩到右下角系统托盘
            public string data_folder { get; set; } = "";            // 为空表示程序所在目录
            // 多套自定义编号规则 + 当前启用的索引
            public List<NumberRule> number_rules { get; set; } = NumberRule.DefaultRules();
            public int active_rule { get; set; } = 0;

            /// <summary>取得当前启用的编号规则（越界时回退到第一条）。</summary>
            public NumberRule ActiveRule()
            {
                if (number_rules == null || number_rules.Count == 0)
                    number_rules = NumberRule.DefaultRules();
                int i = Math.Max(0, Math.Min(active_rule, number_rules.Count - 1));
                return NumberRule.Normalize(number_rules[i]);
            }
        }

        public static string Dir { get { return AppDomain.CurrentDomain.BaseDirectory; } }
        public static string SettingsPath { get { return Path.Combine(Dir, "settings.json"); } }

        /// <summary>取得实际使用的存放目录，确保存在；失败则回退到程序目录。</summary>
        public static string GetDataFolder(Settings s)
        {
            string p = s == null ? null : s.data_folder;
            if (!string.IsNullOrWhiteSpace(p))
            {
                try
                {
                    Directory.CreateDirectory(p);
                    return Path.GetFullPath(p);
                }
                catch { }
            }
            return Dir;
        }

        public static string FileNameFor(DateTime date) { return date.ToString("yyyy-MM-dd") + ".txt"; }

        public static string FilePathFor(Settings s, DateTime date)
        {
            return Path.Combine(GetDataFolder(s), FileNameFor(date));
        }

        /// <summary>同一天的 Web 版 JSON 镜像路径（与 .txt 同目录）。</summary>
        private static string JsonPathFor(string txtPath)
        {
            return Path.Combine(Path.GetDirectoryName(txtPath),
                Path.GetFileNameWithoutExtension(txtPath) + ".json");
        }

        // ===== 统一加密格式 .hx：魔数头 + XOR 混淆的 Base64 JSON，Windows / 飞牛共用同一密钥 =====
        private const string HxMagic = "HXNOTE1";
        private static readonly byte[] HxKey = Encoding.UTF8.GetBytes("DailyNote.HX.2026.hxnote.v1");

        private static string HxPathFor(string txtPath)
        {
            return Path.Combine(Path.GetDirectoryName(txtPath),
                Path.GetFileNameWithoutExtension(txtPath) + ".hx");
        }

        private static string HxEncode(string html, string text, string updated, string rich)
        {
            var obj = new Dictionary<string, string>
            {
                { "html", html ?? "" },
                { "text", text ?? "" },
                { "updated", updated ?? "" },
                { "rich", rich ?? "" }
            };
            string json = JsonSerializer.Serialize(obj);
            byte[] raw = new UTF8Encoding(false).GetBytes(json);
            byte[] enc = new byte[raw.Length];
            for (int i = 0; i < raw.Length; i++) enc[i] = (byte)(raw[i] ^ HxKey[i % HxKey.Length]);
            return HxMagic + "\n" + Convert.ToBase64String(enc) + "\n";
        }

        /// <summary>读取 .hx 的 updated 时间戳（用于检测另一端是否改了同一天笔记）。</summary>
        public static string HxUpdated(string txtPath)
        {
            var d = HxDecode(HxPathFor(txtPath));
            return d != null && d.TryGetValue("updated", out var u) ? u : "";
        }

        private static Dictionary<string, string> HxDecode(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                string content = File.ReadAllText(path, Encoding.UTF8);
                string[] lines = content.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length < 2 || lines[0] != HxMagic) return null;
                var sb = new StringBuilder();
                for (int i = 1; i < lines.Length; i++) sb.Append(lines[i]);
                byte[] enc = Convert.FromBase64String(sb.ToString());
                byte[] raw = new byte[enc.Length];
                for (int i = 0; i < enc.Length; i++) raw[i] = (byte)(enc[i] ^ HxKey[i % HxKey.Length]);
                using var doc = JsonDocument.Parse(raw);
                var dict = new Dictionary<string, string>();
                foreach (var p in doc.RootElement.EnumerateObject())
                    if (p.Value.ValueKind == JsonValueKind.String) dict[p.Name] = p.Value.GetString();
                return dict;
            }
            catch { return null; }
        }

        /// <summary>迁移：把旧的 .txt/.json/.rich 包改名为 .hxbak 备份，之后只认 .hx。</summary>
        private static void BackupLegacy(string txtPath)
        {
            foreach (string p in new[] { txtPath, JsonPathFor(txtPath), RichPathFor(txtPath) })
            {
                try
                {
                    if (!File.Exists(p)) continue;
                    string bak = p + ".hxbak";
                    if (File.Exists(bak)) File.Delete(bak);
                    File.Move(p, bak);
                }
                catch { }
            }
        }

        /// <summary>读取 Web 版 JSON 的 text 字段；文件不存在或格式错误时返回 null。</summary>
        private static string ReadJsonText(string jsonPath)
        {
            try
            {
                if (!File.Exists(jsonPath)) return null;
                using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
                if (doc.RootElement.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String)
                    return t.GetString() ?? "";
            }
            catch { }
            return null;
        }

        /// <summary>纯文本转 Web 版可渲染的简单 HTML（每行一段）。</summary>
        private static string MakeHtmlFromText(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var sb = new StringBuilder();
            foreach (string line in text.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n'))
                sb.Append("<p>").Append(WebUtility.HtmlEncode(line)).Append("</p>");
            return sb.ToString();
        }

        /// <summary>列出所有「有内容」的日期文件（倒序，最近的在前）。空文件不算记录，不出现在切换列表里。</summary>
        public static List<DateTime> ListRecordedDates(Settings s)
        {
            var result = new List<DateTime>();
            try
            {
                string dir = GetDataFolder(s);
                var seen = new HashSet<string>();
                foreach (string pattern in new[] { "????-??-??.hx", "????-??-??.txt", "????-??-??.json" })
                {
                    foreach (string path in Directory.EnumerateFiles(dir, pattern))
                    {
                        string name = Path.GetFileNameWithoutExtension(path);
                        if (!seen.Add(name)) continue;
                        DateTime d;
                        if (!DateTime.TryParseExact(name, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                                DateTimeStyles.None, out d)) continue;
                        string text;
                        if (path.EndsWith(".hx", StringComparison.OrdinalIgnoreCase))
                        {
                            var hd = HxDecode(path);
                            text = hd != null && hd.TryGetValue("text", out var hxText) ? hxText : "";
                        }
                        else if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                            text = ReadJsonText(path) ?? "";
                        else
                            text = LoadText(path);
                        if (string.IsNullOrWhiteSpace(text)) continue;
                        result.Add(d);
                    }
                }
            }
            catch { }
            result.Sort((a, b) => b.CompareTo(a));
            return result;
        }

        /// <summary>首次使用时把旧版 data.txt 的内容迁移到当天文件。</summary>
        public static void EnsureTodayFile(Settings s, string path)
        {
            try
            {
                if (!File.Exists(path))
                {
                    // .hx 是统一格式；存在就不再创建空 .txt（避免日期列表误判为空）。
                    if (HxDecode(HxPathFor(path)) != null) return;
                    // 兼容尚未迁移的旧版：Web 只写 .json 时不要创建空 .txt 覆盖它。
                    string json = JsonPathFor(path);
                    if (File.Exists(json) && !string.IsNullOrWhiteSpace(ReadJsonText(json)))
                        return;
                    string legacy = Path.Combine(Dir, "data.txt");
                    if (string.IsNullOrWhiteSpace(s?.data_folder) && File.Exists(legacy))
                        File.Copy(legacy, path, false);
                    else
                        File.WriteAllText(path, "", new UTF8Encoding(false));
                }
            }
            catch { }
        }

        public static Settings Load()
        {
            Settings s = new Settings();
            try
            {
                if (File.Exists(SettingsPath))
                {
                    var doc = JsonDocument.Parse(File.ReadAllText(SettingsPath));
                    var r = doc.RootElement;
                    if (r.TryGetProperty("theme", out var t) && (t.GetString() == "paper" || t.GetString() == "acrylic"))
                        s.theme = t.GetString();
                    if (r.TryGetProperty("paper_color", out var c) && c.ValueKind == JsonValueKind.String)
                    {
                        string pc = c.GetString();
                        if (pc == "经典米黄") pc = "经典";   // 兼容旧配置中的旧名称
                        if (PaperColors.ContainsKey(pc)) s.paper_color = pc;
                    }
                    if (r.TryGetProperty("transparency", out var a))
                        s.transparency = Math.Max(0, Math.Min(100, a.GetInt32()));
                    if (r.TryGetProperty("color_mode", out var cm) && cm.ValueKind == JsonValueKind.String)
                    {
                        string m = cm.GetString();
                        if (m == Theme.Light || m == Theme.Dark || m == Theme.System) s.color_mode = m;
                    }
                    if (r.TryGetProperty("minimize_to_tray", out var mt) &&
                        (mt.ValueKind == JsonValueKind.True || mt.ValueKind == JsonValueKind.False))
                        s.minimize_to_tray = mt.GetBoolean();
                    // 旧配置：show_in_taskbar=false 视为关闭最小化到托盘
                    if (r.TryGetProperty("show_in_taskbar", out var tb) &&
                        (tb.ValueKind == JsonValueKind.True || tb.ValueKind == JsonValueKind.False) &&
                        !tb.GetBoolean())
                        s.minimize_to_tray = false;
                    if (r.TryGetProperty("data_folder", out var d) && d.ValueKind == JsonValueKind.String)
                        s.data_folder = d.GetString() ?? "";
                    // 新格式：多套规则 number_rules + active_rule
                    if (r.TryGetProperty("number_rules", out var nrs) && nrs.ValueKind == JsonValueKind.Array)
                    {
                        var list = new List<NumberRule>();
                        foreach (var el in nrs.EnumerateArray())
                        {
                            if (el.ValueKind != JsonValueKind.Object) continue;
                            var rule = new NumberRule();
                            if (el.TryGetProperty("name", out var nm) && nm.ValueKind == JsonValueKind.String)
                                rule.name = nm.GetString();
                            if (el.TryGetProperty("template", out var tp) && tp.ValueKind == JsonValueKind.String)
                                rule.template = tp.GetString();
                            if (el.TryGetProperty("start", out var sp) && sp.ValueKind == JsonValueKind.Number)
                                rule.start = sp.GetInt32();
                            if (el.TryGetProperty("enabled", out var en) &&
                                (en.ValueKind == JsonValueKind.True || en.ValueKind == JsonValueKind.False))
                                rule.enabled = en.GetBoolean();
                            list.Add(NumberRule.Normalize(rule));
                        }
                        if (list.Count > 0) s.number_rules = list;
                        if (r.TryGetProperty("active_rule", out var ar) && ar.ValueKind == JsonValueKind.Number)
                            s.active_rule = ar.GetInt32();
                    }
                    // 兼容旧格式：单个 number_rule {style,start} -> 迁移为模板规则
                    else if (r.TryGetProperty("number_rule", out var nr) && nr.ValueKind == JsonValueKind.Object)
                    {
                        string style = "1."; int start = 1;
                        if (nr.TryGetProperty("style", out var st) && st.ValueKind == JsonValueKind.String)
                            style = st.GetString();
                        if (nr.TryGetProperty("start", out var sp) && sp.ValueKind == JsonValueKind.Number)
                            start = sp.GetInt32();
                        s.number_rules = new List<NumberRule> { NumberRule.FromLegacy(style, start) };
                        s.active_rule = 0;
                    }
                }
            }
            catch { }
            return s;
        }

        public static void Save(Settings s)
        {
            try
            {
                var opt = new JsonSerializerOptions { WriteIndented = false };
                File.WriteAllText(SettingsPath, JsonSerializer.Serialize(s, opt), new UTF8Encoding(false));
            }
            catch { }
        }

        public static string LoadText(string path)
        {
            try { return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : ""; }
            catch { return ""; }
        }

        public static void SaveText(string path, string text)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(path, text, new UTF8Encoding(false));
            }
            catch { }
        }

        private static string RichPathFor(string txtPath)
        {
            return Path.Combine(Path.GetDirectoryName(txtPath),
                Path.GetFileNameWithoutExtension(txtPath) + ".rich.xamlpkg");
        }

        private static string NormalizeText(string s)
        {
            return (s ?? "").Replace("\r\n", "\n").Replace("\r", "\n").Trim();
        }

        /// <summary>
        /// 加载某天的富文本文档：优先读统一加密格式 .hx（含富文本包）；没有则兼容旧 txt/json。
        /// </summary>
        public static FlowDocument LoadDocument(string txtPath)
        {
            // Windows 与飞牛共用同一个 .hx 文件，不再需要两套格式镜像。
            var hxData = HxDecode(HxPathFor(txtPath));
            if (hxData != null)
            {
                string hxText = hxData.TryGetValue("text", out var ht) ? ht : "";
                string hxHtml = hxData.TryGetValue("html", out var hh) ? hh : "";
                string richB64 = hxData.TryGetValue("rich", out var rb) ? rb : "";
                // html 含图片时优先用它还原：图片以 base64 内嵌，两端都写同一载体，html 始终最新。
                // 不再比较正文文本：图片段落的纯文本占位符两端不一致，比较会误判导致丢图。
                bool htmlHasImage = hxHtml.IndexOf("<img", StringComparison.OrdinalIgnoreCase) >= 0;
                if (htmlHasImage)
                {
                    try
                    {
                        var htmlDoc = RichText.FromHtml(hxHtml);
                        if (htmlDoc != null && htmlDoc.Blocks.Count > 0) return htmlDoc;
                    }
                    catch { }
                }
                // 兼容旧数据：html 没有图片时回退到 rich 富文本包（文字一致才用，避免旧图盖新正文）。
                if (!string.IsNullOrEmpty(richB64))
                {
                    try
                    {
                        var richDoc = RichText.LoadPackage(Convert.FromBase64String(richB64));
                        if (richDoc != null && richDoc.Blocks.Count > 0)
                        {
                            bool richHasImage = RichText.HasRichContent(richDoc);
                            bool textMatches = NormalizeText(RichText.GetText(richDoc)) == NormalizeText(hxText);
                            // 旧数据迁移：图片原来只在 rich（WPF 私有包）里，飞牛端看不到。
                            // 只要 rich 含图且 html 无图就回写一次（不强制文字全等：图片段落的
                            // \uFFFC 占位在两端 text 里可能不一致），飞牛刷新即可看到。
                            if (!htmlHasImage && richHasImage)
                            {
                                try
                                {
                                    string newHtml = RichText.ToHtml(richDoc);
                                    // text 用不含图片的纯文本行重建，避免 rich 包里的旧空行被带进来
                                    string newText = RichText.GetText(richDoc)
                                        .Replace("\uFFFC", "").Replace("\r\n", "\n");
                                    string newUpdated = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
                                    File.WriteAllText(HxPathFor(txtPath),
                                        HxEncode(newHtml, newText, newUpdated, richB64), new UTF8Encoding(false));
                                }
                                catch { }
                                return richDoc;
                            }
                            if (textMatches) return richDoc;
                        }
                    }
                    catch { }
                }
                if (!string.IsNullOrEmpty(hxHtml))
                {
                    try
                    {
                        var htmlDoc = RichText.FromHtml(hxHtml);
                        if (htmlDoc != null && htmlDoc.Blocks.Count > 0) return htmlDoc;
                    }
                    catch { }
                }
                var fromHx = new FlowDocument();
                RichText.SetPlainText(fromHx, hxText);
                return fromHx;
            }

            // 未迁移的旧数据兼容：共享目录里 Windows 写 .txt、Web 写 .json，谁更新用谁。
            string json = JsonPathFor(txtPath);
            if (File.Exists(json) &&
                (!File.Exists(txtPath) || File.GetLastWriteTimeUtc(json) > File.GetLastWriteTimeUtc(txtPath)))
            {
                string jt = ReadJsonText(json);
                if (jt != null)
                {
                    var fromJson = new FlowDocument();
                    RichText.SetPlainText(fromJson, jt);
                    if (fromJson.Blocks.Count > 0) return fromJson;
                }
            }

            string rich = RichPathFor(txtPath);
            try
            {
                if (File.Exists(rich))
                {
                    var doc = RichText.LoadPackage(File.ReadAllBytes(rich));
                    if (doc != null && doc.Blocks.Count > 0) return doc;
                }
            }
            catch { }
            var plain = new FlowDocument();
            RichText.SetPlainText(plain, LoadText(txtPath));
            return plain;
        }

        /// <summary>
        /// 保存某天笔记：只写统一加密格式 .hx（正文 + 富文本包一起封装），
        /// 旧的 .txt/.json/.rich 自动改名为 .hxbak 备份，之后两端都只认 .hx。
        /// </summary>
        public static void SaveDocument(string txtPath, FlowDocument doc)
        {
            if (doc == null) return;
            try
            {
                string text = RichText.GetText(doc);
                // 图片/富文本统一以 base64 data URI 写进 html 字段，两端都从 html 还原。
                string html = RichText.ToHtml(doc);
                // 不再写 rich：图片已在 html 里，再写一份 WPF 私有包会让文件体积翻倍且两端不同步。
                string richB64 = "";
                string dir = Path.GetDirectoryName(txtPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string updated = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
                File.WriteAllText(HxPathFor(txtPath),
                    HxEncode(html, text, updated, richB64), new UTF8Encoding(false));
                BackupLegacy(txtPath);
            }
            catch { }
        }

        private static string CaretPath(Settings s)
        {
            return Path.Combine(GetDataFolder(s), ".caret.json");
        }

        private static Dictionary<string, int> ReadCarets(Settings s)
        {
            var dict = new Dictionary<string, int>();
            try
            {
                string p = CaretPath(s);
                if (File.Exists(p))
                {
                    var doc = JsonDocument.Parse(File.ReadAllText(p));
                    foreach (var prop in doc.RootElement.EnumerateObject())
                        dict[prop.Name] = prop.Value.GetInt32();
                }
            }
            catch { }
            return dict;
        }

        public static int LoadCaret(Settings s, string fileName)
        {
            int v;
            return ReadCarets(s).TryGetValue(fileName, out v) ? v : 0;
        }

        public static void SaveCaret(Settings s, string fileName, int caret)
        {
            try
            {
                var dict = ReadCarets(s);
                dict[fileName] = Math.Max(0, caret);
                var opt = new JsonSerializerOptions { WriteIndented = false };
                File.WriteAllText(CaretPath(s), JsonSerializer.Serialize(dict, opt), new UTF8Encoding(false));
            }
            catch { }
        }
    }
}
