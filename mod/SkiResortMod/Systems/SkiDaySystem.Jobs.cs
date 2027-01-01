// The Burst jobs of SkiDaySystem and their blittable structs: SiteJob, ResolveJob, ClaimJob, CensusJob, NearJob. SkiDaySystem.cs holds
// the system side (snapshot, scheduling, apply, logs, DUMP). Every demand, capacity, powder, confidence and gate rule is SkiDayRules'.
// Every time helper is SkiDayTiming's.
// Vanilla writes:
// - ClaimJob: Leisure.m_TargetAgent + m_LastPossibleFrame, one TripNeeded and the car-reserve queue
// - ResolveJob: the deadline pull (Leisure.m_LastPossibleFrame)
// No structural change, no command buffer (a pass holder's own plan: SkiDaySystem.Holders.cs, on the main thread).
// Burst rules: no managed type, string or exception. Every component read is a TryGetComponent / HasComponent / TryGetBuffer.
// A destroyed lodge or a gone citizen is a normal input: Release builds run without collection checks, so an unguarded lookup reads a
// dead chunk slot. Every index into a snapshot array is range-checked. One access mode per type per job. The jobs run on one chain.
// Engine notes: EngineNotes/SkiDaySystem.Jobs.md

using Colossal.Entities;   // ComponentLookup.TryGetEnabledComponent (the reserve job's own call, CitizenBehaviorSystem.cs:67)
using Game.Agents;
using Game.Buildings;
using Game.Citizens;
using Game.Common;
using Game.Companies;
using Game.Economy;
using Game.Events;
using Game.Simulation;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiDaySystem
    {
        /// <summary>One tracked ski day: the in-memory "citizen → claim" record, compacted every pass. Stores the sign, not an area
        /// index (indices change at a rebuild).
        /// State:
        /// - 0 on the way
        /// - 1 on site
        /// - 2 visit over and still inside (watched until the guest leaves the lodge, at most SkiDayTiming.ExitWatchFrames)
        /// - 3 expired and watched for a late arrival (at most SkiDayTiming.LateWatchFrames)
        /// - 4 followed after leaving the lodge for home, the map exit or with no trip purpose (at most SkiDayTiming.FollowWatchFrames)
        /// States 2, 3 and 4 are never in OnTheWay, OnSite, ActiveNow or the hub view. State 3 is always on: a late arrival feeds the
        /// trip time (the fit check's), never confidence. 2 and 4 are measure only, entered with Measurement diagnostics on
        /// (ResolveJob.Watch). Sequential layout, field order as written (148 bytes by the field sizes, 32,768 at the cap: 4.6 MiB).
        /// Measure fields are valid when Flags / FollowFlags say so (frames 0 otherwise). ClaimJob starts RemoveWhy, MoveReason, ExitAt at 255.</summary>
        internal struct SkiDayClaim
        {
            public Entity Citizen, Lodge, Sign, Origin;
            public uint ClaimFrame, Deadline, ArrivalFrame;
            public uint DepartFrame, RideFirstFrame, RideLastFrame, EndFrame, Near500Frame;   // Near500Frame 0 = never
            public uint MoveFrame;                     // first pass the walker moved off (no Divert{PathFailed}), 0 = not seen
            public uint ExitFrame, FollowRideFirst;    // the exit from the lodge. First pass seen riding while followed (0 = never)
            public float DistanceM, ClosestM;          // ClosestM: +∞ until a position was read
            public float2 LodgeXz;                     // the lodge's xz at the claim, NaN if it had none (never: SkiDayTargets)
            public ushort ClaimMinute, RidePasses;     // minute of the day at the claim. Passes seen in a vehicle
            public ushort WaitPasses, WaitNearPasses, FailPasses, FollowRidePasses;   // saturating: while followed, passes queued at a stop (of them within NearLodgeM of the lodge), with a failed path, riding
            public byte Class /*TravelClass*/, Kind /*GuestKind*/, State /*0..4, above*/, CarEnqueued;
            public byte Legs /*M3 SkiDayRules.Leg… bits*/, Kinds /*M3 SkiDayRules.Kind… bits*/, Flags /*ClaimFlag*/, Flags2 /*ClaimFlag2*/;
            public byte EndCause /*M2 SkiDayTiming.EndCause*/, TurnPurpose /*first non-Leisure TravelPurpose seen on the way*/,
                        GoneWhy /*F3 SkiDayTiming.GoneWhy*/, Place /*M1 SkiDayTiming.Place at the failure (state 3 keeps it)*/;
            public byte RemoveWhy /*Round M2 D4 SkiDayTiming.RemoveWhy at the visit end, 255 = not read*/,
                        EndLive /*Round M2 D4 bits: 1 work time now, 2 bedtime now, 4 not checked (0 = no visit end)*/,
                        MoveReason /*Round M2 D4 the household's Game.Agents.MoveAwayReason, 255 = none*/,
                        ExitAt /*Round M2 U16 SkiDayTiming.NoPurposeAt at a no-purpose exit, 255 = n/a*/;
            public byte Exit /*Round M2 D5 SkiDayTiming.ExitWay at the exit*/, FollowLegs /*Leg… bits while followed*/,
                        FollowKinds /*Kind… bits while followed*/, FollowFlags /*SkiDayTiming.FollowFlag…*/;
            public byte FollowResult /*SkiDayTiming.FollowResult when the follow ended*/, StillOutState /*SkiDayTiming.StillOut at the last look*/;
            public byte ArrivalCounter /*1.0.5: the leisure counter (0-15) at the arrival pass, the counter hold's value (SkiDayTiming.HoldCounter)*/,
                        OnRoadAtDeadline /*state 3: 1 = on the road the whole time until the deadline, a lesson on the trip time*/;
            // (the trip measure, SkiDayTripDay). Memory only. The claim sets FirstStopM NaN and Fare -1 (not seen).
            public uint WaitFirstFrame;   // first pass the walker waited at a stop on the way (state 0) before any ride, 0 = never
            public ushort OutWaitPasses;  // passes the walker waited at a stop on the way (state 0, every leg), saturating
            // (memory only): of OutWaitPasses, the passes before any ride, and the passes since the last ride (0 at each ride pass).
            // SkiDayTiming.TripPhasesOf books them as waits, not walks.
            public ushort WaitPassesBeforeRide, WaitPassesSinceRide;
            public byte Line;             // 1 = without a car to a lodge with a line stop near it (LineTripHours, LineConfidence)
            public byte Planned;          // 1 = a pass holder's plan for today (SkiPassDayRules)
            public float FirstStopM;     // straight line from the origin to the first stop (first wait) or to the first vehicle (first ride)
            public byte Bus, BusOut;      // the Ski Bus: BusLeg, and 1 = counted as set out
            public byte BusCar;           // CarGuest: he drives to the Ski Bus Station. None again when he sets out without a car
            public Entity BusStop;
            public int Fare;              // the first transit line's TransportLine.m_TicketPrice (FareOf), -1 = not read
        }

        /// <summary>SkiDayClaim.Flags bits (the values of SkiDayTiming.Flag…).</summary>
        private static class ClaimFlag
        {
            public const byte Departed = SkiDayTiming.FlagDeparted;                     // 1: left the origin (SkiDayTiming.DepartedNow)
            public const byte HeldAtHome = SkiDayTiming.FlagHeldAtHome;                 // 2: kept for the layout, never set (every queued car claim had left home at our first look)
            public const byte HeldEver = SkiDayTiming.FlagHeldEver;                     // 4: car held at some pass (queued car claims only)
            public const byte Rode = SkiDayTiming.FlagRode;                             // 8: seen in a vehicle
            public const byte PathFailedAtStart = SkiDayTiming.FlagPathFailedAtStart;   // 16: the walker carried Divert{PathFailed}
            public const byte DeadlineIsClosing = SkiDayTiming.FlagDeadlineIsClosing;   // 32: the claim's deadline is the lifts' closing
            public const byte LateArrived = SkiDayTiming.FlagLateArrived;               // 64: arrived during the late watch (state 3)
        }

        /// <summary>SkiDayClaim.Flags2 bits (the values of SkiDayTiming.Flag2…).</summary>
        private static class ClaimFlag2
        {
            public const byte TurnedBack = SkiDayTiming.Flag2TurnedBack;                // 1: a non-Leisure TravelPurpose away from the origin
            public const byte WalkerLost = SkiDayTiming.Flag2WalkerLost;                // 2: in no building with no live walker
            public const byte WalkerPathFailed = SkiDayTiming.Flag2WalkerPathFailed;    // 4: walker PathOwner Failed or Stuck (transient)
            public const byte VehiclePathFailed = SkiDayTiming.Flag2VehiclePathFailed;  // 8: lead vehicle PathOwner Failed or Stuck (transient)
            // Not markers: HasMarker reads only 1, 2, 4, 8.
            // 16 and 32 (SkiDayTiming.Flag2NeedOpen / Flag2NeedOpenBefore) are the household need bits ShiftNeed writes
            public const byte DeadlinePulled = SkiDayTiming.Flag2DeadlinePulled;        // 64: the deadline was pulled in (PullDeadline)
            public const byte GaveUpWait = SkiDayTiming.Flag2GaveUpWait;                // 128: the walker gave up waiting at a stop (the game's mark)
        }

        /// <summary>One ended ski day. ResolveJob writes it into the 40-slot ring m_Ring when its claim leaves the list. The timing depends
        /// on the outcome: Gone and Retargeted at once, Expired at the end of its late watch, an arrived guest at its exit or at the end of
        /// its follow. 108 bytes. Frames 0 when the step did not happen. Every measure field is copied from the claim.</summary>
        internal struct ClaimRecord
        {
            public Entity Citizen, Sign;
            public uint ClaimFrame, Deadline, DepartFrame, RideFirstFrame, RideLastFrame, ArrivalFrame, EndFrame, ExitFrame, Near500Frame;
            public uint MoveFrame /*Round M2 D1*/, FollowEndFrame /*Round M2 D5: the pass the follow ended, 0 = not followed*/,
                        FollowRideFirst /*Round M2 D5*/;
            public float DistanceM, ClosestM;
            public ushort ClaimMinute, RidePasses;
            public ushort WaitPasses, WaitNearPasses, FailPasses, FollowRidePasses;
            public byte Class, Kind, Outcome /*0 Arrived, 1 Gone, 2 Retargeted, 3 Expired*/, Place /*255 arrived*/, EndCause /*255 failed*/,
                        Exit /*SkiDayTiming.ExitWay, 255 failed*/, Legs, Kinds, Flags, Flags2, GoneWhy, TurnPurpose,
                        LateResult /*SkiDayTiming.LateResult, 255 = not an expired claim*/;
            public byte RemoveWhy, EndLive, MoveReason, ExitAt;                       // the claim's
            public byte FollowResult, FollowFlags, FollowLegs, FollowKinds, StillOutState;   // the claim's
        }

        /// <summary>A resident's ski-day arrival (Kind 0) or visit end (Kind 1, with the guest-scan verdict),
        /// for the ledger check (city-wide, residents only).</summary>
        internal struct ResidentNote
        {
            public Entity Citizen;
            public uint ArrivalFrame;
            public byte Kind /*0 arrival, 1 visit end*/, Verdict /*SkiDayTiming.ScanVerdict at a visit end*/;
        }

        /// <summary>Range-checked writes into the measure rows (Release builds run Burst without collection checks, so an index past
        /// a row would write into a neighbor's memory). Burst-callable.</summary>
        private static class MeasureWrite
        {
            public static void Bump(NativeArray<int> a, int i)
            {
                if ((uint)i < (uint)a.Length)
                    a[i]++;
            }

            /// <summary>Adds <paramref name="hours"/> at <paramref name="hoursIndex"/> and counts one sample at
            /// <paramref name="countIndex"/>. Nothing when either index is out of range.</summary>
            public static void AddHours(NativeArray<double> h, NativeArray<int> n, int countIndex, int hoursIndex, double hours)
            {
                if ((uint)hoursIndex >= (uint)h.Length || (uint)countIndex >= (uint)n.Length)
                    return;
                h[hoursIndex] += hours;
                n[countIndex]++;
            }

            /// <summary>Adds <paramref name="v"/> at <paramref name="i"/> (no count). Nothing when the index is out of range.</summary>
            public static void Add(NativeArray<double> h, int i, double v)
            {
                if ((uint)i < (uint)h.Length)
                    h[i] += v;
            }
        }

        /// <summary>ResolveJob measure row (m_ResolveMeasure, one row per area + the orphan row): block bases, literal so a reader
        /// can check them. cls = travel class 0..2, kind 0..1, o = outcome (0 gone, 1 retargeted, 2 expired), band =
        /// SkiDayRules.DistanceBand, mode = SkiDayRules.ArrivalMode. Every sizing site uses RM.Count. Nothing else moves.</summary>
        private static class RM
        {
            public const int Fail = 0;               // 108: ((o × 6 + place) × 3 + cls) × 2 + kind
            public const int FailMarker = 108;       // 15: marker × 3 + cls (failures)
            public const int ArrivedMarker = 123;    // 15: marker × 3 + cls (arrivals)
            public const int GoneWhy = 138;          // 54: (o × 9 + why) × 3 + cls, o 0 gone, 1 retargeted
            public const int FailClock = 192;        // 36: o × 12 + ClockBin
            public const int ExpiredBound = 228;     // 6: cls × 2 + (deadline is closing ? 1 : 0)
            public const int Closest = 234;          // 12: cls × 4 + ClosestBand (failures)
            public const int LateWatch = 246;        // 12: cls × 4 + LateResult
            public const int CarReserve = 258;       // 25: bucket × 5 + mode
            public const int PhaseN = 283;           // 39: phase × 3 + cls (counts, hours in RH)
            public const int ArrivalClock = 322;     // 12: ClockBin at arrival (on time)
            public const int EndCause = 334;         // 9: EndCause (counts, mean stay hours in RH.EndStay)
            public const int Exit = 343;             // 99: endCause × 11 + ExitWay
            public const int StayBin = 442;          // 18: cls × 6 + StayBin
            public const int ModeArrived = 460;      // 15: cls × 5 + MainMode
            public const int TransitKind = 475;      // 6: bit index of Kinds (arrivals)
            public const int ModeFailed = 481;       // 15: cls × 5 + MainMode (departed failures only)
            public const int NeverLeftFailed = 496;  // 3: cls (failures that never departed)
            public const int ArrivedBand = 499;      // 15: cls × 5 + band
            public const int FailedBand = 514;       // 15: cls × 5 + band
            public const int Scan = 529;             // 6: kind × 3 + ScanVerdict
            // 535..539: 5 unused slots (never bumped, never printed), reserved so the later bases do not move
            public const int DoorN = 540;            // 6: group × 3 + cls. Group 0 arrivals with a door sample, 1 departed failures that moved off (hours in RH.Door)
            public const int DoorUnseen = 546;       // 3: cls: arrivals that left earlier but whose walker was never seen moving off
            public const int NeverMovedFailed = 549; // 3: cls: departed failures that never moved off
            public const int LateClock = 552;        // 12: ClockBin at a late arrival (state 3, ArrivedLate)
            public const int RemoveWhy = 564;        // 20: kind × 10 + SkiDayTiming.RemoveWhy (counts, hours in RH.RemoveStay per why)
            public const int RemoveFast = 584;       // 20: kind × 10 + RemoveWhy, stays under SkiDayTiming.FastStayHours
            public const int LiveEnd = 604;          // 18: endCause × 2 + (0 work time now, 1 bedtime now)
            public const int LiveUnknown = 622;      // 1: visit ends whose clock checks could not run (no economy, time or population data)
            public const int NoPurposeAt = 623;      // 6: SkiDayTiming.NoPurposeAt
            public const int FollowResult = 629;     // 36: SkiDayTiming.FollowSlot(kind, result, placed)
            public const int FollowAtOnce = 665;     // 9: SkiDayTiming.AtOnceSlot(kind, result), placed at the first sample
            public const int FollowHomeMode = 674;   // 5: MainMode(FollowLegs) of Home, not placed
            public const int FollowStillOut = 679;   // 5: SkiDayTiming.StillOut at the watch's end
            public const int FollowHomeN = 684;      // 1: count for RH.FollowHomeH
            public const int FollowWaitN = 685;      // 1: count for RH.FollowWaitH
            public const int FollowWaitNearN = 686;  // 1: count for RH.FollowWaitNearH
            public const int FollowFailSeen = 687;   // 1: followed guests with a failed-path sample
            public const int FollowSkipped = 688;    // 1: not followed: the FollowCap was reached
            public const int SpeedLearn = 689;       // 15: cls × 5 + SpeedKind (0 arrival, 1 late arrival, 2 on the road longer than expected, 3 not longer than expected, 4 no information)
            // the trip measure (on-time arrivals; cell = cls × 5 + MainMode, SkiDayTiming.TripCellOf; hours in RH.Trip*):
            public const int TripN = 704;            // 15: arrivals of the cell
            public const int TripStopN = 719;        // 15: of them, with a first-stop distance
            public const int TripHeld = 734;         // 15: of them, Car class with a car held (parked at the claim, or reserved later)
            public const int TripFareN = 749;        // 15: of them, a transit fare read
            public const int TripWaited = 764;       // 15: of them, seen waiting at a stop before the first ride (no ride: any stop wait)
            public const int TripGaveUp = 779;       // 15: of them, the walker gave up waiting at a stop (ClaimFlag2.GaveUpWait)
            public const int Count = 794;
        }

        /// <summary>ResolveJob hour sums (m_ResolveHours, same rows as RM): phase × 3 + cls (counts in RM.PhaseN), then the mean-stay
        /// sums per EndCause (counts in RM.EndCause), then the blocks below.</summary>
        private static class RH
        {
            public const int EndStay = 39;           // 9: EndCause
            public const int Door = 48;              // 6: as RM.DoorN
            public const int RemoveStay = 54;        // 10: RemoveWhy. Mean divisor = residents + tourists of that why in RM.RemoveWhy
            public const int FollowHomeH = 64;       // 1: hours from the exit to home, not placed (count RM.FollowHomeN)
            public const int FollowWaitH = 65;       // 1: hours queued at a stop while followed (count RM.FollowWaitN)
            public const int FollowWaitNearH = 66;   // 1: of those hours, the ones within NearLodgeM of the lodge (count RM.FollowWaitNearN)
            // the trip measure (15 cells each, counts in RM.Trip*): SkiDayTiming.TripPhasesOf, the waits of every leg, meters, fares
            public const int TripWalkTo = 67;        // 15: walking before the first ride, all walking with no ride (count RM.TripN)
            public const int TripWait = 82;          // 15: stop waits before the first ride and after the last ride (count RM.TripN)
            public const int TripRide = 97;          // 15: first ride to the last ride, transfers included (count RM.TripN)
            public const int TripWalkFrom = 112;     // 15: last ride to the lodge, less the stop waits in it (count RM.TripN)
            public const int TripWaitAll = 127;      // 15: passes seen waiting at a stop on the way x the pass interval (count RM.TripN)
            public const int TripStopM = 142;        // 15: meters to the first stop or vehicle (count RM.TripStopN)
            public const int TripFare = 157;         // 15: the fares read (count RM.TripFareN)
            public const int Count = 172;
        }

        /// <summary>The kind index of RM.SpeedLearn (cls × Count + kind).</summary>
        private static class SpeedKind
        {
            public const int Arrival = 0, LateArrival = 1, BoundLonger = 2, BoundMet = 3, NoInformation = 4;
            public const int Count = 5;
        }

        /// <summary>ClaimJob measure row (m_ClaimMeasure, one row per area).</summary>
        private static class CM
        {
            public const int SentBand = 0;          // 15: cls × 5 + band
            public const int TooLateClosing = 15;   // 3: cls
            public const int TooLateOwn = 18;       // 3: cls
            public const int Budget = 21;           // SkiBudgetRules.Rows: the decisions by the guest's budget (SkiBudgetRules.Row)
            public const int Count = Budget + SkiBudgetRules.Rows;
        }

        /// <summary>One ski area of the snapshot, in CopySigns order.</summary>
        private struct AreaJob
        {
            public Entity Sign;
            public EntityRef SignRef;
            public int LodgeStart, LodgeCount, RunStart, RunCount, StationStart, StationCount, Attraction, RunsCounted;
            public byte ScoreKnown, WriteHeld, NightRunOpen;
            public double Efficiency, RunsCapacity, OpenShare, Powder;   // Powder NaN = unknown (0 in the formulas)
            public double DayClose;   // the closing hour without an open night run (SkiDaylightSystem.DayClose)
            public double SchoolFactor;   // SchoolRule.DemandFactorOf(Result.SchoolActive, SchoolRunCounted). 1 = none
            public double GroomFactor;    // SkiOperationsSystem.GroomDemandOf: what missed grooming costs in guests. 1 = nothing
            public double WordOfMouth;    // SeasonGoalSystem.WordOfMouth: the goals reached last season. 1 = none
            public double StarDraw;       // ResortStarRules.SkierDraw: the stars that count now. 1 = none
            public int Specialties;       // ResortStarSystem.SpecialtiesOf: what the area is known for, as bits. 0 = nothing
            // The area's own prices (SkiLiftTicketSystem.AreaPriceOf): its day ticket, its early pass price in force (the
            // destination fee's base, and what a pool pass is measured by once PriceLocked), and OnDefault = its plan in force is the Options default
            // (it honors pool passes).
            public int Ticket, PassEarly;
            public double Worth;       // what a day here is worth (AreaPrice.Worth): it stretches the price curve and the residents' cap
            public int PassTicket;     // the ticket the destination pass is judged against (AreaPrice.PassTicket)
            public byte OnDefault, PriceLocked;
            public int LiftPeople;   // the lift term in skiers a day (SkiDaySystem.LiftPeopleOf), -1 = ungated
            public double RushPowder;   // Powder when it is at the powder mark, else 0 (RushFactor reads it: 0 = no rush)
            public int FreeRoom;        // the full-day room minus a day's tourist guests, 0 = not known yet (SkiDayRules.FreeRoom)
            public int BeforeLoad;      // residents from before the load who are still on the way or here (CountBeforeLoadJob)
            public double DrawPart;     // the part of the extra draw this hill gets (1, or SkiDayRules.DrawStartPart at first after a load)
            public byte CutOff;         // 1 = avalanche debris on the sign's or a base station's road (SkiHazardSystem.CutOffArea)
            public double HolderShare;  // the part of the pass holders who want to ski today (SkiPassDayRules.Share), before the room
            public double HolderPeople; // the people in households whose pass is good here, -1 = not counted yet
            public int HoldersSent;     // of them, those who set out on a plan today, since a load
        }

        /// <summary>One active lodge of the snapshot (the sign itself excluded). Lodges of one area are contiguous.
        /// The main thread copies its tier's numbers.</summary>
        private struct LodgeJob
        {
            public Entity Lodge;
            public int Area;
            public int Capacity;          // SkiCatalog.Lodges[i].Capacity (skiers a day, A-frame 360)
            public int PriceTolerance;    // SkiCatalog.Lodges[i].PriceTolerance
            public byte NoRoadNeeded;     // 1 = LodgeSupplyRule.NoRoadNeeded (Hut, Summit, or off-road on a cat track chain: passes without a road, never a claim target)
            public byte IsDepot;          // 1 = a bus depot: after the area's lodges, Capacity 0, tolerance 0, LodgeIndex -1, CheckDepot's verdict
            public short LodgeIndex;      // SkiCatalog.Lodges index (logs and DUMP only)
            public byte Merged;           // 1 = a merged building (SkiMergedLodge): holds skiers, never a claim target, passes the leisure tag check
        }

        /// <summary>SiteJob's per-lodge result, aligned with the lodge list.</summary>
        private struct SiteOut
        {
            public float2 Xz;
            public float NearestRunOrStationM;   // +∞ without a position or a member
            public byte HasPosition;
        }

        /// <summary>ClaimJob's per-area result (step A values, step B counts, the first claim of the pass).</summary>
        private struct ClaimOut
        {
            public int Pool, PoolTourists, Sent, SentWalk, SentCar, SentNoCar, SentTourists, CarsEnqueued, SentOffDay, SentBus,
                       CapacityPeople, TargetLodges;   // SentBus: of Sent, those planned for the Ski Bus
            public int LineLodges, SentLine;   // the target lodges with a line stop near them, and of SentNoCar those sent to one
            public byte State /*AreaState*/, Limit /*SkiDayLimit*/, ClaimHours, HasFirst, FirstClass, FirstKind;
            public uint ClosingFrame;
            public double FirstChance;
            public float FirstDistM;
            public Entity FirstLodge;
            // Two sums. First: the chances of the decisions that entered the pool (mean = / Pool). Second: the chances the decisions refused as
            // too late to fit would have had here ("expected ski days lost").
            public double PoolChanceSum, TooLateChanceSum;
            // Step A's max PriceTolerance over passing lodges (the chance's price factor) and Σ Capacity over them (the lodge side of the
            // capacity, DUMP).
            public int PriceTolerance, LodgeCapacity;
            // 1.0.5 parking gate: the room without parking (carless guests: walk, bus, transit), the parking term (-1 = ungated), the car claims
            // sent past a full lot to another lodge in reach, and the car decisions refused because every lot in reach was full (last sighting).
            // ParkingRides: residents and tourists sent without their car because every lot in reach was full.
            public int CapacityCarless, ParkingPeople, ParkingRedirected, ParkingRefused, ParkingRides;
            public int TooLateLine;  // decisions refused for time on the way to a lodge with a line stop near it
            public int TooLong;      // decisions refused for time whose trip the best speed would make, no other area in time (SkiDayRules.MostTooLong)
            public int LiftPeople;   // the lift term (-1 = ungated), the hub's limit row reads it with Limit == Lifts
            public byte ParkingFull;   // 1.0.5: every gated pool of the area's target lodges had no room at this pass (measure)
            // the rolled decisions whose best area had a rush factor above 1 (a miss counted at its last sighting, as the pool), the claims
            // among them, and their chances with the rush and without it (the rush's share of the claims: SkiDays [rush]).
            public int RushDecisions, RushClaims;
            public double RushChanceSum, RushBaseSum;
            // The draw of this pass (SkiDayRules.Draw) and how many more residents may come with it (DrawPlaces, int.MaxValue without a draw).
            public double Draw;
            public int DrawPlaces;
            // The pass holders' own plans (SkiDaySystem.Holders.cs): the slice's households and people whose pass is good here, and what became of
            // the plans that ended in this pass. Dropped = not free any more at the hand-over, asked again.
            public double HolderHomes, HolderPeople;
            public int HolderPicked, HolderNotFree, HolderNoTrip, HolderNoRoom, HolderSent, HolderDropped;
        }

        /// <summary>ResolveJob's per-area outcome counters (one extra row for orphans).</summary>
        private struct ResolveOut
        {
            public int ArrivedBus;     // of the arrivals, those the Ski Bus brought
            public int ArrivedLine;    // of ArrivedNoCar, those whose lodge had a line stop near it at the claim
            public int ArrivedPlanned; // of the arrivals, the pass holders' own plans
            public int Residents;      // per-pass snapshot: of OnTheWay + OnSite, the residents (SkiDayRules.DrawPlaces)
            public int OutOfTime;      // of the pass's failures, those still on the way when the time ran out (ReachCause.OutOfTime)
            public int OnTheWay, OnSite, ArrivedWalk, ArrivedCar, ArrivedNoCar, ArrivedTourists, Gone,
                       Retargeted, RetargetedAtOrigin, Expired, Left, ArrivedNoLeisure;
            public double HoursWalk, HoursCar, HoursNoCar, FirstHours;
            public byte HasFirst, FirstClass, FirstKind;
            // Per-pass snapshots (not sums): on the way and not departed, on the way and in a vehicle this pass, state 2 (visit over, still
            // inside), state 3 (expired, watched). A claim that enters state 2, 3 or 4 in a pass is counted in that bucket the same pass.
            public int NotLeft, Riding, Leaving, Watching;
            // AtDoor, Following: per-pass snapshots (AtDoor: on the way with the walker standing at the door. Following: state 4). FollowSkipped,
            // Pulled: per-pass counts (FollowSkipped: exits not followed at the cap. Pulled: deadlines pulled in). PulledTo / PullReason: the
            // last pull of the pass (SkiDayTiming.Pull…).
            public int AtDoor, Following, FollowSkipped, Pulled;
            // 1.0.5 counter hold, per-pass counts: counters lowered to the arrival value, guests handed to VisitComplete (counter set to 15).
            public int Held, NeedMetHanded;
            public uint PulledTo;
            public byte PullReason;
        }

        /// <summary>NearJob's per-lodge result, aligned with the lodge list.
        /// Walkers = every counted walker within SkiDayTiming.NearLodgeM (walking = Walkers − Waiting − FailedPath − Hangaround).
        /// NotDrawn = of them Unspawned.
        /// Ours* = ski-day guests among them (OursWaitingFollowed: waiting, holding a state-4 claim).
        /// WaitN / WaitTimerSum / WaitTimerMax = Resident.m_Timer of the waiting ones (SkiDayTiming.WaitHoursOfTimer).
        /// StopCount / StopPoints = the game's WaitingPassengers.m_Count summed over the line stop points (one per line
        /// per stop. Taxi stands carry no Game.Routes.Position, so they are not seen) within the radius.
        /// NearestStopM = the nearest line stop point (+∞ when none).</summary>
        private struct NearOut
        {
            public int Walkers, Waiting, FailedPath, Hangaround, NotDrawn, Ours, OursWaiting, OursWaitingFollowed, OursFailed,
                       WaitN, WaitTimerMax, StopCount, StopPoints;
            public long WaitTimerSum;
            public float NearestStopM;
            public byte HasPosition;
        }

        /// <summary>An attraction outing Traveling to a snapshot sign or lodge (CensusJob list b).</summary>
        private struct TravelingOuting
        {
            public Entity Meeting, Target;
        }

        /// <summary>m_PassStats indices ("chunks, skipped LS slice, skipped CBS slice, citizens walked,
        /// Reject counts (9), fresh locals at home, fresh tourists in a hotel, fresh with a car, shopping need,
        /// tourists leaving today, claims, cap reached, walk ran"). Fresh / shopping / leaving count a decision once:
        /// on its last unskipped sighting (SkiDayTiming.IsLastSighting), or at its claim. They count only on a pass that
        /// walked (a closed, knobs-off or capped pass counts nothing for the slice whose last sighting it is).</summary>
        private static class Stat
        {
            public const int Chunks = 0, SkippedLeisure = 1, SkippedBehavior = 2, Walked = 3;
            public const int RejectBase = 4;   // + (int)SkiDayRules.Reject, 0..8 (4 = passed)
            public const int FreshLocals = 13, FreshTourists = 14, FreshWithCar = 15, ShoppingNeed = 16, LeavingToday = 17,
                             Claimed = 18, CapReached = 19, WalkRan = 20,
                             HoldersLooked = 22,   // people of pass households in the slice of step C
                             OutOfReach = 21;   // citizens at home or in a hotel beyond every open area's reach: skipped before any household read (not in Walked)
            public const int Count = 24;
        }

        /// <summary>m_Census indices (the DUMP's tourists line).</summary>
        private static class Census
        {
            public const int Parties = 0, People = 1, AtEdge = 2, Hotel = 3, InHotel = 4, OtherLodging = 5, NoHotel = 6,
                             OutingUsed = 7, WithCar = 8, LodgingSeekers = 9, MovingAway = 10, Ran = 11;
            public const int Count = 12;
        }

        /// <summary>Occupant kinds, m_Occupants[lodge × Kinds + kind] (first match in this order).</summary>
        private static class Occupant
        {
            public const int Worker = 0, ResidentOnLeisure = 1, TouristOnLeisure = 2, OutingMember = 3, Other = 4;
            public const int Kinds = 5;
        }

        /// <summary>Per lodge: does a passenger line really serve a stop near it (SkiDayRules.LineServes, LineStopNear)?</summary>
        [BurstCompile]
        private struct LineStopJob : IJob
        {
            [ReadOnly] public NativeList<ArchetypeChunk> Chunks;   // the stops of all passenger lines (m_LineStopQuery)
            [ReadOnly] public ComponentTypeHandle<Game.Routes.Position> PositionType;
            [ReadOnly] public ComponentTypeHandle<Game.Routes.Connected> ConnectedType;
            [ReadOnly] public ComponentTypeHandle<Owner> OwnerType;
            [ReadOnly] public ComponentLookup<Game.Routes.TransportLine> Lines;
            [ReadOnly] public BufferLookup<Game.Routes.RouteSegment> Segments;
            [ReadOnly] public ComponentLookup<Game.Routes.RouteInfo> Infos;
            [ReadOnly] public BufferLookup<Game.Routes.RouteVehicle> Vehicles;
            [ReadOnly] public ComponentLookup<Game.Routes.TransportStop> Stops;
            [ReadOnly] public NativeArray<LodgeJob> Lodges;
            [ReadOnly] public NativeArray<SiteOut> Sites;
            public NativeArray<byte> Out;   // aligned with Lodges, 1 = a served stop within SkiDayRules.LineStopM
            [ReadOnly] public NativeArray<Entity> Closed;   // the lodges closed now (off-season, switched off): only the pass sale asks for them
            [ReadOnly] public ComponentLookup<Game.Objects.Transform> Transforms;
            public NativeArray<byte> ClosedOut;             // aligned with Closed

            public void Execute()
            {
                int n = math.min(Out.Length, math.min(Lodges.Length, Sites.Length));
                for (int li = 0; li < Out.Length; li++)
                    Out[li] = 0;
                int closed = math.min(Closed.Length, ClosedOut.Length);
                var closedXz = new NativeArray<float2>(closed, Allocator.Temp);
                for (int k = 0; k < closed; k++)
                {
                    ClosedOut[k] = 0;
                    closedXz[k] = Transforms.TryGetComponent(Closed[k], out Game.Objects.Transform t) ? t.m_Position.xz : new float2(float.NaN, float.NaN);
                }
                for (int c = 0; c < Chunks.Length; c++)
                {
                    NativeArray<Game.Routes.Position> positions = Chunks[c].GetNativeArray(ref PositionType);
                    NativeArray<Game.Routes.Connected> connected = Chunks[c].GetNativeArray(ref ConnectedType);
                    NativeArray<Owner> owners = Chunks[c].GetNativeArray(ref OwnerType);
                    for (int i = 0; i < positions.Length; i++)
                    {
                        float2 stop = positions[i].m_Position.xz;
                        int served = -1;   // the line is looked at once, and only for a stop near a lodge
                        for (int li = 0; li < n; li++)
                        {
                            if (Out[li] != 0 || Lodges[li].IsDepot != 0 || Sites[li].HasPosition == 0 ||
                                !SkiDayRules.LineStopNear(SkiDayRules.DistanceXZ(stop, Sites[li].Xz)))
                                continue;
                            if (served < 0)
                                served = Served(owners[i].m_Owner, connected[i].m_Connected) ? 1 : 0;
                            if (served == 0)
                                break;
                            Out[li] = 1;
                        }
                        for (int k = 0; k < closed && served != 0; k++)
                        {
                            if (ClosedOut[k] != 0 || !SkiDayRules.LineStopNear(SkiDayRules.DistanceXZ(stop, closedXz[k])))
                                continue;
                            if (served < 0)
                                served = Served(owners[i].m_Owner, connected[i].m_Connected) ? 1 : 0;
                            if (served != 0)
                                ClosedOut[k] = 1;
                        }
                    }
                }
                closedXz.Dispose();
            }

            /// <summary>SkiDayRules.LineServes from the line's own data. By day: TransportLineSystem.RefreshLineSegments writes InactiveDay into every
            /// segment of a line that is switched off, runs at night only or has all its stations closed. A stop of a closed station has no
            /// StopFlags.Active (TransportStopSystem). A segment without a path has no length: nobody can ride it, and no vehicle gets around.</summary>
            private bool Served(Entity line, Entity stop)
            {
                if (!Lines.TryGetComponent(line, out Game.Routes.TransportLine transport) || !Segments.TryGetBuffer(line, out DynamicBuffer<Game.Routes.RouteSegment> segments))
                    return false;
                bool open = Stops.TryGetComponent(stop, out Game.Routes.TransportStop state) && (state.m_Flags & Game.Routes.StopFlags.Active) != 0;
                bool byDay = segments.Length > 0, whole = true;
                for (int s = 0; s < segments.Length && open && byDay && whole; s++)
                {
                    bool known = Infos.TryGetComponent(segments[s].m_Segment, out Game.Routes.RouteInfo info);
                    byDay = known && (info.m_Flags & Game.Routes.RouteInfoFlags.InactiveDay) == 0;
                    whole = info.m_Distance > 0f && info.m_Duration > 0f;
                }
                int vehicles = Vehicles.TryGetBuffer(line, out DynamicBuffer<Game.Routes.RouteVehicle> running) ? running.Length : 0;
                return SkiDayRules.LineServes(open, byDay, whole, vehicles, (transport.m_Flags & Game.Routes.TransportLineFlags.NotEnoughVehicles) != 0);
            }
        }

        /// <summary>Per lodge: position and the distance to the nearest run outline or lift station of its own ski
        /// area. A run's box distance is never larger than its polygon distance, so a run whose box is not
        /// nearer than the current nearest is skipped exactly. A run without a Node buffer (k &lt; 3) uses its box.</summary>
        [BurstCompile]
        private struct SiteJob : IJob
        {
            [ReadOnly] public ComponentLookup<Game.Objects.Transform> Transforms;
            [ReadOnly] public ComponentLookup<Game.Areas.Geometry> Geometries;
            [ReadOnly] public BufferLookup<Game.Areas.Node> Nodes;
            [ReadOnly] public NativeArray<AreaJob> Areas;
            [ReadOnly] public NativeArray<LodgeJob> Lodges;
            [ReadOnly] public NativeArray<Entity> Runs;
            [ReadOnly] public NativeArray<int2> RunRings;      // aligned with Runs: a trail's ring span in RingPoints (T2c), count 0 for an area
            [ReadOnly] public NativeArray<float2> RingPoints;
            [ReadOnly] public NativeArray<Entity> Stations;
            public NativeArray<SiteOut> Out;   // aligned with Lodges

            public void Execute()
            {
                int n = math.min(Lodges.Length, Out.Length);
                for (int li = 0; li < n; li++)
                {
                    LodgeJob lj = Lodges[li];
                    SiteOut so = new SiteOut { NearestRunOrStationM = float.PositiveInfinity };
                    if (Transforms.TryGetComponent(lj.Lodge, out Game.Objects.Transform t) && lj.Area >= 0 && lj.Area < Areas.Length)
                    {
                        so.HasPosition = 1;
                        so.Xz = t.m_Position.xz;
                        so.NearestRunOrStationM = Nearest(Areas[lj.Area], so.Xz);
                    }
                    Out[li] = so;
                }
            }

            /// <summary>A trail ring's distance (0 inside, else the nearest edge): the same even-odd and edge rule as an area outline.</summary>
            private float RingDistance(int2 span, float2 p)
            {
                int k = span.y, s0 = span.x;
                if (s0 < 0 || s0 + k > RingPoints.Length)
                    return float.PositiveInfinity;
                bool inside = false;
                float edge = float.PositiveInfinity;
                for (int i = 0; i < k; i++)
                {
                    float2 a = RingPoints[s0 + i];
                    float2 b = RingPoints[s0 + (i + 1 < k ? i + 1 : 0)];
                    if (SkiDayRules.CrossesRayXZ(p, a, b))
                        inside = !inside;
                    edge = SkiDayRules.NearestOf(edge, SkiDayRules.DistanceToSegmentXZ(p, a, b));
                }
                return inside ? 0f : edge;
            }

            private float Nearest(AreaJob aj, float2 p)
            {
                float nearest = float.PositiveInfinity;
                int runEnd = math.min(aj.RunStart + aj.RunCount, Runs.Length);
                for (int r = math.max(0, aj.RunStart); r < runEnd; r++)
                {
                    Entity run = Runs[r];
                    if (!Geometries.TryGetComponent(run, out Game.Areas.Geometry g))
                    {
                        if (r < RunRings.Length && RunRings[r].y >= 3)
                            nearest = SkiDayRules.NearestOf(nearest, RingDistance(RunRings[r], p));   // a trail (T2c)
                        continue;
                    }
                    float box = SkiDayRules.DistanceToBoundsXZ(p, g.m_Bounds.min.xz, g.m_Bounds.max.xz);
                    if (box >= nearest)
                        continue;   // exact: the box is never farther than the polygon
                    float d = box;
                    if (Nodes.TryGetBuffer(run, out DynamicBuffer<Game.Areas.Node> nb) && nb.Length >= 3)
                    {
                        // The run's outline (closed polygon, xz, float2.y = world z): even-odd inside test and the
                        // nearest edge.
                        int k = nb.Length;
                        bool inside = false;
                        float edge = float.PositiveInfinity;
                        for (int i = 0; i < k; i++)
                        {
                            float2 a = nb[i].m_Position.xz;
                            float2 b = nb[i + 1 < k ? i + 1 : 0].m_Position.xz;
                            if (SkiDayRules.CrossesRayXZ(p, a, b))
                                inside = !inside;
                            edge = SkiDayRules.NearestOf(edge, SkiDayRules.DistanceToSegmentXZ(p, a, b));
                        }
                        d = inside ? 0f : edge;
                    }
                    nearest = SkiDayRules.NearestOf(nearest, d);
                }
                int stationEnd = math.min(aj.StationStart + aj.StationCount, Stations.Length);
                for (int s = math.max(0, aj.StationStart); s < stationEnd; s++)
                {
                    if (Transforms.TryGetComponent(Stations[s], out Game.Objects.Transform st))
                        nearest = SkiDayRules.NearestOf(nearest, SkiDayRules.DistanceXZ(p, st.m_Position.xz));
                }
                return nearest;
            }
        }

        /// <summary>Every tracked claim, every pass: outcome, counters, learning, compaction. Then the claims on the way + on site per
        /// area (ActiveNow, the room count). Every index checked.
        /// Per claim, in this order:
        /// 1. Gone first (the citizen entity no longer exists or is being deleted).
        /// 2. A state-2 claim goes to Exit and nothing else.
        /// 3. A state-4 claim goes to Follow and nothing else.
        /// 4. A state-0 or state-3 claim that is not gone is sampled (Sample).
        /// 5. A state-3 claim goes to the late check and nothing else.
        /// 6. Then Resolve and the outcome switch, plus the measure rows, the ring of ended ski days and the resident notes.
        /// The learning and every count the hub or a guest rule reads ignore states 2, 3 and 4. After the switch comes the deadline pull for a
        /// guest on site or arriving: the job's one write to vanilla state.</summary>
        [BurstCompile]
        private struct ResolveJob : IJob
        {
            // Read-write: the deadline pull writes Leisure.m_LastPossibleFrame of the claim's own citizen. It is the only RW lookup in the job
            // (engine notes).
            public ComponentLookup<Leisure> Leisures;
            [ReadOnly] public NativeParallelHashMap<Entity, Entity> Custody;   // day skiers in lift custody -> their lodge (= at it)
            [ReadOnly] public ComponentLookup<CurrentBuilding> CurrentBuildings;
            [ReadOnly] public NativeParallelHashMap<Entity, int> AreaOfSign;
            [ReadOnly] public NativeParallelHashMap<Entity, int> LodgeIndex;
            // Read-only lookups, every read a TryGet / Has. Types are fully qualified (Game.Prefabs and Game.Vehicles both have Taxi and
            // PublicTransport).
            // Read-write since 1.0.5: the counter hold writes Citizen.m_LeisureData of the claim's own citizen on site (SkiDayTiming.HoldCounter).
            public ComponentLookup<Citizen> Citizens;
            [ReadOnly] public ComponentLookup<Deleted> Deleteds;
            [ReadOnly] public ComponentLookup<CarKeeper> CarKeepers;   // enableable: TryGetEnabledComponent (the reserve job's read)
            [ReadOnly] public ComponentLookup<Game.Vehicles.PersonalCar> PersonalCars;
            [ReadOnly] public ComponentLookup<Game.Objects.Transform> Transforms;
            [ReadOnly] public ComponentLookup<MovingAway> MovingAways;
            [ReadOnly] public ComponentLookup<TravelPurpose> TravelPurposes;
            [ReadOnly] public ComponentLookup<Game.Citizens.CurrentTransport> CurrentTransports;
            [ReadOnly] public ComponentLookup<Game.Creatures.CurrentVehicle> CurrentVehicles;
            [ReadOnly] public ComponentLookup<Game.Creatures.Divert> Diverts;
            [ReadOnly] public ComponentLookup<Game.Pathfind.PathOwner> PathOwners;
            [ReadOnly] public ComponentLookup<Game.Prefabs.PrefabRef> PrefabRefs;
            [ReadOnly] public ComponentLookup<Game.Vehicles.Controller> Controllers;
            [ReadOnly] public ComponentLookup<Game.Vehicles.Bicycle> Bicycles;
            [ReadOnly] public ComponentLookup<Game.Vehicles.Taxi> Taxis;
            [ReadOnly] public ComponentLookup<Game.Vehicles.PublicTransport> PublicTransports;
            [ReadOnly] public ComponentLookup<Game.Prefabs.PublicTransportVehicleData> TransportVehicleDatas;
            [ReadOnly] public ComponentLookup<Game.Routes.CurrentRoute> CurrentRoutes;     // the fare (FareOf)
            [ReadOnly] public ComponentLookup<Game.Routes.TransportLine> TransportLines;   // the fare (FareOf)
            [ReadOnly] public ComponentLookup<HealthProblem> HealthProblems;
            [ReadOnly] public ComponentLookup<HouseholdMember> HouseholdMembers;
            [ReadOnly] public ComponentLookup<Game.Companies.ResourceBuyer> ResourceBuyers;
            [ReadOnly] public BufferLookup<TripNeeded> TripNeededs;   // RO here. ClaimJob's RW type handle runs after this job
            // Read-only inputs (every read a TryGet / Has). Areas: the same m_Areas snapshot ClaimJob gets this pass (the deadline pull
            // reads ScoreKnown, WriteHeld, RunsCounted, NightRunOpen). Workers … Populations, Economy, TimeData, PopulationEntity,
            // LiveKnown: the clock checks and traces (LiveKnown 0 = the economy, time or population singleton is missing: "not checked").
            // Residents, OutsideConnections, FollowingLast, FollowCap: the follow (FollowingLast = last pass's state-4 total). TripKnobs:
            // the bounds of the learned trip time.
            [ReadOnly] public NativeArray<AreaJob> Areas;
            [ReadOnly] public ComponentLookup<Worker> Workers;
            [ReadOnly] public ComponentLookup<Game.Citizens.Student> Students;   // qualified: Game.Buildings has Student too
            [ReadOnly] public ComponentLookup<HouseholdNeed> HouseholdNeeds;
            [ReadOnly] public ComponentLookup<Building> Buildings;
            [ReadOnly] public ComponentLookup<Destroyed> Destroyeds;   // a destroyed venue is off (DestroyedRules.VenueOff)
            [ReadOnly] public ComponentLookup<Game.Objects.OutsideConnection> OutsideConnections;
            [ReadOnly] public ComponentLookup<Game.City.Population> Populations;
            [ReadOnly] public ComponentLookup<Game.Creatures.Resident> Residents;
            public Entity PopulationEntity;
            public byte LiveKnown;
            public int FollowingLast, FollowCap;
            // 1 = Options > Diagnostics > Measurement diagnostics on: claims may enter the measure-only states 2 and 4. 0: a visited day ends
            // at the visit end (no exit watch, no follow). The late watch of an expired claim (state 3) runs either way: the trip time learns from it.
            public byte Watch;
            public SkiDayRules.TripKnobs TripKnobs;
            // LeisureConfigData.m_LeisureCounterSeekThreshold (game 1.7.0f1, prefab 13; 0 = unknown, read as 13): the counter hold's mapping
            // of the arrival counter onto 1.6's decision range (SkiDayTiming.NeedMetFrames).
            public int SeekThreshold;
            public NativeList<SkiDayClaim> Claims;
            public NativeArray<SkiDayRules.ClassTrack> Tracks;   // areas × 3
            public NativeArray<ResolveOut> Out;                  // areas + 1: the last row is the orphan row
            public NativeArray<int> ActiveNow;                   // areas
            public NativeArray<int> LodgeCarFails;               // lodges (this pass)
            // Writable outputs (the only ones besides the above):
            // - measure rows (zeroed here)
            // - the ring of ended ski days and its state ([0] next slot, [1] records this load, cleared at load)
            // - resident notes (the system clears them before scheduling)
            public NativeArray<int> Measure;                     // (areas + 1) × RM.Count
            public NativeArray<double> Hours;                    // (areas + 1) × RH.Count
            public NativeArray<ClaimRecord> Ring;                // Tuning.RingSize
            public NativeArray<int> RingState;                   // 2
            public NativeList<ResidentNote> Notes;
            public uint Now;
            public float TimeOfDay;                              // TimeSystem.normalizedTime (as ClaimJob gets it)
            public byte ScanKnown;                               // the guest counter is armed and has scanned this load
            public uint ScanFrame, ScanInterval, PassInterval;   // its last leisure scan, its scan interval, ours
            // Vanilla structs held by value go last: a game patch that resizes one shifts only these two.
            public Game.Prefabs.EconomyParameterData Economy;
            public TimeData TimeData;

            /// <summary>No measure row (the measure arrays are smaller than one row): every index built on it is negative
            /// and MeasureWrite skips it.</summary>
            private const int NoRow = int.MinValue / 2;

            public void Execute()
            {
                for (int i = 0; i < Out.Length; i++)
                    Out[i] = default;
                for (int i = 0; i < ActiveNow.Length; i++)
                    ActiveNow[i] = 0;
                for (int i = 0; i < LodgeCarFails.Length; i++)
                    LodgeCarFails[i] = 0;
                for (int i = 0; i < Measure.Length; i++)
                    Measure[i] = 0;
                for (int i = 0; i < Hours.Length; i++)
                    Hours[i] = 0.0;
                if (Out.Length == 0)
                    return;   // never: the system always sizes the orphan row
                // the guests on the road longer than expected, added up new each pass (SkiDayRules.CountOnRoad)
                // Two sums per track: the plain trips, and those to a lodge with a line stop near it
                var road = new NativeArray<SkiDayRules.TripSums>(Tracks.Length * 2, Allocator.Temp);
                int orphan = Out.Length - 1;
                int measureRows = Measure.Length / RM.Count, hourRows = Hours.Length / RH.Count;

                int w = 0;
                int started = 0;   // follows begun this pass (FollowingLast + started stays under FollowCap)
                for (int i = 0; i < Claims.Length; i++)
                {
                    SkiDayClaim c = Claims[i];
                    int a = AreaOfSign.TryGetValue(c.Sign, out int ai) && ai >= 0 && ai < orphan ? ai : -1;   // −1 → orphan
                    int ti = SkiDayTiming.TrackIndex(a, c.Class);
                    if (ti >= Tracks.Length || c.Bus != 0)
                        ti = -1;   // a coach's timetable says nothing about the city's own ways
                    int r = a >= 0 ? a : orphan;   // outcome counters only
                    int mb = measureRows > 0 ? math.min(r, measureRows - 1) * RM.Count : NoRow;
                    int hb = hourRows > 0 ? math.min(r, hourRows - 1) * RH.Count : NoRow;
                    int cls = math.min((int)c.Class, 2), kind = math.min((int)c.Kind, 1);

                    bool gone = !Citizens.HasComponent(c.Citizen) || Deleteds.HasComponent(c.Citizen);
                    bool hasL = Leisures.TryGetComponent(c.Citizen, out Leisure l);
                    bool hasCb = CurrentBuildings.TryGetComponent(c.Citizen, out CurrentBuilding cb);
                    // The stop is no place to ski: only the lodge counts as arrived.
                    bool at = c.Bus != BusLeg.ToStop && (hasCb && cb.m_CurrentBuilding == c.Lodge) ||
                              (Custody.TryGetValue(c.Citizen, out Entity custodyLodge) && custodyLodge == c.Lodge);
                    bool inBuilding = hasCb && cb.m_CurrentBuilding != Entity.Null;
                    bool atOrigin = inBuilding && cb.m_CurrentBuilding == c.Origin;
                    Entity building = inBuilding ? cb.m_CurrentBuilding : Entity.Null;   // exit place and follow
                    bool hasTp = TravelPurposes.TryGetComponent(c.Citizen, out TravelPurpose tp);
                    byte purpose = hasTp ? (byte)tp.m_Purpose : (byte)0;
                    ResolveOut ro = Out[r];

                    if (c.ClaimFrame == Now)
                    {
                        // A plan handed over in this frame (HandPlans): its Leisure and trip play back after this pass. It takes its room now.
                        ro.OnTheWay++;
                        ro.Residents += kind == (int)SkiDayRules.GuestKind.Resident ? 1 : 0;
                        ro.NotLeft++;
                        Out[r] = ro;
                        Claims[w++] = c;
                        continue;
                    }
                    if (c.State == 2)
                    {
                        // Exit watch: the visit is over. Is the guest out of the lodge yet? 0 keep watching, 1 recorded and dropped, 2 now followed
                        // (state 4, kept).
                        byte x = Exit(ref c, ref ro, ref started, mb, hb, cls, gone, at, inBuilding, building, atOrigin, hasTp, purpose);
                        if (x == 1)
                        {
                            Out[r] = ro;
                            continue;   // recorded and dropped
                        }
                        if (x == 2)
                            ro.Following++;
                        else
                            ro.Leaving++;
                        Out[r] = ro;
                        Claims[w++] = c;
                        continue;
                    }
                    if (c.State == 4)
                    {
                        // Followed after leaving the lodge (measure only, the ring record is written at its end).
                        if (Follow(ref c, mb, hb, false, gone, inBuilding, building, at, atOrigin))
                        {
                            Out[r] = ro;
                            continue;   // recorded and dropped
                        }
                        ro.Following++;
                        Out[r] = ro;
                        Claims[w++] = c;
                        continue;
                    }
                    bool riding = false, atDoor = false;   // atDoor: false unless Sample says so
                    if (!gone && (c.State == 0 || c.State == 3))
                        riding = Sample(ref c, mb, hb, cls, inBuilding, atOrigin, at, hasTp, purpose, out atDoor);   // never for a gone citizen
                    if (c.State == 3)
                    {
                        // Late watch: an expired claim. Confidence booked it at the expiry. A late arrival's clock bin and the lesson on the trip
                        // time (exact or a bound) come BEFORE the record and the `continue`.
                        if (SkiDayTiming.TryLate(gone, at, hasL, hasL ? l.m_LastPossibleFrame : 0u, c.Deadline, Now, out SkiDayTiming.LateResult late))
                        {
                            MeasureWrite.Bump(Measure, mb + RM.LateWatch + cls * SkiDayTiming.LateResultCount + (int)late);
                            if (late == SkiDayTiming.LateResult.ArrivedLate)
                            {
                                c.Flags |= ClaimFlag.LateArrived;
                                c.ArrivalFrame = Now;
                                MeasureWrite.Bump(Measure, mb + RM.LateClock + SkiDayTiming.ClockBin(TimeOfDay));
                            }
                            if (ti >= 0)
                            {
                                // The place is read NOW, as FailureEvidence reads it at its failure. c.Place is
                                // the expiry's place, up to LateWatchFrames earlier. A GaveUp guest is in a building by
                                // construction (CitizenBehaviorSystem removes or replaces Leisure only for a citizen in a
                                // building with a Transform, CitizenBehaviorSystem.cs:651-659 (1.6.2 :675-684)). So it reads
                                // "no information".
                                SkiDayTiming.Place lateAt = SkiDayTiming.PlaceOf(gone, inBuilding, atOrigin, at, (c.Flags & ClaimFlag.Departed) != 0);
                                LearnAtLateEnd(ti, mb, cls, c, late, lateAt);
                            }
                            Record(c, 3, c.Place, 255, Now, (byte)late);
                            Out[r] = ro;
                            continue;   // dropped
                        }
                        ro.Watching++;
                        if (ti >= 0 && c.OnRoadAtDeadline != 0)
                            CountOnRoad(road, ti, c, c.Deadline);   // many turn home at the deadline, so the hours stop there
                        Out[r] = ro;
                        Claims[w++] = c;
                        continue;
                    }

                    bool leisureAtLodge = hasL && l.m_TargetAgent == c.Lodge;
                    SkiDayTiming.ClaimOutcome o = SkiDayTiming.Resolve(c.State == 1, hasL, leisureAtLodge, at, Now, c.Deadline);
                    bool keep = false, failure = false;
                    int failO = -1;   // the failure's outcome index (0 gone, 1 retargeted, 2 expired)
                    switch (o)
                    {
                        case SkiDayTiming.ClaimOutcome.OnTheWay:
                            keep = true;
                            ro.OnTheWay++;
                            ro.Residents += kind == (int)SkiDayRules.GuestKind.Resident ? 1 : 0;
                            if ((c.Flags & ClaimFlag.Departed) == 0)
                                ro.NotLeft++;
                            if (riding)
                                ro.Riding++;
                            if (atDoor)
                                ro.AtDoor++;
                            if (ti >= 0 && (c.Flags & ClaimFlag.Departed) != 0 && (c.Flags2 & ClaimFlag2.TurnedBack) == 0)
                                CountOnRoad(road, ti, c, Now);
                            c.Flags2 = SkiDayTiming.ShiftNeed(c.Flags2, NeedOpenNow(c.Citizen));   // need register
                            break;
                        case SkiDayTiming.ClaimOutcome.Arrived:
                            keep = true;
                            c.State = 1;
                            ro.OnSite++;
                            ro.Residents += kind == (int)SkiDayRules.GuestKind.Resident ? 1 : 0;
                            BookArrival(ref c, ref ro, ti, mb, hb, cls);
                            c.ArrivalCounter = (byte)(Citizens.TryGetComponent(c.Citizen, out Citizen za) ? za.GetLeisureCounter() : 0);
                            c.Flags2 = SkiDayTiming.ShiftNeed(c.Flags2, NeedOpenNow(c.Citizen));   // need register
                            break;
                        case SkiDayTiming.ClaimOutcome.OnSite:
                            keep = true;
                            ro.OnSite++;
                            ro.Residents += kind == (int)SkiDayRules.GuestKind.Resident ? 1 : 0;
                            c.Flags2 = SkiDayTiming.ShiftNeed(c.Flags2, NeedOpenNow(c.Citizen));   // need register
                            break;
                        case SkiDayTiming.ClaimOutcome.Left:
                        {
                            ro.Left++;   // a finished day, not an outcome
                            // Why the visit ended. Then the exit at once (a guest already outside) or state 2. A guest already outside for home, the map
                            // exit or with no trip purpose is followed (state 4).
                            byte x = VisitEnd(ref c, ref ro, ref started, mb, hb, cls, kind, gone, hasL, leisureAtLodge, at, inBuilding,
                                              building, atOrigin, hasTp, purpose, false);
                            if (x == 0)
                            {
                                c.State = 2;
                                keep = true;
                                ro.Leaving++;   // counted in its new bucket this pass
                            }
                            else if (x == 2)
                            {
                                keep = true;
                                ro.Following++;
                            }
                            break;
                        }
                        case SkiDayTiming.ClaimOutcome.Gone:
                            if (SkiDayTiming.ArrivedThenRemoved(o, gone, at))
                            {
                                // In the lodge with the outing gone within one pass: an arrival (learning included) whose visit ended at once. Not a failure:
                                // no ro.Gone, no RecordOutcome(false), no LodgeCarFails. Not on the hill: no ro.OnSite, no ActiveNow. No GoneWhy: the "why" is
                                // RemoveWhyNow's in VisitEnd. ArrivedNoLeisure counts only these (!gone) cases: a deleted citizen in the lodge stays a
                                // failure, place "deleted".
                                ro.ArrivedNoLeisure++;
                                ro.Left++;   // a finished day, as the Left case
                                c.State = 1;
                                BookArrival(ref c, ref ro, ti, mb, hb, cls);
                                byte x = VisitEnd(ref c, ref ro, ref started, mb, hb, cls, kind, gone, false, false, at, inBuilding,
                                                  building, atOrigin, hasTp, purpose, true);
                                if (x == 0)
                                {
                                    c.State = 2;   // the normal exit watch follows the guest out
                                    keep = true;
                                    ro.Leaving++;
                                }
                                else if (x == 2)
                                {
                                    keep = true;
                                    ro.Following++;
                                }
                                break;
                            }
                            failure = true;
                            failO = 0;
                            ro.Gone++;
                            Failure(ref c, mb, hb, cls, kind, 0, gone, inBuilding, atOrigin, at, hasTp, purpose);
                            break;
                        case SkiDayTiming.ClaimOutcome.Retargeted:
                            failure = true;
                            failO = 1;
                            ro.Retargeted++;
                            if (hasCb && cb.m_CurrentBuilding == c.Origin)
                                ro.RetargetedAtOrigin++;
                            Failure(ref c, mb, hb, cls, kind, 1, gone, inBuilding, atOrigin, at, hasTp, purpose);
                            break;
                        default:   // Expired
                            failure = true;
                            failO = 2;
                            ro.Expired++;
                            Failure(ref c, mb, hb, cls, kind, 2, gone, inBuilding, atOrigin, at, hasTp, purpose);
                            c.State = 3;   // watched for a late arrival: the trip time learns from it (the ring record is written at its end)
                            keep = true;
                            ro.Watching++;   // counted in its new bucket this pass
                            break;
                    }

                    // The deadline pull, the job's one write to vanilla state.
                    // Take a guest on site, or arriving this pass (an on-the-way guest is pulled at the pass it arrives), at a hill that closed early.
                    // The guest leaves at the new closing, at least OnSiteGraceFrames from now.
                    // The pull writes the field ClaimJob wrote at the claim (LeisureSystem.cs:398-405, 1.6.2 :392-399). It lowers the value only
                    // (PullDeadline), and only while our value is still in place (vanilla writes m_LastPossibleFrame only at Leisure creation,
                    // CitizenBehaviorSystem.cs:494, 1.6.2 :493).
                    // LeisureSystem then ends the visit at the new deadline (LeisureSystem.cs:314-317, 1.6.2 :308-311) and Left
                    // reads "lifts closing" (DeadlineIsClosing set). c.Deadline moves with the field, so c.Deadline == m_LastPossibleFrame
                    // holds. Accepted: BookArrival ran before the pull, so the hours left at an arrival pulled in the same pass are recorded
                    // against the old deadline. A write lost for any reason is retried next pass (idempotent).
                    if ((o == SkiDayTiming.ClaimOutcome.OnSite || o == SkiDayTiming.ClaimOutcome.Arrived) && a >= 0 && a < Areas.Length &&
                        hasL && l.m_TargetAgent == c.Lodge && at && l.m_LastPossibleFrame == c.Deadline)
                    {
                        AreaJob aj = Areas[a];
                        if (SkiDayTiming.PullDeadline(aj.ScoreKnown != 0, aj.WriteHeld != 0, aj.RunsCounted, aj.NightRunOpen != 0,
                                                      (c.Flags & ClaimFlag.DeadlineIsClosing) != 0, Now, TimeOfDay, c.Deadline,
                                                      out uint pulled, out byte why, aj.DayClose))
                        {
                            l.m_LastPossibleFrame = pulled;
                            Leisures[c.Citizen] = l;
                            c.Deadline = pulled;
                            c.Flags |= ClaimFlag.DeadlineIsClosing;
                            c.Flags2 |= ClaimFlag2.DeadlinePulled;
                            ro.Pulled++;
                            ro.PulledTo = pulled;
                            ro.PullReason = why;
                        }
                    }
                    // The counter hold (1.0.5, game 1.7.0f1), the job's second write to vanilla state: the 1.0.4 stay length. 1.7 ends a
                    // stay at leisure counter 15 (LeisureSystem.cs:703-705), about an hour after arrival at the 1.7 gain, and raises its leave
                    // roll with the counter (LeisureUtils.cs:551-554). A guest on site, Leisure aimed at the lodge, keeps its arrival counter
                    // until the 1.6 need-met time (SkiDayTiming.NeedMetFrames), then gets 15 once and vanilla's own VisitComplete ends the
                    // stay. Only our own claimed citizen, only while it stands in the lodge with our Leisure; lowering only, except the one
                    // hand-over write. The deadline (LeisureTimeUp) and every CitizenBehaviorSystem removal still end the stay as in 1.0.4.
                    if ((o == SkiDayTiming.ClaimOutcome.OnSite || o == SkiDayTiming.ClaimOutcome.Arrived) && leisureAtLodge && at &&
                        Citizens.TryGetComponent(c.Citizen, out Citizen zh))
                    {
                        uint needMet = SkiDayTiming.NeedMetFrames(c.ArrivalCounter, SeekThreshold, c.Kind == (byte)SkiDayRules.GuestKind.Tourist);
                        int write = SkiDayTiming.HoldCounter(zh.GetLeisureCounter(), c.ArrivalCounter, c.ArrivalFrame, Now, needMet);
                        if (write >= 0)
                        {
                            zh.SetLeisureCounter(write);
                            Citizens[c.Citizen] = zh;
                            if (write == SkiDayTiming.LeisureFull)
                                ro.NeedMetHanded++;
                            else
                                ro.Held++;
                        }
                    }
                    SkiDayRules.ReachCause cause = !failure ? SkiDayRules.ReachCause.None
                        : SkiDayRules.ReachCauseOf(failO, (c.Flags & ClaimFlag.Departed) != 0, c.MoveFrame != 0u, (c.Flags & ClaimFlag.PathFailedAtStart) != 0,
                                                   (c.Flags2 & ClaimFlag2.WalkerPathFailed) != 0, (c.Flags2 & ClaimFlag2.VehiclePathFailed) != 0);
                    if (cause == SkiDayRules.ReachCause.OutOfTime)
                        ro.OutOfTime++;
                    Out[r] = ro;

                    if (failure)
                    {
                        // A claim whose Leisure lost the lodge without arriving, or whose deadline passed. A Gone or Retargeted failure on the road also
                        // bounds the trip time, here inside the failure block only. So an arrival booked on removal never learns twice. An expiry
                        // is booked when its late watch ends (LearnAtLateEnd). Until then it counts among those on the road.
                        if (ti >= 0)
                        {
                            SkiDayRules.ClassTrack t = Tracks[ti];
                            SkiDayRules.RecordOutcome(ref t, false, c.Line != 0);
                            // the failure's cause, faded in the same window (the hub tip names the dominant one)
                            SkiDayRules.RecordCause(ref t, cause);
                            if (failO == 0 || failO == 1)
                            {
                                int k = SpeedKind.NoInformation;
                                SkiDayTiming.SpeedEvidence ev = SkiDayTiming.FailureEvidence(failO, (c.Flags & ClaimFlag.Departed) != 0,
                                                                                             (SkiDayTiming.Place)c.Place,
                                                                                             (c.Flags2 & ClaimFlag2.TurnedBack) != 0);
                                if (ev == SkiDayTiming.SpeedEvidence.Bound)
                                    k = BoundKind(SkiDayRules.LearnTripBound(ref t, c.DistanceM, c.ClaimFrame, Now, c.Line != 0));
                                MeasureWrite.Bump(Measure, mb + RM.SpeedLearn + cls * SpeedKind.Count + k);
                            }
                            else if (SkiDayTiming.LateEvidence(SkiDayTiming.LateResult.NotWithin6h, (c.Flags & ClaimFlag.Departed) != 0,
                                                               (SkiDayTiming.Place)c.Place, (c.Flags2 & ClaimFlag2.TurnedBack) != 0) == SkiDayTiming.SpeedEvidence.Bound)
                                c.OnRoadAtDeadline = 1;
                            Tracks[ti] = t;
                        }
                        if (c.Class == (byte)SkiDayRules.TravelClass.Car && LodgeIndex.TryGetValue(c.Lodge, out int li) &&
                            li >= 0 && li < LodgeCarFails.Length)
                            LodgeCarFails[li]++;
                    }
                    if (keep)
                        Claims[w++] = c;
                }
                Claims.ResizeUninitialized(w);

                int areas = math.min(ActiveNow.Length, orphan);
                for (int a = 0; a < areas; a++)
                    ActiveNow[a] = Out[a].OnTheWay + Out[a].OnSite;

                for (int ti = 0; ti < Tracks.Length; ti++)   // SkiDayTiming.TrackIndex: areas x 3
                {
                    SkiDayRules.ClassTrack t = Tracks[ti];
                    SkiDayRules.FitTrip(ref t, (SkiDayRules.TravelClass)(ti % 3), road[ti * 2], TripKnobs, road[ti * 2 + 1]);
                    Tracks[ti] = t;
                }
                road.Dispose();
            }

            private void CountOnRoad(NativeArray<SkiDayRules.TripSums> road, int ti, in SkiDayClaim c, uint until)
            {
                int ri = ti * 2 + (c.Line != 0 ? 1 : 0);
                SkiDayRules.TripSums s = road[ri];
                SkiDayRules.CountOnRoad(ref s, Tracks[ti], c.DistanceM, c.ClaimFrame, until, c.Line != 0);
                road[ri] = s;
            }

            /// <summary>The per-pass sample of a claim on the way (state 0) or watched after its expiry (state 3). Never for a gone
            /// citizen. Returns whether the guest sits in a vehicle this pass.
            /// The sample reads:
            /// 1. car reserve (queued car claims only)
            /// 2. turned back (a non-Leisure TravelPurpose away from the origin)
            /// 3. departure (SkiDayTiming.DepartedNow)
            /// 4. walker and vehicle, read ONLY while the citizen is in no building (after an arrival the creature can live on and be reused for
            /// the next trip, 1.6.2 ResidentAISystem.cs:2287-2309), the ride (CurrentVehicle with Ready), and the closest approach to the lodge
            /// The walker's Divert{PathFailed} is the door wait: <paramref name="atDoor"/> = the mark this pass (false on every early return).
            /// The first pass a live walker carries no mark sets MoveFrame (SkiDayTiming.MovedOffNow). A move seen during the late watch
            /// (state 3) is kept for the history only, like DepartFrame.</summary>
            private bool Sample(ref SkiDayClaim c, int mb, int hb, int cls, bool inBuilding, bool atOrigin, bool at, bool hasTp, byte purpose,
                                out bool atDoor)
            {
                atDoor = false;
                if (c.Class == (byte)SkiDayRules.TravelClass.Car && c.CarEnqueued == 1 && (c.Flags & ClaimFlag.HeldEver) == 0 &&
                    CarKeepers.TryGetEnabledComponent(c.Citizen, out CarKeeper k) && k.m_Car != Entity.Null)
                    c.Flags |= ClaimFlag.HeldEver;
                if (!atOrigin && hasTp && purpose != SkiDayTiming.PurposeLeisure && c.TurnPurpose == 0)
                {
                    c.Flags2 |= ClaimFlag2.TurnedBack;
                    c.TurnPurpose = purpose;
                }
                if ((c.Flags & ClaimFlag.Departed) == 0 && SkiDayTiming.DepartedNow(inBuilding, atOrigin, at, hasTp, purpose))
                {
                    c.Flags |= ClaimFlag.Departed;
                    c.DepartFrame = Now;
                    if (c.State == 0)   // a departure seen during the late watch is kept for the history only
                        PhaseHours(mb, hb, SkiDayTiming.Phase.ClaimToLeaveAll, cls, Now, c.ClaimFrame);
                }
                if (inBuilding)
                    return false;

                Entity walker = CurrentTransports.TryGetComponent(c.Citizen, out Game.Citizens.CurrentTransport ct) ? ct.m_CurrentTransport : Entity.Null;
                if (walker == Entity.Null || !Transforms.HasComponent(walker) || Deleteds.HasComponent(walker))
                {
                    c.Flags2 |= ClaimFlag2.WalkerLost;
                    return false;
                }
                bool mark = Diverts.TryGetComponent(walker, out Game.Creatures.Divert divert) &&
                            divert.m_Purpose == Game.Citizens.Purpose.PathFailed;   // TripNeededSystem.cs:681-686 (=)
                if (mark)
                    c.Flags |= ClaimFlag.PathFailedAtStart;
                atDoor = mark;   // standing at the door this pass
                if (c.MoveFrame == 0u && SkiDayTiming.MovedOffNow((c.Flags & ClaimFlag.Departed) != 0, false, true, mark))
                    c.MoveFrame = Now == 0u ? 1u : Now;   // 0 means "not seen"
                if (PathOwners.TryGetComponent(walker, out Game.Pathfind.PathOwner walkerPath) && PathBad(walkerPath))
                    c.Flags2 |= ClaimFlag2.WalkerPathFailed;
                // the waits at a stop on the way (Resident WaitingTransport, set at 1.7.0f1 ResidentAISystem.cs:1616-1618, as FollowWalker
                // reads it), the first one before any ride, and the walk to it.
                // the waits before any ride and since the last ride (SkiDayTiming.TripPhasesOf), and the game's give-up mark.
                uint walkerFlags = Residents.TryGetComponent(walker, out Game.Creatures.Resident walkerRes) ? (uint)walkerRes.m_Flags : 0u;
                if (c.State == 0 && (walkerFlags & SkiDayTiming.ResidentWaitingTransport) != 0u)
                {
                    if (c.OutWaitPasses < ushort.MaxValue)
                        c.OutWaitPasses++;
                    if ((c.Flags & ClaimFlag.Rode) == 0)
                    {
                        if (c.WaitPassesBeforeRide < ushort.MaxValue)
                            c.WaitPassesBeforeRide++;
                    }
                    else if (c.WaitPassesSinceRide < ushort.MaxValue)
                    {
                        c.WaitPassesSinceRide++;
                    }
                    if (c.WaitFirstFrame == 0u && (c.Flags & ClaimFlag.Rode) == 0)
                    {
                        c.WaitFirstFrame = Now == 0u ? 1u : Now;
                        FirstStop(ref c, walker);
                    }
                }
                if (c.State == 0 && (walkerFlags & (SkiDayTiming.ResidentIgnoreTransport | SkiDayTiming.ResidentIgnoreTaxi)) != 0u)
                    c.Flags2 |= ClaimFlag2.GaveUpWait;

                Entity seen = walker;
                bool riding = false;
                // a seat in our own lift chair or ski carrier (lift custody, Custody) is no trip leg. Such a seat makes the claim arrive
                // (the "at" test above), so the trip measure booked it as a ride at the arrival pass. A field day logged "car class
                // by foot 6 (held a car 6): 6.56 / 4.52 / 0.00 / 0.00 h": an Other leg, first ride = last ride = arrival.
                // The Ski Bus's guests sit in our custody too; its ride is booked when they get off (MoveToLodge).
                if (!Custody.ContainsKey(c.Citizen) && c.Bus == BusLeg.None &&
                    CurrentVehicles.TryGetComponent(walker, out Game.Creatures.CurrentVehicle cv) && cv.m_Vehicle != Entity.Null &&
                    (cv.m_Flags & Game.Creatures.CreatureVehicleFlags.Ready) != 0)
                {
                    riding = true;
                    c.WaitPassesSinceRide = 0;
                    Entity v = cv.m_Vehicle;
                    Entity lead = Controllers.TryGetComponent(v, out Game.Vehicles.Controller co) && co.m_Controller != Entity.Null ? co.m_Controller : v;
                    seen = lead;
                    if ((c.Flags & ClaimFlag.Rode) == 0)
                    {
                        c.Flags |= ClaimFlag.Rode;
                        c.RideFirstFrame = Now;
                        if (c.State == 0 && math.isnan(c.FirstStopM))
                            FirstStop(ref c, lead);   // no wait seen first: the walk ended at the vehicle (a car, or a ride boarded at once)
                    }
                    c.RideLastFrame = Now;
                    if (c.RidePasses < ushort.MaxValue)
                        c.RidePasses++;
                    bool transit = PublicTransports.TryGetComponent(lead, out Game.Vehicles.PublicTransport pt) &&
                                   (pt.m_State & (Game.Vehicles.PublicTransportFlags.Evacuating | Game.Vehicles.PublicTransportFlags.PrisonerTransport)) == 0;
                    byte leg = SkiDayRules.LegOf(PersonalCars.HasComponent(lead), Bicycles.HasComponent(lead), Taxis.HasComponent(lead), transit);
                    c.Legs |= leg;
                    if (leg == SkiDayRules.LegTransit)
                    {
                        c.Kinds |= SkiDayRules.KindBitOf(TransportTypeOf(v, lead));
                        if (c.Fare < 0)
                            c.Fare = FareOf(v, lead);   // the first line's ticket price
                    }
                    if (PathOwners.TryGetComponent(lead, out Game.Pathfind.PathOwner vehiclePath) && PathBad(vehiclePath))
                        c.Flags2 |= ClaimFlag2.VehiclePathFailed;   // PersonalCarAISystem.cs:297-300 (1.6.2)
                }
                if (math.all(math.isfinite(c.LodgeXz)) && Transforms.TryGetComponent(seen, out Game.Objects.Transform t))
                {
                    float d = math.distance(t.m_Position.xz, c.LodgeXz);
                    c.ClosestM = SkiDayRules.NearestOf(c.ClosestM, d);   // NaN never wins
                    if (d < 500f && c.Near500Frame == 0u)
                        c.Near500Frame = Now == 0u ? 1u : Now;
                }
                return riding;
            }

            /// <summary>The straight line (xz) from the claim's origin building to <paramref name="at"/> (the waiting walker, or the first
            /// vehicle), once (FirstStopM stays NaN when either position is missing).</summary>
            private void FirstStop(ref SkiDayClaim c, Entity at)
            {
                if (Transforms.TryGetComponent(c.Origin, out Game.Objects.Transform o) && Transforms.TryGetComponent(at, out Game.Objects.Transform t))
                    c.FirstStopM = math.distance(o.m_Position.xz, t.m_Position.xz);
            }

            /// <summary>A transit vehicle's ticket price as the game charges it: CurrentRoute of the vehicle to its TransportLine's
            /// m_TicketPrice (ResidentAISystem.GetTicketPrice, 1.7.0f1 ResidentAISystem.cs:3225-3236, called with the boarded car at:3185).
            /// The boarded car first, then the lead. -1 = none (no route or no line: the fare is not known).</summary>
            private int FareOf(Entity vehicle, Entity lead)
            {
                if (CurrentRoutes.TryGetComponent(vehicle, out Game.Routes.CurrentRoute r) &&
                    TransportLines.TryGetComponent(r.m_Route, out Game.Routes.TransportLine line))
                    return line.m_TicketPrice;
                if (lead != vehicle && CurrentRoutes.TryGetComponent(lead, out Game.Routes.CurrentRoute r2) &&
                    TransportLines.TryGetComponent(r2.m_Route, out Game.Routes.TransportLine line2))
                    return line2.m_TicketPrice;
                return -1;
            }

            /// <summary>Failed or Stuck (1.6.2 CreatureUtils.cs:68-71, VehicleUtils.cs:129-132).</summary>
            private static bool PathBad(Game.Pathfind.PathOwner po)
            {
                return (po.m_State & (Game.Pathfind.PathFlags.Failed | Game.Pathfind.PathFlags.Stuck)) != 0;
            }

            /// <summary>Transit kind: the boarded car's prefab TransportType, else the Controller's prefab (a modded
            /// transit car without the data), else −1 (Other).</summary>
            private int TransportTypeOf(Entity vehicle, Entity lead)
            {
                if (PrefabRefs.TryGetComponent(vehicle, out Game.Prefabs.PrefabRef pr) &&
                    TransportVehicleDatas.TryGetComponent(pr.m_Prefab, out Game.Prefabs.PublicTransportVehicleData d))
                    return (int)d.m_TransportType;
                if (lead != vehicle && PrefabRefs.TryGetComponent(lead, out Game.Prefabs.PrefabRef lp) &&
                    TransportVehicleDatas.TryGetComponent(lp.m_Prefab, out Game.Prefabs.PublicTransportVehicleData d2))
                    return (int)d2.m_TransportType;
                return -1;
            }

            /// <summary>The arrival booking shared by the Arrived case and the on-arrival branch:
            /// - ArrivalFrame = Now
            /// - the per-class arrival counter and claim → arrival hours
            /// - tourists
            /// - the first-arrival fields
            /// - with a track, RecordOutcome(true), the arrivals' plain speed (SkiDayRules.LearnSpeed with TripKnobs) and the lesson on the
            /// trip time (LearnTrip: RM.SpeedLearn kind Arrival, or NoInformation for no valid trip)
            /// - then the arrival measures (Arrival)
            /// A 0-stay arrival is a fair lesson: the stay is not an input.</summary>
            private void BookArrival(ref SkiDayClaim c, ref ResolveOut ro, int ti, int mb, int hb, int cls)
            {
                c.ArrivalFrame = Now;
                double hours = SkiDayTiming.HoursFor(Now - c.ClaimFrame);
                if (c.Class == (byte)SkiDayRules.TravelClass.Walk)
                {
                    ro.ArrivedWalk++;
                    ro.HoursWalk += hours;
                }
                else if (c.Class == (byte)SkiDayRules.TravelClass.Car)
                {
                    ro.ArrivedCar++;
                    ro.HoursCar += hours;
                }
                else
                {
                    ro.ArrivedNoCar++;
                    ro.HoursNoCar += hours;
                }
                if (c.Kind == (byte)SkiDayRules.GuestKind.Tourist)
                    ro.ArrivedTourists++;
                if (c.Bus != BusLeg.None)
                    ro.ArrivedBus++;
                if (c.Line != 0)
                    ro.ArrivedLine++;
                if (c.Planned != 0)
                    ro.ArrivedPlanned++;
                if (ro.HasFirst == 0)
                {
                    ro.HasFirst = 1;
                    ro.FirstClass = c.Class;
                    ro.FirstKind = c.Kind;
                    ro.FirstHours = hours;
                }
                if (ti >= 0)
                {
                    SkiDayRules.ClassTrack t = Tracks[ti];
                    SkiDayRules.RecordOutcome(ref t, true, c.Line != 0);
                    SkiDayRules.TravelClass tc = (SkiDayRules.TravelClass)c.Class;
                    SkiDayRules.LearnSpeed(ref t, tc, c.DistanceM, c.ClaimFrame, Now, TripKnobs);
                    bool all = SkiDayRules.LearnTrip(ref t, c.DistanceM, c.ClaimFrame, Now, c.Line != 0);
                    if (tc == SkiDayRules.TravelClass.Car)
                        SkiDayRules.RecordDrive(ref t, SkiDayRules.MainMode(c.Legs));   // 1.0.5: the parking gate's drive share
                    MeasureWrite.Bump(Measure, mb + RM.SpeedLearn + cls * SpeedKind.Count + (all ? SpeedKind.Arrival : SpeedKind.NoInformation));
                    Tracks[ti] = t;
                }
                Arrival(ref c, mb, hb, cls);   // measure only
            }

            /// <summary>The end of a late watch (state 3, ti ≥ 0): SkiDayTiming.LateEvidence with the place at this pass
            /// (<paramref name="placeNow"/>, PlaceOf at the late end, not the claim's Place kept from the expiry). Exact (a late arrival,
            /// now − claim) → LearnTrip (kind LateArrival, or NoInformation for no valid trip). Bound → LearnTripBound to this pass
            /// (BoundKind). None → LearnTripBound to the deadline for a guest who was on the road until then, else NoInformation. One lesson at
            /// most. Confidence untouched (the expiry already booked RecordOutcome(false)).</summary>
            private void LearnAtLateEnd(int ti, int mb, int cls, in SkiDayClaim c, SkiDayTiming.LateResult late, SkiDayTiming.Place placeNow)
            {
                SkiDayRules.ClassTrack t = Tracks[ti];
                int k = SpeedKind.NoInformation;
                SkiDayTiming.SpeedEvidence ev = SkiDayTiming.LateEvidence(late, (c.Flags & ClaimFlag.Departed) != 0, placeNow,
                                                                         (c.Flags2 & ClaimFlag2.TurnedBack) != 0);
                if (ev == SkiDayTiming.SpeedEvidence.Exact)
                    k = SkiDayRules.LearnTrip(ref t, c.DistanceM, c.ClaimFrame, Now, c.Line != 0) ? SpeedKind.LateArrival : SpeedKind.NoInformation;
                else if (ev == SkiDayTiming.SpeedEvidence.Bound)
                    k = BoundKind(SkiDayRules.LearnTripBound(ref t, c.DistanceM, c.ClaimFrame, Now, c.Line != 0));
                else if (c.OnRoadAtDeadline != 0)
                    k = BoundKind(SkiDayRules.LearnTripBound(ref t, c.DistanceM, c.ClaimFrame, c.Deadline, c.Line != 0));
                MeasureWrite.Bump(Measure, mb + RM.SpeedLearn + cls * SpeedKind.Count + k);
                Tracks[ti] = t;
            }

            /// <summary>The RM.SpeedLearn kind of a guest who did not arrive (Longer 2, AlreadyMet 3, NoInformation 4).</summary>
            private static int BoundKind(SkiDayRules.BoundLearn b)
            {
                switch (b)
                {
                    case SkiDayRules.BoundLearn.Longer: return SpeedKind.BoundLonger;
                    case SkiDayRules.BoundLearn.AlreadyMet: return SpeedKind.BoundMet;
                    default: return SpeedKind.NoInformation;
                }
            }

            /// <summary>Measures at an arrival (after the existing counters and the learning):
            /// - the departure if the sample missed it (a trip shorter than a pass)
            /// - the trip phases
            /// - the hours left before the deadline
            /// - the arrival clock
            /// - the markers
            /// - the mode seen and transit kinds
            /// - the distance band
            /// - the car reserve
            /// - a resident note for the ledger check
            /// A departure booked at this arrival (a trip shorter than a pass) sets MoveFrame = Now and adds a 0.0 h door sample. Else a walker
            /// never seen moving off sets MoveFrame = DepartFrame and counts DoorUnseen. Else the door hours (DepartFrame → MoveFrame) are
            /// sampled. So door samples (group 0) + DoorUnseen = arrivals. LeaveToRide ("door to the vehicle") runs from MoveFrame.</summary>
            private void Arrival(ref SkiDayClaim c, int mb, int hb, int cls)
            {
                if ((c.Flags & ClaimFlag.Departed) == 0)
                {
                    c.Flags |= ClaimFlag.Departed;
                    c.DepartFrame = Now;
                    PhaseHours(mb, hb, SkiDayTiming.Phase.ClaimToLeaveAll, cls, Now, c.ClaimFrame);
                    c.MoveFrame = Now;   // no door wait seen
                    MeasureWrite.AddHours(Hours, Measure, mb + RM.DoorN + cls, hb + RH.Door + cls, 0.0);
                }
                else if (c.MoveFrame == 0u)
                {
                    c.MoveFrame = c.DepartFrame;   // never seen moving off
                    MeasureWrite.Bump(Measure, mb + RM.DoorUnseen + cls);
                }
                else
                {
                    MeasureWrite.AddHours(Hours, Measure, mb + RM.DoorN + cls, hb + RH.Door + cls, HoursBetween(c.MoveFrame, c.DepartFrame));
                }
                PhaseHours(mb, hb, SkiDayTiming.Phase.ClaimToLeaveArrived, cls, c.DepartFrame, c.ClaimFrame);
                PhaseHours(mb, hb, SkiDayTiming.Phase.LeaveToArrive, cls, Now, c.DepartFrame);
                if ((c.Flags & ClaimFlag.Rode) != 0)
                {
                    PhaseHours(mb, hb, SkiDayTiming.Phase.LeaveToRide, cls, c.RideFirstFrame, c.MoveFrame);   // door to the vehicle
                    PhaseHours(mb, hb, SkiDayTiming.Phase.RideSpan, cls, c.RideLastFrame, c.RideFirstFrame);
                    PhaseHours(mb, hb, SkiDayTiming.Phase.RideToArrive, cls, Now, c.RideLastFrame);
                    int seen = SkiDayTiming.Phase.RideSeen * 3 + cls;
                    MeasureWrite.AddHours(Hours, Measure, mb + RM.PhaseN + seen, hb + seen, SkiDayTiming.HoursFor((uint)c.RidePasses * PassInterval));
                }
                PhaseHours(mb, hb, SkiDayTiming.Phase.HoursLeftAtArrival, cls, c.Deadline, Now);   // 0 when past
                MeasureWrite.Bump(Measure, mb + RM.ArrivalClock + SkiDayTiming.ClockBin(TimeOfDay));
                Markers(mb + RM.ArrivedMarker, cls, c);
                MeasureWrite.Bump(Measure, mb + RM.ModeArrived + cls * SkiDayRules.ArrivalModes + (int)SkiDayRules.MainMode(c.Legs));
                for (int bit = 0; bit < SkiDayRules.KindBits; bit++)
                {
                    if ((c.Kinds & (1 << bit)) != 0)
                        MeasureWrite.Bump(Measure, mb + RM.TransitKind + bit);
                }
                MeasureWrite.Bump(Measure, mb + RM.ArrivedBand + cls * SkiDayRules.DistanceBands + SkiDayRules.DistanceBand(c.DistanceM));
                TripMeasure(c, mb, hb, cls);
                CarReserveAtEnd(c, mb);
                if (c.Kind == (byte)SkiDayRules.GuestKind.Resident)
                    Notes.Add(new ResidentNote { Citizen = c.Citizen, ArrivalFrame = Now, Kind = 0, Verdict = 255 });
            }

            /// <summary>The trip measure of one on-time arrival (MoveFrame is set by Arrival before this call): its cell (class x main
            /// mode, SkiDayTiming.TripCellOf), the four phases (SkiDayTiming.TripPhasesOf: they add up to moved off -> arrival), the waits
            /// of every leg, the walk to the first stop or vehicle, a held car (Car class: a parked car at the claim, CarEnqueued 0, or a
            /// reserved car seen later, HeldEver) and the first fare.</summary>
            private void TripMeasure(in SkiDayClaim c, int mb, int hb, int cls)
            {
                int cell = SkiDayTiming.TripCellOf(cls, (int)SkiDayRules.MainMode(c.Legs));
                SkiDayTiming.TripPhases p = SkiDayTiming.TripPhasesOf((c.Flags & ClaimFlag.Rode) != 0, c.MoveFrame, c.WaitFirstFrame,
                                                                      c.RideFirstFrame, c.RideLastFrame, Now,
                                                                      SkiDayTiming.HoursFor((uint)c.WaitPassesBeforeRide * PassInterval),
                                                                      SkiDayTiming.HoursFor((uint)c.WaitPassesSinceRide * PassInterval));
                MeasureWrite.Bump(Measure, mb + RM.TripN + cell);
                MeasureWrite.Add(Hours, hb + RH.TripWalkTo + cell, p.WalkTo);
                MeasureWrite.Add(Hours, hb + RH.TripWait + cell, p.Wait);
                MeasureWrite.Add(Hours, hb + RH.TripRide + cell, p.Ride);
                MeasureWrite.Add(Hours, hb + RH.TripWalkFrom + cell, p.WalkFrom);
                MeasureWrite.Add(Hours, hb + RH.TripWaitAll + cell, SkiDayTiming.HoursFor((uint)c.OutWaitPasses * PassInterval));
                if (p.Waited)
                    MeasureWrite.Bump(Measure, mb + RM.TripWaited + cell);
                if ((c.Flags2 & ClaimFlag2.GaveUpWait) != 0)
                    MeasureWrite.Bump(Measure, mb + RM.TripGaveUp + cell);
                if (!math.isnan(c.FirstStopM))
                    MeasureWrite.AddHours(Hours, Measure, mb + RM.TripStopN + cell, hb + RH.TripStopM + cell, c.FirstStopM);
                if (c.Class == (byte)SkiDayRules.TravelClass.Car && (c.CarEnqueued == 0 || (c.Flags & ClaimFlag.HeldEver) != 0))
                    MeasureWrite.Bump(Measure, mb + RM.TripHeld + cell);
                if (c.Fare >= 0)
                    MeasureWrite.AddHours(Hours, Measure, mb + RM.TripFareN + cell, hb + RH.TripFare + cell, c.Fare);
            }

            /// <summary>Measures at the Left verdict (ro.Left is counted by the caller):
            /// - why the visit ended (EndCauseOf)
            /// - the stay (mean per class and per cause, histogram)
            /// - the guest-scan verdict (the counter's "there" test is ours, SkiGuestCounterSystem.cs:1237-1255)
            /// - a resident note
            /// Then the exit check at once. Returns Exit's byte: 0 keep watching (state 2), 1 recorded (drop the claim), 2 now followed
            /// (state 4, keep). <paramref name="onArrival"/> forces EndCause.RemovedOnArrival (stay 0.0 h, its scan verdict is Missed or
            /// Unsure, never Seen: the arrival frame lies after the last-there frame). The game's clock checks run for every cause
            /// (LiveChecks → EndLive, RM.LiveEnd / LiveUnknown). For need met, removed and removed on arrival, it also books why the Leisure went
            /// (RemoveWhyNow → RM.RemoveWhy, RH.RemoveStay per why, RM.RemoveFast for stays under FastStayHours).</summary>
            private byte VisitEnd(ref SkiDayClaim c, ref ResolveOut ro, ref int started, int mb, int hb, int cls, int kind, bool gone,
                                  bool hasL, bool leisureAtLodge, bool at, bool inBuilding, Entity building, bool atOrigin,
                                  bool hasTp, byte purpose, bool onArrival)
            {
                c.EndFrame = Now;
                bool hasZ = Citizens.TryGetComponent(c.Citizen, out Citizen z);
                // 1.7.0f1: m_LeisureCounter became m_LeisureData (low nibble = counter 0-15, Citizen.cs:25, :53-56). A held guest reaches 15
                // only by the counter hold's hand-over at the 1.6 need-met time (SkiDayTiming.HoldCounter), so 15 = need met (inferred). The
                // game's venue leave roll (LeisureSystem.cs:707-711) removes Leisure with no other trace: it books Removed, why "unknown".
                int counter = hasZ ? z.GetLeisureCounter() : 0;
                SkiDayTiming.EndCause cause = onArrival
                    ? SkiDayTiming.EndCause.RemovedOnArrival
                    : SkiDayTiming.EndCauseOf(gone, hasL, leisureAtLodge, at, Now, c.Deadline, (c.Flags & ClaimFlag.DeadlineIsClosing) != 0, counter);
                c.EndCause = (byte)cause;
                double stay = HoursBetween(Now, c.ArrivalFrame);
                MeasureWrite.AddHours(Hours, Measure, mb + RM.EndCause + (int)cause, hb + RH.EndStay + (int)cause, stay);
                int st = SkiDayTiming.Phase.Stay * 3 + cls;
                MeasureWrite.AddHours(Hours, Measure, mb + RM.PhaseN + st, hb + st, stay);
                MeasureWrite.Bump(Measure, mb + RM.StayBin + cls * 6 + SkiDayTiming.StayBin(stay));

                // The game's own work-time / bedtime checks at this frame, for every cause.
                byte live = LiveChecks(c.Citizen, hasZ, z, out bool workNow, out bool bedNow);
                c.EndLive = live;
                if ((live & EndLiveNotChecked) != 0)
                    MeasureWrite.Bump(Measure, mb + RM.LiveUnknown);
                else
                {
                    if (workNow)
                        MeasureWrite.Bump(Measure, mb + RM.LiveEnd + (int)cause * 2);
                    if (bedNow)
                        MeasureWrite.Bump(Measure, mb + RM.LiveEnd + (int)cause * 2 + 1);
                }
                // Why the Leisure went before the deadline (the three causes where it did).
                c.RemoveWhy = 255;
                c.MoveReason = 255;
                if (cause == SkiDayTiming.EndCause.NeedFilled || cause == SkiDayTiming.EndCause.Removed ||
                    cause == SkiDayTiming.EndCause.RemovedOnArrival)
                {
                    SkiDayTiming.RemoveWhy why = RemoveWhyNow(ref c, hasZ, z, at, hasTp, purpose, counter, workNow, bedNow);
                    c.RemoveWhy = (byte)why;
                    int k = kind * SkiDayTiming.RemoveWhyCount + (int)why;
                    MeasureWrite.AddHours(Hours, Measure, mb + RM.RemoveWhy + k, hb + RH.RemoveStay + (int)why, stay);
                    if (SkiDayTiming.IsFastStay(stay))
                        MeasureWrite.Bump(Measure, mb + RM.RemoveFast + k);
                }

                uint lastThere = cause == SkiDayTiming.EndCause.PastGrace ? Now : Now - PassInterval;
                SkiDayTiming.ScanVerdict v = SkiDayTiming.GuestScanSaw(c.ArrivalFrame, lastThere, Now, PassInterval, ScanKnown != 0, ScanFrame, ScanInterval);
                MeasureWrite.Bump(Measure, mb + RM.Scan + kind * SkiDayTiming.ScanVerdictCount + (int)v);
                if (c.Kind == (byte)SkiDayRules.GuestKind.Resident)
                    Notes.Add(new ResidentNote { Citizen = c.Citizen, ArrivalFrame = c.ArrivalFrame, Kind = 1, Verdict = (byte)v });
                return Exit(ref c, ref ro, ref started, mb, hb, cls, gone, at, inBuilding, building, atOrigin, hasTp, purpose);
            }

            /// <summary>SkiDayClaim.EndLive bits.</summary>
            private const byte EndLiveWork = 1, EndLiveBed = 2, EndLiveNotChecked = 4;

            /// <summary>CitizenBehaviorSystem's own clock tests at this frame — work or school time: the test at
            /// CitizenBehaviorSystem.cs:743 (1.6.2 :771) with WorkerSystem.IsTodayOffDay / IsTimeToWork (WorkerSystem.cs
            /// :350, :361 (=)) and StudentSystem.IsTimeToStudy (StudentSystem.cs:316 (=)). Bedtime:
            /// CitizenBehaviorSystem.IsSleepTime, called with its 1.6.2 signature (:1108). 1.6.0 :1076 takes ComponentLookups:
            /// we build against the installed game. The game calls these statics from its own Burst jobs. CBS's bedtime
            /// branch also needs a home (1.6.2 :331). Claimed guests always have one (claims only at home or hotel), so it is
            /// not re-tested. Returns the EndLive bits. EndLiveNotChecked when a singleton is missing (LiveKnown 0) or the
            /// citizen is gone.</summary>
            private byte LiveChecks(Entity citizen, bool hasCitizen, Citizen z, out bool work, out bool bed)
            {
                work = false;
                bed = false;
                if (LiveKnown == 0 || !hasCitizen)
                    return EndLiveNotChecked;
                int population = Populations.TryGetComponent(PopulationEntity, out Game.City.Population p) ? p.m_Population : 0;
                bool isWorker = Workers.TryGetComponent(citizen, out Worker wk);
                bool isStudent = Students.TryGetComponent(citizen, out Game.Citizens.Student st);
                work = (isWorker && !WorkerSystem.IsTodayOffDay(z, ref Economy, Now, TimeData, population) &&
                        WorkerSystem.IsTimeToWork(z, wk, ref Economy, TimeOfDay)) ||
                       (isStudent && StudentSystem.IsTimeToStudy(z, st, ref Economy, TimeOfDay, Now, TimeData, population));
                bed = CitizenBehaviorSystem.IsSleepTime(citizen, z, ref Economy, TimeOfDay, isWorker, wk, isStudent, st);
                return (byte)((work ? EndLiveWork : 0) | (bed ? EndLiveBed : 0));
            }

            /// <summary>The game's traces at a visit end where the Leisure went before the deadline, read in
            /// CitizenBehaviorSystem's order by SkiDayTiming.RemoveWhyOf:
            /// - the household's MovingAway and its reason (stored in c.MoveReason. The tourist hotel money check is TouristNoMoney,
            /// TouristLeaveSystem.cs:68 (=))
            /// - HealthProblem
            /// - the clock checks
            /// - the first non-Leisure trip (FirstOtherTrip)
            /// - ResourceBuyer
            /// - the household need taken since the last two passes by an adult or elderly guest (CitizenBehaviorSystem 1.6.0 :759,
            /// 1.6.2 :788). The register is in Flags2
            /// - the lodge switched off (LeisureSystem.cs:291, 1.6.2 :285)
            /// - the counter and the place</summary>
            private SkiDayTiming.RemoveWhy RemoveWhyNow(ref SkiDayClaim c, bool hasZ, Citizen z, bool at, bool hasTp, byte purpose,
                                                        int counter, bool workNow, bool bedNow)
            {
                bool hasHm = HouseholdMembers.TryGetComponent(c.Citizen, out HouseholdMember hm);
                MovingAway ma = default;
                bool moving = hasHm && MovingAways.TryGetComponent(hm.m_Household, out ma);
                c.MoveReason = moving ? (byte)ma.m_Reason : (byte)255;
                bool money = moving && ma.m_Reason == MoveAwayReason.TouristNoMoney;
                bool hasTrip = FirstOtherTrip(c.Citizen, out byte trip);
                CitizenAge age = hasZ ? z.GetAge() : CitizenAge.Child;
                bool adult = age == CitizenAge.Adult || age == CitizenAge.Elderly;
                bool openNow = hasHm && HouseholdNeeds.TryGetComponent(hm.m_Household, out HouseholdNeed n) && n.m_Resource != Resource.NoResource;
                bool needTaken = adult && SkiDayTiming.NeedTaken(c.Flags2, openNow);
                bool venueOff = DestroyedRules.VenueOff(Buildings.TryGetComponent(c.Lodge, out Building b) && BuildingUtils.CheckOption(b, BuildingOption.Inactive),
                                                        Destroyeds.HasComponent(c.Lodge));
                return SkiDayTiming.RemoveWhyOf(moving, money, HealthProblems.HasComponent(c.Citizen), workNow, bedNow, hasTp, purpose,
                                                hasTrip, trip, ResourceBuyers.HasComponent(c.Citizen), needTaken, venueOff, counter, at);
            }

            /// <summary>Is the citizen's household need open now (HouseholdNeed.m_Resource set)? The register
            /// input (SkiDayTiming.ShiftNeed).</summary>
            private bool NeedOpenNow(Entity citizen)
            {
                return HouseholdMembers.TryGetComponent(citizen, out HouseholdMember hm) &&
                       HouseholdNeeds.TryGetComponent(hm.m_Household, out HouseholdNeed n) && n.m_Resource != Resource.NoResource;
            }

            /// <summary>The first trip that is not Leisure. A claimed citizen who never left still holds our own Leisure trip at index 0, so
            /// a work, shopping or home trip queued after it would be missed. Shared by Failure and RemoveWhyNow. False when the citizen has
            /// no trip.</summary>
            private bool FirstOtherTrip(Entity citizen, out byte trip)
            {
                trip = 0;
                if (!TripNeededs.TryGetBuffer(citizen, out DynamicBuffer<TripNeeded> trips) || trips.Length == 0)
                    return false;
                trip = (byte)trips[0].m_Purpose;
                for (int t = 1; trip == SkiDayTiming.PurposeLeisure && t < trips.Length; t++)
                    trip = (byte)trips[t].m_Purpose;
                return true;
            }

            /// <summary>Exit (state 2, and once at the visit end). It books these: out of the lodge (the TravelPurpose of the trip out), deleted,
            /// or still inside after ExitWatchFrames → Exit[endCause × 11 + way]. It also books the hours from visit end to exit, and the ring
            /// record. Returns a byte: 0 keep watching (state 2), 1 recorded and dropped, 2 now followed (state 4, keep). A no-purpose exit
            /// books where the guest stands (NoPurposeAtOf, "placed" = m_PenaltyCounter ≥ PlacedMarkMin) into c.ExitAt and RM.NoPurposeAt. An exit
            /// for home, with no trip purpose or moving away is followed while FollowingLast + started &lt; FollowCap (the first sample in this
            /// pass. The ring record is written when the follow ends). At the cap it is recorded at once as "not followed"
            /// (RM.FollowSkipped, ro.FollowSkipped). Other exits are recorded at once.</summary>
            private byte Exit(ref SkiDayClaim c, ref ResolveOut ro, ref int started, int mb, int hb, int cls, bool gone, bool at,
                              bool inBuilding, Entity building, bool atOrigin, bool hasTp, byte purpose)
            {
                if (Watch == 0)
                    return 1;   // diagnostics off: no exit watch (state 2) and no follow (state 4). The day ends at the visit end, unrecorded
                if (!SkiDayTiming.TryExit(gone, at, hasTp, purpose, Now, c.EndFrame, out SkiDayTiming.ExitWay way))
                    return 0;
                int cause = math.min((int)c.EndCause, SkiDayTiming.EndCauseCount - 1);
                MeasureWrite.Bump(Measure, mb + RM.Exit + cause * SkiDayTiming.ExitWayCount + (int)way);
                if (way != SkiDayTiming.ExitWay.StillInside && way != SkiDayTiming.ExitWay.Deleted)
                    PhaseHours(mb, hb, SkiDayTiming.Phase.EndToExit, cls, Now, c.EndFrame);
                if (way == SkiDayTiming.ExitWay.NoPurpose)
                {
                    int penalty = Citizens.TryGetComponent(c.Citizen, out Citizen z) ? z.m_PenaltyCounter : 0;
                    SkiDayTiming.NoPurposeAt np = SkiDayTiming.NoPurposeAtOf(inBuilding, inBuilding && building == c.Origin,
                                                                             inBuilding && OutsideConnections.HasComponent(building), penalty);
                    c.ExitAt = (byte)np;
                    MeasureWrite.Bump(Measure, mb + RM.NoPurposeAt + (int)np);
                }
                c.Exit = (byte)way;
                c.ExitFrame = Now;
                if (SkiDayTiming.FollowExitKind(c.Exit) >= 0)
                {
                    if (FollowingLast + started < FollowCap)
                    {
                        c.State = 4;
                        c.FollowFlags = SkiDayTiming.FollowFlagFollowed;
                        started++;
                        return Follow(ref c, mb, hb, true, gone, inBuilding, building, at, atOrigin) ? (byte)1 : (byte)2;
                    }
                    c.FollowFlags = SkiDayTiming.FollowFlagNotFollowedCap;
                    MeasureWrite.Bump(Measure, mb + RM.FollowSkipped);
                    ro.FollowSkipped++;
                }
                Record(c, 0, 255, c.Exit, Now, 255);
                return 1;
            }

            /// <summary>One follow sample of a guest who left the lodge for home, the map exit or with no trip purpose (state 4,
            /// <paramref name="first"/> at the exit pass). The walker read (FollowWalker) while the citizen is in no building. Then
            /// SkiDayTiming.TryFollow (home = the origin, home or hotel. Edge = an outside connection. "placed" per NoPurposeAtOf's rule).
            /// False: keep following. True: book the result once (RM.FollowResult, placed / at once (RM.FollowAtOnce), home not placed
            /// (hours RH.FollowHomeH, mode RM.FollowHomeMode), still out (RM.FollowStillOut), the stop waits (RH.FollowWaitH /
            /// FollowWaitNearH), a failed path seen), then the ring record with the exit frame. The caller drops the claim.</summary>
            private bool Follow(ref SkiDayClaim c, int mb, int hb, bool first, bool gone, bool inBuilding, Entity building, bool at, bool atOrigin)
            {
                byte penalty = Citizens.TryGetComponent(c.Citizen, out Citizen z) ? z.m_PenaltyCounter : (byte)0;
                bool atEdge = inBuilding && OutsideConnections.HasComponent(building);
                if (!gone && !inBuilding)
                    FollowWalker(ref c);
                if (!SkiDayTiming.TryFollow(gone, inBuilding, atOrigin, atEdge, at, first, penalty, Now, c.ExitFrame,
                                            out SkiDayTiming.FollowResult res, out bool placed))
                    return false;
                int kind = SkiDayTiming.FollowExitKind(c.Exit);
                int slot = SkiDayTiming.FollowSlot(kind, (int)res, placed);
                if (slot >= 0)
                    MeasureWrite.Bump(Measure, mb + RM.FollowResult + slot);
                if (placed)
                {
                    c.FollowFlags |= SkiDayTiming.FollowFlagPlaced;
                    if (first)
                    {
                        c.FollowFlags |= SkiDayTiming.FollowFlagAtOnce;
                        int once = SkiDayTiming.AtOnceSlot(kind, (int)res);
                        if (once >= 0)
                            MeasureWrite.Bump(Measure, mb + RM.FollowAtOnce + once);
                    }
                }
                if (res == SkiDayTiming.FollowResult.Home && !placed)
                {
                    MeasureWrite.AddHours(Hours, Measure, mb + RM.FollowHomeN, hb + RH.FollowHomeH, HoursBetween(Now, c.ExitFrame));
                    MeasureWrite.Bump(Measure, mb + RM.FollowHomeMode + (int)SkiDayRules.MainMode(c.FollowLegs));
                }
                if (res == SkiDayTiming.FollowResult.StillOut)
                    MeasureWrite.Bump(Measure, mb + RM.FollowStillOut + math.min((int)c.StillOutState, SkiDayTiming.StillOutCount - 1));
                if (c.WaitPasses > 0)
                    MeasureWrite.AddHours(Hours, Measure, mb + RM.FollowWaitN, hb + RH.FollowWaitH, SkiDayTiming.HoursFor((uint)c.WaitPasses * PassInterval));
                if (c.WaitNearPasses > 0)
                    MeasureWrite.AddHours(Hours, Measure, mb + RM.FollowWaitNearN, hb + RH.FollowWaitNearH,
                                          SkiDayTiming.HoursFor((uint)c.WaitNearPasses * PassInterval));
                if (c.FailPasses > 0)
                    MeasureWrite.Bump(Measure, mb + RM.FollowFailSeen);
                c.FollowResult = (byte)res;
                Record(c, 0, 255, c.Exit, c.ExitFrame, 255);
                return true;
            }

            /// <summary>The walker read of a followed guest in no building — Sample's walker part without the
            /// claim-time parts. No live walker → WalkerLost, StillOut NoWalker. Else WalkerSeen. A ride (CurrentVehicle
            /// with Ready) → FollowRidePasses, FollowRideFirst once, the leg and transit kind. Not riding: queued at a stop
            /// (Resident WaitingTransport, ResidentAISystem.cs:1517-1535 (=)) → WaitPasses, and within NearLodgeM of the
            /// lodge → WaitNearPasses. Divert{PathFailed} or a Failed / Stuck path → FailPasses. Then the StillOut state.
            /// Every counter saturates.</summary>
            private void FollowWalker(ref SkiDayClaim c)
            {
                Entity walker = CurrentTransports.TryGetComponent(c.Citizen, out Game.Citizens.CurrentTransport ct) ? ct.m_CurrentTransport : Entity.Null;
                if (walker == Entity.Null || !Transforms.HasComponent(walker) || Deleteds.HasComponent(walker))
                {
                    c.FollowFlags |= SkiDayTiming.FollowFlagWalkerLost;
                    c.StillOutState = (byte)SkiDayTiming.StillOut.NoWalker;
                    return;
                }
                c.FollowFlags |= SkiDayTiming.FollowFlagWalkerSeen;
                bool riding = false, waiting = false;
                if (CurrentVehicles.TryGetComponent(walker, out Game.Creatures.CurrentVehicle cv) && cv.m_Vehicle != Entity.Null &&
                    (cv.m_Flags & Game.Creatures.CreatureVehicleFlags.Ready) != 0)
                {
                    riding = true;
                    Entity v = cv.m_Vehicle;
                    Entity lead = Controllers.TryGetComponent(v, out Game.Vehicles.Controller co) && co.m_Controller != Entity.Null ? co.m_Controller : v;
                    if (c.FollowRidePasses < ushort.MaxValue)
                        c.FollowRidePasses++;
                    if (c.FollowRideFirst == 0u)
                        c.FollowRideFirst = Now == 0u ? 1u : Now;
                    bool transit = PublicTransports.TryGetComponent(lead, out Game.Vehicles.PublicTransport pt) &&
                                   (pt.m_State & (Game.Vehicles.PublicTransportFlags.Evacuating | Game.Vehicles.PublicTransportFlags.PrisonerTransport)) == 0;
                    byte leg = SkiDayRules.LegOf(PersonalCars.HasComponent(lead), Bicycles.HasComponent(lead), Taxis.HasComponent(lead), transit);
                    c.FollowLegs |= leg;
                    if (leg == SkiDayRules.LegTransit)
                        c.FollowKinds |= SkiDayRules.KindBitOf(TransportTypeOf(v, lead));
                }
                else
                {
                    waiting = Residents.TryGetComponent(walker, out Game.Creatures.Resident resident) &&
                              ((uint)resident.m_Flags & SkiDayTiming.ResidentWaitingTransport) != 0u;
                    if (waiting)
                    {
                        if (c.WaitPasses < ushort.MaxValue)
                            c.WaitPasses++;
                        if (c.WaitNearPasses < ushort.MaxValue && Transforms.TryGetComponent(walker, out Game.Objects.Transform wt) &&
                            SkiDayTiming.WithinXZ(wt.m_Position.xz, c.LodgeXz, SkiDayTiming.NearLodgeM))
                            c.WaitNearPasses++;
                    }
                }
                bool failed = (Diverts.TryGetComponent(walker, out Game.Creatures.Divert divert) && divert.m_Purpose == Game.Citizens.Purpose.PathFailed) ||
                              (PathOwners.TryGetComponent(walker, out Game.Pathfind.PathOwner walkerPath) && PathBad(walkerPath));
                if (failed && c.FailPasses < ushort.MaxValue)
                    c.FailPasses++;
                c.StillOutState = (byte)SkiDayTiming.StillOutOf(true, riding, waiting, failed);
            }

            /// <summary>Measures at a failure (o 0 gone, 1 retargeted, 2 expired). They run after the existing counters, before the learning:
            /// - where the citizen stood
            /// - the markers
            /// - why Leisure went (CitizenBehaviorSystem removes Leisure only for a citizen in a building without TravelPurpose, 1.6.2 :1149,
            /// and leaves these traces: HealthProblem :756-760, household MovingAway :698-703, TravelPurpose Sleeping :329-341,
            /// ResourceBuyer :417-432. LeisureSystem and DeathCheckSystem are the other removers)
            /// - the clock bin
            /// - the bound of an expiry
            /// - the closest approach
            /// - the hours on the road and the mode seen (departed) or "never left"
            /// - the car reserve and the distance band
            /// Gone and Retargeted are recorded at once. An expiry is recorded when its late watch
            /// ends. A departed failure books its door wait (RM.DoorN group 1 / RH.Door, DepartFrame → MoveFrame) or RM.NeverMovedFailed,
            /// so group-1 samples + NeverMovedFailed = departed failures. The first non-Leisure trip is FirstOtherTrip.</summary>
            private void Failure(ref SkiDayClaim c, int mb, int hb, int cls, int kind, int o, bool gone, bool inBuilding, bool atOrigin, bool at,
                                 bool hasTp, byte purpose)
            {
                bool departed = (c.Flags & ClaimFlag.Departed) != 0;
                SkiDayTiming.Place place = SkiDayTiming.PlaceOf(gone, inBuilding, atOrigin, at, departed);
                c.Place = (byte)place;
                c.EndFrame = Now;
                MeasureWrite.Bump(Measure, mb + RM.Fail + ((o * SkiDayTiming.PlaceCount + (int)place) * 3 + cls) * 2 + kind);
                Markers(mb + RM.FailMarker, cls, c);
                if (o < 2)
                {
                    bool hasTrip = FirstOtherTrip(c.Citizen, out byte trip);
                    bool movingAway = HouseholdMembers.TryGetComponent(c.Citizen, out HouseholdMember hm) && MovingAways.HasComponent(hm.m_Household);
                    SkiDayTiming.GoneWhy why = SkiDayTiming.WhyOf(gone, HealthProblems.HasComponent(c.Citizen), movingAway, hasTp, purpose, hasTrip, trip,
                                                                  ResourceBuyers.HasComponent(c.Citizen));
                    c.GoneWhy = (byte)why;
                    MeasureWrite.Bump(Measure, mb + RM.GoneWhy + (o * SkiDayTiming.GoneWhyCount + (int)why) * 3 + cls);
                }
                MeasureWrite.Bump(Measure, mb + RM.FailClock + o * 12 + SkiDayTiming.ClockBin(TimeOfDay));
                if (o == 2)
                    MeasureWrite.Bump(Measure, mb + RM.ExpiredBound + cls * 2 + ((c.Flags & ClaimFlag.DeadlineIsClosing) != 0 ? 1 : 0));
                MeasureWrite.Bump(Measure, mb + RM.Closest + cls * 4 + SkiDayTiming.ClosestBand(c.ClosestM));
                if (departed)
                {
                    PhaseHours(mb, hb, SkiDayTiming.Phase.RoadGone + o, cls, Now, c.DepartFrame);
                    MeasureWrite.Bump(Measure, mb + RM.ModeFailed + cls * SkiDayRules.ArrivalModes + (int)SkiDayRules.MainMode(c.Legs));
                    if (c.MoveFrame != 0u)   // group 1, departed failures that moved off
                        MeasureWrite.AddHours(Hours, Measure, mb + RM.DoorN + 3 + cls, hb + RH.Door + 3 + cls, HoursBetween(c.MoveFrame, c.DepartFrame));
                    else
                        MeasureWrite.Bump(Measure, mb + RM.NeverMovedFailed + cls);
                }
                else
                {
                    MeasureWrite.Bump(Measure, mb + RM.NeverLeftFailed + cls);
                }
                CarReserveAtEnd(c, mb);
                MeasureWrite.Bump(Measure, mb + RM.FailedBand + cls * SkiDayRules.DistanceBands + SkiDayRules.DistanceBand(c.DistanceM));
                if (o < 2)
                    Record(c, (byte)(o + 1), (byte)place, 255, 0u, 255);
            }

            /// <summary>For each marker set on the claim, one count at base + marker × 3 + cls.</summary>
            private void Markers(int baseIndex, int cls, in SkiDayClaim c)
            {
                for (int m = 0; m < SkiDayTiming.MarkerCount; m++)
                {
                    if (SkiDayTiming.HasMarker(c.Flags, c.Flags2, m))
                        MeasureWrite.Bump(Measure, baseIndex + m * 3 + cls);
                }
            }

            /// <summary>Car reserve × mode, counted once when a QUEUED car claim resolves (arrival or failure). Invariant: the block's sum =
            /// the queued car claims that resolved this month (not CarsEnqueued, which counts claims made). HeldAtHome is never set (bucket
            /// 0 cannot fill) and the unused block at RM 535 is never bumped. Both stay in the layout.</summary>
            private void CarReserveAtEnd(in SkiDayClaim c, int mb)
            {
                if (c.Class != (byte)SkiDayRules.TravelClass.Car || c.CarEnqueued != 1)
                    return;
                bool departed = (c.Flags & ClaimFlag.Departed) != 0;
                SkiDayTiming.CarReserve bucket = SkiDayTiming.CarReserveOf(departed, (c.Flags & ClaimFlag.HeldEver) != 0,
                                                                          (c.Flags & ClaimFlag.HeldAtHome) != 0);
                MeasureWrite.Bump(Measure, mb + RM.CarReserve + (int)bucket * SkiDayRules.ArrivalModes + (int)SkiDayRules.MainMode(c.Legs));   // bucket × 5 + mode
            }

            /// <summary>One phase sample: the hours from <paramref name="earlier"/> to <paramref name="later"/> (0 when not
            /// later), summed into the hour row and counted in RM.PhaseN.</summary>
            private void PhaseHours(int mb, int hb, int phase, int cls, uint later, uint earlier)
            {
                int i = phase * 3 + cls;
                MeasureWrite.AddHours(Hours, Measure, mb + RM.PhaseN + i, hb + i, HoursBetween(later, earlier));
            }

            private static double HoursBetween(uint later, uint earlier)
            {
                uint d = later - earlier;
                return (int)d > 0 ? SkiDayTiming.HoursFor(d) : 0.0;
            }

            /// <summary>One ended ski day into the ring (guards: a ring and its state exist, the slot is in range). Every field is copied
            /// from the claim, and FollowEndFrame is this pass for a followed guest (0 otherwise).</summary>
            private void Record(in SkiDayClaim c, byte outcome, byte place, byte exit, uint exitFrame, byte lateResult)
            {
                if (Ring.Length == 0 || RingState.Length < 2)
                    return;
                int slot = RingState[0];
                if ((uint)slot >= (uint)Ring.Length)
                    slot = 0;
                Ring[slot] = new ClaimRecord
                {
                    Citizen = c.Citizen,
                    Sign = c.Sign,
                    ClaimFrame = c.ClaimFrame,
                    Deadline = c.Deadline,
                    DepartFrame = c.DepartFrame,
                    RideFirstFrame = c.RideFirstFrame,
                    RideLastFrame = c.RideLastFrame,
                    ArrivalFrame = c.ArrivalFrame,
                    EndFrame = c.EndFrame,
                    ExitFrame = exitFrame,
                    Near500Frame = c.Near500Frame,
                    DistanceM = c.DistanceM,
                    ClosestM = c.ClosestM,
                    ClaimMinute = c.ClaimMinute,
                    RidePasses = c.RidePasses,
                    Class = c.Class,
                    Kind = c.Kind,
                    Outcome = outcome,
                    Place = place,
                    EndCause = outcome == 0 ? c.EndCause : (byte)255,
                    Exit = exit,
                    Legs = c.Legs,
                    Kinds = c.Kinds,
                    Flags = c.Flags,
                    Flags2 = c.Flags2,
                    GoneWhy = c.GoneWhy,
                    TurnPurpose = c.TurnPurpose,
                    LateResult = lateResult,
                    MoveFrame = c.MoveFrame,
                    FollowEndFrame = (c.FollowFlags & SkiDayTiming.FollowFlagFollowed) != 0 ? Now : 0u,
                    FollowRideFirst = c.FollowRideFirst,
                    WaitPasses = c.WaitPasses,
                    WaitNearPasses = c.WaitNearPasses,
                    FailPasses = c.FailPasses,
                    FollowRidePasses = c.FollowRidePasses,
                    RemoveWhy = c.RemoveWhy,
                    EndLive = c.EndLive,
                    MoveReason = c.MoveReason,
                    ExitAt = c.ExitAt,
                    FollowResult = c.FollowResult,
                    FollowFlags = c.FollowFlags,
                    FollowLegs = c.FollowLegs,
                    FollowKinds = c.FollowKinds,
                    StillOutState = c.StillOutState,
                };
                RingState[0] = (slot + 1) % Ring.Length;
                RingState[1] = RingState[1] + 1;
            }
        }

        /// <summary>Step A (always): lodge verdicts, capacity, area state. Step B (an area Open, a knob on, under
        /// ClaimsCap): the candidate walk over m_CandidateQuery's chunks and the claim. Step C (SkiDaySystem.Holders.cs): the pass holders'
        /// own plans, after step B in the same room and the same lots.</summary>
        [BurstCompile]
        private partial struct ClaimJob : IJob
        {
            // m_CandidateQuery's chunks and type handles. Leisure and TripNeeded are the claim's two writes.
            [ReadOnly] public NativeList<ArchetypeChunk> Chunks;
            [ReadOnly] public EntityTypeHandle EntityType;
            [ReadOnly] public ComponentTypeHandle<Citizen> CitizenType;
            public ComponentTypeHandle<Leisure> LeisureType;
            public BufferTypeHandle<TripNeeded> TripType;
            [ReadOnly] public ComponentTypeHandle<CurrentBuilding> CurrentBuildingType;
            [ReadOnly] public ComponentTypeHandle<HouseholdMember> HouseholdMemberType;
            [ReadOnly] public SharedComponentTypeHandle<UpdateFrame> UpdateFrameType;

            [ReadOnly] public ComponentLookup<Household> Households;
            [ReadOnly] public ComponentLookup<PropertyRenter> PropertyRenters;
            [ReadOnly] public BufferLookup<HouseholdCitizen> HouseholdCitizens;   // BudgetOf: the household's size
            [ReadOnly] public BufferLookup<Game.Economy.Resources> HouseholdMoney;   // BudgetOf: a tourist party's money
            public SkiBudgetRules.Refs Budget;
            [ReadOnly] public ComponentLookup<TouristHousehold> TouristHouseholds;
            [ReadOnly] public ComponentLookup<CommuterHousehold> CommuterHouseholds;
            [ReadOnly] public ComponentLookup<HomelessHousehold> HomelessHouseholds;
            [ReadOnly] public ComponentLookup<MovingAway> MovingAways;
            [ReadOnly] public ComponentLookup<AttendingEvent> AttendingEvents;
            [ReadOnly] public EntityStorageInfoLookup EntityLookup;   // AttendingEvent.IsActive (game 1.7)
            // step D: the Ski Bus's guests (SkiDaySystem.Bus.cs)
            public NativeList<BusStop> BusStops;
            [ReadOnly] public NativeList<BusHome> BusHomes;
            [ReadOnly] public NativeParallelHashMap<Entity, Entity> BusHomeStop;
            public NativeParallelHashMap<Entity, BusSeen> BusSeen;
            public NativeParallelHashMap<Entity, CarSeen> CarSeen;
            public NativeParallelHashMap<Entity, DriverSeen> DriverSeen;
            public NativeParallelHashSet<Entity> SkiHomes;
            public NativeList<NewDriver> NewDrivers;
            [ReadOnly] public BufferLookup<Renter> Renters;
            public int BusTurn;
            [ReadOnly] public ComponentLookup<LodgingSeeker> LodgingSeekers;
            [ReadOnly] public ComponentLookup<LodgingProvider> LodgingProviders;
            [ReadOnly] public ComponentLookup<HouseholdNeed> HouseholdNeeds;
            [ReadOnly] public ComponentLookup<CarKeeper> CarKeepers;
            [ReadOnly] public ComponentLookup<BicycleOwner> BicycleOwners;
            [ReadOnly] public ComponentLookup<Game.Vehicles.Bicycle> Bicycles;
            [ReadOnly] public ComponentLookup<Game.Vehicles.PersonalCar> PersonalCars;
            [ReadOnly] public ComponentLookup<Game.Vehicles.ParkedCar> ParkedCars;
            [ReadOnly] public BufferLookup<Game.Vehicles.OwnedVehicle> OwnedVehicles;
            [ReadOnly] public ComponentLookup<Game.Objects.Transform> Transforms;
            [ReadOnly] public ComponentLookup<Building> Buildings;
            [ReadOnly] public ComponentLookup<Destroyed> Destroyeds;
            [ReadOnly] public ComponentLookup<Deleted> Deleteds;
            [ReadOnly] public ComponentLookup<Game.Buildings.LeisureProvider> LeisureProviders;
            [ReadOnly] public ComponentLookup<SkiSeasonPass> SeasonPasses;   // a holder gets P = 1 (Candidate) where the pass is good
            [ReadOnly] public ComponentLookup<SkiSeasonPassArea> SeasonPassAreas;   // where the pass is good (absent = every area)
            [ReadOnly] public EntityStorageInfoLookup Exists;                       // the area that sold it can be gone
            public int SeasonKey;                                           // SkiMoneyRules.SeasonKeyOfDate at the schedule
            public int PassShare;   // 1.0.3 destination pass (SkiPassRules): the clamped SeasonPassShare (the prices are per area: AreaJob)

            [ReadOnly] public NativeArray<AreaJob> Areas;
            [ReadOnly] public NativeArray<LodgeJob> Lodges;
            [ReadOnly] public NativeArray<SiteOut> Sites;   // SiteJob's result, aligned with Lodges
            [ReadOnly] public NativeArray<byte> LineStops;  // LineStopJob's result, aligned with Lodges
            [ReadOnly] public NativeArray<SkiDayRules.ClassTrack> Tracks;
            [ReadOnly] public NativeArray<int> ActiveNow;
            [ReadOnly] public NativeArray<ResolveOut> Resolved;   // areas + 1, this pass's ResolveJob
            public NativeArray<byte> LodgeReject;   // SkiDayRules.LodgeReject, aligned with Lodges
            public NativeArray<byte> LodgePresale;  // 1 = passes, or would pass if it were active: the pre-season pass sale's lodges
            public NativeArray<ClaimOut> Out;       // areas
            public NativeList<SkiDayClaim> Claims;
            [ReadOnly] public NativeArray<int> LodgePool;   // 1.0.5 parking gate, aligned with Lodges: the parking pool, -1 = ungated (no census, depot, roadless)
            public NativeArray<int> PoolRoom;               // per pool: car guests that still fit (SkiDayRules.CarRoom), counted down per claim
            public NativeArray<int> PassStats;      // zeroed by the system before scheduling
            public NativeArray<int> Measure;        // areas × CM.Count, zeroed by the system before scheduling
            public NativeQueue<Entity>.ParallelWriter CarReserve;

            // step C: the pass holders' own plans
            [ReadOnly] public NativeList<ArchetypeChunk> HolderChunks;   // m_HolderQuery's, empty without a turn
            [ReadOnly] public ComponentTypeHandle<SkiSeasonPass> HolderPassType;
            [ReadOnly] public ComponentLookup<Game.Events.InDanger> Dangers;
            [ReadOnly] public NativeList<HolderCar> PlanCars;            // the plans handed over before this pass that need a car
            public NativeParallelHashSet<Entity> HolderSent;             // the holders sent today
            public NativeList<HolderPlan> Plans;                         // out: handed over by the next pass (HandPlans)
            public EntityQueryMask FreeMask;
            public int Turn;                                             // the slice of this pass, -1 = none

            // pass inputs
            public uint Now;
            public float TimeOfDay;
            public int DayKey;
            public SkiDayRules.Knobs Knobs;
            public byte RushOn;   // the powder-day rush option (SkiResortSettings.PowderRushOn), read once per pass
            public byte TiltOn;   // the morning tilt option (SkiResortSettings.MorningTiltOn), read once per pass
            public byte LineTrustOn;   // SkiDaySystem.m_LineTrustOn: 0 = no line stop counts and a depot in reach always wins
            public int LeisureInterval, BehaviorInterval, BehaviorOffset;
            public SkiDayRules.TripKnobs TripKnobs;   // the fit check's stay reserve
            // OwnDeadline's inputs, the same as ResolveJob's clock checks (LiveKnown 0: vanilla's deadline stands).
            [ReadOnly] public ComponentLookup<Worker> Workers;
            [ReadOnly] public ComponentLookup<Game.Citizens.Student> Students;
            [ReadOnly] public ComponentLookup<Game.City.Population> Populations;
            public Entity PopulationEntity;
            public byte LiveKnown;
            // Vanilla structs held by value go last: a game patch that resizes one shifts only these two.
            public Game.Prefabs.EconomyParameterData Economy;
            public TimeData TimeData;

            public void Execute()
            {
                int areaCount = math.min(Areas.Length, Out.Length);
                bool walk = StepA(areaCount) && (Knobs.LocalsPct > 0 || Knobs.TouristsPct > 0);
                for (int i = 0; i < PlanCars.Length; i++)
                    CarReserve.Enqueue(PlanCars[i].Citizen);
                bool bus = BusStops.Length > 0 && BusHomes.Length > 0;
                if (!walk && Turn < 0 && !bus)
                    return;
                if (Claims.Length >= Tuning.ClaimsCap)
                {
                    PassStats[Stat.CapReached] = 1;
                    return;
                }
                if (walk)
                    PassStats[Stat.WalkRan] = 1;
                var active = new NativeArray<int>(areaCount, Allocator.Temp);
                for (int a = 0; a < areaCount; a++)
                    active[a] = a < ActiveNow.Length ? ActiveNow[a] : 0;
                var ways = new NativeArray<SkiDayWays>(areaCount, Allocator.Temp);   // what each area has learned, once per pass
                for (int a = 0; a < areaCount; a++)
                    ways[a] = SkiDayWays.Of(TrackOf(a, SkiDayRules.TravelClass.Walk), TrackOf(a, SkiDayRules.TravelClass.Car), TrackOf(a, SkiDayRules.TravelClass.NoCarFar));
                var promised = new NativeParallelHashMap<Entity, int>(16, Allocator.Temp);   // household → cars enqueued this pass
                for (int i = 0; i < PlanCars.Length; i++)
                    Promise(promised, PlanCars[i].Household);
                if (walk)
                    StepB(areaCount, active, ways, promised);
                if (Turn >= 0)
                    StepC(areaCount, active, ways, promised);
                if (bus && Knobs.LocalsPct + Knobs.TouristsPct > 0)
                    StepD(areaCount, active, promised);
                promised.Dispose();
                ways.Dispose();
                active.Dispose();
            }

            /// <summary>Step A: lodges (every read guarded, live state), then per area the target lodges, capacity, claim hours and closing
            /// and the area state. Returns whether any area is Open.</summary>
            private bool StepA(int areaCount)
            {
                int lodges = math.min(Lodges.Length, LodgeReject.Length);
                // A lodge whose only failing check is NoLeisureTag (Tourism Overhaul removed its LeisureProvider: the park gate at max(6,
                // cells) people) stays in TargetLodges and Capacity. It is skipped only as a claim target (LodgeReject keeps NoLeisureTag, so
                // SkiDayTargets and the presale copy still skip it). Without this a busy gated lodge would flap the area to NoLodge every 512
                // frames.
                var gated = new NativeArray<byte>(lodges, Allocator.Temp);
                // The real lodges first, then the bus depots: a depot passes only with a passing hill lodge in its area (a mountain lodge
                // counts. A gated lodge counts too, as it stays in capacity).
                var hillLodges = new NativeArray<int>(areaCount, Allocator.Temp);
                for (int li = 0; li < lodges; li++)
                {
                    if (Lodges[li].IsDepot != 0)
                        continue;
                    Entity l = Lodges[li].Lodge;
                    bool hasB = Buildings.TryGetComponent(l, out Building b);
                    bool hasSite = li < Sites.Length && Sites[li].HasPosition != 0;
                    var facts = new SkiDayRules.LodgeFacts
                    {
                        IsLodgePrefab = true,   // both from CopyActiveLodgeInfo (lodge prefab, linked to a live sign)
                        OnLiveSign = true,
                        Active = hasB && !BuildingUtils.CheckOption(b, BuildingOption.Inactive),   // BuildingUtils.cs:351 (=)
                        Destroyed = Destroyeds.HasComponent(l) || Deleteds.HasComponent(l) || !hasB,
                        // the searchable tag a TO gate removes. A merged building is no guest destination in v1, so it never needs one
                        LeisureTagged = Lodges[li].Merged != 0 || LeisureProviders.HasComponent(l),
                        HasRoad = hasB && b.m_RoadEdge != Entity.Null,
                        NearestRunOrStationM = hasSite ? Sites[li].NearestRunOrStationM : float.PositiveInfinity,
                        NoRoadNeeded = Lodges[li].NoRoadNeeded != 0,   // a mountain lodge needs no road
                    };
                    SkiDayRules.LodgeReject verdict = SkiDayRules.CheckLodge(facts);
                    LodgeReject[li] = (byte)verdict;
                    if (li < LodgePresale.Length)
                    {
                        // The pre-season sale does not care whether the lodge is open today (closed off-season, or switched off).
                        var asOpen = facts;
                        asOpen.Active = true;
                        LodgePresale[li] = (byte)(verdict == SkiDayRules.LodgeReject.None ||
                                                  (verdict == SkiDayRules.LodgeReject.Inactive && SkiDayRules.CheckLodge(asOpen) == SkiDayRules.LodgeReject.None) ? 1 : 0);
                    }
                    if (verdict == SkiDayRules.LodgeReject.NoLeisureTag)
                    {
                        facts.LeisureTagged = true;   // would every OTHER check pass? (NoRoad, NotSlopeside still reject)
                        gated[li] = (byte)(SkiDayRules.CheckLodge(facts) == SkiDayRules.LodgeReject.None ? 1 : 0);
                    }
                    int hillArea = Lodges[li].Area;
                    if ((verdict == SkiDayRules.LodgeReject.None || gated[li] != 0) && hillArea >= 0 && hillArea < areaCount)
                        hillLodges[hillArea]++;
                }
                for (int li = 0; li < lodges; li++)
                {
                    if (Lodges[li].IsDepot == 0)
                        continue;
                    Entity l = Lodges[li].Lodge;
                    bool hasB = Buildings.TryGetComponent(l, out Building b);
                    int hillArea = Lodges[li].Area;
                    var facts = new SkiDayRules.LodgeFacts
                    {
                        IsLodgePrefab = true,   // from CopyActiveDepots (depot prefab, linked to a live sign)
                        OnLiveSign = true,
                        Active = hasB && !BuildingUtils.CheckOption(b, BuildingOption.Inactive),
                        Destroyed = Destroyeds.HasComponent(l) || Deleteds.HasComponent(l) || !hasB,
                        HasRoad = hasB && b.m_RoadEdge != Entity.Null,
                    };
                    int hills = hillArea >= 0 && hillArea < areaCount ? hillLodges[hillArea] : 0;
                    SkiDayRules.LodgeReject verdict = SkiDayRules.CheckDepot(facts, hills);
                    if (verdict == SkiDayRules.LodgeReject.None)
                        verdict = SkiDayRules.LodgeReject.NoBusRun;   // the stop works, and its guests ski at the lodge
                    LodgeReject[li] = (byte)verdict;
                    if (li < LodgePresale.Length)
                        LodgePresale[li] = 0;   // the pre-season sale pools households by the real lodges only
                }
                hillLodges.Dispose();

                bool anyOpen = false;
                // The city's half of the draw, once per pass. Without the economy or the population it is a town's (draw 1).
                int letThrough = LiveKnown != 0 && Populations.TryGetComponent(PopulationEntity, out Game.City.Population city)
                    ? SkiDayRules.LetThroughPct(city.m_Population, Economy.m_TrafficReduction)
                    : SkiDayRules.DrawLetThroughMax;
                for (int a = 0; a < areaCount; a++)
                {
                    AreaJob aj = Areas[a];
                    double draw = SkiDayRules.DrawPart(SkiDayRules.Draw(letThrough, aj.FreeRoom), aj.DrawPart);
                    // Targets = passing Base-road lodges, and Ski Bus Stops that work: a hill whose lodges have no road opens for the bus's guests.
                    // Capacity and tolerance = passing lodges (every one holds skiers)
                    int target = 0, tolerance = 0, claimable = 0, lineLodges = 0, busStops = 0;
                    long lodgeCapacity = 0;
                    int end = math.min(aj.LodgeStart + aj.LodgeCount, lodges);
                    for (int li = math.max(0, aj.LodgeStart); li < end; li++)
                    {
                        bool isGated = gated[li] != 0;   // NoLeisureTag only. Counted, never claimed
                        if (LodgeReject[li] == (byte)SkiDayRules.LodgeReject.NoBusRun)
                        {
                            target++;
                            busStops++;
                        }
                        if (LodgeReject[li] != (byte)SkiDayRules.LodgeReject.None && !isGated)
                            continue;
                        LodgeJob lj = Lodges[li];
                        if (lj.NoRoadNeeded == 0)
                        {
                            target++;
                            if (!isGated)
                                claimable++;
                            if (HasLine(li))
                                lineLodges++;
                        }
                        lodgeCapacity += math.max(0, lj.Capacity);
                        if (!isGated)
                            tolerance = math.max(tolerance, lj.PriceTolerance);   // = TryCopyPresaleInputs (passing lodges only)
                    }
                    bool night = aj.NightRunOpen != 0;
                    double capacity = SkiDayRules.Capacity(aj.RunsCapacity, (double)lodgeCapacity, target, aj.Powder, out SkiDayLimit limit);
                    int act = a < ActiveNow.Length ? ActiveNow[a] : 0;
                    // 1.0.5 parking gate. The area state follows the room without parking (carless guests still come when the lots are full);
                    // car guests check the room with parking (ClaimOut.CapacityPeople, the hub's number) and their pool's room.
                    capacity = SkiDayRules.CapacityWithLifts(capacity, aj.LiftPeople, ref limit);   // every guest rides the lifts
                    int capacityCarless = SkiDayRules.CapacityPeople(capacity);
                    int parkingPeople = ParkingPeopleOf(aj, act);
                    capacity = SkiDayRules.CapacityWithParking(capacity, parkingPeople, ref limit);
                    int capacityPeople = SkiDayRules.CapacityPeople(capacity);
                    bool hours = SkiDayRules.InClaimWindow(TimeOfDay, night, aj.DayClose);
                    bool hasClosing = SkiDayRules.TryClosingFrame(Now, TimeOfDay, night, out uint closing, aj.DayClose);
                    var facts = new SkiDayRules.AreaFacts
                    {
                        ScoreKnown = aj.ScoreKnown != 0,
                        WriteHeld = aj.WriteHeld != 0,
                        Efficiency = aj.Efficiency,
                        RunsCounted = aj.RunsCounted,
                        SkiDayLodges = target,
                        CutOff = aj.CutOff != 0,
                    };
                    SkiDayRules.AreaState state = SkiDayRules.AreaStateOf(facts, TimeOfDay, night, act, capacityCarless, aj.DayClose);
                    if (state == SkiDayRules.AreaState.Open && target > 0 && claimable == 0 && busStops == 0)
                        state = SkiDayRules.AreaState.Full;   // every target lodge is gated: no room to send a guest (not NoLodge)
                    Out[a] = new ClaimOut
                    {
                        CapacityPeople = capacityPeople,
                        TargetLodges = target,
                        LineLodges = lineLodges,
                        State = (byte)state,
                        Limit = (byte)limit,
                        ClaimHours = (byte)(hours ? 1 : 0),
                        ClosingFrame = hasClosing ? closing : 0u,
                        PriceTolerance = tolerance,
                        LodgeCapacity = (int)math.min(lodgeCapacity, (long)int.MaxValue),
                        CapacityCarless = capacityCarless,
                        ParkingPeople = parkingPeople,
                        LiftPeople = aj.LiftPeople,
                        ParkingFull = (byte)(parkingPeople >= 0 && parkingPeople <= act ? 1 : 0),
                        Draw = draw,
                        DrawPlaces = SkiDayRules.DrawPlaces(draw, aj.FreeRoom, aj.BeforeLoad + (a < Resolved.Length ? Resolved[a].Residents : 0)),
                    };
                    if (state == SkiDayRules.AreaState.Open)
                        anyOpen = true;
                }
                gated.Dispose();
                return anyOpen;
            }

            /// <summary>Step B: chunks not skipped (SkiDayTiming.SkipChunk). Per citizen: the cheap tests first (CheckCitizen), shopping, the
            /// origin, the car facts, the best area, one roll, the claim and the room countdown.</summary>
            private void StepB(int areaCount, NativeArray<int> active, NativeArray<SkiDayWays> ways, NativeParallelHashMap<Entity, int> promised)
            {
                uint leisureSlice = SkiDayRules.SliceOf(Now, LeisureInterval);
                // A decision is counted in the pools once: at its claim or at its LAST UNSKIPPED sighting before LeisureSystem takes it. The
                // pass one interval before that visit can itself skip the slice (the recent CBS window). Then an earlier pass is the last one
                // that sees it (SkiDayTiming.IsLastSighting). Once per pass for the 16 slices, not per chunk.
                uint lastMask = 0u;
                for (uint s = 0; s < 16u; s++)
                {
                    if (SkiDayTiming.IsLastSighting(s, Now, LeisureInterval, BehaviorInterval, BehaviorOffset))
                        lastMask |= 1u << (int)s;
                }
                // The reach prefilter: the positions every Open area could send a guest to (a superset of SkiDayTargets's targets). A citizen
                // whose building lies beyond ReachKm of all of them fails the reach test of every area in Candidate, so it is skipped before the
                // ten household reads. The walk then pays one chunk read and one Transform read per citizen, and the household work only for
                // the citizens near our targets (the outcome is the same: no claim, no pool entry past the reach test).
                var reachSites = new NativeList<float2>(16, Allocator.Temp);
                for (int a = 0; a < areaCount; a++)
                {
                    if (Out[a].State != (byte)SkiDayRules.AreaState.Open)
                        continue;
                    AreaJob aj = Areas[a];
                    int end = math.min(aj.LodgeStart + aj.LodgeCount, math.min(LodgeReject.Length, math.min(Sites.Length, Lodges.Length)));
                    for (int li = math.max(0, aj.LodgeStart); li < end; li++)
                    {
                        if (LodgeReject[li] == (byte)SkiDayRules.LodgeReject.None && Lodges[li].NoRoadNeeded == 0 && Sites[li].HasPosition != 0)
                            reachSites.Add(Sites[li].Xz);
                    }
                }
                for (int c = 0; c < Chunks.Length; c++)
                {
                    ArchetypeChunk chunk = Chunks[c];
                    PassStats[Stat.Chunks]++;
                    uint slice = chunk.GetSharedComponent(UpdateFrameType).m_Index;
                    if (SkiDayTiming.SkipChunk(slice, Now, LeisureInterval, BehaviorInterval, BehaviorOffset))
                    {
                        PassStats[slice == leisureSlice ? Stat.SkippedLeisure : Stat.SkippedBehavior]++;
                        continue;
                    }
                    bool last = slice < 16u && ((lastMask >> (int)slice) & 1u) != 0;
                    uint decisionFrame = SkiDayTiming.NextLeisureVisit(slice, Now, LeisureInterval);   // roll key
                    NativeArray<Entity> entities = chunk.GetNativeArray(EntityType);
                    NativeArray<Citizen> citizens = chunk.GetNativeArray(ref CitizenType);
                    NativeArray<Leisure> leisures = chunk.GetNativeArray(ref LeisureType);
                    BufferAccessor<TripNeeded> trips = chunk.GetBufferAccessor(ref TripType);
                    NativeArray<CurrentBuilding> buildings = chunk.GetNativeArray(ref CurrentBuildingType);
                    NativeArray<HouseholdMember> members = chunk.GetNativeArray(ref HouseholdMemberType);
                    for (int i = 0; i < entities.Length; i++)
                    {
                        Entity here = buildings[i].m_CurrentBuilding;
                        if (here != Entity.Null && Transforms.TryGetComponent(here, out Game.Objects.Transform at) && !NearAnySite(reachSites, at.m_Position.xz))
                        {
                            PassStats[Stat.OutOfReach]++;
                            continue;
                        }
                        PassStats[Stat.Walked]++;
                        if (Candidate(areaCount, active, ways, promised, last, decisionFrame, entities[i], citizens[i], i, leisures,
                                      trips[i], here, members[i].m_Household))
                        {
                            reachSites.Dispose();
                            return;   // ClaimsCap reached
                        }
                    }
                }
                reachSites.Dispose();
            }

            /// <summary>True when <paramref name="origin"/> lies within ReachKm of one of the sites (the same distance and test as SkiDayTargets
            /// and Candidate's reach check).</summary>
            private bool NearAnySite(NativeList<float2> sites, float2 origin)
            {
                for (int k = 0; k < sites.Length; k++)
                {
                    if (SkiDayRules.WithinReach(SkiDayRules.DistanceXZ(origin, sites[k]), Knobs.ReachKm))
                        return true;
                }
                return false;
            }

            /// <summary>One citizen. Returns true when ClaimsCap was reached (stop the walk).</summary>
            private bool Candidate(int areaCount, NativeArray<int> active, NativeArray<SkiDayWays> ways, NativeParallelHashMap<Entity, int> promised, bool last,
                                   uint decisionFrame, Entity e, Citizen citizen, int index, NativeArray<Leisure> leisures,
                                   DynamicBuffer<TripNeeded> trip, Entity cb, Entity hh)
            {
                Leisure leisure = leisures[index];
                // Test 1 (cheap, chunk arrays). Busy (PathInformation, Target, TravelPurpose, ResourceBuyer,
                // AttendingMeeting) and Ill (HealthProblem) are archetype exclusions of m_CandidateQuery:
                // false here. The household facts are read only when the cheap ones pass. CheckCitizen tests the cheap
                // ones first, so its verdict is the same either way.
                var facts = new SkiDayRules.CitizenFacts
                {
                    HasLeisure = true,
                    LeisureTargetNull = leisure.m_TargetAgent == Entity.Null,
                    TripCount = trip.Length,
                    HasCurrentBuilding = cb != Entity.Null,
                };
                bool tourist = false;
                TouristHousehold th = default;
                if (facts.LeisureTargetNull && facts.TripCount == 0 && facts.HasCurrentBuilding)
                {
                    // Test 2: household lookups. AtHome = the home rule (CitizenBehaviorSystem.cs:704-711, 1.6.2
                    // :722-733). A tourist only in a real hotel: LodgingProvider AND a PropertyRenter whose property is
                    // this building (cruise terminals rent nothing).
                    tourist = TouristHouseholds.TryGetComponent(hh, out th);
                    facts.HouseholdTourist = tourist;
                    facts.HouseholdCommuter = CommuterHouseholds.HasComponent(hh) ||
                                              (Households.TryGetComponent(hh, out Household household) &&
                                               (household.m_Flags & HouseholdFlags.Commuter) != 0) ||
                                              (citizen.m_State & CitizenFlags.Commuter) != 0;
                    facts.HouseholdHomeless = HomelessHouseholds.HasComponent(hh);
                    facts.HouseholdMovingAway = MovingAways.HasComponent(hh);
                    facts.HouseholdLodgingSeeker = LodgingSeekers.HasComponent(hh);
                    facts.HouseholdOnOuting = AttendingEvents.TryGetComponent(hh, out AttendingEvent ev) && ev.IsActive(EntityLookup, Deleteds);
                    if (tourist)
                    {
                        facts.AtHome = th.m_Hotel != Entity.Null && LodgingProviders.HasComponent(th.m_Hotel) &&
                                       PropertyRenters.TryGetComponent(th.m_Hotel, out PropertyRenter hotel) && hotel.m_Property == cb;
                    }
                    else
                    {
                        facts.AtHome = PropertyRenters.TryGetComponent(hh, out PropertyRenter home) && home.m_Property == cb;
                    }
                }
                SkiDayRules.Reject reject = SkiDayRules.CheckCitizen(facts, out SkiDayRules.GuestKind who);
                int rejectSlot = Stat.RejectBase + (int)reject;
                if (rejectSlot >= Stat.RejectBase && rejectSlot <= Stat.RejectBase + 8)
                    PassStats[rejectSlot]++;
                if (reject != SkiDayRules.Reject.None)
                    return false;

                // Test 3: adults and elderly shop first when the household has a need (CitizenBehaviorSystem.cs
                // :759-773, 1.6.2 :788-801).
                CitizenAge age = citizen.GetAge();
                if ((age == CitizenAge.Adult || age == CitizenAge.Elderly) && HouseholdNeeds.TryGetComponent(hh, out HouseholdNeed need) &&
                    need.m_Resource != Resource.NoResource)
                {
                    if (last)
                        PassStats[Stat.ShoppingNeed]++;
                    return false;
                }
                // Test 4: the origin's position (home or hotel building).
                if (!Transforms.TryGetComponent(cb, out Game.Objects.Transform originT))
                    return false;
                float2 origin = originT.m_Position.xz;

                // Car facts. FreeCars = HouseholdBehaviorSystem.GetFreeCar's test (:502-518, 1.6.2 :504-520)
                // counted. The skip rules are the reserve job's (CitizenBehaviorSystem.cs:67, 1.6.2 :68).
                bool child = age == CitizenAge.Child;
                CarFacts(e, hh, child, promised, out bool holdsParkedCar, out bool householdFreeCar);
                bool withCar = holdsParkedCar || householdFreeCar;
                if (last)
                    CountFresh(who, withCar);

                // A resident household that holds this season's pass is not deterred by the ticket price (P = 1 in the chance: the pass is
                // sunk cost). Tourists never hold one. A Declined standing or a pass of an older season is a plain price-sensitive household.
                // Where the pass is good: ValidAt.
                SkiSeasonPass pass = default;
                bool passHolder = who == SkiDayRules.GuestKind.Resident && SeasonPasses.TryGetComponent(hh, out pass) &&
                                  SkiMoneyRules.PassStandingOf(true, pass.m_SeasonKey, pass.m_Flags, SeasonKey) == SkiMoneyRules.PassStanding.Holder;
                HeldPass held = passHolder ? PassOf(hh, pass) : default;
                // A holder skis once a day. One who plans a day today (SkiPassDayRules) goes for sure when his leisure time comes before the hour of
                // the plan. Without a plan, or once the hours of the plans are over, he decides as before.
                bool planned = false;
                double planRoll = 1.0;
                if (passHolder)
                {
                    if (HolderSent.Contains(e))
                        return false;
                    planRoll = SkiPassDayRules.DayRoll(SkiPassDayRules.PersonKey(citizen.m_PseudoRandom, citizen.m_BirthDay), DayKey);
                    planned = SkiPassDayRules.PlanHours(TimeOfDay * 24.0) && FirstPlan(areaCount, planRoll, held) >= 0;
                }

                uint ownDeadline = OwnDeadline(e, citizen, leisure.m_LastPossibleFrame);

                // The best area: one roll against the best area's chance only.
                int bestA = -1, bestLi = -1;
                byte bestCls = 0;
                double bestP = 0.0, bestD = double.PositiveInfinity, bestP0 = 0.0;   // bestP0: the winner's chance without the rush
                EntityRef bestSign = default;
                int bestAttraction = 0;
                bool bestOffDayOnly = false;   // the winner fits only with the off-day deadline (the measure)
                bool bestLine = false;           // the winner is a lodge with a line stop near it, for a guest without a car
                bool bestRedirected = false;     // 1.0.5: the winner's nearest lot was full, this lodge has room
                bool bestRides = false;          // the winner leaves the car at home: every lot in reach was full
                bool leaving = false;
                double budget = 0.0;   // read once, at the first area that has room for this guest
                int judgedA = -1;      // the first area whose ticket price this guest judged, also with a chance of 0
                bool bestOnPass = false;   // the winner's price is paid: no part in the hub's mix of guests who judge the ticket
                bool inTime = false;       // some area's trip fits this guest's day
                var tooLong = new FixedList128Bytes<int>();   // the areas whose trip is too long for it (counted after the loop)
                for (int a = 0; a < areaCount; a++)
                {
                    ClaimOut co = Out[a];
                    if (co.State != (byte)SkiDayRules.AreaState.Open)
                        continue;
                    if ((who == SkiDayRules.GuestKind.Resident ? Knobs.LocalsPct : Knobs.TouristsPct) <= 0)
                        continue;   // a knob at 0 turns its kind off
                    if (planned && (!PlansAt(a, planRoll, held) || !HolderRoom(a)))
                        continue;   // the plan is for the area of the pass, in the holders' part of its room
                    if (tourist && th.m_LeavingTime != 0 && th.m_LeavingTime <= co.ClosingFrame)
                    {
                        leaving = true;   // a Tourism Overhaul stay that ends before closing
                        continue;
                    }
                    AreaJob aj = Areas[a];
                    bool holderHere = passHolder && ValidAt(aj, held);
                    // The target, its parking space and the trip (SkiDayTargets.Pick). Car guests count against the room with parking, the others
                    // against the room without it.
                    SkiDayPick pick = TargetsOf(aj, origin, withCar).Pick(new SkiDayGuest
                    {
                        Child = child, HoldsCar = holdsParkedCar, FreeCar = householdFreeCar, LineRule = LineTrustOn != 0, ReachKm = Knobs.ReachKm,
                        Room = SkiDayRules.HasRoom(active[a], co.CapacityCarless), RoomByCar = SkiDayRules.HasRoom(active[a], co.CapacityPeople),
                        Now = Now, OwnDeadline = ownDeadline, ClosingFrame = co.ClosingFrame, StayHours = TripKnobs.StayHours,
                    }, ways[a]);
                    if (pick.Target < 0)
                    {
                        if (pick.NoSpace && last)
                        {
                            co.ParkingRefused++;
                            Out[a] = co;
                        }
                        continue;
                    }
                    int li = pick.Target;
                    float d = pick.DistanceM;
                    SkiDayRules.TravelClass cls = pick.Class;
                    if (budget == 0.0)
                        budget = BudgetOf(hh, tourist);
                    double guestWorth = SkiBudgetRules.GuestWorth(aj.Worth, budget);
                    double word = aj.WordOfMouth * aj.StarDraw;
                    if (aj.Specialties != 0)
                    {
                        uint skier = SkiCarrierRules.SkierHash(citizen.m_PseudoRandom, citizen.m_BirthDay);
                        byte tier = SkiCarrierRules.TierOf(skier);
                        word *= SpecialtyRules.Factor(aj.Specialties, tourist, age == CitizenAge.Child || age == CitizenAge.Teen,
                                                      tier >= SkiCarrierRules.TierBlack, tier == SkiCarrierRules.TierGreen, SkiCarrierRules.BoardOf(skier) != SkiCarrierRules.BoardNone, TimeOfDay * 24.0, !withCar);
                    }
                    if (!pick.Fits)
                    {
                        if (last && TooLate(a, pick, who, aj, guestWorth, word, ownDeadline, co.ClosingFrame,
                                            holderHere || (tourist && DestPassAt(hh, aj, co.PriceTolerance))) &&   // measure only
                            tooLong.Length < tooLong.Capacity)
                            tooLong.Add(a);
                        continue;
                    }
                    inTime = true;
                    // The area's price tolerance and school factor. A tourist party on a destination pass this season (SkiPassRules, the
                    // area's tolerance prices its fee) gets P = 1 like a resident holder: the ticket price does not deter it.
                    bool onPass = holderHere || (tourist && DestPassAt(hh, aj, co.PriceTolerance));
                    double p = SkiDayRules.Chance(who, aj.Attraction, d / 1000.0, aj.OpenShare, aj.Powder, aj.Ticket,
                                                  co.PriceTolerance, aj.SchoolFactor, pick.Trust, Knobs, onPass, aj.GroomFactor, aj.Worth, guestWorth);
                    if (judgedA < 0 && !onPass)
                        judgedA = a;
                    p = SkiDayRules.WithWordOfMouth(p, word);
                    p = SkiDayRules.WithTilt(p, TiltOf(who, aj));   // exactly p with the tilt off (and for tourists)
                    double p0 = p;   // the rush's base: the chance with the tilt, without the rush (SkiDays [rush] measures the rush alone)
                    p = SkiDayRules.WithRush(p, RushOf(who, aj));   // exactly p with the rush off
                    if (who == SkiDayRules.GuestKind.Resident)
                    {
                        double draw = SkiDayRules.DrawNow(co.Draw, co.DrawPlaces);   // 1 once the hill has no place left for it
                        p = SkiDayRules.WithDraw(p, draw);   // last of all: exactly p with a draw of 1
                        p0 = SkiDayRules.WithDraw(p0, draw);
                    }
                    if (!SkiDayRules.IsBetter(p, d, aj.SignRef, aj.Attraction, bestP, bestD, bestSign, bestAttraction))
                        continue;
                    bestP0 = p0;
                    bestA = a;
                    bestLi = li;
                    bestRedirected = pick.Redirected;
                    bestRides = pick.LeavesCar;
                    bestLine = pick.Line;
                    bestCls = (byte)cls;
                    bestOnPass = onPass;
                    bestP = p;
                    bestD = d;
                    bestSign = aj.SignRef;
                    bestAttraction = aj.Attraction;
                    bestOffDayOnly = !SkiDayRules.ClaimFits(Now, leisure.m_LastPossibleFrame, co.ClosingFrame, pick.Hours, TripKnobs.StayHours);
                }
                if (leaving && last)
                    PassStats[Stat.LeavingToday]++;
                for (int i = 0; i < tooLong.Length; i++)
                {
                    ClaimOut far = Out[tooLong[i]];
                    far.TooLong += SkiDayRules.CountsTooLong(true, inTime) ? 1 : 0;
                    Out[tooLong[i]] = far;
                }
                if (bestA < 0 || bestLi < 0 || bestLi >= Lodges.Length)
                {
                    // Priced out in full (a chance of 0): still one of the guests the hub's average counts
                    if (last && judgedA >= 0)
                        MeasureWrite.Bump(Measure, judgedA * CM.Count + CM.Budget + SkiBudgetRules.Row(tourist, budget));
                    return false;
                }

                // One roll per decision. Residents: keyed on the LeisureSystem visit that takes this decision.
                // Tourists: once per party per game day.
                double roll = who == SkiDayRules.GuestKind.Resident
                    ? SkiDayRules.ResidentRoll(e.Index, e.Version, decisionFrame)
                    : SkiDayRules.TouristRoll(hh.Index, hh.Version, DayKey);
                ClaimOut won = Out[bestA];
                if (planned)
                    bestP = bestP0 = 1.0;
                bool rushed = bestP != bestP0;   // the rush moved this decision's chance (exactly equal with the rush off or outside it)
                if (!SkiDayRules.Hit(roll, bestP))
                {
                    if (last)
                    {
                        if (rushed)
                        {
                            won.RushDecisions++;
                            won.RushChanceSum += bestP;
                            won.RushBaseSum += bestP0;
                        }
                        won.Pool++;   // a decision enters a pool once: at its claim or at its last sighting
                        won.PoolChanceSum += bestP;   // the pool's mean chance
                        if (!bestOnPass)
                            MeasureWrite.Bump(Measure, bestA * CM.Count + CM.Budget + SkiBudgetRules.Row(tourist, budget));
                        if (tourist)
                            won.PoolTourists++;
                        Out[bestA] = won;
                    }
                    return false;
                }

                // The claim: LeisureSystem's own two writes (LeisureSystem.cs:398-405, 1.6.2 :392-399), the
                // deadline = min(own, closing), own being vanilla's or bedtime on a day off. Nothing else. No structural change.
                Entity lodge = Lodges[bestLi].Lodge;
                uint deadline = SkiDayRules.ClaimDeadline(ownDeadline, won.ClosingFrame);
                SkiDayClaim byBus = default;
                bool parks = (bestCls == (byte)SkiDayRules.TravelClass.Car || bestRides) &&
                             ParksAtStation(bestA, hh, e, cb, origin, (float)bestD, holdsParkedCar, bestRides, ownDeadline, tourist, th, out byBus);
                if (parks)
                {
                    lodge = byBus.Lodge;
                    deadline = leisure.m_LastPossibleFrameSkippingWork = byBus.Deadline;
                    bestCls = byBus.Class;
                    bestD = byBus.DistanceM;
                    bestLine = bestRedirected = bestRides = false;
                    byBus.Planned = (byte)(planned ? 1 : 0);
                    NewDrivers.Add(new NewDriver { Citizen = e, Station = lodge });
                    won.SentBus++;
                }
                if (bestLine)
                    won.SentLine++;
                if (bestOffDayOnly)
                    won.SentOffDay++;
                leisure.m_TargetAgent = lodge;
                leisure.m_LastPossibleFrame = deadline;
                leisures[index] = leisure;
                trip.Add(new TripNeeded { m_TargetAgent = lodge, m_Purpose = Game.Citizens.Purpose.Leisure, m_Priority = 128 });
                // The car-reserve queue only for a Car-class claim without a parked car (WorkerSystem's handshake,
                // WorkerSystem.cs:450-454). The reserve job re-checks child / keeper / bicycle (CitizenBehaviorSystem.cs:67).
                // 1.0.5 parking gate: a car claim takes one place in its pool (one car per guest).
                if (bestCls == (byte)SkiDayRules.TravelClass.Car && bestLi < LodgePool.Length && LodgePool[bestLi] >= 0 &&
                    LodgePool[bestLi] < PoolRoom.Length)
                    PoolRoom[LodgePool[bestLi]] = PoolRoom[LodgePool[bestLi]] - 1;
                if (bestRedirected)
                    won.ParkingRedirected++;
                if (bestRides)
                    won.ParkingRides++;
                bool enqueue = bestCls == (byte)SkiDayRules.TravelClass.Car && !holdsParkedCar;
                if (enqueue)
                {
                    CarReserve.Enqueue(e);
                    Promise(promised, hh);
                    won.CarsEnqueued++;
                }
                if (parks && !holdsParkedCar)
                {
                    CarReserve.Enqueue(e);
                    Promise(promised, hh);
                }
                if (bestA < active.Length)
                    active[bestA]++;   // in-job countdown: one pass cannot overshoot
                FoundAWay(e);
                SkiHomes.Add(hh);
                Claims.Add(parks ? byBus : new SkiDayClaim
                {
                    Citizen = e,
                    Lodge = lodge,
                    Sign = Areas[bestA].Sign,
                    Origin = cb,
                    ClaimFrame = Now,
                    Deadline = deadline,
                    ArrivalFrame = 0u,
                    DistanceM = (float)bestD,
                    Class = bestCls,
                    Kind = (byte)who,
                    State = 0,
                    CarEnqueued = (byte)(enqueue ? 1 : 0),
                    // The claim stores the clock, the lodge's position for the closest approach, and what bound the deadline. SkiDayTargets only
                    // picks a lodge with a position, so NaN is never stored in practice. A tie counts as closing. Every other new field starts at 0.
                    ClaimMinute = (ushort)SkiDayTiming.MinuteOfDay(TimeOfDay),
                    ClosestM = float.PositiveInfinity,
                    LodgeXz = bestLi < Sites.Length && Sites[bestLi].HasPosition != 0 ? Sites[bestLi].Xz : new float2(float.NaN, float.NaN),
                    Flags = deadline == won.ClosingFrame ? ClaimFlag.DeadlineIsClosing : (byte)0,
                    // "not read" / "none" / "n/a". Every other new field starts at 0.
                    RemoveWhy = 255,
                    MoveReason = 255,
                    ExitAt = 255,
                    Line = (byte)(bestLine ? 1 : 0),
                    FirstStopM = float.NaN,   // not seen
                    Fare = -1,                // not read
                    Planned = (byte)(planned ? 1 : 0),
                });
                if (passHolder)
                    HolderSent.Add(e);
                if (planned)
                {
                    won.HolderPicked++;
                    won.HolderSent++;
                }
                won.Pool++;
                won.PoolChanceSum += bestP;
                if (!bestOnPass)
                    MeasureWrite.Bump(Measure, bestA * CM.Count + CM.Budget + SkiBudgetRules.Row(tourist, budget));
                if (rushed)
                {
                    won.RushDecisions++;
                    won.RushClaims++;
                    won.RushChanceSum += bestP;
                    won.RushBaseSum += bestP0;
                }
                MeasureWrite.Bump(Measure, bestA * CM.Count + CM.SentBand + bestCls * SkiDayRules.DistanceBands + SkiDayRules.DistanceBand(bestD));
                if (tourist)
                {
                    won.PoolTourists++;
                    won.SentTourists++;
                }
                else
                {
                    won.DrawPlaces--;
                }
                won.Sent++;
                if (bestCls == (byte)SkiDayRules.TravelClass.Walk)
                    won.SentWalk++;
                else if (bestCls == (byte)SkiDayRules.TravelClass.Car)
                    won.SentCar++;
                else
                    won.SentNoCar++;
                if (won.HasFirst == 0)
                {
                    won.HasFirst = 1;
                    won.FirstClass = bestCls;
                    won.FirstKind = (byte)who;
                    won.FirstChance = bestP;
                    won.FirstDistM = (float)bestD;
                    won.FirstLodge = lodge;
                }
                Out[bestA] = won;
                if (!last)
                    CountFresh(who, withCar);   // a decision claimed before its last sighting is never seen there again
                PassStats[Stat.Claimed]++;
                if (Claims.Length >= Tuning.ClaimsCap)
                {
                    PassStats[Stat.CapReached] = 1;
                    return true;
                }
                return false;
            }

            /// <summary>The guest's budget (SkiBudgetRules). A resident: the household's income (the game writes it into Household) and rent, both of
            /// components this job reads anyway, and its size. A tourist: the party's money and size. Anything missing gives 1.</summary>
            private double BudgetOf(Entity hh, bool tourist)
            {
                if (!HouseholdCitizens.TryGetBuffer(hh, out DynamicBuffer<HouseholdCitizen> people))
                    return 1.0;
                if (tourist)
                    return HouseholdMoney.TryGetBuffer(hh, out DynamicBuffer<Game.Economy.Resources> purse)
                        ? SkiBudgetRules.Tourist(EconomyUtils.GetResources(Resource.Money, purse), people.Length, Budget) : 1.0;
                return Households.TryGetComponent(hh, out Household household)
                    ? SkiBudgetRules.Resident(household.m_Income, PropertyRenters.TryGetComponent(hh, out PropertyRenter home) ? home.m_Rent : 0, people.Length, Budget) : 1.0;
            }

            private void CountFresh(SkiDayRules.GuestKind who, bool withCar)
            {
                PassStats[who == SkiDayRules.GuestKind.Tourist ? Stat.FreshTourists : Stat.FreshLocals]++;
                if (withCar)
                    PassStats[Stat.FreshWithCar]++;
            }

            /// <summary>Measure only (the decision is refused exactly as before). It covers a decision that passed reach, room and class at area
            /// <paramref name="a"/> but whose trip + the stay reserve (TripKnobs.StayHours, 2 h by default) does not fit. The measure counts it
            /// once at its last sighting (as the pool counts it), by the deadline that is too early (FitVerdict) and class. It uses the chance
            /// the decision would have had here (the same Chance call as an accepted decision). A decision refused here and sent to another area
            /// counts here too, so "expected ski days lost" is an upper bound. Returns whether the learned trip is what is too long (the best speed
            /// would make it): the caller counts it (CountsTooLong) once it knows whether another area is in time.</summary>
            /// <summary>The deadline the fit check and the claim read: vanilla's, raised to bedtime for a worker or student on a day off
            /// (SkiDayRules.OffDayDeadline). IsTodayOffDay is also the student coin (StudentSystem.cs:316). Worker first, as vanilla reads them.</summary>
            private uint OwnDeadline(Entity e, Citizen z, uint vanilla)
            {
                if (LiveKnown == 0)
                    return vanilla;
                bool isWorker = Workers.TryGetComponent(e, out Worker wk);
                bool isStudent = Students.TryGetComponent(e, out Game.Citizens.Student st);
                if (!isWorker && !isStudent)
                    return vanilla;
                int population = Populations.TryGetComponent(PopulationEntity, out Game.City.Population p) ? p.m_Population : 0;
                if (!WorkerSystem.IsTodayOffDay(z, ref Economy, Now, TimeData, population))
                    return vanilla;
                float2 sleep = CitizenBehaviorSystem.GetSleepTime(e, z, ref Economy, isWorker, wk, isStudent, st);
                return SkiDayRules.OffDayDeadline(vanilla, Now, TimeOfDay, sleep.x);
            }

            /// <summary>1.0.3 destination pass: the tourist household is on one this season at an area of this price tolerance
            /// (SkiPassRules.OnDestPass, the same roll and share as the ticket gate).</summary>
            private bool DestPassAt(Entity hh, in AreaJob aj, int tolerance)
            {
                int fee = SkiPassRules.DestFee(aj.PassEarly, aj.Ticket);
                double share = SkiPassRules.DestShare(PassShare, aj.PassEarly, aj.PassTicket, SkiDayRules.PriceFactor(fee, tolerance, aj.Worth));
                return SkiPassRules.OnDestPass(hh.Index, hh.Version, SeasonKey, share);
            }

            private bool TooLate(int a, in SkiDayPick pick, SkiDayRules.GuestKind who, in AreaJob aj, double guestWorth, double word,
                                 uint vanillaDeadline, uint closingFrame, bool passHolder)
            {
                SkiDayRules.TravelClass cls = pick.Class;
                float d = pick.DistanceM;
                SkiDayRules.Fit fit = SkiDayRules.FitVerdict(Now, vanillaDeadline, closingFrame, pick.Hours, TripKnobs.StayHours);
                MeasureWrite.Bump(Measure, a * CM.Count + (fit == SkiDayRules.Fit.NoTimeBeforeOwnDeadline ? CM.TooLateOwn : CM.TooLateClosing) + (int)cls);
                ClaimOut co = Out[a];
                co.TooLateLine += pick.Line ? 1 : 0;
                bool tooLong = SkiDayRules.ClaimFits(Now, vanillaDeadline, closingFrame, SkiDayRules.BestTripHours(d, cls), TripKnobs.StayHours);
                double p = SkiDayRules.WithRush(SkiDayRules.WithTilt(SkiDayRules.WithWordOfMouth(
                    SkiDayRules.Chance(who, aj.Attraction, d / 1000.0, aj.OpenShare, aj.Powder, aj.Ticket,
                                       co.PriceTolerance, aj.SchoolFactor, pick.Trust, Knobs, passHolder, aj.GroomFactor, aj.Worth, guestWorth), word), TiltOf(who, aj)),
                    RushOf(who, aj));
                co.TooLateChanceSum += who == SkiDayRules.GuestKind.Resident ? SkiDayRules.WithDraw(p, SkiDayRules.DrawNow(co.Draw, co.DrawPlaces)) : p;
                Out[a] = co;
                return tooLong;
            }

            /// <summary>The rush factor of this pass for the area (1 = none). The clock is the pass's TimeOfDay in hours.</summary>
            private double RushOf(SkiDayRules.GuestKind who, in AreaJob aj)
                => SkiDayRules.RushFactor(who, aj.RushPowder, TimeOfDay * 24.0, RushOn != 0);

            /// <summary>The morning tilt of this pass for the area (1 = none: off, a tourist, or outside the claim window).</summary>
            private double TiltOf(SkiDayRules.GuestKind who, in AreaJob aj)
                => SkiDayRules.MorningTilt(who, TimeOfDay * 24.0, aj.NightRunOpen != 0, TiltOn != 0, aj.DayClose);

            /// <summary>The household's cars without a keeper (OwnedVehicle entries whose PersonalCar.m_Keeper is
            /// Null: HouseholdBehaviorSystem.GetFreeCar's test, counted).</summary>
            private int FreeCars(Entity hh)
            {
                if (!OwnedVehicles.TryGetBuffer(hh, out DynamicBuffer<Game.Vehicles.OwnedVehicle> owned))
                    return 0;
                int free = 0;
                for (int j = 0; j < owned.Length; j++)
                {
                    if (PersonalCars.TryGetComponent(owned[j].m_Vehicle, out Game.Vehicles.PersonalCar car) && car.m_Keeper == Entity.Null)
                        free++;
                }
                return free;
            }

            /// <summary>A real lodge with a served line stop near it (LineStopJob), while the rule is on.</summary>
            private bool HasLine(int li) => LineTrustOn != 0 && li >= 0 && li < LineStops.Length && LineStops[li] != 0 && Lodges[li].IsDepot == 0;

            /// <summary>1.0.5: a lodge whose parking pool has room for one more car guest, or one without a gate.</summary>
            private bool CarFits(int li)
            {
                int pool = li >= 0 && li < LodgePool.Length ? LodgePool[li] : -1;
                return pool < 0 || pool >= PoolRoom.Length || PoolRoom[pool] > 0;
            }

            /// <summary>1.0.5: the area's parking term = guests on the hill or on the way now + the room of every distinct pool of its target
            /// lodges. -1 (ungated) when a target lodge has no gate (no census yet) or no target lodge has a pool. A depot's guests need no
            /// space at a lodge, so a depot is skipped.</summary>
            private int ParkingPeopleOf(AreaJob aj, int act)
            {
                int end = math.min(aj.LodgeStart + aj.LodgeCount, math.min(LodgeReject.Length, math.min(Lodges.Length, LodgePool.Length)));
                var seen = new FixedList64Bytes<int>();
                long room = 0;
                bool any = false;
                for (int li = math.max(0, aj.LodgeStart); li < end; li++)
                {
                    if (!SkiDayRules.ParksGuests(LodgeReject[li] == (byte)SkiDayRules.LodgeReject.None, Lodges[li].NoRoadNeeded != 0, Lodges[li].IsDepot != 0))
                        continue;
                    int pool = LodgePool[li];
                    if (pool < 0 || pool >= PoolRoom.Length)
                        return -1;
                    any = true;
                    if (seen.Contains(pool))
                        continue;
                    if (seen.Length < seen.Capacity)
                        seen.Add(pool);
                    room += math.max(0, PoolRoom[pool]);
                }
                return any ? (int)math.min((long)act + room, 1000000L) : -1;
            }

            /// <summary>The nearest targets of an area from the origin (straight line, xz): lodges at a road.</summary>
            private SkiDayTargets TargetsOf(in AreaJob aj, float2 origin, bool withCar)
            {
                SkiDayTargets near = SkiDayTargets.None;
                int end = math.min(aj.LodgeStart + aj.LodgeCount, math.min(LodgeReject.Length, math.min(Sites.Length, Lodges.Length)));
                for (int li = math.max(0, aj.LodgeStart); li < end; li++)
                    near.Add(li, LodgeReject[li] == (byte)SkiDayRules.LodgeReject.None, Lodges[li].NoRoadNeeded != 0, Sites[li].HasPosition != 0,
                             SkiDayRules.DistanceXZ(origin, Sites[li].Xz), withCar && CarFits(li), HasLine(li));
                return near;
            }

            private SkiDayRules.ClassTrack TrackOf(int a, SkiDayRules.TravelClass cls)
            {
                int ti = SkiDayTiming.TrackIndex(a, (byte)cls);
                return ti >= 0 && ti < Tracks.Length ? Tracks[ti] : SkiDayRules.NewTrack(cls);
            }
        }

        /// <summary>Once per load, before the first claims: the claims are memory only, so the residents who were on the way or at a lodge when the
        /// game was saved are found here (Leisure aimed at a lodge or depot of the snapshot).</summary>
        [BurstCompile]
        private struct FindBeforeLoadJob : IJob
        {
            [ReadOnly] public NativeList<ArchetypeChunk> Chunks;
            [ReadOnly] public EntityTypeHandle EntityType;
            [ReadOnly] public ComponentLookup<Leisure> Leisures;
            [ReadOnly] public ComponentLookup<HouseholdMember> HouseholdMembers;
            [ReadOnly] public ComponentLookup<TouristHousehold> TouristHouseholds;
            [ReadOnly] public NativeParallelHashMap<Entity, int> LodgeIndex;
            public NativeList<Entity> Guests;

            public void Execute()
            {
                Guests.Clear();
                for (int c = 0; c < Chunks.Length; c++)
                {
                    NativeArray<Entity> citizens = Chunks[c].GetNativeArray(EntityType);
                    for (int i = 0; i < citizens.Length; i++)
                    {
                        if (Leisures.TryGetComponent(citizens[i], out Leisure l) && LodgeIndex.ContainsKey(l.m_TargetAgent) &&
                            HouseholdMembers.TryGetComponent(citizens[i], out HouseholdMember hm) && !TouristHouseholds.HasComponent(hm.m_Household))
                            Guests.Add(citizens[i]);
                    }
                }
            }
        }

        /// <summary>Each pass while the list is not empty: a guest whose ski day is over (no Leisure, or aimed elsewhere) leaves it and gives his
        /// place back (SkiDayRules.DrawPlaces). Writes AreaJob.BeforeLoad and the list. At most a few hundred lookups, and none once they are home.</summary>
        [BurstCompile]
        private struct CountBeforeLoadJob : IJob
        {
            [ReadOnly] public ComponentLookup<Leisure> Leisures;
            [ReadOnly] public NativeArray<LodgeJob> Lodges;
            [ReadOnly] public NativeParallelHashMap<Entity, int> LodgeIndex;
            public NativeList<Entity> Guests;
            public NativeArray<AreaJob> Areas;

            public void Execute()
            {
                for (int a = 0; a < Areas.Length; a++)
                {
                    AreaJob aj = Areas[a];
                    aj.BeforeLoad = 0;
                    Areas[a] = aj;
                }
                for (int g = Guests.Length - 1; g >= 0; g--)
                {
                    int a = Leisures.TryGetComponent(Guests[g], out Leisure l) && LodgeIndex.TryGetValue(l.m_TargetAgent, out int li) &&
                            li >= 0 && li < Lodges.Length ? Lodges[li].Area : -1;
                    if (a < 0 || a >= Areas.Length)
                    {
                        Guests.RemoveAtSwapBack(g);
                        continue;
                    }
                    AreaJob aj = Areas[a];
                    aj.BeforeLoad++;
                    Areas[a] = aj;
                }
            }
        }

        /// <summary>Hourly measure-only census: tourist households, lodge occupants by kind, outings Traveling to
        /// a snapshot sign or lodge. Writes only its own containers.</summary>
        [BurstCompile]
        private struct CensusJob : IJob
        {
            [ReadOnly] public NativeList<ArchetypeChunk> TouristChunks;
            [ReadOnly] public NativeList<ArchetypeChunk> OccupantChunks;
            [ReadOnly] public NativeList<ArchetypeChunk> MeetingChunks;
            [ReadOnly] public EntityTypeHandle EntityType;
            [ReadOnly] public ComponentTypeHandle<TouristHousehold> TouristHouseholdType;
            [ReadOnly] public BufferTypeHandle<HouseholdCitizen> HouseholdCitizenType;
            [ReadOnly] public ComponentTypeHandle<CurrentBuilding> CurrentBuildingType;
            [ReadOnly] public ComponentTypeHandle<HouseholdMember> HouseholdMemberType;
            [ReadOnly] public ComponentTypeHandle<CoordinatedMeeting> MeetingType;

            [ReadOnly] public ComponentLookup<CurrentBuilding> CurrentBuildings;
            [ReadOnly] public ComponentLookup<Game.Objects.OutsideConnection> OutsideConnections;
            [ReadOnly] public ComponentLookup<PropertyRenter> PropertyRenters;
            [ReadOnly] public ComponentLookup<AttendingEvent> AttendingEvents;
            [ReadOnly] public ComponentLookup<LodgingSeeker> LodgingSeekers;
            [ReadOnly] public ComponentLookup<MovingAway> MovingAways;
            [ReadOnly] public BufferLookup<Game.Vehicles.OwnedVehicle> OwnedVehicles;
            [ReadOnly] public ComponentLookup<Worker> Workers;
            [ReadOnly] public ComponentLookup<Leisure> Leisures;
            [ReadOnly] public ComponentLookup<AttendingMeeting> AttendingMeetings;
            [ReadOnly] public ComponentLookup<TouristHousehold> TouristHouseholds;

            [ReadOnly] public NativeArray<AreaJob> Areas;
            [ReadOnly] public NativeArray<LodgeJob> Lodges;
            [ReadOnly] public NativeParallelHashMap<Entity, int> AreaOfSign;
            [ReadOnly] public NativeParallelHashMap<Entity, int> LodgeIndex;
            public NativeArray<int> Counts;                 // Census.Count
            public NativeArray<int> Occupants;              // lodges × Occupant.Kinds (zeroed by the system before each census)
            public NativeList<TravelingOuting> Traveling;   // cleared by the system

            public void Execute()
            {
                for (int i = 0; i < Counts.Length; i++)
                    Counts[i] = 0;
                if (Counts.Length < Census.Count)
                    return;
                Counts[Census.Ran] = 1;
                Tourists();
                Occupancy();
                Outings();
            }

            /// <summary>Per tourist household: parties, people, at a map-edge connection, hotel (in it now), other
            /// lodging (m_Hotel without PropertyRenter: cruise terminals), none, on an outing (AttendingEvent; 1.7 removes it when the meeting ends), car, lodging seeker,
            /// moving away.</summary>
            private void Tourists()
            {
                for (int c = 0; c < TouristChunks.Length; c++)
                {
                    ArchetypeChunk chunk = TouristChunks[c];
                    NativeArray<Entity> entities = chunk.GetNativeArray(EntityType);
                    NativeArray<TouristHousehold> households = chunk.GetNativeArray(ref TouristHouseholdType);
                    BufferAccessor<HouseholdCitizen> citizens = chunk.GetBufferAccessor(ref HouseholdCitizenType);
                    for (int i = 0; i < entities.Length; i++)
                    {
                        Entity hh = entities[i];
                        TouristHousehold th = households[i];
                        DynamicBuffer<HouseholdCitizen> members = citizens[i];
                        Counts[Census.Parties]++;
                        Counts[Census.People] += members.Length;
                        PropertyRenter pr = default;
                        bool hotelRenter = th.m_Hotel != Entity.Null && PropertyRenters.TryGetComponent(th.m_Hotel, out pr);
                        Entity hotelBuilding = hotelRenter ? pr.m_Property : Entity.Null;
                        bool edge = false, inHotel = false;
                        for (int m = 0; m < members.Length; m++)
                        {
                            if (!CurrentBuildings.TryGetComponent(members[m].m_Citizen, out CurrentBuilding cb))
                                continue;
                            if (OutsideConnections.HasComponent(cb.m_CurrentBuilding))
                                edge = true;
                            if (hotelRenter && cb.m_CurrentBuilding != Entity.Null && cb.m_CurrentBuilding == hotelBuilding)
                                inHotel = true;
                        }
                        if (edge)
                            Counts[Census.AtEdge]++;
                        if (th.m_Hotel == Entity.Null)
                            Counts[Census.NoHotel]++;
                        else if (hotelRenter)
                        {
                            Counts[Census.Hotel]++;
                            if (inHotel)
                                Counts[Census.InHotel]++;
                        }
                        else
                            Counts[Census.OtherLodging]++;
                        if (AttendingEvents.HasComponent(hh))
                            Counts[Census.OutingUsed]++;
                        if (OwnedVehicles.TryGetBuffer(hh, out DynamicBuffer<Game.Vehicles.OwnedVehicle> owned) && owned.Length > 0)
                            Counts[Census.WithCar]++;
                        if (LodgingSeekers.HasComponent(hh))
                            Counts[Census.LodgingSeekers]++;
                        if (MovingAways.HasComponent(hh))
                            Counts[Census.MovingAway]++;
                    }
                }
            }

            /// <summary>Every citizen standing in a snapshot lodge, first match of worker (Worker.m_Workplace
            /// = the lodge or its sign), resident / tourist on leisure (Leisure aimed at the lodge, split by
            /// TouristHousehold), outing member (AttendingMeeting), other.</summary>
            private void Occupancy()
            {
                int lodges = math.min(Lodges.Length, Occupants.Length / Occupant.Kinds);
                if (lodges == 0)
                    return;   // a ski area without a lodge yet: no citizen walk for nothing
                for (int c = 0; c < OccupantChunks.Length; c++)
                {
                    ArchetypeChunk chunk = OccupantChunks[c];
                    NativeArray<Entity> entities = chunk.GetNativeArray(EntityType);
                    NativeArray<CurrentBuilding> buildings = chunk.GetNativeArray(ref CurrentBuildingType);
                    NativeArray<HouseholdMember> members = chunk.GetNativeArray(ref HouseholdMemberType);
                    for (int i = 0; i < entities.Length; i++)
                    {
                        Entity building = buildings[i].m_CurrentBuilding;
                        if (building == Entity.Null || !LodgeIndex.TryGetValue(building, out int li) || li < 0 || li >= lodges)
                            continue;
                        Entity e = entities[i];
                        int area = Lodges[li].Area;
                        Entity sign = area >= 0 && area < Areas.Length ? Areas[area].Sign : Entity.Null;
                        int kind;
                        if (Workers.TryGetComponent(e, out Worker w) && w.m_Workplace != Entity.Null &&
                            (w.m_Workplace == building || w.m_Workplace == sign))
                            kind = Occupant.Worker;
                        else if (Leisures.TryGetComponent(e, out Leisure l) && l.m_TargetAgent == building)
                            kind = TouristHouseholds.HasComponent(members[i].m_Household) ? Occupant.TouristOnLeisure : Occupant.ResidentOnLeisure;
                        else if (AttendingMeetings.HasComponent(e))
                            kind = Occupant.OutingMember;
                        else
                            kind = Occupant.Other;
                        Occupants[li * Occupant.Kinds + kind]++;
                    }
                }
            }

            /// <summary>Meetings Traveling (MeetingStatus.cs (=)) to a snapshot sign or lodge. Their age is
            /// kept on the main thread (CoordinatedMeeting has no start time, CoordinatedMeeting.cs:8-14 (=)).</summary>
            private void Outings()
            {
                for (int c = 0; c < MeetingChunks.Length; c++)
                {
                    ArchetypeChunk chunk = MeetingChunks[c];
                    NativeArray<Entity> entities = chunk.GetNativeArray(EntityType);
                    NativeArray<CoordinatedMeeting> meetings = chunk.GetNativeArray(ref MeetingType);
                    for (int i = 0; i < entities.Length; i++)
                    {
                        CoordinatedMeeting m = meetings[i];
                        if (m.m_Status != MeetingStatus.Traveling || m.m_Target == Entity.Null)
                            continue;
                        if (!AreaOfSign.ContainsKey(m.m_Target) && !LodgeIndex.ContainsKey(m.m_Target))
                            continue;
                        Traveling.Add(new TravelingOuting { Meeting = entities[i], Target = m.m_Target });
                    }
                }
            }
        }

        /// <summary>Measure only: per lodge, the walkers within SkiDayTiming.NearLodgeM and the game's own waiting count at the line
        /// stop points within that radius. A chunk scan, not a search-tree query. The Objects moving tree holds a creature only while its
        /// lane has no LaneObject buffer, and pedestrian lanes have one (Game.Creatures/ReferencesSystem.cs:125-138, PedestrianLane.cs:36
        /// (=)). So a radius query would miss every walker on a sidewalk. Walker kind: SkiDayTiming.WalkerKindOf. Not drawn = Unspawned
        /// (a connection lane, or dead / carried: CreatureUtils.cs:1250-1265 (=)). Stop points: WaitingPassengers.m_Count, recounted by
        /// the game every 256 frames per line waypoint (WaitingPassengersSystem.cs:46-154, :252-254 (=)), at its Game.Routes.Position
        /// (taxi stands have none). "Ours": the citizen holds a claim (bit 1) or a state-4 claim (bit 2). A citizen can hold two claims,
        /// so the code writes the map with TryGetValue then the indexer, never Add. Scheduled after ClaimJob (it appends to Claims).</summary>
        [BurstCompile]
        private struct NearJob : IJob
        {
            [ReadOnly] public NativeList<ArchetypeChunk> WalkerChunks;   // m_WalkerQuery: Resident + Transform, None Deleted, Temp
            [ReadOnly] public NativeList<ArchetypeChunk> StopChunks;     // m_StopPointQuery: WaitingPassengers + Game.Routes.Position, None Deleted, Temp
            [ReadOnly] public ComponentTypeHandle<Game.Creatures.Resident> ResidentType;
            [ReadOnly] public ComponentTypeHandle<Game.Objects.Transform> TransformType;
            [ReadOnly] public ComponentTypeHandle<Game.Creatures.CurrentVehicle> CurrentVehicleType;
            [ReadOnly] public ComponentTypeHandle<Game.Creatures.Divert> DivertType;
            [ReadOnly] public ComponentTypeHandle<Game.Pathfind.PathOwner> PathOwnerType;
            [ReadOnly] public ComponentTypeHandle<Game.Objects.Unspawned> UnspawnedType;
            [ReadOnly] public ComponentTypeHandle<Game.Routes.WaitingPassengers> WaitingPassengersType;
            [ReadOnly] public ComponentTypeHandle<Game.Routes.Position> RoutePositionType;
            [ReadOnly] public NativeArray<LodgeJob> Lodges;
            [ReadOnly] public NativeArray<SiteOut> Sites;               // lodge xz from SiteJob, aligned with Lodges
            [ReadOnly] public NativeList<SkiDayClaim> Claims;           // scheduled after ClaimJob
            public NativeArray<NearOut> Out;                            // aligned with Lodges, zeroed by the job
            public NativeArray<int> Totals;                             // [0] walkers scanned, [1] line stop points scanned

            /// <summary>The "ours" map's value bits.</summary>
            private const byte OursClaim = 1, OursFollowed = 2;

            public void Execute()
            {
                int n = math.min(Lodges.Length, math.min(Sites.Length, Out.Length));
                for (int i = 0; i < Out.Length; i++)
                    Out[i] = new NearOut { NearestStopM = float.PositiveInfinity, HasPosition = (byte)(i < n && Sites[i].HasPosition != 0 ? 1 : 0) };
                for (int i = 0; i < Totals.Length; i++)
                    Totals[i] = 0;

                // The xz box of every lodge with a position, grown by the radius: a walker outside it is near no lodge.
                bool any = false;
                float2 lo = new float2(float.PositiveInfinity, float.PositiveInfinity);
                float2 hi = new float2(float.NegativeInfinity, float.NegativeInfinity);
                for (int li = 0; li < n; li++)
                {
                    if (Sites[li].HasPosition == 0)
                        continue;
                    lo = math.min(lo, Sites[li].Xz);
                    hi = math.max(hi, Sites[li].Xz);
                    any = true;
                }
                lo -= SkiDayTiming.NearLodgeM;
                hi += SkiDayTiming.NearLodgeM;

                NativeParallelHashMap<Entity, byte> ours = default;   // allocated at the first near walker, disposed below
                bool oursBuilt = false;
                for (int c = 0; c < WalkerChunks.Length; c++)
                {
                    ArchetypeChunk chunk = WalkerChunks[c];
                    if (Totals.Length > 0)
                        Totals[0] += chunk.Count;
                    if (!any)
                        continue;   // no lodge with a position: count only
                    NativeArray<Game.Creatures.Resident> residents = chunk.GetNativeArray(ref ResidentType);
                    NativeArray<Game.Objects.Transform> transforms = chunk.GetNativeArray(ref TransformType);
                    bool hasVehicle = chunk.Has(ref CurrentVehicleType);
                    bool hasDivert = chunk.Has(ref DivertType);
                    bool hasPath = chunk.Has(ref PathOwnerType);
                    bool notDrawn = chunk.Has(ref UnspawnedType);   // a tag: per chunk
                    NativeArray<Game.Creatures.CurrentVehicle> vehicles = hasVehicle ? chunk.GetNativeArray(ref CurrentVehicleType) : default;
                    NativeArray<Game.Creatures.Divert> diverts = hasDivert ? chunk.GetNativeArray(ref DivertType) : default;
                    NativeArray<Game.Pathfind.PathOwner> paths = hasPath ? chunk.GetNativeArray(ref PathOwnerType) : default;
                    for (int e = 0; e < residents.Length; e++)
                    {
                        float2 p = transforms[e].m_Position.xz;
                        if (!(p.x >= lo.x && p.x <= hi.x && p.y >= lo.y && p.y <= hi.y))
                            continue;   // also drops NaN
                        bool aboard = hasVehicle && vehicles[e].m_Vehicle != Entity.Null &&
                                      (vehicles[e].m_Flags & Game.Creatures.CreatureVehicleFlags.Ready) != 0;
                        bool divertFailed = hasDivert && diverts[e].m_Purpose == Game.Citizens.Purpose.PathFailed;
                        bool pathBad = hasPath && (paths[e].m_State & (Game.Pathfind.PathFlags.Failed | Game.Pathfind.PathFlags.Stuck)) != 0;
                        Game.Creatures.Resident resident = residents[e];
                        SkiDayTiming.WalkerKind kind = SkiDayTiming.WalkerKindOf(aboard, (uint)resident.m_Flags, divertFailed, pathBad);
                        if (kind == SkiDayTiming.WalkerKind.Skip)
                            continue;
                        byte ourBits = 0;
                        bool ourRead = false;
                        for (int li = 0; li < n; li++)
                        {
                            if (Sites[li].HasPosition == 0 || !SkiDayTiming.WithinXZ(p, Sites[li].Xz, SkiDayTiming.NearLodgeM))
                                continue;
                            if (!ourRead)
                            {
                                if (!oursBuilt)
                                {
                                    ours = new NativeParallelHashMap<Entity, byte>(math.max(1, Claims.Length), Allocator.Temp);
                                    BuildOurs(ref ours);
                                    oursBuilt = true;
                                }
                                ours.TryGetValue(resident.m_Citizen, out ourBits);
                                ourRead = true;
                            }
                            NearOut o = Out[li];
                            o.Walkers++;
                            if (notDrawn)
                                o.NotDrawn++;
                            if (kind == SkiDayTiming.WalkerKind.Waiting)
                            {
                                o.Waiting++;
                                o.WaitN++;
                                o.WaitTimerSum += resident.m_Timer;
                                o.WaitTimerMax = math.max(o.WaitTimerMax, resident.m_Timer);
                            }
                            else if (kind == SkiDayTiming.WalkerKind.FailedPath)
                                o.FailedPath++;
                            else if (kind == SkiDayTiming.WalkerKind.Hangaround)
                                o.Hangaround++;
                            if ((ourBits & OursClaim) != 0)
                            {
                                o.Ours++;
                                if (kind == SkiDayTiming.WalkerKind.Waiting)
                                {
                                    o.OursWaiting++;
                                    if ((ourBits & OursFollowed) != 0)
                                        o.OursWaitingFollowed++;
                                }
                                else if (kind == SkiDayTiming.WalkerKind.FailedPath)
                                    o.OursFailed++;
                            }
                            Out[li] = o;
                        }
                    }
                }
                if (oursBuilt)
                    ours.Dispose();

                for (int c = 0; c < StopChunks.Length; c++)
                {
                    ArchetypeChunk chunk = StopChunks[c];
                    if (Totals.Length > 1)
                        Totals[1] += chunk.Count;
                    if (!any)
                        continue;
                    NativeArray<Game.Routes.Position> positions = chunk.GetNativeArray(ref RoutePositionType);
                    NativeArray<Game.Routes.WaitingPassengers> waiting = chunk.GetNativeArray(ref WaitingPassengersType);
                    for (int e = 0; e < positions.Length; e++)
                    {
                        float2 p = positions[e].m_Position.xz;
                        for (int li = 0; li < n; li++)
                        {
                            if (Sites[li].HasPosition == 0)
                                continue;
                            NearOut o = Out[li];
                            o.NearestStopM = SkiDayRules.NearestOf(o.NearestStopM, SkiDayRules.DistanceXZ(p, Sites[li].Xz));   // NaN never wins
                            if (SkiDayTiming.WithinXZ(p, Sites[li].Xz, SkiDayTiming.NearLodgeM))
                            {
                                o.StopCount += waiting[e].m_Count;
                                o.StopPoints++;
                            }
                            Out[li] = o;
                        }
                    }
                }
            }

            /// <summary>Citizen → bits of every tracked claim (OursClaim, and OursFollowed for state 4). Built at the first near
            /// walker only, so a scan with nobody near the lodges never walks the claims.</summary>
            private void BuildOurs(ref NativeParallelHashMap<Entity, byte> ours)
            {
                for (int i = 0; i < Claims.Length; i++)
                {
                    SkiDayClaim c = Claims[i];
                    byte bits = (byte)(OursClaim | (c.State == 4 ? OursFollowed : 0));
                    if (ours.TryGetValue(c.Citizen, out byte old))
                        bits |= old;
                    ours[c.Citizen] = bits;
                }
            }
        }
    }
}
