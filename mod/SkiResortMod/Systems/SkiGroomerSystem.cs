// One snow groomer per bound cat track, driving back and forth along the track's centerline while the track is open, in the dark while
// their area does not run its lifts (GroomerRules.WorkNow). A prop, not a vehicle: no pathfinding or traffic; no effect on snow, rating or upkeep.
// The trip is a pure function of the render clock (GroomerRules); the path is the run's outline or a trail's spine (GroomerCenterline).
// Poses are computed on the main thread; one Burst job on Dependency writes them (Transform + CullingInfo).
// No search tree (not clickable, no bulldoze, no overlap) and never saved: the system respawns the machines from the catalog after a load.
// Logs: ARMED, [prefab] (or one WARN and off) and [cost] once per load; [no path] once per track and outline; [state] per pass that changed
// anything; [lights] and [work] at dusk and dawn; a one-shot "!!!" catch. The Editor never arms it.
// The snowcats of the grooming sheds: SkiGroomerSystem.Shed.cs. Engine notes: EngineNotes/SkiGroomerSystem.md

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Effects;
using Game.Objects;
using Game.Prefabs;
using Game.Rendering;
using Game.Routes;
using Game.Simulation;
using SkiResortMod.Settings;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiGroomerSystem : GameSystemBase
    {
        /// <summary>The [cost] window: passes that wrote a pose (about 10 s at 60 fps).</summary>
        private const int CostPasses = 600;

        /// <summary>Light passes after a day/night flip, the same settle as SkiNightLightSystem: 8 x 2048 sim frames outlast EffectFlagSystem's 15000-tick stagger.</summary>
        private const int LightSettlePasses = 8;
        private const double LightPassS = 2048.0 / 60.0;

        /// <summary>One bound cat track. Prop is its one slot: a track can never hold two groomers.</summary>
        private sealed class Track
        {
            public Entity Run;
            public Entity Gate;          // its ski area's sign
            public string Name;
            public int Kind;
            public float BottomM, TopM;
            public float2[] Outline;     // the catalog's array: the same object until the outline moves
            public bool IsTrail;         // Drives the spine below, not the outline
            public float2[] Spine;
            public float[] Widths;
            public int SpineKey;
            public bool PathOwed;
            public GroomerPath BasePath;     // from the outline or the spine
            public GroomerPath Path;         // BasePath led clear of what stands there
            public bool Cleared;             // Path is tonight's
            public uint Seed;
            public double PhaseS;
            public int PivotSign;
            public RunSnowState Season;
            public bool SeasonOpen;
            public double NextSeasonS;
            public Entity Prop;
            public GroomerGround Ground;
            public double LastWriteS;
            public int SinceWrite;
            public float3 LastPosition;
            public bool WriteNow;        // a new path: write this pass even with the clock paused
            public bool Seen;
        }

        private struct PoseWrite
        {
            public Entity Prop;
            public float3 Position;
            public quaternion Rotation;
        }

        /// <summary>Writes the poses as a job on Dependency, because a main-thread write of Transform would wait for every vehicle job in the city.
        /// The bounds go straight into CullingInfo. The Updated tag that vanilla would use is a structural change per groomer per frame.
        /// The only reader of a moving object's bounds is the culling that follows (EngineNotes/SkiGroomerSystem.md, "Culling").</summary>
        [BurstCompile]
        private struct WritePosesJob : IJob
        {
            [ReadOnly] public NativeArray<PoseWrite> Writes;
            [ReadOnly] public EntityStorageInfoLookup Storage;
            [ReadOnly] public ComponentLookup<Deleted> Deleted;
            public ComponentLookup<Transform> Transforms;
            public ComponentLookup<CullingInfo> Culling;
            public Bounds3 LocalBounds;
            /// <summary>[0] = 1 when the job ran as managed code (MarkManaged is [BurstDiscard]: a Burst-compiled job leaves it 0).</summary>
            public NativeArray<int> ManagedProbe;

            [BurstDiscard]
            private static void MarkManaged(NativeArray<int> probe)
            {
                probe[0] = 1;
            }

            public void Execute()
            {
                MarkManaged(ManagedProbe);
                for (int i = 0; i < Writes.Length; i++)
                {
                    PoseWrite w = Writes[i];
                    if (!Storage.Exists(w.Prop) || Deleted.HasComponent(w.Prop) || !Transforms.HasComponent(w.Prop) || !Culling.TryGetComponent(w.Prop, out CullingInfo culling))
                        continue;
                    Transforms[w.Prop] = new Transform(w.Position, w.Rotation);
                    culling.m_Bounds = ObjectUtils.CalculateBounds(w.Position, w.Rotation, LocalBounds);
                    Culling[w.Prop] = culling;
                }
            }
        }

        private RenderingSystem m_Rendering;
        private TerrainSystem m_Terrain;
        private CameraUpdateSystem m_Camera;
        private PrefabSystem m_PrefabSystem;
        private SkiRunCatalogSystem m_Catalog;
        private SkiSnowInjectionSystem m_Injection;
        private EffectFlagSystem m_EffectFlags;
        private SkiDarkSignalSystem m_Dark;
        private TrailSystem m_Trails;
        private SkiOperationsSystem m_Operations;
        private EntityQuery m_PrefabQuery;

        private ComponentLookup<Transform> m_TransformLookup;
        private ComponentLookup<CullingInfo> m_CullingLookup;
        private ComponentLookup<Deleted> m_DeletedLookup;
        private EntityStorageInfoLookup m_StorageLookup;
        private NativeList<PoseWrite> m_Writes;
        private NativeArray<int> m_ManagedProbe;
        private JobHandle m_JobHandle;
        private bool m_JobScheduled;
        private bool m_Allocated;

        private readonly List<Track> m_Tracks = new List<Track>();
        private readonly Dictionary<Entity, Track> m_TrackByRun = new Dictionary<Entity, Track>();
        private readonly float[] m_Heights = new float[GroomerRules.FootprintSamples];

        private bool m_Armed;
        private bool m_Disabled;
        private bool m_OptionOn;
        private bool m_PrefabResolved;
        private Entity m_Prefab;
        private EntityArchetype m_Archetype;
        private EntityArchetype m_LiveArchetype;   // PrefabLookup.LivePropArchetype of m_Archetype (default: five structural changes)
        private Bounds3 m_LocalBounds;
        private float m_ForwardYawRad;
        private long m_SyncedRebuilds;
        private int m_SyncedOperations;
        private bool m_AnyPathOwed;
        private int m_Groomers;
        private double m_LastTimeS;
        private bool m_CapLogged;
        private bool m_HaveNight;
        private bool m_LastNight;
        private int m_LightPasses;
        private double m_NextLightS;
        private double m_NextSpawnRealS;
        private double m_NextDawnRealS;
        private readonly Dictionary<Entity, bool> m_WorkOf = new Dictionary<Entity, bool>();     // this pass: the area's work window
        private readonly Dictionary<Entity, bool> m_LastWorkOf = new Dictionary<Entity, bool>(); // the last logged one
        private int m_WaveSpawned, m_WaveRemoved;   // staggered changes since the wave began, logged once when it ends
        private readonly List<GroomerCenterline.LiftPiece> m_LiftPieces = new List<GroomerCenterline.LiftPiece>();
        private uint m_LiftKey;
        private int m_PathsDodged;   // trail paths moved off a lift line this load (the cost line)
        private double m_WaveStartRealS;

        // [cost] window and path counters, per load
        private readonly float[] m_CostRing = new float[CostPasses];
        private readonly List<float> m_CostScratch = new List<float>(CostPasses);
        private int m_CostCount;
        private bool m_CostLogged;
        private long m_PosesWritten;
        private int m_PathBuilds;
        private float m_PathSlowestMs;
        private int m_BurstProbe;   // 0 = not probed this load, 1 = in flight, 2 = runs Burst, 3 = managed fallback

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Rendering = World.GetOrCreateSystemManaged<RenderingSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Camera = World.GetOrCreateSystemManaged<CameraUpdateSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiRunCatalogSystem>();
            m_Injection = World.GetOrCreateSystemManaged<SkiSnowInjectionSystem>();
            m_EffectFlags = World.GetOrCreateSystemManaged<EffectFlagSystem>();
            m_Dark = World.GetOrCreateSystemManaged<SkiDarkSignalSystem>();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Operations = World.GetOrCreateSystemManaged<SkiOperationsSystem>();
            CreateSheds();
            CreateThings();
            m_PrefabQuery = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<ObjectData>());
            m_TransformLookup = GetComponentLookup<Transform>(isReadOnly: false);
            m_CullingLookup = GetComponentLookup<CullingInfo>(isReadOnly: false);
            m_DeletedLookup = GetComponentLookup<Deleted>(isReadOnly: true);
            m_StorageLookup = GetEntityStorageInfoLookup();
            m_Writes = new NativeList<PoseWrite>(16, Allocator.Persistent);
            m_ManagedProbe = new NativeArray<int>(1, Allocator.Persistent);
            m_Allocated = true;
        }

        protected override void OnDestroy()
        {
            try
            {
                m_JobHandle.Complete();
                m_JobScheduled = false;
                if (m_Allocated)
                {
                    m_Allocated = false;
                    m_Writes.Dispose();
                    m_ManagedProbe.Dispose();
                }
            }
            catch (Exception)
            {
                // teardown never throws
            }
            base.OnDestroy();
        }

        /// <summary>Never throws: GameSystemBase.cs:85-96 disables a system whose OnGamePreload throws. ClearSystem destroys every PrefabRef entity on a
        /// load (LivePath does not exempt one), so forgetting the props here leaves nothing behind.</summary>
        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            m_Armed = false;
            try
            {
                CompleteJob();
            }
            catch (Exception)
            {
                // the next load re-arms
            }
            m_Tracks.Clear();
            m_TrackByRun.Clear();
            m_Groomers = 0;
            ForgetSheds();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            CompleteJob();
            m_Armed = mode == GameMode.Game;
            m_Disabled = false;
            m_Tracks.Clear();
            m_TrackByRun.Clear();
            m_Groomers = 0;
            ForgetSheds();
            m_OptionOn = Mod.Settings?.Groomers ?? SkiResortSettings.DefaultGroomers;
            m_PrefabResolved = false;
            m_Prefab = Entity.Null;
            m_SyncedRebuilds = -1L;
            m_AnyPathOwed = false;
            m_LastTimeS = -1.0;
            m_CapLogged = false;
            m_HaveNight = false;
            m_LightPasses = 0;
            m_NextSpawnRealS = 0.0;
            m_NextDawnRealS = 0.0;
            m_LastWorkOf.Clear();
            m_WaveSpawned = 0;
            m_WaveRemoved = 0;
            m_CostCount = 0;
            m_CostLogged = false;
            m_PosesWritten = 0L;
            m_PathBuilds = 0;
            m_PathSlowestMs = 0f;
            m_LiftPieces.Clear();
            m_LiftKey = 0u;
            m_PathsDodged = 0;
            m_BurstProbe = 0;
            if (m_Armed)
            {
                SkiLog.Armed("Groomers", "Groomers: ARMED, one snow groomer per bound cat track, dusk to dawn, while its snow share is open " +
                             $"(leaves below {GroomerRules.CloseBelowShare:0.##}, returns at {GroomerRules.OpenAtShare:0.###}; spawns and dawn removals " +
                             $"{GroomerRules.SpawnGapS:0.##} s apart, nearest first; short tracks rest to {GroomerRules.MinOneWayS:0} s one way) " +
                             $"(option {(m_OptionOn ? "on" : "off")}; {GroomerRules.SpeedMps:0.##} m/s on the render clock, stop {GroomerRules.StopS:0.#} s, " +
                             $"half turn {GroomerRules.PivotS:0.#} s, footprint {GroomerRules.FootprintLengthM:0.#} x {GroomerRules.FootprintWidthM:0.#} m, " +
                             $"cap {GroomerRules.MaxGroomers}; the saver skips the props, they respawn from the catalog after a load)");
            }
        }

        /// <summary>The chairs' clock: frozen on pause (RenderingSystem.cs:187-190), smooth at any speed (:193-222).</summary>
        private double TimeS()
        {
            return ((double)m_Rendering.frameIndex + m_Rendering.frameTime) / 60.0;
        }

        private void CompleteJob()
        {
            if (!m_JobScheduled)
                return;
            m_JobScheduled = false;
            m_JobHandle.Complete();
            if (m_BurstProbe == 1)
            {
                m_BurstProbe = m_ManagedProbe[0] != 0 ? 3 : 2;
                if (m_BurstProbe == 3)
                    Mod.Log.Warn("Groomers: the pose job runs WITHOUT Burst (managed fallback: the mod's Burst library is missing or did not compile the job); correct, but slower");
            }
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiGroomerSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            CompleteJob();
            if (!m_Armed || m_Disabled)
                return;
            try
            {
                Pass();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                Mod.Log.Error($"!!! Groomers: {e.GetType().Name}: {e.Message}; disabled until the next load\n{e}");
                try
                {
                    RemoveAllProps();
                }
                catch (Exception)
                {
                    // the load clears them
                }
            }
        }

        private void Pass()
        {
            long start = Stopwatch.GetTimestamp();
            bool on = Mod.Settings?.Groomers ?? SkiResortSettings.DefaultGroomers;
            if (on != m_OptionOn)
            {
                m_OptionOn = on;
                Mod.Log.Info($"Groomers [option]: {(on ? "on" : "off")}; {m_Groomers} on the tracks now");
            }
            if (!on)
            {
                if (m_Groomers > 0 || m_Cats.Exists(c => c.Prop != Entity.Null))
                    RemoveAllProps();
                return;
            }
            if (!m_PrefabResolved)
                ResolvePrefab();
            if (m_Prefab == Entity.Null)
                return;

            double timeS = TimeS();
            ThingsPass();
            ShedPass(timeS);
            if (m_Catalog.Rebuilds != m_SyncedRebuilds || m_Operations.Revision != m_SyncedOperations)
                SyncWithCatalog();
            DropDeadTracks();
            BuildOnePath();
            PollSeason(timeS);
            Reconcile(timeS);
            RefreshLights(timeS);
            MoveProps(timeS, start);
            m_LastTimeS = timeS;
        }

        /// <summary>A machine's Night-gated effects are evaluated at spawn and on EffectsUpdated, nothing else (EffectControlSystem.cs:1087-1097).
        /// Without this, one spawned by day stays dark all night. The tag is structural, so it runs here before the job, and only for the passes
        /// After a flip. The flip is SkiDarkSignalSystem.LightsOn, which moves our light effects' conditions to the dark signal.</summary>
        private void RefreshLights(double timeS)
        {
            bool night = m_Dark.Known ? m_Dark.LightsOn : m_EffectFlags.GetData().m_IsNightTime;
            if (!m_HaveNight || night != m_LastNight)
            {
                if (m_HaveNight)
                    Mod.Log.Info($"Groomers [lights]: {(night ? "night" : "day")}; refreshing {m_Groomers} machine(s)");
                m_HaveNight = true;
                m_LastNight = night;
                m_LightPasses = LightSettlePasses;
                m_NextLightS = timeS;
            }
            if (m_LightPasses <= 0 || timeS < m_NextLightS)
                return;
            m_LightPasses--;
            m_NextLightS = timeS + LightPassS;
            m_Stamp.Clear();
            for (int i = 0; i < m_Tracks.Count; i++)
                m_Stamp.Add(m_Tracks[i].Prop);
            foreach (Cat c in m_Cats)
                m_Stamp.Add(c.Prop);
            StampLights();
        }

        private readonly List<Entity> m_Stamp = new List<Entity>();

        /// <summary>EffectsUpdated on every prop of m_Stamp that stands, in one structural change.</summary>
        private void StampLights()
        {
            using (var props = new NativeList<Entity>(m_Stamp.Count, Allocator.Temp))
            {
                foreach (Entity e in m_Stamp)
                    if (e != Entity.Null && EntityManager.Exists(e))
                        props.Add(e);
                if (props.Length > 0)
                    EntityManager.AddComponent<EffectsUpdated>(props.AsArray());   // perf-sync-ok: one batched call, 8 passes after a day/night flip
            }
        }

        // ---- the prefab ---------------------------------------------------------------------------------------------------------------

        private void ResolvePrefab()
        {
            m_PrefabResolved = true;
            bool standIn = false;
            Entity prefab = FindPrefab(GroomerRules.PrefabName);
            if (prefab == Entity.Null)
            {
                standIn = true;
                prefab = FindPrefab(GroomerRules.StandInPrefabName);
            }
            if (prefab == Entity.Null)
            {
                Mod.Log.Warn($"Groomers: OFF for this load, neither {GroomerRules.PrefabName} nor the stand-in {GroomerRules.StandInPrefabName} is loaded");
                return;
            }
            ObjectData data = EntityManager.GetComponentData<ObjectData>(prefab);
            ObjectGeometryData geometry = EntityManager.GetComponentData<ObjectGeometryData>(prefab);
            m_Archetype = data.m_Archetype;
            m_LiveArchetype = PrefabLookup.LivePropArchetype(EntityManager, m_Archetype);
            m_LocalBounds = ObjectUtils.GetBounds(geometry);
            m_ForwardYawRad = math.radians(standIn ? GroomerRules.StandInForwardYawDeg : GroomerRules.LocalForwardYawDeg);
            m_Prefab = prefab;
            ResolveLamp();
            Mod.Log.Info($"Groomers [prefab]: {(standIn ? $"stand-in {GroomerRules.StandInPrefabName} ({GroomerRules.PrefabName} is not loaded)" : GroomerRules.PrefabName)}, " +
                         $"mesh {math.length(m_LocalBounds.max - m_LocalBounds.min):0.#} m across");
        }

        private Entity FindPrefab(string name)
        {
            if (m_PrefabSystem.TryGetPrefab(new PrefabID("StaticObjectPrefab", name), out PrefabBase prefabBase) &&
                m_PrefabSystem.TryGetEntity(prefabBase, out Entity direct) && Usable(direct))
            {
                return direct;
            }
            using (NativeArray<Entity> entities = m_PrefabQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < entities.Length; i++)
                {
                    if (m_PrefabSystem.GetPrefabName(entities[i]) == name && Usable(entities[i]))
                        return entities[i];
                }
            }
            return Entity.Null;
        }

        private bool Usable(Entity prefab)
        {
            return EntityManager.HasComponent<ObjectGeometryData>(prefab) &&
                   EntityManager.HasComponent<ObjectData>(prefab) &&
                   EntityManager.GetComponentData<ObjectData>(prefab).m_Archetype.Valid;
        }

        // ---- the tracks ---------------------------------------------------------------------------------------------------------------

        /// <summary>Runs at the catalog's cadence, not per frame. A track the catalog no longer lists (gone, or unbound) loses its groomer.
        /// A new array reference means the outline moved.</summary>
        private void SyncWithCatalog()
        {
            m_SyncedRebuilds = m_Catalog.Rebuilds;
            m_SyncedOperations = m_Operations.Revision;
            for (int i = 0; i < m_Tracks.Count; i++)
                m_Tracks[i].Seen = false;
            int rows = m_Catalog.RowCount;
            for (int r = 0; r < rows; r++)
            {
                SkiRunCatalogSystem.RunRow row = m_Catalog.GetRow(r);
                TrailShape spine = null;
                if (!row.Bound || (row.IsTrail ? !GroomedTrail(row.Entity, out spine) : GroomerRules.SourceFor(row.Kind) == null))
                    continue;
                if (!m_TrackByRun.TryGetValue(row.Entity, out Track track))
                {
                    track = new Track { Run = row.Entity, Kind = row.Kind };
                    m_Tracks.Add(track);
                    m_TrackByRun.Add(row.Entity, track);
                }
                track.Seen = true;
                track.Gate = row.Gate;
                track.Name = row.Name;
                track.BottomM = row.NodeBottomM;
                track.TopM = row.NodeTopM;
                if (spine != null)
                {
                    int key = SpineKey(spine);
                    if (!track.IsTrail || key != track.SpineKey)
                    {
                        track.IsTrail = true;
                        track.Spine = spine.Pos;
                        track.Widths = spine.Width;
                        track.SpineKey = key;
                        track.Outline = row.OutlineXZ;
                        track.PathOwed = true;
                        m_AnyPathOwed = true;
                    }
                }
                else if (!ReferenceEquals(track.Outline, row.OutlineXZ))
                {
                    track.Outline = row.OutlineXZ;
                    track.PathOwed = true;
                    m_AnyPathOwed = true;
                }
            }
            int removed = 0;
            for (int i = m_Tracks.Count - 1; i >= 0; i--)
            {
                if (!m_Tracks[i].Seen && DropTrack(i))
                    removed++;
            }
            if (removed > 0)
                LogState($"removed {removed} with their tracks");
        }

        /// <summary>A trail gets a groomer when it is groomed (a groomed piste or a cat track) on a plan that grooms at all (not
        /// "never", TrailSnowRules.GroomIntervalDays) and no snowcat of a grooming shed drives there (SkiOperationsSystem.GetsMachine: true for
        /// cat tracks and during an older city's free season; tonight's drives: m_DrivenTonight). The spine comes with it.</summary>
        private bool GroomedTrail(Entity trail, out TrailShape spine)
        {
            spine = null;
            if (!m_Trails.IsLiveTrail(trail))
                return false;
            SkiTrail t = EntityManager.GetComponentData<SkiTrail>(trail);
            RunFeatures features = TrailRules.FeaturesOf(t.m_Kind, t.m_Flags);
            if (!features.Groomed || TrailSnowRules.GroomIntervalDays(TrailSnowRules.PlanOf(t.m_Flags)) <= 0 ||
                !(m_Operations.GetsMachine(trail, features.IsCatTrack) || m_AppearTonight.Contains(trail)) ||
                (features.IsCatTrack && m_DrivenTonight.Contains(trail)))
                return false;
            spine = m_Trails.ShapeOf(trail);
            return spine.Count >= 2;
        }

        private static int SpineKey(TrailShape s)
        {
            unchecked
            {
                int h = s.Count;
                for (int i = 0; i < s.Count; i++)
                    h = h * 31 + s.Pos[i].GetHashCode() * 7 + s.Width[i].GetHashCode();
                return h;
            }
        }

        /// <summary>Every delete route (bulldoze, hub trash, delete mode, delete-all) ends in a Deleted tag on the run or in its absence.
        /// This system sees it on the same frame, without waiting for the catalog. EntityManager.Exists and HasComponent read the archetype,
        /// so they wait for no job.</summary>
        private void DropDeadTracks()
        {
            int removed = 0;
            for (int i = m_Tracks.Count - 1; i >= 0; i--)
            {
                Track track = m_Tracks[i];
                if (!EntityManager.Exists(track.Run) || EntityManager.HasComponent<Deleted>(track.Run))
                {
                    if (DropTrack(i))
                        removed++;
                    continue;
                }
                if (track.Prop != Entity.Null && !EntityManager.Exists(track.Prop))
                {
                    Mod.Log.Warn($"Groomers: the prop of \"{track.Name}\" vanished without this system removing it; respawning");
                    track.Prop = Entity.Null;
                    track.Ground = default;
                    m_Groomers--;
                }
            }
            if (removed > 0)
                LogState($"removed {removed} with their tracks");
        }

        /// <summary>True when the track had a groomer.</summary>
        private bool DropTrack(int index)
        {
            Track track = m_Tracks[index];
            bool hadProp = track.Prop != Entity.Null;
            RemoveProp(track);
            m_TrackByRun.Remove(track.Run);
            m_Tracks.RemoveAt(index);
            return hadProp;
        }

        /// <summary>LiftCensusSystem built (main thread, no ECS read): the lift line edges as pieces the trail groomers keep off
        /// (GroomerCenterline.AvoidLines: else the snowcat drives under the chairs). A changed set re-owes every trail path, built one per
        /// frame as ever. Cat tracks keep their outline path (a cat track under a lift is the player's own layout).</summary>
        internal void OnCensusBuilt(List<LiftCensus.Edge> edges)
        {
            if (edges == null)
                return;
            uint key = 2166136261u;
            m_LiftPieces.Clear();
            for (int i = 0; i < edges.Count; i++)
            {
                LiftCensus.Edge e = edges[i];
                if (e.Type == LiftCensus.NoType || e.Type >= SkiCatalog.Lifts.Count)
                    continue;
                float half = LiftTreeCorridor.EnvelopeHalfM(SkiCatalog.Lifts[e.Type]);
                m_LiftPieces.Add(new GroomerCenterline.LiftPiece(e.StartPos.xz, e.EndPos.xz, half));
                key = (key ^ math.hash(new float4(e.StartPos.xz, e.EndPos.xz))) * 16777619u;
                key = (key ^ e.Type) * 16777619u;
            }
            if (key == m_LiftKey)
                return;
            m_LiftKey = key;
            for (int i = 0; i < m_Tracks.Count; i++)
            {
                if (!m_Tracks[i].IsTrail)
                    continue;
                m_Tracks[i].PathOwed = true;
                m_AnyPathOwed = true;
            }
        }

        /// <summary>At most one path per frame: a build is rare but not free (EngineNotes/GroomerCenterline.md, "Cost"), and a load can owe many.</summary>
        private void BuildOnePath()
        {
            if (!m_AnyPathOwed)
                return;
            m_AnyPathOwed = false;
            for (int i = 0; i < m_Tracks.Count; i++)
            {
                Track track = m_Tracks[i];
                if (!track.PathOwed)
                    continue;
                long t0 = Stopwatch.GetTimestamp();
                GroomerPath path = track.IsTrail
                    ? GroomerCenterline.FromSpine(track.Spine, track.Widths, out GroomerPathFail fail)
                    : GroomerRules.SourceFor(track.Kind).Build(track.Outline, out fail);
                if (track.IsTrail && path != null && m_LiftPieces.Count > 0)
                {
                    path = GroomerCenterline.AvoidLines(path, m_LiftPieces, out int dodged);
                    if (dodged > 0)
                        m_PathsDodged++;
                }
                float ms = (float)SkiFrameCost.Ms(t0);
                m_PathBuilds++;
                m_PathSlowestMs = math.max(m_PathSlowestMs, ms);
                track.PathOwed = false;
                track.Path = track.BasePath = path;
                track.Cleared = false;
                track.Ground = default;
                track.WriteNow = true;
                if (path != null)
                {
                    float2[] anchor = track.IsTrail ? track.Spine : track.Outline;
                    uint seed = anchor != null && anchor.Length > 0 ? math.hash(anchor[0]) : 0u;
                    track.Seed = seed;
                    track.PhaseS = GroomerRules.PhaseFor(seed, GroomerRules.PeriodSeconds(path.LengthM));
                    track.PivotSign = GroomerRules.PivotSignFor(seed);
                }
                else
                {
                    Mod.Log.Info(track.IsTrail
                        ? $"Groomers [no path]: trail \"{track.Name}\" ({track.Spine?.Length ?? 0} spine points): {fail}; no groomer on it until its spine changes"
                        : $"Groomers [no path]: cat track \"{track.Name}\" ({track.Outline?.Length ?? 0} outline nodes): {fail}; no groomer on it until its outline changes");
                }
                for (int k = i + 1; k < m_Tracks.Count; k++)
                {
                    if (m_Tracks[k].PathOwed)
                    {
                        m_AnyPathOwed = true;
                        break;
                    }
                }
                return;
            }
        }

        private void PollSeason(double timeS)
        {
            for (int i = 0; i < m_Tracks.Count; i++)
            {
                Track track = m_Tracks[i];
                if (timeS < track.NextSeasonS)
                    continue;
                track.NextSeasonS = timeS + GroomerRules.SeasonPollS;
                RunSnow snow = m_Injection.GetRunSnow(track.Run, (RunKind)track.Kind, track.BottomM, track.TopM);
                track.SeasonOpen = GroomerRules.SeasonStep(ref track.Season, snow.Share);
            }
        }

        // ---- spawn and remove (the only structural changes, all before the job) -------------------------------------------------------

        /// <summary>The work window of one area, once per pass: dark AND the area not in its lift hours (parked ParkLeadHours before the first
        /// chair, out SweepLagHours after the last) AND none of its patrol sweep still out AND its
        /// season not over (GroomsTonight). One log line when it changes.</summary>
        private bool WorkAt(Entity gate, bool ready)
        {
            if (m_WorkOf.TryGetValue(gate, out bool work))
                return work;
            work = ready && m_Operations.GroomsTonight(gate) &&
                   GroomerRules.WorkNow(m_Dark.DarkNow, m_Dark.LiftHoursNow(gate, GroomerRules.ParkLeadHours, GroomerRules.SweepLagHours), m_Dark.SweepOutAt(gate));
            m_WorkOf[gate] = work;
            bool had = m_LastWorkOf.TryGetValue(gate, out bool last);
            if (ready && (!had || work != last))
            {
                if (had)
                    Mod.Log.Info($"Groomers [work]: ski area {SkiLog.Ent(gate)}: {(work ? "dark, the lifts closed and the sweep done, machines come out" : "light, lift hours, a sweep out or the season over, machines go home")} " +
                                 $"({m_Groomers} on the tracks; signal {(m_Dark.Known ? m_Dark.Source.ToString() : "failed, clock")})");
                m_LastWorkOf[gate] = work;
            }
            return work;
        }

        /// <summary>A machine at work whose way is not made clear yet, null when there is none.</summary>
        private Track ToClear()
        {
            for (int i = 0; i < m_Tracks.Count; i++)
            {
                Track t = m_Tracks[i];
                if (t.Prop != Entity.Null && !t.Cleared && m_WorkOf.TryGetValue(t.Gate, out bool work) && work)
                    return t;
            }
            return null;
        }

        /// <summary>The work window. Removals that are not the window's (option, season, path) happen at once. A spawn and a dawn
        /// removal each wait SpawnGapS of real time since the last one, so the structural changes spread over frames. The spawn goes to the
        /// waiting track nearest the camera, the dawn removal to the farthest machine that may leave (DawnLeaveNow).</summary>
        private void Reconcile(double timeS)
        {
            bool ready = m_Dark.Ready;
            m_WorkOf.Clear();
            double realS = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
            bool haveCamera = m_Camera != null && m_Camera.TryGetViewer(out _);
            float2 camera = haveCamera ? m_Camera.position.xz : float2.zero;
            int removed = 0;
            Track nearest = null, farthest = null;
            float nearestD = float.MaxValue, farthestD = -1f;
            for (int i = 0; i < m_Tracks.Count; i++)
            {
                Track track = m_Tracks[i];
                bool baseWanted = GroomerRules.Wanted(m_OptionOn, true, track.SeasonOpen, track.Path != null);
                bool work = WorkAt(track.Gate, ready);
                switch (GroomerRules.DecideWork(baseWanted, track.Prop != Entity.Null, ready, work, m_Groomers))
                {
                    case GroomerWork.Remove:
                        RemoveProp(track);
                        removed++;
                        break;
                    case GroomerWork.Spawn:
                    {
                        float d = haveCamera ? math.distance(camera, track.Path.At(0.5 * track.Path.LengthM)) : 0f;
                        if (d < nearestD)
                        {
                            nearestD = d;
                            nearest = track;
                        }
                        break;
                    }
                    case GroomerWork.Dawn:
                    {
                        if (!GroomerRules.DawnLeaveNow(timeS + track.PhaseS, track.Path.LengthM))
                            break;
                        float d = haveCamera ? math.distance(camera, track.LastPosition.xz) : 0f;
                        if (d > farthestD)
                        {
                            farthestD = d;
                            farthest = track;
                        }
                        break;
                    }
                    default:
                        if (baseWanted && work && track.Prop == Entity.Null && m_Groomers >= GroomerRules.MaxGroomers && !m_CapLogged)
                        {
                            m_CapLogged = true;
                            Mod.Log.Info($"Groomers: the cap of {GroomerRules.MaxGroomers} is reached; further cat tracks stay without one");
                        }
                        break;
                }
            }
            if (removed > 0)
                LogState($"removed {removed} at once");
            // The staggered wave: one [state] line when it ends, not one per machine
            if ((nearest != null || farthest != null) && m_WaveSpawned == 0 && m_WaveRemoved == 0)
                m_WaveStartRealS = realS;
            // its way is made clear before it comes out; a machine that got a new path at work, too
            Track clear = m_Clearing != null && m_Tracks.Contains(m_Clearing) ? m_Clearing : ToClear() ?? nearest;
            if (clear != null)
                ClearTrack(clear, timeS);
            if (nearest != null && nearest.Cleared && realS >= m_NextSpawnRealS && Spawn(nearest, timeS))
            {
                m_WaveSpawned++;
                m_NextSpawnRealS = realS + GroomerRules.SpawnGapS;
            }
            if (farthest != null && realS >= m_NextDawnRealS)
            {
                RemoveProp(farthest);
                m_WaveRemoved++;
                m_NextDawnRealS = realS + GroomerRules.SpawnGapS;
            }
            if (nearest == null && farthest == null && (m_WaveSpawned > 0 || m_WaveRemoved > 0))
            {
                LogState(string.Format(CultureInfo.InvariantCulture, "{0} spawned, {1} sent home, staggered over {2:0.0} s",
                                       m_WaveSpawned, m_WaveRemoved, realS - m_WaveStartRealS));
                m_WaveSpawned = 0;
                m_WaveRemoved = 0;
            }
        }

        private bool Spawn(Track track, double timeS)
        {
            TerrainHeightData heights = m_Terrain.GetHeightData();
            if (!heights.isCreated)
                return false;
            track.Ground = default;
            if (!TryPose(track, timeS, 0.0, ref heights, out float3 position, out quaternion rotation))
                return false;
            var transform = new Transform(position, rotation);
            // The archetype is the prefab's, with these changes:
            // - Created and Updated come with it and give the first culling pass.
            // - Minus Static.
            // - Plus Stopped (the culling query takes Moving or Stopped, PreCullingSystem.cs:2859-2896).
            // - Plus InterpolatedTransform (the per-frame copy to the render, ObjectInterpolateSystem.cs:248-263).
            // - Plus LivePath (the saver's skip, SerializerSystem.cs:171-209).
            // One structural change with the live archetype made at the prefab's resolution (five would each wait for the jobs
            // scheduled since the last one).
            track.Prop = PrefabLookup.SpawnLiveProp(EntityManager, m_Prefab, m_LiveArchetype, m_Archetype, transform,
                (ushort)math.max(1u, math.hash(new int2(track.Run.Index, track.Run.Version)) & 0xFFFFu));
            track.LastWriteS = timeS;
            track.LastPosition = position;
            track.SinceWrite = 0;
            track.WriteNow = false;
            m_Groomers++;
            return true;
        }

        private void RemoveProp(Track track)
        {
            if (track.Prop == Entity.Null)
                return;
            if (EntityManager.Exists(track.Prop) && !EntityManager.HasComponent<Deleted>(track.Prop))
                EntityManager.AddComponent<Deleted>(track.Prop);
            track.Prop = Entity.Null;
            track.Ground = default;
            m_Groomers--;
        }

        private void RemoveAllProps()
        {
            int removed = m_Groomers;
            for (int i = 0; i < m_Tracks.Count; i++)
                RemoveProp(m_Tracks[i]);
            RemoveAllCats();
            LogState($"removed {removed}");
        }

        private void LogState(string what)
        {
            int noPath = 0, closed = 0;
            for (int i = 0; i < m_Tracks.Count; i++)
            {
                if (m_Tracks[i].Path == null && !m_Tracks[i].PathOwed)
                    noPath++;
                else if (!m_Tracks[i].SeasonOpen)
                    closed++;
            }
            SkiLog.OnChange("Groomers [state]", $"Groomers [state]: {what}; {m_Groomers} running on {m_Tracks.Count} bound cat track(s), {closed} closed, {noPath} without a path");
        }

        // ---- the move -----------------------------------------------------------------------------------------------------------------

        private void MoveProps(double timeS, long start)
        {
            bool clockMoved = timeS != m_LastTimeS;
            if (m_Groomers == 0 && m_Cats.Count == 0)
                return;
            double passDtS = m_LastTimeS >= 0.0 ? timeS - m_LastTimeS : 0.0;
            bool haveCamera = m_Camera != null && m_Camera.TryGetViewer(out _);
            float3 camera = haveCamera ? m_Camera.position : float3.zero;
            TerrainHeightData heights = m_Terrain.GetHeightData();
            if (!heights.isCreated)
                return;

            m_Writes.Clear();
            for (int i = 0; i < m_Tracks.Count; i++)
            {
                Track track = m_Tracks[i];
                if (track.Prop == Entity.Null || track.Path == null || (!clockMoved && !track.WriteNow))
                    continue;
                // Far away a machine at 3.33 m/s moves under half a milliradian per frame: the chairs' pace, every few frames.
                float distance = haveCamera ? math.distance(camera, track.LastPosition) : 0f;
                int stride = LiftMoverMath.StrideFor(distance, GroomerRules.SpeedMps, passDtS, LiftMoverMath.PaceSettings.Default);
                track.SinceWrite++;
                if (track.SinceWrite < stride && !track.WriteNow)
                    continue;
                if (!TryPose(track, timeS, timeS - track.LastWriteS, ref heights, out float3 position, out quaternion rotation))
                    continue;
                track.SinceWrite = 0;
                track.WriteNow = false;
                track.LastWriteS = timeS;
                track.LastPosition = position;
                m_Writes.Add(new PoseWrite { Prop = track.Prop, Position = position, Rotation = rotation });
            }
            MoveCats(timeS, passDtS, clockMoved, haveCamera, camera, ref heights);
            if (m_Writes.Length == 0)
                return;

            m_TransformLookup.Update(this);
            m_CullingLookup.Update(this);
            m_DeletedLookup.Update(this);
            m_StorageLookup.Update(this);
            if (m_BurstProbe == 0)
            {
                m_ManagedProbe[0] = 0;   // the last job is complete (OnUpdate's first line)
                m_BurstProbe = 1;
            }
            var job = new WritePosesJob
            {
                Writes = m_Writes.AsArray(),
                Storage = m_StorageLookup,
                Deleted = m_DeletedLookup,
                Transforms = m_TransformLookup,
                Culling = m_CullingLookup,
                LocalBounds = m_LocalBounds,
                ManagedProbe = m_ManagedProbe,
            };
            m_JobHandle = job.Schedule(Dependency);
            Dependency = m_JobHandle;
            m_JobScheduled = true;
            m_PosesWritten += m_Writes.Length;
            Cost(start);
        }

        /// <summary>One machine's pose at this clock: the trip, the heading, the plane under the footprint, the smoothing. False when the terrain gave nothing yet.</summary>
        private bool TryPose(Track track, double timeS, double dtS, ref TerrainHeightData heights, out float3 position, out quaternion rotation)
        {
            GroomerTrip trip = GroomerRules.TripAt(timeS + track.PhaseS, track.Path.LengthM, track.PivotSign);
            float2 xz = track.Path.At(trip.S);
            float yaw = GroomerRules.YawOf(track.Path.Direction(trip.S, GroomerRules.HeadingChordHalfM)) + trip.TurnRad;
            return PoseAt(xz, yaw, dtS, ref track.Ground, ref heights, out position, out rotation);
        }

        private bool PoseAt(float2 xz, float yaw, double dtS, ref GroomerGround ground, ref TerrainHeightData heights, out float3 position, out quaternion rotation)
        {
            for (int i = 0; i < GroomerRules.FootprintSamplesLong; i++)
            {
                for (int j = 0; j < GroomerRules.FootprintSamplesWide; j++)
                {
                    GroomerRules.FootprintOffset(i, j, out float u, out float v);
                    float2 p = GroomerRules.FootprintPoint(xz, yaw, u, v);
                    m_Heights[i * GroomerRules.FootprintSamplesWide + j] = TerrainUtils.SampleHeight(ref heights, new float3(p.x, 0f, p.y));
                }
            }
            if (GroomerRules.FitPlane(m_Heights, out float height, out float slopeLong, out float slopeWide))
                GroomerRules.StepGround(ref ground, height, slopeLong, slopeWide, dtS);
            position = new float3(xz.x, ground.Height + GroomerRules.GroundOffsetM, xz.y);
            rotation = GroomerRules.PoseRotation(yaw, ground.SlopeLong, ground.SlopeWide, m_ForwardYawRad);
            return ground.Known && math.all(math.isfinite(position));
        }

        private void Cost(long start)
        {
            if (m_CostLogged)
                return;
            m_CostRing[m_CostCount++] = (float)SkiFrameCost.Ms(start);
            if (m_CostCount < CostPasses)
                return;
            m_CostLogged = true;
            LiftMoverMath.Percentiles(m_CostRing, m_CostCount, m_CostScratch, out float p50, out float p95, out float max);
            string burst = m_BurstProbe == 2 ? "yes" : m_BurstProbe == 3 ? "NO, managed fallback" : "not probed";
            Mod.Log.Info(string.Format(CultureInfo.InvariantCulture,
                "Groomers [cost]: main thread p50 {0:0.000} ms, p95 {1:0.000} ms, max {2:0.000} ms over {3} passes; {4} groomer(s) and {12} snowcat(s) of sheds, {5:0.0} pose(s) per pass, " +
                "{6} terrain samples per pose; job Burst: {7}; {8} path build(s) this load, slowest {9:0.00} ms, {10} trail path(s) eased off a lift line along the trail ({11} lift piece(s)); " +
                "{13} path(s) looked at for things, {14} led around some, {15} too narrow in a place, at most {16:0.00} ms in one frame",
                p50, p95, max, m_CostCount, m_Groomers, (double)m_PosesWritten / m_CostCount, GroomerRules.FootprintSamples, burst, m_PathBuilds, m_PathSlowestMs,
                m_PathsDodged, m_LiftPieces.Count, m_CatsShown, m_TracksCleared, m_TracksLed, m_TracksNarrow, m_ClearMostMs));
        }
    }
}
