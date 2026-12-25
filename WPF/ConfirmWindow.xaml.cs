using System.Windows;

namespace DailyNote
{
    /// <summary>与主界面同风格的确认窗口：支持深色模式与亚克力/类纸外观。</summary>
    public partial class ConfirmWindow : Window
    {
        private readonly Store.Settings cfg;

        public ConfirmWindow(Store.Settings config, string message, bool okOnly = false)
        {
            InitializeComponent();
            cfg = config ?? new Store.Settings();
            messageText.Text = message ?? "";

            if (okOnly)
            {
                yesBtn.Visibility = Visibility.Collapsed;
                noBtn.Content = "确定";
                noBtn.IsDefault = true;
                noBtn.Width = 86;
            }

            Ui.UseCustomCaption(this, 38, false);
            SourceInitialized += (s, e) => Theme.Apply(cfg, this);
        }

        private void YesBtn_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
            Close();
        }

        private void NoBtn_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
