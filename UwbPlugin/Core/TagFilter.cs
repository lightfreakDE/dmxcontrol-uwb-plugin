using System;

namespace UwbPlugin.Core
{
    /// <summary>
    /// First stage: turns the noisy measurements into a stable target position.
    /// Rejects impossible jumps and ignores movements inside a small dead zone, so measurement
    /// noise does not make the target (and therefore the lights) twitch while the tag stands still.
    /// </summary>
    public sealed class TagFilter
    {
        private Point3 target;
        private DateTime last;
        private bool hasValue;
        private int rejected;

        /// <summary>Radius in meters around the target in which new measurements are ignored (0 = off).</summary>
        public double Deadband { get; set; } = 0.04;

        /// <summary>Max plausible tag speed in m/s; faster jumps are rejected (0 = off).</summary>
        public double MaxSpeed { get; set; } = 8.0;

        public void Reset()
        {
            hasValue = false;
            rejected = 0;
        }

        public Point3 Update(Point3 raw, DateTime now)
        {
            if (!hasValue)
            {
                target = raw;
                last = now;
                hasValue = true;
                return target;
            }

            double dt = Math.Max((now - last).TotalSeconds, 0.001);
            double dx = raw.X - target.X, dy = raw.Y - target.Y, dz = raw.Z - target.Z;
            double dist = Math.Sqrt(dx * dx + dy * dy + dz * dz);

            if (MaxSpeed > 0 && dist / dt > MaxSpeed && rejected < 5)
            {
                rejected++; // ignore up to 5 consecutive outliers, then accept (tag really jumped)
                return target;
            }
            rejected = 0;
            last = now;

            if (dist <= Deadband)
                return target; // inside the dead zone: stand still

            // outside: drag the target along so that it trails the measurement by exactly the dead zone radius
            // (no sudden jump when the tag leaves the dead zone)
            double k = (dist - Deadband) / dist;
            target = new Point3(target.X + dx * k, target.Y + dy * k, target.Z + dz * k);
            return target;
        }
    }

    /// <summary>
    /// Second stage: critically damped follower. The output approaches the target with continuously
    /// decreasing speed, never overshoots and has no abrupt stop, so the movement looks fluid.
    /// Run it at a fixed rate; it keeps easing out between two measurements.
    /// </summary>
    public sealed class TagSmoother
    {
        private double x, y, z, vx, vy, vz;
        private bool hasValue;

        public void Reset() => hasValue = false;

        /// <param name="smoothTime">Approximate time in seconds to reach the target (0 = no smoothing).</param>
        public Point3 Step(Point3 target, double dt, double smoothTime)
        {
            if (!hasValue || smoothTime <= 0.0005)
            {
                x = target.X; y = target.Y; z = target.Z;
                vx = vy = vz = 0;
                hasValue = true;
                return target;
            }

            dt = Math.Min(Math.Max(dt, 0.0005), 0.25);
            x = Damp(x, ref vx, target.X, smoothTime, dt);
            y = Damp(y, ref vy, target.Y, smoothTime, dt);
            z = Damp(z, ref vz, target.Z, smoothTime, dt);
            return new Point3(x, y, z);
        }

        private static double Damp(double current, ref double velocity, double target, double smoothTime, double dt)
        {
            double omega = 2.0 / smoothTime;
            double xx = omega * dt;
            double exp = 1.0 / (1.0 + xx + 0.48 * xx * xx + 0.235 * xx * xx * xx);
            double change = current - target;
            double temp = (velocity + omega * change) * dt;
            velocity = (velocity - omega * temp) * exp;
            double output = target + (change + temp) * exp;

            // never overshoot the target
            if ((target - current > 0) == (output > target))
            {
                output = target;
                velocity = 0;
            }
            return output;
        }
    }
}
