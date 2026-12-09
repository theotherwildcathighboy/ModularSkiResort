// Rail as a planner obstacle (r36, docs critic 2026-12-09: the Resort Planner laid trails and lifts across a rail line). The pure rules
// (PlanGeometry.RailAtGrade, RailRings, ClearanceOf, BlocksTracks) and one fixture: a rail line straight across the ft5-r1 region on the
// MountainVillage heightmap. The plan without the line crosses it (the fixture bites). With the line as AutoObstacleKind.Rail obstacles,
// no run or cat track comes near it and (r41) no station lot comes within RailClearanceM of it. A lift line may span it (reported,
// like a lift over water; real lifts cross rail).

using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace AutoGenBatch
{
    internal static partial class Program
    {
        private static void RailTests()
        {
            // The rules
            {
                const string w = "Rail rules";
                Check(PlanGeometry.RailAtGrade(false, float2.zero, false), w, "a track with no Elevation is not at grade");
                Check(!PlanGeometry.RailAtGrade(true, new float2(-8f, -9f), true), w, "a tunnel (both ends under ground, Tunnel flag) counts as at grade");
                Check(PlanGeometry.RailAtGrade(true, new float2(-2f, -3f), false), w, "a cut without the Tunnel flag is not at grade (vanilla's tunnel test)");
                Check(!PlanGeometry.RailAtGrade(true, new float2(PlanGeometry.RailRaisedM, 12f), false), w, "a bridge (both ends raised) counts as at grade");
                Check(PlanGeometry.RailAtGrade(true, new float2(0.5f, 9f), false), w, "a ramp (one end on the ground) is not at grade");
                Check(PlanGeometry.ClearanceOf(AutoObstacleKind.Rail, AutoDensity.Normal) == PlanGeometry.RailClearanceM, w, "rail clearance");
                Check(PlanGeometry.BlocksTracks(AutoObstacleKind.Rail) && PlanGeometry.BlocksTracks(AutoObstacleKind.Unowned) &&
                      !PlanGeometry.BlocksTracks(AutoObstacleKind.Surface) && !PlanGeometry.BlocksTracks(AutoObstacleKind.ExistingRun), w,
                      "cat tracks keep clear of rail and unowned tiles only");
                var rings = new List<float2[]>();
                PlanGeometry.RailRings(new float2(0, 0), new float2(33, 0), new float2(67, 0), new float2(100, 0), 100f, 4f, rings);
                Check(rings.Count == (int)math.ceil(100f / PlanGeometry.RailStepM) && rings.All(r => r.Length == 4), w, $"{rings.Count} quads for 100 m");
                bool covers = Enumerable.Range(0, 101).All(x => rings.Any(r => GradeRaster.Inside(r, new float2(x + 0.01f, 3.9f)) || GradeRaster.Inside(r, new float2(x - 0.01f, 3.9f))));
                Check(covers && !rings.Any(r => GradeRaster.Inside(r, new float2(50f, 4.2f))), w, "the quads are the track's width along the whole line");
                rings.Clear();
                PlanGeometry.RailRings(new float2(0, 0), new float2(0, 0), new float2(0, 0), new float2(10, 0), float.NaN, 0f, rings);
                Check(rings.Count == 1 && math.abs(rings[0][0].y - PlanGeometry.RailHalfWidthFallbackM) < 1e-3f, w, "no width read: the fallback half width");
                // r41: a station lot keeps RailClearanceM from the track: the lot disc (half diagonal r) plus the clearance from the quads
                rings.Clear();
                PlanGeometry.RailRings(new float2(0, 0), new float2(33, 0), new float2(67, 0), new float2(100, 0), 100f, 4f, rings);
                float2[][] rail = rings.ToArray();
                float r = PlanGeometry.StationHalfDiagonalOf(1);   // a detachable lot, 17.9 m
                Check(PlanGeometry.LotClearOfRail(new float2(50f, 0f), r, null), w, "no rail: every lot is clear");
                Check(!PlanGeometry.LotClearOfRail(new float2(50f, 0f), r, rail), w, "a lot centered on the track is not clear");
                Check(!PlanGeometry.LotClearOfRail(new float2(50f, 4f + r + PlanGeometry.RailClearanceM - 0.5f), r, rail), w, "a lot 0.5 m inside the clearance is not clear");
                Check(PlanGeometry.LotClearOfRail(new float2(50f, 4f + r + PlanGeometry.RailClearanceM + 0.5f), r, rail), w, "a lot 0.5 m past the clearance is clear");
                Check(!PlanGeometry.LotClearOfRail(new float2(-r - 1f, 0f), r, rail) && PlanGeometry.LotClearOfRail(new float2(-r - PlanGeometry.RailClearanceM - 1f, 0f), r, rail),
                      w, "the track's end keeps the clearance too");
            }

            // The fixture: ft5-r1 (RealizerTests "Realizer rescan ft5-r1") with a rail line from the middle of its west side to the middle of its east side
            {
                const string w = "Rail fixture ft5-r1";
                if (!Heightmap.TryOpen("MountainVillage", out HeightmapFile hf, out string why))
                {
                    Console.WriteLine($"SKIP {w}: {why}");
                    return;
                }
                float2[] ring = { new float2(3372, -1943), new float2(3462, -3193), new float2(6386, -2246), new float2(6244, -1083) };
                float2 r0 = 0.5f * (ring[0] + ring[1]) - new float2(200f, 0f), r1 = 0.5f * (ring[2] + ring[3]) + new float2(200f, 0f);
                HeightSnapshot snap = Heightmap.Snapshot(hf, ring);

                AutoPlanInput bare = RealizerHost.InputOf(snap, ring);
                RunsFirstOptions options = RunsFirstOptions.ForDensity(bare.Knobs.Density);
                var before = new QuickRunsScanJob(bare, options, QuickRunsScanJob.InputsFrom(bare, false), null, "rail-before");
                before.Run();
                Check(before.Result != null && before.Result.Status == AutoPlanStatus.Ok, w, $"the plan without rail has no result ({before.Result?.Status})");
                if (before.Result == null || before.Plan == null)
                    return;
                int runsAcross = before.Result.Runs.Count(r => r.Ring != null && Crosses(r.Ring, r0, r1));
                int liftsAcross = before.Plan.Plan.Lifts.Count(l => SegmentsCross(l.Bottom.xz, l.Top.xz, r0, r1));
                Console.WriteLine($"REPORT {w}: without rail {before.Result.Runs.Count} areas ({runsAcross} across the line), {before.Plan.Plan.Lifts.Count} lifts ({liftsAcross} across)");
                Check(runsAcross + liftsAcross > 0, w, "the plan without rail does not cross the line: the fixture cannot bite");

                AutoPlanInput withRail = RealizerHost.InputOf(snap, ring);
                var quads = new List<float2[]>();
                float2 d = r1 - r0;
                PlanGeometry.RailRings(r0, r0 + d / 3f, r0 + 2f * d / 3f, r1, math.length(d), 4f, quads);
                withRail.Obstacles = quads.Select(q => new AutoObstacle { Kind = AutoObstacleKind.Rail, Ring = q }).ToList();
                var job = new QuickRunsScanJob(withRail, options, QuickRunsScanJob.InputsFrom(withRail, false), null, "rail-after");
                job.Run();
                Check(job.Result != null && job.Result.Status == AutoPlanStatus.Ok && job.Result.Runs.Count > 0, w, $"the plan with rail has no result ({job.Result?.Status})");
                if (job.Result == null || job.Plan == null)
                    return;
                float need = PlanGeometry.RailClearanceM;
                int near = 0;
                foreach (AutoRun r in job.Result.Runs.Where(r => r.Ring != null && r.Ring.Length >= 3))
                {
                    bool clear = !Crosses(r.Ring, r0, r1) && withRail.Obstacles.All(o =>
                        PlanGeometry.RingDistance(r.Ring, o.Ring, need, out _, out _, out _, out _) >= need - 0.01f &&
                        !o.Ring.Any(p => GradeRaster.Inside(r.Ring, p)) && !r.Ring.Any(p => GradeRaster.Inside(o.Ring, p)));
                    if (!clear)
                        near++;
                }
                Check(near == 0, w, $"{near} planned area(s) cross the rail line or come within {need} m of the track");
                // A lift line may span the line (an aerial crossing, like water: the planner blocks cells, not chords; real lifts cross rail).
                // r41: its stations' whole lots may not reach it: each lot (the disc of its type's half diagonal around the station) keeps the
                // track's half width and RailClearanceM from the line. r36 kept only the station centers 7 m off (the cell gap): a lot on the track.
                int lifts = job.Plan.Plan.Lifts.Count(l => SegmentsCross(l.Bottom.xz, l.Top.xz, r0, r1));
                float endNear = job.Plan.Plan.Lifts.SelectMany(l => new[] { l.Bottom.xz, l.Top.xz }).Select(p => SegmentDistance(p, r0, r1)).DefaultIfEmpty(float.MaxValue).Min();
                float2[][] railRings = quads.ToArray();
                var onRail = new List<string>();
                foreach (RunsFirstResult.Lift l in job.Plan.Plan.Lifts)
                {
                    float lotR = PlanGeometry.StationHalfDiagonalOf(RunsFirstRealizer.TypeIndexOf(l.Type));
                    foreach (var (end, p) in new[] { ("bottom", l.Bottom.xz), ("top", l.Top.xz) })
                        if (!PlanGeometry.LotClearOfRail(p, lotR, railRings) || SegmentDistance(p, r0, r1) < 4f + lotR + need - 0.01f)
                            onRail.Add($"lift {l.Id} {end} {SegmentDistance(p, r0, r1):F1} m (lot half diagonal {lotR:F1} m)");
                }
                Check(onRail.Count == 0, w, $"{onRail.Count} planned station lot(s) on or within {need} m of the rail track: {string.Join("; ", onRail)}");
                Console.WriteLine($"REPORT {w}: nearest lift end {endNear:F0} m from the line, {onRail.Count} lot(s) on the track");
                Console.WriteLine($"REPORT {w}: with rail {job.Result.Runs.Count} areas, {job.Plan.Plan.Lifts.Count} lifts, {near} near the line, {lifts} lift(s) across; " +
                                  QuickRunsScanJob.InputsText(withRail, QuickRunsScanJob.InputsFrom(withRail, false)));
            }
        }

        /// <summary>The ring's outline crosses the segment a-b, or holds a point of it.</summary>
        private static bool Crosses(float2[] ring, float2 a, float2 b)
        {
            for (int i = 0; i < ring.Length; i++)
                if (SegmentsCross(ring[i], ring[(i + 1) % ring.Length], a, b))
                    return true;
            return GradeRaster.Inside(ring, a) || GradeRaster.Inside(ring, b);
        }

        private static float SegmentDistance(float2 p, float2 a, float2 b)
        {
            float2 ab = b - a;
            float t = math.saturate(math.dot(p - a, ab) / math.max(1e-6f, math.dot(ab, ab)));
            return math.distance(p, a + t * ab);
        }

                private static bool SegmentsCross(float2 p, float2 q, float2 a, float2 b)
        {
            static float Side(float2 o, float2 u, float2 v) => (u.x - o.x) * (v.y - o.y) - (u.y - o.y) * (v.x - o.x);
            float d1 = Side(a, b, p), d2 = Side(a, b, q), d3 = Side(p, q, a), d4 = Side(p, q, b);
            return d1 * d2 < 0f && d3 * d4 < 0f;
        }
    }
}
