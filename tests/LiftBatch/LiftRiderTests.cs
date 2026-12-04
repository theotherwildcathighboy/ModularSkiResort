// LiftRiderTests - the pure rules of the hub's lift riders (1.1 L3, LiftRiderRules.cs). Where-tags `riders/...`, LR-1..LR-4.
// - LR-1 the wait: line x 3600 / capacity in seconds at 1x; 0 with no line; -1 with no, zero, negative or non-finite capacity.
// - LR-2 the grade: None without a line, Unknown without a capacity, Short up to half the ride, Medium up to the ride, Long beyond it
//        (boundaries inclusive); an unknown ride time falls back to FallbackRideS; the grade holds at any sim speed (one clock).
// - LR-3 the list: chair riders first, then held, then the line; More never negative, ListMax names at most.
// - LR-4 the follow pick: chair riders when any, else the line; -1 with no rider; every roll (negative and int.MaxValue included) in range.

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
