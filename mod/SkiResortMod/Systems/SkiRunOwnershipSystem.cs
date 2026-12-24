// Links drawn ski runs to their Ski Area Welcome Sign through our own serialized component SkiRunBinding. Runs are found by prefab
// name. This system supplies the link, the one-time bind charge and the tether.
// No Owner on runs and no SubArea buffer on the sign. With Owner(sign) the bulldozer walked a run's Owner to the sign and deleted it
// (and every run). The sign -> runs cascade is SkiRunGateCascadeSystem, keyed on SkiRunBinding.m_Gate.
// One decision table (SkiRunBindingRules.Decide, pure) serves the load pass and the sweep, so they cannot disagree. Never delete a
// run on an inferred event. Load pass: OnGameLoadingComplete, before m_Armed = true. It never calls Charge.
// Sweep: OnUpdate (interval 64, before SkiSnowInjectionSystem in Mod.cs) + SweepNow(why), Game mode only. A one-shot "!!!" catch disables binding until reload.
// Engine notes: EngineNotes/SkiRunOwnershipSystem.md

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Areas;
using Game.City;
using Game.Common;
using Game.Prefabs;
using Game.SceneFlow;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRunOwnershipSystem : GameSystemBase
    {
        /// <summary>THE tether, one number: the run bind test below (Tuning.TetherM) and the hub's lift / station resort rule
        /// (SkiResortStatsSystem, SkiResortIndex.TryResolve) both read it. The option "Ski area radius" (SkiResortSettings.SkiAreaRadiusKm,
        /// 2-10 km, default 5, SkiAreaRadiusRules.ClampKm) is read live. A bound run keeps its sign after a change. Lifts and buildings
        /// re-resolve at the next recompute. Main thread only (Mod.Settings).</summary>
        internal static float TetherMeters => SkiResortMod.Settings.SkiResortSettings.SkiAreaRadiusMOf(Mod.Settings);

        private static class Tuning
        {
            /// <summary>Max distance (m) from a run polygon's center to its sign at BIND time. The default 5 km covers a full real-scale
            /// resort on the 14.3 km playable map. = TetherMeters (one number for runs and lifts: the option, read live).</summary>
            public static float TetherM => TetherMeters;

            /// <summary>Sweep cadence: the same 64-frame family as injection. Binding within one window of drawing is imperceptible.</summary>
            public const int SweepIntervalFrames = 64;

            /// <summary>Heartbeat: an UNCHANGED census line is written at most once per this many wall-clock seconds. Any change logs at
            /// once.</summary>
            public const float CensusHeartbeatS = 120f;

            /// <summary>Count of per-run lines ([bind]/[rebind]/[orphan]/[migrate]/[restore]) written per pass. After that the system only counts them (the
            /// census / load-pass line carries the totals). The cap guards the log against a mass event (e.g. a reinstall restoring 200
            /// runs).</summary>
            public const int RunLinesPerPassMax = 16;
        }

        // Every Welcome Sign variant is the gate (SkiCatalog.Signs: the straight sign and the angled one).
        private static readonly string[] GateNames = GateNamesOf(SkiCatalog.Signs);

        private static string[] GateNamesOf(IReadOnlyList<SignDef> signs)
        {
            var names = new string[signs.Count];
            for (int i = 0; i < names.Length; i++)
                names[i] = signs[i].Prefab;
            return names;
        }

        /// <summary>One run's collected facts and decision (collect first, mutate after).</summary>
        private struct RunPlan
        {
            public Entity Run;
            public Entity Prefab;
            public BindFacts Facts;
            public BindAction Action;
            public Entity Owner; // valid when Facts.HasOwner
            public bool OwnerLive; // the owner is a live sign of ours
            public SkiRunBinding Binding; // valid when Facts.HasBinding
            public int Nearest; // index into m_Gates, -1 = no sign at all
            public float NearestDist; // +inf when Nearest < 0
            public float2 Center; // Geometry.m_CenterPosition.xz (the tether point)
            public float AreaM2; // Geometry.m_SurfaceArea (plan area) at collection time: the fee's area
        }

        private SimulationSystem m_SimulationSystem;
        private PrefabSystem m_PrefabSystem;
        private CitySystem m_CitySystem;
        private SkiRunPropSystem m_RunProps;   // FeaturesOf: the fee and the paid steps

        private EntityQuery m_RunAreaQuery;      // every run area, owned ones too (the load pass)
        private EntityQuery m_RunAreaFreeQuery;  // the un-owned ones (every sweep)
        private EntityQuery m_GateQuery;
        private EntityQuery m_PrefabScanQuery;

        private readonly HashSet<Entity> m_GroomedPrefabs = new HashSet<Entity>();
        private readonly HashSet<Entity> m_SnowmakingPrefabs = new HashSet<Entity>();
        private readonly HashSet<Entity> m_NightPrefabs = new HashSet<Entity>();
        private readonly HashSet<Entity> m_NaturalPrefabs = new HashSet<Entity>();
        private readonly HashSet<Entity> m_CatTrackPrefabs = new HashSet<Entity>();
        private readonly HashSet<Entity> m_GatePrefabs = new HashSet<Entity>();
        private bool m_PrefabsResolved; // session cache, set only once both sets exist

        // The sign cache. m_Gates / m_GatePos hold every live sign of this load. The city-wide building walk
        // (WalkGates) runs only when the cache is not trusted: at load, after SkiRunBindTriggerSystem saw a sign Created, or on every call
        // while that watcher is not live (Editor, or the trigger disabled by an exception). A sign stamped Updated
        // (moved) only re-reads the cached signs' Transforms. A deleted sign drops out of the cache (Exists / Deleted, no sync). So a
        // sweep costs O(signs), not O(buildings in the city).
        private readonly List<Entity> m_Gates = new List<Entity>();
        private readonly List<float2> m_GatePos = new List<float2>();
        private bool m_GateCacheValid;   // false = the next EnsureGates walks every building once
        private bool m_GatePosStale;     // true = the next EnsureGates re-reads the cached signs' Transforms
        private bool m_GateWatchLive;    // SkiRunBindTriggerSystem reports sign events (written only by it)
        /// <summary>City-wide sign walks this load (dev tab / census line): stays at 1 plus one per sign placement while the watch is live.</summary>
        public int GateWalks;
        private readonly Stopwatch m_SweepTimer = new Stopwatch();   // reused: no per-sweep allocation
        private readonly List<RunPlan> m_Plan = new List<RunPlan>();
        private readonly List<Entity> m_ScratchAreas = new List<Entity>();
        private readonly List<Entity> m_ScratchKeep = new List<Entity>();

        // Per-load state, reset at OnGameLoadingComplete.
        private bool m_Armed;
        private bool m_Disabled;
        private ErrorLatch m_Error;
        private bool m_CityWarned;
        private bool m_RefuseWarned;
        private bool m_PrefabSetsReady;
        private bool m_LoadPassDone;
        private bool m_LoadPassFailed; // the pass threw or a run's migration failed: no charges this load
        private bool m_LoadPassRetryPending; // one immediate sweep requested (trigger, first frame)
        private bool m_SignBuffersPending; // step 2 still owed by the sweep after a failed pass
        private ErrorLatch m_MigrateError; // one "!!!" per load for per-run migration failures
        private int m_MigrateFailures; // per pass (load pass or sweep)
        private int m_LastMigrateFailures; // sweep change detector
        private uint m_LastSweepFrame;
        private bool m_SweepFrameValid;
        private float m_LastCensusLineAt = float.NegativeInfinity; // realtimeSinceStartup of the last census line
        private int m_RunLines;
        private int m_RunLinesSuppressed;
        // The timer sweep of a city with no run of ours and no known sign does nothing. The gate walk then happens at most once per
        // CensusHeartbeatS to keep the sign count (and ResortPresence) honest. m_LastRunCount: runs of ours at the last load pass /
        // sweep, -1 = unknown.
        private int m_LastRunCount = -1;
        private float m_LastGateWalkAt = float.NegativeInfinity;
        private const string TimerSweepWhy = "sweep";

        // Never reset (a monotonically increasing counter, readers compare for equality).
        private int m_BindGeneration;

        /// <summary>Last census (load pass, then every sweep). -1 until this load's load pass ran. Plain fields: the glade tool's
        /// activation line and the dev tabs read them.</summary>
        public int LastBound = -1, LastUnbound = -1, LastOrphaned = -1, LastForeign = -1, LastGates = -1;

        /// <summary>This load's load-pass census line ("-" before it ran).</summary>
        public string LastLoadPass = "-";

        protected override void OnCreate()
        {
            base.OnCreate();
            m_SimulationSystem = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_CitySystem = World.GetOrCreateSystemManaged<CitySystem>();
            m_RunProps = World.GetOrCreateSystemManaged<SkiRunPropSystem>();

            m_RunAreaQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Area>(),
                    // All run kinds are SurfacePrefab areas (Game.Prefabs/SurfacePrefab.cs:21-23 adds Game.Areas.Surface). Lots, districts and map
                    // tiles never enter this walk.
                    ComponentType.ReadOnly<Game.Areas.Surface>(),
                    ComponentType.ReadOnly<Geometry>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>(),
                },
            });
            // The un-owned run areas: every sweep walks this one. A building's sub-area surfaces (grass, pavement; tens of thousands in a big
            // city) carry Owner, and our runs never do. A legacy run still carrying Owner(sign) is seen by the load pass (m_RunAreaQuery) that
            // migrates it, and by the retry sweep after a failed load pass.
            m_RunAreaFreeQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Area>(),
                    ComponentType.ReadOnly<Game.Areas.Surface>(),
                    ComponentType.ReadOnly<Geometry>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>(),
                    ComponentType.ReadOnly<Game.Common.Owner>(),
                },
            });
            m_GateQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    // No Transform here: a Transform read syncs every vehicle / creature move job. The walk reads PrefabRef only; the
                    // few signs found read their Transform afterwards (ReadGatePositions).
                    ComponentType.ReadOnly<Game.Buildings.Building>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>(),
                },
            });
            m_PrefabScanQuery = GetEntityQuery(ComponentType.ReadOnly<PrefabData>());
            m_GateTransformRO = GetComponentLookup<Game.Objects.Transform>(isReadOnly: true);

            Mod.Log.Info($"{nameof(SkiRunOwnershipSystem)} created");
        }

        public override int GetUpdateInterval(SystemUpdatePhase phase)
        {
            return 64;
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);

            m_Armed = false;
            m_Disabled = false;
            m_CityWarned = false;
            m_RefuseWarned = false;
            m_PrefabSetsReady = false;
            m_LoadPassDone = false;
            m_LoadPassFailed = false;
            m_LoadPassRetryPending = false;
            m_SignBuffersPending = false;
            m_MigrateFailures = 0;
            m_LastMigrateFailures = 0;
            m_SweepFrameValid = false;
            m_LastCensusLineAt = float.NegativeInfinity;
            m_LastRunCount = -1;
            m_LastGateWalkAt = float.NegativeInfinity;
            m_GateCacheValid = false;   // a new city: the load pass walks once
            m_Gates.Clear();
            m_GatePos.Clear();
            m_GatePosStale = false;
            GateWalks = 0;
            ResortPresence.Reset(); // before this system counts (the census sets its lifts at its first build)
            LastBound = -1;
            LastUnbound = -1;
            LastOrphaned = -1;
            LastForeign = -1;
            LastGates = -1;
            LastLoadPass = "-";
            m_BindGeneration++; // a new city is a new binding state for every reader

            if (mode != GameMode.Game)
                return;

            try
            {
                ResolvePrefabs();
                m_PrefabSetsReady = m_GatePrefabs.Count > 0 &&
                    (m_GroomedPrefabs.Count > 0 || m_SnowmakingPrefabs.Count > 0 ||
                     m_NightPrefabs.Count > 0 || m_NaturalPrefabs.Count > 0);
                if (!m_PrefabSetsReady)
                {
                    Mod.Log.Info("Ownership: sign or run prefabs missing — binding, load pass and " +
                                 "run cascade inert (expected pre-import)");
                    return;
                }

                SkiLog.Armed("Ownership", "Ownership: ARMED — SkiRunBinding v" +
                             $"{SkiRunBinding.CurrentVersion}, nearest Welcome Sign within {Tuning.TetherM:F0} m at bind; run fee rounded to ₵" +
                             $"{SkiRunFees.RoundTo}: natural {SkiRunFees.NaturalBase} + {SkiRunFees.NaturalPerHa}/ha, " +
                             $"groomed {SkiRunFees.GroomedBase} + {SkiRunFees.GroomedPerHa}/ha, snowmaking " +
                             $"{SkiRunFees.SnowmakingBase} + {SkiRunFees.SnowmakingPerHa}/ha, night " +
                             $"{SkiRunFees.NightBase} + {SkiRunFees.NightPerHa}/ha (area cap {SkiRunFees.MaxAreaHa:0} ha), once at bind; " +
                             $"sweep every {Tuning.SweepIntervalFrames} sim frames, census heartbeat {Tuning.CensusHeartbeatS:0} s, sign cache (the city-wide building walk only at load and when a sign is placed), " +
                             $"run lines capped at {Tuning.RunLinesPerPassMax} per pass; prefab sets: {m_GatePrefabs.Count} sign + {m_GroomedPrefabs.Count} " +
                             $"groomed / {m_SnowmakingPrefabs.Count} snowmaking / {m_NightPrefabs.Count} night / {m_NaturalPrefabs.Count} natural / " +
                             $"{m_CatTrackPrefabs.Count} cat track");

                RunLoadPass();
                // IsArmed stays TRUE when the pass threw: the sweep must keep migrating. LoadPassDone stays false, so it never charges this
                // load.
                m_Armed = true;
            }
            catch (Exception e)
            {
                m_Disabled = true;
                ResortPresence.MarkUnknown();
                m_Error.Fail(nameof(SkiRunOwnershipSystem), " during load setup — run binding disabled until the next game load", e);
            }
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiRunOwnershipSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            try
            {
                // First guard: nothing binds while a load is in progress.
                GameManager gm = GameManager.instance;
                if (gm == null || gm.isGameLoading)
                    return;
                if (m_Disabled || !m_Armed)
                    return;

                uint frame = m_SimulationSystem.frameIndex;
                if (m_SweepFrameValid &&
                    frame - m_LastSweepFrame < (uint)Tuning.SweepIntervalFrames)
                    return;
                m_SweepFrameValid = true;
                m_LastSweepFrame = frame;

                Sweep(TimerSweepWhy);
            }
            catch (Exception e)
            {
                m_Disabled = true;
                ResortPresence.MarkUnknown();
                m_Error.Fail(nameof(SkiRunOwnershipSystem), " — run binding disabled until the next game load (the run cascade keeps " +
                                                            "working)", e);
            }
        }

        /// <summary>True while the SWEEP is live this load. That means: prefabs resolved in Game mode, the load pass ran (completed or
        /// failed), and no sweep exception has disabled binding. After a failed load pass the sweep runs but never charges: use BindsNewRuns for "a
        /// new run would bind". Plain field read.</summary>
        internal bool IsArmed => m_Armed && !m_Disabled;

        /// <summary>Sign set + at least one run set resolved this load (Game mode). Independent of m_Disabled.
        /// SkiRunGateCascadeSystem gates on this, so an exception in the sweep or the load pass never switches the cascade off.</summary>
        internal bool PrefabSetsReady => m_PrefabSetsReady;

        /// <summary>The sign prefab set is resolved (the sign watch only scans Created buildings while it is).</summary>
        internal bool HasGatePrefabs => m_GatePrefabs.Count > 0;

        /// <summary>A NEW run drawn now would be bound (and charged) by this load's sweep: armed, not disabled, load pass completed.
        /// False after any ownership exception this load. SkiRunDrawFeedbackSystem's new-run warning reads it.</summary>
        internal bool BindsNewRuns => m_Armed && !m_Disabled && m_LoadPassDone;

        /// <summary>After a failed load pass, one immediate sweep is owed so legacy runs are migrated on the first frame (paused too).
        /// SkiRunBindTriggerSystem (ModificationEnd, every frame) reads this and calls SweepNow. Any sweep clears it.</summary>
        internal bool LoadPassRetryPending => m_LoadPassRetryPending && m_Armed && !m_Disabled;

        /// <summary>True for one of our run SurfacePrefab entities.</summary>
        internal bool IsRunPrefab(Entity prefab)
        {
            return m_GroomedPrefabs.Contains(prefab) ||
                   m_SnowmakingPrefabs.Contains(prefab) ||
                   m_NightPrefabs.Contains(prefab) ||
                   m_NaturalPrefabs.Contains(prefab) ||
                   m_CatTrackPrefabs.Contains(prefab);
        }

        /// <summary>True for a Ski Area Welcome Sign BuildingPrefab entity (either variant, GateNames).</summary>
        internal bool IsGatePrefab(Entity prefab)
        {
            return m_GatePrefabs.Contains(prefab);
        }

        /// <summary>The hub's RunRow.kind (mod/SkiResortUI/src/bindings.ts RUN_KIND): 0 groomed, 1 snowmaking, 2 night, 3 natural, 4 cat
        /// track (= RunKind). Returns -1 when <paramref name="prefab"/> is not one of our run prefabs (or the sets are not resolved yet this
        /// load). A few HashSet reads, main thread.</summary>
        internal int KindOf(Entity prefab)
        {
            if (m_GroomedPrefabs.Contains(prefab))
                return 0;
            if (m_SnowmakingPrefabs.Contains(prefab))
                return 1;
            if (m_NightPrefabs.Contains(prefab))
                return 2;
            if (m_NaturalPrefabs.Contains(prefab))
                return (int)RunKind.Natural;
            if (m_CatTrackPrefabs.Contains(prefab))
                return (int)RunKind.CatTrack;
            return -1;
        }

        /// <summary>Bumped on every SkiRunBinding write of this system (bind with charge, free restore, re-link, orphan transition,
        /// migration) and once per load. Binding writes raise no tag, so the hub's run catalog compares this counter instead. Plain field
        /// read.</summary>
        internal int BindGeneration => m_BindGeneration;

        /// <summary>TrailSystem.MoveToSign wrote bindings: every reader of BindGeneration looks again.</summary>
        internal void NoteBindingsMoved() => m_BindGeneration++;

        /// <summary>A live Ski Area Welcome Sign: not Null, exists, not Deleted, PrefabRef in the sign set. A Destroyed (disaster) sign
        /// is still live (Rebuild keeps the entity). Main thread only.</summary>
        internal bool IsLiveGate(Entity gate)
        {
            return gate != Entity.Null &&
                   m_GatePrefabs.Count > 0 &&
                   EntityManager.Exists(gate) &&
                   !EntityManager.HasComponent<Deleted>(gate) &&
                   EntityManager.TryGetComponent(gate, out PrefabRef prefabRef) &&
                   m_GatePrefabs.Contains(prefabRef.m_Prefab);
        }

        /// <summary>THE bound test: the run carries SkiRunBinding and its sign is live. A paid orphan (m_Gate Null or dead) is NOT bound.
        /// Temps never carry the binding: resolve Temp.m_Original first. Main thread only.</summary>
        internal bool IsBound(Entity run)
        {
            return EntityManager.TryGetComponent(run, out SkiRunBinding binding) &&
                   IsLiveGate(binding.m_Gate);
        }

        /// <summary>IsBound, returning the sign. gate = Entity.Null when false.</summary>
        internal bool TryGetBoundGate(Entity run, out Entity gate)
        {
            if (EntityManager.TryGetComponent(run, out SkiRunBinding binding) &&
                IsLiveGate(binding.m_Gate))
            {
                gate = binding.m_Gate;
                return true;
            }
            gate = Entity.Null;
            return false;
        }

        /// <summary>Immediate sweep, outside the 64-frame cadence (SkiRunBindTriggerSystem, ModificationEnd). Same guards and the same
        /// one-shot disable path as OnUpdate. It deliberately leaves m_LastSweepFrame / m_SweepFrameValid alone, so the cadence sweep keeps
        /// its own schedule. Main thread only.</summary>
        internal void SweepNow(string why)
        {
            try
            {
                GameManager gm = GameManager.instance;
                if (gm == null || gm.isGameLoading)
                    return;
                if (m_Disabled || !m_Armed)
                    return;

                Sweep(why);
            }
            catch (Exception e)
            {
                m_Disabled = true;
                ResortPresence.MarkUnknown();
                m_Error.Fail(nameof(SkiRunOwnershipSystem), " — run binding disabled until the next game load (the run cascade keeps " +
                                                            "working)", e);
            }
        }

        /// <summary>Nearest live Ski Area Welcome Sign to <paramref name="xz"/>: returns true when it lies within Tuning.TetherM (the same
        /// `d &lt;= TetherM` test the bind uses). <paramref name="distance"/> is the nearest sign's distance, or float.PositiveInfinity
        /// when there is none. Reads the sign cache (EnsureGates: O(signs); a city-wide walk only after a load or a placed sign). Main thread only. It never throws for a missing sign set
        /// (pre-import gives false).</summary>
        internal bool TryNearestGate(float2 xz, out float distance)
        {
            return TryNearestGateEntity(xz, out Entity _, out distance);
        }

        /// <summary>TryNearestGate, also returning the nearest sign. Entity.Null when there is none at any distance. It is set even when it
        /// lies beyond the tether.</summary>
        internal bool TryNearestGateEntity(float2 xz, out Entity gate, out float distance)
        {
            gate = Entity.Null;
            distance = float.PositiveInfinity;
            if (m_GatePrefabs.Count == 0)
                return false;

            EnsureGates();
            int nearest = PerfScaleRules.NearestGate(m_GatePos, xz, out distance);
            if (nearest >= 0)
                gate = m_Gates[nearest];
            return distance <= Tuning.TetherM;
        }

        /// <summary>The number of live Ski Area Welcome Signs, from the sign cache (EnsureGates). 0 before the sign prefab resolves. Main thread.</summary>
        internal int LiveGateCount()
        {
            if (m_GatePrefabs.Count == 0)
                return 0;
            EnsureGates();
            return m_Gates.Count;
        }

        /// <summary>The plan positions of every live Ski Area Welcome Sign, appended to <paramref name="into"/> (cleared first). Same managed
        /// scan as TryNearestGateEntity (every building, PrefabRef-filtered): call it on activation or every few dozen frames, never per
        /// frame. Main thread only. Used by SkiAreaRingOverlaySystem.</summary>
        internal void CollectGatePositions(System.Collections.Generic.List<float2> into)
        {
            into.Clear();
            if (m_GatePrefabs.Count == 0)
                return;
            EnsureGates();
            into.AddRange(m_GatePos);
        }

        /// <summary>Every live sign of the cache (Destroyed included, as the cache holds them) with its plan position, appended to the two lists
        /// (cleared first). O(signs) after the first walk of a load (EnsureGates). Main thread. SkiLiftChargeSystem's sign index.</summary>
        internal void CopyGates(System.Collections.Generic.List<Entity> gates, System.Collections.Generic.List<float2> positions)
        {
            gates.Clear();
            positions.Clear();
            if (m_GatePrefabs.Count == 0)
                return;
            EnsureGates();
            gates.AddRange(m_Gates);
            positions.AddRange(m_GatePos);
        }

        /// <summary>SkiRunBindTriggerSystem (ModificationEnd, every frame, Game mode) owns the sign watch: true while it runs this load,
        /// false when an exception disabled it. While false, every gate read walks the city (always correct, city-scale).</summary>
        internal void SetGateWatch(bool live)
        {
            m_GateWatchLive = live;
            if (!live)
                m_GateCacheValid = false;
        }

        /// <summary>A Welcome Sign was Created this frame (the trigger's PrefabRef scan of Created buildings): the next gate read walks the
        /// city once. Event-time only.</summary>
        internal void NoteGatePlaced()
        {
            m_GateCacheValid = false;
        }

        /// <summary>Per frame from the trigger (ModificationEnd, before Cleanup strips the tags): a cached sign stamped Updated (moved,
        /// upgraded, reconnected) marks the positions stale. O(cached signs), archetype checks only (no job sync).</summary>
        internal void PollGateEvents()
        {
            if (m_GatePosStale)
                return;
            var em = EntityManager;
            for (int g = 0; g < m_Gates.Count; g++)
            {
                Entity e = m_Gates[g];
                if (em.Exists(e) && em.HasComponent<Updated>(e))
                {
                    m_GatePosStale = true;
                    return;
                }
            }
        }

        /// <summary>m_Gates / m_GatePos current. Trusted cache: drop dead signs (no sync) and re-read positions when stale. Otherwise the
        /// city-wide walk (load, a placed sign, or no live watch).</summary>
        private ComponentLookup<Game.Objects.Transform> m_GateTransformRO;   // ReadGatePositions

        private void EnsureGates()
        {
            if (!PerfScaleRules.MustWalkGates(m_GateCacheValid, m_GateWatchLive))
            {
                var em = EntityManager;
                for (int g = m_Gates.Count - 1; g >= 0; g--)
                {
                    Entity e = m_Gates[g];
                    if (!em.Exists(e) || em.HasComponent<Deleted>(e))
                    {
                        m_Gates.RemoveAt(g);
                        m_GatePos.RemoveAt(g);
                    }
                }
                if (m_GatePosStale)
                    ReadGatePositions();
                return;
            }
            WalkGates();
            m_GateCacheValid = true;
        }

        /// <summary>The one city-wide walk: entities + PrefabRef of every building (ToComponentDataArray completes PrefabRef's writers
        /// only, no Transform sync), filtered to the sign prefabs, then the found signs' Transforms.</summary>
        private void WalkGates()
        {
            m_Gates.Clear();
            m_GatePos.Clear();
            GateWalks++;
            if (m_GateQuery.IsEmptyIgnoreFilter)
                return;
            using (var entities = m_GateQuery.ToEntityArray(Allocator.Temp))
            using (var prefabRefs = m_GateQuery.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            {
                for (int i = 0; i < prefabRefs.Length; i++)
                {
                    if (m_GatePrefabs.Contains(prefabRefs[i].m_Prefab))
                        m_Gates.Add(entities[i]);
                }
            }
            ReadGatePositions();
        }

        /// <summary>Plan positions of the cached signs. GetComponentData completes Transform's writers (a sync): event time only.</summary>
        private void ReadGatePositions()
        {
            m_GatePos.Clear();
            // Through a read-only lookup. EntityManager would complete every Transform writer (the vehicle and citizen move jobs); a
            // sign is moved only by tools on the main thread (the ReadTransform idiom, EngineNotes/SkiResortAttractivenessSystem.md).
            m_GateTransformRO.Update(this);
            for (int g = 0; g < m_Gates.Count; g++)
            {
                Entity e = m_Gates[g];
                m_GatePos.Add(m_GateTransformRO.TryGetComponent(e, out Game.Objects.Transform t) ? t.m_Position.xz : new float2(float.NaN, float.NaN));
            }
            m_GatePosStale = false;
        }

        /// <summary>The one-time fee of a run of this prefab and plan area (SkiRunFees.Fee). It is 0 for a prefab that is not one of our
        /// runs.</summary>
        internal int RunFeeFor(Entity runPrefab, float areaM2)
        {
            int kind = KindOf(runPrefab);
            return kind < 0 ? 0 : SkiRunFees.Fee(kind, areaM2);
        }

        /// <summary>A built run's features (SkiRunPropSystem.FeaturesOf with this prefab's kind). Unknown for a prefab that is not ours.</summary>
        internal RunFeatures FeaturesFor(Entity run, Entity runPrefab)
        {
            int kind = KindOf(runPrefab);
            return kind < 0 ? RunFeatures.Unknown : m_RunProps.FeaturesOf(run, kind);
        }

        /// <summary>The binding flags of a run credited with the features it has now: FlagStepsKnown plus its steps (SkiRunFees.StepsOf).
        /// The paid-once memory.</summary>
        private byte PaidStepFlags(Entity run, Entity runPrefab)
        {
            return (byte)(SkiRunBinding.FlagStepsKnown | SkiRunFees.StepsOf(FeaturesFor(run, runPrefab)));
        }

        /// <summary>A feature of a bound, paid run was turned on (a slider above Off, Groomed on by a re-emit): charge the steps it has
        /// never paid (SkiRunFees.StepCharge) and remember them. Off costs and refunds nothing. A step paid once is free again. A cat track
        /// and an unbound or orphaned run pay nothing here (an unbound run pays its features when it binds). Returns the charge.
        /// <paramref name="areaM2"/>: the plan area to bill. NaN reads the run's Geometry (a re-emitted run passes its old one: the new
        /// entity's Geometry is computed later in the frame).</summary>
        internal int SettleFeatureSteps(Entity run, string why, float areaM2 = float.NaN)
        {
            if (!m_LoadPassDone || run == Entity.Null || !EntityManager.Exists(run) || !EntityManager.HasComponent<SkiRunBinding>(run) ||
                !EntityManager.HasComponent<PrefabRef>(run) || (float.IsNaN(areaM2) && !EntityManager.HasComponent<Game.Areas.Geometry>(run)))
                return 0;
            SkiRunBinding b = EntityManager.GetComponentData<SkiRunBinding>(run);
            if ((b.m_Flags & SkiRunBinding.FlagPaid) == 0 || b.m_Gate == Entity.Null)
                return 0;
            Entity prefab = EntityManager.GetComponentData<PrefabRef>(run).m_Prefab;
            RunFeatures f = FeaturesFor(run, prefab);
            float area = float.IsNaN(areaM2) ? EntityManager.GetComponentData<Game.Areas.Geometry>(run).m_SurfaceArea : areaM2;
            int charge = SkiRunFees.StepCharge(f, b.m_Flags, area, out byte nowPaid);
            byte flags = (byte)((b.m_Flags & ~SkiRunFees.PaidSteps) | nowPaid | SkiRunBinding.FlagStepsKnown);
            if (flags == b.m_Flags)
                return 0;
            b.m_Flags = flags;
            b.m_PaidAmount += charge;
            EntityManager.SetComponentData(run, b);
            m_BindGeneration++;
            Charge(charge);
            Mod.Log.Info($"Ownership [steps] ({why}): run {RunLabel(run, prefab)} {f} — charged {charge} " +
                         $"(paid steps {nowPaid}, one-time total {b.m_PaidAmount})");
            return charge;
        }

        /// <summary>Paid runs bound before the paid-once memory: credit the features they have (their kind fee paid for them). Once per
        /// load, after the load pass. Never charges.</summary>
        private int CreditKnownSteps()
        {
            int credited = 0;
            for (int p = 0; p < m_Plan.Count; p++)
            {
                RunPlan plan = m_Plan[p];
                if (!EntityManager.Exists(plan.Run) || !EntityManager.HasComponent<SkiRunBinding>(plan.Run))
                    continue;
                SkiRunBinding b = EntityManager.GetComponentData<SkiRunBinding>(plan.Run);
                if ((b.m_Flags & SkiRunBinding.FlagPaid) == 0 || (b.m_Flags & SkiRunBinding.FlagStepsKnown) != 0)
                    continue;
                b.m_Flags |= PaidStepFlags(plan.Run, plan.Prefab);
                EntityManager.SetComponentData(plan.Run, b);
                credited++;
            }
            if (credited > 0)
                m_BindGeneration++;
            return credited;
        }

        private void RunLoadPass()
        {
            try
            {
                LoadPass();
                int credited = CreditKnownSteps();
                if (credited > 0)
                    Mod.Log.Info($"Ownership [steps] (load): {credited} paid run(s) credited with the features they have (bound before the paid-once memory)");
                // Per-run failures were caught inside LoadPass (its line counts them): the state is understood, but stay conservative: no
                // charges this load.
                if (m_MigrateFailures > 0)
                    LoadPassFailedMode();
                else
                    m_LoadPassDone = true;
            }
            catch (Exception e)
            {
                // NOT m_Disabled (engine notes: load-pass failure).
                LoadPassFailedMode();
                m_SignBuffersPending = true;
                LastLoadPass = "FAILED — see the !!! line; no charges and no new binds this load; the sweep " +
                               "keeps migrating legacy runs (no charge) from the first frame";
                // Its own one-shot (the load pass runs once per load). m_Error stays free for the sweep's own "!!!".
                Mod.Log.Error($"!!! {nameof(SkiRunOwnershipSystem)} EXCEPTION in the load pass — no charges " +
                              "and no new binds this load (SkiRunGateCascadeSystem keeps working). The sweep " +
                              "still migrates runs left carrying Owner(sign) — no charge — on the first frame " +
                              "(paused too) and every 64 frames; until a run is migrated it keeps the " +
                              "one-run-bulldoze trap: bulldozing it deletes its Welcome Sign and, through the " +
                              "cascade, every run bound to that sign. Runs already migrated stay consistent; a " +
                              "run left with neither Owner nor binding re-links free at the next load:\n" + e);
            }
        }

        /// <summary>The degraded mode after a load-pass failure. LoadPassDone stays false (BindCharge refused, the sweep never charges).
        /// The sweep keeps running, and the trigger requests one immediate sweep.</summary>
        private void LoadPassFailedMode()
        {
            m_LoadPassFailed = true;
            m_LoadPassDone = false;
            m_LoadPassRetryPending = true;
        }

        /// <summary>MigrateRun under its own try/catch, so one bad run cannot stop the others. On a throw: m_MigrateFailures counts it,
        /// the first one per load logs "!!!" naming the run and the trap it keeps, and the method returns false. <paramref name="fee"/> =
        /// RunFeeFor(plan.Prefab, plan.AreaM2). The caller computes it ONCE. The method stores it as the binding's paid amount (never charged)
        /// and the load pass's line prints it.</summary>
        private bool TryMigrateRun(in RunPlan plan, int fee, string context, out int entries)
        {
            entries = 0;
            try
            {
                entries = MigrateRun(plan, fee);
                return true;
            }
            catch (Exception e)
            {
                m_MigrateFailures++;
                m_MigrateError.Fail(nameof(SkiRunOwnershipSystem), $" migrating run {RunLabel(plan.Run, plan.Prefab)} ({context}) — " +
                                                                   "skipped, the other runs continue; it may still carry " +
                                                                   $"Owner({SkiLog.Ent(plan.Owner)}): until migrated, bulldozing it " +
                                                                   "deletes that sign and every run bound to it. No charges this load; " +
                                                                   "every sweep retries it (further migration failures this load are " +
                                                                   "only counted)", e);
                return false;
            }
        }

        /// <summary>Load pass steps 1-5. Collect first, mutate after. Never charges.</summary>
        private void LoadPass()
        {
            var timer = Stopwatch.StartNew();
            m_RunLines = 0;
            m_RunLinesSuppressed = 0;
            m_MigrateFailures = 0;

            CollectGates();
            CollectRuns(owned: true);

            int migrated = 0, migratedDead = 0, foreign = 0, restored = 0, rebound = 0;
            int bound = 0, orphaned = 0, unbound = 0, entries = 0, buffers = 0, unexpected = 0;

            // (1) Migrate, strictly before the sign-buffer step and the other actions. Each run under its own try/catch: a failed run is
            // counted and left for the sweep. The others and steps 2-3 continue.
            for (int p = 0; p < m_Plan.Count; p++)
            {
                RunPlan plan = m_Plan[p];
                if (plan.Action != BindAction.MigrateLegacy)
                    continue;
                int fee = RunFeeFor(plan.Prefab, plan.AreaM2); // once: stored and printed
                if (!TryMigrateRun(plan, fee, "load pass", out int removedEntries))
                    continue;
                entries += removedEntries;
                migrated++;
                bool live = plan.Facts.HasBinding ? IsLiveGate(plan.Binding.m_Gate) : plan.OwnerLive;
                if (live)
                    bound++;
                else
                {
                    orphaned++;
                    migratedDead++;
                }
                if (RunLine())
                {
                    Mod.Log.Info($"Ownership [migrate] (load): run {RunLabel(plan.Run, plan.Prefab)} " +
                                 $"Owner({SkiLog.Ent(plan.Owner)}) -> " +
                                 (plan.Facts.HasBinding
                                     ? "Owner removed, existing binding kept (half-migrated)"
                                     : (plan.OwnerLive
                                         ? $"binding to that sign, fee {fee} kept as paid"
                                         : $"paid orphan (sign dead), fee {fee} kept as paid")) +
                                 " — no charge");
                }
            }

            // (2) Sign SubArea buffers.
            for (int g = 0; g < m_Gates.Count; g++)
                entries += CleanSignBuffer(m_Gates[g], ref buffers);

            // (3) Restore, re-link, orphan, and the census of everything else.
            for (int p = 0; p < m_Plan.Count; p++)
            {
                RunPlan plan = m_Plan[p];
                switch (plan.Action)
                {
                    case BindAction.MigrateLegacy:
                        break; // done and counted in (1)
                    case BindAction.LeaveForeign:
                        foreign++;
                        break;
                    case BindAction.KeepBound:
                        bound++;
                        break;
                    case BindAction.RebindFree:
                        Rebind(plan, "load");
                        rebound++;
                        bound++;
                        break;
                    case BindAction.Orphan:
                        Orphan(plan, "load");
                        orphaned++;
                        break;
                    case BindAction.RestoreFree:
                    {
                        Entity sign = m_Gates[plan.Nearest];
                        EntityManager.AddComponentData(plan.Run, new SkiRunBinding(sign,
                            (byte)(SkiRunBinding.FlagPaid | SkiRunBinding.FlagRestored | PaidStepFlags(plan.Run, plan.Prefab)), 0));
                        m_BindGeneration++;
                        restored++;
                        bound++;
                        if (RunLine())
                        {
                            Mod.Log.Info($"Ownership [restore] (load): run {RunLabel(plan.Run, plan.Prefab)} " +
                                         $"linked to sign {SkiLog.Ent(sign)} {plan.NearestDist:F0} m away " +
                                         "— free (lost link restored, D6)");
                        }
                        break;
                    }
                    case BindAction.LeaveUnbound:
                        unbound++;
                        break;
                    default:
                        // BindCharge is impossible with LoadPass = true (the table's row order). Never charge in the load pass, whatever the table
                        // says.
                        unbound++;
                        unexpected++;
                        Mod.Log.Warn($"Binding: load pass — unexpected action {plan.Action} for run " +
                                     $"{RunLabel(plan.Run, plan.Prefab)}; left unbound, NOT charged");
                        break;
                }
            }

            timer.Stop();
            LastBound = bound;
            LastUnbound = unbound;
            LastOrphaned = orphaned;
            LastForeign = foreign;
            LastGates = m_Gates.Count;
            m_LastRunCount = m_Plan.Count;
            m_LastGateWalkAt = UnityEngine.Time.realtimeSinceStartup;
            ResortPresence.SetSignsRuns(m_Gates.Count, m_Plan.Count);

            LastLoadPass = $"{migrated} migrated Owner(sign)→binding (fee kept, no charge), " +
                           $"{migratedDead} of them with a dead sign → paid orphan, {foreign} " +
                           $"foreign-owned left, {restored} restored free, {rebound} paid orphan(s) " +
                           $"re-linked free; sign SubArea: {entries} entr(ies) / {buffers} buffer(s) " +
                           $"removed; now {bound} bound / {orphaned} orphaned / {unbound} unbound " +
                           $"across {m_Gates.Count} sign(s); {timer.Elapsed.TotalMilliseconds:F1} ms" +
                           (unexpected > 0 ? $"; {unexpected} UNEXPECTED action(s), see WARN" : "") +
                           (m_MigrateFailures > 0
                               ? $"; {m_MigrateFailures} MIGRATION FAILURE(S) (see !!!) — those runs may keep " +
                                 "Owner(sign) and the one-run-bulldoze trap until the sweep migrates them; no " +
                                 "charges this load"
                               : "");
            Mod.Log.Info($"Binding: load pass — {LastLoadPass}");
            FlushSuppressedRunLines();
        }

        /// <summary>Load pass step 1 / sweep row 1 (shared). (a) remove the owner's SubArea entries for this run BEFORE (b) removing
        /// Owner. Once Owner is gone, SubAreaReferencesSystem (Owner-gated, :122-134) never removes them. (c) add the binding only when
        /// the run has none (a half-migrated run gets (a)+(b)). The order is (a), (c), (b). A throw between the two structural changes
        /// then leaves Owner + binding (row 1 finishes it, no charge). It never leaves a run with neither, which the sweep would treat as
        /// a NEW run to bind and charge once LoadPassDone. Never charges. Returns entries removed. The binding stores <paramref name="fee"/>
        /// (the area fee, RunFeeFor) as its paid amount.</summary>
        private int MigrateRun(in RunPlan plan, int fee)
        {
            int removed = 0;
            Entity owner = plan.Owner;
            if (owner != Entity.Null && EntityManager.Exists(owner) &&
                EntityManager.HasBuffer<Game.Areas.SubArea>(owner))
            {
                DynamicBuffer<Game.Areas.SubArea> buffer =
                    EntityManager.GetBuffer<Game.Areas.SubArea>(owner);
                for (int i = buffer.Length - 1; i >= 0; i--)
                {
                    if (buffer[i].m_Area == plan.Run)
                    {
                        buffer.RemoveAt(i);
                        removed++;
                    }
                }
            }
            // (c) before (b) (summary). The buffer is not touched after these structural changes.
            if (!plan.Facts.HasBinding)
            {
                EntityManager.AddComponentData(plan.Run, new SkiRunBinding(
                    plan.OwnerLive ? owner : Entity.Null, (byte)(SkiRunBinding.FlagPaid | PaidStepFlags(plan.Run, plan.Prefab)), fee));
                m_BindGeneration++;
            }
            EntityManager.RemoveComponent<Owner>(plan.Run);
            m_BindGeneration++;
            return removed;
        }

        /// <summary>Load pass step 2 for one live sign: drop entries that point at one of our runs or at a non-existing entity (rubble
        /// and any other live non-run entry is kept). Remove the buffer when it is then empty and the sign's PREFAB has no
        /// Game.Prefabs.SubArea buffer (runtime test). Collect first (entries copied out), mutate after. Returns entries removed. It counts
        /// removed buffers.</summary>
        private int CleanSignBuffer(Entity sign, ref int buffersRemoved)
        {
            if (!EntityManager.HasBuffer<Game.Areas.SubArea>(sign))
                return 0;

            m_ScratchAreas.Clear();
            m_ScratchKeep.Clear();
            DynamicBuffer<Game.Areas.SubArea> read = EntityManager.GetBuffer<Game.Areas.SubArea>(sign, isReadOnly: true);
            for (int i = 0; i < read.Length; i++)
                m_ScratchAreas.Add(read[i].m_Area);

            int removed = 0;
            for (int i = 0; i < m_ScratchAreas.Count; i++)
            {
                Entity area = m_ScratchAreas[i];
                bool dangling = !EntityManager.Exists(area);
                bool ours = !dangling && EntityManager.TryGetComponent(area, out PrefabRef areaPrefab) &&
                            IsRunPrefab(areaPrefab.m_Prefab);
                if (dangling || ours)
                    removed++;
                else
                    m_ScratchKeep.Add(area);
            }

            if (removed > 0)
            {
                DynamicBuffer<Game.Areas.SubArea> write = EntityManager.GetBuffer<Game.Areas.SubArea>(sign);
                write.Clear();
                for (int i = 0; i < m_ScratchKeep.Count; i++)
                    write.Add(new Game.Areas.SubArea(m_ScratchKeep[i]));
            }

            if (m_ScratchKeep.Count == 0 &&
                EntityManager.TryGetComponent(sign, out PrefabRef signPrefab) &&
                !EntityManager.HasBuffer<Game.Prefabs.SubArea>(signPrefab.m_Prefab))
            {
                EntityManager.RemoveComponent<Game.Areas.SubArea>(sign);
                buffersRemoved++;
            }
            m_ScratchAreas.Clear();
            m_ScratchKeep.Clear();
            return removed;
        }

        private void Sweep(string why)
        {
            // A timer sweep in a city with no run of ours and no known sign has nothing to bind, migrate or count. It only walks the
            // buildings (to keep the sign count honest) once per CensusHeartbeatS. Event sweeps (a drawn run, a placed sign, the load-pass
            // retry) and any city with a run always take the full path.
            // With a trusted sign cache the check is O(signs): skip unless the sign count changed since the last census.
            float t0 = UnityEngine.Time.realtimeSinceStartup;
            bool ownedQuery = PerfScaleRules.RunQueryOwned(false, m_LoadPassFailed, m_LoadPassRetryPending);   // a failed load pass keeps the full query for every retry
            if (why == TimerSweepWhy && m_LastRunCount == 0 && !AnyRunOfOurs(ownedQuery))
            {
                if (!PerfScaleRules.MustWalkGates(m_GateCacheValid, m_GateWatchLive))
                {
                    EnsureGates();
                    if (m_Gates.Count == LastGates)
                        return;
                }
                else if (t0 - m_LastGateWalkAt < Tuning.CensusHeartbeatS)
                    return;
            }
            m_LastGateWalkAt = t0;
            var sweepTimer = m_SweepTimer;
            sweepTimer.Restart();

            m_RunLines = 0;
            m_RunLinesSuppressed = 0;
            m_MigrateFailures = 0;
            m_LoadPassRetryPending = false; // any sweep serves the post-failure retry (ownedQuery was captured above; m_LoadPassFailed keeps later sweeps on the full query)

            CollectGates();
            CollectRuns(ownedQuery);

            int bound = 0, unbound = 0, orphaned = 0, foreign = 0;
            int newBinds = 0, rebound = 0, newOrphans = 0, migrated = 0, refused = 0, unexpected = 0;
            int signEntries = 0, signBuffers = 0;
            long chargedThisSweep = 0;
            for (int p = 0; p < m_Plan.Count; p++)
            {
                RunPlan plan = m_Plan[p];
                switch (plan.Action)
                {
                    case BindAction.MigrateLegacy:
                    {
                        // Own try/catch per run: a run that fails is counted (census suffix) and retried next sweep. The others continue. The area fee
                        // is stored as paid (never charged, and this line prints none).
                        if (!TryMigrateRun(plan, RunFeeFor(plan.Prefab, plan.AreaM2), why, out int _))
                            break;
                        migrated++;
                        bool live = plan.Facts.HasBinding ? IsLiveGate(plan.Binding.m_Gate) : plan.OwnerLive;
                        if (live)
                            bound++;
                        else
                            orphaned++;
                        if (RunLine())
                        {
                            Mod.Log.Warn($"Ownership [migrate] ({why}): run {RunLabel(plan.Run, plan.Prefab)} " +
                                         $"still carried Owner({SkiLog.Ent(plan.Owner)}) — late: " +
                                         (m_LoadPassFailed
                                             ? "this load's load pass failed before finishing it (see !!!)"
                                             : "the load pass missed this run") +
                                         "; migrated to " + (live ? "a binding" : "a paid orphan") + ", no charge");
                        }
                        break;
                    }
                    case BindAction.LeaveForeign:
                        foreign++;
                        break;
                    case BindAction.KeepBound:
                        bound++;
                        break;
                    case BindAction.RebindFree:
                        Rebind(plan, why);
                        rebound++;
                        bound++;
                        break;
                    case BindAction.Orphan:
                        if (Orphan(plan, why))
                            newOrphans++;
                        orphaned++;
                        break;
                    case BindAction.BindCharge:
                    {
                        if (!m_LoadPassDone)
                        {
                            // The sweep also runs after a failed load pass, and this refusal is what keeps it from charging this load.
                            unbound++;
                            refused++;
                            if (!m_RefuseWarned)
                            {
                                m_RefuseWarned = true;
                                Mod.Log.Warn($"Ownership ({why}): bind refused — this load's load " +
                                             (m_LoadPassFailed
                                                 ? "pass FAILED (see !!!): no new binds or charges this load (a run " +
                                                   "drawn now is linked free by the next load's restore, D6); "
                                                 : "pass has not completed; ") +
                                             "run(s) counted unbound, NOT charged (warned once per load)");
                            }
                            break;
                        }
                        Entity sign = m_Gates[plan.Nearest];
                        // The area fee of the run's features now, SkiRunFees.Fee(features, plan area). A preset prefab answers its kind's
                        // features, the fee the drawing tooltip shows (SkiRunTooltipSystem). The steps paid are remembered.
                        RunFeatures features = FeaturesFor(plan.Run, plan.Prefab);
                        int cost = Math.Max(0, SkiRunFees.Fee(features, plan.AreaM2));
                        // Binding first, synchronously. Charge right after (a later feature: SettleFeatureSteps).
                        EntityManager.AddComponentData(plan.Run, new SkiRunBinding(sign,
                            (byte)(SkiRunBinding.FlagPaid | SkiRunBinding.FlagStepsKnown | SkiRunFees.StepsOf(features)), cost));
                        m_BindGeneration++;
                        Charge(cost);
                        chargedThisSweep += cost;
                        newBinds++;
                        bound++;
                        if (RunLine())
                        {
                            Mod.Log.Info($"Ownership [bind] ({why}): run {RunLabel(plan.Run, plan.Prefab)} " +
                                         $"bound to sign {SkiLog.Ent(sign)} {plan.NearestDist:F0} m away " +
                                         $"— charged {cost} (one-time, {features}: {SkiRunFees.BaseFee(features)} + " +
                                         $"{SkiRunFees.PerHaFee(features)}/ha × {plan.AreaM2 / 10000f:F2} ha)");
                        }
                        break;
                    }
                    case BindAction.LeaveUnbound:
                        unbound++;
                        break;
                    default:
                        // RestoreFree is impossible with LoadPass = false (the table's row order).
                        unbound++;
                        unexpected++;
                        Mod.Log.Warn($"Ownership ({why}): unexpected action {plan.Action} for run " +
                                     $"{RunLabel(plan.Run, plan.Prefab)}; left as is, NOT charged");
                        break;
                }
            }

            // Load pass step 2, owed by the sweep after a load pass that threw. It drops sign SubArea entries that point at our runs or at dead
            // entities, and the empty buffer. Only once the step completes (a throw propagates to the caller's one-shot "!!!" like any sweep
            // exception).
            if (m_SignBuffersPending)
            {
                for (int g = 0; g < m_Gates.Count; g++)
                    signEntries += CleanSignBuffer(m_Gates[g], ref signBuffers);
                m_SignBuffersPending = false;
            }

            int gates = m_Gates.Count;
            int migrateFailures = m_MigrateFailures;
            // On any change at once. When unchanged, a CensusHeartbeatS heartbeat.
            float now = UnityEngine.Time.realtimeSinceStartup;
            m_LastRunCount = m_Plan.Count;
            ResortPresence.SetSignsRuns(gates, m_Plan.Count);
            // An unchanged census with everything at zero is not proof of life worth a line every 120 s.
            bool allZero = bound == 0 && unbound == 0 && orphaned == 0 && foreign == 0 && gates == 0;
            bool log = bound != LastBound || unbound != LastUnbound || orphaned != LastOrphaned ||
                       foreign != LastForeign || gates != LastGates || newBinds > 0 ||
                       rebound > 0 || newOrphans > 0 || migrated > 0 || refused > 0 ||
                       unexpected > 0 || signEntries > 0 || signBuffers > 0 ||
                       migrateFailures != m_LastMigrateFailures ||
                       (!allZero && !(now - m_LastCensusLineAt < Tuning.CensusHeartbeatS));
            m_LastMigrateFailures = migrateFailures;
            if (log)
            {
                m_LastCensusLineAt = now;
                Mod.Log.Info($"Ownership: {bound} bound + {unbound} unbound + {orphaned} orphaned " +
                             $"run(s), {gates} gate(s)" +
                             (foreign > 0 ? $", {foreign} foreign-owned" : "") +
                             (newBinds > 0 ? $", {newBinds} new bind(s) -{chargedThisSweep}" : "") +
                             (rebound > 0 ? $", {rebound} paid orphan(s) re-linked free" : "") +
                             (newOrphans > 0 ? $", {newOrphans} new paid orphan(s)" : "") +
                             (migrated > 0 ? $", {migrated} late migration(s)" : "") +
                             (migrateFailures > 0
                                 ? $", {migrateFailures} MIGRATION FAILURE(S) (still Owner(sign): one-run-bulldoze trap)"
                                 : "") +
                             (signEntries > 0 || signBuffers > 0
                                 ? $", sign SubArea {signEntries} entr(ies) / {signBuffers} buffer(s) removed"
                                 : "") +
                             (refused > 0
                                 ? (m_LoadPassFailed
                                     ? $", {refused} bind(s) refused (load pass FAILED this load)"
                                     : $", {refused} bind(s) refused before the load pass")
                                 : "") +
                             (m_LoadPassFailed ? " — LOAD PASS FAILED this load: migrate / re-link only, no charges" : "") +
                             (unbound > 0 && gates == 0
                                 ? " — unbound runs stay bare until a Ski Area Welcome " +
                                   $"Sign is placed within {Tuning.TetherM:F0} m"
                                 : "") +
                             (orphaned > 0 && gates == 0
                                 ? " — paid orphans re-link free when a sign is placed within " +
                                   $"{Tuning.TetherM:F0} m"
                                 : "") +
                             $" [{sweepTimer.Elapsed.TotalMilliseconds:F2} ms, sign walks this load {GateWalks}]");
            }
            SkiPerfMeter.Pass(PerfPass.OwnershipSweep, sweepTimer.Elapsed.TotalMilliseconds);
            LastBound = bound;
            LastUnbound = unbound;
            LastOrphaned = orphaned;
            LastForeign = foreign;
            LastGates = gates;
            FlushSuppressedRunLines();
        }

        /// <summary>Table row 4: m_Gate = the nearest sign in tether. Flags and paid amount kept. No charge.</summary>
        private void Rebind(in RunPlan plan, string why)
        {
            Entity sign = m_Gates[plan.Nearest];
            SkiRunBinding binding = plan.Binding;
            Entity old = binding.m_Gate;
            binding.m_Gate = sign;
            EntityManager.SetComponentData(plan.Run, binding);
            m_BindGeneration++;
            if (RunLine())
            {
                Mod.Log.Info($"Ownership [rebind] ({why}): run {RunLabel(plan.Run, plan.Prefab)} " +
                             $"re-linked to sign {SkiLog.Ent(sign)} {plan.NearestDist:F0} m away " +
                             $"(was {(old == Entity.Null ? "none" : SkiLog.Ent(old))}) — no charge " +
                             "(fee already paid)");
            }
        }

        /// <summary>Table row 5: m_Gate = Null when it was not (the transition, WARN once per run). Flags and paid amount kept. Returns
        /// true on the transition.</summary>
        private bool Orphan(in RunPlan plan, string why)
        {
            if (plan.Facts.GateNull)
                return false; // already a paid orphan: nothing to write
            SkiRunBinding binding = plan.Binding;
            Entity old = binding.m_Gate;
            binding.m_Gate = Entity.Null;
            EntityManager.SetComponentData(plan.Run, binding);
            m_BindGeneration++;
            if (RunLine())
            {
                Mod.Log.Warn($"Ownership [orphan] ({why}): run {RunLabel(plan.Run, plan.Prefab)} — " +
                             $"sign {SkiLog.Ent(old)} gone without the cascade; kept as a paid " +
                             $"orphan (no snow, bills or score; re-links free to a sign within " +
                             $"{Tuning.TetherM:F0} m)");
            }
            return true;
        }

        /// <summary>Any run of ours in the world. Empty query = no sync. Otherwise one chunk scan of the Surface areas (a handful in a
        /// vanilla city). Main thread.</summary>
        private bool AnyRunOfOurs(bool owned)
        {
            EntityQuery query = owned ? m_RunAreaQuery : m_RunAreaFreeQuery;
            if (query.IsEmptyIgnoreFilter)
                return false;
            query.CompleteDependency();
            var prefabRefHandle = GetComponentTypeHandle<PrefabRef>(isReadOnly: true);
            using (var chunks = query.ToArchetypeChunkArray(Allocator.Temp))
            {
                for (int c = 0; c < chunks.Length; c++)
                {
                    var prefabRefs = chunks[c].GetNativeArray(ref prefabRefHandle);
                    for (int i = 0; i < prefabRefs.Length; i++)
                    {
                        if (IsRunPrefab(prefabRefs[i].m_Prefab))
                            return true;
                    }
                }
            }
            return false;
        }

        /// <summary>The sweep's sign list (m_Gates / m_GatePos, indexed by RunPlan.Nearest): the cache, current (EnsureGates).</summary>
        private void CollectGates()
        {
            EnsureGates();
        }

        /// <summary>Fills m_Plan with every live run of ours, its facts and its decision. Call CollectGates first (SignInTether reads
        /// m_Gates). Two loops: the chunk walk only copies (entity, prefab, center). The per-run EntityManager reads happen after the
        /// chunk arrays are released.</summary>
        private void CollectRuns(bool owned)
        {
            m_Plan.Clear();
            EntityQuery runQuery = owned ? m_RunAreaQuery : m_RunAreaFreeQuery;   // the load pass and its retry also migrate owned legacy runs
            if (runQuery.IsEmptyIgnoreFilter)
                return;

            runQuery.CompleteDependency();
            var entityHandle = GetEntityTypeHandle();
            var prefabRefHandle = GetComponentTypeHandle<PrefabRef>(isReadOnly: true);
            var geometryHandle = GetComponentTypeHandle<Geometry>(isReadOnly: true);
            using (var runChunks = runQuery.ToArchetypeChunkArray(Allocator.Temp))
            {
                for (int c = 0; c < runChunks.Length; c++)
                {
                    var entities = runChunks[c].GetNativeArray(entityHandle);
                    var prefabRefs = runChunks[c].GetNativeArray(ref prefabRefHandle);
                    var geometries = runChunks[c].GetNativeArray(ref geometryHandle);
                    for (int i = 0; i < prefabRefs.Length; i++)
                    {
                        Entity prefab = prefabRefs[i].m_Prefab;
                        if (!IsRunPrefab(prefab))
                            continue;
                        m_Plan.Add(new RunPlan
                        {
                            Run = entities[i],
                            Prefab = prefab,
                            Center = geometries[i].m_CenterPosition.xz,
                            AreaM2 = geometries[i].m_SurfaceArea, // the fee's plan area
                        });
                    }
                }
            }

            for (int p = 0; p < m_Plan.Count; p++)
                m_Plan[p] = PlanRun(m_Plan[p], owned);
        }

        /// <summary>Builds one run's BindFacts (definitions: EngineNotes/SkiRunBindingRules.md) and decides. Read-only.</summary>
        private RunPlan PlanRun(RunPlan seed, bool loadPass)
        {
            Entity run = seed.Run;
            float2 center = seed.Center;
            var plan = new RunPlan
            {
                Run = run,
                Prefab = seed.Prefab,
                Center = center,
                AreaM2 = seed.AreaM2, // a fresh plan: a forgotten copy would charge the 0-ha base fee
                Nearest = -1,
                NearestDist = float.PositiveInfinity,
            };
            BindFacts facts = default;
            facts.LoadPass = loadPass;

            if (EntityManager.TryGetComponent(run, out Owner owner))
            {
                facts.HasOwner = true;
                plan.Owner = owner.m_Owner;
                plan.OwnerLive = IsLiveGate(owner.m_Owner);
                // Our sign (live or Deleted) OR no longer existing (Null after the load remap, or destroyed): legacy. A LIVE entity of any
                // other prefab: foreign.
                facts.OwnerIsOurSign = plan.OwnerLive ||
                    owner.m_Owner == Entity.Null ||
                    !EntityManager.Exists(owner.m_Owner) ||
                    (EntityManager.TryGetComponent(owner.m_Owner, out PrefabRef ownerPrefab) &&
                     m_GatePrefabs.Contains(ownerPrefab.m_Prefab));
            }

            if (EntityManager.TryGetComponent(run, out SkiRunBinding binding))
            {
                facts.HasBinding = true;
                plan.Binding = binding;
                facts.GateNull = binding.m_Gate == Entity.Null;
                facts.GateLive = IsLiveGate(binding.m_Gate);
            }

            for (int g = 0; g < m_GatePos.Count; g++)
            {
                float d = math.distance(center, m_GatePos[g]);
                if (d < plan.NearestDist)
                {
                    plan.NearestDist = d;
                    plan.Nearest = g;
                }
            }
            facts.SignInTether = plan.Nearest >= 0 && plan.NearestDist <= Tuning.TetherM;

            plan.Facts = facts;
            plan.Action = SkiRunBindingRules.Decide(in facts);
            return plan;
        }

        private void Charge(int amount)
        {
            if (amount <= 0)
                return;
            Entity city = m_CitySystem.City;
            if (city == Entity.Null || !EntityManager.HasComponent<PlayerMoney>(city))
            {
                if (!m_CityWarned)
                {
                    m_CityWarned = true;
                    Mod.Log.Warn("Ownership: City entity has no PlayerMoney — bind charges " +
                                 "skipped (warned once per load)");
                }
                return;
            }
            PlayerMoney money = EntityManager.GetComponentData<PlayerMoney>(city);
            money.Subtract(amount);
            EntityManager.SetComponentData(city, money);
        }

        private bool RunLine()
        {
            if (m_RunLines < Tuning.RunLinesPerPassMax)
            {
                m_RunLines++;
                return true;
            }
            m_RunLinesSuppressed++;
            return false;
        }

        private void FlushSuppressedRunLines()
        {
            if (m_RunLinesSuppressed > 0)
            {
                Mod.Log.Info($"Ownership: {m_RunLinesSuppressed} further per-run line(s) suppressed " +
                             $"this pass (cap {Tuning.RunLinesPerPassMax}); the census line above " +
                             "carries the totals");
            }
            m_RunLines = 0;
            m_RunLinesSuppressed = 0;
        }

        private string RunLabel(Entity run, Entity prefab)
        {
            return $"{m_PrefabSystem.GetPrefabName(prefab)} {run.Index}:{run.Version}";
        }

        private void ResolvePrefabs()
        {
            // Session cache, but only once both sets exist: a pre-import session retries on the next load instead of staying inert until
            // restart.
            if (m_PrefabsResolved)
                return;
            m_GroomedPrefabs.Clear();
            m_SnowmakingPrefabs.Clear();
            m_NightPrefabs.Clear();
            m_NaturalPrefabs.Clear();
            m_CatTrackPrefabs.Clear();
            m_GatePrefabs.Clear();
            // RunKind order: groomed, snowmaking, night, natural (3), cat track (4; a SurfacePrefab whose AreaType is forged to Space at
            // load by SkiRunAreaTypeSystem so it can cross other runs)
            PrefabLookup.ResolveInto(m_PrefabSystem, m_PrefabScanQuery, "SurfacePrefab", SkiCatalog.RunSurfaces(natural: true, catTrack: true),
                new ICollection<Entity>[] { m_GroomedPrefabs, m_SnowmakingPrefabs, m_NightPrefabs, m_NaturalPrefabs, m_CatTrackPrefabs },
                "Ownership: prefab");
            PrefabLookup.ResolveInto(m_PrefabSystem, m_PrefabScanQuery, "BuildingPrefab", GateNames, m_GatePrefabs, "Ownership: prefab");
            m_PrefabsResolved = m_GatePrefabs.Count > 0 &&
                (m_GroomedPrefabs.Count > 0 || m_SnowmakingPrefabs.Count > 0 || m_NightPrefabs.Count > 0 ||
                 m_NaturalPrefabs.Count > 0);
        }
    }
}
