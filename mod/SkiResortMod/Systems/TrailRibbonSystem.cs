// The trail ribbon (1.1, PLAN-1.1 T3; the look ships with the 1-D model, never the model alone, Q5): one runtime mesh per trail with its
// snow, corduroy and ice, drawn by a GameObject + MeshRenderer (conforming-run-mesh.md option (a), the T1 S3 path). Nothing here is an
// entity, so nothing can reach a save; a load rebuilds every ribbon.
//   * Layout and textures: TrailRibbonRules (pure, tests/TrailBatch TB-R*). The terrain under the plan: a Burst job (RibbonHeightJob)
//     samples TerrainHeightData (height and normal per vertex) as a registered CPU height reader (TerrainSystem.AddCPUHeightReader), the
//     injection's contract.
//   * Surfaces: three shared opaque materials (groomed corduroy, packed, icy), HDRP/Lit through Shader.Find with the material library's
//     "Default" template as the fallback; base color + normal map on UV0 only (the T1 detail map on UV1 never rendered: a stripped
//     _DETAIL_MAP variant is the likely cause, so the corduroy is the base map itself). The chosen shader and keywords are logged once.
//   * Rebuilds (critic 2026-12-04 item 1: the old 60 s tick rebuilt every trail, paused too, 12-237 ms each on the main thread). A trail is
//     queued when what the ribbon DRAWS changed:
//       - its shape (TrailSystem.Version) or its keep-clear points (the placer's per-trail stamp): due after MinRebuildS;
//       - its look (TrailRibbonRules.DrawKey: surface, patchy cover and depth lift per segment, coarser than the model's LookKey, which
//         moved at every 5 cm on any segment and rebuilt a trail under running guns every MinRebuildS): due after LookRebuildS;
//       - the terrain under it: every TerrainCheckS of real time, NOT while paused (SimulationSystem.selectedSpeed 0), one Burst job
//         samples each ribbon's signature points (TrailRibbonRules.SignaturePoints, 5 per 8 m of spine) and a trail whose quantized height
//         signature (TrailRibbonRules.TerrainSignature) moved is queued, due after MinRebuildS. A terraform while paused shows at the
//         first check after the game runs again. The game's own terrain-change signal (TerrainSystem.GetTerrainBrushUpdate, 1.7.0f1
//         TerrainSystem.cs:2772-2786) resets its flag when read, so it has one consumer and is not ours to take; heightMapSliceUpdated
//         (:2644) is per frame and also moves for roads and buildings anywhere.
//   * Budget: at most ONE main-thread build stage per frame. Stage 1: the inputs copied (the shape from its buffer, the snow segments as a
//     table, the keep-clear points) and TrailRibbonRules.Lay + Triangles handed to a worker thread (Task.Run: pure rules on private copies,
//     no entity, no Unity API; the keep-clear points are tested per row only where they reach it, so 39 points no longer cost vertices x
//     points). Stage 2, once the layout is done: the height job scheduled as a CPU height reader (not completed). Stage 3, the next frame:
//     the job is done (TerrainSystem completes its readers before it writes, 1.7.0f1 TerrainSystem.cs:3866), the mesh is written. A
//     layout that throws on the worker is rethrown at stage 2 (the one-shot "!!!" below). The [build] line names each stage's time.
//   * Keep-clear: lift stations (LiftStations: StationClearM) and the trail's own props (SkiRunPropMember: guns, masts, PropClearM), so no
//     ribbon buries a pedestal or shows a bright sliver at a station.
//   * Options "Snow on trails" (ShowTrailRibbons) hides them all.
// Game mode only, PreCulling (the frame's camera is set, nothing simulates; paused included). A one-shot "!!!" disables it until the next load.
// Log discipline: [material] once, [build] at a new slowest stage (each stage named), [terrain] at most once per TerrainLogS when a
// check queued trails.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Simulation;
using Game.Tools;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailRibbonSystem : GameSystemBase
    {
        private const string Tag = "TrailRibbon";
        private const float MinRebuildS = 2f;        // a shape, keep-clear or terrain change
        private const float LookRebuildS = 20f;      // a look-only change (snow depth, ice, grooming)
        private const float TerrainCheckS = 5f;      // the height signature check, real time, never while paused
        private const float TerrainLogS = 60f;
        private const float StationClearM = 14f;   // a lift station's footprint radius in plan (UNVERIFIED per lift type; the critic shots check it)
        private const float PropClearM = 1.5f;     // a gun or mast base
        private const int TextureSize = 256;

        [BurstCompile]
        private struct RibbonHeightJob : IJobParallelFor
        {
            [ReadOnly] public TerrainHeightData Height;
            [ReadOnly] public NativeArray<float2> Xz;
            [ReadOnly] public NativeArray<float> Lift;
            [WriteOnly] public NativeArray<float3> Pos;
            [WriteOnly] public NativeArray<float3> Normal;

            public void Execute(int i)
            {
                float2 q = Xz[i];
                float h = TerrainUtils.SampleHeight(ref Height, new float3(q.x, 0f, q.y), out float3 n);
                float3 up = math.lengthsq(n) > 1e-6f ? math.normalize(n) : new float3(0f, 1f, 0f);
                Pos[i] = new float3(q.x, h, q.y) + up * Lift[i];
                Normal[i] = up;
            }
        }

        /// <summary>The terrain signature sample: plain heights at plan points.</summary>
        [BurstCompile]
        private struct SignatureJob : IJobParallelFor
        {
            [ReadOnly] public TerrainHeightData Height;
            [ReadOnly] public NativeArray<float2> Xz;
            [WriteOnly] public NativeArray<float> Y;

            public void Execute(int i)
            {
                float2 q = Xz[i];
                Y[i] = TerrainUtils.SampleHeight(ref Height, new float3(q.x, 0f, q.y));
            }
        }

        private sealed class Ribbon
        {
            public GameObject Go;
            public Mesh Mesh;
            public int ShapeKey, LookKey, KeepKey;   // of the state last built (or being built)
            public uint TerrainSig;                  // of the terrain at the last build; 0 = unknown
            public float2[] SigPoints;               // the plan points of that signature
            public float BuiltAt = -1e9f;
            public bool Urgent;                      // a queued shape, keep-clear or terrain change (MinRebuildS, else LookRebuildS)
            public int Triangles;
        }

        /// <summary>A build in flight: the layout on a worker thread, then the height job, then the mesh (one main-thread stage per frame).</summary>
        private sealed class PendingBuild
        {
            public Entity Trail;
            public Ribbon R;
            public int KeepCount, SigCount, Generation;
            public float2[] SigPoints;
            public Task<LaidOut> Work;
            public bool Heights;   // false: the layout runs; true: the height job is scheduled
            public RibbonPlan Plan;
            public int[][] Tris;
            public NativeArray<float2> Xz;
            public NativeArray<float> Lift;
            public NativeArray<float3> Pos, Nrm;
            public JobHandle Job;
            public double PrepMs, LayMs, ScheduleMs;
        }

        /// <summary>The worker thread's result: the plan and its triangle lists (pure TrailRibbonRules, on private copies of the inputs).</summary>
        private sealed class LaidOut
        {
            public RibbonPlan Plan;
            public int[][] Tris;
            public double Ms;
        }

        private TrailSystem m_Trails;
        private TrailSnowSystem m_Snow;
        private SkiRunPropSystem m_Placer;
        private TerrainSystem m_Terrain;
        private SimulationSystem m_Simulation;
        private EntityQuery m_Props;
        private readonly Dictionary<Entity, Ribbon> m_Ribbons = new Dictionary<Entity, Ribbon>();
        private readonly Queue<Entity> m_Queue = new Queue<Entity>();
        private readonly HashSet<Entity> m_Queued = new HashSet<Entity>();
        private readonly List<float2> m_Tops = new List<float2>(), m_Bottoms = new List<float2>();
        private readonly List<float2> m_SigScratch = new List<float2>();
        private readonly List<Entity> m_SigOrder = new List<Entity>();
        private PendingBuild m_Pending;
        private Material[] m_Materials;
        private Texture2D[] m_Textures;
        private bool m_Game, m_Disabled, m_MaterialLogged, m_Visible = true;
        private int m_SeenTrails = -1, m_SeenLook = -1, m_SeenProps = -1;
        private float m_LastTerrainCheck, m_LastTerrainLog;
        private double m_StageMsMax;
        private int m_Generation;   // ++ at every clear: a layout finishing on its worker thread after a clear is dropped
        private int m_Built, m_TerrainChecks, m_TerrainQueued, m_TerrainQueuedLogged, m_LookQueued;

        /// <summary>Ribbons built since the load and the slowest build stage (ms), for the dev trigger and the log.</summary>
        internal string Status => $"{m_Ribbons.Count} ribbon(s), {m_Built} build(s), slowest stage {m_StageMsMax:F1} ms, queue {m_Queue.Count}, " +
                                  $"terrain checks {m_TerrainChecks} ({m_TerrainQueued} trail(s) queued by the terrain), look rebuilds queued " +
                                  $"{m_LookQueued}, visible {m_Visible}";

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Snow = World.GetOrCreateSystemManaged<TrailSnowSystem>();
            m_Placer = World.GetOrCreateSystemManaged<SkiRunPropSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Props = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<SkiRunPropMember>(), ComponentType.ReadOnly<Game.Objects.Transform>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            Mod.Log.Info($"{nameof(TrailRibbonSystem)} created (trail snow ribbons: runtime meshes, never saved)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Game = mode.IsGame();
            m_Disabled = false;
            ClearAll();
            m_SeenTrails = m_SeenLook = m_SeenProps = -1;
            m_Built = m_TerrainChecks = m_TerrainQueued = m_TerrainQueuedLogged = m_LookQueued = 0;
            m_StageMsMax = 0.0;
            m_LastTerrainCheck = m_LastTerrainLog = UnityEngine.Time.realtimeSinceStartup;
        }

        protected override void OnDestroy()
        {
            ClearAll();
            if (m_Materials != null)
                foreach (Material m in m_Materials)
                    if (m != null)
                        UnityEngine.Object.Destroy(m);
            if (m_Textures != null)
                foreach (Texture2D t in m_Textures)
                    if (t != null)
                        UnityEngine.Object.Destroy(t);
            base.OnDestroy();
        }

        protected override void OnUpdate()
        {
            if (!m_Game || m_Disabled)
                return;
            try
            {
                bool show = Mod.Settings == null || Mod.Settings.ShowTrailRibbons;
                if (show != m_Visible)
                {
                    m_Visible = show;
                    foreach (Ribbon r in m_Ribbons.Values)
                        if (r.Go != null)
                            r.Go.SetActive(show);
                }
                if (!m_Visible)
                {
                    DropPending();
                    return;
                }
                Sync();
                Advance();   // one build stage this frame at most
            }
            catch (Exception ex)
            {
                m_Disabled = true;
                ClearAll();
                Mod.Log.Error($"{Tag} !!! ribbon update failed, ribbons off until the next load: {ex}");
            }
        }

        /// <summary>Queues trails whose shape, keep-clear points or drawn look changed, drops ribbons of removed trails, and every
        /// TerrainCheckS (not paused) queues the trails whose terrain signature moved.</summary>
        private void Sync()
        {
            float now = UnityEngine.Time.realtimeSinceStartup;
            bool paused = m_Simulation != null && m_Simulation.selectedSpeed == 0f;
            if (!paused && now - m_LastTerrainCheck >= TerrainCheckS)
            {
                m_LastTerrainCheck = now;
                CheckTerrain(now);
            }
            if (m_SeenTrails == m_Trails.Version && m_SeenLook == m_Snow.LookVersion && m_SeenProps == m_Placer.TrailPropsChanged)
                return;
            m_SeenTrails = m_Trails.Version;
            m_SeenLook = m_Snow.LookVersion;
            m_SeenProps = m_Placer.TrailPropsChanged;
            IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
            var live = new HashSet<Entity>();
            foreach (TrailSystem.Entry t in trails)
            {
                if (t.Trail.m_Kind == TrailRules.TrailBowl)
                    continue;   // a bowl drapes its own mask (T4, CoverageRules), never a corridor ribbon
                live.Add(t.Entity);
                m_Ribbons.TryGetValue(t.Entity, out Ribbon r);
                if (r == null)
                {
                    Enqueue(t.Entity, null, true);
                    continue;
                }
                if (r.ShapeKey != ShapeKey(t) || r.KeepKey != m_Placer.TrailPropStamp(t.Entity))
                    Enqueue(t.Entity, r, true);
                else if (r.LookKey != TrailRibbonRules.DrawKey(m_Snow.ModelOf(t.Entity)))
                {
                    if (Enqueue(t.Entity, r, false))
                        m_LookQueued++;
                }
            }
            var gone = new List<Entity>();
            foreach (Entity e in m_Ribbons.Keys)
                if (!live.Contains(e))
                    gone.Add(e);
            foreach (Entity e in gone)
            {
                Destroy(m_Ribbons[e]);
                m_Ribbons.Remove(e);
            }
        }

        /// <summary>Queues the trail (once). True when it was not queued yet.</summary>
        private bool Enqueue(Entity e, Ribbon r, bool urgent)
        {
            if (r != null && urgent)
                r.Urgent = true;
            if (!m_Queued.Add(e))
                return false;
            m_Queue.Enqueue(e);
            return true;
        }

        private static int ShapeKey(TrailSystem.Entry t)
        {
            unchecked
            {
                int h = t.Shape.Count;
                for (int i = 0; i < t.Shape.Count; i++)
                    h = h * 31 + t.Shape.Pos[i].GetHashCode() * 7 + t.Shape.Width[i].GetHashCode();
                return h * 31 + t.Trail.m_Kind;
            }
        }

        /// <summary>The terrain check: one Burst job over every built ribbon's signature points; a ribbon whose signature moved is queued.</summary>
        private void CheckTerrain(float now)
        {
            m_SigScratch.Clear();
            m_SigOrder.Clear();
            foreach (KeyValuePair<Entity, Ribbon> kv in m_Ribbons)
            {
                Ribbon r = kv.Value;
                if (r.SigPoints == null || r.SigPoints.Length == 0 || r.TerrainSig == 0u || m_Queued.Contains(kv.Key) ||
                    (m_Pending != null && m_Pending.Trail == kv.Key))
                    continue;
                m_SigOrder.Add(kv.Key);
                m_SigScratch.AddRange(r.SigPoints);
            }
            if (m_SigScratch.Count == 0)
                return;
            TerrainHeightData hd = m_Terrain.GetHeightData();
            if (!hd.isCreated)
                return;
            m_TerrainChecks++;
            int n = m_SigScratch.Count;
            var xz = new NativeArray<float2>(n, Allocator.TempJob);
            var y = new NativeArray<float>(n, Allocator.TempJob);
            try
            {
                for (int i = 0; i < n; i++)
                    xz[i] = m_SigScratch[i];
                JobHandle h = new SignatureJob { Height = hd, Xz = xz, Y = y }.Schedule(n, 256);
                m_Terrain.AddCPUHeightReader(h);
                h.Complete();
                float[] heights = y.ToArray();
                int at = 0;
                foreach (Entity e in m_SigOrder)
                {
                    Ribbon r = m_Ribbons[e];
                    int count = r.SigPoints.Length;
                    if (TrailRibbonRules.TerrainSignature(heights, at, count) != r.TerrainSig)
                    {
                        Enqueue(e, r, true);
                        m_TerrainQueued++;
                    }
                    at += count;
                }
            }
            finally
            {
                xz.Dispose();
                y.Dispose();
            }
            if (m_TerrainQueued > m_TerrainQueuedLogged && now - m_LastTerrainLog >= TerrainLogS)
            {
                Mod.Log.Info($"{Tag} [terrain] {m_TerrainQueued - m_TerrainQueuedLogged} ribbon(s) queued for a terrain change since the last " +
                             $"line ({m_TerrainChecks} check(s) this load, every {TerrainCheckS:F0} s of real time while the game runs)");
                m_TerrainQueuedLogged = m_TerrainQueued;
                m_LastTerrainLog = now;
            }
        }

        /// <summary>One main-thread stage of the build in flight, else stage 1 of the first queued trail that is due.</summary>
        private void Advance()
        {
            if (m_Pending == null)
            {
                StartBuild();
                return;
            }
            if (!m_Pending.Heights)
            {
                if (m_Pending.Work.IsCompleted)
                    ScheduleHeights();   // stage 2
                return;                  // the layout still runs: nothing this frame
            }
            FinishBuild();               // stage 3
        }

        /// <summary>Stage 1 of the first queued trail that is due: the inputs copied (shape, snow segments, keep-clear points), the layout
        /// handed to a worker thread.</summary>
        private void StartBuild()
        {
            float now = UnityEngine.Time.realtimeSinceStartup;
            int tries = m_Queue.Count;
            while (tries-- > 0)
            {
                Entity e = m_Queue.Dequeue();
                if (m_Ribbons.TryGetValue(e, out Ribbon r) && now - r.BuiltAt < (r.Urgent ? MinRebuildS : LookRebuildS))
                {
                    m_Queue.Enqueue(e);   // too soon: back of the queue
                    continue;
                }
                m_Queued.Remove(e);
                if (!m_Trails.IsLiveTrail(e))
                    continue;
                Begin(e, r);
                return;
            }
        }

        private void Begin(Entity e, Ribbon r)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            if (!m_Terrain.GetHeightData().isCreated)
            {
                Enqueue(e, r, r != null && r.Urgent);   // no terrain yet: later
                return;
            }
            TrailShape shape = m_Trails.ShapeOf(e);   // a fresh copy from the trail's buffer
            TrailSnowModel model = m_Snow.ModelOf(e);
            RibbonSegment[] segs = TrailRibbonRules.SegmentTable(model);   // a copy: the model steps on while the layout runs
            float stepM = model != null ? model.StepM : 0f;
            float3[] keep = KeepClear(e, shape);
            if (r == null)
            {
                r = new Ribbon();
                m_Ribbons[e] = r;
            }
            // the keys of the state being built: a change while it builds queues the trail again (Sync compares with these)
            r.ShapeKey = ShapeKey(new TrailSystem.Entry { Entity = e, Shape = shape, Trail = EntityManager.GetComponentData<SkiTrail>(e) });
            r.LookKey = TrailRibbonRules.DrawKey(model);
            r.KeepKey = m_Placer.TrailPropStamp(e);
            r.BuiltAt = UnityEngine.Time.realtimeSinceStartup;
            r.Urgent = false;
            m_SigScratch.Clear();
            TrailRibbonRules.SignaturePoints(shape, m_SigScratch);
            float2[] sig = m_SigScratch.ToArray();
            uint seed = (uint)e.Index;
            m_Pending = new PendingBuild
            {
                Trail = e, R = r, KeepCount = keep.Length, SigCount = sig.Length, SigPoints = sig, Generation = m_Generation,
                // Pure TrailRibbonRules on private copies only (shape, segment table, keep-clear points): no entity, no Unity API.
                Work = Task.Run(() =>
                {
                    long w0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    RibbonPlan plan = TrailRibbonRules.Lay(shape, at => TrailRibbonRules.SegmentAt(segs, stepM, at), keep, seed);
                    int[][] tris = null;
                    if (plan.Rows >= 2)
                    {
                        float2 fwd = plan.Xz[plan.Cols] - plan.Xz[0], right = plan.Xz[plan.Cols - 1] - plan.Xz[0];
                        tris = TrailRibbonRules.Triangles(plan, !TrailRibbonRules.UpWinding(fwd, right));   // the winding that faces up
                    }
                    double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - w0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    return new LaidOut { Plan = plan, Tris = tris, Ms = ms };
                }),
            };
            m_Pending.PrepMs = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        }

        /// <summary>Stage 2: the layout is done; the height job (vertices + signature points) is scheduled as a CPU height reader.</summary>
        private void ScheduleHeights()
        {
            PendingBuild p = m_Pending;
            if (p.Work.IsFaulted)
            {
                m_Pending = null;
                Exception inner = p.Work.Exception?.GetBaseException() ?? new InvalidOperationException("ribbon layout failed");
                throw new InvalidOperationException($"ribbon layout of {TrailSystem.Id(p.Trail)} failed on the worker thread", inner);
            }
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            LaidOut lo = p.Work.Result;
            p.LayMs = lo.Ms;
            TerrainHeightData hd = m_Terrain.GetHeightData();
            if (lo.Plan == null || lo.Plan.Rows < 2 || lo.Tris == null || !hd.isCreated || p.Generation != m_Generation)
            {
                m_Pending = null;   // nothing to draw (a stroke too short), or the terrain went away: Sync queues it again on a change
                return;
            }
            p.Plan = lo.Plan;
            p.Tris = lo.Tris;
            int n = p.Plan.Rows * p.Plan.Cols, sig = p.SigCount;
            p.Xz = new NativeArray<float2>(n + sig, Allocator.TempJob);
            p.Lift = new NativeArray<float>(n + sig, Allocator.TempJob);   // zeroed: the signature points ride along with lift 0
            p.Pos = new NativeArray<float3>(n + sig, Allocator.TempJob);
            p.Nrm = new NativeArray<float3>(n + sig, Allocator.TempJob);
            NativeArray<float2>.Copy(p.Plan.Xz, 0, p.Xz, 0, n);
            NativeArray<float>.Copy(p.Plan.Lift, 0, p.Lift, 0, n);
            for (int i = 0; i < sig; i++)
                p.Xz[n + i] = p.SigPoints[i];
            p.Job = new RibbonHeightJob { Height = hd, Xz = p.Xz, Lift = p.Lift, Pos = p.Pos, Normal = p.Nrm }.Schedule(n + sig, 256);
            m_Terrain.AddCPUHeightReader(p.Job);
            p.Heights = true;
            p.ScheduleMs = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        }

        /// <summary>Stage 3: the heights are in (TerrainSystem completes its readers before it writes, so the job is done or finishes
        /// here); the mesh is written.</summary>
        private void FinishBuild()
        {
            PendingBuild p = m_Pending;
            m_Pending = null;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                p.Job.Complete();
                Entity e = p.Trail;
                if (!m_Trails.IsLiveTrail(e) || !m_Ribbons.TryGetValue(e, out Ribbon r) || r != p.R)
                    return;   // deleted or cleared while it built: Sync drops the ribbon
                RibbonPlan plan = p.Plan;
                int n = plan.Rows * plan.Cols;
                var sigY = new float[p.SigCount];
                for (int i = 0; i < p.SigCount; i++)
                    sigY[i] = p.Pos[n + i].y;
                r.TerrainSig = TrailRibbonRules.TerrainSignature(sigY, 0, p.SigCount);
                r.SigPoints = p.SigPoints;
                if (r.Mesh == null)
                    r.Mesh = new Mesh { name = "SkiTrailRibbon " + TrailSystem.Id(e) };
                var verts = new Vector3[n];
                var normals = new Vector3[n];
                var uv = new Vector2[n];
                for (int i = 0; i < n; i++)
                {
                    verts[i] = p.Pos[i];
                    normals[i] = p.Nrm[i];
                    uv[i] = plan.Uv[i];
                }
                Mesh mesh = r.Mesh;
                mesh.Clear();
                mesh.indexFormat = n > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                mesh.vertices = verts;
                mesh.normals = normals;
                mesh.uv = uv;
                mesh.subMeshCount = TrailRibbonRules.Surfaces;
                int triCount = 0;
                for (int s = 0; s < TrailRibbonRules.Surfaces; s++)
                {
                    mesh.SetTriangles(p.Tris[s], s, false);
                    triCount += p.Tris[s].Length / 3;
                }
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();
                EnsureMaterials();
                if (r.Go == null)
                {
                    r.Go = new GameObject("SkiTrailRibbon " + TrailSystem.Id(e));
                    UnityEngine.Object.DontDestroyOnLoad(r.Go);
                    r.Go.AddComponent<MeshFilter>();
                    MeshRenderer mr = r.Go.AddComponent<MeshRenderer>();
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = true;
                    mr.lightProbeUsage = LightProbeUsage.Off;
                    mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                }
                r.Go.GetComponent<MeshFilter>().sharedMesh = mesh;
                r.Go.GetComponent<MeshRenderer>().sharedMaterials = m_Materials;
                r.Go.SetActive(m_Visible);
                r.Triangles = triCount;
                double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                m_Built++;
                double stage = Math.Max(ms, Math.Max(p.PrepMs, p.ScheduleMs));
                if (stage > m_StageMsMax)
                {
                    m_StageMsMax = stage;
                    Mod.Log.Info($"{Tag} [build] {TrailSystem.Id(e)}: {plan.LengthM:F0} m, {plan.Rows} x {plan.Cols} vertices, {r.Triangles} triangles, " +
                                 $"{plan.Holes} hole cell(s), {p.KeepCount} keep-clear point(s); main thread: inputs {p.PrepMs:F1} ms, height job " +
                                 $"{p.ScheduleMs:F1} ms, mesh {ms:F1} ms (one stage per frame); layout {p.LayMs:F1} ms on a worker thread " +
                                 "(slowest stage so far)");
                }
            }
            finally
            {
                Dispose(p);
            }
        }

        /// <summary>Waits for the job and frees the arrays. A layout still running on its worker thread is left to finish (it touches only
        /// its own copies); its result is dropped.</summary>
        private static void Dispose(PendingBuild p)
        {
            p.Job.Complete();
            if (p.Xz.IsCreated) p.Xz.Dispose();
            if (p.Lift.IsCreated) p.Lift.Dispose();
            if (p.Pos.IsCreated) p.Pos.Dispose();
            if (p.Nrm.IsCreated) p.Nrm.Dispose();
        }

        /// <summary>Drops a build in flight (ribbons hidden, a load): the trail is queued again when it still needs one.</summary>
        private void DropPending()
        {
            if (m_Pending == null)
                return;
            PendingBuild p = m_Pending;
            m_Pending = null;
            Dispose(p);
            if (p.R != null)
            {
                p.R.ShapeKey = 0;   // forces the next Sync to queue it
                p.R.BuiltAt = -1e9f;
                m_SeenTrails = -1;
            }
        }

        /// <summary>The points the ribbon stays off near this trail: lift stations within the trail's reach and its own props.</summary>
        private float3[] KeepClear(Entity trail, TrailShape shape)
        {
            var keep = new List<float3>();
            m_Trails.LiftStations(m_Tops, m_Bottoms);
            foreach (List<float2> list in new[] { m_Tops, m_Bottoms })
                foreach (float2 p in list)
                    if (TrailRules.Hits(shape, p, StationClearM, out _))
                        keep.Add(new float3(p, StationClearM));
            using (NativeArray<Entity> props = m_Props.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < props.Length; i++)
                {
                    SkiRunPropMember m = EntityManager.GetComponentData<SkiRunPropMember>(props[i]);
                    if (m.m_Run != trail)
                        continue;
                    float3 p = EntityManager.GetComponentData<Game.Objects.Transform>(props[i]).m_Position;
                    keep.Add(new float3(p.x, p.z, PropClearM));
                }
            }
            return keep.ToArray();
        }

        private void EnsureMaterials()
        {
            if (m_Materials != null)
                return;
            m_Textures = new[]
            {
                Tex("corduroy albedo", TrailRibbonRules.CorduroyAlbedo(TextureSize), false),
                Tex("corduroy normal", TrailRibbonRules.CorduroyNormal(TextureSize), true),
                Tex("packed albedo", TrailRibbonRules.PackedAlbedo(TextureSize), false),
                Tex("packed normal", TrailRibbonRules.PackedNormal(TextureSize), true),
                Tex("icy albedo", TrailRibbonRules.IcyAlbedo(TextureSize), false),
                Tex("flat normal", TrailRibbonRules.FlatNormal(TextureSize), true),
            };
            m_Materials = new Material[TrailRibbonRules.Surfaces];
            for (int s = 0; s < TrailRibbonRules.Surfaces; s++)
                m_Materials[s] = MaterialFor((byte)s, m_Textures[2 * s], m_Textures[2 * s + 1]);
        }

        private static Texture2D Tex(string name, byte[] px, bool linear)
        {
            var t = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, true, linear)
            {
                name = "SkiTrailRibbon " + name,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8,
            };
            t.SetPixelData(px, 0);
            t.Apply(true, true);
            return t;
        }

        private Material MaterialFor(byte surface, Texture2D albedo, Texture2D normal)
        {
            Shader sh = Shader.Find("HDRP/Lit");
            Material m;
            string source;
            if (sh != null)
            {
                m = new Material(sh);
                source = "Shader.Find(\"HDRP/Lit\")";
            }
            else
            {
                Material tpl = Colossal.IO.AssetDatabase.AssetDatabase.global.resources.materialLibrary.GetMaterial("Default");
                if (tpl == null)
                    throw new InvalidOperationException("no ribbon material: HDRP/Lit not found and the library has no \"Default\"");
                m = new Material(tpl);
                source = "library \"Default\" template";
            }
            m.name = "SkiTrailRibbon " + surface;
            m.SetTexture("_BaseColorMap", albedo);
            m.SetColor("_BaseColor", Color.white);
            m.SetTexture("_NormalMap", normal);
            m.SetFloat("_NormalScale", 1f);
            m.SetFloat("_Smoothness", TrailRibbonRules.Smoothness(surface));
            m.SetFloat("_Metallic", 0f);
            try
            {
                HDMaterial.SetSurfaceType(m, false);
                HDMaterial.SetAlphaClipping(m, false);
                HDMaterial.ValidateMaterial(m);
            }
            catch (Exception ex)
            {
                Mod.Log.Warn($"{Tag} HDMaterial setup threw {ex.GetType().Name}: {ex.Message} (the material stays as created)");
            }
            if (!m_MaterialLogged && surface == TrailRibbonRules.Surfaces - 1)
            {
                m_MaterialLogged = true;
                Mod.Log.Info($"{Tag} [material] {source}, shader {m.shader.name}, opaque, queue {m.renderQueue}, keywords [" +
                             string.Join(" ", m.shaderKeywords) + "]");
            }
            return m;
        }

        private void Destroy(Ribbon r)
        {
            if (r.Go != null)
                UnityEngine.Object.Destroy(r.Go);
            if (r.Mesh != null)
                UnityEngine.Object.Destroy(r.Mesh);
            r.Go = null;
            r.Mesh = null;
        }

        private void ClearAll()
        {
            m_Generation++;
            if (m_Pending != null)
            {
                Dispose(m_Pending);
                m_Pending = null;
            }
            foreach (Ribbon r in m_Ribbons.Values)
                Destroy(r);
            m_Ribbons.Clear();
            m_Queue.Clear();
            m_Queued.Clear();
        }

        /// <summary>The dev trigger: rebuild every ribbon now (after a tuning change).</summary>
        internal void RebuildAll()
        {
            foreach (KeyValuePair<Entity, Ribbon> kv in m_Ribbons)
            {
                kv.Value.BuiltAt = -1e9f;
                Enqueue(kv.Key, kv.Value, true);
            }
        }
    }
}
