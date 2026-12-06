using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using BetterJoyForCemu.Controller;

namespace BetterJoyForCemu {
    /// <summary>
    /// Lightweight WPF renderer for the rolling dynamic-G trace. The engine
    /// supplies a snapshot array; this element only paints it.
    /// </summary>
    public sealed class WoWJoyWaveform : FrameworkElement {
        private PedometerSnapshot snapshot;
        private float thresholdG = PedometerService.DefaultThresholdG;

        private static readonly Brush BackgroundBrush = Freeze(new SolidColorBrush(Color.FromRgb(18, 20, 24)));
        private static readonly Brush GridBrush = Freeze(new SolidColorBrush(Color.FromRgb(42, 48, 56)));
        private static readonly Brush BorderBrush = Freeze(new SolidColorBrush(Color.FromRgb(48, 54, 63)));
        private static readonly Brush AccentBrush = Freeze(new SolidColorBrush(Color.FromRgb(79, 195, 247)));
        private static readonly Brush AccentFill = Freeze(new SolidColorBrush(Color.FromArgb(40, 79, 195, 247)));
        private static readonly Brush DangerBrush = Freeze(new SolidColorBrush(Color.FromRgb(226, 92, 92)));
        private static readonly Brush MutedBrush = Freeze(new SolidColorBrush(Color.FromRgb(154, 164, 178)));

        public WoWJoyWaveform() {
            ClipToBounds = true;
            IsHitTestVisible = false;
        }

        public PedometerSnapshot Snapshot {
            get { return snapshot; }
            set {
                snapshot = value;
                if (value != null) thresholdG = value.ThresholdG;
                InvalidateVisual();
            }
        }

        public float ThresholdG {
            get { return thresholdG; }
            set {
                if (Math.Abs(thresholdG - value) < 0.00001f) return;
                thresholdG = value;
                InvalidateVisual();
            }
        }

        private static Brush Freeze(Brush brush) {
            if (brush.CanFreeze) brush.Freeze();
            return brush;
        }

        protected override void OnRender(DrawingContext dc) {
            base.OnRender(dc);

            double width = ActualWidth;
            double height = ActualHeight;
            if (width <= 20 || height <= 20) return;

            Rect outer = new Rect(0, 0, width, height);
            dc.DrawRoundedRectangle(BackgroundBrush, new Pen(BorderBrush, 1), outer, 8, 8);

            Rect plot = new Rect(8, 24, width - 16, height - 40);
            if (plot.Width <= 4 || plot.Height <= 4) return;

            double maxG = snapshot != null && snapshot.WaveformMaxG > 0 ? snapshot.WaveformMaxG : 1.6;
            Pen gridPen = new Pen(GridBrush, 1);

            for (int i = 1; i < 10; i++) {
                double x = plot.Left + plot.Width * i / 10.0;
                dc.DrawLine(gridPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
            }
            for (int i = 1; i < 4; i++) {
                double y = plot.Bottom - plot.Height * i / 4.0;
                dc.DrawLine(gridPen, new Point(plot.Left, y), new Point(plot.Right, y));
            }

            double thresholdY = plot.Bottom - (thresholdG / maxG) * plot.Height;
            if (thresholdY < plot.Top) thresholdY = plot.Top;
            if (thresholdY > plot.Bottom) thresholdY = plot.Bottom;

            Pen thresholdPen = new Pen(DangerBrush, 1.2);
            thresholdPen.DashStyle = DashStyles.Dash;
            dc.DrawLine(thresholdPen, new Point(plot.Left, thresholdY), new Point(plot.Right, thresholdY));

            DrawText(dc, thresholdG.ToString("0.00") + " G", DangerBrush,
                     plot.Right - 60, Math.Max(plot.Top, thresholdY - 16), 10);

            float[] values = snapshot != null ? snapshot.Waveform : null;
            if (values != null && values.Length > 1) {
                StreamGeometry line = new StreamGeometry();
                using (StreamGeometryContext ctx = line.Open()) {
                    bool started = false;
                    for (int i = 0; i < values.Length; i++) {
                        double x = plot.Left + (double)i / (values.Length - 1) * plot.Width;
                        double v = values[i];
                        if (v < 0) v = 0;
                        if (v > maxG) v = maxG;
                        double y = plot.Bottom - (v / maxG) * plot.Height;
                        if (!started) {
                            ctx.BeginFigure(new Point(x, y), false, false);
                            started = true;
                        } else {
                            ctx.LineTo(new Point(x, y), true, false);
                        }
                    }
                }
                line.Freeze();

                StreamGeometry area = new StreamGeometry();
                using (StreamGeometryContext ctx = area.Open()) {
                    bool started = false;
                    for (int i = 0; i < values.Length; i++) {
                        double x = plot.Left + (double)i / (values.Length - 1) * plot.Width;
                        double v = values[i];
                        if (v < 0) v = 0;
                        if (v > maxG) v = maxG;
                        double y = plot.Bottom - (v / maxG) * plot.Height;
                        if (!started) {
                            ctx.BeginFigure(new Point(x, y), true, true);
                            started = true;
                        } else {
                            ctx.LineTo(new Point(x, y), true, false);
                        }
                    }
                    ctx.LineTo(new Point(plot.Right, plot.Bottom), true, false);
                    ctx.LineTo(new Point(plot.Left, plot.Bottom), true, false);
                }
                area.Freeze();

                dc.DrawGeometry(AccentFill, null, area);
                dc.DrawGeometry(null, new Pen(AccentBrush, 2), line);
            } else {
                DrawText(dc, "Waiting for IMU data...", MutedBrush,
                         plot.Left + plot.Width / 2 - 72,
                         plot.Top + plot.Height / 2 - 8, 12);
            }

            DrawText(dc, "5 s", MutedBrush, plot.Right - 24, plot.Bottom + 3, 10);
            DrawText(dc, maxG.ToString("0.0") + " G", MutedBrush,
                     plot.Left, Math.Max(2, plot.Top - 16), 10);
        }

        private void DrawText(DrawingContext dc, string text, Brush brush, double x, double y, double size) {
            FormattedText formatted = new FormattedText(
                text,
                CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                new Typeface("Segoe UI"),
                size,
                brush,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(formatted, new Point(x, y));
        }
    }
}
