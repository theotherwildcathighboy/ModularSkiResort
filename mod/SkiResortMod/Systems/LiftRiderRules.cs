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

        // ---------------------------------------------------------------- long lines (r141)
        // The wait here is WaitSeconds: seconds at 1x, the one figure the rider rows, the Today card and the band show. A lift's row names
        // it from RowWaitOnS up; the band's "long line" row needs LongLineOnS held for LongLineOnFrames (a short rush is no problem) and
        // lets go only after LongLineOffS held for LongLineOffFrames. The gap between on and off, and the two holds, keep a figure that
        // wobbles around a threshold from flickering a row in and out. Frames are simulation frames (60 a second at 1x).

        /// <summary>A running lift's row shows its wait from this many seconds (5 min); it hides again below RowWaitOffS (4 min).</summary>
        public const float RowWaitOnS = 300f, RowWaitOffS = 240f;

        /// <summary>The band's long-line row appears at this wait (8 min) held for LongLineOnFrames, and goes below LongLineOffS (5 min) held for LongLineOffFrames.</summary>
        public const float LongLineOnS = 480f, LongLineOffS = 300f;

        public const uint LongLineOnFrames = 90u * 60u, LongLineOffFrames = 180u * 60u;

        /// <summary>A state older than this many frames (the hub was closed meanwhile, or a load reset the clock) starts over.</summary>
        public const uint LongLineStaleFrames = 600u * 60u;

        /// <summary>One lift's hysteresis state. On = the row shows. Armed = a change is being timed since Since. LastSeen = the frame of the last step.</summary>
        public struct LongLineState
        {
            public bool On, Armed;
            public uint Since, LastSeen;
        }

        /// <summary>One step of the long-line hysteresis for a lift whose wait is <paramref name="waitS"/> (-1 unknown, treated as no wait) at
        /// simulation frame <paramref name="now"/>. The first step, a gap past LongLineStaleFrames and a clock that went back all start from off.</summary>
        public static LongLineState LongLineStep(LongLineState prev, uint now, float waitS)
        {
            if (prev.LastSeen != 0u && (now < prev.LastSeen || now - prev.LastSeen > LongLineStaleFrames))
                prev = default(LongLineState);
            float w = waitS >= 0f && !float.IsNaN(waitS) ? waitS : 0f;
            LongLineState s = prev;
            s.LastSeen = now == 0u ? 1u : now;
            if (!prev.On)
            {
                if (w >= LongLineOnS)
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
            else if (w < LongLineOffS)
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

        /// <summary>Whether a lift's row shows its wait: a wait of RowWaitOnS or more, held until it falls below RowWaitOffS. Pure on the
        /// previous answer, so a figure near the threshold does not flicker; no timer (the row follows the figure at the refresh rate).</summary>
        public static bool RowWaitShown(bool wasShown, float waitS)
        {
            if (!(waitS >= 0f) || float.IsNaN(waitS))
                return false;
            return wasShown ? waitS >= RowWaitOffS : waitS >= RowWaitOnS;
        }

        /// <summary>The whole minutes a wait names on a row or in the band: rounded, at least 1 once it is shown.</summary>
        public static int WaitMinutes(float waitS)
        {
            if (!(waitS > 0f) || float.IsInfinity(waitS))
                return 0;
            int m = (int)System.Math.Round(waitS / 60f, System.MidpointRounding.AwayFromZero);
            return m < 1 ? 1 : m;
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
