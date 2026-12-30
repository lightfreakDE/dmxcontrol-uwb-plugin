using System;
using System.Collections.Generic;
using UwbPlugin.Core;

namespace UwbPlugin.Tests
{
    internal static class AimingTests
    {
        private static HeadConfig Truth(bool standing, int ps, int ts, double panZero, double tiltOffset) => new HeadConfig
        {
            X = 2,
            Y = 3,
            Z = standing ? 0.3 : 5.5,
            Standing = standing,
            PanSign = ps,
            TiltSign = ts,
            PanZero = panZero,
            TiltOffset = tiltOffset,
            PanMin = -270,
            PanMax = 270,
            TiltMin = -135,
            TiltMax = 135
        };

        public static void Run(Action<bool, string> check)
        {
            RoundTrip(check);
            TwoPoints(check);
            Limits(check);
            ConfigRoundTrip(check);
            AnchorSeen(check);
            MasterFader(check);
            Offsets(check);
            Motion(check);
            DeviceOffsets(check);
            MultiPoint(check);
            ZoomFollowsDistance(check);
            WrongTiltRange(check);
            ModuleConfiguration(check);

            var noAngles = new HeadConfig { X = 1, Y = 4, Z = 4 };
            noAngles.Points = new System.Collections.Generic.List<CalibrationPoint>
            {
                new CalibrationPoint { X = 2.7, Y = 0.9, Z = 1.5 },
                new CalibrationPoint { X = 8.4, Y = 2.9, Z = 1.5 },
            };
            bool refused = !Calibration.Fit(noAngles).Ok;
            noAngles.Points.Add(new CalibrationPoint());
            check(refused && !Calibration.Fit(noAngles).Ok, "calibration: points without pan/tilt and empty points are refused");
        }

        private static void RoundTrip(Action<bool, string> check)
        {
            bool ok = true;
            int reached = 0;
            var rnd = new Random(7);
            foreach (bool standing in new[] { false, true })
                foreach (int ps in new[] { 1, -1 })
                    foreach (int ts in new[] { 1, -1 })
                    {
                        var h = Truth(standing, ps, ts, 40, ts * 20);
                        for (int i = 0; i < 200; i++)
                        {
                            var target = new Point3(rnd.NextDouble() * 10 - 2, rnd.NextDouble() * 8 - 2, standing ? 3 + rnd.NextDouble() * 2 : rnd.NextDouble() * 2);
                            var r = Aiming.Aim(h, target);
                            if (!r.Ok) continue;
                            reached++;
                            ok &= Aiming.Residual(h, target, r.Pan, r.Tilt) < 1e-4;
                        }
                    }
            check(ok && reached > 1000, "aiming: beam direction hits the target for all mounts and signs (" + reached + " targets)");
        }

        private static void TwoPoints(Action<bool, string> check)
        {
            bool ok = true;
            double worst = 0;
            int combos = 0;
            foreach (bool standing in new[] { false, true })
                foreach (int ps in new[] { 1, -1 })
                    foreach (int ts in new[] { 1, -1 })
                    {
                        var truth = Truth(standing, ps, ts, -65, ts * 90);
                        double z = standing ? 3 : 0;
                        var r1 = new Point3(5, 2, z);
                        var r2 = new Point3(1, 7, z + 0.5);
                        var a1 = Aiming.Aim(truth, r1);
                        var a2 = Aiming.Aim(truth, r2);
                        if (!a1.Ok || !a2.Ok) { ok = false; continue; }

                        // the head as the plugin knows it: only position, mounting and the two reference measurements
                        var h = new HeadConfig
                        {
                            X = truth.X, Y = truth.Y, Z = truth.Z, Standing = standing,
                            PanMin = -270, PanMax = 270, TiltMin = -135, TiltMax = 135,
                            Points = new List<CalibrationPoint>
                            {
                                new CalibrationPoint { X = r1.X, Y = r1.Y, Z = r1.Z, Pan = a1.Pan, Tilt = a1.Tilt },
                                new CalibrationPoint { X = r2.X, Y = r2.Y, Z = r2.Z, Pan = a2.Pan, Tilt = a2.Tilt }
                            }
                        };
                        var fit = Calibration.Fit(h);
                        var cal = fit.Head;
                        combos++;
                        ok &= fit.Ok && fit.Max < 1e-3;

                        var rnd = new Random(3);
                        for (int i = 0; i < 100; i++)
                        {
                            var target = new Point3(rnd.NextDouble() * 8, rnd.NextDouble() * 8, z + rnd.NextDouble());
                            var a = Aiming.Aim(cal, target);
                            if (!a.Ok) continue;
                            // judge with the REAL head: does the beam reach the target?
                            worst = Math.Max(worst, Aiming.Residual(truth, target, a.Pan, a.Tilt));
                        }
                    }
            check(ok && combos == 8 && worst < 1e-4, "aiming: two reference points recover signs and zero direction (worst miss " + worst.ToString("0.0e+0") + " deg)");
        }

        private static void ConfigRoundTrip(Action<bool, string> check)
        {
            var cfg = UwbConfig.CreateDefault();
            cfg.AimHeight = 1.7;
            cfg.Heads.Add(new HeadConfig { Name = "Kopf A", DeviceId = "dev-1", X = 1.5, Y = 2.5, Z = 6, Standing = true, PanSign = -1, TiltSign = -1, PanZero = 33.5, TiltOffset = 90, TagId = 2, Points = new List<CalibrationPoint> { new CalibrationPoint { Pan = 12.5 } }, PanScale = 1.07, MountTiltX = 1.5 });
            var copy = cfg.Clone();
            var h = copy.Heads.Count == 1 ? copy.Heads[0] : null;
            check(h != null && h.Name == "Kopf A" && h.DeviceId == "dev-1" && h.Standing && h.PanSign == -1 && h.TiltSign == -1
                  && h.PanZero == 33.5 && h.TiltOffset == 90 && h.TagId == 2 && h.Points.Count == 1 && h.Points[0].Pan == 12.5 && h.PanScale == 1.07 && h.MountTiltX == 1.5 && copy.AimHeight == 1.7,
                  "config: moving heads survive save/load (xml round trip)");
        }

        private static void Offsets(Action<bool, string> check)
        {
            var store = new TagOffsetStore();

            store.Set(1, EOffsetValue.X, 0.5, 2);
            store.Set(1, EOffsetValue.Height, -9, 1);
            var o = store.Get(1);
            check(o.X == 0.5 && o.Z == -1 && store.Get(2).X == 0, "offsets: stored per tag and limited to the range");

            store.Set(1, EOffsetValue.X, 0.5001, 2);
            store.Set(1, EOffsetValue.Y, double.NaN, 2);
            check(store.Get(1).X == 0.5 && store.Get(1).Y == 0, "offsets: tiny changes and invalid values are ignored");

            var p = o.Apply(new Point3(1, 2, 3));
            store.Set(1, EOffsetValue.Smoothing, -1, 1);
            check(p.X == 1.5 && p.Y == 2 && p.Z == 3 && store.Get(1).FollowTime(0.35) == 0 && Math.Abs(default(TagOffset).FollowTime(0.35) - 0.35) < 1e-9,
                  "offsets: floor shift is applied, follow time never negative, zero means as configured");

            check(TagOffsetStore.FromFader(0.5, 2) == 0 && TagOffsetStore.FromFader(0, 2) == -2 && TagOffsetStore.FromFader(1, 2) == 2 && TagOffsetStore.FromFader(7, 1) == 1,
                  "offsets: macro fader middle is zero, the ends are minus and plus the range");

            store.Reset(1);
            var r = store.Get(1);
            check(r.X == 0 && r.Y == 0 && r.Z == 0 && r.Smoothing == 0, "offsets: reset restores the configured values");
        }

        /// <summary>A module as the AT command manual describes it, with range reports in between.</summary>
        private sealed class FakeModule : IModuleLink
        {
            private readonly System.Collections.Generic.Queue<string> answers = new System.Collections.Generic.Queue<string>();
            public System.Collections.Generic.List<string> Received = new System.Collections.Generic.List<string>();
            public string Config = "0,0,1,1", Capacity = "10,10,0";
            private string savedConfig = "0,0,1,1";
            public bool ForgetsOnRestart, RejectsConfig, Silent;

            public void WriteLine(string line)
            {
                Received.Add(line);
                if (Silent) return;
                answers.Enqueue("AT+RANGE=tid:0,mask:07,seq:1,range:(1,2,3,0,0,0,0,0),ancid:(0,1,2,-1,-1,-1,-1,-1)");
                if (line == "AT+GETCFG?") answers.Enqueue("AT+GETCFG=" + Config);
                else if (line == "AT+GETCAP?") answers.Enqueue("AT+GETCAP=" + Capacity);
                else if (line == "AT+GETVER?") answers.Enqueue("AT+GETVER=software:v01_00_000,hardware:v01_03_000");
                else if (line.StartsWith("AT+SETCFG="))
                {
                    if (RejectsConfig) { answers.Enqueue("ERR"); return; }
                    Config = line.Substring(10);
                    answers.Enqueue("OK");
                }
                else if (line.StartsWith("AT+SETCAP=")) { Capacity = line.Substring(10); answers.Enqueue("OK"); }
                else if (line == "AT+SAVE") { savedConfig = Config; answers.Enqueue("OK"); }
                else answers.Enqueue("OK");
            }

            public string ReadLine(int timeoutMs)
            {
                if (answers.Count > 0) return answers.Dequeue();
                System.Threading.Thread.Sleep(Math.Min(timeoutMs, 5));
                return null;
            }

            public void Restarted()
            {
                answers.Clear();
                Config = ForgetsOnRestart ? "0,0,1,1" : savedConfig;
            }
        }

        private static void ModuleConfiguration(Action<bool, string> check)
        {
            var module = new FakeModule();
            var configurator = new ModuleConfigurator(module) { TimeoutMs = 100, RestartAttempts = 2 };

            var read = configurator.Read();
            check(read.Id == 0 && read.Role == 0 && read.Rate == 1 && read.Capacity == 10 && read.Version.StartsWith("software"),
                  "module: settings are read between range reports");

            var wanted = read.Copy();
            wanted.Id = 2;
            module.Received.Clear();
            var after = configurator.Write(wanted, read);
            check(after.Id == 2 && string.Join(" ", module.Received.GetRange(0, 3)) == "AT+SETCFG=2,0,1,1 AT+SAVE AT+RESTART",
                  "module: set, save, restart and read back (capacity untouched when unchanged)");

            wanted.Role = (int)EModuleRole.Anchor;
            wanted.Id = 3;
            wanted.Capacity = 20;
            module.Received.Clear();
            configurator.Write(wanted, after);
            check(module.Received.Contains("AT+SETCFG=3,1,1,1") && module.Received.Contains("AT+SETCAP=20,10,0"), "module: anchor and a changed capacity are written");

            bool Fails(Action action)
            {
                try { action(); return false; }
                catch (ModuleException) { return true; }
            }

            wanted.Id = 8; // anchors 0..7
            module.Received.Clear();
            check(Fails(() => configurator.Write(wanted, read)) && module.Received.Count == 0, "module: invalid values are not sent");
            var tag = read.Copy();
            tag.Id = 12; // capacity 10
            check(tag.Validate() != null, "module: a tag number above the capacity is refused");

            tag.Id = 4;
            module.ForgetsOnRestart = true;
            check(Fails(() => configurator.Write(tag, read)), "module: values that are lost after the restart are reported");
            module.ForgetsOnRestart = false;
            module.RejectsConfig = true;
            module.Received.Clear();
            check(Fails(() => configurator.Write(tag, read)) && !module.Received.Contains("AT+SAVE"), "module: a rejected command stops before saving");
            module.Silent = true;
            check(Fails(() => configurator.Read()), "module: a silent port is reported");
        }

        /// <summary>Real data of a head whose tilt range is larger than the 220 degrees of its description (it hit the ceiling).</summary>
        private static void WrongTiltRange(Action<bool, string> check)
        {
            var head = new HeadConfig { X = 9.1, Y = 24.4, Z = 9, TiltMin = -110, TiltMax = 110, OffsetPan = 90 };
            head.Points = new System.Collections.Generic.List<CalibrationPoint>
            {
                new CalibrationPoint { X = 17.359, Y = 1.932, Z = 1.5, Pan = 23.2, Tilt = -60.26 },
                new CalibrationPoint { X = 7.021, Y = 0.76, Z = 1.5, Pan = -4.22, Tilt = -58.34 },
                new CalibrationPoint { X = 10.72, Y = 14.96, Z = 1.5, Pan = 14.76, Tilt = -40.17 },
            };
            var fit = Calibration.Fit(head);
            check(fit.Ok && fit.ScalesFitted && fit.Head.TiltOffset == 0 && fit.Head.TiltScale > 1.18 && fit.Head.TiltScale < 1.3 && fit.Max < 3.5,
                  "calibration: an implausible tilt shift is recognised as a wrong tilt range");

            bool sameSide = true;
            foreach (var p in fit.Head.Points)
            {
                var aim = Aiming.Aim(fit.Head, new Point3(p.X, p.Y, p.Z));
                sameSide &= aim.Ok && Math.Abs(aim.Tilt - p.Tilt) < 4 && Math.Abs(aim.Pan - p.Pan) < 5;
            }
            check(sameSide, "aim: the head stays on the side it was taught on (no mirrored solution)");
        }

        private static void ZoomFollowsDistance(Action<bool, string> check)
        {
            var head = new HeadConfig { SpotDiameter = 1.5, ZoomMin = 11, ZoomMax = 25 };

            double near = SpotZoom.BeamAngle(4, 1.5), mid = SpotZoom.BeamAngle(8, 1.5), far = SpotZoom.BeamAngle(16, 1.5);
            check(near > mid && mid > far && Math.Abs(SpotZoom.BeamAngle(10, 1.5) - 8.58) < 0.01,
                  "zoom: the farther the target, the narrower the beam (a 1.5 m spot at 10 m is 8.6 deg)");

            check(Math.Abs(SpotZoom.SpotDiameter(10, SpotZoom.BeamAngle(10, 1.5)) - 1.5) < 1e-9, "zoom: beam angle and spot size convert back and forth");

            double inRange = SpotZoom.Zoom(head, 4, out bool limited1);                  // 21.2 deg: fits
            double tooNarrow = SpotZoom.Zoom(head, 20, out bool limited2);               // 4.3 deg: the narrowest zoom is 11
            double tooWide = SpotZoom.Zoom(head, 2, out bool limited3);                  // 40 deg: the widest zoom is 25
            check(!limited1 && Math.Abs(inRange - 21.2) < 0.1 && limited2 && tooNarrow == 11 && limited3 && tooWide == 25,
                  "zoom: the angle stays inside the zoom range of the lamp and says when it is limited");

            MasterRange.ToFader(inRange, 11, 25, out double fader);
            MasterRange.ToFader(11, 11, 25, out double narrowest);
            MasterRange.ToFader(25, 11, 25, out double widest);
            check(Math.Abs(fader - (inRange - 11) / 14) < 1e-9 && narrowest == 0 && widest == 1, "zoom: the master fader maps the beam angle onto the zoom range");

            check(SpotZoom.BeamAngle(0, 1.5) < 180 && !double.IsNaN(SpotZoom.BeamAngle(0, 1.5)), "zoom: a target right at the lamp gives a usable angle");
        }

        /// <summary>A head with wrong ranges (scales) and a crooked mount, pointed at several places.</summary>
        private static HeadConfig CrookedHead() => new HeadConfig
        {
            X = 6, Y = 24, Z = 9, PanSign = -1, TiltSign = 1, PanZero = 25, TiltOffset = 8,
            PanScale = 1.0, TiltScale = 1.18, MountTiltX = 1.8, MountTiltY = -1.2,
            PanMin = -270, PanMax = 270, TiltMin = -110, TiltMax = 110
        };

        private static List<CalibrationPoint> PointsFor(HeadConfig truth, Random rnd, int count, double noiseDegrees)
        {
            // spread over the room: near and far, to the left and right of the head
            var targets = new[]
            {
                new Point3(6, 18, 1.5), new Point3(6, 4, 1.5), new Point3(14, 10, 1.5), new Point3(-1, 12, 1.5), new Point3(12, 20, 1.5),
                new Point3(2, 8, 1.5), new Point3(10, 14, 1.5)
            };
            var list = new List<CalibrationPoint>();
            for (int i = 0; i < count; i++)
            {
                var a = Aiming.Aim(truth, targets[i]);
                list.Add(new CalibrationPoint
                {
                    X = targets[i].X, Y = targets[i].Y, Z = targets[i].Z,
                    Pan = a.Pan + (rnd.NextDouble() - 0.5) * 2 * noiseDegrees,
                    Tilt = a.Tilt + (rnd.NextDouble() - 0.5) * 2 * noiseDegrees
                });
            }
            return list;
        }

        private static double WorstMiss(HeadConfig truth, HeadConfig learned, Random rnd)
        {
            double worst = 0;
            for (int i = 0; i < 200; i++)
            {
                var target = new Point3(rnd.NextDouble() * 14 - 2, rnd.NextDouble() * 20 + 2, 1.5);
                var a = Aiming.Aim(learned, target);
                if (a.Ok) worst = Math.Max(worst, Aiming.Residual(truth, target, a.Pan, a.Tilt));
            }
            return worst;
        }

        private static void MultiPoint(Action<bool, string> check)
        {
            var truth = CrookedHead();
            var rnd = new Random(5);
            var blank = new HeadConfig { X = truth.X, Y = truth.Y, Z = truth.Z, PanMin = -270, PanMax = 270, TiltMin = -110, TiltMax = 110 };

            // exact measurements: the scales and the lean are recovered and the head points right everywhere
            blank.Points = PointsFor(truth, rnd, 6, 0);
            var exact = Calibration.Fit(blank);
            double miss = WorstMiss(truth, exact.Head, rnd);
            check(exact.Ok && exact.ScalesFitted && Math.Abs(exact.Head.TiltScale - 1.18) < 0.01 && exact.MountFitted && miss < 0.1,
                  "calibration: 6 points recover the tilt scale and the lean of the mount (tilt scale " + exact.Head.TiltScale.ToString("0.000")
                  + ", worst miss " + miss.ToString("0.00") + " deg)");

            // measurements that are off by up to 0.3 degrees: still clearly better than without the extra parameters
            blank.Points = PointsFor(truth, rnd, 7, 0.3);
            var noisy = Calibration.Fit(blank);
            double noisyMiss = WorstMiss(truth, noisy.Head, rnd);
            var onlyTwo = new HeadConfig { X = truth.X, Y = truth.Y, Z = truth.Z, PanMin = -270, PanMax = 270, TiltMin = -110, TiltMax = 110 };
            onlyTwo.Points = blank.Points.GetRange(0, 2);
            double twoMiss = WorstMiss(truth, Calibration.Fit(onlyTwo).Head, rnd);
            check(noisy.Ok && noisyMiss < 1.0 && noisyMiss < twoMiss, "calibration: with measurement errors 7 points beat 2 points (" + noisyMiss.ToString("0.0") + " against " + twoMiss.ToString("0.0") + " deg)");

            // two points never learn scales; they stay at 1 and the hint says what is missing
            var two = Calibration.Fit(onlyTwo);
            check(two.Ok && !two.ScalesFitted && !two.MountFitted && two.Head.TiltScale == 1 && two.Head.MountTiltX == 0 && two.Rms >= 0, "calibration: two points learn only signs and zero directions");
            // three points on a ring around the head (the same tilt) with errors: the fit is poor, and the hint says what is missing
            var ring = new HeadConfig { X = truth.X, Y = truth.Y, Z = truth.Z, PanMin = -270, PanMax = 270, TiltMin = -110, TiltMax = 110 };
            ring.Points = new List<CalibrationPoint>();
            foreach (double azimuth in new[] { 200.0, 270.0, 340.0 })
            {
                var target = new Point3(truth.X + 8 * Math.Cos(azimuth * Math.PI / 180), truth.Y + 8 * Math.Sin(azimuth * Math.PI / 180), 1.5);
                var a = Aiming.Aim(truth, target);
                ring.Points.Add(new CalibrationPoint { X = target.X, Y = target.Y, Z = target.Z, Pan = a.Pan + (rnd.NextDouble() - 0.5) * 4, Tilt = a.Tilt + (rnd.NextDouble() - 0.5) * 4 });
            }
            var weak = Calibration.Fit(ring);
            check(weak.Ok && !weak.MountFitted && weak.Hint.Contains("Tilt-Faktor"), "calibration: the hint names what a better fit still needs (rms " + weak.Rms.ToString("0.00") + ", scales " + weak.ScalesFitted + ", hint [" + weak.Hint + "])");

            // a head without any error keeps its scales at 1 (no overfitting)
            var perfect = new HeadConfig { X = truth.X, Y = truth.Y, Z = truth.Z, PanSign = 1, TiltSign = 1, PanZero = 30, TiltOffset = 0, PanMin = -270, PanMax = 270, TiltMin = -110, TiltMax = 110 };
            var perfectHead = new HeadConfig { X = truth.X, Y = truth.Y, Z = truth.Z, PanMin = -270, PanMax = 270, TiltMin = -110, TiltMax = 110 };
            perfectHead.Points = PointsFor(perfect, rnd, 6, 0.05);
            var keep = Calibration.Fit(perfectHead);
            check(keep.Ok && !keep.ScalesFitted && !keep.MountFitted && keep.Head.PanScale == 1 && keep.Head.TiltScale == 1 && keep.Rms < 0.2, "calibration: a head without scale or lean error keeps scales 1 and a straight mount");

            // files of the first version: the two fixed points become entries of the list and are no longer written
            var legacy = new UwbConfig();
            legacy.Heads.Add(new HeadConfig { Name = "alt", Ref1X = 1, Ref1Pan = 10, Ref2Y = 2, Ref2Tilt = 20 });
            foreach (var h in legacy.Heads) h.MigrateLegacyPoints();
            string xml;
            using (var ms = new System.IO.MemoryStream())
            {
                new System.Xml.Serialization.XmlSerializer(typeof(UwbConfig)).Serialize(ms, legacy);
                xml = System.Text.Encoding.UTF8.GetString(ms.ToArray());
            }
            check(legacy.Heads[0].Points.Count == 2 && legacy.Heads[0].Points[1].Tilt == 20 && !xml.Contains("Ref1X"), "config: old reference points are migrated and no longer written");
        }

        /// <summary>DMXControl adds the "Offset Pan/Tilt" of a device to the pan/tilt value and applies the range to the sum.</summary>
        private static void DeviceOffsets(Action<bool, string> check)
        {
            const double offsetPan = 35, offsetTilt = -12;

            // 1. the beam hits the target and the values stay inside the range shifted by the offset
            var head = Truth(false, -1, 1, 20, 15);
            head.OffsetPan = offsetPan;
            head.OffsetTilt = offsetTilt;
            bool hits = true, inside = true;
            int reached = 0;
            var rnd = new Random(11);
            for (int i = 0; i < 300; i++)
            {
                var target = new Point3(rnd.NextDouble() * 10 - 2, rnd.NextDouble() * 8 - 2, rnd.NextDouble() * 2);
                var r = Aiming.Aim(head, target);
                if (!r.Ok) continue;
                reached++;
                hits &= Aiming.Residual(head, target, r.Pan, r.Tilt) < 1e-4;
                inside &= r.Pan + offsetPan >= head.PanMin - 1e-6 && r.Pan + offsetPan <= head.PanMax + 1e-6
                          && r.Tilt + offsetTilt >= head.TiltMin - 1e-6 && r.Tilt + offsetTilt <= head.TiltMax + 1e-6;
            }
            check(hits && inside && reached > 100, "offsets: the head is driven with the values minus the device offset, the range applies to the real angle");

            // 2. calibrating with an offset gives the same real directions as without one
            var truth = Truth(false, 1, -1, -65, -90);
            truth.OffsetPan = offsetPan;
            truth.OffsetTilt = offsetTilt;
            var r1 = new Point3(5, 2, 0);
            var r2 = new Point3(1, 7, 0.5);
            var a1 = Aiming.Aim(truth, r1);
            var a2 = Aiming.Aim(truth, r2);
            var known = new HeadConfig
            {
                X = truth.X, Y = truth.Y, Z = truth.Z, OffsetPan = offsetPan, OffsetTilt = offsetTilt,
                Points = new List<CalibrationPoint>
                {
                    new CalibrationPoint { X = r1.X, Y = r1.Y, Z = r1.Z, Pan = a1.Pan, Tilt = a1.Tilt },
                    new CalibrationPoint { X = r2.X, Y = r2.Y, Z = r2.Z, Pan = a2.Pan, Tilt = a2.Tilt }
                }
            };
            var fit = Calibration.Fit(known);
            var cal = fit.Head;
            double err = fit.Max;
            double worst = 0;
            for (int i = 0; i < 100; i++)
            {
                var target = new Point3(rnd.NextDouble() * 8, rnd.NextDouble() * 8, rnd.NextDouble());
                var a = Aiming.Aim(cal, target);
                if (a.Ok) worst = Math.Max(worst, Aiming.Residual(truth, target, a.Pan, a.Tilt));
            }
            check(err < 1e-4 && worst < 1e-4, "offsets: two reference points recover the head with a device offset (worst miss " + worst.ToString("0.0e+0") + " deg)");

            // 3. the offset is changed in DMXControl afterwards: the learned head stays right, only the values move by the change
            const double newPan = -20, newTilt = 8;
            var changed = cal.Copy();
            changed.OffsetPan = newPan;
            changed.OffsetTilt = newTilt;
            var truthChanged = truth.Copy();
            truthChanged.OffsetPan = newPan;
            truthChanged.OffsetTilt = newTilt;
            var t = new Point3(4, 5, 1);
            var before = Aiming.Aim(cal, t);
            var after = Aiming.Aim(changed, t);
            bool shifted = before.Ok && after.Ok && Math.Abs(after.Pan - (before.Pan + offsetPan - newPan)) < 1e-6 && Math.Abs(after.Tilt - (before.Tilt + offsetTilt - newTilt)) < 1e-6;
            check(shifted && Aiming.Residual(truthChanged, t, after.Pan, after.Tilt) < 1e-4, "offsets: a changed device offset needs no new calibration");

            // 4. a large offset moves the reachable values: the pan limit of the head applies to the sum
            var limited = Truth(false, 1, 1, 0, 0);
            limited.OffsetPan = 90;
            var behind = Aiming.Aim(limited, new Point3(limited.X + 3, limited.Y, 0)); // real pan 0 -> value -90
            var side = Aiming.Aim(limited, new Point3(limited.X, limited.Y + 3, 0));  // real pan 90 -> value 0
            check(behind.Ok && Math.Abs(behind.Pan + 90) < 1e-6 && side.Ok && Math.Abs(side.Pan) < 1e-6, "offsets: pan values are real angles minus the offset");
        }

        private static void Motion(Action<bool, string> check)
        {
            var cfg = new UwbConfig { RoomXMin = 0, RoomXMax = 10, RoomYMin = 0, RoomYMax = 8, SmoothingTime = 0, AimHeight = 1.5 };
            var now = DateTime.UtcNow;
            var target = new TagState { TagId = 1, Filtered = new Point3(12, 4, 1.2), Timestamp = now };

            var s = new TagMotion().Step(target, new TagOffset { X = -1, Y = 0.5, Z = 0.25 }, cfg, 0.025, now);
            var aim = s.AimPoint(cfg);
            check(s.Filtered.X == 12 && aim.X == 9 && aim.Y == 4.5 && aim.Z == 1.75,
                  "motion: the aim is the room edge plus the offsets, at aim height plus height offset");

            check(new TagMotion().Step(target, default(TagOffset), cfg, 0.025, now.AddSeconds(TagState.LostAfterSeconds + 0.1)) == null,
                  "motion: nothing is sent for a lost tag");
        }

        private static void MasterFader(Action<bool, string> check)
        {
            bool a = MasterRange.ToFader(0, -270, 270, out double mid) && Math.Abs(mid - 0.5) < 1e-9;
            bool b = MasterRange.ToFader(-270, -270, 270, out double lo) && lo == 0 && MasterRange.ToFader(135, -135, 135, out double hi) && hi == 1;
            bool c = MasterRange.ToFader(99.67, 0, 540, out double f) && Math.Abs(f * 540 - 99.67) < 1e-9;
            check(a && b && c, "master range: degrees map linearly onto the fader of a master with matching Min/Max");
            bool outside = !MasterRange.ToFader(200, -90, 90, out double clipped) && clipped == 1 && !MasterRange.ToFader(1, 5, 5, out _);
            check(outside, "master range: angles outside Min/Max are reported and limited");
        }

        private static void AnchorSeen(Action<bool, string> check)
        {
            var cfg = UwbConfig.CreateDefault();
            var t = new UwbTracker();
            t.Configure(cfg);
            t.ProcessLine("AT+RANGE=tid:0,mask:07,seq:1,range:(300,400,350,0,0,0,0,0),ancid:(0,1,2,-1,-1,-1,-1,-1)");
            t.ProcessLine("AT+RANGE=tid:0,mask:05,seq:2,range:(300,0,350,0,0,0,0,0),ancid:(0,-1,2,-1,-1,-1,-1,-1)");
            check(t.AnchorLastSeen.ContainsKey(0) && t.AnchorLastSeen.ContainsKey(1) && t.AnchorLastSeen.ContainsKey(2) && !t.AnchorLastSeen.ContainsKey(3),
                  "anchors: last-seen time is tracked for every anchor id that reports a range");
            var s1 = t.AnchorLastSeen[1];
            System.Threading.Thread.Sleep(30);
            t.ProcessLine("AT+RANGE=tid:0,mask:05,seq:3,range:(300,0,350,0,0,0,0,0),ancid:(0,-1,2,-1,-1,-1,-1,-1)");
            check(t.AnchorLastSeen[1] == s1 && t.AnchorLastSeen[0] > s1, "anchors: a silent anchor keeps its old time stamp while the others advance");
        }

        private static void Limits(Action<bool, string> check)
        {
            var h = Truth(false, 1, 1, 0, 0);
            h.TiltMin = 0;
            h.TiltMax = 135;
            var above = Aiming.Aim(h, new Point3(h.X + 1, h.Y, h.Z + 2)); // target above a hanging head
            check(!above.Ok && above.Reason != null, "aiming: unreachable target is reported with a reason");

            var h2 = Truth(false, 1, 1, 0, 0);
            var target = new Point3(h2.X - 4, h2.Y, 0); // behind the zero direction: azimuth 180 degrees
            var near170 = Aiming.Aim(h2, target, 170);
            var nearM170 = Aiming.Aim(h2, target, -170);
            check(near170.Ok && nearM170.Ok && near170.Pan > 0 && nearM170.Pan < 0, "aiming: pan solution closest to the previous pan is chosen (no needless turn)");
        }
    }
}
