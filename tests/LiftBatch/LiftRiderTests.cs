// LiftRiderTests - the pure rules of the hub's lift riders (1.1 L3, LiftRiderRules.cs). Where-tags `riders/...`, LR-1..LR-5.
// - LR-1 the wait: line x 3600 / capacity in seconds at 1x; 0 with no line; -1 with no, zero, negative or non-finite capacity.
// - LR-2 the grade: None without a line, Unknown without a capacity, Short up to half the ride, Medium up to the ride, Long beyond it
//        (boundaries inclusive); an unknown ride time falls back to FallbackRideS; the grade holds at any sim speed (one clock).
// - LR-3 the list: chair riders first, then held, then the line; More never negative, ListMax names at most.
// - LR-4 the follow pick: chair riders when any, else the line; -1 with no rider; every roll (negative and int.MaxValue included) in range.
// - LR-5 the long-line hysteresis (r141): the band row needs the on level held, keeps through a wobble, goes only after the off level held;
//        a gap or a clock that went back starts over; the lift row's wait on at 5 min and held to 4; the minutes rounded, at least 1.

using System;
using SkiResortMod.Systems;

namespace LiftBatch
{
    public static class LiftRiderTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Lr1Wait();
            Lr2Grade();
            Lr3List();
            Lr4Pick();
            Lr5LongLine();
            s_Check = null;
        }

        private static bool Near(float a, float b) => Math.Abs(a - b) < 1e-3f;

        private static void Lr1Wait()
        {
            const string W = "riders/LR-1";
            s_Check(Near(LiftRiderRules.WaitSeconds(40, 2400f), 60f), W, "40 in line at 2,400/h = 60 s, got " + LiftRiderRules.WaitSeconds(40, 2400f));
            s_Check(Near(LiftRiderRules.WaitSeconds(1, 3600f), 1f), W, "1 at 3,600/h = 1 s");
            s_Check(LiftRiderRules.WaitSeconds(0, 2400f) == 0f, W, "no line = 0");
            s_Check(LiftRiderRules.WaitSeconds(-3, 2400f) == 0f, W, "negative line = 0");
            s_Check(LiftRiderRules.WaitSeconds(5, -1f) == -1f, W, "capacity -1 (unknown) = -1");
            s_Check(LiftRiderRules.WaitSeconds(5, 0f) == -1f, W, "capacity 0 = -1");
            s_Check(LiftRiderRules.WaitSeconds(5, float.NaN) == -1f, W, "capacity NaN = -1");
            s_Check(LiftRiderRules.WaitSeconds(5, float.PositiveInfinity) == -1f, W, "capacity +inf = -1");
            s_Check(LiftRiderRules.WaitSeconds(0, -1f) == 0f, W, "no line wins over an unknown capacity");
        }

        private static void Lr2Grade()
        {
            const string W = "riders/LR-2";
            // 2,400/h: 1 skier = 1.5 s. Ride 120 s: Short up to 60 s (40 skiers), Medium up to 120 s (80), Long beyond.
            s_Check(LiftRiderRules.Grade(0, 2400f, 120f) == LiftWaitGrade.None, W, "no line = None");
            s_Check(LiftRiderRules.Grade(0, -1f, 120f) == LiftWaitGrade.None, W, "no line, no capacity = None");
            s_Check(LiftRiderRules.Grade(5, -1f, 120f) == LiftWaitGrade.Unknown, W, "line, no capacity = Unknown");
            s_Check(LiftRiderRules.Grade(1, 2400f, 120f) == LiftWaitGrade.Short, W, "1 skier = Short");
            s_Check(LiftRiderRules.Grade(40, 2400f, 120f) == LiftWaitGrade.Short, W, "60 s of a 120 s ride = Short (inclusive)");
            s_Check(LiftRiderRules.Grade(41, 2400f, 120f) == LiftWaitGrade.Medium, W, "61.5 s = Medium");
            s_Check(LiftRiderRules.Grade(80, 2400f, 120f) == LiftWaitGrade.Medium, W, "120 s = Medium (inclusive)");
            s_Check(LiftRiderRules.Grade(81, 2400f, 120f) == LiftWaitGrade.Long, W, "121.5 s = Long");
            // Unknown ride time: FallbackRideS (180 s). 60 skiers at 2,400/h = 90 s = half of 180: Short; 121 = 181.5 s: Long.
            s_Check(LiftRiderRules.Grade(60, 2400f, -1f) == LiftWaitGrade.Short, W, "fallback ride: 90 s = Short");
            s_Check(LiftRiderRules.Grade(121, 2400f, 0f) == LiftWaitGrade.Long, W, "fallback ride: 181.5 s = Long");
            s_Check(LiftRiderRules.Grade(121, 2400f, float.PositiveInfinity) == LiftWaitGrade.Long, W, "infinite ride = fallback");
            // One clock: capacity and ride both scale with the line speed, so a faster line (both x2) keeps the grade of the same line.
            for (int line = 1; line < 200; line += 7)
            {
                LiftWaitGrade a = LiftRiderRules.Grade(line, 1200f, 300f), b = LiftRiderRules.Grade(line, 2400f, 150f);
                s_Check(a == b, W, $"line {line}: grade at 1,200/h ride 300 s ({a}) equals 2,400/h ride 150 s ({b})");
            }
            // Monotone: more skiers never grade lower.
            LiftWaitGrade prev = LiftWaitGrade.None;
            for (int line = 0; line < 300; line++)
            {
                LiftWaitGrade g = LiftRiderRules.Grade(line, 1800f, 240f);
                s_Check(g >= prev && g != LiftWaitGrade.Unknown, W, $"monotone at line {line}: {prev} -> {g}");
                prev = g;
            }
        }

        private static void Lr3List()
        {
            const string W = "riders/LR-3";
            s_Check(LiftRiderRules.ListRank(CustodyState.Chair) < LiftRiderRules.ListRank(CustodyState.Holding), W, "chair before held");
            s_Check(LiftRiderRules.ListRank(CustodyState.Holding) < LiftRiderRules.ListRank(CustodyState.Line), W, "held before line");
            s_Check(LiftRiderRules.ListRank(CustodyState.Line) < LiftRiderRules.ListRank(CustodyState.SkiCarrier), W, "custody states of later rounds last");
            s_Check(LiftRiderRules.More(0) == 0 && LiftRiderRules.More(LiftRiderRules.ListMax) == 0, W, "More 0 up to ListMax");
            s_Check(LiftRiderRules.More(LiftRiderRules.ListMax + 3) == 3, W, "More counts the rest");
            s_Check(LiftRiderRules.More(-5) == 0, W, "More never negative");
            s_Check(LiftRiderRules.ListMax >= 1 && LiftRiderRules.ListMax <= 6, W, "ListMax fits the view's fixed slots (1..6)");
        }


        private static void Lr5LongLine()
        {
            const string W = "riders/LR-5";
            uint f0 = 1_000_000u;   // an arbitrary frame; a second = 60 frames
            const float Cap = 1200f;   // a lift that loads 1,200 a hour: 300 in 15 minutes, 160 in 8, 200 in 10, 120 in 6
            // the levels: the row's on is above its off, the band's on above its off, the band's on is above the row's on
            s_Check(LiftRiderRules.RowOnMin > LiftRiderRules.RowOffMin && LiftRiderRules.LongLineOnMin > LiftRiderRules.LongLineOffMin
                    && LiftRiderRules.LongLineOnMin > LiftRiderRules.RowOnMin && LiftRiderRules.LongLineOffMin >= LiftRiderRules.RowOnMin, W, "on above off; band above row");
            s_Check(LiftRiderRules.RowOnMin == 8f && LiftRiderRules.RowOffMin == 6f && LiftRiderRules.LongLineOnMin == 15f && LiftRiderRules.LongLineOffMin == 10f, W,
                "row 8 / 6, band 15 / 10 minutes of loading");
            s_Check(LiftRiderRules.RowOnFloor > LiftRiderRules.RowOffFloor && LiftRiderRules.LongLineOnFloor > LiftRiderRules.LongLineOffFloor, W, "floors: on above off");
            // the limit: capacity x minutes / 60, rounded down, never under the floor; unknown capacity -1
            s_Check(LiftRiderRules.LineLimit(Cap, 15f, 12) == 300 && LiftRiderRules.LineLimit(Cap, 8f, 6) == 160 && LiftRiderRules.LineLimit(Cap, 10f, 8) == 200, W, "1,200/h: 300 / 160 / 200");
            s_Check(LiftRiderRules.LineLimit(100f, 15f, 12) == 25 && LiftRiderRules.LineLimit(30f, 15f, 12) == 12, W, "a slow lift: rounded down, then the floor");
            s_Check(LiftRiderRules.LineLimit(0f, 15f, 12) == -1 && LiftRiderRules.LineLimit(-5f, 15f, 12) == -1 && LiftRiderRules.LineLimit(float.NaN, 15f, 12) == -1
                    && LiftRiderRules.LineLimit(float.PositiveInfinity, 15f, 12) == -1, W, "unknown capacity: -1");
            // "more than": the limit itself is not over
            s_Check(!LiftRiderRules.LineOver(300, Cap, 15f, 12) && LiftRiderRules.LineOver(301, Cap, 15f, 12), W, "over means more than a quarter of the hourly capacity");
            s_Check(!LiftRiderRules.LineOver(1000, 0f, 15f, 12) && !LiftRiderRules.LineOver(1000, float.NaN, 15f, 12), W, "an unknown capacity is never over");
            // a short rush (a line over the on level for less than the hold) never raises the row
            var st = default(LiftRiderRules.LongLineState);
            for (int s = 0; s <= 80; s += 10)
                st = LiftRiderRules.LongLineStep(st, f0 + (uint)s * 60u, 400, Cap);
            s_Check(!st.On && st.Armed, W, "80 s over the on level: timing, not on");
            st = LiftRiderRules.LongLineStep(st, f0 + 85u * 60u, 50, Cap);
            s_Check(!st.On && !st.Armed, W, "the line fell back before the hold: timing dropped");
            // held for the hold: on
            st = default(LiftRiderRules.LongLineState);
            for (int s = 0; s <= 90; s += 10)
                st = LiftRiderRules.LongLineStep(st, f0 + (uint)s * 60u, 350, Cap);
            s_Check(st.On, W, "90 s over the on level: on");
            // a wobble between the off and the on level keeps it on, whatever its length (no flicker)
            for (int s = 100; s <= 1000; s += 10)
                st = LiftRiderRules.LongLineStep(st, f0 + (uint)s * 60u, s % 20 == 0 ? 210 : 290, Cap);
            s_Check(st.On, W, "210..290 people keeps it on for 15 min");
            // at or under the off level it goes only after its hold, and a return above cancels the timing
            uint t = f0 + 1000u * 60u;
            st = LiftRiderRules.LongLineStep(st, t, 200, Cap);
            st = LiftRiderRules.LongLineStep(st, t + 120u * 60u, 200, Cap);
            s_Check(st.On && st.Armed, W, "120 s at the off level: still on, timing");
            st = LiftRiderRules.LongLineStep(st, t + 150u * 60u, 260, Cap);
            s_Check(st.On && !st.Armed, W, "back above the off level: the timing is canceled");
            st = LiftRiderRules.LongLineStep(st, t + 160u * 60u, 100, Cap);
            st = LiftRiderRules.LongLineStep(st, t + 160u * 60u + 180u * 60u, 100, Cap);
            s_Check(!st.On, W, "180 s under the off level: off");
            // an unknown capacity counts as no line
            st = default(LiftRiderRules.LongLineState);
            st = LiftRiderRules.LongLineStep(st, f0, 900, float.NaN);
            s_Check(!st.On && !st.Armed, W, "unknown capacity: nothing");
            // a gap (the hub was closed) or a clock that went back starts over
            st = default(LiftRiderRules.LongLineState);
            for (int s = 0; s <= 90; s += 10)
                st = LiftRiderRules.LongLineStep(st, f0 + (uint)s * 60u, 400, Cap);
            s_Check(st.On, W, "on before the gap");
            LiftRiderRules.LongLineState after = LiftRiderRules.LongLineStep(st, f0 + 90u * 60u + LiftRiderRules.LongLineStaleFrames + 1u, 10, Cap);
            s_Check(!after.On && !after.Armed, W, "a gap past the stale limit starts from off");
            after = LiftRiderRules.LongLineStep(st, f0, 400, Cap);
            s_Check(!after.On && after.Armed, W, "a clock that went back starts over (timing a new rise)");
            // a slow lift: the floor keeps a handful from naming a long line (30/h: limit 12 people, not 7)
            st = default(LiftRiderRules.LongLineState);
            for (int s = 0; s <= 90; s += 10)
                st = LiftRiderRules.LongLineStep(st, f0 + (uint)s * 60u, 12, 30f);
            s_Check(!st.On && !st.Armed, W, "12 people at a slow lift: not over the floor");
            // the row: on over 8 minutes of loading (160 at 1,200/h), held down to 6 (120)
            s_Check(!LiftRiderRules.RowLineShown(false, 160, Cap) && LiftRiderRules.RowLineShown(false, 161, Cap), W, "row on above 160");
            s_Check(LiftRiderRules.RowLineShown(true, 121, Cap) && !LiftRiderRules.RowLineShown(true, 120, Cap), W, "row held down to 120");
            s_Check(!LiftRiderRules.RowLineShown(true, 500, 0f) && !LiftRiderRules.RowLineShown(false, 500, float.NaN), W, "unknown capacity: no row");
            var flips = 0;
            bool shown = false;
            foreach (int n in new[] { 165, 155, 162, 150, 170, 130, 125 })
            {
                bool now = LiftRiderRules.RowLineShown(shown, n, Cap);
                if (now != shown) flips++;
                shown = now;
            }
            s_Check(flips == 1 && shown, W, "a wobble around the on level flips the row once");
        }

        private static void Lr4Pick()
        {
            const string W = "riders/LR-4";
            s_Check(LiftRiderRules.PickIndex(0, 0, 7, out _) == -1, W, "no rider = -1");
            int k = LiftRiderRules.PickIndex(3, 50, 7, out bool chairs);
            s_Check(chairs && k == 1, W, "chair riders first: 7 % 3 = 1, got " + k + " chairs=" + chairs);
            k = LiftRiderRules.PickIndex(0, 5, 12, out chairs);
            s_Check(!chairs && k == 2, W, "no chair rider: the line, 12 % 5 = 2, got " + k);
            foreach (int roll in new[] { 0, 1, -1, int.MinValue, int.MaxValue, 123456789 })
            {
                k = LiftRiderRules.PickIndex(7, 0, roll, out chairs);
                s_Check(k >= 0 && k < 7 && chairs, W, $"roll {roll}: index {k} in [0, 7)");
            }
        }
    }
}
