using System;
using System.Collections.Generic;

namespace UwbPlugin.Core
{
    /// <summary>The values that can be corrected live for each tag.</summary>
    public enum EOffsetValue
    {
        X,
        Y,
        Height,
        Smoothing
    }

    /// <summary>
    /// Live corrections of one tag, set from DMXControl (macro on an executor). All values are offsets
    /// relative to the configuration, so "zero" always means "as configured".
    /// </summary>
    public struct TagOffset
    {
        /// <summary>Shift of the target on the floor plan in meters.</summary>
        public double X, Y;

        /// <summary>Shift of the target height in meters (positive = higher).</summary>
        public double Z;

        /// <summary>Change of the follow time in seconds (positive = softer).</summary>
        public double Smoothing;

        /// <summary>Position the heads aim at: measured (smoothed) position plus floor offset.</summary>
        public Point3 Apply(Point3 position) => new Point3(position.X + X, position.Y + Y, position.Z);

        /// <summary>Follow time in seconds for this tag, never negative.</summary>
        public double FollowTime(double configured) => Math.Max(0, configured + Smoothing);
    }

    /// <summary>Thread safe store of the live offsets. They are runtime values and not saved.</summary>
    public sealed class TagOffsetStore
    {
        private const double MIN_CHANGE = 0.0005;

        private readonly object sync = new object();
        private readonly Dictionary<int, TagOffset> offsets = new Dictionary<int, TagOffset>();

        /// <summary>A value of this tag changed.</summary>
        public event Action<int> Changed;

        public TagOffset Get(int tagId)
        {
            lock (sync)
                return offsets.TryGetValue(tagId, out var o) ? o : default(TagOffset);
        }

        /// <param name="limit">Largest allowed amount, plus and minus.</param>
        public void Set(int tagId, EOffsetValue which, double value, double limit)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                return;
            double v = Math.Max(-Math.Abs(limit), Math.Min(Math.Abs(limit), value));

            lock (sync)
            {
                offsets.TryGetValue(tagId, out var o);
                if (Math.Abs(Read(o, which) - v) < MIN_CHANGE)
                    return; // no event: avoids ping pong when the value is fed back to the executor fader
                switch (which)
                {
                    case EOffsetValue.X: o.X = v; break;
                    case EOffsetValue.Y: o.Y = v; break;
                    case EOffsetValue.Height: o.Z = v; break;
                    default: o.Smoothing = v; break;
                }
                offsets[tagId] = o;
            }
            Changed?.Invoke(tagId);
        }

        public void Reset(int tagId)
        {
            lock (sync)
                offsets.Remove(tagId);
            Changed?.Invoke(tagId);
        }

        /// <summary>Fader position 0..1 to offset: the middle is zero, the ends are minus and plus the limit.</summary>
        public static double FromFader(double position, double limit) => (Math.Max(0, Math.Min(1, position)) - 0.5) * 2 * Math.Abs(limit);

        public static double Read(TagOffset o, EOffsetValue which)
        {
            switch (which)
            {
                case EOffsetValue.X: return o.X;
                case EOffsetValue.Y: return o.Y;
                case EOffsetValue.Height: return o.Z;
                default: return o.Smoothing;
            }
        }
    }
}
