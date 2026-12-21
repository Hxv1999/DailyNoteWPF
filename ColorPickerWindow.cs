using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DailyNote
{
    /// <summary>
    /// 主题化的自绘取色窗口：HSV 取色区 + 色相条 + 常用色板 + 十六进制输入。
    /// 用于替代 Windows 系统自带的旧版颜色对话框。
    /// </summary>
    public partial class ColorPickerWindow : Window
    {
        public Color SelectedColor { get; private set; }

        private double hue;
        private double sat;
        private double val;
        private bool updating;
        private bool dragging;

        private const double SvWidth = 248;
        private const double SvHeight = 144;

        public ColorPickerWindow(Color initial)
        {
            InitializeComponent();
            BuildSwatches();
            SetColor(initial);
        }

        private void BuildSwatches()
        {
            Style style = Application.Current.Resources["SwatchBtn"] as Style;
            foreach (string hex in MainWindow.PaletteColors)
            {
                var b = new Button { Style = style, Tag = hex, ToolTip = hex };
                b.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
                b.Click += Swatch_Click;
                swatches.Children.Add(b);
            }
        }

        private void Swatch_Click(object sender, RoutedEventArgs e)
        {
            var b = sender as Button;
            string hex = b == null ? null : b.Tag as string;
            if (!string.IsNullOrEmpty(hex))
                SetColor((Color)ColorConverter.ConvertFromString(hex));
        }

        private void SetColor(Color c)
        {
            RgbToHsv(c, out hue, out sat, out val);
            updating = true;
            hueSlider.Value = hue;
            updating = false;
            Refresh();
        }

        private void Refresh()
        {
            updating = true;
            svArea.Background = new SolidColorBrush(HsvToRgb(hue, 1, 1));
            SelectedColor = HsvToRgb(hue, sat, val);
            preview.Background = new SolidColorBrush(SelectedColor);
            hexBox.Text = "#" + SelectedColor.R.ToString("X2")
                                 + SelectedColor.G.ToString("X2")
                                 + SelectedColor.B.ToString("X2");
            svCursor.Margin = new Thickness(sat * SvWidth - 6, (1 - val) * SvHeight - 6, 0, 0);
            updating = false;
        }

        private void SvArea_MouseDown(object sender, MouseButtonEventArgs e)
        {
            dragging = true;
            svArea.CaptureMouse();
            UpdateSv(e.GetPosition(svArea));
        }

        private void SvArea_MouseMove(object sender, MouseEventArgs e)
        {
            if (dragging) UpdateSv(e.GetPosition(svArea));
        }

        private void SvArea_MouseUp(object sender, MouseButtonEventArgs e)
        {
            dragging = false;
            if (svArea.IsMouseCaptured) svArea.ReleaseMouseCapture();
        }

        private void UpdateSv(Point p)
        {
            sat = Math.Max(0, Math.Min(1, p.X / SvWidth));
            val = Math.Max(0, Math.Min(1, 1 - p.Y / SvHeight));
            Refresh();
        }

        private void HueSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (updating) return;
            hue = e.NewValue;
            Refresh();
        }

        private void HexBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (updating) return;
            string t = (hexBox.Text ?? "").Trim();
            if (!t.StartsWith("#")) t = "#" + t;
            if (t.Length != 7 || !t.Skip(1).All(Uri.IsHexDigit)) return;
            SetColor((Color)ColorConverter.ConvertFromString(t));
        }

        private void Title_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed) DragMove();
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
            Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        // ---------- RGB <-> HSV ----------
        private static void RgbToHsv(Color c, out double h, out double s, out double v)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b));
            double min = Math.Min(r, Math.Min(g, b));
            double d = max - min;
            h = 0;
            if (d > 0)
            {
                if (max == r) h = 60 * (((g - b) / d) % 6);
                else if (max == g) h = 60 * ((b - r) / d + 2);
                else h = 60 * ((r - g) / d + 4);
                if (h < 0) h += 360;
            }
            s = max <= 0 ? 0 : d / max;
            v = max;
        }

        private static Color HsvToRgb(double h, double s, double v)
        {
            h = ((h % 360) + 360) % 360;
            double c = v * s;
            double x = c * (1 - Math.Abs((h / 60) % 2 - 1));
            double m = v - c;
            double r, g, b;
            if (h < 60) { r = c; g = x; b = 0; }
            else if (h < 120) { r = x; g = c; b = 0; }
            else if (h < 180) { r = 0; g = c; b = x; }
            else if (h < 240) { r = 0; g = x; b = c; }
            else if (h < 300) { r = x; g = 0; b = c; }
            else { r = c; g = 0; b = x; }
            return Color.FromRgb(
                (byte)Math.Round((r + m) * 255),
                (byte)Math.Round((g + m) * 255),
                (byte)Math.Round((b + m) * 255));
        }
    }
}
