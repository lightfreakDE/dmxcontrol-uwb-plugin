using System;
using System.Collections.Generic;
using System.Linq;

namespace UwbPlugin.Core
{
    public sealed class AnchorPosition
    {
        public int Id { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
    }

    public struct Point3
    {
        public double X, Y, Z;
        public Point3(double x, double y, double z) { X = x; Y = y; Z = z; }
    }

    /// <summary>Gauss-Newton least squares trilateration (2D with known tag height, or full 3D).</summary>
    public static class Solver
    {
        /// <summary>Meters a range may be shorter than the height difference before it is considered impossible (noise).</summary>
        public const double HeightTolerance = 0.15;

        /// <param name="ranges">anchor id -> distance in meters</param>
        /// <param name="anchors">anchor positions in meters</param>
        /// <param name="is3D">false: solve X/Y only, using tagHeight to flatten slanted ranges</param>
        /// <param name="tagHeight">tag Z in meters (used in 2D mode)</param>
        /// <param name="rmsError">RMS residual in meters</param>
        public static bool TrySolve(IDictionary<int, double> ranges, IList<AnchorPosition> anchors, bool is3D, double tagHeight, out Point3 result, out double rmsError)
        {
            result = default(Point3);
            rmsError = double.NaN;

            var pts = new List<double[]>(); // x, y, z, d
            foreach (var a in anchors)
            {
                if (!ranges.TryGetValue(a.Id, out double d) || d <= 0)
                    continue;
                double dd = d;
                if (!is3D)
                {
                    // reduce slanted range to horizontal range
                    double dz = tagHeight - a.Z;
                    if (d < Math.Abs(dz) - HeightTolerance)
                        continue; // impossible: range shorter than the height difference
                    dd = Math.Sqrt(Math.Max(d * d - dz * dz, 0));
                }
                pts.Add(new[] { a.X, a.Y, a.Z, dd });
            }

            if (pts.Count < (is3D ? 4 : 3))
                return false;
            if (!is3D && IsCollinear(pts))
                return false;

            int n = is3D ? 3 : 2;
            double px = pts.Average(p => p[0]), py = pts.Average(p => p[1]), pz = is3D ? pts.Average(p => p[2]) : tagHeight;

            for (int iter = 0; iter < 30; iter++)
            {
                var jtj = new double[n, n];
                var jtr = new double[n];
                foreach (var p in pts)
                {
                    double dx = px - p[0], dy = py - p[1], dz = is3D ? pz - p[2] : 0;
                    double dist = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    if (dist < 1e-6) { dist = 1e-6; dx = 1e-6; }
                    double r = dist - p[3];
                    double[] j = is3D ? new[] { dx / dist, dy / dist, dz / dist } : new[] { dx / dist, dy / dist };
                    for (int a = 0; a < n; a++)
                    {
                        jtr[a] += j[a] * r;
                        for (int b = 0; b < n; b++) jtj[a, b] += j[a] * j[b];
                    }
                }
                if (!SolveLinear(jtj, jtr, n, out double[] delta))
                    return false;
                px -= delta[0];
                py -= delta[1];
                if (is3D) pz -= delta[2];
                if (delta.Sum(v => v * v) < 1e-10)
                    break;
            }

            if (double.IsNaN(px) || double.IsNaN(py) || double.IsNaN(pz))
                return false;

            double sum = 0;
            foreach (var p in pts)
            {
                double dz = is3D ? pz - p[2] : 0;
                double e = Math.Sqrt((px - p[0]) * (px - p[0]) + (py - p[1]) * (py - p[1]) + dz * dz) - p[3];
                sum += e * e;
            }
            rmsError = Math.Sqrt(sum / pts.Count);
            result = new Point3(px, py, pz);
            return true;
        }

        private static bool IsCollinear(List<double[]> p)
        {
            double x0 = p[0][0], y0 = p[0][1];
            for (int i = 1; i < p.Count; i++)
                for (int j = i + 1; j < p.Count; j++)
                {
                    double cross = (p[i][0] - x0) * (p[j][1] - y0) - (p[i][1] - y0) * (p[j][0] - x0);
                    if (Math.Abs(cross) > 1e-3) return false;
                }
            return true;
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
                int piv = c;
                for (int r = c + 1; r < n; r++)
                    if (Math.Abs(m[r, c]) > Math.Abs(m[piv, c])) piv = r;
                if (Math.Abs(m[piv, c]) < 1e-12) return false;
                if (piv != c)
                    for (int k = 0; k <= n; k++) { double t = m[c, k]; m[c, k] = m[piv, k]; m[piv, k] = t; }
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
    }
}
