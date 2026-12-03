// CustodyRulesTests - the pure custody rules of 1.1 L1 (SkiCustodyRules.cs). Where-tags `custody/...`, CR-1..CR-6.
// - CR-1 the matrix is complete: every state x event cell exactly once, every cell has a proof, the S1a / S4 rows are all Later.
// - CR-2 every L1 cell agrees with Decide (host stands, no Delete all; the LiftRemoved column is read as Delete all).
// - CR-3 the removal policy: carrier Deleted holds only while the host stands and Delete all is not running.
// - CR-4 the power debounce: fires once per Hold episode after the window; flicker, unarmed census, unknown row and the load sequence
//        (Run while the row is unknown, then Hold) never fire early; uint-wrap safe.
// - CR-5 the hold window: wrap-safe expiry at exactly HoldWindowFrames.
// - CR-6 slot and seat geometry: slots 0.8 m apart in files of 40, bench seats centered, floor rows centered, seat clamp.

using System;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class CustodyRulesTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Cr1Complete();
            Cr2Agree();
            Cr3Policy();
            Cr4Debounce();
            Cr5HoldWindow();
            Cr6Geometry();
            s_Check = null;
        }

        private static void Cr1Complete()
        {
            const string W = "custody/CR-1";
            CustodyCell[] m = SkiCustodyRules.Matrix();
            s_Check(m.Length == SkiCustodyRules.StateCount * SkiCustodyRules.EventCount, W, "cells " + m.Length);
            var seen = new int[SkiCustodyRules.StateCount, SkiCustodyRules.EventCount];
            foreach (CustodyCell c in m)
            {
                seen[(int)c.State, (int)c.Event]++;
                s_Check(!string.IsNullOrEmpty(c.Proof), W, "no proof for " + c.State + " x " + c.Event);
                if (c.State == CustodyState.SkiCarrier || c.State == CustodyState.DeckSeat)
                    s_Check(c.Outcome == CustodyOutcome.Later, W, c.State + " x " + c.Event + " is not Later");
                if (c.Outcome == CustodyOutcome.Later)
                    s_Check(c.State >= CustodyState.SkiCarrier || c.Event == CustodyEvent.CloseLift, W,
                        "L1 cell " + c.State + " x " + c.Event + " left Later");
            }
            for (int s = 0; s < SkiCustodyRules.StateCount; s++)
                for (int e = 0; e < SkiCustodyRules.EventCount; e++)
                    s_Check(seen[s, e] == 1, W, (CustodyState)s + " x " + (CustodyEvent)e + " seen " + seen[s, e]);
        }

        private static void Cr2Agree()
        {
            const string W = "custody/CR-2";
            foreach (CustodyCell c in SkiCustodyRules.Matrix())
            {
                bool deleteAll = c.Event == CustodyEvent.LiftRemoved;
                CustodyOutcome d = SkiCustodyRules.Decide(c.State, c.Event, hostStands: true, deleteAll: deleteAll);
                s_Check(d == c.Outcome, W, c.State + " x " + c.Event + ": matrix " + c.Outcome + ", Decide " + d);
            }
        }

        private static void Cr3Policy()
        {
            const string W = "custody/CR-3";
            foreach (CustodyState s in new[] { CustodyState.Line, CustodyState.Chair, CustodyState.Holding })
            {
                s_Check(SkiCustodyRules.Decide(s, CustodyEvent.CarrierDeleted, true, false) == CustodyOutcome.Hold, W, s + " hold");
                s_Check(SkiCustodyRules.Decide(s, CustodyEvent.CarrierDeleted, false, false) == CustodyOutcome.Release, W, s + " host gone");
                s_Check(SkiCustodyRules.Decide(s, CustodyEvent.CarrierDeleted, true, true) == CustodyOutcome.Release, W, s + " Delete all");
                s_Check(SkiCustodyRules.Decide(s, CustodyEvent.HostRemoved, true, false) == CustodyOutcome.Release, W, s + " host removed");
                s_Check(SkiCustodyRules.Decide(s, CustodyEvent.LiftRemoved, true, false) == CustodyOutcome.Hold, W, s + " line gone, station stands");
                s_Check(SkiCustodyRules.Decide(s, CustodyEvent.LiftRemoved, false, false) == CustodyOutcome.Release, W, s + " line + station gone");
                s_Check(SkiCustodyRules.Decide(s, CustodyEvent.CitizenGone, true, false) == CustodyOutcome.Drop, W, s + " citizen gone");
            }
            s_Check(SkiCustodyRules.Decide(CustodyState.Chair, CustodyEvent.PowerCut, true, false) == CustodyOutcome.Release, W, "chair power");
            s_Check(SkiCustodyRules.Decide(CustodyState.Line, CustodyEvent.PowerCut, true, false) == CustodyOutcome.Untouched, W, "line power");
            s_Check(SkiCustodyRules.StateOfKind(SkiCustodyRules.KindChair) == CustodyState.Chair, W, "kind chair");
            s_Check(SkiCustodyRules.StateOfKind(SkiCustodyRules.KindCabin) == CustodyState.Chair, W, "kind cabin");
            s_Check(SkiCustodyRules.StateOfKind(SkiCustodyRules.KindCarriage) == CustodyState.Chair, W, "kind carriage");
            s_Check(SkiCustodyRules.StateOfKind(SkiCustodyRules.KindLineAnchor) == CustodyState.Line, W, "kind line");
            s_Check(SkiCustodyRules.StateOfKind(SkiCustodyRules.KindHoldingAnchor) == CustodyState.Holding, W, "kind holding");
            s_Check(SkiCustodyRules.StateOfKind(200) == CustodyState.Holding, W, "unknown kind");
        }

        private static void Cr4Debounce()
        {
            const string W = "custody/CR-4";
            uint win = SkiCustodyRules.PowerDebounceFrames;
            foreach (uint start in new uint[] { 1000u, uint.MaxValue - 1000u })
            {
                // the load sequence: Run while the row is unknown, then Hold. The window starts at the first known Hold poll.
                var d = new PowerDebounce();
                int fired = 0;
                uint f = start;
                for (int i = 0; i < 4; i++, f += 64)
                    fired += d.Step(LoopGate.Run, true, false, f) ? 1 : 0;
                uint holdStart = f;
                for (; SkiCustodyRules.FramesSince(holdStart, f) <= 3 * win; f += 64)
                {
                    bool fire = d.Step(LoopGate.Hold, true, true, f);
                    if (fire)
                    {
                        fired++;
                        s_Check(SkiCustodyRules.FramesSince(holdStart, f) >= win, W, "fired early at +" + SkiCustodyRules.FramesSince(holdStart, f));
                    }
                }
                s_Check(fired == 1, W, "fired " + fired + " times in one episode (start " + start + ")");
                s_Check(d.Fired && d.Holding, W, "episode state");

                // flicker: Hold for less than the window, then Run, many times: never fires
                var fl = new PowerDebounce();
                int flick = 0;
                f = start;
                for (int k = 0; k < 20; k++)
                {
                    uint s0 = f;
                    for (; SkiCustodyRules.FramesSince(s0, f) < win - 64; f += 64)
                        flick += fl.Step(LoopGate.Hold, true, true, f) ? 1 : 0;
                    flick += fl.Step(LoopGate.Run, true, true, f) ? 1 : 0;
                    f += 64;
                }
                s_Check(flick == 0, W, "flicker fired " + flick);

                // unarmed census or unknown row: never fires
                var ua = new PowerDebounce();
                int un = 0;
                for (f = start; SkiCustodyRules.FramesSince(start, f) < 4 * win; f += 64)
                {
                    un += ua.Step(LoopGate.Hold, false, true, f) ? 1 : 0;
                    un += ua.Step(LoopGate.Hold, true, false, f) ? 1 : 0;
                }
                s_Check(un == 0, W, "unarmed / unknown fired " + un);

                // a second episode after Run fires again
                var two = new PowerDebounce();
                int n2 = 0;
                f = start;
                for (int ep = 0; ep < 2; ep++)
                {
                    uint s0 = f;
                    for (; SkiCustodyRules.FramesSince(s0, f) <= win + 128; f += 64)
                        n2 += two.Step(LoopGate.Hold, true, true, f) ? 1 : 0;
                    two.Step(LoopGate.Run, true, true, f);
                    f += 64;
                }
                s_Check(n2 == 2, W, "two episodes fired " + n2);
            }
        }

        private static void Cr5HoldWindow()
        {
            const string W = "custody/CR-5";
            uint h = SkiCustodyRules.HoldWindowFrames;
            foreach (uint since in new uint[] { 0u, 5000u, uint.MaxValue - 10u, uint.MaxValue - h + 3u })
            {
                s_Check(!SkiCustodyRules.HoldExpired(since, unchecked(since + h - 1)), W, "expired one frame early at " + since);
                s_Check(SkiCustodyRules.HoldExpired(since, unchecked(since + h)), W, "not expired at the window at " + since);
                s_Check(!SkiCustodyRules.HoldExpired(since, since), W, "expired at once at " + since);
            }
            s_Check(h == 10923, W, "one game hour");
        }

        private static void Cr6Geometry()
        {
            const string W = "custody/CR-6";
            const float Eps = 1e-5f;
            s_Check(math.all(math.abs(SkiCustodyRules.SlotOffset(0)) < Eps), W, "slot 0 at the anchor");
            s_Check(math.abs(SkiCustodyRules.SlotOffset(1).z + 0.8f) < Eps, W, "slot 1 0.8 m back");
            s_Check(math.abs(SkiCustodyRules.SlotOffset(39).z + 39 * 0.8f) < 1e-4f, W, "slot 39");
            float3 s40 = SkiCustodyRules.SlotOffset(40);
            s_Check(math.abs(s40.x - 0.8f) < Eps && math.abs(s40.z) < Eps, W, "slot 40 starts the second file");
            s_Check(math.all(math.abs(SkiCustodyRules.SlotOffset(-3)) < Eps), W, "negative slot clamps");
            for (int a = 0; a < 200; a++)
                for (int b = a + 1; b < 200; b++)
                    if (math.distance(SkiCustodyRules.SlotOffset(a), SkiCustodyRules.SlotOffset(b)) < 0.8f - Eps)
                    {
                        s_Check(false, W, "slots " + a + " and " + b + " overlap");
                        return;
                    }
            // a four-seat bench: centered, 0.6 m apart
            float sum = 0f;
            for (int i = 0; i < 4; i++)
                sum += SkiCustodyRules.SeatOffset(i, 4, true).x;
            s_Check(math.abs(sum) < Eps, W, "bench centered");
            s_Check(math.abs(SkiCustodyRules.SeatOffset(1, 4, true).x - SkiCustodyRules.SeatOffset(0, 4, true).x - 0.6f) < Eps, W, "bench pitch");
            s_Check(math.all(math.abs(SkiCustodyRules.SeatOffset(9, 4, true) - SkiCustodyRules.SeatOffset(3, 4, true)) < Eps), W, "seat clamps");
            // an eight-seat cabin floor: two rows of four, centered
            float3 c = float3.zero;
            for (int i = 0; i < 8; i++)
                c += SkiCustodyRules.SeatOffset(i, 8, false);
            s_Check(math.all(math.abs(c) < 1e-4f), W, "floor centered");
            s_Check(math.abs(SkiCustodyRules.SeatOffset(4, 8, false).z - SkiCustodyRules.SeatOffset(0, 8, false).z - 0.6f) < Eps, W, "row pitch");
        }
    }
}
