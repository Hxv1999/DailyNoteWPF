using System.Windows;

namespace DailyNote
{
    /// <summary>通用单行文本输入对话框（便签命名/重命名用）。</summary>
    public partial class InputDialog : Window
    {
        public string InputText { get; private set; } = "";
        private readonly bool passwordMode;

        public InputDialog(string title, string label, string defaultValue = "", bool password = false)
        {
            InitializeComponent();
            passwordMode = password;
            titleText.Text = title ?? "输入";
            labelText.Text = label ?? "";
            if (password)
            {
                inputBox.Visibility = Visibility.Collapsed;
                pwdBox.Visibility = Visibility.Visible;
                pwdBox.Password = defaultValue ?? "";
            }
            else inputBox.Text = defaultValue ?? "";
            Ui.UseCustomCaption(this, 38, false);
            SourceInitialized += (s, e) =>
            {
                Theme.Apply(new Store.Settings(), this);
                if (password) { pwdBox.Focus(); pwdBox.SelectAll(); }
                else { inputBox.Focus(); inputBox.SelectAll(); }
            };
        }

        private void OkBtn_Click(object sender, RoutedEventArgs e)
        {
            InputText = passwordMode ? (pwdBox.Password ?? "") : (inputBox.Text ?? "");
            DialogResult = true;
            Close();
        }

        private void CancelBtn_Click(object sender, RoutedEventArgs e)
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
