// The Ski Bus: one to four SkiCoachBus (Bus01 with a decal) per working Ski Bus Stop, in the fixed oxblood. A bus is made at the stop (NewBus.cs) or at
// the hill lodge, takes the people up, stands at the lodge, drives them home and spends the night at the stop.
// When: SkiBusRideRules for one, SkiBusFleetRules for more (Fleet.cs). Where they stand: Places.cs. The hub: Desk.cs. The people: SkiDaySystem.Bus.cs
// plans them by SetBusOffers, SkiRiderSystem.Bus.cs carries them by Views. It is DummyTraffic with the stop as Owner, on no line of the city.
// Phase: GameSimulation, UpdateBefore<SkiCoachSystem, TransportCarAISystem> (Mod.cs). Anchor AND interval (16) are load-bearing: the stand
// lands between the navigation and the AI tick of the same frame, else the game deletes a coach that has arrived.
// The vehicles are read in a job on the system's Dependency: on the main thread a read of a car's lane waits for the navigation jobs.
// Saved: how many buses a stop owns (SkiSetting.BusCount). Engine notes: EngineNotes/SkiCoachSystem.md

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
using Game.Notifications;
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
using Start = SkiResortMod.Systems.SkiBusFleetRules.Start;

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

        /// <summary>Ticks a coach stays without a working stop before it goes, once nobody sits in it: the list of stops is empty after a load until
        /// the first ski-day pass, and a road that is being rebuilt cuts the stop off for a moment.</summary>
        private const int NoStopTicks = 64;

        /// <summary>Ticks in the one `Coach [cost]` line of a load.</summary>
        private const int CostTicks = 256;

        /// <summary>Elapsed frames before a stop's road end is searched again (a new road may be nearer). A dead end edge, a new hill
        /// lodge or a new fallback lodge searches at once.</summary>
        private const uint RoadEndRefreshFrames = 16384;

        /// <summary>A new coach takes the people who wait at the hill during this time after it was made: it drives off at once.</summary>
        private const uint NewCoachFrames = 512;

        /// <summary>After a load, the stops without an answer by then are left out of StopsKnown. Longer than a road search, and shorter than the wait of
        /// a guest at a lodge for his stop (SkiRiderSystem.SeeksStop).</summary>
        private const uint StopsKnownFrames = 3072;

        /// <summary>The game counts a chain of blocked vehicles up to this length (StuckMovingObjectSystem.IsBlocked).</summary>
        private const int MaxChain = 100;

        /// <summary>A coach that has driven this far since its last jam line is out of that jam: the next one gets its own line.</summary>
        private const float JamOverM = 100f;

        /// <summary>A hill end that moves farther than this is another ride: its learned hours start again.</summary>
        private const float SameEndM = 300f;

        /// <summary>The stop palette's oxblood.</summary>
        private static readonly UnityEngine.Color32 CoachColor = new UnityEngine.Color32(112, 38, 36, 255);

        /// <summary>One stop's hill end, the inputs it was chosen from and when. Kind says which entity is the end. With a Station, Hill is the lodge next to it.</summary>
        private struct HillEnd
        {
            public bool Valid, HillRoad;
            public Entity Station, Hill, Fallback, Edge;
            public float DistanceM;
            public uint Frame;
            public SkiBusRules.CoachEndKind Kind;
        }

        /// <summary>A stop and its coaches, for the people (SkiRiderSystem.Bus.cs). As of the last tick.</summary>
        internal struct BusView
        {
            public Entity Stop, Sign, Lodge;   // Lodge: where the guests of this stop ski
            public Entity Home;        // the stop whose buses serve it (SkiCoachSystem.Route), itself with its own
            public Entity UpCoach;     // at the stop: the one that people get on. Null: none
            public int UpBay;          // at a station: the bay, from 0, of that one, or of the next one when it has its place. Else 0
            public Entity HomeCoach;   // at the hill: the one that takes people home. Null: none
            public Entity HomeStation; // the drop-off it stands at. Null: at the lodge, or it drives off at once
            public bool HomeBoards;    // more people may set out from the lodge for it
            public Entity DropOff;     // the station where the coaches of this stop end. Null: none
            public double WalkH;       // from there to the lodge on foot, hours
            public float2 LodgeXz;
            public bool Open;          // a run up is still to come today, or loads now
            public bool Late;          // its coach is on the way, but not in time
            public bool LodgeHasRoad;
            public bool Calls;         // the last coach goes home with everybody: the day of the others ends now
            public bool Drives;        // a coach comes for the people at the hill, now or later
            public bool Closed;        // no skiing: the area is closed, or the stop has not worked for a while
            public bool Settled;       // Closed and Closes are known (not yet after a load)
            public double Closes;      // the lifts, hours on the clock
            public int Seats, UpSeats; // UpSeats: of UpCoach, less those for people at the stops ahead of it (SkiBusFleetRules.SeatsHere)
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
            public float RoadM;      // the way down by the last road search
            public bool AnySide;     // no road leads to the lane at its curb: the search takes the other side of the street too
            public bool FromStreet;  // no road leads out of the bays of its drop-off: a new bus starts on the street in front
            public bool Spawned, HasCoach;
            public SkiBusFleetRules.Roads Roads;
            public bool ProbeUp;     // Probe is a search for the way up
            public int NewAt = -1;   // Spawned at the stop: the place where that bus stands. -1: it came from the hill
            public int InLodge;      // buses that have left the road at the hill, and start there again. Not saved
            public uint StartSince, StartTried;   // a new bus waits for vehicles on its place since then, 0 = no. The last look
            public int Stuck;        // buses in a jam (SkiBusRideRules.IsStuck)
            public bool LostDay;     // a jam has cost today's first run
            public bool FromHill;    // it has waited too long: until midnight a new bus begins at the hill
            public int Idle;         // ticks without working
            public bool AreaOpen;
            public bool RanUp;       // today's first run has left the stop
            public bool CarsCome;    // people come here by car today (SkiDaySystem.TryCarsToday): later runs wait for them
            public double LoadHour;  // the hour at which this session first saw it
            public bool FirstDay = true;   // no midnight since the load: RanUp may have to be read from the people
            public bool Powder;      // this morning is a powder day's: kept until midnight, so the first bus does not change its hour again
            public Entity Sign;
            public double Closes;    // the lifts of its area
            public bool TooFar;      // its area is open, but a first ride would come too late
            public double LastHour;
            public string State = "";
            public int Buses;        // how many it owns (SkiSetting.BusCount). 0 while it rides along
            public Stop Home;        // the stop whose buses serve it. Null: it has its own
            public Route Route;      // the stops that ride along with it. Null: none
            public double DirectH;   // the way between it and the hill without a call, by the road search. 0: not known
            public float DirectM;
            public readonly List<PathElement> Road = new List<PathElement>();   // of the last search between it and the hill, for the map
            public double WayH, WayHomeH;   // the way up and the way home with the calls that Times are for, by the road search
            public uint LegsAsked;   // a card asked what sharing costs, 0 = none did
            public uint Undecided;   // a new stop, since then without a route
            public Entity LoadsUp, LoadsHome;   // the coach that took people at each end at the last look
            public SkiBusPlanRules.Offer Offer; // what the people were told last
            public SkiBusPlanRules.Offer Loads; // the run of the bus that stands at the stop and takes people, with its own free seats
            public SkiBusBoard.Next NextUp = new SkiBusBoard.Next { Hour = -1.0 };     // for its own board and card. Hour -1: no run is planned, or nothing is known
            public SkiBusBoard.Next NextHome = new SkiBusBoard.Next { Hour = -1.0 };   // for the board of its drop-off
            public int Booked, Room;   // for the rows in the hub: who has a seat and is not aboard, and how many more may come today (SkiBusFleetRules.LeadOf)
            public Entity ComesNext;   // the bus on the way down that the people are offered. Null: another one
            public SkiBusBoard.Kept KeptUp, Kept;   // the hours that the two boards have named for the bus there. Not saved
        }

        /// <summary>One coach as the job last saw it.</summary>
        private sealed class Coach
        {
            public Entity Vehicle, Stop, Target;
            public bool AtEnd, Removed;           // AtEnd: it stands at its target, also at a stop on the way
            public bool Up, WayKnown;             // Up: to the hill, or it stands there. WayKnown false: a load did not say it yet (ReadWay)
            public bool Calls;                    // its target is a stop on the way
            public int Call;                      // the last of them, in the order of the route
            public uint RideSince;                // Since, but the calls are part of the ride
            public double DoneH;                  // the hours of this ride's roads and calls by the road search. NaN: not known
            public int CameWith;                  // aboard when it came to the call
            public int Shown = -1;                // the people aboard as the game shows them (TellGame)
            public string CallText;               // MeasureCall: it has left a call
            public uint NearSince;
            public float NearM, CallLeftM, LegFromM;
            public double PaceHm;
            public uint Since;                    // the frame it left, or the frame it arrived
            public double LeftHour = double.NaN;  // of the ride. NaN: it left before the load
            public bool New;                      // made at the hill, and that ride has not ended
            public uint Seen;
            public CoachRow Row;                  // the last thing the job saw
            public float StillFromM, JamFromM;    // odometer: where it stands, and where its last jam line was
            public uint StillSince, RingSince;    // RingSince 0: in no ring
            public bool InJam, Leaving, Out;      // Leaving: told to leave the traffic. Out: it waits for room beside the road
            public int Jams, Stops;               // on this ride. Stops: accidents and missing roads, such a ride teaches nothing
            public bool Crashed;
            public string Accident = "";
            public bool Replaced;                 // after an accident: the replacement stands on the road already
            public uint MissingSince;             // 0: the job sees it
            public uint NoRoadSince, RoadAgain;   // NoRoadSince 0: it has a road, or its first own search runs. RoadAgain 0: the game finds its road
            public Entity Probe;                  // its own road search, which no wreck stops (TendRoad)
            public uint ProbeFrame;
            public int Try;                       // which search of TendRoad is next
            public AccessLane Road;               // the last lane it drove on with a road ahead. Null: none since the load
            public float RoadY = float.NaN;       // the height there
            public List<Entity> Pieces;           // the road pieces around it, for the last searches
            public int Seated;                    // on this ride: how often it was put on another road piece
            public bool Past;                     // its road leads through a closed place: it drives there and waits
            public uint WreckSince;               // it waits before a wreck, 0: no
            public float RestM = float.NaN;       // to its target, as last known
            public int Place = NoPlaceYet;        // at its target (SkiCoachSystem.Places). -1: none is free
            public float3 Front = NoFront;        // of the building where it stands, when it came. NaN: it does not stand
            public Entity LeftMarker;             // of the place it left, Null for a building's own place
            public uint LoadsSince;               // it took over from another coach that took people here
            public float PaceM, NextPaceM;        // odometer at the two last marks
            public uint PaceAt, NextPaceAt;
            public bool CanDrive => !Crashed && MissingSince == 0 && NoRoadSince == 0 && WreckSince == 0;
        }

        private SimulationSystem m_SimulationSystem;
        private TimeSystem m_Time;
        private SkiDaySystem m_SkiDays;
        private SkiRiderSystem m_Riders;
        private SkiDaylightSystem m_Daylight;
        private PathfindSetupSystem m_PathfindSetup;
        private EndFrameBarrier m_Barrier;
        private IconCommandSystem m_Icons;
        private Game.Rendering.CameraUpdateSystem m_Camera;
        private PrefabSystem m_Prefabs;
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
        private Entity m_BusPrefab, m_StopPrefab, m_StationPrefab;   // StationPrefab Null: this game has none
        private bool m_Armed, m_Disabled, m_OffsetLogged, m_JobInFlight;
        private int m_Spawns, m_Rides, m_Lost, m_JamLines, m_RoadLines;
        private uint m_Tick, m_FirstFrame;
        private int m_CleanupLeft;   // job ticks left after the last working stop / coach (PerfScaleRules.CoachJobRuns)

        // The job's data: written on the main thread only with no job in flight.
        private JobHandle m_JobHandle;
        private NativeParallelHashMap<Entity, Entity> m_JobOrders;   // coach -> its new target, Null = remove it
        private NativeParallelHashSet<Entity> m_JobOut;              // coaches that leave the traffic
        private NativeParallelHashSet<Entity> m_JobPast;             // coaches that keep their road when a wreck closes it (Coach.Past)
        private NativeParallelHashSet<Entity> m_JobAgain;            // they look for their lane again, where they are then
        private NativeParallelHashSet<Entity> m_JobFresh;            // wrecks that a replacement takes over from
        private NativeList<CoachRow> m_JobRows;

        private int m_CostTicks;
        private double m_CostSumMs, m_CostMaxMs;
        private bool m_CostLogged;

        internal List<BusView> Views { get; } = new List<BusView>(2);

        /// <summary>Each stop of the save has its answer: its hours, or that it does not run. Until then nobody is told which stop is his.</summary>
        internal bool StopsKnown { get; private set; }

        private struct CoachRow
        {
            public Entity Vehicle, Stop, Target;
            public bool AtEnd;
            public bool Stuck, NoPath;   // the game's marks for a vehicle it removes: in a jam, no road to its target
            public bool Out;             // it waits for room beside the road
            public bool Ring;            // it waits for a vehicle that waits for it
            public bool RingAhead;       // the ring is ahead of it
            public int Chain;            // blocked vehicles ahead, up to MaxChain
            public bool Crashed, Slides; // in an accident, and not at rest yet
            public bool AtWreck;         // m_JobPast: it waits before a closed place
            public Entity Accident;      // the game's event
            public uint CrashFrame;
            public float DrivenM, RestM; // RestM: the road to its target. NaN: no path now
            public float3 At;
            public Entity Lane;
            public Game.Vehicles.CarLaneFlags LaneFlags;
            public AccessLane Road;      // the lane a road search from here starts at. Null: on no road, or no road ahead
            public float RoadY;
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
            GetComponentLookup<Transform>(isReadOnly: true);
            GetComponentLookup<Moving>(isReadOnly: true);
            GetComponentLookup<Game.Net.CarLane>(isReadOnly: true);
            GetComponentLookup<SlaveLane>(isReadOnly: true);
            GetComponentLookup<Game.Events.InvolvedInAccident>(isReadOnly: true);
            GetBufferLookup<PathElement>(isReadOnly: true);
            GetBufferLookup<CarNavigationLane>(isReadOnly: false);
            GetBufferLookup<BlockedLane>(isReadOnly: true);
            m_Icons = World.GetOrCreateSystemManaged<IconCommandSystem>();
            m_Camera = World.GetOrCreateSystemManaged<Game.Rendering.CameraUpdateSystem>();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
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
                ComponentType.ReadWrite<AccessLane>(), ComponentType.ReadWrite<LivePath>());
            m_JobOrders = new NativeParallelHashMap<Entity, Entity>(4, Allocator.Persistent);
            m_JobOut = new NativeParallelHashSet<Entity>(4, Allocator.Persistent);
            m_JobPast = new NativeParallelHashSet<Entity>(4, Allocator.Persistent);
            m_JobFresh = new NativeParallelHashSet<Entity>(4, Allocator.Persistent);
            m_JobAgain = new NativeParallelHashSet<Entity>(4, Allocator.Persistent);
            m_JobRows = new NativeList<CoachRow>(4, Allocator.Persistent);
            CreatePlaces();
            CreateStarts();
            OpenDesk();
            Mod.Log.Info($"{nameof(SkiCoachSystem)} created");
        }

        protected override void OnDestroy()
        {
            m_JobHandle.Complete();
            m_JobOrders.Dispose();
            m_JobOut.Dispose();
            m_JobPast.Dispose();
            m_JobFresh.Dispose();
            m_JobAgain.Dispose();
            m_JobRows.Dispose();
            m_JobPlaces.Dispose();
            m_JobCurbs.Dispose();
            m_JobMade.Dispose();
            CloseDesk();
            base.OnDestroy();
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            m_JobHandle.Complete();
            m_JobInFlight = false;
            DropProbes();
            DropPlaces(all: true);
        }

        /// <summary>Destroys every pending road search before a load. A probe has no PrefabRef, so the load's ClearSystem keeps it
        /// (ClearSystem.cs:23-51). The stops and the coaches hold the only references. Without this, each load would leak one entity per
        /// pending probe.</summary>
        private void DropProbes()
        {
            int dropped = 0;
            foreach (Stop stop in m_Stops.Values)
                dropped += DropProbe(ref stop.Probe) ? 1 : 0;
            foreach (Coach coach in m_Coaches.Values)
                dropped += DropProbe(ref coach.Probe) ? 1 : 0;
            dropped += (DropProbe(ref m_LegProbe) ? 1 : 0) + DropAsked();
            EndPreview();
            m_PreviewLines = 0;
            m_Starting = null;
            m_Stops.Clear();
            m_Coaches.Clear();
            ForgetRoutes();
            if (dropped > 0)
                Mod.Log.Info($"Coach [probe] {dropped} pending road probe(s) destroyed before the load");
        }

        private bool DropProbe(ref Entity probe)
        {
            bool there = probe != Entity.Null && EntityManager.Exists(probe);
            if (there)
                EntityManager.DestroyEntity(probe);
            probe = Entity.Null;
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
            m_StopPrefab = m_StationPrefab = Entity.Null;
            m_OffsetLogged = false;
            m_CleanupLeft = PerfScaleRules.CoachCleanupTicks;   // the save's coaches: seen by the job at least this often
            m_Spawns = 0;
            m_Rides = 0;
            m_Lost = 0;
            m_JamLines = m_RoadLines = 0;
            m_Tick = 0;
            m_FirstFrame = 0;
            StopsKnown = false;
            m_Stops.Clear();
            m_Coaches.Clear();
            ForgetRoutes();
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
            if (m_FirstFrame == 0)
                m_FirstFrame = math.max(1u, frame);
            m_PeopleRead = false;
            // Last tick's job: its wait on that tick's navigation ended long ago, so this does not wait.
            bool haveRows = m_JobInFlight;
            if (m_JobInFlight)
            {
                m_JobHandle.Complete();
                m_JobInFlight = false;
                ReadStart(frame);
                ReadRows(frame);
            }
            if (!m_OffsetLogged)
            {
                m_OffsetLogged = true;
                SkiLog.Armed("Coach [armed]", $"Coach [armed] frame mod 16 = {frame & 15}, TransportCarAISystem's offset is 1");
            }

            int working = ReadStops(frame);
            ReadRoutes(frame);
            // m_VehicleQuery matches every bus of the city, so it never empties. The job runs while a stop works, a coach is known or a curb is to be
            // given back, and for CoachCleanupTicks ticks after (a load starts the count, so the save's coaches are seen, and a coach that stands is held from the
            // first tick on). A city without a stop schedules nothing over its public transport.
            if (!PerfScaleRules.CoachJobRuns(working, m_Coaches.Count + (HoldsCurbs() ? 1 : 0), m_CleanupLeft, out m_CleanupLeft))
            {
                if (m_Stops.Count > 0)
                {
                    TendIdle();
                    TellPeople(frame, SkiDayRules.HourOf(m_Time.normalizedTime));
                }
                return false;
            }

            m_JobOrders.Clear();
            m_JobOut.Clear();
            m_JobPast.Clear();
            m_JobFresh.Clear();
            m_JobAgain.Clear();
            m_JobPlaces.Clear();
            m_JobCurbs.Clear();
            TendIdle();
            if (haveRows)
            {
                double hour = SkiDayRules.HourOf(m_Time.normalizedTime);
                NewDay(hour);
                m_Riders.BusLoads(m_Loads);
                TellGame();
                TendPlaces(frame, hour);
                GiveOrders(frame, hour);
                // The spawns need last tick's list of coaches: without one, a stop would get a new coach beside those of the save.
                TendSpawns(frame, hour);
                TendLegs(frame);
                DecideRoutes(frame);
                TellPeople(frame, hour);
                GivePlaces(frame);
                GiveCurbs();
                DropPlaces(all: false);
                foreach (Coach coach in m_Coaches.Values)
                    if (coach.Past)
                        m_JobPast.Add(coach.Vehicle);
            }
            ScheduleTendCoaches();
            ScheduleStart();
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
            double hour = SkiDayRules.HourOf(m_Time.normalizedTime), dayClose = m_Daylight.DayClose, opens = dayClose > 0.0 ? DaylightRules.DayOpenHour(today) : SkiDayRules.LiftsOpenHour;
            for (int i = 0; i < m_Views.Count; i++)
            {
                SkiDaySystem.DepotView view = m_Views[i];
                // The views date from the last ski-day pass: a building removed since then is gone already.
                if (!SkiBusRules.IsBilled(view.Verdict) || view.DropOff || !Alive(view.Depot))
                    continue;
                if (!m_Stops.TryGetValue(view.Depot, out Stop stop))
                    m_Stops[view.Depot] = stop = NewStop(view.Depot);
                Entity end = EndOf(stop, view, frame);
                if (end != stop.End && end != Entity.Null)
                {
                    float2 xz = Place(end).m_Position.xz;
                    if (stop.End != Entity.Null && SkiDayRules.DistanceXZ(xz, stop.EndXz) > SameEndM)
                    {
                        stop.Times = default;
                        stop.DirectH = 0.0;
                        m_LegRevision++;
                    }
                    stop.EndXz = xz;
                    stop.FromStreet = false;
                }
                stop.End = end;
                stop.Working = end != Entity.Null;
                stop.Known = view.ScoreKnown;
                stop.AreaOpen = view.AreaOpen;
                stop.Sign = view.Sign;
                stop.Closes = SkiDayRules.CloseHourOf(view.NightRunOpen, dayClose);
                stop.Powder |= view.Powder && !stop.RanUp && hour >= SkiBusPlanRules.FromHour && hour < SkiBusRideRules.MorningEnds;
                int calls = stop.Route?.Calls.Count ?? 1;
                if (hour >= SkiBusPlanRules.FromHour && m_SkiDays.TryCarsToday(stop.Entity, out bool cars))   // before that hour the answer of the day before stays
                    stop.CarsCome = cars;
                stop.Day = SkiBusRideRules.DayOf(view.AreaOpen, opens, stop.Closes, stop.Times, stop.HasCoach || BeginsHere(stop, frame),
                    powder: stop.Powder && stop.Buses > 1 && SkiBusFleetRules.HasEarlyRun(stop.Buses, PlacesFor(stop.Entity, frame), calls), ranUp: stop.RanUp);
                stop.Day.LaterHold = stop.CarsCome ? SkiBusRideRules.ParkHold : 0.0;
                stop.Day.FirstBy = stop.FirstDay && !stop.RanUp ? SkiBusRideRules.FirstAfterLoad(stop.Day, stop.Times, stop.LoadHour) : 0.0;
                stop.Day = SkiBusRouteRules.DayOf(stop.Day, calls);
                stop.TooFar = view.AreaOpen && !stop.Day.Runs && stop.Times.Known && dayClose > 0.0;
                if (!stop.Working)
                    continue;
                working++;
                if (stop.Home == null)
                    SayState(stop, view.AreaOpen);
            }
            return working;
        }

        private Stop NewStop(Entity stop)
        {
            double hour = SkiDayRules.HourOf(m_Time.normalizedTime);
            return new Stop { Entity = stop, Buses = OwnedBy(EntityManager, stop), LoadHour = hour, RanUp = hour >= SkiBusRideRules.MorningEnds };
        }

        private void TendIdle()
        {
            foreach (Stop stop in m_Stops.Values)
                stop.Idle = stop.Working ? 0 : stop.Idle + 1;
        }

        /// <summary>At midnight. A stop whose rides are too long for a day, or that had no run up on an open day, learns nothing: its times go back toward the road search's guess.
        /// At HomeFrom the last evening's rides home count for the plans.</summary>
        private void NewDay(double hour)
        {
            foreach (Stop stop in m_Stops.Values)
            {
                if (hour < stop.LastHour)
                {
                    bool idle = stop.Day.Runs && !stop.RanUp;
                    stop.RanUp = stop.Powder = stop.FromHill = stop.LostDay = stop.FirstDay = false;
                    stop.StartSince = 0;
                    if (stop.TooFar || idle)
                        stop.Times = SkiBusRideRules.Relax(stop.Times, stop.FirstTimes);
                }
                else if (stop.LastHour < SkiBusRideRules.HomeFrom && hour >= SkiBusRideRules.HomeFrom && stop.Times.Known)
                {
                    int rides = stop.Times.HomePlan.Rides;
                    double was = stop.Times.HomePlan.Hours;
                    stop.Times = SkiBusPlanRules.EndEvening(stop.Times);
                    if (stop.Times.HomePlan.Hours != was)
                        Mod.Log.Info($"SkiBus [plan] stop {SkiLog.Ent(stop.Entity)}: plans allow {SkiBusPlanRules.HomeOf(stop.Times, stop.Times.HomePlan):F1} h for the ride home after {rides} ride(s) in the last evening; the rides take {stop.Times.Home:F1} h now");
                }
                stop.LastHour = hour;
            }
        }

        /// <summary>One line when a stop's day changes: it runs, or why not.</summary>
        private static void SayState(Stop stop, bool areaOpen)
        {
            if (!stop.Known || !stop.Times.Known)
                return;
            string state = stop.Day.Runs ? stop.Powder ? "runs, a powder day" : "runs" : !areaOpen ? "no coach: no trail of its ski area is open"
                : "no coach today: a first ride would not reach the hill 2 hours before the lifts close";
            if (state == stop.State)
                return;
            stop.State = state;
            Mod.Log.Info($"SkiBus [stop] {SkiLog.Ent(stop.Entity)} {state}; {PlanText(stop)}");
        }

        private static string PlanText(Stop stop)
        {
            SkiBusRideRules.RideTimes t = stop.Times;
            return $"first coach from the stop {SkiBusRideRules.Clock(stop.Day.FirstLeave)}{(stop.Day.EarlyLeave < stop.Day.FirstLeave ? $" (powder day: the first of two at {SkiBusRideRules.Clock(stop.Day.EarlyLeave)})" : "")}, a new one from the hill {SkiBusRideRules.Clock(stop.Day.Start)}, last coach from the hill " +
                   $"{SkiBusRideRules.Clock(stop.Day.LastBus)}; ride up {t.UpMorning:F1} h (later {t.UpLater:F1} h), down {t.DownMorning:F1} h (later {t.DownLater:F1} h, from {SkiBusRideRules.Clock(SkiBusRideRules.HomeFrom)} home {t.Home:F1} h, from {SkiBusRideRules.Clock(SkiBusRideRules.NightFrom)} {t.Night:F1} h)";
        }

        private void ScheduleTendCoaches()
        {
            m_JobRows.Clear();
            EntityManager.TryGetComponent(m_BusPrefab, out CarData car);
            EntityManager.TryGetComponent(m_BusPrefab, out ObjectGeometryData body);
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
                Transforms = GetComponentLookup<Transform>(isReadOnly: true),
                Movings = GetComponentLookup<Moving>(isReadOnly: true),
                CarLanes = GetComponentLookup<Game.Net.CarLane>(isReadOnly: true),
                Accidents = GetComponentLookup<Game.Events.InvolvedInAccident>(isReadOnly: true),
                Elements = GetBufferLookup<PathElement>(isReadOnly: true),
                Ahead = GetBufferLookup<CarNavigationLane>(isReadOnly: false),
                Blocked = GetBufferLookup<BlockedLane>(isReadOnly: true),
                Orders = m_JobOrders,
                Out = m_JobOut,
                Past = m_JobPast,
                Slaves = GetComponentLookup<SlaveLane>(isReadOnly: true),
                Masters = GetComponentLookup<MasterLane>(isReadOnly: true),
                SubLanes = GetBufferLookup<Game.Net.SubLane>(isReadOnly: true),
                Fresh = m_JobFresh,
                Again = m_JobAgain,
                Places = m_JobPlaces,
                Owners = GetComponentLookup<Owner>(isReadOnly: true),
                Navigations = GetComponentLookup<CarNavigation>(isReadOnly: false),
                Curbs = m_JobCurbs,
                Overlaps = GetBufferLookup<LaneOverlap>(isReadOnly: true),
                LaneObjects = GetBufferLookup<LaneObject>(isReadOnly: true),
                Parked = GetComponentLookup<ParkedCar>(isReadOnly: true),
                UnspawnedTags = GetComponentLookup<Unspawned>(isReadOnly: true),
                Geometries = GetComponentLookup<ObjectGeometryData>(isReadOnly: true),
                Bus = new BusBody { LengthM = math.max(1f, body.m_Bounds.max.z - body.m_Bounds.min.z), Acceleration = car.m_Acceleration, Braking = math.max(1f, car.m_Braking) },
                Rows = m_JobRows,
                Commands = m_Barrier.CreateCommandBuffer(),
                BusPrefab = m_BusPrefab,
                StopPrefab = m_StopPrefab,
                StationPrefab = m_StationPrefab,
            }.Schedule(JobHandle.CombineDependencies(Dependency, chunksHandle));
            chunks.Dispose(m_JobHandle);
            m_Barrier.AddJobHandleForProducer(m_JobHandle);
            Dependency = m_JobHandle;
            m_JobInFlight = true;
        }

        /// <summary>Holds each coach that stands, carries out the orders and writes down where every coach is. One worker, after the frame's
        /// navigation and before the AI tick: the system's Dependency and the Lookups below put it there.</summary>
        [BurstCompile]
        private partial struct TendCoachesJob : IJob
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
            [ReadOnly] public ComponentLookup<Transform> Transforms;
            [ReadOnly] public ComponentLookup<Moving> Movings;
            [ReadOnly] public ComponentLookup<Game.Net.CarLane> CarLanes;
            [ReadOnly] public ComponentLookup<Game.Events.InvolvedInAccident> Accidents;
            [ReadOnly] public BufferLookup<PathElement> Elements;
            public BufferLookup<CarNavigationLane> Ahead;
            [ReadOnly] public BufferLookup<BlockedLane> Blocked;
            [ReadOnly] public NativeParallelHashSet<Entity> Past;
            [ReadOnly] public ComponentLookup<SlaveLane> Slaves;
            [ReadOnly] public ComponentLookup<MasterLane> Masters;
            [ReadOnly] public BufferLookup<Game.Net.SubLane> SubLanes;
            [ReadOnly] public NativeParallelHashSet<Entity> Fresh, Again;
            [ReadOnly] public NativeParallelHashMap<Entity, PlaceOrder> Places;
            [ReadOnly] public ComponentLookup<Owner> Owners;
            public ComponentLookup<CarNavigation> Navigations;
            [ReadOnly] public NativeList<Curb> Curbs;
            [ReadOnly] public BufferLookup<LaneOverlap> Overlaps;
            [ReadOnly] public BufferLookup<LaneObject> LaneObjects;
            [ReadOnly] public ComponentLookup<ParkedCar> Parked;
            [ReadOnly] public ComponentLookup<Unspawned> UnspawnedTags;
            [ReadOnly] public ComponentLookup<ObjectGeometryData> Geometries;
            public BusBody Bus;
            public EntityCommandBuffer Commands;
            public Entity BusPrefab, StopPrefab, StationPrefab;

            public void Execute()
            {
                TendCurbs();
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
                if (!stopGone && PrefabRefs[stop].m_Prefab != StopPrefab && PrefabRefs[stop].m_Prefab != StationPrefab)
                    return;   // vanilla's traffic filler
                bool ordered = Orders.TryGetValue(vehicle, out Entity to);
                if (stopGone || ordered && to == Entity.Null)
                {
                    Commands.AddComponent<Deleted>(vehicle);
                    return;
                }

                if (Fresh.Contains(vehicle))
                    TakeOver(vehicle);
                Target target = Targets[vehicle];
                CarCurrentLane lane = Lanes[vehicle];
                PathOwner path = Paths[vehicle];
                if (Again.Contains(vehicle))
                {
                    // The navigation finds the nearest lane at its next tick and asks for a new path. It must still see the old lanes then: from them it
                    // takes the vehicle off their lists of cars (CarNavigationHelpers.CurrentLaneCache). Off no list, the traffic would wait for a bus that is not there
                    lane = new CarCurrentLane { m_Lane = lane.m_Lane, m_ChangeLane = lane.m_ChangeLane, m_CurvePosition = lane.m_CurvePosition, m_LaneFlags = Game.Vehicles.CarLaneFlags.Obsolete };
                    Lanes[vehicle] = lane;
                    Stay(vehicle);
                }
                if (!Places.TryGetValue(vehicle, out PlaceOrder place) && Places.TryGetValue(stop, out PlaceOrder first) && math.distance(Transforms[vehicle].m_Position, first.At) <= OnPlaceM)
                    place = first;   // it has just been made there (GiveNewPlaces)
                if (!ordered && !PrefabRefs.HasComponent(target.m_Target))
                {
                    // Saved in the moment of a road search, with the marker as its target, or the marker went with its building. The AI removes a dummy
                    // without a target. The main thread sends it on from the stop
                    VehicleUtils.SetTarget(ref path, ref target, stop);
                    Paths[vehicle] = path;
                    Targets[vehicle] = target;
                }
                else if (IsMarker(target.m_Target))
                {
                    target.m_Target = Owners[target.m_Target].m_Owner;   // the road search has its end. All others see the building
                    Targets[vehicle] = target;
                }
                if ((lane.m_LaneFlags & Game.Vehicles.CarLaneFlags.TransformTarget) != 0 && lane.m_Lane != Entity.Null && !PrefabRefs.HasComponent(lane.m_Lane))
                {
                    // It stands at a building that is gone. The navigation finds the nearest lane and asks for a new path
                    lane.m_LaneFlags |= Game.Vehicles.CarLaneFlags.Obsolete;
                    Lanes[vehicle] = lane;
                }
                bool crashed = Accidents.TryGetComponent(vehicle, out Game.Events.InvolvedInAccident accident), noPath = (path.m_State & PathFlags.Failed) != 0;
                if (noPath && !ordered)
                {
                    // The AI removes a dummy with this mark at once (TransportCarAISystem.cs:352-363). With Pending it stands and waits, as during any
                    // search, for the road that TendRoad finds. A save turns Pending into a new search (PathOwner.Deserialize).
                    path.m_State = path.m_State & ~(PathFlags.Failed | PathFlags.Obsolete) | PathFlags.Pending;
                    lane.m_LaneFlags &= ~Game.Vehicles.CarLaneFlags.EndOfPath;
                    Paths[vehicle] = path;
                    Lanes[vehicle] = lane;
                }
                else if (crashed && (path.m_State & PathFlags.Pending) != 0)
                {
                    // The hold above would outlast the accident: nobody searches. The AI leaves a coach out of control alone, and searches after it.
                    path.m_State = path.m_State & ~PathFlags.Pending | PathFlags.Obsolete;
                    Paths[vehicle] = path;
                }
                bool atWreck = !crashed && Past.Contains(vehicle) && WaitAtWreck(vehicle, ref lane);
                if (atWreck)
                    Lanes[vehicle] = lane;
                if (place.Marker != Entity.Null && lane.m_Lane == place.Marker)
                    lane.m_Lane = place.Building;   // see PullOver
                if (!crashed && !ordered && place.Marker != Entity.Null && (lane.m_LaneFlags & Game.Vehicles.CarLaneFlags.TransformTarget) != 0 && lane.m_Lane == place.Building)
                    Pose(vehicle, place, ref lane);
                else if (!crashed && !ordered && place.Stays && (lane.m_LaneFlags & Game.Vehicles.CarLaneFlags.TransformTarget) != 0)
                {
                    Stay(vehicle);
                    lane.m_LaneFlags |= Game.Vehicles.CarLaneFlags.EndReached;   // it has arrived, wherever the building's front is now
                    Lanes[vehicle] = lane;
                }
                bool arrived = !crashed && VehicleUtils.PathEndReached(lane) && (path.m_State & (PathFlags.Pending | PathFlags.Obsolete)) == 0;
                const PathFlags NotYet = PathFlags.Pending | PathFlags.Obsolete | PathFlags.Failed | PathFlags.Updated;
                if (!ordered && !crashed && (path.m_State & NotYet) == 0 && PullOver(vehicle, place, ref lane))
                    Lanes[vehicle] = lane;
                if (ordered)
                {
                    // What SetupPathfind clears when the AI looks for the new path in this same frame. EndReached goes too: with it, the coach would
                    // count as arrived as soon as the last lane of the new path comes up.
                    VehicleUtils.SetTarget(ref path, ref target, to);
                    lane.m_LaneFlags &= ~(Game.Vehicles.CarLaneFlags.EndOfPath | Game.Vehicles.CarLaneFlags.EndReached);
                    if (place.LeftMarker != Entity.Null && (lane.m_LaneFlags & Game.Vehicles.CarLaneFlags.TransformTarget) != 0)
                    {
                        lane.m_Lane = place.LeftMarker;   // its road starts in the lane beside it, not in front of the building
                        // This frame's navigation has aimed at the front of the building already, and it takes a new aim only near the last one
                        // (CarNavigationSystem.UpdateNavigationTarget). Without this the bus would drive to the front first, and back
                        Stay(vehicle);
                    }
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
                else if (Out.Contains(vehicle) && lane.m_Lane != Entity.Null && (lane.m_LaneFlags & (NoRoadLane | Game.Vehicles.CarLaneFlags.Obsolete)) == 0)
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
                    Stuck = (path.m_State & PathFlags.Stuck) != 0, NoPath = noPath && !ordered,
                    Crashed = crashed, Slides = Movings.HasComponent(vehicle), AtWreck = atWreck, Accident = accident.m_Event, CrashFrame = accident.m_InvolvedFrame,
                    RestM = crashed || lane.m_Lane == Entity.Null || (path.m_State & (PathFlags.Pending | PathFlags.Obsolete)) != 0 ? float.NaN : RestOf(vehicle, lane, path),
                    Out = (lane.m_LaneFlags & Game.Vehicles.CarLaneFlags.ResetSpeed) != 0,
                    DrivenM = Odometers.TryGetComponent(vehicle, out Odometer odometer) ? odometer.m_Distance : 0f,
                    At = Transforms.TryGetComponent(vehicle, out Transform at) ? at.m_Position : default, Lane = lane.m_Lane, LaneFlags = lane.m_LaneFlags,
                };
                if (!crashed && !noPath && (path.m_State & NotYet) == 0 && (lane.m_LaneFlags & (NoRoadLane | Game.Vehicles.CarLaneFlags.Obsolete)) == 0 &&
                    CarLanes.HasComponent(lane.m_Lane) && Curves.TryGetComponent(lane.m_Lane, out Curve road))
                {
                    row.Road = new AccessLane(SearchLaneOf(lane.m_Lane), lane.m_CurvePosition.x);
                    row.RoadY = MathUtils.Position(road.m_Bezier, lane.m_CurvePosition.x).y;
                }
                if (row.Stuck)
                {
                    // The AI removes a dummy with this mark at once (TransportCarAISystem.cs:352-363). It stands in a queue: it waits.
                    path.m_State &= ~PathFlags.Stuck;
                    Paths[vehicle] = path;
                }
                if (place.Marker != Entity.Null && target.m_Target == place.Building && VehicleUtils.RequireNewPath(path))
                    Targets[vehicle] = new Target(place.Marker);   // the AI searches in this frame: to the lane at the curb. See IsMarker above
                if (!arrived && !row.Out)
                    ReadQueue(vehicle, ref row);
                Rows.Add(row);
            }

            /// <summary>One of ours: the bus's prefab, but no vehicle.</summary>
            private bool IsMarker(Entity entity) => PrefabRefs.TryGetComponent(entity, out PrefabRef its) && its.m_Prefab == BusPrefab && Owners.HasComponent(entity) && !Lanes.HasComponent(entity);

            /// <summary>It stands before a wreck that closes the whole direction. The navigation would drop the path now (IsBlocked,
            /// CarNavigationSystem.UpdateNavigationLanes), and no search finds one until the wreck is gone. Without the two flags the coach keeps its path
            /// and waits like a car in a queue. With a free lane beside the wreck the navigation changes lanes, as for each car.</summary>
            private bool WaitAtWreck(Entity vehicle, ref CarCurrentLane lane)
            {
                if ((lane.m_LaneFlags & Game.Vehicles.CarLaneFlags.IsBlocked) == 0)
                    return false;
                bool closed = IsClosed(lane.m_Lane, lane.m_CurvePosition.xz);
                if (!closed && Ahead.TryGetBuffer(vehicle, out DynamicBuffer<CarNavigationLane> ahead))
                    for (int i = 0; i < ahead.Length && !closed; i++)
                        closed = IsClosed(ahead[i].m_Lane, ahead[i].m_CurvePosition);
                if (closed)
                    lane.m_LaneFlags &= ~(Game.Vehicles.CarLaneFlags.IsBlocked | Game.Vehicles.CarLaneFlags.UpdateOptimalLane);
                return closed;
            }

            /// <summary>CarNavigationSystem.IsBlockedLane: on a road with more lanes, only when all lanes of the direction are blocked.</summary>
            private bool IsClosed(Entity lane, float2 part)
            {
                return CarLanes.TryGetComponent(SearchLaneOf(lane), out Game.Net.CarLane car) && car.m_BlockageEnd >= car.m_BlockageStart &&
                       math.cmin(part) <= car.blockageBounds.max && math.cmax(part) >= car.blockageBounds.min;
            }

            /// <summary>The lane that a road search knows (PathfindTargetSeeker.AddLaneTarget): on a road with more lanes, the one that stands for all
            /// lanes of the direction. Null: it is gone.</summary>
            private Entity SearchLaneOf(Entity lane)
            {
                if (!Slaves.TryGetComponent(lane, out SlaveLane slave))
                    return lane;
                if (!Owners.TryGetComponent(lane, out Owner road) || !SubLanes.TryGetBuffer(road.m_Owner, out DynamicBuffer<Game.Net.SubLane> all) || slave.m_MasterIndex >= all.Length)
                    return Entity.Null;
                Entity master = all[slave.m_MasterIndex].m_SubLane;
                return Masters.HasComponent(master) ? master : Entity.Null;
            }

            /// <summary>The meters to its target: the rest of its lane, the lanes the navigation has taken and the path after them.</summary>
            private float RestOf(Entity vehicle, in CarCurrentLane lane, in PathOwner path)
            {
                float rest = LengthOf(lane.m_Lane, lane.m_CurvePosition.xz);
                if (Ahead.TryGetBuffer(vehicle, out DynamicBuffer<CarNavigationLane> ahead))
                    for (int i = 0; i < ahead.Length; i++)
                        rest += LengthOf(ahead[i].m_Lane, ahead[i].m_CurvePosition);
                if (Elements.TryGetBuffer(vehicle, out DynamicBuffer<PathElement> elements))
                    for (int i = math.max(0, path.m_ElementIndex); i < elements.Length; i++)
                        rest += LengthOf(elements[i].m_Target, elements[i].m_TargetDelta);
                return rest;
            }

            private float LengthOf(Entity lane, float2 part) => Curves.TryGetComponent(lane, out Curve curve) ? curve.m_Length * math.abs(part.y - part.x) : 0f;

            /// <summary>What the game does with an undamaged vehicle after an accident (AccidentVehicleSystem.StartVehicle and ClearAccident), for a
            /// damaged one too. The navigation then finds the nearest lane and asks for a new path.</summary>
            private void TakeOver(Entity vehicle)
            {
                Commands.RemoveComponent<Damaged>(vehicle);
                Commands.RemoveComponent<Destroyed>(vehicle);
                Commands.RemoveComponent<Game.Events.OnFire>(vehicle);
                Commands.RemoveComponent<Game.Events.InvolvedInAccident>(vehicle);
                Commands.RemoveComponent<OutOfControl>(vehicle);
                Commands.RemoveComponent<Stopped>(vehicle);
                Commands.AddBuffer<TransformFrame>(vehicle);
                Commands.AddComponent(vehicle, default(Game.Rendering.InterpolatedTransform));
                Commands.AddComponent(vehicle, default(Moving));
                Commands.AddComponent(vehicle, default(Game.Rendering.Swaying));
                Commands.AddComponent(vehicle, default(Updated));
                Commands.AddComponent(vehicle, default(BatchesUpdated));
                if (!Blocked.TryGetBuffer(vehicle, out DynamicBuffer<BlockedLane> blocked))
                    return;
                for (int i = 0; i < blocked.Length; i++)
                    if (CarLanes.HasComponent(blocked[i].m_Lane))
                        Commands.AddComponent(blocked[i].m_Lane, default(PathfindUpdated));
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
                if (!m_Stops.TryGetValue(row.Stop, out Stop stop) && Alive(row.Stop))
                    m_Stops[row.Stop] = stop = NewStop(row.Stop);   // a coach of the save whose stop does not work now
                if (!m_Coaches.TryGetValue(row.Vehicle, out Coach coach))
                {
                    m_Coaches[row.Vehicle] = coach = new Coach { Vehicle = row.Vehicle, Stop = row.Stop, Target = row.Target, Since = frame, RideSince = frame };
                    if (stop != null && stop.Spawned)
                    {
                        stop.Spawned = false;
                        if (stop.NewAt >= 0)
                        {
                            stop.NewAt = -1;
                            coach.AtEnd = true;   // it begins there: no ride
                        }
                        else
                        {
                            coach.Since = coach.RideSince = stop.SpawnFrame;
                            coach.LeftHour = stop.SpawnHour;
                            coach.DoneH = stop.DirectH;
                            coach.New = true;
                        }
                    }
                    else
                        coach.AtEnd = row.AtEnd;   // a load: it came before that, no ride of this session
                }
                coach.Seen = m_Tick;
                if (coach.Target != row.Target)
                {
                    coach.Target = row.Target;
                    coach.AtEnd = false;
                    coach.WayKnown = false;
                }
                if (!coach.WayKnown)
                    ReadWay(coach);
                if (stop != null)
                    stop.HasCoach = true;
                if (coach.MissingSince != 0)
                    SayMissing(coach, frame, "it drives again");
                coach.MissingSince = 0;
                if (coach.Crashed != row.Crashed)
                    ReadAccident(coach, row);
                if (row.Road.m_Lane != Entity.Null)
                {
                    coach.Road = row.Road;
                    coach.RoadY = row.RoadY;
                }
                ReadRoad(coach, row, frame);
                ReadJam(coach, row, frame);
                MeasureCall(coach, row, frame);
                coach.Row = row;
                if (row.AtEnd && !coach.AtEnd && coach.WayKnown)
                {
                    if (coach.Calls)
                        CameToCall(coach, frame);
                    else
                        Arrived(coach, stop, frame);
                }
            }

            m_Gone.Clear();
            foreach (Coach coach in m_Coaches.Values)
                if (coach.Seen != m_Tick)
                    m_Gone.Add(coach.Vehicle);
            foreach (Entity vehicle in m_Gone)
            {
                Coach coach = m_Coaches[vehicle];
                if (!coach.Removed && Alive(vehicle) && Alive(coach.Stop) && !IsMissingTooLong(coach, frame))
                {
                    if (m_Stops.TryGetValue(coach.Stop, out Stop its))
                        its.HasCoach = true;
                    continue;
                }
                m_Coaches.Remove(vehicle);
                if (coach.Removed)
                    continue;
                if (!Alive(coach.Stop))
                {
                    Mod.Log.Info($"SkiBus [removed] bus {SkiLog.Ent(vehicle)}: its stop {SkiLog.Ent(coach.Stop)} is gone");
                    continue;
                }
                double hours = (frame - coach.Since) / SkiDayRules.FramesPerHour;
                if (coach.NoRoadSince != 0 && m_Stops.TryGetValue(coach.Stop, out Stop of))
                    of.Roads.Lost(coach.Up);
                m_Lost++;
                if (m_Lost <= 8 || m_Lost % 50 == 0)
                    Mod.Log.Warn($"SkiBus [lost] {Who(coach)}: gone {(coach.AtEnd ? "while it stood" : $"on the way {Way(coach)}")} without an order, {hours:F1} h after it {(coach.AtEnd ? "came" : "left")}; " +
                                 $"last seen at {PlaceText(coach)}. Cause: {(coach.Crashed ? $"{coach.Accident}, the game removed the wreck" : coach.NoRoadSince != 0 ? "no road to its target" : coach.Row.Stuck ? "a jam" : "not known: no accident, no missing road and no jam; the bulldozer or another mod")}; " +
                                 $"{m_Lost} since the load. The next ride that is due makes a new one");
            }
        }

        private static string Who(Coach coach) => $"stop {SkiLog.Ent(coach.Stop)}, bus {SkiLog.Ent(coach.Vehicle)}";

        private static string PlaceText(Coach coach) => $"({coach.Row.At.x:F0}, {coach.Row.At.z:F0})";

        // ---------------------------------------------------------------- accidents, no road

        /// <summary>The job reads only a coach with all the parts a car on the road has. One whose entity lives without them is not lost: its people
        /// stay aboard and it goes on when the game gives the parts back. True after MostMissing: it is removed.</summary>
        private bool IsMissingTooLong(Coach coach, uint frame)
        {
            if (coach.MissingSince == 0)
            {
                coach.MissingSince = math.max(1u, frame);
                SayMissing(coach, frame, "it is there, but not a car on the road now; it stays");
            }
            if ((frame - coach.MissingSince) / SkiDayRules.FramesPerHour < SkiBusRideRules.MostMissing)
                return false;
            Mod.Log.Warn($"SkiBus [removed] {Who(coach)}: for {SkiBusRideRules.MostMissing:F1} h at {PlaceText(coach)} without the parts it drives with");
            coach.Removed = true;
            m_Barrier.CreateCommandBuffer().AddComponent<Deleted>(coach.Vehicle);
            return true;
        }

        private void SayMissing(Coach coach, uint frame, string what)
        {
            Entity e = coach.Vehicle;
            Mod.Log.Info($"SkiBus [stopped] {Who(coach)}: {NowText()}, at {PlaceText(coach)}: {what}{(EntityManager.HasComponent<ParkedCar>(e) ? " (the game parked it)" : "")}");
        }

        private string NowText() => SkiBusRideRules.Clock(SkiDayRules.HourOf(m_Time.normalizedTime));

        /// <summary>Into an accident, or out of it: by our replacement or because the police let an undamaged coach go. The people are not in the
        /// vehicle's own passenger list, so the game hurts nobody.</summary>
        private void ReadAccident(Coach coach, in CoachRow row)
        {
            coach.Crashed = row.Crashed;
            coach.Row = row;
            ForgetRoad(coach);
            if (row.Crashed)
            {
                coach.Stops++;
                coach.Seated = 0;   // a new cause
                coach.Replaced = false;
                coach.Accident = $"an accident ({(EntityManager.TryGetComponent(row.Accident, out PrefabRef its) ? m_Prefabs.GetPrefabName(its.m_Prefab) : "unknown event")})";   // perf-sync-ok: once per accident
            }
            Mod.Log.Info($"SkiBus [accident] {Who(coach)}: {NowText()}, on the way {Way(coach)} at {PlaceText(coach)}: " +
                         (row.Crashed ? $"{coach.Accident}; nobody aboard is hurt. A replacement takes over there after {SkiBusRideRules.AccidentStand:F1} h" : $"it drives on with {AboardText(coach)}"));
            if (!row.Crashed && !coach.Replaced)
                BackOnRoad(coach);
        }

        /// <summary>After an accident: back on the lane it drove on, at the point nearest to where it slid. The game would take the nearest lane, whatever its
        /// direction (CarNavigationHelpers.FindLaneIterator). Behind the median that is the way back, kilometers to the next turn. Without a known
        /// lane, as after a load, the game's choice holds.</summary>
        private void BackOnRoad(Coach coach)
        {
            Entity lane = coach.Road.m_Lane;
            if (!Alive(lane) || !EntityManager.HasComponent<Game.Net.CarLane>(lane) || !EntityManager.TryGetComponent(lane, out Curve curve))   // perf-sync-ok: once per accident
                return;
            MathUtils.Distance(curve.m_Bezier.xz, coach.Row.At.xz, out float t);
            Transform at = OnLane(curve, SkiBusRideRules.BackAt(t, coach.Road.m_CurvePos, curve.m_Length), backward: false);
            Mod.Log.Info($"SkiBus [accident] {Who(coach)}: it goes on from the lane it drove on, {SkiLog.Ent(lane)} at ({at.m_Position.x:F0}, {at.m_Position.z:F0}), {math.distance(at.m_Position.xz, coach.Row.At.xz):F0} m from the wreck");
            PutAt(coach.Vehicle, at);
        }

        private static Transform OnLane(in Curve curve, float t, bool backward)
        {
            float3 ahead = MathUtils.Tangent(curve.m_Bezier, t) * (backward ? -1f : 1f);
            return new Transform(MathUtils.Position(curve.m_Bezier, t), quaternion.LookRotationSafe(ahead, math.up()));
        }

        private string AboardText(Coach coach)
        {
            int people = m_Riders.BusLoad(coach.Vehicle);
            return people == 0 ? "nobody aboard" : $"{people} people";
        }

        /// <summary>The replacement: a whole coach at the place of the wreck, on the same ride with the same people. The game knows it as the same
        /// vehicle, so nobody changes seats and nothing can get lost in between.</summary>
        private void TendAccident(Coach coach, uint frame)
        {
            if (coach.Row.Slides || (frame - coach.Row.CrashFrame) / SkiDayRules.FramesPerHour < SkiBusRideRules.AccidentStand)
                return;
            m_JobFresh.Add(coach.Vehicle);
            BackOnRoad(coach);
            coach.Replaced = true;
            IconCommandBuffer icons = m_Icons.CreateCommandBuffer();
            icons.Remove(coach.Vehicle, IconPriority.Problem);
            icons.Remove(coach.Vehicle, IconPriority.MajorProblem);
            icons.Remove(coach.Vehicle, IconPriority.FatalProblem);
            coach.StillSince = frame;
        }

        /// <summary>The pace, for the plans, its wait behind a wreck, and whether the game finds no road: then TendRoad looks for one.</summary>
        private void ReadRoad(Coach coach, in CoachRow row, uint frame)
        {
            if (!float.IsNaN(row.RestM))
                coach.RestM = row.RestM;
            if (coach.PaceAt == 0 || !coach.CanDrive || row.AtEnd || (int)(coach.PaceAt - coach.Since) < 0)
            {
                coach.PaceM = coach.NextPaceM = row.DrivenM;
                coach.PaceAt = coach.NextPaceAt = math.max(1u, frame);
            }
            else if ((frame - coach.NextPaceAt) / SkiDayRules.FramesPerHour >= SkiBusPlanRules.PaceWindow)
            {
                coach.PaceM = coach.NextPaceM;
                coach.PaceAt = coach.NextPaceAt;
                coach.NextPaceM = row.DrivenM;
                coach.NextPaceAt = frame;
            }
            if (row.NoPath && coach.RoadAgain == 0)
                coach.RoadAgain = math.max(1u, frame);
            if (row.AtWreck && !row.AtEnd && coach.WreckSince == 0)
            {
                coach.WreckSince = math.max(1u, frame);
                coach.Stops = math.max(1, coach.Stops);
                coach.StillFromM = row.DrivenM;
                coach.Row = row;
                SayRoad(coach, "it waits behind a wreck, all lanes are closed");
            }
            else if (coach.WreckSince != 0 && (row.AtEnd || !row.AtWreck && math.abs(row.DrivenM - coach.StillFromM) >= SkiBusRideRules.StillM))
            {
                SayRoad(coach, $"the road is free after {(frame - coach.WreckSince) / SkiDayRules.FramesPerHour:F1} h, it drives on");
                coach.WreckSince = 0;
            }
        }

        /// <summary>The game finds no road for this coach. For its cars a wreck closes the lane until it is cleared, over an hour (RuleFlags.HasBlockage), and
        /// the hill often has one road. So the coach searches itself, past the wrecks, as the game does for its bus lines (RoutePathSystem). It
        /// drives up to the wreck meanwhile, and waits there when it still stands (WaitAtWreck). Finds that nothing too, it stands on a lane that
        /// leads nowhere: then the search starts from the last lane it drove on, and after that from the road pieces around it.
        /// True: it is removed, no road for RoadGiveUp.</summary>
        private bool TendRoad(Coach coach, uint frame)
        {
            if (coach.Probe == Entity.Null)
            {
                if (coach.NoRoadSince != 0 && (frame - coach.NoRoadSince) / SkiDayRules.FramesPerHour >= SkiBusRideRules.RoadGiveUp)
                {
                    if (m_Stops.TryGetValue(coach.Stop, out Stop stop))
                        stop.Roads.Lost(coach.Up);
                    Remove(coach, $"no road to {SkiLog.Ent(coach.Target)} from {PlaceText(coach)} for {SkiBusRideRules.RoadGiveUp:F0} h");
                    return true;
                }
                if ((int)(frame - coach.RoadAgain) >= 0)
                {
                    Entity end = coach.Try == 0 ? SearchEndOf(coach.Target, frame) : coach.Target;
                    coach.Probe = coach.Try == LastRoadTry ? SearchRoad(Entity.Null, end, coach.Road)
                                                           : SearchRoad(coach.Try < LastRoadTry ? coach.Vehicle : coach.Pieces[coach.Try - FirstPieceTry], end);
                    coach.ProbeFrame = frame;
                }
                return false;
            }
            Search answer = ReadSearch(coach.Probe, coach.ProbeFrame, frame, out PathInformation info);
            if (answer == Search.Runs)
                return false;
            if (answer == Search.Lost)
            {
                DropProbe(ref coach.Probe);   // a new search in the next tick
                return false;
            }
            if (answer == Search.Found && coach.Try >= LastRoadTry)
            {
                if (Seat(coach))
                {
                    ForgetRoad(coach);
                    coach.Stops++;
                    coach.Seated++;
                    return false;
                }
            }
            else if (answer == Search.Found)
            {
                EntityCommandBuffer commands = m_Barrier.CreateCommandBuffer();
                PathUtils.CopyPath(EntityManager.GetBuffer<PathElement>(coach.Probe), default(PathOwner), 0, commands.SetBuffer<PathElement>(coach.Vehicle));
                commands.SetComponent(coach.Vehicle, new PathOwner(0, PathFlags.Updated));
                bool otherSide = coach.Try > 0 && coach.NoRoadSince == 0;   // the usual way to such a stop: it teaches the timetable
                SayRoad(coach, (otherSide ? "no road leads to the lane at the curb there, it goes to the other side of the street. " : "the game finds no road from here, a wreck closes it. ") +
                             $"The coach drives as far as it can, {info.m_Distance:F0} m to go{(coach.NoRoadSince == 0 ? "" : $", after {(frame - coach.NoRoadSince) / SkiDayRules.FramesPerHour:F1} h")}");
                ForgetRoad(coach);
                coach.Past = true;
                coach.Stops += otherSide ? 0 : 1;
                return false;
            }
            DropProbe(ref coach.Probe);
            bool lastRoad = EntityManager.HasComponent<Game.Net.CarLane>(coach.Road.m_Lane) && !EntityManager.HasComponent<Deleted>(coach.Road.m_Lane);
            if (++coach.Try == LastRoadTry && !lastRoad)
                coach.Try++;
            if (coach.Try == FirstPieceTry)
                coach.Pieces = RoadsAround(coach.Row.At, float.IsNaN(coach.RoadY) ? coach.Row.At.y : coach.RoadY);
            if (coach.Try < LastRoadTry || coach.Seated < MostSeated && (coach.Try == LastRoadTry || coach.Try - FirstPieceTry < coach.Pieces.Count))
                return false;   // the next search in the next tick
            coach.Try = 0;
            coach.RoadAgain = math.max(1u, frame + (uint)(SkiBusRideRules.RoadAgain * SkiDayRules.FramesPerHour));
            if (coach.NoRoadSince == 0)
            {
                coach.NoRoadSince = math.max(1u, frame);
                Mod.Log.Info($"SkiBus [no road] {Who(coach)}: {NowText()}, on the way {Way(coach)} at {PlaceText(coach)}, {LaneText(coach)}: no road from here to {SkiLog.Ent(coach.Target)}, not even past wrecks, " +
                             (coach.Seated < MostSeated ? $"nor from {(lastRoad ? $"the lane it drove on, {SkiLog.Ent(coach.Road.m_Lane)}" : "a lane it drove on (none known)")}, nor from {coach.Pieces.Count} road piece(s) around it"
                                                        : $"and it was put on another road {MostSeated} times") + $". It waits and looks again every {SkiBusRideRules.RoadAgain:F2} h");
            }
            return false;
        }

        /// <summary>TendRoad's searches: 0 to the lane at the curb, 1 to either side of the street, then from the last lane it drove on, then from the
        /// road pieces nearby.</summary>
        private const int LastRoadTry = 2, FirstPieceTry = 3;

        /// <summary>How often a ride may be put on another road piece without a new accident, and how many pieces are tried each time. The game
        /// looks for a vehicle's lane within SeatWithinM too (CarNavigationSystem.TryFindCurrentLane).</summary>
        private const int MostSeated = 3, MostPieces = 6;
        private const float SeatWithinM = 100f;

        /// <summary>The coach goes on from the lane or the road piece that the search started at: at the start of the found road, in its
        /// direction. The navigation then takes the lane there, and the game searches its road from it.</summary>
        private bool Seat(Coach coach)
        {
            DynamicBuffer<PathElement> found = EntityManager.GetBuffer<PathElement>(coach.Probe, isReadOnly: true);
            if (found.Length == 0 || !EntityManager.TryGetComponent(found[0].m_Target, out Curve curve))
                return false;
            float2 part = found[0].m_TargetDelta;
            Transform at = OnLane(curve, part.x, backward: part.y < part.x);
            SayRoad(coach, $"no road leads on from here, {LaneText(coach)}. It goes on from {(coach.Try == LastRoadTry ? $"the lane it drove on, {SkiLog.Ent(coach.Road.m_Lane)}" : $"road {SkiLog.Ent(coach.Pieces[coach.Try - FirstPieceTry])}")} at ({at.m_Position.x:F0}, {at.m_Position.z:F0}), " +
                         $"{math.distance(at.m_Position.xz, coach.Row.At.xz):F0} m away, with {AboardText(coach)}");
            PutAt(coach.Vehicle, at);
            return true;
        }

        /// <summary>The navigation takes the nearest lane there, and the game searches its road from it.</summary>
        private void PutAt(Entity bus, Transform at)
        {
            EntityCommandBuffer commands = m_Barrier.CreateCommandBuffer();
            commands.SetComponent(bus, at);
            if (EntityManager.HasComponent<Moving>(bus))
                commands.SetComponent(bus, default(Moving));
            if (EntityManager.HasComponent<CarNavigation>(bus))
                commands.SetComponent(bus, new CarNavigation { m_TargetPosition = at.m_Position });
            if (EntityManager.HasComponent<Game.Rendering.InterpolatedTransform>(bus))
                commands.SetComponent(bus, new Game.Rendering.InterpolatedTransform(at));
            if (EntityManager.HasBuffer<TransformFrame>(bus))
            {
                DynamicBuffer<TransformFrame> frames = commands.SetBuffer<TransformFrame>(bus);
                for (int i = 0; i < 4; i++)
                    frames.Add(new TransformFrame(at));
            }
            m_JobAgain.Add(bus);
            commands.SetBuffer<PathElement>(bus);
            commands.SetComponent(bus, new PathOwner(0, PathFlags.Obsolete));
            commands.AddComponent(bus, default(Updated));
            commands.AddComponent(bus, default(BatchesUpdated));
        }

        /// <summary>Which lane it stands on, for the log.</summary>
        private string LaneText(Coach coach)
        {
            Entity lane = coach.Row.Lane;
            if (lane == Entity.Null)
                return "on no lane";
            Entity net = EntityManager.TryGetComponent(lane, out Owner its) ? its.m_Owner : Entity.Null;   // perf-sync-ok: once per missing road
            return $"on lane {SkiLog.Ent(lane)} of {(EntityManager.TryGetComponent(net, out PrefabRef prefab) ? m_Prefabs.GetPrefabName(prefab.m_Prefab) : "nothing")} {SkiLog.Ent(net)} ({coach.Row.LaneFlags})";   // perf-sync-ok: once per missing road
        }

        /// <summary>The nearest road pieces a bus can take, nearest first. A bridge over it, or the road under its bridge, comes after all others.</summary>
        private List<Entity> RoadsAround(float3 at, float height)
        {
            float2 xz = at.xz;
            CollectRoads(new Bounds2(xz - SeatWithinM, xz + SeatWithinM), highways: true);
            var near = new List<KeyValuePair<float, Entity>>(m_RoadEdges.Count);
            foreach (Entity edge in m_RoadEdges)
            {
                float t = 0f, d = EntityManager.TryGetComponent(edge, out Curve curve) ? MathUtils.Distance(curve.m_Bezier.xz, xz, out t) : float.PositiveInfinity;
                if (d <= SeatWithinM)
                    near.Add(new KeyValuePair<float, Entity>(SkiBusPlaceRules.IsLevel(d, MathUtils.Position(curve.m_Bezier, t).y - height) ? d : SeatWithinM + d, edge));
            }
            near.Sort((a, b) => a.Key.CompareTo(b.Key));
            return near.ConvertAll(n => n.Value).GetRange(0, math.min(near.Count, MostPieces));
        }

        private void SayRoad(Coach coach, string what)
        {
            m_RoadLines++;
            if (m_RoadLines <= 60 || m_RoadLines % 50 == 0)
                Mod.Log.Info($"SkiBus [road] {Who(coach)}: {NowText()}, on the way {Way(coach)} at {PlaceText(coach)}: {what}");
        }

        /// <summary>The next road is the game's to find: a new target, an accident, or a road is found.</summary>
        private void ForgetRoad(Coach coach)
        {
            DropProbe(ref coach.Probe);
            coach.NoRoadSince = coach.RoadAgain = 0;
            coach.Try = 0;
            coach.Past = false;
            coach.WreckSince = 0;
        }

        /// <summary>How long the coach stands and how long it has been part of a ring, and the lines of a jam: kept on the road, back on the road.</summary>
        private void ReadJam(Coach coach, in CoachRow row, uint frame)
        {
            if (row.AtEnd || row.Crashed || row.AtWreck || coach.StillSince == 0 || math.abs(row.DrivenM - coach.StillFromM) >= SkiBusRideRules.StillM)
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
                coach.StillSince = frame;   // else it would leave again at once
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
            coach.Leaving = !coach.Row.Out && SkiBusRideRules.LeavesTraffic(ring, StillHours(coach, frame));
            if (coach.Leaving)
                m_JobOut.Add(coach.Vehicle);
        }

        private static double StillHours(Coach coach, uint frame) => (frame - coach.StillSince) / SkiDayRules.FramesPerHour;

        private static string Way(Coach coach) => coach.Up ? "up" : "down";

        /// <summary>One line per ride, and the ride teaches the timetable.</summary>
        private void Arrived(Coach coach, Stop stop, uint frame)
        {
            coach.AtEnd = true;
            coach.New = false;
            double hours = (frame - coach.RideSince) / SkiDayRules.FramesPerHour, hour = SkiDayRules.HourOf(m_Time.normalizedTime);
            bool up = coach.Up, known = !double.IsNaN(coach.LeftHour);
            coach.Since = frame;
            stop?.Roads.Found(up);
            m_Rides++;
            string expected = "";
            if (known && stop != null && stop.Times.Known)
            {
                double was = up ? stop.Times.Up(coach.LeftHour) : stop.Times.Down(coach.LeftHour), way = up ? stop.WayH : stop.WayHomeH;
                // a bus calls where people are only: its hours stand for the whole way with every call
                bool whole = coach.DoneH == way;
                expected = whole ? $", expected {was:F1} h" : double.IsNaN(coach.DoneH) ? "" : $", expected {was * coach.DoneH / way:F1} h ({was:F1} h with every call)";
                if (coach.Stops == 0)   // an accident is no lesson for the timetable
                    stop.Times = SkiBusRideRules.Learn(stop.Times, up, coach.LeftHour, whole ? hours : hours * way / coach.DoneH);
            }
            Mod.Log.Info($"SkiBus [run] stop {SkiLog.Ent(coach.Stop)}, bus {SkiLog.Ent(coach.Vehicle)}: {(up ? "up to" : "down from the hill to")} {SkiLog.Ent(coach.Target)}, " +
                         (known ? $"left {SkiBusRideRules.Clock(coach.LeftHour)}, arrived {SkiBusRideRules.Clock(hour)}, {hours:F1} h{expected}" : $"left before the load, arrived {SkiBusRideRules.Clock(hour)}") +
                         (coach.Jams > 0 ? $", {coach.Jams} jam(s)" : "") + (coach.Stops > 0 ? $", {coach.Stops} accident(s) or missing road(s), no lesson for the timetable" : "") + m_Riders.BusRunText(coach.Vehicle));
            coach.Jams = coach.Stops = coach.Seated = 0;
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
                         $"{m_Stops.Count} stop(s), {m_Spawns} spawn(s), {m_Rides} ride(s) since the load");
        }

        // ---------------------------------------------------------------- a new coach

        /// <summary>A working stop whose ride times are unknown, or that owns more coaches than are on the road at an hour that needs one. At the hill a road search
        /// comes first, and the vehicle on its answer: vanilla never makes a vehicle before its path. At the stop it needs no road (ScheduleStart), unless a bus found none (Roads).</summary>
        private void TendSpawns(uint frame, double hour)
        {
            m_Gone.Clear();
            foreach (Stop stop in m_Stops.Values)
            {
                if (!stop.Working)
                {
                    DropProbe(ref stop.Probe);
                    if (!Alive(stop.Entity))
                        m_Gone.Add(stop.Entity);
                    continue;
                }
                if (stop.Probe != Entity.Null)
                    FinishProbe(stop, frame, hour);
                else if (frame >= stop.RetryFrame)
                {
                    Start at = stop.Times.Known ? NewBusAt(stop, frame, hour) : Start.Hill;
                    if (stop.Roads.Search(at, out bool up))
                        StartProbe(stop, up, frame);
                    else if (at == Start.Stop && (m_Starting == null || (int)(stop.StartTried - m_Starting.StartTried) < 0))
                        m_Starting = stop;
                }
            }
            foreach (Entity gone in m_Gone)
                m_Stops.Remove(gone);
        }

        private void StartProbe(Stop stop, bool up, uint frame)
        {
            stop.ProbeFrame = frame;
            stop.ProbeEnd = stop.End;
            stop.ProbeUp = up;
            ProbeEnds(stop, out Entity from, out Entity to);
            stop.Probe = SearchRoad(stop.FromStreet ? from : SearchStartOf(from, frame), stop.AnySide ? to : SearchEndOf(to, frame));
        }

        private static void ProbeEnds(Stop stop, out Entity from, out Entity to)
        {
            from = stop.ProbeUp ? stop.Entity : stop.ProbeEnd;
            to = stop.ProbeUp ? stop.ProbeEnd : stop.Entity;
        }

        /// <summary>A road search that no wreck stops. Its answer is on the entity (ReadSearch). With <paramref name="lane"/> it starts there, and the entity
        /// itself is the start, as a marker is.</summary>
        private Entity SearchRoad(Entity from, Entity to, AccessLane lane = default)
        {
            Entity probe;
            using (NativeArray<Entity> created = new NativeArray<Entity>(1, Allocator.Temp))
            {
                EntityManager.CreateEntity(m_ProbeArchetype, created);   // the single-entity overload needs ReadOnlySpan, absent from this target
                probe = created[0];
            }
            EntityManager.SetComponentData(probe, new PathInformation { m_State = PathFlags.Pending });
            if (lane.m_Lane != Entity.Null)
            {
                EntityManager.SetComponentData(probe, lane);   // perf-sync-ok: CreateEntity above has completed every job
                from = probe;
            }

            CarData car = EntityManager.GetComponentData<CarData>(m_BusPrefab);
            PathMethod methods = VehicleUtils.GetPathMethods(car);
            PathfindParameters parameters = new PathfindParameters
            {
                m_MaxSpeed = car.m_MaxSpeed,
                m_WalkSpeed = 5.555556f,
                m_Methods = methods,
                m_Weights = new PathfindWeights(1f, 1f, 1f, 1f),
                m_IgnoredRules = RuleFlags.HasBlockage | RuleFlags.ForbidPrivateTraffic | VehicleUtils.GetIgnoredPathfindRules(car),
                m_VehicleTypes = CarTypes.PublicTransport,
            };
            SetupQueueTarget origin = new SetupQueueTarget { m_Type = SetupTargetType.CurrentLocation, m_Methods = methods, m_RoadTypes = RoadTypes.Car, m_Entity = from };
            SetupQueueTarget destination = new SetupQueueTarget { m_Type = SetupTargetType.CurrentLocation, m_Methods = methods, m_RoadTypes = RoadTypes.Car, m_Entity = to };
            m_PathfindSetup.GetQueue(this, 64).Enqueue(new SetupQueueItem(probe, parameters, origin, destination));
            return probe;
        }

        private enum Search { Runs, Found, None, Lost }

        /// <summary>Lost: no answer in time, or the entity is gone.</summary>
        private Search ReadSearch(Entity probe, uint since, uint frame, out PathInformation info)
        {
            info = default;
            if (!EntityManager.Exists(probe))
                return Search.Lost;
            info = EntityManager.GetComponentData<PathInformation>(probe);
            if ((info.m_State & PathFlags.Pending) != 0)
                return frame - since < ProbeTimeoutFrames ? Search.Runs : Search.Lost;
            return info.m_Origin != Entity.Null ? Search.Found : Search.None;
        }

        private void FinishProbe(Stop stop, uint frame, double hour)
        {
            Search answer = ReadSearch(stop.Probe, stop.ProbeFrame, frame, out PathInformation info);
            if (answer == Search.Runs)
                return;
            ProbeEnds(stop, out Entity from, out Entity to);
            if (answer == Search.Lost)
            {
                Mod.Log.Warn($"Coach [probe] stop {SkiLog.Ent(stop.Entity)}: no answer after {ProbeTimeoutFrames} frames, trying again");
            }
            else if (answer == Search.Found && stop.ProbeUp)
            {
                stop.Roads.Found(up: true);
                stop.AnySide = stop.FromStreet = false;   // they are about the way down
            }
            else if (answer == Search.Found)
            {
                stop.Roads.Found(up: false);
                stop.RoadM = info.m_Distance;
                KeepRoad(stop.Probe, stop.Road);
                if (!stop.Times.Known)
                {
                    stop.Times = stop.FirstTimes = SkiBusRideRules.FromRoad(info.m_Duration);   // today's hours follow on the next tick, and the coach after them
                    stop.DirectH = stop.WayH = stop.WayHomeH = stop.Times.UpMorning;
                    stop.DirectM = info.m_Distance;
                    m_LegRevision++;
                    Mod.Log.Info($"SkiBus [road] stop {SkiLog.Ent(stop.Entity)}: {info.m_Distance:F0} m from the hill, {info.m_Duration:F0} s by the pathfinder; end {EndText(stop)}");
                }
                else if (stop.ProbeEnd == stop.End && NewBusAt(stop, frame, hour) == Start.Hill)
                {
                    Spawn(stop, frame, hour, info);
                }
            }
            else if (!stop.AnySide && SearchEndOf(to, frame) != to)
            {
                stop.AnySide = true;   // a new search in the next tick
            }
            else if (!stop.FromStreet && SearchStartOf(from, frame) != from)
            {
                stop.FromStreet = true;
            }
            else
            {
                stop.AnySide = stop.FromStreet = false;
                stop.RetryFrame = frame + NoRoadRetryFrames;
                if (!stop.Roads.None)
                    Mod.Log.Info($"Coach [no road] stop {SkiLog.Ent(stop.Entity)}: no road from {SkiLog.Ent(from)} to {SkiLog.Ent(to)}, no coach; retries every {NoRoadRetryFrames} frames");
                stop.Roads.Failed(stop.ProbeUp);
            }
            DropProbe(ref stop.Probe);
        }

        /// <summary>Same result as TransportVehicleSelectData.cs:168-177 plus TrafficSpawnerAISystem.cs:368-397, for the one prefab instead of a
        /// random bus. A lodge gives the start place through TripSource. A road edge has no Transform, so the coach keeps the one set here.</summary>
        private void Spawn(Stop stop, uint frame, double hour, in PathInformation info)
        {
            EntityCommandBuffer commands = m_Barrier.CreateCommandBuffer();
            Entity bus = Make(commands, EntityManager.GetComponentData<ObjectData>(m_BusPrefab).m_Archetype, m_BusPrefab, stop.Entity, Place(stop.End), new PseudoRandomSeed(SeedOf(0)), new Game.Routes.Color(CoachColor));
            commands.AddComponent(bus, new TripSource(stop.End));
            commands.AddComponent(bus, default(Unspawned));
            DynamicBuffer<PathElement> path = commands.SetBuffer<PathElement>(bus);
            PathUtils.CopyPath(EntityManager.GetBuffer<PathElement>(stop.Probe), default(PathOwner), 0, path);
            commands.SetComponent(bus, new PathOwner(0, PathFlags.Updated));
            stop.RetryFrame = frame + SpawnGuardFrames;   // the barrier plays back at the end of this frame. The vehicle query sees it next tick
            stop.Spawned = true;
            stop.InLodge = math.max(0, stop.InLodge - 1);
            stop.SpawnFrame = frame;
            stop.SpawnHour = hour;
            m_Spawns++;
            Mod.Log.Info($"Coach [spawn] stop {SkiLog.Ent(stop.Entity)}: {SkiBusRideRules.Clock(hour)} from {SkiLog.Ent(stop.End)}, {info.m_Distance:F0} m, {info.m_Duration:F0} s by the pathfinder; " +
                         $"{PlanText(stop)}; spawn {m_Spawns} since the load");
        }

        /// <summary>Where a coach starts at its hill end: the lodge, or the middle of the road edge.</summary>
        private Transform Place(Entity end)
        {
            m_TransformRO.Update(this);   // of a building: no simulation job writes it. The EntityManager would wait for those that move the vehicles
            if (m_TransformRO.TryGetComponent(end, out Transform at))
                return at;
            return EntityManager.TryGetComponent(end, out Curve curve) ? VehicleUtils.CalculateTransform(curve, 0.5f) : new Transform(default, quaternion.identity);
        }

        // ---------------------------------------------------------------- the hill end

        /// <summary>The stop's hill end (SkiBusRules.CoachEnd): the drop-off of its ski area, else the hill lodge with a road, else the road nearest it
        /// within CoachRoadRadiusM, else the nearest billed lodge with a road (the view's CoachLodge), else Null. Cached per stop: searched again when the hill lodge,
        /// its road or the fallback changes, when the road end is gone, and every RoadEndRefreshFrames. A change logs one Coach [end] line.</summary>
        private Entity EndOf(Stop stop, in SkiDaySystem.DepotView view, uint frame)
        {
            Entity fallback = view.CoachLodge != Entity.Null && Alive(view.CoachLodge) ? view.CoachLodge : Entity.Null;
            // our own lodge: its Building moves only when a road is built or removed (Modification4B), so the read-only lookup waits for no
            // simulation job (every tick, per working stop)
            m_BuildingRO.Update(this);
            Entity station = DropOffFor(view, out Entity hill);
            bool hillRoad = hill != Entity.Null && m_BuildingRO.TryGetComponent(hill, out Building building) && building.m_RoadEdge != Entity.Null;
            HillEnd known = stop.HillEnd;
            bool fresh = known.Valid && known.Station == station && known.Hill == hill && known.Fallback == fallback && known.HillRoad == hillRoad &&
                         frame - known.Frame < RoadEndRefreshFrames && (known.Kind != SkiBusRules.CoachEndKind.RoadNearHill || Alive(known.Edge));
            if (!fresh)
            {
                float distance = float.PositiveInfinity;
                Entity edge = station == Entity.Null && hill != Entity.Null && !hillRoad ? NearestRoadEdge(hill, view.Depot, out distance) : Entity.Null;
                var next = new HillEnd
                {
                    Valid = true, HillRoad = hillRoad, Station = station, Hill = hill, Fallback = fallback, DistanceM = distance, Frame = frame,
                    Kind = SkiBusRules.CoachEnd(station != Entity.Null, hill != Entity.Null, hillRoad, distance, fallback != Entity.Null),
                };
                next.Edge = next.Kind == SkiBusRules.CoachEndKind.RoadNearHill ? edge : Entity.Null;
                bool changed = !known.Valid || known.Kind != next.Kind || known.Station != station || known.Edge != next.Edge || known.Hill != hill || known.Fallback != fallback;
                stop.HillEnd = known = next;
                if (changed && stop != m_Ghost)
                    Mod.Log.Info($"Coach [end] stop {SkiLog.Ent(view.Depot)}: {EndText(stop)}");
            }
            switch (known.Kind)
            {
                case SkiBusRules.CoachEndKind.Station: return station;
                case SkiBusRules.CoachEndKind.HillLodge: return hill;
                case SkiBusRules.CoachEndKind.RoadNearHill: return known.Edge;
                case SkiBusRules.CoachEndKind.OtherLodge: return fallback;
                default: return Entity.Null;
            }
        }

        /// <summary>The drop-off where this stop's buses end, and the lodge next to it: the one at the stop's own hill lodge, else the nearest of the ski area. Null:
        /// the area has none, and the lodge is the stop's own.</summary>
        private Entity DropOffFor(in SkiDaySystem.DepotView view, out Entity lodge)
        {
            Entity station = Entity.Null;
            lodge = view.HillLodge != Entity.Null && Alive(view.HillLodge) ? view.HillLodge : Entity.Null;
            float best = float.PositiveInfinity;
            for (int i = 0; i < m_Views.Count; i++)
            {
                SkiDaySystem.DepotView other = m_Views[i];
                float far = other.HillLodge == view.HillLodge ? 0f : SkiDayRules.DistanceXZ(view.Xz, other.Xz);
                if (!other.DropOff || other.Sign != view.Sign || !(far < best) || !Alive(other.Depot) || !Alive(other.HillLodge) ||
                    !m_BuildingRO.TryGetComponent(other.Depot, out Building its) || its.m_RoadEdge == Entity.Null)
                    continue;
                best = far;
                station = other.Depot;
                lodge = other.HillLodge;
            }
            return station;
        }

        /// <summary>The Coach [end] / SkiBus [road] wording of a stop's hill end.</summary>
        private string EndText(Stop stop)
        {
            HillEnd end = stop.HillEnd;
            if (!end.Valid)
                return "unknown";
            string far = float.IsInfinity(end.DistanceM) ? "none" : $"{end.DistanceM:F0} m";
            switch (end.Kind)
            {
                case SkiBusRules.CoachEndKind.Station: return $"station {SkiLog.Ent(end.Station)} (a drop-off, {LodgeWalkM(stop):F0} m from lodge {SkiLog.Ent(end.Hill)})";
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
            float r = SkiBusRules.CoachRoadRadiusM;
            var area = new Bounds2(at.m_Position.xz - r, at.m_Position.xz + r);
            m_RoadXz.Clear();
            CollectRoads(area, highways: false);
            m_RoadEdges.Remove(own);
            foreach (Entity edge in m_RoadEdges)
                m_RoadXz.Add(MathUtils.Position(EntityManager.GetComponentData<Curve>(edge).m_Bezier, 0.5f).xz);
            int best = SkiBusRules.NearestIndex(at.m_Position.xz, m_RoadXz, out distanceM);
            return best >= 0 ? m_RoadEdges[best] : Entity.Null;
        }

        /// <summary>The drivable road edges in this box, into m_RoadEdges. No bus stands or turns on a highway, but it drives on one.</summary>
        private void CollectRoads(Bounds2 area, bool highways)
        {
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
                    if (Drivable(e, highways) && EntityManager.HasComponent<Curve>(e))
                        m_RoadEdges.Add(e);
                }
            }
            finally
            {
                found.Dispose();
            }
        }

        /// <summary>A public road edge with a car lane the coach can use (CarLaneData.m_MaxSize against the bus's size class, the RouteToolSystem
        /// check for a bus line, RouteToolSystem.cs:408).</summary>
        private bool Drivable(Entity e, bool highways)
        {
            if (!EntityManager.HasComponent<Game.Net.Edge>(e) || !EntityManager.HasComponent<Road>(e) || EntityManager.HasComponent<Owner>(e) ||
                EntityManager.HasComponent<Temp>(e) || EntityManager.HasComponent<Deleted>(e))
                return false;
            if (EntityManager.TryGetComponent(e, out Game.Net.Elevation elevation) && math.cmax(elevation.m_Elevation) < 0f)
                return false;   // a tunnel: the coach would turn around out of sight
            if (!EntityManager.TryGetBuffer(e, true, out DynamicBuffer<Game.Net.SubLane> lanes))
                return false;
            for (int i = 0; i < lanes.Length; i++)
                if (CarryBus(lanes[i].m_SubLane, highways))
                    return true;
            return false;
        }

        private bool CarryBus(Entity lane, bool highways = false) =>
            EntityManager.TryGetComponent(lane, out Game.Net.CarLane carLane) &&
            (carLane.m_Flags & (highways ? Game.Net.CarLaneFlags.Forbidden : Game.Net.CarLaneFlags.Forbidden | Game.Net.CarLaneFlags.Highway)) == 0 &&
            EntityManager.TryGetComponent(lane, out PrefabRef its) && EntityManager.TryGetComponent(its.m_Prefab, out CarLaneData data) &&
            (data.m_RoadTypes & RoadTypes.Car) != 0 && (int)data.m_MaxSize >= (int)(EntityManager.TryGetComponent(m_BusPrefab, out CarData car) ? car.m_SizeClass : Game.Vehicles.SizeClass.Large);

        /// <summary>The stop's and the coach's prefab from the prefab catalog's per-load cache (a PrefabID lookup, a name scan only when that
        /// misses). A walk over every building and car prefab by name costs one managed name read per prefab, and a large asset playset
        /// has tens of thousands of them.</summary>
        private bool ResolvePrefabs()
        {
            if (m_BusPrefab != Entity.Null)
                return true;
            m_StopPrefab = m_Catalog.EntityOf(SkiCatalog.Names.BusDepot);
            m_StationPrefab = m_Catalog.EntityOf(SkiCatalog.Names.BusStation);
            if (m_Catalog.TryGetPrefab(nameof(CarPrefab), BusPrefabName, out Entity bus, out PrefabBase _))
            {
                m_BusPrefab = bus;
                m_Seats = EntityManager.TryGetComponent(bus, out PublicTransportVehicleData seats) ? seats.m_PassengerCapacity : 0;
                m_Seeds = SkiBusSeedRules.SeedsFor(m_Seats);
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
