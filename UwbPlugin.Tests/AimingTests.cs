using System;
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
            Calibration(check);
            Limits(check);
            ConfigRoundTrip(check);
            AnchorSeen(check);
            MasterFader(check);
            Offsets(check);
            Motion(check);
            DeviceOffsets(check);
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

        private static void Calibration(Action<bool, string> check)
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
                            Ref1X = r1.X, Ref1Y = r1.Y, Ref1Z = r1.Z, Ref1Pan = a1.Pan, Ref1Tilt = a1.Tilt,
                            Ref2X = r2.X, Ref2Y = r2.Y, Ref2Z = r2.Z, Ref2Pan = a2.Pan, Ref2Tilt = a2.Tilt
                        };
                        var cal = Aiming.CalibrateTwoPoints(h, out double err);
                        combos++;
                        ok &= err < 1e-4;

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
            cfg.Heads.Add(new HeadConfig { Name = "Kopf A", DeviceId = "dev-1", X = 1.5, Y = 2.5, Z = 6, Standing = true, PanSign = -1, TiltSign = -1, PanZero = 33.5, TiltOffset = 90, TagId = 2, Ref2Pan = 12.5 });
            var copy = cfg.Clone();
            var h = copy.Heads.Count == 1 ? copy.Heads[0] : null;
            check(h != null && h.Name == "Kopf A" && h.DeviceId == "dev-1" && h.Standing && h.PanSign == -1 && h.TiltSign == -1
                  && h.PanZero == 33.5 && h.TiltOffset == 90 && h.TagId == 2 && h.Ref2Pan == 12.5 && copy.AimHeight == 1.7,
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
                Ref1X = r1.X, Ref1Y = r1.Y, Ref1Z = r1.Z, Ref1Pan = a1.Pan, Ref1Tilt = a1.Tilt,
                Ref2X = r2.X, Ref2Y = r2.Y, Ref2Z = r2.Z, Ref2Pan = a2.Pan, Ref2Tilt = a2.Tilt
            };
            var cal = Aiming.CalibrateTwoPoints(known, out double err);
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
