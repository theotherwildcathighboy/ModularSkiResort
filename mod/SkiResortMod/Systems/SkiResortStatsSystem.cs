// Ski-area membership and every per-area number of the Ski Resort hub. SkiResortHubUISystem publishes these rows. This system
// owns no binding and writes nothing to the world. The hub never recomputes the score: every score number is read from
// SkiResortAttractivenessSystem's last recompute. Nothing is stored except the names written by SkiRunBindTriggerSystem.
// Rebuild: UIUpdate, registered between SkiRunCatalogSystem and SkiResortHubUISystem (UpdateSystem.cs:158-161). Runs only while
// Demand (set by the hub every frame) or a requested rebuild. Nothing while closed. Strings are built only in a rebuild.
// Logs: `Stats [arm]` once per load. A rebuild logs only when a count or band problem changed, else it is counted into ONE quiet
// summary line per QuietSummaryS. A one-shot `!!!` disables the system until the next load (the hub keeps the last rows).
// Engine notes: EngineNotes/SkiResortStatsSystem.md

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.City;
using Game.Common;
using Game.Companies;
using Game.Economy;
using Game.Prefabs;
using Game.SceneFlow;
using Game.Simulation;
using Game.Tools;
using Game.UI;
using SkiResortMod.Settings;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>bindings.ts ResortRow: identity and slow facts. Kind 1 = Not linked (Sign Null), always last.</summary>
    public struct ResortStats
    {
        public Entity Sign; public int Kind; public string Name; public bool CustomName;
        public int Runs, CatTracks;            // CatTracks: of Runs. The hub's "trails" = Runs - CatTracks; the rules read Runs
        public int Rated, Flat, Green, Blue, Black, DoubleBlack;   // trails only
        public int EuGreen;                    // of Green: shown green in European grading (crux under 15 %), the rest blue
        public float AreaM2, VerticalM;        // VerticalM: runs only (Agg.RunVerticalM). −1 = no run height
        // The area's summit and base, ONE definition: the highest and lowest run height (Agg.RunHi / RunLo), so VerticalM = SummitM - BaseM.
        // Not a binding field (the hub's trail map reads it in C# and sends it as trailMap.summitM / baseM). NaN = no run height.
        public float SummitM, BaseM;
        public bool VerticalApprox;
        public int Lodges, FreeLodges;
        public int LiftRows; public float LiftLengthM, CapacityPerHour;   // CapacityPerHour −1 = none
        public float RatedPerHour;             // every complete lift's rated capacity, running or not. −1 = none
    }

    /// <summary>bindings.ts ResortLive: per-area values that move. Same order and count as the resorts rows.</summary>
    public struct ResortLiveStats
    {
        public Entity Sign;
        public int Status, RunsOpen, RunsPartly;
        public bool SnowEstimated; public float SnowPct, SnowDepthCm;
        public int SeasonHint; public bool TopTempKnown; public float TopTempC;
        public SnowReport Snow;   // the snow report (SkiSnowReportSystem). Unknown on the Not linked row
        public int Attraction, AttractionFull; public bool AttractionHeld; public int LodgesActive; public bool Summer;
        public float LodgePart, Terrain, RunsValue, RunsValueFull; public int OpenSharePct;
        public float LiftsValue; public int LiftsComplete, LiftsCounted;
        public float VarietyMultiplier, VerticalMultiplier, ScoreVerticalM;
        public int EfficiencyPct; public float SharePct; public bool EstKnown; public int EstTourists;
        public int NextStep;
        public bool ThisMonthSinceLoad, LastMonthFull;
        public int GuestsThisMonth, TouristsThisMonth, TouristGroupsThisMonth, ResidentsThisMonth,
                   PaidThisMonth, UnpaidThisMonth, FreeThisMonth, TicketsThisMonth;
        public int GuestsLastMonth, TouristsLastMonth, TouristGroupsLastMonth, ResidentsLastMonth, PaidLastMonth, TicketsLastMonth;
        public int TicketGate, TicketIncomeMonth, TicketPaidMonth; public bool TicketIncomeEstimated;
        // Run upkeep rates by feature (SkiRunUpkeepRates.PisteUpkeep) and their hectares.
        public int CostGroomingMonth, CostSnowmakingMonth, CostLightsMonth, CostCatTracksMonth;
        public float HaNatural, HaGroomed, HaSnowmaking, HaLit, HaCatTracks;
        public int LiftCostMonth, LiftsBilled, LiftsBilledReduced;
        public int BuildingsMonth, WagesMonth, Jobs, JobsFilled;
        public int NetMonth; public bool NetEstimated;
        // appended in this order. -1 unknown, State and Limit 0.
        public int SkiDaysState, SkiDaysThisMonth, SkiDaysLastMonth, SkiDaysSent, SkiDaysSentCar, SkiDaysSentNoCar,
                   SkiDaysNow, SkiDaysCap, SkiDaysLimit, SkiDaysPowderPct;
        // Appended in this order. LodgeBest = the season's best lodge's BuildItemId ("" none). LodgeExtra = the season's extras after
        // the cap (Result.LodgeExtraApplied). SchoolValue, PatrolledRuns, PriceTolerance from SkiDaySystem.TryPriceToleranceOf (-1 unknown, as the
        // other score numbers). LodgeSpendMonth = the ledger's lodge spend per month by the tickets' month rule (-1 unknown, 0 while the
        // "Lodge spend per guest" setting is 0). LuxuryIgnored is retained for the wire only and is always 0: dropping the field would
        // bump HUB_CONTRACT (contract.lock) for nothing.
        public string LodgeBest;
        public float LodgeExtra;
        public int LuxuryIgnored;
        public float SchoolValue;
        public int PatrolledRuns, PriceTolerance, LodgeSpendMonth;
        // Passes, appended in this order: PassesSoldSeason / PassIncomeSeason = this ski season's pass sales at the area
        // (SkiMoneyRules.SeasonKeyOfDate). They are saved with the month in progress. PassHoldersThisMonth / LastMonth
        // = guests who came in on a pass (-1 unknown, as the other guest numbers).
        public int PassesSoldSeason, PassIncomeSeason, PassHoldersThisMonth, PassHoldersLastMonth;
        // The people of game-sent tourist parties that walked away at the ticket price, this month (since the
        // load: the ledger entry, not the saved month) and last month (-1 unknown).
        public int PriceTurnedThisMonth, PriceTurnedLastMonth;
        // Lessons, pre-season sale and city income, appended in this order:
        // LessonsThisMonth / LessonsLastMonth = people who took a lesson (-1 unknown, Last -1 until a month rolled).
        // LessonIncomeMonth = what this month's lessons paid so far (the ledger's raw month figure, no projection, -1 unknown).
        // PassesPreSeason / PassIncomePreSeason = the part of this ski season's pass sales (PassesSoldSeason / PassIncomeSeason) made in the
        // pre-season sale (-1 unknown).
        // CityIncomeEst = the resort's SharePct of the game's TouristIncome statistic
        // (CityStatisticsSystem.GetStatisticValue(StatisticType.TouristIncome), sampled 32 times a game day, CityStatisticsSystem.cs:363).
        // Collection Daily (measured): the last game day = one month. It is money tourists bring (HouseholdInitializeSystem :242) minus
        // money they take home (HouseholdMoveAwaySystem :173), i.e. their spending at city businesses, NOT city money (the hub calls it
        // "Tourist spending"). -1 unknown or no share. More: EngineNotes/SkiResortStatsSystem.md
        public int LessonsThisMonth, LessonsLastMonth, LessonIncomeMonth, PassesPreSeason, PassIncomePreSeason, CityIncomeEst;
        // The Net's rows (EngineNotes/HubRules.md ONE NET), appended in this order: the rows of NetMonth for the month in progress that are not
        // already sent (TicketsThisMonth and LessonIncomeMonth are the ticket and lesson rows).
        // PassIncomeMonth = credits of passes SOLD at the area this month, pre-season sales included.
        // PassIncomePreMonth = the pre-season part of it (a subset).
        // LodgeIncomeMonth = lodge spend booked this month (LodgeSpendMonth keeps the last-month / projected rule).
        // LiftChargedMonth / RunCostMonth = the lift charge / run upkeep booked this month (LiftCostMonth, CostGroomingMonth and the like stay the rates).
        // BuildingsSoFar / WagesSoFar = BuildingsMonth / WagesMonth x MonthShare (HubRules.RateSoFar).
        // MonthShare = the share of the month simulated (0..1, -1 unknown).
        // -1 unknown, as the other numbers.
        // Invariant (HubRulesTests): sum of max(0, the four income rows) - sum of max(0, the four cost rows) == NetMonth.
        public int PassIncomeMonth, PassIncomePreMonth, LodgeIncomeMonth, LiftChargedMonth, RunCostMonth, BuildingsSoFar, WagesSoFar;
        public float MonthShare;
        // The Ski Bus Depots: BusChargedMonth = the coach bill booked this month (a ninth Net row). Depots = active depots linked here.
        // BusGuestsMonth = ski days that the Ski Bus brought this month (-1 ski days off). BusBillMonth = the bill's rate now.
        public int BusChargedMonth, Depots, BusGuestsMonth, BusBillMonth;
        // The Net's two sides from the same terms (HubRules.IncomeMonth / CostsMonth, their difference is NetMonth).
        public int IncomeMonth, CostsMonth;
        // The receipt's missing lines. VarietyBands = Result.VarietyBands (bits green 1, blue 2, black or harder 4),
        // VerticalShortM = HubRules.VerticalShortM (meters to the full vertical bonus). Both -1 without a Result.
        public int VarietyBands;
        public float VerticalShortM;
        // Result.BandsWhenOpen (VarietyBands' bits plus BandCatTrack 8 over the runs that count while open). -1 without a
        // Result.
        public int BandsWhenOpen;
        // The area's part of the resort tourism bonus (ResortTourismBonusSystem.AreaView):
        // BonusPct = (size + stars) x open share in percent (before the city-wide limits), BonusSizePct = the size term, BonusLiftLines / BonusTierPoints
        // its inputs, BonusStars = the stars that count now, BonusOpenSharePct = the open share 0..100. -1 (and -1f) without a score.
        // HotelGuests / HotelRented / HotelRooms = the merged buildings counted in this area: the people of the tourist households renting
        // their rooms, the rooms rented, the rooms (LodgingProvider). Their own row, never added into lodge guests. -1 without a merged
        // hotel in the area.
        public float BonusPct, BonusSizePct;
        public int BonusLiftLines, BonusTierPoints, BonusStars, BonusOpenSharePct;
        public int HotelGuests, HotelRented, HotelRooms;
        // LodgesOffSeason = the area's lodges the resort closed for the off-season (0 none). SchoolOffSeason = its
        // ski school is closed that way. The hub says "Closed: off-season" for them, not "Deactivated".
        public int LodgesOffSeason;
        public bool SchoolOffSeason;
        // PassesSoldMonth = the passes sold at the area this month (the ledger's month count: the count behind
        // PassIncomeMonth, whose money also holds the destination passes' day fees). -1 unknown.
        public int PassesSoldMonth;
        // The area's own prices (SkiLiftTicketSystem.AreaPriceOf), appended in this order.
        // AreaTicket = the area's day ticket (0 = tickets off there), TicketOwn = it is the area's own (else the Options default).
        // TicketWaits = the automatic ticket starts there with the next season.
        // AreaLesson = what a lesson costs there (0 = no lessons: tickets off or the Options share 0), LessonOwn = the area's own price,
        // LessonDefault = the price without one (demand 1 there).
        // The plan in force this season (Pass*: early price, rise %, sale months, rise months; masks are 12 bits of season months, 0 = the
        // season's first month) and the plan the next season gets (PassNext*). PlanOwn = the next plan is the area's own, PlanOwnEarly = its early price too; PlanLocked = the
        // plan in force is locked (a pass is sold, or the sale is over); PlanOnDefault = the plan in force is the Options default (pool passes).
        // PassNow = the pass price now (0 = not on sale), PassDemandPct = the pass demand now in percent (value left), ValueLeftPct = the
        // share of the winter (with the player's months, of that season) still ahead, SeasonMonth = the season month now (0..11), SeasonFirstMonth = the calendar month (1..12) of
        // season month 0, WinterStart / WinterEnd = the winter in season positions. -1 on the Not linked row.
        public int AreaTicket; public bool TicketOwn, TicketWaits;
        public int AreaLesson, LessonDefault; public bool LessonOwn;
        public int PassEarly, PassRisePct, PassSaleMask, PassRiseMask;
        public int PassNextEarly, PassNextRisePct, PassNextSaleMask, PassNextRiseMask;
        public bool PlanOwn, PlanOwnEarly, PlanLocked, PlanOnDefault;
        public int PassNow, PassDemandPct, ValueLeftPct, SeasonMonth, SeasonFirstMonth;
        public float WinterStart, WinterEnd;
        // DayWorthPct = what a day at the area is worth to a guest, 100..300 (SkiWorthRules.DayWorth in percent): the price curves stretch
        // by it. PassLimit = the most season passes the area can have in force this season, PassesInForce = how many it has (both from
        // its last hourly sale run; the sale stops at the limit). -1 unknown. PassLimitBy = what sets the limit (SkiDayLimit: 1 trails,
        // 2 lodges, 4 lifts, 0 unknown). PassTicket = the ticket a destination pass is judged against (SkiWorthRules.PassTicket),
        // SeasonPassTicket = the one for a season pass (AreaPrice.SeasonTicket), PassSeasonPct = the season's worth behind it (100 in automatic). -1 unknown.
        public int DayWorthPct, PassLimit, PassesInForce, PassLimitBy, PassTicket, SeasonPassTicket, PassSeasonPct;
        // The skier capacity at once without the parking term (SkiDayAreaView.Room), -1 unknown. SkiDaysCap is lower while parking binds.
        public int SkiDaysRoom;
        // The guests by budget (SkiBudgetRules.Shares, parts of 1,000: 8 steps of residents, 8 of tourists). Null = not known (the plain curves).
        public int[] Budgets;
        // The sign alone, as its vanilla info panel shows it (HubSignPanel). Unknown on the
        // Not linked row.
        public HubSignPanel SignPanel;
        // The receipt's S before the square root (SkiResortScore.Result.S: (runs + lifts + school) x variety x vertical), so
        // the Terrain fold's diminishing-returns line shows C#'s number. -1 without a result.
        public float TerrainSum;
        /// <summary>HubRules.AttractionParts. -1 each without a result.</summary>
        public int PartLodge, PartTrails, PartLifts, PartSchool, PartParks;
        // Mountain hazards. HazardsOn = the switch is on and the system runs; DangerLevel = the area's danger word 0..4
        // (-1 unknown: off, no trail with a start zone, before the first pass); PatrolCoveragePct = the share of the area's start zones a
        // patrol hut or HQ covers, 0..100 (-1 unknown).
        public bool HazardsOn; public int DangerLevel, PatrolCoveragePct;
        public DangerCause DangerCause;   // what makes DangerLevel, on the trail with the highest danger. None at Low and unknown
        // Closures in the Trails and Lifts tiles. RunsClosed = of RunsOpen, the trails closed now (the player's Close or a hazard:
        // HazardRules.TakesSkiers false; without lights, also the dark inside the area's lift hours); LiftsClosed = of LiftsComplete, the
        // lifts that take no riders now (no open run in the area, the player's Close, a blocked top, a storm hold, debris, a ruin:
        // SkiRiderSystem.ClosedWhyOf). -1 unknown.
        public int RunsClosed, LiftsClosed;
        // The cat tracks in RunsOpen, RunsPartly and RunsClosed: the hub takes them off every count it shows as trails. 0 unknown.
        public int CatTracksOpen, CatTracksPartly, CatTracksClosed;
        // The terrain park term of the score (Result.ParkValue) and the parks that count (0 before a result, as the school).
        public float ParkValue; public int ParksCounted;
        // The bonus of a park lift (a T-bar) that serves a counted park (Result.ParkLiftValue), not in ParkValue. 0 without one.
        public float ParkLiftValue;
        // The street whose avalanche debris cuts the area off (SkiHazardSystem.CutOffRoad), Entity.Null when it is not
        // cut off (the Not linked row too). The hub writes its rendered name.
        public Entity CutOffRoad;
        // Of LiftsCounted, the lifts held for the season while every trail is closed (Result.LiftsHeld): they add
        // nothing to the score. -1 unknown.
        public int LiftsHeld;
        // The lodge base's season (SkiResortScore.LodgeSeason: 0 full, 1 summer, 2 spring, 3 autumn, 4 summer without a
        // running lift, 5 a closed winter; 2-5 draw the off-season share). The receipt's label names it. -1 unknown.
        public int LodgeSeason;
        // The area is outside its lift hours now (LiftHoursRules.OutOfHours at the area's close: 22:00 while a night run counts, else
        // sunset; the lifts' own rule, SkiLiftChargeSystem). The trail rows read "Closed for the night" by it, whatever the lifts do.
        // false without a score result (the Not linked row too).
        public bool OutOfHours;
        // The sunset rule (DaylightRules): the trails without lights are closed for the dark now, and the minutes after midnight they open and
        // close today. -1 = no daylight today: they stay closed.
        public bool Dark;
        public int UnlitOpenMin, UnlitCloseMin;
        // The area's open season runs (SkiSeasonSystem.IsOpen): a resort with no open trail waits for snow then, it is not closed for the
        // summer. false on the Not linked row.
        public bool OpenSeason;
        // Its dates in force: the opening and the last month (0..11, -1 = never open) and whether they are the player's own. The map's own dates.
        public int SeasonOpen, SeasonClose;
        public bool SeasonOwn;
        public int SeasonMapOpen, SeasonMapClose;
        // The player's months are over by the coming morning (SkiSeasonSystem.IsOverByMorning): from noon of the last day on.
        public bool SeasonOver;

        /// <summary>The terms NetMonth was computed from (-1 unknown).</summary>
        public HubMonthMoney NetTerms => new HubMonthMoney
        {
            TicketIncome = TicketsThisMonth, LodgeIncome = LodgeIncomeMonth, LessonIncome = LessonIncomeMonth, PassIncome = PassIncomeMonth,
            LiftCost = LiftChargedMonth, RunCost = RunCostMonth, BuildingsCost = BuildingsSoFar, WagesCost = WagesSoFar, BusCost = BusChargedMonth,
        };
    }

    /// <summary>bindings.ts RunRow. Catalog row order.</summary>
    public struct RunStats
    {
        public Entity Entity; public string Name; public int Kind; public bool Bound;
        public float LengthM, DropM, AreaM2; public Entity Sign; public int Ordinal; public bool CustomName;
        public int Band; public float GradePct, SteepestPct; public bool Easier, Approx;
        public bool Member, Served; public Entity ServedBy;
        public float ValueFull, BandValue, SizeFactor, TypeFactor, ServedFactor;
        public int GunSpacingM, LightSpacingM; // the run's two prop sliders: meters, 0 = off, -1 = its kind carries none
        public int PaidSteps;                  // the one-time steps already paid by this run (SkiRunFees.PaidSteps bits of its binding): on again is free
        public int TrailKind;                  // the SkiTrail kind (TrailRules.Trail*), 0 = a 1.0.x run area
        public bool SignsOff;                  // the trail's FlagSignsOff (no generated signs); false for a run area
        public bool Closed;                    // the trail's FlagClosed (the player closed it); false for a run area
        public bool DefaultName;               // the name is the fallback "Trail {N}" with N = Number (no prefix: it already holds the number)
        public int Number;                     // the piste's saved number (TrailNumberSystem), 0 = none (a cat track, a bowl, an area run)
        // The terrain park. Park = FlagPark; ParkSize = the largest feature built (0-3, all year); ParkFeatures = built;
        // ParkStanding = standing now (the trail's snow); ParkUpkeep = the month's upkeep of what stands. ParkWait = why a built feature
        // waits (ParkWait: 0 none, 1 snow guns, 2 snow), ParkWaitNowCm = the snow under it (-1 = not read), ParkWaitNeedCm = the depth it waits for.
        public bool Park; public int ParkSize, ParkFeatures, ParkStanding, ParkUpkeep, ParkWait, ParkWaitNowCm, ParkWaitNeedCm;
        // The trails its loose top / bottom stops short of (TrailSystem.LooseEndsOf; the row's Join loose end), Entity.Null when none.
        public Entity JoinTop, JoinBottom;
        public int ClimbM;                     // what skiers climb on foot (TrailSystem.ClimbMetersOf), 0 = none
        public int Refund;                    // what the trail's delete gives back (0 for a run area)
        public int RoadCost, DigCost;          // what the row's Ground option costs now (TrailSystem.TryRoadPrice), -1 = a road already, or none
        public bool Undo;                      // the trail tool's last undo step is this trail's (the row's Undo)
    }

    /// <summary>bindings.ts RunLive. Same order and count as the runs rows.</summary>
    public struct RunLiveStats
    {
        public Entity Entity; public int OpenState; public float OpenFactor; public int SnowPct; public bool SnowEstimated;
        public float ValueNow; public int CostMonth;
        public int SnowDepthCm; // mean depth, cm. -1 not measured
        public int GunWhy;
        public int GunPct, GunPlace;       // the part of its guns that has water while they make snow (0 else); its place among the trails that wait for a pump (0 = none)
        public int GroomWhy, GroomPct;     // RunGroomWhy, and the part of it a groomer gets to on its nights
        public int SnowGap;     // RunSnowGap (0 none, 1 bottom, 2 partway), only while the band rule keeps the run from opening
        public int ThinM, ThinCount, IcyM;   // a trail's snow marks (TrailMapRules.SnowMarks), 0 for a run area
        // The hazard reason (HazardReason 0 none, 1 control, 2 danger, 3 debris), the clock minute 0..1439 it ends (-1 none or
        // unknown, or a control that ends in the night; -2 a control past the trail's close) and the trail's danger word 0..4 (-1 unknown)
        public int Hazard, HazardUntilMin, HazardLevel;
    }

    /// <summary>bindings.ts LiftRow: Entity = the census row id (base station, else top station, else the lowest-index line
    /// edge).</summary>
    public struct LiftStats
    {
        public Entity Entity, Top, Sign; public string Name; public bool CustomName;
        public int State;                    // 0 Running, 1 Static, 2 Open, 3 Unfinished, 4 StationsOnly (as today)
        public int Sections, Towers, Chairs, ChairsRiding, Gaps, TowersRemoved;
        public float LengthM, RiseM, HorizontalM; public bool AlignKnown; public float AlignOffsetM, AlignYawDeg;
        public float CapacityPerHour;        // −1 when no chair rides
        public float RatedPerHour;           // LiftPitchRules.RatedPerHour: closed or not, powered or not. −1 = not complete
        public bool HasBase, HasTop, Powered, Counted; public int Status;
        // RunsServed = run tops within the lift's reach, power ignored (LiftServedRule.CountInReach): an unpowered or pending lift still
        // reads its runs. Service and scoring keep the power-gated count (m_ServedCount)
        public float RideTimeS; public int RunsServed, CostMonth; public bool BilledReduced;
        // A complete lift's month while it runs and while the player has it closed (-1 = not complete); BilledClosed: it bills the latter now
        public int CostRunning, CostClosed; public bool BilledClosed;
        public bool Reaches;        // a trail's top is in the lift's reach, whatever the season and the power (RunsServed reads 0 in summer)
        public bool SeasonClosed;   // never saved, not on the wire: the area is closed for the season (no "Last ride")
        public bool NightElsewhere;   // the same: SkiLiftChargeSystem.LiftCharge.NightElsewhere
        // the last minute of the day a day rider may board (SkiLiftDayRules.LastRideMinute), -1 = none shown (no
        // area, no ski days armed yet, an unfinished lift or no ride known)
        public int LastRideMin;
        // The census row's lift type. Type = its LiftTypeDef.Id ("" unknown, LiftRow.type). TypeIndex = its SkiCatalog.Lifts index
        // (LiftCensus.NoType when unknown, the hub's per-type hints and items). Mixed = the row's component mixes lift types
        // (Unfinished). Seats / SpeedMps = the type's (0 unknown, LiftRow.seats / speedMps, the capacity and ride-time tips).
        public string Type; public byte TypeIndex; public bool Mixed;
        public int Seats; public float SpeedMps;
        // C# only (not written to the LiftRow binding): the census row's sharpest tower bend for the LiftBend problem row. BendTenths =
        // LiftCensus.BendWarnTenths (0 = none over LiftAlignMath.BendWarnDeg), BendTower = its tower number, BendNode = its net node.
        public int BendTenths, BendTower; public Entity BendNode;
        // The same for the LiftTrainLimit row: TrainTower = the number of the tower whose rope goes furthest past what its sheave train
        // follows (0 = none), TrainNode = its net node.
        public int TrainTower; public Entity TrainNode;
        // The same for the LiftLowSpan row: the row's lowest span whose carriers pass under the floor (LowSpan false = none). Its tower
        // numbers (0 = a station). LowTenths = LiftCensus.LowTenths of the carriers' height above the ground. LowEdge = its net edge.
        public bool LowSpan; public int LowFrom, LowTo, LowTenths; public Entity LowEdge;
        // The same for the LiftLongLine row: the lift's line held long (LiftRiderRules.LongLineStep) and the people in it.
        public bool LongLine; public int Line;
        // The base station of the lift that ends at this lift's base station, front to front (MidStationSystem). Null = no mid station here.
        public Entity Below;
        // It runs for sightseers while its area is closed for the season (SkiLiftChargeSystem.LiftCharge.Sights).
        public bool Sights;
        // The lower lift of a mid station: 1 = the player has the pair open in summer, 0 = closed. -1 = every other lift.
        public int Summer;
    }

    /// <summary>bindings.ts ProblemRow. Grouped by area in resorts order (ch5 §5.6).</summary>
    public struct ProblemStats
    {
        public Entity Sign; public int Code, Severity; public Entity Subject, SubjectTop; public string Name;
        public int Count, Pct; public string Factor; public int More, Detail, IfFixed; public string BuildItem;
    }

    /// <summary>bindings.ts CityStats. The hub's CityStatsWriter / CityStatsComparer write and compare it.</summary>
    public struct CityStats : IEquatable<CityStats>
    {
        public bool Known; public int DaysPerYear;
        public int ScaleK, BackcountryPct, TicketPrice;
        public bool TicketAuto;   // the Options LiftTicketAutomatic: an area without its own ticket does not use TicketPrice
        public bool SnowGating; public float SnowmakingMarginC; public bool SnowVisualsOff;
        public bool TourismOverhaul, RealisticWorkplaces;
        // "" = the game's own trip systems all run. Else the known replacement(s), joined ", ", or "?" (SkiTripSystems.UnknownLabel =
        // bindings.ts TRIP_PLANNER_UNKNOWN: a system off, no known mod).
        public string TripPlanner;
        public bool TripPlannerBlocksSkiDays;   // LeisureSystem or CitizenBehaviorSystem off: ski days not armed
        public int PassShare; // SeasonPassShare, clamped 0..100 (0 = passes off)
        public int PassPrice; // SeasonPassPrice, 20..3,000 (money), or 0 = automatic
        // the calendar month 0..11 of the game date, the month the guest ledger counts as "this month" (SkiMoneyRules.MonthKey, as
        // SkiGuestCounterSystem rolls it). The UI names it through vanilla Common.MONTH:<0-11>.
        public int Month;
        // TourismBonusPct = the bonus in the city's modifier now (percent, 0 = none), TourismBonusCapPct = the
        // option (0 = off), TourismBonusSumPct = the areas' sum before the cap. TouristsDayMean = the city's tourist count averaged over
        // the last game day (-1 until 3 game hours are sampled after a load).
        public float TourismBonusPct, TourismBonusSumPct;
        public int TourismBonusCapPct, TouristsDayMean;
        // The ski season's first calendar month 1..12 (SkiClimateCalendar.SeasonFirstMonth), for the pass sale window.
        public int SeasonFirstMonth;
        // Our resort buildings that stand inside a vanilla LeisureDistrict (LeisureDistrictCheckSystem), 0 = none or no district.
        public int ParkDistrictBuildings;

        public bool Equals(CityStats o)
        {
            return Known == o.Known && DaysPerYear == o.DaysPerYear && ScaleK == o.ScaleK && BackcountryPct == o.BackcountryPct &&
                   TicketPrice == o.TicketPrice && TicketAuto == o.TicketAuto && SnowGating == o.SnowGating && SnowmakingMarginC.Equals(o.SnowmakingMarginC) &&
                   SnowVisualsOff == o.SnowVisualsOff && TourismOverhaul == o.TourismOverhaul &&
                   RealisticWorkplaces == o.RealisticWorkplaces && TripPlanner == o.TripPlanner &&
                   TripPlannerBlocksSkiDays == o.TripPlannerBlocksSkiDays &&
                   PassShare == o.PassShare && PassPrice == o.PassPrice && Month == o.Month &&
                   TourismBonusPct.Equals(o.TourismBonusPct) && TourismBonusSumPct.Equals(o.TourismBonusSumPct) &&
                   TourismBonusCapPct == o.TourismBonusCapPct && TouristsDayMean == o.TouristsDayMean &&
                   SeasonFirstMonth == o.SeasonFirstMonth && ParkDistrictBuildings == o.ParkDistrictBuildings;
        }

        public override bool Equals(object obj)
        {
            return obj is CityStats o && Equals(o);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int h = Known ? 1 : 0;
                h = h * 31 + DaysPerYear;
                h = h * 31 + ScaleK;
                h = h * 31 + BackcountryPct;
                h = h * 31 + TicketPrice;
                h = h * 31 + (TicketAuto ? 1 : 0);
                h = h * 31 + (SnowGating ? 1 : 0);
                h = h * 31 + SnowmakingMarginC.GetHashCode();
                h = h * 31 + (SnowVisualsOff ? 1 : 0);
                h = h * 31 + (TourismOverhaul ? 1 : 0);
                h = h * 31 + (RealisticWorkplaces ? 1 : 0);
                h = h * 31 + (TripPlanner ?? "").GetHashCode();
                h = h * 31 + (TripPlannerBlocksSkiDays ? 1 : 0);
                h = h * 31 + PassShare;
                h = h * 31 + PassPrice;
                h = h * 31 + TourismBonusPct.GetHashCode();
                h = h * 31 + TourismBonusCapPct;
                h = h * 31 + TouristsDayMean;
                h = h * 31 + ParkDistrictBuildings;
                return h * 31 + Month;
            }
        }
    }

    public sealed partial class SkiResortStatsSystem : GameSystemBase
    {
        private static class Tuning
        {
            /// <summary>Wall-clock heartbeat (s) while the hub listens: refreshes what no revision covers (efficiency, budget, names).
            /// 5 s: a shorter period rebuilds too often on an idle hub.</summary>
            public const float HeartbeatS = 5f;

            /// <summary>Minimum wall-clock seconds between two signature-driven rebuilds (coalesces the catalog warm-up, tunable,
            /// unmeasured). The rising edge of Demand and requested rebuilds are immediate.</summary>
            public const float MinRebuildIntervalS = 0.5f;

            /// <summary>The same while only a card asks (NamesOnly).</summary>
            public const float NamesRebuildIntervalS = 1f;

            /// <summary>While the catalog or the lift census revision is still moving (a run drawn, a planner build), a signature rebuild
            /// waits until neither moved for this many seconds (opt pass sim-02: measured 10 rebuilds in 5 s at 108-363 ms while drawing).
            /// </summary>
            public const float QuietS = 1f;

            /// <summary>The longest a pending signature rebuild waits for QuietS (a long build still refreshes the hub this often).</summary>
            public const float MaxDeferS = 5f;

            /// <summary>At most one "Stats [rebuild]" change line per this many seconds (a burst is folded,
            /// LogWindow).</summary>
            public const float LogWindowS = 5f;

            /// <summary>Rebuilds with no count or problem change are written as one summary line per this many seconds of wall clock
            /// (flushed at hub close and load, at quit only a pending change fold).</summary>
            public const float QuietSummaryS = 60f;

            /// <summary>The `Stats [cost]` line after this many rebuilds of a load.</summary>
            public const int CostLogAfterRebuilds = 32;

            /// <summary>One WARN per load when a single rebuild takes longer (ms).</summary>
            public const float SlowRebuildWarnMs = 5f;
        }

        private const string ResortDefaultKey = "SkiResort.Hub.RESORT_DEFAULT";
        private const string ResortDefaultEnglish = "Ski area {N}";
        private const string LiftDefaultKey = "SkiResort.Hub.LIFT_DEFAULT";
        private const string LiftDefaultEnglish = "Lift {N}";
        private const string UnlinkedKey = "SkiResort.Hub.UNLINKED_ENTRY";
        private const string UnlinkedEnglish = "Not linked to a ski area";
        private const string OrdinalPlaceholder = "{N}";
        private const string WhyHeartbeat = "heartbeat";
        private const string WhyHubOpened = "hub opened";
        // The change signature's reasons (OnUpdate). Also the quiet summary's counters, in this order.
        private const string WhyCatalog = "catalog";
        private const string WhyCensus = "lift census";
        private const string WhyLoops = "chair loops";
        private const string WhyAttract = "attractiveness";
        private const string WhyTexels = "snow texels";
        private const string WhySnow = "snow state";
        private const string WhyGuests = "guests";
        private const string WhyCharge = "lift charge";
        private const string WhySkiDays = "ski days";   // appended after WhyHubOpened (counter indices kept)
        private const string WhyHazard = "hazards";    // appended after WhySkiDays
        private const string WhyTrailEdit = "trail edit";   // appended after WhyHazard: TrailSystem.Version moved (StatsWarmRules.TrailEditNow)
        private static readonly string[] s_QuietReasons =
        {
            WhyHeartbeat, WhyCatalog, WhyCensus, WhyLoops, WhyAttract, WhyTexels, WhySnow, WhyGuests, WhyCharge, WhyHubOpened,
            WhySkiDays,
            WhyHazard,
            WhyTrailEdit,
        };

        /// <summary>The shared-base lift label's separator ("&lt;name&gt; → &lt;top label&gt;"). The hub's rename strips a trailing
        /// separator + top label before storing.</summary>
        internal const string LiftNameSeparator = " → ";

        /// <summary>Upper bound of the "Ski area N" search (a city never holds this many signs, the bind
        /// trigger's AutoNameMaxN).</summary>
        internal const int ResortNameMaxN = 10000;

        /// <summary>EfficiencyFactor byte → its enum NAME (the UI's SelectedInfoPanel.EFFICIENCY_FACTORS[&lt;name&gt;] key,
        /// Game.UI.InGame/EfficiencySection.cs:36). A byte without a name reads "Factor&lt;n&gt;". Built once, no allocation per
        /// rebuild.</summary>
        private static readonly string[] s_FactorNames = BuildFactorNames();

        private SkiRunCatalogSystem m_Catalog;
        private SkiRunPropSystem m_RunProps;
        private SkiRunOwnershipSystem m_Ownership;
        private SkiResortAttractivenessSystem m_Attractiveness;
        private MountainJobsSystem m_MountainJobs;   // the SignNoRoad row: only while the sign carries jobs
        private OffSeasonStaffSystem m_OffSeason;   // IsOffSeason: the season hint "Closed for the summer"
        private SkiSeasonSystem m_Seasons;          // each area's dates in force and its gun season
        private SkiSnowInjectionSystem m_Injection;
        private LiftCensusSystem m_Census;
        private MidStationSystem m_Mid;
        private ChairPinSystem m_ChairPin;
        private NameSystem m_NameSystem;
        private CitySystem m_CitySystem;
        private SnowLineSystem m_SnowLine;
        private SkiSnowReportSystem m_SnowReport;
        private TimeSystem m_TimeSystem;
        private CityStatisticsSystem m_CityStatistics; // the TouristIncome statistic, read once per rebuild
        private ResourceSystem m_ResourceSystem;
        private PrefabSystem m_PrefabSystem;                 // DUMP (notification prefab names), the climate's winter
        private ClimateSystem m_ClimateSystem;               // the ski season's first month (SkiClimateCalendar)
        private SkiReachCensusSystem m_ReachCensus;          // hub row 27: homes and hotels near the area
        private SkiGuestCounterSystem m_GuestCounter;
        private SkiLiftChargeSystem m_LiftCharge;
        private SkiBusChargeSystem m_BusCharge;
        private SkiOperationsSystem m_Operations;
        private readonly List<SkiOperationsSystem.UnitAnswer> m_OpsUnits = new List<SkiOperationsSystem.UnitAnswer>(4);
        private SkiMergeSystem m_Merge;                    // the merged buildings' monthly fee (BuildingsCost)
        private SkiHotelSystem m_Hotels;
        private LeisureDistrictCheckSystem m_DistrictCheck;   // the hub note
        private ResortTourismBonusSystem m_Bonus;   // the bonus parts and the tourist day mean
        private SkiLiftTicketSystem m_LiftTicket;            // DUMP and the paused heartbeat's signature (AreaEditCount)
        private CityServiceBudgetSystem m_CityServiceBudget;
        private SimulationSystem m_Simulation;
        // Resolved at each load with GetExistingSystemManaged, so the creation order stays Mod.cs's (a GetOrCreate in OnCreate could
        // create them first). Null-safe everywhere.
        private SkiDaySystem m_SkiDays;
        // a trail's snow marks (TrailSnowSystem) and a lift's ride as the boarding rule reads it (SkiRiderSystem), resolved on first use
        // with GetExistingSystemManaged (creation order stays Mod.cs's; null = not registered: no marks, the catalog ride time).
        private TrailSnowSystem m_TrailSnow;
        private SkiRiderSystem m_Riders;
        private readonly List<int2> m_StretchScratch = new List<int2>();
        private TrailSnowSystem TrailSnow => m_TrailSnow ?? (m_TrailSnow = World.GetExistingSystemManaged<TrailSnowSystem>());

        /// <summary>The lift hours as SkiLiftChargeSystem.AreaNightRun reads the close (a held score counts no night run).</summary>
        private bool AreaOutOfHours(in SkiResortAttractivenessSystem.AreaScoreView v) =>
            LiftHoursRules.OutOfHours(SkiResortDayRules.HourOf(m_TimeSystem.normalizedTime),
                SkiDayRules.CloseHourOf(!v.WriteHeld && v.Result.NightRunsCounted > 0, Daylight.DayClose));

        private bool AreaOutOfHours(Entity sign) =>
            m_Attractiveness.TryGetAreaScore(sign, out SkiResortAttractivenessSystem.AreaScoreView v) && AreaOutOfHours(in v);

        /// <summary>The sunset rule's facts on a row, whether it has a score result or not.</summary>
        private void SetDaylight(ref ResortLiveStats live)
        {
            double close = Daylight.DayClose;
            live.Dark = Daylight.Phase != DarkPhase.Day;
            live.UnlitOpenMin = close > 0.0 ? (int)math.floor(DaylightRules.DayOpenHour(Daylight.Today) * 60.0) : -1;
            live.UnlitCloseMin = close > 0.0 ? (int)math.floor(close * 60.0) : -1;
        }

        private SkiDaylightSystem m_Daylight;
        private SkiDaylightSystem Daylight => m_Daylight ??= World.GetOrCreateSystemManaged<SkiDaylightSystem>();
        private SkiRiderSystem Riders => m_Riders ?? (m_Riders = World.GetExistingSystemManaged<SkiRiderSystem>());

        // The skiers' feed per base station (the LiftNoRiders problem row). Unknown (0) until the carrier system exists.
        private SkiCarrierSystem m_Carriers;

        private byte FeedOf(Entity baseStation)
        {
            // a lift closed for the season has no rider problem (the lift row gate, SkiResortHubUISystem.Riders FeedOf): without it
            // the band reads "reached only from lifts without riders" in July and October. SeasonClosedStation answers by the season
            // dates until the charge system knows the area's state, so a paused summer load shows no such row either
            if (Riders != null && Riders.SeasonClosedStation(baseStation))
                return (byte)LiftFeed.Unknown;
            if (m_Carriers == null)
                m_Carriers = World.GetExistingSystemManaged<SkiCarrierSystem>();
            return m_Carriers != null ? m_Carriers.FeedOf(baseStation) : (byte)0;
        }
        private SkiLodgeParkingSystem m_LodgeParking; // DUMP only
        // The prefab catalog's views (lodge rows for the building walk, fetched once with no per-building delegate, and station rows for
        // the per-row stub tip).
        private SkiPrefabCatalogSystem m_PrefabCatalog;
        // The tram shuttle mover, resolved at each load with GetExistingSystemManaged like m_SkiDays (creation order stays Mod.cs's).
        // null = not registered: a Shuttle row reads state 1, capacity / ride -1, chairs 0.
        private TramShuttleSystem m_Tram;

        private EntityQuery m_BuildingQuery;     // {Building, PrefabRef, Transform} None {Temp, Deleted}
        private EntityQuery m_ProviderQuery;     // AttractivenessProvider None {Temp, Deleted} (TourismSystem.cs:241)
        private EntityQuery m_EconomyQuery;      // EconomyParameterData singleton

        // Lookups for the vanilla upkeep helpers (registered in OnCreate, Update(this) per rebuild).
        private BufferLookup<ServiceUpkeepData> m_ServiceUpkeepLookup;
        private BufferLookup<InstalledUpgrade> m_InstalledUpgradeLookup;
        private ComponentLookup<PrefabRef> m_PrefabRefLookup;
        private ComponentLookup<ServiceUsage> m_ServiceUsageLookup;
        private BufferLookup<Employee> m_EmployeeLookup;
        // The scoped index (r249): the signs from the ownership sign cache, the lodges from the attractiveness system's park scope, their road
        // edges through a read-only lookup (no wait on the Building writers). The city walk stays as the fallback (BuildIndexWalk).
        private ComponentLookup<Building> m_BuildingRO;
        private readonly List<Entity> m_ScopeSigns = new List<Entity>(4);
        private readonly List<float2> m_ScopeSignXz = new List<float2>(4);
        private readonly List<Entity> m_ScopeLodges = new List<Entity>(8);
        private bool m_IndexScoped;          // the last BuildIndex read the scope (false: it walked the city)
        private int m_IndexWalks, m_IndexScopes;   // this load (DUMP, the [cost] line)
        // S_all and our providers from a Burst job (StatsProviderSumBurst), scheduled one frame before the rebuild on the provider query's own
        // dependency (its writers only, not the system's every type), read when it finished (ProviderStep). m_JobIndex: our signs and lodges
        // at the schedule -> slot in m_JobValues (int.MinValue = no provider). m_JobSum[0] = S_all, summed in the walk's chunk order.
        private EntityTypeHandle m_EntityHandle;
        private ComponentTypeHandle<AttractivenessProvider> m_ProviderHandle;
        private NativeParallelHashMap<Entity, int> m_JobIndex;
        private NativeList<int> m_JobValues;
        private NativeArray<double> m_JobSum;
        private JobHandle m_ProviderJob;
        private bool m_ProviderJobLive;      // scheduled, not yet taken
        private bool m_ProviderFresh;        // taken for the rebuild that comes next
        private int m_ProviderFrames;        // frames the held rebuild waited for the job (StatsWarmRules.ProviderNext)
        private int m_ProvidersFromJob, m_ProvidersWalked;   // rebuilds this load (DUMP, the [cost] line)
        private string m_ProvidersHow = "-"; // the last rebuild's source of S_all, for the section text
        private int m_ProviderChecks, m_ProviderCheckDiffs;   // diagnostics: the job's sums against a managed walk

        // Published rows (swapped with scratch lists on rebuild).
        private List<ResortStats> m_Resorts = new List<ResortStats>(4);
        private List<ResortLiveStats> m_ResortLive = new List<ResortLiveStats>(4);
        private List<RunStats> m_Runs = new List<RunStats>(32);
        private List<RunLiveStats> m_RunLive = new List<RunLiveStats>(32);
        private List<LiftStats> m_Lifts = new List<LiftStats>(8);
        private List<ProblemStats> m_Problems = new List<ProblemStats>(8);
        private List<ResortStats> m_ResortsNext = new List<ResortStats>(4);
        private List<ResortLiveStats> m_ResortLiveNext = new List<ResortLiveStats>(4);
        private List<RunStats> m_RunsNext = new List<RunStats>(32);
        private List<RunLiveStats> m_RunLiveNext = new List<RunLiveStats>(32);
        private List<LiftStats> m_LiftsNext = new List<LiftStats>(8);
        // The long-line hysteresis per base station (LiftRiderRules.LongLineStep), memory only: stepped at each rebuild, the lifts that no
        // longer exist dropped when the next map replaces it. Main thread.
        private Dictionary<Entity, LiftRiderRules.LongLineState> m_LongLine = new Dictionary<Entity, LiftRiderRules.LongLineState>();
        private Dictionary<Entity, LiftRiderRules.LongLineState> m_LongLineNext = new Dictionary<Entity, LiftRiderRules.LongLineState>();
        private List<ProblemStats> m_ProblemsNext = new List<ProblemStats>(8);

        // Rebuild scratch (cleared, never shrunk).
        private readonly SkiResortIndex m_Index = new SkiResortIndex();
        private readonly List<Entity> m_SignEntities = new List<Entity>(4);       // index order
        private readonly List<float2> m_SignXz = new List<float2>(4);             // aligned: where each stands (FallbackOrdinals)
        private readonly List<Entity> m_SignPrefabs = new List<Entity>(4);        // parallel
        private readonly List<Entity> m_LodgeEntities = new List<Entity>(4); // every live lodge building
        private readonly Dictionary<Entity, int> m_LodgeResort = new Dictionary<Entity, int>(); // lodge -> resort index
        private readonly HashSet<Entity> m_LodgeActive = new HashSet<Entity>();                    // listed and not Inactive
        private readonly List<Entity> m_TopLevel = new List<Entity>(8); // CopyTopLevelLinks, per rebuild (CollectLodges)
        private readonly List<Entity> m_TopLevelSigns = new List<Entity>(8); // the building's sign, Entity.Null = not linked
        // Merged buildings in an area (MergeRules.InArea) -> tier: lodges of that tier in the counts and the ladder. Never their own cost or jobs.
        private readonly Dictionary<Entity, int> m_MergedTierOf = new Dictionary<Entity, int>();
        private readonly List<SkiResortAttractivenessSystem.MergedView> m_MergedViews = new List<SkiResortAttractivenessSystem.MergedView>(4);
        private readonly HashSet<Entity> m_NoRoad = new HashSet<Entity>(); // signs / lodges, m_RoadEdge Null
        private readonly Dictionary<Entity, int> m_ProviderOf = new Dictionary<Entity, int>(); // our signs / lodges -> a
        private readonly HashSet<Entity> m_Ours = new HashSet<Entity>();
        private readonly List<SkiResortAggregate.RunIn> m_RunIn = new List<SkiResortAggregate.RunIn>(32);
        private readonly List<SkiResortAggregate.LiftIn> m_LiftIn = new List<SkiResortAggregate.LiftIn>(8);
        private readonly List<SkiResortAggregate.LodgeIn> m_LodgeIn = new List<SkiResortAggregate.LodgeIn>(4);
        private SkiResortAggregate.Agg[] m_Agg = new SkiResortAggregate.Agg[4];
        private AreaWork[] m_Work = new AreaWork[4];                                             // grown with m_Agg
        private readonly List<LiftCensus.Row> m_CensusRows = new List<LiftCensus.Row>(8);
        private readonly List<Entity> m_RowBase = new List<Entity>(8), m_RowTop = new List<Entity>(8);   // per m_LiftsNext row, for its name
        private readonly List<HubRules.LoneStationRow> m_LonePairIn = new List<HubRules.LoneStationRow>(8);
        private readonly List<int> m_LonePairTop = new List<int>(8);
        private LiftNumberSystem m_LiftNumbers;
        private readonly List<int> m_LiftOrder = new List<int>(8);
        private readonly List<int> m_LiftOrdinals = new List<int>(8);
        private readonly Dictionary<Entity, int> m_BaseUse = new Dictionary<Entity, int>();
        private readonly Dictionary<Entity, int> m_TopUse = new Dictionary<Entity, int>();
        private readonly List<string> m_SignCustomNames = new List<string>(4);
        private readonly List<int> m_SignFallbackN = new List<int>(4);
        private readonly HashSet<string> m_NameScratch = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<Efficiency> m_EfficiencyScratch = new List<Efficiency>(8); // the DUMP's factor list
        private float[] m_EfficiencyValues = new float[8];                                       // DUMP: SignEfficiency input
        private readonly List<float3> m_RunTops = new List<float3>(32);
        // the lift row's trail count (RunsServed): run tops that take skiers, without an old run frozen while the conversion waits
        private readonly List<float3> m_ReachTops = new List<float3>(32);
        private TrailSystem m_FrozenTrails;   // TrailSystem.IsFrozenArea (resolved in OnCreate)
        // The run-link inputs and results of AssignServedLifts (LiftServedRule.AssignLinked, the same call as the attraction path).
        private readonly List<float2[]> m_RunOutlines = new List<float2[]>(32);
        private readonly List<float[]> m_RunHeights = new List<float[]>(32);
        private readonly List<int> m_RunAreas = new List<int>(32);
        private readonly LiftServedRule.RunLinks m_RunLinks = new LiftServedRule.RunLinks();
        private readonly List<int> m_ServedRoot = new List<int>(32);
        private readonly List<int> m_ServedVia = new List<int>(32);
        private readonly List<LiftServedRule.Lift> m_ServeLifts = new List<LiftServedRule.Lift>(8);
        private readonly List<LiftServedRule.Chord> m_Chords = new List<LiftServedRule.Chord>(64);
        private readonly List<int> m_ServingLift = new List<int>(32);
        private readonly List<float> m_ServingDistance = new List<float>(32);
        private readonly List<int> m_ServedCount = new List<int>(8);
        private readonly List<int> m_InReachCount = new List<int>(8);   // per serve lift, LiftServedRule.CountInReach (the row's RunsServed)
        private readonly List<bool> m_TrackRuns = new List<bool>(32); // per run row, RunKindRules.IsCatTrackLink (the cat track mask)
        private readonly List<Efficiency> m_FactorScratch = new List<Efficiency>(8);
        private readonly List<HubProblemFactor> m_PFactors = new List<HubProblemFactor>(8);
        private readonly List<HubProblemLift> m_PLifts = new List<HubProblemLift>(8);
        private readonly List<int> m_PLiftRows = new List<int>(8);
        private readonly List<HubProblem> m_POut = new List<HubProblem>(16);
        // Reused scratch (no per-recompute allocation).
        private readonly List<int> m_CensusResort = new List<int>(8);                              // census row → resort (−1 Not linked)
        private readonly List<LiftServedRule.Lift> m_AreaServeLifts = new List<LiftServedRule.Lift>(8);   // one area's lifts
        private readonly List<Entity> m_DepotScratch = new List<Entity>(1);
        private readonly List<SkiResortAttractivenessSystem.LodgeInfo> m_LodgeInfo =
            new List<SkiResortAttractivenessSystem.LodgeInfo>(4);                                 // seam S5, one area's active lodges
        private readonly List<SkiResortScore.LodgeInput> m_LadderLodges = new List<SkiResortScore.LodgeInput>(4);   // IfLodgesOn
        private readonly Dictionary<Entity, int> m_BudgetOf = new Dictionary<Entity, int>();    // service prefab → budget %, per rebuild
        private Func<int, string> m_ResortDefaultFormat;                                         // cached delegate (no per-rebuild allocation)
        private NativeList<ServiceUpkeepData> m_UpkeepScratchList;   // Persistent, created on first use, disposed in OnDestroy
        private readonly Dictionary<int, string> m_ResortNameCache = new Dictionary<int, string>();
        private readonly Dictionary<int, string> m_LiftNameCache = new Dictionary<int, string>();
        private string m_ResortTemplate, m_LiftTemplate, m_UnlinkedName;
        private readonly Stopwatch m_Timer = new Stopwatch();
        private static readonly Func<int, int> s_TargetTourists = TourismSystem.GetTargetTourists;

        /// <summary>Per-area work of one rebuild. Index = resort row (signs, then Not linked).</summary>
        private struct AreaWork
        {
            public HubSnowSums Snow;
            public int RunsOpen, RunsPartly, LodgesActive, CompleteLifts;
            public int HazardClosed, HazardDebris;   // trails shut for danger / debris (HazardReason 2 / 3), the problem list's counts
            public int RunsClosed, LiftsClosed;      // open trails closed now, complete lifts that take no riders now
            public int RunsUnlit;                    // open trails without lights, not in RunsClosed: the dark closes them
            public int CatTracksOpen, CatTracksPartly, CatTracksClosed, CatTracksUnlit;   // the cat tracks in the four counts above
            public int CatTracksUnserved, CatTracksFlat;                                  // the cat tracks in the score's RunsUnserved and RunsFlat
            public int LodgesClosedByResort;   // inactive lodges the resort closed for the off-season (OffSeasonStaffSystem.IsClosedByResort)
            public double RunsValueFull;
            public float TopM;                 // −∞ = none
            public bool AnyGunRun;             // a bound snowmaking or night run
            public bool AnyGunOn; // a bound snowmaking or night run with gun-gated texels at the last mask pass
            public float CostGrooming, CostSnowmaking, CostLights, CostCatTracks; // per month, float sums
            public float HaNatural, HaGroomed, HaSnowmaking, HaLit, HaCatTracks;
            public float Capacity; public bool AnyCapacity;
            public float Rated; public bool AnyRated;
            // Building.m_RoadEdge Null on the sign. The area's lodges with a Null edge and the one with the lowest (Index, Version):
            // LodgeNoRoad's subject, stable across chunk order.
            public bool SignNoRoad; public int LodgesNoRoad; public Entity LodgeNoRoad;
            // Active lodges whose row counts more summit-served (MuSummit > Mu) and that are not (LodgeInfo.SummitServed false), and the
            // lowest such lodge (the problem's subject).
            public int SummitNotServed; public Entity SummitNotServedLodge;
            // The attraction with every one of them summit-served, the raw what-if (-1 = none). Build keeps it only above the attraction
            public int IfSummitServed;
            // The attraction chapter's view of the area (BuildResortRows, reused by BuildProblems).
            public bool HasResult;
            public SkiResortAttractivenessSystem.AreaScoreView View;
            // SkiDaySystem's view of the area (BuildResortRows, reused by BuildProblems).
            public bool HasSkiDays;
            public SkiDayAreaView SkiDays;
        }

        // Per-load state.
        private bool m_Armed;
        private bool m_Disabled;
        private ErrorLatch m_Error;
        private bool m_WasDemanded;
        private string m_RebuildRequest;
        private string m_PendingWhy;
        private bool m_IndexBuilt;
        private int m_IndexBuildingCount = -1;
        private int m_SigCatalog = int.MinValue, m_SigCensus = int.MinValue, m_SigLoops = int.MinValue,
            m_SigAttract = int.MinValue, m_SigTexels = int.MinValue, m_SigSnow = int.MinValue, m_SigGuns = int.MinValue, m_SigGuests = int.MinValue,
            m_SigCharge = int.MinValue, m_SigSkiDays = int.MinValue, m_SigHazard = int.MinValue, m_SigTrails = int.MinValue, m_SigParks = int.MinValue;
        // Both ski-day settings 0 (set once per rebuild in BuildResortRows, read by BuildProblems). The Efficiency row's hysteresis
        // state: the signs whose band showed the row on the last build (m_EffRowOn) and the ones of this build (m_EffRowOnNext, copied
        // after the loop: readonly, no swap).
        private bool m_SkiDaysOff;
        private readonly HashSet<Entity> m_EffRowOn = new HashSet<Entity>();
        private readonly HashSet<Entity> m_EffRowOnNext = new HashSet<Entity>();
        private float m_NextHeartbeat, m_LastRebuildTime = float.NegativeInfinity;
        // sim-02 quiet window: the catalog / census revisions seen last frame, when one last moved, when the pending rebuild was first due
        private int m_SeenCatalog = int.MinValue, m_SeenCensus = int.MinValue;
        private float m_LastInputMove = float.NegativeInfinity, m_PendingSince = float.NegativeInfinity;
        private ulong m_HashResorts, m_HashResortLive, m_HashRuns, m_HashRunLive, m_HashLifts, m_HashProblems;
        // The rebuild log (LogRebuild). Change lines through m_ChangeLog. The rest counted into one quiet summary per QuietSummaryS.
        private readonly FoldedLog m_ChangeLog = new FoldedLog("Stats [rebuild] ", "count or problem change(s)", Tuning.LogWindowS,
            w => $"{w.Range(0, "F2")} ms");
        private ulong m_LoggedKey;
        private bool m_KeyLogged;
        private int m_QuietRebuilds;
        private float m_QuietStart;
        private double m_QuietSumMs, m_QuietMaxMs;
        private readonly int[] m_QuietWhy = new int[s_QuietReasons.Length + 1];   // last slot: any other reason
        private readonly int[] m_QuietMoved = new int[6];                          // s_ArrayNames order
        private static readonly string[] s_ArrayNames = { "resorts", "resortLive", "runs", "runLive", "lifts", "problems" };
        private bool m_DaysPerYearLogged;
        private uint m_LoadFrameIndex;
        private bool m_ProblemsLogged, m_CostLogged, m_SlowLogged, m_BudgetWarned;
        private int m_CostRebuilds;
        private double m_CostSumMs, m_CostMaxMs, m_ServeSumMs, m_ProblemsSumMs;
        private double m_LastServeMs, m_LastProblemsMs;

        /// <summary>Set by SkiResortHubUISystem every frame.</summary>
        public bool Demand;

        /// <summary>The hub is closed and only a card beside the game's panel asks (it needs names): at most one rebuild a second.</summary>
        public bool NamesOnly;

        public int ResortsRevision { get; private set; }

        /// <summary>the signs by position, as this pass resolved every lift's area (the hub's plan sheet area, HubRules.PlanSheetShown).</summary>
        internal SkiResortIndex SignIndex => m_Index;
        public int ResortLiveRevision { get; private set; }
        public int RunsRevision { get; private set; }
        public int RunLiveRevision { get; private set; }
        public int LiftsRevision { get; private set; }
        public int ProblemsRevision { get; private set; }

        /// <summary>Signs in stable (Index, Version) order, then the Not linked row (always last,
        /// always present once a rebuild ran). The live rows have the same order and count.</summary>
        public int ResortCount => m_Resorts.Count;
        public ResortStats GetResort(int i) => m_Resorts[i];
        /// <summary>The first row of the sign (Entity.Null finds the Not linked row) and its index; false and -1 when there is none.</summary>
        public bool TryGetResort(Entity sign, out ResortStats row, out int index)
        {
            for (int i = 0; i < m_Resorts.Count; i++)
                if (m_Resorts[i].Sign == sign)
                {
                    row = m_Resorts[i];
                    index = i;
                    return true;
                }
            row = default;
            index = -1;
            return false;
        }
        public bool TryGetResort(Entity sign, out ResortStats row) => TryGetResort(sign, out row, out _);
        /// <summary>The area is closed for the summer (its live row's Summer). false for an unknown area.</summary>
        internal bool SummerOf(Entity sign)
        {
            for (int i = 0; i < m_ResortLive.Count; i++)
                if (m_ResortLive[i].Sign == sign)
                    return m_ResortLive[i].Summer;
            return false;
        }

        public int ResortLiveCount => m_ResortLive.Count;
        public ResortLiveStats GetResortLive(int i) => m_ResortLive[i];
        public int RunCount => m_Runs.Count;
        public RunStats GetRun(int i) => m_Runs[i];
        public int RunLiveCount => m_RunLive.Count;
        public RunLiveStats GetRunLive(int i) => m_RunLive[i];
        public int LiftCount => m_Lifts.Count;
        public LiftStats GetLift(int i) => m_Lifts[i];
        public int ProblemCount => m_Problems.Count;
        public ProblemStats GetProblem(int i) => m_Problems[i];
        public CityStats City { get; private set; }

        // Dev tab / DUMP.
        public string LastRebuildWhy = "-";
        public float LastRebuildMs, MaxRebuildMs;
        public long Rebuilds;
        public bool IsArmed => m_Armed;
        public bool IsDisabled => m_Disabled;

        /// <summary>Rebuild on the next OnUpdate even while nobody listens (dev tab, DUMP, a hub
        /// rename). Logged.</summary>
        public void RequestRebuild(string why)
        {
            m_RebuildRequest = why;
        }

        /// <summary>THE lift / station resort rule: the nearest live sign within SkiRunOwnershipSystem.TetherMeters of
        /// <paramref name="xz"/>. Rebuilds the sign index on the spot when it was not built this load or the building count moved since.
        /// Event time only (world selection, lodge launch): the stale check is a chunk count. Main thread.</summary>
        internal bool TryResolveResort(float2 xz, out Entity sign)
        {
            sign = Entity.Null;
            if (m_Disabled || !m_Armed || !m_Ownership.PrefabSetsReady)
                return false;
            try
            {
                if (!m_IndexBuilt || m_BuildingQuery.CalculateEntityCount() != m_IndexBuildingCount)
                    BuildIndex();
                if (!m_Index.TryResolve(xz, SkiRunOwnershipSystem.TetherMeters, out EntityRef r, out float _))
                    return false;
                sign = ToEntity(r);
                return true;
            }
            catch (Exception e)
            {
                HandleException(e, "TryResolveResort");
                return false;
            }
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Catalog = World.GetOrCreateSystemManaged<SkiRunCatalogSystem>();
            m_RunProps = World.GetOrCreateSystemManaged<SkiRunPropSystem>();
            m_Ownership = World.GetOrCreateSystemManaged<SkiRunOwnershipSystem>();
            m_LiftNumbers = World.GetOrCreateSystemManaged<LiftNumberSystem>();
            m_Attractiveness = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_RunLinks.Peer = m_Attractiveness.RunLinks;   // the same catalog arrays: a pair one graph tested, the other takes
            m_Attractiveness.RunLinks.Peer = m_RunLinks;
            m_MountainJobs = World.GetOrCreateSystemManaged<MountainJobsSystem>();
            m_OffSeason = World.GetOrCreateSystemManaged<OffSeasonStaffSystem>();
            m_Seasons = World.GetOrCreateSystemManaged<SkiSeasonSystem>();
            m_Injection = World.GetOrCreateSystemManaged<SkiSnowInjectionSystem>();
            m_Census = World.GetOrCreateSystemManaged<LiftCensusSystem>();
            m_Mid = World.GetOrCreateSystemManaged<MidStationSystem>();
            m_ChairPin = World.GetOrCreateSystemManaged<ChairPinSystem>();
            m_NameSystem = World.GetOrCreateSystemManaged<NameSystem>();
            m_CitySystem = World.GetOrCreateSystemManaged<CitySystem>();
            m_SnowLine = World.GetOrCreateSystemManaged<SnowLineSystem>();
            m_SnowReport = World.GetOrCreateSystemManaged<SkiSnowReportSystem>();
            m_TimeSystem = World.GetOrCreateSystemManaged<TimeSystem>();
            m_ClimateSystem = World.GetOrCreateSystemManaged<ClimateSystem>();
            m_ReachCensus = World.GetOrCreateSystemManaged<SkiReachCensusSystem>();
            m_CityStatistics = World.GetOrCreateSystemManaged<CityStatisticsSystem>();
            m_ResourceSystem = World.GetOrCreateSystemManaged<ResourceSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_GuestCounter = World.GetOrCreateSystemManaged<SkiGuestCounterSystem>();
            m_LiftCharge = World.GetOrCreateSystemManaged<SkiLiftChargeSystem>();
            m_BusCharge = World.GetOrCreateSystemManaged<SkiBusChargeSystem>();
            m_Merge = World.GetOrCreateSystemManaged<SkiMergeSystem>();
            m_Hotels = World.GetOrCreateSystemManaged<SkiHotelSystem>();
            m_Operations = World.GetOrCreateSystemManaged<SkiOperationsSystem>();
            m_Bonus = World.GetOrCreateSystemManaged<ResortTourismBonusSystem>();
            m_DistrictCheck = World.GetOrCreateSystemManaged<LeisureDistrictCheckSystem>();
            m_LiftTicket = World.GetOrCreateSystemManaged<SkiLiftTicketSystem>();
            m_CityServiceBudget = World.GetOrCreateSystemManaged<CityServiceBudgetSystem>();
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_FrozenTrails = World.GetOrCreateSystemManaged<TrailSystem>();

            m_BuildingQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Building>(),
                    // The walk keeps only signs and lodges. Every one of them carries Game.Buildings.Park (Game.Prefabs/Park.cs archetype, the
                    // attractiveness system finds both sets through its Park query). Checked on the prefab JSON mirror for all 5 LodgeDefs prefabs +
                    // the sign.
                    ComponentType.ReadOnly<Game.Buildings.Park>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                    ComponentType.ReadOnly<Game.Objects.Transform>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Temp>(),
                    ComponentType.ReadOnly<Deleted>(),
                },
            });
            // Exactly TourismSystem's provider set (TourismSystem.cs:241), read-only here.
            m_ProviderQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<AttractivenessProvider>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            m_EconomyQuery = GetEntityQuery(ComponentType.ReadOnly<EconomyParameterData>());

            m_ServiceUpkeepLookup = GetBufferLookup<ServiceUpkeepData>(isReadOnly: true);
            m_InstalledUpgradeLookup = GetBufferLookup<InstalledUpgrade>(isReadOnly: true);
            m_PrefabRefLookup = GetComponentLookup<PrefabRef>(isReadOnly: true);
            m_ServiceUsageLookup = GetComponentLookup<ServiceUsage>(isReadOnly: true);
            m_EmployeeLookup = GetBufferLookup<Employee>(isReadOnly: true);
            m_BuildingRO = GetComponentLookup<Building>(isReadOnly: true);
            m_EntityHandle = GetEntityTypeHandle();
            m_ProviderHandle = GetComponentTypeHandle<AttractivenessProvider>(isReadOnly: true);
            m_JobIndex = new NativeParallelHashMap<Entity, int>(32, Allocator.Persistent);
            m_JobValues = new NativeList<int>(32, Allocator.Persistent);
            m_JobSum = new NativeArray<double>(1, Allocator.Persistent);
            JobChunkExtensions.EarlyJobInit<StatsProviderSumBurst.SumJob>();
            m_ResortDefaultFormat = ResortDefault;

            Mod.Log.Info($"{nameof(SkiResortStatsSystem)} created");
        }

        /// <summary>Quit to desktop raises no onGamePreload. The rebuild log is written here (LogWindow.cs header). At quit it is written only when it
        /// holds a count or problem change: the quit disposes the mods before the world (m_ModManager?.Dispose() then DestroyWorld(),
        /// GameManager.cs:792-793). So after Mod.OnDispose the quiet summary of no-change rebuilds is dropped. A pending change
        /// fold (a real change) is still written. Teardown never throws.</summary>
        protected override void OnDestroy()
        {
            try
            {
                float now = UnityEngine.Time.realtimeSinceStartup;
                if (!Mod.Disposed)
                    FlushRebuildLog(now);
                else
                    m_ChangeLog.Flush();
            }
            catch (Exception)
            {
                // nothing left to report to
            }
            if (m_UpkeepScratchList.IsCreated)
                m_UpkeepScratchList.Dispose();
            m_ProviderJob.Complete();   // our own read job, before its containers are freed
            m_ProviderJobLive = m_ProviderFresh = false;
            if (m_JobIndex.IsCreated)
                m_JobIndex.Dispose();
            if (m_JobValues.IsCreated)
                m_JobValues.Dispose();
            if (m_JobSum.IsCreated)
                m_JobSum.Dispose();
            base.OnDestroy();
        }

        /// <summary>The first rebuild of a process is slow (first-use compile): the rebuild's and the
        /// day ledger's call tree, compiled on a worker (SkiWarmUp) at the first Game-mode preload. The [warm] line needs diagnostics.</summary>
        private static readonly WarmWalk s_Warm =
            new WarmWalk("Stats [warm]: the rebuild and the day ledger", typeof(SkiResortStatsSystem), typeof(SkiResortDaySystem));

        /// <summary>A load: write what the rebuild log holds before OnGameLoadingComplete resets it.</summary>
        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            if (mode == GameMode.Game)
                s_Warm.Start();
            m_ProviderJob.Complete();   // a job of the last city (its entities are about to go): drained, never read
            m_ProviderJobLive = m_ProviderFresh = false;
            try
            {
                FlushRebuildLog(UnityEngine.Time.realtimeSinceStartup);
            }
            catch (Exception e)
            {
                Mod.Log.Warn($"Stats [rebuild]: folded lines could not be written before the load ({e.GetType().Name}: " +
                             $"{e.Message}) — non-fatal");
            }
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);

            m_Armed = false;
            m_Disabled = false;
            m_WasDemanded = false;
            m_RebuildRequest = null;
            m_PendingWhy = null;
            m_HeldWhy = null;
            m_HeldRequested = false;
            m_WarmStep = 0;
            m_WarmLooseMs = m_WarmLinksMs = -1.0;
            m_LinksWarmThisLoad = false;
            m_WarmLinksTask = null;   // a worker of the last city finishes on its own graph; nothing reads it
            m_WarmLinks = null;
            m_IndexBuilt = false;
            m_IndexBuildingCount = -1;
            m_Index.Clear();
            m_IndexScoped = false;
            m_IndexWalks = m_IndexScopes = 0;
            m_ProviderJob.Complete();   // drained at the preload already; a no-op here
            m_ProviderJobLive = m_ProviderFresh = false;
            m_ProviderFrames = 0;
            m_ProvidersFromJob = m_ProvidersWalked = 0;
            m_ProvidersHow = "-";
            m_ProviderChecks = m_ProviderCheckDiffs = 0;
            m_SigCatalog = m_SigCensus = m_SigLoops = m_SigAttract = m_SigTexels = int.MinValue;
            m_SigSnow = m_SigGuns = m_SigGuests = m_SigCharge = m_SigSkiDays = m_SigHazard = m_SigTrails = m_SigParks = int.MinValue;
            // The ski-day systems of this world (null-safe) and a fresh efficiency-row state.
            m_SkiDays = World.GetExistingSystemManaged<SkiDaySystem>();
            m_LodgeParking = World.GetExistingSystemManaged<SkiLodgeParkingSystem>();
            m_Tram = World.GetExistingSystemManaged<TramShuttleSystem>();
            m_SkiDaysOff = false;
            m_EffRowOn.Clear();
            m_EffRowOnNext.Clear();
            m_NextHeartbeat = 0f;
            m_LastRebuildTime = float.NegativeInfinity;
            m_SeenCatalog = m_SeenCensus = int.MinValue;
            m_LastInputMove = m_PendingSince = float.NegativeInfinity;
            m_HashResorts = m_HashResortLive = m_HashRuns = m_HashRunLive = m_HashLifts = m_HashProblems = 0;
            m_ChangeLog.Reset();          // OnGamePreload wrote what it held
            m_KeyLogged = false;
            m_LoggedKey = 0;
            m_QuietRebuilds = 0;
            m_DaysPerYearLogged = false;
            m_ProblemsLogged = m_CostLogged = m_SlowLogged = m_BudgetWarned = false;
            m_FirstCostLogged = false;
            m_ProblemsLine = null;
            m_CostRebuilds = 0;
            m_CostSumMs = m_CostMaxMs = m_ServeSumMs = m_ProblemsSumMs = 0.0;
            m_LastServeMs = m_LastProblemsMs = 0.0;
            m_Resorts.Clear();
            m_ResortLive.Clear();
            m_Runs.Clear();
            m_RunLive.Clear();
            m_Lifts.Clear();
            m_Problems.Clear();
            m_ResortNameCache.Clear();
            m_LiftNameCache.Clear();
            m_ResortTemplate = m_LiftTemplate = m_UnlinkedName = null;
            City = default;
            // The previous city's rows are gone: every reader re-reads.
            ResortsRevision++;
            ResortLiveRevision++;
            RunsRevision++;
            RunLiveRevision++;
            LiftsRevision++;
            ProblemsRevision++;
            LastRebuildWhy = "-";
            LastRebuildMs = 0f;
            MaxRebuildMs = 0f;
            Rebuilds = 0;
            Demand = false;
            m_LoadFrameIndex = m_Simulation.frameIndex;   // the counted month fraction (ch5 §5.5)

            if (mode != GameMode.Game)
                return;

            m_Armed = true;
            int providers = m_ProviderQuery.CalculateEntityCount();
            SkiLog.Armed("Stats [arm]", "Stats [arm] — the hub's rows: tram mover " + (m_Tram != null ? "registered" : "NOT registered (Shuttle rows: state 1, capacity and ride −1, chairs 0)") +
                         ", Shuttle ride " + (HubRules.ShuttleRideIncludesDwell ? "includes" : "excludes") + " dwell; ski days " +
                         (m_SkiDays != null ? "present" : "absent") + $"; TetherMeters={SkiRunOwnershipSystem.TetherMeters:F0} " +
                         $"MinRebuildIntervalS={Tuning.MinRebuildIntervalS} QuietS={Tuning.QuietS} MaxDeferS={Tuning.MaxDeferS} " +
                         $"HeartbeatS={Tuning.HeartbeatS} LogWindowS={Tuning.LogWindowS} (one folded line per window) QuietSummaryS={Tuning.QuietSummaryS} StubTipLocalZ={StationAlign.StubTipLocalZ}; " +
                         $"daysPerYear {m_TimeSystem.daysPerYear} (1 until TimeSystem's first sim update; a later line reports it); {providers} " +
                         "attractiveness provider(s) at load; rebuilds only while a panel binding is observed");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiResortStatsSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            try
            {
                if (m_Disabled || !m_Armed)
                    return;
                bool demand = Demand;
                if (!demand && m_RebuildRequest == null && m_HeldWhy == null)
                {
                    if (m_WasDemanded) // the hub just closed: write what the rebuild log holds (once)
                        FlushRebuildLog(UnityEngine.Time.realtimeSinceStartup);
                    m_WasDemanded = false;
                    return;   // the hub is closed: nothing per frame
                }
                GameManager gm = GameManager.instance;
                if (gm == null || gm.isGameLoading)
                    return;

                float now = UnityEngine.Time.realtimeSinceStartup;
                string why = m_RebuildRequest;
                bool requested = why != null;
                m_RebuildRequest = null;
                if (m_HeldWhy != null)
                {
                    why = m_HeldWhy;   // the held rebuild also answers a request made while it waited
                    requested |= m_HeldRequested;
                }
                if (why == null && demand && !m_WasDemanded)
                    why = WhyHubOpened;
                m_WasDemanded = demand;

                // A trail edit (park on / off, Close, signs, features, rename, draw, delete, undo: each one discrete TrailSystem.Version step)
                // rebuilds at once, not at the heartbeat: the hub row shows what the click did (its park Edit appears) within a frame or two.
                if (why == null && !NamesOnly && StatsWarmRules.TrailEditNow(m_FrozenTrails.Version, m_SigTrails, now, m_LastRebuildTime))
                    why = WhyTrailEdit;
                if (why == null)
                {
                    // Change signature: field reads only. No allocation. No building count.
                    string sig = null;
                    if (m_Catalog.Revision != m_SigCatalog)
                        sig = WhyCatalog;
                    else if (m_Census.Revision != m_SigCensus)
                        sig = WhyCensus;
                    else if (m_ChairPin.LoopGeneration != m_SigLoops)
                        sig = WhyLoops;
                    else if (m_Attractiveness.Generation != m_SigAttract)
                        sig = WhyAttract;
                    else if (m_Injection.RunTexelGeneration != m_SigTexels)
                        sig = WhyTexels;
                    else if (m_Injection.RunSnowGeneration != m_SigSnow)
                        sig = WhySnow;
                    else if (m_Injection.GunGeneration != m_SigGuns)
                        sig = WhySnow; // a run's guns started or stopped (RunLive.gunWhy)
                    else if (m_GuestCounter.Revision != m_SigGuests)
                        sig = WhyGuests;
                    else if (m_LiftCharge.Revision != m_SigCharge)
                        sig = WhyCharge;
                    else if (m_SkiDays != null && m_SkiDays.Revision != m_SigSkiDays)
                        sig = WhySkiDays; // moves at most once per SkiDaySystem pass
                    else if (SkiHazardSystem.HubVersion != m_SigHazard)
                        sig = WhyHazard; // a trail's reason, an area's danger word or coverage, the switch
                    else if ((ParkFeatureSystem.Current?.Revision ?? 0) != m_SigParks)
                        sig = WhyTrailEdit; // the features stand some frames after the edit; a paused city has no heartbeat that counts them
                    if (sig != null && m_PendingWhy == null)
                    {
                        m_PendingWhy = sig;
                        m_PendingSince = now;
                    }
                    // The catalog and the census move on every edit of a drag or a planner build: wait for one quiet interval
                    int catRev = m_Catalog.Revision, censusRev = m_Census.Revision;
                    if (catRev != m_SeenCatalog || censusRev != m_SeenCensus)
                    {
                        m_SeenCatalog = catRev;
                        m_SeenCensus = censusRev;
                        m_LastInputMove = now;
                    }
                    bool quiet = now - m_LastInputMove >= Tuning.QuietS || now - m_PendingSince >= Tuning.MaxDeferS;
                    if (m_PendingWhy != null && quiet && now - m_LastRebuildTime >= (NamesOnly ? Tuning.NamesRebuildIntervalS : Tuning.MinRebuildIntervalS))
                        why = m_PendingWhy;
                    else if (now >= m_NextHeartbeat)
                    {
                        // Paused with nothing moved, the heartbeat skips its rebuild (it walked every park and provider of the city)
                        if (StatsWarmRules.HeartbeatRebuilds(m_Simulation.selectedSpeed == 0f, WorldSig(), m_WorldSigAtRebuild))
                            why = WhyHeartbeat;
                        else
                        {
                            m_NextHeartbeat = now + Tuning.HeartbeatS;
                            m_PausedHeartbeatsSkipped++;
                        }
                    }
                }
                if (why == null)
                    return;
                if (WarmStep(why, requested))
                    return;
                if (ProviderStep(why, requested))
                    return;

                m_PendingWhy = null;
                m_WorldSigAtRebuild = WorldSig();   // before the rebuild: a move during it shows at the next heartbeat
                Rebuild(why, requested, now);
                m_LastRebuildTime = now;
                m_NextHeartbeat = now + Tuning.HeartbeatS;
            }
            catch (Exception e)
            {
                HandleException(e, "OnUpdate");
            }
        }

        // The paused heartbeat's world signature (StatsWarmRules.HeartbeatRebuilds) and the heartbeats it skipped (DUMP)
        private ulong m_WorldSigAtRebuild;
        private int m_PausedHeartbeatsSkipped;

        /// <summary>The order versions of Building, AttractivenessProvider and CustomName (any placement, removal, Updated tag of a road
        /// connection, rename), the settings apply count and the hub area price edits. Reads of counters, no sync point.</summary>
        private ulong WorldSig() =>
            StatsWarmRules.PausedWorldSig((uint)EntityManager.GetComponentOrderVersion<Building>(),
                                          (uint)EntityManager.GetComponentOrderVersion<AttractivenessProvider>(),
                                          (uint)EntityManager.GetComponentOrderVersion<Game.UI.CustomName>(),
                                          SkiResortSettings.AppliedCount, m_LiftTicket != null ? m_LiftTicket.AreaEditCount : 0);

        // A rebuild held for its warm-up steps: its reason, whether it was requested, the next step, what the steps cost (ms, -1 = not run)
        private string m_HeldWhy;
        private bool m_HeldRequested;
        private int m_WarmStep;
        private double m_WarmLooseMs = -1.0, m_WarmLinksMs = -1.0, m_WarmLooseInputsMs, m_WarmLoosePassMs;
        private int m_WarmLinksPairs, m_WarmLinksTaken, m_WarmLinksFrames;
        private bool m_LinksWarmThisLoad;
        // The run-link warm-up on a worker: the job (its own graph over the catalog's arrays) and its task
        private WarmLinksJob m_WarmLinks;
        private Task m_WarmLinksTask;
        private double m_WarmLinksWorkerMs;
        private bool m_WarmLinksFailLogged;

        /// <summary>One worker's graph and its time on the worker (ms). Only that worker writes it until its task completes.</summary>
        private sealed class WarmLinksJob
        {
            public readonly LiftServedRule.RunLinks Links = new LiftServedRule.RunLinks();
            public double Ms;
        }

        /// <summary>Frames a held rebuild waits for the run-link worker at most; then it builds the graph itself (the same graph).</summary>
        private const int WarmLinksMaxFrames = 30;

        /// <summary>Spreads a cold rebuild over frames. The trails' loose ends (when the trails or the lift census moved since their last pass)
        /// take a frame of their own; at the first rebuild of a load with runs, a worker tests the run-link pairs. The rebuild runs after both
        /// and reads them from their caches. Same answers: TrailSystem.LooseEnds is keyed by the trails' Version and the census revision, a
        /// run-link pair's memo by its arrays (RunLinks.Adopt). One pass of steps per rebuild, so a cache that moves meanwhile never holds it
        /// twice. True: a step ran or the worker runs, and the rebuild waits.</summary>
        private bool WarmStep(string why, bool requested)
        {
            Task task = m_WarmLinksTask;
            bool wanted = !m_LinksWarmThisLoad && m_Catalog.RowCount > 0;
            StatsWarmRules.Act act = StatsWarmRules.Next(ref m_WarmStep, !m_FrozenTrails.LooseEndsCurrent, wanted, task != null,
                                                         task != null && task.IsCompleted, ref m_WarmLinksFrames, WarmLinksMaxFrames);
            long t0 = Stopwatch.GetTimestamp();
            switch (act)
            {
                case StatsWarmRules.Act.LooseEnds:
                    m_FrozenTrails.LooseEnds();
                    m_WarmLooseMs = SkiFrameCost.Ms(t0);
                    m_WarmLooseInputsMs = m_FrozenTrails.LooseInputsMs;
                    m_WarmLoosePassMs = m_FrozenTrails.LoosePassMs;
                    return Hold(why, requested);
                case StatsWarmRules.Act.StartLinks:
                    m_LinksWarmThisLoad = true;
                    StartWarmRunLinks();
                    m_WarmLinksMs = SkiFrameCost.Ms(t0);
                    return Hold(why, requested);
                case StatsWarmRules.Act.WaitLinks:
                    return Hold(why, requested);
                case StatsWarmRules.Act.FinishLinks:
                    FinishWarmRunLinks();
                    m_WarmLinksMs += SkiFrameCost.Ms(t0);
                    break;
            }
            m_HeldWhy = null;
            m_HeldRequested = false;
            return false;
        }

        private bool Hold(string why, bool requested)
        {
            m_HeldWhy = why;
            m_HeldRequested = requested;
            return true;
        }

        /// <summary>Starts a worker on a graph of its own over every catalog row's arrays as CollectRuns passes them (the catalog replaces a
        /// row's arrays, never writes into them: the pair memo's premise), one area per Welcome Sign. The rebuild's areas are the bound signs,
        /// so its pairs are among the worker's.</summary>
        private void StartWarmRunLinks()
        {
            var outlines = new List<float2[]>(m_Catalog.RowCount);
            var heights = new List<float[]>(m_Catalog.RowCount);
            var areas = new List<int>(m_Catalog.RowCount);
            var areaOf = new Dictionary<Entity, int>();
            int count = m_Catalog.RowCount;
            for (int i = 0; i < count; i++)
            {
                SkiRunCatalogSystem.RunRow row = m_Catalog.GetRow(i);
                int area = -1;
                if (row.Gate != Entity.Null && !areaOf.TryGetValue(row.Gate, out area))
                {
                    area = areaOf.Count;
                    areaOf[row.Gate] = area;
                }
                outlines.Add(row.OutlineXZ);
                heights.Add(row.OutlineY);
                areas.Add(area);
            }
            var job = new WarmLinksJob();
            m_WarmLinks = job;
            m_WarmLinksTask = Task.Run(() =>
            {
                long t0 = Stopwatch.GetTimestamp();
                job.Links.Build(outlines, heights, areas);
                job.Ms = SkiFrameCost.Ms(t0);
            });
        }

        /// <summary>The worker's pair answers into the rebuild's graph (RunLinks.Adopt). A worker still running or failed gives nothing: the
        /// rebuild then tests the pairs itself.</summary>
        private void FinishWarmRunLinks()
        {
            Task task = m_WarmLinksTask;
            m_WarmLinksTask = null;
            m_WarmLinksPairs = m_WarmLinksTaken = 0;
            m_WarmLinksWorkerMs = -1.0;
            if (task.Status == TaskStatus.RanToCompletion)
            {
                m_WarmLinksPairs = m_WarmLinks.Links.PairsTested;
                m_WarmLinksWorkerMs = m_WarmLinks.Ms;
                m_WarmLinksTaken = m_RunLinks.Adopt(m_WarmLinks.Links);
            }
            else if (task.IsFaulted && !m_WarmLinksFailLogged)
            {
                m_WarmLinksFailLogged = true;
                Exception e = task.Exception?.GetBaseException();
                Mod.Log.Warn($"Stats [warm-up]: the run-link worker failed ({e?.GetType().Name}: {e?.Message}); the rebuild tests the pairs itself (non-fatal)");
            }
            m_WarmLinks = null;
        }

        /// <summary>"; held N frame(s) for the warm-up: ..." for this rebuild's cost lines, empty when no step ran.</summary>
        private string WarmText()
        {
            if (m_WarmLooseMs < 0.0 && m_WarmLinksMs < 0.0)
                return string.Empty;
            int frames = (m_WarmLooseMs >= 0.0 ? 1 : 0) + (m_WarmLinksMs >= 0.0 ? 1 + m_WarmLinksFrames : 0);
            var sb = new StringBuilder(160);
            sb.Append("; held ").Append(frames).Append(" frame(s) before it for the warm-up:");
            if (m_WarmLooseMs >= 0.0)
                sb.Append(FormattableString.Invariant($" loose ends {m_WarmLooseMs:F2} ms (trails + lift stations read {m_WarmLooseInputsMs:F2}, "))
                  .Append(FormattableString.Invariant($"join rules {m_WarmLoosePassMs:F2} ms)"));
            if (m_WarmLinksMs >= 0.0)
            {
                sb.Append(m_WarmLooseMs >= 0.0 ? "," : "").Append(FormattableString.Invariant($" run links {m_WarmLinksMs:F2} ms on the main thread ("));
                sb.Append(m_WarmLinksWorkerMs >= 0.0
                    ? FormattableString.Invariant($"{m_WarmLinksPairs} pair(s) tested on a worker in {m_WarmLinksWorkerMs:F2} ms, {m_WarmLinksTaken} answer(s) taken")
                    : "the worker had no answer: the rebuild tested the pairs");
                sb.Append(FormattableString.Invariant($", waited {m_WarmLinksFrames} frame(s))"));
            }
            return sb.ToString();
        }

        private void Rebuild(string why, bool requested, float now)
        {
            s_Warm.Note("rebuild");
            m_Timer.Reset();
            m_Timer.Start();
            long sec = Stopwatch.GetTimestamp();
            Array.Clear(m_SecTicks, 0, m_SecTicks.Length);
            Array.Clear(m_RunPartTicks, 0, m_RunPartTicks.Length);
            Array.Clear(m_ServePartTicks, 0, m_ServePartTicks.Length);
            m_WaitTicks = 0;
            m_RebuildGc = SkiGcProbe.Begin(SkiResortSettings.DiagnosticsOn);

            // The signature this rebuild answers (read first, so a change during it re-runs).
            m_SigCatalog = m_Catalog.Revision;
            m_SigCensus = m_Census.Revision;
            m_SigLoops = m_ChairPin.LoopGeneration;
            m_SigAttract = m_Attractiveness.Generation;
            m_SigTexels = m_Injection.RunTexelGeneration;
            m_SigSnow = m_Injection.RunSnowGeneration;
            m_SigGuns = m_Injection.GunGeneration;
            SeedMonthAfterLoad();
            m_SigGuests = m_GuestCounter.Revision;
            m_SigCharge = m_LiftCharge.Revision;
            m_SigSkiDays = m_SkiDays != null ? m_SkiDays.Revision : 0;
            m_SigHazard = SkiHazardSystem.HubVersion;
            m_SigTrails = m_FrozenTrails.Version;
            m_SigParks = ParkFeatureSystem.Current?.Revision ?? 0;

            RefreshTemplates();
            m_ResortsNext.Clear();
            m_ResortLiveNext.Clear();
            m_RunsNext.Clear();
            m_RunLiveNext.Clear();
            m_LiftsNext.Clear();
            m_ProblemsNext.Clear();
            m_RunIn.Clear();
            m_LiftIn.Clear();
            m_LodgeIn.Clear();
            m_RunTops.Clear();
            m_ReachTops.Clear();
            m_RunOutlines.Clear();
            m_RunHeights.Clear();
            m_RunAreas.Clear();
            m_BudgetOf.Clear();

            bool ready = m_Ownership.PrefabSetsReady;
            int resorts = 0;
            if (ready)
            {
                // each section's ticks (SecIndex..SecPublish) for the "Stats [cost] first rebuild this load" line
                BuildIndex(); // signs (+ the lodge building list)
                Section(SecIndex, ref sec);
                double sAll = TakeProviders(); // S_all + our providers (the Burst job's, or the walk)
                resorts = m_Index.Count;
                PrepareWork(resorts);
                Section(SecProviders, ref sec);
                CollectLodges(resorts);
                Section(SecLodges, ref sec);
                CollectRuns(resorts);
                Section(SecRuns, ref sec);
                AssignServedLifts();
                Section(SecServe, ref sec);
                CollectLifts(resorts);
                Section(SecLifts, ref sec);
                SkiResortAggregate.Aggregate(m_RunIn, m_LiftIn, m_LodgeIn, resorts, m_Agg);
                Section(SecAggregate, ref sec);
                CityStats city = ReadCity();         // read before the rows: ticket price, backcountry
                Section(SecCity, ref sec);
                BuildResortRows(resorts, sAll, city);
                Section(SecRows, ref sec);
                BuildProblems(resorts, city);
                Section(SecProblems, ref sec);
                City = city;
                // Paused right after a load, the simulation systems have not run. Their readings are not known yet (not "Closed, no lodge"): AfterLoad.cs.
                if (!HubRules.FactsKnownAfterLoad(unchecked(m_Simulation.frameIndex - m_LoadFrameIndex)))
                {
                    for (int i = 0; i < m_ResortLiveNext.Count; i++)
                    {
                        if (m_ResortLiveNext[i].Sign != Entity.Null)
                            m_ResortLiveNext[i] = LiveFromSave(m_ResortLiveNext[i]);
                    }
                    m_ProblemsNext.Clear();
                }
            }
            else
            {
                // Pre-import: one empty Not linked row of each kind, so "always last; always sent" holds.
                m_ResortsNext.Add(new ResortStats
                {
                    Sign = Entity.Null, Kind = 1, Name = m_UnlinkedName, VerticalM = -1f, CapacityPerHour = -1f, RatedPerHour = -1f,
                });
                m_ResortLiveNext.Add(NotLinkedLive());
                City = ReadCity();
            }

            // Swap and revise (per-array content hashes).
            bool resortsMoved = Publish(ref m_Resorts, ref m_ResortsNext, HashResorts(m_ResortsNext), ref m_HashResorts);
            bool liveMoved = Publish(ref m_ResortLive, ref m_ResortLiveNext, HashResortLive(m_ResortLiveNext), ref m_HashResortLive);
            bool runsMoved = Publish(ref m_Runs, ref m_RunsNext, HashRuns(m_RunsNext), ref m_HashRuns);
            bool runLiveMoved = Publish(ref m_RunLive, ref m_RunLiveNext, HashRunLive(m_RunLiveNext), ref m_HashRunLive);
            bool liftsMoved = Publish(ref m_Lifts, ref m_LiftsNext, HashLifts(m_LiftsNext), ref m_HashLifts);
            bool problemsMoved = Publish(ref m_Problems, ref m_ProblemsNext, HashProblems(m_ProblemsNext), ref m_HashProblems);
            if (resortsMoved) ResortsRevision++;
            if (liveMoved) ResortLiveRevision++;
            if (runsMoved) RunsRevision++;
            if (runLiveMoved) RunLiveRevision++;
            if (liftsMoved) LiftsRevision++;
            if (problemsMoved) ProblemsRevision++;
            Rebuilds++;
            Section(SecPublish, ref sec);

            m_Timer.Stop();
            float ms = (float)m_Timer.Elapsed.TotalMilliseconds;
            LastRebuildMs = ms;
            if (ms > MaxRebuildMs)
                MaxRebuildMs = ms;
            LastRebuildWhy = why;

            if (!m_DaysPerYearLogged && m_TimeSystem.daysPerYear > 1)
            {
                // The arm line can only print the pre-read 1. Say once what the month uses.
                m_DaysPerYearLogged = true;
                Mod.Log.Info($"Stats: daysPerYear {m_TimeSystem.daysPerYear} (TimeSettingsData) — building upkeep per month = per day × {m_TimeSystem.daysPerYear} / 12");
            }
            if (m_ProblemsLine != null)
            {
                Mod.Log.Info(m_ProblemsLine);   // written after the timer (a log line costs ~0.5 ms on the main thread)
                m_ProblemsLine = null;
            }
            if (m_ProviderCheckText != null)
            {
                Mod.Log.Info(m_ProviderCheckText);   // diagnostics only, after the timer
                m_ProviderCheckText = null;
            }
            LogRebuild(why, ms, ready, now, requested || why == WhyHubOpened,
                       resortsMoved, liveMoved, runsMoved, runLiveMoved, liftsMoved, problemsMoved);
            LogCost(why, ms, resorts);
            if (SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn)
                s_Warm.Flush();
        }

        // The rebuild's sections, for the first rebuild of a load and the slow-rebuild WARN.
        private const int SecIndex = 0, SecProviders = 1, SecLodges = 2, SecRuns = 3, SecServe = 4, SecLifts = 5, SecAggregate = 6, SecCity = 7,
                          SecRows = 8, SecProblems = 9, SecPublish = 10;
        private static readonly string[] s_SecNames =
            { "index", "providers", "lodges", "runs", "serve", "lifts", "aggregate", "city", "rows", "problems", "publish" };
        private readonly long[] m_SecTicks = new long[11];
        // the runs and serve sections by part (one Stopwatch reading per part and run row), for the same two lines
        private const int RunPartSnow = 0, RunPartScore = 1, RunPartTrail = 2, RunPartRows = 3, RunPartLoose = 4, RunPartHazard = 5, RunPartLive = 6;
        private static readonly string[] s_RunPartNames =
            { "row + snow + upkeep", "score view", "trail facts", "names + rows", "loose ends (with the join pass after a trail change)", "hazard", "live + gun state" };
        private readonly long[] m_RunPartTicks = new long[7];
        private const int ServePartCensus = 0, ServePartLinks = 1, ServePartAssign = 2, ServePartReach = 3;
        private static readonly string[] s_ServePartNames = { "census copy", "run links", "assign", "reach count" };
        private readonly long[] m_ServePartTicks = new long[4];
        private SkiGcProbe m_RebuildGc;   // the collector at the rebuild's start
        private bool m_LinksRebuilt;      // the last rebuild's run-link graph was recomputed (not kept)
        private long m_WaitTicks;   // CompleteDependency waits (BuildIndex, WalkProviders, PrepareUpkeep), inside the sections
        private bool m_FirstCostLogged;
        private string m_ProblemsLine;

        private static void Part(long[] ticks, int index, ref long since)
        {
            long now = Stopwatch.GetTimestamp();
            ticks[index] += now - since;
            since = now;
        }

        private void Section(int index, ref long since)
        {
            long now = Stopwatch.GetTimestamp();
            m_SecTicks[index] += now - since;
            since = now;
        }

        /// <summary>A query's or the system's CompleteDependency, its wait counted.</summary>
        private void TimedComplete(EntityQuery query)
        {
            long t0 = Stopwatch.GetTimestamp();
            query.CompleteDependency();
            m_WaitTicks += Stopwatch.GetTimestamp() - t0;
        }

        private static void PartText(StringBuilder sb, string[] names, long[] ticks)
        {
            for (int i = 0; i < ticks.Length; i++)
                sb.Append(i > 0 ? ", " : "").Append(names[i]).Append(' ').Append(SkiFrameCost.TicksMs(ticks[i]).ToString("F2", CultureInfo.InvariantCulture));
            sb.Append(" ms");
        }

        /// <summary>"index 0.12, providers 0.30, ...; job waits 0.05 ms; runs by part: ...; serve by part: ... (the run-link graph's pairs); the
        /// collector" (ms per section and part, the waits inside them).</summary>
        private string SectionText()
        {
            var sb = new StringBuilder(160);
            for (int i = 0; i < m_SecTicks.Length; i++)
            {
                if (i > 0)
                    sb.Append(", ");
                sb.Append(s_SecNames[i]).Append(' ').Append(SkiFrameCost.TicksMs(m_SecTicks[i]).ToString("F2", CultureInfo.InvariantCulture));
            }
            sb.Append(" ms; job waits in them ").Append(SkiFrameCost.TicksMs(m_WaitTicks).ToString("F2", CultureInfo.InvariantCulture)).Append(" ms");
            sb.Append("; index ").Append(m_IndexScoped ? "from the sign cache and the park scope" : "walked the city").Append(", S_all ").Append(m_ProvidersHow)
              .Append(" (this load: index scoped ").Append(m_IndexScopes).Append(", walked ").Append(m_IndexWalks).Append("; S_all from the job ")
              .Append(m_ProvidersFromJob).Append(", walked ").Append(m_ProvidersWalked).Append(')');
            sb.Append("; runs by part: ");
            PartText(sb, s_RunPartNames, m_RunPartTicks);
            sb.Append("; serve by part: ");
            PartText(sb, s_ServePartNames, m_ServePartTicks);
            sb.Append(" (run-link graph ").Append(m_LinksRebuilt ? "built" : "kept").Append(FormattableString.Invariant(
                $": {m_RunLinks.PairsTested} pair(s) tested, {m_RunLinks.PairsReused} answered by a memo, {m_RunLinks.PairsFromPeer} of them by the score's graph)"));
            sb.Append("; ").Append(m_RebuildGc.Text());
            return sb.ToString();
        }

        private static bool Publish<T>(ref List<T> current, ref List<T> next, ulong hash, ref ulong lastHash)
        {
            bool moved = hash != lastHash || current.Count != next.Count;
            List<T> swap = current;
            current = next;
            next = swap;
            lastHash = hash;
            return moved;
        }

        /// <summary>A rebuild is written only when a COUNT or a BAND PROBLEM changed, or when forced. LogKey: areas, runs, lift rows,
        /// lodges, and each band row's area, code, severity, count, detail and subject, not the Factor rows nor the drifting numbers.
        /// Forced = a request (dev tab, DUMP, rename) or the hub opening. Those lines go through m_ChangeLog (one per LogWindowS, a burst
        /// folded into one summary). Every other rebuild is counted and written as ONE quiet summary per QuietSummaryS (by reason, arrays
        /// moved, ms). The system flushes it when the hub closes, at a load and at quit, so the final state is never silent. Per rebuild:
        /// field arithmetic and one hash over the published rows. A string only for a change (written or folded) or a summary.</summary>
        private void LogRebuild(string why, float ms, bool ready, float now, bool force,
                                bool resortsMoved, bool liveMoved, bool runsMoved, bool runLiveMoved, bool liftsMoved, bool problemsMoved)
        {
            ulong key = LogKey();
            if (force || !m_KeyLogged || key != m_LoggedKey)
            {
                m_KeyLogged = true;
                m_LoggedKey = key;
                string body = RebuildBody(why, ms, ready);
                m_ChangeLog.Offer(body, force, ms);
            }
            else
            {
                if (m_QuietRebuilds == 0)
                {
                    m_QuietStart = now;
                    m_QuietSumMs = m_QuietMaxMs = 0.0;
                    Array.Clear(m_QuietWhy, 0, m_QuietWhy.Length);
                    Array.Clear(m_QuietMoved, 0, m_QuietMoved.Length);
                }
                m_QuietRebuilds++;
                m_QuietSumMs += ms;
                if (ms > m_QuietMaxMs)
                    m_QuietMaxMs = ms;
                int reason = Array.IndexOf(s_QuietReasons, why);
                m_QuietWhy[reason >= 0 ? reason : s_QuietReasons.Length]++;   // last slot: any other reason
                if (resortsMoved) m_QuietMoved[0]++;
                if (liveMoved) m_QuietMoved[1]++;
                if (runsMoved) m_QuietMoved[2]++;
                if (runLiveMoved) m_QuietMoved[3]++;
                if (liftsMoved) m_QuietMoved[4]++;
                if (problemsMoved) m_QuietMoved[5]++;
            }
            m_ChangeLog.Tick();
            if (m_QuietRebuilds > 0 && !(now - m_QuietStart < Tuning.QuietSummaryS))
                WriteQuietSummary(now);
        }

        /// <summary>The change line's body (after "Stats [rebuild] "): counts, the band codes per area, ms, revisions.</summary>
        private string RebuildBody(string why, float ms, bool ready)
        {
            int signs = Math.Max(0, m_Resorts.Count - 1);
            ResortStats nl = m_Resorts.Count > 0 ? m_Resorts[m_Resorts.Count - 1] : default;
            int band = 0, factors = 0;
            var codes = new StringBuilder(64);
            Entity area = default;
            bool anyArea = false;
            for (int i = 0; i < m_Problems.Count; i++)
            {
                ProblemStats p = m_Problems[i];
                if (p.Code == (int)HubProblemCode.Factor)
                {
                    factors++;
                    continue;
                }
                band++;
                if (!anyArea || p.Sign != area)
                {
                    codes.Append(anyArea ? "; " : "").Append(p.Sign == Entity.Null ? "not linked" : "area " + SkiLog.Ent(p.Sign)).Append(": ");
                    area = p.Sign;
                    anyArea = true;
                }
                else
                {
                    codes.Append(", ");
                }
                codes.Append(((HubProblemCode)p.Code).ToString());
                if (p.Count != -1)
                    codes.Append(' ').Append(p.Count);
            }
            return $"({why}): {signs} resort(s) + not linked ({nl.Runs} run(s), {nl.LiftRows} lift row(s), {nl.Lodges} lodge(s)); " +
                   $"runs {m_Runs.Count}, lifts {m_Lifts.Count}, problems {band} band row(s) ({(anyArea ? codes.ToString() : "none")}) + " +
                   $"{factors} factor row(s); {ms:F2} ms; revisions {ResortsRevision}/{ResortLiveRevision}/{RunsRevision}/" +
                   $"{RunLiveRevision}/{LiftsRevision}/{ProblemsRevision}" +
                   (ready ? "" : " — ownership prefab sets not ready (pre-import?): no resorts");
        }

        /// <summary>The counts and band problems a change line reports (LogRebuild's rule), as one FNV-1a hash of the published rows.
        /// Factor rows and every drifting number (pct, more, ifFixed, factor) are left out: efficiency drift is the attractiveness area
        /// line's business.</summary>
        private ulong LogKey()
        {
            ulong h = 14695981039346656037UL;
            h = Mix(h, (uint)m_Resorts.Count);
            h = Mix(h, (uint)m_Runs.Count);
            h = Mix(h, (uint)m_Lifts.Count);
            for (int i = 0; i < m_Resorts.Count; i++)
            {
                ResortStats r = m_Resorts[i];
                h = MixE(h, r.Sign);
                h = Mix(h, (uint)r.Runs);
                h = Mix(h, (uint)r.LiftRows);
                h = Mix(h, (uint)r.Lodges);
                h = Mix(h, (uint)r.FreeLodges);
            }
            for (int i = 0; i < m_Problems.Count; i++)
            {
                ProblemStats p = m_Problems[i];
                if (p.Code == (int)HubProblemCode.Factor)
                    continue;
                h = MixE(h, p.Sign);
                h = Mix(h, (uint)p.Code | (uint)p.Severity << 8);
                h = Mix(h, (uint)p.Count);
                h = Mix(h, (uint)p.Detail);
                h = MixE(h, p.Subject);
            }
            return h;
        }

        /// <summary>One line for the rebuilds that changed no count and no band problem since the last summary.</summary>
        private void WriteQuietSummary(float now)
        {
            var sb = new StringBuilder(256);
            sb.Append("Stats [rebuild] ").Append(m_QuietRebuilds).Append(" rebuild(s) in ")
              .Append(Math.Max(0f, now - m_QuietStart).ToString("F0", CultureInfo.InvariantCulture))
              .Append(" s that changed no count and no problem row (");
            bool any = false;
            for (int i = 0; i < m_QuietWhy.Length; i++)
            {
                if (m_QuietWhy[i] == 0)
                    continue;
                sb.Append(any ? ", " : "").Append(i < s_QuietReasons.Length ? s_QuietReasons[i] : "other").Append(' ').Append(m_QuietWhy[i]);
                any = true;
            }
            sb.Append("); arrays moved:");
            any = false;
            for (int i = 0; i < m_QuietMoved.Length; i++)
            {
                if (m_QuietMoved[i] == 0)
                    continue;
                sb.Append(any ? ", " : " ").Append(s_ArrayNames[i]).Append(' ').Append(m_QuietMoved[i]);
                any = true;
            }
            if (!any)
                sb.Append(" none");
            sb.Append("; ").Append((m_QuietSumMs / m_QuietRebuilds).ToString("F2", CultureInfo.InvariantCulture)).Append(" ms mean, ")
              .Append(m_QuietMaxMs.ToString("F2", CultureInfo.InvariantCulture)).Append(" ms max");
            Mod.Log.Info(sb.ToString());
            m_QuietRebuilds = 0;
        }

        /// <summary>Writes what the rebuild log holds: the hub closed, a load, quit.</summary>
        private void FlushRebuildLog(float now)
        {
            m_ChangeLog.Flush();
            if (m_QuietRebuilds > 0)
                WriteQuietSummary(now);
        }

        /// <summary>The `Stats [cost]` lines (Measurement diagnostics only) after the 32nd rebuild of a load and at the first rebuild
        /// with an area, and one WARN per load above SlowRebuildWarnMs (always). Field
        /// arithmetic per rebuild. Only rebuilds with at least one area, run or lift row count, so the line does not measure an empty
        /// city. The WARN likewise only for a rebuild with at least one area.</summary>
        private void LogCost(string why, float ms, int resorts)
        {
            if (!m_CostLogged && (resorts > 0 || m_Runs.Count > 0 || m_Lifts.Count > 0))
            {
                m_CostRebuilds++;
                m_CostSumMs += ms;
                if (ms > m_CostMaxMs)
                    m_CostMaxMs = ms;
                m_ServeSumMs += m_LastServeMs;
                m_ProblemsSumMs += m_LastProblemsMs;
                if (m_CostRebuilds >= Tuning.CostLogAfterRebuilds)
                {
                    m_CostLogged = true;
                    double n = m_CostRebuilds;
                    if (SkiResortSettings.DiagnosticsOn)
                        Mod.Log.Info($"Stats [cost] first {m_CostRebuilds} rebuilds with an area, run or lift this load: mean {m_CostSumMs / n:F2} ms, max " +
                                     $"{m_CostMaxMs:F2} ms (serve lifts + assign mean {m_ServeSumMs / n:F3} ms, problems mean " +
                                     $"{m_ProblemsSumMs / n:F3} ms; run-link graph built {m_RunLinks.Rebuilds}x, kept {m_RunLinks.Reuses}x); " +
                                     $"last: {resorts} area(s), {m_Runs.Count} run(s), " +
                                     $"{m_Lifts.Count} lift row(s), {m_Chords.Count} chord(s); index scoped {m_IndexScopes}x, walked {m_IndexWalks}x; S_all from the Burst job " +
                                     $"{m_ProvidersFromJob}x, walked {m_ProvidersWalked}x");
                }
            }
            if (!m_FirstCostLogged && resorts > 0)
            {
                // the first rebuild with an area of each load, by section (TEST-SLOT-2-REPORT FAIL 2: 44.85 ms first load, 8.84 ms next)
                m_FirstCostLogged = true;
                if (SkiResortSettings.DiagnosticsOn)
                    Mod.Log.Info($"Stats [cost] first rebuild this load ('{why}'): {ms:F2} ms on the main thread = {SectionText()}{WarmText()}");
            }
            if (ms > Tuning.SlowRebuildWarnMs && !m_SlowLogged && resorts > 0)
            {
                m_SlowLogged = true;
                Mod.Log.Warn($"Stats [cost]: one rebuild took {ms:F2} ms (> {Tuning.SlowRebuildWarnMs:0} ms) — {resorts} area(s), " +
                             $"{m_Runs.Count} run(s), {m_Lifts.Count} lift row(s); reason '{why}' (once per load); sections: {SectionText()}{WarmText()}");
            }
            m_WarmLooseMs = m_WarmLinksMs = -1.0;   // the next rebuild reports its own steps
        }

        /// <summary>m_Agg and m_Work hold resorts + 1 rows (the last = Not linked). m_Work is reset.</summary>
        private void PrepareWork(int resorts)
        {
            int rows = resorts + 1;
            if (m_Agg.Length < rows)
                m_Agg = new SkiResortAggregate.Agg[Math.Max(rows, m_Agg.Length * 2)];
            if (m_Work.Length < rows)
                m_Work = new AreaWork[Math.Max(rows, m_Work.Length * 2)];
            for (int i = 0; i < rows; i++)
            {
                m_Work[i] = default;
                m_Work[i].TopM = float.NegativeInfinity;
            }
        }

        /// <summary>Live signs into the index (stable order), every live lodge building into m_LodgeEntities and the ones without a road
        /// into m_NoRoad. From the scope when the attractiveness system has a recompute of this load (BuildIndexScoped: O(ours), no wait),
        /// else the city walk (BuildIndexWalk). Same sets either way (Engine notes: Scoped index).</summary>
        private void BuildIndex()
        {
            m_Index.Clear();
            m_LodgeEntities.Clear();
            m_NoRoad.Clear();
            m_IndexBuildingCount = m_BuildingQuery.CalculateEntityCount();   // no wait (no filter, no enableable type)
            m_IndexBuilt = true;
            // The catalog's lodge rows, fetched once (no per-building delegate call).
            IReadOnlyDictionary<Entity, LodgeDef> lodgeDefs = m_PrefabCatalog.LodgeDefs;
            m_IndexScoped = m_Attractiveness.CopyParkLodges(m_ScopeLodges);
            if (m_IndexScoped)
            {
                m_IndexScopes++;
                BuildIndexScoped(lodgeDefs);
            }
            else
            {
                m_IndexWalks++;
                BuildIndexWalk(lodgeDefs);
            }
            FillSignLists();
        }

        /// <summary>The scoped index: the signs of the ownership sign cache (Building + PrefabRef, no Temp / Deleted, Destroyed kept, as the walk)
        /// with their cached plan positions (a sign without a Transform has NaN there and is skipped: the walk's query needs one), and the
        /// lodges of the attractiveness system's last park walk or replay (removed ones dropped). Road edges and prefabs through read-only
        /// lookups: no wait on the Building or PrefabRef writers.</summary>
        private void BuildIndexScoped(IReadOnlyDictionary<Entity, LodgeDef> lodgeDefs)
        {
            m_Ownership.CopyGates(m_ScopeSigns, m_ScopeSignXz);
            m_BuildingRO.Update(this);
            m_PrefabRefLookup.Update(this);
            for (int i = 0; i < m_ScopeSigns.Count; i++)
            {
                Entity sign = m_ScopeSigns[i];
                float2 xz = m_ScopeSignXz[i];
                if (!StatsWarmRules.SignInIndex(xz.x, xz.y))
                    continue;
                m_Index.Add(ToRef(sign), xz);
                if (m_BuildingRO.TryGetComponent(sign, out Building b) && b.m_RoadEdge == Entity.Null)
                    m_NoRoad.Add(sign);
            }
            for (int i = 0; i < m_ScopeLodges.Count; i++)
            {
                Entity lodge = m_ScopeLodges[i];
                if (!m_PrefabRefLookup.TryGetComponent(lodge, out PrefabRef pr) || !lodgeDefs.TryGetValue(pr.m_Prefab, out LodgeDef lodgeDef) ||
                    !m_BuildingRO.TryGetComponent(lodge, out Building b))
                    continue;   // a catalog row gone since the attractiveness walk: the walk would not list it either
                m_LodgeEntities.Add(lodge);
                if (lodgeDef != null && LodgeSupplyRule.CountsAsNoRoad(lodgeDef.RoadRule, b.m_RoadEdge != Entity.Null, m_Attractiveness.IsSupplied(lodge)))
                    m_NoRoad.Add(lodge);
            }
        }

        /// <summary>The building walk (the fallback: no attractiveness recompute this load to read). Completes the query's writers first (chunk
        /// reads do not wait on running jobs: Entities semantics, see the EngineNotes/SkiRunOwnershipSystem.md).</summary>
        private void BuildIndexWalk(IReadOnlyDictionary<Entity, LodgeDef> lodgeDefs)
        {
            if (m_BuildingQuery.IsEmptyIgnoreFilter)
                return;
            TimedComplete(m_BuildingQuery);
            var entityHandle = GetEntityTypeHandle();
            var prefabRefHandle = GetComponentTypeHandle<PrefabRef>(isReadOnly: true);
            var transformHandle = GetComponentTypeHandle<Game.Objects.Transform>(isReadOnly: true);
            var buildingHandle = GetComponentTypeHandle<Building>(isReadOnly: true); // m_RoadEdge
            using (var chunks = m_BuildingQuery.ToArchetypeChunkArray(Allocator.Temp))
            {
                for (int c = 0; c < chunks.Length; c++)
                {
                    var entities = chunks[c].GetNativeArray(entityHandle);
                    var prefabRefs = chunks[c].GetNativeArray(ref prefabRefHandle);
                    var transforms = chunks[c].GetNativeArray(ref transformHandle);
                    var buildings = chunks[c].GetNativeArray(ref buildingHandle);
                    for (int i = 0; i < entities.Length; i++)
                    {
                        Entity prefab = prefabRefs[i].m_Prefab;
                        if (m_Ownership.IsGatePrefab(prefab))
                        {
                            m_Index.Add(ToRef(entities[i]), transforms[i].m_Position.xz);
                            if (buildings[i].m_RoadEdge == Entity.Null)
                                m_NoRoad.Add(entities[i]);
                        }
                        else if (lodgeDefs.TryGetValue(prefab, out LodgeDef lodgeDef))
                        {
                            m_LodgeEntities.Add(entities[i]);
                            // LodgeNoRoad counts a lodge with no road edge that still needs one (LodgeSupplyRule.CountsAsNoRoad, per building). A Hut
                            // or Summit lodge is roadless by design (LodgeRoadSystem clears its NoRoadConnection). An off-road A-frame, Chalet
                            // or Grand on a cat track chain is supplied (the published answer, SkiResortAttractivenessSystem.IsSupplied).
                            if (lodgeDef != null && LodgeSupplyRule.CountsAsNoRoad(lodgeDef.RoadRule, buildings[i].m_RoadEdge != Entity.Null,
                                                                                   m_Attractiveness.IsSupplied(entities[i])))
                                m_NoRoad.Add(entities[i]);
                        }
                    }
                }
            }
        }

        private void FillSignLists()
        {
            m_SignEntities.Clear();
            m_SignXz.Clear();
            m_SignPrefabs.Clear();
            m_PrefabRefLookup.Update(this);   // read-only: a sign's PrefabRef is never job-written; EntityManager would wait for PrefabRef's writers
            for (int i = 0; i < m_Index.Count; i++)
            {
                Entity sign = ToEntity(m_Index.SignAt(i));
                m_SignEntities.Add(sign);
                m_SignXz.Add(m_Index.PositionAt(i));
                m_SignPrefabs.Add(m_PrefabRefLookup.TryGetComponent(sign, out PrefabRef pr) ? pr.m_Prefab : Entity.Null);
            }
        }

        /// <summary>A due rebuild's provider step (StatsWarmRules.ProviderNext): schedule the Burst sum and hold the rebuild a frame, wait for a
        /// job still running (at most ProviderMaxWaitFrames frames, then complete it), or take its result. The walk instead when the scope is not
        /// ready (no attractiveness recompute this load, ownership sets not ready) or a game patch resized AttractivenessProvider (BurstOk).
        /// True: the rebuild waits.</summary>
        private bool ProviderStep(string why, bool requested)
        {
            bool wanted = m_Ownership.PrefabSetsReady && m_Attractiveness.ParkLodgesReady &&
                          GameLayoutGuardSystem.BurstOk(nameof(StatsProviderSumBurst));
            switch (StatsWarmRules.ProviderNext(wanted, m_ProviderJobLive, m_ProviderJobLive && m_ProviderJob.IsCompleted, ref m_ProviderFrames,
                                                StatsWarmRules.ProviderMaxWaitFrames))
            {
                case StatsWarmRules.ProviderAct.Schedule:
                    ScheduleProviderSum();
                    return Hold(why, requested);
                case StatsWarmRules.ProviderAct.Wait:
                    return Hold(why, requested);
                case StatsWarmRules.ProviderAct.Take:
                    m_ProviderJob.Complete();   // finished (IsCompleted) or the wait cap: our own read job on the provider writers only
                    m_ProviderJobLive = false;
                    m_ProviderFresh = true;
                    break;
                case StatsWarmRules.ProviderAct.Walk:
                    m_ProviderFresh = false;   // no job for this rebuild: never read the result of an older one
                    break;
            }
            m_HeldWhy = null;
            m_HeldRequested = false;
            return false;
        }

        /// <summary>Our signs and lodges now (the scope BuildIndex reads), then one Burst job over TourismSystem's provider set on the
        /// query's own dependency (AttractivenessProvider's writers), registered on the query so a structural change or a writer waits for it.</summary>
        private void ScheduleProviderSum()
        {
            m_JobIndex.Clear();
            m_JobValues.Clear();
            m_Ownership.CopyGates(m_ScopeSigns, m_ScopeSignXz);
            for (int i = 0; i < m_ScopeSigns.Count; i++)
            {
                if (m_JobIndex.TryAdd(m_ScopeSigns[i], m_JobValues.Length))
                    m_JobValues.Add(int.MinValue);
            }
            m_Attractiveness.CopyParkLodges(m_ScopeLodges);
            for (int i = 0; i < m_ScopeLodges.Count; i++)
            {
                if (m_JobIndex.TryAdd(m_ScopeLodges[i], m_JobValues.Length))
                    m_JobValues.Add(int.MinValue);
            }
            m_JobSum[0] = 0.0;
            m_EntityHandle.Update(this);
            m_ProviderHandle.Update(this);
            m_ProviderJob = new StatsProviderSumBurst.SumJob
            {
                Entities = m_EntityHandle,
                Providers = m_ProviderHandle,
                OursIndex = m_JobIndex,
                OursValue = m_JobValues,
                Sum = m_JobSum,
            }.Schedule(m_ProviderQuery, m_ProviderQuery.GetDependency());
            m_ProviderQuery.AddDependency(m_ProviderJob);
            JobHandle.ScheduleBatchedJobs();
            m_ProviderJobLive = true;
            m_ProviderFresh = false;
        }

        /// <summary>S_all and m_ProviderOf for this rebuild: the job's, taken this frame, when it read every sign and lodge of this rebuild's index
        /// (a sign or lodge new since the schedule sends it to the walk); else the walk. Diagnostics on: the first job of a load and every 32nd
        /// is compared with a walk (Engine notes: Provider sum).</summary>
        private double TakeProviders()
        {
            m_Ours.Clear();
            m_ProviderOf.Clear();
            for (int i = 0; i < m_SignEntities.Count; i++)
                m_Ours.Add(m_SignEntities[i]);
            for (int i = 0; i < m_LodgeEntities.Count; i++)
                m_Ours.Add(m_LodgeEntities[i]);
            bool fresh = m_ProviderFresh;
            m_ProviderFresh = false;
            string missing = fresh ? null : "no job";
            if (fresh)
            {
                foreach (Entity e in m_Ours)
                {
                    if (!m_JobIndex.ContainsKey(e))
                    {
                        missing = "a sign or lodge new since the job";
                        break;
                    }
                }
            }
            if (missing != null)
            {
                m_ProvidersWalked++;
                m_ProvidersHow = "walked (" + missing + ")";
                return WalkProviders();
            }
            m_ProvidersFromJob++;
            m_ProvidersHow = "from the Burst job";
            foreach (Entity e in m_Ours)
            {
                int a = m_JobValues[m_JobIndex[e]];
                if (a != int.MinValue)
                    m_ProviderOf[e] = a;
            }
            double sAll = m_JobSum[0];
            return SkiResortSettings.DiagnosticsOn && m_ProvidersFromJob % 32 == 1 ? CheckProviderSum(sAll) : sAll;
        }

        /// <summary>Diagnostics: the job's S_all and our values against a managed walk of this frame. A difference is either a provider value that
        /// moved in the frame since the job ran (vanilla AttractionSystem writes every 16 frames) or a fault; the line says which values differ.
        /// The line is written after the rebuild's timer. Returns the walk's S_all: this rebuild then reads the walk's sum and values together.</summary>
        private double CheckProviderSum(double jobSum)
        {
            var jobOf = new Dictionary<Entity, int>(m_ProviderOf);
            double walkSum = WalkProviders();   // refills m_ProviderOf from this frame's walk: the rebuild then uses the walk's values
            m_ProviderChecks++;
            int valueDiffs = 0;
            foreach (KeyValuePair<Entity, int> pair in m_ProviderOf)
            {
                if (!jobOf.TryGetValue(pair.Key, out int a) || a != pair.Value)
                    valueDiffs++;
            }
            valueDiffs += Math.Max(0, jobOf.Count - m_ProviderOf.Count);
            bool equal = walkSum == jobSum && valueDiffs == 0;
            if (!equal)
                m_ProviderCheckDiffs++;
            m_ProviderCheckText = equal
                ? FormattableString.Invariant($"Stats [scope] check {m_ProviderChecks}: the Burst job's S_all equals a walk ({jobSum:R}) and our {jobOf.Count} provider value(s) match")
                : FormattableString.Invariant($"Stats [scope] check {m_ProviderChecks}: the Burst job's S_all {jobSum:R}, a walk {walkSum:R}, {valueDiffs} of our value(s) differ (a value that moved in the frame since the job, or a fault; {m_ProviderCheckDiffs} of {m_ProviderChecks} checks differed this load)");
            return walkSum;
        }

        private string m_ProviderCheckText;   // written after the rebuild's timer

        /// <summary>One walk of TourismSystem's provider set: S_all = Σ a²/10⁴ (SkiResortTourism.Term)
        /// and the providers of our signs and lodges (m_ProviderOf, m_Ours filled by the caller). The fallback of the Burst job.</summary>
        private double WalkProviders()
        {
            m_ProviderOf.Clear();
            double sAll = 0.0;
            if (m_ProviderQuery.IsEmptyIgnoreFilter)
                return 0.0;
            TimedComplete(m_ProviderQuery);
            var entityHandle = GetEntityTypeHandle();
            var providerHandle = GetComponentTypeHandle<AttractivenessProvider>(isReadOnly: true);
            using (var chunks = m_ProviderQuery.ToArchetypeChunkArray(Allocator.Temp))
            {
                for (int c = 0; c < chunks.Length; c++)
                {
                    var entities = chunks[c].GetNativeArray(entityHandle);
                    var providers = chunks[c].GetNativeArray(ref providerHandle);
                    for (int i = 0; i < providers.Length; i++)
                    {
                        int a = providers[i].m_Attractiveness;
                        sAll += SkiResortTourism.Term(a);
                        if (m_Ours.Contains(entities[i]))
                            m_ProviderOf[entities[i]] = a;
                    }
                }
            }
            return sAll;
        }

        /// <summary>Lodge rule: a lodge (top-level, no Owner) belongs to its published link (CopyTopLevelLinks: the attraction snapshot's
        /// nearest live sign within the tether, the score's own membership. Active = its own Building.m_OptionMask). Every other live
        /// lodge building is free-standing (Not linked). No lodge rows: the aggregate's LodgeIn (Score 0) and the live count of active
        /// linked lodges. Also the per-sign SignNoRoad fact: no road edge while the sign carries jobs (MountainJobsRules.SignNoRoadRow). With
        /// an active road lodge in the area the jobs ride on it and nobody travels to the sign. It follows MountainJobsSystem's poll, so it
        /// may trail a road lodge by one heartbeat.</summary>
        private void CollectLodges(int resorts)
        {
            m_LodgeResort.Clear();
            m_LodgeActive.Clear();
            // The top-level buildings and their signs (the attraction snapshot's links), once per rebuild. Read by the lodge rule below,
            // SchoolFacts, the jobs and cost sums (BuildResortRows) and the DUMP's patrol count.
            m_Attractiveness.CopyTopLevelLinks(m_TopLevel, m_TopLevelSigns);
            // The lodge set fetched once. School and patrol upgrades are not lodges and stay out of the lodge counts.
            HashSet<Entity> lodgePrefabs = m_PrefabCatalog.LodgePrefabSet;
            for (int s = 0; s < m_SignEntities.Count; s++)
            {
                Entity sign = m_SignEntities[s];
                if (s < resorts)
                    m_Work[s].SignNoRoad = MountainJobsRules.SignNoRoadRow(m_NoRoad.Contains(sign), m_MountainJobs.SignCarriesJobs(sign));
            }
            // Lodges (top-level) by their published link.
            for (int t = 0; t < m_TopLevel.Count; t++)
            {
                Entity lodge = m_TopLevel[t];
                Entity linked = m_TopLevelSigns[t];
                if (linked == Entity.Null || m_LodgeResort.ContainsKey(lodge) ||
                    !EntityManager.TryGetComponent(lodge, out PrefabRef lodgeRef) || !lodgePrefabs.Contains(lodgeRef.m_Prefab))
                    continue;
                int at = m_Index.IndexOf(ToRef(linked));
                if (at < 0)
                    continue;   // a sign the attraction walk saw and this walk did not (a frame apart): free-standing this rebuild
                m_LodgeResort[lodge] = at;
                if (EntityManager.TryGetComponent(lodge, out Building building) && !BuildingUtils.CheckOption(building, BuildingOption.Inactive))
                    m_LodgeActive.Add(lodge);
            }
            // Merged buildings listed in an area join the lodge list of their sign (an Inactive one is listed, not active). Their tier
            // counts like ours (LodgeIdentity). Their own staff, upkeep and tourism stay the city's (the jobs and cost sums skip them,
            // the share adds only the area's write P, MergeRules.ShareTerm).
            m_MergedTierOf.Clear();
            m_Attractiveness.CopyMergedViews(m_MergedViews);
            for (int i = 0; i < m_MergedViews.Count; i++)
            {
                SkiResortAttractivenessSystem.MergedView view = m_MergedViews[i];
                if (!MergeRules.InArea(view.State) || view.Sign == Entity.Null || m_LodgeResort.ContainsKey(view.Building))
                    continue;
                int at = m_Index.IndexOf(ToRef(view.Sign));
                if (at < 0)
                    continue;
                m_MergedTierOf[view.Building] = view.Tier;
                m_LodgeEntities.Add(view.Building);
                m_LodgeResort[view.Building] = at;
                if (view.State == MergeRules.State.Counted)
                    m_LodgeActive.Add(view.Building);
            }

            for (int k = 0; k < m_LodgeEntities.Count; k++)
            {
                Entity lodge = m_LodgeEntities[k];
                int resort = m_LodgeResort.TryGetValue(lodge, out int r) ? r : -1;
                bool free = resort < 0;
                m_LodgeIn.Add(new SkiResortAggregate.LodgeIn { Resort = resort, Score = 0, Free = free });
                if (!free && resort < resorts && m_LodgeActive.Contains(lodge))
                    m_Work[resort].LodgesActive++;
                else if (!free && resort < resorts && !m_MergedTierOf.ContainsKey(lodge) && m_OffSeason.IsClosedByResort(lodge))
                    m_Work[resort].LodgesClosedByResort++;
                if (!free && resort < resorts && m_NoRoad.Contains(lodge))
                {
                    // The same lodge set as the aggregate's Lodges count, so LodgesNoRoad <= Lodges.
                    Entity first = m_Work[resort].LodgeNoRoad;
                    if (m_Work[resort].LodgesNoRoad == 0 || lodge.Index < first.Index ||
                        (lodge.Index == first.Index && lodge.Version < first.Version))
                        m_Work[resort].LodgeNoRoad = lodge;
                    m_Work[resort].LodgesNoRoad++;
                }
            }
        }

        /// <summary>The monthly merge fees of the merged buildings billed in <paramref name="sign"/>'s area (MergeRules.Billed), this
        /// rebuild's views.</summary>
        private float MergedFeesOf(Entity sign)
        {
            float fees = 0f;
            for (int i = 0; i < m_MergedViews.Count; i++)
            {
                if (m_MergedViews[i].Sign == sign && MergeRules.Billed(m_MergedViews[i].State) && EntityManager.Exists(m_MergedViews[i].Building))
                    fees += m_Merge.MonthlyFeeOf(m_MergedViews[i].Building, m_MergedViews[i].Tier);
            }
            return fees;
        }

        /// <summary>The hotels of <paramref name="sign"/>'s area together (SkiHotelSystem): the people of the tourist households renting there, the rooms
        /// rented (one per household) and all their rooms. All -1 when the area has none.</summary>
        private void HotelRentersOf(Entity sign, out int people, out int rented, out int rooms)
        {
            m_Hotels.Watch();
            if (!m_Hotels.Totals(sign, out _, out rooms, out rented, out people))
                people = rented = rooms = -1;
        }

        /// <summary>The top-level ski schools linked to <paramref name="sign"/> (Entity.Null = linked to none) in the last
        /// CopyTopLevelLinks (m_TopLevel, this rebuild, school prefabs only): live ones (exists, not Deleted / Temp), those whose
        /// Building.m_RoadEdge is Null, and the lowest (Index, Version) of each (stable subjects). Main thread, a handful of
        /// entities.</summary>
        private void SchoolFacts(Entity sign, out int count, out Entity first, out int noRoad, out Entity firstNoRoad)
        {
            count = noRoad = 0;
            first = firstNoRoad = Entity.Null;
            HashSet<Entity> schoolPrefabs = m_PrefabCatalog.SchoolPrefabSet;
            for (int t = 0; t < m_TopLevel.Count; t++)
            {
                Entity school = m_TopLevel[t];
                if (m_TopLevelSigns[t] != sign || school == Entity.Null || !EntityManager.Exists(school) ||
                    EntityManager.HasComponent<Deleted>(school) || EntityManager.HasComponent<Temp>(school) ||
                    !EntityManager.TryGetComponent(school, out PrefabRef schoolRef) || !schoolPrefabs.Contains(schoolRef.m_Prefab))
                    continue;
                count++;
                if (first == Entity.Null || Lower(school, first))
                    first = school;
                if (EntityManager.TryGetComponent(school, out Building building) && building.m_RoadEdge == Entity.Null)
                {
                    noRoad++;
                    if (firstNoRoad == Entity.Null || Lower(school, firstNoRoad))
                        firstNoRoad = school;
                }
            }
        }

        /// <summary>Ski Bus Stops without a bus for one reason, and the lowest entity of them. Stuck, for a traffic jam: SkiBusCardRules.HeldUp of that one. A stop without a bus today
        /// comes first.</summary>
        private struct StopsWithoutBus
        {
            public int Count, Stuck;
            public Entity First;

            public void Add(Entity stop, int stuck)
            {
                Count++;
                bool worse = (stuck == 0) != (Stuck == 0) ? stuck == 0 : Lower(stop, First);
                if (First != Entity.Null && !worse)
                    return;
                First = stop;
                Stuck = stuck;
            }

            public void Add(Entity stop)
            {
                Count++;
                if (First == Entity.Null || Lower(stop, First))
                    First = stop;
            }
        }

        /// <summary>The open Ski Bus Stops of <paramref name="sign"/> from which no bus drives, for the reasons that have a problem row (SkiBusDesk).
        /// Nothing without a bus system, and nothing about a stop it does not know.</summary>
        private void BusFacts(Entity sign, bool asked, out StopsWithoutBus lodgeNoRoad, out StopsWithoutBus noWay, out StopsWithoutBus tooLong,
                              out StopsWithoutBus traffic)
        {
            lodgeNoRoad = noWay = tooLong = traffic = default;
            if (!asked || SkiBusDesk.Current == null)
                return;
            HashSet<Entity> stops = m_PrefabCatalog.DepotPrefabSet;
            for (int t = 0; t < m_TopLevel.Count; t++)
            {
                Entity stop = m_TopLevel[t];
                if (m_TopLevelSigns[t] != sign || stop == Entity.Null || !EntityManager.Exists(stop) ||
                    EntityManager.HasComponent<Deleted>(stop) || EntityManager.HasComponent<Temp>(stop) || EntityManager.HasComponent<Destroyed>(stop) ||
                    !EntityManager.TryGetComponent(stop, out PrefabRef stopRef) || !stops.Contains(stopRef.m_Prefab) ||
                    !EntityManager.TryGetComponent(stop, out Building building) || BuildingUtils.CheckOption(building, BuildingOption.Inactive) ||
                    !SkiBusDesk.TryCard(stop, out SkiBusCard card))
                    continue;
                if (card.Why == BusWhyNot.LodgeNoRoad)
                    lodgeNoRoad.Add(stop);
                else if (card.Why == BusWhyNot.NoWay)
                    noWay.Add(stop);
                else if (card.Why == BusWhyNot.TooLong)
                    tooLong.Add(stop);
                else if (SkiBusCardRules.HeldUp(card) is int stuck && stuck >= 0)
                    traffic.Add(stop, stuck);
            }
        }

        /// <summary>The sign's saved History month before the month in progress (HubRules.IsSavedLastMonth: that key, not a gap). Main thread,
        /// a buffer read; false without a history buffer or that month.</summary>
        private bool SavedLastMonth(Entity sign, out SkiResortHistoryMonth month)
        {
            month = default;
            if (sign == Entity.Null || !EntityManager.HasBuffer<SkiResortHistoryMonth>(sign))
                return false;
            int nowKey = SkiMoneyRules.MonthKey(m_TimeSystem.year, m_TimeSystem.normalizedDate);
            DynamicBuffer<SkiResortHistoryMonth> buf = EntityManager.GetBuffer<SkiResortHistoryMonth>(sign, true);
            for (int i = buf.Length - 1; i >= 0; i--)
            {
                SkiResortHistoryMonth m = buf[i];
                if (m.m_MonthKey < nowKey - 1)
                    break;
                if (HubRules.IsSavedLastMonth(m.m_MonthKey, m.IsGap, nowKey))
                {
                    month = m;
                    return true;
                }
            }
            return false;
        }

        /// <summary>True when a top-level ski school linked to <paramref name="sign"/> is closed by the resort for the off-season.</summary>
        private bool SchoolClosedByResort(Entity sign)
        {
            HashSet<Entity> schoolPrefabs = m_PrefabCatalog.SchoolPrefabSet;
            for (int t = 0; t < m_TopLevel.Count; t++)
            {
                Entity school = m_TopLevel[t];
                if (m_TopLevelSigns[t] != sign || school == Entity.Null || !EntityManager.Exists(school) ||
                    EntityManager.HasComponent<Deleted>(school) || EntityManager.HasComponent<Temp>(school) ||
                    !EntityManager.TryGetComponent(school, out PrefabRef schoolRef) || !schoolPrefabs.Contains(schoolRef.m_Prefab))
                    continue;
                if (m_OffSeason.IsClosedByResort(school))
                    return true;
            }
            return false;
        }

        private static bool Lower(Entity a, Entity b) => a.Index < b.Index || (a.Index == b.Index && a.Version < b.Version);

        /// <summary>Identity, membership and run parts, snow, costs, the run tops for the served rule, and the per-area sums.</summary>
        private void CollectRuns(int resorts)
        {
            int count = m_Catalog.RowCount;
            long tp = Stopwatch.GetTimestamp();
            for (int i = 0; i < count; i++)
            {
                SkiRunCatalogSystem.RunRow row = m_Catalog.GetRow(i);
                int resort = row.Gate == Entity.Null ? -1 : m_Index.IndexOf(ToRef(row.Gate));
                bool bound = resort >= 0 && resort < resorts;
                if (!bound)
                    resort = -1;
                float ha = 0f, cost = 0f;
                RunSnow snow = default;
                // A cat track counts minimally (RunKindRules): a member (RunsOpen / RunsPartly / RunValueFull / Status) and a RunIn
                // (Runs, Rated, the difficulty bar, length, area). It is never injected: no snow aggregate, no TopM, and NaN heights in its RunIn so the
                // hub's vertical stays the score's (SkiResortScore keeps it out of the vertical too). It follows the snowmaking rules otherwise. While its
                // guns can run it bills grooming on its plan area, plus snowmaking while its guns build made snow: SkiRunUpkeepSystem.TrackUpkeepOf, the
                // number the charge bills. The Cat tracks row holds grooming and snowmaking, the Lights row its lights (once). A track whose gun value is
                // Off has no guns: no bill, no gun line. A lit track adds the lights rate on its plan area in its season, whatever
                // its gun switch, in the Lights row (SkiRunUpkeepRates.TrackLitHa).
                bool catTrack = row.Kind == (int)RunKind.CatTrack;
                bool trackGunsOn = catTrack && m_RunProps.CatTrackGunsOn(row.Entity);
                if (bound && catTrack)
                {
                    snow = m_Injection.GetRunSnow(row.Entity, (RunKind)row.Kind, row.NodeBottomM, row.NodeTopM);   // the estimate: never injected
                    // The charge's gate: the model's reach by the air at the track now while the injection runs, else the day mean.
                    bool trackInSeason = m_Injection.CatTrackGunsCanRun(row.Entity, row.NodeBottomM, row.NodeTopM);
                    RunUpkeep track = SkiRunUpkeepSystem.TrackUpkeepOf(m_Injection, m_RunProps, row);   // the charge's own rule
                    if (track.LitHa > 0f)
                    {
                        ref AreaWork work = ref m_Work[resort];
                        cost += track.Lights;
                        work.HaLit += track.LitHa;
                        work.CostLights += track.Lights;
                    }
                    if (trackGunsOn && trackInSeason)
                    {
                        ref AreaWork work = ref m_Work[resort];
                        ha = track.GroomedHa;
                        cost += track.Grooming + track.Snowmaking;
                        work.AnyGunOn = true;
                        work.HaCatTracks += ha;
                        work.CostCatTracks += track.Grooming + track.Snowmaking;
                    }
                }
                else if (bound)
                {
                    ref AreaWork work = ref m_Work[resort];
                    snow = m_Injection.GetRunSnow(row.Entity, (RunKind)row.Kind, row.NodeBottomM, row.NodeTopM);
                    work.Snow.Add(row.AreaM2, snow.Share, snow.MeanDepthM, snow.Source == RunSnowSource.Estimated);
                    if (!row.Features.Groomed)
                    {
                        // Natural runs bill nothing: their plan area is reported apart.
                        if (SkiMath.IsFinite(row.AreaM2) && row.AreaM2 > 0f)
                            work.HaNatural += row.AreaM2 / 10000f;
                    }
                    else
                    {
                        // By feature, capped at the run's plan area: the one rule SkiRunUpkeepSystem charges (SkiSnowInjectionSystem.PisteUpkeep).
                        // Grooming and lights bill a gun run's texels at depth too. Snowmaking bills only where its guns make snow. Attribution is
                        // first-claim in chunk order, so a run fully under an earlier-scheduled run, or narrower than the texel grid, can read 0.
                        RunUpkeep u = m_Injection.PisteUpkeep(row.Entity, row.Features, row.AreaM2);
                        ha = u.GroomedHa;
                        cost = u.Total;
                        if (row.Features.Snowmaking && u.SnowmakingHa > 0f)
                            work.AnyGunOn = true;
                        work.HaGroomed += u.GroomedHa;
                        work.HaSnowmaking += u.SnowmakingHa;
                        work.HaLit += u.LitHa;
                        work.CostGrooming += u.Grooming;
                        work.CostSnowmaking += u.Snowmaking;
                        work.CostLights += u.Lights;
                    }
                    if (SkiMath.IsFinite(row.TopM) && row.TopM > work.TopM)
                        work.TopM = row.TopM;
                    if (row.Features.Snowmaking)
                        work.AnyGunRun = true;
                }
                Part(m_RunPartTicks, RunPartSnow, ref tp);

                // Member: the score has a view of this run for its own bound sign (a stale view of a re-linked run is not a member of the new
                // area). Members are always bound.
                SkiResortScore.RunPart part = default;
                bool member = false, served = false;
                double openNow = 0.0;   // the open factor from this read's snow (HubRules.LiveOpenFactor), not the score's last pass
                if (bound && m_Attractiveness.TryGetRunScore(row.Entity, out SkiResortAttractivenessSystem.RunScoreView view) &&
                    view.Sign == row.Gate)
                {
                    member = true;
                    part = view.Part;
                    served = view.Input.Served;
                    openNow = HubRules.LiveOpenFactor(snow.Multiplier);
                    ref AreaWork work = ref m_Work[resort];
                    if (openNow >= 1.0)
                        work.RunsOpen++;
                    else if (openNow > 0.0)
                        work.RunsPartly++;
                    if (catTrack)
                    {
                        if (openNow >= 1.0)
                            work.CatTracksOpen++;
                        else if (openNow > 0.0)
                            work.CatTracksPartly++;
                        if (!served)
                            work.CatTracksUnserved++;
                        if (view.Input.State == SkiResortScore.BandState.Rated && view.Input.Band == SkiResortScore.BandFlat)
                            work.CatTracksFlat++;
                    }
                    work.RunsValueFull += HubRules.RunValueFull(in part);
                }
                Part(m_RunPartTicks, RunPartScore, ref tp);

                m_RunProps.TryGetSpacing(row.Entity, out int gunSpacing, out int lightSpacing);
                // a trail's features are flags (on / off at the density's spacing), not a per-run spacing: the spacing in use, 0 = off,
                // -1 = its kind carries none (natural, bowl). And its snow marks from the per-segment model.
                int trailKind = 0, thinM = 0, thinCount = 0, icyM = 0;
                bool signsOff = false, closed = false;
                int trailFlags = 0;
                bool park = false;
                int parkSize = 0, parkFeatures = 0;
                if (row.IsTrail && EntityManager.TryGetComponent(row.Entity, out SkiTrail trail))
                {
                    trailKind = trail.m_Kind;
                    trailFlags = trail.m_Flags;
                    signsOff = (trail.m_Flags & TrailRules.FlagSignsOff) != 0;
                    closed = TrailRules.PlayerClosed(trail.m_Flags);
                    park = (trail.m_Flags & TrailRules.FlagPark) != 0;
                    if (EntityManager.HasBuffer<SkiTrailFeature>(row.Entity))
                    {
                        DynamicBuffer<SkiTrailFeature> fb = EntityManager.GetBuffer<SkiTrailFeature>(row.Entity, true);
                        parkFeatures = fb.Length;
                        for (int k = 0; k < fb.Length; k++)
                            parkSize = Math.Max(parkSize, TerrainParkRules.SpecOf(fb[k].m_Kind, fb[k].m_Size)?.SizeClass ?? 0);
                    }
                    TrailFeatureSpacing(trail, out gunSpacing, out lightSpacing);
                    if (TrailSnow?.ModelOf(row.Entity) is TrailSnowModel tm)
                        TrailMapRules.SnowMarks(tm.Flags, tm.Count, tm.StepM, TrailSnowRules.SegBare, TrailSnowRules.SegIcy, m_StretchScratch,
                            out thinM, out thinCount, out icyM);
                }
                Part(m_RunPartTicks, RunPartTrail, ref tp);
                ParkWaitInfo pw = park ? ParkFeatureSystem.Current?.WaitOfTrail(row.Entity) ?? default : default;   // why a built feature waits
                m_RunIn.Add(new SkiResortAggregate.RunIn
                {
                    Resort = resort,
                    RateState = row.RateState,
                    Band = row.Band,
                    CatTrack = catTrack,
                    EuGreen = row.Band == 1 && DisplayUnits.EuClassOf(row.Band, row.GradePct) == EuClass.Green,
                    LengthM = row.LengthM,
                    AreaM2 = row.AreaM2,
                    TopM = catTrack ? float.NaN : row.TopM,
                    BottomM = catTrack ? float.NaN : row.BottomM,
                    CostMonth = cost,
                    SnowHa = ha,
                    Cover = float.NaN, // the aggregate's snow fields are unused
                    NaturalCover = float.NaN,
                });
                // a trail without a name pick or a player name shows "Trail {N}" with N = its saved number while Options "Trail numbers" is
                // on (one number, no prefix). A pool name ("Falcon Plunge") or a custom name takes the prefix in the UI.
                int savedNumber = row.IsTrail ? TrailNumberSystem.Current?.ShownNumberOf(row.Entity) ?? 0 : 0;
                bool defaultName = TrailNumberRule.NameHoldsNumber(row.IsTrail, row.NameIsOrdinal, row.CustomName, savedNumber,
                    Mod.Settings == null || Mod.Settings.ShowTrailNumbers);
                Entity joinTop = Entity.Null, joinBottom = Entity.Null;
                Part(m_RunPartTicks, RunPartRows, ref tp);
                if (trailKind > 0)
                    m_FrozenTrails.LooseEndsOf(row.Entity, out joinTop, out joinBottom);
                int roadCost = -1, digCost = -1;
                if (trailKind > 0 && !m_FrozenTrails.TryRoadPrice(row.Entity, false, out roadCost))
                    roadCost = -1;
                if (roadCost >= 0)
                    m_FrozenTrails.TryRoadPrice(row.Entity, true, out digCost);
                Part(m_RunPartTicks, RunPartLoose, ref tp);
                m_RunsNext.Add(new RunStats
                {
                    Entity = row.Entity,
                    Name = defaultName ? m_Catalog.OrdinalNameOf(savedNumber) : row.Name,
                    DefaultName = defaultName,
                    Kind = row.Kind,
                    Bound = row.Bound,
                    LengthM = row.LengthM,
                    DropM = row.DropM,
                    AreaM2 = row.AreaM2,
                    Sign = bound ? row.Gate : Entity.Null,
                    Ordinal = row.Ordinal,
                    CustomName = row.CustomName,
                    Band = row.Band,
                    GradePct = row.GradePct,
                    SteepestPct = row.SteepestPct,
                    Easier = row.Easier,
                    Approx = row.Approx,
                    Member = member,
                    Served = member && served,
                    ServedBy = Entity.Null, // filled by AssignServedLifts
                    ValueFull = member ? (float)HubRules.RunValueFull(in part) : 0f,
                    BandValue = member ? (float)part.BandValue : 0f,
                    SizeFactor = member ? (float)part.SizeFactor : 0f,
                    TypeFactor = member ? (float)part.TypeFactor : 0f,
                    ServedFactor = member ? (float)part.ServedFactor : 0f,
                    GunSpacingM = gunSpacing,
                    LightSpacingM = lightSpacing,
                    PaidSteps = EntityManager.TryGetComponent(row.Entity, out SkiRunBinding binding) ? binding.m_Flags & SkiRunFees.PaidSteps : 0,
                    TrailKind = trailKind,
                    SignsOff = signsOff,
                    Closed = closed,
                    Number = savedNumber,
                    Park = park,
                    ParkSize = parkSize,
                    ParkFeatures = parkFeatures,
                    ParkStanding = park ? ParkFeatureSystem.Current?.StandingFeatures(row.Entity) ?? 0 : 0,
                    ParkUpkeep = park ? ParkFeatureSystem.Current?.MonthlyUpkeep(row.Entity) ?? 0 : 0,
                    ParkWait = (int)pw.Why,
                    ParkWaitNowCm = (int)pw.Why == 2 && pw.NowM >= 0f ? (int)math.round(pw.NowM * 100f) : -1,
                    ParkWaitNeedCm = (int)pw.Why == 2 ? (int)math.round(pw.NeedM * 100f) : 0,
                    JoinTop = joinTop,
                    JoinBottom = joinBottom,
                    ClimbM = trailKind > 0 ? m_FrozenTrails.ClimbMetersOf(row.Entity) : 0,
                    RoadCost = roadCost,
                    DigCost = digCost,
                    Refund = trailKind > 0 && EntityManager.TryGetComponent(row.Entity, out SkiTrail paidTrail) ? TrailRules.Refund(paidTrail.m_Paid) : 0,
                    Undo = trailKind > 0 && m_FrozenTrails.UndoIsOf(row.Entity),
                });
                Part(m_RunPartTicks, RunPartRows, ref tp);
                int hazard = 0, hazardUntil = -1, hazardLevel = -1;   // a trail only; a run area carries no hazard
                if (trailKind > 0 && SkiHazardSystem.Current != null)
                    hazard = (int)SkiHazardSystem.Current.TrailHub(row.Entity, m_Simulation.frameIndex, SkiDayRules.HourOf(m_TimeSystem.normalizedTime) * 60.0,
                        out hazardUntil, out hazardLevel);
                // the end of a control helps only when the trail takes skiers then: -2 = it opens no more that day, -1 = the night says it all
                if (hazard == (int)HazardReason.Control)
                {
                    ControlWords words = DaylightRules.ControlWordsOf(hazardUntil, SkiDayRules.HourOf(m_TimeSystem.normalizedTime), lightSpacing > 0,
                        Daylight.Today, bound && AreaOutOfHours(row.Gate), bound && m_Seasons.IsOverByMorning(row.Gate));
                    hazardUntil = DaylightRules.HubUntil(words, hazardUntil, SkiHazardSystem.Current.IsHeld(row.Entity));
                }
                if (bound && hazard == (int)HazardReason.Danger)
                    m_Work[resort].HazardClosed++;
                else if (bound && hazard == (int)HazardReason.Debris)
                    m_Work[resort].HazardDebris++;
                // a trail counted open by its snow that takes no skiers now (the player's Close or a hazard)
                if (member && openNow >= 1.0 && trailKind > 0 && !HazardRules.TakesSkiers(trailFlags, SkiHazardSystem.Live, (HazardReason)hazard))
                {
                    m_Work[resort].RunsClosed++;
                    if (catTrack)
                        m_Work[resort].CatTracksClosed++;
                }
                else if (member && openNow >= 1.0 && lightSpacing <= 0)
                {
                    m_Work[resort].RunsUnlit++;
                    if (catTrack)
                        m_Work[resort].CatTracksUnlit++;
                }
                Part(m_RunPartTicks, RunPartHazard, ref tp);
                TrailSnowModel gunModel = TrailSnow?.ModelOf(row.Entity);   // a trail reads its own snow model, not the polygon runs' gun state
                RunGunWhy trailGunWhy = RunGunWhy.None;
                RunGroomWhy groomWhy = RunGroomWhy.None;
                int gunPct = 0, gunPlace = 0, groomPct = 100;
                if (gunModel != null)
                    trailGunWhy = TrailGunWhyOf(row.Entity, gunModel, bound && gunModel.Features.Snowmaking, out gunPct, out gunPlace);
                if (bound && !catTrack)
                    groomWhy = m_Operations.GroomWhyOf(row.Entity, out groomPct);
                m_RunLiveNext.Add(new RunLiveStats
                {
                    Entity = row.Entity,
                    OpenState = (int)HubRules.OpenStateOf(openNow, member),
                    OpenFactor = (float)openNow,
                    SnowPct = bound ? HubRules.Percent(snow.Share) : -1,
                    SnowEstimated = bound && snow.Source == RunSnowSource.Estimated,
                    ValueNow = member ? (float)part.Value : 0f,
                    CostMonth = (int)Math.Round(cost, MidpointRounding.AwayFromZero),
                    SnowDepthCm = bound && snow.Source == RunSnowSource.Measured ? HubRules.DepthCm(snow.MeanDepthM) : -1,
                    SnowGap = bound && snow.Source == RunSnowSource.Measured ? (int)snow.Gap : 0,   // GatingOff / Estimated: no gap line
                    Hazard = hazard,
                    HazardUntilMin = hazardUntil,
                    HazardLevel = hazardLevel,
                    ThinM = thinM,
                    ThinCount = thinCount,
                    IcyM = icyM,
                    GunWhy = gunModel != null
                        ? (int)trailGunWhy
                        : catTrack   // a track set to Off is not a gun run: no gun line
                            ? (int)TrackGunWhyOf(row, bound && trackGunsOn)
                            : (int)GunWhyOf(row.Entity, bound && row.Features.Snowmaking),
                    GunPct = gunPct,
                    GunPlace = gunPlace,
                    GroomWhy = (int)groomWhy,
                    GroomPct = groomPct,
                });
                m_RunTops.Add(row.NodeTopPos);
                if (!m_FrozenTrails.IsFrozenArea(row.Entity) && !catTrack)
                    m_ReachTops.Add(row.NodeTopPos);   // an old run waiting for the conversion takes no skier, a cat track is no trail
                m_RunOutlines.Add(row.OutlineXZ); // the catalog row's arrays, by reference (the link graph keeps while they are unchanged)
                m_RunHeights.Add(row.OutlineY);
                m_RunAreas.Add(bound ? resort : -1);
                Part(m_RunPartTicks, RunPartLive, ref tp);
            }
        }

        /// <summary>A trail's snow-gun line (HubRules.TrailGunWhyOf) from its snow model. The polygon runs' per-run gun state is never filled
        /// for a trail, so reading it left the line on Waiting for good.</summary>
        private RunGunWhy TrailGunWhyOf(Entity trail, TrailSnowModel model, bool gunRun, out int pct, out int place)
        {
            PumpSupply pumps = m_Operations.PumpSupplyOf(trail, model, out place);
            RunGunWhy why = HubRules.TrailGunWhyOf(gunRun, m_SnowLine.IsSnowGatingEnabled(), m_Seasons.GunsMayRun(m_Seasons.AreaOf(trail)), model.NaturalKnown,
                                                   TrailSnowRules.AnyMaking(model), TrailSnowRules.GunsFilled(model), pumps);
            if (why != RunGunWhy.NoPump)
                place = 0;
            pct = why == RunGunWhy.Making ? math.clamp((int)math.round(model.GunShare * 100f), 1, 100) : 0;
            return why;
        }

        /// <summary>A cat track's snow-gun line. While the injection runs: its pack model (HubRules.TrackGunWhyOf: making, base reached or
        /// too warm by the air at the track now; Held is never sent). Otherwise the day-mean rule the track's open state then follows
        /// (CatTrackGunsCanRun through HubRules.GunWhyOf, never "deep enough").</summary>
        private RunGunWhy TrackGunWhyOf(in SkiRunCatalogSystem.RunRow row, bool gunRun)
        {
            bool gating = m_SnowLine.IsSnowGatingEnabled();
            if (m_Injection.TryGetCatTrackModel(row.Entity, out RunSnowRules.TrackMadeSnow made))
                return HubRules.TrackGunWhyOf(gunRun, gating, m_Injection.GunSeasonNow(row.Entity), m_Injection.GunSeasonKnown, made.GunShare,
                                              RunSnowRules.TrackGunsBuilding(made), false);
            return HubRules.GunWhyOf(gunRun, gating, m_Injection.GunSeasonNow(row.Entity), m_Injection.GunSeasonKnown, true,
                                     gunRun && m_Injection.CatTrackGunsCanRun(row.Entity, row.NodeBottomM, row.NodeTopM));
        }

        /// <summary>The run's snow-gun line (HubRules.GunWhyOf) from the injection's per-run gun state and season.</summary>
        private RunGunWhy GunWhyOf(Entity run, bool gunRun)
        {
            if (!gunRun)
                return RunGunWhy.None;
            bool known = m_Injection.TryGetRunGunState(run, out SnowGunPlumeRules.GunState state, out float _) &&
                         state != SnowGunPlumeRules.GunState.Unknown;
            m_Injection.TryGetRunGunsRunning(run, out bool runningNow);
            return HubRules.GunWhyOf(true, m_SnowLine.IsSnowGatingEnabled(), m_Injection.GunSeasonNow(run), known && m_Injection.GunSeasonKnown,
                                     state == SnowGunPlumeRules.GunState.Running, runningNow);
        }

        /// <summary>The census as served-rule lifts (power read now) and the rule over every run's top node. servedBy = the serving
        /// lift's row id when the run view says served.</summary>
        private void AssignServedLifts()
        {
            long t0 = Stopwatch.GetTimestamp(), tp = t0;
            m_Census.CopyServeLifts(m_ServeLifts, m_Chords);
            m_LiftCharge.MarkClosedForDay(m_ServeLifts);
            Part(m_ServePartTicks, ServePartCensus, ref tp);
            // The same rule call as the attraction path (a run skiers get onto downhill from a served run is served). Served itself
            // comes from the attraction's view. This call fills servedBy: a linked run shows the lift of the run it is served through.
            m_LinksRebuilt = m_RunLinks.Build(m_RunOutlines, m_RunHeights, m_RunAreas);
            Part(m_ServePartTicks, ServePartLinks, ref tp);
            // Cat tracks carry service level or downhill along themselves (the track mask). So one that crosses a run below where
            // skiers get on serves it. One above them does not.
            m_TrackRuns.Clear();
            bool anyTrack = false;
            for (int i = 0; i < m_RunsNext.Count; i++)
            {
                bool track = RunKindRules.IsCatTrackLink(m_RunsNext[i].Kind);
                m_TrackRuns.Add(track);
                anyTrack |= track;
            }
            LiftServedRule.AssignLinked(m_RunTops, m_RunLinks, m_ServeLifts, m_Chords, m_ServingLift, m_ServingDistance,
                                        m_ServedCount, m_ServedRoot, m_ServedVia, anyTrack ? m_TrackRuns : null);
            Part(m_ServePartTicks, ServePartAssign, ref tp);
            // The lift row's run count: reach alone, power ignored. A lift with no power or power pending shows the runs it would serve
            // (its status word says No power); the power-gated m_ServedCount stays for service only
            LiftServedRule.CountInReach(m_ReachTops, m_ServeLifts, m_Chords, m_InReachCount);   // frozen old runs left out
            for (int i = 0; i < m_RunsNext.Count && i < m_ServingLift.Count; i++)
            {
                RunStats r = m_RunsNext[i];
                int root = m_ServedRoot[i];
                int l = root >= 0 ? m_ServingLift[root] : -1;
                // A cat track is a member. Its Served comes from the attraction's view like every run's (the same
                // downhill rule runs there). A lift's "runs served" counts it.
                if (r.Served && l >= 0 && l < m_ServeLifts.Count)
                    r.ServedBy = ToEntity(m_ServeLifts[l].Id);
                m_RunsNext[i] = r;
            }
            Part(m_ServePartTicks, ServePartReach, ref tp);
            m_LastServeMs = SkiFrameCost.Ms(t0);
        }

        /// <summary>Lift rows from the census, resolved to a resort and named, plus stations, power, status, ride time, runs served and the
        /// charge.</summary>
        private void CollectLifts(int resorts)
        {
            m_CensusRows.Clear();
            m_RowBase.Clear();
            m_RowTop.Clear();
            m_Census.CopyRows(m_CensusRows);
            m_CensusResort.Clear(); // census row -> resort (the area filter of SummitServed / IfLodgesOn)
            m_BaseUse.Clear();
            m_TopUse.Clear();
            m_LongLineNext.Clear();
            bool numbered = m_LiftNumbers.NumbersNow(m_LiftOrdinals) && m_LiftOrdinals.Count == m_CensusRows.Count;   // per census row
            for (int k = 0; k < m_CensusRows.Count; k++)
            {
                LiftCensus.Row c = m_CensusRows[k];
                if (!c.Base.IsNull)
                {
                    Entity b = ToEntity(c.Base);
                    m_BaseUse[b] = m_BaseUse.TryGetValue(b, out int u) ? u + 1 : 1;
                }
                if (!c.Top.IsNull)
                {
                    Entity t = ToEntity(c.Top);
                    m_TopUse[t] = m_TopUse.TryGetValue(t, out int u) ? u + 1 : 1;
                }
            }
            for (int k = 0; k < m_CensusRows.Count; k++)
            {
                LiftCensus.Row c = m_CensusRows[k];
                Entity id = ToEntity(c.Id), baseStation = ToEntity(c.Base), topStation = ToEntity(c.Top);
                float baseTipY = StubTip(baseStation, out float2 baseXz);
                float topTipY = StubTip(topStation, out float2 topXz);
                float2 at;
                if (!c.Base.IsNull && SkiMath.IsFinite(baseTipY))
                    at = baseXz;
                else if (!c.Top.IsNull && SkiMath.IsFinite(topTipY))
                    at = topXz;
                else
                    at = AnchorEdgeStart(id);
                int resort = -1;
                if (m_Index.TryResolve(at, SkiRunOwnershipSystem.TetherMeters, out EntityRef sign, out float _))
                    resort = m_Index.IndexOf(sign);
                if (resort >= resorts)
                    resort = -1;
                m_CensusResort.Add(resort);
                // The row's lift type. null = untyped (NoType).
                LiftTypeDef typeDef = SkiCatalog.LiftByIndex(c.Type);
                // A Shuttle row (the tram) reads TramShuttleSystem instead of ChairPin's loop. Every Loop row below is the plain loop
                // computation.
                bool shuttleRow = typeDef != null && typeDef.Mover == MoverKind.Shuttle;
                bool shuttlePath = false;
                ShuttleView shuttle = default(ShuttleView);

                int riding = 0;
                double loopM = 0.0;
                float speedMps = typeDef != null ? typeDef.SpeedMps : 0f;   // a loop at a mid station runs a little beside it
                bool loop = false;
                byte state;
                bool complete = c.State == LiftCensus.State.Complete;
                switch (c.State)
                {
                    case LiftCensus.State.Complete when shuttleRow:
                        // State 0 = a shuttle path with >= 1 cabin on it (status Running, or NoPower when unpowered: the mover holds the cabins at
                        // their terminals). State 1 = Complete without a path or without cabins (ChairsStopped when powered, HubRules.LiftStatusOf).
                        // Unregistered mover gives 1.
                        shuttlePath = m_Tram != null && m_Tram.TryGetShuttle(baseStation, topStation, out shuttle);
                        riding = shuttlePath ? shuttle.CabinsOnPath : 0;
                        state = (byte)(shuttlePath && riding > 0 ? 0 : 1);
                        break;
                    case LiftCensus.State.Complete:
                        loop = m_ChairPin.TryGetLoop(baseStation, topStation, out riding, out loopM, out float loopMps);
                        if (loop && loopMps > 0f)
                            speedMps = loopMps;
                        state = (byte)(loop && riding > 0 ? 0 : 1);
                        if (!loop)
                            riding = 0;
                        break;
                    case LiftCensus.State.Open:
                        // A complete lift that lost a station keeps its key and opens. The hub says "not connected to a station at both ends" (3) for
                        // it, not "a section is missing" (2).
                        state = (byte)(IsLive(baseStation) && IsLive(topStation) ? 2 : 3);
                        break;
                    case LiftCensus.State.Unfinished:
                        state = 3;
                        break;
                    default:
                        state = 4;
                        break;
                }
                // Display only (the hub and the area sum, no rule reads it): riding x the row type's seats x speed x 3600 / loop for a Loop
                // type. -1 for a Shuttle type (below) or an untyped row.
                float capacity = riding > 0 && loopM > 0.0 && typeDef != null && typeDef.Mover == MoverKind.Loop
                    ? (float)(riding * typeDef.SeatsPerCarrier * (double)speedMps * 3600.0 / loopM)
                    : -1f;
                // The tram's numbers come from the mover's own profile (ShuttleProfile via HubRules). Capacity only for state 0 (cabins on a
                // path) and only while the mover is Running. Ride time whenever a path exists. PathM is the mover's mean dock-to-dock length
                // (ShuttleView).
                float rideTimeS = complete && loop && typeDef != null ? HubRules.RideTimeS((float)loopM, speedMps) : -1f;
                int chairs = c.Chairs;
                if (shuttleRow)
                {
                    // Capacity is a property of the lift, not of the hour: any path with cabins (state 0) has it, Running or Held. A
                    // Held tram at night kept the area total from 12,540 to 10,806 overnight. An unpowered tram (Held for power) still adds
                    // nothing: LiftCapacityShown below drops every row that does not carry (power, the no-open-run hold).
                    capacity = state == 0
                        ? HubRules.ShuttleCapacityPerHour(riding, typeDef.SeatsPerCarrier, (float)shuttle.PathM, typeDef.SpeedMps,
                                                          typeDef.AccelMps2, typeDef.DwellS)
                        : -1f;
                    rideTimeS = shuttlePath
                        ? HubRules.ShuttleRideTimeS((float)shuttle.PathM, typeDef.SpeedMps, typeDef.AccelMps2, typeDef.DwellS)
                        : -1f;
                    // A tram edge carries no carrier sub-objects (the census Row.Chairs is edge-based, 0): the row's "chairs" are the cabins hosted
                    // on its base station.
                    chairs = m_Tram != null && baseStation != Entity.Null ? m_Tram.CabinsHostedBy(baseStation) : 0;
                }

                float rated = complete ? LiftPitchRules.RatedPerHour(typeDef, capacity, c.LengthM) : -1f;   // before the gates below

                // Power and counted: the score's view keyed by (row id, row top). A Complete row with no view uses the hub's own CopyServeLifts
                // read. Not Complete is powered (not read).
                bool powered = true, counted = false;
                bool serveRow = k < m_ServeLifts.Count && m_ServeLifts[k].Id == c.Id && m_ServeLifts[k].Top == c.Top;
                if (complete)
                {
                    if (m_Attractiveness.TryGetLiftScore(id, topStation, out SkiResortAttractivenessSystem.LiftScoreView lv))
                    {
                        powered = lv.Powered;
                        counted = lv.Counted;
                    }
                    else if (serveRow)
                    {
                        powered = m_ServeLifts[k].Power != LiftPower.NoPower;
                    }
                }
                // A lift that does not carry has no capacity: -1 ("–"), left out of the area total below. LiftServedRule.Carries = complete,
                // powered at its base station (the census reads only the base's consumer) and not closed. Status, chairs and ride time are
                // untouched. capacity is first read after this line (the area sum, CapacityPerHour), so both see the gate. A carrying row gets
                // its float back bit for bit (HubRules.LiftCapacityShown, ResortBatch HK-1). A row that is not Complete already has -1 (riding
                // 0, state != 0). closed is the charge system's settled "no open run in its ski area" flag (LiftCharge.Closed, one game hour of
                // hysteresis). ChairPinSystem.IsLoopClosed and TramShuttleSystem.IsClosed use the same read, so the hub's "–" and the stopped
                // carriers agree. Read before Carries.
                int costMonth = -1, costRunning = -1, costClosed = -1;
                bool reduced = false, billedClosed = false;
                bool closed = false, seasonClosed = false, nightElsewhere = false, sights = false;
                if (m_LiftCharge.TryGetLift(id, topStation, out SkiLiftChargeSystem.LiftCharge lc))
                {
                    costMonth = RoundToInt(lc.RatePerMonth);
                    reduced = lc.Billing != SkiMoneyRules.LiftBilling.Full;
                    billedClosed = lc.Billing == SkiMoneyRules.LiftBilling.ClosedByPlayer;
                    if (complete)
                    {
                        SkiLiftChargeSystem.MonthCosts(lc, out float running, out float held);
                        costRunning = RoundToInt(running);
                        costClosed = RoundToInt(held);
                    }
                    closed = lc.Closed;
                    nightElsewhere = lc.NightElsewhere;
                    sights = lc.Sights;
                    seasonClosed = lc.SeasonClosed;   // its area is closed for the season (the summer tram included)
                }
                bool carries = LiftServedRule.Carries(complete, powered, closed);
                capacity = HubRules.LiftCapacityShown(capacity, carries);

                bool longLine = false;
                int lineN = 0;
                // Per area (Not linked = the last work row).
                ref AreaWork work = ref m_Work[resort >= 0 ? resort : resorts];
                if (rated > 0f)
                {
                    work.Rated += rated;
                    work.AnyRated = true;
                }
                if (state == 0 || state == 1)
                {
                    work.CompleteLifts++;
                    // a complete lift that takes no riders now (the area's "no open run" hold, or a boarding close); no
                    // power or stopped chairs too (HubRules.LiftCarriesNow), so the Lifts tile never counts a lift that carries nobody
                    LiftClosedWhy why = Riders != null ? Riders.ClosedWhyOf(id) : LiftClosedWhy.None;
                    bool takesRiders = HubRules.LiftCarriesNow(state, carries, why);
                    if (!takesRiders)
                        work.LiftsClosed++;
                    longLine = LongLineOf(baseStation, typeDef, state, takesRiders, capacity, out lineN);
                    // a lift the player closed, a storm hold, debris or a blocked top shows no capacity (the night keeps it on
                    // the row: HubRules.LiftCapacityNow). The area total is "Capacity, running lifts": only the lifts that take riders now
                    capacity = HubRules.LiftCapacityNow(capacity, why);
                    float running = HubRules.RunningCapacity(capacity, takesRiders);
                    if (running >= 0f)
                    {
                        work.Capacity += running;
                        work.AnyCapacity = true;
                    }
                }

                m_LiftIn.Add(new SkiResortAggregate.LiftIn
                {
                    Resort = resort,
                    Id = c.Id,
                    State = state,
                    Chairs = chairs,
                    LengthM = c.LengthM,
                    RiseM = c.RiseM,
                    BaseTipY = baseTipY,
                    TopTipY = topTipY,
                });
                m_LiftsNext.Add(new LiftStats
                {
                    Entity = id,
                    Top = topStation,
                    Below = baseStation != Entity.Null ? m_Mid.LowerBaseOf(baseStation) : Entity.Null,
                    Sights = sights,
                    Summer = !MidStationRules.SummerRides || m_Mid.UpperBaseOf(baseStation) == Entity.Null ? -1 : m_Mid.SummerOpen(baseStation) ? 1 : 0,
                    Sign = resort >= 0 ? m_SignEntities[resort] : Entity.Null,
                    State = state,
                    Sections = c.Sections,
                    Towers = c.Towers,
                    Chairs = chairs,
                    ChairsRiding = riding, // a Shuttle row: the cabins on its path (ShuttleView.CabinsOnPath)
                    Gaps = c.Gaps,
                    TowersRemoved = c.TowersRemoved,
                    LengthM = c.LengthM,
                    RiseM = c.RiseM,
                    HorizontalM = c.HorizontalM,
                    AlignKnown = c.AlignKnown,
                    AlignOffsetM = c.AlignOffsetM,
                    AlignYawDeg = c.AlignYawDeg,
                    CapacityPerHour = capacity,
                    RatedPerHour = rated,
                    HasBase = IsLive(baseStation),
                    HasTop = IsLive(topStation),
                    Powered = powered,
                    Counted = counted,
                    // closed (the held-closed flag read above) makes a held lift read Closed, not Running.
                    Status = (int)HubRules.LiftStatusOf(state, powered, closed, IsRuin(baseStation) || IsRuin(topStation)),
                    // Half the loop at the row type's speed. For a tram, the trip (the local rideTimeS above).
                    RideTimeS = rideTimeS,
                    // off-season (summer) a lift serves no open trail (no "skiers/h · 3 trails" on the July tram). A winter area that is only
                    // closed now (the night, a hold) still serves the trails in its reach: "Trails it serves" read 0 on every closed lift.
                    RunsServed = HubRules.LiftRunsServedShown(seasonClosed && resort >= 0 && SummerOf(m_SignEntities[resort]), serveRow && k < m_InReachCount.Count ? m_InReachCount[k] : 0),
                    Reaches = serveRow && k < m_InReachCount.Count && m_InReachCount[k] > 0,
                    SeasonClosed = seasonClosed,
                    NightElsewhere = nightElsewhere,
                    CostMonth = costMonth,
                    BilledReduced = reduced,
                    CostRunning = costRunning,
                    CostClosed = costClosed,
                    BilledClosed = billedClosed,
                    // The row's type, mixed flag, seats and speed.
                    Type = typeDef != null ? typeDef.Id : "",
                    TypeIndex = c.Type,
                    Mixed = c.Mixed,
                    Seats = typeDef != null ? typeDef.SeatsPerCarrier : 0,
                    SpeedMps = speedMps,
                    // The sharpest tower bend (census-decided, 0 = none over the warning angle).
                    BendTenths = LiftCensus.BendWarnTenths(c.BendDeg),
                    BendTower = c.BendTower,
                    BendNode = ToEntity(c.BendNode),
                    // The tower past its train's limits (census-decided, 0 = every train follows its rope).
                    TrainTower = c.TrainTower,
                    TrainNode = ToEntity(c.TrainNode),
                    // The lowest span under the floor (census-decided, LowSpan false = every span clears it).
                    LowSpan = c.LowSpan,
                    LowFrom = c.LowFrom,
                    LowTo = c.LowTo,
                    LowTenths = LiftCensus.LowTenths(c.LowClearM),
                    LowEdge = ToEntity(c.LowEdge),
                    LongLine = longLine,
                    Line = lineN,
                });
                m_RowBase.Add(baseStation);
                m_RowTop.Add(topStation);
            }
            MergeLoneStationPairs(numbered);
            (m_LongLine, m_LongLineNext) = (m_LongLineNext, m_LongLine);   // the lifts seen this pass keep their state, the rest are dropped

            // Names: each lift's saved number (LiftNumberSystem). While that system is off: per resort by top height, no-top last.
            if (!numbered)
                SkiResortAggregate.LiftOrdinals(m_LiftIn, m_LiftOrder, m_LiftOrdinals);
            for (int k = 0; k < m_LiftsNext.Count; k++)
            {
                LiftStats l = m_LiftsNext[k];
                string defaultName = LiftDefault(m_LiftOrdinals[k]);
                // Live base's name, else an unshared live top's.
                Entity baseE = m_RowBase[k], topE = m_RowTop[k];
                string custom = null;
                bool fromBase = false;
                if (IsLive(baseE) && TryCustomName(baseE, out custom))
                    fromBase = true;
                else if (!(IsLive(topE) && m_TopUse.TryGetValue(topE, out int topUses) && topUses <= 1 &&
                           TryCustomName(topE, out custom)))
                    custom = null;
                if (custom != null)
                {
                    l.CustomName = true;
                    l.Name = custom;
                    if (fromBase && m_BaseUse.TryGetValue(baseE, out int uses) && uses > 1)
                    {
                        // A base station shared by two rows (LiftLoopCache.cs:14-20): "<name> → <top label>".
                        string top = TryCustomName(topE, out string topName) ? topName : defaultName;
                        l.Name = custom + LiftNameSeparator + top;
                    }
                }
                else
                {
                    l.CustomName = false;
                    l.Name = defaultName;
                }
                l.LastRideMin = LastRideMinOf(in l, baseE);
                m_LiftsNext[k] = l;
            }
            // Row order: by resort (Not linked last), then the lift's number.
            SortLifts();
        }

        /// <summary>A lone base and a lone top of one lift type in one area become one row, counted as one lift (HubRules.PairLoneStations).
        /// The top's row takes the base as its id, the shape a finished lift's row has. So it keeps the name the finished lift will carry.
        /// The base's row leaves m_LiftsNext, m_LiftIn, m_RowBase and m_RowTop together. The census-indexed lists stay as they are.</summary>
        private void MergeLoneStationPairs(bool numbered)
        {
            m_LonePairIn.Clear();
            for (int k = 0; k < m_LiftsNext.Count; k++)
            {
                LiftStats l = m_LiftsNext[k];
                m_LonePairIn.Add(new HubRules.LoneStationRow
                {
                    Area = m_LiftIn[k].Resort, State = l.State, HasBase = l.HasBase, HasTop = l.HasTop, Mixed = l.Mixed, Type = l.TypeIndex,
                });
            }
            HubRules.PairLoneStations(m_LonePairIn, m_LonePairTop);
            for (int k = m_LiftsNext.Count - 1; k >= 0; k--)
            {
                int top = m_LonePairTop[k];
                if (top < 0)
                    continue;
                LiftStats merged = m_LiftsNext[top], lone = m_LiftsNext[k];
                merged.Entity = lone.Entity;
                merged.HasBase = true;
                merged.BilledReduced |= lone.BilledReduced;
                if (lone.CostMonth >= 0)
                    merged.CostMonth = Math.Max(0, merged.CostMonth) + lone.CostMonth;
                m_LiftsNext[top] = merged;
                SkiResortAggregate.LiftIn inTop = m_LiftIn[top];
                inTop.BaseTipY = m_LiftIn[k].BaseTipY;
                m_LiftIn[top] = inTop;
                m_RowBase[top] = m_RowBase[k];
                // Every index above k is already compacted, and a top row index above k shifts with the removal: fix the pairs still to come.
                m_LiftsNext.RemoveAt(k);
                m_LiftIn.RemoveAt(k);
                m_RowBase.RemoveAt(k);
                m_RowTop.RemoveAt(k);
                if (numbered)
                    m_LiftOrdinals.RemoveAt(k);   // both rows of a pair have one number
                for (int b = 0; b < k; b++)
                {
                    if (m_LonePairTop[b] > k)
                        m_LonePairTop[b]--;
                }
            }
        }

        /// <summary>A station entity that exists and is not being deleted (Entity.Null gives false). A census key may hold a removed
        /// station.</summary>
        private bool IsLive(Entity e)
        {
            return e != Entity.Null && EntityManager.Exists(e) && !EntityManager.HasComponent<Deleted>(e);
        }

        /// <summary>a trail's two feature values in the RunRow's slider terms: the spacing its walls use now (TrailPropRules at the
        /// trail density), 0 = the feature is off, -1 = its kind carries none (a natural trail, a bowl).</summary>
        private static void TrailFeatureSpacing(SkiTrail trail, out int gunM, out int lightM)
        {
            RunFeatures f = TrailRules.FeaturesOf(trail.m_Kind, trail.m_Flags);
            bool carries = trail.m_Kind == TrailRules.TrailGroomed || trail.m_Kind == TrailRules.TrailCatTrack;
            if (!carries)
            {
                gunM = lightM = -1;
                return;
            }
            int density = SkiRunPropSystem.TrailDensityPct();
            gunM = TrailPropRules.SpacingFor(TrailPropRules.GunBaseM(f, trail.PropGunM), density);   // a converted trail's carried spacing
            lightM = TrailPropRules.SpacingFor(TrailPropRules.MastBaseM(f, trail.PropLightM), density);
        }

        /// <summary>The LiftLongLine row's input for one complete lift: the people in its line (corral + gate, held ones included: the set
        /// the load gate uses) at the capacity the row shows, stepped through the long-line hysteresis (LiftRiderRules.LongLineStep, in
        /// simulation frames). <paramref name="line"/> is the count the row names (0 when it is off). A lift that takes no riders now steps with no line, so
        /// its row ends after the hold. A tram (its line is sightseers) and a lift with no live base station keep no row and no state.</summary>
        private bool LongLineOf(Entity baseStation, LiftTypeDef typeDef, int state, bool takesRiders, float capacity, out int line)
        {
            line = 0;
            if (baseStation == Entity.Null || !IsLive(baseStation) || (typeDef != null && typeDef.Mover == MoverKind.Shuttle))
                return false;
            if (takesRiders && state == 0 && capacity > 0f && Riders != null)
            {
                Riders.DayCounts(baseStation, out int standing, out _, out _, out _);
                line = standing + Riders.RidersOf(baseStation, CustodyState.Holding);
            }
            m_LongLine.TryGetValue(baseStation, out LiftRiderRules.LongLineState prev);
            LiftRiderRules.LongLineState next = LiftRiderRules.LongLineStep(prev, m_Simulation.frameIndex, line, capacity);
            m_LongLineNext[baseStation] = next;
            // the row names the count now (0 while the row is off, so a changing count alone never rebuilds the problems); with a line
            // that drained to nothing while the row still holds, it keeps saying 1
            bool on = next.On && takesRiders;
            line = on ? System.Math.Max(1, line) : 0;
            return on;
        }

        /// <summary>the lift row's "Last ride" minute, SkiLiftDayRules.LastRideMinute at its area's closing today
        /// (the night run's 22:00 when it was open at the area's last ski-day pass or the lift serves one of another area, else sunset; sunset too for a lift with unlit trails only) and the ride the boarding rule reads
        /// (SkiRiderSystem, else the row's ride time). -1 without an area, before the area's first pass, for an unfinished lift or with no
        /// ride known.</summary>
        private int LastRideMinOf(in LiftStats l, Entity baseStation)
        {
            if (l.Sign == Entity.Null || !l.HasBase || l.State >= 3 || m_SkiDays == null || !m_SkiDays.TryNightRunOpen(l.Sign, out bool night))
                return -1;
            night |= l.NightElsewhere;
            // a lift closed for the season, held, or without power has no last ride today (no "Last ride 16:10" in July)
            if (l.SeasonClosed || l.Status != (int)HubLiftStatus.Running)
                return -1;
            uint ride = Riders != null && IsLive(baseStation) ? Riders.RideFramesAtBase(baseStation) : 0u;
            if (ride == 0u && l.RideTimeS > 0f && SkiMath.IsFinite(l.RideTimeS))
                ride = (uint)math.ceil(l.RideTimeS * SkiLiftDayRules.FramesPerSecond);
            if (ride == 0u)
                return -1;
            // Posted on the quarter hour (never later than the real last boarding)
            double dayClose = Daylight.DayClose;
            int last = DaylightRules.LastBoardMinute(SkiLiftDayRules.LastRideMinute(SkiDayRules.CloseHourOf(night, dayClose), ride),
                                                     Riders != null && Riders.IsTopUnlit(baseStation), night, dayClose);
            return last < 0 ? -1 : SkiLiftDayRules.PostedMinute(last);
        }

        /// <summary>NameSystem's non-empty custom name (NameSystem.cs:209-212). False for Entity.Null.</summary>
        private bool TryCustomName(Entity e, out string name)
        {
            name = null;
            if (e == Entity.Null || !m_NameSystem.TryGetCustomName(e, out string n) || string.IsNullOrEmpty(n))
                return false;
            name = n;
            return true;
        }

        /// <summary>Stub tip y of a station (Transform ∘ local (0, 0, StubTipLocalZ)) and its xz. NaN when the entity is Null or has no
        /// Transform. StationAlign.StubTip, the same expression (position + mul(rotation, (0, 0, StubTipLocalZ))).</summary>
        private float StubTip(Entity station, out float2 xz)
        {
            xz = new float2(float.NaN, float.NaN);
            if (station == Entity.Null || !EntityManager.TryGetComponent(station, out Game.Objects.Transform t))
                return float.NaN;
            // The station row's own stub tip z (-16 on the detachable / gondola stations). An unknown station keeps -12.
            float stubZ = StationAlign.StubTipLocalZ;
            if (EntityManager.TryGetComponent(station, out PrefabRef pr) && m_PrefabCatalog.TryGetStation(pr.m_Prefab, out StationDef def) &&
                def != null)
                stubZ = def.StubTipLocalZ;
            float3 tip = StationAlign.StubTip(t.m_Position, t.m_Rotation, stubZ);
            xz = t.m_Position.xz;
            return tip.y;
        }

        /// <summary>A station-less row's anchor: its id edge's start node (Game.Net.Edge.m_Start → Game.Net.Node.m_Position). NaN when
        /// unreadable (TryResolve then returns Not linked).</summary>
        private float2 AnchorEdgeStart(Entity edge)
        {
            if (edge != Entity.Null && EntityManager.TryGetComponent(edge, out Game.Net.Edge e) &&
                EntityManager.TryGetComponent(e.m_Start, out Game.Net.Node n))
                return n.m_Position.xz;
            return new float2(float.NaN, float.NaN);
        }

        private void SortLifts()
        {
            // Insertion sort on (resort row index with Not linked last, ordinal): lifts are few.
            for (int i = 1; i < m_LiftsNext.Count; i++)
            {
                LiftStats a = m_LiftsNext[i];
                SkiResortAggregate.LiftIn ai = m_LiftIn[i];
                int ao = m_LiftOrdinals[i];
                int j = i - 1;
                while (j >= 0 && CompareLiftRows(m_LiftIn[j], m_LiftOrdinals[j], ai, ao) > 0)
                {
                    m_LiftsNext[j + 1] = m_LiftsNext[j];
                    m_LiftIn[j + 1] = m_LiftIn[j];
                    m_LiftOrdinals[j + 1] = m_LiftOrdinals[j];
                    j--;
                }
                m_LiftsNext[j + 1] = a;
                m_LiftIn[j + 1] = ai;
                m_LiftOrdinals[j + 1] = ao;
            }
        }

        private static int CompareLiftRows(SkiResortAggregate.LiftIn a, int ao, SkiResortAggregate.LiftIn b, int bo)
        {
            int ra = a.Resort < 0 ? int.MaxValue : a.Resort, rb = b.Resort < 0 ? int.MaxValue : b.Resort;
            if (ra != rb)
                return ra < rb ? -1 : 1;
            return ao.CompareTo(bo);
        }

        private void BuildResortRows(int resorts, double sAll, CityStats city)
        {
            Entity cityEntity = m_CitySystem.City;
            bool haveModifiers = cityEntity != Entity.Null && EntityManager.HasBuffer<CityModifier>(cityEntity);
            Func<float, float> modifier = null;
            if (haveModifiers)
            {
                DynamicBuffer<CityModifier> modifiers = EntityManager.GetBuffer<CityModifier>(cityEntity, isReadOnly: true);
                // TourismSystem.cs:106: CityUtils.ApplyModifier(ref num, modifiers, Attractiveness), before rounding.
                modifier = x =>
                {
                    CityUtils.ApplyModifier(ref x, modifiers, CityModifierType.Attractiveness);
                    return x;
                };
            }

            // Upkeep inputs (CityServiceBudgetSystem.cs:392-421), fetched once per rebuild.
            bool upkeepReady = PrepareUpkeep(out EconomyParameterData economy, out ResourcePrefabs resourcePrefabs);
            m_Operations.Units(m_OpsUnits);

            // The game's TouristIncome statistic, once per rebuild (GetStatisticValue completes the statistics writers, a short sync). Read
            // under Tourism Overhaul too: TO replaces the spawn and the target, but its tourists still start in HouseholdInitializeSystem
            // (+money, :242) and leave through HouseholdMoveAwaySystem (-money, :173), so the statistic keeps counting (measured). -1 when unavailable.
            int touristIncome = -1;
            if (m_CityStatistics != null)
            {
                try
                {
                    touristIncome = Math.Max(0, m_CityStatistics.GetStatisticValue(StatisticType.TouristIncome));
                }
                catch (Exception)
                {
                    touristIncome = -1;   // the statistic is an estimate input only. Never take the hub down for it
                }
            }

            // Climate and season inputs, read once.
            bool gating = city.SnowGating;
            float freezing = m_SnowLine.GetFreezingTemperature();
            float margin = city.SnowmakingMarginC;
            float dayMean = m_SnowLine.GetDayMeanTemperature();
            float baseHeight = m_SnowLine.GetBaseHeight();
            float lapse = m_SnowLine.GetLapsePerM();
            // The live gun gates are known when the injection is active and measured a mask this load (HasMaskMeasurement is false from
            // the load to the first mask pass). In that window Season falls back to the mean. An injection that is not active (not armed, or
            // disabled for the rest of the load after a "!!!") injects nothing. So it is known too and reads "no gun running" instead of the
            // mean's guess.
            bool injectionOn = m_Injection.GetSnowSummary().InjectionActive;
            bool gunsLive = !injectionOn || m_Injection.HasMaskMeasurement;

            // Guests and the counted month fraction.
            SkiResortLedger ledger = m_GuestCounter.Ledger;
            bool counterArmed = m_GuestCounter.IsArmed && ledger != null;
            bool sinceLoad = ledger != null && ledger.ThisMonthSinceLoad;
            bool lastMonthFull = ledger != null && ledger.LastMonthKnown && !ledger.LastMonthSinceLoad;
            // The six last-month guest values are sent whenever a month rolled since counting started (full or since load). LastMonthFull
            // marks the partial one. Ticket income still needs a full month.
            bool lastKnown = ledger != null && ledger.LastMonthKnown;
            // A since-load month is counted from the counter's start frame (the first tick after the load, or a calendar jump), not always
            // from the load.
            uint countStart = m_GuestCounter.HasCountingSinceFrame ? m_GuestCounter.CountingSinceFrame : m_LoadFrameIndex;
            float countedFraction = HubRules.CountedFraction(sinceLoad, m_TimeSystem.normalizedDate,
                unchecked(m_Simulation.frameIndex - countStart), m_TimeSystem.daysPerYear);
            // The share of the month in progress simulated, which scales the buildings / wages rates into the month's Net. Its frames are those the
            // ledger's month booked (the counter's, as the History binding read it). -1 unknown.
            double monthShare = counterArmed
                ? HubRules.MonthShare(m_GuestCounter.MonthFramesSimulated, SkiMoneyRules.MonthFrames(m_TimeSystem.daysPerYear))
                : -1.0;

            // Ski days are "off" when both settings are 0 (the clamped readers), once per rebuild. BuildProblems reads the field.
            // SkiDaySystem's views are read per sign below (main thread, no job sync).
            SkiResortSettings settings = Mod.Settings;
            m_SkiDaysOff = SkiResortSettings.SkiDayLocalsPctOf(settings) == 0 && SkiResortSettings.SkiDayTouristsPctOf(settings) == 0;
            bool skiDaysArmed = m_SkiDays != null && m_SkiDays.IsArmed;
            // The "Lodge spend per guest" setting, clamped as the ticket job reads it. 0 = off (lodgeSpendMonth 0, nothing estimated, the
            // net unchanged).
            int lodgeSpendSetting = SkiMoneyRules.ClampLodgeSpend(settings != null ? settings.LodgeSpendPerGuest
                                                                                     : SkiMoneyRules.LodgeSpendDefault);

            // Names: custom names first. An unnamed sign's display-only label is the smallest "Ski area N" that no custom name and no unnamed
            // sign further west uses (SkiResortAggregate.FallbackOrdinals), never a duplicate.
            m_SignCustomNames.Clear();
            for (int s = 0; s < resorts; s++)
                m_SignCustomNames.Add(TryCustomName(m_SignEntities[s], out string cn) ? cn : null);
            SkiResortAggregate.FallbackOrdinals(m_SignCustomNames, m_SignXz, m_ResortDefaultFormat, m_NameScratch, m_SignFallbackN,
                ResortNameMaxN);

            for (int s = 0; s <= resorts; s++)
            {
                bool notLinked = s == resorts;
                SkiResortAggregate.Agg a = m_Agg[s];
                AreaWork work = m_Work[s];
                Entity sign = notLinked ? Entity.Null : m_SignEntities[s];
                var row = new ResortStats
                {
                    Sign = sign,
                    Kind = notLinked ? 1 : 0,
                    Runs = a.Runs,
                    CatTracks = a.CatTracks,
                    Rated = a.Rated,
                    Flat = a.Flat,
                    Green = a.Green,
                    EuGreen = a.EuGreen,
                    Blue = a.Blue,
                    Black = a.Black,
                    DoubleBlack = a.DoubleBlack,
                    AreaM2 = a.AreaM2,
                    VerticalM = a.RunVerticalM,
                    SummitM = a.RunVerticalM >= 0f ? a.RunHi : float.NaN,
                    BaseM = a.RunVerticalM >= 0f ? a.RunLo : float.NaN,
                    VerticalApprox = a.VerticalApprox && a.RunVerticalM >= 0f,
                    Lodges = a.Lodges,
                    FreeLodges = a.FreeLodges,
                    LiftRows = a.Lifts,
                    LiftLengthM = a.LiftLengthM,
                    CapacityPerHour = work.AnyCapacity ? work.Capacity : -1f,
                    RatedPerHour = work.AnyRated ? work.Rated : -1f,
                };

                // Name: the sign's custom name, else its smallest free "Ski area N" (above).
                if (notLinked)
                {
                    row.Name = m_UnlinkedName;
                }
                else if (m_SignCustomNames[s] != null)
                {
                    row.Name = m_SignCustomNames[s];
                    row.CustomName = true;
                }
                else
                {
                    int n = m_SignFallbackN[s];
                    row.Name = ResortDefault(n > 0 ? n : s + 1);
                }
                m_ResortsNext.Add(row);

                if (notLinked)
                {
                    m_ResortLiveNext.Add(NotLinkedLive());
                    continue;
                }

                // the area's own prices (the ticket system's per-sign cache, or the Options defaults resolved now).
                SkiLiftTicketSystem.AreaPrice areaPrice = m_LiftTicket.AreaPriceOf(sign);
                int price = areaPrice.R.Ticket;
                bool hasResult = m_Attractiveness.TryGetAreaScore(sign, out SkiResortAttractivenessSystem.AreaScoreView v);
                m_Work[s].HasResult = hasResult;
                m_Work[s].View = v;
                SkiResortScore.Result r = v.Result;
                var live = new ResortLiveStats { Sign = sign };
                SetDaylight(ref live);
                if (hasResult)
                {
                    live.RunsOpen = work.RunsOpen;
                    live.RunsPartly = work.RunsPartly;
                    live.CatTracksOpen = work.CatTracksOpen;
                    live.CatTracksPartly = work.CatTracksPartly;
                    live.OutOfHours = AreaOutOfHours(in v);
                    // after sunset with lit lifts running; once the lifts stop, the hub's tile reads 0 open by itself (hubRules.areaShut)
                    live.RunsClosed = work.RunsClosed + (live.Dark && !live.OutOfHours ? work.RunsUnlit : 0);
                    live.CatTracksClosed = work.CatTracksClosed + (live.Dark && !live.OutOfHours ? work.CatTracksUnlit : 0);
                    live.LiftsClosed = work.LiftsClosed;
                    live.Attraction = r.Attraction;
                    live.AttractionFull = r.AttractionFullEfficiency;
                    live.AttractionHeld = v.WriteHeld;
                    live.LodgesActive = r.ActiveLodges;
                    live.Summer = (r.Flags & SkiResortScore.ScoreFlags.SummerMode) != 0;
                    live.LodgePart = (float)HubRules.LodgePart(in r);
                    live.Terrain = (float)HubRules.Terrain(in r);
                    live.TerrainSum = r.S > 0.0 && !double.IsInfinity(r.S) ? (float)r.S : 0f;   // NaN or <= 0 gives 0 (Terrain 0)
                    int[] parts = HubRules.AttractionParts(in r);
                    (live.PartLodge, live.PartTrails, live.PartLifts, live.PartSchool, live.PartParks) = (parts[0], parts[1], parts[2], parts[3], parts[4]);
                    live.RunsValue = (float)r.RunsValue;
                    live.OpenSharePct = HubRules.OpenSharePct(r.RunsValue, work.RunsValueFull);
                    // The season's lift term of S, summed per type (equals LiftsValue x LiftShare for fixed-grip only: lambda is the one share).
                    live.LiftsValue = (float)r.LiftsApplied;
                    live.LiftsComplete = r.LiftsComplete;
                    live.LiftsCounted = r.LiftsCounted;
                    live.LiftsHeld = r.LiftsHeld;
                    live.LodgeSeason = (int)r.LodgeSeason;
                    live.VarietyMultiplier = (float)r.VarietyMultiplier;
                    live.VerticalMultiplier = (float)r.VerticalMultiplier;
                    live.ScoreVerticalM = (float)r.VerticalM;
                    live.VarietyBands = r.VarietyBands;
                    live.BandsWhenOpen = r.BandsWhenOpen;
                    live.VerticalShortM = (float)HubRules.VerticalShortM(in r);
                    live.EfficiencyPct = v.EfficiencyUsedPct;
                    // The ladder, school and patrol facts of the Result.
                    LodgeDef best = r.LodgeBestIndex >= 0 && r.LodgeBestIndex < SkiCatalog.Lodges.Count
                        ? SkiCatalog.Lodges[r.LodgeBestIndex] : null;
                    live.LodgeBest = best != null ? best.BuildItemId ?? "" : "";
                    live.LodgeExtra = (float)r.LodgeExtraApplied;
                    live.SchoolValue = (float)r.SchoolValue;
                    live.ParkValue = (float)r.ParkValue;
                    live.ParksCounted = r.ParksCounted;
                    live.ParkLiftValue = (float)r.ParkLiftValue;
                    live.PatrolledRuns = r.RunsPatrolled;
                }
                else
                {
                    // Just placed, the attraction system disabled, or before its first recompute.
                    live.Attraction = live.AttractionFull = live.LodgesActive = -1;
                    live.LiftsComplete = live.LiftsCounted = live.EfficiencyPct = live.OpenSharePct = -1;
                    live.VarietyMultiplier = live.VerticalMultiplier = 1f;
                    live.VarietyBands = -1;
                    live.BandsWhenOpen = -1;
                    live.VerticalShortM = -1f;
                    live.TerrainSum = -1f;
                    live.PartLodge = live.PartTrails = live.PartLifts = live.PartSchool = live.PartParks = -1;
                    live.DangerLevel = live.PatrolCoveragePct = -1;
                    live.RunsClosed = live.LiftsClosed = -1;
                    live.LiftsHeld = -1;
                    live.LodgeSeason = -1;
                    live.LodgeBest = ""; // no result: no best lodge, the counts 0
                }
                // the price tolerance the ski days and the destination pass use (SkiDaySystem.PriceToleranceOf), not the score's: the
                // score counts active lodges only (0 in the off-season, all lodges closed), the ski days the area's best passing lodge. -1 =
                // unknown (ski days off, or before the area's first pass after a load): the Finances demand word and destination share read 0
                // as "no luxury lodge" and showed a low demand ("very low", "35 %") until the first pass.
                live.HazardsOn = SkiHazardSystem.Live;
                if (SkiHazardSystem.Current != null)
                    SkiHazardSystem.Current.AreaHub(sign, out live.DangerLevel, out live.DangerCause, out live.PatrolCoveragePct);
                else
                {
                    live.DangerLevel = live.PatrolCoveragePct = -1;
                    live.DangerCause = DangerCause.None;
                }
                live.PriceTolerance = m_SkiDays != null && m_SkiDays.TryPriceToleranceOf(sign, out int ptol) ? ptol : -1;
                live.RunsValueFull = (float)work.RunsValueFull;
                live.Status = (int)HubRules.Status(row.Runs, live.RunsOpen, live.RunsPartly, live.Summer);   // an open cat track in summer is no Open

                live.SnowPct = work.Snow.SnowPct();
                live.SnowDepthCm = work.Snow.DepthCm();
                live.SnowEstimated = work.Snow.Estimated;   // a new trail before its first snow pass marks only its own row
                float topTemp = SkiMath.IsFinite(work.TopM) ? HubRules.TopTempC(dayMean, work.TopM, baseHeight, lapse) : float.NaN;
                live.TopTempKnown = !float.IsNaN(topTemp);
                live.TopTempC = live.TopTempKnown ? topTemp : 0f;
                live.Snow = m_SnowReport.GetReport(sign);
                live.OpenSeason = m_Seasons.IsOpen(sign);
                live.SeasonOwn = m_Seasons.WindowOf(sign).Own;   // in force, like OpenSeason
                live.SeasonOver = m_Seasons.IsOverByMorning(sign);
                SeasonWindow dates = m_Seasons.SavedOf(sign);     // a click shows at once
                live.SeasonOpen = SeasonWindowRules.OpenMonth(dates);
                live.SeasonClose = SeasonWindowRules.CloseMonth(dates);
                SeasonWindow map = m_Seasons.AutomaticOf(sign);
                live.SeasonMapOpen = SeasonWindowRules.OpenMonth(map);
                live.SeasonMapClose = SeasonWindowRules.CloseMonth(map);
                live.SeasonHint = (int)HubRules.Season(gating, row.Runs, live.Summer ? 0 : live.RunsOpen + live.RunsPartly, work.AnyGunRun,
                    gunsLive, injectionOn && work.AnyGunOn, live.TopTempKnown, topTemp, freezing, margin, m_OffSeason.IsOffSeason(sign), live.OpenSeason,
                    live.SeasonOwn && !live.OpenSeason);

                // Share, estimate, jobs (the provider walk, the sign's workplace).
                double sRes = 0.0;
                bool anyProvider = false;
                if (m_ProviderOf.TryGetValue(sign, out int signA))
                {
                    sRes += SkiResortTourism.Term(signA);
                    anyProvider = true;
                }
                for (int k = 0; k < m_LodgeEntities.Count; k++)
                {
                    Entity lodge = m_LodgeEntities[k];
                    if (!m_LodgeResort.TryGetValue(lodge, out int lr) || lr != s)
                        continue;
                    if (m_MergedTierOf.ContainsKey(lodge))
                    {
                        // A merged building's provider is round(sqrt(V^2 + P^2)): only P, the area's write, is the resort's share.
                        // Its own V stays the city's (MergeRules.ShareTerm). The code counts it only while the provider exists (it is in S_all).
                        // Not m_ProviderOf: WalkProviders runs before CollectLodges adds the merged buildings (it would miss them).
                        if (EntityManager.HasComponent<AttractivenessProvider>(lodge) && m_Attractiveness.TryGetMergedShare(lodge, out int mp) && mp > 0)
                        {
                            sRes += MergeRules.ShareTerm(mp);
                            anyProvider = true;
                        }
                        continue;
                    }
                    if (m_ProviderOf.TryGetValue(lodge, out int la))
                    {
                        sRes += SkiResortTourism.Term(la);
                        anyProvider = true;
                    }
                }
                live.SharePct = -1f;
                live.CityIncomeEst = -1;
                if (anyProvider)
                {
                    live.SharePct = SkiResortTourism.SharePct(sRes, sAll);
                    // The resort's share of the city's draw x the TouristIncome statistic (CityIncomeEst).
                    if (touristIncome >= 0 && live.SharePct >= 0f)
                        live.CityIncomeEst = ClampToInt((long)Math.Round(live.SharePct * (double)touristIncome / 100.0, MidpointRounding.AwayFromZero));
                    if (haveModifiers && sRes > 0.0)
                    {
                        SkiResortTourism.Estimate(sAll, sRes, modifier, s_TargetTourists, out int _, out int _,
                            out int tNow, out int tWithout);
                        live.EstKnown = true;
                        live.EstTourists = tNow - tWithout;
                    }
                }
                // the area's part of the resort tourism bonus. the hotels' renters (their own row).
                if (m_Bonus != null && m_Bonus.TryGetArea(sign, out ResortTourismBonusSystem.AreaView bonus))
                {
                    live.BonusPct = bonus.BonusPct;
                    live.BonusSizePct = bonus.SizePct;
                    live.BonusLiftLines = bonus.LiftLines;
                    live.BonusTierPoints = bonus.TierPoints;
                    live.BonusStars = bonus.Stars;
                    live.BonusOpenSharePct = bonus.OpenSharePct;
                }
                else
                {
                    live.BonusPct = live.BonusSizePct = -1f;
                    live.BonusLiftLines = live.BonusTierPoints = live.BonusStars = live.BonusOpenSharePct = -1;
                }
                HotelRentersOf(sign, out live.HotelGuests, out live.HotelRented, out live.HotelRooms);
                live.LodgesOffSeason = work.LodgesClosedByResort;
                live.SchoolOffSeason = SchoolClosedByResort(sign);
                int jobs = 0, filled = 0;
                AddJobs(sign, ref jobs, ref filled);
                // A linked top-level building's jobs are on its own WorkProvider (lodges, the school). The jobs of the patrol huts and mountain
                // lodges, and of an off-road lodge on a cat track chain, ride on the area's carrier (MountainJobsSystem). The carrier is the nearest
                // active road lodge, counted below with its own, else the sign, counted by AddJobs(sign) above. Each job is counted once either way.
                for (int t = 0; t < m_TopLevel.Count; t++)
                {
                    if (m_TopLevelSigns[t] == sign && !m_MergedTierOf.ContainsKey(m_TopLevel[t]))   // a merged building's own staff are not the resort's
                        AddJobs(m_TopLevel[t], ref jobs, ref filled);
                }
                live.Jobs = jobs;
                live.JobsFilled = filled;
                live.NextStep = (int)HubRules.NextStep(row.Lodges, work.CompleteLifts, row.Runs);

                // Guests and tickets.
                live.ThisMonthSinceLoad = sinceLoad;
                live.LastMonthFull = lastMonthFull;
                int ticketIncome, ticketPaid;
                bool ticketEstimated;
                int lodgeSpendMonth = -1; // -1 unknown
                bool lodgeSpendEstimated = true;
                SkiResortLedger.Month booked = default; // the month in progress as booked (the Net's six booked terms)
                if (counterArmed)
                {
                    SkiResortLedger.Entry e = m_GuestCounter.TryGetMonth(sign, out SkiResortLedger.Entry entry) ? entry : default;
                    booked = e.This;
                    // The lodge spend per month by the tickets' month rule.
                    lodgeSpendMonth = HubRules.TicketIncomeMonth(lastMonthFull, e.Last.LodgeSpendIncome, e.Last.LodgeSpends,
                        e.This.LodgeSpendIncome, e.This.LodgeSpends, countedFraction, out int _, out lodgeSpendEstimated);
                    live.GuestsThisMonth = e.This.Guests;
                    live.TouristsThisMonth = e.This.TouristGuests;
                    live.TouristGroupsThisMonth = e.This.TouristParties;
                    live.ResidentsThisMonth = e.This.LocalGuests;
                    live.PaidThisMonth = e.This.TicketsPaid;
                    live.UnpaidThisMonth = e.This.TicketsUnpaid;
                    live.FreeThisMonth = e.This.TicketsFree;
                    live.TicketsThisMonth = ClampToInt(Math.Max(0L, e.This.TicketIncome));
                    live.GuestsLastMonth = lastKnown ? e.Last.Guests : -1; // lastKnown, not lastMonthFull
                    live.TouristsLastMonth = lastKnown ? e.Last.TouristGuests : -1;
                    live.TouristGroupsLastMonth = lastKnown ? e.Last.TouristParties : -1;
                    live.ResidentsLastMonth = lastKnown ? e.Last.LocalGuests : -1;
                    live.PaidLastMonth = lastKnown ? e.Last.TicketsPaid : -1;
                    live.TicketsLastMonth = lastKnown ? ClampToInt(Math.Max(0L, e.Last.TicketIncome)) : -1;
                    // The guest ledger is memory only, so after a load last month is unknown while History holds it (the Guests view read
                    // "June –" beside History's "Guests, last month 26"). The saved month fills the guest rows then.
                    if (!lastKnown && SavedLastMonth(sign, out SkiResortHistoryMonth saved))
                    {
                        live.GuestsLastMonth = Math.Max(0, saved.m_Tourists) + Math.Max(0, saved.m_Residents);
                        live.TouristsLastMonth = Math.Max(0, saved.m_Tourists);
                        live.ResidentsLastMonth = Math.Max(0, saved.m_Residents);
                        live.PaidLastMonth = Math.Max(0, saved.m_TicketsPaid);
                        live.LastMonthFull = true;   // a whole saved month, never "counted since the load"
                    }
                    // The season's sales (the ledger keeps them across month rolls) and the holders by month.
                    int seasonKey = SkiMoneyRules.SeasonKeyOfDate(m_TimeSystem.year, m_TimeSystem.normalizedDate,
                                                                  SkiClimateCalendar.SeasonFirstMonth(m_ClimateSystem, m_PrefabSystem));
                    live.PassesSoldSeason = SkiResortLedger.PassSeasonSoldOf(e, seasonKey);
                    live.PassIncomeSeason = ClampToInt(SkiResortLedger.PassSeasonIncomeOf(e, seasonKey));
                    live.PassHoldersThisMonth = e.This.PassHolderGuests;
                    live.PassHoldersLastMonth = lastKnown ? e.Last.PassHolderGuests : -1;
                    live.PriceTurnedThisMonth = e.PriceTurnedThis;
                    live.PriceTurnedLastMonth = lastKnown ? e.PriceTurnedLast : -1;
                    // Lessons by month, the lesson income so far this month, the pre-season part of the season's passes.
                    live.LessonsThisMonth = e.This.Lessons;
                    live.LessonsLastMonth = lastKnown ? e.Last.Lessons : -1;
                    live.LessonIncomeMonth = ClampToInt(Math.Max(0L, e.This.LessonIncome));
                    live.PassesPreSeason = SkiResortLedger.PassSeasonPreOf(e, seasonKey);
                    live.PassIncomePreSeason = ClampToInt(SkiResortLedger.PassSeasonPreIncomeOf(e, seasonKey));
                    ticketIncome = HubRules.TicketIncomeMonth(lastMonthFull, e.Last.TicketIncome, e.Last.TicketsPaid,
                        e.This.TicketIncome, e.This.TicketsPaid, countedFraction, out ticketPaid, out ticketEstimated);
                }
                else
                {
                    live.GuestsThisMonth = live.TouristsThisMonth = live.TouristGroupsThisMonth = live.ResidentsThisMonth = -1;
                    live.PaidThisMonth = live.UnpaidThisMonth = live.FreeThisMonth = live.TicketsThisMonth = -1;
                    live.GuestsLastMonth = live.TouristsLastMonth = live.TouristGroupsLastMonth = live.ResidentsLastMonth = -1;
                    live.PaidLastMonth = live.TicketsLastMonth = -1;
                    live.PassesSoldSeason = live.PassIncomeSeason = live.PassHoldersThisMonth = live.PassHoldersLastMonth = -1;
                    live.PriceTurnedThisMonth = live.PriceTurnedLastMonth = -1;
                    live.LessonsThisMonth = live.LessonsLastMonth = live.LessonIncomeMonth = live.PassesPreSeason = live.PassIncomePreSeason = -1;
                    ticketIncome = ticketPaid = -1;
                    ticketEstimated = true;
                }
                if (price == 0)
                {
                    // Tickets off: nothing to estimate, no "≈" without a reason.
                    ticketIncome = ticketPaid = 0;
                    ticketEstimated = false;
                }
                live.TicketIncomeMonth = ticketIncome;
                live.TicketPaidMonth = ticketPaid;
                live.TicketIncomeEstimated = ticketEstimated;
                if (lodgeSpendSetting == 0 || price == 0)
                {
                    // The setting off (or tickets off: nobody pays, nobody spends) gives 0, not estimated.
                    lodgeSpendMonth = 0;
                    lodgeSpendEstimated = false;
                }
                live.LodgeSpendMonth = lodgeSpendMonth;

                // SkiDaySystem's last published view of the sign, else -1 (State and Limit 0). `d = default` first: definite assignment does
                // not flow through `has` (CS0165).
                SkiDayAreaView d = default;
                bool has = skiDaysArmed && m_SkiDays.TryGetArea(sign, out d);
                m_Work[s].HasSkiDays = has;
                m_Work[s].SkiDays = d;
                if (has)
                {
                    live.SkiDaysThisMonth = d.ArrivedThisMonth;
                    live.SkiDaysLastMonth = d.ArrivedLastMonth; // -1 until a month roll (partial: LastMonthFull false)
                    // after a load, the saved month (as the guest rows above)
                    if (live.SkiDaysLastMonth < 0 && SavedLastMonth(sign, out SkiResortHistoryMonth savedDays) && savedDays.m_SkiDays >= 0)
                        live.SkiDaysLastMonth = savedDays.m_SkiDays;
                    live.SkiDaysSent = d.SentThisMonth;
                    live.SkiDaysSentCar = d.SentCarThisMonth;
                    live.SkiDaysSentNoCar = d.SentNoCarThisMonth;
                    live.SkiDaysNow = d.OnTheWayOrOnSite;
                    live.SkiDaysCap = d.Capacity;
                    live.SkiDaysRoom = d.Room;
                    live.Budgets = d.Budgets;
                    live.SkiDaysLimit = (int)d.Limit;
                    live.SkiDaysPowderPct = HubRules.Percent(d.Powder);   // NaN (unknown) → −1
                }
                else
                {
                    live.SkiDaysThisMonth = live.SkiDaysLastMonth = live.SkiDaysSent = live.SkiDaysSentCar = -1;
                    live.SkiDaysSentNoCar = live.SkiDaysNow = live.SkiDaysCap = live.SkiDaysRoom = live.SkiDaysPowderPct = -1;
                    live.SkiDaysLimit = 0;
                }
                bool cutOff = SkiHazardSystem.CutOffArea(sign);   // avalanche debris on the area's road
                live.SkiDaysState = (int)HubRules.SkiDayStateOf(m_SkiDaysOff, has, hasResult && !v.WriteHeld,
                    hasResult && r.Efficiency > 0.0, hasResult ? r.SeasonRuns : 0, has ? d.TargetLodges : 0, has && d.ClaimHours,
                    live.SkiDaysNow, live.SkiDaysRoom, cutOff);   // full lots are not a full hill
                live.CutOffRoad = cutOff ? SkiHazardSystem.CutOffRoad(sign) : Entity.Null;

                // Lift charge (Reduced counts NoOpenRun too) and the ticket gate (the ticket system's source and rule: known = a result present
                // and not in the first-write hold).
                float liftRate = 0f;
                if (m_LiftCharge.TryGetResort(sign, out SkiLiftChargeSystem.ResortLiftCharge charge))
                {
                    liftRate = SkiMath.Fin(charge.RatePerMonth);
                    live.LiftCostMonth = RoundToInt(liftRate);
                    live.LiftsBilled = charge.Lifts;
                    live.LiftsBilledReduced = charge.Reduced;
                }
                // The working bus depots of the area, whether they take guests or not.
                live.Depots = m_Attractiveness.CopyActiveDepots(sign, m_DepotScratch);
                live.BusGuestsMonth = has ? d.BusArrivedThisMonth : -1;
                live.BusBillMonth = RoundToInt(SkiMath.Fin(m_BusCharge.MonthlyRateOf(sign)));
                bool gateKnown = hasResult && !v.WriteHeld;
                live.TicketGate = (int)SkiMoneyRules.TicketGateOf(price, hasResult ? (float)r.Efficiency : 1f, gateKnown,
                    gateKnown ? r.SeasonRuns : 0);   // The area-season state, as the ticket system

                // Run costs and hectares (float sums, rounded once).
                live.CostGroomingMonth = RoundToInt(work.CostGrooming);
                live.CostSnowmakingMonth = RoundToInt(work.CostSnowmaking);
                live.CostLightsMonth = RoundToInt(work.CostLights);
                live.CostCatTracksMonth = RoundToInt(work.CostCatTracks);
                live.HaNatural = work.HaNatural;
                live.HaGroomed = work.HaGroomed;
                live.HaSnowmaking = work.HaSnowmaking;
                live.HaLit = work.HaLit;
                live.HaCatTracks = work.HaCatTracks;

                // Buildings and wages (game formula at the current service budget), then the net.
                float buildingsF = -1f, wagesF = -1f;
                float signUpkeepF = -1f, signWagesF = -1f;   // the sign alone (the Welcome Sign fold), before the lodges are added
                if (upkeepReady && BuildingCostSplit(sign, m_SignPrefabs[s], economy, resourcePrefabs, out float b, out float w))
                {
                    buildingsF = b;
                    wagesF = w;
                    signUpkeepF = b;
                    signWagesF = w;
                    // A linked top-level building is billed on its own (CityServiceBuilding): the same game formula per building, summed.
                    for (int t = 0; t < m_TopLevel.Count; t++)
                    {
                        Entity school = m_TopLevel[t];
                        if (m_TopLevelSigns[t] != sign || m_MergedTierOf.ContainsKey(school) || !EntityManager.TryGetComponent(school, out PrefabRef schoolRef))
                            continue;   // a merged building's own upkeep is not the resort's: its monthly merge fee is added below
                        if (BuildingCostSplit(school, schoolRef.m_Prefab, economy, resourcePrefabs, out float schoolB, out float schoolW))
                        {
                            buildingsF += schoolB;
                            wagesF += schoolW;
                        }
                    }
                    // The merged buildings counted in this area add their monthly merge fee (SkiMergeSystem bills it, not the city budget).
                    buildingsF += MergedFeesOf(sign);
                    // The grooming sheds and pump houses near this sign: the game bills the building, SkiOperationsSystem the bought units.
                    foreach (SkiOperationsSystem.UnitAnswer unit in m_OpsUnits)
                    {
                        if (unit.Gate != sign || unit.Destroyed || !EntityManager.TryGetComponent(unit.Building, out PrefabRef unitRef))
                            continue;
                        if (BuildingCostSplit(unit.Building, unitRef.m_Prefab, economy, resourcePrefabs, out float unitB, out float unitW))
                        {
                            buildingsF += unitB;
                            wagesF += unitW;
                        }
                        buildingsF += OperationsPrices.UnitUpkeep(unit.Shed, unit.Count, unit.On);
                    }
                }
                live.BuildingsMonth = buildingsF >= 0f ? RoundToInt(buildingsF) : -1;
                live.WagesMonth = wagesF >= 0f ? RoundToInt(wagesF) : -1;
                live.SignPanel = SignPanelOf(sign, signUpkeepF, signWagesF);
                // The Net of the month in progress (EngineNotes/HubRules.md ONE NET) = what the ledger booked this month (tickets, lodge spend,
                // lessons, passes sold, lift charge, run upkeep) - buildings / wages x the share simulated. The rows go out as the Net fields,
                // from the same HubMonthMoney, so the UI's rows add up to NetMonth exactly. Before the counter arms every term is unknown.
                live.MonthShare = monthShare >= 0.0 ? (float)monthShare : -1f;
                live.BuildingsSoFar = counterArmed ? HubRules.RateSoFar(live.BuildingsMonth, monthShare) : -1;
                live.WagesSoFar = counterArmed ? HubRules.RateSoFar(live.WagesMonth, monthShare) : -1;
                HubMonthMoney money = HubMonthMoney.Unknown;
                if (counterArmed)
                    money = HubRules.MonthMoneyOf(booked, live.BuildingsSoFar, live.WagesSoFar);
                else
                {
                    money.BuildingsCost = live.BuildingsSoFar;
                    money.WagesCost = live.WagesSoFar;
                }
                SetNetRows(ref live, in money);
                live.PassIncomePreMonth = counterArmed ? ClampToInt(Math.Max(0L, booked.PassIncomePre)) : -1;
                live.PassesSoldMonth = counterArmed ? ClampToInt(Math.Max(0L, booked.PassesSold)) : -1;
                SetPriceFields(ref live, in areaPrice);
                m_LiftTicket.PassLimitOf(sign, in areaPrice, out live.PassLimit, out live.PassesInForce, out SkiDayLimit passBy);
                live.PassLimitBy = (int)passBy;
                live.NetMonth = HubRules.NetMonth(money, out bool netEstimated);
                live.NetEstimated = netEstimated;
                m_ResortLiveNext.Add(live);
            }
        }

        /// <summary>The Not linked live row: -1 for every score, guest and ticket number, 0 / 1 / false elsewhere. Only the lift-charge
        /// fields carry values (unlinked lifts bill, unlinked runs do not). The net is minus the lift charge, not
        /// estimated.</summary>
        private ResortLiveStats NotLinkedLive()
        {
            var live = new ResortLiveStats
            {
                Sign = Entity.Null,
                RunsOpen = -1, RunsPartly = -1, Attraction = -1, AttractionFull = -1, LodgesActive = -1,
                LiftsComplete = -1, LiftsCounted = -1, EfficiencyPct = -1, OpenSharePct = -1,
                SnowPct = -1f, SnowDepthCm = -1f, SharePct = -1f, Snow = SnowReport.Unknown,
                SignPanel = HubSignPanel.Unknown, TerrainSum = -1f, PartLodge = -1, PartTrails = -1, PartLifts = -1, PartSchool = -1, PartParks = -1, DangerLevel = -1, PatrolCoveragePct = -1,
                RunsClosed = -1, LiftsClosed = -1, UnlitOpenMin = -1, UnlitCloseMin = -1,
                LiftsHeld = -1,
                LodgeSeason = -1,
                GuestsThisMonth = -1, TouristsThisMonth = -1, TouristGroupsThisMonth = -1, ResidentsThisMonth = -1,
                PaidThisMonth = -1, UnpaidThisMonth = -1, FreeThisMonth = -1, TicketsThisMonth = -1,
                GuestsLastMonth = -1, TouristsLastMonth = -1, TouristGroupsLastMonth = -1, ResidentsLastMonth = -1,
                PaidLastMonth = -1, TicketsLastMonth = -1,
                TicketGate = -1, TicketIncomeMonth = -1, TicketPaidMonth = -1,
                BuildingsMonth = -1, WagesMonth = -1,
                VarietyMultiplier = 1f, VerticalMultiplier = 1f,
                // no ski area: no score, so the missing lines have nothing to name.
                VarietyBands = -1, VerticalShortM = -1f, BandsWhenOpen = -1,
                // no ski area, no ski days: State and Limit 0, the other eight -1.
                SkiDaysState = 0, SkiDaysLimit = 0,
                SkiDaysThisMonth = -1, SkiDaysLastMonth = -1, SkiDaysSent = -1, SkiDaysSentCar = -1, SkiDaysSentNoCar = -1,
                SkiDaysNow = -1, SkiDaysCap = -1, SkiDaysRoom = -1, SkiDaysPowderPct = -1,
                // no ski area: no best lodge, the counts 0, the lodge spend unknown.
                LodgeBest = "", LodgeSpendMonth = -1,
                // no ski area: no bus depot (one links to the nearest sign at any distance).
                BusGuestsMonth = -1,
                // no ski area: the pass numbers unknown.
                PassesSoldSeason = -1, PassIncomeSeason = -1, PassHoldersThisMonth = -1, PassHoldersLastMonth = -1,
                PriceTurnedThisMonth = -1, PriceTurnedLastMonth = -1, PassesSoldMonth = -1, PriceTolerance = -1,
                // no ski area: the lesson, pre-season and city-income numbers unknown.
                LessonsThisMonth = -1, LessonsLastMonth = -1, LessonIncomeMonth = -1, PassesPreSeason = -1, PassIncomePreSeason = -1, CityIncomeEst = -1,
                // no ski area: no tourism bonus part, no resort hotel.
                BonusPct = -1f, BonusSizePct = -1f, BonusLiftLines = -1, BonusTierPoints = -1, BonusStars = -1, BonusOpenSharePct = -1,
                HotelGuests = -1, HotelRented = -1, HotelRooms = -1,
                // no ski area: no prices of its own.
                AreaTicket = -1, AreaLesson = -1, LessonDefault = -1, PassEarly = -1, PassRisePct = -1, PassSaleMask = -1, PassRiseMask = -1,
                PassNextEarly = -1, PassNextRisePct = -1, PassNextSaleMask = -1, PassNextRiseMask = -1,
                PassNow = -1, PassDemandPct = -1, ValueLeftPct = -1, SeasonMonth = -1, SeasonFirstMonth = -1, SeasonOpen = -1, SeasonClose = -1, SeasonMapOpen = -1, SeasonMapClose = -1,
                WinterStart = -1f, WinterEnd = -1f, DayWorthPct = -1, PassLimit = -1, PassesInForce = -1, PassTicket = -1, SeasonPassTicket = -1, PassSeasonPct = -1,
            };
            if (m_LiftCharge.TryGetResort(Entity.Null, out SkiLiftChargeSystem.ResortLiftCharge charge))
            {
                live.LiftCostMonth = RoundToInt(SkiMath.Fin(charge.RatePerMonth));
                live.LiftsBilled = charge.Lifts;
                live.LiftsBilledReduced = charge.Reduced;
            }
            // Not linked has no income and no buildings. Its Net is minus what the ledger booked this month for unlinked lifts and runs
            // (EntityRef.Null), not estimated. The income rows stay -1 (no ski area), so the invariant sum of max(0, row) holds. Before the
            // counter arms the two cost rows are -1 and the Net reads 0, estimated.
            SkiResortLedger ledger = m_GuestCounter.Ledger;
            bool armed = m_GuestCounter.IsArmed && ledger != null;
            SkiResortLedger.Month booked = armed && m_GuestCounter.TryGetMonth(Entity.Null, out SkiResortLedger.Entry e) ? e.This : default;
            HubMonthMoney money = HubMonthMoney.Unknown;
            if (armed)
            {
                HubMonthMoney m = HubRules.MonthMoneyOf(booked, 0, 0);
                money.LiftCost = m.LiftCost;
                money.RunCost = m.RunCost;
                money.BusCost = m.BusCost;
            }
            SetNetRows(ref live, in money);
            live.PassIncomePreMonth = -1;
            live.MonthShare = -1f;
            // the income rows and the bill are not terms of Not linked (0, known), so only an unarmed ledger makes the Net "≈"
            live.NetMonth = HubRules.NetMonth(new HubMonthMoney
            {
                LiftCost = money.LiftCost, RunCost = money.RunCost, BusCost = money.BusCost,
            }, out bool _);
            live.NetEstimated = !armed;
            return live;
        }

        /// <summary>The area's own prices into the live row.</summary>
        private static void SetPriceFields(ref ResortLiveStats live, in SkiLiftTicketSystem.AreaPrice ap)
        {
            live.AreaTicket = ap.R.Ticket;
            live.TicketOwn = ap.R.OwnTicket != 0;
            live.TicketWaits = ap.TicketWaits;
            live.AreaLesson = ap.LessonPrice;
            live.LessonDefault = ap.LessonDefault;
            live.LessonOwn = ap.LessonOwn;
            live.PassEarly = ap.R.Plan.Early;
            live.PassRisePct = ap.R.Plan.RisePct;
            live.PassSaleMask = ap.R.Plan.SaleMask;
            live.PassRiseMask = ap.R.Plan.RiseMask;
            live.PassNextEarly = ap.R.Next.Early;
            live.PassNextRisePct = ap.R.Next.RisePct;
            live.PassNextSaleMask = ap.R.Next.SaleMask;
            live.PassNextRiseMask = ap.R.Next.RiseMask;
            live.PlanOwn = ap.R.OwnPlan != 0;
            live.PlanOwnEarly = ap.R.OwnEarly != 0;
            live.PlanLocked = ap.R.Locked != 0;
            live.PlanOnDefault = ap.R.OnDefault != 0;
            live.PassNow = ap.SalePrice;
            live.PassDemandPct = ap.SalePrice > 0 ? HubRules.Percent(SkiBudgetRules.MeanPassDemand(live.Budgets, ap.SalePrice, ap.SeasonTicket, ap.ValueLeft, ap.Worth)) : -1;
            live.ValueLeftPct = HubRules.Percent(ap.ValueLeft);
            live.SeasonMonth = SkiPassPlanRules.MonthOf(ap.SeasonPos);
            live.SeasonFirstMonth = ap.FirstMonth;
            live.WinterStart = (float)ap.WinterStart;
            live.WinterEnd = (float)ap.WinterEnd;
            live.DayWorthPct = ap.WorthKnown ? HubRules.Percent(ap.Worth) : -1;
            live.PassTicket = ap.PassTicket;
            live.SeasonPassTicket = ap.SeasonTicket;
            live.PassSeasonPct = (int)math.round(100.0 * ap.SeasonWorth);   // up to 125, HubRules.Percent stops at 100
        }

        /// <summary>The Net rows (and the two earlier rows that are Net terms: TicketsThisMonth, LessonIncomeMonth) from the terms
        /// NetMonth uses, so the UI's rows and the Net come from one HubMonthMoney.</summary>
        private static void SetNetRows(ref ResortLiveStats live, in HubMonthMoney money)
        {
            live.TicketsThisMonth = money.TicketIncome;
            live.LodgeIncomeMonth = money.LodgeIncome;
            live.LessonIncomeMonth = money.LessonIncome;
            live.PassIncomeMonth = money.PassIncome;
            live.LiftChargedMonth = money.LiftCost;
            live.RunCostMonth = money.RunCost;
            live.BuildingsSoFar = money.BuildingsCost;
            live.WagesSoFar = money.WagesCost;
            live.BusChargedMonth = money.BusCost;
            live.IncomeMonth = HubRules.IncomeMonth(in money);
            live.CostsMonth = HubRules.CostsMonth(in money);
        }

        // Scratch of SignPanelOf (the sign's Efficiency buffer and HubRules.SignFactorRows), grown once.
        private readonly List<byte> m_SignFactorIds = new List<byte>(16);
        private readonly List<float> m_SignFactorValues = new List<float>(16);
        private readonly List<int> m_SignFactorOrder = new List<int>(16);
        private readonly List<HubSignFactor> m_SignFactorRows = new List<HubSignFactor>(16);
        private float[] m_SignFactorArray = new float[16];

        /// <summary>The Welcome Sign alone, as its vanilla info panel shows it. Efficiency =
        /// round(100 x BuildingUtils.GetEfficiency(buffer)) (EfficiencySection.cs:88-93) and its factor rows (HubRules.SignFactorRows). Staff
        /// = EmployeesSection.AddEmployees (:212-232) for a building that is no spawnable: level 1, EmploymentData.GetWorkplacesData /
        /// GetEmployeesData, so the max and the split match the panel to the digit. Upkeep and wages = the sign's own BuildingCostSplit
        /// (passed in, -1 unknown). Main thread, inside the live rebuild (the buffers are read like AddJobs reads them). The factor array is
        /// allocated only when the sign has rows (usually none or one).</summary>
        private HubSignPanel SignPanelOf(Entity sign, float upkeepMonth, float wagesMonth)
        {
            HubSignPanel p = HubSignPanel.Unknown;
            p.UpkeepMonth = upkeepMonth >= 0f ? RoundToInt(upkeepMonth) : -1;
            p.WagesMonth = wagesMonth >= 0f ? RoundToInt(wagesMonth) : -1;
            if (sign == Entity.Null || !EntityManager.Exists(sign))
                return p;
            if (EntityManager.TryGetBuffer(sign, true, out DynamicBuffer<Efficiency> eff))
            {
                m_SignFactorIds.Clear();
                m_SignFactorValues.Clear();
                if (m_SignFactorArray.Length < eff.Length)
                    m_SignFactorArray = new float[Math.Max(eff.Length, 2 * m_SignFactorArray.Length)];
                for (int i = 0; i < eff.Length; i++)
                {
                    m_SignFactorIds.Add((byte)eff[i].m_Factor);
                    m_SignFactorValues.Add(eff[i].m_Efficiency);
                    m_SignFactorArray[i] = eff[i].m_Efficiency;
                }
                // BuildingUtils.GetEfficiency(buffer), bit for bit (the Span overload does not resolve against the game's mscorlib)
                p.EfficiencyPct = (int)math.round(100f * SkiResortScore.SignEfficiency(m_SignFactorArray, eff.Length));
                if (HubRules.SignFactorRows(m_SignFactorIds, m_SignFactorValues, p.EfficiencyPct, m_SignFactorOrder, m_SignFactorRows) > 0)
                    p.Factors = m_SignFactorRows.ToArray();
            }
            if (EntityManager.TryGetBuffer(sign, true, out DynamicBuffer<Employee> employees) &&
                EntityManager.TryGetComponent(sign, out WorkProvider wp) &&
                EntityManager.TryGetComponent(sign, out PrefabRef prefabRef) &&
                EntityManager.TryGetComponent(prefabRef.m_Prefab, out WorkplaceData workplace))
            {
                // EmploymentData.GetWorkplacesData (EmploymentData.cs:58-62): the building level is 1 for a building without
                // SpawnableBuildingData (EmployeesSection.cs:214)
                Workplaces places = EconomyUtils.CalculateNumberOfWorkplaces(wp.m_MaxWorkers, workplace.m_Complexity, 1);
                p.EduJobs0 = places.m_Uneducated;
                p.EduJobs1 = places.m_PoorlyEducated;
                p.EduJobs2 = places.m_Educated;
                p.EduJobs3 = places.m_WellEducated;
                p.EduJobs4 = places.m_HighlyEducated;
                p.Jobs = p.EduJobs0 + p.EduJobs1 + p.EduJobs2 + p.EduJobs3 + p.EduJobs4;
                // EmploymentData.GetEmployeesData (:64-92): employees by Employee.m_Level 0..4
                for (int i = 0; i < employees.Length; i++)
                {
                    switch (employees[i].m_Level)
                    {
                        case 0: p.EduFilled0++; break;
                        case 1: p.EduFilled1++; break;
                        case 2: p.EduFilled2++; break;
                        case 3: p.EduFilled3++; break;
                        case 4: p.EduFilled4++; break;
                    }
                }
                p.Filled = employees.Length;
            }
            return p;
        }

        private void AddJobs(Entity building, ref int jobs, ref int filled)
        {
            // WorkProvider.m_MaxWorkers (missing = 0) and the Employee buffer length (Workplace.cs:38-51,
            // EmployeesSection.cs:87-93).
            if (EntityManager.TryGetComponent(building, out WorkProvider wp))
                jobs += wp.m_MaxWorkers;
            if (EntityManager.HasBuffer<Employee>(building))
                filled += EntityManager.GetBuffer<Employee>(building, isReadOnly: true).Length;
        }

        /// <summary>The per-rebuild inputs of BuildingCostSplit. False (every building cost −1) when
        /// the economy singleton or the resource prefabs are not available.</summary>
        private bool PrepareUpkeep(out EconomyParameterData economy, out ResourcePrefabs resourcePrefabs)
        {
            economy = default;
            resourcePrefabs = default;
            if (m_EconomyQuery.IsEmptyIgnoreFilter)
                return false;
            economy = m_EconomyQuery.GetSingleton<EconomyParameterData>();
            resourcePrefabs = m_ResourceSystem.GetPrefabs();   // ResourceSystem.cs:172
            // The lookups are read on the main thread: complete their writers first (the wait is counted).
            long waitFrom = Stopwatch.GetTimestamp();
            CompleteDependency();
            m_WaitTicks += Stopwatch.GetTimestamp() - waitFrom;
            m_ServiceUpkeepLookup.Update(this);
            m_InstalledUpgradeLookup.Update(this);
            m_PrefabRefLookup.Update(this);
            m_ServiceUsageLookup.Update(this);
            m_EmployeeLookup.Update(this);
            if (!m_UpkeepScratchList.IsCreated)
                m_UpkeepScratchList = new NativeList<ServiceUpkeepData>(4, Allocator.Persistent);
            return true;
        }

        /// <summary>CityServiceBudgetSystem.cs:392-421 for ONE sign (its installed lodges merged by GetUpkeepWithUsageScale), split into
        /// the building part and the wage part, per month at the current service budget: x budget / 100 x daysPerYear / 12. Per entry
        /// with amount &gt; 0: RoundToInt(value), value including the wage for the Money entry and x 0.1 when inactive, as vanilla's
        /// m_FullCost (:420). The wage part = the wage when a Money entry was seen (it is 0 for an inactive sign,
        /// CityServiceUpkeepSystem.cs:628-633). Rounding before the budget scale differs from vanilla's m_Cost by &lt; 1 credit per entry
        /// per day ("game formula"). False (both -1) when the prefab has no ServiceObjectData or ServiceUpkeepData, or the budget reads
        /// &lt;= 0 (no budget entry yet, :1063-1066).</summary>
        private bool BuildingCostSplit(Entity sign, Entity prefab, EconomyParameterData economy, ResourcePrefabs resourcePrefabs,
                                       out float buildingsMonth, out float wagesMonth)
        {
            buildingsMonth = -1f;
            wagesMonth = -1f;
            if (prefab == Entity.Null || !EntityManager.TryGetComponent(prefab, out ServiceObjectData serviceObject) ||
                !m_ServiceUpkeepLookup.HasBuffer(prefab))
                return false;
            bool inactive = EntityManager.TryGetComponent(sign, out Building building) &&
                            BuildingUtils.CheckOption(building, BuildingOption.Inactive);   // :396 (BuildingUtils.cs:351-354)
            m_UpkeepScratchList.Clear();
            CityServiceUpkeepSystem.GetUpkeepWithUsageScale(m_UpkeepScratchList, m_ServiceUpkeepLookup, m_InstalledUpgradeLookup,
                m_PrefabRefLookup, m_ServiceUsageLookup, sign, prefab, inactive);                                       // :397 (CityServiceUpkeepSystem.cs:645)
            int wage = CityServiceUpkeepSystem.GetUpkeepOfEmployeeWage(m_EmployeeLookup, sign, economy, inactive);       // :398 (:628)
            DynamicBuffer<CityModifier> modifiers = default;
            Entity city = m_CitySystem.City;
            bool haveModifiers = city != Entity.Null && EntityManager.HasBuffer<CityModifier>(city);
            if (haveModifiers)
                modifiers = EntityManager.GetBuffer<CityModifier>(city, isReadOnly: true);
            long perDay = 0;
            bool moneySeen = false;
            for (int j = 0; j < m_UpkeepScratchList.Length; j++)
            {
                ServiceUpkeepData d = m_UpkeepScratchList[j];
                int amount = d.m_Upkeep.m_Amount;
                float value = amount * EconomyUtils.GetMarketPrice(d.m_Upkeep.m_Resource, resourcePrefabs, EntityManager);   // :403 (EntityManager overload, EconomyUtils.cs:1245)
                bool money = d.m_Upkeep.m_Resource == Resource.Money;
                if (money)
                {
                    if (haveModifiers)
                        CityUtils.ApplyModifier(ref value, modifiers, CityModifierType.CityServiceBuildingBaseUpkeepCost);   // :407
                    value += wage;                                                                                            // :408
                    if (inactive)
                        value *= 0.1f;                                                                                        // :409-412
                }
                if (amount > 0)
                {
                    perDay += UnityEngine.Mathf.RoundToInt(value);   // m_FullCost (:420)
                    if (money)
                        moneySeen = true;
                }
            }
            int budget = ServiceBudget(serviceObject.m_Service);
            if (budget <= 0)
                return false;
            long wageDay = moneySeen ? wage : 0;
            long buildingsDay = perDay - wageDay;
            float factor = budget / 100f * math.max(1, m_TimeSystem.daysPerYear) / 12f;
            buildingsMonth = buildingsDay * factor;
            wagesMonth = wageDay * factor;
            return true;
        }

        /// <summary>CityServiceBudgetSystem.GetServiceBudget(service) once per service per rebuild (it completes m_TempArrayDeps and
        /// reads the budget singleton, :1060-1066). 0 = no budget entry yet. A throw (no budget singleton yet) reads -1 for this rebuild
        /// with one WARN per load: the hub then shows "n/a" for buildings and wages, never a wrong number.</summary>
        private int ServiceBudget(Entity service)
        {
            if (m_BudgetOf.TryGetValue(service, out int cached))
                return cached;
            int budget;
            try
            {
                budget = m_CityServiceBudget.GetServiceBudget(service);
            }
            catch (Exception e)
            {
                budget = -1;
                if (!m_BudgetWarned)
                {
                    m_BudgetWarned = true;
                    Mod.Log.Warn($"Stats: CityServiceBudgetSystem.GetServiceBudget threw ({e.GetType().Name}: {e.Message}) — " +
                                 "buildings and wages read n/a until it answers (warned once per load)");
                }
            }
            m_BudgetOf[service] = budget;
            return budget;
        }

        /// <summary>CityStats: the settings (one read each), the snow flags and the other-mod labels. The trip planner label and whether
        /// it blocks ski days (SkiDaySystem's accessors, set at each Game load and on a change during play, each followed by its
        /// Revision++).</summary>
        private CityStats ReadCity()
        {
            SkiResortSettings settings = Mod.Settings;
            int k = settings != null ? settings.AttractivenessScaleK : SkiResortSettings.DefaultAttractivenessScaleK;
            int backcountry = settings != null ? settings.BackcountryValuePercent : SkiResortSettings.DefaultBackcountryValuePercent;
            int ticket = settings != null ? settings.LiftTicketPrice : SkiMoneyRules.TicketPriceDefault;
            return new CityStats
            {
                Known = true,
                DaysPerYear = m_TimeSystem.daysPerYear,
                ScaleK = math.clamp(k, SkiResortScore.MinK, SkiResortScore.MaxK),
                BackcountryPct = math.clamp(backcountry, 0, 100),
                TicketPrice = SkiMoneyRules.ClampTicketPrice(ticket),
                TicketAuto = settings == null || settings.LiftTicketAutomatic,
                SnowGating = m_SnowLine.IsSnowGatingEnabled(),
                SnowmakingMarginC = m_SnowLine.GetSnowmakingMarginC(),
                SnowVisualsOff = m_Injection.GetSnowSummary().SnowVisualsOff,
                TourismOverhaul = Mod.TourismOverhaulDetected,
                RealisticWorkplaces = SkiOtherMods.RealisticWorkplacesDetected,
                TripPlanner = m_SkiDays != null ? m_SkiDays.TripPlannerLabel ?? "" : "",
                TripPlannerBlocksSkiDays = m_SkiDays != null && m_SkiDays.TripPlannerBlocksSkiDays,
                // the settings the ticket system reads
                PassShare = SkiMoneyRules.ClampPassShare(settings != null ? settings.SeasonPassShare : SkiMoneyRules.PassShareDefault),
                PassPrice = SkiMoneyRules.ClampPassSetting(settings != null ? settings.SeasonPassPrice : SkiMoneyRules.PassPriceAuto),
                // the ledger month key's calendar month, 0..11 (MonthOfKey is 1..12)
                Month = SkiMoneyRules.MonthOfKey(SkiMoneyRules.MonthKey(m_TimeSystem.year, m_TimeSystem.normalizedDate)) - 1,
                TourismBonusPct = m_Bonus != null ? m_Bonus.AppliedPct : 0f,
                TourismBonusSumPct = m_Bonus != null ? m_Bonus.SumPct : 0f,
                TourismBonusCapPct = m_Bonus != null ? m_Bonus.CapPct : SkiResortSettings.CapPctOf(settings),
                TouristsDayMean = m_Bonus != null ? m_Bonus.TouristsDayMean : -1,
                // the season's first month 1..12 (the pass sale window, SkiPassRules)
                SeasonFirstMonth = SkiClimateCalendar.SeasonFirstMonth(m_ClimateSystem, m_PrefabSystem),
                ParkDistrictBuildings = m_DistrictCheck != null ? m_DistrictCheck.BuildingsInDistrict : 0,
            };
        }

        private void BuildProblems(int resorts, CityStats city)
        {
            long t0 = Stopwatch.GetTimestamp();
            int bandRows = 0, factorRows = 0;
            for (int s = 0; s <= resorts && s < m_ResortsNext.Count; s++)
            {
                bool notLinked = s == resorts;
                ResortStats row = m_ResortsNext[s];
                Entity sign = row.Sign;
                AreaWork work = m_Work[s];
                bool hasResult = !notLinked && work.HasResult;
                SkiResortScore.Result r = work.View.Result;

                m_PFactors.Clear();
                if (hasResult)
                {
                    m_FactorScratch.Clear();
                    m_Attractiveness.CopyEfficiencyFactors(sign, m_FactorScratch);
                    for (int i = 0; i < m_FactorScratch.Count; i++)
                    {
                        Efficiency f = m_FactorScratch[i];
                        m_PFactors.Add(new HubProblemFactor
                        {
                            Name = FactorName(f.m_Factor), EffectPct = HubRules.FactorEffectPct(f.m_Efficiency),
                        });
                    }
                }
                m_PLifts.Clear();
                m_PLiftRows.Clear();
                // The LiftNoPower rows' "if fixed". One row: its own base station powered. Two or more fold into one band row
                // (hubRules.ts foldBandRows), so they all carry the area's "all powered" number and no per-lift what-if is computed.
                int noPowerRows = 0;
                for (int k = 0; k < m_LiftsNext.Count; k++)
                {
                    if (m_LiftsNext[k].Sign == sign && ShowsNoPower(m_LiftsNext[k]))
                        noPowerRows++;
                }
                int ifAllPowered = -1;
                if (hasResult && noPowerRows >= 2 && !m_Attractiveness.TryAttractionAllPowered(sign, out ifAllPowered))
                    ifAllPowered = -1;
                for (int k = 0; k < m_LiftsNext.Count; k++)
                {
                    LiftStats l = m_LiftsNext[k];
                    if (l.Sign != sign)
                        continue;
                    m_PLifts.Add(new HubProblemLift
                    {
                        State = l.State, Powered = l.Powered, HasBase = l.HasBase, HasTop = l.HasTop,
                        CustomName = l.CustomName, // the station-pair row takes the kept name
                        // The row's type (its build items, NoType reads fixed-grip) and Mixed.
                        Type = l.TypeIndex == LiftCensus.NoType ? (byte)0 : l.TypeIndex,
                        Mixed = l.Mixed,
                        BendTenths = l.BendTenths, BendTower = l.BendTower, // the LiftBend row
                        TrainTower = l.TrainTower,                          // the LiftTrainLimit row
                        LowSpan = l.LowSpan, LowFrom = l.LowFrom, LowTo = l.LowTo, LowTenths = l.LowTenths,   // the LiftLowSpan row
                        Carriers = l.Type == "gondola" || l.Type == "tram" ? (byte)1 : l.Type == "tbar" ? (byte)2 : (byte)0,
                        // The row's raw "if fixed" (HubProblems.Build keeps it only above the attraction)
                        IfPowered = !hasResult || !ShowsNoPower(l) ? -1
                            : noPowerRows >= 2 ? ifAllPowered
                            : m_Attractiveness.TryAttractionIfPowered(sign, l.Entity, l.Top, out int ifPowered) ? ifPowered : -1,
                        // The LiftNoPower row names what the base station lacks: a supply, or power on the one it has
                        PowerCause = ShowsNoPower(l) ? (byte)PowerCauseOf(l) : (byte)0,
                        Ruin = l.Status == (int)HubLiftStatus.Destroyed,   // the LiftRuin row
                        // The LiftNoRiders row (a running lift no skier reaches; the hub row's own LIFT_FEED, Unknown without skiers and
                        // for a lift the player closed)
                        Feed = l.HasBase && !(Riders != null && (Riders.IsPlayerClosed(l.Entity) || Riders.IsPlayerClosed(l.Top))) ? FeedOf(l.Entity) : (byte)0,
                        // The LiftLongLine row (the line held long, LongLineOf)
                        LongLine = l.LongLine, Line = l.Line,
                        Out = l.HasBase && Riders != null && Riders.IsLiftOut(l.Entity),   // the LiftOut row
                    });
                    m_PLiftRows.Add(k);
                }
                SkiResortAggregate.Agg a = m_Agg[s];
                // The ski-day rows only for a sign with a SkiDaySystem view while ski days are on.
                bool skiDayRows = !notLinked && work.HasSkiDays && !m_SkiDaysOff;
                SkiDayAreaView d = work.SkiDays;
                // Summit lodges not lift-served and the IfLodgesOn ladder.
                if (!notLinked)
                    CountSummitNotServed(sign, ref m_Work[s], hasResult, in r);
                work = m_Work[s];
                int ifLodgesOn = hasResult && row.Lodges > 0 ? IfLodgesOnApplied(s, sign, in r) : -1;
                // This area's top-level schools (Not linked: those on no sign), the road-less ones and the first of each (lowest entity) for
                // the rows' subjects.
                SchoolFacts(notLinked ? Entity.Null : sign, out int schoolsHere, out Entity firstSchool,
                            out int schoolsNoRoad, out Entity firstSchoolNoRoad);
                BusFacts(sign, skiDayRows, out StopsWithoutBus lodgeNoRoad, out StopsWithoutBus noWay, out StopsWithoutBus tooLong, out StopsWithoutBus traffic);
                // the area's trail ends short of another trail (TrailSystem.Joins.cs); none on the Not linked entry
                int looseEnds = m_FrozenTrails.LooseEndsOfGate(notLinked ? Entity.Null : sign, out TrailSystem.LooseEndRow loose);
                var input = new HubProblemInput
                {
                    Unlinked = notLinked,
                    SkiingOff = !notLinked && Riders != null ? (byte)Riders.OffState : (byte)0,
                    Lodges = row.Lodges, LodgesActive = work.LodgesActive, FreeLodges = row.FreeLodges,
                    EfficiencyPct = hasResult ? work.View.EfficiencyPct : -1,
                    Factors = m_PFactors,
                    Lifts = m_PLifts,
                    LiftRows = row.LiftRows, Runs = row.Runs,
                    // the counts the rows print are trails; Runs stays the rule's number (NoRuns)
                    RunsUnserved = hasResult ? Math.Max(0, r.RunsUnserved - work.CatTracksUnserved) : 0,
                    RunsUnrateable = a.Unrateable,
                    RunsRating = Math.Max(0, row.Runs - row.CatTracks - row.Rated - a.Unrateable),
                    RunsFlat = hasResult ? Math.Max(0, r.RunsFlat - work.CatTracksFlat) : 0,
                    HazardClosedTrails = notLinked ? 0 : work.HazardClosed,
                    HazardDebrisTrails = notLinked ? 0 : work.HazardDebris,
                    BackcountryPct = hasResult ? r.BackcountryPercent : city.BackcountryPct,
                    AttractionFull = hasResult ? r.AttractionFullEfficiency : -1,
                    IfOneLodge = hasResult && row.Lodges == 0 ? HubRules.AttractionWithLodges(in r, 1) : -1,
                    // The ladder over every lodge of the area switched on (IfLodgesOnApplied).
                    IfLodgesOn = ifLodgesOn,
                    // Road edges, read in the building walk (no result needed: a placement fact).
                    SignNoRoad = !notLinked && work.SignNoRoad,
                    LodgesNoRoad = notLinked ? 0 : work.LodgesNoRoad,
                    // the resort-closed lodges are not a problem while the area is off-season.
                    OffSeason = !notLinked && m_OffSeason.IsOffSeason(sign),
                    SeasonAwaited = !notLinked && m_OffSeason.AwaitsFirstObservation(sign),
                    LodgesClosedByResort = notLinked ? 0 : work.LodgesClosedByResort,
                    NoOpenRun = hasResult && r.SeasonRuns == 0,
                    // From SkiDaySystem's view (else false / 0 / 0).
                    SkiDaysCannotReach = skiDayRows && d.CannotReach,
                    SkiDaysReachCause = skiDayRows && d.CannotReach ? (int)d.ReachCause : 0,
                    SkiDaysOutOfTime = skiDayRows && d.ManyTooLate,
                    NoGuestsNearTenthsKm = skiDayRows && hasResult && r.RunsCounted > 0 && m_ReachCensus.TryGetReading(sign, out SkiReachCensusSystem.Reading near) &&
                                           SkiDayRules.NoGuestsNear(near.Households, near.Near) ? SkiDayRules.TenthsKm(near.NearestM) : 0,
                    LodgesNoParking = skiDayRows ? d.LodgesNoParking : 0,
                    LodgesNotSlopeside = skiDayRows ? d.LodgesNotSlopeside : 0,
                    DepotsNoRoad = skiDayRows ? d.DepotsNoRoad : 0,
                    BusLodgeNoRoad = lodgeNoRoad.Count, BusNoWay = noWay.Count, BusTooLong = tooLong.Count,
                    BusTraffic = traffic.Count, BusTrafficStuck = traffic.Stuck,
                    // Did the band show the Efficiency row on this area's previous build?
                    EfficiencyRowWasOn = !notLinked && m_EffRowOn.Contains(sign),
                    // Rows 24 and 25. School: active, runs count, none of them a counted green or cat track. Closed: such a run
                    // exists but none is open (the row's detail 1).
                    SummitLodgesNotServed = notLinked ? 0 : work.SummitNotServed,
                    IfSummitServed = notLinked ? -1 : work.IfSummitServed,
                    Attraction = hasResult ? r.Attraction : -1,
                    SchoolNoGreenRun = hasResult && r.SchoolActive && r.RunsCounted > 0 && !r.SchoolRunCounted,
                    SchoolRunClosed = hasResult && HubRules.SchoolRunClosed(r.BandsWhenOpen),
                    // Road-less top-level schools join LodgeNoRoad. Unlinked ones get their Not linked row.
                    SchoolsNoRoad = notLinked ? 0 : schoolsNoRoad,
                    FreeSchools = notLinked ? schoolsHere : 0,
                    LooseEnds = looseEnds, LooseFirstTop = loose.Top,
                };
                HubProblems.Build(in input, m_POut);
                for (int i = 0; i < m_POut.Count; i++)
                {
                    HubProblem p = m_POut[i];
                    bool liftRow = p.LiftIndex >= 0 && p.LiftIndex < m_PLiftRows.Count;
                    LiftStats lift = liftRow ? m_LiftsNext[m_PLiftRows[p.LiftIndex]] : default;
                    int code = (int)p.Code;
                    // Subject: the sign for the lodge, efficiency and SignNoRoad rows. LodgeNoRoad: the lodge (lowest entity) with no road. A lift
                    // row: its census id. The lodge with the most car failures (else the sign), the first lodge with no parking, the first lodge far
                    // from the runs (lowest entity, SkiDaySystem's view). Else Null.
                    Entity subject = liftRow ? lift.Entity : Entity.Null;
                    if ((code >= 1 && code <= 4) || p.Code == HubProblemCode.SignNoRoad || p.Code == HubProblemCode.SkiDaysNoGuestsNear ||
                        p.Code == HubProblemCode.SkiDaysOutOfTime || p.Code == HubProblemCode.SkiingOff)
                        subject = sign;
                    else if (p.Code == HubProblemCode.LodgeNoRoad)
                        subject = work.LodgesNoRoad > 0 ? work.LodgeNoRoad : firstSchoolNoRoad; // a school alone
                    else if (p.Code == HubProblemCode.SchoolsNotLinked)
                        subject = firstSchool; // the first school on no sign (the click flies there)
                    else if (p.Code == HubProblemCode.SkiDaysCannotReach)
                        subject = d.ReachLodge != Entity.Null ? d.ReachLodge : sign;
                    else if (p.Code == HubProblemCode.NoParkingNearLodge)
                        subject = d.FirstLodgeNoParking;
                    else if (p.Code == HubProblemCode.LodgeNotSlopeside)
                        subject = d.FirstLodgeNotSlopeside;
                    else if (p.Code == HubProblemCode.DepotNoRoad)
                        subject = d.FirstDepotProblem;
                    else if (p.Code == HubProblemCode.BusLodgeNoRoad)
                        subject = lodgeNoRoad.First;
                    else if (p.Code == HubProblemCode.BusNoWay)
                        subject = noWay.First;
                    else if (p.Code == HubProblemCode.BusTooLong)
                        subject = tooLong.First;
                    else if (p.Code == HubProblemCode.BusTraffic)
                        subject = traffic.First;
                    else if (p.Code == HubProblemCode.SummitLodgeNotLiftServed)
                        subject = work.SummitNotServedLodge; // the lowest such lodge
                    else if (p.Code == HubProblemCode.SchoolNoGreenRun)
                        subject = firstSchool != Entity.Null ? firstSchool : sign; // the school (else the sign)
                    // LiftBend: the bent tower's node with no top, so focusLift flies to that tower (SkiResortHubUISystem.ApplyFocusLift).
                    Entity subjectTop = liftRow ? lift.Top : Entity.Null;
                    if (p.Code == HubProblemCode.LiftBend && lift.BendNode != Entity.Null)
                    {
                        subject = lift.BendNode;
                        subjectTop = Entity.Null;
                    }
                    // LiftTrainLimit: the same with the tower past its train's limits.
                    if (p.Code == HubProblemCode.LiftTrainLimit && lift.TrainNode != Entity.Null)
                    {
                        subject = lift.TrainNode;
                        subjectTop = Entity.Null;
                    }
                    // LiftLowSpan: the low span's edge with no top, so focusLift flies to its low point.
                    if (p.Code == HubProblemCode.LiftLowSpan && lift.LowEdge != Entity.Null)
                    {
                        subject = lift.LowEdge;
                        subjectTop = Entity.Null;
                    }
                    // TrailLooseEnd: the first trail and the trail beside it (the hub's click goes on through the trails' own rows)
                    if (p.Code == HubProblemCode.TrailLooseEnd)
                    {
                        subject = loose.Trail;
                        subjectTop = loose.Host;
                    }
                    // LodgeNoRoad: the lodge's cat track stops short. Detail = the meters it lacks, the top = what it stops short of (Null: a linked track)
                    int detail = p.Detail;
                    if (p.Code == HubProblemCode.LodgeNoRoad && work.LodgesNoRoad > 0)
                        detail = m_Attractiveness.SupplyGapOf(subject, out subjectTop);
                    if (p.Code == HubProblemCode.Efficiency)
                        m_EffRowOnNext.Add(sign); // the band shows it on this build (Not linked never has one)
                    m_ProblemsNext.Add(new ProblemStats
                    {
                        Sign = sign,
                        Code = code,
                        Severity = p.Severity,
                        Subject = subject,
                        SubjectTop = subjectTop,
                        Name = liftRow ? lift.Name ?? "" : "",
                        Count = p.Count,
                        Pct = p.Pct,
                        Factor = p.Factor ?? "",
                        More = p.More,
                        Detail = detail,
                        IfFixed = p.IfFixed,
                        BuildItem = p.BuildItem ?? "",
                    });
                    if (p.Code == HubProblemCode.Factor)
                        factorRows++;
                    else
                        bandRows++;
                }
            }
            // This build's Efficiency rows become the next build's state. COPY, not swap (both sets are readonly, CS0191). A sign that is
            // gone drops out. No allocation once grown. A foreach + Add, not UnionWith: UnionWith(IEnumerable<T>) enumerates through the
            // interface and boxes the enumerator (System.Core HashSet`1, the game's own copy). The struct enumerator does not.
            m_EffRowOn.Clear();
            foreach (Entity e in m_EffRowOnNext)
                m_EffRowOn.Add(e);
            m_EffRowOnNext.Clear();
            m_LastProblemsMs = SkiFrameCost.Ms(t0);
            if (!m_ProblemsLogged)
            {
                m_ProblemsLogged = true;
                m_ProblemsLine = $"Stats [problems] first build this load: {resorts + 1} area(s), {bandRows} band row(s), " +
                                 $"{factorRows} factor row(s) in {m_LastProblemsMs:F2} ms (B5b no-power gains: {m_Attractiveness.WhatIfCostText()})";   // written after the rebuild's timer
            }
        }

        private static bool ShowsNoPower(in LiftStats l) => HubRules.ShowsNoPower(l.State, l.Powered, l.Status == (int)HubLiftStatus.Destroyed);

        /// <summary>Why this lift has no power (StationLvRule.Cause).</summary>
        private LiftPowerCause PowerCauseOf(in LiftStats lift)
        {
            bool ruin = IsRuin(lift.Entity) || IsRuin(lift.Top);
            StationLvStubProbe.TrySupply(EntityManager, lift.Entity, out StationSupply supply, out bool stubRoad);
            return StationLvRule.Cause(ruin, supply, stubRoad, MidStationSystem.IsFed(EntityManager, lift.Entity));
        }

        private bool IsRuin(Entity station) => EntityManager.Exists(station) && EntityManager.HasComponent<Game.Common.Destroyed>(station);

        /// <summary>The area's ACTIVE lodges whose row counts more when summit-served (MuSummit &gt; Mu: the Hut and the Summit lodge)
        /// and that are not (LodgeInfo.SummitServed of the attraction model's last recompute), and the lowest such lodge by (Index,
        /// Version): HubProblemCode 24's count and subject. with a result, also the row's "if fixed" (w.IfSummitServed): the ladder over
        /// the same lodges with each of those marked served (HubRules.AttractionWithLadder). HubProblems.Build keeps it only as a gain.
        /// Allocation-free after m_LodgeInfo and m_LadderLodges grow.</summary>
        private void CountSummitNotServed(Entity sign, ref AreaWork w, bool hasResult, in SkiResortScore.Result r)
        {
            w.SummitNotServed = 0;
            w.SummitNotServedLodge = Entity.Null;
            w.IfSummitServed = -1;
            m_Attractiveness.CopyActiveLodgeInfo(sign, m_LodgeInfo);
            IReadOnlyList<LodgeDef> lodges = SkiCatalog.Lodges;
            m_LadderLodges.Clear();
            for (int i = 0; i < m_LodgeInfo.Count; i++)
            {
                SkiResortAttractivenessSystem.LodgeInfo info = m_LodgeInfo[i];
                LodgeDef def = info.LodgeIndex >= 0 && info.LodgeIndex < lodges.Count ? lodges[info.LodgeIndex] : null;
                bool counts = def != null && def.MuSummit > def.Mu && !info.SummitServed;
                m_LadderLodges.Add(new SkiResortScore.LodgeInput { LodgeIndex = info.LodgeIndex, SummitServed = info.SummitServed || counts });
                if (!counts)
                    continue;
                Entity lodge = info.Lodge;
                Entity first = w.SummitNotServedLodge;
                if (w.SummitNotServed == 0 || lodge.Index < first.Index || (lodge.Index == first.Index && lodge.Version < first.Version))
                    w.SummitNotServedLodge = lodge;
                w.SummitNotServed++;
            }
            if (hasResult && w.SummitNotServed > 0)
                w.IfSummitServed = HubRules.AttractionWithLadder(in r, m_LadderLodges);
            m_LadderLodges.Clear();
            m_LodgeInfo.Clear();
        }

        private SkiBaseAreaSystem m_BaseAreas;
        private readonly List<bool> m_TopInBase = new List<bool>(8);   // per lift of m_AreaServeLifts

        /// <summary>The "if fixed" A of the LodgesAllOff row = the model's A with EVERY lodge the sign lists switched on. It is the ladder
        /// (SkiResortScore.LodgeBase) over their tiers in the Result's season. Each lodge counts as summit-served when a complete, powered
        /// lift top of this ski area is within Ladder.SummitServedRadiusM or in its base area (LiftServedRule.SummitServed over this area's serve lifts). The
        /// call goes through HubRules.AttractionWithLodgeApplied. Computed only for an area whose lodges are all switched off (the only row
        /// that shows it). -1 otherwise. Reads each lodge's Transform (the rebuild's existing sync point, at most a handful per area).</summary>
        private int IfLodgesOnApplied(int s, Entity sign, in SkiResortScore.Result r)
        {
            if (m_Work[s].LodgesActive > 0)
                return -1;   // HubProblems.Build shows IfLodgesOn only on LodgesAllOff (LodgesActive == 0)
            m_AreaServeLifts.Clear();
            for (int k = 0; k < m_ServeLifts.Count && k < m_CensusResort.Count && k < m_CensusRows.Count; k++)
            {
                if (m_CensusResort[k] == s && m_ServeLifts[k].Id == m_CensusRows[k].Id && m_ServeLifts[k].Top == m_CensusRows[k].Top)
                    m_AreaServeLifts.Add(m_ServeLifts[k]);
            }
            IReadOnlyDictionary<Entity, LodgeDef> lodgeDefs = m_PrefabCatalog.LodgeDefs;
            m_LadderLodges.Clear();
            for (int i = 0; i < m_LodgeEntities.Count; i++)
            {
                Entity lodge = m_LodgeEntities[i];
                if (!m_LodgeResort.TryGetValue(lodge, out int lr) || lr != s)
                    continue;
                if (!EntityManager.TryGetComponent(lodge, out PrefabRef pr))
                    continue;
                lodgeDefs.TryGetValue(pr.m_Prefab, out LodgeDef catalogRow);
                LodgeDef def = LodgeIdentity.Resolve(catalogRow, m_MergedTierOf.TryGetValue(lodge, out int mergedTier), mergedTier, SkiCatalog.Lodges);
                if (def == null)
                    continue;
                bool served = false;
                if (def.MuSummit > def.Mu && EntityManager.TryGetComponent(lodge, out Game.Objects.Transform t))
                {
                    m_BaseAreas ??= World.GetExistingSystemManaged<SkiBaseAreaSystem>();
                    m_BaseAreas?.TopsInBaseOf(lodge, m_AreaServeLifts, m_TopInBase);
                    served = LiftServedRule.SummitServed(t.m_Position.xz, m_AreaServeLifts, SkiCatalog.Ladder.SummitServedRadiusM, m_BaseAreas != null ? m_TopInBase : null);
                    for (int run = 0; !served && run < m_RunOutlines.Count && run < m_RunAreas.Count && run < m_ServedRoot.Count; run++)
                        served = m_RunAreas[run] == s && m_ServedRoot[run] >= 0 &&
                                 LiftServedRule.OutlineWithin(t.m_Position.xz, m_RunOutlines[run], SkiCatalog.Ladder.SummitRunRadiusM);
                }
                m_LadderLodges.Add(new SkiResortScore.LodgeInput { LodgeIndex = def.Index, SummitServed = served });
            }
            bool summer = (r.Flags & SkiResortScore.ScoreFlags.SummerMode) != 0;
            bool off = (r.Flags & SkiResortScore.ScoreFlags.OffSeason) != 0;   // off-season: a quarter of the winter ladder
            double winter = SkiResortScore.LodgeBase(m_LadderLodges, summer && !off, out double applied, out int _, out double _);
            m_LadderLodges.Clear();
            m_AreaServeLifts.Clear();
            return HubRules.AttractionWithLodgeApplied(in r, off ? winter * SkiResortScore.OffSeasonLodgeShare : applied);
        }

        private static string[] BuildFactorNames()
        {
            var names = new string[256];
            for (int b = 0; b < names.Length; b++)
                names[b] = "Factor" + b.ToString(CultureInfo.InvariantCulture);
            foreach (EfficiencyFactor f in Enum.GetValues(typeof(EfficiencyFactor)))
            {
                string name = Enum.GetName(typeof(EfficiencyFactor), f);
                if (!string.IsNullOrEmpty(name))
                    names[(byte)f] = name;
            }
            return names;
        }

        private static string FactorName(EfficiencyFactor f) => s_FactorNames[(byte)f];

        /// <summary>The factor NAME of an EfficiencyFactor byte (the Welcome Sign fold's rows; the hub writer reads it).</summary>
        internal static string FactorNameOf(byte f) => s_FactorNames[f];

        /// <summary>Templates from the ACTIVE dictionary (NameSystem.cs:250 precedent), English if
        /// missing. The code re-reads them every rebuild (three dictionary lookups), so a language change applies on
        /// the next rebuild. The formatted-name caches are dropped when a template changes.</summary>
        private void RefreshTemplates()
        {
            var dictionary = GameManager.instance?.localizationManager?.activeDictionary;
            string resort = Lookup(dictionary, ResortDefaultKey, ResortDefaultEnglish);
            string lift = Lookup(dictionary, LiftDefaultKey, LiftDefaultEnglish);
            m_UnlinkedName = Lookup(dictionary, UnlinkedKey, UnlinkedEnglish);
            if (!ReferenceEquals(resort, m_ResortTemplate) && resort != m_ResortTemplate)
                m_ResortNameCache.Clear();
            if (!ReferenceEquals(lift, m_LiftTemplate) && lift != m_LiftTemplate)
                m_LiftNameCache.Clear();
            m_ResortTemplate = resort;
            m_LiftTemplate = lift;
        }

        private static string Lookup(Colossal.Localization.LocalizationDictionary dictionary, string key, string english)
        {
            return dictionary != null && dictionary.TryGetValue(key, out string value) && !string.IsNullOrEmpty(value) ? value : english;
        }

        private string ResortDefault(int n)
        {
            return Format(m_ResortNameCache, m_ResortTemplate ?? ResortDefaultEnglish, n);
        }

        private string LiftDefault(int n)
        {
            return Format(m_LiftNameCache, m_LiftTemplate ?? LiftDefaultEnglish, n);
        }

        private static string Format(Dictionary<int, string> cache, string template, int n)
        {
            if (cache.TryGetValue(n, out string cached))
                return cached;
            string number = n.ToString(CultureInfo.InvariantCulture);
            string name = template.IndexOf(OrdinalPlaceholder, StringComparison.Ordinal) >= 0
                ? template.Replace(OrdinalPlaceholder, number)
                : template + " " + number;
            cache[n] = name;
            return name;
        }

        private static ulong Mix(ulong hash, uint value)
        {
            for (int b = 0; b < 4; b++)
            {
                hash ^= (value >> (8 * b)) & 0xFFu;
                hash *= 1099511628211UL;
            }
            return hash;
        }

        private static ulong MixF(ulong hash, float v)
        {
            return Mix(hash, math.asuint(v));
        }

        private static ulong MixE(ulong hash, Entity e)
        {
            return Mix(Mix(hash, (uint)e.Index), (uint)e.Version);
        }

        private static ulong MixS(ulong hash, string s)
        {
            return Mix(hash, (uint)(s == null ? 0 : s.GetHashCode()));
        }

        private static ulong MixB(ulong hash, bool b)
        {
            return Mix(hash, b ? 1u : 0u);
        }

        private static ulong HashResorts(List<ResortStats> rows)
        {
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < rows.Count; i++)
            {
                ResortStats r = rows[i];
                h = MixE(h, r.Sign);
                h = Mix(h, (uint)r.Kind);
                h = MixS(h, r.Name);
                h = MixB(h, r.CustomName);
                h = Mix(h, (uint)r.Runs);
                h = Mix(h, (uint)r.CatTracks);
                h = Mix(h, (uint)r.Rated);
                h = Mix(h, (uint)(r.Flat | r.Green << 8 | r.Blue << 16 | r.Black << 24));
                h = Mix(h, (uint)r.EuGreen);
                h = Mix(h, (uint)r.DoubleBlack);
                h = MixF(h, r.AreaM2);
                h = MixF(h, r.VerticalM);
                h = MixF(h, r.SummitM);   // the trail map reads the pair (not part of VerticalM when only the heights move)
                h = MixF(h, r.BaseM);
                h = MixB(h, r.VerticalApprox);
                h = Mix(h, (uint)r.Lodges);
                h = Mix(h, (uint)r.FreeLodges);
                h = Mix(h, (uint)r.LiftRows);
                h = MixF(h, r.LiftLengthM);
                h = MixF(h, r.CapacityPerHour);
                h = MixF(h, r.RatedPerHour);
            }
            return Mix(h, (uint)rows.Count);
        }

        private static ulong HashResortLive(List<ResortLiveStats> rows)
        {
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < rows.Count; i++)
            {
                ResortLiveStats r = rows[i];
                h = MixE(h, r.Sign);
                h = Mix(h, (uint)r.Status);
                h = Mix(h, (uint)r.RunsOpen);
                h = Mix(h, (uint)r.RunsPartly);
                h = Mix(h, (uint)r.CatTracksOpen | (uint)r.CatTracksPartly << 10 | (uint)r.CatTracksClosed << 20);
                h = MixB(h, r.SnowEstimated);
                h = MixF(h, r.SnowPct);
                h = MixF(h, r.SnowDepthCm);
                h = Mix(h, (uint)r.SeasonHint);
                h = MixB(h, r.TopTempKnown);
                h = MixF(h, r.TopTempC);
                h = Mix(h, (uint)r.Snow.GetHashCode());
                h = MixF(h, r.Snow.BaseTempC);
                h = MixF(h, r.Snow.SummitTempC);
                h = Mix(h, (uint)r.Snow.BaseSeasonCm);
                h = Mix(h, (uint)r.Snow.BaseNew24Cm);
                h = Mix(h, (uint)r.Attraction);
                h = Mix(h, (uint)r.AttractionFull);
                h = MixB(h, r.AttractionHeld);
                h = Mix(h, (uint)r.LodgesActive);
                h = MixB(h, r.Summer);
                h = MixF(h, r.LodgePart);
                h = MixF(h, r.Terrain);
                h = MixF(h, r.RunsValue);
                h = MixF(h, r.RunsValueFull);
                h = Mix(h, (uint)r.OpenSharePct);
                h = MixF(h, r.LiftsValue);
                h = Mix(h, (uint)r.LiftsComplete);
                h = Mix(h, (uint)r.LiftsCounted);
                h = MixF(h, r.VarietyMultiplier);
                h = MixF(h, r.VerticalMultiplier);
                h = MixF(h, r.ScoreVerticalM);
                h = Mix(h, (uint)r.EfficiencyPct);
                h = MixF(h, r.SharePct);
                h = MixB(h, r.EstKnown);
                h = Mix(h, (uint)r.EstTourists);
                h = Mix(h, (uint)r.NextStep);
                h = MixB(h, r.ThisMonthSinceLoad);
                h = MixB(h, r.LastMonthFull);
                h = Mix(h, (uint)r.GuestsThisMonth);
                h = Mix(h, (uint)r.TouristsThisMonth);
                h = Mix(h, (uint)r.TouristGroupsThisMonth);
                h = Mix(h, (uint)r.ResidentsThisMonth);
                h = Mix(h, (uint)r.PaidThisMonth);
                h = Mix(h, (uint)r.UnpaidThisMonth);
                h = Mix(h, (uint)r.FreeThisMonth);
                h = Mix(h, (uint)r.TicketsThisMonth);
                h = Mix(h, (uint)r.GuestsLastMonth);
                h = Mix(h, (uint)r.TouristsLastMonth);
                h = Mix(h, (uint)r.TouristGroupsLastMonth);
                h = Mix(h, (uint)r.ResidentsLastMonth);
                h = Mix(h, (uint)r.PaidLastMonth);
                h = Mix(h, (uint)r.TicketsLastMonth);
                h = Mix(h, (uint)r.TicketGate);
                h = Mix(h, (uint)r.TicketIncomeMonth);
                h = Mix(h, (uint)r.TicketPaidMonth);
                h = MixB(h, r.TicketIncomeEstimated);
                h = Mix(h, (uint)r.CostGroomingMonth);
                h = Mix(h, (uint)r.CostSnowmakingMonth);
                h = Mix(h, (uint)r.CostLightsMonth);
                h = Mix(h, (uint)r.CostCatTracksMonth);
                h = MixF(h, r.HaNatural);
                h = MixF(h, r.HaGroomed);
                h = MixF(h, r.HaSnowmaking);
                h = MixF(h, r.HaLit);
                h = MixF(h, r.HaCatTracks);
                h = Mix(h, (uint)r.LiftCostMonth);
                h = Mix(h, (uint)r.LiftsBilled);
                h = Mix(h, (uint)r.LiftsBilledReduced);
                h = Mix(h, (uint)r.BuildingsMonth);
                h = Mix(h, (uint)r.WagesMonth);
                h = Mix(h, (uint)r.Jobs);
                h = Mix(h, (uint)r.JobsFilled);
                h = Mix(h, (uint)r.NetMonth);
                h = MixB(h, r.NetEstimated);
                // Every appended field must be hashed: a field not hashed would never re-send.
                h = Mix(h, (uint)r.SkiDaysState);
                h = Mix(h, (uint)r.SkiDaysThisMonth);
                h = Mix(h, (uint)r.SkiDaysLastMonth);
                h = Mix(h, (uint)r.SkiDaysSent);
                h = Mix(h, (uint)r.SkiDaysSentCar);
                h = Mix(h, (uint)r.SkiDaysSentNoCar);
                h = Mix(h, (uint)r.SkiDaysNow);
                h = Mix(h, (uint)r.SkiDaysCap);
                h = Mix(h, (uint)r.SkiDaysLimit);
                h = Mix(h, (uint)r.SkiDaysPowderPct);
                h = MixS(h, r.LodgeBest);
                h = MixF(h, r.LodgeExtra);
                h = Mix(h, (uint)r.LuxuryIgnored);
                h = MixF(h, r.SchoolValue);
                h = Mix(h, (uint)r.PatrolledRuns);
                h = Mix(h, (uint)r.PriceTolerance);
                h = Mix(h, (uint)r.LodgeSpendMonth);
                h = Mix(h, (uint)r.PassesSoldSeason);
                h = Mix(h, (uint)r.PassIncomeSeason);
                h = Mix(h, (uint)r.PassHoldersThisMonth);
                h = Mix(h, (uint)r.PassHoldersLastMonth);
                h = Mix(h, (uint)r.PriceTurnedThisMonth);
                h = Mix(h, (uint)r.PriceTurnedLastMonth);
                h = Mix(h, (uint)r.LessonsThisMonth);
                h = Mix(h, (uint)r.LessonsLastMonth);
                h = Mix(h, (uint)r.LessonIncomeMonth);
                h = Mix(h, (uint)r.PassesPreSeason);
                h = Mix(h, (uint)r.PassIncomePreSeason);
                h = Mix(h, (uint)r.CityIncomeEst);
                h = Mix(h, (uint)r.PassIncomeMonth);
                h = Mix(h, (uint)r.PassIncomePreMonth);
                h = Mix(h, (uint)r.LodgeIncomeMonth);
                h = Mix(h, (uint)r.LiftChargedMonth);
                h = Mix(h, (uint)r.RunCostMonth);
                h = Mix(h, (uint)r.BuildingsSoFar);
                h = Mix(h, (uint)r.WagesSoFar);
                h = MixF(h, r.MonthShare);
                h = Mix(h, (uint)r.BusChargedMonth);
                h = Mix(h, (uint)r.Depots);
                h = Mix(h, (uint)r.BusGuestsMonth);
                h = Mix(h, (uint)r.BusBillMonth);
                h = Mix(h, (uint)r.IncomeMonth);
                h = Mix(h, (uint)r.CostsMonth);
                h = Mix(h, (uint)r.VarietyBands);
                h = MixF(h, r.VerticalShortM);
                h = Mix(h, (uint)r.BandsWhenOpen);
                h = MixF(h, r.BonusPct);
                h = MixF(h, r.BonusSizePct);
                h = Mix(h, (uint)r.BonusLiftLines);
                h = Mix(h, (uint)r.BonusTierPoints);
                h = Mix(h, (uint)r.BonusStars);
                h = Mix(h, (uint)r.BonusOpenSharePct);
                h = Mix(h, (uint)r.HotelGuests);
                h = Mix(h, (uint)r.HotelRented);
                h = Mix(h, (uint)r.HotelRooms);
                h = Mix(h, (uint)r.LodgesOffSeason);
                h = Mix(h, r.SchoolOffSeason ? 1u : 0u);
                h = Mix(h, (uint)r.PassesSoldMonth);
                h = Mix(h, (uint)r.AreaTicket);
                h = Mix(h, (r.TicketOwn ? 1u : 0u) | (r.TicketWaits ? 2u : 0u));
                h = Mix(h, (uint)r.AreaLesson);
                h = Mix(h, (uint)r.LessonDefault);
                h = Mix(h, r.LessonOwn ? 1u : 0u);
                h = Mix(h, (uint)r.PassEarly);
                h = Mix(h, (uint)r.PassRisePct);
                h = Mix(h, (uint)r.PassSaleMask);
                h = Mix(h, (uint)r.PassRiseMask);
                h = Mix(h, (uint)r.PassNextEarly);
                h = Mix(h, (uint)r.PassNextRisePct);
                h = Mix(h, (uint)r.PassNextSaleMask);
                h = Mix(h, (uint)r.PassNextRiseMask);
                h = Mix(h, (r.PlanOwn ? 1u : 0u) | (r.PlanLocked ? 2u : 0u) | (r.PlanOnDefault ? 4u : 0u) | (r.PlanOwnEarly ? 8u : 0u));
                h = Mix(h, (uint)r.PassNow);
                h = Mix(h, (uint)r.PassDemandPct);
                h = Mix(h, (uint)r.ValueLeftPct);
                h = Mix(h, (uint)r.SeasonMonth);
                h = Mix(h, (uint)r.SeasonFirstMonth);
                h = MixF(h, r.WinterStart);
                h = MixF(h, r.WinterEnd);
                // The Welcome Sign fold and the receipt's sum before the root
                h = MixSignPanel(h, r.SignPanel);
                h = MixF(h, r.TerrainSum);
                h = Mix(h, (uint)(r.PartLodge + 1) | ((uint)(r.PartTrails + 1) << 16));
                h = Mix(h, (uint)(r.PartLifts + 1) | ((uint)(r.PartSchool + 1) << 16));
                h = Mix(h, (uint)(r.PartParks + 1));
                h = Mix(h, (r.HazardsOn ? 1u : 0u) | ((uint)(r.DangerLevel + 1) << 1) | ((uint)r.DangerCause << 4) | ((uint)(r.PatrolCoveragePct + 1) << 8));
                h = Mix(h, (uint)(r.RunsClosed + 1) | ((uint)(r.LiftsClosed + 1) << 16));
                h = MixF(h, r.ParkValue);
                h = Mix(h, (uint)r.ParksCounted);
                h = MixF(h, r.ParkLiftValue);
                h = Mix(h, (uint)r.CutOffRoad.Index ^ ((uint)r.CutOffRoad.Version << 24));
                h = Mix(h, (uint)(r.LiftsHeld + 1));
                h = Mix(h, (uint)(r.LodgeSeason + 1));
                h = Mix(h, r.OutOfHours ? 1u : 0u);
                h = Mix(h, (r.Dark ? 1u : 0u) | ((uint)(r.UnlitOpenMin + 1) << 1) | ((uint)(r.UnlitCloseMin + 1) << 16));
                h = Mix(h, (r.OpenSeason ? 1u : 0u) | (r.SeasonOwn ? 2u : 0u) | (r.SeasonOver ? 4u : 0u) | ((uint)(r.SeasonOpen + 1) << 4) | ((uint)(r.SeasonClose + 1) << 8) |
                           ((uint)(r.SeasonMapOpen + 1) << 12) | ((uint)(r.SeasonMapClose + 1) << 16));
                h = Mix(h, (uint)(r.DayWorthPct + 1));
                h = Mix(h, (uint)r.PassLimit);
                h = Mix(h, (uint)r.PassLimitBy);
                h = Mix(h, (uint)r.PassTicket);
                h = Mix(h, (uint)r.SeasonPassTicket);
                h = Mix(h, (uint)r.PassSeasonPct);
                h = Mix(h, (uint)r.PassesInForce);
                h = Mix(h, (uint)r.SkiDaysRoom);
                for (int b = 0; r.Budgets != null && b < r.Budgets.Length; b++)
                    h = Mix(h, (uint)r.Budgets[b]);
            }
            return Mix(h, (uint)rows.Count);
        }

        /// <summary>Every member of a HubSignPanel, its factor rows included (check-stats-hash: a field left out goes stale).</summary>
        private static ulong MixSignPanel(ulong h, HubSignPanel p)
        {
            h = Mix(h, (uint)p.EfficiencyPct); h = Mix(h, (uint)p.Jobs); h = Mix(h, (uint)p.Filled);
            h = Mix(h, (uint)p.UpkeepMonth); h = Mix(h, (uint)p.WagesMonth);
            h = Mix(h, (uint)p.EduJobs0); h = Mix(h, (uint)p.EduJobs1); h = Mix(h, (uint)p.EduJobs2); h = Mix(h, (uint)p.EduJobs3); h = Mix(h, (uint)p.EduJobs4);
            h = Mix(h, (uint)p.EduFilled0); h = Mix(h, (uint)p.EduFilled1); h = Mix(h, (uint)p.EduFilled2); h = Mix(h, (uint)p.EduFilled3); h = Mix(h, (uint)p.EduFilled4);
            int n = p.Factors != null ? p.Factors.Length : 0;
            h = Mix(h, (uint)n);
            for (int k = 0; k < n; k++) { h = Mix(h, p.Factors[k].Factor); h = Mix(h, (uint)p.Factors[k].DeltaPct); h = Mix(h, (uint)p.Factors[k].ResultPct); }
            return h;
        }

        private static ulong HashRuns(List<RunStats> rows)
        {
            ulong h = 14695981039346656037UL;
            bool shownNumbers = Mod.Settings == null || Mod.Settings.ShowTrailNumbers;
            for (int i = 0; i < rows.Count; i++)
            {
                RunStats r = rows[i];
                h = MixE(h, r.Entity);
                h = MixS(h, r.Name);
                h = Mix(h, (uint)r.Kind | (r.Bound ? 1u << 8 : 0u) | (r.CustomName ? 1u << 9 : 0u) | (r.Approx ? 1u << 10 : 0u) |
                           (r.Member ? 1u << 11 : 0u) | (r.Served ? 1u << 12 : 0u) | (r.Easier ? 1u << 13 : 0u));
                h = MixF(h, r.LengthM);
                h = MixF(h, r.DropM);
                h = MixF(h, r.AreaM2);
                h = MixE(h, r.Sign);
                h = Mix(h, (uint)r.Ordinal);
                h = Mix(h, (uint)r.Band);
                h = MixF(h, r.GradePct);
                h = MixF(h, r.SteepestPct);
                h = MixE(h, r.ServedBy);
                h = MixF(h, r.ValueFull);
                h = MixF(h, r.BandValue);
                h = MixF(h, r.SizeFactor);
                h = MixF(h, r.TypeFactor);
                h = MixF(h, r.ServedFactor);
                h = Mix(h, (uint)r.GunSpacingM);
                h = Mix(h, (uint)r.LightSpacingM);
                h = Mix(h, (uint)r.PaidSteps);
                h = Mix(h, (uint)r.TrailKind);
                h = Mix(h, r.SignsOff ? 1u : 0u);
                h = Mix(h, r.Closed ? 1u : 0u);
                h = Mix(h, (r.Park ? 1u : 0u) | ((uint)r.ParkSize << 1) | ((uint)r.ParkFeatures << 3) | ((uint)r.ParkStanding << 9));
                h = Mix(h, (uint)r.ParkUpkeep);
                h = Mix(h, (uint)r.ParkWait | ((uint)(r.ParkWaitNowCm + 1) << 2));
                h = Mix(h, (uint)r.ParkWaitNeedCm);
                h = MixE(h, r.JoinTop);
                h = MixE(h, r.JoinBottom);
                h = Mix(h, (uint)r.RoadCost);
                h = Mix(h, (uint)r.DigCost);
                h = Mix(h, (uint)r.Refund);
                h = Mix(h, (uint)r.ClimbM);
                h = Mix(h, r.Undo ? 1u : 0u);
                h = Mix(h, (uint)r.Number | (shownNumbers ? 1u << 31 : 0u) | (r.DefaultName ? 1u << 30 : 0u));   // the number and the Options switch that shows it
            }
            return Mix(h, (uint)rows.Count);
        }

        private static ulong HashRunLive(List<RunLiveStats> rows)
        {
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < rows.Count; i++)
            {
                RunLiveStats r = rows[i];
                h = MixE(h, r.Entity);
                h = Mix(h, (uint)r.OpenState);
                h = MixF(h, r.OpenFactor);
                h = Mix(h, (uint)r.SnowPct);
                h = MixB(h, r.SnowEstimated);
                h = MixF(h, r.ValueNow);
                h = Mix(h, (uint)r.CostMonth);
                h = Mix(h, (uint)r.SnowDepthCm);
                h = Mix(h, (uint)(r.GunWhy | (r.GunPct << 8) | (r.GunPlace << 16)));
                h = Mix(h, (uint)(r.GroomWhy | (r.GroomPct << 8)));
                h = Mix(h, (uint)r.SnowGap);
                h = Mix(h, (uint)r.ThinM);
                h = Mix(h, (uint)r.ThinCount);
                h = Mix(h, (uint)r.IcyM);
                h = Mix(h, (uint)r.Hazard);
                h = Mix(h, (uint)r.HazardUntilMin);
                h = Mix(h, (uint)r.HazardLevel);
            }
            return Mix(h, (uint)rows.Count);
        }

        private static ulong HashLifts(List<LiftStats> rows)
        {
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < rows.Count; i++)
            {
                LiftStats r = rows[i];
                h = MixE(h, r.Entity);
                h = MixE(h, r.Top);
                h = MixE(h, r.Below);
                h = Mix(h, (r.Sights ? 1u : 0u) | (uint)(r.Summer + 1) << 1);
                h = MixE(h, r.Sign);
                h = MixS(h, r.Name);
                h = Mix(h, (uint)r.State | (r.CustomName ? 1u << 8 : 0u) | (r.AlignKnown ? 1u << 9 : 0u) | (r.HasBase ? 1u << 10 : 0u) |
                           (r.HasTop ? 1u << 11 : 0u) | (r.Powered ? 1u << 12 : 0u) | (r.Counted ? 1u << 13 : 0u) |
                           (r.BilledReduced ? 1u << 14 : 0u) | (r.SeasonClosed ? 1u << 15 : 0u) | (r.NightElsewhere ? 1u << 16 : 0u) |
                           (r.BilledClosed ? 1u << 17 : 0u));
                h = Mix(h, (uint)r.Sections);
                h = Mix(h, (uint)r.Towers);
                h = Mix(h, (uint)r.Chairs);
                h = Mix(h, (uint)r.ChairsRiding);
                h = Mix(h, (uint)r.Gaps);
                h = Mix(h, (uint)r.TowersRemoved);
                h = MixF(h, r.LengthM);
                h = MixF(h, r.RiseM);
                h = MixF(h, r.HorizontalM);
                h = MixF(h, r.AlignOffsetM);
                h = MixF(h, r.AlignYawDeg);
                h = MixF(h, r.CapacityPerHour);
                h = MixF(h, r.RatedPerHour);
                h = Mix(h, (uint)r.Status);
                h = MixF(h, r.RideTimeS);
                h = Mix(h, (uint)r.LastRideMin);
                h = Mix(h, (uint)r.RunsServed | (r.Reaches ? 1u << 31 : 0u));
                h = Mix(h, (uint)r.CostMonth);
                h = Mix(h, (uint)r.CostRunning);
                h = Mix(h, (uint)r.CostClosed);
                h = MixS(h, r.Type);
                h = Mix(h, (uint)r.TypeIndex | (r.Mixed ? 1u << 8 : 0u));
                h = Mix(h, (uint)r.Seats);
                h = MixF(h, r.SpeedMps);
                h = Mix(h, (uint)r.BendTenths);
                h = Mix(h, (uint)r.BendTower);
                h = MixE(h, r.BendNode);
                h = Mix(h, (uint)r.TrainTower);
                h = MixE(h, r.TrainNode);
                h = Mix(h, r.LowSpan ? 1u : 0u);
                h = Mix(h, (uint)r.LowFrom);
                h = Mix(h, (uint)r.LowTo);
                h = Mix(h, (uint)r.LowTenths);
                h = MixE(h, r.LowEdge);
                h = Mix(h, r.LongLine ? 1u : 0u);
                h = Mix(h, (uint)r.Line);
            }
            return Mix(h, (uint)rows.Count);
        }

        private static ulong HashProblems(List<ProblemStats> rows)
        {
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < rows.Count; i++)
            {
                ProblemStats r = rows[i];
                h = MixE(h, r.Sign);
                h = Mix(h, (uint)r.Code | (uint)r.Severity << 8);
                h = MixE(h, r.Subject);
                h = MixE(h, r.SubjectTop);
                h = MixS(h, r.Name);
                h = Mix(h, (uint)r.Count);
                h = Mix(h, (uint)r.Pct);
                h = MixS(h, r.Factor);
                h = Mix(h, (uint)r.More);
                h = Mix(h, (uint)r.Detail);
                h = Mix(h, (uint)r.IfFixed);
                h = MixS(h, r.BuildItem);
            }
            return Mix(h, (uint)rows.Count);
        }

        internal static EntityRef ToRef(Entity e)
        {
            return new EntityRef(e.Index, e.Version);
        }

        internal static Entity ToEntity(EntityRef r)
        {
            return new Entity { Index = r.Index, Version = r.Version };
        }

        /// <summary>Round half away from zero, clamped to int. Non-finite gives 0.</summary>
        private static int RoundToInt(float v)
        {
            if (!SkiMath.IsFinite(v))
                return 0;
            double r = Math.Round((double)v, MidpointRounding.AwayFromZero);
            return r >= int.MaxValue ? int.MaxValue : r <= int.MinValue ? int.MinValue : (int)r;
        }

        private static int ClampToInt(long v)
        {
            return v > int.MaxValue ? int.MaxValue : v < int.MinValue ? int.MinValue : (int)v;
        }

        private static string F(float v, string format)
        {
            return v.ToString(format, CultureInfo.InvariantCulture);
        }

        /// <summary>Multi-line description for the hub's DUMP (event time only). Appends only.</summary>
        public void AppendDump(StringBuilder sb)
        {
            try
            {
                CityStats c = City;
                sb.Append("  stats: armed ").Append(m_Armed).Append(", disabled ").Append(m_Disabled).Append(", demand ").Append(Demand)
                  .Append(", rebuilds ").Append(Rebuilds).Append(" (paused heartbeats skipped ").Append(m_PausedHeartbeatsSkipped).Append("; index scoped ").Append(m_IndexScopes).Append(", walked ").Append(m_IndexWalks)
                  .Append("; S_all from the job ").Append(m_ProvidersFromJob).Append(", walked ").Append(m_ProvidersWalked).Append(", checks ").Append(m_ProviderChecks)
                  .Append(" (").Append(m_ProviderCheckDiffs).Append(" differed))").Append(", last '").Append(LastRebuildWhy).Append("' ")
                  .Append(F(LastRebuildMs, "F2")).Append(" ms (max ").Append(F(MaxRebuildMs, "F2")).Append("), revisions ")
                  .Append(ResortsRevision).Append('/').Append(ResortLiveRevision).Append('/').Append(RunsRevision).Append('/')
                  .Append(RunLiveRevision).Append('/').Append(LiftsRevision).Append('/').Append(ProblemsRevision)
                  .Append("; city known ").Append(c.Known).Append(", days/year ").Append(c.DaysPerYear).Append(", K ").Append(c.ScaleK)
                  .Append(", backcountry ").Append(c.BackcountryPct).Append(" %, default ticket ").Append(c.TicketAuto ? "automatic" : c.TicketPrice.ToString())
                  .Append(", gating ").Append(c.SnowGating ? "on" : "off").Append(", margin ").Append(F(c.SnowmakingMarginC, "F0"))
                  .Append(" C, snow visuals ").Append(c.SnowVisualsOff ? "off" : "on").Append(", Tourism Overhaul ").Append(c.TourismOverhaul)
                  .Append(", Realistic Workplaces ").Append(c.RealisticWorkplaces)
                  .Append(", trip planner ").Append(string.IsNullOrEmpty(c.TripPlanner) ? "game's own" : c.TripPlanner)
                  .Append(c.TripPlannerBlocksSkiDays ? " (ski days off)" : "")
                  .Append(", season pass share ").Append(c.PassShare).Append(" %").Append('\n');
                for (int i = 0; i < m_Resorts.Count; i++)
                {
                    ResortStats r = m_Resorts[i];
                    bool hasLive = i < m_ResortLive.Count;
                    ResortLiveStats l = hasLive ? m_ResortLive[i] : default;
                    AppendResort(sb, i, r, l, hasLive);
                }
                for (int i = 0; i < m_Lifts.Count; i++)
                {
                    LiftStats l = m_Lifts[i];
                    sb.Append("    lift '").Append(l.Name).Append("' ").Append(SkiLog.Ent(l.Entity))
                      .Append(" [").Append(string.IsNullOrEmpty(l.Type) ? "untyped" : l.Type).Append(", ").Append(l.Seats)
                      .Append(" seats, ").Append(F(l.SpeedMps, "0.#")).Append(" m/s").Append(l.Mixed ? ", MIXES lift types" : "");
                    // A Shuttle row names the mover's view of it (DUMP time only). l.Entity is the census row id = the base station when the row has
                    // one (LiftCensus.Row.Id).
                    LiftTypeDef dumpType = l.Mixed ? null : SkiCatalog.LiftByIndex(l.TypeIndex);
                    if (dumpType != null && dumpType.Mover == MoverKind.Shuttle)
                    {
                        string shuttleText = m_Tram != null && l.HasBase ? m_Tram.DescribeShuttle(l.Entity, l.Top) : "";
                        sb.Append("; shuttle ").Append(m_Tram == null ? "mover NOT registered"
                                                       : string.IsNullOrEmpty(shuttleText) ? "none (no path)" : shuttleText);
                    }
                    sb.Append(']')
                      .Append(" state ").Append(l.State).Append(' ').Append(((HubLiftStatus)l.Status).ToString())
                      .Append(", sections ").Append(l.Sections).Append(", chairs ").Append(l.ChairsRiding).Append('/').Append(l.Chairs)
                      .Append(", length ").Append(F(l.LengthM, "F0")).Append(" m, rise ").Append(F(l.RiseM, "F0"))
                      .Append(" m, powered ").Append(l.Powered).Append(", counted ").Append(l.Counted)
                      // The run predicate as the hub applied it (state 0 / 1 = census Complete) and the capacity it left ("–" = -1, not in the area
                      // total). The row carries the closed gate through its capacity (-1 when complete + powered but closed), so read that.
                      .Append(", carries ").Append(l.CapacityPerHour >= 0f ? "Y" : "N")
                      .Append(" (capacity ").Append(l.CapacityPerHour >= 0f ? F(l.CapacityPerHour, "F0") + "/h" : "–").Append(')')
                      .Append(", ride ").Append(F(l.RideTimeS, "F0")).Append(" s, runs in reach ").Append(l.RunsServed)
                      .Append(", cost ").Append(l.CostMonth).Append("/month").Append(l.BilledClosed ? " (closed by the player)" : l.BilledReduced ? " (reduced)" : "")
                      .Append(", sign ").Append(SkiLog.Ent(l.Sign)).Append('\n');
                }
            }
            catch (Exception e)
            {
                sb.Append("  stats: DUMP failed (").Append(e.GetType().Name).Append(": ").Append(e.Message).Append(")\n");
            }
            // The score, guest, ticket and lift-charge systems' own lines.
            m_Attractiveness.AppendDump(sb);
            m_GuestCounter.AppendDump(sb);
            m_LiftTicket.AppendDump(sb);
            m_LiftCharge.AppendDump(sb);
            // The ski-day system's lines, then the lodge parking census right after. This DUMP is the one caller of both. Each in its own
            // try, so one never hides the other.
            try
            {
                m_SkiDays?.AppendDump(sb);
            }
            catch (Exception e)
            {
                sb.Append("  ski days: DUMP failed (").Append(e.GetType().Name).Append(": ").Append(e.Message).Append(")\n");
            }
            try
            {
                m_LodgeParking?.AppendDump(sb);
            }
            catch (Exception e)
            {
                sb.Append("  parking: DUMP failed (").Append(e.GetType().Name).Append(": ").Append(e.Message).Append(")\n");
            }
        }

        private void AppendResort(StringBuilder sb, int i, ResortStats r, ResortLiveStats l, bool hasLive)
        {
            bool notLinked = r.Kind == 1;
            int unrateable = 0, completeLifts = 0;
            for (int k = 0; k < m_Runs.Count; k++)
            {
                RunStats run = m_Runs[k];
                if (run.Sign == r.Sign && run.Band == -2 && !RunKindRules.IsCatTrackLink(run.Kind))
                    unrateable++;
            }
            for (int k = 0; k < m_Lifts.Count; k++)
            {
                LiftStats lift = m_Lifts[k];
                if (lift.Sign == r.Sign && (lift.State == 0 || lift.State == 1))
                    completeLifts++;
            }
            sb.Append("    resort ").Append(i + 1).Append(" '").Append(r.Name).Append("' ").Append(notLinked ? "(not linked)" : SkiLog.Ent(r.Sign))
              .Append(": runs ").Append(r.Runs).Append(", of them cat tracks ").Append(r.CatTracks).Append(" (trails rated ").Append(r.Rated).Append(": ")
              .Append(r.Flat).Append('/').Append(r.Green).Append('/').Append(r.Blue).Append('/').Append(r.Black).Append('/').Append(r.DoubleBlack)
              .Append(", unrateable ").Append(unrateable).Append(", being rated ").Append(Math.Max(0, r.Runs - r.CatTracks - r.Rated - unrateable))
              .Append("), area ").Append(F(r.AreaM2 / 10000f, "F1")).Append(" ha, vertical ").Append(F(r.VerticalM, "F0")).Append(" m")
              .Append(r.VerticalApprox ? " (approx)" : "")
              .Append(", lodges ").Append(r.Lodges).Append(" (").Append(hasLive ? l.LodgesActive : -1).Append(" on)")
              .Append(", lift rows ").Append(r.LiftRows).Append(" (").Append(completeLifts).Append(" complete), line ")
              .Append(F(r.LiftLengthM / 1000f, "F2")).Append(" km, capacity ").Append(F(r.CapacityPerHour, "F0")).Append("/h\n");
            if (!hasLive)
                return;
            sb.Append("      live: ").Append(((ResortStatus)l.Status).ToString()).Append(" (").Append(l.RunsOpen).Append(" open, ")
              .Append(l.RunsPartly).Append(" partly), snow ").Append(F(l.SnowPct, "F0")).Append(" %").Append(l.SnowEstimated ? " (estimated)" : "")
              .Append(", depth ").Append(F(l.SnowDepthCm, "F1")).Append(" cm, season ").Append(((SeasonHint)l.SeasonHint).ToString())
              .Append(", top ").Append(l.TopTempKnown ? F(l.TopTempC, "F1") : "?").Append(" C, A ").Append(l.Attraction)
              .Append(" (full ").Append(l.AttractionFull).Append(')').Append(l.AttractionHeld ? ", HELD" : "")
              .Append(", efficiency ").Append(l.EfficiencyPct).Append(" %, lodge part ").Append(F(l.LodgePart, "F1"))
              .Append(" + terrain ").Append(F(l.Terrain, "F2")).Append(", runs ").Append(F(l.RunsValue, "F2")).Append(" of ")
              .Append(F(l.RunsValueFull, "F2")).Append(" (").Append(l.OpenSharePct).Append(" %), lifts ").Append(l.LiftsCounted).Append('/')
              .Append(l.LiftsComplete).Append(" worth ").Append(F(l.LiftsValue, "F1")).Append(", share ").Append(F(l.SharePct, "F1"))
              .Append(" %, est +").Append(l.EstTourists).Append(" tourists in the city at once, next ").Append(((NextStepKind)l.NextStep).ToString()).Append('\n');
            sb.Append("      money: guests ").Append(l.GuestsThisMonth).Append(" this month").Append(l.ThisMonthSinceLoad ? " (since load)" : "")
              .Append(" (").Append(l.TouristsThisMonth).Append(" tourists in ").Append(l.TouristGroupsThisMonth).Append(" groups, ")
              .Append(l.ResidentsThisMonth).Append(" residents; paid ").Append(l.PaidThisMonth).Append(", unpaid ").Append(l.UnpaidThisMonth)
              .Append(", free ").Append(l.FreeThisMonth).Append("; tickets ").Append(l.TicketsThisMonth).Append("), last month ")
              // a partial month prints with " (partial)", as the hub shows it
              .Append(l.GuestsLastMonth >= 0
                  ? l.GuestsLastMonth.ToString(CultureInfo.InvariantCulture) + (l.LastMonthFull ? "" : " (partial)")
                  : "not counted")
              .Append(", tickets/month ").Append(l.TicketIncomeMonth).Append(l.TicketIncomeEstimated ? " ≈" : "")
              .Append(" (paid ").Append(l.TicketPaidMonth).Append("), gate ").Append(GateName(l.TicketGate))
              .Append("; runs grooming/snowmaking/lights/cat tracks ").Append(l.CostGroomingMonth).Append('/').Append(l.CostSnowmakingMonth)
              .Append('/').Append(l.CostLightsMonth).Append('/').Append(l.CostCatTracksMonth)
              .Append(" (").Append(F(l.HaGroomed, "F1")).Append('/').Append(F(l.HaSnowmaking, "F1")).Append('/').Append(F(l.HaLit, "F1"))
              .Append('/').Append(F(l.HaCatTracks, "F1")).Append(" ha; natural ").Append(F(l.HaNatural, "F1")).Append(" ha), lifts ").Append(l.LiftCostMonth)
              .Append(" (").Append(l.LiftsBilled).Append(" billed, ").Append(l.LiftsBilledReduced).Append(" reduced), buildings ")
              .Append(l.BuildingsMonth).Append(", wages ").Append(l.WagesMonth).Append(", jobs ").Append(l.JobsFilled).Append('/')
              .Append(l.Jobs).Append(", net ").Append(l.NetMonth).Append(l.NetEstimated ? " ≈" : "").Append('\n');
            if (!notLinked)
            {
                // the ski-day fields the hub sent (signs only)
                sb.Append("      ski days: ").Append(((HubSkiDayState)l.SkiDaysState).ToString()).Append(" (")
                  .Append(((SkiDayLimit)l.SkiDaysLimit).ToString()).Append(" limit, now ").Append(l.SkiDaysNow).Append(" of cap ")
                  .Append(l.SkiDaysCap).Append(", room without parking ").Append(l.SkiDaysRoom).Append("), arrived ").Append(l.SkiDaysThisMonth).Append(" this month / ")
                  .Append(l.SkiDaysLastMonth).Append(" last").Append(l.SkiDaysLastMonth >= 0 && !l.LastMonthFull ? " (partial)" : "")
                  .Append(", sent ").Append(l.SkiDaysSent).Append(" (car ").Append(l.SkiDaysSentCar).Append(", no car ")
                  .Append(l.SkiDaysSentNoCar).Append("), powder ").Append(l.SkiDaysPowderPct).Append(" %\n");
                AppendLadder(sb, r.Sign, l); // the lodge ladder, school, patrol
                AppendSignDetail(sb, r.Sign);
                AppendSignNotifications(sb, r.Sign);
            }
            AppendProblems(sb, r.Sign);
        }

        private static string GateName(int gate)
        {
            return gate < 0 ? "-" : ((SkiMoneyRules.TicketGate)gate).ToString();
        }

        /// <summary>The DUMP's ladder line of a sign: "lodges: best SkiLodgeGrand (40), extras 4, capacity 1440, tolerance 40; school on
        /// (green counted); patrols 2, runs patrolled 3; lodge spend/month 0; summit lodges not lift-served 0". Best / extras / tolerance
        /// / patrolled from the Result the hub sent. Capacity = sum of Capacity of the active lodges. Patrols = the sign's patrol
        /// upgrades. School = the Result's SchoolActive / GreenCounted. Allocates (DUMP only).</summary>
        private void AppendLadder(StringBuilder sb, Entity sign, ResortLiveStats l)
        {
            int capacity = 0;
            m_Attractiveness.CopyActiveLodgeInfo(sign, m_LodgeInfo);
            for (int i = 0; i < m_LodgeInfo.Count; i++)
            {
                SkiResortAttractivenessSystem.LodgeInfo info = m_LodgeInfo[i];
                if (info.LodgeIndex >= 0 && info.LodgeIndex < SkiCatalog.Lodges.Count)
                    capacity += SkiCatalog.Lodges[info.LodgeIndex].Capacity;
            }
            m_LodgeInfo.Clear();
            int patrols = 0;
            // patrol huts linked to this sign (the rebuild's CopyTopLevelLinks)
            HashSet<Entity> topPatrolPrefabs = m_PrefabCatalog.PatrolPrefabSet;
            for (int t = 0; t < m_TopLevel.Count; t++)
            {
                if (m_TopLevelSigns[t] == sign && EntityManager.TryGetComponent(m_TopLevel[t], out PrefabRef tpr) &&
                    topPatrolPrefabs.Contains(tpr.m_Prefab))
                    patrols++;
            }
            bool hasResult = m_Attractiveness.TryGetAreaScore(sign, out SkiResortAttractivenessSystem.AreaScoreView v);
            string bestName = "none";
            if (hasResult && v.Result.LodgeBestIndex >= 0 && v.Result.LodgeBestIndex < SkiCatalog.Lodges.Count)
            {
                LodgeDef best = SkiCatalog.Lodges[v.Result.LodgeBestIndex];
                bestName = best.Prefab + " (" + best.B.ToString("0.##", CultureInfo.InvariantCulture) + ")";
            }
            int summitNotServed = 0;
            for (int s = 0; s < m_SignEntities.Count && s < m_Work.Length; s++)
            {
                if (m_SignEntities[s] == sign)
                    summitNotServed = m_Work[s].SummitNotServed;
            }
            sb.Append("      lodges: best ").Append(bestName).Append(", extras ").Append(F(l.LodgeExtra, "0.##"))
              .Append(", capacity ").Append(capacity)
              .Append(", tolerance ").Append(l.PriceTolerance).Append("; school ")
              .Append(hasResult && v.Result.SchoolActive ? (v.Result.SchoolRunCounted ? (v.Result.GreenCounted ? "on (green counted)" : "on (cat track counted)") : "on (no counted green run or cat track)") : "off")
              .Append(" worth ").Append(F(l.SchoolValue, "0.##")).Append("; terrain parks ").Append(l.ParksCounted).Append(" worth ").Append(F(l.ParkValue, "0.##")).Append(l.ParkLiftValue > 0f ? " + park lift " + F(l.ParkLiftValue, "0.##") : "").Append("; patrols ").Append(patrols).Append(", runs patrolled ")
              .Append(l.PatrolledRuns).Append("; lodge spend/month ").Append(l.LodgeSpendMonth)
              .Append("; passes this season ").Append(l.PassesSoldSeason).Append(" +").Append(l.PassIncomeSeason)
              .Append(", pass-holder guests this month ").Append(l.PassHoldersThisMonth).Append(" / last ").Append(l.PassHoldersLastMonth)
              .Append(", passes sold this month ").Append(l.PassesSoldMonth)
              .Append(", ticket ").Append(l.AreaTicket).Append(l.TicketOwn ? " own" : l.TicketWaits ? " default, automatic from the next season on" : " default")
              .Append(", lesson ").Append(l.AreaLesson).Append(l.LessonOwn ? " own" : " default")
              .Append(", pass plan early ").Append(l.PassEarly).Append(" +").Append(l.PassRisePct).Append(" % sale 0x").Append(l.PassSaleMask.ToString("X3"))
              .Append(" rise 0x").Append(l.PassRiseMask.ToString("X3")).Append(l.PlanLocked ? " locked" : "").Append(l.PlanOnDefault ? " default" : " own")
              .Append(", next early ").Append(l.PassNextEarly).Append(" +").Append(l.PassNextRisePct).Append(" % sale 0x").Append(l.PassNextSaleMask.ToString("X3"))
              .Append(" rise 0x").Append(l.PassNextRiseMask.ToString("X3")).Append(", pass now ").Append(l.PassNow).Append(" demand ").Append(l.PassDemandPct)
              .Append(" %, season worth ").Append(l.PassSeasonPct).Append(" %, value left ").Append(l.ValueLeftPct).Append(" %, a day is worth ").Append(l.DayWorthPct)
              .Append(" %, passes in force ").Append(l.PassesInForce).Append(" of ").Append(l.PassLimit)
              .Append(", turned away by price this month ").Append(l.PriceTurnedThisMonth).Append(" / last ").Append(l.PriceTurnedLastMonth)
              .Append("; pre-season passes ").Append(l.PassesPreSeason).Append(" +").Append(l.PassIncomePreSeason)
              .Append("; lessons this month ").Append(l.LessonsThisMonth).Append(" +").Append(l.LessonIncomeMonth).Append(" / last ").Append(l.LessonsLastMonth)
              .Append("; city income estimate ").Append(l.CityIncomeEst)
              // The Net's rows of the month so far, in NetMonth's order
              .Append("; net rows: tickets ").Append(l.TicketsThisMonth).Append(" + lodge ").Append(l.LodgeIncomeMonth)
              .Append(" + lessons ").Append(l.LessonIncomeMonth).Append(" + passes ").Append(l.PassIncomeMonth)
              .Append(" (pre-season ").Append(l.PassIncomePreMonth).Append(") − lifts ").Append(l.LiftChargedMonth)
              .Append(" − runs ").Append(l.RunCostMonth).Append(" − ski bus ").Append(l.BusChargedMonth).Append(" − buildings ").Append(l.BuildingsSoFar).Append(" − wages ")
              .Append(l.WagesSoFar).Append(" (month share ").Append(F(l.MonthShare, "0.###")).Append(") = ").Append(l.NetMonth)
              .Append(l.NetEstimated ? " ≈" : "")
              .Append("; bus depots ").Append(l.Depots).Append(", guests by bus this month ").Append(l.BusGuestsMonth).Append(", bill/month ").Append(l.BusBillMonth)
              .Append("; summit lodges not lift-served ").Append(summitNotServed).Append('\n');
        }

        /// <summary>One dump line per sign: its own AttractivenessProvider now (normally absent) and its efficiency with every factor
        /// below 100 %, worst first. Efficiency = round(100 x SkiResortScore.SignEfficiency(factors)), the one re-implementation of
        /// BuildingUtils.cs:121-133 (the Span overload of BuildingUtils.GetEfficiency does not compile on net48, CS7069). Event time only.
        /// Log only.</summary>
        private void AppendSignDetail(StringBuilder sb, Entity sign)
        {
            sb.Append("      sign ").Append(SkiLog.Ent(sign)).Append(": own provider ");
            bool exists = EntityManager.Exists(sign);
            if (exists && EntityManager.TryGetComponent(sign, out AttractivenessProvider provider))
                sb.Append(provider.m_Attractiveness).Append(" now");
            else
                sb.Append("none");
            // the road edge the SignNoRoad row reads (Building.m_RoadEdge), with its prefab name
            Entity road = exists && EntityManager.TryGetComponent(sign, out Building building) ? building.m_RoadEdge : Entity.Null;
            sb.Append(", road edge ");
            if (road == Entity.Null)
                sb.Append("none");
            else
                sb.Append(SkiLog.Ent(road)).Append(" '").Append(PrefabNameOf(road)).Append('\'');
            if (!exists || !EntityManager.HasBuffer<Efficiency>(sign))
            {
                sb.Append(", efficiency n/a (no Efficiency buffer)\n");
                return;
            }
            DynamicBuffer<Efficiency> buffer = EntityManager.GetBuffer<Efficiency>(sign, isReadOnly: true);
            if (m_EfficiencyValues.Length < buffer.Length)
                m_EfficiencyValues = new float[Math.Max(buffer.Length, m_EfficiencyValues.Length * 2)];
            m_EfficiencyScratch.Clear();
            for (int i = 0; i < buffer.Length; i++)
            {
                m_EfficiencyValues[i] = buffer[i].m_Efficiency;
                m_EfficiencyScratch.Add(buffer[i]);
            }
            float efficiency = SkiResortScore.SignEfficiency(m_EfficiencyValues, buffer.Length);
            // The attractiveness system's percent expression (ReadSign), so "now" and the area line compare.
            sb.Append(", efficiency now ").Append((int)Math.Round(100.0 * efficiency)).Append(" %");
            m_EfficiencyScratch.Sort();   // Efficiency.CompareTo: highest value first (Efficiency.cs:36-43)
            bool any = false;
            for (int i = m_EfficiencyScratch.Count - 1; i >= 0; i--)   // so backwards = worst first
            {
                Efficiency e = m_EfficiencyScratch[i];
                if (!(e.m_Efficiency < 1f))
                    continue;   // shortfalls only, the hub's rule (CopyEfficiencyFactors keeps m_Efficiency < 1)
                // ONE rounding for every factor of the DUMP: HubRules.FactorEffectPct, the game's panel number (EfficiencySection.cs:99-127), as
                // the problems line's Factor rows carry it.
                sb.Append(any ? ", " : " — factors now (game panel effect), worst first: ").Append(FactorName(e.m_Factor))
                  .Append(' ').Append(HubRules.FactorEffectPct(e.m_Efficiency)).Append(" %");
                any = true;
            }
            if (!any)
                sb.Append(" — no factor below 100 %");
            sb.Append('\n');
        }

        /// <summary>DUMP only: the prefab name of <paramref name="e"/> (PrefabSystem.GetPrefabName), "?" when unknown.</summary>
        private string PrefabNameOf(Entity e)
        {
            if (!EntityManager.Exists(e) || !EntityManager.TryGetComponent(e, out PrefabRef prefabRef))
                return "?";
            return m_PrefabSystem.GetPrefabName(prefabRef.m_Prefab);
        }

        /// <summary>(DUMP only) the sign's live notifications by prefab name (NotificationsSection.GetNotifications,
        /// Game.UI.InGame/NotificationsSection.cs:352-365, names by PrefabSystem.GetPrefabName). The hub sends no notification key. This
        /// line settles which names the game raises on our sign.</summary>
        private void AppendSignNotifications(StringBuilder sb, Entity sign)
        {
            sb.Append("      sign ").Append(SkiLog.Ent(sign)).Append(" notifications: ");
            if (!EntityManager.Exists(sign))
            {
                sb.Append("none (sign gone)\n");
                return;
            }
            var list = new NativeList<Game.UI.InGame.Notification>(8, Allocator.Temp);
            try
            {
                Game.UI.InGame.NotificationsSection.GetNotifications(EntityManager, sign, list);
                if (list.Length == 0)
                    sb.Append("none");
                for (int i = 0; i < list.Length; i++)
                    sb.Append(i > 0 ? ", " : "").Append(m_PrefabSystem.GetPrefabName(list[i].entity));
            }
            finally
            {
                list.Dispose();
            }
            sb.Append('\n');
        }

        /// <summary>`problems: Code(k=v, ...), ... | none; factors Name pct %, ... | none` from the published rows of the area (detail keys
        /// only when not default).</summary>
        private void AppendProblems(StringBuilder sb, Entity sign)
        {
            sb.Append("      problems: ");
            bool any = false;
            for (int i = 0; i < m_Problems.Count; i++)
            {
                ProblemStats p = m_Problems[i];
                if (p.Sign != sign || p.Code == (int)HubProblemCode.Factor)
                    continue;
                sb.Append(any ? ", " : "").Append(((HubProblemCode)p.Code).ToString()).Append('(');
                bool first = true;
                if (!string.IsNullOrEmpty(p.Name))
                    Key(sb, ref first, "lift='" + p.Name + "'");
                if (p.Code == (int)HubProblemCode.LodgeNoRoad)
                    Key(sb, ref first, "lodge=" + SkiLog.Ent(p.Subject)); // the row's subject
                if (p.Count != -1)
                    Key(sb, ref first, "count=" + p.Count.ToString(CultureInfo.InvariantCulture));
                if (p.Pct != -1)
                    Key(sb, ref first, "pct=" + p.Pct.ToString(CultureInfo.InvariantCulture));
                if (!string.IsNullOrEmpty(p.Factor))
                    Key(sb, ref first, "factor=" + p.Factor);
                if (p.More != 0)
                    Key(sb, ref first, "more=" + p.More.ToString(CultureInfo.InvariantCulture));
                if (p.Detail != 0)
                    Key(sb, ref first, "detail=" + p.Detail.ToString(CultureInfo.InvariantCulture));
                if (p.IfFixed != -1)
                    Key(sb, ref first, "ifFixed=" + p.IfFixed.ToString(CultureInfo.InvariantCulture));
                if (!string.IsNullOrEmpty(p.BuildItem))
                    Key(sb, ref first, "build=" + p.BuildItem);
                sb.Append(')');
                any = true;
            }
            if (!any)
                sb.Append("none");
            sb.Append("; factors at the last score recompute (game panel effect) ");
            any = false;
            for (int i = 0; i < m_Problems.Count; i++)
            {
                ProblemStats p = m_Problems[i];
                if (p.Sign != sign || p.Code != (int)HubProblemCode.Factor)
                    continue;
                sb.Append(any ? ", " : "").Append(p.Factor).Append(' ').Append(p.Pct).Append(" %");
                any = true;
            }
            if (!any)
                sb.Append("none");
            sb.Append('\n');
        }

        private static void Key(StringBuilder sb, ref bool first, string text)
        {
            if (!first)
                sb.Append(", ");
            sb.Append(text);
            first = false;
        }

        private void HandleException(Exception e, string where)
        {
            m_Disabled = true;
            m_Error.Fail(nameof(SkiResortStatsSystem), $" in {where} — the hub's resort statistics stop updating until the next game load " +
                                                       "(the hub keeps the last rows)", e);
        }
    }

    /// <summary>The hub's city-wide attractiveness total in Burst, in a class of its own (not the system): when a game patch resizes
    /// AttractivenessProvider (GameLayoutGuardSystem.BurstOk is false), the Stats rebuild walks the providers on the main thread instead
    /// (WalkProviders), so the hub keeps its share numbers.</summary>
    internal static class StatsProviderSumBurst
    {
        /// <summary>S_all = Σ a²/10⁴ over TourismSystem's provider set, and the value of each of our signs and lodges (OursIndex -> slot in
        /// OursValue; int.MinValue stays for one without a provider). Scheduled single-threaded (Schedule, never ScheduleParallel) with strict
        /// float math: the chunks are summed in the query's order, the order of the managed walk, so the double is the walk's to the last bit.</summary>
        [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.Standard)]
        internal struct SumJob : IJobChunk
        {
            [ReadOnly] public EntityTypeHandle Entities;
            [ReadOnly] public ComponentTypeHandle<AttractivenessProvider> Providers;
            [ReadOnly] public NativeParallelHashMap<Entity, int> OursIndex;
            public NativeList<int> OursValue;
            public NativeArray<double> Sum;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Entity> entities = chunk.GetNativeArray(Entities);
                NativeArray<AttractivenessProvider> providers = chunk.GetNativeArray(ref Providers);
                double sum = Sum[0];
                for (int i = 0; i < providers.Length; i++)
                {
                    int a = providers[i].m_Attractiveness;
                    sum += SkiResortTourism.Term(a);
                    if (OursIndex.TryGetValue(entities[i], out int slot))
                        OursValue[slot] = a;
                }
                Sum[0] = sum;
            }
        }
    }
}
