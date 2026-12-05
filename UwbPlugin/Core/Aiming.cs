using System;
using System.Collections.Generic;
using System.Linq;

namespace UwbPlugin.Core
{
    /// <summary>One position the head was manually pointed at, with the pan/tilt it showed there (for the calibration).</summary>
    public class CalibrationPoint
    {
        /// <summary>Position of the lit point in meters (the place of the tag).</summary>
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }

        /// <summary>Pan/tilt of the head at that moment, as DMXControl shows them (without the device offset).</summary>
        public double Pan { get; set; }
        public double Tilt { get; set; }

        public CalibrationPoint Copy() => (CalibrationPoint)MemberwiseClone();
    }

    /// <summary>
    /// A moving head in the room: position, mounting and the mapping between DMX pan/tilt angles (degrees,
    /// as shown by DMXControl) and the real beam direction.
    ///
    /// Model: pan turns around the pan axis, tilt swings the beam away from it. With phi = pan + OffsetPan and
    /// tau = tilt + OffsetTilt (the real angles of the device):
    ///   azimuth  = PanZero + PanSign * PanScale * phi                 (degrees, 0 = +X axis, counter-clockwise seen from above)
    ///   theta    = TiltSign * TiltScale * (tau - TiltOffset)          (degrees away from straight down / up)
    /// A hanging head has theta = 0 pointing to the floor, a standing head to the ceiling. The scales correct a
    /// range that differs from the one the device description names; the mount tilt turns the pan axis away from
    /// the vertical (a head that hangs slightly crooked).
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

        /// <summary>Fixed key of the head (survives a rename); assigned by the service, empty in old configurations.</summary>
        public string Id { get; set; } = string.Empty;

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

        /// <summary>Real degrees per degree of the value: 1 = the range of the device description is right.</summary>
        public double PanScale { get; set; } = 1;
        public double TiltScale { get; set; } = 1;

        /// <summary>The pan axis leans by these degrees towards +X and +Y (a head that hangs crooked).</summary>
        public double MountTiltX { get; set; }
        public double MountTiltY { get; set; }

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

        /// <summary>The points the head was pointed at for the calibration (replaced as a whole, never changed in place).</summary>
        public List<CalibrationPoint> Points { get; set; } = new List<CalibrationPoint>();

        /// <summary>Zoom follows the distance: the lamp is zoomed so that the light spot keeps its size.</summary>
        public bool ZoomEnabled { get; set; }

        /// <summary>Wanted diameter of the light spot at the aim point in meters.</summary>
        public double SpotDiameter { get; set; } = 1.5;

        /// <summary>The zoom range of the device in degrees of the beam angle (taken from the device when one is linked).</summary>
        public double ZoomMin { get; set; } = 11;
        public double ZoomMax { get; set; } = 25;

        /// <summary>ParameterMaster that receives the zoom (created automatically if empty).</summary>
        private string zoomMasterId = string.Empty;

        public string ZoomMasterId
        {
            get => zoomMasterId;
            set
            {
                if (value != null) zoomMasterId = value; // a ComboBox writes null while its list is replaced
            }
        }

        public string OwnedZoomMasterId { get; set; } = string.Empty;

        // The first version had exactly two fixed reference points. They are still read from old files, but no longer written.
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

        public bool ShouldSerializeRef1X() => false;
        public bool ShouldSerializeRef1Y() => false;
        public bool ShouldSerializeRef1Z() => false;
        public bool ShouldSerializeRef1Pan() => false;
        public bool ShouldSerializeRef1Tilt() => false;
        public bool ShouldSerializeRef2X() => false;
        public bool ShouldSerializeRef2Y() => false;
        public bool ShouldSerializeRef2Z() => false;
        public bool ShouldSerializeRef2Pan() => false;
        public bool ShouldSerializeRef2Tilt() => false;

        /// <summary>Turns the two fixed reference points of old files into entries of <see cref="Points"/>.</summary>
        public void MigrateLegacyPoints()
        {
            if (Points.Count > 0)
                return;

            bool any1 = Ref1X != 0 || Ref1Y != 0 || Ref1Z != 0 || Ref1Pan != 0 || Ref1Tilt != 0;
            bool any2 = Ref2X != 0 || Ref2Y != 0 || Ref2Z != 0 || Ref2Pan != 0 || Ref2Tilt != 0;
            var list = new List<CalibrationPoint>();
            if (any1) list.Add(new CalibrationPoint { X = Ref1X, Y = Ref1Y, Z = Ref1Z, Pan = Ref1Pan, Tilt = Ref1Tilt });
            if (any2) list.Add(new CalibrationPoint { X = Ref2X, Y = Ref2Y, Z = Ref2Z, Pan = Ref2Pan, Tilt = Ref2Tilt });
            Points = list;
            Ref1X = Ref1Y = Ref1Z = Ref1Pan = Ref1Tilt = 0;
            Ref2X = Ref2Y = Ref2Z = Ref2Pan = Ref2Tilt = 0;
        }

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

        // tilt angles this close to the pan axis count for both sides
        private const double SideTolerance = 5;

        /// <summary>Unit direction of the beam for the given pan/tilt values (as DMXControl shows them, without the device offset).</summary>
        public static Point3 Direction(HeadConfig h, double pan, double tilt)
        {
            double az = (h.PanZero + h.PanSign * h.PanScale * (pan + h.OffsetPan)) * Rad;
            double th = h.TiltSign * h.TiltScale * (tilt + h.OffsetTilt - h.TiltOffset) * Rad;
            double vertical = Math.Cos(th) * (h.Standing ? 1 : -1);
            var local = new Point3(Math.Sin(th) * Math.Cos(az), Math.Sin(th) * Math.Sin(az), vertical);
            return MountToWorld(h, local);
        }

        /// <summary>
        /// Pan/tilt values (without the device offset, as DMXControl takes them) that point the head at <paramref name="target"/>.
        /// The range of the head is checked against the real angle, which includes the offset.
        /// </summary>
        /// <param name="previousPan">When given, the solution closest to it is preferred (no needless 360 degree turns).</param>
        public static AimResult Aim(HeadConfig h, Point3 target, double? previousPan = null)
        {
            double dx = target.X - h.X, dy = target.Y - h.Y, dz = target.Z - h.Z;
            if (Math.Sqrt(dx * dx + dy * dy) < 1e-6 && Math.Abs(dz) < 1e-6)
                return new AimResult { Reason = "Ziel liegt in der Lampe" };

            // direction as seen from the head: undo the lean of the mount
            var local = WorldToMount(h, new Point3(dx, dy, dz));
            double horizontal = Math.Sqrt(local.X * local.X + local.Y * local.Y);
            double azimuth = Math.Atan2(local.Y, local.X) / Rad;
            double theta0 = Math.Atan2(horizontal, h.Standing ? local.Z : -local.Z) / Rad; // 0..180

            AimResult best = default(AimResult);
            double bestScore = double.MaxValue;
            string reason = "Ziel liegt ausserhalb des Pan/Tilt-Bereichs";

            // one turn of the beam (360 degrees) is 360 / scale degrees of the pan value
            double turn = 360.0 / Math.Max(h.PanScale, 1e-6);

            // Every direction can be reached tilting to either side. Stay on the side the head was taught on: the other one
            // is only extrapolated, and a small error of the tilt range or zero point shows there twice.
            int taughtSide = 0;
            if (h.Points.Count > 0)
            {
                double mean = 0;
                foreach (var p in h.Points)
                    mean += p.Tilt + h.OffsetTilt - h.TiltOffset;
                mean /= h.Points.Count;
                if (Math.Abs(mean) > SideTolerance)
                    taughtSide = Math.Sign(mean);
            }

            // the same direction is reached by (azimuth, +theta) and (azimuth + 180, -theta)
            foreach (var branch in new[] { Tuple.Create(azimuth, theta0), Tuple.Create(azimuth + 180.0, -theta0) })
            {
                // real angles of the device (with offset); the values to drive it with are these minus the offset
                double tilt = h.TiltOffset + h.TiltSign * branch.Item2 / Math.Max(h.TiltScale, 1e-6);
                if (tilt < h.TiltMin - 1e-9 || tilt > h.TiltMax + 1e-9)
                    continue;

                double panBase = h.PanSign * (branch.Item1 - h.PanZero) / Math.Max(h.PanScale, 1e-6);
                // all equivalent pan angles (whole turns) inside the range
                double start = Math.Ceiling((h.PanMin - panBase) / turn - 1e-9);
                for (double k = start; panBase + turn * k <= h.PanMax + 1e-9; k++)
                {
                    double pan = panBase + turn * k;
                    double reference = previousPan.HasValue ? previousPan.Value + h.OffsetPan : (h.PanMin + h.PanMax) / 2.0;
                    double score = Math.Abs(pan - reference);
                    if ((tilt - h.TiltOffset) * taughtSide < -SideTolerance)
                        score += 1e6; // only when the taught side can not reach the target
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
        /// The other parameters of the head (scales, mount tilt) are kept.
        /// </summary>
        public static HeadConfig CalibrateOnePoint(HeadConfig h, Point3 reference, double pan, double tilt, int panSign, int tiltSign)
        {
            var c = h.Copy();
            c.PanSign = panSign;
            c.TiltSign = tiltSign;

            var local = WorldToMount(h, new Point3(reference.X - h.X, reference.Y - h.Y, reference.Z - h.Z));
            double horizontal = Math.Sqrt(local.X * local.X + local.Y * local.Y);
            double azimuth = Math.Atan2(local.Y, local.X) / Rad;
            double theta = Math.Atan2(horizontal, h.Standing ? local.Z : -local.Z) / Rad;

            // the head turned to the shown values plus its device offset
            c.PanZero = Normalize(azimuth - panSign * h.PanScale * (pan + h.OffsetPan));
            c.TiltOffset = tilt + h.OffsetTilt - tiltSign * theta / Math.Max(h.TiltScale, 1e-6);
            return c;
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

        #region Mount tilt

        // The pan axis of the head is the z axis of its own frame. It is turned by Ry(tiltX) and then Rx(-tiltY): leaning
        // towards +X and +Y. world = Rx(-tiltY) * Ry(tiltX) * local.

        private static Point3 MountToWorld(HeadConfig h, Point3 v)
        {
            if (h.MountTiltX == 0 && h.MountTiltY == 0)
                return v;
            v = RotateY(v, h.MountTiltX * Rad);
            return RotateX(v, -h.MountTiltY * Rad);
        }

        private static Point3 WorldToMount(HeadConfig h, Point3 v)
        {
            if (h.MountTiltX == 0 && h.MountTiltY == 0)
                return v;
            v = RotateX(v, h.MountTiltY * Rad);
            return RotateY(v, -h.MountTiltX * Rad);
        }

        private static Point3 RotateX(Point3 v, double a) =>
            new Point3(v.X, v.Y * Math.Cos(a) - v.Z * Math.Sin(a), v.Y * Math.Sin(a) + v.Z * Math.Cos(a));

        private static Point3 RotateY(Point3 v, double a) =>
            new Point3(v.X * Math.Cos(a) + v.Z * Math.Sin(a), v.Y, -v.X * Math.Sin(a) + v.Z * Math.Cos(a));

        #endregion

        internal static double Normalize(double deg)
        {
            deg %= 360.0;
            if (deg > 180) deg -= 360;
            if (deg <= -180) deg += 360;
            return deg;
        }
    }
}
