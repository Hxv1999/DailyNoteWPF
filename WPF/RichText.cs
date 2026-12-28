// 富文本辅助：段落 <-> 纯文本行互转、编号前缀替换（保留图片/超链接）、自动识别链接、XAML 持久化
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DailyNote
{
    internal static class RichText
    {
        private static readonly Regex UrlRegex = new Regex(
            @"(?:(?:https?|ftp)://|www\.)[^\s<>()""'，。；！？、]+", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex MailRegex = new Regex(
            @"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}", RegexOptions.Compiled);

        private static readonly double[] HeadingSizes = { 27, 22, 18.5, 16 };
        private static readonly double[] HeadingLineHeights = { 36, 30, 26, 23 };
        private static readonly double[] HeadingTopMargins = { 10, 12, 12, 12 };
        private static readonly double[] HeadingBottomMargins = { 8, 6, 6, 4 };

        public static bool IsDivider(Paragraph p)
        {
            return p != null && (p.Tag as string) == "hr";
        }

        public static bool IsHeading(Paragraph p, out int level)
        {
            level = 0;
            string tag = p == null ? null : p.Tag as string;
            if (tag != null && tag.Length == 2 && tag[0] == 'h' && tag[1] >= '1' && tag[1] <= '4')
            {
                level = tag[1] - '0';
                return true;
            }
            return false;
        }

        /// <summary>把段落设为 H1-H4 标题（字号、加粗、行高、段距与飞牛端 CSS 对齐）。</summary>
        public static void ApplyHeading(Paragraph p, int level)
        {
            if (p == null) return;
            level = Math.Max(1, Math.Min(4, level));
            p.Tag = "h" + level;
            p.FontSize = HeadingSizes[level - 1];
            p.FontWeight = FontWeights.Bold;
            p.LineHeight = HeadingLineHeights[level - 1];
            p.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            p.Margin = new Thickness(0, HeadingTopMargins[level - 1], 0, HeadingBottomMargins[level - 1]);
            if (level == 1)
            {
                p.BorderThickness = new Thickness(0, 0, 0, 1);
                try { p.SetResourceReference(Block.BorderBrushProperty, "Divider"); } catch { }
            }
        }

        /// <summary>清除标题格式，恢复普通正文段落（保留原有内联内容）。</summary>
        public static void ClearHeading(Paragraph p)
        {
            if (p == null) return;
            int lv;
            if (!IsHeading(p, out lv)) return;
            p.Tag = null;
            p.ClearValue(TextElement.FontSizeProperty);
            p.ClearValue(TextElement.FontWeightProperty);
            p.ClearValue(Block.LineHeightProperty);
            p.ClearValue(Block.LineStackingStrategyProperty);
            p.ClearValue(Block.MarginProperty);
            p.ClearValue(Block.BorderThicknessProperty);
            p.ClearValue(Block.BorderBrushProperty);
        }

        /// <summary>创建一条分割线段落（Tag=hr，底部 1px 分隔线，HTML 输出 &lt;hr&gt;）。</summary>
        public static Paragraph CreateDivider()
        {
            var p = new Paragraph();
            p.Tag = "hr";
            p.Margin = new Thickness(0, 12, 0, 12);
            p.BorderThickness = new Thickness(0, 0, 0, 1);
            try { p.SetResourceReference(Block.BorderBrushProperty, "Divider"); } catch { }
            p.LineHeight = 2;
            p.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            p.FontSize = 2;
            p.Inlines.Add(new Run("\u200B"));
            return p;
        }

        /// <summary>把 FlowDocument 的每个顶层段落读成一行纯文本（图片为 \uFFFC，超链接为其文本）。
        /// 只返回 Paragraph，保证与 Paragraphs(doc) 一一对应；表格不参与自动编号。</summary>
        public static string[] GetLines(FlowDocument doc)
        {
            var lines = new List<string>();
            foreach (Block b in doc.Blocks)
            {
                var p = b as Paragraph;
                if (p == null) continue;
                lines.Add(IsDivider(p) ? "———" : new TextRange(p.ContentStart, p.ContentEnd).Text);
            }
            return lines.ToArray();
        }

        private static string TablePlainText(Table table)
        {
            if (table == null) return "";
            var rows = new List<string>();
            foreach (TableRowGroup g in table.RowGroups)
            {
                foreach (TableRow row in g.Rows)
                {
                    var cells = new List<string>();
                    foreach (TableCell cell in row.Cells)
                    {
                        string txt = new TextRange(cell.ContentStart, cell.ContentEnd).Text ?? "";
                        txt = txt.Replace("\r\n", " ").Replace("\r", " ").Replace("\n", " ").Trim();
                        cells.Add(txt);
                    }
                    rows.Add(string.Join("\t", cells));
                }
            }
            return string.Join("\n", rows);
        }

        public static string GetText(FlowDocument doc)
        {
            var lines = new List<string>();
            foreach (Block b in doc.Blocks)
            {
                var p = b as Paragraph;
                if (p != null)
                {
                    lines.Add(IsDivider(p) ? "———" : new TextRange(p.ContentStart, p.ContentEnd).Text);
                    continue;
                }
                var t = b as Table;
                if (t != null) lines.Add(TablePlainText(t));
            }
            return string.Join("\n", lines);
        }

        /// <summary>用纯文本重建文档：每行一个段落。用于兼容旧 .txt。</summary>
        public static void SetPlainText(FlowDocument doc, string text)
        {
            doc.Blocks.Clear();
            string[] lines = (text ?? "").Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
            foreach (string line in lines)
                doc.Blocks.Add(new Paragraph(new Run(line)));
        }

        /// <summary>
        /// 返回从段落开头起、恰好覆盖 chars 个纯文本字符的 TextPointer。
        /// 只在段首连续的文本 Run 内定位：遇到图片(InlineUIContainer)/超链接等非 Run
        /// 元素立即停在其起点，绝不跨越富内容。旧实现用 GetPositionAtOffset + 校正，
        /// 定位失败时兜底返回 p.ContentEnd，导致「含图片段落重排编号时整段（含图片）被清空」。
        /// </summary>
        private static TextPointer PositionAtTextLength(Paragraph p, int chars)
        {
            if (chars <= 0) return p.ContentStart;
            int seen = 0;
            foreach (Inline inl in p.Inlines)
            {
                if (inl is Run r)
                {
                    string t = r.Text;
                    if (seen + t.Length >= chars)
                    {
                        TextPointer tp = r.ContentStart.GetPositionAtOffset(chars - seen);
                        return (tp != null && tp.CompareTo(r.ContentEnd) <= 0) ? tp : r.ContentEnd;
                    }
                    seen += t.Length;
                }
                else
                {
                    // 图片/超链接/换行等非纯文本元素：不越过，就地截断以保护富内容
                    return inl.ContentStart;
                }
            }
            // 整段纯文本且不足 chars：返回段尾（此时无图片，安全）
            return p.ContentEnd;
        }

        /// <summary>
        /// 替换段落开头指定长度的纯文本为新文本，剩余的内联元素（图片/超链接）保持不动。
        /// 用于编号重排：只改编号前缀，不破坏后面的富文本。
        /// </summary>
        public static void ReplaceLeading(Paragraph p, int oldLen, string newText)
        {
            try
            {
                if (p == null) return;
                oldLen = Math.Max(0, oldLen);
                TextPointer end = PositionAtTextLength(p, oldLen);
                if (end == null) return;
                // 安全阀：绝不删除图片。若定位终点越过任何图片元素，放弃整次替换。
                foreach (Inline inl in p.Inlines)
                    if (inl is InlineUIContainer && end.CompareTo(inl.ContentEnd) > 0) return;
                new TextRange(p.ContentStart, end).Text = newText ?? "";
            }
            catch { }
        }

        /// <summary>
        /// 比较 oldLine/newLine，找到开头发生变化的长度（尾部相同部分保留），只替换变化的前缀。
        /// </summary>
        public static void ApplyLineDelta(Paragraph p, string oldLine, string newLine)
        {
            if (oldLine == newLine) return;
            int common = 0;
            int max = Math.Min(oldLine.Length, newLine.Length);
            while (common < max && oldLine[oldLine.Length - 1 - common] == newLine[newLine.Length - 1 - common])
                common++;
            int oldReplaceLen = oldLine.Length - common;
            string newPrefix = newLine.Substring(0, newLine.Length - common);
            ReplaceLeading(p, oldReplaceLen, newPrefix);
        }

        /// <summary>在指定段落之后插入一个新段落，返回它。</summary>
        public static Paragraph InsertParagraphAfter(FlowDocument doc, Paragraph anchor, string text)
        {
            var p = new Paragraph();
            if (!string.IsNullOrEmpty(text)) p.Inlines.Add(new Run(text));
            if (anchor == null) doc.Blocks.Add(p);
            else doc.Blocks.InsertAfter(anchor, p);
            return p;
        }

        /// <summary>在指定段落之前插入一个新段落，返回它（行首回车时在上方新增行）。</summary>
        public static Paragraph InsertParagraphBefore(FlowDocument doc, Paragraph anchor, string text)
        {
            var p = new Paragraph();
            if (!string.IsNullOrEmpty(text)) p.Inlines.Add(new Run(text));
            if (anchor == null) doc.Blocks.Add(p);
            else doc.Blocks.InsertBefore(anchor, p);
            return p;
        }

        /// <summary>取段落列表（顶层 Paragraph）。</summary>
        public static List<Paragraph> Paragraphs(FlowDocument doc)
        {
            var list = new List<Paragraph>();
            foreach (Block b in doc.Blocks)
                if (b is Paragraph p) list.Add(p);
            return list;
        }

        /// <summary>光标在整篇纯文本中的字符偏移。</summary>
        public static int GetOffset(FlowDocument doc, TextPointer pos)
        {
            try { return doc.ContentStart.GetOffsetToPosition(pos); }
            catch { return 0; }
        }

        /// <summary>按整篇字符偏移还原光标位置。</summary>
        public static TextPointer GetPosition(FlowDocument doc, int offset)
        {
            try
            {
                TextPointer p = doc.ContentStart.GetPositionAtOffset(Math.Max(0, offset));
                return p ?? doc.ContentEnd;
            }
            catch { return doc.ContentEnd; }
        }

        /// <summary>把段落文本中的网址/邮箱转换为可点击超链接；跳过已含图片或超链接的段落。</summary>
        public static bool AutoLink(Paragraph p)
        {
            foreach (Inline inl in p.Inlines)
                if (!(inl is Run)) return false; // 含图片/超链接，避免重复处理

            string text = new TextRange(p.ContentStart, p.ContentEnd).Text;
            if (string.IsNullOrEmpty(text)) return false;

            var hits = new List<Tuple<int, int, string>>(); // start, length, uri
            foreach (Match m in UrlRegex.Matches(text))
            {
                string v = m.Value.TrimEnd('.', '，', '。', '；', '、');
                string uri = v.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + v : v;
                hits.Add(Tuple.Create(m.Index, v.Length, uri));
            }
            foreach (Match m in MailRegex.Matches(text))
                hits.Add(Tuple.Create(m.Index, m.Length, "mailto:" + m.Value));
            if (hits.Count == 0) return false;

            hits.Sort((a, b) => a.Item1.CompareTo(b.Item1));
            var clean = new List<Tuple<int, int, string>>();
            int last = 0;
            foreach (var h in hits)
            {
                if (h.Item1 < last) continue;
                clean.Add(h);
                last = h.Item1 + h.Item2;
            }

            p.Inlines.Clear();
            int pos = 0;
            foreach (var h in clean)
            {
                if (h.Item1 > pos)
                    p.Inlines.Add(new Run(text.Substring(pos, h.Item1 - pos)));
                var link = new Hyperlink(new Run(text.Substring(h.Item1, h.Item2)))
                {
                    NavigateUri = new Uri(h.Item3),
                    Foreground = System.Windows.Media.Brushes.CornflowerBlue,
                    TextDecorations = System.Windows.TextDecorations.Underline
                };
                p.Inlines.Add(link);
                pos = h.Item1 + h.Item2;
            }
            if (pos < text.Length) p.Inlines.Add(new Run(text.Substring(pos)));
            return true;
        }

        /// <summary>从剪贴板位图生成可 XamlPackage 持久化的 BitmapImage（流 + OnLoad）。</summary>
        public static BitmapImage BitmapToImage(System.Windows.Media.Imaging.BitmapSource src)
        {
            // 部分剪贴板位图（如 24 位 DIB）会被解析成 alpha 全 0 的 PBGRA32，直接编码变成全透明。
            // 转成无 alpha 通道的 Bgr32，天然不透明，尺寸/像素都可靠。
            System.Windows.Media.Imaging.BitmapSource opaque = src;
            try
            {
                opaque = new System.Windows.Media.Imaging.FormatConvertedBitmap(
                    src, System.Windows.Media.PixelFormats.Bgr32, null, 0);
            }
            catch { opaque = src; }

            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(opaque));
            var ms = new MemoryStream();
            enc.Save(ms);
            ms.Position = 0;
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.StreamSource = ms;
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.EndInit();
            return bi;
        }

        /// <summary>向上查找光标所在的超链接（沿 TextElement 逻辑树）。</summary>
        public static Hyperlink FindHyperlink(TextPointer tp)
        {
            DependencyObject obj = tp == null ? null : tp.Parent;
            while (obj != null)
            {
                var h = obj as Hyperlink;
                if (h != null) return h;
                var te = obj as TextElement;
                obj = te == null ? null : te.Parent;
            }
            return null;
        }

        /// <summary>把超链接还原为普通文本（右键「取消超链接」）。</summary>
        public static void RemoveHyperlink(Hyperlink h)
        {
            try
            {
                string text = new TextRange(h.ContentStart, h.ContentEnd).Text;
                var run = new Run(text);
                Inline next = h.NextInline;
                DependencyObject parent = h.Parent;
                InlineCollection inlines = null;
                if (parent is Paragraph p) inlines = p.Inlines;
                else if (parent is Hyperlink ph) inlines = ph.Inlines;
                if (inlines == null) return;
                if (next != null) inlines.InsertBefore(next, run);
                else inlines.Add(run);
                inlines.Remove(h);
            }
            catch { }
        }

        /// <summary>
        /// 文档语义签名：正文文本 + 图片/超链接数量。XamlPackage 字节可能因图片编码细节
        /// 每次略有差异，用它判重会产生冗余撤销点；此签名用于稳定判断"内容是否真的变了"。
        /// </summary>
        public static string SnapshotSignature(FlowDocument doc)
        {
            if (doc == null) return "";
            int imgs = 0, links = 0;
            var structure = new StringBuilder();
            foreach (Block b in doc.Blocks)
            {
                if (b is Paragraph p)
                {
                    structure.Append(p.Tag as string ?? "p").Append(';');
                    foreach (Inline inl in p.Inlines)
                    {
                        if (inl is InlineUIContainer) imgs++;
                        else if (inl is Hyperlink) links++;
                    }
                }
                else if (b is Table t)
                {
                    structure.Append("table[");
                    foreach (TableRowGroup g in t.RowGroups)
                        foreach (TableRow row in g.Rows)
                        {
                            structure.Append(row.Cells.Count).Append(':');
                            foreach (TableCell cell in row.Cells)
                                structure.Append(cell.RowSpan).Append('x').Append(cell.ColumnSpan).Append(',');
                            structure.Append('|');
                        }
                    structure.Append("];");
                }
            }
            return imgs + "|" + links + "|" + structure + "|" + GetText(doc);
        }

        /// <summary>文档是否含图片/超链接等富内容（决定是否需要 companion 文件）。</summary>
        public static bool HasRichContent(FlowDocument doc)
        {
            foreach (Block b in doc.Blocks)
            {
                if (b is Table) return true;
                var p = b as Paragraph;
                if (p == null) continue;
                if (p.Tag != null) return true;
                foreach (Inline inl in p.Inlines)
                    if (!(inl is Run)) return true;
            }
            return false;
        }

        /// <summary>用 XamlPackage 把富文档序列化为字节（图片/超链接完整保留）。</summary>
        public static byte[] SavePackage(FlowDocument doc)
        {
            try
            {
                using (var ms = new MemoryStream())
                {
                    new TextRange(doc.ContentStart, doc.ContentEnd).Save(ms, DataFormats.XamlPackage);
                    return ms.ToArray();
                }
            }
            catch { return null; }
        }

        /// <summary>从 XamlPackage 字节还原 FlowDocument；失败返回 null。</summary>
        public static FlowDocument LoadPackage(byte[] data)
        {
            try
            {
                var doc = new FlowDocument();
                using (var ms = new MemoryStream(data))
                    new TextRange(doc.ContentStart, doc.ContentEnd).Load(ms, DataFormats.XamlPackage);
                return doc;
            }
            catch { return null; }
        }

        // ===== HTML <-> FlowDocument（图片以 base64 data URI 内嵌，Windows 与飞牛共用同一载体）=====

        /// <summary>
        /// 把 FlowDocument 转成 HTML：段落 <p>、超链接 <a>、加粗/斜体、图片 <img src="data:image/png;base64,...">。
        /// 图片统一写进 html 字段，飞牛 Web 端直接渲染即可看到 Windows 贴的图。
        /// </summary>
        public static string ToHtml(FlowDocument doc)
        {
            if (doc == null) return "";
            var sb = new StringBuilder();
            foreach (Block b in doc.Blocks)
            {
                var p = b as Paragraph;
                if (p != null)
                {
                    if (IsDivider(p)) { sb.Append("<hr>"); continue; }
                    int lv;
                    bool heading = IsHeading(p, out lv);
                    string tag = heading ? "h" + lv : "p";
                    sb.Append("<").Append(tag).Append(">");
                    AppendInlines(sb, p);
                    sb.Append("</").Append(tag).Append(">");
                    continue;
                }
                var t = b as Table;
                if (t != null) AppendTableHtml(sb, t);
            }
            return sb.ToString();
        }

        private static void AppendTableHtml(StringBuilder sb, Table table)
        {
            if (table == null) return;
            sb.Append("<table class=\"dn-table\"><tbody>");
            foreach (TableRowGroup g in table.RowGroups)
            {
                foreach (TableRow row in g.Rows)
                {
                    sb.Append("<tr>");
                    foreach (TableCell cell in row.Cells)
                    {
                        sb.Append("<td");
                        if (cell.RowSpan > 1) sb.Append(" rowspan=\"").Append(cell.RowSpan).Append("\"");
                        if (cell.ColumnSpan > 1) sb.Append(" colspan=\"").Append(cell.ColumnSpan).Append("\"");
                        sb.Append(">");
                        bool any = false;
                        foreach (Block cb in cell.Blocks)
                        {
                            if (cb is Paragraph cp)
                            {
                                // 高度占位段落只用于 WPF 布局，不写入 HTML，保证与飞牛端 HTML 一致
                                if (TableOps.IsRowHeightFiller(cp)) continue;
                                AppendInlines(sb, cp);
                                any = true;
                            }
                            else if (cb is Table nested)
                            {
                                AppendTableHtml(sb, nested);
                                any = true;
                            }
                        }
                        if (!any) sb.Append("<br>");
                        sb.Append("</td>");
                    }
                    sb.Append("</tr>");
                }
            }
            sb.Append("</tbody></table>");
        }

        private static void AppendInlines(StringBuilder sb, Paragraph p)
        {
            foreach (Inline inl in p.Inlines)
            {
                if (inl is InlineUIContainer iuc && iuc.Child is AudioBar ab)
                {
                    sb.Append("<span class=\"dn-audio\" contenteditable=\"false\" data-src=\"")
                      .Append(ab.DataUri).Append("\" data-name=\"")
                      .Append(WebUtility.HtmlEncode(ab.AudioName)).Append("\"></span>");
                }
                else if (inl is InlineUIContainer iucImg && iucImg.Child is Image img)
                {
                    string uri = ImageSourceToDataUri(img.Source);
                    if (uri != null) sb.Append("<img src=\"").Append(uri).Append("\" />");
                }
                else if (inl is Hyperlink h)
                {
                    string label = new TextRange(h.ContentStart, h.ContentEnd).Text;
                    string url = h.NavigateUri == null ? "" : h.NavigateUri.ToString();
                    sb.Append("<a href=\"").Append(WebUtility.HtmlEncode(url)).Append("\">")
                      .Append(WebUtility.HtmlEncode(label)).Append("</a>");
                }
                else if (inl is Bold bo)
                {
                    sb.Append("<span style=\"font-weight:bold\">")
                      .Append(WebUtility.HtmlEncode(InlineText(bo))).Append("</span>");
                }
                else if (inl is Italic it)
                {
                    sb.Append("<span style=\"font-style:italic\">")
                      .Append(WebUtility.HtmlEncode(InlineText(it))).Append("</span>");
                }
                else if (inl is Run run)
                {
                    // 空 Run 带字体样式时会输出 <span style="..."></span>，
                    // 使空段落不再是 :empty，飞牛端因此塌陷掉空行；直接跳过空 Run。
                    if (string.IsNullOrEmpty(run.Text)) continue;
                    string style = RunStyle(run);
                    string txt = WebUtility.HtmlEncode(run.Text);
                    if (!string.IsNullOrEmpty(style))
                        sb.Append("<span style=\"").Append(style).Append("\">").Append(txt).Append("</span>");
                    else sb.Append(txt);
                }
                else
                {
                    sb.Append(WebUtility.HtmlEncode(new TextRange(inl.ContentStart, inl.ContentEnd).Text));
                }
            }
        }

        private static string InlineText(Inline inl)
        {
            return new TextRange(inl.ContentStart, inl.ContentEnd).Text;
        }

        /// <summary>把 Run 的字体/字号/前景/背景/下划线导出为 CSS style（供飞牛 Web 端渲染）。</summary>
        private static string RunStyle(Run run)
        {
            var parts = new List<string>();
            try
            {
                if (run.FontFamily != null && !string.IsNullOrWhiteSpace(run.FontFamily.Source))
                    parts.Add("font-family:" + run.FontFamily.Source);
                double fs = run.FontSize;
                if (fs > 0 && Math.Abs(fs - 14) > 0.01) // 14 是默认字号，不写出
                    parts.Add("font-size:" + fs.ToString("0.#") + "px");
                var fg = run.Foreground as SolidColorBrush;
                if (fg != null) parts.Add("color:" + BrushToHex(fg));
                var bg = run.Background as SolidColorBrush;
                if (bg != null && bg.Color.A > 0) parts.Add("background-color:" + BrushToHex(bg));
                if (run.TextDecorations != null && run.TextDecorations.Contains(TextDecorations.Underline[0]))
                    parts.Add("text-decoration:underline");
            }
            catch { }
            return string.Join(";", parts);
        }

        private static string BrushToHex(SolidColorBrush brush)
        {
            Color c = brush.Color;
            return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
        }

        /// <summary>读取旧版 &lt;font&gt; 标签属性，兼容双引号、单引号和无引号写法。</summary>
        private static string FontAttrValue(string attrs, string name)
        {
            var m = Regex.Match(attrs, @"\b" + Regex.Escape(name) +
                @"\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase);
            if (!m.Success) return "";
            if (m.Groups[1].Success) return m.Groups[1].Value;
            if (m.Groups[2].Success) return m.Groups[2].Value;
            return m.Groups[3].Value;
        }

        /// <summary>把旧版 &lt;font face/color/size&gt; 属性转成 StyledText 可识别的 CSS。</summary>
        private static string FontAttrsToCss(string attrs)
        {
            var parts = new List<string>();
            string face = FontAttrValue(attrs, "face");
            if (!string.IsNullOrEmpty(face)) parts.Add("font-family:" + face);
            string color = FontAttrValue(attrs, "color");
            if (!string.IsNullOrEmpty(color)) parts.Add("color:" + color);
            string size = FontAttrValue(attrs, "size");
            if (int.TryParse(size, out int sz) && sz > 0)
                parts.Add("font-size:" + Math.Min(72, sz * 2) + "px");
            return string.Join(";", parts);
        }

        /// <summary>解析飞牛 Web 端生成的 &lt;span style="..."&gt;，还原为带样式的 Run。</summary>
        private static void StyledText(string style, string inner, Paragraph p)
        {
            string text = WebUtility.HtmlDecode(StripTags(inner));
            if (string.IsNullOrEmpty(text)) return;
            var run = new Run(text);
            if (!string.IsNullOrEmpty(style))
            {
                foreach (string decl in style.Split(';'))
                {
                    int eq = decl.IndexOf(':');
                    if (eq < 0) continue;
                    string key = decl.Substring(0, eq).Trim().ToLowerInvariant();
                    string val = decl.Substring(eq + 1).Trim();
                    try
                    {
                        if (key == "font-family" && !string.IsNullOrEmpty(val))
                        {
                            string name = val.Split(',')[0].Trim().Trim('"', '\'');
                            if (!string.IsNullOrEmpty(name)) run.FontFamily = new FontFamily(name);
                        }
                        else if (key == "font-size")
                        {
                            string num = new string(val.TakeWhile(c => char.IsDigit(c) || c == '.').ToArray());
                            if (double.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out double fs) && fs > 0)
                                run.FontSize = fs;
                        }
                        else if (key == "color" || key == "background-color")
                        {
                            string hex = val.StartsWith("#") ? val.Substring(1) : val;
                            if (hex.Length == 6 && ColorConverter.ConvertFromString("#" + hex) is Color col)
                            {
                                var brush = new SolidColorBrush(col);
                                if (key == "color") run.Foreground = brush;
                                else run.Background = brush;
                            }
                        }
                        else if (key == "text-decoration" && val.IndexOf("underline", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            run.TextDecorations = TextDecorations.Underline;
                        }
                        else if (key == "font-weight" && (val == "bold" || val == "700"))
                        {
                            run.FontWeight = FontWeights.Bold;
                        }
                        else if (key == "font-style" && val == "italic")
                        {
                            run.FontStyle = FontStyles.Italic;
                        }
                    }
                    catch { }
                }
            }
            p.Inlines.Add(run);
        }

        /// <summary>把 ImageSource 编成 PNG 的 data URI；失败返回 null。</summary>
        private static string ImageSourceToDataUri(ImageSource src)
        {
            try
            {
                BitmapSource bs = src as BitmapSource;
                if (bs == null) return null;
                // 冻结的 BitmapFrame 用 Clone 确保可编码
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bs));
                using (var ms = new MemoryStream())
                {
                    enc.Save(ms);
                    return "data:image/png;base64," + Convert.ToBase64String(ms.ToArray());
                }
            }
            catch { return null; }
        }

        /// <summary>
        /// 把 HTML（含 base64 图片）还原成 FlowDocument。
        /// 用正则解析 <p>、<img>、<a>、<strong>/<b>、<em>/<i>，其余按文本处理。
        /// </summary>
        public static FlowDocument FromHtml(string html)
        {
            var doc = new FlowDocument();
            if (string.IsNullOrEmpty(html)) return doc;
            string s = html.Replace("\r\n", "\n").Replace("\r", "\n");
            int pos = 0;
            while (pos < s.Length)
            {
                while (pos < s.Length && char.IsWhiteSpace(s[pos])) pos++;
                if (pos >= s.Length) break;
                if (s[pos] != '<')
                {
                    int next = s.IndexOf('<', pos);
                    if (next < 0) next = s.Length;
                    string txt = s.Substring(pos, next - pos);
                    if (!string.IsNullOrWhiteSpace(txt))
                    {
                        var tp = new Paragraph();
                        ParseInlineHtml(txt, tp);
                        if (tp.Inlines.Count == 0) tp.Inlines.Add(new Run(WebUtility.HtmlDecode(txt)));
                        doc.Blocks.Add(tp);
                    }
                    pos = next;
                    continue;
                }
                if (string.CompareOrdinal(s, pos, "<!--", 0, 4) == 0)
                {
                    int ce = s.IndexOf("-->", pos + 4, StringComparison.Ordinal);
                    pos = ce < 0 ? s.Length : ce + 3;
                    continue;
                }
                // 表格：整块解析，支持 rowspan / colspan 与单元格内文本
                if (Regex.IsMatch(s.Substring(pos), @"^(?is)<table\b[^>]*>"))
                {
                    int openEnd = s.IndexOf('>', pos);
                    int close = s.IndexOf("</table>", openEnd + 1, StringComparison.OrdinalIgnoreCase);
                    string inner = close < 0 ? s.Substring(openEnd + 1) : s.Substring(openEnd + 1, close - openEnd - 1);
                    var table = ParseTableHtml(inner);
                    if (table != null) doc.Blocks.Add(table);
                    pos = close < 0 ? s.Length : close + "</table>".Length;
                    continue;
                }
                // 标题 H1-H4
                var hm = Regex.Match(s.Substring(pos), @"^(?is)<h([1-4])\b[^>]*>");
                if (hm.Success)
                {
                    int lv = hm.Groups[1].Value[0] - '0';
                    int openEnd = s.IndexOf('>', pos);
                    string closeTag = "</h" + lv + ">";
                    int close = s.IndexOf(closeTag, openEnd + 1, StringComparison.OrdinalIgnoreCase);
                    string inner = close < 0 ? s.Substring(openEnd + 1) : s.Substring(openEnd + 1, close - openEnd - 1);
                    var hp = new Paragraph();
                    ParseInlineHtml(inner, hp);
                    if (hp.Inlines.Count == 0 && !string.IsNullOrEmpty(StripTags(inner)))
                        hp.Inlines.Add(new Run(WebUtility.HtmlDecode(StripTags(inner))));
                    ApplyHeading(hp, lv);
                    doc.Blocks.Add(hp);
                    pos = close < 0 ? s.Length : close + closeTag.Length;
                    continue;
                }
                // 分割线
                var hr = Regex.Match(s.Substring(pos), @"^(?is)<hr\b[^>]*/?>");
                if (hr.Success)
                {
                    doc.Blocks.Add(CreateDivider());
                    pos += hr.Length;
                    continue;
                }
                // 普通段落 / div
                var pm = Regex.Match(s.Substring(pos), @"^(?is)<(p|div)\b[^>]*>");
                if (pm.Success)
                {
                    string tag = pm.Groups[1].Value.ToLowerInvariant();
                    int openEnd = s.IndexOf('>', pos);
                    string closeTag = "</" + tag + ">";
                    int close = s.IndexOf(closeTag, openEnd + 1, StringComparison.OrdinalIgnoreCase);
                    // 嵌套 div 时找到配对的结束标签
                    if (tag == "div")
                    {
                        int depth = 1, scan = openEnd + 1;
                        while (depth > 0)
                        {
                            var nextOpen = Regex.Match(s.Substring(scan), @"(?is)<div\b[^>]*>");
                            var nextClose = Regex.Match(s.Substring(scan), @"(?is)</div\s*>");
                            if (!nextClose.Success) { close = -1; break; }
                            if (nextOpen.Success && nextOpen.Index < nextClose.Index)
                            {
                                depth++; scan += nextOpen.Index + nextOpen.Length;
                            }
                            else
                            {
                                depth--; scan += nextClose.Index + nextClose.Length;
                                if (depth == 0) close = scan - nextClose.Length;
                            }
                        }
                    }
                    string inner = close < 0 ? s.Substring(openEnd + 1) : s.Substring(openEnd + 1, close - openEnd - 1);
                    var p = new Paragraph();
                    ParseInlineHtml(inner, p);
                    doc.Blocks.Add(p);
                    pos = close < 0 ? s.Length : close + closeTag.Length;
                    continue;
                }
                if (Regex.IsMatch(s.Substring(pos), @"^(?is)<br\s*/?>"))
                {
                    doc.Blocks.Add(new Paragraph());
                    pos += Regex.Match(s.Substring(pos), @"^(?is)<br\s*/?>").Length;
                    continue;
                }
                // 其它不识别的标签：跳过该标签，避免死循环
                int gt = s.IndexOf('>', pos);
                pos = gt < 0 ? s.Length : gt + 1;
            }
            return doc;
        }

        private static int ParseSpanAttr(string attrs, string name)
        {
            string v = HtmlAttrValue(attrs, name);
            int n;
            if (int.TryParse(v, out n)) return Math.Max(1, Math.Min(50, n));
            return 1;
        }

        private static Table ParseTableHtml(string inner)
        {
            if (string.IsNullOrWhiteSpace(inner)) return null;
            var rows = Regex.Matches(inner, @"(?is)<tr\b[^>]*>(.*?)</tr>");
            if (rows.Count == 0) return null;
            var occ = new List<List<bool>>();
            int rowIndex = 0, maxCols = 0, cellCount = 0;
            foreach (Match rm in rows)
            {
                string rowHtml = rm.Groups[1].Value;
                int c = 0;
                foreach (Match cm in Regex.Matches(rowHtml, @"(?is)<t[dh]\b([^>]*)>(.*?)</t[dh]>"))
                {
                    while (SlotBool(occ, rowIndex, c)) c++;
                    string attrs = cm.Groups[1].Value;
                    int rs = ParseSpanAttr(attrs, "rowspan");
                    int cs = ParseSpanAttr(attrs, "colspan");
                    for (int rr = rowIndex; rr < rowIndex + rs; rr++)
                        for (int cc = c; cc < c + cs; cc++) MarkBool(occ, rr, cc);
                    cellCount++;
                    c += cs;
                    if (c > maxCols) maxCols = c;
                }
                rowIndex++;
            }
            if (cellCount == 0 || maxCols == 0) return null;

            var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 8, 0, 10), Background = System.Windows.Media.Brushes.Transparent };
            for (int c = 0; c < maxCols; c++)
                table.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
            var rowsOut = new List<TableRow>();
            for (int r = 0; r < rowIndex; r++)
            {
                var tr = new TableRow();
                rowsOut.Add(tr);
            }
            var cellsByRow = new List<List<TableCell>>();
            for (int r = 0; r < rowIndex; r++) cellsByRow.Add(new List<TableCell>());
            // 按原顺序重建单元格（保留 rowspan / colspan）
            int rowIdx = 0;
            foreach (Match rm in rows)
            {
                string rowHtml = rm.Groups[1].Value;
                foreach (Match cm in Regex.Matches(rowHtml, @"(?is)<t[dh]\b([^>]*)>(.*?)</t[dh]>"))
                {
                    string attrs = cm.Groups[1].Value;
                    int rs = Math.Max(1, Math.Min(ParseSpanAttr(attrs, "rowspan"), Math.Max(1, rowIndex - rowIdx)));
                    int cs = ParseSpanAttr(attrs, "colspan");
                    var cell = new TableCell();
                    // 单元格底色用主题表格资源（含透明模式专用配色），不要写死 Transparent，
                    // 否则打开已保存的速记时表格和壁纸糊在一起看不清。
                    try { cell.SetResourceReference(TableCell.BackgroundProperty, "TableCellBg"); }
                    catch { cell.Background = System.Windows.Media.Brushes.Transparent; }
                    try { cell.SetResourceReference(TableCell.ForegroundProperty, "NoteText"); } catch { }
                    cell.Padding = new Thickness(7, 5, 7, 5);
                    cell.BorderThickness = new Thickness(1);
                    try { cell.SetResourceReference(TableCell.BorderBrushProperty, "TableCellBorder"); } catch { }
                    cell.RowSpan = rs;
                    cell.ColumnSpan = cs;
                    var p = new Paragraph();
                    string ch = Regex.Replace(cm.Groups[2].Value, @"(?is)</?p\b[^>]*>", " ");
                    ch = Regex.Replace(ch, @"(?is)</?div\b[^>]*>", "<br>");
                    ParseInlineHtml(ch, p);
                    if (p.Inlines.Count == 0) p.Inlines.Add(new Run(""));
                    p.Margin = new Thickness(0, 1, 0, 1);
                    cell.Blocks.Add(p);
                    cellsByRow[rowIdx].Add(cell);
                }
                rowIdx++;
            }
            var group = new TableRowGroup();
            for (int r = 0; r < rowIndex; r++)
            {
                var tr = rowsOut[r];
                foreach (var cell in cellsByRow[r]) tr.Cells.Add(cell);
                group.Rows.Add(tr);
            }
            table.RowGroups.Add(group);
            // 被跨行合并盖住的空 <tr> 在 WPF 里高度为 0，补高度占位段落，避免 RowSpan>1 的合并格被压成一行
            try
            {
                var gm = TableOps.Build(table);
                TableOps.ApplyRowHeightFillers(gm);
            }
            catch { }
            return table;
        }

        private static bool SlotBool(List<List<bool>> occ, int r, int c)
        {
            if (r < 0 || c < 0 || r >= occ.Count || c >= occ[r].Count) return false;
            return occ[r][c];
        }

        private static void MarkBool(List<List<bool>> occ, int r, int c)
        {
            while (occ.Count <= r) occ.Add(new List<bool>());
            while (occ[r].Count <= c) occ[r].Add(false);
            occ[r][c] = true;
        }

        private static void AddInlineHtml(FlowDocument doc, Paragraph p, string text)
        {
            if (!string.IsNullOrEmpty(text)) p.Inlines.Add(new Run(WebUtility.HtmlDecode(text)));
            doc.Blocks.Add(p);
        }

        private static string StripTags(string s)
        {
            return Regex.Replace(s, @"(?s)<[^>]+>", "");
        }

        private static readonly Regex InlineRe = new Regex(
            @"(?is)<span\b(?<audioattrs>[^>]*\bclass\s*=\s*""[^""]*\bdn-audio\b[^""]*""[^>]*)>.*?</span>|" +
            @"<img\b[^>]*src\s*=\s*""(?<img>[^""]+)""[^>]*/?>|" +
            @"<a\b[^>]*href\s*=\s*""(?<href>[^""]+)""[^>]*>(?<atext>.*?)</a>|" +
            @"<span\b[^>]*style\s*=\s*""(?<style>[^""]*)""[^>]*>(?<stext>.*?)</span>|" +
            @"<font\b(?<fontattrs>[^>]*)>(?<ftext>.*?)</font>|" +
            @"<strong\b[^>]*>(?<strong>.*?)</strong>|<b\b[^>]*>(?<b>.*?)</b>|" +
            @"<em\b[^>]*>(?<em>.*?)</em>|<i\b[^>]*>(?<i>.*?)</i>|" +
            @"<u\b[^>]*>(?<u>.*?)</u>|" +
            @"(?<br><br\s*/?>)|(?<text>[^<]+)", RegexOptions.Compiled);

        private static bool IsAudioExt(string ext)
        {
            switch ((ext ?? "").ToLowerInvariant())
            {
                case ".mp3": case ".wav": case ".ogg": case ".oga": case ".opus":
                case ".m4a": case ".m4b": case ".webm": case ".flac": case ".aac":
                case ".wma":
                    return true;
                default:
                    return false;
            }
        }

        private static void ParseInlineHtml(string body, Paragraph p)
        {
            foreach (Match m in InlineRe.Matches(body))
            {
                if (m.Groups["audioattrs"].Success)
                {
                    string attrs = m.Groups["audioattrs"].Value;
                    string src = HtmlAttrValue(attrs, "data-src");
                    string nm = HtmlAttrValue(attrs, "data-name");
                    string audioName = WebUtility.HtmlDecode(string.IsNullOrEmpty(nm) ? "音频" : nm);
                    // 兼容 data:audio/... 以及 MIME 丢失后写成 data:application/octet-stream 但文件名是音频扩展名的旧数据
                    if (!string.IsNullOrEmpty(src) && (src.StartsWith("data:audio/", StringComparison.OrdinalIgnoreCase)
                        || (src.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && IsAudioExt(System.IO.Path.GetExtension(audioName)))))
                    {
                        var bar = new AudioBar(src, audioName);
                        var ic = new InlineUIContainer(bar);
                        bar.BindContainer(ic);
                        p.Inlines.Add(ic);
                    }
                }
                else if (m.Groups["img"].Success)       // <img src="data:...">
                {
                    var bi = DataUriToBitmapImage(m.Groups["img"].Value);
                    if (bi != null)
                    {
                        double iw = bi.PixelWidth > 0 ? bi.PixelWidth : 160;
                        double ih = bi.PixelHeight > 0 ? bi.PixelHeight : 80;
                        double scale = Math.Min(1.0, Math.Min(400.0 / iw, 300.0 / ih));
                        var img = new Image
                        {
                            Source = bi,
                            Stretch = Stretch.Uniform,
                            Width = Math.Max(1, iw * scale),
                            Height = Math.Max(1, ih * scale),
                            Margin = new Thickness(0, 4, 0, 4)
                        };
                        p.Inlines.Add(new InlineUIContainer(img));
                    }
                }
                else if (m.Groups["href"].Success) // <a href="...">text</a>
                {
                    string label = WebUtility.HtmlDecode(StripTags(m.Groups["atext"].Value));
                    var link = new Hyperlink(new Run(label));
                    try { link.NavigateUri = new Uri(m.Groups["href"].Value); } catch { }
                    p.Inlines.Add(link);
                }
                else if (m.Groups["style"].Success) // <span style="...">text</span>
                {
                    StyledText(m.Groups["style"].Value, m.Groups["stext"].Value, p);
                }
                else if (m.Groups["fontattrs"].Success) // 旧版 <font face="...">text</font>，转为等价 style
                {
                    StyledText(FontAttrsToCss(m.Groups["fontattrs"].Value), m.Groups["ftext"].Value, p);
                }
                else if (m.Groups["strong"].Success || m.Groups["b"].Success) // <strong>/<b>
                {
                    string t = WebUtility.HtmlDecode(StripTags(m.Groups["strong"].Success ? m.Groups["strong"].Value : m.Groups["b"].Value));
                    p.Inlines.Add(new Bold(new Run(t)));
                }
                else if (m.Groups["em"].Success || m.Groups["i"].Success) // <em>/<i>
                {
                    string t = WebUtility.HtmlDecode(StripTags(m.Groups["em"].Success ? m.Groups["em"].Value : m.Groups["i"].Value));
                    p.Inlines.Add(new Italic(new Run(t)));
                }
                else if (m.Groups["u"].Success) // <u>
                {
                    string t = WebUtility.HtmlDecode(StripTags(m.Groups["u"].Value));
                    var r = new Run(t);
                    r.TextDecorations = TextDecorations.Underline;
                    p.Inlines.Add(r);
                }
                else if (m.Groups["br"].Success) // <br>
                {
                    p.Inlines.Add(new LineBreak());
                }
                else if (m.Groups["text"].Success) // 文本
                {
                    string t = WebUtility.HtmlDecode(m.Groups["text"].Value);
                    if (!string.IsNullOrEmpty(t)) p.Inlines.Add(new Run(t));
                }
            }
        }

        /// <summary>读取 HTML 标签属性值（双引号 / 单引号）。</summary>
        private static string HtmlAttrValue(string attrs, string name)
        {
            if (string.IsNullOrEmpty(attrs)) return "";
            var m = Regex.Match(attrs, @"(?i)\b" + Regex.Escape(name) + @"\s*=\s*(?:""([^""]*)""|'([^']*)')");
            if (!m.Success) return "";
            return m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
        }

        private static BitmapImage DataUriToBitmapImage(string src)
        {
            try
            {
                if (string.IsNullOrEmpty(src)) return null;
                int comma = src.IndexOf(',');
                if (comma < 0 || !src.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)) return null;
                byte[] bytes = Convert.FromBase64String(src.Substring(comma + 1));
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.StreamSource = new MemoryStream(bytes);
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.EndInit();
                return bi;
            }
            catch { return null; }
        }
    }
}
