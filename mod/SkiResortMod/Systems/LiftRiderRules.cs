// Pure rules of the hub's lift riders: the wait for the last skier in a lift's line
// and its grade (the line-length capacity signal), the rider list cap and order, and the "Follow a skier" pick. SkiResortHubUISystem.Riders.cs
// applies them; tests/LiftBatch LiftRiderTests (LR-1..LR-4) checks them. No Unity, no Game types: linked into the net8 test host.
//
// The wait is in the same unit as the hub's ride time (LiftRow.rideTimeS, real seconds at 1x game speed) and capacity (skiers per real hour at
// 1x): wait = skiers in line x 3600 / capacity. So the grade compares two numbers of one clock and holds at every sim speed: a wait longer
// than the ride means the lift, not the hill, limits the skiers it serves.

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

        // ---------------------------------------------------------------- long lines
        // The hub names a line by the people standing in it (corral + gate, held riders included: the set the load gate uses), never by a
        // wait in minutes: that wait ran at 1x real time while the clock runs about 20x, so "10 min" was about three game hours. A line is
        // long when it holds more than the lift loads in so many real minutes at its live capacity (LineOver). A lift's row names its
        // line from RowOnMin of loading; the band's long-line row needs LongLineOnMin held for LongLineOnFrames (a short rush is no
        // problem) and lets go only after the line is back to LongLineOffMin of loading held for LongLineOffFrames. The gap between on and
        // off, and the two holds, keep a count that wobbles around a threshold from flickering a row in and out. Each level has a floor in
        // people, so a slow lift does not name a handful. Frames are simulation frames (60 a second at 1x).

        /// <summary>A line is "over" a level when it holds more than the lift loads in that many minutes (capacity per hour x minutes / 60)
        /// and more than the floor in people. The row's on / off levels and the band's on / off levels (minutes of loading).</summary>
        public const float RowOnMin = 8f, RowOffMin = 6f, LongLineOnMin = 15f, LongLineOffMin = 10f;

        /// <summary>The floors in people (a line must hold more than these): the row on / off, the band on / off.</summary>
        public const int RowOnFloor = 6, RowOffFloor = 4, LongLineOnFloor = 12, LongLineOffFloor = 8;

        public const uint LongLineOnFrames = 90u * 60u, LongLineOffFrames = 180u * 60u;

        /// <summary>A state older than this many frames (the hub was closed meanwhile, or a load reset the clock) starts over.</summary>
        public const uint LongLineStaleFrames = 600u * 60u;

        /// <summary>The line size a level allows: the people the lift loads in <paramref name="loadMin"/> minutes at
        /// <paramref name="capacityPerHour"/>, at least <paramref name="floor"/>. -1 for an unknown capacity (zero, negative, not finite).</summary>
        public static int LineLimit(float capacityPerHour, float loadMin, int floor)
        {
            if (!(capacityPerHour > 0f) || float.IsInfinity(capacityPerHour))
                return -1;
            double load = System.Math.Floor(capacityPerHour * (double)loadMin / 60.0);
            if (load > int.MaxValue / 2)
                load = int.MaxValue / 2;
            return System.Math.Max(floor, (int)load);
        }

        /// <summary>Whether <paramref name="line"/> people hold more than the lift loads in <paramref name="loadMin"/> minutes (and more than
        /// the floor). False for an unknown capacity: no figure, no row.</summary>
        public static bool LineOver(int line, float capacityPerHour, float loadMin, int floor)
        {
            int limit = LineLimit(capacityPerHour, loadMin, floor);
            return limit >= 0 && line > limit;
        }

        /// <summary>One lift's hysteresis state. On = the row shows. Armed = a change is being timed since Since. LastSeen = the frame of the last step.</summary>
        public struct LongLineState
        {
            public bool On, Armed;
            public uint Since, LastSeen;
        }

        /// <summary>One step of the long-line hysteresis for a lift with <paramref name="line"/> people in line at
        /// <paramref name="capacityPerHour"/> (unknown capacity: no line) at simulation frame <paramref name="now"/>. The first step, a gap
        /// past LongLineStaleFrames and a clock that went back all start from off.</summary>
        public static LongLineState LongLineStep(LongLineState prev, uint now, int line, float capacityPerHour)
        {
            if (prev.LastSeen != 0u && (now < prev.LastSeen || now - prev.LastSeen > LongLineStaleFrames))
                prev = default(LongLineState);
            LongLineState s = prev;
            s.LastSeen = now == 0u ? 1u : now;
            if (!prev.On)
            {
                if (LineOver(line, capacityPerHour, LongLineOnMin, LongLineOnFloor))
                {
                    if (!prev.Armed)
                    {
                        s.Armed = true;
                        s.Since = now;
                    }
                    else if (now - prev.Since >= LongLineOnFrames)
                    {
                        s.On = true;
                        s.Armed = false;
                    }
                }
                else
                {
                    s.Armed = false;
                }
            }
            else if (!LineOver(line, capacityPerHour, LongLineOffMin, LongLineOffFloor))
            {
                if (!prev.Armed)
                {
                    s.Armed = true;
                    s.Since = now;
                }
                else if (now - prev.Since >= LongLineOffFrames)
                {
                    s.On = false;
                    s.Armed = false;
                }
            }
            else
            {
                s.Armed = false;
            }
            return s;
        }

        /// <summary>Whether a lift's row names its line: over RowOnMin of loading, held until the line is back to RowOffMin. Pure on the
        /// previous answer, so a count near the threshold does not flicker; no timer (the row follows the count at the refresh rate).</summary>
        public static bool RowLineShown(bool wasShown, int line, float capacityPerHour) =>
            wasShown ? LineOver(line, capacityPerHour, RowOffMin, RowOffFloor) : LineOver(line, capacityPerHour, RowOnMin, RowOnFloor);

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
