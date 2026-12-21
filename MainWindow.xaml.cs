using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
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
    /// <summary>字体下拉项：显示名（优先系统中文名）+ 实际字体名，用于像 Word 一样按字体本身预览。</summary>
    public class FontItem
    {
        public string Display { get; set; }
        public string Source { get; set; }
        public override string ToString() { return Display; }
    }

    public partial class MainWindow : Window
    {
        private Store.Settings cfg;
        private DispatcherTimer saveTimer;
        private DispatcherTimer dayTimer;
        private DispatcherTimer linkTimer;
        private DispatcherTimer syncTimer;
        private string lastHxUpdated = "";
        private bool applyingRemote;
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

        // 自定义撤销/重做：原生 Undo 栈会被自动编号/自动超链接的代码级改写破坏，
        // 故用 XamlPackage 快照（完整保留图片/超链接/加粗）自建撤销栈。
        private readonly List<byte[]> undoStack = new List<byte[]>();
        private readonly List<string> undoSignatures = new List<string>();
        private int undoPos = -1;
        private bool restoringUndo;
        private DispatcherTimer undoCommitTimer;

        // 格式工具栏：同步选中文本的格式状态时避免回写触发的递归
        private bool syncingFormat;

        // 格式刷：捕获源文字的格式属性，进入待套用状态后再应用到目标选区
        private readonly Dictionary<DependencyProperty, object> brushProps = new Dictionary<DependencyProperty, object>();
        private bool brushActive;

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
            StateChanged += MainWindow_StateChanged;

            // saveTimer 必须先建好：下面给 noteBox 赋值会触发 TextChanged
            saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            saveTimer.Tick += (s, e) => SaveCurrent();
            undoCommitTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            undoCommitTimer.Tick += (s, e) => { undoCommitTimer.Stop(); CommitUndoSnapshot(); };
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

            // 自动同步：每 2 秒看一次 .hx 的 updated，飞牛端保存后本端自动重载。
            syncTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            syncTimer.Tick += (s, e) => CheckRemoteChange();
            syncTimer.Start();

            Ui.UseCustomCaption(this, 42, true);
            verBtn.Content = "v" + UpdateService.DisplayVersion;
            InitFormatBar();
            ApplyTheme();
        }

        /// <summary>初始化格式工具栏：系统已安装字体（中文名+字体预览）+ 常用字号 + 取色板。</summary>
        private void InitFormatBar()
        {
            syncingFormat = true;
            try
            {
                string[] preferred = {
                    "Microsoft YaHei UI", "Microsoft YaHei", "SimSun", "SimHei", "KaiTi", "FangSong",
                    "Arial", "Times New Roman", "Calibri", "Consolas"
                };
                var fonts = Fonts.SystemFontFamilies
                    .Where(f => !string.IsNullOrWhiteSpace(f.Source))
                    .Select(f => new FontItem { Display = FontDisplayName(f), Source = f.Source })
                    .GroupBy(x => x.Source, StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.First())
                    .OrderBy(x =>
                    {
                        int i = Array.FindIndex(preferred,
                            p => p.Equals(x.Source, StringComparison.OrdinalIgnoreCase));
                        return i < 0 ? 999 : i;
                    })
                    .ThenBy(x => x.Display, StringComparer.CurrentCulture)
                    .ToList();
                fontBox.ItemsSource = fonts;
                fontBox.SelectedItem = fonts.FirstOrDefault(x =>
                    x.Source.Equals("Microsoft YaHei UI", StringComparison.OrdinalIgnoreCase))
                    ?? fonts.FirstOrDefault(x => x.Source.Equals("Microsoft YaHei", StringComparison.OrdinalIgnoreCase))
                    ?? fonts.FirstOrDefault();
            }
            catch { }
            double[] sizes = { 8, 9, 10, 11, 12, 14, 16, 18, 20, 22, 24, 26, 28, 32, 36, 48, 72 };
            sizeBox.ItemsSource = sizes;
            sizeBox.SelectedItem = 14.0;

            BuildPalette(fontPalette, true);
            BuildPalette(bgPalette, false);
            syncingFormat = false;
        }

        /// <summary>取系统字体的本地化名称：中文系统下优先 zh-CN / zh-*，没有则用字体原名。</summary>
        private static string FontDisplayName(FontFamily family)
        {
            string zh = null;
            foreach (var kv in family.FamilyNames)
            {
                string tag = kv.Key.IetfLanguageTag;
                if (!tag.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) continue;
                zh = kv.Value;
                if (tag.Equals("zh-CN", StringComparison.OrdinalIgnoreCase)) break;
            }
            return string.IsNullOrWhiteSpace(zh) ? family.Source : zh;
        }

        // 常用色板（Word 风格：灰阶 + 主题色 + 深浅变体），点击即应用到选中文字
        internal static readonly string[] PaletteColors = {
            "#000000", "#333333", "#666666", "#999999", "#CCCCCC", "#FFFFFF", "#808080", "#B7B7B7", "#D9D9D9", "#F2F2F2",
            "#C00000", "#E36C0A", "#F79646", "#FFC000", "#FFFF00", "#92D050", "#00B050", "#00B0F0", "#0070C0", "#002060",
            "#7030A0", "#C000C0", "#FF00FF", "#008080", "#00FF00", "#0000FF", "#FF0000", "#FF9999", "#FFCC99", "#FFFF99",
            "#F4CCCC", "#FCE5CD", "#FFF2CC", "#D9EAD3", "#D0E0E3", "#CFE2F3", "#D9D2E9", "#EADCF8", "#E6B8AF", "#DEEAEE"
        };

        /// <summary>构建取色板色块；withAuto=true 时首块为"自动"（跟随主题文字色）。</summary>
        private void BuildPalette(WrapPanel panel, bool withAuto)
        {
            if (panel == null) return;
            panel.Children.Clear();
            Style swatchStyle = Application.Current.Resources["SwatchBtn"] as Style;

            if (withAuto)
            {
                var auto = new Button { Style = swatchStyle, ToolTip = "自动（跟随主题文字色）", Tag = "auto" };
                auto.Background = Application.Current.Resources["NoteText"] as Brush ?? Brushes.Black;
                auto.Content = new TextBlock { Text = "A", FontSize = 9, FontWeight = FontWeights.Bold,
                    Foreground = Application.Current.Resources["RootBg"] as Brush ?? Brushes.White };
                auto.Click += PaletteSwatch_Click;
                panel.Children.Add(auto);
            }
            else
            {
                var none = new Button { Style = swatchStyle, ToolTip = "无填充（透明）", Tag = "none",
                    Background = Brushes.Transparent };
                none.Content = new TextBlock { Text = "∅", FontSize = 10,
                    Foreground = Application.Current.Resources["TextSecondary"] as Brush ?? Brushes.Gray };
                none.Click += PaletteSwatch_Click;
                panel.Children.Add(none);
            }

            foreach (string hex in PaletteColors)
            {
                var b = new Button { Style = swatchStyle, ToolTip = hex, Tag = hex };
                b.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
                b.Click += PaletteSwatch_Click;
                panel.Children.Add(b);
            }
        }

        private void PaletteSwatch_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            if (btn == null) return;
            string tag = btn.Tag as string;
            bool isBg = btn.Parent == bgPalette;
            if (tag == "auto")
                SetFontColor((Application.Current.Resources["NoteText"] as SolidColorBrush)?.Color ?? Colors.Black);
            else if (tag == "none")
                SetBgColor(Colors.Transparent);
            else if (!string.IsNullOrEmpty(tag))
            {
                Color c = (Color)ColorConverter.ConvertFromString(tag);
                if (isBg) SetBgColor(c); else SetFontColor(c);
            }
            fontColorPopup.IsOpen = false;
            bgColorPopup.IsOpen = false;
        }

        // ---------- 格式工具栏 ----------
        /// <summary>把当前选中文本应用某个文字属性；无选区时作用于光标处（影响后续输入）。</summary>
        private void ApplyFormatProperty(DependencyProperty prop, object value)
        {
            if (noteBox == null) return;
            noteBox.Selection.ApplyPropertyValue(prop, value);
            MarkEdited();
        }

        /// <summary>格式变化后触发保存与撤销快照（ApplyPropertyValue 不一定触发 TextChanged）。</summary>
        private void MarkEdited()
        {
            lastText = RichText.GetText(noteBox.Document);
            saveTimer?.Stop();
            saveTimer?.Start();
            undoCommitTimer?.Stop();
            undoCommitTimer?.Start();
            noteBox.Focus();
        }

        private void FontBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (syncingFormat || fontBox.SelectedItem == null) return;
            var item = fontBox.SelectedItem as FontItem;
            string name = item != null ? item.Source : fontBox.SelectedItem as string;
            if (!string.IsNullOrEmpty(name))
                ApplyFormatProperty(TextElement.FontFamilyProperty, new FontFamily(name));
        }

        private void SizeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (syncingFormat || sizeBox.SelectedItem == null) return;
            if (double.TryParse(sizeBox.SelectedItem.ToString(), out double size) && size > 0)
                ApplyFormatProperty(TextElement.FontSizeProperty, size);
        }

        private void SizeDownBtn_Click(object sender, RoutedEventArgs e) { StepFontSize(-1); }
        private void SizeUpBtn_Click(object sender, RoutedEventArgs e) { StepFontSize(1); }

        private void StepFontSize(int delta)
        {
            object cur = noteBox.Selection.GetPropertyValue(TextElement.FontSizeProperty);
            double size = cur is double d ? d : 14;
            size = Math.Max(8, Math.Min(72, size + delta));
            ApplyFormatProperty(TextElement.FontSizeProperty, size);
            syncingFormat = true;
            sizeBox.SelectedItem = (double)size;
            syncingFormat = false;
        }

        private void UnderlineBtn_Click(object sender, RoutedEventArgs e)
        {
            noteBox.Focus();
            EditingCommands.ToggleUnderline.Execute(null, noteBox);
            MarkEdited();
        }

        private void FontColorBtn_Click(object sender, RoutedEventArgs e)
        {
            bgColorPopup.IsOpen = false;
            fontColorPopup.IsOpen = !fontColorPopup.IsOpen;
        }

        private void BgColorBtn_Click(object sender, RoutedEventArgs e)
        {
            fontColorPopup.IsOpen = false;
            bgColorPopup.IsOpen = !bgColorPopup.IsOpen;
        }

        private void MoreFontColor_Click(object sender, RoutedEventArgs e)
        {
            fontColorPopup.IsOpen = false;
            Color initial = (fontColorSwatch.Background as SolidColorBrush)?.Color ?? Colors.Black;
            var dlg = new ColorPickerWindow(initial) { Owner = this };
            if (dlg.ShowDialog() == true) SetFontColor(dlg.SelectedColor);
        }

        private void MoreBgColor_Click(object sender, RoutedEventArgs e)
        {
            bgColorPopup.IsOpen = false;
            Color initial = (bgColorSwatch.Background as SolidColorBrush)?.Color ?? Colors.Transparent;
            var dlg = new ColorPickerWindow(initial) { Owner = this };
            if (dlg.ShowDialog() == true) SetBgColor(dlg.SelectedColor);
        }

        private void SetFontColor(Color c)
        {
            ApplyFormatProperty(TextElement.ForegroundProperty, new SolidColorBrush(c));
            fontColorSwatch.Background = new SolidColorBrush(c);
        }

        private void SetBgColor(Color c)
        {
            ApplyFormatProperty(TextElement.BackgroundProperty, new SolidColorBrush(c));
            bgColorSwatch.Background = new SolidColorBrush(c);
        }

        // ---------- 格式刷 ----------
        /// <summary>
        /// 格式刷两段式：第一次点击捕获当前选区（无选区取光标处）的字符格式并高亮按钮；
        /// 再选中目标文字点第二次即套用，套用后自动退出；Esc 取消待套用状态。
        /// </summary>
        private void FormatBrushBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!brushActive)
            {
                // 捕获源格式：只取有值的属性，UnsetValue 不记录（避免把目标清成默认值）
                brushProps.Clear();
                CaptureBrushProperty(TextElement.FontFamilyProperty);
                CaptureBrushProperty(TextElement.FontSizeProperty);
                CaptureBrushProperty(TextElement.FontWeightProperty);
                CaptureBrushProperty(TextElement.FontStyleProperty);
                CaptureBrushProperty(TextElement.ForegroundProperty);
                CaptureBrushProperty(TextElement.BackgroundProperty);
                CaptureBrushProperty(Inline.TextDecorationsProperty);
                brushActive = true;
                SetBrushButtonActive(true);
                noteBox.Focus();
            }
            else
            {
                // 套用到当前选区
                foreach (var kv in brushProps)
                    noteBox.Selection.ApplyPropertyValue(kv.Key, kv.Value);
                brushActive = false;
                SetBrushButtonActive(false);
                MarkEdited();
            }
        }

        private void CaptureBrushProperty(DependencyProperty prop)
        {
            object v = noteBox.Selection.GetPropertyValue(prop);
            if (v != null && v != DependencyProperty.UnsetValue)
                brushProps[prop] = v;
        }

        private void SetBrushButtonActive(bool active)
        {
            formatBrushBtn.Background = active
                ? (Brush)Application.Current.Resources["NavSelBg"]
                : Brushes.Transparent;
            formatBrushBtn.ToolTip = active
                ? "已取格式：选中目标文字后再点一次套用（Esc 取消）"
                : "格式刷：先选中文字点此按钮，再选中目标文字套用格式（Esc 取消）";
        }

        private void CancelBrush()
        {
            if (!brushActive) return;
            brushActive = false;
            brushProps.Clear();
            SetBrushButtonActive(false);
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
            ResetUndoStack();
            lastHxUpdated = Store.HxUpdated(currentFile);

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
            // 记录自己刚写入的时间戳，避免被下面的轮询误判为"对端改动"。
            lastHxUpdated = Store.HxUpdated(currentFile);
        }

        /// <summary>
        /// 自动同步：检测共享目录里 .hx 的 updated 是否被飞牛端改过。
        /// 只在本地没有待保存内容、不在输入法合成、不在重载中时才整篇重载，避免打断输入。
        /// </summary>
        private void CheckRemoteChange()
        {
            try
            {
                if (currentFile == null || loadingFile || applyingRemote || imeComposing) return;
                if (saveTimer.IsEnabled) return;          // 本地还有未保存的编辑，先让它写盘

                string remote = Store.HxUpdated(currentFile);
                if (string.IsNullOrEmpty(remote) || remote == lastHxUpdated) return;

                int caret = RichText.GetOffset(noteBox.Document, noteBox.CaretPosition);
                applyingRemote = true;
                loadingFile = true;
                noteBox.Document = Store.LoadDocument(currentFile);
                noteBox.CaretPosition = RichText.GetPosition(noteBox.Document, caret);
                loadingFile = false;
                applyingRemote = false;
                lastText = RichText.GetText(noteBox.Document);
                ResetUndoStack();
                lastHxUpdated = remote;
                ShowToast("已同步飞牛端的修改");
            }
            catch { }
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
            syncTimer?.Stop();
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
        private bool navHandledInPreview; // PreviewKeyDown 已处理导航时置位，避免 KeyUp 重复
        private void NoteBox_ImeStart(object sender, TextCompositionEventArgs e) { imeComposing = true; }
        private void NoteBox_ImeUpdate(object sender, TextCompositionEventArgs e) { imeComposing = true; }
        private void NoteBox_ImeEnd(object sender, TextCompositionEventArgs e) { imeComposing = false; }

        private void NoteBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // IME 正在处理的按键（拼音、确认候选词）一律放行，绝不拦截或改写文本，
            // 否则会破坏 IME 内部状态导致闪退。
            if (e.Key == Key.ImeProcessed) return;

            // Esc 取消格式刷待套用状态
            if (e.Key == Key.Escape && brushActive)
            {
                CancelBrush();
                e.Handled = true;
                return;
            }

            // 自定义撤销/重做：优先于原生 Undo，避免原生栈被代码改写破坏后行为错乱。
            if (e.Key == Key.Z && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                e.Handled = true;
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) DoRedo(); else DoUndo();
                return;
            }
            if (e.Key == Key.Y && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                e.Handled = true;
                DoRedo();
                return;
            }
            if (e.Key == Key.B && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                e.Handled = true;
                EditingCommands.ToggleBold.Execute(null, noteBox);
                MarkEdited();
                return;
            }
            if (e.Key == Key.U && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                e.Handled = true;
                EditingCommands.ToggleUnderline.Execute(null, noteBox);
                MarkEdited();
                return;
            }

            if (e.Key == Key.Up || e.Key == Key.Down)
            {
                // 合成期间 ↑/↓ 是输入法在选候选词，放行交还输入法。
                // 真正的首行↑/末行↓跳转由 NoteBox_KeyUp 兜底处理（IME 状态下 PreviewKeyDown 收到的是 ImeProcessed）。
                if (imeComposing || e.Handled) return;
                if (Keyboard.Modifiers == ModifierKeys.None)
                {
                    DoNavigate(e.Key == Key.Up ? -1 : 1);
                    navHandledInPreview = true;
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

            // 含图片的编号行：两端统一约定「退出编号、不生成新行」，只清编号前缀、保留图片。
            bool hasImage = para.Inlines.Any(i => i is InlineUIContainer);
            if (hasImage)
            {
                int len = AutoNumber.LeadingNumberLength(lineText, cfg.number_rules);
                RichText.ReplaceLeading(para, len, "");
                noteBox.CaretPosition = para.ContentStart;
                e.Handled = true;
                return;
            }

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
                // 在列表中间回车插入新行后，后续同规则编号要自动顺延（1,2,3 → 1,2,新,3,4）。
                // TextChanged 只在删除时重排，插入时不重排，故这里显式调用一次，与 Web 端 RenumberAll 行为一致。
                ApplyRenumberAll();
            }
            e.Handled = true;
        }

        /// <summary>
        /// KeyUp 兜底：中文输入法状态下，↑/↓ 在 PreviewKeyDown 阶段是 ImeProcessed / e.Handled=true，
        /// 无法执行跳转；等输入法处理完，KeyUp 收到正常的 Up/Down 时再跳转。
        /// </summary>
        private void NoteBox_KeyUp(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Up && e.Key != Key.Down) return;
            if (Keyboard.Modifiers != ModifierKeys.None) return;
            if (navHandledInPreview) { navHandledInPreview = false; return; }
            // 仍处于输入法合成中时不处理（选词交还输入法）
            if (imeComposing) return;
            DoNavigate(e.Key == Key.Up ? -1 : 1);
        }

        /// <summary>执行上下导航：先移到相邻逻辑行；已在首/末行则跳到该行行首/行尾。</summary>
        private void DoNavigate(int direction)
        {
            if (!MoveCaretLogicalLine(direction))
            {
                // 已在首行按↑ -> 跳到第一行行头；已在末行按↓ -> 跳到最后一行行尾。
                // 显式设置光标，不依赖 RichTextBox 默认行为（其表现不稳定）。
                var paras = RichText.Paragraphs(noteBox.Document);
                if (paras.Count > 0)
                    noteBox.CaretPosition = direction < 0
                        ? paras[0].ContentStart
                        : paras[paras.Count - 1].ContentEnd;
            }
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
            if (loadingFile || restoringUndo || saveTimer == null || cfg == null || noteBox.Document == null) return;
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
            // 连续输入合并为一个撤销点：停止输入 350ms 后提交一次快照
            undoCommitTimer.Stop();
            undoCommitTimer.Start();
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

        // ---------- 自定义撤销 / 重做 ----------
        /// <summary>清空并以当前文档建立撤销基线（打开文件、远端重载后调用）。</summary>
        private void ResetUndoStack()
        {
            undoStack.Clear();
            undoSignatures.Clear();
            byte[] snap = RichText.SavePackage(noteBox.Document);
            if (snap != null) { undoStack.Add(snap); undoSignatures.Add(RichText.SnapshotSignature(noteBox.Document)); }
            undoPos = undoStack.Count - 1;
            undoCommitTimer.Stop();
        }

        /// <summary>把当前文档作为一个新撤销点提交（语义签名与栈顶相同则跳过）。</summary>
        private void CommitUndoSnapshot()
        {
            if (loadingFile || restoringUndo || noteBox.Document == null) return;
            string sig = RichText.SnapshotSignature(noteBox.Document);
            if (undoPos >= 0 && undoPos < undoSignatures.Count && undoSignatures[undoPos] == sig) return;
            byte[] snap = RichText.SavePackage(noteBox.Document);
            if (snap == null) return;
            // 撤销后又编辑：丢弃 redo 分支
            if (undoPos < undoStack.Count - 1)
            {
                undoStack.RemoveRange(undoPos + 1, undoStack.Count - undoPos - 1);
                undoSignatures.RemoveRange(undoPos + 1, undoSignatures.Count - undoPos - 1);
            }
            undoStack.Add(snap);
            undoSignatures.Add(sig);
            undoPos = undoStack.Count - 1;
            // 限制栈大小，避免长会话内存膨胀
            const int Max = 120;
            while (undoStack.Count > Max) { undoStack.RemoveAt(0); undoSignatures.RemoveAt(0); undoPos--; }
        }

        private void DoUndo()
        {
            undoCommitTimer.Stop();
            CommitUndoSnapshot(); // 把正在进行的编辑先固化，撤销的是"上一次稳定状态"
            if (undoPos <= 0) { ShowToast("没有可撤销的操作"); return; }
            undoPos--;
            RestoreUndoSnapshot(undoStack[undoPos]);
        }

        private void DoRedo()
        {
            undoCommitTimer.Stop();
            if (undoPos >= undoStack.Count - 1) { ShowToast("没有可重做的操作"); return; }
            undoPos++;
            RestoreUndoSnapshot(undoStack[undoPos]);
        }

        private void RestoreUndoSnapshot(byte[] snap)
        {
            if (snap == null) return;
            FlowDocument doc = RichText.LoadPackage(snap);
            if (doc == null) return;
            int caret = RichText.GetOffset(noteBox.Document, noteBox.CaretPosition);
            restoringUndo = true;
            noteBox.Document = doc;
            noteBox.CaretPosition = RichText.GetPosition(doc, Math.Min(caret, RichText.GetOffset(doc, doc.ContentEnd)));
            lastText = RichText.GetText(doc);
            restoringUndo = false;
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

        private void BoldBtn_Click(object sender, RoutedEventArgs e)
        {
            noteBox.Focus();
            EditingCommands.ToggleBold.Execute(null, noteBox);
        }

        private void MenuUndo_Click(object sender, RoutedEventArgs e) { DoUndo(); }
        private void MenuRedo_Click(object sender, RoutedEventArgs e) { DoRedo(); }
        private void MenuBold_Click(object sender, RoutedEventArgs e)
        {
            noteBox.Focus();
            EditingCommands.ToggleBold.Execute(null, noteBox);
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
            WindowState = WindowState.Minimized;
        }

        private void MaxBtn_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState == WindowState.Maximized
                ? WindowState.Normal
                : WindowState.Maximized;
        }

        // 最大化时去掉圆角，还原时恢复，避免四角露出系统背景
        private void MainWindow_StateChanged(object sender, EventArgs e)
        {
            if (rootBorder != null)
                rootBorder.CornerRadius = WindowState == WindowState.Maximized
                    ? new CornerRadius(0)
                    : new CornerRadius(10);
            bool maximized = WindowState == WindowState.Maximized;
            if (maxGlyph != null) maxGlyph.Visibility = maximized ? Visibility.Collapsed : Visibility.Visible;
            if (restoreGlyph != null) restoreGlyph.Visibility = maximized ? Visibility.Visible : Visibility.Collapsed;
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e)
        {
            // 开启了「点关闭按钮到任务栏」时，✕ 隐藏到托盘而非退出；
            // 真正退出走托盘右键菜单的「退出」。
            if (cfg.minimize_to_tray) HideToTray();
            else Close();
        }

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
