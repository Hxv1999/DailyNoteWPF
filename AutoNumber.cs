// 多规则并存的编号引擎：所有自定义规则同时生效，各自独立连续编号 + 回车延续当前行格式
// 模板占位符：{n}=阿拉伯数字  {A}=大写字母  {a}=小写字母  {C}=中文数字  {O}=圈号
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace DailyNote
{
    /// <summary>
    /// 一条编号规则：名称 + 格式模板 + 起始数字。多条规则同时启用，互不干扰。
    /// 模板用占位符表示数字位置，例："{n}." → 1. 2. 3.；"({n})" → (1) (2)；"第{n}条" → 第1条。
    /// </summary>
    public sealed class NumberRule
    {
        public string name { get; set; } = "默认";
        public string template { get; set; } = "{n}.";
        public int start { get; set; } = 1;
        public bool enabled { get; set; } = true;   // 停用后不参与自动编号与重排

        public NumberRule Clone()
        {
            return new NumberRule { name = name, template = template, start = start, enabled = enabled };
        }

        public static NumberRule Default()
        {
            return new NumberRule { name = "数字点", template = "{n}.", start = 1 };
        }

        /// <summary>默认规则：多套常见格式同时启用。</summary>
        public static List<NumberRule> DefaultRules()
        {
            return new List<NumberRule>
            {
                new NumberRule { name = "数字点",   template = "{n}.",    start = 1 },
                new NumberRule { name = "数字顿号", template = "{n}、",   start = 1 },
                new NumberRule { name = "括号数字", template = "({n})",   start = 1 },
                new NumberRule { name = "大写字母", template = "{A}.",    start = 1 },
                new NumberRule { name = "圈号",     template = "{O}",     start = 1 },
                new NumberRule { name = "中文数字", template = "{C}、",   start = 1 },
                new NumberRule { name = "多级数字", template = "{n}.{n}", start = 1 },
            };
        }

        public static NumberRule Normalize(NumberRule r)
        {
            if (r == null) return Default();
            if (string.IsNullOrWhiteSpace(r.name)) r.name = "未命名";
            if (string.IsNullOrWhiteSpace(r.template)) r.template = "{n}.";
            r.start = Math.Max(1, Math.Min(9999, r.start)); // 起始数字最小为 1
            return r;
        }

        /// <summary>把旧版 style 字符串迁移成模板规则。</summary>
        public static NumberRule FromLegacy(string style, int start)
        {
            string t;
            switch (style)
            {
                case "1.":    t = "{n}.";    break;
                case "1、":   t = "{n}、";   break;
                case "1)":    t = "{n})";    break;
                case "（1）": t = "（{n}）"; break;
                case "(1)":   t = "({n})";   break;
                case "①":    t = "{O}";     break;
                case "一、":  t = "{C}、";   break;
                case "A.":    t = "{A}.";    break;
                case "a.":    t = "{a}.";    break;
                case "1.1":   t = "{n}.{n}"; break;
                default:      t = "{n}.";    break;
            }
            return new NumberRule { name = "默认", template = t, start = Math.Max(1, start) };
        }

        // ---------- 数字样式渲染 ----------
        public static string LetterOf(int n, bool lower)
        {
            var sb = new StringBuilder();
            while (n > 0) { n--; sb.Insert(0, (char)('A' + n % 26)); n /= 26; }
            string s = sb.Length == 0 ? "A" : sb.ToString();
            return lower ? s.ToLower() : s;
        }

        public static int LetterToInt(string s)
        {
            int n = 0;
            foreach (char c in s.ToUpperInvariant()) n = n * 26 + (c - 'A' + 1);
            return n;
        }

        public static string CircledOf(int n)
        {
            if (n >= 1 && n <= 20) return ((char)(0x2460 + n - 1)).ToString();
            if (n >= 21 && n <= 50) return ((char)(0x3251 + n - 21)).ToString();
            return "(" + n + ")";
        }

        private static readonly string[] CN = { "", "一", "二", "三", "四", "五", "六", "七", "八", "九" };

        public static string ChineseOf(int n)
        {
            if (n <= 0 || n > 999) return n.ToString();
            var sb = new StringBuilder();
            int h = n / 100, t = (n % 100) / 10, o = n % 10;
            if (h > 0) sb.Append(CN[h]).Append("百");
            if (t > 0)
            {
                if (h > 0 && t == 1) { } else sb.Append(CN[t]);
                sb.Append("十");
            }
            else if (h > 0 && o > 0) sb.Append("零");
            if (o > 0) sb.Append(CN[o]);
            return sb.ToString();
        }

        public static int ChineseToInt(string s)
        {
            int total = 0, cur = 0;
            foreach (char ch in s)
            {
                int idx = Array.IndexOf(CN, ch.ToString());
                if (idx > 0) cur = idx;
                else if (ch == '零') cur = 0;
                else if (ch == '十') { total += (cur == 0 ? 1 : cur) * 10; cur = 0; }
                else if (ch == '百') { total += (cur == 0 ? 1 : cur) * 100; cur = 0; }
            }
            return total + cur;
        }
    }

    internal static class AutoNumber
    {
        private static readonly string[] Tokens = { "{n}", "{A}", "{a}", "{C}", "{O}" };
        private const string CnDigits = "一二三四五六七八九十百零";

        /// <summary>拆分模板：前缀 / 占位符 / 后缀 / 占位符个数。</summary>
        private static bool SplitTemplate(string template, out string prefix, out string token,
            out string suffix, out int tokenCount)
        {
            prefix = token = suffix = "";
            tokenCount = 0;
            if (string.IsNullOrEmpty(template)) return false;
            foreach (var t in Tokens)
            {
                int first = template.IndexOf(t, StringComparison.Ordinal);
                if (first < 0) continue;
                int cnt = 0, pos = 0;
                while ((pos = template.IndexOf(t, pos, StringComparison.Ordinal)) >= 0) { cnt++; pos += t.Length; }
                tokenCount = cnt;
                prefix = template.Substring(0, first);
                token = t;
                suffix = template.Substring(first + t.Length);
                if (cnt > 1) suffix = suffix.Replace(t, "");
                return true;
            }
            return false;
        }

        private static string FormatValue(int v, string token)
        {
            switch (token)
            {
                case "{A}": return NumberRule.LetterOf(v, false);
                case "{a}": return NumberRule.LetterOf(v, true);
                case "{C}": return NumberRule.ChineseOf(v);
                case "{O}": return NumberRule.CircledOf(v);
                default:    return v.ToString();
            }
        }

        private static bool IsMultiLevel(NumberRule rule)
        {
            string p, t, s; int c;
            if (!SplitTemplate(rule.template, out p, out t, out s, out c)) return false;
            return c >= 2 && t == "{n}";
        }

        private static string Render(NumberRule rule, int value)
        {
            string p, t, s; int c;
            if (!SplitTemplate(rule.template, out p, out t, out s, out c)) return value + ".";
            return p + FormatValue(value, t) + s;
        }

        private static string RenderMulti(NumberRule rule, int parent, int child)
        {
            string res = rule.template;
            int first = res.IndexOf("{n}", StringComparison.Ordinal);
            if (first < 0) return parent + "." + child;
            res = res.Substring(0, first) + parent + res.Substring(first + 3);
            int second = res.IndexOf("{n}", StringComparison.Ordinal);
            if (second < 0) return res;
            res = res.Substring(0, second) + child + res.Substring(second + 3);
            return res;
        }

        /// <summary>按单层规则从行首解析编号。</summary>
        private static bool TryParseNumber(string line, string prefix, string token, string suffix,
            out int indentLen, out int value, out int numberEnd, out string gap)
        {
            indentLen = 0; value = 0; numberEnd = 0; gap = "";
            if (string.IsNullOrEmpty(line)) return false;
            int i = 0;
            while (i < line.Length && (line[i] == ' ' || line[i] == '\t')) i++;
            indentLen = i;

            if (prefix.Length > 0)
            {
                if (i + prefix.Length > line.Length ||
                    string.CompareOrdinal(line, i, prefix, 0, prefix.Length) != 0) return false;
                i += prefix.Length;
            }

            int numStart = i;
            switch (token)
            {
                case "{n}": while (i < line.Length && char.IsDigit(line[i])) i++; break;
                case "{A}": while (i < line.Length && line[i] >= 'A' && line[i] <= 'Z') i++; break;
                case "{a}": while (i < line.Length && line[i] >= 'a' && line[i] <= 'z') i++; break;
                case "{C}": while (i < line.Length && CnDigits.IndexOf(line[i]) >= 0) i++; break;
                case "{O}": while (i < line.Length && ((line[i] >= 0x2460 && line[i] <= 0x2473) ||
                                                       (line[i] >= 0x3251 && line[i] <= 0x327F))) i++; break;
                default:    while (i < line.Length && char.IsDigit(line[i])) i++; break;
            }
            if (i == numStart) return false;
            string numStr = line.Substring(numStart, i - numStart);

            if (suffix.Length > 0)
            {
                if (i + suffix.Length > line.Length ||
                    string.CompareOrdinal(line, i, suffix, 0, suffix.Length) != 0) return false;
                i += suffix.Length;
            }
            // 单层规则（如 "{n}."）不能以「数字.数字」中的第一段为编号：
            // 日期 2026.12.22 / 11.11 会被误截成 2026. / 11.，重排后变成 1.12.22 / 1.11。
            // 若后缀以点结尾且紧跟着数字，说明这是多级数字/日期的一部分，跳过该单层匹配。
            if (suffix.EndsWith(".", StringComparison.Ordinal) && i < line.Length && char.IsDigit(line[i]))
                return false;
            numberEnd = i;

            int g = i;
            while (g < line.Length && (line[g] == ' ' || line[g] == '\t')) g++;
            gap = line.Substring(i, g - i);

            switch (token)
            {
                case "{A}":
                case "{a}": value = NumberRule.LetterToInt(numStr); break;
                case "{C}": value = NumberRule.ChineseToInt(numStr); break;
                case "{O}":
                    char c0 = numStr[0];
                    value = c0 <= 0x2473 ? c0 - 0x2460 + 1 : c0 - 0x3251 + 21;
                    break;
                default: int.TryParse(numStr, out value); break;
            }
            return value > 0;
        }

        private static readonly Regex MultiLine = new Regex(
            @"^([ \t]*)([0-9]+(?:\.[0-9]+)+)([ \t]*)", RegexOptions.Compiled);

        // ---------- 多规则匹配：一行同时尝试所有规则，多级优先 ----------
        private sealed class LineMatch
        {
            public NumberRule Rule;
            public string Indent;
            public int[] Parts;      // 单层 1 个；多级 2 个
            public int NumberEnd;    // 含后缀
            public string Gap;
        }

        private static List<NumberRule> NormalizeRules(List<NumberRule> rules)
        {
            var list = new List<NumberRule>();
            if (rules != null) foreach (var r in rules) list.Add(NumberRule.Normalize(r));
            if (list.Count == 0) list = NumberRule.DefaultRules();
            // 过滤停用规则；若全部停用则返回一个空列表，表示不做自动编号
            var enabled = list.FindAll(r => r.enabled);
            return enabled;
        }

        private static bool TryMatchLine(string line, List<NumberRule> rules, out LineMatch match)
        {
            match = null;
            if (string.IsNullOrEmpty(line)) return false;
            // 第一轮：多级规则优先（避免 "1.1" 被 "1." 规则抢先匹配）
            foreach (var rr in rules)
            {
                var rule = NumberRule.Normalize(rr);
                if (!IsMultiLevel(rule)) continue;
                var m = MultiLine.Match(line);
                if (!m.Success) continue;
                string[] seg = m.Groups[2].Value.Split('.');
                // 多级编号模板只有两个占位符，只接受恰好两段（如 11.11 / 1.2）。
                // 三段及以上（如日期 2026.12.22）不是编号，原样保留，避免被截断成 2026.12。
                if (seg.Length != 2) continue;
                int parent, child = 1;
                int.TryParse(seg[0], out parent);
                if (seg.Length >= 2) int.TryParse(seg[1], out child);
                // NumberEnd 不含 gap，与单层规则保持一致
                int numberEnd = m.Groups[1].Value.Length + m.Groups[2].Value.Length;
                match = new LineMatch
                {
                    Rule = rule, Indent = m.Groups[1].Value,
                    Parts = new[] { parent, child },
                    NumberEnd = numberEnd, Gap = m.Groups[3].Value
                };
                return true;
            }
            // 第二轮：单层规则
            foreach (var rr in rules)
            {
                var rule = NumberRule.Normalize(rr);
                if (IsMultiLevel(rule)) continue;
                string p, t, s; int c;
                if (!SplitTemplate(rule.template, out p, out t, out s, out c)) continue;
                int ind, val, numEnd; string gap;
                if (!TryParseNumber(line, p, t, s, out ind, out val, out numEnd, out gap)) continue;
                match = new LineMatch
                {
                    Rule = rule, Indent = line.Substring(0, ind),
                    Parts = new[] { val }, NumberEnd = numEnd, Gap = gap
                };
                return true;
            }
            return false;
        }

        // ---------- 回车插入：延续当前行命中的规则 ----------
        public static bool TryHandleEnter(string fullText, int caret, List<NumberRule> rules,
            out string newText, out int newCaret)
        {
            newText = fullText;
            newCaret = caret;
            if (caret < 0 || caret > fullText.Length) return false;
            rules = NormalizeRules(rules);

            int lineStart = fullText.LastIndexOf('\n', Math.Max(0, caret - 1)) + 1;
            string before = fullText.Substring(lineStart, caret - lineStart);
            LineMatch m;
            if (!TryMatchLine(before, rules, out m)) return false;

            string tailAll = fullText.Substring(caret);
            int nl = tailAll.IndexOf('\n');
            string afterCaretInLine = nl >= 0 ? tailAll.Substring(0, nl) : tailAll;

            // Word 式：当前行只有编号、还没有任何内容时再回车 -> 去掉编号变成空行（退出列表）。
            // 条件：光标前除编号+间隔外无内容，且光标后到行尾也无内容。
            // 这样「1.内容」回车生成「2.」后，不输入直接再回车，「2.」会被清掉而不是变成「3.」。
            string contentAfterNumber = before.Substring(m.NumberEnd + m.Gap.Length);
            if (string.IsNullOrWhiteSpace(contentAfterNumber) && string.IsNullOrWhiteSpace(afterCaretInLine))
            {
                var empty = new StringBuilder();
                empty.Append(fullText, 0, lineStart);  // 本行之前的内容（含换行）
                empty.Append(m.Indent);                 // 保留原缩进
                empty.Append('\n');                     // 编号行变为空行
                if (nl >= 0) empty.Append(tailAll.Substring(nl + 1));
                newText = RenumberAll(empty.ToString(), rules);
                newCaret = Math.Min(lineStart + m.Indent.Length, newText.Length);
                return true;
            }

            string body;
            if (m.Parts.Length >= 2)
                body = RenderMulti(m.Rule, m.Parts[0], m.Parts[1] + 1);
            else
                body = Render(m.Rule, m.Parts[0] + 1);
            // 间隔严格继承当前行：当前行编号后无空格，新行也不加空格，保证格式一致。
            string prefix = m.Indent + body + m.Gap;

            var sb = new StringBuilder();
            sb.Append(fullText, 0, caret);
            sb.Append('\n');
            sb.Append(prefix);
            sb.Append(afterCaretInLine);

            // 中文输入法上屏常会在行尾留下一个换行；此时光标后就紧跟 \n。
            // 插入编号用的 \n 已经起到换行作用，若再追加光标后的 \n 就会多出一个空行
            // （表现为「编号行 + 光标又掉一行」）。仅当换行后没有其它内容时复用它。
            string restAfterNewline = nl >= 0 ? tailAll.Substring(nl + 1) : "";
            bool swallowTrailingBlank = (nl == 0) && restAfterNewline.Length == 0;
            if (nl >= 0 && !swallowTrailingBlank)
            {
                sb.Append('\n');
                sb.Append(restAfterNewline);
            }

            newCaret = caret + 1 + prefix.Length;
            newText = RenumberAll(sb.ToString(), rules);
            newCaret = Math.Min(newCaret, newText.Length);
            return true;
        }

        // ---------- Word 式全文重排：每种规则各自独立连续 ----------
        /// <summary>
        /// 扫描全文，每行按命中的规则重排。每种模板各自维护计数（互不干扰）；
        /// 空行与普通文字行都不打断计数，便于「续写」——隔开一段文字后手写的 2. 仍延续为 2.，回车变 3.；
        /// 但在与上一条编号行不相邻（中间隔了空行或文字）时，手写起始编号（默认 1.）表示另起一段重新编号，
        /// 该行保持 1.，其后回车顺延为 2. 3.，不再被上面的序列改写成 3.。
        /// </summary>
        public static string RenumberAll(string text, List<NumberRule> rules)
        {
            if (string.IsNullOrEmpty(text)) return text;
            string[] lines = text.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
            return string.Join("\n", RenumberLines(lines, rules));
        }

        /// <summary>逐行重排版本：富文本场景每个段落当作一行，返回新的行数组（行数不变）。</summary>
        public static string[] RenumberLines(string[] lines, List<NumberRule> rules)
        {
            if (lines == null || lines.Length == 0) return lines;
            rules = NormalizeRules(rules);
            var counters = new Dictionary<string, int>(); // key -> 当前序号；多级 key 含父号
            var interrupted = new HashSet<string>();
            var outLines = new string[lines.Length];

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (string.IsNullOrWhiteSpace(line))
                {
                    MarkInterrupted(interrupted, counters, rules);
                    outLines[i] = line;
                    continue;
                }

                LineMatch m;
                if (TryMatchLine(line, rules, out m))
                {
                    bool isMulti = m.Parts.Length >= 2;
                    // 多级编号按「模板+父号」分序列：11.11 与 1.1 互不干扰。
                    string key = isMulti ? m.Rule.template + "\u0001" + m.Parts[0] : m.Rule.template;
                    bool followsNumber = counters.ContainsKey(key) && !interrupted.Contains(key);

                    if (isMulti)
                    {
                        // 保留用户手写的父号与子号：把日期（如 11.11）当成多级编号时，
                        // 不能强制改成 start.1（1.1）。只有紧接着同一父号的连续行才顺延子号。
                        int child = followsNumber ? counters[key] + 1 : m.Parts[1];
                        counters[key] = child;
                        interrupted.Remove(key);
                        string body = RenderMulti(m.Rule, m.Parts[0], child);
                        string content = line.Substring(m.NumberEnd + m.Gap.Length);
                        outLines[i] = m.Indent + body + m.Gap + content;
                    }
                    else
                    {
                        int startValue = m.Rule.start;
                        int value = m.Parts[0];
                        int order = (!followsNumber && value == startValue)
                            ? 0
                            : (counters.ContainsKey(key) ? counters[key] + 1 : 0);
                        counters[key] = order;
                        interrupted.Remove(key);
                        string body = Render(m.Rule, m.Rule.start + order);
                        string content = line.Substring(m.NumberEnd + m.Gap.Length);
                        outLines[i] = m.Indent + body + m.Gap + content;
                    }
                }
                else
                {
                    MarkInterrupted(interrupted, counters, rules);
                    outLines[i] = line;
                }
            }
            return outLines;
        }

        /// <summary>空行/普通文字行：标记所有在用的编号序列为“已中断”，下次手写编号视为新起点。</summary>
        private static void MarkInterrupted(HashSet<string> interrupted, Dictionary<string, int> counters,
            List<NumberRule> rules)
        {
            foreach (var k in counters.Keys) interrupted.Add(k);
            foreach (var r in rules) interrupted.Add(r.template);
        }

        /// <summary>取一行开头的编号前缀长度（含缩进、编号后缀与间隔），用于清除/替换编号。</summary>
        public static int LeadingNumberLength(string line, List<NumberRule> rules)
        {
            rules = NormalizeRules(rules);
            LineMatch m;
            return TryMatchLine(line, rules, out m) ? m.NumberEnd + m.Gap.Length : 0;
        }

        /// <summary>回车时：根据光标前的行内容算出下一行的编号前缀。exitList 表示当前是空编号行、应退出列表。</summary>
        public static bool TryGetNextPrefix(string beforeCaretInLine, List<NumberRule> rules,
            out string prefix, out bool exitList)
        {
            prefix = "";
            exitList = false;
            rules = NormalizeRules(rules);
            if (rules.Count == 0) return false;
            LineMatch m;
            if (!TryMatchLine(beforeCaretInLine, rules, out m)) return false;
            string contentAfterNumber = beforeCaretInLine.Substring(m.NumberEnd + m.Gap.Length);
            if (string.IsNullOrWhiteSpace(contentAfterNumber))
            {
                exitList = true;
                return true;
            }
            string body = m.Parts.Length >= 2
                ? RenderMulti(m.Rule, m.Parts[0], m.Parts[1] + 1)
                : Render(m.Rule, m.Parts[0] + 1);
            // 间隔严格继承当前行：避免自动生成的行与手打行格式不一致。
            prefix = m.Indent + body + m.Gap;
            return true;
        }

        /// <summary>
        /// Word 式「继续编号 / 重新开始编号」：从指定行起，对该行命中的规则重新编号。
        /// restart=true 从该规则的 start 开始；restart=false 接续该行之前最近的同规则编号 +1。
        /// 只改写编号前缀，正文（含图片/超链接占位符）原样保留。
        /// </summary>
        public static string[] SetNumberAt(string[] lines, List<NumberRule> rules, int index, bool restart)
        {
            if (lines == null || index < 0 || index >= lines.Length) return lines;
            rules = NormalizeRules(rules);
            var res = (string[])lines.Clone();
            LineMatch first;
            if (!TryMatchLine(lines[index], rules, out first)) return res;
            string key = first.Rule.template;

            int next;
            if (restart)
                next = first.Rule.start;
            else
            {
                int last = 0;
                for (int j = 0; j < index; j++)
                {
                    LineMatch mm;
                    if (TryMatchLine(lines[j], rules, out mm) && mm.Rule.template == key)
                        last = mm.Parts.Length >= 2 ? mm.Parts[1] : mm.Parts[0];
                }
                next = last + 1;
            }

            for (int i = index; i < res.Length; i++)
            {
                LineMatch mm;
                if (!TryMatchLine(lines[i], rules, out mm) || mm.Rule.template != key) continue;
                string body = mm.Parts.Length >= 2
                    ? RenderMulti(mm.Rule, mm.Parts[0], next)
                    : Render(mm.Rule, next);
                int contentStart = mm.NumberEnd + mm.Gap.Length;
                res[i] = mm.Indent + body + mm.Gap + lines[i].Substring(contentStart);
                next++;
            }
            return res;
        }

        /// <summary>给设置界面用的单条规则示例预览。</summary>
        public static string Preview(NumberRule rule, int count)
        {
            rule = NumberRule.Normalize(rule);
            var lines = new List<string>();
            if (IsMultiLevel(rule))
            {
                for (int i = 0; i < count; i++)
                    lines.Add(RenderMulti(rule, rule.start, i + 1) + " 示例内容");
            }
            else
            {
                for (int i = 0; i < count; i++)
                    lines.Add(Render(rule, rule.start + i) + " 示例内容");
            }
            return string.Join("\n", lines);
        }

        public static bool IsValidTemplate(string template)
        {
            string p, t, s; int c;
            return SplitTemplate(template, out p, out t, out s, out c);
        }
    }
}
