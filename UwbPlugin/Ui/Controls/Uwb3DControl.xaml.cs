using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using UwbPlugin.Core;

namespace UwbPlugin
{
    /// <summary>
    /// 3D view of the room: floor, anchors, moving heads with their beams and the tags.
    /// Z is up. Left mouse drag rotates, right drag tilts/zooms, wheel zooms.
    /// </summary>
    public partial class Uwb3DControl : UserControl
    {
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(66) };
        private readonly PerspectiveCamera camera = new PerspectiveCamera { FieldOfView = 50 };
        // what rarely changes and what moves are separate, so that only the small part is rebuilt while tracking
        private readonly ModelVisual3D staticVisual = new ModelVisual3D();
        private readonly ModelVisual3D movingVisual = new ModelVisual3D();
        private string drawnStatic, drawnMoving;
        private DateTime legendTime;

        private double yaw = -60, pitch = 35, distance = 14;
        private Point3D center = new Point3D(5, 4, 1);
        private Point lastMouse;
        private bool rotating, zooming;

        public Uwb3DControl()
        {
            InitializeComponent();
            View.Camera = camera;
            View.Children.Add(staticVisual);
            View.Children.Add(movingVisual);

            timer.Tick += (s, e) => Draw();
            Loaded += (s, e) => { FitToRoom(); timer.Start(); UwbService.Instance.Devices.Acquire(); Draw(); };
            Unloaded += (s, e) => { timer.Stop(); UwbService.Instance.Devices.Release(); };
            SizeChanged += (s, e) => Draw();
            MouseDoubleClick += (s, e) => { FitToRoom(); Draw(); };
        }

        private void Option_Changed(object sender, RoutedEventArgs e)
        {
            legendTime = DateTime.MinValue;
            Draw();
        }

        #region Camera

        private void FitToRoom()
        {
            var cfg = UwbService.Instance.Config;
            var area = cfg.SceneArea();
            double zmax = cfg.Anchors.ToList().Select(a => a.Z).Concat(cfg.Heads.ToList().Select(h => h.Z)).Concat(new[] { 3.0 }).Max();
            center = new Point3D(area.CenterX, area.CenterY, zmax / 3);
            double extent = Math.Max(Math.Max(area.Width, area.Height), zmax);
            distance = Math.Max(4, extent * 1.6);
            yaw = -60;
            pitch = 35;
        }

        private void ApplyCamera()
        {
            double y = yaw * Math.PI / 180, p = pitch * Math.PI / 180;
            var offset = new Vector3D(Math.Cos(p) * Math.Cos(y), Math.Cos(p) * Math.Sin(y), Math.Sin(p)) * distance;
            camera.Position = center + offset;
            camera.LookDirection = -offset;
            camera.UpDirection = new Vector3D(0, 0, 1);
            camera.NearPlaneDistance = 0.05;
            camera.FarPlaneDistance = 1000;
        }

        private void Root_MouseDown(object sender, MouseButtonEventArgs e)
        {
            lastMouse = e.GetPosition(Root);
            if (e.ChangedButton == MouseButton.Left) rotating = true;
            else zooming = true;
            Root.CaptureMouse();
        }

        private void Root_MouseUp(object sender, MouseButtonEventArgs e)
        {
            rotating = zooming = false;
            Root.ReleaseMouseCapture();
        }

        private void Root_MouseMove(object sender, MouseEventArgs e)
        {
            if (!rotating && !zooming) return;
            var p = e.GetPosition(Root);
            double dx = p.X - lastMouse.X, dy = p.Y - lastMouse.Y;
            lastMouse = p;
            if (rotating)
            {
                yaw -= dx * 0.5;
                pitch = Math.Max(-5, Math.Min(89, pitch + dy * 0.5));
            }
            else
            {
                distance = Math.Max(1.5, Math.Min(200, distance * (1 + dy * 0.01)));
            }
            Draw();
        }

        private void Root_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            distance = Math.Max(1.5, Math.Min(200, distance * (e.Delta > 0 ? 0.9 : 1.1)));
            Draw();
        }

        #endregion

        #region Scene

        /// <summary>Collects geometry per color so the scene needs only a few models.</summary>
        private sealed class MeshSet
        {
            private readonly Dictionary<(Color, bool), MeshGeometry3D> meshes = new Dictionary<(Color, bool), MeshGeometry3D>();

            public MeshGeometry3D Get(Color c, bool glow = false)
            {
                if (!meshes.TryGetValue((c, glow), out var m))
                    meshes[(c, glow)] = m = new MeshGeometry3D();
                return m;
            }

            public Model3DGroup Build()
            {
                var group = new Model3DGroup();
                foreach (var kv in meshes)
                {
                    Material mat;
                    var brush = new SolidColorBrush(kv.Key.Item1);
                    if (kv.Key.Item2)
                        mat = new MaterialGroup { Children = { new DiffuseMaterial(Brushes.Black), new EmissiveMaterial(brush) } };
                    else
                        mat = new DiffuseMaterial(brush);
                    group.Children.Add(new GeometryModel3D(kv.Value, mat) { BackMaterial = mat });
                }
                return group;
            }
        }

        private static void AddTube(MeshGeometry3D m, Point3D a, Point3D b, double r)
        {
            var d = b - a;
            if (d.Length < 1e-9) return;
            d.Normalize();
            var axis = Math.Abs(d.Z) < 0.9 ? new Vector3D(0, 0, 1) : new Vector3D(1, 0, 0);
            var n1 = Vector3D.CrossProduct(d, axis); n1.Normalize(); n1 *= r;
            var n2 = Vector3D.CrossProduct(d, n1); n2.Normalize(); n2 *= r;
            var offs = new[] { n1 + n2, -n1 + n2, -n1 - n2, n1 - n2 };
            int i0 = m.Positions.Count;
            foreach (var o in offs) m.Positions.Add(a + o);
            foreach (var o in offs) m.Positions.Add(b + o);
            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) % 4;
                AddTri(m, i0 + i, i0 + j, i0 + 4 + j);
                AddTri(m, i0 + i, i0 + 4 + j, i0 + 4 + i);
            }
        }

        private static void AddTri(MeshGeometry3D m, int a, int b, int c)
        {
            m.TriangleIndices.Add(a); m.TriangleIndices.Add(b); m.TriangleIndices.Add(c);
        }

        private static void AddBox(MeshGeometry3D m, Point3D c, double sx, double sy, double sz)
        {
            int i0 = m.Positions.Count;
            for (int i = 0; i < 8; i++)
                m.Positions.Add(new Point3D(c.X + ((i & 1) == 0 ? -sx : sx) / 2, c.Y + ((i & 2) == 0 ? -sy : sy) / 2, c.Z + ((i & 4) == 0 ? -sz : sz) / 2));
            int[][] faces =
            {
                new[] { 0, 1, 3, 2 }, new[] { 4, 6, 7, 5 }, new[] { 0, 4, 5, 1 }, new[] { 2, 3, 7, 6 }, new[] { 0, 2, 6, 4 }, new[] { 1, 5, 7, 3 }
            };
            foreach (var f in faces)
            {
                AddTri(m, i0 + f[0], i0 + f[1], i0 + f[2]);
                AddTri(m, i0 + f[0], i0 + f[2], i0 + f[3]);
            }
        }

        private static void AddSphere(MeshGeometry3D m, Point3D c, double r)
        {
            const int slices = 12, stacks = 8;
            int i0 = m.Positions.Count;
            for (int s = 0; s <= stacks; s++)
            {
                double phi = Math.PI * s / stacks;
                for (int l = 0; l <= slices; l++)
                {
                    double th = 2 * Math.PI * l / slices;
                    m.Positions.Add(new Point3D(c.X + r * Math.Sin(phi) * Math.Cos(th), c.Y + r * Math.Sin(phi) * Math.Sin(th), c.Z + r * Math.Cos(phi)));
                }
            }
            for (int s = 0; s < stacks; s++)
                for (int l = 0; l < slices; l++)
                {
                    int a = i0 + s * (slices + 1) + l, b = a + slices + 1;
                    AddTri(m, a, b, a + 1);
                    AddTri(m, a + 1, b, b + 1);
                }
        }

        private static void AddFloorRect(MeshGeometry3D m, double x0, double y0, double x1, double y1, double z)
        {
            int i0 = m.Positions.Count;
            m.Positions.Add(new Point3D(x0, y0, z)); m.Positions.Add(new Point3D(x1, y0, z));
            m.Positions.Add(new Point3D(x1, y1, z)); m.Positions.Add(new Point3D(x0, y1, z));
            AddTri(m, i0, i0 + 1, i0 + 2);
            AddTri(m, i0, i0 + 2, i0 + 3);
        }

        /// <summary>How long a beam is drawn: to the floor when it points down, otherwise a fixed length.</summary>
        private static double BeamLength(Point3D pos, Vector3D dir)
        {
            if (dir.Z < -0.05)
                return Math.Max(0.5, Math.Min(40, pos.Z / -dir.Z));
            return 6;
        }

        /// <summary>What one head shows at the moment.</summary>
        private sealed class HeadFrame
        {
            public HeadConfig Head;
            public Color Color;
            public Point3D Position;

            /// <summary>Point the tracking aims at (null: no reachable aim).</summary>
            public Point3D? Target;

            /// <summary>Beam of the real device (null: no values).</summary>
            public Vector3D? Actual;

            /// <summary>Beam of the same degrees without calibration (null: not shown).</summary>
            public Vector3D? Uncalibrated;

            public readonly List<string> Lines = new List<string>();
        }

        private static HeadFrame Look(UwbService svc, HeadConfig h, Color color, bool uncalibrated, DateTime now)
        {
            var f = new HeadFrame { Head = h, Color = color, Position = new Point3D(h.X, h.Y, h.Z) };

            // calculated aim of the tracking
            HeadState hs = null;
            bool haveAim = h.Enabled && svc.HeadStates.TryGetValue(h.Name, out hs) && (now - hs.Time).TotalSeconds < TagState.ShowForSeconds;
            if (haveAim && hs.Aim.Ok)
            {
                f.Target = new Point3D(hs.Target.X, hs.Target.Y, hs.Target.Z);
                f.Lines.Add(string.Format(CultureInfo.CurrentCulture, "Soll (Tracking): Pan {0:0.0}°  Tilt {1:0.0}°", hs.Aim.Pan, hs.Aim.Tilt));
            }
            else if (haveAim)
            {
                f.Lines.Add("Soll: " + hs.Aim.Reason);
            }
            else if (!h.Enabled)
            {
                f.Lines.Add("(aus)");
            }

            // real position of the device as DMXControl outputs it
            ActualPosition actual = null;
            bool haveActual = h.Enabled && svc.Devices.Actual.TryGetValue(h.Name, out actual) && (now - actual.Time).TotalSeconds < TagState.ShowForSeconds;
            if (haveActual)
            {
                // learned calibration: where the beam really points for these degrees
                var beam = ToVector(Aiming.Direction(h, actual.Pan, actual.Tilt));
                f.Actual = beam;
                f.Lines.Add(string.Format(CultureInfo.CurrentCulture, "Ist (Gerät): Pan {0:0.0}°  Tilt {1:0.0}°", actual.Pan, actual.Tilt));
                if (uncalibrated)
                    AddUncalibrated(f, actual.Pan, actual.Tilt, beam, "Ist");
            }
            else if (!string.IsNullOrEmpty(h.DeviceId) && h.Enabled)
            {
                f.Lines.Add("Ist: keine Werte vom Gerät (Verbindung/Geräte-ID prüfen)");
            }
            else if (uncalibrated && haveAim && hs.Aim.Ok)
            {
                // no device linked: show the calculated degrees without calibration instead
                AddUncalibrated(f, hs.Aim.Pan, hs.Aim.Tilt, ToVector(Aiming.Direction(h, hs.Aim.Pan, hs.Aim.Tilt)), "Soll");
            }
            return f;
        }

        /// <summary>
        /// The same pan/tilt degrees interpreted with the nominal convention (no learned zero direction or signs),
        /// plus the angular difference to the calibrated beam.
        /// </summary>
        private static void AddUncalibrated(HeadFrame f, double pan, double tilt, Vector3D calibrated, string what)
        {
            var nominal = new HeadConfig { X = f.Head.X, Y = f.Head.Y, Z = f.Head.Z, Standing = f.Head.Standing, OffsetPan = f.Head.OffsetPan, OffsetTilt = f.Head.OffsetTilt };
            var direction = ToVector(Aiming.Direction(nominal, pan, tilt));
            f.Uncalibrated = direction;

            double dot = Vector3D.DotProduct(direction, calibrated);
            double diff = Math.Acos(Math.Max(-1, Math.Min(1, dot))) * 180 / Math.PI;
            f.Lines.Add(string.Format(CultureInfo.CurrentCulture, "gestrichelt: unkalibriert nach Gradzahl ({0}), weicht um {1:0}° ab", what, diff));
        }

        private static Vector3D ToVector(Point3 p) => new Vector3D(p.X, p.Y, p.Z);

        private void Draw()
        {
            if (!IsVisible || ActualWidth < 20 || ActualHeight < 20) return;

            var svc = UwbService.Instance;
            var cfg = svc.Config;
            ApplyCamera();

            var now = DateTime.UtcNow;
            var anchors = cfg.Anchors.ToList();
            var heads = cfg.Heads.ToList();
            var silent = anchors.Select(a => svc.AnchorOk(a.Id) == false).ToList();

            // everything the static part of the scene depends on
            var room = cfg.Room();
            var area = cfg.SceneArea().Grow(1);
            var key = new StringBuilder();
            key.Append(room.XMin).Append(';').Append(room.XMax).Append(';').Append(room.YMin).Append(';').Append(room.YMax).Append(';')
               .Append(area.XMin).Append(';').Append(area.XMax).Append(';').Append(area.YMin).Append(';').Append(area.YMax);
            for (int i = 0; i < anchors.Count; i++)
                key.Append('|').Append(anchors[i].X).Append(';').Append(anchors[i].Y).Append(';').Append(anchors[i].Z).Append(';').Append(silent[i]);
            foreach (var h in heads)
                key.Append('|').Append(h.X).Append(';').Append(h.Y).Append(';').Append(h.Z);

            string wanted = key.ToString();
            bool staticChanged = wanted != drawnStatic;
            if (staticChanged)
            {
                drawnStatic = wanted;
                staticVisual.Content = BuildStatic(room, area, anchors, silent, heads);
            }

            // tags and beams, only rebuilt when something moved visibly
            bool uncalibrated = UncalibratedCheck.IsChecked == true;
            var frames = heads.Select((h, i) => Look(svc, h, Palette.Head(i), uncalibrated, now)).ToList();
            var tags = svc.Latest.Where(t => t.Value.IsVisible(now)).OrderBy(t => t.Key)
                .Select(t => (Id: t.Key, Position: new Point3D(t.Value.Filtered.X, t.Value.Filtered.Y, t.Value.Height(cfg))))
                .ToList();

            var moving = new StringBuilder();
            foreach (var t in tags)
                moving.Append(t.Id).Append(';').Append(Round(t.Position)).Append('|');
            foreach (var f in frames)
                moving.Append(Round(f.Position)).Append(';')
                      .Append(f.Target.HasValue ? Round(f.Target.Value) : "-").Append(';')
                      .Append(f.Actual.HasValue ? Round((Point3D)f.Actual.Value) : "-").Append(';')
                      .Append(f.Uncalibrated.HasValue ? Round((Point3D)f.Uncalibrated.Value) : "-").Append('|');

            string wantedMoving = moving.ToString();
            if (wantedMoving != drawnMoving)
            {
                drawnMoving = wantedMoving;
                movingVisual.Content = BuildMoving(tags, frames);
            }

            // the numbers change all the time while tracking: a few updates per second are enough to read them
            if (staticChanged || (now - legendTime).TotalMilliseconds >= 250)
            {
                legendTime = now;
                UpdateLegend(frames, anchors.Where((a, i) => silent[i]).Select(a => a.Id).ToList());
            }
        }

        private static string Round(Point3D p) => string.Format(CultureInfo.InvariantCulture, "{0:0.00},{1:0.00},{2:0.00}", p.X, p.Y, p.Z);

        private static Model3DGroup BuildStatic(FloorRect room, FloorRect area, List<AnchorConfig> anchors, List<bool> silent, List<HeadConfig> heads)
        {
            var set = new MeshSet();
            var cFloor = Color.FromArgb(255, 70, 70, 76);
            var cGrid = Color.FromArgb(255, 120, 120, 130);

            // floor + 1 m grid, one meter beyond everything
            double xmin = Math.Floor(area.XMin), xmax = Math.Ceiling(area.XMax), ymin = Math.Floor(area.YMin), ymax = Math.Ceiling(area.YMax);
            AddFloorRect(set.Get(cFloor), xmin, ymin, xmax, ymax, -0.005);
            var grid = set.Get(cGrid);
            for (double x = xmin; x <= xmax + 1e-9; x += 1) AddTube(grid, new Point3D(x, ymin, 0), new Point3D(x, ymax, 0), 0.008);
            for (double y = ymin; y <= ymax + 1e-9; y += 1) AddTube(grid, new Point3D(xmin, y, 0), new Point3D(xmax, y, 0), 0.008);

            // the room the performers move in
            var outline = set.Get(Color.FromRgb(200, 200, 90), true);
            var corners = new[]
            {
                new Point3D(room.XMin, room.YMin, 0.01), new Point3D(room.XMax, room.YMin, 0.01),
                new Point3D(room.XMax, room.YMax, 0.01), new Point3D(room.XMin, room.YMax, 0.01)
            };
            for (int i = 0; i < 4; i++)
                AddTube(outline, corners[i], corners[(i + 1) % 4], 0.025);

            // axes at the origin: X red, Y green, Z blue
            AddTube(set.Get(Colors.Red, true), new Point3D(0, 0, 0.02), new Point3D(1, 0, 0.02), 0.03);
            AddTube(set.Get(Colors.LimeGreen, true), new Point3D(0, 0, 0.02), new Point3D(0, 1, 0.02), 0.03);
            AddTube(set.Get(Colors.RoyalBlue, true), new Point3D(0, 0, 0.02), new Point3D(0, 0, 1), 0.03);

            // anchors (silent ones are drawn red and larger)
            for (int i = 0; i < anchors.Count; i++)
            {
                var a = anchors[i];
                double size = silent[i] ? 0.3 : 0.2;
                AddBox(silent[i] ? set.Get(Colors.Red, true) : set.Get(Colors.White), new Point3D(a.X, a.Y, a.Z), size, size, size);
                AddTube(set.Get(cGrid), new Point3D(a.X, a.Y, 0), new Point3D(a.X, a.Y, a.Z), 0.012);
            }

            for (int i = 0; i < heads.Count; i++)
            {
                var pos = new Point3D(heads[i].X, heads[i].Y, heads[i].Z);
                AddBox(set.Get(Palette.Head(i)), pos, 0.32, 0.32, 0.32);
                AddTube(set.Get(cGrid), new Point3D(pos.X, pos.Y, 0), pos, 0.01);
            }

            var group = set.Build();
            group.Children.Add(new AmbientLight(Color.FromRgb(150, 150, 150)));
            group.Children.Add(new DirectionalLight(Color.FromRgb(200, 200, 200), new Vector3D(-0.3, -0.5, -1)));
            group.Freeze();
            return group;
        }

        private static Model3DGroup BuildMoving(List<(int Id, Point3D Position)> tags, List<HeadFrame> frames)
        {
            var set = new MeshSet();

            foreach (var t in tags)
            {
                var col = Palette.Tag(t.Id);
                AddSphere(set.Get(col, true), t.Position, 0.14);
                AddTube(set.Get(col), new Point3D(t.Position.X, t.Position.Y, 0), t.Position, 0.012);
            }

            foreach (var f in frames)
            {
                var col = f.Color;
                var pos = f.Position;
                if (f.Target.HasValue)
                {
                    // calculated aim of the tracking: solid thick beam to the tag, fading behind it
                    var target = f.Target.Value;
                    var dir = target - pos;
                    AddTube(set.Get(col, true), pos, target, 0.02);
                    if (dir.Length > 1e-6)
                    {
                        dir.Normalize();
                        AddTube(set.Get(Color.FromArgb(255, (byte)(col.R / 2), (byte)(col.G / 2), (byte)(col.B / 2)), true), target, target + dir * 1.5, 0.012);
                    }
                }

                if (f.Actual.HasValue)
                    AddTube(set.Get(Colors.White, true), pos, pos + f.Actual.Value * BeamLength(pos, f.Actual.Value), 0.012);

                if (f.Uncalibrated.HasValue)
                {
                    var ndir = f.Uncalibrated.Value;
                    var ghost = set.Get(Color.FromRgb((byte)((col.R + 255) / 2), (byte)((col.G + 255) / 2), (byte)((col.B + 255) / 2)), true);
                    double reach = BeamLength(pos, ndir);
                    for (double t = 0; t < reach; t += 0.4) // dashed line
                        AddTube(ghost, pos + ndir * t, pos + ndir * Math.Min(t + 0.25, reach), 0.014);
                    AddSphere(ghost, pos + ndir * reach, 0.07);
                }
            }

            var group = set.Build();
            group.Freeze();
            return group;
        }

        private void UpdateLegend(List<HeadFrame> frames, List<int> silentAnchors)
        {
            var entries = new List<(string Text, Color Color, bool Bold)>();
            if (silentAnchors.Count > 0)
                entries.Add(("Anker ohne Daten: " + string.Join(", ", silentAnchors.Select(i => "A" + i)), Colors.Red, true));
            foreach (var f in frames)
            {
                var text = "■ " + f.Head.Name;
                if (f.Lines.Count > 0)
                    text += "\n    " + string.Join("\n    ", f.Lines);
                entries.Add((text, f.Color, false));
            }

            while (Legend.Children.Count > entries.Count)
                Legend.Children.RemoveAt(Legend.Children.Count - 1);
            while (Legend.Children.Count < entries.Count)
                Legend.Children.Add(new TextBlock { FontSize = 11, Margin = new Thickness(0, 0, 0, 4) });

            for (int i = 0; i < entries.Count; i++)
            {
                var block = (TextBlock)Legend.Children[i];
                if (!(block.Foreground is SolidColorBrush brush) || brush.Color != entries[i].Color)
                    block.Foreground = new SolidColorBrush(entries[i].Color);
                block.FontWeight = entries[i].Bold ? FontWeights.Bold : FontWeights.Normal;
                block.Text = entries[i].Text; // an unchanged text does not cause any work
            }
        }

        #endregion
    }
}
