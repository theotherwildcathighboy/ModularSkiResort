// A trail edit's cost. The trail prop plan's slot test (TrailSurfaceHits) answers as TrailRules.Hits, and the plans stand the same
// props, for less work. The run views keep each trail's terrain samples (TrailGeomCache): TB-GC1..GC4.
// Cases TB-PP1 (every point, the walls and the spine ends included), TB-PP2 (the plans of two maps, bit for bit), TB-PP3 (the work:
// segment tests per plan, and the host's timing as INFO), TB-PP4 (the frame budget: plans and ops of a burst spread so no frame
// spends more than the budget plus one plan or one op, and the queue drains).

using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void PropPlanCostTests()
        {
            List<TrailShape> corwen = PpCorwenMap(), dense = PpDenseMap();
            PpHitsSame(corwen, "a Corwen-size map");
            PpHitsSame(dense, "a dense crossing map");
            PpPlansSame(corwen, "a Corwen-size map", out int segRef, out int segFast, out double msRef, out double msFast, out int props);
            PpPlansSame(dense, "a dense crossing map", out _, out _, out _, out _, out _);
            Check(segFast * 4 < segRef, "TB-PP3", $"the slot tests read {segFast} segments for the map's plans, want under a quarter of {segRef}");
            Console.WriteLine($"INFO  TB-PP3 {corwen.Count} trails, {props} props: slot tests {segRef} -> {segFast} segment(s); one pass of every plan " +
                              $"{msRef:F3} -> {msFast:F3} ms on this host (.NET; the game's Mono runs slower)");
            PpBudget();
            GeomCacheTests(corwen);
        }

        /// <summary>TB-GC: TrailGeomCache. An edit of one trail of the map samples that trail only, and every view equals a full build;
        /// the same shapes as new objects (a rename, a flag) sample none and keep the arrays; a terrain epoch samples every trail and keeps
        /// the arrays whose values did not move; a new terrain at a new epoch gives the new heights; a gone trail is dropped.</summary>
        private static void GeomCacheTests(List<TrailShape> map)
        {
            const string W = "TB-GC";
            Func<float2, float> terrain = p => 1000f - 0.3f * p.y + 5f * (float)Math.Sin(p.x / 37f);
            Func<float2, float> moved = p => terrain(p) + (p.y > 500f ? 2f : 0f);
            var cache = new TrailGeomCache<int>();
            var shapes = map.Select(PpClone).ToList();
            TrailGeom[] Pass(List<TrailShape> ss, int epoch, Func<float2, float> h)
            {
                var got = new TrailGeom[ss.Count];
                cache.Begin();
                for (int i = 0; i < ss.Count; i++)
                {
                    if (ss[i] == null)
                        continue;
                    if (!cache.TryReuse(i, ss[i], epoch, out got[i]))
                        got[i] = cache.Store(i, ss[i], epoch, GcBuild(ss[i], h));
                }
                cache.End();
                return got;
            }
            bool SameAsFull(TrailGeom[] got, List<TrailShape> ss, Func<float2, float> h)
            {
                for (int i = 0; i < ss.Count; i++)
                    if (ss[i] != null && !GcSame(got[i], GcBuild(ss[i], h)))
                        return false;
                return true;
            }
            TrailGeom[] first = Pass(shapes, 0, terrain);
            Check(cache.Built == map.Count && cache.Reused == 0, W + "1", $"the first build samples every trail ({cache.Built} of {map.Count})");

            var edited = shapes.Select(PpClone).ToList();
            edited[4].Pos[7] += new float2(1f, 0f);
            TrailGeom[] second = Pass(edited, 0, terrain);
            Check(cache.Built == 1 && cache.Reused == map.Count - 1, W + "1", $"an edit of one trail samples {cache.Built} trail(s), keeps {cache.Reused}");
            Check(SameAsFull(second, edited, terrain), W + "1", "after the edit every view equals a full build");
            Check(Enumerable.Range(0, map.Count).All(i => i == 4 || (ReferenceEquals(second[i].Ring, first[i].Ring) && ReferenceEquals(second[i].RingY, first[i].RingY))),
                  W + "1", "the trails the edit did not touch keep their ring arrays");

            TrailGeom[] third = Pass(edited.Select(PpClone).ToList(), 0, terrain);
            Check(cache.Built == 0 && Enumerable.Range(0, map.Count).All(i => ReferenceEquals(third[i].Ring, second[i].Ring)), W + "2",
                  $"the same shapes as new objects sample {cache.Built} trail(s) and keep every array");

            TrailGeom[] fourth = Pass(edited, 1, terrain);
            Check(cache.Built == map.Count && Enumerable.Range(0, map.Count).All(i => ReferenceEquals(fourth[i].Ring, third[i].Ring) && ReferenceEquals(fourth[i].RingY, third[i].RingY)),
                  W + "3", $"a terrain epoch samples every trail ({cache.Built}) and keeps the arrays whose values did not move");
            TrailGeom[] fifth = Pass(edited, 2, moved);
            Check(SameAsFull(fifth, edited, moved) && Enumerable.Range(0, map.Count).Any(i => !ReferenceEquals(fifth[i].RingY, fourth[i].RingY)), W + "3",
                  "a new terrain at a new epoch gives the new heights (new height arrays)");

            var gone = edited.ToList();
            gone[2] = null;
            Pass(gone, 2, moved);
            Pass(edited, 2, moved);
            Check(cache.Built == 1, W + "4", $"a trail gone for one rebuild is sampled again when it comes back ({cache.Built})");

            // the host's cost of the views of the map: a full build against an edit of one trail
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int r = 0; r < 20; r++)
                foreach (TrailShape sh in edited)
                    GcBuild(sh, moved);
            double full = sw.Elapsed.TotalMilliseconds / 20.0;
            sw.Restart();
            for (int r = 0; r < 20; r++)
            {
                edited[4].Pos[7] += new float2(r % 2 == 0 ? 0.5f : -0.5f, 0f);
                Pass(edited, 2, moved);
            }
            double one = sw.Elapsed.TotalMilliseconds / 20.0;
            Console.WriteLine($"INFO  TB-GC the views of {map.Count} trails: a full build {full:F3} ms, an edit of one trail {one:F3} ms on this host");
        }

        /// <summary>TrailRunSource.BuildGeom for a corridor trail, on a height function.</summary>
        private static TrailGeom GcBuild(TrailShape s, Func<float2, float> h)
        {
            TrailProfile p = TrailRules.Profile(s, h);
            float2[] ring = RunSourceRules.TrailRing(s);
            float[] y = ring.Select(h).ToArray();
            RunSourceRules.RingFacts(ring, y, out float _, out float _, out float top, out float bottom, out ulong _, out ulong _, out float3 node);
            return new TrailGeom { Profile = p, Ring = ring, RingY = y, RingTop = top, RingBottom = bottom, TopNode = node };
        }

        private static bool GcSame(TrailGeom a, TrailGeom b) =>
            a.Profile.Equals(b.Profile) && a.Ring.SequenceEqual(b.Ring) && a.RingY.SequenceEqual(b.RingY) && a.RingTop == b.RingTop &&
            a.RingBottom == b.RingBottom && a.TopNode.Equals(b.TopNode);

        private static TrailShape PpClone(TrailShape s)
        {
            var c = new TrailShape(s.Count);
            Array.Copy(s.Pos, c.Pos, s.Count);
            Array.Copy(s.Width, c.Width, s.Count);
            Array.Copy(s.Flags, c.Flags, s.Count);
            return c;
        }

        /// <summary>TB-PP4: the placer's frame (SkiRunPropSystem.StepQueue: the ops left from the last frame, then plans, then their ops) with
        /// RunPropDensityRules.MayPlan / MayApply. A measured in-game burst: four plans of 2.4 ms, 15 ops each at 0.22 ms (a frame of
        /// 7.3 ms before); the same with the plans the slot index makes cheap; one plan over the budget alone.</summary>
        private static void PpBudget()
        {
            const double budget = 2.5;
            const string W = "TB-PP4";
            void Run(string what, double[] plans, int opsPerPlan, double opMs, double want)
            {
                double worst = PpBurst(plans, opsPerPlan, opMs, budget, true, out int frames, out bool drained);
                double old = PpBurst(plans, opsPerPlan, opMs, budget, false, out int oldFrames, out _);
                double bound = budget + Math.Max(plans.Max(), opMs);
                Check(drained, W, $"{what}: the queue drains ({frames} frames)");
                Check(worst <= bound + 1e-9 && worst <= want + 1e-9, W, $"{what}: worst frame {worst:F2} ms, want at most {Math.Min(bound, want):F2} (before {old:F2} ms over {oldFrames} frames)");
                Console.WriteLine($"INFO  TB-PP4 {what}: worst frame {old:F2} -> {worst:F2} ms, {oldFrames} -> {frames} frames");
            }
            Run("the r213 burst (4 plans of 2.4 ms, 15 ops each)", new[] { 2.4, 2.4, 2.4, 2.4 }, 15, 0.22, budget + 0.22);
            Run("cheap plans (0.4 ms, 15 ops each)", new[] { 0.4, 0.4, 0.4, 0.4, 0.4, 0.4 }, 15, 0.22, budget + 0.4);
            Run("one plan over the budget", new[] { 0.3, 4.0, 0.3 }, 3, 0.22, 4.0 + 0.3);
            Run("no ops (an edit that moves nothing)", new[] { 1.2, 1.2, 1.2, 1.2 }, 0, 0.22, budget);
        }

        /// <summary>One burst through the placer's frame loop; the worst frame's ms. <paramref name="rules"/> false: the rules before
        /// (a plan while the time spent is under the budget, every op up to the object cap).</summary>
        private static double PpBurst(double[] plans, int opsPerPlan, double opMs, double budget, bool rules, out int frames, out bool drained)
        {
            const int maxOps = 48, maxPlans = 8;
            int next = 0, queuedOps = 0;
            double worst = 0.0, slowest = 0.0;
            frames = 0;
            while ((next < plans.Length || queuedOps > 0) && frames < 1000)
            {
                frames++;
                double spent = 0.0;
                int done = 0;
                int Apply(bool first)
                {
                    int start = done;
                    while (queuedOps > 0 && (rules ? RunPropDensityRules.MayApply(first, done - start, done, maxOps, spent, budget) : done < maxOps))
                    {
                        queuedOps--;
                        done++;
                        spent += opMs;
                    }
                    return done;
                }
                Apply(true);
                if (queuedOps == 0 && next < plans.Length)
                {
                    for (int p = 0; p < maxPlans && next < plans.Length && queuedOps < maxOps &&
                                    (rules ? RunPropDensityRules.MayPlan(p, done, spent, slowest, budget) : p == 0 || spent < budget); p++)
                    {
                        spent += plans[next];
                        slowest = Math.Max(slowest, plans[next]);
                        next++;
                        queuedOps += opsPerPlan;
                    }
                    Apply(false);
                }
                worst = Math.Max(worst, spent);
            }
            drained = next == plans.Length && queuedOps == 0;
            return worst;
        }

        /// <summary>Eleven trails the size of the Corwen resort: 600 to 1200 m, 25 to 60 m wide, two bends each, side by side with gaps of
        /// 0 to 40 m, two of them crossing the others.</summary>
        private static List<TrailShape> PpCorwenMap()
        {
            var rnd = new System.Random(215);
            var map = new List<TrailShape>();
            float x = 0f;
            for (int i = 0; i < 11; i++)
            {
                float w = 25f + (float)rnd.NextDouble() * 35f, len = 600f + (float)rnd.NextDouble() * 600f;
                var a = new float2(x, 0f);
                var b = new float2(x + (float)rnd.NextDouble() * 120f - 60f, len);
                map.Add(PpBent(a, b, w, rnd));
                x += w + (float)rnd.NextDouble() * 40f + 20f;
            }
            map.Add(PpBent(new float2(-50f, 300f), new float2(x, 420f), 30f, rnd));   // two cat tracks across the trails
            map.Add(PpBent(new float2(x, 800f), new float2(-50f, 700f), 15f, rnd));
            return map;
        }

        /// <summary>Forty random trails on one square km, many crossings.</summary>
        private static List<TrailShape> PpDenseMap()
        {
            var rnd = new System.Random(2150);
            var map = new List<TrailShape>();
            for (int i = 0; i < 40; i++)
            {
                var a = new float2((float)rnd.NextDouble() * 1000f, (float)rnd.NextDouble() * 1000f);
                float ang = (float)(rnd.NextDouble() * Math.PI * 2.0), len = 80f + (float)rnd.NextDouble() * 600f;
                map.Add(PpBent(a, a + len * new float2((float)Math.Cos(ang), (float)Math.Sin(ang)), 15f + (float)rnd.NextDouble() * 45f, rnd));
            }
            return map;
        }

        /// <summary>a to b through two side-shifted points, the width varying +-20 % along it.</summary>
        private static TrailShape PpBent(float2 a, float2 b, float w, System.Random rnd)
        {
            float2 d = b - a, n = math.normalizesafe(new float2(-d.y, d.x));
            float2 p1 = math.lerp(a, b, 0.33f) + n * ((float)rnd.NextDouble() * 80f - 40f);
            float2 p2 = math.lerp(a, b, 0.66f) + n * ((float)rnd.NextDouble() * 80f - 40f);
            var parts = new[] { TrailRules.Line(a, p1, w), TrailRules.Line(p1, p2, w), TrailRules.Line(p2, b, w) };
            int count = parts.Sum(p => p.Count) - 2;
            var s = new TrailShape(count);
            int k = 0;
            for (int j = 0; j < parts.Length; j++)
                for (int i = j == 0 ? 0 : 1; i < parts[j].Count; i++, k++)
                {
                    s.Pos[k] = parts[j].Pos[i];
                    s.Width[k] = w * (0.8f + 0.4f * (float)rnd.NextDouble());
                }
            return s;
        }

        /// <summary>TB-PP1: TrailSurfaceHits.Hits == TrailRules.Hits at random points around every trail, on each trail's two walls at the
        /// slot offset and exactly at half the width (the boundary), and far away.</summary>
        private static void PpHitsSame(List<TrailShape> map, string what)
        {
            var hits = new TrailSurfaceHits();
            for (int i = 0; i < map.Count; i++)
                hits.Add(map[i]);
            var rnd = new System.Random(21);
            int differ = 0, tested = 0, inside = 0;
            for (int i = 0; i < map.Count; i++)
            {
                TrailShape s = map[i];
                float4 box = TrailPropRules.Grow(TrailPropRules.SurfaceBox(s), 80f);
                var pts = new List<float2>();
                for (int k = 0; k < 3000; k++)
                    pts.Add(new float2(math.lerp(box.x, box.z, (float)rnd.NextDouble()), math.lerp(box.y, box.w, (float)rnd.NextDouble())));
                for (int k = 0; k < s.Count; k++)
                {
                    float2 t = math.normalizesafe(s.Pos[math.min(k + 1, s.Count - 1)] - s.Pos[math.max(k - 1, 0)]), n = new float2(-t.y, t.x);
                    foreach (float off in new[] { 0f, 0.5f * s.Width[k], 0.5f * s.Width[k] + TrailPropRules.EdgeOutsideM, -0.5f * s.Width[k] })
                        pts.Add(s.Pos[k] + n * off);
                }
                pts.Add(new float2(1e5f, -1e5f));
                foreach (float2 p in pts)
                    for (int j = 0; j < map.Count; j++)
                    {
                        bool want = TrailRules.Hits(map[j], p, 0f, out _);
                        tested++;
                        inside += want ? 1 : 0;
                        if (hits.Hits(j, p) != want)
                            differ++;
                    }
            }
            Check(differ == 0 && inside > 0, "TB-PP1", $"{what}: {differ} of {tested} hit tests differ from TrailRules.Hits ({inside} hits)");
        }

        /// <summary>TB-PP2: every trail's plan (lights + snowmaking, the near trails as the placer picks them, the trail itself included) is the
        /// same with TrailSurfaceHits as with TrailRules.Hits; out: the segments each read and one pass's time.</summary>
        private static void PpPlansSame(List<TrailShape> map, string what, out int segRef, out int segFast, out double msRef, out double msFast,
                                        out int props)
        {
            int flags = TrailRules.FlagSnowmaking | TrailRules.FlagLights;
            var table = map.Select(t => new TrailPropRules.PlanNeighbor { Box = TrailPropRules.SurfaceBox(t) }).ToList();
            var near = new List<List<TrailShape>>();
            for (int i = 0; i < map.Count; i++)
            {
                float4 reach = TrailPropRules.SlotBox(map[i]);
                near.Add(map.Where((t, j) => TrailPropRules.Touches(reach, table[j].Box)).ToList());
            }
            var a = new List<PlacedProp>();
            var b = new List<PlacedProp>();
            var hits = new TrailSurfaceHits();
            int differ = 0, refSegments = 0;
            props = 0;
            for (int i = 0; i < map.Count; i++)
            {
                List<TrailShape> nt = near[i];
                TrailPropRules.Plan(map[i], null, TrailRules.TrailGroomed, flags, 0, 0, 100, p =>
                {
                    foreach (TrailShape t in nt)
                    {
                        refSegments += t.Count - 1;
                        if (TrailRules.Hits(t, p, 0f, out _))
                            return true;
                    }
                    return false;
                }, null, a);
                hits.Clear();
                foreach (TrailShape t in nt)
                    hits.Add(t);
                TrailPropRules.Plan(map[i], null, TrailRules.TrailGroomed, flags, 0, 0, 100, p => PpAny(hits, p), null, b);
                props += a.Count;
                if (a.Count != b.Count || a.Where((q, k) => !PpSame(q, b[k])).Any())
                    differ++;
            }
            Check(differ == 0 && props > 0, "TB-PP2", $"{what}: {differ} of {map.Count} plans differ with TrailSurfaceHits ({props} props)");
            segRef = refSegments;
            segFast = 0;
            // the work of one pass of every plan with the index (Segments counts since its Clear)
            for (int i = 0; i < map.Count; i++)
            {
                hits.Clear();
                foreach (TrailShape t in near[i])
                    hits.Add(t);
                TrailPropRules.Plan(map[i], null, TrailRules.TrailGroomed, flags, 0, 0, 100, p => PpAny(hits, p), null, b);
                segFast += hits.Segments;
            }
            const int reps = 20;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int r = 0; r < reps; r++)
                for (int i = 0; i < map.Count; i++)
                {
                    List<TrailShape> nt = near[i];
                    TrailPropRules.Plan(map[i], null, TrailRules.TrailGroomed, flags, 0, 0, 100, p => nt.Any(t => TrailRules.Hits(t, p, 0f, out _)), null, a);
                }
            msRef = sw.Elapsed.TotalMilliseconds / reps;
            sw.Restart();
            for (int r = 0; r < reps; r++)
                for (int i = 0; i < map.Count; i++)
                {
                    hits.Clear();
                    foreach (TrailShape t in near[i])
                        hits.Add(t);
                    TrailPropRules.Plan(map[i], null, TrailRules.TrailGroomed, flags, 0, 0, 100, p => PpAny(hits, p), null, b);
                }
            msFast = sw.Elapsed.TotalMilliseconds / reps;
        }

        private static bool PpAny(TrailSurfaceHits hits, float2 p)
        {
            for (int j = 0; j < hits.Count; j++)
                if (hits.Hits(j, p))
                    return true;
            return false;
        }

        private static bool PpSame(PlacedProp x, PlacedProp y) =>
            x.Prop == y.Prop && x.X == y.X && x.Z == y.Z && x.FwdX == y.FwdX && x.FwdZ == y.FwdZ && x.S == y.S && x.Slot == y.Slot;
    }
}
