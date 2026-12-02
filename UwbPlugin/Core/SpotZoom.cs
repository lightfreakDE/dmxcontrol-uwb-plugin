using System;

namespace UwbPlugin.Core
{
    /// <summary>
    /// Zoom that follows the distance: the farther the aim point, the narrower the beam, so that the light spot keeps
    /// its size. The zoom value of a lamp is its beam angle in degrees (the zoom range of the device description).
    /// </summary>
    public static class SpotZoom
    {
        private const double Rad = Math.PI / 180.0;

        /// <summary>Closest distance used in the calculation: a lamp right above the target would need a wide open beam.</summary>
        public const double MinDistance = 0.5;

        /// <summary>The (full) beam angle in degrees that makes a light spot of <paramref name="spotDiameter"/> meters at <paramref name="distance"/> meters.</summary>
        public static double BeamAngle(double distance, double spotDiameter)
        {
            double d = Math.Max(distance, MinDistance);
            return 2 * Math.Atan(Math.Max(spotDiameter, 0.01) / 2 / d) / Rad;
        }

        /// <summary>The diameter of the light spot in meters that a beam angle makes at a distance.</summary>
        public static double SpotDiameter(double distance, double beamAngle) =>
            2 * Math.Max(distance, MinDistance) * Math.Tan(beamAngle * Rad / 2);

        /// <summary>
        /// The beam angle to set for a head at the given distance: the wanted angle, kept inside the zoom range of the lamp.
        /// <paramref name="limited"/> tells that the range is the reason for a different spot size.
        /// </summary>
        public static double Zoom(HeadConfig head, double distance, out bool limited)
        {
            double wanted = BeamAngle(distance, head.SpotDiameter);
            double lo = Math.Min(head.ZoomMin, head.ZoomMax), hi = Math.Max(head.ZoomMin, head.ZoomMax);
            double angle = Math.Min(hi, Math.Max(lo, wanted));
            limited = Math.Abs(angle - wanted) > 1e-9;
            return angle;
        }
    }
}
