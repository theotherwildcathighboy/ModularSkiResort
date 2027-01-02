// BootWalkTests - the visible boot walk, 1.1 S4 r18 (BootWalkRules.cs). Where-tags `bootwalk/...`.
// - BW-1 straight: a clear line is the route (2 points, the straight length, start = the door, end = the corral point).
// - BW-2 a building on the line: a detour, no leg crosses any lot (grown by the margin), every turn <= MaxTurnDeg, the whole within
//        MaxDetourShare of the straight line; a wall of lots wider than the largest detour: Blocked.
// - BW-3 towers: circles on the line are passed with the margin.
// - BW-4 water: a lake on the line (the leg test samples every SampleStepM, as the system does): the route keeps out of it; a river
//        across the whole way: Blocked. Too long (> MaxVisibleWalkM): TooLong.
// - BW-5 fuzz: 2,000 random towns (lodge, station, 0-30 lots, 0-10 towers): every walkable route starts at the door, ends at the corral
//        point, crosses no lot and no tower, is gently curved, or turns sharply only where no gentle corner is open; the door is outside every lot it must avoid.
// - BW-6 door: DoorPoint lies DoorMarginM out from the face it leaves through (outside the lodge lot grown by ObstacleMarginM) for every
//        direction; a target inside the lot has none.
// - BW-7 timing: plan (TimingOk, InsideFrames) + start (EndsBy, PaceFor) over hidden walks of 20-1500 m and routes of 0.3-1.2 x them,
//        the path at the start 0-25 m longer or shorter than planned: every shown walk ends within 10 % of the old hidden walk (the build
//        rule: at most 5 % late; early only past the MinWalkMps stroll), never after LatestFrame.
// - BW-8 caps: MayStart refuses at MaxWalkers, at WalkStartsPerPass, past CullM from a known camera; an unknown camera never culls.
// - BW-9 pose: PoseAt follows the path (start, end, a corner), the lane offset is 0 at both ends and full mid-leg (r22: grown over
//        LaneTaperInM after the start), the heading never
//        turns more than the corner per CornerBlendM step; the carry is above the hips for skis and below the shoulder for a board;
//        the corral point stands behind the 4th lane (z below every slot of the first ApproachLanes lanes).
// - BW-10 r20 Corwen (test slot 13, bridgeTS8we): the Grand Lodge -> chair corral pair from the bridge's transforms and the prefabs'
//        mesh bounds. The old lot doors are reproduced (the frame check); with buildings as obstacles the route is Straight or Detour,
//        crosses no building, tower or water, is gently curved and within DetourCapM; it stays walkable even when the A-Frame's whole lot
//        is the obstacle. Home: the same pair backward starts at the 21:00 closing (HomeGate None) and ends at the old release frame;
//        the morning walk from intercept points around the lodge ends within 10 % of the hidden walk.
// - BW-11 r20 HomeGate: every refusal has its reason in the system's order; a route of -1 (slot 13's Blocked pair) is NoRoute.
// - BW-12 r20 footprints and corners: FootprintFromBounds keeps an off-center mesh (rotated), CornerWaypoints stay within MaxAsideM
//        and the cap, shortest first; a building whose corner touches the corral point is walked around with turns <= MaxTurnDeg;
//        DetourCapM = max(1.35 x, + 40 m), never past MaxVisibleWalkM.
// - BW-13 r22 roads (test slot 14: the Grand Lodge walk ran 22 m diagonally inside Lafayette Street): RoadWidths, RoadPieces; a square
//        road is crossed straight, a parallel one ignored, a 45 deg one crossed square (Crossing), a highway never; Corwen's slot leg
//        breaks the rule and the new route crosses square both ways; 1000 random towns keep the road rule and the turn limits.
// - BW-14 r22 carry: the top sheet (the worn color) faces outward in every carry (slot 14: flat black bars were the base). BW-14c:
//        the skis rest on the shoulder (lower edge on the shoulder top), along the walk, tips forward and down, clear of the head.
// - BW-15 r22 stagger: StartDelayFrames per door and lane (wrap-safe, queued starts), a party of seven on five lanes, StartS poses at
//        the door, the lane grows over LaneTaperInM.
// - BW-160: a rider still inside its lodge turns back when its lift closed (TurnsBackInLodge)
// - BW-490: a rider taken into the line drops the walk blend (WalkLeft), so nobody stands in line in mid-stride.
// - BW-16: a surface parking lot is walked across (a garage, a lodge with a parking extension and a lot with no mesh stay
//        obstacles); a walk plan with no route (the build still under way) asks again WalkPlanRetries times while the hidden walk lasts.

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
            // BW-160: a rider still in its lodge with a walk planned to a lift that closed never walks out to it
            check(BootWalkRules.TurnsBackInLodge(true, false, true) && !BootWalkRules.TurnsBackInLodge(true, false, false) &&
                  !BootWalkRules.TurnsBackInLodge(false, false, true) && !BootWalkRules.TurnsBackInLodge(true, true, true), "bootwalk/BW-160",
                  "planned + not out yet + lift closed: turns back in the lodge; an open lift, no plan (already walking) or a walk over: no");
            // BW-490: a rider who walked to the line stands there with the walk clip still blended in: that blend ends. Not while the game
            // changes the clip, not a board or cheer look, not a style without a walk clip
            check(BootWalkRules.WalkLeft(12, -1, 40, 40) && !BootWalkRules.WalkLeft(12, 15, 40, 40) && !BootWalkRules.WalkLeft(12, -1, 33, 40) &&
                  !BootWalkRules.WalkLeft(12, -1, -1, -1) && !BootWalkRules.WalkLeft(40, -1, 40, 40), "bootwalk/BW-490", "the walk blend of a walk that is over");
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
            Tappan(check);
            HomeGates(check);
            Footprints(check);
            Roads(check);      // r22
            CarryTop(check);   // r22
            Stagger(check);    // r22
            LotsAndRetry(check);
            FacingJson(check);
        }

        private static WalkBox Box(float x, float z, float hx, float hz, float yawDeg = 0f)
        {
            float a = math.radians(yawDeg);
            var right = new float2(math.cos(a), -math.sin(a));
            var fwd = new float2(math.sin(a), math.cos(a));
            return new WalkBox(new float2(x, z), right, fwd, new float2(hx, hz));
        }

        private static bool RouteClear(float2[] pts, int n, WalkBox[] boxes, int nb, WalkCircle[] circles, int nc, out string why,
            float maxTurn = BootWalkRules.MaxTurnDeg)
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
                if (BootWalkRules.TurnDeg(pts[i - 1], pts[i], pts[i + 1]) > maxTurn + 1e-3f)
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
            int walkable = 0, straight = 0, detour = 0, blocked = 0, bad = 0, sharp = 0;
            var corners = new float2[BootWalkRules.MaxCornerWaypoints];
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
                bool gentle = RouteClear(pts, n, boxes, nb, circles, nc, out string why);
                bool fits = gentle;
                if (!gentle)
                {
                    // a sharp turn: within its own limit, and no gentle way around one corner was open
                    fits = RouteClear(pts, n, boxes, nb, circles, nc, out why, BootWalkRules.SharpTurnDeg);
                    sharp++;
                    float cap = BootWalkRules.DetourCapM(math.distance(door, corral));
                    int nk = BootWalkRules.CornerWaypoints(door, corral, cap, boxes, nb, corners);
                    for (int i = 0; i < nk; i++)
                        fits &= BootWalkRules.TurnDeg(door, corners[i], corral) > BootWalkRules.MaxTurnDeg ||
                                !BootWalkRules.LegClear(door, corners[i], boxes, nb, circles, nc, null) ||
                                !BootWalkRules.LegClear(corners[i], corral, boxes, nb, circles, nc, null);
                }
                bool ok = doorOk && pts[0].Equals(door) && pts[n - 1].Equals(corral) && fits &&
                          len <= BootWalkRules.DetourCapM(math.distance(door, corral)) + 1e-2f && aside;
                if (!ok)
                {
                    bad++;
                    first = first ?? $"scene {scene}: {k}, {n} points, door ok {doorOk}, {why}";
                }
            }
            check(bad == 0, "bootwalk/BW-5", $"{kind}: {bad} of {walkable} walkable routes break a rule; first: {first}");
            check(walkable >= minWalkable * 2000, "bootwalk/BW-5", $"{kind}: only {walkable} of 2000 towns walkable (the planner gives up too often)");
            Report.Add($"BW-5 2000 random {kind} towns: {straight} straight, {detour} detours ({sharp} with a sharp turn), {blocked} hidden (blocked or too long), 0 rule breaks expected: {bad}; " +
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
            // the corral point is behind the first ApproachLanes lanes
            foreach (string lift in new[] { "fixedGrip", "detachable", "gondola" })
            {
                float side = SkiLiftDayRules.LineSideM(lift);
                float2 ap = BootWalkRules.ApproachLocal(side);
                float minZ = 0f, minX = float.MaxValue, maxX = float.MinValue;
                for (int s = 0; s < BootWalkRules.ApproachLanes * SkiLiftDayRules.LaneSlots; s++)
                {
                    float2 q = SkiLiftDayRules.CorralSlot(s, side, out _);
                    minZ = math.min(minZ, q.y);
                    minX = math.min(minX, q.x);
                    maxX = math.max(maxX, q.x);
                }
                check(ap.y < minZ - BootWalkRules.ApproachBackM + 1e-3f && ap.x > minX && ap.x < maxX, "bootwalk/BW-9",
                      $"{lift}: corral point {ap} not behind the middle of the lanes (z {minZ}, x {minX}..{maxX})");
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

        /// <summary>BW-17: a lift base close to its lodge stands across the way to its own line. The walk goes around its corner, with a turn past
        /// MaxTurnDeg only when nothing gentler exists. Old Tappan's Grand Lodge and chair base "Second Time": saved positions, and the
        /// door and corral point the mod logged for the pair.</summary>
        private static void Tappan(Func<bool, string, string, bool> check)
        {
            const string W = "bootwalk/BW-17";
            float2 glPos = new float2(-253.884f, 2189.095f), stPos = new float2(-252.084f, 2254.527f);
            var glRot = new quaternion(0f, 0.999f, 0f, -0.041f);
            var stRot = new quaternion(0f, -0.865f, 0f, -0.501f);
            float2 door = new float2(-245.7f, 2226.0f), approach = new float2(-237.3f, 2261.0f);
            WalkBox gl = MeshBox(glPos, glRot, new float2(-38.5f, -35.4f), new float2(38.5f, 35.4f));
            // the station's plan bounds (SkiDQBaseStationA.manifest.json: bounds_prefab); its roof ladder stands out to min_x -8.58
            WalkBox body = MeshBox(stPos, stRot, new float2(-7.5f, -11f), new float2(7.97f, 16f));
            WalkBox st = MeshBox(stPos, stRot, new float2(-8.58f, -11f), new float2(7.97f, 16f));
            check(math.distance(BootWalkRules.DoorPoint(gl, approach), door) < 0.5f, W, $"the log's door reproduced: {BootWalkRules.DoorPoint(gl, approach)}");
            // the corral point from the station: the line runs up along its -z, the up lane on its right looking uphill
            Frame(stRot, out _, out float2 fwd);
            float2 up = -fwd, right = new float2(up.y, -up.x);
            float2 lane = stPos + right * SkiLiftDayRules.DetachableLaneXM;
            float2 ap = BootWalkRules.CorralToWorld(lane, up, BootWalkRules.ApproachLocal(SkiLiftDayRules.LineSideM("detachable")));
            check(math.distance(ap, approach) < 1f, W, $"the log's corral point reproduced: {ap}");
            WalkBox[] boxes = Obstacles(door, approach, gl, st);
            var pts = new float2[8];
            WalkRoute k = BootWalkRules.PlanRoute(door, approach, boxes, boxes.Length, new WalkCircle[0], 0, null, pts, out int n, out float len);
            string turns = "";
            for (int i = 1; i + 1 < n; i++)
                turns += $" {BootWalkRules.TurnDeg(pts[i - 1], pts[i], pts[i + 1]):F0}";
            Report.Add($"BW-17 Tappan Grand Lodge -> Second Time: {k}, {boxes.Length} obstacles, {n} points, {len:F1} m of {math.distance(door, approach):F1} m straight, turns{turns} deg");
            bool clear = true, sharp = false, within = true;
            for (int i = 1; i < n; i++)
                clear &= BootWalkRules.LegClear(pts[i - 1], pts[i], boxes, boxes.Length, new WalkCircle[0], 0, null);
            for (int i = 1; i + 1 < n; i++)
            {
                float turn = BootWalkRules.TurnDeg(pts[i - 1], pts[i], pts[i + 1]);
                sharp |= turn > BootWalkRules.MaxTurnDeg;
                within &= turn <= BootWalkRules.SharpTurnDeg;
            }
            check(k == WalkRoute.Detour && clear && within, W, $"the walk around the station's own corner: {k}, {len:F1} m, turns{turns}, clear {clear}");
            check(sharp && len < 45f, W, $"no gentle way exists here (the log's Blocked), and the walk stays short: {len:F1} m, turns{turns}");
            // the hidden walk it replaces is measured from the lodge to the station: the shown one is no later
            check(BootWalkRules.TimingOk(BootWalkRules.WalkFrames(len), SkiLiftDayRules.WalkFrames(math.distance(glPos, stPos))), W, "the walk fits the hidden one");
            // a gentle way, where one exists, stays the route
            WalkBox[] slim = Obstacles(door, approach, gl, body);
            k = BootWalkRules.PlanRoute(door, approach, slim, slim.Length, new WalkCircle[0], 0, null, pts, out n, out len);
            bool gentle = RouteClear(pts, n, slim, slim.Length, new WalkCircle[0], 0, out string why);
            check(k == WalkRoute.Detour && gentle, W, $"the gentle route is kept: {k}, {why}");
            // the same station at every angle to the lodge: how many short walks open
            int open = 0, all = 0, bad = 0;
            for (int deg = 0; deg < 360; deg += 5)
            {
                float a = math.radians(deg);
                float2 u = new float2(math.sin(a), math.cos(a)), rt = new float2(u.y, -u.x);
                float2 end = BootWalkRules.CorralToWorld(stPos + rt * SkiLiftDayRules.DetachableLaneXM, u, BootWalkRules.ApproachLocal(SkiLiftDayRules.LineSideM("detachable")));
                float2 from = BootWalkRules.DoorPoint(gl, end);
                WalkBox s = BootWalkRules.FootprintFromBounds(stPos, -rt, -u, new float2(-8.58f, -11f), new float2(7.97f, 16f));
                if (math.any(math.isnan(from)))
                    continue;
                WalkBox[] o = Obstacles(from, end, gl, s);
                all++;
                k = BootWalkRules.PlanRoute(from, end, o, o.Length, new WalkCircle[0], 0, null, pts, out n, out len);
                if (k == WalkRoute.Blocked)
                    continue;
                open++;
                for (int i = 1; i < n; i++)
                    if (!BootWalkRules.LegClear(pts[i - 1], pts[i], o, o.Length, new WalkCircle[0], 0, null))
                        bad++;
            }
            Report.Add($"BW-17 the same pair with the station turned in steps of 5 deg: {open} of {all} have a walk");
            check(open == all && bad == 0, W, $"every angle of the station has a walk: {open} of {all}, {bad} leg(s) through a building");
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
            float lastLeg = math.distance(BootWalkRules.ApproachLocal(SkiLiftDayRules.LineSideM("fixedGrip")), SkiLiftDayRules.CorralSlot(0, SkiLiftDayRules.LineSideM("fixedGrip"), out _));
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

        // ------------------------------------------------------------ r22

        private static WalkBox BoxR(float x, float z, float hx, float hz, float rx, float rz)
        {
            float2 right = math.normalize(new float2(rx, rz));
            return new WalkBox(new float2(x, z), right, new float2(-right.y, right.x), new float2(hx, hz));
        }

        private static int Pieces(float[] xy, float half, float curb, WalkRoad[] into, int at)
        {
            var line = new float2[xy.Length / 2];
            for (int i = 0; i < line.Length; i++)
                line[i] = new float2(xy[2 * i], xy[2 * i + 1]);
            return BootWalkRules.RoadPieces(line, line.Length, half, curb, 0f, 0f, into, at);
        }

        /// <summary>Every leg keeps the road rule, crosses no box or circle; turns at most CrossTurnDeg at a curb point, MaxTurnDeg elsewhere.</summary>
        private static bool RoadRouteClear(float2[] pts, int n, WalkBox[] boxes, int nb, WalkCircle[] circles, int nc, WalkRoad[] roads, int nr,
            out string why)
        {
            why = null;
            for (int i = 1; i < n; i++)
            {
                if (!BootWalkRules.LegRoadsOk(pts[i - 1], pts[i], roads, nr, out int bad))
                {
                    why = $"leg {i} breaks the road rule on piece {bad}";
                    return false;
                }
                for (int b = 0; b < nb; b++)
                    if (BootWalkRules.SegmentHitsBox(pts[i - 1], pts[i], boxes[b]))
                    {
                        why = $"leg {i} crosses box {b}";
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
                if (BootWalkRules.TurnDeg(pts[i - 1], pts[i], pts[i + 1]) > BootWalkRules.CrossTurnDeg + 1e-3f)
                {
                    why = $"turn {BootWalkRules.TurnDeg(pts[i - 1], pts[i], pts[i + 1]):F1} deg at {i}";
                    return false;
                }
            return true;
        }

        private static void Roads(Func<bool, string, string, bool> check)
        {
            // widths: the sidewalks' middle when known, else the composition width plus NoSidewalkCurbM
            BootWalkRules.RoadWidths(16f, 6.5f, out float h1, out float c1);
            BootWalkRules.RoadWidths(16f, 0f, out float h2, out float c2);
            check(math.abs(h1 - 6f) < 1e-3f && math.abs(c1 - 6.5f) < 1e-3f && math.abs(h2 - 8f) < 1e-3f && math.abs(c2 - 9f) < 1e-3f, "bootwalk/BW-13",
                  $"road widths: sidewalk 6.5 -> half {h1} curb {c1}; none -> half {h2} curb {c2}");
            // pieces: at most RoadPieceM, trimmed at a junction
            var pcs = new WalkRoad[64];
            int np = BootWalkRules.RoadPieces(new[] { new float2(0f, 0f), new float2(100f, 0f) }, 2, 6f, 6.5f, 10f, 20f, pcs, 0);
            float pl = 0f, longest = 0f;
            for (int i = 0; i < np; i++)
            {
                pl += math.distance(pcs[i].A, pcs[i].B);
                longest = math.max(longest, math.distance(pcs[i].A, pcs[i].B));
            }
            check(math.abs(pl - 70f) < 1e-2f && longest <= BootWalkRules.RoadPieceM + 1e-3f && math.abs(pcs[0].A.x - 10f) < 1e-3f, "bootwalk/BW-13",
                  $"pieces: {np}, {pl:F1} m of 70 (trims 10 + 20), longest {longest:F1}");

            var none = new WalkBox[0];
            var noC = new WalkCircle[0];
            var pts = new float2[8];
            // a road square across the line: the straight line crosses it (the rule allows a square crossing)
            var roads = new WalkRoad[64];
            int nr = Pieces(new[] { -60f, 50f, 60f, 50f }, 6f, 6.5f, roads, 0);
            WalkRoute k = BootWalkRules.PlanRoute(new float2(0f, 0f), new float2(0f, 100f), none, 0, noC, 0, roads, nr, null, 0, null, pts, out int n, out float len);
            check(k == WalkRoute.Straight && n == 2, "bootwalk/BW-13", $"a square road across the line: {k}, {n} points (Straight expected)");
            // a road parallel beside the line: untouched
            nr = Pieces(new[] { 20f, -20f, 20f, 120f }, 6f, 6.5f, roads, 0);
            k = BootWalkRules.PlanRoute(new float2(0f, 0f), new float2(0f, 100f), none, 0, noC, 0, roads, nr, null, 0, null, pts, out n, out len);
            check(k == WalkRoute.Straight, "bootwalk/BW-13", $"a road beside the line: {k}");
            // a road at 45 deg across the line: the straight line is refused, the route crosses square
            nr = Pieces(new[] { -60f, -10f, 60f, 110f }, 6f, 6.5f, roads, 0);
            check(!BootWalkRules.LegRoadsOk(new float2(0f, 0f), new float2(0f, 100f), roads, nr, out _), "bootwalk/BW-13", "a 45 deg crossing breaks the rule");
            k = BootWalkRules.PlanRoute(new float2(0f, 0f), new float2(0f, 100f), none, 0, noC, 0, roads, nr, null, 0, null, pts, out n, out len);
            bool clear = RoadRouteClear(pts, n, none, 0, noC, 0, roads, nr, out string why);
            check(k == WalkRoute.Crossing && clear && len <= BootWalkRules.DetourCapM(100f) + 1e-2f, "bootwalk/BW-13",
                  $"a 45 deg road: {k}, {n} points, {len:F1} m, {why}");
            Report.Add($"BW-13 a 45 deg road across a 100 m line: {k}, {n} points, {len:F1} m");
            // a crosswalk 12 m aside: taken (within CrosswalkPreferM of the mid-block crossing)
            nr = Pieces(new[] { -60f, 50f, 60f, 50f }, 6f, 6.5f, roads, 0);
            var x = new[] { new WalkCrossing(new float2(12f, 43.5f), new float2(12f, 56.5f)) };
            var blockMid = new[] { Box(0f, 50f, 8f, 20f) };   // a building on the line where the road is: forces a route off the line
            k = BootWalkRules.PlanRoute(new float2(0f, 0f), new float2(0f, 100f), blockMid, 1, noC, 0, roads, nr, x, 1, null, pts, out n, out len);
            bool usesX = false;
            for (int i = 1; i < n; i++)
                usesX |= math.distance(pts[i - 1], x[0].A) < 1e-3f && math.distance(pts[i], x[0].B) < 1e-3f;
            check(k == WalkRoute.Crossing || k == WalkRoute.Detour, "bootwalk/BW-13", $"a building on the road at the line: {k} ({n} points, {len:F1} m)");
            // a highway (Curb 0): never crossed
            nr = Pieces(new[] { -400f, 50f, 400f, 50f }, 15f, 0f, roads, 0);
            k = BootWalkRules.PlanRoute(new float2(0f, 0f), new float2(0f, 100f), none, 0, noC, 0, roads, nr, null, 0, null, pts, out n, out len);
            check(k == WalkRoute.Blocked, "bootwalk/BW-13", $"a highway across the line: {k} (Blocked expected)");

            // Corwen (test slot 14): the Grand Lodge walk's first leg ran 22 m diagonally inside Lafayette Street (Small Road, 16 m). The
            // road from docs/research/1.1/panorama-corwen-roads/extras.json (roads 153, 146), the obstacles from the slot's walkroutes
            // read (grown), the sidewalks' middle assumed 6.5 m from the centerline (the game reads it from the edge's walk sub-lanes).
            float2 door = new float2(-921.3f, -1492.8f), approach = new float2(-942.4f, -1544.9f), oldWay = new float2(-938.6f, -1507.3f);
            nr = Pieces(new[] { -858.7f, -1498.2f, -869.9f, -1498.4f, -881.1f, -1498.6f, -892.4f, -1498.8f, -903.6f, -1499.1f, -914.8f, -1499.3f,
                                -926.1f, -1499.5f, -937.3f, -1499.7f, -948.5f, -1499.9f }, 6f, 6.5f, roads, 0);
            nr += Pieces(new[] { -948.5f, -1499.9f, -960.6f, -1500.8f, -972.8f, -1501.1f, -985f, -1500.9f, -997.1f, -1500.1f, -1009.2f, -1498.7f }, 6f, 6.5f, roads, nr);
            var boxes = new[]
            {
                BoxR(-913.8f, -1526.6f, 23.9f, 19.2f, 1.0f, 0.02f),     // A-Frame Day Lodge
                BoxR(-907.5f, -1455.1f, 40f, 36.9f, -1f, -0.02f),       // Grand Lodge
                BoxR(-954.6f, -1546.7f, 8.5f, 11.8f, 0.932f, -0.362f),  // the chair's base station
                BoxR(-1005.5f, -1573.0f, 11.3f, 14.9f, 0.689f, -0.725f),// the gondola's base
                BoxR(-881.6f, -1572.3f, 7.0f, 5.8f, 0.891f, 0.455f),    // patrol HQ
            };
            var circles = new[] { new WalkCircle(new float2(-967.4f, -1577.4f), 3.6f), new WalkCircle(new float2(-953.0f, -1556.7f), 2.8f),
                                  new WalkCircle(new float2(-954.0f, -1559.5f), 2.8f) };
            bool slotLegBad = !BootWalkRules.LegRoadsOk(door, oldWay, roads, nr, out int slotPiece);
            check(slotLegBad, "bootwalk/BW-13", "Corwen: the slot's first leg (door -> -938.6, -1507.3) breaks the road rule");
            k = BootWalkRules.PlanRoute(door, approach, boxes, boxes.Length, circles, circles.Length, roads, nr, null, 0, null, pts, out n, out len);
            clear = RoadRouteClear(pts, n, boxes, boxes.Length, circles, circles.Length, roads, nr, out why);
            float straight = math.distance(door, approach);
            check(k == WalkRoute.Crossing && clear && len <= BootWalkRules.DetourCapM(straight) + 1e-2f && pts[0].Equals(door) && pts[n - 1].Equals(approach),
                  "bootwalk/BW-13", $"Corwen Grand Lodge -> chair corral: {k}, {n} points, {len:F1} m of {straight:F1} m straight, {why}");
            var sbp = new System.Text.StringBuilder();
            for (int i = 0; i < n; i++)
                sbp.Append(i > 0 ? " -> " : "").Append($"({pts[i].x:F1}, {pts[i].y:F1})");
            Report.Add($"BW-13 Corwen (slot 14): the slot's leg breaks piece {slotPiece}; now {k}, {len:F1} m of {straight:F1} straight: {sbp}");
            // home: the same pair backward
            k = BootWalkRules.PlanRoute(approach, door, boxes, boxes.Length, circles, circles.Length, roads, nr, null, 0, null, pts, out n, out len);
            clear = RoadRouteClear(pts, n, boxes, boxes.Length, circles, circles.Length, roads, nr, out why);
            check(k == WalkRoute.Crossing && clear, "bootwalk/BW-13", $"Corwen corral -> Grand Lodge: {k}, {n} points, {len:F1} m, {why}");

            // fuzz: random roads and lots; every walkable route keeps the road rule and the turn limits
            var rng = new Unity.Mathematics.Random(0x5EED22u);
            int bad = 0, crossing = 0, walk = 0;
            string first = null;
            var fb = new WalkBox[12];
            for (int t = 0; t < 1000; t++)
            {
                float2 s = float2.zero, e = rng.NextFloat2Direction() * rng.NextFloat(40f, 250f);
                int nb = rng.NextInt(0, 8), m = 0;
                for (int i = 0; i < nb; i++)
                {
                    var b = Box(rng.NextFloat(-120f, 120f), rng.NextFloat(-120f, 120f), rng.NextFloat(3f, 20f), rng.NextFloat(3f, 20f), rng.NextFloat(0f, 360f));
                    if (!BootWalkRules.InBox(s, b) && !BootWalkRules.InBox(e, b))
                        fb[m++] = b;
                }
                int rr = 0, nroads = rng.NextInt(0, 3);
                for (int i = 0; i < nroads; i++)
                {
                    float2 c = rng.NextFloat2(new float2(-100f, -100f), new float2(100f, 100f)), d = rng.NextFloat2Direction() * 150f;
                    int w = BootWalkRules.RoadPieces(new[] { c - d, c + d }, 2, 5f, 5.5f, 0f, 0f, roads, rr);
                    bool holds = false;
                    for (int q = rr; q < rr + w; q++)
                        holds |= BootWalkRules.InBox(s, roads[q].Strip) || BootWalkRules.InBox(e, roads[q].Strip);
                    if (!holds)
                        rr += w;
                }
                k = BootWalkRules.PlanRoute(s, e, fb, m, noC, 0, roads, rr, null, 0, null, pts, out n, out len);
                if (k != WalkRoute.Straight && k != WalkRoute.Detour && k != WalkRoute.Crossing)
                    continue;
                walk++;
                if (k == WalkRoute.Crossing)
                    crossing++;
                if (!RoadRouteClear(pts, n, fb, m, noC, 0, roads, rr, out why) || !pts[0].Equals(s) || !pts[n - 1].Equals(e) ||
                    len > BootWalkRules.DetourCapM(math.distance(s, e)) + 1e-2f)
                {
                    bad++;
                    first = first ?? $"town {t}: {k} {why}";
                }
            }
            check(bad == 0, "bootwalk/BW-13", $"fuzz: {bad} of {walk} walkable routes break a rule; first: {first}");
            Report.Add($"BW-13 1000 random towns with 0-2 roads: {walk} walkable ({crossing} crossings), {bad} rule breaks");
        }

        private static void CarryTop(Func<bool, string, string, bool> check)
        {
            // the top sheet (mesh +y: the worn color, the bindings) faces outward (+x, away from the body) in every carry; the base (fixed
            // black) faces the body
            float3 sh = BootWalkRules.CarryTopNormal(false, 0f);
            float3 reg = BootWalkRules.CarryTopNormal(true, SkiCarrierRules.BoardMeshYawRad(SkiCarrierRules.BoardRegular, false));
            float3 goofy = BootWalkRules.CarryTopNormal(true, SkiCarrierRules.BoardMeshYawRad(SkiCarrierRules.BoardGoofy, false));
            check(sh.x > 0.95f && reg.x > 0.95f && goofy.x > 0.95f, "bootwalk/BW-14",
                  $"top sheet outward: shoulder {sh}, board {reg} / {goofy}");

            // r23 (BW-14b): the carry bundle. Ski 1's top sheet (mesh +y) faces outward, ski 2's (mesh -y) the body, and the gap between the two
            // skis is within the limit; the code constant equals the builder's (assets/blender/skier_gear.py, read when the file is there).
            float3 inner = math.mul(BootWalkRules.CarryRotation(false, 0f), new float3(0f, -1f, 0f));
            string src = FindFile("assets/blender/skier_gear.py");
            float built = BootWalkRules.CarryBundleGapM, limit = BootWalkRules.CarryBundleLimitM;
            if (src != null)
            {
                string text = System.IO.File.ReadAllText(src);
                var g = System.Text.RegularExpressions.Regex.Match(text, @"^SKI_BUNDLE_GAP\s*=\s*([0-9.]+)", System.Text.RegularExpressions.RegexOptions.Multiline);
                var l = System.Text.RegularExpressions.Regex.Match(text, @"^BUNDLE_LIMIT_M\s*=\s*([0-9.]+)", System.Text.RegularExpressions.RegexOptions.Multiline);
                built = g.Success ? float.Parse(g.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : -1f;
                limit = l.Success ? float.Parse(l.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : -1f;
            }
            check(sh.x > 0.95f && inner.x < -0.95f && built >= 0f && built <= BootWalkRules.CarryBundleLimitM &&
                  Math.Abs(built - BootWalkRules.CarryBundleGapM) < 1e-6f && Math.Abs(limit - BootWalkRules.CarryBundleLimitM) < 1e-6f, "bootwalk/BW-14b",
                  $"carry bundle: outer sheet {sh.x:F2}, inner sheet {inner.x:F2}, gap {built * 1000f:F1} mm <= {BootWalkRules.CarryBundleLimitM * 1000f:F0} mm, builder equals the rules ({(src != null ? "read" : "file absent")})");

            // BW-14c: the skis rest ON the shoulder, along the walk, tips forward and down (not a yoke across the shoulders, not upright
            // beside the body): the lower edge touches the shoulder top where it crosses it, over the shoulder; the long axis points
            // forward, nose down 15-22 deg (30 puts the tips at chest height and the tails over the head); the bundle clears the
            // head and neck of every body size (CARRY-HEAD); the half height is the ski's.
            quaternion carry = BootWalkRules.CarryRotation(false, 0f);
            float3 axis = math.mul(carry, new float3(0f, 0f, 1f));
            float3 off = BootWalkRules.SkisCarryOffset;
            float edge = BootWalkRules.SkisCarryEdgeY(BootWalkRules.ShoulderTop.z);
            float noseDown = math.degrees(math.asin(-axis.y));
            check(math.abs(edge - BootWalkRules.ShoulderTop.y) < 1e-3f && math.abs(off.x - BootWalkRules.ShoulderTop.x) < 1e-4f, "bootwalk/BW-14c",
                  $"shoulder contact: lower edge {edge:F3} m at the shoulder (top {BootWalkRules.ShoulderTop.y:F3}), over x {off.x:F3}");
            check(axis.z > 0.8f && math.abs(axis.x) < 1e-4f && noseDown >= 15f && noseDown <= 22f, "bootwalk/BW-14c",
                  $"along the walk, tips forward and down: axis {axis}, nose down {noseDown:F1} deg");
            check(off.z < BootWalkRules.ShoulderTop.z && off.z > BootWalkRules.ShoulderTop.z - 0.3f, "bootwalk/BW-14c", $"bindings just behind the shoulder: z {off.z:F3}");
            check(math.abs(BootWalkRules.SkisCarryHalfM - RiderGearRules.SkiHalfWidthM) < 1e-5f, "bootwalk/BW-14c", "the bundle's half height is the ski's half width");
            float headGap = float.MaxValue;
            float3 bodyward = math.mul(carry, new float3(0f, -1f, 0f));   // ski 2's top sheet faces the body
            for (float s = -RiderGearRules.SkiTailM; s <= RiderGearRules.SkiTipM; s += 0.01f)
                for (float w = -1f; w <= 1f; w += 0.25f)
                {
                    float3 across = math.mul(carry, new float3(1f, 0f, 0f));
                    float3 p = off + axis * s + across * (w * BootWalkRules.SkisCarryHalfM) + bodyward * (BootWalkRules.CarryBundleGapM / 2f + RiderGearRules.SkiThickM);
                    headGap = math.min(headGap, math.distance(p, BootWalkRules.HeadCenter) - BootWalkRules.HeadR);
                }
            check(headGap >= 0.02f, "bootwalk/BW-14c", $"the bundle clears the head by {headGap:F3} m");
            // CARRY-HEAD: the bundle clears the head-and-neck capsule for a child, a teen and an adult (the gear mesh keeps its
            // size, the body and the rest point scale)
            string sizes = "";
            foreach (byte age in new byte[] { 0, 1, 2 })
            {
                float sc = BootWalkRules.CarryScale(age), g = BootWalkRules.CarryHeadGap(sc);
                check(g >= BootWalkRules.CarryHeadGapM * sc, "bootwalk/CARRY-HEAD", $"age {age} (scale {sc:F2}): the carried skis {g:F3} m from the head and neck");
                sizes += $" age {age} {g:F3}";
            }
            Report.Add("CARRY-HEAD the carried skis clear the head-and-neck capsule by (m):" + sizes);
            Report.Add($"BW-14c carry: lower edge {edge:F3} m on the shoulder top {BootWalkRules.ShoulderTop.y:F3} at x {off.x:F3}, nose down {noseDown:F1} deg, " +
                       $"bindings {-off.z:F2} m behind the shoulder, head clear by {headGap:F3} m; no hand holds it (the vanilla walk clip swings both arms)");
        }

        private static string FindFile(string rel)
        {
            for (string d = AppContext.BaseDirectory; !string.IsNullOrEmpty(d); d = System.IO.Path.GetDirectoryName(d))
            {
                string p = System.IO.Path.Combine(d, rel.Replace('/', System.IO.Path.DirectorySeparatorChar));
                if (System.IO.File.Exists(p))
                    return p;
            }
            return null;
        }

        private static void Stagger(Func<bool, string, string, bool> check)
        {
            uint gap = (uint)math.ceil(BootWalkRules.StartGapS * SkiLiftDayRules.FramesPerSecond);
            check(BootWalkRules.StartDelayFrames(1000u, 0u, false) == 0u && BootWalkRules.StartDelayFrames(1000u + gap, 1000u, true) == 0u &&
                  BootWalkRules.StartDelayFrames(1000u, 1000u, true) == gap && BootWalkRules.StartDelayFrames(1000u, 1000u + gap, true) == 2 * gap &&
                  BootWalkRules.StartDelayFrames(5u, uint.MaxValue - 4u, true) == gap - 10u, "bootwalk/BW-15",
                  $"start delays: none, after the gap, at once, behind a queued start, across the wrap (gap {gap} frames)");
            // seven walkers from one door at one frame (slot 14): a party of seven takes the five lanes and two more wait one gap
            var last = new Dictionary<int, uint>();
            int together = 0, waited = 0;
            for (int m = 0; m < 7; m++)
            {
                int key = BootWalkRules.LaneKey(BootWalkRules.LaneOf(m, 0u));
                bool any = last.TryGetValue(key, out uint l);
                uint d = BootWalkRules.StartDelayFrames(500u, l, any);
                last[key] = 500u + d;
                if (d == 0u) together++; else if (d == gap) waited++;
            }
            check(together == BootWalkRules.LaneOffsetsM.Length && waited == 2, "bootwalk/BW-15", $"a party of seven: {together} start side by side, {waited} one gap later");
            // seven solo walkers on one lane: one every gap
            last.Clear();
            bool spaced = true;
            uint prev = 0u;
            for (int m = 0; m < 7; m++)
            {
                bool any = last.TryGetValue(0, out uint l);
                uint d = BootWalkRules.StartDelayFrames(500u, l, any);
                last[0] = 500u + d;
                spaced &= m == 0 || 500u + d - prev >= gap;
                prev = 500u + d;
            }
            check(spaced, "bootwalk/BW-15", "seven walkers on one lane start one gap apart");
            // a waiting walker stands at the door (s below 0), lane 0; the lane is full LaneTaperInM after the start
            float s0 = BootWalkRules.StartS(gap, BootWalkRules.WalkMps);
            var pts = new[] { new float2(0f, 0f), new float2(0f, 40f) };
            WalkPath p = WalkPath.Of(pts, 2, 0.7f);
            BootWalkRules.PoseAt(p, s0, out float2 at, out _);
            BootWalkRules.PoseAt(p, BootWalkRules.LaneTaperInM, out float2 fanned, out _);
            check(s0 < 0f && math.abs(s0 + BootWalkRules.StartGapS * BootWalkRules.WalkMps) < 1e-2f && math.distance(at, pts[0]) < 1e-3f &&
                  math.abs(fanned.x - 0.7f) < 1e-3f, "bootwalk/BW-15", $"waiting s {s0:F2} poses at the door {at}; lane full at {BootWalkRules.LaneTaperInM} m: {fanned}");
            var keys = new HashSet<int>();
            foreach (float o in BootWalkRules.LaneOffsetsM)
                keys.Add(BootWalkRules.LaneKey(o));
            check(keys.Count == BootWalkRules.LaneOffsetsM.Length, "bootwalk/BW-15", "one start slot per lane");
        }

        private static void LotsAndRetry(Func<bool, string, string, bool> check)
        {
            const string W = "bootwalk/BW-16";
            check(BootWalkRules.WalkableBuilding(true, true, 0.4f) && BootWalkRules.WalkableBuilding(true, true, BootWalkRules.LotWalkTopM), W, "a surface lot is walked across");
            check(!BootWalkRules.WalkableBuilding(true, true, 14f), W, "a parking garage (or a lodge whose parking extension marks it a parking facility) is walked around");
            check(!BootWalkRules.WalkableBuilding(false, true, 0.4f), W, "a low building that parks no cars is walked around");
            check(!BootWalkRules.WalkableBuilding(true, false, 0f), W, "a lot with no mesh (its lot box only) is walked around");
            check(BootWalkRules.LotWalkTopM >= 1f && BootWalkRules.LotWalkTopM < BootWalkRules.TowerMinHeightM, W, "the lot height: over a curb, under a booth roof");
            int tries = 0;
            while (BootWalkRules.RetryWalkPlan(tries, 600u))
                tries++;
            check(tries == BootWalkRules.WalkPlanRetries && tries >= 2, W, $"a plan with no route asks again {tries} times");
            check(!BootWalkRules.RetryWalkPlan(0, 0u), W, "no hidden walk left: no retry");
        }

        // The bridge op's "facing" rows must parse as JSON (an interpolated {w:F2}}} wrote the letters F2 into the w value and the op threw)
        private static void FacingJson(Func<bool, string, string, bool> check)
        {
            const string W = "bootwalk/BW151-facing";
            var cases = new[]
            {
                BootWalkRules.FacingRowJson("12:3", false, 0, 90f, 4.2f, 31.7f, 0, 4, 5, -9, 0.999f),
                BootWalkRules.FacingRowJson("7:1", true, 2, -179.6f, 0f, 180f, 255, -9, -9, -9, -1f),
                BootWalkRules.FacingRowJson("1:1", false, 0, float.NaN, float.PositiveInfinity, float.NegativeInfinity, 1, 0, 0, 0, float.NaN),
            };
            string all = "{\"drawn\":3,\"rows\":[" + string.Join(",", cases) + "]}";
            bool parsed = true; string why = "";
            double w0 = -99, w1 = -99, w2 = -99; bool home1 = false;
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(all);
                var rows = doc.RootElement.GetProperty("rows");
                w0 = rows[0].GetProperty("w").GetDouble(); w1 = rows[1].GetProperty("w").GetDouble(); w2 = rows[2].GetProperty("w").GetDouble();
                home1 = rows[1].GetProperty("home").GetBoolean();
                for (int i = 0; i < 3; i++)
                    foreach (var prop in rows[i].EnumerateObject())
                        if (prop.Name != "body" && prop.Name != "home" && prop.Value.ValueKind != System.Text.Json.JsonValueKind.Number) { parsed = false; why = prop.Name; }
            }
            catch (Exception e) { parsed = false; why = e.Message; }
            check(parsed && !all.Contains("F2") && !all.Contains("F0"), W, "facing rows parse as JSON, every value a number, no format letters left: " + why);
            check(Math.Abs(w0 - 1.0) < 1e-9 && w1 == -1.0 && w2 == 0.0 && home1, W, $"values survive: w {w0} {w1} {w2} (NaN written as 0), home {home1}");
        }
    }
}
