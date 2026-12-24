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
        public bool DataImported { get; private set; }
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
                sync_creator = cfg.sync_creator ?? "",
                sync_key = cfg.sync_key ?? "",
                number_rules = CloneRules(cfg.number_rules),
                active_rule = cfg.active_rule,
                app_lock_enabled = cfg.app_lock_enabled,
                app_lock_salt = cfg.app_lock_salt ?? "",
                app_lock_hash = cfg.app_lock_hash ?? "",
                autolock_minutes = Store.Settings.NormalizeAutoLock(cfg.autolock_minutes)
            };

            rbPaper.IsChecked = cur.theme == "paper";
            rbAcrylic.IsChecked = cur.theme == "acrylic";
            SetColorModeRadio();
            traySwitch.IsChecked = cur.minimize_to_tray;
            alphaSlider.Value = cur.transparency;
            InitDefaultFontCombo();
            if (keyBox != null) keyBox.Text = cur.sync_key ?? "";
            if (verifyText != null)
            {
                if (!string.IsNullOrWhiteSpace(cur.sync_key))
                    verifyText.Text = string.IsNullOrWhiteSpace(cur.sync_creator)
                        ? "已填写访问密钥，点「验证密钥」可在当前文件夹中识别同步账号（创建人）。"
                        : "当前同步账号（创建人）：" + cur.sync_creator + "（按访问密钥自动识别）。修改密钥或数据文件夹后请重新点「验证密钥」。";
                else
                    verifyText.Text = "请填写飞牛端「设置 → 数据 → 访问密钥」中的 24 位密钥，点「验证密钥」自动识别同步账号（创建人）。";
            }
            Ui.UseCustomCaption(this, 38, false);
            SourceInitialized += (s, e) => ApplyWindowTheme(cur);
            RefreshFolderText();
            BuildColorGrid();
            InitRules();
            lockSwitch.IsChecked = cur.app_lock_enabled && !string.IsNullOrEmpty(cur.app_lock_hash);
            if (autoLockBox != null) autoLockBox.Text = cur.autolock_minutes.ToString();
            RefreshLockUI();
            SyncPage();

            aboutVersion.Text = "版本 " + UpdateService.DisplayVersion + " · WPF";
            loading = false;
        }

        // ---------- 分类导航 ----------
        private void Nav_Checked(object sender, RoutedEventArgs e)
        {
            if (loading) return;
            pageAppearance.Visibility = navAppearance.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            pageSecurity.Visibility = navSecurity.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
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
            string p;
            try { p = Store.GetDataFolder(cur); }
            catch { p = string.IsNullOrWhiteSpace(cur.data_folder) ? "程序目录下的 " + Store.DefaultDataFolderName + " 文件夹（默认）" : cur.data_folder; }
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

        private void VerifyBtn_Click(object sender, RoutedEventArgs e)
        {
            cur.sync_key = Store.NormalizeKey(keyBox != null ? keyBox.Text : "");
            if (cur.sync_key.Length == 0)
            {
                verifyText.Text = "请先填写飞牛端显示的 24 位访问密钥，再点「验证密钥」。";
                keyBox.Focus();
                return;
            }
            if (!Store.IsValidSyncKey(cur.sync_key))
            {
                verifyText.Text = "访问密钥格式不正确：应为 24 位字母与数字（区分大小写），请从飞牛端完整复制。";
                keyBox.Focus();
                return;
            }
            var r = Store.CheckKeyInFolder(cur);
            if (r.matched > 0 && !string.IsNullOrEmpty(r.creator))
            {
                cur.sync_creator = r.creator;
                string msg = "✔ 密钥验证通过：已识别同步账号（创建人）" + r.creator + "，当前文件夹有 " + r.matched + " 个密钥一致的文件。点「确定」保存后生效。";
                if (r.legacy > 0) msg += "另有 " + r.legacy + " 个旧版无密钥指纹文件（用飞牛端 1.0.10 打开一次会自动补写）。";
                if (r.mismatched > 0) msg += "另有 " + r.mismatched + " 个其他密钥的文件将被忽略。";
                verifyText.Text = msg;
            }
            else if (r.mismatched > 0)
            {
                cur.sync_creator = "";
                verifyText.Text = "密钥不匹配：当前文件夹有 " + r.mismatched + " 个文件的密钥与所填密钥不一致，无法识别加载。请核对是否复制了其他飞牛账号的密钥，或文件夹是否指向了其他账号的同步目录。";
            }
            else if (r.legacy > 0)
            {
                verifyText.Text = "文件夹中只有 " + r.legacy + " 个旧版无密钥指纹的文件：请先用飞牛端 1.0.10 打开一次每日速记（会自动补写密钥指纹并同步到共享文件夹），再点「验证密钥」。";
            }
            else if (!string.IsNullOrEmpty(r.error))
            {
                verifyText.Text = "验证失败：" + r.error;
            }
            else
            {
                verifyText.Text = "该文件夹中没有找到 .hx 速记文件：请确认数据存放文件夹已指向飞牛端的「共享同步文件夹」，且飞牛端已同步生成文件（如 用户名_2026-12-24.hx）。";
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

        // ---------- 安全 / 应用锁 ----------
        private void RefreshLockUI()
        {
            if (pinStateText == null) return;
            bool has = !string.IsNullOrEmpty(cur.app_lock_hash);
            pinStateText.Text = has ? "PIN 码已设置" : "尚未设置 PIN 码";
            setPinBtn.Content = has ? "修改 PIN" : "设置 PIN";
        }

        private string PromptPin(string title, string label)
        {
            var dlg = new InputDialog(title, label, "", true) { Owner = this };
            return dlg.ShowDialog() == true ? dlg.InputText : null;
        }

        private static bool IsValidPin(string pin)
        {
            if (string.IsNullOrEmpty(pin) || pin.Length < 4 || pin.Length > 8) return false;
            foreach (char c in pin) if (c < '0' || c > '9') return false;
            return true;
        }

        private bool PromptNewPin()
        {
            while (true)
            {
                string p1 = PromptPin("设置应用锁 PIN", "请输入 4-8 位数字 PIN 码");
                if (p1 == null) return false;
                if (!IsValidPin(p1))
                {
                    new ConfirmWindow(cur, "PIN 码需为 4-8 位数字", okOnly: true) { Owner = this }.ShowDialog();
                    continue;
                }
                string p2 = PromptPin("确认 PIN 码", "请再次输入 PIN 码");
                if (p2 == null) return false;
                if (p2 != p1)
                {
                    new ConfirmWindow(cur, "两次输入的 PIN 不一致", okOnly: true) { Owner = this }.ShowDialog();
                    continue;
                }
                cur.app_lock_salt = DnCrypto.RandomSaltHex(8);
                cur.app_lock_hash = DnCrypto.Sha256Hex(cur.app_lock_salt + ":" + p1);
                cur.app_lock_enabled = true;
                return true;
            }
        }

        private void LockSwitch_Changed(object sender, RoutedEventArgs e)
        {
            if (loading) return;
            if (lockSwitch.IsChecked == true)
            {
                if (string.IsNullOrEmpty(cur.app_lock_hash))
                {
                    if (!PromptNewPin())
                    {
                        lockSwitch.IsChecked = false;
                        cur.app_lock_enabled = false;
                        RefreshLockUI();
                        return;
                    }
                }
                cur.app_lock_enabled = true;
            }
            else cur.app_lock_enabled = false;
            RefreshLockUI();
        }

        private void SetPinBtn_Click(object sender, RoutedEventArgs e)
        {
            if (PromptNewPin())
            {
                lockSwitch.IsChecked = true;
                cur.app_lock_enabled = true;
                RefreshLockUI();
            }
        }

        // ---------- 数据备份 ----------
        private void ExportBackupBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var dlg = new Microsoft.Win32.SaveFileDialog
                {
                    Title = "导出每日速记备份",
                    Filter = "每日速记备份 (*.dnbak)|*.dnbak|JSON 文件 (*.json)|*.json",
                    FileName = "每日速记备份_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".dnbak"
                };
                if (dlg.ShowDialog(this) != true) return;
                string json = Store.ExportBackup(cur);
                File.WriteAllText(dlg.FileName, json, new System.Text.UTF8Encoding(false));
                backupStatusText.Text = "已导出备份：" + dlg.FileName;
                new ConfirmWindow(cur, "备份已导出：\n" + dlg.FileName, okOnly: true) { Owner = this }.ShowDialog();
            }
            catch (Exception ex)
            {
                backupStatusText.Text = "导出失败：" + ex.Message;
                new ConfirmWindow(cur, "导出失败：" + ex.Message, okOnly: true) { Owner = this }.ShowDialog();
            }
        }

        private void ImportBackupBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var dlg = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "导入每日速记备份",
                    Filter = "每日速记备份 (*.dnbak;*.json)|*.dnbak;*.json|所有文件 (*.*)|*.*"
                };
                if (dlg.ShowDialog(this) != true) return;
                string json = File.ReadAllText(dlg.FileName, System.Text.Encoding.UTF8);
                var res = Store.ImportBackup(cur, json);
                if (!string.IsNullOrEmpty(res.error))
                {
                    backupStatusText.Text = "导入失败：" + res.error;
                    new ConfirmWindow(cur, "导入失败：" + res.error, okOnly: true) { Owner = this }.ShowDialog();
                    return;
                }
                DataImported = true;
                string msg = "导入完成：速记新增 " + res.added + " 篇、更新 " + res.updated + " 篇、跳过 " + res.skipped +
                             " 篇；便签新增 " + res.stickyAdded + " 个、更新 " + res.stickyUpdated + " 个。";
                backupStatusText.Text = msg;
                new ConfirmWindow(cur, msg, okOnly: true) { Owner = this }.ShowDialog();
            }
            catch (Exception ex)
            {
                backupStatusText.Text = "导入失败：" + ex.Message;
                new ConfirmWindow(cur, "导入失败：" + ex.Message, okOnly: true) { Owner = this }.ShowDialog();
            }
        }

        // ---------- 底部按钮 ----------
        private void ResetBtn_Click(object sender, RoutedEventArgs e)
        {
            cur = new Store.Settings
            {
                theme = "acrylic", paper_color = "经典", transparency = 95,
                color_mode = Theme.Light, default_font = "", minimize_to_tray = true, data_folder = "",
                sync_creator = "", sync_key = "",
                number_rules = NumberRule.DefaultRules(), active_rule = 0
            };
            if (keyBox != null) keyBox.Text = "";
            if (verifyText != null)
                verifyText.Text = "请填写飞牛端「设置 → 数据 → 访问密钥」中的 24 位密钥，点「验证密钥」自动识别同步账号（创建人）。";
            rbAcrylic.IsChecked = true;
            SetColorModeRadio();
            traySwitch.IsChecked = true;
            alphaSlider.Value = 95;
            InitDefaultFontCombo();
            RefreshFolderText();
            InitRules();
            lockSwitch.IsChecked = false;
            if (autoLockBox != null) autoLockBox.Text = "5";
            RefreshLockUI();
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
            cur.sync_key = Store.NormalizeKey(keyBox != null ? keyBox.Text : "");
            if (cur.sync_key.Length > 0 && !Store.IsValidSyncKey(cur.sync_key))
            {
                new ConfirmWindow(cur, "访问密钥应为 24 位字母与数字（区分大小写），请从飞牛端「设置 → 数据 → 访问密钥」完整复制。", okOnly: true) { Owner = this }.ShowDialog();
                if (keyBox != null) keyBox.Focus();
                return;
            }
            string oldVerifier = Store.KeyVerifier(orig.sync_key ?? "");
            string newVerifier = Store.KeyVerifier(cur.sync_key);
            if (cur.sync_key.Length > 0)
            {
                // 按密钥自动识别同步账号（创建人）；换密钥后若当前文件夹没有匹配文件，清空旧创建人避免按错误前缀读写
                var chk = Store.CheckKeyInFolder(cur);
                if (chk.matched > 0 && !string.IsNullOrEmpty(chk.creator))
                    cur.sync_creator = chk.creator;
                else if (!string.Equals(oldVerifier, newVerifier, StringComparison.OrdinalIgnoreCase))
                    cur.sync_creator = "";
            }
            else if (!string.Equals(oldVerifier, newVerifier, StringComparison.OrdinalIgnoreCase))
            {
                // 清空密钥：回到不校验的兼容模式，不再使用旧创建人前缀
                cur.sync_creator = "";
            }
            if (cur.app_lock_enabled && string.IsNullOrEmpty(cur.app_lock_hash)) cur.app_lock_enabled = false;
            // 离开后自动锁定：最小 1 分钟，默认 5 分钟；非法输入回退 5
            int am;
            if (autoLockBox == null || !int.TryParse((autoLockBox.Text ?? "").Trim(), out am)) am = 5;
            if (am < 1) am = 1;
            if (am > 1440) am = 1440;
            cur.autolock_minutes = am;
            Result = cur;
            DialogResult = true;
            Close();
        }
    }
}
