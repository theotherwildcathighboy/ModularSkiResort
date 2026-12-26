// Developer test, off in every release: cabins that seem to run through a mid station (ChairPinSystem.Seam.cs).
// The two gondolas stay two loops. At the seam between the stations a cabin of the lower loop jumps from its way up to its way down, and in
// the same frame a cabin of the upper loop jumps the other way round. When both reach the seam at the same time, the eye sees one cabin
// drive on. This file has the timing: the same seconds between cabins on both loops, and the cabins in step at the seam.
// Pure (LiftBatch, MidStationTests).

using System;

namespace SkiResortMod.Systems
{
    public static class MidSeamRules
    {
        /// <summary>The most a loop's speed may differ from its type's, as a share. Above it the two loops do not run in step.</summary>
        public const double MaxSpeedChange = 0.1;

        /// <summary>The two loops' speeds (m/s) and the offset of the upper loop's first cabin (m).</summary>
        public struct Beat
        {
            public double LowerMps, UpperMps, UpperFirstM;
        }

        /// <summary>Puts two loops in step at the seam. A cabin's place is (offset + speed x clock) % loop length and the cabins stand evenly,
        /// one per pitch, so with speeds in the ratio of the pitches one cabin passes the seam on each loop every T seconds, for every clock.
        /// The offset of the upper loop's first cabin makes it the same moment. Of the offsets that do, the one nearest to
        /// <paramref name="upperFirstM"/>. False: the pitches differ too much, or a number is no length.</summary>
        public static bool Meet(double typeMps, double lowerPitchM, double lowerSeamM, double lowerFirstM, double upperPitchM, double upperSeamM,
                                double upperFirstM, out Beat beat)
        {
            beat = default;
            if (!(typeMps > 0.0) || !(lowerPitchM > 0.0) || !(upperPitchM > 0.0) || double.IsInfinity(lowerPitchM + upperPitchM))
                return false;
            double seconds = (lowerPitchM + upperPitchM) / (2.0 * typeMps);
            if (Math.Abs(lowerPitchM / seconds / typeMps - 1.0) > MaxSpeedChange)
                return false;
            double place = (lowerSeamM - lowerFirstM) / lowerPitchM;   // how many pitches the first cabin is before the seam at clock 0
            place -= Math.Floor(place);
            double first = upperSeamM - place * upperPitchM;
            first += Math.Round((upperFirstM - first) / upperPitchM) * upperPitchM;
            beat = new Beat { LowerMps = lowerPitchM / seconds, UpperMps = upperPitchM / seconds, UpperFirstM = first };
            return true;
        }
    }
}
