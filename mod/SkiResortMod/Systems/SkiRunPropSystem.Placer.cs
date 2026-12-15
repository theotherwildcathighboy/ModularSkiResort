// The run prop placer: it walks a run's border by distance (RunPropPlacerRules). It stands guns, hydrants and masts as free-standing objects
// tagged SkiRunPropMember, never Secondary children vanilla would reap. It rebuilds when a run's outline or slider changes, after the settle
// (RunPropDensityRules.NextStable). It diffs against what stands and spreads the work over frames (MaxOpsPerFrame). It removes props in this
// same phase when the run carries Deleted. Bulldoze, hub trash, delete mode, the sign cascade and delete-all all mark the area before Modification4B.
// Old saves: the load sweep deletes the run's vanilla corner props once (Secondary + Owner == run). This is idempotent, and they cannot come back
// with the corner chances at 0. Game mode only. House contract: ARMED line, one-shot "!!!" catch, one [cost] line per rebuild burst.
// Trails take the same walk along their two walls (TrailPropRules): a trail re-plans when its plan key moves (TrailPropRules.PlanKey: its
// own inputs and terrain, the trails, stations and lines within its reach), the diff keeps what stands, its props carry m_Run = the trail.
// Engine notes: EngineNotes/SkiRunPropSystem.md, EngineNotes/SkiRunPropMember.md

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Colossal.Serialization.Entities;
using Game;
using Game.Areas;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRunPropSystem
    {
        /// <summary>Budgets per frame: objects created or deleted, and runs planned. A 2 km run at the closest spacing is about 100 props, so a
        /// long run or a slider settle spreads over a few frames.</summary>
        private const int MaxOpsPerFrame = 48;
        private const int MaxPlansPerFrame = 8;
        /// <summary>The frame's time for plans and ops: a further plan starts only when the time spent plus the burst's slowest plan so far
        /// fits, and the ops after the plans stop at it. A frame with no op yet always plans one run, and a frame's first ops call always
        /// applies one op, so the queue drains.</summary>
        private const double PlanBudgetMs = 2.5;

        private enum OpKind : byte { Delete, Create, Applied }

        private struct Op
        {
            public OpKind Kind;
            public Entity Run;
            public Entity Target;     // Delete
            public PlacedProp Prop;   // Create
            public int Key;           // Applied
        }

        private TerrainSystem m_TerrainSystem;
        private EntityQuery m_MemberQuery;
        private EntityQuery m_DeletedAreaQuery;
        private EntityQuery m_DeletedTrailQuery;
        private EntityQuery m_FreshRunQuery;
        private EntityQuery m_AllRunQuery;

        // prefab -> RunKind, the kinds the placer can stand props on (session cache, ResolveRunPrefabs).
        private readonly Dictionary<Entity, int> m_RunKindOf = new Dictionary<Entity, int>();

        // RunPropPlacerRules.Props index -> prefab. Null = not found (session cache).
        private Entity[] m_PropPrefabs;
        private readonly Dictionary<Entity, int> m_PropIndexOf = new Dictionary<Entity, int>();
        private bool m_PropsResolved;
        private int m_PropsFound;

        // Per load.
        private bool m_PlacerLive;
        private bool m_PlacerDisabled;
        private ErrorLatch m_PlacerError;
        private bool m_LoadSweepDue;
        private bool m_ChangedThisFrame;
        private int m_Stable;
        private readonly HashSet<Entity> m_Dirty = new HashSet<Entity>();
        private readonly Queue<Entity> m_PlanQueue = new Queue<Entity>();
        private readonly HashSet<Entity> m_PlanQueued = new HashSet<Entity>();
        private readonly Queue<Op> m_Ops = new Queue<Op>();

        // The burst the [cost] line reports: from the first queued run to the last op.
        private bool m_BurstOn;
        private int m_BurstRuns, m_BurstCreated, m_BurstDeleted, m_BurstKept, m_BurstFrames;
        private long m_BurstTicks, m_BurstMaxTicks;
        // the burst's slowest plan: its time, the walk inside it, its slot tests and the segments they read, the near trails indexed
        private long m_BurstPlanMaxTicks, m_BurstPlanWalkTicks, m_PlanWalkTicks, m_BurstPlanTicks, m_BurstOpTicks;
        private int m_BurstPlanTests, m_BurstPlanSegments, m_BurstPlanNear, m_BlockedTests;

        // Scratch (main thread, reused).
        private readonly List<PlacedProp> m_Plan = new List<PlacedProp>(128);
        private readonly List<StandingProp> m_Standing = new List<StandingProp>(128);
        private readonly List<Entity> m_StandingEntities = new List<Entity>(128);
        private readonly List<int> m_ToCreate = new List<int>(128);
        private readonly List<int> m_ToRemove = new List<int>(128);

        // Trails: the version and density the last note saw, and a stamp per trail that moves when its props change (the ribbon's
        // keep-clear key).
        private TrailSystem m_Trails;
        private int m_SeenTrailVersion = int.MinValue;
        private int m_SeenDensity = -1;
        private readonly Dictionary<Entity, int> m_TrailPropStamp = new Dictionary<Entity, int>();
        private readonly TrailPlanKeys<Entity> m_TrailPlanKey = new TrailPlanKeys<Entity>();   // the key each trail was last planned on
        private readonly List<float4> m_KeyLines = new List<float4>();
        private readonly List<float2> m_KeyMasts = new List<float2>();
        private readonly List<TrailPropRules.PlanNeighbor> m_Neighbors = new List<TrailPropRules.PlanNeighbor>();   // parallel to Trails()
        private readonly List<TrailSystem.Entry> m_Near = new List<TrailSystem.Entry>();   // the trails one plan reads (TrailPropRules.Touches)
        private readonly List<float2> m_StationTops = new List<float2>();
        private readonly List<float2> m_ParkMasts = new List<float2>();   // a lit park's halfpipe masts (TerrainParkRules.PipeMastPoints)
        private readonly List<float2> m_StationBottoms = new List<float2>();
        private const float StationKeepOutM = TrailPropRules.StationKeepOutM;

        /// <summary>Moves whenever any trail's props were created or deleted (TrailRibbonSystem re-reads its keep-clear points then).</summary>
        internal int TrailPropsChanged { get; private set; }

        /// <summary>The trail's props stamp: equal values = the same standing props.</summary>
        internal int TrailPropStamp(Entity trail) => m_TrailPropStamp.TryGetValue(trail, out int v) ? v : 0;

        /// <summary>The density (percent), clamped to the slider's range.</summary>
        internal static int TrailDensityPct()
        {
            int v = Mod.Settings?.TrailPropDensityPct ?? SkiResortMod.Settings.SkiResortSettings.DefaultTrailPropDensityPct;
            return math.clamp(v, SkiResortMod.Settings.SkiResortSettings.TrailPropDensityMinPct, SkiResortMod.Settings.SkiResortSettings.TrailPropDensityMaxPct);
        }

        private void CreatePlacerQueries()
        {
            m_TerrainSystem = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_MemberQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<SkiRunPropMember>() },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>(),
                },
            });
            // Every area deleted this frame (a vanilla one too, filtered by prefab). Deleted stands until CleanUp. Each delete path marks
            // the area before Modification4B (tool apply, PostTool, the sign cascade in Modification2).
            m_DeletedAreaQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Area>(),
                    ComponentType.ReadOnly<Game.Areas.Surface>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                    ComponentType.ReadOnly<Deleted>(),
                },
                None = new[] { ComponentType.ReadOnly<Temp>() },
            });
            // A deleted trail (TrailSystem at PostTool, the sign cascade at Modification2) takes its props too (a converted run's props are
            // re-placed along its trail; guns and lights go along trail edges).
            m_DeletedTrailQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<SkiTrail>(), ComponentType.ReadOnly<Deleted>() },
                None = new[] { ComponentType.ReadOnly<Temp>() },
            });
            m_FreshRunQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Area>(),
                    ComponentType.ReadOnly<Game.Areas.Surface>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                    ComponentType.ReadOnly<Node>(),
                },
                Any = new[]
                {
                    ComponentType.ReadOnly<Created>(),
                    ComponentType.ReadOnly<Updated>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>(),
                },
            });
            m_AllRunQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Area>(),
                    ComponentType.ReadOnly<Game.Areas.Surface>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                    ComponentType.ReadOnly<Node>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>(),
                },
            });
        }

        /// <summary>The first plan and the first creates and deletes of a process pay the first-use compile of the placer's code (the first
        /// plan of a load ran 9 ms where the next ten ran 1 ms each): its call tree is compiled on a worker (SkiWarmUp) at the first Game-mode
        /// preload. The [warm] line needs diagnostics.</summary>
        private static readonly WarmWalk s_Warm = new WarmWalk("Props [warm]: the placer's call tree",
            typeof(SkiRunPropSystem), typeof(RunPropPlacerRules), typeof(TrailPropRules), typeof(TrailSurfaceHits), typeof(RunPropDensityRules),
            typeof(RunAreaEmit));

        /// <summary>Never throws (GameSystemBase disables a system whose OnGamePreload throws; Start catches).</summary>
        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            if (mode == GameMode.Game)
                s_Warm.Start();
        }

        /// <summary>Per-load setup (own try/catch). Non-Game load: the corner chances go back to the prefab values. The placer stays off.</summary>
        private void LoadPlacer(GameMode mode)
        {
            m_PlacerLive = false;
            m_PlacerDisabled = false;
            m_LoadSweepDue = false;
            m_ChangedThisFrame = false;
            m_Stable = 0;
            m_Dirty.Clear();
            m_PlanQueue.Clear();
            m_PlanQueued.Clear();
            m_Ops.Clear();
            m_BurstOn = false;
            m_SeenTrailVersion = int.MinValue;
            m_SeenDensity = -1;
            m_TrailPropStamp.Clear();
            m_TrailPlanKey.Clear();

            try
            {
                if (mode != GameMode.Game)
                {
                    if (m_CornersStopped)
                    {
                        WriteCorners(false);
                        Mod.Log.Info($"Props: corner chances written back to the prefab values ({mode}: no run props outside a game; hygiene only)");
                    }
                    return;
                }

                RecordCorners();
                int stopped = WriteCorners(true);
                ResolveProps();
                if (m_RunKindOf.Count == 0 || m_PropsFound == 0)
                {
                    Mod.Log.Info("Props: placer inert — " + (m_RunKindOf.Count == 0 ? "no run prefab with props" : "no prop prefab found") +
                                 " (expected pre-import)");
                    return;
                }
                m_PlacerLive = true;
                m_LoadSweepDue = true;
                SkiLog.Armed("Props placer", $"Props: placer ARMED — walks {m_RunKindOf.Count} run kind(s) by distance, {m_PropsFound} of " +
                             $"{RunPropPlacerRules.Props.Length} prop prefab(s) found; per-run sliders Off or " +
                             $"{RunPropPlacerRules.SpacingMinM}..{RunPropPlacerRules.SpacingMaxM} m step {RunPropPlacerRules.SpacingStepM}; defaults guns " +
                             $"snowmaking {RunPropPlacerRules.GunSpacingSnowmakingM} m, night {RunPropPlacerRules.GunSpacingNightM} m, cat track " +
                             $"{RunPropPlacerRules.GunSpacingCatTrackM} m, lights night {RunPropPlacerRules.LightSpacingNightM} m, cat track off; " +
                             $"{m_CornerEntries.Count} vanilla corner entr(ies) at chance 0; re-places {RunPropDensityRules.SettleFrames} " +
                             $"frames after a change, at most {MaxOpsPerFrame} objects and {MaxPlansPerFrame} plans per frame (the sliders are the Snowmaking " +
                             "and Lights features: snow and upkeep read them through FeaturesOf)");
                Mod.Log.Info($"Props [corners]: {stopped} vanilla corner entr(ies) set to chance 0 at this load");
            }
            catch (Exception e)
            {
                PlacerFailed(e);
            }
        }

        private void UpdatePlacer()
        {
            if (!m_PlacerLive || m_PlacerDisabled)
                return;
            try
            {
                long t0 = Stopwatch.GetTimestamp();
                CascadeDeletes();
                if (!ResortPresence.Present)
                    return;
                if (m_LoadSweepDue)
                    LoadSweep();
                NoteFreshRuns();
                NoteTrails();
                Settle();
                StepQueue(t0);
                if (SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn)
                    s_Warm.Flush();   // once per process, after StepQueue's timer
            }
            catch (Exception e)
            {
                PlacerFailed(e);
            }
        }

        /// <summary>The placer's catch: one "!!!" per load, placer off until the next game load. Standing props stay, and the bridge keeps working.</summary>
        private void PlacerFailed(Exception e)
        {
            m_PlacerDisabled = true;
            m_Ops.Clear();
            m_PlanQueue.Clear();
            m_PlanQueued.Clear();
            if (m_PlacerError.Take())
                Mod.Log.Error($"!!! {nameof(SkiRunPropSystem)} placer EXCEPTION — run props frozen until the next game load (runs keep the props " +
                              $"they have). Please report this stack:\n{e}");
        }

        // --- For the hub -----------------------------------------------------------------------------------------------------------

        /// <summary>A run's spacings for the hub's row: meters, 0 = off, -1 = this kind carries none. False when the run is not one of the
        /// kinds the placer walks.</summary>
        internal bool TryGetSpacing(Entity run, out int gunM, out int lightM)
        {
            gunM = lightM = -1;
            if (!EntityManager.Exists(run) || !EntityManager.HasComponent<PrefabRef>(run) ||
                !m_RunKindOf.TryGetValue(EntityManager.GetComponentData<PrefabRef>(run).m_Prefab, out int kind))
                return false;
            bool has = EntityManager.HasComponent<SkiRunPropSettings>(run);
            SkiRunPropSettings settings = has ? EntityManager.GetComponentData<SkiRunPropSettings>(run) : default;
            if (RunPropPlacerRules.CarriesGuns(kind))
                gunM = has ? settings.m_GunSpacingM : RunPropPlacerRules.DefaultGunSpacing(kind);
            if (RunPropPlacerRules.CarriesLights(kind))
                lightM = has ? settings.m_LightSpacingM : RunPropPlacerRules.DefaultLightSpacing(kind);
            return true;
        }

        /// <summary>THE features of a built run. <paramref name="kind"/> is its prefab kind (the caller's own
        /// classification: catalog row, injection set, ownership KindOf). The spacings are its saved SkiRunPropSettings, or the kind's defaults
        /// before the placer gave it settings. So a preset prefab answers its kind's features from the first frame. Every snow, bill, score
        /// and prop decision that depends on a slider reads it through here or CatTrackGunsOn (tools/check-run-props.js). Main thread. One
        /// component read.</summary>
        internal RunFeatures FeaturesOf(Entity run, int kind)
        {
            if (run != Entity.Null && EntityManager.Exists(run) && EntityManager.HasComponent<SkiRunPropSettings>(run))
            {
                SkiRunPropSettings s = EntityManager.GetComponentData<SkiRunPropSettings>(run);
                return RunFeatures.FromSpacings(kind, s.m_GunSpacingM, s.m_LightSpacingM);
            }
            return RunFeatures.FromSpacings(kind, RunPropPlacerRules.DefaultGunSpacing(kind), RunPropPlacerRules.DefaultLightSpacing(kind));
        }

        /// <summary>Whether a cat track's snow guns are on (its gun value above Off, the kind's default 60 m before the placer gave it
        /// settings) = FeaturesOf(run, CatTrack).Snowmaking. SkiRunUpkeepSystem and the hub's cost row pass it to
        /// SnowGunPlumeRules.TrackBilledHa, so a track set to Off bills nothing. Main thread. One component read.</summary>
        internal bool CatTrackGunsOn(Entity run)
        {
            if (run == Entity.Null || !EntityManager.Exists(run) || !EntityManager.HasComponent<SkiRunPropSettings>(run))
                return RunPropPlacerRules.GunsOn(RunPropPlacerRules.DefaultGunSpacing((int)RunKind.CatTrack));
            return RunPropPlacerRules.GunsOn(EntityManager.GetComponentData<SkiRunPropSettings>(run).m_GunSpacingM);
        }

        /// <summary>A hub slider step. A plain component write (no structural change, nothing deleted): the placer re-places after the settle.
        /// False when the run or the kind cannot take it, or the placer is off.</summary>
        internal bool SetSpacing(Entity run, bool lights, int meters)
        {
            if (!m_PlacerLive || m_PlacerDisabled || !EntityManager.Exists(run) || EntityManager.HasComponent<Deleted>(run) ||
                !EntityManager.HasComponent<SkiRunPropSettings>(run) || !EntityManager.HasComponent<PrefabRef>(run) ||
                !m_RunKindOf.TryGetValue(EntityManager.GetComponentData<PrefabRef>(run).m_Prefab, out int kind))
                return false;
            if (lights ? !RunPropPlacerRules.CarriesLights(kind) : !RunPropPlacerRules.CarriesGuns(kind))
                return false;
            SkiRunPropSettings settings = EntityManager.GetComponentData<SkiRunPropSettings>(run);
            int value = RunPropPlacerRules.ClampSpacing(meters);
            if (lights)
                settings.m_LightSpacingM = value;
            else
                settings.m_GunSpacingM = value;
            EntityManager.SetComponentData(run, settings);
            NoteRun(run, kind, settings);
            return true;
        }

        /// <summary>A new run's features chosen before it stood (Quick runs' snowmaking and lit runs, the draw row): both
        /// sliders at once, added when the placer has not given the run its defaults yet. The caller settles the steps
        /// (SkiRunOwnershipSystem.SettleFeatureSteps). An unbound run pays them when it binds. False for a run the placer does not walk.</summary>
        internal bool SeedSpacing(Entity run, int gunM, int lightM)
        {
            if (!EntityManager.Exists(run) || EntityManager.HasComponent<Deleted>(run) || !EntityManager.HasComponent<PrefabRef>(run) ||
                !m_RunKindOf.TryGetValue(EntityManager.GetComponentData<PrefabRef>(run).m_Prefab, out int kind))
                return false;
            var settings = new SkiRunPropSettings(
                RunPropPlacerRules.CarriesGuns(kind) ? RunPropPlacerRules.ClampSpacing(gunM) : RunPropPlacerRules.SpacingOff,
                RunPropPlacerRules.CarriesLights(kind) ? RunPropPlacerRules.ClampSpacing(lightM) : RunPropPlacerRules.SpacingOff);
            if (EntityManager.HasComponent<SkiRunPropSettings>(run))
                EntityManager.SetComponentData(run, settings);
            else
                EntityManager.AddComponentData(run, settings);
            if (m_PlacerLive && !m_PlacerDisabled)
                NoteRun(run, kind, settings);
            return true;
        }

        // --- Deletes -------------------------------------------------------------------------------------------------------------------

        /// <summary>This frame's deleted runs lose their props: every delete path ends in a Deleted tag on the area. Props deleted
        /// here reach the search tree at Modification5 like vanilla's own (SecondaryObjectSystem deletes in this phase too).</summary>
        private void CascadeDeletes()
        {
            if (m_DeletedAreaQuery.IsEmptyIgnoreFilter && m_DeletedTrailQuery.IsEmptyIgnoreFilter)
                return;
            HashSet<Entity> gone = null;
            using (var trails = m_DeletedTrailQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < trails.Length; i++)
                    (gone ??= new HashSet<Entity>()).Add(trails[i]);
            }
            using (var areas = m_DeletedAreaQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < areas.Length; i++)
                {
                    if (!m_RunKindOf.ContainsKey(EntityManager.GetComponentData<PrefabRef>(areas[i]).m_Prefab))
                        continue;
                    (gone ??= new HashSet<Entity>()).Add(areas[i]);
                    m_Dirty.Remove(areas[i]);
                }
            }
            if (gone == null)
                return;
            int deleted = DeleteMembersWhere((run, exists) => gone.Contains(run));
            Mod.Log.Info($"Props: {gone.Count} run(s) deleted, {deleted} placed prop(s) with them");
        }

        private int DeleteMembersWhere(Func<Entity, bool, bool> match)
        {
            int deleted = 0;
            using (var members = m_MemberQuery.ToEntityArray(Allocator.Temp))
            using (var tags = m_MemberQuery.ToComponentDataArray<SkiRunPropMember>(Allocator.Temp))
            {
                for (int i = 0; i < members.Length; i++)
                {
                    Entity run = tags[i].m_Run;
                    if (!match(run, run != Entity.Null && EntityManager.Exists(run)))
                        continue;
                    RunAreaEmit.DeleteLikeBulldozer(EntityManager, members[i]);
                    deleted++;
                }
            }
            return deleted;
        }

        // --- Load sweep ----------------------------------------------------------------------------------------------------------------

        /// <summary>Once per load, on the first frame with a resort: an old save's corner props go. Orphan tags go. Every run of a walked kind
        /// gets its settings and is compared with what stands. Saved props whose key still matches stay untouched.</summary>
        private void LoadSweep()
        {
            m_LoadSweepDue = false;
            int runs = 0, convertedRuns = 0, guns = 0, hydrants = 0, masts = 0, empties = 0, others = 0, added = 0;
            var corner = new List<Entity>();
            var carried = new List<Entity>();
            using (var areas = m_AllRunQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < areas.Length; i++)
                {
                    Entity run = areas[i];
                    Entity prefab = EntityManager.GetComponentData<PrefabRef>(run).m_Prefab;
                    if (!m_RunPrefabs.Contains(prefab))
                        continue;
                    runs++;
                    if (m_RunKindOf.ContainsKey(prefab))
                        carried.Add(run);
                    if (!EntityManager.HasBuffer<Game.Objects.SubObject>(run))
                        continue;
                    DynamicBuffer<Game.Objects.SubObject> buffer = EntityManager.GetBuffer<Game.Objects.SubObject>(run, isReadOnly: true);
                    int before = corner.Count;
                    for (int k = 0; k < buffer.Length; k++)
                    {
                        Entity child = buffer[k].m_SubObject;
                        if (!EntityManager.Exists(child) || EntityManager.HasComponent<Deleted>(child) || EntityManager.HasComponent<Temp>(child) ||
                            !EntityManager.HasComponent<Game.Objects.Secondary>(child) || !EntityManager.HasComponent<Owner>(child) ||
                            EntityManager.GetComponentData<Owner>(child).m_Owner != run)
                            continue;
                        corner.Add(child);
                    }
                    if (corner.Count > before)
                        convertedRuns++;
                }
            }

            // Mutate after collecting: structural changes invalidate the buffers. Same phase and same shape as vanilla's own reap
            // (SecondaryObjectSystem.cs:1195-1206). SecondaryObjectReferencesSystem removes them from the run's buffer at Modification5.
            for (int i = 0; i < corner.Count; i++)
            {
                Entity child = corner[i];
                string name = EntityManager.HasComponent<PrefabRef>(child)
                    ? m_PrefabSystem.GetPrefabName(EntityManager.GetComponentData<PrefabRef>(child).m_Prefab)
                    : null;
                bool mast = name != null && name.StartsWith("SkiPisteFloodlight", StringComparison.Ordinal);
                switch (RunPropDensityRules.ClassOf(name, mast))
                {
                    case RunPropDensityRules.ClassGun: guns++; break;
                    case RunPropDensityRules.ClassHydrant: hydrants++; break;
                    case RunPropDensityRules.ClassMast: masts++; break;
                    case RunPropDensityRules.ClassEmpty: empties++; break;
                    default: others++; break;
                }
                RunAreaEmit.DeleteLikeBulldozer(EntityManager, child);
            }

            int orphans = DeleteMembersWhere((run, exists) => !exists || EntityManager.HasComponent<Deleted>(run));

            for (int i = 0; i < carried.Count; i++)
            {
                Entity run = carried[i];
                int kind = m_RunKindOf[EntityManager.GetComponentData<PrefabRef>(run).m_Prefab];
                if (!EntityManager.HasComponent<SkiRunPropSettings>(run))
                {
                    EntityManager.AddComponentData(run, new SkiRunPropSettings(RunPropPlacerRules.DefaultGunSpacing(kind), RunPropPlacerRules.DefaultLightSpacing(kind)));
                    added++;
                }
                NoteRun(run, kind, EntityManager.GetComponentData<SkiRunPropSettings>(run));
            }

            Mod.Log.Info($"Props: load sweep — {runs} run surface(s), {carried.Count} of a walked kind ({added} took default spacings); " +
                         (corner.Count > 0
                             ? $"converted old corner props on {convertedRuns} run(s): removed guns {guns}, hydrants {hydrants}, masts {masts}, empty markers {empties}, other {others}"
                             : "no old corner props") +
                         $"; {orphans} orphan placed prop(s) removed; {m_Dirty.Count} run(s) to re-place");
        }

        // --- Change detection ----------------------------------------------------------------------------------------------------------

        private void NoteFreshRuns()
        {
            if (m_FreshRunQuery.IsEmptyIgnoreFilter)
                return;
            List<Entity> fresh = null;
            using (var areas = m_FreshRunQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < areas.Length; i++)
                {
                    if (m_RunKindOf.ContainsKey(EntityManager.GetComponentData<PrefabRef>(areas[i]).m_Prefab))
                        (fresh ??= new List<Entity>()).Add(areas[i]);
                }
            }
            if (fresh == null)
                return;
            // Mutate after collecting.
            for (int i = 0; i < fresh.Count; i++)
            {
                Entity run = fresh[i];
                int kind = m_RunKindOf[EntityManager.GetComponentData<PrefabRef>(run).m_Prefab];
                if (!EntityManager.HasComponent<SkiRunPropSettings>(run))
                    EntityManager.AddComponentData(run, new SkiRunPropSettings(RunPropPlacerRules.DefaultGunSpacing(kind), RunPropPlacerRules.DefaultLightSpacing(kind)));
                NoteRun(run, kind, EntityManager.GetComponentData<SkiRunPropSettings>(run));
            }
        }

        /// <summary>Trails: when any trail or the density changed, a trail is dirty when its plan key moved (TrailPropRules.PlanKey). The key
        /// reads the trail and what lies within its reach (NeighborsKey), so a flag that changes no prop re-plans nothing, and a shape
        /// edit re-plans the edited trail and the trails whose reach it enters, leaves or crosses.</summary>
        private void NoteTrails()
        {
            int density = TrailDensityPct();
            if (m_Trails.Version == m_SeenTrailVersion && density == m_SeenDensity)
                return;
            m_SeenTrailVersion = m_Trails.Version;
            m_SeenDensity = density;
            IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
            FillNeighbors(trails);
            m_Trails.LiftStations(m_StationTops, m_StationBottoms);
            bool any = false;
            for (int i = 0; i < trails.Count; i++)
            {
                TrailSystem.Entry e = trails[i];
                uint key = TrailKeyOf(e.Entity, e.Shape, e.Trail, density, m_Trails.HeightsAt(e.Shape?.Pos));
                if (!m_TrailPlanKey.Note(e.Entity, key))
                    continue;
                m_Dirty.Add(e.Entity);
                any = true;
            }
            m_TrailPlanKey.Keep(m_Trails.IsLiveTrail);
            if (any)
                m_ChangedThisFrame = true;
        }

        /// <summary>One trail's plan key (TrailPropRules.PlanKey) from its inputs now: <paramref name="heights"/> under its spine and its
        /// neighbors (m_Neighbors and the stations as FillNeighbors and LiftStations left them).</summary>
        private uint TrailKeyOf(Entity trail, TrailShape shape, SkiTrail t, int density, float[] heights)
        {
            float4 reach = PlanReach(trail, shape, t.m_Flags, m_KeyMasts);
            List<float4> lines = null;
            if (m_KeyMasts.Count > 0)
            {
                CopyLines(m_KeyLines);
                lines = m_KeyLines;
            }
            uint near = TrailPropRules.NeighborsKey(reach, m_Neighbors, m_StationTops, m_StationBottoms, lines, TerrainParkRules.LineClearM);
            return TrailPropRules.PlanKey(shape, t.m_Kind, t.m_Flags, t.PropGunM, t.PropLightM, density, ParkPlanKey(trail),
                TrailPropRules.HeightsHash(heights), near);
        }

        /// <summary>Where the trail's plan can look (TrailPropRules.SlotBox), its halfpipe mast points included (<paramref name="masts"/>
        /// gets them, before the clear rule).</summary>
        private float4 PlanReach(Entity trail, TrailShape shape, int flags, List<float2> masts)
        {
            TerrainParkRules.PipeMastPoints(shape, m_Trails.FeaturesOf(trail), flags, masts);
            return TrailPropRules.Include(TrailPropRules.SlotBox(shape), masts);
        }

        /// <summary>The lift line chords (none before the census runs).</summary>
        private void CopyLines(List<float4> into)
        {
            if (m_LiftCensus == null)
                m_LiftCensus = World.GetExistingSystemManaged<LiftCensusSystem>();
            if (m_LiftCensus == null)
                into.Clear();
            else
                m_LiftCensus.CopyLineChords(into);
        }

        /// <summary>m_Neighbors, parallel to <paramref name="trails"/>: each trail's surface box and hash (TrailPropRules.PlanNeighbor). A bowl
        /// blocks by its mask (CoverageRules.Hits): the mask's bounds, and its outline in the hash.</summary>
        private void FillNeighbors(IReadOnlyList<TrailSystem.Entry> trails)
        {
            m_Neighbors.Clear();
            for (int i = 0; i < trails.Count; i++)
            {
                TrailSystem.Entry e = trails[i];
                var n = new TrailPropRules.PlanNeighbor
                {
                    Box = TrailPropRules.SurfaceBox(e.Shape),
                    Hash = TrailPropRules.ShapeHash(e.Shape, e.Trail.m_Kind),
                };
                if (e.Trail.m_Kind == TrailRules.TrailBowl)
                {
                    TrailSystem.BowlInfo info = m_Trails.InfoOf(e.Entity);
                    n.Box = info != null && info.Mask != null && info.Facts.Max.x > info.Facts.Min.x
                        ? new float4(info.Facts.Min, info.Facts.Max)
                        : TrailPropRules.NoBox;
                    if (info?.Outline != null)
                        unchecked
                        {
                            foreach (float2[] loop in info.Outline)
                                for (int k = 0; k < loop.Length; k++)
                                    n.Hash += TrailPropRules.PointHash(loop[k]) * 31u;
                        }
                }
                m_Neighbors.Add(n);
            }
        }

        /// <summary>A trail's park features as a key (0 without a buffer).</summary>
        private uint ParkPlanKey(Entity trail)
        {
            if (!EntityManager.HasBuffer<SkiTrailFeature>(trail))
                return 0u;
            DynamicBuffer<SkiTrailFeature> buf = EntityManager.GetBuffer<SkiTrailFeature>(trail, true);
            uint h = 2166136261u;
            for (int i = 0; i < buf.Length; i++)
                h = TrailPropRules.MixFeature(h, buf[i].m_X, buf[i].m_Z, buf[i].m_Kind, buf[i].m_Size, buf[i].m_Flags);
            return h;
        }

        /// <summary>A run is dirty when the key of what its ring and sliders ask for differs from the key of what stands.</summary>
        private void NoteRun(Entity run, int kind, SkiRunPropSettings settings)
        {
            PlacerRing ring = ReadRing(run);
            int key = AppliedKeyOf(run, RunPropPlacerRules.RingKey(ring, kind, settings.m_GunSpacingM, settings.m_LightSpacingM));
            if (key == settings.m_AppliedKey)
            {
                m_Dirty.Remove(run);
                return;
            }
            m_Dirty.Add(run);
            m_ChangedThisFrame = true;
        }

        private PlacerRing ReadRing(Entity run)
        {
            DynamicBuffer<Node> nodes = EntityManager.GetBuffer<Node>(run, isReadOnly: true);
            int n = nodes.Length;
            var x = new float[n];
            var y = new float[n];
            var z = new float[n];
            for (int i = 0; i < n; i++)
            {
                float3 p = nodes[i].m_Position;
                x[i] = p.x;
                y[i] = p.y;
                z[i] = p.z;
            }
            return new PlacerRing(x, y, z, n);
        }

        /// <summary>The settle rule: dirty runs wait until nothing changed for SettleFrames updates, so a drag rebuilds once.</summary>
        private void Settle()
        {
            m_Stable = RunPropDensityRules.NextStable(m_Stable, m_ChangedThisFrame);
            m_ChangedThisFrame = false;
            if (m_Dirty.Count == 0 || m_Stable < RunPropDensityRules.SettleFrames)
                return;
            foreach (Entity run in m_Dirty)
            {
                if (m_PlanQueued.Add(run))
                    m_PlanQueue.Enqueue(run);
            }
            m_Dirty.Clear();
        }

        // --- Plan and apply ------------------------------------------------------------------------------------------------------------

        private void StepQueue(long t0)
        {
            if (m_PlanQueue.Count == 0 && m_Ops.Count == 0)
                return;
            if (!m_BurstOn)
            {
                m_BurstOn = true;
                m_BurstRuns = m_BurstCreated = m_BurstDeleted = m_BurstKept = m_BurstFrames = 0;
                m_BurstTicks = m_BurstMaxTicks = 0;
                m_BurstPlanMaxTicks = m_BurstPlanWalkTicks = m_BurstPlanTicks = m_BurstOpTicks = 0;
                m_BurstPlanTests = m_BurstPlanSegments = m_BurstPlanNear = 0;
            }

            int ops = ApplyOps(0, t0, true);
            if (m_Ops.Count == 0 && m_PlanQueue.Count > 0)
            {
                using (var members = m_MemberQuery.ToEntityArray(Allocator.Temp))
                using (var tags = m_MemberQuery.ToComponentDataArray<SkiRunPropMember>(Allocator.Temp))
                {
                    for (int plans = 0; plans < MaxPlansPerFrame && m_PlanQueue.Count > 0 && m_Ops.Count < MaxOpsPerFrame &&
                                        RunPropDensityRules.MayPlan(plans, ops, SkiFrameCost.Ms(t0), SkiFrameCost.TicksMs(m_BurstPlanMaxTicks), PlanBudgetMs); plans++)
                    {
                        Entity run = m_PlanQueue.Dequeue();
                        m_PlanQueued.Remove(run);
                        PlanRun(run, members, tags);
                    }
                }
                ops = ApplyOps(ops, t0, false);
            }

            long ticks = Stopwatch.GetTimestamp() - t0;
            m_BurstFrames++;
            m_BurstTicks += ticks;
            if (ticks > m_BurstMaxTicks)
                m_BurstMaxTicks = ticks;
            if (m_PlanQueue.Count == 0 && m_Ops.Count == 0)
                EndBurst();
        }

        /// <summary>One plan, timed: the burst keeps its slowest plan (the walk, the slot tests) for the [cost] line, and that cost predicts
        /// the next plan's for the frame budget.</summary>
        private void PlanRun(Entity run, NativeArray<Entity> members, NativeArray<SkiRunPropMember> tags)
        {
            s_Warm.Note("plan");
            long p0 = Stopwatch.GetTimestamp();
            m_PlanWalkTicks = 0;
            m_BlockedTests = 0;
            m_NearHits.Clear();
            PlanRunCore(run, members, tags);
            long ticks = Stopwatch.GetTimestamp() - p0;
            m_BurstPlanTicks += ticks;
            if (ticks <= m_BurstPlanMaxTicks)
                return;
            m_BurstPlanMaxTicks = ticks;
            m_BurstPlanWalkTicks = m_PlanWalkTicks;
            m_BurstPlanTests = m_BlockedTests;
            m_BurstPlanSegments = m_NearHits.Segments;
            m_BurstPlanNear = m_NearHits.Count;
        }

        private void PlanRunCore(Entity run, NativeArray<Entity> members, NativeArray<SkiRunPropMember> tags)
        {
            if (EntityManager.Exists(run) && EntityManager.HasComponent<SkiTrail>(run))
            {
                PlanTrail(run, members, tags);
                return;
            }
            if (!EntityManager.Exists(run) || EntityManager.HasComponent<Deleted>(run) || !EntityManager.HasComponent<SkiRunPropSettings>(run) ||
                !EntityManager.HasBuffer<Node>(run) || !EntityManager.HasComponent<PrefabRef>(run) ||
                !m_RunKindOf.TryGetValue(EntityManager.GetComponentData<PrefabRef>(run).m_Prefab, out int kind))
                return;

            SkiRunPropSettings settings = EntityManager.GetComponentData<SkiRunPropSettings>(run);
            PlacerRing ring = ReadRing(run);
            RunPropPlacerRules.Plan(ring, kind, settings.m_GunSpacingM, settings.m_LightSpacingM, m_Plan);
            // A converted area (hidden until Keep trails, or the m_Source of live trails) stands for nothing: its props go, and the
            // trails' own props stand along the trails. Undo conversion re-plans it (Replan), and the shadow key differs from the
            // normal key, so the full set comes back.
            if (m_Trails.IsShadowedArea(run))
                m_Plan.Clear();

            CollectStanding(run, members, tags);

            RunPropPlacerRules.Diff(m_Plan, m_Standing, m_ToCreate, m_ToRemove);
            m_BurstRuns++;
            m_BurstKept += m_Plan.Count - m_ToCreate.Count;
            for (int i = 0; i < m_ToRemove.Count; i++)
                m_Ops.Enqueue(new Op { Kind = OpKind.Delete, Run = run, Target = m_StandingEntities[m_ToRemove[i]] });
            for (int i = 0; i < m_ToCreate.Count; i++)
                m_Ops.Enqueue(new Op { Kind = OpKind.Create, Run = run, Prop = m_Plan[m_ToCreate[i]] });
            // Last, so a save taken mid-rebuild keeps the old key and the next load finishes the job.
            m_Ops.Enqueue(new Op
            {
                Kind = OpKind.Applied,
                Run = run,
                Key = AppliedKeyOf(run, RunPropPlacerRules.RingKey(ring, kind, settings.m_GunSpacingM, settings.m_LightSpacingM)),
            });
        }

        /// <summary>The applied key a run should carry: the ring key, or for a shadowed (converted) area a different key, so the switch
        /// in either direction makes the run dirty.</summary>
        private int AppliedKeyOf(Entity run, long ringKey)
        {
            int key = unchecked((int)ringKey);
            return m_Trails.IsShadowedArea(run) ? key ^ ShadowKeyMask : key;
        }

        private const int ShadowKeyMask = 0x5A17C0DE;

        /// <summary>The conversion marked or unmarked this area (SkiConverted; no Updated tag comes with it): re-place its props after the
        /// settle.</summary>
        internal void Replan(Entity run)
        {
            if (run == Entity.Null)
                return;
            m_Dirty.Add(run);
            m_ChangedThisFrame = true;
        }

        private readonly List<float2> m_ParkStations = new List<float2>();
        private readonly List<float4> m_ParkLines = new List<float4>();
        private LiftCensusSystem m_LiftCensus;

        // the near trails' slot test (TrailSurfaceHits: TrailRules.Hits, the same answers), parallel to m_Near: -1 for a bowl
        private readonly TrailSurfaceHits m_NearHits = new TrailSurfaceHits();
        private readonly List<int> m_NearHitIndex = new List<int>();

        private void IndexNear()
        {
            m_NearHits.Clear();
            m_NearHitIndex.Clear();
            for (int i = 0; i < m_Near.Count; i++)
                m_NearHitIndex.Add(m_Near[i].Trail.m_Kind == TrailRules.TrailBowl ? -1 : m_NearHits.Add(m_Near[i].Shape));
        }

        /// <summary>True when the point lies on a near trail other than <paramref name="self"/> (Entity.Null: any trail). A bowl is its
        /// coverage mask, not the strip around its main fall line.</summary>
        private bool TrailDressBlocked(Entity self, float2 p)
        {
            m_BlockedTests++;
            for (int i = 0; i < m_Near.Count; i++)
            {
                if (m_Near[i].Entity == self)
                    continue;
                int h = m_NearHitIndex[i];
                if (h < 0)
                {
                    if (CoverageRules.Hits(m_Trails.InfoOf(m_Near[i].Entity)?.Mask, p))
                        return true;
                    continue;
                }
                if (m_NearHits.Hits(h, p))
                    return true;
            }
            return false;
        }

        /// <summary>One trail's walk (TrailPropRules) against what stands on it. No Applied op: the trail keeps no saved key, the diff is
        /// the memory (a load re-plans every trail once and keeps every prop that still matches).</summary>
        private void PlanTrail(Entity trail, NativeArray<Entity> members, NativeArray<SkiRunPropMember> tags)
        {
            if (!m_Trails.IsLiveTrail(trail))
                return;
            SkiTrail t = EntityManager.GetComponentData<SkiTrail>(trail);
            TrailShape shape = m_Trails.ShapeOf(trail);
            IReadOnlyList<TrailSystem.Entry> all = m_Trails.Trails();
            m_Trails.LiftStations(m_StationTops, m_StationBottoms);
            var keep = new float3[m_StationTops.Count + m_StationBottoms.Count];
            for (int i = 0; i < m_StationTops.Count; i++)
                keep[i] = new float3(m_StationTops[i], StationKeepOutM);
            for (int i = 0; i < m_StationBottoms.Count; i++)
                keep[m_StationTops.Count + i] = new float3(m_StationBottoms[i], StationKeepOutM);
            // only the trails within the reach can block a slot or a pipe mast (TrailPropRules.Touches): the same plan as testing every trail
            FillNeighbors(all);
            float4 reach = PlanReach(trail, shape, t.m_Flags, m_KeyMasts);
            m_Near.Clear();
            for (int i = 0; i < all.Count; i++)
                if (TrailPropRules.Touches(reach, m_Neighbors[i].Box))
                    m_Near.Add(all[i]);
            IndexNear();
            Func<float2, bool> blocked = p => TrailDressBlocked(Entity.Null, p);
            // a lit park's halfpipe masts replace the wall masts along the pipe (TerrainParkRules.PipeMastPoints)
            TerrainParkRules.PipeMastPoints(shape, m_Trails.FeaturesOf(trail), t.m_Flags, m_ParkMasts);
            if (m_ParkMasts.Count > 0)
            {
                // the pipe masts keep the dressing's clear rules (ParkFeatureSystem drops the same ones), so a dropped pipe
                // mast leaves the trail's own wall mast its place
                m_ParkStations.Clear();
                m_ParkStations.AddRange(m_StationTops);
                m_ParkStations.AddRange(m_StationBottoms);
                CopyLines(m_ParkLines);
                Func<float2, bool> other = p => TrailDressBlocked(trail, p);
                TerrainParkRules.ClearPoints(m_ParkMasts, m_ParkStations, m_ParkLines, other);
            }
            float[] heights = m_Trails.HeightsAt(shape.Pos);
            int density = TrailDensityPct();
            long w0 = Stopwatch.GetTimestamp();
            TrailPropRules.Plan(shape, heights, t.m_Kind, t.m_Flags, t.PropGunM, t.PropLightM, density, blocked, keep, m_ParkMasts, m_Plan);
            m_PlanWalkTicks = Stopwatch.GetTimestamp() - w0;
            // the key of the inputs this plan read, so the next trail change compares against them (TrailPlanKeys)
            m_TrailPlanKey.Planned(trail, TrailKeyOf(trail, shape, t, density, heights));
            CollectStanding(trail, members, tags);
            RunPropPlacerRules.Diff(m_Plan, m_Standing, m_ToCreate, m_ToRemove);
            m_BurstRuns++;
            m_BurstKept += m_Plan.Count - m_ToCreate.Count;
            for (int i = 0; i < m_ToRemove.Count; i++)
                m_Ops.Enqueue(new Op { Kind = OpKind.Delete, Run = trail, Target = m_StandingEntities[m_ToRemove[i]] });
            for (int i = 0; i < m_ToCreate.Count; i++)
                m_Ops.Enqueue(new Op { Kind = OpKind.Create, Run = trail, Prop = m_Plan[m_ToCreate[i]] });
        }

        private void CollectStanding(Entity run, NativeArray<Entity> members, NativeArray<SkiRunPropMember> tags)
        {
            m_Standing.Clear();
            m_StandingEntities.Clear();
            for (int i = 0; i < members.Length; i++)
            {
                if (tags[i].m_Run != run)
                    continue;
                Entity prop = members[i];
                Game.Objects.Transform t = EntityManager.GetComponentData<Game.Objects.Transform>(prop);
                float3 fwd = math.mul(t.m_Rotation, new float3(0f, 0f, 1f));
                int index = m_PropIndexOf.TryGetValue(EntityManager.GetComponentData<PrefabRef>(prop).m_Prefab, out int known) ? known : -1;
                m_Standing.Add(new StandingProp { Prop = index, X = t.m_Position.x, Z = t.m_Position.z, FwdX = fwd.x, FwdZ = fwd.z });
                m_StandingEntities.Add(prop);
            }
        }

        private void NoteTrailProps(Entity run)
        {
            if (!EntityManager.Exists(run) || !EntityManager.HasComponent<SkiTrail>(run))
                return;
            m_TrailPropStamp[run] = TrailPropStamp(run) + 1;
            TrailPropsChanged++;
        }

        /// <summary>Applies queued ops until MaxOpsPerFrame objects are done or the frame (from <paramref name="t0"/>) has spent PlanBudgetMs.
        /// The frame's first call (<paramref name="first"/>) applies at least one op, so the queue always drains; the call after the plans
        /// applies none once the plans spent the budget (the next frame starts with them).</summary>
        private int ApplyOps(int done, long t0, bool first)
        {
            if (m_Ops.Count > 0)
                s_Warm.Note("create or delete");
            long a0 = Stopwatch.GetTimestamp();
            int start = done;
            while (m_Ops.Count > 0 && RunPropDensityRules.MayApply(first, done - start, done, MaxOpsPerFrame, SkiFrameCost.Ms(t0), PlanBudgetMs))
            {
                if (m_Ops.Peek().Kind == OpKind.Delete)
                {
                    done = DeleteBatch(done);
                    continue;
                }
                Op op = m_Ops.Dequeue();
                switch (op.Kind)
                {
                    case OpKind.Create:
                        if (RunAlive(op.Run) && CreateProp(op.Run, op.Prop))
                        {
                            m_BurstCreated++;
                            done++;
                            NoteTrailProps(op.Run);
                        }
                        break;
                    case OpKind.Applied:
                        if (RunAlive(op.Run) && EntityManager.HasComponent<SkiRunPropSettings>(op.Run))
                        {
                            SkiRunPropSettings settings = EntityManager.GetComponentData<SkiRunPropSettings>(op.Run);
                            settings.m_AppliedKey = op.Key;
                            EntityManager.SetComponentData(op.Run, settings);
                        }
                        break;
                }
            }
            m_BurstOpTicks += Stopwatch.GetTimestamp() - a0;
            return done;
        }

        /// <summary>The queue's run of delete ops (up to the frame's object budget) in one batch: the vanilla delete shape
        /// (RunAreaEmit.DeleteLikeOwnerCascade, the same tags as DeleteLikeBulldozer) with one structural change per tag for the batch.</summary>
        private int DeleteBatch(int done)
        {
            var batch = new NativeList<Entity>(16, Allocator.Temp);
            try
            {
                while (done + batch.Length < MaxOpsPerFrame && m_Ops.Count > 0 && m_Ops.Peek().Kind == OpKind.Delete)
                {
                    Op op = m_Ops.Dequeue();
                    if (!EntityManager.Exists(op.Target) || EntityManager.HasComponent<Deleted>(op.Target) || batch.Contains(op.Target))
                        continue;
                    batch.Add(op.Target);
                    m_BurstDeleted++;
                    NoteTrailProps(op.Run);
                }
                RunAreaEmit.DeleteLikeOwnerCascade(EntityManager, batch);
                return done + batch.Length;
            }
            finally
            {
                batch.Dispose();
            }
        }

        private bool RunAlive(Entity run) => EntityManager.Exists(run) && !EntityManager.HasComponent<Deleted>(run);

        /// <summary>One free-standing prop. It has the entity shape of vanilla's own creation without the Secondary owner types
        /// (SecondaryObjectSystem.cs:3552-3560, :3638-3649), plus the Surface an unowned physical object gets (GenerateObjectsSystem.cs:1264-1274).
        /// The archetype brings Created + Updated (ObjectPrefab.RefreshArchetype), so the search tree and the renderer take it from here. No
        /// Elevation: on the ground. GroundHeightSystem re-snaps it after a terrain edit (Overridable | Brushable props,
        /// ObjectInitializeSystem.cs:602-605 and GroundHeightSystem.cs:229, :604).</summary>
        private bool CreateProp(Entity run, PlacedProp prop)
        {
            Entity prefab = m_PropPrefabs[prop.Prop];
            if (prefab == Entity.Null)
                return false;
            ObjectData objectData = EntityManager.GetComponentData<ObjectData>(prefab);
            if (!objectData.m_Archetype.Valid)
                return false;
            TerrainHeightData heights = m_TerrainSystem.GetHeightData();
            float3 position = RunAreaEmit.Ground(ref heights, new float2(prop.X, prop.Z));
            quaternion rotation = quaternion.LookRotationSafe(new float3(prop.FwdX, 0f, prop.FwdZ), math.up());

            Entity e;
            using (var created = new NativeArray<Entity>(1, Allocator.Temp))
            {
                EntityManager.CreateEntity(objectData.m_Archetype, created);   // the single-entity overload needs ReadOnlySpan, absent from this target
                e = created[0];
            }
            EntityManager.SetComponentData(e, new PrefabRef(prefab));
            EntityManager.SetComponentData(e, new Game.Objects.Transform(position, rotation));
            if (EntityManager.HasComponent<PseudoRandomSeed>(e))
                EntityManager.SetComponentData(e, new PseudoRandomSeed(PropSeed(prop)));
            if (EntityManager.HasComponent<ObjectGeometryData>(prefab) &&
                (EntityManager.GetComponentData<ObjectGeometryData>(prefab).m_Flags & Game.Objects.GeometryFlags.Physical) != 0)
            {
                // Copied from the run so a new prop does not pop until SkiRunSurfaceSystem's next pass.
                EntityManager.AddComponentData(e, EntityManager.HasComponent<Game.Objects.Surface>(run)
                    ? EntityManager.GetComponentData<Game.Objects.Surface>(run)
                    : default);
            }
            EntityManager.AddComponentData(e, new SkiRunPropMember(run, prop.Class));
            return true;
        }

        /// <summary>The object's variety seed, stable for the slot. 0 is a valid value but GetRandom clamps it away (HashSeed's note).</summary>
        private static ushort PropSeed(PlacedProp prop)
        {
            unchecked
            {
                uint h = 2166136261u;
                h = (h ^ (uint)(int)math.round(prop.X * 10f)) * 16777619u;
                h = (h ^ (uint)(int)math.round(prop.Z * 10f)) * 16777619u;
                h = (h ^ (uint)prop.Prop) * 16777619u;
                h ^= h >> 15;
                return (ushort)math.max(1u, h & 0xFFFFu);
            }
        }

        // --- Logs ----------------------------------------------------------------------------------------------------------------------

        /// <summary>The burst's split for the [cost] line (Measurement diagnostics only): the plans and the ops, and the slowest plan.</summary>
        private string BurstDetail()
        {
            if (!SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn)
                return "";
            return FormattableString.Invariant($"; plans {SkiFrameCost.TicksMs(m_BurstPlanTicks):F2} ms, ops {SkiFrameCost.TicksMs(m_BurstOpTicks):F2} ms; ") +
                   FormattableString.Invariant($"slowest plan {SkiFrameCost.TicksMs(m_BurstPlanMaxTicks):F2} ms (walk {SkiFrameCost.TicksMs(m_BurstPlanWalkTicks):F2} ms, ") +
                   FormattableString.Invariant($"{m_BurstPlanTests} slot test(s) on {m_BurstPlanNear} near trail(s), {m_BurstPlanSegments} segment(s) read)");
        }

        private void EndBurst()
        {
            m_BurstOn = false;
            Mod.Log.Info($"Props [cost] placer: {m_BurstRuns} run(s) planned, {m_BurstCreated} created, {m_BurstDeleted} deleted, {m_BurstKept} kept over " +
                         $"{m_BurstFrames} frame(s): {SkiFrameCost.TicksMs(m_BurstTicks):F2} ms total, {SkiFrameCost.TicksMs(m_BurstMaxTicks):F2} ms in the worst frame " +
                         $"(budget {MaxOpsPerFrame} objects per frame)" + BurstDetail());
            LogCensus();
        }

        /// <summary>The census by the tag: per run kind, runs with a prop and the standing guns, hydrants and masts.</summary>
        private void LogCensus()
        {
            var runs = new Dictionary<int, HashSet<Entity>>();
            var counts = new Dictionary<int, int[]>();
            int orphans = 0;
            var trailRuns = new HashSet<Entity>();
            var trailCounts = new int[5];
            using (var members = m_MemberQuery.ToEntityArray(Allocator.Temp))
            using (var tags = m_MemberQuery.ToComponentDataArray<SkiRunPropMember>(Allocator.Temp))
            {
                for (int i = 0; i < members.Length; i++)
                {
                    Entity run = tags[i].m_Run;
                    if (run != Entity.Null && EntityManager.Exists(run) && EntityManager.HasComponent<SkiTrail>(run))
                    {
                        trailRuns.Add(run);
                        byte tc = tags[i].m_Class;
                        trailCounts[tc < 5 ? tc : 0]++;
                        continue;
                    }
                    if (run == Entity.Null || !EntityManager.Exists(run) || !EntityManager.HasComponent<PrefabRef>(run) ||
                        !m_RunKindOf.TryGetValue(EntityManager.GetComponentData<PrefabRef>(run).m_Prefab, out int kind))
                    {
                        orphans++;
                        continue;
                    }
                    if (!runs.TryGetValue(kind, out HashSet<Entity> set))
                    {
                        set = new HashSet<Entity>();
                        runs[kind] = set;
                        counts[kind] = new int[5];
                    }
                    set.Add(run);
                    byte cls = tags[i].m_Class;
                    counts[kind][cls < 5 ? cls : 0]++;
                }
            }
            Mod.Log.Info("Props: census — " + CensusPart("snowmaking", (int)RunKind.Snowmaking, runs, counts) + "; " +
                         CensusPart("night", (int)RunKind.Night, runs, counts) + "; " + CensusPart("cat track", (int)RunKind.CatTrack, runs, counts) +
                         (trailRuns.Count > 0
                             ? $"; trails {trailRuns.Count}: guns {trailCounts[RunPropDensityRules.ClassGun]}, hydrants {trailCounts[RunPropDensityRules.ClassHydrant]}, " +
                               $"masts {trailCounts[RunPropDensityRules.ClassMast]} (density {TrailDensityPct()} %)"
                             : "") +
                         (orphans > 0 ? $"; {orphans} with no live run" : ""));
        }

        private static string CensusPart(string label, int kind, Dictionary<int, HashSet<Entity>> runs, Dictionary<int, int[]> counts)
        {
            if (!runs.TryGetValue(kind, out HashSet<Entity> set))
                return $"{label} none";
            int[] c = counts[kind];
            return $"{label} {set.Count} run(s): guns {c[RunPropDensityRules.ClassGun]}, hydrants {c[RunPropDensityRules.ClassHydrant]}, masts {c[RunPropDensityRules.ClassMast]}";
        }

        // --- Prefabs -------------------------------------------------------------------------------------------------------------------

        /// <summary>The table's prefabs by name, not through any run prefab's sub-object list: a cat track needs no AreaSubObjects. Session
        /// cache. A missing one is tolerated with a line (a slot of it stays empty).</summary>
        private void ResolveProps()
        {
            if (m_PropsResolved)
                return;
            m_PropsResolved = true;
            PlacerProp[] table = RunPropPlacerRules.Props;
            m_PropPrefabs = new Entity[table.Length];
            m_PropsFound = 0;
            for (int i = 0; i < table.Length; i++)
            {
                Entity prefab = Entity.Null;
                // PrefabID name-only: version-0 (the run props; tools/check-prefab-id.js keeps them version-0)
                if (m_PrefabSystem.TryGetPrefab(new PrefabID("StaticObjectPrefab", table[i].Name), out PrefabBase prefabBase))
                    m_PrefabSystem.TryGetEntity(prefabBase, out prefab);
                if (prefab == Entity.Null)
                {
                    Mod.Log.Info($"Props: prop prefab '{table[i].Name}' not found (tolerated: its slots stay empty)");
                    continue;
                }
                m_PropPrefabs[i] = prefab;
                m_PropIndexOf[prefab] = i;
                m_PropsFound++;
            }
        }
    }
}
