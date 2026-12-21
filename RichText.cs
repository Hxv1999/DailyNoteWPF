// 富文本辅助：段落 <-> 纯文本行互转、编号前缀替换（保留图片/超链接）、自动识别链接、XAML 持久化
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media.Imaging;

namespace DailyNote
{
    internal static class RichText
    {
        private static readonly Regex UrlRegex = new Regex(
            @"(?:(?:https?|ftp)://|www\.)[^\s<>()""'，。；！？、]+", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex MailRegex = new Regex(
            @"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}", RegexOptions.Compiled);

        /// <summary>把 FlowDocument 的每个顶层段落读成一行纯文本（图片为 \uFFFC，超链接为其文本）。</summary>
        public static string[] GetLines(FlowDocument doc)
        {
            var lines = new List<string>();
            foreach (Block b in doc.Blocks)
            {
                var p = b as Paragraph;
                lines.Add(p == null ? "" : new TextRange(p.ContentStart, p.ContentEnd).Text);
            }
            return lines.ToArray();
        }

        public static string GetText(FlowDocument doc)
        {
            return string.Join("\n", GetLines(doc));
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
        /// WPF 的 GetPositionAtOffset 在段落/内联边界会多算 1 个位置，故按实际选中文本长度校正。
        /// </summary>
        private static TextPointer PositionAtTextLength(Paragraph p, int chars)
        {
            if (chars <= 0) return p.ContentStart;
            for (int extra = 0; extra <= 3; extra++)
            {
                TextPointer tp = p.ContentStart.GetPositionAtOffset(chars + extra);
                if (tp == null) continue;
                string selected = new TextRange(p.ContentStart, tp).Text;
                if (selected.Length == chars) return tp;
            }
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
                TextPointer end = PositionAtTextLength(p, Math.Max(0, oldLen));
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

        /// <summary>文档是否含图片/超链接等富内容（决定是否需要 companion 文件）。</summary>
        public static bool HasRichContent(FlowDocument doc)
        {
            foreach (Block b in doc.Blocks)
            {
                var p = b as Paragraph;
                if (p == null) continue;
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
    }
}
