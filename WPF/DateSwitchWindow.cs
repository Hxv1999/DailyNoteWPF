using System;
using System.Collections.Generic;
using System.Linq;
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
            public bool Selectable { get; set; }   // 是否可点击（调整时间模式下任意日期可选）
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

        /// <summary>年月筛选下拉项：0 表示“全部”。</summary>
        public sealed class FilterItem
        {
            public int Value { get; set; }
            public string Label { get; set; }
            public override string ToString() { return Label; }
        }

        /// <summary>用户选中的日期；为空表示取消。</summary>
        public DateTime? SelectedDate { get; private set; }

        /// <summary>是否允许选择没有记录的日期（调整时间时需要）。</summary>
        private readonly bool allowAnyDate;

        /// <summary>当前年月快速筛选，0 表示全部；关闭窗口后回传给主窗口。</summary>
        public int FilterYear { get; private set; }
        public int FilterMonth { get; private set; }

        private readonly Store.Settings cfg;
        private readonly HashSet<DateTime> recorded = new HashSet<DateTime>();
        private DateTime viewMonth;
        private bool ready;
        private bool suppressCombo;

        public DateSwitchWindow(Store.Settings config, IEnumerable<DateTime> dates, DateTime? current = null,
                                int filterYear = 0, int filterMonth = 0, bool allowAnyDate = false)
        {
            InitializeComponent();
            cfg = config ?? new Store.Settings();
            this.allowAnyDate = allowAnyDate;
            SelectedDate = null;
            FilterYear = filterYear > 0 ? filterYear : 0;
            FilterMonth = filterMonth >= 1 && filterMonth <= 12 ? filterMonth : 0;

            if (dates != null)
                foreach (DateTime d in dates) recorded.Add(d.Date);

            // 打开切换日期窗口时始终定位到当年当月，而不是上次查看的日期。
            DateTime anchor = DateTime.Today;
            viewMonth = new DateTime(anchor.Year, anchor.Month, 1);

            InitFilterCombos();
            BuildMonth();
            ready = true;

            Ui.UseCustomCaption(this, 38, false);
            SourceInitialized += (s, e) => Theme.Apply(cfg, this);
        }

        /// <summary>初始化年月下拉：年份从有记录的日期+当前视图抽取，月份固定 1~12，均带“全部”。</summary>
        private void InitFilterCombos()
        {
            suppressCombo = true;
            var years = new[] { 0 }.Concat(recorded.Select(d => d.Year))
                                   .Concat(new[] { viewMonth.Year })
                                   .Distinct()
                                   .OrderByDescending(y => y)
                                   .ToList();
            // 0（全部）放在最前，年份倒序
            years.Remove(0);
            var yearItems = new List<FilterItem> { new FilterItem { Value = 0, Label = "全部年份" } };
            yearItems.AddRange(years.Select(y => new FilterItem { Value = y, Label = y + "年" }));
            yearCombo.ItemsSource = yearItems;

            var monthItems = new List<FilterItem> { new FilterItem { Value = 0, Label = "全年" } };
            for (int m = 1; m <= 12; m++)
                monthItems.Add(new FilterItem { Value = m, Label = m + "月" });
            monthCombo.ItemsSource = monthItems;

            yearCombo.SelectedItem = yearItems.FirstOrDefault(x => x.Value == FilterYear) ?? yearItems[0];
            monthCombo.SelectedItem = monthItems.FirstOrDefault(x => x.Value == FilterMonth) ?? monthItems[0];
            suppressCombo = false;
        }

        private void SyncCombosToViewMonth()
        {
            suppressCombo = true;
            FilterYear = viewMonth.Year;
            FilterMonth = viewMonth.Month;
            var years = yearCombo.ItemsSource as IEnumerable<FilterItem>;
            var months = monthCombo.ItemsSource as IEnumerable<FilterItem>;
            if (years != null)
                yearCombo.SelectedItem = years.FirstOrDefault(x => x.Value == FilterYear);
            if (months != null)
                monthCombo.SelectedItem = months.FirstOrDefault(x => x.Value == FilterMonth);
            suppressCombo = false;
        }

        private void FilterCombo_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!ready || suppressCombo) return;
            var yi = yearCombo.SelectedItem as FilterItem;
            var mi = monthCombo.SelectedItem as FilterItem;
            FilterYear = yi == null ? 0 : yi.Value;
            FilterMonth = mi == null ? 0 : mi.Value;
            int y = FilterYear > 0 ? FilterYear : viewMonth.Year;
            int m = FilterMonth > 0 ? FilterMonth : viewMonth.Month;
            viewMonth = new DateTime(y, m, 1);
            BuildMonth();
        }

        /// <summary>按当前 viewMonth 生成 6 行 × 7 列的日历格子（周日起）。</summary>
        private void BuildMonth()
        {
            DateTime first = viewMonth;
            DateTime start = first.AddDays(-(int)first.DayOfWeek);
            var cells = new List<DayCell>();
            for (int i = 0; i < 42; i++)
            {
                DateTime d = start.AddDays(i);
                cells.Add(new DayCell
                {
                    Date = d,
                    HasRecord = recorded.Contains(d.Date),
                    Selectable = allowAnyDate || recorded.Contains(d.Date)
                });
            }
            dayGrid.ItemsSource = cells;
        }

        private void ShiftMonth(int delta)
        {
            viewMonth = viewMonth.AddMonths(delta);
            BuildMonth();
            SyncCombosToViewMonth();
        }

        private void PrevMonth_Click(object sender, RoutedEventArgs e) { ShiftMonth(-1); }
        private void NextMonth_Click(object sender, RoutedEventArgs e) { ShiftMonth(1); }

        private void DayBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!ready) return;
            var cell = (sender as Button)?.DataContext as DayCell;
            if (cell == null) return;
            if (!allowAnyDate && !cell.HasRecord) return;   // 默认无记录的日期不可跳转；调整时间时允许任意日期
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
