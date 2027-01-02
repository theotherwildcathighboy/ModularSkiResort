// The custody core: real citizens ride our chairs, gondola cabins and tram cabins as ride passengers (vanilla's ride-passenger primitive),
// wait in a line on a line anchor at the base station, and stay safe in every state and event. The pure rules (removal policy, power
// debounce, hold window, slot / seat geometry) are SkiCustodyRules.cs; this system applies them. The lift day is SkiRiderSystem.Day.cs.
// Custody, the vanilla way: seat = AmusementRideOnboardingSystem's write (:390-427, 1.7.0f1); hand = ONE Set of
// CurrentVehicle + Relative + RidePassengerAnimation; release = AmusementRideDeletedBuildingCleanupSystem.DetachOccupant (:97-116) at the
// composed pose (parent Transform x Relative; a culled rider's own Transform is stale). Never delete a seated creature while its vehicle
// exists; never touch a rider without Exists and not Deleted first.
// Nothing persisted of ours beyond SkiCustodyVehicle: at load the rider table is rebuilt from the saved ride components.
// Phase: Modification4B, BEFORE SkiCustodyHeal and vanilla's ride release (AmusementRideDeletedBuildingCleanupSystem, SystemOrder.cs:668):
// chairs carry Deleted from SubObjectSystem (2B) until CleanUpSystem at the end of the frame, and TickInVehicle deletes a passenger whose
// vehicle has no PrefabRef (ResidentAISystem.cs:1136-1140) at the next simulation tick. Main thread, EntityManager (structural changes
// are rare: seat, release, anchor create); the per-frame work is a query emptiness check and, every 8 frames, a proximity pass.
// LOG DISCIPLINE: "Riders" lines: created, the prefab line per session, ARMED + adoption per load, one line per removal event, per power
// unload, per hold timeout, a vanished summary at most once per 64 frames, an EXCEPTION line per fault (.Faults.cs).
// Engine notes: EngineNotes/SkiRiderSystem.md

using System;
using System.Collections.Generic;
using Colossal.Collections;
using Colossal.Entities;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Citizens;
using Game.Common;
using Game.Creatures;
using Game.Net;
using Game.Objects;
using Game.Pathfind;
using Game.Prefabs;
using Game.Rendering;
using Game.Simulation;
using Game.Tools;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;
using Purpose = Colossal.Serialization.Entities.Purpose;   // Game.Citizens has a Purpose too

namespace SkiResortMod.Systems
{
    /// <summary>One lift as the custody core sees it: its stations and its riding carriers (chairs, gondola cabins or tram cabins).</summary>
    internal struct RideLoop
    {
        public Entity Base, Top;
        public int TypeIndex;      // SkiCatalog.Lifts index, -1 unknown
        public bool Shuttle;       // the tram
        public Entity[] Vehicles;
        public float3 LoadPoint, LoadDir;   // the carriers' rope point nearest the base on the up side and the travel there
        public bool LoadKnown;
        public float3 TopLoadPoint, TopLoadDir;   // a gondola's mirror of it: nearest the top on the down side (SkiRiderSystem.Down.cs)
        public bool TopLoadKnown;
        public float LengthM;               // one way, base to top (0 = unknown: the station distance)
        public float SpeedMps;              // a loop's own rope speed (0 = the type's, SkiRiderSystem.SpeedOf)
    }

    /// <summary>The signature of a CopyRideLoops list (RideRevisionRules): everything a reader of the rider revision copies. The chair and
    /// tram movers move RiderRebuilds only when it changed, so a watchdog rebuild that found nothing to repair moves no reader. order-free
    /// (RideRevisionRules.LoopSignature / Combine): the chunk walk's carrier and loop order does not move it.</summary>
    internal static class RideLoopSignature
    {
        internal static ulong Of(List<RideLoop> loops)
        {
            var sigs = new ulong[loops.Count];
            long[] keys = null;
            for (int l = 0; l < loops.Count; l++)
            {
                RideLoop r = loops[l];
                int n = r.Vehicles != null ? r.Vehicles.Length : 0;
                if (keys == null || keys.Length < n)
                    keys = new long[Math.Max(n, 16)];
                for (int v = 0; v < n; v++)
                    keys[v] = RideRevisionRules.CarrierKey(r.Vehicles[v].Index, r.Vehicles[v].Version);
                sigs[l] = RideRevisionRules.LoopSignature(r.Base.Index, r.Base.Version, r.Top.Index, r.Top.Version, r.TypeIndex, r.Shuttle, r.LengthM,
                                                          r.LoadKnown, r.LoadPoint.x, r.LoadPoint.y, r.LoadPoint.z, r.LoadDir.x, r.LoadDir.y, r.LoadDir.z, keys, n);
                sigs[l] = RideRevisionRules.MixSpeed(sigs[l], r.SpeedMps);
                if (r.TopLoadKnown)
                    sigs[l] = RideRevisionRules.MixTopLoad(sigs[l], r.TopLoadPoint.x, r.TopLoadPoint.y, r.TopLoadPoint.z, r.TopLoadDir.x, r.TopLoadDir.y, r.TopLoadDir.z);
            }
            return RideRevisionRules.Combine(sigs, loops.Count);
        }

        /// <summary>Diagnostics only: the list order (loops by base station, carriers as listed). It moves on a reorder alone.</summary>
        internal static ulong OrderOf(List<RideLoop> loops)
        {
            ulong h = RideRevisionRules.Seed;
            for (int l = 0; l < loops.Count; l++)
            {
                RideLoop r = loops[l];
                h = RideRevisionRules.OrderMix(h, r.Base.Index, r.Base.Version);
                int n = r.Vehicles != null ? r.Vehicles.Length : 0;
                for (int v = 0; v < n; v++)
                    h = RideRevisionRules.OrderMix(h, r.Vehicles[v].Index, r.Vehicles[v].Version);
            }
            return h;
        }
    }

    public sealed partial class SkiRiderSystem : GameSystemBase
    {
        /// <summary>Meters from a station's origin within which a carrier boards (base) or unloads (top). The spike's 14 m.</summary>
        internal const float StationRadiusM = SkiCustodyRules.StationRadiusM;
        private const int ProximityEvery = 8;        // render frames between board / unload passes
        private const int SweepEvery = 64;           // render frames between vanished / host / hold-window / power checks
        private const int CostSamples = 600;

        /// <summary>The ski carriers' handoff at the top: called for a rider whose carrier reached the top station.
        /// Returns true when the callee took custody (it handed the rider to its own carrier through Hand). Null or false: the rider is
        /// released at the top (the rider system's default).</summary>
        public Func<Entity, Entity, bool> TopHandoff { get; set; }

        private sealed class Rider
        {
            public Entity Body, Citizen, Vehicle, Host, Lodge;
            public CustodyState State;
            public uint HeldSince;    // simulation frame the hold began (Holding)
            public bool RideOn;       // dev: never unload at the top (soak tests)
            public bool Loopless;     // Chair: its carrier is in no known loop (a broken line, the chairs stand) since LooplessSince
            public uint LooplessSince;
            // the lift day: Day = a claimed skier taken in by the arrival intercept (or adopted with its Leisure aimed at its lodge).
            // On the line anchor it is in line once ReadyAt has passed (before: walking or skiing down, hidden); Leaving = on its way back
            // to the lodge, hidden, released there at ReadyAt. Deadline = its Leisure's last frame (the area's closing).
            public bool Day, Leaving;
            // Outing: a day rider that is a tourist on a vanilla sightseeing outing to its lodge (SkiRiderSystem.Outings.cs,
            // SkiOutingRules), not a claimed ski day: its deadline is its stay (never past the closing), its release never ends a Leisure
            // (the meeting finishes when it walks into the lodge), no lunch. Memory only: AdoptDay reads it back from the meeting.
            public bool Outing;
            public bool Sideways;     // a snowboarder on a T-bar (SkiRiderSystem.BarBoard.cs). Memory only: a load reads it from the lift again
            public bool Patrol;       // a sweep patroller in custody: it boards ahead of the line (BoardFrom). Memory only
            // Down: on its way down (SkiRiderSystem.Down.cs): in the line at the top station (Line) or in a cabin (Chair), Host = the base.
            // DownHome: it was leaving for the day at the top. Memory only: a load reads Down back from the line anchor's host.
            public bool Down, DownHome;
            public uint ReadyAt, Deadline;
            // a Ski Bus guest on the way from the lodge to the bus at the drop-off WalksTo, hidden, there at ThereAt. Memory only: after a load he sets out again
            public Entity WalksTo;
            public uint ThereAt;
            public uint BoardedAt;    // the frame it boarded its current lift carrier, 0 = unknown (adopted, or not on a carrier)
            public bool HomeWait;     // a family member going home: it stands in the corral until its party is complete, never boards
            // the lunch break (SkiRiderSystem.Lunch.cs): on a lodge's lunch seat (DeckSeat, Host = the lodge) from the decision to the end,
            // hidden. LunchStation: the station it came from (base or top; Null after a load). LunchBase: that lift's base (the walk back,
            // the release spot). LunchTop: it came off a top. ArriveAt: the end of the hidden walk in (present at the lodge from then).
            // LunchEnd: the end of the stay. LunchSeatedAt: the decision (the watchdog; also the stay key of the lunch job). LunchAdopted:
            // adopted on a lunch seat from a save (lunch over). LunchAskedAt: the line arrival (ReadyAt) a base decision already ran for.
            public Entity LunchStation, LunchBase;
            public bool LunchTop, LunchAdopted, LunchAsked;
            public uint ArriveAt, LunchEnd, LunchSeatedAt, LunchAskedAt;
            // the deck seat (SkiRiderSystem.DeckSeats.cs): DeckSlot = its seat in the lodge's deck cache, visible there (-1 = none: walking
            // in, inside, or no luncher). DeckTried: its arrival asked for a seat once (a full deck or no sitting clip: inside for this
            // lunch). Memory only: a load adopts a seated luncher hidden, lunch over.
            public int DeckSlot = -1;
            public bool DeckTried;
            // the visible boot walk to the line (SkiRiderSystem.BootWalk.cs): planned at WalkAt from WalkLodge's door to WalkBase's corral
            // on lane WalkLane; WalkNoLunchAsk: the arrival is no lunch decision point. Memory only.
            public bool WalkPlanned, WalkNoLunchAsk;
            public uint WalkAt, WalkLatest;   // WalkLatest: the walk ends by then (BootWalkRules.LatestFrame) or stays hidden
            public Entity WalkLodge, WalkBase;
            public float WalkLane;
            // a planned walk home (WalkAt): the base -> lodge route at the day's end (TryPlannedHomeWalk). Memory only: a load keeps the
            // hidden way home.
            public bool WalkHome;
            public HomeExit WalkHomeExit;
            // the load gate (SkiRiderSystem.Gate.cs): LaidOutAt = the frame LayOutLine first drew it in a corral slot (0 = not drawn
            // there); GateAt = its skate to gate place GatePlace ends (0 = not at the gate). WalkRetry: the route to its line was still
            // being built at the plan (BootWalkRules.RetryWalk): the line pass plans again from WalkLodge with WalkRetryMember /
            // WalkNoLunchAsk. Memory only.
            public uint LaidOutAt, GateAt;
            public int GatePlace = -1;
            public bool WalkRetry;
            public int WalkRetryMember = -1, WalkTries;
            public bool Riding;        // CustodyState.Bus: in the coach (Host is its stop either way)
            public bool Home;          // CustodyState.Bus: his ski day is over, ReadyAt = since when. Memory only: a load reads it from the anchor
            public bool Through;       // it stays seated at the mid station ahead (SkiRiderSystem.Through.cs)
            public byte Leg;           // LegOnly, LegCounted, LegSecond
            public uint RunDownTo;     // = ReadyAt while its hidden way is a run down from the top (the skier card). Memory only
            public uint WaitCheckAt;   // it stayed in a waiting line for a near opening: asked again from this frame (SkiRiderSystem.WaitOut.cs)
        }

        private sealed class Anchor
        {
            public Entity Entity, Host;
            public byte Kind;
            public int NextSlot;
            public uint RelayAt;   // a line anchor: lay the line out again at this frame (the next stand ends; 0 = none). Memory only
        }

        private SimulationSystem m_Simulation;
        private TerrainSystem m_Terrain;
        private PrefabSystem m_Prefabs;
        private SkiPrefabCatalogSystem m_Catalog;
        private ChairPinSystem m_ChairPin;
        private TramShuttleSystem m_Tram;
        private Game.Objects.SearchSystem m_Search;
        private Game.Net.SearchSystem m_NetSearch;
        // The release spot: the station walk lanes per host, kept per host by SkiCustodyRules.KeepStationLanes (a found list for up to
        // StationLanesKeepFrames, an empty one for its frame only), each pick from a kept list checked against the live walk network.
        private readonly Dictionary<Entity, List<SkiCustodyRules.WalkLane>> m_StationLanes = new Dictionary<Entity, List<SkiCustodyRules.WalkLane>>();
        private readonly Dictionary<Entity, StationLanesMade> m_StationLanesMade = new Dictionary<Entity, StationLanesMade>();
        private int m_StationSearches, m_StationDropped;   // station lane searches and kept lists dropped by the check, this load

        private struct StationLanesMade
        {
            public uint Frame;     // the search
            public uint Checked;   // the last frame a pick from the kept list passed WalkLaneAt (one check per host and frame)
            public bool Live;
        }
        private readonly List<SkiCustodyRules.WalkLane> m_NearLanes = new List<SkiCustodyRules.WalkLane>();
        private readonly Dictionary<Entity, List<SkiCustodyRules.WalkLane>> m_BaseLanes = new Dictionary<Entity, List<SkiCustodyRules.WalkLane>>();
        private uint m_BaseLanesFrame;
        // The wide ring search (out to 1.6 km) is costly, so the base rings are kept one game day. PickSpot checks each
        // base pick against the live walk network (WalkLaneAt) and searches that base again when its lane is gone. A walk lane built
        // nearer to a base meanwhile is found at the next day's search: the pick stays valid, only perhaps not the nearest.
        private const uint BaseLanesKeepFrames = 262144;
        private const float BaseCheckM = 2f;
        private readonly List<SkiCustodyRules.WalkLane> m_CheckLanes = new List<SkiCustodyRules.WalkLane>();
        private int m_BaseSearches, m_BaseDropped;
        private uint m_StationLanesFrame = uint.MaxValue;
        private EntityQuery m_DeletedCarts, m_Seated;
        private EntityQuery m_DestroyedBuildings;   // any destroyed building (empty almost always: IsLiftClosedForRiders skips its reads)

        private readonly Dictionary<Entity, Rider> m_Riders = new Dictionary<Entity, Rider>();
        /// <summary>Citizens in our custody now (the perf self-report). Main thread.</summary>
        internal int RiderCount => m_Riders.Count;
        private readonly Dictionary<Entity, int> m_Load = new Dictionary<Entity, int>();
        private readonly Dictionary<Entity, Anchor> m_Anchors = new Dictionary<Entity, Anchor>();
        private readonly Dictionary<Entity, Anchor> m_LineAnchors = new Dictionary<Entity, Anchor>();   // base station -> anchor
        private readonly Dictionary<Entity, Anchor> m_HoldAnchors = new Dictionary<Entity, Anchor>();
        private readonly List<RideLoop> m_Loops = new List<RideLoop>();
        private readonly Dictionary<Entity, int> m_VehicleLoop = new Dictionary<Entity, int>();
        private readonly Dictionary<Entity, float> m_BaseDistSq = new Dictionary<Entity, float>();   // carrier -> its last distance² to its base
        private readonly Dictionary<Entity, int> m_BaseLoop = new Dictionary<Entity, int>();
        // where each station stood (bases and tops of the known loops), so a release after Delete all / a bulldozed station still
        // finds the walk lanes next to it. Never cleared on a loop rebuild: a deleted station drops out of the loops before its riders go.
        private readonly Dictionary<Entity, float3> m_StationPos = new Dictionary<Entity, float3>();
        private readonly HashSet<Entity> m_Bases = new HashSet<Entity>();   // the base stations among m_StationPos
        private readonly Dictionary<(Entity, Entity), PowerDebounce> m_Debounce = new Dictionary<(Entity, Entity), PowerDebounce>();
        private readonly List<Entity> m_Retire = new List<Entity>();
        private readonly List<(Entity Station, bool Close)> m_CloseRequests = new List<(Entity, bool)>();
        private readonly List<Rider> m_Scratch = new List<Rider>();
        private readonly List<Rider> m_BoardedScratch = new List<Rider>();
        private readonly List<Entity> m_EntityScratch = new List<Entity>();
        private readonly HashSet<Entity> m_DeletedScratch = new HashSet<Entity>();

        private Entity m_CarrierPrefab;
        private bool m_PrefabLogged, m_InGame, m_Disabled, m_AdoptPending;
        private int m_ChairRev = int.MinValue, m_TramRev = int.MinValue, m_Frame;
        private AdoptWait m_AdoptWait;   // the adoption wait restarts on every load (m_Frame runs for the whole session)
        private ComponentTypeSet m_Grounded;
        private ComponentTypeSet m_SeatSet;   // Board's seat components and update tags, added in one change
        private ComponentType[] m_GroundedTypes, m_SeatTypes;   // the two sets' types (the take's archetypes made at load)
        private readonly SkiCostRing m_CostRing = new SkiCostRing(CostSamples);
        // the OnUpdate sections of the "Riders [cost] spike" line and the "sections" of rider read (SkiFrameCost)
        private const int SecLoops = 0, SecGuard = 1, SecDeleted = 2, SecProximity = 3, SecSweep = 4, SecDay = 5, SecRetire = 6, SecIntercept = 7;
        private readonly SkiFrameCost m_Sections = new SkiFrameCost("Riders", "loops", "guard", "deleted", "proximity", "sweep", "day", "retire", "intercept");   // intercept split out of day

        // Counters this load (bridge read, report).
        private int m_OffAtBase;   // riders off a carrier coming down into the base (OffAtBase)
        private int m_CloseOffAtBase;   // riders off a closed tram's cabin docked at its base (CloseUnloadAtBase)
        private int m_Downloaded;  // riders taken off the chairs of a top-blocked lift (TopBlockPass)
        private int m_Seated_, m_Handoffs, m_Reboarded, m_ReleasedEvent, m_ReleasedTop, m_ReleasedPower, m_ReleasedHold, m_ReleasedHost,
            m_Vanished, m_Lost, m_Events, m_Adopted, m_Tagged, m_AnchorsMade, m_AnchorsDeleted, m_SpotStation, m_SpotNear, m_SpotComposed, m_SpotBase,
            m_PathResets, m_FrameBase, m_FrameComposed;
        // On release, reset the walker state a seat left stale (PathOwner, path, Blocker). A dev seam turns it off for
        // the A/B that proves the hold-window vanish (DevResetPath).
        private bool m_ResetPathOnRelease = true;
        private uint m_SpotLogLast;
        private const uint SpotLogEvery = 4096;
        private int m_VanishedLogged;

        protected override void OnCreate()
        {
            base.OnCreate();
            TakeGroupTypes();   // FIRSTSYNC: SkiRiderSystem.Group.cs
            TakeOutfitsTypes();   // FIRSTSYNC: SkiRiderSystem.Outfits.cs
            // FIRSTSYNC (tools/check-first-sync.js): take here each type that an update takes later. The first take of a type in an update
            // completes every job of every type this system uses (SystemState.AddReaderWriter), once per game.
            GetComponentLookup<SkiCustodyVehicle>(isReadOnly: true);
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_ChairPin = World.GetOrCreateSystemManaged<ChairPinSystem>();
            m_Tram = World.GetOrCreateSystemManaged<TramShuttleSystem>();
            m_Search = World.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();
            m_NetSearch = World.GetOrCreateSystemManaged<Game.Net.SearchSystem>();
            m_DeletedCarts = GetEntityQuery(ComponentType.ReadOnly<AmusementRideCart>(), ComponentType.ReadOnly<Deleted>());
            m_BusLinks = GetEntityQuery(ComponentType.ReadOnly<SkiBusRoute>(), ComponentType.Exclude<Deleted>());
            m_DestroyedBuildings = GetEntityQuery(ComponentType.ReadOnly<Game.Buildings.Building>(), ComponentType.ReadOnly<Destroyed>(),
                ComponentType.Exclude<Deleted>());
            m_Seated = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Creatures.Resident>(), ComponentType.ReadOnly<CurrentVehicle>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            // AmusementRideDeletedBuildingCleanupSystem's grounded locomotion set (:243-249)
            m_GroundedTypes = new[]
            {
                ComponentType.ReadWrite<Moving>(), ComponentType.ReadWrite<TransformFrame>(),
                ComponentType.ReadWrite<HumanNavigation>(), ComponentType.ReadWrite<HumanCurrentLane>(),
            };
            m_Grounded = new ComponentTypeSet(m_GroundedTypes);
            // Board's seat set in one archetype change (Board)
            m_SeatTypes = new[]
            {
                ComponentType.ReadWrite<CurrentVehicle>(), ComponentType.ReadWrite<Relative>(), ComponentType.ReadWrite<RidePassengerAnimation>(),
                ComponentType.ReadWrite<Updated>(), ComponentType.ReadWrite<BatchesUpdated>(),
            };
            m_SeatSet = new ComponentTypeSet(m_SeatTypes);
            CreateTakeWarmQuery();   // (SkiRiderSystem.TakeWarm.cs)
            Mod.Log.Info($"{nameof(SkiRiderSystem)} created");
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            ForgetAll();
            m_Faults.OnLoad();
            m_InGame = false;
            if (mode == GameMode.Game)
                s_Warm.Start();
            if (SkiSkierCarrier.Find(m_Prefabs) != Entity.Null)
                return;
            try
            {
                bool ok = SkiSkierCarrier.Register(m_Prefabs, m_Catalog.GripTypes.Keys, out string report);
                if (ok)
                    Mod.Log.Info($"Riders [prefab]: {report}");
                else
                    Mod.Log.Error($"!!! Riders [prefab]: {report} — no line or holding anchors this session (riders of a deleted chair are released)");
            }
            catch (Exception e)
            {
                Mod.Log.Error($"!!! Riders [prefab]: registering {SkiSkierCarrier.PrefabName} threw — no anchors this session:\n{e}");
            }
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            ForgetAll();
            m_Faults.OnLoad();
            m_InGame = mode == GameMode.Game;
            m_Disabled = false;
            m_AdoptPending = m_InGame;
            m_WarmPending = m_InGame;
            if (m_InGame)
                BuildOutfitTables();   // the winter outfits of each human prefab (SkiRiderSystem.Outfits.cs)
            if (m_InGame)
                WarmTakeArchetypes();   // on the loading screen, the archetypes the first take of the process made (SkiRiderSystem.TakeWarm.cs)
            if (m_InGame)
                SkiLog.Armed("Riders", "Riders: ARMED — custody of riders on chairs, cabins and anchors; removal policy hold-at-station / release " +
                             $"(hold window {SkiCustodyRules.HoldWindowFrames} frames, riders on a stopped chair wait {SkiCustodyRules.PowerReleaseFrames} frames)");
        }

        private void ForgetAll()
        {
            ForgetOutfits();
            ForgetBus();   // (SkiRiderSystem.Bus.cs)
            m_AdoptWait.OnLoad();   // a later load of the session waits for the loops again ("0 lifts known")
            m_Riders.Clear();
            m_Load.Clear();
            m_Anchors.Clear();
            m_LineAnchors.Clear();
            m_HoldAnchors.Clear();
            m_Loops.Clear();
            m_VehicleLoop.Clear();
            m_BaseDistSq.Clear();
            m_Shuffles.Clear();
            m_LoadPointSeen.Clear();
            m_GateMoves = m_GateFallbacks = m_LoadPointMisses = 0;
            m_BaseLoop.Clear();
            m_Debounce.Clear();
            m_Retire.Clear();
            m_CloseRequests.Clear();
            m_ChairRev = m_TramRev = int.MinValue;
            m_CarrierPrefab = Entity.Null;
            m_PrefabLogged = false;
            m_Seated_ = m_Handoffs = m_Reboarded = m_ReleasedEvent = m_ReleasedTop = m_ReleasedPower = m_ReleasedHold = m_ReleasedHost = 0;
            m_OffAtBase = m_CloseOffAtBase = 0;
            m_Vanished = m_Lost = m_Events = m_Adopted = m_Tagged = m_AnchorsMade = m_AnchorsDeleted = 0;
            m_SpotStation = m_SpotNear = m_SpotComposed = m_SpotBase = m_PathResets = m_FrameBase = m_FrameComposed = m_BaseSearches = m_BaseDropped = 0;
            m_ResetPathOnRelease = true;
            m_SpotLogLast = 0;
            m_TraceOn = false;
            ClearTrace();
            ForgetDay();
            ForgetLunch();   // (SkiRiderSystem.Lunch.cs)
            m_StationLanes.Clear();
            m_StationLanesMade.Clear();
            m_StationSearches = m_StationDropped = 0;
            m_BaseLanes.Clear();
            m_StationPos.Clear();
            m_Bases.Clear();
            ForgetRingWarm();
            m_StationLanesFrame = uint.MaxValue;
            m_VanishedLogged = 0;
            m_CostRing.Reset();
            m_Sections.Reset();
            m_LoadLoopsFrame = 0;
            m_LoadLoopsMs = 0.0;
            m_AdoptHolds = 0;
        }

        private int m_AdoptHolds;          // frames the adoption waited for a loop build (SkiCustodyRules.MaxAdoptHolds)
        private uint m_LoadLoopsFrame;   // the frame and ms of the load's loop build (the [load] line)
        private double m_LoadLoopsMs;

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiRiderSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_InGame && m_Disabled)
                RetryStep();   // a full stop earlier: custody starts again once (SkiRiderSystem.Faults.cs)
            if (!m_InGame || m_Disabled)
                return;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            m_Sections.Start();
            try
            {
                m_Frame++;
                long l0 = System.Diagnostics.Stopwatch.GetTimestamp();
                bool loopsBuilt = RefreshLoops();
                bool adoptedNow = false, hold = false;
                if (m_AdoptPending)
                {
                    // the loop build, the adoption and the warm each get a frame of their own (SkiCustodyRules.AdoptWaitsAFrame / WarmNow).
                    // The frame that built the loops runs nothing else while the adoption is pending: the adoption ran ahead of
                    // the day pass on the same frame, so no custody pass ever saw the new loops with the save's riders not adopted yet;
                    // skipping that one frame keeps it so.
                    if (loopsBuilt && m_LoadLoopsFrame == 0)
                    {
                        m_LoadLoopsFrame = m_Simulation.frameIndex;
                        m_LoadLoopsMs = SkiFrameCost.Ms(l0);
                    }
                    hold = SkiCustodyRules.AdoptWaitsAFrame(loopsBuilt, m_Loops.Count, m_AdoptHolds);
                    if (hold)
                        m_AdoptHolds++;
                    else
                        adoptedNow = Adopt();
                }
                if (!hold && SkiCustodyRules.WarmNow(m_WarmPending, m_AdoptPending, adoptedNow, loopsBuilt, m_Bases.Count))
                    WarmReleasePath();   // once per load, on a frame after the adoption (SkiRiderSystem.Warm.cs)
                m_Sections.Lap(SecLoops);
                if (!hold)
                    UpdateAfterLoops();
            }
            catch (Exception e)
            {
                StopCustody(e);
            }
            double ms = SkiFrameCost.Ms(t0);
            m_CostRing.Add(ms);
            m_Sections.End(ms, m_Simulation.frameIndex);
            s_Warm.Flush();      // once per process
            FlushTakeLines();    // the first family's line (SkiRiderSystem.Party.cs)
            FlushLunchLines();   // the "lodge gone" line, after the frame's timer (no log line in a timed region)
            FlushFrameLines();   // the day pass's lines (the hourly Riders [day] line, the first arrivals, the close requests)
        }

        /// <summary>OnUpdate after the loops section (split out so the loop-build frame of a load can skip it).</summary>
        private void UpdateAfterLoops()
        {
            FaultAt("unknown");
            GroupGuard();   // before anything else: no walking group stays in custody (SkiRiderSystem.Group.cs)
            DressAdoptedSoon();   // the riders of the save, once the season is known (SkiRiderSystem.Outfits.cs)
            m_Sections.Lap(SecGuard);
            if (!m_DeletedCarts.IsEmptyIgnoreFilter)
                OnCarriersDeleted();
            if (m_LunchSeats.Count > 0)
                LunchHostCheck();   // a lodge removed this frame ends its lunches before the heal sees the seat (SkiRiderSystem.Lunch.cs)
            BusHosts();   // a Ski Bus or its stop removed (SkiRiderSystem.Bus.cs)
            DownHostCheck();   // a top or base station removed this frame ends its top line the same way (SkiRiderSystem.Down.cs)
            m_Sections.Lap(SecDeleted);
            if (m_Riders.Count > 0 || m_Anchors.Count > 0)
            {
                if (m_Frame % ProximityEvery == 0)
                    Proximity();
                if (m_Shuffles.Count > 0)
                    ShuffleStep();   // the skate up to the load gate (SkiRiderSystem.Gate.cs)
                m_Sections.Lap(SecProximity);
                if (m_Frame % SweepEvery == 0)
                {
                    SweepBus();
                    Sweep();
                }
                m_Sections.Lap(SecSweep);
            }
            if (m_Frame % ProximityEvery == 0)
                BusStep();   // the Ski Bus's guests (SkiRiderSystem.Bus.cs)
            DayUpdate();
            m_Sections.Lap(SecDay);
            RetireAnchors();
            DeckFirstBuild();   // once per load, the lunch links and the lodges' deck seats (their "Lunch [seats]" lines)
            StepRingWarm();   // the base rings ahead of the releases (SkiRiderSystem.RingWarm.cs)
            FlushSpotLog();
            TickTrace();
            m_Sections.Lap(SecRetire);
        }

        /// <summary>Custody switched off must not leave riders seated (EngagedInActivity: no work, no
        /// school, no trips until a reload, and the heal kept them). Every rider in the table goes through ReleaseRider, the same release
        /// path as every other custody exit (composed pose, release ladder, EngagedInActivity off, the walker reset), each in its own try so
        /// one bad rider cannot stop the rest. Skiers on ski carriers stay with SkiCarrierSystem: TakeIntoLine refuses while custody is
        /// off, so it releases them at the run's end (ReleaseFromCarrier works with custody off). Then the heal stops keeping our riders and
        /// runs a pass at once (SkiCustodyHeal.NoteCustodyOff): the backstop for a release that threw. One log line with the counts. Never
        /// throws.</summary>
        private void ReleaseAllOnDisable()
        {
            int released = 0, gone = 0, failed = 0;
            var failures = new HashSet<string>();   // each different failure once with its stack
            var all = new List<Rider>(m_Riders.Values);
            all.AddRange(m_BusRiders.Values);
            foreach (Rider r in all)
            {
                try
                {
                    if (!TableOf(r).ContainsKey(r.Body))
                        continue;
                    if (!RiderLive(r))
                    {
                        gone++;
                        continue;
                    }
                    ReleaseRider(r, null);
                    released++;
                }
                catch (Exception ex)
                {
                    failed++;
                    failures.Add(ex.ToString());
                    TableOf(r).Remove(r.Body);   // the heal's pass releases it (its keep rule no longer holds our vehicles)
                }
            }
            ForgetBus();   // else the coach waits for guests whom nobody follows any more
            ForgetOccupied();   // no more counts this load: the lifts may stop and close (SkiRiderSystem.Down.cs)
            try
            {
                World.GetExistingSystemManaged<SkiCustodyHeal>()?.NoteCustodyOff(true, false);
            }
            catch (Exception ex)
            {
                failures.Add(ex.ToString());
            }
            foreach (string failure in failures)
                Mod.Log.Error($"!!! Riders [disable] EXCEPTION in a release, left to the heal:\n{failure}");
            Mod.Log.Error($"Riders [disable]: released {released} held rider(s) through the release path, {gone} already gone, {failed} failed " +
                          $"(left to SkiCustodyHeal's pass this frame); {m_OnCarrier.Count} skier(s) on " +
                          $"ski carriers stay with SkiCarrierSystem, released at their run's end; at frame {m_Simulation.frameIndex}");
        }

        // ================================================================ public API

        /// <summary>Seats a walking resident on a carrier of one of our lifts (a chair, gondola cabin or tram cabin), vanilla boarding.
        /// False when the creature or the carrier is not usable or the carrier is full. Main thread.</summary>
        public bool SeatOnCarrier(Entity creature, Entity carrier, bool rideOn = false)
        {
            if (!m_InGame || m_Disabled || !CanSeat(creature) || !Live(carrier) || EntityManager.HasComponent<Temp>(carrier) ||
                !m_VehicleLoop.TryGetValue(carrier, out int l))
                return false;
            int seats = SeatsOf(m_Loops[l]);
            int used = LoadOf(carrier);
            if (used >= seats)
                return false;
            int seat = SkiCustodyRules.FreeSeat(SeatsTaken(m_Loops[l], carrier, seats), seats);
            if (seat < 0)
                return false;
            EnsureTagged(carrier, KindOf(m_Loops[l]));
            var r = new Rider { Body = creature, State = CustodyState.Chair, Vehicle = carrier, Host = m_Loops[l].Base, RideOn = rideOn };
            bool sideways = StandOn(m_Loops[l], r, EntityManager.GetComponentData<Game.Creatures.Resident>(creature).m_Citizen, out ActivityType act, out quaternion turn);
            Board(r, carrier, SeatAt(m_Loops[l], seat), act, turn);
            r.Sideways = sideways;
            return true;
        }

        /// <summary>The seats the riders on carrier <paramref name="v"/> hold (bit k = seat k; SkiCustodyRules.SeatIndexOf of each one's
        /// Relative). 0 for an empty carrier, with no scan: the scan over the rider table runs only for a carrier that comes in with
        /// riders on (a ride-on, a rider seated on the down side). Main thread.</summary>
        private ulong SeatsTaken(in RideLoop loop, Entity v, int seats)
        {
            if (LoadOf(v) == 0)
                return 0UL;
            EntityManager em = EntityManager;
            SkiCustodyRules.SeatLook look = LookOf(loop);
            bool bench = look != SkiCustodyRules.SeatLook.Floor;
            bool known = loop.TypeIndex >= 0 && loop.TypeIndex < SkiCatalog.Lifts.Count;
            float top = known ? SkiCatalog.Lifts[loop.TypeIndex].SeatTopM : bench ? SkiCustodyRules.LegacySeatTopM : 0f;
            float z = known ? SkiCatalog.Lifts[loop.TypeIndex].SeatZM : bench ? SkiCustodyRules.LegacySeatZM : 0f;
            ulong taken = 0UL;
            foreach (Rider r in m_Riders.Values)
                if (r.Vehicle == v && em.Exists(r.Body) && em.TryGetComponent(r.Body, out Relative rel))
                    taken = SkiCustodyRules.Take(taken, SkiCustodyRules.SeatIndexOf(rel.m_Position, seats, look, top, z));
            return taken;
        }

        /// <summary>Puts a walking resident in the line at a base station of ours (the station's line anchor); it boards the next carrier
        /// with a free seat. False when the station has no lift or the anchor prefab is missing. Main thread.</summary>
        public bool SeatInLine(Entity creature, Entity baseStation, bool rideOn = false)
        {
            if (!m_InGame || m_Disabled || !CanSeat(creature) || !Live(baseStation) || !m_BaseLoop.ContainsKey(baseStation))
                return false;
            Anchor a = AnchorAt(baseStation, SkiCustodyRules.KindLineAnchor);
            if (a == null)
                return false;
            var r = new Rider { Body = creature, State = CustodyState.Line, Vehicle = a.Entity, Host = baseStation, RideOn = rideOn,
                                HeldSince = m_Simulation.frameIndex, ReadyAt = m_Simulation.frameIndex };
            Board(r, a.Entity, SkiCustodyRules.SlotOffset(a.NextSlot++), ActivityType.WaitingAccess);
            return true;
        }

        /// <summary>Dev (bridge op rider dayline): puts a walking resident in this base station's line as a DAY rider, as the
        /// arrival intercept takes one (Day, its lodge = the creature's Target, its deadline = DayDeadline of the citizen's Leisure), never
        /// ride-on: it rides up, skis or transfers at the top and laps like any day skier. In line at once (no walk), standing visible.
        /// False when the station has no lift, the anchor is missing, the creature has no live Target or its citizen no Leisure. Main
        /// thread.</summary>
        public bool DevSeatDayInLine(Entity creature, Entity baseStation)
        {
            if (!m_InGame || m_Disabled || !CanSeat(creature) || !Live(baseStation) || !m_BaseLoop.ContainsKey(baseStation))
                return false;
            EntityManager em = EntityManager;
            Entity citizen = em.GetComponentData<Game.Creatures.Resident>(creature).m_Citizen;
            if (!em.TryGetComponent(creature, out Target target) || !Live(target.m_Target) || citizen == Entity.Null || !em.Exists(citizen) ||
                !em.TryGetComponent(citizen, out Leisure leisure))
                return false;
            Anchor a = AnchorAt(baseStation, SkiCustodyRules.KindLineAnchor);
            if (a == null)
                return false;
            uint now = m_Simulation.frameIndex;
            var r = new Rider { Body = creature, State = CustodyState.Line, Vehicle = a.Entity, Host = baseStation, Day = true,
                                Deadline = DayDeadline(leisure.m_LastPossibleFrame), HeldSince = now, ReadyAt = now };
            Board(r, a.Entity, SkiCustodyRules.SlotOffset(a.NextSlot++), ActivityType.WaitingAccess);
            m_DirtyLines.Add(baseStation);
            return true;
        }

        /// <summary>Releases a rider of ours the vanilla way at its composed pose (a custody exit). False when it is not ours.</summary>
        public bool Release(Entity creature)
        {
            if (!m_Riders.TryGetValue(creature, out Rider r))
                return false;
            ReleaseRider(r, "api");
            return true;
        }

        /// <summary>Riders of ours at this base station's lift in the given state (Line, Chair, Holding). Returns the count; appends the
        /// creatures to <paramref name="into"/> when given.</summary>
        public int RidersOf(Entity baseStation, CustodyState state, List<Entity> into = null)
        {
            int n = 0;
            foreach (Rider r in m_Riders.Values)
            {
                if (r.Host != baseStation || r.State != state || (r.Down && state == CustodyState.Line))
                    continue;   // the line at the top is not this line
                n++;
                into?.Add(r.Body);
            }
            return n;
        }

        /// <summary>"Lifts acceptable from here": the lift at this base station takes riders now (a known lift with carriers, its
        /// station standing, not held for power or closing).</summary>
        public bool AcceptsRiders(Entity baseStation)
        {
            if (!m_InGame || m_Disabled || !Live(baseStation) || !m_BaseLoop.TryGetValue(baseStation, out int l))
                return false;
            RideLoop loop = m_Loops[l];
            return loop.Vehicles.Length > 0 && !(TryGate(loop, out bool held, out _) && held);
        }

        /// <summary>Close lift (the hub's toggle). Queued; this system applies the queue in order at its next update
        /// (the last request for a lift wins): SkiLiftService bit 0 on the lift's base station (either station of the pair may be passed).
        /// Boarding stops, the waiting riders go to another lift in reach or leave, the carriers run until empty, then hold. Saved.</summary>
        public void RequestClose(Entity station) => m_CloseRequests.Add((station, true));

        /// <summary>Open lift: clears the request (queued like RequestClose).</summary>
        public void RequestOpen(Entity station) => m_CloseRequests.Add((station, false));

        /// <summary>The ski carriers' handoff primitive: moves a rider of ours to another custody vehicle with one Set (no structural change). The
        /// vehicle must carry AmusementRideCart and SkiCustodyVehicle. The rider leaves this system's table: the caller owns it now.</summary>
        public bool HandOff(Entity creature, Entity vehicle, float3 offset, ActivityType activity)
        {
            if (!m_Riders.TryGetValue(creature, out Rider r) || !Live(vehicle) || !EntityManager.HasComponent<AmusementRideCart>(vehicle) ||
                !EntityManager.HasComponent<SkiCustodyVehicle>(vehicle))
                return false;
            if (!RiderLive(r))
                return false;
            Hand(r, vehicle, offset, activity);
            Forget(r);
            return true;
        }

        /// <summary>Counters and state for the dev bridge and the report (reflection).</summary>
        public string DevRead()
        {
            int line = 0, chair = 0, hold = 0;
            foreach (Rider r in m_Riders.Values)
            {
                if (r.State == CustodyState.Line) line++;
                else if (r.State == CustodyState.Chair) chair++;
                else if (r.State == CustodyState.Holding) hold++;
            }
            m_CostRing.Percentiles(out double p50, out double p95, out double max);
            float composeMax = 0f;
            int composeFrames = 0, composeCorrected = 0;
            World.GetExistingSystemManaged<SkiRiderComposeSystem>()?.DevDiag(out composeMax, out composeFrames, out composeCorrected);
            return
                $"{{\"riders\":{m_Riders.Count},\"line\":{line},\"chair\":{chair},\"holding\":{hold},\"anchors\":{m_Anchors.Count},\"loops\":{m_Loops.Count}," +
                $"\"seated\":{m_Seated_},\"handoffs\":{m_Handoffs},\"reboarded\":{m_Reboarded},\"releasedEvent\":{m_ReleasedEvent},\"releasedTop\":{m_ReleasedTop},\"offAtBase\":{m_OffAtBase},\"downBoarded\":{m_DownBoarded},\"rodeDown\":{m_RodeDown},\"downEnded\":{m_DownEnded},\"downAboard\":{m_DownAboard},\"midDown\":{m_MidDown},\"midUp\":{m_MidUp},\"downloaded\":{m_Downloaded}," +
                $"\"releasedPower\":{m_ReleasedPower},\"releasedHold\":{m_ReleasedHold},\"releasedHost\":{m_ReleasedHost},\"vanished\":{m_Vanished},\"lost\":{m_Lost}," +
                $"\"events\":{m_Events},\"adopted\":{m_Adopted},\"tagged\":{m_Tagged},\"anchorsMade\":{m_AnchorsMade},\"anchorsDeleted\":{m_AnchorsDeleted}," +
                $"\"spotStation\":{m_SpotStation},\"spotNear\":{m_SpotNear},\"spotComposed\":{m_SpotComposed},\"spotBase\":{m_SpotBase},\"pathResets\":{m_PathResets},\"baseSearches\":{m_BaseSearches},\"ringWarmed\":{m_RingWarmed},\"ringFrames\":{m_RingFrames},\"ringStepMaxUs\":{(int)(m_RingStepMaxMs * 1000.0)},\"baseDropped\":{m_BaseDropped},\"stationSearches\":{m_StationSearches},\"stationDropped\":{m_StationDropped},\"resetPath\":{(m_ResetPathOnRelease ? "true" : "false")}," +
                DevDayJson() +
                $"\"disabled\":{(m_Disabled ? "true" : "false")}," +
                FormattableString.Invariant($"\"composeMax\":{composeMax:F3},\"composeFrames\":{composeFrames},\"composeCorrected\":{composeCorrected},\"costP50\":{p50:F4},\"costP95\":{p95:F4},\"costMax\":{max:F4},\"costSamples\":{m_CostRing.Count},") + m_Sections.Json() + "}";
        }

        private Entity m_DevHoldBase;

        /// <summary>Dev seam (bridge op rider "hold"): on = the loop with the most chair riders reads as held (no power or closed) in
        /// PowerPass, so the custody response (debounce, then release) is tested without cutting a real grid; ChairPinSystem's own power
        /// read stays untouched. off = cleared. Returns the base station of the held loop (Entity.Null when off or no rider rides).
        /// Player code never calls it.</summary>
        /// <summary>Dev seam (bridge rider resetpath): turns the release path reset off / on for an A/B. Returns the new value.</summary>
        public bool DevResetPath(bool on)
        {
            m_ResetPathOnRelease = on;
            Mod.Log.Info($"Riders [dev]: path reset on release {(on ? "ON" : "OFF")}");
            return on;
        }

        public Entity DevHold(bool on)
        {
            m_DevHoldBase = Entity.Null;
            if (!on)
                return Entity.Null;
            var count = new Dictionary<int, int>();
            foreach (Rider r in m_Riders.Values)
                if (r.State == CustodyState.Chair && m_VehicleLoop.TryGetValue(r.Vehicle, out int l))
                    count[l] = (count.TryGetValue(l, out int c) ? c : 0) + 1;
            int best = -1, bestN = 0;
            foreach (KeyValuePair<int, int> kv in count)
                if (kv.Value > bestN) { best = kv.Key; bestN = kv.Value; }
            if (best >= 0)
                m_DevHoldBase = m_Loops[best].Base;
            Mod.Log.Info($"Riders [dev]: hold {(on ? "on" : "off")} — loop at station {m_DevHoldBase.Index}:{m_DevHoldBase.Version} with {bestN} chair riders");
            return m_DevHoldBase;
        }

        /// <summary>Dev: base stations of the known lifts (bridge seat op).</summary>
        public List<Entity> DevBaseStations()
        {
            var list = new List<Entity>();
            foreach (RideLoop loop in m_Loops)
                if (Live(loop.Base))
                    list.Add(loop.Base);
            return list;
        }

        /// <summary>Dev: every riding carrier of the known lifts.</summary>
        public List<Entity> DevCarriers()
        {
            var list = new List<Entity>();
            foreach (RideLoop loop in m_Loops)
                foreach (Entity v in loop.Vehicles)
                    if (Live(v))
                        list.Add(v);
            return list;
        }

        // ================================================================ the compose helper (every position read)

        /// <summary>The world pose of a rider: its vehicle's Transform x Relative (AmusementRideReleaseUtils.TryGetSeatTransform, :189-199).
        /// Its own Transform when it has no vehicle or no Relative (a culled rider's own Transform is stale, spike Q1).</summary>
        internal static Transform Compose(EntityManager em, Entity creature)
        {
            Transform own = em.HasComponent<Transform>(creature) ? em.GetComponentData<Transform>(creature) : default;
            if (!em.HasComponent<CurrentVehicle>(creature) || !em.HasComponent<Relative>(creature))
                return own;
            Entity v = em.GetComponentData<CurrentVehicle>(creature).m_Vehicle;
            if (v == Entity.Null || !em.Exists(v) || !em.HasComponent<Transform>(v))
                return own;
            return ObjectUtils.LocalToWorld(em.GetComponentData<Transform>(v), em.GetComponentData<Relative>(creature).ToTransform());
        }

        // ================================================================ loops and tags

        /// <summary>The ride loops copied from the movers when their rider revision moved. true when they were copied this frame.</summary>
        private bool RefreshLoops()
        {
            int chairRev = m_ChairPin.RiderRebuilds, tramRev = m_Tram.RiderRebuilds;
            if (chairRev == m_ChairRev && tramRev == m_TramRev)
                return false;
            m_ChairRev = chairRev;
            m_TramRev = tramRev;
            m_Loops.Clear();
            m_VehicleLoop.Clear();
            m_BaseDistSq.Clear();   // a rebuilt loop may have moved its carriers (OD-7): no stale "coming down"
            m_LoadPointSeen.Clear();   // a rebuilt loop may have a new load point: its watch starts over (SkiRiderSystem.Gate.cs)
            m_BaseLoop.Clear();
            m_ChairPin.CopyRideLoops(m_Loops);
            m_Tram.CopyRideLoops(m_Loops);
            if (m_Faults.LiftsOut > 0)
                m_Loops.RemoveAll(o => IsLiftOut(o.Base));   // a lift whose own work threw (SkiRiderSystem.Faults.cs)
            int tagged = 0;
            for (int l = 0; l < m_Loops.Count; l++)
            {
                RideLoop loop = m_Loops[l];
                if (loop.Base != Entity.Null && !m_BaseLoop.ContainsKey(loop.Base))
                    m_BaseLoop[loop.Base] = l;
                RememberStation(loop.Base);
                if (loop.Base != Entity.Null && m_Bases.Add(loop.Base))
                    QueueRingWarm(loop.Base);   // a lift built in the game (SkiRiderSystem.RingWarm.cs)
                RememberStation(loop.Top);
                byte kind = KindOf(loop);
                foreach (Entity v in loop.Vehicles)
                {
                    if (!Live(v) || EntityManager.HasComponent<Temp>(v))
                        continue;   // never a tool-preview carrier
                    m_VehicleLoop[v] = l;
                    if (EnsureTagged(v, kind))
                        tagged++;
                }
            }
            m_Tagged += tagged;
            MapTops();   // the tops that carry riders down, and their lines (SkiRiderSystem.Down.cs)
            ReposeLineAnchors();
            // Chair riders take their lift's base station as host (adoption leaves it Null until the loops are known).
            foreach (Rider r in m_Riders.Values)
                if (r.State == CustodyState.Chair && m_VehicleLoop.TryGetValue(r.Vehicle, out int vl))
                    r.Host = m_Loops[vl].Base;
            if (tagged > 0)
                Mod.Log.Info($"Riders [tag]: {tagged} carriers tagged (AmusementRideCart + SkiCustodyVehicle) on {m_Loops.Count} lifts");
            return true;
        }

        /// <summary>AmusementRideCart + SkiCustodyVehicle(kind) on a live, non-Temp carrier. True when anything was added.</summary>
        private bool EnsureTagged(Entity v, byte kind)
        {
            EntityManager em = EntityManager;
            bool added = false;
            if (!em.HasComponent<AmusementRideCart>(v))
            {
                em.AddComponent<AmusementRideCart>(v);
                added = true;
            }
            if (!em.HasComponent<SkiCustodyVehicle>(v))
            {
                em.AddComponentData(v, new SkiCustodyVehicle(kind, Entity.Null));   // SPARE-OK: a new marker on a carrier that has none
                added = true;
            }
            return added;
        }

        private byte KindOf(in RideLoop loop)
        {
            if (loop.Shuttle)
                return SkiCustodyRules.KindCarriage;
            if (loop.TypeIndex >= 0 && loop.TypeIndex < SkiCatalog.Lifts.Count && SkiCatalog.Lifts[loop.TypeIndex].Id == "gondola")
                return SkiCustodyRules.KindCabin;
            return SkiCustodyRules.KindChair;   // a T-bar too: the kind is saved, the look (LookOf) is not
        }

        /// <summary>The height of the unload deck over the terrain at <paramref name="at"/>, where a rider gets off at this top, m
        /// (StationDeckRules.UnloadDeckM). 0 = it steps onto the terrain.</summary>
        internal float StepOffM(Entity top, float3 at)
        {
            foreach (RideLoop loop in m_Loops)
            {
                if (loop.Top != top || !EntityManager.TryGetComponent(top, out Transform t))
                    continue;
                float deck = StationDeckRules.UnloadDeckM(LiftIdOf(loop), math.mul(math.conjugate(t.m_Rotation), at - t.m_Position).z);
                TerrainHeightData heights = m_Terrain.GetHeightData();
                return deck > 0f && heights.isCreated ? math.max(0f, t.m_Position.y + deck - TerrainUtils.SampleHeight(ref heights, at)) : 0f;
            }
            return 0f;
        }

        private static string LiftIdOf(in RideLoop loop) => SkiCatalog.LiftByIndex(loop.TypeIndex)?.Id;

        private SkiCustodyRules.SeatLook LookOf(in RideLoop loop) => SkiCustodyRules.LookOf(KindOf(loop), LiftIdOf(loop));

        private static int SeatsOf(in RideLoop loop)
        {
            if (loop.TypeIndex >= 0 && loop.TypeIndex < SkiCatalog.Lifts.Count)
                return math.max(1, SkiCatalog.Lifts[loop.TypeIndex].SeatsPerCarrier);
            return 4;
        }

        /// <summary>The Relative of seat <paramref name="seat"/> on a carrier of this loop: the lift type's rider datum (SkiCatalog
        /// SeatTopM / SeatZM, carriers.json seat_top_m / seat_z_m), or the legacy offset when the type is unknown.</summary>
        private float3 SeatAt(in RideLoop loop, int seat)
        {
            int seats = SeatsOf(loop);
            SkiCustodyRules.SeatLook look = LookOf(loop);
            if (loop.TypeIndex < 0 || loop.TypeIndex >= SkiCatalog.Lifts.Count)
                return SkiCustodyRules.SeatOffset(seat, seats, look == SkiCustodyRules.SeatLook.Bench);
            LiftTypeDef def = SkiCatalog.Lifts[loop.TypeIndex];
            return SkiCustodyRules.SeatOffset(seat, seats, look, def.SeatTopM, def.SeatZM);
        }

        private quaternion SeatTurn(in RideLoop loop) => SkiCustodyRules.SeatRotation(LookOf(loop));

        private ActivityType ActivityOf(in RideLoop loop) =>
            LookOf(loop) == SkiCustodyRules.SeatLook.Bench ? ActivityType.JoyRideSitting : ActivityType.Standing;

        private bool TryGate(in RideLoop loop, out bool held, out bool rowKnown) =>
            loop.Shuttle ? m_Tram.TryGetRideGate(loop.Base, loop.Top, out held, out rowKnown)
                         : m_ChairPin.TryGetRideGate(loop.Base, loop.Top, out held, out rowKnown);

        // ================================================================ adoption at load

        /// <summary>Rebuilds the rider table from the saved ride components: every resident on a live, non-placeholder vehicle that carries
        /// SkiCustodyVehicle of a kind this build drives (1-5, and 7 the lunch seat: SkiCustodyRules.AdoptsKind). Waits for the first loop
        /// rebuild so chair riders find their lift.</summary>
        /// <summary>The save's riders into the table (once per load, when the loops are known or AdoptWait ran out). true when it ran this
        /// frame; the [load] line names the frames and ms of the loop build and of the adoption.</summary>
        private bool Adopt()
        {
            if (!m_AdoptWait.Tick(m_Loops.Count))
                return false;   // the loop cache is not built yet (AdoptWait.MaxFrames at most; counted per load, not per session)
            long a0 = System.Diagnostics.Stopwatch.GetTimestamp();
            m_AdoptPending = false;
            EntityManager em = EntityManager;
            int adopted = 0, onSkiCarriers = 0, otherKinds = 0, reseated = 0;
            var slots = new Dictionary<Entity, int>();
            using (NativeArray<Entity> all = m_Seated.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity c in all)
                {
                    try
                    {
                        Entity v = em.GetComponentData<CurrentVehicle>(c).m_Vehicle;
                        if (!Live(v) || !em.HasComponent<SkiCustodyVehicle>(v) || EntityManager.IsPlaceholder(v))
                            continue;
                        SkiCustodyVehicle mark = em.GetComponentData<SkiCustodyVehicle>(v);
                        if (!SkiCustodyRules.AdoptsKind(mark.m_Kind))
                        {
                            // a skier on a run or a boot walker sits on a ski carrier (kind 6): SkiCarrierSystem adopts it (its own `Skiers
                            // [load]` line, NoteAdoptedSkier gives its day back). Any other kind is a later build's: left alone.
                            if (SkiCustodyRules.LoadSkipOf(mark.m_Kind) == SkiCustodyRules.LoadSkip.SkiCarrier)
                                onSkiCarriers++;
                            else
                                otherKinds++;
                            continue;
                        }
                        CustodyState state = SkiCustodyRules.StateOfKind(mark.m_Kind);
                        Entity citizen = em.GetComponentData<Game.Creatures.Resident>(c).m_Citizen;
                        bool sideways = false;
                        Entity host = mark.m_Host;
                        if (state == CustodyState.Chair)
                        {
                            host = m_VehicleLoop.TryGetValue(v, out int l) ? m_Loops[l].Base : Entity.Null;
                            // a save holds the seat of the build that wrote it (an older build sat FG riders on the one legacy bench offset,
                            // 0.25 m over the cushion): the seat this build gives that place on this carrier (Relative is vanilla-saved data)
                            if (host != Entity.Null && em.HasComponent<Relative>(c))
                            {
                                Relative rel = em.GetComponentData<Relative>(c);
                                float3 seat = SeatAt(m_Loops[l], slots.TryGetValue(v, out int taken) ? taken : 0);
                                sideways = StandOn(m_Loops[l], s_NoRider, citizen, out ActivityType act, out quaternion turn);
                                if (LookOf(m_Loops[l]) == SkiCustodyRules.SeatLook.Bar && em.HasComponent<RidePassengerAnimation>(c))
                                    em.SetComponentData(c, new RidePassengerAnimation { m_Activity = (byte)act });
                                if (math.distancesq(rel.m_Position, seat) > 1e-6f || math.abs(math.dot(rel.m_Rotation, turn)) < 0.99999f)
                                {
                                    rel.m_Position = seat;
                                    rel.m_Rotation = turn;
                                    em.SetComponentData(c, rel);
                                    reseated++;
                                }
                            }
                        }
                        else
                            AdoptAnchor(v, mark);
                        var r = new Rider
                        {
                            Body = c, State = state, Vehicle = v, Host = host, Sideways = sideways,
                            Citizen = citizen,
                            Lodge = em.HasComponent<Target>(c) ? em.GetComponentData<Target>(c).m_Target : Entity.Null,
                            HeldSince = m_Simulation.frameIndex,
                            ReadyAt = m_Simulation.frameIndex,
                        };
                        QueueDress(c);   // a save from before the winter outfits (SkiRiderSystem.Outfits.cs)
                        if (!AdoptsBus(r, host))
                            AdoptDay(r);
                        NoteTopLine(r);   // its anchor stands at a top: on its way down (SkiRiderSystem.Down.cs)
                        if (state == CustodyState.DeckSeat)
                            AdoptLunch(r);   // lunch over at a load; the first line pass takes it to a line or home
                        TableOf(r)[c] = r;
                        m_Load[v] = LoadOf(v) + 1;
                        slots[v] = (slots.TryGetValue(v, out int s) ? s : 0) + 1;
                        adopted++;
                    }
                    catch (Exception e)
                    {
                        if (!PutOut(c, "load", e))
                            throw;
                    }
                }
            }
            foreach (KeyValuePair<Entity, int> s in slots)
                if (m_Anchors.TryGetValue(s.Key, out Anchor a))
                    a.NextSlot = math.max(a.NextSlot, s.Value);
            // Empty anchors of a live station are reused; anchors of a gone station are retired by the next sweep.
            EntityQuery anchors = GetEntityQuery(ComponentType.ReadOnly<SkiCustodyVehicle>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Owner>());
            using (NativeArray<Entity> all = anchors.ToEntityArray(Allocator.Temp))
                foreach (Entity v in all)
                {
                    SkiCustodyVehicle mark = em.GetComponentData<SkiCustodyVehicle>(v);
                    if ((mark.m_Kind == SkiCustodyRules.KindLineAnchor || mark.m_Kind == SkiCustodyRules.KindHoldingAnchor ||
                         mark.m_Kind == SkiCustodyRules.KindDeckSeat) && !EntityManager.IsPlaceholder(v))
                        AdoptAnchor(v, mark);
                }
            m_Adopted += adopted;
            RebuildParties();   // families by household and lodge (no saved data, SkiRiderSystem.PartyLine.cs)
            foreach (Anchor a in m_LineAnchors.Values)
                m_DirtyLines.Add(a.Host);
            double adoptMs = SkiFrameCost.Ms(a0);
            Mod.Log.Info($"Riders [load]: adopted {adopted} riders from the save ({m_Anchors.Count} anchors, {m_Loops.Count} lifts known; " +
                         $"{reseated} carrier rider(s) moved to this build's seat of their lift type; " +
                         $"{onSkiCarriers} skiers on runs or boot walks, on ski carriers: the ski carrier system adopts them (its Skiers [load] line); " +
                         $"{otherKinds} on vehicles of a kind this build does not know, left alone); " +
                         FormattableString.Invariant($"load frames: the loops built at frame {m_LoadLoopsFrame} in {m_LoadLoopsMs:F2} ms, ") +
                         FormattableString.Invariant($"adopted at frame {m_Simulation.frameIndex} in {adoptMs:F2} ms, the release warm on a later frame"));
            return true;
        }

        private void AdoptAnchor(Entity v, SkiCustodyVehicle mark)
        {
            if (m_Anchors.ContainsKey(v))
                return;
            var a = new Anchor { Entity = v, Host = mark.m_Host, Kind = mark.m_Kind };
            m_Anchors[v] = a;
            // (review): InterpolatedTransform is saved as presence only (IEmptySerializable) and a hidden anchor is in no interpolation
            // pass, while a passenger draws at the anchor's InterpolatedTransform x Relative (RelativeObjectSystem.cs:167-170): set it to
            // the anchor's Transform, as AnchorAt does for a new anchor
            if (EntityManager.TryGetComponent(v, out Transform vt) && EntityManager.HasComponent<InterpolatedTransform>(v))
                EntityManager.SetComponentData(v, new InterpolatedTransform(vt));
            Dictionary<Entity, Anchor> map = AnchorMap(a.Kind);
            if (a.Host != Entity.Null && !map.ContainsKey(a.Host))
            {
                map[a.Host] = a;
                RePoseTramLine(a);
            }
        }

        /// <summary>The station (or lodge) -> anchor map of an anchor kind: line, holding or lunch seat.</summary>
        private Dictionary<Entity, Anchor> AnchorMap(byte kind) =>
            kind == SkiCustodyRules.KindLineAnchor ? m_LineAnchors : kind == SkiCustodyRules.KindDeckSeat ? m_LunchSeats : m_HoldAnchors;

        // ================================================================ the removal hook

        /// <summary>Carriers Deleted this frame (the tag stands until CleanUpSystem at the end of the frame): every rider of ours on one is
        /// held at its station or released, in this frame (SkiCustodyRules.Decide).</summary>
        private void OnCarriersDeleted()
        {
            m_DeletedScratch.Clear();
            using (NativeArray<Entity> all = m_DeletedCarts.ToEntityArray(Allocator.Temp))
                foreach (Entity v in all)
                    m_DeletedScratch.Add(v);
            m_Scratch.Clear();
            foreach (Rider r in m_Riders.Values)
                if (m_DeletedScratch.Contains(r.Vehicle))
                    m_Scratch.Add(r);
            // bus guests: BusHosts, in this frame, once their anchor is out of m_Anchors
            foreach (Entity v in m_DeletedScratch)
            {
                if (m_Anchors.TryGetValue(v, out Anchor a))
                    DropAnchor(a);
                m_Load.Remove(v);
                m_VehicleLoop.Remove(v);
                m_BaseDistSq.Remove(v);
            }
            if (m_Scratch.Count == 0)
                return;
            bool deleteAll = SkiDeleteAllSystem.RanThisFrame;
            int held = 0, released = 0, gone = 0, lunchEnded = 0;
            foreach (Rider r in m_Scratch)
            {
                try
                {
                    if (!RiderLive(r))
                    {
                        gone++;
                        continue;
                    }
                    if (r.Down && !deleteAll)
                    {
                        EndRideDown(r, Entity.Null);   // its cabin or its line at the top is gone: the hidden trip home, no hold at the base
                        released++;
                        continue;
                    }
                    bool hostStands = Live(r.Host);
                    CustodyOutcome o = SkiCustodyRules.Decide(r.State, CustodyEvent.CarrierDeleted, hostStands, deleteAll);
                    if (r.State == CustodyState.DeckSeat)
                    {
                        // the lunch seat deleted: the lunch ends now (its end path), Delete all releases at the lift base walk lanes
                        if (LunchEvent(r, o))
                            released++;
                        else
                            lunchEnded++;
                        continue;
                    }
                    Anchor hold = o == CustodyOutcome.Hold ? AnchorAt(r.Host, SkiCustodyRules.KindHoldingAnchor) : null;
                    if (hold != null)
                    {
                        Hand(r, hold.Entity, SkiCustodyRules.SlotOffset(hold.NextSlot++), ActivityType.Standing);
                        r.State = CustodyState.Holding;
                        r.HeldSince = m_Simulation.frameIndex;
                        held++;
                    }
                    else
                    {
                        ReleaseRider(r, null);
                        released++;
                    }
                }
                catch (Exception e)
                {
                    if (!PutOut(r.Body, "carrier gone", e))
                        throw;
                }
            }
            m_Events++;
            m_Handoffs += held;
            m_ReleasedEvent += released;
            Mod.Log.Info($"Riders [event]: {m_DeletedScratch.Count} carriers deleted with {m_Scratch.Count} riders of ours: held {held} at their " +
                         $"stations, released {released}{(deleteAll ? " (Delete all)" : "")}, {lunchEnded} lunches ended, {gone} already gone, at frame {m_Simulation.frameIndex}");
        }

        // ================================================================ board and unload

        private void Proximity()
        {
            EntityManager em = EntityManager;
            uint now = m_Simulation.frameIndex;
            DropMissedSeams();
            bool synced = false;   // the first Transform read waits for the Transform writers (SkiWaitProbe.ProximityWaitMs)
            for (int l = 0; l < m_Loops.Count; l++)
            {
                Entity guarded = m_Loops[l].Base;
                try
                {
                    FaultAt("lift");
                    RideLoop loop = m_Loops[l];
                    if (!Live(loop.Base) || loop.Vehicles.Length == 0)
                        continue;
                    bool waiting = (m_LineAnchors.TryGetValue(loop.Base, out Anchor line) && LoadOf(line.Entity) > 0) |
                                   (m_HoldAnchors.TryGetValue(loop.Base, out Anchor hold) && LoadOf(hold.Entity) > 0);
                    bool h = TryGate(loop, out bool gateHeld, out _) && gateHeld;
                    bool held = h || IsLiftClosedForRiders(loop.Base, loop.Top);
                    bool dayOpen = DayBoardingOpen(loop);
                    // a closed tram (the player's Close, a debris or storm close, its area closed) unloads a cabin docked at its base
                    bool closeOff = loop.Shuttle && (IsLiftClosedForLoop(loop.Base, loop.Top) || (m_Charge != null && m_Charge.IsLiftClosed(loop.Base, loop.Top)));
                    if (!synced)
                    {
                        synced = true;
                        long w0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        em.CompleteDependencyBeforeRO<Transform>();
                        SkiWaitProbe.ProximityWaitMs += SkiFrameCost.Ms(w0);
                    }
                    float3 basePos = em.GetComponentData<Transform>(loop.Base).m_Position;
                    float3 topPos = Live(loop.Top) ? em.GetComponentData<Transform>(loop.Top).m_Position : new float3(float.NaN);
                    int seats = SeatsOf(loop);
                    string liftId = LiftIdOf(loop);
                    uint ride = 0u;
                    if (held)
                        PauseLoadPointWatch(loop.Base, now);
                    bool downWaits = TopLineOf(loop, out Anchor downLine);   // the ride down asks the lift itself, never the hours or a close
                    if (downWaits && h)
                        PauseLoadPointWatch(loop.Top, now);
                    foreach (Entity v in loop.Vehicles)
                    {
                        if (!Live(v))
                            continue;
                        float3 p = em.GetComponentData<Transform>(v).m_Position;
                        float baseD2 = math.distancesq(p.xz, basePos.xz);
                        // coming down = closer to the base than at the last pass (a chair's bullwheel and the tram alike)
                        bool comingDown = m_BaseDistSq.TryGetValue(v, out float lastD2) && baseD2 < lastD2 - 0.01f;
                        m_BaseDistSq[v] = baseD2;
                        bool atBase = baseD2 < StationRadiusM * StationRadiusM;
                        if (atBase && LoadOf(v) > 0 && (comingDown || DownAboard(v)))
                        {
                            if (ride == 0u)
                                ride = RideFramesOf(loop);
                            long u0 = System.Diagnostics.Stopwatch.GetTimestamp();
                            UnloadAtBase(loop, v, ride, comingDown);
                            SkiWaitProbe.ProximityUnloadMs += SkiFrameCost.Ms(u0);
                            SkiWaitProbe.ProximityUnloads++;
                        }
                        else if (closeOff && atBase && SkiLiftDayRules.OffAtBaseOnClose(closeOff, m_Tram.CabinDocksAtBase(v), LoadOf(v)))
                        {
                            CloseUnloadAtBase(loop, v, now);
                        }
                        // a chair or a gondola cabin takes riders at the load point only (SkiRiderSystem.Gate.cs), not anywhere in the
                        // station radius: one carrier at a time, so lines form when riders come faster than the lift loads; a tram
                        // boards in its hall
                        bool atLoad = atBase && !loop.Shuttle && AtLoadPoint(loop, p, now);
                        bool offPoint = waiting && !held && atBase && !loop.Shuttle && !atLoad && LoadPointLost(loop, now);
                        if (waiting && !held && atBase && (loop.Shuttle || atLoad || offPoint))
                        {
                            if (offPoint)
                                m_LoadPointMisses++;
                            long b0 = System.Diagnostics.Stopwatch.GetTimestamp();
                            waiting = BoardFrom(loop, v, seats, hold, line, dayOpen);
                            SkiWaitProbe.ProximityBoardMs += SkiFrameCost.Ms(b0);
                            SkiWaitProbe.ProximityBoards++;
                        }
                        else if (!math.isnan(topPos.x) && LoadOf(v) > 0 && SkiCustodyRules.UnloadsAtTop(liftId, math.distancesq(p.xz, topPos.xz), comingDown))
                        {
                            long u0 = System.Diagnostics.Stopwatch.GetTimestamp();
                            UnloadAtTop(loop, v);
                            SkiWaitProbe.ProximityUnloadMs += SkiFrameCost.Ms(u0);
                            SkiWaitProbe.ProximityUnloads++;
                        }
                        if (downWaits && !math.isnan(topPos.x) && math.distancesq(p.xz, topPos.xz) < StationRadiusM * StationRadiusM && AtTopLoadPoint(loop, p, now))
                            BoardDown(loop, v, seats, downLine, h, now);
                    }
                }
                catch (Exception e)
                {
                    if (!PutLiftOut(guarded, "lift", e))
                        throw;
                }
            }
        }

        /// <summary>Fills the free seats of carrier v from the holding anchor first, then the line (slot order). True while riders wait.</summary>
        private bool BoardFrom(in RideLoop loop, Entity v, int seats, Anchor hold, Anchor line, bool dayOpen)
        {
            int used = LoadOf(v);
            if (used >= seats)
                return true;
            uint now = m_Simulation.frameIndex;
            m_Scratch.Clear();
            int waitingNotReady = 0, lineSeen = 0;   // lineSeen: the people in line here now, the hub's count (DayCounts line + held)
            // a base arrival is a lunch decision point, asked by the line pass. This pass runs first and twice as often, so a
            // ready taker waits in line until it was asked (HoldForLunchAsk: one line pass, at most AskHoldFrames)
            int lunchDay = 0, lunchMinute = 0;
            bool lunchAsk = dayOpen && LunchAskOpen(out lunchDay, out lunchMinute);
            foreach (Rider r in m_Riders.Values)
            {
                if (!((hold != null && r.Vehicle == hold.Entity) || (line != null && r.Vehicle == line.Entity)))
                    continue;
                if (r.Down)
                    continue;   // it waited here for the ride down before a lift started at this top: DownPass sends it home
                if (!r.Leaving && SkiLiftDayRules.AtOrAfter(now, r.ReadyAt))
                    lineSeen++;
                // only riders standing in line board: not one still walking or skiing down (ReadyAt ahead), not one leaving, and a
                // day skier only while the area is open and the lift hours have begun
                if (r.HomeWait)
                    continue;   // a family member going home stands in the corral, never boards
                if (r.Leaving || !SkiLiftDayRules.AtOrAfter(now, r.ReadyAt) || (r.Day && !dayOpen))
                {
                    waitingNotReady++;
                    continue;
                }
                // a line rider boards from the load gate only (SkiRiderSystem.Gate.cs): seen in its corral slot, then skated up; a
                // ready rider the line has not drawn yet gets its line laid out by the next line pass
                if (r.State == CustodyState.Line && !r.Patrol && !LineMayBoard(r, loop.Shuttle, now))
                {
                    if (r.LaidOutAt == 0u && line != null)
                        m_DirtyLines.Add(loop.Base);
                    waitingNotReady++;
                    continue;
                }
                // On long lifts a day rider boards only up to its deadline (never after closing) and when its
                // ride ends within its deadline + grace (the line pass sends it home)
                if (r.Day && !SkiLiftDayRules.MayBoard(now, LiftDeadlineOf(r), RideFramesOf(loop)))
                    continue;
                if (lunchAsk && HoldForLunchAsk(r, lunchDay, lunchMinute, now))
                {
                    waitingNotReady++;   // still waiting: the next board pass boards it once the line pass asked
                    continue;
                }
                m_Scratch.Add(r);
            }
            // families stand together (party key) and board one carrier when they fit, after their regroup (SkiRiderSystem.PartyLine.cs)
            PartyLineKeys(m_Scratch);
            // a sweep patroller boards ahead of the public line (the staff lane), then the line order
            m_Scratch.Sort((a, b) => a.Patrol != b.Patrol ? (a.Patrol ? -1 : 1) : CompareLine(a, b, true));
            EnsureTagged(v, KindOf(loop));
            PlanPartySeats(loop.Base, used, seats, now);
            ulong taken = SeatsTaken(loop, v, seats);   // the seats riders still on it hold (0 for an empty chair, no scan)
            m_BoardedScratch.Clear();
            int boarded = 0, fromLine = 0;
            // the day ledger's rides (boardings from the line only) and longest line (lineSeen)
            foreach (int i in m_BoardPlan)
            {
                try
                {
                    FaultAt("ride");
                    Rider r = m_Scratch[i];
                    if (used >= seats)
                        break;
                    if (!RiderLive(r))
                        continue;
                    // a rider from the gate takes the seat of its place in the group (the chair comes from behind it), else the first free
                    int col = r.GatePlace >= 0 && seats > 0 ? r.GatePlace % seats : -1;
                    int seat = col >= 0 && col < 64 && (taken & (1UL << col)) == 0UL ? col : SkiCustodyRules.FreeSeat(taken, seats);
                    if (seat < 0)
                        break;
                    taken = SkiCustodyRules.Take(taken, seat);
                    m_BoardedScratch.Add(r);
                    bool fromHold = r.State == CustodyState.Holding;
                    if (!fromHold)
                        fromLine++;
                    NoteGateBoarding(r, loop.Shuttle, now);
                    bool sideways = StandOn(loop, r, r.Citizen, out ActivityType act, out quaternion turn);
                    Hand(r, v, SeatAt(loop, seat), act, turn);
                    r.Sideways = sideways;
                    used++;
                    Show(r);   // a rider past the drawn slots rides visible
                    r.State = CustodyState.Chair;
                    r.Host = loop.Base;
                    r.BoardedAt = now;
                    // a skier of the day counts at its first boarding from the line (the ledger skips one it saw today); a
                    // patroller is no skier, and of the visitors on an outing only those on a lift that carries sightseers may be none
                    if (!fromHold && !r.Patrol && !(r.Outing && RunsForSights(loop)))
                    {
                        SkiResortDaySystem.Current?.NoteBoardedSkier(r.Body, loop.Base);
                        if (!r.Outing)
                            OpeningGuideSystem.Current?.NoteSkier(loop.Base);
                    }
                    boarded++;
                    m_Boarded++;
                    if (fromHold)
                        m_Reboarded++;
                }
                catch (Exception e)
                {
                    if (!PutOut(m_Scratch[i].Body, "boarding", e))
                        throw;
                }
            }
            AfterPartyBoard(m_BoardedScratch, seats);
            if (hold != null && LoadOf(hold.Entity) == 0)
                hold.NextSlot = 0;
            if (line != null && LoadOf(line.Entity) == 0)
                line.NextSlot = 0;
            if (boarded > 0)
                m_DirtyLines.Add(loop.Base);
            if (fromLine > 0)
            {
                SkiResortDaySystem.Current?.NoteBoarded(loop.Base, fromLine, lineSeen);
                SkiSeasonReportSystem.Current?.NoteRides(loop.Base, fromLine);
            }
            return m_Scratch.Count > boarded || waitingNotReady > 0;
        }

        /// <summary>The riders of a carrier coming down into the base get off there (SkiLiftDayRules.OffAtBase): seated on the down
        /// side (the even-spacing restart at a load moves the chairs, OD-7) or past an unreached top, they do not ride the whole loop
        /// again. A day rider takes its line at the base (ready now: it boards again, or the line pass reroutes it from a closed lift or
        /// sends it home at its deadline); any other rider is released at the base. A rider who just boarded (on its way up) stays on.</summary>
        private void UnloadAtBase(in RideLoop loop, Entity v, uint rideFrames, bool comingDown)
        {
            uint now = m_Simulation.frameIndex;
            m_Scratch.Clear();
            foreach (Rider r in m_Riders.Values)
                if (r.Vehicle == v && r.State == CustodyState.Chair && !r.RideOn && !r.Through && RideDownRules.OffAtBase(r.Down, comingDown, r.BoardedAt, now, rideFrames) && !ComesOverSeam(r))
                    m_Scratch.Add(r);
            if (m_Scratch.Count == 0)
                return;
            Anchor line = AnchorAt(loop.Base, SkiCustodyRules.KindLineAnchor);
            foreach (Rider r in m_Scratch)
            {
                try
                {
                    if (!RiderLive(r) || StayDown(loop, r))
                        continue;
                    m_OffAtBase++;
                    OffAtBase(loop, r, line, now);
                }
                catch (Exception e)
                {
                    if (!PutOut(r.Body, "off at the base", e))
                        throw;
                }
            }
        }

        /// <summary>A closed tram's cabin docked at its base (SkiLiftDayRules.OffAtBaseOnClose): every rider of ours gets off there as at
        /// an arrival (OffAtBase: a day rider takes its line, where the line pass reroutes it from the closed lift or sends it home; any
        /// other rider is released at the base). The tram re-gates at its next poll and holds at the dock, so the station reads
        /// Closed once no cabin carries riders. A cabin on its way up finishes the trip (not docked). One line per event.</summary>
        private void CloseUnloadAtBase(in RideLoop loop, Entity v, uint now)
        {
            m_Scratch.Clear();
            foreach (Rider r in m_Riders.Values)
                if (r.Vehicle == v && r.State == CustodyState.Chair && !r.RideOn)
                    m_Scratch.Add(r);
            if (m_Scratch.Count == 0)
                return;
            Anchor line = AnchorAt(loop.Base, SkiCustodyRules.KindLineAnchor);
            int n = 0, toLine = 0;
            foreach (Rider r in m_Scratch)
            {
                try
                {
                    if (!RiderLive(r))
                        continue;
                    if (r.Day && line != null)
                        toLine++;
                    OffAtBase(loop, r, line, now);
                    n++;
                }
                catch (Exception e)
                {
                    if (!PutOut(r.Body, "off a closed tram", e))
                        throw;
                }
            }
            if (n == 0)
                return;
            m_CloseOffAtBase += n;
            m_Tram.RegateSoon();
            LogAfterFrame($"Riders [service]: tram at station {loop.Base.Index}:{loop.Base.Version} closed with a cabin at its base: {n} rider(s) " +
                          $"got off there ({toLine} to its line, {n - toLine} released), at frame {now}");
        }

        /// <summary>One chair rider off at the base: a day rider takes its line (ready now: it boards again, or the line pass reroutes it
        /// from a closed lift or sends it home at its deadline); any other rider is released at the base. The caller checked
        /// RiderLive.</summary>
        private void OffAtBase(in RideLoop loop, Rider r, Anchor line, uint now)
        {
            r.BoardedAt = 0;
            bool goesHome = r.Down && r.DownHome, rodeDown = r.Down;
            if (r.Down)
                m_RodeDown++;
            r.Down = r.DownHome = false;
            if (rodeDown && RideOnDown(r, loop.Base, goesHome))
                return;   // a mid station: into the line of the lower lift
            if (r.Day && line != null)
            {
                Hand(r, line.Entity, float3.zero, ActivityType.Standing);
                r.State = CustodyState.Line;
                r.Host = loop.Base;
                r.HeldSince = now;
                r.ReadyAt = now;
                Hide(r);   // LayOutLine places and shows it
                if (goesHome)
                    HomeAfterRide(r, now);
                m_DirtyLines.Add(loop.Base);
                return;
            }
            ReleaseRider(r, null, loop.Base);
        }

        /// <summary>A lift whose top is really blocked (HazardRules.DownloadsRiders: every run from the top closed, no transfer,
        /// not a timed Control wait) for TopBlockDownloadFrames downloads its chair riders: each gets off at the base as on a carrier
        /// coming down (OffAtBase). Otherwise they would ride up to the blocked top and take the hidden lap there: on a 2.8-hour chair that keeps
        /// them seated for hours. The carriers keep running empty (LD-H-3).</summary>
        private void TopBlockPass(uint now)
        {
            if (m_TopBlockedSince.Count == 0)
                return;
            for (int l = 0; l < m_Loops.Count; l++)
            {
                Entity guarded = m_Loops[l].Base;
                try
                {
                    RideLoop loop = m_Loops[l];
                    if (!m_TopBlockedSince.TryGetValue(loop.Base, out uint since) ||
                        !HazardRules.DownloadsRiders(m_TopBlocked.Contains(loop.Base), m_TopWaits.Contains(loop.Base), since, now))
                        continue;
                    bool ridesDown = RidesDown(loop);   // a gondola or tram: who can ride down stays in, up and back down (SkiRiderSystem.Down.cs)
                    m_Scratch.Clear();
                    foreach (Rider r in m_Riders.Values)
                        if (r.State == CustodyState.Chair && !r.RideOn && !r.Through && m_VehicleLoop.TryGetValue(r.Vehicle, out int vl) && vl == l &&
                            !(ridesDown && (r.Down || RideDownRules.Fits(r.Day, PartyOfRider(r.Body) == null))))
                            m_Scratch.Add(r);
                    if (m_Scratch.Count == 0)
                        continue;
                    Anchor line = AnchorAt(loop.Base, SkiCustodyRules.KindLineAnchor);
                    int n = 0, toLine = 0;
                    foreach (Rider r in m_Scratch)
                    {
                        try
                        {
                            if (!RiderLive(r))
                                continue;
                            bool day = r.Day && line != null;
                            OffAtBase(loop, r, line, now);
                            n++;
                            if (day)
                                toLine++;
                        }
                        catch (Exception e)
                        {
                            if (!PutOut(r.Body, "off under a blocked top", e))
                                throw;
                        }
                    }
                    m_Downloaded += n;
                    Mod.Log.Info($"Riders [top] lift at station {loop.Base.Index}:{loop.Base.Version}: top blocked for {unchecked(now - since)} frames — " +
                                 $"took {n} riders off its chairs at the base ({toLine} to its line, {n - toLine} released) at frame {now}");
                }
                catch (Exception e)
                {
                    if (!PutLiftOut(guarded, "blocked top", e))
                        throw;
                }
            }
        }

        private void UnloadAtTop(in RideLoop loop, Entity v)
        {
            m_Scratch.Clear();
            foreach (Rider r in m_Riders.Values)
                if (r.Vehicle == v && r.State == CustodyState.Chair && !r.RideOn && !r.Down && !r.Through)
                    m_Scratch.Add(r);
            foreach (Rider r in m_Scratch)
            {
                try
                {
                    if (!RiderLive(r))
                        continue;
                    CountRideUp(loop, r);
                    uint boardedAt = r.BoardedAt;
                    r.BoardedAt = 0;
                    // An area closed for the season hands nobody to a ski carrier (a summer tram's sightseers never ski the grass, a
                    // cat track included): a day rider takes the hidden way down, any other is released at the top
                    Func<Entity, Entity, bool> handoff = SeasonClosedAt(loop) ? null : TopHandoff;
                    if (r.Day)
                    {
                        // the ski-down IS the lap's way down. The lap bookkeeping first: only the deadline or the lodge gone
                        // send the rider home, after a last run when it fits (LastRun). A closed lift with day left is a lap too: a ski carrier, else the hidden run down and the lift day's
                        // reroute from the line. A lap counts either way.
                        TopExit exit = DayExitAtTop(loop, r);
                        if (exit == TopExit.Lap && PartyLeaving(r.Body))
                            exit = TopExit.Leave;   // its party went home from a line (one decision per party)
                        if (exit == TopExit.Lap && TryLunch(r, loop.Top, true, loop.Base))
                            continue;   // lunch at a lodge linked to this top (SkiRiderSystem.Lunch.cs)
                        if (handoff != null && (exit == TopExit.Lap || LastRun(loop, r)) && handoff(r.Body, loop.Top))
                        {
                            if (r.Through)
                            {
                                r.BoardedAt = boardedAt;
                                continue;   // it stays seated at this mid station (SkiCarrierSystem.OnTopHandoff, StayUp)
                            }
                            if (exit == TopExit.Leave)
                                m_LastRuns++;
                            NoteOnCarrier(r, loop.Base);   // HandOff removed it from the table: keep its day for TakeIntoLine
                            m_Laps++;
                            m_SkiLaps++;
                            continue;
                        }
                        if (RideOnUp(loop, r, exit))
                        {
                            if (r.Through)
                                r.BoardedAt = boardedAt;
                            continue;   // a sightseer at a mid station: on with the upper lift, seated or from its line (SkiRiderSystem.Down.cs)
                        }
                        if (RideDown(loop, r, exit))
                            continue;   // no way to ski from a gondola or tram top: the line for the ride down (SkiRiderSystem.Down.cs)
                        if (DayAtTop(loop, r, exit))
                            continue;   // a hidden lap or the way home on the line anchor
                    }
                    else if (handoff != null && handoff(r.Body, loop.Top))
                    {
                        if (r.Through)
                            r.BoardedAt = boardedAt;
                        else
                            NoteOnCarrier(r, loop.Base);
                        continue;   // a ski carrier took it (HandOff removed it from the table)
                    }
                    ReleaseRider(r, null, loop.Top);   // unloaded at the top: the top station's walk lanes; none in reach -> the base lane
                    m_ReleasedTop++;
                }
                catch (Exception e)
                {
                    if (!PutOut(r.Body, "off at the top", e))
                        throw;
                }
            }
        }

        // ================================================================ sweep: vanished, host gone, hold window, power

        private void Sweep()
        {
            uint now = m_Simulation.frameIndex;
            // 1. vanished or taken: the game removed the creature, or someone else moved it off our vehicle
            m_Scratch.Clear();
            foreach (Rider r in m_Riders.Values)
                m_Scratch.Add(r);
            int vanished = 0, hostGone = 0, timedOut = 0;
            foreach (Rider r in m_Scratch)
            {
                try
                {
                    if (!RiderLive(r))
                    {
                        vanished++;
                        continue;
                    }
                    // 2. the host station gone (bulldozed, Delete all): release in place (HostRemoved)
                    if (r.Host != Entity.Null && !Live(r.Host))
                    {
                        if (r.State == CustodyState.DeckSeat)
                        {
                            // the lodge gone (LunchHostCheck missed it): the lunch ends; Delete all releases at the lift base
                            LunchEvent(r, SkiCustodyRules.Decide(r.State, CustodyEvent.HostRemoved, false, SkiDeleteAllSystem.RanThisFrame));
                            continue;
                        }
                        ReleaseRider(r, null);
                        hostGone++;
                        continue;
                    }
                    // 2b.: every custody state needs an end: a lunch seated longer than LunchMaxFrames takes its end path
                    if (r.State == CustodyState.DeckSeat && LunchWatchdog(r, now))
                        continue;
                    // 3. the hold window (a line at a station whose lift is gone waits the same window)
                    if ((r.State == CustodyState.Holding || (r.State == CustodyState.Line && !m_BaseLoop.ContainsKey(r.Host))) &&
                        SkiCustodyRules.HoldExpired(r.HeldSince, now))
                    {
                        // a station no lift of this session had as its base may be a top without a road (a load without that lift): the lodge;
                        // so may the top of a running lift whose own lift up from there is gone
                        if (r.State == CustodyState.Line && (!m_Bases.Contains(r.Host) || m_TopLoop.ContainsKey(r.Host)) && r.Day && LodgeStands(r.Lodge))
                            LeaveNow(r, now);
                        else
                            ReleaseRider(r, null);
                        timedOut++;
                        continue;
                    }
                    // 3b. a chair whose loop is gone (a section left standing, the line unclosed): the rider stays seated through the hold
                    // window (a redo brings the loop back and the chair moves on), then is released. Without this rule riders
                    // would sit on standing chairs of a broken line.
                    if (r.State == CustodyState.Chair)
                    {
                        if (m_VehicleLoop.ContainsKey(r.Vehicle))
                            r.Loopless = false;
                        else if (!r.Loopless)
                        {
                            r.Loopless = true;
                            r.LooplessSince = now;
                        }
                        else if (SkiCustodyRules.HoldExpired(r.LooplessSince, now))
                        {
                            ReleaseRider(r, null);
                            timedOut++;
                        }
                    }
                }
                catch (Exception e)
                {
                    if (!PutOut(r.Body, "sweep", e))
                        throw;
                }
            }
            if (vanished > 0 && m_VanishedLogged++ < 20)
                Mod.Log.Info($"Riders [vanished]: {vanished} riders the game removed (citizen died, moved out or deleted) dropped, seats freed, at frame {now}");
            if (hostGone > 0)
            {
                m_ReleasedHost += hostGone;
                Mod.Log.Info($"Riders [host]: station gone — released {hostGone} riders in place at frame {now}");
            }
            if (timedOut > 0)
            {
                m_ReleasedHold += timedOut;
                Mod.Log.Info($"Riders [hold]: {timedOut} riders timed out after the hold window (held or in line with no carrier, or on standing chairs of a lift with no running loop) — released at frame {now}");
            }
            // 4. anchors of a gone station retire (their riders were released above)
            foreach (Anchor a in m_Anchors.Values)
                if (!Live(a.Host) && !m_Retire.Contains(a.Entity))
                    m_Retire.Add(a.Entity);
            // 4b.: the lunch break off: empty lunch seats retire (also without riders, when no line pass runs)
            if (m_LunchSeats.Count > 0 && !LunchOn)
                RetireIdleLunchSeats();
            // 5. the power / closed debounce per lift
            PowerPass(now);
            // 6. a lift whose top stays blocked downloads its chair riders at the base
            TopBlockPass(now);
        }

        private void PowerPass(uint now)
        {
            bool ready = m_ChairPin.RiderGateReady;
            for (int l = 0; l < m_Loops.Count; l++)
            {
                Entity guarded = m_Loops[l].Base;
                try
                {
                    RideLoop loop = m_Loops[l];
                    bool known = TryGate(loop, out bool held, out bool rowKnown);
                    if (m_DevHoldBase != Entity.Null && loop.Base == m_DevHoldBase)
                        known = held = rowKnown = true;   // dev seam (DevHold): this loop reads as held
                    var key = (loop.Base, loop.Top);
                    m_Debounce.TryGetValue(key, out PowerDebounce d);
                    bool fire = d.Step(known && held ? LoopGate.Hold : LoopGate.Run, ready, known && rowKnown, now);
                    m_Debounce[key] = d;
                    if (!fire)
                        continue;
                    int n = 0;
                    m_Scratch.Clear();
                    foreach (Rider r in m_Riders.Values)
                        if (r.State == CustodyState.Chair && m_VehicleLoop.TryGetValue(r.Vehicle, out int vl) && vl == l)
                            m_Scratch.Add(r);
                    foreach (Rider r in m_Scratch)
                    {
                        try
                        {
                            if (!RiderLive(r))
                                continue;
                            ReleaseRider(r, null);
                            n++;
                        }
                        catch (Exception e)
                        {
                            if (!PutOut(r.Body, "power", e))
                                throw;
                        }
                    }
                    m_ReleasedPower += n;
                    Mod.Log.Info($"Riders [power]: lift at station {loop.Base.Index}:{loop.Base.Version} held (no power or closed) for " +
                                 $"{SkiCustodyRules.PowerReleaseFrames} frames — released {n} riders from its carriers at frame {now}");
                    if (n > 0)
                        SkiResortDaySystem.Current?.NoteHazardEvent(Entity.Null, SkiDayEventKind.RidersReleased, loop.Base, n);   // Today's event line
                }
                catch (Exception e)
                {
                    if (!PutLiftOut(guarded, "power", e))
                        throw;
                }
            }
        }

        // ================================================================ primitives

        /// <summary>Custody may take this creature: a live resident, on foot, in no table, and in no walking group (vanilla walks a follower
        /// into and out of its leader's vehicle; SkiRiderSystem.Group.cs: custody never takes a group member).</summary>
        private bool CanSeat(Entity c)
        {
            EntityManager em = EntityManager;
            return Live(c) && em.HasComponent<Game.Creatures.Resident>(c) && !em.HasComponent<CurrentVehicle>(c) && !TryRider(c, out _) &&
                   !em.HasComponent<Temp>(c) && (!m_GroupGuard || !InWalkingGroup(em, c)) && !IsFaultGuest(c);
        }

        /// <summary>Takes a walker out of its place the way vanilla boarding does: out of its lane's LaneObject buffer when it walks on a
        /// lane, else out of the moving search tree. Every write that moves a walker off its lane (seat, the control placement) calls it
        /// first; a walker left in a lane's buffer after its HumanCurrentLane changed stays there as a stale entry, and a dead one after
        /// its deletion.</summary>
        private void LeaveWalkPlace(Entity c)
        {
            EntityManager em = EntityManager;
            Entity lane = em.HasComponent<HumanCurrentLane>(c) ? em.GetComponentData<HumanCurrentLane>(c).m_Lane : Entity.Null;
            if (lane != Entity.Null && em.Exists(lane) && em.HasBuffer<LaneObject>(lane))
                NetUtils.RemoveLaneObject(em.GetBuffer<LaneObject>(lane), c);
            else
            {
                NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = m_Search.GetMovingSearchTree(false, out JobHandle deps);
                long w0 = System.Diagnostics.Stopwatch.GetTimestamp();
                deps.Complete();
                SkiWaitProbe.TreeWaitMs += SkiFrameCost.Ms(w0);
                SkiWaitProbe.TreeWaits++;
                tree.TryRemove(c);
            }
        }

        /// <summary>Vanilla boarding onto our vehicle (the header's "seat").</summary>
        private void Board(Rider r, Entity vehicle, float3 offset, ActivityType activity) => Board(r, vehicle, offset, activity, quaternion.identity);

        private void Board(Rider r, Entity vehicle, float3 offset, ActivityType activity, quaternion turn)
        {
            EntityManager em = EntityManager;
            Entity c = r.Body;
            Game.Creatures.Resident res = em.GetComponentData<Game.Creatures.Resident>(c);
            r.Citizen = res.m_Citizen;
            r.Lodge = em.HasComponent<Target>(c) ? em.GetComponentData<Target>(c).m_Target : Entity.Null;
            DressRider(r);   // the winter outfit, before the seat set re-picks it (SkiRiderSystem.Outfits.cs)
            res.m_Flags &= ~SkiCustodyRelease.SeatClearFlags;   // Disembarking among them: vanilla would walk the rider out of our vehicle
            res.m_Flags |= ResidentFlags.InVehicle;
            res.m_Timer = 0;
            em.SetComponentData(c, res);
            LeaveWalkPlace(c);
            // one archetype change per type set, not nine one-type changes (3 adds, 4 removes, 2 tags). Each change moves the walker to
            // another archetype, and an archetype the process never made before is created then and matched against every entity query of
            // the world (Unity.Entities), so the first boardings paid for up to nine new archetypes each. The end state is the same: the
            // grounded locomotion set off (m_Grounded), the seat set on (m_SeatSet: the three seat components and the two update tags),
            // then the seat values.
            long b0 = System.Diagnostics.Stopwatch.GetTimestamp();
            em.RemoveComponent(c, m_Grounded);
            em.AddComponent(c, m_SeatSet);
            em.SetComponentData(c, new CurrentVehicle(vehicle, CreatureVehicleFlags.Ready));
            em.SetComponentData(c, new Relative { m_Position = offset, m_Rotation = turn, m_BoneIndex = new int3(0, -1, -1) });
            em.SetComponentData(c, new RidePassengerAnimation { m_Activity = (byte)activity });
            SkiWaitProbe.Boards++;
            SkiWaitProbe.BoardMs += SkiFrameCost.Ms(b0);
            if (r.Citizen != Entity.Null && em.Exists(r.Citizen) && !em.HasComponent<EngagedInActivity>(r.Citizen))
                em.AddComponent<EngagedInActivity>(r.Citizen);
            r.Vehicle = vehicle;
            TableOf(r)[c] = r;
            m_Load[vehicle] = LoadOf(vehicle) + 1;
            m_Seated_++;
        }

        /// <summary>One Set of CurrentVehicle + Relative + RidePassengerAnimation (the header's "hand").</summary>
        private void Hand(Rider r, Entity vehicle, float3 offset, ActivityType activity) => Hand(r, vehicle, offset, activity, quaternion.identity);

        private void Hand(Rider r, Entity vehicle, float3 offset, ActivityType activity, quaternion turn)
        {
            EntityManager em = EntityManager;
            Entity c = r.Body;
            ClearGate(r);   // a new place: the line layout and the gate start over (SkiRiderSystem.Gate.cs)
            r.Through = false;
            r.Sideways = false;
            r.Leg = LegOnly;
            em.SetComponentData(c, new CurrentVehicle(vehicle, CreatureVehicleFlags.Ready));   // SEAT-OK: a hand between our vehicles (seated by Board)
            Place(em, c, new Relative { m_Position = offset, m_Rotation = turn, m_BoneIndex = new int3(0, -1, -1) });
            if (em.HasComponent<RidePassengerAnimation>(c))
                em.SetComponentData(c, new RidePassengerAnimation { m_Activity = (byte)activity });
            Unload(r.Vehicle);
            r.Vehicle = vehicle;
            m_Load[vehicle] = LoadOf(vehicle) + 1;
        }

        /// <summary>The vanilla release (the header's "release") at the release spot (SkiCustodyRules.PickReleaseSpot): the
        /// nearest walk lane of the host station, else the nearest walk lane within NearLaneRangeM, else the composed pose on the terrain.
        /// The lane itself is vanilla's pick: HumanCurrentLane(Obsolete) makes HumanNavigationSystem.TryFindCurrentLane snap the rider to
        /// the nearest lane around its position, as AmusementRideReleaseUtils.PlaceAtVirtualRideExit does with FindLane. We only choose
        /// the position. Drops the rider from the table.</summary>
        /// <param name="spotStation">The station the rider steps off at (a top unload names the top); default = r.Host, the base. The
        /// reference point stays the composed pose.</param>
        /// <param name="spotHost">Release at this building's walk lanes, near ITS position (the rider's lodge at the day's end: the
        /// rider walked there hidden); it replaces spotStation. Null or gone = the station rule above. The base tier (r.Host's walk lanes,
        /// widened ladder) stays the fallback either way.</param>
        /// <param name="endVisit">The day is over: the citizen's Leisure at its lodge ends (vanilla's removal, CitizenBehaviorSystem.cs:783
        /// / :849 1.7.0f1), so the visit does not pause on the hill.</param>
        /// <param name="stand">A place in an area with a walk lane (BesideBus), taken as it is. Null = the rules above.</param>
        private void ReleaseRider(Rider r, string why, Entity spotStation = default, Entity spotHost = default, bool endVisit = false, float3? stand = null)
        {
            EntityManager em = EntityManager;
            Entity c = r.Body;
            if (!RiderLive(r))
                return;
            long r0 = System.Diagnostics.Stopwatch.GetTimestamp();
            Transform world = Compose(em, c);
            SkiWaitProbe.ComposeMs += SkiFrameCost.Ms(r0);
            // r.Host is the base station of the rider's lift (chairs, cabins, line and holding anchors): the base lane of the no-lane rule.
            // A power cut, the hold window, a gone host and Delete all release at the base (spotStation default); a top unload names the top.
            // a lunch rider's Host is the lodge (a roadless lodge has no walk lanes): its lift base stands in (LunchReleaseBase)
            Entity baseOf = r.State == CustodyState.DeckSeat ? LunchReleaseBase(r) : r.Host;
            Entity host = spotStation != Entity.Null ? spotStation : baseOf;
            if (spotHost != Entity.Null && Live(spotHost) && em.HasComponent<Transform>(spotHost))
            {
                host = spotHost;
                world.m_Position = em.GetComponentData<Transform>(spotHost).m_Position;
            }
            float3 point = stand.GetValueOrDefault();
            SkiCustodyRules.ReleaseSpot spot = stand.HasValue ? SkiCustodyRules.ReleaseSpot.StationLane : PickSpot(host, baseOf, world.m_Position, out point);
            if (spot == SkiCustodyRules.ReleaseSpot.Composed)
            {
                TerrainHeightData heights = m_Terrain.GetHeightData();
                if (heights.isCreated)
                    world.m_Position.y = TerrainUtils.SampleHeight(ref heights, world.m_Position);
                m_SpotComposed++;
                m_FrameComposed++;
            }
            else
            {
                world.m_Position = point;
                if (spot == SkiCustodyRules.ReleaseSpot.StationLane) m_SpotStation++;
                else if (spot == SkiCustodyRules.ReleaseSpot.NearLane) m_SpotNear++;
                else { m_SpotBase++; m_FrameBase++; }
            }
            float3 fwd = math.forward(world.m_Rotation);
            world.m_Rotation = quaternion.LookRotationSafe(math.normalizesafe(new float3(fwd.x, 0f, fwd.z), new float3(0f, 0f, 1f)), math.up());
            if (r.Day && r.Outing)
                NoteOutingRelease(r, spotHost, world.m_Position);   // counted and watched until its meeting finishes (SkiRiderSystem.Outings.cs)
            long x0 = System.Diagnostics.Stopwatch.GetTimestamp();
            // an outing's release never ends a Leisure (SkiOutingRules.EndsLeisure): the meeting ends when it walks into its lodge
            if (ReleaseWrites(em, c, world, r.Lodge, SkiOutingRules.EndsLeisure(endVisit, r.Outing), m_ResetPathOnRelease))
                m_VisitsEnded++;
            if (m_ResetPathOnRelease)
                m_PathResets++;
            // on an area's lane the game keeps the old place to walk to until he has a way (HumanNavigationSystem.MoveAreaTarget :1434-1437): his own place, not zero
            if (stand.HasValue && em.HasComponent<HumanNavigation>(c))
                em.SetComponentData(c, new HumanNavigation { m_TargetPosition = point, m_TargetDirection = math.normalizesafe(math.forward(world.m_Rotation).xz) });
            SkiWaitProbe.StructMs += SkiFrameCost.Ms(x0);
            SkiWaitProbe.ReleaseMs += SkiFrameCost.Ms(r0);
            SkiWaitProbe.Releases++;
            TraceReleased(c, m_ResetPathOnRelease);
            if (r.Day)
                m_CardBook.Release(r.Citizen, m_Simulation.frameIndex);
            Forget(r);
            LeaveParty(c);   // out of custody = out of its party (a solo walker now)
            if ((m_DevDayOff & DayLogRelease) != 0)
                Mod.Log.Info($"Riders [dev-release]: {c.Index}:{c.Version} {r.State} day={r.Day} leaving={r.Leaving} endVisit={endVisit} " +
                             $"vehicle {r.Vehicle.Index}:{r.Vehicle.Version} host {host.Index}:{host.Version} -> {spot} at ({world.m_Position.x:F0}, " +
                             $"{world.m_Position.y:F0}, {world.m_Position.z:F0}), group={InWalkingGroup(em, c)}, frame {m_Simulation.frameIndex}");
            if (why != null)
                Mod.Log.Info($"Riders [release]: {c.Index}:{c.Version} released ({why}) to {spot} at frame {m_Simulation.frameIndex}");
        }

        /// <summary>ReleaseRider's writes on creature <paramref name="c"/>, placed at <paramref name="world"/>: EngagedInActivity off the citizen
        /// (and its Leisure at <paramref name="lodge"/> when <paramref name="endVisit"/>), the vehicle exit, the grounded locomotion set,
        /// HumanCurrentLane Obsolete, the walker reset (<paramref name="resetPath"/>), the trip flags cleared. True when the visit ended.
        /// Its own method so the load pre-warm (SkiRiderSystem.Warm.cs) runs the very same writes on a scratch entity.</summary>
        private bool ReleaseWrites(EntityManager em, Entity c, Transform world, Entity lodge, bool endVisit, bool resetPath)
        {
            bool visitEnded = false;
            Game.Creatures.Resident res = em.GetComponentData<Game.Creatures.Resident>(c);
            if (res.m_Citizen != Entity.Null && em.Exists(res.m_Citizen))
            {
                em.RemoveComponent<EngagedInActivity>(res.m_Citizen);
                if (endVisit && lodge != Entity.Null && em.TryGetComponent(res.m_Citizen, out Leisure leisure) && leisure.m_TargetAgent == lodge)
                {
                    em.RemoveComponent<Leisure>(res.m_Citizen);
                    visitEnded = true;
                }
            }
            long f0 = System.Diagnostics.Stopwatch.GetTimestamp();
            em.RemoveComponent<Relative>(c);
            SkiWaitProbe.FirstWriteMs += SkiFrameCost.Ms(f0);
            em.RemoveComponent<Unspawned>(c);
            em.AddComponent(c, m_Grounded);
            em.SetComponentData(c, new HumanCurrentLane(CreatureLaneFlags.Obsolete));
            if (resetPath)
                SkiCustodyRelease.ResetWalker(em, c);
            em.SetComponentData(c, world);
            em.AddComponent<Updated>(c);
            em.RemoveComponent<CurrentVehicle>(c);
            em.RemoveComponent<RidePassengerAnimation>(c);
            em.AddComponent<BatchesUpdated>(c);
            // AmusementRideReleaseUtils.ClearRiderTripFlags (:40-48)
            res.m_Flags &= ~(ResidentFlags.WaitingTransport | ResidentFlags.Arrived | ResidentFlags.Hangaround | ResidentFlags.InVehicle |
                             ResidentFlags.PreferredLeader | ResidentFlags.NoLateDeparture | ResidentFlags.IgnoreBenches |
                             ResidentFlags.IgnoreAreas | ResidentFlags.CannotIgnore);
            res.m_Timer = 0;
            em.SetComponentData(c, res);
            return visitEnded;
        }

        /// <summary>SkiCustodyRules.PickReleaseSpot over the walk lanes of <paramref name="host"/> (the station the rider steps off at, cached
        /// per frame), else the walk lanes within NearLaneRangeM of <paramref name="composed"/>, else (no walk lane within reach) the walk
        /// lanes of <paramref name="baseStation"/>.</summary>
        private SkiCustodyRules.ReleaseSpot PickSpot(Entity host, Entity baseStation, float3 composed, out float3 point)
        {
            RollSpotCaches();
            List<SkiCustodyRules.WalkLane> station = StationLanes(host);
            if (baseStation == Entity.Null)
                baseStation = NearestBase(composed);   // a rider with no host (a ski carrier, an adopted stray): the nearest base
            // Also when the host is the base (Delete all, a power cut, the hold window release at the base): its 100 m lanes come first as
            // station lanes, and with none the widened ladder still finds the walk network (without it, Delete all releases
            // fell back to the drawn pose at a base whose only lane within 100 m was a highway shoulder).
            // the base lanes only when the pick needs them (PickReleaseSpot reads them only with no station lane and no near lane): the
            // same spot, and no base ring search on a release that never uses it.
            if (station != null && station.Count > 0)
            {
                SkiCustodyRules.ReleaseSpot kept = SkiCustodyRules.PickReleaseSpot(composed, station, null, out point);
                // a list kept from an earlier frame is checked at its first pick of a frame (as the base ring below): its lane must still
                // lie there. One check per host and frame: a power cut releases a whole loop at once. The release puts the rider at the
                // point and vanilla finds its lane there (a path upgraded in place keeps the point valid).
                if (kept != SkiCustodyRules.ReleaseSpot.StationLane || !StationLanesNeedCheck(host) || WalkLaneAt(point))
                {
                    NoteStationLanesChecked(host);
                    return kept;
                }
                DropStationLanes(host);
                station = StationLanes(host);   // searched again now
                if (station != null && station.Count > 0)
                    return SkiCustodyRules.PickReleaseSpot(composed, station, null, out point);
            }
            m_NearLanes.Clear();
            AddLanesAround(composed, false, m_NearLanes, SkiCustodyRules.NearLaneRangeM, LaneSearchKind.Near);
            SkiCustodyRules.ReleaseSpot spot = SkiCustodyRules.PickReleaseSpot(composed, m_NearLanes, null, out point);
            if (spot == SkiCustodyRules.ReleaseSpot.Composed)
                spot = SkiCustodyRules.PickReleaseSpot(composed, m_NearLanes, BaseLanes(baseStation), out point);
            // the wide base ring is kept up to BaseLanesKeepFrames (a game day), so its pick is checked against the live walk
            // network: a walk lane (AddWalkLane: not Deleted, no deleted owner, a release lane) must still lie at the point. Gone (a road
            // bulldozed, Delete all): that base's ring is searched again now and picked again.
            if (spot == SkiCustodyRules.ReleaseSpot.BaseLane && baseStation != Entity.Null && m_BaseLanes.ContainsKey(baseStation) && !WalkLaneAt(point))
            {
                m_BaseLanes.Remove(baseStation);
                m_BaseDropped++;
                spot = SkiCustodyRules.PickReleaseSpot(composed, m_NearLanes, BaseLanes(baseStation), out point);
            }
            return spot;
        }

        /// <summary>The spot caches of a new frame: the station lanes per frame, the base rings per BaseLanesKeepFrames.</summary>
        private void RollSpotCaches()
        {
            uint now = m_Simulation.frameIndex;
            if (m_StationLanesFrame == now)
                return;
            FlushSpotLog();
            // the station lanes are not dropped every frame: StationLanes keeps them per host (SkiCustodyRules.KeepStationLanes)
            RollBaseRings(now);
            m_StationLanesFrame = now;
        }

        /// <summary>True when a releasable walk lane passes within BaseCheckM (xz) of <paramref name="point"/> (a small tree search).</summary>
        private bool WalkLaneAt(float3 point)
        {
            m_CheckLanes.Clear();
            AddLanesAround(point, false, m_CheckLanes, BaseCheckM, LaneSearchKind.Check);
            return m_CheckLanes.Count > 0;
        }

        /// <summary>The walk lanes of one station: its own and those within NearLaneRangeM of it, from its remembered position when Delete
        /// all or a bulldozer removed it. Null for no station. kept per host while SkiCustodyRules.KeepStationLanes holds (a found list up
        /// to StationLanesKeepFrames, an empty list for its frame only, never across the host's live / gone change); PickSpot checks each
        /// pick from a kept list against the live walk network.</summary>
        private List<SkiCustodyRules.WalkLane> StationLanes(Entity station)
        {
            if (station == Entity.Null)
                return null;
            uint now = m_Simulation.frameIndex;
            bool live = Live(station);
            if (m_StationLanes.TryGetValue(station, out List<SkiCustodyRules.WalkLane> lanes) &&
                m_StationLanesMade.TryGetValue(station, out StationLanesMade made) &&
                SkiCustodyRules.KeepStationLanes(lanes.Count, made.Frame, now, made.Live, live))
                return lanes;
            lanes = new List<SkiCustodyRules.WalkLane>();
            m_StationSearches++;
            if (live)
                AddStationLanes(station, lanes);
            else if (m_StationPos.TryGetValue(station, out float3 stood))
                AddLanesAround(stood, true, lanes, SkiCustodyRules.NearLaneRangeM, LaneSearchKind.Station);   // Delete all, bulldozed: the walk network next to where it stood
            m_StationLanes[station] = lanes;
            m_StationLanesMade[station] = new StationLanesMade { Frame = now, Checked = now, Live = live };
            return lanes;
        }

        /// <summary>The host's station lanes come from an earlier frame and no pick from them passed the check in this frame yet.</summary>
        private bool StationLanesNeedCheck(Entity station)
        {
            uint now = m_Simulation.frameIndex;
            return station != Entity.Null && m_StationLanesMade.TryGetValue(station, out StationLanesMade made) && made.Frame != now && made.Checked != now;
        }

        /// <summary>A pick from the host's station lanes is good for the rest of this frame.</summary>
        private void NoteStationLanesChecked(Entity station)
        {
            if (station == Entity.Null || !m_StationLanesMade.TryGetValue(station, out StationLanesMade made))
                return;
            made.Checked = m_Simulation.frameIndex;
            m_StationLanesMade[station] = made;
        }

        /// <summary>Drops a host's kept station lanes (its pick no longer lies on a walk lane: a road bulldozed, Delete all).</summary>
        private void DropStationLanes(Entity station)
        {
            m_StationLanes.Remove(station);
            m_StationLanesMade.Remove(station);
            m_StationDropped++;
        }

        /// <summary>The base station's walk lanes for the no-lane fallback: its station lanes (cached for the frame), else the walk lanes
        /// around it in widening rings (SkiCustodyRules.BaseLaneRangesM) until one ring holds a lane. The base is the last resort before
        /// the drawn pose, and a teleport is fine there; a base whose only lane within 100 m was a highway shoulder
        /// otherwise sent its top unloads to the pose on the isolated mountain top, where every path failed.</summary>
        private List<SkiCustodyRules.WalkLane> BaseLanes(Entity station)
        {
            if (station == Entity.Null)
                return null;
            List<SkiCustodyRules.WalkLane> lanes = StationLanes(station);
            if (lanes == null || lanes.Count > 0)
                return lanes;
            if (!m_BaseLanes.TryGetValue(station, out List<SkiCustodyRules.WalkLane> wide))
            {
                wide = new List<SkiCustodyRules.WalkLane>();
                bool known;
                float3 at;
                if (Live(station) && EntityManager.TryGetComponent(station, out Transform t))
                {
                    at = t.m_Position;
                    known = true;
                }
                else
                    known = m_StationPos.TryGetValue(station, out at);
                if (known)
                {
                    // one search per ring, nearest first, stopping at the first ring that holds a release lane (AddWalkLane keeps only
                    // IsReleaseLane lanes). The same lanes as one 1600 m search cut by WidenToWalkLanes (LiftBatch CR-13), at the cost of
                    // the ring found: a 200 m ring is 1/64 of the 1600 m box.
                    m_BaseSearches++;
                    SkiCustodyRules.SearchRings((range, into) => AddLanesAround(at, true, into, range, LaneSearchKind.BaseRing), wide, out int _);
                }
                m_BaseLanes[station] = wide;
            }
            return wide;
        }

        /// <summary>At most one line per SpotLogEvery frames for the releases that found no walk lane within reach (moved to the base lane)
        /// or no lane at all (pose). Top unloads come one chair at a time: a line per release was one every ~660 frames in game.</summary>
        private void FlushSpotLog()
        {
            if (m_FrameBase == 0 && m_FrameComposed == 0)
                return;
            uint now = m_Simulation.frameIndex;
            if (m_SpotLogLast != 0 && now - m_SpotLogLast < SpotLogEvery)
                return;   // keep counting
            m_SpotLogLast = now;
            if (m_FrameBase > 0)
                Mod.Log.Info($"Riders [spot]: {m_FrameBase} releases had no walk lane within {SkiCustodyRules.NearLaneRangeM:F0} m - moved to the base " +
                             $"station's walk lane (up to frame {now})");
            if (m_FrameComposed > 0)
                Mod.Log.Info($"Riders [spot]: {m_FrameComposed} releases found no walk lane and no base lane - released at the drawn pose (up to frame {now})");
            m_FrameBase = m_FrameComposed = 0;
        }

        /// <summary>The nearest base station (xz) of the lifts seen this session, standing or remembered; Null with none.</summary>
        private Entity NearestBase(float3 at)
        {
            Entity best = Entity.Null;
            float bestD = float.MaxValue;
            foreach (Entity b in m_Bases)
                if (m_StationPos.TryGetValue(b, out float3 p))
                {
                    float d = math.distancesq(p.xz, at.xz);
                    if (d < bestD) { bestD = d; best = b; }
                }
            return best;
        }

        private void RememberStation(Entity station)
        {
            if (Live(station) && EntityManager.TryGetComponent(station, out Transform t))
                m_StationPos[station] = t.m_Position;
        }

        /// <summary>The station's walk lanes: its own (Game.Net.SubLane, and the sub-lanes of its sub-nets), and every walk lane within
        /// NearLaneRangeM (xz) of the station. Our station prefabs carry no walk lanes of their own (their sub-nets are the power stubs, their
        /// spawn locations have no connected lane), so in practice this is the walk network next to the station.</summary>
        private void AddStationLanes(Entity station, List<SkiCustodyRules.WalkLane> into)
        {
            EntityManager em = EntityManager;
            if (em.TryGetBuffer(station, true, out DynamicBuffer<Game.Net.SubLane> lanes))
                for (int i = 0; i < lanes.Length; i++)
                    AddWalkLane(lanes[i].m_SubLane, true, into);
            if (em.TryGetBuffer(station, true, out DynamicBuffer<Game.Net.SubNet> nets))
                for (int n = 0; n < nets.Length; n++)
                {
                    Entity net = nets[n].m_SubNet;
                    if (!Live(net) || !em.TryGetBuffer(net, true, out DynamicBuffer<Game.Net.SubLane> netLanes))
                        continue;
                    for (int i = 0; i < netLanes.Length; i++)
                        AddWalkLane(netLanes[i].m_SubLane, true, into);
                }
            if (em.TryGetComponent(station, out Transform t))
                AddLanesAround(t.m_Position, true, into, SkiCustodyRules.NearLaneRangeM, LaneSearchKind.Station);
        }

        /// <summary>The walk lanes within NearLaneRangeM (xz) of <paramref name=center/>, found the way HumanNavigationSystem.TryFindCurrentLane
        /// finds them (FindLaneIterator): the sub-lanes of the nets in the net search tree and of the static objects in the static search
        /// tree. The lane search tree holds only lanes with LaneGeometry (no pedestrian lanes): it found none in game.</summary>
        private void AddLanesAround(float3 center, bool station, List<SkiCustodyRules.WalkLane> into, float range, LaneSearchKind kind)
        {
            SkiWaitProbe.LaneSearchByKind[(int)kind]++;   // the cost line names which search ran
            long s0 = System.Diagnostics.Stopwatch.GetTimestamp();
            m_LaneItems.Clear();
            CollectAround(center, range, true, m_LaneItems);
            CollectAround(center, range, false, m_LaneItems);
            var found = new List<SkiCustodyRules.WalkLane>();
            for (int i = 0; i < m_LaneItems.Count; i++)
                LanesOf(m_LaneItems[i], station, found);
            m_LaneItems.Clear();
            foreach (SkiCustodyRules.WalkLane l in found)
                if (WithinRange(l, center, range))
                    into.Add(l);
            SkiWaitProbe.LaneSearchMs += SkiFrameCost.Ms(s0);
            SkiWaitProbe.LaneSearches++;
        }

        private readonly List<Entity> m_LaneItems = new List<Entity>();

        /// <summary>The entities of one search tree (<paramref name="nets"/>: the net search tree, else the static object tree) whose bounds
        /// meet the xz box of <paramref name="range"/> around <paramref name="center"/>, added to <paramref name="into"/>.</summary>
        private void CollectAround(float3 center, float range, bool nets, List<Entity> into)
        {
            var it = new XzBoxCollector(new Bounds2(center.xz - range, center.xz + range), new NativeList<Entity>(64, Allocator.Temp));
            JobHandle deps;
            NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = nets
                ? m_NetSearch.GetNetSearchTree(readOnly: true, out deps)
                : m_Search.GetStaticSearchTree(readOnly: true, out deps);
            long w0 = System.Diagnostics.Stopwatch.GetTimestamp();
            deps.Complete();
            SkiWaitProbe.TreeWaitMs += SkiFrameCost.Ms(w0);
            SkiWaitProbe.TreeWaits++;
            tree.Iterate(ref it);
            for (int i = 0; i < it.Results.Length; i++)
                into.Add(it.Results[i]);
            it.Results.Dispose();
        }

        /// <summary>The release lanes (AddWalkLane) among the sub-lanes of <paramref name="e"/>, any distance.</summary>
        private void LanesOf(Entity e, bool station, List<SkiCustodyRules.WalkLane> found)
        {
            if (!Live(e) || !EntityManager.TryGetBuffer(e, true, out DynamicBuffer<Game.Net.SubLane> lanes))
                return;
            for (int k = 0; k < lanes.Length; k++)
                AddWalkLane(lanes[k].m_SubLane, station, found);
        }

        /// <summary>The lane passes within <paramref name="range"/> (xz) of <paramref name="center"/> (the bound first, then the curve).</summary>
        private static bool WithinRange(in SkiCustodyRules.WalkLane l, float3 center, float range) =>
            SkiCustodyRules.LowerBoundXZ(l, center) <= range + SkiCustodyRules.BoundSlackM &&
            math.distance(SkiCustodyRules.NearestOnCubic(l.A, l.B, l.C, l.D, center, out _).xz, center.xz) <= range;

        /// <summary>A pedestrian lane a person may stand on: not Deleted or Temp, and SkiCustodyRules.IsReleaseLane (not Unsafe, Crosswalk,
        /// OnWater, nor on a highway edge: its RoadData has UseHighwayRules).</summary>
        private void AddWalkLane(Entity lane, bool station, List<SkiCustodyRules.WalkLane> into)
        {
            EntityManager em = EntityManager;
            if (lane == Entity.Null || !em.Exists(lane) || em.HasComponent<Deleted>(lane) || em.HasComponent<Temp>(lane) ||
                !em.TryGetComponent(lane, out Game.Net.PedestrianLane ped) || !em.TryGetComponent(lane, out Curve curve))
                return;
            // A lane whose owner chain is being deleted goes with it (Delete all marks our buildings Deleted before their
            // sub-nets' lanes are; a rider released onto such a lane is deleted a few frames later).
            Entity up = lane;
            for (int depth = 0; depth < 4 && em.TryGetComponent(up, out Owner link) && link.m_Owner != Entity.Null; depth++)
            {
                up = link.m_Owner;
                if (!em.Exists(up) || em.HasComponent<Deleted>(up))
                    return;
            }
            bool onHighway = em.TryGetComponent(lane, out Owner owner) && em.TryGetComponent(owner.m_Owner, out PrefabRef ownerPrefab) &&
                em.TryGetComponent(ownerPrefab.m_Prefab, out RoadData road) && (road.m_Flags & Game.Prefabs.RoadFlags.UseHighwayRules) != 0;
            if (!SkiCustodyRules.IsReleaseLane((ped.m_Flags & PedestrianLaneFlags.Unsafe) != 0, (ped.m_Flags & PedestrianLaneFlags.Crosswalk) != 0,
                                               (ped.m_Flags & PedestrianLaneFlags.OnWater) != 0, onHighway))
                return;
            Bezier4x3 b = curve.m_Bezier;
            into.Add(new SkiCustodyRules.WalkLane(b.a, b.b, b.c, b.d, station));
        }

        /// <summary>Exists, not Deleted and still on the vehicle we put it on. Otherwise the rider is dropped (seat freed, never touched
        /// again) and the answer is false.</summary>
        private bool RiderLive(Rider r)
        {
            EntityManager em = EntityManager;
            Entity c = r.Body;
            if (!em.Exists(c) || em.HasComponent<Deleted>(c))
            {
                m_Vanished++;
                Forget(r);
                LeaveParty(c);
                return false;
            }
            if (!em.HasComponent<CurrentVehicle>(c) || em.GetComponentData<CurrentVehicle>(c).m_Vehicle != r.Vehicle || !em.HasComponent<Relative>(c))
            {
                m_Lost++;   // released or moved by someone else (the heal, vanilla): not ours any more
                Forget(r);
                LeaveParty(c);
                return false;
            }
            return true;
        }

        /// <summary>Every write of a seat's place after Board. The player build does not check a write to a missing component: it goes to a wrong
        /// address and the game dies later. Vanilla takes Relative away some frames before CurrentVehicle (ResidentAISystem.ExitVehicle).</summary>
        internal static void Place(EntityManager em, Entity body, in Relative place)
        {
            if (em.HasComponent<Relative>(body))
                em.SetComponentData(body, place);
        }

        private void Forget(Rider r)
        {
            if (!TableOf(r).Remove(r.Body))
                return;
            Unload(r.Vehicle);
            if (r.State == CustodyState.Bus)
                m_BusAboard.Remove(r.Citizen);
        }

        private void Unload(Entity vehicle)
        {
            if (m_Load.TryGetValue(vehicle, out int n))
            {
                if (n <= 1)
                    m_Load.Remove(vehicle);
                else
                    m_Load[vehicle] = n - 1;
            }
        }

        /// <summary>The riders of ours on this carrier (ChairPinSystem: a T-bar's bar pulls while it has some).</summary>
        internal int RidersOn(Entity vehicle) => LoadOf(vehicle);

        private int LoadOf(Entity vehicle) => m_Load.TryGetValue(vehicle, out int n) ? n : 0;

        /// <summary>Riders on the line anchor of this base station (waiting or walking up; 0 with no line). Main thread.</summary>
        internal int LineCountAt(Entity baseStation)
            => (m_LineAnchors.TryGetValue(baseStation, out Anchor line) ? LoadOf(line.Entity) : 0) + WalkingTo(baseStation);   // + the boot walkers

        private bool Live(Entity e) => EntityManager.Live(e);

        /// <summary>A day rider's or luncher's lodge stands: live and not destroyed (DestroyedRules.Stands). A ruin keeps
        /// its entity, so Live alone reads it as standing.</summary>
        private bool LodgeStands(Entity lodge)
        {
            bool live = Live(lodge);
            return DestroyedRules.Stands(live, live && EntityManager.HasComponent<Destroyed>(lodge));
        }

        // ================================================================ anchors

        /// <summary>The station's line or holding anchor, made on first use (SkiSkierCarrierA, ownerless, m_Host = the station). Null when
        /// the prefab is not ready or the station has no known lift.</summary>
        private Anchor AnchorAt(Entity station, byte kind)
        {
            if (!Live(station))
                return null;
            Dictionary<Entity, Anchor> map = AnchorMap(kind);
            if (map.TryGetValue(station, out Anchor a) && Live(a.Entity) && !m_Retire.Contains(a.Entity))
                return a;
            if (m_CarrierPrefab == Entity.Null)
                m_CarrierPrefab = SkiSkierCarrier.Find(m_Prefabs);
            EntityManager em = EntityManager;
            if (!SkiSkierCarrier.Ready(em, m_CarrierPrefab))
            {
                if (!m_PrefabLogged)
                {
                    m_PrefabLogged = true;
                    Mod.Log.Warn($"Riders [anchor]: {SkiSkierCarrier.PrefabName} is not ready — riders that would wait at a station are released instead");
                }
                return null;
            }
            Transform pose = AnchorPose(station, kind);
            Entity e;
            using (var one = new NativeArray<Entity>(1, Allocator.Temp))
            {
                em.CreateEntity(em.GetComponentData<ObjectData>(m_CarrierPrefab).m_Archetype, one);
                e = one[0];
            }
            em.RemoveComponent<Static>(e);   // SAVED-OK: an anchor carrier holds a citizen, vanilla saves it (NEVERSAVED)
            if (em.HasComponent<Owner>(e))
                em.RemoveComponent<Owner>(e);   // ownerless: no Owner component at all
            em.AddComponent<Stopped>(e);
            em.AddComponent<Unspawned>(e);
            em.AddComponent<AmusementRideCart>(e);
            em.AddComponentData(e, new SkiCustodyVehicle(kind, station));   // SPARE-OK: a new anchor, a new marker
            EntityManager.Set(e, new PrefabRef(m_CarrierPrefab));
            EntityManager.Set(e, pose);
            EntityManager.Set(e, new InterpolatedTransform(pose));
            a = new Anchor { Entity = e, Host = station, Kind = kind };
            map[station] = a;
            m_Anchors[e] = a;
            m_AnchorsMade++;
            return a;
        }

        /// <summary>Every live line anchor to its lift's line pose (LinePose) when the loops were rebuilt: an anchor made before its loop was
        /// known (the fallback pose), a save's anchor from an older load point, a rebuilt lift. Its riders keep their slots (Relative)
        /// and the next line pass lays them out on the terrain (m_DirtyLines). Main thread.</summary>
        private void ReposeLineAnchors()
        {
            EntityManager em = EntityManager;
            int moved = 0;
            foreach (Anchor a in m_LineAnchors.Values)
            {
                if (!Live(a.Entity) || !em.TryGetComponent(a.Entity, out Transform now) || !LinePose(a.Host, out Transform want) ||
                    !SkiLiftDayRules.AnchorMoves(now.m_Position, now.m_Rotation, want.m_Position, want.m_Rotation))
                    continue;
                em.SetComponentData(a.Entity, want);
                if (em.HasComponent<InterpolatedTransform>(a.Entity))
                    em.SetComponentData(a.Entity, new InterpolatedTransform(want));
                m_DirtyLines.Add(a.Host);
                moved++;
            }
            if (moved > 0)
                LogAfterFrame($"Riders [anchor]: {moved} lift line(s) moved to their lift's load point (a new or rebuilt lift, or an older save's line)");
        }

        /// <summary>Beside the station, 4 m toward the lift's top and 4 m to the side (line on the right, holding on the left), facing
        /// across the line so the slots run away from it; on the terrain.</summary>
        private Transform AnchorPose(Entity station, byte kind)
        {
            EntityManager em = EntityManager;
            if (kind == SkiCustodyRules.KindLineAnchor && LinePose(station, out Transform at))
                return at;   // the line's head at the lift's own load point
            if (kind == SkiCustodyRules.KindDeckSeat)
                return LunchSeatPose(station);   // the lodge's own position on the terrain (SkiRiderSystem.Lunch.cs)
            if (kind == SkiCustodyRules.KindLineAnchor && TramLinePose(station, out Transform tram))
                return tram;   // behind the tram hall, facing it (SkiLiftDayRules.TramCorralLocal)
            float3 s = em.GetComponentData<Transform>(station).m_Position;
            float3 dir = new float3(0f, 0f, 1f);
            if (m_BaseLoop.TryGetValue(station, out int l) && Live(m_Loops[l].Top))
            {
                float3 t = em.GetComponentData<Transform>(m_Loops[l].Top).m_Position;
                dir = math.normalizesafe(new float3(t.x - s.x, 0f, t.z - s.z), dir);
            }
            float3 side = math.cross(math.up(), dir) * (kind == SkiCustodyRules.KindLineAnchor ? 1f : -1f);
            float3 p = s + dir * 4f + side * 4f;
            TerrainHeightData heights = m_Terrain.GetHeightData();
            if (heights.isCreated)
                p.y = TerrainUtils.SampleHeight(ref heights, p);
            return new Transform(p, quaternion.LookRotationSafe(-side, math.up()));
        }

        /// <summary>The line anchor's pose at a tram base (a Shuttle loop): SkiLiftDayRules.TramCorralLocal in the station's frame on the
        /// terrain, facing the hall (the station's -z, where the line leaves), so CorralSlot's lanes run across the axis and back from the
        /// hall. False for any other station.</summary>
        private bool TramLinePose(Entity station, out Transform pose)
        {
            pose = default;
            if (!LoopOfLine(station, out int l) || !m_Loops[l].Shuttle || !EntityManager.HasComponent<Transform>(station))
                return false;
            Transform st = EntityManager.GetComponentData<Transform>(station);
            float3 p = st.m_Position + math.mul(st.m_Rotation, m_Loops[l].Top == station ? SkiLiftDayRules.TramTopCorralLocal : SkiLiftDayRules.TramCorralLocal);
            TerrainHeightData heights = m_Terrain.GetHeightData();
            if (heights.isCreated)
                p.y = TerrainUtils.SampleHeight(ref heights, p);
            pose = new Transform(p, math.mul(st.m_Rotation, quaternion.RotateY(math.PI)));
            return true;
        }

        /// <summary>A saved tram line anchor (older builds stood it inside the hall) moves to TramLinePose at adoption. Nothing saved
        /// changes shape: the anchor's Transform is a vanilla component.</summary>
        private void RePoseTramLine(Anchor a)
        {
            if (a.Kind != SkiCustodyRules.KindLineAnchor || !TramLinePose(a.Host, out Transform pose) || !EntityManager.HasComponent<Transform>(a.Entity))
                return;
            EntityManager.SetComponentData(a.Entity, pose);
            if (EntityManager.HasComponent<InterpolatedTransform>(a.Entity))
                EntityManager.SetComponentData(a.Entity, new InterpolatedTransform(pose));
        }

        private void DropAnchor(Anchor a)
        {
            m_Anchors.Remove(a.Entity);
            if (m_LineAnchors.TryGetValue(a.Host, out Anchor l) && l == a)
                m_LineAnchors.Remove(a.Host);
            if (m_HoldAnchors.TryGetValue(a.Host, out Anchor h) && h == a)
                m_HoldAnchors.Remove(a.Host);
            if (m_LunchSeats.TryGetValue(a.Host, out Anchor s) && s == a)
                m_LunchSeats.Remove(a.Host);
        }

        /// <summary>Deletes retired anchors that carry nobody (never a vehicle with a seated creature: the game would delete the rider).</summary>
        private void RetireAnchors()
        {
            if (m_Retire.Count == 0)
                return;
            EntityManager em = EntityManager;
            m_EntityScratch.Clear();
            foreach (Entity e in m_Retire)
            {
                if (LoadOf(e) > 0)
                {
                    m_EntityScratch.Add(e);   // still occupied: next frame
                    continue;
                }
                if (m_Anchors.TryGetValue(e, out Anchor a))
                    DropAnchor(a);
                if (Live(e) && !AnyCreatureOn(e))
                {
                    em.AddComponent<Deleted>(e);
                    m_AnchorsDeleted++;
                }
                else if (Live(e))
                    m_EntityScratch.Add(e);
            }
            m_Retire.Clear();
            m_Retire.AddRange(m_EntityScratch);
        }

        private bool AnyCreatureOn(Entity v)
        {
            using (NativeArray<CurrentVehicle> all = m_Seated.ToComponentDataArray<CurrentVehicle>(Allocator.Temp))
                foreach (CurrentVehicle cv in all)
                    if (cv.m_Vehicle == v)
                        return true;
            return false;
        }
    }
}
