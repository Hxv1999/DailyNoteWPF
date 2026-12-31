using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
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

    /// <summary>可对 RowDefinition.Height（GridLength）做平滑插值的动画，用于分区展开 / 收起的行高过渡。</summary>
    public class GridLengthAnimation : AnimationTimeline
    {
        public static readonly DependencyProperty FromProperty = DependencyProperty.Register(
            nameof(From), typeof(GridLength), typeof(GridLengthAnimation), new PropertyMetadata(new GridLength(0, GridUnitType.Pixel)));
        public static readonly DependencyProperty ToProperty = DependencyProperty.Register(
            nameof(To), typeof(GridLength), typeof(GridLengthAnimation), new PropertyMetadata(new GridLength(0, GridUnitType.Pixel)));
        public static readonly DependencyProperty EasingFunctionProperty = DependencyProperty.Register(
            nameof(EasingFunction), typeof(IEasingFunction), typeof(GridLengthAnimation), new PropertyMetadata(null));

        public GridLength From { get { return (GridLength)GetValue(FromProperty); } set { SetValue(FromProperty, value); } }
        public GridLength To { get { return (GridLength)GetValue(ToProperty); } set { SetValue(ToProperty, value); } }
        public IEasingFunction EasingFunction { get { return (IEasingFunction)GetValue(EasingFunctionProperty); } set { SetValue(EasingFunctionProperty, value); } }

        public override Type TargetPropertyType { get { return typeof(GridLength); } }
        protected override Freezable CreateInstanceCore() { return new GridLengthAnimation(); }

        public override object GetCurrentValue(object defaultOriginValue, object defaultDestinationValue, AnimationClock animationClock)
        {
            double progress = animationClock != null && animationClock.CurrentProgress.HasValue ? animationClock.CurrentProgress.Value : 0.0;
            var ease = EasingFunction;
            if (ease != null) progress = ease.Ease(progress);
            double from = From.Value;
            double to = To.Value;
            return new GridLength(from + (to - from) * progress, GridUnitType.Pixel);
        }
    }

    public partial class MainWindow : Window
    {
        private int navSectionLayoutAnimVersion;
        private bool navSectionRowsAnimating;
        private DispatcherTimer navSectionLayoutTimer;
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
        private string lastSavedSig = "";
        private string currentFile;
        private string currentKey;
        private DateTime currentDate;
        private DateTime lastSystemDay = DateTime.Today;

        // 左侧导航：便签模式（currentStickyId != null 时编辑区显示便签而非某天笔记）
        private string currentStickyId;
        private List<Store.Sticky> stickies = new List<Store.Sticky>();
        private string lastStickiesUpdated = "";
        // 待办模式：与速记/便签完全独立，currentTodoId != null 时主区显示待办面板
        private string currentTodoId;
        private List<Store.TodoPage> todoPages = new List<Store.TodoPage>();
        private string lastTodosUpdated = "";
        private bool todoDirty;
        private bool todoSectionCollapsed;
        private DispatcherTimer todoSaveTimer;
        // 同一条待办的同一个提醒时间只弹一次（防止跨端回写竞态重复提醒）
        private readonly Dictionary<string, string> todoAlerted = new Dictionary<string, string>();
        // 本地已删除、等待随下次保存写盘的待办页 id（用于合并期间对端新增的页面而不让已删页面复活）
        private readonly HashSet<string> todoDeletedIds = new HashSet<string>();
        // 单独加密：当前速记 / 便签的锁定状态；密码只在本次运行内缓存，程序退出后需重新输入
        private bool noteLocked, noteUnlocked;
        private string notePassword, noteCipher = "";
        private readonly Dictionary<string, string> notePasswords = new Dictionary<string, string>();
        private readonly Dictionary<string, string> stickyPasswords = new Dictionary<string, string>();
        // 离开某篇速记/便签（或窗口隐藏/最小化）的时刻：超过「离开后自动锁定」时长后清除口令缓存，需重新输入密码
        private readonly Dictionary<string, DateTime> noteLeftAt = new Dictionary<string, DateTime>();
        private readonly Dictionary<string, DateTime> stickyLeftAt = new Dictionary<string, DateTime>();
        private DispatcherTimer autoLockTimer;
        private bool appLockActive;
        // 打开加密速记/便签时自动弹出密码框的防重入标志
        private bool autoUnlockPrompting;
        private bool navCollapsed;
        private const double NavDefaultWidth = 186;
        private const double NavMinWidth = 160;
        private const double NavMaxWidth = 460;
        private double navWidth = NavDefaultWidth;
        private bool navResizeTracking;
        private bool navResizeMoved;
        private Point navResizeStart;
        private double navResizeStartWidth;
        private bool suppressNavToggle;
        private string navSectionOrder = "date,sticky,todo";
        private bool navSectionDragTracking;
        private bool navSectionDragMoved;
        private Point navSectionDragStart;
        private Grid navSectionDragItem;
        private TranslateTransform navSectionDragTransform;
        private double navSectionDragGrabOffset;
        private double navSectionDragDesiredTop;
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
        // 表格单元格选区（与飞牛端一致：鼠标按格拖选 / Shift 点选，按格模型取矩形范围）。
        // 不直接用 RichTextBox 的文本选区内含单元格：WPF 在格边界会把相邻格也算进来，导致「多合并」。
        private Table _cellSelTable;
        private TableCell _cellSelAnchor;
        private TableCell _cellSelHover;
        private bool _cellSelDragging;
        private readonly HashSet<TableCell> _cellSelCells = new HashSet<TableCell>();
        private static readonly Brush CellSelHighlightBrush = CreateCellSelHighlightBrush();
        private static Brush CreateCellSelHighlightBrush()
        {
            var b = new SolidColorBrush(Color.FromArgb(72, 82, 140, 210));
            b.Freeze();
            return b;
        }

        // 斜杠快捷菜单：空行按 / 弹出，↑↓ 选择、Enter 确认、Esc 取消
        private bool slashOpen;
        private int slashIndex;
        private Paragraph slashPara;
        private List<Button> slashButtons = new List<Button>();
        private bool slashMutating;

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
            // 右键菜单粘贴等命令源可能不在 noteBox 的路由树上，窗口级再挂一层兜底
            DataObject.AddPastingHandler(this, NoteBox_Pasting);
            AddHandler(CommandManager.PreviewExecutedEvent, new ExecutedRoutedEventHandler(OnPreviewPasteExecuted));
            AddHandler(Hyperlink.ClickEvent, new RoutedEventHandler(NoteBox_LinkClick));
            // 表格单元格选区：按格记录锚点与当前格，合并时只合并选中的单元格（避免 WPF 文本选区在格边界多选邻格）
            noteBox.PreviewMouseLeftButtonDown += NoteBox_CellSelMouseDown;
            noteBox.PreviewMouseMove += NoteBox_CellSelMouseMove;
            noteBox.PreviewMouseLeftButtonUp += NoteBox_CellSelMouseUp;

            cfg = Store.Load();
            Store.ActiveSettings = cfg;
            pinned = cfg.window_pinned;   // 记忆上次置顶/取消置顶的选择
            // 填写了访问密钥但尚未识别创建人时，按共享文件夹内密钥指纹自动补出同步账号
            if (!string.IsNullOrWhiteSpace(cfg.sync_key) && string.IsNullOrWhiteSpace(cfg.sync_creator))
            {
                string det = Store.DetectCreatorByKey(cfg);
                if (!string.IsNullOrEmpty(det)) { cfg.sync_creator = det; Store.Save(cfg); }
            }
            ApplyDefaultFont();
            RestoreWindowBounds();
            InitNavWidth();
            InitNavSectionOrder();
            ShowInTaskbar = true;
            InitTray();

            SourceInitialized += MainWindow_SourceInitialized;
            Loaded += MainWindow_Loaded;
            Closing += MainWindow_Closing;
            StateChanged += MainWindow_StateChanged;
            SizeChanged += MainWindow_SizeChanged;

            // saveTimer 必须先建好：下面给 noteBox 赋值会触发 TextChanged
            saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2000) };
            saveTimer.Tick += (s, e) => SaveCurrent();
            todoSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
            todoSaveTimer.Tick += (s, e) => { todoSaveTimer.Stop(); FlushTodoSave(); };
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

            // 离开后自动锁定：每 5 秒检查一次，超时清除已解锁口令（当前加密项若在后台/托盘中则切回锁定占位）
            autoLockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            autoLockTimer.Tick += (s, e) => AutoLockTick();
            autoLockTimer.Start();

            Ui.UseCustomCaption(this, 42, true);
            verBtn.Content = "v" + UpdateService.DisplayVersion;
            InitFormatBar();
            ApplyTheme();

            // 便签与左侧导航
            stickies = Store.LoadStickies(cfg);
            lastStickiesUpdated = Store.StickiesUpdated(cfg);
            todoPages = Store.LoadTodos(cfg);
            lastTodosUpdated = Store.TodosUpdated(cfg);
            RenderDateList();
            RenderStickyList();
            RenderTodoSidebar();
            UpdateLockButton();
            InitAppLockUI();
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
            if (slashOpen && slashPara != null && noteBox.CaretPosition.Paragraph != slashPara) CloseSlashPopup();
            UpdateTableBarVisibility();
        }

        // ---------- 斜杠快捷菜单 / 表格工具栏 ----------
        private void EnsureSlashButtons()
        {
            if (slashButtons.Count == 0 && slashList != null)
                slashButtons = slashList.Children.OfType<Button>().ToList();
        }

        private void UpdateSlashSelection()
        {
            EnsureSlashButtons();
            for (int i = 0; i < slashButtons.Count; i++)
                slashButtons[i].Tag = i == slashIndex ? "sel" : null;
        }

        private void CloseSlashPopup()
        {
            slashOpen = false;
            slashPara = null;
            if (slashPopup != null) slashPopup.IsOpen = false;
        }

        private void SlashPopup_Closed(object sender, EventArgs e)
        {
            slashOpen = false;
            slashPara = null;
        }

        /// <summary>在空段落按 / 时插入斜杠并打开快捷菜单。返回 true 表示已接管输入。</summary>
        private bool TryOpenSlashMenu(bool existingSlash = false)
        {
            // 状态不一致时复位：避免 Popup 被异常关闭（Closed 未触发）后 slashOpen 卡住，
            // 导致后续按 / 永远直接返回、菜单再也呼不出来。
            if (slashOpen)
            {
                if (slashPopup == null || !slashPopup.IsOpen) { slashOpen = false; slashPara = null; }
                else return false;
            }
            if (imeComposing) return false;
            if (!noteBox.Selection.IsEmpty) return false;
            if (TableOps.FindTableCell(noteBox.CaretPosition) != null) return false;
            Paragraph p = noteBox.CaretPosition.Paragraph;
            if (p == null)
            {
                // 空文档还没有段落，或光标在块边界上：补一个段落再打开菜单
                p = new Paragraph();
                noteBox.Document.Blocks.Add(p);
                noteBox.CaretPosition = p.ContentStart;
            }
            int lv;
            if (RichText.IsHeading(p, out lv) || RichText.IsDivider(p)) return false;
            string txt = new TextRange(p.ContentStart, p.ContentEnd).Text ?? "";
            txt = txt.Replace("\r", "").Replace("\n", "").Replace("\u200b", "").Replace("\ufeff", "");
            bool isEmpty = txt.Trim().Length == 0;
            bool isSlash = txt == "/" || txt == "／";
            if (!(isEmpty || (existingSlash && isSlash))) return false;
            foreach (Inline inl in p.Inlines)
                if (inl is InlineUIContainer) return false;

            slashMutating = true;
            try
            {
                p.Inlines.Clear();
                p.Inlines.Add(new Run("/"));
                slashPara = p;
                slashOpen = true;
                slashIndex = 0;
                UpdateSlashSelection();
                noteBox.Selection.Select(p.ContentEnd, p.ContentEnd);
                noteBox.CaretPosition = p.ContentEnd;
            }
            finally { slashMutating = false; }
            // 合成修改期间 TextChanged 被跳过，这里补一次保存与撤销提交计时
            lastText = RichText.GetText(noteBox.Document);
            if (saveTimer != null) { saveTimer.Stop(); saveTimer.Start(); }
            if (undoCommitTimer != null) { undoCommitTimer.Stop(); undoCommitTimer.Start(); }

            Rect rect = new Rect(0, 0, 0, 20);
            try
            {
                Rect cr = noteBox.CaretPosition.GetCharacterRect(LogicalDirection.Backward);
                if (!cr.IsEmpty && cr.Height > 0) rect = cr;
                else
                {
                    Rect pr = p.ContentStart.GetCharacterRect(LogicalDirection.Forward);
                    if (!pr.IsEmpty) rect = pr;
                }
            }
            catch { }
            slashPopup.PlacementTarget = noteBox;
            slashPopup.PlacementRectangle = new Rect(rect.Left, rect.Bottom + 4, 0, 0);
            slashPopup.HorizontalOffset = 0;
            slashPopup.VerticalOffset = 0;
            slashPopup.IsOpen = true;
            return true;
        }

        private void NoteBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            if ((e.Text == "/" || e.Text == "／") && (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) == 0)
            {
                // "/" 是普通 ASCII 输入，绝不可能是 IME 合成中：即使合成状态卡住也强制复位，确保能呼出菜单
                imeComposing = false;
                if (TryOpenSlashMenu()) e.Handled = true;
            }
        }

        private void SlashItem_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            ExecuteSlashCommand(btn == null ? null : btn.CommandParameter as string);
        }

        private void ExecuteSlashCommand(string cmd)
        {
            if (string.IsNullOrEmpty(cmd)) { CloseSlashPopup(); return; }
            Paragraph p = slashPara;
            CloseSlashPopup();
            if (p == null) return;
            bool inDoc = false;
            foreach (Block b in noteBox.Document.Blocks) if (b == p) { inDoc = true; break; }
            if (!inDoc) return;

            string txt = new TextRange(p.ContentStart, p.ContentEnd).Text;
            if (txt.StartsWith("/")) RichText.ReplaceLeading(p, 1, "");
            string tag = p.Tag as string;

            if (cmd.Length == 2 && cmd[0] == 'h' && cmd[1] >= '1' && cmd[1] <= '4')
            {
                RichText.ApplyHeading(p, cmd[1] - '0');
                noteBox.Selection.Select(p.ContentEnd, p.ContentEnd);
                noteBox.CaretPosition = p.ContentEnd;
            }
            else if (cmd == "ol" || cmd == "ul")
            {
                string prefix = cmd == "ol" ? "1. " : "· ";
                var afterText = new TextRange(p.ContentStart, p.ContentEnd).Text;
                if (string.IsNullOrEmpty(afterText))
                {
                    p.Inlines.Clear();
                    p.Inlines.Add(new Run(prefix));
                }
                else RichText.ReplaceLeading(p, 0, prefix);
                noteBox.CaretPosition = CaretAtParagraphTextLength(p, prefix.Length);
            }
            else if (cmd == "hr")
            {
                Paragraph after = RichText.InsertParagraphAfter(noteBox.Document, p, "");
                Paragraph hr = RichText.CreateDivider();
                noteBox.Document.Blocks.InsertBefore(p, hr);
                noteBox.Document.Blocks.Remove(p);
                noteBox.CaretPosition = after.ContentStart;
            }
            else if (cmd == "table")
            {
                Table table = TableOps.CreateTable(3, 3);
                Paragraph after = RichText.InsertParagraphAfter(noteBox.Document, p, "");
                noteBox.Document.Blocks.InsertBefore(p, table);
                noteBox.Document.Blocks.Remove(p);
                FocusFirstCell(table);
                _ = after;
            }
            else return;
            MarkEdited();
            UpdateTableBarVisibility();
        }

        private void UpdateTableBarVisibility()
        {
            if (tableBar == null || noteBox == null) return;
            bool inTable = false;
            try { inTable = TableOps.FindTableCell(noteBox.CaretPosition) != null; } catch { }
            tableBar.Visibility = inTable ? Visibility.Visible : Visibility.Collapsed;
        }

        private static void FocusFirstCell(Table table)
        {
            if (table == null) return;
            foreach (TableRowGroup g in table.RowGroups)
                foreach (TableRow r in g.Rows)
                    foreach (TableCell c in r.Cells)
                    {
                        var p = TableOps.CellParagraph(c);
                        if (p != null) { ((MainWindow)Application.Current.MainWindow)?.FocusCellParagraph(p, false); }
                        return;
                    }
        }

        private void FocusCellParagraph(Paragraph p, bool toEnd)
        {
            if (p == null || noteBox == null) return;
            noteBox.Focus();
            noteBox.Selection.Select(p.ContentStart, p.ContentStart);
            noteBox.CaretPosition = toEnd ? p.ContentEnd : p.ContentStart;
            UpdateTableBarVisibility();
        }

        private bool TryGetTableContext(out Table table, out TableCell cell)
        {
            table = null; cell = null;
            try
            {
                cell = TableOps.FindTableCell(noteBox.CaretPosition);
                if (cell != null) table = TableOps.FindTable(noteBox.CaretPosition);
                if (table == null && !noteBox.Selection.IsEmpty)
                {
                    table = TableOps.FindTable(noteBox.Selection.Start);
                    if (table != null) cell = TableOps.FindTableCell(noteBox.Selection.Start);
                }
            }
            catch { }
            return table != null && cell != null;
        }

        private static DependencyObject TableParentOf(DependencyObject d)
        {
            if (d == null) return null;
            if (d is FrameworkContentElement fce) return fce.Parent;
            if (d is FrameworkElement fe) return fe.Parent ?? VisualTreeHelper.GetParent(d);
            if (d is Visual) return VisualTreeHelper.GetParent(d);
            if (d is ContentElement ce)
            {
                var p = ContentOperations.GetParent(ce);
                if (p != null) return p;
                return (ce as FrameworkContentElement)?.Parent;
            }
            return LogicalTreeHelper.GetParent(d);
        }

        private static Table FindTableFromElement(DependencyObject d)
        {
            int guard = 0;
            while (d != null && guard++ < 64)
            {
                if (d is Table t) return t;
                d = TableParentOf(d);
            }
            return null;
        }

        private TableCell CellFromMousePoint(Point pt, out Table table)
        {
            table = null;
            if (noteBox == null) return null;
            try
            {
                // 用真实命中测试（InputHitTest）而不是 GetPositionFromPoint(pt, true)：
                // snapToText=true 会在点在单元格边框/间隙/表格外时吸附到最近的文字位置，
                // 拖选经过格线时就会把相邻行/列也算进来，造成 Windows 端「多合并」。
                DependencyObject d = noteBox.InputHitTest(pt) as DependencyObject;
                int guard = 0;
                while (d != null && guard++ < 64)
                {
                    if (d is TableCell cell)
                    {
                        Table t = FindTableFromElement(cell);
                        if (t == null) return null;
                        table = t;
                        return cell;
                    }
                    if (d is Table) return null;
                    d = TableParentOf(d);
                }
            }
            catch { }
            return null;
        }

        private void NoteBox_CellSelMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (noteBox == null) return;
            Table t; TableCell cell;
            try { cell = CellFromMousePoint(e.GetPosition(noteBox), out t); } catch { return; }
            if (cell == null || t == null)
            {
                // 点在表格外：取消按格选区（不影响普通文本编辑）
                if (!_cellSelDragging) ClearCellSelection();
                return;
            }
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            if (shift && _cellSelAnchor != null && _cellSelTable == t)
            {
                _cellSelDragging = false;
                UpdateCellSelectionRange(_cellSelAnchor, cell);
                return;
            }
            _cellSelDragging = true;
            _cellSelTable = t;
            _cellSelAnchor = cell;
            _cellSelHover = cell;
            SetCellSelection(new[] { cell });
        }

        private void NoteBox_CellSelMouseMove(object sender, MouseEventArgs e)
        {
            if (!_cellSelDragging || _cellSelTable == null || noteBox == null) return;
            if (e.LeftButton != MouseButtonState.Pressed) { _cellSelDragging = false; return; }
            Table t; TableCell cell;
            try { cell = CellFromMousePoint(e.GetPosition(noteBox), out t); } catch { return; }
            if (cell == null || t != _cellSelTable) return;
            if (!ReferenceEquals(cell, _cellSelHover))
            {
                _cellSelHover = cell;
                UpdateCellSelectionRange(_cellSelAnchor, cell);
            }
        }

        private void NoteBox_CellSelMouseUp(object sender, MouseButtonEventArgs e)
        {
            _cellSelDragging = false;
            _cellSelHover = null;
        }

        private void UpdateCellSelectionRange(TableCell anchor, TableCell focus)
        {
            if (anchor == null || focus == null || _cellSelTable == null) return;
            try
            {
                var m = TableOps.Build(_cellSelTable);
                var ca = TableOps.Find(m, anchor);
                var cb = TableOps.Find(m, focus);
                if (ca == null || cb == null) return;
                int r0 = Math.Min(ca.Row, cb.Row);
                int r1 = Math.Max(ca.Row + ca.RowSpan - 1, cb.Row + cb.RowSpan - 1);
                int c0 = Math.Min(ca.Col, cb.Col);
                int c1 = Math.Max(ca.Col + ca.ColSpan - 1, cb.Col + cb.ColSpan - 1);
                var set = new List<TableCell>();
                foreach (var cr in m.Cells)
                {
                    if (cr.Row <= r1 && cr.Row + cr.RowSpan - 1 >= r0 && cr.Col <= c1 && cr.Col + cr.ColSpan - 1 >= c0)
                        set.Add(cr.Cell);
                }
                if (set.Count > 0) SetCellSelection(set);
            }
            catch { }
        }

        private void SetCellSelection(IEnumerable<TableCell> cells)
        {
            ClearCellSelectionVisualOnly();
            _cellSelCells.Clear();
            if (cells != null)
                foreach (var c in cells) if (c != null) _cellSelCells.Add(c);
            foreach (var c in _cellSelCells)
            {
                try { c.Background = CellSelHighlightBrush; } catch { }
            }
            UpdateTableBarVisibility();
        }

        private void ClearCellSelectionVisualOnly()
        {
            foreach (var c in _cellSelCells)
            {
                try { c.SetResourceReference(TableCell.BackgroundProperty, "TableCellBg"); } catch { }
            }
        }

        private void ClearCellSelection()
        {
            ClearCellSelectionVisualOnly();
            _cellSelCells.Clear();
            _cellSelTable = null;
            _cellSelAnchor = null;
            _cellSelHover = null;
            _cellSelDragging = false;
        }

        private void ResetCellSelectionTo(TableCell cell)
        {
            ClearCellSelection();
            if (cell == null) return;
            try
            {
                _cellSelTable = TableOps.FindTable(cell.ContentStart);
                _cellSelAnchor = cell;
                _cellSelHover = cell;
                _cellSelCells.Add(cell);
            }
            catch { }
        }

        private void TableBtn_Click(object sender, RoutedEventArgs e) { InsertTableAtCaret(3, 3); }

        private void InsertTableAtCaret(int rows, int cols)
        {
            Table table = TableOps.CreateTable(rows, cols);
            TableCell host = TableOps.FindTableCell(noteBox.CaretPosition);
            if (host != null)
            {
                Table hostTable = TableOps.FindTable(noteBox.CaretPosition);
                if (hostTable != null)
                {
                    var after = new Paragraph();
                    noteBox.Document.Blocks.InsertAfter(hostTable, table);
                    noteBox.Document.Blocks.InsertAfter(table, after);
                }
                else
                {
                    noteBox.Document.Blocks.Add(table);
                    noteBox.Document.Blocks.Add(new Paragraph());
                }
            }
            else
            {
                Paragraph p = noteBox.CaretPosition.Paragraph;
                if (p != null)
                {
                    bool empty = string.IsNullOrEmpty(new TextRange(p.ContentStart, p.ContentEnd).Text) && p.Tag == null;
                    noteBox.Document.Blocks.InsertBefore(p, table);
                    if (!empty)
                    {
                        var after = new Paragraph();
                        noteBox.Document.Blocks.InsertAfter(p, after);
                        // 非空行：表格插在当前行之后（而不是之前）
                        noteBox.Document.Blocks.Remove(table);
                        noteBox.Document.Blocks.InsertAfter(p, table);
                        // after 原本紧跟在 p 后，现在需要挪到 table 后：先移除再插入
                        noteBox.Document.Blocks.Remove(after);
                        noteBox.Document.Blocks.InsertAfter(table, after);
                    }
                    // 空行：table 在 p 前，p 自然成为表格后的继续输入行
                }
                else
                {
                    noteBox.Document.Blocks.Add(table);
                    noteBox.Document.Blocks.Add(new Paragraph());
                }
            }
            FocusFirstCell(table);
            MarkEdited();
            UpdateTableBarVisibility();
        }

        private void TableMergeBtn_Click(object sender, RoutedEventArgs e) { ExecuteTableAction("merge"); }
        private void TableRowAboveBtn_Click(object sender, RoutedEventArgs e) { ExecuteTableAction("rowAbove"); }
        private void TableRowBelowBtn_Click(object sender, RoutedEventArgs e) { ExecuteTableAction("rowBelow"); }
        private void TableColLeftBtn_Click(object sender, RoutedEventArgs e) { ExecuteTableAction("colLeft"); }
        private void TableColRightBtn_Click(object sender, RoutedEventArgs e) { ExecuteTableAction("colRight"); }
        private void TableDeleteRowBtn_Click(object sender, RoutedEventArgs e) { ExecuteTableAction("delRow"); }
        private void TableDeleteColBtn_Click(object sender, RoutedEventArgs e) { ExecuteTableAction("delCol"); }
        private void TableDeleteBtn_Click(object sender, RoutedEventArgs e) { ExecuteTableAction("delTable"); }

        private void ExecuteTableAction(string act)
        {
            if (!TryGetTableContext(out Table table, out TableCell activeCell))
            {
                ShowToast("请先把光标放在表格内");
                return;
            }
            var m = TableOps.Build(table);
            if (m.Cells.Count == 0) return;
            TableCellRef active = TableOps.Find(m, activeCell) ?? m.Cells[0];
            TableCellRef focus = null;

            if (act == "merge")
            {
                var refs = new List<TableCellRef>();
                // 优先使用按格选区（与飞牛端一致）；只有在完全没有按格选区时才退回文本选区推断。
                // 注意：一旦有按格选区（哪怕只选了一个格），绝不再退回 WPF 文本选区，否则格边界会吸附邻格导致多合并。
                bool hasTracked = _cellSelTable == table && _cellSelCells.Count > 0;
                if (hasTracked)
                {
                    foreach (var sc in _cellSelCells)
                    {
                        var cr = TableOps.Find(m, sc);
                        if (cr != null && !refs.Contains(cr)) refs.Add(cr);
                    }
                }
                else
                {
                    var selCells = TableOps.SelectedCells(m, noteBox.Selection);
                    foreach (var sc in selCells)
                    {
                        var cr = TableOps.Find(m, sc);
                        if (cr != null && !refs.Contains(cr)) refs.Add(cr);
                    }
                }
                if (refs.Count < 2)
                {
                    ShowToast("请先拖选多个单元格，或按住 Shift 点选，再点合并");
                    return;
                }
                focus = TableOps.Merge(m, refs);
                if (focus == null) { ShowToast("合并失败，请重新选择单元格"); return; }
                TableOps.Render(m);
                ResetCellSelectionTo(focus.Cell);
                ShowToast("已合并单元格");
            }
            else if (act == "rowAbove")
            {
                int at = active.Row;
                TableOps.InsertRow(m, at);
                TableOps.Render(m);
                focus = TableOps.At(m, at, active.Col);
            }
            else if (act == "rowBelow")
            {
                int at = active.Row + active.RowSpan;
                TableOps.InsertRow(m, at);
                TableOps.Render(m);
                focus = TableOps.At(m, at, active.Col);
            }
            else if (act == "colLeft")
            {
                int at = active.Col;
                TableOps.InsertCol(m, at);
                TableOps.Render(m);
                focus = TableOps.At(m, active.Row, at);
            }
            else if (act == "colRight")
            {
                int at = active.Col + active.ColSpan;
                TableOps.InsertCol(m, at);
                TableOps.Render(m);
                focus = TableOps.At(m, active.Row, at);
            }
            else if (act == "delRow")
            {
                int r = active.Row;
                TableOps.DeleteRow(m, r);
                if (m.Cells.Count == 0 || m.Rows <= 0) { RemoveTableAndPlaceCaret(table); return; }
                TableOps.Render(m);
                focus = TableOps.At(m, Math.Min(r, m.Rows - 1), Math.Min(active.Col, m.Cols - 1)) ?? m.Cells[0];
            }
            else if (act == "delCol")
            {
                int c = active.Col;
                TableOps.DeleteCol(m, c);
                if (m.Cells.Count == 0 || m.Cols <= 0) { RemoveTableAndPlaceCaret(table); return; }
                TableOps.Render(m);
                focus = TableOps.At(m, Math.Min(active.Row, m.Rows - 1), Math.Min(c, m.Cols - 1)) ?? m.Cells[0];
            }
            else if (act == "delTable")
            {
                RemoveTableAndPlaceCaret(table);
                return;
            }
            else return;

            if (focus != null)
            {
                var fp = TableOps.CellParagraph(focus.Cell);
                FocusCellParagraph(fp, true);
                ResetCellSelectionTo(focus.Cell);
            }
            MarkEdited();
            UpdateTableBarVisibility();
        }

        private void RemoveTableAndPlaceCaret(Table table)
        {
            if (table == null || noteBox.Document == null) return;
            var after = new Paragraph();
            noteBox.Document.Blocks.InsertAfter(table, after);
            noteBox.Document.Blocks.Remove(table);
            noteBox.Focus();
            noteBox.Selection.Select(after.ContentStart, after.ContentStart);
            noteBox.CaretPosition = after.ContentStart;
            MarkEdited();
            UpdateTableBarVisibility();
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
        private void OpenNote(string key, bool notify, bool skipSave = false)
        {
            if (!Store.IsNoteKey(key)) return;
            if (!skipSave) SaveCurrent();
            // 记录离开上一篇（速记或便签）的时刻；超过「离开后自动锁定」时长后缓存失效，需重新输密码
            MarkCurrentLeft();

            currentStickyId = null;   // 切回"按日期"模式
            currentTodoId = null;
            SetTodoModeUi(false);
            currentKey = key;
            currentDate = Store.DateOfKey(key).Date;
            currentFile = Store.FilePathFor(cfg, key);
            if (currentDate == DateTime.Today && !Store.EnsureTodayFile(cfg, currentFile) && !string.IsNullOrEmpty(Store.LastWriteError))
                NotifyWriteBlocked();

            loadingFile = true;
            noteLocked = false; noteUnlocked = false; notePassword = null; noteCipher = "";
            var meta = Store.ReadNoteMeta(currentFile);
            bool placeholder = false;
            if (meta.locked)
            {
                noteLocked = true; noteCipher = meta.cipher;
                string cached;
                if (notePasswords.TryGetValue(key, out cached))
                {
                    // 离开已超过自动锁定时长 → 缓存口令作废，回到锁定占位重新输密码；宽限期内直接免密打开
                    DateTime left;
                    if (noteLeftAt.TryGetValue(key, out left) && DateTime.Now - left >= TimeSpan.FromMinutes(AutoLockMinutes))
                    {
                        notePasswords.Remove(key); noteLeftAt.Remove(key);
                    }
                    else
                    {
                        noteLeftAt.Remove(key);
                        try
                        {
                            string decHtml, decText;
                            DnCrypto.DecryptItem(cached, meta.cipher, out decHtml, out decText);
                            noteBox.Document = DocumentFromDecrypted(decHtml, decText);
                            noteUnlocked = true; notePassword = cached;
                        }
                        catch { notePasswords.Remove(key); }
                    }
                }
                if (!noteUnlocked)
                {
                    ShowLockedDocument("🔒 这篇速记已单独加密，点击工具栏的 🔒 输入密码解锁");
                    placeholder = true;
                }
            }
            else
            {
                noteBox.Document = Store.LoadDocument(currentFile);
            }
            if (!placeholder)
            {
                int caret = Store.LoadCaret(cfg, currentKey);
                noteBox.CaretPosition = RichText.GetPosition(noteBox.Document, caret);
            }
            loadingFile = false;
            lastText = placeholder ? "" : RichText.GetText(noteBox.Document);
            saveTimer.Stop();
            ResetUndoStack();
            lastHxUpdated = Store.HxUpdated(currentFile);
            noteBox.IsEnabled = true;
            noteBox.IsReadOnly = placeholder;
            lastSavedSig = placeholder ? "" : CurrentDocSig();
            UpdateLockButton();

            if (dateBtn != null)
            {
                int idx = Store.IndexOfKey(key);
                dateBtn.Content = currentDate.ToString("MM-dd") + (idx > 0 ? " #" + idx : "") + " ▾";
                dateBtn.ToolTip = "当前显示 " + key + "，点击切换日期";
            }
            RenderDateList();
            RenderStickyList();
            if (notify) ShowToast("已切换到 " + key);
            // 打开的是单独加密的速记且尚未解锁：直接自动弹出密码框，不必再点工具栏的 🔒
            if (placeholder) AutoPromptUnlockIfLocked();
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
                bool active = currentTodoId == null && currentStickyId == null && key == currentKey;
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
            var meta = Store.ReadNoteMeta(Store.FilePathFor(cfg, key));
            if (meta.locked && !string.IsNullOrEmpty(meta.cipher))
                if (!VerifyPasswordForDelete("删除加密速记 " + key,
                        "这篇速记已单独加密，请输入密码确认删除", meta.cipher)) return;
            bool wasCurrent = currentTodoId == null && currentStickyId == null && currentKey == key;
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
            foreach (var st in stickies.OrderByDescending(x => x.pinned))
            {
                bool active = currentTodoId == null && currentStickyId == st.id;
                var b = MakeNavItem(st.name, "打开便签：" + st.name, active,
                    (s, e) => OpenSticky(st.id));
                if (st.pinned) b.FontWeight = FontWeights.SemiBold;
                var cm = new ContextMenu
                {
                    Style = (Style)Application.Current.Resources["NoteContextMenu"]
                };
                var pin = new MenuItem { Header = st.pinned ? "取消置顶" : "置顶" };
                pin.Click += (s, e) => ToggleStickyPin(st.id);
                var rn = new MenuItem { Header = "重命名" };
                rn.Click += (s, e) => RenameSticky(st.id);
                var del = new MenuItem { Header = "删除" };
                del.Click += (s, e) => DeleteSticky(st.id);
                cm.Items.Add(pin); cm.Items.Add(rn); cm.Items.Add(del);
                b.ContextMenu = cm;
                stickyList.Children.Add(b);
            }
        }

        /// <summary>置顶 / 取消置顶便签：置顶便签排在列表最前，偏好随整表同步到另一端。</summary>
        private void ToggleStickyPin(string id)
        {
            var st = stickies.FirstOrDefault(x => x.id == id);
            if (st == null) return;
            st.pinned = !st.pinned;
            st.updated = Store.NextUpdated(Store.StickiesUpdated(cfg), st.updated);
            lastStickiesUpdated = Store.SaveStickies(cfg, stickies);
            RenderStickyList();
            if (currentStickyId == id && dateBtn != null)
                dateBtn.FontWeight = st.pinned ? FontWeights.SemiBold : FontWeights.Normal;
        }

        private void DateToggleBtn_Click(object sender, RoutedEventArgs e)
        {
            dateSectionCollapsed = !dateSectionCollapsed;
            dateToggleBtn.Content = dateSectionCollapsed ? "▸" : "▾";
            dateToggleBtn.ToolTip = dateSectionCollapsed ? "展开速记笔记" : "收起速记笔记";
            ApplySectionCollapsedStates();
        }

        private void StickyToggleBtn_Click(object sender, RoutedEventArgs e)
        {
            stickySectionCollapsed = !stickySectionCollapsed;
            stickyToggleBtn.Content = stickySectionCollapsed ? "▸" : "▾";
            stickyToggleBtn.ToolTip = stickySectionCollapsed ? "展开便签笔记" : "收起便签笔记";
            ApplySectionCollapsedStates();
        }

        /// <summary>某个分区当前是否处于收起状态。</summary>
        private bool IsSectionCollapsed(Grid section)
        {
            if (ReferenceEquals(section, dateSection)) return dateSectionCollapsed;
            if (ReferenceEquals(section, stickySection)) return stickySectionCollapsed;
            if (ReferenceEquals(section, todoSection)) return todoSectionCollapsed;
            return false;
        }

        /// <summary>
        /// 按展开 / 收起状态分配三个导航分区的行高：
        /// 展开的分区使用星号行均分剩余高度（全部展开各占 1/3；收起一个其余两个平分；收起两个剩余一个占满），
        /// 收起的分区使用 Auto 行只保留分组标题，三个分组标题始终可见。
        /// </summary>
        private void ApplySectionRowHeights()
        {
            if (listArea == null) return;
            // 若正处于展开 / 收起动画中，先终止动画并按最终状态定位，避免行高被旧动画覆盖
            if (navSectionRowsAnimating)
            {
                navSectionRowsAnimating = false;
                navSectionLayoutAnimVersion++;
                if (navSectionLayoutTimer != null) navSectionLayoutTimer.Stop();
                SetSectionContentByState(dateScroll, dateSectionCollapsed);
                SetSectionContentByState(stickyScroll, stickySectionCollapsed);
                SetSectionContentByState(todoScroll, todoSectionCollapsed);
            }
            for (int i = 0; i < listArea.RowDefinitions.Count; i++)
            {
                bool collapsed = false;
                if (i < listArea.Children.Count && listArea.Children[i] is Grid sec)
                    collapsed = IsSectionCollapsed(sec);
                var row = listArea.RowDefinitions[i];
                row.BeginAnimation(RowDefinition.HeightProperty, null);
                row.Height = collapsed ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
            }
        }

        private ScrollViewer NavScrollForSection(Grid sec)
        {
            if (ReferenceEquals(sec, dateSection)) return dateScroll;
            if (ReferenceEquals(sec, stickySection)) return stickyScroll;
            if (ReferenceEquals(sec, todoSection)) return todoScroll;
            return null;
        }

        private static void SetSectionContentByState(ScrollViewer sv, bool collapsed)
        {
            if (sv == null) return;
            sv.BeginAnimation(FrameworkElement.HeightProperty, null);
            sv.Height = double.NaN;
            sv.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>同步各分区展开 / 收起状态，并用行高动画平滑过渡（其余分区自动平分高度变化）。</summary>
        private void ApplySectionCollapsedStates()
        {
            AnimateSectionLayout();
        }

        private double SectionHeaderHeight(Grid sec)
        {
            if (sec == null) return 0;
            double h = 0;
            if (sec.RowDefinitions.Count >= 2)
                h = sec.RowDefinitions[0].ActualHeight + sec.RowDefinitions[1].ActualHeight;
            if (h <= 0) h = 34;
            return h;
        }

        /// <summary>
        /// 展开 / 收起分区时的平滑高度动画：三个分区行高从当前实际像素高度过渡到目标高度，
        /// 动画结束后再恢复为星号行 / Auto 行，保证窗口缩放仍能正确均分。
        /// </summary>
        private void AnimateSectionLayout()
        {
            if (listArea == null) return;
            navSectionLayoutAnimVersion++;
            int version = navSectionLayoutAnimVersion;
            var rows = listArea.RowDefinitions;
            if (rows.Count < 3 || listArea.Children.Count < 3 || listArea.ActualHeight <= 0)
            {
                FinishSectionLayoutAnimation(version);
                return;
            }
            double[] from = new double[3];
            double sumFrom = 0;
            for (int i = 0; i < 3; i++)
            {
                from[i] = rows[i].ActualHeight;
                sumFrom += from[i];
            }
            // 可用总高度必须取侧栏实际高度：全部分组收起时各行是 Auto，实际行高之和会小于侧栏高度，
            // 此时若用行高之和计算目标高度，展开动画会先算成很小的高度、结束后再跳满，出现卡顿感。
            double total = listArea.ActualHeight;
            if (total <= 0.5) total = sumFrom;
            if (total <= 0.5)
            {
                FinishSectionLayoutAnimation(version);
                return;
            }
            // 展开分区立即显示内容；收起分区在动画期间保留内容做裁切过渡，结束后再隐藏
            for (int i = 0; i < 3; i++)
            {
                var sec = listArea.Children[i] as Grid;
                var sv = NavScrollForSection(sec);
                if (sv == null) continue;
                sv.BeginAnimation(FrameworkElement.HeightProperty, null);
                sv.Height = double.NaN;
                if (!IsSectionCollapsed(sec)) sv.Visibility = Visibility.Visible;
            }
            double sumCollapsed = 0;
            int expandedCount = 0;
            double[] headerH = new double[3];
            for (int i = 0; i < 3; i++)
            {
                var sec = listArea.Children[i] as Grid;
                headerH[i] = SectionHeaderHeight(sec);
                if (sec != null && IsSectionCollapsed(sec)) sumCollapsed += headerH[i];
                else expandedCount++;
            }
            double expandedTarget = expandedCount > 0 ? Math.Max(0, (total - sumCollapsed) / expandedCount) : 0;
            for (int i = 0; i < 3; i++)
            {
                var sec = listArea.Children[i] as Grid;
                bool collapsed = sec != null && IsSectionCollapsed(sec);
                double to = collapsed ? headerH[i] : expandedTarget;
                if (to < 0) to = 0;
                var row = rows[i];
                row.BeginAnimation(RowDefinition.HeightProperty, null);
                row.Height = new GridLength(from[i], GridUnitType.Pixel);
                if (Math.Abs(from[i] - to) < 0.5) continue;
                var anim = new GridLengthAnimation
                {
                    From = new GridLength(from[i], GridUnitType.Pixel),
                    To = new GridLength(to, GridUnitType.Pixel),
                    Duration = TimeSpan.FromMilliseconds(260),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                row.BeginAnimation(RowDefinition.HeightProperty, anim);
            }
            navSectionRowsAnimating = true;
            if (navSectionLayoutTimer == null)
            {
                navSectionLayoutTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(285) };
                navSectionLayoutTimer.Tick += (s, e) =>
                {
                    navSectionLayoutTimer.Stop();
                    FinishSectionLayoutAnimation(navSectionLayoutAnimVersion);
                };
            }
            navSectionLayoutTimer.Stop();
            navSectionLayoutTimer.Start();
        }

        private void FinishSectionLayoutAnimation(int version)
        {
            if (version != navSectionLayoutAnimVersion || listArea == null) return;
            navSectionRowsAnimating = false;
            for (int i = 0; i < listArea.RowDefinitions.Count; i++)
            {
                bool collapsed = false;
                if (i < listArea.Children.Count && listArea.Children[i] is Grid sec)
                    collapsed = IsSectionCollapsed(sec);
                var row = listArea.RowDefinitions[i];
                row.BeginAnimation(RowDefinition.HeightProperty, null);
                row.Height = collapsed ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
            }
            SetSectionContentByState(dateScroll, dateSectionCollapsed);
            SetSectionContentByState(stickyScroll, stickySectionCollapsed);
            SetSectionContentByState(todoScroll, todoSectionCollapsed);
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

        /// <summary>列表在各自分区内部的滚动区滚动，不再固定限高；侧栏剩余高度由三个分区按展开状态均分。</summary>
        private void UpdateDateScrollMaxHeight()
        {
            if (dateScroll != null) dateScroll.MaxHeight = double.PositiveInfinity;
            if (stickyScroll != null) stickyScroll.MaxHeight = double.PositiveInfinity;
            if (todoScroll != null) todoScroll.MaxHeight = double.PositiveInfinity;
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
            if (listArea == null || listArea.Children.Count == 0) return;
            object first = listArea.Children[0];
            if (dateTopDivider != null) dateTopDivider.Visibility = ReferenceEquals(first, dateSection) ? Visibility.Collapsed : Visibility.Visible;
            if (stickyTopDivider != null) stickyTopDivider.Visibility = ReferenceEquals(first, stickySection) ? Visibility.Collapsed : Visibility.Visible;
            if (todoTopDivider != null) todoTopDivider.Visibility = ReferenceEquals(first, todoSection) ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>左侧导航栏最大宽度：不超过设定上限，并给编辑区至少留 260 像素。</summary>
        private double NavMaxAllowedWidth()
        {
            double winW = ActualWidth > 0 ? ActualWidth : Width;
            if (double.IsNaN(winW) || winW <= 0) winW = 520;
            return Math.Max(NavMinWidth, Math.Min(NavMaxWidth, winW - 260));
        }

        private double ClampNavWidth(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) value = NavDefaultWidth;
            return Math.Max(NavMinWidth, Math.Min(NavMaxAllowedWidth(), value));
        }

        /// <summary>启动时恢复上次保存的侧栏宽度。</summary>
        private void InitNavWidth()
        {
            if (cfg != null) navWidth = Store.Settings.NormalizeNavWidth(cfg.nav_width);
            navWidth = ClampNavWidth(navWidth);
            if (navPanel != null)
            {
                navPanel.BeginAnimation(FrameworkElement.WidthProperty, null);
                navPanel.Width = navWidth;
            }
        }

        /// <summary>应用侧栏宽度；persist=true 时写回 settings.json。</summary>
        private void ApplyNavWidth(double value, bool persist)
        {
            if (navPanel == null) return;
            navWidth = ClampNavWidth(value);
            navPanel.BeginAnimation(FrameworkElement.WidthProperty, null);
            navPanel.Width = navWidth;
            if (persist && cfg != null)
            {
                cfg.nav_width = navWidth;
                Store.Save(cfg);
            }
        }

        /// <summary>带动画显示 / 隐藏左侧导航栏；列宽跟随 navPanel.Width 自动变化。</summary>
        private void ToggleNav()
        {
            if (navPanel == null) return;
            double target = navCollapsed ? navWidth : 0;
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

        private void NavToggleBtn_Click(object sender, RoutedEventArgs e)
        {
            if (suppressNavToggle) { suppressNavToggle = false; return; }
            ToggleNav();
        }

        // 侧栏右沿拖动调整宽度：未移动时保留点击收起/展开；拖动超过阈值后接管鼠标实时改宽
        private void NavSplitter_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (navPanel == null || navCollapsed) return;
            navResizeTracking = true;
            navResizeMoved = false;
            navResizeStart = e.GetPosition(this);
            navResizeStartWidth = navPanel.ActualWidth > 0 ? navPanel.ActualWidth : navWidth;
        }

        private void NavSplitter_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (!navResizeTracking || navPanel == null) return;
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                EndNavResize();
                return;
            }
            double dx = e.GetPosition(this).X - navResizeStart.X;
            if (!navResizeMoved && Math.Abs(dx) < 4) return;
            if (!navResizeMoved)
            {
                navResizeMoved = true;
                navSplitter.CaptureMouse();
            }
            ApplyNavWidth(navResizeStartWidth + dx, false);
            e.Handled = true;
        }

        private void NavSplitter_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!navResizeTracking) return;
            bool moved = navResizeMoved;
            EndNavResize();
            if (moved)
            {
                ApplyNavWidth(navWidth, true);
                suppressNavToggle = true;
                Dispatcher.BeginInvoke(new Action(() => { suppressNavToggle = false; }), DispatcherPriority.Input);
                e.Handled = true;
            }
        }

        private void NavSplitter_LostMouseCapture(object sender, MouseEventArgs e)
        {
            if (navResizeTracking && navResizeMoved && e.LeftButton != MouseButtonState.Pressed)
            {
                bool moved = navResizeMoved;
                EndNavResize();
                if (moved) ApplyNavWidth(navWidth, true);
            }
        }

        private void EndNavResize()
        {
            if (!navResizeTracking) return;
            navResizeTracking = false;
            if (navSplitter != null && navSplitter.IsMouseCaptured) navSplitter.ReleaseMouseCapture();
            navResizeMoved = false;
        }

        // ---------- 左侧导航分区（速记笔记 / 便签 / 待办）拖动换位置 ----------
        private Grid NavSectionByKey(string key)
        {
            if (key == "date") return dateSection;
            if (key == "sticky") return stickySection;
            if (key == "todo") return todoSection;
            return null;
        }

        /// <summary>重新排列三个分区的 Grid 行，并同步分隔线与行高。</summary>
        private void ApplySectionOrderList(System.Collections.Generic.List<Grid> ordered)
        {
            if (listArea == null || ordered == null) return;
            for (int i = 0; i < ordered.Count; i++)
            {
                var sec = ordered[i];
                Grid.SetRow(sec, i);
                int idx = listArea.Children.IndexOf(sec);
                if (idx < 0) continue;
                if (idx != i)
                {
                    listArea.Children.RemoveAt(idx);
                    listArea.Children.Insert(i, sec);
                }
            }
            UpdateSectionDivider();
            ApplySectionRowHeights();
        }

        /// <summary>计算分区所在行的槽位顶部位置（忽略正在播放的位移动画，按布局槽位计算）。</summary>
        private double SectionSlotTop(Grid sec)
        {
            if (listArea == null || sec == null) return 0;
            int row = Grid.GetRow(sec);
            double y = 0;
            for (int i = 0; i < row && i < listArea.RowDefinitions.Count; i++)
                y += listArea.RowDefinitions[i].ActualHeight;
            return y;
        }

        /// <summary>取分区的位移动画变换，没有则创建一个。</summary>
        private TranslateTransform EnsureSectionTransform(Grid sec)
        {
            if (sec.RenderTransform is TranslateTransform tt) return tt;
            tt = new TranslateTransform(0, 0);
            sec.RenderTransform = tt;
            return tt;
        }

        /// <summary>
        /// 带 FLIP 动画的分区换位：
        /// - 被拖动分区不参与 FLIP，直接按指针位置设置位移，保持跟手并处于最上层；
        /// - 其他分区记录换位前视觉位置，换序后从旧位置平滑滑到新位置，形成让位动画。
        /// </summary>
        private void ApplySectionOrderAnimated(System.Collections.Generic.List<Grid> ordered, double dragDesiredTop)
        {
            if (listArea == null || ordered == null) return;
            var oldTops = new System.Collections.Generic.Dictionary<Grid, double>();
            foreach (var sec in ordered)
            {
                if (ReferenceEquals(sec, navSectionDragItem)) continue;
                oldTops[sec] = sec.TranslatePoint(new Point(0, 0), listArea).Y;
                // 清除上一次未完成的让位动画，回到布局基准位置后再测新行位置
                if (sec.RenderTransform is TranslateTransform tt)
                {
                    tt.BeginAnimation(TranslateTransform.YProperty, null);
                    tt.Y = 0;
                }
            }
            ApplySectionOrderList(ordered);
            listArea.UpdateLayout();
            // 被拖动分区：换行后补偿新槽位与视觉位置之差，继续跟手
            if (navSectionDragItem != null)
            {
                var dragTt = navSectionDragTransform ?? EnsureSectionTransform(navSectionDragItem);
                navSectionDragTransform = dragTt;
                dragTt.BeginAnimation(TranslateTransform.YProperty, null);
                dragTt.Y = dragDesiredTop - SectionSlotTop(navSectionDragItem);
            }
            // 其余分区：FLIP 从旧位置平滑滑到新位置（让位动画）
            foreach (var sec in ordered)
            {
                if (ReferenceEquals(sec, navSectionDragItem)) continue;
                double newTop = SectionSlotTop(sec);
                double delta = oldTops[sec] - newTop;
                if (Math.Abs(delta) < 0.5) continue;
                var tt = EnsureSectionTransform(sec);
                tt.BeginAnimation(TranslateTransform.YProperty, null);
                tt.Y = delta;
                var anim = new DoubleAnimation(delta, 0, TimeSpan.FromMilliseconds(200))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                tt.BeginAnimation(TranslateTransform.YProperty, anim);
            }
        }

        private void ApplyNavSectionOrder(string order, bool persist)
        {
            string normalized = Store.Settings.NormalizeNavSectionOrder(order);
            navSectionOrder = normalized;
            if (cfg != null) cfg.nav_section_order = normalized;
            if (listArea != null)
            {
                var ordered = new System.Collections.Generic.List<Grid>();
                foreach (string key in normalized.Split(','))
                {
                    var sec = NavSectionByKey(key);
                    if (sec != null && !ordered.Contains(sec)) ordered.Add(sec);
                }
                ApplySectionOrderList(ordered);
            }
            if (persist && cfg != null) Store.Save(cfg);
        }

        private void InitNavSectionOrder()
        {
            string saved = cfg != null ? cfg.nav_section_order : "date,sticky,todo";
            ApplyNavSectionOrder(saved, false);
            ApplySectionCollapsedStates();
        }

        private string CurrentNavSectionOrder()
        {
            if (listArea == null) return navSectionOrder;
            var keys = new System.Collections.Generic.List<string>();
            foreach (object child in listArea.Children)
            {
                if (child is Grid g && g.Tag is string k && (k == "date" || k == "sticky" || k == "todo"))
                    keys.Add(k);
            }
            return Store.Settings.NormalizeNavSectionOrder(string.Join(",", keys));
        }

        private Grid NavSectionHeaderFromSource(object originalSource)
        {
            DependencyObject d = originalSource as DependencyObject;
            while (d != null && !ReferenceEquals(d, listArea))
            {
                if (d is Button) return null; // 标题栏内的收起 / 新建按钮不触发拖动
                if (ReferenceEquals(d, dateHeader)) return dateHeader;
                if (ReferenceEquals(d, stickyHeader)) return stickyHeader;
                if (ReferenceEquals(d, todoHeader)) return todoHeader;
                d = d is Visual || d is System.Windows.Media.Media3D.Visual3D
                    ? VisualTreeHelper.GetParent(d)
                    : LogicalTreeHelper.GetParent(d);
            }
            return null;
        }

        private void NavSections_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            navSectionDragTracking = false;
            navSectionDragMoved = false;
            navSectionDragItem = null;
            navSectionDragTransform = null;
            navSectionDragGrabOffset = 0;
            navSectionDragDesiredTop = 0;
            if (listArea == null) return;
            Grid header = NavSectionHeaderFromSource(e.OriginalSource);
            if (header == null) return;
            var section = header.Parent as Grid;
            if (section == null) return;
            navSectionDragItem = section;
            navSectionDragTracking = true;
            navSectionDragStart = e.GetPosition(listArea);
        }

        private void NavSections_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (!navSectionDragTracking || navSectionDragItem == null || listArea == null) return;
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                EndNavSectionDrag(false);
                return;
            }
            Point pos = e.GetPosition(listArea);
            if (!navSectionDragMoved && Math.Abs(pos.Y - navSectionDragStart.Y) < 4) return;
            if (!navSectionDragMoved)
            {
                navSectionDragMoved = true;
                // 计算鼠标在分区内的抓取偏移，拖动时分区视觉位置跟随指针
                double visualTop = navSectionDragItem.TranslatePoint(new Point(0, 0), listArea).Y;
                navSectionDragGrabOffset = navSectionDragStart.Y - visualTop;
                var tt = EnsureSectionTransform(navSectionDragItem);
                navSectionDragTransform = tt;
                tt.BeginAnimation(TranslateTransform.YProperty, null);
                tt.Y = visualTop - SectionSlotTop(navSectionDragItem);
                navSectionDragItem.Opacity = 0.94;
                Panel.SetZIndex(navSectionDragItem, 50);
                listArea.CaptureMouse();
            }
            ReorderNavSectionDuringDrag(pos.Y);
            e.Handled = true;
        }

        private void ReorderNavSectionDuringDrag(double y)
        {
            if (listArea == null || navSectionDragItem == null) return;
            var sections = new System.Collections.Generic.List<Grid>();
            foreach (object child in listArea.Children)
            {
                if (child is Grid g && g.Tag is string) sections.Add(g);
            }
            // 被拖动分区的目标视觉顶部：跟随鼠标；限制在侧栏范围内
            double maxTop = Math.Max(0, listArea.ActualHeight - navSectionDragItem.ActualHeight);
            double desiredTop = Math.Max(0, Math.Min(maxTop, y - navSectionDragGrabOffset));
            navSectionDragDesiredTop = desiredTop;
            if (navSectionDragTransform != null)
                navSectionDragTransform.Y = desiredTop - SectionSlotTop(navSectionDragItem);
            double center = desiredTop + navSectionDragItem.ActualHeight / 2.0;
            Grid target = null;
            foreach (var sec in sections)
            {
                if (ReferenceEquals(sec, navSectionDragItem)) continue;
                double top = SectionSlotTop(sec);
                double mid = top + sec.ActualHeight / 2.0;
                if (center < mid) { target = sec; break; }
            }
            var ordered = new System.Collections.Generic.List<Grid>();
            foreach (var sec in sections)
                if (!ReferenceEquals(sec, navSectionDragItem)) ordered.Add(sec);
            if (target == null) ordered.Add(navSectionDragItem);
            else ordered.Insert(ordered.IndexOf(target), navSectionDragItem);
            // 顺序未变化时不重排，避免鼠标移动时重复触发动画
            bool same = ordered.Count == sections.Count;
            if (same)
            {
                for (int i = 0; i < ordered.Count; i++)
                    if (!ReferenceEquals(ordered[i], sections[i])) { same = false; break; }
            }
            if (same) return;
            ApplySectionOrderAnimated(ordered, desiredTop);
        }

        private void NavSections_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!navSectionDragTracking) return;
            bool moved = navSectionDragMoved;
            EndNavSectionDrag(moved);
            if (moved) e.Handled = true;
        }

        private void NavSections_LostMouseCapture(object sender, MouseEventArgs e)
        {
            if (navSectionDragTracking && navSectionDragMoved)
                EndNavSectionDrag(true);
        }

        private void EndNavSectionDrag(bool persistOrder)
        {
            var item = navSectionDragItem;
            bool moved = navSectionDragMoved;
            navSectionDragTracking = false;
            navSectionDragMoved = false;
            navSectionDragItem = null;
            navSectionDragTransform = null;
            if (listArea != null && listArea.IsMouseCaptured) listArea.ReleaseMouseCapture();
            if (item != null)
            {
                if (moved)
                {
                    // 松手后让被拖动分区从当前指针位置平滑回落到最终槽位
                    var tt = item.RenderTransform as TranslateTransform;
                    if (tt != null)
                    {
                        tt.BeginAnimation(TranslateTransform.YProperty, null);
                        double from = tt.Y;
                        var anim = new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(240))
                        {
                            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                        };
                        anim.Completed += (s, e) =>
                        {
                            if (navSectionDragItem == null && ReferenceEquals(item.RenderTransform, tt) && Math.Abs(tt.Y) < 0.5)
                            {
                                Panel.SetZIndex(item, 0);
                                item.Opacity = 1.0;
                            }
                        };
                        tt.BeginAnimation(TranslateTransform.YProperty, anim);
                    }
                    else
                    {
                        Panel.SetZIndex(item, 0);
                        item.Opacity = 1.0;
                    }
                }
                else
                {
                    Panel.SetZIndex(item, 0);
                    item.Opacity = 1.0;
                }
            }
            if (persistOrder && moved)
                ApplyNavSectionOrder(CurrentNavSectionOrder(), true);
        }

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
                updated = Store.NextUpdated()
            };
            stickies.Add(st);
            lastStickiesUpdated = Store.SaveStickies(cfg, stickies);
            OpenSticky(st.id);
        }

        private void OpenSticky(string id, bool skipSave = false)
        {
            if (!skipSave) SaveCurrent();
            // 记录离开上一篇（速记或便签）的时刻；超过自动锁定时长后缓存失效，需重新输密码
            MarkCurrentLeft();
            var st = stickies.FirstOrDefault(x => x.id == id);
            if (st == null) return;
            currentTodoId = null;
            SetTodoModeUi(false);
            currentStickyId = id;
            noteLocked = false; noteUnlocked = false; notePassword = null; noteCipher = "";
            loadingFile = true;
            bool placeholder = false;
            if (st.locked && !string.IsNullOrEmpty(st.cipher))
            {
                string cached;
                bool ok = false;
                if (stickyPasswords.TryGetValue(id, out cached))
                {
                    DateTime left;
                    if (stickyLeftAt.TryGetValue(id, out left) && DateTime.Now - left >= TimeSpan.FromMinutes(AutoLockMinutes))
                    {
                        stickyPasswords.Remove(id); stickyLeftAt.Remove(id);
                    }
                    else
                    {
                        stickyLeftAt.Remove(id);
                        try
                        {
                            string decHtml, decText;
                            DnCrypto.DecryptItem(cached, st.cipher, out decHtml, out decText);
                            noteBox.Document = DocumentFromDecrypted(decHtml, decText);
                            ok = true;
                        }
                        catch { stickyPasswords.Remove(id); }
                    }
                }
                if (!ok)
                {
                    ShowLockedDocument("🔒 便签「" + st.name + "」已单独加密，点击工具栏的 🔒 输入密码解锁");
                    placeholder = true;
                }
            }
            else if (string.IsNullOrEmpty(st.html))
            {
                var pd = new FlowDocument();
                RichText.SetPlainText(pd, st.text);
                noteBox.Document = pd;
            }
            else noteBox.Document = RichText.FromHtml(st.html);
            loadingFile = false;
            lastText = placeholder ? "" : RichText.GetText(noteBox.Document);
            saveTimer.Stop();
            ResetUndoStack();
            noteBox.IsReadOnly = placeholder;
            lastSavedSig = placeholder ? "" : CurrentDocSig();
            UpdateLockButton();
            if (dateBtn != null)
            {
                dateBtn.Content = (st.locked && !string.IsNullOrEmpty(st.cipher) ? "🔒 " : "") + st.name;
                dateBtn.FontWeight = st.pinned ? FontWeights.SemiBold : FontWeights.Normal;
            }
            RenderStickyList(); RenderDateList();
            // 点开的是单独加密的便签且尚未解锁：直接自动弹出密码框，不必再点工具栏的 🔒
            if (placeholder) AutoPromptUnlockIfLocked();
        }

        private void RenameSticky(string id)
        {
            var st = stickies.FirstOrDefault(x => x.id == id);
            if (st == null) return;
            var dlg = new InputDialog("重命名便签", "便签名称：", st.name) { Owner = this };
            if (dlg.ShowDialog() != true) return;
            st.name = string.IsNullOrWhiteSpace(dlg.InputText) ? st.name : dlg.InputText.Trim();
            st.updated = Store.NextUpdated(st.updated);
            lastStickiesUpdated = Store.SaveStickies(cfg, stickies);
            RenderStickyList();
            if (currentStickyId == id && dateBtn != null) dateBtn.Content = st.name;
        }

        private void DeleteSticky(string id)
        {
            var st = stickies.FirstOrDefault(x => x.id == id);
            if (st == null) return;
            var confirm = new ConfirmWindow(cfg, "确定删除便签「" + st.name + "」吗？此操作不可撤销。") { Owner = this };
            if (confirm.ShowDialog() != true) return;
            if (st.locked && !string.IsNullOrEmpty(st.cipher))
                if (!VerifyPasswordForDelete("删除加密便签「" + st.name + "」",
                        "该便签已单独加密，请输入密码确认删除", st.cipher)) return;
            stickies.Remove(st);
            lastStickiesUpdated = Store.SaveStickies(cfg, stickies);
            if (currentStickyId == id) OpenToday(true);
            else RenderStickyList();
        }

        // ---------- 待办（独立于速记、便签；提醒依赖程序常驻运行） ----------

        /// <summary>切换主区显示：待办模式隐藏富文本编辑区与格式栏，显示待办面板。</summary>
        private void SetTodoModeUi(bool todoOn)
        {
            if (todoPane == null) return;
            todoPane.Visibility = todoOn ? Visibility.Visible : Visibility.Collapsed;
            if (noteBox != null) noteBox.Visibility = todoOn ? Visibility.Collapsed : Visibility.Visible;
            if (formatBar != null) formatBar.Visibility = todoOn ? Visibility.Collapsed : Visibility.Visible;
        }

        private void EnsureTodoSectionExpanded()
        {
            if (!todoSectionCollapsed || todoScroll == null || todoToggleBtn == null) return;
            todoSectionCollapsed = false;
            todoToggleBtn.Content = "▾";
            todoToggleBtn.ToolTip = "收起 / 展开待办事项";
            ApplySectionCollapsedStates();
        }

        private void TodoToggleBtn_Click(object sender, RoutedEventArgs e)
        {
            todoSectionCollapsed = !todoSectionCollapsed;
            todoToggleBtn.Content = todoSectionCollapsed ? "▸" : "▾";
            todoToggleBtn.ToolTip = todoSectionCollapsed ? "展开待办事项" : "收起待办事项";
            ApplySectionCollapsedStates();
        }

        /// <summary>渲染左侧「待办」分区：每个待办页面一项，显示页名与未完成条数，右键重命名/删除。</summary>
        private void RenderTodoSidebar()
        {
            if (todoList == null) return;
            todoList.Children.Clear();
            foreach (var pg in todoPages)
            {
                string id = pg.id;
                int undone = pg.items.Count(x => !x.done && !string.IsNullOrWhiteSpace(x.text));
                string label = pg.name + (undone > 0 ? "  · " + undone : "");
                var b = MakeNavItem(label, "打开待办：" + pg.name, currentTodoId == id,
                    (s, e) => OpenTodo(id));
                b.ToolTip = "打开待办：" + pg.name + (undone > 0 ? "（剩 " + undone + " 项）" : "（已全部完成）");
                var cm = new ContextMenu
                {
                    Style = (Style)Application.Current.Resources["NoteContextMenu"]
                };
                var rn = new MenuItem { Header = "重命名" };
                rn.Click += (s, e) => RenameTodoPage(id);
                var del = new MenuItem { Header = "删除" };
                del.Click += (s, e) => DeleteTodoPage(id);
                cm.Items.Add(rn); cm.Items.Add(del);
                b.ContextMenu = cm;
                todoList.Children.Add(b);
            }
            if (todoPages.Count == 0)
            {
                var hint = new TextBlock
                {
                    Text = "暂无待办页面，点 ＋ 新建",
                    FontSize = 10.5,
                    Margin = new Thickness(12, 2, 8, 6),
                    TextWrapping = TextWrapping.Wrap
                };
                hint.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
                todoList.Children.Add(hint);
            }
        }

        /// <summary>打开指定待办页面：退出速记/便签模式，显示待办面板。</summary>
        private void OpenTodo(string id, bool skipSave = false)
        {
            if (!skipSave) SaveCurrent();
            MarkCurrentLeft();
            var pg = todoPages.FirstOrDefault(x => x.id == id);
            if (pg == null) return;
            currentTodoId = id;
            currentStickyId = null;
            todoSaveTimer?.Stop();
            EnsureTodoSectionExpanded();
            SetTodoModeUi(true);
            if (dateBtn != null)
            {
                dateBtn.Content = "待办 ▾";
                dateBtn.ToolTip = "当前显示待办「" + pg.name + "」，点击切换日期";
                dateBtn.FontWeight = FontWeights.Normal;
            }
            UpdateLockButton();
            RenderTodoSidebar();
            RenderDateList();
            RenderStickyList();
            RenderTodoPane();
        }

        private void NewTodoBtn_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new InputDialog("新建待办", "待办页面名称：", "未命名待办") { Owner = this };
            if (dlg.ShowDialog() != true) return;
            string name = string.IsNullOrWhiteSpace(dlg.InputText) ? "未命名待办" : dlg.InputText.Trim();
            var pg = new Store.TodoPage
            {
                id = "td_" + Guid.NewGuid().ToString("N").Substring(0, 14),
                name = name,
                items = new List<Store.TodoItem>(),
                updated = Store.NextUpdated()
            };
            todoPages.Add(pg);
            todoDirty = true;
            FlushTodoSave();
            OpenTodo(pg.id);
            if (todoInput != null) todoInput.Focus();
        }

        private void TodoRenameBtn_Click(object sender, RoutedEventArgs e)
        {
            if (currentTodoId != null) RenameTodoPage(currentTodoId);
        }

        private void TodoDeleteBtn_Click(object sender, RoutedEventArgs e)
        {
            if (currentTodoId != null) DeleteTodoPage(currentTodoId);
        }

        private void RenameTodoPage(string id)
        {
            var pg = todoPages.FirstOrDefault(x => x.id == id);
            if (pg == null) return;
            var dlg = new InputDialog("重命名待办", "待办页面名称：", pg.name) { Owner = this };
            if (dlg.ShowDialog() != true) return;
            string name = string.IsNullOrWhiteSpace(dlg.InputText) ? pg.name : dlg.InputText.Trim();
            if (name == pg.name) return;
            pg.name = name;
            TouchTodo(pg, null);
            FlushTodoSave();
            RenderTodoSidebar();
            if (currentTodoId == id) RenderTodoPane();
        }

        private void DeleteTodoPage(string id)
        {
            var pg = todoPages.FirstOrDefault(x => x.id == id);
            if (pg == null) return;
            var confirm = new ConfirmWindow(cfg, "确定删除待办页面「" + pg.name + "」吗？其中的待办也会一并删除，此操作不可撤销。") { Owner = this };
            if (confirm.ShowDialog() != true) return;
            todoPages.Remove(pg);
            todoDeletedIds.Add(pg.id);
            foreach (string k in todoAlerted.Keys.Where(k => k.StartsWith(pg.id + "|")).ToList())
                todoAlerted.Remove(k);
            todoDirty = true;
            FlushTodoSave();
            RenderTodoSidebar();
            if (currentTodoId == id)
            {
                currentTodoId = null;
                todoSaveTimer?.Stop();
                if (todoPages.Count > 0)
                {
                    OpenTodo(todoPages[0].id, true);
                }
                else
                {
                    SetTodoModeUi(false);
                    string key = !string.IsNullOrEmpty(currentKey) ? currentKey : Store.NoteKeyFor(DateTime.Today, 0);
                    OpenNote(key, false, true);
                    RenderTodoSidebar();
                }
            }
        }

        /// <summary>渲染当前打开的待办页面：未完成在上、已完成在下，已完成项实心方框 + 删除线。</summary>
        private void RenderTodoPane()
        {
            if (todoPane == null) return;
            var pg = todoPages.FirstOrDefault(x => x.id == currentTodoId);
            if (pg == null) return;
            todoTitle.Text = pg.name;
            todoTitle.ToolTip = pg.name;
            todoActiveList.Children.Clear();
            todoDoneList.Children.Clear();
            var active = pg.items.Where(x => !x.done).ToList();
            var done = pg.items.Where(x => x.done).OrderByDescending(x => x.doneAt ?? "").ToList();
            foreach (var it in active) todoActiveList.Children.Add(BuildTodoRow(pg, it));
            foreach (var it in done) todoDoneList.Children.Add(BuildTodoRow(pg, it));
            todoActiveCount.Text = active.Count.ToString();
            todoDoneCount.Text = done.Count.ToString();
            todoEmptyHint.Visibility = active.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (pg.items.Count == 0) todoEmptyHint.Text = "还没有待办，写一条吧";
            else if (done.Count > 0) todoEmptyHint.Text = "未完成的都处理完啦";
            else todoEmptyHint.Text = "还没有未完成的待办";
            todoDoneEmptyHint.Visibility = done.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private Border BuildTodoRow(Store.TodoPage pg, Store.TodoItem it)
        {
            bool done = it.done;
            var row = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 9, 8, 9),
                Margin = new Thickness(0, 0, 0, 7)
            };
            row.SetResourceReference(Border.BackgroundProperty, done ? "SoftBg" : "CardBg");
            row.SetResourceReference(Border.BorderBrushProperty, "SoftBorder");

            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // 完成框：未完成空心描边，完成后实心强调色 + 白色对勾
            var cb = new Button
            {
                Style = (Style)Application.Current.Resources["TodoCheckBtn"],
                Content = "✓",
                Tag = done ? "done" : null,
                Foreground = done ? Brushes.White : Brushes.Transparent,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = done ? "标记为未完成" : "标记为完成"
            };
            if (done)
            {
                cb.Background = (Brush)Application.Current.Resources["Accent"];
                cb.BorderBrush = cb.Background;
            }
            cb.Click += (s, e) => ToggleTodoItem(pg, it);
            Grid.SetColumn(cb, 0);
            g.Children.Add(cb);

            var tb = new TextBox
            {
                Text = it.text ?? "",
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Padding = new Thickness(0, 0, 4, 0),
                Margin = new Thickness(10, 0, 8, 0),
                FontSize = 13.5,
                TextWrapping = TextWrapping.Wrap,
                AcceptsReturn = false,
                VerticalAlignment = VerticalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                MinHeight = 22,
                FocusVisualStyle = null,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            tb.SetResourceReference(TextBox.ForegroundProperty, done ? "TextMuted" : "TextPrimary");
            tb.SetResourceReference(TextBox.CaretBrushProperty, "TextPrimary");
            if (done) tb.TextDecorations = TextDecorations.Strikethrough;
            tb.TextChanged += (s, e) =>
            {
                if (it.text == tb.Text) return;
                it.text = tb.Text;
                TouchTodo(pg, it);
            };
            tb.LostFocus += (s, e) =>
            {
                if (string.IsNullOrWhiteSpace(it.text) && string.IsNullOrEmpty(it.remindAt) && !it.done)
                {
                    // 空内容且无提醒的待办在失焦时自动移除，与飞牛端保持一致
                    pg.items.Remove(it);
                    TouchTodo(pg, null);
                    FlushTodoSave();
                    RenderTodoSidebar();
                    RenderTodoPane();
                    return;
                }
                string trimmed = (it.text ?? "").Trim();
                if (trimmed != it.text)
                {
                    it.text = trimmed;
                    tb.Text = trimmed;
                    TouchTodo(pg, it);
                }
                FlushTodoSave();
            };
            tb.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
                {
                    e.Handled = true;
                    FlushTodoSave();
                    if (todoInput != null) todoInput.Focus();
                }
            };
            Grid.SetColumn(tb, 1);
            g.Children.Add(tb);

            // 右侧：提醒胶囊（未完成）/ 完成时间（已完成）
            if (!done)
            {
                string label;
                string tag;
                string tip;
                TodoRemindVisual(it, out label, out tag, out tip);
                var rb = new Button
                {
                    Style = (Style)Application.Current.Resources["TodoPillBtn"],
                    Content = label,
                    Tag = string.IsNullOrEmpty(tag) ? null : tag,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 2, 0),
                    ToolTip = tip
                };
                rb.Click += (s, e) => EditTodoReminder(pg.id, it.id);
                Grid.SetColumn(rb, 2);
                g.Children.Add(rb);
            }
            else
            {
                DateTime doneDt;
                if (!string.IsNullOrWhiteSpace(it.doneAt) &&
                    DateTime.TryParse(it.doneAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out doneDt))
                {
                    var dtb = new TextBlock
                    {
                        Text = doneDt.Year == DateTime.Now.Year ? doneDt.ToString("MM-dd HH:mm") : doneDt.ToString("yyyy-MM-dd"),
                        FontSize = 10.5,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 4, 0),
                        ToolTip = "完成于 " + doneDt.ToString("yyyy-MM-dd HH:mm")
                    };
                    dtb.SetResourceReference(TextBlock.ForegroundProperty, "TextFaint");
                    Grid.SetColumn(dtb, 2);
                    g.Children.Add(dtb);
                }
            }

            var del = new Button
            {
                Style = (Style)Application.Current.Resources["ToolBtn"],
                Content = "✕",
                FontSize = 11,
                Width = 24,
                Height = 24,
                Padding = new Thickness(0),
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "删除这条待办"
            };
            del.SetResourceReference(Control.ForegroundProperty, "TextMuted");
            del.Click += (s, e) => DeleteTodoItem(pg.id, it.id);
            Grid.SetColumn(del, 3);
            g.Children.Add(del);

            row.Child = g;
            return row;
        }

        private void TodoRemindVisual(Store.TodoItem it, out string label, out string tag, out string tip)
        {
            tag = "";
            tip = "点击设置提醒时间";
            if (string.IsNullOrWhiteSpace(it.remindAt))
            {
                label = "⏰ 提醒";
                return;
            }
            DateTime dt;
            if (!TodoReminderDialog.ParseRemind(it.remindAt, out dt))
            {
                label = "⏰ " + it.remindAt;
                tag = "has";
                tip = "提醒时间：" + it.remindAt;
                return;
            }
            string whenFull = dt.ToString("yyyy-MM-dd HH:mm");
            string whenShort = dt.Year == DateTime.Now.Year ? dt.ToString("MM-dd HH:mm") : whenFull;
            if (it.reminded)
            {
                label = "🔔 已提醒";
                tip = "已提醒 · " + whenFull + "（点击修改）";
                return;
            }
            if (dt <= DateTime.Now)
            {
                label = "⏰ 已到点";
                tag = "past";
                tip = "提醒时间 " + whenFull + " 已到点（点击修改）";
                return;
            }
            label = "⏰ " + whenShort;
            tag = "has";
            tip = "提醒时间：" + whenFull + "（点击修改）";
        }

        private void TodoInput_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (todoInputHint == null || todoInput == null) return;
            todoInputHint.Visibility = string.IsNullOrEmpty(todoInput.Text) ? Visibility.Visible : Visibility.Collapsed;
        }

        private void TodoAddBtn_Click(object sender, RoutedEventArgs e)
        {
            AddTodoFromInput();
        }

        private void TodoInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
            {
                e.Handled = true;
                AddTodoFromInput();
            }
        }

        private void AddTodoFromInput()
        {
            if (todoInput == null) return;
            string text = (todoInput.Text ?? "").Trim();
            if (string.IsNullOrEmpty(text)) return;
            var pg = todoPages.FirstOrDefault(x => x.id == currentTodoId);
            if (pg == null) return;
            string now = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
            string stamp = Store.NextUpdated(pg.updated);
            var it = new Store.TodoItem
            {
                id = "ti_" + Guid.NewGuid().ToString("N").Substring(0, 14),
                text = text,
                done = false,
                doneAt = "",
                remindAt = "",
                reminded = false,
                created = now,
                updated = stamp
            };
            pg.items.Add(it);
            pg.updated = stamp;
            todoDirty = true;
            todoInput.Text = "";
            FlushTodoSave();
            RenderTodoSidebar();
            RenderTodoPane();
            todoInput.Focus();
        }

        /// <summary>更新页面/条目时间戳并标记待保存；文本输入使用 800ms 防抖写盘。</summary>
        private void TouchTodo(Store.TodoPage pg, Store.TodoItem it)
        {
            string stamp = it != null
                ? Store.NextUpdated(pg.updated, it.updated ?? "")
                : Store.NextUpdated(pg.updated);
            pg.updated = stamp;
            if (it != null) it.updated = stamp;
            todoDirty = true;
            if (todoSaveTimer != null)
            {
                todoSaveTimer.Stop();
                todoSaveTimer.Start();
            }
        }

        /// <summary>把待办写盘（仅在有改动时写，避免无谓刷新 updated 触发对端重载）。</summary>
        private void FlushTodoSave()
        {
            if (todoSaveTimer != null) todoSaveTimer.Stop();
            if (!todoDirty) return;
            try
            {
                // 写盘前若磁盘被对端改过：先并入对端新增的页面（本地已删除的页面除外），避免整表写回时丢失
                string diskTop = Store.TodosUpdated(cfg);
                if (!string.IsNullOrEmpty(diskTop) && diskTop != lastTodosUpdated)
                {
                    foreach (var dp in Store.LoadTodos(cfg))
                    {
                        if (todoDeletedIds.Contains(dp.id)) continue;
                        if (!todoPages.Any(x => x.id == dp.id)) todoPages.Add(dp);
                    }
                }
            }
            catch { }
            todoDirty = false;
            var before = todoPages.ToList();
            string updated = Store.SaveTodos(cfg, todoPages);
            if (string.IsNullOrEmpty(updated))
            {
                todoDirty = true;
                return;
            }
            lastTodosUpdated = updated;
            todoDeletedIds.Clear();
            // 保存时若某些页面被磁盘上更新的版本替换，重绘以显示最终内容
            if (!todoPages.SequenceEqual(before))
            {
                RenderTodoSidebar();
                if (currentTodoId != null) RenderTodoPane();
            }
        }

        private void ToggleTodoItem(Store.TodoPage pg, Store.TodoItem it)
        {
            it.done = !it.done;
            it.doneAt = it.done ? DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss") : "";
            TouchTodo(pg, it);
            FlushTodoSave();
            RenderTodoSidebar();
            RenderTodoPane();
        }

        private void DeleteTodoItem(string pageId, string itemId)
        {
            var pg = todoPages.FirstOrDefault(x => x.id == pageId);
            if (pg == null) return;
            var it = pg.items.FirstOrDefault(x => x.id == itemId);
            if (it == null) return;
            pg.items.Remove(it);
            foreach (string k in todoAlerted.Keys.Where(k => k.StartsWith(pageId + "|" + itemId + "|")).ToList())
                todoAlerted.Remove(k);
            TouchTodo(pg, null);
            FlushTodoSave();
            RenderTodoSidebar();
            RenderTodoPane();
            ShowToast("已删除待办");
        }

        private void EditTodoReminder(string pageId, string itemId)
        {
            var pg = todoPages.FirstOrDefault(x => x.id == pageId);
            if (pg == null) return;
            var it = pg.items.FirstOrDefault(x => x.id == itemId);
            if (it == null) return;
            var dlg = new TodoReminderDialog(it.text, it.remindAt) { Owner = this };
            if (dlg.ShowDialog() != true) return;
            if (dlg.Cleared)
            {
                if (string.IsNullOrWhiteSpace(it.remindAt) && !it.reminded) return;
                it.remindAt = "";
                it.reminded = false;
                ClearTodoAlerted(pageId, itemId);
                TouchTodo(pg, it);
                FlushTodoSave();
                RenderTodoPane();
                ShowToast("已清除提醒");
                return;
            }
            if (dlg.RemindAt == it.remindAt) return;
            it.remindAt = dlg.RemindAt;
            it.reminded = false;
            ClearTodoAlerted(pageId, itemId);
            TouchTodo(pg, it);
            FlushTodoSave();
            RenderTodoSidebar();
            RenderTodoPane();
            // 设到当前分钟或更早的时间会立即触发提醒
            CheckTodoReminders();
        }

        private void ClearTodoAlerted(string pageId, string itemId)
        {
            string prefix = pageId + "|" + itemId + "|";
            foreach (string k in todoAlerted.Keys.Where(k => k.StartsWith(prefix)).ToList())
                todoAlerted.Remove(k);
        }

        /// <summary>检查到点且未完成、尚未提醒过的待办：标记 reminded 并回写，然后气泡 + 提示音 + 应用内提示。</summary>
        private void CheckTodoReminders()
        {
            if (todoPages == null || todoPages.Count == 0) return;
            DateTime now = DateTime.Now;
            var due = new List<KeyValuePair<Store.TodoPage, Store.TodoItem>>();
            foreach (var pg in todoPages)
            {
                foreach (var it in pg.items)
                {
                    if (it.done || string.IsNullOrWhiteSpace(it.remindAt) || it.reminded) continue;
                    DateTime dt;
                    if (!TodoReminderDialog.ParseRemind(it.remindAt, out dt)) continue;
                    if (dt > now) continue;
                    string key = pg.id + "|" + it.id + "|" + it.remindAt;
                    if (todoAlerted.ContainsKey(key)) continue;
                    todoAlerted[key] = "1";
                    it.reminded = true;
                    TouchTodo(pg, it);
                    due.Add(new KeyValuePair<Store.TodoPage, Store.TodoItem>(pg, it));
                }
            }
            if (due.Count == 0) return;
            FlushTodoSave();
            foreach (var pair in due) NotifyTodo(pair.Key, pair.Value);
            RenderTodoSidebar();
            // 正在待办里打字时不重绘面板，避免抢焦点；状态标签会在下次操作/切换时刷新
            if (currentTodoId != null && !todoPane.IsKeyboardFocusWithin) RenderTodoPane();
        }

        private void NotifyTodo(Store.TodoPage pg, Store.TodoItem it)
        {
            string title = "待办提醒 · " + pg.name;
            string msg = string.IsNullOrWhiteSpace(it.text) ? "你有一条待办到时间了" : it.text.Trim();
            try
            {
                if (trayIcon != null)
                {
                    trayIcon.Visible = true;
                    trayIcon.BalloonTipTitle = title;
                    trayIcon.BalloonTipText = msg;
                    trayIcon.BalloonTipIcon = System.Windows.Forms.ToolTipIcon.Info;
                    trayIcon.ShowBalloonTip(8000);
                }
            }
            catch { }
            try { System.Media.SystemSounds.Exclamation.Play(); } catch { }
            ShowToast("⏰ " + title + "：" + msg);
        }

        /// <summary>当前文档内容签名（加密态 + 富文本 HTML + 纯文本）：未变化时自动保存直接跳过。</summary>
        private string CurrentDocSig()
        {
            if (noteBox == null || noteBox.Document == null) return "";
            bool locked;
            if (currentStickyId != null)
            {
                var st = stickies.FirstOrDefault(x => x.id == currentStickyId);
                locked = st != null && st.locked;
            }
            else locked = noteLocked;
            return (locked ? "L:" : "P:") + RichText.ToHtml(noteBox.Document) + "\u0001" + RichText.GetText(noteBox.Document);
        }

        /// <summary>自动保存：内容与上次加载/保存的一致时不写盘、不刷新 updated，避免触发另一端无谓重载。</summary>
        private void SaveCurrent()
        {
            saveTimer.Stop();
            if (currentTodoId != null)
            {
                FlushTodoSave();
                return;
            }
            if (loadingFile || noteBox.Document == null) return;
            if (currentStickyId != null)
            {
                // 便签模式：把编辑区内容写回对应便签
                var st = stickies.FirstOrDefault(x => x.id == currentStickyId);
                if (st == null) return;
                string stickySig = CurrentDocSig();
                if (stickySig == lastSavedSig) return;
                if (st.locked && !string.IsNullOrEmpty(st.cipher))
                {
                    string pwd;
                    if (!stickyPasswords.TryGetValue(st.id, out pwd)) return; // 未解锁不覆盖密文
                    st.cipher = DnCrypto.EncryptItem(pwd, RichText.ToHtml(noteBox.Document), RichText.GetText(noteBox.Document));
                    st.html = ""; st.text = "";
                }
                else
                {
                    st.html = RichText.ToHtml(noteBox.Document);
                    st.text = RichText.GetText(noteBox.Document);
                }
                st.updated = Store.NextUpdated(st.updated);
                lastStickiesUpdated = Store.SaveStickies(cfg, stickies);
                lastSavedSig = stickySig;
                return;
            }
            if (currentFile == null) return;
            string noteSig = CurrentDocSig();
            if (noteSig == lastSavedSig) return;
            if (noteLocked)
            {
                if (!noteUnlocked || string.IsNullOrEmpty(notePassword)) return;
                string cipher = DnCrypto.EncryptItem(notePassword,
                    RichText.ToHtml(noteBox.Document), RichText.GetText(noteBox.Document));
                noteCipher = cipher;
                Store.SaveLockedDocument(currentFile, cipher);
                if (!string.IsNullOrEmpty(Store.LastWriteError)) { NotifyWriteBlocked(); return; }
                lastHxUpdated = Store.HxUpdated(currentFile);
                lastSavedSig = noteSig;
                return;
            }
            Store.SaveDocument(currentFile, noteBox.Document);
            // 写入被拦截（如 Windows Defender 受控文件夹访问）时明确提示，不再静默丢内容
            if (!string.IsNullOrEmpty(Store.LastWriteError)) { NotifyWriteBlocked(); return; }
            Store.SaveCaret(cfg, currentKey, RichText.GetOffset(noteBox.Document, noteBox.CaretPosition));
            // 记录自己刚写入的时间戳，避免被下面的轮询误判为"对端改动"。
            lastHxUpdated = Store.HxUpdated(currentFile);
            lastSavedSig = noteSig;
        }

        /// <summary>
        /// 自动同步：检测共享目录里 .hx 的 updated 是否被飞牛端改过。
        /// 只在本地没有待保存内容、不在输入法合成、不在重载中时才整篇重载，避免打断输入。
        /// </summary>
        private void CheckRemoteChange()
        {
            try
            {
                // 提醒检查不受输入/保存状态影响：到点即提醒一次
                CheckTodoReminders();
                if (loadingFile || applyingRemote || imeComposing || saveTimer.IsEnabled) return;

                // 飞牛端新建 yyyy-MM-dd-N 后，侧栏列表自动刷新（便签模式下也刷新）
                if (KeysSignature() != lastKeysSignature)
                {
                    RenderDateList();
                    if (searchBox != null && !string.IsNullOrWhiteSpace(searchBox.Text))
                        RenderSearchResults(searchBox.Text);
                }

                // 待办同步：无论当前在速记、便签还是待办模式，都轮询 todos.hx 的 updated
                string tUpdated = Store.TodosUpdated(cfg);
                if (!string.IsNullOrEmpty(tUpdated) && tUpdated != lastTodosUpdated &&
                    !todoDirty && !(todoSaveTimer != null && todoSaveTimer.IsEnabled))
                {
                    todoPages = Store.LoadTodos(cfg);
                    lastTodosUpdated = tUpdated;
                    if (currentTodoId != null && todoPages.All(x => x.id != currentTodoId))
                    {
                        // 当前待办页被对端删除：切到第一页，没有页面则回到速记
                        if (todoPages.Count > 0) OpenTodo(todoPages[0].id, true);
                        else
                        {
                            currentTodoId = null;
                            SetTodoModeUi(false);
                            if (!string.IsNullOrEmpty(currentKey)) OpenNote(currentKey, false, true);
                            else OpenToday(false);
                        }
                    }
                    else
                    {
                        RenderTodoSidebar();
                        // 正在待办里输入文字时不重绘面板，避免打断输入和丢焦点
                        if (currentTodoId != null && !todoPane.IsKeyboardFocusWithin) RenderTodoPane();
                    }
                }
                if (currentTodoId != null) return;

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
                        bool placeholder = false;
                        if (cur.locked && !string.IsNullOrEmpty(cur.cipher))
                        {
                            string pwd;
                            bool ok = false;
                            if (stickyPasswords.TryGetValue(cur.id, out pwd))
                            {
                                try
                                {
                                    string dh, dt;
                                    DnCrypto.DecryptItem(pwd, cur.cipher, out dh, out dt);
                                    noteBox.Document = DocumentFromDecrypted(dh, dt);
                                    ok = true;
                                }
                                catch { stickyPasswords.Remove(cur.id); }
                            }
                            if (!ok)
                            {
                                ShowLockedDocument("🔒 便签「" + cur.name + "」已单独加密，点击工具栏的 🔒 输入密码解锁");
                                placeholder = true;
                            }
                        }
                        else if (string.IsNullOrEmpty(cur.html))
                        {
                            var pd = new FlowDocument();
                            RichText.SetPlainText(pd, cur.text);
                            noteBox.Document = pd;
                        }
                        else noteBox.Document = RichText.FromHtml(cur.html);
                        noteBox.IsReadOnly = placeholder;
                        if (!placeholder)
                            noteBox.CaretPosition = RichText.GetPosition(noteBox.Document, Math.Min(sCaret, RichText.GetText(noteBox.Document).Length));
                        loadingFile = false; applyingRemote = false;
                        lastText = placeholder ? "" : RichText.GetText(noteBox.Document);
                        lastSavedSig = placeholder ? "" : CurrentDocSig();
                        ResetUndoStack();
                        UpdateLockButton();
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
                var rmeta = Store.ReadNoteMeta(currentFile);
                bool rPlaceholder = false;
                if (rmeta.locked)
                {
                    noteLocked = true; noteUnlocked = false; notePassword = null; noteCipher = rmeta.cipher;
                    string pwd;
                    if (notePasswords.TryGetValue(currentKey, out pwd))
                    {
                        try
                        {
                            string dh, dt;
                            DnCrypto.DecryptItem(pwd, rmeta.cipher, out dh, out dt);
                            noteBox.Document = DocumentFromDecrypted(dh, dt);
                            noteUnlocked = true; notePassword = pwd;
                            noteBox.CaretPosition = RichText.GetPosition(noteBox.Document, Math.Min(caret, RichText.GetText(noteBox.Document).Length));
                        }
                        catch { notePasswords.Remove(currentKey); }
                    }
                    if (!noteUnlocked)
                    {
                        ShowLockedDocument("🔒 这篇速记已单独加密，点击工具栏的 🔒 输入密码解锁");
                        rPlaceholder = true;
                    }
                }
                else
                {
                    noteLocked = false; noteUnlocked = false; notePassword = null; noteCipher = "";
                    notePasswords.Remove(currentKey);
                    noteBox.Document = Store.LoadDocument(currentFile);
                    noteBox.CaretPosition = RichText.GetPosition(noteBox.Document, caret);
                }
                noteBox.IsReadOnly = rPlaceholder;
                loadingFile = false;
                applyingRemote = false;
                lastText = rPlaceholder ? "" : RichText.GetText(noteBox.Document);
                lastSavedSig = rPlaceholder ? "" : CurrentDocSig();
                ResetUndoStack();
                lastHxUpdated = remote;
                UpdateLockButton();
                if (!rPlaceholder) ShowToast("已同步飞牛端的修改");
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
                cfg.nav_width = navWidth;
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
            if (appLockActive) lockPinBox.Focus();
            else noteBox.Focus();
            Topmost = pinned;
        }

        private void MainWindow_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateDateScrollMaxHeight();
            // 窗口变窄时自动收窄侧栏，保证编辑区仍有可用宽度
            if (!navCollapsed && navPanel != null && navWidth > NavMaxAllowedWidth())
                ApplyNavWidth(navWidth, false);
        }

        private void MainWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            SaveWindowBounds();
            SaveCurrent();
            todoSaveTimer?.Stop();
            dayTimer?.Stop();
            linkTimer?.Stop();
            syncTimer?.Stop();
            autoLockTimer?.Stop();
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

        /// <summary>离开速记/便签后自动重新锁定的分钟数（设置项 autolock_minutes，最小 1，默认 5）。</summary>
        private int AutoLockMinutes
        {
            get { return Store.Settings.NormalizeAutoLock(cfg != null ? cfg.autolock_minutes : 5); }
        }

        /// <summary>记录当前打开的已解锁项「离开时刻」，并清理已超时的口令缓存。</summary>
        private void MarkCurrentLeft()
        {
            DateTime now = DateTime.Now;
            if (currentStickyId != null)
            {
                if (stickyPasswords.ContainsKey(currentStickyId) && !stickyLeftAt.ContainsKey(currentStickyId))
                    stickyLeftAt[currentStickyId] = now;
            }
            else if (!string.IsNullOrEmpty(currentKey))
            {
                if (notePasswords.ContainsKey(currentKey) && !noteLeftAt.ContainsKey(currentKey))
                    noteLeftAt[currentKey] = now;
            }
            PruneExpiredPasswords(now);
        }

        /// <summary>清除离开已超过自动锁定时长的口令缓存。</summary>
        private void PruneExpiredPasswords(DateTime now)
        {
            TimeSpan ttl = TimeSpan.FromMinutes(AutoLockMinutes);
            foreach (var k in stickyLeftAt.Where(kv => now - kv.Value >= ttl).Select(kv => kv.Key).ToList())
            {
                stickyLeftAt.Remove(k);
                stickyPasswords.Remove(k);
            }
            foreach (var k in noteLeftAt.Where(kv => now - kv.Value >= ttl).Select(kv => kv.Key).ToList())
            {
                noteLeftAt.Remove(k);
                notePasswords.Remove(k);
            }
        }

        /// <summary>让当前加密项立即回到锁定占位（清除它的口令缓存，不动其它项）。</summary>
        private void RelockCurrentItem(bool saveFirst)
        {
            if (saveFirst) SaveCurrent();
            saveTimer.Stop();
            if (currentStickyId != null)
            {
                stickyPasswords.Remove(currentStickyId);
                stickyLeftAt.Remove(currentStickyId);
                var st = stickies.FirstOrDefault(x => x.id == currentStickyId);
                if (st != null && st.locked && !string.IsNullOrEmpty(st.cipher))
                {
                    loadingFile = true;
                    ShowLockedDocument("🔒 便签「" + st.name + "」已单独加密，点击工具栏的 🔒 输入密码解锁");
                    loadingFile = false;
                    noteBox.IsReadOnly = true;
                    lastText = "";
                    ResetUndoStack();
                }
                UpdateLockButton();
                return;
            }
            if (!string.IsNullOrEmpty(currentKey) && !string.IsNullOrEmpty(currentFile))
            {
                notePasswords.Remove(currentKey);
                noteLeftAt.Remove(currentKey);
                var meta = Store.ReadNoteMeta(currentFile);
                if (meta.locked)
                {
                    noteLocked = true; noteUnlocked = false; notePassword = null; noteCipher = meta.cipher;
                    loadingFile = true;
                    ShowLockedDocument("🔒 这篇速记已单独加密，点击工具栏的 🔒 输入密码解锁");
                    loadingFile = false;
                    noteBox.IsReadOnly = true;
                    lastText = "";
                    ResetUndoStack();
                }
                UpdateLockButton();
            }
        }

        /// <summary>自动锁定定时器：清理超时缓存；窗口处于托盘/最小化时，把已超时的当前加密项切回锁定占位。</summary>
        private void AutoLockTick()
        {
            DateTime now = DateTime.Now;
            PruneExpiredPasswords(now);
            if (IsVisible && WindowState != WindowState.Minimized) return;
            if (currentStickyId != null)
            {
                var st = stickies.FirstOrDefault(x => x.id == currentStickyId);
                if (st != null && st.locked && !string.IsNullOrEmpty(st.cipher) && !stickyPasswords.ContainsKey(st.id))
                    RelockCurrentItem(false);
            }
            else if (noteLocked && noteUnlocked && !string.IsNullOrEmpty(currentKey) && !notePasswords.ContainsKey(currentKey))
            {
                RelockCurrentItem(false);
            }
        }

        /// <summary>窗口从托盘/最小化恢复时：如果离开已超过自动锁定时长则回到锁定占位，否则仍处于宽限期免密。</summary>
        private void CheckExpiredOnReturn()
        {
            DateTime now = DateTime.Now;
            TimeSpan ttl = TimeSpan.FromMinutes(AutoLockMinutes);
            PruneExpiredPasswords(now);
            if (currentStickyId != null)
            {
                var st = stickies.FirstOrDefault(x => x.id == currentStickyId);
                if (st != null && st.locked && !string.IsNullOrEmpty(st.cipher))
                {
                    DateTime left;
                    if (!stickyPasswords.ContainsKey(st.id) ||
                        (stickyLeftAt.TryGetValue(st.id, out left) && now - left >= ttl))
                        RelockCurrentItem(false);
                    else
                        stickyLeftAt.Remove(st.id); // 回到该便签，视为活动状态
                }
                return;
            }
            if (noteLocked && !string.IsNullOrEmpty(currentKey))
            {
                DateTime left;
                if (!noteUnlocked || !notePasswords.ContainsKey(currentKey) ||
                    (noteLeftAt.TryGetValue(currentKey, out left) && now - left >= ttl))
                {
                    if (noteUnlocked) RelockCurrentItem(false);
                }
                else noteLeftAt.Remove(currentKey);
            }
        }

        private void HideToTray()
        {
            SaveCurrent();
            MarkCurrentLeft(); // 隐藏到托盘算离开：超过自动锁定时长后需重新输密码
            if (trayIcon != null) trayIcon.Visible = true;
            Hide();
        }

        public void RestoreFromTray()
        {
            Dispatcher.Invoke(new Action(() =>
            {
                // 从托盘恢复：离开未超过「自动锁定」时长则保持已解锁，超时则已切回锁定占位需重新输密码
                CheckExpiredOnReturn();
                if (trayIcon != null) trayIcon.Visible = false;
                Show();
                WindowState = WindowState.Normal;
                Topmost = pinned;
                Activate();
                if (AppLockEnabled()) ShowAppLockCover();
                else if (currentTodoId != null) todoInput.Focus();
                else noteBox.Focus();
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
            if (appLockLogo != null)
            {
                try
                {
                    string logoName = Theme.IsDark(cfg) ? "app_logo_dark.png" : "app_logo.png";
                    appLockLogo.Source = new BitmapImage(new Uri("pack://application:,,,/" + logoName));
                }
                catch { }
            }
            // 主题切换后待办里的静态画刷（实心方框等）按新主题重绘
            if (todoList != null && todoPages != null) RenderTodoSidebar();
            if (currentTodoId != null && todoPane != null) RenderTodoPane();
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

        /// <summary>取段落内纯文本第 chars 个字符处的 TextPointer（用于回车拆分后把光标放到新行编号之后）。</summary>
        private static TextPointer CaretAtParagraphTextLength(Paragraph p, int chars)
        {
            if (p == null) return null;
            if (chars <= 0) return p.ContentStart;
            int seen = 0;
            foreach (Inline inl in p.Inlines)
            {
                if (inl is Run r)
                {
                    string t = r.Text ?? "";
                    if (seen + t.Length >= chars)
                    {
                        TextPointer tp = r.ContentStart.GetPositionAtOffset(chars - seen);
                        return tp ?? r.ContentEnd;
                    }
                    seen += t.Length;
                }
                else
                {
                    return inl.ContentStart;
                }
            }
            return p.ContentEnd;
        }

        private void NoteBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // IME 正在处理的按键（拼音、确认候选词）一律放行，绝不拦截或改写文本，
            // 否则会破坏 IME 内部状态导致闪退。
            if (e.Key == Key.ImeProcessed) return;
            // 键盘操作（输入/方向/回车等）视为放弃按格选区，避免合并时误用旧选区
            if (_cellSelCells.Count > 1)
            {
                var k = e.Key == Key.System ? e.SystemKey : e.Key;
                bool modOnly = k == Key.LeftShift || k == Key.RightShift || k == Key.LeftCtrl || k == Key.RightCtrl
                            || k == Key.LeftAlt || k == Key.RightAlt || k == Key.LWin || k == Key.RWin;
                if (!modOnly) ClearCellSelection();
            }

            // 斜杠快捷菜单打开时优先处理导航 / 确认 / 取消
            if (slashOpen)
            {
                if (e.Key == Key.Down || e.Key == Key.Up)
                {
                    e.Handled = true;
                    EnsureSlashButtons();
                    if (slashButtons.Count > 0)
                    {
                        slashIndex = (slashIndex + (e.Key == Key.Down ? 1 : slashButtons.Count - 1)) % slashButtons.Count;
                        UpdateSlashSelection();
                    }
                    return;
                }
                if (e.Key == Key.Enter || e.Key == Key.Tab)
                {
                    e.Handled = true;
                    EnsureSlashButtons();
                    if (slashIndex >= 0 && slashIndex < slashButtons.Count)
                        ExecuteSlashCommand(slashButtons[slashIndex].CommandParameter as string);
                    return;
                }
                if (e.Key == Key.Escape) { e.Handled = true; CloseSlashPopup(); return; }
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
                // 合成的 ↑/↓ 是输入法在选候选词，放行交还输入法。
                // 真正的首行↑/末行↓跳转由 NoteBox_KeyUp 兜底处理（IME 状态下 PreviewKeyDown 收到的是 ImeProcessed）。
                if (imeComposing || e.Handled) return;
                // 光标在表格内：上下键交给 WPF 在单元格与行之间导航
                if (TableOps.FindTableCell(noteBox.CaretPosition) != null) return;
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

            // 表格内回车：交还 WPF 在单元格内新建段落，不参与自动编号
            if (TableOps.FindTableCell(noteBox.CaretPosition) != null) return;

            // 标题 / 分割线回车：后面新建普通段落，光标移到新段
            if (RichText.IsDivider(para) || RichText.IsHeading(para, out _))
            {
                Paragraph nextPlain;
                if (RichText.IsDivider(para))
                {
                    nextPlain = RichText.InsertParagraphAfter(noteBox.Document, para, "");
                    noteBox.CaretPosition = nextPlain.ContentStart;
                }
                else
                {
                    string hAfter = new TextRange(noteBox.CaretPosition, para.ContentEnd).Text;
                    if (!string.IsNullOrEmpty(hAfter)) new TextRange(noteBox.CaretPosition, para.ContentEnd).Text = "";
                    nextPlain = RichText.InsertParagraphAfter(noteBox.Document, para, "");
                    if (!string.IsNullOrEmpty(hAfter)) new TextRange(nextPlain.ContentStart, nextPlain.ContentEnd).Text = hAfter;
                    noteBox.CaretPosition = nextPlain.ContentStart;
                }
                e.Handled = true;
                return;
            }

            string lineText = new TextRange(para.ContentStart, para.ContentEnd).Text;

            // 无序列表（· ）：回车自动续圆点；空圆点行再回车退出列表。
            // 飞牛端写入的圆点行间隔可能是不换行空格(&nbsp;)，老数据也可能没有间隔空格，前缀长度都要兼容。
            int bpLen = 0;
            if (lineText.StartsWith("·"))
                bpLen = (lineText.Length > 1 && (lineText[1] == ' ' || lineText[1] == '\u00a0')) ? 2 : 1;
            if (bpLen > 0)
            {
                string beforeCaret = new TextRange(para.ContentStart, noteBox.CaretPosition).Text;
                string afterCaret = new TextRange(noteBox.CaretPosition, para.ContentEnd).Text;
                string bulletRest = lineText.Substring(bpLen);
                if (string.IsNullOrWhiteSpace(bulletRest))
                {
                    RichText.ReplaceLeading(para, bpLen, "");
                    noteBox.CaretPosition = para.ContentStart;
                }
                else
                {
                    if (!string.IsNullOrEmpty(beforeCaret) && beforeCaret.Length < bpLen)
                    {
                        noteBox.CaretPosition = CaretAtParagraphTextLength(para, bpLen);
                        afterCaret = new TextRange(noteBox.CaretPosition, para.ContentEnd).Text;
                    }
                    if (!string.IsNullOrEmpty(afterCaret)) new TextRange(noteBox.CaretPosition, para.ContentEnd).Text = "";
                    Paragraph nextBullet = RichText.InsertParagraphAfter(noteBox.Document, para, "· " + afterCaret);
                    noteBox.CaretPosition = CaretAtParagraphTextLength(nextBullet, 2);
                }
                e.Handled = true;
                return;
            }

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
                // 光标在编号行最前面（Home/行首）时：在上方新增一个空白行（无编号），原行不动。
                // 这样「1.甲 / 2.乙」在「1.甲」行首回车 → 「（空行）/ 1.甲 / 2.乙」，光标停在新空白行。
                // 否则（行中/行尾回车）维持原行为：在下方插入新行。
                // 注意：Paragraph.ContentStart 指向段落元素起点而非首个可编辑插入点（偏移差 1），
                // 不能用 CaretPosition.CompareTo(para.ContentStart) 判断行首——行首时光标也会被判成 false，
                // 从而走「行中拆分」分支产生 "2.1.原文本"。改为判断光标前是否没有文本。
                string textBeforeCaret = new TextRange(para.ContentStart, noteBox.CaretPosition).Text;
                bool atLineStart = string.IsNullOrEmpty(textBeforeCaret);
                if (atLineStart)
                {
                    // 在编号行最前面（编号之前）回车：在本行上方新增一个空白行（不带编号），
                    // 本行内容与编号保持不变（与飞牛端一致）。
                    Paragraph prev = RichText.InsertParagraphBefore(noteBox.Document, para, "");
                    ApplyRenumberAll();
                    noteBox.CaretPosition = CaretAtParagraphTextLength(prev, 0);
                }
                else
                {
                    // 行中/行尾回车：光标后的文字必须移到新行（而不是留在原行、只在下面加空编号行）。
                    // 例：「1.|文字」→ 原行保留「1. 」，新行「2. 文字」，光标停在新行编号之后。
                    string afterCaret = new TextRange(noteBox.CaretPosition, para.ContentEnd).Text;
                    Paragraph next;
                    if (!string.IsNullOrEmpty(afterCaret))
                    {
                        new TextRange(noteBox.CaretPosition, para.ContentEnd).Text = "";
                        next = RichText.InsertParagraphAfter(noteBox.Document, para, prefix + afterCaret);
                    }
                    else
                    {
                        next = RichText.InsertParagraphAfter(noteBox.Document, para, prefix);
                    }
                    // 在列表中间回车插入新行后，后续同规则编号要自动顺延（1,2,3 → 1,2,新,3,4）。
                    // TextChanged 只在删除时重排，插入时不重排，故这里显式调用一次，与 Web 端 RenumberAll 行为一致。
                    ApplyRenumberAll();
                    string newLineText = new TextRange(next.ContentStart, next.ContentEnd).Text;
                    int newPrefixLen = AutoNumber.LeadingNumberLength(newLineText, cfg.number_rules);
                    noteBox.CaretPosition = CaretAtParagraphTextLength(next, Math.Min(newPrefixLen, newLineText.Length));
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
            if (TableOps.FindTableCell(noteBox.CaretPosition) != null) return;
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
            if (slashMutating) return;
            // 斜杠菜单打开后若内容不再是单独的 "/"（用户继续输入/删掉斜杠），自动收起
            if (slashOpen && (slashPara == null || new TextRange(slashPara.ContentStart, slashPara.ContentEnd).Text != "/"))
                CloseSlashPopup();
            // 输入法/软键盘路径下 PreviewTextInput 可能拿不到斜杠，文本变化后兜底识别
            if (!slashOpen && !imeComposing && !suppressSync && TableOps.FindTableCell(noteBox.CaretPosition) == null)
            {
                Paragraph cp = noteBox.CaretPosition.Paragraph;
                if (cp != null)
                {
                    string pt = new TextRange(cp.ContentStart, cp.ContentEnd).Text ?? "";
                    pt = pt.Replace("\r", "").Replace("\n", "").Replace("\u200b", "").Replace("\ufeff", "");
                    if (pt == "/" || pt == "／") TryOpenSlashMenu(true);
                }
            }
            string now = RichText.GetText(noteBox.Document);

            if (imeComposing)
            {
                lastText = now;
                saveTimer.Stop();
                saveTimer.Start();
                return;
            }

            if (!suppressSync && now.Length < lastText.Length && TableOps.FindTableCell(noteBox.CaretPosition) == null)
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

        // ---------- 单独加密（速记 / 便签）与应用锁 ----------
        private FlowDocument DocumentFromDecrypted(string html, string text)
        {
            if (!string.IsNullOrEmpty(html))
            {
                try
                {
                    var d = RichText.FromHtml(html);
                    if (d != null && d.Blocks.Count > 0) return d;
                }
                catch { }
            }
            var pd = new FlowDocument();
            RichText.SetPlainText(pd, text ?? "");
            return pd;
        }

        private void ShowLockedDocument(string message)
        {
            var d = new FlowDocument();
            d.Blocks.Add(new Paragraph(new Run(message)) { Foreground = (Brush)FindResource("TextMuted"), FontSize = 13 });
            noteBox.Document = d;
            lastSavedSig = "";
        }

        private void UpdateLockButton()
        {
            if (lockItemBtn == null) return;
            if (currentTodoId != null)
            {
                lockItemBtn.Content = "🔒";
                lockItemBtn.ToolTip = "待办页面不支持单独加密";
                return;
            }
            bool locked = false, unlocked = false, sticky = false;
            if (currentStickyId != null)
            {
                sticky = true;
                var st = stickies.FirstOrDefault(x => x.id == currentStickyId);
                if (st != null)
                {
                    locked = st.locked && !string.IsNullOrEmpty(st.cipher);
                    unlocked = locked && stickyPasswords.ContainsKey(st.id);
                }
            }
            else
            {
                locked = noteLocked;
                unlocked = noteLocked && noteUnlocked;
            }
            lockItemBtn.Content = unlocked ? "🔓" : "🔒";
            string desc = !locked ? "给当前速记 / 便签单独加密" : (unlocked ? "取消加密（移除密码保护）" : "输入密码解锁");
            lockItemBtn.ToolTip = (sticky ? "便签：" : "速记：") + desc;
        }

        /// <summary>删除加密速记 / 便签前重新验证密码（不复用已解锁的口令缓存，防止他人误删）。</summary>
        private bool VerifyPasswordForDelete(string title, string label, string cipher)
        {
            if (string.IsNullOrEmpty(cipher)) return true;
            while (true)
            {
                string pwd = PromptPassword(title, label);
                if (pwd == null) return false;
                try
                {
                    string dh, dt;
                    DnCrypto.DecryptItem(pwd, cipher, out dh, out dt);
                    return true;
                }
                catch { ShowToast("密码错误，请重试"); }
            }
        }

        private string PromptPassword(string title, string label)
        {
            var dlg = new InputDialog(title, label, "", true) { Owner = this };
            return dlg.ShowDialog() == true ? dlg.InputText : null;
        }

        private string AskNewPassword(string title)
        {
            while (true)
            {
                string p1 = PromptPassword(title, "请输入密码（至少 4 位）");
                if (p1 == null) return null;
                if (p1.Length < 4) { ShowToast("密码至少需要 4 位"); continue; }
                string p2 = PromptPassword(title, "请再次输入密码确认");
                if (p2 == null) return null;
                if (p1 != p2) { ShowToast("两次输入的密码不一致"); continue; }
                return p1;
            }
        }

        /// <summary>
        /// 打开单独加密的速记/便签时自动弹出密码框（仅窗口已显示、未被应用锁遮挡、且当前项确实处于未解锁状态时）。
        /// 用户取消输入则保持锁定占位，仍可再点工具栏的 🔒 解锁。
        /// </summary>
        private void AutoPromptUnlockIfLocked()
        {
            if (autoUnlockPrompting || !IsVisible || appLockActive) return;
            if (currentStickyId != null)
            {
                var st = stickies.FirstOrDefault(x => x.id == currentStickyId);
                if (st == null || !st.locked || string.IsNullOrEmpty(st.cipher)) return;
                if (stickyPasswords.ContainsKey(st.id)) return;
                autoUnlockPrompting = true;
                try { UnlockStickyWithDialog(st); }
                finally { autoUnlockPrompting = false; }
                return;
            }
            if (noteLocked && !noteUnlocked && !string.IsNullOrEmpty(noteCipher))
            {
                autoUnlockPrompting = true;
                try { UnlockCurrentNote(); }
                finally { autoUnlockPrompting = false; }
            }
        }

        private void UnlockCurrentNote()
        {
            while (true)
            {
                string pwd = PromptPassword("解锁速记 " + currentKey, "这篇速记已单独加密，请输入密码解锁");
                if (pwd == null) return;
                try
                {
                    string dh, dt;
                    DnCrypto.DecryptItem(pwd, noteCipher, out dh, out dt);
                    loadingFile = true;
                    noteBox.Document = DocumentFromDecrypted(dh, dt);
                    loadingFile = false;
                    noteUnlocked = true; notePassword = pwd;
                    notePasswords[currentKey] = pwd;
                    noteLeftAt.Remove(currentKey);
                    noteBox.IsReadOnly = false;
                    lastText = RichText.GetText(noteBox.Document);
                    lastSavedSig = CurrentDocSig();
                    ResetUndoStack();
                    UpdateLockButton();
                    ShowToast("已解锁");
                    noteBox.Focus();
                    return;
                }
                catch { ShowToast("密码错误，请重试"); }
            }
        }

        private void UnlockStickyWithDialog(Store.Sticky st)
        {
            while (true)
            {
                string pwd = PromptPassword("解锁便签「" + st.name + "」", "该便签已单独加密，请输入密码解锁");
                if (pwd == null) return;
                try
                {
                    string dh, dt;
                    DnCrypto.DecryptItem(pwd, st.cipher, out dh, out dt);
                    stickyPasswords[st.id] = pwd;
                    stickyLeftAt.Remove(st.id);
                    loadingFile = true;
                    noteBox.Document = DocumentFromDecrypted(dh, dt);
                    loadingFile = false;
                    noteBox.IsReadOnly = false;
                    lastText = RichText.GetText(noteBox.Document);
                    lastSavedSig = CurrentDocSig();
                    ResetUndoStack();
                    UpdateLockButton();
                    if (dateBtn != null) dateBtn.Content = st.name;
                    ShowToast("已解锁");
                    noteBox.Focus();
                    return;
                }
                catch { ShowToast("密码错误，请重试"); }
            }
        }

        private void LockItemBtn_Click(object sender, RoutedEventArgs e) { ToggleCurrentLock(); }

        private void ToggleCurrentLock()
        {
            if (currentStickyId != null)
            {
                var st = stickies.FirstOrDefault(x => x.id == currentStickyId);
                if (st == null) return;
                bool isLocked = st.locked && !string.IsNullOrEmpty(st.cipher);
                string cached;
                bool unlockedNow = isLocked && stickyPasswords.TryGetValue(st.id, out cached);
                if (isLocked)
                {
                    if (unlockedNow)
                    {
                        var confirm = new ConfirmWindow(cfg, "取消加密便签「" + st.name + "」？将移除密码保护，内容以明文保存。") { Owner = this };
                        if (confirm.ShowDialog() != true) return;
                        stickyPasswords.Remove(st.id); stickyLeftAt.Remove(st.id);
                        st.locked = false; st.cipher = "";
                        st.html = RichText.ToHtml(noteBox.Document);
                        st.text = RichText.GetText(noteBox.Document);
                        st.updated = Store.NextUpdated(st.updated);
                        lastStickiesUpdated = Store.SaveStickies(cfg, stickies);
                        lastSavedSig = CurrentDocSig();
                        noteBox.IsReadOnly = false;
                        UpdateLockButton(); RenderStickyList();
                        ShowToast("已取消加密");
                    }
                    else UnlockStickyWithDialog(st);
                    return;
                }
                string np = AskNewPassword("加密便签「" + st.name + "」");
                if (np == null) return;
                try
                {
                    st.cipher = DnCrypto.EncryptItem(np, RichText.ToHtml(noteBox.Document), RichText.GetText(noteBox.Document));
                }
                catch (Exception ex) { ShowToast("加密失败：" + ex.Message); return; }
                st.locked = true; st.html = ""; st.text = "";
                st.updated = Store.NextUpdated(st.updated);
                stickyPasswords[st.id] = np; stickyLeftAt.Remove(st.id);
                lastStickiesUpdated = Store.SaveStickies(cfg, stickies);
                lastSavedSig = CurrentDocSig();
                UpdateLockButton(); RenderStickyList();
                ShowToast("已加密，之后打开需要输入密码");
                return;
            }
            if (string.IsNullOrEmpty(currentKey) || string.IsNullOrEmpty(currentFile)) return;
            if (noteLocked)
            {
                if (noteUnlocked)
                {
                    var confirm = new ConfirmWindow(cfg, "取消加密这篇速记？将移除密码保护，内容以明文保存。") { Owner = this };
                    if (confirm.ShowDialog() != true) return;
                    noteLocked = false; noteUnlocked = false; notePassword = null; noteCipher = "";
                    notePasswords.Remove(currentKey); noteLeftAt.Remove(currentKey);
                    noteBox.IsReadOnly = false;
                    SaveCurrent();
                    UpdateLockButton();
                    ShowToast("已取消加密");
                }
                else UnlockCurrentNote();
                return;
            }
            string pwd = AskNewPassword("加密速记 " + currentKey);
            if (pwd == null) return;
            try
            {
                noteCipher = DnCrypto.EncryptItem(pwd, RichText.ToHtml(noteBox.Document), RichText.GetText(noteBox.Document));
            }
            catch (Exception ex) { ShowToast("加密失败：" + ex.Message); return; }
            noteLocked = true; noteUnlocked = true; notePassword = pwd;
            notePasswords[currentKey] = pwd; noteLeftAt.Remove(currentKey);
            Store.SaveLockedDocument(currentFile, noteCipher);
            lastHxUpdated = Store.HxUpdated(currentFile);
            lastSavedSig = CurrentDocSig();
            saveTimer.Stop();
            UpdateLockButton();
            ShowToast("已加密，之后打开需要输入密码");
        }

        private bool AppLockEnabled()
        {
            return cfg != null && cfg.app_lock_enabled && !string.IsNullOrEmpty(cfg.app_lock_hash);
        }

        private void InitAppLockUI()
        {
            if (AppLockEnabled())
            {
                if (lockAppBtn != null) lockAppBtn.Visibility = Visibility.Visible;
                ShowAppLockCover();
            }
            else
            {
                if (lockAppBtn != null) lockAppBtn.Visibility = Visibility.Collapsed;
                HideAppLockCover();
            }
        }

        private void ShowAppLockCover()
        {
            appLockActive = true;
            appLockCover.Visibility = Visibility.Visible;
            lockPinBox.Password = "";
            lockErrText.Text = "";
            Dispatcher.BeginInvoke(new Action(() => { try { lockPinBox.Focus(); } catch { } }), DispatcherPriority.Input);
        }

        private void HideAppLockCover()
        {
            appLockActive = false;
            appLockCover.Visibility = Visibility.Collapsed;
        }

        private void LockAppBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!AppLockEnabled()) return;
            SaveCurrent();
            ShowAppLockCover();
        }

        private void LockPinBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                TryAppUnlock();
            }
        }

        private void LockUnlockBtn_Click(object sender, RoutedEventArgs e) { TryAppUnlock(); }

        private void TryAppUnlock()
        {
            if (cfg == null) return;
            string pin = lockPinBox.Password ?? "";
            if (pin.Length == 0) { lockErrText.Text = "请输入 PIN 码"; return; }
            string hash = DnCrypto.Sha256Hex((cfg.app_lock_salt ?? "") + ":" + pin);
            if (string.Equals(hash, cfg.app_lock_hash, StringComparison.OrdinalIgnoreCase))
            {
                HideAppLockCover();
                noteBox.Focus();
            }
            else
            {
                lockErrText.Text = "PIN 码不正确";
                lockPinBox.SelectAll();
                lockPinBox.Focus();
            }
        }

        // ---------- 粘贴图片 / 自动超链接 ----------
        private static void PasteDebug(string msg)
        {
            // 仅记录异常，避免把笔记正文长期写入日志文件
            if (!msg.StartsWith("ERR") && !msg.StartsWith("INSERT_ERR") && !msg.StartsWith("PREVIEW_ERR")) return;
            try { System.IO.File.AppendAllText(@"C:\Users\Public\dn_paste_debug.log",
                DateTime.Now.ToString("HH:mm:ss") + " " + msg + "\r\n", System.Text.Encoding.UTF8); }
            catch { }
        }

        private long _lastPasteStamp;

        private bool PasteTargetActive()
        {
            return noteBox.IsKeyboardFocusWithin || (noteMenu != null && noteMenu.IsOpen);
        }

        /// <summary>命令级兜底：Ctrl+V 与右键菜单「粘贴」都会走这里，早于 WPF 默认富文本粘贴。</summary>
        private void OnPreviewPasteExecuted(object sender, ExecutedRoutedEventArgs e)
        {
            if (e.Command != ApplicationCommands.Paste || !PasteTargetActive()) return;
            try
            {
                IDataObject data = Clipboard.GetDataObject();
                if (data != null && TryHandlePasteData(data, "PREVIEW"))
                {
                    e.Handled = true;
                    PasteDebug("PREVIEW handled");
                }
            }
            catch (Exception ex) { PasteDebug("PREVIEW_ERR " + ex); }
        }

        private void NoteBox_Pasting(object sender, DataObjectPastingEventArgs e)
        {
            if (!PasteTargetActive()) return;
            PasteDebug("ENTRY sender=" + (sender == null ? "null" : sender.GetType().Name));
            if (TryHandlePasteData(e.DataObject, "PASTING"))
            {
                e.CancelCommand();
                e.Handled = true;
            }
        }

        /// <summary>统一处理粘贴内容：返回 true 表示已接管，需取消默认粘贴。</summary>
        private bool TryHandlePasteData(IDataObject data, string source)
        {
            if (data == null) return false;
            long stamp = DateTime.UtcNow.Ticks;
            if (stamp - _lastPasteStamp < TimeSpan.TicksPerMillisecond * 150) return false;
            // 表格单元格内粘贴：只插入纯文本，避免把外部段落结构塞进单元格破坏表格
            if (TableOps.FindTableCell(noteBox.CaretPosition) != null)
            {
                string cellText = "";
                try
                {
                    if (data.GetDataPresent(DataFormats.UnicodeText)) cellText = data.GetData(DataFormats.UnicodeText) as string ?? "";
                    if (string.IsNullOrEmpty(cellText) && data.GetDataPresent(DataFormats.Text)) cellText = data.GetData(DataFormats.Text) as string ?? "";
                }
                catch { }
                cellText = cellText.Replace("\r\n", "\n").Replace('\r', '\n');
                if (!string.IsNullOrEmpty(cellText))
                {
                    noteBox.Selection.Text = cellText;
                    MarkEdited();
                    UpdateTableBarVisibility();
                }
                return true;
            }
            // Excel / WPS 多单元格或任意多行文本：优先按纯文本粘贴
            // （Excel 复制时剪贴板同时含 Bitmap，必须先判定表格文本，否则会被当成图片插入）
            try
            {
                string text = "";
                if (data.GetDataPresent(DataFormats.UnicodeText))
                    text = data.GetData(DataFormats.UnicodeText) as string ?? "";
                if (string.IsNullOrEmpty(text) && data.GetDataPresent(DataFormats.Text))
                    text = data.GetData(DataFormats.Text) as string ?? "";
                string html = "";
                if (data.GetDataPresent(DataFormats.Html))
                    html = data.GetData(DataFormats.Html) as string ?? "";
                string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
                // 表格 / 网页富文本列表（<p>/<div>/<li>/<br>）都按多行纯文本处理，
                // 否则剪贴板只提供 HTML 块时 WPF 默认富文本粘贴会丢掉自动编号并带入外部字体样式。
                bool htmlBlocks = System.Text.RegularExpressions.Regex.IsMatch(html ?? "",
                        @"<table\b|<tr\b|<td\b|<th\b|urn:schemas-microsoft-com:office:excel|ProgId[^""']*Excel",
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase) ||
                    System.Text.RegularExpressions.Regex.Matches(html ?? "",
                        @"<p\b|<div\b|<li\b|<br\s*/?>", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Count >= 2;
                bool textMultiline = normalized.Contains("\t") || normalized.TrimEnd('\n').Contains("\n");
                if (htmlBlocks && !textMultiline)
                {
                    string fromHtml = HtmlToPlainLines(html);
                    if (!string.IsNullOrWhiteSpace(fromHtml)) normalized = fromHtml;
                }
                PasteDebug(source + " textLen=" + text.Length + " htmlLen=" + html.Length
                    + " htmlBlocks=" + htmlBlocks + " textMultiline=" + textMultiline);
                if (!string.IsNullOrEmpty(normalized) && (htmlBlocks || textMultiline))
                {
                    _lastPasteStamp = DateTime.UtcNow.Ticks;
                    PasteDebug("HANDLED plainText lines=" + normalized.Split('\n').Length);
                    InsertPlainTextAtCaret(normalized);
                    MarkEdited();
                    ShowToast("已按纯文本粘贴");
                    return true;
                }
            }
            catch (Exception ex) { PasteDebug("ERR " + ex); }
            // 纯图片（截图等，不带表格/多行文本）：插入图片
            if (data.GetDataPresent(DataFormats.Bitmap))
            {
                try
                {
                    var bmp = data.GetData(DataFormats.Bitmap) as BitmapSource;
                    if (bmp != null)
                    {
                        _lastPasteStamp = DateTime.UtcNow.Ticks;
                        BitmapImage bi = RichText.BitmapToImage(bmp);
                        InsertImageAtCaret(bi, bi.PixelWidth, bi.PixelHeight);
                        ShowToast("已插入图片");
                        return true;
                    }
                }
                catch { }
            }
            return false;
        }

        /// <summary>从剪贴板 CF_HTML 提取按行分隔的纯文本（供无 text/plain 换行的富文本列表使用）。</summary>
        private static string HtmlToPlainLines(string html)
        {
            if (string.IsNullOrEmpty(html)) return "";
            string s = System.Text.RegularExpressions.Regex.Replace(html,
                @"(?is)<(head|style|script)\b[^>]*>.*?</\1>", " ");
            s = System.Text.RegularExpressions.Regex.Replace(s, @"(?i)<br\s*/?>", "\u0001");
            s = System.Text.RegularExpressions.Regex.Replace(s, @"(?i)</?(p|div|li|tr|h[1-6])\b[^>]*>", "\n");
            s = System.Text.RegularExpressions.Regex.Replace(s, @"(?i)</t[dh]>", "\t");
            s = System.Text.RegularExpressions.Regex.Replace(s, @"\n{2,}", "\n");
            s = s.Replace("\u0001", "\n");
            s = System.Text.RegularExpressions.Regex.Replace(s, @"<[^>]+>", "");
            s = System.Net.WebUtility.HtmlDecode(s);
            return s.Replace("\r\n", "\n").Replace('\r', '\n').Trim('\n');
        }

        private static Paragraph MakePlainParagraph(string s)
        {
            var p = new Paragraph();
            p.Inlines.Add(new Run(s ?? ""));
            return p;
        }

        /// <summary>把多行纯文本（Excel 多单元格：\t 分列、\n 分行）作为独立段落插入光标处。</summary>
        private void InsertPlainTextAtCaret(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            try
            {
                if (!noteBox.Selection.IsEmpty) noteBox.Selection.Text = "";
                Paragraph p = noteBox.CaretPosition.Paragraph;
                if (p == null)
                {
                    p = new Paragraph(new Run(""));
                    if (noteBox.Document.Blocks.LastBlock != null)
                        noteBox.Document.Blocks.InsertAfter(noteBox.Document.Blocks.LastBlock, p);
                    else noteBox.Document.Blocks.Add(p);
                    noteBox.CaretPosition = p.ContentEnd;
                }
                bool simple = true;
                foreach (Inline inl in p.Inlines)
                    if (!(inl is Run)) { simple = false; break; }
                var caret = noteBox.CaretPosition;
                if (!simple)
                {
                    // 含图片/音频/链接等富内容段落：退化为单行插入，避免破坏原内容
                    var tr = new TextRange(caret, caret);
                    tr.Text = text.Replace("\n", " ");
                    noteBox.CaretPosition = tr.End;
                    return;
                }
                string full = new TextRange(p.ContentStart, p.ContentEnd).Text ?? "";
                int rawOff = new TextRange(p.ContentStart, caret).Text.Length;
                // 段落末尾可能带换行符，去掉后按可见文本定位
                string visible = full.TrimEnd('\r', '\n');
                if (rawOff > visible.Length) rawOff = visible.Length;
                if (rawOff < 0) rawOff = 0;
                string before = visible.Substring(0, rawOff);
                string after = visible.Substring(rawOff);
                string[] lines = text.Split('\n');
                // 多行纯文本粘贴（如 Excel 多单元格）：每一行换行都按回车编号规则自动延续编号
                string[] prefixes = lines.Length > 1 ? new string[lines.Length] : null;
                if (prefixes != null)
                {
                    string cur = null;
                    int start = 0;
                    bool exitList;
                    string ignored;
                    bool b1 = AutoNumber.TryGetNextPrefix(before, cfg.number_rules, out ignored, out exitList);
                    PasteDebug("SEED before=[" + before.Replace("\n", "\\n") + "] hit=" + b1
                        + " exit=" + exitList + " next=" + ignored + " lines0=[" + lines[0] + "]");
                    // 先以光标所在行作种子（第一行拼在该行后），否则以粘贴首行作种子
                    // 注意 before 可能只是纯编号行（如 "3."），此时 TryGetNextPrefix 会报 exitList=true，
                    // 但第一行填入后该行才完整，续编种子必须是 before + lines[0]，不能当成退出列表。
                    if (b1)
                    { cur = before + lines[0]; start = 1; }
                    else if (AutoNumber.TryGetNextPrefix(lines[0], cfg.number_rules, out ignored, out exitList) && !exitList)
                    { cur = lines[0]; start = 0; }
                    PasteDebug("SEED_RESULT cur=" + (cur ?? "(null)") + " start=" + start);
                    if (cur != null)
                    {
                        for (int i = start; i < lines.Length; i++)
                        {
                            // Excel 一列单元格复制时常常夹带空行：空行不打断编号延续，也不能把 cur 置空
                            if (string.IsNullOrWhiteSpace(lines[i])) continue;
                            // 行内已自带编号则原样保留，并作为后续续编的种子，避免重复加编号
                            int lead = AutoNumber.LeadingNumberLength(lines[i], cfg.number_rules);
                            if (lead > 0 && !string.IsNullOrWhiteSpace(lines[i].Substring(lead)))
                            { cur = lines[i]; continue; }
                            string np;
                            bool ex;
                            if (!AutoNumber.TryGetNextPrefix(cur, cfg.number_rules, out np, out ex) || ex)
                                break;
                            prefixes[i] = np;
                            cur = np + lines[i];
                        }
                    }
                }
                PasteDebug("PREFIXES " + (prefixes == null ? "(null)" : string.Join("|", prefixes)));
                var created = new List<Paragraph>();
                for (int i = 0; i < lines.Length; i++)
                {
                    string part = (i == 0 ? before : (prefixes != null ? prefixes[i] ?? "" : ""))
                                + lines[i] + (i == lines.Length - 1 ? after : "");
                    created.Add(MakePlainParagraph(part));
                }
                foreach (var np in created) noteBox.Document.Blocks.InsertBefore(p, np);
                noteBox.Document.Blocks.Remove(p);
                // 列表中间粘贴时，后续同规则编号自动顺延（末尾粘贴不重排，保留用户手写起始号）
                if (prefixes != null && (created[created.Count - 1].NextBlock != null || !string.IsNullOrWhiteSpace(after)))
                    ApplyRenumberAll();
                var lastP = created[created.Count - 1];
                string lastLineText = new TextRange(lastP.ContentStart, lastP.ContentEnd).Text ?? "";
                int prefixLen = prefixes != null ? AutoNumber.LeadingNumberLength(lastLineText, cfg.number_rules) : 0;
                int caretOff = (lines.Length == 1 ? before.Length : prefixLen) + lines[lines.Length - 1].Length;
                try
                {
                    var run = lastP.Inlines.FirstInline as Run;
                    if (run != null)
                    {
                        var tp = run.ContentStart.GetPositionAtOffset(caretOff);
                        noteBox.CaretPosition = tp ?? lastP.ContentEnd;
                    }
                    else noteBox.CaretPosition = lastP.ContentEnd;
                }
                catch { noteBox.CaretPosition = lastP.ContentEnd; }
            }
            catch (Exception ex) { PasteDebug("INSERT_ERR " + ex); }
        }

        // ---------- 插入图片 ----------
        private void InsertImageAtCaret(ImageSource source, double iw, double ih)
        {
            if (source == null) return;
            if (iw <= 0) iw = 160;
            if (ih <= 0) ih = 80;
            double scale = Math.Min(1.0, Math.Min(400.0 / iw, 300.0 / ih));
            var img = new Image
            {
                Source = source,
                Stretch = Stretch.Uniform,
                Width = Math.Max(1, iw * scale),
                Height = Math.Max(1, ih * scale),
                Margin = new Thickness(0, 4, 0, 4)
            };
            if (!noteBox.Selection.IsEmpty) noteBox.Selection.Text = "";
            Paragraph para = noteBox.CaretPosition.Paragraph;
            if (para == null)
            {
                para = new Paragraph();
                if (noteBox.Document.Blocks.LastBlock != null)
                    noteBox.Document.Blocks.InsertAfter(noteBox.Document.Blocks.LastBlock, para);
                else noteBox.Document.Blocks.Add(para);
                noteBox.CaretPosition = para.ContentEnd;
            }
            try
            {
                var container = new InlineUIContainer(img, noteBox.CaretPosition);
                noteBox.CaretPosition = container.ElementEnd;
            }
            catch
            {
                para.Inlines.Add(new InlineUIContainer(img));
                noteBox.CaretPosition = para.ContentEnd;
            }
        }

        // ---------- 插入音频 ----------
        private void AudioBtn_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择音频文件",
                Filter = "音频文件|*.mp3;*.wav;*.m4a;*.ogg;*.flac;*.aac;*.wma;*.webm;*.opus|所有文件|*.*"
            };
            if (dlg.ShowDialog(this) != true) return;
            if (InsertAudioFileAtCaret(dlg.FileName))
            {
                MarkEdited();
                ShowToast("已插入音频");
            }
        }

        private const long DropMaxFileBytes = 20 * 1024 * 1024;
        private static readonly string[] DropImageExts =
            { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".ico" };
        private static readonly string[] DropAudioExts =
            { ".mp3", ".wav", ".m4a", ".ogg", ".flac", ".aac", ".wma", ".webm", ".opus" };

        private static bool IsDropImage(string path)
        {
            try { return Array.IndexOf(DropImageExts, System.IO.Path.GetExtension(path).ToLowerInvariant()) >= 0; }
            catch { return false; }
        }

        private static bool IsDropAudio(string path)
        {
            try { return Array.IndexOf(DropAudioExts, System.IO.Path.GetExtension(path).ToLowerInvariant()) >= 0; }
            catch { return false; }
        }

        private static string AudioMimeForExt(string ext)
        {
            switch (ext)
            {
                case ".wav": return "audio/wav";
                case ".m4a": return "audio/mp4";
                case ".ogg":
                case ".opus": return "audio/ogg";
                case ".flac": return "audio/flac";
                case ".aac": return "audio/aac";
                case ".wma": return "audio/x-ms-wma";
                case ".webm": return "audio/webm";
                default: return "audio/mpeg";
            }
        }

        /// <summary>读取图片文件并插入到当前光标处。返回是否成功。</summary>
        private bool InsertImageFileAtCaret(string path)
        {
            try
            {
                var info = new System.IO.FileInfo(path);
                if (info.Length > DropMaxFileBytes)
                {
                    ShowToast("图片文件过大（最大 20MB）：" + info.Name);
                    return false;
                }
                byte[] bytes = System.IO.File.ReadAllBytes(path);
                var bi = new BitmapImage();
                using (var ms = new System.IO.MemoryStream(bytes))
                {
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.CreateOptions = BitmapCreateOptions.PreservePixelFormat;
                    bi.StreamSource = ms;
                    bi.EndInit();
                }
                bi.Freeze();
                InsertImageAtCaret(bi, bi.PixelWidth, bi.PixelHeight);
                return true;
            }
            catch (Exception ex)
            {
                ShowToast("图片插入失败：" + System.IO.Path.GetFileName(path) + "（" + ex.Message + "）");
                return false;
            }
        }

        /// <summary>读取音频文件（≤20MB）并插入到当前光标处。返回是否成功。</summary>
        private bool InsertAudioFileAtCaret(string path)
        {
            try
            {
                var info = new System.IO.FileInfo(path);
                if (info.Length > DropMaxFileBytes)
                {
                    ShowToast("音频文件过大（最大 20MB）：" + info.Name);
                    return false;
                }
                byte[] bytes = System.IO.File.ReadAllBytes(path);
                string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
                string dataUri = "data:" + AudioMimeForExt(ext) + ";base64," + Convert.ToBase64String(bytes);
                InsertAudioAtCaret(dataUri, System.IO.Path.GetFileName(path));
                return true;
            }
            catch (Exception ex)
            {
                ShowToast("插入音频失败：" + ex.Message);
                return false;
            }
        }

        private void InsertAudioAtCaret(string dataUri, string name)
        {
            var bar = new AudioBar(dataUri, name);
            Paragraph para = noteBox.CaretPosition.Paragraph;
            if (para == null)
            {
                para = new Paragraph();
                if (noteBox.Document.Blocks.LastBlock != null)
                    noteBox.Document.Blocks.InsertAfter(noteBox.Document.Blocks.LastBlock, para);
                else noteBox.Document.Blocks.Add(para);
                noteBox.CaretPosition = para.ContentEnd;
            }
            if (!noteBox.Selection.IsEmpty) noteBox.Selection.Text = "";
            var container = new InlineUIContainer(bar, noteBox.CaretPosition);
            bar.BindContainer(container);
            noteBox.CaretPosition = container.ElementEnd;
        }

        // ---------- 拖拽图片 / 音频文件进入速记、便签 ----------
        /// <summary>当前正在显示的是否为锁定占位（加密速记 / 便签未解锁）。</summary>
        private bool IsCurrentViewLocked()
        {
            if (currentStickyId != null)
            {
                var st = stickies.FirstOrDefault(x => x.id == currentStickyId);
                return st != null && st.locked && !string.IsNullOrEmpty(st.cipher) && !stickyPasswords.ContainsKey(st.id);
            }
            return noteLocked && !noteUnlocked;
        }

        private void Main_PreviewDragOver(object sender, DragEventArgs e)
        {
            try
            {
                if (e.Data == null) return;
                if (appLockActive || noteBox.IsReadOnly || IsCurrentViewLocked())
                {
                    e.Effects = DragDropEffects.None;
                    e.Handled = true;
                    return;
                }
                if (e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                    bool any = false;
                    if (files != null)
                    {
                        foreach (var f in files)
                        {
                            if (!string.IsNullOrEmpty(f) && System.IO.File.Exists(f) && (IsDropImage(f) || IsDropAudio(f)))
                            {
                                any = true;
                                break;
                            }
                        }
                    }
                    e.Effects = any ? DragDropEffects.Copy : DragDropEffects.None;
                    e.Handled = true;
                    return;
                }
                // 浏览器 / 聊天工具等拖出的位图（无文件路径时）
                if (e.Data.GetDataPresent(DataFormats.Bitmap))
                {
                    e.Effects = DragDropEffects.Copy;
                    e.Handled = true;
                }
            }
            catch { }
        }

        private void Main_PreviewDrop(object sender, DragEventArgs e)
        {
            try
            {
                if (e.Data == null) return;
                string[] files = null;
                if (e.Data.GetDataPresent(DataFormats.FileDrop))
                    files = e.Data.GetData(DataFormats.FileDrop) as string[];
                bool hasFiles = files != null && files.Length > 0;
                bool hasBitmap = !hasFiles && e.Data.GetDataPresent(DataFormats.Bitmap);
                if (!hasFiles && !hasBitmap) return;
                e.Handled = true;
                if (appLockActive || noteBox.IsReadOnly || IsCurrentViewLocked())
                {
                    ShowToast("当前内容已锁定，解锁后再插入");
                    return;
                }
                // 拖到编辑区内时，把插入点定在鼠标停留的位置（拖到侧栏等其它区域则插在当前光标处）
                try
                {
                    Point pt = e.GetPosition(noteBox);
                    if (pt.X >= 0 && pt.Y >= 0 && pt.X <= noteBox.ActualWidth && pt.Y <= noteBox.ActualHeight)
                    {
                        TextPointer tp = noteBox.GetPositionFromPoint(pt, true);
                        if (tp != null)
                        {
                            noteBox.Selection.Select(tp, tp);
                            noteBox.CaretPosition = tp;
                        }
                    }
                }
                catch { }

                int imgCount = 0, audioCount = 0, skipped = 0;
                if (hasFiles)
                {
                    foreach (var path in files)
                    {
                        if (string.IsNullOrEmpty(path)) continue;
                        if (!System.IO.File.Exists(path)) { skipped++; continue; }
                        if (IsDropImage(path))
                        {
                            if (InsertImageFileAtCaret(path)) imgCount++; else skipped++;
                        }
                        else if (IsDropAudio(path))
                        {
                            if (InsertAudioFileAtCaret(path)) audioCount++; else skipped++;
                        }
                        else skipped++;
                    }
                }
                else if (hasBitmap)
                {
                    var bmp = e.Data.GetData(DataFormats.Bitmap) as BitmapSource;
                    if (bmp != null)
                    {
                        BitmapImage bi = RichText.BitmapToImage(bmp);
                        InsertImageAtCaret(bi, bi.PixelWidth, bi.PixelHeight);
                        imgCount++;
                    }
                }

                if (imgCount + audioCount == 0)
                {
                    ShowToast("只支持拖入图片或音频文件（单个最大 20MB）");
                    return;
                }
                MarkEdited();
                string msg;
                if (imgCount > 0 && audioCount > 0) msg = "已插入 " + imgCount + " 张图片、" + audioCount + " 个音频";
                else if (imgCount > 0) msg = "已插入 " + imgCount + " 张图片";
                else msg = "已插入 " + audioCount + " 个音频";
                if (skipped > 0) msg += "，忽略 " + skipped + " 个不支持的文件";
                ShowToast(msg);
            }
            catch (Exception ex)
            {
                ShowToast("拖入失败：" + ex.Message);
            }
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

        /// <summary>双击笔记中的图片：用系统默认图片浏览器打开原图预览。</summary>
        private void NoteBox_PreviewMouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            try
            {
                DependencyObject src = e.OriginalSource as DependencyObject;
                Image img = null;
                while (src != null)
                {
                    if (src is Image found) { img = found; break; }
                    // Run / Paragraph 等 TextElement 不是 Visual，不能传给 VisualTreeHelper.GetParent，
                    // 否则双击普通文字会抛 InvalidOperationException 导致闪退。
                    if (src is Visual || src is System.Windows.Media.Media3D.Visual3D)
                        src = VisualTreeHelper.GetParent(src);
                    else if (src is System.Windows.Documents.TextElement te)
                        src = te.Parent;
                    else
                        src = LogicalTreeHelper.GetParent(src);
                }
                if (img == null || img.Source == null) return;
                e.Handled = true;
                string path = null;
                if (img.Source is BitmapImage bi)
                {
                    if (bi.UriSource != null && bi.UriSource.IsFile)
                        path = bi.UriSource.LocalPath;
                    else if (bi.StreamSource is System.IO.FileStream fs && !string.IsNullOrEmpty(fs.Name))
                        path = fs.Name;
                }
                if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path))
                {
                    var bs = img.Source as BitmapSource;
                    if (bs == null) return;
                    string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "DailyNotePreview");
                    System.IO.Directory.CreateDirectory(dir);
                    path = System.IO.Path.Combine(dir, "preview_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".png");
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bs));
                    using (var st = System.IO.File.Create(path)) encoder.Save(st);
                }
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch { /* 双击普通文本或图片不可预览时安全忽略，不影响编辑 */ }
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
            string oldKeySig = Store.KeyVerifier(cfg.sync_key ?? "") + "|" + Store.CreatorFolderName(cfg.sync_creator ?? "");
            var dlg = new SettingsWindow(cfg);
            dlg.Owner = this;
            if (about) dlg.ShowAboutPage();
            if (dlg.ShowDialog() == true)
            {
                string oldRule = RuleSignature(cfg);
                cfg = dlg.Result;
                Store.ActiveSettings = cfg;
                Store.Save(cfg);
                ApplyTheme();
                ApplyDefaultFont();
                if (lockAppBtn != null)
                    lockAppBtn.Visibility = AppLockEnabled() ? Visibility.Visible : Visibility.Collapsed;
                if (!AppLockEnabled() && appLockActive) HideAppLockCover();
                string newKeySig = Store.KeyVerifier(cfg.sync_key ?? "") + "|" + Store.CreatorFolderName(cfg.sync_creator ?? "");
                bool keyChanged = oldKeySig != newKeySig;
                if (keyChanged)
                {
                    // 访问密钥/同步账号变化：重新加载便签、待办与速记（只显示密钥一致的条目）
                    stickies = Store.LoadStickies(cfg);
                    lastStickiesUpdated = Store.StickiesUpdated(cfg);
                    todoPages = Store.LoadTodos(cfg);
                    lastTodosUpdated = Store.TodosUpdated(cfg);
                    currentStickyId = null;
                    currentTodoId = null;
                    SetTodoModeUi(false);
                }
                if (Store.GetDataFolder(cfg) != oldFolder || keyChanged) OpenToday(true);
                if (RuleSignature(cfg) != oldRule && !string.IsNullOrEmpty(RichText.GetText(noteBox.Document)))
                {
                    ApplyRenumberAll();
                    SaveCurrent();
                }
            }
            if (dlg.DataImported && Store.GetDataFolder(cfg) == oldFolder)
            {
                stickies = Store.LoadStickies(cfg);
                lastStickiesUpdated = Store.StickiesUpdated(cfg);
                todoPages = Store.LoadTodos(cfg);
                lastTodosUpdated = Store.TodosUpdated(cfg);
                todoDirty = false;
                todoDeletedIds.Clear();
                if (currentTodoId != null)
                {
                    RenderTodoSidebar();
                    if (todoPages.Any(x => x.id == currentTodoId)) RenderTodoPane();
                    else
                    {
                        currentTodoId = null;
                        SetTodoModeUi(false);
                        if (todoPages.Count > 0) OpenTodo(todoPages[0].id, true);
                        else if (!string.IsNullOrEmpty(currentKey)) OpenNote(currentKey, false, true);
                        else OpenToday(true);
                    }
                }
                else if (currentStickyId != null) OpenSticky(currentStickyId, true);
                else if (!string.IsNullOrEmpty(currentKey)) OpenNote(currentKey, false, true);
                RenderStickyList();
                RenderDateList();
                RenderTodoSidebar();
                ShowToast("备份导入完成");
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
            if (currentTodoId != null)
            {
                var pgCopy = todoPages.FirstOrDefault(x => x.id == currentTodoId);
                if (pgCopy == null || pgCopy.items.Count == 0) { ShowToast("当前待办没有内容可复制"); return; }
                string all = string.Join(Environment.NewLine, pgCopy.items.Where(x => !x.done).Select(x => x.text ?? "").Where(x => x.Length > 0));
                if (string.IsNullOrWhiteSpace(all)) { ShowToast("没有未完成的待办可复制"); return; }
                try { Clipboard.SetText(all); ShowToast("已复制未完成待办（纯文本）"); }
                catch { ShowToast("复制失败"); }
                return;
            }
            string text = RichText.GetText(noteBox.Document).TrimEnd();
            if (string.IsNullOrWhiteSpace(text)) { ShowToast("没有内容可复制"); return; }
            try { Clipboard.SetText(text); ShowToast("已复制全部（纯文本）"); }
            catch { ShowToast("复制失败"); }
        }

        private void ClearBtn_Click(object sender, RoutedEventArgs e)
        {
            if (currentTodoId != null)
            {
                var pg = todoPages.FirstOrDefault(x => x.id == currentTodoId);
                if (pg == null || pg.items.Count == 0) { ShowToast("当前待办没有内容可清空"); return; }
                var confirmTodo = new ConfirmWindow(cfg, "确定清空待办「" + pg.name + "」里的全部条目吗？")
                {
                    Owner = this
                };
                if (confirmTodo.ShowDialog() != true) return;
                pg.items.Clear();
                TouchTodo(pg, null);
                FlushTodoSave();
                RenderTodoSidebar();
                RenderTodoPane();
                ShowToast("已清空当前待办");
                return;
            }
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
            // 记忆置顶状态，取消置顶后重启不再默认置顶
            if (cfg != null)
            {
                cfg.window_pinned = pinned;
                Store.Save(cfg);
            }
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
            // 最小化视作离开当前速记/便签；恢复时超过自动锁定时长则回到锁定占位
            if (WindowState == WindowState.Minimized)
            {
                SaveCurrent();
                MarkCurrentLeft();
            }
            else
            {
                CheckExpiredOnReturn();
            }
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e)
        {
            // 开启了「点关闭按钮到任务栏」时，✕ 隐藏到托盘而非退出；
            // 真正退出走托盘右键菜单的「退出」。
            if (cfg.minimize_to_tray) HideToTray();
            else Close();
        }

        private DateTime lastWriteWarnAt = DateTime.MinValue;

        /// <summary>数据目录写入失败（最常见：Windows 安全中心「受控文件夹访问」拦截了本程序）时提示一次。</summary>
        private void NotifyWriteBlocked()
        {
            if (DateTime.Now - lastWriteWarnAt < TimeSpan.FromSeconds(60)) return;
            lastWriteWarnAt = DateTime.Now;
            ShowToast("无法写入数据目录：请在 Windows 安全中心 → 勒索软件防护 → 允许应用通过受控文件夹访问 中添加 每日速记");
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
