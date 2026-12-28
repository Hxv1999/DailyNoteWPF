// 表格编辑：逻辑网格模型、多单元格合并、插入/新增/删除行列（WPF FlowDocument Table）
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace DailyNote
{
    internal sealed class TableCellRef
    {
        public TableCell Cell;
        public int Row;
        public int Col;
        public int RowSpan = 1;
        public int ColSpan = 1;
    }

    internal sealed class TableGrid
    {
        public Table Table;
        public int Rows;
        public int Cols;
        public List<TableCellRef> Cells = new List<TableCellRef>();
        public TableCellRef[,] Grid;
    }

    internal static class TableOps
    {
        // 被跨行合并单元格整行盖住的空 <tr>（行里没有任何自己的单元格）在 WPF Table 里高度会变成 0，
        // 导致 RowSpan=2 的合并格只渲染成一行高（看起来「合并成一行」）。
        // 给跨到这一行的单元格补一个隐藏的“高度占位段落”（只参与布局，不写入 HTML）。
        public const string RowFillerTag = "dnRowHeightFiller";

        public static Paragraph CreateRowHeightFiller()
        {
            return new Paragraph(new Run(""))
            {
                Margin = new Thickness(0),
                LineHeight = 29,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                Tag = RowFillerTag
            };
        }

        public static bool IsRowHeightFiller(Block b)
        {
            return b is Paragraph p && Equals(p.Tag, RowFillerTag);
        }

        /// <summary>按当前网格重算高度占位段落：每个跨行合并格按 RowSpan-1 补高度占位段落。
        /// WPF 的 RowSpan 单元格不会自动撑满被覆盖的行（只要被覆盖行里还有其它单元格，合并格仍只按一行高度显示），
        /// 因此不能只在“整行都被盖住”时补，必须每个额外跨行都补一段，合并格才会像飞牛端 HTML 一样保持应有的多行高度。</summary>
        public static void ApplyRowHeightFillers(TableGrid m)
        {
            if (m == null) return;
            foreach (var cr in m.Cells)
            {
                if (cr.Cell == null) continue;
                var old = new List<Block>();
                foreach (Block b in cr.Cell.Blocks) if (IsRowHeightFiller(b)) old.Add(b);
                foreach (var b in old) cr.Cell.Blocks.Remove(b);
            }
            foreach (var cr in m.Cells)
            {
                if (cr.Cell == null) continue;
                int extra = Math.Max(0, cr.RowSpan - 1);
                for (int i = 0; i < extra; i++) cr.Cell.Blocks.Add(CreateRowHeightFiller());
            }
        }

        public static TableCell NewCell()
        {
            var cell = new TableCell(new Paragraph());
            // 单元格用主题表格底色（含透明模式专用的半透明卡片底色），而不是完全透明，
            // 这样在浅灰纸色 / 深色 / 透明模式下都能看清单元格区域，不会「透明到看不清」。
            try { cell.SetResourceReference(TableCell.BackgroundProperty, "TableCellBg"); }
            catch { cell.Background = Brushes.Transparent; }
            try { cell.SetResourceReference(TableCell.ForegroundProperty, "NoteText"); } catch { }
            cell.Padding = new Thickness(7, 5, 7, 5);
            cell.BorderThickness = new Thickness(1);
            try { cell.SetResourceReference(TableCell.BorderBrushProperty, "TableCellBorder"); } catch { }
            cell.Blocks.FirstBlock.Margin = new Thickness(0, 1, 0, 1);
            return cell;
        }

        public static Table CreateTable(int rows, int cols)
        {
            rows = Math.Max(1, rows);
            cols = Math.Max(1, cols);
            var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 8, 0, 10), Background = Brushes.Transparent };
            var group = new TableRowGroup();
            table.RowGroups.Add(group);
            for (int c = 0; c < cols; c++)
                table.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
            for (int r = 0; r < rows; r++)
            {
                var row = new TableRow();
                for (int c = 0; c < cols; c++) row.Cells.Add(NewCell());
                group.Rows.Add(row);
            }
            return table;
        }

        public static List<TableRow> RowsOf(Table table)
        {
            var rows = new List<TableRow>();
            if (table == null) return rows;
            foreach (TableRowGroup g in table.RowGroups)
                foreach (TableRow r in g.Rows) rows.Add(r);
            return rows;
        }

        public static TableGrid Build(Table table)
        {
            var m = new TableGrid { Table = table };
            var rows = RowsOf(table);
            var occ = new List<List<TableCellRef>>();
            int maxCols = 0;
            for (int r = 0; r < rows.Count; r++)
            {
                int c = 0;
                foreach (TableCell cell in rows[r].Cells)
                {
                    while (Slot(occ, r, c) != null) c++;
                    int cs = Math.Max(1, cell.ColumnSpan);
                    int rs = Math.Max(1, Math.Min(cell.RowSpan, Math.Max(1, rows.Count - r)));
                    var cr = new TableCellRef { Cell = cell, Row = r, Col = c, RowSpan = rs, ColSpan = cs };
                    for (int rr = r; rr < r + rs; rr++)
                        for (int cc = c; cc < c + cs; cc++) Occupy(occ, rr, cc, cr);
                    m.Cells.Add(cr);
                    c += cs;
                    if (c > maxCols) maxCols = c;
                }
            }
            m.Rows = rows.Count;
            m.Cols = maxCols;
            RebuildGrid(m);
            return m;
        }

        private static TableCellRef Slot(List<List<TableCellRef>> occ, int r, int c)
        {
            if (r < 0 || c < 0 || r >= occ.Count || c >= occ[r].Count) return null;
            return occ[r][c];
        }

        private static void Occupy(List<List<TableCellRef>> occ, int r, int c, TableCellRef cr)
        {
            while (occ.Count <= r) occ.Add(new List<TableCellRef>());
            while (occ[r].Count <= c) occ[r].Add(null);
            occ[r][c] = cr;
        }

        public static void RebuildGrid(TableGrid m)
        {
            int R = m.Rows, C = m.Cols;
            foreach (var cr in m.Cells)
            {
                if (cr.Row + cr.RowSpan > R) R = cr.Row + cr.RowSpan;
                if (cr.Col + cr.ColSpan > C) C = cr.Col + cr.ColSpan;
            }
            m.Rows = R; m.Cols = C;
            m.Grid = new TableCellRef[Math.Max(0, R), Math.Max(0, C)];
            foreach (var cr in m.Cells)
                for (int rr = cr.Row; rr < cr.Row + cr.RowSpan && rr < R; rr++)
                    for (int cc = cr.Col; cc < cr.Col + cr.ColSpan && cc < C; cc++)
                        m.Grid[rr, cc] = cr;
        }

        public static void Render(TableGrid m)
        {
            if (m == null || m.Table == null) return;
            // 先把现有行取出并清空单元格引用，再把原有 TableCell 重新挂到新行里
            ApplyRowHeightFillers(m);
            var oldRows = RowsOf(m.Table);
            foreach (var row in oldRows) row.Cells.Clear();
            m.Table.RowGroups.Clear();

            while (m.Table.Columns.Count > m.Cols) m.Table.Columns.RemoveAt(m.Table.Columns.Count - 1);
            while (m.Table.Columns.Count < m.Cols)
                m.Table.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });

            var group = new TableRowGroup();
            for (int r = 0; r < m.Rows; r++)
            {
                var row = new TableRow();
                for (int c = 0; c < m.Cols; c++)
                {
                    var cr = (r < m.Grid.GetLength(0) && c < m.Grid.GetLength(1)) ? m.Grid[r, c] : null;
                    if (cr == null || cr.Row != r || cr.Col != c) continue;
                    cr.Cell.RowSpan = cr.RowSpan;
                    cr.Cell.ColumnSpan = cr.ColSpan;
                    if (cr.Cell.Blocks.Count == 0) cr.Cell.Blocks.Add(new Paragraph());
                    row.Cells.Add(cr.Cell);
                }
                group.Rows.Add(row);
            }
            m.Table.RowGroups.Add(group);
        }

        private static TableCellRef NewRef(int r, int c) =>
            new TableCellRef { Cell = NewCell(), Row = r, Col = c, RowSpan = 1, ColSpan = 1 };

        public static void InsertRow(TableGrid m, int at)
        {
            at = Math.Max(0, Math.Min(m.Rows, at));
            int oldR = m.Rows;
            foreach (var cr in m.Cells)
            {
                if (cr.Row < at && cr.Row + cr.RowSpan > at) cr.RowSpan++;
                else if (cr.Row >= at) cr.Row++;
            }
            m.Rows = oldR + 1;
            RebuildGrid(m);
            for (int c = 0; c < m.Cols; c++)
                if (m.Grid[at, c] == null) m.Cells.Add(NewRef(at, c));
            RebuildGrid(m);
        }

        public static void InsertCol(TableGrid m, int at)
        {
            at = Math.Max(0, Math.Min(m.Cols, at));
            int oldC = m.Cols;
            foreach (var cr in m.Cells)
            {
                if (cr.Col < at && cr.Col + cr.ColSpan > at) cr.ColSpan++;
                else if (cr.Col >= at) cr.Col++;
            }
            m.Cols = oldC + 1;
            RebuildGrid(m);
            for (int r = 0; r < m.Rows; r++)
                if (m.Grid[r, at] == null) m.Cells.Add(NewRef(r, at));
            RebuildGrid(m);
        }

        public static void DeleteRow(TableGrid m, int r)
        {
            var kept = new List<TableCellRef>();
            foreach (var cr in m.Cells)
            {
                if (cr.Row == r)
                {
                    if (cr.RowSpan > 1) { cr.RowSpan--; kept.Add(cr); }
                }
                else if (cr.Row < r && cr.Row + cr.RowSpan > r)
                {
                    cr.RowSpan--; kept.Add(cr);
                }
                else if (cr.Row > r)
                {
                    cr.Row--; kept.Add(cr);
                }
                else kept.Add(cr);
            }
            m.Rows = Math.Max(0, m.Rows - 1);
            m.Cells = kept;
            RebuildGrid(m);
        }

        public static void DeleteCol(TableGrid m, int c)
        {
            var kept = new List<TableCellRef>();
            foreach (var cr in m.Cells)
            {
                if (cr.Col == c)
                {
                    if (cr.ColSpan > 1) { cr.ColSpan--; kept.Add(cr); }
                }
                else if (cr.Col < c && cr.Col + cr.ColSpan > c)
                {
                    cr.ColSpan--; kept.Add(cr);
                }
                else if (cr.Col > c)
                {
                    cr.Col--; kept.Add(cr);
                }
                else kept.Add(cr);
            }
            m.Cols = Math.Max(0, m.Cols - 1);
            m.Cells = kept;
            RebuildGrid(m);
        }

        public static TableCellRef Merge(TableGrid m, IList<TableCellRef> selected)
        {
            if (m == null || selected == null || selected.Count < 2) return null;
            int minR = int.MaxValue, minC = int.MaxValue, maxR = -1, maxC = -1;
            foreach (var cr in selected)
            {
                minR = Math.Min(minR, cr.Row); minC = Math.Min(minC, cr.Col);
                maxR = Math.Max(maxR, cr.Row + cr.RowSpan - 1);
                maxC = Math.Max(maxC, cr.Col + cr.ColSpan - 1);
            }
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (var cr in m.Cells)
                {
                    int cr1 = cr.Row + cr.RowSpan - 1, cc1 = cr.Col + cr.ColSpan - 1;
                    bool hit = !(cr1 < minR || cr.Row > maxR || cc1 < minC || cr.Col > maxC);
                    if (!hit) continue;
                    if (cr.Row < minR) { minR = cr.Row; changed = true; }
                    if (cr.Col < minC) { minC = cr.Col; changed = true; }
                    if (cr1 > maxR) { maxR = cr1; changed = true; }
                    if (cc1 > maxC) { maxC = cc1; changed = true; }
                }
            }
            TableCellRef top = null;
            foreach (var cr in m.Cells)
                if (cr.Row == minR && cr.Col == minC) { top = cr; break; }
            if (top == null) return null;
            var keep = new List<TableCellRef>();
            var carry = new List<string>();
            foreach (var cr in m.Cells)
            {
                if (cr == top) { keep.Add(cr); continue; }
                bool inside = cr.Row >= minR && cr.Row <= maxR && cr.Col >= minC && cr.Col <= maxC;
                if (!inside) keep.Add(cr);
                else
                {
                    string txt = new TextRange(cr.Cell.ContentStart, cr.Cell.ContentEnd).Text;
                    if (!string.IsNullOrWhiteSpace(txt)) carry.Add(txt.Trim());
                }
            }
            // 合并时把被并入单元格的文字保留到左上角单元格，避免内容丢失
            if (carry.Count > 0 && top.Cell != null)
            {
                bool topHas = !string.IsNullOrWhiteSpace(new TextRange(top.Cell.ContentStart, top.Cell.ContentEnd).Text);
                if (!topHas) top.Cell.Blocks.Clear();
                foreach (string line in carry)
                {
                    var np = new Paragraph(new Run(line)) { Margin = new Thickness(0, 1, 0, 1) };
                    top.Cell.Blocks.Add(np);
                }
                if (top.Cell.Blocks.Count == 0) top.Cell.Blocks.Add(new Paragraph());
            }
            top.RowSpan = maxR - minR + 1;
            top.ColSpan = maxC - minC + 1;
            m.Cells = keep;
            RebuildGrid(m);
            return top;
        }

        public static TableCellRef Find(TableGrid m, TableCell cell)
        {
            if (m == null || cell == null) return null;
            foreach (var cr in m.Cells) if (cr.Cell == cell) return cr;
            return null;
        }

        public static TableCellRef At(TableGrid m, int r, int c)
        {
            if (m == null || m.Grid == null) return null;
            if (r < 0 || c < 0 || r >= m.Grid.GetLength(0) || c >= m.Grid.GetLength(1)) return null;
            return m.Grid[r, c];
        }

        public static Table FindTable(TextPointer pos)
        {
            try
            {
                DependencyObject d = pos == null ? null : pos.Parent;
                while (d != null && !(d is Table))
                    d = System.Windows.LogicalTreeHelper.GetParent(d);
                return d as Table;
            }
            catch { return null; }
        }

        public static TableCell FindTableCell(TextPointer pos)
        {
            try
            {
                DependencyObject d = pos == null ? null : pos.Parent;
                while (d != null && !(d is TableCell))
                {
                    if (d is Table) return null;
                    d = System.Windows.LogicalTreeHelper.GetParent(d);
                }
                return d as TableCell;
            }
            catch { return null; }
        }

        public static Paragraph CellParagraph(TableCell cell)
        {
            if (cell == null) return null;
            foreach (Block b in cell.Blocks)
                if (b is Paragraph p) return p;
            var np = new Paragraph();
            cell.Blocks.Add(np);
            return np;
        }

        public static List<TableCell> SelectedCells(TableGrid m, TextRange selection)
        {
            var list = new List<TableCell>();
            if (m == null || selection == null) return list;
            bool empty = selection.IsEmpty;
            foreach (var cr in m.Cells)
            {
                bool hit;
                if (empty)
                    hit = selection.Start.CompareTo(cr.Cell.ContentStart) >= 0 &&
                          selection.Start.CompareTo(cr.Cell.ContentEnd) <= 0;
                else
                    hit = cr.Cell.ContentStart.CompareTo(selection.End) < 0 &&
                          cr.Cell.ContentEnd.CompareTo(selection.Start) > 0;
                if (hit) list.Add(cr.Cell);
            }
            return list;
        }

        }
}