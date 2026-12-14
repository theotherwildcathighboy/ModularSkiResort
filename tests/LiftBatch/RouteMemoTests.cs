// r81 (the r80 check: one boot walk route build cost 3.5-5 ms on the main thread, a Blocked pair 8.4-10.0 ms, the first of the process
// 12.14 ms; the build budget of r78 allows one per frame, and one alone broke the ~8 ms frame bar).
// - BW81-1 the leg memo is exact: 3000 random towns (boxes, towers, roads, crosswalks, a terrain test), the plan with a memo equals the
//          plan without one (kind, points, length), bit for bit
// - BW81-2 a plan spread over steps is exact: the same towns with 1, 5 and 40 leg tests per step, planned again until a step ends in
//          budget, give the same route as one uninterrupted plan; every step tests at least one leg
// - BW81-3 the measurement: a Corwen-like Blocked pair (254 m straight line, the tram base station across it, 72 road pieces, 4
//          crosswalks, 30 lots) and a Detour pair: leg tests and terrain samples without and with the memo, and the steps of a
//          budgeted build
// - BW81-SRC the wiring in SkiCarrierSystem.BootWalk.cs: one pending build at a time, built into scratch and swapped in when done, the
//          step budget per frame, the route probe's split
// Where-tags `bootwalk/BW81-*`.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class RouteMemoTests
    {
        public static readonly List<string> Report = new List<string>();
        private static Func<bool, string, string, bool> s_Check;
        private const string Dir = "mod/SkiResortMod/Systems";

        private static bool Check(bool ok, string where, string msg) => s_Check(ok, where, msg);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Report.Clear();
            Exact();
            Measure();
            Sources();
            s_Check = null;
        }

        internal sealed class Town
        {
            public float2 Start, End;
            public WalkBox[] Boxes = new WalkBox[64];
            public int NB;
            public WalkCircle[] Circles = new WalkCircle[16];
            public int NC;
            public WalkRoad[] Roads = new WalkRoad[256];
            public int NR;
            public WalkCrossing[] Crossings = new WalkCrossing[16];
            public int NX;
            public float Wet = float.MaxValue;   // a lake band: x above this is water
            public int Samples;                  // terrain samples taken (the cost the game pays per leg that passes the geometry)

            public bool Blocked(float2 a, float2 b)
            {
                int n = BootWalkRules.SampleCount(a, b);
                float step = math.distance(a, b) / (n - 1);
                float prev = 0f;
                for (int i = 0; i < n; i++)
                {
                    float2 p = math.lerp(a, b, i / (float)(n - 1));
                    Samples++;
                    if (p.x > Wet)
                        return true;
                    float h = 6f * math.sin(p.x / 37f) + 4f * math.cos(p.y / 23f) + (p.x > 90f && p.x < 96f ? 40f : 0f);
                    if (i > 0 && BootWalkRules.Grade(prev, h, step) > BootWalkRules.MaxGrade)
                        return true;
                    prev = h;
                }
                return false;
            }
        }

        private static WalkBox Box(float x, float z, float hx, float hz, float yawDeg)
        {
            float a = math.radians(yawDeg);
            return new WalkBox(new float2(x, z), new float2(math.cos(a), -math.sin(a)), new float2(math.sin(a), math.cos(a)), new float2(hx, hz));
        }

        private static void Road(Town t, float2 a, float2 b, float half, float curb)
        {
            var line = new[] { a, b };
            t.NR += BootWalkRules.RoadPieces(line, 2, half, curb, 0f, 0f, t.Roads, t.NR);
        }

        internal static Town RandomTown(ref Unity.Mathematics.Random rnd)
        {
            var t = new Town();
            float len = rnd.NextFloat(40f, 320f);
            t.Start = new float2(0f, 0f);
            t.End = new float2(rnd.NextFloat(-30f, 30f), len);
            int nb = rnd.NextInt(0, 14);
            for (int i = 0; i < nb; i++)
            {
                var c = new float2(rnd.NextFloat(-70f, 70f), rnd.NextFloat(0f, len));
                WalkBox b = Box(c.x, c.y, rnd.NextFloat(3f, 30f), rnd.NextFloat(3f, 20f), rnd.NextFloat(0f, 90f)).Grown(BootWalkRules.ObstacleMarginM);
                if (BootWalkRules.InBox(t.Start, b) || BootWalkRules.InBox(t.End, b))
                    continue;
                t.Boxes[t.NB++] = b;
            }
            int nc = rnd.NextInt(0, 5);
            for (int i = 0; i < nc; i++)
            {
                var c = new WalkCircle(new float2(rnd.NextFloat(-40f, 40f), rnd.NextFloat(0f, len)), rnd.NextFloat(1f, 4f));
                if (!BootWalkRules.InCircle(t.Start, c) && !BootWalkRules.InCircle(t.End, c))
                    t.Circles[t.NC++] = c;
            }
            int nr = rnd.NextInt(0, 4);
            for (int i = 0; i < nr; i++)
            {
                float z = rnd.NextFloat(10f, len - 10f);
                float skew = rnd.NextFloat(-25f, 25f);
                float half = rnd.NextFloat(3f, 8f);
                Road(t, new float2(-120f, z - skew), new float2(120f, z + skew), half, rnd.NextBool() ? half + 0.5f : 0f);
                if (t.NX < t.Crossings.Length && rnd.NextBool())
                    t.Crossings[t.NX++] = new WalkCrossing(new float2(rnd.NextFloat(-30f, 30f), z - half - 1f), new float2(rnd.NextFloat(-30f, 30f), z + half + 1f));
            }
            if (rnd.NextInt(0, 4) == 0)
                t.Wet = rnd.NextFloat(20f, 60f);
            return t;
        }

        internal static WalkRoute Plan(Town t, LegMemo memo, float2[] pts, out int n, out float l) =>
            BootWalkRules.PlanRoute(t.Start, t.End, t.Boxes, t.NB, t.Circles, t.NC, t.Roads, t.NR, t.Crossings, t.NX, t.Blocked, pts, out n, out l, memo);

        /// <summary>The budgeted build as the game runs it: plan steps of <paramref name="legs"/> leg tests until one ends in budget.</summary>
        private static WalkRoute Stepped(Town t, LegMemo memo, int legs, float2[] pts, out int n, out float l, out int minLegs)
        {
            memo.Clear();
            minLegs = int.MaxValue;
            for (int guard = 0; guard < 1000000; guard++)
            {
                int before = memo.Computed;
                memo.BeginStep(legs, 0);
                WalkRoute k = Plan(t, memo, pts, out n, out l);
                minLegs = Math.Min(minLegs, memo.Computed - before);
                if (!memo.OutOfBudget)
                    return k;
            }
            n = 0;
            l = 0f;
            return WalkRoute.NoDoor;
        }

        internal static bool Same(WalkRoute ka, int na, float la, float2[] pa, WalkRoute kb, int nb, float lb, float2[] pb)
        {
            if (ka != kb || na != nb || math.asint(la) != math.asint(lb))
                return false;
            for (int i = 0; i < na; i++)
                if (math.any(math.asint(pa[i]) != math.asint(pb[i])))
                    return false;
            return true;
        }

        // BW81-1, BW81-2
        private static void Exact()
        {
            var rnd = new Unity.Mathematics.Random(81u);
            var memo = new LegMemo();
            float2[] a = new float2[8], b = new float2[8];
            int towns = 0, bad1 = 0, bad2 = 0, stalled = 0, steps = 0, straight = 0, detour = 0, crossing = 0, hidden = 0;
            string first = null;
            for (int i = 0; i < 3000; i++)
            {
                Town t = RandomTown(ref rnd);
                towns++;
                WalkRoute k0 = Plan(t, null, a, out int n0, out float l0);
                if (k0 == WalkRoute.Straight) straight++;
                else if (k0 == WalkRoute.Detour) detour++;
                else if (k0 == WalkRoute.Crossing) crossing++;
                else hidden++;
                memo.Clear();
                memo.BeginStep(-1, 0);
                WalkRoute k1 = Plan(t, memo, b, out int n1, out float l1);
                if (memo.OutOfBudget || !Same(k0, n0, l0, a, k1, n1, l1, b))
                {
                    bad1++;
                    first = first ?? $"town {i}: {k0} {n0} {l0:F2} vs memo {k1} {n1} {l1:F2}";
                }
                foreach (int legs in new[] { 1, 5, 40 })
                {
                    WalkRoute k2 = Stepped(t, memo, legs, b, out int n2, out float l2, out int minLegs);
                    steps += memo.Steps;
                    if (minLegs < 1 && memo.Steps > 1)
                        stalled++;
                    if (!Same(k0, n0, l0, a, k2, n2, l2, b))
                    {
                        bad2++;
                        first = first ?? $"town {i} at {legs} legs a step: {k0} {n0} {l0:F2} vs stepped {k2} {n2} {l2:F2}";
                    }
                }
            }
            Check(bad1 == 0, "bootwalk/BW81-1", $"memo plan equals the plain plan in {towns - bad1} of {towns} towns{(first != null ? "; first: " + first : "")}");
            Check(bad2 == 0 && stalled == 0, "bootwalk/BW81-2",
                  $"stepped plans (1, 5, 40 legs a step) equal the plain plan: {3 * towns - bad2} of {3 * towns}, {steps} steps, {stalled} without a leg{(first != null ? "; first: " + first : "")}");
            Report.Add($"BW81-1/2 {towns} random towns: {straight} straight, {detour} detours, {crossing} crossings, {hidden} hidden; memo and stepped plans exact");
        }

        /// <summary>The r80 C1 pair: lodge 374165:7 (SkiLodgeGrand) to base 853252:7 (SkiTramBaseStationBuilding), Blocked: the straight
        /// line is 254.1 m and the tram base station stands across it; no detour within 343.0 m. Rebuilt here in plan, not copied.</summary>
        internal static Town CorwenBlocked(bool blocked)
        {
            var t = new Town { Start = new float2(0f, 0f), End = new float2(0f, 254.1f) };
            // blocked: the station across the line near the corral point (wide enough that no detour fits the cap); else a lot mid-way
            t.Boxes[t.NB++] = (blocked ? Box(0f, 232f, 190f, 9f, 0f) : Box(0f, 120f, 15f, 6f, 0f)).Grown(BootWalkRules.ObstacleMarginM);
            var rnd = new Unity.Mathematics.Random(80u);
            while (t.NB < 30)
            {
                var c = new float2(rnd.NextFloat(-58f, 58f), rnd.NextFloat(10f, 215f));
                WalkBox b = Box(c.x, c.y, rnd.NextFloat(4f, 12f), rnd.NextFloat(4f, 10f), rnd.NextFloat(0f, 90f)).Grown(BootWalkRules.ObstacleMarginM);
                if (BootWalkRules.InBox(t.Start, b) || BootWalkRules.InBox(t.End, b) || BootWalkRules.SegmentHitsBox(t.Start, t.End, b))
                    continue;
                t.Boxes[t.NB++] = b;
            }
            Road(t, new float2(-150f, 60f), new float2(150f, 60f), 6f, 6.5f);
            Road(t, new float2(-150f, 150f), new float2(150f, 150f), 6f, 6.5f);
            Road(t, new float2(34f, 0f), new float2(34f, 254f), 4f, 4.5f);
            t.Crossings[t.NX++] = new WalkCrossing(new float2(-8f, 53f), new float2(-8f, 67f));
            t.Crossings[t.NX++] = new WalkCrossing(new float2(26f, 53f), new float2(26f, 67f));
            t.Crossings[t.NX++] = new WalkCrossing(new float2(-8f, 143f), new float2(-8f, 157f));
            t.Crossings[t.NX++] = new WalkCrossing(new float2(26f, 143f), new float2(26f, 157f));
            return t;
        }

        // BW81-3
        private static void Measure()
        {
            float2[] pts = new float2[8];
            foreach (bool blocked in new[] { true, false })
            {
                Town t = CorwenBlocked(blocked);
                string name = blocked ? "Blocked" : "Detour";
                var count = new LegMemo { Keep = false };
                count.BeginStep(-1, 0);
                t.Samples = 0;
                long t0 = Stopwatch.GetTimestamp();
                WalkRoute k0 = Plan(t, count, pts, out int n0, out float l0);
                double ms0 = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                int samples0 = t.Samples;
                var memo = new LegMemo();
                memo.BeginStep(-1, 0);
                t.Samples = 0;
                long t1 = Stopwatch.GetTimestamp();
                WalkRoute k1 = Plan(t, memo, pts, out int n1, out float l1);
                double ms1 = (Stopwatch.GetTimestamp() - t1) * 1000.0 / Stopwatch.Frequency;
                int samples1 = t.Samples, hits1 = memo.Hits;
                // the replay: a second plan over a full memo (what each later step of a budgeted build pays before its new legs)
                memo.BeginStep(-1, 0);
                int hitsBefore = memo.Hits;
                long t2 = Stopwatch.GetTimestamp();
                Plan(t, memo, pts, out _, out _);
                double ms2 = (Stopwatch.GetTimestamp() - t2) * 1000.0 / Stopwatch.Frequency;
                Stepped(t, memo, 200, pts, out _, out _, out _);
                int steps200 = memo.Steps;
                bool ok = k0 == k1 && n0 == n1 && l0 == l1 && (blocked ? k0 == WalkRoute.Blocked : k0 != WalkRoute.Blocked) &&
                          memo.Computed < count.Computed && samples1 <= samples0;
                Check(ok, "bootwalk/BW81-3", $"{name}: {k0} / {k1}, leg tests {count.Computed} -> {memo.Computed}, terrain samples {samples0} -> {samples1}");
                Report.Add(FormattableString.Invariant(
                    $"BW81-3 Corwen-like {name} pair (254 m, {t.NB} lots, {t.NR} road pieces, {t.NX} crosswalks): {k0}; leg tests {count.Computed} without the memo, ") +
                    FormattableString.Invariant(
                    $"{memo.Computed} with it ({hits1} answered from it); terrain samples {samples0} -> {samples1}; host ms {ms0:F2} -> {ms1:F2}, ") +
                    FormattableString.Invariant($"a replay over the full memo {ms2:F2} ms ({memo.Hits - hitsBefore} hits); {steps200} steps at 200 leg tests a step"));
            }
        }

        // BW81-SRC
        private static void Sources()
        {
            const string W = "bootwalk/BW81-SRC";
            string walk = Path.Combine(Dir, "SkiCarrierSystem.BootWalk.cs"), cost = Path.Combine(Dir, "SkiFrameCost.cs"), rules = Path.Combine(Dir, "BootWalkRules.cs");
            foreach (string f in new[] { walk, cost, rules })
                if (!Check(File.Exists(f), W, f + " missing (run from the repo root)"))
                    return;
            string b = File.ReadAllText(walk), k = File.ReadAllText(cost), r = File.ReadAllText(rules);
            Check(b.Contains("m_Pending") && b.Contains("StepRoute(") && b.Contains("m_RouteMemo.BeginStep(") && b.Contains("if (m_RouteMemo.OutOfBudget)"), W,
                  "RouteOf runs one pending build in steps with the memo's budget");
            Check(b.Contains("CopyRoute(") && b.Contains("m_PendingRoute"), W, "the build plans into scratch and copies the route in only when done (a stale route stays whole)");
            Check(b.Contains("BootWalkRules.RouteStepMs") && r.Contains("public const double RouteStepMs"), W, "the step budget is a named constant");
            Check(b.Contains("[BurstCompile]") && b.Contains("RouteCandidatesJob"), W, "the obstacle candidates are filtered in a Burst job (trees never reach managed code)");
            Check(k.Contains("RouteSteps") && k.Contains("RouteCollectMs") && k.Contains("RoutePlanMs") && k.Contains("RouteWaitMs"), W,
                  "the spike line splits the route time into collect, waits and plan, with the steps");
        }
    }
}
