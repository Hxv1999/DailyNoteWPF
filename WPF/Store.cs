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
            public string sync_creator { get; set; } = "";           // 同步账号（创建人，对应飞牛用户名）；按访问密钥自动识别后用于文件名前缀
            public string sync_key { get; set; } = "";               // 访问密钥（24 位，飞牛端 设置 → 数据 中显示）；只有密钥一致的速记/便签才会识别加载
            // 主窗口上次几何状态；left/top 为 null 表示居中，宽高为 0 表示使用 XAML 默认值
            public double? window_left { get; set; }
            public double? window_top { get; set; }
            public double window_width { get; set; } = 520;
            public double window_height { get; set; } = 600;
            public bool window_maximized { get; set; }
            // 左侧导航栏宽度（可拖动调整并记忆）
            public double nav_width { get; set; } = 186;
            // 左侧导航分区顺序（速记笔记 / 便签 / 待办，可拖动调整并记忆）
            public string nav_section_order { get; set; } = "date,sticky,todo";
            // 窗口是否置顶（记忆用户上次选择，取消置顶后重启不再恢复置顶）
            public bool window_pinned { get; set; } = true;
            // 多套自定义编号规则 + 当前启用的索引
            public List<NumberRule> number_rules { get; set; } = NumberRule.DefaultRules();
            public int active_rule { get; set; } = 0;
            // 应用锁（PIN 哈希：sha256(salt + ":" + pin)）与飞牛端 settings 互通字段
            public bool app_lock_enabled { get; set; } = false;
            public string app_lock_salt { get; set; } = "";
            public string app_lock_hash { get; set; } = "";
            // 离开便签/速记后自动重新锁定的时间（分钟，最小 1，默认 5）；飞牛端 settings 互通字段
            public int autolock_minutes { get; set; } = 5;

            /// <summary>规范化自动锁定时长：非法值回退 5，最小 1 分钟，最大 1440 分钟。</summary>
            public static int NormalizeAutoLock(int v)
            {
                if (v <= 0) return 5;
                return Math.Max(1, Math.Min(1440, v));
            }

            /// <summary>规范化左侧导航栏宽度：非法值回退 186，最小 160，最大 460（窗口内再按编辑区最小宽度收缩）。</summary>
            public static double NormalizeNavWidth(double v)
            {
                if (double.IsNaN(v) || double.IsInfinity(v) || v <= 0) return 186;
                return Math.Max(160, Math.Min(460, v));
            }

            /// <summary>规范化侧栏分区顺序：只允许 date/sticky/todo，每项各出现一次，缺失项按默认顺序补全。</summary>
            public static string NormalizeNavSectionOrder(string value)
            {
                string[] valid = { "date", "sticky", "todo" };
                var list = new List<string>();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    foreach (string raw in value.Split(','))
                    {
                        string k = (raw ?? "").Trim().ToLowerInvariant();
                        if (Array.IndexOf(valid, k) >= 0 && !list.Contains(k)) list.Add(k);
                    }
                }
                foreach (string k in valid)
                    if (!list.Contains(k)) list.Add(k);
                return string.Join(",", list);
            }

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

        /// <summary>当前运行使用的设置（供不带 Settings 参数的读写方法写入/校验创建人）。</summary>
        public static Settings ActiveSettings { get; set; }

        public static string NormalizeCreator(string v) { return (v ?? "").Trim(); }

        public static string NormalizeKey(string v) { return (v ?? "").Trim(); }

        /// <summary>访问密钥格式：24 位字母数字（与飞牛端生成的强密钥一致）。</summary>
        public static bool IsValidSyncKey(string key)
        {
            key = NormalizeKey(key);
            if (key.Length != 24) return false;
            foreach (char ch in key)
            {
                bool ok = (ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9');
                if (!ok) return false;
            }
            return true;
        }

        private const string SyncKeySalt = "DailyNote.SyncKey.2026";

        /// <summary>.hx 内 key 字段的密钥指纹：sha256(SyncKeySalt + ":" + 密钥) 前 32 位十六进制（与飞牛端一致，不存明文）。</summary>
        public static string KeyVerifier(string key)
        {
            key = NormalizeKey(key);
            if (key.Length == 0) return "";
            return DnCrypto.Sha256Hex(SyncKeySalt + ":" + key).Substring(0, 32);
        }

        /// <summary>取设置（为空时取当前活动设置）对应的密钥指纹。</summary>
        public static string KeyVerifierFor(Settings s)
        {
            string key = s != null ? s.sync_key : (ActiveSettings != null ? ActiveSettings.sync_key : "");
            return KeyVerifier(key);
        }

        private static bool KeyMatches(string fileKey)
        {
            fileKey = (fileKey ?? "").Trim();
            if (fileKey.Length == 0) return true;   // 旧版文件没有 key 字段：兼容读取，飞牛端同步时会补写
            string expect = KeyVerifierFor(null);
            return expect.Length > 0 && string.Equals(fileKey, expect, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>按访问密钥在数据文件夹中扫描 .hx，识别所属创建人（同步账号）。</summary>
        public class KeyCheckResult
        {
            public string creator = "";
            public int matched;
            public int legacy;
            public int mismatched;
            public string error = "";
        }

        public static KeyCheckResult CheckKeyInFolder(Settings s)
        {
            var res = new KeyCheckResult();
            string expect = KeyVerifierFor(s);
            if (expect.Length == 0) return res;
            try
            {
                string dir = GetDataFolder(s);
                if (!Directory.Exists(dir)) return res;
                foreach (string path in Directory.EnumerateFiles(dir, "*.hx"))
                {
                    string content;
                    try { content = File.ReadAllText(path, Encoding.UTF8); } catch { continue; }
                    string[] lines = content.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    if (lines.Length >= 2 && lines[0] == HxCrypto.Magic)
                    {
                        // HXNOTE2 加密文件：只看明文头里的密钥指纹（不触发 PBKDF2 解密）
                        if (!HxCrypto.TryReadHeader(content, out var hdr)) continue;
                        string fk = (hdr.key ?? "").Trim();
                        string fc = NormalizeCreator(hdr.creator);
                        if (fk.Length == 0) { res.legacy++; continue; }
                        if (string.Equals(fk, expect, StringComparison.OrdinalIgnoreCase))
                        {
                            res.matched++;
                            if (res.creator.Length == 0 && fc.Length > 0) res.creator = fc;
                        }
                        else res.mismatched++;
                        continue;
                    }
                    var d = HxDecode(path, s);
                    if (d == null) continue;
                    string k;
                    d.TryGetValue("key", out k);
                    k = (k ?? "").Trim();
                    if (k.Length == 0) { res.legacy++; continue; }
                    if (string.Equals(k, expect, StringComparison.OrdinalIgnoreCase))
                    {
                        res.matched++;
                        if (res.creator.Length == 0)
                        {
                            string co;
                            d.TryGetValue("creator", out co);
                            res.creator = NormalizeCreator(co);
                        }
                    }
                    else res.mismatched++;
                }
            }
            catch (Exception ex) { res.error = ex.Message; }
            return res;
        }

        /// <summary>按访问密钥自动识别同步账号（创建人）；未识别到返回空串。</summary>
        public static string DetectCreatorByKey(Settings s)
        {
            try
            {
                var r = CheckKeyInFolder(s);
                return r.matched > 0 && !string.IsNullOrEmpty(r.creator) ? r.creator : "";
            }
            catch { return ""; }
        }

        /// <summary>当前应写入 .hx 的创建人：优先传入设置，其次当前活动设置。</summary>
        public static string CreatorFor(Settings s)
        {
            string c = NormalizeCreator(s != null ? s.sync_creator : (ActiveSettings != null ? ActiveSettings.sync_creator : ""));
            return c;
        }

        public static string CreatorFolderName(string creator)
        {
            string c = NormalizeCreator(creator);
            if (string.IsNullOrEmpty(c)) return "";
            foreach (char ch in Path.GetInvalidFileNameChars()) c = c.Replace(ch, '_');
            c = c.Replace('/', '_').Replace('\\', '_').Trim().TrimEnd('.');
            return string.IsNullOrEmpty(c) ? "local" : c;
        }

        private static bool OwnedByCreator(string creator, string mine)
        {
            // 旧文件没有创建人：允许作为历史数据读取；一旦有创建人，则仅创建人一致才可见。
            string co = NormalizeCreator(creator);
            string me = NormalizeCreator(mine);
            if (string.IsNullOrEmpty(me)) return true;
            if (string.IsNullOrEmpty(co)) return true;
            return string.Equals(co, me, StringComparison.OrdinalIgnoreCase);
        }

        private static bool OwnedByMe(Dictionary<string, string> hx)
        {
            if (hx == null) return false;
            string creator;
            hx.TryGetValue("creator", out creator);
            if (!OwnedByCreator(creator, CreatorFor(null))) return false;
            string k;
            hx.TryGetValue("key", out k);
            return KeyMatches(k);
        }

        private static bool DocKeyMatches(JsonElement root)
        {
            if (root.ValueKind != JsonValueKind.Object) return false;
            string k = "";
            if (root.TryGetProperty("key", out var kv) && kv.ValueKind == JsonValueKind.String)
                k = (kv.GetString() ?? "").Trim();
            return KeyMatches(k);
        }

        private static bool IsOwnedHxFile(string path)
        {
            var d = HxDecode(path);
            return d != null && OwnedByMe(d);
        }

        private static bool DocOwnedByMe(JsonDocument doc)
        {
            if (doc == null || doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            string creator = "";
            if (doc.RootElement.TryGetProperty("creator", out var c) && c.ValueKind == JsonValueKind.String)
                creator = c.GetString() ?? "";
            return OwnedByCreator(creator, CreatorFor(null)) && DocKeyMatches(doc.RootElement);
        }

        /// <summary>创建人文件名前缀（如 用户名_）：共享文件夹内文件名带用户名，避免多账号重名覆盖。</summary>
        private static string CreatorPrefix(string creator)
        {
            string c = CreatorFolderName(creator);
            return string.IsNullOrEmpty(c) ? "" : c + "_";
        }

        /// <summary>去掉创建人文件名前缀得到逻辑名（2026-12-24 / stickies）；不属于当前创建人返回 null。</summary>
        private static string StripCreatorPrefix(string nameNoExt, string creator)
        {
            string p = CreatorPrefix(creator);
            if (string.IsNullOrEmpty(p)) return nameNoExt;
            if (nameNoExt.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                return nameNoExt.Substring(p.Length);
            return null;
        }

        private static readonly HashSet<string> _namingMigrated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 统一到「扁平目录 + 用户名_文件名」布局：
        /// 1) 1.0.9-13 写的 &lt;目录&gt;/&lt;用户名&gt;/xxx.hx 改名为 &lt;目录&gt;/&lt;用户名&gt;_xxx.hx；
        /// 2) 根目录旧的无前缀 .hx（无创建人或创建人一致）改名为 &lt;用户名&gt;_xxx.hx。
        /// 每个目录只执行一次；目标已存在时保留目标文件。
        /// </summary>
        private static void MigrateToCreatorNaming(string baseDir, string creator)
        {
            string c = CreatorFolderName(creator);
            if (string.IsNullOrEmpty(c)) return;
            string key = baseDir + "|" + c;
            lock (_namingMigrated)
            {
                if (_namingMigrated.Contains(key)) return;
                _namingMigrated.Add(key);
            }
            try
            {
                string sub = Path.Combine(baseDir, c);
                if (Directory.Exists(sub))
                {
                    foreach (string src in Directory.GetFiles(sub, "*.hx"))
                    {
                        string logical = Path.GetFileNameWithoutExtension(src);
                        if (!(logical == "stickies" || IsNoteKey(logical))) continue;
                        string dst = Path.Combine(baseDir, c + "_" + logical + ".hx");
                        try { if (!File.Exists(dst)) File.Move(src, dst); } catch { }
                    }
                    try
                    {
                        if (Directory.GetFileSystemEntries(sub).Length == 0) Directory.Delete(sub);
                    }
                    catch { }
                }
                foreach (string src in Directory.GetFiles(baseDir, "*.hx"))
                {
                    string name = Path.GetFileNameWithoutExtension(src);
                    if (name.StartsWith(c + "_", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!(name == "stickies" || IsNoteKey(name))) continue;
                    string dst = Path.Combine(baseDir, c + "_" + name + ".hx");
                    if (File.Exists(dst)) continue;
                    string co = "";
                    try
                    {
                        var d = HxDecode(src);
                        if (d == null) continue;
                        d.TryGetValue("creator", out co);
                    }
                    catch { continue; }
                    if (!OwnedByCreator(co, creator)) continue;
                    try { File.Move(src, dst); } catch { }
                }
            }
            catch { }
        }

        /// <summary>列出目录中属于当前创建人的 .hx：(逻辑名, 物理路径)。</summary>
        private static List<KeyValuePair<string, string>> EnumerateOwnedHx(string dir, string creator)
        {
            var list = new List<KeyValuePair<string, string>>();
            try
            {
                foreach (string path in Directory.EnumerateFiles(dir, "*.hx"))
                {
                    string name = Path.GetFileNameWithoutExtension(path);
                    string logical = StripCreatorPrefix(name, creator);
                    if (logical == null || !IsNoteKey(logical)) continue;
                    if (!IsOwnedHxFile(path)) continue;
                    list.Add(new KeyValuePair<string, string>(logical, path));
                }
            }
            catch { }
            return list;
        }

        /// <summary>Windows 多用户隔离：每个系统账号有独立的配置目录（LocalAppData 本身按用户隔离）。</summary>
        private static string UserConfigDir()
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DailyNoteWPF");
                Directory.CreateDirectory(dir);
                return dir;
            }
            catch { return Dir; }
        }

        private static string SafeUserName()
        {
            string u = Environment.UserName;
            if (string.IsNullOrWhiteSpace(u)) u = "default";
            foreach (char c in Path.GetInvalidFileNameChars()) u = u.Replace(c, '_');
            return u.Trim();
        }

        /// <summary>配置文件按 Windows 账号隔离；首次升级时从程序目录的旧 settings.json 复制一份。</summary>
        public static string SettingsPath
        {
            get
            {
                string p = Path.Combine(UserConfigDir(), "settings.json");
                try
                {
                    if (!File.Exists(p))
                    {
                        string old = Path.Combine(Dir, "settings.json");
                        if (File.Exists(old)) File.Copy(old, p, false);
                    }
                }
                catch { }
                return p;
            }
        }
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
            string baseDir = null;
            string p = s == null ? null : s.data_folder;
            if (!string.IsNullOrWhiteSpace(p))
            {
                try
                {
                    Directory.CreateDirectory(p);
                    baseDir = Path.GetFullPath(p);
                }
                catch { }
            }
            if (baseDir == null)
            {
                // 默认：安装目录下 DailyNotes\<Windows 用户名>，不同系统账号互不可见；
                // 老用户旧共享数据一次性迁移给首个访问的账号，之后不再迁移。
                string shared = Path.Combine(Dir, DefaultDataFolderName);
                try
                {
                    MigrateLegacyDataToDefault(shared);
                    string userDir = Path.Combine(shared, SafeUserName());
                    MigrateSharedDataToUser(userDir, shared);
                    Directory.CreateDirectory(userDir);
                    baseDir = userDir;
                }
                catch { baseDir = Dir; }
            }
            // 配置了同步账号（创建人）时，仍直接使用所选文件夹（不再建子目录）：
            // 文件命名为 <创建人>_<原名>.hx（如 用户名_2026-12-24.hx、用户名_stickies.hx），
            // 与飞牛端共享文件夹里的命名规则一致，多账号在同一文件夹内互不覆盖、互不可见。
            string creator = CreatorFolderName(s == null ? "" : s.sync_creator);
            if (!string.IsNullOrEmpty(creator)) MigrateToCreatorNaming(baseDir, creator);
            return baseDir;
        }

        /// <summary>把旧版共享的 DailyNotes 根目录数据一次性迁移到首个访问账号的子目录。</summary>
        private static void MigrateSharedDataToUser(string userDir, string shared)
        {
            string marker = Path.Combine(shared, ".users_migrated");
            if (File.Exists(marker)) return;
            try
            {
                Directory.CreateDirectory(userDir);
                bool targetHasData = false;
                foreach (string _ in Directory.EnumerateFiles(userDir, "*.hx")) { targetHasData = true; break; }
                if (!targetHasData)
                {
                    foreach (string src in Directory.EnumerateFiles(shared))
                    {
                        string name = Path.GetFileName(src);
                        if (name.StartsWith(".") || name.EndsWith(".tmp") || name.EndsWith(".hxbak")) continue;
                        if (!(name.EndsWith(".hx") || name == "stickies.hx" || name == "data.txt" || name == ".caret.json")) continue;
                        string dst = Path.Combine(userDir, name);
                        if (!File.Exists(dst)) File.Move(src, dst);
                    }
                }
                File.WriteAllText(marker, SafeUserName(), new UTF8Encoding(false));
            }
            catch { }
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
                string creator = CreatorFolderName(CreatorFor(s));
                foreach (var kv in EnumerateOwnedHx(GetDataFolder(s), creator))
                {
                    string name = kv.Key;
                    if (DateOfKey(name).Date != date.Date) continue;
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
                File.WriteAllText(path, HxEncode("", "", NextUpdated(), "", CreatorFor(s), s),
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
                string creator = CreatorFolderName(CreatorFor(s));
                foreach (var kv in EnumerateOwnedHx(GetDataFolder(s), creator))
                {
                    string name = kv.Key;
                    if (name == oldKey || DateOfKey(name).Date != newDate.Date) continue;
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
            string baseName = Path.GetFileNameWithoutExtension(txtPath);
            string prefix = CreatorPrefix(CreatorFor(null));
            return Path.Combine(Path.GetDirectoryName(txtPath),
                prefix + baseName + ".hx");
        }

        private static void StampMeta(Dictionary<string, string> obj, string creator, Settings s = null)
        {
            string c = NormalizeCreator(string.IsNullOrEmpty(creator) ? CreatorFor(s) : creator);
            if (!string.IsNullOrEmpty(c)) obj["creator"] = c;
            string kv = KeyVerifierFor(s);
            if (kv.Length > 0) obj["key"] = kv;
        }

        private static string HxEncode(string html, string text, string updated, string rich, string creator = null, Settings s = null)
        {
            var obj = new Dictionary<string, string>
            {
                { "html", html ?? "" },
                { "text", text ?? "" },
                { "updated", updated ?? "" },
                { "rich", rich ?? "" }
            };
            StampMeta(obj, creator, s);
            return HxEncodeJson(JsonSerializer.Serialize(obj), s);
        }

        /// <summary>当前应使用的有效访问密钥（未配置或格式不对返回空串）。</summary>
        private static string KeyForSettings(Settings s)
        {
            string key = NormalizeKey(s != null ? s.sync_key : (ActiveSettings != null ? ActiveSettings.sync_key : ""));
            return IsValidSyncKey(key) ? key : "";
        }

        /// <summary>
        /// 把任意 JSON 字符串封装成 .hx：
        /// 配置了访问密钥 → HXNOTE2（访问密钥派生密钥真正加密，文件内只有密文与明文头元数据）；
        /// 未配置密钥 → 兼容旧行为 HXNOTE1（固定 XOR 编码，非加密）。
        /// </summary>
        private static string HxEncodeJson(string json, Settings s = null)
        {
            Settings es = s ?? ActiveSettings;
            string key = KeyForSettings(es);
            if (key.Length > 0)
            {
                string creator = CreatorFor(es);
                string updated = "";
                try
                {
                    using var doc = JsonDocument.Parse(json ?? "{}");
                    if (doc.RootElement.ValueKind == JsonValueKind.Object)
                    {
                        if (doc.RootElement.TryGetProperty("creator", out var c) && c.ValueKind == JsonValueKind.String)
                        {
                            string cv = NormalizeCreator(c.GetString());
                            if (cv.Length > 0) creator = cv;
                        }
                        if (doc.RootElement.TryGetProperty("updated", out var u) && u.ValueKind == JsonValueKind.String)
                            updated = u.GetString() ?? "";
                    }
                }
                catch { }
                return HxCrypto.Encrypt(json ?? "{}", creator, key, updated);
            }
            byte[] raw = new UTF8Encoding(false).GetBytes(json ?? "{}");
            byte[] enc = new byte[raw.Length];
            for (int i = 0; i < raw.Length; i++) enc[i] = (byte)(raw[i] ^ HxKey[i % HxKey.Length]);
            return HxMagic + "\n" + Convert.ToBase64String(enc) + "\n";
        }

        /// <summary>读出 .hx 的明文 JSON 字符串（HXNOTE2 用访问密钥解密，HXNOTE1 兼容旧解码）；失败返回 null。</summary>
        private static string HxReadPlainJson(string path, Settings s = null)
        {
            try
            {
                if (!File.Exists(path)) return null;
                string content = File.ReadAllText(path, Encoding.UTF8);
                string[] lines = content.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length < 2) return null;
                if (lines[0] == HxCrypto.Magic)
                {
                    string key = KeyForSettings(s);
                    if (key.Length == 0) return null;
                    return HxCrypto.Decrypt(content, key);
                }
                if (lines[0] != HxMagic) return null;
                var sb = new StringBuilder();
                for (int i = 1; i < lines.Length; i++) sb.Append(lines[i]);
                byte[] enc = Convert.FromBase64String(sb.ToString());
                byte[] raw = new byte[enc.Length];
                for (int i = 0; i < enc.Length; i++) raw[i] = (byte)(enc[i] ^ HxKey[i % HxKey.Length]);
                return Encoding.UTF8.GetString(raw);
            }
            catch { return null; }
        }

        /// <summary>
        /// 跨端同步时间戳（Lamport 逻辑时钟）：Windows / 飞牛 NAS / 手机之间时钟可能有偏差，
        /// 新写入的 updated 必须严格大于当前已有的 updated，否则较慢一端（或较慢设备）的修改会被判旧丢弃。
        /// </summary>
        public static string NextUpdated(string prev = null, params string[] more)
        {
            DateTime now = DateTime.Now;
            DateTime best = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second);
            if (!string.IsNullOrEmpty(prev)) BumpFrom(prev, ref best);
            if (more != null)
                foreach (string s in more) BumpFrom(s, ref best);
            return best.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
        }

        private static void BumpFrom(string candidate, ref DateTime best)
        {
            if (string.IsNullOrEmpty(candidate)) return;
            string s = candidate.Length >= 19 ? candidate.Substring(0, 19) : candidate;
            DateTime t;
            if (DateTime.TryParseExact(s, "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out t))
            {
                if (t >= best) best = t.AddSeconds(1);
            }
        }

        /// <summary>只读 .hx 的 updated（HXNOTE2 读明文头，不触发解密；旧格式回退解码）。</summary>
        private static string PeekHxUpdated(string hxPath)
        {
            try
            {
                if (string.IsNullOrEmpty(hxPath) || !File.Exists(hxPath)) return "";
                string content = File.ReadAllText(hxPath, Encoding.UTF8);
                if (content.StartsWith(HxCrypto.Magic, StringComparison.Ordinal) &&
                    HxCrypto.TryReadHeader(content, out var hdr))
                {
                    return hdr.updated ?? "";
                }
                var d = HxDecode(hxPath);
                if (d != null && d.TryGetValue("updated", out var u)) return u ?? "";
            }
            catch { }
            return "";
        }

        /// <summary>读取任意 .hx 的 JSON 文档根节点；失败返回 null。</summary>
        private static JsonDocument HxDecodeDoc(string path, Settings s = null)
        {
            try
            {
                string json = HxReadPlainJson(path, s);
                if (json == null) return null;
                return JsonDocument.Parse(json);
            }
            catch { return null; }
        }

        /// <summary>读取 .hx 的 updated 时间戳（用于检测另一端是否改了同一天笔记）。</summary>
        public static string HxUpdated(string txtPath)
        {
            var d = HxDecode(HxPathFor(txtPath));
            if (d == null || !OwnedByMe(d)) return "";
            return d.TryGetValue("updated", out var u) ? u : "";
        }

        private static Dictionary<string, string> HxDecode(string path, Settings s = null)
        {
            try
            {
                string json = HxReadPlainJson(path, s);
                if (json == null) return null;
                using var doc = JsonDocument.Parse(json);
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
                string creator = CreatorFolderName(CreatorFor(s));
                var seen = new HashSet<string>();
                foreach (var kv in EnumerateOwnedHx(dir, creator))
                {
                    if (seen.Add(kv.Key)) result.Add(kv.Key);
                }
                // 旧 json/txt 只在不启用创建人前缀时兼容读取，避免把同目录其他账号的旧文件混进来
                if (string.IsNullOrEmpty(creator))
                {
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

        public static string LastWriteError = "";

        /// <summary>首次使用时把旧版 data.txt 的内容迁移到当天文件。</summary>
        public static bool EnsureTodayFile(Settings s, string path)
        {
            LastWriteError = "";
            try
            {
                string hx = HxPathFor(path);
                // .hx 是统一格式；已存在就直接使用
                if (HxDecode(hx) != null) return true;
                // 兼容旧版已有内容的 .txt，不覆盖
                if (File.Exists(path) && !string.IsNullOrWhiteSpace(LoadText(path))) return true;
                // 兼容尚未迁移的旧版：Web 只写 .json 时不要创建空文件覆盖它。
                string json = JsonPathFor(path);
                if (File.Exists(json) && !string.IsNullOrWhiteSpace(ReadJsonText(json)))
                    return true;
                string legacy = Path.Combine(Dir, "data.txt");
                if (string.IsNullOrWhiteSpace(s?.data_folder) && File.Exists(legacy))
                {
                    File.Copy(legacy, path, false);
                    return true;
                }
                // 直接创建空的 .hx（而不是空 .txt），这样当天的新速记会立即出现在侧栏列表并参与双端同步
                string dir = Path.GetDirectoryName(hx);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                if (!File.Exists(hx))
                    File.WriteAllText(hx, HxEncode("", "", NextUpdated(), "", CreatorFor(s), s), new UTF8Encoding(false));
                return true;
            }
            catch (Exception ex) { LastWriteError = ex.Message; return false; }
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
                    if (r.TryGetProperty("sync_creator", out var sc) && sc.ValueKind == JsonValueKind.String)
                        s.sync_creator = NormalizeCreator(sc.GetString());
                    if (r.TryGetProperty("sync_key", out var sk) && sk.ValueKind == JsonValueKind.String)
                        s.sync_key = NormalizeKey(sk.GetString());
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
                    if (r.TryGetProperty("nav_width", out var nw) && nw.ValueKind == JsonValueKind.Number &&
                        nw.TryGetDouble(out double nwValue))
                        s.nav_width = Settings.NormalizeNavWidth(nwValue);
                    if (r.TryGetProperty("nav_section_order", out var nso) && nso.ValueKind == JsonValueKind.String)
                        s.nav_section_order = Settings.NormalizeNavSectionOrder(nso.GetString());
                    if (r.TryGetProperty("window_pinned", out var wp) &&
                        (wp.ValueKind == JsonValueKind.True || wp.ValueKind == JsonValueKind.False))
                        s.window_pinned = wp.GetBoolean();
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
                    if (r.TryGetProperty("app_lock_enabled", out var le) &&
                        (le.ValueKind == JsonValueKind.True || le.ValueKind == JsonValueKind.False))
                        s.app_lock_enabled = le.GetBoolean();
                    if (r.TryGetProperty("app_lock_salt", out var ls) && ls.ValueKind == JsonValueKind.String)
                        s.app_lock_salt = ls.GetString() ?? "";
                    if (r.TryGetProperty("app_lock_hash", out var lh) && lh.ValueKind == JsonValueKind.String)
                        s.app_lock_hash = lh.GetString() ?? "";
                    if (s.app_lock_enabled && string.IsNullOrEmpty(s.app_lock_hash)) s.app_lock_enabled = false;
                    if (r.TryGetProperty("autolock_minutes", out var al) && al.ValueKind == JsonValueKind.Number &&
                        al.TryGetInt32(out var alv))
                        s.autolock_minutes = Settings.NormalizeAutoLock(alv);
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
            if (hxData != null && !OwnedByMe(hxData)) hxData = null;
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
                                        HxEncode(newHtml, newText, newUpdated, richB64, CreatorFor(null)), new UTF8Encoding(false));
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
            LastWriteError = "";
            try
            {
                string text = RichText.GetText(doc);
                // 图片/富文本统一以 base64 data URI 写进 html 字段，两端都从 html 还原。
                string html = RichText.ToHtml(doc);
                // 不再写 rich：图片已在 html 里，再写一份 WPF 私有包会让文件体积翻倍且两端不同步。
                string richB64 = "";
                string dir = Path.GetDirectoryName(txtPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(HxPathFor(txtPath),
                    HxEncode(html, text, NextUpdated(PeekHxUpdated(HxPathFor(txtPath))), richB64, CreatorFor(null)), new UTF8Encoding(false));
                BackupLegacy(txtPath);
            }
            catch (Exception ex) { LastWriteError = ex.Message; }
        }

        /// <summary>笔记锁状态：是否单独加密 + 密文 + updated。</summary>
        public class NoteMeta
        {
            public bool locked;
            public string cipher = "";
            public string updated = "";
        }

        /// <summary>读取 .hx 的加密状态（不解析正文）。</summary>
        public static NoteMeta ReadNoteMeta(string txtPath)
        {
            var meta = new NoteMeta();
            var hx = HxDecode(HxPathFor(txtPath));
            if (hx == null || !OwnedByMe(hx)) return meta;
            if (hx.TryGetValue("updated", out var u)) meta.updated = u ?? "";
            if (hx.TryGetValue("enc", out var e) && e == "1" && hx.TryGetValue("cipher", out var c) && !string.IsNullOrEmpty(c))
            {
                meta.locked = true;
                meta.cipher = c;
            }
            return meta;
        }

        /// <summary>保存单独加密的笔记：正文只存客户端密文，与飞牛 Web 端 write_locked_note 格式一致。</summary>
        public static void SaveLockedDocument(string txtPath, string cipher)
        {
            LastWriteError = "";
            try
            {
                string updated = NextUpdated(PeekHxUpdated(HxPathFor(txtPath)));
                string creator = CreatorFor(null);
                string kv = KeyVerifierFor(null);
                var obj = new Dictionary<string, string>
                {
                    { "html", "" }, { "text", "" }, { "updated", updated },
                    { "rich", "" }, { "enc", "1" }, { "cipher", cipher ?? "" }
                };
                if (!string.IsNullOrEmpty(creator)) obj["creator"] = creator;
                if (kv.Length > 0) obj["key"] = kv;
                string dir = Path.GetDirectoryName(txtPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(HxPathFor(txtPath), HxEncodeJson(JsonSerializer.Serialize(obj)),
                    new UTF8Encoding(false));
                BackupLegacy(txtPath);
            }
            catch (Exception ex) { LastWriteError = ex.Message; }
        }

        // ===== 便签：多个命名便签，独立于每日速记，两端共用 stickies.hx 整体同步 =====
        public class Sticky
        {
            public string id { get; set; } = "";
            public string name { get; set; } = "未命名便签";
            public string html { get; set; } = "";
            public string text { get; set; } = "";
            public string updated { get; set; } = "";
            public bool locked { get; set; } = false;
            public string cipher { get; set; } = "";
            public bool pinned { get; set; } = false;   // 置顶便签排在列表最前
        }

        private static string StickiesPath(Settings s)
        {
            return Path.Combine(GetDataFolder(s), CreatorPrefix(CreatorFor(s)) + "stickies.hx");
        }

        /// <summary>读取所有便签；文件不存在返回空列表。</summary>
        public static List<Sticky> LoadStickies(Settings s)
        {
            var result = new List<Sticky>();
            try
            {
                using var doc = HxDecodeDoc(StickiesPath(s), s);
                if (doc == null || doc.RootElement.ValueKind != JsonValueKind.Object) return result;
                if (!OwnedByCreator(doc.RootElement.TryGetProperty("creator", out var cc) && cc.ValueKind == JsonValueKind.String ? cc.GetString() : "", CreatorFor(s)))
                    return result;
                if (!DocKeyMatches(doc.RootElement)) return result;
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
                    if (el.TryGetProperty("locked", out var lk) &&
                        (lk.ValueKind == JsonValueKind.True || lk.ValueKind == JsonValueKind.False))
                        st.locked = lk.GetBoolean();
                    if (el.TryGetProperty("cipher", out var cp) && cp.ValueKind == JsonValueKind.String)
                        st.cipher = cp.GetString() ?? "";
                    if (el.TryGetProperty("pinned", out var pn) &&
                        (pn.ValueKind == JsonValueKind.True || pn.ValueKind == JsonValueKind.False))
                        st.pinned = pn.GetBoolean();
                    if (st.locked && string.IsNullOrEmpty(st.cipher)) st.locked = false;
                    result.Add(st);
                }
            }
            catch { }
            return result;
        }

        /// <summary>整体保存便签列表（含顶层 updated 用于跨端同步）。</summary>
        public static string SaveStickies(Settings s, List<Sticky> items)
        {
            string updated = "";
            try
            {
                // 与磁盘现有便签按 id 合并：同一份列表中，若某条便签磁盘上的 updated 比内存里的新
                // （例如飞牛端刚改过这条、或刚插入了音频），保留磁盘那份，避免整表覆盖把对端新内容冲掉。
                // 内存列表里已不存在的便签视为删除，不再保留。
                items = items ?? new List<Sticky>();
                try
                {
                    var disk = LoadStickies(s);
                    if (disk != null && disk.Count > 0)
                    {
                        var diskById = new Dictionary<string, Sticky>();
                        foreach (var d in disk) if (!string.IsNullOrEmpty(d.id)) diskById[d.id] = d;
                        for (int i = 0; i < items.Count; i++)
                        {
                            Sticky d;
                            if (string.IsNullOrEmpty(items[i].id) || !diskById.TryGetValue(items[i].id, out d)) continue;
                            bool hasBody = (d.locked && !string.IsNullOrEmpty(d.cipher)) || !string.IsNullOrEmpty(d.html) || !string.IsNullOrEmpty(d.text);
                            if (hasBody && !string.IsNullOrEmpty(d.updated) &&
                                string.CompareOrdinal(d.updated, items[i].updated ?? "") > 0)
                            {
                                items[i] = d; // 写盘与内存都用较新的一份
                            }
                        }
                    }
                }
                catch { }
                var updatedCands = new List<string>();
                foreach (var it in items) if (it != null && !string.IsNullOrEmpty(it.updated)) updatedCands.Add(it.updated);
                // 顶层 updated 同样严格大于便签文件原值与所有条目时间戳，避免时钟偏差导致另一端不刷新
                updated = NextUpdated(PeekHxUpdated(StickiesPath(s)), updatedCands.ToArray());
                var root = new Dictionary<string, object>
                {
                    { "stickies", items },
                    { "updated", updated }
                };
                string creator = CreatorFor(s);
                if (!string.IsNullOrEmpty(creator)) root["creator"] = creator;
                string kv = KeyVerifierFor(s);
                if (kv.Length > 0) root["key"] = kv;
                string dir = GetDataFolder(s);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(StickiesPath(s), HxEncodeJson(JsonSerializer.Serialize(root), s), new UTF8Encoding(false));
            }
            catch { }
            return updated;
        }

        /// <summary>读取便签顶层 updated 时间戳（跨端检测是否变化）。</summary>
        public static string StickiesUpdated(Settings s)
        {
            try
            {
                using var doc = HxDecodeDoc(StickiesPath(s), s);
                if (doc == null || !DocOwnedByMe(doc)) return "";
                if (doc.RootElement.TryGetProperty("updated", out var u) && u.ValueKind == JsonValueKind.String)
                    return u.GetString() ?? "";
            }
            catch { }
            return "";
        }

        // ===== 待办：多个待办页面，独立于速记/便签，两端共用 todos.hx 整体同步 =====
        public class TodoItem
        {
            public string id { get; set; } = "";
            public string text { get; set; } = "";
            public bool done { get; set; } = false;
            public string doneAt { get; set; } = "";
            public string remindAt { get; set; } = "";   // 本地时间 yyyy-MM-ddTHH:mm
            public bool reminded { get; set; } = false;
            public string created { get; set; } = "";
            public string updated { get; set; } = "";
        }

        public class TodoPage
        {
            public string id { get; set; } = "";
            public string name { get; set; } = "未命名待办";
            public List<TodoItem> items { get; set; } = new List<TodoItem>();
            public string updated { get; set; } = "";
        }

        private static string TodosPath(Settings s)
        {
            return Path.Combine(GetDataFolder(s), CreatorPrefix(CreatorFor(s)) + "todos.hx");
        }

        private static string TodoStr(JsonElement el, string name)
        {
            return el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : "";
        }

        private static bool TodoBool(JsonElement el, string name)
        {
            return el.TryGetProperty(name, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False) && v.GetBoolean();
        }

        /// <summary>读取所有待办页面；文件不存在返回空列表。</summary>
        public static List<TodoPage> LoadTodos(Settings s)
        {
            var result = new List<TodoPage>();
            try
            {
                using var doc = HxDecodeDoc(TodosPath(s), s);
                if (doc == null || doc.RootElement.ValueKind != JsonValueKind.Object) return result;
                if (!OwnedByCreator(TodoStr(doc.RootElement, "creator"), CreatorFor(s))) return result;
                if (!DocKeyMatches(doc.RootElement)) return result;
                if (!doc.RootElement.TryGetProperty("todos", out var arr) || arr.ValueKind != JsonValueKind.Array)
                    return result;
                foreach (var pe in arr.EnumerateArray())
                {
                    if (pe.ValueKind != JsonValueKind.Object) continue;
                    var page = new TodoPage
                    {
                        id = TodoStr(pe, "id"),
                        name = TodoStr(pe, "name"),
                        updated = TodoStr(pe, "updated")
                    };
                    if (string.IsNullOrEmpty(page.id)) continue;
                    if (string.IsNullOrEmpty(page.name)) page.name = "未命名待办";
                    if (pe.TryGetProperty("items", out var itemsEl) && itemsEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var ie in itemsEl.EnumerateArray())
                        {
                            if (ie.ValueKind != JsonValueKind.Object) continue;
                            var it = new TodoItem
                            {
                                id = TodoStr(ie, "id"),
                                text = TodoStr(ie, "text"),
                                done = TodoBool(ie, "done"),
                                doneAt = TodoStr(ie, "doneAt"),
                                remindAt = TodoStr(ie, "remindAt"),
                                reminded = TodoBool(ie, "reminded"),
                                created = TodoStr(ie, "created"),
                                updated = TodoStr(ie, "updated")
                            };
                            if (string.IsNullOrEmpty(it.id))
                                it.id = "ti_" + DnCrypto.Sha256Hex((it.text ?? "") + (it.created ?? "")).Substring(0, 16);
                            if (string.IsNullOrWhiteSpace(it.text) && string.IsNullOrEmpty(it.remindAt) && !it.done) continue;
                            page.items.Add(it);
                        }
                    }
                    result.Add(page);
                }
            }
            catch { }
            return result;
        }

        /// <summary>整体保存待办页面列表（含顶层 updated 用于跨端同步）。</summary>
        public static string SaveTodos(Settings s, List<TodoPage> pages)
        {
            string updated = "";
            try
            {
                pages = pages ?? new List<TodoPage>();
                // 与磁盘现有页面按 id 合并：磁盘上更新的同一页保留磁盘那份，避免整表覆盖把对端新改动冲掉。
                try
                {
                    var disk = LoadTodos(s);
                    if (disk != null && disk.Count > 0)
                    {
                        var diskById = new Dictionary<string, TodoPage>();
                        foreach (var d in disk) if (!string.IsNullOrEmpty(d.id)) diskById[d.id] = d;
                        for (int i = 0; i < pages.Count; i++)
                        {
                            TodoPage d;
                            if (string.IsNullOrEmpty(pages[i].id) || !diskById.TryGetValue(pages[i].id, out d)) continue;
                            if (!string.IsNullOrEmpty(d.updated) &&
                                string.CompareOrdinal(d.updated, pages[i].updated ?? "") > 0)
                            {
                                pages[i] = d;
                            }
                        }
                    }
                }
                catch { }
                var updatedCands = new List<string>();
                foreach (var pg in pages)
                {
                    if (pg == null) continue;
                    if (string.IsNullOrEmpty(pg.id)) pg.id = "td_" + Guid.NewGuid().ToString("N").Substring(0, 14);
                    if (string.IsNullOrEmpty(pg.name)) pg.name = "未命名待办";
                    pg.items ??= new List<TodoItem>();
                    if (!string.IsNullOrEmpty(pg.updated)) updatedCands.Add(pg.updated);
                    foreach (var it in pg.items)
                    {
                        if (it == null) continue;
                        if (string.IsNullOrEmpty(it.id)) it.id = "ti_" + Guid.NewGuid().ToString("N").Substring(0, 14);
                        if (!string.IsNullOrEmpty(it.updated)) updatedCands.Add(it.updated);
                    }
                }
                pages.RemoveAll(x => x == null);
                updated = NextUpdated(PeekHxUpdated(TodosPath(s)), updatedCands.ToArray());
                var root = new Dictionary<string, object>
                {
                    { "todos", pages },
                    { "updated", updated }
                };
                string creator = CreatorFor(s);
                if (!string.IsNullOrEmpty(creator)) root["creator"] = creator;
                string kv = KeyVerifierFor(s);
                if (kv.Length > 0) root["key"] = kv;
                string dir = GetDataFolder(s);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(TodosPath(s), HxEncodeJson(JsonSerializer.Serialize(root), s), new UTF8Encoding(false));
            }
            catch { }
            return updated;
        }

        /// <summary>读取待办顶层 updated 时间戳（跨端检测是否变化）。</summary>
        public static string TodosUpdated(Settings s)
        {
            try
            {
                using var doc = HxDecodeDoc(TodosPath(s), s);
                if (doc == null || !DocOwnedByMe(doc)) return "";
                if (doc.RootElement.TryGetProperty("updated", out var u) && u.ValueKind == JsonValueKind.String)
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
                    var hd = HxDecode(HxPathFor(txtPath), s);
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
            string c = CreatorFolderName(CreatorFor(s));
            string name = string.IsNullOrEmpty(c) ? ".caret.json" : ".caret_" + c + ".json";
            return Path.Combine(GetDataFolder(s), name);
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

        // ===== 数据备份（.dnbak，与飞牛 Web 端 /api/backup/export|import 完全互通） =====
        public static string ExportBackup(Settings s)
        {
            var notes = new List<Dictionary<string, object>>();
            foreach (string key in ListRecordedKeys(s))
            {
                string txtPath = FilePathFor(s, key);
                var hx = HxDecode(HxPathFor(txtPath), s);
                if (hx == null) continue;
                var item = new Dictionary<string, object>();
                item["date"] = key;
                string updated = hx.TryGetValue("updated", out var u) ? (u ?? "") : "";
                item["updated"] = updated;
                if (hx.TryGetValue("enc", out var e) && e == "1" && hx.TryGetValue("cipher", out var c) && !string.IsNullOrEmpty(c))
                {
                    item["html"] = "";
                    item["text"] = "";
                    item["locked"] = true;
                    item["cipher"] = c;
                }
                else
                {
                    item["html"] = hx.TryGetValue("html", out var h) ? (h ?? "") : "";
                    item["text"] = hx.TryGetValue("text", out var t) ? (t ?? "") : "";
                }
                notes.Add(item);
            }
            var stList = new List<Dictionary<string, object>>();
            foreach (var st in LoadStickies(s))
            {
                var d = new Dictionary<string, object>
                {
                    { "id", st.id }, { "name", st.name }, { "updated", st.updated }
                };
                if (st.locked && !string.IsNullOrEmpty(st.cipher))
                {
                    d["html"] = ""; d["text"] = "";
                    d["locked"] = true; d["cipher"] = st.cipher;
                }
                else
                {
                    d["html"] = st.html ?? ""; d["text"] = st.text ?? "";
                }
                stList.Add(d);
            }
            var tdList = new List<Dictionary<string, object>>();
            foreach (var pg in LoadTodos(s))
            {
                var items = new List<Dictionary<string, object>>();
                foreach (var it in pg.items ?? new List<TodoItem>())
                {
                    items.Add(new Dictionary<string, object>
                    {
                        { "id", it.id }, { "text", it.text }, { "done", it.done },
                        { "doneAt", it.doneAt ?? "" }, { "remindAt", it.remindAt ?? "" },
                        { "reminded", it.reminded }, { "created", it.created ?? "" }, { "updated", it.updated ?? "" }
                    });
                }
                tdList.Add(new Dictionary<string, object>
                {
                    { "id", pg.id }, { "name", pg.name }, { "updated", pg.updated ?? "" }, { "items", items }
                });
            }
            var root = new Dictionary<string, object>
            {
                { "format", "dailynote-backup" },
                { "version", 1 },
                { "exportedAt", DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss") },
                { "notes", notes },
                { "stickies", stList },
                { "todos", tdList }
            };
            return JsonSerializer.Serialize(root, new JsonSerializerOptions { WriteIndented = false });
        }

        public class BackupImportResult
        {
            public int added;
            public int updated;
            public int skipped;
            public int stickyAdded;
            public int stickyUpdated;
            public int todoAdded;
            public int todoUpdated;
            public string error = "";
        }

        private static void WritePlainNoteWithUpdated(string txtPath, string html, string text, string updated, string creator, Settings s = null)
        {
            string dir = Path.GetDirectoryName(txtPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(HxPathFor(txtPath), HxEncode(html ?? "", text ?? "", updated ?? "", "", creator, s),
                new UTF8Encoding(false));
            BackupLegacy(txtPath);
        }

        private static void WriteLockedNoteWithUpdated(string txtPath, string cipher, string updated, string creator, Settings s = null)
        {
            string dir = Path.GetDirectoryName(txtPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var obj = new Dictionary<string, string>
            {
                { "html", "" }, { "text", "" }, { "updated", updated ?? "" },
                { "rich", "" }, { "enc", "1" }, { "cipher", cipher ?? "" }
            };
            if (!string.IsNullOrEmpty(creator)) obj["creator"] = creator;
            string kv = KeyVerifierFor(s);
            if (kv.Length > 0) obj["key"] = kv;
            File.WriteAllText(HxPathFor(txtPath), HxEncodeJson(JsonSerializer.Serialize(obj), s),
                new UTF8Encoding(false));
            BackupLegacy(txtPath);
        }

        /// <summary>导入 .dnbak 备份：速记按 updated 较新覆盖（旧跳过），便签按 id 合并。</summary>
        public static BackupImportResult ImportBackup(Settings s, string json)
        {
            var res = new BackupImportResult();
            JsonDocument doc;
            try { doc = JsonDocument.Parse(json ?? ""); }
            catch { res.error = "备份文件不是有效的 JSON"; return res; }
            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object ||
                    !root.TryGetProperty("format", out var fmt) || fmt.GetString() != "dailynote-backup")
                {
                    res.error = "不是每日速记备份文件";
                    return res;
                }
                if (root.TryGetProperty("notes", out var notes) && notes.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in notes.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.Object) continue;
                        string key = item.TryGetProperty("date", out var dv) && dv.ValueKind == JsonValueKind.String
                            ? dv.GetString() : "";
                        if (!IsNoteKey(key)) continue;
                        string incoming = item.TryGetProperty("updated", out var uv) && uv.ValueKind == JsonValueKind.String
                            ? (uv.GetString() ?? "") : "";
                        string txtPath = FilePathFor(s, key);
                        bool exists = NoteExists(s, key);
                        string oldUpd = "";
                        if (exists)
                        {
                            var hx = HxDecode(HxPathFor(txtPath), s);
                            if (hx != null && hx.TryGetValue("updated", out var ou)) oldUpd = ou ?? "";
                        }
                        if (exists && !string.IsNullOrEmpty(incoming) && !string.IsNullOrEmpty(oldUpd) &&
                            string.CompareOrdinal(incoming, oldUpd) <= 0)
                        {
                            res.skipped++;
                            continue;
                        }
                        string updated = string.IsNullOrEmpty(incoming)
                            ? DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss") : incoming;
                        bool locked = item.TryGetProperty("locked", out var lk) &&
                            (lk.ValueKind == JsonValueKind.True || lk.ValueKind == JsonValueKind.False) && lk.GetBoolean();
                        string cipher = item.TryGetProperty("cipher", out var cp) && cp.ValueKind == JsonValueKind.String
                            ? (cp.GetString() ?? "") : "";
                        if (locked && !string.IsNullOrEmpty(cipher))
                            WriteLockedNoteWithUpdated(txtPath, cipher, updated, CreatorFor(s), s);
                        else
                        {
                            string html = item.TryGetProperty("html", out var hv) && hv.ValueKind == JsonValueKind.String
                                ? (hv.GetString() ?? "") : "";
                            string text = item.TryGetProperty("text", out var tv) && tv.ValueKind == JsonValueKind.String
                                ? (tv.GetString() ?? "") : "";
                            WritePlainNoteWithUpdated(txtPath, html, text, updated, CreatorFor(s), s);
                        }
                        if (exists) res.updated++; else res.added++;
                    }
                }
                if (root.TryGetProperty("stickies", out var sts) && sts.ValueKind == JsonValueKind.Array)
                {
                    var cur = LoadStickies(s);
                    bool changed = false;
                    foreach (var it in sts.EnumerateArray())
                    {
                        if (it.ValueKind != JsonValueKind.Object) continue;
                        string name = it.TryGetProperty("name", out var nv) && nv.ValueKind == JsonValueKind.String
                            ? (nv.GetString() ?? "未命名便签") : "未命名便签";
                        string updated = it.TryGetProperty("updated", out var uv) && uv.ValueKind == JsonValueKind.String
                            ? (uv.GetString() ?? "") : "";
                        string id = it.TryGetProperty("id", out var idv) && idv.ValueKind == JsonValueKind.String
                            ? (idv.GetString() ?? "") : "";
                        if (string.IsNullOrEmpty(id))
                            id = "st_" + DnCrypto.Sha256Hex(name + updated).Substring(0, 16);
                        bool locked = it.TryGetProperty("locked", out var lk) &&
                            (lk.ValueKind == JsonValueKind.True || lk.ValueKind == JsonValueKind.False) && lk.GetBoolean();
                        string cipher = it.TryGetProperty("cipher", out var cp) && cp.ValueKind == JsonValueKind.String
                            ? (cp.GetString() ?? "") : "";
                        bool incomingLocked = locked && !string.IsNullOrEmpty(cipher);
                        bool pinned = it.TryGetProperty("pinned", out var pn) &&
                            (pn.ValueKind == JsonValueKind.True || pn.ValueKind == JsonValueKind.False) && pn.GetBoolean();
                        var st = new Sticky
                        {
                            id = id,
                            name = string.IsNullOrEmpty(name) ? "未命名便签" : name,
                            pinned = pinned,
                            updated = string.IsNullOrEmpty(updated)
                                ? DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss") : updated
                        };
                        if (incomingLocked)
                        {
                            st.locked = true; st.cipher = cipher; st.html = ""; st.text = "";
                        }
                        else
                        {
                            st.html = it.TryGetProperty("html", out var hv) && hv.ValueKind == JsonValueKind.String
                                ? (hv.GetString() ?? "") : "";
                            st.text = it.TryGetProperty("text", out var tv) && tv.ValueKind == JsonValueKind.String
                                ? (tv.GetString() ?? "") : "";
                        }
                        int idx = cur.FindIndex(x => x.id == id);
                        if (idx < 0)
                        {
                            cur.Add(st);
                            res.stickyAdded++;
                            changed = true;
                        }
                        else if (string.IsNullOrEmpty(cur[idx].updated) ||
                                 string.CompareOrdinal(st.updated, cur[idx].updated) > 0)
                        {
                            cur[idx] = st;
                            res.stickyUpdated++;
                            changed = true;
                        }
                    }
                    if (changed) SaveStickies(s, cur);
                }
                if (root.TryGetProperty("todos", out var tds) && tds.ValueKind == JsonValueKind.Array)
                {
                    var cur = LoadTodos(s);
                    bool changed = false;
                    foreach (var pe in tds.EnumerateArray())
                    {
                        if (pe.ValueKind != JsonValueKind.Object) continue;
                        string pid = TodoStr(pe, "id");
                        string name = TodoStr(pe, "name");
                        string pupd = TodoStr(pe, "updated");
                        if (string.IsNullOrEmpty(pid))
                            pid = "td_" + DnCrypto.Sha256Hex(name + pupd).Substring(0, 16);
                        if (string.IsNullOrEmpty(name)) name = "未命名待办";
                        if (string.IsNullOrEmpty(pupd)) pupd = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
                        var page = new TodoPage { id = pid, name = name, updated = pupd };
                        if (pe.TryGetProperty("items", out var itemsEl) && itemsEl.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var ie in itemsEl.EnumerateArray())
                            {
                                if (ie.ValueKind != JsonValueKind.Object) continue;
                                var it = new TodoItem
                                {
                                    id = TodoStr(ie, "id"),
                                    text = TodoStr(ie, "text"),
                                    done = TodoBool(ie, "done"),
                                    doneAt = TodoStr(ie, "doneAt"),
                                    remindAt = TodoStr(ie, "remindAt"),
                                    reminded = TodoBool(ie, "reminded"),
                                    created = TodoStr(ie, "created"),
                                    updated = TodoStr(ie, "updated")
                                };
                                if (string.IsNullOrEmpty(it.id))
                                    it.id = "ti_" + DnCrypto.Sha256Hex(it.text + it.created).Substring(0, 16);
                                page.items.Add(it);
                            }
                        }
                        int idx = cur.FindIndex(x => x.id == pid);
                        if (idx < 0)
                        {
                            cur.Add(page);
                            res.todoAdded++;
                            changed = true;
                        }
                        else if (string.IsNullOrEmpty(cur[idx].updated) ||
                                 string.CompareOrdinal(page.updated, cur[idx].updated) >= 0)
                        {
                            cur[idx] = page;
                            res.todoUpdated++;
                            changed = true;
                        }
                    }
                    if (changed) SaveTodos(s, cur);
                }
            }
            return res;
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
