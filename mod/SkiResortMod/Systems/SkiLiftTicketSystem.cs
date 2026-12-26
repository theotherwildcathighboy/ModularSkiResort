// Lift tickets: each arriving guest (SkiGuestCounterSystem.DrainArrivals) pays the ticket price from their household into the city's
// balance when the gate is open (SkiMoneyRules.TicketGateOf). Never into debt: TicketsPaid = min(people, money / price). The rest
// are admitted free and counted as unpaid. Money moves like the vanilla transit fare (ResidentAISystem.cs:3922-3935). One Burst IJob.
// Every payment is one FeeEvent on the vanilla Leisure fee line ("Park Fees"). The job must NOT add it to PlayerMoney.
// BudgetApplySystem.cs:28-60 credits the fee line itself, so adding it here would pay the city twice.
// Phase: GameSimulation, UpdateAfter<SkiLiftTicketSystem, SkiGuestCounterSystem> (Mod.cs). Not load-bearing: the counter's pending list
// is DRAINED. Interval 16. OnGamePreload books the job's results first, after the counter's (BookInFlightForPreload).
// Engine notes: EngineNotes/SkiLiftTicketSystem.md

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.City;
using Game.Economy;
using Game.Prefabs;
using Game.Simulation;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using GameResources = Game.Economy.Resources;
using Household = Game.Citizens.Household;
using HouseholdCitizen = Game.Citizens.HouseholdCitizen;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiLiftTicketSystem : GameSystemBase
    {
        /// <summary>The fee line our income is booked on: the vanilla leisure fee, shown as "Park Fees" in the Budget (1.7.0f1, EconomyUtils.cs:1549-1550,
        /// CityServiceBudgetSystem.cs:233). A const: both Burst jobs read it. Income booked by older builds stays in the
        /// public transport history.</summary>
        internal const PlayerResource FeeLine = PlayerResource.Leisure;

        private static class Tuning
        {
            /// <summary>At most one gate line per this many wall-clock seconds.</summary>
            public const float LogWindowS = 10f;
            /// <summary>Ticks with arrivals timed for the `Tickets [cost]` line.</summary>
            public const int CostTicks = 64;
        }

        // SpendPerPerson = the lodge spend per paying guest of this request (0 = none). The main thread fills it. Spends / SpendIncome =
        // the guests who spent and the ₵ moved for it.
        // Outing = a game-sent tourist party (a vanilla attraction outing from the meeting scan, not a leisure arrival): it passes
        // the party price check at the gate (SkiDayRules.PartyStays), unless a lodge door let it in today (LetIn, LetInAtDoor).
        // Covered = the guest is on the game's park district visit, whose entry fee the game booked: no ticket, pass sale, lesson or lodge spend
        // from us (DistrictCoverRule). Only ever set while a LeisureDistrict exists.
        // Citizen = the one citizen of a leisure-scan arrival (People 1), Null for a party: a resident's paid lesson raises that
        // citizen's SkiAbility on the main thread (ApplyAbility). The job never reads it.
        // Lunch spend (SkiLiftTicketSystem.Lunch.cs): LunchLater = an arrival that pays the arrival part only and owes the lunch
        // (SpendMultiplier = its lodge's tier, kept for the owed record). Lunch = a lunch request, not an arrival (LunchHill at the lunch lodge,
        // LunchBase at the arrival lodge when the window closed): the job takes only SpendPerPerson x People from what the household has.
        private struct TicketRequest
        {
            public int Slot; public Entity Household; public int People; public byte Tourist; public byte Outing; public byte LetIn; public int SpendPerPerson; public byte Covered; public Entity Citizen;
            public byte LunchLater; public float SpendMultiplier; public byte Lunch;
            public byte LessonDone;   // A resident who took a lesson today already (m_LessonToday): no second lesson (ScheduleJob sets it)
            public byte TramLodge;    // Arrived at a lodge a running tram serves (SkiLiftChargeSystem.TakesSightseers): the sightseeing fare
        }
        private const byte LunchHill = 1, LunchBase = 2;
        // RunStateKnown = score present and not held. SchoolActive = the area's score is known and its ski school is installed and not
        // Inactive (Result.SchoolActive).
        // Destination pass (SkiPassRules): DestShare = the share of tourist parties on a pass at this area (its price tolerance prices the
        // fee), DestFee = what a person on one pays per counted day. The main thread fills both (BuildSlots).
        // PriceTolerance = the area's best lodge's tolerance for the party price check (SkiDaySystem.PriceToleranceOf, as the ski days),
        // Worth = what a day there is worth (AreaPrice.Worth). The job multiplies it with the guest's budget (SkiBudgetRules).
        // Per-area prices (SkiLiftTicketSystem.Prices.cs AreaPriceOf, filled by BuildSlots): Ticket = the area's day ticket (0 =
        // tickets off there), LessonPrice, LessonDemand = the lesson demand at it, SalePrice = its pass price now (0 = not on sale), PassTicket (AreaPrice.SeasonTicket) and ValueLeft = what a household judges it by (SkiBudgetRules.PassDemand),
        // AppliedPos = the area's last applied hourly sale window position this season (-1 none), OnDefault = the area's plan in force is the
        // Options default (it sells and honors pool passes), PassEarly = that plan's early price and
        // Locked = it is fixed for the season (which pool passes are good here).
        private struct TicketSlot
        {
            public Entity Sign; public byte RunStateKnown; public int OpenRuns; public byte SchoolActive; public double DestShare; public int DestFee; public int PriceTolerance; public double Worth;
            public int Judged;       // the ticket the lodge spend follows (AreaPrice.Judged): a ticket beyond what a day is worth raises no spend
            public int PassesLeft;   // how many passes the area can still sell (PassesLeftAt)
            public int Ticket, LessonPrice, SalePrice, PassTicket; public double ValueLeft, AppliedPos, LessonDemand; public byte OnDefault, Locked; public int PassEarly;
        }
        // Booked = the income booked as Leisure fees (FeeLine) instead of added to PlayerMoney (tickets, passes, lessons, lodge
        // spend). PassSold (0/1) and PassIncome = the pass this arrival bought (PassSeason = its season key). PassHolders = the people who
        // came in on a pass.
        // DestPaid / DestIncome = the tourists on a destination pass who paid the fee, and the fee money (pass income, not tickets).
        // PriceTurned = the people of a game-sent party that walked away at the price: no ticket, lesson or lodge spend.
        private struct TicketResult { public int Paid, Unpaid, Free, Income, Spends, SpendIncome, Booked, PassSold, PassIncome, PassHolders, PassSeason, Lessons, LessonIncome, DestPaid, DestIncome, DestUnpaid, PriceTurned, Covered, SightseeingFare; public byte NoCity; }
        // One SkiSeasonPass to add or overwrite on the main thread (Flags 0 = a pass bought, else Declined.
        // CannotPay 1 = Declined because the household could not afford the pass it rolled). PricePaid = the price it paid or said no to.
        // Sign = the area whose sale decided it, Pool = SkiPassPlanRules.PoolFlags (the area was on the default plan, and
        // SkiPassRules.OtherAreas.PassFlags) or 0: written as SkiSeasonPassArea with the standing.
        private struct PassWrite { public Entity Household; public int SeasonKey; public int PricePaid; public byte Flags; public byte CannotPay; public Entity Sign; public byte Pool; }

        /// <summary>The Options default lift ticket (clamped, live): the ticket of every area without its own (AreaPriceOf), while Automatic is off.</summary>
        internal int Price { get; private set; } = SkiMoneyRules.TicketPriceDefault;

        /// <summary>The Options switch on the last tick: an area without its own ticket follows its attraction (SkiMoneyRules.AutoTicket).</summary>
        internal bool Automatic { get; private set; } = true;

        /// <summary>The default ticket for the log lines.</summary>
        internal string PriceText => TicketText(Automatic, Price);

        private static string TicketText(bool automatic, int price) => automatic ? "automatic" : price == 0 ? "0 (tickets off)" : price.ToString();

        internal int LodgeSpend { get; private set; } = SkiMoneyRules.LodgeSpendDefault;

        /// <summary>The clamped SeasonPassShare read on the last tick (0 = passes off).</summary>
        internal int PassShare { get; private set; } = SkiMoneyRules.PassShareDefault;

        /// <summary>The clamped SeasonPassPrice read on the last tick (money, 20-3,000, or SkiMoneyRules.PassPriceAuto): the Options default early price.</summary>
        internal int PassPriceSetting { get; private set; } = SkiMoneyRules.PassPriceAuto;

        /// <summary>The clamped LessonShare read on the last tick (0 = lessons off).</summary>
        internal int LessonShare { get; private set; } = SkiMoneyRules.LessonShareDefault;

        internal float LessonMultiplier { get; private set; } = SkiMoneyRules.LessonMultiplierDefault;

        /// <summary>Resort income booked as Leisure fees (FeeLine) this load, as ApplyResults and ApplySale booked it (the counter's
        /// `Guests [month]` totals take month baselines of it).</summary>
        internal long FeeBookedThisLoad => m_FeeBookedTotal;

        private SimulationSystem m_SimulationSystem;
        private TimeSystem m_TimeSystem; // the midday re-arm and the [cost] clock
        private ClimateSystem m_ClimateSystem; // with m_PrefabSystem: the ski season's first month (SkiClimateCalendar)
        private PrefabSystem m_PrefabSystem;
        private CitySystem m_CitySystem;
        private ServiceFeeSystem m_ServiceFeeSystem;   // the fee queue (ResidentAISystem.cs:199 pattern)
        private SkiGuestCounterSystem m_Counter;
        private SkiResortAttractivenessSystem m_Attractiveness;
        private SkiPrefabCatalogSystem m_PrefabCatalog; // the lodge rows (LodgeDefs)
        private SkiLiftChargeSystem m_LiftCharge;
        private LeisureDistrictCheckSystem m_District;   // A LeisureDistrict in the city, and who paid its entry
        private BufferLookup<Efficiency> m_EfficiencyLookup;
        private BufferLookup<GameResources> m_ResourcesLookup;
        private BufferLookup<HouseholdCitizen> m_HouseholdCitizenLookup;   // the guests' budgets (TicketJob)
        private ComponentLookup<Household> m_HouseholdLookup;
        private ComponentLookup<PropertyRenter> m_RenterLookup;
        private ComponentLookup<PlayerMoney> m_PlayerMoneyLookup;
        private ComponentLookup<SkiSeasonPass> m_PassLookup;   // read-only in the job, written on the main thread
        private ComponentLookup<SkiSeasonPassArea> m_PassAreaLookup;   // The standing's area, read-only in the jobs

        // Job data (Persistent, the job owns them while in flight)
        private NativeList<PassWrite> m_PassWrites;   // filled by the job, applied in ApplyResults
        private NativeList<TicketRequest> m_Requests;
        private NativeList<TicketSlot> m_Slots;
        private NativeList<TicketResult> m_Results;
        private NativeList<byte> m_SlotGate;
        private JobHandle m_Handle;
        private bool m_JobInFlight;
        private uint m_JobFrame, m_JobPendingFrame;

        private readonly List<GuestArrival> m_Arrivals = new List<GuestArrival>(16);
        private readonly Dictionary<Entity, int> m_SlotOf = new Dictionary<Entity, int>();
        private readonly Dictionary<Entity, SkiMoneyRules.TicketGate> m_LastGate = new Dictionary<Entity, SkiMoneyRules.TicketGate>();
        private readonly HashSet<Entity> m_FirstPaid = new HashSet<Entity>();
        private readonly FoldedLog m_GateLog = new FoldedLog("Tickets [gate] ", "gate change(s)", Tuning.LogWindowS);
        private readonly FoldedLog m_PassLog = new FoldedLog("Passes [sold] ", "batch(es)", Tuning.LogWindowS,
            w => $"{w.Sum(0):F0} pass(es) sold +{w.Sum(1):F0}, {w.Sum(2):F0} household(s) not buying");
        private readonly FoldedLog m_LessonLog = new FoldedLog("Lessons [sold] ", "batch(es)", Tuning.LogWindowS,
            w => $"{w.Sum(0):F0} lesson(s) +{w.Sum(1):F0}");
        private FoldedLog[] m_Logs;   // the four streams (OnCreate)

        // The gate watch (engine notes "Gate watch"). All reset at load.
        private readonly List<Entity> m_WatchSigns = new List<Entity>(4);
        private readonly HashSet<Entity> m_WatchSeen = new HashSet<Entity>();
        private readonly List<Entity> m_WatchDrop = new List<Entity>(2);
        private readonly Dictionary<Entity, SkiMoneyRules.TicketGate> m_WatchGate = new Dictionary<Entity, SkiMoneyRules.TicketGate>();
        private bool m_WatchPrimed;
        private int m_WatchGeneration, m_WatchChargeRevision, m_WatchPrice;   // m_WatchPrice = PriceRevision
        private long m_GateMismatches;

        private bool m_Armed, m_Disabled, m_NoCityWarned, m_RwhWarned;
        private ErrorLatch m_Error;
        private long m_BusyTicks, m_RequestsTotal, m_GuestsTotal, m_IncomeTotal;
        private long m_FeeBookedTotal;   // this load (DUMP, the counter's month line)
        private long m_SpendsTotal, m_SpendIncomeTotal; // this load (DUMP)
        // Passes, this load (DUMP, the Passes lines). Sold / income as ApplyResults booked them. Declined = rolled out.
        // CannotPay = rolled in without the money. HolderGuests = people who came in on a pass. SeasonKey = the last decided season.
        private long m_PassesSold, m_PassIncomeTotal, m_PassesDeclined, m_PassesCannotPay, m_PassHolderGuests;
        private int m_PassSeasonKey = int.MinValue;
        private bool m_PassFirstLogged;
        private long m_LessonsTotal, m_LessonIncomeTotal;
        private bool m_LessonFirstLogged;
        // Destination pass, this load (DUMP, `Passes [destination]`): people who paid the fee, its money, people who could not pay it.
        private long m_DestGuests, m_DestIncomeTotal, m_DestUnpaid;
        private bool m_DestFirstLogged;
        // This load (DUMP, `Tickets [turned away] first`): people and parties of game-sent outings that walked away at the price.
        private long m_PriceTurnedTotal, m_PriceTurnedParties;
        private bool m_PriceTurnedLogged, m_CoveredLogged, m_SightseeingLogged;
        private readonly FoldedLog m_DestLog = new FoldedLog("Passes [destination] ", "batch(es)", Tuning.LogWindowS,
            w => $"{w.Sum(0):F0} tourist(s) on a pass paid +{w.Sum(1):F0}, {w.Sum(2):F0} could not pay");
        private int m_LargestBatch, m_MaxLagTicks, m_LastLagTicks;
        private int m_CostTicks, m_CostLargestBatch;
        private double m_CostSumMs, m_CostMaxMs;
        private bool m_CostLogged;
        private bool m_CostSkipNext; // true on the arming tick only. RecordCost leaves that tick out
        private int m_CostArmDay = int.MinValue; // SkiDayRules.DayKey of the last midday re-arm or afternoon line
        private int m_CostMeasurements; // `Tickets [cost]` lines this load
        private bool m_CostByRearm; // the measurement in progress was armed at midday (not the load's)

        protected override void OnCreate()
        {
            base.OnCreate();
            TakePresaleTypes();   // FIRSTSYNC: SkiLiftTicketSystem.Presale.cs
            m_Logs = new[] { m_GateLog, m_PassLog, m_LessonLog, m_DestLog };
            m_SimulationSystem = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_TimeSystem = World.GetOrCreateSystemManaged<TimeSystem>();
            m_ClimateSystem = World.GetOrCreateSystemManaged<ClimateSystem>();
            m_Seasons = World.GetOrCreateSystemManaged<SkiSeasonSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_CitySystem = World.GetOrCreateSystemManaged<CitySystem>();
            m_ServiceFeeSystem = World.GetOrCreateSystemManaged<ServiceFeeSystem>();
            m_Counter = World.GetOrCreateSystemManaged<SkiGuestCounterSystem>();
            m_Attractiveness = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            // After the attractiveness system, which creates the catalog in its own OnCreate (creation order = load-hook order,
            // GameSystemBase.cs:27-29).
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_LiftCharge = World.GetOrCreateSystemManaged<SkiLiftChargeSystem>();
            m_District = World.GetOrCreateSystemManaged<LeisureDistrictCheckSystem>();
            m_EfficiencyLookup = GetBufferLookup<Efficiency>(isReadOnly: true);
            m_ResourcesLookup = GetBufferLookup<GameResources>(isReadOnly: false);
            m_HouseholdCitizenLookup = GetBufferLookup<HouseholdCitizen>(isReadOnly: true);
            m_HouseholdLookup = GetComponentLookup<Household>(isReadOnly: true);
            m_RenterLookup = GetComponentLookup<PropertyRenter>(isReadOnly: true);
            m_PlayerMoneyLookup = GetComponentLookup<PlayerMoney>(isReadOnly: true);
            m_PassLookup = GetComponentLookup<SkiSeasonPass>(isReadOnly: true);
            m_PassAreaLookup = GetComponentLookup<SkiSeasonPassArea>(isReadOnly: true);
            m_PassWrites = new NativeList<PassWrite>(16, Allocator.Persistent);
            m_Requests = new NativeList<TicketRequest>(16, Allocator.Persistent);
            m_Slots = new NativeList<TicketSlot>(4, Allocator.Persistent);
            m_Results = new NativeList<TicketResult>(16, Allocator.Persistent);
            m_SlotGate = new NativeList<byte>(4, Allocator.Persistent);
            SaleOnCreate();   // the pre-season pass sale (SkiLiftTicketSystem.Presale.cs)
            LunchOnCreate();  // Lunch spend (SkiLiftTicketSystem.Lunch.cs)
            // Job reflection data and JIT before the first Schedule (the PrewarmJit precedent).
            IJobExtensions.EarlyJobInit<TicketJob>();
            Mod.Log.Info($"{nameof(SkiLiftTicketSystem)} created");
        }

        public override int GetUpdateInterval(SystemUpdatePhase phase)
        {
            return 16;
        }

        protected override void OnDestroy()
        {
            try
            {
                if (m_JobInFlight)
                    ApplyResults(quiet: true);
                m_Handle.Complete();
                FoldedLog.FlushAll(m_Logs);
            }
            catch (Exception)
            {
                // teardown: nothing left to report to
            }
            SaleOnDestroy();
            LunchOnDestroy();
            if (m_PassWrites.IsCreated) m_PassWrites.Dispose();
            if (m_Requests.IsCreated) m_Requests.Dispose();
            if (m_Slots.IsCreated) m_Slots.Dispose();
            if (m_Results.IsCreated) m_Results.Dispose();
            if (m_SlotGate.IsCreated) m_SlotGate.Dispose();
            base.OnDestroy();
        }

        /// <summary>Called by SkiGuestCounterSystem.OnGamePreload BEFORE it writes the `(until the load)` month lines. The counter's
        /// preload runs first (it subscribes first), so without this the line missed the last ticket batch. Books the job in flight,
        /// if any. This system's own OnGamePreload then finds nothing in flight. Never throws (one WARN instead).</summary>
        internal void BookInFlightForPreload()
        {
            try
            {
                if (m_JobInFlight)
                    ApplyResults(quiet: false);
            }
            catch (Exception e)
            {
                Mod.Log.Warn($"Tickets: the last ticket results could not be booked before the month line " +
                             $"({e.GetType().Name}: {e.Message}) — non-fatal");
            }
        }

        /// <summary>A load (or leaving to the menu): the job's results reach the ledger before it resets,
        /// then the gate fold is written. Never throws (GameSystemBase.cs:85-96).</summary>
        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            try
            {
                if (m_JobInFlight)
                    ApplyResults(quiet: false);
                if (m_SaleInFlight)
                    ApplySale(quiet: false, all: true);   // money already moved must reach the ledger and the households
                FoldedLog.FlushAll(m_Logs);
                FlushSaleDay();
            }
            catch (Exception e)
            {
                Mod.Log.Warn($"Tickets: the last ticket results or folded gate lines could not be written before the load " +
                             $"({e.GetType().Name}: {e.Message}) — non-fatal");
            }
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);

            m_Handle.Complete();
            m_JobInFlight = false;
            SaleOnLoad();
            PricesOnLoad();
            m_Requests.Clear();
            m_Slots.Clear();
            m_Results.Clear();
            m_SlotGate.Clear();
            m_PassWrites.Clear();
            m_PassLog.Reset();   // flushed in OnGamePreload. Nothing carries over
            m_LetInAtDoor.Clear();
            m_GateToday.Clear();
            m_LessonToday.Clear();   // Memory only (a load may sell a resident a second lesson that day)
            m_LessonTodayKey = int.MinValue;
            m_LessonRepeatsSkipped = 0;
            m_LessonLog.Reset(); // flushed in OnGamePreload. Nothing carries over
            m_Arrivals.Clear();
            m_SlotOf.Clear();
            m_LastGate.Clear();
            m_FirstPaid.Clear();
            m_GateLog.Reset();   // flushed in OnGamePreload. Nothing carries over
            m_WatchSigns.Clear();
            m_WatchSeen.Clear();
            m_WatchDrop.Clear();
            m_WatchGate.Clear();
            m_WatchPrimed = false;
            m_WatchGeneration = m_WatchChargeRevision = m_WatchPrice = 0;
            m_GateMismatches = 0;
            m_Armed = false;
            m_Disabled = false;
            m_NoCityWarned = false;
            m_RwhWarned = false;           // one WARN per load
            m_FeeBookedTotal = 0;
            m_BusyTicks = m_RequestsTotal = m_GuestsTotal = m_IncomeTotal = 0;
            m_SpendsTotal = m_SpendIncomeTotal = 0;
            m_PassVisits.Clear();
            m_PassesSold = m_PassIncomeTotal = m_PassesDeclined = m_PassesCannotPay = m_PassHolderGuests = 0;
            m_PassSeasonKey = int.MinValue;
            m_PassFirstLogged = false;
            m_LessonsTotal = m_LessonIncomeTotal = 0;
            m_LessonFirstLogged = false;
            AbilityOnLoad();
            LunchOnLoad();     // Owed lunches and notes are memory only
            m_DestGuests = m_DestIncomeTotal = m_DestUnpaid = 0;
            m_DestFirstLogged = false;
            m_PriceTurnedTotal = m_PriceTurnedParties = 0;
            m_PriceTurnedLogged = m_CoveredLogged = m_SightseeingLogged = false;
            m_DestLog.Reset();   // flushed in OnGamePreload. Nothing carries over
            m_LargestBatch = m_MaxLagTicks = m_LastLagTicks = 0;
            m_CostTicks = m_CostLargestBatch = 0;
            m_CostSumMs = m_CostMaxMs = 0.0;
            m_CostLogged = false;
            m_CostSkipNext = false;
            m_CostArmDay = int.MinValue;
            m_CostMeasurements = 0;
            m_CostByRearm = false; // the load's measurement is not a midday one
            Price = ReadPrice();
            Automatic = ReadAutomatic();
            LodgeSpend = ReadLodgeSpend();
            PassShare = ReadPassShare();
            PassPriceSetting = ReadPassPrice();
            LessonShare = ReadLessonShare();
            LessonMultiplier = ReadLessonMultiplier();

            if (mode != GameMode.Game)
                return;

            m_Armed = true;
            SkiLog.Armed("Tickets", $"Tickets: ARMED — default ticket {PriceText} (LiftTicketAutomatic, LiftTicketPrice, 0 = off), paid once per counted guest on arrival " +
                         $"from the household (never below 0), booked as fees; lodge spend {LodgeSpend} per paying guest " +
                         $"(LodgeSpendPerGuest), {SkiMoneyRules.LunchSpendPercent} % of it at lunch; " + PassArmedText() + "; " +
                         LessonArmedText() + $"; settings read live; LogWindowS={Tuning.LogWindowS:0} s (one folded line per window)");
            WarnRwhOnce();
        }

        private string LessonArmedText()
        {
            return LessonShare > 0
                ? $"lessons: {LessonShare} % at an active ski school (LessonShare), default price {LessonMultiplier:0.0#} × the area's ticket (LessonMultiplier)"
                : "lessons: off (LessonShare 0)";
        }

        private string PassArmedText()
        {
            return PassShare > 0
                ? $"season passes: {PassShare} % (SeasonPassShare), per area plan; defaults ticket {PriceText}, early {PassSettingText(PassPriceSetting)}, +" +
                  SkiPassRules.StepPct + $" % from season month 3, on sale in months 1-4, full demand up to {SkiMoneyRules.PassFullAt} × the ticket"
                : "season passes: off (SeasonPassShare 0; holders keep what they bought)";
        }

        /// <summary>One WARN per load when Realistic Workplaces And Households (assembly "RWH", by name only,
        /// SkiOtherMods) is loaded (income is always booked as fees). RWH replaces BudgetApplySystem with its own copy, so
        /// whether fee income reaches the treasury there is UNVERIFIED. The behavior does not depend on it.</summary>
        private void WarnRwhOnce()
        {
            if (m_RwhWarned || !SkiOtherMods.RealisticWorkplacesDetected)
                return;
            m_RwhWarned = true;
            Mod.Log.Warn("Tickets: Realistic Workplaces And Households (assembly RWH) is loaded and resort income is booked as " +
                         "public transportation fees: it replaces BudgetApplySystem with its own copy, so whether fee income " +
                         "reaches the treasury there is UNVERIFIED (warned once per load)");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiLiftTicketSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            try
            {
                if (m_Disabled || !m_Armed)
                    return;
                // 0a. A midday measurement not finished when the game day ended is written partial (inside the try, after the disarmed / disabled return).
                CostDayEnd();
                // 0. The cost measurement re-arms once per game day at midday. The arming tick is not measured (the flag lives for this tick only).
                m_CostSkipNext = RearmCostAtMidday();
                long t0 = Stopwatch.GetTimestamp();

                // 1. Last tick's job (done by now) → the ledger.
                if (m_JobInFlight)
                    ApplyResults(quiet: false);
                // 1b. Last tick's pre-season sale (done by now) → standings, ledger, `Passes [season sale]`.
                if (m_SaleInFlight)
                    ApplySale(quiet: false);

                // 2. The price, live.
                int price = ReadPrice();
                bool automatic = ReadAutomatic();
                if (price != Price || automatic != Automatic)
                {
                    Mod.Log.Info($"Tickets [price] default lift ticket {PriceText} → {TicketText(automatic, price)}");
                    Price = price;
                    Automatic = automatic;
                }
                // 2a. The lodge-spend setting, live.
                int spend = ReadLodgeSpend();
                if (spend != LodgeSpend)
                {
                    Mod.Log.Info($"Tickets [lodge spend] per paying guest at a lodge {LodgeSpend} → {spend}{(spend == 0 ? " (off)" : "")} " +
                                 "(at the default ticket, × the lodge tier's multiplier, × sqrt(the day ticket price / "+SkiMoneyRules.TicketPriceDefault+"); charged after the ticket while the gate is open, never below 0)");
                    LodgeSpend = spend;
                }
                // 2a''. The two pass settings, live (take effect with the next job scheduled).
                int passShare = ReadPassShare();
                int passPrice = ReadPassPrice();
                if (passShare != PassShare || passPrice != PassPriceSetting)
                {
                    Mod.Log.Info($"Passes [settings] share {PassShare} → {passShare} %, {PassSettingText(PassPriceSetting)} → {PassSettingText(passPrice)}; " +
                                 (passShare == 0 ? "passes off (holders keep what they bought)" : "the pre-season sale (from the season's second month) and first arrivals use the new values"));
                    PassShare = passShare;
                    PassPriceSetting = passPrice;
                }
                // 2a'''. The two lesson settings, live (take effect with the next job scheduled).
                int lessonShare = ReadLessonShare();
                float lessonMult = ReadLessonMultiplier();
                if (lessonShare != LessonShare || lessonMult != LessonMultiplier)
                {
                    LessonShare = lessonShare;
                    LessonMultiplier = lessonMult;
                    Mod.Log.Info("Lessons [settings] " + LessonArmedText());
                }
                FoldedLog.TickAll(m_Logs);

                // 2a''''. Every area's prices (own or the Options defaults), the season lock, the cache the jobs and the hub read.
                RefreshAreaPrices();

                // 2b. The gate watch (engine notes "Gate watch"), whether guests arrive or not.
                WatchGates();

                // 2c. The pre-season pass sale of the first ski area whose gate is Open in a new season. A tick that
                // starts one does not drain arrivals (they stay pending in the counter). A ticket job scheduled in the same window would
                // not see the standings the sale writes next tick. It could sell the same household a pass again.
                if (TryStartSale())
                    return;

                // 3. Drain the counter.
                m_Arrivals.Clear();
                int drained = m_Counter.DrainArrivals(m_Arrivals);
                // A tick without arrivals still runs the job for lunch notes and for owed lunches whose window closed.
                if (drained == 0 && !LunchWork())
                    return;
                m_JobPendingFrame = drained > 0 ? m_Counter.LastPendingFrame : m_SimulationSystem.frameIndex;

                // 4. One slot per area with its own prices, then the job. An area with tickets off books its arrivals free in the job
                // (TicketGateOf(0) = Off per slot).
                BuildSlots(spend);
                if (m_Requests.Length == 0)
                    return;   // lunch notes that book nothing (no owed guest): no job
                ScheduleJob();

                if (drained > 0)
                    RecordCost(SkiFrameCost.Ms(t0), m_Arrivals.Count);
            }
            catch (Exception e)
            {
                m_Disabled = true;
                try
                {
                    m_Handle.Complete();
                }
                catch (Exception)
                {
                    // the first exception is the one worth reporting
                }
                // m_JobInFlight is NOT cleared here. The job above completed and may already have moved household money. Leaving the flag set lets
                // the preload path (OnGamePreload / OnDestroy) book that completed job into the ledger and write the batch's passes. A cleared flag
                // would drop both.
                m_Error.Fail(nameof(SkiLiftTicketSystem), " — lift tickets disabled until the next game load. Please report this stack", e);
            }
        }

        private static int ReadPrice()
        {
            return SkiMoneyRules.ClampTicketPrice(Mod.Settings?.LiftTicketPrice ?? SkiMoneyRules.TicketPriceDefault);
        }

        private static bool ReadAutomatic() => Mod.Settings?.LiftTicketAutomatic ?? true;

        /// <summary>The ticket of an area without its own: the Options price, or the automatic one. It waits (<paramref name="waits"/>) for the next
        /// season while SkiPassPlanRules.TicketWaits. While the area has no score yet (the first moments after a load) it is the lowest one. Nobody
        /// pays then (SkiMoneyRules.TicketGateOf).</summary>
        private int DefaultTicketOf(Entity sign, bool has, in SkiPassPlan c, int season, out bool waits)
        {
            waits = false;
            int price = ReadPrice();
            if (!ReadAutomatic())
                return price;
            waits = SkiPassPlanRules.TicketWaits(has, c.m_Flags, c.m_LockSeason, season);
            if (waits)
                return price > 0 ? price : SkiMoneyRules.TicketPriceDefault;
            SkiResortAttractivenessSystem.AreaScoreView view = default;
            bool known = sign != Entity.Null && m_Attractiveness.TryGetAreaScore(sign, out view) && !view.WriteHeld;
            return SkiMoneyRules.AutoTicket(known ? view.PresaleResult.Attraction : 0);
        }

        private static int ReadLodgeSpend()
        {
            return SkiMoneyRules.ClampLodgeSpend(Mod.Settings?.LodgeSpendPerGuest ?? SkiMoneyRules.LodgeSpendDefault);
        }

        private static int ReadPassShare()
        {
            return SkiMoneyRules.ClampPassShare(Mod.Settings?.SeasonPassShare ?? SkiMoneyRules.PassShareDefault);
        }

        private static int ReadPassPrice()
        {
            return SkiMoneyRules.ClampPassSetting(Mod.Settings?.SeasonPassPrice ?? SkiMoneyRules.PassPriceAuto);
        }

        private static int ReadLessonShare()
        {
            return SkiMoneyRules.ClampLessonShare(Mod.Settings?.LessonShare ?? SkiMoneyRules.LessonShareDefault);
        }

        private static float ReadLessonMultiplier()
        {
            return SkiMoneyRules.ClampLessonMultiplier(Mod.Settings?.LessonMultiplier ?? SkiMoneyRules.LessonMultiplierDefault);
        }


        /// <summary>One slot per distinct sign of this tick's arrivals (gate inputs, the area's own prices) and one request per arrival. With a price and a
        /// lodge-spend setting above 0, a request whose building is a lodge carries SpendPerPerson (the catalog's LodgeDefs view, fetched
        /// once). With either setting at 0 nothing is read.</summary>
        private void BuildSlots(int spendSetting)
        {
            m_SlotOf.Clear();
            m_Slots.Clear();
            m_Requests.Clear();
            IReadOnlyDictionary<Entity, LodgeDef> lodgeDefs = spendSetting > 0 ? m_PrefabCatalog.LodgeDefs : null;
            bool districtInCity = m_District.DistrictInCity;
            // While a lunch on the hill can still come, an arrival pays the arrival part and owes the lunch (SkiLiftTicketSystem.Lunch.cs)
            bool lunchLater = lodgeDefs != null && LunchWindowOpen();
            for (int i = 0; i < m_Arrivals.Count; i++)
            {
                GuestArrival a = m_Arrivals[i];
                int slot = SlotFor(a.Sign);
                int price = m_Slots[slot].Judged;
                int spendPerPerson = 0;
                float multiplier = 0f;
                bool owes = false;
                if (lodgeDefs != null && price > 0 && a.Building != Entity.Null && a.Building != a.Sign &&
                    EntityManager.Exists(a.Building) && EntityManager.HasComponent<Game.Prefabs.PrefabRef>(a.Building) &&
                    lodgeDefs.TryGetValue(EntityManager.GetComponentData<Game.Prefabs.PrefabRef>(a.Building).m_Prefab, out LodgeDef lodge))
                {
                    multiplier = lodge.SpendMultiplier;
                    owes = lunchLater && SkiMoneyRules.LunchSpendOf(spendSetting, multiplier, price) > 0;
                    spendPerPerson = SkiMoneyRules.ArrivalSpendOf(spendSetting, multiplier, price, owes);
                }
                m_Requests.Add(new TicketRequest
                {
                    Slot = slot,
                    Household = a.Household,
                    People = a.People,
                    Tourist = (byte)(a.Tourist ? 1 : 0),
                    Outing = (byte)(a.Tourist && !a.OnLeisure ? 1 : 0),
                    LetIn = (byte)(a.Tourist && !a.OnLeisure && LetInAtDoor(a.Household, a.Sign) ? 1 : 0),
                    SpendPerPerson = spendPerPerson,
                    LunchLater = (byte)(owes ? 1 : 0),
                    SpendMultiplier = multiplier,
                    // With no LeisureDistrict in the city this is one bool read and false.
                    Covered = (byte)(districtInCity && DistrictCoverRule.Covered(true, a.OnLeisure, a.Citizen != Entity.Null,
                                                                                 m_District.CitizenOnDistrictVisit(a.Citizen)) ? 1 : 0),
                    Citizen = a.People == 1 ? a.Citizen : Entity.Null,
                    TramLodge = (byte)(a.Building != Entity.Null && m_LiftCharge != null && m_LiftCharge.TakesSightseers(a.Building) ? 1 : 0),
                });
            }
            BuildLunchRequests(spendSetting, lodgeDefs);   // Lunch notes, then owed lunches whose window closed
        }

        /// <summary>The slot of <paramref name="sign"/>, made on first use this tick with the area's gate inputs and prices.</summary>
        private int SlotFor(Entity sign)
        {
            if (m_SlotOf.TryGetValue(sign, out int slot))
                return slot;
            slot = m_Slots.Length;
            m_SlotOf[sign] = slot;
            // known = a score present AND not in the first-write hold.
            bool has = m_Attractiveness.TryGetAreaScore(sign, out SkiResortAttractivenessSystem.AreaScoreView view);
            bool known = has && !view.WriteHeld;
            AreaPrice ap = AreaPriceOf(sign);
            m_JobPrices[sign] = ap;
            m_Slots.Add(new TicketSlot
            {
                Sign = sign,
                // A gate that opened on the score waits for the worth of a day as well: nobody is priced without it
                RunStateKnown = (byte)(known && ap.WorthKnown ? 1 : 0),
                OpenRuns = known ? view.Result.SeasonRuns : 0,   // Closed for the season sells no ticket, lesson or pass
                // The area's ski school is installed and not Inactive (the attraction snapshot's slot.SchoolActive, echoed in
                // Result.SchoolActive). It is only meaningful once the score is known.
                SchoolActive = (byte)(known && view.Result.SchoolActive ? 1 : 0),
                DestShare = DestShareAt(sign, ap),
                DestFee = ap.DestFee,
                PriceTolerance = m_SkiDay != null ? m_SkiDay.PriceToleranceOf(sign) : 0,
                Worth = ap.Worth,
                Judged = ap.Judged,
                PassesLeft = PassesLeftAt(sign, ap),
                Ticket = ap.R.Ticket,
                LessonPrice = ap.LessonPrice,
                LessonDemand = ap.LessonDemand,
                SalePrice = ap.SalePrice,
                PassTicket = ap.SeasonTicket,
                ValueLeft = ap.ValueLeft,
                // a run of an earlier season says nothing about this one: no first-arrival sale until this season's first hourly run
                AppliedPos = AppliedSalePos(sign, ap.Season),
                OnDefault = ap.R.OnDefault,
                Locked = ap.R.Locked,
                PassEarly = ap.R.Plan.Early,
            });
            return slot;
        }

        /// <summary>The season key the ticket job rolls the destination pass with (TicketJob.SeasonKey).</summary>
        private int JobSeasonKeyNow() =>
            SkiMoneyRules.SeasonKeyOfDate(m_TimeSystem.year, m_TimeSystem.normalizedDate, SkiClimateCalendar.SeasonFirstMonth(m_ClimateSystem, m_PrefabSystem));

        /// <summary>The day key the ticket job rolls with (TicketJob.LessonDay: the lessons and the party price roll).</summary>
        private int JobDayKeyNow() => SkiDayRules.DayKey(m_TimeSystem.year, m_TimeSystem.normalizedDate, m_TimeSystem.daysPerYear);

        /// <summary>The area's ticket gate now: the hub's rule (SkiResortStatsSystem, the `live.TicketGate` line) at the area's own ticket
        /// price. known = a score present AND not in the first-write hold; the efficiency is the result's while a score is present (held
        /// or not), 1 without one. The gate watch and OutingWalksAway use it.</summary>
        private SkiMoneyRules.TicketGate AreaGateNow(Entity sign, int ticket, out float efficiency, out bool known, out int runs)
        {
            bool has = m_Attractiveness.TryGetAreaScore(sign, out SkiResortAttractivenessSystem.AreaScoreView view);
            known = has && !view.WriteHeld;
            efficiency = has ? (float)view.Result.Efficiency : 1f;
            runs = known ? view.Result.SeasonRuns : 0;   // The area-season state
            return SkiMoneyRules.TicketGateOf(ticket, efficiency, known, runs);
        }

        /// <summary>The gate decision for a sightseeing party BEFORE it is taken to ski at a lodge of <paramref name="sign"/>'s
        /// area: true = it walks away at the price (it rides no lift; vanilla's visit goes on, and the gate turns it away again when it walks
        /// in). The ticket job's inputs and rule (TicketJob: the gate open, the destination pass roll, PartyWalksAway on the area's ticket and
        /// price tolerance, the job's season and day keys), through SkiOutingRules.TurnedAwayByPrice. The party's money and size are the meeting
        /// snapshot's (SkiOutingSnapSystem), so the main thread waits for no job. Size 0 = not known, a budget of 1. The purse can fall before
        /// the gate reads it, so a party that stays is noted, and door and gate keep that answer for the day. Main thread.</summary>
        internal bool OutingWalksAway(Entity sign, Entity household, int partyMoney, int partySize)
        {
            if (sign == Entity.Null || household == Entity.Null || m_TimeSystem == null || m_Attractiveness == null || LetInAtDoor(household, sign))
                return false;
            AreaPrice ap = AreaPriceOf(sign);
            bool open = ap.WorthKnown && AreaGateNow(sign, ap.R.Ticket, out _, out _, out _) == SkiMoneyRules.TicketGate.Open;
            bool onDest = ap.DestFee > 0 && SkiPassRules.OnDestPass(household.Index, household.Version, JobSeasonKeyNow(), DestShareAt(sign, ap));
            int tolerance = m_SkiDay != null ? m_SkiDay.PriceToleranceOf(sign) : 0;
            double worth = m_SkiDay != null ? SkiBudgetRules.GuestWorth(ap.Worth, SkiBudgetRules.Tourist(partyMoney, partySize, m_SkiDay.BudgetRefs)) : ap.Worth;
            bool turned = SkiOutingRules.TurnedAwayByPrice(open, onDest, ap.R.Ticket, tolerance, worth, household.Index, household.Version, JobDayKeyNow());
            if (open && !onDest && !turned)
                m_LetInAtDoor[household] = sign;   // LetInAtDoor above moved the day on already
            return turned;
        }

        // The parties that a lodge door let in at the ticket price on day m_LetInKey, with the area. Memory only: after a load the gate judges again.
        private readonly Dictionary<Entity, Entity> m_LetInAtDoor = new Dictionary<Entity, Entity>();
        private int m_LetInKey = int.MinValue;

        /// <summary>True when a lodge door of <paramref name="sign"/>'s area let this party in today (OutingWalksAway).</summary>
        private bool LetInAtDoor(Entity household, Entity sign)
        {
            int day = JobDayKeyNow();
            if (day != m_LetInKey)
            {
                m_LetInAtDoor.Clear();
                m_LetInKey = day;
            }
            return m_LetInAtDoor.TryGetValue(household, out Entity at) && at == sign;
        }

        private void ScheduleJob()
        {
            int requests = m_Requests.Length, slots = m_Slots.Length;
            m_Results.ResizeUninitialized(requests);
            m_SlotGate.ResizeUninitialized(slots);
            m_EfficiencyLookup.Update(this);
            m_ResourcesLookup.Update(this);
            m_HouseholdCitizenLookup.Update(this);
            m_HouseholdLookup.Update(this);
            m_RenterLookup.Update(this);
            m_PlayerMoneyLookup.Update(this);
            m_PassLookup.Update(this);
            m_PassAreaLookup.Update(this);
            int targets = AsksArrivals() ? CopyArrivalTargets() : 0;
            m_PassWrites.Clear();   // the previous job's rows were applied (or dropped) in ApplyResults
            // The fee queue and its dependency, as ResidentAISystem.cs:265 / :277 / :285 (ServiceFeeSystem.cs:443-452).
            NativeQueue<ServiceFeeSystem.FeeEvent> feeQueue = m_ServiceFeeSystem.GetFeeQueue(out JobHandle feeDeps);
            int seasonKey = JobSeasonKeyNow();
            m_JobSeasonKey = seasonKey;   // The season the job's lessons count in (ApplyAbility)
            // A resident arrives at every new on-site spell and the lesson roll is per
            // household and day, so a second arrival the same day paid a second lesson. One lesson per resident per day: the takers of the day.
            int dayKey = JobDayKeyNow();
            if (dayKey != m_LessonTodayKey)
            {
                m_LessonToday.Clear();
                m_GateToday.Clear();
                m_LessonTodayKey = dayKey;
            }
            if (m_LessonToday.Count > 0)
            {
                for (int i = 0; i < m_Requests.Length; i++)
                {
                    TicketRequest q = m_Requests[i];
                    if (SkiMoneyRules.LessonAlreadyTaken(q.Tourist != 0, q.Citizen != Entity.Null && m_LessonToday.Contains(q.Citizen)))
                    {
                        q.LessonDone = 1;
                        m_Requests[i] = q;
                        m_LessonRepeatsSkipped++;
                    }
                }
            }
            var job = new TicketJob
            {
                Requests = m_Requests.AsArray(),
                Slots = m_Slots.AsArray(),
                Efficiencies = m_EfficiencyLookup,
                HouseholdResources = m_ResourcesLookup,
                HouseholdCitizens = m_HouseholdCitizenLookup,
                Households = m_HouseholdLookup,
                Renters = m_RenterLookup,
                Budget = m_SkiDay != null ? m_SkiDay.BudgetRefs : default,
                PlayerMoneys = m_PlayerMoneyLookup,
                Passes = m_PassLookup,
                PassAreas = m_PassAreaLookup,
                Exists = GetEntityStorageInfoLookup(),
                PassWrites = m_PassWrites,
                Transforms = GetComponentLookup<Game.Objects.Transform>(isReadOnly: true),
                AllTargets = m_AllTargets.AsArray(),
                AllTargetSigns = m_AllTargetSigns.AsArray(),
                AllSoldOut = m_ArrivalSoldOut.AsArray(),
                TargetCount = targets,
                SeasonKey = seasonKey,
                PassShare = PassShare,
                LessonShare = LessonShare,
                LessonDay = JobDayKeyNow(),
                FeeQueue = feeQueue,
                CityEntity = m_CitySystem.City,
                Results = m_Results.AsArray(),
                SlotGate = m_SlotGate.AsArray(),
            };
            JobHandle handle = job.Schedule(JobHandle.CombineDependencies(Dependency, feeDeps));
            m_ServiceFeeSystem.AddQueueWriter(handle);
            Dependency = handle;
            m_Handle = handle;
            m_JobInFlight = true;
            m_JobFrame = m_SimulationSystem.frameIndex;
        }

        /// <summary>With two or more areas: one of this tick's areas may sell a pass at an arrival, so the job needs every area's lodges.</summary>
        private bool AsksArrivals()
        {
            if (m_WatchGate.Count < 2 || PassShare <= 0)
                return false;
            for (int i = 0; i < m_Slots.Length; i++)
                if (m_Slots[i].SalePrice > 0 && m_Slots[i].AppliedPos >= 0.0 && m_Slots[i].PassesLeft > 0)
                    return true;
            return false;
        }

        /// <summary>Step 1: complete the job and book every request's result (ledger, the locals count). Then book the charged gate per slot
        /// (recorded, not logged) and the first paid ticket per ski area. <paramref name="quiet"/> (teardown) skips the lines that read ECS data.</summary>
        private void ApplyResults(bool quiet)
        {
            m_Handle.Complete();
            m_JobInFlight = false;
            SkiResortLedger ledger = m_Counter.Ledger;
            bool noCity = false;
            int passSold = 0;       // this batch
            long passIncome = 0;
            int lessons = 0;
            long lessonIncome = 0;
            Entity firstLessonSign = Entity.Null;
            int firstLessonPeople = 0, firstLessonCount = 0;
            List<int> destBatch = m_DestBatch;
            destBatch.Clear();
            for (int i = 0; i < m_Requests.Length; i++)
            {
                TicketRequest q = m_Requests[i];
                TicketResult r = m_Results[i];
                Entity sign = m_Slots[q.Slot].Sign;
                if (q.Lunch != 0)
                {
                    ApplyLunchResult(q, r, sign, quiet);   // A lunch, not an arrival (no ticket, guest or gate bookkeeping)
                    continue;
                }
                ledger.AddTickets(Ref(sign), r.Paid, r.Unpaid, r.Free, r.Income);
                ledger.AddLodgeSpend(Ref(sign), r.Spends, r.SpendIncome); // all-zero = no change
                if (!quiet)
                    OweLunch(q, r.Spends, sign, m_Slots[q.Slot].Judged);   // The guests who paid the arrival part owe the lunch
                if (r.PassSold > 0)
                    CountHeld(sign, r.PassSeason, r.PassSold);
                ledger.AddPasses(Ref(sign), r.PassSold, r.PassIncome, r.PassHolders, r.PassSold > 0 ? r.PassSeason : SkiResortLedger.NoSeason);   // all-zero = no change
                ledger.AddLessons(Ref(sign), r.Lessons, r.LessonIncome);   // all-zero = no change
                // Destination pass: the fee is pass income of the month and its payers are guests on a pass. No season-sale fields (no
                // NoSeason): the season's destination money = the season's pass income minus PassSeasonIncome.
                ledger.AddPasses(Ref(sign), 0, r.DestIncome, r.DestPaid);   // all-zero = no change
                CountPassVisits(sign, r.PassHolders, r.DestPaid);
                if (r.DestPaid > 0 || r.DestUnpaid > 0)
                    destBatch.Add(i);
                if (r.PriceTurned > 0)
                {
                    ledger.AddPriceTurned(Ref(sign), r.PriceTurned);
                    m_PriceTurnedTotal += r.PriceTurned;
                    m_PriceTurnedParties++;
                    if (!quiet && !m_PriceTurnedLogged)
                    {
                        m_PriceTurnedLogged = true;
                        int tol = m_Slots[q.Slot].PriceTolerance;
                        int areaTicket = m_Slots[q.Slot].Ticket;
                        Mod.Log.Info($"Tickets [turned away] first: ski area {SkiLog.Ent(sign)}: a tourist party of {q.People} walked away at the lift ticket {areaTicket} " +
                                     $"(party price factor {SkiDayRules.PartyPriceFactor(areaTicket, tol, m_Slots[q.Slot].Worth):0.00}, a day here is worth x{m_Slots[q.Slot].Worth:0.00}, both for a party with an average purse; " +
                                     "a stateless roll per party and day); no ticket, lesson or lodge spend");
                    }
                }
                if (!quiet && r.SightseeingFare > 0 && !m_SightseeingLogged)
                {
                    m_SightseeingLogged = true;
                    Mod.Log.Info($"Tickets [sightseeing] first: ski area {SkiLog.Ent(sign)}: no trail open, {r.Paid} of {q.People} guest(s) at a running tram's lodge " +
                                 $"(household {SkiLog.Ent(q.Household)}) paid the tram fare {r.SightseeingFare} (+{r.Income}; " +
                                 $"{SkiMoneyRules.SightseeingFarePercent} % of the ticket {m_Slots[q.Slot].Ticket}); no pass, lesson or lodge spend");
                }
                if (r.Lessons > 0 && firstLessonSign == Entity.Null)
                {
                    firstLessonSign = sign;
                    firstLessonPeople = q.People;
                    firstLessonCount = r.Lessons;
                }
                lessons += r.Lessons;
                lessonIncome += r.LessonIncome;
                // A resident who paid for a lesson keeps what it learned (a tourist's progress leaves town with the tourist)
                if (!quiet && r.Lessons > 0 && q.Tourist == 0 && q.Citizen != Entity.Null)
                {
                    m_LessonTakers.Add(q.Citizen);
                    m_LessonToday.Add(q.Citizen);   // One lesson per resident per day
                }
                if (!quiet)
                    NoteGate(q, r);   // the skier card (SkiLiftTicketSystem.Card.cs)
                if (!quiet && r.Lessons > 0)   // The day ledger's lessons per area (and the resident taker's area of the day)
                    SkiResortDaySystem.Current?.NoteLessons(sign, r.Lessons, q.Tourist == 0 ? q.Citizen : Entity.Null);
                passSold += r.PassSold;
                passIncome += r.PassIncome;
                if (r.Covered > 0)
                {
                    m_District.AddCovered(r.Covered);
                    if (!quiet && !m_CoveredLogged)
                    {
                        m_CoveredLogged = true;
                        Mod.Log.Info($"Tickets [park district] first: ski area {SkiLog.Ent(sign)}: a party of {q.People} already paid the park district's " +
                                     "entry fee (the game booked it as a Leisure fee): no lift ticket, pass, lesson or lodge spend from us, so nobody pays twice");
                    }
                }
                m_PassHolderGuests += r.PassHolders;
                if (q.Tourist == 0)
                    m_Counter.AddLocalsPaid(sign, r.Paid);
                m_GuestsTotal += Math.Max(0, q.People);
                m_IncomeTotal += r.Income;
                m_FeeBookedTotal += r.Booked;
                m_SpendsTotal += r.Spends;
                m_SpendIncomeTotal += r.SpendIncome;
                noCity |= r.NoCity != 0;
                if (!quiet && r.Paid > 0 && m_FirstPaid.Add(sign))
                    FirstTicketLine(sign, q.People, r.Paid, r.Income, r.Spends, r.SpendIncome);
            }
            m_RequestsTotal += m_Requests.Length;
            if (m_Requests.Length > m_LargestBatch)
                m_LargestBatch = m_Requests.Length;
            ApplyPassWrites(quiet, passSold, passIncome);   // the structural part, main thread
            ApplyDest(quiet, destBatch);
            ApplyLessons(quiet, lessons, lessonIncome, firstLessonSign, firstLessonPeople, firstLessonCount);
            ApplyAbility(quiet);
            uint frame = m_SimulationSystem.frameIndex;
            m_LastLagTicks = (int)((frame - m_JobPendingFrame) / 16u);
            if (m_LastLagTicks > m_MaxLagTicks)
                m_MaxLagTicks = m_LastLagTicks;
            if (!quiet)
            {
                for (int s = 0; s < m_Slots.Length; s++)
                    RecordChargedGate(m_Slots[s], (SkiMoneyRules.TicketGate)m_SlotGate[s]);
                if (noCity && !m_NoCityWarned)
                {
                    m_NoCityWarned = true;
                    Mod.Log.Warn("Tickets: City entity has no PlayerMoney — guests are admitted free and no household is " +
                                 "charged (warned once per load)");
                }
            }
            m_Requests.Clear();
            m_Slots.Clear();
        }

        // People through the gate on a pass since the load, by area: season pass holders, and tourists on a destination pass. The ledger's
        // month adds the two up.
        private readonly Dictionary<Entity, (int Holders, int Destination)> m_PassVisits = new Dictionary<Entity, (int, int)>();

        private void CountPassVisits(Entity sign, int holders, int destination)
        {
            if (holders == 0 && destination == 0)
                return;
            m_PassVisits.TryGetValue(sign, out (int Holders, int Destination) v);
            m_PassVisits[sign] = (v.Holders + holders, v.Destination + destination);
        }

        internal (int Holders, int Destination) PassVisitsOf(Entity sign) => m_PassVisits.TryGetValue(sign, out (int, int) v) ? v : (0, 0);

        /// <summary>Step 1, main thread: the job's PassWrite rows become SkiSeasonPass components (added, or overwritten when the
        /// household holds one of an older season). The system counts the batch's totals and writes `Passes [first]` / `Passes [sold]`.
        /// <paramref name="quiet"/> (teardown) only counts. A household that no longer exists is skipped.</summary>
        private void ApplyPassWrites(bool quiet, int sold, long income)
        {
            int declined = 0, cannotPay = 0;
            Entity firstBuyer = Entity.Null;
            int firstPrice = 0, season = m_PassSeasonKey;
            Entity firstSign = Entity.Null;
            byte firstPool = 0;
            for (int i = 0; i < m_PassWrites.Length; i++)
            {
                PassWrite w = m_PassWrites[i];
                if (w.Flags == 0)
                {
                    if (firstBuyer == Entity.Null)
                    {
                        firstBuyer = w.Household;
                        firstPrice = w.PricePaid;
                        firstSign = w.Sign;
                        firstPool = w.Pool;
                    }
                }
                else if (w.CannotPay != 0)
                    cannotPay++;
                else
                    declined++;
                season = w.SeasonKey;
                if (quiet || !EntityManager.Exists(w.Household))
                    continue;
                WriteStanding(w);
                if (w.Flags == 0)
                    LockSold(w.Sign);
            }
            m_PassWrites.Clear();
            m_PassesSold += sold;
            m_PassIncomeTotal += income;
            m_PassesDeclined += declined;
            m_PassesCannotPay += cannotPay;
            m_PassSeasonKey = season;
            if (quiet || (sold == 0 && declined == 0 && cannotPay == 0))
                return;
            if (sold > 0 && !m_PassFirstLogged)
            {
                m_PassFirstLogged = true;
                Entity city = m_CitySystem.City;
                string balance = city != Entity.Null && EntityManager.HasComponent<PlayerMoney>(city)
                    ? EntityManager.GetComponentData<PlayerMoney>(city).money.ToString()
                    : "n/a";
                AreaPrice ap = AreaPriceOf(firstSign);
                bool everywhere = (firstPool & SkiPassPlanRules.AreaFlagPool) != 0;
                Mod.Log.Info($"Passes [first] resident household {SkiLog.Ent(firstBuyer)} bought the season-{season} pass of ski area {SkiLog.Ent(firstSign)} for {firstPrice} " +
                             $"(demand x{ap.Demand:0.###} at the lift ticket {ap.R.Ticket}, value left {ap.ValueLeft:P0}; share {PassShare} %): it pays 0 at the gate " +
                             (everywhere ? "at every area on the default plan with an early price up to 25 % above that" : "at that area") + " until the season ends and skis " +
                             $"with the full price factor there; booked as a public transportation fee (balance {balance})");
            }
            string body = $"{sold} pass(es) sold +{income} (first-arrival sales at each area's own price), {declined} household(s) rolled out, " +
                          $"{cannotPay} could not afford the pass; season {season}";
            m_PassLog.Offer(body, false, sold, income, declined + cannotPay);
        }

        /// <summary>Step 1, main thread: counts the batch's lessons and writes `Lessons [first]` (once per load) and
        /// `Lessons [sold]` (folded like `Passes [sold]`). <paramref name="quiet"/> (teardown) only counts.</summary>
        private void ApplyLessons(bool quiet, int lessons, long income, Entity firstSign, int firstPeople, int firstCount)
        {
            if (lessons <= 0 && income <= 0)
                return;
            m_LessonsTotal += lessons;
            m_LessonIncomeTotal += income;
            if (quiet)
                return;
            AreaPrice lap = AreaPriceOf(firstSign);
            int unit = lap.LessonPrice;
            if (!m_LessonFirstLogged && firstSign != Entity.Null)
            {
                m_LessonFirstLogged = true;
                Mod.Log.Info($"Lessons [first] ski area {SkiLog.Ent(firstSign)}: a party of {firstPeople} took {firstCount} lesson(s) at the ski school " +
                             $"for {unit} each ({(lap.LessonOwn ? "the area's own price" : $"{LessonMultiplier:0.0#} × the area's lift ticket")}, ticket {lap.R.Ticket}; share {LessonShare} %), taken after the ticket or pass " +
                             "and booked as a public transportation fee each");
            }
            // The stream only with diagnostics on: Guests [month] carries the totals.
            if (SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn)
                m_LessonLog.Offer($"{lessons} lesson(s) +{income} (default {LessonMultiplier:0.0#} × the area's lift ticket; first area {unit} each; share {LessonShare} %; {m_LessonRepeatsSkipped} repeat resident arrival(s) kept from a second lesson today since the load)",
                                  false, lessons, income);
        }

        private readonly List<int> m_DestBatch = new List<int>(8);

        /// <summary>Step 1, main thread: the batch's destination-pass totals, `Passes [destination] first` once per load, then folded lines.</summary>
        private void ApplyDest(bool quiet, List<int> batch)
        {
            if (batch.Count == 0)
                return;
            int paid = 0, unpaid = 0;
            long income = 0;
            int fee = 0, destTicket = 0;
            Entity firstSign = Entity.Null;
            double share = 0.0;
            for (int k = 0; k < batch.Count; k++)
            {
                int i = batch[k];
                TicketResult r = m_Results[i];
                TicketSlot slot = m_Slots[m_Requests[i].Slot];
                paid += r.DestPaid;
                income += r.DestIncome;
                unpaid += r.DestUnpaid;
                if (firstSign == Entity.Null)
                {
                    firstSign = slot.Sign;
                    fee = slot.DestFee;
                    share = slot.DestShare;
                    destTicket = slot.Ticket;
                }
            }
            m_DestGuests += paid;
            m_DestIncomeTotal += income;
            m_DestUnpaid += unpaid;
            if (quiet)
                return;
            string shareText = share.ToString("P0", CultureInfo.InvariantCulture);
            if (!m_DestFirstLogged && paid > 0)
            {
                m_DestFirstLogged = true;
                Mod.Log.Info($"Passes [destination] first: ski area {SkiLog.Ent(firstSign)}: {paid} tourist(s) on a destination pass paid the fee {fee} instead of the " +
                             $"lift ticket {destTicket} (a quarter of the area's early pass price, at most {SkiPassRules.DestFeeMaxPct} % of the ticket; {shareText} of the tourist parties " +
                             "are on a pass this season, a stateless roll per party); booked as pass income, a public transportation fee each");
            }
            // The stream only with diagnostics on: Guests [month] carries the totals.
            if (SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn)
                m_DestLog.Offer($"{paid} tourist(s) on a destination pass paid +{income} (fee {fee}, lift ticket {destTicket}, share {shareText}), " +
                                $"{unpaid} could not pay", false, paid, income, unpaid);
        }

        /// <summary>The share of tourist parties on a destination pass at this sign (SkiPassRules.DestShare, the area's tolerance from the
        /// ski-day system prices the fee). 0 with passes off or tickets off.</summary>
        private double DestShareAt(Entity sign, in AreaPrice ap)
        {
            int fee = ap.DestFee;
            if (fee <= 0 || PassShare <= 0)
                return 0.0;
            int tolerance = m_SkiDay != null ? m_SkiDay.PriceToleranceOf(sign) : 0;
            return SkiPassRules.DestShare(PassShare, ap.R.Plan.Early, ap.PassTicket, SkiDayRules.PriceFactor(fee, tolerance, ap.Worth));
        }

        /// <summary>One standing as components on the main thread: SkiSeasonPass and SkiSeasonPassArea, added in one archetype move
        /// when the household has neither (a 1.0.3 household may hold SkiSeasonPass alone: the area is added on its own).</summary>
        private void WriteStanding(in PassWrite w)
        {
            bool hasPass = EntityManager.HasComponent<SkiSeasonPass>(w.Household);
            bool hasArea = EntityManager.HasComponent<SkiSeasonPassArea>(w.Household);
            if (!hasPass && !hasArea)
                EntityManager.AddComponent(w.Household, new ComponentTypeSet(ComponentType.ReadWrite<SkiSeasonPass>(), ComponentType.ReadWrite<SkiSeasonPassArea>()));
            else if (!hasPass)
                EntityManager.AddComponent<SkiSeasonPass>(w.Household);
            else if (!hasArea)
                EntityManager.AddComponent<SkiSeasonPassArea>(w.Household);
            EntityManager.SetComponentData(w.Household, new SkiSeasonPass(w.SeasonKey, w.PricePaid, w.Flags));
            EntityManager.SetComponentData(w.Household, new SkiSeasonPassArea(w.Sign, w.Pool));
        }



        /// <summary>The gate the job charged under (silent). A charged gate that differs from the watch's gate for that sign is counted
        /// (DUMP). The job reads the sign's Efficiency buffer live. The watch reads the last recompute's efficiency. So a short disagreement around
        /// an efficiency change is expected. A result for a sign the primed watch no longer sees (it left between the schedule and the
        /// booking) is neither recorded nor counted. So it does not re-add the sign.</summary>
        private void RecordChargedGate(TicketSlot slot, SkiMoneyRules.TicketGate gate)
        {
            if (m_WatchPrimed && !m_WatchSeen.Contains(slot.Sign))
                return;
            m_LastGate[slot.Sign] = gate;
            if (m_WatchGate.TryGetValue(slot.Sign, out SkiMoneyRules.TicketGate watched) && watched != gate)
                m_GateMismatches++;
        }

        /// <summary>When the attraction Generation, the lift charge Revision or the price moved since the last evaluation: the gate of every
        /// live sign with the hub's inputs. One line per sign whose gate changed (a new sign's first gate too). Signs that left are
        /// dropped without a line. Main thread, plain reads of the two snapshots.</summary>
        private void WatchGates()
        {
            int generation = m_Attractiveness.Generation;
            int revision = m_LiftCharge.Revision;
            int priceRevision = PriceRevision;
            if (m_WatchPrimed && generation == m_WatchGeneration && revision == m_WatchChargeRevision && priceRevision == m_WatchPrice)
                return;
            m_WatchPrimed = true;
            m_WatchGeneration = generation;
            m_WatchChargeRevision = revision;
            m_WatchPrice = priceRevision;

            m_Attractiveness.CopySigns(m_WatchSigns);
            m_WatchSeen.Clear();
            for (int i = 0; i < m_WatchSigns.Count; i++)
            {
                Entity sign = m_WatchSigns[i];
                m_WatchSeen.Add(sign);
                // known = a score present AND not in the first-write hold. The efficiency is the result's while a score is present (held or not),
                // 1 without one.
                SkiMoneyRules.TicketGate gate = AreaGateNow(sign, AreaPriceOf(sign).R.Ticket, out float efficiency, out bool known, out int runs);
                // The lift-charge operating count is printed in the line's body only (not a gate input).
                int operating = m_LiftCharge.TryGetResort(sign, out SkiLiftChargeSystem.ResortLiftCharge rc) ? rc.Operating : 0;
                if (m_WatchGate.TryGetValue(sign, out SkiMoneyRules.TicketGate old) && old == gate)
                    continue;   // a new sign falls through: its first line
                m_WatchGate[sign] = gate;
                GateLine(sign, gate, efficiency, known, runs, operating);
            }
            // The charged gates of signs that left go too (no allocation: m_WatchDrop is reused, the DUMP lists live signs only). No Count
            // precondition (unlike the m_WatchGate prune below). A sign that left in the same evaluation a new, not yet charged sign appeared
            // would keep m_LastGate.Count <= m_WatchSeen.Count and stay listed. The walk is over a handful of signs, only on the ticks the
            // watch re-evaluates.
            if (m_LastGate.Count > 0)
            {
                m_WatchDrop.Clear();
                foreach (var pair in m_LastGate)
                {
                    if (!m_WatchSeen.Contains(pair.Key))
                        m_WatchDrop.Add(pair.Key);
                }
                for (int i = 0; i < m_WatchDrop.Count; i++)
                    m_LastGate.Remove(m_WatchDrop[i]);
                m_WatchDrop.Clear();
            }
            if (m_WatchGate.Count > m_WatchSeen.Count)
            {
                m_WatchDrop.Clear();
                foreach (var pair in m_WatchGate)
                {
                    if (!m_WatchSeen.Contains(pair.Key))
                        m_WatchDrop.Add(pair.Key);
                }
                for (int i = 0; i < m_WatchDrop.Count; i++)
                    m_WatchGate.Remove(m_WatchDrop[i]);
                m_WatchDrop.Clear();
            }
        }

        private void GateLine(Entity sign, SkiMoneyRules.TicketGate gate, float efficiency, bool runStateKnown, int openRuns,
                              int operatingLifts)
        {
            string state;
            switch (gate)
            {
                case SkiMoneyRules.TicketGate.Open: state = "open"; break;
                case SkiMoneyRules.TicketGate.Off: state = "closed — tickets off"; break;
                case SkiMoneyRules.TicketGate.NoEfficiency: state = "closed — Welcome Sign efficiency 0 %"; break;
                // The gate does not open on a running lift.
                case SkiMoneyRules.TicketGate.NothingOpen: state = "closed — no counted run (a running lift alone does not open it)"; break;
                default: state = "closed — run state not known yet (no score yet, or the first score after the load is held)"; break;
            }
            string eff = float.IsNaN(efficiency) ? "n/a" : efficiency.ToString("P0", CultureInfo.InvariantCulture);
            string runs = runStateKnown ? openRuns.ToString() : "?";
            string body = $"ski area {SkiLog.Ent(sign)}: {state} (efficiency {eff}, open runs {runs}, operating lifts {operatingLifts})";
            m_GateLog.Offer(body);
        }

        /// <summary>The first paid ticket per ski area per load (names the batch's lodge spend when there was one).</summary>
        private void FirstTicketLine(Entity sign, int people, int paid, int income, int spends, int spendIncome)
        {
            Entity city = m_CitySystem.City;
            string balance = city != Entity.Null && EntityManager.HasComponent<PlayerMoney>(city)
                ? EntityManager.GetComponentData<PlayerMoney>(city).money.ToString()
                : "n/a";
            string spend = spends > 0 ? $", lodge spend {spends} +{spendIncome}" : "";
            Mod.Log.Info($"Tickets [first] ski area {SkiLog.Ent(sign)}: {people} guest(s), {paid} paid +{income}{spend} (balance {balance})");
        }

        /// <summary>Once the last `Tickets [cost]` line was written, the first tick at or after 12:00 of a new game day (SkiDayRules.DayKey)
        /// starts a new measurement. Returns true on the arming tick, which RecordCost leaves out.</summary>
        private bool RearmCostAtMidday()
        {
            // The midday re-arm is measurement scaffolding behind Options > Diagnostics (off by default). The once-per-load measurement stays.
            if (!SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn)
                return false;
            if (!m_CostLogged || !(m_TimeSystem.normalizedTime >= 0.5f))
                return false;
            int day = SkiDayRules.DayKey(m_TimeSystem.year, m_TimeSystem.normalizedDate, m_TimeSystem.daysPerYear);
            if (day == m_CostArmDay)
                return false;
            m_CostArmDay = day;
            m_CostTicks = m_CostLargestBatch = 0;
            m_CostSumMs = m_CostMaxMs = 0.0;
            m_CostLogged = false;
            m_CostByRearm = true; // this measurement may end partial at the day change (CostDayEnd)
            return true;
        }

        /// <summary>A midday measurement still open when the game day changes is written partial. So the noon line is never silent: it carries
        /// the ticks it has ("the game day ended before 64"), or "skipped: no tick with arrivals since noon". m_CostArmDay stays the re-arm
        /// day, so the next noon re-arms. The load's measurement (m_CostByRearm false) keeps the plain rule.</summary>
        private void CostDayEnd()
        {
            if (m_CostLogged || !m_CostByRearm)
                return;   // cost: the DayKey below only while a midday measurement is armed and unlogged
            int day = SkiDayRules.DayKey(m_TimeSystem.year, m_TimeSystem.normalizedDate, m_TimeSystem.daysPerYear);
            if (!SkiDayRules.CostDayEnded(m_CostLogged, m_CostByRearm, m_CostArmDay, day))
                return;
            m_CostLogged = true;
            m_CostMeasurements++;
            if (m_CostTicks > 0)
                Mod.Log.Info($"Tickets [cost] main thread per tick with arrivals: mean {m_CostSumMs / m_CostTicks:F3} ms, max " +
                             $"{m_CostMaxMs:F3} ms over {m_CostTicks} ticks (the game day ended before {Tuning.CostTicks}); " +
                             $"largest batch {m_CostLargestBatch} request(s)" +
                             SkiGuestCounterSystem.CostSuffix(m_CostMeasurements, m_TimeSystem));
            else
                Mod.Log.Info("Tickets [cost] skipped: no tick with arrivals since noon" +
                             SkiGuestCounterSystem.CostSuffix(m_CostMeasurements, m_TimeSystem));
        }

        private void RecordCost(double ms, int batch)
        {
            m_BusyTicks++;
            if (m_CostLogged)
                return;
            if (m_CostSkipNext)
            {
                m_CostSkipNext = false; // a busy arming tick is not measured
                return;
            }
            m_CostTicks++;
            m_CostSumMs += ms;
            if (ms > m_CostMaxMs)
                m_CostMaxMs = ms;
            if (batch > m_CostLargestBatch)
                m_CostLargestBatch = batch;
            if (m_CostTicks < Tuning.CostTicks)
                return;
            m_CostLogged = true;
            m_CostMeasurements++;
            if (m_TimeSystem.normalizedTime >= 0.5f) // a line written at or after 12:00 is today's (as SkiDaySystem)
                m_CostArmDay = SkiDayRules.DayKey(m_TimeSystem.year, m_TimeSystem.normalizedDate, m_TimeSystem.daysPerYear);
            Mod.Log.Info($"Tickets [cost] main thread per tick with arrivals: mean {m_CostSumMs / m_CostTicks:F3} ms, max " +
                         $"{m_CostMaxMs:F3} ms over {m_CostTicks} ticks; largest batch {m_CostLargestBatch} request(s)" +
                         SkiGuestCounterSystem.CostSuffix(m_CostMeasurements, m_TimeSystem));
        }

        internal void AppendDump(StringBuilder sb)
        {
            try
            {
                sb.Append("  Tickets: armed ").Append(m_Armed).Append(", disabled ").Append(m_Disabled)
                  .Append(", default ticket ").Append(PriceText).Append(", job in flight ").Append(m_JobInFlight)
                  .Append(", busy ticks ").Append(m_BusyTicks).Append(", requests ").Append(m_RequestsTotal)
                  .Append(" (largest batch ").Append(m_LargestBatch).Append("), guests ").Append(m_GuestsTotal)
                  .Append(", income +").Append(m_IncomeTotal)
                  .Append(" (booked as public transportation fees +").Append(m_FeeBookedTotal)
                  .Append(')')
                  .Append(", lodge spend ").Append(LodgeSpend).Append(" per guest (× tier): ").Append(m_SpendsTotal)
                  .Append(" spent +").Append(m_SpendIncomeTotal).Append(LunchDumpText())
                  // Passes: sold / income as booked, holder guests, households decided not to buy.
                  .Append(", season passes share ").Append(PassShare).Append(" %, default early ").Append(PassSettingText(PassPriceSetting)).Append(": ")
                  .Append(m_PassesSold).Append(" sold +").Append(m_PassIncomeTotal).Append(", ").Append(m_PassHolderGuests)
                  .Append(" pass-holder guest(s), ").Append(m_PassesDeclined).Append(" rolled out, ").Append(m_PassesCannotPay)
                  .Append(" could not afford it, destination pass ").Append(m_DestGuests).Append(" paid +").Append(m_DestIncomeTotal)
                  .Append(" (").Append(m_DestUnpaid).Append(" could not pay)")
                  .Append(", turned away by price ").Append(m_PriceTurnedTotal).Append(" in ").Append(m_PriceTurnedParties).Append(" party(ies)")
                  .Append(" (last season key ").Append(m_PassSeasonKey == int.MinValue ? "n/a" : m_PassSeasonKey.ToString()).Append(')')
                  // The pre-season sale (included in the pass totals above), then lessons, as booked.
                  .Append(", pre-season sale: ").Append(m_SalesRun).Append(" run(s), pool ").Append(m_SalePoolTotal).Append(", bought ")
                  .Append(m_SaleBoughtTotal).Append(" +").Append(m_SaleIncomeTotal).Append(", could not pay ").Append(m_SaleCannotPayTotal)
                  .Append(", last cost ").Append(m_SaleLastScheduleMs.ToString("F2", CultureInfo.InvariantCulture)).Append(" ms schedule / ")
                  .Append(m_SaleLastApplyMs.ToString("F2", CultureInfo.InvariantCulture)).Append(" ms apply / ")
                  .Append(m_SaleLastWaitMs.ToString("F2", CultureInfo.InvariantCulture)).Append(" ms wait")
                  .Append(", lessons share ").Append(LessonShare).Append(" % × ").Append(LessonMultiplier.ToString("0.0#", CultureInfo.InvariantCulture))
                  .Append(" tickets: ").Append(m_LessonsTotal).Append(" taken +").Append(m_LessonIncomeTotal).Append(AbilitySummary())
                  .Append(", lag arrival → booked ").Append(m_LastLagTicks).Append(" tick(s) (max ").Append(m_MaxLagTicks)
                  .Append(") of 16 frames; gates (charged):");
                if (m_LastGate.Count == 0)
                    sb.Append(" none yet;");
                foreach (var pair in m_LastGate)
                    sb.Append(' ').Append(SkiLog.Ent(pair.Key)).Append(' ').Append(pair.Value).Append(';');
                // The watch's gates and the disagreements.
                sb.Append(" watch:");
                if (m_WatchGate.Count == 0)
                    sb.Append(" none yet;");
                foreach (var pair in m_WatchGate)
                    sb.Append(' ').Append(SkiLog.Ent(pair.Key)).Append(' ').Append(pair.Value).Append(';');
                sb.Append(" charged gate differed from the watch ").Append(m_GateMismatches).Append(" time(s); area prices (revision ").Append(PriceRevision).Append("):");
                if (m_AreaPrices.Count == 0)
                    sb.Append(" none yet;");
                foreach (var pair in m_AreaPrices)
                {
                    AreaPrice ap = pair.Value;
                    sb.Append(' ').Append(SkiLog.Ent(pair.Key)).Append(" ticket ").Append(ap.R.Ticket).Append(ap.R.OwnTicket != 0 ? " own" : " default")
                      .Append(", lesson ").Append(ap.LessonPrice).Append(ap.LessonOwn ? " own" : " default").Append(" demand x").Append(ap.LessonDemand.ToString("0.###", CultureInfo.InvariantCulture))
                      .Append(", pass ").Append(PlanText(ap.R.Plan)).Append(ap.R.OnDefault != 0 ? " (default" : " (own").Append(ap.R.Locked != 0 ? ", locked)" : ")")
                      .Append(", now ").Append(ap.SalePrice).Append(" ").Append(ap.Phase).Append(", demand x").Append(ap.Demand.ToString("0.###", CultureInfo.InvariantCulture))
                      .Append(", value left ").Append(ap.ValueLeft.ToString("P0", CultureInfo.InvariantCulture)).Append(';');
                }
                sb.Append('\n');
            }
            catch (Exception e)
            {
                sb.Append("  Tickets: dump failed (").Append(e.GetType().Name).Append(": ").Append(e.Message).Append(")\n");
            }
        }

        private static EntityRef Ref(Entity e) => new EntityRef(e.Index, e.Version);


        /// <summary>Per slot: the sign's efficiency (inline BuildingUtils.cs:121-133) and the gate. Per request: a closed gate (or a City
        /// without PlayerMoney) books the guests free. An open one takes TicketsPaid × price from the household (never below 0). It books one
        /// FeeEvent per paid item. The budget credits the city, never this code. A
        /// pass holder pays no ticket. The lessons (LessonsAndSpend) and then the lodge spend come out of what the household has left.</summary>
        [BurstCompile]
        private struct TicketJob : IJob
        {
            [ReadOnly] public NativeArray<TicketRequest> Requests;
            [ReadOnly] public NativeArray<TicketSlot> Slots;
            [ReadOnly] public BufferLookup<Efficiency> Efficiencies;
            public BufferLookup<GameResources> HouseholdResources;
            // The guest's budget (SkiBudgetRules): only for a resident household asked to buy a pass and a game-sent tourist party at the gate
            [ReadOnly] public BufferLookup<HouseholdCitizen> HouseholdCitizens;
            [ReadOnly] public ComponentLookup<Household> Households;
            [ReadOnly] public ComponentLookup<PropertyRenter> Renters;
            public SkiBudgetRules.Refs Budget;
            [ReadOnly] public ComponentLookup<PlayerMoney> PlayerMoneys;   // HasComponent(CityEntity) only
            [ReadOnly] public ComponentLookup<SkiSeasonPass> Passes;   // the household's standing (read only)
            [ReadOnly] public ComponentLookup<SkiSeasonPassArea> PassAreas;   // The standing's area (absent = good at every area)
            [ReadOnly] public EntityStorageInfoLookup Exists;                 // that area can be gone
            public NativeList<PassWrite> PassWrites;                   // appended here, applied on the main thread
            [ReadOnly] public ComponentLookup<Game.Objects.Transform> Transforms;   // the household's home
            [ReadOnly] public NativeArray<float2> AllTargets;          // every area's target lodges of the hour (CopyAllTargets) ...
            [ReadOnly] public NativeArray<Entity> AllTargetSigns;      // ... their sign ...
            [ReadOnly] public NativeArray<byte> AllSoldOut;            // ... and 1 = that area has no pass left now (CopyArrivalTargets)
            public int TargetCount;                                    // 0 = one area, or no sale at the arrivals of this batch
            public int SeasonKey;                                      // SkiMoneyRules.SeasonKeyOfDate at the schedule
            public int PassShare;                                      // clamped setting (0 = no sales)
            public int LessonShare;                                    // clamped setting (0 = no lessons)
            public int LessonDay;                                      // SkiDayRules.DayKey at the schedule (the roll's day)
            public NativeQueue<ServiceFeeSystem.FeeEvent> FeeQueue;   // always valid (ScheduleJob)
            public Entity CityEntity;   // not "City": the lock tool would read the name as Game.City.City
            // The ticket, lesson price, pass price, pass demand and sale window are per slot (TicketSlot, the area's own prices).
            public NativeArray<TicketResult> Results;              // Requests.Length
            public NativeArray<byte> SlotGate;                     // Slots.Length

            public void Execute()
            {
                for (int s = 0; s < Slots.Length; s++)
                {
                    TicketSlot slot = Slots[s];
                    float efficiency = EfficiencyOf(slot.Sign);
                    // RunStateKnown already excludes the load hold.
                    SlotGate[s] = (byte)SkiMoneyRules.TicketGateOf(slot.Ticket, efficiency, slot.RunStateKnown != 0, slot.OpenRuns);
                }
                bool cityOk = CityEntity != Entity.Null && PlayerMoneys.HasComponent(CityEntity);
                // Households decided earlier in THIS batch, with the deciding area. So a second arrival record of the same household
                // in one drain does not wait for the components to exist, and a pass bought at one area is judged at the next one.
                var decided = new NativeHashMap<Entity, Decided>(8, Allocator.Temp);
                var soldHere = new NativeArray<int>(math.max(Slots.Length, 1), Allocator.Temp);   // passes sold in this batch, per slot (the pass limit)
                for (int i = 0; i < Requests.Length; i++)
                {
                    TicketRequest q = Requests[i];
                    TicketSlot qs = Slots[q.Slot];
                    int price = qs.Ticket;   // The area's own day ticket
                    // Sale window, per area: the first-arrival sale sells at the area's price now, not at all outside its run.
                    int passPrice = qs.SalePrice;
                    var r = new TicketResult { NoCity = (byte)(cityOk ? 0 : 1) };
                    int people = math.max(0, q.People);
                    if (q.Lunch != 0)
                    {
                        // A lunch (on the hill, or at the arrival lodge when the window closed). Only the spend, from what the household
                        // has now, while the area's gate is open; never below 0, booked like the ticket. No ticket, pass, lesson or count.
                        if (cityOk && SlotGate[q.Slot] == (byte)SkiMoneyRules.TicketGate.Open && q.SpendPerPerson > 0 &&
                            HouseholdResources.HasBuffer(q.Household))
                        {
                            DynamicBuffer<GameResources> lunchBuffer = HouseholdResources[q.Household];
                            int spends = SkiMoneyRules.SpendPaid(people, q.SpendPerPerson, EconomyUtils.GetResources(Resource.Money, lunchBuffer));
                            if (spends > 0)
                            {
                                r.Spends = spends;
                                r.SpendIncome = spends * q.SpendPerPerson;   // ≤ money: no overflow, never below 0
                                EconomyUtils.AddResources(Resource.Money, -r.SpendIncome, lunchBuffer);
                                Book(ref r, q.SpendPerPerson, spends);
                            }
                        }
                        Results[i] = r;
                        continue;
                    }
                    if (q.Covered != 0)
                    {
                        // The game's park district booked its entry fee for this guest. Nothing from us: not in the ledger (no ticket,
                        // pass, lesson or spend), only counted in Covered.
                        r.Covered = people;
                        Results[i] = r;
                        continue;
                    }
                    if (SlotGate[q.Slot] != (byte)SkiMoneyRules.TicketGate.Open || !cityOk)
                    {
                        // No ski ticket. A guest at a running tram's lodge while no trail is open (the summer) buys a sightseeing ride
                        // (SkiMoneyRules.SightseeingFare), from what the household has; no pass, lesson or lodge spend. Booked as a ticket.
                        int fare = cityOk ? SkiMoneyRules.SightseeingFare((SkiMoneyRules.TicketGate)SlotGate[q.Slot], q.TramLodge != 0, price) : 0;
                        int rides = 0;
                        if (fare > 0 && HouseholdResources.HasBuffer(q.Household))
                        {
                            DynamicBuffer<GameResources> fareBuffer = HouseholdResources[q.Household];
                            rides = SkiMoneyRules.TicketsPaid(people, fare, EconomyUtils.GetResources(Resource.Money, fareBuffer));
                            if (rides > 0)
                            {
                                r.Income = rides * fare;   // rides <= money / fare: no overflow, never below 0
                                EconomyUtils.AddResources(Resource.Money, -r.Income, fareBuffer);
                                Book(ref r, fare, rides);
                                r.SightseeingFare = fare;
                            }
                        }
                        r.Paid = rides;
                        r.Free = people - rides;
                        Results[i] = r;
                        continue;
                    }
                    int paid = 0;
                    bool holder = false;
                    if (HouseholdResources.HasBuffer(q.Household))
                    {
                        DynamicBuffer<GameResources> buffer = HouseholdResources[q.Household];
                        int money = EconomyUtils.GetResources(Resource.Money, buffer);
                        // A resident household's standing this season. No standing → decided now (once).
                        if (q.Tourist == 0)
                        {
                            SkiMoneyRules.PassStanding standing;
                            bool validHere = true;   // The pass is good at this area (SkiPassPlanRules.PassValidAt)
                            bool cheaper = false;    // CheaperHere: than the pass it said no to
                            byte flags = 0;
                            if (decided.TryGetValue(q.Household, out Decided seen))
                            {
                                standing = seen.Kind == 1 ? SkiMoneyRules.PassStanding.Holder : SkiMoneyRules.PassStanding.Declined;
                                validHere = SkiPassPlanRules.PassValidAt(true, seen.Pool, seen.Sign == qs.Sign, false, qs.OnDefault != 0, qs.Locked != 0, seen.Price, qs.PassEarly);
                                cheaper = SkiPassPlanRules.CheaperHere(seen.Pool, seen.Sign == qs.Sign, seen.Price, passPrice);
                                flags = seen.Flags;
                            }
                            else if (Passes.TryGetComponent(q.Household, out SkiSeasonPass have))
                            {
                                standing = SkiMoneyRules.PassStandingOf(true, have.m_SeasonKey, have.m_Flags, SeasonKey);
                                flags = have.m_Flags;
                                bool hasArea = PassAreas.TryGetComponent(q.Household, out SkiSeasonPassArea area);
                                bool same = hasArea && area.m_Sign == qs.Sign;
                                validHere = SkiPassPlanRules.PassValidAt(hasArea, area.m_Flags, same, hasArea && !Exists.Exists(area.m_Sign), qs.OnDefault != 0, qs.Locked != 0, have.m_PricePaid, qs.PassEarly);
                                cheaper = SkiPassPlanRules.CheaperHere(area.m_Flags, same, have.m_PricePaid, passPrice);
                            }
                            else
                                standing = SkiMoneyRules.PassStanding.None;
                            // A household whose own buy hour has not come by the last hourly sale is left to that sale (it pays the
                            // ticket today, undecided). One whose hour has come and still has no standing is not in a sale pool: it decides here.
                            // With no pass left at the area (the pass limit) nobody is asked: day tickets, as with the sale closed.
                            // One that did not buy a pass which would be no good here, or costs far less here, is asked once more (AsksOnceMore).
                            bool again = SkiPassPlanRules.AsksOnceMore(standing, flags, validHere, cheaper);
                            if ((standing == SkiMoneyRules.PassStanding.None || again) && PassShare > 0 && passPrice > 0 && soldHere[q.Slot] < qs.PassesLeft &&
                                SkiPassRules.HourCome(q.Household.Index, SeasonKey, qs.AppliedPos))
                            {
                                // Pass demand with value left, judged by the household's own budget (as SaleJob)
                                double budget = Households.TryGetComponent(q.Household, out Household own)
                                    ? SkiBudgetRules.Resident(own.m_Income, Renters.TryGetComponent(q.Household, out PropertyRenter home) ? home.m_Rent : 0, SizeOf(q.Household), Budget) : 1.0;
                                double passFactor = SkiBudgetRules.PassDemand(passPrice, qs.PassTicket, qs.ValueLeft, qs.Worth, budget);
                                SkiMoneyRules.PassSaleResult sale =
                                    SkiMoneyRules.PassSale(true, PassShare, q.Household.Index, SeasonKey, passPrice, money, passFactor);
                                byte pool = SkiPassPlanRules.PoolFlags(qs.OnDefault != 0);
                                SkiPassRules.ArrivalView view = ViewOf(q.Household, qs.Sign);
                                if (sale == SkiMoneyRules.PassSaleResult.Bought)
                                {
                                    // Taken from the household (price ≤ money: never below 0) and booked exactly like tickets.
                                    EconomyUtils.AddResources(Resource.Money, -passPrice, buffer);
                                    money -= passPrice;
                                    r.PassSold = 1;
                                    soldHere[q.Slot]++;
                                    r.PassIncome = passPrice;
                                    r.PassSeason = SeasonKey;
                                    Book(ref r, passPrice, 1);
                                    pool = view.PassFlags(pool);
                                    PassWrites.Add(new PassWrite { Household = q.Household, SeasonKey = SeasonKey, PricePaid = passPrice, Sign = qs.Sign, Pool = pool });
                                    decided[q.Household] = new Decided { Kind = 1, Pool = pool, Price = passPrice, Sign = qs.Sign };
                                    standing = SkiMoneyRules.PassStanding.Holder;
                                    validHere = true;
                                }
                                else if (sale != SkiMoneyRules.PassSaleResult.NotEligible)
                                {
                                    // Rolled out or could not afford the pass: day tickets. The answer is kept as in SaleJob: not from a
                                    // household of a nearer area, which can still ask it later. A second answer always is.
                                    byte no = (byte)(SkiMoneyRules.PassFlagDeclined | (again ? SkiMoneyRules.PassFlagAskedTwice : 0));
                                    if (again || view.NoStands())
                                        PassWrites.Add(new PassWrite
                                        {
                                            Household = q.Household,
                                            SeasonKey = SeasonKey,
                                            PricePaid = passPrice,
                                            Flags = no,
                                            CannotPay = (byte)(sale == SkiMoneyRules.PassSaleResult.CannotPay ? 1 : 0),
                                            Sign = qs.Sign,
                                            Pool = pool,
                                        });
                                    decided[q.Household] = new Decided { Kind = 2, Pool = pool, Flags = no, Price = passPrice, Sign = qs.Sign };
                                    standing = SkiMoneyRules.PassStanding.Declined;
                                }
                            }
                            holder = standing == SkiMoneyRules.PassStanding.Holder && validHere;
                        }
                        else
                        {
                            // Destination pass: a party on one this season (stateless roll, SkiPassRules) pays the fee per person
                            // instead of the ticket, never into debt. The fee is pass income; the payers are guests on a pass.
                            TicketSlot ds = qs;
                            bool onDest = ds.DestFee > 0 && SkiPassRules.OnDestPass(q.Household.Index, q.Household.Version, SeasonKey, ds.DestShare);
                            if (onDest)
                            {
                                int destPaid = SkiMoneyRules.TicketsPaid(people, ds.DestFee, money);
                                if (destPaid > 0)
                                {
                                    r.DestIncome = destPaid * ds.DestFee;   // destPaid ≤ money / fee: no overflow, never below 0
                                    EconomyUtils.AddResources(Resource.Money, -r.DestIncome, buffer);
                                    Book(ref r, ds.DestFee, destPaid);
                                    LessonsAndSpend(ref r, buffer, money - r.DestIncome, people, destPaid, q.SpendPerPerson,
                                                    SlotSchool(q.Slot) && q.LessonDone == 0, q.Household, in qs);
                                }
                                r.DestPaid = destPaid;
                                r.Unpaid = people - destPaid;
                                r.DestUnpaid = people - destPaid;
                                Results[i] = r;
                                continue;
                            }
                            // A game-sent party (a vanilla outing; the ski days already priced their own claims) checks the
                            // price on its own curve and may walk away: nothing is taken (no ticket, lesson or lodge spend). Destination-pass
                            // holders never get here (they paid above). At a factor of 1 there is no roll: the default price keeps today's numbers.
                            bool asked = q.Outing != 0 && q.LetIn == 0;
                            double partyWorth = asked ? SkiBudgetRules.GuestWorth(ds.Worth, SkiBudgetRules.Tourist(money, SizeOf(q.Household), Budget)) : ds.Worth;
                            if (SkiDayRules.PartyWalksAway(asked, onDest, price, ds.PriceTolerance, partyWorth, q.Household.Index, q.Household.Version, LessonDay))
                            {
                                r.PriceTurned = people;
                                Results[i] = r;
                                continue;
                            }
                        }
                        if (holder)
                        {
                            // A holder pays nothing at the gate (ledger: pass-holder guests, not paid / unpaid / free). The holder still
                            // takes lessons and spends at the lodge from what is left (shopping, not the gate).
                            r.PassHolders = people;
                            LessonsAndSpend(ref r, buffer, money, people, people, q.SpendPerPerson,
                                            SlotSchool(q.Slot) && q.LessonDone == 0, q.Household, in qs);
                            Results[i] = r;
                            continue;
                        }
                        paid = SkiMoneyRules.TicketsPaid(people, price, money);
                        if (paid > 0)
                        {
                            r.Income = paid * price;                   // paid ≤ money / price: no overflow, never below 0
                            EconomyUtils.AddResources(Resource.Money, -r.Income, buffer);
                            Book(ref r, price, paid);
                            // The lessons of the people counted, then the lodge spend of the paying guests, each from what the ticket left.
                            LessonsAndSpend(ref r, buffer, money - r.Income, people, paid, q.SpendPerPerson,
                                            SlotSchool(q.Slot) && q.LessonDone == 0, q.Household, in qs);
                        }
                    }
                    r.Paid = paid;
                    r.Unpaid = people - paid;
                    Results[i] = r;
                }
                decided.Dispose();
                soldHere.Dispose();
            }

            /// <summary>The people of a household, 0 when not known (a budget of 1).</summary>
            private int SizeOf(Entity household) => HouseholdCitizens.TryGetBuffer(household, out DynamicBuffer<HouseholdCitizen> people) ? people.Length : 0;

            private bool SlotSchool(int slot) => Slots[slot].SchoolActive != 0;

            /// <summary>A household decided in this batch: Kind 1 = bought, 2 = declined with its flags; the area that decided it, its pool flags and its price then.</summary>
            private struct Decided { public byte Kind, Pool, Flags; public int Price; public Entity Sign; }

            /// <summary>The areas as the household at <paramref name="here"/> sees them from its home (SkiPassRules.ArrivalView).</summary>
            private SkiPassRules.ArrivalView ViewOf(Entity household, Entity here)
            {
                Game.Objects.Transform at = default;
                bool home = Renters.TryGetComponent(household, out PropertyRenter renter) && Transforms.TryGetComponent(renter.m_Property, out at);
                SkiPassRules.ArrivalView view = SkiPassRules.ArrivalView.From(home, at.m_Position.xz);
                for (int k = 0; k < TargetCount; k++)
                    view.Add(AllTargets[k], AllTargetSigns[k], here, AllSoldOut[k] != 0);
                return view;
            }

            /// <summary>After the ticket or pass, in this order, each from what the household still has (never below 0):
            /// - the ski lessons (SkiMoneyRules.LessonsTaken over <paramref name="people"/>, paid up to LessonsPaid),
            /// - then the lodge spend of <paramref name="spendPeople"/> at <paramref name="spendPerPerson"/>.
            /// Both are booked like the ticket (Book).</summary>
            private void LessonsAndSpend(ref TicketResult r, DynamicBuffer<GameResources> buffer, int money,
                                         int people, int spendPeople, int spendPerPerson, bool school, Entity household, in TicketSlot slot)
            {
                int lessonPrice = slot.LessonPrice;
                if (school && LessonShare > 0 && lessonPrice > 0)
                {
                    int taken = SkiMoneyRules.LessonsTaken(people, household.Index, LessonDay, LessonShare, slot.LessonDemand);
                    int lessons = SkiMoneyRules.LessonsPaid(taken, lessonPrice, money);
                    if (lessons > 0)
                    {
                        r.Lessons = lessons;
                        r.LessonIncome = lessons * lessonPrice;   // ≤ money left: no overflow, never below 0
                        EconomyUtils.AddResources(Resource.Money, -r.LessonIncome, buffer);
                        money -= r.LessonIncome;
                        Book(ref r, lessonPrice, lessons);
                    }
                }
                if (spendPerPerson > 0)
                {
                    int spends = SkiMoneyRules.SpendPaid(spendPeople, spendPerPerson, money);
                    if (spends > 0)
                    {
                        r.Spends = spends;
                        r.SpendIncome = spends * spendPerPerson;   // ≤ money left: no overflow, never below 0
                        EconomyUtils.AddResources(Resource.Money, -r.SpendIncome, buffer);
                        Book(ref r, spendPerPerson, spends);
                    }
                }
            }

            /// <summary>Books <paramref name="count"/> × <paramref name="unit"/> for a ticket, pass, lesson or lodge spend: one
            /// FeeEvent{FeeLine (Leisure), 1, unit} per item (the bus fare pattern) (ResidentAISystem.cs:3929-3935). The budget credits the fee line to
            /// PlayerMoney (BudgetApplySystem.cs:57-59), so no direct add.</summary>
            private void Book(ref TicketResult r, int unit, int count)
            {
                r.Booked += unit * count;
                for (int k = 0; k < count; k++)
                    FeeQueue.Enqueue(new ServiceFeeSystem.FeeEvent
                    {
                        m_Amount = 1f,
                        m_Cost = unit,
                        m_Resource = FeeLine,
                        m_Outside = false,
                    });
            }

            /// <summary>BuildingUtils.GetEfficiency(DynamicBuffer) re-implemented: product of
            /// max(0, f). 0 when not > 0. Else max(0.01, round(100p)/100). No buffer → 1.</summary>
            private float EfficiencyOf(Entity sign)
            {
                if (!Efficiencies.TryGetBuffer(sign, out DynamicBuffer<Efficiency> buffer))
                    return 1f;
                float p = 1f;
                for (int k = 0; k < buffer.Length; k++)
                    p *= math.max(0f, buffer[k].m_Efficiency);
                if (!(p > 0f))
                    return 0f;
                return math.max(0.01f, math.round(100f * p) / 100f);
            }
        }
    }
}
