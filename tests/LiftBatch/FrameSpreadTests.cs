// FrameSpreadTests: work taken out of a single game frame, with the same result as the work done in one go.
// - CR-15 the base ring warm (SkiCustodyRules.RingSteps): the same ring and lanes, in the same order, as SearchRings over the same
//         trees, for any slice size; a tree query only as the first unit of a step; a slice never past its stop.
// - SC-18 the area spine on a worker (SkiAreaSpine.Of): the same points and widths as the centerline built inline, the same from four
//         threads at once, the outline never written; the host time of a big area (what the game frame no longer pays).
// - SPREAD-SRC the wiring: the ring warm queued at the spot warm and stepped every frame, the area spine only on a worker.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class FrameSpreadTests
    {
        private static Func<bool, string, string, bool> s_Check;
        private const string Dir = "mod/SkiResortMod/Systems";
        public static readonly List<string> Report = new List<string>();

        private static bool Check(bool ok, string where, string msg) => s_Check(ok, where, msg);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Report.Clear();
            Cr15RingSteps();
            Sc18AreaSpine();
            Sources();
            s_Check = null;
        }

        // ---------------------------------------------------------------- CR-15

        // one "entity" of a search tree: its xz bounds and its walk lanes
        private sealed class Item
        {
            public float2 Lo, Hi;
            public List<SkiCustodyRules.WalkLane> Lanes = new List<SkiCustodyRules.WalkLane>();
        }

        private static SkiCustodyRules.WalkLane Lane(float2 a, float2 d, float y)
        {
            var a3 = new float3(a.x, y, a.y);
            var d3 = new float3(d.x, y, d.y);
            float2 bend = new float2(d.y - a.y, a.x - d.x) * 0.15f;
            float3 b3 = math.lerp(a3, d3, 1f / 3f) + new float3(bend.x, 0f, bend.y);
            float3 c3 = math.lerp(a3, d3, 2f / 3f) + new float3(bend.x, 0f, bend.y);
            return new SkiCustodyRules.WalkLane(a3, b3, c3, d3, true);
        }

        private static bool Within(SkiCustodyRules.WalkLane l, float3 at, float range) =>
            SkiCustodyRules.LowerBoundXZ(l, at) <= range + SkiCustodyRules.BoundSlackM &&
            math.distance(SkiCustodyRules.NearestOnCubic(l.A, l.B, l.C, l.D, at, out _).xz, at.xz) <= range;

        private static void Cr15RingSteps()
        {
            const string W = "custody/CR-15";
            var at = new float3(0f, 300f, 0f);
            var rnd = new Unity.Mathematics.Random(208u);
            int worlds = 0, bad = 0, badStop = 0, badQuery = 0, multiStep = 0, none = 0;
            int[] slices = { 1, 3, 50, int.MaxValue };
            for (int t = 0; t < 300; t++)
            {
                // nets (even) and static objects (odd), each with 0-4 lanes, out to 2.4 km
                var items = new List<Item>();
                int n = rnd.NextInt(0, 60);
                for (int i = 0; i < n; i++)
                {
                    var it = new Item();
                    float r = rnd.NextFloat(20f, 2400f), ang = rnd.NextFloat(0f, 6.2831853f);
                    float2 c = new float2(math.cos(ang), math.sin(ang)) * r;
                    it.Lo = c - 40f;
                    it.Hi = c + 40f;
                    int lanes = rnd.NextInt(0, 5);
                    for (int k = 0; k < lanes; k++)
                    {
                        float2 a = c + rnd.NextFloat2(-35f, 35f), d = c + rnd.NextFloat2(-35f, 35f);
                        it.Lanes.Add(Lane(a, d, 300f));
                    }
                    items.Add(it);
                }
                int stepUnits = 0;
                bool queryLate = false;
                Action<float, List<Item>> Query(int parity) => (range, into) =>
                {
                    if (stepUnits > 0)
                        queryLate = true;
                    stepUnits++;
                    for (int i = parity; i < items.Count; i += 2)
                        if (items[i].Hi.x >= at.x - range && items[i].Lo.x <= at.x + range && items[i].Hi.y >= at.z - range && items[i].Lo.y <= at.z + range)
                            into.Add(items[i]);
                };
                Action<Item, List<SkiCustodyRules.WalkLane>> lanesOf = (it, found) =>
                {
                    stepUnits++;
                    found.AddRange(it.Lanes);
                };
                Func<SkiCustodyRules.WalkLane, float, bool> within = (l, range) =>
                {
                    stepUnits++;
                    return Within(l, at, range);
                };
                // the game's search in one go: both tree queries, every item's lanes, the range filter (AddLanesAround), ring by ring
                var want = new List<SkiCustodyRules.WalkLane>();
                int wantRing = SkiCustodyRules.SearchRings((range, into) =>
                {
                    var got = new List<Item>();
                    Query(0)(range, got);
                    Query(1)(range, got);
                    var found = new List<SkiCustodyRules.WalkLane>();
                    foreach (Item it in got)
                        lanesOf(it, found);
                    foreach (SkiCustodyRules.WalkLane l in found)
                        if (within(l, range))
                            into.Add(l);
                }, want, out _);
                worlds++;
                if (wantRing < 0)
                    none++;
                var steps = new SkiCustodyRules.RingSteps<Item>(new[] { Query(0), Query(1) }, lanesOf, within);
                foreach (int slice in slices)
                {
                    steps.Start();
                    int guard = 0;
                    bool done = false;
                    while (!done && guard++ < 100000)
                    {
                        stepUnits = 0;
                        queryLate = false;
                        done = steps.Step(u => u >= slice);
                        if (slice != int.MaxValue && stepUnits > slice)
                            badStop++;
                        if (queryLate)
                            badQuery++;
                    }
                    bool same = done && steps.Ring == wantRing && steps.Lanes.Count == want.Count;
                    for (int i = 0; same && i < want.Count; i++)
                        same = steps.Lanes[i].A.Equals(want[i].A) && steps.Lanes[i].D.Equals(want[i].D);
                    if (!same)
                        bad++;
                    if (slice == 3 && steps.Steps > 1)
                        multiStep++;
                }
            }
            Check(bad == 0, W, $"RingSteps equals SearchRings (ring and lanes in order) in {worlds * slices.Length - bad} of {worlds * slices.Length} world x slice runs ({none} worlds with no lane within 1600 m)");
            Check(badStop == 0, W, $"no step did more units than its stop allows ({badStop} did)");
            Check(badQuery == 0, W, $"a tree query is always the first unit of its step ({badQuery} came later)");
            Check(multiStep > worlds / 2, W, $"slices of 3 units spread the search over steps in {multiStep} of {worlds} worlds");
            // no lane anywhere: all four rings, both trees each, then -1 and empty
            var empty = new SkiCustodyRules.RingSteps<Item>(
                new Action<float, List<Item>>[] { (r, into) => { }, (r, into) => { } }, (it, found) => { }, (l, r) => true);
            empty.Start();
            int s = 0;
            while (!empty.Step(u => true) && s < 100)
                s++;
            Check(empty.Done && empty.Ring == -1 && empty.Lanes.Count == 0 && empty.Collects == 8, W,
                  $"no lane within 1600 m: ring -1, empty, 8 tree queries ({empty.Collects}) over {empty.Steps} steps");
            Check(new SkiCustodyRules.RingSteps<Item>(new Action<float, List<Item>>[0], (it, f) => { }, (l, r) => true).Step(u => true), W,
                  "a search never started is done");
        }

        // ---------------------------------------------------------------- SC-18

        // a winding corridor (center line every stepM, width 30-50 m) as a closed ring: left side down, right side back up
        private static float2[] Corridor(int n, float stepM)
        {
            var left = new List<float2>();
            var right = new List<float2>();
            for (int i = 0; i < n; i++)
            {
                float z = -i * stepM;
                float x = 90f * math.sin(i * stepM / 400f * 2f * math.PI);
                float dx = 90f * math.cos(i * stepM / 400f * 2f * math.PI) * 2f * math.PI / 400f;
                float2 side = math.normalize(new float2(1f, dx));   // perpendicular to (dx, -1)
                float half = 20f + 5f * math.sin(i / 37f);
                left.Add(new float2(x, z) + side * half);
                right.Add(new float2(x, z) - side * half);
            }
            right.Reverse();
            left.AddRange(right);
            return left.ToArray();
        }

        private static bool Same(SkiAreaSpine a, float2[] pts, float[] w)
        {
            if (a.Points == null || pts == null)
                return a.Points == null && pts == null;
            if (a.Points.Length != pts.Length || a.Widths.Length != w.Length)
                return false;
            for (int i = 0; i < pts.Length; i++)
                if (!a.Points[i].Equals(pts[i]) || a.Widths[i] != w[i])
                    return false;
            return true;
        }

        private static void Sc18AreaSpine()
        {
            const string W = "skicarrier/SC-18";
            float2[] ring = Corridor(700, 2.5f);
            float2 top = new float2(0f, 0f);
            var copy = (float2[])ring.Clone();
            // the centerline as the frame built it
            GroomerPath path = GroomerCenterline.Build(ring, out GroomerPathFail fail);
            float2[] pts = null;
            float[] w = null;
            if (path != null && path.Points != null && path.Points.Length >= 2)
            {
                pts = (float2[])path.Points.Clone();
                w = SkiCarrierRules.WidthsFromOutline(pts, ring);
                SkiCarrierRules.OrientDownhill(pts, w, top);
            }
            Check(pts != null, W, $"the corridor of {ring.Length} nodes has a centerline ({fail})");
            SkiAreaSpine one = SkiAreaSpine.Of(ring, top);
            Check(Same(one, pts, w) && one.Fail == fail, W, "SkiAreaSpine.Of equals the centerline, widths and downhill order built inline");
            var tasks = new Task<SkiAreaSpine>[4];
            for (int i = 0; i < tasks.Length; i++)
                tasks[i] = Task.Run(() => SkiAreaSpine.Of(ring, top));
            Task.WaitAll(tasks);
            bool allSame = true;
            foreach (Task<SkiAreaSpine> t in tasks)
                allSame &= Same(t.Result, pts, w);
            bool untouched = true;
            for (int i = 0; i < ring.Length; i++)
                untouched &= ring[i].Equals(copy[i]);
            Check(allSame && untouched, W, "four threads at once on one outline: the same spine each, the outline never written");
            Check(pts != null && math.distancesq(pts[0], top) < math.distancesq(pts[pts.Length - 1], top), W, "the spine starts at its top end");
            // a blob has no spine: null points and the centerline's reason
            float2[] blob = { new float2(0f, 0f), new float2(40f, 0f), new float2(40f, 40f), new float2(0f, 40f) };
            SkiAreaSpine none = SkiAreaSpine.Of(blob, top);
            Check(none.Points == null && none.Widths == null && none.Fail != GroomerPathFail.None, W, $"a square blob: no spine ({none.Fail})");
            // host time (managed .NET; the game's Mono is slower): what one big area cost the frame before it moved to a worker
            var sw = Stopwatch.StartNew();
            const int reps = 5;
            for (int i = 0; i < reps; i++)
                SkiAreaSpine.Of(ring, top);
            sw.Stop();
            Report.Add(FormattableString.Invariant($"SC-18 one area of {ring.Length} outline nodes, {pts?.Length ?? 0} spine points: {sw.Elapsed.TotalMilliseconds / reps:F2} ms per spine on this host (now on a worker, not in the frame)"));
        }

        // ---------------------------------------------------------------- SPREAD-SRC

        private static void Sources()
        {
            const string W = "custody/SPREAD-SRC";
            string core = Path.Combine(Dir, "SkiRiderSystem.cs"), warm = Path.Combine(Dir, "SkiRiderSystem.Warm.cs"),
                ring = Path.Combine(Dir, "SkiRiderSystem.RingWarm.cs"), carrier = Path.Combine(Dir, "SkiCarrierSystem.cs");
            foreach (string f in new[] { core, warm, ring, carrier })
                if (!Check(File.Exists(f), W, f + " missing (run from the repo root)"))
                    return;
            string c = File.ReadAllText(core), w = File.ReadAllText(warm), r = File.ReadAllText(ring), k = File.ReadAllText(carrier);
            Check(w.Contains("QueueRingWarm();") && c.Contains("StepRingWarm();") && c.Contains("QueueRingWarm(loop.Base);") && c.Contains("ForgetRingWarm();"), W,
                  "the ring warm is armed by the spot warm, stepped every frame, fed new bases and reset per load");
            Check(c.Contains("RollBaseRings(now);") && r.Contains("m_BaseLanes[m_RingBase] = new List<SkiCustodyRules.WalkLane>(m_RingSteps.Lanes);") &&
                  r.Contains("SkiFrameCost.Ms(t0) >= RingStepMs"), W, "the warm's ring goes where BaseLanes reads it; a step stops at RingStepMs; the day's drop re-warms");
            Check(c.Contains("SkiCustodyRules.SearchRings((range, into) => AddLanesAround(at, true, into, range, LaneSearchKind.BaseRing), wide, out int _);"), W,
                  "a release before the warm still searches its base's ring in its frame");
            Check(!k.Contains("GroomerCenterline.Build(") && k.Contains("Task.Run(() => SkiAreaSpine.Of(outline, top))"), W,
                  "the skier system builds an area's centerline only on a worker");
        }
    }
}
