// The Ski Bus Depots' coach: one SkiCoachBus (Bus01 with a decal) per working depot, in the fixed CoachColor oxblood, driving real lanes between the depot and the
// far end, back and forth. The far end is the hill lodge when it has a road, else the road nearest it within SkiBusRules.CoachRoadRadiusM (a
// road edge as the target: the pathfinder takes its car lanes at their middle), else the nearest billed lodge with a road (SkiBusRules.CoachEnd). A visual: DummyTraffic carries nobody, belongs to no line, bills nothing.
// Guests, tickets and the coach bill never read it (SkiDaySystem, SkiBusChargeSystem). No citizen routes through it.
// Phase: GameSimulation, UpdateBefore<SkiCoachSystem, TransportCarAISystem> (Mod.cs). Anchor AND interval (16) are load-bearing: the same
// interval inherits the AI's offset 1 (UpdateSystem.cs:431-436, 1.6.2f1), so the turnaround lands between navigation and the AI tick of the
// same frame.
// Stateless across a save: a coach is found by its Owner's prefab. The probe carries LivePath, which the saver skips. Pause stops it. The
// Editor never arms it.
// The vehicles are read in a job on the system's Dependency, never on the main thread: there, a read of a car's lane waits for that frame's navigation jobs.
// Engine notes: EngineNotes/SkiCoachSystem.md

using System.Collections.Generic;
using System.Diagnostics;
using Colossal.Collections;
using Colossal.Entities;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Objects;
using Game.Pathfind;
using Game.Prefabs;
using Game.Routes;
using Game.Simulation;
using Game.Tools;
using Game.Vehicles;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCoachSystem : GameSystemBase
    {
        /// <summary>Bus01 cloned with its SKI BUS panels and out of the vanilla bus pool (m_Purposes 0, m_MaintenanceRange 0).</summary>
        internal const string BusPrefabName = "SkiCoachBus";

        /// <summary>Elapsed frames before a depot whose probe found no road tries again.</summary>
        private const uint NoRoadRetryFrames = 16384;

        /// <summary>A probe unanswered for this long is dropped and tried again.</summary>
        private const uint ProbeTimeoutFrames = 2048;

        /// <summary>Ticks of an empty depot list before coaches are removed: the list is empty after a load until the first ski-day pass.</summary>
        private const int EmptyViewTicks = 32;

        /// <summary>The first turnarounds of a load print, the rest count in the spawn line.</summary>
        private const int LoggedTurns = 4;

        /// <summary>Ticks in the one `Coach [cost]` line of a load.</summary>
        private const int CostTicks = 256;

        /// <summary>Elapsed frames before a depot's road end is searched again (a new road may be nearer). A dead end edge, a new hill
        /// lodge or a new fallback lodge searches at once.</summary>
        private const uint RoadEndRefreshFrames = 16384;

        /// <summary>The depot palette's oxblood.</summary>
        private static readonly UnityEngine.Color32 CoachColor = new UnityEngine.Color32(112, 38, 36, 255);

        /// <summary>One depot's far end, the inputs it was chosen from and when. Kind says which entity is the end.</summary>
        private struct CoachEnd
        {
            public bool Valid, HillRoad;
            public Entity Hill, Fallback, Edge;
            public float DistanceM;
            public uint Frame;
            public SkiBusRules.CoachEndKind Kind;
        }

        private struct Slot
        {
            public Entity Probe, From, To, LastTarget;
            public uint ProbeFrame, RetryFrame;
            public bool NoRoadLogged;
        }

        private SimulationSystem m_SimulationSystem;
        private PrefabSystem m_PrefabSystem;
        private SkiDaySystem m_SkiDays;
        private PathfindSetupSystem m_PathfindSetup;
        private EndFrameBarrier m_Barrier;
        private EntityQuery m_VehicleQuery;
        private EntityArchetype m_ProbeArchetype;
        private readonly List<SkiDaySystem.DepotView> m_Depots = new List<SkiDaySystem.DepotView>(2);
        private readonly Dictionary<Entity, Slot> m_Slots = new Dictionary<Entity, Slot>(2);
        private readonly Dictionary<Entity, Entity> m_LodgeOf = new Dictionary<Entity, Entity>(2);   // depot -> far end (a lodge, or a road edge)
        private readonly Dictionary<Entity, CoachEnd> m_EndOf = new Dictionary<Entity, CoachEnd>(2);
        private readonly List<float2> m_RoadXz = new List<float2>(32);
        private readonly List<Entity> m_RoadEdges = new List<Entity>(32);
        private Game.Net.SearchSystem m_NetSearch;
        private EntityQuery m_CarPrefabQuery, m_BuildingPrefabQuery;
        private Entity m_BusPrefab, m_DepotPrefab;
        private bool m_Armed, m_Disabled, m_OffsetLogged, m_JobInFlight;
        private int m_EmptyTicks, m_Turns, m_Spawns;
        private int m_CleanupLeft;   // coach-job ticks left after the last route / slot (PerfScaleRules.CoachJobRuns)
        private Unity.Mathematics.Random m_Random;

        // The job's data: written on the main thread only with no job in flight.
        private JobHandle m_JobHandle;
        private NativeParallelHashMap<Entity, Entity> m_JobLodgeOf;
        private NativeParallelHashSet<Entity> m_JobDriving;
        private NativeParallelHashMap<Entity, Entity> m_JobLastTargets;
        private NativeList<TurnRow> m_JobTurns;

        private int m_CostTicks;
        private double m_CostSumMs, m_CostMaxMs;
        private bool m_CostLogged;

        private struct TurnRow
        {
            public Entity Vehicle, Depot, Target;
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_SimulationSystem = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_SkiDays = World.GetOrCreateSystemManaged<SkiDaySystem>();
            m_PathfindSetup = World.GetOrCreateSystemManaged<PathfindSetupSystem>();
            m_NetSearch = World.GetOrCreateSystemManaged<Game.Net.SearchSystem>();
            m_BuildingRO = GetComponentLookup<Building>(isReadOnly: true);
            m_Barrier = World.GetOrCreateSystemManaged<EndFrameBarrier>();
            m_VehicleQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Game.Vehicles.PublicTransport>(), ComponentType.ReadOnly<Owner>(), ComponentType.ReadOnly<PrefabRef>(),
                    ComponentType.ReadOnly<CarCurrentLane>(), ComponentType.ReadOnly<PathOwner>(), ComponentType.ReadOnly<Target>(),
                },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            m_CarPrefabQuery = GetEntityQuery(ComponentType.ReadOnly<CarData>(), ComponentType.ReadOnly<PrefabData>());
            m_BuildingPrefabQuery = GetEntityQuery(ComponentType.ReadOnly<BuildingData>(), ComponentType.ReadOnly<PrefabData>());
            m_ProbeArchetype = EntityManager.CreateArchetype(ComponentType.ReadWrite<PathInformation>(), ComponentType.ReadWrite<PathElement>(),
                ComponentType.ReadWrite<LivePath>());
            m_Random = new Unity.Mathematics.Random(0x5B05C0ACu);
            m_JobLodgeOf = new NativeParallelHashMap<Entity, Entity>(4, Allocator.Persistent);
            m_JobDriving = new NativeParallelHashSet<Entity>(4, Allocator.Persistent);
            m_JobLastTargets = new NativeParallelHashMap<Entity, Entity>(4, Allocator.Persistent);
            m_JobTurns = new NativeList<TurnRow>(4, Allocator.Persistent);
            Mod.Log.Info($"{nameof(SkiCoachSystem)} created");
        }

        protected override void OnDestroy()
        {
            m_JobHandle.Complete();
            m_JobLodgeOf.Dispose();
            m_JobDriving.Dispose();
            m_JobLastTargets.Dispose();
            m_JobTurns.Dispose();
            base.OnDestroy();
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            m_JobHandle.Complete();
            m_JobInFlight = false;
            DropProbes();
        }

        /// <summary>Destroys every pending road probe before a load. A probe has no PrefabRef, so the load's ClearSystem keeps it
        /// (ClearSystem.cs:23-51). The slots, cleared at OnGameLoadingComplete, hold the only references. Without this, each load would
        /// leak one entity per pending probe. The destroy is the same as for a depot that stops working mid-probe.</summary>
        private void DropProbes()
        {
            int dropped = 0;
            foreach (Slot slot in m_Slots.Values)
            {
                if (slot.Probe != Entity.Null && EntityManager.Exists(slot.Probe))
                {
                    EntityManager.DestroyEntity(slot.Probe);
                    dropped++;
                }
            }
            m_Slots.Clear();
            if (dropped > 0)
                Mod.Log.Info($"Coach [probe] {dropped} pending road probe(s) destroyed before the load");
        }

        /// <summary>TransportCarAISystem's interval (engine notes: the turnaround).</summary>
        public override int GetUpdateInterval(SystemUpdatePhase phase)
        {
            return 16;
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_JobHandle.Complete();
            m_JobInFlight = false;
            m_Armed = mode == GameMode.Game;
            m_Disabled = false;
            m_BusPrefab = Entity.Null;
            m_DepotPrefab = Entity.Null;
            m_OffsetLogged = false;
            m_EmptyTicks = 0;
            m_CleanupLeft = PerfScaleRules.CoachCleanupTicks;   // the save's coaches: seen by the job at least this often
            m_Turns = 0;
            m_Spawns = 0;
            m_Slots.Clear();
            m_LodgeOf.Clear();
            m_EndOf.Clear();
            m_CostTicks = 0;
            m_CostSumMs = 0;
            m_CostMaxMs = 0;
            m_CostLogged = false;
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiCoachSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || m_Disabled || !ResolvePrefabs())
                return;
            long t0 = Stopwatch.GetTimestamp();
            bool tended = Tick();
            if (tended)
                RecordCost(SkiFrameCost.Ms(t0));
        }

        /// <summary>False when there was nothing to tend.</summary>
        private bool Tick()
        {
            // Last tick's job: its wait on that tick's navigation ended long ago, so this does not wait.
            bool haveDriving = m_JobInFlight;
            if (m_JobInFlight)
            {
                m_JobHandle.Complete();
                m_JobInFlight = false;
                HarvestJob();
            }

            uint frame = m_SimulationSystem.frameIndex;
            if (!m_OffsetLogged)
            {
                m_OffsetLogged = true;
                SkiLog.Armed("Coach [armed]", $"Coach [armed] frame mod 16 = {frame & 15}, TransportCarAISystem's offset is 1");
            }

            m_SkiDays.CopyDepots(m_Depots);
            m_EmptyTicks = m_Depots.Count == 0 ? m_EmptyTicks + 1 : 0;
            if (m_Depots.Count == 0 && m_EmptyTicks < EmptyViewTicks)
                return false;

            m_LodgeOf.Clear();
            for (int i = 0; i < m_Depots.Count; i++)
            {
                SkiDaySystem.DepotView depot = m_Depots[i];
                // The views date from the last ski-day pass: a building removed since then is gone already.
                if (!SkiBusRules.IsBilled(depot.Verdict) || !Alive(depot.Depot))
                    continue;
                Entity end = EndOf(depot, frame);
                if (end != Entity.Null)
                    m_LodgeOf[depot.Depot] = end;
            }
            // m_VehicleQuery matches every bus of the city, so it never empties. The job runs while a depot has a route
            // or a coach slot is known, and for CoachCleanupTicks ticks after (it deletes our coaches whose depot left; a load starts the
            // count, so the save's coaches are seen). A city with no depot route schedules nothing over its public transport.
            if (!PerfScaleRules.CoachJobRuns(m_LodgeOf.Count, m_Slots.Count, m_CleanupLeft, out m_CleanupLeft))
                return false;

            // The spawns need last tick's list of coaches: without one, a coach loaded from the save would get a twin.
            if (haveDriving)
                TendSpawns(m_Barrier.CreateCommandBuffer(), frame);
            ScheduleTendCoaches();
            return true;
        }

        private void ScheduleTendCoaches()
        {
            m_JobLodgeOf.Clear();
            foreach (KeyValuePair<Entity, Entity> pair in m_LodgeOf)
                m_JobLodgeOf[pair.Key] = pair.Value;
            m_JobDriving.Clear();
            m_JobLastTargets.Clear();
            m_JobTurns.Clear();

            NativeList<ArchetypeChunk> chunks = m_VehicleQuery.ToArchetypeChunkListAsync(Allocator.TempJob, out JobHandle chunksHandle);
            m_JobHandle = new TendCoachesJob
            {
                Chunks = chunks,
                EntityType = GetEntityTypeHandle(),
                PrefabRefType = GetComponentTypeHandle<PrefabRef>(isReadOnly: true),
                TransportType = GetComponentTypeHandle<Game.Vehicles.PublicTransport>(isReadOnly: true),
                OwnerType = GetComponentTypeHandle<Owner>(isReadOnly: true),
                PrefabRefs = GetComponentLookup<PrefabRef>(isReadOnly: true),
                DeletedTags = GetComponentLookup<Deleted>(isReadOnly: true),
                Lanes = GetComponentLookup<CarCurrentLane>(isReadOnly: false),
                Paths = GetComponentLookup<PathOwner>(isReadOnly: false),
                Targets = GetComponentLookup<Target>(isReadOnly: false),
                LodgeOf = m_JobLodgeOf,
                Driving = m_JobDriving,
                LastTargets = m_JobLastTargets,
                Turns = m_JobTurns,
                Commands = m_Barrier.CreateCommandBuffer(),
                BusPrefab = m_BusPrefab,
                DepotPrefab = m_DepotPrefab,
            }.Schedule(JobHandle.CombineDependencies(Dependency, chunksHandle));
            chunks.Dispose(m_JobHandle);
            m_Barrier.AddJobHandleForProducer(m_JobHandle);
            Dependency = m_JobHandle;
            m_JobInFlight = true;
        }

        private void HarvestJob()
        {
            using (NativeKeyValueArrays<Entity, Entity> last = m_JobLastTargets.GetKeyValueArrays(Allocator.Temp))
            {
                for (int i = 0; i < last.Length; i++)
                {
                    Slot slot = m_Slots.TryGetValue(last.Keys[i], out Slot known) ? known : default;
                    slot.LastTarget = last.Values[i];
                    m_Slots[last.Keys[i]] = slot;
                }
            }
            for (int i = 0; i < m_JobTurns.Length; i++)
            {
                TurnRow row = m_JobTurns[i];
                if (++m_Turns <= LoggedTurns)
                    Mod.Log.Info($"Coach [turn] {SkiLog.Ent(row.Vehicle)} of depot {SkiLog.Ent(row.Depot)} now drives to {SkiLog.Ent(row.Target)}");
            }
        }

        /// <summary>Removes coaches without a working depot, turns the others around at the end of their path. One worker, after the frame's navigation
        /// and before the AI tick: the system's Dependency and the Lookups below put it there.</summary>
        [BurstCompile]
        private struct TendCoachesJob : IJob
        {
            [ReadOnly] public NativeList<ArchetypeChunk> Chunks;
            [ReadOnly] public EntityTypeHandle EntityType;
            [ReadOnly] public ComponentTypeHandle<PrefabRef> PrefabRefType;
            [ReadOnly] public ComponentTypeHandle<Game.Vehicles.PublicTransport> TransportType;
            [ReadOnly] public ComponentTypeHandle<Owner> OwnerType;
            [ReadOnly] public ComponentLookup<PrefabRef> PrefabRefs;
            [ReadOnly] public ComponentLookup<Deleted> DeletedTags;
            public ComponentLookup<CarCurrentLane> Lanes;
            public ComponentLookup<PathOwner> Paths;
            public ComponentLookup<Target> Targets;
            [ReadOnly] public NativeParallelHashMap<Entity, Entity> LodgeOf;
            public NativeParallelHashSet<Entity> Driving;
            public NativeParallelHashMap<Entity, Entity> LastTargets;
            public NativeList<TurnRow> Turns;
            public EntityCommandBuffer Commands;
            public Entity BusPrefab, DepotPrefab;

            public void Execute()
            {
                for (int c = 0; c < Chunks.Length; c++)
                {
                    ArchetypeChunk chunk = Chunks[c];
                    NativeArray<PrefabRef> prefabs = chunk.GetNativeArray(ref PrefabRefType);
                    NativeArray<Game.Vehicles.PublicTransport> transports = chunk.GetNativeArray(ref TransportType);
                    for (int i = 0; i < prefabs.Length; i++)
                    {
                        if (prefabs[i].m_Prefab == BusPrefab && (transports[i].m_State & PublicTransportFlags.DummyTraffic) != 0)   // else a line bus
                            TendOne(chunk.GetNativeArray(EntityType)[i], chunk.GetNativeArray(ref OwnerType)[i].m_Owner);
                    }
                }
            }

            private void TendOne(Entity vehicle, Entity depot)
            {
                bool ownerGone = !PrefabRefs.HasComponent(depot) || DeletedTags.HasComponent(depot);
                if (!ownerGone && !LodgeOf.ContainsKey(depot) && PrefabRefs[depot].m_Prefab != DepotPrefab)
                    return;   // vanilla's traffic filler
                if (ownerGone || !LodgeOf.TryGetValue(depot, out Entity lodge) || !Driving.Add(depot))
                {
                    Commands.AddComponent<Deleted>(vehicle);
                    return;
                }

                Target target = Targets[vehicle];
                CarCurrentLane lane = Lanes[vehicle];
                PathOwner path = Paths[vehicle];
                if ((lane.m_LaneFlags & Game.Vehicles.CarLaneFlags.EndOfPath) != 0 && (path.m_State & (PathFlags.Pending | PathFlags.Obsolete)) == 0)
                {
                    // What SetupPathfind clears when the AI repaths in this same frame: without EndOfPath the delete at
                    // TransportCarAISystem.cs:366-397 cannot fire, and RequireNewPath (:480) takes the new target.
                    VehicleUtils.SetTarget(ref path, ref target, target.m_Target == depot ? lodge : depot);
                    lane.m_LaneFlags &= ~Game.Vehicles.CarLaneFlags.EndOfPath;
                    Paths[vehicle] = path;
                    Targets[vehicle] = target;
                    Lanes[vehicle] = lane;
                    Turns.Add(new TurnRow { Vehicle = vehicle, Depot = depot, Target = target.m_Target });
                }
                LastTargets[depot] = target.m_Target;
            }
        }

        private void RecordCost(double ms)
        {
            if (m_CostLogged)
                return;
            m_CostSumMs += ms;
            m_CostMaxMs = System.Math.Max(m_CostMaxMs, ms);
            if (++m_CostTicks < CostTicks)
                return;
            m_CostLogged = true;
            Mod.Log.Info($"Coach [cost] main thread per tick: mean {m_CostSumMs / m_CostTicks:F3} ms, max {m_CostMaxMs:F3} ms over {m_CostTicks} ticks; " +
                         $"{m_LodgeOf.Count} working depot(s), {m_Spawns} spawn(s), {m_Turns} turnaround(s) since the load");
        }

        /// <summary>A working depot without a coach: a road probe first, the vehicle on its answer. Vanilla never makes the vehicle before the path.</summary>
        private void TendSpawns(EntityCommandBuffer commands, uint frame)
        {
            foreach (KeyValuePair<Entity, Entity> pair in m_LodgeOf)
            {
                Entity depot = pair.Key, lodge = pair.Value;
                if (m_JobDriving.Contains(depot))
                    continue;
                Slot slot = m_Slots.TryGetValue(depot, out Slot known) ? known : default;
                if (slot.Probe == Entity.Null)
                {
                    if (frame >= slot.RetryFrame)
                        StartProbe(depot, lodge, frame, ref slot);
                }
                else
                    FinishProbe(commands, depot, frame, ref slot);
                m_Slots[depot] = slot;
            }

            // A depot that stopped working mid-probe.
            if (m_Slots.Count == m_LodgeOf.Count)
                return;
            using NativeList<Entity> gone = new NativeList<Entity>(Allocator.Temp);
            foreach (KeyValuePair<Entity, Slot> pair in m_Slots)
                if (!m_LodgeOf.ContainsKey(pair.Key))
                    gone.Add(pair.Key);
            for (int i = 0; i < gone.Length; i++)
            {
                Slot slot = m_Slots[gone[i]];
                if (slot.Probe != Entity.Null && EntityManager.Exists(slot.Probe))
                    EntityManager.DestroyEntity(slot.Probe);
                m_Slots.Remove(gone[i]);
            }
        }

        private void StartProbe(Entity depot, Entity lodge, uint frame, ref Slot slot)
        {
            // A coach that was removed at its target starts again from there, so a missed turnaround reads as a stop. A road end (an edge
            // has no Transform for the spawn) starts at the depot.
            bool fromLodge = slot.LastTarget == lodge && EntityManager.HasComponent<Transform>(lodge);
            slot.From = fromLodge ? lodge : depot;
            slot.To = fromLodge ? depot : lodge;
            slot.ProbeFrame = frame;
            using (NativeArray<Entity> created = new NativeArray<Entity>(1, Allocator.Temp))
            {
                EntityManager.CreateEntity(m_ProbeArchetype, created);   // the single-entity overload needs ReadOnlySpan, absent from this target
                slot.Probe = created[0];
            }
            EntityManager.SetComponentData(slot.Probe, new PathInformation { m_State = PathFlags.Pending });

            CarData car = EntityManager.GetComponentData<CarData>(m_BusPrefab);
            PathMethod methods = VehicleUtils.GetPathMethods(car);
            PathfindParameters parameters = new PathfindParameters
            {
                m_MaxSpeed = car.m_MaxSpeed,
                m_WalkSpeed = 5.555556f,
                m_Methods = methods,
                m_Weights = new PathfindWeights(1f, 1f, 1f, 1f),
                m_IgnoredRules = RuleFlags.ForbidPrivateTraffic | VehicleUtils.GetIgnoredPathfindRules(car),
            };
            SetupQueueTarget origin = new SetupQueueTarget { m_Type = SetupTargetType.CurrentLocation, m_Methods = methods, m_RoadTypes = RoadTypes.Car, m_Entity = slot.From };
            SetupQueueTarget destination = new SetupQueueTarget { m_Type = SetupTargetType.CurrentLocation, m_Methods = methods, m_RoadTypes = RoadTypes.Car, m_Entity = slot.To };
            m_PathfindSetup.GetQueue(this, 64).Enqueue(new SetupQueueItem(slot.Probe, parameters, origin, destination));
        }

        private void FinishProbe(EntityCommandBuffer commands, Entity depot, uint frame, ref Slot slot)
        {
            if (!EntityManager.Exists(slot.Probe))
            {
                slot.Probe = Entity.Null;
                return;
            }
            PathInformation info = EntityManager.GetComponentData<PathInformation>(slot.Probe);
            if ((info.m_State & PathFlags.Pending) != 0)
            {
                if (frame - slot.ProbeFrame < ProbeTimeoutFrames)
                    return;
                Mod.Log.Warn($"Coach [probe] depot {SkiLog.Ent(depot)}: no answer after {ProbeTimeoutFrames} frames, trying again");
            }
            else if (info.m_Origin != Entity.Null && EntityManager.Exists(slot.From) && EntityManager.Exists(slot.To))
            {
                Spawn(commands, depot, slot.From, slot.To, slot.Probe, info);
                slot.RetryFrame = frame + 64;   // the barrier plays back at the end of this frame. The vehicle query sees it next tick
                slot.NoRoadLogged = false;
            }
            else
            {
                slot.RetryFrame = frame + NoRoadRetryFrames;
                if (!slot.NoRoadLogged)
                    Mod.Log.Info($"Coach [no road] depot {SkiLog.Ent(depot)}: no road from {SkiLog.Ent(slot.From)} to {SkiLog.Ent(slot.To)}, no coach; retries every {NoRoadRetryFrames} frames");
                slot.NoRoadLogged = true;
            }
            EntityManager.DestroyEntity(slot.Probe);
            slot.Probe = Entity.Null;
        }

        /// <summary>Same result as TransportVehicleSelectData.cs:168-177 plus TrafficSpawnerAISystem.cs:368-397, for the one prefab instead of a random bus.</summary>
        private void Spawn(EntityCommandBuffer commands, Entity depot, Entity from, Entity to, Entity probe, in PathInformation info)
        {
            Entity bus = commands.CreateEntity(EntityManager.GetComponentData<ObjectData>(m_BusPrefab).m_Archetype);
            commands.SetComponent(bus, EntityManager.GetComponentData<Transform>(from));
            commands.SetComponent(bus, new PrefabRef(m_BusPrefab));
            commands.SetComponent(bus, new PseudoRandomSeed(ref m_Random));
            commands.SetComponent(bus, new Game.Vehicles.PublicTransport { m_State = PublicTransportFlags.DummyTraffic });
            commands.SetComponent(bus, new Target(to));
            commands.AddComponent(bus, new Owner(depot));
            commands.AddComponent(bus, new TripSource(from));
            commands.AddComponent(bus, default(Unspawned));
            commands.AddComponent(bus, default(PassengerTransport));
            commands.AddComponent(bus, new Game.Routes.Color(CoachColor));
            DynamicBuffer<PathElement> path = commands.SetBuffer<PathElement>(bus);
            PathUtils.CopyPath(EntityManager.GetBuffer<PathElement>(probe), default(PathOwner), 0, path);
            commands.SetComponent(bus, new PathOwner(0, PathFlags.Updated));
            m_Spawns++;
            Mod.Log.Info($"Coach [spawn] depot {SkiLog.Ent(depot)}: {SkiLog.Ent(from)} -> {SkiLog.Ent(to)}, {info.m_Distance:F0} m, {info.m_Duration:F0} s by the pathfinder; " +
                         $"end {EndText(depot)}; spawn {m_Spawns}, {m_Turns} turnaround(s) since the load");
        }

        // ---------------------------------------------------------------- the far end

        /// <summary>The depot's far end (SkiBusRules.CoachEnd): the hill lodge with a road, else the road nearest it within CoachRoadRadiusM,
        /// else the nearest billed lodge with a road (the view's CoachLodge), else Null. Cached per depot: searched again when the hill lodge,
        /// its road or the fallback changes, when the road end is gone, and every RoadEndRefreshFrames. A change logs one Coach [end] line.</summary>
        private Entity EndOf(in SkiDaySystem.DepotView depot, uint frame)
        {
            Entity hill = depot.HillLodge != Entity.Null && Alive(depot.HillLodge) ? depot.HillLodge : Entity.Null;
            Entity fallback = depot.CoachLodge != Entity.Null && Alive(depot.CoachLodge) ? depot.CoachLodge : Entity.Null;
            // our own lodge: its Building moves only when a road is built or removed (Modification4B), so the read-only lookup waits for no
            // simulation job (every tick, per billed depot)
            m_BuildingRO.Update(this);
            bool hillRoad = hill != Entity.Null && m_BuildingRO.TryGetComponent(hill, out Building building) && building.m_RoadEdge != Entity.Null;
            m_EndOf.TryGetValue(depot.Depot, out CoachEnd known);
            bool fresh = known.Valid && known.Hill == hill && known.Fallback == fallback && known.HillRoad == hillRoad &&
                         frame - known.Frame < RoadEndRefreshFrames && (known.Kind != SkiBusRules.CoachEndKind.RoadNearHill || Alive(known.Edge));
            if (!fresh)
            {
                float distance = float.PositiveInfinity;
                Entity edge = hill != Entity.Null && !hillRoad ? NearestRoadEdge(hill, depot.Depot, out distance) : Entity.Null;
                var next = new CoachEnd
                {
                    Valid = true, HillRoad = hillRoad, Hill = hill, Fallback = fallback, DistanceM = distance, Frame = frame,
                    Kind = SkiBusRules.CoachEnd(hill != Entity.Null, hillRoad, distance, fallback != Entity.Null),
                };
                next.Edge = next.Kind == SkiBusRules.CoachEndKind.RoadNearHill ? edge : Entity.Null;
                bool changed = !known.Valid || known.Kind != next.Kind || known.Edge != next.Edge || known.Hill != hill || known.Fallback != fallback;
                m_EndOf[depot.Depot] = known = next;
                if (changed)
                    Mod.Log.Info($"Coach [end] depot {SkiLog.Ent(depot.Depot)}: {EndText(depot.Depot)}");
            }
            switch (known.Kind)
            {
                case SkiBusRules.CoachEndKind.HillLodge: return hill;
                case SkiBusRules.CoachEndKind.RoadNearHill: return known.Edge;
                case SkiBusRules.CoachEndKind.OtherLodge: return fallback;
                default: return Entity.Null;
            }
        }

        /// <summary>The Coach [end] / [spawn] wording of a depot's far end.</summary>
        private string EndText(Entity depot)
        {
            if (!m_EndOf.TryGetValue(depot, out CoachEnd end) || !end.Valid)
                return "unknown";
            string far = float.IsInfinity(end.DistanceM) ? "none" : $"{end.DistanceM:F0} m";
            switch (end.Kind)
            {
                case SkiBusRules.CoachEndKind.HillLodge: return $"lodge {SkiLog.Ent(end.Hill)} (the hill lodge, it has a road)";
                case SkiBusRules.CoachEndKind.RoadNearHill: return $"road {SkiLog.Ent(end.Edge)} near lodge {SkiLog.Ent(end.Hill)}, {end.DistanceM:F0} m from it (the hill lodge has no road)";
                case SkiBusRules.CoachEndKind.OtherLodge:
                    return end.Hill == Entity.Null ? $"lodge {SkiLog.Ent(end.Fallback)} (no hill lodge known)"
                        : $"lodge {SkiLog.Ent(end.Fallback)} (the hill lodge {SkiLog.Ent(end.Hill)} has no road and the nearest drivable road is {far} from it, " +
                          $"over {SkiBusRules.CoachRoadRadiusM:F0} m: the nearest billed lodge with a road)";
                default: return $"none (no road within {SkiBusRules.CoachRoadRadiusM:F0} m of the hill lodge, no billed lodge with a road)";
            }
        }

        /// <summary>The public road edge whose middle is nearest the hill lodge within CoachRoadRadiusM: a road (not a building's own net, not
        /// a tunnel) with a car lane the coach can take (car road type, its size class, not forbidden, not a highway). The depot's own road
        /// edge is left out, so a hill lodge next to the depot never makes a coach that turns at its own door. The middle is where the
        /// pathfinder puts an edge target (PathfindTargetSeeker.AddSubLaneTargets, curve position 0.5). Main thread; the net search tree's
        /// writers are completed first (the SkiHazardSystem.Roads idiom). Null when none: <paramref name="distanceM"/> is then +inf.</summary>
        private Entity NearestRoadEdge(Entity hill, Entity depot, out float distanceM)
        {
            distanceM = float.PositiveInfinity;
            if (!EntityManager.TryGetComponent(hill, out Transform at))
                return Entity.Null;
            Entity own = EntityManager.TryGetComponent(depot, out Building depotBuilding) ? depotBuilding.m_RoadEdge : Entity.Null;
            Game.Vehicles.SizeClass size = EntityManager.TryGetComponent(m_BusPrefab, out CarData car) ? car.m_SizeClass : Game.Vehicles.SizeClass.Large;
            float r = SkiBusRules.CoachRoadRadiusM;
            var area = new Bounds2(at.m_Position.xz - r, at.m_Position.xz + r);
            m_RoadXz.Clear();
            m_RoadEdges.Clear();
            NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = m_NetSearch.GetNetSearchTree(readOnly: true, out JobHandle deps);
            deps.Complete();
            var found = new NativeList<Entity>(64, Allocator.Temp);
            try
            {
                var it = new XzBoxCollector(area, found);
                tree.Iterate(ref it);
                for (int k = 0; k < found.Length; k++)
                {
                    Entity e = found[k];
                    if (e == own || !Drivable(e, size) || !EntityManager.TryGetComponent(e, out Curve curve))
                        continue;
                    m_RoadXz.Add(MathUtils.Position(curve.m_Bezier, 0.5f).xz);
                    m_RoadEdges.Add(e);
                }
            }
            finally
            {
                found.Dispose();
            }
            int best = SkiBusRules.NearestIndex(at.m_Position.xz, m_RoadXz, out distanceM);
            return best >= 0 ? m_RoadEdges[best] : Entity.Null;
        }

        /// <summary>A public road edge with a car lane the coach can use (CarLaneData.m_MaxSize against the bus's size class, the RouteToolSystem
        /// check for a bus line, RouteToolSystem.cs:408).</summary>
        private bool Drivable(Entity e, Game.Vehicles.SizeClass size)
        {
            if (!EntityManager.HasComponent<Game.Net.Edge>(e) || !EntityManager.HasComponent<Road>(e) || EntityManager.HasComponent<Owner>(e) ||
                EntityManager.HasComponent<Temp>(e) || EntityManager.HasComponent<Deleted>(e))
                return false;
            if (EntityManager.TryGetComponent(e, out Game.Net.Elevation elevation) && math.cmax(elevation.m_Elevation) < 0f)
                return false;   // a tunnel: the coach would turn around out of sight
            if (!EntityManager.TryGetBuffer(e, true, out DynamicBuffer<Game.Net.SubLane> lanes))
                return false;
            for (int i = 0; i < lanes.Length; i++)
            {
                Entity lane = lanes[i].m_SubLane;
                if (EntityManager.TryGetComponent(lane, out Game.Net.CarLane carLane) &&
                    (carLane.m_Flags & (Game.Net.CarLaneFlags.Forbidden | Game.Net.CarLaneFlags.Highway)) == 0 &&
                    EntityManager.TryGetComponent(lane, out PrefabRef lanePrefab) && EntityManager.TryGetComponent(lanePrefab.m_Prefab, out CarLaneData data) &&
                    (data.m_RoadTypes & RoadTypes.Car) != 0 && (int)data.m_MaxSize >= (int)size)
                    return true;
            }
            return false;
        }

        /// <summary>By name over the car prefabs: a lookup by PrefabID can miss a prefab that exists (SkiNightLightSystem.ResolvePrefab has the same scan).</summary>
        private bool ResolvePrefabs()
        {
            if (m_BusPrefab != Entity.Null)
                return true;
            using (NativeArray<Entity> buildings = m_BuildingPrefabQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < buildings.Length && m_DepotPrefab == Entity.Null; i++)
                {
                    if (m_PrefabSystem.GetPrefabName(buildings[i]) == SkiCatalog.Names.BusDepot)
                        m_DepotPrefab = buildings[i];
                }
            }
            using NativeArray<Entity> cars = m_CarPrefabQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < cars.Length && m_BusPrefab == Entity.Null; i++)
            {
                if (m_PrefabSystem.GetPrefabName(cars[i]) == BusPrefabName)
                    m_BusPrefab = cars[i];
            }
            if (m_BusPrefab != Entity.Null)
                return true;
            m_Disabled = true;
            Mod.Log.Warn($"Coach [off] prefab {BusPrefabName} not found among {cars.Length} car prefabs: no coach this session, the depots still work");
            return false;
        }

        private ComponentLookup<Building> m_BuildingRO;   // EndOf: the hill lodge's road edge

        private bool Alive(Entity entity) => EntityManager.Exists(entity) && !EntityManager.HasComponent<Deleted>(entity);

    }
}
