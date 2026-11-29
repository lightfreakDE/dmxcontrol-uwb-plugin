using System;
using System.Collections.Generic;
using System.Linq;
using UwbPlugin.Core;

namespace UwbPlugin.Tests
{
    internal static class Program
    {
        private static int failed;

        private static int Main()
        {
            ParserSample();
            ParserInvalid();
            Solve2D();
            Solve2DWithHeight();
            Solve3D();
            CollinearRejected();
            TooFewAnchors();
            Mapping();
            TrackerEndToEnd();
            FilterRejectsOutlier();
            DeskTestWithDefaultHeights();
            DeadbandIgnoresNoise();
            SmootherEasesOut();
            ScreenshotCase();
            OutsideRoomBehaviour();
            AimingTests.Run(Check);

            Console.WriteLine(failed == 0 ? "ALL TESTS PASSED" : failed + " TEST(S) FAILED");
            return failed == 0 ? 0 : 1;
        }

        private static void Check(bool ok, string name)
        {
            Console.WriteLine((ok ? "  ok   " : "  FAIL ") + name);
            if (!ok) failed++;
        }

        private static bool Near(double a, double b, double tol) => Math.Abs(a - b) <= tol;

        private static void ParserSample()
        {
            bool ok = RangeParser.TryParse("AT+RANGE=tid:0,mask:07,seq:115,range:(33,61,31,0,0,0,0,0),ancid:(0,1,2,-1,-1,-1,-1,-1)", out var f);
            Check(ok && f.TagId == 0 && f.Sequence == 115 && f.Ranges.Count == 3 && f.Ranges[1] == 61, "parser: sample line from the device");
        }

        private static void ParserInvalid()
        {
            Check(!RangeParser.TryParse("", out _), "parser: empty");
            Check(!RangeParser.TryParse("OK", out _), "parser: unrelated line");
            Check(!RangeParser.TryParse("AT+RANGE=tid:0,mask:07,seq:1,range:(a,b),ancid:(0,1)", out _), "parser: garbage values");
            Check(RangeParser.TryParse("NGE=tid:0,mask:07,seq:115,range:(33,61,31,0,0,0,0,0),ancid:(0,1,2,-1,-1,-1,-1,-1)", out _) == false, "parser: truncated first line is ignored");
        }

        private static List<AnchorConfig> Anchors() => new List<AnchorConfig>
        {
            new AnchorConfig { Id = 0, X = 0, Y = 0, Z = 2.5 },
            new AnchorConfig { Id = 1, X = 10, Y = 0, Z = 2.5 },
            new AnchorConfig { Id = 2, X = 5, Y = 8, Z = 2.5 },
            new AnchorConfig { Id = 3, X = 0, Y = 8, Z = 3.5 },
        };

        private static Dictionary<int, double> Ranges(double x, double y, double z, IEnumerable<AnchorConfig> a) =>
            a.ToDictionary(p => p.Id, p => Math.Sqrt((x - p.X) * (x - p.X) + (y - p.Y) * (y - p.Y) + (z - p.Z) * (z - p.Z)));

        private static void Solve2D()
        {
            var a = Anchors().Take(3).ToList();
            foreach (var an in a) an.Z = 0;
            bool ok = Solver.TrySolve(Ranges(3.2, 4.1, 0, a), a, false, 0, out var p, out var rms);
            Check(ok && Near(p.X, 3.2, 1e-4) && Near(p.Y, 4.1, 1e-4) && rms < 1e-4, "solver: 2D exact, 3 anchors");
        }

        private static void Solve2DWithHeight()
        {
            var a = Anchors().Take(3).ToList();
            bool ok = Solver.TrySolve(Ranges(7.5, 2.2, 1.2, a), a, false, 1.2, out var p, out _);
            Check(ok && Near(p.X, 7.5, 1e-4) && Near(p.Y, 2.2, 1e-4), "solver: 2D with anchor/tag height difference");
        }

        private static void Solve3D()
        {
            var a = Anchors();
            bool ok = Solver.TrySolve(Ranges(4, 3, 1.5, a), a, true, 0, out var p, out _);
            Check(ok && Near(p.X, 4, 1e-3) && Near(p.Y, 3, 1e-3) && Near(p.Z, 1.5, 1e-3), "solver: 3D, 4 anchors");
        }

        private static void CollinearRejected()
        {
            var a = new List<AnchorConfig>
            {
                new AnchorConfig { Id = 0, X = 0, Y = 0 }, new AnchorConfig { Id = 1, X = 5, Y = 0 }, new AnchorConfig { Id = 2, X = 10, Y = 0 },
            };
            bool ok = Solver.TrySolve(new Dictionary<int, double> { { 0, 3 }, { 1, 3 }, { 2, 8 } }, a, false, 0, out _, out _);
            Check(!ok, "solver: collinear anchors rejected (mirror ambiguity)");
        }

        private static void TooFewAnchors()
        {
            var a = Anchors();
            bool ok2d = Solver.TrySolve(new Dictionary<int, double> { { 0, 3 }, { 1, 3 } }, a, false, 0, out _, out _);
            bool ok3d = Solver.TrySolve(Ranges(1, 1, 1, a.Take(3)), a, true, 0, out _, out _);
            Check(!ok2d && !ok3d, "solver: too few anchors rejected");
        }

        private static void Mapping()
        {
            var cfg = new UwbConfig { RoomXMin = 0, RoomXMax = 10, RoomYMin = 0, RoomYMax = 8 };
            var inside = cfg.Room().Clamp(new Point3(5, 2, 1.5));
            Check(inside.X == 5 && inside.Y == 2 && inside.Z == 1.5, "room: a position inside is not changed");
            var outside = cfg.Room().Clamp(new Point3(-100, 100, 1.5));
            Check(outside.X == 0 && outside.Y == 8 && outside.Z == 1.5, "room: a position outside is limited to the edge");

            var swapped = new UwbConfig { RoomXMin = 10, RoomXMax = 0, RoomYMin = 8, RoomYMax = 0 };
            Check(swapped.Room().Contains(new Point3(5, 2, 0)) && swapped.Room().Width == 10, "room: corners may be entered in any order");
            swapped.Anchors.Add(new AnchorConfig { Id = 0, X = -2, Y = 12 });
            var area = swapped.SceneArea();
            Check(area.XMin == -2 && area.YMax == 12 && area.XMax == 10, "room: the view area includes anchors outside the room");

            using (var sim = new SimulatorLineSource(() => UwbConfig.CreateDefault()))
            {
                var lines = new System.Collections.Concurrent.ConcurrentQueue<string>();
                sim.LineReceived += lines.Enqueue;
                sim.Start();
                var until = DateTime.UtcNow.AddSeconds(2);
                while (lines.Count < 3 && DateTime.UtcNow < until) System.Threading.Thread.Sleep(20);
                Check(lines.TryPeek(out string first) && RangeParser.TryParse(first, out RangeFrame f) && f.Ranges.Count == 3 && sim.LineCount >= 3, "simulator: produces lines the parser reads");
            }
        }

        private static void TrackerEndToEnd()
        {
            var cfg = UwbConfig.CreateDefault(); // anchors (0,0) (10,0) (5,8), z=2.5; cm
            cfg.TagHeight = 1.2;
            cfg.Deadband = 0; cfg.SmoothingTime = 0;
            var t = new UwbTracker();
            t.Configure(cfg);
            TagState last = null;
            t.TagUpdated += s => last = s;

            double x = 6, y = 3;
            var r = cfg.Anchors.Select(a => (int)Math.Round(Math.Sqrt((x - a.X) * (x - a.X) + (y - a.Y) * (y - a.Y) + 1.3 * 1.3) * 100)).ToArray();
            t.ProcessLine($"AT+RANGE=tid:0,mask:07,seq:1,range:({r[0]},{r[1]},{r[2]},0,0,0,0,0),ancid:(0,1,2,-1,-1,-1,-1,-1)");
            Check(last != null && Near(last.Filtered.X, 6, 0.02) && Near(last.Filtered.Y, 3, 0.02), "tracker: line -> position within 2 cm");
        }

        private static void DeskTestWithDefaultHeights()
        {
            // real sample: ranges 0.33/0.61/0.31 m with anchors still at z=2.5 and tag at 1.2 m -> geometrically impossible
            var cfg = UwbConfig.CreateDefault();
            cfg.Deadband = 0; cfg.SmoothingTime = 0;
            var t = new UwbTracker();
            t.Configure(cfg);
            TagState last = null;
            t.TagUpdated += s => last = s;
            t.ProcessLine("AT+RANGE=tid:0,mask:07,seq:115,range:(33,61,31,0,0,0,0,0),ancid:(0,1,2,-1,-1,-1,-1,-1)");
            Check(last == null, "tracker: impossible ranges give no (centroid) position");
            Check(t.Diagnostics.TryGetValue(0, out var d) && d.Warning != null && d.Warning.Contains("Höhendifferenz"), "tracker: warning explains height problem");

            // with realistic heights (anchors 0.3 m, tag 0.1 m) the same data is solvable
            foreach (var a in cfg.Anchors) { a.X = a.Id * 0.5; a.Y = a.Id == 1 ? 0.6 : 0; a.Z = 0.3; }
            cfg.TagHeight = 0.1;
            t.Configure(cfg);
            t.ProcessLine("AT+RANGE=tid:0,mask:07,seq:116,range:(33,61,31,0,0,0,0,0),ancid:(0,1,2,-1,-1,-1,-1,-1)");
            Check(t.Diagnostics[0].Warning == null || !t.Diagnostics[0].Warning.Contains("Höhendifferenz"), "tracker: no height warning with plausible heights");
        }

        private static void DeadbandIgnoresNoise()
        {
            var f = new TagFilter { Deadband = 0.04, MaxSpeed = 0 };
            var t0 = DateTime.UtcNow;
            f.Update(new Point3(1, 1, 0), t0);
            var rnd = new Random(1);
            bool stable = true;
            for (int i = 1; i <= 50; i++)
            {
                var o = f.Update(new Point3(1 + (rnd.NextDouble() - 0.5) * 0.06, 1 + (rnd.NextDouble() - 0.5) * 0.06, 0), t0.AddMilliseconds(50 * i));
                stable &= o.X == 1 && o.Y == 1;
            }
            Check(stable, "deadband: +-3 cm noise leaves the target untouched");
            var m = f.Update(new Point3(1.5, 1, 0), t0.AddSeconds(10));
            Check(Near(m.X, 1.46, 1e-9), "deadband: target trails the real position by the dead zone (no jump)");
        }

        private static void SmootherEasesOut()
        {
            var s = new TagSmoother();
            s.Step(new Point3(0, 0, 0), 0.025, 0.3);
            var prev = 0.0; var steps = new List<double>(); bool mono = true, over = false;
            for (int i = 0; i < 80; i++)
            {
                double x = s.Step(new Point3(1, 0, 0), 0.025, 0.3).X;
                steps.Add(x - prev);
                mono &= x >= prev - 1e-12;
                over |= x > 1 + 1e-9;
                prev = x;
            }
            Check(mono && !over, "smoother: monotonic approach, no overshoot");
            Check(Near(prev, 1, 0.005), "smoother: reaches the target");
            double peak = steps.Max();
            Check(steps[60] < peak * 0.05 && steps[79] <= steps[60], "smoother: speed keeps decreasing towards the target");
            var z = new TagSmoother();
            z.Step(new Point3(0, 0, 0), 0.025, 0);
            Check(Near(z.Step(new Point3(2, 0, 0), 0.025, 0).X, 2, 1e-12), "smoother: time 0 = no smoothing");
        }

        private static void ScreenshotCase()
        {
            // reported case: anchors close together, ranges 11-14 m
            var cfg = UwbConfig.CreateDefault();
            cfg.Anchors.Clear();
            cfg.Anchors.Add(new AnchorConfig { Id = 0, X = 0, Y = 1.7, Z = 0 });
            cfg.Anchors.Add(new AnchorConfig { Id = 1, X = 5, Y = 3, Z = 0 });
            cfg.Anchors.Add(new AnchorConfig { Id = 2, X = 3.3, Y = 0, Z = 0 });
            cfg.TagHeight = 0; cfg.Deadband = 0; cfg.SmoothingTime = 0;
            cfg.RoomXMin = 0; cfg.RoomXMax = 15; cfg.RoomYMin = -5; cfg.RoomYMax = 15;
            var t = new UwbTracker();
            t.Configure(cfg);
            TagState s = null;
            t.TagUpdated += x => s = x;
            t.ProcessLine("AT+RANGE=tid:0,mask:07,seq:1,range:(1393,1120,1136,0,0,0,0,0),ancid:(0,1,2,-1,-1,-1,-1,-1)");
            Console.WriteLine("    screenshot case -> " + (s == null ? "no position" : s.Filtered.X.ToString("0.00") + " / " + s.Filtered.Y.ToString("0.00") + " rms " + (s.RmsError * 100).ToString("0") + " cm"));
            Console.WriteLine("    hint: " + t.Diagnostics[0].Warning);
            Check(t.Diagnostics[0].Warning != null && t.Diagnostics[0].Warning.Contains("Anker"), "tracker: large ranges vs. small anchor spacing produce a hint");
        }

        private static void OutsideRoomBehaviour()
        {
            foreach (bool hold in new[] { false, true })
            {
                var cfg = UwbConfig.CreateDefault(); // anchors (0,0) (10,0) (5,8), room 0..10 x 0..8
                cfg.TagHeight = 2.5; cfg.Deadband = 0; cfg.SmoothingTime = 0; cfg.MaxSpeed = 0; cfg.OutsideHold = hold;
                var t = new UwbTracker();
                t.Configure(cfg);
                TagState s = null;
                t.TagUpdated += x => s = x;
                Func<double, double, string> line = (x, y) =>
                {
                    var r = cfg.Anchors.Select(a => (int)Math.Round(Math.Sqrt((x - a.X) * (x - a.X) + (y - a.Y) * (y - a.Y)) * 100)).ToArray();
                    return "AT+RANGE=tid:0,mask:07,seq:1,range:(" + r[0] + "," + r[1] + "," + r[2] + ",0,0,0,0,0),ancid:(0,1,2,-1,-1,-1,-1,-1)";
                };
                t.ProcessLine(line(5, 4));          // inside
                var inside = s;
                s = null;
                t.ProcessLine(line(13, 4));         // 3 m right of the room
                if (hold)
                    Check(s == null && t.Diagnostics[0].Warning.Contains("ausserhalb"), "outside: hold mode keeps the last position and explains why");
                else
                    Check(s != null && cfg.Room().Clamp(s.Filtered).X == cfg.RoomXMax && t.Diagnostics[0].Warning.Contains("ausserhalb"), "outside: clamp mode keeps tracking, the aim is the room edge");
                Check(inside != null, "outside: position inside the room is reported normally");
            }
        }

        private static void FilterRejectsOutlier()
        {
            var f = new TagFilter { Deadband = 0, MaxSpeed = 5 };
            var t0 = DateTime.UtcNow;
            f.Update(new Point3(1, 1, 0), t0);
            var o = f.Update(new Point3(50, 50, 0), t0.AddMilliseconds(50));
            Check(Near(o.X, 1, 1e-9), "filter: outlier jump rejected");
        }
    }
}
