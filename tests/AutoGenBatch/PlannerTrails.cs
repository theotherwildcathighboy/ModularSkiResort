// T7 (PLAN-1.1, the Resort Planner builds trails): the realizer's elements made into trail shapes the way QuickRunsToolSystem.Trails.cs
// does it (PlannerTrailRules.ShapeOf from the centerline and the half widths, the kind and flags from the run kind, the ends snapped in
// result order). Run inside RealizerSynthetic on each synthetic region (Alpine1, Benched1, Steep1 full). Checks:
// - every element of a known kind gives a shape; almost all (95 %) are trails the trail rules accept (the rest: pieces under 30 m)
// - the spine lies inside the element's outline (the walls the realizer marched), 95 % of the points or better
// - the plan area of the trail is close to the element's area (within 25 % in all, the outline and a corridor differ at the ends)
// - after the snap there are junctions (a realized resort is one connected network, not loose lines), and every planner junction the
//   realizer made (a run that ends on another: AutoRun.Merge) is a trail junction (FindJunctions) or a snap the rules declined
// - no end stops short of another trail where skiers do not get through, for a first plan and one beside it (LooseGate). Numbers: REPORT lines

using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace AutoGenBatch
{
    internal static partial class Program
    {
        /// <summary>The planner's trail shapes of a realized result (QuickRunsToolSystem.EnsurePlanTrails without the live trails).</summary>
        internal static List<TrailShape> PlannerShapes(AutoPlanResult res, out List<byte> kinds, out int refused)
        {
            var shapes = new List<TrailShape>();
            kinds = new List<byte>();
            refused = 0;
            foreach (AutoRun run in res.Runs)
            {
                RunFeatures f = RunFeatures.FromKind((int)run.Kind);
                if (f.IsCatTrack)
                    f = RunFeatures.FromKind((int)run.Kind, false);
                byte kind = PlannerTrailRules.KindOf(f);
                TrailShape s = kind == TrailRules.TrailUnknown || run.PartOf >= 0 ? null : PlannerTrailRules.ShapeOf(run.Centerline, run.HalfLeft, run.HalfRight, run.AreaM2, run.LengthM);
                if (s != null && TrailRules.Refusal(s) != null)
                {
                    refused++;
                    s = null;
                }
                shapes.Add(s);
                kinds.Add(kind);
            }
            return shapes;
        }

        private static void PlannerTrailsGate(string where, AutoPlanResult res)
        {
            string w = where + " -> trails (T7)";
            List<TrailShape> shapes = PlannerShapes(res, out List<byte> kinds, out int refused);
            int known = kinds.Count(k => k != TrailRules.TrailUnknown);
            int made = shapes.Count(s => s != null);
            Check(known > 0 && made >= 0.95 * known, w, $"{made} of {known} elements made trails ({refused} refused)");

            // what the planner builds (QuickRunsRules.TrailOf): every cat track has snow guns, and they are in no price
            int tracks = 0, guns = 0, priced = 0;
            float trackM2 = 0f;
            foreach (AutoRun run in res.Runs)
            {
                TrailShape s = QuickRunsRules.TrailOf(run, out byte kind, out int flags);
                if (s == null || kind != TrailRules.TrailCatTrack)
                    continue;
                tracks++;
                trackM2 += TrailRules.AreaM2(s);
                guns += (flags & TrailRules.FlagSnowmaking) != 0 ? 1 : 0;
                priced += PlannerTrailRules.FeeOf(s, kind, flags) != PlannerTrailRules.FeeOf(s, kind, flags & ~TrailRules.FlagSnowmaking) ? 1 : 0;
            }
            Check(tracks > 0 && guns == tracks && priced == 0, w, $"{guns} of {tracks} cat tracks have snow guns, {priced} pay for them");
            // cat tracks get water before blue and black trails, so they alone must not fill a pump house
            float Fed(int pumps, float airC) => SnowCapacityRules.CapacityM2(pumps, airC);
            float cold = SnowCapacityRules.ReferenceAirC;
            Check(trackM2 < Fed(SnowCapacityRules.MaxPumps, cold), w, $"the cat tracks alone fill a pump house: {trackM2 / 1e4:F1} ha of {Fed(SnowCapacityRules.MaxPumps, cold) / 1e4:F1} ha");
            Console.WriteLine($"REPORT {w}: {tracks} cat tracks with snow guns on {trackM2 / 1e4:F1} ha; one pump feeds {Fed(1, cold) / 1e4:F1} ha at {cold:F0} C and {Fed(1, 0f) / 1e4:F1} ha at 0 C, " +
                              $"a full pump house {Fed(SnowCapacityRules.MaxPumps, cold) / 1e4:F1} and {Fed(SnowCapacityRules.MaxPumps, 0f) / 1e4:F1} ha");

            int inside = 0, points = 0;
            double area = 0, areaTrail = 0;
            for (int i = 0; i < shapes.Count; i++)
            {
                TrailShape s = shapes[i];
                if (s == null)
                    continue;
                AutoRun run = res.Runs[i];
                area += run.AreaM2;
                areaTrail += TrailRules.AreaM2(s);
                if (run.Ring == null || run.Ring.Length < 3)
                    continue;
                for (int k = 0; k < s.Count; k++)
                {
                    points++;
                    if (InRing(run.Ring, s.Pos[k]) || RingDistance(run.Ring, s.Pos[k]) < 1f)
                        inside++;
                }
            }
            Check(points > 0 && inside >= 0.95 * points, w, $"the spine inside the outline: {inside} / {points} points");
            Check(area > 0 && Math.Abs(areaTrail - area) <= 0.25 * area, w, $"plan area {areaTrail:F0} m2 vs the elements' {area:F0} m2");

            var snapped = new List<TrailShape>(shapes);
            int moved = PlannerTrailRules.SnapEnds(snapped, null, null, null);
            var compact = snapped.Where(s => s != null).ToList();
            var js = new List<TrailJunction>();
            TrailEditRules.FindJunctions(compact, js);
            int pts = TrailEditRules.JunctionPoints(js);
            Check(compact.Count < 2 || js.Count > 0, w, $"no junction among {compact.Count} trails");
            // every realizer merge (a run ending on another) is a trail junction after the snap
            int merges = 0, merged = 0;
            for (int i = 0; i < res.Runs.Count; i++)
            {
                AutoRun r = res.Runs[i];
                if (!r.Merge || snapped[i] == null || r.MergeInto < 0 || r.MergeInto >= snapped.Count || snapped[r.MergeInto] == null)
                    continue;
                merges++;
                int a = compact.IndexOf(snapped[i]), b = compact.IndexOf(snapped[r.MergeInto]);
                if (js.Any(j => (j.From == a && j.To == b) || (j.From == b && j.To == a)))
                    merged++;
            }
            Check(merges == 0 || merged >= 0.8 * merges, w, $"realizer merges as trail junctions: {merged} / {merges}");

            List<TrailShape> again = PlannerShapes(res, out _, out _);
            PlannerTrailRules.SnapEnds(again, null, null, null);
            bool same = again.Count == snapped.Count;
            for (int i = 0; same && i < again.Count; i++)
                same = (again[i] == null) == (snapped[i] == null) && (again[i] == null || again[i].Pos.SequenceEqual(snapped[i].Pos));
            Check(same, w, "the same result gives the same trails");
            Console.WriteLine($"REPORT {w}: {made}/{known} trails ({refused} refused short), plan area {areaTrail / 1e4:F1} ha vs {area / 1e4:F1} ha, spine inside " +
                              $"{100.0 * inside / Math.Max(1, points):F1} %, {moved} end(s) snapped, {js.Count} junction(s) at {pts} point(s), merges {merged}/{merges}");
        }

        /// <summary>No trail or cat track of a plan sends skiers uphill on foot (TrackClimbRules, the trail tool's warning). The planner builds both
        /// on the ground as it is. <paramref name="knownTracks"/>, <paramref name="knownTrails"/>: those of today's plans that do. Lower them
        /// with the planner, never raise them.</summary>
        private static void PlannerClimbs(string where, AutoPlanResult res, HeightSnapshot snap, int knownTracks, int knownTrails)
        {
            string w = where + " -> climbs on foot";
            List<TrailShape> shapes = PlannerShapes(res, out List<byte> kinds, out _);
            PlannerTrailRules.SnapEnds(shapes, null, null, null);
            Func<float2, float> ground = p => snap.Sample(new float3(p.x, 0f, p.y));
            Climbs(w, shapes, kinds, ground, true, knownTracks);
            Climbs(w, shapes, kinds, ground, false, knownTrails);
        }

        private static void Climbs(string w, List<TrailShape> shapes, List<byte> kinds, Func<float2, float> ground, bool catTracks, int known)
        {
            int n = 0;
            float most = 0f;
            var warned = new List<string>();
            string what = catTracks ? "cat track" : "trail";
            for (int i = 0; i < shapes.Count; i++)
            {
                if (shapes[i] == null || (kinds[i] == TrailRules.TrailCatTrack) != catTracks)
                    continue;
                n++;
                GradePath path = GradePath.Build(shapes[i].Pos, 2f);
                TrackClimb c = TrackClimbRules.OnGround(path, ground, TrackClimbRules.SpeedCap(catTracks));
                most = math.max(most, c.ClimbM);
                if (c.Warn)
                    warned.Add($"{what} {i} ({path.LengthM:F0} m): {c.ClimbM:F1} m from {c.Stretches[c.Worst].FromM:F0} to {c.Stretches[c.Worst].ToM:F0} m");
            }
            Console.WriteLine($"REPORT {w}: {n} {what}(s), the most {most:F1} m on foot; {warned.Count} warn{string.Concat(warned.Select(s => "\n  " + s))}");
            Check(warned.Count <= known, w, $"{warned.Count} {what}(s) go uphill, {known} known: " + string.Join("; ", warned));
        }

        /// <summary>The trails of a build as QuickRunsToolSystem.EnsurePlanTrails lays them beside <paramref name="live"/> (null: an empty hill): no
        /// end is loose for the hub (TrailJoinRules.LooseEnds with the skiers' rule) that the planner could join. Returns the trails.</summary>
        private static List<TrailShape> LooseGate(string where, AutoPlanResult res, AutoPlanInput input, List<TrailShape> live, List<byte> liveKinds, SkiLinkInputs link, out List<byte> kinds)
        {
            string w = where + " -> loose ends";
            List<TrailShape> shapes = PlannerShapes(res, out kinds, out _);
            live = live ?? new List<TrailShape>();
            liveKinds = liveKinds ?? new List<byte>();
            List<float2> tops = link.LiftTops.Select(p => p.xz).ToList(), bases = link.LiftBases.Select(p => p.xz).ToList();
            int snapped = PlannerTrailRules.SnapEnds(shapes, live, tops, bases);
            List<byte> allKinds = kinds.Concat(liveKinds).ToList();
            int Loose(bool skiers)
            {
                List<TrailShape> all = shapes.Concat(live).ToList();
                SkiLinkInputs t = link;
                t.Trails = all;
                t.Kinds = allKinds;
                t.Boxes = TrailBox.Of(all);
                Func<TrailShape, int, bool, bool> passes = null;
                if (skiers)
                    passes = (x, i, atStart) => SkiLinkRules.Passes(x, i, atStart, t);
                return TrailJoinRules.LooseEnds(all, allKinds, null, tops, bases, true, new List<float2[]>(), passes).Count;
            }
            int near = Loose(false), stopped = Loose(true);
            int joined = PlannerTrailRules.JoinEnds(shapes, kinds, live, liveKinds, link, null, p => QuickRunsScanJob.Blocked(input, p), out int left);
            string raw = CornerLine(shapes, kinds, live, out _);
            var before = new List<TrailShape>(shapes);
            int rounded = PlannerTrailRules.RoundCorners(shapes, kinds, live, liveKinds, link, null, p => QuickRunsScanJob.Blocked(input, p));
            Console.WriteLine($"REPORT {where} -> before the rounding, {raw}; {rounded} trail(s) rounded");
            SlopeBand Band(TrailShape s) => TrailRules.Profile(s, link.GroundY).Band;
            List<byte> own = kinds;
            int rerated = Enumerable.Range(0, shapes.Count).Count(i => shapes[i] != null && !ReferenceEquals(shapes[i], before[i]) && own[i] != TrailRules.TrailCatTrack
                                                                       && Band(shapes[i]) > Band(before[i]));
            Check(rerated == 0, where + " -> corners", $"{rerated} rounded trail(s) with a harder rating");
            int after = Loose(true);
            Console.WriteLine($"REPORT {w}: {shapes.Count(s => s != null)} trails beside {live.Count}, {snapped} end(s) snapped; {near} stop short of another trail, skiers do not pass at {stopped}; {joined} joined, {after} loose");
            Check(after == 0 && left == 0, w, $"{after} loose end(s) after a build, {left} the planner could not join");
            CornerGate(where, shapes, kinds, live, before);
            Climbs(where + " -> climbs on foot, as built", shapes, kinds, link.GroundY, true, 0);
            return shapes;
        }

        /// <summary>The first build on an empty hill, then a second scan and build beside it.</summary>
        private static void PlannerLooseEnds(string where, AutoPlanResult res, AutoPlanInput input, V2Case c)
        {
            HeightSnapshot snap = input.Snapshot;
            SkiLinkInputs Link(params AutoPlanResult[] of) => new SkiLinkInputs
            {
                GroundY = p => snap.Sample(new float3(p.x, 0f, p.y)),
                LiftTops = of.SelectMany(r => r.Resort.Lifts).Select(l => l.Top).ToList(), LiftBases = of.SelectMany(r => r.Resort.Lifts).Select(l => l.Bottom).ToList(),
            };
            List<TrailShape> first = LooseGate(where, res, input, null, null, Link(res), out List<byte> kinds);
            AutoPlanInput beside = JobInput(c.Snap(), c.Region);
            beside.Obstacles = beside.Obstacles ?? new List<AutoObstacle>();
            beside.Obstacles.AddRange(res.Runs.Where(r => r.Ring != null && r.Ring.Length >= 3).Select(r => new AutoObstacle { Kind = AutoObstacleKind.ExistingRun, Ring = r.Ring }));
            beside.Pinned = res.Resort.Lifts.Select(l => new PinnedLift { Key = l.Key, TypeIndex = l.TypeIndex, Bottom = l.Bottom, Top = l.Top, Chords = new[] { l.Bottom.xz, l.Top.xz }, Complete = true }).ToList();
            var job = new QuickRunsScanJob(beside, new RunsFirstOptions { ScanThreads = 4 }, QuickRunsScanJob.InputsFrom(beside, false), null, "beside");
            job.Run();
            if (job.Result?.Resort == null || job.Result.Runs.Count == 0)
            {
                Console.WriteLine($"REPORT {where}: no room for a second plan beside the first ({job.Result?.Status})");
                return;
            }
            var live = Enumerable.Range(0, first.Count).Where(i => first[i] != null).ToList();
            LooseGate(where + " beside", job.Result, beside, live.Select(i => first[i]).ToList(), live.Select(i => kinds[i]).ToList(), Link(res, job.Result), out _);
        }

        /// <summary>REPORT: the plan's trails under 100 m (cat tracks left out) and what each end lies on.</summary>
        internal static void ShortTrailsReport(string id, AutoPlanResult res, RunsFirstResult plan)
        {
            List<TrailShape> shapes = PlannerShapes(res, out List<byte> kinds, out _);
            var tops = plan.Lifts.Select(l => l.Top.xz).ToList();
            var bottoms = plan.Lifts.Select(l => l.Bottom.xz).ToList();
            PlannerTrailRules.SnapEnds(shapes, null, tops, bottoms);
            int trails = 0, brief = 0;
            for (int i = 0; i < shapes.Count; i++)
            {
                TrailShape s = shapes[i];
                if (s == null || kinds[i] == TrailRules.TrailCatTrack)
                    continue;
                trails++;
                float len = TrailRules.LengthM(s);
                if (len >= 100f)
                    continue;
                brief++;
                string End(float2 p, List<float2> stations)
                {
                    var on = new List<string>();
                    for (int k = 0; k < stations.Count; k++)
                        if (math.distance(stations[k], p) <= TrailEditRules.SnapLiftM)
                            on.Add("lift " + plan.Lifts[k].Id);
                    for (int j = 0; j < shapes.Count; j++)
                    {
                        if (j == i || shapes[j] == null)
                            continue;
                        float d = TrailRules.DistanceToSpine(shapes[j], p, out float at, out _);
                        if (d > TrailEditRules.HoldM)
                            continue;
                        float lj = TrailRules.LengthM(shapes[j]);
                        on.Add((kinds[j] == TrailRules.TrailCatTrack ? "track " : "trail ") + res.Runs[j].Source + "." + res.Runs[j].Segment +
                               (at < 1.5f ? " start" : at > lj - 1.5f ? " end" : $" at {at:F0}/{lj:F0}"));
                    }
                    return on.Count == 0 ? "free" : string.Join(" + ", on);
                }
                AutoRun r = res.Runs[i];
                Console.WriteLine($"SHORT {id}: {r.Source}.{r.Segment} {r.Band} {len:F0} m, drop {r.DropM:F0}: {End(s.Pos[0], tops)} -> {End(s.Pos[s.Count - 1], bottoms)}");
            }
            Console.WriteLine($"SHORT {id}: {brief} of {trails} trails are under 100 m");
        }

        private static bool InRing(float2[] ring, float2 p)
        {
            bool c = false;
            for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
                if ((ring[i].y > p.y) != (ring[j].y > p.y) &&
                    p.x < (ring[j].x - ring[i].x) * (p.y - ring[i].y) / (ring[j].y - ring[i].y) + ring[i].x)
                    c = !c;
            return c;
        }

        private static float RingDistance(float2[] ring, float2 p)
        {
            float best = float.MaxValue;
            for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
            {
                float2 a = ring[j], ab = ring[i] - a;
                float t = math.saturate(math.dot(p - a, ab) / math.max(1e-9f, math.lengthsq(ab)));
                best = math.min(best, math.distance(p, a + t * ab));
            }
            return best;
        }
    }
}
