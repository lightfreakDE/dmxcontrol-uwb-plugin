using System;

namespace UwbPlugin.Core
{
    /// <summary>
    /// A PositionMaster is driven with fader values 0..1 per axis, which DMXControl maps linearly to the
    /// master's Min..Max (degrees).
    /// </summary>
    public static class MasterRange
    {
        /// <returns>false when the angle lies outside Min..Max (the fader value is then limited to the end).</returns>
        public static bool ToFader(double angle, double min, double max, out double fader)
        {
            double span = max - min;
            if (Math.Abs(span) < 1e-9)
            {
                fader = 0.5;
                return false;
            }

            double f = (angle - min) / span;
            fader = Math.Min(1, Math.Max(0, f));
            return f >= -1e-6 && f <= 1 + 1e-6;
        }
    }
}
