using System;

namespace UwbPlugin.Core
{
    public struct Point3
    {
        public double X, Y, Z;
        public Point3(double x, double y, double z) { X = x; Y = y; Z = z; }

        public double DistanceTo(Point3 other)
        {
            double dx = X - other.X, dy = Y - other.Y, dz = Z - other.Z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
    }

    /// <summary>Axis aligned rectangle on the floor (meters). The corners may be given in any order.</summary>
    public struct FloorRect
    {
        public readonly double XMin, XMax, YMin, YMax;

        public FloorRect(double x1, double x2, double y1, double y2)
        {
            XMin = Math.Min(x1, x2);
            XMax = Math.Max(x1, x2);
            YMin = Math.Min(y1, y2);
            YMax = Math.Max(y1, y2);
        }

        public double Width => XMax - XMin;
        public double Height => YMax - YMin;
        public double CenterX => (XMin + XMax) / 2;
        public double CenterY => (YMin + YMax) / 2;

        public bool Contains(Point3 p) => p.X >= XMin && p.X <= XMax && p.Y >= YMin && p.Y <= YMax;

        /// <summary>Limits a position to the rectangle; the height is not changed.</summary>
        public Point3 Clamp(Point3 p) =>
            new Point3(Math.Min(XMax, Math.Max(XMin, p.X)), Math.Min(YMax, Math.Max(YMin, p.Y)), p.Z);

        /// <summary>The smallest rectangle that contains this one and the given point.</summary>
        public FloorRect Include(double x, double y) =>
            new FloorRect(Math.Min(XMin, x), Math.Max(XMax, x), Math.Min(YMin, y), Math.Max(YMax, y));

        public FloorRect Grow(double margin) => new FloorRect(XMin - margin, XMax + margin, YMin - margin, YMax + margin);
    }
}
