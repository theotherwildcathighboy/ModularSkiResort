// The hub's PURE rules. This file holds:
//   * the literal-valued enums of the hub contract. Gate R17 of mod/SkiResortUI/tools/check-bundle.js
//     compares each name and value with bindings.ts. So every value is written out, and HubProblemCode is APPEND ONLY.
//   * the small rules behind the ResortLive / RunLive / LiftRow fields.
//   * the area-weighted snow sums.
//   * rule 7's guard (FollowCheck).
//   * the problems band (HubProblems.Build).
// Callers: SkiResortStatsSystem and SkiResortHubUISystem. The UI never calls these rules. It receives numbers and enum values and never
// recomputes the score.
// Pure file: it uses System / System.Collections.Generic only, plus SkiResortScore, ShuttleProfile, SkiResortLedger and SkiCatalog consts.
// All are linked into tests/ResortBatch. It uses no Entities, Game or Unity.Mathematics. net48 traps: do not use Math.Clamp, MathF,
// double.IsFinite or Span<T> (private Clamp and IsFinite below). The code allocates nothing once the caller's lists have grown.
// Engine notes: EngineNotes/HubRules.md

using System;
using System.Collections.Generic;

namespace SkiResortMod.Systems
{
    /// <summary>bindings.ts RESORT_STATUS (gate R17: literal values).</summary>
    public enum ResortStatus : byte { NoRuns = 0, Closed = 1, Partly = 2, Open = 3 }

    /// <summary>bindings.ts OPEN_STATE (gate R17).</summary>
    /// <summary>bindings.ts RUN_GUN_WHY (gate R17), RunLive.gunWhy. On a snowmaking or night run, it tells whether its snow guns make snow
    /// now and why not. None = not a gun run, not bound, or snow gating off. Held (cat tracks only): the guns are off, too warm,
    /// and the protection spell holds the made snow (TrackGunWhyOf). NoPump: every pump works for trails before it. APPEND ONLY.</summary>
    public enum RunGunWhy : byte { None = 0, Making = 1, DepthReached = 2, TooWarm = 3, OutOfSeason = 4, Waiting = 5, Held = 6,
        NoPump = 7, NoPumpHouse = 8, PumpHouseOff = 9 }

    /// <summary>bindings.ts RUN_GROOM_WHY (gate R17), RunLive.groomWhy: why a groomed trail is not groomed, or only in part. None = it is
    /// groomed on its nights, or it asks for no groomer. APPEND ONLY.</summary>
    public enum RunGroomWhy : byte { None = 0, NoShed = 1, ShedOff = 2, NoGroomer = 3, Partly = 4 }

    /// <summary>What the pump houses of its ski area do for a trail with snow guns (SkiOperationsSystem.PumpSupplyOf).</summary>
    internal enum PumpSupply : byte { Enough, Short, NoHouse, HouseOff, Opening }

    public enum RunOpenState : sbyte { None = -1, Closed = 0, Partly = 1, Open = 2 }

    /// <summary>bindings.ts SEASON_HINT (gate R17).</summary>
    public enum SeasonHint : byte { None = 0, SnowSeason = 1, SnowGunsOnly = 2, Thawing = 3, WaitingForSnow = 4, TooWarm = 5, GatingOff = 6, ClosedForSummer = 7 }

    /// <summary>bindings.ts NEXT_STEP (gate R17).</summary>
    public enum NextStepKind : byte { Done = 0, Lodge = 1, Lift = 2, Run = 3 }

    /// <summary>bindings.ts LIFT_STATUS (gate R17).</summary>
    public enum HubLiftStatus : byte { Running = 0, NoPower = 1, ChairsStopped = 2, SectionMissing = 3, Unfinished = 4,
        // A complete, powered lift held still because its ski area has no open run (LiftClosedRule.ClosedForLift). A tram is never held.
        Closed = 5,
        // A complete lift whose base or top station is a ruin. It has no power either, but only a rebuild brings it back.
        Destroyed = 6 }

    /// <summary>bindings.ts LIFT_CLOSED_WHY (gate R17), LiftRiderCount.closedWhy: why a lift takes no new riders. None = it
    /// takes riders. Player = the Close lift check box. NoTrail = every trail at its top is closed (no top transfer). Destroyed = a station is a
    /// ruin. Debris = a slide's debris close. Opening = only a timed morning avalanche control keeps its trails shut: the line waits.
    /// Dark = its top has only unlit trails and the sun is down, while the area's lit trails still run. APPEND ONLY.</summary>
    public enum LiftClosedWhy : byte { None = 0, Player = 1, NoTrail = 2, Destroyed = 3, Debris = 4, Opening = 5, Storm = 6, Night = 7, Dark = 8 }

    /// <summary>bindings.ts PROBLEM (gate R17). APPEND ONLY, never renumber.</summary>
    public enum HubProblemCode : byte
    {
        Unlinked = 0, NoLodge = 1, LodgesAllOff = 2, LodgesSomeOff = 3, Efficiency = 4, LiftNoPower = 5,
        LiftSectionMissing = 6, LiftUnfinished = 7, NoLift = 8, NoRuns = 9, StationsOnly = 10,
        LiftChairsStopped = 11, RunsUnserved = 12, RunsUnrateable = 13, RunsRating = 14, FreeLodges = 15, Factor = 16,
        RunsFlat = 17,
        SignNoRoad = 18, LodgeNoRoad = 19,
        SkiDaysCannotReach = 20 /* Detail = the dominant cause, SkiDayRules.ReachCause */, NoParkingNearLodge = 21, LodgeNotSlopeside = 22,
        MixedLiftTypes = 23, SummitLodgeNotLiftServed = 24, SchoolNoGreenRun = 25,
        SchoolsNotLinked = 26,  // top-level ski schools on no sign, Not linked entry only
        SkiDaysNoGuestsNear = 27,  // an open hill with almost no homes or hotels within a ski day's drive. Detail = the nearest, tenths of a km
        DepotNoHillLodge = 28,  // no row uses it: the number stays taken
        DepotNoRoad = 29,  // a bus depot has no road, so no bus leaves it. Count
        LiftBend = 30,  // a complete or open lift's sharpest tower bend in plan is over LiftAlignMath.BendWarnDeg. Count = the tower's number, Detail = tenths of a degree
        LiftTrainLimit = 31,  // a complete or open lift has a tower whose rope goes past what its sheave train follows (a half past its pitch limit or the 40 deg break). Count = the tower's number
        LiftLowSpan = 32,  // a complete or open lift has a span whose carriers pass under the floor (LiftClearanceSystem). Count / More = the tower numbers at its ends (0 = a station), Detail = the carriers' height above the ground in tenths (rounded down, 0 at or below it), Pct = 1 cabins / 0 chairs
        //: trails the hazard system closed, counted per area. HazardClosed: Danger closures, Count = their number.
        // HazardDebris: trails a slide buried (the debris closure), Count = their number.
        HazardClosed = 33, HazardDebris = 34,
        // A running lift (state 0, powered) that no skier can reach. Detail = the LiftFeed (NoWayIn: no trail or lift leads to its
        // base, severity 2; OnlyFromUnfed: reached only from lifts without riders, severity 1: the first lift is the cause).
        LiftNoRiders = 35,
        // A running lift whose line held long (LiftRiderRules.LongLineStep). Detail = the people in line (LiftRiderRules.LineOver).
        LiftLongLine = 36,
        // Trail ends that stop short of another trail and that skiers do not pass (TrailJoinRules, SkiLinkRules). One row per area: Count = its
        // loose ends, Subject = the first trail, SubjectTop = the trail beside it, Detail 0 = its top, 1 = its bottom.
        TrailLooseEnd = 37,
        // Many guests of the last day ran out of time on the way, by any way to travel, or the way was too long for nearly all
        // (SkiDayRules.ManyTooLate, MostTooLong). It stands for the car row with the same cause.
        SkiDaysOutOfTime = 38,
        // Reserved: the row for a bus depot without a bus line. Nothing makes it any more.
        DepotNoLine = 39,
        // Guests do not ski after an error of the mod. Detail = SkiingOff (1 all, a new try comes; 2 all, until the next load; 3 / 4 the same for
        // the way down only: they ride and the top sends them home). One row per area, first of its severity 3.
        SkiingOff = 40,
        // A lift that takes no guests until the next load after an error of its own (SkiRiderSystem.IsLiftOut). It stands for the lift's other rider rows.
        LiftOut = 41,
        // A complete lift whose base or top station is a ruin (HubLiftStatus.Destroyed). It stands for the lift's LiftNoPower row.
        LiftRuin = 42,
        // A Ski Bus Stop from which no bus drives (BusWhyNot LodgeNoRoad, NoWay, TooLong). Count, the first stop as the subject. A stop without a
        // road of its own is DepotNoRoad.
        BusLodgeNoRoad = 43,
        BusNoWay = 44,
        BusTooLong = 45,
        // A Ski Bus Stop that a traffic jam holds up (SkiBusCardRules.HeldUp). Count, the subject = the first stop. Detail 0: no bus runs there today.
        // Else all its buses are stuck, and this is their number. One row per area.
        BusTraffic = 46,
    }

    /// <summary>bindings.ts SKI_DAY_STATE (gate R17): ResortLive.skiDaysState, the Guests view's state line. The hub's display state.
    /// SkiDaySystem keeps its own.</summary>
    public enum HubSkiDayState : byte { Unknown = 0, Off = 1, SignOff = 2, NoRun = 3, NoLodge = 4, Night = 5, Room = 6, Full = 7, CutOff = 8 }

    /// <summary>Rule 7's verdict (C# only, not in the contract).</summary>
    public enum FollowVerdict : byte { Follow = 0, HubClosed = 1, RuleSwitched = 2, UserJustSelected = 3, TooSoon = 4 }

    /// <summary>One lift row of the shown area for LiftNoPair (State = the stats LIFT_STATE). Type = the row's SkiCatalog.Lifts index. The
    /// hub calls LiftNoPair once per lift type with that type's rows.</summary>
    public struct HubLiftHintRow { public int State; public bool HasBase, HasTop; public byte Type; }

    /// <summary>One efficiency factor below 100 % (worst first): the EfficiencyFactor enum NAME and the
    /// game's effect number (FactorEffectPct).</summary>
    public struct HubProblemFactor { public string Name; public int EffectPct; }

    /// <summary>One factor row of the Welcome Sign's own efficiency (HubRules.SignFactorRows): the EfficiencyFactor number,
    /// its change in percent and the running result in percent, as the sign's vanilla info panel lists them.</summary>
    public struct HubSignFactor { public byte Factor; public int DeltaPct; public int ResultPct; }

    /// <summary>The Welcome Sign alone, as its vanilla info panel shows it (WELCOME-SIGN-STATS-AUDIT.md 3.3).
    /// EfficiencyPct = round(100 × BuildingUtils.GetEfficiency(the sign's buffer)), −1 without a buffer. Jobs / Filled = the Employees
    /// section's max and count (EmploymentData.GetWorkplacesData(...).total, the Employee buffer), 0 / 0 while the sign hosts no jobs.
    /// EduJobs* / EduFilled* = the same split by education level (0 uneducated .. 4 highly educated). UpkeepMonth / WagesMonth = the sign's
    /// own BuildingCostSplit (per month at the service budget), −1 unknown. Factors = SignFactorRows (null = none).</summary>
    public struct HubSignPanel
    {
        public int EfficiencyPct, Jobs, Filled, UpkeepMonth, WagesMonth;
        public int EduJobs0, EduJobs1, EduJobs2, EduJobs3, EduJobs4;
        public int EduFilled0, EduFilled1, EduFilled2, EduFilled3, EduFilled4;
        public HubSignFactor[] Factors;

        public static HubSignPanel Unknown => new HubSignPanel { EfficiencyPct = -1, UpkeepMonth = -1, WagesMonth = -1 };
    }

    /// <summary>One lift row of the area in `lifts` order (State = the stats LIFT_STATE). CustomName = the row's name is a station's custom
    /// name (LiftStats.CustomName), not "Lift N". Type = the row's SkiCatalog.Lifts index (its build items). 0 = fixed-grip, the struct
    /// default, so every pre-Phase-B constructor keeps today's items. Mixed = its component spans two lift types. BendTenths =
    /// LiftCensus.BendWarnTenths of the row's sharpest tower bend (0 = none over the warning angle, as the census decides). BendTower = that
    /// tower's number. TrainTower = the number of the tower whose rope goes furthest past what its sheave train follows
    /// (LiftCensus.Row.TrainTower). 0 = every train follows its rope. LowSpan = a span's carriers pass under the floor
    /// (LiftCensus.Row.LowSpan). LowFrom / LowTo = its tower numbers (0 = a station). LowTenths = LiftCensus.LowTenths of their height
    /// above the ground. Carriers = 0 chairs, 1 cabins (gondola, tram), 2 a T-bar's bars. IfPowered = the area's attraction with this
    /// lift's base station powered (one row), or with every no-power lift of the area powered (folded rows), the raw what-if. −1 = none.
    /// Build keeps it only above the attraction (GainOrNone), so the struct default 0 reads "none" too.</summary>
    public struct HubProblemLift
    {
        public int State; public bool Powered, HasBase, HasTop, CustomName; public byte Type; public bool Mixed; public int BendTenths, BendTower, TrainTower;
        public bool LowSpan; public byte Carriers; public int LowFrom, LowTo, LowTenths;
        public int IfPowered;
        public byte PowerCause;   // LiftPowerCause (the LiftNoPower row's Detail)
        public byte Feed;   // LiftFeed at its base station (SkiCarrierSystem.FeedOf), Unknown = 0 (the LiftNoRiders row)
        public bool Out;    // SkiRiderSystem.IsLiftOut (the LiftOut row)
        public bool Ruin;   // its base or top station is destroyed (the LiftRuin row)
        public bool LongLine; public int Line;   // the lift's line held long (LiftRiderRules.LongLineStep) and the people in it (the LiftLongLine row)
    }

    /// <summary>The inputs of HubProblems.Build for ONE area.</summary>
    public struct HubProblemInput
    {
        public bool Unlinked;
        public byte SkiingOff;                    // SkiRiderSystem.OffState (SkiingOff), 0 = guests ski
        public int Lodges, LodgesActive, FreeLodges;
        public int EfficiencyPct;                 // −1 = no result
        public List<HubProblemFactor> Factors;    // < 100 %, worst first. May be null = none
        public List<HubProblemLift> Lifts;        // the area's lift rows, `lifts` order. May be null = none
        public int LiftRows, Runs, RunsUnserved, RunsUnrateable, RunsRating, RunsFlat, BackcountryPct;
        public int AttractionFull;                // −1 = unknown
        public int Attraction;                    // the attraction now (the bar the what-ifs must beat). −1 = unknown
        public int IfOneLodge, IfLodgesOn;        // AttractionWithLodges. −1 = unknown
        // Building.m_RoadEdge is Entity.Null on the sign / on this many of the area's lodges.
        public bool SignNoRoad;
        public int LodgesNoRoad;
        // the area is off-season, and LodgesClosedByResort of its inactive lodges are the resort's own closing (the vanilla Inactive
        // policy carrying OffSeasonRules.CloseMarker). While OffSeason they are no problem: the lodge rows count only the ones the player
        // switched off.
        public bool OffSeason;
        public int LodgesClosedByResort;
        // a load has not observed the area's season yet (a paused game never does): who switched the lodges off is not known, so no row says it
        public bool SeasonAwaited;
        // no trail of the area counts open (the score's SeasonRuns 0), whether it is off-season or waits for snow
        public bool NoOpenRun;
        // Set by the stats system only while ski days are on (not Off) and the area has a view.
        public bool SkiDaysCannotReach;  // car confidence < 0.5 after ≥ 20 car claims
        public int SkiDaysReachCause;    // SkiDayRules.ReachCause of the row (0 none, 1 no route, 2 stuck, 3 never left, 4 out of time)
        public bool SkiDaysOutOfTime;    // SkiDayRules.ManyTooLate or MostTooLong
        public int NoGuestsNearTenthsKm;  // SkiDayRules.NoGuestsNear on an open hill: the nearest home or hotel in tenths of a km. 0 = no row
        public int LodgesNoParking;  // ski-day lodges with 0 car spaces within 600 m
        public int LodgesNotSlopeside;  // active lodges more than 800 m from the area's runs and stations
        public int DepotsNoRoad;  // active bus depots without a road. A depot is never in a lodge count
        public int BusLodgeNoRoad, BusNoWay, BusTooLong;   // open Ski Bus Stops without a bus, by their reason (SkiBusCard.Why)
        public int BusTraffic, BusTrafficStuck;   // open Ski Bus Stops in a traffic jam, and the row's Detail
        // The band showed the Efficiency row on this area's previous build (hysteresis state).
        public bool EfficiencyRowWasOn;
        // Active lodges whose row counts more when summit-served (MuSummit > Mu) and that no complete, powered lift top reaches
        // within 300 m.
        // Next field (SchoolNoGreenRun): the school is active and runs count, but none of them is a counted green run or cat track (its +12
        // and its demand share need one). SchoolRunClosed: such a run exists but none is open (the row's Detail 1).
        public int SummitLodgesNotServed;
        // The attraction with every one of those lodges summit-served (HubRules.AttractionWithLadder), the raw what-if. −1 = none.
        // Build keeps it only above Attraction (GainOrNone).
        public int IfSummitServed;
        public bool SchoolNoGreenRun;
        public bool SchoolRunClosed;
        // the area's trails closed for avalanche danger (HazardReason.Danger) and buried by a slide (HazardReason.Debris). Set only
        // while the "Mountain hazards" switch is on (the reasons read None with it off).
        public int HazardClosedTrails, HazardDebrisTrails;
        // The area's top-level ski schools with no road edge. They join the LodgeNoRoad row's count, never its "every lodge" severity.
        // Next field (FreeSchools): on the Not linked entry, the top-level schools linked to no sign (row SchoolsNotLinked).
        public int SchoolsNoRoad;
        public int FreeSchools;
        // The area's trail ends that stop short of another trail and that skiers do not pass (row TrailLooseEnd), and is the first one a top
        public int LooseEnds;
        public bool LooseFirstTop;
    }

    /// <summary>One problems row (band or Factor) before the stats system adds the area's entities.</summary>
    public struct HubProblem
    {
        public HubProblemCode Code; public byte Severity; public int LiftIndex;   // −1 when not a lift code
        public int Count, Pct, More, Detail, IfFixed;                             // defaults −1, −1, 0, 0, −1
        public string Factor, BuildItem;                                          // "" when none
    }

    /// <summary>Area-weighted snow sums. Add ignores a run whose area is not &gt; 0 and finite.
    /// the area's numbers come from the MEASURED runs once any run is measured. A trail drawn a moment ago has no snow pass yet
    /// (RunSnowSource.Estimated: while the game is paused it stays so), and it turned the whole header to "Open ≈", "11 / 12 ≈" and
    /// "≈ 130 in". It joins the sums at its first measurement; its own row still says estimated. Only when no run is measured yet (a load,
    /// before the first pass) do the estimates count, and then the area reads estimated (Estimated).</summary>
    public struct HubSnowSums
    {
        public double Area, ShareArea, DepthArea, DepthWeighted;
        public int Runs;            // runs with a finite share, measured or estimated
        public bool AnyEstimated;   // any run added was estimated
        // The measured runs' own sums (estimated == false)
        public double MeasuredArea, MeasuredShareArea, MeasuredDepthArea, MeasuredDepthWeighted;
        public int MeasuredRuns;    // measured runs with a finite share

        public void Add(double areaM2, double share, double meanDepthM, bool estimated)
        {
            if (estimated)
                AnyEstimated = true;
            if (!(areaM2 > 0.0) || !HubRules.IsFiniteD(areaM2))
                return;
            if (HubRules.IsFiniteD(share))
            {
                double s = areaM2 * HubRules.ClampD(share, 0.0, 1.0);
                Runs++;
                Area += areaM2;
                ShareArea += s;
                if (!estimated)
                {
                    MeasuredRuns++;
                    MeasuredArea += areaM2;
                    MeasuredShareArea += s;
                }
            }
            if (HubRules.IsFiniteD(meanDepthM) && meanDepthM >= 0.0)
            {
                DepthArea += areaM2;
                DepthWeighted += areaM2 * meanDepthM;
                if (!estimated)
                {
                    MeasuredDepthArea += areaM2;
                    MeasuredDepthWeighted += areaM2 * meanDepthM;
                }
            }
        }

        /// <summary>100 × ShareArea / Area over the measured runs when any has a share, else over all. −1 when Runs == 0 or Area ≤ 0.</summary>
        public float SnowPct()
        {
            if (MeasuredRuns > 0 && MeasuredArea > 0.0)
                return (float)(100.0 * MeasuredShareArea / MeasuredArea);
            if (Runs == 0 || !(Area > 0.0))
                return -1f;
            return (float)(100.0 * ShareArea / Area);
        }

        /// <summary>100 × DepthWeighted / DepthArea (cm) over the measured runs when any has a depth, else over all. −1 when DepthArea ≤ 0.</summary>
        public float DepthCm()
        {
            if (MeasuredDepthArea > 0.0)
                return (float)(100.0 * MeasuredDepthWeighted / MeasuredDepthArea);
            if (!(DepthArea > 0.0))
                return -1f;
            return (float)(100.0 * DepthWeighted / DepthArea);
        }

        /// <summary>The area's snow reads estimated ("≈"): some run is estimated and no run is measured (SnowPct and DepthCm then come
        /// from the estimates).</summary>
        public bool Estimated => AnyEstimated && MeasuredRuns == 0 && !(MeasuredDepthArea > 0.0);
    }

    /// <summary>The eight terms of one month's Net (EngineNotes/HubRules.md, ONE NET), whole ₵, each −1 when unknown. Booked: the six
    /// income / lift / run terms. Rate snapshots: BuildingsCost and WagesCost.</summary>
    public struct HubMonthMoney
    {
        public int TicketIncome, LodgeIncome, LessonIncome, PassIncome;
        public int LiftCost, RunCost, BuildingsCost, WagesCost;
        public int BusCost;   // the bus depots' coach bill. A closed month's element holds it inside LiftCost (0 here)

        /// <summary>Every term unknown (−1).</summary>
        public static HubMonthMoney Unknown => new HubMonthMoney
        {
            TicketIncome = -1, LodgeIncome = -1, LessonIncome = -1, PassIncome = -1,
            LiftCost = -1, RunCost = -1, BuildingsCost = -1, WagesCost = -1, BusCost = -1,
        };

        /// <summary>Σ max(0, income term).</summary>
        public long Income => (long)Math.Max(0, TicketIncome) + Math.Max(0, LodgeIncome) + Math.Max(0, LessonIncome) + Math.Max(0, PassIncome);

        /// <summary>Σ max(0, cost term).</summary>
        public long Costs => (long)Math.Max(0, LiftCost) + Math.Max(0, RunCost) + Math.Max(0, BuildingsCost) + Math.Max(0, WagesCost) + Math.Max(0, BusCost);
    }

    /// <summary>The hub's pure rules. Rules: EngineNotes/HubRules.md, RULES.</summary>
    public static class HubRules
    {
        /// <summary>The plan
        /// sheet's block shows on the hub's shown area only when it is the sheet's area (SkiResortIndex.TryResolveMost of its base spots;
        /// Null = Not linked, as the shown area). The open planner shows it always (its own region), and so does a running build queue
        /// (Stop stays in reach). The hub writes a hidden sheet as the empty sheet (no new binding field).</summary>
        public static bool PlanSheetShown(bool plannerActive, bool queueRunning, EntityRef sheetArea, EntityRef shownArea) =>
            plannerActive || queueRunning || sheetArea == shownArea;

        /// <summary>The lift row's "Trails it serves": the run tops in reach (power and the hour ignored), 0 only in the closed summer. A winter
        /// area closed for the night or held for no open trail still serves its trails.</summary>
        public static int LiftRunsServedShown(bool summerClosed, int inReach) => summerClosed ? 0 : inReach < 0 ? 0 : inReach;

        /// <summary>The reason word of a lift that takes no riders. The order: a ruin, a slide's debris close, the player's Close (its own check
        /// box says it), a timed morning control (the line waits), every trail at the top closed, then outside the lift hours
        /// (<paramref name="night"/>: Night, display only; boarding never reads it), then a top with only unlit trails after sunset or before
        /// sunrise (<paramref name="dark"/>). None while it takes riders.</summary>
        public static LiftClosedWhy LiftClosedWhyOf(bool player, bool topBlocked, bool topWaits, bool destroyed, bool debris, bool storm = false,
                                                    bool night = false, bool dark = false)
        {
            if (destroyed)
                return LiftClosedWhy.Destroyed;
            if (debris)
                return LiftClosedWhy.Debris;
            if (storm)
                return LiftClosedWhy.Storm;   // a storm hold (a timed wait for the line, boarding stops; SkiRiderSystem.ClosedWhyOf passes it)
            if (player)
                return LiftClosedWhy.Player;
            if (topBlocked)
                return topWaits ? LiftClosedWhy.Opening : LiftClosedWhy.NoTrail;
            return night ? LiftClosedWhy.Night : dark ? LiftClosedWhy.Dark : LiftClosedWhy.None;   // Outside the lift hours (SkiLiftChargeSystem.IsOutOfHours)
        }

        /// <summary>Simulation frames after a load before the hub's live numbers are facts. The ski-day, snow and lodge systems run in the
        /// simulation, so a city loaded paused has not read them yet. They are all correct within 1 s of unpausing.</summary>
        public const uint LoadSettleFrames = 64;

        public static bool FactsKnownAfterLoad(uint framesSinceLoad) => framesSinceLoad >= LoadSettleFrames;

        /// <summary>A building name that reads as an asset id (no space: "ValmerinChalet01GrandV2", or the id "Assets.NAME[X]" a
        /// building without a localized name leaves) as words: the id wrapper is cut, then a space goes between a lower-case letter and a
        /// capital or a digit, and between a digit and a capital ("Valmerin Chalet 01 Grand V2"). A name with a space (a localized or a typed name) comes back as it is.</summary>
        public static string ReadableBuildingName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.IndexOf(' ') >= 0)
                return name ?? "";
            int open = name.LastIndexOf('['), close = name.LastIndexOf(']');
            if (open >= 0 && close > open + 1)
                name = name.Substring(open + 1, close - open - 1);
            var sb = new System.Text.StringBuilder(name.Length + 4);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (i > 0 && ((char.IsLower(name[i - 1]) && (char.IsUpper(c) || char.IsDigit(c))) || (char.IsDigit(name[i - 1]) && char.IsUpper(c))))
                    sb.Append(' ');
                sb.Append(c == '_' ? ' ' : c);
            }
            return sb.ToString();
        }

        // An alias of SkiCatalog.FixedGrip.SpeedMps, as ChairPinSystem's is: one source (tests/ResortBatch CatalogGuardTests CG-1, CG-2).
        public const float ChairSpeedMps = SkiCatalog.FixedGrip.SpeedMps;
        public const float MinCountedFraction = 0.25f;  // never project tickets from less than a quarter month
        public const int EfficiencyProblemPct = 90;     // the band shows efficiency at or below this
        public const int EfficiencyClearPct = 95;  // a shown Efficiency row stays until this (98 flapped)
        public const int FactorRowMinLossPct = 5;  // a Factor row only from a 5-point loss
        public const int MaxBandRows = 8;

        /// <summary>The codes the hub folds into one band line when two or more rows share them. SortAndCut counts such a group as one of
        /// the MaxBandRows slots. Mirror of hubRules.ts FOLDED_PROBLEM_CODES (tools/test-hub-rules.js compares the two).</summary>
        public static readonly HubProblemCode[] FoldedCodes =
            { HubProblemCode.LiftUnfinished, HubProblemCode.LiftNoPower, HubProblemCode.LiftSectionMissing };

        public static bool IsFolded(HubProblemCode code) => System.Array.IndexOf(FoldedCodes, code) >= 0;
        public const int TicksPerDay = 262144;          // TimeSystem.kTicksPerDay (TimeSystem.cs:18)
        public const float FollowMinIntervalS = 2f;  // at most one follow per 2 s of real time
        public const float FollowQuietAfterUserS = 2f;  // no follow within 2 s of the player's own switch

        /// <summary>The area's status word. Open while at least one trail is fully open: the area takes skiers, and the Trails tile
        /// says how many.
        /// Partly ("Patchy") only while no trail is fully open but some are partly open. Closed when none is open.</summary>
        public static ResortStatus Status(int runs, int runsOpen, int runsPartly)
        {
            if (runs <= 0)
                return ResortStatus.NoRuns;
            if (runsOpen > 0)
                return ResortStatus.Open;
            if (runsOpen + runsPartly <= 0)
                return ResortStatus.Closed;
            return ResortStatus.Partly;
        }

        /// <summary>Status in the summer mode (SkiResortScore.ScoreFlags.SummerMode: no counted run, only a cat track or a tram may be open):
        /// Closed, so an open cat track does not read "Open" beside "Only trams are open in summer".</summary>
        public static ResortStatus Status(int runs, int runsOpen, int runsPartly, bool summer) =>
            summer && runs > 0 ? ResortStatus.Closed : Status(runs, runsOpen, runsPartly);

        /// <summary>The hub's open factor of a member run from the snow read it just made (RunSnow.Multiplier, 1 with gating off). It is
        /// clamped as SkiResortScore clamps its open factor (NaN and below 0 to 0, above 1 to 1). The hub used the score's cached
        /// part.OpenFactor, a value from the last attractiveness pass. So a run's state trailed its share by one pass.
        /// The score keeps its own value for ValueNow.</summary>
        public static double LiveOpenFactor(float multiplier)
        {
            if (!(multiplier > 0f))
                return 0.0;
            return multiplier >= 1f ? 1.0 : multiplier;
        }

        public static RunOpenState OpenStateOf(double openFactor, bool member)
        {
            if (!member)
                return RunOpenState.None;
            if (!(openFactor > 0.0))
                return RunOpenState.Closed;
            return openFactor >= 1.0 ? RunOpenState.Open : RunOpenState.Partly;
        }

        /// <summary>The gun word reads the live gun gates. gunsLiveKnown = the injection has measured a mask this load and is active, or it
        /// is not active at all and injects nothing (the caller passes anyGunOn false then). anyGunOn = a bound snowmaking or night run had
        /// gun-gated texels at the last mask pass. Without the gates (from the load to the first mask pass) it uses the mean-based test
        /// instead. The 24-hour mean decides natural snow. Never "summer" while the calendar's open season runs
        /// (<paramref name="openSeason"/>): a November before the first snow is too warm, not summer. Out of the player's own months
        /// (<paramref name="ownClosed"/>) an area with no open trail is closed for the season in any weather.</summary>
        public static SeasonHint Season(bool gating, int runs, int runsOpenAny, bool anyGunRun, bool gunsLiveKnown,
                                        bool anyGunOn, bool topTempKnown, float topTempC, float freezingC, float marginC, bool offSeason = false,
                                        bool openSeason = false, bool ownClosed = false)
        {
            if (!gating)
                return SeasonHint.GatingOff;
            if (runs <= 0 || !topTempKnown || float.IsNaN(topTempC))
                return SeasonHint.None;
            bool natural = topTempC <= freezingC;  // the 24-hour mean at the top
            bool gun = anyGunRun && (gunsLiveKnown ? anyGunOn  // the live gun gates
                                                   : topTempC <= freezingC + marginC);   // before the first mask pass
            if (runsOpenAny > 0)
                return natural ? SeasonHint.SnowSeason : gun ? SeasonHint.SnowGunsOnly : SeasonHint.Thawing;
            if (ownClosed)
                return SeasonHint.ClosedForSummer;
            if (natural || gun)
                return SeasonHint.WaitingForSnow;
            return offSeason && !openSeason ? SeasonHint.ClosedForSummer : SeasonHint.TooWarm;
        }

        public static NextStepKind NextStep(int lodges, int liftsComplete, int runs)
        {
            if (lodges <= 0)
                return NextStepKind.Lodge;
            if (liftsComplete <= 0)
                return NextStepKind.Lift;
            if (runs <= 0)
                return NextStepKind.Run;
            return NextStepKind.Done;
        }

        /// <summary>The run tooltip's snow-gun line. <paramref name="gunRun"/> = a bound snowmaking or night run. <paramref name="gating"/>
        /// = the snow gating setting is on. <paramref name="inSeason"/> = SkiSeasonSystem.GunsMayRun. <paramref name="stateKnown"/> /
        /// <paramref name="stateRunning"/> = the run's gun hysteresis state (Unknown = not known, Running vs Stopped).
        /// <paramref name="runningNow"/> = SnowGunPlumeRules.GunsRunning for the last pass (Running and a cold texel). Order: not a gun run, out of
        /// season, no measurement yet, making snow, too warm (Running but no texel cold enough), else stopped at the 3 ft depth (built, or
        /// natural snow that deep).</summary>
        public static RunGunWhy GunWhyOf(bool gunRun, bool gating, bool inSeason, bool stateKnown, bool stateRunning, bool runningNow)
        {
            if (!gunRun || !gating)
                return RunGunWhy.None;
            if (!inSeason)
                return RunGunWhy.OutOfSeason;
            if (!stateKnown)
                return RunGunWhy.Waiting;
            if (runningNow)
                return RunGunWhy.Making;
            return stateRunning ? RunGunWhy.TooWarm : RunGunWhy.DepthReached;
        }

        /// <summary>A trail's snow-gun line from its own snow model (TrailSnowModel); the polygon runs' per-run gun state never covers a trail.
        /// <paramref name="gunRun"/> = bound and the trail has snow guns. <paramref name="naturalKnown"/> = the model has read the natural snow
        /// once this load (else Waiting). <paramref name="makingNow"/> = some segment's guns made snow in the last pass. <paramref name="filled"/> =
        /// it is cold enough and no segment wants more snow (TrailSnowRules.GunsFilled). Order: None, out of season, Waiting, Making, DepthReached (filled),
        /// TooWarm (also rain and a mild day). <paramref name="pumps"/>: without a working pump house that comes
        /// before the weather, because no cold night helps; a trail that waits for a pump says so instead of DepthReached. One whose pump
        /// house the resort is about to open reads Waiting.</summary>
        internal static RunGunWhy TrailGunWhyOf(bool gunRun, bool gating, bool inSeason, bool naturalKnown, bool makingNow, bool filled,
                                                PumpSupply pumps = PumpSupply.Enough)
        {
            if (!gunRun || !gating)
                return RunGunWhy.None;
            if (!inSeason)
                return RunGunWhy.OutOfSeason;
            if (!naturalKnown)
                return RunGunWhy.Waiting;
            if (pumps == PumpSupply.NoHouse)
                return RunGunWhy.NoPumpHouse;
            if (pumps == PumpSupply.HouseOff)
                return RunGunWhy.PumpHouseOff;
            if (pumps == PumpSupply.Opening)
                return RunGunWhy.Waiting;
            if (makingNow)
                return RunGunWhy.Making;
            if (pumps == PumpSupply.Short)
                return RunGunWhy.NoPump;
            return filled ? RunGunWhy.DepthReached : RunGunWhy.TooWarm;
        }

        /// <summary>A trail's guns and the pump houses (working, switched off, closed by the resort until the guns need them) of its ski
        /// area. <paramref name="wants"/> = its guns would have
        /// made snow in the last pass; <paramref name="share"/> = the part of them that had water.</summary>
        internal static PumpSupply PumpSupplyOf(int houses, int housesOff, bool wants, float share, int housesResting = 0)
        {
            if (houses <= 0 && housesResting > 0)
                return wants ? PumpSupply.Opening : PumpSupply.Enough;
            if (houses <= 0)
                return housesOff > 0 ? PumpSupply.HouseOff : PumpSupply.NoHouse;
            return wants && !(share > 0f) ? PumpSupply.Short : PumpSupply.Enough;
        }

        /// <summary>A groomed share counts as the whole trail: 1 but for float rounding.</summary>
        internal static bool GroomedInFull(float share) => share >= 0.995f;

        /// <summary>Why a trail that needs a groomer does not get one in full (sheds of its ski area: working, switched off, closed by the
        /// resort). None while the resort's own closing is the reason: the shed opens again when there is snow to groom.</summary>
        internal static RunGroomWhy GroomWhyOf(int sheds, int shedsOff, float share, int shedsResting = 0)
        {
            if (sheds <= 0 && shedsResting > 0)
                return RunGroomWhy.None;
            if (sheds <= 0)
                return shedsOff > 0 ? RunGroomWhy.ShedOff : RunGroomWhy.NoShed;
            if (!(share > 0f))
                return RunGroomWhy.NoGroomer;
            return GroomedInFull(share) ? RunGroomWhy.None : RunGroomWhy.Partly;
        }

        /// <summary>A cat track's snow-gun line from its made-snow model (SkiSnowInjectionSystem.TryGetCatTrackModel): the guns follow
        /// the air at the track now, not the day mean (the day-mean rule said "too warm" on tracks whose guns were
        /// building, and "making" on tracks whose guns had stopped). <paramref name="gunRun"/> = bound and the gun switch on.
        /// <paramref name="stepped"/> = the model has a value this load (else Waiting, as a run before its first measurement).
        /// <paramref name="gunShare"/> = the share of the vertical the guns covered in the last step. <paramref name="building"/> = they still
        /// build or bill (RunSnowRules.TrackGunsBuilding). <paramref name="held"/> = the protection spell is Active. Order: None, out of
        /// season, Waiting, Making (covering and building), DepthReached (covering, the pack at the gun stop depth), Held (none covered, the
        /// spell holds the made snow), TooWarm.</summary>
        public static RunGunWhy TrackGunWhyOf(bool gunRun, bool gating, bool inSeason, bool stepped, float gunShare, bool building, bool held)
        {
            if (!gunRun || !gating)
                return RunGunWhy.None;
            if (!inSeason)
                return RunGunWhy.OutOfSeason;
            if (!stepped)
                return RunGunWhy.Waiting;
            if (gunShare > 0f)
                return building ? RunGunWhy.Making : RunGunWhy.DepthReached;
            return held ? RunGunWhy.Held : RunGunWhy.TooWarm;
        }

        /// <summary>What decides a push of the build binding. Odd multipliers only. An even factor shifts the early items out of the 32
        /// bits. A factor of x 496 per item once dropped all but the last 7 of 28, so a placed sign left the lodge tiles locked until
        /// another tile was clicked. Multiplying by an odd number loses nothing, so one changed field always changes the result.</summary>
        public static int BuildSignature(int active, byte[] reasons, int[] prices, bool[] sent, bool[] liftFlags)
        {
            unchecked
            {
                int signature = active + 1;
                for (int i = 0; i < reasons.Length; i++)
                {
                    signature = signature * 31 + reasons[i];
                    signature = signature * 31 + prices[i];
                    signature = signature * 31 + (sent[i] ? 1 : 0);
                }
                for (int t = 0; t < liftFlags.Length; t++)
                    signature = signature * 31 + (liftFlags[t] ? 1 : 0);
                return signature;
            }
        }

        /// <summary>A run's coverage-weighted mean snow depth in whole centimeters. -1 when not measured (NaN, an estimate) or not
        /// finite.</summary>
        public static int DepthCm(float meanDepthM)
        {
            if (float.IsNaN(meanDepthM) || float.IsInfinity(meanDepthM) || meanDepthM < 0f)
                return -1;
            return (int)Math.Round(meanDepthM * 100.0, MidpointRounding.AwayFromZero);
        }

        public static HubLiftStatus LiftStatusOf(int statsState, bool powered)
        {
            return LiftStatusOf(statsState, powered, false);
        }

        /// <summary>The closed overload. <paramref name="closed"/> = the lift's held-closed flag (SkiLiftChargeSystem LiftCharge.Closed:
        /// its area has no open run, one game hour of hysteresis, never a tram). A complete lift (state 0 or 1) that is powered and closed
        /// reads Closed whether or not its chairs are on the loop. State 0 with riding &gt; 0 reads Closed too.
        /// No power wins over Closed (the fix the player can make). SectionMissing / Unfinished are not complete. A destroyed station
        /// (<paramref name="ruin"/>) wins over both: it reads unpowered (DestroyedRules.LiftPowerOf), and no power line mends it.</summary>
        public static HubLiftStatus LiftStatusOf(int statsState, bool powered, bool closed, bool ruin = false)
        {
            if ((statsState == 0 || statsState == 1) && ruin)
                return HubLiftStatus.Destroyed;
            if ((statsState == 0 || statsState == 1) && powered && closed)
                return HubLiftStatus.Closed;
            switch (statsState)
            {
                case 0:
                    return powered ? HubLiftStatus.Running : HubLiftStatus.NoPower;
                case 1:
                    return powered ? HubLiftStatus.ChairsStopped : HubLiftStatus.NoPower;
                case 2:
                    return HubLiftStatus.SectionMissing;
                default:
                    return HubLiftStatus.Unfinished;
            }
        }

        /// <summary>Seconds a chair takes from base to top: half the loop at ChairSpeedMps. −1 without a finite loop &gt; 0. Equals
        /// RideTimeS(loopM, ChairSpeedMps).</summary>
        public static float RideTimeS(float loopM)
        {
            return RideTimeS(loopM, ChairSpeedMps);
        }

        /// <summary>Seconds a carrier takes from base to top on a loop of <paramref name="loopM"/> at <paramref name="speedMps"/>
        /// (LiftTypeDef.SpeedMps): half the loop / speed. −1 without a finite loop &gt; 0 or a finite speed &gt; 0.</summary>
        public static float RideTimeS(float loopM, float speedMps)
        {
            if (!IsFiniteF(loopM) || !(loopM > 0f) || !IsFiniteF(speedMps) || !(speedMps > 0f))
                return -1f;
            return loopM / 2f / speedMps;
        }

        /// <summary>false = a tram row's ride time is the trip alone. true = trip + dwell ("L/v + dwell"). An open decision: this constant
        /// is the whole flip (plus HubRulesTests J's ride oracles and the LIFT_RIDE_TIP wording).</summary>
        public const bool ShuttleRideIncludesDwell = false;

        /// <summary>Seconds a tram cabin rides dock to dock on a path of <paramref name="pathM"/> (ShuttleView.PathM) at line speed
        /// <paramref name="speedMps"/> with the trapezoid's <paramref name="accelMps2"/> ramps (ShuttleProfile.TripTimeS: 1 km at 10 m/s,
        /// 0.8 m/s² = 112.5 s). The dwell is added only when ShuttleRideIncludesDwell. −1 unless ShuttleProfile.Valid(path, speed, accel,
        /// dwell).</summary>
        public static float ShuttleRideTimeS(float pathM, float speedMps, float accelMps2, float dwellS)
        {
            if (!ShuttleProfile.Valid(pathM, speedMps, accelMps2, dwellS))
                return -1f;
            double tripS = ShuttleProfile.TripTimeS(pathM, speedMps, accelMps2);
            return (float)(ShuttleRideIncludesDwell ? tripS + dwellS : tripS);
        }

        /// <summary>Riders an hour of a tram with <paramref name="cabins"/>
        /// cabins on its path (ShuttleView.CabinsOnPath) of <paramref name="seats"/> seats (LiftTypeDef.SeatsPerCarrier):
        /// ShuttleProfile.CapacityPerHour = cabins × seats × 3600 / (2 × (trip + dwell)) (2 cabins × 100 at 1 km: 2,087).
        /// −1 when the profile is invalid, cabins ≤ 0 or seats ≤ 0.</summary>
        public static float ShuttleCapacityPerHour(int cabins, int seats, float pathM, float speedMps, float accelMps2, float dwellS)
        {
            double capacity = ShuttleProfile.CapacityPerHour(cabins, seats, pathM, speedMps, accelMps2, dwellS);
            return capacity < 0.0 ? -1f : (float)capacity;
        }

        /// <summary>The capacity the hub shows for a lift row: <paramref name="capacity"/> when the lift carries (LiftServedRule.Carries:
        /// complete, powered at its base station, not closed), else −1 ("–"). The caller passes its Loop or Shuttle capacity (the tram
        /// keeps its own O2 Running test as well). A carrying row gets its argument back bit for bit (HK-1).</summary>
        public static float LiftCapacityShown(float capacity, bool carries)
        {
            return carries ? capacity : -1f;
        }

        /// <summary>The capacity a lift row shows: <paramref name="capacity"/> while the lift takes riders now or is closed only for the
        /// night (outside the lift hours, or in the dark: its tooltip keeps the figure); −1 while the player's Close, a storm hold,
        /// debris, a ruin, a blocked top or a timed opening keeps it shut (it carries nobody, as the Lifts tile counts it). A lift
        /// that carries nothing already has −1 (LiftCapacityShown). HK-r146.</summary>
        public static float LiftCapacityNow(float capacity, LiftClosedWhy closedWhy) =>
            closedWhy == LiftClosedWhy.None || closedWhy == LiftClosedWhy.Night || closedWhy == LiftClosedWhy.Dark ? capacity : -1f;

        /// <summary>What a lift adds to "Capacity, running lifts" (Lifts view, Overview): <paramref name="capacity"/> while it takes riders
        /// now (LiftCarriesNow, the Lifts tile's rule), else −1. With no lift running the total is unknown ("–"): with the night's lifts in
        /// it, a morning with every other top closed read one tram's figure beside "0 / 9".</summary>
        public static float RunningCapacity(float capacity, bool takesRiders) => takesRiders ? capacity : -1f;

        /// <summary>A complete lift row (state 0 Running or 1 chairs stopped) carries riders now: it carries (LiftServedRule.Carries:
        /// powered, not held for no open run), its chairs or cabins run (state 0) and nothing closes its boarding (closedWhy None: no
        /// storm, debris, the player's Close, the night). The Lifts tile counts the others as not running (ResortLive.LiftsClosed): "6 / 6"
        /// stood beside "Lift 6: no power" before. Rows of state 2 to 4 are not complete: false.</summary>
        public static bool LiftCarriesNow(int state, bool carries, LiftClosedWhy closedWhy) =>
            state == 0 && carries && closedWhy == LiftClosedWhy.None;

        /// <summary>The LiftFeed values the LiftNoRiders row reads (SkiLiftSpreadRules.cs LiftFeed; test-hub-rules ties the pair).
        /// HubRules.cs stays free of the spread rules' file for the test hosts that link it.</summary>
        public const byte FeedNoWayIn = 3, FeedOnlyFromUnfed = 4;

        public static int OpenSharePct(double runsValue, double runsValueFull)
        {
            if (!(runsValueFull > 0.0) || !IsFiniteD(runsValueFull))
                return -1;
            double pct = 100.0 * runsValue / runsValueFull;
            if (!IsFiniteD(pct))
                return -1;
            return (int)Math.Round(ClampD(pct, 0.0, 100.0), MidpointRounding.AwayFromZero);
        }

        /// <summary>The game's factor effect (EfficiencySection.cs:99-127): max(−99, round(100f × e) − 100), the multiply in float,
        /// Math.Round(double) half to even (= Unity.Mathematics math.round). −100 when e is not &gt; 0 (NaN too).</summary>
        public static int FactorEffectPct(float efficiency)
        {
            if (!(efficiency > 0f))
                return -100;
            float scaled = (float)(100f * efficiency);   // float, as the game's math.round(100f * e)
            double rounded = Math.Round((double)scaled);
            if (!(rounded <= 1000000.0))
                rounded = 1000000.0;                    // a huge or infinite factor: no int overflow
            return Math.Max(-99, (int)rounded - 100);
        }

        /// <summary>The sign's factor rows exactly as its vanilla info panel lists them
        /// (EfficiencySection.OnProcess, Game.UI.InGame/EfficiencySection.cs:95-130, 1.7.0f1). <paramref name="factors"/> /
        /// <paramref name="efficiencies"/> are the sign's Efficiency buffer (count entries, any order). The rule sorts them as
        /// Efficiency.CompareTo does (efficiency high to low, then the factor number), then:
        /// - efficiency &gt; 0: a running product from 100; per factor the change max(−99, round(100 × e) − 100) and the running result
        ///   max(1, round(product)); a row only when the change is not 0;
        /// - efficiency 0: one row (−100, −100) per factor at 0, which stops after the first factor with a number of 3 or less (the
        ///   game's "the building does not run" causes).
        /// <paramref name="efficiencyPct"/> is round(100 × BuildingUtils.GetEfficiency(buffer)) (the caller reads it with the vanilla call).
        /// Rows go to <paramref name="into"/> (cleared). Returns the count. The sort scratch is the caller's, so the rule allocates nothing
        /// once the lists have grown.</summary>
        public static int SignFactorRows(List<byte> factors, List<float> efficiencies, int efficiencyPct, List<int> order, List<HubSignFactor> into)
        {
            into.Clear();
            order.Clear();
            int count = Math.Min(factors.Count, efficiencies.Count);
            for (int i = 0; i < count; i++)
            {
                // insertion sort on indices with Efficiency.CompareTo (other.m_Efficiency.CompareTo(m_Efficiency), then m_Factor): stable for
                // the small buffers a building has (at most about 30 factors)
                int at = order.Count;
                while (at > 0 && CompareEfficiency(factors[i], efficiencies[i], factors[order[at - 1]], efficiencies[order[at - 1]]) < 0)
                    at--;
                order.Insert(at, i);
            }
            if (count == 0)
                return 0;
            if (efficiencyPct > 0)
            {
                float product = 100f;
                for (int k = 0; k < order.Count; k++)
                {
                    float e = efficiencies[order[k]];
                    float clamped = e > 0f ? e : 0f;   // math.max(0f, e); NaN -> 0 as Unity's max(0, NaN)
                    product *= clamped;
                    int delta = Math.Max(-99, RoundToIntEven(100f * clamped) - 100);
                    int result = Math.Max(1, RoundToIntEven(product));
                    if (delta != 0)
                        into.Add(new HubSignFactor { Factor = factors[order[k]], DeltaPct = delta, ResultPct = result });
                }
                return into.Count;
            }
            for (int k = 0; k < order.Count; k++)
            {
                float e = efficiencies[order[k]];
                if ((e > 0f ? e : 0f) != 0f)
                    continue;
                byte f = factors[order[k]];
                into.Add(new HubSignFactor { Factor = f, DeltaPct = -100, ResultPct = -100 });
                if (f <= 3)
                    break;
            }
            return into.Count;
        }

        /// <summary>Efficiency.CompareTo (Game.Buildings/Efficiency.cs, 1.7.0f1) on (factor, efficiency) pairs: the higher efficiency first
        /// (float.CompareTo, so NaN sorts last), then the lower factor number.</summary>
        public static int CompareEfficiency(byte factorA, float effA, byte factorB, float effB)
        {
            int c = effB.CompareTo(effA);
            return c != 0 ? c : factorA.CompareTo(factorB);
        }

        /// <summary>(int)math.round(x) for a float in the int range: half to even, as Unity.Mathematics. Saturates past ±1e9.</summary>
        private static int RoundToIntEven(float x)
        {
            double r = Math.Round((double)x);
            if (!(r <= 1e9))
                return r > 0 ? 1000000000 : (double.IsNaN(r) ? 0 : -1000000000);
            if (r < -1e9)
                return -1000000000;
            return (int)r;
        }

        /// <summary>The share of the current calendar month the ledger's "this month" covers. Not since load: the elapsed fraction of the
        /// month. Since load: the elapsed fraction of the month, and at most the frames simulated since the load over one month's frames. 0
        /// for a non-finite date.</summary>
        public static float CountedFraction(bool thisMonthSinceLoad, float normalizedDate, uint framesSinceLoad, int daysPerYear)
        {
            if (!IsFiniteF(normalizedDate))
                return 0f;
            double m = normalizedDate * 12.0;
            double frac = m - Math.Floor(m);
            if (!thisMonthSinceLoad)
                return (float)frac;
            double monthFrames = TicksPerDay * (double)Math.Max(1, daysPerYear) / 12.0;
            return (float)Math.Min(frac, framesSinceLoad / monthFrames);
        }

        /// <summary>Last month when it was counted in full (not estimated). Otherwise this month, projected from at least
        /// MinCountedFraction of it (estimated). Otherwise −1 (estimated, unknown).</summary>
        public static int TicketIncomeMonth(bool lastMonthFull, long incomeLast, int paidLast, long incomeThis, int paidThis,
                                            float countedFraction, out int paidMonth, out bool estimated)
        {
            if (lastMonthFull)
            {
                paidMonth = Math.Max(0, paidLast);
                estimated = false;
                return ClampInt(Math.Max(0L, incomeLast));
            }
            estimated = true;
            if (countedFraction >= MinCountedFraction)
            {
                double f = countedFraction;
                paidMonth = ClampInt(Math.Round(Math.Max(0, paidThis) / f, MidpointRounding.AwayFromZero));
                return ClampInt(Math.Round(Math.Max(0L, incomeThis) / f, MidpointRounding.AwayFromZero));
            }
            paidMonth = -1;
            return -1;
        }

        /// <summary>THE month net (EngineNotes/HubRules.md, ONE NET) = Σ max(0, income term) − Σ max(0, cost term) of <paramref name="m"/>,
        /// clamped to int. Income: lift tickets, lodge spend, lessons, passes sold this month (all BOOKED). Costs: lift charge and
        /// run upkeep (BOOKED), buildings and wages (RATE SNAPSHOTS: × MonthShare in the month in progress, the rate at the roll for
        /// a closed month). <paramref name="estimated"/> = a term is unknown (&lt; 0, read as 0).</summary>
        public static int NetMonth(in HubMonthMoney m, out bool estimated)
        {
            estimated = m.TicketIncome < 0 || m.LodgeIncome < 0 || m.LessonIncome < 0 || m.PassIncome < 0 ||
                        m.LiftCost < 0 || m.RunCost < 0 || m.BuildingsCost < 0 || m.WagesCost < 0 || m.BusCost < 0;
            return ClampInt(m.Income - m.Costs);
        }

        /// <summary>The Net's two sides for the Finances view (Income / Running costs / Net): Σ max(0, income term) and
        /// Σ max(0, cost term), clamped to int, so IncomeMonth − CostsMonth == NetMonth for any terms.</summary>
        public static int IncomeMonth(in HubMonthMoney m) => ClampInt(m.Income);

        public static int CostsMonth(in HubMonthMoney m) => ClampInt(m.Costs);

        /// <summary>The terms of a ledger month with the history element's mapping (SkiResortHistoryMonth.FromLedger: ClampInt of each
        /// long, LiftCharged rounded half away from zero, not finite gives 0). <paramref name="buildings"/> / <paramref name="wages"/> as
        /// given (−1 unknown).</summary>
        public static HubMonthMoney MonthMoneyOf(in SkiResortLedger.Month m, int buildings, int wages)
        {
            return new HubMonthMoney
            {
                TicketIncome = ClampInt(m.TicketIncome),
                LodgeIncome = ClampInt(m.LodgeSpendIncome),
                LessonIncome = ClampInt(m.LessonIncome),
                PassIncome = ClampInt(m.PassIncome),
                LiftCost = IsFiniteD(m.LiftCharged) ? ClampInt(Math.Round(m.LiftCharged, MidpointRounding.AwayFromZero)) : 0,
                RunCost = ClampInt(m.RunUpkeep),
                BusCost = IsFiniteD(m.BusCharged) ? ClampInt(Math.Round(m.BusCharged, MidpointRounding.AwayFromZero)) : 0,
                BuildingsCost = buildings < 0 ? -1 : buildings,
                WagesCost = wages < 0 ? -1 : wages,
            };
        }

        /// <summary>The share of the month simulated, framesSimulated / monthFrames clamped to 0..1 (0 when either is not finite or
        /// monthFrames is not &gt; 0). The caller passes SkiGuestCounterSystem.MonthFramesSimulated and
        /// SkiMoneyRules.MonthFrames(daysPerYear): the frames the ledger's month in progress has booked.</summary>
        public static double MonthShare(double framesSimulated, double monthFrames)
        {
            if (!IsFiniteD(framesSimulated) || !IsFiniteD(monthFrames) || !(monthFrames > 0.0))
                return 0.0;
            return ClampD(framesSimulated / monthFrames, 0.0, 1.0);
        }

        /// <summary>A rate snapshot's part for the month so far: round(rate × share) half away from zero. −1 when the rate is unknown (&lt;
        /// 0). A share that is not finite reads 0, else it is clamped to 0..1.</summary>
        public static int RateSoFar(int ratePerMonth, double share)
        {
            if (ratePerMonth < 0)
                return -1;
            double s = IsFiniteD(share) ? ClampD(share, 0.0, 1.0) : 0.0;
            return ClampInt(Math.Round(ratePerMonth * s, MidpointRounding.AwayFromZero));
        }

        /// <summary>The model's A with <paramref name="lodges"/> active A-frame lodges, everything else as in <paramref name="r"/> (the
        /// problems' "if fixed" numbers: IfOneLodge). Clamp before rounding. Formula: r.AOpen − r.LodgeApplied + LodgeBaseOf(n) × the
        /// A-frame's season share (SkiResortScore.SeasonLodgeShare: OffSeasonLodgeShare off-season, SummerLodgeShare in summer mode, else 1).
        /// It uses no base × share reconstruction, so a summer area with no lodge keeps its value whatever LodgeShare the Result reports.</summary>
        public static int AttractionWithLodges(in SkiResortScore.Result r, int lodges)
        {
            if (lodges <= 0)
                return 0;
            bool summer = (r.Flags & SkiResortScore.ScoreFlags.SummerMode) != 0;
            double share = SkiResortScore.SeasonLodgeShare(summer, (r.Flags & SkiResortScore.ScoreFlags.OffSeason) != 0);
            return AttractionWithLodgeApplied(in r, SkiResortScore.LodgeBaseOf(lodges) * share);
        }

        /// <summary>The model's A with the area's applied lodge base replaced by <paramref name="lodgeApplied"/>, everything else as in
        /// <paramref name="r"/>. <paramref name="lodgeApplied"/> is a season value: the ladder's applied value of the lodges the "if fixed" assumes.
        /// SkiResortStatsSystem's IfLodgesOn passes SkiResortScore.LodgeBase over every lodge of the area switched on. The result is
        /// (r.AOpen − r.LodgeApplied + lodgeApplied) × efficiency, clamped to 0..MaxAttraction BEFORE RoundToEven. A non-finite or negative
        /// <paramref name="lodgeApplied"/> reads 0.</summary>
        public static int AttractionWithLodgeApplied(in SkiResortScore.Result r, double lodgeApplied)
        {
            double eff = r.Efficiency > 0.0 ? r.Efficiency : 0.0;   // NaN gives 0
            double applied = IsFiniteD(lodgeApplied) && lodgeApplied > 0.0 ? lodgeApplied : 0.0;
            double aOpen = r.AOpen - FiniteOr0(r.LodgeApplied) + applied;
            double raw = aOpen * eff;
            if (!(raw >= 0.0))
                raw = 0.0;
            if (raw > SkiResortScore.MaxAttraction)
                raw = SkiResortScore.MaxAttraction;
            return SkiResortScore.RoundToEven(raw);
        }

        /// <summary>The model's A with the area's lodge ladder replaced by the ladder over <paramref name="lodges"/>
        /// (SkiResortScore.LodgeBase in the Result's season), everything else as in <paramref name="r"/>. The SummitLodgeNotLiftServed row's
        /// "if fixed": the caller passes the area's active lodges with every row that counts more summit-served marked served. Winter mu is 1
        /// for every lodge, so a winter Result gives r's own A back (no gain); so does an off-season one (OffSeasonLodgeShare of the winter
        /// base, which no summit service changes). Main thread (the ladder's static scratch).</summary>
        public static int AttractionWithLadder(in SkiResortScore.Result r, List<SkiResortScore.LodgeInput> lodges)
        {
            bool summer = (r.Flags & SkiResortScore.ScoreFlags.SummerMode) != 0;
            bool off = (r.Flags & SkiResortScore.ScoreFlags.OffSeason) != 0;
            double winter = SkiResortScore.LodgeBase(lodges, summer && !off, out double applied, out int _, out double _);
            return AttractionWithLodgeApplied(in r, off ? winter * SkiResortScore.OffSeasonLodgeShare : applied);
        }

        /// <summary>A saved History month is the hub's last month after a load (the memory-only guest ledger has none then): the month
        /// before the month in progress (<paramref name="nowKey"/>, SkiMoneyRules.MonthKey), not a gap.</summary>
        public static bool IsSavedLastMonth(int monthKey, bool gap, int nowKey) => !gap && monthKey == nowKey - 1;

        /// <summary>A lift row shows LiftNoPower: complete (state 0 Running or 1 chairs stopped) and not powered. The stats system asks
        /// the what-ifs for exactly these rows, and folds two or more into one "all powered" number (hubRules.ts foldBandRows).</summary>
        public static bool ShowsNoPower(int state, bool powered, bool ruin = false) => (state == 0 || state == 1) && !powered && !ruin;

        /// <summary>Power would make this lift run: it reads NoPower and neither station is destroyed. A destroyed base or top station
        /// also reads NoPower (DestroyedRules.LiftPowerOf), but power does not fix a ruin, so its row gets no "power its base
        /// station" number and an "all powered" what-if leaves it off.</summary>
        public static bool PowerFixes(LiftPower power, bool baseDestroyed, bool topDestroyed) =>
            power == LiftPower.NoPower && !baseDestroyed && !topDestroyed;

        /// <summary>A what-if attraction is a gain only when it is above the attraction now. Else −1 (the row carries no gain line).
        /// A what-if of 0 is never a gain. HubProblems.Build applies it once to the raw what-ifs (IfPowered, IfSummitServed); the UI
        /// applies the same bar (hubRules.ts gainShown).</summary>
        public static int GainOrNone(int ifFixed, int attraction)
        {
            return ifFixed > 0 && ifFixed > attraction ? ifFixed : -1;
        }

        /// <summary>The model's A with the lifts flagged in <paramref name="powerLift"/> powered and each run's Served flag from
        /// <paramref name="servedIfPowered"/> (the served rule re-run with those lifts powered, LiftServedRule.AssignLinked). Everything else as
        /// in <paramref name="runs"/> / <paramref name="lifts"/>. <paramref name="area"/> is the recompute's AreaInput, its Lodges the lodges
        /// with the what-if's summit service. One SkiResortScore.Compute on the scratch lists (cleared and filled, no allocation once grown).
        /// −1 when a list is null or a length differs, or no flagged lift is complete (an unfinished line has no honest number).</summary>
        public static int AttractionIfLiftPowered(in SkiResortScore.AreaInput area, List<SkiResortScore.RunInput> runs,
                                                  List<bool> servedIfPowered, List<SkiResortScore.LiftInput> lifts, List<bool> powerLift,
                                                  List<SkiResortScore.RunInput> runScratch, List<SkiResortScore.LiftInput> liftScratch,
                                                  List<bool> parkLiftIfPowered = null)
        {
            if (runs == null || servedIfPowered == null || lifts == null || powerLift == null || runScratch == null || liftScratch == null ||
                servedIfPowered.Count != runs.Count || powerLift.Count != lifts.Count)
                return -1;
            runScratch.Clear();
            liftScratch.Clear();
            bool any = false;
            for (int i = 0; i < lifts.Count; i++)
            {
                SkiResortScore.LiftInput l = lifts[i];
                if (powerLift[i] && l.Complete)
                {
                    l.Powered = true;
                    any = true;
                }
                liftScratch.Add(l);
            }
            if (!any)
                return -1;
            for (int i = 0; i < runs.Count; i++)
            {
                SkiResortScore.RunInput run = runs[i];
                run.Served = servedIfPowered[i];
                if (parkLiftIfPowered != null && i < parkLiftIfPowered.Count)
                    run.ParkLift = parkLiftIfPowered[i];
                runScratch.Add(run);
            }
            return SkiResortScore.Compute(area, runScratch, liftScratch, null).Attraction;
        }

        /// <summary>true = HINT[LiftNoPair] (place the other station first). False when the shown area has a base and a top station with a
        /// line to draw or finish. That means one row with both stations live in state 2, 3 or 4, OR a lone base and a lone top on
        /// DIFFERENT rows. The census never builds a state-4 row with both stations. Each untouched station is its own StationsOnly row
        /// (LiftCensus.cs rows step 5), and an Unfinished row carries at most one. So the pair has to be found across rows. A lone station
        /// = state 3 or 4 with exactly one of HasBase / HasTop.</summary>
        public static bool LiftNoPair(IReadOnlyList<HubLiftHintRow> rowsOfShownArea)
        {
            if (rowsOfShownArea == null)
                return true;
            bool loneBase = false, loneTop = false;
            for (int i = 0; i < rowsOfShownArea.Count; i++)
            {
                HubLiftHintRow row = rowsOfShownArea[i];
                if (row.HasBase && row.HasTop && (row.State == 2 || row.State == 3 || row.State == 4))
                    return false;
                if (row.State == 3 || row.State == 4)
                {
                    if (row.HasBase && !row.HasTop)
                        loneBase = true;
                    else if (row.HasTop && !row.HasBase)
                        loneTop = true;
                }
            }
            return !(loneBase && loneTop);
        }

        /// <summary>One census row for PairLoneStations: Area = the resort row (-1 Not linked), State = the stats LIFT_STATE, Type = the
        /// row's lift type index.</summary>
        public struct LoneStationRow { public int Area, State; public bool HasBase, HasTop, Mixed; public byte Type; }

        /// <summary>A base and a top placed with no line yet are one lift in the player's eyes, though the census makes each its own
        /// StationsOnly row. Per area and lift type the i-th lone base goes with the i-th lone top, in row order (the HubProblems.Build
        /// pairing). <paramref name="topOfBase"/>[k] = the row index of base row k's top, else -1. A Mixed row never pairs.</summary>
        public static void PairLoneStations(IReadOnlyList<LoneStationRow> rows, List<int> topOfBase)
        {
            topOfBase.Clear();
            int n = rows != null ? rows.Count : 0;
            for (int k = 0; k < n; k++)
                topOfBase.Add(-1);
            for (int k = 0; k < n; k++)
            {
                LoneStationRow b = rows[k];
                if (b.State != 4 || !b.HasBase || b.HasTop || b.Mixed)
                    continue;
                for (int j = 0; j < n; j++)
                {
                    LoneStationRow t = rows[j];
                    if (t.State != 4 || t.HasBase || !t.HasTop || t.Mixed || t.Area != b.Area || t.Type != b.Type || topOfBase.Contains(j))
                        continue;
                    topOfBase[k] = j;
                    break;
                }
            }
        }

        /// <summary>The receipt's "Lodge base": the ladder's season value r.LodgeApplied (non-finite gives 0). It equals r.LodgeBase ×
        /// r.LodgeShare for A-frames (LodgeApplied = LodgeBase × 0.5 in summer exactly). LodgePart + Terrain = AOpen (= LodgeApplied +
        /// K√S).</summary>
        public static double LodgePart(in SkiResortScore.Result r)
        {
            return FiniteOr0(r.LodgeApplied);
        }

        /// <summary>The receipt's "Terrain": r.K × √r.S (S ≤ 0 or NaN gives 0). LodgePart + Terrain = AOpen.</summary>
        public static double Terrain(in SkiResortScore.Result r)
        {
            if (!(r.S > 0.0))
                return 0.0;
            return FiniteOr0(r.K * Math.Sqrt(r.S));
        }

        /// <summary>The parts of the shown attraction, in the order of the bar: lodges, trails, lifts, ski school, terrain parks. Whole points that add up to
        /// r.Attraction. The root and the bonuses act on the sum of all but the lodges, so those share its points by their values. -1 each: no result.</summary>
        public static int[] AttractionParts(in SkiResortScore.Result r)
        {
            double lodge = LodgePart(r), rest = Terrain(r), values = 0.0;
            var raw = new[] { 0.0, FiniteOr0(r.RunsValue), FiniteOr0(r.LiftsApplied), FiniteOr0(r.SchoolValue), FiniteOr0(r.ParkValue) + FiniteOr0(r.ParkLiftValue) };
            for (int i = 1; i < raw.Length; i++)
                values += raw[i] = Math.Max(0.0, raw[i]);
            for (int i = 1; i < raw.Length; i++)
                raw[i] = values > 0.0 ? rest * raw[i] / values : 0.0;
            raw[0] = Math.Max(0.0, lodge);
            double sum = raw[0] + (values > 0.0 ? rest : 0.0);
            var parts = new int[raw.Length];
            int left = Math.Max(0, r.Attraction);
            for (int i = 0; i < raw.Length; i++)
            {
                raw[i] = sum > 0.0 ? raw[i] / sum * r.Attraction : i == 0 ? r.Attraction : 0.0;
                parts[i] = Math.Min(left, (int)Math.Floor(raw[i]));
                left -= parts[i];
            }
            for (; left > 0; left--)   // the points lost by rounding down go to the largest remainders
            {
                int best = 0;
                for (int i = 1; i < raw.Length; i++)
                    if (raw[i] - parts[i] > raw[best] - parts[best])
                        best = i;
                parts[best]++;
            }
            return parts;
        }

        /// <summary>The receipt's Vertical "To the full bonus" meters: max(0, VerticalRefM − r.VerticalM), so 0 once the
        /// multiplier is 2.00. Non-finite VerticalM gives the whole VerticalRefM (no vertical counts).</summary>
        public static double VerticalShortM(in SkiResortScore.Result r)
        {
            double v = IsFiniteD(r.VerticalM) ? r.VerticalM : 0.0;
            return Math.Max(0.0, SkiResortScore.VerticalRefM - v);
        }

        /// <summary>The school's run exists but none is open. True when <paramref name="bandsWhenOpen"/> (Result.BandsWhenOpen) holds
        /// a green piste or a cat track. The caller sends it only with SchoolNoGreenRun, so no such run is counted then.</summary>
        public static bool SchoolRunClosed(int bandsWhenOpen)
        {
            return (bandsWhenOpen & (SkiResortScore.VarietyGreen | SkiResortScore.BandCatTrack)) != 0;
        }

        /// <summary>A run's value fully open: BandValue × SizeFactor × TypeFactor × ServedFactor (non-finite → 0).</summary>
        public static double RunValueFull(in SkiResortScore.RunPart p)
        {
            return FiniteOr0(p.BandValue * p.SizeFactor * p.TypeFactor * p.ServedFactor);
        }

        /// <summary>round(100 × clamp01(share)) half away from zero. Non-finite gives −1.</summary>
        public static int Percent(double share)
        {
            if (!IsFiniteD(share))
                return -1;
            return (int)Math.Round(100.0 * ClampD(share, 0.0, 1.0), MidpointRounding.AwayFromZero);
        }

        /// <summary>The day-mean temperature at <paramref name="topM"/>: dayMeanC − (topM − baseHeight) × lapsePerM
        /// (SnowLineSystem.GetLocalTemperature's expression with the day mean). NaN when any input is not finite.</summary>
        public static float TopTempC(float dayMeanC, float topM, float baseHeight, float lapsePerM)
        {
            if (!IsFiniteF(dayMeanC) || !IsFiniteF(topM) || !IsFiniteF(baseHeight) || !IsFiniteF(lapsePerM))
                return float.NaN;
            return dayMeanC - (topM - baseHeight) * lapsePerM;
        }

        /// <summary>how much a ski area holds, for the area the hub shows first on a load (and after the shown one is gone):
        /// lifts first, then trails, then lodges. A far, empty area (a sign placed and forgotten) ranks 0, so the player's real resort
        /// wins over the stable order's first sign. Larger is richer; ties keep the stable order (the caller keeps the first best).</summary>
        public static long AreaRichness(int liftRows, int runs, int lodges)
            => (long)Math.Min(Math.Max(liftRows, 0), 99999) * 10_000_000_000L + (long)Math.Min(Math.Max(runs, 0), 99999) * 100_000L + Math.Min(Math.Max(lodges, 0), 99999);

        /// <summary>Rule 7's guards, in this order.</summary>
        public static FollowVerdict FollowCheck(bool hubOpen, bool ruleSwitchedThisPass, float nowS, float lastFollowS, float lastUserSelectS)
        {
            if (!hubOpen)
                return FollowVerdict.HubClosed;
            if (ruleSwitchedThisPass)
                return FollowVerdict.RuleSwitched;
            if (nowS - lastUserSelectS < FollowQuietAfterUserS)
                return FollowVerdict.UserJustSelected;
            if (nowS - lastFollowS < FollowMinIntervalS)
                return FollowVerdict.TooSoon;
            return FollowVerdict.Follow;
        }

        /// <summary>The Guests view's ski-day state, first match wins. <paramref name="off"/> = both ski-day settings 0.
        /// <paramref name="hasView"/> = SkiDaySystem armed with a view of the area. <paramref name="scoreKnown"/>, <paramref name="signRunning"/>,
        /// <paramref name="runsCounted"/> come from the attraction view (a result and no first-write hold, efficiency &gt; 0, the Result's
        /// RunsCounted). The rest come from SkiDayAreaView. A capacity of 0 reads Full, as in the simulation. A negative capacity or count
        /// means "before the first pass" (Unknown). <paramref name="cap"/> leaves out the parking (full lots stop only guests who drive). <paramref name="cutOff"/> (SkiHazardSystem.CutOffArea) reads CutOff where the
        /// simulation reads it (SkiDayRules.AreaStateOf: after NoLodge, before the claim window).</summary>
        public static HubSkiDayState SkiDayStateOf(bool off, bool hasView, bool scoreKnown, bool signRunning,
                                                   int runsCounted, int targetLodges, bool claimHours, int now, int cap, bool cutOff = false)
        {
            if (off)
                return HubSkiDayState.Off;
            if (!hasView || !scoreKnown)
                return HubSkiDayState.Unknown;
            if (!signRunning)
                return HubSkiDayState.SignOff;
            if (runsCounted <= 0)
                return HubSkiDayState.NoRun;
            if (targetLodges <= 0)
                return HubSkiDayState.NoLodge;
            if (cutOff)
                return HubSkiDayState.CutOff;
            if (!claimHours)
                return HubSkiDayState.Night;
            if (cap < 0 || now < 0)
                return HubSkiDayState.Unknown;
            return now >= cap ? HubSkiDayState.Full : HubSkiDayState.Room;
        }

        // net48-safe helpers (internal: HubSnowSums and HubProblems use them)

        internal static bool IsFiniteD(double x) => !double.IsNaN(x) && !double.IsInfinity(x);

        internal static bool IsFiniteF(float x) => !float.IsNaN(x) && !float.IsInfinity(x);

        internal static double ClampD(double x, double lo, double hi) => x < lo ? lo : x > hi ? hi : x;

        private static double FiniteOr0(double x) => IsFiniteD(x) ? x : 0.0;

        private static int ClampInt(double x)
        {
            if (!(x > int.MinValue))
                return double.IsNaN(x) ? 0 : int.MinValue;
            return x >= int.MaxValue ? int.MaxValue : (int)x;
        }

        private static int ClampInt(long x)
        {
            return x > int.MaxValue ? int.MaxValue : x < int.MinValue ? int.MinValue : (int)x;
        }
    }

    /// <summary>The problems band of one area. Rules: EngineNotes/HubRules.md, RULES.</summary>
    public static class HubProblems
    {
        /// <summary>Clears <paramref name="output"/>, then adds the band rows (sorted, at most MaxBandRows), then the Factor rows. No
        /// allocation once <paramref name="output"/> has grown.</summary>
        public static void Build(in HubProblemInput input, List<HubProblem> output)
        {
            output.Clear();

            // 1. The Not linked entry: two codes only.
            if (input.Unlinked)
            {
                if (input.Runs > 0 || input.LiftRows > 0)
                    output.Add(Row(HubProblemCode.Unlinked, 3, buildItem: "sign"));
                if (input.FreeLodges > 0)
                    output.Add(Row(HubProblemCode.FreeLodges, 1, count: input.FreeLodges));
                if (input.FreeSchools > 0)  // a top-level school beyond every sign's tether
                    output.Add(Row(HubProblemCode.SchoolsNotLinked, 1, count: input.FreeSchools));
                SortAndCut(output);
                return;
            }

            // 1b. An error of the mod stopped the skiing.
            if (input.SkiingOff != 0)
                output.Add(Row(HubProblemCode.SkiingOff, (byte)(input.SkiingOff <= 2 ? 3 : 2), detail: input.SkiingOff));

            // 2. Lodges.
            // The resort's own off-season closing is no problem. The player's switched-off lodges still are.
            int resortClosed = input.OffSeason ? Math.Max(0, Math.Min(input.LodgesClosedByResort, input.Lodges - input.LodgesActive)) : 0;
            int playerOff = input.Lodges - input.LodgesActive - resortClosed;
            if (input.Lodges == 0)
                output.Add(Row(HubProblemCode.NoLodge, 3, ifFixed: input.IfOneLodge, buildItem: "lodge"));
            else if (input.LodgesActive == 0 && resortClosed == 0 && !input.SeasonAwaited)
                output.Add(Row(HubProblemCode.LodgesAllOff, 3, count: input.Lodges, ifFixed: input.IfLodgesOn));
            else if (playerOff > 0 && !input.SeasonAwaited)
                output.Add(Row(HubProblemCode.LodgesSomeOff, 1, count: playerOff));

            // 2b. Road edges (the stats rebuild reads Building.m_RoadEdge). The game shows no warning for a sign off the road. Such a sign then gets
            // no power, water or sewage.
            // A lodge with no road edge has no walking target for guests. Lodge severity mirrors LodgesAllOff / LodgesSomeOff: every lodge
            // 3, some 1. Count = lodges with no road (≤ Lodges).
            if (input.SignNoRoad)
                output.Add(Row(HubProblemCode.SignNoRoad, 3));
            // A top-level ski school with no road edge joins the count (severity 1 on its own: it is not a lodge, so it
            // never makes "every lodge" true).
            int lodgesNoRoad = Math.Min(input.LodgesNoRoad, input.Lodges);
            int buildingsNoRoad = lodgesNoRoad + Math.Max(0, input.SchoolsNoRoad);
            if (buildingsNoRoad > 0)
                output.Add(Row(HubProblemCode.LodgeNoRoad, (byte)(lodgesNoRoad > 0 && lodgesNoRoad >= input.Lodges ? 3 : 1),
                    count: buildingsNoRoad));

            // 3. Efficiency (the worst factor named, the rest counted). The row shows at or below EfficiencyProblemPct.
            // It is held while the band showed it on the area's previous build, until the percent reaches EfficiencyClearPct (the row
            // flapped 98 times around 90 % without it). The state is the stats system's (EfficiencyRowWasOn). The rule stays pure.
            // "and {N} more" counts the factors the tooltip lists, i.e. step 9's Factor rows. The worst factor is first, so it is a listed
            // one whenever any is listed.
            // With none listed (all under 5 points) the row keeps counting every factor, so it never presents one small factor as the whole
            // loss.
            int factors = input.Factors != null ? input.Factors.Count : 0;
            int listed = 0;
            for (int i = 0; i < factors; i++)
            {
                if (input.Factors[i].EffectPct <= -HubRules.FactorRowMinLossPct)
                    listed++;
            }
            // Muted off-season (EfficiencyMuted): the resort sends its own staff home then, so the row was noise on a closed area.
            bool showEfficiency = !EfficiencyMuted(input) && input.EfficiencyPct >= 0 &&
                                  (input.EfficiencyPct <= HubRules.EfficiencyProblemPct ||
                                   (input.EfficiencyRowWasOn && input.EfficiencyPct < HubRules.EfficiencyClearPct));
            if (showEfficiency)
            {
                output.Add(Row(HubProblemCode.Efficiency, (byte)(input.EfficiencyPct == 0 ? 3 : 2), pct: input.EfficiencyPct,
                    factor: factors > 0 ? input.Factors[0].Name ?? "" : "",
                    more: Math.Max(0, (listed > 0 ? listed : factors) - 1), ifFixed: input.AttractionFull));
            }

            // 4. Lifts, in `lifts` order.
            // The stats system already merged a lone base and a lone top of one type into one row (HubRules.PairLoneStations). So the
            // pre-scan below finds pairs only in lists built without it. Pre-scan: the i-th lone base of state 4 pairs with the i-th lone
            // top of state 4. The pair gives one Detail 0 "draw the lift line" row, build "lift". The other station's row is not listed.
            // The pair row sits at the row whose name the finished lift keeps (LiftNumberSystem).
            // Pairing runs per lift type (a fixed-grip base never pairs with a detachable top: Mixed). A Mixed row does not count as an
            // unfinished line. No allocation: per-type counts are rescans.
            // Details: EngineNotes/HubRules.md, "Near HubProblems.Build, step 4".
            int lifts = input.Lifts != null ? input.Lifts.Count : 0;
            for (int k = 0; k < lifts; k++)
            {
                HubProblemLift l = input.Lifts[k];
                // The build items come from the row's lift type (the fixed-grip row's are "lift" / "topStation" / "baseStation"). An
                // unknown type uses these.
                string lineItem = LineItem(l.Type);
                if (l.Mixed && l.State != 0 && l.State != 1)
                {
                    // A component that mixes our lift types is Unfinished in the census. The band names the cause (redraw the line with the
                    // stations' kind) instead of "unfinished".
                    output.Add(Row(HubProblemCode.MixedLiftTypes, 2, liftIndex: k, buildItem: lineItem));
                    continue;
                }
                switch (l.State)
                {
                    case 0:
                    case 1:
                        if (l.Ruin)
                            output.Add(Row(HubProblemCode.LiftRuin, 2, liftIndex: k));
                        else if (HubRules.ShowsNoPower(l.State, l.Powered))
                            output.Add(Row(HubProblemCode.LiftNoPower, 2, liftIndex: k, detail: l.PowerCause, ifFixed: HubRules.GainOrNone(l.IfPowered, input.Attraction)));
                        else if (l.State == 1)
                            output.Add(Row(HubProblemCode.LiftChairsStopped, 1, liftIndex: k));
                        else if (l.Out)
                            output.Add(Row(HubProblemCode.LiftOut, 2, liftIndex: k));
                        // A running lift no skier can reach (the hub's line 2 said so in the spec-line gray, and "All running"
                        // stood above it). No way in is the cause (2); only from lifts without riders follows from another row (1).
                        else if (l.Feed == HubRules.FeedNoWayIn)
                            output.Add(Row(HubProblemCode.LiftNoRiders, 2, liftIndex: k, detail: l.Feed));
                        else if (l.Feed == HubRules.FeedOnlyFromUnfed)
                            output.Add(Row(HubProblemCode.LiftNoRiders, 1, liftIndex: k, detail: l.Feed));
                        // A running lift whose line held long (the stats system times it): the one lever is capacity beside it
                        else if (l.LongLine)
                            output.Add(Row(HubProblemCode.LiftLongLine, 1, liftIndex: k, detail: l.Line));
                        break;
                    case 2:
                        output.Add(Row(HubProblemCode.LiftSectionMissing, 2, liftIndex: k, buildItem: lineItem));
                        break;
                    case 3:
                        output.Add(Row(HubProblemCode.LiftUnfinished, 2, liftIndex: k, buildItem: lineItem));
                        break;
                    case 4:
                        if (l.HasBase && l.HasTop)   // defensive: the census does not build this row (above)
                            output.Add(Row(HubProblemCode.StationsOnly, 1, liftIndex: k, detail: 0, buildItem: lineItem));
                        else if (l.HasBase)
                        {
                            int pairs = Math.Min(CountLone(input.Lifts, l.Type, true, lifts), CountLone(input.Lifts, l.Type, false, lifts));
                            int seenBases = CountLone(input.Lifts, l.Type, true, k + 1);   // this base's 1-based rank
                            if (seenBases <= pairs)
                            {
                                if (l.CustomName)  // the finished lift keeps the base's name
                                    output.Add(Row(HubProblemCode.StationsOnly, 1, liftIndex: k, detail: 0, buildItem: lineItem));
                            }
                            else if (UnfinishedLine(input.Lifts, l.Type, false))
                                output.Add(Row(HubProblemCode.StationsOnly, 1, liftIndex: k, detail: 0, buildItem: lineItem));
                            else
                                output.Add(Row(HubProblemCode.StationsOnly, 1, liftIndex: k, detail: 1,
                                    buildItem: StationItem(l.Type, StationRole.Top)));
                        }
                        else if (l.HasTop)
                        {
                            int pairs = Math.Min(CountLone(input.Lifts, l.Type, true, lifts), CountLone(input.Lifts, l.Type, false, lifts));
                            int seenTops = CountLone(input.Lifts, l.Type, false, k + 1);    // this top's 1-based rank
                            if (seenTops <= pairs)
                            {
                                // listed here unless its pair's base has a custom name (listed there).
                                if (!LoneBaseNamed(input.Lifts, l.Type, seenTops))
                                    output.Add(Row(HubProblemCode.StationsOnly, 1, liftIndex: k, detail: 0, buildItem: lineItem));
                                break;
                            }
                            if (UnfinishedLine(input.Lifts, l.Type, true))
                                output.Add(Row(HubProblemCode.StationsOnly, 1, liftIndex: k, detail: 0, buildItem: lineItem));
                            else
                                output.Add(Row(HubProblemCode.StationsOnly, 1, liftIndex: k, detail: 2,
                                    buildItem: StationItem(l.Type, StationRole.Base)));
                        }
                        break;
                }
                // 4b. A complete (0, 1) or open (2) line whose sharpest tower bend in plan is over the warning angle gets a row. The row is
                // dim (1), a fact only (geometry limits warn, never refuse). Count = the tower's number, Detail = tenths of a
                // degree.
                if (l.State >= 0 && l.State <= 2 && l.BendTenths > 0)
                    output.Add(Row(HubProblemCode.LiftBend, 1, liftIndex: k, count: l.BendTower, detail: l.BendTenths));
                // 4c. The same lines with a tower whose rope goes past what its sheave train follows: dim (1), a fact only. Count = the
                // tower's number (the furthest past, LiftCensus.Row.TrainTower).
                if (l.State >= 0 && l.State <= 2 && l.TrainTower > 0)
                    output.Add(Row(HubProblemCode.LiftTrainLimit, 1, liftIndex: k, count: l.TrainTower));
                // 4d. The same lines with a span whose carriers pass under the floor: dim (1), a fact only. Count / More = the
                // tower numbers at its ends (0 = a station), Detail = tenths of a meter above the ground, Pct = Carriers.
                if (l.State >= 0 && l.State <= 2 && l.LowSpan)
                    output.Add(Row(HubProblemCode.LiftLowSpan, 1, liftIndex: k, count: l.LowFrom, more: l.LowTo, detail: l.LowTenths,
                                   pct: l.Carriers));
            }

            // 5-8. Lifts and runs of the area.
            if (input.LiftRows == 0)
                output.Add(Row(HubProblemCode.NoLift, 1, pct: input.BackcountryPct, buildItem: SkiCatalog.FixedGrip.BuildItemId));
            if (input.Runs == 0)
                output.Add(Row(HubProblemCode.NoRuns, 1));
            if (input.RunsUnserved > 0 && input.LiftRows > 0 && input.BackcountryPct < 100)
                output.Add(Row(HubProblemCode.RunsUnserved, 1, count: input.RunsUnserved, pct: input.BackcountryPct));
            if (input.RunsUnrateable > 0)
                output.Add(Row(HubProblemCode.RunsUnrateable, 1, count: input.RunsUnrateable));
            if (input.RunsRating > 0)
                output.Add(Row(HubProblemCode.RunsRating, 1, count: input.RunsRating));
            if (input.RunsFlat > 0)
                output.Add(Row(HubProblemCode.RunsFlat, 1, count: input.RunsFlat));
            // trails the hazard system closed. Dim (1): a fact the weather and the patrol cover decide.
            if (input.HazardClosedTrails > 0)
                output.Add(Row(HubProblemCode.HazardClosed, 1, count: input.HazardClosedTrails));
            if (input.HazardDebrisTrails > 0)
                output.Add(Row(HubProblemCode.HazardDebris, 1, count: input.HazardDebrisTrails));
            // trail ends short of another trail where skiers do not get across. Dim (1), one row for all.
            if (input.LooseEnds > 0)
                output.Add(Row(HubProblemCode.TrailLooseEnd, 1, count: input.LooseEnds, detail: input.LooseFirstTop ? 0 : 1));

            // 8b. The ski-day rows. The stats system sets the inputs only while ski days are
            // on and the area has a SkiDaySystem view. CannotReach and no parking are severity 2 (warning glyph). A door with 0 spaces got
            // 0 tourist parties in 2 months, 202 and 175 with a lot, and 0 again without. The far-lodge row is dim (1).
            // Both lodge rows count up to the area's lodges, so a stray count never outnumbers them.
            // While the area is closed for the season there are no ski days to miss, so these four rows are muted
            // (SkiDayRowsMuted, the one rule). The rows come back with the season.
            if (!SkiDayRowsMuted(input))
            {
                // no car is sent while no trail is open, so the last trips of the open days are no fault to act on
                bool outOfTime = input.SkiDaysOutOfTime && !input.NoOpenRun;
                if (outOfTime)
                    output.Add(Row(HubProblemCode.SkiDaysOutOfTime, 2));
                if (input.SkiDaysCannotReach && !input.NoOpenRun && !(outOfTime && input.SkiDaysReachCause == ReachCauseOutOfTime))
                    output.Add(Row(HubProblemCode.SkiDaysCannotReach, 2, detail: input.SkiDaysReachCause));
                if (input.NoGuestsNearTenthsKm > 0)
                    output.Add(Row(HubProblemCode.SkiDaysNoGuestsNear, 2, detail: input.NoGuestsNearTenthsKm));
                int lodgesNoParking = Math.Min(input.LodgesNoParking, input.Lodges);
                if (lodgesNoParking > 0)
                    output.Add(Row(HubProblemCode.NoParkingNearLodge, 2, count: lodgesNoParking));
                int lodgesFar = Math.Min(input.LodgesNotSlopeside, input.Lodges);
                // "far from the runs" needs runs. An area without any already shows NoRuns and sends no ski days (SkiDayRules.AreaStateOf).
                if (lodgesFar > 0 && input.Runs > 0)
                    output.Add(Row(HubProblemCode.LodgeNotSlopeside, 1, count: lodgesFar));
            }

            // 8b. The bus depots, on their own rows: never in the lodge rows above. No road stops the depot itself.
            if (input.DepotsNoRoad > 0)
                output.Add(Row(HubProblemCode.DepotNoRoad, 2, count: input.DepotsNoRoad));
            if (!SkiDayRowsMuted(in input))
            {
                if (input.BusLodgeNoRoad > 0)
                    output.Add(Row(HubProblemCode.BusLodgeNoRoad, 2, count: input.BusLodgeNoRoad));
                if (input.BusNoWay > 0)
                    output.Add(Row(HubProblemCode.BusNoWay, 2, count: input.BusNoWay));
                if (input.BusTooLong > 0)
                    output.Add(Row(HubProblemCode.BusTooLong, 2, count: input.BusTooLong));
                if (input.BusTraffic > 0)
                    output.Add(Row(HubProblemCode.BusTraffic, 2, count: input.BusTraffic, detail: input.BusTrafficStuck));
            }

            // 8c. Summit lodges no working lift top reaches (they count their summit-served summer share only within 300 m), counted up to
            // the area's lodges. The ski school without a counted green run (its +12 and its demand factor need one). Both dim (severity
            // 1).
            int summitNotServed = Math.Min(input.SummitLodgesNotServed, Math.Max(0, input.Lodges));
            if (summitNotServed > 0)
                output.Add(Row(HubProblemCode.SummitLodgeNotLiftServed, 1, count: summitNotServed, ifFixed: HubRules.GainOrNone(input.IfSummitServed, input.Attraction)));
            if (input.SchoolNoGreenRun)
                output.Add(Row(HubProblemCode.SchoolNoGreenRun, 1, detail: input.SchoolRunClosed ? 1 : 0));

            SortAndCut(output);

            // 9. Factor rows (only with a result), input order.
            // Only a factor that costs at least FactorRowMinLossPct points (EffectPct <= −5) gets a row. Small factors near 0 % coming and
            // going churned the band. A pure threshold, no dwell. The Overview's factor list and the Efficiency row's tooltip read these
            // rows (hubRules.ts factorRowsOf), so they follow.
            if (input.EfficiencyPct >= 0 && !EfficiencyMuted(input))
            {
                for (int i = 0; i < factors; i++)
                {
                    HubProblemFactor f = input.Factors[i];
                    if (f.EffectPct <= -HubRules.FactorRowMinLossPct)
                        output.Add(Row(HubProblemCode.Factor, 0, pct: f.EffectPct, factor: f.Name ?? ""));
                }
            }
        }

        private const int ReachCauseOutOfTime = 4;   // SkiDayRules.ReachCause.OutOfTime (this file links without SkiDayRules)

        /// <summary>True while the ski-day problem rows (cannot reach, out of time, no guests near, no parking, far from the runs) are not listed: the area is
        /// off-season (closed for the summer), so no ski day can fail. The one place of the rule (HubRulesTests P-offseason).</summary>
        public static bool SkiDayRowsMuted(in HubProblemInput input) => input.OffSeason;

        /// <summary>True while the Efficiency row and its Factor rows are not listed: the area is off-season (closed for the summer). Its
        /// lodges are closed and OffSeasonStaffSystem sends the staff home, so an "Efficiency 87 %" warning on a closed area named a loss
        /// nobody pays now. The rows come back with the season. Lift and structure rows stay: they still matter
        /// (a tram runs in summer).</summary>
        public static bool EfficiencyMuted(in HubProblemInput input) => input.OffSeason;

        /// <summary>The CustomName of the <paramref name="n"/>-th (1-based) lone base of state 4 in `lifts` order (false when there is
        /// none). O(lifts) per call, no allocation. It is called once per paired top, and an area has a handful of lift rows.</summary>
        private static bool LoneBaseNamed(List<HubProblemLift> lifts, byte type, int n)
        {
            // The n-th lone base OF THE SAME LIFT TYPE (pairing per type, Build step 4).
            int seen = 0;
            for (int k = 0; k < lifts.Count; k++)
            {
                HubProblemLift l = lifts[k];
                if (l.State != 4 || !l.HasBase || l.HasTop || l.Type != type)
                    continue;
                if (++seen == n)
                    return l.CustomName;
            }
            return false;
        }

        /// <summary>Lone stations (state 4, exactly one of HasBase / HasTop) of lift type
        /// <paramref name="type"/>, bases when <paramref name="bases"/> else tops, among the first
        /// <paramref name="upTo"/> rows. No allocation.</summary>
        private static int CountLone(List<HubProblemLift> lifts, byte type, bool bases, int upTo)
        {
            int n = 0;
            for (int k = 0; k < upTo && k < lifts.Count; k++)
            {
                HubProblemLift l = lifts[k];
                if (l.State != 4 || l.Type != type)
                    continue;
                if (bases ? l.HasBase && !l.HasTop : l.HasTop && !l.HasBase)
                    n++;
            }
            return n;
        }

        /// <summary>An Unfinished (state 3), not Mixed, row of lift type <paramref name="type"/> that carries exactly one station: its base
        /// when <paramref name="fromBase"/>, else its top (a line drawn from that station, waiting for the other kind). The pairing rule
        /// per type.</summary>
        private static bool UnfinishedLine(List<HubProblemLift> lifts, byte type, bool fromBase)
        {
            for (int k = 0; k < lifts.Count; k++)
            {
                HubProblemLift l = lifts[k];
                if (l.State != 3 || l.Mixed || l.Type != type)
                    continue;
                if (fromBase ? l.HasBase && !l.HasTop : l.HasTop && !l.HasBase)
                    return true;
            }
            return false;
        }

        /// <summary>The row type's LINE build item ("lift", "liftDetachable", …). An unknown type reads the fixed-grip "lift"
        /// (SkiCatalog.LineItemOf returns null out of range).</summary>
        private static string LineItem(byte type)
        {
            return SkiCatalog.LineItemOf(type) ?? SkiCatalog.FixedGrip.BuildItemId;
        }

        /// <summary>The row type's base / top STATION build item ("baseStation", "topStationGondola", …). An unknown type reads the
        /// fixed-grip station's.</summary>
        private static string StationItem(byte type, StationRole role)
        {
            return SkiCatalog.StationItemOf(type, role) ?? SkiCatalog.StationItemOf(0, role) ??
                   (role == StationRole.Base ? "baseStation" : "topStation");
        }

        private static HubProblem Row(HubProblemCode code, byte severity, int liftIndex = -1, int count = -1, int pct = -1,
                                      int more = 0, int detail = 0, int ifFixed = -1, string factor = "", string buildItem = "")
        {
            return new HubProblem
            {
                Code = code, Severity = severity, LiftIndex = liftIndex, Count = count, Pct = pct, More = more,
                Detail = detail, IfFixed = ifFixed, Factor = factor ?? "", BuildItem = buildItem ?? "",
            };
        }

        /// <summary>Stable insertion sort by (severity descending, code ascending). Equal keys keep their insertion order. Then the band is
        /// cut to MaxBandRows SLOTS. The hub draws every row of a HubRules.FoldedCodes code as one line (hubRules.ts foldBandRows), so such
        /// a code takes one slot however many rows it has. It keeps up to MaxBandRows of its rows (the line and its tip name them, and the
        /// cap bounds the tip, as the old row cut did). Rows of one code are adjacent after the sort. A cut that counted rows would let four "No
        /// power" rows took four slots and pushed a low-span row off the band. A loose trail end takes no slot: the hub names it in the
        /// trail's own row, never in the band (hubRules.ts).</summary>
        private static void SortAndCut(List<HubProblem> rows)
        {
            for (int i = 1; i < rows.Count; i++)
            {
                HubProblem x = rows[i];
                int j = i - 1;
                while (j >= 0 && After(rows[j], x))
                {
                    rows[j + 1] = rows[j];
                    j--;
                }
                rows[j + 1] = x;
            }
            int slots = 0, inGroup = 0, kept = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                bool sameFold = i > 0 && rows[i].Code == rows[i - 1].Code && HubRules.IsFolded(rows[i].Code);
                inGroup = sameFold ? inGroup + 1 : 1;
                bool ownSlot = !sameFold && rows[i].Code != HubProblemCode.TrailLooseEnd;
                if (ownSlot && ++slots > HubRules.MaxBandRows)
                    break;
                if (inGroup <= HubRules.MaxBandRows)
                    rows[kept++] = rows[i];
            }
            rows.RemoveRange(kept, rows.Count - kept);
        }

        /// <summary>True when <paramref name="a"/> sorts strictly after <paramref name="b"/>.</summary>
        private static bool After(HubProblem a, HubProblem b)
        {
            if (a.Severity != b.Severity)
                return a.Severity < b.Severity;
            return a.Code > b.Code;
        }
    }
}
