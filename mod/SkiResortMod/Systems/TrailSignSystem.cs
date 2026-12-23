// Trail signs: signposts at forks, a board at each trail bottom,
// difficulty markers by the grading in use (North American or European) and edge poles, all DERIVED from the trails. The plan is the
// pure TrailSignRules.Plan; this system stands it as props and keeps it current.
//   * Never saved. Each sign is the prefab's archetype minus Static, plus Stopped, InterpolatedTransform and LivePath (the groomer and gear
//     idiom: SkiGroomerSystem.Spawn, SkiCarrierSystem.CreateGearOf). The saver skips LivePath (SerializerSystem.cs:200-211, 1.7.0f1) and
//     ClearSystem destroys every PrefabRef entity on a load, so a save holds no sign and a load starts with none: the first pass after the
//     load stands them again from the trails. No search tree: not clickable, no bulldoze, no overlap.
//   * Input: TrailSystem.Trails() (shapes, kinds, flags: FlagSignsOff = none of the trail's own signs), the catalog's band and grade per
//     trail, DisplayState.Scheme, the lift stations and PlacedSignSystem.Revision (hand-placed signs). Checked every CheckEveryFrames frames by a cheap input hash; a settled change
//     re-plans every trail on a worker thread and re-stands only the trails whose spots moved (TrailSignRules.Key per trail).
//     TrailSignSystem.Plan.cs holds the settle rule, the worker and the obstacles (buildings, props, trees).
//   * Work is spread: at most MaxCreatesPerFrame signs stood and MaxDeletesPerFrame removed per frame.
//   * Terrain: a sign stands on the terrain height at its spot. Every HeightCheckS of real time the standing signs are compared with the
//     terrain; a trail with a sign off by more than HeightDriftM is stood again.
//   * Prefabs (TrailSignRules.AllPrefabs) are resolved once per load by name (PIPELINE PREFABID: the name-only PrefabID, else the name
//     scan). A prefab that is not loaded is skipped with one [prefab] line: the vanilla signpost and board stand without our set.
//     A variation (the EU disc, the pole) is chosen by its PseudoRandomSeed: the first seed from the spot's hash whose color pick
//     (SkiCarrierRules.GearColorIndex, MeshColorSystem's rule) is the wanted row.
// Phase: Modification4B (Mod.cs): MainLoop, so it runs while paused; a Deleted tag still reaches vanilla's Modification5 systems before
// CleanUpSystem; the new entities' Created / Updated give the first culling pass at PreCulling. Game mode only.
// TrailSignSystem.Junctions.cs: junction sign gantries at the decision points (they replace the signpost there) and a status board
// at each lift base with a live open / closed lamp; the lift lines feed the plan (signs keep clear of them).
// Options "Trail signs" (ShowTrailSigns) off removes every sign this system stands (base and junction signs) and plans nothing; on stands them
// again from the trails (SignsWanted). One [option] line per switch.
// TrailSignRules.Derived.cs and TrailSignSystem.Closures.cs: the derived kinds (trailheads, closure ropes, slow, merge, caution, park
// gates), the lodge rows and the European disc digits plan only with their art loaded (the [prefab] line names the kinds on); a spot may
// stand several props (TrailSignRules.PartsOf). The closure ropes stand only while their trail shows closed (the live layer, every 64
// frames); a gantry naming a trail that changed state stands again ("(Closed)" text, the sashes). One [closed] line per minute at most.
// Log discipline: one ARMED line per load, one [prefab] line, one [plan] line per re-plan that changed anything (+ one [junction] line), one
// [cost] line per burst, at most one [lamp] line per minute, a one-shot "!!!" catch that turns the system off until the next load.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Rendering;
using Game.Routes;
using Game.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailSignSystem : GameSystemBase
    {
        private const int CheckEveryFrames = 30;
        private const int MaxCreatesPerFrame = 64;
        private const int MaxDeletesPerFrame = 256;
        private const double HeightCheckS = 60.0;
        private const float HeightDriftM = 0.25f;
        private const int SeedTries = 256;

        private struct PrefabInfo
        {
            public Entity Prefab;
            public EntityArchetype Archetype;
            /// <summary>The prefab's archetype minus Static, plus Stopped, InterpolatedTransform and LivePath (the file header's changes),
            /// made once per load: a sign is one structural change (CreateEntity), not five. Invalid = the old path (Spawn).</summary>
            public EntityArchetype SignArchetype;
        }

        private sealed class Standing
        {
            public ulong Key;
            public bool Seen;
            /// <summary>Every prop stood for the trail's spots (a spot may stand several: digits, plates) and one ground point per spot
            /// (the height check).</summary>
            public readonly List<Entity> Signs = new List<Entity>();
            public readonly List<float3> At = new List<float3>();
            /// <summary>The trail's closure rope sets (planned with the trail, stood only while it shows closed: the live layer), their
            /// props and ground points, and whether they stand.</summary>
            public readonly List<SignSpot> Closures = new List<SignSpot>();
            public readonly List<Entity> ClosureSigns = new List<Entity>();
            public readonly List<float3> ClosureAt = new List<float3>();
            public bool ClosedShown;
            /// <summary>The trail's seasonal signs (TrailSignRules.IsSeasonal: slow, merge, caution; planned with the trail, stood only while
            /// its area is in season), their props and ground points, and whether they stand.</summary>
            public readonly List<SignSpot> Seasonal = new List<SignSpot>();
            public readonly List<Entity> SeasonalSigns = new List<Entity>();
            public readonly List<float3> SeasonalAt = new List<float3>();
            public bool SeasonShown;
        }

        private struct Pending
        {
            public Entity Trail;
            public SignSpot Spot;
            /// <summary>A closure rope set (stood into Standing.ClosureSigns).</summary>
            public bool Closure;
            /// <summary>A seasonal sign (stood into Standing.SeasonalSigns).</summary>
            public bool Seasonal;
        }

        private TrailSystem m_Trails;
        private SkiRunCatalogSystem m_Catalog;
        private TerrainSystem m_Terrain;
        private PrefabSystem m_Prefabs;

        private bool m_Armed, m_Failed, m_Resolved;
        private readonly Dictionary<string, PrefabInfo> m_PrefabByName = new Dictionary<string, PrefabInfo>();
        private readonly Dictionary<Entity, Standing> m_Standing = new Dictionary<Entity, Standing>();
        private readonly List<Pending> m_Queue = new List<Pending>();
        private readonly List<Entity> m_Deletes = new List<Entity>();
        private int m_Frame;
        private readonly Stopwatch m_Clock = new Stopwatch();
        private double m_NextHeightS;

        // plan scratch
        private readonly List<SignTrail> m_PlanTrails = new List<SignTrail>();
        private readonly List<Entity> m_PlanEntities = new List<Entity>();
        private readonly List<SignSpot> m_Spots = new List<SignSpot>();
        private readonly List<float2> m_Tops = new List<float2>(), m_Bottoms = new List<float2>(), m_Stations = new List<float2>();
        private List<SignSpot>[] m_ByTrail = new List<SignSpot>[0];

        // the burst's numbers for the [cost] line
        private bool m_BurstOn;
        private int m_BurstCreated, m_BurstDeleted, m_BurstSkipped, m_BurstFrames;
        private long m_BurstTicks, m_BurstMaxTicks;

        /// <summary>Signs standing now (dev / bridge).</summary>
        public int StandingCount { get; private set; }

        /// <summary>Re-plans this load (dev / bridge).</summary>
        public int Plans { get; private set; }

        /// <summary>The first plan after a load stands, and nothing is on its way.</summary>
        internal bool Settled => !m_Armed || m_Failed || m_SignsOff ||
                                 (Plans > 0 && m_Task == null && !m_ObstaclesPending && m_Deletes.Count == 0 && m_Queue.Count == 0 && !JunctionBusy);

        /// <summary>Adds every sign, gantry, board and rope that stands (never saved, so in no search tree).</summary>
        internal void StandingProps(List<Entity> into)
        {
            foreach (Standing s in m_Standing.Values)
            {
                into.AddRange(s.Signs);
                into.AddRange(s.ClosureSigns);
                into.AddRange(s.SeasonalSigns);
            }
            foreach (GantryStanding g in m_Gantries.Values)
                into.AddRange(g.Parts);
            foreach (BoardStanding b in m_Boards.Values)
                into.Add(b.Board);   // its lamp hangs on it
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            TakePlanTypes();   // FIRSTSYNC: TrailSignSystem.Plan.cs
            // FIRSTSYNC (tools/check-first-sync.js): take here each type that an update takes later. The first take of a type in an update
            // completes every job of every type this system uses (SystemState.AddReaderWriter), once per game.
            GetComponentLookup<PrefabData>(isReadOnly: true);
            GetComponentLookup<ObjectData>(isReadOnly: true);
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiRunCatalogSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Clock.Start();
            InitObstacleJob();   // The obstacle job's reflection data before its first Schedule (the first gather paid it)
            CreateLodgeLookups();   // TrailSignSystem.Closures.cs
            Current = this;
        }

        protected override void OnDestroy()
        {
            DropPlan();   // No worker may read the terrain arrays after this
            if (ReferenceEquals(Current, this))
                Current = null;
            base.OnDestroy();
        }

        /// <summary>The live instance, for the Write Everywhere formulas (SkiSignWe: main thread, WE runs them with Run). Null before
        /// OnCreate and after OnDestroy.</summary>
        internal static TrailSignSystem Current { get; private set; }

        /// <summary>The first plan of a process pays the JIT of the sign code
        /// (gather and apply cost several ms, later loads far less): the sign code's call tree is compiled on a worker (SkiWarmUp) at the first
        /// Game-mode preload.</summary>
        private static readonly WarmWalk s_Warm = new WarmWalk("TrailSigns [warm]: the sign plan's call tree",
            typeof(TrailSignSystem), typeof(TrailSignRules), typeof(JunctionSignRules), typeof(SignObstacles), typeof(SignObstacle),
            typeof(ObstacleClear), typeof(SignPlanInput), typeof(SignPlanResult), typeof(SignPlanOut), typeof(JunctionPlanOut));

        /// <summary>Never throws (GameSystemBase disables a system whose OnGamePreload throws). ClearSystem destroys every sign entity on a
        /// load, so forgetting them here leaves nothing behind. The first preload binds the optional Write Everywhere integration once
        /// per session (every mod's OnLoad has run by then; its result sets JunctionSignSeam.NamesAvailable before the first plan).</summary>
        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            m_Armed = false;
            ResetState();
            Integrations.WriteEverywhereIntegration.EnsureBound();
            if (mode == GameMode.Game)
                s_Warm.Start();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            ResetState();
            m_Armed = mode == GameMode.Game;
            m_Failed = false;
            m_Resolved = false;
            m_OneOpSpawns = m_FiveOpSpawns = 0;
            m_SpawnPathLogged = false;
            Plans = 0;
            if (m_Armed)
                SkiLog.Armed("TrailSigns", "TrailSigns ARMED: signposts, boards, difficulty markers and edge poles derived from the trails, never saved " +
                             $"(re-plan check every {CheckEveryFrames} frames, at most {MaxCreatesPerFrame} stood per frame)");
        }

        private void ResetState()
        {
            DropPlan();   // Waits for a running worker (a load reallocates the terrain arrays it reads)
            m_Standing.Clear();
            m_Queue.Clear();
            m_Deletes.Clear();
            m_Frame = 0;
            m_NextHeightS = m_Clock.Elapsed.TotalSeconds + HeightCheckS;
            StandingCount = 0;
            m_BurstOn = false;
            m_SignsOff = false;   // a load with the option off logs its one [option] line again
            ResetJunctions();
            ResetDerived();   // TrailSignSystem.Closures.cs
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(TrailSignSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || m_Failed)
                return;
            try
            {
                if (!m_Resolved)
                    Resolve();
                if (!SignsWanted())
                {
                    if ((m_Task != null && m_Task.IsCompleted) || (m_ObstaclesPending && m_ObstacleHandle.IsCompleted))
                        DropPlan();   // Trail signs off: a finished plan is not applied; switching on re-plans from scratch
                    return;
                }
                if (m_ObstaclesPending)
                    FinishObstacles();   // The obstacle job done: the worker starts
                if (m_Task != null && m_Task.IsCompleted)
                    ApplyPlan();   // The worker's plan
                if (++m_Frame % CheckEveryFrames == 0)
                    CheckInputs();
                if (m_ObstaclesPending && m_ObstacleFrame == m_Frame)
                    return;   // the obstacle job was scheduled in this update: no structural change until it is registered (next update)
                if (m_Deletes.Count == 0 && m_Queue.Count == 0 && !JunctionBusy)
                {
                    if (m_BurstOn)
                        EndBurst();
                    CheckLamps();
                    CheckClosures();   // The live closed layer (TrailSignSystem.Closures.cs)
                    double now = m_Clock.Elapsed.TotalSeconds;
                    if (now >= m_NextHeightS)
                    {
                        m_NextHeightS = now + HeightCheckS;
                        CheckHeights();
                    }
                    return;
                }
                long start = Stopwatch.GetTimestamp();
                m_BurstOn = true;
                DrainDeletes();
                DrainCreates();
                long ticks = Stopwatch.GetTimestamp() - start;
                m_BurstFrames++;
                m_BurstTicks += ticks;
                m_BurstMaxTicks = Math.Max(m_BurstMaxTicks, ticks);
            }
            catch (Exception ex)
            {
                m_Failed = true;
                Mod.Log.Error($"TrailSigns !!! {ex.GetType().Name}: {ex.Message}; signs off until the next load\n{ex.StackTrace}");
            }
        }

        // ---------------------------------------------------------------------------------------------------------------- the option

        private bool m_SignsOff;

        /// <summary>Options "Trail signs" (SkiResortSettings.ShowTrailSigns, read every frame). Off: once, every standing and queued
        /// sign (trails, gantries, boards) is dropped and queued for removal, then only the removals run (MaxDeletesPerFrame) and nothing
        /// is planned. On again: the next input check re-plans from nothing and stands every sign anew. The signs are never saved, so a
        /// load with the option off stands none. False while off.</summary>
        private bool SignsWanted()
        {
            bool show = Mod.Settings == null || Mod.Settings.ShowTrailSigns;
            if (show)
            {
                if (m_SignsOff)
                {
                    m_SignsOff = false;
                    m_Settle = default;   // the next settled check re-plans every trail, gantry and board (the settle rule)
                    m_Frame = CheckEveryFrames - 1;
                    Mod.Log.Info("TrailSigns [option]: Trail signs on, standing the signs again from the trails");
                }
                return true;
            }
            if (!m_SignsOff)
            {
                m_SignsOff = true;
                int before = m_Deletes.Count;
                foreach (KeyValuePair<Entity, Standing> kv in m_Standing)
                    Unstand(kv.Key, kv.Value);
                m_Standing.Clear();
                m_Queue.Clear();
                foreach (GantryStanding g in m_Gantries.Values)
                    UnstandGantry(g);
                foreach (BoardStanding b in m_Boards.Values)
                    UnstandBoard(b);
                ResetJunctions();
                m_Settle = default;
                Mod.Log.Info($"TrailSigns [option]: Trail signs off, removing {m_Deletes.Count - before} sign(s) " +
                             $"(at most {MaxDeletesPerFrame} per frame); nothing is planned while off");
            }
            if (m_Deletes.Count > 0)
            {
                long start = Stopwatch.GetTimestamp();
                m_BurstOn = true;
                DrainDeletes();
                long ticks = Stopwatch.GetTimestamp() - start;
                m_BurstFrames++;
                m_BurstTicks += ticks;
                m_BurstMaxTicks = Math.Max(m_BurstMaxTicks, ticks);
            }
            else if (m_BurstOn)
                EndBurst();
            return false;
        }

        // ---------------------------------------------------------------------------------------------------------------- prefabs

        /// <summary>The base set and the junction set, resolved together once per load.</summary>
        private static readonly string[] AllSignPrefabs = Concat(Concat(TrailSignRules.AllPrefabs, JunctionSignRules.AllPrefabs), TrailSignRules.DerivedPrefabs);

        private static string[] Concat(string[] a, string[] b)
        {
            var all = new List<string>(a);
            foreach (string n in b)
                if (!all.Contains(n))
                    all.Add(n);
            return all.ToArray();
        }

        private void Resolve()
        {
            m_Resolved = true;
            m_PrefabByName.Clear();
            var missing = new List<string>();
            string[] names = AllSignPrefabs;
            Entity[] found = PrefabLookup.Resolve(m_Prefabs,
                GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<ObjectData>()), nameof(StaticObjectPrefab), names);
            for (int n = 0; n < names.Length; n++)
            {
                Entity e = found[n];
                if (e != Entity.Null && EntityManager.HasComponent<ObjectData>(e) && EntityManager.GetComponentData<ObjectData>(e).m_Archetype.Valid)
                {
                    EntityArchetype archetype = EntityManager.GetComponentData<ObjectData>(e).m_Archetype;
                    m_PrefabByName[names[n]] = new PrefabInfo { Prefab = e, Archetype = archetype, SignArchetype = SignArchetypeOf(archetype) };
                }
                else
                    missing.Add(names[n]);
            }
            m_DerivedOn = TrailSignRules.KindsLoaded(m_PrefabByName.ContainsKey);   // A kind whose art is not loaded plans nothing
            int signArchetypes = 0;
            foreach (PrefabInfo info in m_PrefabByName.Values)
                if (info.SignArchetype.Valid)
                    signArchetypes++;
            Mod.Log.Info($"TrailSigns [prefab]: {m_PrefabByName.Count} of {AllSignPrefabs.Length} found (signposts {TrailSignRules.AllPrefabs.Length}, junction " +
                         $"{JunctionSignRules.AllPrefabs.Length}, derived {TrailSignRules.DerivedPrefabs.Length}); derived kinds on: {m_DerivedOn}; " +
                         $"sign archetypes {signArchetypes} of {m_PrefabByName.Count} (one structural change per sign; the others take five)" +
                         (missing.Count > 0 ? $"; not loaded (their signs are skipped): {string.Join(", ", missing)}" : ""));
        }

        /// <summary>The sign archetype of a prefab archetype (PrefabInfo.SignArchetype): minus Static, plus Stopped, InterpolatedTransform and
        /// LivePath (SkiCarrierRules.SwapTypes, the gear idiom of PrefabLookup.FindGear). Default (invalid) on any failure: Spawn then takes
        /// the old path.</summary>
        private EntityArchetype SignArchetypeOf(EntityArchetype prefabArchetype)
        {
            try
            {
                if (m_CreateArchetype == null)
                    m_CreateArchetype = SkiCarrierSystem.NativeArchetypeOverload();
                if (m_CreateArchetype == null)
                    return default;
                using (NativeArray<ComponentType> types = prefabArchetype.GetComponentTypes(Allocator.Temp))
                {
                    var list = new List<ComponentType>(types.Length);
                    foreach (ComponentType t in types)
                        list.Add(t);
                    List<ComponentType> swapped = SkiCarrierRules.SwapTypes(list, t => t.TypeIndex, ComponentType.ReadWrite<Static>(),
                        new[] { ComponentType.ReadWrite<Stopped>(), ComponentType.ReadWrite<InterpolatedTransform>(), ComponentType.ReadWrite<LivePath>() });
                    using (var native = new NativeArray<ComponentType>(swapped.ToArray(), Allocator.Temp))
                        return (EntityArchetype)m_CreateArchetype.Invoke(EntityManager, new object[] { native });
                }
            }
            catch (Exception)
            {
                return default;
            }
        }

        private System.Reflection.MethodInfo m_CreateArchetype;
        private int m_OneOpSpawns, m_FiveOpSpawns;   // Spawn paths this load (the [cost] line, once)
        private bool m_SpawnPathLogged;

        // ---------------------------------------------------------------------------------------------------------------- plan

        /// <summary>A cheap hash of everything the plan reads. Unchanged = nothing to do.</summary>
        private ulong InputHash(IReadOnlyList<TrailSystem.Entry> trails)
        {
            ulong h = 14695981039346656037UL;
            void U(uint v)
            {
                h ^= v;
                h *= 1099511628211UL;
            }
            U((uint)m_Trails.Version);   // shapes, kinds, flags (FlagSignsOff), trails made or deleted
            U((uint)DisplayState.Scheme);
            U((uint)PlacedSignSystem.Revision);   // P14: a hand-placed sign made, moved or removed (the obstacle job keeps clear of it)
            bool names = JunctionSignSeam.NamesAvailable;
            // the looks: each trail's difficulty marker and pole (not the catalog's revision: it moves with facts the signs never read)
            for (int i = 0; i < trails.Count; i++)
            {
                int band = -1;
                float grade = 0f;
                bool known = m_Catalog.TryGetRow(trails[i].Entity, out SkiRunCatalogSystem.RunRow row);
                if (known && row.Band >= 0)
                {
                    band = row.Band;
                    grade = row.GradePct;
                }
                U((uint)TrailSignRules.DifficultyStyle(GradeScheme.European, band, grade) | ((uint)(band + 1) << 8));
                // With names on, a rename re-plans (the blade's name is part of its gantry's key; WE's text on it is frozen)
                if (names)
                    U(known && row.Name != null ? (uint)row.Name.GetHashCode() : 0u);
                // A renumber re-plans (EU blades read "12 Name"; trailheads and EU discs carry the digits); a trail moved to
                // another area too (the density cap counts per area)
                U((uint)(TrailNumberSystem.Current?.ShownNumberOf(trails[i].Entity) ?? 0));
                U((uint)trails[i].Gate.Index);
            }
            U((uint)m_DerivedOn);
            U((uint)(ParkFeatureSystem.Current?.GateRevision ?? 0));   // A park gate came, went or changed size
            if ((m_DerivedOn & DerivedKinds.Lodge) != 0)
                U((uint)LodgeRevision());   // The lodge rows
            m_Trails.LiftStations(m_Tops, m_Bottoms);
            U((uint)m_Tops.Count);
            U((uint)m_Bottoms.Count);
            foreach (float2 p in m_Tops)
                U((uint)math.hash(math.round(p)));
            foreach (float2 p in m_Bottoms)
                U((uint)math.hash(math.round(p)));
            U((uint)trails.Count);
            HashJunctionInputs(U);   // The lift census, the line chords, the names seam
            return h == 0 ? 1 : h;
        }

        /// <summary>The applied plan (ApplyPlan) against what stands: a trail whose spots changed is re-stood, a trail gone loses its signs,
        /// then the gantries and boards (RestandJunctions). The per-trail spot lists and keys come from the worker (job.ByTrail,
        /// job.TrailKeys, the scheme salt included).</summary>
        private void Restand(PlanJob job, out int changed, out int goneCount, out int queued, out int jQueued, out int jGone)
        {
            int n = m_PlanTrails.Count;
            m_ByTrail = job.ByTrail;

            foreach (Standing st in m_Standing.Values)
                st.Seen = false;
            changed = queued = 0;
            for (int i = 0; i < n && i < m_ByTrail.Length; i++)
            {
                Entity trail = m_PlanEntities[i];
                ulong key = job.TrailKeys[i];
                if (m_Standing.TryGetValue(trail, out Standing st))
                {
                    st.Seen = true;
                    if (st.Key == key)
                        continue;
                    Unstand(trail, st);
                }
                else
                {
                    st = new Standing();
                    m_Standing[trail] = st;
                    st.Seen = true;
                }
                st.Key = key;
                changed++;
                st.Closures.Clear();
                st.Seasonal.Clear();
                foreach (SignSpot s in m_ByTrail[i])
                {
                    if (s.Kind == SignKind.Closure)
                    {
                        st.Closures.Add(s);   // The live layer stands them while the trail shows closed
                        continue;
                    }
                    if (TrailSignRules.IsSeasonal(s.Kind))
                    {
                        st.Seasonal.Add(s);   // The live layer stands them while the area is in season
                        continue;
                    }
                    m_Queue.Add(new Pending { Trail = trail, Spot = s });
                    queued++;
                }
                if (m_ClosedNow.TryGetValue(trail, out bool closedNow) && closedNow)
                    queued += ShowClosures(trail, st, true);
                if (m_SeasonNow.TryGetValue(trail, out bool inSeason) && inSeason)
                    queued += ShowSeasonal(trail, st, true);
            }
            var gone = new List<Entity>();
            foreach (KeyValuePair<Entity, Standing> kv in m_Standing)
                if (!kv.Value.Seen)
                    gone.Add(kv.Key);
            foreach (Entity trail in gone)
            {
                Unstand(trail, m_Standing[trail]);
                m_Standing.Remove(trail);
            }
            goneCount = gone.Count;
            RestandJunctions(job, out jQueued, out jGone);
        }

        private static int SchemeSalt(GradeScheme s) => s == GradeScheme.European ? 0x5EED : 0;

        /// <summary>Queues a trail's standing signs for removal and drops its signs still queued.</summary>
        private void Unstand(Entity trail, Standing st)
        {
            foreach (Entity e in st.Signs)
                m_TrailheadOf.Remove(e);
            m_Deletes.AddRange(st.Signs);
            m_Deletes.AddRange(st.ClosureSigns);
            m_Deletes.AddRange(st.SeasonalSigns);
            st.Signs.Clear();
            st.At.Clear();
            st.ClosureSigns.Clear();
            st.ClosureAt.Clear();
            st.ClosedShown = false;
            st.SeasonalSigns.Clear();
            st.SeasonalAt.Clear();
            st.SeasonShown = false;
            m_Queue.RemoveAll(p => p.Trail == trail);
        }

        // ---------------------------------------------------------------------------------------------------------------- stand / remove

        /// <summary>At most MaxDeletesPerFrame removals: one batched AddComponent&lt;Deleted&gt; for the frame (one structural change, not one per sign).</summary>
        private void DrainDeletes()
        {
            int take = Math.Min(MaxDeletesPerFrame, m_Deletes.Count);
            if (take == 0)
                return;
            using (var tag = new NativeList<Entity>(take, Allocator.Temp))
            {
                for (int i = 0; i < take; i++)
                {
                    Entity e = m_Deletes[i];
                    if (EntityManager.Exists(e) && !EntityManager.HasComponent<Deleted>(e) && m_DeleteSeen.Add(e))
                        tag.Add(e);
                    StandingCount = Math.Max(0, StandingCount - 1);
                    m_BurstDeleted++;
                }
                if (tag.Length > 0)
                    EntityManager.AddComponent<Deleted>(tag.AsArray());
            }
            m_DeleteSeen.Clear();
            m_Deletes.RemoveRange(0, take);
        }

        private readonly HashSet<Entity> m_DeleteSeen = new HashSet<Entity>();

        private void DrainCreates()
        {
            if (m_Queue.Count == 0 && !JunctionBusy)
                return;
            TerrainHeightData heights = m_Terrain.GetHeightData();
            if (!heights.isCreated)
                return;   // no terrain yet: the next frame
            int take = Math.Min(MaxCreatesPerFrame, m_Queue.Count);
            DrainJunctionsAfter(take, ref heights);
            for (int i = 0; i < take; i++)
            {
                Pending p = m_Queue[i];
                if (!m_Standing.TryGetValue(p.Trail, out Standing st))
                    continue;
                List<Entity> into = p.Closure ? st.ClosureSigns : p.Seasonal ? st.SeasonalSigns : st.Signs;
                int before = into.Count;
                if (!Stand(p.Spot, ref heights, into, out float3 at))
                {
                    m_BurstSkipped++;
                    continue;
                }
                (p.Closure ? st.ClosureAt : p.Seasonal ? st.SeasonalAt : st.At).Add(at);
                if (m_StandStrip != Entity.Null)
                    m_TrailheadOf[m_StandStrip] = p.Trail;   // The Write Everywhere name (SkiSignWe.TrailheadName) reads the strip, not the header
                StandingCount += into.Count - before;
                m_BurstCreated += into.Count - before;
            }
            m_Queue.RemoveRange(0, take);
        }

        /// <summary>The frame's budget left after the base signs goes to the gantries and boards.</summary>
        private void DrainJunctionsAfter(int t7Take, ref TerrainHeightData heights)
        {
            if (JunctionBusy && MaxCreatesPerFrame - t7Take > 0)
                DrainJunctions(ref heights, MaxCreatesPerFrame - t7Take);
        }

        /// <summary>One spot's never-saved props (the file header's archetype changes, Spawn): TrailSignRules.PartsOf (a base kind one prop;
        /// an EU disc's digits, a trailhead's plate and digits, a rope set's spans and plate) into <paramref name="into"/>. False
        /// when the main prop's prefab is not loaded (nothing stands); a missing secondary prefab skips that prop only. <paramref name="at"/> =
        /// the spot's ground point (the height check).</summary>
        private bool Stand(SignSpot spot, ref TerrainHeightData heights, List<Entity> into, out float3 at)
        {
            at = new float3(spot.Pos.x, TerrainUtils.SampleHeight(ref heights, new float3(spot.Pos.x, 0f, spot.Pos.y)), spot.Pos.y);
            m_StandHeights = heights;
            m_SpotParts.Clear();
            m_StandStrip = Entity.Null;
            TrailSignRules.PartsOf(spot, m_PlanScheme, m_HeightFn, m_SpotParts, NameStripFor(spot));
            if (m_SpotParts.Count == 0 || !m_PrefabByName.TryGetValue(m_SpotParts[0].Prefab, out PrefabInfo main))
                return false;
            for (int k = 0; k < m_SpotParts.Count; k++)
            {
                SignPart p = m_SpotParts[k];
                PrefabInfo info = main;
                if (k > 0 && !m_PrefabByName.TryGetValue(p.Prefab, out info))
                {
                    m_BurstSkipped++;
                    continue;
                }
                // part 0 keeps the base seed (SeedOf: the base kinds' color pick); the others seed by their place
                ushort seed = k == 0 ? SeedOf(spot, p.Variation, p.Variations) : SeedAt(p.Pos, (int)p.Role, p.Variation, p.Variations);
                Entity made = Spawn(info, p.Pos, p.Rot, seed);
                into.Add(made);
                if (p.Role == SignPartRole.NameStrip)
                    m_StandStrip = made;
            }
            return true;
        }

        /// <summary>The spot's seed: stable for the spot; for a colored prefab the first seed whose color pick is the wanted row.</summary>
        private static ushort SeedOf(SignSpot spot, int variation, int variations)
        {
            uint h = math.hash(new int3((int)math.round(spot.Pos.x * 10f), (int)math.round(spot.Pos.y * 10f), (int)spot.Kind));
            ushort seed = (ushort)math.max(1u, h & 0xFFFFu);
            if (variation < 0 || variations <= 1)
                return seed;
            for (int k = 0; k < SeedTries; k++)
            {
                ushort s = (ushort)math.max(1u, (h + (uint)k * 40503u) & 0xFFFFu);
                if (SkiCarrierRules.GearColorIndex(s, variations) == variation)
                    return s;
            }
            return seed;
        }

        // ---------------------------------------------------------------------------------------------------------------- terrain

        /// <summary>Signs off the terrain by more than HeightDriftM (a terrain edit under them): their trails stand again at the next check.</summary>
        private void CheckHeights()
        {
            TerrainHeightData heights = m_Terrain.GetHeightData();
            if (!heights.isCreated)
                return;
            int junctions = CheckJunctionHeights(ref heights), moved = 0;
            foreach (Standing st in m_Standing.Values)
            {
                if (Drifted(st.At, ref heights) || Drifted(st.ClosureAt, ref heights) || Drifted(st.SeasonalAt, ref heights))
                {
                    st.Key = 0;   // re-stood by the next re-plan
                    moved++;
                }
            }
            if (moved == 0 && junctions == 0)
                return;
            m_Settle.Planned = 0;   // plan again (after the settle checks)
            Mod.Log.Info($"TrailSigns [terrain]: {moved} trail(s) with a sign off the ground, {junctions} gantr(ies) or board(s) off the ground, " +
                         "standing them again");
        }

        private static bool Drifted(List<float3> points, ref TerrainHeightData heights)
        {
            foreach (float3 at in points)
                if (math.abs(TerrainUtils.SampleHeight(ref heights, at) - at.y) > HeightDriftM)
                    return true;
            return false;
        }

        private void EndBurst()
        {
            m_BurstOn = false;
            // Once per load, on the first burst that stood a prop: which spawn path ran (proof in the field that the one-op path is used)
            string path = "";
            if (!m_SpawnPathLogged && m_OneOpSpawns + m_FiveOpSpawns > 0)
            {
                m_SpawnPathLogged = true;
                path = $"; spawn path this load so far: {m_OneOpSpawns} prop(s) in one structural change, {m_FiveOpSpawns} in five";
            }
            Mod.Log.Info($"TrailSigns [cost]: {m_BurstCreated} stood, {m_BurstDeleted} removed, {m_BurstSkipped} skipped (prefab not loaded) over " +
                         $"{m_BurstFrames} frame(s): {SkiFrameCost.TicksMs(m_BurstTicks):F2} ms total, {SkiFrameCost.TicksMs(m_BurstMaxTicks):F2} ms in the worst frame; " +
                         $"{StandingCount} standing ({GantryCount} gantr(ies), {BoardCount} board(s))" + path);
            m_BurstCreated = m_BurstDeleted = m_BurstSkipped = m_BurstFrames = 0;
            m_BurstTicks = m_BurstMaxTicks = 0;
        }
    }
}
