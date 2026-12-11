// T336 (import slot 2026-12-04, docs/research/1.1/IMPORT-SLOT-REPORT.md findings 1-3): the re-plan of TrailSignSystem, off the main
// thread, after the inputs settle, with the obstacles. T338 (test slot 1, TEST-SLOT-1-REPORT P1-P3): one plan per load, the obstacles
// read in a Burst job over the trail corridors, one canonical plan per city.
//   * SETTLE: after a load the catalog rates the trails one by one, so the input hash moved eight times in ~5 s and each move re-planned
//     (34-44 ms on the main thread each, 8 re-stands). TrailSignRules.Settle waits until the hash held SettleChecks checks (or
//     MaxWaitChecks after the first change): one plan per settled change.
//   * LOAD HOLD (T338, P1: two plans after every load): the first plan of a load waits while the catalog's rate warm-up runs
//     (SkiRunCatalogSystem.ServiceState WarmingUp: the first plan used to start 3 s before it finished and the warm-up's ratings re-planned
//     10 trails) and, with names on, until the stats system rebuilt once (RequestRebuild at the first check: the hub's lift names and
//     capacities; without them the boards read "Lift" and a blank wait until the hub opened, and the hub's names re-planned the boards).
//     At most LoadHoldMaxChecks checks (~20 s); one [load] line says what it waited for.
//   * WORKER: the main thread gathers the plan's inputs into a PlanJob (trails with their band, grade and name, lift rows, line chords,
//     stations; StartPlan) and schedules the obstacle job; when that finished (FinishObstacles, a later frame), a thread-pool task runs the
//     pure plan on that copy (JunctionSignRules.PlanAll: canonical order, T7, junctions, DropReplaced, Unsigned; then the per-trail,
//     per-gantry and per-board keys and the per-trail spot lists; RunPlan), and the main thread applies the result in the first update
//     after it finished (ApplyPlan: the diff, the re-stands, the log). One job at a time; a change during a job is planned after it. The
//     worker reads only the job's own lists, the trail shapes (TrailSystem builds a new TrailShape per change and never writes one it
//     handed out) and the terrain heights (TerrainHeightData: TerrainSystem's persistent CPU height arrays, reallocated only while a map
//     loads; OnGamePreload and OnDestroy wait for a running job first, DropPlan). A worker exception reaches the main thread at apply and
//     takes the usual "!!!" path.
//   * OBSTACLES (ObstacleJob, Burst, T338): the static object search tree and the net search tree (AddStaticSearchTreeReader /
//     AddNetSearchTreeReader / AddCPUHeightReader, the TrailMapReliefSystem idiom) within a cell mask: ObstacleBandM outside every trail
//     wall along its whole length and ObstacleReachM around every lift station (T336 read only 60 m around trail ends: the field test's
//     gantry 8 stood 115 m from one, its tree unread). Trees (BoundsMask.IsTree): the trunk at the tree's position and the crown radius from
//     its bounds; buildings by their footprint (Transform + ObjectGeometryData bounds, an oriented rectangle); other visible objects
//     (NormalLayers, at least 0.4 m tall: snow guns, masts, benches) by their bounds; objects whose bounds start more than OverheadM above
//     the ground are skipped (lift chairs and cabins: they moved, so two loads read different props); net edges (fences, roads, paths; not
//     the power-line class, so no lift line) as strips of their width along the curve (the field test's gantry 7 on a fence line).
//     Overridden objects (hidden) and our own never-saved props (LivePath) are skipped.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;
using Colossal.Collections;
using Colossal.Mathematics;
using Game.Buildings;
using Game.Common;
using Game.Prefabs;
using Game.Routes;
using Game.Simulation;
using Unity.Burst;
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
        private const float OverheadM = 2.5f;            // T338: an object starting this high above the ground is overhead (a chair, a cabin)
        private const float MaskCellM = 32f;             // T338: the obstacle mask's cell
        private const int MaskMaxCells = 1 << 20;        // a guard: 32 km square at 32 m
        private const float NetPieceM = 8f;              // T338: a net edge as strips of at most this length
        private const float CrownShare = 0.9f;           // T338: the crown radius = this x the mean half extent of the tree's bounds
        private const int LoadHoldMaxChecks = 40;        // T338: the first plan waits at most this many checks (~20 s at 60 fps)

        /// <summary>One plan's inputs and results. Fresh per plan: the main thread never touches it while the worker runs.</summary>
        private sealed class PlanJob
        {
            public ulong Hash;
            public readonly SignPlanInput Input = new SignPlanInput();
            public readonly SignPlanResult Result = new SignPlanResult();
            public readonly List<Entity> Entities = new List<Entity>();
            public readonly List<Entity> LiftBases = new List<Entity>(), LiftTops = new List<Entity>();
            /// <summary>T355b: the lodges, index-aligned with Input.Lodges (permuted by Result.LodgeOrder on the worker).</summary>
            public readonly List<Entity> LodgeEntities = new List<Entity>();
            public TerrainHeightData Heights;
            public SignObstacle[] RawObstacles;
            public readonly SignObstacles Obstacles = new SignObstacles();
            // the worker's diff inputs (T338, P1: off the main thread)
            public List<SignSpot>[] ByTrail = new List<SignSpot>[0];
            public ulong[] TrailKeys = new ulong[0];
            public readonly List<ulong> GantryKeys = new List<ulong>(), BoardKeys = new List<ulong>();
            public double GatherMs, ScheduleMs, ObstacleMs, WorkMs;   // ScheduleMs: the part of GatherMs that scheduled the obstacle job (T349)
            public long ScheduledAt;
            public int Overhead;
            public Exception Error;
        }

        private PlanJob m_Job;
        private Task m_Task;
        private PlanSettle m_Settle;
        private Game.Objects.SearchSystem m_ObjectSearch;
        private Game.Net.SearchSystem m_NetSearch;
        private int m_PlanLines;
        // the obstacle job in flight (T338)
        private bool m_ObstaclesPending;
        private JobHandle m_ObstacleHandle;
        private NativeList<SignObstacle> m_ObstacleOut;
        private NativeArray<float3> m_ObstacleMarks;
        private NativeArray<byte> m_ObstacleMask;
        private NativeArray<int> m_ObstacleStats;
        // the load hold (T338)
        private int m_HoldChecks;
        private bool m_StatsAsked, m_HoldLogged, m_HeldForCatalog, m_HeldForNames;
        private long m_StatsRebuildsAt;

        /// <summary>A plan is running on the worker or waits for its obstacles (dev / bridge).</summary>
        public bool Planning => m_Task != null || m_ObstaclesPending;

        /// <summary>Waits for a running job (at most a few hundred ms) and forgets it, the obstacle job and the settle state. Never throws.</summary>
        private void DropPlan()
        {
            Task t = m_Task;
            m_Task = null;
            m_Job = null;
            m_Settle = default;
            m_HoldChecks = 0;
            m_StatsAsked = m_HoldLogged = m_HeldForCatalog = m_HeldForNames = false;
            DisposeObstacleJob();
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

        private void DisposeObstacleJob()
        {
            if (m_ObstaclesPending)
            {
                try
                {
                    m_ObstacleHandle.Complete();
                }
                catch (Exception)
                {
                    // completing a job never throws in a player build; the containers go either way
                }
            }
            m_ObstaclesPending = false;
            if (m_ObstacleOut.IsCreated)
                m_ObstacleOut.Dispose();
            if (m_ObstacleMarks.IsCreated)
                m_ObstacleMarks.Dispose();
            if (m_ObstacleMask.IsCreated)
                m_ObstacleMask.Dispose();
            if (m_ObstacleStats.IsCreated)
                m_ObstacleStats.Dispose();
        }

        private void CheckInputs()
        {
            if (m_Task != null || m_ObstaclesPending)
                return;   // one plan at a time: the first check after it applied sees any newer change
            if (HoldForLoad())
                return;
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

        /// <summary>T338 (file header, LOAD HOLD): true while the load's first plan should wait for the catalog's warm-up or, with names
        /// on, for the stats system's first rebuild (requested here). Never more than LoadHoldMaxChecks checks.</summary>
        private bool HoldForLoad()
        {
            if (Plans > 0 || m_HoldLogged)
                return false;
            bool catalog = m_Catalog.ServiceState == SkiRunCatalogSystem.RatingServiceState.WarmingUp;
            bool names = false;
            if (JunctionSignSeam.NamesAvailable)
            {
                JunctionSystems();
                if (m_Stats != null && !m_StatsAsked && m_Stats.LiftCount == 0 && m_Census != null && m_Census.IsArmed && m_Census.CensusRows.Count > 0)
                {
                    m_StatsAsked = true;
                    m_StatsRebuildsAt = m_Stats.Rebuilds;
                    m_Stats.RequestRebuild("trail signs: the lift names and capacities for the boards at load");
                }
                names = m_StatsAsked && m_Stats != null && m_Stats.Rebuilds == m_StatsRebuildsAt;
            }
            m_HeldForCatalog |= catalog;
            m_HeldForNames |= names;
            if ((catalog || names) && m_HoldChecks < LoadHoldMaxChecks)
            {
                m_HoldChecks++;
                return true;
            }
            m_HoldLogged = true;
            if (m_HoldChecks > 0)
                Mod.Log.Info($"TrailSigns [load]: the first plan waited {m_HoldChecks} check(s) of {CheckEveryFrames} frames for " +
                             (m_HeldForCatalog && m_HeldForNames ? "the catalog's rate warm-up and the hub's lift names" :
                              m_HeldForCatalog ? "the catalog's rate warm-up" : "the hub's lift names") +
                             (catalog || names ? $" (gave up at {LoadHoldMaxChecks}: still {(catalog ? "warming up" : "no lift names")})" : ""));
            return false;
        }

        /// <summary>Gathers the inputs on the main thread and schedules the obstacle job (the worker starts when it finished).</summary>
        private void StartPlan(IReadOnlyList<TrailSystem.Entry> trails, TerrainHeightData heights, ulong hash)
        {
            long t0 = Stopwatch.GetTimestamp();
            NoteWarmAtGather();   // T349: the [warm] line says whether the compile walk was done here
            var job = new PlanJob { Hash = hash, Heights = heights };
            SignPlanInput input = job.Input;
            input.Scheme = DisplayState.Scheme;
            input.Names = JunctionSignSeam.NamesAvailable;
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
                // T355a: under the European grading a blade reads "12 Name", so the plan counts the number's digits
                int number = input.Names && DisplayState.Scheme == GradeScheme.European ? TrailNumberSystem.Current?.ShownNumberOf(e.Entity) ?? 0 : 0;
                // T355b: the number in either grading (trailhead, EU disc digits) and the area (the density cap)
                int signNumber = TrailNumberSystem.Current?.ShownNumberOf(e.Entity) ?? 0;
                input.Trails.Add(new SignTrail
                {
                    Shape = e.Shape, Kind = e.Trail.m_Kind, Flags = e.Trail.m_Flags, Band = band, GradePct = grade, Number = number,
                    SignNumber = signNumber, Area = AreaOf(e.Gate),
                });
                // T355c: a terrain park whose features stand gets its entrance gate (ParkFeatureSystem: the arc and the size letter)
                if (ParkFeatureSystem.Current != null && ParkFeatureSystem.Current.GateSlot(e.Entity, out float gateAt, out int gateSize))
                    input.ParkGates.Add(new ParkGateSlot { Trail = input.Trails.Count - 1, AtM = gateAt, Size = gateSize });
                job.Entities.Add(e.Entity);
                if (input.Names)
                    input.TrailNames.Add(known ? row.Name : null);
            }
            m_Trails.LiftStations(m_Tops, m_Bottoms);
            input.Tops.AddRange(m_Tops);
            input.Stations.AddRange(m_Tops);
            input.Stations.AddRange(m_Bottoms);
            CollectLifts(job);   // T324: the lift rows and the line chords
            // T325 (DECISIONS 770): no gantry without names; the T7 signposts keep the decision points
            input.Gantries = JunctionSignRules.GantriesOn(input.Names,
                m_PrefabByName.ContainsKey(JunctionSignRules.Gantry18) || m_PrefabByName.ContainsKey(JunctionSignRules.Gantry24));
            input.Boards = m_PrefabByName.ContainsKey(input.Names ? JunctionSignRules.Board : JunctionSignRules.BoardPlain);
            // T355b: the derived kinds whose art is loaded, and the lodges for the Lodge rows
            input.Derived = m_DerivedOn;
            if ((m_DerivedOn & DerivedKinds.Lodge) != 0)
                GatherLodges(input.Names, input.Lodges, job.LodgeEntities);
            long ts = Stopwatch.GetTimestamp();
            ScheduleObstacles(job);
            long t1 = Stopwatch.GetTimestamp();
            job.ScheduleMs = (t1 - ts) * 1000.0 / Stopwatch.Frequency;
            job.GatherMs = (t1 - t0) * 1000.0 / Stopwatch.Frequency;
            m_Job = job;
            if (!m_ObstaclesPending)
                StartWorker(job);   // nothing to read (no trail, no station)
        }

        /// <summary>The frame after StartPlan and later: once the obstacle job finished, its result goes to the job and the worker starts
        /// (no wait on the main thread: IsCompleted first).</summary>
        private void FinishObstacles()
        {
            if (!m_ObstaclesPending || !m_ObstacleHandle.IsCompleted)
                return;
            m_ObstacleHandle.Complete();
            m_ObstaclesPending = false;
            PlanJob job = m_Job;
            if (job != null)
            {
                job.RawObstacles = m_ObstacleOut.AsArray().ToArray();
                job.Overhead = m_ObstacleStats[0];
                job.ObstacleMs = (Stopwatch.GetTimestamp() - job.ScheduledAt) * 1000.0 / Stopwatch.Frequency;
            }
            DisposeObstacleJob();
            if (job != null)
                StartWorker(job);
        }

        private void StartWorker(PlanJob job) => m_Task = Task.Run(() => RunPlan(job));

        /// <summary>The worker: the pure plan on the job's copy, then the diff's keys. Never throws (the error goes to the job).</summary>
        private static void RunPlan(PlanJob job)
        {
            long t0 = Stopwatch.GetTimestamp();
            try
            {
                if (job.RawObstacles != null)
                    foreach (SignObstacle o in job.RawObstacles)
                        job.Obstacles.Add(o);
                SignPlanInput input = job.Input;
                input.Obstacles = job.Obstacles;
                TerrainHeightData h = job.Heights;
                if (h.isCreated)
                    input.Height = p => TerrainUtils.SampleHeight(ref h, new float3(p.x, 0f, p.y));
                // wave 4: lift tops are decision points; T324: the lift lines push signposts and boards off them; T336: so do the obstacles;
                // T338: in canonical order (the same city plans the same way on every load), the entities follow the order
                JunctionSignRules.PlanAll(input, job.Result);
                TrailSignRules.Permute(job.Entities, job.Result.TrailOrder);
                TrailSignRules.Permute(job.LiftBases, job.Result.LiftOrder);
                TrailSignRules.Permute(job.LiftTops, job.Result.LiftOrder);
                TrailSignRules.Permute(job.LodgeEntities, job.Result.LodgeOrder);
                // the diff's inputs: each trail's spots and key (the scheme salts it), each gantry's and board's key
                int n = input.Trails.Count;
                job.ByTrail = new List<SignSpot>[n];
                job.TrailKeys = new ulong[n];
                for (int i = 0; i < n; i++)
                    job.ByTrail[i] = new List<SignSpot>();
                foreach (SignSpot s in job.Result.Spots)
                    if (s.Trail >= 0 && s.Trail < n)
                        job.ByTrail[s.Trail].Add(s);
                for (int i = 0; i < n; i++)
                    job.TrailKeys[i] = TrailSignRules.Key(job.ByTrail[i], i) ^ (ulong)SchemeSalt(input.Scheme) ^ TrailheadNameSalt(input, job.ByTrail[i], i);
                foreach (GantryPlan g in job.Result.Junctions.Gantries)
                    job.GantryKeys.Add(JunctionSignRules.Key(g));
                foreach (BoardPlan b in job.Result.Junctions.Boards)
                    job.BoardKeys.Add(JunctionSignRules.Key(b, b.Lift >= 0 && b.Lift < input.Lifts.Count ? input.Lifts[b.Lift].Name : null));
            }
            catch (Exception e)
            {
                job.Error = e;
            }
            job.WorkMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
        }

        /// <summary>T355b: Write Everywhere freezes a trailhead's name per entity, so with names on a renamed trail with a trailhead stands again
        /// (its name salts the key). 0 otherwise: the key of before T355b.</summary>
        private static ulong TrailheadNameSalt(SignPlanInput input, List<SignSpot> spots, int i)
        {
            if (!input.Names || i >= input.TrailNames.Count || input.TrailNames[i] == null)
                return 0;
            foreach (SignSpot s in spots)
                if (s.Kind == SignKind.Trailhead)
                    return ((ulong)(uint)input.TrailNames[i].GetHashCode() << 32) | 0x7EADu;
            return 0;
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
            SignPlanInput input = job.Input;
            SignPlanResult result = job.Result;
            m_PlanTrails.Clear();
            m_PlanTrails.AddRange(input.Trails);
            m_PlanEntities.Clear();
            m_PlanEntities.AddRange(job.Entities);
            m_Spots.Clear();
            m_Spots.AddRange(result.Spots);
            m_Lifts.Clear();
            m_Lifts.AddRange(input.Lifts);
            m_LiftBases.Clear();
            m_LiftBases.AddRange(job.LiftBases);
            m_LiftTops.Clear();
            m_LiftTops.AddRange(job.LiftTops);
            m_LodgeEntities.Clear();
            m_LodgeEntities.AddRange(job.LodgeEntities);
            m_PlanScheme = input.Scheme;
            m_PlanNamed.Clear();
            if (input.Names)
                for (int i = 0; i < input.Trails.Count; i++)
                    m_PlanNamed.Add(i < input.TrailNames.Count && !string.IsNullOrEmpty(input.TrailNames[i]));
            m_PlanOut = result.Report;
            m_Junctions = result.Junctions;
            m_PlanLines = input.Lines.Count;
            Restand(job, out int changed, out int gone, out int queued, out int jQueued, out int jGone);
            double applyMs = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
            Plans++;
            LogWarm();
            SignPlanOut r = m_PlanOut;
            JunctionPlanOut j = m_Junctions;
            SignObstacles o = job.Obstacles;
            if (jQueued > 0 || jGone > 0 || r.MovedForLifts > 0 || r.DroppedForLifts > 0 || r.MovedForObstacles > 0 || r.DroppedForObstacles > 0 ||
                r.MovedForStations > 0 || r.DroppedForStations > 0 || j.Unsigned.Count > 0)
            {
                int blades = 0, back = 0;
                foreach (GantryPlan g in j.Gantries)
                {
                    blades += g.Front.Count + g.Back.Count;
                    back += g.Back.Count;
                }
                // Written when signs are queued or removed, or the plan's text changed (the obstacle census only with diagnostics on).
                string census = SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn
                    ? $" ({o.Buildings} building(s), {o.Props} prop(s), {o.Trees} tree(s), {o.Nets} net piece(s), {job.Overhead} overhead skipped)"
                    : "";
                string text = $"TrailSigns [junction]: {r.Decisions.Count} decision point(s) -> {j.Gantries.Count} gantr(ies) " +
                             $"({blades} blade(s), {back} on back faces, {j.Paired} paired, {j.RowsMerged} row(s) merged), {j.FewRows} with under 2 rows, " +
                             $"{j.NoSpot} with no clear spot (signpost kept), {j.NearTrees} beside trees (no tree-free spot), {j.Relaxed} by the relaxed " +
                             $"clearances, {j.RowsDropped} row(s) over {JunctionSignRules.MaxRows} dropped; {j.Boards.Count} board(s) of {m_Lifts.Count} " +
                             $"lift(s) ({j.BoardNoSpot} with no clear spot); names {(input.Names ? "on" : "off")}; lift lines {m_PlanLines}: " +
                             $"{r.MovedForLifts} sign(s) moved off, {r.DroppedForLifts} dropped; stations: {r.MovedForStations} moved off, " +
                             $"{r.DroppedForStations} dropped; obstacles{census}: {r.MovedForObstacles} sign(s) moved off, {r.DroppedForObstacles} dropped, " +
                             $"{r.Relaxed} by the relaxed clearances; {j.Unsigned.Count} decision point(s) with no sign" +
                             (j.Unsigned.Count > 0 ? $" ({string.Join(" | ", j.UnsignedWhy)})" : "");
                bool changedText = SkiLog.Changed("TrailSigns [junction]", text);
                if (changedText || jQueued > 0 || jGone > 0)
                    Mod.Log.Info(text + $"; {jQueued} queued, {jGone} removed");
            }
            if (changed > 0 || gone > 0)
                Mod.Log.Info($"TrailSigns [plan]: {m_PlanTrails.Count} trail(s), {m_Spots.Count} spot(s) ({input.Scheme}), {changed} trail(s) re-stood, {gone} gone, " +
                             $"{queued} queued, {m_Deletes.Count} to remove; planned in {job.WorkMs:F2} ms on a worker thread after {job.ObstacleMs:F2} ms " +
                             $"for the obstacle job, main thread {job.GatherMs:F2} ms to gather + {applyMs:F2} ms to apply (of the gather, " +
                             $"{job.ScheduleMs:F2} ms scheduled the obstacle job)" + DerivedSummary(r, j));
        }

        /// <summary>T355b: the [plan] line's derived part (empty while no derived art is loaded).</summary>
        private string DerivedSummary(SignPlanOut r, JunctionPlanOut j)
        {
            if (m_DerivedOn == DerivedKinds.None)
                return "";
            int[] d = r.Derived;
            return $"; derived ({m_DerivedOn}): {d[(int)SignKind.Trailhead]} trailhead(s) ({r.MarkersReplaced} marker(s) replaced), " +
                   $"{d[(int)SignKind.Closure]} closure rope set(s), {d[(int)SignKind.Slow]} slow, {d[(int)SignKind.Merge]} merge, " +
                   $"{d[(int)SignKind.Caution]} caution, {d[(int)SignKind.ParkGate]} park gate(s); {r.DerivedCapped} over the density cap, " +
                   $"{r.DerivedBlocked} with no clear spot, {r.DerivedRelaxed} by the relaxed clearances, {r.PolesDropped} pole(s) dropped; " +
                   $"{r.DiscNumbers} numbered disc(s); {j.LodgeRows} lodge row(s) of {m_LodgeEntities.Count} lodge(s)";
        }

        // ---------------------------------------------------------------------------------------------------------------- obstacles

        /// <summary>T349 (test slot 2 FAIL 1): the obstacle job's reflection data at OnCreate (IJobExtensions.EarlyJobInit, the
        /// PanoramaSystem / SkiCustodyHeal precedent), not at the first gather's Schedule on a game frame. Schedules nothing.</summary>
        private static void InitObstacleJob() => IJobExtensions.EarlyJobInit<ObstacleJob>();

        /// <summary>T338: the trail corridors and the stations as a cell mask (marks: x, z, radius), then the static object and net trees
        /// within it, as SignObstacle rows (file header).</summary>
        [BurstCompile]
        private struct ObstacleJob : IJob
        {
            [ReadOnly] public NativeQuadTree<Entity, QuadTreeBoundsXZ> Objects;   // Game.Objects.SearchSystem.GetStaticSearchTree
            [ReadOnly] public NativeQuadTree<Entity, QuadTreeBoundsXZ> Nets;      // Game.Net.SearchSystem.GetNetSearchTree
            [ReadOnly] public NativeArray<float3> Marks;
            public NativeArray<byte> Mask;
            public float2 Origin;
            public int2 Dim;
            [ReadOnly] public TerrainHeightData Heights;
            [ReadOnly] public ComponentLookup<Transform> Transforms;
            [ReadOnly] public ComponentLookup<PrefabRef> Prefabs;
            [ReadOnly] public ComponentLookup<Building> Buildings;
            [ReadOnly] public ComponentLookup<LivePath> Live;
            [ReadOnly] public ComponentLookup<ObjectGeometryData> ObjectGeometry;
            [ReadOnly] public ComponentLookup<Game.Net.Edge> Edges;
            [ReadOnly] public ComponentLookup<Game.Net.Curve> Curves;
            [ReadOnly] public ComponentLookup<NetGeometryData> NetGeometry;
            [ReadOnly] public ComponentLookup<PowerLineData> PowerLines;
            [ReadOnly] public ComponentLookup<Deleted> DeletedTags;
            public NativeList<SignObstacle> Out;
            public NativeArray<int> Stats;   // [0] overhead objects skipped

            public void Execute()
            {
                for (int i = 0; i < Mask.Length; i++)
                    Mask[i] = 0;
                for (int m = 0; m < Marks.Length; m++)
                {
                    float3 k = Marks[m];
                    int x0 = math.max(0, (int)math.floor((k.x - k.z - Origin.x) / MaskCellM)), y0 = math.max(0, (int)math.floor((k.y - k.z - Origin.y) / MaskCellM));
                    int x1 = math.min(Dim.x - 1, (int)math.floor((k.x + k.z - Origin.x) / MaskCellM)), y1 = math.min(Dim.y - 1, (int)math.floor((k.y + k.z - Origin.y) / MaskCellM));
                    for (int y = y0; y <= y1; y++)
                        for (int x = x0; x <= x1; x++)
                            Mask[y * Dim.x + x] = 1;
                }
                var found = new NativeList<Entity>(1024, Allocator.Temp);
                var bounds = new NativeList<QuadTreeBoundsXZ>(1024, Allocator.Temp);
                var it = new MaskIterator { Mask = Mask, Origin = Origin, Dim = Dim, Entities = found, Bounds = bounds };
                Objects.Iterate(ref it);
                for (int i = 0; i < found.Length; i++)
                    AddObject(found[i], bounds[i]);
                found.Clear();
                bounds.Clear();
                Nets.Iterate(ref it);
                for (int i = 0; i < found.Length; i++)
                    AddNet(found[i]);
                found.Dispose();
                bounds.Dispose();
            }

            private void AddObject(Entity e, QuadTreeBoundsXZ qb)
            {
                if ((qb.m_Mask & BoundsMask.NotOverridden) == 0)
                    return;   // hidden by something else
                Bounds3 b = qb.m_Bounds;
                float2 center = 0.5f * (b.min.xz + b.max.xz);
                float ground = TerrainUtils.SampleHeight(ref Heights, new float3(center.x, 0f, center.y));
                if (b.min.y > ground + OverheadM)
                {
                    Stats[0] = Stats[0] + 1;   // a lift chair or cabin, a cable: overhead, and it moves between loads
                    return;
                }
                if ((qb.m_Mask & BoundsMask.IsTree) != 0)
                {
                    float2 trunk = Transforms.TryGetComponent(e, out Transform tt) ? tt.m_Position.xz : center;
                    float2 half = 0.5f * (b.max.xz - b.min.xz);
                    Out.Add(new SignObstacle { Center = trunk, Axis = new float2(1f, 0f), Crown = CrownShare * 0.5f * (half.x + half.y), Kind = ObstacleKind.Tree });
                    return;
                }
                if ((qb.m_Mask & BoundsMask.NormalLayers) == 0 || b.max.y - b.min.y < ObstacleMinHeightM)
                    return;
                if (Live.HasComponent(e))
                    return;   // our own never-saved props (signs, gear)
                if (Buildings.HasComponent(e) && Transforms.TryGetComponent(e, out Transform tr) && Prefabs.TryGetComponent(e, out PrefabRef pr) &&
                    ObjectGeometry.TryGetComponent(pr.m_Prefab, out ObjectGeometryData geo))
                {
                    float3 lc = 0.5f * (geo.m_Bounds.min + geo.m_Bounds.max), lh = 0.5f * (geo.m_Bounds.max - geo.m_Bounds.min);
                    float3 wc = tr.m_Position + math.mul(tr.m_Rotation, lc);
                    float3 ax = math.mul(tr.m_Rotation, new float3(1f, 0f, 0f));
                    Out.Add(new SignObstacle { Center = wc.xz, Axis = math.normalizesafe(ax.xz, new float2(1f, 0f)), Half = math.abs(lh.xz), Kind = ObstacleKind.Building });
                    return;
                }
                float2 h2 = 0.5f * (b.max.xz - b.min.xz);
                if (math.cmax(h2) > PropMaxHalfM)
                    return;
                Out.Add(new SignObstacle { Center = center, Axis = new float2(1f, 0f), Half = h2, Kind = ObstacleKind.Prop });
            }

            private void AddNet(Entity e)
            {
                if (!Edges.HasComponent(e) || DeletedTags.HasComponent(e) || !Curves.TryGetComponent(e, out Game.Net.Curve curve) ||
                    !Prefabs.TryGetComponent(e, out PrefabRef pr) || PowerLines.HasComponent(pr.m_Prefab) ||
                    !NetGeometry.TryGetComponent(pr.m_Prefab, out NetGeometryData geo))
                    return;
                float half = math.max(0.25f, 0.5f * geo.m_DefaultWidth);
                int pieces = math.clamp((int)math.ceil(curve.m_Length / NetPieceM), 1, 256);
                float2 a = MathUtils.Position(curve.m_Bezier, 0f).xz;
                for (int k = 1; k <= pieces; k++)
                {
                    float2 b = MathUtils.Position(curve.m_Bezier, k / (float)pieces).xz;
                    float2 d = b - a;
                    float len = math.length(d);
                    if (len > 1e-3f)
                        Out.Add(new SignObstacle { Center = 0.5f * (a + b), Axis = d / len, Half = new float2(0.5f * len, half), Kind = ObstacleKind.Net });
                    a = b;
                }
            }
        }

        /// <summary>T338: a tree node or item whose bounds meet a marked cell (a node wider than 16 cells: descend).</summary>
        private struct MaskIterator : INativeQuadTreeIterator<Entity, QuadTreeBoundsXZ>, IUnsafeQuadTreeIterator<Entity, QuadTreeBoundsXZ>
        {
            [ReadOnly] public NativeArray<byte> Mask;
            public float2 Origin;
            public int2 Dim;
            public NativeList<Entity> Entities;
            public NativeList<QuadTreeBoundsXZ> Bounds;

            public bool Intersect(QuadTreeBoundsXZ bounds)
            {
                Bounds2 b = bounds.m_Bounds.xz;
                int x0 = (int)math.floor((b.min.x - Origin.x) / MaskCellM), y0 = (int)math.floor((b.min.y - Origin.y) / MaskCellM);
                int x1 = (int)math.floor((b.max.x - Origin.x) / MaskCellM), y1 = (int)math.floor((b.max.y - Origin.y) / MaskCellM);
                if (x1 < 0 || y1 < 0 || x0 >= Dim.x || y0 >= Dim.y)
                    return false;
                if (x1 - x0 > 16 || y1 - y0 > 16)
                    return true;
                x0 = math.max(x0, 0);
                y0 = math.max(y0, 0);
                x1 = math.min(x1, Dim.x - 1);
                y1 = math.min(y1, Dim.y - 1);
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                        if (Mask[y * Dim.x + x] != 0)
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

        /// <summary>T338: the marks (every trail's spine at most MaskCellM / 2 apart, half its width + ObstacleBandM; every station,
        /// ObstacleReachM), the mask's extent, and the job scheduled. Nothing pending when there is nothing to read.</summary>
        private void ScheduleObstacles(PlanJob job)
        {
            if (m_ObjectSearch == null)
                m_ObjectSearch = World.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();
            if (m_NetSearch == null)
                m_NetSearch = World.GetOrCreateSystemManaged<Game.Net.SearchSystem>();
            var marks = new List<float3>();
            float step = 0.5f * MaskCellM;
            foreach (SignTrail t in job.Input.Trails)
            {
                TrailShape s = t.Shape;
                if (s == null || s.Count < 2 || !TrailSignRules.Signed(t.Kind))
                    continue;
                for (int k = 0; k < s.Count; k++)
                {
                    marks.Add(new float3(s.Pos[k], 0.5f * s.Width[k] + TrailSignRules.ObstacleBandM));
                    if (k + 1 == s.Count)
                        break;
                    float len = math.distance(s.Pos[k], s.Pos[k + 1]);
                    int inner = (int)(len / step);
                    for (int q = 1; q <= inner; q++)
                    {
                        float f = q / (float)(inner + 1);
                        marks.Add(new float3(math.lerp(s.Pos[k], s.Pos[k + 1], f), 0.5f * math.lerp(s.Width[k], s.Width[k + 1], f) + TrailSignRules.ObstacleBandM));
                    }
                }
            }
            foreach (float2 st in job.Input.Stations)
                marks.Add(new float3(st, TrailSignRules.ObstacleReachM));
            if (marks.Count == 0)
                return;
            float2 lo = new float2(float.MaxValue), hi = new float2(float.MinValue);
            foreach (float3 m in marks)
            {
                if (!math.all(math.isfinite(m)))
                    continue;
                lo = math.min(lo, m.xy - m.z);
                hi = math.max(hi, m.xy + m.z);
            }
            if (!(hi.x >= lo.x) || !(hi.y >= lo.y))
                return;
            int2 dim = (int2)math.ceil((hi - lo) / MaskCellM) + 1;
            if ((long)dim.x * dim.y > MaskMaxCells)
                return;   // a guard: no obstacles beats a huge mask (the plan runs without them, as before T336)
            m_ObstacleMarks = new NativeArray<float3>(marks.Count, Allocator.Persistent);
            for (int i = 0; i < marks.Count; i++)
                m_ObstacleMarks[i] = marks[i];
            m_ObstacleMask = new NativeArray<byte>(dim.x * dim.y, Allocator.Persistent);
            m_ObstacleOut = new NativeList<SignObstacle>(4096, Allocator.Persistent);
            m_ObstacleStats = new NativeArray<int>(1, Allocator.Persistent);
            NativeQuadTree<Entity, QuadTreeBoundsXZ> objects = m_ObjectSearch.GetStaticSearchTree(readOnly: true, out JobHandle objectDeps);
            NativeQuadTree<Entity, QuadTreeBoundsXZ> nets = m_NetSearch.GetNetSearchTree(readOnly: true, out JobHandle netDeps);
            JobHandle handle = new ObstacleJob
            {
                Objects = objects,
                Nets = nets,
                Marks = m_ObstacleMarks,
                Mask = m_ObstacleMask,
                Origin = lo,
                Dim = dim,
                Heights = job.Heights,
                Transforms = GetComponentLookup<Transform>(true),
                Prefabs = GetComponentLookup<PrefabRef>(true),
                Buildings = GetComponentLookup<Building>(true),
                Live = GetComponentLookup<LivePath>(true),
                ObjectGeometry = GetComponentLookup<ObjectGeometryData>(true),
                Edges = GetComponentLookup<Game.Net.Edge>(true),
                Curves = GetComponentLookup<Game.Net.Curve>(true),
                NetGeometry = GetComponentLookup<NetGeometryData>(true),
                PowerLines = GetComponentLookup<PowerLineData>(true),
                DeletedTags = GetComponentLookup<Deleted>(true),
                Out = m_ObstacleOut,
                Stats = m_ObstacleStats,
            }.Schedule(JobHandle.CombineDependencies(objectDeps, netDeps, Dependency));
            m_ObjectSearch.AddStaticSearchTreeReader(handle);
            m_NetSearch.AddNetSearchTreeReader(handle);
            m_Terrain.AddCPUHeightReader(handle);
            m_ObstacleHandle = handle;
            m_ObstaclesPending = true;
            job.ScheduledAt = Stopwatch.GetTimestamp();
        }
    }
}
