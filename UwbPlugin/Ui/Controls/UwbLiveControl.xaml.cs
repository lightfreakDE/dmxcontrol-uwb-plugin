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
    /// Top view of the room with grid, anchors, moving heads and tags. Used inside the setup window and in the
    /// dockable "UWB Live" window; it refreshes itself while it is visible.
    /// </summary>
    public partial class UwbLiveControl : UserControl
    {
        private const double MARGIN = 26; // room for the axis labels

        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };

        // mapping of the current drawing from meters to pixels (Y points up)
        private double scale, originX, originY;
        private FloorRect view;

        public UwbLiveControl()
        {
            InitializeComponent();
            timer.Tick += (s, e) => Draw();
            Loaded += (s, e) => { timer.Start(); Draw(); };
            Unloaded += (s, e) => timer.Stop();
            SizeChanged += (s, e) => Draw();
        }

        private double Sx(double x) => originX + (x - view.XMin) * scale;
        private double Sy(double y) => originY - (y - view.YMin) * scale;

        private void Draw()
        {
            var c = LiveCanvas;
            if (c.ActualWidth < 60 || c.ActualHeight < 60) return;
            c.Children.Clear();

            var svc = UwbService.Instance;
            var cfg = svc.Config;
            Brush fore = this.ThemeBrush("LBrush.Foreground.Normal01", Brushes.Gray);
            Brush faint = this.ThemeBrush("LBrush.Foreground.Normal02", Brushes.Gray);
            Brush error = this.ThemeColor("LColor.Foreground.Error", Colors.Red);

            view = cfg.SceneArea().Grow(0.5);
            double w = Math.Max(view.Width, 0.1), h = Math.Max(view.Height, 0.1);
            scale = Math.Min((c.ActualWidth - 2 * MARGIN) / w, (c.ActualHeight - 2 * MARGIN) / h);
            originX = (c.ActualWidth - w * scale) / 2;
            originY = c.ActualHeight - (c.ActualHeight - h * scale) / 2;

            DrawGrid(c, faint);
            DrawRoom(c, cfg.Room(), faint);

            int headIndex = 0;
            foreach (var head in cfg.Heads.ToList())
                DrawHead(c, svc, head, new SolidColorBrush(Palette.Head(headIndex++)));

            foreach (var a in cfg.Anchors.ToList())
            {
                bool silent = svc.AnchorOk(a.Id) == false;
                Add(c, new Rectangle { Width = 11, Height = 11, Fill = silent ? error : fore }, Sx(a.X) - 5.5, Sy(a.Y) - 5.5);
                Label(c, silent ? "A" + a.Id + " (keine Daten)" : "A" + a.Id, Sx(a.X) + 9, Sy(a.Y) - 8, silent ? error : fore);
            }

            var now = DateTime.UtcNow;
            foreach (var kv in svc.Latest.OrderBy(k => k.Key))
                if (kv.Value.IsVisible(now))
                    DrawTag(c, kv.Key, kv.Value, fore);

            if (!svc.Running)
                Label(c, "Tracking gestoppt", 8, 6, faint);
        }

        /// <summary>Lines every 1, 2, 5, 10 ... meters, labelled at the bottom and the left edge.</summary>
        private void DrawGrid(Canvas c, Brush text)
        {
            var line = this.ThemeBrush("LBrush.Border.Normal01", Brushes.Gray);
            double step = 1;
            foreach (double s in new[] { 1.0, 2, 5, 10, 20, 50, 100 })
            {
                step = s;
                if (s * scale >= 34) break;
            }

            // limit the number of lines, e.g. with a typing mistake in a position
            if (view.Width / step > 200 || view.Height / step > 200) return;

            double top = Sy(view.YMax), bottom = Sy(view.YMin), left = Sx(view.XMin), right = Sx(view.XMax);
            for (double x = Math.Ceiling(view.XMin / step) * step; x <= view.XMax + 1e-9; x += step)
            {
                c.Children.Add(new Line { X1 = Sx(x), X2 = Sx(x), Y1 = top, Y2 = bottom, Stroke = line, StrokeThickness = 1, Opacity = 0.6 });
                Label(c, x.ToString("0", CultureInfo.CurrentCulture), Sx(x) - 4, bottom + 2, text);
            }
            for (double y = Math.Ceiling(view.YMin / step) * step; y <= view.YMax + 1e-9; y += step)
            {
                c.Children.Add(new Line { X1 = left, X2 = right, Y1 = Sy(y), Y2 = Sy(y), Stroke = line, StrokeThickness = 1, Opacity = 0.6 });
                Label(c, y.ToString("0", CultureInfo.CurrentCulture), left - 18, Sy(y) - 8, text);
            }
        }

        private void DrawRoom(Canvas c, FloorRect room, Brush stroke) =>
            Add(c, new Rectangle { Width = room.Width * scale, Height = room.Height * scale, Stroke = stroke, StrokeDashArray = new DoubleCollection { 4, 3 } },
                Sx(room.XMin), Sy(room.YMax));

        /// <summary>A head as diamond, with a thin line to the point it aims at.</summary>
        private void DrawHead(Canvas c, UwbService svc, HeadConfig head, Brush brush)
        {
            double x = Sx(head.X), y = Sy(head.Y);
            if (head.Enabled && svc.HeadStates.TryGetValue(head.Name, out HeadState state) && state.Aim.Ok
                && (DateTime.UtcNow - state.Time).TotalSeconds < TagState.ShowForSeconds)
                c.Children.Add(new Line { X1 = x, Y1 = y, X2 = Sx(state.Target.X), Y2 = Sy(state.Target.Y), Stroke = brush, StrokeThickness = 1.5, Opacity = 0.75 });

            var diamond = new Polygon { Fill = brush, Opacity = head.Enabled ? 1 : 0.4 };
            diamond.Points = new PointCollection { new Point(x, y - 8), new Point(x + 8, y), new Point(x, y + 8), new Point(x - 8, y) };
            c.Children.Add(diamond);
            Label(c, head.Name, x + 10, y - 8, brush);
        }

        private void DrawTag(Canvas c, int tagId, TagState s, Brush outline)
        {
            var brush = new SolidColorBrush(Palette.Tag(tagId));
            double x = Sx(s.Filtered.X), y = Sy(s.Filtered.Y);

            if (Math.Abs(s.Aim.X - s.Filtered.X) > 0.01 || Math.Abs(s.Aim.Y - s.Filtered.Y) > 0.01)
            {
                // aim point differs (offset or room edge): dashed line from the tag to a cross
                double ax = Sx(s.Aim.X), ay = Sy(s.Aim.Y);
                c.Children.Add(new Line { X1 = x, Y1 = y, X2 = ax, Y2 = ay, Stroke = brush, StrokeDashArray = new DoubleCollection { 2, 2 } });
                c.Children.Add(new Line { X1 = ax - 6, Y1 = ay, X2 = ax + 6, Y2 = ay, Stroke = brush, StrokeThickness = 2 });
                c.Children.Add(new Line { X1 = ax, Y1 = ay - 6, X2 = ax, Y2 = ay + 6, Stroke = brush, StrokeThickness = 2 });
            }

            Add(c, new Ellipse { Width = 16, Height = 16, Fill = brush, Stroke = outline, StrokeThickness = 1 }, x - 8, y - 8);
            Label(c, string.Format(CultureInfo.CurrentCulture, "T{0}  {1:0.00} / {2:0.00} m", tagId, s.Filtered.X, s.Filtered.Y), x + 11, y - 8, brush);
        }

        private static void Add(Canvas c, UIElement element, double left, double top)
        {
            Canvas.SetLeft(element, left);
            Canvas.SetTop(element, top);
            c.Children.Add(element);
        }

        /// <summary>A text that stays inside the view: at the right edge it is moved to the left of its object.</summary>
        private static void Label(Canvas c, string text, double x, double y, Brush brush)
        {
            var t = new TextBlock { Text = text, Foreground = brush, FontSize = 11 };
            t.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double width = t.DesiredSize.Width, height = t.DesiredSize.Height;
            if (x + width > c.ActualWidth - 2)
                x = Math.Max(2, x - width - 22);
            Add(c, t, x, Math.Max(0, Math.Min(c.ActualHeight - height, y)));
        }
    }
}
