// The trail ribbon: one runtime mesh per drawn trail with its snow, corduroy and ice, drawn by a GameObject + MeshRenderer. Nothing here is an
// entity, so nothing can reach a save; a load rebuilds every ribbon. Layout and textures: TrailRibbonRules (pure, tests/TrailBatch).
// Partials: slides (.Slide.cs), joins (.Joins.cs), base runouts to the lift stations (.Apron.cs).
// The terrain is read by Burst jobs as registered CPU height readers (TerrainSystem.AddCPUHeightReader). At most ONE main-thread build
// stage runs per frame; a trail is queued only when what its ribbon DRAWS changed (shape, keep-clear points, look, terrain signature).
// Game mode only, PreCulling (the frame's camera is set, nothing simulates; paused included). A one-shot "!!!" disables it until the next load.
// Log discipline: [material] and [color] once, [build] at a new slowest stage, [terrain] at most once per TerrainLogS.
// Engine notes: EngineNotes/TrailRibbonSystem.md

using System;
using System.Collections.Generic;
using System.Globalization;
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
        internal const float StationClearM = 14f;   // a lift station's rough radius: a runout's reach and flare (the holes: StationGround)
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
                // The lift is vertical and the shading normal the world normal. SampleHeight's normal is in heightmap space (56 times
                // too steep at the default height scale): lifting along it would go sideways (TrailRibbonRules, the drape).
                Pos[i] = new float3(q.x, h + Lift[i], q.y);
                Normal[i] = TrailRibbonRules.WorldNormal(n, Height.scale);
            }
        }

        /// <summary>The terrain under a plan point for TrailRibbonRules.SagNeed.</summary>
        private struct TerrainHeight : TrailRibbonRules.ITerrainHeight
        {
            public TerrainHeightData Data;

            public float Height(float2 xz) => TerrainUtils.SampleHeight(ref Data, new float3(xz.x, 0f, xz.y));
        }

        /// <summary>Per top triangle, how far its corners must rise to clear the terrain at its probe points (TrailRibbonRules.SagNeed).
        /// Runs after the height job (it reads the draped heights).</summary>
        [BurstCompile]
        private struct RibbonSagJob : IJobParallelFor
        {
            [ReadOnly] public TerrainHeightData Height;
            [ReadOnly] public NativeArray<float2> Xz;
            [ReadOnly] public NativeArray<float3> Pos;
            [ReadOnly] public NativeArray<int> Top;
            [WriteOnly] public NativeArray<float3> Need;

            public void Execute(int t)
            {
                int a = Top[3 * t], e = Top[3 * t + 1], b = Top[3 * t + 2];
                var terrain = new TerrainHeight { Data = Height };
                Need[t] = TrailRibbonRules.SagNeed(ref terrain, Xz[a], Xz[e], Xz[b], Pos[a].y, Pos[e].y, Pos[b].y);
            }
        }

        /// <summary>Each vertex rises by the largest need of its triangles, at most its cap (TrailRibbonRules.SagCapAt: SagMaxM inside, SagEdgeCapM
        /// on the drawn outline). Stats: raised vertices, the most.</summary>
        [BurstCompile]
        private struct RibbonRaiseJob : IJob
        {
            [ReadOnly] public NativeArray<int> Top;
            [ReadOnly] public NativeArray<float3> Need;
            [ReadOnly] public NativeArray<float> Cap;
            public NativeArray<float> Raise;
            public NativeArray<float3> Pos;
            public NativeArray<float> Stats;
            public int Vertices;

            public void Execute()
            {
                int tris = Top.Length / 3;
                for (int t = 0; t < tris; t++)
                {
                    float3 n = Need[t];
                    int a = Top[3 * t], e = Top[3 * t + 1], b = Top[3 * t + 2];
                    Raise[a] = math.max(Raise[a], n.x);
                    Raise[e] = math.max(Raise[e], n.y);
                    Raise[b] = math.max(Raise[b], n.z);
                }
                int raised = 0;
                float most = 0f;
                for (int i = 0; i < Vertices; i++)
                {
                    float r = math.min(Raise[i], Cap[i]);
                    if (r <= 0f)
                        continue;
                    raised++;
                    most = math.max(most, r);
                    float3 p = Pos[i];
                    p.y += r;
                    Pos[i] = p;
                }
                Stats[0] = raised;
                Stats[1] = most;
            }
        }

        /// <summary>Tangents and bounds of a draped mesh on a worker (TrailRibbonRules.TriangleTangent / VertexTangent, the engine's
        /// own math), so no main-thread stage calls Mesh.RecalculateTangents or RecalculateBounds
        /// Runs behind the drape (and the ribbon's raise). S and T are zeroed scratch; Bounds = { min, max }.</summary>
        [BurstCompile]
        private struct MeshFrameJob : IJob
        {
            [ReadOnly] public NativeArray<float3> Pos, Nrm;
            [ReadOnly] public NativeArray<float2> Uv;
            [ReadOnly] public NativeArray<int> Tri;
            public NativeArray<float3> S, T;
            public NativeArray<float4> Tan;
            [WriteOnly] public NativeArray<float3> Bounds;
            public int Vertices;
            public int OutlineStart, OutlinePoints;   // each skirt point takes its outline point tangent (0 points: none)

            public void Execute()
            {
                int count = Tri.Length - Tri.Length % 3;
                for (int i = 0; i < count; i += 3)
                {
                    int a = Tri[i], b = Tri[i + 1], c = Tri[i + 2];
                    TrailRibbonRules.TriangleTangent(Pos[a], Pos[b], Pos[c], Uv[a], Uv[b], Uv[c], out float3 ds, out float3 dt);
                    S[a] += ds; S[b] += ds; S[c] += ds;
                    T[a] += dt; T[b] += dt; T[c] += dt;
                }
                float3 min = new float3(float.MaxValue), max = new float3(float.MinValue);
                for (int i = 0; i < Vertices; i++)
                {
                    Tan[i] = TrailRibbonRules.VertexTangent(Nrm[i], S[i], T[i]);
                    float3 q = Pos[i];
                    min = math.min(min, q);
                    max = math.max(max, q);
                }
                for (int i = 0; i < OutlinePoints; i++)
                    Tan[OutlineStart + OutlinePoints + i] = Tan[OutlineStart + i];   // TrailRibbonRules.CopySkirtTangents
                Bounds[0] = min;
                Bounds[1] = max;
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
            public int ShapeKey, LookKey, KeepKey, GroundKey;   // of the state last built (or being built)
            public int JoinKey;                      // its joined ends (TrailRibbonSystem.Joins.cs; 0 = none)
            public int ShowKey;                      // its shown share's step (TrailRibbonSystem.Show.cs)
            public int DebrisKey;                    // the slide look (SlideLook.Key) of the state last built (0 = none)
            public bool Now;                         // a slide's stage changed: due at once (no MinRebuildS wait)
            public float PileShare;                  // the pile's shown share now (motion, cleanup; SkiHazardSystem.TrySlideLook)
            public float Melt;                       // the melt look it was laid with (TrailSnowRules.MeltStepped; the wet tint at attach)
            public bool Moving;                      // the slide is in motion (the share is read every frame)
            public int DirtKey;                      // the span whose dirt accent was decided (latched while the debris lies)
            public bool Dirt;
            public SlideParts Parts;                 // the curb and the pile (TrailRibbonSystem.Slide.cs); null without a slide
            public uint TerrainSig;                  // of the terrain at the last build; 0 = unknown
            public float2[] SigPoints;               // the plan points of that signature
            public float BuiltAt = -1e9f;
            public bool Urgent;                      // a queued shape, keep-clear, terrain or natural-look change (MinRebuildS, else LookRebuildS)
            public byte Natural;                     // the natural look at the last build (NaturalLook)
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
            public int WaitFrames; // frames stage 3 waited for the jobs (the sag check is real work on the workers)
            public RibbonPlan Plan;
            public int[][] Tris;
            public NativeArray<float2> Xz;
            public NativeArray<float> Lift;
            public NativeArray<float3> Pos, Nrm;
            public NativeArray<int> Top;          // the top triangles (TrailRibbonRules.TopTriangles) for the sag jobs
            public NativeArray<float3> Need;
            public NativeArray<float> Raise, Cap, SagStats;
            // The mesh frame (MeshFrameJob): UVs and every triangle as native copies, the tangents, the bounds
            public NativeArray<float2> Uv;
            public NativeArray<int> Idx;
            public NativeArray<float3> TanS, TanT, Bounds;
            public NativeArray<float4> Tan;
            public SlideLook Look;            // the slide being built (Any = false: none)
            public byte CrownSurface;         // the snow at its crown (a TrailRibbonRules.Surface*): the curb's wedge
            public bool NoRibbon;             // a slide in a bowl: Plan stays null, only the relief is built
            public ReliefBuild Relief;        // the curb and pile in flight (null without a slide)
            public JobHandle Job;
            public double PrepMs, LayMs, ScheduleMs;
        }

        /// <summary>The worker thread's result: the plan and its triangle lists (pure TrailRibbonRules, on private copies of the inputs).</summary>
        private sealed class LaidOut
        {
            public RibbonPlan Plan;
            public int[][] Tris;
            public int[] Top;
            public int[] All;   // every triangle of every surface (MeshFrameJob)
            public ReliefPlan Curb, Pile0, Pile1;   // the slide's relief (null without a slide; the pile only when the whole slide shows)
            public int[] CurbIdx, Pile0Idx, Pile1Idx;
            public double ReliefMs;
            public double Ms;
        }

        private TrailSystem m_Trails;
        private TrailSnowSystem m_Snow;
        private SkiRunPropSystem m_Placer;
        private TerrainSystem m_Terrain;
        private SimulationSystem m_Simulation;
        private Game.Rendering.CameraUpdateSystem m_Camera;
        private EntityQuery m_Props;
        private readonly Dictionary<Entity, Ribbon> m_Ribbons = new Dictionary<Entity, Ribbon>();
        private readonly Queue<Entity> m_Queue = new Queue<Entity>();
        private readonly HashSet<Entity> m_Queued = new HashSet<Entity>();
        private readonly List<StationGround> m_Grounds = new List<StationGround>(32), m_Near = new List<StationGround>(8);
        private readonly List<float2> m_SigScratch = new List<float2>();
        private readonly List<Entity> m_SigOrder = new List<Entity>();
        private PendingBuild m_Pending;
        private Material[] m_Materials;          // set when all are ready (the gate of the first build)
        private Material[] m_ReliefMaterials;    // the pile's (blocks, blocks with dirt), ready with m_Materials
        private Texture2D[] m_Textures;
        // The staged material setup (MaterialsReady): the pixels on a worker, then one texture or material per frame
        private Task<byte[][]> m_TexturePixels;
        private Material[] m_MaterialsBuilding;
        private int m_TexturesMade, m_MaterialsMade;
        private double m_PixelsMs;
        private readonly List<string> m_MaterialSteps = new List<string>();
        // Stage 4 of a build (the mesh uploaded at stage 3, attached the next frame)
        private PendingMesh m_PendingMesh;

        private sealed class PendingMesh
        {
            public Entity Trail;
            public Ribbon R;
            public Mesh Mesh;
            public RibbonPlan Plan;
            public int Triangles, KeepCount;
            public ReliefBuild Relief;
            public double PrepMs, LayMs, ScheduleMs, UploadMs;
        }
        private bool m_Game, m_Disabled, m_MaterialLogged, m_Visible = true;
        private int m_SeenTrails = -1, m_SeenLook = -1, m_SeenProps = -1;
        private float m_LastTerrainCheck, m_LastTerrainLog, m_LastDebrisPoll;
        // Real time between slide look checks (one component read per ribbon): 4 a second, so a slide's first stage (the crown) shows right behind the release
        private const float DebrisPollS = 0.25f;
        /// <summary>Every this many real seconds the drawn look of every ribbon is compared with its snow model's DrawKey, whatever
        /// the snow's LookVersion says. LookVersion follows depth, ice and melt, not the wear: a night's grooming (wear back to 0) and a ski
        /// day's chop moved nothing the ribbon watched, so a groomed trail kept last afternoon's chop in the morning. A look-only rebuild
        /// still waits LookRebuildS after the last build.</summary>
        private const float LookPollS = 5f;
        private float m_LastLookPoll;
        private double m_StageMsMax;
        private int m_Generation;   // ++ at every clear: a layout finishing on its worker thread after a clear is dropped
        private int m_Built, m_TerrainChecks, m_TerrainQueued, m_TerrainQueuedLogged, m_LookQueued;
        private int m_SagRaised;      // the last build's sag raise (vertices, the most in m)
        private float m_SagMost;
        private int m_Bare;           // natural trail and bowl builds left to the game's snow (no mesh)

        /// <summary>The natural look of trail <paramref name="e"/> now (TrailRibbonRules.NaturalLookOf with its snow model: a groomed
        /// trail or cat track with no snow of its own yet shows the game's snow, TrailRibbonRules.OwnSnow).</summary>
        private byte NaturalLook(Entity e, byte kind) =>
            TrailRibbonRules.NaturalLookOf(kind, TrailRibbonRules.OwnSnow(m_Snow.ModelOf(e)));

        /// <summary>True when trail <paramref name="e"/> draws no snow surface of its own (a natural trail; a groomed one or a cat track
        /// before its first pass): its skiers stand on the terrain, or on a joined neighbor's ribbon (SkiCarrierSystem.Ribbon).</summary>
        internal bool BareOf(Entity e) =>
            EntityManager.HasComponent<SkiTrail>(e) &&
            NaturalLook(e, EntityManager.GetComponentData<SkiTrail>(e).m_Kind) != TrailRibbonRules.NaturalSheet;

        /// <summary>Ribbons built since the load and the slowest build stage (ms), for the dev trigger and the log.</summary>
        internal string Status => $"{m_Ribbons.Count} ribbon(s), {m_Built} build(s), {m_Bare} natural trail build(s) left to the game's snow, " +
                                  $"slowest stage {m_StageMsMax:F1} ms, queue {m_Queue.Count}, " +
                                  $"terrain checks {m_TerrainChecks} ({m_TerrainQueued} trail(s) queued by the terrain), look rebuilds queued " +
                                  $"{m_LookQueued}, {m_JoinedEnds} joined end(s), {m_Dissolving} dissolving or growing back (closed for snow), visible {m_Visible}, last build raised {m_SagRaised} vertex(es) for terrain bulges (most {m_SagMost:F2} m); " + ApronStatus + "; " + SlideStatus;

        protected override void OnCreate()
        {
            base.OnCreate();
            TakeApronTypes();   // FIRSTSYNC: TrailRibbonSystem.Apron.cs
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Snow = World.GetOrCreateSystemManaged<TrailSnowSystem>();
            m_Placer = World.GetOrCreateSystemManaged<SkiRunPropSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Camera = World.GetOrCreateSystemManaged<Game.Rendering.CameraUpdateSystem>();   // the pile's LOD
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
            m_ApronsOff = false;
            ClearAll();
            m_SeenTrails = m_SeenLook = m_SeenProps = -1;
            m_Built = m_TerrainChecks = m_TerrainQueued = m_TerrainQueuedLogged = m_LookQueued = m_Bare = 0;
            m_StageMsMax = 0.0;
            m_LastTerrainCheck = m_LastTerrainLog = UnityEngine.Time.realtimeSinceStartup;
        }

        protected override void OnDestroy()
        {
            ClearAll();
            if (m_Materials == null && m_MaterialsBuilding != null)
                m_Materials = m_MaterialsBuilding;   // a setup still in steps
            if (m_Materials != null)
                foreach (Material m in m_Materials)
                    if (m != null)
                        UnityEngine.Object.Destroy(m);
            if (m_ReliefMaterials != null)
                foreach (Material m in m_ReliefMaterials)
                    if (m != null)
                        UnityEngine.Object.Destroy(m);
            if (m_Textures != null)
                foreach (Texture2D t in m_Textures)
                    if (t != null)
                        UnityEngine.Object.Destroy(t);
            base.OnDestroy();
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(TrailRibbonSystem), perfT0);
        }

        private void OnUpdateBody()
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
                    {
                        if (r.Go != null)
                            r.Go.SetActive(show);
                        ShowParts(r, show);
                    }
                    foreach (MapSlide s in m_MapSlides.Values)
                        ShowParts(s.R, show);
                    ShowAprons(show);
                    ShowDeckSnow(show);
                }
                if (!m_Visible)
                {
                    DropPending();
                    return;
                }
                Sync();
                bool built = Advance();   // one build stage this frame at most
                if (!StepMapSlides(!built) && !built)
                    AdvanceApronsSafe();   // the base runouts only on a frame the trails left idle (TrailRibbonSystem.Apron.cs)
                MoveSlides();   // the piles' rise, sink and LOD (transforms only)
                StandDeckSnow();   // TrailRibbonSystem.Deck.cs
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
            bool terrainRan = false;
            if (!paused && now - m_LastTerrainCheck >= TerrainCheckS)
            {
                m_LastTerrainCheck = now;
                CheckTerrain(now);
                terrainRan = true;
            }
            if (now - m_LastDebrisPoll >= DebrisPollS)
            {
                m_LastDebrisPoll = now;
                PollDebris();
                PollShow();   // a piste closed for lack of snow dissolves (TrailRibbonSystem.Show.cs)
            }
            // Never on the terrain check's frame (both fell due on the first unpaused frame after a pause): the look poll runs a frame later
            bool lookPoll = !paused && !terrainRan && now - m_LastLookPoll >= LookPollS;
            if (lookPoll)
                m_LastLookPoll = now;
            if (!lookPoll && m_SeenTrails == m_Trails.Version && m_SeenLook == m_Snow.LookVersion && m_SeenProps == m_Placer.TrailPropsChanged)
                return;
            m_SeenTrails = m_Trails.Version;
            m_SeenLook = m_Snow.LookVersion;
            m_SeenProps = m_Placer.TrailPropsChanged;
            IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
            RefreshJoins(trails);   // the join geometry once per trails version
            m_Trails.LiftStationGrounds(m_Grounds);
            var live = new HashSet<Entity>();
            foreach (TrailSystem.Entry t in trails)
            {
                live.Add(t.Entity);   // a bowl too: it never gets a mesh, but its record watches for a slide (Begin)
                m_Ribbons.TryGetValue(t.Entity, out Ribbon r);
                if (r != null && r.Mesh != null && TrailRibbonRules.NoRibbon(t.Trail.m_Kind))
                    DestroySheet(r);   // a trail turned into a bowl
                if (r == null)
                {
                    Enqueue(t.Entity, null, true);
                    continue;
                }
                if (r.ShapeKey != ShapeKey(t) || r.KeepKey != m_Placer.TrailPropStamp(t.Entity) || r.GroundKey != GroundsAt(t.Shape) || r.JoinKey != JoinKeyOf(t.Entity, LengthOf(t.Shape)))
                    Enqueue(t.Entity, r, true);
                else if (r.LookKey != TrailRibbonRules.DrawKey(m_Snow.ModelOf(t.Entity)))
                {
                    // a trail that starts or stops drawing its own snow does not wait: the skiers' table has switched already
                    if (Enqueue(t.Entity, r, r.Natural != NaturalLook(t.Entity, t.Trail.m_Kind)))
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
                m_SlideRibbons.Remove(e);
            }
        }

        /// <summary>Queues every built ribbon whose slide look changed (a slide, a stage of its motion, its clearing, a
        /// controlled release and its end, a trail split or cut, the "Mountain hazards" switch) and notes each pile's share. The look is
        /// read from the hazard system (SkiHazardSystem.TrySlideLook).</summary>
        private void PollDebris()
        {
            foreach (KeyValuePair<Entity, Ribbon> kv in m_Ribbons)
            {
                Ribbon r = kv.Value;
                int key = SlideKeyOf(kv.Key, r, out _, out float pile, out bool moving);
                r.PileShare = pile;
                r.Moving = moving;
                if (r.DebrisKey == key || m_Queued.Contains(kv.Key) || (m_Pending != null && m_Pending.Trail == kv.Key))
                    continue;
                r.Now = true;
                Enqueue(kv.Key, r, true);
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

        /// <summary>One main-thread stage of the build in flight, else stage 1 of the first queued trail that is due. False when it ran
        /// none (a layout on its worker thread, jobs still running, nothing due).</summary>
        private bool Advance()
        {
            if (m_PendingMesh != null)
            {
                AttachMesh();            // stage 4
                return true;
            }
            if (m_Relief != null)
            {
                ReliefStage();           // stages 5-7 of a slide trail (curb, pile, pile LOD 1)
                return true;
            }
            if (m_Pending == null)
            {
                if (m_Queue.Count > 0 && !MaterialsReady())
                    return true;         // a material setup step this frame (before the session's first build)
                StartBuild();
                return m_Pending != null;
            }
            if (!m_Pending.Heights)
            {
                if (!m_Pending.Work.IsCompleted)
                    return false;        // the layout still runs: nothing this frame
                ScheduleHeights();       // stage 2
                return true;
            }
            // Stage 3 waits for the jobs (height, sag, raise) up to MaxJobWaitFrames, so the main thread never blocks on worker work;
            // then it completes them anyway (TempJob arrays live at most 4 frames)
            if (!m_Pending.Job.IsCompleted && ++m_Pending.WaitFrames < MaxJobWaitFrames)
                return false;
            FinishBuild();               // stage 3
            return true;
        }

        private const int MaxJobWaitFrames = 3;

        /// <summary>Stage 1 of the first queued trail that is due: the inputs copied (shape, snow segments, keep-clear points), the layout
        /// handed to a worker thread.</summary>
        private void StartBuild()
        {
            float now = UnityEngine.Time.realtimeSinceStartup;
            int tries = m_Queue.Count;
            while (tries-- > 0)
            {
                Entity e = m_Queue.Dequeue();
                if (m_Ribbons.TryGetValue(e, out Ribbon r) && !r.Now && now - r.BuiltAt < (r.Urgent ? MinRebuildS : LookRebuildS))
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
            // a trail drawn since the snow system's last pass (or while paused) takes its first look now: never a full sheet
            TrailSnowModel model = m_Snow.EnsureModel(e);
            SeedShow(e, model);
            RibbonSegment[] segs = TrailRibbonRules.SegmentTable(model);   // a copy: the model steps on while the layout runs
            float stepM = model != null ? model.StepM : 0f;
            SkiTrail trail = EntityManager.GetComponentData<SkiTrail>(e);
            bool groomedDefault = GroomedDefault(trail.m_Kind);   // no model yet: a natural trail never shows corduroy
            float lenM = LengthOf(shape);
            EndsOf(e, lenM, out RibbonEnd end0, out RibbonEnd end1);   // joined ends (copies)
            byte natural = NaturalLook(e, trail.m_Kind);
            if (r == null)
            {
                r = new Ribbon();
                m_Ribbons[e] = r;
            }
            // the keys of the state being built: a change while it builds queues the trail again (Sync compares with these)
            r.Natural = natural;
            r.ShapeKey = ShapeKey(new TrailSystem.Entry { Entity = e, Shape = shape, Trail = trail });
            r.JoinKey = JoinKeyOf(e, lenM);
            float show = ShowOf(e);
            float melt = TrailSnowRules.MeltStepped(model);   // the spring edge and the wet tint
            r.Melt = melt;
            r.ShowKey = TrailRibbonRules.ShowKey(show);
            r.LookKey = TrailRibbonRules.DrawKey(model);
            r.KeepKey = m_Placer.TrailPropStamp(e);
            m_Trails.LiftStationGrounds(m_Grounds);
            r.GroundKey = GroundsAt(shape);
            r.DebrisKey = SlideKeyOf(e, r, out SlideLook look, out float pileShare, out bool moving, segs, stepM);
            r.PileShare = pileShare;
            r.Moving = moving;
            r.Now = false;
            bool noRibbon = TrailRibbonRules.NoRibbon(trail.m_Kind);
            byte crown = noRibbon ? TrailRibbonRules.SurfaceNatural
                : look.Any && TrailRibbonRules.SegmentAt(segs, stepM, look.Shape != null ? look.TrailFromM : look.CrownM, groomedDefault).Groomed ? TrailRibbonRules.SurfaceGroomed
                : TrailRibbonRules.SurfacePacked;
            r.BuiltAt = UnityEngine.Time.realtimeSinceStartup;
            r.Urgent = false;
            // a slide that came into a bowl from another trail is drawn whole by that trail
            if (noRibbon ? !look.Any || look.Crossed : TrailRibbonRules.DrawsNothing(natural, look.Any))
            {
                // the game's own snow: no mesh, no terrain signature to watch; the keys above stay, so only a change queues it again
                Destroy(r);
                m_SlideRibbons.Remove(e);
                r.TerrainSig = 0u;
                r.SigPoints = null;
                m_Bare++;
                return;
            }
            float3[] keep = noRibbon ? Array.Empty<float3>() : KeepClear(e);
            // GroundsAt(shape) above filled m_Near
            Func<float2, float> stations = noRibbon ? null : StationGroundRules.Clip(m_Near.ToArray(), shape, at => m_Trails.HeightsAt(at, false));
            m_SigScratch.Clear();
            TrailRibbonRules.SignaturePoints(noRibbon && look.Shape != null ? look.Shape : shape, m_SigScratch);
            float2[] sig = m_SigScratch.ToArray();
            uint seed = (uint)e.Index;
            m_Pending = new PendingBuild
            {
                Trail = e, R = r, KeepCount = keep.Length, SigCount = sig.Length, SigPoints = sig, Generation = m_Generation,
                Look = look, CrownSurface = crown, NoRibbon = noRibbon,
                // Pure TrailRibbonRules on private copies only (shape, segment table, keep-clear points): no entity, no Unity API.
                Work = Task.Run(() =>
                {
                    long w0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    if (noRibbon)
                    {
                        var own = new LaidOut();
                        LayRelief(own, look.Shape ?? shape, look, look.Shape != null ? look.Seed : seed);
                        return own;
                    }
                    RibbonPlan plan = TrailRibbonRules.Lay(shape, at => TrailRibbonRules.SegmentAt(segs, stepM, at, groomedDefault), keep, seed, true, look, end0, end1, show, melt, clip: stations, natural: natural);
                    int[][] tris = null;
                    int[] top = null;
                    if (plan.Rows >= 2)
                    {
                        float2 fwd = plan.Xz[plan.Cols] - plan.Xz[0], right = plan.Xz[plan.Cols - 1] - plan.Xz[0];
                        tris = TrailRibbonRules.Triangles(plan, !TrailRibbonRules.UpWinding(fwd, right));   // the winding that faces up
                        top = TrailRibbonRules.TopTriangles(plan);
                    }
                    double ms = SkiFrameCost.Ms(w0);
                    var lo = new LaidOut { Plan = plan, Tris = tris, Top = top, All = Flat(tris), Ms = ms };
                    if (tris != null && look.Any && !look.Crossed)
                        LayRelief(lo, look.Shape ?? shape, look, look.Shape != null ? look.Seed : seed);   // the curb and the pile, on this worker too
                    return lo;
                }),
            };
            m_Pending.PrepMs = SkiFrameCost.Ms(t0);
        }

        /// <summary>Stage 2: the layout is done; the height job (vertices + signature points) is scheduled as a CPU height reader.</summary>
        private void ScheduleHeights()
        {
            PendingBuild p = m_Pending;
            if (p.Work.IsFaulted)
            {
                m_Pending = null;
                Exception inner = p.Work.Exception?.GetBaseException() ?? new InvalidOperationException("ribbon layout failed");
                throw new InvalidOperationException($"ribbon layout of {SkiLog.Ent(p.Trail)} failed on the worker thread", inner);
            }
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            LaidOut lo = p.Work.Result;
            p.LayMs = lo.Ms;
            TerrainHeightData hd = m_Terrain.GetHeightData();
            if ((!p.NoRibbon && (lo.Plan == null || lo.Plan.Rows < 2 || lo.Tris == null)) || !hd.isCreated || p.Generation != m_Generation)
            {
                m_Pending = null;   // nothing to draw (a stroke too short), or the terrain went away: Sync queues it again on a change
                return;
            }
            if (p.NoRibbon)
                ScheduleSignature(p, hd);
            else
                ScheduleDrape(p, lo, hd);
            JobHandle readers = p.Job;
            p.Relief = ScheduleRelief(p, lo, hd, ref readers);   // the curb and the pile drape on the same terrain read
            m_Terrain.AddCPUHeightReader(readers);
            p.Heights = true;
            p.ScheduleMs = SkiFrameCost.Ms(t0);
        }

        /// <summary>A build without a ribbon: only the heights of its signature points (into p.Pos).</summary>
        private static void ScheduleSignature(PendingBuild p, TerrainHeightData hd)
        {
            int sig = p.SigCount;
            p.Xz = new NativeArray<float2>(p.SigPoints, Allocator.TempJob);
            p.Lift = new NativeArray<float>(sig, Allocator.TempJob);
            p.Pos = new NativeArray<float3>(sig, Allocator.TempJob);
            p.Nrm = new NativeArray<float3>(sig, Allocator.TempJob);
            p.Job = new RibbonHeightJob { Height = hd, Xz = p.Xz, Lift = p.Lift, Pos = p.Pos, Normal = p.Nrm }.Schedule(sig, 256);
        }

        /// <summary>The drape of a laid plan (a ribbon's or a base runout's): the height job over its vertices and its p.SigCount signature
        /// points, the sag check, the raise, then the mesh frame (tangents, bounds) into p.Job. The caller registers p.Job as a CPU height reader.</summary>
        private static void ScheduleDrape(PendingBuild p, LaidOut lo, TerrainHeightData hd)
        {
            p.Plan = lo.Plan;
            p.Tris = lo.Tris;
            int n = p.Plan.Xz.Length, sig = p.SigCount;   // the grid, the outline points and their skirt points
            p.Xz = new NativeArray<float2>(n + sig, Allocator.TempJob);
            p.Lift = new NativeArray<float>(n + sig, Allocator.TempJob);   // zeroed: the signature points ride along with lift 0
            p.Pos = new NativeArray<float3>(n + sig, Allocator.TempJob);
            p.Nrm = new NativeArray<float3>(n + sig, Allocator.TempJob);
            NativeArray<float2>.Copy(p.Plan.Xz, 0, p.Xz, 0, n);
            NativeArray<float>.Copy(p.Plan.Lift, 0, p.Lift, 0, n);
            for (int i = 0; i < sig; i++)
                p.Xz[n + i] = p.SigPoints[i];
            JobHandle heights = new RibbonHeightJob { Height = hd, Xz = p.Xz, Lift = p.Lift, Pos = p.Pos, Normal = p.Nrm }.Schedule(n + sig, 256);
            // The sag check on the draped heights, then the raise (both read the terrain or wait on it: one reader handle)
            int tris = lo.Top.Length / 3;
            p.Top = new NativeArray<int>(lo.Top, Allocator.TempJob);
            p.Need = new NativeArray<float3>(tris, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            p.Raise = new NativeArray<float>(n, Allocator.TempJob);
            p.Cap = new NativeArray<float>(n, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            for (int i = 0; i < n; i++)
                p.Cap[i] = p.Plan.SagCap != null && i < p.Plan.SagCap.Length ? p.Plan.SagCap[i] : TrailRibbonRules.SagMaxM;
            p.SagStats = new NativeArray<float>(2, Allocator.TempJob);
            JobHandle sag = new RibbonSagJob { Height = hd, Xz = p.Xz, Pos = p.Pos, Top = p.Top, Need = p.Need }.Schedule(tris, 128, heights);
            JobHandle raise = new RibbonRaiseJob { Top = p.Top, Need = p.Need, Cap = p.Cap, Raise = p.Raise, Pos = p.Pos, Stats = p.SagStats, Vertices = n }.Schedule(sag);
            // Tangents and bounds on a worker, behind the raise (no Mesh.Recalculate* on the main thread)
            p.Uv = new NativeArray<float2>(n, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            NativeArray<float2>.Copy(p.Plan.Uv, 0, p.Uv, 0, n);
            p.Idx = new NativeArray<int>(lo.All, Allocator.TempJob);
            p.TanS = new NativeArray<float3>(n, Allocator.TempJob);
            p.TanT = new NativeArray<float3>(n, Allocator.TempJob);
            p.Tan = new NativeArray<float4>(n, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            p.Bounds = new NativeArray<float3>(2, Allocator.TempJob);
            p.Job = new MeshFrameJob
            {
                Pos = p.Pos, Nrm = p.Nrm, Uv = p.Uv, Tri = p.Idx, S = p.TanS, T = p.TanT, Tan = p.Tan, Bounds = p.Bounds, Vertices = n,
                OutlineStart = p.Plan.OutlineStart, OutlinePoints = p.Plan.OutlinePoints,
            }.Schedule(raise);
        }

        /// <summary>Stage 3: the heights are in (TerrainSystem completes its readers before it writes, so the job is done or finishes
        /// here); the mesh data is uploaded into a new mesh (attached at stage 4, AttachMesh).</summary>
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
                int n = p.NoRibbon ? 0 : plan.Xz.Length;
                var sigY = new float[p.SigCount];
                for (int i = 0; i < p.SigCount; i++)
                    sigY[i] = p.Pos[n + i].y;
                r.TerrainSig = TrailRibbonRules.TerrainSignature(sigY, 0, p.SigCount);
                r.SigPoints = p.SigPoints;
                if (p.NoRibbon)
                {
                    ReliefBuild relief = p.Relief;
                    p.Relief = null;   // the relief stages own it now
                    EnsureMaterials();
                    DestroySheet(r);   // the ribbon of a trail turned into a bowl
                    AfterAttach(e, r, relief);
                    m_Built++;
                    return;
                }
                m_SagRaised = (int)p.SagStats[0];
                m_SagMost = p.SagStats[1];
                // A NEW mesh, filled straight from the job's arrays (no managed copy); stage 4 attaches it next frame, so the
                // ribbon never shows a half-written mesh
                Mesh mesh = UploadMesh(p, "SkiTrailRibbon " + SkiLog.Ent(e), out int triCount);
                m_PendingMesh = new PendingMesh
                {
                    Trail = e, R = r, Mesh = mesh, Plan = plan, Triangles = triCount, KeepCount = p.KeepCount, Relief = p.Relief,
                    PrepMs = p.PrepMs, LayMs = p.LayMs, ScheduleMs = p.ScheduleMs,
                    UploadMs = SkiFrameCost.Ms(t0),
                };
                p.Relief = null;   // the mesh stage owns it now
            }
            finally
            {
                Dispose(p);
            }
        }

        /// <summary>A NEW mesh filled straight from a finished drape's arrays (no managed copy): vertices, normals, the MeshFrameJob
        /// tangents and bounds, one submesh per surface.</summary>
        private static Mesh UploadMesh(PendingBuild p, string name, out int triCount)
        {
            int n = p.Plan.Xz.Length;
            var mesh = new Mesh { name = name };
            mesh.indexFormat = n > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(p.Pos, 0, n);
            mesh.SetNormals(p.Nrm, 0, n);
            mesh.SetTangents(p.Tan, 0, n);   // from MeshFrameJob
            mesh.SetUVs(0, p.Uv, 0, n);
            mesh.subMeshCount = TrailRibbonRules.Surfaces;
            triCount = 0;
            for (int s = 0; s < TrailRibbonRules.Surfaces; s++)
            {
                mesh.SetTriangles(p.Tris[s], s, false);
                triCount += p.Tris[s].Length / 3;
            }
            mesh.bounds = BoundsOf(p.Bounds);   // from MeshFrameJob (SetTriangles above computes none)
            return mesh;
        }

        /// <summary>Stage 4: the uploaded mesh swapped onto the ribbon, the old one destroyed. Bounds and tangents come with
        /// the upload (MeshFrameJob), so this stage does not grow with the triangle count; a slide's relief stages follow it.</summary>
        private void AttachMesh()
        {
            PendingMesh pm = m_PendingMesh;
            m_PendingMesh = null;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            Entity e = pm.Trail;
            if (!m_Trails.IsLiveTrail(e) || !m_Ribbons.TryGetValue(e, out Ribbon r) || r != pm.R)
            {
                UnityEngine.Object.Destroy(pm.Mesh);   // deleted or cleared meanwhile: Sync drops the ribbon
                pm.Relief?.Dispose();
                return;
            }
            RibbonPlan plan = pm.Plan;
            Mesh mesh = pm.Mesh;
            EnsureMaterials();   // ready since the first build (MaterialsReady); the synchronous setup only as a fallback
            if (r.Go == null)
            {
                r.Go = new GameObject("SkiTrailRibbon " + SkiLog.Ent(e));
                UnityEngine.Object.DontDestroyOnLoad(r.Go);
                r.Go.AddComponent<MeshFilter>();
                MeshRenderer mr = r.Go.AddComponent<MeshRenderer>();
                SetupSnowRenderer(mr, ShadowCastingMode.Off);   // vanilla lighting inputs (TrailRibbonSystem.Render.cs)
            }
            r.Go.GetComponent<MeshFilter>().sharedMesh = mesh;
            r.Go.GetComponent<MeshRenderer>().sharedMaterials = m_Materials;
            WetTint(r.Go.GetComponent<MeshRenderer>(), r.Melt, r.ShowKey / (float)TrailRibbonRules.ShowSteps);
            r.Go.SetActive(m_Visible);
            if (r.Mesh != null && r.Mesh != mesh)
                UnityEngine.Object.Destroy(r.Mesh);
            r.Mesh = mesh;
            r.Triangles = pm.Triangles;
            AfterAttach(e, r, pm.Relief);   // the relief stages next, or the parts of a slide that ended go now
            double ms = SkiFrameCost.Ms(t0);
            m_Built++;
            double stage = Math.Max(Math.Max(ms, pm.UploadMs), Math.Max(pm.PrepMs, pm.ScheduleMs));
            if (stage > m_StageMsMax)
            {
                m_StageMsMax = stage;
                Mod.Log.Info($"{Tag} [build] {SkiLog.Ent(e)}: {plan.LengthM:F0} m, {plan.Rows} x {plan.Cols} vertices, {r.Triangles} triangles, " +
                             $"{plan.Holes} hole cell(s), {plan.Clipped} clipped cell(s), {plan.OutlineSegments} outline segment(s), {pm.KeepCount} keep-clear point(s); main thread: inputs {pm.PrepMs:F1} ms, height job " +
                             $"{pm.ScheduleMs:F1} ms, mesh upload {pm.UploadMs:F1} ms, attach {ms:F1} ms (one stage per frame; tangents and bounds on a worker); " +
                             $"layout {pm.LayMs:F1} ms on a worker thread (slowest stage so far)");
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
            if (p.Top.IsCreated) p.Top.Dispose();
            if (p.Need.IsCreated) p.Need.Dispose();
            if (p.Raise.IsCreated) p.Raise.Dispose();
            if (p.Cap.IsCreated) p.Cap.Dispose();
            if (p.SagStats.IsCreated) p.SagStats.Dispose();
            if (p.Uv.IsCreated) p.Uv.Dispose();
            if (p.Idx.IsCreated) p.Idx.Dispose();
            if (p.TanS.IsCreated) p.TanS.Dispose();
            if (p.TanT.IsCreated) p.TanT.Dispose();
            if (p.Tan.IsCreated) p.Tan.Dispose();
            if (p.Bounds.IsCreated) p.Bounds.Dispose();
            p.Relief?.Dispose();
            p.Relief = null;
        }

        /// <summary>Drops a build in flight (ribbons hidden, a load): the trail is queued again when it still needs one.</summary>
        private void DropPending()
        {
            if (m_PendingMesh != null)
            {
                PendingMesh pm = m_PendingMesh;
                m_PendingMesh = null;
                UnityEngine.Object.Destroy(pm.Mesh);
                pm.Relief?.Dispose();
                if (pm.R != null)
                {
                    pm.R.ShapeKey = 0;   // forces the next Sync to queue it
                    pm.R.BuiltAt = -1e9f;
                    m_SeenTrails = -1;
                }
            }
            DropRelief(true);
            DropApronWork();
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

        /// <summary>The stations whose ground or banks the trail reaches (into m_Near, from m_Grounds) and their stamp: the ribbon is
        /// laid again when a station there comes, goes or moves.</summary>
        private int GroundsAt(TrailShape shape)
        {
            m_Near.Clear();
            int key = 0;
            foreach (StationGround g in m_Grounds)
                if (TrailRules.Hits(shape, g.Center, g.Radius + StationBank.BankReachM, out _))
                {
                    m_Near.Add(g);
                    unchecked { key = key * 31 + g.Center.GetHashCode() * 7 + g.AxisX.GetHashCode() + 1; }
                }
            return key;
        }

        /// <summary>The points the ribbon stays off: the trail's own props.</summary>
        private float3[] KeepClear(Entity trail)
        {
            var keep = new List<float3>();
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

        // per surface an albedo (2 s) and a normal map (2 s + 1), in TrailRibbonRules.Surface* order; then the pile's
        private static readonly string[] s_TextureNames =
            { "corduroy albedo", "corduroy normal", "chop albedo", "chop normal", "icy albedo", "icy normal", "scour albedo", "scour normal",
              "natural albedo", "natural normal",
              "blocks albedo", "blocks normal", "blocks dirt albedo" };   // the slide's bed and its pile
        private const int BlockTextureFrom = 2 * TrailRibbonRules.Surfaces;   // s_TextureNames from here: AvalancheLookRules.BlockTextureSize px
        private const int ReliefMaterials = 2;    // the pile's: blocks, blocks with the dirt accent

        /// <summary>The textures' pixels (pure TrailRibbonRules and AvalancheLookRules; any thread), in s_TextureNames order: even = albedo,
        /// odd = normal.</summary>
        private static byte[][] TexturePixels() => new[]
        {
            TrailRibbonRules.CorduroyAlbedo(TextureSize), TrailRibbonRules.CorduroyNormal(TextureSize),
            TrailRibbonRules.PackedAlbedo(TrailRibbonRules.NaturalTextureSize), TrailRibbonRules.PackedNormal(TrailRibbonRules.NaturalTextureSize),
            TrailRibbonRules.IcyAlbedo(TextureSize), TrailRibbonRules.IcyNormal(TextureSize),
            AvalancheLookRules.ScourAlbedo(TextureSize), AvalancheLookRules.ScourNormal(TextureSize),
            TrailRibbonRules.NaturalAlbedo(TrailRibbonRules.NaturalTextureSize), TrailRibbonRules.NaturalNormal(TrailRibbonRules.NaturalTextureSize),
            AvalancheLookRules.BlockAlbedo(AvalancheLookRules.BlockTextureSize, false), AvalancheLookRules.BlockNormal(AvalancheLookRules.BlockTextureSize),
            AvalancheLookRules.BlockAlbedo(AvalancheLookRules.BlockTextureSize, true),
        };

        /// <summary>One step of the material setup per call (one frame): the pixels start on a worker thread, then each texture,
        /// then each material. True when the materials are ready. The first build of a session waits for it (a few frames after the
        /// load).</summary>
        private bool MaterialsReady()
        {
            if (m_Materials != null)
                return true;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            if (m_TexturePixels == null)
            {
                m_TexturePixels = Task.Run(() =>
                {
                    long w0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    byte[][] px = TexturePixels();
                    m_PixelsMs = SkiFrameCost.Ms(w0);
                    return px;
                });
                return false;
            }
            if (!m_TexturePixels.IsCompleted)
                return false;
            if (m_TexturePixels.IsFaulted)
            {
                Exception inner = m_TexturePixels.Exception?.GetBaseException() ?? new InvalidOperationException("ribbon textures failed");
                m_TexturePixels = null;
                throw new InvalidOperationException("the ribbon textures failed on the worker thread", inner);
            }
            if (m_Textures == null)
                m_Textures = new Texture2D[s_TextureNames.Length];
            string step;
            if (m_TexturesMade < m_Textures.Length)
            {
                int i = m_TexturesMade++;
                int size = i >= BlockTextureFrom ? AvalancheLookRules.BlockTextureSize : TrailRibbonRules.TextureSizeOf((byte)(i / 2), TextureSize);
                m_Textures[i] = Tex(s_TextureNames[i], m_TexturePixels.Result[i], (i & 1) == 1, size);
                step = s_TextureNames[i];
            }
            else
            {
                if (m_MaterialsBuilding == null)
                    m_MaterialsBuilding = new Material[TrailRibbonRules.Surfaces + ReliefMaterials];
                int s = m_MaterialsMade++;
                m_MaterialsBuilding[s] = s < TrailRibbonRules.Surfaces
                    ? SurfaceMaterial(s)
                    : MaterialFor(s, m_Textures[s == TrailRibbonRules.Surfaces ? BlockTextureFrom : BlockTextureFrom + 2], m_Textures[BlockTextureFrom + 1],
                                  AvalancheLookRules.BlockSmoothness);   // the pile's two
                step = "material " + s;
            }
            double ms = SkiFrameCost.Ms(t0);
            m_MaterialSteps.Add($"{step} {ms:F1}");
            if (m_MaterialsBuilding == null || m_MaterialsMade < m_MaterialsBuilding.Length)
                return false;
            m_ReliefMaterials = new Material[ReliefMaterials];
            Array.Copy(m_MaterialsBuilding, TrailRibbonRules.Surfaces, m_ReliefMaterials, 0, ReliefMaterials);
            Array.Resize(ref m_MaterialsBuilding, TrailRibbonRules.Surfaces);   // the ribbon's renderer takes exactly its five
            m_Materials = m_MaterialsBuilding;
            m_MaterialsBuilding = null;
            m_TexturePixels = null;
            Mod.Log.Info($"{Tag} [material] ready in {m_MaterialSteps.Count} main-thread step(s), one per frame (ms): " +
                         string.Join(", ", m_MaterialSteps) + $"; pixels {m_PixelsMs:F1} ms on a worker thread");
            float3 snow = TrailRibbonRules.SnowLinear;
            Mod.Log.Info($"{Tag} [color] procedural snow albedos, mean " +
                         string.Format(CultureInfo.InvariantCulture, "({0:F3}, {1:F3}, {2:F3})", snow.x, snow.y, snow.z) + " (linear)");
            m_MaterialSteps.Clear();
            return true;
        }

        /// <summary>The natural-snow material for the snow shed roof strips (SnowShedSystem), or null while the staged setup runs (one
        /// step per call, the same steps as a first ribbon build: a city with sheds and no trail still gets it). Shared: never destroy it.
        /// Natural, not packed (no skier ever chopped a roof).</summary>
        internal Material RoofSnowMaterial() => MaterialsReady() ? m_Materials[TrailRibbonRules.SurfaceNatural] : null;

        /// <summary>The materials of a T-bar's track (TBarTrackSystem): groomed snow, and packed snow under the skis. False while the staged
        /// setup runs (one step per call). Shared: never destroy them.</summary>
        internal bool TrackSnowMaterials(out Material snow, out Material packed)
        {
            bool ready = MaterialsReady();
            snow = ready ? m_Materials[TrailRibbonRules.SurfaceGroomed] : null;
            packed = ready ? m_Materials[TrailRibbonRules.SurfacePacked] : null;
            return ready;
        }

        /// <summary>A ribbon surface's material: its albedo, its normal map, its smoothness and its tiling (TrailRibbonRules.TileScale).</summary>
        private Material SurfaceMaterial(int s)
        {
            Material m = MaterialFor(s, m_Textures[2 * s], m_Textures[2 * s + 1], TrailRibbonRules.Smoothness((byte)s));
            float scale = TrailRibbonRules.TileScale((byte)s);
            if (scale != 1f)
                m.SetTextureScale("_BaseColorMap", new Vector2(scale, scale));   // HDRP Lit: _BaseColorMap_ST maps every texture of the layer
            return m;
        }

        private MaterialPropertyBlock m_WetBlock;

        /// <summary>The wet snow of a melting trail (TrailRibbonRules.WetTint) and the gray of thin snow (TrailRibbonRules.ThinTint): a
        /// per-submesh property block over the shared materials' own base color; none (the shared materials as they are) for a full,
        /// dry trail.</summary>
        private void WetTint(MeshRenderer mr, float melt, float show)
        {
            if (mr == null)
                return;
            if (!(melt > 0f) && TrailRibbonRules.ThinShare(show) <= 0f)
            {
                if (mr.HasPropertyBlock())
                    for (int s = 0; s < TrailRibbonRules.Surfaces; s++)
                        mr.SetPropertyBlock(null, s);
                return;
            }
            if (m_WetBlock == null)
                m_WetBlock = new MaterialPropertyBlock();
            float3 w = TrailRibbonRules.WetTint(melt) * TrailRibbonRules.ThinTint(show);
            Color tint = new Color(w.x, w.y, w.z, 1f).gamma;   // the materials' base color is white: tint in linear, hand back sRGB
            for (int s = 0; s < TrailRibbonRules.Surfaces; s++)
            {
                m_WetBlock.Clear();
                m_WetBlock.SetColor("_BaseColor", tint);
                mr.SetPropertyBlock(m_WetBlock, s);
            }
        }

        /// <summary>The materials now, synchronously (a fallback: a build reached stage 4 without the staged setup).</summary>
        private void EnsureMaterials()
        {
            int guard = 64;
            while (!MaterialsReady() && guard-- > 0)
            {
                if (m_TexturePixels != null && !m_TexturePixels.IsCompleted)
                    m_TexturePixels.Wait();
            }
        }

        private static Texture2D Tex(string name, byte[] px, bool linear, int size)
        {
            var t = new Texture2D(size, size, TextureFormat.RGBA32, true, linear)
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

        private Material MaterialFor(int surface, Texture albedo, Texture2D normal, float smoothness)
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
            m.SetFloat("_Smoothness", smoothness);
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

        private static void Destroy(Ribbon r)
        {
            DestroySheet(r);
            DestroyParts(r);
        }

        /// <summary>The ribbon itself goes, a slide's parts stay.</summary>
        private static void DestroySheet(Ribbon r)
        {
            if (r.Go != null)
                UnityEngine.Object.Destroy(r.Go);
            if (r.Mesh != null)
                UnityEngine.Object.Destroy(r.Mesh);
            r.Go = null;
            r.Mesh = null;
            r.Triangles = 0;
        }

        private void ClearAll()
        {
            m_Generation++;
            if (m_Pending != null)
            {
                Dispose(m_Pending);
                m_Pending = null;
            }
            if (m_PendingMesh != null)
            {
                UnityEngine.Object.Destroy(m_PendingMesh.Mesh);
                m_PendingMesh.Relief?.Dispose();
                m_PendingMesh = null;
            }
            DropRelief(false);
            ClearMapSlides();
            ClearAprons();
            ClearDeckSnow();
            foreach (Ribbon r in m_Ribbons.Values)
                Destroy(r);
            m_Ribbons.Clear();
            m_SlideRibbons.Clear();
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
