// 原生亚克力基础设施 —— 复用自 OTP Lite (E:\GitHub\OTP-Lite\WPF\Ui.cs)
// 关键：WindowStyle=None + WindowChrome.GlassFrameThickness=-1 + DWMWA_SYSTEMBACKDROP_TYPE=3
// 这是 WPF 才能做到的真·原生亚克力，壁纸模糊透出、颜色饱和。
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace DailyNote
{
    public static class Ui
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
        private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
        private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
        private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
        private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
            int X, int Y, int cx, int cy, uint uFlags);

        private const int GWL_STYLE = -16;
        private const long WS_CAPTION = 0x00C00000L;
        private const long WS_SYSMENU = 0x00080000L;
        private const long WS_THICKFRAME = 0x00040000L;
        private const long WS_MINIMIZEBOX = 0x00020000L;
        private const long WS_MAXIMIZEBOX = 0x00010000L;

        private static long GetStyle(IntPtr hwnd)
        {
            return IntPtr.Size == 8 ? GetWindowLongPtr64(hwnd, GWL_STYLE).ToInt64() : GetWindowLong32(hwnd, GWL_STYLE);
        }
        private static void SetStyle(IntPtr hwnd, long style)
        {
            if (IntPtr.Size == 8) SetWindowLongPtr64(hwnd, GWL_STYLE, new IntPtr(style));
            else SetWindowLong32(hwnd, GWL_STYLE, (int)style);
        }

        /// <summary>补回 WS_CAPTION 让 DWM 播放原生动画；不带 SYSMENU 避免系统自绘按钮重复。</summary>
        public static void EnableDwmAnimation(Window w, bool resizable)
        {
            if (w == null) return;
            try
            {
                IntPtr hwnd = new WindowInteropHelper(w).Handle;
                if (hwnd == IntPtr.Zero) return;
                long style = GetStyle(hwnd);
                style &= ~WS_SYSMENU;
                style |= WS_CAPTION;
                if (resizable) style |= WS_THICKFRAME | WS_MINIMIZEBOX | WS_MAXIMIZEBOX;
                else style &= ~(WS_THICKFRAME | WS_MINIMIZEBOX | WS_MAXIMIZEBOX);
                if (GetStyle(hwnd) != style)
                {
                    SetStyle(hwnd, style);
                    SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0020);
                }
            }
            catch { }
        }

        private static int? osBuild;
        public static int OsBuild
        {
            get
            {
                if (osBuild == null)
                {
                    int b = 0;
                    try
                    {
                        using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                            "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion"))
                        {
                            object v = k == null ? null : k.GetValue("CurrentBuildNumber");
                            if (v != null) int.TryParse(Convert.ToString(v), out b);
                        }
                    }
                    catch { }
                    osBuild = b;
                }
                return osBuild.Value;
            }
        }
        public static bool SystemBackdropSupported { get { return OsBuild >= 22621; } }

        private static bool? transparencyOn;
        private static bool? systemUsesDark;

        /// <summary>系统当前应用主题是否为深色（AppsUseLightTheme=0）。</summary>
        public static bool SystemUsesDarkMode
        {
            get
            {
                if (systemUsesDark == null)
                {
                    bool dark = false;
                    try
                    {
                        using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                            "Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize"))
                        {
                            object v = k == null ? null : k.GetValue("AppsUseLightTheme");
                            if (v != null) dark = Convert.ToInt32(v) == 0;
                        }
                    }
                    catch { }
                    systemUsesDark = dark;
                }
                return systemUsesDark.Value;
            }
        }

        /// <summary>系统主题或透明效果变化时清除缓存，让下次刷新读取最新值。</summary>
        public static void RefreshSystemThemeCache()
        {
            systemUsesDark = null;
            transparencyOn = null;
        }

        public static bool TransparencyEnabled
        {
            get
            {
                if (transparencyOn == null)
                {
                    bool on = true;
                    try
                    {
                        using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                            "Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize"))
                        {
                            object v = k == null ? null : k.GetValue("EnableTransparency");
                            if (v != null) on = Convert.ToInt32(v) != 0;
                        }
                    }
                    catch { }
                    transparencyOn = on;
                }
                return transparencyOn.Value;
            }
        }

        /// <summary>按当前 acrylic 给窗口套材质。</summary>
        public static void ApplyMaterial(Window w, bool acrylic, bool dark)
        {
            if (w == null) return;
            IntPtr hwnd = new WindowInteropHelper(w).Handle;
            if (hwnd == IntPtr.Zero) return;
            bool system = SystemBackdropSupported;

            // 1) 玻璃框铺满客户区（-1），否则只有标题栏一条是模糊的
            try
            {
                WindowChrome chrome = WindowChrome.GetWindowChrome(w);
                if (chrome != null)
                {
                    if (chrome.IsFrozen) chrome = (WindowChrome)chrome.Clone();
                    double target = acrylic ? -1 : 0;
                    if (Math.Abs(chrome.GlassFrameThickness.Top - target) > 0.01)
                    {
                        chrome.GlassFrameThickness = new Thickness(target);
                        WindowChrome.SetWindowChrome(w, chrome);
                    }
                }
            }
            catch { }

            // 2) 窗口底色：亚克力时全透明，让 DWM 画在下面
            try { w.Background = acrylic ? Brushes.Transparent : SystemColors.WindowBrush; }
            catch { }

            // 3) 背景材质
            if (system) ApplySystemBackdrop(hwnd, acrylic);
            int dm = dark ? 1 : 0;
            try { DwmSetWindowAttribute(hwnd, 20, ref dm, 4); } catch { }

            // 4) 圆角
            try { Round(hwnd); } catch { }
        }

        private static void ApplySystemBackdrop(IntPtr hwnd, bool acrylic)
        {
            try
            {
                int type = acrylic ? 3 : 0;  // 3 = DWMSBT_TRANSIENTWINDOW 亚克力
                DwmSetWindowAttribute(hwnd, 38, ref type, 4);
            }
            catch { }
        }

        public static void Round(IntPtr hwnd)
        {
            try
            {
                int corner = 2;
                DwmSetWindowAttribute(hwnd, 33, ref corner, 4);
                int tr = 0;
                DwmSetWindowAttribute(hwnd, 3, ref tr, 4);
            }
            catch { }
        }

        public static void UseCustomCaption(Window w, double captionHeight, bool resizable)
        {
            WindowChrome chrome = new WindowChrome
            {
                CaptionHeight = captionHeight,
                ResizeBorderThickness = resizable ? new Thickness(6) : new Thickness(0),
                CornerRadius = new CornerRadius(0),
                GlassFrameThickness = new Thickness(0),
                UseAeroCaptionButtons = false
            };
            WindowChrome.SetWindowChrome(w, chrome);
            if (new WindowInteropHelper(w).Handle != IntPtr.Zero) EnableDwmAnimation(w, resizable);
            else w.SourceInitialized += delegate { EnableDwmAnimation(w, resizable); };
        }
    }
}
