using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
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
    /// The elements are kept and only moved: this control shares the GUI thread with DMXControl.
    /// </summary>
    public partial class UwbLiveControl : UserControl
    {
        private const double MARGIN = 26; // room for the axis labels

        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };

        // mapping of the current drawing from meters to pixels (Y points up)
        private double scale, originX, originY;
        private FloorRect view;

        private string drawnStatic;
        private readonly Dictionary<int, TagVisual> tags = new Dictionary<int, TagVisual>();
        private readonly List<Line> aimLines = new List<Line>();

        public UwbLiveControl()
        {
            InitializeComponent();
            timer.Tick += (s, e) => Draw();
            Loaded += (s, e) => { drawnStatic = null; timer.Start(); Draw(); };
            Unloaded += (s, e) => timer.Stop();
            SizeChanged += (s, e) => Draw();
        }

        private double Sx(double x) => originX + (x - view.XMin) * scale;
        private double Sy(double y) => originY - (y - view.YMin) * scale;

        private void Draw()
        {
            double width = Root.ActualWidth, height = Root.ActualHeight;
            if (!IsVisible || width < 60 || height < 60) return;

            var svc = UwbService.Instance;
            var cfg = svc.Config;
            var anchors = cfg.Anchors.ToList();
            var heads = cfg.Heads.ToList();
            Brush fore = this.ThemeBrush("LBrush.Foreground.Normal01", Brushes.Gray);

            view = cfg.SceneArea().Grow(0.5);
            double w = Math.Max(view.Width, 0.1), h = Math.Max(view.Height, 0.1);
            scale = Math.Min((width - 2 * MARGIN) / w, (height - 2 * MARGIN) / h);
            originX = (width - w * scale) / 2;
            originY = height - (height - h * scale) / 2;

            // everything the static layer depends on
            var key = new StringBuilder();
            var room = cfg.Room();
            key.Append(width).Append('|').Append(height).Append('|').Append(view.XMin).Append('|').Append(view.XMax).Append('|')
               .Append(view.YMin).Append('|').Append(view.YMax).Append('|').Append(room.XMin).Append('|').Append(room.XMax).Append('|')
               .Append(room.YMin).Append('|').Append(room.YMax).Append('|').Append(fore.ToString()).Append('|').Append(svc.Running);
            foreach (var a in anchors)
                key.Append('|').Append(a.Id).Append(';').Append(a.X).Append(';').Append(a.Y).Append(';').Append(svc.AnchorOk(a.Id) == false);
            foreach (var head in heads)
                key.Append('|').Append(head.Name).Append(';').Append(head.X).Append(';').Append(head.Y).Append(';').Append(head.Enabled);

            string wanted = key.ToString();
            if (wanted != drawnStatic)
            {
                drawnStatic = wanted;
                DrawStatic(svc, room, anchors, heads, fore);
                MovingLayer.Children.Clear();
                aimLines.Clear();
                tags.Clear();
            }

            MoveAimLines(svc, heads);
            MoveTags(svc, fore);
        }

        #region Static layer

        private void DrawStatic(UwbService svc, FloorRect room, List<AnchorConfig> anchors, List<HeadConfig> heads, Brush fore)
        {
            var c = StaticLayer;
            c.Children.Clear();
            Brush faint = this.ThemeBrush("LBrush.Foreground.Normal02", Brushes.Gray);
            Brush error = this.ThemeColor("LColor.Foreground.Error", Colors.Red);

            DrawGrid(c, faint);
            Add(c, new Rectangle { Width = room.Width * scale, Height = room.Height * scale, Stroke = faint, StrokeDashArray = new DoubleCollection { 4, 3 } },
                Sx(room.XMin), Sy(room.YMax));

            // heads as diamonds
            for (int i = 0; i < heads.Count; i++)
            {
                var head = heads[i];
                var brush = new SolidColorBrush(Palette.Head(i));
                double x = Sx(head.X), y = Sy(head.Y);
                var diamond = new Polygon { Fill = brush, Opacity = head.Enabled ? 1 : 0.4 };
                diamond.Points = new PointCollection { new Point(x, y - 8), new Point(x + 8, y), new Point(x, y + 8), new Point(x - 8, y) };
                c.Children.Add(diamond);
                Label(c, head.Name, x + 10, y - 8, brush);
            }

            foreach (var a in anchors)
            {
                bool silent = svc.AnchorOk(a.Id) == false;
                Add(c, new Rectangle { Width = 11, Height = 11, Fill = silent ? error : fore }, Sx(a.X) - 5.5, Sy(a.Y) - 5.5);
                Label(c, silent ? "A" + a.Id + " (keine Daten)" : "A" + a.Id, Sx(a.X) + 9, Sy(a.Y) - 8, silent ? error : fore);
            }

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

        private void Label(Canvas c, string text, double x, double y, Brush brush)
        {
            var t = new TextBlock { Text = text, Foreground = brush, FontSize = 11 };
            c.Children.Add(t);
            Place(t, Measure(t), x, y);
        }

        #endregion

        #region Moving layer

        /// <summary>The elements of one tag.</summary>
        private sealed class TagVisual
        {
            public Ellipse Dot;
            public TextBlock Label;
            public Size LabelSize;
            public Line ToAim, CrossX, CrossY;

            public IEnumerable<UIElement> All => new UIElement[] { ToAim, CrossX, CrossY, Dot, Label };
        }

        /// <summary>A thin line from every head to the point it aims at.</summary>
        private void MoveAimLines(UwbService svc, List<HeadConfig> heads)
        {
            var now = DateTime.UtcNow;
            for (int i = 0; i < heads.Count; i++)
            {
                if (i >= aimLines.Count)
                {
                    var line = new Line { Stroke = new SolidColorBrush(Palette.Head(i)), StrokeThickness = 1.5, Opacity = 0.75 };
                    aimLines.Add(line);
                    MovingLayer.Children.Insert(0, line); // below the tags
                }

                var head = heads[i];
                bool aiming = head.Enabled && svc.HeadStates.TryGetValue(head.Name, out HeadState state) && state.Aim.Ok
                              && (now - state.Time).TotalSeconds < TagState.ShowForSeconds;
                aimLines[i].Visibility = aiming ? Visibility.Visible : Visibility.Collapsed;
                if (aiming)
                {
                    var target = svc.HeadStates[head.Name].Target;
                    Set(aimLines[i], Sx(head.X), Sy(head.Y), Sx(target.X), Sy(target.Y));
                }
            }
        }

        private void MoveTags(UwbService svc, Brush outline)
        {
            var now = DateTime.UtcNow;
            var shown = new HashSet<int>();
            foreach (var kv in svc.Latest)
            {
                if (!kv.Value.IsVisible(now))
                    continue;
                shown.Add(kv.Key);
                if (!tags.TryGetValue(kv.Key, out TagVisual v))
                    tags[kv.Key] = v = CreateTag(kv.Key, outline);
                Move(v, kv.Key, kv.Value);
            }

            foreach (var kv in tags)
                if (!shown.Contains(kv.Key))
                    foreach (var element in kv.Value.All)
                        element.Visibility = Visibility.Collapsed;
        }

        private TagVisual CreateTag(int tagId, Brush outline)
        {
            var brush = new SolidColorBrush(Palette.Tag(tagId));
            var v = new TagVisual
            {
                Dot = new Ellipse { Width = 16, Height = 16, Fill = brush, Stroke = outline, StrokeThickness = 1 },
                Label = new TextBlock { Foreground = brush, FontSize = 11 },
                ToAim = new Line { Stroke = brush, StrokeDashArray = new DoubleCollection { 2, 2 } },
                CrossX = new Line { Stroke = brush, StrokeThickness = 2 },
                CrossY = new Line { Stroke = brush, StrokeThickness = 2 }
            };
            foreach (var element in v.All)
                MovingLayer.Children.Add(element);
            return v;
        }

        private void Move(TagVisual v, int tagId, TagState s)
        {
            double x = Sx(s.Filtered.X), y = Sy(s.Filtered.Y);

            // the aim point differs (offset or room edge): dashed line from the tag to a cross
            bool shifted = Math.Abs(s.Aim.X - s.Filtered.X) > 0.01 || Math.Abs(s.Aim.Y - s.Filtered.Y) > 0.01;
            v.ToAim.Visibility = v.CrossX.Visibility = v.CrossY.Visibility = shifted ? Visibility.Visible : Visibility.Collapsed;
            if (shifted)
            {
                double ax = Sx(s.Aim.X), ay = Sy(s.Aim.Y);
                Set(v.ToAim, x, y, ax, ay);
                Set(v.CrossX, ax - 6, ay, ax + 6, ay);
                Set(v.CrossY, ax, ay - 6, ax, ay + 6);
            }

            v.Dot.Visibility = v.Label.Visibility = Visibility.Visible;
            Canvas.SetLeft(v.Dot, x - 8);
            Canvas.SetTop(v.Dot, y - 8);

            string text = string.Format(CultureInfo.CurrentCulture, "T{0}  {1:0.00} / {2:0.00} m", tagId, s.Filtered.X, s.Filtered.Y);
            if (v.Label.Text != text)
            {
                v.Label.Text = text;
                v.LabelSize = Measure(v.Label);
            }
            Place(v.Label, v.LabelSize, x + 11, y - 8);
        }

        #endregion

        private static void Set(Line line, double x1, double y1, double x2, double y2)
        {
            line.X1 = x1;
            line.Y1 = y1;
            line.X2 = x2;
            line.Y2 = y2;
        }

        private static void Add(Canvas c, UIElement element, double left, double top)
        {
            Canvas.SetLeft(element, left);
            Canvas.SetTop(element, top);
            c.Children.Add(element);
        }

        private static Size Measure(TextBlock t)
        {
            t.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return t.DesiredSize;
        }

        /// <summary>Keeps a text inside the view: at the right edge it is moved to the left of its object.</summary>
        private void Place(TextBlock t, Size size, double x, double y)
        {
            if (x + size.Width > Root.ActualWidth - 2)
                x = Math.Max(2, x - size.Width - 22);
            Canvas.SetLeft(t, x);
            Canvas.SetTop(t, Math.Max(0, Math.Min(Root.ActualHeight - size.Height, y)));
        }
    }
}
