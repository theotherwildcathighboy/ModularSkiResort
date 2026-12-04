// Pure rules of the hub's lift riders (1.1 L3, docs/research/1.1/PLAN-1.1.md "L3 Lift UI"): the wait for the last skier in a lift's line
// and its grade (the line-length capacity signal), the rider list cap and order, and the "Follow a skier" pick. SkiResortHubUISystem.Riders.cs
// applies them; tests/LiftBatch LiftRiderTests (LR-1..LR-4) checks them. No Unity, no Game types: linked into the net8 test host.
//
// The wait is in the same unit as the hub's ride time (LiftRow.rideTimeS, real seconds at 1x game speed) and capacity (skiers per real hour at
// 1x): wait = skiers in line x 3600 / capacity. So the grade compares two numbers of one clock and holds at every sim speed: a wait longer
// than the ride means the lift, not the hill, limits the skiers it serves (SPIKE-RESULTS Problem 5, PLAN-1.1 section 1.4 "Line length as a
// lift-capacity signal").

namespace SkiResortMod.Systems
{
    /// <summary>bindings.ts LIFT_WAIT (gate R17). The grade of a lift's wait for the last skier in line, against its ride time.</summary>
    public enum LiftWaitGrade : byte { None = 0, Short = 1, Medium = 2, Long = 3, Unknown = 4 }

    /// <summary>The pure rules behind the Lifts view's rider rows.</summary>
    public static class LiftRiderRules
    {
        /// <summary>Names listed per lift (bindings.ts RIDER_LIST_MAX). The rest is one "{N} more riders" line. Fixed slots in the view.</summary>
        public const int ListMax = 4;

        /// <summary>Render frames between two rider snapshots while the Lifts view observes them (half a second at 60 fps).</summary>
        public const int RefreshFrames = 30;

        /// <summary>A wait up to this share of the ride time is Short.</summary>
        public const float ShortShare = 0.5f;

        /// <summary>The ride time the grade assumes when the lift's own is unknown (3 min, a mid-size chair at 1x).</summary>
        public const float FallbackRideS = 180f;

        /// <summary>Seconds at 1x until the last skier in line boards: line x 3600 / capacity. 0 with no line. -1 when the capacity is
        /// unknown or zero (no power, no open run, an unfinished lift) or a value is not finite.</summary>
        public static float WaitSeconds(int line, float capacityPerHour)
        {
            if (line <= 0)
                return 0f;
            if (!(capacityPerHour > 0f) || float.IsInfinity(capacityPerHour))
                return -1f;
            float w = line * 3600f / capacityPerHour;
            return float.IsNaN(w) || float.IsInfinity(w) ? -1f : w;
        }

        /// <summary>The wait grade: None without a line, Unknown without a capacity, else Short (at most ShortShare of the ride), Medium
        /// (at most the ride) or Long (longer than the ride: the lift limits the skiers it serves).</summary>
        public static LiftWaitGrade Grade(int line, float capacityPerHour, float rideTimeS)
        {
            if (line <= 0)
                return LiftWaitGrade.None;
            float w = WaitSeconds(line, capacityPerHour);
            if (w < 0f)
                return LiftWaitGrade.Unknown;
            float ride = rideTimeS > 0f && !float.IsInfinity(rideTimeS) ? rideTimeS : FallbackRideS;
            if (w <= ShortShare * ride)
                return LiftWaitGrade.Short;
            return w <= ride ? LiftWaitGrade.Medium : LiftWaitGrade.Long;
        }

        /// <summary>The list order of a lift's riders: on a carrier first (the ones a player can watch move), then the held riders (they board
        /// first), then the line. Lower sorts first.</summary>
        public static int ListRank(CustodyState state)
        {
            switch (state)
            {
                case CustodyState.Chair: return 0;
                case CustodyState.Holding: return 1;
                case CustodyState.Line: return 2;
                default: return 3;
            }
        }

        /// <summary>Riders beyond the listed names (the "{N} more riders" line): never below 0.</summary>
        public static int More(int total) => total > ListMax ? total - ListMax : 0;

        /// <summary>The "Follow a skier" pick: an index into the chair riders when any ride (they move, the camera has something to follow),
        /// else into the line. -1 when the area has no rider. <paramref name="roll"/> is any non-negative random int.</summary>
        public static int PickIndex(int chairCount, int lineCount, int roll, out bool fromChairs)
        {
            fromChairs = chairCount > 0;
            int pool = fromChairs ? chairCount : lineCount;
            if (pool <= 0)
                return -1;
            int r = roll < 0 ? -(roll + 1) : roll;
            return r % pool;
        }
    }
}
