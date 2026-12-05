using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace UwbPlugin.Core
{
    public sealed class CalibrationResult
    {
        public bool Ok;

        /// <summary>The head with the learned values (a copy; the input is not changed).</summary>
        public HeadConfig Head;

        /// <summary>Angular error of every point in degrees, in the order of the points.</summary>
        public double[] Errors = new double[0];

        public double Rms;
        public double Max;
        public int WorstIndex;

        public bool ScalesFitted;
        public bool MountFitted;

        /// <summary>What was learned and how well, in one text.</summary>
        public string Message = string.Empty;

        /// <summary>What is missing for the scales and the mount tilt (empty when nothing is).</summary>
        public string Hint = string.Empty;
    }

    /// <summary>
    /// Learns how a head is mounted from the points it was pointed at: the signs of pan and tilt, the zero direction and,
    /// when the points allow it, the real range of pan and tilt (scales) and the lean of the mount. All values are fitted
    /// together (least squares), so every point counts and none is just a check.
    /// </summary>
    public static class Calibration
    {
        /// <summary>Needed for the scale of the tilt: the tilt values of the points have to differ by this many degrees.</summary>
        public const double MinTiltSpread = 12;

        /// <summary>Needed for the scale of the pan.</summary>
        public const double MinPanSpread = 30;

        /// <summary>Needed for the lean of the mount: the points have to cover different directions.</summary>
        public const double MinMountPanSpread = 45;

        /// <summary>Scales and lean need points to spare: with fewer the measurement errors would be learned as well.</summary>
        public const int MinPointsForScales = 4;
        public const int MinPointsForMount = 5;

        // a moving head has tilt zero in the middle of its range; more offset than this hints at a wrong range instead
        private const double PlausibleTiltOffset = 6;

        private const double Rad = Math.PI / 180.0;

        // parameter vector: pan zero, tilt offset, pan scale, tilt scale, lean towards X, lean towards Y
        private const int PAN_ZERO = 0, TILT_OFFSET = 1, PAN_SCALE = 2, TILT_SCALE = 3, MOUNT_X = 4, MOUNT_Y = 5, COUNT = 6;

        // typical measurement noise of a point (radians): the scale of the prior knowledge below
        private const double NOISE = 0.01;

        // how far the scales and the lean are expected to be away from "perfect" (a prior, it keeps weak data in check)
        private const double SCALE_SIGMA = 0.30;
        private const double MOUNT_SIGMA_DEGREES = 8.0;

        public static CalibrationResult Fit(HeadConfig head)
        {
            var points = head.Points.ToList();
            if (points.Count < 2)
                return new CalibrationResult { Message = "Für das Einlernen werden mindestens 2 Punkte gebraucht." };

            // points without data would be calculated silently into a nonsense alignment
            int empty = points.FindIndex(p => p.X == 0 && p.Y == 0 && p.Z == 0 && p.Pan == 0 && p.Tilt == 0);
            if (empty >= 0)
                return new CalibrationResult { Message = "Punkt " + (empty + 1) + " ist leer: bitte ausfüllen oder entfernen." };
            bool samePlace = points.All(p => Math.Abs(p.X - points[0].X) < 0.5 && Math.Abs(p.Y - points[0].Y) < 0.5 && Math.Abs(p.Z - points[0].Z) < 0.5);
            bool sameAngles = points.All(p => Math.Abs(p.Pan - points[0].Pan) < 0.5 && Math.Abs(p.Tilt - points[0].Tilt) < 0.5);
            if (sameAngles && !samePlace)
                return new CalibrationResult
                {
                    Message = "Alle Punkte haben dieselben Pan/Tilt-Werte, obwohl sie an verschiedenen Orten liegen. "
                              + "Die Werte wurden nicht vom Gerät übernommen: Gerät zuordnen, Punkt wählen und \"Pan/Tilt vom Gerät\" drücken, oder von Hand eintragen."
                };

            var targets = points.Select(p => Unit(p.X - head.X, p.Y - head.Y, p.Z - head.Z)).ToArray();
            if (targets.Any(t => t == null))
                return new CalibrationResult { Message = "Ein Punkt liegt in der Lampe: Position der Punkte oder der Lampe prüfen." };

            // start without scales and lean
            var start = head.Copy();
            start.PanScale = 1;
            start.TiltScale = 1;
            start.MountTiltX = 0;
            start.MountTiltY = 0;

            // 1. signs and zero direction: try all four sign combinations, keep the one that fits best
            HeadConfig best = null;
            double[] bestP = null;
            double bestCost = double.MaxValue;
            foreach (int ps in new[] { 1, -1 })
                foreach (int ts in new[] { 1, -1 })
                {
                    var init = Aiming.CalibrateOnePoint(start, new Point3(points[0].X, points[0].Y, points[0].Z), points[0].Pan, points[0].Tilt, ps, ts);
                    var p = ToVector(init);
                    double cost = Solve(init, points, targets, p, new[] { PAN_ZERO, TILT_OFFSET });
                    if (cost < bestCost)
                    {
                        bestCost = cost;
                        best = init;
                        bestP = p;
                    }
                }

            var simple = FromVector(best, bestP);
            double simpleRms = Rms(simple, points, targets);

            double tiltSpread = points.Max(p => p.Tilt) - points.Min(p => p.Tilt);

            // Points on one side of the lamp fit "tilt shifted" and "tilt range wrong" about equally well, but only one of
            // them is right on the other side. A shift of the zero point is mechanically implausible, a wrong range in the
            // device description is not: take the range as long as it explains the points nearly as well.
            bool centred = false;
            double centre = (head.TiltMin + head.TiltMax) / 2.0;
            if (Math.Abs(simple.TiltOffset - centre) > PlausibleTiltOffset && tiltSpread >= MinTiltSpread && points.Count >= 3)
            {
                var p = (double[])bestP.Clone();
                p[TILT_OFFSET] = centre;
                var template = FromVector(best, p);
                Solve(template, points, targets, p, new[] { PAN_ZERO, TILT_SCALE });
                var alternative = FromVector(template, p);
                double alternativeRms = Rms(alternative, points, targets);
                if (alternativeRms <= Math.Max(1.0, 1.5 * simpleRms))
                {
                    simple = alternative;
                    simpleRms = alternativeRms;
                    bestP = p;
                    centred = true;
                }
            }

            // 2. scales and lean, as far as the points allow
            double panSpread = points.Max(p => p.Pan) - points.Min(p => p.Pan);
            var active = new List<int> { PAN_ZERO, TILT_OFFSET };
            bool tryTilt = points.Count >= MinPointsForScales && tiltSpread >= MinTiltSpread;
            bool tryPan = points.Count >= MinPointsForScales && panSpread >= MinPanSpread;
            bool tryMount = points.Count >= MinPointsForMount && panSpread >= MinMountPanSpread;
            if (tryPan) active.Add(PAN_SCALE);
            if (tryTilt) active.Add(TILT_SCALE);
            if (tryMount) { active.Add(MOUNT_X); active.Add(MOUNT_Y); }

            var fitted = simple;
            bool scales = centred, mount = false;
            if (active.Count > 2)
            {
                var p = (double[])bestP.Clone();
                Solve(FromVector(best, p), points, targets, p, active.ToArray());
                var extended = FromVector(best, p);
                double extendedRms = Rms(extended, points, targets);

                // only worth it when the simple model does not fit and the extended one is clearly better
                if (simpleRms > 0.5 && extendedRms < 0.7 * simpleRms)
                {
                    fitted = extended;
                    scales = (tryPan && Math.Abs(extended.PanScale - 1) > 0.002) || (tryTilt && Math.Abs(extended.TiltScale - 1) > 0.002);
                    mount = tryMount && (Math.Abs(extended.MountTiltX) > 0.05 || Math.Abs(extended.MountTiltY) > 0.05);
                }
            }

            fitted.PanZero = Aiming.Normalize(fitted.PanZero);

            var errors = points.Select((pt, i) => Error(fitted, pt, targets[i])).ToArray();
            int worst = Array.IndexOf(errors, errors.Max());
            double rms = Math.Sqrt(errors.Sum(e => e * e) / errors.Length);

            var result = new CalibrationResult
            {
                Ok = true,
                Head = fitted,
                Errors = errors,
                Rms = rms,
                Max = errors[worst],
                WorstIndex = worst,
                ScalesFitted = scales,
                MountFitted = mount
            };
            result.Message = Describe(result, points.Count);
            result.Hint = Missing(points.Count, tiltSpread, panSpread, rms, tryPan, tryTilt, tryMount);
            return result;
        }

        private static string Describe(CalibrationResult r, int count)
        {
            var ci = CultureInfo.CurrentCulture;
            var text = string.Format(ci, "Eingelernt aus {0} Punkten: Fehler im Mittel {1:0.0}°, am größten {2:0.0}° (Punkt {3}).", count, r.Rms, r.Max, r.WorstIndex + 1);
            if (r.ScalesFitted)
                text += string.Format(ci, " Winkelfaktoren: Pan {0:0.000}, Tilt {1:0.000}.", r.Head.PanScale, r.Head.TiltScale);
            if (r.MountFitted)
                text += string.Format(ci, " Neigung der Aufhängung: {0:0.0}° zu +X, {1:0.0}° zu +Y.", r.Head.MountTiltX, r.Head.MountTiltY);
            if (r.Max > 2)
                text += " Der Fehler ist groß: Lampenposition, Punkte (auch ihr Z) und Pan/Tilt-Werte prüfen.";
            return text;
        }

        /// <summary>What the points would need to give more (only when the fit is still not good).</summary>
        private static string Missing(int count, double tiltSpread, double panSpread, double rms, bool triedPan, bool triedTilt, bool triedMount)
        {
            if (rms <= 0.5 || (triedPan && triedTilt && triedMount))
                return string.Empty;
            var ci = CultureInfo.CurrentCulture;
            var parts = new List<string>();
            if (!triedTilt)
                parts.Add(string.Format(ci, "Tilt-Faktor: mindestens {2} Punkte mit {0:0}° Tilt-Unterschied (jetzt {1:0}°)", MinTiltSpread, tiltSpread, MinPointsForScales));
            if (!triedPan)
                parts.Add(string.Format(ci, "Pan-Faktor: mindestens {2} Punkte mit {0:0}° Pan-Unterschied (jetzt {1:0}°)", MinPanSpread, panSpread, MinPointsForScales));
            if (!triedMount)
                parts.Add(string.Format(ci, "Neigung der Aufhängung: mindestens {1} Punkte mit {0:0}° Pan-Unterschied", MinMountPanSpread, MinPointsForMount));
            return "Der Fehler ist noch hoch. Für mehr Genauigkeit fehlt: " + string.Join("; ", parts) + ".";
        }

        #region Model fit

        private static double[] ToVector(HeadConfig h) =>
            new[] { h.PanZero, h.TiltOffset, h.PanScale, h.TiltScale, h.MountTiltX, h.MountTiltY };

        private static HeadConfig FromVector(HeadConfig template, double[] p)
        {
            var c = template.Copy();
            c.PanZero = p[PAN_ZERO];
            c.TiltOffset = p[TILT_OFFSET];
            c.PanScale = p[PAN_SCALE];
            c.TiltScale = p[TILT_SCALE];
            c.MountTiltX = p[MOUNT_X];
            c.MountTiltY = p[MOUNT_Y];
            return c;
        }

        private static double[] Unit(double x, double y, double z)
        {
            double len = Math.Sqrt(x * x + y * y + z * z);
            return len < 1e-9 ? null : new[] { x / len, y / len, z / len };
        }

        /// <summary>Angle between the direction the model gives for a point and the direction to the point, in degrees.</summary>
        private static double Error(HeadConfig h, CalibrationPoint p, double[] target)
        {
            var d = Aiming.Direction(h, p.Pan, p.Tilt);
            double dot = d.X * target[0] + d.Y * target[1] + d.Z * target[2];
            return Math.Acos(Math.Max(-1, Math.Min(1, dot))) / Rad;
        }

        private static double Rms(HeadConfig h, List<CalibrationPoint> points, double[][] targets)
        {
            double sum = 0;
            for (int i = 0; i < points.Count; i++)
            {
                double e = Error(h, points[i], targets[i]);
                sum += e * e;
            }
            return Math.Sqrt(sum / points.Count);
        }

        /// <summary>Differences between the predicted and the wanted direction of all points, plus the prior of scales and lean.</summary>
        private static double[] Residuals(HeadConfig template, List<CalibrationPoint> points, double[][] targets, double[] p, int[] active)
        {
            var h = FromVector(template, p);
            var r = new List<double>(points.Count * 3 + 4);
            for (int i = 0; i < points.Count; i++)
            {
                var d = Aiming.Direction(h, points[i].Pan, points[i].Tilt);
                r.Add(d.X - targets[i][0]);
                r.Add(d.Y - targets[i][1]);
                r.Add(d.Z - targets[i][2]);
            }

            // scales close to 1 and a straight mount are more likely than the opposite: that keeps weak data from running away
            foreach (int a in active)
            {
                if (a == PAN_SCALE || a == TILT_SCALE)
                    r.Add((p[a] - 1) / SCALE_SIGMA * NOISE);
                else if (a == MOUNT_X || a == MOUNT_Y)
                    r.Add(p[a] / MOUNT_SIGMA_DEGREES * NOISE);
            }
            return r.ToArray();
        }

        private static double Sum(double[] r)
        {
            double s = 0;
            foreach (double v in r) s += v * v;
            return s;
        }

        /// <summary>Levenberg-Marquardt over the active parameters; changes <paramref name="p"/> and returns the final cost.</summary>
        private static double Solve(HeadConfig template, List<CalibrationPoint> points, double[][] targets, double[] p, int[] active)
        {
            double[] lower = { -720, -720, 0.6, 0.6, -15, -15 };
            double[] upper = { 720, 720, 1.6, 1.6, 15, 15 };
            double[] step = { 1e-4, 1e-4, 1e-6, 1e-6, 1e-4, 1e-4 };

            var r = Residuals(template, points, targets, p, active);
            double cost = Sum(r);
            double lambda = 1e-3;
            int n = active.Length;

            for (int iteration = 0; iteration < 300; iteration++)
            {
                // Jacobian by finite differences
                var jacobian = new double[r.Length, n];
                for (int j = 0; j < n; j++)
                {
                    var q = (double[])p.Clone();
                    q[active[j]] += step[active[j]];
                    var rq = Residuals(template, points, targets, q, active);
                    for (int i = 0; i < r.Length; i++)
                        jacobian[i, j] = (rq[i] - r[i]) / step[active[j]];
                }

                var jtj = new double[n, n];
                var jtr = new double[n];
                for (int a = 0; a < n; a++)
                {
                    for (int i = 0; i < r.Length; i++)
                        jtr[a] += jacobian[i, a] * r[i];
                    for (int b = 0; b < n; b++)
                        for (int i = 0; i < r.Length; i++)
                            jtj[a, b] += jacobian[i, a] * jacobian[i, b];
                }

                bool improved = false;
                for (int attempt = 0; attempt < 12; attempt++)
                {
                    var damped = (double[,])jtj.Clone();
                    for (int a = 0; a < n; a++)
                        damped[a, a] += lambda * Math.Max(jtj[a, a], 1e-9);

                    if (!SolveLinear(damped, jtr, n, out double[] delta))
                    {
                        lambda *= 10;
                        continue;
                    }

                    var q = (double[])p.Clone();
                    for (int j = 0; j < n; j++)
                        q[active[j]] = Math.Max(lower[active[j]], Math.Min(upper[active[j]], q[active[j]] - delta[j]));

                    var rq = Residuals(template, points, targets, q, active);
                    double qCost = Sum(rq);
                    if (qCost < cost)
                    {
                        double gain = cost - qCost;
                        Array.Copy(q, p, p.Length);
                        r = rq;
                        cost = qCost;
                        lambda = Math.Max(lambda / 4, 1e-12);
                        improved = true;
                        if (gain < 1e-16)
                            return cost;
                        break;
                    }
                    lambda *= 4;
                }

                if (!improved)
                    break;
            }
            return cost;
        }

        private static bool SolveLinear(double[,] a, double[] b, int n, out double[] x)
        {
            x = new double[n];
            var m = new double[n, n + 1];
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++) m[i, j] = a[i, j];
                m[i, n] = b[i];
            }
            for (int c = 0; c < n; c++)
            {
                int pivot = c;
                for (int r = c + 1; r < n; r++)
                    if (Math.Abs(m[r, c]) > Math.Abs(m[pivot, c])) pivot = r;
                if (Math.Abs(m[pivot, c]) < 1e-18) return false;
                if (pivot != c)
                    for (int k = 0; k <= n; k++) { double t = m[c, k]; m[c, k] = m[pivot, k]; m[pivot, k] = t; }
                for (int r = 0; r < n; r++)
                {
                    if (r == c) continue;
                    double f = m[r, c] / m[c, c];
                    for (int k = c; k <= n; k++) m[r, k] -= f * m[c, k];
                }
            }
            for (int i = 0; i < n; i++) x[i] = m[i, n] / m[i, i];
            return true;
        }

        #endregion
    }
}
