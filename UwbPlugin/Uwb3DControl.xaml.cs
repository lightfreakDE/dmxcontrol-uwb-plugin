using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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
        private static readonly Color[] TagColors =
        {
            Colors.OrangeRed, Colors.DodgerBlue, Colors.MediumSeaGreen, Colors.DarkOrange, Colors.MediumOrchid, Colors.Teal
        };

        private static readonly Color[] HeadColors =
        {
            Colors.Gold, Colors.Violet, Colors.Cyan, Colors.LightGreen, Colors.Salmon, Colors.DeepSkyBlue
        };

        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        private readonly PerspectiveCamera camera = new PerspectiveCamera { FieldOfView = 50 };
        private readonly ModelVisual3D sceneVisual = new ModelVisual3D();

        private double yaw = -60, pitch = 35, distance = 14;
        private Point3D center = new Point3D(5, 4, 1);
        private Point lastMouse;
        private bool rotating, zooming;

        public Uwb3DControl()
        {
            InitializeComponent();
            View.Camera = camera;
            View.Children.Add(sceneVisual);

            timer.Tick += (s, e) => Draw();
            Loaded += (s, e) => { FitToRoom(); timer.Start(); UwbService.Instance.AcquirePolling(); Draw(); };
            Unloaded += (s, e) => { timer.Stop(); UwbService.Instance.ReleasePolling(); };
            SizeChanged += (s, e) => Draw();
            MouseDoubleClick += (s, e) => { FitToRoom(); Draw(); };
        }

        private void Option_Changed(object sender, RoutedEventArgs e) => Draw();

        #region Camera

        private void FitToRoom()
        {
            var cfg = UwbService.Instance.Config;
            double xmin = Math.Min(cfg.RoomXMin, cfg.RoomXMax), xmax = Math.Max(cfg.RoomXMin, cfg.RoomXMax);
            double ymin = Math.Min(cfg.RoomYMin, cfg.RoomYMax), ymax = Math.Max(cfg.RoomYMin, cfg.RoomYMax);
            double zmax = 3;
            foreach (var a in cfg.Anchors) { xmin = Math.Min(xmin, a.X); xmax = Math.Max(xmax, a.X); ymin = Math.Min(ymin, a.Y); ymax = Math.Max(ymax, a.Y); zmax = Math.Max(zmax, a.Z); }
            foreach (var h in cfg.Heads) { xmin = Math.Min(xmin, h.X); xmax = Math.Max(xmax, h.X); ymin = Math.Min(ymin, h.Y); ymax = Math.Max(ymax, h.Y); zmax = Math.Max(zmax, h.Z); }
            center = new Point3D((xmin + xmax) / 2, (ymin + ymax) / 2, zmax / 3);
            double extent = Math.Max(Math.Max(xmax - xmin, ymax - ymin), zmax);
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
                        mat = new EmissiveMaterial(brush);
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

        /// <summary>
        /// Dashed beam for the same pan/tilt degrees interpreted with the nominal convention (no learned zero direction or signs),
        /// plus the angular difference to the calibrated beam.
        /// </summary>
        private static void DrawNominal(MeshSet set, HeadConfig h, Point3D pos, double pan, double tilt, Vector3D calibrated, Color ghost, List<string> lines, string what)
        {
            var nominal = new HeadConfig { X = h.X, Y = h.Y, Z = h.Z, Standing = h.Standing };
            var nd = Aiming.Direction(nominal, pan, tilt);
            var ndir = new Vector3D(nd.X, nd.Y, nd.Z);
            var mesh = set.Get(ghost, true);
            double reach = BeamLength(pos, ndir);
            for (double t = 0; t < reach; t += 0.4) // dashed line
                AddTube(mesh, pos + ndir * t, pos + ndir * Math.Min(t + 0.25, reach), 0.014);
            AddSphere(mesh, pos + ndir * reach, 0.07);

            double dot = ndir.X * calibrated.X + ndir.Y * calibrated.Y + ndir.Z * calibrated.Z;
            double diff = Math.Acos(Math.Max(-1, Math.Min(1, dot))) * 180 / Math.PI;
            lines.Add(string.Format(CultureInfo.CurrentCulture, "gestrichelt: unkalibriert nach Gradzahl ({0}), weicht um {1:0}° ab", what, diff));
        }

        private void Draw()
        {
            if (ActualWidth < 20 || ActualHeight < 20) return;

            var svc = UwbService.Instance;
            var cfg = svc.Config;
            ApplyCamera();

            var set = new MeshSet();
            var cFloor = Color.FromArgb(255, 70, 70, 76);
            var cGrid = Color.FromArgb(255, 120, 120, 130);
            var cRoom = Color.FromRgb(200, 200, 90);

            // extents
            double xmin = Math.Min(cfg.RoomXMin, cfg.RoomXMax), xmax = Math.Max(cfg.RoomXMin, cfg.RoomXMax);
            double ymin = Math.Min(cfg.RoomYMin, cfg.RoomYMax), ymax = Math.Max(cfg.RoomYMin, cfg.RoomYMax);
            double rx0 = xmin, rx1 = xmax, ry0 = ymin, ry1 = ymax;
            foreach (var a in cfg.Anchors.ToList()) { xmin = Math.Min(xmin, a.X); xmax = Math.Max(xmax, a.X); ymin = Math.Min(ymin, a.Y); ymax = Math.Max(ymax, a.Y); }
            foreach (var h in cfg.Heads.ToList()) { xmin = Math.Min(xmin, h.X); xmax = Math.Max(xmax, h.X); ymin = Math.Min(ymin, h.Y); ymax = Math.Max(ymax, h.Y); }
            xmin = Math.Floor(xmin - 1); xmax = Math.Ceiling(xmax + 1); ymin = Math.Floor(ymin - 1); ymax = Math.Ceiling(ymax + 1);

            // floor + 1 m grid
            AddFloorRect(set.Get(cFloor), xmin, ymin, xmax, ymax, -0.005);
            var grid = set.Get(cGrid);
            for (double x = xmin; x <= xmax + 1e-9; x += 1) AddTube(grid, new Point3D(x, ymin, 0), new Point3D(x, ymax, 0), 0.008);
            for (double y = ymin; y <= ymax + 1e-9; y += 1) AddTube(grid, new Point3D(xmin, y, 0), new Point3D(xmax, y, 0), 0.008);

            // mapped room rectangle
            var room = set.Get(cRoom, true);
            AddTube(room, new Point3D(rx0, ry0, 0.01), new Point3D(rx1, ry0, 0.01), 0.025);
            AddTube(room, new Point3D(rx1, ry0, 0.01), new Point3D(rx1, ry1, 0.01), 0.025);
            AddTube(room, new Point3D(rx1, ry1, 0.01), new Point3D(rx0, ry1, 0.01), 0.025);
            AddTube(room, new Point3D(rx0, ry1, 0.01), new Point3D(rx0, ry0, 0.01), 0.025);

            // axes at the origin: X red, Y green, Z blue
            AddTube(set.Get(Colors.Red, true), new Point3D(0, 0, 0.02), new Point3D(1, 0, 0.02), 0.03);
            AddTube(set.Get(Colors.LimeGreen, true), new Point3D(0, 0, 0.02), new Point3D(0, 1, 0.02), 0.03);
            AddTube(set.Get(Colors.RoyalBlue, true), new Point3D(0, 0, 0.02), new Point3D(0, 0, 1), 0.03);

            // anchors (silent ones are drawn red and larger)
            var silentAnchors = new List<int>();
            foreach (var a in cfg.Anchors.ToList())
            {
                bool silent = svc.AnchorOk(a.Id) == false;
                AddBox(silent ? set.Get(Colors.Red, true) : set.Get(Colors.White), new Point3D(a.X, a.Y, a.Z), silent ? 0.3 : 0.2, silent ? 0.3 : 0.2, silent ? 0.3 : 0.2);
                if (silent)
                    silentAnchors.Add(a.Id);
                AddTube(set.Get(cGrid), new Point3D(a.X, a.Y, 0), new Point3D(a.X, a.Y, a.Z), 0.012);
            }

            // tags
            var latest = svc.Latest;
            foreach (var kv in latest.OrderBy(k => k.Key))
            {
                var s = kv.Value;
                if ((DateTime.UtcNow - s.Timestamp).TotalSeconds > 2) continue;
                var col = TagColors[Math.Abs(kv.Key) % TagColors.Length];
                double z = cfg.Is3D ? s.Filtered.Z : cfg.AimHeight;
                AddSphere(set.Get(col, true), new Point3D(s.Filtered.X, s.Filtered.Y, z), 0.14);
                AddTube(set.Get(col), new Point3D(s.Filtered.X, s.Filtered.Y, 0), new Point3D(s.Filtered.X, s.Filtered.Y, z), 0.012);
            }

            // heads and beams
            Legend.Children.Clear();
            if (silentAnchors.Count > 0)
                Legend.Children.Add(new TextBlock
                {
                    Text = "Anker ohne Daten: " + string.Join(", ", silentAnchors.Select(i => "A" + i)),
                    Foreground = Brushes.Red,
                    FontWeight = FontWeights.Bold,
                    FontSize = 11
                });
            int hi = 0;
            bool uncalibrated = UncalibratedCheck.IsChecked == true;
            foreach (var h in cfg.Heads.ToList())
            {
                var col = HeadColors[hi++ % HeadColors.Length];
                var pos = new Point3D(h.X, h.Y, h.Z);
                AddBox(set.Get(col), pos, 0.32, 0.32, 0.32);
                AddTube(set.Get(cGrid), new Point3D(h.X, h.Y, 0), pos, 0.01);

                var lines = new List<string>();
                var ghost = Color.FromRgb((byte)((col.R + 255) / 2), (byte)((col.G + 255) / 2), (byte)((col.B + 255) / 2));

                // calculated aim of the tracking: solid thick beam to the tag
                HeadState hs = null;
                bool haveAim = h.Enabled && svc.HeadStates.TryGetValue(h.Name, out hs) && (DateTime.UtcNow - hs.Time).TotalSeconds < 2;
                if (haveAim && hs.Aim.Ok)
                {
                    var target = new Point3D(hs.Target.X, hs.Target.Y, hs.Target.Z);
                    var dir = target - pos;
                    AddTube(set.Get(col, true), pos, target, 0.02);
                    if (dir.Length > 1e-6)
                    {
                        dir.Normalize();
                        AddTube(set.Get(Color.FromArgb(255, (byte)(col.R / 2), (byte)(col.G / 2), (byte)(col.B / 2)), true), target, target + dir * 1.5, 0.012);
                    }
                    lines.Add(string.Format(CultureInfo.CurrentCulture, "Soll (Tracking): Pan {0:0.0}°  Tilt {1:0.0}°", hs.Aim.Pan, hs.Aim.Tilt));
                }
                else if (haveAim)
                {
                    lines.Add("Soll: " + hs.Aim.Reason);
                }
                else if (!h.Enabled)
                {
                    lines.Add("(aus)");
                }

                // real position of the device as DMXControl outputs it
                ActualPosition actual = null;
                bool haveActual = h.Enabled && svc.HeadActual.TryGetValue(h.Name, out actual) && (DateTime.UtcNow - actual.Time).TotalSeconds < 2;
                if (haveActual)
                {
                    // learned calibration: where the beam really points for these degrees
                    var dc = Aiming.Direction(h, actual.Pan, actual.Tilt);
                    var vc = new Vector3D(dc.X, dc.Y, dc.Z);
                    AddTube(set.Get(Colors.White, true), pos, pos + vc * BeamLength(pos, vc), 0.012);
                    lines.Add(string.Format(CultureInfo.CurrentCulture, "Ist (Gerät): Pan {0:0.0}°  Tilt {1:0.0}°", actual.Pan, actual.Tilt));

                    if (uncalibrated)
                    {
                        DrawNominal(set, h, pos, actual.Pan, actual.Tilt, vc, ghost, lines, "Ist");
                    }
                }
                else if (!string.IsNullOrEmpty(h.DeviceId) && h.Enabled)
                {
                    lines.Add("Ist: keine Werte vom Gerät (Verbindung/Geräte-ID prüfen)");
                }
                else if (uncalibrated && haveAim && hs.Aim.Ok)
                {
                    // no device linked: show the calculated degrees without calibration instead
                    var dc = Aiming.Direction(h, hs.Aim.Pan, hs.Aim.Tilt);
                    DrawNominal(set, h, pos, hs.Aim.Pan, hs.Aim.Tilt, new Vector3D(dc.X, dc.Y, dc.Z), ghost, lines, "Soll");
                }

                var header = "■ " + h.Name;
                if (lines.Count > 0)
                    header += "\n    " + string.Join("\n    ", lines);
                Legend.Children.Add(new TextBlock
                {
                    Text = header,
                    Foreground = new SolidColorBrush(col),
                    FontSize = 11,
                    Margin = new Thickness(0, 0, 0, 4)
                });
            }

            var group = set.Build();
            group.Children.Add(new AmbientLight(Color.FromRgb(150, 150, 150)));
            group.Children.Add(new DirectionalLight(Color.FromRgb(200, 200, 200), new Vector3D(-0.3, -0.5, -1)));
            group.Freeze();
            sceneVisual.Content = group;
        }

        #endregion
    }
}
