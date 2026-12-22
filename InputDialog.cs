using System.Windows;

namespace DailyNote
{
    /// <summary>通用单行文本输入对话框（便签命名/重命名用）。</summary>
    public partial class InputDialog : Window
    {
        public string InputText { get; private set; } = "";

        public InputDialog(string title, string label, string defaultValue = "")
        {
            InitializeComponent();
            titleText.Text = title ?? "输入";
            labelText.Text = label ?? "";
            inputBox.Text = defaultValue ?? "";
            Ui.UseCustomCaption(this, 38, false);
            SourceInitialized += (s, e) =>
            {
                Theme.Apply(new Store.Settings(), this);
                inputBox.Focus();
                inputBox.SelectAll();
            };
        }

        private void OkBtn_Click(object sender, RoutedEventArgs e)
        {
            InputText = inputBox.Text ?? "";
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
