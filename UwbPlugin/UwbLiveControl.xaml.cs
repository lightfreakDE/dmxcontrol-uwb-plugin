using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using UwbPlugin.Core;

namespace UwbPlugin
{
    /// <summary>
    /// Top view of the room with anchors and tags. Used inside the setup window and in the dockable
    /// "UWB Live" window; it refreshes itself while it is visible.
    /// </summary>
    public partial class UwbLiveControl : UserControl
    {
        private static readonly Brush[] TagBrushes =
        {
            Brushes.OrangeRed, Brushes.DodgerBlue, Brushes.MediumSeaGreen, Brushes.DarkOrange, Brushes.MediumOrchid, Brushes.Teal
        };

        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };

        public UwbLiveControl()
        {
            InitializeComponent();
            timer.Tick += (s, e) => Draw();
            Loaded += (s, e) => { timer.Start(); Draw(); };
            Unloaded += (s, e) => timer.Stop();
            SizeChanged += (s, e) => Draw();
        }

        private Brush ThemeBrush(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

        private void Draw()
        {
            var c = LiveCanvas;
            if (c.ActualWidth < 20 || c.ActualHeight < 20) return;
            c.Children.Clear();

            var svc = UwbService.Instance;
            var cfg = svc.Config;
            var anchors = cfg.Anchors.ToList();
            Brush fore = ThemeBrush("LBrush.Foreground.Normal01", Brushes.Gray);

            // world extents: room rect plus anchors
            double xmin = Math.Min(cfg.RoomXMin, cfg.RoomXMax), xmax = Math.Max(cfg.RoomXMin, cfg.RoomXMax);
            double ymin = Math.Min(cfg.RoomYMin, cfg.RoomYMax), ymax = Math.Max(cfg.RoomYMin, cfg.RoomYMax);
            foreach (var a in anchors)
            {
                xmin = Math.Min(xmin, a.X); xmax = Math.Max(xmax, a.X);
                ymin = Math.Min(ymin, a.Y); ymax = Math.Max(ymax, a.Y);
            }
            double pad = 0.5;
            xmin -= pad; xmax += pad; ymin -= pad; ymax += pad;
            double w = Math.Max(xmax - xmin, 0.1), h = Math.Max(ymax - ymin, 0.1);
            double scale = Math.Min((c.ActualWidth - 20) / w, (c.ActualHeight - 20) / h);
            double ox = (c.ActualWidth - w * scale) / 2, oy = (c.ActualHeight - h * scale) / 2;
            Func<double, double> sx = x => ox + (x - xmin) * scale;
            Func<double, double> sy = y => c.ActualHeight - (oy + (y - ymin) * scale); // Y up

            // area that is mapped onto the master
            var room = new Rectangle
            {
                Width = Math.Abs(cfg.RoomXMax - cfg.RoomXMin) * scale,
                Height = Math.Abs(cfg.RoomYMax - cfg.RoomYMin) * scale,
                Stroke = ThemeBrush("LBrush.Border.Normal03", Brushes.Gray),
                StrokeDashArray = new DoubleCollection { 4, 3 }
            };
            Canvas.SetLeft(room, sx(Math.Min(cfg.RoomXMin, cfg.RoomXMax)));
            Canvas.SetTop(room, sy(Math.Max(cfg.RoomYMin, cfg.RoomYMax)));
            c.Children.Add(room);

            foreach (var a in anchors)
            {
                bool silent = svc.AnchorOk(a.Id) == false;
                var r = new Rectangle { Width = 12, Height = 12, Fill = silent ? Brushes.Red : fore };
                Canvas.SetLeft(r, sx(a.X) - 6); Canvas.SetTop(r, sy(a.Y) - 6);
                c.Children.Add(r);
                AddLabel(c, silent ? "A" + a.Id + " (keine Daten)" : "A" + a.Id, sx(a.X) + 8, sy(a.Y) - 8, silent ? Brushes.Red : fore);
            }

            foreach (var kv in svc.Latest.OrderBy(k => k.Key))
            {
                var s = kv.Value;
                if ((DateTime.UtcNow - s.Timestamp).TotalSeconds > 2) continue;
                var brush = TagBrushes[Math.Abs(kv.Key) % TagBrushes.Length];
                var dot = new Ellipse { Width = 16, Height = 16, Fill = brush, Stroke = fore, StrokeThickness = 1 };
                Canvas.SetLeft(dot, sx(s.Filtered.X) - 8); Canvas.SetTop(dot, sy(s.Filtered.Y) - 8);
                c.Children.Add(dot);
                AddLabel(c, string.Format(CultureInfo.CurrentCulture, "T{0}  {1:0.00} / {2:0.00} m", kv.Key, s.Filtered.X, s.Filtered.Y),
                    sx(s.Filtered.X) + 10, sy(s.Filtered.Y) - 8, brush);

                if (Math.Abs(s.Aim.X - s.Filtered.X) > 0.01 || Math.Abs(s.Aim.Y - s.Filtered.Y) > 0.01)
                {
                    // aim point shifted by the offset: dashed line from the tag to a cross
                    double ax = sx(s.Aim.X), ay = sy(s.Aim.Y);
                    c.Children.Add(new Line { X1 = sx(s.Filtered.X), Y1 = sy(s.Filtered.Y), X2 = ax, Y2 = ay, Stroke = brush, StrokeDashArray = new DoubleCollection { 2, 2 } });
                    c.Children.Add(new Line { X1 = ax - 6, Y1 = ay, X2 = ax + 6, Y2 = ay, Stroke = brush, StrokeThickness = 2 });
                    c.Children.Add(new Line { X1 = ax, Y1 = ay - 6, X2 = ax, Y2 = ay + 6, Stroke = brush, StrokeThickness = 2 });
                }
            }

            if (!svc.Running)
                AddLabel(c, "Tracking gestoppt", 8, 6, ThemeBrush("LBrush.Foreground.Normal02", Brushes.Gray));
        }

        private static void AddLabel(Canvas c, string text, double x, double y, Brush b)
        {
            var t = new TextBlock { Text = text, Foreground = b, FontSize = 11 };
            Canvas.SetLeft(t, x); Canvas.SetTop(t, y);
            c.Children.Add(t);
        }
    }
}
