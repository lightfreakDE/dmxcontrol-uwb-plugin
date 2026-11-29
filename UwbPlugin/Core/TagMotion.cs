using System;

namespace UwbPlugin.Core
{
    /// <summary>
    /// Last stage of one tag, run at a fixed rate: eases the position towards the newest measurement, applies the
    /// live offsets and keeps the aim point inside the room.
    /// </summary>
    public sealed class TagMotion
    {
        /// <summary>Offsets are eased at least this long: fader moves arrive in steps.</summary>
        private const double MIN_OFFSET_FOLLOW = 0.15;

        private readonly TagSmoother position = new TagSmoother();
        private readonly TagSmoother shift = new TagSmoother();

        /// <summary>The state to show and to aim at, or null while the tag is lost.</summary>
        public TagState Step(TagState target, TagOffset offset, UwbConfig cfg, double dt, DateTime now)
        {
            if (target.IsLost(now))
            {
                position.Reset(); // jump to the new position when the tag returns
                return null;
            }

            double followTime = offset.FollowTime(cfg.SmoothingTime);
            Point3 p = position.Step(target.Filtered, dt, followTime);
            Point3 o = shift.Step(new Point3(offset.X, offset.Y, offset.Z), dt, Math.Max(followTime, MIN_OFFSET_FOLLOW));

            // outside the room the lights stay at its edge (in hold mode the tracker delivers no outside positions)
            var aim = new TagOffset { X = o.X, Y = o.Y }.Apply(cfg.Room().Clamp(p));

            return new TagState
            {
                TagId = target.TagId,
                Raw = target.Raw,
                Filtered = p,
                RmsError = target.RmsError,
                AnchorsUsed = target.AnchorsUsed,
                Timestamp = target.Timestamp,
                Aim = aim,
                HeightOffset = o.Z
            };
        }
    }
}
