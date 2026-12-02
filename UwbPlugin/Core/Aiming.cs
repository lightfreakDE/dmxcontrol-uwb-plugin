using System;
using System.Collections.Generic;
using System.Linq;

namespace UwbPlugin.Core
{
    /// <summary>
    /// A moving head in the room: position, mounting and the mapping between DMX pan/tilt angles (degrees,
    /// as shown by DMXControl) and the real beam direction.
    ///
    /// Model: pan turns around the vertical axis, tilt swings the beam away from the vertical.
    ///   azimuth  = PanZero + PanSign * pan                 (degrees, 0 = +X axis, counter-clockwise seen from above)
    ///   theta    = TiltSign * (tilt - TiltOffset)          (degrees away from straight down / up)
    /// A hanging head has theta = 0 pointing to the floor, a standing head to the ceiling.
    /// </summary>
    public class HeadConfig
    {
        public string Name { get; set; } = "Kopf";

        /// <summary>DMXControl device id (used when the angles are written to the Positionmapping).</summary>
        private string deviceId = string.Empty;

        public string DeviceId
        {
            get => deviceId;
            set
            {
                if (value != null) deviceId = value; // a ComboBox writes null while its list is replaced
            }
        }

        public bool Enabled { get; set; } = true;

        private string masterId = string.Empty;

        /// <summary>PositionMaster that receives this head's calculated pan/tilt (created automatically if empty).</summary>
        public string MasterId
        {
            get => masterId;
            set
            {
                if (value != null) masterId = value; // a ComboBox writes null while its list is replaced
            }
        }

        /// <summary>ID of the master the plugin created (or took over) for this head: only such a master is configured by the plugin.</summary>
        public string OwnedMasterId { get; set; } = string.Empty;

        /// <summary>Write the calculated angles into the head's PositionMaster.</summary>
        public bool DriveMaster { get; set; } = true;

        /// <summary>Tag this head follows (-1 = none).</summary>
        public int TagId { get; set; }

        /// <summary>Position of the pan/tilt axes in meters.</summary>
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; } = 5;

        /// <summary>true = standing on the floor (beam to the ceiling at tilt zero), false = hanging.</summary>
        public bool Standing { get; set; }

        public int PanSign { get; set; } = 1;
        public int TiltSign { get; set; } = 1;
        public double PanZero { get; set; }
        public double TiltOffset { get; set; }

        /// <summary>
        /// Range of the device in degrees. It applies to the real angle (the value DMXControl shows plus the offset
        /// below), so the values the head is driven with can reach from PanMin - OffsetPan to PanMax - OffsetPan.
        /// </summary>
        public double PanMin { get; set; } = -270;
        public double PanMax { get; set; } = 270;
        public double TiltMin { get; set; } = -135;
        public double TiltMax { get; set; } = 135;

        /// <summary>
        /// "Offset Pan" / "Offset Tilt" of the device in DMXControl: it is added to the pan/tilt value (a head set to
        /// pan 10 with an offset of -5 moves to 5 degrees). Taken from the device when one is linked.
        /// </summary>
        public double OffsetPan { get; set; }
        public double OffsetTilt { get; set; }

        // two reference points the head was manually pointed at (for the calibration)
        public double Ref1X { get; set; }
        public double Ref1Y { get; set; }
        public double Ref1Z { get; set; }
        public double Ref1Pan { get; set; }
        public double Ref1Tilt { get; set; }
        public double Ref2X { get; set; }
        public double Ref2Y { get; set; }
        public double Ref2Z { get; set; }
        public double Ref2Pan { get; set; }
        public double Ref2Tilt { get; set; }

        public HeadConfig Copy() => (HeadConfig)MemberwiseClone();
    }

    public struct AimResult
    {
        public bool Ok;
        public double Pan;
        public double Tilt;
        public string Reason;
    }

    public static class Aiming
    {
        private const double Rad = Math.PI / 180.0;

        /// <summary>Unit direction of the beam for the given pan/tilt values (as DMXControl shows them, without the device offset).</summary>
        public static Point3 Direction(HeadConfig h, double pan, double tilt)
        {
            double az = (h.PanZero + h.PanSign * (pan + h.OffsetPan)) * Rad;
            double th = h.TiltSign * (tilt + h.OffsetTilt - h.TiltOffset) * Rad;
            double vertical = Math.Cos(th) * (h.Standing ? 1 : -1);
            return new Point3(Math.Sin(th) * Math.Cos(az), Math.Sin(th) * Math.Sin(az), vertical);
        }

        /// <summary>
        /// Pan/tilt values (without the device offset, as DMXControl takes them) that point the head at <paramref name="target"/>.
        /// The range of the head is checked against the real angle, which includes the offset.
        /// </summary>
        /// <param name="previousPan">When given, the solution closest to it is preferred (no needless 360 degree turns).</param>
        public static AimResult Aim(HeadConfig h, Point3 target, double? previousPan = null)
        {
            double dx = target.X - h.X, dy = target.Y - h.Y, dz = target.Z - h.Z;
            double horizontal = Math.Sqrt(dx * dx + dy * dy);
            if (horizontal < 1e-6 && Math.Abs(dz) < 1e-6)
                return new AimResult { Reason = "Ziel liegt in der Lampe" };

            double azimuth = Math.Atan2(dy, dx) / Rad;
            double theta0 = Math.Atan2(horizontal, h.Standing ? dz : -dz) / Rad; // 0..180

            AimResult best = default(AimResult);
            double bestScore = double.MaxValue;
            string reason = "Ziel liegt ausserhalb des Pan/Tilt-Bereichs";

            // the same direction is reached by (azimuth, +theta) and (azimuth + 180, -theta)
            foreach (var branch in new[] { Tuple.Create(azimuth, theta0), Tuple.Create(azimuth + 180.0, -theta0) })
            {
                // real angles of the device (with offset); the values to drive it with are these minus the offset
                double tilt = h.TiltOffset + h.TiltSign * branch.Item2;
                if (tilt < h.TiltMin - 1e-9 || tilt > h.TiltMax + 1e-9)
                    continue;

                double panBase = h.PanSign * (branch.Item1 - h.PanZero);
                // all equivalent pan angles (multiples of 360 degrees) inside the range
                double start = Math.Ceiling((h.PanMin - panBase) / 360.0 - 1e-9);
                for (double k = start; panBase + 360.0 * k <= h.PanMax + 1e-9; k++)
                {
                    double pan = panBase + 360.0 * k;
                    double reference = previousPan.HasValue ? previousPan.Value + h.OffsetPan : (h.PanMin + h.PanMax) / 2.0;
                    double score = Math.Abs(pan - reference);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = new AimResult { Ok = true, Pan = pan - h.OffsetPan, Tilt = tilt - h.OffsetTilt };
                    }
                }
            }

            if (!best.Ok)
                best.Reason = reason;
            return best;
        }

        /// <summary>
        /// Teaches the head's zero direction with one reference point, for the given signs: the head was pointed at
        /// <paramref name="reference"/> and showed <paramref name="pan"/> / <paramref name="tilt"/> (degrees).
        /// </summary>
        public static HeadConfig CalibrateOnePoint(HeadConfig h, Point3 reference, double pan, double tilt, int panSign, int tiltSign)
        {
            var c = h.Copy();
            c.PanSign = panSign;
            c.TiltSign = tiltSign;

            double dx = reference.X - h.X, dy = reference.Y - h.Y, dz = reference.Z - h.Z;
            double horizontal = Math.Sqrt(dx * dx + dy * dy);
            double azimuth = Math.Atan2(dy, dx) / Rad;
            double theta = Math.Atan2(horizontal, h.Standing ? dz : -dz) / Rad;

            // the head turned to the shown values plus its device offset
            c.PanZero = Normalize(azimuth - panSign * (pan + h.OffsetPan));
            c.TiltOffset = tilt + h.OffsetTilt - tiltSign * theta;
            return c;
        }

        /// <summary>
        /// Teaches signs and zero directions from two reference points: tries all sign combinations and keeps
        /// the one whose prediction for the second point is closest to what the head really showed.
        /// </summary>
        public static HeadConfig CalibrateTwoPoints(HeadConfig h, out double errorDegrees)
        {
            var p1 = new Point3(h.Ref1X, h.Ref1Y, h.Ref1Z);
            var p2 = new Point3(h.Ref2X, h.Ref2Y, h.Ref2Z);

            HeadConfig best = null;
            errorDegrees = double.MaxValue;
            foreach (int ps in new[] { 1, -1 })
                foreach (int ts in new[] { 1, -1 })
                {
                    var c = CalibrateOnePoint(h, p1, h.Ref1Pan, h.Ref1Tilt, ps, ts);
                    double err = Residual(c, p2, h.Ref2Pan, h.Ref2Tilt);
                    if (err < errorDegrees)
                    {
                        errorDegrees = err;
                        best = c;
                    }
                }
            return best;
        }

        /// <summary>Angular difference in degrees between the beam of the given pan/tilt and the direction to a point.</summary>
        public static double Residual(HeadConfig h, Point3 target, double pan, double tilt)
        {
            var d = Direction(h, pan, tilt);
            double dx = target.X - h.X, dy = target.Y - h.Y, dz = target.Z - h.Z;
            double len = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (len < 1e-9) return 0;
            double dot = (d.X * dx + d.Y * dy + d.Z * dz) / len;
            return Math.Acos(Math.Max(-1, Math.Min(1, dot))) / Rad;
        }

        private static double Normalize(double deg)
        {
            deg %= 360.0;
            if (deg > 180) deg -= 360;
            if (deg <= -180) deg += 360;
            return deg;
        }
    }
}
