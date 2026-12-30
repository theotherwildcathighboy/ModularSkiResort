// CustodyRulesTests - the pure custody rules of 1.1 L1 (SkiCustodyRules.cs). Where-tags `custody/...`, CR-1..CR-6.
// - CR-1 the matrix is complete: every state x event cell exactly once, every cell has a proof, and no cell is Later (L1 and L2 decided
//        their rows, S1a the ski carrier row, the wave-1 merge its closing-time and lodge-removed cells, T351a the deck seat row).
// - CR-2 every L1 cell agrees with Decide (host stands, no Delete all; the LiftRemoved column is read as Delete all).
// - CR-3 the removal policy: carrier Deleted holds only while the host stands and Delete all is not running.
// - CR-4 the power-cut release: once per Hold episode after one game hour; flicker, unarmed census, unknown row and the load
//        sequence (Run while the row is unknown, then Hold) never fire early; uint-wrap safe.
// - CR-5 the hold window: wrap-safe expiry at exactly HoldWindowFrames.
// - CR-6 slot and seat geometry: slots 0.8 m apart in files of 40, bench seats centered, floor rows centered, seat clamp.
// - CR-10 no release on a highway pedestrian lane; the base-lane ladder 200 / 400 / 800 / 1600 m ends at the walk network.
// - CR-11 the bound-pruned pick, ladder and lane filter equal the brute-force answers (r8 perf).
// - CR-12 the lunch seat (T351a): kind 7 is the DeckSeat state and adopted at a load (kind 6 and 0 are not); the seat or the lodge gone
//         ends the lunch (Reroute), Delete all releases, a lift bulldozed alone leaves the lunch alone, a load ends it (Reroute).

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
            Cr7ReleaseSpot();
            Cr8BaseLane();
            Cr9VanishGate();
            Cr10HighwayAndLadder();
            Cr11BoundPruning();
            Cr12LunchSeat();
            Cr13Bus();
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
                s_Check(c.Outcome != CustodyOutcome.Later, W, c.State + " x " + c.Event + " left Later");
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
            // L2: Close lift reroutes the waiting riders and lets the carriers run until empty
            s_Check(SkiCustodyRules.Decide(CustodyState.Line, CustodyEvent.CloseLift, true, false) == CustodyOutcome.Reroute, W, "line close");
            s_Check(SkiCustodyRules.Decide(CustodyState.Holding, CustodyEvent.CloseLift, true, false) == CustodyOutcome.Reroute, W, "holding close");
            s_Check(SkiCustodyRules.Decide(CustodyState.Chair, CustodyEvent.CloseLift, true, false) == CustodyOutcome.Untouched, W, "chair close");
            s_Check(SkiCustodyRules.Decide(CustodyState.Chair, CustodyEvent.ClosingTime, true, false) == CustodyOutcome.Untouched, W, "chair closing");
            s_Check(SkiCustodyRules.Decide(CustodyState.Line, CustodyEvent.LodgeRemoved, true, false) == CustodyOutcome.Untouched, W, "line lodge gone");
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
            uint win = SkiCustodyRules.PowerReleaseFrames;
            // riders on a stopped chair wait one game hour (the hold window) before the evacuation; the lift's own no-power debounce
            // (its line, its bill, a top block's download) stays about 11 game minutes
            s_Check(win == SkiCustodyRules.HoldWindowFrames && win == 10923u, W, "the release window is not one game hour (" + win + ")");
            s_Check(SkiCustodyRules.PowerDebounceFrames == 2048u && SkiCustodyRules.PowerDebounceFrames < win, W,
                    "the no-power debounce moved or outlasts the riders' wait");
            {
                // a cut of 11 game minutes (the lift's debounce) and of 59 minutes keeps the riders seated; the hour evacuates them
                var cut = new PowerDebounce();
                int early = 0;
                uint f0 = 5000u, f1 = f0;
                for (; SkiCustodyRules.FramesSince(f0, f1) < win; f1 += 64)
                    early += cut.Step(LoopGate.Hold, true, true, f1) ? 1 : 0;
                s_Check(early == 0, W, "riders released before the hour (" + early + ")");
                bool atHour = false;
                for (int i = 0; i < 2 && !atHour; i++, f1 += 64)
                    atHour = cut.Step(LoopGate.Hold, true, true, f1);
                s_Check(atHour, W, "no release at the hour");
            }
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
            s_Check(math.abs(SkiCustodyRules.SeatOffset(4, 8, false).z - SkiCustodyRules.SeatOffset(0, 8, false).z - SkiCustodyRules.CabinRowPitchM) < Eps, W, "row pitch");
            // the carrier's datum: a bench sits the clip SitDatumM under the cushion top, SitAheadM ahead of its center; the lateral
            // layout is unchanged; a cabin stands on its floor, its rows centered on the floor center
            float3 fg = SkiCustodyRules.SeatOffset(2, 3, true, 0.15f, -0.16f), fg0 = SkiCustodyRules.SeatOffset(2, 3, true);
            s_Check(math.abs(fg.y - (0.15f - SkiCustodyRules.SitDatumM)) < Eps && math.abs(fg.z - (-0.16f + SkiCustodyRules.SitAheadM)) < Eps, W,
                    $"FG bench seat {fg}");
            s_Check(math.abs(fg.x - fg0.x) < Eps, W, "the datum keeps the bench layout");
            float3 cab = SkiCustodyRules.SeatOffset(0, 8, false, 0.3f, 0.5f), cab0 = SkiCustodyRules.SeatOffset(0, 8, false);
            s_Check(math.abs(cab.y - 0.3f) < Eps && math.abs(cab.z - cab0.z - 0.5f) < Eps && math.abs(cab.x - cab0.x) < Eps, W, $"cabin floor seat {cab}");
            s_Check(math.abs(cab0.y) < Eps, W, "an unknown cabin type stands on its origin, as before r109");
        }

        /// <summary>CR-7: the release spot (PLAN rev 6 W14). Station lanes at any distance, then other lanes within NearLaneRangeM (xz),
        /// then the composed pose; the nearest point on a curve.</summary>
        private static void Cr7ReleaseSpot()
        {
            const string W = "custody/CR-7";
            SkiCustodyRules.WalkLane Line(float x0, float z0, float x1, float z1, bool station, float y = 0f)
            {
                var a = new float3(x0, y, z0);
                var d = new float3(x1, y, z1);
                return new SkiCustodyRules.WalkLane(a, math.lerp(a, d, 1f / 3f), math.lerp(a, d, 2f / 3f), d, station);
            }
            var at = new float3(0f, 50f, 0f);

            // nearest point on a straight lane: the foot of the perpendicular, y from the lane
            float3 p = SkiCustodyRules.NearestOnCubic(new float3(-10, 2, 5), new float3(-10f / 3f, 2, 5), new float3(10f / 3f, 2, 5), new float3(10, 2, 5), at, out float t);
            s_Check(math.distance(p, new float3(0, 2, 5)) < 0.01f && math.abs(t - 0.5f) < 0.01f, W, "foot of perpendicular " + p);
            // clamped to the end of the lane
            p = SkiCustodyRules.NearestOnCubic(new float3(20, 0, 0), new float3(25, 0, 0), new float3(30, 0, 0), new float3(40, 0, 0), at, out t);
            s_Check(math.distance(p, new float3(20, 0, 0)) < 0.01f && t < 0.01f, W, "end clamp " + p);
            // a curved lane: the result is no farther than any of 1000 samples
            float3 qa = new float3(-30, 0, 40), qb = new float3(-10, 0, -20), qc = new float3(10, 0, -20), qd = new float3(30, 0, 40);
            p = SkiCustodyRules.NearestOnCubic(qa, qb, qc, qd, at, out _);
            float brute = float.MaxValue;
            for (int i = 0; i <= 1000; i++)
                brute = math.min(brute, math.distance(SkiCustodyRules.Cubic(qa, qb, qc, qd, i / 1000f).xz, at.xz));
            s_Check(math.distance(p.xz, at.xz) <= brute + 0.01f, W, "curve nearest " + math.distance(p.xz, at.xz) + " vs " + brute);

            // no lanes: the composed pose
            s_Check(SkiCustodyRules.PickReleaseSpot(at, null, out p) == SkiCustodyRules.ReleaseSpot.Composed && p.Equals(at), W, "no lanes");
            var lanes = new System.Collections.Generic.List<SkiCustodyRules.WalkLane>();
            s_Check(SkiCustodyRules.PickReleaseSpot(at, lanes, out p) == SkiCustodyRules.ReleaseSpot.Composed, W, "empty list");
            // a near lane within range wins over the pose
            lanes.Add(Line(-50, 60, 50, 60, false, 3f));
            s_Check(SkiCustodyRules.PickReleaseSpot(at, lanes, out p) == SkiCustodyRules.ReleaseSpot.NearLane && math.distance(p, new float3(0, 3, 60)) < 0.01f,
                W, "near lane " + p);
            // out of range (xz 100.5 m): the pose
            lanes.Clear();
            lanes.Add(Line(-50, 100.5f, 50, 100.5f, false));
            s_Check(SkiCustodyRules.PickReleaseSpot(at, lanes, out _) == SkiCustodyRules.ReleaseSpot.Composed, W, "near lane out of range");
            // exactly at range: inside (inclusive)
            lanes.Clear();
            lanes.Add(Line(-50, SkiCustodyRules.NearLaneRangeM, 50, SkiCustodyRules.NearLaneRangeM, false));
            s_Check(SkiCustodyRules.PickReleaseSpot(at, lanes, out _) == SkiCustodyRules.ReleaseSpot.NearLane, W, "range inclusive");
            // height does not count (xz only): a lane 300 m below, 10 m away in xz
            lanes.Clear();
            lanes.Add(Line(-50, 10, 50, 10, false, -250f));
            s_Check(SkiCustodyRules.PickReleaseSpot(at, lanes, out _) == SkiCustodyRules.ReleaseSpot.NearLane, W, "xz distance");
            // a station lane wins at any distance, over a nearer lane
            lanes.Clear();
            lanes.Add(Line(-5, 5, 5, 5, false));
            lanes.Add(Line(900, 900, 910, 900, true, 7f));
            s_Check(SkiCustodyRules.PickReleaseSpot(at, lanes, out p) == SkiCustodyRules.ReleaseSpot.StationLane && math.distance(p, new float3(900, 7, 900)) < 0.01f,
                W, "station lane first " + p);
            // of two station lanes, the nearer
            lanes.Add(Line(300, 0, 300, 10, true));
            s_Check(SkiCustodyRules.PickReleaseSpot(at, lanes, out p) == SkiCustodyRules.ReleaseSpot.StationLane && math.distance(p.xz, new float2(300, 0)) < 0.01f,
                W, "nearest station lane " + p);
            // ties keep the earlier lane
            lanes.Clear();
            lanes.Add(Line(-10, 20, 10, 20, false, 1f));
            lanes.Add(Line(-10, -20, 10, -20, false, 2f));
            s_Check(SkiCustodyRules.PickReleaseSpot(at, lanes, out p) == SkiCustodyRules.ReleaseSpot.NearLane && math.abs(p.y - 1f) < 1e-4f, W, "tie keeps first");
        }

        /// <summary>CR-8: no walk lane within reach (a top station far up the mountain) -> the base station's walk lane, never the pose
        /// while the base has a lane; the pose only with no base lane either; a station or near lane still wins over the base.</summary>
        private static void Cr8BaseLane()
        {
            const string W = "custody/CR-8";
            SkiCustodyRules.WalkLane Line(float x0, float z0, float x1, float z1, bool station, float y = 0f)
            {
                var a = new float3(x0, y, z0);
                var d = new float3(x1, y, z1);
                return new SkiCustodyRules.WalkLane(a, math.lerp(a, d, 1f / 3f), math.lerp(a, d, 2f / 3f), d, station);
            }
            // The base-lane rings widen past the station's own ring, strictly, so a base with no real walk lane within 100 m (W14 round 3:
            // a highway shoulder was its only lane) still finds one before the drawn pose.
            float[] rings = SkiCustodyRules.BaseLaneRangesM;
            bool widening = rings.Length > 0 && rings[0] > SkiCustodyRules.NearLaneRangeM;
            for (int i = 1; i < rings.Length; i++)
                widening &= rings[i] > rings[i - 1];
            s_Check(widening && rings[rings.Length - 1] >= 1000f, W, "base-lane rings must widen past " + SkiCustodyRules.NearLaneRangeM + " m to at least 1 km");
            var top = new float3(0f, 900f, 0f);
            var none = new System.Collections.Generic.List<SkiCustodyRules.WalkLane>();
            var far = new System.Collections.Generic.List<SkiCustodyRules.WalkLane> { Line(500, -50, 500, 50, false) };   // 500 m: out of reach
            var bases = new System.Collections.Generic.List<SkiCustodyRules.WalkLane> { Line(1200, 0, 1200, 40, true, 300f), Line(1000, 900, 1010, 900, true, 300f) };

            // nothing within reach -> the base lane nearest the rider, at any distance, with the lane's height
            var spot = SkiCustodyRules.PickReleaseSpot(top, far, bases, out float3 p);
            s_Check(spot == SkiCustodyRules.ReleaseSpot.BaseLane && math.distance(p, new float3(1200, 300, 0)) < 0.01f, W, "top, no lane in reach -> base " + spot + " " + p);
            spot = SkiCustodyRules.PickReleaseSpot(top, none, bases, out p);
            s_Check(spot == SkiCustodyRules.ReleaseSpot.BaseLane, W, "no lanes at all -> base " + spot);
            spot = SkiCustodyRules.PickReleaseSpot(top, null, bases, out _);
            s_Check(spot == SkiCustodyRules.ReleaseSpot.BaseLane, W, "null lanes -> base " + spot);
            // no base lane either -> the pose
            spot = SkiCustodyRules.PickReleaseSpot(top, far, none, out p);
            s_Check(spot == SkiCustodyRules.ReleaseSpot.Composed && p.Equals(top), W, "no base lane -> pose " + spot);
            spot = SkiCustodyRules.PickReleaseSpot(top, far, null, out p);
            s_Check(spot == SkiCustodyRules.ReleaseSpot.Composed && p.Equals(top), W, "null base -> pose " + spot);
            // a lane within reach still wins over the base
            var near = new System.Collections.Generic.List<SkiCustodyRules.WalkLane> { Line(-50, 60, 50, 60, false, 880f) };
            spot = SkiCustodyRules.PickReleaseSpot(top, near, bases, out p);
            s_Check(spot == SkiCustodyRules.ReleaseSpot.NearLane && math.distance(p, new float3(0, 880, 60)) < 0.01f, W, "near wins over base " + spot);
            // the top station's own lane (any distance) wins over the base
            var topStation = new System.Collections.Generic.List<SkiCustodyRules.WalkLane> { Line(700, 0, 700, 10, true, 890f) };
            spot = SkiCustodyRules.PickReleaseSpot(top, topStation, bases, out p);
            s_Check(spot == SkiCustodyRules.ReleaseSpot.StationLane && math.distance(p.xz, new float2(700, 0)) < 0.01f, W, "station wins over base " + spot);
            // property: over a grid of rider spots with no lane in reach, the pick is never Composed while a base lane exists
            int composed = 0;
            for (int x = -2000; x <= 2000; x += 250)
                for (int z = -2000; z <= 2000; z += 250)
                    if (SkiCustodyRules.PickReleaseSpot(new float3(x, 500, z), none, bases, out _) == SkiCustodyRules.ReleaseSpot.Composed)
                        composed++;
            s_Check(composed == 0, W, "never the pose while a base lane exists (" + composed + " of 289)");
            // the three-argument form keeps the old contract (no base tier)
            s_Check(SkiCustodyRules.PickReleaseSpot(top, far, out _) == SkiCustodyRules.ReleaseSpot.Composed, W, "3-arg form has no base tier");
        }

        /// <summary>CR-9: the vanish gate's statistics (tools/testbridge/Ski/VanishGate.cs): Wilson bounds, the one-sided 95 % bound of the
        /// share difference against the 5-point margin.</summary>
        private static void Cr9VanishGate()
        {
            const string W = "custody/CR-9";
            SkiTestBridge.VanishGate.Wilson(0, 10, out double lo, out double hi);
            s_Check(lo == 0 && hi > 0.27 && hi < 0.29, W, "Wilson 0/10 " + lo + ".." + hi);       // 0..0.278
            SkiTestBridge.VanishGate.Wilson(30, 300, out lo, out hi);
            s_Check(lo > 0.069 && lo < 0.072 && hi > 0.138 && hi < 0.141, W, "Wilson 30/300 " + lo + ".." + hi);   // 0.0710..0.1394
            s_Check(SkiTestBridge.VanishGate.Pass(30, 300, 30, 300, out double up) && up > 0.039 && up < 0.041, W, "equal shares pass, bound " + up);
            s_Check(!SkiTestBridge.VanishGate.Pass(45, 300, 30, 300, out up), W, "5 points worse fails, bound " + up);
            s_Check(SkiTestBridge.VanishGate.Pass(15, 300, 60, 300, out up) && up < 0, W, "better than control passes, bound " + up);
            s_Check(!SkiTestBridge.VanishGate.Pass(1, 10, 1, 10, out up), W, "tiny groups fail (bound " + up + ")");
            s_Check(!SkiTestBridge.VanishGate.Pass(0, 0, 3, 300, out _) && !SkiTestBridge.VanishGate.Pass(3, 300, 0, 0, out _), W, "an empty group fails");
            s_Check(SkiTestBridge.VanishGate.Pass(0, 300, 0, 300, out up) && up == 0, W, "0 vs 0 passes with bound 0");
        }

        /// <summary>CR-10 (W14 round 3): the release never lands on a highway pedestrian lane, and the base-lane ladder 200 / 400 / 800 /
        /// 1600 m always ends at the walk network. Candidates carry their traits; the chain under test is the game's: IsReleaseLane
        /// filters (SkiRiderSystem.AddWalkLane), WidenToWalkLanes picks the first ring (SkiRiderSystem.BaseLanes), PickReleaseSpot picks
        /// the point. Round 3 case: a base whose only lane within 100 m is a highway shoulder 80 m away, the walk network 700 m away.</summary>
        private static void Cr10HighwayAndLadder()
        {
            const string W = "custody/CR-10";
            SkiCustodyRules.WalkLane Line(float x0, float z0, float x1, float z1, float y = 300f)
            {
                var a = new float3(x0, y, z0);
                var d = new float3(x1, y, z1);
                return new SkiCustodyRules.WalkLane(a, math.lerp(a, d, 1f / 3f), math.lerp(a, d, 2f / 3f), d, true);
            }
            // the predicate
            s_Check(SkiCustodyRules.IsReleaseLane(false, false, false, false), W, "a plain walk lane is a release lane");
            s_Check(!SkiCustodyRules.IsReleaseLane(false, false, false, true), W, "a highway pedestrian lane is not");
            s_Check(!SkiCustodyRules.IsReleaseLane(true, false, false, false) && !SkiCustodyRules.IsReleaseLane(false, true, false, false) &&
                    !SkiCustodyRules.IsReleaseLane(false, false, true, false), W, "unsafe, crosswalk and on-water lanes are not");

            var top = new float3(0f, 900f, 2000f);   // a top unload far up the mountain: no lane within reach
            var baseAt = new float3(0f, 300f, 0f);
            // candidates as the game sees them: (lane, onHighway)
            (SkiCustodyRules.WalkLane lane, bool highway)[] Round3(float walkAt) => new[]
            {
                (Line(80, -200, 80, 200), true),            // the highway shoulder, 80 m from the base
                (Line(-60, -300, -60, 300), true),          // the other carriageway's shoulder
                (Line(walkAt, -20, walkAt, 20), false),     // the walk network
            };
            System.Collections.Generic.List<SkiCustodyRules.WalkLane> Filter((SkiCustodyRules.WalkLane lane, bool highway)[] cands)
            {
                var keep = new System.Collections.Generic.List<SkiCustodyRules.WalkLane>();
                foreach (var c in cands)
                    if (SkiCustodyRules.IsReleaseLane(false, false, false, c.highway))
                        keep.Add(c.lane);
                return keep;
            }
            bool OnWalk(float3 p, float walkAt) => math.abs(p.x - walkAt) < 0.01f && math.abs(p.z) <= 20.01f;

            // the round 3 base: the release lands on the walk network 700 m out, never on the shoulder 80 m out
            var wide = new System.Collections.Generic.List<SkiCustodyRules.WalkLane>();
            int ring = SkiCustodyRules.WidenToWalkLanes(baseAt, Filter(Round3(700f)), wide);
            SkiCustodyRules.ReleaseSpot spot = SkiCustodyRules.PickReleaseSpot(top, null, wide, out float3 p0);
            s_Check(ring == 2 && wide.Count == 1, W, "round 3 base: ring " + ring + " (want 2, 800 m), " + wide.Count + " lane(s)");
            s_Check(spot == SkiCustodyRules.ReleaseSpot.BaseLane && OnWalk(p0, 700f), W, "round 3 base: " + spot + " at " + p0 + ", want the walk lane at x 700");

            // every rung: a walk lane at d is found in the first ring that reaches it, the release on it
            float[] at = { 150f, 350f, 700f, 1500f };
            int[] want = { 0, 1, 2, 3 };
            for (int i = 0; i < at.Length; i++)
            {
                wide.Clear();
                ring = SkiCustodyRules.WidenToWalkLanes(baseAt, Filter(Round3(at[i])), wide);
                spot = SkiCustodyRules.PickReleaseSpot(top, null, wide, out float3 p);
                s_Check(ring == want[i] && spot == SkiCustodyRules.ReleaseSpot.BaseLane && OnWalk(p, at[i]), W,
                        "walk lane at " + at[i] + " m: ring " + ring + " (want " + want[i] + "), " + spot + " at " + p);
            }
            // the first ring wins: a near walk lane keeps a farther one out
            wide.Clear();
            var two = Filter(Round3(150f));
            two.Add(Line(700, -20, 700, 20));
            ring = SkiCustodyRules.WidenToWalkLanes(baseAt, two, wide);
            s_Check(ring == 0 && wide.Count == 1, W, "near lane first: ring " + ring + ", " + wide.Count + " lane(s)");
            // beyond the last ring, or highways only: no base lane, the drawn pose (never a highway lane)
            wide.Clear();
            ring = SkiCustodyRules.WidenToWalkLanes(baseAt, Filter(Round3(2000f)), wide);
            spot = SkiCustodyRules.PickReleaseSpot(top, null, wide, out float3 pf);
            s_Check(ring == -1 && wide.Count == 0 && spot == SkiCustodyRules.ReleaseSpot.Composed && pf.Equals(top), W,
                    "walk lane at 2000 m: ring " + ring + ", " + spot);
            wide.Clear();
            var highwaysOnly = new[] { (Line(80, -200, 80, 200), true), (Line(-60, -300, -60, 300), true) };
            ring = SkiCustodyRules.WidenToWalkLanes(baseAt, Filter(highwaysOnly), wide);
            s_Check(ring == -1 && wide.Count == 0, W, "highways only: no base lane (ring " + ring + ")");

            // sweep: highway shoulders at every offset 10..190 m, the walk network at 120..1590 m; the release is always on the walk lane
            int runs = 0, bad = 0;
            for (float h = 10f; h < 200f; h += 30f)
                for (float wx = 120f; wx < 1600f; wx += 70f)
                {
                    var cands = new[] { (Line(h, -300, h, 300), true), (Line(-h, -300, -h, 300), true), (Line(wx, -20, wx, 20), false) };
                    wide.Clear();
                    SkiCustodyRules.WidenToWalkLanes(baseAt, Filter(cands), wide);
                    spot = SkiCustodyRules.PickReleaseSpot(top, null, wide, out float3 ps);
                    runs++;
                    if (spot != SkiCustodyRules.ReleaseSpot.BaseLane || !OnWalk(ps, wx))
                        bad++;
                }
            s_Check(bad == 0, W, "sweep: " + bad + " of " + runs + " releases off the walk lane");
        }

        /// <summary>CR-12 (T351a): the lunch seat row and the adopt set.</summary>
        private static void Cr12LunchSeat()
        {
            const string W = "custody/CR-12";
            s_Check(SkiCustodyRules.StateOfKind(SkiCustodyRules.KindDeckSeat) == CustodyState.DeckSeat, W, "kind 7 is the deck seat");
            s_Check(SkiCustodyRules.AdoptsKind(SkiCustodyRules.KindDeckSeat), W, "kind 7 adopted");
            s_Check(!SkiCustodyRules.AdoptsKind(SkiCustodyRules.KindSkiCarrier), W, "kind 6 is the ski carrier system's");
            s_Check(!SkiCustodyRules.AdoptsKind(0), W, "kind 0 is the heal's");
            for (byte k = SkiCustodyRules.KindChair; k <= SkiCustodyRules.KindHoldingAnchor; k++)
                s_Check(SkiCustodyRules.AdoptsKind(k), W, "kind " + k + " adopted");
            const CustodyState D = CustodyState.DeckSeat;
            s_Check(SkiCustodyRules.Decide(D, CustodyEvent.CarrierDeleted, true, false) == CustodyOutcome.Reroute, W, "seat deleted: the end path");
            s_Check(SkiCustodyRules.Decide(D, CustodyEvent.CarrierDeleted, false, true) == CustodyOutcome.Release, W, "seat deleted, Delete all");
            s_Check(SkiCustodyRules.Decide(D, CustodyEvent.HostRemoved, false, false) == CustodyOutcome.Reroute, W, "lodge gone: the end path");
            s_Check(SkiCustodyRules.Decide(D, CustodyEvent.HostRemoved, false, true) == CustodyOutcome.Release, W, "lodge gone, Delete all");
            s_Check(SkiCustodyRules.Decide(D, CustodyEvent.LiftRemoved, true, false) == CustodyOutcome.Untouched, W, "a lift bulldozed alone");
            s_Check(SkiCustodyRules.Decide(D, CustodyEvent.LiftRemoved, true, true) == CustodyOutcome.Release, W, "Delete all");
            s_Check(SkiCustodyRules.Decide(D, CustodyEvent.SaveLoad, true, false) == CustodyOutcome.Reroute, W, "a load ends the lunch");
            s_Check(SkiCustodyRules.Decide(D, CustodyEvent.CitizenGone, true, false) == CustodyOutcome.Drop, W, "citizen gone");
            s_Check(SkiCustodyRules.Decide(D, CustodyEvent.ModlessLoad, true, false) == CustodyOutcome.EngineLimit, W, "modless load");
            foreach (CustodyEvent e in new[] { CustodyEvent.PowerCut, CustodyEvent.CloseLift, CustodyEvent.ClosingTime, CustodyEvent.LodgeRemoved,
                                               CustodyEvent.TrailEdit, CustodyEvent.ForeignCart })
                s_Check(SkiCustodyRules.Decide(D, e, true, false) == CustodyOutcome.Untouched, W, e + ": the lunch goes on");
        }

        /// <summary>CR-13: a guest of the Ski Bus waits at the stop when the coach goes, and walks home when the stop goes.</summary>
        private static void Cr13Bus()
        {
            const string W = "custody/CR-13";
            const CustodyState B = CustodyState.Bus;
            s_Check(SkiCustodyRules.Decide(B, CustodyEvent.CarrierDeleted, true, false) == CustodyOutcome.Hold, W, "coach gone: he waits at the stop again");
            s_Check(SkiCustodyRules.Decide(B, CustodyEvent.CarrierDeleted, false, false) == CustodyOutcome.Release &&
                    SkiCustodyRules.Decide(B, CustodyEvent.CarrierDeleted, true, true) == CustodyOutcome.Release, W, "coach and stop gone, or Delete all: home");
            s_Check(SkiCustodyRules.Decide(B, CustodyEvent.HostRemoved, false, false) == CustodyOutcome.Release, W, "stop gone: home");
            s_Check(SkiCustodyRules.Decide(B, CustodyEvent.LiftRemoved, true, false) == CustodyOutcome.Untouched, W, "a lift bulldozed alone");
            s_Check(SkiCustodyRules.StateOfKind(SkiCustodyRules.KindHoldingAnchor) == CustodyState.Holding, W, "a load reads him from the host of his holding anchor, not from its kind");
        }

        /// <summary>CR-11 (r8 perf): the bound-pruned release pick, base ladder and lane filter give exactly the brute-force answers. The
        /// game picked over ~1,000 base-ring lanes with one curve walk each (~7 ms per release on Corwen); LowerBoundXZ now skips a lane
        /// that cannot win. Random straight and curved lanes, random points: same spot, same point (bitwise), same ring and lane list;
        /// the bound never exceeds the curve distance.</summary>
        private static void Cr11BoundPruning()
        {
            const string W = "custody/CR-11";
            var rng = new System.Random(20261204);
            float R(float lo, float hi) => lo + (float)rng.NextDouble() * (hi - lo);
            float Dist(SkiCustodyRules.WalkLane l, float3 p) => math.distance(SkiCustodyRules.NearestOnCubic(l.A, l.B, l.C, l.D, p, out _).xz, p.xz);
            // the pre-r8 pick, verbatim in effect: one curve walk per lane
            SkiCustodyRules.ReleaseSpot Brute(float3 c, System.Collections.Generic.List<SkiCustodyRules.WalkLane> lanes,
                                              System.Collections.Generic.List<SkiCustodyRules.WalkLane> bases, out float3 point)
            {
                float bs = float.MaxValue, bn = float.MaxValue;
                float3 sp = c, np = c;
                foreach (var l in lanes)
                {
                    float3 q = SkiCustodyRules.NearestOnCubic(l.A, l.B, l.C, l.D, c, out _);
                    float d = math.distance(q.xz, c.xz);
                    if (l.Station) { if (d < bs) { bs = d; sp = q; } }
                    else if (d <= SkiCustodyRules.NearLaneRangeM && d < bn) { bn = d; np = q; }
                }
                if (bs < float.MaxValue) { point = sp; return SkiCustodyRules.ReleaseSpot.StationLane; }
                if (bn < float.MaxValue) { point = np; return SkiCustodyRules.ReleaseSpot.NearLane; }
                if (bases.Count > 0)
                {
                    float best = float.MaxValue; point = c;
                    foreach (var l in bases)
                    {
                        float3 q = SkiCustodyRules.NearestOnCubic(l.A, l.B, l.C, l.D, c, out _);
                        float d = math.distance(q.xz, c.xz);
                        if (d < best) { best = d; point = q; }
                    }
                    return SkiCustodyRules.ReleaseSpot.BaseLane;
                }
                point = c;
                return SkiCustodyRules.ReleaseSpot.Composed;
            }
            SkiCustodyRules.WalkLane Lane(float span, bool station)
            {
                var a = new float3(R(-span, span), R(0f, 50f), R(-span, span));
                float len = R(2f, 120f), dir = R(0f, 6.2832f), bend = R(-0.6f, 0.6f);
                var d = a + new float3(len * math.cos(dir), R(-5f, 5f), len * math.sin(dir));
                var side = new float3(-(d.z - a.z), 0f, d.x - a.x) * bend;
                return new SkiCustodyRules.WalkLane(a, math.lerp(a, d, 1f / 3f) + side, math.lerp(a, d, 2f / 3f) + side, d, station);
            }
            int picks = 0, pickBad = 0, ladders = 0, ladderBad = 0, bounds = 0, boundBad = 0;
            for (int trial = 0; trial < 400; trial++)
            {
                float span = trial % 4 == 0 ? 1800f : trial % 4 == 1 ? 400f : 150f;
                var lanes = new System.Collections.Generic.List<SkiCustodyRules.WalkLane>();
                var bases = new System.Collections.Generic.List<SkiCustodyRules.WalkLane>();
                int nl = rng.Next(0, 30), nb = rng.Next(0, 400);
                for (int i = 0; i < nl; i++) lanes.Add(Lane(span, rng.Next(0, 6) == 0));
                for (int i = 0; i < nb; i++) bases.Add(Lane(span, true));
                if (trial % 10 == 0 && nb > 1) bases.Add(bases[0]);   // an exact tie: the earlier lane keeps it
                var c = new float3(R(-span, span), R(0f, 50f), R(-span, span));
                SkiCustodyRules.ReleaseSpot a = SkiCustodyRules.PickReleaseSpot(c, lanes, bases, out float3 pa);
                SkiCustodyRules.ReleaseSpot b = Brute(c, lanes, bases, out float3 pb);
                picks++;
                if (a != b || !pa.Equals(pb)) pickBad++;
                // the ladder against its brute form
                var wide = new System.Collections.Generic.List<SkiCustodyRules.WalkLane>();
                int ring = SkiCustodyRules.WidenToWalkLanes(c, bases, wide);
                var want = new System.Collections.Generic.List<SkiCustodyRules.WalkLane>();
                int wantRing = -1;
                for (int r = 0; r < SkiCustodyRules.BaseLaneRangesM.Length && wantRing < 0; r++)
                {
                    foreach (var l in bases) if (Dist(l, c) <= SkiCustodyRules.BaseLaneRangesM[r]) want.Add(l);
                    if (want.Count > 0) wantRing = r;
                }
                ladders++;
                bool same = ring == wantRing && wide.Count == want.Count;
                for (int i = 0; same && i < want.Count; i++) same = wide[i].A.Equals(want[i].A) && wide[i].D.Equals(want[i].D);
                if (!same) ladderBad++;
                foreach (var l in bases)
                {
                    bounds++;
                    if (SkiCustodyRules.LowerBoundXZ(l, c) > Dist(l, c) + SkiCustodyRules.BoundSlackM) boundBad++;
                }
            }
            s_Check(pickBad == 0, W, "pick: " + pickBad + " of " + picks + " differ from the brute-force pick");
            s_Check(ladderBad == 0, W, "ladder: " + ladderBad + " of " + ladders + " differ from the brute-force ladder");
            s_Check(boundBad == 0 && bounds > 10000, W, "bound: " + boundBad + " of " + bounds + " lanes bound above the curve distance");
            // a lane exactly on the point has bound 0; a lane far off has a bound near its distance
            var on = new SkiCustodyRules.WalkLane(new float3(-5, 0, 0), new float3(-2, 0, 0), new float3(2, 0, 0), new float3(5, 0, 0), false);
            s_Check(SkiCustodyRules.LowerBoundXZ(on, new float3(0, 10, 0)) == 0f && math.abs(SkiCustodyRules.LowerBoundXZ(on, new float3(0, 0, 40)) - 40f) < 1e-4f,
                    W, "bound: 0 on the lane, 40 at 40 m");
        }
    }
}
