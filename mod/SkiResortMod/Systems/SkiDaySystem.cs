// Ski days: claim at decision. The system acts for a share of residents at home and hotel tourists who just decided to go out (Leisure
// with no venue yet). It names a ski-day lodge with LeisureSystem's own two writes (Leisure.m_TargetAgent + TripNeeded). For a far car trip
// with a free household car, it also uses the public car-reserve queue. The system tracks each claim to arrival or failure, learns speeds
// and confidence per area and class, and publishes one SkiDayAreaView per ski area for the hub. It keeps state in memory only (rules:
// SkiDayRules, timing: SkiDayTiming).
// Phase: GameSimulation, UpdateAfter<SkiDaySystem, Game.Simulation.LeisureSystem> (Mod.cs). Anchor AND interval are load-bearing (every
// pass runs on LeisureSystem's frames). NEVER override GetUpdateOffset. Pause stops it. The Editor never arms it.
// It never reads a citizen, lane or Transform with EntityManager. It never calls CompleteDependency except in the timed `[cost]` pass.
// One-shot "!!!".
// Engine notes: EngineNotes/SkiDaySystem.md

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Game;
using Game.Agents;
using Game.Buildings;
using Game.Citizens;
using Game.Common;
using Game.Companies;
using Game.Events;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using SkiResortMod.Settings;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using static System.FormattableString;
using Purpose = Colossal.Serialization.Entities.Purpose;   // Game.Citizens has a Purpose too

namespace SkiResortMod.Systems
{
    public sealed partial class SkiDaySystem : GameSystemBase
    {
        private static class Tuning
        {
            /// <summary>Passes with work timed for `SkiDays [cost]` (64 × 64 = 4,096 sim frames).</summary>
            public const int CostPasses = 64;
            /// <summary>After CostPasses, wait at most this many more passes with work for a pass after a walk, then time anyway.</summary>
            public const int CostWaitPasses = 4096;
            /// <summary>Snapshot and SiteJob backstop (64 passes = 4,096 sim frames): a lodge moved with no score change.</summary>
            public const int BackstopPasses = 64;
            /// <summary>AreasRead holds at most this long after the arm (2,048 sim frames: about 11 game minutes; the first pass applies
            /// within a game minute), so a pass that never applies cannot hold the floods' session or park the groomers all night.</summary>
            public const uint AreasReadCapFrames = 2048;
            /// <summary>Maximum claims tracked. Above it, there are no new claims. Tracking continues.</summary>
            public const int ClaimsCap = 32768;
            public const float LogWindowS = 10f;
            /// <summary>The `[drift]` line needs at least this many walk passes in the month.</summary>
            public const int DriftMinWalkPasses = 256;
            public const int RingSize = 40;
            /// <summary>Frames after a roll before the ledger check. The delay is past the guest counter's 256-frame leisure scan, its
            /// next-tick apply and its rule. The rule books the last 16 frames of a month into the next.</summary>
            public const uint LedgerCheckDelayFrames = 4096;
            public const int VisitsCapacity = 256;
            /// <summary>Guests followed at once (claim state 4). Above it, guests are "not followed". The system warns once per
            /// load.</summary>
            public const int FollowCap = 256;
            /// <summary>Passes with an area between walker scans (16 × 64 = 1,024 frames). A scan also runs on the hour and on the timed
            /// pass.</summary>
            public const int NearScanPasses = 16;
            /// <summary>Passes with an area between two looks for line stops near the lodges (16 x 64 = 1,024 frames, about 6 game minutes). A new
            /// snapshot looks at once.</summary>
            public const int LineStopPasses = 16;
            /// <summary>Maximum trip-systems change lines written per load. A stop is always logged.</summary>
            public const int TripChangeLines = 8;
        }

        private static readonly string[] s_MonthNames = { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" };

        private const string IdleNoArea = "no ski area";

        // TimeSystem.kTicksPerDay is copied into a static field, so the arm-time compare is a run-time check. A const compare would raise
        // CS0162. Only a rebuild against a changed Game.dll can trip it.
        private static readonly int s_GameTicksPerDay = TimeSystem.kTicksPerDay;

        private SimulationSystem m_Simulation;
        private TimeSystem m_Time;
        private ClimateSystem m_Climate;
        private PrefabSystem m_Prefabs;                      // the climate's winter (SkiClimateCalendar)
        private CitizenBehaviorSystem m_Behavior;
        private Game.UI.NameSystem m_NameSystem;
        private SkiResortAttractivenessSystem m_Attraction;
        private SeasonGoalSystem m_Goals;          // the goals reached last season
        private ResortStarSystem m_Stars;          // what each area is known for
        private SkiSeasonSystem m_SeasonOpen;
        private SkiOperationsSystem m_Operations;   // what missed grooming costs in guests
        private SkiLiftTicketSystem m_Ticket;
        private SnowLineSystem m_SnowLine;
        private LiftCensusSystem m_LiftCensus;
        private SkiLodgeParkingSystem m_Parking; // registered after us. It is resolved at each load (null-safe)
        // 1.0.5 parking gate (BuildParkingPools, main thread before each pass): per lodge its pool (-1 ungated), per pool the car room.
        private NativeList<int> m_LodgePool, m_PoolRoom;
        private readonly List<int> m_PoolSpaces = new List<int>(4), m_PoolParked = new List<int>(4), m_PoolInbound = new List<int>(4);
        private readonly List<bool> m_PoolWasFull = new List<bool>(4);
        private readonly List<double> m_PoolShare = new List<double>(4);   // the pool's drive share (SkiDayRules.DriveShare of its areas' car tracks)
        private int m_ParkingLines;   // gate open / full lines this load (capped)
        private SkiDayLunchShareSystem m_Lunch;  // 1.0.5 lunch share: gets the claimed citizens and the lodges after each pass (null-safe)
        private SkiGuestCounterSystem m_Counter; // registered before us (Mod.cs). Read only
        // The six vanilla trip systems whose ComponentSystemBase.Enabled is read at each Game load and every armed pass. SystemOrder
        // registers all six before any mod's OnLoad (SystemOrder.cs:352-353, :375, :377, :393-394; GameManager.cs:615 before :618, 1.6.2
        // :621, :624), so OnCreate finds them. A null reads "missing".
        private LeisureSystem m_LeisureSys;
        private TripNeededSystem m_TripNeededSys;
        private ResidentAISystem m_ResidentAI;
        private ResidentAISystem.Actions m_ResidentActions;
        private ResourceBuyerSystem m_ResourceBuyer;

        private int m_LeisureInterval = 64;   // what GetUpdateInterval returns (64 unless LS's is a power of two >= 16)
        private int m_LeisureIntervalRaw = 64, m_TripInterval = 16, m_BehaviorInterval = 16, m_BehaviorOffset = 11;

        private EntityQuery m_CandidateQuery, m_LeisureQuery, m_TouristQuery, m_OccupantQuery, m_MeetingQuery;
        private EntityTypeHandle m_EntityType;
        private ComponentTypeHandle<Citizen> m_CitizenType;
        private ComponentTypeHandle<Leisure> m_LeisureType;            // RW (the claim)
        private BufferTypeHandle<TripNeeded> m_TripType;               // RW (the claim)
        private ComponentTypeHandle<CurrentBuilding> m_CurrentBuildingType;
        private ComponentTypeHandle<HouseholdMember> m_HouseholdMemberType;
        private SharedComponentTypeHandle<UpdateFrame> m_UpdateFrameType;
        private ComponentTypeHandle<TouristHousehold> m_TouristHouseholdType;
        private BufferTypeHandle<HouseholdCitizen> m_HouseholdCitizenType;
        private ComponentTypeHandle<CoordinatedMeeting> m_MeetingType;
        private ComponentLookup<Leisure> m_LeisureLookup;
        private ComponentLookup<CurrentBuilding> m_CurrentBuildingLookup;
        private ComponentLookup<Household> m_HouseholdLookup;
        private ComponentLookup<PropertyRenter> m_PropertyRenterLookup;
        private ComponentLookup<TouristHousehold> m_TouristHouseholdLookup;
        private ComponentLookup<CommuterHousehold> m_CommuterLookup;
        private ComponentLookup<HomelessHousehold> m_HomelessLookup;
        private ComponentLookup<MovingAway> m_MovingAwayLookup;
        private ComponentLookup<AttendingEvent> m_AttendingEventLookup;
        private EntityStorageInfoLookup m_EntityLookup;   // AttendingEvent.IsActive (game 1.7)
        private ComponentLookup<LodgingSeeker> m_LodgingSeekerLookup;
        private ComponentLookup<LodgingProvider> m_LodgingProviderLookup;
        private ComponentLookup<HouseholdNeed> m_HouseholdNeedLookup;
        private ComponentLookup<CarKeeper> m_CarKeeperLookup;
        private ComponentLookup<BicycleOwner> m_BicycleOwnerLookup;
        private ComponentLookup<Game.Vehicles.PersonalCar> m_PersonalCarLookup;
        private ComponentLookup<Game.Vehicles.ParkedCar> m_ParkedCarLookup;
        private BufferLookup<Game.Vehicles.OwnedVehicle> m_OwnedVehicleLookup;
        private BufferLookup<HouseholdCitizen> m_HouseholdCitizenLookup;          // the guests' budgets (ClaimJob.BudgetOf)
        private BufferLookup<Game.Economy.Resources> m_HouseholdMoneyLookup;
        private ComponentLookup<Game.Objects.Transform> m_TransformLookup;
        // TryCopyPresaleInputs' inactive lodge positions (the RO lookup idiom: a lodge is a static object; EntityManager's read of
        // Transform waited for every move job of the city, from the reach census and the pass sale)
        private ComponentLookup<Game.Objects.Transform> m_LodgeTransformRO;
        private ComponentLookup<Game.Areas.Geometry> m_GeometryLookup;
        private BufferLookup<Game.Areas.Node> m_NodeLookup;
        private ComponentLookup<Building> m_BuildingLookup;
        private ComponentLookup<Destroyed> m_DestroyedLookup;
        private ComponentLookup<Deleted> m_DeletedLookup;
        private ComponentLookup<Game.Buildings.LeisureProvider> m_LeisureProviderLookup;
        private ComponentLookup<SkiSeasonPass> m_SeasonPassLookup; // a holder gets P = 1 in the chance
        private ComponentLookup<SkiSeasonPassArea> m_SeasonPassAreaLookup; // where the pass is good
        private ComponentLookup<Game.Objects.OutsideConnection> m_OutsideConnectionLookup;
        private ComponentLookup<Worker> m_WorkerLookup;
        private ComponentLookup<AttendingMeeting> m_AttendingMeetingLookup;
        private ComponentLookup<Citizen> m_CitizenLookup;
        // LeisureConfigData.m_LeisureCounterSeekThreshold, read at load by CapLine (0 until then: SkiDayTiming.NeedMetFrames reads 13).
        private int m_SeekThreshold;
        private ComponentLookup<TravelPurpose> m_TravelPurposeLookup;
        private ComponentLookup<Game.Citizens.CurrentTransport> m_CurrentTransportLookup;
        private ComponentLookup<Game.Creatures.CurrentVehicle> m_CurrentVehicleLookup;
        private ComponentLookup<Game.Creatures.Divert> m_DivertLookup;
        private ComponentLookup<Game.Pathfind.PathOwner> m_PathOwnerLookup;
        private ComponentLookup<Game.Prefabs.PrefabRef> m_PrefabRefLookup;
        private ComponentLookup<Game.Vehicles.Controller> m_ControllerLookup;
        private ComponentLookup<Game.Vehicles.Bicycle> m_BicycleLookup;
        private ComponentLookup<Game.Vehicles.Taxi> m_TaxiLookup;
        private ComponentLookup<Game.Vehicles.PublicTransport> m_PublicTransportLookup;
        private ComponentLookup<Game.Prefabs.PublicTransportVehicleData> m_TransportVehicleDataLookup;
        private ComponentLookup<Game.Routes.CurrentRoute> m_CurrentRouteLookup;     // the fare (ResolveJob.FareOf)
        private ComponentLookup<Game.Routes.TransportLine> m_TransportLineLookup;   // the fare (ResolveJob.FareOf)
        private ComponentLookup<HealthProblem> m_HealthProblemLookup;
        private ComponentLookup<HouseholdMember> m_HouseholdMemberLookup;
        private ComponentLookup<Game.Companies.ResourceBuyer> m_ResourceBuyerLookup;
        private BufferLookup<TripNeeded> m_TripLookup;   // RO (ResolveJob). ClaimJob's RW type handle is scheduled after it
        // ResolveJob's Leisure lookup is read-write (the deadline pull). The rule is one access mode per type per job. ClaimJob's RW type
        // handle runs after it. CensusJob keeps the read-only m_LeisureLookup after ClaimJob.
        private ComponentLookup<Leisure> m_LeisureRW;
        private ComponentLookup<Game.Citizens.Student> m_StudentLookup;   // Game.Buildings has a Student too
        private ComponentLookup<Game.City.Population> m_PopulationLookup;
        private ComponentLookup<Game.Creatures.Resident> m_ResidentLookup;
        private EntityQuery m_EconomyQuery, m_TimeDataQuery, m_PopulationQuery, m_TripPriorityQuery, m_WalkerQuery, m_StopPointQuery, m_LineStopQuery;
        private ComponentTypeHandle<Game.Creatures.Resident> m_ResidentType;
        private ComponentTypeHandle<Game.Objects.Transform> m_TransformType;
        private ComponentTypeHandle<Game.Creatures.CurrentVehicle> m_CurrentVehicleType;
        private ComponentTypeHandle<Game.Creatures.Divert> m_DivertType;
        private ComponentTypeHandle<Game.Pathfind.PathOwner> m_PathOwnerType;
        private ComponentTypeHandle<Game.Objects.Unspawned> m_UnspawnedType;
        private ComponentTypeHandle<Game.Routes.WaitingPassengers> m_WaitingPassengersType;
        private ComponentTypeHandle<Game.Routes.Position> m_RoutePositionType;
        private ComponentTypeHandle<Game.Routes.Connected> m_ConnectedType;
        private ComponentTypeHandle<Owner> m_OwnerType;
        private ComponentLookup<Game.Routes.RouteInfo> m_RouteInfoLookup;
        private ComponentLookup<Game.Routes.TransportStop> m_LineStopStateLookup;
        private BufferLookup<Game.Routes.RouteSegment> m_RouteSegmentLookup;
        private BufferLookup<Game.Routes.RouteVehicle> m_RouteVehicleLookup;

        private NativeList<SkiDayClaim> m_Claims;
        private NativeList<AreaJob> m_Areas;
        private NativeList<LodgeJob> m_Lodges;
        private NativeList<SiteOut> m_SiteOut;
        private NativeList<byte> m_LineStops;   // LineStopJob: 1 = a served line stop near the lodge, aligned with m_Lodges
        private NativeList<Entity> m_ClosedLodges;     // the areas' lodges closed now, for the pass sale ...
        private NativeList<byte> m_ClosedLineStops;    // ... and LineStopJob's answer for them
        private NativeList<byte> m_PresaleLines;       // TryCopyPresaleInputs: a line stop near the target, aligned with its positions
        private NativeList<Entity> m_SiteRuns, m_SiteStations;
        // T2c: a trail member has no Geometry / Node. Its outline ring (the catalog row's OutlineXZ) goes to the site job here: per site run
        // (aligned with m_SiteRuns) the span (start, count) in m_SiteRingPoints, count 0 for an area run.
        private NativeList<int2> m_SiteRunRings;
        private NativeList<float2> m_SiteRingPoints;
        private NativeList<float2> m_RoomTargets;   // RoomPass: TryCopyPresaleInputs' target positions (not read)
        private SkiRunCatalogSystem m_Catalog;
        private SkiPrefabCatalogSystem m_PrefabCatalog;
        private NativeList<SkiDayRules.ClassTrack> m_Tracks;   // RW in ResolveJob, RO in ClaimJob
        private NativeList<ClaimOut> m_ClaimOut;
        private NativeList<ResolveOut> m_ResolveOut;           // areas + 1 (orphan row)
        private NativeList<byte> m_LodgeReject;
        private readonly List<Entity> m_DepotScratch = new List<Entity>(2);
        private readonly List<bool> m_DepotRoadScratch = new List<bool>(2);
        private readonly List<DepotView> m_DepotViews = new List<DepotView>(2);
        private readonly List<HillView> m_Hills = new List<HillView>(8);
        private NativeList<int> m_LodgeCarFails;
        private NativeList<byte> m_LodgePresale;   // ClaimJob.LodgePresale, aligned with m_Lodges
        private readonly System.Collections.Generic.List<SkiResortAttractivenessSystem.LodgeInfo> m_PresaleInactive =
            new System.Collections.Generic.List<SkiResortAttractivenessSystem.LodgeInfo>(4);
        private NativeList<int> m_ActiveNow;
        private NativeArray<int> m_PassStats;                   // Stat.Count
        private NativeArray<int> m_Census;                      // Census.Count
        private NativeList<int> m_Occupants;                    // lodges × Occupant.Kinds
        private NativeList<TravelingOuting> m_Traveling;
        private NativeParallelHashMap<Entity, int> m_AreaOfSign, m_LodgeIndex;
        // Measure rows, sized where m_ResolveOut / m_ClaimOut are sized. Also the ring of ended ski days and its state ([0] next slot, [1]
        // records this load).
        private NativeList<int> m_ResolveMeasure;               // (areas + 1) × RM.Count, zeroed by ResolveJob
        private NativeList<double> m_ResolveHours;              // (areas + 1) × RH.Count, zeroed by ResolveJob
        private NativeList<int> m_ClaimMeasure;                 // areas × CM.Count, zeroed before ClaimJob
        private NativeArray<ClaimRecord> m_Ring;                // Tuning.RingSize
        private NativeArray<int> m_RingState;                   // 2
        private NativeList<ResidentNote> m_ResidentNotes;
        // NearJob's per-lodge result (aligned with m_Lodges) and its totals ([0] walkers scanned, [1] line stop points scanned).
        private NativeList<NearOut> m_NearOut;
        private NativeArray<int> m_NearTotals;
        // day skiers in lift custody (citizen -> lodge), filled from SkiRiderSystem before the resolve job: they count as at their
        // lodge. And the rider system's Close lift revision (a change re-reads the lift term).
        private NativeParallelHashMap<Entity, Entity> m_Custody;
        private SkiLiftChargeSystem m_LiftCharge;
        private SkiLiftChargeSystem LiftCharge => m_LiftCharge ??= World.GetOrCreateSystemManaged<SkiLiftChargeSystem>();
        private SkiRiderSystem m_RiderSys;
        private ChairPinSystem m_ChairPin;     // The live ride pitch of each lift (TryGetLoop) for the lift term
        private int m_SnapServiceRevision;
        private int m_SnapCutOff = int.MinValue;   // SkiHazardSystem.CutOffRevision at the last snapshot
        private JobHandle m_PassHandle;
        private bool m_PassInFlight, m_CensusInFlight, m_NearInFlight;
        /// <summary>What a budget of 1 is (SkiBudgetRules), from the game's economy parameters at the last pass. The ticket system reads it too.</summary>
        internal SkiBudgetRules.Refs BudgetRefs { get; private set; }
        private bool m_BeforeLoadDue;   // FindBeforeLoadJob: once per load, on the first pass with a lodge
        private NativeList<Entity> m_BeforeLoadGuests;   // the residents it found who are still on their ski day (CountBeforeLoadJob)

        private readonly Dictionary<Entity, AreaMemory> m_State = new Dictionary<Entity, AreaMemory>();   // by sign
        private readonly Dictionary<Entity, SkiDayAreaView> m_Views = new Dictionary<Entity, SkiDayAreaView>();
        private readonly Dictionary<Entity, int> m_CarFailsByLodge = new Dictionary<Entity, int>();      // this load
        private readonly Dictionary<Entity, uint> m_TravelingSince = new Dictionary<Entity, uint>(); // maps a meeting to its first census frame
        private readonly Dictionary<Entity, Occupants> m_OccupantsByLodge = new Dictionary<Entity, Occupants>();
        private readonly HashSet<Entity> m_SeenMeetings = new HashSet<Entity>();
        private readonly List<Entity> m_PruneScratch = new List<Entity>(8);
        private readonly List<Entity> m_SignScratch = new List<Entity>(4);
        private readonly List<SkiResortAttractivenessSystem.LodgeInfo> m_LodgeInfoScratch = new List<SkiResortAttractivenessSystem.LodgeInfo>(4);
        private readonly List<Entity> m_RunScratch = new List<Entity>(16);
        private readonly List<Entity> m_StationScratch = new List<Entity>(8);
        private readonly List<Entity> m_SnapSigns = new List<Entity>(4);       // signs of the current snapshot
        private readonly List<AreaInfo> m_AreaInfo = new List<AreaInfo>(4);    // managed per-area values of the snapshot
        private readonly List<Entity> m_DumpSigns = new List<Entity>(4);       // signs of the last applied pass
        private readonly List<DumpLodge> m_DumpLodges = new List<DumpLodge>(8);
        private readonly int[] m_LastPassStats = new int[Stat.Count];
        private readonly int[] m_CensusLast = new int[Census.Count];
        private readonly float[] m_Precip = new float[SkiDayRules.SnowHourSamples];    // newest at index 0
        private readonly float[] m_Ambient = new float[SkiDayRules.SnowHourSamples];
        private readonly FoldedLog m_AreaLog = new FoldedLog("SkiDays [area] ", "change(s)", Tuning.LogWindowS);
        private readonly FoldedLog m_LodgesLog = new FoldedLog("SkiDays [lodges] ", "change(s)", Tuning.LogWindowS);
        private readonly FoldedLog m_SettingsLog = new FoldedLog("SkiDays [settings] ", "change(s)", Tuning.LogWindowS);
        private readonly FoldedLog m_ReachLog = new FoldedLog("SkiDays [reach] ", "change(s)", Tuning.LogWindowS); // on and off
        private FoldedLog[] m_Logs;   // the four (OnCreate)
        private readonly ClaimRecord[] m_RingCopy = new ClaimRecord[Tuning.RingSize];
        // Resident ski-day arrivals of the month in progress and of the closed month awaiting its
        // ledger check (swapped at a roll, so not readonly).
        private List<ResidentVisit> m_VisitsThis = new List<ResidentVisit>(Tuning.VisitsCapacity);
        private List<ResidentVisit> m_VisitsClosed = new List<ResidentVisit>(Tuning.VisitsCapacity);
        private readonly Dictionary<Entity, VisitTally> m_LedgerTally = new Dictionary<Entity, VisitTally>(Tuning.VisitsCapacity);
        private float[] m_YearPrecip, m_YearAmbient, m_YearCloud;   // cloudiness beside them (storm holds)
        private bool[] m_YearSnow;
        private float[] m_YearFresh; // per hour, the fresh snow at the area's top (SkiDayRules.FreshOfHour)
        private readonly int[] m_YearMarks = new int[12];
        private readonly int[] m_YearSnowHours = new int[12];
        // Last walker scan per lodge (the DUMP) and this game hour's accumulators (the hourly `[near]` line). Values only. No allocation
        // after warm-up.
        private readonly Dictionary<Entity, NearCopy> m_NearByLodge = new Dictionary<Entity, NearCopy>(8);
        private readonly Dictionary<Entity, NearHour> m_NearHour = new Dictionary<Entity, NearHour>(8);

        private bool m_Armed, m_Disabled, m_CapWarned, m_DriftWarned, m_Idle;
        private ErrorLatch m_Error;
        private string m_IdleReason;
        private SkiDayRules.MonthFlags m_Month;
        private SkiDayCityMonth m_CityThis;
        private SkiDayRules.Knobs m_Knobs;
        private int m_PriceRevision = int.MinValue;   // SkiLiftTicketSystem.PriceRevision at the last snapshot
        private bool m_KnobsKnown;
        private bool m_SnapshotValid, m_SiteDue, m_CensusDue;
        private bool m_LineDue;   // LineStopJob runs in the next pass with an area
        private int m_LinePasses;
        // A developer switch for a comparison in one build (bridge op `market`, `lineTrust`): false = no line stop counts.
        // Not an option, not saved, and a load keeps it.
        private bool m_LineTrustOn = true;
        private int m_SnapGeneration, m_SnapLodgeRevision, m_SnapLiftRevision, m_SnapHourKey, m_PassesSinceRebuild;
        private int m_HourKey = -1;
        private bool m_RingValid;
        private float m_BaseHeight, m_Lapse, m_Freezing;
        private uint m_PassFrame, m_LastPassFrame, m_CensusFrame, m_CensusAppliedFrame;
        // the clock, day and tilt option of the pass in flight (Schedule), read by ClaimJob (TiltOn) and the trip day (TripDayPass).
        private float m_PassClock;
        private int m_PassDay = SkiDayRules.NoMonth;
        private bool m_PassTiltOn = SkiResortSettings.DefaultMorningTilt;
        // the trip measure of the game day in progress (SkiDayTripDay), its hour (-1 none) and the outing totals booked so far.
        private readonly SkiDayTripDay m_TripDay = new SkiDayTripDay();
        private int m_TripHour = -1;
        private long m_OutingPeopleSeen, m_OutingPartiesSeen, m_OutingAtLodgeSeen;
        private bool m_LastPassKnown, m_CensusKnown;
        // AreasRead: a pass applied this load, or the snapshot holds no area; AreasReadCapFrames after the arm it is read regardless
        private bool m_AreasRead, m_AreasReadCapped;   // capped: read without a pass (AreasReadCap)
        private uint m_ArmedFrame;
        private long m_PassesLoad, m_WalkPassesLoad, m_Rebuilds, m_SiteJobs;
        private int m_TrackedLast, m_OnTheWayLast, m_OnSiteLast;
        // This load's outcome totals (DUMP line 1). m_LoadArrivedNoLeisure counts only citizens that still exist when found in the lodge
        // with Leisure gone. They are booked as arrivals (visit ended "removed (on arrival)"). A deleted citizen stays a failure.
        private long m_LoadSent, m_LoadCars, m_LoadArrived, m_LoadGone, m_LoadRetargeted, m_LoadRetargetedAtOrigin,
                     m_LoadExpired, m_LoadLeft, m_LoadArrivedNoLeisure, m_LoadOrphaned;
        private int m_CostPasses, m_CostWait, m_CostMeasurements, m_CostArmDay = int.MinValue;
        private double m_CostSumMs, m_CostMaxMs, m_RebuildSumMs, m_RebuildMaxMs, m_CostWaitMs, m_OwnWaitMs;
        // the step clock of the pass under way (after apply, month, census and scan, climate, snapshot, schedule) and the steps of the
        // slowest measured pass (ms)
        private readonly long[] m_StepAt = new long[6];
        private readonly double[] m_CostMaxSteps = new double[6];

        /// <summary>This pass is the slowest measured so far: its steps from the step clock (<paramref name=t0/> the pass's
        /// start).</summary>
        private void NoteSlowestSteps(long t0)
        {
            long prev = t0;
            for (int i = 0; i < m_StepAt.Length; i++)
            {
                long at = m_StepAt[i] >= prev ? m_StepAt[i] : prev;   // a step the pass skipped (an early return) counts 0
                m_CostMaxSteps[i] = SkiFrameCost.TicksMs(at - prev);
                prev = at;
            }
        }

        /// <summary>The slowest measured pass's steps for the [cost] line.</summary>
        private string SlowestStepsText() =>
            Invariant($"slowest pass: apply {m_CostMaxSteps[0]:F3} ms, month and day {m_CostMaxSteps[1]:F3} ms, census and walker scan ") +
            Invariant($"{m_CostMaxSteps[2]:F3} ms, climate and hour {m_CostMaxSteps[3]:F3} ms, snapshot and powder {m_CostMaxSteps[4]:F3} ms, ") +
            Invariant($"schedule {m_CostMaxSteps[5]:F3} ms");
        private bool m_CostLogged, m_CostFirstSkipped;
        private int m_LeavingLast, m_WatchingLast, m_RingCopyNext, m_RingCopyTotal;
        private uint m_MonthStartFrame;
        private bool m_HasMonthStart;
        private bool m_MonthByJump; // the month in progress started at a calendar jump, not at the load
        private int m_VisitsClosedKey = SkiDayRules.NoMonth;
        private uint m_VisitsClosedAt;
        private bool m_LedgerCheckDue;
        private string m_LastLedgerCheck;
        private Entity m_YearClimate;
        private int m_YearDays, m_YearYear;
        private bool m_YearValid;
        private double m_YearSampleMs;
        // ++ at every refill of the year samples (an area's table is stale while its generation differs).
        private int m_YearGeneration;
        private string m_YearWhy;
        // Trip systems' found / on masks (SkiDayRules.Trip… bits), changes seen during play, hub label and blocking flag. The masks are
        // "all on" until read, so an Editor load reports the game's own planner.
        private int m_TripFound = SkiDayRules.TripAll, m_TripOn = SkiDayRules.TripAll, m_TripChanges;
        private string m_TripLabel = "";
        private bool m_TripBlocks;
        private SkiDayRules.TripKnobs m_TripKnobs = SkiDayRules.DefaultTripKnobs();
        // The measurement in progress was re-armed at midday (not the load's). A day change before its line writes it partial.
        private bool m_CostByRearm;
        private int m_FollowingLast, m_SentLast;
        private bool m_FollowWarned;
        // Walker scan schedule (due flag, passes since the last scan, its frame and minute), this game hour's scans, and the climate hour
        // step. The code stores the step before ClimateTick's no-climate return, so the hourly line never stops silently.
        private bool m_NearDue, m_NearKnown;
        private int m_NearPasses, m_NearMinute, m_NearHourScans, m_HourStep;
        private uint m_NearFrame;


        internal bool IsArmed => m_Armed && !m_Disabled;

        /// <summary>Moves at load, arm, area-set change and when any published view changed (at most once per pass). Compare it for
        /// equality.</summary>
        internal int Revision { get; private set; }

        /// <summary>The month this system counts in (SkiMoneyRules.MonthKey, NoMonth before its first pass). It can trail the guest
        /// counter's month by up to one pass.</summary>
        internal int MonthKey => m_Month.Key;

        /// <summary>Last month is known but partial (since load, since a jump, or short). Its ski-day count is not whole.</summary>
        internal bool LastMonthPartial => m_Month.LastKnown && m_Month.LastSinceLoad;

        /// <summary>1.0.3 destination pass: the area's ticket price tolerance at the last pass (the best passing lodge's, as the send's chance
        /// reads it). 0 for an unarmed or unknown sign, or before the area's first pass. Main thread, no job sync.</summary>
        internal int PriceToleranceOf(Entity sign)
            => IsArmed && m_State.TryGetValue(sign, out AreaMemory mem) && mem.HasPass ? mem.PriceTolerance : 0;

        /// <summary>The same tolerance, and whether it is known: false for an unarmed or unknown sign, or before the area's first
        /// pass (PriceToleranceOf answers 0 then). The hub shows "–" while it is unknown. Main thread, no job sync.</summary>
        internal bool TryPriceToleranceOf(Entity sign, out int tolerance)
        {
            if (IsArmed && m_State.TryGetValue(sign, out AreaMemory mem) && mem.HasPass)
            {
                tolerance = mem.PriceTolerance;
                return true;
            }
            tolerance = -1;
            return false;
        }

        /// <summary>Whether the area's night run was open at its last pass (its closing is SkiDayRules.CloseHourOf of it: the hub's
        /// "Last ride" line). False for an unarmed or unknown sign, or before the area's first pass. Main thread, no job sync.</summary>
        internal bool TryNightRunOpen(Entity sign, out bool nightRunOpen)
        {
            if (IsArmed && m_State.TryGetValue(sign, out AreaMemory mem) && mem.HasPass)
            {
                nightRunOpen = mem.NightRunOpen;
                return true;
            }
            nightRunOpen = false;
            return false;
        }

        /// <summary>The area had no room for one more guest at its last pass: whoever wanted to come stayed away. Main thread, no job sync.
        /// <paramref name="limit"/> = what sets its room: its trails, lodges or lifts. Never the parking, which holds back only guests who drive.</summary>
        internal bool IsFull(Entity sign, out SkiDayLimit limit)
        {
            limit = SkiDayLimit.None;
            if (!IsArmed || !m_State.TryGetValue(sign, out AreaMemory mem) || !mem.HasPass || mem.State != (byte)SkiDayRules.AreaState.Full)
                return false;
            limit = (SkiDayLimit)mem.Limit;
            return true;
        }

        private SkiDaylightSystem m_Daylight;
        private SkiDaylightSystem Daylight => m_Daylight ??= World.GetOrCreateSystemManaged<SkiDaylightSystem>();

        /// <summary>Some area with a pass is in its lift hours at <paramref name="hour"/> (DarkSignalRules.LiftSession: not off-season,
        /// from <paramref name="leadHours"/> before the opening to <paramref name="lagHours"/> after its own closing, 22:00 with its night
        /// run open, else sunset). The floods' gate (SkiDarkSignalSystem, lag FloodGraceHours) and the groomers' park window (SkiGroomerSystem). An area
        /// whose night run is not known yet (after a load, until a pass on a released score) reads <paramref name="nightWhenUnknown"/>
        /// (DarkSignalRules.SessionNightRun), and with <paramref name="seasons"/> given, whether its own season is open; before the areas are
        /// read (AreasRead) one such area is assumed (DarkSignalRules.SessionBeforeAreasRead). Main thread, no allocation.</summary>
        internal bool AnyLiftSession(OffSeasonStaffSystem offSeason, double hour, double leadHours, double lagHours, bool nightWhenUnknown,
                                     SkiSeasonSystem seasons = null)
        {
            if (!IsArmed)
                return false;
            double dayClose = Daylight.DayClose;
            if (!m_AreasRead)
                return DarkSignalRules.SessionBeforeAreasRead(nightWhenUnknown, hour, leadHours, lagHours, dayClose);
            foreach (KeyValuePair<Entity, AreaMemory> pair in m_State)
            {
                AreaMemory mem = pair.Value;
                bool unknown = seasons != null && !mem.NightKnown ? seasons.IsOpen(pair.Key) : nightWhenUnknown;
                if (InSession(pair.Key, mem, offSeason, hour, leadHours, lagHours, unknown, dayClose))
                    return true;
            }
            return false;
        }

        /// <summary>AnyLiftSession for one area. A sign no pass has read yet (just placed) answers as before the areas are read; after the cap
        /// without a pass (AreasReadCap) it is in no session.</summary>
        internal bool LiftSessionOf(Entity sign, OffSeasonStaffSystem offSeason, double hour, double leadHours, double lagHours, bool nightWhenUnknown)
        {
            if (!IsArmed)
                return false;
            AreaMemory mem = null;
            bool read = m_AreasRead && m_State.TryGetValue(sign, out mem) && mem.HasPass;
            if (!read && m_AreasReadCapped)
                return false;
            return DarkSignalRules.AreaSession(read, read && mem.NightKnown, read && mem.NightRunOpen, read && offSeason != null && offSeason.IsOffSeason(sign),
                                               nightWhenUnknown, hour, leadHours, lagHours, Daylight.DayClose);
        }

        private static bool InSession(Entity sign, AreaMemory mem, OffSeasonStaffSystem offSeason, double hour, double leadHours, double lagHours,
                                      bool nightWhenUnknown, double dayClose) =>
            mem.HasPass && DarkSignalRules.LiftSession(DarkSignalRules.SessionNightRun(mem.NightKnown, mem.NightRunOpen, nightWhenUnknown),
                                                       offSeason != null && offSeason.IsOffSeason(sign), hour, leadHours, lagHours, dayClose);

        /// <summary>The areas are read this load: a pass applied (every area of the snapshot has one) or the snapshot holds no area. Before
        /// that AnyLiftSession reads DarkSignalRules.SessionBeforeAreasRead. True while not armed (no session at all).</summary>
        internal bool AreasRead => !IsArmed || m_AreasRead;

        /// <summary>Ends the wait for the first pass AreasReadCapFrames after the arm, with one line.</summary>
        private void AreasReadCap()
        {
            if (m_AreasRead || m_Simulation.frameIndex - m_ArmedFrame < Tuning.AreasReadCapFrames)
                return;
            m_AreasRead = m_AreasReadCapped = true;
            Mod.Log.Warn(Invariant($"SkiDays: no pass applied {Tuning.AreasReadCapFrames} frames after the arm; the floods and the groomers ") +
                         "read the areas as they are now (none with a pass: no lift hours)");
        }

        /// <summary>TryNightRunOpen, but true only after a pass that ran on a known, released score. After a load the passes run on a held
        /// score first (the attractiveness first write waits for the snow and the ratings), and a held or missing score reads "no night
        /// run": the patrol took the day closing on a night-run day. Main thread, no job sync.</summary>
        internal bool TryNightRunKnown(Entity sign, out bool nightRunOpen)
        {
            if (IsArmed && m_State.TryGetValue(sign, out AreaMemory mem) && mem.HasPass && mem.NightKnown)
            {
                nightRunOpen = mem.NightRunOpen;
                return true;
            }
            nightRunOpen = false;
            return false;
        }

        /// <summary>Whether the area of <paramref name="lodge"/> had its night run open at its last pass (its lifts close at 22:00, else
        /// at sunset): SkiRiderSystem's outing stay never passes it. False for a lodge in no armed area. Main thread; completes the pass first
        /// (as CopyClaimedCitizens).</summary>
        internal bool TryLodgeNightRun(Entity lodge, out bool nightRunOpen)
        {
            nightRunOpen = false;
            Entity sign = SignOfLodge(lodge);
            return sign != Entity.Null && TryNightRunOpen(sign, out nightRunOpen);
        }

        /// <summary>The sign of the area <paramref name="lodge"/> belongs to (Null for none or an unarmed system). Main thread; completes
        /// the pass first (as CopyClaimedCitizens).</summary>
        internal Entity SignOfLodge(Entity lodge)
        {
            if (!IsArmed || lodge == Entity.Null || !m_Areas.IsCreated || !m_Lodges.IsCreated || !m_LodgeIndex.IsCreated || !m_AreaOfSign.IsCreated)
                return Entity.Null;
            m_PassHandle.Complete();
            return SignOfTarget(lodge);
        }

        /// <summary>The last pass's view of the sign. Main thread, no job sync. Returns false for an unarmed or unknown sign.</summary>
        internal bool TryGetArea(Entity sign, out SkiDayAreaView view)
        {
            if (!IsArmed)
            {
                view = default;
                return false;
            }
            return m_Views.TryGetValue(sign, out view);
        }

        /// <summary>The ski-day inputs of a resident household's chance at the sign's area, for the pre-season pass sale. They are copied
        /// from the area snapshot the decision job reads, so the sale job rates a household with the same numbers. The inputs are:
        /// the attraction and school factor as if fully open (AreaScoreView.PresaleResult), price tolerance, the three class confidences,
        /// the knobs, and the xz of every lodge that passes or would pass if it were active (Base road, with a position: SkiDayTargets's set
        /// without the open-today test). The xz values go into <paramref name="targetXz"/> (cleared first). Main thread. It COMPLETES the
        /// pass handle (the jobs write LodgePresale, the site list and the tracks). This is a sync point, once per area per season.
        /// NotReady: unarmed or unknown sign, or no score yet (first-write hold). NoTarget: the area has no such lodge.</summary>
        /// <summary>The citizens of every tracked ski day on the way or on site (states 0 and 1) into <paramref name="into"/> (cleared
        /// first). Main thread. It COMPLETES the pass handle (the jobs write the claim list), a sync point once per guest-counter leisure scan
        /// (256 frames), the TryCopyPresaleInputs precedent. Empty while unarmed or switched off (layout guard): no ski day, no leisure guest.
        /// 1.0.5: SkiGuestCounterSystem counts a leisure guest only when this set holds it (game 1.7.0f1 sends vanilla leisure seekers of
        /// every type to our lodges, leisure types became preferences).</summary>
        /// <summary>1.0.5 parking gate: groups the road lodges with a finished parking census into pools (centers within
        /// SkiDayRules.ParkingPoolM: their 600 m circles can share spaces) and gives each pool its car room = SkiDayRules.CarRoom(the largest
        /// member's spaces with its parked count, Σ our car guests on the way to any member). A lodge without a census, a depot and a roadless
        /// lodge are ungated (-1). Main thread, the previous pass is complete; the census is managed data (no sync). Logs a pool's turn to full
        /// and back (at most 60 lines a load).</summary>
        private void BuildParkingPools()
        {
            int n = m_Lodges.Length;
            m_LodgePool.Resize(n, NativeArrayOptions.ClearMemory);
            m_PoolRoom.Clear();
            var spaces = new int[n];
            var parked = new int[n];
            var pos = new float2[n];
            var gated = new bool[n];
            for (int li = 0; li < n; li++)
            {
                m_LodgePool[li] = -1;
                LodgeJob lj = m_Lodges[li];
                if (m_Parking == null || lj.IsDepot != 0 || lj.NoRoadNeeded != 0 || lj.Merged != 0 || lj.Lodge == Entity.Null)
                    continue;
                if (!m_Parking.TryGetParking(lj.Lodge, out LodgeParking p) || !p.Done)
                    continue;
                gated[li] = true;
                spaces[li] = p.CarSpaces;
                parked[li] = p.Parked;
                pos[li] = p.Position;
            }
            // Pools: union by distance (a handful of lodges: O(n^2)).
            var root = new int[n];
            for (int i = 0; i < n; i++) root[i] = i;
            int Find(int x) { while (root[x] != x) { root[x] = root[root[x]]; x = root[x]; } return x; }
            for (int i = 0; i < n; i++)
            {
                if (!gated[i]) continue;
                for (int j = i + 1; j < n; j++)
                    if (gated[j] && math.distance(pos[i], pos[j]) <= SkiDayRules.ParkingPoolM)
                        root[Find(j)] = Find(i);
            }
            var inboundByLodge = new Dictionary<Entity, int>();
            for (int c = 0; c < m_Claims.Length; c++)
            {
                SkiDayClaim cl = m_Claims[c];
                if (cl.State == 0 && cl.Class == (byte)SkiDayRules.TravelClass.Car)
                    inboundByLodge[cl.Lodge] = (inboundByLodge.TryGetValue(cl.Lodge, out int k) ? k : 0) + 1;
            }
            var poolOfRoot = new Dictionary<int, int>();
            m_PoolSpaces.Clear();
            m_PoolParked.Clear();
            m_PoolInbound.Clear();
            m_PoolShare.Clear();
            var poolFree = new List<int>();
            for (int li = 0; li < n; li++)
            {
                if (!gated[li]) continue;
                int r = Find(li);
                if (!poolOfRoot.TryGetValue(r, out int pool))
                {
                    pool = poolFree.Count;
                    poolOfRoot[r] = pool;
                    poolFree.Add(int.MinValue);
                    m_PoolSpaces.Add(0);
                    m_PoolParked.Add(0);
                    m_PoolInbound.Add(0);
                }
                m_LodgePool[li] = pool;
                int free = SkiDayRules.CarRoom(spaces[li], parked[li], 0);
                if (free > poolFree[pool])
                {
                    poolFree[pool] = free;
                    m_PoolSpaces[pool] = spaces[li];
                    m_PoolParked[pool] = parked[li];
                }
                m_PoolInbound[pool] += inboundByLodge.TryGetValue(m_Lodges[li].Lodge, out int inb) ? inb : 0;
                // The pool's drive share: the largest of its members' areas (a pool spans two areas only in a rare layout; the larger share
                // is the tighter gate).
                int ti = SkiDayTiming.TrackIndex(m_Lodges[li].Area, (byte)SkiDayRules.TravelClass.Car);
                double share = ti >= 0 && ti < m_Tracks.Length ? SkiDayRules.DriveShare(m_Tracks[ti]) : SkiDayRules.DriveSharePrior;
                while (m_PoolShare.Count <= pool) m_PoolShare.Add(0.0);
                m_PoolShare[pool] = Math.Max(m_PoolShare[pool], share);
            }
            while (m_PoolWasFull.Count < poolFree.Count) m_PoolWasFull.Add(false);
            for (int pool = 0; pool < poolFree.Count; pool++)
            {
                int room = SkiDayRules.CarRoom(m_PoolSpaces[pool], m_PoolParked[pool], m_PoolInbound[pool], m_PoolShare[pool]);
                m_PoolRoom.Add(room);
                bool full = room <= 0;
                if (full != m_PoolWasFull[pool] && m_ParkingLines < 60)
                {
                    m_ParkingLines++;
                    Mod.Log.Info(Invariant($"SkiDays [parking] pool {pool} at {ClockText(SkiDayTiming.MinuteOfDay(m_Time.normalizedTime))}: ") +
                                 (full ? "FULL, car guests go to another lodge in reach or stay home" : "room again") +
                                 Invariant($" ({m_PoolSpaces[pool]} space(s), {m_PoolParked[pool]} parked, {m_PoolInbound[pool]} of our Car-class guest(s) on the way, ") +
                                 Invariant($"drive share {m_PoolShare[pool]:0.00}, usable {SkiDayRules.ParkingUsableShare:P0}: room {room} guest(s))"));
                }
                m_PoolWasFull[pool] = full;
            }
        }

        /// <summary>Hands the lunch share system (SkiDayLunchShareSystem) its inputs: every lodge (not a depot) with its seats, and the claimed
        /// citizens (on the way or on site). Main thread, the pass is complete. No job of ours reads them.</summary>
        private void HandLunch()
        {
            if (m_Lunch == null || !m_Lodges.IsCreated || !m_Claims.IsCreated)
                return;
            m_Lunch.BeginRefresh();
            for (int i = 0; i < m_Lodges.Length; i++)
            {
                LodgeJob lj = m_Lodges[i];
                if (lj.IsDepot != 0 || lj.Lodge == Entity.Null)
                    continue;
                int li = lj.LodgeIndex;
                bool known = li >= 0 && li < SkiCatalog.Lodges.Count;
                // a known tier, not merged, may link for lunch. 1.1: never a destroyed lodge (DestroyedRules)
                bool destroyed = EntityManager.HasComponent<Destroyed>(lj.Lodge);
                m_Lunch.AddLodge(lj.Lodge, known ? SkiCatalog.Lodges[li].Seats : 0, known ? SkiCatalog.Lodges[li].Prefab : "merged",
                                 DestroyedRules.LunchEligible(known && lj.Merged == 0, destroyed));
            }
            for (int i = 0; i < m_Claims.Length; i++)
            {
                if (m_Claims[i].State <= 1)
                    m_Lunch.AddClaimed(m_Claims[i].Citizen);
            }
            m_Lunch.EndRefresh();
        }

        internal int CopyClaimedCitizens(NativeParallelHashSet<Entity> into)
        {
            into.Clear();
            if (!m_Claims.IsCreated)
                return 0;
            m_PassHandle.Complete();
            for (int i = 0; i < m_Claims.Length; i++)
            {
                SkiDayClaim c = m_Claims[i];
                if (c.State <= 1 && c.Bus != BusLeg.ToStop)
                    into.Add(c.Citizen);
            }
            return into.Count();
        }

        /// <summary>The ski days' pass job has finished (TryCopyPresaleInputs then completes it without a wait). The reach census
        /// asks first and tries again at its next update instead of waiting (the first pass of a load waits for vanilla jobs).</summary>
        internal bool PassJobDone => m_PassHandle.IsCompleted;

        /// <summary>1 = a served line stop near the target, aligned with the positions of the last TryCopyPresaleInputs. Copy it before the next.</summary>
        internal NativeArray<byte> PresaleTargetLines => m_PresaleLines.AsArray();

        internal PresaleCopy TryCopyPresaleInputs(Entity sign, NativeList<float2> targetXz, out SkiDayPresaleInputs inputs)
        {
            inputs = default;
            targetXz.Clear();
            m_PresaleLines.Clear();
            if (!IsArmed || !m_AreaOfSign.TryGetValue(sign, out int a) || a < 0 || a >= m_Areas.Length)
                return PresaleCopy.NotReady;
            // The sale rates the area as if fully open (SkiResortAttractivenessSystem.ComputePresale): a household buys for the coming
            // season, not for today's snow or open lodges.
            if (!m_Attraction.TryGetAreaScore(sign, out SkiResortAttractivenessSystem.AreaScoreView view) || view.WriteHeld)
                return PresaleCopy.NotReady;
            m_PassHandle.Complete();
            AreaJob aj = m_Areas[a];
            int end = math.min(aj.LodgeStart + aj.LodgeCount, math.min(m_LodgePresale.Length, math.min(m_SiteOut.Length, m_Lodges.Length)));
            int tolerance = 0;
            double lodgeRoom = 0.0;
            for (int li = math.max(0, aj.LodgeStart); li < end; li++)
            {
                if (m_LodgePresale[li] == 0)
                    continue;
                LodgeJob lj = m_Lodges[li];
                tolerance = math.max(tolerance, lj.PriceTolerance);   // StepA: every passing lodge counts for the tolerance
                lodgeRoom += lj.Capacity;                              // ... and for the room
                SiteOut so = m_SiteOut[li];
                if (lj.NoRoadNeeded == 0 && so.HasPosition != 0)
                {
                    targetXz.Add(so.Xz);                               // SkiDayTargets's set
                    m_PresaleLines.Add((byte)(m_LineTrustOn && li < m_LineStops.Length ? m_LineStops[li] : 0));
                }
            }
            // The area's inactive lodges (closed for the off-season, or switched off) are not in the ski days' lodge list at all. The sale
            // counts them as if open: a road lodge that is not destroyed is a target, every one counts for the tolerance. The slope-side
            // test is not run for them (no SiteJob row): a closed lodge is taken where it stands.
            m_Attraction.CopyInactiveLodgeInfo(sign, m_PresaleInactive);
            if (m_PresaleInactive.Count > 0)
                m_LodgeTransformRO.Update(this);
            for (int i = 0; i < m_PresaleInactive.Count; i++)
            {
                SkiResortAttractivenessSystem.LodgeInfo info = m_PresaleInactive[i];
                Entity lodge = info.Lodge;
                if (lodge == Entity.Null || lodge == sign || !EntityManager.Exists(lodge) ||
                    EntityManager.HasComponent<Game.Common.Destroyed>(lodge) || EntityManager.HasComponent<Game.Common.Deleted>(lodge))
                    continue;
                LodgeJob lj = LodgeJobOf(lodge, a, info);
                if (lj.NoRoadNeeded == 0 && !info.HasRoad)
                    continue;   // CheckLodge's NoRoad
                tolerance = math.max(tolerance, lj.PriceTolerance);
                lodgeRoom += lj.Capacity;
                if (lj.NoRoadNeeded == 0 && m_LodgeTransformRO.TryGetComponent(lodge, out Game.Objects.Transform lodgeAt))
                {
                    targetXz.Add(lodgeAt.m_Position.xz);
                    int closed = m_LineTrustOn ? m_ClosedLodges.AsArray().IndexOf(lodge) : -1;   // -1 also until the next snapshot: no line known
                    m_PresaleLines.Add(closed >= 0 && closed < m_ClosedLineStops.Length ? m_ClosedLineStops[closed] : (byte)0);
                }
            }
            if (targetXz.Length == 0)
                return PresaleCopy.NoTarget;
            double[] conf = new double[3];
            double byLine = SkiDayRules.PriorNoCarLine;
            for (int c = 0; c < 3; c++)
            {
                int ti = SkiDayTiming.TrackIndex(a, (byte)c);
                SkiDayRules.ClassTrack t = ti >= 0 && ti < m_Tracks.Length ? m_Tracks[ti] : SkiDayRules.NewTrack((SkiDayRules.TravelClass)c);
                conf[c] = SkiDayRules.Confidence((SkiDayRules.TravelClass)c, t);
                if (c == (int)SkiDayRules.TravelClass.NoCarFar)
                    byLine = SkiDayRules.LineConfidence(t);
            }
            inputs = new SkiDayPresaleInputs
            {
                Attraction = view.PresaleResult.Attraction,
                SchoolFactor = SchoolRule.DemandFactorOf(view.PresaleResult.SchoolActive, view.PresaleResult.SchoolRunCounted),
                PriceTolerance = tolerance,
                ConfidenceWalk = conf[(int)SkiDayRules.TravelClass.Walk],
                ConfidenceCar = conf[(int)SkiDayRules.TravelClass.Car],
                ConfidenceNoCar = conf[(int)SkiDayRules.TravelClass.NoCarFar],
                ConfidenceLine = byLine,
                Knobs = m_Knobs,
                Room = SkiDayRules.FullDayRoom(view.PresaleResult.RunsCapacity, lodgeRoom, targetXz.Length,
                                               LiftPeopleOf(aj.StationStart, aj.StationStart + aj.StationCount, fullDay: true), out SkiDayLimit roomBy),
                RoomBy = roomBy,
            };
            return PresaleCopy.Ready;
        }

        /// <summary>The signs of the areas the ski days know, into <paramref name="signs"/> (cleared first). Main thread.</summary>
        internal void CopyAreaSigns(System.Collections.Generic.List<Entity> signs)
        {
            signs.Clear();
            if (!IsArmed)
                return;
            foreach (var pair in m_AreaOfSign)
                signs.Add(pair.Key);
        }

        /// <summary>The hub's trip-planner label (CityStats.tripPlanner): "" while the game's six trip systems are all on. Otherwise it
        /// holds the known swaps' names or SkiTripSystems.UnknownLabel. Main thread.</summary>
        internal string TripPlannerLabel => m_TripLabel;

        /// <summary>LeisureSystem or CitizenBehaviorSystem is switched off, so ski days are off
        /// (CityStats.tripPlannerBlocksSkiDays). Main thread.</summary>
        internal bool TripPlannerBlocksSkiDays => m_TripBlocks;

        internal void AppendDump(StringBuilder sb)
        {
            try
            {
                AppendDumpBody(sb);
            }
            catch (Exception e)
            {
                sb.Append("  Ski days: dump failed (").Append(e.GetType().Name).Append(": ").Append(e.Message).Append(")\n");
            }
        }


        protected override void OnCreate()
        {
            base.OnCreate();
            m_Logs = new[] { m_AreaLog, m_LodgesLog, m_SettingsLog, m_ReachLog };
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            m_Climate = World.GetOrCreateSystemManaged<ClimateSystem>();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_LeisureSys = World.GetOrCreateSystemManaged<LeisureSystem>();
            m_Behavior = World.GetOrCreateSystemManaged<CitizenBehaviorSystem>();
            m_TripNeededSys = World.GetOrCreateSystemManaged<TripNeededSystem>();
            // The other three trip systems, for their Enabled flags only (a null reads "missing" in the trip systems line).
            m_ResidentAI = World.GetExistingSystemManaged<ResidentAISystem>();
            m_ResidentActions = World.GetExistingSystemManaged<ResidentAISystem.Actions>();
            m_ResourceBuyer = World.GetExistingSystemManaged<ResourceBuyerSystem>();
            m_NameSystem = World.GetOrCreateSystemManaged<Game.UI.NameSystem>();
            m_Attraction = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_Operations = World.GetOrCreateSystemManaged<SkiOperationsSystem>();
            m_Goals = World.GetOrCreateSystemManaged<SeasonGoalSystem>();
            m_Stars = World.GetOrCreateSystemManaged<ResortStarSystem>();
            m_SeasonOpen = World.GetOrCreateSystemManaged<SkiSeasonSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiRunCatalogSystem>();
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_ChairPin = World.GetOrCreateSystemManaged<ChairPinSystem>();
            m_Ticket = World.GetOrCreateSystemManaged<SkiLiftTicketSystem>();
            m_SnowLine = World.GetOrCreateSystemManaged<SnowLineSystem>();
            m_LiftCensus = World.GetOrCreateSystemManaged<LiftCensusSystem>();
            m_Counter = World.GetOrCreateSystemManaged<SkiGuestCounterSystem>();

            // LeisureSystem's interval (LeisureSystem.cs:914-917, 1.6.2 :911-914). A value that is not a power of two >= 16 is never
            // returned (UpdateSystem.Register throws, UpdateSystem.cs:303-306). ArmCheck refuses it at load.
            m_LeisureIntervalRaw = m_LeisureSys.GetUpdateInterval(SystemUpdatePhase.GameSimulation);
            m_LeisureInterval = SkiDayRules.IsPowerOfTwo(m_LeisureIntervalRaw) && m_LeisureIntervalRaw >= 16 ? m_LeisureIntervalRaw : 64;
            m_TripInterval = m_TripNeededSys.GetUpdateInterval(SystemUpdatePhase.GameSimulation);          // 16 (:1939-1942)
            m_BehaviorInterval = m_Behavior.GetUpdateInterval(SystemUpdatePhase.GameSimulation);           // 16 (:1016-1024, 1.6.2 :1048-1056)
            m_BehaviorOffset = m_Behavior.GetUpdateOffset(SystemUpdatePhase.GameSimulation);               // 11

            // Busy / Ill / gone are archetype exclusions (CitizenFacts.Has… = false in the job).
            m_CandidateQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Citizen>(),
                    ComponentType.ReadWrite<Leisure>(),
                    ComponentType.ReadWrite<TripNeeded>(),
                    ComponentType.ReadOnly<CurrentBuilding>(),
                    ComponentType.ReadOnly<HouseholdMember>(),
                    ComponentType.ReadOnly<UpdateFrame>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<TravelPurpose>(),
                    ComponentType.ReadOnly<Game.Pathfind.PathInformation>(),
                    ComponentType.ReadOnly<Game.Common.Target>(),
                    ComponentType.ReadOnly<Game.Companies.ResourceBuyer>(),
                    ComponentType.ReadOnly<AttendingMeeting>(),
                    ComponentType.ReadOnly<HealthProblem>(),
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>(),
                },
            });
            // FindBeforeLoadJob: everybody on leisure, on the way too
            m_LeisureQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Citizen>(), ComponentType.ReadOnly<Leisure>(), ComponentType.ReadOnly<HouseholdMember>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            m_TouristQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<TouristHousehold>(),
                    ComponentType.ReadOnly<Household>(),
                    ComponentType.ReadOnly<HouseholdCitizen>(),
                },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            m_OccupantQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Citizen>(),
                    ComponentType.ReadOnly<CurrentBuilding>(),
                    ComponentType.ReadOnly<HouseholdMember>(),
                },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            m_MeetingQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<CoordinatedMeeting>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });

            m_EntityType = GetEntityTypeHandle();
            m_CitizenType = GetComponentTypeHandle<Citizen>(isReadOnly: true);
            m_LeisureType = GetComponentTypeHandle<Leisure>(isReadOnly: false);
            m_TripType = GetBufferTypeHandle<TripNeeded>(isReadOnly: false);
            m_CurrentBuildingType = GetComponentTypeHandle<CurrentBuilding>(isReadOnly: true);
            m_HouseholdMemberType = GetComponentTypeHandle<HouseholdMember>(isReadOnly: true);
            m_UpdateFrameType = GetSharedComponentTypeHandle<UpdateFrame>();
            m_TouristHouseholdType = GetComponentTypeHandle<TouristHousehold>(isReadOnly: true);
            m_HouseholdCitizenType = GetBufferTypeHandle<HouseholdCitizen>(isReadOnly: true);
            m_MeetingType = GetComponentTypeHandle<CoordinatedMeeting>(isReadOnly: true);
            m_LeisureLookup = GetComponentLookup<Leisure>(isReadOnly: true);
            m_CurrentBuildingLookup = GetComponentLookup<CurrentBuilding>(isReadOnly: true);
            m_HouseholdLookup = GetComponentLookup<Household>(isReadOnly: true);
            m_PropertyRenterLookup = GetComponentLookup<PropertyRenter>(isReadOnly: true);
            m_TouristHouseholdLookup = GetComponentLookup<TouristHousehold>(isReadOnly: true);
            m_CommuterLookup = GetComponentLookup<CommuterHousehold>(isReadOnly: true);
            m_HomelessLookup = GetComponentLookup<HomelessHousehold>(isReadOnly: true);
            m_MovingAwayLookup = GetComponentLookup<MovingAway>(isReadOnly: true);
            m_AttendingEventLookup = GetComponentLookup<AttendingEvent>(isReadOnly: true);
            m_EntityLookup = GetEntityStorageInfoLookup();
            m_LodgingSeekerLookup = GetComponentLookup<LodgingSeeker>(isReadOnly: true);
            m_LodgingProviderLookup = GetComponentLookup<LodgingProvider>(isReadOnly: true);
            m_HouseholdNeedLookup = GetComponentLookup<HouseholdNeed>(isReadOnly: true);
            m_CarKeeperLookup = GetComponentLookup<CarKeeper>(isReadOnly: true);
            m_BicycleOwnerLookup = GetComponentLookup<BicycleOwner>(isReadOnly: true);
            m_PersonalCarLookup = GetComponentLookup<Game.Vehicles.PersonalCar>(isReadOnly: true);
            m_ParkedCarLookup = GetComponentLookup<Game.Vehicles.ParkedCar>(isReadOnly: true);
            m_OwnedVehicleLookup = GetBufferLookup<Game.Vehicles.OwnedVehicle>(isReadOnly: true);
            m_HouseholdCitizenLookup = GetBufferLookup<HouseholdCitizen>(isReadOnly: true);
            m_HouseholdMoneyLookup = GetBufferLookup<Game.Economy.Resources>(isReadOnly: true);
            m_TransformLookup = GetComponentLookup<Game.Objects.Transform>(isReadOnly: true);
            m_LodgeTransformRO = GetComponentLookup<Game.Objects.Transform>(isReadOnly: true);
            m_GeometryLookup = GetComponentLookup<Game.Areas.Geometry>(isReadOnly: true);
            m_NodeLookup = GetBufferLookup<Game.Areas.Node>(isReadOnly: true);
            m_BuildingLookup = GetComponentLookup<Building>(isReadOnly: true);
            m_DestroyedLookup = GetComponentLookup<Destroyed>(isReadOnly: true);
            m_DeletedLookup = GetComponentLookup<Deleted>(isReadOnly: true);
            m_LeisureProviderLookup = GetComponentLookup<Game.Buildings.LeisureProvider>(isReadOnly: true);
            m_SeasonPassLookup = GetComponentLookup<SkiSeasonPass>(isReadOnly: true);
            m_SeasonPassAreaLookup = GetComponentLookup<SkiSeasonPassArea>(isReadOnly: true);
            m_OutsideConnectionLookup = GetComponentLookup<Game.Objects.OutsideConnection>(isReadOnly: true);
            m_WorkerLookup = GetComponentLookup<Worker>(isReadOnly: true);
            m_AttendingMeetingLookup = GetComponentLookup<AttendingMeeting>(isReadOnly: true);
            m_CitizenLookup = GetComponentLookup<Citizen>(isReadOnly: false);   // RW: ResolveJob's counter hold (1.0.5)
            m_TravelPurposeLookup = GetComponentLookup<TravelPurpose>(isReadOnly: true);
            m_CurrentTransportLookup = GetComponentLookup<Game.Citizens.CurrentTransport>(isReadOnly: true);
            m_CurrentVehicleLookup = GetComponentLookup<Game.Creatures.CurrentVehicle>(isReadOnly: true);
            m_DivertLookup = GetComponentLookup<Game.Creatures.Divert>(isReadOnly: true);
            m_PathOwnerLookup = GetComponentLookup<Game.Pathfind.PathOwner>(isReadOnly: true);
            m_PrefabRefLookup = GetComponentLookup<Game.Prefabs.PrefabRef>(isReadOnly: true);
            m_ControllerLookup = GetComponentLookup<Game.Vehicles.Controller>(isReadOnly: true);
            m_BicycleLookup = GetComponentLookup<Game.Vehicles.Bicycle>(isReadOnly: true);
            m_TaxiLookup = GetComponentLookup<Game.Vehicles.Taxi>(isReadOnly: true);
            m_PublicTransportLookup = GetComponentLookup<Game.Vehicles.PublicTransport>(isReadOnly: true);
            m_TransportVehicleDataLookup = GetComponentLookup<Game.Prefabs.PublicTransportVehicleData>(isReadOnly: true);
            m_CurrentRouteLookup = GetComponentLookup<Game.Routes.CurrentRoute>(isReadOnly: true);
            m_TransportLineLookup = GetComponentLookup<Game.Routes.TransportLine>(isReadOnly: true);
            m_HealthProblemLookup = GetComponentLookup<HealthProblem>(isReadOnly: true);
            m_HouseholdMemberLookup = GetComponentLookup<HouseholdMember>(isReadOnly: true);
            m_ResourceBuyerLookup = GetComponentLookup<Game.Companies.ResourceBuyer>(isReadOnly: true);
            m_TripLookup = GetBufferLookup<TripNeeded>(isReadOnly: true);
            m_LeisureRW = GetComponentLookup<Leisure>(isReadOnly: false);
            m_StudentLookup = GetComponentLookup<Game.Citizens.Student>(isReadOnly: true);
            m_PopulationLookup = GetComponentLookup<Game.City.Population>(isReadOnly: true);
            m_ResidentLookup = GetComponentLookup<Game.Creatures.Resident>(isReadOnly: true);
            m_EconomyQuery = GetEntityQuery(ComponentType.ReadOnly<Game.Prefabs.EconomyParameterData>());
            m_TimeDataQuery = GetEntityQuery(ComponentType.ReadOnly<Game.Common.TimeData>());
            m_PopulationQuery = GetEntityQuery(ComponentType.ReadOnly<Game.City.Population>());
            m_TripPriorityQuery = GetEntityQuery(ComponentType.ReadOnly<Game.Prefabs.TripPriorityParametersData>());
            CreateHolders();
            CreateBus();
            m_WalkerQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Creatures.Resident>(), ComponentType.ReadOnly<Game.Objects.Transform>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            m_StopPointQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Routes.WaitingPassengers>(), ComponentType.ReadOnly<Game.Routes.Position>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            m_LineStopQuery = GetEntityQuery(new EntityQueryDesc
            {
                // WaitingPassengers: a waypoint of a passenger line, never of a cargo line (TransportLinePrefab.GetArchetypeComponents)
                All = new[]
                {
                    ComponentType.ReadOnly<Game.Routes.WaitingPassengers>(), ComponentType.ReadOnly<Game.Routes.Position>(),
                    ComponentType.ReadOnly<Game.Routes.Connected>(), ComponentType.ReadOnly<Owner>(),
                },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            m_ResidentType = GetComponentTypeHandle<Game.Creatures.Resident>(isReadOnly: true);
            m_TransformType = GetComponentTypeHandle<Game.Objects.Transform>(isReadOnly: true);
            m_CurrentVehicleType = GetComponentTypeHandle<Game.Creatures.CurrentVehicle>(isReadOnly: true);
            m_DivertType = GetComponentTypeHandle<Game.Creatures.Divert>(isReadOnly: true);
            m_PathOwnerType = GetComponentTypeHandle<Game.Pathfind.PathOwner>(isReadOnly: true);
            m_UnspawnedType = GetComponentTypeHandle<Game.Objects.Unspawned>(isReadOnly: true);
            m_WaitingPassengersType = GetComponentTypeHandle<Game.Routes.WaitingPassengers>(isReadOnly: true);
            m_RoutePositionType = GetComponentTypeHandle<Game.Routes.Position>(isReadOnly: true);
            m_ConnectedType = GetComponentTypeHandle<Game.Routes.Connected>(isReadOnly: true);
            m_OwnerType = GetComponentTypeHandle<Owner>(isReadOnly: true);
            m_RouteInfoLookup = GetComponentLookup<Game.Routes.RouteInfo>(isReadOnly: true);
            m_LineStopStateLookup = GetComponentLookup<Game.Routes.TransportStop>(isReadOnly: true);
            m_RouteSegmentLookup = GetBufferLookup<Game.Routes.RouteSegment>(isReadOnly: true);
            m_RouteVehicleLookup = GetBufferLookup<Game.Routes.RouteVehicle>(isReadOnly: true);

            m_Claims = new NativeList<SkiDayClaim>(256, Allocator.Persistent);
            m_Areas = new NativeList<AreaJob>(4, Allocator.Persistent);
            m_Lodges = new NativeList<LodgeJob>(8, Allocator.Persistent);
            m_SiteOut = new NativeList<SiteOut>(8, Allocator.Persistent);
            m_LineStops = new NativeList<byte>(8, Allocator.Persistent);
            m_ClosedLodges = new NativeList<Entity>(4, Allocator.Persistent);
            m_ClosedLineStops = new NativeList<byte>(4, Allocator.Persistent);
            m_PresaleLines = new NativeList<byte>(8, Allocator.Persistent);
            m_SiteRuns = new NativeList<Entity>(32, Allocator.Persistent);
            m_SiteStations = new NativeList<Entity>(16, Allocator.Persistent);
            m_SiteRunRings = new NativeList<int2>(32, Allocator.Persistent);
            m_SiteRingPoints = new NativeList<float2>(64, Allocator.Persistent);
            m_RoomTargets = new NativeList<float2>(8, Allocator.Persistent);
            m_Tracks = new NativeList<SkiDayRules.ClassTrack>(12, Allocator.Persistent);
            m_ClaimOut = new NativeList<ClaimOut>(4, Allocator.Persistent);
            m_ResolveOut = new NativeList<ResolveOut>(5, Allocator.Persistent);
            m_LodgeReject = new NativeList<byte>(8, Allocator.Persistent);
            m_LodgeCarFails = new NativeList<int>(8, Allocator.Persistent);
            m_LodgePresale = new NativeList<byte>(8, Allocator.Persistent);
            m_ActiveNow = new NativeList<int>(4, Allocator.Persistent);
            m_LodgePool = new NativeList<int>(8, Allocator.Persistent);
            m_PoolRoom = new NativeList<int>(4, Allocator.Persistent);
            m_PassStats = new NativeArray<int>(Stat.Count, Allocator.Persistent);
            m_Census = new NativeArray<int>(Census.Count, Allocator.Persistent);
            m_Occupants = new NativeList<int>(8 * Occupant.Kinds, Allocator.Persistent);
            m_Traveling = new NativeList<TravelingOuting>(8, Allocator.Persistent);
            m_AreaOfSign = new NativeParallelHashMap<Entity, int>(8, Allocator.Persistent);
            m_LodgeIndex = new NativeParallelHashMap<Entity, int>(16, Allocator.Persistent);
            m_ResolveMeasure = new NativeList<int>(5 * RM.Count, Allocator.Persistent);
            m_ResolveHours = new NativeList<double>(5 * RH.Count, Allocator.Persistent);
            m_ClaimMeasure = new NativeList<int>(4 * CM.Count, Allocator.Persistent);
            m_Ring = new NativeArray<ClaimRecord>(Tuning.RingSize, Allocator.Persistent);
            m_RingState = new NativeArray<int>(2, Allocator.Persistent);
            m_ResidentNotes = new NativeList<ResidentNote>(16, Allocator.Persistent);
            m_NearOut = new NativeList<NearOut>(8, Allocator.Persistent);
            m_NearTotals = new NativeArray<int>(2, Allocator.Persistent);
            m_Custody = new NativeParallelHashMap<Entity, Entity>(256, Allocator.Persistent);
            m_BeforeLoadGuests = new NativeList<Entity>(16, Allocator.Persistent);
            m_ResolveOut.Resize(1, NativeArrayOptions.ClearMemory); // the orphan row exists from the start
            m_ResolveMeasure.Resize(RM.Count, NativeArrayOptions.ClearMemory); // and its measure rows
            m_ResolveHours.Resize(RH.Count, NativeArrayOptions.ClearMemory);

            // Job reflection data and JIT before the first Schedule (the counter's precedent). Schedules nothing.
            IJobExtensions.EarlyJobInit<SiteJob>();
            IJobExtensions.EarlyJobInit<LineStopJob>();
            IJobExtensions.EarlyJobInit<ResolveJob>();
            IJobExtensions.EarlyJobInit<ClaimJob>();
            IJobExtensions.EarlyJobInit<BusHomesJob>();
            IJobExtensions.EarlyJobInit<FindBeforeLoadJob>();
            IJobExtensions.EarlyJobInit<CountBeforeLoadJob>();
            IJobExtensions.EarlyJobInit<CensusJob>();
            IJobExtensions.EarlyJobInit<NearJob>();

            Mod.Log.Info($"{nameof(SkiDaySystem)} created");
        }

        /// <summary>LeisureSystem's interval. The anchor's offset is inherited only when the intervals are equal. The value is 64 before
        /// OnCreate and when LeisureSystem's is unusable.</summary>
        public override int GetUpdateInterval(SystemUpdatePhase phase)
        {
            return m_LeisureInterval;
        }

        protected override void OnDestroy()
        {
            try
            {
                m_PassHandle.Complete();
                // A ledger check due at a quit to desktop never runs (no preload: the game disposes the mods, then destroys the world,
                // GameManager.cs:792-793, 1.6.2 :802-803). The code writes a line that says so. The line lands after "OnDispose".
                if (m_Armed && !m_Disabled && m_LedgerCheckDue)
                    Mod.Log.Info($"SkiDays [day] {MonthText(m_VisitsClosedKey)} ledger check skipped " +
                                 $"(quit before it was due; {m_VisitsClosed.Count} resident arrival(s))");
                FlushLogs(all: true);
            }
            catch (Exception)
            {
                // teardown: nothing left to report to
            }
            if (m_Claims.IsCreated) m_Claims.Dispose();
            if (m_Areas.IsCreated) m_Areas.Dispose();
            if (m_Lodges.IsCreated) m_Lodges.Dispose();
            if (m_SiteOut.IsCreated) m_SiteOut.Dispose();
            if (m_LineStops.IsCreated) m_LineStops.Dispose();
            if (m_ClosedLodges.IsCreated) m_ClosedLodges.Dispose();
            if (m_ClosedLineStops.IsCreated) m_ClosedLineStops.Dispose();
            if (m_PresaleLines.IsCreated) m_PresaleLines.Dispose();
            if (m_SiteRuns.IsCreated) m_SiteRuns.Dispose();
            if (m_SiteStations.IsCreated) m_SiteStations.Dispose();
            if (m_SiteRunRings.IsCreated) m_SiteRunRings.Dispose();
            if (m_SiteRingPoints.IsCreated) m_SiteRingPoints.Dispose();
            if (m_RoomTargets.IsCreated) m_RoomTargets.Dispose();
            if (m_Tracks.IsCreated) m_Tracks.Dispose();
            if (m_ClaimOut.IsCreated) m_ClaimOut.Dispose();
            if (m_ResolveOut.IsCreated) m_ResolveOut.Dispose();
            if (m_LodgeReject.IsCreated) m_LodgeReject.Dispose();
            if (m_LodgeCarFails.IsCreated) m_LodgeCarFails.Dispose();
            if (m_LodgePresale.IsCreated) m_LodgePresale.Dispose();
            if (m_ActiveNow.IsCreated) m_ActiveNow.Dispose();
            if (m_LodgePool.IsCreated) m_LodgePool.Dispose();
            if (m_PoolRoom.IsCreated) m_PoolRoom.Dispose();
            if (m_PassStats.IsCreated) m_PassStats.Dispose();
            if (m_Census.IsCreated) m_Census.Dispose();
            if (m_Occupants.IsCreated) m_Occupants.Dispose();
            if (m_Traveling.IsCreated) m_Traveling.Dispose();
            if (m_AreaOfSign.IsCreated) m_AreaOfSign.Dispose();
            if (m_LodgeIndex.IsCreated) m_LodgeIndex.Dispose();
            if (m_ResolveMeasure.IsCreated) m_ResolveMeasure.Dispose();
            if (m_ResolveHours.IsCreated) m_ResolveHours.Dispose();
            if (m_ClaimMeasure.IsCreated) m_ClaimMeasure.Dispose();
            if (m_Ring.IsCreated) m_Ring.Dispose();
            if (m_RingState.IsCreated) m_RingState.Dispose();
            if (m_ResidentNotes.IsCreated) m_ResidentNotes.Dispose();
            if (m_NearOut.IsCreated) m_NearOut.Dispose();
            if (m_NearTotals.IsCreated) m_NearTotals.Dispose();
            if (m_Custody.IsCreated) m_Custody.Dispose();
            if (m_BeforeLoadGuests.IsCreated) m_BeforeLoadGuests.Dispose();
            DestroyHolders();
            DestroyBus();
            base.OnDestroy();
        }

        /// <summary>The pass's call tree, compiled on a worker (SkiWarmUp).</summary>
        private static readonly WarmWalk s_Warm =
            new WarmWalk("SkiDays [warm]: the ski-day pass's call tree", typeof(SkiDaySystem), typeof(SkiDayRules), typeof(SkiDayTiming));

        /// <summary>A load (or leaving to the menu): completes the last pass, books it, writes the month in progress and flushes the folds.
        /// It never throws. GameSystemBase.GamePreload DISABLES a system whose OnGamePreload throws (GameSystemBase.cs:85-96).</summary>
        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            if (mode == GameMode.Game)
                s_Warm.Start();
            try
            {
                m_PassHandle.Complete();
                if (m_Armed && !m_Disabled)
                {
                    if (m_PassInFlight)
                        ApplyPass();
                    if (m_Month.Key != SkiDayRules.NoMonth)
                        WriteDayLines(m_Month.Key, SinceText() + " (until the load)");
                    WriteTripLines(" (until the load)");   // the partial trip day
                    // A ledger check still waiting is lost with the load (also on a return to the menu, which comes through here too).
                    if (m_LedgerCheckDue)
                        Mod.Log.Info($"SkiDays [day] {MonthText(m_VisitsClosedKey)} ledger check lost (a load or a return to the menu came " +
                                     $"before it was due; {m_VisitsClosed.Count} resident arrival(s))");
                }
                m_PassInFlight = m_CensusInFlight = m_NearInFlight = false;
                FlushLogs(all: true);
            }
            catch (Exception e)
            {
                Mod.Log.Warn($"SkiDays [day]: the month in progress could not be written before the load " +
                             $"({e.GetType().Name}: {e.Message}) — non-fatal");
            }
        }

        /// <summary>Per-load reset. Arms in Game mode when ArmCheck is Ok and the day is 262,144 frames.</summary>
        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);

            m_PassHandle.Complete();
            m_PassInFlight = m_CensusInFlight = m_NearInFlight = false;
            m_BeforeLoadDue = true;
            m_BeforeLoadGuests.Clear();
            BudgetRefs = default;
            m_Armed = false;
            m_Disabled = false;
            m_CapWarned = m_DriftWarned = m_Idle = false;
            m_IdleReason = null;
            m_Month = SkiDayRules.NewMonthFlags();
            m_CityThis = default;
            m_KnobsKnown = false;
            m_TripDay.Reset(SkiDayTripDay.NoDay);   // a load starts a partial trip day
            m_TripHour = -1;
            m_OutingPeopleSeen = m_OutingPartiesSeen = m_OutingAtLodgeSeen = 0;
            m_SnapshotValid = false;
            m_SiteDue = false;
            m_LineDue = false;
            m_LinePasses = 0;
            m_CensusDue = true; // the first pass after a load
            m_SnapGeneration = m_SnapLodgeRevision = m_SnapLiftRevision = 0;
            m_SnapHourKey = -1;
            m_PassesSinceRebuild = 0;
            m_HourKey = -1;
            m_RingValid = false;
            m_PassFrame = m_LastPassFrame = m_CensusFrame = m_CensusAppliedFrame = 0;
            m_LastPassKnown = m_CensusKnown = false;
            m_AreasRead = m_AreasReadCapped = false;
            m_PassesLoad = m_WalkPassesLoad = m_Rebuilds = m_SiteJobs = 0;
            m_TrackedLast = m_OnTheWayLast = m_OnSiteLast = 0;
            m_LoadSent = m_LoadCars = m_LoadArrived = m_LoadGone = m_LoadRetargeted = m_LoadRetargetedAtOrigin = 0;
            m_LoadExpired = m_LoadLeft = m_LoadArrivedNoLeisure = m_LoadOrphaned = 0;
            m_CostPasses = m_CostWait = 0;
            m_CostSumMs = m_CostMaxMs = m_RebuildSumMs = m_RebuildMaxMs = 0.0;
            Array.Clear(m_CostMaxSteps, 0, m_CostMaxSteps.Length);
            m_CostLogged = m_CostFirstSkipped = false;
            m_CostMeasurements = 0;
            m_CostArmDay = int.MinValue;
            m_CostWaitMs = 0.0;
            m_LeavingLast = m_WatchingLast = 0;
            m_RingCopyNext = m_RingCopyTotal = 0;
            Array.Clear(m_RingCopy, 0, m_RingCopy.Length);
            m_MonthStartFrame = 0;
            m_HasMonthStart = false;
            m_MonthByJump = false;
            m_VisitsThis.Clear();
            m_VisitsClosed.Clear();
            m_VisitsClosedKey = SkiDayRules.NoMonth;
            m_VisitsClosedAt = 0;
            m_LedgerCheckDue = false;
            m_LastLedgerCheck = null;
            m_YearClimate = Entity.Null;
            m_YearDays = m_YearYear = 0;
            m_YearValid = false;
            m_YearSampleMs = 0.0;
            m_YearGeneration = 0;
            m_YearWhy = null;
            m_AreaLog.Reset();
            m_LodgesLog.Reset();
            m_SettingsLog.Reset();
            m_ReachLog.Reset();
            m_NearDue = true;   // the first pass with an area scans the walkers
            m_NearKnown = false;
            m_NearPasses = m_NearMinute = m_NearHourScans = m_HourStep = 0;
            m_NearFrame = 0;
            m_NearByLodge.Clear();
            m_NearHour.Clear();
            m_NearOut.Clear();
            m_NearTotals[0] = 0;
            m_NearTotals[1] = 0;
            m_FollowingLast = m_SentLast = 0;
            m_FollowWarned = false;
            m_TripFound = m_TripOn = SkiDayRules.TripAll;   // "all on" until read (an Editor load reports the game's own)
            m_TripChanges = 0;
            m_TripLabel = "";
            m_TripBlocks = false;
            m_TripKnobs = SkiDayRules.DefaultTripKnobs(); // code constants
            m_CostByRearm = false;

            ResetHolders();
            ResetBus();
            m_Claims.Clear();
            m_Areas.Clear();
            m_Lodges.Clear();
            m_SiteOut.Clear();
            m_LineStops.Clear();
            m_ClosedLodges.Clear();
            m_ClosedLineStops.Clear();
            m_PresaleLines.Clear();
            m_SiteRuns.Clear();
            m_SiteStations.Clear();
            m_SiteRunRings.Clear();
            m_SiteRingPoints.Clear();
            m_Tracks.Clear();
            m_ClaimOut.Clear();
            m_ResolveOut.Clear();
            m_ResolveOut.Resize(1, NativeArrayOptions.ClearMemory);
            m_ClaimMeasure.Clear();
            m_ResolveMeasure.Clear();
            m_ResolveMeasure.Resize(RM.Count, NativeArrayOptions.ClearMemory); // the orphan row
            m_ResolveHours.Clear();
            m_ResolveHours.Resize(RH.Count, NativeArrayOptions.ClearMemory);
            m_RingState[0] = 0;
            m_RingState[1] = 0;
            m_ResidentNotes.Clear();
            m_LodgeReject.Clear();
            m_LodgeCarFails.Clear();
            m_LodgePresale.Clear();
            m_ActiveNow.Clear();
            for (int i = 0; i < m_PassStats.Length; i++)
                m_PassStats[i] = 0;
            for (int i = 0; i < m_Census.Length; i++)
                m_Census[i] = 0;
            m_Occupants.Clear();
            m_Traveling.Clear();
            m_AreaOfSign.Clear();
            m_LodgeIndex.Clear();
            m_State.Clear();
            m_Views.Clear();
            m_DepotViews.Clear();
            m_Hills.Clear();
            HillsKnown = false;
            m_CarFailsByLodge.Clear();
            m_TravelingSince.Clear();
            m_OccupantsByLodge.Clear();
            m_SnapSigns.Clear();
            m_AreaInfo.Clear();
            m_DumpSigns.Clear();
            m_DumpLodges.Clear();
            Array.Clear(m_LastPassStats, 0, m_LastPassStats.Length);
            Array.Clear(m_CensusLast, 0, m_CensusLast.Length);

            m_Parking = World.GetExistingSystemManaged<SkiLodgeParkingSystem>(); // created after us
            m_Lunch = World.GetExistingSystemManaged<SkiDayLunchShareSystem>();   // created after us
            Revision++;

            if (mode != GameMode.Game)
                return; // read on Game loads only: ski days never arm in the Editor

            // The six trip systems' Enabled flags, read after every mod's IMod.OnLoad (mods load at boot, GameManager.cs:618 after
            // CreateSystems :615, long before a city's onGameLoadingComplete :1126; 1.6.2 :624, :621, :1136). An exception (not expected)
            // reads as all on.
            try
            {
                m_TripOn = ReadTripSystems(out m_TripFound);
            }
            catch (Exception e)
            {
                m_TripFound = m_TripOn = SkiDayRules.TripAll;
                Mod.Log.Warn($"SkiDays: trip systems could not be read ({e.GetType().Name}: {e.Message}); treated as all on (log and label only)");
            }
            int planners = SkiOtherMods.TripPlannerMask;   // SkiOtherMods.Refresh ran in the guest counter's load handler (Mod.cs:233 before :252)
            m_TripLabel = SkiTripSystems.Label(m_TripFound, m_TripOn, planners);
            m_TripBlocks = SkiTripSystems.BlocksSkiDays(m_TripOn);
            Revision++;   // the hub re-reads the label (also on the NOT ARMED path below)
            string tripLine = SkiTripSystems.LoadLine(m_TripFound, m_TripOn, planners);
            if (TripAllOn(m_TripFound, m_TripOn))
                Mod.Log.Info(tripLine);
            else
                Mod.Log.Warn(tripLine);
            string trips = SkiTripSystems.Short(m_TripFound, m_TripOn, planners);

            SkiDayRules.ArmVerdict verdict = SkiDayRules.ArmCheck(m_LeisureIntervalRaw, m_TripInterval, m_BehaviorInterval, m_BehaviorOffset, m_TripOn);
            bool dayOk = s_GameTicksPerDay == SkiDayRules.TicksPerDay;
            if (verdict != SkiDayRules.ArmVerdict.Ok || !dayOk)
            {
                string why = verdict != SkiDayRules.ArmVerdict.Ok ? verdict.ToString() : "DayLength";
                Mod.Log.Warn(Invariant($"SkiDays: NOT ARMED — {why}: LeisureSystem every {m_LeisureIntervalRaw} frames, TripNeededSystem every ") +
                             Invariant($"{m_TripInterval}, CitizenBehaviorSystem every {m_BehaviorInterval} at offset {m_BehaviorOffset}, day {s_GameTicksPerDay} ") +
                             Invariant($"frames (read from the game's own systems; trip systems {trips}); needs LeisureSystem >= 4 x TripNeededSystem, ") +
                             "CitizenBehaviorSystem slower than 8 frames, the game's own LeisureSystem and CitizenBehaviorSystem switched on and a " +
                             "262144-frame day (D1; the day check trips only on a rebuild against a changed Game.dll); ski days off this load");
                return;
            }

            m_Armed = true;
            m_ArmedFrame = m_Simulation.frameIndex;
            Revision++;
            SkiDayRules.Knobs k = ReadKnobs();
            int price = m_Ticket.Price;
            SkiDayRules.TripKnobs tk = m_TripKnobs;
            SkiLog.Armed("SkiDays",
                Invariant($"SkiDays: ARMED — pass every {m_LeisureInterval} sim frames after LeisureSystem (TripNeededSystem every {m_TripInterval}; trip systems {trips}); ") +
                Invariant($"walk <= {SkiDayRules.WalkMaxM} m, reach {k.ReachKm} km, trip = fixed part + km x {SkiDayRules.DetourFactor} / speed (start 0 h, walk {SkiDayRules.StartSpeedWalk}, ") +
                Invariant($"car {SkiDayRules.StartSpeedCar}, no car {SkiDayRules.StartSpeedNoCar} km/h, prior no car {SkiDayRules.PriorNoCar}) + {tk.StayHours} h stay; ") +
                Invariant($"claims from {(int)SkiDayRules.ClaimStartHour:D2}:00, lifts {(int)SkiDayRules.LiftsOpenHour:D2}:00 to sunset ({(int)SkiDayRules.NightCloseHour:D2}:00 with a night run), ") +
                Invariant($"early-close grace {SkiDayTiming.HoursFor(SkiDayTiming.OnSiteGraceFrames):F0} h; ") +
                Invariant($"locals min({SkiDayRules.ResidentCap}, {k.LocalsPct}%), school x {SchoolRule.DemandFactor}, tourists min({SkiDayRules.TouristCap}, {k.TouristsPct}%); ") +
                Invariant($"P at price {price} = {SkiDayRules.PriceFactor(price):F2} where a day is worth x1 (attraction 100 or less; x2 at 200, x3 at 300), tolerance ") + TierText(tolerance: true) +
                Invariant($"; powder pull {k.PowderPct}%, capacity boost {SkiDayRules.PowderCapacityBoost}; skiers a day ") + TierText(tolerance: false) +
                Invariant($"; slope-side <= {SkiDayRules.SlopesideMaxM} m; confidence prior weight {SkiDayRules.PriorWeight}, min {SkiDayRules.ConfidenceMin}, ") +
                Invariant($"the older days count as much as the last one, {SkiDayRules.ConfidenceGuestsMin} to {SkiDayRules.ConfidenceGuestsMax} guests; cannot reach (keep {SkiDayRules.TrackKeep}) after {SkiDayRules.CannotReachMinResolved} below {SkiDayRules.CannotReachBelow}, clears at ") +
                Invariant($"{SkiDayRules.CannotReachClearAt}; learned speeds from {tk.FloorWalk} / {tk.FloorCar} / {tk.FloorNoCar} ") +
                Invariant($"to {SkiDayRules.MaxSpeedWalk} / {SkiDayRules.MaxSpeedCar} / {SkiDayRules.MaxSpeedNoCar}, today's guests replace the older by 3 / (3 + n)") +
                Invariant($"; claims cap {Tuning.ClaimsCap}, follow cap {Tuning.FollowCap}, near scan every {Tuning.NearScanPasses} passes within ") +
                Invariant($"{SkiDayTiming.NearLodgeM:F0} m, Dump ring {Tuning.RingSize}; LogWindowS={Tuning.LogWindowS:0} s (one folded line per window)"));
            CapLine(); // right after the ARMED line, once per Game load
        }

        /// <summary>The six trip systems' Enabled flags (SkiDayRules.Trip… bits). <paramref name="found"/> has the bit of every system that
        /// exists. Main thread, no allocation.</summary>
        private int ReadTripSystems(out int found)
        {
            found = 0;
            int on = 0;
            TripBit(m_LeisureSys, SkiDayRules.TripLeisure, ref found, ref on);
            TripBit(m_Behavior, SkiDayRules.TripBehavior, ref found, ref on);
            TripBit(m_TripNeededSys, SkiDayRules.TripNeeded, ref found, ref on);
            TripBit(m_ResidentAI, SkiDayRules.TripResidentAI, ref found, ref on);
            TripBit(m_ResidentActions, SkiDayRules.TripResidentActions, ref found, ref on);
            TripBit(m_ResourceBuyer, SkiDayRules.TripResourceBuyer, ref found, ref on);
            return on;
        }

        private static void TripBit(ComponentSystemBase system, int bit, ref int found, ref int on)
        {
            if (system == null)
                return;
            found |= bit;
            if (system.Enabled)
                on |= bit;
        }

        private static bool TripAllOn(int found, int on)
            => (found & SkiDayRules.TripAll) == SkiDayRules.TripAll && (on & SkiDayRules.TripAll) == SkiDayRules.TripAll;

        /// <summary>Runs right after the armed gate of every pass. A change of the trip systems is logged (at most Tuning.TripChangeLines
        /// per load) and the hub label follows. When LeisureSystem or CitizenBehaviorSystem is off (ArmCheck's SystemOff), ski days stop
        /// until the next load. The pass completes and is applied, the month in progress is written partial, and the claims are dropped
        /// (vanilla Leisure now). The check runs per pass because a mod system created after ours may disable one in its own load handler
        /// (handlers run in creation order, GameSystemBase.cs:29). Returns true when ski days stopped this pass.</summary>
        private bool TripSystemsTick()
        {
            int on = ReadTripSystems(out int found);
            if (on == m_TripOn && found == m_TripFound)
                return false;
            int planners = SkiOtherMods.TripPlannerMask;
            bool disarms = SkiDayRules.ArmCheck(m_LeisureIntervalRaw, m_TripInterval, m_BehaviorInterval, m_BehaviorOffset, on) ==
                           SkiDayRules.ArmVerdict.SystemOff;
            m_TripChanges++;
            if (m_TripChanges <= Tuning.TripChangeLines)
                Mod.Log.Warn(SkiTripSystems.ChangeLine(m_TripFound, m_TripOn, found, on, planners, disarms, m_TripChanges == Tuning.TripChangeLines));
            m_TripFound = found;
            m_TripOn = on;
            m_TripLabel = SkiTripSystems.Label(found, on, planners);
            m_TripBlocks = SkiTripSystems.BlocksSkiDays(on);
            Revision++;
            if (!disarms)
                return false;

            m_PassHandle.Complete();
            if (m_PassInFlight)
                ApplyPass();
            bool monthWritten = m_Month.Key != SkiDayRules.NoMonth;
            if (monthWritten)
                WriteDayLines(m_Month.Key, SinceText() + " (until ski days stopped)");
            // After m_Armed = false neither LedgerCheckTick nor CostDayEnd runs again. The preload / quit lines need m_Armed. So a pending
            // ledger check or an unwritten [cost] measurement says so here.
            if (m_LedgerCheckDue)
            {
                Mod.Log.Info($"SkiDays [day] {MonthText(m_VisitsClosedKey)} ledger check lost (ski days stopped before it was due; " +
                             $"{m_VisitsClosed.Count} resident arrival(s))");
                m_LedgerCheckDue = false;
            }
            CostStopped();
            FlushLogs(all: true);
            string off = "";
            if ((on & SkiDayRules.TripLeisure) == 0)
                off = SkiTripSystems.SystemName(SkiDayRules.TripLeisure);
            if ((on & SkiDayRules.TripBehavior) == 0)
                off += (off.Length > 0 ? ", " : "") + SkiTripSystems.SystemName(SkiDayRules.TripBehavior);
            string names = SkiTripSystems.Names(planners, true);
            // On the first pass after a load this runs before AdvanceMonth, so no month has started and nothing was written. The line says
            // which.
            Mod.Log.Warn($"SkiDays: stopped — {off} switched off ({(names.Length > 0 ? names : "no known replacement loaded")}); " +
                         (monthWritten ? "month written partial" : "no month started yet") +
                         $"; {m_Claims.Length} tracked claim(s) dropped (vanilla leisure trips now, the game finishes them)");
            m_Claims.Clear();
            m_PassInFlight = m_CensusInFlight = m_NearInFlight = false;
            m_Armed = false;
            m_DepotViews.Clear();   // no pass, no coach
            m_Hills.Clear();
            Revision++;
            return true;
        }

        /// <summary>The leisure route cap under which the game prices a ski day's first route. The system logs it once per Game load, right
        /// after the ARMED line. It reads the TripPriorityParametersData singleton through the game's own GetPriority / GetMaxCost
        /// (TripPriorityParametersData.cs:39-81, Leisure :73-77, GetMaxCost :83-86, TripNeededSystem.cs:1071, :1082). The retry after a
        /// failed route uses CitizenBehaviorSystem.kMaxPathfindCost (CitizenBehaviorSystem.cs:982, 1.6.2 :1012; ResidentAISystem.cs:3071).
        /// One of its lines always prints.</summary>
        private void CapLine()
        {
            try
            {
                if (m_TripPriorityQuery.IsEmptyIgnoreFilter)
                {
                    Mod.Log.Warn("SkiDays: leisure route cap unknown at load (no TripPriorityParametersData); the U9 reading is unchecked this load");
                    return;
                }
                // Game 1.7.0f1: a resident seeks leisure only while its counter (0-15) is at most LeisureConfigData.
                // m_LeisureCounterSeekThreshold and its wellbeing is under the threshold (CitizenBehaviorSystem.cs:512-516; prefab default
                // 13, LeisureConfigPrefab.cs:141). So that threshold is the cheapest end for a fresh decision (1.6: counter 128 of 255).
                // Log line, plus the counter hold's threshold (m_SeekThreshold). Ski-day claims honor the seek gate by construction: ClaimJob
                // takes only a citizen whose fresh Leisure has no target, and CitizenBehaviorSystem creates that Leisure only past the counter,
                // wellbeing, random and cooldown gate (CitizenBehaviorSystem.cs:508-558).
                int decidedCounter = Citizen.kLeisureCounterNeutral;
                using (EntityQuery cfgQuery = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Game.Prefabs.LeisureConfigData>()))
                {
                    if (cfgQuery.TryGetSingleton(out Game.Prefabs.LeisureConfigData cfg))
                        decidedCounter = math.clamp(cfg.m_LeisureCounterSeekThreshold, 0, Citizen.kMaxLeisure);
                }
                m_SeekThreshold = decidedCounter;
                Game.Prefabs.TripPriorityParametersData d = m_TripPriorityQuery.GetSingleton<Game.Prefabs.TripPriorityParametersData>();
                var decided = new Citizen();
                decided.SetLeisureCounter(decidedCounter);
                byte p128 = d.GetPriority(Game.Citizens.Purpose.Leisure, decided);
                byte p0 = d.GetPriority(Game.Citizens.Purpose.Leisure, new Citizen());   // counter 0: the top of the range
                float capMin = d.GetMaxCost(d.m_LeisurePriorityMin), capMax = d.GetMaxCost(p0), cap128 = d.GetMaxCost(p128);
                float work = d.GetMaxCost(d.GetPriority(Game.Citizens.Purpose.GoingToWork, default));
                float shop = d.GetMaxCost(d.GetPriority(Game.Citizens.Purpose.Shopping, default));
                float home = d.GetMaxCost(d.GetPriority(Game.Citizens.Purpose.GoingHome, default));
                string source = m_TripLabel.Length == 0
                    ? "base game"
                    : "trip systems " + SkiTripSystems.Short(m_TripFound, m_TripOn, SkiOtherMods.TripPlannerMask) + ": the replacement may price routes its own way";
                Mod.Log.Info(Invariant($"SkiDays: leisure route cap ({source}, TripPriorityParameters read at load): {d.m_BaseMaxCost:F0} x priority / 128; ") +
                             Invariant($"leisure priority {d.m_LeisurePriorityMin}-{d.m_LeisurePriorityMax} by the leisure counter = {capMin:F0}-{capMax:F0}, ") +
                             Invariant($"{cap128:F0}-{capMax:F0} for a citizen who just decided to go out (counter {decidedCounter} or less); work {work:F0}, shopping {shop:F0}, ") +
                             Invariant($"going home {home:F0}; the game's retry after a failed route uses {CitizenBehaviorSystem.kMaxPathfindCost:F0} ") +
                             "(CitizenBehaviorSystem); a ski day's first route is priced under the leisure cap (U9)");
            }
            catch (Exception e)
            {
                Mod.Log.Warn($"SkiDays: leisure route cap could not be read ({e.GetType().Name}: {e.Message}); the U9 reading is unchecked this load");
            }
        }


        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiDaySystem), perfT0);
        }

        private void OnUpdateBody()
        {
            try
            {
                if (m_Disabled || !m_Armed)
                    return;
                AreasReadCap();
                if (TripSystemsTick())
                    return; // a trip system is off and ski days stopped (logged)
                long t0 = Stopwatch.GetTimestamp();

                m_PassHandle.Complete();            // 1. scheduled one interval ago: already done
                m_OwnWaitMs = SkiFrameCost.Ms(t0);
                HandPlans();                        // 1b. the pass holders' plans of that pass (SkiDaySystem.Holders.cs)
                if (m_PassInFlight)
                    ApplyPass();                    // 2.
                TendBus();                          // 2a. the Ski Bus's guests (SkiDaySystem.Bus.cs)
                m_StepAt[0] = Stopwatch.GetTimestamp();   // the step clock (the slowest pass's steps in the [cost] line)
                HandLunch();                        // 2b. 1.0.5: the lunch share's inputs (the pass is complete)
                AdvanceMonth();                     // 3.
                LedgerCheckTick(); // 3b. once, 4,096 frames after a roll
                CostDayEnd(); // 3c. a midday measurement cut by the day change, partial
                m_StepAt[1] = Stopwatch.GetTimestamp();
                if (m_CensusInFlight)
                    ApplyCensus();                  // 4.
                if (m_NearInFlight)
                    ApplyNear(); // 4b. the walker scan
                m_StepAt[2] = Stopwatch.GetTimestamp();
                ClimateTick();                      // 5. (an hour change also sets m_CensusDue and m_NearDue, and m_HourStep)
                NearHourTick(); // 5c. the hourly `[near]` lines on an hour step
                m_StepAt[3] = Stopwatch.GetTimestamp();
                if (!m_Attraction.HasSnapshot && m_Claims.Length == 0)
                {
                    // 5b. After a load the attraction snapshot is empty until its first recompute (≤ 16 frames). This is not "no ski area",
                    // so no `[idle]` line yet.
                    FlushLogs(all: false);
                    return;
                }
                MaybeRebuildSnapshot();             // 6.
                PowderYearTick(); // 6b. the year's powder hours, at load and each year roll
                m_StepAt[4] = Stopwatch.GetTimestamp();

                bool work = m_Areas.Length > 0;
                if (!work)
                {
                    m_AreasRead = true;   // no area: no session to wait for
                    m_AreasReadCapped = false;
                    SetIdle();                      // 7. no ski area. Claims in flight still resolve (as orphans)
                    if (m_Claims.Length == 0)
                    {
                        FlushLogs(all: false);
                        return;
                    }
                }
                else
                {
                    ClearIdle();
                }
                MaybeRearmCost(); // daily at midday (this pass is then left out)
                // The [cost] pass: its synchronous measurement (a main-thread wait for the vanilla jobs, 36.6 ms on a huge 4-core city)
                // only with Options > Diagnostics; without it the line is written on the due pass with no synchronous figure.
                bool costDue = work && CostTimedDue();
                bool timed = costDue && SkiResortSettings.DiagnosticsOn;
                if (timed)
                    m_CensusDue = m_NearDue = true; // the timed pass carries every worker job (and the scan)
                if (work)
                    s_Warm.Note("pass with work");
                double jobsMs = Schedule(work, timed);   // 8.

                long tEnd = Stopwatch.GetTimestamp();
                double ms = SkiFrameCost.TicksMs(tEnd - t0);
                m_StepAt[5] = tEnd;
                RecordCost(ms, work, costDue, timed, jobsMs, t0);     // 9.
                FlushLogs(all: false);
                s_Warm.Flush();   // once per process, after the timer
            }
            catch (Exception e)
            {
                m_Disabled = true;
                try
                {
                    m_PassHandle.Complete();
                }
                catch (Exception)
                {
                    // the first exception is the one worth reporting
                }
                m_PassInFlight = m_CensusInFlight = m_NearInFlight = false;
                m_Error.Fail(nameof(SkiDaySystem), " — ski days disabled until the next game load (ski days already given finish as " +
                                                   "vanilla trips). Please report this stack", e);
            }
        }


        /// <summary>Main thread, after Complete. It books last pass's ClaimOut / ResolveOut into the month and the load totals. It copies
        /// tracks back (car: the "cannot reach" hysteresis) and copies every DUMP value into managed state. It writes the first / reach /
        /// area / lodges lines and publishes the views. The snapshot is still the one the pass ran with.</summary>
        private void ApplyPass()
        {
            m_PassInFlight = false;
            m_PassesLoad++;
            for (int i = 0; i < Stat.Count && i < m_PassStats.Length; i++)
                m_LastPassStats[i] = m_PassStats[i];
            m_LastPassFrame = m_PassFrame;
            m_LastPassKnown = true;
            if (m_LastPassStats[Stat.WalkRan] != 0)
            {
                m_WalkPassesLoad++;
                m_CityThis.WalkPasses++;
                m_CityThis.Walked += m_LastPassStats[Stat.Walked];
            }
            m_CityThis.FreshLocals += m_LastPassStats[Stat.FreshLocals];
            m_CityThis.FreshTourists += m_LastPassStats[Stat.FreshTourists];
            m_CityThis.FreshWithCar += m_LastPassStats[Stat.FreshWithCar];
            m_CityThis.ShoppingNeed += m_LastPassStats[Stat.ShoppingNeed];
            if (m_LastPassStats[Stat.CapReached] != 0 && !m_CapWarned)
            {
                m_CapWarned = true;
                Mod.Log.Warn($"SkiDays: {m_Claims.Length} ski days tracked — at the cap of {Tuning.ClaimsCap}; new ski days paused until " +
                             "some end (warned once per load)");
            }
            m_TrackedLast = m_Claims.Length;
            m_HolderLookedMax = Math.Max(m_HolderLookedMax, m_LastPassStats[Stat.HoldersLooked]);
            CopyRing();
            TakeResidentNotes();

            int areas = m_Areas.Length;
            int onTheWay = 0, onSite = 0, leaving = 0, watching = 0, following = 0, followSkipped = 0, sent = 0;
            int sentTourists = 0, arrivedPass = 0;   // the trip day's hourly counts
            if (m_ResolveOut.Length > areas)
            {
                ResolveOut orphan = m_ResolveOut[areas];
                arrivedPass += orphan.ArrivedWalk + orphan.ArrivedCar + orphan.ArrivedNoCar;
                AddLoad(orphan);
                m_LoadOrphaned += orphan.ArrivedWalk + orphan.ArrivedCar + orphan.ArrivedNoCar + orphan.Gone + orphan.Retargeted +
                                  orphan.Expired + orphan.Left;
                onTheWay += orphan.OnTheWay;
                onSite += orphan.OnSite;
                leaving += orphan.Leaving;     // the orphan row's measure rows belong to no area (its ring records still print)
                watching += orphan.Watching;
                following += orphan.Following; // orphans' follows count toward the city-wide cap too
                followSkipped += orphan.FollowSkipped;
            }
            // The clock of this apply (64 frames after the pass ran: under half a game minute) for the first-Full / closing minutes and the
            // `[area]` / `[closing]` lines.
            int minute = SkiDayTiming.MinuteOfDay(m_Time.normalizedTime);
            uint nowFrame = m_Simulation.frameIndex;

            // Per-lodge copies (DUMP) and the load's car failures per lodge.
            m_DumpLodges.Clear();
            for (int li = 0; li < m_Lodges.Length; li++)
            {
                LodgeJob lj = m_Lodges[li];
                int fails = li < m_LodgeCarFails.Length ? m_LodgeCarFails[li] : 0;
                if (fails > 0)
                    m_CarFailsByLodge[lj.Lodge] = (m_CarFailsByLodge.TryGetValue(lj.Lodge, out int n) ? n : 0) + fails;
                SiteOut so = li < m_SiteOut.Length ? m_SiteOut[li] : new SiteOut { NearestRunOrStationM = float.PositiveInfinity };
                LodgeParking p = default;
                bool parked = m_Parking != null && m_Parking.TryGetParking(lj.Lodge, out p); // managed data, no sync
                m_DumpLodges.Add(new DumpLodge
                {
                    Lodge = lj.Lodge,
                    Area = lj.Area,
                    Reject = li < m_LodgeReject.Length ? m_LodgeReject[li] : (byte)0,
                    HasPosition = so.HasPosition != 0,
                    Xz = so.Xz,
                    NearestM = so.NearestRunOrStationM,
                    ParkingKnown = parked,
                    ParkingDone = parked && p.Done,
                    CarSpaces = parked ? p.CarSpaces : -1,
                    LodgeIndex = lj.LodgeIndex,
                    Capacity = lj.Capacity,
                    NoRoadNeeded = lj.NoRoadNeeded != 0,
                    IsDepot = lj.IsDepot != 0,
                });
            }
            PublishDepots();

            m_DumpSigns.Clear();
            bool knobsOn = m_Knobs.LocalsPct > 0 || m_Knobs.TouristsPct > 0;
            bool changed = false;
            for (int a = 0; a < areas; a++)
            {
                AreaJob aj = m_Areas[a];
                Entity sign = aj.Sign;
                m_DumpSigns.Add(sign);
                AreaMemory mem = MemoryOf(sign);
                ClaimOut co = a < m_ClaimOut.Length ? m_ClaimOut[a] : default;
                ResolveOut ro = a < m_ResolveOut.Length ? m_ResolveOut[a] : default;
                AreaInfo info = a < m_AreaInfo.Count ? m_AreaInfo[a] : default;

                // The pass's arrivals count as "after the hill closed" when the snapshot it ran with had a known, released score and no
                // counted run (on-arrival bookings too). A closure edge (1 no counted run, 2 the night run closed) needs the hill (night
                // run) seen open since the load. The "seen" flags move only on a known, released score.
                bool scoreKnown = aj.ScoreKnown != 0, held = aj.WriteHeld != 0, nightOpen = aj.NightRunOpen != 0;
                bool closed = SkiDayRules.HillClosedForCount(scoreKnown, held, aj.RunsCounted);
                byte edge = SkiDayRules.ClosingEdgeOf(mem.HillOpenSeen, mem.NightOpenSeen, scoreKnown, held, aj.RunsCounted, nightOpen);
                if (scoreKnown && !held)
                {
                    mem.HillOpenSeen = aj.RunsCounted > 0;
                    mem.NightOpenSeen = aj.RunsCounted > 0 && nightOpen;
                }
                mem.This.Add(co, ro, aj.Powder, info.SnowHours, minute, closed, edge == 1);
                SkiSeasonReportSystem.Current?.NoteBusGuests(sign, ro.ArrivedBus);
                RushMeasure(mem, sign, co, aj.RushPowder);   // the rush's share of today's claims
                AddMeasure(mem, a); // this pass's measure rows into the month
                AddLoad(ro);
                m_LoadSent += co.Sent;
                m_LoadCars += co.CarsEnqueued;
                onTheWay += ro.OnTheWay;
                onSite += ro.OnSite;
                leaving += ro.Leaving;
                watching += ro.Watching;
                following += ro.Following;
                followSkipped += ro.FollowSkipped;
                sent += co.Sent;
                sentTourists += co.SentTourists;
                arrivedPass += ro.ArrivedWalk + ro.ArrivedCar + ro.ArrivedNoCar;

                // Tracks back into memory. The car track's "cannot reach" (hub row 20) is written to both.
                bool wasCannot = mem.Tracks[(int)SkiDayRules.TravelClass.Car].CannotReachShown;
                for (int c = 0; c < 3; c++)
                {
                    int ti = SkiDayTiming.TrackIndex(a, (byte)c);
                    if (ti >= 0 && ti < m_Tracks.Length)
                        mem.Tracks[c] = m_Tracks[ti];
                }
                TripDay(mem, a, sign, co, ro);
                RoomPass(mem, a, sign, co);
                HolderPass(mem, a, sign, co, ro);
                BudgetPass(mem, a);
                SkiDayRules.ClassTrack car = mem.Tracks[(int)SkiDayRules.TravelClass.Car];
                bool cannot = SkiDayRules.UpdateCannotReach(ref car);
                mem.Tracks[(int)SkiDayRules.TravelClass.Car] = car;
                int carTi = SkiDayTiming.TrackIndex(a, (byte)SkiDayRules.TravelClass.Car);
                if (carTi >= 0 && carTi < m_Tracks.Length)
                    m_Tracks[carTi] = car;

                mem.HasPass = true;
                mem.State = co.State;
                mem.Limit = co.Limit;
                mem.ClaimHours = co.ClaimHours != 0;
                mem.NightRunOpen = aj.NightRunOpen != 0;
                mem.NightKnown = scoreKnown && !held;   // TryNightRunKnown
                mem.Capacity = co.CapacityPeople;
                mem.TargetLodges = co.TargetLodges;
                if (co.LineLodges != mem.LineLodges && m_LineTrustOn)
                    Mod.Log.Info(Invariant($"SkiDays [trips] ski area {SkiLog.Ent(sign)}") + NameSuffix(sign) +
                                 Invariant($": a line stop within {SkiDayRules.LineStopM:F0} m of {co.LineLodges} of {co.TargetLodges} lodges that take guests"));
                mem.LineLodges = co.LineLodges;
                mem.LodgeCapacity = co.LodgeCapacity;
                mem.PriceTolerance = co.PriceTolerance;
                mem.SchoolFactor = aj.SchoolFactor;
                mem.GroomFactor = aj.GroomFactor;
                mem.WordOfMouth = aj.WordOfMouth;
                mem.StarDraw = aj.StarDraw;
                mem.Attraction = aj.Attraction;
                mem.OpenShare = aj.OpenShare;
                mem.Powder = aj.Powder;
                mem.RunsCapacity = aj.RunsCapacity;
                mem.SnowHours = info.SnowHours;
                mem.TopKnown = info.TopKnown;
                mem.TopM = info.TopM;
                mem.OnTheWay = ro.OnTheWay;
                mem.OnSite = ro.OnSite;
                mem.NotLeft = ro.NotLeft;
                mem.Riding = ro.Riding;
                mem.Leaving = ro.Leaving;
                mem.Watching = ro.Watching;
                mem.AtDoor = ro.AtDoor;
                mem.Following = ro.Following;
                mem.GuestsThisHour |= ro.OnSite + ro.Following > 0; // the hourly `[near]` line

                // Lodge-derived view fields (rows 21 and 22, and ReachLodge).
                int notSlopeside = 0, noParking = 0, reachFails = 0, depots = 0;
                Entity firstNotSlopeside = Entity.Null, firstNoParking = Entity.Null, reachLodge = Entity.Null;
                int lodgeEnd = Math.Min(aj.LodgeStart + aj.LodgeCount, m_DumpLodges.Count);
                for (int li = Math.Max(0, aj.LodgeStart); li < lodgeEnd; li++)
                {
                    DumpLodge dl = m_DumpLodges[li];
                    if (dl.IsDepot)
                    {
                        depots++;   // in no lodge row (not slope-side, no parking)
                    }
                    else if (dl.Reject == (byte)SkiDayRules.LodgeReject.NotSlopeside)
                    {
                        notSlopeside++;
                        firstNotSlopeside = Lower(firstNotSlopeside, dl.Lodge);
                    }
                    if (!dl.IsDepot && dl.Reject == (byte)SkiDayRules.LodgeReject.None && dl.ParkingKnown &&
                        SkiParkingRules.LodgeLacksParking(knobsOn, true, dl.ParkingDone, dl.CarSpaces))
                    {
                        noParking++;
                        firstNoParking = Lower(firstNoParking, dl.Lodge);
                    }
                    if (m_CarFailsByLodge.TryGetValue(dl.Lodge, out int f) && f > 0 &&
                        (f > reachFails || (f == reachFails && Lower(reachLodge, dl.Lodge) == dl.Lodge)))
                    {
                        reachFails = f;
                        reachLodge = dl.Lodge;
                    }
                }

                FirstLines(mem, sign, co, ro);
                if (cannot && !wasCannot)
                    ReachLine(mem, sign, reachLodge, on: true);
                else if (!cannot && wasCannot)
                    ReachLine(mem, sign, reachLodge, on: false); // the clear is logged too
                StateLine(mem, sign, (SkiDayRules.AreaState)co.State, ro.OnTheWay + ro.OnSite, co.CapacityPeople, (SkiDayLimit)co.Limit, minute);
                if (edge != 0)
                    ClosingLine(sign, edge, ro, minute, nowFrame); // once per closure edge per area
                LodgesLine(mem, sign, aj);

                var view = new SkiDayAreaView
                {
                    TargetLodges = co.TargetLodges,
                    LodgesNotSlopeside = notSlopeside,
                    FirstLodgeNotSlopeside = firstNotSlopeside,
                    ClaimHours = co.ClaimHours != 0,
                    OnTheWayOrOnSite = ro.OnTheWay + ro.OnSite,
                    Capacity = co.CapacityPeople,
                    Room = co.CapacityCarless,
                    Budgets = mem.Budgets,
                    Limit = (SkiDayLimit)co.Limit,
                    Powder = (float)aj.Powder,
                    CannotReach = cannot,
                    ReachCause = cannot ? SkiDayRules.DominantCause(car) : SkiDayRules.ReachCause.None,
                    ReachLodge = reachLodge,
                    ManyTooLate = mem.ManyTooLate,
                    LodgesNoParking = noParking,
                    FirstLodgeNoParking = firstNoParking,
                    Depots = depots,
                    DepotsNoRoad = info.Depots.NoRoad,
                    FirstDepotProblem = info.FirstDepotNoRoad,
                };
                SetMonthFields(ref view, mem);
                if (!m_Views.TryGetValue(sign, out SkiDayAreaView old) || !view.Same(old))
                {
                    m_Views[sign] = view;
                    changed = true;
                }
            }
            m_OnTheWayLast = onTheWay;
            m_OnSiteLast = onSite;
            m_LeavingLast = leaving;
            m_WatchingLast = watching;
            m_FollowingLast = following; // the next ResolveJob's FollowingLast (the cap's input)
            m_SentLast = sent; // the DUMP's "sent this pass" (tracked = the exact bucket sum)
            TripDayPass(sent, sentTourists, arrivedPass);
            if (followSkipped > 0 && !m_FollowWarned)
            {
                m_FollowWarned = true;
                Mod.Log.Warn($"SkiDays: {Tuning.FollowCap} guests already followed after leaving the lodge — more are booked \"not followed\" " +
                             "until some finish (measure only; warned once per load)");
            }
            m_AreasRead = true;   // every area of the snapshot now has a pass
            m_AreasReadCapped = false;
            if (changed)
                Revision++;
        }

        /// <summary>The learned trip times, once a day at 05:00 (SkiDayRules.LearnDayKey, EndTripDay), and the decisions this pass refused for time.
        /// Then too the careful start after a load can end (DrawStartOver). The day's outcomes say whether many ran out of time on the way (ManyTooLate), its
        /// decisions whether nearly all trips were too long (MostTooLong); a day with only a few of them waits for the next one.
        /// Writes the tracks in both places, as the pass does. Main thread, the pass is complete.</summary>
        private void TripDay(AreaMemory mem, int a, Entity sign, in ClaimOut co, in ResolveOut ro)
        {
            int day = SkiDayRules.LearnDayKey(m_PassDay, m_PassClock * 24.0);
            if (mem.TripDay == SkiDayRules.NoMonth || day > mem.TripDay)   // the game's date can round down at midnight for a moment
            {
                bool first = mem.TripDay == SkiDayRules.NoMonth;
                mem.TripDay = day;
                for (int c = 0; c < 3 && !first; c++)
                {
                    SkiDayRules.TravelClass cls = (SkiDayRules.TravelClass)c;
                    SkiDayRules.ClassTrack t = mem.Tracks[c];
                    string was = TripText(t);
                    int line = cls == SkiDayRules.TravelClass.NoCarFar ? mem.RefusedLine : 0;   // to a lodge with a line stop near it
                    if (SkiDayRules.EndTripDay(ref t, cls, mem.RefusedForTime[c] > line, m_TripKnobs, line > 0))
                        Mod.Log.Info(Invariant($"SkiDays [trips] ski area {SkiLog.Ent(sign)}") + NameSuffix(sign) +
                                     Invariant($": {ClassText((byte)c)} trip time {was} -> {TripText(t)}: no trip taught anything since 05:00 yesterday and ") +
                                     Invariant($"{mem.RefusedForTime[c]} decisions were refused for time, so the nearest try again"));
                    mem.Tracks[c] = t;
                    int ti = SkiDayTiming.TrackIndex(a, (byte)c);
                    if (ti >= 0 && ti < m_Tracks.Length)
                        m_Tracks[ti] = t;
                }
                Array.Clear(mem.RefusedForTime, 0, 3);
                mem.RefusedLine = 0;
                mem.StartDays += mem.StartToday > 0 ? 1 : 0;
                mem.StartToday = 0;
                if (SkiDayRules.DrawStartOver(mem.StartEnded, mem.StartDays))
                    mem.DrawPart = 1.0;
                if (mem.DayArrived + mem.DayFailed >= SkiDayRules.LateMinGuests)
                {
                    mem.LateOnTheWay = SkiDayRules.ManyTooLate(mem.DayArrived, mem.DayFailed, mem.DayOutOfTime);
                    mem.DayArrived = mem.DayFailed = mem.DayOutOfTime = 0;
                }
                if (mem.DayTooLong + mem.DayFit >= SkiDayRules.LateMinGuests)
                {
                    mem.WayTooLong = SkiDayRules.MostTooLong(mem.DayTooLong, mem.DayFit);
                    mem.DayTooLong = mem.DayFit = 0;
                }
                mem.ManyTooLate = mem.LateOnTheWay || mem.WayTooLong;
            }
            mem.DayArrived += ro.ArrivedWalk + ro.ArrivedCar + ro.ArrivedNoCar;
            mem.DayFailed += ro.Gone + ro.Retargeted + ro.Expired;
            mem.DayOutOfTime += ro.OutOfTime;
            mem.DayTooLong += co.TooLong;
            mem.RefusedLine += co.TooLateLine;
            mem.DayFit += co.Pool;   // a holder's own plan is no leisure decision and does not count
            int endedNow = ro.ArrivedWalk + ro.ArrivedCar + ro.ArrivedNoCar + ro.Gone + ro.Retargeted + ro.Expired;
            mem.StartToday += endedNow;
            mem.StartEnded = Math.Min(mem.StartEnded + endedNow, SkiDayRules.DrawStartGuests);
            int row = a * CM.Count;
            for (int c = 0; c < 3 && row + CM.Count <= m_ClaimMeasure.Length; c++)
                mem.RefusedForTime[c] += m_ClaimMeasure[row + CM.TooLateClosing + c] + m_ClaimMeasure[row + CM.TooLateOwn + c];
        }

        /// <summary>A learned trip time as "4.8 h + 1.18 h a km" (km as the crow flies).</summary>
        private static string TripText(in SkiDayRules.ClassTrack t)
            => Invariant($"{t.FixedHours:F1} h + {SkiDayRules.TripHours(1000.0, t) - t.FixedHours:F2} h a km");

        /// <summary>The budgets of the guests who decided in this pass, into the area's counts. Once a game hour they become the shares the hub
        /// shows (a new array only when one changed). Main thread, the pass is complete.</summary>
        private void BudgetPass(AreaMemory mem, int a)
        {
            mem.BudgetCounts ??= SkiBudgetRules.StartCounts(BudgetRefs.Known);
            int row = a * CM.Count + CM.Budget;
            for (int i = 0; i < SkiBudgetRules.Rows && row + i < m_ClaimMeasure.Length; i++)
                mem.BudgetCounts[i] += m_ClaimMeasure[row + i];
            int hour = (int)(m_PassClock * 24f);
            if (mem.Budgets != null && hour == mem.BudgetHour)
                return;
            mem.BudgetHour = hour;
            int[] shares = SkiBudgetRules.Shares(mem.BudgetCounts);
            bool same = mem.Budgets != null;
            for (int i = 0; i < shares.Length && same; i++)
                same = shares[i] == mem.Budgets[i];
            if (!same)
                mem.Budgets = shares;
        }

        /// <summary>The hill's half of the draw (SkiDayRules.Draw), for the next pass: once per snapshot the free room (SkiDayRules.FreeRoom) =
        /// the room the season passes are limited by (TryCopyPresaleInputs) minus a day's tourist guests, last month's average from the area's
        /// saved history or today's from the guest ledger. After a load also the guests CountBeforeLoadJob counted. Main thread, the pass is
        /// complete.</summary>
        private void RoomPass(AreaMemory mem, int a, Entity sign, in ClaimOut co)
        {
            mem.Draw = co.Draw;
            mem.DrawPlaces = co.DrawPlaces;
            AreaJob aj = m_Areas[a];
            mem.BeforeLoad = aj.BeforeLoad;
            if (mem.RoomDue)
            {
                PresaleCopy copy = TryCopyPresaleInputs(sign, m_RoomTargets, out SkiDayPresaleInputs inputs);
                if (copy != PresaleCopy.NotReady)
                {
                    mem.RoomDue = false;
                    int days = SkiDayRules.DaysPerMonth(m_Time.daysPerYear);
                    mem.FreeRoom = copy == PresaleCopy.Ready
                        ? SkiDayRules.FreeRoom(inputs.Room, TouristsLastMonth(sign), days, TouristsToday(mem, sign, days))
                        : 0;
                }
            }
            aj.FreeRoom = mem.FreeRoom;
            aj.DrawPart = mem.DrawPart;
            m_Areas[a] = aj;
        }

        /// <summary>The tourist guests of today at <paramref name="sign"/>, outings too (the guest ledger, which a save keeps). A month of one
        /// day is today. In a longer one the day counts from the first look at it, so after a load from there.</summary>
        private int TouristsToday(AreaMemory mem, Entity sign, int daysPerMonth)
        {
            int month = m_Counter.TryGetMonth(sign, out SkiResortLedger.Entry e) ? Math.Max(0, e.This.TouristGuests) : 0;
            if (daysPerMonth <= 1)
                return month;
            if (mem.TouristDay != m_PassDay || month < mem.TouristsBefore)
            {
                // a new day, or a new month began since the last look (its count starts at 0)
                mem.TouristsBefore = month < mem.TouristsBefore ? 0 : month;
                mem.TouristDay = m_PassDay;
            }
            return month - mem.TouristsBefore;
        }

        /// <summary>The tourist guests of the last closed month at <paramref name="sign"/>, 0 when its history has none.</summary>
        private int TouristsLastMonth(Entity sign)
        {
            if (!EntityManager.HasBuffer<SkiResortHistoryMonth>(sign))
                return 0;
            DynamicBuffer<SkiResortHistoryMonth> months = EntityManager.GetBuffer<SkiResortHistoryMonth>(sign, true);
            int now = SkiMoneyRules.MonthKey(m_Time.year, m_Time.normalizedDate);
            for (int i = months.Length - 1; i >= 0 && months[i].m_MonthKey >= now - 1; i--)
            {
                if (HubRules.IsSavedLastMonth(months[i].m_MonthKey, months[i].IsGap, now))
                    return Math.Max(0, months[i].m_Tourists);
            }
            return 0;
        }

        private void AddMeasure(AreaMemory mem, int a)
        {
            NativeArray<int> rm = m_ResolveMeasure.AsArray();
            int b = a * RM.Count;
            for (int k = 0; k < RM.Count && b + k < rm.Length; k++)
                mem.MThis[k] += rm[b + k];
            NativeArray<double> rh = m_ResolveHours.AsArray();
            b = a * RH.Count;
            for (int k = 0; k < RH.Count && b + k < rh.Length; k++)
                mem.HThis[k] += rh[b + k];
            NativeArray<int> cm = m_ClaimMeasure.AsArray();
            b = a * CM.Count;
            for (int k = 0; k < CM.Count && b + k < cm.Length; k++)
                mem.CThis[k] += cm[b + k];
        }

        /// <summary>The trip day at each applied pass, by the clock the pass ran at (Schedule). A new day writes the finished day's
        /// `SkiDays [trips]` line (its last `[hour]` line first) and starts over. A new hour writes the finished hour's `SkiDays [hour]`
        /// line (Options > Diagnostics > Measurement diagnostics only). Then the pass's counts: sent, fresh decisions, on-time arrivals,
        /// the outing arrivals the guest counter booked since the last pass, and the trip cells of every measure row (areas and
        /// orphans).</summary>
        private void TripDayPass(int sent, int sentTourists, int arrived)
        {
            int minute = SkiDayTiming.MinuteOfDay(m_PassClock);
            int hour = SkiDayTripDay.HourOf(minute);
            if (m_TripDay.DayKey != m_PassDay)
            {
                WriteTripLines("");
                m_TripDay.Reset(m_PassDay);
                m_TripHour = -1;
            }
            else if (m_TripHour >= 0 && hour != m_TripHour)
            {
                TripHourLine(m_TripHour);
            }
            m_TripHour = hour;
            m_TripDay.AddPass(minute, m_PassTiltOn, sent, sentTourists,
                              m_LastPassStats[Stat.FreshLocals] + m_LastPassStats[Stat.FreshTourists], m_LastPassStats[Stat.FreshWithCar], arrived);
            if (m_Counter != null)
            {
                // The counter's totals restart at a load: a total under the booked one is all new.
                long people = m_Counter.OutingPeopleTotal, parties = m_Counter.OutingPartiesTotal, lodge = m_Counter.OutingAtLodgeTotal;
                long dPeople = people >= m_OutingPeopleSeen ? people - m_OutingPeopleSeen : people;
                long dParties = parties >= m_OutingPartiesSeen ? parties - m_OutingPartiesSeen : parties;
                long dLodge = lodge >= m_OutingAtLodgeSeen ? lodge - m_OutingAtLodgeSeen : lodge;
                m_OutingPeopleSeen = people;
                m_OutingPartiesSeen = parties;
                m_OutingAtLodgeSeen = lodge;
                if (dPeople + dParties > 0)
                    m_TripDay.AddOuting(minute, (int)Math.Min(dPeople, int.MaxValue), (int)Math.Min(dParties, int.MaxValue), (int)Math.Min(dLodge, int.MaxValue));
            }
            NativeArray<int> rm = m_ResolveMeasure.AsArray();
            NativeArray<double> rh = m_ResolveHours.AsArray();
            int rows = Math.Min(rm.Length / RM.Count, rh.Length / RH.Count);
            for (int r = 0; r < rows; r++)
            {
                int mb = r * RM.Count, hb = r * RH.Count;
                for (int cell = 0; cell < SkiDayTripDay.Cells; cell++)
                {
                    int n = rm[mb + RM.TripN + cell];
                    if (n == 0)
                        continue;
                    m_TripDay.AddCell(cell, n, rm[mb + RM.TripStopN + cell], rm[mb + RM.TripHeld + cell], rm[mb + RM.TripFareN + cell],
                                      rm[mb + RM.TripWaited + cell], rm[mb + RM.TripGaveUp + cell], rh[hb + RH.TripWalkTo + cell],
                                      rh[hb + RH.TripWait + cell],
                                      rh[hb + RH.TripRide + cell], rh[hb + RH.TripWalkFrom + cell], rh[hb + RH.TripWaitAll + cell],
                                      rh[hb + RH.TripStopM + cell], rh[hb + RH.TripFare + cell]);
                }
            }
        }

        /// <summary>The finished hour's `SkiDays [hour]` line (Measurement diagnostics, a city with anything of ours, an hour that counted
        /// anything).</summary>
        private void TripHourLine(int hour)
        {
            if (m_TripDay.HasData && SkiResortSettings.DiagnosticsOn && ResortPresence.EverSeen && !m_TripDay.HourEmpty(hour))
                Mod.Log.Info(m_TripDay.HourLine(TripDayText(m_TripDay.DayKey), hour));
        }

        /// <summary>The day's last `[hour]` line and its `SkiDays [trips]` line, when the day has counts. <paramref name="label"/> follows
        /// the day text ("" at a day change, " (until the load)" before a load).</summary>
        private void WriteTripLines(string label)
        {
            if (!m_TripDay.HasData || m_TripDay.DayKey == SkiDayTripDay.NoDay || !ResortPresence.EverSeen)
                return;
            if (m_TripHour >= 0)
                TripHourLine(m_TripHour);
            Mod.Log.Info(m_TripDay.DayLine(TripDayText(m_TripDay.DayKey) + label, TripParking()));
        }

        /// <summary>The day text: the month text at 12 days a year (DayKey = MonthKey there, SkiDayRules.DayKey), else "day key N".</summary>
        private string TripDayText(int dayKey)
            => m_Time != null && m_Time.daysPerYear == 12 ? MonthText(dayKey) : "day key " + dayKey.ToString(CultureInfo.InvariantCulture);

        /// <summary>The parking census of the snapshot's target road lodges (no depot, no roadless or merged lodge), summed.</summary>
        private ParkingFees TripParking()
        {
            ParkingFees f = ParkingFees.None;
            if (m_Parking == null)
                return f;
            for (int li = 0; li < m_Lodges.Length; li++)
            {
                LodgeJob lj = m_Lodges[li];
                if (lj.IsDepot != 0 || lj.NoRoadNeeded != 0 || lj.Merged != 0 || lj.Lodge == Entity.Null)
                    continue;
                if (m_Parking.TryGetParking(lj.Lodge, out LodgeParking p) && p.Done)
                    f.AddLodge(p.CarSpaces, p.FreeSpaces, p.FeeMin, p.FeeMax, p.FeeSpaceSum);
            }
            return f;
        }

        private void CopyRing()
        {
            if (m_RingState.Length < 2 || m_RingState[1] == m_RingCopyTotal)
                return;
            int n = Math.Min(m_Ring.Length, m_RingCopy.Length);
            for (int i = 0; i < n; i++)
                m_RingCopy[i] = m_Ring[i];
            m_RingCopyNext = m_RingState[0];
            m_RingCopyTotal = m_RingState[1];
        }

        /// <summary>This pass's resident notes into the visit lists: an arrival adds a visit. A visit end sets the guest-scan verdict of
        /// the visit with the same citizen and arrival frame.</summary>
        private void TakeResidentNotes()
        {
            for (int i = 0; i < m_ResidentNotes.Length; i++)
            {
                ResidentNote n = m_ResidentNotes[i];
                if (n.Kind == 0)
                    m_VisitsThis.Add(new ResidentVisit { Citizen = n.Citizen, ArrivalFrame = n.ArrivalFrame, Verdict = 255 });
                else if (!SetVerdict(m_VisitsThis, n))
                    SetVerdict(m_VisitsClosed, n);
            }
        }

        private static bool SetVerdict(List<ResidentVisit> visits, in ResidentNote n)
        {
            for (int i = visits.Count - 1; i >= 0; i--)
            {
                ResidentVisit v = visits[i];
                if (v.Citizen != n.Citizen || v.ArrivalFrame != n.ArrivalFrame)
                    continue;
                v.Verdict = n.Verdict;
                visits[i] = v;
                return true;
            }
            return false;
        }

        private void AddLoad(in ResolveOut ro)
        {
            m_LoadArrived += ro.ArrivedWalk + ro.ArrivedCar + ro.ArrivedNoCar;
            m_LoadGone += ro.Gone;
            m_LoadRetargeted += ro.Retargeted;
            m_LoadRetargetedAtOrigin += ro.RetargetedAtOrigin;
            m_LoadExpired += ro.Expired;
            m_LoadLeft += ro.Left;
            m_LoadArrivedNoLeisure += ro.ArrivedNoLeisure;
        }

        private void SetMonthFields(ref SkiDayAreaView view, AreaMemory mem)
        {
            view.SentThisMonth = mem.This.Sent;
            view.SentCarThisMonth = mem.This.SentCar;
            view.SentNoCarThisMonth = mem.This.SentNoCar;
            view.ArrivedThisMonth = mem.This.Arrived;
            view.ArrivedLastMonth = m_Month.LastKnown ? mem.Last.Arrived : -1;
            view.BusArrivedThisMonth = mem.This.ArrivedBus;
        }

        /// <summary>After a roll or a jump the month fields of the views move at once (not one pass later).</summary>
        private void RefreshViewMonths()
        {
            bool changed = false;
            for (int i = 0; i < m_DumpSigns.Count; i++)
            {
                Entity sign = m_DumpSigns[i];
                if (!m_Views.TryGetValue(sign, out SkiDayAreaView view) || !m_State.TryGetValue(sign, out AreaMemory mem))
                    continue;
                SkiDayAreaView next = view;
                SetMonthFields(ref next, mem);
                if (!next.Same(view))
                {
                    m_Views[sign] = next;
                    changed = true;
                }
            }
            if (changed)
                Revision++;
        }


        private void AdvanceMonth()
        {
            int key = SkiMoneyRules.MonthKey(m_Time.year, m_Time.normalizedDate);
            int prev = m_Month.Key;
            bool jump = prev != SkiDayRules.NoMonth && key != prev && !(prev != int.MaxValue && key == prev + 1);
            if (jump)
                WriteDayLines(prev, SinceText() + " (until the jump)");
            // Frames do not jump with the clock, so a month that rolls after far fewer frames than a month holds (a developer time jump)
            // closes partial (95 % rule, SkiMoneyRules.IsShortMonth). The guest counter applies the same rule.
            uint now = m_Simulation.frameIndex;
            int days = m_Time.daysPerYear;
            string closedSince = SinceText();   // read before the step moves m_Month and m_MonthByJump
            bool closedSinceLoad = m_Month.ThisSinceLoad;
            uint simulated = now - m_MonthStartFrame;
            bool closedShort = m_HasMonthStart && SkiMoneyRules.IsShortMonth(simulated, days);
            SkiDayRules.MonthStep step = SkiDayRules.Advance(ref m_Month, key, closedShort);
            if (step != SkiDayRules.MonthStep.None)
            {
                m_MonthStartFrame = now;
                m_HasMonthStart = true;
                m_MonthByJump = step == SkiDayRules.MonthStep.Jumped;
            }
            switch (step)
            {
                case SkiDayRules.MonthStep.Rolled:
                {
                    string label = closedSinceLoad ? closedSince
                        : closedShort ? Invariant($" (partial: {SkiMoneyRules.SimulatedPct(simulated, days)} % of a month simulated)") : "";
                    WriteDayLines(prev, label);   // the closed month is still in This
                    DriftCheck(prev);
                    foreach (AreaMemory mem in m_State.Values)
                    {
                        mem.Last = mem.This;
                        mem.This = SkiDayMonth.Empty();
                        mem.RollMeasure();
                    }
                    m_CityThis = default;
                    RollVisits(prev, now);
                    DropAbsentAreas();
                    RefreshViewMonths();
                    break;
                }
                case SkiDayRules.MonthStep.Jumped:
                    Mod.Log.Info($"SkiDays [day] the calendar jumped from {MonthText(prev)} to {MonthText(key)} (time changed) — " +
                                 "last month unknown; counting restarts");
                    foreach (AreaMemory mem in m_State.Values)
                    {
                        mem.This = SkiDayMonth.Empty();
                        mem.Last = SkiDayMonth.Empty();
                        mem.ClearMeasure();
                    }
                    m_CityThis = default;
                    // Name the closed month only when its check had not run yet. Name the month in progress (prev) whenever it had resident
                    // arrivals. Both lists are dropped here.
                    if (m_LedgerCheckDue)
                        Mod.Log.Info($"SkiDays [day] {MonthText(m_VisitsClosedKey)} ledger check skipped (time jumped before it ran; " +
                                     $"{m_VisitsClosed.Count} resident arrival(s))");
                    if (m_VisitsThis.Count > 0)
                        Mod.Log.Info($"SkiDays [day] {MonthText(prev)} ledger check not possible (time jumped; {m_VisitsThis.Count} resident arrival(s))");
                    m_VisitsThis.Clear();
                    m_VisitsClosed.Clear();
                    m_VisitsClosedKey = SkiDayRules.NoMonth;
                    m_LedgerCheckDue = false;
                    RefreshViewMonths();
                    break;
            }
        }

        /// <summary>The month in progress's start label: "" (a full month so far), " (since load)", or " (since the time jump)".</summary>
        private string SinceText()
        {
            if (!m_Month.ThisSinceLoad)
                return "";
            return m_MonthByJump ? " (since the time jump)" : " (since load)";
        }


        /// <summary>At a roll, a closed month still waiting for its check is checked now. Then the month in progress becomes the closed one
        /// and a new list starts.</summary>
        private void RollVisits(int closedKey, uint now)
        {
            if (m_LedgerCheckDue)
                RunLedgerCheck();
            List<ResidentVisit> swap = m_VisitsClosed;
            m_VisitsClosed = m_VisitsThis;
            m_VisitsThis = swap;
            m_VisitsThis.Clear();
            m_VisitsClosedKey = closedKey;
            m_VisitsClosedAt = now;
            m_LedgerCheckDue = true;
        }

        /// <summary>Every pass: the check is due Tuning.LedgerCheckDelayFrames after the roll. A check due at a load is lost (memory only).</summary>
        private void LedgerCheckTick()
        {
            if (m_LedgerCheckDue && m_Simulation.frameIndex - m_VisitsClosedAt >= Tuning.LedgerCheckDelayFrames)
                RunLedgerCheck();
        }

        /// <summary>Matches the resident ski-day arrivals of the closed month, PER RESIDENT, against the number of times the guest counter
        /// booked that resident in that month and the next (TryResidentVisits). The ledger counts every visit, so a set would call both
        /// visits of a resident "counted" when the counter booked one. A resident's uncounted visits are taken as the likeliest ones by the
        /// guest-scan timing verdict (missed first, then not over, unsure, seen). The counter's count may include a vanilla leisure visit
        /// to the lodge, which can hide one missed ski-day visit (accepted). One city-wide line per month.</summary>
        private void RunLedgerCheck()
        {
            m_LedgerCheckDue = false;
            if (m_Areas.Length == 0 && m_VisitsClosed.Count == 0)
                return;   // no ski area, nothing to check
            int key = m_VisitsClosedKey;
            string month = MonthText(key);
            bool armed = m_Counter != null && m_Counter.IsArmed;
            bool held = armed && (m_Counter.TryResidentVisits(Entity.Null, key, out int _) || m_Counter.TryResidentVisits(Entity.Null, key + 1, out int _));
            m_LedgerTally.Clear();
            for (int i = 0; i < m_VisitsClosed.Count; i++)
            {
                ResidentVisit v = m_VisitsClosed[i];
                m_LedgerTally.TryGetValue(v.Citizen, out VisitTally t);
                t.Visits++;
                if (v.Verdict == (byte)SkiDayTiming.ScanVerdict.Missed)
                    t.Missed++;
                else if (v.Verdict == (byte)SkiDayTiming.ScanVerdict.Unsure)
                    t.Unsure++;
                else if (v.Verdict == (byte)SkiDayTiming.ScanVerdict.Seen)
                    t.Seen++;
                else
                    t.NotOver++;
                m_LedgerTally[v.Citizen] = t;
            }
            int inMonth = 0, inNext = 0, missed = 0, unsure = 0, seen = 0, notOver = 0, repeat = 0;
            foreach (KeyValuePair<Entity, VisitTally> pair in m_LedgerTally)
            {
                VisitTally t = pair.Value;
                if (t.Visits > 1)
                    repeat++;
                if (!held)
                    continue;
                m_Counter.TryResidentVisits(pair.Key, key, out int k0);
                m_Counter.TryResidentVisits(pair.Key, key + 1, out int k1);
                int c0 = Math.Min(t.Visits, k0), c1 = Math.Min(t.Visits - c0, k1);
                inMonth += c0;
                inNext += c1;
                int left = t.Visits - c0 - c1, take;
                take = Math.Min(left, t.Missed);
                missed += take;
                left -= take;
                take = Math.Min(left, t.NotOver);
                notOver += take;
                left -= take;
                take = Math.Min(left, t.Unsure);
                unsure += take;
                seen += left - take;
            }
            string who = Invariant($"{m_VisitsClosed.Count} by {m_LedgerTally.Count} resident(s) ({repeat} came more than once)");
            string body = !held
                ? Invariant($"ledger check not possible (guest counter not armed or its months moved on; resident arrivals {who})")
                : Invariant($"ledger check (resident ski-day arrivals of the month against the guest ledger's residents, matched per resident): arrivals {who}; ") +
                  Invariant($"counted {inMonth + inNext} (in that month {inMonth}, booked into the next {inNext}); not counted {missed + unsure + seen + notOver} ") +
                  Invariant($"(guest-scan timing: missed {missed}, unsure {unsure}, seen {seen}, visit not over at the check {notOver})");
            m_LastLedgerCheck = month + " " + body;
            Mod.Log.Info($"SkiDays [day] {month} {body}");
        }

        /// <summary>No fresh leisure decision at home in a whole month although citizens with Leisure were
        /// walked (the vanilla candidate filter may have changed). Once per load.</summary>
        private void DriftCheck(int key)
        {
            if (m_DriftWarned || m_CityThis.WalkPasses < Tuning.DriftMinWalkPasses || m_CityThis.Walked <= 0 || m_CityThis.FreshLocals != 0)
                return;
            m_DriftWarned = true;
            Mod.Log.Warn($"SkiDays [drift] no fresh leisure decision at home in {MonthText(key)} although {m_CityThis.Walked} citizen(s) " +
                         $"with Leisure were walked over {m_CityThis.WalkPasses} pass(es) — the vanilla candidate filter may have changed " +
                         "(patch?); ski days found no one to send (warned once per load)");
        }

        private void DropAbsentAreas()
        {
            m_PruneScratch.Clear();
            foreach (Entity sign in m_State.Keys)
            {
                if (!m_SnapSigns.Contains(sign))
                    m_PruneScratch.Add(sign);
            }
            for (int i = 0; i < m_PruneScratch.Count; i++)
                m_State.Remove(m_PruneScratch[i]);
        }

        /// <summary>One line per ski area with memory, then the total, for the month in This (at a roll the closed month before the shift,
        /// before a jump or a load the month in progress). <paramref name="label"/> follows the month (since load, partial, until the jump
        /// / load, since the time jump). An area with pool 0 and nothing sent writes one short line. With Measurement diagnostics each area's
        /// line is followed by its measure lines ("(measure: failures)", "(measure: trips and stays)", "(measure: modes, scan, powder)").</summary>
        private void WriteDayLines(int key, string label)
        {
            string month = MonthText(key) + label;
            int sent = 0, arrived = 0, failed = 0;
            foreach (KeyValuePair<Entity, AreaMemory> pair in m_State)
            {
                AreaMemory mem = pair.Value;
                SkiDayMonth m = mem.This;
                sent += m.Sent;
                arrived += m.Arrived;
                failed += m.Gone + m.Retargeted + m.Expired;
                if (m.Pool == 0 && m.Sent == 0 && m.Arrived == 0 && m.Gone + m.Retargeted + m.Expired == 0)
                {
                    Mod.Log.Info($"SkiDays [day] {month} ski area {SkiLog.Ent(pair.Key)}{NameSuffix(pair.Key)}: pool 0, no ski-day activity");
                    continue;
                }
                Mod.Log.Info($"SkiDays [day] {month} ski area {SkiLog.Ent(pair.Key)}{NameSuffix(pair.Key)}: {DayBody(mem, m)}");
                if (!SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn)
                    continue;
                string[] parts = MeasureParts(mem, m, mem.MThis, mem.HThis, mem.CThis, m_LeisureInterval, m_TripKnobs);
                string head = $"SkiDays [day] {month} ski area {SkiLog.Ent(pair.Key)}{NameSuffix(pair.Key)} (measure";
                if (parts == null)
                    continue;
                for (int p = 0; p < parts.Length; p++)
                {
                    if (parts[p].Length > 0)
                        Mod.Log.Info(head + ": " + s_MeasurePartWords[p] + "): " + parts[p]); // up to three lines
                }
            }
            SkiDayCityMonth city = m_CityThis;
            // Silent in a city that never had anything of ours this load.
            if (ResortPresence.EverSeen)
            {
            Mod.Log.Info($"SkiDays [day] {month} all ski areas: sent {sent}, arrived {arrived}, failed {failed}; fresh decisions " +
                         $"{city.FreshLocals + city.FreshTourists} (locals at home {city.FreshLocals}, tourists in a hotel {city.FreshTourists}; " +
                         $"{city.FreshWithCar} with a car; {city.ShoppingNeed} waiting to shop); citizens with Leisure walked {city.Walked} over " +
                         $"{city.WalkPasses} pass(es); {CensusText()}; " + CityCostText(city));
            }
        }

        private static string CityCostText(in SkiDayCityMonth city)
        {
            return city.CostPasses > 0
                ? Invariant($"pass cost mean {city.CostSumMs / city.CostPasses:F3} ms, max {city.CostMaxMs:F3} ms at {ClockText(city.CostMaxMinute)} (of it {city.CostMaxWaitMs:F3} ms waiting for the pass before) over ") +
                  Invariant($"{city.CostPasses} passes with work")
                : "pass cost: no pass with work";
        }

        private static string PlacesText(int places) => places == int.MaxValue ? "no top" : Invariant($"{places} places left for it");

        /// <summary>The guests without a car and the line stops near the lodges, with the trust and the trip time they start or have learned.</summary>
        private static string LineText(AreaMemory mem, in SkiDayMonth m)
        {
            SkiDayRules.ClassTrack far = mem.Tracks[(int)SkiDayRules.TravelClass.NoCarFar];
            return Invariant($"; line stops: {(m.LineLodges > 0 ? "found" : "none")} within {SkiDayRules.LineStopM:F0} m of {m.LineLodges} lodge(s) at most, ") +
                   Invariant($"{mem.LineLodges} now; guests without a car sent {m.SentNoCar}, arrived {m.ArrivedNoCar}, of them to a lodge with a stop sent {m.SentLine}, ") +
                   Invariant($"arrived {m.ArrivedLine} (trust {SkiDayRules.LineConfidence(far):F2}, trip time {far.LineFixedHours:F1} h + ") +
                   Invariant($"{SkiDayRules.TravelHours(1000.0, far.LineKmPerHour):F2} h a km)");
        }

        /// <summary>One area's `[day]` line body: capacities, first Full clock, "arrived after the hill closed", "deadlines pulled in"
        /// (both always printed), the learned trip time by car or transit of guests who have a car, and their arrivals' plain speed.</summary>
        private static string DayBody(AreaMemory mem, in SkiDayMonth m)
        {
            SkiDayRules.ClassTrack car = mem.Tracks[(int)SkiDayRules.TravelClass.Car];
            string speeds = "trip time expected for guests with a car " + TripText(car) + Invariant($" (their arrivals alone {car.SpeedKmPerHour:F2} km per game hour)");
            return Invariant($"draw x{mem.Draw:F2} (free room {mem.FreeRoom}, {PlacesText(mem.DrawPlaces)}, {100.0 * mem.DrawPart:F0} % of the extra draw); pool {m.Pool} (locals {m.Pool - m.PoolTourists}, tourists {m.PoolTourists}); sent {m.Sent} (walk {m.SentWalk}, car {m.SentCar}, ") +
                   Invariant($"no car {m.SentNoCar}; tourists {m.SentTourists}); arrived {m.Arrived} (tourists {m.ArrivedTourists}); failed ") +
                   Invariant($"{m.Gone + m.Retargeted + m.Expired} (gone {m.Gone}, retargeted {m.Retargeted}, expired {m.Expired}); mean trip h walk ") +
                   Mean(m.HoursWalk, m.ArrivedWalk) + " car " + Mean(m.HoursCar, m.ArrivedCar) + " no car " + Mean(m.HoursNoCar, m.ArrivedNoCar) +
                   Invariant($"; capacity {m.CapacityMax} at most ({(SkiDayLimit)m.LimitAtMax}), {m.CapacityLast} at the last pass ({(SkiDayLimit)m.LimitLast}), ") +
                   Invariant($"peak on the hill {m.PeakActive}, full in {m.FullPasses} of {m.Passes} pass(es)") +
                   (m.FirstFullMinute >= 0 ? " (first at " + ClockText(m.FirstFullMinute) + ")" : "") +
                   Invariant($"; arrived after the hill closed {m.ArrivedHillClosed}") +
                   (m.HillClosings > 0
                       ? Invariant($" (closed {m.HillClosings} time(s), the last at {ClockText(m.LastCloseMinute)} with {m.OnTheWayAtClose} on the way and ") +
                         Invariant($"{m.OnSiteAtClose} on site)")
                       : "") +
                   Invariant($"; Ski Bus: planned {m.SentBus}, arrived {m.ArrivedBus}") +
                   LineText(mem, m) +
                   Invariant($"; deadlines pulled in {m.Pulled}; leisure counter held {m.Held} time(s), need met handed over {m.NeedMetHanded}") +
                   Invariant($"; parking: car guests sent past a full lot {m.ParkingRedirected}, sent without their car {m.ParkingRides}, car decisions refused (lots in reach full) {m.ParkingRefused}, ") +
                   Invariant($"parking the limit in {m.ParkingLimitPasses} of {m.Passes} passes, every lot in reach full in {m.ParkingFullPasses}, ") +
                   Invariant($"drive share {SkiDayRules.DriveShare(car):F2} (Car-class arrivals by car {car.Drove:F1} / other way {car.CameOtherWay:F1}, faded; prior ") +
                   Invariant($"{SkiDayRules.DriveSharePrior:F1}); powder ") +
                   (double.IsNaN(m.PowderMax) ? "-" : m.PowderMax.ToString("F2", CultureInfo.InvariantCulture)) +
                   Invariant($" at most ({m.SnowHoursAtMax} snow-hours); confidence walk {Conf(mem, SkiDayRules.TravelClass.Walk):F2} car ") +
                   Invariant($"{Conf(mem, SkiDayRules.TravelClass.Car):F2} no car {Conf(mem, SkiDayRules.TravelClass.NoCarFar):F2}; ") + speeds;
        }

        private static string Mean(double hours, int n)
        {
            return n > 0 ? (hours / n).ToString("F1", CultureInfo.InvariantCulture) : "-";
        }


        // Words, indexed by the SkiDayTiming / SkiDayRules enum literals. No word holds a comma (the
        // lists are comma-separated) and none nests parentheses in the DUMP history.
        private static readonly string[] s_ClassWords = { "walk", "car", "no car" };
        private static readonly string[] s_OutcomeWords = { "gone", "retargeted", "expired" };
        private static readonly string[] s_PlaceWords = { "never left home", "came back home", "road", "other building", "lodge", "deleted" };
        private static readonly string[] s_WhyWords =
            { "unknown", "ill", "moving away", "bedtime", "work or school", "shopping", "heading home", "other trip", "deleted" };
        private static readonly int[] s_WhyOrder = { 1, 2, 3, 4, 5, 6, 7, 8, 0 };   // "unknown" last
        private static readonly string[] s_MarkerWords =
            { "path failed at the start", "walker path failed", "vehicle path failed", "walker lost", "turned back" };
        private static readonly string[] s_LateWords = { "arrived late", "gave up", "deleted", "still not there after 6 h" };
        private static readonly string[] s_ClosestWords = { "under 0.5 km", "0.5-2 km", "farther", "never seen on the road" };
        // Bucket 0 (HeldAtHome) is never set and never printed. Bucket 1 reads "held a car" (seen holding the reserved car at one of our
        // looks).
        private static readonly string[] s_ReserveWords =
        {
            "held a car while still at home", "held a car", "left home with none seen",
            "held one but never left", "never held one and never left",
        };
        // Mode 0 (ArrivalMode.Foot) also holds an "other" vehicle only (ambulance, police car) and a ride that fell between two passes. So
        // it says what was not seen (the DUMP history names an "other vehicle").
        private static readonly string[] s_ModeWords = { "no car/transit/taxi/bike seen", "by car", "public transport", "taxi", "bike" };
        private static readonly string[] s_TransitKindWords = { "bus", "tram", "train", "subway", "boat", "other" };
        private static readonly string[] s_StayBinWords = { "0-0.5 h", "0.5-1 h", "1-2 h", "2-4 h", "4-6 h", "6+ h" };
        private static readonly string[] s_EndCauseWords =
        {
            "own deadline (sleep or work)", "lifts closing", Invariant($"leisure need met (counter at least {SkiDayTiming.NeedFilledCounter}, inferred)"),
            "new outing", "removed by the game", "walked out",
            Invariant($"still there {SkiDayTiming.HoursFor(SkiDayTiming.OnSiteGraceFrames):F0} h past the deadline"), "deleted",
            "removed (on arrival)", // EndCause.RemovedOnArrival = 8
        };
        private static readonly string[] s_ExitWords =
        {
            "going home", "to work or school", "shopping", "to another outing", "moving away", "to health care", "path failed",
            "other trip", "no trip purpose", "still inside after 2 h", "deleted",
        };
        // SkiDayTiming.RemoveWhy literals 0-9, printed in s_RemoveWhyOrder ("unknown" last). NoPurposeAt literals 0-5 ("placed" = the
        // game's teleport mark, m_PenaltyCounter at least PlacedMarkMin). MoveAwayReason literals 0-8 (Game.Agents/MoveAwayReason.cs, out
        // of range prints "-" through Word).
        private static readonly string[] s_RemoveWhyWords =
        {
            "unknown (on 1.7 mostly the game's leave roll, inferred)", "hotel money check", "moving away", "ill or hurt", "work time", "bedtime", "shopping errand",
            "lodge switched off", "need met", "no trip purpose",
        };
        private static readonly int[] s_RemoveWhyOrder = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 0 };
        private static readonly string[] s_NoPurposeAtWords =
            { "placed at home", "at home", "at the map edge", "placed elsewhere", "elsewhere", "in no building" };
        private static readonly string[] s_MoveReasonWords =
        {
            "no reason", "no suitable home", "not happy", "no adults", "no money", "tourist found no target",
            "tourist without a hotel", "hotel money check", "never moved in",
        };
        private static readonly string[] s_SpeedLearnWords =
        {
            "arrivals", "late arrivals", "on the road longer than expected", "failed within the expected time",
            "no information",
        };

        /// <summary>The measure body of one area's month in three parts, written as three lines (one line ran to about 3,500 characters):
        /// <paramref name="failures"/> = groups 1-10, <paramref name="trips"/> = groups 11-16, <paramref name="modes"/> = groups 17-19.
        /// Groups are left out when all zero. "; " separates groups, " | " the parts of one group.
        /// <paramref name="mi"/> / <paramref name="mh"/> / <paramref name="ci"/> are the month's RM, RH and CM arrays. <paramref name="tk"/> has
        /// the stay the fit check keeps free.</summary>
        private static void MeasureBody(AreaMemory mem, in SkiDayMonth m, int[] mi, double[] mh, int[] ci, int passInterval,
                                        in SkiDayRules.TripKnobs tk, out string failures, out string trips, out string modes)
        {
            var sb = new StringBuilder(1536);

            // 1. too late to fit (+ the expected ski days lost, an upper bound)
            int lateClosing = 0, lateOwn = 0;
            for (int c = 0; c < 3; c++)
            {
                lateClosing += ci[CM.TooLateClosing + c];
                lateOwn += ci[CM.TooLateOwn + c];
            }
            if (lateClosing + lateOwn > 0)
            {
                Group(sb).Append(Invariant($"too late to fit {lateClosing + lateOwn} (before closing {lateClosing}, before the guest's own deadline {lateOwn} | "));
                for (int c = 0; c < 3; c++)
                    sb.Append(c > 0 ? ", " : "").Append(s_ClassWords[c]).Append(' ').Append(ci[CM.TooLateClosing + c] + ci[CM.TooLateOwn + c]);
                sb.Append(Invariant($" | expected ski days lost ~{m.TooLateChanceSum:F0})"));
            }
            if (m.SentOffDay > 0)
                Group(sb).Append(Invariant($"sent only because of a day off {m.SentOffDay}"));
            // 2. pool mean chance
            if (m.Pool > 0)
                Group(sb).Append(Invariant($"pool mean chance {m.PoolChanceSum / m.Pool:F3}"));
            // 3. distance split (all, then the car class)
            string sentAll = Bands(ci, CM.SentBand, 0, 2, out int ns), arrAll = Bands(mi, RM.ArrivedBand, 0, 2, out int na),
                   failAll = Bands(mi, RM.FailedBand, 0, 2, out int nf);
            if (ns + na + nf > 0)
            {
                Group(sb).Append("by distance under 1 / 1-3 / 3-5 / 5-7 / 7+ km: sent ").Append(sentAll).Append(", arrived ").Append(arrAll)
                  .Append(", failed ").Append(failAll);
                string sentCar = Bands(ci, CM.SentBand, 1, 1, out int cs), arrCar = Bands(mi, RM.ArrivedBand, 1, 1, out int ca),
                       failCar = Bands(mi, RM.FailedBand, 1, 1, out int cf);
                if (cs + ca + cf > 0)
                    sb.Append(" | car class sent ").Append(sentCar).Append(", arrived ").Append(arrCar).Append(", failed ").Append(failCar);
            }
            // 4. failures per class by place, with residents / tourists per outcome (readable from the log,
            // not only from a DUMP taken before midnight)
            for (int c = 0; c < 3; c++)
            {
                bool any = false;
                for (int o = 0; o < 3; o++)
                {
                    int residents = 0, tourists = 0;
                    for (int p = 0; p < SkiDayTiming.PlaceCount; p++)
                    {
                        residents += FailAt(mi, o, p, c, 0);
                        tourists += FailAt(mi, o, p, c, 1);
                    }
                    if (residents + tourists == 0)
                        continue;
                    if (!any)
                        Group(sb).Append("failed ").Append(s_ClassWords[c]).Append(": ");
                    else
                        sb.Append(", ");
                    any = true;
                    sb.Append(s_OutcomeWords[o]).Append(' ').Append(residents + tourists)
                      .Append(Invariant($" (residents {residents}, tourists {tourists} | "));
                    bool firstPlace = true;
                    for (int p = 0; p < SkiDayTiming.PlaceCount; p++)
                    {
                        int k = FailAt(mi, o, p, c, 0) + FailAt(mi, o, p, c, 1);
                        if (k == 0)
                            continue;
                        sb.Append(firstPlace ? "" : ", ").Append(s_PlaceWords[p]).Append(' ').Append(k);
                        firstPlace = false;
                    }
                    sb.Append(')');
                }
            }
            // 5. why gone / retargeted
            for (int c = 0; c < 3; c++)
            {
                for (int o = 0; o < 2; o++)
                {
                    int n = 0;
                    for (int y = 0; y < SkiDayTiming.GoneWhyCount; y++)
                        n += mi[RM.GoneWhy + (o * SkiDayTiming.GoneWhyCount + y) * 3 + c];
                    if (n == 0)
                        continue;
                    Group(sb).Append("why ").Append(s_OutcomeWords[o]).Append(", ").Append(s_ClassWords[c]).Append(": ");
                    bool first = true;
                    for (int j = 0; j < s_WhyOrder.Length; j++)
                    {
                        int y = s_WhyOrder[j];
                        int k = mi[RM.GoneWhy + (o * SkiDayTiming.GoneWhyCount + y) * 3 + c];
                        if (k == 0)
                            continue;
                        sb.Append(first ? "" : ", ").Append(s_WhyWords[y]).Append(' ').Append(k);
                        first = false;
                    }
                }
            }
            // 6. expired by bound, then what became of them
            for (int c = 0; c < 3; c++)
            {
                int own = mi[RM.ExpiredBound + c * 2], closing = mi[RM.ExpiredBound + c * 2 + 1];
                if (own + closing > 0)
                    Group(sb).Append("expired ").Append(s_ClassWords[c]).Append(Invariant($": own deadline (sleep or work) {own}, lifts closing {closing}"));
                int late = 0;
                for (int r = 0; r < SkiDayTiming.LateResultCount; r++)
                    late += mi[RM.LateWatch + c * SkiDayTiming.LateResultCount + r];
                if (late == 0)
                    continue;
                // Booked when the 6 h watch ends, which can fall in the next month. The text says so.
                Group(sb).Append("after expiring (counted when the 6 h watch ended), ").Append(s_ClassWords[c]).Append(": ");
                for (int r = 0; r < SkiDayTiming.LateResultCount; r++)
                    sb.Append(r > 0 ? ", " : "").Append(s_LateWords[r]).Append(' ').Append(mi[RM.LateWatch + c * SkiDayTiming.LateResultCount + r]);
            }
            // 7. markers (failed, then arrived: "seen", so they undercount)
            for (int c = 0; c < 3; c++)
            {
                bool failedAny = MarkersText(sb, mi, RM.FailMarker, c, "markers in failed ", false);
                MarkersText(sb, mi, RM.ArrivedMarker, c, failedAny ? "in arrived " : "markers in arrived ", failedAny);
            }
            // 8. closest approach
            for (int c = 0; c < 3; c++)
            {
                int n = 0;
                for (int b = 0; b < 4; b++)
                    n += mi[RM.Closest + c * 4 + b];
                if (n == 0)
                    continue;
                Group(sb).Append("closest to the lodge before failing, ").Append(s_ClassWords[c]).Append(": ");
                for (int b = 0; b < 4; b++)
                    sb.Append(b > 0 ? ", " : "").Append(s_ClosestWords[b]).Append(' ').Append(mi[RM.Closest + c * 4 + b]);
            }
            // 9. failures by 2-hour bin
            {
                bool any = false;
                for (int o = 0; o < 3; o++)
                {
                    if (!AnyIn(mi, RM.FailClock + o * 12, 12))
                        continue;
                    if (!any)
                        Group(sb).Append("failures by 2-hour bin from 00:00: ");
                    else
                        sb.Append(" | ");
                    any = true;
                    sb.Append(s_OutcomeWords[o]);
                    for (int b = 0; b < 12; b++)
                        sb.Append(' ').Append(mi[RM.FailClock + o * 12 + b]);
                }
            }
            // 10. car reserve × mode. Invariant: the block's sum = the queued car claims that resolved this month (not CarsEnqueued, which
            // counts claims made). Every queued car claim has already left home by our first look (one pass after the claim), so the "held a
            // car while still at home" bucket is never set and is skipped here.
            {
                int reserve = 0;
                for (int j = 0; j < SkiDayTiming.CarReserveCount * SkiDayRules.ArrivalModes; j++)
                    reserve += mi[RM.CarReserve + j];
                int parked = m.SentCar - m.CarsEnqueued;
                if (reserve > 0 || parked > 0)
                {
                    Group(sb).Append(Invariant($"car reserve (car ski days that asked for a household car and ended {reserve}; {parked} more car ski days sent "))
                      .Append(Invariant($"this month already held a parked car; \"held\" = seen holding the reserved car at one of our looks, every {passInterval} "))
                      .Append("frames, after the game planned the first route): ");
                    for (int b = 1; b < SkiDayTiming.CarReserveCount; b++)
                    {
                        int n = 0;
                        for (int md = 0; md < SkiDayRules.ArrivalModes; md++)
                            n += mi[RM.CarReserve + b * SkiDayRules.ArrivalModes + md];
                        sb.Append(b > 1 ? ", " : "").Append(s_ReserveWords[b]).Append(' ').Append(n);
                        if (n > 0)
                            sb.Append(" (").Append(ModesText(mi, RM.CarReserve + b * SkiDayRules.ArrivalModes)).Append(')');
                    }
                }
            }
            failures = sb.ToString();
            sb.Clear();

            // 11. trip phases (arrivals: claim to leaving + leaving to arrival = the trip), all who left, the
            // hours on the road of failures
            {
                bool any = false;
                for (int c = 0; c < 3; c++)
                {
                    int n = PhaseN(mi, SkiDayTiming.Phase.LeaveToArrive, c);
                    if (n == 0)
                        continue;
                    if (!any)
                        Group(sb).Append("trip h (mean and count, arrivals unless said): ");
                    else
                        sb.Append(" | ");
                    any = true;
                    // "of it at the door" = departure to moving off (the game's Divert{PathFailed} wait, its removal is the end,
                    // ResidentAISystem.cs:2580-2590, :2787-2790). The variable unseen = arrivals whose walker was never seen moving off.
                    // LeaveToRide starts at the move: "door to the vehicle".
                    int unseen = mi[RM.DoorUnseen + c];
                    sb.Append(s_ClassWords[c]).Append(" claim to leaving home ").Append(PhaseMean(mi, mh, SkiDayTiming.Phase.ClaimToLeaveArrived, c))
                      .Append(", leaving to arrival ").Append(PhaseMean(mi, mh, SkiDayTiming.Phase.LeaveToArrive, c)).Append(" (").Append(n)
                      .Append("; of it at the door ").Append(Mean(mh[RH.Door + c], mi[RM.DoorN + c]))
                      .Append(unseen > 0 ? ", not seen for " + unseen.ToString(CultureInfo.InvariantCulture) : "").Append(')');
                    int rode = PhaseN(mi, SkiDayTiming.Phase.LeaveToRide, c);
                    if (rode > 0)
                    {
                        sb.Append(": door to the vehicle ").Append(PhaseMean(mi, mh, SkiDayTiming.Phase.LeaveToRide, c))
                          .Append(", riding ").Append(PhaseMean(mi, mh, SkiDayTiming.Phase.RideSpan, c))
                          .Append(" (seen in a vehicle ").Append(PhaseMean(mi, mh, SkiDayTiming.Phase.RideSeen, c))
                          .Append("), from the vehicle ").Append(PhaseMean(mi, mh, SkiDayTiming.Phase.RideToArrive, c))
                          .Append(" (").Append(rode).Append(" rode)");
                    }
                }
                for (int c = 0; c < 3; c++)
                {
                    int n = PhaseN(mi, SkiDayTiming.Phase.ClaimToLeaveAll, c);
                    if (n > 0)
                        Group(sb).Append("all ").Append(s_ClassWords[c]).Append(" guests who left: claim to leaving home ")
                          .Append(PhaseMean(mi, mh, SkiDayTiming.Phase.ClaimToLeaveAll, c)).Append(" (").Append(n).Append(')');
                }
                for (int c = 0; c < 3; c++)
                {
                    bool first = true;
                    for (int o = 0; o < 3; o++)
                    {
                        int phase = SkiDayTiming.Phase.RoadGone + o, n = PhaseN(mi, phase, c);
                        if (n == 0)
                            continue;
                        if (first)
                            Group(sb).Append("failed after leaving, ").Append(s_ClassWords[c]).Append(" hours on the road: ");
                        sb.Append(first ? "" : ", ").Append(s_OutcomeWords[o]).Append(' ').Append(PhaseMean(mi, mh, phase, c)).Append(" (").Append(n).Append(')');
                        first = false;
                    }
                    // Departed failures' door wait (group 1 of RM.DoorN / RH.Door) and those that never moved off. Every departed failure
                    // also books a road phase, so the group is open. Otherwise it is opened here.
                    int doorN = mi[RM.DoorN + 3 + c], never = mi[RM.NeverMovedFailed + c];
                    if (doorN + never > 0)
                    {
                        if (first)
                            Group(sb).Append("failed after leaving, ").Append(s_ClassWords[c]).Append(": ");
                        else
                            sb.Append(" | ");
                        sb.Append("at the door before moving off ").Append(Mean(mh[RH.Door + 3 + c], doorN)).Append(" (").Append(doorN)
                          .Append("), never moved off ").Append(never);
                    }
                }
            }
            // 12. hours left at arrival
            if (na > 0)
            {
                Group(sb).Append("hours left at arrival ");
                for (int c = 0; c < 3; c++)
                    sb.Append(c > 0 ? ", " : "").Append(s_ClassWords[c]).Append(' ').Append(PhaseMean(mi, mh, SkiDayTiming.Phase.HoursLeftAtArrival, c));
            }
            // 12b. what each ended claim taught the trip time, per class: arrivals and late arrivals (their hours), guests on the road longer
            // than expected (at least those hours), failed ones within the expected time, and no information (not on the road at the end).
            if (AnyIn(mi, RM.SpeedLearn, 3 * s_SpeedLearnWords.Length))
            {
                Group(sb).Append(Invariant($"lessons for the trip time (the fit check adds {tk.StayHours} h at the hill): "));
                bool firstClass = true;
                for (int c = 0; c < 3; c++)
                {
                    int b0 = RM.SpeedLearn + c * s_SpeedLearnWords.Length;
                    if (!AnyIn(mi, b0, s_SpeedLearnWords.Length))
                        continue;
                    sb.Append(firstClass ? "" : " | ").Append(s_ClassWords[c]);
                    for (int j = 0; j < s_SpeedLearnWords.Length; j++)
                        sb.Append(j > 0 ? ", " : " ").Append(s_SpeedLearnWords[j]).Append(' ').Append(mi[b0 + j]);
                    firstClass = false;
                }
            }
            // 13. stay with its histogram, then the time inside after the visit ended
            {
                bool any = false;
                for (int c = 0; c < 3; c++)
                {
                    int n = PhaseN(mi, SkiDayTiming.Phase.Stay, c);
                    if (n == 0)
                        continue;
                    if (!any)
                        Group(sb).Append("stay h ");
                    else
                        sb.Append(" | ");
                    any = true;
                    sb.Append(s_ClassWords[c]).Append(' ').Append(PhaseMean(mi, mh, SkiDayTiming.Phase.Stay, c)).Append(" (").Append(n).Append("):");
                    for (int b = 0; b < 6; b++)
                        sb.Append(b > 0 ? "," : "").Append(' ').Append(s_StayBinWords[b]).Append(' ').Append(mi[RM.StayBin + c * 6 + b]);
                }
                int exitN = 0;
                double exitH = 0.0;
                for (int c = 0; c < 3; c++)
                {
                    exitN += PhaseN(mi, SkiDayTiming.Phase.EndToExit, c);
                    exitH += mh[SkiDayTiming.Phase.EndToExit * 3 + c];
                }
                if (exitN > 0)
                    Group(sb).Append("then inside ").Append(Mean(exitH, exitN)).Append(" h (").Append(exitN).Append(" left the lodge)");
            }
            // 14. arrivals by 2-hour bin, and late arrivals after expiry in their own bins. Each part is under its own guard (a month
            //     with late arrivals and no on-time one still prints them)
            bool onTime = AnyIn(mi, RM.ArrivalClock, 12), lateBins = AnyIn(mi, RM.LateClock, 12);
            if (onTime || lateBins)
            {
                Group(sb).Append("arrivals by 2-hour bin from 00:00 (on time):");
                for (int b = 0; b < 12; b++)
                    sb.Append(' ').Append(mi[RM.ArrivalClock + b]);
                if (lateBins)
                {
                    sb.Append(" | late after expiry:");
                    for (int b = 0; b < 12; b++)
                        sb.Append(' ').Append(mi[RM.LateClock + b]);
                }
            }
            // 15. visits ended, with the mean stay per cause (Word guards a table shorter than EndCauseCount)
            if (AnyIn(mi, RM.EndCause, SkiDayTiming.EndCauseCount))
            {
                Group(sb).Append("visits ended (mean stay h): ");
                bool first = true;
                for (int e = 0; e < SkiDayTiming.EndCauseCount; e++)
                {
                    int n = mi[RM.EndCause + e];
                    if (n == 0)
                        continue;
                    sb.Append(first ? "" : ", ").Append(Word(s_EndCauseWords, (byte)e)).Append(' ').Append(n).Append(" (").Append(Mean(mh[RH.EndStay + e], n)).Append(')');
                    first = false;
                }
            }
            // 15b. why the Leisure went before the deadline (the first trace in CitizenBehaviorSystem's order at the visit end,
            // SkiDayTiming.RemoveWhyOf), for need met, removed by the game and removed (on arrival). Printed WHENEVER such a visit ended
            // ("none recorded" when the recorder did not fire). Mean stay per why = RH.RemoveStay / (residents + tourists of that why).
            int removedVisits = mi[RM.EndCause + (int)SkiDayTiming.EndCause.NeedFilled] + mi[RM.EndCause + (int)SkiDayTiming.EndCause.Removed] +
                                mi[RM.EndCause + (int)SkiDayTiming.EndCause.RemovedOnArrival];
            if (removedVisits > 0)
                RemoveWhyText(Group(sb), mi, mh);
            // 15c. CitizenBehaviorSystem's own clock tests at the visit end (work time: WorkerSystem / StudentSystem,
            // CitizenBehaviorSystem.cs:743, 1.6.2 :771, bedtime: IsSleepTime, 1.6.2 :1108), per end cause. They should read 0/0 under
            // "removed by the game" (the claim deadline is min(sleep or work, closing)).
            if (AnyIn(mi, RM.EndCause, SkiDayTiming.EndCauseCount))
            {
                Group(sb).Append("the game's clock checks at the visit end, work time / bedtime now: ");
                bool first = true;
                for (int e = 0; e < SkiDayTiming.EndCauseCount; e++)
                {
                    if (mi[RM.EndCause + e] == 0)
                        continue;
                    sb.Append(first ? "" : ", ").Append(Word(s_EndCauseWords, (byte)e)).Append(' ').Append(mi[RM.LiveEnd + e * 2]).Append('/')
                      .Append(mi[RM.LiveEnd + e * 2 + 1]);
                    first = false;
                }
                int notChecked = mi[RM.LiveUnknown];
                if (notChecked > 0)
                    sb.Append(" | not checked ").Append(notChecked);
            }
            // 16. pairs of visit end and exit
            if (AnyIn(mi, RM.Exit, SkiDayTiming.EndCauseCount * SkiDayTiming.ExitWayCount))
            {
                Group(sb).Append("then left the lodge: ");
                bool first = true;
                for (int e = 0; e < SkiDayTiming.EndCauseCount; e++)
                {
                    for (int x = 0; x < SkiDayTiming.ExitWayCount; x++)
                    {
                        int n = mi[RM.Exit + e * SkiDayTiming.ExitWayCount + x];
                        if (n == 0)
                            continue;
                        sb.Append(first ? "" : ", ").Append(Word(s_EndCauseWords, (byte)e)).Append(" → ").Append(s_ExitWords[x]).Append(' ').Append(n);
                        first = false;
                    }
                }
            }
            // 16b. the first hour after leaving the lodge
            FollowText(sb, mi, mh);
            // 16c. where the no-trip-purpose exits stood (non-zero places)
            if (AnyIn(mi, RM.NoPurposeAt, SkiDayTiming.NoPurposeAtCount))
            {
                Group(sb).Append("no trip purpose exits by place (\"placed\" = the game's teleport mark): ");
                bool first = true;
                for (int p = 0; p < SkiDayTiming.NoPurposeAtCount; p++)
                {
                    int n = mi[RM.NoPurposeAt + p];
                    if (n == 0)
                        continue;
                    sb.Append(first ? "" : ", ").Append(Word(s_NoPurposeAtWords, (byte)p)).Append(' ').Append(n);
                    first = false;
                }
            }
            trips = sb.ToString();
            sb.Clear();

            // 17. modes seen at arrival, transit legs, modes of departed failures, never left
            {
                bool any = false;
                for (int c = 0; c < 3; c++)
                {
                    if (!AnyIn(mi, RM.ModeArrived + c * SkiDayRules.ArrivalModes, SkiDayRules.ArrivalModes))
                        continue;
                    if (!any)
                        Group(sb).Append("modes seen at arrival: ");
                    else
                        sb.Append(" | ");
                    any = true;
                    sb.Append(s_ClassWords[c]).Append(' ').Append(ModesText(mi, RM.ModeArrived + c * SkiDayRules.ArrivalModes));
                }
                if (AnyIn(mi, RM.TransitKind, SkiDayRules.KindBits))
                {
                    Group(sb).Append("public transport legs");
                    bool first = true;
                    for (int b = 0; b < SkiDayRules.KindBits; b++)
                    {
                        int n = mi[RM.TransitKind + b];
                        if (n == 0)
                            continue;
                        sb.Append(first ? " " : ", ").Append(s_TransitKindWords[b]).Append(' ').Append(n);
                        first = false;
                    }
                }
                for (int c = 0; c < 3; c++)
                {
                    bool left = AnyIn(mi, RM.ModeFailed + c * SkiDayRules.ArrivalModes, SkiDayRules.ArrivalModes);
                    int never = mi[RM.NeverLeftFailed + c];
                    if (!left && never == 0)
                        continue;
                    Group(sb).Append("failed ").Append(s_ClassWords[c]).Append(" ski days");
                    if (left)
                        sb.Append(" that left home: ").Append(ModesText(mi, RM.ModeFailed + c * SkiDayRules.ArrivalModes)).Append(" |");
                    else
                        sb.Append(':');
                    sb.Append(" never left home ").Append(never);
                }
            }
            // 18. guest-scan timing at the visit end (booked in the month the visit ended)
            if (AnyIn(mi, RM.Scan, 2 * SkiDayTiming.ScanVerdictCount))
            {
                Group(sb).Append("guest-scan timing at visit end (residents / tourists): ");
                string[] verdicts = { "seen", "missed", "unsure" };
                for (int v = 0; v < SkiDayTiming.ScanVerdictCount; v++)
                    sb.Append(v > 0 ? ", " : "").Append(verdicts[v]).Append(' ').Append(mi[RM.Scan + v]).Append('/')
                      .Append(mi[RM.Scan + SkiDayTiming.ScanVerdictCount + v]);
            }
            // 19. powder mark passes
            if (m.PowderKnownPasses > 0)
                Group(sb).Append(Invariant($"powder mark on in {m.PowderMarkPasses} of {m.PowderKnownPasses} passes ") +
                                 Invariant($"({SkiDayTiming.HoursFor((uint)((long)m.PowderMarkPasses * passInterval)):F1} h)"));
            modes = sb.ToString();
        }

        private static readonly string[] s_MeasurePartWords = { "failures", "trips and stays", "modes, scan, powder" };

        /// <summary>MeasureBody's three parts, or null when all three are empty ("nothing measured"). At a roll, a jump, a load and a DUMP only.</summary>
        private static string[] MeasureParts(AreaMemory mem, in SkiDayMonth m, int[] mi, double[] mh, int[] ci, int passInterval,
                                             in SkiDayRules.TripKnobs tk)
        {
            MeasureBody(mem, m, mi, mh, ci, passInterval, tk, out string failures, out string trips, out string modes);
            return failures.Length + trips.Length + modes.Length == 0 ? null : new[] { failures, trips, modes };
        }

        /// <summary>Group 15b: residents / tourists per why (RM.RemoveWhy), the mean stay per why (RH.RemoveStay) and the stays under
        /// SkiDayTiming.FastStayHours (RM.RemoveFast), in s_RemoveWhyOrder ("unknown" last). "none recorded" when no why was booked. The
        /// caller opened the group.</summary>
        private static void RemoveWhyText(StringBuilder sb, int[] mi, double[] mh)
        {
            int whys = SkiDayTiming.RemoveWhyCount;
            if (!AnyIn(mi, RM.RemoveWhy, 2 * whys))
            {
                sb.Append("why the Leisure went before the deadline: none recorded");
                return;
            }
            sb.Append(Invariant($"why the Leisure went before the deadline (residents/tourists; need met = counter at least {SkiDayTiming.NeedFilledCounter}): "));
            bool first = true;
            for (int j = 0; j < s_RemoveWhyOrder.Length; j++)
            {
                int y = s_RemoveWhyOrder[j];
                int r = mi[RM.RemoveWhy + y], t = mi[RM.RemoveWhy + whys + y];
                if (r + t == 0)
                    continue;
                sb.Append(first ? "" : ", ").Append(Word(s_RemoveWhyWords, (byte)y)).Append(' ').Append(r).Append('/').Append(t);
                first = false;
            }
            sb.Append(" | mean stay h: ");
            first = true;
            for (int j = 0; j < s_RemoveWhyOrder.Length; j++)
            {
                int y = s_RemoveWhyOrder[j];
                int n = mi[RM.RemoveWhy + y] + mi[RM.RemoveWhy + whys + y];
                if (n == 0)
                    continue;
                sb.Append(first ? "" : ", ").Append(Word(s_RemoveWhyWords, (byte)y)).Append(' ').Append(Mean(mh[RH.RemoveStay + y], n));
                first = false;
            }
            if (!AnyIn(mi, RM.RemoveFast, 2 * whys))
                return;
            sb.Append(Invariant($" | under {SkiDayTiming.FastStayHours} h: "));
            first = true;
            for (int j = 0; j < s_RemoveWhyOrder.Length; j++)
            {
                int y = s_RemoveWhyOrder[j];
                int r = mi[RM.RemoveFast + y], t = mi[RM.RemoveFast + whys + y];
                if (r + t == 0)
                    continue;
                sb.Append(first ? "" : ", ").Append(Word(s_RemoveWhyWords, (byte)y)).Append(' ').Append(r).Append('/').Append(t);
                first = false;
            }
        }

        /// <summary>Group 16b: what became of the guests followed after leaving for home / with no trip purpose / moving away, per kind
        /// ("a / b / c"), booked in the month the follow ended. The parts close: home (not placed) + placed home + map exit + another
        /// building + back in the lodge + deleted + still out. Left out when no follow ended and none was skipped at the cap.</summary>
        private static void FollowText(StringBuilder sb, int[] mi, double[] mh)
        {
            const int kinds = SkiDayTiming.FollowExitKinds;
            if (!AnyIn(mi, RM.FollowResult, kinds * SkiDayTiming.FollowResultCount * 2) && mi[RM.FollowSkipped] == 0)
                return;
            int home = (int)SkiDayTiming.FollowResult.Home, exit = (int)SkiDayTiming.FollowResult.MapExit,
                other = (int)SkiDayTiming.FollowResult.OtherBuilding, lodge = (int)SkiDayTiming.FollowResult.BackInLodge,
                deleted = (int)SkiDayTiming.FollowResult.Deleted, still = (int)SkiDayTiming.FollowResult.StillOut;
            string watch = Invariant($"{SkiDayTiming.HoursFor(SkiDayTiming.FollowWatchFrames):F0}");
            Group(sb).Append("after leaving the lodge (followed up to ").Append(watch).Append(" h; going home / no trip purpose / moving away): followed ");
            for (int k = 0; k < kinds; k++)
            {
                int f = 0;
                for (int r = 0; r < SkiDayTiming.FollowResultCount; r++)
                    f += FollowAt(mi, k, r, false) + FollowAt(mi, k, r, true);
                sb.Append(k > 0 ? " / " : "").Append(f);
            }
            sb.Append("; home ");
            for (int k = 0; k < kinds; k++)
                sb.Append(k > 0 ? " / " : "").Append(FollowAt(mi, k, home, false));
            sb.Append(" in mean ").Append(Mean(mh[RH.FollowHomeH], mi[RM.FollowHomeN])).Append(" h (");
            int[] modeOrder = { (int)SkiDayRules.ArrivalMode.Transit, (int)SkiDayRules.ArrivalMode.Foot, (int)SkiDayRules.ArrivalMode.Car,
                                (int)SkiDayRules.ArrivalMode.Taxi, (int)SkiDayRules.ArrivalMode.Bike };
            for (int j = 0; j < modeOrder.Length; j++)
                sb.Append(j > 0 ? ", " : "").Append(s_ModeWords[modeOrder[j]]).Append(' ').Append(mi[RM.FollowHomeMode + modeOrder[j]]);
            sb.Append("); placed home ");
            for (int k = 0; k < kinds; k++)
                sb.Append(k > 0 ? " / " : "").Append(FollowAt(mi, k, home, true));
            sb.Append(" (at once ");
            for (int k = 0; k < kinds; k++)
                sb.Append(k > 0 ? " / " : "").Append(AtOnceAt(mi, k, home));
            sb.Append("); at the map exit ");
            for (int k = 0; k < kinds; k++)
                sb.Append(k > 0 ? " / " : "").Append(FollowAt(mi, k, exit, false) + FollowAt(mi, k, exit, true));
            sb.Append(" (placed ");
            for (int k = 0; k < kinds; k++)
                sb.Append(k > 0 ? " / " : "").Append(FollowAt(mi, k, exit, true));
            sb.Append(", at once ");
            for (int k = 0; k < kinds; k++)
                sb.Append(k > 0 ? " / " : "").Append(AtOnceAt(mi, k, exit));
            sb.Append("); another building ");
            for (int k = 0; k < kinds; k++)
                sb.Append(k > 0 ? " / " : "").Append(FollowAt(mi, k, other, false) + FollowAt(mi, k, other, true));
            sb.Append(" (placed ");
            for (int k = 0; k < kinds; k++)
                sb.Append(k > 0 ? " / " : "").Append(FollowAt(mi, k, other, true));
            sb.Append("); back in the lodge ");
            for (int k = 0; k < kinds; k++)
                sb.Append(k > 0 ? " / " : "").Append(FollowAt(mi, k, lodge, false) + FollowAt(mi, k, lodge, true));
            sb.Append("; deleted ");
            for (int k = 0; k < kinds; k++)
                sb.Append(k > 0 ? " / " : "").Append(FollowAt(mi, k, deleted, false) + FollowAt(mi, k, deleted, true));
            sb.Append("; still out after ").Append(watch).Append(" h ");
            for (int k = 0; k < kinds; k++)
                sb.Append(k > 0 ? " / " : "").Append(FollowAt(mi, k, still, false) + FollowAt(mi, k, still, true));
            sb.Append(" (riding ").Append(mi[RM.FollowStillOut + (int)SkiDayTiming.StillOut.Riding])
              .Append(", waiting at a stop ").Append(mi[RM.FollowStillOut + (int)SkiDayTiming.StillOut.Waiting])
              .Append(", failed path ").Append(mi[RM.FollowStillOut + (int)SkiDayTiming.StillOut.FailedPath])
              .Append(", on foot ").Append(mi[RM.FollowStillOut + (int)SkiDayTiming.StillOut.OnFoot])
              .Append(", no walker ").Append(mi[RM.FollowStillOut + (int)SkiDayTiming.StillOut.NoWalker]).Append(')');
            sb.Append("; waited at a stop ").Append(mi[RM.FollowWaitN]).Append(" (mean ").Append(Mean(mh[RH.FollowWaitH], mi[RM.FollowWaitN]))
              .Append(Invariant($" h), within {SkiDayTiming.NearLodgeM:F0} m of the lodge ")).Append(mi[RM.FollowWaitNearN]).Append(" (mean ")
              .Append(Mean(mh[RH.FollowWaitNearH], mi[RM.FollowWaitNearN])).Append(" h)");
            sb.Append("; failed path seen ").Append(mi[RM.FollowFailSeen]);
            sb.Append(Invariant($"; not followed (cap {Tuning.FollowCap}) ")).Append(mi[RM.FollowSkipped]);
        }

        /// <summary>RM.FollowResult at (exit kind, result, placed). 0 outside the slots (SkiDayTiming.FollowSlot −1).</summary>
        private static int FollowAt(int[] mi, int kind, int result, bool placed)
        {
            int slot = SkiDayTiming.FollowSlot(kind, result, placed);
            return slot >= 0 ? mi[RM.FollowResult + slot] : 0;
        }

        /// <summary>RM.FollowAtOnce at (exit kind, result): placed at the first sample (Home, MapExit, OtherBuilding).</summary>
        private static int AtOnceAt(int[] mi, int kind, int result)
        {
            int slot = SkiDayTiming.AtOnceSlot(kind, result);
            return slot >= 0 ? mi[RM.FollowAtOnce + slot] : 0;
        }

        private static StringBuilder Group(StringBuilder sb)
        {
            return sb.Length > 0 ? sb.Append("; ") : sb;
        }

        /// <summary>"a/b/c/d/e" over the five distance bands of classes <paramref name="fromCls"/>..<paramref name="toCls"/>
        /// (block = cls × 5 + band).</summary>
        private static string Bands(int[] a, int block, int fromCls, int toCls, out int total)
        {
            total = 0;
            var s = new StringBuilder(24);
            for (int band = 0; band < SkiDayRules.DistanceBands; band++)
            {
                int n = 0;
                for (int c = fromCls; c <= toCls; c++)
                    n += a[block + c * SkiDayRules.DistanceBands + band];
                total += n;
                s.Append(band > 0 ? "/" : "").Append(n);
            }
            return s.ToString();
        }

        /// <summary>RM.Fail at (outcome, place, class, kind).</summary>
        private static int FailAt(int[] mi, int o, int place, int cls, int kind)
        {
            return mi[RM.Fail + ((o * SkiDayTiming.PlaceCount + place) * 3 + cls) * 2 + kind];
        }

        private static bool AnyIn(int[] a, int start, int count)
        {
            for (int i = 0; i < count; i++)
            {
                if (a[start + i] != 0)
                    return true;
            }
            return false;
        }

        private static int PhaseN(int[] mi, int phase, int cls) => mi[RM.PhaseN + phase * 3 + cls];

        private static string PhaseMean(int[] mi, double[] mh, int phase, int cls) => Mean(mh[phase * 3 + cls], PhaseN(mi, phase, cls));

        /// <summary>The non-zero modes of a 5-mode block, "by car 28, public transport 2, on foot 4" (car first, foot last).</summary>
        private static string ModesText(int[] a, int block)
        {
            var s = new StringBuilder(48);
            int[] order = { (int)SkiDayRules.ArrivalMode.Car, (int)SkiDayRules.ArrivalMode.Transit, (int)SkiDayRules.ArrivalMode.Taxi,
                            (int)SkiDayRules.ArrivalMode.Bike, (int)SkiDayRules.ArrivalMode.Foot };
            for (int i = 0; i < order.Length; i++)
            {
                int n = a[block + order[i]];
                if (n == 0)
                    continue;
                s.Append(s.Length > 0 ? ", " : "").Append(s_ModeWords[order[i]]).Append(' ').Append(n);
            }
            return s.Length > 0 ? s.ToString() : "none";
        }

        /// <summary>Group 7: the five markers of one class (zeros included) when any is set. Returns whether it wrote.</summary>
        private static bool MarkersText(StringBuilder sb, int[] mi, int block, int cls, string prefix, bool sameGroup)
        {
            if (!AnyMarker(mi, block, cls))
                return false;
            (sameGroup ? sb.Append(" | ") : Group(sb)).Append(prefix).Append(s_ClassWords[cls]).Append(" ski days: ");
            for (int k = 0; k < SkiDayTiming.MarkerCount; k++)
                sb.Append(k > 0 ? ", " : "").Append(s_MarkerWords[k]).Append(' ').Append(mi[block + k * 3 + cls]);
            return true;
        }

        private static bool AnyMarker(int[] mi, int block, int cls)
        {
            for (int k = 0; k < SkiDayTiming.MarkerCount; k++)
            {
                if (mi[block + k * 3 + cls] != 0)
                    return true;
            }
            return false;
        }

        /// <summary>DUMP: this month's failures by class, outcome and place, resident / tourist, zeros included.</summary>
        private static string FailPlacesText(int[] mi)
        {
            var sb = new StringBuilder(1024);
            for (int c = 0; c < 3; c++)
            {
                for (int o = 0; o < 3; o++)
                {
                    sb.Append(sb.Length > 0 ? "; " : "").Append(s_ClassWords[c]).Append(' ').Append(s_OutcomeWords[o]).Append(':');
                    for (int p = 0; p < SkiDayTiming.PlaceCount; p++)
                        sb.Append(p > 0 ? "," : "").Append(' ').Append(s_PlaceWords[p]).Append(' ').Append(FailAt(mi, o, p, c, 0)).Append('/')
                          .Append(FailAt(mi, o, p, c, 1));
                }
            }
            return sb.ToString();
        }

        private static double Conf(AreaMemory mem, SkiDayRules.TravelClass c)
        {
            return SkiDayRules.Confidence(c, mem.Tracks[(int)c]);
        }

        private string CensusText()
        {
            if (!SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn)
                return "tourists: census off (Measurement diagnostics), no exit or follow watch";
            if (!m_CensusKnown)
                return "tourists (no census yet)";
            int[] k = m_CensusLast;
            return Invariant($"tourists (census {CensusAgeH():F1} h old): {k[Census.Parties]} parties, {k[Census.People]} people, ") +
                   Invariant($"{k[Census.AtEdge]} at a map-edge connection, {k[Census.Hotel]} with a hotel, {k[Census.OtherLodging]} other lodging, ") +
                   Invariant($"{k[Census.NoHotel]} no hotel, {k[Census.OutingUsed]} on an outing (AttendingEvent), {k[Census.WithCar]} with a car");
        }

        private double CensusAgeH()
        {
            return SkiDayTiming.HoursFor(m_Simulation.frameIndex - m_CensusAppliedFrame);
        }


        /// <summary>Main thread, after Complete: copies the census, the occupants (by lodge) and the outings on the way (by sign, aged from
        /// m_TravelingSince: the first census that saw the meeting Traveling). Absent meetings are pruned.</summary>
        private void ApplyCensus()
        {
            m_CensusInFlight = false;
            for (int i = 0; i < Census.Count && i < m_Census.Length; i++)
                m_CensusLast[i] = m_Census[i];
            m_CensusKnown = true;
            m_CensusAppliedFrame = m_CensusFrame;

            m_OccupantsByLodge.Clear();
            int lodges = Math.Min(m_Lodges.Length, m_Occupants.Length / Occupant.Kinds);
            for (int li = 0; li < lodges; li++)
            {
                int b = li * Occupant.Kinds;
                m_OccupantsByLodge[m_Lodges[li].Lodge] = new Occupants
                {
                    Workers = m_Occupants[b + Occupant.Worker],
                    Residents = m_Occupants[b + Occupant.ResidentOnLeisure],
                    Tourists = m_Occupants[b + Occupant.TouristOnLeisure],
                    OutingMembers = m_Occupants[b + Occupant.OutingMember],
                    Other = m_Occupants[b + Occupant.Other],
                };
            }

            foreach (AreaMemory mem in m_State.Values)
            {
                mem.OutingsOnTheWay = 0;
                mem.OldestOutingH = 0.0;
            }
            m_SeenMeetings.Clear();
            for (int i = 0; i < m_Traveling.Length; i++)
            {
                TravelingOuting t = m_Traveling[i];
                m_SeenMeetings.Add(t.Meeting);
                if (!m_TravelingSince.TryGetValue(t.Meeting, out uint first))
                {
                    first = m_CensusFrame;
                    m_TravelingSince[t.Meeting] = first;
                }
                Entity sign = SignOfTarget(t.Target);
                if (sign == Entity.Null || !m_State.TryGetValue(sign, out AreaMemory mem))
                    continue;
                mem.OutingsOnTheWay++;
                double h = SkiDayTiming.HoursFor(m_CensusFrame - first);
                if (h > mem.OldestOutingH)
                    mem.OldestOutingH = h;
            }
            m_PruneScratch.Clear();
            foreach (Entity meeting in m_TravelingSince.Keys)
            {
                if (!m_SeenMeetings.Contains(meeting))
                    m_PruneScratch.Add(meeting);
            }
            for (int i = 0; i < m_PruneScratch.Count; i++)
                m_TravelingSince.Remove(m_PruneScratch[i]);
        }

        private Entity SignOfTarget(Entity target)
        {
            if (m_AreaOfSign.TryGetValue(target, out int a) && a >= 0 && a < m_Areas.Length)
                return m_Areas[a].Sign;
            if (m_LodgeIndex.TryGetValue(target, out int li) && li >= 0 && li < m_Lodges.Length)
            {
                int area = m_Lodges[li].Area;
                if (area >= 0 && area < m_Areas.Length)
                    return m_Areas[area].Sign;
            }
            return Entity.Null;
        }


        /// <summary>Main thread, after Complete: the walker scan into managed copies, per lodge (m_NearByLodge, rebuilt: a lodge added
        /// since reads "no scan yet"), folded into this game hour's accumulators.</summary>
        private void ApplyNear()
        {
            m_NearInFlight = false;
            m_NearKnown = true;
            m_NearHourScans++;
            int scanned = m_NearTotals.Length > 0 ? m_NearTotals[0] : 0;
            m_NearByLodge.Clear();
            int n = Math.Min(m_Lodges.Length, m_NearOut.Length);
            for (int li = 0; li < n; li++)
            {
                Entity lodge = m_Lodges[li].Lodge;
                NearOut o = m_NearOut[li];
                m_NearByLodge[lodge] = new NearCopy { Out = o, Frame = m_NearFrame, Minute = m_NearMinute, Scanned = scanned };
                m_NearHour.TryGetValue(lodge, out NearHour h);
                h.Scans++;
                h.Last = o;
                if (h.Scans == 1 || o.Walkers > h.MostWalkers)
                {
                    h.MostWalkers = o.Walkers;
                    h.MostMinute = m_NearMinute;
                    h.MostWaiting = o.Waiting;
                }
                m_NearHour[lodge] = h;
            }
        }

        /// <summary>On an hour step of 1 (m_HourStep, ClimateTick), per ski area with a lodge, the system writes one `[near]` line when a
        /// ski-day guest was on site or followed during the hour. Otherwise it writes one pause line when the hour before printed. Then the
        /// hour's accumulators reset. Any other step (a load's first pass, a time jump) resets without a line.</summary>
        private void NearHourTick()
        {
            int step = m_HourStep;
            if (step == 0)
                return;
            if (step == 1 && SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn) // no scan runs without the option, so no [near] line either
            {
                const int minutesPerHour = 60;
                string label = ClockText(SkiDayTiming.MinuteOfDay(m_Time.normalizedTime) / minutesPerHour * minutesPerHour);
                for (int a = 0; a < m_Areas.Length; a++)
                {
                    AreaJob aj = m_Areas[a];
                    if (aj.LodgeCount <= 0 || !m_State.TryGetValue(aj.Sign, out AreaMemory mem))
                        continue;
                    if (mem.GuestsThisHour)
                    {
                        Mod.Log.Info(NearHourLine(aj, label));
                        mem.NearPrinted = true;
                    }
                    else if (mem.NearPrinted)
                    {
                        Mod.Log.Info($"SkiDays [near] ski area {SkiLog.Ent(aj.Sign)}{NameSuffix(aj.Sign)}: no ski-day guest on site or followed in the hour to " +
                                     $"{label}; hourly walker lines pause until there is one (the Dump still shows the last scan)");
                        mem.NearPrinted = false;
                    }
                }
            }
            m_NearHour.Clear();
            m_NearHourScans = 0;
            foreach (AreaMemory mem in m_State.Values)
                mem.GuestsThisHour = false;
        }

        /// <summary>The hourly `[near]` line of one ski area: per lodge the hour's last scan, its most walkers with the
        /// minute and waiting count, the wait so far and the game's waiting count at the line stops within reach.</summary>
        private string NearHourLine(in AreaJob aj, string label)
        {
            var sb = new StringBuilder(320);
            sb.Append("SkiDays [near] hour to ").Append(label).Append(", ski area ").Append(SkiLog.Ent(aj.Sign)).Append(NameSuffix(aj.Sign)).Append(" (")
              .Append(m_NearHourScans).Append(Invariant($" scans of walkers within {SkiDayTiming.NearLodgeM:F0} m of each lodge): "));
            int end = Math.Min(aj.LodgeStart + aj.LodgeCount, m_Lodges.Length);
            bool first = true;
            int empty = 0, unscanned = 0;   // folded: lodges with no walker all hour and none at a stop; lodges with no scan this hour
            for (int li = Math.Max(0, aj.LodgeStart); li < end; li++)
            {
                Entity lodge = m_Lodges[li].Lodge;
                if (!m_NearHour.TryGetValue(lodge, out NearHour h) || h.Scans == 0)
                {
                    unscanned++;
                    continue;
                }
                NearOut o = h.Last;
                if (o.HasPosition != 0 && o.Walkers == 0 && h.MostWalkers == 0 && o.StopCount == 0)
                {
                    empty++;
                    continue;
                }
                sb.Append(first ? "" : " | ").Append("lodge ").Append(SkiLog.Ent(lodge));
                first = false;
                if (o.HasPosition == 0)
                {
                    sb.Append(": the lodge has no position");
                    continue;
                }
                sb.Append(" last ").Append(o.Walkers).Append(" (waiting for transport ").Append(o.Waiting).Append(", failed path ").Append(o.FailedPath)
                  .Append(", hanging around ").Append(o.Hangaround).Append(", walking ").Append(WalkingOf(o)).Append("; not drawn ").Append(o.NotDrawn)
                  .Append("; ski-day guests ").Append(o.Ours).Append(", waiting ").Append(o.OursWaiting).Append("), most ").Append(h.MostWalkers)
                  .Append(" at ").Append(ClockText(h.MostMinute)).Append(" (waiting ").Append(h.MostWaiting).Append("); ").Append(WaitText(o, false))
                  .Append("; the game's waiting count ").Append(o.StopCount).Append(" at ").Append(o.StopPoints).Append(" line stop point(s), nearest ")
                  .Append(NearestStopText(o.NearestStopM));
            }
            if (empty > 0)
                sb.Append(first ? "" : " | ").Append(empty).Append(" lodge(s) with no walkers");
            if (unscanned > 0)
                sb.Append(first && empty == 0 ? "" : " | ").Append(unscanned).Append(" lodge(s) with no scan this hour");
            return sb.ToString();
        }

        /// <summary>Walkers of none of the other kinds (SkiDayTiming.WalkerKindOf gives each walker exactly one).</summary>
        private static int WalkingOf(in NearOut o) => Math.Max(0, o.Walkers - o.Waiting - o.FailedPath - o.Hangaround);

        /// <summary>"wait so far mean m h, longest x h" from the game's Resident.m_Timer of the walkers waiting for transport
        /// (SkiDayTiming.WaitHoursOfTimer: a mean. The timer steps by a random 1-2). "wait so far -" when none waits.</summary>
        private static string WaitText(in NearOut o, bool dump)
        {
            if (o.WaitN <= 0)
                return "wait so far -";
            double mean = SkiDayTiming.WaitHoursOfTimer(1) * ((double)o.WaitTimerSum / o.WaitN);
            return Invariant($"wait so far mean {mean:F1} h, longest {SkiDayTiming.WaitHoursOfTimer(o.WaitTimerMax):F1} h") + (dump ? " (game timer)" : "");
        }

        /// <summary>"38 m", or "none" without a line stop point (+∞).</summary>
        private static string NearestStopText(float metres)
        {
            return float.IsNaN(metres) || float.IsInfinity(metres) ? "none" : metres.ToString("F0", CultureInfo.InvariantCulture) + " m";
        }


        /// <summary>One ClimateSystem.SampleClimate per game hour (24 after a load, a jump or a climate change). The sample is the climate
        /// prefab curves with overrides applied (ClimateSystem.cs:97-107, :625-654). Live weather is the same curve (:465-472), so sampling
        /// past hours is exact. Newest hour at index 0.</summary>
        private void ClimateTick()
        {
            int days = m_Time.daysPerYear;
            float aligned = RunSnowRules.HourAlignedDate((float)m_Climate.currentDate, days, out int hourKey);
            int step = SkiDayTiming.HourStep(m_HourKey, hourKey, days);
            m_HourStep = step; // stored before the no-climate return below, so NearHourTick never stops silently
            if (step != 0)
            {
                m_HourKey = hourKey;
                m_CensusDue = true;   // hourly census
                m_NearDue = true; // and a walker scan on the hour
            }
            if (m_Climate.currentClimate == Entity.Null)
            {
                m_RingValid = false;   // SampleClimate returns default without a climate (:653)
                return;
            }
            if (step == 0 && m_RingValid)
                return;
            m_BaseHeight = m_SnowLine.GetBaseHeight();
            m_Lapse = m_SnowLine.GetLapsePerM();
            m_Freezing = m_SnowLine.GetFreezingTemperature();
            if (step == 1 && m_RingValid)
            {
                for (int k = SkiDayRules.SnowHourSamples - 1; k > 0; k--)
                {
                    m_Precip[k] = m_Precip[k - 1];
                    m_Ambient[k] = m_Ambient[k - 1];
                }
                Sample(aligned, 0, days);
            }
            else
            {
                for (int k = 0; k < SkiDayRules.SnowHourSamples; k++)
                    Sample(aligned, k, days);
            }
            m_RingValid = true;
        }

        private void Sample(float aligned, int k, int days)
        {
            ClimateSystem.ClimateSample s = m_Climate.SampleClimate(SkiDayRules.SnowHourSampleDate(aligned, k, days));
            m_Precip[k] = s.precipitation;
            m_Ambient[k] = s.temperature;
        }

        /// <summary>The fresh snow at <paramref name="topM"/> over the ring (the sum of FreshOfHour, precipitation-hours). NaN when
        /// unknown.</summary>
        private double FreshAt(float topM)
        {
            if (!m_RingValid)
                return double.NaN;
            double fresh = 0.0;
            for (int k = 0; k < SkiDayRules.SnowHourSamples; k++)
                fresh += SkiDayRules.FreshOfHour(m_Precip[k],
                    SkiDayRules.IsSnowHour(m_Precip[k], m_Ambient[k], topM, m_BaseHeight, m_Lapse, m_Freezing));
            return fresh;
        }

        /// <summary>Snow-hours at <paramref name="topM"/> over the ring. −1 when unknown.</summary>
        private int SnowHoursAt(float topM)
        {
            if (!m_RingValid)
                return -1;
            int n = 0;
            for (int k = 0; k < SkiDayRules.SnowHourSamples; k++)
            {
                if (SkiDayRules.IsSnowHour(m_Precip[k], m_Ambient[k], topM, m_BaseHeight, m_Lapse, m_Freezing))
                    n++;
            }
            return n;
        }


        /// <summary>The weather is a pure function of the date plus any developer override (1.6.2 ClimateSystem.cs :607-654). It repeats
        /// every game year, so the system counts the whole year's "Powder day" hours once. This takes 24 × days SampleClimate calls (288 at
        /// 12 days). The system refills them only when the climate entity, daysPerYear or the game year changed. Each call reads the prefab
        /// on the main thread, which applies the overrides exactly as the live ring does. Then, per ski area whose top is known and whose
        /// table is stale (any refill makes every table stale), it computes the snow hours at its top and MarkHoursPerMonth. It also writes
        /// one `[powder]` line saying why ("at load", "after the year roll", "after a climate change", "first time this load"). The top can
        /// move when runs open or close. The table is not recomputed for that (it would log at every opening). The method needs the climate
        /// ring's base height, lapse and freezing point, so it runs only after the ring is valid.</summary>
        private void PowderYearTick()
        {
            if (m_Climate.currentClimate == Entity.Null || !m_RingValid)
                return;
            int days = Math.Max(1, m_Time.daysPerYear);
            int year = m_Time.year;
            int hours = 24 * days;
            if (m_YearPrecip == null || m_YearPrecip.Length != hours)
            {
                m_YearPrecip = new float[hours];   // only when daysPerYear changes: never per pass
                m_YearAmbient = new float[hours];
                m_YearCloud = new float[hours];
                m_YearSnow = new bool[hours];
                m_YearFresh = new float[hours];
                m_YearValid = false;
            }
            bool refilled = false;
            if (!m_YearValid || m_YearClimate != m_Climate.currentClimate || m_YearDays != days || m_YearYear != year)
            {
                // Why: the first refill of this load is "at load". A later refill is a new game year, or else a new climate entity or day
                // count (the developer menu). Every refill makes every area's table stale.
                m_YearWhy = m_YearGeneration == 0 ? "at load"
                    : m_YearYear != year ? "after the year roll"
                    : m_YearClimate != m_Climate.currentClimate ? "after a climate change" : "after the days per year changed";
                long t0 = Stopwatch.GetTimestamp();
                for (int h = 0; h < hours; h++)
                {
                    ClimateSystem.ClimateSample s = m_Climate.SampleClimate(SkiDayRules.HourDate(h, days));
                    m_YearPrecip[h] = s.precipitation;
                    m_YearAmbient[h] = s.temperature;
                    m_YearCloud[h] = s.cloudiness;
                }
                m_YearSampleMs = SkiFrameCost.Ms(t0);
                m_YearValid = true;
                m_YearClimate = m_Climate.currentClimate;
                m_YearDays = days;
                m_YearYear = year;
                m_YearGeneration++;
                refilled = true;
            }
            for (int a = 0; a < m_Areas.Length && a < m_AreaInfo.Count; a++)
            {
                AreaInfo info = m_AreaInfo[a];
                Entity sign = m_Areas[a].Sign;
                if (!info.TopKnown || !m_State.TryGetValue(sign, out AreaMemory mem) || mem.PowderYearGeneration == m_YearGeneration)
                    continue;
                float top = (float)info.TopM;
                for (int h = 0; h < hours; h++)
                {
                    m_YearSnow[h] = SkiDayRules.IsSnowHour(m_YearPrecip[h], m_YearAmbient[h], top, m_BaseHeight, m_Lapse, m_Freezing);
                    m_YearFresh[h] = SkiDayRules.FreshOfHour(m_YearPrecip[h], m_YearSnow[h]);
                }
                SkiDayTiming.MarkHoursPerMonth(m_YearSnow, m_YearFresh, days, m_YearMarks, m_YearSnowHours);
                Array.Copy(m_YearMarks, mem.PowderYearMarks, 12);
                Array.Copy(m_YearSnowHours, mem.PowderYearSnow, 12);
                mem.PowderYearTopM = top;
                // Not refilled this pass: the area joined, or its top became known, after the year was sampled.
                mem.PowderYearWhen = refilled ? m_YearWhy : mem.PowderYearLogged == int.MinValue ? "first time this load" : m_YearWhy + ", computed late";
                mem.PowderYearLogged = year;
                mem.PowderYearGeneration = m_YearGeneration;
                int markSum = 0, snowSum = 0;
                for (int i = 0; i < 12; i++)
                {
                    markSum += m_YearMarks[i];
                    snowSum += m_YearSnowHours[i];
                }
                string sampled = refilled ? Invariant($"sampled in {m_YearSampleMs:F2} ms") : "year sampled earlier";
                Mod.Log.Info(Invariant($"SkiDays [powder] year {year} ski area {SkiLog.Ent(sign)}") + NameSuffix(sign) +
                             Invariant($" (top {top:F0} m, {mem.PowderYearWhen}; {sampled}): the weather repeats every game year; ") +
                             Invariant($"\"Powder day\" hours per month (of {hours / 12}): ") + MonthList(m_YearMarks) + "; snow-hours per month: " +
                             MonthList(m_YearSnowHours) + Invariant($"; year {markSum} \"Powder day\" hours, {snowSum} snow-hours"));
            }
        }

        /// <summary>The year's hourly climate table for SkiHazardSystem (no second sampling): precipitation and sea-level air per
        /// hour of the year (index = RunSnowRules.HourAlignedDate's hour key), the hour now, and the snow line's base height, lapse and
        /// freezing point. The arrays are this system's own: read them, never write or keep them past the call. False until the year is
        /// sampled and the ring is valid (no climate, or before the first pass). It does not wait for the attraction model: SkiHazardSystem
        /// checks that itself (HazardRules.ReadyToPass).</summary>
        internal bool TryHazardClimate(out float[] precip, out float[] ambient, out int hourNow, out float baseHeightM, out float lapsePerM,
                                       out float freezingC)
        {
            precip = m_YearPrecip;
            ambient = m_YearAmbient;
            hourNow = m_HourKey;
            baseHeightM = m_BaseHeight;
            lapsePerM = m_Lapse;
            freezingC = m_Freezing;
            return m_YearValid && m_RingValid && precip != null && ambient != null && hourNow >= 0 && hourNow < precip.Length;
        }

        /// <summary>The year table's cloudiness per hour (the storm holds read it with the precipitation of TryHazardClimate:
        /// same index, same refill). Fog is not read. The array is this system's own: read, never write or keep past the call.</summary>
        internal bool TryStormClimate(out float[] cloud)
        {
            cloud = m_YearCloud;
            return m_YearValid && cloud != null && m_YearPrecip != null && cloud.Length == m_YearPrecip.Length;
        }

        /// <summary>The LIVE precipitation of this hour (the climate ring's newest sample, overrides included), NaN until the
        /// ring is valid. A storm hold needs it with the year table's plan, so a weather pinned after the table was sampled cannot hold
        /// lifts all year.</summary>
        internal float LivePrecipitation => m_RingValid ? m_Precip[0] : float.NaN;

        /// <summary>Moves whenever the year table is refilled (a load, the year roll, a climate or day-count change): the hazard
        /// system recomputes each trail's storm scale (AvalancheRules.StormScaleAt) and its "Hazard [replay]" line on a change.</summary>
        internal int HazardClimateGeneration => m_YearGeneration;

        /// <summary>"Jan 22, Feb 20, …, Dec 18".</summary>
        private static string MonthList(int[] perMonth)
        {
            var sb = new StringBuilder(96);
            for (int i = 0; i < 12 && i < perMonth.Length; i++)
                sb.Append(i > 0 ? ", " : "").Append(s_MonthNames[i]).Append(' ').Append(perMonth[i]);
            return sb.ToString();
        }


        /// <summary>Rebuild only on change: attraction Generation, LodgeSetRevision, LiftCensusSystem.Revision, the
        /// settings key (four knobs + ticket price), the climate hour, the backstop.</summary>
        private void MaybeRebuildSnapshot()
        {
            m_PassesSinceRebuild++;
            SkiDayRules.Knobs knobs = ReadKnobs();
            // the prices are per area; their revision (SkiLiftTicketSystem.PriceRevision) is the price part of the key
            int priceRevision = m_Ticket.PriceRevision;
            bool settingsChanged = !m_KnobsKnown || knobs.LocalsPct != m_Knobs.LocalsPct || knobs.TouristsPct != m_Knobs.TouristsPct ||
                                   knobs.ReachKm != m_Knobs.ReachKm || knobs.PowderPct != m_Knobs.PowderPct || priceRevision != m_PriceRevision;
            if (settingsChanged && m_KnobsKnown)
                SettingsLine(knobs);
            m_Knobs = knobs;
            m_PriceRevision = priceRevision;
            m_KnobsKnown = true;

            int generation = m_Attraction.Generation;
            int lodgeRevision = m_Attraction.LodgeSetRevision;
            int liftRevision = m_LiftCensus.Revision;
            if (m_RiderSys == null)
                m_RiderSys = World.GetExistingSystemManaged<SkiRiderSystem>();
            int serviceRevision = m_RiderSys != null ? m_RiderSys.ServiceRevision : 0;
            int cutOff = SkiHazardSystem.CutOffRevision;   // an area cut off or reachable again
            if (m_SnapshotValid && !settingsChanged && generation == m_SnapGeneration && lodgeRevision == m_SnapLodgeRevision &&
                liftRevision == m_SnapLiftRevision && serviceRevision == m_SnapServiceRevision && cutOff == m_SnapCutOff && m_HourKey == m_SnapHourKey && m_PassesSinceRebuild < Tuning.BackstopPasses)
                return;
            m_SnapshotValid = true;
            m_SnapGeneration = generation;
            m_SnapLodgeRevision = lodgeRevision;
            m_SnapLiftRevision = liftRevision;
            m_SnapServiceRevision = serviceRevision;
            m_SnapCutOff = cutOff;
            m_SnapHourKey = m_HourKey;
            m_PassesSinceRebuild = 0;

            long t0 = Stopwatch.GetTimestamp();
            RebuildSnapshot();
            double ms = SkiFrameCost.Ms(t0);
            m_Rebuilds++;
            m_RebuildSumMs += ms;
            if (ms > m_RebuildMaxMs)
                m_RebuildMaxMs = ms;
        }

        /// <summary>Today's rush measure per area. The ClaimOut sums of this pass add up per day; at the first apply from RushEndHour
        /// (10:00) a day with rushed decisions writes "SkiDays [rush]" once: the decisions, the claims, the mean chance without and with
        /// the rush, and the claims the rush added (SkiDayRules.RushExtraClaims). The design's morning chance factor made
        /// visible.</summary>
        private void RushMeasure(AreaMemory mem, Entity sign, in ClaimOut co, double rushPowder)
        {
            int day = SkiDayRules.DayKey(m_Time.year, m_Time.normalizedDate, m_Time.daysPerYear);
            if (mem.RushDay != day)
            {
                mem.RushDay = day;
                mem.RushDecisions = mem.RushClaims = 0;
                mem.RushChanceSum = mem.RushBaseSum = 0.0;
                mem.RushLogged = false;
            }
            mem.RushDecisions += co.RushDecisions;
            mem.RushClaims += co.RushClaims;
            mem.RushChanceSum += co.RushChanceSum;
            mem.RushBaseSum += co.RushBaseSum;
            if (mem.RushLogged || mem.RushDecisions == 0 || !(m_Time.normalizedTime * 24.0 >= SkiDayRules.RushEndHour))
                return;
            mem.RushLogged = true;
            double n = mem.RushDecisions, p0 = mem.RushBaseSum / n, p = mem.RushChanceSum / n;
            double extra = SkiDayRules.RushExtraClaims(mem.RushClaims, mem.RushChanceSum, mem.RushBaseSum);
            Mod.Log.Info(Invariant($"SkiDays [rush] ski area {SkiLog.Ent(sign)}") + NameSuffix(sign) +
                         Invariant($": {mem.RushDecisions} ski-day decisions in the rush hours (05:00-10:00), {mem.RushClaims} claims; mean chance ") +
                         Invariant($"{p0:P1} without the rush, {p:P1} with it (x{(p0 > 0.0 ? p / p0 : 0.0):F2}); about {extra:F0} of the claims came from ") +
                         Invariant($"the rush (powder at the mark this morning {rushPowder:F2} at the last pass)"));
        }

        /// <summary>One snapshot lodge with its tier's numbers from SkiCatalog.Lodges (an out-of-range index reads the A-frame row 0, as
        /// the score does. No row at all gives the A-frame values).</summary>
        /// <summary>One active Ski Bus Stop at the last applied pass: what the coach (SkiCoachSystem) and its bill read. HillLodge = the area's
        /// nearest passing hill lodge in a straight line (Null with none, or no position yet). DistanceM = the straight-line distance to it
        /// (+inf when Null). Verdict = CheckDepot's, NoBusRun for a stop that works.</summary>
        internal struct DepotView
        {
            public Entity Depot, Sign, HillLodge;
            /// <summary>The nearest passing hill lodge with a road: the coach's end. HillLodge may be a mountain lodge no bus can reach.</summary>
            public Entity CoachLodge;
            public float2 Xz;
            public float DistanceM;
            public SkiDayRules.LodgeReject Verdict;
            /// <summary>ScoreKnown: the area's score is known and released. AreaOpen: trails count this season. NightRunOpen: a lit one is open.</summary>
            public bool ScoreKnown, AreaOpen, NightRunOpen;
            /// <summary>A powder day, with the powder-day rush on in Options.</summary>
            public bool Powder;
            /// <summary>Station: a Ski Bus Station. DropOff: it stands at a hill lodge, so it owns no buses and the area's buses end there.</summary>
            public bool Station, DropOff;
        }

        /// <summary>Every active Ski Bus Stop of the last applied pass, in area order. Clears <paramref name="into"/>. Returns the count.
        /// Empty while ski days are off or before the first pass (no pass, no coach). Main thread, plain copy.</summary>
        internal int CopyDepots(List<DepotView> into)
        {
            into.Clear();
            for (int i = 0; i < m_DepotViews.Count; i++)
                into.Add(m_DepotViews[i]);
            return into.Count;
        }

        /// <summary>A hill lodge of the last applied pass that takes guests.</summary>
        private struct HillView
        {
            public Entity Sign, Lodge;
            public float2 Xz;
            public bool HasRoad, TakesArrivals;   // TakesArrivals: a ski day can begin there. Not at a merged building or a mountain lodge off the road
        }

        /// <summary>A pass has listed the hill lodges since the load.</summary>
        internal bool HillsKnown { get; private set; }

        /// <summary>The hill lodge of this ski area for a stop at <paramref name="xz"/> (SkiBusRules.IsBetterHill). Null: none. <paramref name="withRoad"/>: the nearest one with
        /// a road. Distances are straight lines.</summary>
        internal Entity HillFor(Entity sign, float2 xz, out Entity withRoad, out float distanceM)
        {
            Entity best = withRoad = Entity.Null;
            float roadM = distanceM = float.PositiveInfinity;
            bool takes = false;
            for (int i = 0; i < m_Hills.Count; i++)
            {
                HillView hill = m_Hills[i];
                float d = hill.Sign == sign ? math.distance(xz, hill.Xz) : float.PositiveInfinity;
                if (SkiBusRules.IsBetterHill(hill.TakesArrivals, d, takes, distanceM))
                {
                    distanceM = d;
                    takes = hill.TakesArrivals;
                    best = hill.Lodge;
                }
                if (hill.HasRoad && d < roadM)
                {
                    roadM = d;
                    withRoad = hill.Lodge;
                }
            }
            return best;
        }

        /// <summary>The hill lodge of any kind nearest to a station: what makes it a drop-off (SkiBusStationPlan.IsDropOff).</summary>
        private Entity NearestHill(Entity sign, float2 xz, out float distanceM)
        {
            Entity nearest = Entity.Null;
            distanceM = float.PositiveInfinity;
            foreach (HillView hill in m_Hills)
                if (hill.Sign == sign && math.distance(xz, hill.Xz) is float d && d < distanceM)
                {
                    distanceM = d;
                    nearest = hill.Lodge;
                }
            return nearest;
        }

        private void ListHills()
        {
            m_Hills.Clear();
            HillsKnown = true;
            for (int i = 0; i < m_DumpLodges.Count; i++)
            {
                DumpLodge hill = m_DumpLodges[i];
                if (!hill.IsDepot && hill.HasPosition && hill.Reject == (byte)SkiDayRules.LodgeReject.None && hill.Area >= 0 && hill.Area < m_Areas.Length)
                    m_Hills.Add(new HillView
                    {
                        Sign = m_Areas[hill.Area].Sign, Lodge = hill.Lodge, Xz = hill.Xz, TakesArrivals = !hill.NoRoadNeeded,
                        HasRoad = EntityManager.HasComponent<Game.Buildings.Building>(hill.Lodge) && EntityManager.GetComponentData<Game.Buildings.Building>(hill.Lodge).m_RoadEdge != Entity.Null,
                    });
            }
        }

        /// <summary>m_DepotViews from this pass's m_DumpLodges. Revision of the views' fields is the caller's business: the bill reads them per
        /// charge pass, the stats system per rebuild.</summary>
        private void PublishDepots()
        {
            m_DepotViews.Clear();
            ListHills();
            Entity stationPrefab = m_DumpLodges.Exists(l => l.IsDepot) ? m_PrefabCatalog.EntityOf(SkiCatalog.Names.BusStation) : Entity.Null;
            for (int di = 0; di < m_DumpLodges.Count; di++)
            {
                DumpLodge depot = m_DumpLodges[di];
                if (!depot.IsDepot || depot.Area < 0 || depot.Area >= m_Areas.Length)
                    continue;
                Entity coachLodge = Entity.Null;
                float distance = float.PositiveInfinity;
                Entity hillLodge = depot.HasPosition ? HillFor(m_Areas[depot.Area].Sign, depot.Xz, out coachLodge, out distance) : Entity.Null;
                AreaJob area = m_Areas[depot.Area];
                bool station = stationPrefab != Entity.Null && EntityManager.HasComponent<PrefabRef>(depot.Lodge) &&
                               EntityManager.GetComponentData<PrefabRef>(depot.Lodge).m_Prefab == stationPrefab;   // perf-sync-ok: no simulation job writes a PrefabRef, once per stop and pass
                bool dropOff = station && depot.HasPosition && SkiBusRules.IsBilled((SkiDayRules.LodgeReject)depot.Reject);
                if (dropOff && !SkiBusStationPlan.IsDropOff(hillLodge != Entity.Null, distance))
                {
                    Entity beside = NearestHill(area.Sign, depot.Xz, out float besideM);
                    dropOff = SkiBusStationPlan.IsDropOff(beside != Entity.Null, besideM);
                    if (dropOff)
                    {
                        hillLodge = beside;
                        distance = besideM;
                    }
                }
                m_DepotViews.Add(new DepotView
                {
                    Depot = depot.Lodge,
                    Sign = area.Sign,
                    HillLodge = hillLodge,
                    CoachLodge = coachLodge,
                    Xz = depot.Xz,
                    DistanceM = distance,
                    Verdict = (SkiDayRules.LodgeReject)depot.Reject,
                    ScoreKnown = area.ScoreKnown != 0 && area.WriteHeld == 0,
                    AreaOpen = area.RunsCounted > 0,
                    NightRunOpen = area.NightRunOpen != 0,
                    Powder = SkiDayRules.PowderMark(area.Powder) && SkiResortSettings.PowderRushOn,
                    Station = station,
                    DropOff = dropOff,
                });
            }
            m_Parking?.SetStations(m_DepotViews);
        }

        private static LodgeJob LodgeJobOf(Entity lodge, int area, in SkiResortAttractivenessSystem.LodgeInfo info)
        {
            int count = SkiCatalog.Lodges.Count;
            LodgeDef def = count == 0 ? null : (info.LodgeIndex >= 0 && info.LodgeIndex < count ? SkiCatalog.Lodges[info.LodgeIndex] : SkiCatalog.Lodges[0]);
            return new LodgeJob
            {
                Lodge = lodge,
                Area = area,
                Capacity = def != null ? def.Capacity : (int)SkiDayRules.LodgeSkiersPerDay,
                PriceTolerance = def != null ? def.PriceTolerance : 0,
                // Per building (LodgeSupplyRule.NoRoadNeeded): a road-optional lodge at a road is a target like any road lodge. Off-road on
                // a cat track chain, it passes like the Hut and Summit and takes no arrivals. With neither, it is rejected as before. A
                // merged building takes no arrivals (not a guest destination in v1) and needs no road. It passes like the Hut.
                NoRoadNeeded = (byte)(info.Merged || def != null && LodgeSupplyRule.NoRoadNeeded(def.RoadRule, info.HasRoad, info.Supplied) ? 1 : 0),
                LodgeIndex = (short)(def != null ? def.Index : 0),
                Merged = (byte)(info.Merged ? 1 : 0),
            };
        }

        /// <summary>The ARMED line's per-tier numbers from SkiCatalog.Lodges, "aFrame 360, hut 200, …" (capacity) or "aFrame 0, …, grand
        /// 40" (price tolerance). Invariant culture.</summary>
        private static string TierText(bool tolerance)
        {
            var sb = new StringBuilder(96);
            for (int i = 0; i < SkiCatalog.Lodges.Count; i++)
            {
                LodgeDef d = SkiCatalog.Lodges[i];
                sb.Append(i > 0 ? ", " : "").Append(d.Id).Append(' ')
                  .Append((tolerance ? d.PriceTolerance : d.Capacity).ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        /// <summary>The lodge tier's id for logs and the DUMP ("aFrame", "hut", …, and "?" out of range).</summary>
        private static string TierOf(int lodgeIndex)
        {
            return lodgeIndex >= 0 && lodgeIndex < SkiCatalog.Lodges.Count ? SkiCatalog.Lodges[lodgeIndex].Id : "?";
        }

        /// <summary>A site run and its ring span: a trail's outline (the catalog row, IRunSource) for the site job, none for an area run (the
        /// job reads its Geometry and Node buffer). Main thread.</summary>
        private void AddSiteRun(Entity run)
        {
            m_SiteRuns.Add(run);
            int start = m_SiteRingPoints.Length, count = 0;
            if (((IRunSource)m_Catalog).TryGet(run, out RunSourceView v) && v.IsTrail && v.Outline != null)
            {
                for (int k = 0; k < v.Outline.Length; k++)
                    m_SiteRingPoints.Add(v.Outline[k]);
                count = v.Outline.Length;
            }
            m_SiteRunRings.Add(new int2(start, count));
        }

        /// <summary>One AreaJob per live sign (CopySigns order). The job holds the sign's active lodges (the sign itself excluded, one area
        /// per lodge), its member runs and lift stations, score inputs and powder, and tracks from AreaMemory. Main thread, between jobs
        /// (step 1 completed them). No EntityManager read.</summary>
        private void RebuildSnapshot()
        {
            m_Areas.Clear();
            m_Lodges.Clear();
            m_SiteRuns.Clear();
            m_SiteStations.Clear();
            m_SiteRunRings.Clear();
            m_SiteRingPoints.Clear();
            m_Tracks.Clear();
            m_AreaOfSign.Clear();
            m_LodgeIndex.Clear();
            m_AreaInfo.Clear();
            m_ClosedLodges.Clear();

            m_Attraction.CopySigns(m_SignScratch);
            bool setChanged = false;
            double dayClose = Daylight.DayClose, hourNow = SkiDayRules.HourOf(m_Time.normalizedTime);
            int kept = 0, dayKey = SkiDayRules.DayKey(m_Time.year, m_Time.normalizedDate, m_Time.daysPerYear);
            for (int s = 0; s < m_SignScratch.Count; s++)
            {
                Entity sign = m_SignScratch[s];
                int a = m_Areas.Length;
                if (sign == Entity.Null || !m_AreaOfSign.TryAdd(sign, a))
                    continue;
                if (kept >= m_SnapSigns.Count || m_SnapSigns[kept] != sign)
                    setChanged = true;
                kept++;

                bool known = m_Attraction.TryGetAreaScore(sign, out SkiResortAttractivenessSystem.AreaScoreView v);
                SkiResortScore.Result r = v.Result;
                AreaMemory mem = MemoryOf(sign);
                SkiLiftTicketSystem.AreaPrice areaPrice = m_Ticket.AreaPriceOf(sign);   // the area's own prices

                int lodgeStart = m_Lodges.Length;
                // The active lodges with their tier's numbers (main thread: the jobs never read a catalog row).
                m_Attraction.CopyActiveLodgeInfo(sign, m_LodgeInfoScratch);
                for (int i = 0; i < m_LodgeInfoScratch.Count; i++)
                {
                    SkiResortAttractivenessSystem.LodgeInfo info = m_LodgeInfoScratch[i];
                    Entity lodge = info.Lodge;
                    if (lodge == Entity.Null || lodge == sign)
                        continue; // never the Welcome Sign
                    if (m_LodgeIndex.TryAdd(lodge, m_Lodges.Length))
                        m_Lodges.Add(LodgeJobOf(lodge, a, info));
                }
                m_Attraction.CopyInactiveLodgeInfo(sign, m_PresaleInactive);
                for (int i = 0; i < m_PresaleInactive.Count; i++)
                    m_ClosedLodges.Add(m_PresaleInactive[i].Lodge);
                // The Ski Bus Stops join the area's contiguous lodge range after its lodges. Their verdict (step A) says whether they
                // work. None is ever a lodge for SkiDayTargets, the presale or the reach census. The coach and its bill read CopyDepots, the hub AreaInfo.Depots.
                m_Attraction.CopyActiveDepots(sign, m_DepotScratch, m_DepotRoadScratch);
                SkiBusRules.AreaDepots depots = SkiBusRules.DepotsOf(m_DepotRoadScratch);
                for (int i = 0; i < m_DepotScratch.Count; i++)
                {
                    Entity depot = m_DepotScratch[i];
                    if (depot != Entity.Null && m_LodgeIndex.TryAdd(depot, m_Lodges.Length))
                        m_Lodges.Add(new LodgeJob { Lodge = depot, Area = a, Capacity = 0, PriceTolerance = 0, NoRoadNeeded = 0, IsDepot = 1, LodgeIndex = -1 });
                }
                int runStart = m_SiteRuns.Length, stationStart = m_SiteStations.Length;
                m_Attraction.CopySiteMembers(sign, m_RunScratch, m_StationScratch);
                for (int i = 0; i < m_RunScratch.Count; i++)
                {
                    if (m_RunScratch[i] != Entity.Null)
                        AddSiteRun(m_RunScratch[i]);
                }
                for (int i = 0; i < m_StationScratch.Count; i++)
                {
                    if (m_StationScratch[i] != Entity.Null)
                        m_SiteStations.Add(m_StationScratch[i]);
                }

                bool topKnown = known && r.TopKnown;
                int snowHours = topKnown ? SnowHoursAt((float)r.TopM) : -1;
                // Powder from the fresh snow of the last 24 game hours (snow-hours stay for the logs).
                SkiSky sky = topKnown && m_RingValid
                    ? SkiPassDayRules.SkyOf(m_Precip[0], SkiDayRules.IsSnowHour(m_Precip[0], m_Ambient[0], (float)r.TopM, m_BaseHeight, m_Lapse, m_Freezing))
                    : SkiSky.Fair;
                double powder = snowHours >= 0 ? SkiDayRules.PowderOf(SkiDayRules.FreshSteps(FreshAt((float)r.TopM))) : double.NaN;   // NaN unknown (0 in formulas)
                bool crowd = hourNow >= SkiDayRules.RushStartHour && hourNow < SkiDayRules.RushEndHour &&
                             m_Goals.Crowd(sign, dayKey, known && r.RunsCounted > 0 && hourNow < SkiDayRules.RushFullEndHour && m_SeasonOpen.IsOpen(sign));
                m_Areas.Add(new AreaJob
                {
                    Sign = sign,
                    SignRef = Ref(sign),
                    LodgeStart = lodgeStart,
                    LodgeCount = m_Lodges.Length - lodgeStart,
                    RunStart = runStart,
                    RunCount = m_SiteRuns.Length - runStart,
                    StationStart = stationStart,
                    StationCount = m_SiteStations.Length - stationStart,
                    Attraction = known ? r.Attraction : 0,
                    RunsCounted = known ? r.SeasonRuns : 0,   // The area-season state (SkiResortScore.SeasonRunsOf)
                    ScoreKnown = (byte)(known ? 1 : 0),
                    WriteHeld = (byte)(known && (v.WriteHeld || !areaPrice.WorthKnown) ? 1 : 0),   // no day is priced before the worth of one is known
                    NightRunOpen = (byte)(known && r.NightRunsCounted > 0 ? 1 : 0),
                    Efficiency = known ? r.Efficiency : 0.0,
                    RunsCapacity = known ? DaylightRules.RunsCapacityNow(r.RunsCapacity, r.NightRunsCapacity, hourNow, dayClose) : 0.0,   // after sunset the lit trails
                    DayClose = dayClose,
                    OpenShare = known ? SkiDayRules.OpenShare(r.RunsValue, r.RunsValueFull) : 0.0,
                    Powder = powder,
                    // Locals × 1.2 while the school is active and a green run counts.
                    SchoolFactor = known ? SchoolRule.DemandFactorOf(r.SchoolActive, r.SchoolRunCounted) : 1.0,
                    GroomFactor = known ? m_Operations.GroomDemandOf(sign, m_RunScratch) : 1.0,
                    WordOfMouth = m_Goals.WordOfMouth(sign),
                    StarDraw = known ? ResortStarRules.SkierDraw(ResortStarRules.Holding(m_Stars.StarsOf(sign), v.BuiltResult.Attraction)) : 1.0,
                    Specialties = m_Stars.SpecialtiesOf(sign),
                    Ticket = areaPrice.R.Ticket,
                    Worth = areaPrice.Worth,
                    PassTicket = areaPrice.PassTicket,
                    PassEarly = areaPrice.R.Plan.Early,
                    OnDefault = areaPrice.R.OnDefault,
                    PriceLocked = areaPrice.R.Locked,
                    LiftPeople = LiftPeopleOf(stationStart, m_SiteStations.Length, fullDay: false),
                    // the powder rush input (NaN = unknown = no rush): the morning's highest powder at the mark since 05:00 (SkiDayRules.RushLatch)
                    // and a crowd on the season's first morning after three goals reached (SeasonGoalSystem.Crowd)
                    RushPowder = SkiDayRules.CrowdPowder(mem.RushLatch = SkiDayRules.RushLatch(mem.RushLatch, powder, hourNow), crowd, hourNow),
                    CutOff = (byte)(SkiHazardSystem.CutOffArea(sign) ? 1 : 0),   // debris on its road
                    FreeRoom = mem.FreeRoom,
                    BeforeLoad = mem.BeforeLoad,
                    DrawPart = mem.DrawPart,
                    HolderShare = known ? SkiPassDayRules.Share(SkiDayRules.OpenShare(r.RunsValue, r.RunsValueFull), powder, sky, m_Knobs.LocalsPct, m_Knobs.PowderPct) : 0.0,
                    HolderPeople = mem.Holders.People,
                    HoldersSent = mem.Holders.Today.Sent,
                });
                mem.RoomDue = true;   // worked out again once the pass on this snapshot is back (RoomPass)
                for (int c = 0; c < 3; c++)
                    m_Tracks.Add(mem.Tracks[c]);
                m_AreaInfo.Add(new AreaInfo
                {
                    SnowHours = snowHours, TopKnown = topKnown, TopM = topKnown ? r.TopM : 0.0,
                    Depots = depots,
                    FirstDepotNoRoad = depots.NoRoad > 0 ? m_DepotScratch[depots.FirstNoRoad] : Entity.Null,
                });
            }
            if (kept != m_SnapSigns.Count)
                setChanged = true;

            int areas = m_Areas.Length, lodges = m_Lodges.Length;
            m_SiteOut.Resize(lodges, NativeArrayOptions.ClearMemory);
            m_LineStops.Resize(lodges, NativeArrayOptions.ClearMemory);
            m_ClosedLineStops.Resize(m_ClosedLodges.Length, NativeArrayOptions.ClearMemory);
            m_LodgeReject.Resize(lodges, NativeArrayOptions.ClearMemory);
            m_LodgeCarFails.Resize(lodges, NativeArrayOptions.ClearMemory);
            m_LodgePresale.Resize(lodges, NativeArrayOptions.ClearMemory);
            m_ClaimOut.Resize(areas, NativeArrayOptions.ClearMemory);
            m_ResolveOut.Resize(areas + 1, NativeArrayOptions.ClearMemory);
            m_ClaimMeasure.Resize(areas * CM.Count, NativeArrayOptions.ClearMemory); // measure rows follow the snapshot's area count, as
            m_ResolveMeasure.Resize((areas + 1) * RM.Count, NativeArrayOptions.ClearMemory); // m_ClaimOut
            m_ResolveHours.Resize((areas + 1) * RH.Count, NativeArrayOptions.ClearMemory); // and m_ResolveOut do
            m_ActiveNow.Resize(areas, NativeArrayOptions.ClearMemory);
            m_SiteDue = true;
            m_LineDue = true;   // the lodges can stand elsewhere, and a new list has no stops yet

            if (setChanged)
            {
                m_SnapSigns.Clear();
                for (int a = 0; a < areas; a++)
                    m_SnapSigns.Add(m_Areas[a].Sign);
                m_PruneScratch.Clear();
                foreach (Entity sign in m_Views.Keys)
                {
                    if (!m_SnapSigns.Contains(sign))
                        m_PruneScratch.Add(sign);
                }
                for (int i = 0; i < m_PruneScratch.Count; i++)
                    m_Views.Remove(m_PruneScratch[i]);
                Revision++;
            }
        }

        private SkiDayRules.Knobs ReadKnobs()
        {
            SkiResortSettings s = Mod.Settings;
            return new SkiDayRules.Knobs
            {
                LocalsPct = SkiResortSettings.SkiDayLocalsPctOf(s),
                TouristsPct = SkiResortSettings.SkiDayTouristsPctOf(s),
                ReachKm = SkiResortSettings.SkiDayReachKmOf(s),
                PowderPct = SkiResortSettings.SkiDayPowderPctOf(s),
            };
        }

        private AreaMemory MemoryOf(Entity sign)
        {
            if (!m_State.TryGetValue(sign, out AreaMemory mem))
            {
                mem = new AreaMemory();
                m_State[sign] = mem;
            }
            return mem;
        }


        /// <summary>Job order: SiteJob (when due), ResolveJob, ClaimJob, CensusJob (when due). ClaimJob has the car-reserve handshake
        /// (WorkerSystem.cs:450-454): GetCarReserveQueue's deps go in and AddCarReserveWriter(handle) comes out. CBS combines its writers
        /// before the reserve job that drains the queue (:1196-1210, 1.6.2 :1231-1249). CensusJob follows ClaimJob, not Dependency. It
        /// reads Leisure through a RO lookup while ClaimJob writes it through a RW type handle (Unity's safety system refuses the two in
        /// parallel). Without an area only ResolveJob runs (every claim an orphan). Every job is in Dependency and m_PassHandle as soon as
        /// it is scheduled (a running `all`, assigned in a finally). So a later schedule that throws cannot leave ClaimJob in flight and
        /// unknown to ECS. <paramref name="timed"/> (the `[cost]` pass): this pass first completes the vanilla jobs it waits on, times them
        /// apart (m_CostWaitMs) and leaves them out. Then it completes our chain at once. It returns the chain's ms (schedule to complete),
        /// otherwise −1.</summary>
        private double Schedule(bool areas, bool timed)
        {
            uint now = m_Simulation.frameIndex;
            m_PassFrame = now;
            m_PassClock = m_Time.normalizedTime;   // the pass's clock, day and tilt option
            m_PassDay = SkiDayRules.DayKey(m_Time.year, m_Time.normalizedDate, m_Time.daysPerYear);
            m_PassTiltOn = SkiResortSettings.MorningTiltOn;
            for (int i = 0; i < m_PassStats.Length; i++)
                m_PassStats[i] = 0;
            for (int i = 0; i < m_ClaimMeasure.Length; i++)
                m_ClaimMeasure[i] = 0; // ClaimJob's measure row (no job holds it: step 1 completed the pass)

            long tJobs = 0;
            if (timed)
            {
                // Once per load and daily at midday, the measurement's one main-thread sync (engine notes Cost). The wait
                // for the vanilla jobs we depend on is timed apart and printed, never in our number.
                long tWait = Stopwatch.GetTimestamp();
                Dependency.Complete();
                m_Behavior.GetCarReserveQueue(out JobHandle reserveInputs);
                reserveInputs.Complete();
                tJobs = Stopwatch.GetTimestamp();
                m_CostWaitMs = SkiFrameCost.TicksMs(tJobs - tWait);
            }

            JobHandle all = Dependency;
            try
            {
                if (areas)
                    BuildParkingPools();
                ScheduleJobs(areas, now, ref all);
            }
            finally
            {
                Dependency = all;
                m_PassHandle = all;
            }
            m_PassInFlight = true;
            if (!timed)
                return -1.0;
            m_PassHandle.Complete();
            return SkiFrameCost.Ms(tJobs);
        }

        /// <summary>Schedule's body. <paramref name="all"/> comes in as Dependency and holds the newest job's handle
        /// the moment that job exists (each job depends on the one before it).</summary>
        /// <summary>The lift term of the room on the hill (SkiDayRules.CapacityWithLifts): Σ LiftSkiersPerDay over the area's
        /// Complete census rows whose base station is a site member (m_SiteStations from <paramref name="stationStart"/>), a lift the player
        /// closed counting 0 (<paramref name="fullDay"/>: the room of a full day for the pass limit, where only a lift the player closed for a
        /// whole lift day counts 0). -1 = ungated (no Complete lift: a lift-less area keeps the 1.0 room). Power is not read here (a transient
        /// cut would make the room flicker; ReadLiftPower also feeds a hysteresis that only the hold poll may step).</summary>
        private int LiftPeopleOf(int stationStart, int stationEnd, bool fullDay)
        {
            IReadOnlyList<LiftCensus.Row> rows = m_LiftCensus.CensusRows;
            stationEnd = math.min(stationEnd, m_SiteStations.Length);
            if (rows == null || stationStart >= stationEnd)
                return -1;
            double sum = 0.0;
            bool any = false;
            for (int i = 0; i < rows.Count; i++)
            {
                LiftCensus.Row row = rows[i];
                if (row.State != LiftCensus.State.Complete || row.Base.IsNull)
                    continue;
                var b = new Entity { Index = row.Base.Index, Version = row.Base.Version };
                bool member = false;
                for (int s = stationStart; s < stationEnd && !member; s++)
                    member = m_SiteStations[s] == b;
                if (!member)
                    continue;
                any = true;
                var top = new Entity { Index = row.Top.Index, Version = row.Top.Version };
                // a lift closed for riders adds no capacity;: one that only waits for a timed morning
                // opening keeps it (no "Full, limit Lifts" from 05:00 on a control morning). A real close (the player's, a real top block, a
                // ruin, debris) still counts 0.
                if (fullDay ? LiftCharge.IsClosedForDay(b, top) : m_RiderSys != null && !m_RiderSys.CountsForSkiDay(b, row.Top.IsNull ? Entity.Null : top))
                    continue;
                // At the live ride pitch (loop / carriers riding: the hub's number), the design pitch while the loop is unknown
                LiftTypeDef liftDef = SkiCatalog.LiftByIndex(row.Type);
                int riding = 0;
                double loopM = 0.0;
                float speedMps = 0f;
                if (m_ChairPin != null && !row.Top.IsNull)
                    m_ChairPin.TryGetLoop(b, top, out riding, out loopM, out speedMps);
                float pitch = LiftPitchRules.RidePitchM(riding, loopM, liftDef, speedMps);
                sum += SkiDayRules.LiftSkiersPerDay(SkiDayRules.LiftPeoplePerHour(liftDef, row.LengthM, pitch));
            }
            return any ? SkiDayRules.CapacityPeople(sum) : -1;
        }

        private void ScheduleJobs(bool areas, uint now, ref JobHandle all)
        {
            NativeArray<AreaJob> areaArray = m_Areas.AsArray();
            NativeArray<LodgeJob> lodgeArray = m_Lodges.AsArray();
            NativeArray<SiteOut> siteArray = m_SiteOut.AsArray();
            NativeArray<byte> lineArray = m_LineStops.AsArray();
            NativeArray<SkiDayRules.ClassTrack> trackArray = m_Tracks.AsArray();
            NativeArray<int> activeArray = m_ActiveNow.AsArray();
            NativeArray<ResolveOut> resolvedArray = m_ResolveOut.AsArray();
            JobHandle h = all;

            if (areas && m_SiteDue)
            {
                m_TransformLookup.Update(this);
                m_GeometryLookup.Update(this);
                m_NodeLookup.Update(this);
                var site = new SiteJob
                {
                    Transforms = m_TransformLookup,
                    Geometries = m_GeometryLookup,
                    Nodes = m_NodeLookup,
                    Areas = areaArray,
                    Lodges = lodgeArray,
                    Runs = m_SiteRuns.AsArray(),
                    RunRings = m_SiteRunRings.AsArray(),
                    RingPoints = m_SiteRingPoints.AsArray(),
                    Stations = m_SiteStations.AsArray(),
                    Out = siteArray,
                };
                h = site.Schedule(h);
                all = h;
                m_SiteDue = false;
                m_SiteJobs++;
            }
            if (areas && ++m_LinePasses >= Tuning.LineStopPasses)
                m_LineDue = true;
            if (areas && m_LineDue)
                ScheduleLineStops(ref h, ref all, lodgeArray, siteArray, lineArray);

            m_LeisureLookup.Update(this);
            m_CurrentBuildingLookup.Update(this);
            // ResolveJob's lookups are updated here because it also runs without an area. The `if (areas)` block below updates some of them
            // again, which is harmless.
            m_CitizenLookup.Update(this);
            m_DeletedLookup.Update(this);
            m_CarKeeperLookup.Update(this);
            m_PersonalCarLookup.Update(this);
            m_TransformLookup.Update(this);
            m_MovingAwayLookup.Update(this);
            m_TravelPurposeLookup.Update(this);
            m_CurrentTransportLookup.Update(this);
            m_CurrentVehicleLookup.Update(this);
            m_DivertLookup.Update(this);
            m_PathOwnerLookup.Update(this);
            m_PrefabRefLookup.Update(this);
            m_ControllerLookup.Update(this);
            m_BicycleLookup.Update(this);
            m_TaxiLookup.Update(this);
            m_PublicTransportLookup.Update(this);
            m_TransportVehicleDataLookup.Update(this);
            m_CurrentRouteLookup.Update(this);
            m_TransportLineLookup.Update(this);
            m_HealthProblemLookup.Update(this);
            m_HouseholdMemberLookup.Update(this);
            m_ResourceBuyerLookup.Update(this);
            m_TripLookup.Update(this);
            // The RW Leisure lookup (the deadline pull), the remover-reason lookups (HouseholdNeed is updated here,
            // before ResolveJob, not only in the `if (areas)` block) and the follow's.
            m_LeisureRW.Update(this);
            m_WorkerLookup.Update(this);
            m_StudentLookup.Update(this);
            m_HouseholdNeedLookup.Update(this);
            m_BuildingLookup.Update(this);
            m_DestroyedLookup.Update(this);   // ResolveJob venueOff
            m_OutsideConnectionLookup.Update(this);
            m_PopulationLookup.Update(this);
            m_ResidentLookup.Update(this);
            // The live checks' inputs, read as CitizenBehaviorSystem reads them each update (1.6.0 :1179, :1185-1186; 1.6.2 :1219,
            // :1224-1225). Exactly one of each must exist. Otherwise LiveKnown is 0 (the checks read "not checked").
            bool live = m_EconomyQuery.CalculateEntityCount() == 1 && m_TimeDataQuery.CalculateEntityCount() == 1 &&
                        m_PopulationQuery.CalculateEntityCount() == 1;
            m_ResidentNotes.Clear();
            if (m_RiderSys != null)
                m_RiderSys.CopyDayCustody(m_Custody);   // the previous pass completed at the pass start
            else
                m_Custody.Clear();
            // The guests from before a load: found once, then counted each pass until the last one is home.
            bool findGuests = areas && m_BeforeLoadDue && lodgeArray.Length > 0;
            bool countGuests = areas && (findGuests || m_BeforeLoadGuests.Length > 0);
            if (findGuests)
            {
                m_BeforeLoadDue = false;
                m_EntityType.Update(ref CheckedStateRef);
                m_TouristHouseholdLookup.Update(this);
                NativeList<ArchetypeChunk> onLeisure = m_LeisureQuery.ToArchetypeChunkListAsync(Allocator.TempJob, out JobHandle leisureHandle);
                h = new FindBeforeLoadJob
                {
                    Chunks = onLeisure,
                    EntityType = m_EntityType,
                    Leisures = m_LeisureLookup,
                    HouseholdMembers = m_HouseholdMemberLookup,
                    TouristHouseholds = m_TouristHouseholdLookup,
                    LodgeIndex = m_LodgeIndex,
                    Guests = m_BeforeLoadGuests,
                }.Schedule(JobHandle.CombineDependencies(h, leisureHandle));
                all = h;
                onLeisure.Dispose(h);
            }
            if (countGuests)
            {
                h = new CountBeforeLoadJob
                {
                    Leisures = m_LeisureLookup,
                    Lodges = lodgeArray,
                    LodgeIndex = m_LodgeIndex,
                    Guests = m_BeforeLoadGuests,
                    Areas = areaArray,
                }.Schedule(h);
                all = h;
            }
            var resolve = new ResolveJob
            {
                Custody = m_Custody,
                Leisures = m_LeisureRW,
                CurrentBuildings = m_CurrentBuildingLookup,
                AreaOfSign = m_AreaOfSign,
                LodgeIndex = m_LodgeIndex,
                Citizens = m_CitizenLookup,
                SeekThreshold = m_SeekThreshold,
                Deleteds = m_DeletedLookup,
                CarKeepers = m_CarKeeperLookup,
                PersonalCars = m_PersonalCarLookup,
                Transforms = m_TransformLookup,
                MovingAways = m_MovingAwayLookup,
                TravelPurposes = m_TravelPurposeLookup,
                CurrentTransports = m_CurrentTransportLookup,
                CurrentVehicles = m_CurrentVehicleLookup,
                Diverts = m_DivertLookup,
                PathOwners = m_PathOwnerLookup,
                PrefabRefs = m_PrefabRefLookup,
                Controllers = m_ControllerLookup,
                Bicycles = m_BicycleLookup,
                Taxis = m_TaxiLookup,
                PublicTransports = m_PublicTransportLookup,
                TransportVehicleDatas = m_TransportVehicleDataLookup,
                CurrentRoutes = m_CurrentRouteLookup,
                TransportLines = m_TransportLineLookup,
                HealthProblems = m_HealthProblemLookup,
                HouseholdMembers = m_HouseholdMemberLookup,
                ResourceBuyers = m_ResourceBuyerLookup,
                TripNeededs = m_TripLookup,
                Claims = m_Claims,
                Tracks = trackArray,
                Out = resolvedArray,
                ActiveNow = activeArray,
                LodgeCarFails = m_LodgeCarFails.AsArray(),
                Measure = m_ResolveMeasure.AsArray(),
                Hours = m_ResolveHours.AsArray(),
                Ring = m_Ring,
                RingState = m_RingState,
                Notes = m_ResidentNotes,
                Now = now,
                TimeOfDay = m_Time.normalizedTime,
                ScanKnown = (byte)(m_Counter.HasLeisureScan && m_Counter.IsArmed ? 1 : 0),
                ScanFrame = m_Counter.LastLeisureScanFrame,
                ScanInterval = (uint)SkiGuestCounterSystem.LeisureScanIntervalFrames,
                PassInterval = (uint)m_LeisureInterval,
                Areas = areaArray,
                Workers = m_WorkerLookup,
                Students = m_StudentLookup,
                HouseholdNeeds = m_HouseholdNeedLookup,
                Buildings = m_BuildingLookup,
                Destroyeds = m_DestroyedLookup,
                OutsideConnections = m_OutsideConnectionLookup,
                Populations = m_PopulationLookup,
                Residents = m_ResidentLookup,
                Economy = live ? m_EconomyQuery.GetSingleton<Game.Prefabs.EconomyParameterData>() : default,
                TimeData = live ? m_TimeDataQuery.GetSingleton<Game.Common.TimeData>() : default,
                PopulationEntity = live ? m_PopulationQuery.GetSingletonEntity() : Entity.Null,
                LiveKnown = (byte)(live ? 1 : 0),
                FollowingLast = m_FollowingLast,
                FollowCap = Tuning.FollowCap,
                Watch = (byte)(SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn ? 1 : 0),
                TripKnobs = m_TripKnobs,
            };
            h = resolve.Schedule(h);
            all = h;

            if (areas)
            {
                m_EntityType.Update(ref CheckedStateRef);
                m_CitizenType.Update(ref CheckedStateRef);
                m_LeisureType.Update(ref CheckedStateRef);
                m_TripType.Update(ref CheckedStateRef);
                m_CurrentBuildingType.Update(ref CheckedStateRef);
                m_HouseholdMemberType.Update(ref CheckedStateRef);
                m_UpdateFrameType.Update(ref CheckedStateRef);
                m_HouseholdLookup.Update(this);
                m_PropertyRenterLookup.Update(this);
                m_TouristHouseholdLookup.Update(this);
                m_CommuterLookup.Update(this);
                m_HomelessLookup.Update(this);
                m_MovingAwayLookup.Update(this);
                m_AttendingEventLookup.Update(this);
                m_EntityLookup.Update(this);
                m_LodgingSeekerLookup.Update(this);
                m_LodgingProviderLookup.Update(this);
                m_HouseholdNeedLookup.Update(this);
                m_CarKeeperLookup.Update(this);
                m_BicycleOwnerLookup.Update(this);
                m_BicycleLookup.Update(this);
                m_PersonalCarLookup.Update(this);
                m_ParkedCarLookup.Update(this);
                m_OwnedVehicleLookup.Update(this);
                m_HouseholdCitizenLookup.Update(this);
                m_HouseholdMoneyLookup.Update(this);
                Game.Prefabs.EconomyParameterData economy = live ? m_EconomyQuery.GetSingleton<Game.Prefabs.EconomyParameterData>() : default;
                BudgetRefs = SkiBudgetRules.RefsOf(economy.GetWage(SkiBudgetRules.WageLevel), economy.m_TouristInitialWealthOffset);
                m_TransformLookup.Update(this);
                m_BuildingLookup.Update(this);
                m_DestroyedLookup.Update(this);
                m_DeletedLookup.Update(this);
                m_LeisureProviderLookup.Update(this);
                m_SeasonPassLookup.Update(this);
                m_SeasonPassAreaLookup.Update(this);
                m_HolderPassType.Update(ref CheckedStateRef);
                m_DangerLookup.Update(this);
                if (m_HolderSentDay != m_PassDay)
                {
                    m_HolderSentDay = m_PassDay;
                    m_HolderSent.Clear();   // nobody was sent yet today
                    m_SkiHomes.Clear();
                }
                h = ScheduleBus(h);
                int holderTurn = HolderTurn(now);
                JobHandle holdersHandle = default;
                NativeList<ArchetypeChunk> holderChunks = holderTurn >= 0
                    ? m_HolderQuery.ToArchetypeChunkListAsync(Allocator.TempJob, out holdersHandle)
                    : new NativeList<ArchetypeChunk>(0, Allocator.TempJob);

                NativeList<ArchetypeChunk> chunks = m_CandidateQuery.ToArchetypeChunkListAsync(Allocator.TempJob, out JobHandle chunksHandle);
                NativeQueue<Entity>.ParallelWriter reserve = m_Behavior.GetCarReserveQueue(out JobHandle reserveDeps);   // CBS :1094-1098, 1.6.2 :1126-1130
                var claim = new ClaimJob
                {
                    Chunks = chunks,
                    EntityType = m_EntityType,
                    CitizenType = m_CitizenType,
                    LeisureType = m_LeisureType,
                    TripType = m_TripType,
                    CurrentBuildingType = m_CurrentBuildingType,
                    HouseholdMemberType = m_HouseholdMemberType,
                    UpdateFrameType = m_UpdateFrameType,
                    Households = m_HouseholdLookup,
                    PropertyRenters = m_PropertyRenterLookup,
                    HouseholdCitizens = m_HouseholdCitizenLookup,
                    HouseholdMoney = m_HouseholdMoneyLookup,
                    Budget = BudgetRefs,
                    TouristHouseholds = m_TouristHouseholdLookup,
                    CommuterHouseholds = m_CommuterLookup,
                    HomelessHouseholds = m_HomelessLookup,
                    MovingAways = m_MovingAwayLookup,
                    AttendingEvents = m_AttendingEventLookup,
                    EntityLookup = m_EntityLookup,
                    LodgingSeekers = m_LodgingSeekerLookup,
                    LodgingProviders = m_LodgingProviderLookup,
                    HouseholdNeeds = m_HouseholdNeedLookup,
                    CarKeepers = m_CarKeeperLookup,
                    BicycleOwners = m_BicycleOwnerLookup,
                    Bicycles = m_BicycleLookup,
                    PersonalCars = m_PersonalCarLookup,
                    ParkedCars = m_ParkedCarLookup,
                    OwnedVehicles = m_OwnedVehicleLookup,
                    Transforms = m_TransformLookup,
                    Buildings = m_BuildingLookup,
                    Destroyeds = m_DestroyedLookup,
                    Deleteds = m_DeletedLookup,
                    LeisureProviders = m_LeisureProviderLookup,
                    SeasonPasses = m_SeasonPassLookup,
                    SeasonPassAreas = m_SeasonPassAreaLookup,
                    Exists = GetEntityStorageInfoLookup(),
                    SeasonKey = SkiMoneyRules.SeasonKeyOfDate(m_Time.year, m_Time.normalizedDate, SkiClimateCalendar.SeasonFirstMonth(m_Climate, m_Prefabs)),
                    Areas = areaArray,
                    Lodges = lodgeArray,
                    Sites = siteArray,
                    LineStops = lineArray,
                    Tracks = trackArray,
                    ActiveNow = activeArray,
                    Resolved = resolvedArray,
                    LodgeReject = m_LodgeReject.AsArray(),
                    LodgePresale = m_LodgePresale.AsArray(),
                    Out = m_ClaimOut.AsArray(),
                    Claims = m_Claims,
                    LodgePool = m_LodgePool.AsArray(),
                    PoolRoom = m_PoolRoom.AsArray(),
                    PassStats = m_PassStats,
                    Measure = m_ClaimMeasure.AsArray(),
                    CarReserve = reserve,
                    HolderChunks = holderChunks,
                    HolderPassType = m_HolderPassType,
                    Dangers = m_DangerLookup,
                    PlanCars = m_PlanCars,
                    HolderSent = m_HolderSent,
                    Plans = m_Plans,
                    FreeMask = m_FreeMask,
                    Turn = holderTurn,
                    BusStops = m_BusStops,
                    BusHomes = m_BusHomes,
                    BusHomeStop = m_BusHomeStop,
                    BusSeen = m_BusSeen,
                    CarSeen = m_CarSeen,
                    DriverSeen = m_DriverSeen,
                    SkiHomes = m_SkiHomes,
                    NewDrivers = m_NewDrivers,
                    Renters = m_RenterLookup,
                    BusTurn = m_BusTurn,
                    Now = now,
                    TimeOfDay = m_Time.normalizedTime,
                    DayKey = SkiDayRules.DayKey(m_Time.year, m_Time.normalizedDate, m_Time.daysPerYear),
                    Knobs = m_Knobs,
                    RushOn = (byte)(SkiResortSettings.PowderRushOn ? 1 : 0),
                    TiltOn = (byte)(m_PassTiltOn ? 1 : 0),                      // read once per pass, with the trip day's clock
                    LineTrustOn = (byte)(m_LineTrustOn ? 1 : 0),
                    PassShare = m_Ticket.PassShare,          // 1.0.3 destination pass (read live by the ticket system); prices per area (AreaJob)
                    LeisureInterval = m_LeisureInterval,
                    BehaviorInterval = m_BehaviorInterval,
                    BehaviorOffset = m_BehaviorOffset,
                    TripKnobs = m_TripKnobs, // the stay reserve
                    Workers = m_WorkerLookup,
                    Students = m_StudentLookup,
                    Populations = m_PopulationLookup,
                    Economy = economy,
                    TimeData = live ? m_TimeDataQuery.GetSingleton<Game.Common.TimeData>() : default,
                    PopulationEntity = live ? m_PopulationQuery.GetSingletonEntity() : Entity.Null,
                    LiveKnown = (byte)(live ? 1 : 0),
                };
                h = claim.Schedule(JobHandle.CombineDependencies(h, chunksHandle, JobHandle.CombineDependencies(reserveDeps, holdersHandle)));
                all = h;
                m_Behavior.AddCarReserveWriter(h);   // CBS :1100-1103, 1.6.2 :1132-1135
                chunks.Dispose(h);
                holderChunks.Dispose(h);

                // The hourly census is measure only (read by the [day] line and the DUMP): behind Options > Diagnostics like the walker scan
                // below (opt pass sim-04). Off, the [day] line says "census off".
                if (m_CensusDue && SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn)
                    ScheduleCensus(ref all, now);
                else
                    m_CensusDue = false;
                // A walker scan every Tuning.NearScanPasses passes with an area, on the hour and on the timed pass, after the census (it
                // reads the claims ClaimJob just appended). It is measure-only and makes ResidentAISystem wait on our chain. It is behind
                // Options > Diagnostics, off by default.
                if (SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn)
                {
                    if (++m_NearPasses >= Tuning.NearScanPasses)
                        m_NearDue = true;
                    if (m_NearDue)
                        ScheduleNear(ref all, now, lodgeArray, siteArray);
                }
                else
                {
                    m_NearDue = false;
                    m_NearPasses = 0;
                }
            }
        }

        /// <summary>LineStopJob after SiteJob and before ClaimJob, so the claims of the same pass know the stops. A walk over the stops of the
        /// passenger lines, a few hundred in a large city, every Tuning.LineStopPasses passes and at a new snapshot. So a line drawn,
        /// deleted or switched off counts after at most 1,024 frames. A moved lodge counts at the next snapshot.</summary>
        private void ScheduleLineStops(ref JobHandle h, ref JobHandle all, NativeArray<LodgeJob> lodges, NativeArray<SiteOut> sites, NativeArray<byte> stops)
        {
            m_LineDue = false;
            m_LinePasses = 0;
            m_RoutePositionType.Update(ref CheckedStateRef);
            m_ConnectedType.Update(ref CheckedStateRef);
            m_OwnerType.Update(ref CheckedStateRef);
            m_TransportLineLookup.Update(this);
            m_RouteInfoLookup.Update(this);
            m_LineStopStateLookup.Update(this);
            m_TransformLookup.Update(this);
            m_RouteSegmentLookup.Update(this);
            m_RouteVehicleLookup.Update(this);
            NativeList<ArchetypeChunk> chunks = m_LineStopQuery.ToArchetypeChunkListAsync(Allocator.TempJob, out JobHandle chunksHandle);
            h = new LineStopJob
            {
                Chunks = chunks,
                PositionType = m_RoutePositionType,
                ConnectedType = m_ConnectedType,
                OwnerType = m_OwnerType,
                Lines = m_TransportLineLookup,
                Segments = m_RouteSegmentLookup,
                Infos = m_RouteInfoLookup,
                Vehicles = m_RouteVehicleLookup,
                Stops = m_LineStopStateLookup,
                Lodges = lodges,
                Sites = sites,
                Out = stops,
                Closed = m_ClosedLodges.AsArray(),
                Transforms = m_TransformLookup,
                ClosedOut = m_ClosedLineStops.AsArray(),
            }.Schedule(JobHandle.CombineDependencies(h, chunksHandle));
            all = h;
            chunks.Dispose(h);
        }

        /// <summary>NearJob after <paramref name="all"/> (ClaimJob, and the census when due), in the census's pattern (chunk lists by
        /// ToArchetypeChunkListAsync, disposed on the job's handle, or here if Schedule throws). Per lodge (aligned with m_Lodges): the
        /// walkers within SkiDayTiming.NearLodgeM of the lodge's xz, and the game's per-stop waiting counts (Game.Routes.WaitingPassengers
        /// on line waypoints with a Game.Routes.Position. Taxi stands have none). A chunk walk, not the moving search tree. A creature on a
        /// lane with a LaneObject buffer (every pedestrian lane) is not in the tree (Game.Creatures/ReferencesSystem.cs:125-138,
        /// Game.Prefabs/PedestrianLane.cs:36). <paramref name="lodges"/> and <paramref name="sites"/> are the arrays ScheduleJobs took
        /// before SiteJob (which writes m_SiteOut) was scheduled. Calling m_SiteOut.AsArray() here, after that writer is in the chain, is a
        /// main-thread access the collection safety checks may reject (unverified which check).</summary>
        private void ScheduleNear(ref JobHandle all, uint now, NativeArray<LodgeJob> lodges, NativeArray<SiteOut> sites)
        {
            m_NearOut.Clear();
            m_NearOut.Resize(m_Lodges.Length, NativeArrayOptions.ClearMemory);   // the job zeroes it too
            m_ResidentType.Update(ref CheckedStateRef);
            m_TransformType.Update(ref CheckedStateRef);
            m_CurrentVehicleType.Update(ref CheckedStateRef);
            m_DivertType.Update(ref CheckedStateRef);
            m_PathOwnerType.Update(ref CheckedStateRef);
            m_UnspawnedType.Update(ref CheckedStateRef);
            m_WaitingPassengersType.Update(ref CheckedStateRef);
            m_RoutePositionType.Update(ref CheckedStateRef);
            NativeList<ArchetypeChunk> walkers = m_WalkerQuery.ToArchetypeChunkListAsync(Allocator.TempJob, out JobHandle w0);
            NativeList<ArchetypeChunk> stops = m_StopPointQuery.ToArchetypeChunkListAsync(Allocator.TempJob, out JobHandle w1);
            var near = new NearJob
            {
                WalkerChunks = walkers,
                StopChunks = stops,
                ResidentType = m_ResidentType,
                TransformType = m_TransformType,
                CurrentVehicleType = m_CurrentVehicleType,
                DivertType = m_DivertType,
                PathOwnerType = m_PathOwnerType,
                UnspawnedType = m_UnspawnedType,
                WaitingPassengersType = m_WaitingPassengersType,
                RoutePositionType = m_RoutePositionType,
                Lodges = lodges,
                Sites = sites,
                Claims = m_Claims,
                Out = m_NearOut.AsArray(),
                Totals = m_NearTotals,
            };
            JobHandle n;
            try
            {
                n = near.Schedule(JobHandle.CombineDependencies(all, w0, w1));
            }
            catch
            {
                // The TempJob lists would leak. Wait for their fill jobs, free them, and let the caller's catch report the failure.
                JobHandle.CombineDependencies(w0, w1).Complete();
                walkers.Dispose();
                stops.Dispose();
                throw;
            }
            all = n;
            walkers.Dispose(n);
            stops.Dispose(n);
            m_NearDue = false;
            m_NearPasses = 0;
            m_NearInFlight = true;
            m_NearFrame = now;
            m_NearMinute = SkiDayTiming.MinuteOfDay(m_Time.normalizedTime);
        }

        private void ScheduleCensus(ref JobHandle all, uint now)
        {
            // Resize(ClearMemory) zeroes only the elements past the old length (Unity.Collections UnsafeList<T>.Resize, the game's own
            // copy: `length2 < length` leads to MemClear of the new tail). The list is emptied first, so every element starts at 0 and each
            // census counts one hour, not the sum since the load.
            m_Occupants.Clear();
            m_Occupants.Resize(m_Lodges.Length * Occupant.Kinds, NativeArrayOptions.ClearMemory);
            m_Traveling.Clear();
            m_TouristHouseholdType.Update(ref CheckedStateRef);
            m_HouseholdCitizenType.Update(ref CheckedStateRef);
            m_MeetingType.Update(ref CheckedStateRef);
            m_OutsideConnectionLookup.Update(this);
            m_WorkerLookup.Update(this);
            m_AttendingMeetingLookup.Update(this);
            NativeList<ArchetypeChunk> tourists = m_TouristQuery.ToArchetypeChunkListAsync(Allocator.TempJob, out JobHandle c0);
            NativeList<ArchetypeChunk> occupants = m_OccupantQuery.ToArchetypeChunkListAsync(Allocator.TempJob, out JobHandle c1);
            NativeList<ArchetypeChunk> meetings = m_MeetingQuery.ToArchetypeChunkListAsync(Allocator.TempJob, out JobHandle c2);
            var census = new CensusJob
            {
                TouristChunks = tourists,
                OccupantChunks = occupants,
                MeetingChunks = meetings,
                EntityType = m_EntityType,
                TouristHouseholdType = m_TouristHouseholdType,
                HouseholdCitizenType = m_HouseholdCitizenType,
                CurrentBuildingType = m_CurrentBuildingType,
                HouseholdMemberType = m_HouseholdMemberType,
                MeetingType = m_MeetingType,
                CurrentBuildings = m_CurrentBuildingLookup,
                OutsideConnections = m_OutsideConnectionLookup,
                PropertyRenters = m_PropertyRenterLookup,
                AttendingEvents = m_AttendingEventLookup,
                LodgingSeekers = m_LodgingSeekerLookup,
                MovingAways = m_MovingAwayLookup,
                OwnedVehicles = m_OwnedVehicleLookup,
                Workers = m_WorkerLookup,
                Leisures = m_LeisureLookup,
                AttendingMeetings = m_AttendingMeetingLookup,
                TouristHouseholds = m_TouristHouseholdLookup,
                Areas = m_Areas.AsArray(),
                Lodges = m_Lodges.AsArray(),
                AreaOfSign = m_AreaOfSign,
                LodgeIndex = m_LodgeIndex,
                Counts = m_Census,
                Occupants = m_Occupants.AsArray(),
                Traveling = m_Traveling,
            };
            JobHandle c = census.Schedule(JobHandle.CombineDependencies(all, c0, JobHandle.CombineDependencies(c1, c2)));
            all = c;
            tourists.Dispose(c);
            occupants.Dispose(c);
            meetings.Dispose(c);
            m_CensusDue = false;
            m_CensusInFlight = true;
            m_CensusFrame = now;
        }


        /// <summary>Is this pass the synchronous one (once per load, then once per re-arm)? After CostPasses passes with work, it is the
        /// first pass that follows a pass whose candidate walk ran. A night, closed, knobs-off or capped pass has no walk. In a new city
        /// the early passes are NoLodge. After CostWaitPasses more passes with work, it is the next pass anyway. The caller also schedules
        /// the census on it.</summary>
        private bool CostTimedDue()
        {
            if (m_CostLogged || m_CostPasses < Tuning.CostPasses)
                return false;
            return m_LastPassStats[Stat.WalkRan] != 0 || m_CostWait >= Tuning.CostWaitPasses;
        }

        /// <summary>`SkiDays [cost]`, once per load and once per midday re-arm (MaybeRearmCost). Only passes that scheduled ClaimJob count.
        /// The first is left out of mean and max (one-off Mono JIT of Schedule, the rebuild that found the area, 24 climate samples after a
        /// load). On the timed pass Schedule completed the jobs at once and returned <paramref name="jobsMs"/>. <paramref name="costDue"/>
        /// without <paramref name="timed"/> (Options > Diagnostics off): the line is written with no synchronous figure, and the pass counts
        /// as a normal one in the running day cost.</summary>
        private void RecordCost(double ms, bool work, bool costDue, bool timed, double jobsMs, long t0)
        {
            if (work && !timed)
            {
                // The running day cost, before the early return below. The timed
                // pass is left out: its number holds the synchronous wait of the measurement itself.
                m_CityThis.CostSumMs += ms;
                m_CityThis.CostPasses++;
                if (ms > m_CityThis.CostMaxMs)
                {
                    m_CityThis.CostMaxMs = ms;
                    m_CityThis.CostMaxWaitMs = m_OwnWaitMs;
                    m_CityThis.CostMaxMinute = SkiDayTiming.MinuteOfDay(m_Time.normalizedTime); // the clock of the maximum
                }
            }
            if (m_CostLogged || !work)
                return;
            if (!costDue)
            {
                if (!m_CostFirstSkipped)
                {
                    m_CostFirstSkipped = true;
                }
                else if (m_CostPasses < Tuning.CostPasses)
                {
                    m_CostPasses++;
                    m_CostSumMs += ms;
                    if (ms > m_CostMaxMs)
                    {
                        m_CostMaxMs = ms;
                        NoteSlowestSteps(t0);
                    }
                }
                else
                {
                    m_CostWait++;
                }
                return;
            }
            m_CostLogged = true;
            m_CostMeasurements++;
            float t = m_Time.normalizedTime;
            if (t >= 0.5f)
                m_CostArmDay = SkiDayRules.DayKey(m_Time.year, m_Time.normalizedDate, m_Time.daysPerYear);   // today's midday is done
            Mod.Log.Info(Invariant($"SkiDays [cost] main thread per pass: mean {m_CostSumMs / Math.Max(1, m_CostPasses):F3} ms, max {m_CostMaxMs:F3} ms over ") +
                         Invariant($"{m_CostPasses} passes with work; snapshot rebuilds {m_Rebuilds} (mean {m_RebuildSumMs / Math.Max(1L, m_Rebuilds):F3} ms, ") +
                         Invariant($"max {m_RebuildMaxMs:F3} ms); ") + SlowestStepsText() +
                         Invariant($"; last pass: {m_PassStats[Stat.Chunks]} chunks, {m_PassStats[Stat.Walked]} citizens walked, ") +
                         Invariant($"{m_PassStats[Stat.FreshLocals] + m_PassStats[Stat.FreshTourists]} fresh decisions, {m_Claims.Length} ski days tracked; ") +
                         (timed
                             ? Invariant($"one synchronous pass (schedule to complete; also about the longest a game job that writes a type we read waits ") +
                               Invariant($"on a pass frame): {jobsMs:F3} ms; waited first for vanilla jobs {m_CostWaitMs:F3} ms (not ours); ")
                             : "synchronous pass not timed (Options > Diagnostics); ") +
                         HolderCostText() +
                         Invariant($"measurement {m_CostMeasurements} this load, {MonthText(SkiMoneyRules.MonthKey(m_Time.year, m_Time.normalizedDate))} at ") +
                         ClockText(SkiDayTiming.MinuteOfDay(t)));
        }

        /// <summary>Once the previous `[cost]` line is written, re-arm the measurement at the first pass at or after 12:00 of a game day it
        /// has not run on. Midday: claims, scans and lots are busy. The midnight roll is the quietest time. The arming pass itself is not
        /// measured.</summary>
        private void MaybeRearmCost()
        {
            // The midday re-arm is measurement scaffolding behind Options > Diagnostics (off by default). The once-per-load measurement
            // stays.
            if (!SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn)
                return;
            if (!m_CostLogged || !(m_Time.normalizedTime >= 0.5f))
                return;
            int day = SkiDayRules.DayKey(m_Time.year, m_Time.normalizedDate, m_Time.daysPerYear);
            if (day == m_CostArmDay)
                return;
            m_CostLogged = false;
            m_CostPasses = m_CostWait = 0;
            m_CostSumMs = m_CostMaxMs = 0.0;
            Array.Clear(m_CostMaxSteps, 0, m_CostMaxSteps.Length);
            m_CostFirstSkipped = false;
            m_CostArmDay = day;
            m_CostByRearm = true; // a day change before its line writes it partial (CostDayEnd)
        }

        /// <summary>Runs every pass, before the idle returns. A midday-re-armed measurement that has not written its line when the game day
        /// changes is written partial (SkiDayRules.CostDayEnded). So a day with no walk after noon is never silent. m_CostArmDay stays the
        /// re-arm day, so the next noon re-arms. The load's measurement keeps its own rule (its CostWaitPasses fallback guarantees a
        /// line).</summary>
        private void CostDayEnd()
        {
            int day = SkiDayRules.DayKey(m_Time.year, m_Time.normalizedDate, m_Time.daysPerYear);
            if (!SkiDayRules.CostDayEnded(m_CostLogged, m_CostByRearm, m_CostArmDay, day))
                return;
            CostPartialLine("no pass with work since noon", "no walk since noon");
        }

        /// <summary>The per-pass stop for a switched-off trip system ends any `[cost]` measurement that has not written its line (the
        /// load's or a midday re-arm's). After m_Armed = false neither RecordCost nor CostDayEnd runs again this load. So the line is
        /// written skipped or partial here, as CostDayEnd writes a day change.</summary>
        private void CostStopped()
        {
            if (m_CostLogged)
                return;
            string which = m_CostByRearm ? "the midday measurement" : "the load's measurement";
            CostPartialLine($"ski days stopped before {which} ended", $"ski days stopped before {which} ended");
        }

        /// <summary>The skipped (no pass with work) or partial `[cost]` line of a measurement cut short (CostDayEnd, CostStopped). Marks it
        /// logged.</summary>
        private void CostPartialLine(string noWork, string noTimed)
        {
            m_CostLogged = true;
            m_CostMeasurements++;
            string when = Invariant($"measurement {m_CostMeasurements} this load, {MonthText(SkiMoneyRules.MonthKey(m_Time.year, m_Time.normalizedDate))} at ") +
                          ClockText(SkiDayTiming.MinuteOfDay(m_Time.normalizedTime));
            if (m_CostPasses == 0)
            {
                Mod.Log.Info("SkiDays [cost] skipped: " + noWork + "; " + when);
                return;
            }
            var areas = new StringBuilder(64);
            for (int i = 0; i < m_DumpSigns.Count; i++)
            {
                Entity sign = m_DumpSigns[i];
                if (!m_State.TryGetValue(sign, out AreaMemory mem) || !mem.HasPass)
                    continue;
                areas.Append(areas.Length > 0 ? ", " : "").Append(SkiLog.Ent(sign)).Append(' ').Append((SkiDayRules.AreaState)mem.State);
            }
            Mod.Log.Info(Invariant($"SkiDays [cost] main thread per pass: mean {m_CostSumMs / m_CostPasses:F3} ms, max {m_CostMaxMs:F3} ms over {m_CostPasses} ") +
                         "passes with work" + (m_CostPasses < Tuning.CostPasses ? Invariant($" (fewer than {Tuning.CostPasses})") : "") +
                         Invariant($"; snapshot rebuilds {m_Rebuilds} (mean {m_RebuildSumMs / Math.Max(1L, m_Rebuilds):F3} ms, max {m_RebuildMaxMs:F3} ms); ") +
                         "one synchronous pass: skipped: " + noTimed + " (ski areas at the last pass: " + (areas.Length > 0 ? areas.ToString() : "none") +
                         "); " + when);
        }


        /// <summary>Entering idle (once per transition). The folds are flushed first.</summary>
        private void SetIdle()
        {
            if (m_Idle)
                return;
            m_Idle = true;
            m_IdleReason = IdleNoArea;
            FlushLogs(all: true);
            Mod.Log.Info("SkiDays [idle]: no ski area — nothing to send");
        }

        private void ClearIdle()
        {
            m_IdleReason = null;
            if (!m_Idle)
                return;
            m_Idle = false;
            Mod.Log.Info($"SkiDays [idle]: {m_Areas.Length} ski area(s) back");
        }

        /// <summary>The first claim and the first arrival per ski area per load.</summary>
        private void FirstLines(AreaMemory mem, Entity sign, in ClaimOut co, in ResolveOut ro)
        {
            if (co.HasFirst != 0 && !mem.FirstClaimLogged)
            {
                mem.FirstClaimLogged = true;
                Mod.Log.Info(Invariant($"SkiDays [first] ski area {SkiLog.Ent(sign)}") + NameSuffix(sign) +
                             Invariant($": first ski day this load — {KindText(co.FirstKind)} by {ClassText(co.FirstClass)} to lodge {SkiLog.Ent(co.FirstLodge)}, ") +
                             Invariant($"{co.FirstDistM / 1000.0:F1} km, chance {co.FirstChance:F3}"));
            }
            if (ro.HasFirst != 0 && !mem.FirstArrivalLogged)
            {
                mem.FirstArrivalLogged = true;
                Mod.Log.Info(Invariant($"SkiDays [first] ski area {SkiLog.Ent(sign)}") + NameSuffix(sign) +
                             Invariant($": first arrival this load — {KindText(ro.FirstKind)} by {ClassText(ro.FirstClass)} after {ro.FirstHours:F1} game hours"));
            }
        }

        /// <summary>The car track's "cannot reach" turned on, and off: hub row 20 (HubProblemCode.SkiDaysCannotReach), named by the text
        /// the active dictionary holds for it, plus its code. The percentage is the track's faded history (×0.975 per outcome, about the
        /// last 40), the count the outcomes since the load. Folded through m_ReachLog. The row also clears without a line at a load, when a
        /// ski area is dropped at a roll and when ski days are switched off. The `[area]` / `[settings]` lines show those.</summary>
        private void ReachLine(AreaMemory mem, Entity sign, Entity reachLodge, bool on)
        {
            SkiDayRules.ClassTrack car = mem.Tracks[(int)SkiDayRules.TravelClass.Car];
            double total = car.Arrived + car.Failed;
            double pct = total > 0.0 ? 100.0 * car.Arrived / total : 0.0;
            double conf = SkiDayRules.RecentConfidence(SkiDayRules.TravelClass.Car, car);
            int window = (int)Math.Round(1.0 / (1.0 - SkiDayRules.TrackKeep));
            m_ReachLog.Offer(
                  Invariant($"ski area {SkiLog.Ent(sign)}") + NameSuffix(sign) +
                  Invariant($": recent car ski days arrived {pct:F0} % (weighted over about the last {window}; {car.Resolved} resolved this load; ") +
                  Invariant($"confidence {conf:F2}, on below {SkiDayRules.CannotReachBelow:F2}, off from {SkiDayRules.CannotReachClearAt:F2}; most failures: lodge ") +
                  (reachLodge == Entity.Null ? "-" : SkiLog.Ent(reachLodge)) + ") — hub row \"" + ReachRowText() + "\" (SkiDaysCannotReach) " + (on ? "on" : "off") +
                  Invariant($"; failed causes (faded) no route {car.CauseNoRoute:F1}, stuck {car.CauseStuck:F1}, never left {car.CauseNeverLeft:F1}, ") +
                  Invariant($"out of time {car.CauseOutOfTime:F1} of {car.Failed:F1}: tip {SkiDayRules.DominantCause(car)}"));
        }

        /// <summary>The hub row's text as the active dictionary holds it (the SkiResortStatsSystem.Lookup precedent). "?" when no
        /// dictionary is loaded. Main thread (ApplyPass).</summary>
        private static string ReachRowText()
        {
            var dictionary = Game.SceneFlow.GameManager.instance?.localizationManager?.activeDictionary;
            return dictionary != null && dictionary.TryGetValue(ReachRowKey, out string text) && !string.IsNullOrEmpty(text) ? text : "?";
        }

        private const string ReachRowKey = "SkiResort.Hub.PROBLEM[SkiDaysCannotReach]";

        /// <summary>An area state change. Full has its own line. OutOfHours reads as the state before it (SkiDayRules.AreaLogKey: the claim
        /// window closing on a full hill is not "room again"). Written only when the key changes. A flicker between Full and Open at the
        /// cap folds through m_AreaLog. <paramref name="onHill"/> = this area's claims on the way and on site.</summary>
        private void StateLine(AreaMemory mem, Entity sign, SkiDayRules.AreaState state, int onHill, int capacity, SkiDayLimit limit, int minute)
        {
            byte key = SkiDayRules.AreaLogKey(state, mem.StateKey);
            if (key == mem.StateKey)
                return;
            mem.StateKey = key;
            string text;
            switch (key)
            {
                case SkiDayRules.LogKeyWaiting:
                    text = "waiting for its first score";
                    break;
                case SkiDayRules.LogKeyNoEfficiency:
                    text = "closed — Welcome Sign efficiency 0 %";
                    break;
                case SkiDayRules.LogKeyNoOpenRun:
                    text = "closed — no counted run";
                    break;
                case SkiDayRules.LogKeyNoLodge:
                    text = "closed — no ski-day lodge";
                    break;
                case SkiDayRules.LogKeyCutOff:
                    text = "cut off — avalanche debris on its road, no new ski days until a road crew clears it";
                    break;
                case SkiDayRules.LogKeyFull:
                    text = Invariant($"full at {ClockText(minute)} — {onHill} on the way or on site, capacity {capacity} ({limit}); ") +
                           "no new ski days until there is room";
                    break;
                default:   // Open (and OutOfHours after Open)
                    text = "open for ski days";
                    break;
            }
            m_AreaLog.Offer($"ski area {SkiLog.Ent(sign)}{NameSuffix(sign)}: {text}");
        }

        /// <summary>One line per closure edge per area (ClosingEdgeOf: 1 no counted run, 2 the night run closed), with that pass's pulls
        /// (ResolveOut.Pulled, the last PulledTo). Written directly, NOT through the `[area]` window: StateLine offers the NoOpenRun /
        /// NoEfficiency `[area]` line on the same pass. Two areas closing inside one 10 s window (a thaw is city-wide) would keep only the
        /// last text, which loses the once-per-edge pulled count. Volume is bounded without a window: each edge needs the hill (or the
        /// night run) seen open again first (HillOpenSeen / NightOpenSeen). HH:MM = the clock at PulledTo. The text "the clock jumped this
        /// pass" appears when the hour step was neither 0 nor 1 (a developer time jump moves every closing frame, and a pull it fires is
        /// accepted and named).</summary>
        private void ClosingLine(Entity sign, byte edge, in ResolveOut ro, int minute, uint nowFrame)
        {
            string why = edge == 2 ? "the night run closed" : "no counted run";
            string head = $"SkiDays [closing] ski area {SkiLog.Ent(sign)}{NameSuffix(sign)}: the hill closed early ({why}); ";
            string tail = "later arrivals today are pulled in when they arrive" + (m_HourStep != 0 && m_HourStep != 1 ? "; the clock jumped this pass" : "");
            string body = ro.Pulled > 0
                ? Invariant($"{ro.Pulled} guest(s) on site now leave by {ClockText(SkiDayTiming.ClockMinuteAfter(minute, nowFrame, ro.PulledTo))} (deadline pulled ") +
                  Invariant($"in to the closing, at least {SkiDayTiming.HoursFor(SkiDayTiming.OnSiteGraceFrames):F0} h from now; Leisure.m_LastPossibleFrame lowered); ")
                : "no guest on site to pull in; ";
            Mod.Log.Info(head + body + tail);
        }

        /// <summary>The area's set of (lodge, verdict) changed (the first pass always writes it).</summary>
        private void LodgesLine(AreaMemory mem, Entity sign, in AreaJob aj)
        {
            int start = Math.Max(0, aj.LodgeStart), end = Math.Min(aj.LodgeStart + aj.LodgeCount, m_DumpLodges.Count);
            // The same set in another order is no change (the job lists lodges in chunk order).
            bool same = mem.LodgesLogged && mem.LodgeVerdicts.Count == end - start;
            for (int li = start; same && li < end; li++)
            {
                bool found = false;
                for (int k = 0; k < mem.LodgeVerdicts.Count && !found; k++)
                    found = mem.LodgeVerdicts[k].Lodge == m_DumpLodges[li].Lodge && mem.LodgeVerdicts[k].Reject == m_DumpLodges[li].Reject;
                same = found;
            }
            if (same)
                return;
            mem.LodgesLogged = true;
            mem.LodgeVerdicts.Clear();
            var order = new List<DumpLodge>(Math.Max(0, end - start));   // listed by entity index, so a reorder never reads as a change
            for (int li = start; li < end; li++)
                order.Add(m_DumpLodges[li]);
            order.Sort((x, y) => x.Lodge.Index.CompareTo(y.Lodge.Index));
            // A passing mountain lodge holds skiers but is not a ski-day (target) lodge. It is listed apart, and a tier other than the
            // A-frame is named. An A-frame-only area writes the single-tier text.
            int targets = 0, mountain = 0;
            var sb = new StringBuilder(160);
            var mountainText = new StringBuilder(0);
            foreach (DumpLodge dl in order)
            {
                mem.LodgeVerdicts.Add(new LodgeVerdict { Lodge = dl.Lodge, Reject = dl.Reject });
                if (dl.Reject != (byte)SkiDayRules.LodgeReject.None)
                    continue;
                StringBuilder into = dl.NoRoadNeeded ? mountainText : sb;
                if (dl.NoRoadNeeded)
                    mountain++;
                else
                    targets++;
                into.Append(' ').Append(SkiLog.Ent(dl.Lodge));
                if (dl.LodgeIndex > 0)
                    into.Append(' ').Append(TierOf(dl.LodgeIndex));
            }
            string text = $"ski area {SkiLog.Ent(sign)}{NameSuffix(sign)}: {targets} ski-day lodge(s){sb}" +
                          (mountain > 0 ? $"; {mountain} mountain or off-road lodge(s) holding skiers, not a ski-day target:{mountainText}" : "") +
                          $"; not used: {end - start - targets - mountain}";
            sb.Clear();
            foreach (DumpLodge dl in order)
            {
                if (dl.Reject == (byte)SkiDayRules.LodgeReject.None)
                    continue;
                sb.Append(dl.IsDepot ? "; Ski Bus Stop " : "; lodge ").Append(SkiLog.Ent(dl.Lodge)).Append(' ').Append((SkiDayRules.LodgeReject)dl.Reject);
                if (dl.Reject == (byte)SkiDayRules.LodgeReject.NoLeisureTag) // counted in capacity, never claimed
                    sb.Append(" (leisure tag removed, e.g. a Tourism Overhaul gate; still counted in capacity if nothing else fails)");
                if (dl.Reject == (byte)SkiDayRules.LodgeReject.NotSlopeside)
                    sb.Append(" (").Append(MetresText(dl.NearestM)).Append(" m)");
            }
            m_LodgesLog.Offer(text + sb);
        }

        /// <summary>A settings change (folded: a slider drag writes one line per value otherwise).</summary>
        private void SettingsLine(SkiDayRules.Knobs k)
        {
            m_SettingsLog.Offer($"locals {k.LocalsPct}%, tourists {k.TouristsPct}%, reach {k.ReachKm} km, " +
                                $"powder pull {k.PowderPct}%, default ticket {m_Ticket.PriceText} (each area's own prices: the ticket system's DUMP)");
        }

        /// <summary>The trailing fold summaries (on the pass: silence impossible), or every waiting fold
        /// (<paramref name="all"/>: OnGamePreload, OnDestroy, before an idle line).</summary>
        private void FlushLogs(bool all)
        {
            if (all)
                FoldedLog.FlushAll(m_Logs);
            else
                FoldedLog.TickAll(m_Logs);
        }


        private void AppendDumpBody(StringBuilder sb)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            string recent = !m_LastPassKnown ? "n/a"
                : SkiDayTiming.RecentBehaviorSlice(m_LastPassFrame, m_BehaviorInterval, m_BehaviorOffset, out uint _) ? "every pass" : "never";
            // The trip systems, "tracked" = on the way + on site + visit over + expired and watched + followed after leaving + sent this
            // pass exactly (ClaimJob appends this pass's claims after ResolveJob counted its buckets). The count "reached the lodge without
            // Leisure" counts only citizens that still exist. They are booked as arrivals, visit ended "removed (on arrival)" (a deleted
            // citizen in the lodge stays a failure).
            sb.Append("  Ski days: armed ").Append(m_Armed).Append(", disabled ").Append(m_Disabled)
              .Append(", interval ").Append(m_LeisureInterval).Append(" (TripNeededSystem ").Append(m_TripInterval)
              .Append(", CitizenBehaviorSystem ").Append(m_BehaviorInterval).Append('+').Append(m_BehaviorOffset)
              .Append(", recent CBS slice skipped ").Append(recent)
              .Append("; trip systems ").Append(SkiTripSystems.Short(m_TripFound, m_TripOn, SkiOtherMods.TripPlannerMask))
              .Append(m_TripChanges > 0 ? ", changed " + m_TripChanges.ToString(ic) + " times during play" : "")
              .Append("), passes ").Append(m_PassesLoad)
              .Append(" (walked ").Append(m_WalkPassesLoad).Append("), month ")
              .Append(m_Month.Key == SkiDayRules.NoMonth ? "none" : MonthText(m_Month.Key)).Append(SinceText())
              .Append(", last month ").Append(m_Month.LastKnown ? (m_Month.LastSinceLoad ? "known (partial)" : "known (full)") : "unknown")
              .Append("; tracked ").Append(m_TrackedLast).Append(" (on the way ").Append(m_OnTheWayLast).Append(", on site ").Append(m_OnSiteLast)
              .Append(", visit over ").Append(m_LeavingLast).Append(", expired and watched ").Append(m_WatchingLast)
              .Append(", followed after leaving ").Append(m_FollowingLast).Append(", sent this pass ").Append(m_SentLast)
              .Append("); this load: ski days ").Append(m_LoadSent).Append(" (cars enqueued ").Append(m_LoadCars).Append("), arrived ").Append(m_LoadArrived)
              .Append(", gone ").Append(m_LoadGone).Append(", retargeted ").Append(m_LoadRetargeted).Append(" (").Append(m_LoadRetargetedAtOrigin)
              .Append(" at the origin), expired ").Append(m_LoadExpired).Append(", left ").Append(m_LoadLeft)
              .Append(", reached the lodge without Leisure ").Append(m_LoadArrivedNoLeisure).Append(" (booked as arrivals), orphaned ").Append(m_LoadOrphaned)
              .Append("; snapshot rebuilds ").Append(m_Rebuilds).Append(", site runs ").Append(m_SiteJobs)
              .Append(", pass cost today: ").Append(m_CityThis.CostPasses > 0
                  ? Invariant($"mean {m_CityThis.CostSumMs / m_CityThis.CostPasses:F3} ms, max {m_CityThis.CostMaxMs:F3} ms at {ClockText(m_CityThis.CostMaxMinute)} ") +
                    Invariant($"over {m_CityThis.CostPasses} passes")
                  : "no pass with work yet")
              .Append("; last ledger check: ").Append(m_LastLedgerCheck ?? "none yet")
              .Append("; idle '").Append(m_IdleReason ?? "").Append("'\n");

            int wet = 0;
            float min = float.PositiveInfinity, max = float.NegativeInfinity;
            for (int k = 0; k < SkiDayRules.SnowHourSamples; k++)
            {
                if (m_Precip[k] >= SkiDayRules.SnowPrecipMin)
                    wet++;
                min = Math.Min(min, m_Ambient[k]);
                max = Math.Max(max, m_Ambient[k]);
            }
            sb.Append("  Ski days climate: hour ").Append(m_HourKey).Append(", ring ").Append(m_RingValid ? "valid" : "invalid")
              .Append(", precipitation >= 0.1 in ").Append(m_RingValid ? wet : 0).Append(" of 24 h, ambient ")
              .Append(m_RingValid ? min.ToString("F1", ic) : "-").Append("..").Append(m_RingValid ? max.ToString("F1", ic) : "-")
              .Append(" C at ").Append(m_BaseHeight.ToString("F0", ic)).Append(" m, lapse ").Append(m_Lapse.ToString(ic))
              .Append(" C/m, freezing ").Append(m_Freezing.ToString("F1", ic)).Append(" C\n");

            if (!m_CensusKnown)
            {
                sb.Append("  Ski days tourists: no census yet\n");
            }
            else
            {
                int[] c = m_CensusLast;
                sb.Append("  Ski days tourists (").Append(CensusAgeH().ToString("F1", ic)).Append(" game h ago): parties ").Append(c[Census.Parties])
                  .Append(", people ").Append(c[Census.People]).Append(", at a map-edge connection ").Append(c[Census.AtEdge])
                  .Append(", with a hotel ").Append(c[Census.Hotel]).Append(" (in it now ").Append(c[Census.InHotel]).Append("), other lodging ")
                  .Append(c[Census.OtherLodging]).Append(", no hotel ").Append(c[Census.NoHotel]).Append(", on an outing ").Append(c[Census.OutingUsed])
                  .Append(", with a car ").Append(c[Census.WithCar]).Append(", lodging seekers ").Append(c[Census.LodgingSeekers])
                  .Append(", moving away ").Append(c[Census.MovingAway]).Append('\n');
            }

            int[] s = m_LastPassStats;
            sb.Append("  Ski days last pass (frame ").Append(m_LastPassKnown ? m_LastPassFrame.ToString(ic) : "-").Append("): chunks ").Append(s[Stat.Chunks])
              .Append(" (skipped LS ").Append(s[Stat.SkippedLeisure]).Append(", CBS ").Append(s[Stat.SkippedBehavior]).Append("), walked ").Append(s[Stat.Walked]).Append(" (out of reach, skipped ").Append(s[Stat.OutOfReach]).Append(")")
              .Append("; rejects NotDeciding ").Append(s[Stat.RejectBase + 1]).Append(" Busy ").Append(s[Stat.RejectBase + 2])
              .Append(" Ill ").Append(s[Stat.RejectBase + 3]).Append(" TripsPending ").Append(s[Stat.RejectBase + 4])
              .Append(" NotInBuilding ").Append(s[Stat.RejectBase + 5]).Append(" HouseholdExcluded ").Append(s[Stat.RejectBase + 6])
              .Append(" NotAtHome ").Append(s[Stat.RejectBase + 7]).Append(" OnOuting ").Append(s[Stat.RejectBase + 8])
              .Append("; shopping ").Append(s[Stat.ShoppingNeed]).Append(", leaving today ").Append(s[Stat.LeavingToday])
              .Append("; fresh locals ").Append(s[Stat.FreshLocals]).Append(" tourists ").Append(s[Stat.FreshTourists])
              .Append(" (with a car ").Append(s[Stat.FreshWithCar]).Append("); ski days ").Append(s[Stat.Claimed]).Append('\n');

            for (int a = 0; a < m_DumpSigns.Count; a++)
            {
                Entity sign = m_DumpSigns[a];
                if (!m_State.TryGetValue(sign, out AreaMemory mem) || !mem.HasPass)
                    continue;
                SkiDayRules.ClassTrack tw = mem.Tracks[(int)SkiDayRules.TravelClass.Walk];
                SkiDayRules.ClassTrack tc = mem.Tracks[(int)SkiDayRules.TravelClass.Car];
                SkiDayRules.ClassTrack tn = mem.Tracks[(int)SkiDayRules.TravelClass.NoCarFar];
                sb.Append("    ski area ").Append(SkiLog.Ent(sign)).Append(NameSuffix(sign)).Append(": state ").Append((SkiDayRules.AreaState)mem.State)
                  .Append(", A ").Append(mem.Attraction).Append(", open share ").Append(mem.OpenShare.ToString("F2", ic))
                  .Append(", powder ").Append(double.IsNaN(mem.Powder) ? "-" : mem.Powder.ToString("F2", ic))
                  .Append(" (").Append(mem.SnowHours >= 0 ? mem.SnowHours.ToString(ic) : "-").Append(" h, top ")
                  .Append(mem.TopKnown ? mem.TopM.ToString("F0", ic) : "-").Append(" m), claim hours ").Append(mem.ClaimHours ? "y" : "n")
                  .Append(" until ").Append(HourText(SkiDayRules.CloseHourOf(mem.NightRunOpen, Daylight.DayClose)))
                  .Append(", capacity ").Append(mem.Capacity).Append(" (").Append((SkiDayLimit)mem.Limit).Append(": runs ")
                  // The ski-day (target) lodges and the lodges' per-tier capacity. The price tolerance and the school factor of the chance.
                  .Append(mem.RunsCapacity.ToString("F0", ic)).Append(", lodges ").Append(mem.TargetLodges).Append(" ski-day, ")
                  .Append(mem.LodgeCapacity).Append(" skiers a day by tier (A-frame ").Append(SkiDayRules.LodgeSkiersPerDay.ToString("F0", ic))
                  .Append(")), price tolerance ").Append(mem.PriceTolerance).Append(", school x").Append(mem.SchoolFactor.ToString("0.##", ic))
                  .Append(", grooming x").Append(mem.GroomFactor.ToString("0.###", ic))
                  .Append(", goals x").Append(mem.WordOfMouth.ToString("0.##", ic)).Append(", stars x").Append(mem.StarDraw.ToString("0.##", ic))
                  .Append(", on the way ").Append(mem.OnTheWay)
                  .Append(" (not left home ").Append(mem.NotLeft).Append(", at the door ").Append(mem.AtDoor).Append(", riding ").Append(mem.Riding)
                  .Append("), on site ").Append(mem.OnSite)
                  .Append(", visit over and still inside ").Append(mem.Leaving).Append(", expired and watched ").Append(mem.Watching)
                  .Append(", followed after leaving ").Append(mem.Following)
                  .Append("; this month sent ").Append(mem.This.Sent).Append(" arrived ").Append(mem.This.Arrived)
                  .Append(", arrived after the hill closed ").Append(mem.This.ArrivedHillClosed)
                  .Append("; confidence walk ").Append(SkiDayRules.Confidence(SkiDayRules.TravelClass.Walk, tw).ToString("F2", ic))
                  .Append(" car ").Append(SkiDayRules.Confidence(SkiDayRules.TravelClass.Car, tc).ToString("F2", ic))
                  .Append(" no car ").Append(SkiDayRules.Confidence(SkiDayRules.TravelClass.NoCarFar, tn).ToString("F2", ic))
                  .Append(" (car resolved ").Append(tc.Resolved).Append(", cannot reach ").Append(tc.CannotReachShown ? "y" : "n")
                  .Append("); speeds walk ").Append(tw.SpeedKmPerHour.ToString("F2", ic)).Append(" car ").Append(tc.SpeedKmPerHour.ToString("F2", ic))
                  .Append(" no car ").Append(tn.SpeedKmPerHour.ToString("F2", ic))
                  .Append(" (arrivals alone); trip times expected walk ").Append(TripText(tw)).Append(", car ").Append(TripText(tc))
                  .Append(", no car ").Append(TripText(tn))
                  .Append("; outings on the way ");
                if (m_CensusKnown)
                {
                    sb.Append(mem.OutingsOnTheWay).Append(", oldest ").Append(mem.OldestOutingH.ToString("F1", ic)).Append(" game h (census ")
                      .Append(CensusAgeH().ToString("F1", ic)).Append(" h ago; ages count from the first census after the load)");
                }
                else
                {
                    sb.Append("? (no census yet)");
                }
                if (mem.PowderYearLogged == int.MinValue)
                    sb.Append("; powder year not computed yet\n");
                else
                    sb.Append("; powder year ").Append(MonthList(mem.PowderYearMarks)).Append(" (top ").Append(mem.PowderYearTopM.ToString("F0", ic))
                      .Append(" m, ").Append(mem.PowderYearWhen).Append(")\n");
                // This month's measure lines and its failures by place, residents / tourists. Last month's too, so a roll does not lose the
                // split
                string[] parts = MeasureParts(mem, mem.This, mem.MThis, mem.HThis, mem.CThis, m_LeisureInterval, m_TripKnobs);
                if (parts == null)
                {
                    sb.Append("      measure this month: nothing measured\n");
                }
                else
                {
                    for (int p = 0; p < parts.Length; p++)
                    {
                        if (parts[p].Length > 0)
                            sb.Append("      measure this month, ").Append(s_MeasurePartWords[p]).Append(": ").Append(parts[p]).Append('\n');
                    }
                }
                sb.Append("      failures this month by place, resident / tourist: ").Append(FailPlacesText(mem.MThis)).Append('\n');
                if (m_Month.LastKnown)
                    sb.Append("      failures last month by place, resident / tourist: ").Append(FailPlacesText(mem.MLast)).Append('\n');

                for (int li = 0; li < m_DumpLodges.Count; li++)
                {
                    DumpLodge dl = m_DumpLodges[li];
                    if (dl.Area != a)
                        continue;
                    m_CarFailsByLodge.TryGetValue(dl.Lodge, out int fails);
                    sb.Append(dl.IsDepot ? "      Ski Bus Stop " : "      lodge ").Append(SkiLog.Ent(dl.Lodge)).Append(": ").Append((SkiDayRules.LodgeReject)dl.Reject)
                      .Append(dl.Reject == (byte)SkiDayRules.LodgeReject.NoLeisureTag ? " (gated by Tourism Overhaul? leisure tag removed)" : "")
                      .Append(", ").Append(dl.IsDepot ? "no tier" : TierOf(dl.LodgeIndex)).Append(' ').Append(dl.Capacity).Append(" a day")
                      .Append(dl.NoRoadNeeded ? ", mountain or off-road (not a ski-day target)" : "")
                      .Append(", nearest run or station ").Append(MetresText(dl.NearestM)).Append(" m, xz (")
                      .Append(dl.HasPosition ? dl.Xz.x.ToString("F0", ic) : "-").Append(", ").Append(dl.HasPosition ? dl.Xz.y.ToString("F0", ic) : "-")
                      .Append("), car failures ").Append(fails).Append(", parking ")
                      .Append(dl.ParkingKnown && dl.ParkingDone ? dl.CarSpaces.ToString(ic) : "?").Append("; occupants ");
                    if (m_OccupantsByLodge.TryGetValue(dl.Lodge, out Occupants o))
                    {
                        sb.Append(o.Workers + o.Residents + o.Tourists + o.OutingMembers + o.Other).Append(": workers ").Append(o.Workers)
                          .Append(", residents on leisure ").Append(o.Residents).Append(", tourists on leisure ").Append(o.Tourists)
                          .Append(", outing members ").Append(o.OutingMembers).Append(", other ").Append(o.Other).Append('\n');
                    }
                    else
                    {
                        sb.Append("? (no census of this lodge yet)\n");
                    }
                    AppendNearLodge(sb, dl.Lodge);
                }
            }
            AppendRing(sb);
        }

        /// <summary>One lodge's last walker scan, 8 spaces in, after its occupants line: walkers within SkiDayTiming.NearLodgeM by kind,
        /// the ski-day guests among them, the wait so far, the game's per-stop waiting count (taxi stands carry no Game.Routes.Position,
        /// so the scan cannot see them) and this hour's most.</summary>
        private void AppendNearLodge(StringBuilder sb, Entity lodge)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            string head = Invariant($"        walkers within {SkiDayTiming.NearLodgeM:F0} m");
            if (!m_NearKnown || !m_NearByLodge.TryGetValue(lodge, out NearCopy nc))
            {
                sb.Append(head).Append(": no scan yet\n");
                return;
            }
            NearOut o = nc.Out;
            if (o.HasPosition == 0)
            {
                sb.Append(head).Append(": the lodge has no position\n");
                return;
            }
            sb.Append(head).Append(" (scan of ").Append(nc.Scanned).Append(" walkers ")
              .Append(SkiDayTiming.HoursFor(m_Simulation.frameIndex - nc.Frame).ToString("F2", ic)).Append(" h ago, ").Append(ClockText(nc.Minute))
              .Append("): ").Append(o.Walkers).Append(" (waiting for transport ").Append(o.Waiting).Append(", failed path ").Append(o.FailedPath)
              .Append(", hanging around ").Append(o.Hangaround).Append(", walking ").Append(WalkingOf(o)).Append("; not drawn ").Append(o.NotDrawn)
              .Append("); ski-day guests ").Append(o.Ours).Append(" (waiting ").Append(o.OursWaiting).Append(", of them followed after leaving ")
              .Append(o.OursWaitingFollowed).Append("; failed path ").Append(o.OursFailed).Append("); ").Append(WaitText(o, true))
              .Append("; the game's waiting count ").Append(o.StopCount).Append(" at ").Append(o.StopPoints)
              .Append(Invariant($" line stop point(s) within {SkiDayTiming.NearLodgeM:F0} m (one per line per stop; taxi stands not seen), nearest line stop "))
              .Append(NearestStopText(o.NearestStopM)).Append("; this hour ");
            if (m_NearHour.TryGetValue(lodge, out NearHour h) && h.Scans > 0)
                sb.Append("most ").Append(h.MostWalkers).Append(" at ").Append(ClockText(h.MostMinute)).Append('\n');
            else
                sb.Append("no scan yet\n");
        }

        private void AppendRing(StringBuilder sb)
        {
            int n = Math.Min(m_RingCopyTotal, m_RingCopy.Length);
            if (n <= 0)
            {
                sb.Append("  Ski days last ended ski days: none yet\n");
                return;
            }
            sb.Append("  Ski days last ").Append(n).Append(" ended ski days (newest first; +h = game hours after the claim; \"home\" = home or hotel; ")
              .Append("\"then …\" = the first hour after leaving the lodge; ").Append(m_RingCopyTotal).Append(" this load):\n");
            for (int k = 0; k < n; k++)
            {
                int slot = ((m_RingCopyNext - 1 - k) % m_RingCopy.Length + m_RingCopy.Length) % m_RingCopy.Length;
                sb.Append("    ").Append(RecordText(m_RingCopy[slot])).Append('\n');
            }
        }

        /// <summary>RecordText's 255 sentinel ("not read" / "none" / "n/a" in ClaimRecord's byte fields).</summary>
        private const byte RecordNone = 255;
        /// <summary>ClaimRecord.EndLive bits: the game's work-time and bedtime checks were true at the visit end.</summary>
        private const byte EndLiveWork = 1, EndLiveBed = 2;

        /// <summary>One ended ski day: who, how far, when claimed and the deadline's bound, departure, rides, closest approach, markers,
        /// then the outcome with its place, why, visit end and exit, or the late watch. Also "pulled in", the door wait, "under 0.5 km"
        /// only for claims over 0.5 km, why the Leisure went and the game's clock checks at the visit end, a no-purpose exit's place when
        /// not followed, and the first hour after leaving.</summary>
        private string RecordText(in ClaimRecord r)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            var sb = new StringBuilder(320);
            sb.Append(SkiLog.Ent(r.Citizen)).Append(' ').Append(KindText(r.Kind)).Append(" by ").Append(ClassText(r.Class)).Append(' ')
              .Append((r.DistanceM / 1000.0).ToString("F1", ic)).Append(" km, claimed ").Append(ClockText(r.ClaimMinute))
              .Append(" (deadline ").Append(ClockText(SkiDayTiming.ClockMinuteAfter(r.ClaimMinute, r.ClaimFrame, r.Deadline)))
              .Append((r.Flags & SkiDayTiming.FlagDeadlineIsClosing) != 0 ? ", lifts closing" : ", own deadline")
              .Append((r.Flags2 & SkiDayTiming.Flag2DeadlinePulled) != 0 ? ", pulled in" : "").Append("): ");
            bool departed = (r.Flags & SkiDayTiming.FlagDeparted) != 0;
            sb.Append(departed ? "left home " + PlusH(r, r.DepartFrame) : "did not leave home");
            // The door wait (MoveFrame = the first pass the walker carried no Divert{PathFailed}, 0 = never seen)
            if (departed && r.MoveFrame != 0u && (int)(r.MoveFrame - r.DepartFrame) > 0)
                sb.Append(", waited at the door until ").Append(PlusH(r, r.MoveFrame));
            else if (departed && r.MoveFrame == 0u && r.Outcome != 0)
                sb.Append(", never moved off");
            if ((r.Flags & SkiDayTiming.FlagRode) != 0)
            {
                sb.Append(", rode ").Append(HoursAfter(r, r.RideFirstFrame)).Append(" to ").Append(PlusH(r, r.RideLastFrame)).Append(" (")
                  .Append(LegsText(r.Legs, r.Kinds)).Append("; seen in it ")
                  .Append(SkiDayTiming.HoursFor((uint)((long)r.RidePasses * m_LeisureInterval)).ToString("F1", ic)).Append(" h)");
            }
            else if (departed)
            {
                sb.Append(", never rode");
            }
            if (r.ClosestM < float.PositiveInfinity)
            {
                sb.Append(", closest ").Append((r.ClosestM / 1000.0).ToString("F1", ic)).Append(" km");
                if (SkiDayTiming.ShowNear500(r.DistanceM, r.Near500Frame)) // only for a claim over 0.5 km
                    sb.Append(" (under 0.5 km at ").Append(PlusH(r, r.Near500Frame)).Append(')');
            }
            string markers = MarkersOf(r);
            if (markers.Length > 0)
                sb.Append(", markers ").Append(markers);
            switch (r.Outcome)
            {
                case 0:   // arrived, visit ended, out
                    sb.Append(", arrived ").Append(PlusH(r, r.ArrivalFrame)).Append(" (")
                      .Append(ClockText(SkiDayTiming.ClockMinuteAfter(r.ClaimMinute, r.ClaimFrame, r.ArrivalFrame))).Append("), visit ended ")
                      .Append(PlusH(r, r.EndFrame)).Append(" ["); // no nested parentheses
                    VisitEndText(sb, r);
                    sb.Append(']');
                    if (r.Exit == (byte)SkiDayTiming.ExitWay.StillInside)
                    {
                        sb.Append(", still inside ").Append(PlusH(r, r.ExitFrame));
                    }
                    else
                    {
                        sb.Append(", out ").Append(PlusH(r, r.ExitFrame)).Append(" (").Append(Word(s_ExitWords, r.Exit));
                        // The place of a no-purpose exit only when the guest was not followed
                        // (a follow says where the guest ended up in its own words)
                        if (r.Exit == (byte)SkiDayTiming.ExitWay.NoPurpose && (r.FollowFlags & SkiDayTiming.FollowFlagFollowed) == 0 &&
                            r.ExitAt < SkiDayTiming.NoPurposeAtCount)
                            sb.Append("; ").Append(Word(s_NoPurposeAtWords, r.ExitAt));
                        sb.Append(')');
                        FollowSuffix(sb, r);
                    }
                    break;
                case 3:   // expired, then the late watch
                    sb.Append(", expired ").Append(PlusH(r, r.EndFrame)).Append(" (").Append(Word(s_PlaceWords, r.Place)).Append("), after expiring ");
                    if (r.LateResult == (byte)SkiDayTiming.LateResult.NotWithin6h)
                        sb.Append("still not there when the 6 h watch ended (").Append(PlusH(r, r.ExitFrame)).Append(')');
                    else
                        sb.Append(Word(s_LateWords, r.LateResult)).Append(' ').Append(PlusH(r, r.ExitFrame));
                    break;
                default:  // gone or retargeted
                    sb.Append(", ").Append(r.Outcome == 1 ? "gone " : "retargeted ").Append(PlusH(r, r.EndFrame)).Append(" at ")
                      .Append(ClockText(SkiDayTiming.ClockMinuteAfter(r.ClaimMinute, r.ClaimFrame, r.EndFrame))).Append(" (")
                      .Append(Word(s_PlaceWords, r.Place)).Append("; why ").Append(Word(s_WhyWords, r.GoneWhy)).Append(')');
                    break;
            }
            sb.Append("; ski area ").Append(SkiLog.Ent(r.Sign));
            return sb.ToString();
        }

        /// <summary>"{cause}{: why}{ (move reason)}{; work time now}{; bedtime now}" — the why when the
        /// recorder read one (RemoveWhy &lt; RemoveWhyCount: need met, removed by the game, removed on arrival), the household's
        /// MoveAwayReason for moving away or the hotel money check, and the game's own clock checks at the visit end.</summary>
        private static void VisitEndText(StringBuilder sb, in ClaimRecord r)
        {
            sb.Append(Word(s_EndCauseWords, r.EndCause));
            if (r.RemoveWhy < SkiDayTiming.RemoveWhyCount)
            {
                sb.Append(": ").Append(Word(s_RemoveWhyWords, r.RemoveWhy));
                if ((r.RemoveWhy == (byte)SkiDayTiming.RemoveWhy.MovingAway || r.RemoveWhy == (byte)SkiDayTiming.RemoveWhy.MoneyCheck) &&
                    r.MoveReason != RecordNone)
                    sb.Append(" (").Append(Word(s_MoveReasonWords, r.MoveReason)).Append(')');
            }
            if ((r.EndLive & EndLiveWork) != 0)
                sb.Append("; work time now");
            if ((r.EndLive & EndLiveBed) != 0)
                sb.Append("; bedtime now");
        }

        /// <summary>The first hour after leaving the lodge, for exits followed (going home, no trip purpose, moving away) or skipped at the
        /// cap. Nothing for other exits. "in X h" counts from leaving the lodge. "placed … at once" = the game's placement seen at the
        /// first sample (SkiDayTiming.PlacedNow).</summary>
        private void FollowSuffix(StringBuilder sb, in ClaimRecord r)
        {
            byte ff = r.FollowFlags;
            if ((ff & SkiDayTiming.FollowFlagNotFollowedCap) != 0)
            {
                sb.Append(Invariant($"; not followed ({Tuning.FollowCap} already followed)"));
                return;
            }
            if ((ff & SkiDayTiming.FollowFlagFollowed) == 0)
                return;
            bool placed = (ff & SkiDayTiming.FollowFlagPlaced) != 0, atOnce = (ff & SkiDayTiming.FollowFlagAtOnce) != 0;
            string inH = " in " + SkiDayTiming.HoursFor(r.FollowEndFrame - r.ExitFrame).ToString("F1", CultureInfo.InvariantCulture) + " h ";
            switch ((SkiDayTiming.FollowResult)r.FollowResult)
            {
                case SkiDayTiming.FollowResult.Home:
                    if (placed && atOnce)
                        sb.Append("; then placed home at once");
                    else
                        sb.Append(placed ? "; then placed home" : "; then home").Append(inH).Append(FollowDetail(r));
                    break;
                case SkiDayTiming.FollowResult.MapExit:
                    if (placed && atOnce)
                        sb.Append("; then placed at the map exit at once");
                    else
                        sb.Append(placed ? "; then placed at the map exit" : "; then at the map exit").Append(inH).Append(FollowDetail(r));
                    break;
                case SkiDayTiming.FollowResult.OtherBuilding:
                    if (placed && atOnce)
                        sb.Append("; then placed in another building at once");
                    else
                        sb.Append(placed ? "; then placed in another building" : "; then into another building").Append(inH).Append(FollowDetail(r));
                    break;
                case SkiDayTiming.FollowResult.BackInLodge:
                    sb.Append("; then back in the lodge").Append(inH).Append(FollowDetail(r));
                    break;
                case SkiDayTiming.FollowResult.Deleted:
                    sb.Append("; then deleted").Append(inH).Append(FollowDetail(r));
                    break;
                case SkiDayTiming.FollowResult.StillOut:
                    sb.Append(Invariant($"; then still out after {SkiDayTiming.HoursFor(SkiDayTiming.FollowWatchFrames):F0} h: ")).Append(StillOutText(r));
                    break;
            }
        }

        /// <summary>"(mode; waited at a stop w h, n h of it within 100 m of the lodge, failed path seen f h)": the vehicles
        /// seen after leaving ("on foot" when none), the stop wait (passes × our interval) when any, the failed-path time
        /// when any.</summary>
        private string FollowDetail(in ClaimRecord r)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            string mode = LegsText(r.FollowLegs, r.FollowKinds);
            var sb = new StringBuilder(96);
            sb.Append('(').Append(mode == "none" ? "on foot" : mode);
            bool more = false;
            if (r.WaitPasses > 0)
            {
                sb.Append("; waited at a stop ").Append(PassHours(r.WaitPasses).ToString("F1", ic)).Append(" h, ")
                  .Append(PassHours(r.WaitNearPasses).ToString("F1", ic)).Append(Invariant($" h of it within {SkiDayTiming.NearLodgeM:F0} m of the lodge"));
                more = true;
            }
            if (r.FailPasses > 0)
                sb.Append(more ? ", " : "; ").Append("failed path seen ").Append(PassHours(r.FailPasses).ToString("F1", ic)).Append(" h");
            return sb.Append(')').ToString();
        }

        /// <summary>The state of a guest still out when the follow ended (SkiDayTiming.StillOut at the last sample).</summary>
        private string StillOutText(in ClaimRecord r)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            switch ((SkiDayTiming.StillOut)r.StillOutState)
            {
                case SkiDayTiming.StillOut.Waiting:
                    return "waiting at a stop (waited " + PassHours(r.WaitPasses).ToString("F1", ic) + " h, " + PassHours(r.WaitNearPasses).ToString("F1", ic) +
                           Invariant($" h of it within {SkiDayTiming.NearLodgeM:F0} m of the lodge; ") +
                           (r.FollowRidePasses == 0 ? "never rode" : "rode earlier: " + LegsText(r.FollowLegs, r.FollowKinds)) + ")";
                case SkiDayTiming.StillOut.Riding:
                    return "riding (" + LegsText(r.FollowLegs, r.FollowKinds) + ", first seen in it " +
                           SkiDayTiming.HoursFor(r.FollowRideFirst - r.ExitFrame).ToString("F1", ic) + " h after leaving)";
                case SkiDayTiming.StillOut.FailedPath:
                    return "standing with a failed path (seen " + PassHours(r.FailPasses).ToString("F1", ic) + " h)";
                case SkiDayTiming.StillOut.OnFoot:
                    return "on foot";
                default:
                    return "no walker at the last look";
            }
        }

        private double PassHours(ushort passes) => SkiDayTiming.HoursFor((uint)((long)passes * m_LeisureInterval));

        /// <summary>"+6.0 h": game hours from the claim to <paramref name="frame"/>.</summary>
        private static string PlusH(in ClaimRecord r, uint frame)
        {
            return HoursAfter(r, frame) + " h";
        }

        /// <summary>"+6.0": game hours from the claim to <paramref name="frame"/> (0 when not later).</summary>
        private static string HoursAfter(in ClaimRecord r, uint frame)
        {
            uint d = frame - r.ClaimFrame;
            double h = (int)d > 0 ? SkiDayTiming.HoursFor(d) : 0.0;
            return "+" + h.ToString("F1", CultureInfo.InvariantCulture);
        }

        private static string Word(string[] words, byte index)
        {
            return index < words.Length ? words[index] : "-";
        }

        /// <summary>The vehicles of a record: "car", "public transport (bus, train)", "taxi", "bike", "other vehicle".</summary>
        private static string LegsText(byte legs, byte kinds)
        {
            var sb = new StringBuilder(48);
            if ((legs & SkiDayRules.LegCar) != 0)
                sb.Append("car");
            if ((legs & SkiDayRules.LegTransit) != 0)
            {
                sb.Append(sb.Length > 0 ? ", " : "").Append("public transport");
                bool first = true;
                for (int b = 0; b < SkiDayRules.KindBits; b++)
                {
                    if ((kinds & (1 << b)) == 0)
                        continue;
                    sb.Append(first ? " (" : ", ").Append(s_TransitKindWords[b]);
                    first = false;
                }
                if (!first)
                    sb.Append(')');
            }
            if ((legs & SkiDayRules.LegTaxi) != 0)
                sb.Append(sb.Length > 0 ? ", " : "").Append("taxi");
            if ((legs & SkiDayRules.LegBike) != 0)
                sb.Append(sb.Length > 0 ? ", " : "").Append("bike");
            if ((legs & SkiDayRules.LegOther) != 0)
                sb.Append(sb.Length > 0 ? ", " : "").Append("other vehicle");
            return sb.Length > 0 ? sb.ToString() : "none";
        }

        /// <summary>The markers of a record. "car path failed" when a car was ridden, else "vehicle path failed".</summary>
        private static string MarkersOf(in ClaimRecord r)
        {
            var sb = new StringBuilder(64);
            for (int k = 0; k < SkiDayTiming.MarkerCount; k++)
            {
                if (!SkiDayTiming.HasMarker(r.Flags, r.Flags2, k))
                    continue;
                sb.Append(sb.Length > 0 ? ", " : "");
                if (k == SkiDayTiming.MarkerVehiclePathFailed)
                    sb.Append((r.Legs & SkiDayRules.LegCar) != 0 ? "car path failed" : "vehicle path failed");
                else if (k == SkiDayTiming.MarkerTurnedBack)
                    sb.Append("turned back (").Append(Word(s_ExitWords, (byte)SkiDayTiming.ExitOfPurpose(true, r.TurnPurpose))).Append(')');
                else
                    sb.Append(s_MarkerWords[k]);
            }
            return sb.ToString();
        }


        private string NameSuffix(Entity e)
        {
            if (e == Entity.Null || !m_NameSystem.TryGetCustomName(e, out string name) || string.IsNullOrEmpty(name))
                return "";
            return " '" + name + "'";
        }

        private static string MonthText(int key)
        {
            return SkiMoneyRules.YearOfKey(key) + "-" + SkiMoneyRules.MonthOfKey(key).ToString("D2", CultureInfo.InvariantCulture);
        }

        /// <summary>Example: 16.5 gives "16:30".</summary>
        private static string HourText(double hour)
        {
            int minutes = (int)Math.Round(hour * 60.0);
            return (minutes / 60).ToString("D2", CultureInfo.InvariantCulture) + ":" + (minutes % 60).ToString("D2", CultureInfo.InvariantCulture);
        }

        /// <summary>Minute of the day 0..1439, formatted as "HH:MM".</summary>
        private static string ClockText(int minute)
        {
            int m = ((minute % 1440) + 1440) % 1440;
            return (m / 60).ToString("D2", CultureInfo.InvariantCulture) + ":" + (m % 60).ToString("D2", CultureInfo.InvariantCulture);
        }

        private static string MetresText(float m)
        {
            return float.IsNaN(m) || float.IsInfinity(m) ? "-" : m.ToString("F0", CultureInfo.InvariantCulture);
        }

        private static string KindText(byte kind)
        {
            return kind == (byte)SkiDayRules.GuestKind.Tourist ? "tourist" : "local";
        }

        private static string ClassText(byte cls)
        {
            return cls == (byte)SkiDayRules.TravelClass.Walk ? "walk" : cls == (byte)SkiDayRules.TravelClass.Car ? "car" : "no car";
        }

        /// <summary>The lower of two entities by (Index, Version). Null counts as "none" (the other wins).</summary>
        private static Entity Lower(Entity current, Entity candidate)
        {
            if (current == Entity.Null)
                return candidate;
            if (candidate.Index != current.Index)
                return candidate.Index < current.Index ? candidate : current;
            return candidate.Version < current.Version ? candidate : current;
        }

        private static EntityRef Ref(Entity e) => new EntityRef(e.Index, e.Version);


        /// <summary>Per-sign state that outlives a snapshot rebuild (named AreaMemory so that AreaState
        /// here is SkiDayRules.AreaState). Dropped at a month roll once its sign has left.</summary>
        private sealed class AreaMemory
        {
            public readonly SkiDayRules.ClassTrack[] Tracks =
            {
                SkiDayRules.NewTrack(SkiDayRules.TravelClass.Walk),
                SkiDayRules.NewTrack(SkiDayRules.TravelClass.Car),
                SkiDayRules.NewTrack(SkiDayRules.TravelClass.NoCarFar),
            };
            // the learning day in progress (LearnDayKey), and that day's decisions refused for time per class (memory only)
            public int TripDay = SkiDayRules.NoMonth;
            public int RefusedLine;   // of RefusedForTime without a car: to a lodge with a line stop near it
            public readonly int[] RefusedForTime = new int[3];
            // the budgets of the guests who decided (BudgetPass, memory only), and their shares as the hub gets them
            public double[] BudgetCounts;
            public int[] Budgets;
            public int BudgetHour = -1;
            // the draw's inputs (RoomPass, memory only) and the last pass's draw
            public bool RoomDue;
            public int FreeRoom, BeforeLoad, DrawPlaces = int.MaxValue;
            public double Draw = 1.0;
            // the part of the extra draw, the ski days that ended in the learning day in progress, and what the last one said (memory only)
            public double DrawPart = SkiDayRules.DrawStartPart;
            public int DayArrived, DayFailed, DayOutOfTime;
            // the decisions of that day whose trip was too long or fitted, and the ski days that ended since the load and today (the careful start)
            public int DayTooLong, DayFit, StartEnded, StartToday, StartDays;
            public bool ManyTooLate, LateOnTheWay, WayTooLong;   // ManyTooLate = one of the other two
            // the game day of the last RoomPass look and this month's tourist guests at its start (longer months only)
            public int TouristDay = SkiDayRules.NoMonth, TouristsBefore;
            public readonly HolderDays Holders = new HolderDays();   // the pass holders and their plans (SkiDaySystem.Holders.cs)
            public SkiDayMonth This = SkiDayMonth.Empty(), Last = SkiDayMonth.Empty();
            public bool FirstClaimLogged, FirstArrivalLogged, LodgesLogged;
            public byte StateKey; // the `[area]` line's last key (SkiDayRules.LogKey…, None = nothing written yet)
            // The hill (a counted run) and the night run seen open since the load, on a known, released score only
            // (SkiDayRules.ClosingEdgeOf). Also a ski-day guest on site or followed this game hour, and whether the last hourly `[near]`
            // line was written.
            public bool HillOpenSeen, NightOpenSeen, GuestsThisHour, NearPrinted;
            public readonly List<LodgeVerdict> LodgeVerdicts = new List<LodgeVerdict>(4);
            // the last applied pass (DUMP copies)
            public bool HasPass, ClaimHours, NightRunOpen, TopKnown;
            public bool NightKnown;   // the last pass ran on a known, released score (TryNightRunKnown)
            public byte State, Limit;
            public int Attraction, Capacity, TargetLodges, OnTheWay, OnSite, SnowHours = -1;
            public int LineLodges = -1;       // target lodges with a line stop near them at the last pass, -1 = no pass yet
            public int LodgeCapacity, PriceTolerance; // step A's lodge side and price tolerance (DUMP)
            public double SchoolFactor = 1.0; // the area's school factor at the last pass (DUMP)
            public double GroomFactor = 1.0;  // ... and its grooming factor
            public double WordOfMouth = 1.0, StarDraw = 1.0;
            public int NotLeft, Riding, Leaving, Watching; // per-pass snapshots
            public int AtDoor, Following; // per-pass snapshots
            public double OpenShare, Powder = double.NaN, RunsCapacity, TopM;
            // the rush's latched powder (memory only) and today's rush measure (ClaimOut.Rush*, summed per day; SkiDays [rush] once at the
            // first apply from RushEndHour)
            public double RushLatch, RushChanceSum, RushBaseSum;
            public int RushDay = int.MinValue, RushDecisions, RushClaims;
            public bool RushLogged;
            public int OutingsOnTheWay;
            public double OldestOutingH;
            // The month's measure rows (RM / RH / CM layouts, Jobs.cs), This and Last. Preallocated once per area per load, none per pass.
            public readonly int[] MThis = new int[RM.Count], MLast = new int[RM.Count];
            public readonly double[] HThis = new double[RH.Count], HLast = new double[RH.Count];
            public readonly int[] CThis = new int[CM.Count], CLast = new int[CM.Count];
            public readonly int[] PowderYearMarks = new int[12], PowderYearSnow = new int[12];
            public int PowderYearLogged = int.MinValue;
            public int PowderYearGeneration = -1; // m_YearGeneration of the samples this table came from
            public float PowderYearTopM;
            public string PowderYearWhen;

            public void RollMeasure()
            {
                Array.Copy(MThis, MLast, MThis.Length);
                Array.Clear(MThis, 0, MThis.Length);
                Array.Copy(HThis, HLast, HThis.Length);
                Array.Clear(HThis, 0, HThis.Length);
                Array.Copy(CThis, CLast, CThis.Length);
                Array.Clear(CThis, 0, CThis.Length);
            }

            public void ClearMeasure()
            {
                Array.Clear(MThis, 0, MThis.Length);
                Array.Clear(MLast, 0, MLast.Length);
                Array.Clear(HThis, 0, HThis.Length);
                Array.Clear(HLast, 0, HLast.Length);
                Array.Clear(CThis, 0, CThis.Length);
                Array.Clear(CLast, 0, CLast.Length);
            }
        }

        private struct SkiDayMonth
        {
            public int Pool, PoolTourists, Sent, SentWalk, SentCar, SentNoCar, SentTourists, Arrived, ArrivedTourists, Gone,
                       Retargeted, Expired, ArrivedNoLeisure;
            public double HoursWalk, HoursCar, HoursNoCar;
            public int ArrivedWalk, ArrivedCar, ArrivedNoCar, PeakActive, FullPasses, Passes, CapacityLast;
            public byte LimitLast;
            public double PowderMax;
            public int SnowHoursAtMax;
            // The pool's chance sum and the too-late chance sum, the passes with a known powder and
            // with the "Powder day" mark, and the car claims that used the car-reserve queue.
            public double PoolChanceSum, TooLateChanceSum;
            public int PowderMarkPasses, PowderKnownPasses, CarsEnqueued, SentOffDay;
            // The guests planned for the Ski Bus and their arrivals at the lodge (subsets of Sent / Arrived).
            public int SentBus, ArrivedBus;
            // Of SentNoCar and ArrivedNoCar, the guests whose lodge had a line stop near it, and the most such lodges at a pass.
            public int SentLine, ArrivedLine, LineLodges;
            // The highest capacity of the month with its limit and the clock of the first Full pass. The arrivals while the hill was closed
            // for the count, and the closings (no-counted-run edges) with the last one's clock and the guests on the way / on site then.
            // The deadlines pulled in.
            public int CapacityMax, FirstFullMinute, ArrivedHillClosed, HillClosings, LastCloseMinute, OnTheWayAtClose, OnSiteAtClose, Pulled;
            // The counter hold (1.0.5): counters lowered to the arrival value, guests handed to VisitComplete at the 1.6 need-met time.
            public int Held, NeedMetHanded;
            // The parking gate (1.0.5): car claims sent past a full lot, car decisions refused (every lot in reach full), passes with Parking as the limit.
            public int ParkingRedirected, ParkingRides, ParkingRefused, ParkingLimitPasses, ParkingFullPasses;
            public byte LimitAtMax;

            public static SkiDayMonth Empty() => new SkiDayMonth
            {
                CapacityLast = -1, PowderMax = double.NaN, SnowHoursAtMax = -1, CapacityMax = -1, FirstFullMinute = -1, LastCloseMinute = -1,
            };

            /// <summary>One applied pass. <paramref name="minute"/> = the clock at the apply. <paramref name="closed"/> =
            /// SkiDayRules.HillClosedForCount of the snapshot the pass ran with (its arrivals, on-arrival bookings included, count as
            /// "after the hill closed"). <paramref name="closing"/> = a no-counted-run edge (ClosingEdgeOf == 1).</summary>
            public void Add(in ClaimOut co, in ResolveOut ro, double powder, int snowHours, int minute, bool closed, bool closing)
            {
                Pool += co.Pool;
                PoolTourists += co.PoolTourists;
                PoolChanceSum += co.PoolChanceSum;
                TooLateChanceSum += co.TooLateChanceSum;
                CarsEnqueued += co.CarsEnqueued;
                SentOffDay += co.SentOffDay;
                ParkingRedirected += co.ParkingRedirected;
                ParkingRides += co.ParkingRides;
                ParkingRefused += co.ParkingRefused;
                if (co.Limit == (byte)SkiDayLimit.Parking)
                    ParkingLimitPasses++;
                if (co.ParkingFull != 0)
                    ParkingFullPasses++;
                SentBus += co.SentBus;
                ArrivedBus += ro.ArrivedBus;
                SentLine += co.SentLine;
                ArrivedLine += ro.ArrivedLine;
                LineLodges = math.max(LineLodges, co.LineLodges);
                if (!double.IsNaN(powder))
                {
                    PowderKnownPasses++;
                    if (SkiDayRules.PowderMark(powder))
                        PowderMarkPasses++;
                }
                Sent += co.Sent;
                SentWalk += co.SentWalk;
                SentCar += co.SentCar;
                SentNoCar += co.SentNoCar;
                SentTourists += co.SentTourists;
                ArrivedWalk += ro.ArrivedWalk;
                ArrivedCar += ro.ArrivedCar;
                ArrivedNoCar += ro.ArrivedNoCar;
                Arrived += ro.ArrivedWalk + ro.ArrivedCar + ro.ArrivedNoCar;
                ArrivedTourists += ro.ArrivedTourists;
                Gone += ro.Gone;
                Retargeted += ro.Retargeted;
                Expired += ro.Expired;
                ArrivedNoLeisure += ro.ArrivedNoLeisure;
                HoursWalk += ro.HoursWalk;
                HoursCar += ro.HoursCar;
                HoursNoCar += ro.HoursNoCar;
                PeakActive = Math.Max(PeakActive, ro.OnTheWay + ro.OnSite);
                if (co.State == (byte)SkiDayRules.AreaState.Full)
                {
                    if (FirstFullMinute < 0)
                        FirstFullMinute = minute;
                    FullPasses++;
                }
                Passes++;
                CapacityLast = co.CapacityPeople;
                LimitLast = co.Limit;
                if (co.CapacityPeople > CapacityMax)
                {
                    CapacityMax = co.CapacityPeople;
                    LimitAtMax = co.Limit;
                }
                if (closed)
                    ArrivedHillClosed += ro.ArrivedWalk + ro.ArrivedCar + ro.ArrivedNoCar;
                if (closing)
                {
                    HillClosings++;
                    LastCloseMinute = minute;
                    OnTheWayAtClose = ro.OnTheWay;
                    OnSiteAtClose = ro.OnSite;
                }
                Pulled += ro.Pulled;
                Held += ro.Held;
                NeedMetHanded += ro.NeedMetHanded;
                if (!double.IsNaN(powder) && (double.IsNaN(PowderMax) || powder > PowderMax))
                {
                    PowderMax = powder;
                    SnowHoursAtMax = snowHours;
                }
            }
        }

        /// <summary>The city's month: walk passes and fresh decisions, for the total line and `[drift]`. Also the running pass cost of
        /// every pass with work (the timed pass excepted).</summary>
        private struct SkiDayCityMonth
        {
            public int WalkPasses, Walked, FreshLocals, FreshTourists, FreshWithCar, ShoppingNeed;
            public double CostSumMs, CostMaxMs;
            public double CostMaxWaitMs;   // of CostMaxMs: the wait for the job of the pass before
            public int CostPasses;
            public int CostMaxMinute; // the clock of CostMaxMs
        }

        /// <summary>One lodge's last walker scan (the DUMP): NearJob's result, its frame and minute, and the
        /// walkers the scan walked city-wide.</summary>
        private struct NearCopy
        {
            public NearOut Out;
            public uint Frame;
            public int Minute, Scanned;
        }

        /// <summary>One lodge's scans in the current game hour (the hourly `[near]` line): how many, the last,
        /// and the scan with the most walkers (its minute and waiting count).</summary>
        private struct NearHour
        {
            public int Scans, MostWalkers, MostMinute, MostWaiting;
            public NearOut Last;
        }

        /// <summary>One resident ski-day arrival of a month, with the guest-scan verdict of its visit
        /// (255 = the visit was not over yet).</summary>
        private struct ResidentVisit
        {
            public Entity Citizen;
            public uint ArrivalFrame;
            public byte Verdict;
        }

        /// <summary>One resident's ski-day visits of the checked month, by guest-scan verdict.</summary>
        private struct VisitTally
        {
            public int Visits, Missed, Unsure, Seen, NotOver;
        }

        private struct AreaInfo
        {
            public int SnowHours;   // −1 unknown
            public bool TopKnown;
            public double TopM;
            public SkiBusRules.AreaDepots Depots;       // the working depots that stand, whether they take guests or not
            public Entity FirstDepotNoRoad;   // the first without a road, Null without one
        }

        /// <summary>One lodge of the last applied pass (DUMP, rows 21-22, the `[lodges]` line).</summary>
        private struct DumpLodge
        {
            public Entity Lodge;
            public bool IsDepot;
            public int Area;
            public byte Reject;
            public bool HasPosition, ParkingKnown, ParkingDone;
            public float2 Xz;
            public float NearestM;
            public int CarSpaces;
            public int LodgeIndex, Capacity;
            public bool NoRoadNeeded;
        }

        private struct LodgeVerdict
        {
            public Entity Lodge;
            public byte Reject;
        }

        private struct Occupants
        {
            public int Workers, Residents, Tourists, OutingMembers, Other;
        }
    }

    /// <summary>The outcome of SkiDaySystem.TryCopyPresaleInputs: NotReady = unarmed or unknown sign, Ready, NoTarget =
    /// the area has no target lodge.</summary>
    public enum PresaleCopy : byte { NotReady = 0, Ready = 1, NoTarget = 2 }

    /// <summary>One ski area's resident-chance inputs for the pre-season pass sale, plain values so a Burst job reads no managed row
    /// (SkiDaySystem.TryCopyPresaleInputs).</summary>
    public struct SkiDayPresaleInputs
    {
        public int Attraction;
        public double SchoolFactor;
        public int PriceTolerance;
        public double ConfidenceWalk, ConfidenceCar, ConfidenceNoCar;
        public double ConfidenceLine;   // without a car, to a lodge with a line stop near it (SkiDayRules.LineConfidence)
        public SkiDayRules.Knobs Knobs;
        public int Room;   // SkiDayRules.FullDayRoom: guests on one full day with everything open (the pass limit)
        public SkiDayLimit RoomBy;   // what sets it: the trails, the lodges or the lifts
    }

    /// <summary>One ski area's ski-day state for the hub. Published every armed pass while the area exists. Revision moves only when
    /// !Same.</summary>
    public struct SkiDayAreaView
    {
        public int TargetLodges;              // road-side lodges with CheckLodge == None, plus the Ski Bus Stops that work
        public int LodgesNotSlopeside;        // lodges whose reject is NotSlopeside (row 22)
        public Entity FirstLodgeNotSlopeside; // lowest (Index, Version). Null if none
        public bool ClaimHours;               // InClaimWindow at the last pass
        public int OnTheWayOrOnSite;          // −1 before the first pass
        public int Capacity;                  // CapacityPeople. −1 before the first pass. 0 is real (Full)
        public int Room;                      // CapacityCarless: the same without the parking term (AreaStateOf reads it for Full)
        public int[] Budgets;                 // SkiBudgetRules.Shares: the guests by budget, parts of 1,000. Never written after it is set. Null before the first pass
        public SkiDayLimit Limit;
        public float Powder; // (float)PowderOf(FreshSteps(fresh)). NaN unknown
        public int SentThisMonth, SentCarThisMonth, SentNoCarThisMonth;     // Walk = Sent − Car − NoCar exactly
        public int ArrivedThisMonth, ArrivedLastMonth;                      // Last −1 unless MonthFlags.LastKnown
        public bool CannotReach;              // UpdateCannotReach(car track)
        public SkiDayRules.ReachCause ReachCause;   // DominantCause(car track) while CannotReach, else None
        public Entity ReachLodge;             // most car failures this load. Null allowed
        public bool ManyTooLate;              // SkiDayRules.ManyTooLate or MostTooLong of the last learning day with enough guests, every way to travel
        public int LodgesNoParking; // every pass
        public Entity FirstLodgeNoParking;
        public int Depots, DepotsNoRoad;                       // the open Ski Bus Stops, and of them those without a road
        public Entity FirstDepotProblem;                       // the first depot without a road, else Null
        public int BusArrivedThisMonth;                        // ski days that the Ski Bus brought (a subset of ArrivedThisMonth)

        /// <summary>Field by field. Powder is compared via SkiDayTiming.SameBits (NaN == NaN). A != on NaN would move Revision every pass,
        /// and ValueType.Equals boxes.</summary>
        public bool Same(in SkiDayAreaView o)
        {
            return TargetLodges == o.TargetLodges && LodgesNotSlopeside == o.LodgesNotSlopeside &&
                   FirstLodgeNotSlopeside == o.FirstLodgeNotSlopeside && ClaimHours == o.ClaimHours &&
                   OnTheWayOrOnSite == o.OnTheWayOrOnSite && Capacity == o.Capacity && Room == o.Room && ReferenceEquals(Budgets, o.Budgets) && Limit == o.Limit &&
                   SkiDayTiming.SameBits(Powder, o.Powder) && SentThisMonth == o.SentThisMonth &&
                   SentCarThisMonth == o.SentCarThisMonth && SentNoCarThisMonth == o.SentNoCarThisMonth &&
                   ArrivedThisMonth == o.ArrivedThisMonth && ArrivedLastMonth == o.ArrivedLastMonth &&
                   CannotReach == o.CannotReach && ReachCause == o.ReachCause && ReachLodge == o.ReachLodge && ManyTooLate == o.ManyTooLate && LodgesNoParking == o.LodgesNoParking &&
                   FirstLodgeNoParking == o.FirstLodgeNoParking && Depots == o.Depots &&
                   DepotsNoRoad == o.DepotsNoRoad && FirstDepotProblem == o.FirstDepotProblem &&
                   BusArrivedThisMonth == o.BusArrivedThisMonth;
        }
    }
}
