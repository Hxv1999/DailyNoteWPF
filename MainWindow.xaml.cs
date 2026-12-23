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
using System.Windows.Media.Animation;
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
        private string lastKeysSignature = "";
        private bool applyingRemote;
        private bool pinned = true;
        private bool loadingFile;
        private bool suppressSync;
        private string lastText = "";
        private string currentFile;
        private string currentKey;
        private DateTime currentDate;
        private DateTime lastSystemDay = DateTime.Today;

        // 左侧导航：便签模式（currentStickyId != null 时编辑区显示便签而非某天笔记）
        private string currentStickyId;
        private List<Store.Sticky> stickies = new List<Store.Sticky>();
        private string lastStickiesUpdated = "";
        private bool navCollapsed;
        private const double NavExpandedWidth = 186;
        private bool dateSectionCollapsed;
        private bool stickySectionCollapsed;
        private int filterYear;
        private int filterMonth;
        private bool suppressSearch;
        private System.Windows.Forms.NotifyIcon trayIcon;
        private TrayMenu trayMenu;
        private bool? lastTrayIconDark;
        private bool? lastBrandDark;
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
            ApplyDefaultFont();
            RestoreWindowBounds();
            ShowInTaskbar = true;
            InitTray();

            SourceInitialized += MainWindow_SourceInitialized;
            Loaded += MainWindow_Loaded;
            Closing += MainWindow_Closing;
            StateChanged += MainWindow_StateChanged;
            SizeChanged += MainWindow_SizeChanged;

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

            // 便签与左侧导航
            stickies = Store.LoadStickies(cfg);
            lastStickiesUpdated = Store.StickiesUpdated(cfg);
            RenderDateList();
            RenderStickyList();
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
                string wanted = DefaultFontSource(cfg.default_font);
                fontBox.SelectedItem = fonts.FirstOrDefault(x =>
                    x.Source.Equals(wanted, StringComparison.OrdinalIgnoreCase))
                    ?? fonts.FirstOrDefault(x => x.Source.Equals("Microsoft YaHei UI", StringComparison.OrdinalIgnoreCase))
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

        /// <summary>设置里的默认字体值可能带 CSS 回退列表（如 "Microsoft YaHei, sans-serif"），WPF 只取第一项。</summary>
        private static string DefaultFontSource(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "Microsoft YaHei UI";
            return value.Split(',')[0].Trim().Trim('"');
        }

        /// <summary>把设置里的默认字体应用到编辑器（已有显式字体的文字不受影响）。</summary>
        private void ApplyDefaultFont()
        {
            if (noteBox == null) return;
            string wanted = DefaultFontSource(cfg.default_font);
            try { noteBox.FontFamily = new FontFamily(wanted); }
            catch { noteBox.FontFamily = new FontFamily("Microsoft YaHei UI"); }
            if (fontBox == null || !(fontBox.ItemsSource is IEnumerable<FontItem> items)) return;
            var hit = items.FirstOrDefault(x => x.Source.Equals(DefaultFontSource(cfg.default_font), StringComparison.OrdinalIgnoreCase));
            if (hit == null) return;
            bool old = syncingFormat;
            syncingFormat = true;
            fontBox.SelectedItem = hit;
            syncingFormat = old;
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
            // 格式改变后立刻刷新工具栏（SelectionChanged 在程序化改格式时不一定触发）
            if (!syncingFormat) NoteBox_SelectionChanged(null, null);
        }

        /// <summary>
        /// 像 Word 一样：光标/选区变化时，把工具区同步为所选文本的实际样式
        /// （字体、字号、加粗、下划线、字体色、背景色）。
        /// </summary>
        private void NoteBox_SelectionChanged(object sender, RoutedEventArgs e)
        {
            if (noteBox == null || fontBox == null || sizeBox == null) return;
            syncingFormat = true;
            try
            {
                var sel = noteBox.Selection;

                // 字号：取选区字号（UnsetValue 时用编辑器默认字号兜底），映射到下拉里最接近的一项
                object sizeObj = sel.GetPropertyValue(TextElement.FontSizeProperty);
                double sizeD = sizeObj is double sd && sd > 0 ? sd : noteBox.FontSize;
                if (sizeD > 0)
                {
                    double best = sizeD, bestD = double.MaxValue;
                    foreach (var item in sizeBox.ItemsSource)
                    {
                        if (item is double d)
                        {
                            double diff = Math.Abs(d - sizeD);
                            if (diff < bestD) { bestD = diff; best = d; }
                        }
                    }
                    sizeBox.SelectedItem = best;
                }

                // 字体：按字体名匹配下拉项（UnsetValue 时用编辑器默认字体兜底）
                object famObj = sel.GetPropertyValue(TextElement.FontFamilyProperty);
                FontFamily fam = famObj is FontFamily ff ? ff : noteBox.FontFamily;
                if (fam != null)
                {
                    string src = fam.Source;
                    var match = (fontBox.ItemsSource as IEnumerable<FontItem>)?
                        .FirstOrDefault(x => x.Source.Equals(src, StringComparison.OrdinalIgnoreCase));
                    if (match != null) fontBox.SelectedItem = match;
                }

                // 加粗：选区字重 >= Bold 时高亮
                object weightObj = sel.GetPropertyValue(TextElement.FontWeightProperty);
                bool isBold = weightObj is FontWeight fw && fw.ToOpenTypeWeight() >= FontWeights.Bold.ToOpenTypeWeight();
                boldBtn.Tag = isBold ? "active" : null;

                // 下划线：选区带 Underline 装饰时高亮
                object decoObj = sel.GetPropertyValue(Inline.TextDecorationsProperty);
                bool isUnderline = decoObj is TextDecorationCollection decos &&
                                   decos.Any(td => td.Location == TextDecorationLocation.Underline);
                underlineBtn.Tag = isUnderline ? "active" : null;

                // 字体色 / 背景色：同步取色条颜色（UnsetValue 时保持原色条，不误改）
                object fgObj = sel.GetPropertyValue(TextElement.ForegroundProperty);
                if (fgObj is SolidColorBrush fgBrush)
                    fontColorSwatch.Background = new SolidColorBrush(fgBrush.Color);
                object bgObj = sel.GetPropertyValue(TextElement.BackgroundProperty);
                if (bgObj is SolidColorBrush bgBrush)
                    bgColorSwatch.Background = new SolidColorBrush(bgBrush.Color);
            }
            catch { }
            finally { syncingFormat = false; }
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
            NoteBox_SelectionChanged(null, null);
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

        // ---------- 每日文件 / 日期切换 ----------
        private void OpenToday(bool notify) { OpenNote(Store.NoteKeyFor(DateTime.Today, 0), notify); }

        private void OpenDate(DateTime date, bool notify) { OpenNote(Store.NoteKeyFor(date, 0), notify); }

        /// <summary>打开指定笔记键（yyyy-MM-dd 或 yyyy-MM-dd-N）；内容与光标都按各自文件独立保存。</summary>
        private void OpenNote(string key, bool notify)
        {
            if (!Store.IsNoteKey(key)) return;
            SaveCurrent();

            currentStickyId = null;   // 切回"按日期"模式
            currentKey = key;
            currentDate = Store.DateOfKey(key).Date;
            currentFile = Store.FilePathFor(cfg, key);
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
            noteBox.IsEnabled = true;

            if (dateBtn != null)
            {
                int idx = Store.IndexOfKey(key);
                dateBtn.Content = currentDate.ToString("MM-dd") + (idx > 0 ? " #" + idx : "") + " ▾";
                dateBtn.ToolTip = "当前显示 " + key + "，点击切换日期";
            }
            RenderDateList();
            RenderStickyList();
            if (notify) ShowToast("已切换到 " + key);
        }

        private void DateBtn_Click(object sender, RoutedEventArgs e)
        {
            SaveCurrent();
            var dlg = new DateSwitchWindow(cfg, Store.ListRecordedDates(cfg), currentDate, filterYear, filterMonth)
            {
                Owner = this
            };
            bool? result = dlg.ShowDialog();
            filterYear = dlg.FilterYear;
            filterMonth = dlg.FilterMonth;
            RenderDateList();
            if (result == true && dlg.SelectedDate.HasValue)
                OpenDate(dlg.SelectedDate.Value, true);
        }

        // ========== 左侧导航：日期列表 / 便签 / 搜索 / 年月筛选 ==========

        private Button MakeNavItem(string text, string tooltip, bool active, RoutedEventHandler click)
        {
            var b = new Button
            {
                Style = (Style)Application.Current.Resources["NavItemBtn"],
                Content = text,
                ToolTip = tooltip,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                // 选中态交给样式的 Tag trigger（DynamicResource 绑定），切换主题时自动刷新
                Tag = active ? "active" : null
            };
            b.Click += click;
            return b;
        }

        /// <summary>渲染历史日记列表；同一天可有多篇 yyyy-MM-dd-N，按当前年月筛选。</summary>
        private void RenderDateList()
        {
            if (dateList == null) return;
            dateList.Children.Clear();
            foreach (string key in Store.ListRecordedKeys(cfg))
            {
                DateTime d = Store.DateOfKey(key);
                if (filterYear > 0 && d.Year != filterYear) continue;
                if (filterMonth > 0 && d.Month != filterMonth) continue;
                bool active = currentStickyId == null && key == currentKey;
                string label = key + (d.Date == DateTime.Today ? "  今天" : "");
                string captured = key;
                var b = MakeNavItem(label, "打开 " + key + "（右键：删除 / 调整时间）", active,
                    (s, e) => OpenNote(captured, true));
                var cm = new ContextMenu { Style = (Style)Application.Current.Resources["NoteContextMenu"] };
                var move = new MenuItem { Header = "调整时间…" };
                move.Click += (s, e) => AdjustNoteTime(captured);
                var del = new MenuItem { Header = "删除这篇" };
                del.Click += (s, e) => DeleteNoteItem(captured);
                cm.Items.Add(move); cm.Items.Add(del);
                b.ContextMenu = cm;
                dateList.Children.Add(b);
            }
            lastKeysSignature = KeysSignature();
        }

        /// <summary>调整某篇笔记的日期：用日历选新日期，冲突时自动顺延序号，绝不删除目标日期已有笔记。</summary>
        private void AdjustNoteTime(string key)
        {
            if (!Store.IsNoteKey(key)) return;
            var dlg = new DateSwitchWindow(cfg, Store.ListRecordedDates(cfg), Store.DateOfKey(key), filterYear, filterMonth, true)
            {
                Owner = this,
                Title = "调整时间 · " + key
            };
            if (dlg.ShowDialog() != true || !dlg.SelectedDate.HasValue) return;
            DateTime newDate = dlg.SelectedDate.Value.Date;
            if (newDate == Store.DateOfKey(key).Date) return;
            SaveCurrent();
            string newKey = Store.MoveNote(cfg, key, newDate);
            if (newKey == key) { ShowToast("调整失败：目标日期已有同名笔记"); return; }
            if (currentKey == key)
            {
                // 关键：移动的是当前打开的笔记。MoveNote 已删除旧文件，
                // 不能再走 OpenNote（它开头的 SaveCurrent 会用旧 currentFile 把 -1 重新写回来）。
                // 直接把当前上下文切到新键，文档内容与光标都保留。
                currentKey = newKey;
                currentFile = Store.FilePathFor(cfg, newKey);
                currentDate = Store.DateOfKey(newKey).Date;
                Store.SaveCaret(cfg, newKey, RichText.GetOffset(noteBox.Document, noteBox.CaretPosition));
                lastHxUpdated = Store.HxUpdated(currentFile);
                if (dateBtn != null)
                {
                    int idx = Store.IndexOfKey(newKey);
                    dateBtn.Content = currentDate.ToString("MM-dd") + (idx > 0 ? " #" + idx : "") + " ▾";
                    dateBtn.ToolTip = "当前显示 " + newKey + "，点击切换日期";
                }
                RenderDateList();
                RenderStickyList();
            }
            else
            {
                RenderDateList();
                if (searchBox != null && !string.IsNullOrWhiteSpace(searchBox.Text)) RenderSearchResults(searchBox.Text);
            }
            ShowToast("已调整到 " + newKey);
        }

        /// <summary>删除某篇笔记（含确认）。若删的是当前打开的，切回今天。</summary>
        private void DeleteNoteItem(string key)
        {
            if (!Store.IsNoteKey(key)) return;
            var confirm = new ConfirmWindow(cfg, "确定删除「" + key + "」吗？此操作不可撤销。") { Owner = this };
            if (confirm.ShowDialog() != true) return;
            bool wasCurrent = currentStickyId == null && currentKey == key;
            Store.DeleteNote(cfg, key);
            if (wasCurrent) OpenToday(true);
            else RenderDateList();
            if (searchBox != null && !string.IsNullOrWhiteSpace(searchBox.Text)) RenderSearchResults(searchBox.Text);
            ShowToast("已删除 " + key);
        }

        private string KeysSignature()
        {
            return string.Join("\u0001", Store.ListRecordedKeys(cfg));
        }

        /// <summary>渲染便签列表：单击打开、右键重命名/删除。</summary>
        private void RenderStickyList()
        {
            if (stickyList == null) return;
            stickyList.Children.Clear();
            foreach (var st in stickies)
            {
                bool active = currentStickyId == st.id;
                var b = MakeNavItem("📌 " + st.name, "打开便签：" + st.name, active,
                    (s, e) => OpenSticky(st.id));
                var cm = new ContextMenu
                {
                    Style = (Style)Application.Current.Resources["NoteContextMenu"]
                };
                var rn = new MenuItem { Header = "重命名" };
                rn.Click += (s, e) => RenameSticky(st.id);
                var del = new MenuItem { Header = "删除" };
                del.Click += (s, e) => DeleteSticky(st.id);
                cm.Items.Add(rn); cm.Items.Add(del);
                b.ContextMenu = cm;
                stickyList.Children.Add(b);
            }
        }

        private void DateToggleBtn_Click(object sender, RoutedEventArgs e)
        {
            dateSectionCollapsed = !dateSectionCollapsed;
            dateToggleBtn.Content = dateSectionCollapsed ? "▸" : "▾";
            dateToggleBtn.ToolTip = dateSectionCollapsed ? "展开速记笔记" : "收起速记笔记";
            AnimateScrollViewerHeight(dateScroll, dateSectionCollapsed);
            UpdateSectionDivider();
        }

        private void StickyToggleBtn_Click(object sender, RoutedEventArgs e)
        {
            stickySectionCollapsed = !stickySectionCollapsed;
            stickyToggleBtn.Content = stickySectionCollapsed ? "▸" : "▾";
            stickyToggleBtn.ToolTip = stickySectionCollapsed ? "展开便签" : "收起便签";
            AnimateScrollViewerHeight(stickyScroll, stickySectionCollapsed);
            UpdateSectionDivider();
        }

        /// <summary>
        /// 对滚动视图做像素高度动画：收起时压到 0，展开时恢复到内容自然高度（不超过 MaxHeight）。
        /// 用 ScrollViewer 的 Height 做 DoubleAnimation，动画结束后回到 NaN 让内容自适应，
        /// 这样窗口缩放、内容增减都能正确响应，且不会像 GridLength 动画那样卡死在 0。
        /// </summary>
        private void AnimateScrollViewerHeight(ScrollViewer sv, bool collapse)
        {
            if (sv == null) return;
            sv.BeginAnimation(FrameworkElement.HeightProperty, null);

            double from, to;
            if (collapse)
            {
                from = sv.ActualHeight > 0 ? sv.ActualHeight : sv.DesiredSize.Height;
                to = 0;
            }
            else
            {
                sv.Visibility = Visibility.Visible;
                sv.Height = double.NaN;
                sv.UpdateLayout();
                double natural = sv.ActualHeight > 0 ? sv.ActualHeight : sv.DesiredSize.Height;
                double max = sv.MaxHeight < double.PositiveInfinity ? sv.MaxHeight : natural;
                to = Math.Min(natural, max);
                from = 0;
                sv.Height = 0;
            }

            var anim = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(190))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            anim.Completed += (s, e) =>
            {
                sv.BeginAnimation(FrameworkElement.HeightProperty, null);
                sv.Height = double.NaN;
                if (collapse) sv.Visibility = Visibility.Collapsed;
            };
            sv.BeginAnimation(FrameworkElement.HeightProperty, anim);
        }

        /// <summary>速记笔记最多占列表区一半高度，超出部分独立滚动。</summary>
        private void UpdateDateScrollMaxHeight()
        {
            if (dateScroll == null || listArea == null) return;
            double avail = Math.Max(80, listArea.ActualHeight);
            dateScroll.MaxHeight = Math.Max(80, avail * 0.5);
        }

        /// <summary>带动画收起/展开速记笔记或便签分组：对面板高度做插值，结束后回到 Auto。</summary>
        private void AnimateSection(StackPanel panel, bool collapse)
        {
            if (panel == null) return;
            panel.BeginAnimation(FrameworkElement.HeightProperty, null);

            double from, to;
            if (collapse)
            {
                from = panel.ActualHeight > 0 ? panel.ActualHeight : panel.DesiredSize.Height;
                to = 0;
            }
            else
            {
                panel.Visibility = Visibility.Visible;
                panel.Height = double.NaN;
                panel.UpdateLayout();
                from = 0;
                to = panel.ActualHeight > 0 ? panel.ActualHeight : panel.DesiredSize.Height;
                panel.Height = from;
            }

            var anim = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(190))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            anim.Completed += (s, e) =>
            {
                panel.BeginAnimation(FrameworkElement.HeightProperty, null);
                panel.Height = double.NaN;
                if (collapse) panel.Visibility = Visibility.Collapsed;
            };
            panel.BeginAnimation(FrameworkElement.HeightProperty, anim);
        }

        private void UpdateSectionDivider()
        {
            if (sectionDivider == null) return;
            sectionDivider.Visibility = (dateSectionCollapsed && stickySectionCollapsed)
                ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>带动画显示 / 隐藏左侧导航栏；列宽跟随 navPanel.Width 自动变化。</summary>
        private void ToggleNav()
        {
            if (navPanel == null) return;
            double target = navCollapsed ? NavExpandedWidth : 0;
            navCollapsed = !navCollapsed;

            navPanel.IsHitTestVisible = !navCollapsed;
            double current = navPanel.ActualWidth;
            navPanel.BeginAnimation(FrameworkElement.WidthProperty, null);
            navPanel.Width = current;
            var anim = new DoubleAnimation(current, target, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            // 把手始终可见，收起后靠它重新展开，因此不再隐藏分隔条
            navSplitter.Visibility = Visibility.Visible;
            navPanel.BeginAnimation(FrameworkElement.WidthProperty, anim);
            if (navHandleBtn != null) navHandleBtn.ToolTip = navCollapsed ? "显示侧栏" : "隐藏侧栏";
            if (navToggleArrow != null) navToggleArrow.Text = navCollapsed ? "›" : "‹";
        }

        private void NavToggleBtn_Click(object sender, RoutedEventArgs e) { ToggleNav(); }

        private void NewTodayBtn_Click(object sender, RoutedEventArgs e)
        {
            SaveCurrent();
            int idx = Store.NextIndexForDate(cfg, DateTime.Today);
            string key = Store.NoteKeyFor(DateTime.Today, idx);
            Store.CreateEmptyNote(cfg, key);
            OpenNote(key, true);
            if (searchBox != null) { suppressSearch = true; searchBox.Text = ""; suppressSearch = false; }
            if (searchResultsWrap != null) searchResultsWrap.Visibility = Visibility.Collapsed;
        }

        private void NavSplitter_Click(object sender, MouseButtonEventArgs e)
        {
            ToggleNav();
        }

        // ---------- 搜索 ----------
        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (searchHint != null)
                searchHint.Visibility = string.IsNullOrEmpty(searchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
            if (suppressSearch || searchResults == null) return;
            string q = searchBox.Text.Trim();
            RenderSearchResults(q);
        }

        private void RenderSearchResults(string q)
        {
            searchResults.Children.Clear();
            if (string.IsNullOrEmpty(q))
            {
                searchResultsWrap.Visibility = Visibility.Collapsed;
                return;
            }
            var hits = Store.SearchNotes(cfg, q);
            searchResultsWrap.Visibility = Visibility.Visible;
            if (hits.Count == 0)
            {
                searchResults.Children.Add(new TextBlock
                {
                    Text = "  未找到匹配记录",
                    FontSize = 11, Foreground = (Brush)Application.Current.Resources["TextMuted"],
                    Margin = new Thickness(10, 4, 4, 4)
                });
                return;
            }
            var head = new TextBlock
            {
                Text = string.Format("  找到 {0} 篇：", hits.Count),
                FontSize = 10.5, Foreground = (Brush)Application.Current.Resources["TextMuted"],
                Margin = new Thickness(10, 4, 4, 2)
            };
            searchResults.Children.Add(head);
            foreach (var hit in hits)
            {
                string key = hit.Key;
                if (!Store.IsNoteKey(key)) continue;
                var sp = new StackPanel { Margin = new Thickness(6, 1, 6, 1) };
                var title = new TextBlock
                {
                    Text = key, FontSize = 11.5, FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)Application.Current.Resources["Accent"]
                };
                var snip = new TextBlock
                {
                    Text = hit.Value, FontSize = 10, TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = (Brush)Application.Current.Resources["TextSecondary"]
                };
                sp.Children.Add(title); sp.Children.Add(snip);
                var b = new Button
                {
                    Content = sp, HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                    Padding = new Thickness(6, 5, 6, 5), Cursor = Cursors.Hand, FocusVisualStyle = null
                };
                string captured = key;
                b.Click += (s, e) => OpenNote(captured, true);
                searchResults.Children.Add(b);
            }
        }

        // ---------- 便签 ----------
        private void NewStickyBtn_Click(object sender, RoutedEventArgs e)
        {
            SaveCurrent();
            var dlg = new InputDialog("新建便签", "便签名称：", "未命名便签") { Owner = this };
            if (dlg.ShowDialog() != true) return;
            string name = string.IsNullOrWhiteSpace(dlg.InputText) ? "未命名便签" : dlg.InputText.Trim();
            var st = new Store.Sticky
            {
                id = Guid.NewGuid().ToString("N"),
                name = name,
                html = "", text = "",
                updated = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss")
            };
            stickies.Add(st);
            lastStickiesUpdated = Store.SaveStickies(cfg, stickies);
            OpenSticky(st.id);
        }

        private void OpenSticky(string id)
        {
            SaveCurrent();
            var st = stickies.FirstOrDefault(x => x.id == id);
            if (st == null) return;
            currentStickyId = id;
            loadingFile = true;
            if (string.IsNullOrEmpty(st.html))
            {
                var pd = new FlowDocument();
                RichText.SetPlainText(pd, st.text);
                noteBox.Document = pd;
            }
            else noteBox.Document = RichText.FromHtml(st.html);
            loadingFile = false;
            lastText = RichText.GetText(noteBox.Document);
            saveTimer.Stop();
            ResetUndoStack();
            if (dateBtn != null) dateBtn.Content = "📌 " + st.name;
            RenderStickyList(); RenderDateList();
        }

        private void RenameSticky(string id)
        {
            var st = stickies.FirstOrDefault(x => x.id == id);
            if (st == null) return;
            var dlg = new InputDialog("重命名便签", "便签名称：", st.name) { Owner = this };
            if (dlg.ShowDialog() != true) return;
            st.name = string.IsNullOrWhiteSpace(dlg.InputText) ? st.name : dlg.InputText.Trim();
            st.updated = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
            lastStickiesUpdated = Store.SaveStickies(cfg, stickies);
            RenderStickyList();
            if (currentStickyId == id && dateBtn != null) dateBtn.Content = "📌 " + st.name;
        }

        private void DeleteSticky(string id)
        {
            var st = stickies.FirstOrDefault(x => x.id == id);
            if (st == null) return;
            var confirm = new ConfirmWindow(cfg, "确定删除便签「" + st.name + "」吗？此操作不可撤销。") { Owner = this };
            if (confirm.ShowDialog() != true) return;
            stickies.Remove(st);
            lastStickiesUpdated = Store.SaveStickies(cfg, stickies);
            if (currentStickyId == id) OpenToday(true);
            else RenderStickyList();
        }

        private void SaveCurrent()
        {
            saveTimer.Stop();
            if (loadingFile || noteBox.Document == null) return;
            if (currentStickyId != null)
            {
                // 便签模式：把编辑区内容写回对应便签
                var st = stickies.FirstOrDefault(x => x.id == currentStickyId);
                if (st == null) return;
                st.html = RichText.ToHtml(noteBox.Document);
                st.text = RichText.GetText(noteBox.Document);
                st.updated = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
                lastStickiesUpdated = Store.SaveStickies(cfg, stickies);
                return;
            }
            if (currentFile == null) return;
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
                if (loadingFile || applyingRemote || imeComposing || saveTimer.IsEnabled) return;

                // 飞牛端新建 yyyy-MM-dd-N 后，侧栏列表自动刷新（便签模式下也刷新）
                if (KeysSignature() != lastKeysSignature)
                {
                    RenderDateList();
                    if (searchBox != null && !string.IsNullOrWhiteSpace(searchBox.Text))
                        RenderSearchResults(searchBox.Text);
                }

                // 便签模式：检测 stickies.hx 的 updated 是否被飞牛端改过
                if (currentStickyId != null)
                {
                    string sUpdated = Store.StickiesUpdated(cfg);
                    if (string.IsNullOrEmpty(sUpdated) || sUpdated == lastStickiesUpdated) return;
                    stickies = Store.LoadStickies(cfg);
                    lastStickiesUpdated = sUpdated;
                    var cur = stickies.FirstOrDefault(x => x.id == currentStickyId);
                    if (cur != null)
                    {
                        int sCaret = RichText.GetOffset(noteBox.Document, noteBox.CaretPosition);
                        applyingRemote = true; loadingFile = true;
                        if (string.IsNullOrEmpty(cur.html))
                        {
                            var pd = new FlowDocument();
                            RichText.SetPlainText(pd, cur.text);
                            noteBox.Document = pd;
                        }
                        else noteBox.Document = RichText.FromHtml(cur.html);
                        noteBox.CaretPosition = RichText.GetPosition(noteBox.Document, Math.Min(sCaret, RichText.GetText(noteBox.Document).Length));
                        loadingFile = false; applyingRemote = false;
                        lastText = RichText.GetText(noteBox.Document);
                        ResetUndoStack();
                    }
                    RenderStickyList();
                    return;
                }

                if (currentFile == null) return;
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

        // ---------- 窗口几何状态记忆 ----------
        /// <summary>启动时恢复上次保存的窗口宽高、位置与最大化状态；异常配置自动回退到居中默认值。</summary>
        private void RestoreWindowBounds()
        {
            try
            {
                if (cfg == null) return;
                Rect work = SystemParameters.WorkArea;
                double w = cfg.window_width > 0 ? cfg.window_width : Width;
                double h = cfg.window_height > 0 ? cfg.window_height : Height;
                w = Math.Max(MinWidth, Math.Min(w, work.Width));
                h = Math.Max(MinHeight, Math.Min(h, work.Height));
                Width = w;
                Height = h;

                if (cfg.window_left.HasValue && cfg.window_top.HasValue)
                {
                    double l = cfg.window_left.Value;
                    double t = cfg.window_top.Value;
                    const double margin = 60;
                    if (l + w < work.Left + margin || l > work.Right - margin)
                        l = work.Left + (work.Width - w) / 2;
                    if (t + h < work.Top + margin || t > work.Bottom - margin)
                        t = work.Top + (work.Height - h) / 2;
                    WindowStartupLocation = WindowStartupLocation.Manual;
                    Left = l;
                    Top = t;
                }

                if (cfg.window_maximized) WindowState = WindowState.Maximized;
            }
            catch { }
        }

        /// <summary>退出时保存窗口几何状态；最大化/最小化时保存还原后的尺寸，避免把全屏尺寸写成普通窗口尺寸。</summary>
        private void SaveWindowBounds()
        {
            try
            {
                if (cfg == null) return;
                Rect r = WindowState == WindowState.Normal
                    ? new Rect(Left, Top, Width, Height)
                    : RestoreBounds;
                if (r.Width <= 0 || r.Height <= 0) return;
                cfg.window_left = r.Left;
                cfg.window_top = r.Top;
                cfg.window_width = r.Width;
                cfg.window_height = r.Height;
                cfg.window_maximized = WindowState == WindowState.Maximized;
                Store.Save(cfg);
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
            MainWindow_StateChanged(this, EventArgs.Empty);
            UpdateDateScrollMaxHeight();
            noteBox.Focus();
            Topmost = pinned;
        }

        private void MainWindow_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateDateScrollMaxHeight();
        }

        private void MainWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            SaveWindowBounds();
            SaveCurrent();
            dayTimer?.Stop();
            linkTimer?.Stop();
            syncTimer?.Stop();
            if (trayIcon != null) { trayIcon.Visible = false; trayIcon.Dispose(); trayIcon = null; }
            if (trayMenu != null) { trayMenu.Dispose(); trayMenu = null; }
        }

        // ---------- 右下角托盘 ----------
        private void InitTray()
        {
            try
            {
                trayIcon = new System.Windows.Forms.NotifyIcon();
                trayIcon.Text = "每日速记";
                trayIcon.Visible = false;
                trayIcon.DoubleClick += (s, e) => RestoreFromTray();
                lastTrayIconDark = null;
                ApplyTrayIcon();

                var menu = new TrayMenu();
                lastBrandDark = null;
                ApplyTrayMenuTheme(menu);
                var showItem = menu.AddAction("显示主窗口", TrayActionIcon.Open, false);
                showItem.Click += (s, e) => RestoreFromTray();
                var exitItem = menu.AddAction("退出", TrayActionIcon.Exit, true);
                exitItem.Click += (s, e) => { trayIcon.Visible = false; Dispatcher.BeginInvoke(new Action(() => Close())); };
                menu.Opening += (s, e) => ApplyTrayMenuTheme(menu);
                trayMenu = menu;
                trayIcon.ContextMenuStrip = menu;
            }
            catch { trayIcon = null; }
        }

        // 托盘图标随应用浅色/深色主题切换为对应的居中放大版图标
        private void ApplyTrayIcon()
        {
            if (trayIcon == null) return;
            bool dark = Theme.IsDark(cfg);
            if (lastTrayIconDark == dark) return;
            lastTrayIconDark = dark;
            try
            {
                var name = dark ? "app_dark.ico" : "app.ico";
                var info = Application.GetResourceStream(new Uri("pack://application:,,," + "/" + name));
                if (info != null)
                {
                    using (var s = info.Stream)
                        trayIcon.Icon = new System.Drawing.Icon(s);
                }
                else trayIcon.Icon = System.Drawing.SystemIcons.Application;
            }
            catch { trayIcon.Icon = System.Drawing.SystemIcons.Application; }
        }

        // 托盘右键菜单主题：每次弹出前按当前浅色/深色与强调色刷新，并同步品牌图标
        private void ApplyTrayMenuTheme(TrayMenu menu)
        {
            System.Drawing.Color? accent = null;
            var acc = Application.Current.Resources["Accent"] as SolidColorBrush;
            if (acc != null)
                accent = System.Drawing.Color.FromArgb(acc.Color.A, acc.Color.R, acc.Color.G, acc.Color.B);
            bool dark = Theme.IsDark(cfg);
            menu.SetTheme(dark, accent);
            if (lastBrandDark != dark)
            {
                lastBrandDark = dark;
                menu.SetBrand(LoadTrayLogo(dark), "v" + UpdateService.DisplayVersion);
            }
        }

        private static System.Drawing.Image LoadTrayLogo(bool dark)
        {
            try
            {
                var name = dark ? "app_logo_dark.png" : "app_logo.png";
                var info = Application.GetResourceStream(new Uri("pack://application:,,," + "/" + name));
                if (info != null)
                {
                    using (var s = info.Stream)
                    using (var ms = new System.IO.MemoryStream())
                    {
                        s.CopyTo(ms);
                        ms.Position = 0;
                        using (var tmp = System.Drawing.Image.FromStream(ms))
                            return new System.Drawing.Bitmap(tmp);
                    }
                }
            }
            catch { }
            return null;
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
            ApplyTrayIcon();
            if (trayMenu != null) ApplyTrayMenuTheme(trayMenu);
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
                // 光标在编号行最前面（Home/行首）时：在上方新增一行，原行及后续编号顺延。
                // 这样「1.甲 / 2.乙」在「1.甲」行首回车 → 「1.（空）/ 2.甲 / 3.乙」，光标停在新行。
                // 否则（行中/行尾回车）维持原行为：在下方插入新行。
                bool atLineStart = noteBox.CaretPosition.CompareTo(para.ContentStart) <= 0;
                if (atLineStart)
                {
                    int len = AutoNumber.LeadingNumberLength(lineText, cfg.number_rules);
                    string leading = len > 0 ? lineText.Substring(0, len) : "";
                    Paragraph prev = RichText.InsertParagraphBefore(noteBox.Document, para, leading);
                    noteBox.CaretPosition = prev.ContentEnd;
                    ApplyRenumberAll();
                    noteBox.CaretPosition = prev.ContentEnd;
                }
                else
                {
                    Paragraph next = RichText.InsertParagraphAfter(noteBox.Document, para, prefix);
                    noteBox.CaretPosition = next.ContentEnd;
                    // 在列表中间回车插入新行后，后续同规则编号要自动顺延（1,2,3 → 1,2,新,3,4）。
                    // TextChanged 只在删除时重排，插入时不重排，故这里显式调用一次，与 Web 端 RenumberAll 行为一致。
                    ApplyRenumberAll();
                }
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
            UpdateUndoButtons();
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
            UpdateUndoButtons();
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
            UpdateUndoButtons();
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
                ApplyDefaultFont();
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
            NoteBox_SelectionChanged(null, null);
        }

        private void MenuUndo_Click(object sender, RoutedEventArgs e) { DoUndo(); }
        private void MenuRedo_Click(object sender, RoutedEventArgs e) { DoRedo(); }
        private void UndoBtn_Click(object sender, RoutedEventArgs e) { noteBox.Focus(); DoUndo(); }
        private void RedoBtn_Click(object sender, RoutedEventArgs e) { noteBox.Focus(); DoRedo(); }

        /// <summary>按撤销栈位置刷新工具栏撤销/重做按钮的可用状态。</summary>
        private void UpdateUndoButtons()
        {
            if (undoBtn == null || redoBtn == null) return;
            undoBtn.IsEnabled = undoPos > 0;
            redoBtn.IsEnabled = undoPos >= 0 && undoPos < undoStack.Count - 1;
        }
        private void MenuBold_Click(object sender, RoutedEventArgs e)
        {
            noteBox.Focus();
            EditingCommands.ToggleBold.Execute(null, noteBox);
            NoteBox_SelectionChanged(null, null);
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
