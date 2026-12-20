using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace DailyNote
{
    /// <summary>空字符串 / null -> Collapsed，非空 -> Visible。用于按需隐藏徽章、下载链接等。</summary>
    public class EmptyToCollapseConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string s = value as string;
            return string.IsNullOrEmpty(s) ? Visibility.Collapsed : Visibility.Visible;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }
}
