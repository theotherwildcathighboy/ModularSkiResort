// The pure rules of a ski day. Every number and rule lives here: candidate test, lodge and area gates, travel class, reach and
// travel time, claim window and deadline, chances, best area, rolls, back-off and speed learning, powder, capacity, slices and
// ARM, day key and month step. Consumers: SkiDaySystem and its Burst jobs, SkiLodgeParkingSystem (CheckLodge), the settings (the
// LocalsPct... / TouristsPct... / ReachKm... / PowderPct... constants are aliased there), tests/ResortBatch SkiDayTests.
// SkiDayLimit is declared at top level: gate rule R17 compares it with bindings.ts SKI_DAY_LIMIT, so its literal values never change.
// Pure file, Burst-callable. It uses EntityRef (never Entity) and SkiCatalog consts only. Every method is static and allocation-free. No
// method uses a managed type, string or exception. The file does not use net48 Math.Clamp, MathF, double.IsFinite or Span<T> (math.* stands
// in for them).
// Engine notes: EngineNotes/SkiDayRules.md

using System;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>What limits a ski area's ski-day capacity. Literal values: gate rule R17 pairs it with
    /// SKI_DAY_LIMIT (bindings.ts).</summary>
    public enum SkiDayLimit : byte { None = 0, Runs = 1, Lodges = 2, Parking = 3, Lifts = 4 }   // Parking: 1.0.5, Lifts: 1.1 (append only)

    /// <summary>The ski-day rules. Pure, static, Burst-callable.</summary>
    public static class SkiDayRules
    {
        public const int TicksPerDay = 262144;                       // TimeSystem.kTicksPerDay (TimeSystem.cs:18)
        public const double FramesPerHour = TicksPerDay / 24.0;      // 10,922.667
        public const int SliceGroups = 16;                           // SimulationUtils.cs:153-156 callers
        public const int MaxFramesPerRenderFrame = 8;                // SimulationSystem.cs:255 (=): ≤ 8 sim frames per render frame
        public const int MinLeisureToTripRatio = 4;
        public const int NoMonth = int.MinValue;                     // = SkiResortLedger.NoMonth
        // LiftsOpenHour: the first chair, 09:00. A winter map is still dark at 08:00 (a February save: full night at 08:01, daylight at
        // 09:04). Real resorts open 08:30-09:00.
        public const double ClaimStartHour = 5.0, LiftsOpenHour = 9.0, CloseHour = 16.5, NightCloseHour = 22.0;
        public const double MinStayHours = 2.0;
        public const double WalkMaxM = 900.0;
        public const double NearKm = 1.0;
        public const double DetourFactor = 1.3;
        public const double StartSpeedWalk = 0.3, StartSpeedCar = 2.2, StartSpeedNoCar = 1.2;   // km per game hour
        // Bounds of the learned speeds. The lower ones sit below what a slow, large city shows.
        public const double MinSpeedWalk = 0.05, MaxSpeedWalk = 1.0;
        public const double MinSpeedCar = 0.1, MaxSpeedCar = 8.0;
        public const double MinSpeedNoCar = 0.1, MaxSpeedNoCar = 8.0;
        public const double SpeedLearnRate = 0.25;
        // The trip time (TripHours, FitTrip): hours = a fixed part + km x 1.3 / speed, both learned. Walking to the stop and waiting there do
        // not grow with the distance. Weights are in guests: one guest is one lesson.
        public const double TripStartGuests = 2.0;     // the start value of the fixed part (0) counts as this many guests
        public const double TripStartSpread = 60.0;    // the start speed's weight, in squared km of road: many guests must show another speed
        public const double TripRenewGuests = 3.0;     // the older days count 3 / (3 + today's guests)
        public const double TripOldGuests = 16.0;      // a new day starts with the older days as this many guests at most
        public const double TripFewGuests = 8.0;       // a day that refused guests for time and taught by fewer than this ...
        public const double TripFewKeep = 0.25;        // ... keeps between a quarter (none) and all of what the older days say (EndTripDay)
        public const double TripFixedMax = 16.0;       // hours
        public const double MinLearnDistanceM = 300.0, MinLearnHours = 0.05;
        public const double MinTravelSpeed = 0.01;                   // guard
        public const double ConfidenceMin = 0.1;
        public const double PriorWeight = 4.0;
        public const double PriorWalk = 1.0, PriorCar = 1.0, PriorNoCar = 0.1;   // no car starts at 1 in 10
        // A lodge with a passenger line stop this near (straight line) is one a guest without a car can reach. He starts with a better trust,
        // and with a trip as measured in cities with working lines: 4 hours for the walks and the wait, the ride at 1.5 km an hour.
        public const double LineStopM = 300.0;
        public const double PriorNoCarLine = 0.5;
        public const double StartFixedLine = 4.0, StartSpeedLine = 1.5;
        public const double StartLineMost = 8.0;   // hours: a day that closes at 15:00 or later lets the first guests of a far home try the line
        // The coach of a bus depot: the wait, and its speed on a mix of roads (km per game hour)
        public const double CoachWaitHours = 0.5, CoachKmPerHour = 3.3;
        // The coach carries the guests: then the wait and both rides must fit into a depot guest's day (CoachFitHours). Off, he skis at once.
        public const bool CoachRidesRun = false;
        public const double TrackKeep = 0.975;                       // = 1 − 1/40, the hub's car row and its causes
        // The confidence remembers about two days: the older days count as many guests as today, within these limits (EndTripDay).
        public const double ConfidenceGuestsMin = 40.0, ConfidenceGuestsMax = 400.0;
        public const int CannotReachMinResolved = 20;
        public const double CannotReachBelow = 0.5, CannotReachClearAt = 0.6;    // plus hysteresis
        public const double ResidentCap = 0.20, TouristCap = 0.30;
        public const double TouristPowderShare = 0.25;
        public const int PriceFullAt = 240, PriceSpan = 200, PriceMax = 500;     // P = (240 Q − price) / 200 Q, Q = the worth of a day (SkiWorthRules)
        public const int MaxAttraction = 300;                        // = SkiResortScore.MaxAttraction
        public const float SnowPrecipMin = 0.1f;                     // SnowSystem.cs:487
        public const int SnowHourSamples = 24;
        // Powder follows the fresh snow of the last 24 game hours, not the count of snowy hours. Fresh is the sum of the precipitation
        // (ClimateSystem, 0..1) over the hours that snow at the area's top (IsSnowHour), in steps of FreshStep. Powder = clamp01((steps -
        // 6) / 6), so it starts above 3.0. The "Powder day" mark (0.5) needs 4.5. Powder is full at 6.0. A snow-hours count marked nearly
        // every winter day as powder. This marks one storm a year.
        public const double FreshStep = 0.5;                         // precipitation-hours per step
        public const int PowderStartSteps = 6, PowderFullSteps = 12; // 3.0 and 6.0 precipitation-hours
        public const double PowderMarkAt = 0.5;
        // the powder-day rush (RushFactor). The morning chance of a powder day rises by s x powder: residents s = 1.0, tourists
        // 0.5. Full from 05:00 to 09:00, linear down to 1 at 10:00. The event line (RushEventHour) needs RushLineMark in one line.
        public const double RushStartHour = 5.0, RushFullEndHour = 9.0, RushEndHour = 10.0;
        public const double ResidentRushShare = 1.0, TouristRushShare = 0.5;
        public const double RushEventHour = LiftsOpenHour + 0.5;   // half an hour after the first chair
        public const int RushLineMark = 20;
        // the morning tilt (MorningTilt). A resident's ski-day chance follows the hour: raw weight TiltMorningRatio from 05:00 to 09:00,
        // linear down to 1 at 11:00, 1 after. The weight is divided by its mean over the hours a claim can fit (05:00 to closing minus
        // MinStayHours), so a flat decision curve keeps its daily claim volume (TL-2). TiltMorningRatio 3 is a design value.
        public const double TiltHighEndHour = 9.0, TiltLowFromHour = 11.0, TiltMorningRatio = 3.0;
        public const double LodgeSkiersPerDay = SkiCatalog.AFrameLodge.SkiersPerDay, PowderCapacityBoost = 0.25;   // Catalog const alias of the A-frame lodge's capacity
        public const int MaxCapacityPeople = 1000000;                // guard
        public const float SlopesideMaxM = 800f;
        // The draw (Draw, WithDraw, DrawPlaces): how much more often residents of a large city choose a ski day at a hill with room.
        public const int DrawLetThroughMax = 80;       // CitizenBehaviorSystem.kMinLeisurePossibility: percent of leisure tries a small town keeps
        public const int DrawRoomStep = 300;           // guests of free room per x1 of draw
        public const int DrawMinRoom = 360;            // up to this much room (one lift and an A-frame) the draw stays 1
        public const double DrawChanceTop = 0.8;       // a chance raised by the draw ends here
        // After a load half of the extra draw counts (DrawPart) until this many ski days have ended, or after this many days with guests (DrawStartOver).
        public const double DrawStartPart = 0.5;
        public const int DrawStartGuests = 20, DrawStartDays = 2;
        // "Many guests run out of time on the way" (ManyTooLate): of at least this many ski days, less than this share arrived.
        public const int LateMinGuests = 20;
        public const double LateBelow = 0.6;
        // The same row where hardly anybody can go: this many times as many decisions with a trip too long for the day as with one that
        // fits (MostTooLong).
        public const double TooLongTimes = 4.0;
        // The settings' numbers:
        public const int LocalsPctDefault = 25, LocalsPctMin = 0, LocalsPctMax = 50;
        public const int TouristsPctDefault = 50, TouristsPctMin = 0, TouristsPctMax = 100;
        public const int ReachKmDefault = 7, ReachKmMin = 2, ReachKmMax = 12;
        public const int PowderPctDefault = 100, PowderPctMin = 0, PowderPctMax = 200;
        public const ulong ResidentSalt = 0x534B494441595331UL;      // "SKIDAYS1"
        public const ulong TouristSalt = 0x534B494441595332UL;       // "SKIDAYS2"
        // 1.0.3: the price check of a game-sent tourist party at the gate (PartyPriceFactor). Its full-price threshold is the default
        // ticket (SkiMoneyRules.TicketPriceDefault = PartyPriceFullAt − PriceSpan): the resident curve moved 60 to the right, same span.
        public const int PartyPriceFullAt = 300;                     // (300 Q − price) / 200 Q. At Q 1: 1 up to 100, 0.75 at 150, 0.5 at 200
        public const ulong PartyPriceSalt = 0x534B495052494345UL;    // "SKIPRICE"

        public enum GuestKind : byte { Resident = 0, Tourist = 1 }
        public enum TravelClass : byte { Walk = 0, Car = 1, NoCarFar = 2, None = 3 }     // None = not claimable
        public enum Reject : byte
        {
            None = 0, NotDeciding = 1, Busy = 2, Ill = 3, TripsPending = 4, NotInBuilding = 5,
            HouseholdExcluded = 6, NotAtHome = 7, OnOuting = 8,
        }
        public enum LodgeReject : byte
        {
            None = 0, NotLodge = 1, NotInstalled = 2, Inactive = 3, Destroyed = 4,
            NoLeisureTag = 5, NoRoad = 6, NotSlopeside = 7,
            NoHillLodge = 8,   // a Ski Bus Stop in an area with no passing hill lodge (CheckDepot)
            NoBusRun = 9,      // a Ski Bus Stop that works, but its coach takes no guests: no ski day starts there
        }
        public enum AreaState : byte        // the simulation's gate. The hub maps its own HubSkiDayState
        {
            Open = 0, NoScore = 1, Held = 2, NoEfficiency = 3, NoOpenRun = 4, NoLodge = 5,
            OutOfHours = 6, Full = 7,
            CutOff = 8,                     // avalanche debris on the sign's or a base station's road (append only)
        }
        public enum MonthStep : byte { None = 0, Started = 1, Rolled = 2, Jumped = 3 }   // = SkiResortLedger.AdvanceResult values
        /// <summary>SystemOff: the game's own LeisureSystem or CitizenBehaviorSystem is switched off (ArmCheck's 5-argument overload). This
        /// is a vanilla fact, never a mod detection.</summary>
        public enum ArmVerdict : byte { Ok = 0, BadInterval = 1, BadOffset = 2, LeisureTooFast = 3, BehaviorTooFast = 4, SystemOff = 5 }

        public struct Knobs { public int LocalsPct, TouristsPct, ReachKm, PowderPct; }

        public struct CitizenFacts                      // filled by the job from lookups
        {
            public bool HasLeisure, LeisureTargetNull;
            public bool HasPathInformation, HasTarget, HasTravelPurpose, HasResourceBuyer, HasAttendingMeeting;
            public bool HasHealthProblem; public int TripCount; public bool HasCurrentBuilding;
            public bool HouseholdTourist, HouseholdCommuter, HouseholdHomeless, HouseholdMovingAway;
            public bool HouseholdLodgingSeeker, HouseholdOnOuting;   // OnOuting: an active AttendingEvent (1.7: removed when the meeting ends)
            public bool AtHome;   // resident: PropertyRenter(household).m_Property == CurrentBuilding. Tourist: m_Hotel != Null
                                  // && m_Hotel has LodgingProvider && PropertyRenter(m_Hotel).m_Property == CurrentBuilding
        }

        public struct LodgeFacts                        // filled by the SiteJob / step A, or by the census with nearest 0
        {
            public bool IsLodgePrefab, OnLiveSign, Active, Destroyed, LeisureTagged, HasRoad;
            public float NearestRunOrStationM;
            /// <summary>Needs no road and takes no arrivals. These are the Hut and Summit, or a road-optional lodge off-road on a cat track
            /// chain (LodgeSupplyRule.NoRoadNeeded, per building). false (the default) means a road is required.</summary>
            public bool NoRoadNeeded;
        }

        public struct AreaFacts                         // plus the lodges passing CheckLodge
        {
            public bool ScoreKnown, WriteHeld; public double Efficiency; public int RunsCounted;
            public int SkiDayLodges;
            public bool CutOff;                         // SkiHazardSystem.CutOffArea (debris on its road): no new ski days
        }

        public struct ClassTrack                        // per area x class, in memory
        {
            public double Arrived, Failed; public int Resolved; public double SpeedKmPerHour;   // Arrived, Failed: about the last 40 (TrackKeep)
            /// <summary>The outcomes that Confidence reads: all of today, and the older days as EndTripDay left them. Memory only.</summary>
            public double DaysArrived, DaysFailed; public int EndedToday, ArrivedToday;
            public bool CannotReachShown;
            /// <summary>The trip time the fit check reads (TripHours), worked out by FitTrip from every outcome: the hours that do not grow
            /// with the distance, and the speed of the rest.</summary>
            public double FixedHours, RideKmPerHour;
            /// <summary>The guests without a car who went to a lodge with a line stop near it have counts of their own, with other start values
            /// (LineConfidence, LineTripHours). So a new line is not judged by the failures from before it. They stay when the line is
            /// deleted, so a line drawn again brings no fresh trust. LineStartShare: how much the start values still weigh, 1 to 0.</summary>
            public double LineArrived, LineFailed, LineFixedHours, LineKmPerHour, LineStartShare; public int LineEndedToday, LineArrivedToday;
            public TripSums LineTripsToday, LineTripsBefore;
            /// <summary>The ended trips of today, and those of the days before (EndTripDay moves them over). Memory only.</summary>
            public TripSums TripsToday, TripsBefore;
            /// <summary>Failures by cause (ReachCause 1-4), faded with Arrived and Failed (TrackKeep per outcome). Memory only.</summary>
            public double CauseNoRoute, CauseStuck, CauseNeverLeft, CauseOutOfTime;
            /// <summary>1.0.5 parking gate: Car-class arrivals that drove (main mode Car) and that came another way (transit, taxi, bike),
            /// faded by TrackKeep per sample (RecordDrive). DriveShare reads them. Memory only.</summary>
            public double Drove, CameOtherWay;
        }

        /// <summary>Why a ski-day trip failed, as far as the claim's markers tell (ReachCauseOf). None = no claim made.</summary>
        public enum ReachCause : byte { None = 0, NoRoute = 1, Stuck = 2, NeverLeft = 3, OutOfTime = 4 }

        /// <summary>The trip-model numbers, one struct for both jobs. The defaults are the constants above (DefaultTripKnobs).</summary>
        public struct TripKnobs { public double StayHours, FloorWalk, FloorCar, FloorNoCar; }

        /// <summary>Trips added up for FitTrip: how many guests, the km of road, the hours, and the two products.</summary>
        public struct TripSums { public double Guests, Km, Hours, KmKm, KmHours; }

        /// <summary>LearnTripBound's result. NoInformation: no valid trip. Longer: the guest was on the road longer than expected, a lesson.
        /// AlreadyMet: not longer than expected, so it says nothing new.</summary>
        public enum BoundLearn : byte { NoInformation = 0, Longer = 1, AlreadyMet = 2 }

        public struct MonthFlags { public int Key; public bool ThisSinceLoad, LastKnown, LastSinceLoad; }


        /// <summary>Clamp to [0, 1]. NaN gives 0.</summary>
        public static double Unit01(double x) => x > 0.0 ? (x < 1.0 ? x : 1.0) : 0.0;


        /// <summary>The first failing test wins: common tests (deciding, busy, ill, trips,
        /// building), then the household rules of the guest's kind. Tourists ignore commuter / homeless, residents
        /// ignore lodging seeker / attending event.</summary>
        public static Reject CheckCitizen(in CitizenFacts c, out GuestKind who)
        {
            who = c.HouseholdTourist ? GuestKind.Tourist : GuestKind.Resident;
            if (!c.HasLeisure || !c.LeisureTargetNull)
                return Reject.NotDeciding;
            if (c.HasPathInformation || c.HasTarget || c.HasTravelPurpose || c.HasResourceBuyer || c.HasAttendingMeeting)
                return Reject.Busy;
            if (c.HasHealthProblem)
                return Reject.Ill;
            if (c.TripCount != 0)
                return Reject.TripsPending;
            if (!c.HasCurrentBuilding)
                return Reject.NotInBuilding;
            if (who == GuestKind.Tourist)
            {
                // Required: in the hotel's building, no lodging search, and not on a vanilla outing. 1.0.4 (game 1.6) required the one
                // outing spent: AttendingEvent was a lasting household tag. Game 1.7 gives it the event (AttendingEvent.m_Event) and removes
                // it when the meeting is done (MeetingSystem.cs:205-207); AddMeetingSystem then allows a new outing. So on 1.7 a tourist
                // back in the hotel never carries it, and the 1.6 rule claimed no tourist at all. Now: no active outing.
                if (c.HouseholdMovingAway || c.HouseholdLodgingSeeker)
                    return Reject.HouseholdExcluded;
                if (!c.AtHome)
                    return Reject.NotAtHome;
                return c.HouseholdOnOuting ? Reject.OnOuting : Reject.None;
            }
            // Required: at home, and not a commuter, homeless or moving-away household.
            if (c.HouseholdCommuter || c.HouseholdHomeless || c.HouseholdMovingAway)
                return Reject.HouseholdExcluded;
            return c.AtHome ? Reject.None : Reject.NotAtHome;
        }

        /// <summary>In this order: not a lodge (the Welcome Sign is never a target), not on a
        /// live sign, inactive, destroyed, no leisure tag (a Tourism Overhaul gate is respected), no road (unless
        /// NoRoadNeeded: a mountain lodge), not slope-side.</summary>
        public static LodgeReject CheckLodge(in LodgeFacts l)
        {
            if (!l.IsLodgePrefab)
                return LodgeReject.NotLodge;
            if (!l.OnLiveSign)
                return LodgeReject.NotInstalled;
            if (!l.Active)
                return LodgeReject.Inactive;
            if (l.Destroyed)
                return LodgeReject.Destroyed;
            if (!l.LeisureTagged)
                return LodgeReject.NoLeisureTag;
            if (!l.HasRoad && !l.NoRoadNeeded)
                return LodgeReject.NoRoad;
            return IsSlopeside(l.NearestRunOrStationM) ? LodgeReject.None : LodgeReject.NotSlopeside;
        }

        /// <summary>A Ski Bus Depot's verdict. It uses CheckLodge's order with its road always required. IsSlopeside is replaced by "the
        /// area has a passing hill lodge". <paramref name="passingHillLodges"/> counts the area's real lodges passing CheckLodge. A
        /// mountain lodge counts. A lodge gated only by the missing leisure tag counts, as step A keeps it in capacity. The depot's own
        /// leisure tag is not asked: ResortParkRulesSystem removes it from every depot (P4), so a depot never has one.</summary>
        public static LodgeReject CheckDepot(in LodgeFacts l, int passingHillLodges)
        {
            if (!l.IsLodgePrefab)
                return LodgeReject.NotLodge;
            if (!l.OnLiveSign)
                return LodgeReject.NotInstalled;
            if (!l.Active)
                return LodgeReject.Inactive;
            if (l.Destroyed)
                return LodgeReject.Destroyed;
            if (!l.HasRoad)
                return LodgeReject.NoRoad;
            return passingHillLodges > 0 ? LodgeReject.None : LodgeReject.NoHillLodge;
        }

        /// <summary>xz distance from p to an axis box (Geometry.m_Bounds.xz). The distance is 0 inside the box. It is never larger than the
        /// distance to any shape inside the box, so SiteJob skips a run exactly when it is &gt;= the current nearest. Any non-finite input
        /// gives +inf (Unity's math.max(NaN, 0) returns 0, so the guard is needed).</summary>
        public static float DistanceToBoundsXZ(float2 p, float2 boundsMin, float2 boundsMax)
        {
            if (!math.all(math.isfinite(p)) || !math.all(math.isfinite(boundsMin)) || !math.all(math.isfinite(boundsMax)))
                return float.PositiveInfinity;
            return math.length(math.max(math.max(boundsMin - p, p - boundsMax), 0f));
        }

        /// <summary>xz distance from p to segment ab. A degenerate segment is the point a. The formula of LiftServedRule.DistanceSqXZ,
        /// re-stated so this file stays self-contained.</summary>
        public static float DistanceToSegmentXZ(float2 p, float2 a, float2 b)
        {
            float2 ab = b - a;
            float len2 = math.dot(ab, ab);
            float t = len2 > 0f ? math.saturate(math.dot(p - a, ab) / len2) : 0f;
            return math.length(p - (a + t * ab));
        }

        /// <summary>Even-odd test: does the ray from p towards +x cross edge ab? (.y = world z.) The division only runs when the edge
        /// straddles p.y, so b.y ≠ a.y there. NaN gives false.</summary>
        public static bool CrossesRayXZ(float2 p, float2 a, float2 b)
        {
            return (a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x;
        }

        /// <summary>xz distance.</summary>
        public static float DistanceXZ(float2 a, float2 b) => math.distance(a, b);

        /// <summary>The smaller of the two. Start at +∞. NaN never wins.</summary>
        public static float NearestOf(float nearest, float d) => d < nearest ? d : nearest;

        /// <summary>Within 800 m (inclusive) of a member run or a lift station of its own area. NaN gives false.</summary>
        public static bool IsSlopeside(float nearestM) => nearestM <= SlopesideMaxM;

        /// <summary>In this order: score unknown, first-write hold, efficiency not &gt; 0
        /// (NaN too), no counted run (a powered lift alone is not enough), no lodge passing CheckLodge, outside the
        /// claim window, full. nightRunOpen = Result.NightRunsCounted &gt; 0.</summary>
        public static AreaState AreaStateOf(in AreaFacts a, float timeOfDay, bool nightRunOpen, int claimedActive, int capacityPeople,
                                            double dayClose = CloseHour)
        {
            if (!a.ScoreKnown)
                return AreaState.NoScore;
            if (a.WriteHeld)
                return AreaState.Held;
            if (!(a.Efficiency > 0.0))
                return AreaState.NoEfficiency;
            if (a.RunsCounted <= 0)
                return AreaState.NoOpenRun;
            if (a.SkiDayLodges <= 0)
                return AreaState.NoLodge;
            if (a.CutOff)
                return AreaState.CutOff;   // no new ski days until a road crew clears the debris
            if (!InClaimWindow(timeOfDay, nightRunOpen, dayClose))
                return AreaState.OutOfHours;
            return HasRoom(claimedActive, capacityPeople) ? AreaState.Open : AreaState.Full;
        }


        /// <summary>Keys of the SkiDays `[area]` line (AreaMemory.StateKey). None means nothing written yet this load. AreaLogKey never
        /// returns it, so the first pass always writes.</summary>
        public const byte LogKeyNone = 0, LogKeyWaiting = 1, LogKeyNoEfficiency = 2, LogKeyNoOpenRun = 3, LogKeyNoLodge = 4,
                          LogKeyOpen = 5, LogKeyFull = 6, LogKeyCutOff = 7;

        /// <summary>The `[area]` line's key of an area state. NoScore and Held read Waiting. Full has its own key (its own line).
        /// OutOfHours keeps Full when the area was Full (the claim window closing is not "room again"). Otherwise OutOfHours reads Open, as
        /// before. Any other value reads Open.</summary>
        public static byte AreaLogKey(AreaState state, byte previousKey)
        {
            switch (state)
            {
                case AreaState.NoScore:
                case AreaState.Held:
                    return LogKeyWaiting;
                case AreaState.NoEfficiency:
                    return LogKeyNoEfficiency;
                case AreaState.NoOpenRun:
                    return LogKeyNoOpenRun;
                case AreaState.NoLodge:
                    return LogKeyNoLodge;
                case AreaState.Full:
                    return LogKeyFull;
                case AreaState.CutOff:
                    return LogKeyCutOff;
                case AreaState.OutOfHours:
                    return previousKey == LogKeyFull ? LogKeyFull : LogKeyOpen;
                default:
                    return LogKeyOpen;
            }
        }

        /// <summary>The hill counts as closed for "arrived after the hill closed" when the score is known, the area is not in the
        /// first-write hold, and no run is counted. This is AreaStateOf's NoOpenRun test with its earlier gates. It has no time-of-day test
        /// (closing hours are the deadline's business). An unknown score never counts as closed (its RunsCounted is 0 until the first
        /// score, SkiDaySystem.RebuildSnapshot).</summary>
        public static bool HillClosedForCount(bool scoreKnown, bool held, int runsCounted) => scoreKnown && !held && runsCounted <= 0;

        /// <summary>A closure edge of a ski area this pass. An unknown or held score gives 0 (never an edge: a load hold with 0 runs is not
        /// a closing). No counted run gives 1 when the hill was seen open (counted runs) since the load, else 0. The night run closed (it
        /// was seen open and now is not, runs still counted) gives 2. Any other case gives 0. The literals equal SkiDayTiming.PullNone /
        /// PullNoRun / PullNightClosed (this file does not name SkiDayTiming).</summary>
        public static byte ClosingEdgeOf(bool hillOpenSeen, bool nightOpenSeen, bool scoreKnown, bool held, int runsCounted, bool nightRunOpen)
        {
            if (!scoreKnown || held)
                return 0;
            if (runsCounted <= 0)
                return (byte)(hillOpenSeen ? 1 : 0);
            return (byte)(!nightRunOpen && nightOpenSeen ? 2 : 0);
        }


        /// <summary>No valid distance gives None. A distance of 900 m or less gives Walk (anyone, children too). A child beyond that gives
        /// None. A parked car held or a free household car gives Car. All other cases give NoCarFar. (Children get no car from the reserve
        /// job, CitizenBehaviorSystem.cs:67, 1.6.2 :68.)</summary>
        public static TravelClass ClassOf(double distanceM, bool isChild, bool holdsParkedCar, bool householdFreeCar)
        {
            if (!(distanceM >= 0.0))
                return TravelClass.None;
            if (distanceM <= WalkMaxM)
                return TravelClass.Walk;
            if (isChild)
                return TravelClass.None;
            return holdsParkedCar || householdFreeCar ? TravelClass.Car : TravelClass.NoCarFar;
        }

        /// <summary>Straight line ≤ the reach setting (clamped 2..12 km), inclusive. NaN gives false.</summary>
        public static bool WithinReach(double distanceM, int reachKm) => distanceM <= math.clamp(reachKm, ReachKmMin, ReachKmMax) * 1000.0;

        /// <summary>The carless rule of the target pick: a guest with no car whose nearest road lodge is beyond walking distance (WalkMaxM)
        /// goes to the area's nearest bus depot instead, when that depot is within reach, even if the depot is farther than the lodge.
        /// Measured on a winter capture: carless ski days to a lodge 3-5 km away arrived 4 of 43, depot ski days 77 of 81. Everyone
        /// else keeps the nearest target (lodge or depot). No depot (NaN or negative distance) gives false.</summary>
        public static bool PreferDepot(bool withCar, double nearestLodgeM, double nearestDepotM, int reachKm)
            => !withCar && nearestLodgeM > WalkMaxM && nearestDepotM >= 0.0 && WithinReach(nearestDepotM, reachKm);

        /// <summary>The coach ride between a bus depot and the hill lodge <paramref name="depotToLodgeM"/> away (straight line). An unknown
        /// distance gives 0.</summary>
        public static double CoachRideHours(double depotToLodgeM)
            => depotToLodgeM >= 0.0 && math.isfinite(depotToLodgeM) ? TravelHours(depotToLodgeM, CoachKmPerHour) : 0.0;

        /// <summary>What a depot guest's day needs beyond the way to the depot: the wait, the ride up and the ride back. His visit ends at the
        /// depot, so the ride back falls into it. The way home from there comes after it, as for every lodge guest.</summary>
        public static double CoachDayHours(double rideHours) => CoachWaitHours + 2.0 * rideHours;

        /// <summary>The part of CoachDayHours that has to fit into the day: all of it once the coach carries the guests (CoachRidesRun).</summary>
        public static double CoachFitHours(double rideHours) => CoachRidesRun ? CoachDayHours(rideHours) : 0.0;

        /// <summary>A line stop near a lodge that a line really serves. <paramref name="stopOpen"/>: the line stops there (it does not just pass),
        /// and the stop's own station is not switched off. <paramref name="runsByDay"/>: the game's own answer (switched on, not a night line, not
        /// all of its stations closed). <paramref name="wholeWay"/>: every part of the line has a path. Without a vehicle it counts only while
        /// the game does not report that it finds none, so a line just drawn and a day line at 05:00 count.</summary>
        public static bool LineServes(bool stopOpen, bool runsByDay, bool wholeWay, int vehicles, bool noVehicleFound)
            => stopOpen && runsByDay && wholeWay && (vehicles > 0 || !noVehicleFound);

        /// <summary>The straight line from a lodge to a line stop that counts as near, inclusive. NaN gives false.</summary>
        public static bool LineStopNear(double distanceM) => distanceM <= LineStopM;

        /// <summary>A target that car guests park at, so the area's parking term needs its pool. Not a mountain lodge, and not a bus depot:
        /// its guests come to the hill by coach.</summary>
        public static bool ParksGuests(bool passes, bool noRoadNeeded, bool isDepot) => passes && !noRoadNeeded && !isDepot;

        /// <summary>Where a bus depot being placed stands (the mouse line).</summary>
        public enum DepotSpot : byte { None = 0, NearLodge = 1, InTown = 2, NoLodge = 3 }

        /// <summary><paramref name="areaLodges"/>: the lodges of the depot's ski area that can serve it (a mountain lodge counts).
        /// <paramref name="nearestRoadLodgeM"/>: the straight line to the nearest road lodge of any area. Within WalkMaxM (inclusive) is
        /// too near, as PreferDepot never sends those guests past it. NaN and +inf (no road lodge) are not near.</summary>
        public static DepotSpot DepotSpotOf(double nearestRoadLodgeM, int areaLodges)
        {
            if (areaLodges <= 0)
                return DepotSpot.NoLodge;
            return nearestRoadLodgeM <= WalkMaxM ? DepotSpot.NearLodge : DepotSpot.InTown;
        }

        /// <summary>The distance the too-near line shows: steps of 50 m, at least 50, so the text holds while the cursor moves. 0 for no
        /// finite distance.</summary>
        public static int DepotShownM(double distanceM)
            => distanceM >= 0.0 && distanceM < double.PositiveInfinity ? (int)math.max(50.0, math.round(distanceM / 50.0) * 50.0) : 0;

        /// <summary>A ski day's drive, for the hub's "nobody near" row: the reach setting, at most the default 7 km. Measured: at the 12 km
        /// reach a hill with homes 9.5 km and more away got 1 guest sent in a month. The reasons: the trip alone takes about 6 game hours
        /// (TravelHours at StartSpeedCar), and the chance falls with distance (DistanceFactor).</summary>
        public static double DayTripM(int reachKm) => math.min(math.clamp(reachKm, ReachKmMin, ReachKmMax), ReachKmDefault) * 1000.0;

        /// <summary>Fewer households than this within a ski day's drive read as nobody near.</summary>
        public const int NearGuestsMin = 10;

        /// <summary>An open hill can expect almost no guests: there are households in the city and hardly any near the hill. A city with no
        /// household yet says nothing (a resort built first).</summary>
        public static bool NoGuestsNear(int households, int near) => households > 0 && near < NearGuestsMin;

        /// <summary>A distance in tenths of a km, at least 1 (the hub's Detail: 0 means no row).</summary>
        public static int TenthsKm(float distanceM) => math.max(1, (int)math.round(distanceM / 100f));

        /// <summary>1 up to 1 km, then a straight line to 0 at the reach (clamped 2..12 km). NaN or negative gives 0.</summary>
        public static double DistanceFactor(double distanceKm, int reachKm)
        {
            if (!(distanceKm >= 0.0))
                return 0.0;
            int reach = math.clamp(reachKm, ReachKmMin, ReachKmMax);
            if (distanceKm <= NearKm)
                return 1.0;
            if (distanceKm >= reach)
                return 0.0;
            return (reach - distanceKm) / (reach - NearKm);
        }

        /// <summary>Start speed, km per game hour (None reads Walk's).</summary>
        public static double StartSpeedOf(TravelClass c)
        {
            switch (c)
            {
                case TravelClass.Car: return StartSpeedCar;
                case TravelClass.NoCarFar: return StartSpeedNoCar;
                default: return StartSpeedWalk;
            }
        }

        /// <summary>Lower learning clamp, km per game hour (None reads Walk's).</summary>
        public static double MinSpeedOf(TravelClass c)
        {
            switch (c)
            {
                case TravelClass.Car: return MinSpeedCar;
                case TravelClass.NoCarFar: return MinSpeedNoCar;
                default: return MinSpeedWalk;
            }
        }

        /// <summary>Upper learning clamp, km per game hour (None reads Walk's).</summary>
        public static double MaxSpeedOf(TravelClass c)
        {
            switch (c)
            {
                case TravelClass.Car: return MaxSpeedCar;
                case TravelClass.NoCarFar: return MaxSpeedNoCar;
                default: return MaxSpeedWalk;
            }
        }

        /// <summary>Game hours = km × 1.3 / speed. A negative, NaN or infinite distance gives +∞ (never fits). The speed is floored at
        /// MinTravelSpeed (NaN gives the floor).</summary>
        public static double TravelHours(double distanceM, double speedKmPerHour)
        {
            if (!(distanceM >= 0.0) || !math.isfinite(distanceM))
                return double.PositiveInfinity;
            double v = speedKmPerHour > MinTravelSpeed ? speedKmPerHour : MinTravelSpeed;
            return distanceM / 1000.0 * DetourFactor / v;
        }

        /// <summary>The trip time the fit check reads: the track's fixed hours + TravelHours at its ride speed. A track without a lesson gives
        /// TravelHours at the class's start speed, bit for bit. A bad distance gives +∞.</summary>
        public static double TripHours(double distanceM, in ClassTrack t) => TravelHours(distanceM, t.RideKmPerHour) + t.FixedHours;

        /// <summary>TripHours for a guest without a car and a lodge with a line stop near it, learned from those trips alone (LineHours).</summary>
        public static double LineTripHours(double distanceM, in ClassTrack t) => LineHours(distanceM, t.LineFixedHours, t.LineKmPerHour, t.LineStartShare);

        /// <summary>A learned trip time. <paramref name="lineShare"/> above 0: the part of a line's start values that no trip has replaced yet.
        /// They take StartLineMost hours at most, so a far home tries the line once and its trips then tell. Share 0: the plain sum.</summary>
        public static double LineHours(double distanceM, double fixedHours, double kmPerHour, double lineShare)
        {
            double hours = TravelHours(distanceM, kmPerHour) + fixedHours;
            if (!(lineShare > 0.0) || !math.isfinite(hours))
                return hours;
            return hours - lineShare * math.max(0.0, TravelHours(distanceM, StartSpeedLine) + StartFixedLine - StartLineMost);
        }

        /// <summary>The trip time a claim was made with: LineTripHours for a line claim, else TripHours.</summary>
        public static double ExpectedHours(double distanceM, in ClassTrack t, bool line) => line ? LineTripHours(distanceM, t) : TripHours(distanceM, t);


        /// <summary>Hour of the day, 24 × frac(t). t = TimeSystem.normalizedTime (ticks mod 262,144 over 262,144, TimeSystem.cs:109-112
        /// (=)). NaN in, NaN out.</summary>
        public static double HourOf(float timeOfDay)
        {
            double t = timeOfDay;
            return 24.0 * (t - math.floor(t));
        }

        /// <summary>Lifts close at sunset, at 22:00 while the area has an open night run. <paramref name="dayClose"/> = today's
        /// DaylightRules.DayCloseHour (SkiDaylightSystem). The default, 16:30, is the clock with the day/night visual cycle off: every
        /// caller in the game passes the day's (ResortBatch DL-SRC).</summary>
        public static double CloseHourOf(bool nightRunOpen, double dayClose = CloseHour) => nightRunOpen ? NightCloseHour : dayClose;

        /// <summary>Claims from 05:00 (inclusive) to closing (exclusive). NaN gives false.</summary>
        public static bool InClaimWindow(float timeOfDay, bool nightRunOpen, double dayClose = CloseHour)
        {
            double h = HourOf(timeOfDay);
            return h >= ClaimStartHour && h < CloseHourOf(nightRunOpen, dayClose);
        }

        /// <summary>The sim frame of today's closing, now + floor((close / 24 − frac(t)) × 262,144). The result is false (and 0) outside
        /// the claim window. Frames compare like vanilla's deadline (wrapping uint).</summary>
        public static bool TryClosingFrame(uint now, float timeOfDay, bool nightRunOpen, out uint closingFrame, double dayClose = CloseHour)
        {
            closingFrame = 0u;
            if (!InClaimWindow(timeOfDay, nightRunOpen, dayClose))
                return false;
            double t = timeOfDay;
            double left = (CloseHourOf(nightRunOpen, dayClose) / 24.0 - (t - math.floor(t))) * TicksPerDay;   // > 0 inside the window
            closingFrame = now + (uint)math.floor(left);
            return true;
        }

        /// <summary>A finite, non-negative travel time plus MinStayHours fits before both vanilla's deadline and closing. The result is
        /// false when either is ≤ now. Frames compare as vanilla compares them (LeisureSystem.cs:314, 1.6.2 :308: frame ≥
        /// m_LastPossibleFrame ends the visit. Also CitizenBehaviorSystem.cs:491-495, 1.6.2 :493). It equals ClaimFits(…, MinStayHours):
        /// the same expression, so every double is identical (SkiDayTests W3).</summary>
        public static bool ClaimFits(uint now, uint vanillaDeadline, uint closingFrame, double travelHours)
            => ClaimFits(now, vanillaDeadline, closingFrame, travelHours, MinStayHours);

        /// <summary>ClaimFits with the stay reserve as an input (TripKnobs.StayHours). A stay that is not finite or below 0 reads
        /// MinStayHours.</summary>
        public static bool ClaimFits(uint now, uint vanillaDeadline, uint closingFrame, double travelHours, double stayHours)
        {
            if (!(travelHours >= 0.0) || !math.isfinite(travelHours))
                return false;
            if (vanillaDeadline <= now || closingFrame <= now)
                return false;
            double stay = math.isfinite(stayHours) && stayHours >= 0.0 ? stayHours : MinStayHours;
            double need = (travelHours + stay) * FramesPerHour;
            return need <= vanillaDeadline - now && need <= closingFrame - now;
        }

        /// <summary>The trip at the class's best speed, without a wait: what no traffic can beat.</summary>
        public static double BestTripHours(double distanceM, TravelClass c) => TravelHours(distanceM, MaxSpeedOf(c));

        /// <summary>A worker's or student's deadline on a day off: bedtime alone. Vanilla's leisure deadline is the earlier of bedtime and
        /// the next work or school time with no off-day test (1.6.2 CitizenBehaviorSystem.cs:472-485). However, the game's own work and
        /// school checks skip an off day (WorkerSystem.cs:350, StudentSystem.cs:316: the same coin for both). The time left until
        /// sleepStart is as CitizenBehaviorSystem.GetTimeLeftUntilInterval computes it. The deadline is never earlier than
        /// vanilla's.</summary>
        public static uint OffDayDeadline(uint vanillaDeadline, uint now, float timeOfDay, float sleepStart)
        {
            float left = timeOfDay < sleepStart ? sleepStart - timeOfDay : 1f - timeOfDay + sleepStart;
            return math.max(vanillaDeadline, now + (uint)(left * TicksPerDay));
        }

        /// <summary>The claim's m_LastPossibleFrame: closing, never later than vanilla's.</summary>
        public static uint ClaimDeadline(uint vanillaDeadline, uint closingFrame) => math.min(vanillaDeadline, closingFrame);


        /// <summary>The four settings at their defaults.</summary>
        public static Knobs DefaultKnobs()
        {
            return new Knobs
            {
                LocalsPct = LocalsPctDefault, TouristsPct = TouristsPctDefault,
                ReachKm = ReachKmDefault, PowderPct = PowderPctDefault,
            };
        }

        /// <summary>The trip knobs at the constants (stay MinStayHours, floors MinSpeedWalk / MinSpeedCar / MinSpeedNoCar). Printed in the
        /// ARMED line, not exposed in Options.</summary>
        public static TripKnobs DefaultTripKnobs()
        {
            return new TripKnobs
            {
                StayHours = MinStayHours, FloorWalk = MinSpeedWalk, FloorCar = MinSpeedCar, FloorNoCar = MinSpeedNoCar,
            };
        }

        /// <summary>The class's learning floor from the knobs (None reads Walk's). A floor that is NaN, infinite or not &gt; 0 reads
        /// MinSpeedOf(c). At the defaults FloorOf(c, k) == MinSpeedOf(c) exactly.</summary>
        public static double FloorOf(TravelClass c, in TripKnobs k)
        {
            double f;
            switch (c)
            {
                case TravelClass.Car: f = k.FloorCar; break;
                case TravelClass.NoCarFar: f = k.FloorNoCar; break;
                default: f = k.FloorWalk; break;
            }
            return f > 0.0 && math.isfinite(f) ? f : MinSpeedOf(c);
        }

        /// <summary>Each knob to its Min..Max. Defensive only: the settings readers already clamp with the same
        /// constants.</summary>
        public static Knobs ClampKnobs(in Knobs k)
        {
            return new Knobs
            {
                LocalsPct = math.clamp(k.LocalsPct, LocalsPctMin, LocalsPctMax),
                TouristsPct = math.clamp(k.TouristsPct, TouristsPctMin, TouristsPctMax),
                ReachKm = math.clamp(k.ReachKm, ReachKmMin, ReachKmMax),
                PowderPct = math.clamp(k.PowderPct, PowderPctMin, PowderPctMax),
            };
        }

        /// <summary>PriceFactor at no tolerance and a worth of 1: 1 up to ₵40, 0.7 at ₵100, 0.2 at ₵200, 0 from ₵240.</summary>
        public static double PriceFactor(int ticketPrice)
            => PriceFactor(ticketPrice, 0);

        /// <summary>PriceFactor at a worth of 1 (an attraction of 100 or less).</summary>
        public static double PriceFactor(int ticketPrice, int tolerance) => PriceFactor(ticketPrice, tolerance, 1.0);

        /// <summary>P = clamp01((240 Q + max(0, tolerance) − clamp(price, 0, 500)) / 200 Q), Q = <paramref name="worth"/>, what a day here is
        /// worth (SkiWorthRules.DayWorth: 1 to 3). The curve keeps its shape in units of Q: every price stretches with the attraction. The
        /// area's best lodge's PriceTolerance (A-frame / hut 0, mid 20, luxury 40) moves it right by that much. At Q 1 and tolerance 40: 1 up
        /// to ₵80, 0.4 at ₵200, 0 from ₵280. Exact in double at Q 1 (whole numbers before the one division).</summary>
        public static double PriceFactor(int ticketPrice, int tolerance, double worth) => PriceCurve(PriceFullAt, ticketPrice, tolerance, worth);

        /// <summary>The one line both price curves use: (fullAt Q + tolerance − price) / (PriceSpan Q), held to 0..1.</summary>
        private static double PriceCurve(int fullAt, int ticketPrice, int tolerance, double worth)
        {
            double q = SkiWorthRules.Clean(worth);
            return Unit01((fullAt * q + math.clamp(tolerance, 0, PriceMax) - math.clamp(ticketPrice, 0, PriceMax)) / (PriceSpan * q));
        }

        /// <summary>1.0.3: the share of game-sent tourist parties (vanilla attraction outings, not ski days) that pay the ticket instead of
        /// walking away. P = clamp01((300 Q + max(0, tolerance) − clamp(price, 0, 500)) / 200 Q), Q = the worth of a day. At Q 1: 1 up to the
        /// default ticket 100 (plus the area's best lodge's tolerance, as PriceFactor), 0.5 at 200 (0.7 with the luxury lodge's 40). It is the
        /// resident curve moved 60 to the right with the same slope, so its own-price elasticity just above 100 is −0.5 against −0.71 for
        /// PriceFactor there: a destination guest's ticket is a small part of the trip (travel and lodging), so it deters less. The −0.5 is a
        /// design value (stated assumption, no source pins it).</summary>
        public static double PartyPriceFactor(int ticketPrice, int tolerance, double worth) => PriceCurve(PartyPriceFullAt, ticketPrice, tolerance, worth);

        /// <summary>The party's price roll: one per party (household) per game day (DayKey), independent of TouristRoll.</summary>
        public static double PartyPriceRoll(int householdIndex, int householdVersion, int dayKey)
            => UnitOf(Mix64(Mix64(KeyOf(householdIndex, householdVersion) ^ PartyPriceSalt) ^ (uint)dayKey));

        /// <summary>True when the party pays (stays): always at a factor of 1 (no roll, so a city at the default price keeps today's numbers
        /// exactly), else roll &lt; PartyPriceFactor. Tickets off (price 0) always stays.</summary>
        public static bool PartyStays(int ticketPrice, int tolerance, double worth, int householdIndex, int householdVersion, int dayKey)
        {
            double f = PartyPriceFactor(ticketPrice, tolerance, worth);
            return f >= 1.0 || PartyPriceRoll(householdIndex, householdVersion, dayKey) < f;
        }

        /// <summary>The gate decision of: true when an arrival walks away at the price. Only a game-sent party (outing) can; a party on
        /// a destination pass never does (it paid for the season), and neither does any arrival that PartyStays.</summary>
        public static bool PartyWalksAway(bool outing, bool onDestPass, int ticketPrice, int tolerance, double worth, int householdIndex, int householdVersion, int dayKey)
            => outing && !onDestPass && !PartyStays(ticketPrice, tolerance, worth, householdIndex, householdVersion, dayKey);

        /// <summary>Open share, value-weighted (Result.RunsValue / Result.RunsValueFull = the hub's "open %"). The result is 0 unless the
        /// full value is finite and &gt; 0.</summary>
        public static double OpenShare(double runsValue, double runsValueFull)
        {
            if (!math.isfinite(runsValueFull) || !(runsValueFull > 0.0))
                return 0.0;
            return Unit01(runsValue / runsValueFull);
        }

        /// <summary>W / Wt = open × (1 + s × powder × pull / 100), s = 1 residents, 0.25 tourists. pull is clamped 0..200 (0 ignores
        /// powder).</summary>
        public static double SnowFactor(GuestKind who, double openShare, double powder, int powderPct)
        {
            double s = who == GuestKind.Tourist ? TouristPowderShare : 1.0;
            int pull = math.clamp(powderPct, PowderPctMin, PowderPctMax);
            return Unit01(openShare) * (1.0 + s * Unit01(powder) * pull / 100.0);
        }

        /// <summary>The powder-day rush: the factor on Chance in the early hours of a powder day. 1 + s x powder from 05:00 to
        /// 09:00, linear to 1 at 10:00; s = 1.0 residents, 0.5 tourists. It is exactly 1 when the option is off, below the powder mark
        /// (NaN counts as none), or outside 05:00..10:00 (NaN hour too). <paramref name="hour"/> is the clock in hours (0..24).</summary>
        public static double RushFactor(GuestKind who, double powder, double hour, bool on)
        {
            if (!on || !PowderMark(powder) || !(hour >= RushStartHour) || !(hour < RushEndHour))
                return 1.0;
            double s = who == GuestKind.Tourist ? TouristRushShare : ResidentRushShare;
            double gain = s * Unit01(powder);
            double w = hour <= RushFullEndHour ? 1.0 : (RushEndHour - hour) / (RushEndHour - RushFullEndHour);
            return 1.0 + gain * w;
        }

        /// <summary>The powder the rush reads (AreaJob.RushPowder, once per snapshot: at least hourly). Inside the rush hours
        /// (RushStartHour to RushEndHour) the highest powder at the mark seen since RushStartHour this morning (<paramref name="latched"/>
        /// = the last value; NaN or below the mark reads 0), so a storm that ended overnight keeps its rush while the 24 h window slides
        /// past it. Outside the rush hours 0 (the next morning starts again).</summary>
        public static double RushLatch(double latched, double powder, double hour)
        {
            if (!(hour >= RushStartHour) || !(hour < RushEndHour))
                return 0.0;
            double now = PowderMark(powder) ? powder : 0.0;
            return latched > now ? latched : now;
        }

        /// <summary>The rush line's watch at this clock: 0 before the first chair (LiftsOpenHour, nothing to watch), 1 from the first chair
        /// to RushEventHour (sample the longest line, keep the max), 2 from RushEventHour (sample, then decide once on the max). NaN:
        /// 0.</summary>
        public static int RushWatchStep(double hour) => !(hour >= LiftsOpenHour) ? 0 : hour < RushEventHour ? 1 : 2;

        /// <summary>The claims the rush added, expected: claims x (1 - base / chance), where chance and base are the summed chances of the
        /// rushed decisions with and without the rush. 0 with no claims or no chance.</summary>
        public static double RushExtraClaims(int claims, double chanceSum, double baseSum) =>
            claims > 0 && chanceSum > 0.0 && baseSum >= 0.0 ? claims * Math.Max(0.0, 1.0 - baseSum / chanceSum) : 0.0;

        /// <summary>Chance after the rush: <paramref name="chance"/> x <paramref name="rush"/>, clamped to [0, 1]. With a rush of exactly 1
        /// it returns <paramref name="chance"/> unchanged (RU-OFF: the same double as before the rush existed).</summary>
        public static double WithRush(double chance, double rush) => rush == 1.0 ? chance : Unit01(chance * rush);

        /// <summary>Chance after the word of mouth of the last season's goals (SeasonGoalRules.WordOfMouth) and what the area is known for
        /// (SpecialtyRules.Factor), outside the caps. Exactly 1 changes nothing.</summary>
        public static double WithWordOfMouth(double chance, double factor) => factor == 1.0 ? chance : Unit01(chance * factor);

        /// <summary>The powder that the rush reads on an area's opening morning with a crowd: a powder day's.</summary>
        public static double CrowdPowder(double latched, bool crowd, double hour) => crowd && hour >= RushStartHour && hour < RushEndHour ? 1.0 : latched;

        /// <summary>The last hour of the tilt's window, exclusive: closing minus MinStayHours (14:30 for a 16:30 sunset, 20:00 with a night run). A
        /// decision at or after it never fits (ClaimFits needs the stay before closing, even with no travel).</summary>
        public static double TiltWindowEnd(bool nightRunOpen, double dayClose = CloseHour) => CloseHourOf(nightRunOpen, dayClose) - MinStayHours;

        /// <summary>The tilt's raw weight: TiltMorningRatio up to 09:00, linear to 1 at 11:00, 1 after. NaN reads 1.</summary>
        public static double TiltRaw(double hour)
        {
            if (hour <= TiltHighEndHour)
                return TiltMorningRatio;
            if (!(hour < TiltLowFromHour))
                return 1.0;   // NaN too
            return TiltMorningRatio + (1.0 - TiltMorningRatio) * (hour - TiltHighEndHour) / (TiltLowFromHour - TiltHighEndHour);
        }

        /// <summary>The integral of TiltRaw from ClaimStartHour to <paramref name="end"/> (closed form, end clamped to [ClaimStartHour,
        /// 24]).</summary>
        public static double TiltRawIntegral(double end)
        {
            double e = math.clamp(end, ClaimStartHour, 24.0);
            double high = math.min(e, TiltHighEndHour) - ClaimStartHour;   // ClaimStartHour < TiltHighEndHour
            double sum = high * TiltMorningRatio;
            if (e > TiltHighEndHour)
            {
                double r = math.min(e, TiltLowFromHour);
                sum += (r - TiltHighEndHour) * (TiltMorningRatio + TiltRaw(r)) * 0.5;   // the ramp: a trapezoid
            }
            if (e > TiltLowFromHour)
                sum += e - TiltLowFromHour;
            return sum;
        }

        /// <summary>The scale that makes the mean of the tilt over [ClaimStartHour, TiltWindowEnd) exactly 1.</summary>
        public static double TiltScale(bool nightRunOpen, double dayClose = CloseHour)
        {
            double end = TiltWindowEnd(nightRunOpen, dayClose);
            double integral = TiltRawIntegral(end);
            return integral > 0.0 ? (end - ClaimStartHour) / integral : 1.0;
        }

        /// <summary>The morning tilt: the factor on a RESIDENT's ski-day chance at this clock. It is TiltRaw(hour) x TiltScale(night)
        /// inside the claim window (05:00 to closing), so it is 1.46 before 09:00 and 0.49 after 11:00 on a day hill, 1.75 and 0.58 with a
        /// night run. Exactly 1 when the option is off, for tourists, outside the claim window, or for a NaN hour. Tourists keep 1: their
        /// roll is once per party per day (TouristRoll), so a party already goes at its first decision of the day, and a tilt would raise
        /// their daily volume to the peak factor instead of moving it.</summary>
        public static double MorningTilt(GuestKind who, double hour, bool nightRunOpen, bool on, double dayClose = CloseHour)
        {
            if (!on || who != GuestKind.Resident || !(hour >= ClaimStartHour) || !(hour < CloseHourOf(nightRunOpen, dayClose)))
                return 1.0;
            return TiltRaw(hour) * TiltScale(nightRunOpen, dayClose);
        }

        /// <summary>The chance after the tilt, <paramref name="chance"/> x <paramref name="tilt"/> clamped to [0, 1]. A factor of exactly 1
        /// returns <paramref name="chance"/> unchanged (TL-OFF: the same double as before the tilt existed). The tilt acts outside the caps
        /// (ResidentCap bounds the base share before W, P and the school factor), so a capped hill keeps its daily volume too. Only the
        /// clamp at 1 can lose volume: a chance above 1 / peak (0.68 day, 0.57 night) loses the part over 1 (TL-3).</summary>
        public static double WithTilt(double chance, double tilt) => tilt == 1.0 ? chance : Unit01(chance * tilt);

        /// <summary>base = min(cap, pct/100 × share × distanceFactor), share A/100 residents, A/200 tourists. The factors × W × P ×
        /// confidence apply outside the cap (powder and price always act). Knobs are clamped and every input is sanitized, so the result is
        /// in [0, 0.6] residents, [0, 0.45] tourists. It equals Chance(…, ticketPrice, 0, 1.0, confidence, knobs) bit for bit.</summary>
        public static double Chance(GuestKind who, int attraction, double distanceKm, double openShare, double powder,
                                    int ticketPrice, double confidence, in Knobs knobs)
        {
            return Chance(who, attraction, distanceKm, openShare, powder, ticketPrice, 0, 1.0, confidence, knobs);
        }

        /// <summary>As the 8-argument Chance, with P = PriceFactor(ticketPrice, priceTolerance) (the area's best lodge's tolerance). For
        /// RESIDENTS only, the result also gets × schoolFactor after every other factor. It applies outside the cap, like W and P.
        /// SchoolRule.DemandFactorOf gives 1 or 1.2. A NaN or non-positive factor reads 1. Tourists ignore it. The result is clamped to [0,
        /// 1] (residents reach 0.72 at the most with the school, tourists 0.45).</summary>
        public static double Chance(GuestKind who, int attraction, double distanceKm, double openShare, double powder,
                                    int ticketPrice, int priceTolerance, double schoolFactor, double confidence, in Knobs knobs)
        {
            return Chance(who, attraction, distanceKm, openShare, powder, ticketPrice, priceTolerance, schoolFactor, confidence, knobs, false);
        }

        /// <summary>As the 10-argument Chance, except that a pass holder gets P = 1 in place of PriceFactor. A pass holder is a
        /// household with a SkiSeasonPass for this season (residents only, the caller decides). The pass is sunk cost, so the ticket price no
        /// longer deters it. With <paramref name="passHolder"/> false this is the 10-argument Chance bit for bit.</summary>
        public static double Chance(GuestKind who, int attraction, double distanceKm, double openShare, double powder,
                                    int ticketPrice, int priceTolerance, double schoolFactor, double confidence, in Knobs knobs,
                                    bool passHolder)
            => ChanceAt(who, attraction, distanceKm, openShare, powder, ticketPrice, priceTolerance, schoolFactor, confidence, knobs, passHolder, 1.0, 1.0);

        /// <summary>The chance at a worth of a day Q: P is PriceFactor at the guest's own worth (<paramref name="guestWorth"/>, SkiBudgetRules.GuestWorth), and the residents' cap is ResidentCap x Q, so an attraction above
        /// 80 still brings more people from close by. The tourists' cap stays (they weigh the area against the whole city already).</summary>
        private static double ChanceAt(GuestKind who, int attraction, double distanceKm, double openShare, double powder,
                                       int ticketPrice, int priceTolerance, double schoolFactor, double confidence, in Knobs knobs,
                                       bool passHolder, double worth, double guestWorth)
        {
            Knobs k = ClampKnobs(knobs);
            double d = DistanceFactor(distanceKm, k.ReachKm);
            int a = math.clamp(attraction, 0, MaxAttraction);
            double b = who == GuestKind.Tourist
                ? math.min(TouristCap, k.TouristsPct / 100.0 * a / 200.0 * d)
                : math.min(ResidentCap * SkiWorthRules.Clean(worth), k.LocalsPct / 100.0 * a / 100.0 * d);
            double p = b * SnowFactor(who, openShare, powder, k.PowderPct) * (passHolder ? 1.0 : PriceFactor(ticketPrice, priceTolerance, guestWorth)) * Unit01(confidence);
            if (who == GuestKind.Resident && schoolFactor > 0.0 && schoolFactor != 1.0 && math.isfinite(schoolFactor))
                p *= schoolFactor;   // last: with 1.0 (no school) p is today's bit for bit
            return Unit01(p);
        }

        /// <summary>As the 11-argument Chance, times <paramref name="groomFactor"/>: what missed grooming costs
        /// (GroomDemandRules, the area's mean over its open trails). It applies to residents and tourists, outside the caps like W and P. This
        /// is the only place it enters. With 1 (every trail groomed as guests expect, or a city that needs no groomers yet) or a value that is
        /// not a number in 0 to 1 it does nothing. <paramref name="worth"/> = the worth of a day here (SkiWorthRules.DayWorth): with 1 this is
        /// the 11-argument Chance bit for bit.</summary>
        public static double Chance(GuestKind who, int attraction, double distanceKm, double openShare, double powder,
                                    int ticketPrice, int priceTolerance, double schoolFactor, double confidence, in Knobs knobs,
                                    bool passHolder, double groomFactor, double worth)
            => Chance(who, attraction, distanceKm, openShare, powder, ticketPrice, priceTolerance, schoolFactor, confidence, knobs, passHolder, groomFactor, worth, worth);

        /// <summary>The same for a guest with a budget of its own: the price is judged at <paramref name="guestWorth"/> (SkiBudgetRules.GuestWorth). The
        /// cap keeps the area's worth: a budget does not move people closer.</summary>
        public static double Chance(GuestKind who, int attraction, double distanceKm, double openShare, double powder,
                                    int ticketPrice, int priceTolerance, double schoolFactor, double confidence, in Knobs knobs,
                                    bool passHolder, double groomFactor, double worth, double guestWorth)
        {
            double p = ChanceAt(who, attraction, distanceKm, openShare, powder, ticketPrice, priceTolerance, schoolFactor, confidence, knobs, passHolder, worth, guestWorth);
            return groomFactor >= 0.0 && groomFactor < 1.0 ? p * groomFactor : p;
        }

        /// <summary>The percent of leisure tries the game lets through in a city of this size, its own rule
        /// (CitizenBehaviorSystem.cs:528): min(80, round(200 / root(trafficReduction x population))). 80 up to about 15,600 people, 19 at
        /// 286,700. At least 1 here.</summary>
        public static int LetThroughPct(int population, float trafficReduction)
        {
            float root = math.sqrt(math.max(0f, trafficReduction) * math.max(0, population));
            return math.clamp((int)math.round(200f / math.max(1f, root)), 1, DrawLetThroughMax);
        }

        /// <summary>The draw: min(80 / let through, free room / DrawRoomStep), at least 1. The first part gives back what the game thins out in a
        /// large city, the second lets a hill have it only as far as it has room. Exactly 1 in a town that keeps its 80 percent, and at a hill
        /// with room for DrawMinRoom guests or fewer. <paramref name="freeRoom"/> = FreeRoom, 0 = not
        /// known.</summary>
        public static double Draw(int letThroughPct, int freeRoom)
        {
            if (freeRoom <= DrawMinRoom || letThroughPct <= 0 || letThroughPct >= DrawLetThroughMax)
                return 1.0;
            return math.max(1.0, math.min(DrawLetThroughMax / (double)letThroughPct, freeRoom / (double)DrawRoomStep));
        }

        /// <summary>The ski days of a learning day that ended: did many run out of time on the way? At least LateMinGuests of them, fewer than
        /// LateBelow arrived, and at least half of the failures were still on the way when the time ran out (ReachCause.OutOfTime).</summary>
        public static bool ManyTooLate(int arrived, int failed, int outOfTime)
        {
            long a = math.max(0, arrived), f = math.max(0, failed);
            return a + f >= LateMinGuests && a < LateBelow * (a + f) && 2L * outOfTime >= f;
        }

        /// <summary>The decisions of a learning day: was the learned trip too long for nearly all of them? Only trips count that the best speed
        /// (BestTripHours) would make, so an evening or a guest who soon has to work says nothing. At least LateMinGuests decisions.</summary>
        public static bool MostTooLong(int tooLong, int fit)
        {
            long bad = math.max(0, tooLong), good = math.max(0, fit);
            return bad + good >= LateMinGuests && bad >= TooLongTimes * good;
        }

        /// <summary>A decision refused for a trip too long counts against an area only when the guest had no area in time: one who skis at the
        /// near area is not a guest the far one lost.</summary>
        public static bool CountsTooLong(bool tooLongHere, bool inTimeElsewhere) => tooLongHere && !inTimeElsewhere;

        /// <summary>The careful start after a load is over: enough trips have ended to teach the trip time, or a small hill has waited long enough.
        /// <paramref name="guestDays"/> = days on which a ski day ended.</summary>
        public static bool DrawStartOver(int endedSinceLoad, int guestDays) => endedSinceLoad >= DrawStartGuests || guestDays >= DrawStartDays;

        /// <summary>The draw with a part of what goes beyond 1: never below 1, so nobody comes less often than without the draw.</summary>
        public static double DrawPart(double draw, double part) => draw > 1.0 && part < 1.0 ? 1.0 + (draw - 1.0) * Unit01(part) : draw;

        /// <summary>A resident's chance with the draw, the last factor of all: chance x draw, no higher than DrawChanceTop and never below the
        /// chance without it. A draw of 1 or less returns <paramref name="chance"/> unchanged (the same double).</summary>
        public static double WithDraw(double chance, double draw)
            => draw > 1.0 ? math.max(chance, math.min(DrawChanceTop, chance * draw)) : chance;

        /// <summary>The room the draw may fill: a full day with everything open (<paramref name="fullDayRoom"/>) minus the tourist guests of a day.
        /// That is an average day of last month (<paramref name="touristsLastMonth"/> over <paramref name="daysPerMonth"/>), or today's so far when
        /// they are more already.</summary>
        public static int FreeRoom(int fullDayRoom, int touristsLastMonth, int daysPerMonth, int touristsToday)
        {
            int perDay = (int)math.ceil(math.max(0, touristsLastMonth) / (double)math.max(1, daysPerMonth));
            return math.max(0, fullDayRoom - math.max(perDay, math.max(0, touristsToday)));
        }

        /// <summary>The game days of one month (1 in the base game, more with a mod for longer months).</summary>
        public static int DaysPerMonth(int daysPerYear) => math.max(1, (int)math.round(daysPerYear / 12.0));

        /// <summary>The top of the draw: how many more residents may come with it now, the free room minus the residents on the way or at the
        /// hill. A failed trip and a guest who went home give their place back. At 0 the draw is off and the chance without it stays
        /// (DrawNow), so no city sends fewer guests than before. int.MaxValue at a draw of 1.</summary>
        public static int DrawPlaces(double draw, int freeRoom, int residentsNow)
            => draw > 1.0 ? math.max(0, freeRoom - math.max(0, residentsNow)) : int.MaxValue;

        /// <summary>The draw for one decision: 1 (no draw) once no place is left for it.</summary>
        public static double DrawNow(double draw, int places) => places > 0 ? draw : 1.0;

        /// <summary>Best area: false unless p &gt; 0. Higher p wins (no best yet = 0). A tie goes to the shorter distance, then the lower
        /// sign (EntityRef.CompareTo: Index, then Version).</summary>
        public static bool IsBetter(double p, double distanceM, EntityRef sign, double bestP, double bestDistanceM, EntityRef bestSign)
        {
            if (!(p > 0.0))
                return false;
            if (!(bestP > 0.0) || p > bestP)
                return true;
            if (p < bestP)
                return false;
            if (distanceM != bestDistanceM)
                return distanceM < bestDistanceM;
            return sign.CompareTo(bestSign) < 0;
        }

        /// <summary>IsBetter with the attraction: two areas that both stand at DrawChanceTop would else tie by distance alone. There the higher
        /// attraction wins. Every other case is the rule above.</summary>
        public static bool IsBetter(double p, double distanceM, EntityRef sign, int attraction, double bestP, double bestDistanceM, EntityRef bestSign, int bestAttraction)
            => p == DrawChanceTop && bestP == DrawChanceTop && attraction != bestAttraction
                ? attraction > bestAttraction
                : IsBetter(p, distanceM, sign, bestP, bestDistanceM, bestSign);

        /// <summary>splitmix64 finalizer, the constants of RunSnowRules.Mix64 (re-stated: this file links alone).</summary>
        public static ulong Mix64(ulong x)
        {
            unchecked
            {
                x += 0x9E3779B97F4A7C15UL;
                x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
                x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
                return x ^ (x >> 31);
            }
        }

        /// <summary>An entity's (Index, Version) as one 64-bit key.</summary>
        public static ulong KeyOf(int index, int version) => ((ulong)(uint)index << 32) | (uint)version;

        /// <summary>The top 53 bits as a double in [0, 1), exact.</summary>
        public static double UnitOf(ulong h) => (h >> 11) * (1.0 / 9007199254740992.0);

        /// <summary>Resident roll, one per decision. decisionFrame = SkiDayTiming.NextLeisureVisit(chunk slice, now, leisure interval). It
        /// is the frame LeisureSystem takes this decision. It is the same for its up to 15 sightings and new for the next decision. It is
        /// not m_LastPossibleFrame: CBS sets that to day start + a per-citizen constant (CitizenBehaviorSystem.cs:434-441, :472-494; 1.6.2
        /// :473-493), one value for every decision of a day.</summary>
        public static double ResidentRoll(int citizenIndex, int citizenVersion, uint decisionFrame)
            => UnitOf(Mix64(Mix64(KeyOf(citizenIndex, citizenVersion) ^ ResidentSalt) ^ decisionFrame));

        /// <summary>Tourist roll: one per party (household) per game day (DayKey), so a party skis together.</summary>
        public static double TouristRoll(int householdIndex, int householdVersion, int dayKey)
            => UnitOf(Mix64(Mix64(KeyOf(householdIndex, householdVersion) ^ TouristSalt) ^ (uint)dayKey));

        /// <summary>roll &lt; p (a p of 0 or NaN never hits).</summary>
        public static bool Hit(double roll, double p) => roll < p;


        /// <summary>Prior: Walk 1, Car 1, NoCarFar 0.1 (1 in 10 until such guests arrive), None 0.</summary>
        public static double PriorOf(TravelClass c)
        {
            switch (c)
            {
                case TravelClass.Walk: return PriorWalk;
                case TravelClass.Car: return PriorCar;
                case TravelClass.NoCarFar: return PriorNoCar;
                default: return 0.0;
            }
        }

        /// <summary>A fresh track (load, new area): no outcome yet, the class's start speed, no fixed part.</summary>
        public static ClassTrack NewTrack(TravelClass c) => new ClassTrack
        {
            SpeedKmPerHour = StartSpeedOf(c), RideKmPerHour = StartSpeedOf(c), LineFixedHours = StartFixedLine, LineKmPerHour = StartSpeedLine,
            LineStartShare = 1.0,
        };

        /// <summary>clamp((A + 4 × prior) / (A + F + 4), 0.1, 1), A and F floored at 0 (NaN gives 0). A NaN ratio reads the floor. Start:
        /// Walk / Car 1, NoCarFar 0.1. It reads today and the older days (EndTripDay). The order within a day does not count: all trips that
        /// run out of time end together, at closing.</summary>
        public static double Confidence(TravelClass c, in ClassTrack t) => ConfidenceOf(PriorOf(c), t.DaysArrived, t.DaysFailed);

        /// <summary>Confidence for a guest without a car and a lodge with a line stop near it: the outcomes of those trips alone, the start
        /// PriorNoCarLine. 16 failed trips without an arrival bring it to the floor.</summary>
        public static double LineConfidence(in ClassTrack t) => ConfidenceOf(PriorNoCarLine, t.LineArrived, t.LineFailed);

        /// <summary>The trust the pass sale rates a home with, by the way it travels to its nearest lodge. <paramref name="line"/>: that lodge has a
        /// line stop near it, so a home without a car reads <paramref name="byLine"/>, the trust of those trips (LineConfidence).</summary>
        public static double SaleConfidence(TravelClass c, bool line, double walk, double car, double noCar, double byLine)
            => c == TravelClass.Walk ? walk : c == TravelClass.Car ? car : line ? byLine : noCar;

        /// <summary>The same for about the last 40 outcomes: the hub's car row (UpdateCannotReach).</summary>
        public static double RecentConfidence(TravelClass c, in ClassTrack t) => ConfidenceOf(PriorOf(c), t.Arrived, t.Failed);

        private static double ConfidenceOf(double prior, double arrived, double failed)
        {
            double a = arrived > 0.0 ? arrived : 0.0;
            double f = failed > 0.0 ? failed : 0.0;
            double conf = (a + PriorWeight * prior) / (a + f + PriorWeight);
            return conf > 1.0 ? 1.0 : (conf >= ConfidenceMin ? conf : ConfidenceMin);
        }

        /// <summary>The outcome adds 1 to its side. The recent counts decay by 0.975 (about 40 outcomes), the days' counts only at the end of a day
        /// (EndTripDay). Resolved counts outcomes (saturating). A failure is a claim whose Leisure lost the lodge without arriving, or whose deadline passed.
        /// <paramref name="line"/>: the claim's Line. Its outcome joins the line's counts, not the days' of the plain trips.</summary>
        public static void RecordOutcome(ref ClassTrack t, bool arrived, bool line = false)
        {
            t.Arrived = t.Arrived * TrackKeep + (arrived ? 1.0 : 0.0);
            t.Failed = t.Failed * TrackKeep + (arrived ? 0.0 : 1.0);
            if (line)
            {
                t.LineArrived += arrived ? 1.0 : 0.0;
                t.LineFailed += arrived ? 0.0 : 1.0;
                t.LineEndedToday++;
                t.LineArrivedToday += arrived ? 1 : 0;
            }
            else
            {
                t.DaysArrived += arrived ? 1.0 : 0.0;
                t.DaysFailed += arrived ? 0.0 : 1.0;
                t.EndedToday++;
                t.ArrivedToday += arrived ? 1 : 0;
            }
            t.CauseNoRoute *= TrackKeep;
            t.CauseStuck *= TrackKeep;
            t.CauseNeverLeft *= TrackKeep;
            t.CauseOutOfTime *= TrackKeep;
            if (t.Resolved < int.MaxValue)
                t.Resolved++;
        }

        /// <summary>Adds 1 to a failure's cause. Call right after RecordOutcome(false), so it fades in the same window. None adds nothing.</summary>
        public static void RecordCause(ref ClassTrack t, ReachCause cause)
        {
            switch (cause)
            {
                case ReachCause.NoRoute: t.CauseNoRoute += 1.0; break;
                case ReachCause.Stuck: t.CauseStuck += 1.0; break;
                case ReachCause.NeverLeft: t.CauseNeverLeft += 1.0; break;
                case ReachCause.OutOfTime: t.CauseOutOfTime += 1.0; break;
            }
        }

        /// <summary>The cause of one failed claim, first match.
        /// 1. NoRoute: the walker carried Divert{PathFailed} at the start. Vanilla sets that divert when the trip's pathfind returned an empty
        ///    path (TripNeededSystem.cs:1562, :683-686 in 1.6.4f1). So the pathfinder found no route from home to the lodge.
        /// 2. NeverLeft: never departed, or departed but the walker never moved off (MoveFrame 0).
        /// 3. Stuck: moved off, and the walker or the lead vehicle showed PathOwner Failed or Stuck on the way. UNVERIFIED mapping: the marker
        ///    is transient and joins "lost its path" with "stuck in traffic", so the tip names both.
        /// 4. OutOfTime: moved off with no path marker and the deadline passed (outcome 2, Expired).
        /// Else None: gone or retargeted after moving off with no marker (the guest changed plans). No claim is made for those.</summary>
        public static ReachCause ReachCauseOf(int outcome, bool departed, bool movedOff, bool pathFailedAtStart, bool walkerPathFailed,
                                              bool vehiclePathFailed)
        {
            if (pathFailedAtStart)
                return ReachCause.NoRoute;
            if (!departed || !movedOff)
                return ReachCause.NeverLeft;
            if (walkerPathFailed || vehiclePathFailed)
                return ReachCause.Stuck;
            return outcome == 2 ? ReachCause.OutOfTime : ReachCause.None;
        }

        /// <summary>A cause is named only when it holds at least this share of the faded failures, and at least ReachCauseMin of them.</summary>
        public const double ReachCauseShare = 0.5;
        public const double ReachCauseMin = 5.0;

        /// <summary>The dominant failure cause of a track, or None. The largest cause wins (ties: the lower number). It must hold at
        /// least half of the faded failures (Failed also counts the failures with no cause), so the tip claims only what most failures show.</summary>
        public static ReachCause DominantCause(in ClassTrack t)
        {
            double f = t.Failed > 0.0 ? t.Failed : 0.0;
            ReachCause best = ReachCause.None;
            double top = 0.0;
            Pick(ref best, ref top, t.CauseNoRoute, ReachCause.NoRoute);
            Pick(ref best, ref top, t.CauseStuck, ReachCause.Stuck);
            Pick(ref best, ref top, t.CauseNeverLeft, ReachCause.NeverLeft);
            Pick(ref best, ref top, t.CauseOutOfTime, ReachCause.OutOfTime);
            if (best == ReachCause.None || !(top >= ReachCauseMin) || !(top >= ReachCauseShare * f))
                return ReachCause.None;
            return best;
        }

        private static void Pick(ref ReachCause best, ref double top, double count, ReachCause cause)
        {
            if (count > top)
            {
                top = count;
                best = cause;
            }
        }

        /// <summary>Speed learning from claim to arrival. It is skipped for arrival ≤ claim, under 300 m (or NaN) or under 0.05 game hours.
        /// sample = clamp(km × 1.3 / hours, Min, Max). Speed moves a quarter of the way to the sample (an unset speed starts from the
        /// class's start speed). Returns whether it applied. It equals LearnSpeed(…, DefaultTripKnobs()), whose floors are MinSpeedOf(c)
        /// exactly (bit-identical, SkiDayTests W9).</summary>
        public static bool LearnSpeed(ref ClassTrack t, TravelClass c, double distanceM, uint claimFrame, uint arrivalFrame)
            => LearnSpeed(ref t, c, distanceM, claimFrame, arrivalFrame, DefaultTripKnobs());

        /// <summary>LearnSpeed with the floor from the knobs (FloorOf). Touches SpeedKmPerHour only: the arrivals' plain speed, for the logs.
        /// The fit check reads TripHours. Returns whether it applied.</summary>
        public static bool LearnSpeed(ref ClassTrack t, TravelClass c, double distanceM, uint claimFrame, uint arrivalFrame, in TripKnobs k)
        {
            if (!TrySpeedSample(c, distanceM, claimFrame, arrivalFrame, k, out double sample))
                return false;
            double v = t.SpeedKmPerHour > 0.0 ? t.SpeedKmPerHour : StartSpeedOf(c);
            t.SpeedKmPerHour = v + SpeedLearnRate * (sample - v);
            return true;
        }

        /// <summary>One guest's whole trip, claim to arrival, also a late one: one lesson for the trip time. Returns false (no lesson) for a
        /// trip that is none (TryTrip).</summary>
        public static bool LearnTrip(ref ClassTrack t, double distanceM, uint claimFrame, uint arrivalFrame, bool line = false)
        {
            if (!TryTrip(distanceM, claimFrame, arrivalFrame, out double hours))
                return false;
            AddLesson(ref t, distanceM, hours, line);
            return true;
        }

        /// <summary>One guest who did not arrive but was on the road until <paramref name="lastNotThereFrame"/>: his trip takes at least that
        /// long. It is a lesson only when that is longer than expected. The hours he shows count, not more.</summary>
        public static BoundLearn LearnTripBound(ref ClassTrack t, double distanceM, uint claimFrame, uint lastNotThereFrame, bool line = false)
        {
            if (!TryTrip(distanceM, claimFrame, lastNotThereFrame, out double hours))
                return BoundLearn.NoInformation;
            if (!(hours > ExpectedHours(distanceM, t, line)))
                return BoundLearn.AlreadyMet;
            AddLesson(ref t, distanceM, hours, line);
            return BoundLearn.Longer;
        }

        /// <summary>A guest still on the road counts from the moment his trip takes longer than expected, with the hours so far. The caller
        /// adds them up new at every pass (<paramref name="road"/>) and hands them to FitTrip. So the first slow guests of a day already stop
        /// the next ones, and each is still one lesson: the one of his ended trip takes this one's place.</summary>
        public static void CountOnRoad(ref TripSums road, in ClassTrack t, double distanceM, uint claimFrame, uint now, bool line = false)
        {
            if (TryTrip(distanceM, claimFrame, now, out double hours) && hours > ExpectedHours(distanceM, t, line))
                AddTrip(ref road, distanceM, hours);
        }

        /// <summary>The line through the trips: hours = fixed part + km of road / speed. The least squares of today's trips, those on the road
        /// (<paramref name="road"/>) and the older days' (which fade as today's come in), held by the start values (TripStartGuests,
        /// TripStartSpread). So a few guests move the fixed part first. The speed moves only when near and far guests really differ, and far
        /// guests are not judged by near ones. Without a trip: the start values. The class without a car gets a second line from the trips to a
        /// lodge with a line stop near it (<paramref name="roadLine"/>: those on the road), held by that lodge's start values.</summary>
        public static void FitTrip(ref ClassTrack t, TravelClass c, in TripSums road, in TripKnobs k, in TripSums roadLine = default)
        {
            LineThrough(Lessons(t.TripsToday, road, t.TripsBefore), 0.0, StartSpeedOf(c), c, k, out t.FixedHours, out t.RideKmPerHour);
            if (c != TravelClass.NoCarFar)
                return;
            TripSums m = Lessons(t.LineTripsToday, roadLine, t.LineTripsBefore);
            LineThrough(m, StartFixedLine, StartSpeedLine, c, k, out t.LineFixedHours, out t.LineKmPerHour);
            t.LineStartShare = TripStartGuests / (TripStartGuests + math.max(0.0, m.Guests));
        }

        /// <summary>The trips of today and those on the road, and the older days' faded by them.</summary>
        private static TripSums Lessons(in TripSums ended, in TripSums road, in TripSums before)
        {
            TripSums today = Sum(ended, road, 1.0);
            return Sum(today, before, TripRenewGuests / (TripRenewGuests + today.Guests));
        }

        /// <summary>FitTrip's least squares, held by <paramref name="startFixed"/> hours and <paramref name="startSpeed"/>.</summary>
        private static void LineThrough(in TripSums m, double startFixed, double startSpeed, TravelClass c, in TripKnobs k, out double fixedHours, out double speed)
        {
            fixedHours = startFixed;
            speed = startSpeed;
            if (!(m.Guests > 0.0))
                return;
            double start = 1.0 / startSpeed, least = 1.0 / MaxSpeedOf(c), most = 1.0 / FloorOf(c, k);   // hours per km of road
            double hours = m.Hours - startFixed * m.Guests, kmHours = m.KmHours - startFixed * m.Km;   // less the fixed part of the start
            double late = hours - start * m.Km, lateKm = kmHours - start * m.KmKm;   // against the start values
            double n = m.Guests + TripStartGuests, kk = m.KmKm + TripStartSpread, det = n * kk - m.Km * m.Km;   // det > 0 (Cauchy)
            double part = (late * kk - m.Km * lateKm) / det, perKm = start + (n * lateKm - m.Km * late) / det;
            if (perKm < least || perKm > most)
            {
                perKm = math.clamp(perKm, least, most);
                part = (hours - perKm * m.Km) / n;
            }
            part += startFixed;
            if (part < 0.0)
            {
                // Faster than any fixed part allows: the speed alone, held by the same few guests
                part = 0.0;
                perKm = m.KmKm > 0.0 ? math.clamp(start + (m.KmHours - start * m.KmKm) / (m.KmKm * (1.0 + TripStartGuests / m.Guests)), least, most) : start;
            }
            fixedHours = math.min(part, TripFixedMax);
            speed = 1.0 / perKm;
        }

        /// <summary>The end of a learning day (LearnDayKey): today's trips join the older days'. A day that refused guests of this class for time
        /// (<paramref name="refusedForTime"/>) and taught by few guests loses trust in the older days, most of all when nobody was on the road:
        /// the trip time goes back toward the start values and the nearest try again. What their trips show then counts at once. A day that
        /// refused nobody (closed, summer) keeps everything. The outcomes of the older days (Confidence) are scaled down to as many
        /// guests as ended today, at least 40, before today joins them, so a small day after a large one counts as much. Both together go on as 400 at most,
        /// and as 40 on a small hill. The trips to a lodge with a line stop near it end their day apart (<paramref name="refusedLine"/>: guests refused
        /// for time on their way there). Returns whether the day refused guests and nobody taught (for the log).</summary>
        public static bool EndTripDay(ref ClassTrack t, TravelClass c, bool refusedForTime, in TripKnobs k, bool refusedLine = false)
        {
            bool none = EndLessons(ref t.TripsToday, ref t.TripsBefore, refusedForTime);
            none |= EndLessons(ref t.LineTripsToday, ref t.LineTripsBefore, refusedLine);
            EndOutcomes(ref t.DaysArrived, ref t.DaysFailed, ref t.EndedToday, ref t.ArrivedToday);
            EndOutcomes(ref t.LineArrived, ref t.LineFailed, ref t.LineEndedToday, ref t.LineArrivedToday);
            FitTrip(ref t, c, default, k);
            return none;
        }

        private static bool EndLessons(ref TripSums today, ref TripSums before, bool refusedForTime)
        {
            double taught = today.Guests;
            TripSums all = Sum(today, before, TripRenewGuests / (TripRenewGuests + taught));
            bool few = refusedForTime && taught < TripFewGuests && all.Guests > 0.0;
            double keep = few ? TripFewKeep + (1.0 - TripFewKeep) * taught / TripFewGuests : 1.0;
            if (all.Guests * keep > TripOldGuests)
                keep = TripOldGuests / all.Guests;
            before = Sum(default, all, keep);
            today = default;
            return few && taught == 0.0;
        }

        private static void EndOutcomes(ref double arrived, ref double failed, ref int endedToday, ref int arrivedToday)
        {
            if (endedToday > 0)
            {
                double failedToday = endedToday - arrivedToday;
                double oldArrived = math.max(0.0, arrived - arrivedToday), oldFailed = math.max(0.0, failed - failedToday);
                double older = ScaleTo(oldArrived + oldFailed, math.clamp(endedToday, ConfidenceGuestsMin, ConfidenceGuestsMax));
                arrived = oldArrived * older + arrivedToday;
                failed = oldFailed * older + failedToday;
                double both = ScaleTo(arrived + failed, math.clamp(2.0 * endedToday, ConfidenceGuestsMin, ConfidenceGuestsMax));
                arrived *= both;
                failed *= both;
            }
            endedToday = arrivedToday = 0;
        }

        /// <summary>The factor that brings a count down to <paramref name="most"/>, 1 when it is not above.</summary>
        private static double ScaleTo(double count, double most) => count > most ? most / count : 1.0;

        /// <summary>A trip that can teach: a finite distance of 0 or more, and an end after its claim (frames compared as uint).</summary>
        private static bool TryTrip(double distanceM, uint claimFrame, uint endFrame, out double hours)
        {
            hours = 0.0;
            if (endFrame <= claimFrame || !(distanceM >= 0.0) || !math.isfinite(distanceM))
                return false;
            hours = (endFrame - claimFrame) / FramesPerHour;
            return true;
        }

        private static void AddLesson(ref ClassTrack t, double distanceM, double hours, bool line)
        {
            if (line)
                AddTrip(ref t.LineTripsToday, distanceM, hours);
            else
                AddTrip(ref t.TripsToday, distanceM, hours);
        }

        private static void AddTrip(ref TripSums s, double distanceM, double hours)
        {
            double km = distanceM / 1000.0 * DetourFactor;
            s.Guests += 1.0;
            s.Km += km;
            s.Hours += hours;
            s.KmKm += km * km;
            s.KmHours += km * hours;
        }

        private static TripSums Sum(in TripSums a, in TripSums b, double weightB) => new TripSums
        {
            Guests = a.Guests + weightB * b.Guests,
            Km = a.Km + weightB * b.Km,
            Hours = a.Hours + weightB * b.Hours,
            KmKm = a.KmKm + weightB * b.KmKm,
            KmHours = a.KmHours + weightB * b.KmHours,
        };

        /// <summary>LearnSpeed's guards and sample. Returns false for arrival ≤ claim
        /// (frames compared as uint, as before), a distance under 300 m or NaN, and under 0.05 game hours. sample = clamp(km × 1.3 / hours,
        /// FloorOf(c, k), MaxSpeedOf(c)).</summary>
        private static bool TrySpeedSample(TravelClass c, double distanceM, uint claimFrame, uint arrivalFrame, in TripKnobs k, out double sample)
        {
            sample = 0.0;
            if (arrivalFrame <= claimFrame || !(distanceM >= MinLearnDistanceM))
                return false;
            double hours = (arrivalFrame - claimFrame) / FramesPerHour;
            if (hours < MinLearnHours)
                return false;
            sample = math.clamp(distanceM / 1000.0 * DetourFactor / hours, FloorOf(c, k), MaxSpeedOf(c));
            return true;
        }

        /// <summary>Hub row: with fewer than 20 resolved car claims the row is off. Otherwise the row is on under 0.5 confidence, off from
        /// 0.6, and unchanged between (no threshold without hysteresis). Stores and returns CannotReachShown.</summary>
        public static bool UpdateCannotReach(ref ClassTrack car)
        {
            if (car.Resolved < CannotReachMinResolved)
            {
                car.CannotReachShown = false;
                return false;
            }
            double conf = RecentConfidence(TravelClass.Car, car);
            if (conf < CannotReachBelow)
                car.CannotReachShown = true;
            else if (conf >= CannotReachClearAt)
                car.CannotReachShown = false;
            return car.CannotReachShown;
        }


        /// <summary>Precipitation ≥ 0.1 (SnowSystem.cs:487) and the air at the area's top at or below freezing. The air temperature is
        /// ambient − (top − base) × lapse, the float expression of SnowLineSystem.GetLocalTemperature (SnowLineSystem.cs:102-107), bit for
        /// bit. NaN gives false.</summary>
        public static bool IsSnowHour(float precipitation, float ambientC, float topM, float baseHeightM, float lapsePerM, float freezingC)
            => precipitation >= SnowPrecipMin && ambientC - (topM - baseHeightM) * lapsePerM <= freezingC;

        /// <summary>The k-th hourly date back from <paramref name="alignedDate"/>, wrapped into [0, 1): the date
        /// RunSnowRules.DayMeanC passes to its delegate, bit for bit (step = 1 / (24 × days), days ≥ 1).</summary>
        public static float SnowHourSampleDate(float alignedDate, int k, int daysPerYear)
        {
            int days = daysPerYear < 1 ? 1 : daysPerYear;
            double step = 1.0 / (24.0 * days);
            double t = alignedDate - k * step;
            t -= math.floor(t);
            return (float)t;
        }

        /// <summary>One hour's fresh snow: its precipitation when it snows at the top (IsSnowHour), else 0. NaN gives 0.</summary>
        public static float FreshOfHour(float precipitation, bool snowHour)
            => snowHour && precipitation > 0f ? precipitation : 0f;

        /// <summary>Whole FreshStep steps in a 24-hour fresh-snow sum (rounded down, a 1e-6 guard against float sums just under a step).
        /// NaN or negative gives 0.</summary>
        public static int FreshSteps(double fresh)
        {
            if (!(fresh > 0.0))
                return 0;
            return (int)math.floor(fresh / FreshStep + 1e-6);
        }

        /// <summary>Powder = clamp01((fresh steps − 6) / 6) over the last 24 game hours: sixths only.</summary>
        public static double PowderOf(int freshSteps)
        {
            if (freshSteps <= PowderStartSteps)
                return 0.0;
            if (freshSteps >= PowderFullSteps)
                return 1.0;
            return (freshSteps - PowderStartSteps) / (double)(PowderFullSteps - PowderStartSteps);
        }

        /// <summary>The share of a lodge's car spaces a car guest can still use (1.0.5 parking gate): a lot counts as full before
        /// its last space (cars circle for the last ones). A design choice, unverified.</summary>
        public const double ParkingUsableShare = 0.9;

        /// <summary>Lodges whose census circles (SkiParkingRules.RadiusM each) can overlap share one parking pool: centers within twice the radius.</summary>
        public const float ParkingPoolM = 2f * SkiParkingRules.RadiusM;

        /// <summary>A pool's room for more car guests, every one of them driving: CarRoom(spaces, parked, inbound, 1).</summary>
        public static int CarRoom(int spaces, int parked, int inboundCars) => CarRoom(spaces, parked, inboundCars, 1.0);

        /// <summary>A pool's room for more Car-class GUESTS (1.0.5 parking gate). Only the guests who drive park: about half of the Car class
        /// takes transit (the game's pathfinder picks the mode). So, with s =
        /// DriveShareClamp(<paramref name="driveShare"/>):
        /// free spaces = floor(spaces x ParkingUsableShare) - parked now - s x our Car-class guests on the way; room = floor(free / s), never
        /// below 0. Guests already there are not counted: the census's parked count holds the cars of those who drove (and the town's), and
        /// those who came by transit hold no space. One car per driving guest (a claim is per citizen and takes its own car). Spaces and
        /// parked come from the lodge parking census (SkiLodgeParkingSystem). s = 1 is the every-guest-drives rule of the first 1.0.5 build.</summary>
        public static int CarRoom(int spaces, int parked, int inboundCarGuests, double driveShare)
        {
            if (spaces <= 0)
                return 0;
            double s = DriveShareClamp(driveShare);
            int usable = (int)math.floor(spaces * ParkingUsableShare);
            double free = usable - math.max(0, parked) - s * math.max(0, inboundCarGuests);
            if (!(free > 0.0))
                return 0;
            return (int)math.min(math.floor(free / s + 1e-9), 1000000.0);
        }

        /// <summary>The drive share's prior, its weight (pseudo-samples) and its clamp. Prior 0.5: soak runs saw 40-46 % of Car-class
        /// arrivals drive. Floor 0.3: a few transit samples never open the lot more than about threefold. Ceiling 1: every guest drives.</summary>
        public const double DriveSharePrior = 0.5, DriveSharePriorWeight = 4.0, DriveShareMin = 0.3, DriveShareMax = 1.0;

        public static double DriveShareClamp(double s) => !(s >= DriveShareMin) ? DriveShareMin : (s > DriveShareMax ? DriveShareMax : s);

        /// <summary>The area's learned share of Car-class arrivals that drove: clamp((D + 4 x 0.5) / (D + O + 4), 0.3, 1), D and O the faded
        /// counts (Confidence's form). A fresh track reads the prior 0.5.</summary>
        public static double DriveShare(in ClassTrack t)
        {
            double d = t.Drove > 0.0 ? t.Drove : 0.0;
            double o = t.CameOtherWay > 0.0 ? t.CameOtherWay : 0.0;
            return DriveShareClamp((d + DriveSharePriorWeight * DriveSharePrior) / (d + o + DriveSharePriorWeight));
        }

        /// <summary>One Car-class arrival's mode (MainMode of its legs). Car = drove; Transit, Taxi, Bike = came another way; Foot = no
        /// information (it also holds a ride that fell between two passes). Both counts fade by TrackKeep per sample. Returns whether it counted.</summary>
        public static bool RecordDrive(ref ClassTrack t, ArrivalMode mode)
        {
            if (mode == ArrivalMode.Foot)
                return false;
            bool drove = mode == ArrivalMode.Car;
            t.Drove = t.Drove * TrackKeep + (drove ? 1.0 : 0.0);
            t.CameOtherWay = t.CameOtherWay * TrackKeep + (drove ? 0.0 : 1.0);
            return true;
        }

        /// <summary>The area's room with the parking gate: min(<paramref name="capacity"/>, <paramref name="parkingPeople"/>) where parkingPeople = the
        /// guests on the hill or on the way now + the car room left in the area's pools (powder does not raise it: a full lot is full). A negative
        /// parkingPeople = no census (ungated). Parking becomes the limit only when it is strictly smaller.</summary>
        public static double CapacityWithParking(double capacity, int parkingPeople, ref SkiDayLimit limit)
        {
            if (parkingPeople < 0 || !(parkingPeople < capacity))
                return capacity;
            limit = SkiDayLimit.Parking;
            return parkingPeople;
        }

        // ------------------------------------------------------------ the lift term of the capacity

        /// <summary>The lift term (the capacity model): skiers a day = people per hour x lift hours x
        /// LiftOperatingShare / MeanLapsPerSkier. Laps by ability (beginner 5-10, intermediate 10-15, advanced 15-20, expert 10-20; mix
        /// 20 / 60 / 15 / 5 at the band middles) average 12.375 (estimate). Lift hours: LiftsOpenHour to CloseHour.</summary>
        public const double LiftOperatingShare = 0.85, MeanLapsPerSkier = 12.375;

        /// <summary>Uphill capacity of one lift (people per hour). A loop: seats x carriers passing per hour at the design pitch
        /// (3600 x speed / spacing; the overload below takes the live ride pitch). A shuttle (two cabins, one up while the other comes down): seats x 3600 / one trip, a trip = length /
        /// speed + speed / acceleration (ramp up and down) + the dwell. 0 for an unknown type or a bad number.</summary>
        public static double LiftPeoplePerHour(LiftTypeDef type, double lengthM) => LiftPeoplePerHour(type, lengthM, 0.0);

        /// <summary>LiftPeoplePerHour at the lift's live ride pitch <paramref name="ridePitchM"/> (LiftPitchRules.RidePitchM: loop /
        /// carriers riding, the number the hub shows). 0 or less = the design pitch. A Shuttle ignores it.</summary>
        public static double LiftPeoplePerHour(LiftTypeDef type, double lengthM, double ridePitchM)
        {
            if (type == null || type.SeatsPerCarrier <= 0 || !(type.SpeedMps > 0f))
                return 0.0;
            if (type.Mover == MoverKind.Shuttle)
            {
                double accel = type.AccelMps2 > 0f ? type.AccelMps2 : 1.0;
                double trip = math.max(0.0, lengthM) / type.SpeedMps + type.SpeedMps / accel + math.max(0f, type.DwellS);
                return trip > 0.0 ? type.SeatsPerCarrier * 3600.0 / trip : 0.0;
            }
            double spacing = ridePitchM > 0.0 && !double.IsInfinity(ridePitchM) ? ridePitchM
                           : type.DesignSpacingM > 0f ? type.DesignSpacingM : type.SpacingM;
            return spacing > 0.0 ? 3600.0 * type.SpeedMps / spacing * type.SeatsPerCarrier : 0.0;
        }

        /// <summary>Skiers a day one lift serves (see LiftOperatingShare).</summary>
        public static double LiftSkiersPerDay(double peoplePerHour) =>
            peoplePerHour > 0.0 ? peoplePerHour * LiftDayHours * LiftOperatingShare / MeanLapsPerSkier : 0.0;

        /// <summary>The lift day of the room on the hill, h: the balance the guest capacity is tuned on (8.5 h), kept apart from the
        /// clock's first chair (LiftsOpenHour) so the opening time never moves the capacity.</summary>
        public const double LiftDayHours = 8.5;

        /// <summary>The lift gate on the room on the hill (applied after the powder boost: a powder day adds no chairs, as with parking).
        /// <paramref name="liftPeople"/> &lt; 0 = ungated (no Complete lift known: a lift-less area is limited by its runs and lodges as in
        /// 1.0). The limit becomes Lifts only when the lift term is strictly smaller (a tie keeps the earlier limit).</summary>
        public static double CapacityWithLifts(double capacity, int liftPeople, ref SkiDayLimit limit)
        {
            if (liftPeople < 0 || !(liftPeople < capacity))
                return capacity;
            limit = SkiDayLimit.Lifts;
            return liftPeople;
        }

        /// <summary>Lodge leisure points (1.0.5): the smallest points 1..<paramref name="maxPoints"/> whose visit grade at a FULL
        /// lodge (venue = points x <paramref name="occupancyValueAtFull"/>, the config's occupancy value at occupancy 1.0) reaches
        /// <paramref name="topQuality"/> - 0.001, so a skier at the top quality has no shortfall up to a full lodge. None reaches it: maxPoints
        /// (capped = true). The prefab-script defaults (grade 10 x venue / 34, value 0.6 at 1.0) give 85 (CAPACITY-1.0.5.md section 10.1).</summary>
        public static int LodgePointsForFullGrade(Func<double, double> gradeOfVenue, double occupancyValueAtFull, int topQuality, int maxPoints,
                                                  out bool capped)
        {
            capped = false;
            double v = occupancyValueAtFull > 0.0 ? occupancyValueAtFull : 0.0;
            for (int p = 1; p <= maxPoints; p++)
                if (gradeOfVenue(p * v) >= topQuality - 0.001)
                    return p;
            capped = true;
            return maxPoints;
        }

        /// <summary>The lunch share in permille (0-1000): round(share x 1000), clamped. 0.28 gives 280.</summary>
        public static int LunchKeepPermille(double share) => (int)math.clamp(math.round(share * 1000.0), 0.0, 1000.0);

        /// <summary>Whether a claimed skier stays listed in the lodge's LocationVisitor buffer (the lunch crowd, 1.0.5): a stable hash of the
        /// citizen entity, kept when hash mod 1000 is below <paramref name="keepPermille"/>. The same citizen always gets the same answer, so the
        /// kept skiers never churn. Burst-safe.</summary>
        public static bool LunchKeep(int index, int version, int keepPermille)
        {
            uint h = math.hash(new int2(index, version));
            return (int)(h % 1000u) < keepPermille;
        }

        /// <summary>"Powder day": powder ≥ 0.5 (9 or more fresh steps = 4.5 precipitation-hours of snow in 24 h). The hub's POWDER_MARK_PCT = 50 on the
        /// rounded percent agrees at every reachable powder (HubRulesTests parity).</summary>
        public static bool PowderMark(double powder) => powder >= PowderMarkAt;


        /// <summary>Room on the hill: min(runs, lodges) × (1 + 0.25 × powder). runs = Result.RunsCapacity (NaN / ≤ 0 gives 0, capped at
        /// 1e6). lodges = 360 per lodge passing CheckLodge. The limit is Lodges when no lodge passes, else the smaller side (a tie names
        /// the runs). It equals Capacity(runs, skiDayLodges × 360, skiDayLodges, powder) bit for bit.</summary>
        public static double Capacity(double runsCapacity, int skiDayLodges, double powder, out SkiDayLimit limit)
        {
            return Capacity(runsCapacity, skiDayLodges > 0 ? skiDayLodges * LodgeSkiersPerDay : 0.0, skiDayLodges, powder, out limit);
        }

        /// <summary>The lodge side is <paramref name="lodgeCapacity"/> = Σ Capacity over the lodges passing CheckLodge (every tier, any
        /// number, and a mountain lodge holds skiers without being a claim target). NaN / ≤ 0 gives 0. The limit is Lodges when no TARGET
        /// lodge passes (<paramref name="targetLodges"/> ≤ 0: nowhere to send a guest), else the smaller side (a tie names the
        /// runs).</summary>
        public static double Capacity(double runsCapacity, double lodgeCapacity, int targetLodges, double powder, out SkiDayLimit limit)
        {
            double runs = runsCapacity > 0.0 ? math.min(runsCapacity, (double)MaxCapacityPeople) : 0.0;
            double lodges = lodgeCapacity > 0.0 ? lodgeCapacity : 0.0;
            limit = targetLodges <= 0 ? SkiDayLimit.Lodges : (runs <= lodges ? SkiDayLimit.Runs : SkiDayLimit.Lodges);
            return math.min(runs, lodges) * (1.0 + PowderCapacityBoost * Unit01(powder));
        }

        /// <summary>The room for guests on one full day with everything open: runs (every trail open), lodges (every installed one), lifts
        /// (every finished one but those the player closed for a whole lift day, 0 = every one of them), no powder. Parking is left out: it changes by the hour with the city's cars, and guests also walk or ride in.
        /// The season passes are limited by it (SkiPassRules.PassLimit). It is the least of the rooms the area has: without a trail (a
        /// sightseeing tram) the lifts and the lodges set it. <paramref name="limit"/> = the side that sets it (a tie names the earlier of
        /// trails, lodges, lifts). 0 without a lodge guests can reach, and by the lifts while every one is closed. <paramref name="liftPeople"/>
        /// below 0 = an area without lifts, not limited by them.</summary>
        public static int FullDayRoom(double runsCapacity, double lodgeCapacity, int targetLodges, int liftPeople, out SkiDayLimit limit)
        {
            limit = SkiDayLimit.Lodges;
            if (targetLodges <= 0 || !(lodgeCapacity > 0.0))
                return 0;
            double room = lodgeCapacity;
            if (runsCapacity > 0.0 && runsCapacity <= room)
            {
                room = runsCapacity;
                limit = SkiDayLimit.Runs;
            }
            if (liftPeople >= 0 && liftPeople < room)
            {
                room = liftPeople;
                limit = SkiDayLimit.Lifts;
            }
            return CapacityPeople(room);
        }

        /// <summary>Capacity in whole people, rounded half up and capped at 1e6. The result is 0 unless the capacity is &gt; 0 (NaN too). 0
        /// is a real capacity (Full).</summary>
        public static int CapacityPeople(double capacity)
        {
            if (!(capacity > 0.0))
                return 0;
            double c = capacity < MaxCapacityPeople ? capacity : MaxCapacityPeople;
            return (int)math.floor(c + 0.5);
        }

        /// <summary>claimedActive (this area's claims on the way and on site, this pass's included) &lt; capacity.</summary>
        public static bool HasRoom(int claimedActive, int capacityPeople) => claimedActive < capacityPeople;


        /// <summary>Equals SimulationUtils.GetUpdateFrameWithInterval(frame, interval, 16) (SimulationUtils.cs:153-156 (=)) for a valid
        /// interval. The result is 0 when interval ≤ 0 (no division by zero in Burst).</summary>
        public static uint SliceOf(uint frame, int interval) => interval <= 0 ? 0u : (frame / (uint)interval) & 15u;

        /// <summary>Does a system with this interval and offset run on GameSimulation update index <paramref name="frame"/>?
        /// (UpdateSystem.cs:241 (=). The index is SimulationSystem.frameIndex, SimulationSystem.cs:279-286.)</summary>
        public static bool RunsThisFrame(uint frame, int interval, int offset) => (frame & (uint)(interval - 1)) == (uint)offset;

        /// <summary>The exact-frame part of the skip rule. It holds when the chunk's UpdateFrame index is LeisureSystem's slice this frame
        /// (LeisureSystem.cs:959, :322; 1.6.2 :956, :316). It also holds when CitizenBehaviorSystem runs this frame and the index is its
        /// slice (CitizenBehaviorSystem.cs:1138, :603, 1.6.2 :1170, :1174). The job calls SkiDayTiming.SkipChunk, which adds the
        /// recent-CBS-run window.</summary>
        public static bool SkipSlice(uint updateFrameIndex, uint frame, int leisureInterval, int behaviorInterval, int behaviorOffset)
            => updateFrameIndex == SliceOf(frame, leisureInterval)
               || (RunsThisFrame(frame, behaviorInterval, behaviorOffset) && updateFrameIndex == SliceOf(frame, behaviorInterval));

        /// <summary>x &gt; 0 and a power of two (UpdateSystem requires one, UpdateSystem.cs:303-306).</summary>
        public static bool IsPowerOfTwo(int x) => x > 0 && (x & (x - 1)) == 0;

        /// <summary>ARM check on the intervals read at run time (LeisureSystem 64, LeisureSystem.cs:914-917, 1.6.2 :911-914;
        /// TripNeededSystem 16, TripNeededSystem.cs:1939-1942; CitizenBehaviorSystem 16 / offset 11, CitizenBehaviorSystem.cs:1016-1024,
        /// 1.6.2 :1048-1056). An interval not a power of two gives BadInterval. An offset outside [0, behaviorInterval) gives BadOffset.
        /// leisure &lt; 4 × trip gives LeisureTooFast. behaviorInterval ≤ 8 gives BehaviorTooFast (CBS could run twice in one render frame,
        /// which SkiDayTiming's recent-slice skip assumes it does not).</summary>
        public static ArmVerdict ArmCheck(int leisureInterval, int tripInterval, int behaviorInterval, int behaviorOffset)
        {
            if (!IsPowerOfTwo(leisureInterval) || !IsPowerOfTwo(tripInterval) || !IsPowerOfTwo(behaviorInterval))
                return ArmVerdict.BadInterval;
            if (behaviorOffset < 0 || behaviorOffset >= behaviorInterval)
                return ArmVerdict.BadOffset;
            if (leisureInterval < (long)MinLeisureToTripRatio * tripInterval)
                return ArmVerdict.LeisureTooFast;
            if (behaviorInterval <= MaxFramesPerRenderFrame)
                return ArmVerdict.BehaviorTooFast;
            return ArmVerdict.Ok;
        }

        /// <summary>Bits of the six game trip systems whose ComponentSystemBase.Enabled SkiDaySystem reads at each Game load and every
        /// armed pass. SkiTripSystems names them. A found system that is switched off reads "OFF". A missing one reads "missing".
        /// TripNeededToArm = LeisureSystem + CitizenBehaviorSystem. The claim uses LeisureSystem's decision and slice. Only
        /// CitizenBehaviorSystem.OnUpdate drains the car-reserve queue (CitizenBehaviorSystem.cs:1196-1210, drain :65; 1.6.2 :1235-1249,
        /// :66).</summary>
        public const int TripLeisure = 1, TripBehavior = 2, TripNeeded = 4, TripResidentAI = 8, TripResidentActions = 16,
                         TripResourceBuyer = 32, TripAll = 63, TripNeededToArm = 3;

        /// <summary>The game's own LeisureSystem and CitizenBehaviorSystem must be switched on. The claim uses LeisureSystem's decision and
        /// slice. Only CitizenBehaviorSystem.OnUpdate drains the car-reserve queue (CitizenBehaviorSystem.cs:1196-1210, 1.6.2 :1235-1249).
        /// The result is SystemOff when <paramref name="tripSystemsOn"/> lacks either bit. This test runs first (an off system's interval
        /// says nothing about what runs). Otherwise the 4-argument rule applies, unchanged. Bits beyond TripAll are ignored.</summary>
        public static ArmVerdict ArmCheck(int leisureInterval, int tripInterval, int behaviorInterval, int behaviorOffset, int tripSystemsOn)
        {
            if ((tripSystemsOn & TripNeededToArm) != TripNeededToArm)
                return ArmVerdict.SystemOff;
            return ArmCheck(leisureInterval, tripInterval, behaviorInterval, behaviorOffset);
        }


        /// <summary>year × days + clamp(floor(date × days), 0, days − 1), days = max(1, daysPerYear). A non-finite date reads day 0. The
        /// same float arithmetic as SkiMoneyRules.MonthKey, so at 12 days a year the two are equal (the tourist roll key). The one day key
        /// of the mod.</summary>
        public static int DayKey(int year, float normalizedDate, int daysPerYear)
        {
            int days = math.max(1, daysPerYear);
            int d = math.isfinite(normalizedDate) ? (int)math.floor(normalizedDate * days) : 0;
            return year * days + math.clamp(d, 0, days - 1);
        }

        /// <summary>The day the lessons belong to: from ClaimStartHour to ClaimStartHour. Guests of a night hill are out until 22:00 and watched for six
        /// more hours, so their last lesson comes at 04:00. A day that ended at midnight would count them as nobody.</summary>
        public static int LearnDayKey(int dayKey, double hour) => hour < ClaimStartHour ? dayKey - 1 : dayKey;

        /// <summary>A once-a-day measurement or WARN re-arms at the first tick at or after 12:00 of a day other than the one it was done on
        /// (SkiDaySystem.MaybeRearmCost). NaN time gives false. Also used by SkiResortAttractivenessSystem and
        /// SkiLiftTicketSystem.</summary>
        public static bool MiddayRearmDue(bool done, float timeOfDay, int day, int doneDay) => done && timeOfDay >= 0.5f && day != doneDay;

        /// <summary>The day a done measurement counts for. It is today when done at or after 12:00, else int.MinValue (none: it re-arms
        /// today at midday). NaN gives int.MinValue.</summary>
        public static int DoneDayOf(float timeOfDay, int day) => timeOfDay >= 0.5f ? day : int.MinValue;

        /// <summary>A midday-re-armed measurement that has not written its line when the game day changes
        /// is written partial: not logged, armed at a midday (not the load's measurement), and the day moved on.</summary>
        public static bool CostDayEnded(bool logged, bool armedAtMidday, int armDay, int dayNow) => !logged && armedAtMidday && dayNow != armDay;

        /// <summary>Before the first month: Key = NoMonth, every flag false.</summary>
        public static MonthFlags NewMonthFlags() => new MonthFlags { Key = NoMonth };

        /// <summary>SkiResortLedger.Advance (:94-133) rule for rule, on the flags only: Started (first key: ThisSinceLoad), None (same
        /// key), Rolled (key = Key + 1, Key ≠ int.MaxValue: LastKnown, LastSinceLoad = ThisSinceLoad, ThisSinceLoad false), Jumped (any
        /// other key: LastKnown and LastSinceLoad false, ThisSinceLoad true: counting restarts as after a load). The key comes from
        /// SkiMoneyRules.MonthKey. It equals Advance(ref f, key, closedShort: false).</summary>
        public static MonthStep Advance(ref MonthFlags f, int key) => Advance(ref f, key, false);

        /// <summary>As Advance(ref f, key), except that a Rolled step also marks the closed month partial when
        /// <paramref name="closedShort"/> (too few of its frames were simulated: a developer time jump that landed exactly one month later,
        /// SkiMoneyRules.IsShortMonth). LastSinceLoad = ThisSinceLoad || closedShort. It equals SkiResortLedger.Advance(key,
        /// closedMonthShort). A short flag never changes Started, None or Jumped.</summary>
        public static MonthStep Advance(ref MonthFlags f, int key, bool closedShort)
        {
            if (f.Key == NoMonth)
            {
                f.Key = key;
                f.ThisSinceLoad = true;
                return MonthStep.Started;
            }
            if (key == f.Key)
                return MonthStep.None;
            bool rolled = f.Key != int.MaxValue && key == f.Key + 1;
            if (rolled)
            {
                f.LastKnown = true;
                f.LastSinceLoad = f.ThisSinceLoad || closedShort;
                f.ThisSinceLoad = false;
            }
            else
            {
                f.LastKnown = false;
                f.LastSinceLoad = false;
                f.ThisSinceLoad = true;
            }
            f.Key = key;
            return rolled ? MonthStep.Rolled : MonthStep.Jumped;
        }


        /// <summary>Distance band (straight line, meters): &lt; 1 km gives 0, &lt; 3 gives 1, &lt; 5 gives 2, &lt; 7 gives 3, else 4. NaN
        /// or negative gives 0.</summary>
        public static int DistanceBand(double m)
        {
            if (!(m >= 0.0) || m < 1000.0)
                return 0;
            if (m < 3000.0)
                return 1;
            if (m < 5000.0)
                return 2;
            return m < 7000.0 ? 3 : 4;
        }
        public const int DistanceBands = 5;

        /// <summary>The main mode of the vehicles a guest was seen in. Literal values: the measure rows index by them.</summary>
        public enum ArrivalMode : byte { Foot = 0, Car = 1, Transit = 2, Taxi = 3, Bike = 4 }
        public const int ArrivalModes = 5;
        // Leg bits (SkiDayClaim.Legs) and transit kind bits (SkiDayClaim.Kinds).
        public const byte LegCar = 1, LegTransit = 2, LegTaxi = 4, LegBike = 8, LegOther = 16;
        public const byte KindBus = 1, KindTram = 2, KindTrain = 4, KindSubway = 8, KindBoat = 16, KindOther = 32;
        public const int KindBits = 6;
        // Game.Prefabs.TransportType literals (1.6.2 Game.Prefabs/TransportType.cs:5-19, (=) 1.6.0). They are an int here so this file
        // needs no Game type. Only a rebuild against a changed Game.dll moves them (SkiDayTests T rows).
        public const int TransportBus = 0, TransportTrain = 1, TransportTram = 3, TransportShip = 4, TransportSubway = 8, TransportFerry = 11;

        /// <summary>The leg of one vehicle, from the LEAD vehicle's components (the Controller's, for a train or tram car). A personal car
        /// with the Bicycle tag gives Bike (a bike is a PersonalCar vehicle). A personal car gives Car. A taxi gives Taxi. Public transport
        /// (not evacuating, not a prisoner transport: the caller tests) gives Transit. Anything else (police car, ambulance, hearse, a
        /// bicycle tag alone) gives Other. No vehicle carries both Taxi and PublicTransport, so their order does not matter.</summary>
        public static byte LegOf(bool personalCar, bool bicycle, bool taxi, bool publicTransport)
        {
            if (personalCar)
                return bicycle ? LegBike : LegCar;
            if (taxi)
                return LegTaxi;
            return publicTransport ? LegTransit : LegOther;
        }

        /// <summary>The kind bit of a public-transport vehicle's prefab TransportType (int, −1 unknown): Bus, Tram, Train and Subway as
        /// named. Ship or Ferry gives Boat. Anything else gives Other.</summary>
        public static byte KindBitOf(int transportType)
        {
            switch (transportType)
            {
                case TransportBus: return KindBus;
                case TransportTram: return KindTram;
                case TransportTrain: return KindTrain;
                case TransportSubway: return KindSubway;
                case TransportShip:
                case TransportFerry: return KindBoat;
                default: return KindOther;
            }
        }

        /// <summary>"Mode seen": Car if any car leg, else Transit, else Taxi, else Bike, else Foot (an Other leg alone counts as on foot).
        /// Every legs byte maps to exactly one mode.</summary>
        public static ArrivalMode MainMode(byte legs)
        {
            if ((legs & LegCar) != 0)
                return ArrivalMode.Car;
            if ((legs & LegTransit) != 0)
                return ArrivalMode.Transit;
            if ((legs & LegTaxi) != 0)
                return ArrivalMode.Taxi;
            return (legs & LegBike) != 0 ? ArrivalMode.Bike : ArrivalMode.Foot;
        }

        /// <summary>Why a decision did not fit (ClaimFits false) at an area.</summary>
        public enum Fit : byte { Fits = 0, NoTimeBeforeClosing = 1, NoTimeBeforeOwnDeadline = 2, Invalid = 3 }

        /// <summary>A negative, NaN or infinite travel time gives Invalid. If ClaimFits is true, the result is Fits. Otherwise the earlier
        /// of the two deadlines is named: vanilla's strictly earlier gives NoTimeBeforeOwnDeadline, else NoTimeBeforeClosing (frames
        /// compared as ClaimDeadline compares them). FitVerdict == Fits ⇔ ClaimFits (SkiDayTests T).</summary>
        public static Fit FitVerdict(uint now, uint vanillaDeadline, uint closingFrame, double travelHours)
            => FitVerdict(now, vanillaDeadline, closingFrame, travelHours, MinStayHours);

        /// <summary>FitVerdict with the stay reserve as an input (TripKnobs.StayHours). A stay that is not finite or below 0 reads
        /// MinStayHours, as ClaimFits does. FitVerdict(…, s) == Fits ⇔ ClaimFits(…, s).</summary>
        public static Fit FitVerdict(uint now, uint vanillaDeadline, uint closingFrame, double travelHours, double stayHours)
        {
            if (!(travelHours >= 0.0) || !math.isfinite(travelHours))
                return Fit.Invalid;
            if (ClaimFits(now, vanillaDeadline, closingFrame, travelHours, stayHours))
                return Fit.Fits;
            return vanillaDeadline < closingFrame ? Fit.NoTimeBeforeOwnDeadline : Fit.NoTimeBeforeClosing;
        }

        /// <summary>The date of an hour of the year, (float)(hourKey / (24 × max(1, days))). It is what RunSnowRules.HourAlignedDate
        /// returns for that hour key (RunSnowRules.cs:242-249), bit for bit.</summary>
        public static float HourDate(int hourKey, int daysPerYear)
        {
            int days = daysPerYear < 1 ? 1 : daysPerYear;
            return (float)(hourKey / (24.0 * days));
        }

        /// <summary>The calendar month 0..11 of an hour of the year: clamp(floor(hourKey × 12 / (24 × max(1, days))),
        /// 0, 11) (at 12 days a year: hourKey / 24). Integer arithmetic, exact.</summary>
        public static int MonthOfHour(int hourKey, int daysPerYear)
        {
            int days = daysPerYear < 1 ? 1 : daysPerYear;
            long m = (long)hourKey * 12L / (24L * days);
            return m <= 0L ? 0 : (m >= 11L ? 11 : (int)m);
        }
    }
}
