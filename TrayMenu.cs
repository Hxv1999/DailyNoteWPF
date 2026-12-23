using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace DailyNote
{
    /// <summary>托盘右键菜单项对应的线性图标。</summary>
    public enum TrayActionIcon { None, Open, Exit }

    /// <summary>托盘菜单当前主题配色（浅色 / 深色）。</summary>
    internal sealed class TrayMenuPalette
    {
        public Color Bg, Border, Text, Sub, Icon, HoverBg, HoverText, HoverIcon, Sep;
        public Color DangerText, DangerHoverBg, DangerHoverText;

        public static TrayMenuPalette Create(bool dark, Color accent)
        {
            if (dark)
            {
                return new TrayMenuPalette
                {
                    Bg = Color.FromArgb(0x24, 0x2A, 0x33),
                    Border = Color.FromArgb(0x3D, 0x47, 0x55),
                    Text = Color.FromArgb(0xE8, 0xED, 0xF4),
                    Sub = Color.FromArgb(0x93, 0xA0, 0xB0),
                    Icon = Color.FromArgb(0x9C, 0xC3, 0xF2),
                    HoverBg = Color.FromArgb(0x33, 0x45, 0x5C),
                    HoverText = Color.FromArgb(0xEC, 0xF4, 0xFF),
                    HoverIcon = Color.FromArgb(0xCF, 0xE3, 0xFF),
                    Sep = Color.FromArgb(0x35, 0x3E, 0x4A),
                    DangerText = Color.FromArgb(0xF2, 0x94, 0x86),
                    DangerHoverBg = Color.FromArgb(0x4C, 0x2C, 0x2C),
                    DangerHoverText = Color.FromArgb(0xFF, 0xBC, 0xB0)
                };
            }
            return new TrayMenuPalette
            {
                Bg = Color.FromArgb(0xFC, 0xFD, 0xFE),
                Border = Color.FromArgb(0xDC, 0xE3, 0xEC),
                Text = Color.FromArgb(0x1F, 0x2D, 0x3D),
                Sub = Color.FromArgb(0x88, 0x96, 0xA6),
                Icon = accent,
                HoverBg = Color.FromArgb(0xEA, 0xF2, 0xFC),
                HoverText = Color.FromArgb(0x24, 0x55, 0x8F),
                HoverIcon = Color.FromArgb(0x2B, 0x5D, 0x99),
                Sep = Color.FromArgb(0xE7, 0xEC, 0xF2),
                DangerText = Color.FromArgb(0xC0, 0x39, 0x2B),
                DangerHoverBg = Color.FromArgb(0xFD, 0xEC, 0xEA),
                DangerHoverText = Color.FromArgb(0xA9, 0x26, 0x1A)
            };
        }
    }

    /// <summary>
    /// 托盘右键菜单：圆角卡片、品牌头部、线性图标、悬停高亮、退出红色警示，浅/深色主题自动跟随。
    /// 通过自定义 ToolStripRenderer 绘制，不依赖系统默认的方正菜单样式。
    /// </summary>
    public sealed class TrayMenu : ContextMenuStrip
    {
        internal TrayMenuPalette Palette { get; private set; }
        internal Image Logo { get; private set; }
        internal string VersionText { get; private set; } = "";
        internal Font TitleFont { get; private set; }
        internal Font VersionFont { get; private set; }
        internal float UiScale => Math.Max(1f, DeviceDpi / 96f);

        private readonly ToolStripMenuItem header;
        private bool dpiApplied;

        public TrayMenu()
        {
            AutoSize = false;
            Size = new Size(228, 170);
            DropShadowEnabled = true;
            ShowImageMargin = false;
            ShowCheckMargin = false;
            Padding = new Padding(6);
            Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
            TitleFont = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold, GraphicsUnit.Point);
            VersionFont = new Font("Segoe UI", 8.25f, FontStyle.Regular, GraphicsUnit.Point);
            Renderer = new TrayMenuRenderer(this);
            SetTheme(false, Color.FromArgb(0x3F, 0x6E, 0xA8));

            header = new ToolStripMenuItem("每日速记")
            {
                Tag = "header", Enabled = false, AutoSize = false,
                Size = new Size(216, 52), Margin = Padding.Empty, Padding = Padding.Empty
            };
            Items.Add(header);
            Items.Add(new ToolStripSeparator { AutoSize = false, Size = new Size(216, 11), Margin = Padding.Empty });
        }

        public void SetTheme(bool dark, Color? accent = null)
        {
            var a = accent ?? (dark ? Color.FromArgb(0x8F, 0xBB, 0xEE) : Color.FromArgb(0x3F, 0x6E, 0xA8));
            Palette = TrayMenuPalette.Create(dark, a);
            BackColor = Palette.Bg;
            ForeColor = Palette.Text;
            Invalidate();
        }

        public void SetBrand(Image logo, string version)
        {
            var old = Logo;
            Logo = logo;
            old?.Dispose();
            VersionText = version ?? "";
            header.Text = "每日速记" + (string.IsNullOrEmpty(VersionText) ? "" : " " + VersionText);
            Invalidate();
        }

        public ToolStripMenuItem AddAction(string text, TrayActionIcon icon, bool danger)
        {
            var it = new ToolStripMenuItem(text)
            {
                Tag = icon, AutoSize = false, Size = new Size(216, 40),
                Margin = Padding.Empty, Padding = Padding.Empty, Font = Font,
                ForeColor = danger ? Palette.DangerText : Palette.Text
            };
            it.MouseEnter += (s, e) => Invalidate();
            it.MouseLeave += (s, e) => Invalidate();
            Items.Add(it);
            return it;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (!dpiApplied)
            {
                dpiApplied = true;
                float s = UiScale;
                foreach (ToolStripItem it in Items)
                {
                    if (it == header) it.Size = ScaleSize(216, 52, s);
                    else if (it is ToolStripSeparator) it.Size = ScaleSize(216, 11, s);
                    else it.Size = ScaleSize(216, 40, s);
                }
                ApplyMetrics();
            }
            UpdateRoundRegion();
        }

        /// <summary>
        /// 固定菜单尺寸并给菜单项加内边距。ContextMenuStrip 自带 AutoSize 在高 DPI 下会把宽度算成
        /// 未缩放值导致内容被裁切（版本号与右侧文字看不全），所以这里按实际项尺寸精确排版。
        /// </summary>
        private void ApplyMetrics()
        {
            float s = UiScale;
            int pad = (int)Math.Round(6 * s);
            int itemW = 0, totalH = 0;
            foreach (ToolStripItem it in Items)
            {
                itemW = Math.Max(itemW, it.Width);
                totalH += it.Height;
            }
            Size = new Size(itemW + pad * 2, totalH + pad * 2 + 2);
            for (int i = 0; i < Items.Count; i++)
            {
                var it = Items[i];
                it.Margin = new Padding(pad, i == 0 ? pad : 0, pad, i == Items.Count - 1 ? pad : 0);
            }
            PerformLayout();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            UpdateRoundRegion();
        }

        private static Size ScaleSize(int w, int h, float s)
        {
            return new Size((int)Math.Round(w * s), (int)Math.Round(h * s));
        }

        private void UpdateRoundRegion()
        {
            if (Width <= 0 || Height <= 0) return;
            int r = (int)Math.Round(12 * UiScale);
            using (var path = TrayMenuRenderer.RoundRect(new Rectangle(0, 0, Width, Height), r))
            {
                var old = Region;
                Region = new Region(path);
                old?.Dispose();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Logo?.Dispose(); Logo = null;
                TitleFont?.Dispose(); TitleFont = null;
                VersionFont?.Dispose(); VersionFont = null;
            }
            base.Dispose(disposing);
        }
    }

    internal sealed class TrayMenuRenderer : ToolStripProfessionalRenderer
    {
        private readonly TrayMenu menu;
        public TrayMenuRenderer(TrayMenu menu) : base(new TrayColorTable())
        {
            this.menu = menu;
            RoundedEdges = false;
        }

        private sealed class TrayColorTable : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground => Color.Transparent;
            public override Color MenuBorder => Color.Transparent;
            public override Color MenuItemBorder => Color.Transparent;
            public override Color ImageMarginGradientBegin => Color.Transparent;
            public override Color ImageMarginGradientMiddle => Color.Transparent;
            public override Color ImageMarginGradientEnd => Color.Transparent;
        }

        /// <summary>圆角矩形路径；radius 为圆角半径。</summary>
        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { p.AddRectangle(r); return p; }
            var arc = new RectangleF(r.X, r.Y, d, d);
            p.AddArc(arc, 180, 90);
            arc.X = r.Right - d; p.AddArc(arc, 270, 90);
            arc.Y = r.Bottom - d; p.AddArc(arc, 0, 90);
            arc.X = r.X; p.AddArc(arc, 90, 90);
            p.CloseFigure();
            return p;
        }

        private static bool IsHeader(ToolStripItem item) => (item.Tag as string) == "header";

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            var g = e.Graphics;
            var pal = menu.Palette;
            float s = menu.UiScale;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = RoundRect(new RectangleF(0, 0, e.ToolStrip.Width, e.ToolStrip.Height), 12 * s))
            using (var b = new SolidBrush(pal.Bg))
                g.FillPath(b, path);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            var g = e.Graphics;
            var pal = menu.Palette;
            float s = menu.UiScale;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float inset = 0.5f;
            using (var path = RoundRect(new RectangleF(inset, inset, e.ToolStrip.Width - inset * 2, e.ToolStrip.Height - inset * 2), 11.5f * s))
            using (var pen = new Pen(pal.Border, 1f))
                g.DrawPath(pen, path);
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (IsHeader(e.Item)) return;
            var g = e.Graphics;
            var pal = menu.Palette;
            float s = menu.UiScale;
            bool danger = e.Item.Tag is TrayActionIcon ai && ai == TrayActionIcon.Exit;
            bool selected = e.Item.Selected && e.Item.Enabled;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var rect = new RectangleF(0, 0, e.Item.Width, e.Item.Height);
            if (selected)
            {
                using (var path = RoundRect(rect, 8 * s))
                using (var b = new SolidBrush(danger ? pal.DangerHoverBg : pal.HoverBg))
                    g.FillPath(b, path);
            }

            var icon = e.Item.Tag as TrayActionIcon? ?? TrayActionIcon.None;
            if (icon == TrayActionIcon.None) return;
            Color ic = selected
                ? (danger ? pal.DangerHoverText : pal.HoverIcon)
                : (danger ? pal.DangerText : pal.Icon);
            using (var pen = new Pen(ic, 1.7f * s)
            {
                StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round
            })
            {
                float cx = 19 * s, cy = e.Item.Height / 2f;
                if (icon == TrayActionIcon.Open)
                {
                    // 主窗口：圆角窗口轮廓 + 标题栏分隔线
                    float w = 18 * s, h = 15 * s;
                    var wr = new RectangleF(cx - w / 2, cy - h / 2, w, h);
                    using (var wp = RoundRect(wr, 3.5f * s))
                        g.DrawPath(pen, wp);
                    g.DrawLine(pen, wr.X + 1.5f * s, wr.Y + 5.5f * s, wr.Right - 1.5f * s, wr.Y + 5.5f * s);
                }
                else if (icon == TrayActionIcon.Exit)
                {
                    // 退出：电源符号
                    float r = 7.5f * s;
                    g.DrawArc(pen, cx - r, cy - r + 1.5f * s, r * 2, r * 2, -52, 284);
                    g.DrawLine(pen, cx, cy - r - 1.5f * s, cx, cy - 1.5f * s);
                }
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            var g = e.Graphics;
            var pal = menu.Palette;
            float s = menu.UiScale;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            using (var sf = new StringFormat(StringFormat.GenericTypographic)
            {
                LineAlignment = StringAlignment.Center,
                Alignment = StringAlignment.Near,
                FormatFlags = StringFormatFlags.NoWrap
            })
            {
                if (IsHeader(e.Item))
                {
                    float pad = 14 * s;
                    float cy = e.Item.Height / 2f;
                    float tx = pad;
                    if (menu.Logo != null)
                    {
                        float ls = 27 * s;
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawImage(menu.Logo, new RectangleF(pad, cy - ls / 2f, ls, ls));
                        tx = pad + ls + 10 * s;
                    }
                    using (var tb = new SolidBrush(pal.Text))
                        g.DrawString("每日速记", menu.TitleFont, tb, new RectangleF(tx, 0, e.Item.Width - tx - pad - 50 * s, e.Item.Height), sf);
                    if (!string.IsNullOrEmpty(menu.VersionText))
                    {
                        using (var vb = new SolidBrush(pal.Sub))
                        {
                            var size = g.MeasureString(menu.VersionText, menu.VersionFont, int.MaxValue, sf);
                            g.DrawString(menu.VersionText, menu.VersionFont, vb,
                                new RectangleF(e.Item.Width - pad - size.Width, 0, size.Width + 2, e.Item.Height), sf);
                        }
                    }
                    return;
                }

                bool danger = e.Item.Tag is TrayActionIcon ai && ai == TrayActionIcon.Exit;
                bool selected = e.Item.Selected && e.Item.Enabled;
                Color color = selected
                    ? (danger ? pal.DangerHoverText : pal.HoverText)
                    : (danger ? pal.DangerText : pal.Text);
                float x = 45 * s;
                using (var b = new SolidBrush(color))
                    g.DrawString(e.Item.Text, e.TextFont ?? e.Item.Font, b,
                        new RectangleF(x, 0, e.Item.Width - x - 8 * s, e.Item.Height), sf);
            }
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            var g = e.Graphics;
            var pal = menu.Palette;
            float s = menu.UiScale;
            g.SmoothingMode = SmoothingMode.None;
            using (var pen = new Pen(pal.Sep, 1f))
                g.DrawLine(pen, 14 * s, e.Item.Height / 2f, e.Item.Width - 14 * s, e.Item.Height / 2f);
        }
    }
}
