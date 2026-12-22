// 配置与数据持久化：settings.json + 数据文件夹/日期.txt + .caret.json
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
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
            public string default_font { get; set; } = "";           // 编辑器默认字体；空表示跟随系统默认（微软雅黑 UI）
            public bool minimize_to_tray { get; set; } = true;      // 最小化时缩到右下角系统托盘
            public string data_folder { get; set; } = "";            // 为空表示默认子文件夹（安装目录下「每日速记数据」）
            // 主窗口上次几何状态；left/top 为 null 表示居中，宽高为 0 表示使用 XAML 默认值
            public double? window_left { get; set; }
            public double? window_top { get; set; }
            public double window_width { get; set; } = 520;
            public double window_height { get; set; } = 600;
            public bool window_maximized { get; set; }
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
        /// <summary>默认数据子目录名：安装在 Program Files 等只读目录时也能在同一目录下建子文件夹存放。</summary>
        public const string DefaultDataFolderName = "DailyNotes";

        /// <summary>
        /// 把安装目录根下已有的旧数据（*.hx 日记 / stickies / data.txt / .caret.json）
        /// 一次性迁移到默认子文件夹，避免老用户切到新默认目录后"数据消失"。
        /// settings.json 属于程序配置，固定留在根目录，不迁移。
        /// 迁移只在目标子文件夹为空时进行，绝不覆盖已有数据。
        /// </summary>
        private static void MigrateLegacyDataToDefault(string sub)
        {
            try
            {
                Directory.CreateDirectory(sub);
                // 目标目录已有数据文件则视为已迁移，避免重复搬运/覆盖
                foreach (string _ in Directory.EnumerateFiles(sub, "*.hx")) return;

                var candidates = new System.Collections.Generic.List<string>();
                candidates.AddRange(Directory.EnumerateFiles(Dir, "*.hx"));
                string legacyTxt = Path.Combine(Dir, "data.txt");
                if (File.Exists(legacyTxt)) candidates.Add(legacyTxt);
                string caret = Path.Combine(Dir, ".caret.json");
                if (File.Exists(caret)) candidates.Add(caret);

                foreach (string src in candidates)
                {
                    string dst = Path.Combine(sub, Path.GetFileName(src));
                    if (!File.Exists(dst))
                        File.Move(src, dst);   // 目标不存在才移动，绝不覆盖
                }
            }
            catch { }
        }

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
            // 默认：用安装目录下的子文件夹；老用户根目录若有旧数据，先迁移进去再使用
            string sub = Path.Combine(Dir, DefaultDataFolderName);
            try
            {
                MigrateLegacyDataToDefault(sub);
                return sub;
            }
            catch { }
            return Dir;
        }

        public static string FileNameFor(DateTime date) { return date.ToString("yyyy-MM-dd") + ".txt"; }

        public static string FilePathFor(Settings s, DateTime date)
        {
            return Path.Combine(GetDataFolder(s), FileNameFor(date));
        }

        // ===== 同日多篇日记：yyyy-MM-dd 为基础篇，yyyy-MM-dd-N 为第 N+1 篇 =====
        private static readonly Regex NoteKeyRe = new Regex(@"^(\d{4}-\d{2}-\d{2})(?:-(\d+))?$", RegexOptions.Compiled);

        public static string NoteKeyFor(DateTime date, int index)
        {
            string baseKey = date.ToString("yyyy-MM-dd");
            return index > 0 ? baseKey + "-" + index : baseKey;
        }

        public static string FileNameFor(string key) { return key + ".txt"; }

        public static string FilePathFor(Settings s, string key)
        {
            return Path.Combine(GetDataFolder(s), FileNameFor(key));
        }

        public static bool IsNoteKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            var m = NoteKeyRe.Match(key);
            if (!m.Success) return false;
            DateTime d;
            return DateTime.TryParseExact(m.Groups[1].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out d);
        }

        public static DateTime DateOfKey(string key)
        {
            var m = NoteKeyRe.Match(key ?? "");
            DateTime d;
            if (m.Success && DateTime.TryParseExact(m.Groups[1].Value, "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return d;
            return DateTime.Today;
        }

        public static int IndexOfKey(string key)
        {
            var m = NoteKeyRe.Match(key ?? "");
            int n;
            return m.Success && m.Groups[2].Success && int.TryParse(m.Groups[2].Value, out n) ? n : 0;
        }

        /// <summary>为当天分配下一个新日记文件的键：yyyy-MM-dd-1、-2 …</summary>
        public static int NextIndexForDate(Settings s, DateTime date)
        {
            int max = 0;
            try
            {
                string prefix = NoteKeyFor(date, 0);
                foreach (string path in Directory.EnumerateFiles(GetDataFolder(s), prefix + "*.hx"))
                {
                    string name = Path.GetFileNameWithoutExtension(path);
                    if (!IsNoteKey(name) || DateOfKey(name).Date != date.Date) continue;
                    int idx = IndexOfKey(name);
                    if (idx > max) max = idx;
                }
            }
            catch { }
            return max + 1;
        }

        /// <summary>主动创建一个空的同日日记文件，立即出现在列表中并参与双端同步。</summary>
        public static void CreateEmptyNote(Settings s, string key)
        {
            try
            {
                if (!IsNoteKey(key)) return;
                string path = HxPathFor(FilePathFor(s, key));
                if (File.Exists(path)) return;
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(path, HxEncode("", "", DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss"), ""),
                    new UTF8Encoding(false));
            }
            catch { }
        }

        /// <summary>判断某个笔记键是否已有文件（任一格式）。</summary>
        public static bool NoteExists(Settings s, string key)
        {
            if (!IsNoteKey(key)) return false;
            string txt = FilePathFor(s, key);
            return File.Exists(HxPathFor(txt)) || File.Exists(txt) || File.Exists(JsonPathFor(txt));
        }

        /// <summary>删除一篇笔记（含所有格式镜像、备份）与光标记录。</summary>
        public static void DeleteNote(Settings s, string key)
        {
            if (!IsNoteKey(key)) return;
            string txt = FilePathFor(s, key);
            var paths = new[] { txt, HxPathFor(txt), JsonPathFor(txt), RichPathFor(txt),
                                txt + ".hxbak", JsonPathFor(txt) + ".hxbak", RichPathFor(txt) + ".hxbak" };
            foreach (string p in paths)
            {
                try { if (File.Exists(p)) File.Delete(p); } catch { }
            }
            try
            {
                var dict = ReadCarets(s);
                if (dict.Remove(key))
                    File.WriteAllText(CaretPath(s), JsonSerializer.Serialize(dict), new UTF8Encoding(false));
            }
            catch { }
        }

        /// <summary>
        /// 把一篇笔记移动到新日期，返回新的笔记键。
        /// 目标日期优先：目标日期没有任何笔记→用基础键（无编号，如 12-14）；
        /// 目标日期已有笔记→顺延到下一个可用序号（如已有 12-14-1 则得到 12-14-2），绝不覆盖已有笔记。
        /// </summary>
        public static string MoveNote(Settings s, string oldKey, DateTime newDate)
        {
            if (!IsNoteKey(oldKey)) return oldKey;
            string oldHx = HxPathFor(FilePathFor(s, oldKey));
            if (!File.Exists(oldHx)) return oldKey;

            // 目标日期已存在别的笔记？（排除自己，避免同日调整被误判为冲突）
            bool targetHasOther = false;
            try
            {
                string prefix = NoteKeyFor(newDate, 0);
                foreach (string path in Directory.EnumerateFiles(GetDataFolder(s), prefix + "*.hx"))
                {
                    string name = Path.GetFileNameWithoutExtension(path);
                    if (name == oldKey || !IsNoteKey(name) || DateOfKey(name).Date != newDate.Date) continue;
                    targetHasOther = true;
                    break;
                }
            }
            catch { }

            string target;
            if (!targetHasOther)
                target = NoteKeyFor(newDate, 0);   // 空日期：基础键，不带编号
            else
            {
                int next = NextIndexForDate(s, newDate);
                if (next == 0) next = 1;
                target = NoteKeyFor(newDate, next); // 已有笔记：顺延下一个可用序号
            }
            if (target == oldKey) return oldKey;   // 同键，无需移动

            try
            {
                string newHx = HxPathFor(FilePathFor(s, target));
                string dir = Path.GetDirectoryName(newHx);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.Copy(oldHx, newHx, true);     // 先复制成功再删旧，避免中途失败丢数据

                // 迁移光标位置
                try
                {
                    var dict = ReadCarets(s);
                    int car;
                    if (dict.TryGetValue(oldKey, out car)) { dict[target] = car; dict.Remove(oldKey); }
                    File.WriteAllText(CaretPath(s), JsonSerializer.Serialize(dict), new UTF8Encoding(false));
                }
                catch { }

                DeleteNote(s, oldKey);
                return target;
            }
            catch { return oldKey; }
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
            return HxEncodeJson(JsonSerializer.Serialize(obj));
        }

        /// <summary>把任意 JSON 字符串封装成 .hx（魔数头 + XOR 混淆 Base64），便签等结构共用。</summary>
        private static string HxEncodeJson(string json)
        {
            byte[] raw = new UTF8Encoding(false).GetBytes(json ?? "{}");
            byte[] enc = new byte[raw.Length];
            for (int i = 0; i < raw.Length; i++) enc[i] = (byte)(raw[i] ^ HxKey[i % HxKey.Length]);
            return HxMagic + "\n" + Convert.ToBase64String(enc) + "\n";
        }

        /// <summary>读取任意 .hx 的 JSON 文档根节点；失败返回 null。</summary>
        private static JsonDocument HxDecodeDoc(string path)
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
                return JsonDocument.Parse(raw);
            }
            catch { return null; }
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

        /// <summary>列出全部日记文件键（yyyy-MM-dd / yyyy-MM-dd-N），日期倒序、同日按序号倒序。
        /// 新版 .hx 即使暂时为空也算一篇（用户主动新建）；旧格式仍要求有内容。</summary>
        public static List<string> ListRecordedKeys(Settings s)
        {
            var result = new List<string>();
            try
            {
                string dir = GetDataFolder(s);
                var seen = new HashSet<string>();
                foreach (string path in Directory.EnumerateFiles(dir, "*.hx"))
                {
                    string name = Path.GetFileNameWithoutExtension(path);
                    if (!IsNoteKey(name) || !seen.Add(name)) continue;
                    result.Add(name);
                }
                foreach (string ext in new[] { ".json", ".txt" })
                {
                    foreach (string path in Directory.EnumerateFiles(dir, "*" + ext))
                    {
                        string name = Path.GetFileNameWithoutExtension(path);
                        if (!IsNoteKey(name) || !seen.Add(name)) continue;
                        string text = ext == ".json" ? (ReadJsonText(path) ?? "") : LoadText(path);
                        if (!string.IsNullOrWhiteSpace(text)) result.Add(name);
                    }
                }
            }
            catch { }
            result.Sort((a, b) =>
            {
                int c = DateOfKey(b).CompareTo(DateOfKey(a));
                return c != 0 ? c : IndexOfKey(b).CompareTo(IndexOfKey(a));
            });
            return result;
        }

        /// <summary>日历/年月筛选用的唯一日期列表。</summary>
        public static List<DateTime> ListRecordedDates(Settings s)
        {
            var result = new List<DateTime>();
            var seen = new HashSet<string>();
            foreach (string key in ListRecordedKeys(s))
            {
                DateTime d = DateOfKey(key).Date;
                if (seen.Add(d.ToString("yyyy-MM-dd"))) result.Add(d);
            }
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
                    if (r.TryGetProperty("window_left", out var wl) && wl.ValueKind == JsonValueKind.Number && wl.TryGetDouble(out double wlValue))
                        s.window_left = wlValue;
                    if (r.TryGetProperty("window_top", out var wt) && wt.ValueKind == JsonValueKind.Number && wt.TryGetDouble(out double wtValue))
                        s.window_top = wtValue;
                    if (r.TryGetProperty("window_width", out var ww) && ww.ValueKind == JsonValueKind.Number && ww.TryGetDouble(out double wwValue))
                        s.window_width = wwValue;
                    if (r.TryGetProperty("window_height", out var wh) && wh.ValueKind == JsonValueKind.Number && wh.TryGetDouble(out double whValue))
                        s.window_height = whValue;
                    if (r.TryGetProperty("window_maximized", out var wx) &&
                        (wx.ValueKind == JsonValueKind.True || wx.ValueKind == JsonValueKind.False))
                        s.window_maximized = wx.GetBoolean();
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

        // ===== 便签：多个命名便签，独立于每日速记，两端共用 stickies.hx 整体同步 =====
        public class Sticky
        {
            public string id { get; set; } = "";
            public string name { get; set; } = "未命名便签";
            public string html { get; set; } = "";
            public string text { get; set; } = "";
            public string updated { get; set; } = "";
        }

        private static string StickiesPath(Settings s)
        {
            return Path.Combine(GetDataFolder(s), "stickies.hx");
        }

        /// <summary>读取所有便签；文件不存在返回空列表。</summary>
        public static List<Sticky> LoadStickies(Settings s)
        {
            var result = new List<Sticky>();
            try
            {
                using var doc = HxDecodeDoc(StickiesPath(s));
                if (doc == null || doc.RootElement.ValueKind != JsonValueKind.Object) return result;
                if (!doc.RootElement.TryGetProperty("stickies", out var arr) || arr.ValueKind != JsonValueKind.Array)
                    return result;
                foreach (var el in arr.EnumerateArray())
                {
                    if (el.ValueKind != JsonValueKind.Object) continue;
                    var st = new Sticky();
                    if (el.TryGetProperty("id", out var v) && v.ValueKind == JsonValueKind.String) st.id = v.GetString() ?? "";
                    if (el.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String) st.name = n.GetString() ?? "";
                    if (el.TryGetProperty("html", out var h) && h.ValueKind == JsonValueKind.String) st.html = h.GetString() ?? "";
                    if (el.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String) st.text = t.GetString() ?? "";
                    if (el.TryGetProperty("updated", out var u) && u.ValueKind == JsonValueKind.String) st.updated = u.GetString() ?? "";
                    result.Add(st);
                }
            }
            catch { }
            return result;
        }

        /// <summary>整体保存便签列表（含顶层 updated 用于跨端同步）。</summary>
        public static string SaveStickies(Settings s, List<Sticky> items)
        {
            string updated = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
            try
            {
                var root = new Dictionary<string, object>
                {
                    { "stickies", items ?? new List<Sticky>() },
                    { "updated", updated }
                };
                string dir = GetDataFolder(s);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(StickiesPath(s), HxEncodeJson(JsonSerializer.Serialize(root)), new UTF8Encoding(false));
            }
            catch { }
            return updated;
        }

        /// <summary>读取便签顶层 updated 时间戳（跨端检测是否变化）。</summary>
        public static string StickiesUpdated(Settings s)
        {
            try
            {
                using var doc = HxDecodeDoc(StickiesPath(s));
                if (doc != null && doc.RootElement.TryGetProperty("updated", out var u) && u.ValueKind == JsonValueKind.String)
                    return u.GetString() ?? "";
            }
            catch { }
            return "";
        }

        /// <summary>按内容搜索所有日期笔记：返回 (日期, 命中片段) 列表，日期倒序。</summary>
        public static List<KeyValuePair<string, string>> SearchNotes(Settings s, string query)
        {
            var result = new List<KeyValuePair<string, string>>();
            if (string.IsNullOrWhiteSpace(query)) return result;
            string needle = query.Trim();
            try
            {
                foreach (string key in ListRecordedKeys(s))
                {
                    string txtPath = FilePathFor(s, key);
                    string text;
                    var hd = HxDecode(HxPathFor(txtPath));
                    if (hd != null && hd.TryGetValue("text", out var hxText)) text = hxText ?? "";
                    else text = LoadText(txtPath);
                    int idx = text.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
                    if (idx < 0) continue;
                    int start = Math.Max(0, idx - 12);
                    int len = Math.Min(60, text.Length - start);
                    string snippet = text.Substring(start, len).Replace("\r", " ").Replace("\n", " ");
                    result.Add(new KeyValuePair<string, string>(key, snippet));
                }
            }
            catch { }
            return result;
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
