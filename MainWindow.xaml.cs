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
        private DateTime currentDate;
        private DateTime lastSystemDay = DateTime.Today;
        private System.Windows.Forms.NotifyIcon trayIcon;

        // 单实例激活消息（第二实例发来后由主窗口恢复显示，包括从托盘恢复）
        public const int WM_RESTORE = 0x0400 + 120;

        public MainWindow()
        {
            InitializeComponent();
            // 跟踪输入法的拼音/候选词合成状态：合成期间绝不干预按键、也不改写文本，
            // 否则会破坏 IME 内部状态，触发原生层访问冲突（0xc0000005）闪退。
            TextCompositionManager.AddTextInputStartHandler(noteBox, NoteBox_ImeStart);
            TextCompositionManager.AddTextInputUpdateHandler(noteBox, NoteBox_ImeUpdate);
            TextCompositionManager.AddTextInputHandler(noteBox, NoteBox_ImeEnd);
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
                // 跨天时只在「正跟着今天看」的情况下自动切到新的一天；
                // 若用户正在翻历史日期，保持不动，不被强行切走。
                if (DateTime.Today == lastSystemDay) return;
                DateTime previous = lastSystemDay;
                lastSystemDay = DateTime.Today;
                if (currentDate == previous) OpenToday(true);
            };
            dayTimer.Start();

            Ui.UseCustomCaption(this, 42, true);
            var v = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            verBtn.Content = "v" + v.Major + "." + v.Minor + "." + v.Build;
            ApplyTheme();
        }

        // ---------- 每日文件 / 日期切换 ----------
        private void OpenToday(bool notify)
        {
            OpenDate(DateTime.Today, notify);
        }

        /// <summary>打开指定日期的笔记；内容与光标都按各自的日期文件独立保存。</summary>
        private void OpenDate(DateTime date, bool notify)
        {
            SaveCurrent();

            currentDate = date.Date;
            currentKey = Store.FileNameFor(currentDate);
            currentFile = Store.FilePathFor(cfg, currentDate);
            if (currentDate == DateTime.Today) Store.EnsureTodayFile(cfg, currentFile);

            loadingFile = true;
            noteBox.Text = Store.LoadText(currentFile);
            int caret = Store.LoadCaret(cfg, currentKey);
            noteBox.CaretIndex = Math.Max(0, Math.Min(caret, noteBox.Text.Length));
            noteBox.ScrollToLine(noteBox.GetLineIndexFromCharacterIndex(noteBox.CaretIndex));
            loadingFile = false;
            lastText = noteBox.Text;
            saveTimer.Stop();

            if (dateBtn != null)
            {
                dateBtn.Content = currentDate.ToString("MM-dd") + " ▾";
                dateBtn.ToolTip = "当前显示 " + currentDate.ToString("yyyy-MM-dd") + "，点击切换日期";
            }
            if (notify) ShowToast("已切换到 " + currentDate.ToString("yyyy-MM-dd"));
        }

        private void DateBtn_Click(object sender, RoutedEventArgs e)
        {
            SaveCurrent();
            var dlg = new DateSwitchWindow(cfg, Store.ListRecordedDates(cfg), currentDate)
            {
                Owner = this
            };
            if (dlg.ShowDialog() == true && dlg.SelectedDate.HasValue)
                OpenDate(dlg.SelectedDate.Value, true);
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

        // ---------- 编辑区按键 ----------
        // 输入法合成状态：拼音输入 / 候选词选择期间为 true。
        private bool imeComposing;
        private void NoteBox_ImeStart(object sender, TextCompositionEventArgs e) { imeComposing = true; }
        private void NoteBox_ImeUpdate(object sender, TextCompositionEventArgs e) { imeComposing = true; }
        private void NoteBox_ImeEnd(object sender, TextCompositionEventArgs e) { imeComposing = false; }

        private void NoteBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // IME 正在处理的按键（如拼音、确认候选词）一律放行，绝不拦截或改写文本，
            // 否则会破坏 IME 内部状态导致原生层访问冲突闪退。
            if (e.Key == Key.ImeProcessed) return;

            // 上下方向键：按「逻辑行」（换行符分隔）跳到上一行 / 下一行，尽量保持列位置。
            // TextBox 默认按视觉行移动，自动换行时一条记录会被拆成多行，跳行不符合直觉。
            if (e.Key == Key.Up || e.Key == Key.Down)
            {
                // 合成期间 ↑/↓ 是输入法在选候选词，放行交还给输入法，绝不拦截（否则会闪退）。
                if (imeComposing || e.Handled) return;
                // 带 Shift/Ctrl/Alt 时保留系统默认行为（选择、段落导航等）
                if (Keyboard.Modifiers == ModifierKeys.None && MoveCaretLogicalLine(e.Key == Key.Up ? -1 : 1))
                    e.Handled = true;
                return;
            }

            if (e.Key != Key.Return || Keyboard.Modifiers == ModifierKeys.Shift) return;

            string newText;
            int newCaret;
            if (!AutoNumber.TryHandleEnter(noteBox.Text, noteBox.CaretIndex, cfg.number_rules, out newText, out newCaret)) return;

            noteBox.Text = newText;
            noteBox.CaretIndex = newCaret;
            noteBox.ScrollToLine(noteBox.GetLineIndexFromCharacterIndex(noteBox.CaretIndex));
            e.Handled = true;
        }

        /// <summary>把光标移到上/下一条逻辑行（以 \n 分隔），列位置尽量不变；到边界时返回 false 走默认行为。</summary>
        private bool MoveCaretLogicalLine(int direction)
        {
            string text = noteBox.Text;
            int caret = noteBox.CaretIndex;

            int lineStart = caret == 0 ? 0 : text.LastIndexOf('\n', caret - 1) + 1;
            int column = caret - lineStart;

            int target;
            if (direction < 0)
            {
                if (lineStart == 0) return false;                 // 已在第一行
                int prevEnd = lineStart - 1;                      // 上一行的换行符位置
                int prevStart = prevEnd > 0 ? text.LastIndexOf('\n', prevEnd - 1) + 1 : 0;
                target = Math.Min(prevStart + column, prevEnd);
            }
            else
            {
                int nextBreak = text.IndexOf('\n', caret);
                if (nextBreak < 0) return false;                  // 已在最后一行
                int nextStart = nextBreak + 1;
                int nextEnd = text.IndexOf('\n', nextStart);
                if (nextEnd < 0) nextEnd = text.Length;
                target = Math.Min(nextStart + column, nextEnd);
            }

            noteBox.CaretIndex = target;
            noteBox.ScrollToLine(noteBox.GetLineIndexFromCharacterIndex(target));
            return true;
        }

        private void NoteBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (loadingFile) return;

            string now = noteBox.Text;
            // 输入法合成期间绝不改写 Text/Caret：拼音候选阶段改写文本会破坏 IME 状态导致原生崩溃。
            if (imeComposing)
            {
                lastText = now;
                saveTimer.Stop();
                saveTimer.Start();
                return;
            }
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
