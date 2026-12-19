using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace DailyNote
{
    /// <summary>日历式日期切换窗口：只高亮有记录的日期且只允许跳转这些日期；始终提供「回到今日」。</summary>
    public partial class DateSwitchWindow : Window
    {
        public sealed class DayCell
        {
            public DateTime Date { get; set; }
            public int Day { get { return Date.Day; } }
            public bool HasRecord { get; set; }
            public bool IsToday { get { return Date.Date == DateTime.Today; } }
            public string Tip
            {
                get
                {
                    string week = "日一二三四五六"[(int)Date.DayOfWeek].ToString();
                    return Date.ToString("yyyy-MM-dd") + "  周" + week
                           + (HasRecord ? "  · 有记录，点击跳转" : "  · 无记录");
                }
            }
        }

        /// <summary>用户选中的日期；为空表示取消。</summary>
        public DateTime? SelectedDate { get; private set; }

        private readonly Store.Settings cfg;
        private readonly HashSet<DateTime> recorded = new HashSet<DateTime>();
        private DateTime viewMonth;
        private bool ready;

        public DateSwitchWindow(Store.Settings config, IEnumerable<DateTime> dates, DateTime? current = null)
        {
            InitializeComponent();
            cfg = config ?? new Store.Settings();
            SelectedDate = null;

            if (dates != null)
                foreach (DateTime d in dates) recorded.Add(d.Date);

            DateTime anchor = current ?? DateTime.Today;
            viewMonth = new DateTime(anchor.Year, anchor.Month, 1);
            BuildMonth();
            ready = true;

            Ui.UseCustomCaption(this, 38, false);
            SourceInitialized += (s, e) => Theme.Apply(cfg, this);
        }

        /// <summary>按当前 viewMonth 生成 6 行 × 7 列的日历格子（周日起）。</summary>
        private void BuildMonth()
        {
            monthTitle.Text = viewMonth.ToString("yyyy年 M月");

            DateTime first = viewMonth;
            DateTime start = first.AddDays(-(int)first.DayOfWeek);
            var cells = new List<DayCell>();
            for (int i = 0; i < 42; i++)
            {
                DateTime d = start.AddDays(i);
                cells.Add(new DayCell
                {
                    Date = d,
                    HasRecord = recorded.Contains(d.Date)
                });
            }
            dayGrid.ItemsSource = cells;
        }

        private void ShiftMonth(int delta)
        {
            viewMonth = viewMonth.AddMonths(delta);
            BuildMonth();
        }

        private void PrevMonth_Click(object sender, RoutedEventArgs e) { ShiftMonth(-1); }
        private void NextMonth_Click(object sender, RoutedEventArgs e) { ShiftMonth(1); }

        private void DayBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!ready) return;
            var cell = (sender as Button)?.DataContext as DayCell;
            if (cell == null || !cell.HasRecord) return;   // 无记录的日期不可跳转
            SelectedDate = cell.Date;
            DialogResult = true;
            Close();
        }

        private void TodayBtn_Click(object sender, RoutedEventArgs e)
        {
            SelectedDate = DateTime.Today;
            DialogResult = true;
            Close();
        }

        private void CancelBtn_Click(object sender, RoutedEventArgs e)
        {
            SelectedDate = null;
            DialogResult = false;
            Close();
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e)
        {
            SelectedDate = null;
            DialogResult = false;
            Close();
        }
    }
}
