// LiftDayTests - the pure rules of the lift day, 1.1 L2 (SkiLiftDayRules.cs). Where-tags `lift-day/...`, LD-1..LD-8.
// - LD-1 line order: holding riders first, then FIFO by the frame each reached the line (wrap-safe), then entity index.
// - LD-2 the arrival intercept: radius, a lift in reach, lift hours, enough of the day left.
// - LD-3 closing in line: stay until the deadline, last ride within the grace, then leave; a late arrival leaves at once.
// - LD-4 at the top: a lap while the run down ends before the deadline, else leave.
// - LD-5 boarding: only a running, open, player-open lift inside the lift hours.
// - LD-6 the Close lift request: read-modify-write of bit 0 only, last request wins; the service state Open / Closing / Closed.
// - LD-7 the corral: slots 0.8 m apart, the head behind the load point, single file through the terminal, serpentine lanes beside it,
//        no two slots on one spot, each rider facing the slot ahead.
// - LD-8 hidden walk and run-down frames.

using System;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class LiftDayTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Ld1Order();
            Ld2Intercept();
            Ld3InLine();
            Ld4AtTop();
            Ld5Boarding();
            Ld6CloseLift();
            Ld7Corral();
            Ld8Frames();
            s_Check = null;
        }

        private static void Ld1Order()
        {
            const string W = "lift-day/LD-1";
            s_Check(SkiLiftDayRules.LineOrder(true, 900, 5, false, 100, 1) < 0, W, "holding before line");
            s_Check(SkiLiftDayRules.LineOrder(false, 100, 9, true, 50, 1) > 0, W, "line after holding");
            s_Check(SkiLiftDayRules.LineOrder(false, 100, 9, false, 200, 1) < 0, W, "earlier first (FIFO)");
            s_Check(SkiLiftDayRules.LineOrder(false, 300, 1, false, 200, 9) > 0, W, "later second");
            s_Check(SkiLiftDayRules.LineOrder(false, 200, 1, false, 200, 9) < 0, W, "tie by index");
            s_Check(SkiLiftDayRules.LineOrder(false, uint.MaxValue - 5, 1, false, 10, 2) < 0, W, "wrap: the frame before the wrap is earlier");
            var list = new System.Collections.Generic.List<(bool h, uint r, int i)> { (false, 30, 3), (true, 99, 7), (false, 10, 4), (false, 30, 1) };
            list.Sort((a, b) => SkiLiftDayRules.LineOrder(a.h, a.r, a.i, b.h, b.r, b.i));
            s_Check(list[0].i == 7 && list[1].i == 4 && list[2].i == 1 && list[3].i == 3, W, "sorted order " + string.Join(",", list));
        }

        private static void Ld2Intercept()
        {
            const string W = "lift-day/LD-2";
            uint now = 100000, deadline = now + 3 * 10923;
            s_Check(SkiLiftDayRules.Intercept(30f, true, true, now, deadline), W, "near, lift, hours, day left");
            s_Check(!SkiLiftDayRules.Intercept(SkiLiftDayRules.InterceptRadiusM + 1f, true, true, now, deadline), W, "too far from the lodge");
            s_Check(!SkiLiftDayRules.Intercept(30f, false, true, now, deadline), W, "no lift in reach");
            s_Check(!SkiLiftDayRules.Intercept(30f, true, false, now, deadline), W, "outside the lift hours");
            s_Check(!SkiLiftDayRules.Intercept(30f, true, true, now, now + SkiLiftDayRules.MinDayLeftFrames - 1), W, "too little day left");
            s_Check(SkiLiftDayRules.Intercept(30f, true, true, now, now + SkiLiftDayRules.MinDayLeftFrames + 1), W, "just enough day left");
            s_Check(!SkiLiftDayRules.Intercept(30f, true, true, now, now - 5), W, "deadline passed");
        }

        private static void Ld3InLine()
        {
            const string W = "lift-day/LD-3";
            uint d = 500000;
            s_Check(SkiLiftDayRules.InLine(d - 100, d, d - 2000) == LineExit.Stay, W, "before the deadline");
            s_Check(SkiLiftDayRules.InLine(d, d, d - 2000) == LineExit.Stay, W, "at the deadline");
            s_Check(SkiLiftDayRules.InLine(d + 100, d, d - 2000) == LineExit.Stay, W, "last ride (grace)");
            s_Check(SkiLiftDayRules.InLine(d + SkiLiftDayRules.LastRideGraceFrames, d, d - 2000) == LineExit.Stay, W, "grace edge");
            s_Check(SkiLiftDayRules.InLine(d + SkiLiftDayRules.LastRideGraceFrames + 1, d, d - 2000) == LineExit.Leave, W, "grace over");
            s_Check(SkiLiftDayRules.InLine(d + 10, d, d + 5) == LineExit.Leave, W, "reached the line after the deadline");
            s_Check(SkiLiftDayRules.InLine(5, 3, uint.MaxValue - 2) == LineExit.Stay, W, "wrap-safe grace");
        }

        private static void Ld4AtTop()
        {
            const string W = "lift-day/LD-4";
            uint d = 500000;
            s_Check(SkiLiftDayRules.AtTop(d - 5000, d, 1000) == TopExit.Lap, W, "a lap fits");
            s_Check(SkiLiftDayRules.AtTop(d - 500, d, 1000) == TopExit.Leave, W, "the run down ends after the deadline");
            s_Check(SkiLiftDayRules.AtTop(d + 1, d, 0) == TopExit.Leave, W, "after the deadline");
        }

        private static void Ld5Boarding()
        {
            const string W = "lift-day/LD-5";
            s_Check(SkiLiftDayRules.BoardingOpen(false, false, false, true), W, "open");
            s_Check(!SkiLiftDayRules.BoardingOpen(true, false, false, true), W, "held");
            s_Check(!SkiLiftDayRules.BoardingOpen(false, true, false, true), W, "Close lift");
            s_Check(!SkiLiftDayRules.BoardingOpen(false, false, true, true), W, "area closed");
            s_Check(!SkiLiftDayRules.BoardingOpen(false, false, false, false), W, "before the lift hours");
        }

        private static void Ld6CloseLift()
        {
            const string W = "lift-day/LD-6";
            int f = 0x40;   // a later round's bit survives
            f = SkiLiftDayRules.ApplyRequest(f, true);
            s_Check(f == 0x41 && SkiLiftDayRules.CloseRequested(f), W, "close sets bit 0 only: " + f);
            f = SkiLiftDayRules.ApplyRequest(f, true);
            s_Check(f == 0x41, W, "close twice is idempotent");
            f = SkiLiftDayRules.ApplyRequest(f, false);
            s_Check(f == 0x40 && !SkiLiftDayRules.CloseRequested(f), W, "open clears bit 0 only: " + f);
            int q = 0;   // a queue of requests: the last one wins
            foreach (bool close in new[] { true, false, true })
                q = SkiLiftDayRules.ApplyRequest(q, close);
            s_Check(SkiLiftDayRules.CloseRequested(q), W, "last request wins");
            s_Check(SkiLiftDayRules.ServiceOf(false, 12) == LiftServiceState.Open, W, "open with riders");
            s_Check(SkiLiftDayRules.ServiceOf(true, 3) == LiftServiceState.Closing, W, "closing: riders on the carriers");
            s_Check(SkiLiftDayRules.ServiceOf(true, 0) == LiftServiceState.Closed, W, "closed: empty");
        }

        private static void Ld7Corral()
        {
            const string W = "lift-day/LD-7";
            foreach (float depth in new[] { 0f, 14f, 16f })
            {
                float2 head = SkiLiftDayRules.CorralSlot(0, depth, out float2 f0);
                s_Check(math.abs(head.x) < 1e-5f && math.abs(head.y + SkiLiftDayRules.HeadBackM) < 1e-5f && f0.y == 1f, W, "head at depth " + depth);
                var seen = new System.Collections.Generic.HashSet<(int, int)>();
                float2 prev = head;
                for (int s = 1; s < 200; s++)
                {
                    float2 p = SkiLiftDayRules.CorralSlot(s, depth, out float2 face);
                    s_Check(seen.Add(((int)math.round(p.x * 100f), (int)math.round(p.y * 100f))), W, "slot " + s + " repeats a spot (depth " + depth + ")");
                    s_Check(p.y < 0f && p.x >= -1e-4f, W, "slot " + s + " behind the load point on the right: " + p);
                    float gap = math.distance(p, prev);
                    s_Check(gap >= SkiCustodyRules.SlotSpacingM - 1e-3f && gap <= 1.6f, W, "slot " + s + " gap " + gap.ToString("F3"));
                    float2 toAhead = math.normalizesafe(prev - p);
                    s_Check(math.dot(toAhead, face) > 0.6f, W, "slot " + s + " faces the slot ahead (depth " + depth + ")");
                    prev = p;
                }
                int inTerminal = (int)math.floor(depth / SkiCustodyRules.SlotSpacingM);
                float2 last = SkiLiftDayRules.CorralSlot(inTerminal, depth, out _);
                s_Check(math.abs(last.x) < 1e-5f, W, "terminal slots single file at depth " + depth);
            }
            float2 deep = SkiLiftDayRules.CorralSlot(-3, 0f, out _);
            s_Check(math.abs(deep.y + SkiLiftDayRules.HeadBackM) < 1e-5f, W, "a negative slot clamps to the head");
            s_Check(SkiLiftDayRules.TerminalDepthM("detachable") > 0f && SkiLiftDayRules.TerminalDepthM("fixedGrip") == 0f, W, "terminal depths");
        }

        private static void Ld8Frames()
        {
            const string W = "lift-day/LD-8";
            s_Check(SkiLiftDayRules.WalkFrames(167f) == 6000, W, "167 m walk = 100 s = 6000 frames: " + SkiLiftDayRules.WalkFrames(167f));
            s_Check(SkiLiftDayRules.WalkFrames(-5f) == 0, W, "negative distance");
            uint run = SkiLiftDayRules.RunDownFrames(900f);
            s_Check(run == 7800, W, "900 m lift: 1170 m run at 9 m/s = 130 s = 7800 frames: " + run);
        }
    }
}
