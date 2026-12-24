// 编辑器内音频条：播放 / 暂停、拖动进度、显示时间、删除。
// 音频字节以 data URI 存在 .hx 的 html 里（与飞牛 Web 端 <span class="dn-audio" data-src="data:audio/..."> 互通），
// 播放时写到临时文件交给 MediaPlayer。
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace DailyNote
{
    public class AudioBar : Border
    {
        public string DataUri { get; private set; }
        public string AudioName { get; private set; }

        private MediaPlayer player;
        private Slider slider;
        private TextBlock timeText;
        private Button playBtn;
        private DispatcherTimer timer;
        private bool dragging;
        private bool suppressSlider;
        private static AudioBar current;
        private InlineUIContainer boundContainer;

        /// <summary>绑定所在 InlineUIContainer，删除时据此从段落移除。</summary>
        public void BindContainer(InlineUIContainer c) { boundContainer = c; }

        public AudioBar(string dataUri, string name)
        {
            DataUri = dataUri ?? "";
            AudioName = string.IsNullOrWhiteSpace(name) ? "音频" : name;
            Width = 340;
            Height = 34;
            CornerRadius = new CornerRadius(9);
            BorderThickness = new Thickness(1);
            Padding = new Thickness(7, 2, 6, 2);
            Margin = new Thickness(2, 3, 2, 3);
            VerticalAlignment = VerticalAlignment.Center;
            SetResourceReference(BackgroundProperty, "CardBg");
            SetResourceReference(BorderBrushProperty, "Divider");
            Cursor = Cursors.Arrow;

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // play
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // name
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) }); // seek
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // time
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // delete

            playBtn = new Button
            {
                Content = "▶", Width = 24, Height = 24, Padding = new Thickness(0),
                BorderThickness = new Thickness(0), Background = Brushes.Transparent,
                Cursor = Cursors.Hand, Focusable = false, ToolTip = "播放 / 暂停"
            };
            playBtn.SetResourceReference(Control.ForegroundProperty, "AccentText");
            playBtn.Click += (s, e) => TogglePlay();
            Grid.SetColumn(playBtn, 0);
            grid.Children.Add(playBtn);

            var nameText = new TextBlock
            {
                Text = "🎵 " + AudioName, FontSize = 11.5, Margin = new Thickness(4, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
            };
            nameText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            Grid.SetColumn(nameText, 1);
            grid.Children.Add(nameText);

            slider = new Slider
            {
                Minimum = 0, Maximum = 1000, Value = 0, VerticalAlignment = VerticalAlignment.Center,
                IsMoveToPointEnabled = true, Margin = new Thickness(0, 0, 4, 0), Focusable = false
            };
            slider.PreviewMouseLeftButtonDown += (s, e) => { dragging = true; };
            slider.PreviewMouseLeftButtonUp += (s, e) => { dragging = false; SeekToSlider(); };
            slider.LostMouseCapture += (s, e) => { if (dragging) { dragging = false; SeekToSlider(); } };
            slider.ValueChanged += (s, e) => { if (dragging && !suppressSlider) SeekToSlider(); };
            Grid.SetColumn(slider, 2);
            grid.Children.Add(slider);

            timeText = new TextBlock
            {
                Text = "0:00", FontSize = 10.5, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0), MinWidth = 34, TextAlignment = TextAlignment.Right
            };
            timeText.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
            Grid.SetColumn(timeText, 3);
            grid.Children.Add(timeText);

            var delBtn = new Button
            {
                Content = "✕", Width = 20, Height = 20, Padding = new Thickness(0),
                BorderThickness = new Thickness(0), Background = Brushes.Transparent,
                Cursor = Cursors.Hand, Focusable = false, ToolTip = "删除音频"
            };
            delBtn.SetResourceReference(Control.ForegroundProperty, "TextMuted");
            delBtn.Click += (s, e) => RemoveSelf();
            Grid.SetColumn(delBtn, 4);
            grid.Children.Add(delBtn);

            Child = grid;
            LoadMedia();
            Unloaded += (s, e) => Cleanup();
        }

        private static string ExtForMime(string mime, string name)
        {
            mime = (mime ?? "").ToLowerInvariant();
            if (mime.Contains("mpeg") || mime.Contains("mp3")) return ".mp3";
            if (mime.Contains("wav")) return ".wav";
            if (mime.Contains("ogg") || mime.Contains("opus")) return ".ogg";
            if (mime.Contains("mp4") || mime.Contains("m4a")) return ".m4a";
            if (mime.Contains("webm")) return ".webm";
            if (mime.Contains("flac")) return ".flac";
            if (mime.Contains("aac")) return ".aac";
            if (mime.Contains("wma") || mime.Contains("x-ms-wma")) return ".wma";
            // MIME 缺失或为 application/octet-stream 等通用类型时，按文件名扩展名兜底
            string ext = Path.GetExtension(name ?? "").ToLowerInvariant();
            switch (ext)
            {
                case ".mp3": case ".wav": case ".ogg": case ".oga": case ".opus":
                case ".m4a": case ".m4b": case ".webm": case ".flac": case ".aac":
                case ".wma":
                    return ext == ".opus" || ext == ".oga" ? ".ogg" : ext;
            }
            return ".bin";
        }

        private static string TempPathForDataUri(string dataUri, string name)
        {
            int comma = dataUri.IndexOf(',');
            if (comma < 0) return null;
            string head = dataUri.Substring(0, comma);
            string mime = head.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
                ? head.Substring(5).Split(';')[0] : "audio/mpeg";
            byte[] bytes = Convert.FromBase64String(dataUri.Substring(comma + 1));
            string hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            string dir = Path.Combine(Path.GetTempPath(), "DailyNoteAudio");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, hash + ExtForMime(mime, name));
            if (!File.Exists(path))
            {
                string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllBytes(tmp, bytes);
                try { File.Move(tmp, path); }
                catch { try { File.Delete(tmp); } catch { } }
            }
            return path;
        }

        private void LoadMedia()
        {
            try
            {
                string path = TempPathForDataUri(DataUri, AudioName);
                if (path == null) return;
                player = new MediaPlayer();
                player.Open(new Uri(path, UriKind.Absolute));
                player.MediaOpened += (s, e) => UpdateDuration();
                player.MediaEnded += (s, e) =>
                {
                    playBtn.Content = "▶";
                    if (!dragging) { suppressSlider = true; slider.Value = 0; suppressSlider = false; }
                    timeText.Text = "0:00";
                    timer?.Stop();
                };
                player.MediaFailed += (s, e) => { playBtn.Content = "▶"; };
                timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
                timer.Tick += (s, e) => UpdateProgress();
            }
            catch { }
        }

        private TimeSpan Duration
        {
            get
            {
                try
                {
                    if (player != null && player.NaturalDuration.HasTimeSpan)
                        return player.NaturalDuration.TimeSpan;
                }
                catch { }
                return TimeSpan.Zero;
            }
        }

        private void UpdateDuration()
        {
            var d = Duration;
            if (d.TotalSeconds > 0) timeText.Text = "0:00";
        }

        private void TogglePlay()
        {
            if (player == null) return;
            if (current != null && current != this) current.Pause();
            try
            {
                if (current == this && IsPlaying())
                {
                    player.Pause();
                    playBtn.Content = "▶";
                    timer?.Stop();
                }
                else
                {
                    current = this;
                    player.Play();
                    playBtn.Content = "⏸";
                    timer?.Start();
                }
            }
            catch { }
        }

        private bool IsPlaying()
        {
            // MediaPlayer 没有公开的 IsPlaying 属性，用播放按钮状态判断即可
            return (playBtn.Content as string) == "⏸";
        }

        private void Pause()
        {
            try
            {
                if (player != null && IsPlaying()) { player.Pause(); }
            }
            catch { }
            playBtn.Content = "▶";
            timer?.Stop();
        }

        private void UpdateProgress()
        {
            if (player == null) return;
            var d = Duration;
            try
            {
                TimeSpan pos = player.Position;
                if (d.TotalSeconds > 0)
                {
                    timeText.Text = FormatTime(pos) + " / " + FormatTime(d);
                    if (!dragging)
                    {
                        suppressSlider = true;
                        slider.Value = Math.Max(0, Math.Min(1000, pos.TotalSeconds / d.TotalSeconds * 1000));
                        suppressSlider = false;
                    }
                }
                else timeText.Text = FormatTime(pos);
            }
            catch { }
        }

        private void SeekToSlider()
        {
            if (player == null) return;
            var d = Duration;
            if (d.TotalSeconds <= 0) return;
            double sec = slider.Value / 1000.0 * d.TotalSeconds;
            try { player.Position = TimeSpan.FromSeconds(sec); } catch { }
            timeText.Text = FormatTime(TimeSpan.FromSeconds(sec)) + " / " + FormatTime(d);
        }

        private static string FormatTime(TimeSpan t)
        {
            int total = (int)Math.Max(0, t.TotalSeconds);
            return (total / 60) + ":" + (total % 60).ToString("00");
        }

        private void RemoveSelf()
        {
            Cleanup();
            try
            {
                var container = boundContainer ?? this.Parent as InlineUIContainer;
                if (container == null) return;
                var para = container.Parent as Paragraph;
                if (para != null)
                {
                    para.Inlines.Remove(container);
                    return;
                }
                // 兜底：在所属文档中搜索
                DependencyObject d = container;
                while (d != null)
                {
                    if (d is FlowDocument fd)
                    {
                        foreach (Block b in fd.Blocks)
                            if (b is Paragraph pp && pp.Inlines.Contains(container)) { pp.Inlines.Remove(container); return; }
                    }
                    d = d is FrameworkContentElement fce ? fce.Parent : (d as FrameworkElement)?.Parent;
                }
            }
            catch { }
        }

        private void Cleanup()
        {
            timer?.Stop();
            if (current == this) current = null;
            try { player?.Stop(); player?.Close(); } catch { }
            player = null;
        }
    }
}
