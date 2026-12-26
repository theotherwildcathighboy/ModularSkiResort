// Cabins that run through a mid station (ChairPinSystem.Seam.cs): the timing and the states.
// The two gondolas stay two loops. At the seam between the stations a cabin of the lower loop jumps from its way up to its way down, and in
// the same frame a cabin of the upper loop jumps the other way round. When both reach the seam at the same time, the eye sees one cabin
// drive on. For that both loops have the same seconds between cabins, and their cabins are in step.
// Pure (LiftBatch MidStationTests, MoverBench SeamBench). Engine notes: EngineNotes/MidStationSystem.md

using System;

namespace SkiResortMod.Systems
{
    /// <summary>What the cabins do at a mid station. Turning, Syncing and InStep look the same: they round both wheels.</summary>
    public enum SeamState : byte
    {
        Turning = 0,   // each loop for itself
        Syncing = 1,   // the upper loop runs a little faster or slower until its cabins are in step
        InStep = 2,    // waits for a moment without a cabin behind a wheel
        Open = 3,      // the cabins run through
    }

    public static class MidSeamRules
    {
        /// <summary>The most a loop's speed may differ from its type's, as a share. Above it the cabins turn and the guests change.</summary>
        public const double MaxSpeedChange = 0.15;

        /// <summary>How much faster or slower the upper loop runs while it gets in step.</summary>
        public const double SyncShare = 0.12;

        /// <summary>Two loops further apart than this share of a pitch are not in step any more.</summary>
        public const double LooseShare = 0.02;

        /// <summary>The two loops' speeds (m/s) for the same seconds between cabins, their mean near the type's speed. False: the pitches differ
        /// too much, or a number is no length.</summary>
        public static bool Speeds(double typeMps, double lowerPitchM, double upperPitchM, out double lowerMps, out double upperMps)
        {
            lowerMps = upperMps = typeMps;
            if (!(typeMps > 0.0) || !(lowerPitchM > 0.0) || !(upperPitchM > 0.0) || double.IsInfinity(lowerPitchM + upperPitchM))
                return false;
            double seconds = (lowerPitchM + upperPitchM) / (2.0 * typeMps);
            if (Math.Abs(lowerPitchM / seconds / typeMps - 1.0) > MaxSpeedChange)
                return false;
            lowerMps = lowerPitchM / seconds;
            upperMps = upperPitchM / seconds;
            return true;
        }

        /// <summary>The order in which the mid stations of a chain get their seam, by the place of the lower lift's base station: the lowest first. A lift
        /// between two of them runs through one, so the order must not change with a load.</summary>
        public static int Order(float ay, float ax, float az, float by, float bx, float bz) =>
            ay != by ? ay.CompareTo(by) : ax != bx ? ax.CompareTo(bx) : az.CompareTo(bz);

        private static double Frac(double x) => x - Math.Floor(x);

        /// <summary><paramref name="s"/> in [0, length).</summary>
        public static double Wrap(double s, double length)
        {
            double w = s - Math.Floor(s / length) * length;
            return w >= length ? 0.0 : w;
        }

        /// <summary>How far the upper loop must gain on the lower one until both are in step, as a share of a pitch in [-0.5, 0.5).
        /// <paramref name="lowerAt"/> and <paramref name="upperAt"/> are the places of any cabin of each loop now.</summary>
        public static double Behind(double lowerAt, double lowerSeamM, double lowerPitchM, double upperAt, double upperSeamM, double upperPitchM)
        {
            double e = Frac((upperSeamM - upperAt) / upperPitchM) - Frac((lowerSeamM - lowerAt) / lowerPitchM);
            return e - Math.Floor(e + 0.5);
        }

        /// <summary>No cabin of the loop is in the part from <paramref name="fromM"/> that is <paramref name="lengthM"/> long. <paramref name="at"/> is
        /// the place of any of its cabins now. There the two forms of the turn part, so a change of form moves no cabin while it is clear.</summary>
        public static bool Clear(double at, double pitchM, double fromM, double lengthM) => Frac((fromM + lengthM - at) / pitchM) * pitchM >= lengthM;

        /// <summary>Which cabin passed the seam last, by its rank: rank 0 stands at <paramref name="firstAt"/> now and each next one a pitch further
        /// along the loop. A cabin less than <paramref name="earlyM"/> before the seam counts as past it.</summary>
        public static int LastPast(double firstAt, double pitchM, double seamM, int count, double earlyM)
        {
            if (count <= 0 || !(pitchM > 0.0))
                return 0;
            long k = (long)Math.Ceiling((seamM - earlyM - firstAt) / pitchM) % count;
            return (int)(k < 0 ? k + count : k);
        }

        /// <summary>How many cabins passed between two answers of LastPast. A step back of rounding is none.</summary>
        public static int Passed(int before, int now, int count)
        {
            if (count <= 0)
                return 0;
            int m = ((before - now) % count + count) % count;
            return m > count / 2 ? 0 : m;
        }

        /// <summary>A place along a loop whose part from <paramref name="fromM"/> changes its length: before it as it was, inside in proportion, behind it
        /// moved along.</summary>
        public static double Map(double s, double fromM, double oldM, double newM) =>
            s <= fromM ? s : s < fromM + oldM ? fromM + (s - fromM) * newM / oldM : s + newM - oldM;

        /// <summary>The next state. <paramref name="lowerHeld"/>, <paramref name="upperHeld"/>: the lift stands. <paramref name="part"/>: one of them is
        /// about to stop alone, or the pair may not run through. <paramref name="behindM"/>: what the upper loop still has to gain, m.
        /// <paramref name="stepM"/>: how far it gains until the next pass. <paramref name="looseM"/>: LooseShare of its pitch. <paramref name="clear"/>: no
        /// cabin of either loop is where the two forms part.
        /// The form changes in a clear moment only, so no cabin jumps. Two lifts that stand together keep the seam, because they stop and start in
        /// one frame (LiftLoopSeam.Stops). One that stands alone beside an open seam is never planned. It closes the seam at once.</summary>
        public static SeamState Next(SeamState state, bool lowerHeld, bool upperHeld, bool part, double behindM, double stepM, double looseM, bool clear)
        {
            bool stands = lowerHeld || upperHeld, loose = Math.Abs(behindM) > looseM;
            switch (state)
            {
                case SeamState.Open:
                    if (lowerHeld != upperHeld)
                        return SeamState.Turning;
                    return !stands && (part || loose) && clear ? SeamState.InStep : SeamState.Open;
                case SeamState.InStep:
                    if (stands)
                        return SeamState.Turning;
                    return part ? SeamState.InStep : loose ? SeamState.Syncing : clear ? SeamState.Open : SeamState.InStep;
                case SeamState.Syncing:
                    if (stands || part)
                        return SeamState.Turning;
                    return Math.Abs(behindM) <= stepM ? SeamState.InStep : SeamState.Syncing;
                default:
                    return stands || part ? SeamState.Turning : SeamState.Syncing;
            }
        }
    }
}
