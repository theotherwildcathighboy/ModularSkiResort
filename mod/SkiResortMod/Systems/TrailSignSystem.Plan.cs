// T336 (import slot 2026-12-04, docs/research/1.1/IMPORT-SLOT-REPORT.md findings 1-3): the re-plan of TrailSignSystem, off the main
// thread, after the inputs settle, with the obstacles.
//   * SETTLE: after a load the catalog rates the trails one by one, so the input hash moved eight times in ~5 s and each move re-planned
//     (34-44 ms on the main thread each, 8 re-stands). TrailSignRules.Settle waits until the hash held SettleChecks checks (or
//     MaxWaitChecks after the first change): one plan per settled change.
//   * WORKER: the main thread gathers the plan's inputs into a PlanJob (trails with their band, grade and name, lift rows, line chords,
//     stations, obstacles; StartPlan), a thread-pool task runs the pure plans on that copy (TrailSignRules.Plan, JunctionSignRules.Plan,
//     DropReplaced, Unsigned; RunPlan), and the main thread applies the result in the first update after it finished (ApplyPlan: the
//     per-trail keys, the re-stands, the log). One job at a time; a change during a job is planned after it. The worker reads only the
//     job's own lists, the trail shapes (TrailSystem builds a new TrailShape per change and never writes one it handed out) and the terrain
//     heights (TerrainHeightData: TerrainSystem's persistent CPU height arrays, reallocated only while a map loads; OnGamePreload and
//     OnDestroy wait for a running job first, DropPlan). A worker exception reaches the main thread at apply and takes the usual "!!!" path.
//   * OBSTACLES (CollectObstacles): the static object search tree (Game.Objects.SearchSystem, synchronous read: the glade census idiom)
//     within ObstacleReachM of every trail end and lift station, where every signpost, board and gantry stands. Trees (BoundsMask.IsTree)
//     by their trunk point; buildings by their footprint (Transform + ObjectGeometryData bounds, an oriented rectangle); other visible
//     objects (NormalLayers, at least 0.4 m tall: snow guns, masts, benches, fences) by their bounds. Overridden objects (hidden) and our
//     own never-saved props (LivePath) are skipped.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;
using Colossal.Collections;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Buildings;
using Game.Common;
using Game.Prefabs;
using Game.Routes;
using Game.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailSignSystem
    {
        private const float ObstacleMinHeightM = 0.4f;   // flatter objects (decals, surfaces) block no sign
        private const float PropMaxHalfM = 40f;          // a non-building object wider than 80 m is landscape, not a sign's obstacle

        /// <summary>One plan's inputs and results. Fresh per plan: the main thread never touches it while the worker runs.</summary>
        private sealed class PlanJob
        {
            public ulong Hash;
            public readonly List<SignTrail> Trails = new List<SignTrail>();
            public readonly List<Entity> Entities = new List<Entity>();
            public readonly List<float2> Stations = new List<float2>(), Tops = new List<float2>();
            public readonly List<float4> Lines = new List<float4>();
            public readonly List<SignLift> Lifts = new List<SignLift>();
            public readonly List<Entity> LiftBases = new List<Entity>(), LiftTops = new List<Entity>();
            public readonly List<string> TrailNames = new List<string>();
            public GradeScheme Scheme;
            public bool Names, Gantries, Boards;
            public TerrainHeightData Heights;
            public readonly SignObstacles Obstacles = new SignObstacles();
            public readonly List<SignSpot> Spots = new List<SignSpot>();
            public readonly SignPlanOut Report = new SignPlanOut();
            public readonly JunctionPlanOut Junctions = new JunctionPlanOut();
            public double GatherMs, WorkMs;
            public Exception Error;
        }

        private PlanJob m_Job;
        private Task m_Task;
        private PlanSettle m_Settle;
        private Game.Objects.SearchSystem m_ObjectSearch;
        private int m_PlanLines;

        /// <summary>A plan is running on the worker (dev / bridge).</summary>
        public bool Planning => m_Task != null;

        /// <summary>Waits for a running job (at most a few hundred ms) and forgets it and the settle state. Never throws.</summary>
        private void DropPlan()
        {
            Task t = m_Task;
            m_Task = null;
            m_Job = null;
            m_Settle = default;
            if (t == null)
                return;
            try
            {
                t.Wait(5000);
            }
            catch (Exception)
            {
                // the job's own error is in the job, which is dropped
            }
        }

        private void CheckInputs()
        {
            if (m_Task != null)
                return;   // one plan at a time: the first check after it applied sees any newer change
            IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
            ulong h = InputHash(trails);
            if (!TrailSignRules.Settle(ref m_Settle, h))
                return;
            TerrainHeightData heights = m_Terrain.GetHeightData();
            if (!heights.isCreated)
            {
                m_Settle.Planned = 0;   // the gantries' fall check reads the terrain: plan once it is there
                return;
            }
            StartPlan(trails, heights, h);
        }

        /// <summary>Gathers the inputs on the main thread and starts the worker.</summary>
        private void StartPlan(IReadOnlyList<TrailSystem.Entry> trails, TerrainHeightData heights, ulong hash)
        {
            long t0 = Stopwatch.GetTimestamp();
            var job = new PlanJob { Hash = hash, Scheme = DisplayState.Scheme, Heights = heights, Names = JunctionSignSeam.NamesAvailable };
            for (int i = 0; i < trails.Count; i++)
            {
                TrailSystem.Entry e = trails[i];
                int band = -1;
                float grade = 0f;
                bool known = m_Catalog.TryGetRow(e.Entity, out SkiRunCatalogSystem.RunRow row);
                if (known && row.Band >= 0)
                {
                    band = row.Band;
                    grade = row.GradePct;
                }
                job.Trails.Add(new SignTrail { Shape = e.Shape, Kind = e.Trail.m_Kind, Flags = e.Trail.m_Flags, Band = band, GradePct = grade });
                job.Entities.Add(e.Entity);
                if (job.Names)
                    job.TrailNames.Add(known ? row.Name : null);
            }
            m_Trails.LiftStations(m_Tops, m_Bottoms);
            job.Tops.AddRange(m_Tops);
            job.Stations.AddRange(m_Tops);
            job.Stations.AddRange(m_Bottoms);
            CollectLifts(job);   // T324: the lift rows and the line chords
            // T325 (DECISIONS 770): no gantry without names; the T7 signposts keep the decision points
            job.Gantries = JunctionSignRules.GantriesOn(job.Names,
                m_PrefabByName.ContainsKey(JunctionSignRules.Gantry18) || m_PrefabByName.ContainsKey(JunctionSignRules.Gantry24));
            job.Boards = m_PrefabByName.ContainsKey(job.Names ? JunctionSignRules.Board : JunctionSignRules.BoardPlain);
            CollectObstacles(job);
            job.GatherMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            m_Job = job;
            m_Task = Task.Run(() => RunPlan(job));
        }

        /// <summary>The worker: the pure plans on the job's copy. Never throws (the error goes to the job).</summary>
        private static void RunPlan(PlanJob job)
        {
            long t0 = Stopwatch.GetTimestamp();
            try
            {
                // wave 4: lift tops are decision points; T324: the lift lines push signposts and boards off them; T336: so do the obstacles
                TrailSignRules.Plan(job.Trails, job.Stations, job.Tops, job.Lines, job.Scheme, job.Spots, job.Report, job.Obstacles);
                TerrainHeightData h = job.Heights;
                Func<float2, float> height = null;
                if (h.isCreated)
                    height = p => TerrainUtils.SampleHeight(ref h, new float3(p.x, 0f, p.y));
                JunctionSignRules.Plan(job.Trails, job.Report.Decisions, job.Lifts, job.Lines, job.Stations, job.Scheme, job.Names,
                    job.Names ? job.TrailNames : null, height, job.Gantries, job.Boards, job.Junctions, job.Obstacles);
                // the T7 signposts a gantry replaces and the poles / markers by a gantry or a board go
                JunctionSignRules.DropReplaced(job.Spots, job.Junctions);
                JunctionSignRules.Unsigned(job.Trails, job.Report.Decisions, job.Spots, job.Junctions);
            }
            catch (Exception e)
            {
                job.Error = e;
            }
            job.WorkMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
        }

        /// <summary>The first update after the worker finished: the result becomes the system's plan and the changed trails, gantries and
        /// boards are queued (the T324 diff).</summary>
        private void ApplyPlan()
        {
            PlanJob job = m_Job;
            m_Job = null;
            m_Task = null;
            if (job == null)
                return;
            if (job.Error != null)
                ExceptionDispatchInfo.Capture(job.Error).Throw();
            long start = Stopwatch.GetTimestamp();
            m_PlanTrails.Clear();
            m_PlanTrails.AddRange(job.Trails);
            m_PlanEntities.Clear();
            m_PlanEntities.AddRange(job.Entities);
            m_Spots.Clear();
            m_Spots.AddRange(job.Spots);
            m_Lifts.Clear();
            m_Lifts.AddRange(job.Lifts);
            m_LiftBases.Clear();
            m_LiftBases.AddRange(job.LiftBases);
            m_LiftTops.Clear();
            m_LiftTops.AddRange(job.LiftTops);
            m_PlanOut = job.Report;
            m_Junctions = job.Junctions;
            m_PlanLines = job.Lines.Count;
            Restand(job.Scheme, out int changed, out int gone, out int queued, out int jQueued, out int jGone);
            double applyMs = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
            Plans++;
            SignPlanOut r = m_PlanOut;
            JunctionPlanOut j = m_Junctions;
            if (jQueued > 0 || jGone > 0 || r.MovedForLifts > 0 || r.DroppedForLifts > 0 || r.MovedForObstacles > 0 || r.DroppedForObstacles > 0 ||
                j.Unsigned.Count > 0)
            {
                int blades = 0, back = 0;
                foreach (GantryPlan g in j.Gantries)
                {
                    blades += g.Front.Count + g.Back.Count;
                    back += g.Back.Count;
                }
                Mod.Log.Info($"TrailSigns [junction]: {r.Decisions.Count} decision point(s) -> {j.Gantries.Count} gantr(ies) " +
                             $"({blades} blade(s), {back} on back faces, {j.Paired} paired, {j.RowsMerged} row(s) merged), {j.FewRows} with under 2 rows, " +
                             $"{j.NoSpot} with no clear spot (signpost kept), {j.NearTrees} beside trees (no tree-free spot), {j.RowsDropped} row(s) over " +
                             $"{JunctionSignRules.MaxRows} dropped; {j.Boards.Count} board(s) of {m_Lifts.Count} lift(s) ({j.BoardNoSpot} with no clear spot); " +
                             $"names {(job.Names ? "on" : "off")}; lift lines {m_PlanLines}: {r.MovedForLifts} T7 sign(s) moved off, {r.DroppedForLifts} dropped; " +
                             $"obstacles {job.Obstacles.Buildings} building(s), {job.Obstacles.Props} prop(s), {job.Obstacles.Trees} tree(s): " +
                             $"{r.MovedForObstacles} T7 sign(s) moved off, {r.DroppedForObstacles} dropped; {j.Unsigned.Count} decision point(s) with no sign" +
                             (j.Unsigned.Count > 0 ? $" ({string.Join(", ", j.Unsigned)})" : "") + $"; {jQueued} queued, {jGone} removed");
            }
            if (changed > 0 || gone > 0)
                Mod.Log.Info($"TrailSigns [plan]: {m_PlanTrails.Count} trail(s), {m_Spots.Count} spot(s) ({job.Scheme}), {changed} trail(s) re-stood, {gone} gone, " +
                             $"{queued} queued, {m_Deletes.Count} to remove; planned in {job.WorkMs:F2} ms on a worker thread, main thread " +
                             $"{job.GatherMs:F2} ms to gather (obstacles included) + {applyMs:F2} ms to apply");
        }

        // ---------------------------------------------------------------------------------------------------------------- obstacles

        private struct ObstacleIterator : INativeQuadTreeIterator<Entity, QuadTreeBoundsXZ>, IUnsafeQuadTreeIterator<Entity, QuadTreeBoundsXZ>
        {
            public NativeList<Bounds2> Regions;
            public NativeList<Entity> Entities;
            public NativeList<QuadTreeBoundsXZ> Bounds;

            public bool Intersect(QuadTreeBoundsXZ bounds)
            {
                for (int i = 0; i < Regions.Length; i++)
                    if (MathUtils.Intersect(bounds.m_Bounds.xz, Regions[i]))
                        return true;
                return false;
            }

            public void Iterate(QuadTreeBoundsXZ bounds, Entity entity)
            {
                if (!Intersect(bounds))
                    return;
                Entities.Add(entity);
                Bounds.Add(bounds);
            }
        }

        /// <summary>The obstacles within ObstacleReachM of every trail end and lift station (file header).</summary>
        private void CollectObstacles(PlanJob job)
        {
            if (m_ObjectSearch == null)
                m_ObjectSearch = World.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();
            float r = TrailSignRules.ObstacleReachM;
            var it = new ObstacleIterator
            {
                Regions = new NativeList<Bounds2>(64, Allocator.Temp),
                Entities = new NativeList<Entity>(256, Allocator.Temp),
                Bounds = new NativeList<QuadTreeBoundsXZ>(256, Allocator.Temp),
            };
            try
            {
                foreach (SignTrail t in job.Trails)
                {
                    if (t.Shape == null || t.Shape.Count < 2)
                        continue;
                    float2 a = t.Shape.Pos[0], b = t.Shape.Pos[t.Shape.Count - 1];
                    it.Regions.Add(new Bounds2(a - r, a + r));
                    it.Regions.Add(new Bounds2(b - r, b + r));
                }
                foreach (float2 s in job.Stations)
                    it.Regions.Add(new Bounds2(s - r, s + r));
                if (it.Regions.Length == 0)
                    return;
                NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = m_ObjectSearch.GetStaticSearchTree(readOnly: true, out JobHandle deps);
                deps.Complete();
                tree.Iterate(ref it);
                EntityManager em = EntityManager;
                for (int i = 0; i < it.Entities.Length; i++)
                {
                    QuadTreeBoundsXZ qb = it.Bounds[i];
                    if ((qb.m_Mask & BoundsMask.NotOverridden) == 0)
                        continue;   // hidden by something else
                    Bounds3 b = qb.m_Bounds;
                    float2 center = 0.5f * (b.min.xz + b.max.xz);
                    if ((qb.m_Mask & BoundsMask.IsTree) != 0)
                    {
                        job.Obstacles.Add(new SignObstacle { Center = center, Kind = ObstacleKind.Tree });
                        continue;
                    }
                    if ((qb.m_Mask & BoundsMask.NormalLayers) == 0 || b.max.y - b.min.y < ObstacleMinHeightM)
                        continue;
                    Entity e = it.Entities[i];
                    if (em.HasComponent<LivePath>(e))
                        continue;   // our own never-saved props (signs, gear)
                    if (em.HasComponent<Building>(e) && em.TryGetComponent(e, out Transform tr) && em.TryGetComponent(e, out PrefabRef pr) &&
                        em.TryGetComponent(pr.m_Prefab, out ObjectGeometryData geo))
                    {
                        float3 lc = 0.5f * (geo.m_Bounds.min + geo.m_Bounds.max), lh = 0.5f * (geo.m_Bounds.max - geo.m_Bounds.min);
                        float3 wc = tr.m_Position + math.mul(tr.m_Rotation, lc);
                        float3 ax = math.mul(tr.m_Rotation, new float3(1f, 0f, 0f));
                        job.Obstacles.Add(new SignObstacle
                        {
                            Center = wc.xz, Axis = math.normalizesafe(ax.xz, new float2(1f, 0f)), Half = math.abs(lh.xz), Kind = ObstacleKind.Building,
                        });
                        continue;
                    }
                    float2 half = 0.5f * (b.max.xz - b.min.xz);
                    if (math.cmax(half) > PropMaxHalfM)
                        continue;
                    job.Obstacles.Add(new SignObstacle { Center = center, Axis = new float2(1f, 0f), Half = half, Kind = ObstacleKind.Prop });
                }
            }
            finally
            {
                it.Regions.Dispose();
                it.Entities.Dispose();
                it.Bounds.Dispose();
            }
        }
    }
}
