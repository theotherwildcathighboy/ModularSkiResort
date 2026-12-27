// The lift running charge: every lift census row bills SkiMoneyRules.LiftRate per month. The charge accrues on an AccrualMeter (the run
// upkeep's too) and is debited from PlayerMoney. Each lift's share is booked in the ledger under its ski area.
// A lift bills in full only while it can run (SkiMoneyRules.LiftChargeBillingOf). It bills 25 % while it is unfinished or has had no
// power past the debounce (LiftClosedRule.NoPowerHeld), and 10 % while the player's Close holds it (LiftClosedRule.PlayerHeld, StepPlayerClose) or the
// season does (no counted run in its ski area; a tram or a mid station's gondola runs off-season only with a summer lodge: SkiLiftSpreadRules.SummerLodge).
// The night hold changes no bill. Phase: GameSimulation, UpdateAfter<SkiLiftChargeSystem, SkiRunUpkeepSystem> (Mod.cs, not load-bearing), interval 4 = the
// upkeep's slot, self-gated cadence. A snapshot is a Transform sync point: once per snapshot, never per frame.
// Engine notes: EngineNotes/SkiLiftChargeSystem.md

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.City;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiLiftChargeSystem : GameSystemBase
    {
        private static class Tuning
        {
            /// <summary>At most one state line per this many wall-clock seconds (the charge line: AccrualMeter.LogWindowS).</summary>
            public const float LogWindowS = 10f;
            /// <summary>Poll of the power signature and of the player's Close every this many ticks (64 x 4 = 256 sim frames).</summary>
            public const int PowerPollTicks = 64;
            /// <summary>At most one snapshot per this many sim frames.</summary>
            public const int SnapshotMinFrames = 64;
            /// <summary>Lifts listed plain by the first snapshot of a load.</summary>
            public const int StateLinesPerPass = 6;
            /// <summary>Charge passes with at least one lift row timed for the `Lifts [cost]` line.</summary>
            public const int CostPasses = 32;
        }

        /// <summary>One census lift's charge (row id / top, Sign Null = Not linked).</summary>
        internal struct LiftCharge
        {
            public Entity Id, Top, Sign;
            public LiftCensus.State State;
            public bool Powered; // IsPowered(ReadLiftPower(base)) for Complete rows, else true (not read)
            public SkiMoneyRules.LiftBilling Billing;
            public float LengthM, RatePerMonth;
            public byte Type; // SkiCatalog.Lifts index billed (logs, DUMP)
            public bool Closed; // its ski area has no open run (LiftClosedRule, with the one-game-hour hysteresis). False when Not linked
            // Never saved. SeasonClosed: the area's published closed state before the tram's exemption (a summer tram runs for
            // sightseeing; its riders walk without skis). OutOfHours: outside the lift hours (LiftHoursRules.OutOfHours, the hub's
            // "closed for the night"). Rests: outside the hours the carriers run (LiftHoursRules.Rests: from the spin-up before the
            // opening to the closing); ChairPinSystem / TramShuttleSystem hold an empty lift with an empty line then. All false when Not
            // linked or not complete.
            public bool SeasonClosed, OutOfHours, Rests;
            // Never saved. NoPowerHeld: complete and without power past the debounce (LiftClosedRule.NoPowerHeld): it cannot run, bills
            // NoPower (25 %), takes no new line and its line leaves (SkiRiderSystem.ClosedForRiders). TramIntake: a tram with a summer lodge
            // (SkiLiftSpreadRules.SummerLodge, its sightseers' source off-season); true for every other row.
            // Sights: a gondola with a mid station that runs for sightseers off-season, like such a tram.
            public bool NoPowerHeld, TramIntake, Sights;
            // Never saved. PlayerHeld: the player's Close holds it (LiftClosedRule.PlayerHeld). It bills ClosedByPlayer (10 %) while
            // PlayerCloseState.Low says so. ClosedForDay: PlayerCloseState.WholeDay (IsClosedForDay).
            public bool PlayerHeld, ClosedForDay;
            // Never saved: it serves a lit open trail of another ski area, so it runs that night session too (LiftClosedRule.NightOf).
            public bool NightElsewhere;
        }

        /// <summary>One ski area's lift totals (Entity.Null = Not linked).</summary>
        internal struct ResortLiftCharge
        {
            public float RatePerMonth;
            public int Lifts, Complete, Operating, Full, Reduced;
            public float FullKm, ReducedKm;
            public int NoOpenRun; // of Reduced, the complete lifts billed reduced for no counted run (powered or not)
            public int ClosedByPlayer; // of Reduced, the lifts billed as closed by the player
        }

        private struct LiftKey : IEquatable<LiftKey>
        {
            public Entity Id, Top;
            public LiftKey(Entity id, Entity top) { Id = id; Top = top; }
            public bool Equals(LiftKey o) => Id == o.Id && Top == o.Top;
            public override bool Equals(object obj) => obj is LiftKey k && Equals(k);
            public override int GetHashCode() => (Id.GetHashCode() * 397) ^ Top.GetHashCode();
        }

        private const string IdleNoLifts = "no lifts";
        private const string IdleCensusOff = "lift census not running";
        private const string WhyLoad = "load";
        private const string WhyPass = "charge pass";
        private const string WhyCensus = "lift census changed";
        private const string WhyBases = "base areas changed";
        private const string WhyPower = "lift power changed";
        private const string WhySummer = "a mid station came, went, or was opened or closed for the summer";
        private const string WhyClose = "a lift closed or opened by the player";

        // TimeSystem.kTicksPerDay (Game.Simulation/TimeSystem.cs:18) copied into a static field so the arm-time check against
        // SkiMoneyRules.TicksPerDay is not a constant expression (no unreachable-code warning).
        private static readonly int s_GameTicksPerDay = TimeSystem.kTicksPerDay;

        /// <summary>The monthly rate of the last charge pass. 0 while idle.</summary>
        public float LastMonthlyRate => m_Meter.LastMonthlyRate;

        /// <summary>"" while billing. Otherwise: why nothing is billed.</summary>
        public string IdleReason => m_Meter.IdleReason;

        /// <summary>++ when any LiftCharge / ResortLiftCharge changed.</summary>
        internal int Revision { get; private set; }

        /// <summary>The charge of census row (<paramref name="id"/>, <paramref name="top"/>).</summary>
        internal bool TryGetLift(Entity id, Entity top, out LiftCharge charge)
        {
            return m_Lifts.TryGetValue(new LiftKey(id, top), out charge);
        }

        /// <summary>The lift between stations <paramref name="stationA"/> and <paramref name="stationB"/> (either order, a census row's
        /// {Base, Top}) is closed. Its ski area has no open run (LiftClosedRule, the same area state the reduced billing reads, with the
        /// one-game-hour hysteresis). False for an unknown pair, a lift with no ski area and while no snapshot exists. Read by
        /// ChairPinSystem.IsLoopClosed and TramShuttleSystem.IsClosed (main thread). The set is empty unless an area is closed, so the
        /// common call is one empty-set test.</summary>
        internal bool IsLiftClosed(Entity stationA, Entity stationB)
        {
            return m_ClosedPairs.Count > 0 && m_ClosedPairs.Contains(PairKey(stationA, stationB));
        }

        /// <summary>An order-free signature of the closed pairs (IsLiftClosed) and of the lifts closed for a whole day (IsClosedForDay): it moves
        /// when such a state starts or ends. The attraction system mixes it into its state poll, so a lift's value follows. Main thread.</summary>
        internal int ClosedSignature
        {
            get
            {
                unchecked
                {
                    int h = m_ClosedPairs.Count + m_ClosedDaySignature;
                    foreach ((Entity a, Entity b) in m_ClosedPairs)
                        h += PairHash(a, b);
                    return h;
                }
            }
        }

        private static int PairHash(Entity a, Entity b)
        {
            unchecked
            {
                return (a.Index * 397 ^ a.Version) * 31 + (b.Index * 397 ^ b.Version);
            }
        }

        /// <summary>The ski area of <paramref name="sign"/> is closed: LiftClosedRule's published state of the last snapshot (no counted
        /// run, held one game hour), the state its loop lifts hold for. False for Entity.Null, an area not observed yet and before any
        /// snapshot. Read by SkiPatrolSweepSystem (a hill that closed since the patrol's call). Main thread.</summary>
        internal bool IsAreaClosed(Entity sign)
        {
            return sign != Entity.Null && m_AreaClosed.TryGetValue(sign, out AreaClosedState st) && LiftClosedRule.ClosedFor(true, st);
        }

        /// <summary>The lift's ski area is closed for the season (its published closed state, the tram included: LiftCharge.SeasonClosed).
        /// The boot walk to and from such a lift carries no skis (a summer sightseer). False for an unknown pair. Main thread.</summary>
        internal bool IsSeasonClosedAt(Entity stationA, Entity stationB) => PairFlag(stationA, stationB, PairSeasonClosed);

        /// <summary>A gondola with a mid station carries sightseers now: its ski area is closed for the season and guests come to it
        /// (LiftCharge.Sights). Its riders are the tram's: no trail blocks its top. While a load does not know its season yet, it counts as
        /// closed: else the graph would block the top and send the line of a saved summer day away. Main thread.</summary>
        internal bool CarriesSights(Entity baseStation, Entity top) =>
            m_Snapshots == 0 && !m_Disabled ? Mid.OpenInSummer(baseStation, top) : PairFlag(baseStation, top, PairSights);

        /// <summary>Moves whenever CarriesSights may answer otherwise.</summary>
        internal int SightsRevision => unchecked(Revision * 31 + Mid.SummerRevision);

        /// <summary>The lift is outside its lift hours now (LiftCharge.OutOfHours): the hub's "closed for the night". Main thread.</summary>
        internal bool IsOutOfHours(Entity stationA, Entity stationB) => PairFlag(stationA, stationB, PairOutOfHours);

        /// <summary>The lift's carriers may rest now (LiftCharge.Rests): ChairPinSystem / TramShuttleSystem hold it once its carriers
        /// and its line are empty (LiftLoopHold.IdleForGate). Main thread.</summary>
        internal bool RestsOutOfHours(Entity stationA, Entity stationB) => PairFlag(stationA, stationB, PairRests);

        /// <summary><paramref name="station"/> is a base or top of a lift whose area is closed for the season: a boot walk to or
        /// from it carries no skis or board. Main thread.</summary>
        internal bool IsSeasonClosedStation(Entity station) => station != Entity.Null && m_SeasonStations.Contains(station);

        /// <summary><paramref name="station"/> is a base or top of a complete lift whose season state is known: its ski area had its first
        /// settled observation (LiftClosedRule.Step), or it has no ski area. Before that IsSeasonClosedStation reads false whatever the
        /// season. False before the first snapshot. Main thread.</summary>
        internal bool IsSeasonKnownStation(Entity station) => station != Entity.Null && m_SeasonKnownStations.Contains(station);

        /// <summary>The ski area of the lift <paramref name="station"/> belongs to, of the last snapshot; Entity.Null without one. Main thread.</summary>
        internal Entity AreaOfStation(Entity station) => m_StationAreas.TryGetValue(station, out Entity sign) ? sign : Entity.Null;

        private const byte PairSeasonClosed = 1, PairOutOfHours = 2, PairRests = 4, PairNoPower = 8, PairClosedForDay = 16, PairSights = 32;

        /// <summary>The player closed the lift through one whole lift day and did not open it for a game hour since (PlayerCloseState.WholeDay): it
        /// adds nothing to the attraction and to the pass limit, and serves no trail. Never in the off-season. Before the first snapshot of a load
        /// it is the saved Close while a ski area has its season. Main thread.</summary>
        internal bool IsClosedForDay(Entity stationA, Entity stationB) =>
            m_Snapshots == 0 && !m_Disabled ? (PlayerClosed(stationA) || PlayerClosed(stationB)) && Season.AnyOpen()
                                            : PairFlag(stationA, stationB, PairClosedForDay);

        private SkiSeasonSystem m_Season;
        private SkiSeasonSystem Season => m_Season ??= World.GetOrCreateSystemManaged<SkiSeasonSystem>();

        /// <summary>Sets ClosedForDay on the served rule's lifts (the census fills everything else).</summary>
        internal void MarkClosedForDay(List<LiftServedRule.Lift> lifts)
        {
            for (int i = 0; i < lifts.Count; i++)
            {
                LiftServedRule.Lift lift = lifts[i];
                lift.ClosedForDay = lift.Complete && IsClosedForDay(LiftCensusSystem.Ent(lift.Base), LiftCensusSystem.Ent(lift.Top));
                lifts[i] = lift;
            }
        }

        /// <summary>The lift cannot run for want of power (LiftCharge.NoPowerHeld, past the debounce). Main thread.</summary>
        internal bool IsNoPowerHeld(Entity stationA, Entity stationB) => PairFlag(stationA, stationB, PairNoPower);

        /// <summary><paramref name="lodge"/> is a complete tram's summer lodge (SkiLiftSpreadRules.SummerLodge): off-season it stays
        /// open for the sightseers (OffSeasonStaffSystem). False before the first snapshot. Main thread.</summary>
        internal bool ServesTram(Entity lodge) => lodge != Entity.Null && m_TramLodges.Contains(lodge);

        /// <summary>This load's tram lodges are known (ServesTram can be trusted): a snapshot ran with the lift census built and the
        /// attractiveness links ready (its first recompute: the lodge spots come from them). True once disabled or not armed (nothing is
        /// held for a system that does not run). OffSeasonStaffSystem holds a lodge's off-season close until then. Main thread.</summary>
        internal bool TramLodgesKnown => m_Disabled || !m_Meter.Armed || m_TramKnown;

        /// <summary><paramref name="lodge"/> is the summer lodge of a complete tram that carries sightseers now
        /// (SkiMoneyRules.TramSellsRides: powered, inside its lift hours, not closed by the player): a guest arriving there while no
        /// trail is open pays the sightseeing fare (SkiMoneyRules.SightseeingFare). Asked again at the sale: a lift that lets nobody on now
        /// (a storm, debris, a blocked top) sells no ride. False before the first snapshot. Main thread.</summary>
        internal bool TakesSightseers(Entity lodge)
        {
            if (lodge == Entity.Null)
                return false;
            for (int i = 0; i < m_SightseeingLodges.Count; i++)
            {
                (Entity at, Entity b, Entity top) = m_SightseeingLodges[i];
                if (at != lodge)
                    continue;
                m_Riders ??= World.GetExistingSystemManaged<SkiRiderSystem>();
                if (m_Riders == null || !m_Riders.IsLiftClosedForRiders(b, top))
                    return true;
            }
            return false;
        }

        private bool PairFlag(Entity a, Entity b, byte flag) =>
            m_PairFlags.Count > 0 && m_PairFlags.TryGetValue(PairKey(a, b), out byte f) && (f & flag) != 0;

        /// <summary>The station pair, ordered by (Index, Version): one key either way round (ChairPinSystem.HoldKey's order).</summary>
        private static (Entity, Entity) PairKey(Entity a, Entity b)
        {
            bool aFirst = a.Index < b.Index || (a.Index == b.Index && a.Version <= b.Version);
            return aFirst ? (a, b) : (b, a);
        }

        /// <summary>The lift totals of <paramref name="signOrNull"/> (Entity.Null = Not linked).</summary>
        internal bool TryGetResort(Entity signOrNull, out ResortLiftCharge charge)
        {
            return m_Resorts.TryGetValue(signOrNull, out charge);
        }

        private SimulationSystem m_SimulationSystem;
        private CitySystem m_CitySystem;
        private TimeSystem m_TimeSystem;
        private LiftCensusSystem m_Census;
        private SkiRunOwnershipSystem m_Ownership;
        private SkiGuestCounterSystem m_Counter;
        private SkiResortAttractivenessSystem m_Attractiveness; // the area's run state per snapshot
        private Game.UI.NameSystem m_NameSystem;

        private Dictionary<LiftKey, LiftCharge> m_Lifts = new Dictionary<LiftKey, LiftCharge>();
        private Dictionary<LiftKey, LiftCharge> m_LiftsNext = new Dictionary<LiftKey, LiftCharge>();
        private List<LiftCharge> m_LiftList = new List<LiftCharge>(); // census row order (logs, DUMP)
        private List<LiftCharge> m_LiftListNext = new List<LiftCharge>();
        private List<Entity> m_LiftBases = new List<Entity>(); // the row's base station, aligned with m_LiftList
        private List<Entity> m_LiftBasesNext = new List<Entity>();
        private Dictionary<Entity, ResortLiftCharge> m_Resorts = new Dictionary<Entity, ResortLiftCharge>();
        private Dictionary<Entity, ResortLiftCharge> m_ResortsNext = new Dictionary<Entity, ResortLiftCharge>();
        private readonly List<Entity> m_ResortOrder = new List<Entity>(); // signs by Index / Version, Not linked last
        private readonly List<LiftCensus.Row> m_Rows = new List<LiftCensus.Row>();
        // The per-area closed state with its hysteresis (carried snapshot to snapshot. An area with no lift row is dropped). Also the
        // published set of closed lifts' station pairs (PairKey order), swapped with its Next like the tables above.
        private Dictionary<Entity, AreaClosedState> m_AreaClosed = new Dictionary<Entity, AreaClosedState>();
        private Dictionary<Entity, AreaClosedState> m_AreaClosedNext = new Dictionary<Entity, AreaClosedState>();
        private HashSet<(Entity, Entity)> m_ClosedPairs = new HashSet<(Entity, Entity)>();
        private HashSet<(Entity, Entity)> m_ClosedPairsNext = new HashSet<(Entity, Entity)>();
        // The flags of each complete lift by station pair (PairSeasonClosed and the constants beside it)
        private Dictionary<(Entity, Entity), byte> m_PairFlags = new Dictionary<(Entity, Entity), byte>();
        private Dictionary<(Entity, Entity), byte> m_PairFlagsNext = new Dictionary<(Entity, Entity), byte>();
        private HashSet<Entity> m_SeasonStations = new HashSet<Entity>();      // Both stations of every SeasonClosed lift
        private HashSet<Entity> m_SeasonStationsNext = new HashSet<Entity>();
        private HashSet<Entity> m_SeasonKnownStations = new HashSet<Entity>();   // Both stations of every complete lift whose season is known
        private HashSet<Entity> m_SeasonKnownStationsNext = new HashSet<Entity>();
        private Dictionary<Entity, Entity> m_StationAreas = new Dictionary<Entity, Entity>();   // both stations of every linked lift
        private Dictionary<Entity, Entity> m_StationAreasNext = new Dictionary<Entity, Entity>();
        // Lifts of a closed area that serve, or lately served, an open trail of another one (LiftClosedRule.ClosedWith). Empty with one area.
        private Dictionary<LiftKey, AreaClosedState> m_Elsewhere = new Dictionary<LiftKey, AreaClosedState>();
        private Dictionary<LiftKey, AreaClosedState> m_ElsewhereNext = new Dictionary<LiftKey, AreaClosedState>();
        // The first frame each complete lift was seen without power (carried snapshot to snapshot; a powered or gone row drops out)
        private Dictionary<LiftKey, uint> m_UnpoweredSince = new Dictionary<LiftKey, uint>();
        private Dictionary<LiftKey, uint> m_UnpoweredSinceNext = new Dictionary<LiftKey, uint>();
        // What the player's Close did to each complete lift (LiftClosedRule.StepPlayerClose; never saved, a load takes the saved Close)
        private Dictionary<LiftKey, PlayerCloseState> m_PlayerClose = new Dictionary<LiftKey, PlayerCloseState>();
        private Dictionary<LiftKey, PlayerCloseState> m_PlayerCloseNext = new Dictionary<LiftKey, PlayerCloseState>();
        private int m_ClosedDaySignature;   // of the last snapshot's lifts closed for a whole day (ClosedSignature)
        // The summer lodges of the complete trams (ServesTram), and this snapshot's lodge spots (built once, only with a tram)
        private HashSet<Entity> m_TramLodges = new HashSet<Entity>();
        private HashSet<Entity> m_TramLodgesNext = new HashSet<Entity>();
        // The summer lodges of the complete trams that can run (not held for power): their guests pay the sightseeing fare while
        // no trail is open (TakesSightseers, SkiLiftTicketSystem)
        private List<(Entity Lodge, Entity Base, Entity Top)> m_SightseeingLodges = new List<(Entity, Entity, Entity)>();
        private List<(Entity Lodge, Entity Base, Entity Top)> m_SightseeingLodgesNext = new List<(Entity, Entity, Entity)>();
        private readonly List<(Entity Lodge, float2 Xz)> m_LodgeSpots = new List<(Entity, float2)>();
        private readonly List<Entity> m_LinkScratch = new List<Entity>(), m_LinkSignScratch = new List<Entity>();
        private bool m_LodgeSpotsBuilt;
        private bool m_TramKnown;   // TramLodgesKnown: the last snapshot had the lift census and the attractiveness links
        private OffSeasonStaffSystem m_OffSeason;   // lazily (IsClosedByResort: a lodge the resort closed still counts for a tram)
        private readonly SkiResortIndex m_Index = new SkiResortIndex();
        private float m_TotalRate, m_TotalFullKm, m_TotalReducedKm;
        private int m_TotalFull, m_TotalReduced;
        private int m_TotalNoOpenRun; // of m_TotalReduced, billed reduced for no counted run
        private int m_TotalClosedByPlayer; // of m_TotalReduced, billed as closed by the player

        private readonly AccrualMeter m_Meter = new AccrualMeter("Lifts");   // the charge's gate, carry, idle state and [charge] lines

        // Per-load state, reset in OnGameLoadingComplete.
        private bool m_Disabled;
        private uint m_LastSnapshotFrame;
        private string m_SnapshotDue;
        private string m_LastSnapshotWhy = "-";
        private SkiBaseAreaSystem m_Bases;   // a tram's summer lodges
        private int m_SnapshotBaseRevision, m_SnapshotSummerRevision;
        private int m_SnapshotCensusRevision, m_SnapshotPowerSignature;
        private bool m_ListedThisLoad;
        private int m_PollTicks, m_Snapshots, m_PowerSnapshots, m_Polls;
        private int m_CostPolls; // polls timed for `Lifts [cost]` (the last snapshot had a lift row)
        private double m_PollSumMs; // summed over those polls only
        private int m_CostPasses;
        private double m_CostSumMs, m_CostMaxMs;
        private bool m_CostLogged;

        // The per-lift state lines (the charge lines fold in m_Meter).
        private readonly FoldedLog m_StateLog = new FoldedLog("Lifts [state] ", "lift change(s)", Tuning.LogWindowS);

        private ComponentLookup<Game.City.PlayerMoney> m_MoneyRW;   // the debit job and the log balance

        protected override void OnCreate()
        {
            base.OnCreate();
            m_MoneyRW = GetComponentLookup<Game.City.PlayerMoney>(isReadOnly: false);   // AccrualMeter.Debit
            m_TransformRO = GetComponentLookup<Game.Objects.Transform>(isReadOnly: true);
            m_PrefabRO = GetComponentLookup<PrefabRef>(isReadOnly: true);
            m_BuildingRO = GetComponentLookup<Building>(isReadOnly: true);
            m_EdgeRO = GetComponentLookup<Game.Net.Edge>(isReadOnly: true);
            m_NodeRO = GetComponentLookup<Game.Net.Node>(isReadOnly: true);
            m_SimulationSystem = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_CitySystem = World.GetOrCreateSystemManaged<CitySystem>();
            m_TimeSystem = World.GetOrCreateSystemManaged<TimeSystem>();
            m_Census = World.GetOrCreateSystemManaged<LiftCensusSystem>();
            m_Ownership = World.GetOrCreateSystemManaged<SkiRunOwnershipSystem>();
            m_Counter = World.GetOrCreateSystemManaged<SkiGuestCounterSystem>();
            // No cycle (the attractiveness system reads the lift census, never this system).
            m_Attractiveness = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_NameSystem = World.GetOrCreateSystemManaged<Game.UI.NameSystem>();
            Mod.Log.Info($"{nameof(SkiLiftChargeSystem)} created");
        }

        /// <summary>The run upkeep's 4-frame slot (engine notes: cadence).</summary>
        public override int GetUpdateInterval(SystemUpdatePhase phase)
        {
            return 4;
        }

        /// <summary>A load (or leaving to the menu) writes the folded lines of the city being left. Never throws:
        /// GameSystemBase.GamePreload DISABLES a system whose OnGamePreload throws (Game/GameSystemBase.cs:85-96).</summary>
        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            try
            {
                FlushFolds(all: true);
            }
            catch (Exception e)
            {
                Mod.Log.Warn($"Lifts [charge]: folded lines could not be written before the load " +
                             $"({e.GetType().Name}: {e.Message}) — non-fatal");
            }
        }

        /// <summary>Quit to desktop raises no onGamePreload. The code writes the folds here (LogWindow.cs header). Teardown never
        /// throws.</summary>
        protected override void OnDestroy()
        {
            try
            {
                FlushFolds(all: true);
            }
            catch (Exception)
            {
            }
            base.OnDestroy();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);

            m_Meter.Load(mode == GameMode.Game);   // its charge fold was flushed in OnGamePreload
            m_Disabled = false;
            m_LastSnapshotFrame = 0;
            m_SnapshotDue = null;
            m_SnapshotCensusRevision = 0;
            m_SnapshotPowerSignature = 0;
            m_ListedThisLoad = false;
            m_PollTicks = m_Snapshots = m_PowerSnapshots = m_Polls = 0;
            m_CostPolls = 0;
            m_PollSumMs = 0.0;
            m_CostPasses = 0;
            m_CostSumMs = m_CostMaxMs = 0.0;
            m_CostLogged = false;
            m_StateLog.Reset(); // flushed in OnGamePreload. Nothing carries over
            ClearSnapshot();
            m_LastSnapshotWhy = "-";
            Revision++; // the tables were emptied (readers compare for equality)

            if (mode != GameMode.Game)
                return;

            if (s_GameTicksPerDay != SkiMoneyRules.TicksPerDay)
                Mod.Log.Warn($"Lifts [charge]: TimeSystem.kTicksPerDay is {s_GameTicksPerDay}, SkiMoneyRules.TicksPerDay " +
                             $"{SkiMoneyRules.TicksPerDay} — the month length of the lift charge and the ledger is off (rebuild the mod)");
            SkiLog.Armed("Lifts [charge]", $"Lifts [charge]: ARMED — per lift per month {SkiMoneyRules.LiftFixedPerMonth:F0} + " +
                         $"{SkiMoneyRules.LiftPerKmPerMonth:F0}/km of line ({TypeRatesText()}); reduced to " +
                         $"{SkiMoneyRules.LiftReducedShare * 100f:F0} % while unfinished or without power past the debounce, to {SkiMoneyRules.LiftClosedShare * 100f:F0} % while closed by the player or held for its ski area (no counted run; " +
                         $"a summer tram with a lodge in reach runs and bills in full; the night hold changes no bill); ski area within {SkiRunOwnershipSystem.TetherMeters:F0} m; charge pass every " +
                         $"{m_Meter.IntervalFrames} sim frames; LogWindowS={Tuning.LogWindowS:0} (one folded line per window)");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiLiftChargeSystem), perfT0);
        }

        // The snapshot's reads of our stations, lodges and lift edges (the RO lookup idiom: static objects and nets, never moved by a
        // job). EntityManager's read of Transform waited for every move job of the city (up to 32 ms on a huge 4-core city).
        private ComponentLookup<Game.Objects.Transform> m_TransformRO;
        private ComponentLookup<PrefabRef> m_PrefabRO;
        private ComponentLookup<Building> m_BuildingRO;
        private ComponentLookup<Game.Net.Edge> m_EdgeRO;
        private ComponentLookup<Game.Net.Node> m_NodeRO;

        private void OnUpdateBody()
        {
            try
            {
                if (m_Disabled || !m_Meter.Armed)
                    return;
                m_TransformRO.Update(this);
                m_PrefabRO.Update(this);
                m_BuildingRO.Update(this);
                m_EdgeRO.Update(this);
                m_NodeRO.Update(this);

                uint frame = m_SimulationSystem.frameIndex;
                AccrualMeter.Step step = m_Meter.Advance(frame, out uint elapsed);
                if (step == AccrualMeter.Step.Anchor)
                {
                    // The anchor tick bills nothing (nothing owed for the pre-load past) and takes the first snapshot. So the gate and the hub
                    // have lift numbers at once.
                    m_PollTicks = 0;
                    Snapshot(frame, WhyLoad);
                    return;
                }

                if (step == AccrualMeter.Step.Pass)
                {
                    long t0 = Stopwatch.GetTimestamp();
                    if (frame - m_LastSnapshotFrame >= (uint)Tuning.SnapshotMinFrames)
                        Snapshot(frame, WhyPass);
                    Charge(elapsed);
                    RecordPassCost(SkiFrameCost.Ms(t0));
                }
                else
                {
                    // Between passes: the census revision (an int compare) and the power poll (every 256 frames).
                    if (++m_PollTicks >= Tuning.PowerPollTicks)
                    {
                        m_PollTicks = 0;
                        if (m_Census.IsArmed)
                        {
                            long t0 = Stopwatch.GetTimestamp();
                            int signature = m_Census.ComputePowerSignature();
                            if (m_Rows.Count > 0)
                            {
                                // the cost line times only polls with a lift to read
                                m_PollSumMs += SkiFrameCost.Ms(t0);
                                m_CostPolls++;
                            }
                            m_Polls++;
                            if (signature != m_SnapshotPowerSignature && m_SnapshotDue == null)
                                m_SnapshotDue = WhyPower;
                        }
                        if (m_SnapshotDue == null && PlayerHoldMoved())
                            m_SnapshotDue = WhyClose;
                    }
                    if (m_SnapshotDue == null && m_Census.Revision != m_SnapshotCensusRevision)
                        m_SnapshotDue = WhyCensus;
                    if (m_SnapshotDue == null && m_Bases != null && m_Bases.Revision != m_SnapshotBaseRevision)
                        m_SnapshotDue = WhyBases;
                    if (m_SnapshotDue == null && m_Mid != null && m_Mid.SummerRevision != m_SnapshotSummerRevision)
                        m_SnapshotDue = WhySummer;
                    if (m_SnapshotDue != null && frame - m_LastSnapshotFrame >= (uint)Tuning.SnapshotMinFrames)
                    {
                        if (ReferenceEquals(m_SnapshotDue, WhyPower))
                            m_PowerSnapshots++;
                        Snapshot(frame, m_SnapshotDue);
                    }
                }

                FlushFolds(all: false);
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Meter.Fail(nameof(SkiLiftChargeSystem), " — lift charge disabled until the next game load. Please report this stack", e);
                ClearSnapshot();
                Revision++;
            }
        }

        private SkiDaylightSystem m_Daylight;

        private void Snapshot(uint frame, string why)
        {
            m_LastSnapshotFrame = frame;
            m_LastSnapshotWhy = why;
            m_SnapshotDue = null;
            m_Snapshots++;
            m_SnapshotCensusRevision = m_Census.Revision;
            m_Bases ??= World.GetExistingSystemManaged<SkiBaseAreaSystem>();
            m_SnapshotBaseRevision = m_Bases != null ? m_Bases.Revision : 0;
            m_Mid ??= World.GetOrCreateSystemManaged<MidStationSystem>();
            m_SnapshotSummerRevision = m_Mid.SummerRevision;

            m_LiftsNext.Clear();
            m_LiftListNext.Clear();
            m_LiftBasesNext.Clear();
            m_ResortsNext.Clear();
            m_AreaClosedNext.Clear();
            m_ClosedPairsNext.Clear();
            m_PairFlagsNext.Clear();
            m_SeasonStationsNext.Clear();
            m_SeasonKnownStationsNext.Clear();
            m_StationAreasNext.Clear();
            m_UnpoweredSinceNext.Clear();
            m_PlayerCloseNext.Clear();
            m_ElsewhereNext.Clear();
            m_TramLodgesNext.Clear();
            m_SightseeingLodgesNext.Clear();
            m_LodgeSpotsBuilt = false;
            bool tramKnown = m_Census.IsArmed && m_Census.Builds > 0 && m_Attractiveness.HasSnapshot && m_Mid.Known;   // read before the lodge spots
            double hour = SkiDayRules.HourOf(m_TimeSystem.normalizedTime);   // The lift hours of this snapshot
            double dayClose = (m_Daylight ??= World.GetOrCreateSystemManaged<SkiDaylightSystem>()).DayClose;
            float total = 0f, fullKm = 0f, reducedKm = 0f;
            int full = 0, reduced = 0, noOpenRun = 0, closedByPlayer = 0, closedDaySignature = 0;

            bool censusOn = m_Census.IsArmed;
            if (censusOn)
            {
                m_Census.CopyRows(m_Rows);
                // The sign index (a Park-building walk with a writer sync) feeds only Resolve(row). With no lift rows, nothing reads it.
                if (m_Rows.Count > 0)
                    BuildSignIndex();
                else
                    m_Index.Clear();
            }
            else
            {
                m_Rows.Clear();
            }

            for (int k = 0; k < m_Rows.Count; k++)
            {
                LiftCensus.Row r = m_Rows[k];
                Entity id = LiftCensusSystem.Ent(r.Id), top = LiftCensusSystem.Ent(r.Top), baseStation = LiftCensusSystem.Ent(r.Base);
                Entity sign = Resolve(r);
                bool complete = r.State == LiftCensus.State.Complete;
                bool powered = !complete || IsPowered(baseStation); // read only for Complete rows (engine notes: power)
                // The area's run state, read only where it can matter (complete. The rule ignores it otherwise, so the short cut changes no
                // result). An unpowered complete lift is billed like a powered one, so its area is read too. The same read (AreaRunState) also
                // steps the area's closed state, once per area per snapshot.
                bool areaRunOpen = AreaRunState(sign, frame, out bool areaClosed, out bool areaKnown);
                ElsewhereRuns elsewhere = complete && sign != Entity.Null ? m_Attractiveness.RunsElsewhere(id, top) : ElsewhereRuns.None;
                if (complete && areaClosed)
                    areaClosed = ClosedElsewhereToo(new LiftKey(id, top), elsewhere, frame, out areaKnown);
                // A Shuttle type (the tram, sightseeing) runs with no open run: never closed, so it bills in full. A held lift bills
                // NoOpenRun at LiftClosedRule.NoOpenRunShare (10 %).
                LiftTypeDef def = SkiCatalog.LiftByIndex(r.Type) ?? SkiCatalog.Lifts[0];
                bool seasonClosed = complete && areaClosed;   // Before the tram's exemption (its sightseers walk without skis)
                // A tram runs off-season only with a lodge in reach of its base (its sightseers); without one it holds like a chairlift
                bool tramIntake = !complete || def.Mover != MoverKind.Shuttle || TramLodgeNear(baseStation);
                areaClosed = LiftClosedRule.ClosedForLift(areaClosed, def, tramIntake);
                bool sights = complete && MidIntake(baseStation);   // a gondola with a mid station: as a tram with a lodge in reach
                areaClosed &= !sights;
                bool areaOpen = !complete || LiftClosedRule.AreaOpenForBilling(areaRunOpen, areaClosed);   // AreaClosed: the lift's own hold
                // A lift that cannot run bills the held share: no power past the debounce (a blip keeps the full rate)
                bool noPowerHeld = NoPowerHeldNow(new LiftKey(id, top), complete, powered, frame);
                bool playerHeld = PlayerHeldNow(baseStation, top, complete, noPowerHeld);
                // The lift hours of a complete lift (sunset, or 22:00 with a night run of its area or one it serves elsewhere)
                double close = SkiDayRules.CloseHourOf(LiftClosedRule.NightOf(AreaNightRun(sign), elsewhere), dayClose);
                bool outOfHours = LiftHoursRules.OutOfHours(hour, close);
                PlayerCloseState playerClose = default;
                if (complete)
                {
                    m_PlayerClose.TryGetValue(new LiftKey(id, top), out playerClose);
                    bool observed = playerClose.Known;
                    LiftClosedRule.StepPlayerClose(ref playerClose, PlayerClosed(baseStation) || PlayerClosed(top), !areaClosed,
                                                   (seasonClosed || !areaKnown) && !Season.IsOpen(sign), !outOfHours, SkiHazardSystem.StormHeld(baseStation), frame);
                    playerClose.Known = observed || areaKnown;   // after a load the area waits for its ratings: the first settled state is the first one
                    m_PlayerCloseNext[new LiftKey(id, top)] = playerClose;
                }
                SkiMoneyRules.LiftBilling billing = SkiMoneyRules.LiftChargeBillingOf(complete, noPowerHeld, areaOpen, playerHeld && playerClose.Low);
                // The row type's two rate numbers. An untyped row bills as fixed-grip (Lifts[0]) (def: above).
                float rate = SkiMoneyRules.LiftRate(billing, r.LengthM, def.FixedPerMonth, def.PerKmPerMonth, LiftClosedRule.NoOpenRunShare(def));
                float km = math.isfinite(r.LengthM) && r.LengthM > 0f ? r.LengthM / 1000f : 0f;
                var lc = new LiftCharge
                {
                    Id = id,
                    Top = top,
                    Sign = sign,
                    State = r.State,
                    Powered = powered,
                    Billing = billing,
                    LengthM = r.LengthM,
                    RatePerMonth = rate,
                    Type = (byte)def.Index,
                    Closed = areaClosed,
                    SeasonClosed = seasonClosed,
                    NoPowerHeld = noPowerHeld,
                    TramIntake = tramIntake,
                    Sights = sights,
                    PlayerHeld = playerHeld,
                    ClosedForDay = playerClose.WholeDay,
                    NightElsewhere = LiftClosedRule.NightOf(false, elsewhere),
                };
                if (complete && sign != Entity.Null)
                {
                    lc.OutOfHours = outOfHours;
                    lc.Rests = LiftHoursRules.Rests(hour, close);
                }
                // The sightseeing fare (TakesSightseers): only while this tram carries sightseers now, inside its hours and not closed
                // by the player at either station (a closed or sleeping tram sells no ride)
                if (SkiMoneyRules.TramSellsRides(complete, def.Mover == MoverKind.Shuttle || sights, tramIntake, noPowerHeld, lc.OutOfHours,
                                                 PlayerClosed(baseStation) || PlayerClosed(top)))
                    AddSightseeingLodges(baseStation, top);
                if (areaClosed && !r.Base.IsNull && !r.Top.IsNull)
                    m_ClosedPairsNext.Add(PairKey(baseStation, top));
                byte pairFlags = (byte)((lc.SeasonClosed ? PairSeasonClosed : 0) | (lc.OutOfHours ? PairOutOfHours : 0) | (lc.Rests ? PairRests : 0) |
                                        (lc.NoPowerHeld ? PairNoPower : 0) | (lc.ClosedForDay ? PairClosedForDay : 0) |
                                        (lc.Sights && (lc.SeasonClosed || !areaKnown) ? PairSights : 0));
                if (lc.ClosedForDay)
                    closedDaySignature = unchecked(closedDaySignature + 1 + 17 * PairHash(baseStation, top));
                if (pairFlags != 0 && !r.Base.IsNull && !r.Top.IsNull)
                    m_PairFlagsNext[PairKey(baseStation, top)] = pairFlags;
                if (lc.SeasonClosed && !r.Base.IsNull && !r.Top.IsNull)
                {
                    m_SeasonStationsNext.Add(baseStation);
                    m_SeasonStationsNext.Add(top);
                }
                if (complete && areaKnown && !r.Base.IsNull && !r.Top.IsNull)
                {
                    m_SeasonKnownStationsNext.Add(baseStation);
                    m_SeasonKnownStationsNext.Add(top);
                }
                if (lc.Sign != Entity.Null && !r.Base.IsNull && !r.Top.IsNull)
                    m_StationAreasNext[baseStation] = m_StationAreasNext[top] = lc.Sign;
                m_LiftsNext[new LiftKey(id, top)] = lc;
                m_LiftListNext.Add(lc);
                m_LiftBasesNext.Add(baseStation);

                m_ResortsNext.TryGetValue(sign, out ResortLiftCharge rc);
                rc.RatePerMonth += rate;
                rc.Lifts++;
                if (complete)
                    rc.Complete++;
                if (SkiMoneyRules.LiftOperating(complete, powered))
                    rc.Operating++;
                if (billing == SkiMoneyRules.LiftBilling.Full)
                {
                    rc.Full++;
                    rc.FullKm += km;
                    full++;
                    fullKm += km;
                }
                else
                {
                    rc.Reduced++;
                    rc.ReducedKm += km;
                    reduced++;
                    reducedKm += km;
                    if (billing == SkiMoneyRules.LiftBilling.NoOpenRun)
                    {
                        rc.NoOpenRun++;
                        noOpenRun++;
                    }
                    else if (billing == SkiMoneyRules.LiftBilling.ClosedByPlayer)
                    {
                        rc.ClosedByPlayer++;
                        closedByPlayer++;
                    }
                }
                m_ResortsNext[sign] = rc;
                total += rate;
            }
            m_SnapshotPowerSignature = censusOn ? m_Census.ComputePowerSignature() : 0;

            bool changed = m_LiftsNext.Count != m_Lifts.Count;
            if (!changed)
            {
                foreach (var pair in m_LiftsNext)
                {
                    if (!m_Lifts.TryGetValue(pair.Key, out LiftCharge old) || !Same(old, pair.Value))
                    {
                        changed = true;
                        break;
                    }
                }
            }

            LogTransitions();

            Swap(ref m_Lifts, ref m_LiftsNext);
            Swap(ref m_LiftList, ref m_LiftListNext);
            Swap(ref m_LiftBases, ref m_LiftBasesNext);
            Swap(ref m_Resorts, ref m_ResortsNext);
            Swap(ref m_AreaClosed, ref m_AreaClosedNext);
            Swap(ref m_ClosedPairs, ref m_ClosedPairsNext);
            Swap(ref m_PairFlags, ref m_PairFlagsNext);
            Swap(ref m_SeasonStations, ref m_SeasonStationsNext);
            Swap(ref m_SeasonKnownStations, ref m_SeasonKnownStationsNext);
            Swap(ref m_StationAreas, ref m_StationAreasNext);
            Swap(ref m_UnpoweredSince, ref m_UnpoweredSinceNext);
            Swap(ref m_PlayerClose, ref m_PlayerCloseNext);
            Swap(ref m_Elsewhere, ref m_ElsewhereNext);
            Swap(ref m_TramLodges, ref m_TramLodgesNext);
            Swap(ref m_SightseeingLodges, ref m_SightseeingLodgesNext);
            m_TramKnown = tramKnown;
            m_TotalRate = total;
            m_TotalFull = full;
            m_TotalReduced = reduced;
            m_TotalNoOpenRun = noOpenRun;
            m_TotalClosedByPlayer = closedByPlayer;
            m_ClosedDaySignature = closedDaySignature;
            m_TotalFullKm = fullKm;
            m_TotalReducedKm = reducedKm;
            FillResortOrder();
            if (changed)
                Revision++;
        }

        /// <summary>The first snapshot of a load lists every lift plain (at most Tuning.StateLinesPerPass). Later snapshots offer each
        /// changed lift to m_StateLog. Compares the next table (m_LiftListNext) with the published one (m_Lifts). A lift that left the
        /// census writes nothing here (the census logs it, the charge line shows the new rate).</summary>
        private void LogTransitions()
        {
            if (!m_ListedThisLoad)
            {
                if (m_LiftListNext.Count == 0 && !m_Census.IsArmed)
                    return; // list the lifts once the census answers
                m_ListedThisLoad = true;
                int shown = Math.Min(Tuning.StateLinesPerPass, m_LiftListNext.Count);
                for (int i = 0; i < shown; i++)
                    Mod.Log.Info("Lifts [state] " + StateBody(m_LiftListNext[i], m_LiftBasesNext[i]));
                if (m_LiftListNext.Count > shown)
                    Mod.Log.Info($"Lifts [state] … and {m_LiftListNext.Count - shown} more lift change(s) this pass (see the DUMP)");
                return;
            }

            for (int i = 0; i < m_LiftListNext.Count; i++)
            {
                LiftCharge next = m_LiftListNext[i];
                if (m_Lifts.TryGetValue(new LiftKey(next.Id, next.Top), out LiftCharge old) &&
                    old.State == next.State && old.Powered == next.Powered && old.Billing == next.Billing && old.Closed == next.Closed &&
                    old.ClosedForDay == next.ClosedForDay && old.Sign == next.Sign && math.round(old.RatePerMonth) == math.round(next.RatePerMonth))
                    continue;
                string body = StateBody(next, m_LiftBasesNext[i]);
                m_StateLog.Offer(body);
            }
        }

        private string StateBody(LiftCharge c, Entity baseStation)
        {
            string state;
            switch (c.State)
            {
                case LiftCensus.State.Complete: state = "complete"; break;
                case LiftCensus.State.Open: state = "open"; break;
                case LiftCensus.State.Unfinished: state = "unfinished"; break;
                default: state = "stations only"; break;
            }
            string billed;
            switch (c.Billing)
            {
                case SkiMoneyRules.LiftBilling.Full: billed = "full"; break;
                case SkiMoneyRules.LiftBilling.NoPower: billed = "at 25 %: no power, it cannot run"; break;   // past the power debounce
                // Without this case the default would print "unfinished". Held for the season.
                case SkiMoneyRules.LiftBilling.NoOpenRun:
                    billed = $"at {LiftClosedRule.NoOpenRunShare(SkiCatalog.LiftByIndex(c.Type)) * 100f:F0} %: held, no open run in its ski area";
                    break;
                case SkiMoneyRules.LiftBilling.ClosedByPlayer:
                    billed = $"at {LiftClosedRule.NoOpenRunShare(SkiCatalog.LiftByIndex(c.Type)) * 100f:F0} %: closed by the player";
                    break;
                default: billed = "at 25 %: unfinished"; break;
            }
            // Power is read only for Complete rows. The others carry Powered = true unread, so they say so.
            string power = c.State != LiftCensus.State.Complete ? "power not read" : c.Powered ? "powered" : "no power";
            // The lift's type names the rate it bills.
            LiftTypeDef def = SkiCatalog.LiftByIndex(c.Type);
            return $"lift base {SkiLog.Ent(baseStation)} top {SkiLog.Ent(c.Top)} ({LiftName(baseStation, c.Top)}, {(def != null ? def.Id : "fixedGrip")}) " +
                   $"→ ski area {(c.Sign == Entity.Null ? "not linked" : SkiLog.Ent(c.Sign))}: {state}, {power}, " +
                   $"{c.LengthM:F0} m — billed {billed} {c.RatePerMonth:F2}/month" +
                   // the chairs / cabins stand while the area has no open run (held one game hour, LiftClosedRule)
                   (c.Closed ? $" — closed: no open run in {SkiLog.Ent(c.Sign)}" : string.Empty) +
                   (c.ClosedForDay ? " — closed by the player for a whole lift day: no attraction, serves no trail" : string.Empty) +
                   (c.SeasonClosed && !c.TramIntake ? $" (a tram with no lodge within {SkiLiftSpreadRules.TramReachM:F0} m of its base station or in its base area: no sightseers, held)" : string.Empty);
        }

        private static bool Same(LiftCharge a, LiftCharge b)
        {
            return a.Id == b.Id && a.Top == b.Top && a.Sign == b.Sign && a.State == b.State && a.Powered == b.Powered &&
                   a.Billing == b.Billing && a.LengthM.Equals(b.LengthM) && a.RatePerMonth.Equals(b.RatePerMonth) &&
                   a.Type == b.Type && a.Closed == b.Closed && a.SeasonClosed == b.SeasonClosed && a.OutOfHours == b.OutOfHours &&
                   a.Rests == b.Rests && a.NoPowerHeld == b.NoPowerHeld && a.TramIntake == b.TramIntake && a.Sights == b.Sights && a.PlayerHeld == b.PlayerHeld && a.ClosedForDay == b.ClosedForDay &&
                   a.NightElsewhere == b.NightElsewhere;
        }

        private static void Swap<T>(ref T a, ref T b)
        {
            T t = a;
            a = b;
            b = t;
        }

        /// <summary>LiftClosedRule.NoPowerHeld for this row: the first unpowered frame carries into the next snapshot's table (a powered
        /// or incomplete row starts again).</summary>
        private bool NoPowerHeldNow(LiftKey key, bool complete, bool powered, uint frame)
        {
            if (!complete || powered)
                return false;
            if (!m_UnpoweredSince.TryGetValue(key, out uint since))
                since = frame;
            m_UnpoweredSinceNext[key] = since;
            return LiftClosedRule.NoPowerHeld(complete, powered, frame - since);
        }

        /// <summary>Is this lodge the tram's summer lodge (SkiLiftSpreadRules.SummerLodge)?</summary>
        private bool SummerLodge((Entity Lodge, float2 Xz) spot, Entity baseStation, float2 baseXz) =>
            SkiLiftSpreadRules.SummerLodge(math.distance(spot.Xz, baseXz), m_Bases != null && BaseLinkRules.SameBase(m_Bases.BaseOf(spot.Lodge), m_Bases.BaseOf(baseStation)));

        /// <summary>Whether a summer lodge of this tram base stands (SummerLodge); every such lodge joins the snapshot's
        /// tram lodges (ServesTram). The lodge spots are read once per snapshot (a Transform sync point, only for a snapshot with a tram).
        /// A lodge the player switched off does not count; one the resort closed off-season does (it opens again for the tram).</summary>
        private bool TramLodgeNear(Entity baseStation)
        {
            if (!m_LodgeSpotsBuilt)
            {
                m_LodgeSpotsBuilt = true;
                BuildLodgeSpots();
            }
            if (baseStation == Entity.Null || !EntityManager.Exists(baseStation) || !m_TransformRO.TryGetComponent(baseStation, out Game.Objects.Transform t))
                return false;
            bool any = false;
            for (int i = 0; i < m_LodgeSpots.Count; i++)
            {
                if (!SummerLodge(m_LodgeSpots[i], baseStation, t.m_Position.xz))
                    continue;
                any = true;
                m_TramLodgesNext.Add(m_LodgeSpots[i].Lodge);
            }
            return any;
        }

        private MidStationSystem m_Mid;
        private MidStationSystem Mid => m_Mid ??= World.GetOrCreateSystemManaged<MidStationSystem>();

        /// <summary>This lift is half of a mid station that runs in summer, and sightseers come to it: from a lodge at its base station, or up the
        /// lifts below.</summary>
        private bool MidIntake(Entity baseStation)
        {
            if (!PairRuns(baseStation) && !PairRuns(m_Mid.LowerBaseOf(baseStation)))
                return false;
            bool any = TramLodgeNear(baseStation);
            // down the chain; more lifts than there are mid stations would be a ring
            for (int i = m_Mid.Pairs.Count; i > 0; i--)
            {
                baseStation = m_Mid.LowerBaseOf(baseStation);
                if (!PairRuns(baseStation))
                    break;
                any |= TramLodgeNear(baseStation);
            }
            return any;
        }

        /// <summary>The pair of the lift from this base and the one above it runs in summer (MidStationRules.RunsInSummer).</summary>
        private bool PairRuns(Entity lowerBase)
        {
            Entity upperBase = m_Mid.UpperBaseOf(lowerBase);
            return upperBase != Entity.Null &&
                   MidStationRules.RunsInSummer(m_Mid.SummerOpen(lowerBase), CompleteAt(lowerBase, out Entity lowerTop), CompleteAt(upperBase, out Entity upperTop),
                                                PlayerClosed(lowerBase) || PlayerClosed(lowerTop), PlayerClosed(upperBase) || PlayerClosed(upperTop));
        }

        /// <summary>The lift from this base is complete in the census rows of this snapshot.</summary>
        private bool CompleteAt(Entity baseStation, out Entity top)
        {
            for (int i = 0; i < m_Rows.Count; i++)
                if (m_Rows[i].State == LiftCensus.State.Complete && LiftCensusSystem.Ent(m_Rows[i].Base) == baseStation)
                {
                    top = LiftCensusSystem.Ent(m_Rows[i].Top);
                    return true;
                }
            top = Entity.Null;
            return false;
        }

        /// <summary>The station lights' read (SkiBuildingLightsSystem): per complete lift of the last snapshot its base, top, ski
        /// area sign, whether it runs now (its area not closed, the tram's sightseeing exemption included; not held for power; not
        /// closed by the player at either station) and its NightElsewhere. Main thread.</summary>
        internal void CopyStationLifts(List<(Entity Base, Entity Top, Entity Sign, bool Runs, bool NightElsewhere)> into)
        {
            into.Clear();
            for (int i = 0; i < m_LiftList.Count && i < m_LiftBases.Count; i++)
            {
                LiftCharge lc = m_LiftList[i];
                if (lc.State != LiftCensus.State.Complete)
                    continue;
                Entity b = m_LiftBases[i];
                into.Add((b, lc.Top, lc.Sign, !lc.Closed && !lc.NoPowerHeld && !PlayerClosed(b) && !PlayerClosed(lc.Top), lc.NightElsewhere));
            }
        }

        /// <summary>One complete lift as MountainJobsSystem staffs it.</summary>
        internal struct LiftStaffRow
        {
            public Entity Base, Sign; // Sign Null = Not linked
            public int Type; // SkiCatalog.Lifts index
            public bool TramIntake, Sights, PlayerClosed;
        }

        /// <summary>The job carrier's read (MountainJobsSystem): every complete lift of the last snapshot. Main thread.</summary>
        internal void CopyLiftStaff(List<LiftStaffRow> into)
        {
            into.Clear();
            for (int i = 0; i < m_LiftList.Count && i < m_LiftBases.Count; i++)
            {
                LiftCharge lc = m_LiftList[i];
                Entity b = m_LiftBases[i];
                if (lc.State != LiftCensus.State.Complete || b == Entity.Null || lc.Type >= SkiCatalog.Lifts.Count)
                    continue;
                into.Add(new LiftStaffRow
                {
                    Base = b, Sign = lc.Sign, Type = lc.Type, TramIntake = lc.TramIntake, Sights = lc.Sights, PlayerClosed = PlayerClosed(b) || PlayerClosed(lc.Top),
                });
            }
        }

        /// <summary>One complete lift as the season report reads it. FullPerMonth = its price at full billing, whatever it is billed now.</summary>
        internal struct LiftSeasonRow
        {
            public Entity Base, Top, Sign; // Sign Null = Not linked
            public bool Full, PlayerClosed, NoPower, Ruin; // Ruin: its base or top station is destroyed
            public float FullPerMonth;
        }

        /// <summary>The season report's read (SkiSeasonReportSystem): every complete lift of the last snapshot. Main thread.</summary>
        internal void CopyLiftSeason(List<LiftSeasonRow> into)
        {
            into.Clear();
            for (int i = 0; i < m_LiftList.Count && i < m_LiftBases.Count; i++)
            {
                LiftCharge lc = m_LiftList[i];
                Entity b = m_LiftBases[i];
                if (lc.State != LiftCensus.State.Complete || b == Entity.Null)
                    continue;
                LiftTypeDef def = SkiCatalog.LiftByIndex(lc.Type) ?? SkiCatalog.Lifts[0];
                into.Add(new LiftSeasonRow
                {
                    Base = b, Top = lc.Top, Sign = lc.Sign, Full = lc.Billing == SkiMoneyRules.LiftBilling.Full, PlayerClosed = PlayerClosed(b) || PlayerClosed(lc.Top),
                    NoPower = lc.NoPowerHeld, Ruin = EntityManager.HasComponent<Destroyed>(b) || (EntityManager.Exists(lc.Top) && EntityManager.HasComponent<Destroyed>(lc.Top)),
                    FullPerMonth = SkiMoneyRules.LiftFullRate(lc.LengthM, def.FixedPerMonth, def.PerKmPerMonth),
                });
            }
        }

        /// <summary>What this lift costs a month while it runs and while the player has it closed, whatever it is billed now (the hub's Close
        /// lift tooltip).</summary>
        internal static void MonthCosts(in LiftCharge lc, out float running, out float closed)
        {
            LiftTypeDef def = SkiCatalog.LiftByIndex(lc.Type) ?? SkiCatalog.Lifts[0];
            running = SkiMoneyRules.LiftFullRate(lc.LengthM, def.FixedPerMonth, def.PerKmPerMonth);
            closed = SkiMoneyRules.LiftRate(SkiMoneyRules.LiftBilling.ClosedByPlayer, lc.LengthM, def.FixedPerMonth, def.PerKmPerMonth, LiftClosedRule.NoOpenRunShare(def));
        }

        private SkiRiderSystem m_Riders;   // resolved lazily (GetExistingSystemManaged, never created here): the riders on a closed lift

        private bool PlayerHeldNow(Entity baseStation, Entity top, bool complete, bool noPowerHeld)
        {
            if (!complete || !(PlayerClosed(baseStation) || PlayerClosed(top)))
                return false;
            m_Riders ??= World.GetExistingSystemManaged<SkiRiderSystem>();
            return LiftClosedRule.PlayerHeld(true, true, m_Riders != null && m_Riders.OccupiedLift(baseStation), noPowerHeld);
        }

        /// <summary>A lift's player hold is not the published one: closed, opened, or its last rider got off since the last snapshot.</summary>
        private bool PlayerHoldMoved()
        {
            for (int i = 0; i < m_LiftList.Count && i < m_LiftBases.Count; i++)
            {
                LiftCharge lc = m_LiftList[i];
                if (PlayerHeldNow(m_LiftBases[i], lc.Top, lc.State == LiftCensus.State.Complete, lc.NoPowerHeld) != lc.PlayerHeld)
                    return true;
            }
            return false;
        }

        /// <summary>The player's Close lift is on at this station (SkiLiftService bit 0, SkiRiderSystem.IsPlayerClosed's read).</summary>
        private bool PlayerClosed(Entity station) =>
            station != Entity.Null && EntityManager.Exists(station) && EntityManager.TryGetComponent(station, out SkiLiftService s) && s.CloseRequested;

        /// <summary>Every summer lodge of this tram base joins the snapshot's sightseeing lodges (TakesSightseers).
        /// The spots are built: TramLodgeNear ran for this base first.</summary>
        private void AddSightseeingLodges(Entity baseStation, Entity top)
        {
            if (baseStation == Entity.Null || !m_TransformRO.TryGetComponent(baseStation, out Game.Objects.Transform t))
                return;
            for (int i = 0; i < m_LodgeSpots.Count; i++)
                if (SummerLodge(m_LodgeSpots[i], baseStation, t.m_Position.xz))
                    m_SightseeingLodgesNext.Add((m_LodgeSpots[i].Lodge, baseStation, top));
        }

        private void BuildLodgeSpots()
        {
            m_LodgeSpots.Clear();
            if (m_OffSeason == null)
                m_OffSeason = World.GetExistingSystemManaged<OffSeasonStaffSystem>();
            m_Attractiveness.CopyTopLevelLinks(m_LinkScratch, m_LinkSignScratch);
            EntityManager em = EntityManager;
            for (int i = 0; i < m_LinkScratch.Count; i++)
            {
                Entity b = m_LinkScratch[i];
                if (b == Entity.Null || !em.Exists(b) || em.HasComponent<Deleted>(b) || em.HasComponent<Temp>(b) || em.HasComponent<Destroyed>(b))
                    continue;
                if (!m_PrefabRO.TryGetComponent(b, out PrefabRef pr) || !m_Attractiveness.IsLodgePrefab(pr.m_Prefab))
                    continue;
                if (m_BuildingRO.TryGetComponent(b, out Building building) && BuildingUtils.CheckOption(building, BuildingOption.Inactive) &&
                    !(m_OffSeason != null && m_OffSeason.IsClosedByResort(b)))
                    continue;   // the player switched it off: no sightseers come from it
                if (m_TransformRO.TryGetComponent(b, out Game.Objects.Transform t))
                    m_LodgeSpots.Add((b, t.m_Position.xz));
            }
        }

        private void ClearSnapshot()
        {
            m_Lifts.Clear();
            m_LiftsNext.Clear();
            m_LiftList.Clear();
            m_LiftListNext.Clear();
            m_LiftBases.Clear();
            m_LiftBasesNext.Clear();
            m_Resorts.Clear();
            m_ResortsNext.Clear();
            m_AreaClosed.Clear();
            m_AreaClosedNext.Clear();
            m_ClosedPairs.Clear();
            m_ClosedPairsNext.Clear();
            m_PairFlags.Clear();
            m_PairFlagsNext.Clear();
            m_SeasonStations.Clear();
            m_SeasonStationsNext.Clear();
            m_SeasonKnownStations.Clear();
            m_SeasonKnownStationsNext.Clear();
            m_StationAreas.Clear();
            m_StationAreasNext.Clear();
            m_UnpoweredSince.Clear();
            m_UnpoweredSinceNext.Clear();
            m_PlayerClose.Clear();
            m_PlayerCloseNext.Clear();
            m_ClosedDaySignature = 0;
            m_Elsewhere.Clear();
            m_ElsewhereNext.Clear();
            m_TramLodges.Clear();
            m_TramLodgesNext.Clear();
            m_SightseeingLodges.Clear();
            m_SightseeingLodgesNext.Clear();
            m_LodgeSpots.Clear();
            m_TramKnown = false;
            m_ResortOrder.Clear();
            m_Rows.Clear();
            m_TotalRate = m_TotalFullKm = m_TotalReducedKm = 0f;
            m_TotalFull = m_TotalReduced = m_TotalNoOpenRun = m_TotalClosedByPlayer = 0;
        }

        private void FillResortOrder()
        {
            m_ResortOrder.Clear();
            bool notLinked = false;
            foreach (var pair in m_Resorts)
            {
                if (pair.Key == Entity.Null)
                    notLinked = true;
                else
                    m_ResortOrder.Add(pair.Key);
            }
            m_ResortOrder.Sort(EntityOrder.Instance);
            if (notLinked)
                m_ResortOrder.Add(Entity.Null);
        }

        /// <summary>Index, then Version (the SkiResortIndex / EntityRef.CompareTo order). One instance, no allocation per sort.</summary>
        private sealed class EntityOrder : IComparer<Entity>
        {
            public static readonly EntityOrder Instance = new EntityOrder();

            public int Compare(Entity a, Entity b)
            {
                return a.Index != b.Index ? a.Index.CompareTo(b.Index) : a.Version.CompareTo(b.Version);
            }
        }

        /// <summary>A live base station's power through the one reader and the one predicate. A missing or dead base station reads
        /// false (only matters for Complete rows, which have a live base).</summary>
        private bool IsPowered(Entity baseStation)
        {
            if (baseStation == Entity.Null || !EntityManager.Exists(baseStation) || EntityManager.HasComponent<Deleted>(baseStation))
                return false;
            return LiftServedRule.IsPowered(m_Census.ReadLiftPower(baseStation));
        }

        /// <summary>The lift's ski area has a counted run, for billing: the released score's RunsCounted from the attraction snapshot (a
        /// plain main-thread read, as the ticket gate's). Unknown reads true (full): not linked, no score yet, or the area's first score
        /// after a load still held (SkiMoneyRules.LiftAreaRunOpen).</summary>
        private bool AreaRunOpen(Entity sign, out bool settled)
        {
            SkiResortAttractivenessSystem.AreaScoreView v = default;
            bool linked = sign != Entity.Null;
            bool known = linked && m_Attractiveness.TryGetAreaScore(sign, out v);
            bool held = known && (v.WriteHeld || m_Attractiveness.RunsComing(sign));
            settled = known && !held; // a released score: the run count is the truth (else LiftAreaRunOpen reads "open")
            // The area-season count (SkiResortScore.SeasonRunsOf): an open cat track alone does not keep the chairs running
            return SkiMoneyRules.LiftAreaRunOpen(linked, known, held, known ? v.Result.SeasonRuns : 0);
        }

        /// <summary>The area runs a night session (a counted lit piste in its released score): its lifts close at 22:00, else at
        /// sunset. Unknown or held reads false (the day closing). TrailSignSystem.NightOf adds a latch for the board lamp; the carriers'
        /// rest needs none, since a lift rests only when its carriers and its line are empty.</summary>
        private bool AreaNightRun(Entity sign)
        {
            return sign != Entity.Null && m_Attractiveness.TryGetAreaScore(sign, out SkiResortAttractivenessSystem.AreaScoreView v) &&
                   !v.WriteHeld && v.Result.NightRunsCounted > 0;
        }

        /// <summary>THE area read of one snapshot. Returns the billing's area state (<see cref="AreaRunOpen"/>, unchanged) and
        /// <paramref name="closed"/> = the lift's closed flag. That flag is LiftClosedRule's published state of the area, stepped once per area per
        /// snapshot with that same state (the first row of the area does the step, the rest read it). Not linked: never closed. An area
        /// whose score is not released yet (unknown / first write held) is not stepped: it stays open until the first real observation,
        /// which is then taken at once. <paramref name="known"/>: that first observation was taken (always true when not linked).</summary>
        private bool AreaRunState(Entity sign, uint frame, out bool closed, out bool known)
        {
            bool open = AreaRunOpen(sign, out bool settled);
            closed = false;
            known = true;   // no ski area: never closed, so its season is known
            if (sign == Entity.Null)
                return open;
            if (!m_AreaClosedNext.TryGetValue(sign, out AreaClosedState st))
            {
                m_AreaClosed.TryGetValue(sign, out st);
                if (settled)
                    LiftClosedRule.Step(ref st, open, frame);
                m_AreaClosedNext[sign] = st;
            }
            closed = LiftClosedRule.ClosedFor(true, st);
            known = st.Known;
            return open;
        }

        /// <summary>A lift of a closed area: closed too, unless it serves an open trail of another area (LiftClosedRule.ClosedWith).
        /// <paramref name="known"/> false: that other area waits for its ratings after a load.</summary>
        private bool ClosedElsewhereToo(LiftKey key, ElsewhereRuns elsewhere, uint frame, out bool known)
        {
            m_Elsewhere.TryGetValue(key, out AreaClosedState st);
            bool wasClosed = m_Lifts.TryGetValue(key, out LiftCharge last) && last.SeasonClosed;
            bool closed = LiftClosedRule.ClosedWith(true, elsewhere, wasClosed, ref st, frame, out known);
            if (st.Known)
                m_ElsewhereNext[key] = st;
            return closed;
        }

        /// <summary>The lift's ski-area rule (engine notes: ski area).</summary>
        private Entity Resolve(LiftCensus.Row r)
        {
            if (!TryLiveXz(LiftCensusSystem.Ent(r.Base), out float2 at) && !TryLiveXz(LiftCensusSystem.Ent(r.Top), out at))
                at = AnchorEdgeStart(LiftCensusSystem.Ent(r.Id));
            return m_Index.TryResolve(at, SkiRunOwnershipSystem.TetherMeters, out EntityRef sign, out float _)
                ? LiftCensusSystem.Ent(sign)
                : Entity.Null;
        }

        private bool TryLiveXz(Entity e, out float2 xz)
        {
            xz = new float2(float.NaN, float.NaN);
            if (e == Entity.Null || !EntityManager.Exists(e) || EntityManager.HasComponent<Deleted>(e) ||
                !m_TransformRO.TryGetComponent(e, out Game.Objects.Transform t))
                return false;
            xz = t.m_Position.xz;
            return true;
        }

        /// <summary>A station-less row's anchor: its id edge's start node. NaN when unreadable (TryResolve then returns Not linked).
        /// The stats system's AnchorEdgeStart rule.</summary>
        private float2 AnchorEdgeStart(Entity edge)
        {
            if (edge != Entity.Null && m_EdgeRO.TryGetComponent(edge, out Game.Net.Edge e) &&
                m_NodeRO.TryGetComponent(e.m_Start, out Game.Net.Node n))
                return n.m_Position.xz;
            return new float2(float.NaN, float.NaN);
        }

        /// <summary>Live signs (Destroyed included) into the index, from the ownership system's sign cache: O(signs), no
        /// walk over the city's Park buildings and no sync on their writers.</summary>
        private void BuildSignIndex()
        {
            m_Index.Clear();
            if (!m_Ownership.PrefabSetsReady)
                return;
            m_Ownership.CopyGates(m_IndexGates, m_IndexGatePos);
            for (int g = 0; g < m_IndexGates.Count; g++)
            {
                float2 xz = m_IndexGatePos[g];
                if (!math.isnan(xz.x))
                    m_Index.Add(LiftCensusSystem.Ref(m_IndexGates[g]), xz);
            }
        }

        private readonly List<Entity> m_IndexGates = new List<Entity>(4);
        private readonly List<float2> m_IndexGatePos = new List<float2>(4);


        private void Charge(uint elapsedFrames)
        {
            if (!m_Census.IsArmed)
            {
                m_Meter.SetIdle(IdleCensusOff);
                return;
            }
            float total = m_LiftList.Count > 0 ? m_TotalRate : 0f;
            if (!m_Meter.Begin(total, IdleNoLifts))
                return;

            int dpy = m_TimeSystem.daysPerYear;
            int debit = m_Meter.Accrue(total, elapsedFrames, dpy);

            // Attribution: exact shares of what accrued this pass (sum = the accrued amount. The floored debit differs by the carry, < 1
            // credit).
            SkiResortLedger ledger = m_Counter.Ledger;
            for (int i = 0; i < m_ResortOrder.Count; i++)
            {
                Entity sign = m_ResortOrder[i];
                if (m_Resorts.TryGetValue(sign, out ResortLiftCharge rc))
                    ledger.AddLiftCharge(LiftCensusSystem.Ref(sign), SkiMoneyRules.AccruedShare(rc.RatePerMonth, elapsedFrames, dpy));
            }

            m_MoneyRW.Update(this);
            bool debited = m_Meter.Debit(EntityManager, m_CitySystem.City, debit, m_MoneyRW, Dependency, out JobHandle debitJob);
            Dependency = debitJob;   // the debit is a job, no main-thread wait on the city's money
            if (!debited)
                return;
            if (!m_Meter.Billed(total, out int rateBucket, out bool force))
                return; // the trailing fold is flushed by OnUpdate
            // The reduced part names how many are reduced for no open run or closed by the player. Zero parts stay out.
            string full = m_TotalFull > 0 ? $"{m_TotalFull} lift(s) full ({m_TotalFullKm:F1} km)" : "";
            string reduced = m_TotalReduced > 0
                ? $"{m_TotalReduced} reduced ({m_TotalReducedKm:F1} km" + (m_TotalNoOpenRun > 0 ? $"; {m_TotalNoOpenRun} for no open run" : "") +
                  (m_TotalClosedByPlayer > 0 ? $"; {m_TotalClosedByPlayer} closed by the player)" : ")")
                : "";
            string body = $"-{debit} this pass (carry {m_Meter.Carry:F2}) — rate {rateBucket}/month = " +
                          (full.Length > 0 && reduced.Length > 0 ? full + " + " + reduced : full + reduced) +
                          $"; by type: {ByType()}; by ski area: {ByArea()}; balance before this debit {AccrualMeter.Balance(m_MoneyRW, m_CitySystem.City)}";
            m_Meter.Offer(body, force, debit, rateBucket);
        }

        /// <summary>"fixedGrip 2 full + 1 reduced = 6000" per lift type present in the last snapshot, zero parts out (log only: allocates
        /// when a charge line is written).</summary>
        private string ByType()
        {
            var sb = new StringBuilder();
            IReadOnlyList<LiftTypeDef> lifts = SkiCatalog.Lifts;
            for (int t = 0; t < lifts.Count; t++)
            {
                int full = 0, reduced = 0;
                float rate = 0f;
                for (int i = 0; i < m_LiftList.Count; i++)
                {
                    LiftCharge c = m_LiftList[i];
                    if (c.Type != t)
                        continue;
                    if (c.Billing == SkiMoneyRules.LiftBilling.Full) full++;
                    else reduced++;
                    rate += c.RatePerMonth;
                }
                if (full + reduced == 0)
                    continue;
                if (sb.Length > 0)
                    sb.Append(", ");
                sb.Append(lifts[t].Id).Append(' ').Append(SkiLogLine.JoinNonzero(" + ", (full, "full"), (reduced, "reduced"))).Append(" = ")
                  .Append(math.round(rate).ToString("F0"));
            }
            return sb.Length > 0 ? sb.ToString() : "none";
        }

        /// <summary>"fixedGrip 2500 + 1000/km, detachable 5000 + 2000/km, ..." (the ARMED line).</summary>
        private static string TypeRatesText()
        {
            var sb = new StringBuilder();
            IReadOnlyList<LiftTypeDef> lifts = SkiCatalog.Lifts;
            for (int t = 0; t < lifts.Count; t++)
            {
                if (sb.Length > 0)
                    sb.Append(", ");
                sb.Append(lifts[t].Id).Append(' ').Append(lifts[t].FixedPerMonth.ToString("F0")).Append(" + ")
                  .Append(lifts[t].PerKmPerMonth.ToString("F0")).Append("/km");
            }
            return sb.ToString();
        }

        /// <summary>"{sign i:v} {rate}, ..., not linked {rate}" (signs by Index / Version; "not linked" only when nonzero).</summary>
        private string ByArea()
        {
            var sb = new StringBuilder();
            float notLinked = 0f;
            for (int i = 0; i < m_ResortOrder.Count; i++)
            {
                Entity sign = m_ResortOrder[i];
                if (!m_Resorts.TryGetValue(sign, out ResortLiftCharge rc))
                    continue;
                if (sign == Entity.Null)
                {
                    notLinked = rc.RatePerMonth;
                    continue;
                }
                sb.Append(SkiLog.Ent(sign)).Append(' ').Append(math.round(rc.RatePerMonth).ToString("F0")).Append(", ");
            }
            if (math.round(notLinked) != 0f)
                sb.Append("not linked ").Append(math.round(notLinked).ToString("F0"));
            else if (sb.Length > 0)
                sb.Length -= 2;   // the last ", "
            return sb.Length > 0 ? sb.ToString() : "none";
        }

        /// <summary>Folded lines whose window has passed (or all of them before a load / at quit).</summary>
        private void FlushFolds(bool all)
        {
            if (all)
            {
                m_Meter.Flush();
                m_StateLog.Flush();
            }
            else
            {
                m_Meter.Tick();
                m_StateLog.Tick();
            }
        }

        /// <summary>`Lifts [cost]`, once per load. Only passes whose snapshot had at least one lift row count (32 passes over an empty
        /// census measured nothing).</summary>
        private void RecordPassCost(double ms)
        {
            if (m_CostLogged || m_Rows.Count == 0)
                return;
            m_CostPasses++;
            m_CostSumMs += ms;
            if (ms > m_CostMaxMs)
                m_CostMaxMs = ms;
            if (m_CostPasses < Tuning.CostPasses)
                return;
            m_CostLogged = true;
            Mod.Log.Info($"Lifts [cost] main thread per pass: mean {m_CostSumMs / m_CostPasses:F3} ms, max {m_CostMaxMs:F3} ms " +
                         $"over {m_CostPasses} passes with lifts ({m_Rows.Count} lift rows, {m_Index.Count} signs); power poll every " +
                         $"{Tuning.PowerPollTicks * 4} frames mean {(m_CostPolls > 0 ? m_PollSumMs / m_CostPolls : 0.0):F3} ms over " +
                         $"{m_CostPolls} poll(s) with lifts, {m_PowerSnapshots} snapshot(s) taken on a power change");
        }

        /// <summary>The base station's custom name, else the top's (quoted), else "lift" (NameSystem.cs:209-212).</summary>
        private string LiftName(Entity baseStation, Entity top)
        {
            if (TryCustomName(baseStation, out string name) || TryCustomName(top, out name))
                return "'" + name + "'";
            return "lift";
        }

        private bool TryCustomName(Entity e, out string name)
        {
            name = null;
            if (e == Entity.Null || !m_NameSystem.TryGetCustomName(e, out string n) || string.IsNullOrEmpty(n))
                return false;
            name = n;
            return true;
        }

        /// <summary>DUMP lines (appends only, never throws).</summary>
        internal void AppendDump(StringBuilder sb)
        {
            try
            {
                sb.Append("  Lifts [charge]: armed ").Append(m_Meter.Armed).Append(", disabled ").Append(m_Disabled)
                  .Append(", idle '").Append(IdleReason).Append("', rate ").Append(m_TotalRate.ToString("F2"))
                  .Append("/month (last pass ").Append(LastMonthlyRate.ToString("F2")).Append("), carry ")
                  .Append(m_Meter.Carry.ToString("F2")).Append(", passes ").Append(m_Meter.Passes)
                  .Append(", snapshots ").Append(m_Snapshots).Append(" (").Append(m_PowerSnapshots)
                  .Append(" on a power change; last '").Append(m_LastSnapshotWhy).Append("', due ")
                  .Append(m_SnapshotDue ?? "none").Append("), census revision ")
                  .Append(m_SnapshotCensusRevision).Append(", power signature ").Append(m_SnapshotPowerSignature)
                  .Append(", power polls ").Append(m_Polls).Append(", revision ").Append(Revision)
                  .Append(", lifts ").Append(m_LiftList.Count).Append(" (").Append(m_TotalFull).Append(" full ")
                  .Append(m_TotalFullKm.ToString("F1")).Append(" km, ").Append(m_TotalReduced).Append(" reduced ")
                  .Append(m_TotalReducedKm.ToString("F1")).Append(" km; ").Append(m_TotalNoOpenRun).Append(" for no open run, ")
                  .Append(m_TotalClosedByPlayer).Append(" closed by the player)\n");
                for (int i = 0; i < m_ResortOrder.Count; i++)
                {
                    Entity sign = m_ResortOrder[i];
                    if (!m_Resorts.TryGetValue(sign, out ResortLiftCharge rc))
                        continue;
                    sb.Append("    ski area ").Append(sign == Entity.Null ? "not linked" : SkiLog.Ent(sign)).Append(": ")
                      .Append(rc.Lifts).Append(" lift(s), ").Append(rc.Complete).Append(" complete, ")
                      .Append(rc.Operating).Append(" operating, ").Append(rc.Full).Append(" full (")
                      .Append(rc.FullKm.ToString("F1")).Append(" km) + ").Append(rc.Reduced).Append(" reduced (")
                      .Append(rc.ReducedKm.ToString("F1")).Append(" km; ").Append(rc.NoOpenRun).Append(" for no open run, ")
                      .Append(rc.ClosedByPlayer).Append(" closed by the player) = ")
                      .Append(rc.RatePerMonth.ToString("F2")).Append("/month\n");
                }
                for (int i = 0; i < m_LiftList.Count; i++)
                    sb.Append("    ").Append(StateBody(m_LiftList[i], m_LiftBases[i])).Append('\n');
            }
            catch (Exception e)
            {
                sb.Append("  Lifts [charge]: dump failed (").Append(e.GetType().Name).Append(": ").Append(e.Message).Append(")\n");
            }
        }
    }
}
