using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace DailyNote
{
    /// <summary>意见反馈窗口：填写后直接提交到 GitHub Issues；未配置通道时回退到浏览器预填页面。</summary>
    public partial class FeedbackWindow : Window
    {
        private readonly Store.Settings cfg;
        private bool submitting;
        private bool submitted;
        private string lastIssueUrl = "";

        public FeedbackWindow(Store.Settings config)
        {
            InitializeComponent();
            cfg = config ?? new Store.Settings();
            bool direct = FeedbackService.HasDirectChannel;
            introText.Text = direct
                ? "填写后直接提交到作者的 GitHub Issues，无需注册或登录 GitHub；带 * 为必填，请勿填写密码等敏感信息。"
                : "当前未配置免登录提交通道：提交时会自动在浏览器打开已填好的 GitHub 新建 Issue 页面（需登录 GitHub 后点提交），也可以直接复制内容发给作者。带 * 为必填。";

            Ui.UseCustomCaption(this, 38, false);
            SourceInitialized += (s, e) => Theme.Apply(cfg, this);
            Loaded += (s, e) => { try { descBox.Focus(); } catch { } };
        }

        private string CurrentType()
        {
            if (typeFeature.IsChecked == true) return "feature";
            if (typeOther.IsChecked == true) return "other";
            return "bug";
        }

        private FeedbackInput BuildInput(bool includeDiag)
        {
            string meta = "";
            if (includeDiag && diagCheck.IsChecked == true)
            {
                string os = "";
                try { os = System.Runtime.InteropServices.RuntimeInformation.OSDescription; } catch { os = Environment.OSVersion.VersionString; }
                string arch = "";
                try { arch = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(); } catch { }
                meta = "应用版本：" + UpdateService.DisplayVersion + "（Windows 桌面版）\n" +
                       "系统：" + os + (arch.Length > 0 ? " / " + arch : "") + "\n" +
                       "时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            }
            return new FeedbackInput
            {
                Type = CurrentType(),
                Title = (titleBox.Text ?? "").Trim(),
                Description = (descBox.Text ?? "").Trim(),
                Contact = (contactBox.Text ?? "").Trim(),
                Meta = meta,
            };
        }

        private void SetStatus(string text, string kind)
        {
            statusText.Text = text ?? "";
            string key = kind == "err" ? "Danger" : kind == "ok" ? "AccentText" : "TextMuted";
            try { statusText.Foreground = (Brush)FindResource(key); } catch { }
        }

        private void SetBusy(bool busy)
        {
            submitting = busy;
            submitBtn.IsEnabled = !busy && !submitted;
            cancelBtn.IsEnabled = !busy;
            githubBtn.IsEnabled = !busy;
            copyBtn.IsEnabled = !busy;
            submitBtn.Content = busy ? "提交中…" : (submitted ? "已提交" : "提交反馈");
        }

        private static void OpenUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }

        private void DescBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            if (descCountText == null || descBox == null) return;
            descCountText.Text = descBox.Text.Length + " / 2000";
            if (submitted && !submitting)
            {
                submitted = false;
                issueLinkBlock.Visibility = Visibility.Collapsed;
                submitBtn.IsEnabled = true;
                submitBtn.Content = "提交反馈";
            }
        }

        private async void SubmitBtn_Click(object sender, RoutedEventArgs e)
        {
            if (submitting) return;
            var input = BuildInput(true);
            if (input.Description.Length < 2)
            {
                SetStatus("请先填写详细描述（至少 2 个字）。", "err");
                try { descBox.Focus(); } catch { }
                return;
            }
            SetBusy(true);
            issueLinkBlock.Visibility = Visibility.Collapsed;
            SetStatus("正在提交到 GitHub…", "muted");

            FeedbackResult result;
            try { result = await FeedbackService.SubmitAsync(input); }
            catch (Exception ex) { result = new FeedbackResult { Error = "提交失败：" + ex.Message }; }

            if (result.Ok)
            {
                submitted = true;
                lastIssueUrl = result.IssueUrl ?? "";
                SetBusy(false);
                if (result.IssueNumber > 0)
                    SetStatus("反馈已提交到 GitHub Issues（#" + result.IssueNumber + "），感谢你的反馈！", "ok");
                else
                    SetStatus("反馈已提交到 GitHub Issues，感谢你的反馈！", "ok");
                if (!string.IsNullOrEmpty(lastIssueUrl))
                {
                    issueLink.Inlines.Clear();
                    issueLink.Inlines.Add(new Run("在浏览器中查看这条反馈（#" + (result.IssueNumber > 0 ? result.IssueNumber.ToString() : "Issue") + "）"));
                    issueLinkBlock.Visibility = Visibility.Visible;
                }
                return;
            }

            SetBusy(false);
            if (result.Fallback)
            {
                string url = FeedbackService.BuildPrefillUrl(input);
                SetStatus("当前未配置免登录提交通道，已在浏览器打开预填好的 GitHub 新建 Issue 页面；如未弹出，请点左下角「在 GitHub 网页提交」。", "muted");
                OpenUrl(url);
                return;
            }
            string msg = string.IsNullOrWhiteSpace(result.Error) ? "提交失败，请稍后重试" : result.Error;
            SetStatus(msg + "。也可以点左下角「在 GitHub 网页提交」或复制内容反馈。", "err");
        }

        private void GithubBtn_Click(object sender, RoutedEventArgs e)
        {
            var input = BuildInput(true);
            if (input.Description.Length < 2)
            {
                SetStatus("请先填写详细描述（至少 2 个字）。", "err");
                try { descBox.Focus(); } catch { }
                return;
            }
            OpenUrl(FeedbackService.BuildPrefillUrl(input));
            SetStatus("已在浏览器打开 GitHub 新建 Issue 页面：确认标题和内容后点击 Create issue 即可（需登录 GitHub）。", "muted");
        }

        private void CopyBtn_Click(object sender, RoutedEventArgs e)
        {
            var input = BuildInput(true);
            if (input.Description.Length < 2)
            {
                SetStatus("请先填写详细描述（至少 2 个字）。", "err");
                try { descBox.Focus(); } catch { }
                return;
            }
            string text = "【" + FeedbackService.TypeLabel(input.Type) + "】" + FeedbackService.FullTitle(input) + "\n\n" +
                          FeedbackService.BuildIssueBody(input);
            try
            {
                Clipboard.SetText(text);
                SetStatus("已复制反馈内容，可以粘贴到 GitHub Issues 或发给作者。", "ok");
            }
            catch
            {
                SetStatus("复制失败，请重试或手动复制输入框内容。", "err");
            }
        }

        private void IssueLink_Click(object sender, RoutedEventArgs e)
        {
            OpenUrl(lastIssueUrl);
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e)
        {
            if (submitting) return;
            Close();
        }
    }
}