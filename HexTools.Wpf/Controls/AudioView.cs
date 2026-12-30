using System;
using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using HexTools.Core.Audio;

namespace HexTools.Wpf
{
    /// <summary>Shows a sound as a curve and plays it. A click on the curve starts there.</summary>
    public class AudioView : DockPanel
    {
        /// <summary>A repeated clip goes on for at least this time.</summary>
        private const double LongestRepeat = 180;

        /// <summary>Only one of them plays.</summary>
        private static AudioView _playing;

        private readonly Button _button = new Button { MinWidth = 88, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        private readonly TextBlock _time = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), MinWidth = 90, TextAlignment = TextAlignment.Right };
        private readonly Curve _curve = new Curve { Height = 120 };
        private readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        private AudioClip _clip;
        private SoundPlayer _player;
        private DateTime _started;
        private int _start, _length, _rate;

        /// <summary>Seconds of silence around the clip. It takes a moment until a sound device is ready, and it would swallow very short sounds.</summary>
        private const double Lead = 0.25, Tail = 0.5;

        private static readonly double[] Speeds = { 0.25, 0.5, 0.75, 1, 1.5, 2 };
        private readonly ComboBox _speed = new ComboBox { Width = 84, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = "How fast it is played here. This does not change anything in the ROM." };

        public AudioView()
        {
            _time.SetResourceReference(TextBlock.ForegroundProperty, "Hex.TextMuted");
            SetDock(_button, Dock.Left);
            SetDock(_time, Dock.Right);
            var frame = new Border { Child = _curve, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), ClipToBounds = true };
            frame.SetResourceReference(Border.BorderBrushProperty, "Hex.InputBorder");
            frame.SetResourceReference(Border.BackgroundProperty, "Hex.Input");
            SetDock(_speed, Dock.Right);
            foreach (double speed in Speeds) _speed.Items.Add(speed.ToString("P0", System.Globalization.CultureInfo.CurrentCulture));
            _speed.SelectedIndex = Array.IndexOf(Speeds, 1.0);
            _speed.SelectionChanged += (s, e) =>
            {
                if (IsPlaying) Play(Math.Max(0, _curve.Place));
            };
            Children.Add(_button);
            Children.Add(_speed);
            Children.Add(_time);
            Children.Add(frame);
            _curve.SetResourceReference(Curve.LineProperty, "Hex.Accent");
            _curve.SetResourceReference(Curve.MarkProperty, "Hex.Text");
            _curve.SetResourceReference(Curve.LoopProperty, "Hex.TextMuted");
            _curve.ToolTip = "Click to play from there";
            _curve.MouseLeftButtonDown += (s, e) =>
            {
                if (_clip != null && _curve.ActualWidth > 0) Play((int)(e.GetPosition(_curve).X / _curve.ActualWidth * _clip.Length));
            };
            _button.Click += (s, e) =>
            {
                if (IsPlaying) Stop();
                else Play(0);
            };
            _timer.Tick += (s, e) => ShowPlace();
            IsVisibleChanged += (s, e) => { if (!IsVisible) Stop(); };
            Update();
        }

        public bool IsPlaying => _player != null;

        /// <summary>The sound which is shown. Null when there is nothing.</summary>
        public AudioClip Audio
        {
            get => _clip;
            set
            {
                Stop();
                _clip = value != null && value.Length > 0 ? value : null;
                _curve.Source = _clip;
                Update();
            }
        }

        /// <summary>Plays from a sample on. A clip with a repeated part is played for some minutes.</summary>
        public void Play(int start)
        {
            Stop();
            if (_clip == null) return;
            _playing?.Stop();
            _start = Math.Max(0, Math.Min(start, _clip.Length - 1));
            _length = _clip.Length - _start;
            int loop = _clip.LoopStart >= 0 && _clip.LoopStart < _clip.Length ? _clip.Length - _clip.LoopStart : 0;
            if (loop > 0) _length += (int)Math.Ceiling(Math.Max(1, LongestRepeat * _clip.SampleRate / loop)) * loop;
            _rate = (int)Math.Round(_clip.SampleRate * Speeds[_speed.SelectedIndex]);
            int lead = (int)(_rate * Lead), all = lead + _length + (int)(_rate * Tail);
            var channels = new float[_clip.Channels.Length][];
            for (int c = 0; c < channels.Length; c++)
            {
                channels[c] = new float[all];
                for (int done = 0, from = _start; done < _length; from = _clip.LoopStart)
                {
                    int count = Math.Min(_clip.Length - from, _length - done);
                    Array.Copy(_clip.Channels[c], from, channels[c], lead + done, count);
                    done += count;
                }
            }
            var stream = new MemoryStream();
            WaveFile.Write(stream, new AudioClip(_rate, channels));
            stream.Position = 0;
            _player = new SoundPlayer(stream);
            try { _player.Play(); }
            catch (InvalidOperationException) { }
            _playing = this;
            _started = DateTime.UtcNow;
            _timer.Start();
            Update();
        }

        public void Stop()
        {
            if (_player == null) return;
            _timer.Stop();
            _player.Stop();
            _player.Dispose();
            _player = null;
            if (_playing == this) _playing = null;
            Update();
        }

        private void ShowPlace()
        {
            long played = (long)(((DateTime.UtcNow - _started).TotalSeconds - Lead) * _rate);
            if (played >= _length)
            {
                // The device can be later than the clock.
                if (played >= _length + _rate * Tail) Stop();
                return;
            }
            long place = _start + Math.Max(0, played);
            if (place >= _clip.Length && _clip.LoopStart >= 0) place = _clip.LoopStart + (place - _clip.LoopStart) % (_clip.Length - _clip.LoopStart);
            _curve.Place = (int)place;
            _time.Text = $"{Format(place / (double)_clip.SampleRate)} / {Format(_clip.Duration.TotalSeconds)}";
        }

        private void Update()
        {
            _button.IsEnabled = _clip != null;
            _button.Content = IsPlaying ? "Stop" : "Play";
            _curve.Cursor = _clip == null ? null : Cursors.Hand;
            if (!IsPlaying) _curve.Place = -1;
            _time.Text = _clip == null ? "" : IsPlaying ? _time.Text : Format(_clip.Duration.TotalSeconds);
        }

        /// <summary>Minutes and seconds, with tenths for something short.</summary>
        public static string Format(double seconds) => seconds < 10
            ? seconds.ToString("0.0", System.Globalization.CultureInfo.CurrentCulture) + " s"
            : $"{(int)(seconds + 0.5) / 60}:{(int)(seconds + 0.5) % 60:00}";

        private sealed class Curve : FrameworkElement
        {
            public static readonly DependencyProperty LineProperty = Brush("Line"), MarkProperty = Brush("Mark"), LoopProperty = Brush("Loop");
            private AudioClip _clip;
            private int _place = -1;

            private static DependencyProperty Brush(string name) =>
                DependencyProperty.Register(name, typeof(Brush), typeof(Curve), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

            public AudioClip Source { set { _clip = value; InvalidateVisual(); } }

            public int Place
            {
                get => _place;
                set
                {
                    if (_place == value) return;
                    _place = value;
                    InvalidateVisual();
                }
            }

            protected override void OnRender(DrawingContext drawing)
            {
                // Clicks between the lines count too.
                drawing.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
                if (_clip == null || ActualWidth < 1) return;
                double middle = ActualHeight / 2;
                int columns = (int)ActualWidth;
                var shape = new StreamGeometry();
                using (var context = shape.Open())
                    for (int x = 0; x < columns; x++)
                    {
                        long first = (long)x * _clip.Length / columns, last = Math.Max(first + 1, (long)(x + 1) * _clip.Length / columns);
                        float low = 0, high = 0;
                        // Long clips have thousands of samples for each column.
                        long step = Math.Max(1, (last - first) / 400);
                        foreach (var channel in _clip.Channels)
                            for (long i = first; i < last && i < channel.Length; i += step)
                            {
                                low = Math.Min(low, channel[i]);
                                high = Math.Max(high, channel[i]);
                            }
                        context.BeginFigure(new Point(x + 0.5, middle - Math.Min(1, high) * (middle - 4) - 0.5), false, false);
                        context.LineTo(new Point(x + 0.5, middle - Math.Max(-1, low) * (middle - 4) + 0.5), true, false);
                    }
                shape.Freeze();
                drawing.DrawGeometry(null, new Pen((Brush)GetValue(LineProperty), 1), shape);
                if (_clip.LoopStart > 0) Line(drawing, _clip.LoopStart, new Pen((Brush)GetValue(LoopProperty), 1) { DashStyle = DashStyles.Dash });
                if (_place >= 0) Line(drawing, _place, new Pen((Brush)GetValue(MarkProperty), 1.5));
            }

            private void Line(DrawingContext drawing, int sample, Pen pen)
            {
                double x = Math.Floor(sample / (double)_clip.Length * ActualWidth) + 0.5;
                drawing.DrawLine(pen, new Point(x, 0), new Point(x, ActualHeight));
            }
        }
    }
}
