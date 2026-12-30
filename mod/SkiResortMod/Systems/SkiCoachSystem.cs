// The Ski Bus: one SkiCoachBus (Bus01 with a decal) per working Ski Bus Stop, in the fixed oxblood. It belongs to the hill: made at the
// hill lodge, it drives empty to the stop, takes the people up, stands at the lodge, drives the last ride home, comes back and goes.
// When: SkiBusRideRules. Its hill end: SkiBusRules.CoachEnd. The people: SkiDaySystem.Bus.cs plans them by SetBusOffers, SkiRiderSystem.Bus.cs
// carries them by Views. The bill: SkiBusChargeSystem. It is DummyTraffic with the stop as Owner, on no line of the city.
// Phase: GameSimulation, UpdateBefore<SkiCoachSystem, TransportCarAISystem> (Mod.cs). Anchor AND interval (16) are load-bearing: the stand
// lands between the navigation and the AI tick of the same frame, else the game deletes a coach that has arrived.
// The vehicles are read in a job on the system's Dependency: on the main thread a read of a car's lane waits for the navigation jobs.
// Nothing is saved. Engine notes: EngineNotes/SkiCoachSystem.md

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
using Order = SkiResortMod.Systems.SkiBusRideRules.Order;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCoachSystem : GameSystemBase
    {
        /// <summary>Bus01 cloned with its SKI BUS panels and out of the vanilla bus pool (m_Purposes 0, m_MaintenanceRange 0).</summary>
        internal const string BusPrefabName = "SkiCoachBus";

        /// <summary>Elapsed frames before a stop whose road search found no road tries again.</summary>
        private const uint NoRoadRetryFrames = 16384;

        /// <summary>A road search unanswered for this long is dropped and tried again.</summary>
        private const uint ProbeTimeoutFrames = 2048;

        /// <summary>A new coach is in the vehicle query one tick later. Until then no second one is made.</summary>
        private const uint SpawnGuardFrames = 64;

        /// <summary>Ticks a coach stays without a working stop before it goes: the list of stops is empty after a load until the first
        /// ski-day pass, and a road that is being rebuilt cuts the stop off for a moment.</summary>
        private const int NoStopTicks = 64;

        /// <summary>Ticks in the one `Coach [cost]` line of a load.</summary>
        private const int CostTicks = 256;

        /// <summary>Elapsed frames before a stop's road end is searched again (a new road may be nearer). A dead end edge, a new hill
        /// lodge or a new fallback lodge searches at once.</summary>
        private const uint RoadEndRefreshFrames = 16384;

        /// <summary>The game counts a chain of blocked vehicles up to this length (StuckMovingObjectSystem.IsBlocked).</summary>
        private const int MaxChain = 100;

        /// <summary>A coach that has driven this far since its last jam line is out of that jam: the next one gets its own line.</summary>
        private const float JamOverM = 100f;

        /// <summary>A hill end that moves farther than this is another ride: its learned hours start again.</summary>
        private const float SameEndM = 300f;

        /// <summary>The stop palette's oxblood.</summary>
        private static readonly UnityEngine.Color32 CoachColor = new UnityEngine.Color32(112, 38, 36, 255);

        /// <summary>One stop's hill end, the inputs it was chosen from and when. Kind says which entity is the end.</summary>
        private struct HillEnd
        {
            public bool Valid, HillRoad;
            public Entity Hill, Fallback, Edge;
            public float DistanceM;
            public uint Frame;
            public SkiBusRules.CoachEndKind Kind;
        }

        /// <summary>A stop and its coach, for the people (SkiRiderSystem.Bus.cs). As of the last tick.</summary>
        internal struct BusView
        {
            public Entity Stop, Coach, Sign, Lodge;   // Lodge: where the guests of this stop ski
            public float2 LodgeXz;
            public bool Open;          // a run up is still to come today, or loads now
            public bool AtStop, AtHill, LodgeHasRoad;
            public int Seats;
        }

        /// <summary>What this session knows of one stop. Memory only: a load starts with the road search's guess again.</summary>
        private sealed class Stop
        {
            public Entity Entity;
            public bool Working;     // this tick: it passes its checks, stands and has a hill end
            public bool Known;       // the ski day knows whether its area runs
            public HillEnd HillEnd;
            public Entity End;       // the hill lodge, or a road edge
            public float2 EndXz;
            public SkiBusRideRules.RideTimes Times, FirstTimes;   // FirstTimes: the road search's guess
            public SkiBusRideRules.Day Day;
            public Entity Probe, ProbeEnd;
            public uint ProbeFrame, RetryFrame, SpawnFrame;
            public double SpawnHour;
            public bool Spawned, NoRoadLogged, HasCoach;
            public bool RanUp;       // today's first run has left the stop
            public Entity Sign;
            public double Closes;    // the lifts of its area
            public bool TooFar;      // its area is open, but a first ride would come too late
            public double LastHour;
            public string State = "";
        }

        /// <summary>One coach as the job last saw it. Its target says which way it drives.</summary>
        private sealed class Coach
        {
            public Entity Vehicle, Stop, Target;
            public bool AtEnd, Removed;
            public uint Since;                    // the frame it left, or the frame it arrived
            public double LeftHour = double.NaN;  // NaN: it left before the load
            public bool LastToCome;               // it drove by day, and not yet the day's last ride home
            public int NoStop;                    // ticks without a working stop
            public uint Seen;
            public CoachRow Row;                  // the last thing the job saw
            public float StillFromM, JamFromM;    // odometer: where it stands, and where its last jam line was
            public uint StillSince, RingSince;    // RingSince 0: in no ring
            public bool InJam, Leaving, Out;      // Leaving: told to leave the traffic. Out: it waits for room beside the road
            public int Jams;                      // on this ride
        }

        private SimulationSystem m_SimulationSystem;
        private TimeSystem m_Time;
        private SkiDaySystem m_SkiDays;
        private SkiRiderSystem m_Riders;
        private SkiDaylightSystem m_Daylight;
        private PathfindSetupSystem m_PathfindSetup;
        private EndFrameBarrier m_Barrier;
        private EntityQuery m_VehicleQuery, m_CityDepots;
        private EntityArchetype m_ProbeArchetype;
        private readonly List<SkiDaySystem.DepotView> m_Views = new List<SkiDaySystem.DepotView>(2);
        private readonly Dictionary<Entity, Stop> m_Stops = new Dictionary<Entity, Stop>(2);
        private readonly Dictionary<Entity, Coach> m_Coaches = new Dictionary<Entity, Coach>(2);
        private readonly List<SkiDaySystem.BusStop> m_Offers = new List<SkiDaySystem.BusStop>(2);
        private int m_Seats;
        private readonly List<Entity> m_Gone = new List<Entity>(2);
        private readonly List<float2> m_RoadXz = new List<float2>(32);
        private readonly List<Entity> m_RoadEdges = new List<Entity>(32);
        private Game.Net.SearchSystem m_NetSearch;
        private SkiPrefabCatalogSystem m_Catalog;
        private Entity m_BusPrefab, m_StopPrefab;
        private bool m_Armed, m_Disabled, m_OffsetLogged, m_JobInFlight;
        private int m_Spawns, m_Rides, m_Lost, m_JamLines;
        private uint m_Tick;
        private int m_CleanupLeft;   // job ticks left after the last working stop / coach (PerfScaleRules.CoachJobRuns)
        private Unity.Mathematics.Random m_Random;

        // The job's data: written on the main thread only with no job in flight.
        private JobHandle m_JobHandle;
        private NativeParallelHashMap<Entity, Entity> m_JobOrders;   // coach -> its new target, Null = remove it
        private NativeParallelHashSet<Entity> m_JobOut;              // coaches that leave the traffic
        private NativeList<CoachRow> m_JobRows;

        private int m_CostTicks;
        private double m_CostSumMs, m_CostMaxMs;
        private bool m_CostLogged;

        internal List<BusView> Views { get; } = new List<BusView>(2);

        private struct CoachRow
        {
            public Entity Vehicle, Stop, Target;
            public bool AtEnd;
            public bool Stuck, NoPath;   // the game's marks for a vehicle it removes: in a jam, no road to its target
            public bool Out;             // it waits for room beside the road
            public bool Ring;            // it waits for a vehicle that waits for it
            public bool RingAhead;       // the ring is ahead of it
            public int Chain;            // blocked vehicles ahead, up to MaxChain
            public float DrivenM;
            public float3 At;
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            // FIRSTSYNC (tools/check-first-sync.js): take here each type that an update takes later. The first take of a type in an update
            // completes every job of every type this system uses (SystemState.AddReaderWriter), once per game (191 ms on a 1M city at 4 cores).
            GetComponentLookup<CarCurrentLane>(isReadOnly: false);
            GetComponentLookup<PathOwner>(isReadOnly: false);
            GetComponentLookup<Target>(isReadOnly: false);
            GetComponentLookup<Blocker>(isReadOnly: true);
            GetComponentLookup<Controller>(isReadOnly: true);
            GetComponentLookup<Odometer>(isReadOnly: true);
            GetComponentLookup<Curve>(isReadOnly: true);
            m_SimulationSystem = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            m_SkiDays = World.GetOrCreateSystemManaged<SkiDaySystem>();
            m_Riders = World.GetOrCreateSystemManaged<SkiRiderSystem>();
            m_Daylight = World.GetOrCreateSystemManaged<SkiDaylightSystem>();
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
            m_CityDepots = GetEntityQuery(ComponentType.ReadOnly<Game.Buildings.TransportDepot>(), ComponentType.ReadOnly<PrefabRef>());
            m_Catalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_ProbeArchetype = EntityManager.CreateArchetype(ComponentType.ReadWrite<PathInformation>(), ComponentType.ReadWrite<PathElement>(),
                ComponentType.ReadWrite<LivePath>());
            m_Random = new Unity.Mathematics.Random(0x5B05C0ACu);
            m_JobOrders = new NativeParallelHashMap<Entity, Entity>(4, Allocator.Persistent);
            m_JobOut = new NativeParallelHashSet<Entity>(4, Allocator.Persistent);
            m_JobRows = new NativeList<CoachRow>(4, Allocator.Persistent);
            Mod.Log.Info($"{nameof(SkiCoachSystem)} created");
        }

        protected override void OnDestroy()
        {
            m_JobHandle.Complete();
            m_JobOrders.Dispose();
            m_JobOut.Dispose();
            m_JobRows.Dispose();
            base.OnDestroy();
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            m_JobHandle.Complete();
            m_JobInFlight = false;
            DropProbes();
        }

        /// <summary>Destroys every pending road search before a load. A probe has no PrefabRef, so the load's ClearSystem keeps it
        /// (ClearSystem.cs:23-51). The stops' memory holds the only references. Without this, each load would leak one entity per
        /// pending probe.</summary>
        private void DropProbes()
        {
            int dropped = 0;
            foreach (Stop stop in m_Stops.Values)
                dropped += DropProbe(stop) ? 1 : 0;
            m_Stops.Clear();
            if (dropped > 0)
                Mod.Log.Info($"Coach [probe] {dropped} pending road probe(s) destroyed before the load");
        }

        private bool DropProbe(Stop stop)
        {
            bool there = stop.Probe != Entity.Null && EntityManager.Exists(stop.Probe);
            if (there)
                EntityManager.DestroyEntity(stop.Probe);
            stop.Probe = Entity.Null;
            return there;
        }

        /// <summary>TransportCarAISystem's interval (engine notes: the stand).</summary>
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
            m_StopPrefab = Entity.Null;
            m_OffsetLogged = false;
            m_CleanupLeft = PerfScaleRules.CoachCleanupTicks;   // the save's coaches: seen by the job at least this often
            m_Spawns = 0;
            m_Rides = 0;
            m_Lost = 0;
            m_JamLines = 0;
            m_Tick = 0;
            m_Stops.Clear();
            m_Coaches.Clear();
            Views.Clear();
            m_Offers.Clear();
            m_CostTicks = 0;
            m_CostSumMs = 0;
            m_CostMaxMs = 0;
            m_CostLogged = false;
            if (m_Armed)
                DropCityDepotParts();
        }

        /// <summary>A save of a 1.2 test build holds stops that were also bus depots of the city. The prefab has no depot numbers any more, and the
        /// game reads them unchecked for each building with a TransportDepot (TransportPathfindSetup, 1.7.0f1). So the two parts go before the
        /// first tick. The buses such a stop sent out drive home and the game removes them. OwnedVehicle and Efficiency are the building's own.</summary>
        private void DropCityDepotParts()
        {
            if (m_CityDepots.IsEmptyIgnoreFilter)
                return;
            Entity prefab = m_Catalog.EntityOf(SkiCatalog.Names.BusDepot);
            int dropped = 0;
            using (NativeArray<Entity> depots = m_CityDepots.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < depots.Length; i++)
                {
                    if (prefab == Entity.Null || EntityManager.GetComponentData<PrefabRef>(depots[i]).m_Prefab != prefab)
                        continue;
                    EntityManager.RemoveComponent<Game.Buildings.TransportDepot>(depots[i]);
                    if (EntityManager.HasBuffer<ServiceDispatch>(depots[i]))
                        EntityManager.RemoveComponent<ServiceDispatch>(depots[i]);
                    dropped++;
                }
            }
            if (dropped > 0)
                Mod.Log.Info($"SkiBus [load] {dropped} Ski Bus Stop(s) of a test save were bus depots of the city; they supply no city buses any more");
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
            uint frame = m_SimulationSystem.frameIndex;
            // Last tick's job: its wait on that tick's navigation ended long ago, so this does not wait.
            bool haveRows = m_JobInFlight;
            if (m_JobInFlight)
            {
                m_JobHandle.Complete();
                m_JobInFlight = false;
                ReadRows(frame);
            }
            if (!m_OffsetLogged)
            {
                m_OffsetLogged = true;
                SkiLog.Armed("Coach [armed]", $"Coach [armed] frame mod 16 = {frame & 15}, TransportCarAISystem's offset is 1");
            }

            int working = ReadStops(frame);
            // m_VehicleQuery matches every bus of the city, so it never empties. The job runs while a stop works or a coach is known, and for
            // CoachCleanupTicks ticks after (a load starts the count, so the save's coaches are seen, and a coach that stands is held from the
            // first tick on). A city without a stop schedules nothing over its public transport.
            if (!PerfScaleRules.CoachJobRuns(working, m_Coaches.Count, m_CleanupLeft, out m_CleanupLeft))
            {
                if (Views.Count > 0)
                    TellPeople(frame, 0.0);
                return false;
            }

            m_JobOrders.Clear();
            m_JobOut.Clear();
            if (haveRows)
            {
                double hour = SkiDayRules.HourOf(m_Time.normalizedTime);
                NewDay(hour);
                GiveOrders(frame, hour);
                // The spawns need last tick's list of coaches: without one, a coach loaded from the save would get a twin.
                TendSpawns(frame, hour);
                TellPeople(frame, hour);
            }
            ScheduleTendCoaches();
            return true;
        }

        /// <summary>The stops of the last ski-day pass, with today's hours. Returns how many work.</summary>
        private int ReadStops(uint frame)
        {
            foreach (Stop stop in m_Stops.Values)
                stop.Working = false;
            m_SkiDays.CopyDepots(m_Views);
            if (m_Views.Count == 0)
                return 0;
            int working = 0;
            Daylight today = m_Daylight.Today;
            double dayClose = m_Daylight.DayClose, opens = dayClose > 0.0 ? DaylightRules.DayOpenHour(today) : SkiDayRules.LiftsOpenHour;
            for (int i = 0; i < m_Views.Count; i++)
            {
                SkiDaySystem.DepotView view = m_Views[i];
                // The views date from the last ski-day pass: a building removed since then is gone already.
                if (!SkiBusRules.IsBilled(view.Verdict) || !Alive(view.Depot))
                    continue;
                if (!m_Stops.TryGetValue(view.Depot, out Stop stop))
                    m_Stops[view.Depot] = stop = new Stop { Entity = view.Depot, RanUp = SkiDayRules.HourOf(m_Time.normalizedTime) >= SkiBusRideRules.MorningEnds };
                Entity end = EndOf(stop, view, frame);
                if (end != stop.End && end != Entity.Null)
                {
                    float2 xz = Place(end).m_Position.xz;
                    if (stop.End != Entity.Null && SkiDayRules.DistanceXZ(xz, stop.EndXz) > SameEndM)
                        stop.Times = default;
                    stop.EndXz = xz;
                }
                stop.End = end;
                stop.Working = end != Entity.Null;
                stop.Known = view.ScoreKnown;
                stop.Sign = view.Sign;
                stop.Closes = SkiDayRules.CloseHourOf(view.NightRunOpen, dayClose);
                stop.Day = SkiBusRideRules.DayOf(view.AreaOpen, opens, stop.Closes, stop.Times);
                stop.TooFar = view.AreaOpen && !stop.Day.Runs && stop.Times.Known && dayClose > 0.0;
                if (!stop.Working)
                    continue;
                working++;
                SayState(stop, view.AreaOpen);
            }
            return working;
        }

        /// <summary>At midnight. A stop whose rides are too long for a day goes back toward the road search's guess.</summary>
        private void NewDay(double hour)
        {
            foreach (Stop stop in m_Stops.Values)
            {
                if (hour < stop.LastHour)
                {
                    stop.RanUp = false;
                    if (stop.TooFar)
                        stop.Times = SkiBusRideRules.Relax(stop.Times, stop.FirstTimes);
                }
                stop.LastHour = hour;
            }
        }

        private SkiBusRideRules.People PeopleOf(Stop stop)
        {
            m_Riders.BusPeople(stop.Entity, out int waiting, out int coming, out int aboard);
            return new SkiBusRideRules.People { Waiting = waiting, Coming = coming, Aboard = aboard, Seats = m_Seats, Asking = m_SkiDays.BusAsking(stop.Entity) };
        }

        /// <summary>After the orders: each stop's next run for the planning, and where its coach is for the people who wait or ride.</summary>
        private void TellPeople(uint frame, double hour)
        {
            Views.Clear();
            m_Offers.Clear();
            foreach (Stop stop in m_Stops.Values)
            {
                if (!stop.Working || !stop.Known || !stop.Times.Known)
                    continue;
                Coach its = null;
                foreach (Coach coach in m_Coaches.Values)
                    if (coach.Stop == stop.Entity && !coach.Removed && (its == null || coach.Vehicle.Index < its.Vehicle.Index))
                        its = coach;
                bool toStop = its != null && its.Target == its.Stop;
                SkiBusPlanRules.At at = its == null ? SkiBusPlanRules.At.None
                    : its.AtEnd ? toStop ? SkiBusPlanRules.At.Stop : SkiBusPlanRules.At.Hill : toStop ? SkiBusPlanRules.At.Down : SkiBusPlanRules.At.Up;
                double since = its == null ? hour : hour - (frame - its.Since) / SkiDayRules.FramesPerHour;
                SkiBusRideRules.People people = PeopleOf(stop);
                int seats = m_Seats - people.Waiting - people.Coming - (at == SkiBusPlanRules.At.Stop ? people.Aboard : 0);
                SkiBusPlanRules.Offer offer = SkiBusPlanRules.OfferOf(stop.Day, stop.Times, hour, at, since, seats);
                Entity lodge = stop.HillEnd.Kind == SkiBusRules.CoachEndKind.OtherLodge ? stop.HillEnd.Fallback : stop.HillEnd.Hill;
                m_Offers.Add(new SkiDaySystem.BusStop
                {
                    Stop = stop.Entity, Sign = stop.Sign, Xz = Place(stop.Entity).m_Position.xz, EndXz = stop.EndXz, Offer = offer, Closes = stop.Closes,
                });
                Views.Add(new BusView
                {
                    Stop = stop.Entity, Coach = its?.Vehicle ?? Entity.Null, Sign = stop.Sign, Lodge = lodge, LodgeXz = Place(lodge).m_Position.xz, Open = offer.Runs,
                    AtStop = at == SkiBusPlanRules.At.Stop, AtHill = at == SkiBusPlanRules.At.Hill, LodgeHasRoad = stop.HillEnd.Kind != SkiBusRules.CoachEndKind.RoadNearHill,
                    Seats = m_Seats,
                });
            }
            m_SkiDays.SetBusOffers(m_Offers);
        }

        /// <summary>One line when a stop's day changes: it runs, or why not.</summary>
        private static void SayState(Stop stop, bool areaOpen)
        {
            if (!stop.Known || !stop.Times.Known)
                return;
            string state = stop.Day.Runs ? "runs" : !areaOpen ? "no coach: no trail of its ski area is open"
                : "no coach today: a first ride would not reach the hill 2 hours before the lifts close";
            if (state == stop.State)
                return;
            stop.State = state;
            Mod.Log.Info($"SkiBus [stop] {SkiLog.Ent(stop.Entity)} {state}; {PlanText(stop)}");
        }

        private static string PlanText(Stop stop)
        {
            SkiBusRideRules.RideTimes t = stop.Times;
            return $"first coach from the hill {SkiBusRideRules.Clock(stop.Day.Start)}, from the stop {SkiBusRideRules.Clock(stop.Day.FirstLeave)}, last coach from the hill " +
                   $"{SkiBusRideRules.Clock(stop.Day.LastBus)}; ride up {t.UpMorning:F1} h (later {t.UpLater:F1} h), down {t.DownMorning:F1} h (later {t.DownLater:F1} h, from {SkiBusRideRules.Clock(SkiBusRideRules.HomeFrom)} home {t.Home:F1} h, from {SkiBusRideRules.Clock(SkiBusRideRules.NightFrom)} {t.Night:F1} h)";
        }

        private void ScheduleTendCoaches()
        {
            m_JobRows.Clear();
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
                Blockers = GetComponentLookup<Blocker>(isReadOnly: true),
                Controllers = GetComponentLookup<Controller>(isReadOnly: true),
                Odometers = GetComponentLookup<Odometer>(isReadOnly: true),
                Curves = GetComponentLookup<Curve>(isReadOnly: true),
                Orders = m_JobOrders,
                Out = m_JobOut,
                Rows = m_JobRows,
                Commands = m_Barrier.CreateCommandBuffer(),
                BusPrefab = m_BusPrefab,
                StopPrefab = m_StopPrefab,
            }.Schedule(JobHandle.CombineDependencies(Dependency, chunksHandle));
            chunks.Dispose(m_JobHandle);
            m_Barrier.AddJobHandleForProducer(m_JobHandle);
            Dependency = m_JobHandle;
            m_JobInFlight = true;
        }

        /// <summary>Holds each coach that stands, carries out the orders and writes down where every coach is. One worker, after the frame's
        /// navigation and before the AI tick: the system's Dependency and the Lookups below put it there.</summary>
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
            [ReadOnly] public ComponentLookup<Blocker> Blockers;
            [ReadOnly] public ComponentLookup<Controller> Controllers;
            [ReadOnly] public ComponentLookup<Odometer> Odometers;
            [ReadOnly] public ComponentLookup<Curve> Curves;
            [ReadOnly] public NativeParallelHashMap<Entity, Entity> Orders;
            [ReadOnly] public NativeParallelHashSet<Entity> Out;
            public NativeList<CoachRow> Rows;
            public EntityCommandBuffer Commands;
            public Entity BusPrefab, StopPrefab;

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

            private void TendOne(Entity vehicle, Entity stop)
            {
                bool stopGone = !PrefabRefs.HasComponent(stop) || DeletedTags.HasComponent(stop);
                if (!stopGone && PrefabRefs[stop].m_Prefab != StopPrefab)
                    return;   // vanilla's traffic filler
                bool ordered = Orders.TryGetValue(vehicle, out Entity to);
                if (stopGone || ordered && to == Entity.Null)
                {
                    Commands.AddComponent<Deleted>(vehicle);
                    return;
                }

                Target target = Targets[vehicle];
                CarCurrentLane lane = Lanes[vehicle];
                PathOwner path = Paths[vehicle];
                bool arrived = VehicleUtils.PathEndReached(lane) && (path.m_State & (PathFlags.Pending | PathFlags.Obsolete)) == 0;
                if (ordered)
                {
                    // What SetupPathfind clears when the AI looks for the new path in this same frame. EndReached goes too: with it, the coach would
                    // count as arrived as soon as the last lane of the new path comes up.
                    VehicleUtils.SetTarget(ref path, ref target, to);
                    lane.m_LaneFlags &= ~(Game.Vehicles.CarLaneFlags.EndOfPath | Game.Vehicles.CarLaneFlags.EndReached);
                    Paths[vehicle] = path;
                    Targets[vehicle] = target;
                    Lanes[vehicle] = lane;
                    arrived = false;
                }
                else if (arrived)
                {
                    // The stand. The AI deletes a dummy whose path end is reached (TransportCarAISystem.cs:366-397). The navigation sets the
                    // flag again on its next tick, as the path has no element left.
                    lane.m_LaneFlags &= ~Game.Vehicles.CarLaneFlags.EndOfPath;
                    Lanes[vehicle] = lane;
                }
                else if (Out.Contains(vehicle) && lane.m_Lane != Entity.Null && (lane.m_LaneFlags & NoRoadLane) == 0)
                {
                    // How the game lets a car onto a full road: with ResetSpeed the AI adds Unspawned in this frame, other cars drive on as if it
                    // were not there, and the navigation ends it after 10 m of driving (CarNavigationSystem.UpdateNavigationTarget).
                    lane.m_LaneFlags |= Game.Vehicles.CarLaneFlags.ResetSpeed;
                    lane.m_Distance = 0f;
                    lane.m_Duration = 0f;
                    Lanes[vehicle] = lane;
                }
                var row = new CoachRow
                {
                    Vehicle = vehicle, Stop = stop, Target = target.m_Target, AtEnd = arrived,
                    Stuck = (path.m_State & PathFlags.Stuck) != 0, NoPath = (path.m_State & PathFlags.Failed) != 0,
                    Out = (lane.m_LaneFlags & Game.Vehicles.CarLaneFlags.ResetSpeed) != 0,
                    DrivenM = Odometers.TryGetComponent(vehicle, out Odometer odometer) ? odometer.m_Distance : 0f,
                    At = Curves.TryGetComponent(lane.m_Lane, out Curve curve) ? MathUtils.Position(curve.m_Bezier, lane.m_CurvePosition.x) : default,
                };
                if (row.Stuck)
                {
                    // The AI removes a dummy with this mark at once (TransportCarAISystem.cs:352-363). It stands in a queue: it waits.
                    path.m_State &= ~PathFlags.Stuck;
                    Paths[vehicle] = path;
                }
                if (!arrived && !row.Out)
                    ReadQueue(vehicle, ref row);
                Rows.Add(row);
            }

            private const Game.Vehicles.CarLaneFlags NoRoadLane = Game.Vehicles.CarLaneFlags.Connection | Game.Vehicles.CarLaneFlags.TransformTarget |
                                                                  Game.Vehicles.CarLaneFlags.ParkingSpace | Game.Vehicles.CarLaneFlags.Area;

            /// <summary>Who the coach waits for, who that one waits for, and so on (StuckMovingObjectSystem.IsBlocked). A ring that the coach is not
            /// part of is found with a mark that moves up at each power of two.</summary>
            private void ReadQueue(Entity vehicle, ref CoachRow row)
            {
                Entity at = vehicle, mark = Entity.Null;
                while (row.Chain < MaxChain && Blockers.TryGetComponent(at, out Blocker blocker) && blocker.m_Blocker != Entity.Null &&
                       blocker.m_Type != BlockerType.Temporary && blocker.m_MaxSpeed < 6)
                {
                    at = Controllers.TryGetComponent(blocker.m_Blocker, out Controller controller) ? controller.m_Controller : blocker.m_Blocker;
                    row.Ring = at == vehicle;
                    row.RingAhead = at == mark;
                    if (row.Ring || row.RingAhead)
                        return;
                    row.Chain++;
                    if (math.ispow2(row.Chain))
                        mark = at;
                }
            }
        }

        // ---------------------------------------------------------------- the coaches

        /// <summary>The job's rows into m_Coaches: arrivals, and coaches that are gone without an order.</summary>
        private void ReadRows(uint frame)
        {
            m_Tick++;
            foreach (Stop stop in m_Stops.Values)
                stop.HasCoach = false;
            for (int i = 0; i < m_JobRows.Length; i++)
            {
                CoachRow row = m_JobRows[i];
                m_Stops.TryGetValue(row.Stop, out Stop stop);
                if (!m_Coaches.TryGetValue(row.Vehicle, out Coach coach))
                {
                    m_Coaches[row.Vehicle] = coach = new Coach { Vehicle = row.Vehicle, Stop = row.Stop, Target = row.Target, Since = frame };
                    if (stop != null && stop.Spawned)
                    {
                        stop.Spawned = false;
                        coach.Since = stop.SpawnFrame;
                        coach.LeftHour = stop.SpawnHour;
                        coach.LastToCome = IsByDay(stop, stop.SpawnHour);
                    }
                    else
                        coach.AtEnd = row.AtEnd;   // a load: it came before that, no ride of this session
                }
                coach.Seen = m_Tick;
                if (coach.Target != row.Target)
                {
                    coach.Target = row.Target;
                    coach.AtEnd = false;
                }
                if (stop != null)
                    stop.HasCoach = true;
                ReadJam(coach, row, frame);
                coach.Row = row;
                if (row.AtEnd && !coach.AtEnd)
                    Arrived(coach, stop, frame);
            }

            m_Gone.Clear();
            foreach (Coach coach in m_Coaches.Values)
                if (coach.Seen != m_Tick)
                    m_Gone.Add(coach.Vehicle);
            foreach (Entity vehicle in m_Gone)
            {
                Coach coach = m_Coaches[vehicle];
                m_Coaches.Remove(vehicle);
                if (coach.Removed)
                    continue;
                if (!Alive(coach.Stop))
                {
                    Mod.Log.Info($"SkiBus [removed] bus {SkiLog.Ent(vehicle)}: its stop {SkiLog.Ent(coach.Stop)} is gone");
                    continue;
                }
                double hours = (frame - coach.Since) / SkiDayRules.FramesPerHour;
                if (!coach.AtEnd && !double.IsNaN(coach.LeftHour) && m_Stops.TryGetValue(coach.Stop, out Stop its) && its.Times.Known)
                    its.Times = SkiBusRideRules.AtLeast(its.Times, coach.Target != coach.Stop, coach.LeftHour, hours);
                m_Lost++;
                if (m_Lost <= 8 || m_Lost % 50 == 0)
                    Mod.Log.Warn($"SkiBus [lost] {Who(coach)}: gone {(coach.AtEnd ? "while it stood" : $"on the way {Way(coach)}")} without an order, {hours:F1} h after it {(coach.AtEnd ? "came" : "left")}; " +
                                 $"last seen at {PlaceText(coach)}, {(coach.Row.NoPath ? "it had no road to its target" : coach.Row.Stuck ? "in a jam" : "no jam and no missing road seen")}; " +
                                 $"{m_Lost} since the load. The next ride that is due makes a new one");
            }
        }

        private static string Who(Coach coach) => $"stop {SkiLog.Ent(coach.Stop)}, bus {SkiLog.Ent(coach.Vehicle)}";

        private static string PlaceText(Coach coach) => $"({coach.Row.At.x:F0}, {coach.Row.At.z:F0})";

        /// <summary>How long the coach stands and how long it has been part of a ring, and the lines of a jam: kept on the road, back on the road.</summary>
        private void ReadJam(Coach coach, in CoachRow row, uint frame)
        {
            if (row.AtEnd || coach.StillSince == 0 || math.abs(row.DrivenM - coach.StillFromM) >= SkiBusRideRules.StillM)
            {
                coach.StillFromM = row.DrivenM;
                coach.StillSince = frame;
            }
            coach.RingSince = !row.Ring ? 0 : coach.RingSince == 0 ? frame : coach.RingSince;
            if (coach.InJam && math.abs(row.DrivenM - coach.JamFromM) >= JamOverM)
                coach.InJam = false;
            if (coach.Leaving && row.Out)
            {
                coach.Leaving = false;
                coach.Out = true;
                SayJam(coach, $"it leaves the traffic until there is room to drive on, after {StillHours(coach, frame):F1} h without moving; {QueueText(coach.Row)}");
            }
            else if (coach.Out && !row.Out)
            {
                coach.Out = false;
                coach.Row = row;
                SayJam(coach, "back on the road");
            }
            if (!row.Stuck || coach.InJam || row.Out)
                return;
            coach.InJam = true;
            coach.JamFromM = row.DrivenM;
            coach.Jams++;
            coach.Row = row;
            SayJam(coach, $"the game wants to remove it from a queue, it stays; {QueueText(row)}");
        }

        private static string QueueText(in CoachRow row) => $"{row.Chain}{(row.Chain >= MaxChain ? " or more" : "")} blocked vehicles ahead, ring {(row.Ring ? "yes" : row.RingAhead ? "yes, ahead of it" : "no")}";

        private void SayJam(Coach coach, string what)
        {
            m_JamLines++;
            if (m_JamLines <= 40 || m_JamLines % 50 == 0)
                Mod.Log.Info($"SkiBus [jam] {Who(coach)}: {SkiBusRideRules.Clock(SkiDayRules.HourOf(m_Time.normalizedTime))}, on the way {Way(coach)} at {PlaceText(coach)}: {what}");
        }

        /// <summary>A coach in a ring, or one that has not moved for an hour, leaves the traffic. It is the same coach on the same ride: it goes
        /// on from there when there is room (the job's ResetSpeed).</summary>
        private void TendJam(Coach coach, uint frame)
        {
            double ring = coach.RingSince == 0 ? 0.0 : (frame - coach.RingSince) / SkiDayRules.FramesPerHour;
            coach.Leaving = !coach.Row.Out && !coach.Row.NoPath && SkiBusRideRules.LeavesTraffic(ring, StillHours(coach, frame));
            if (coach.Leaving)
                m_JobOut.Add(coach.Vehicle);
        }

        private static double StillHours(Coach coach, uint frame) => (frame - coach.StillSince) / SkiDayRules.FramesPerHour;

        private static string Way(Coach coach) => coach.Target == coach.Stop ? "down" : "up";

        /// <summary>One line per ride, and the ride teaches the timetable.</summary>
        private void Arrived(Coach coach, Stop stop, uint frame)
        {
            coach.AtEnd = true;
            double hours = (frame - coach.Since) / SkiDayRules.FramesPerHour, hour = SkiDayRules.HourOf(m_Time.normalizedTime);
            bool up = coach.Target != coach.Stop, known = !double.IsNaN(coach.LeftHour);
            coach.Since = frame;
            m_Rides++;
            string expected = "";
            if (known && stop != null && stop.Times.Known)
            {
                double was = up ? stop.Times.Up(coach.LeftHour) : stop.Times.Down(coach.LeftHour);
                expected = $", expected {was:F1} h";
                stop.Times = SkiBusRideRules.Learn(stop.Times, up, coach.LeftHour, hours);
            }
            Mod.Log.Info($"SkiBus [run] stop {SkiLog.Ent(coach.Stop)}, bus {SkiLog.Ent(coach.Vehicle)}: {(up ? "up to" : "down from the hill to")} {SkiLog.Ent(coach.Target)}, " +
                         (known ? $"left {SkiBusRideRules.Clock(coach.LeftHour)}, arrived {SkiBusRideRules.Clock(hour)}, {hours:F1} h{expected}" : $"left before the load, arrived {SkiBusRideRules.Clock(hour)}") +
                         (coach.Jams > 0 ? $", {coach.Jams} jam(s)" : "") + PeopleText(coach, up));
            coach.Jams = 0;
        }

        private string PeopleText(Coach coach, bool up)
        {
            if (!up)
                return ", empty";
            m_Riders.BusPeople(coach.Stop, out _, out _, out int aboard);
            return $", {aboard} people" + (aboard > 0 ? $", the longest wait at the stop {m_Riders.TakeBusWait(coach.Stop):F1} h" : "");
        }

        /// <summary>What each coach does next (SkiBusRideRules.AtStop / AtHill). A coach on the road drives on.</summary>
        private void GiveOrders(uint frame, double hour)
        {
            if (m_Riders.IsAdopting)
                return;
            foreach (Coach coach in m_Coaches.Values)
            {
                m_Stops.TryGetValue(coach.Stop, out Stop stop);
                if (stop == null || !stop.Working)
                {
                    if (++coach.NoStop >= NoStopTicks)
                        Remove(coach, "its stop does not work");
                    continue;
                }
                coach.NoStop = 0;
                if (IsTwin(coach))
                {
                    Remove(coach, "the stop has another one");
                    continue;
                }
                if (!coach.AtEnd)
                    TendJam(coach, frame);
                if (!coach.AtEnd || !stop.Known || !stop.Times.Known)
                    continue;
                double stood = (frame - coach.Since) / SkiDayRules.FramesPerHour;
                bool atStop = coach.Target == coach.Stop;
                SkiBusRideRules.People people = PeopleOf(stop);
                if (!atStop && people.Aboard > 0)
                    continue;   // they are getting off
                Order order = atStop
                    ? SkiBusRideRules.AtStop(stop.Day, stop.Times, hour, stood, people)
                    : SkiBusRideRules.AtHill(stop.Day, stop.Times, hour, stood, EntityManager.HasComponent<Transform>(coach.Target), coach.LastToCome, people.Any);
                if (order == Order.Remove)
                    Remove(coach, "no more rides now, it leaves the hill");
                if (order != Order.Go)
                    continue;
                stop.RanUp |= atStop && IsByDay(stop, hour);
                coach.Target = atStop ? stop.End : coach.Stop;
                coach.AtEnd = false;
                coach.Since = frame;
                coach.LeftHour = hour;
                coach.LastToCome = IsByDay(stop, hour) || atStop && coach.LastToCome;   // late from the stop: still the last coach
                Give(coach.Vehicle, coach.Target);
            }
        }

        private static bool IsByDay(Stop stop, double hour) => stop.Day.Runs && hour >= stop.Day.Start && hour < stop.Day.LastBus;

        /// <summary>Of two coaches with the same stop the one with the higher index goes.</summary>
        private bool IsTwin(Coach coach)
        {
            foreach (Coach other in m_Coaches.Values)
                if (other.Stop == coach.Stop && other.Vehicle.Index < coach.Vehicle.Index)
                    return true;
            return false;
        }

        private void Remove(Coach coach, string why)
        {
            if (!coach.Removed)
                Mod.Log.Info($"SkiBus [removed] stop {SkiLog.Ent(coach.Stop)}, bus {SkiLog.Ent(coach.Vehicle)}: {why}");
            coach.Removed = true;
            Give(coach.Vehicle, Entity.Null);
        }

        private void Give(Entity vehicle, Entity to) => m_JobOrders[vehicle] = to;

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
                         $"{m_Stops.Count} stop(s), {m_Spawns} spawn(s), {m_Rides} ride(s) since the load");
        }

        // ---------------------------------------------------------------- a new coach

        /// <summary>A working stop whose ride times are unknown, or whose coach is missing at an hour that needs one: a road search first, the
        /// vehicle on its answer. Vanilla never makes a vehicle before its path.</summary>
        private void TendSpawns(uint frame, double hour)
        {
            m_Gone.Clear();
            foreach (Stop stop in m_Stops.Values)
            {
                if (!stop.Working)
                {
                    DropProbe(stop);
                    if (!Alive(stop.Entity))
                        m_Gone.Add(stop.Entity);
                    continue;
                }
                if (stop.Probe != Entity.Null)
                    FinishProbe(stop, frame, hour);
                else if (frame >= stop.RetryFrame && (!stop.Times.Known || IsDue(stop, hour)))
                    StartProbe(stop, frame);
            }
            foreach (Entity gone in m_Gone)
                m_Stops.Remove(gone);
        }

        private bool IsDue(Stop stop, double hour) => !stop.HasCoach && stop.Known && SkiBusRideRules.Due(stop.Day, stop.Times, hour, stop.RanUp, PeopleOf(stop).Any);

        private void StartProbe(Stop stop, uint frame)
        {
            stop.ProbeFrame = frame;
            stop.ProbeEnd = stop.End;
            using (NativeArray<Entity> created = new NativeArray<Entity>(1, Allocator.Temp))
            {
                EntityManager.CreateEntity(m_ProbeArchetype, created);   // the single-entity overload needs ReadOnlySpan, absent from this target
                stop.Probe = created[0];
            }
            EntityManager.SetComponentData(stop.Probe, new PathInformation { m_State = PathFlags.Pending });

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
            SetupQueueTarget origin = new SetupQueueTarget { m_Type = SetupTargetType.CurrentLocation, m_Methods = methods, m_RoadTypes = RoadTypes.Car, m_Entity = stop.End };
            SetupQueueTarget destination = new SetupQueueTarget { m_Type = SetupTargetType.CurrentLocation, m_Methods = methods, m_RoadTypes = RoadTypes.Car, m_Entity = stop.Entity };
            m_PathfindSetup.GetQueue(this, 64).Enqueue(new SetupQueueItem(stop.Probe, parameters, origin, destination));
        }

        private void FinishProbe(Stop stop, uint frame, double hour)
        {
            if (!EntityManager.Exists(stop.Probe))
            {
                stop.Probe = Entity.Null;
                return;
            }
            PathInformation info = EntityManager.GetComponentData<PathInformation>(stop.Probe);
            if ((info.m_State & PathFlags.Pending) != 0)
            {
                if (frame - stop.ProbeFrame < ProbeTimeoutFrames)
                    return;
                Mod.Log.Warn($"Coach [probe] stop {SkiLog.Ent(stop.Entity)}: no answer after {ProbeTimeoutFrames} frames, trying again");
            }
            else if (info.m_Origin != Entity.Null)
            {
                stop.NoRoadLogged = false;
                if (!stop.Times.Known)
                {
                    stop.Times = stop.FirstTimes = SkiBusRideRules.FromRoad(info.m_Duration);   // today's hours follow on the next tick, and the coach after them
                    Mod.Log.Info($"SkiBus [road] stop {SkiLog.Ent(stop.Entity)}: {info.m_Distance:F0} m from the hill, {info.m_Duration:F0} s by the pathfinder; end {EndText(stop)}");
                }
                else if (stop.ProbeEnd == stop.End && IsDue(stop, hour))
                {
                    Spawn(stop, frame, hour, info);
                }
            }
            else
            {
                stop.RetryFrame = frame + NoRoadRetryFrames;
                if (!stop.NoRoadLogged)
                    Mod.Log.Info($"Coach [no road] stop {SkiLog.Ent(stop.Entity)}: no road from {SkiLog.Ent(stop.ProbeEnd)} to it, no coach; retries every {NoRoadRetryFrames} frames");
                stop.NoRoadLogged = true;
            }
            DropProbe(stop);
        }

        /// <summary>Same result as TransportVehicleSelectData.cs:168-177 plus TrafficSpawnerAISystem.cs:368-397, for the one prefab instead of a
        /// random bus. A lodge gives the start place through TripSource. A road edge has no Transform, so the coach keeps the one set here.</summary>
        private void Spawn(Stop stop, uint frame, double hour, in PathInformation info)
        {
            EntityCommandBuffer commands = m_Barrier.CreateCommandBuffer();
            Entity bus = commands.CreateEntity(EntityManager.GetComponentData<ObjectData>(m_BusPrefab).m_Archetype);
            commands.SetComponent(bus, Place(stop.End));
            commands.SetComponent(bus, new PrefabRef(m_BusPrefab));
            commands.SetComponent(bus, new PseudoRandomSeed(ref m_Random));
            commands.SetComponent(bus, new Game.Vehicles.PublicTransport { m_State = PublicTransportFlags.DummyTraffic });
            commands.SetComponent(bus, new Target(stop.Entity));
            commands.AddComponent(bus, new Owner(stop.Entity));
            commands.AddComponent(bus, new TripSource(stop.End));
            commands.AddComponent(bus, default(Unspawned));
            commands.AddComponent(bus, default(PassengerTransport));
            commands.AddComponent(bus, new Game.Routes.Color(CoachColor));
            DynamicBuffer<PathElement> path = commands.SetBuffer<PathElement>(bus);
            PathUtils.CopyPath(EntityManager.GetBuffer<PathElement>(stop.Probe), default(PathOwner), 0, path);
            commands.SetComponent(bus, new PathOwner(0, PathFlags.Updated));
            stop.RetryFrame = frame + SpawnGuardFrames;   // the barrier plays back at the end of this frame. The vehicle query sees it next tick
            stop.Spawned = true;
            stop.SpawnFrame = frame;
            stop.SpawnHour = hour;
            m_Spawns++;
            Mod.Log.Info($"Coach [spawn] stop {SkiLog.Ent(stop.Entity)}: {SkiBusRideRules.Clock(hour)} from {SkiLog.Ent(stop.End)}, {info.m_Distance:F0} m, {info.m_Duration:F0} s by the pathfinder; " +
                         $"{PlanText(stop)}; spawn {m_Spawns} since the load");
        }

        /// <summary>Where a coach starts at its hill end: the lodge, or the middle of the road edge.</summary>
        private Transform Place(Entity end)
        {
            if (EntityManager.TryGetComponent(end, out Transform at))
                return at;
            return EntityManager.TryGetComponent(end, out Curve curve) ? VehicleUtils.CalculateTransform(curve, 0.5f) : new Transform(default, quaternion.identity);
        }

        // ---------------------------------------------------------------- the hill end

        /// <summary>The stop's hill end (SkiBusRules.CoachEnd): the hill lodge with a road, else the road nearest it within CoachRoadRadiusM,
        /// else the nearest billed lodge with a road (the view's CoachLodge), else Null. Cached per stop: searched again when the hill lodge,
        /// its road or the fallback changes, when the road end is gone, and every RoadEndRefreshFrames. A change logs one Coach [end] line.</summary>
        private Entity EndOf(Stop stop, in SkiDaySystem.DepotView view, uint frame)
        {
            Entity hill = view.HillLodge != Entity.Null && Alive(view.HillLodge) ? view.HillLodge : Entity.Null;
            Entity fallback = view.CoachLodge != Entity.Null && Alive(view.CoachLodge) ? view.CoachLodge : Entity.Null;
            // our own lodge: its Building moves only when a road is built or removed (Modification4B), so the read-only lookup waits for no
            // simulation job (every tick, per working stop)
            m_BuildingRO.Update(this);
            bool hillRoad = hill != Entity.Null && m_BuildingRO.TryGetComponent(hill, out Building building) && building.m_RoadEdge != Entity.Null;
            HillEnd known = stop.HillEnd;
            bool fresh = known.Valid && known.Hill == hill && known.Fallback == fallback && known.HillRoad == hillRoad &&
                         frame - known.Frame < RoadEndRefreshFrames && (known.Kind != SkiBusRules.CoachEndKind.RoadNearHill || Alive(known.Edge));
            if (!fresh)
            {
                float distance = float.PositiveInfinity;
                Entity edge = hill != Entity.Null && !hillRoad ? NearestRoadEdge(hill, view.Depot, out distance) : Entity.Null;
                var next = new HillEnd
                {
                    Valid = true, HillRoad = hillRoad, Hill = hill, Fallback = fallback, DistanceM = distance, Frame = frame,
                    Kind = SkiBusRules.CoachEnd(hill != Entity.Null, hillRoad, distance, fallback != Entity.Null),
                };
                next.Edge = next.Kind == SkiBusRules.CoachEndKind.RoadNearHill ? edge : Entity.Null;
                bool changed = !known.Valid || known.Kind != next.Kind || known.Edge != next.Edge || known.Hill != hill || known.Fallback != fallback;
                stop.HillEnd = known = next;
                if (changed)
                    Mod.Log.Info($"Coach [end] stop {SkiLog.Ent(view.Depot)}: {EndText(stop)}");
            }
            switch (known.Kind)
            {
                case SkiBusRules.CoachEndKind.HillLodge: return hill;
                case SkiBusRules.CoachEndKind.RoadNearHill: return known.Edge;
                case SkiBusRules.CoachEndKind.OtherLodge: return fallback;
                default: return Entity.Null;
            }
        }

        /// <summary>The Coach [end] / SkiBus [road] wording of a stop's hill end.</summary>
        private static string EndText(Stop stop)
        {
            HillEnd end = stop.HillEnd;
            if (!end.Valid)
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
        /// a tunnel) with a car lane the coach can take (car road type, its size class, not forbidden, not a highway). The stop's own road
        /// edge is left out, so a hill lodge next to the stop never makes a coach that turns at its own door. The middle is where the
        /// pathfinder puts an edge target (PathfindTargetSeeker.AddSubLaneTargets, curve position 0.5). Main thread; the net search tree's
        /// writers are completed first (the SkiHazardSystem.Roads idiom). Null when none: <paramref name="distanceM"/> is then +inf.</summary>
        private Entity NearestRoadEdge(Entity hill, Entity stop, out float distanceM)
        {
            distanceM = float.PositiveInfinity;
            if (!EntityManager.TryGetComponent(hill, out Transform at))
                return Entity.Null;
            Entity own = EntityManager.TryGetComponent(stop, out Building stopBuilding) ? stopBuilding.m_RoadEdge : Entity.Null;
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

        /// <summary>The stop's and the coach's prefab from the prefab catalog's per-load cache (a PrefabID lookup, a name scan only when that
        /// misses). A walk over every building and car prefab by name costs one managed name read per prefab, and a large asset playset
        /// has tens of thousands of them.</summary>
        private bool ResolvePrefabs()
        {
            if (m_BusPrefab != Entity.Null)
                return true;
            m_StopPrefab = m_Catalog.EntityOf(SkiCatalog.Names.BusDepot);
            if (m_Catalog.TryGetPrefab(nameof(CarPrefab), BusPrefabName, out Entity bus, out PrefabBase _))
            {
                m_BusPrefab = bus;
                m_Seats = EntityManager.TryGetComponent(bus, out PublicTransportVehicleData seats) ? seats.m_PassengerCapacity : 0;
                return true;
            }
            m_Disabled = true;
            Mod.Log.Warn($"Coach [off] prefab {BusPrefabName} not found by the prefab catalog: no coach this session");
            return false;
        }

        private ComponentLookup<Building> m_BuildingRO;   // EndOf: the hill lodge's road edge

        private bool Alive(Entity entity) => EntityManager.Exists(entity) && !EntityManager.HasComponent<Deleted>(entity);

    }
}
