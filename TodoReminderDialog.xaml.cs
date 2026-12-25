using System;
using System.Globalization;
using System.Windows;
using System.Windows.Input;

namespace DailyNote
{
    /// <summary>待办提醒时间设置对话框：选择日期与 24 小时制时间，可清除提醒。</summary>
    public partial class TodoReminderDialog : Window
    {
        /// <summary>返回的本地提醒时间 yyyy-MM-ddTHH:mm；取消时为空。</summary>
        public string RemindAt { get; private set; } = "";
        /// <summary>用户点击了「清除提醒」。</summary>
        public bool Cleared { get; private set; }

        public TodoReminderDialog(string text, string currentRemind)
        {
            InitializeComponent();
            string clean = (text ?? "").Trim();
            todoText.Text = string.IsNullOrEmpty(clean) ? "（未填写待办内容）" : "待办：" + clean;
            clearBtn.IsEnabled = !string.IsNullOrWhiteSpace(currentRemind);
            DateTime initial;
            if (!ParseRemind(currentRemind, out initial))
                initial = DefaultRemindTime();
            datePicker.SelectedDate = initial.Date;
            timeBox.Text = initial.ToString("HH:mm", CultureInfo.InvariantCulture);
            Ui.UseCustomCaption(this, 38, false);
            SourceInitialized += (s, e) =>
            {
                Theme.Apply(new Store.Settings(), this);
                timeBox.Focus();
                timeBox.SelectAll();
            };
        }

        
        private static DateTime DefaultRemindTime()
        {
            DateTime d = DateTime.Now.AddHours(1);
            int m = ((d.Minute + 4) / 5) * 5;
            d = new DateTime(d.Year, d.Month, d.Day, d.Hour, 0, 0).AddMinutes(m);
            return d;
        }

        public static bool ParseRemind(string s, out DateTime dt)
        {
            dt = default(DateTime);
            if (string.IsNullOrWhiteSpace(s)) return false;
            s = s.Trim();
            string[] formats = { "yyyy-MM-ddTHH:mm", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss" };
            return DateTime.TryParseExact(s, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt);
        }

        private void OkBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!datePicker.SelectedDate.HasValue)
            {
                errText.Text = "请选择提醒日期";
                return;
            }
            string t = (timeBox.Text ?? "").Trim().Replace('：', ':');
            DateTime tm;
            if (!DateTime.TryParseExact(t, new[] { "H:mm", "HH:mm" }, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out tm))
            {
                errText.Text = "时间格式应为 24 小时制，例如 18:30";
                timeBox.Focus();
                timeBox.SelectAll();
                return;
            }
            DateTime day = datePicker.SelectedDate.Value.Date;
            RemindAt = day.AddHours(tm.Hour).AddMinutes(tm.Minute).ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture);
            Cleared = false;
            DialogResult = true;
            Close();
        }

        private void ClearBtn_Click(object sender, RoutedEventArgs e)
        {
            RemindAt = "";
            Cleared = true;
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

        private void TimeBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { OkBtn_Click(sender, e); e.Handled = true; }
        }
    }
}