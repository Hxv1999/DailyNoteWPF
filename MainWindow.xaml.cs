using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace DailyNote
{
    public partial class MainWindow : Window
    {
        private Store.Settings cfg;
        private DispatcherTimer saveTimer;
        private DispatcherTimer dayTimer;
        private bool pinned = true;
        private bool loadingFile;
        private bool suppressSync;
        private string lastText = "";
        private string currentFile;
        private string currentKey;
        private System.Windows.Forms.NotifyIcon trayIcon;

        // 单实例激活消息（第二实例发来后由主窗口恢复显示，包括从托盘恢复）
        public const int WM_RESTORE = 0x0400 + 120;

        public MainWindow()
        {
            InitializeComponent();
            cfg = Store.Load();
            ShowInTaskbar = true;
            InitTray();

            SourceInitialized += MainWindow_SourceInitialized;
            Loaded += MainWindow_Loaded;
            Closing += MainWindow_Closing;

            // saveTimer 必须先建好：下面给 noteBox.Text 赋值会触发 TextChanged
            saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            saveTimer.Tick += (s, e) => SaveCurrent();

            OpenToday(false);

            dayTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            dayTimer.Tick += (s, e) =>
            {
                if (Store.FileNameFor(DateTime.Today) != currentKey) OpenToday(true);
            };
            dayTimer.Start();

            Ui.UseCustomCaption(this, 42, true);
            var v = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            verBtn.Content = "v" + v.Major + "." + v.Minor + "." + v.Build;
            ApplyTheme();
        }

        // ---------- 每日文件 ----------
        private void OpenToday(bool notify)
        {
            SaveCurrent();

            DateTime today = DateTime.Today;
            currentKey = Store.FileNameFor(today);
            currentFile = Store.FilePathFor(cfg, today);
            Store.EnsureTodayFile(cfg, currentFile);

            loadingFile = true;
            noteBox.Text = Store.LoadText(currentFile);
            int caret = Store.LoadCaret(cfg, currentKey);
            noteBox.CaretIndex = Math.Max(0, Math.Min(caret, noteBox.Text.Length));
            noteBox.ScrollToLine(noteBox.GetLineIndexFromCharacterIndex(noteBox.CaretIndex));
            loadingFile = false;
            lastText = noteBox.Text;
            saveTimer.Stop();

            if (notify) ShowToast("已切换到 " + today.ToString("yyyy-MM-dd"));
        }

        private void SaveCurrent()
        {
            saveTimer.Stop();
            if (loadingFile || currentFile == null) return;
            Store.SaveText(currentFile, noteBox.Text);
            Store.SaveCaret(cfg, currentKey, noteBox.CaretIndex);
        }

        private void MainWindow_SourceInitialized(object sender, EventArgs e)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
            ApplyTheme();
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            noteBox.Focus();
            Topmost = pinned;
        }

        private void MainWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            SaveCurrent();
            dayTimer?.Stop();
            if (trayIcon != null) { trayIcon.Visible = false; trayIcon.Dispose(); trayIcon = null; }
        }

        // ---------- 右下角托盘 ----------
        private void InitTray()
        {
            try
            {
                trayIcon = new System.Windows.Forms.NotifyIcon();
                // app.ico 作为 WPF 资源嵌入，从资源流读取图标
                var info = Application.GetResourceStream(new Uri("pack://application:,,,/app.ico"));
                if (info != null)
                {
                    using (var s = info.Stream)
                        trayIcon.Icon = new System.Drawing.Icon(s);
                }
                else trayIcon.Icon = System.Drawing.SystemIcons.Application;
                trayIcon.Text = "每日速记";
                trayIcon.Visible = false;
                trayIcon.DoubleClick += (s, e) => RestoreFromTray();

                var menu = new System.Windows.Forms.ContextMenuStrip();
                menu.Items.Add("显示主窗口", null, (s, e) => RestoreFromTray());
                menu.Items.Add("退出", null, (s, e) => { trayIcon.Visible = false; Dispatcher.BeginInvoke(new Action(() => Close())); });
                trayIcon.ContextMenuStrip = menu;
            }
            catch { trayIcon = null; }
        }

        private void HideToTray()
        {
            SaveCurrent();
            if (trayIcon != null) trayIcon.Visible = true;
            Hide();
        }

        public void RestoreFromTray()
        {
            Dispatcher.Invoke(new Action(() =>
            {
                if (trayIcon != null) trayIcon.Visible = false;
                Show();
                WindowState = WindowState.Normal;
                Topmost = pinned;
                Activate();
                noteBox.Focus();
            }));
        }

        // ---------- 主题 ----------
        private void ApplyTheme()
        {
            Theme.Apply(cfg, this);
            if (pinBtn != null)
                pinBtn.Foreground = pinned
                    ? (Brush)Application.Current.Resources["BarText"]
                    : (Brush)Application.Current.Resources["TextMuted"];
        }

        /// <summary>供设置窗口实时预览：临时用给定配置刷新外观，不改主配置。</summary>
        public void PreviewTheme(Store.Settings preview)
        {
            var saved = cfg;
            cfg = preview;
            ApplyTheme();
            cfg = saved;
        }

        /// <summary>系统主题变化时自动刷新「跟随系统」模式。</summary>
        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_SETTINGCHANGE = 0x001A;
            const int WM_DWMCOLORIZATIONCOLORCHANGED = 0x0320;
            if (msg == WM_RESTORE)
            {
                RestoreFromTray();
                handled = true;
                return IntPtr.Zero;
            }
            if (msg == WM_SETTINGCHANGE || msg == WM_DWMCOLORIZATIONCOLORCHANGED)
            {
                Ui.RefreshSystemThemeCache();
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (cfg != null && cfg.color_mode == Theme.System)
                    {
                        ApplyTheme();
                        foreach (Window w in Application.Current.Windows)
                            if (w is SettingsWindow || w is ConfirmWindow)
                                Theme.Apply(cfg, w);
                    }
                }));
            }
            return IntPtr.Zero;
        }

        // ---------- 回车自动编号 ----------
        private void NoteBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Return || Keyboard.Modifiers == ModifierKeys.Shift) return;

            string newText;
            int newCaret;
            if (!AutoNumber.TryHandleEnter(noteBox.Text, noteBox.CaretIndex, cfg.number_rules, out newText, out newCaret)) return;

            noteBox.Text = newText;
            noteBox.CaretIndex = newCaret;
            noteBox.ScrollToLine(noteBox.GetLineIndexFromCharacterIndex(noteBox.CaretIndex));
            e.Handled = true;
        }

        private void NoteBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (loadingFile) return;

            string now = noteBox.Text;
            // 删除操作后做一次全文连续重排（Word 行为）；打字时不触发以免干扰输入。
            if (!suppressSync && now.Length < lastText.Length)
            {
                string fixedText = AutoNumber.RenumberAll(now, cfg.number_rules);
                if (fixedText != now)
                {
                    int caret = noteBox.CaretIndex;
                    suppressSync = true;
                    noteBox.Text = fixedText;
                    // 重排可能改变前缀长度，尽量把光标维持在原来的字符附近
                    noteBox.CaretIndex = Math.Min(caret, fixedText.Length);
                    suppressSync = false;
                    now = fixedText;
                }
            }
            lastText = now;

            saveTimer.Stop();
            saveTimer.Start();
        }

        // ---------- 标题栏操作 ----------
        /// <summary>全部编号规则的签名，用于判断规则是否变化。</summary>
        private static string RuleSignature(Store.Settings s)
        {
            if (s == null || s.number_rules == null) return "";
            var parts = new List<string>();
            foreach (var r in s.number_rules)
                parts.Add((r.name ?? "") + ":" + (r.template ?? "") + ":" + r.start + ":" + r.enabled);
            return string.Join(";", parts);
        }

        private void SettingBtn_Click(object sender, RoutedEventArgs e) { OpenSettings(false); }
        private void VerBtn_Click(object sender, RoutedEventArgs e) { OpenSettings(true); }

        private void OpenSettings(bool about)
        {
            string oldFolder = Store.GetDataFolder(cfg);
            var dlg = new SettingsWindow(cfg);
            dlg.Owner = this;
            if (about) dlg.ShowAboutPage();
            if (dlg.ShowDialog() == true)
            {
                string oldRule = RuleSignature(cfg);
                cfg = dlg.Result;
                Store.Save(cfg);
                ApplyTheme();
                if (Store.GetDataFolder(cfg) != oldFolder) OpenToday(true);
                // 编号规则变化后，对当前文本全文重排一次使其立即生效
                if (RuleSignature(cfg) != oldRule && !string.IsNullOrEmpty(noteBox.Text))
                {
                    int caret = noteBox.CaretIndex;
                    suppressSync = true;
                    noteBox.Text = AutoNumber.RenumberAll(noteBox.Text, cfg.number_rules);
                    noteBox.CaretIndex = Math.Min(caret, noteBox.Text.Length);
                    suppressSync = false;
                    lastText = noteBox.Text;
                    SaveCurrent();
                }
            }
        }

        private void CopyBtn_Click(object sender, RoutedEventArgs e)
        {
            string text = noteBox.Text.TrimEnd();
            if (string.IsNullOrWhiteSpace(text)) { ShowToast("没有内容可复制"); return; }
            try { Clipboard.SetText(text); ShowToast("已复制全部（纯文本）"); }
            catch { ShowToast("复制失败"); }
        }

        private void ClearBtn_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new ConfirmWindow(cfg, "确定清空今天的内容吗？")
            {
                Owner = this
            };
            if (dlg.ShowDialog() == true)
            {
                noteBox.Text = "";
                noteBox.CaretIndex = 0;
                noteBox.Focus();
            }
        }

        private void PinBtn_Click(object sender, RoutedEventArgs e)
        {
            pinned = !pinned;
            Topmost = pinned;
            pinBtn.Foreground = pinned
                ? (Brush)Application.Current.Resources["BarText"]
                : Brushes.Gray;
        }

        private void MinBtn_Click(object sender, RoutedEventArgs e)
        {
            if (cfg.minimize_to_tray) HideToTray();
            else WindowState = WindowState.Minimized;
        }
        private void CloseBtn_Click(object sender, RoutedEventArgs e) { Close(); }

        private void ShowToast(string msg)
        {
            toast.Text = msg;
            toast.Opacity = 1;
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1800) };
            t.Tick += (s, e) => { toast.Opacity = 0; t.Stop(); };
            t.Start();
        }
    }
}
