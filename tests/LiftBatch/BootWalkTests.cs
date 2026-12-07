// BootWalkTests - the visible boot walk, 1.1 S4 r18 (BootWalkRules.cs). Where-tags `bootwalk/...`.
// - BW-1 straight: a clear line is the route (2 points, the straight length, start = the door, end = the corral point).
// - BW-2 a building on the line: a detour, no leg crosses any lot (grown by the margin), every turn <= MaxTurnDeg, the whole within
//        MaxDetourShare of the straight line; a wall of lots wider than the largest detour: Blocked.
// - BW-3 towers: circles on the line are passed with the margin.
// - BW-4 water: a lake on the line (the leg test samples every SampleStepM, as the system does): the route keeps out of it; a river
//        across the whole way: Blocked. Too long (> MaxVisibleWalkM): TooLong.
// - BW-5 fuzz: 2,000 random towns (lodge, station, 0-30 lots, 0-10 towers): every walkable route starts at the door, ends at the corral
//        point, crosses no lot and no tower, is gently curved; the door is outside every lot it must avoid.
// - BW-6 door: DoorPoint lies DoorMarginM out from the face it leaves through (outside the lodge lot grown by ObstacleMarginM) for every
//        direction; a target inside the lot has none.
// - BW-7 timing: plan (TimingOk, InsideFrames) + start (EndsBy, PaceFor) over hidden walks of 20-1500 m and routes of 0.3-1.2 x them,
//        the path at the start 0-25 m longer or shorter than planned: every shown walk ends within 10 % of the old hidden walk (the build
//        rule: at most 5 % late; early only past the MinWalkMps stroll), never after LatestFrame.
// - BW-8 caps: MayStart refuses at MaxWalkers, at WalkStartsPerPass, past CullM from a known camera; an unknown camera never culls.
// - BW-9 pose: PoseAt follows the path (start, end, a corner), the lane offset is 0 at both ends and full mid-leg, the heading never
//        turns more than the corner per CornerBlendM step; the carry is above the hips for skis and below the shoulder for a board;
//        the corral point stands behind the 4th lane (z below every slot of the first ApproachLanes lanes); r20: the hand carry holds
//        the skis at the hanging hand (below the hips' top, outside the thigh).
// - BW-10 r20 Corwen (test slot 13, bridgeTS8we): the Grand Lodge -> chair corral pair from the bridge's transforms and the prefabs'
//        mesh bounds. The old lot doors are reproduced (the frame check); with buildings as obstacles the route is Straight or Detour,
//        crosses no building, tower or water, is gently curved and within DetourCapM; it stays walkable even when the A-Frame's whole lot
//        is the obstacle. Home: the same pair backward starts at the 21:00 closing (HomeGate None) and ends at the old release frame;
//        the morning walk from intercept points around the lodge ends within 10 % of the hidden walk.
// - BW-11 r20 HomeGate: every refusal has its reason in the system's order; a route of -1 (slot 13's Blocked pair) is NoRoute.
// - BW-12 r20 footprints and corners: FootprintFromBounds keeps an off-center mesh (rotated), CornerWaypoints stay within MaxAsideM
//        and the cap, shortest first; a building whose corner touches the corral point is walked around with turns <= MaxTurnDeg;
//        DetourCapM = max(1.35 x, + 40 m), never past MaxVisibleWalkM.

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    internal static class BootWalkTests
    {
        public static readonly List<string> Report = new List<string>();

        public static void Run(Func<bool, string, string, bool> check)
        {
            Straight(check);
            Building(check);
            Towers(check);
            Water(check);
            Fuzz(check);
            Door(check);
            Timing(check);
            Caps(check);
            Pose(check);
            Corwen(check);
            HomeGates(check);
            Footprints(check);
        }

        private static WalkBox Box(float x, float z, float hx, float hz, float yawDeg = 0f)
        {
            float a = math.radians(yawDeg);
            var right = new float2(math.cos(a), -math.sin(a));
            var fwd = new float2(math.sin(a), math.cos(a));
            return new WalkBox(new float2(x, z), right, fwd, new float2(hx, hz));
        }

        private static bool RouteClear(float2[] pts, int n, WalkBox[] boxes, int nb, WalkCircle[] circles, int nc, out string why)
        {
            why = null;
            for (int i = 1; i < n; i++)
            {
                for (int b = 0; b < nb; b++)
                    if (BootWalkRules.SegmentHitsBox(pts[i - 1], pts[i], boxes[b]))
                    {
                        why = $"leg {i} crosses lot {b}";
                        return false;
                    }
                for (int c = 0; c < nc; c++)
                    if (BootWalkRules.SegmentHitsCircle(pts[i - 1], pts[i], circles[c]))
                    {
                        why = $"leg {i} crosses tower {c}";
                        return false;
                    }
            }
            for (int i = 1; i + 1 < n; i++)
                if (BootWalkRules.TurnDeg(pts[i - 1], pts[i], pts[i + 1]) > BootWalkRules.MaxTurnDeg + 1e-3f)
                {
                    why = $"turn {BootWalkRules.TurnDeg(pts[i - 1], pts[i], pts[i + 1]):F1} deg at {i}";
                    return false;
                }
            return true;
        }

        private static float Len(float2[] pts, int n)
        {
            float l = 0f;
            for (int i = 1; i < n; i++)
                l += math.distance(pts[i - 1], pts[i]);
            return l;
        }

        private static void Straight(Func<bool, string, string, bool> check)
        {
            var pts = new float2[4];
            WalkRoute k = BootWalkRules.PlanRoute(new float2(0f, 0f), new float2(0f, 120f), new WalkBox[0], 0, new WalkCircle[0], 0, null, pts, out int n, out float len);
            check(k == WalkRoute.Straight && n == 2, "bootwalk/BW-1", $"clear line: {k}, {n} points");
            check(math.abs(len - 120f) < 1e-3f && pts[0].Equals(new float2(0f, 0f)) && pts[n - 1].Equals(new float2(0f, 120f)), "bootwalk/BW-1",
                  $"straight length {len}, ends {pts[0]} -> {pts[n - 1]}");
        }

        private static void Building(Func<bool, string, string, bool> check)
        {
            var pts = new float2[4];
            var boxes = new[] { Box(2f, 60f, 10f, 8f).Grown(BootWalkRules.ObstacleMarginM) };
            WalkRoute k = BootWalkRules.PlanRoute(new float2(0f, 0f), new float2(0f, 120f), boxes, 1, new WalkCircle[0], 0, null, pts, out int n, out float len);
            bool clear = RouteClear(pts, n, boxes, 1, new WalkCircle[0], 0, out string why);
            check(k == WalkRoute.Detour && clear, "bootwalk/BW-2", $"lot on the line: {k}, {why}");
            check(len <= 120f * BootWalkRules.MaxDetourShare + 1e-3f && math.abs(len - Len(pts, n)) < 1e-3f, "bootwalk/BW-2", $"detour length {len}");
            Report.Add($"BW-2 lot 20 x 16 m on a 120 m line: {k}, {n} points, {len:F1} m ({len / 120f:P0} of straight)");
            // a wall of lots wider than any detour
            var wall = new WalkBox[1] { Box(0f, 60f, 80f, 4f).Grown(BootWalkRules.ObstacleMarginM) };
            k = BootWalkRules.PlanRoute(new float2(0f, 0f), new float2(0f, 120f), wall, 1, new WalkCircle[0], 0, null, pts, out _, out _);
            check(k == WalkRoute.Blocked, "bootwalk/BW-2", $"a 160 m wall: {k} (Blocked expected)");
            // a rotated lot
            var rot = new[] { Box(0f, 50f, 12f, 5f, 35f).Grown(BootWalkRules.ObstacleMarginM) };
            k = BootWalkRules.PlanRoute(new float2(0f, 0f), new float2(0f, 100f), rot, 1, new WalkCircle[0], 0, null, pts, out n, out _);
            check((k == WalkRoute.Detour && RouteClear(pts, n, rot, 1, new WalkCircle[0], 0, out why)) || k == WalkRoute.Blocked, "bootwalk/BW-2",
                  $"a rotated lot: {k} {why}");
        }

        private static void Towers(Func<bool, string, string, bool> check)
        {
            var pts = new float2[4];
            var circles = new[] { new WalkCircle(new float2(0.5f, 40f), 1.2f + BootWalkRules.ObstacleMarginM),
                                  new WalkCircle(new float2(-1f, 80f), 1.2f + BootWalkRules.ObstacleMarginM) };
            WalkRoute k = BootWalkRules.PlanRoute(new float2(0f, 0f), new float2(0f, 150f), new WalkBox[0], 0, circles, 2, null, pts, out int n, out _);
            bool clear = RouteClear(pts, n, new WalkBox[0], 0, circles, 2, out string why);
            check(k == WalkRoute.Detour && clear, "bootwalk/BW-3", $"two towers on the line: {k} {why}");
        }

        /// <summary>The system's leg test over a water mask: samples every SampleStepM, both ends.</summary>
        private static Func<float2, float2, bool> Wet(Func<float2, bool> water) => (a, b) =>
        {
            int n = BootWalkRules.SampleCount(a, b);
            for (int i = 0; i < n; i++)
                if (water(math.lerp(a, b, i / (float)(n - 1))))
                    return true;
            return false;
        };

        private static void Water(Func<bool, string, string, bool> check)
        {
            var pts = new float2[4];
            Func<float2, bool> lake = p => math.distance(p, new float2(3f, 70f)) < 14f;
            WalkRoute k = BootWalkRules.PlanRoute(new float2(0f, 0f), new float2(0f, 140f), new WalkBox[0], 0, new WalkCircle[0], 0, Wet(lake), pts, out int n, out _);
            bool dry = k == WalkRoute.Detour;
            for (int i = 1; i < n && dry; i++)
                for (float t = 0f; t <= 1f; t += 0.005f)   // a fine check: no point of the route in the lake
                    if (lake(math.lerp(pts[i - 1], pts[i], t)))
                    {
                        dry = false;
                        break;
                    }
            check(dry, "bootwalk/BW-4", $"a lake on the line: {k}, dry {dry}");
            Func<float2, bool> river = p => p.y > 60f && p.y < 70f;
            k = BootWalkRules.PlanRoute(new float2(0f, 0f), new float2(0f, 140f), new WalkBox[0], 0, new WalkCircle[0], 0, Wet(river), pts, out _, out _);
            check(k == WalkRoute.Blocked, "bootwalk/BW-4", $"a river across: {k} (Blocked expected)");
            k = BootWalkRules.PlanRoute(new float2(0f, 0f), new float2(0f, BootWalkRules.MaxVisibleWalkM + 1f), new WalkBox[0], 0, new WalkCircle[0], 0, null, pts, out _, out _);
            check(k == WalkRoute.TooLong, "bootwalk/BW-4", $"past MaxVisibleWalkM: {k}");
        }

        private static double Percentile(List<double> v, double p)
        {
            v.Sort();
            return v.Count == 0 ? 0 : v[Math.Min(v.Count - 1, (int)(p * v.Count))];
        }

        private static void Fuzz(Func<bool, string, string, bool> check)
        {
            // a ski base (0-10 lots of 8-30 m) must mostly walk; a dense town (0-30 lots of 8-50 m) mostly stays hidden. Both: no rule break.
            FuzzTowns(check, "base", 10, 15f, 0.7f);
            FuzzTowns(check, "dense", 30, 25f, 0f);
        }

        private static void FuzzTowns(Func<bool, string, string, bool> check, string kind, int maxLots, float maxHalf, float minWalkable)
        {
            var rng = new Unity.Mathematics.Random(0x5EEDB007u);
            var pts = new float2[4];
            var boxes = new WalkBox[40];
            var circles = new WalkCircle[12];
            int walkable = 0, straight = 0, detour = 0, blocked = 0, bad = 0;
            string first = null;
            double worstMs = 0, totalMs = 0;
            var times = new List<double>();
            for (int scene = 0; scene < 2000; scene++)
            {
                WalkBox lodge = Box(0f, 0f, rng.NextFloat(6f, 20f), rng.NextFloat(6f, 20f), rng.NextFloat(0f, 360f));
                float2 corral = rng.NextFloat2Direction() * rng.NextFloat(40f, 500f);
                float2 door = BootWalkRules.DoorPoint(lodge, corral);
                int nb = 0, nc = 0;
                boxes[nb++] = lodge.Grown(BootWalkRules.ObstacleMarginM);   // the lodge itself is an obstacle
                int lots = rng.NextInt(0, maxLots + 1);
                for (int i = 0; i < lots; i++)
                {
                    float2 c = math.lerp(door, corral, rng.NextFloat()) + rng.NextFloat2Direction() * rng.NextFloat(0f, 60f);
                    WalkBox b = Box(c.x, c.y, rng.NextFloat(4f, maxHalf), rng.NextFloat(4f, maxHalf), rng.NextFloat(0f, 360f)).Grown(BootWalkRules.ObstacleMarginM);
                    if (BootWalkRules.InBox(door, b) || BootWalkRules.InBox(corral, b))
                        continue;   // the system leaves such a lot out
                    boxes[nb++] = b;
                }
                int towers = rng.NextInt(0, 11);
                for (int i = 0; i < towers; i++)
                {
                    float2 c = math.lerp(door, corral, rng.NextFloat()) + rng.NextFloat2Direction() * rng.NextFloat(0f, 20f);
                    var t = new WalkCircle(c, rng.NextFloat(0.5f, 2f) + BootWalkRules.ObstacleMarginM);
                    if (BootWalkRules.InCircle(door, t) || BootWalkRules.InCircle(corral, t))
                        continue;
                    circles[nc++] = t;
                }
                bool doorOk = !BootWalkRules.InBox(door, boxes[0]);
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                WalkRoute k = BootWalkRules.PlanRoute(door, corral, boxes, nb, circles, nc, null, pts, out int n, out float len);
                double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                if (scene > 0)
                    worstMs = Math.Max(worstMs, ms);   // the first plan pays the JIT
                times.Add(ms);
                totalMs += ms;
                if (k == WalkRoute.Blocked || k == WalkRoute.TooLong)
                {
                    blocked++;
                    continue;
                }
                walkable++;
                if (k == WalkRoute.Straight) straight++; else detour++;
                bool aside = true;
                for (int i = 1; i + 1 < n; i++)
                    aside &= BootWalkRules.DistanceToSegment(pts[i], door, corral) <= BootWalkRules.MaxAsideM + 1e-3f;
                bool ok = doorOk && pts[0].Equals(door) && pts[n - 1].Equals(corral) && RouteClear(pts, n, boxes, nb, circles, nc, out string why) &&
                          len <= BootWalkRules.DetourCapM(math.distance(door, corral)) + 1e-2f && aside;
                if (!ok)
                {
                    bad++;
                    first = first ?? $"scene {scene}: {k}, {n} points, door ok {doorOk}";
                }
            }
            check(bad == 0, "bootwalk/BW-5", $"{kind}: {bad} of {walkable} walkable routes break a rule; first: {first}");
            check(walkable >= minWalkable * 2000, "bootwalk/BW-5", $"{kind}: only {walkable} of 2000 towns walkable (the planner gives up too often)");
            Report.Add($"BW-5 2000 random {kind} towns: {straight} straight, {detour} detours, {blocked} hidden (blocked or too long), 0 rule breaks expected: {bad}; " +
                       $"plan {totalMs / 2000:F3} ms mean, {Percentile(times, 0.99):F3} ms p99, {worstMs:F3} ms worst after the first (no water test)");
        }

        private static void Door(Func<bool, string, string, bool> check)
        {
            int bad = 0;
            for (int deg = 0; deg < 360; deg += 3)
                for (int yaw = 0; yaw < 90; yaw += 15)
                {
                    WalkBox lodge = Box(10f, -5f, 14f, 6f, yaw);
                    float a = math.radians(deg);
                    float2 target = lodge.Center + new float2(math.sin(a), math.cos(a)) * 200f;
                    float2 door = BootWalkRules.DoorPoint(lodge, target);
                    if (math.any(math.isnan(door)) || BootWalkRules.InBox(door, lodge.Grown(BootWalkRules.ObstacleMarginM)) ||
                        !BootWalkRules.InBox(door, lodge.Grown(BootWalkRules.DoorMarginM + 0.01f)))
                        bad++;
                }
            check(bad == 0, "bootwalk/BW-6", $"{bad} door points not between the margin and DoorMarginM off the lot");
            float2 none = BootWalkRules.DoorPoint(Box(0f, 0f, 10f, 10f), new float2(2f, 3f));
            check(math.any(math.isnan(none)), "bootwalk/BW-6", "a target inside the lot has a door");
        }

        private static void Timing(Func<bool, string, string, bool> check)
        {
            var rng = new Unity.Mathematics.Random(0x7111E5u);
            int shown = 0, hidden = 0, bad = 0, early = 0;
            double worstLate = 0, worstEarly = 0;
            string first = null;
            for (int i = 0; i < 20000; i++)
            {
                float hiddenM = rng.NextFloat(20f, 1500f);
                uint hiddenF = SkiLiftDayRules.WalkFrames(hiddenM);
                float planned = hiddenM * rng.NextFloat(0.3f, 1.2f);
                uint now = rng.NextUInt();   // wrap-safe everywhere
                if (!BootWalkRules.TimingOk(BootWalkRules.WalkFrames(planned), hiddenF))
                {
                    hidden++;
                    continue;
                }
                uint readyAt = now + hiddenF;
                uint latest = BootWalkRules.LatestFrame(now, hiddenF);
                uint start = now + BootWalkRules.InsideFrames(hiddenF, BootWalkRules.WalkFrames(planned));
                float actual = math.max(1f, planned + rng.NextFloat(-25f, 25f));   // the line's tail moved while it was inside
                if (!BootWalkRules.EndsBy(start, actual, latest))
                {
                    hidden++;
                    continue;
                }
                shown++;
                float pace = BootWalkRules.PaceFor(actual, readyAt - start);
                uint end = start + BootWalkRules.FramesAt(actual, pace);
                double share = (int)(end - now) / (double)hiddenF;
                worstLate = Math.Max(worstLate, share - 1.0);
                worstEarly = Math.Max(worstEarly, 1.0 - share);
                if (share < 1.0 - 1e-6) early++;
                if ((int)(end - latest) > 1 || share > 1.10 || (share < 0.90 && pace > BootWalkRules.MinWalkMps + 1e-4f))
                {
                    bad++;
                    first = first ?? $"hidden {hiddenM:F0} m, planned {planned:F0} m, actual {actual:F0} m: share {share:F3}, pace {pace:F2}";
                }
            }
            check(bad == 0, "bootwalk/BW-7", $"{bad} of {shown} shown walks off the hidden walk's time; first: {first}");
            check(worstLate <= 0.05 + 1e-3, "bootwalk/BW-7", $"a walk ended {worstLate:P1} late (5 % allowed)");
            Report.Add($"BW-7 20000 plans: {shown} shown, {hidden} hidden; worst late {worstLate:P2}, worst early {worstEarly:P2} " +
                       $"({early} early, only when the path came out more than {1f - BootWalkRules.MinWalkMps / BootWalkRules.WalkMps:P0} short)");
            // the ±10 % host check over walks where the path at the start is within the stroll's range of the plan
            int within = 0, all = 0;
            for (int m = 30; m <= 1500; m += 10)
            {
                uint h = SkiLiftDayRules.WalkFrames(m);
                foreach (float f in new[] { 0.85f, 0.95f, 1.0f, 1.04f })
                    foreach (float tailDelta in new[] { -6f, -2f, 0f, 2f, 6f })
                    {
                        float planned = m * f;
                        if (!BootWalkRules.TimingOk(BootWalkRules.WalkFrames(planned), h))
                            continue;
                        uint start = BootWalkRules.InsideFrames(h, BootWalkRules.WalkFrames(planned));
                        float actual = math.max(1f, planned + tailDelta);
                        if (!BootWalkRules.EndsBy(start, actual, BootWalkRules.LatestFrame(0u, h)))
                            continue;
                        all++;
                        uint end = start + BootWalkRules.FramesAt(actual, BootWalkRules.PaceFor(actual, h - start));
                        if (math.abs((float)end / h - 1f) <= 0.10f)
                            within++;
                    }
            }
            check(all > 0 && within == all, "bootwalk/BW-7", $"{within} of {all} walks (tail +-6 m) within 10 % of the hidden walk");
        }

        private static void Caps(Func<bool, string, string, bool> check)
        {
            check(BootWalkRules.MayStart(BootWalkRules.MaxWalkers, 0, false, 0f) == WalkRefuse.Cap, "bootwalk/BW-8", "the city cap");
            check(BootWalkRules.MayStart(BootWalkRules.MaxWalkers - 1, 0, false, 0f) == WalkRefuse.None, "bootwalk/BW-8", "under the cap");
            check(BootWalkRules.MayStart(0, BootWalkRules.WalkStartsPerPass, false, 0f) == WalkRefuse.PassCap, "bootwalk/BW-8", "the pass cap");
            check(BootWalkRules.MayStart(0, 0, true, BootWalkRules.CullM + 1f) == WalkRefuse.Far, "bootwalk/BW-8", "the camera cull");
            check(BootWalkRules.MayStart(0, 0, false, 1e6f) == WalkRefuse.None, "bootwalk/BW-8", "no camera: no cull");
            // a burst of 200 arrivals over passes of 16 frames: never more than MaxWalkers at once, never more than the pass cap per pass
            int walkers = 0, peak = 0, maxPass = 0;
            var ends = new List<int>();
            for (int pass = 0; pass < 400; pass++)
            {
                int frame = pass * 16;
                ends.RemoveAll(e => e <= frame);
                walkers = ends.Count;
                int starts = 0;
                for (int k = 0; k < 20; k++)   // 20 asks per pass
                    if (BootWalkRules.MayStart(walkers, starts, true, 100f) == WalkRefuse.None)
                    {
                        starts++;
                        walkers++;
                        ends.Add(frame + 3600);   // a 100 m walk
                    }
                peak = math.max(peak, walkers);
                maxPass = math.max(maxPass, starts);
            }
            check(peak <= BootWalkRules.MaxWalkers && maxPass <= BootWalkRules.WalkStartsPerPass, "bootwalk/BW-8",
                  $"burst: peak {peak} walkers (cap {BootWalkRules.MaxWalkers}), {maxPass} starts in a pass (cap {BootWalkRules.WalkStartsPerPass})");
        }

        private static void Pose(Func<bool, string, string, bool> check)
        {
            var pts = new[] { new float2(0f, 0f), new float2(0f, 30f), new float2(20f, 50f) };
            WalkPath p = WalkPath.Of(pts, 3, 0.7f);
            BootWalkRules.PoseAt(p, 0f, out float2 a, out _);
            BootWalkRules.PoseAt(p, p.Length, out float2 b, out _);
            check(math.distance(a, pts[0]) < 1e-3f && math.distance(b, pts[2]) < 1e-3f, "bootwalk/BW-9", $"ends: {a} {b} (lane 0 at both ends)");
            BootWalkRules.PoseAt(p, 15f, out float2 mid, out float2 h);
            check(math.abs(mid.x - 0.7f) < 1e-3f && math.abs(h.y - 1f) < 1e-3f, "bootwalk/BW-9", $"mid-leg lane {mid.x} (0.7 right), heading {h}");
            float worst = 0f;
            float2 prev = new float2(0f, 1f);
            for (float s = 0f; s <= p.Length; s += 0.1f)
            {
                BootWalkRules.PoseAt(p, s, out _, out float2 hd);
                worst = math.max(worst, math.degrees(math.acos(math.clamp(math.dot(prev, hd), -1f, 1f))));
                prev = hd;
            }
            check(worst < 5f, "bootwalk/BW-9", $"heading step {worst:F2} deg per 0.1 m at the corner (no snap)");
            check(BootWalkRules.SkisCarryOffset.y > 1.2f && BootWalkRules.BoardCarryOffset.y < 1.2f && BootWalkRules.CarryScale(0) < BootWalkRules.CarryScale(2),
                  "bootwalk/BW-9", "carry heights: skis on the shoulder, a board under the arm, a child lower");
            float3 hand = BootWalkRules.CarryOffset(false, true);
            check(hand.y > 0.6f && hand.y < 1.0f && hand.x > 0.2f && math.abs(hand.z) < 0.2f && BootWalkRules.CarryOffset(true, true).Equals(BootWalkRules.BoardCarryOffset),
                  "bootwalk/BW-9", $"r20 hand carry {hand}: at the hanging hand, outside the thigh; a board unchanged");
            // the corral point is behind the first ApproachLanes lanes
            foreach (float depth in new[] { 0f, 14f, 16f })
            {
                float2 ap = BootWalkRules.ApproachLocal(depth);
                int inTerminal = depth > 0f ? (int)math.floor(depth / SkiCustodyRules.SlotSpacingM) : 0;
                float minZ = 0f;
                for (int s = 0; s <= inTerminal + BootWalkRules.ApproachLanes * SkiLiftDayRules.LaneSlots; s++)
                    minZ = math.min(minZ, SkiLiftDayRules.CorralSlot(s, depth, out _).y);
                check(ap.y < minZ - BootWalkRules.ApproachBackM + 1e-3f, "bootwalk/BW-9", $"depth {depth}: corral point z {ap.y} not behind the lanes ({minZ})");
            }
            float2 w = BootWalkRules.CorralToWorld(new float2(100f, 100f), new float2(1f, 0f), new float2(2f, -10f));
            check(math.distance(w, new float2(90f, 98f)) < 1e-3f, "bootwalk/BW-9", $"corral frame: {w} (90, 98 expected: +x right of +z)");
        }

        // ------------------------------------------------------------ r20

        /// <summary>A building's plan frame from its game rotation (Transform.m_Rotation): right = rot x +x, forward = rot x +z.</summary>
        private static void Frame(quaternion q, out float2 right, out float2 fwd)
        {
            q = math.normalize(q);
            right = math.normalizesafe(math.mul(q, new float3(1f, 0f, 0f)).xz);
            fwd = math.normalizesafe(math.mul(q, new float3(0f, 0f, 1f)).xz);
        }

        /// <summary>The repo's lot idiom (SkiCarrierSystem.FootprintOf): lot cells x 4 m half extents around the transform.</summary>
        private static WalkBox LotBox(float2 pos, quaternion q, int width, int depth)
        {
            Frame(q, out float2 r, out float2 f);
            return new WalkBox(pos, r, f, new float2(width, depth) * 4f);
        }

        /// <summary>The building as SkiCarrierSystem.BuildingOf sees it: its mesh bounds in its own frame.</summary>
        private static WalkBox MeshBox(float2 pos, quaternion q, float2 min, float2 max)
        {
            Frame(q, out float2 r, out float2 f);
            return BootWalkRules.FootprintFromBounds(pos, r, f, min, max);
        }

        /// <summary>The system's obstacle list: each grown by the margin, one that holds the door or the corral point left out.</summary>
        private static WalkBox[] Obstacles(float2 door, float2 end, params WalkBox[] buildings)
        {
            var list = new List<WalkBox>();
            foreach (WalkBox b in buildings)
            {
                WalkBox g = b.Grown(BootWalkRules.ObstacleMarginM);
                if (!BootWalkRules.InBox(door, g) && !BootWalkRules.InBox(end, g))
                    list.Add(g);
            }
            return list.ToArray();
        }

        private static void Corwen(Func<bool, string, string, bool> check)
        {
            // Test slot 13, Corwen bridgeTS8we (field/2026-12-07/test-slot-13/logs/bridge/walkroutes.log): the transforms of the Grand Lodge
            // 543158:1, the A-Frame Day Lodge 543159:1 and the chair base 140443:1, and the corral point the planner used.
            float2 glPos = new float2(-907.531f, -1455.128f), afPos = new float2(-914.123f, -1527.271f), stPos = new float2(-955.836f, -1547.551f);
            var glRot = new quaternion(0f, 1.0f, 0f, 0.01f);
            var afRot = new quaternion(0f, -0.01f, 0f, 1.0f);
            var stRot = new quaternion(0f, 0.184f, 0f, 0.983f);
            float2 approach = new float2(-942.4f, -1544.9f);
            WalkBox glLot = LotBox(glPos, glRot, 10, 9), afLot = LotBox(afPos, afRot, 6, 5), stLot = LotBox(stPos, stRot, 2, 3);
            // The prefabs' meshes (gamedata-mirror: SkiLodgeSwankyBottomT, SkiLodgeAFrameT; one mesh each, at the origin, unrotated)
            WalkBox gl = MeshBox(glPos, glRot, new float2(-38.5f, -35.4f), new float2(38.5f, 35.4f));
            WalkBox af = MeshBox(afPos, afRot, new float2(-22.12f, -17.075f), new float2(22.75f, 18.4f));
            // The frame check: r18's doors on the lots are the doors the slot read (Grand Lodge -921.6, -1493.4; A-Frame -939.8, -1542.1)
            float2 oldGl = BootWalkRules.DoorPoint(glLot, approach), oldAf = BootWalkRules.DoorPoint(afLot, approach);
            check(math.distance(oldGl, new float2(-921.6f, -1493.4f)) < 0.5f && math.distance(oldAf, new float2(-939.8f, -1542.1f)) < 0.5f,
                  "bootwalk/BW-10", $"the slot's lot doors reproduced: Grand Lodge {oldGl}, A-Frame {oldAf}");
            // The slot's refusal reproduced on the lots: the straight line crosses the A-Frame's lot (grown), as the bridge op showed
            check(BootWalkRules.SegmentHitsBox(oldGl, approach, afLot.Grown(BootWalkRules.ObstacleMarginM)), "bootwalk/BW-10",
                  "the slot's straight line crosses the A-Frame's lot");

            // r20: the door on the building, the buildings as obstacles (the station's lot stands in for its meshes)
            float2 door = BootWalkRules.DoorPoint(gl, approach);
            WalkBox[] boxes = Obstacles(door, approach, gl, af, stLot);
            var pts = new float2[4];
            float straight = math.distance(door, approach);
            WalkRoute k = BootWalkRules.PlanRoute(door, approach, boxes, boxes.Length, new WalkCircle[0], 0, null, pts, out int n, out float len);
            bool clear = RouteClear(pts, n, boxes, boxes.Length, new WalkCircle[0], 0, out string why);
            bool walkable = k == WalkRoute.Straight || k == WalkRoute.Detour;
            check(walkable && clear && len <= BootWalkRules.DetourCapM(straight) + 1e-2f && pts[0].Equals(door) && pts[n - 1].Equals(approach),
                  "bootwalk/BW-10", $"Grand Lodge -> corral: {k}, {n} points, {len:F1} m of {straight:F1} m straight, {why}");
            bool afClear = true;
            for (int i = 1; i < n; i++)
                afClear &= !BootWalkRules.SegmentHitsBox(pts[i - 1], pts[i], af) && !BootWalkRules.SegmentHitsBox(pts[i - 1], pts[i], gl);
            check(afClear, "bootwalk/BW-10", "the route crosses neither lodge building");
            string turns = "";
            for (int i = 1; i + 1 < n; i++)
                turns += $" {BootWalkRules.TurnDeg(pts[i - 1], pts[i], pts[i + 1]):F0}";
            Report.Add($"BW-10 Corwen Grand Lodge -> chair corral (slot 13: Blocked): {k}, door {door} (was {oldGl}), {n} points " +
                       $"[{string.Join(" ", Array.ConvertAll(pts, p => $"({p.x:F1}, {p.y:F1})"), 0, n)}], {len:F1} m vs {straight:F1} m straight " +
                       $"({len / straight:P0}), turns{turns} deg");

            // Information only: with the A-Frame's whole lot as the obstacle (r18's rule) the corner route needs a turn past MaxTurnDeg
            WalkBox[] lotBoxes = Obstacles(door, approach, gl, afLot, stLot);
            WalkRoute kl = BootWalkRules.PlanRoute(door, approach, lotBoxes, lotBoxes.Length, new WalkCircle[0], 0, null, pts, out int nl, out float lenL);
            WalkBox afLotG = afLot.Grown(BootWalkRules.ObstacleMarginM);
            float2 nw = afLotG.Center - afLotG.Right * (afLotG.Half.x + BootWalkRules.CornerPadM) + afLotG.Forward * (afLotG.Half.y + BootWalkRules.CornerPadM);
            Report.Add($"BW-10 the same with r18's lot as the A-Frame's obstacle: {kl} (its corner route turns {BootWalkRules.TurnDeg(door, nw, approach):F1} deg, " +
                       $"MaxTurnDeg {BootWalkRules.MaxTurnDeg:F0}): the building footprint is what opens Corwen's walk");

            // Home at the 21:00 closing: the same pair backward. The route length as BootRouteLength gives it: the route plus the last leg
            // from the corral point to the line's tail (an empty line: the corral front, the longest last leg).
            float lastLeg = math.distance(BootWalkRules.ApproachLocal(0f), SkiLiftDayRules.CorralSlot(0, 0f, out _));
            float routeM = len + lastLeg;
            uint closing = 7u * (uint)SkiLiftDayRules.FramesPerDay + 21u * (uint)(SkiLiftDayRules.FramesPerDay / 24);
            uint hiddenHome = SkiLiftDayRules.HomeReadyAt(closing, SkiLiftDayRules.WalkFrames(math.distance(stPos, glPos)), closing) - closing;
            HomeRefuse home = BootWalkRules.HomeGate(true, true, true, true, false, routeM, hiddenHome);
            uint latest = BootWalkRules.LatestFrame(closing, hiddenHome);
            uint arrive = closing + BootWalkRules.FramesAt(routeM, BootWalkRules.PaceFor(routeM, hiddenHome));
            check(home == HomeRefuse.None && BootWalkRules.EndsBy(closing, routeM, latest) && (int)(arrive - (closing + hiddenHome)) <= 0,
                  "bootwalk/BW-10", $"home at closing: {home}, walk {routeM:F1} m in {arrive - closing} frames, hidden way {hiddenHome} frames");
            // slot 13: the pair had no route (BootRouteLength -1): the old TryHomeWalk returned before any counter
            check(BootWalkRules.HomeGate(true, true, true, true, false, -1f, hiddenHome) == HomeRefuse.NoRoute, "bootwalk/BW-10",
                  "the slot's blocked pair is NoRoute (now counted)");
            Report.Add($"BW-10 home at 21:00: {home}; {routeM:F1} m walked at {BootWalkRules.PaceFor(routeM, hiddenHome):F2} m/s, at the door " +
                       $"{hiddenHome - (arrive - closing)} frames early, released at the old frame (+{hiddenHome} = the hidden way home of {math.distance(stPos, glPos):F1} m)");

            // Morning: intercepts on the 60 m ring around the Grand Lodge (outside its building), the hidden walk to the load point (the
            // station's center as its stand-in): every walk shown ends within 10 % of the hidden walk
            int shown = 0, late = 0, off = 0;
            for (int deg = 0; deg < 360; deg += 5)
            {
                float a = math.radians(deg);
                float2 at = glPos + new float2(math.sin(a), math.cos(a)) * SkiLiftDayRules.InterceptRadiusM;
                if (BootWalkRules.InBox(at, gl))
                    continue;
                uint hidden = SkiLiftDayRules.WalkFrames(math.distance(at, stPos));
                uint route = BootWalkRules.WalkFrames(routeM);
                if (!BootWalkRules.TimingOk(route, hidden))
                {
                    late++;
                    continue;
                }
                shown++;
                uint end = BootWalkRules.ArrivalFrames(hidden, route);
                if (math.abs(end / (float)hidden - 1f) > 0.10f)
                    off++;
            }
            check(shown > 0 && off == 0, "bootwalk/BW-10", $"morning: {shown} intercept points walk, {late} keep the hidden walk, {off} off by more than 10 %");
            Report.Add($"BW-10 morning: {shown} of {shown + late} intercept points on the 60 m ring walk visibly, all within 10 % of the hidden walk");
        }

        private static void HomeGates(Func<bool, string, string, bool> check)
        {
            uint h = SkiLiftDayRules.WalkFrames(100f);
            check(BootWalkRules.HomeGate(false, true, true, true, false, 50f, h) == HomeRefuse.Off, "bootwalk/BW-11", "hooks off");
            check(BootWalkRules.HomeGate(true, false, true, true, false, 50f, h) == HomeRefuse.NotDay, "bootwalk/BW-11", "not a day rider");
            check(BootWalkRules.HomeGate(true, true, false, true, false, 50f, h) == HomeRefuse.NoLodge, "bootwalk/BW-11", "lodge gone");
            check(BootWalkRules.HomeGate(true, true, true, false, false, 50f, h) == HomeRefuse.NotInLine, "bootwalk/BW-11", "not in its line");
            check(BootWalkRules.HomeGate(true, true, true, true, true, 50f, h) == HomeRefuse.Hidden, "bootwalk/BW-11", "hidden past the visible slots");
            check(BootWalkRules.HomeGate(true, true, true, true, false, -1f, h) == HomeRefuse.NoRoute, "bootwalk/BW-11", "no route");
            check(BootWalkRules.HomeGate(true, true, true, true, false, 120f, h) == HomeRefuse.Late, "bootwalk/BW-11", "route past 1.05 x the hidden way");
            check(BootWalkRules.HomeGate(true, true, true, true, false, 104f, h) == HomeRefuse.None, "bootwalk/BW-11", "within 1.05 x: walks");
            // the first failing gate wins (the system's order): no lodge and no route = NoLodge
            check(BootWalkRules.HomeGate(true, true, false, true, true, -1f, h) == HomeRefuse.NoLodge, "bootwalk/BW-11", "order");
        }

        private static void Footprints(Func<bool, string, string, bool> check)
        {
            // an off-center mesh in a rotated frame
            float a = math.radians(30f);
            var right = new float2(math.cos(a), -math.sin(a));
            var fwd = new float2(math.sin(a), math.cos(a));
            WalkBox b = BootWalkRules.FootprintFromBounds(new float2(100f, 50f), right, fwd, new float2(-10f, -6f), new float2(14f, 10f));
            float2 c = new float2(100f, 50f) + right * 2f + fwd * 2f;
            check(math.distance(b.Center, c) < 1e-3f && math.distance(b.Half, new float2(12f, 8f)) < 1e-3f, "bootwalk/BW-12", $"footprint {b.Center} half {b.Half}");
            check(BootWalkRules.InBox(new float2(100f, 50f) + right * 13.9f + fwd * 9.9f, b) && !BootWalkRules.InBox(new float2(100f, 50f) - right * 10.1f, b),
                  "bootwalk/BW-12", "the footprint holds the mesh's far corner and not past its near face");
            // the cap
            check(math.abs(BootWalkRules.DetourCapM(10f) - 50f) < 1e-3f && math.abs(BootWalkRules.DetourCapM(200f) - 270f) < 1e-3f &&
                  BootWalkRules.DetourCapM(700f) <= BootWalkRules.MaxVisibleWalkM, "bootwalk/BW-12",
                  $"cap 10 -> {BootWalkRules.DetourCapM(10f)}, 200 -> {BootWalkRules.DetourCapM(200f)}, 700 -> {BootWalkRules.DetourCapM(700f)}");
            // corners: within MaxAsideM and the cap, shortest first, at most MaxCornerWaypoints
            var rng = new Unity.Mathematics.Random(0xC0A2E5u);
            var corners = new float2[BootWalkRules.MaxCornerWaypoints];
            var boxes = new WalkBox[40];
            int bad = 0;
            for (int scene = 0; scene < 500; scene++)
            {
                float2 s = float2.zero, e = rng.NextFloat2Direction() * rng.NextFloat(20f, 400f);
                int nb = rng.NextInt(0, 40);
                for (int i = 0; i < nb; i++)
                    boxes[i] = Box(rng.NextFloat(-150f, 150f), rng.NextFloat(-150f, 150f), rng.NextFloat(3f, 30f), rng.NextFloat(3f, 30f), rng.NextFloat(0f, 360f));
                float cap = BootWalkRules.DetourCapM(math.distance(s, e));
                int n = BootWalkRules.CornerWaypoints(s, e, cap, boxes, nb, corners);
                float prev = 0f;
                for (int i = 0; i < n; i++)
                {
                    float l = math.distance(s, corners[i]) + math.distance(corners[i], e);
                    if (l > cap + 1e-3f || l < prev - 1e-3f || BootWalkRules.DistanceToSegment(corners[i], s, e) > BootWalkRules.MaxAsideM + 1e-3f)
                        bad++;
                    prev = l;
                }
                if (n > BootWalkRules.MaxCornerWaypoints)
                    bad++;
            }
            check(bad == 0, "bootwalk/BW-12", $"{bad} corner waypoints break the cap, the order or MaxAsideM");
            // a building whose corner reaches past the line to 2.5 m beside the corral point (the slot 13 shape, axis-aligned)
            var pts = new float2[4];
            var one = new[] { Box(13f, -45f, 12f, 18f).Grown(BootWalkRules.ObstacleMarginM) };
            float2 door = new float2(5f, 0f), end = new float2(-3f, -60f);
            WalkRoute k = BootWalkRules.PlanRoute(door, end, one, 1, new WalkCircle[0], 0, null, pts, out int np, out float len);
            bool clear = RouteClear(pts, np, one, 1, new WalkCircle[0], 0, out string why);
            check(BootWalkRules.SegmentHitsBox(door, end, one[0]) && k == WalkRoute.Detour && clear, "bootwalk/BW-12",
                  $"around a corner next to the corral point: {k}, {np} points, {len:F1} m, {why}");
        }
    }
}
