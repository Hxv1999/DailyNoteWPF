using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DailyNote
{
    public partial class MainWindow : Window
    {
        private Store.Settings cfg;
        private DispatcherTimer saveTimer;
        private DispatcherTimer dayTimer;
        private DispatcherTimer linkTimer;
        private bool pinned = true;
        private bool loadingFile;
        private bool suppressSync;
        private string lastText = "";
        private string currentFile;
        private string currentKey;
        private DateTime currentDate;
        private DateTime lastSystemDay = DateTime.Today;
        private System.Windows.Forms.NotifyIcon trayIcon;
        private Hyperlink rightClickedLink;

        // 单实例激活消息（第二实例发来后由主窗口恢复显示，包括从托盘恢复）
        public const int WM_RESTORE = 0x0400 + 120;

        public MainWindow()
        {
            InitializeComponent();
            // 输入法合成状态：合成期间绝不干预按键、也不改写文档，
            // 否则会破坏 IME 内部状态，触发原生层访问冲突（0xc0000005）闪退。
            TextCompositionManager.AddTextInputStartHandler(noteBox, NoteBox_ImeStart);
            TextCompositionManager.AddTextInputUpdateHandler(noteBox, NoteBox_ImeUpdate);
            TextCompositionManager.AddTextInputHandler(noteBox, NoteBox_ImeEnd);
            DataObject.AddPastingHandler(noteBox, NoteBox_Pasting);
            AddHandler(Hyperlink.ClickEvent, new RoutedEventHandler(NoteBox_LinkClick));

            cfg = Store.Load();
            ShowInTaskbar = true;
            InitTray();

            SourceInitialized += MainWindow_SourceInitialized;
            Loaded += MainWindow_Loaded;
            Closing += MainWindow_Closing;

            // saveTimer 必须先建好：下面给 noteBox 赋值会触发 TextChanged
            saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            saveTimer.Tick += (s, e) => SaveCurrent();
            linkTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            linkTimer.Tick += (s, e) => { linkTimer.Stop(); AutoLinkWholeDocument(); };

            OpenToday(false);

            dayTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            dayTimer.Tick += (s, e) =>
            {
                if (DateTime.Today == lastSystemDay) return;
                DateTime previous = lastSystemDay;
                lastSystemDay = DateTime.Today;
                if (currentDate == previous) OpenToday(true);
            };
            dayTimer.Start();

            Ui.UseCustomCaption(this, 42, true);
            verBtn.Content = "v" + UpdateService.DisplayVersion;
            ApplyTheme();
        }

        // ---------- 每日文件 / 日期切换 ----------
        private void OpenToday(bool notify) { OpenDate(DateTime.Today, notify); }

        /// <summary>打开指定日期的笔记；内容与光标都按各自的日期文件独立保存。</summary>
        private void OpenDate(DateTime date, bool notify)
        {
            SaveCurrent();

            currentDate = date.Date;
            currentKey = Store.FileNameFor(currentDate);
            currentFile = Store.FilePathFor(cfg, currentDate);
            if (currentDate == DateTime.Today) Store.EnsureTodayFile(cfg, currentFile);

            loadingFile = true;
            noteBox.Document = Store.LoadDocument(currentFile);
            int caret = Store.LoadCaret(cfg, currentKey);
            noteBox.CaretPosition = RichText.GetPosition(noteBox.Document, caret);
            loadingFile = false;
            lastText = RichText.GetText(noteBox.Document);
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
            Store.SaveDocument(currentFile, noteBox.Document);
            Store.SaveCaret(cfg, currentKey, RichText.GetOffset(noteBox.Document, noteBox.CaretPosition));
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
            linkTimer?.Stop();
            if (trayIcon != null) { trayIcon.Visible = false; trayIcon.Dispose(); trayIcon = null; }
        }

        // ---------- 右下角托盘 ----------
        private void InitTray()
        {
            try
            {
                trayIcon = new System.Windows.Forms.NotifyIcon();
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

        public void PreviewTheme(Store.Settings preview)
        {
            var saved = cfg;
            cfg = preview;
            ApplyTheme();
            cfg = saved;
        }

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

        // ---------- 编辑区：输入法 / 按键 ----------
        private bool imeComposing;
        private void NoteBox_ImeStart(object sender, TextCompositionEventArgs e) { imeComposing = true; }
        private void NoteBox_ImeUpdate(object sender, TextCompositionEventArgs e) { imeComposing = true; }
        private void NoteBox_ImeEnd(object sender, TextCompositionEventArgs e) { imeComposing = false; }

        private void NoteBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // IME 正在处理的按键（拼音、确认候选词）一律放行，绝不拦截或改写文本，
            // 否则会破坏 IME 内部状态导致闪退。
            if (e.Key == Key.ImeProcessed) return;

            if (e.Key == Key.Up || e.Key == Key.Down)
            {
                // 合成期间 ↑/↓ 是输入法在选候选词，放行交还输入法。
                if (imeComposing || e.Handled) return;
                if (Keyboard.Modifiers == ModifierKeys.None)
                {
                    if (!MoveCaretLogicalLine(e.Key == Key.Up ? -1 : 1))
                    {
                        // 已在首行按↑ -> 跳到第一行行头；已在末行按↓ -> 跳到最后一行行尾。
                        // 显式设置光标，不依赖 RichTextBox 默认行为（其表现不稳定）。
                        var paras = RichText.Paragraphs(noteBox.Document);
                        if (paras.Count > 0)
                            noteBox.CaretPosition = e.Key == Key.Up
                                ? paras[0].ContentStart
                                : paras[paras.Count - 1].ContentEnd;
                    }
                    e.Handled = true;
                }
                return;
            }

            // 注意：回车路径不检查 imeComposing。
            // 中文输入法上屏后 TextInput 事件可能晚于回车到达，若此处检查 imeComposing
            // 会把正常回车吞掉，导致「回车不生成编号」。Key.ImeProcessed 已在上面放行，
            // 合成期间的回车不会走到这里。
            if (e.Handled) return;

            if (e.Key != Key.Return || Keyboard.Modifiers == ModifierKeys.Shift) return;

            Paragraph para = noteBox.CaretPosition.Paragraph;
            if (para == null) return;
            string lineText = new TextRange(para.ContentStart, para.ContentEnd).Text;
            string prefix; bool exitList;
            if (!AutoNumber.TryGetNextPrefix(lineText, cfg.number_rules, out prefix, out exitList)) return;

            if (exitList)
            {
                // 当前是空编号行 -> 清除编号，退出列表（Word 行为）
                int len = AutoNumber.LeadingNumberLength(lineText, cfg.number_rules);
                RichText.ReplaceLeading(para, len, "");
                noteBox.CaretPosition = para.ContentStart;
            }
            else
            {
                Paragraph next = RichText.InsertParagraphAfter(noteBox.Document, para, prefix);
                noteBox.CaretPosition = next.ContentEnd;
            }
            e.Handled = true;
        }

        /// <summary>光标移到上/下一条逻辑行（段落），列位置尽量不变。</summary>
        private bool MoveCaretLogicalLine(int direction)
        {
            Paragraph cur = noteBox.CaretPosition.Paragraph;
            var paras = RichText.Paragraphs(noteBox.Document);
            int idx = paras.IndexOf(cur);
            if (idx < 0) return false;
            int target = idx + direction;
            if (target < 0 || target >= paras.Count) return false;

            int col = RichText.GetOffset(noteBox.Document, noteBox.CaretPosition)
                      - RichText.GetOffset(noteBox.Document, cur.ContentStart);
            Paragraph dest = paras[target];
            noteBox.CaretPosition = RichText.GetPosition(noteBox.Document,
                RichText.GetOffset(noteBox.Document, dest.ContentStart) + col);
            return true;
        }

        /// <summary>删除操作后对全文逐段重排编号（Word 行为），只改前缀、保留图片/超链接。</summary>
        private void NoteBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            // InitializeComponent 期间给 RichTextBox 设 Document 也会触发本事件，
            // 此时 cfg/saveTimer 尚未初始化，直接返回，避免空引用。
            if (loadingFile || saveTimer == null || cfg == null || noteBox.Document == null) return;
            string now = RichText.GetText(noteBox.Document);

            if (imeComposing)
            {
                lastText = now;
                saveTimer.Stop();
                saveTimer.Start();
                return;
            }

            if (!suppressSync && now.Length < lastText.Length)
            {
                ApplyRenumberAll();
                now = RichText.GetText(noteBox.Document);
            }
            lastText = now;

            saveTimer.Stop();
            saveTimer.Start();
            linkTimer.Stop();
            linkTimer.Start();
        }

        private void ApplyRenumberAll()
        {
            string[] lines = RichText.GetLines(noteBox.Document);
            string[] newLines = AutoNumber.RenumberLines(lines, cfg.number_rules);
            bool changed = false;
            for (int i = 0; i < lines.Length; i++)
                if (lines[i] != newLines[i]) { changed = true; break; }
            if (!changed) return;

            int caret = RichText.GetOffset(noteBox.Document, noteBox.CaretPosition);
            suppressSync = true;
            var paras = RichText.Paragraphs(noteBox.Document);
            for (int i = 0; i < paras.Count && i < newLines.Length; i++)
                RichText.ApplyLineDelta(paras[i], lines[i], newLines[i]);
            noteBox.CaretPosition = RichText.GetPosition(noteBox.Document, caret);
            suppressSync = false;
            lastText = RichText.GetText(noteBox.Document);
        }

        /// <summary>把行数组的新编号写回各段落前缀。</summary>
        private void ApplyLines(string[] newLines)
        {
            string[] lines = RichText.GetLines(noteBox.Document);
            int caret = RichText.GetOffset(noteBox.Document, noteBox.CaretPosition);
            suppressSync = true;
            var paras = RichText.Paragraphs(noteBox.Document);
            for (int i = 0; i < paras.Count && i < newLines.Length; i++)
                RichText.ApplyLineDelta(paras[i], lines[i], newLines[i]);
            noteBox.CaretPosition = RichText.GetPosition(noteBox.Document, caret);
            suppressSync = false;
            lastText = RichText.GetText(noteBox.Document);
            saveTimer.Stop();
            saveTimer.Start();
        }

        // ---------- 粘贴图片 / 自动超链接 ----------
        private void NoteBox_Pasting(object sender, DataObjectPastingEventArgs e)
        {
            if (!e.DataObject.GetDataPresent(DataFormats.Bitmap)) return;
            try
            {
                var bmp = e.DataObject.GetData(DataFormats.Bitmap) as BitmapSource;
                if (bmp == null) return;
                BitmapImage bi = RichText.BitmapToImage(bmp);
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
                var container = new InlineUIContainer(img);
                Paragraph para = noteBox.CaretPosition.Paragraph;
                if (para != null)
                {
                    para.Inlines.Add(container);
                    noteBox.CaretPosition = para.ContentEnd;
                }
                e.CancelCommand();
                ShowToast("已插入图片");
            }
            catch { }
        }

        private void AutoLinkWholeDocument()
        {
            if (imeComposing || loadingFile) return;
            try
            {
                // 记录光标偏移，重建超链接后恢复，避免输入中被打断时跳位
                int caret = RichText.GetOffset(noteBox.Document, noteBox.CaretPosition);
                bool any = false;
                foreach (Paragraph p in RichText.Paragraphs(noteBox.Document))
                    if (RichText.AutoLink(p)) any = true;
                if (any)
                    noteBox.CaretPosition = RichText.GetPosition(noteBox.Document, caret);
            }
            catch { }
        }

        private void NoteBox_LinkClick(object sender, RoutedEventArgs e)
        {
            var link = e.OriginalSource as Hyperlink;
            if (link == null || link.NavigateUri == null) return;
            try
            {
                Process.Start(new ProcessStartInfo(link.NavigateUri.ToString()) { UseShellExecute = true });
                e.Handled = true;
            }
            catch { }
        }

        // ---------- 右键菜单 ----------
        private void NoteBox_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            rightClickedLink = null;
            try
            {
                Point pt = Mouse.GetPosition(noteBox);
                TextPointer tp = noteBox.GetPositionFromPoint(pt, true);
                if (tp != null)
                {
                    rightClickedLink = RichText.FindHyperlink(tp);
                    // Word 行为：右键点击时把插入点移到点击位置，保证
                    //「继续编号 / 重新开始编号」作用于用户右键的那一行。
                    // 点在超链接上或已有选区时不动 caret（保留取消链接 / 复制语义）。
                    if (rightClickedLink == null && noteBox.Selection.IsEmpty)
                        noteBox.CaretPosition = tp;
                }
            }
            catch { }
            if (menuRemoveLink != null)
                menuRemoveLink.Visibility = rightClickedLink != null ? Visibility.Visible : Visibility.Collapsed;
        }

        private void MenuRemoveLink_Click(object sender, RoutedEventArgs e)
        {
            if (rightClickedLink != null) RichText.RemoveHyperlink(rightClickedLink);
            rightClickedLink = null;
        }

        private void MenuContinue_Click(object sender, RoutedEventArgs e) { RenumberFromCaret(false); }
        private void MenuRestart_Click(object sender, RoutedEventArgs e) { RenumberFromCaret(true); }

        /// <summary>在当前光标所在行执行「继续编号」或「重新开始编号」。</summary>
        private void RenumberFromCaret(bool restart)
        {
            Paragraph cur = noteBox.CaretPosition.Paragraph;
            var paras = RichText.Paragraphs(noteBox.Document);
            int idx = paras.IndexOf(cur);
            if (idx < 0) return;
            string[] lines = RichText.GetLines(noteBox.Document);
            string[] newLines = AutoNumber.SetNumberAt(lines, cfg.number_rules, idx, restart);
            ApplyLines(newLines);
            ShowToast(restart ? "已重新开始编号" : "已继续编号");
        }

        // ---------- 标题栏操作 ----------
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
                if (RuleSignature(cfg) != oldRule && !string.IsNullOrEmpty(RichText.GetText(noteBox.Document)))
                {
                    ApplyRenumberAll();
                    SaveCurrent();
                }
            }
        }

        private void CopyBtn_Click(object sender, RoutedEventArgs e)
        {
            string text = RichText.GetText(noteBox.Document).TrimEnd();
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
                RichText.SetPlainText(noteBox.Document, "");
                noteBox.CaretPosition = noteBox.Document.ContentStart;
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
