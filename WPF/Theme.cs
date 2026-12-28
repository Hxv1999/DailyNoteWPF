// 统一主题引擎：主窗口 / 设置窗口 / 确认窗口共用同一套动态资源
// 两种外观（类纸 / 亚克力）× 三种配色（深色 / 浅色 / 跟随系统）
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace DailyNote
{
    public static class Theme
    {
        public const string Light = "light";
        public const string Dark = "dark";
        public const string System = "system";

        /// <summary>深色纸张配色，键与 Store.PaperColors 一一对应。
        /// 每项：底色 / 标题栏色 / 标题栏hover / 边框色 / 正文文字色 / 提示文字色</summary>
        private static readonly Dictionary<string, string[]> DarkPaperColors = new Dictionary<string, string[]>
        {
            { "经典", new[]{ "#1E201C", "#3B4A3B", "#4C5D4C", "#4B4938", "#E8E5DA", "#A9BFA9" } },
            { "奶油白",   new[]{ "#201E19", "#4B4128", "#5D5134", "#4B4532", "#EDE7D9", "#C8AC6E" } },
            { "米杏色",   new[]{ "#221C18", "#503A2A", "#624936", "#503E30", "#EDE3D9", "#D19A72" } },
            { "樱花粉",   new[]{ "#221B1D", "#50353B", "#62454C", "#50373B", "#EEDFE2", "#D394A2" } },
            { "薄荷绿",   new[]{ "#18231E", "#2F4D40", "#3D6050", "#314539", "#DEEBE3", "#91C4AA" } },
            { "雾霾蓝",   new[]{ "#1A2028", "#34475C", "#425971", "#354550", "#DEE8F2", "#94B5D8" } },
            { "薰衣草",   new[]{ "#1E1B26", "#423B59", "#524B6B", "#413B53", "#E6E1F1", "#AC9FCA" } },
            { "浅灰纸",   new[]{ "#1E2021", "#3A3E40", "#4A4E50", "#3C4042", "#E2E5E6", "#9AA4A8" } },
        };

        /// <summary>把配色模式解析为实际深浅：跟随系统时读取系统应用主题。</summary>
        public static bool IsDark(Store.Settings s)
        {
            string mode = s == null ? null : s.color_mode;
            if (string.IsNullOrEmpty(mode)) mode = Light;
            if (mode == System) return Ui.SystemUsesDarkMode;
            return mode == Dark;
        }

        public static string ModeText(Store.Settings s)
        {
            string mode = s == null ? null : s.color_mode;
            if (mode == Dark) return "深色";
            if (mode == System) return "跟随系统";
            return "浅色";
        }

        /// <summary>透明度百分比 -> 画刷 alpha。0=完全不透明，100=几乎全透。
        /// 深色模式保留更高的最低 alpha，保证在浅色壁纸上仍然是深色外观。</summary>
        public static byte TransparencyToAlpha(int transparency, bool dark = false)
        {
            double t = Math.Max(0, Math.Min(100, transparency)) / 100.0;
            return (byte)Math.Round(255 - t * (dark ? 205 : 247));
        }

        private static Color C(string hex) { return (Color)ColorConverter.ConvertFromString(hex); }
        private static SolidColorBrush B(string hex) { return new SolidColorBrush(C(hex)); }
        private static SolidColorBrush B(byte a, string hex)
        {
            Color c = C(hex); c.A = a; return new SolidColorBrush(c);
        }
        /// <summary>把强调色 b 按比例 t 混入底色 a，用于让导航栏等面板跟随当前主题色。</summary>
        private static Color Mix(Color a, Color b, double t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return Color.FromArgb(a.A,
                (byte)Math.Round(a.R + (b.R - a.R) * t),
                (byte)Math.Round(a.G + (b.G - a.G) * t),
                (byte)Math.Round(a.B + (b.B - a.B) * t));
        }
        private static void Set(string key, Brush brush) { Application.Current.Resources[key] = brush; }

        /// <summary>读取 Windows 系统强调色（透明/亚克力模式下日期高亮使用）。
        /// 优先取 DWM AccentColor（DWORD，ABGR），失败则回退到 WPF 窗口玻璃色。</summary>
        public static Color SystemAccentColor()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\DWM"))
                {
                    object v = k == null ? null : k.GetValue("AccentColor");
                    if (v != null)
                    {
                        uint abgr = unchecked((uint)Convert.ToInt32(v));
                        byte a = (byte)((abgr >> 24) & 0xFF);
                        byte b = (byte)((abgr >> 16) & 0xFF);
                        byte g = (byte)((abgr >> 8) & 0xFF);
                        byte r = (byte)(abgr & 0xFF);
                        return Color.FromArgb(a == 0 ? (byte)255 : a, r, g, b);
                    }
                }
            }
            catch { }
            try
            {
                Color glass = SystemParameters.WindowGlassColor;
                if (glass.A > 0) return Color.FromArgb(255, glass.R, glass.G, glass.B);
            }
            catch { }
            return C("#3F6EA8");
        }

        /// <summary>按配置刷新全局动态资源，并对指定窗口套用原生材质。</summary>
        public static void Apply(Store.Settings s, Window w)
        {
            if (s == null) return;
            bool dark = IsDark(s);
            bool acrylic = s.theme == "acrylic";

            // ---------- 两种外观的基础配色 ----------
            string[] paper = null;
            if (!acrylic)
            {
                var dict = dark ? DarkPaperColors : Store.PaperColors;
                string name = dict.ContainsKey(s.paper_color) ? s.paper_color : "经典";
                paper = dict[name];
            }

            byte rootA = acrylic ? TransparencyToAlpha(s.transparency, dark) : (byte)255;
            byte barA = (byte)Math.Min(255, rootA + (rootA < 200 ? 24 : 0));
            Color rootColor = acrylic
                ? Color.FromArgb(rootA, dark ? (byte)0x20 : (byte)0xF9, dark ? (byte)0x23 : (byte)0xFB, dark ? (byte)0x2A : (byte)0xFF)
                : C(paper[0]);
            Color barColor = acrylic
                ? Color.FromArgb(barA, dark ? (byte)0x2B : (byte)0xE8, dark ? (byte)0x2F : (byte)0xF0, dark ? (byte)0x38 : (byte)0xFB)
                : C(paper[1]);

            Set("RootBg", new SolidColorBrush(rootColor));
            // 应用锁遮罩专用：始终不透明，避免透明/亚克力模式下锁屏时仍能透过遮罩看到正文内容
            Set("LockBg", new SolidColorBrush(Color.FromArgb(255, rootColor.R, rootColor.G, rootColor.B)));
            Set("BarBg", new SolidColorBrush(barColor));
            // 格式工具栏底色：与主体（编辑区 RootBg）完全一致，避免出现一条突兀的白色/灰色带
            Set("ToolBarBg", new SolidColorBrush(rootColor));
            // 字体/字号框底色：与主体同色，只稍微提高不透明度；透明模式不再出现突兀的白色块
            Set("ToolCtrlBg", new SolidColorBrush(acrylic
                ? Color.FromArgb((byte)Math.Min(255, rootA + 40), rootColor.R, rootColor.G, rootColor.B)
                : rootColor));
            Set("RootBorder", acrylic
                ? B(dark ? (byte)0x55 : (byte)0x99, dark ? "#5A6472" : "#FFFFFF")
                : new SolidColorBrush(C(paper[3])));
            Set("BarText", B(dark ? "#E8EDF4" : acrylic ? "#1F2D3D" : "#FFFFFF"));
            Set("BarHint", B(dark ? "#A9B6C6" : acrylic ? "#4A5A6D" : "#E8EEF5"));
            Set("BarBtnHover", B(dark ? (byte)0x33 : (byte)0x66,
                dark ? "#FFFFFF" : acrylic ? "#FFFFFF" : paper[2]));
            Set("NoteText", B(acrylic
                ? (dark ? "#E6ECF4" : "#16202C")
                : paper[4]));

            // ---------- 设置窗口 / 确认窗口通用资源 ----------
            Set("CardBg", new SolidColorBrush(Color.FromArgb(dark ? (byte)0x1C : (byte)0xC0, 0xFF, 0xFF, 0xFF)));
            Set("CardBorder", B(dark ? "#3E4754" : "#E1E7EF"));
            Set("TextPrimary", B(dark ? "#E8EDF4" : "#1F2D3D"));
            Set("TextSecondary", B(dark ? "#BBC6D4" : "#5B6B7C"));
            Set("TextMuted", B(dark ? "#93A0B0" : "#94A0AE"));
            Set("TextFaint", B(dark ? "#778392" : "#A0AAB6"));
            Set("SoftBg", B(dark ? "#343C47" : "#F0F3F7"));
            Set("SoftBorder", B(dark ? "#47505E" : "#DCE2EA"));
            Set("SoftHover", B(dark ? "#3F4A58" : "#E4ECF7"));
            // 导航栏配色跟随当前主题：类纸模式以纸张底色为基底混入标题栏色。
            // 透明模式侧栏与编辑区保持完全相同的底色，只靠不透明度区分，不被系统强调色染色。
            Color navBase = dark ? C("#1F242C") : (acrylic
                ? Color.FromArgb(255, rootColor.R, rootColor.G, rootColor.B)
                : C(paper[0]));
            Color themeTint = acrylic ? SystemAccentColor() : C(paper[1]);
            Set("NavBg", new SolidColorBrush(acrylic ? navBase : Mix(navBase, themeTint, dark ? 0.16 : 0.13)));
            // 透明模式：侧栏边框改成柔和但清晰可见的中性灰，纯白在浅色壁纸上会「看不清」；
            // 用中性灰而非主题色，避免把侧栏染成其他颜色，同时保持足够对比度。
            Set("NavBorder", acrylic
                ? B(dark ? "#4E5968" : "#B9C4D1")
                : new SolidColorBrush(Mix(navBase, themeTint, dark ? 0.30 : 0.26)));
            Set("NavHover", acrylic ? B(dark ? "#2C323B" : "#EDF1F6")
                : new SolidColorBrush(Mix(navBase, themeTint, dark ? 0.26 : 0.22)));
            Set("NavSelBg", acrylic ? B(dark ? "#384656" : "#E0E7EF")
                : new SolidColorBrush(Mix(navBase, themeTint, dark ? 0.42 : 0.34)));
            Set("Accent", new SolidColorBrush(themeTint));
            Set("AccentHover", new SolidColorBrush(Mix(themeTint, dark ? C("#FFFFFF") : C("#000000"), 0.16)));
            // 切换日期窗口的日期高亮色：类纸模式跟随当前纸张标题栏色，透明模式取系统强调色。
            // 不加入下方 surfaces 缩放列表，保持实色、清晰可读。
            Set("CalAccent", acrylic ? new SolidColorBrush(SystemAccentColor()) : B(paper[1]));
            Set("AccentText", new SolidColorBrush(Mix(themeTint, dark ? C("#FFFFFF") : C("#000000"), dark ? 0.30 : 0.22)));
            Set("AccentSoftBg", acrylic ? B(dark ? "#2F3A47" : "#E9EEF5")
                : new SolidColorBrush(Mix(navBase, themeTint, dark ? 0.22 : 0.12)));
            // 编辑区选中高亮：对比度明显高于 AccentSoftBg，选中文字反色，避免"看不到选中效果"
            Set("SelBg", B(dark ? "#3E6FA3" : "#8FBCE8"));
            Set("SelText", B(dark ? "#FFFFFF" : "#102A43"));
            // 滚动条滑块跟随当前主题色：切纸张颜色时侧栏滚动条一起变化，而不是固定蓝灰。
            Set("Track", acrylic ? B(dark ? "#333B45" : "#E4E9EF")
                : new SolidColorBrush(Mix(navBase, themeTint, dark ? 0.10 : 0.08)));
            Set("ThumbStroke", new SolidColorBrush(Mix(themeTint, dark ? C("#FFFFFF") : C("#000000"), 0.10)));
            Set("ThumbFill", new SolidColorBrush(Mix(themeTint, dark ? C("#FFFFFF") : C("#000000"), 0.10)));
            Set("TagBg", B(dark ? "#2F4156" : "#E8EFF9"));
            Set("WarnBg", B(dark ? "#3A3324" : "#FFF8E8"));
            Set("WarnBorder", B(dark ? "#5E5030" : "#F0DCA8"));
            Set("WarnText", B(dark ? "#D9BA6D" : "#9A7434"));
            // 透明（亚克力）模式下分割线用中性灰 + 更高不透明度：原来的浅色 #E6EBF1 再压到 35% 后
            // 在透明壁纸上几乎看不见，分割线和表格边框都会「消失」。
            Set("Divider", acrylic
                ? B(dark ? (byte)0xC0 : (byte)0xD2, dark ? "#9AA8BA" : "#7F8D9E")
                : B(dark ? "#3D4652" : "#E6EBF1"));
            // 表格单元格保持编辑区原本底色（不填充白色 / 半透明白），透明模式直接透出壁纸；
            // 表格可见性由 TableCellBorder 的格线保证。
            Set("TableCellBg", Brushes.Transparent);
            Set("TableCellBorder", acrylic
                ? B(dark ? (byte)0xB8 : (byte)0xCC, dark ? "#9FB0C4" : "#7E8C9D")
                : B(dark ? "#3D4652" : "#D2DAE4"));
            // 右键菜单专用实色背景/文字：不加入下方亚克力缩放列表，保证任何主题下菜单都清晰可读
            Set("MenuBg", B(dark ? "#232A33" : "#FFFFFF"));
            Set("MenuBorder", B(dark ? "#55637A" : "#B8C6D8"));
            Set("MenuText", B(dark ? "#F2F6FC" : "#18253A"));
            Set("ListBg", B(dark ? "#262C35" : "#F7F9FC"));
            Set("PreviewBg", B(dark ? "#262C35" : "#F7F9FC"));
            Set("BadgeBg", B(dark ? "#2E4636" : "#E8F2E8"));
            Set("BadgeText", B(dark ? "#92C6A0" : "#4F7A4F"));
            Set("SwitchOn", B(dark ? "#74A7E2" : "#3F6EA8"));
            Set("SwitchOff", B(dark ? "#4C5664" : "#C8D0DA"));
            Set("Danger", B(dark ? "#E27A6A" : "#C0392B"));

            // 亚克力模式下，设置窗口的卡片/导航栏/底栏等"面板"也必须跟着透明度一起变透，
            // 否则会出现「背景能看见壁纸、卡片却是一块块实色」的割裂感。
            // 只缩放面板与边框，文字色保持不透明以保证可读性。
            if (acrylic)
            {
                double veil = (100 - Math.Max(0, Math.Min(100, s.transparency))) / 100.0;
                double factor = Math.Max(0.08, veil);
                string[] surfaces = {
                    "CardBg", "CardBorder", "SoftBg", "SoftBorder", "SoftHover",
                    "NavHover", "NavSelBg", "AccentSoftBg",
                    "Track", "TagBg", "WarnBg", "WarnBorder",
                    "ListBg", "PreviewBg", "BadgeBg", "SwitchOff", "RootBorder"
                };
                foreach (string key in surfaces)
                {
                    var sb = Application.Current.Resources[key] as SolidColorBrush;
                    if (sb == null) continue;
                    Color c = sb.Color;
                    c.A = (byte)Math.Max(0, Math.Round(c.A * factor));
                    Application.Current.Resources[key] = new SolidColorBrush(c);
                }

                // 透明模式下侧栏与编辑区「同色不同透明度」：只把侧栏压得更实一档来区分区域，
                // 不再混入系统强调色改变色相；分隔线同样保持原色、只提高不透明度。
                Action<string, byte> setAlpha = (key, alpha) =>
                {
                    var sb = Application.Current.Resources[key] as SolidColorBrush;
                    if (sb == null) return;
                    Color c = sb.Color;
                    c.A = alpha;
                    Application.Current.Resources[key] = new SolidColorBrush(c);
                };
                // rootA 是编辑区透明度；侧栏在同一底色上更实（数值越大越不透明），最低 110 保证「不太透明」
                byte navA = (byte)Math.Min(225, Math.Max((byte)110, rootA + 70));
                setAlpha("NavBg", navA);
                // 边框保持实色中性灰、不随透明度压低，否则浅色壁纸上会「看不清」边界
                // （搜索框、分区边框也用同一资源，一并变得清晰）
                setAlpha("NavHover", (byte)Math.Min(235, Math.Max((byte)70, navA + 20)));
                setAlpha("NavSelBg", (byte)Math.Min(240, Math.Max((byte)90, navA + 45)));
                setAlpha("AccentSoftBg", (byte)Math.Min(220, Math.Max((byte)70, navA + 25)));
                // 分割线：透明模式下保持足够对比度（最低 150 ≈ 59% 不透明度），避免在壁纸上看不清
                setAlpha("Divider", (byte)Math.Min(235, Math.Max(150, rootA + 110)));
            }

            if (w != null) Ui.ApplyMaterial(w, acrylic, dark);
        }
    }
}
