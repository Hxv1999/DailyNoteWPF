using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;

namespace DailyNote
{
    public partial class SettingsWindow : Window
    {
        public Store.Settings Result { get; private set; }
        private Store.Settings orig;
        private Store.Settings cur;
        private bool loading = true;
        private string downloadUrl;

        // 编号规则编辑状态
        private class RuleVm : INotifyPropertyChanged
        {
            public NumberRule Rule { get; set; }
            public string Name { get { return Rule.name; } }
            public bool Enabled { get { return Rule.enabled; } }
            public string Status { get { return Rule.enabled ? "已启用" : "已停用"; } }
            public string Sample
            {
                get
                {
                    try
                    {
                        string p = AutoNumber.Preview(Rule, 1).Split('\n')[0];
                        return Rule.enabled ? p : p + "（停用）";
                    }
                    catch { return ""; }
                }
            }
            public void Refresh()
            {
                OnPropertyChanged("Name"); OnPropertyChanged("Sample");
                OnPropertyChanged("Enabled"); OnPropertyChanged("Status");
            }
            public event PropertyChangedEventHandler PropertyChanged;
            private void OnPropertyChanged(string n)
            {
                if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(n));
            }
        }
        private ObservableCollection<RuleVm> ruleVms = new ObservableCollection<RuleVm>();
        private int editingIndex = -1;

        public SettingsWindow(Store.Settings cfg)
        {
            InitializeComponent();
            orig = cfg;
            cur = new Store.Settings
            {
                theme = cfg.theme,
                paper_color = cfg.paper_color,
                transparency = cfg.transparency,
                color_mode = cfg.color_mode,
                default_font = cfg.default_font ?? "",
                minimize_to_tray = cfg.minimize_to_tray,
                data_folder = cfg.data_folder ?? "",
                number_rules = CloneRules(cfg.number_rules),
                active_rule = cfg.active_rule
            };

            rbPaper.IsChecked = cur.theme == "paper";
            rbAcrylic.IsChecked = cur.theme == "acrylic";
            SetColorModeRadio();
            traySwitch.IsChecked = cur.minimize_to_tray;
            alphaSlider.Value = cur.transparency;
            InitDefaultFontCombo();
            Ui.UseCustomCaption(this, 38, false);
            SourceInitialized += (s, e) => ApplyWindowTheme(cur);
            RefreshFolderText();
            BuildColorGrid();
            InitRules();
            SyncPage();

            aboutVersion.Text = "版本 " + UpdateService.DisplayVersion + " · WPF";
            loading = false;
        }

        // ---------- 分类导航 ----------
        private void Nav_Checked(object sender, RoutedEventArgs e)
        {
            if (loading) return;
            pageAppearance.Visibility = navAppearance.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            pageStorage.Visibility = navStorage.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            pageNumber.Visibility = navNumber.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            pageAbout.Visibility = navAbout.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        }

        public void ShowAboutPage()
        {
            navAbout.IsChecked = true;
            Nav_Checked(null, null);
            ShowUpdateResult();
        }

        // ---------- 外观 ----------
        /// <summary>默认字体下拉：按 Tag 精确回选，兼容老配置里没有该字段的情况。</summary>
        private void InitDefaultFontCombo()
        {
            string want = cur.default_font ?? "";
            for (int i = 0; i < defaultFontCombo.Items.Count; i++)
            {
                var item = defaultFontCombo.Items[i] as ComboBoxItem;
                if (item == null) continue;
                string tag = item.Tag as string ?? "";
                if (string.Equals(tag, want, StringComparison.OrdinalIgnoreCase))
                {
                    defaultFontCombo.SelectedIndex = i;
                    return;
                }
            }
            defaultFontCombo.SelectedIndex = 0;
        }

        private void DefaultFontCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (loading || !IsInitialized) return;
            var item = defaultFontCombo.SelectedItem as ComboBoxItem;
            cur.default_font = item == null ? "" : (item.Tag as string ?? "");
        }

        private void BuildColorGrid()
        {
            foreach (var kv in Store.PaperColors)
            {
                string name = kv.Key;
                string[] c = kv.Value;
                var btn = new Button
                {
                    Style = (Style)FindResource("Swatch"),
                    Height = 46,
                    Margin = new Thickness(0, 0, 8, 8),
                    Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c[0])),
                    BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c[3])),
                    BorderThickness = new Thickness(2),
                    Tag = name
                };

                var grid = new Grid();
                grid.Children.Add(new TextBlock
                {
                    Text = name, FontSize = 11,
                    Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c[4])),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                });
                var check = new TextBlock
                {
                    Text = "✓", FontSize = 12, FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c[1])),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 2, 5, 0),
                    Visibility = Visibility.Collapsed, Tag = "check"
                };
                grid.Children.Add(check);
                btn.Content = grid;

                btn.Click += (s, e) =>
                {
                    cur.paper_color = name;
                    HighlightColor();
                    Preview();
                };
                colorGrid.Children.Add(btn);
            }
            HighlightColor();
        }

        private void HighlightColor()
        {
            foreach (Button b in colorGrid.Children)
            {
                string name = (string)b.Tag;
                bool selected = name == cur.paper_color;
                var grid = b.Content as Grid;
                if (grid != null && grid.Children.Count > 1)
                    grid.Children[1].Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
                b.BorderBrush = selected
                    ? new SolidColorBrush(barColorOf(name))
                    : new SolidColorBrush((Color)ColorConverter.ConvertFromString(Store.PaperColors[name][3]));
                b.FontWeight = selected ? FontWeights.Bold : FontWeights.Normal;
            }
        }

        private static Color barColorOf(string name)
        {
            return (Color)ColorConverter.ConvertFromString(Store.PaperColors[name][1]);
        }

        private void Mode_Changed(object sender, RoutedEventArgs e)
        {
            if (!IsInitialized || loading) return;
            cur.theme = rbPaper.IsChecked == true ? "paper" : "acrylic";
            SyncPage();
            Preview();
        }

        private void SetColorModeRadio()
        {
            rbLight.IsChecked = cur.color_mode == Theme.Light;
            rbDark.IsChecked = cur.color_mode == Theme.Dark;
            rbSystem.IsChecked = cur.color_mode == Theme.System;
        }

        private void ColorMode_Changed(object sender, RoutedEventArgs e)
        {
            if (loading || !IsInitialized) return;
            if (rbDark.IsChecked == true) cur.color_mode = Theme.Dark;
            else if (rbSystem.IsChecked == true) cur.color_mode = Theme.System;
            else cur.color_mode = Theme.Light;
            SyncPage();
            Preview();
        }

        private void TraySwitch_Changed(object sender, RoutedEventArgs e)
        {
            if (loading) return;
            cur.minimize_to_tray = traySwitch.IsChecked == true;
        }

        private void MinBtn_Click(object sender, RoutedEventArgs e) { WindowState = WindowState.Minimized; }
        private void CloseBtn_Click(object sender, RoutedEventArgs e)
        {
            (Owner as MainWindow)?.PreviewTheme(orig);
            ApplyWindowTheme(orig);
            DialogResult = false;
            Close();
        }

        private void ApplyWindowTheme(Store.Settings s)
        {
            Theme.Apply(s, this);
            if (aboutLogo != null)
            {
                var name = Theme.IsDark(s) ? "app_logo_dark.png" : "app_logo.png";
                aboutLogo.Source = new BitmapImage(new Uri("pack://application:,,," + "/" + name));
            }
        }

        private void SyncPage()
        {
            bool paper = cur.theme == "paper";
            paperPage.Visibility = paper ? Visibility.Visible : Visibility.Collapsed;
            acrylicPage.Visibility = paper ? Visibility.Collapsed : Visibility.Visible;
            modeTagText.Text = paper ? "类纸" : "亚克力";
            darkTagText.Text = Theme.ModeText(cur);
            ((TextBlock)modeTag.Child).Foreground = (Brush)FindResource("AccentText");
        }

        private void AlphaSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (alphaVal == null) return;
            cur.transparency = (int)alphaSlider.Value;
            alphaVal.Text = cur.transparency + "%";
            // 预览遮罩直接用 Theme.Apply 写入的 RootBg（与主窗口同一画刷），无需再单独算遮罩透明度
            Preview();
        }

        private void Preview()
        {
            (Owner as MainWindow)?.PreviewTheme(cur);
            ApplyWindowTheme(cur);
        }

        // ---------- 存储 ----------
        private void RefreshFolderText()
        {
            string p = string.IsNullOrWhiteSpace(cur.data_folder)
                ? "程序目录下的 " + Store.DefaultDataFolderName + " 文件夹（默认）" : cur.data_folder;
            folderText.Text = p;
            folderText.ToolTip = p;
        }

        private void BrowseBtn_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "选择每日速记的数据存放文件夹",
                ShowNewFolderButton = true
            };
            string start = string.IsNullOrWhiteSpace(cur.data_folder)
                ? Store.GetDataFolder(cur) : cur.data_folder;
            if (Directory.Exists(start)) dlg.SelectedPath = start;
            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                cur.data_folder = dlg.SelectedPath;
                RefreshFolderText();
            }
        }

        private void OpenFolderBtn_Click(object sender, RoutedEventArgs e)
        {
            string p = Store.GetDataFolder(cur);
            try { Process.Start(new ProcessStartInfo("explorer.exe", p) { UseShellExecute = true }); }
            catch
            {
                new ConfirmWindow(cur, "打开文件夹失败", okOnly: true) { Owner = this }.ShowDialog();
            }
        }

        // ---------- 编号规则 ----------
        private static List<NumberRule> CloneRules(List<NumberRule> src)
        {
            var list = new List<NumberRule>();
            if (src != null) foreach (var r in src) list.Add(NumberRule.Normalize(r.Clone()));
            if (list.Count == 0) list = NumberRule.DefaultRules();
            return list;
        }

        private NumberRule EditingRule
        {
            get
            {
                return editingIndex >= 0 && editingIndex < cur.number_rules.Count
                    ? cur.number_rules[editingIndex] : null;
            }
        }

        private void InitRules()
        {
            ruleVms.Clear();
            foreach (var r in cur.number_rules) ruleVms.Add(new RuleVm { Rule = r });
            ruleList.ItemsSource = ruleVms;
            if (ruleVms.Count > 0)
            {
                editingIndex = 0;
                ruleList.SelectedIndex = 0;
            }
            else editingIndex = -1;
            RefreshRuleEditor();
        }

        private void RefreshRuleList()
        {
            foreach (var vm in ruleVms) vm.Refresh();
        }

        private void RefreshRuleEditor()
        {
            var r = EditingRule;
            bool has = r != null;
            ruleNameBox.IsEnabled = has;
            templateBox.IsEnabled = has;
            startBox.IsEnabled = has;
            startMinus.IsEnabled = has;
            startPlus.IsEnabled = has;
            ruleDelete.IsEnabled = has && cur.number_rules.Count > 1;
            ruleToggle.IsEnabled = has;
            ruleToggle.Content = has && !r.enabled ? "启用此规则" : "停用此规则";
            ruleToggle.Foreground = has && !r.enabled
                ? (Brush)FindResource("BadgeText") : (Brush)FindResource("AccentText");
            ruleEnabledBadge.IsEnabled = has;
            ruleEnabledBadge.Content = has && r.enabled ? "● 已启用" : "○ 已停用";
            ruleEnabledBadge.Foreground = has && r.enabled
                ? (Brush)FindResource("BadgeText") : (Brush)FindResource("TextFaint");

            loading = true;
            ruleNameBox.Text = has ? r.name : "";
            templateBox.Text = has ? r.template : "";
            startBox.Text = has ? r.start.ToString() : "";
            templateHint.Text = "";
            loading = false;
            RefreshPreview();
        }

        private void RefreshPreview()
        {
            if (numberPreview == null) return;
            var r = EditingRule;
            numberPreview.Text = r == null ? "" : AutoNumber.Preview(r, 3);
        }

        private void RuleList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (loading) return;
            int idx = ruleList.SelectedIndex;
            if (idx < 0 || idx >= cur.number_rules.Count) { editingIndex = -1; RefreshRuleEditor(); return; }
            editingIndex = idx;
            RefreshRuleEditor();
        }

        private void RuleAdd_Click(object sender, RoutedEventArgs e)
        {
            var r = new NumberRule { name = "新规则", template = "{n}.", start = 1 };
            cur.number_rules.Add(r);
            ruleVms.Add(new RuleVm { Rule = r });
            editingIndex = cur.number_rules.Count - 1;
            ruleList.SelectedIndex = editingIndex;
            RefreshRuleEditor();
            ruleNameBox.Focus();
            ruleNameBox.SelectAll();
        }

        private void RuleToggle_Click(object sender, RoutedEventArgs e)
        {
            var r = EditingRule;
            if (r == null) return;
            r.enabled = !r.enabled;
            if (editingIndex >= 0 && editingIndex < ruleVms.Count) ruleVms[editingIndex].Refresh();
            RefreshRuleEditor();
            RefreshPreview();
        }

        private void RuleDelete_Click(object sender, RoutedEventArgs e)
        {
            if (editingIndex < 0 || cur.number_rules.Count <= 1) return;
            int removed = editingIndex;
            cur.number_rules.RemoveAt(removed);
            ruleVms.RemoveAt(removed);
            RefreshRuleList();
            int sel = Math.Max(0, Math.Min(removed - 1, cur.number_rules.Count - 1));
            ruleList.SelectedIndex = sel;
            editingIndex = sel;
            RefreshRuleEditor();
        }

        private void RuleNameBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (loading) return;
            var r = EditingRule;
            if (r == null) return;
            r.name = ruleNameBox.Text;
            if (editingIndex >= 0 && editingIndex < ruleVms.Count) ruleVms[editingIndex].Refresh();
        }

        private void TemplateBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (loading) return;
            var r = EditingRule;
            if (r == null) return;
            string t = templateBox.Text;
            if (!AutoNumber.IsValidTemplate(t))
            {
                templateHint.Text = "模板需包含 {n} 占位符，例如 {n}. 或 ({n})";
            }
            else
            {
                templateHint.Text = "";
                r.template = t;
                RefreshPreview();
                if (editingIndex >= 0 && editingIndex < ruleVms.Count) ruleVms[editingIndex].Refresh();
            }
        }

        private void StartMinus_Click(object sender, RoutedEventArgs e)
        {
            SetStart((EditingRule == null ? 1 : EditingRule.start) - 1);
        }

        private void StartPlus_Click(object sender, RoutedEventArgs e)
        {
            SetStart((EditingRule == null ? 1 : EditingRule.start) + 1);
        }

        private void SetStart(int v)
        {
            var r = EditingRule;
            if (r == null) return;
            r.start = Math.Max(1, Math.Min(9999, v)); // 起始数字最小为 1
            loading = true;
            startBox.Text = r.start.ToString();
            loading = false;
            RefreshPreview();
            if (editingIndex >= 0 && editingIndex < ruleVms.Count) ruleVms[editingIndex].Refresh();
        }

        private void StartBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (loading || startBox == null) return;
            var r = EditingRule;
            if (r == null) return;
            int v;
            if (int.TryParse(startBox.Text.Trim(), out v))
            {
                r.start = Math.Max(1, Math.Min(9999, v)); // 起始数字最小为 1
                RefreshPreview();
                if (editingIndex >= 0 && editingIndex < ruleVms.Count) ruleVms[editingIndex].Refresh();
            }
        }

        // ---------- 关于 / 更新 ----------
        private void Link_RequestNavigate(object sender, RequestNavigateEventArgs e)
        {
            try { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); }
            catch { }
            e.Handled = true;
        }

        private void CheckUpdateBtn_Click(object sender, RoutedEventArgs e)
        {
            checkUpdateBtn.IsEnabled = false;
            updateStatus.Text = "正在检查更新…";
            UpdateService.Check(ShowUpdateResult);
        }

        private void ShowUpdateResult()
        {
            if (updateStatus == null) return;
            checkUpdateBtn.IsEnabled = true;

            if (UpdateService.Error != null)
            {
                string err = UpdateService.Error;
                if (err.Contains("403")) err = "GitHub 更新源暂时无法访问（可能触发访问频率限制），请稍后再试";
                else if (err.Contains("404")) err = "更新源仓库不存在或暂无发布版本";
                updateStatus.Text = "检查失败：" + err;
                // 没有任何缓存时，链接仍指向 Releases 页面，用户可手动查看下载
                changelogList.ItemsSource = null;
                downloadUrl = null;
                updateLinkText.Text = "前往 Releases 页面";
                return;
            }
            if (!UpdateService.Checked)
            {
                updateStatus.Text = "尚未检查更新";
                return;
            }

            changelogList.ItemsSource = UpdateService.Items;
            if (UpdateService.HasNew && UpdateService.Items.Count > 0)
            {
                var latest = UpdateService.Items[0];
                downloadUrl = latest.SetupUrl;
                updateStatus.Text = "发现新版本 " + latest.Tag + "，当前版本 v" + UpdateService.DisplayVersion
                                    + "。可下载安装。";
                updateLinkText.Text = "下载更新";
            }
            else
            {
                downloadUrl = null;
                updateStatus.Text = "已是最新版本（v" + UpdateService.DisplayVersion + "）";
                updateLinkText.Text = "前往 Releases 页面";
            }

            // 网络失败、回退缓存时给出温和提示，保留更新日志与手动下载入口
            if (UpdateService.FromCache)
            {
                string hint = "更新源暂时无法连接，显示上次检查结果（" + UpdateService.CachedAt + "）";
                if (UpdateService.HasNew && UpdateService.Items.Count > 0)
                    hint += "：发现新版本 " + UpdateService.Items[0].Tag + "，可点下方链接下载";
                else
                    hint += "：上次检查已是最新版本";
                updateStatus.Text = hint + "；如需最新信息请稍后重试或前往 Releases 页面。";
                if (string.IsNullOrEmpty(downloadUrl))
                {
                    downloadUrl = null;
                    updateLinkText.Text = "前往 Releases 页面";
                }
            }
        }

        private void UpdateLink_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(downloadUrl))
            {
                UpdateService.OpenReleases();
                return;
            }
            var confirm = new ConfirmWindow(cur, "是否使用程序内下载并安装更新？\n\n「是」= 程序内下载；「否」= 打开浏览器下载")
            {
                Owner = this
            };
            if (confirm.ShowDialog() == true)
            {
                checkUpdateBtn.IsEnabled = false;
                updateStatus.Text = "正在下载…";
                string url = downloadUrl;
                Task.Run(() =>
                {
                    string path = UpdateService.Download(url, p =>
                        Dispatcher.BeginInvoke(new Action(() => updateStatus.Text = "正在下载 " + p + "%")));
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        checkUpdateBtn.IsEnabled = true;
                        if (path == null)
                        {
                            updateStatus.Text = "下载失败，已打开浏览器下载页";
                            UpdateService.OpenReleases();
                        }
                        else
                        {
                            updateStatus.Text = "下载完成，正在启动安装程序…";
                            try
                            {
                                Process.Start(new ProcessStartInfo(path)
                                {
                                    UseShellExecute = true,
                                    Arguments = "/CLOSEAPPLICATIONS /RESTARTAPPLICATIONS"
                                });
                            }
                            catch { updateStatus.Text = "安装程序启动失败：" + path; }
                        }
                    }));
                });
            }
            else
            {
                try
                {
                    Process.Start(new ProcessStartInfo(downloadUrl) { UseShellExecute = true });
                }
                catch { }
            }
        }

        // ---------- 底部按钮 ----------
        private void ResetBtn_Click(object sender, RoutedEventArgs e)
        {
            cur = new Store.Settings
            {
                theme = "acrylic", paper_color = "经典", transparency = 95,
                color_mode = Theme.Light, default_font = "", minimize_to_tray = true, data_folder = "",
                number_rules = NumberRule.DefaultRules(), active_rule = 0
            };
            rbAcrylic.IsChecked = true;
            SetColorModeRadio();
            traySwitch.IsChecked = true;
            alphaSlider.Value = 95;
            InitDefaultFontCombo();
            RefreshFolderText();
            InitRules();
            HighlightColor();
            SyncPage();
            Preview();
        }

        private void CancelBtn_Click(object sender, RoutedEventArgs e)
        {
            (Owner as MainWindow)?.PreviewTheme(orig);
            ApplyWindowTheme(orig);
            DialogResult = false;
            Close();
        }

        private void OkBtn_Click(object sender, RoutedEventArgs e)
        {
            Result = cur;
            DialogResult = true;
            Close();
        }
    }
}
