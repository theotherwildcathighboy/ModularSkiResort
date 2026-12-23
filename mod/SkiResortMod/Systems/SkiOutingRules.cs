// (travel-scope R-b, lever L4): sightseeing tourists ski. Most resort guests never ski: vanilla's LeisureSystem sends tourists on a
// sightseeing outing (a CoordinatedMeeting, LeisureSystem.cs:1093-1104, decompile 1.7.0f1). They walk to the meeting's target (our lodge),
// attend there and leave (MeetingSystem.cs:149-178). The ski custody took only claimed ski days (a Leisure aimed at the lodge), so the
// outings never skied. Now an outing tourist whose meeting is on its way (Waiting / Traveling) to one of our lodges is taken into custody
// at the lodge door in lift hours like a day skier (SkiRiderSystem.Day.cs Intercept, Party.cs ClassifyGroup), skis, and is released at its
// lodge by its stay or the area's closing. It then walks into the lodge, the meeting turns Attending there and finishes the vanilla way.
// Nothing is saved: at a load an outing rider is adopted again from its meeting (AdoptsAsOuting) with a fresh stay, never past the closing.
// Options > Ski days > "Sightseeing tourists ski" (default on; off = no outing is taken, the riders in custody ride on to their deadline).
// The rules here are pure (System + Unity.Mathematics, plus SkiDayRules' clock); SkiOutingDay is the managed per-day measure of the
// `Riders [outings]` line. Tests: tests/ResortBatch OutingTests (OT-1..OT-15, OT-SRC, OT-R75SRC, OT-R78SRC).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>Why an outing tourist at its lodge door was not taken into custody (the day measure's reasons). Append only.</summary>
    public enum OutingSkip : byte { None = 0, Off = 1, Group = 2, NoLift = 3, Late = 4, Other = 5, Price = 6, Again = 7, Count = 8 }   // Price: the ticket price turned the party away; Again: taken once today

    /// <summary>Where a released outing's citizen is (SkiOutingRules.PlaceOf). Append only. AtLodge: arrived at its lodge by vanilla's rule
    /// while its creature still stands outside (a hangaround spot, ResidentAISystem.ReachTarget).</summary>
    public enum OutingPlace : byte { OnWay = 0, InLodge = 1, MovedOn = 2, Gone = 3, Limbo = 4, AtLodge = 5 }

    /// <summary>Why a tourist whose outing heads to one of our lodges was not at its door at a scan (SkiOutingRules.DoorMissOf). Append
    /// only.</summary>
    public enum DoorMiss : byte
    {
        None = 0,         // at the door (or never scanned)
        NoWalker = 1,     // no walking creature: inside a building, no live resident creature, no lane, a preview
        InVehicle = 2,    // in a vehicle (a car, a bus, a taxi)
        Hidden = 3,       // its creature is hidden (Unspawned: walking where nothing is drawn)
        OtherTarget = 4,  // its creature walks to another target
        Ours = 5,         // its creature is in our custody already
        Far = 6,          // walking to the lodge, farther than InterceptRadiusM
        Count = 7,
    }

    public static class SkiOutingRules
    {
        /// <summary>Game.Citizens.MeetingStatus as numbers (tools/game-surface.lock: Waiting=0 Traveling=1 Attending=2 Done=3; OT-SRC pins
        /// the lock line), so this file stays free of Game.*.</summary>
        public const int StatusWaiting = 0, StatusTraveling = 1, StatusAttending = 2, StatusDone = 3;

        /// <summary>Game.Citizens.Purpose as numbers (tools/game-surface.lock: GoingHome=3 Traveling=30 Sightseeing=32 VisitAttractions=33;
        /// OT-R94SRC pins them) for a meeting phase's travel purpose (HaveCoordinatedMeetingData.m_TravelPurpose). The vanilla prefabs:
        /// Sightseeing is one phase Sightseeing, VisitAttractions one phase VisitAttractions, Traveling GoingHome / Traveling / GoingHome.
        /// Unknown: no prefab data read.</summary>
        public const int PurposeGoingHome = 3, PurposeTraveling = 30, PurposeSightseeing = 32, PurposeVisitAttractions = 33, PurposeUnknown = 255;

        /// <summary>A tourist party's lodging (the census words of SkiDaySystem): Hotel = TouristHousehold.m_Hotel names a lodging company
        /// with a property; Gone = m_Hotel names an entity with no property (a hotel company deleted by vanilla's CompanyMoveAwaySystem,
        /// which never clears its guests' m_Hotel: CompanyMoveAwaySystem.cs:185-217, 1.7.0f1, unlike RemovedSystem.cs:52-66); None =
        /// m_Hotel is null. Unknown: not a tourist party.</summary>
        public const byte LodgingUnknown = 0, LodgingHotel = 1, LodgingGone = 2, LodgingNone = 3;

        public static byte LodgingOf(bool tourist, bool hotelSet, bool hotelHasProperty) =>
            !tourist ? LodgingUnknown : !hotelSet ? LodgingNone : hotelHasProperty ? LodgingHotel : LodgingGone;

        /// <summary>Vanilla preset this outing's target from the party's own household Target, not from an attraction choice.
        /// AddMeetingSystem.cs:94-99 (1.7.0f1) gives a new meeting of a tourist party with no hotel (m_Hotel null) the household's Target
        /// (set once by TouristFindTargetSystem.cs:140: the hotel or attraction it first headed to, never cleared while it is a building:
        /// TouristHouseholdBehaviorSystem.cs:59-64). Read at the snapshot: no hotel, a household Target, and the meeting's target is that
        /// Target.</summary>
        public static bool PresetByVanilla(byte lodging, bool householdHasTarget, bool sameTarget) =>
            lodging == LodgingNone && householdHasTarget && sameTarget;

        /// <summary>The outing's target is vanilla's attraction choice (CitizenPathfindSetup.cs:890-915 ranks every building with an
        /// AttractivenessProvider): an attraction building the party was not preset to.</summary>
        public static bool ChoseAttraction(bool attractionTarget, bool preset) => attractionTarget && !preset;

        /// <summary>An outing skier's stay, game hours from its start, by level. The band over every
        /// level; the stay of a level is StayMinByTier..StayMaxByTier. One draw per citizen and game day (StayFrames), never past the
        /// area's closing (Deadline).</summary>
        public const double StayMinHours = 4.5, StayMaxHours = 8.0;

        /// <summary>The stay by level (green, blue, black, double black), game hours (est, design values: a beginner tires sooner and spends
        /// part of its day in a lesson; an expert skis from the first chair to the last). A visible lap costs 2-4 game hours, so 3-6 hours
        /// gave 1.4-3.7 laps; these give a day skier 3-4 laps on a typical area (tests/LiftBatch PaceSimTests).</summary>
        public static readonly double[] StayMinByTier = { 4.5, 5.5, 6.0, 6.5 }, StayMaxByTier = { 6.5, 7.5, 8.0, 8.0 };

        /// <summary>A released outing still on its way to its lodge this long after the release, plus its walk (OverdueFrames), with no member
        /// of its party in custody, is overdue: the watch counts it and logs it.</summary>
        public const double OverdueHours = 2.0;

        /// <summary>The walk path over the straight line from the release spot to the lodge (a design value for a walk network, not tuned
        /// to a city). An outing released at a run's end or a far base walks at vanilla's pace (SkiLiftDayRules.WalkMps,
        /// about 300 m per game hour): 1.2 km of straight line is about 6 game hours with this factor, far past the old 2 hours.</summary>
        public const float WalkDetour = 1.5f;

        /// <summary>Vanilla's walking pace (m per 60 simulation frames), the same value as SkiLiftDayRules.WalkMps (OT-14 pins the two
        /// equal: this file stays free of the custody rules so ResortBatch compiles it alone).</summary>
        public const float WalkMps = 1.67f, FramesPerSecond = 60f;

        /// <summary>The hour bands of the day measure: 05-08, 08-11, 11-14, 14-17, 17-22 (the intercept runs from 05:00 to 22:00).</summary>
        public const int Bands = 5;

        /// <summary>A meeting heads to its target: on the way (Waiting with the target preset, AddMeetingSystem.cs:94-99, or Traveling) and
        /// the target is one of our lodges. Attending (all inside) and Done are no outing on the way.</summary>
        public static bool HeadsTo(int status, bool targetIsLodge) =>
            targetIsLodge && (status == StatusWaiting || status == StatusTraveling);

        /// <summary>At a load (SkiRiderSystem.AdoptDay, NoteAdoptedSkier): a rider in custody is an outing skier again when it is no claimed
        /// ski day (its Leisure does not aim at its lodge: that path wins) and its meeting still heads to the lodge its creature targets.
        /// Independent of the option: a rider already in custody always goes home to its lodge.</summary>
        public static bool AdoptsAsOuting(bool leisureAtLodge, bool hasMeeting, int status, bool targetIsLodge) =>
            !leisureAtLodge && hasMeeting && HeadsTo(status, targetIsLodge);

        /// <summary>AdoptsAsOuting with <paramref name="touristInLodge"/>: a tourist counted in the lodge its creature targets
        /// (CurrentBuilding). A guest taken on its arrival keeps that component, so its meeting attends and is done while it skis
        /// (MeetingSystem.cs:139-178, 1.7.0f1). It is an outing skier all the same: without this it came back from a save with no
        /// deadline and rode until its lift closed.</summary>
        public static bool AdoptsAsOuting(bool leisureAtLodge, bool hasMeeting, int status, bool targetIsLodge, bool touristInLodge) =>
            !leisureAtLodge && (touristInLodge || AdoptsAsOuting(false, hasMeeting, status, targetIsLodge));

        /// <summary>The stay of a blue skier (the bulk of the crowd): StayFrames by level with level 1.</summary>
        public static uint StayFrames(uint citizenHash, uint dayStamp) => StayFrames(citizenHash, dayStamp, 1);

        /// <summary>The stay in simulation frames for a skier of level <paramref name="tier"/> (0 green .. 3 double black, clamped):
        /// StayMinByTier + (StayMaxByTier - StayMinByTier) x u, u from the citizen's hash and the day stamp (a tourist stays a different time
        /// each day; a reload the same day draws the same stay).</summary>
        public static uint StayFrames(uint citizenHash, uint dayStamp, byte tier)
        {
            int t = math.min((int)tier, StayMinByTier.Length - 1);
            uint h = math.hash(new uint2(citizenHash, dayStamp ^ 0x6f75u));
            double u = h / 4294967296.0;
            double hours = StayMinByTier[t] + (StayMaxByTier[t] - StayMinByTier[t]) * u;
            return (uint)math.floor(hours * SkiDayRules.FramesPerHour);
        }

        /// <summary>Outing skiers taken in before the first chair start spread over this many hours from the intake hour (08:30 to 10:30),
        /// one draw per citizen and day (StartAt). Most sightseeing tourists reach their lodge before the first chair: with all of them in
        /// line at the intake and a stay of 3-6 hours from it, the mountain fills at the first chair and empties from noon (a check session:
        /// 169 of 377 outing intakes from 07:00 to 08:00, 3 after 13:00). 2 hours: the OutingStartTests model of that session keeps 10:00 at
        /// about 80 % of the old count and raises 11:00 to 16:00; 3 hours empties 10:00 further for little gain after 13:00.</summary>
        public const double StartSpreadHours = 2.0;

        /// <summary>The frame an outing skier taken in at <paramref name="now"/> (game hour <paramref name="hourNow"/>) stands in its line:
        /// <paramref name="ready"/> (its walk's end, SkiLiftDayRules.IntakeReadyAt) from the first chair on (<paramref name="openHour"/>);
        /// taken in before it, a start spread over StartSpreadHours from <paramref name="intakeHour"/> (one draw per citizen and day),
        /// never before <paramref name="ready"/>. It waits inside the lodge until then (hidden), and its stay counts from that start
        /// (Deadline with the start as its first argument). NaN hours read "after the opening".</summary>
        public static uint StartAt(uint now, uint ready, double hourNow, double openHour, double intakeHour, uint citizenHash, uint dayStamp)
        {
            if (!(hourNow >= 0.0) || !(hourNow < openHour))
                return ready;
            uint h = math.hash(new uint2(citizenHash, dayStamp ^ 0x7374u));
            double u = h / 4294967296.0;
            double startHour = intakeHour + StartSpreadHours * u;
            uint start = now + (uint)math.max(0.0, math.ceil((startHour - hourNow) * SkiDayRules.FramesPerHour));
            return (int)(ready - start) >= 0 ? ready : start;
        }

        /// <summary>A party's deadline moved later by its staggered start (<paramref name="shift"/> frames), never past the closing.</summary>
        public static uint ShiftDeadline(uint deadline, uint shift, uint closingFrame)
        {
            uint moved = deadline + shift;
            return (int)(moved - closingFrame) >= 0 ? closingFrame : moved;
        }

        /// <summary>An outing skier's deadline: now + its stay, never past today's closing (<paramref name="closingFrame"/>, the area's: sunset,
        /// 22:00 with an open night run). Outside the lift day (<paramref name="inHours"/> false) it is now: the intercept refuses it
        /// (SkiLiftDayRules.Intercept wants MinDayLeftFrames) and an adopted rider leaves at the next line pass. Wrap-safe.</summary>
        public static uint Deadline(uint now, uint stayFrames, bool inHours, uint closingFrame)
        {
            if (!inHours)
                return now;
            uint stay = now + stayFrames;
            return (int)(stay - closingFrame) >= 0 ? closingFrame : stay;
        }

        /// <summary>The release ends the citizen's Leisure (ReleaseWrites' visit end) only for a claimed ski day past its deadline. An
        /// outing's release never does: the outing ends the vanilla way, when the tourist walks into its lodge and the meeting attends.</summary>
        public static bool EndsLeisure(bool endVisit, bool outing) => endVisit && !outing;

        /// <summary>Only claimed day skiers take the lunch break: an outing skier is a shorter visit and its stop at the lodge is the
        /// meeting itself.</summary>
        public static bool MayLunch(bool day, bool outing) => day && !outing;

        /// <summary>The ticket price turns the party away, decided at the lodge door before it is taken to ski: the gate's own
        /// rule (SkiDayRules.PartyWalksAway for a game-sent party, outing = true) with the gate's inputs (SkiLiftTicketSystem.OutingWalksAway).
        /// A gate that charges nothing (tickets off, no efficiency, run state unknown, nothing open) turns nobody away: TicketJob books
        /// such an arrival Free before it reaches the price. The same household, area and day give the same answer as the gate later.</summary>
        public static bool TurnedAwayByPrice(bool gateOpen, bool onDestPass, int ticketPrice, int tolerance, double worth, int householdIndex,
                                             int householdVersion, int dayKey) =>
            gateOpen && SkiDayRules.PartyWalksAway(true, onDestPass, ticketPrice, tolerance, worth, householdIndex, householdVersion, dayKey);

        /// <summary>The outing intercept's first reasons, before any lift is looked at: the option off, then the price.</summary>
        public static OutingSkip FirstSkip(bool optionOn, bool priceTurned) =>
            !optionOn ? OutingSkip.Off : priceTurned ? OutingSkip.Price : OutingSkip.None;

        /// <summary>(the re-take loop: a tourist released at its lodge was taken again at the same door, about 1.8
        /// releases per taken tourist): the lodge door's first reasons. A citizen taken once today, or adopted from a save today (an outing
        /// rider in custody at the load), is never taken again that day (Again); otherwise FirstSkip. The day roll clears the
        /// set.</summary>
        public static OutingSkip DoorSkip(bool optionOn, bool takenToday, bool priceTurned) =>
            !optionOn ? OutingSkip.Off : takenToday ? OutingSkip.Again : FirstSkip(true, priceTurned);

        /// <summary>The guest counter's
        /// meeting scan does with a tourist party's meeting at one of our lodges. PartyNone: nothing. PartyCount: one arrival, for the
        /// members not counted there today (the ticket and the guest count: SkiMoneyRules.OutingPeople). PartyMarkOnly: the members join
        /// the day set with no arrival.
        ///   Attending (everyone inside the lodge): Count.
        ///   Traveling with a member in our custody at the meeting's target lodge: Count. The party arrived at the lodge door and rides our
        ///   lifts; the vanilla Attending can come hours later or never (the release, the walk in, a member still skiing), so the intake
        ///   is the arrival. DESIGN CHOICE, made overnight, owner to review: the intake counts the whole party, like a family arriving at
        ///   the lodge; the members not taken (a member who walks on) are in it too, as they are when the party attends.
        ///   A member adopted from a save today (in custody at the load): MarkOnly. The party was counted at its intake before the save,
        ///   and the day sets are memory only, so a count now would charge a second ticket.
        /// Waiting, Done or no custody member: None (Traveling only feeds the "parties that picked" dev counter).</summary>
        public const int PartyNone = 0, PartyCount = 1, PartyMarkOnly = 2;

        public static int PartyArrival(int status, bool memberInCustodyAtTarget, bool memberAdoptedAtLoad)
        {
            if (status != StatusAttending && status != StatusTraveling)
                return PartyNone;
            if (memberAdoptedAtLoad)
                return PartyMarkOnly;
            return status == StatusAttending || memberInCustodyAtTarget ? PartyCount : PartyNone;
        }

        /// <summary>The solo intercept's reason (None = taken): the option, a lift in reach, enough day left (SkiLiftDayRules.Intercept),
        /// a boarding in time (MayBoard), and the seat.</summary>
        public static OutingSkip SoloSkip(bool optionOn, bool liftInReach, bool interceptOk, bool mayBoard, bool seated)
        {
            if (!optionOn)
                return OutingSkip.Off;
            if (!liftInReach)
                return OutingSkip.NoLift;
            if (!interceptOk || !mayBoard)
                return OutingSkip.Late;
            return seated ? OutingSkip.None : OutingSkip.Other;
        }

        /// <summary>The release watch: a released outing has finished its walk in (or ended) when its meeting is gone, the citizen left it,
        /// the meeting moved to another phase or target, or it attends (everyone inside) or is done.</summary>
        public static bool Finished(bool meetingLive, bool stillAttendee, int status, int phase, int phaseAtRelease, bool sameTarget) =>
            !meetingLive || !stillAttendee || phase != phaseAtRelease || !sameTarget || status == StatusAttending || status == StatusDone;

        /// <summary>Where a released outing's citizen is, for the watch (SkiRiderSystem.OutingWatchPass). The meeting turns Attending only
        /// when EVERY attendee is inside (MeetingSystem.cs:136-160), so a released tourist that walked in still shows a Traveling meeting
        /// while a family member skis or never comes; and a tourist inside can start its next vanilla trip (a car or a taxi to its hotel)
        /// before the meeting moves: the WARN lines "creature targets X, in a vehicle". Gone: the citizen no longer exists (a tourist
        /// household that left the city; the "no creature" lines, still listed in the meeting).</summary>
        public static OutingPlace PlaceOf(bool citizenLive, bool inBuilding, bool buildingIsLodge, bool hasCreature, bool creatureTargetsLodge) =>
            PlaceOf(citizenLive, inBuilding, buildingIsLodge, hasCreature, creatureTargetsLodge, false);

        /// <summary>PlaceOf with <paramref name="arrivedAtLodge"/>: the creature carries ResidentFlags.Arrived and the citizen's
        /// CurrentBuilding is the lodge. Vanilla's ReachTarget (ResidentAISystem.cs:2427-2433, 1.7.0f1) sets both at the first arrival
        /// (TripResetSystem.cs:179-184 adds CurrentBuilding), and on a hangaround lane (a lodge's hangaround spawn) it keeps the creature
        /// standing outside (:2372-2418): it leaves only on a 1-in-2500 roll per update. A watch would read such a creature as on its way
        /// (it still targets the lodge); for MeetingSystem (:139-160) the citizen is at the lodge. AtLodge: finished.</summary>
        public static OutingPlace PlaceOf(bool citizenLive, bool inBuilding, bool buildingIsLodge, bool hasCreature, bool creatureTargetsLodge,
                                          bool arrivedAtLodge)
        {
            if (!citizenLive)
                return OutingPlace.Gone;
            if (hasCreature && arrivedAtLodge)
                return OutingPlace.AtLodge;
            if (inBuilding)
                return buildingIsLodge ? OutingPlace.InLodge : OutingPlace.MovedOn;
            if (hasCreature)
                return creatureTargetsLodge ? OutingPlace.OnWay : OutingPlace.MovedOn;
            return OutingPlace.Limbo;
        }

        /// <summary>The lodge part of a released outing is over for its citizen (inside its lodge, on a new trip, gone): the watch counts
        /// it finished, never overdue. On its way to the lodge or nowhere (Limbo): watched on, overdue after OverdueFrames. arrived at the
        /// lodge and standing outside (AtLodge) ends it too.</summary>
        public static bool PlaceEnds(OutingPlace place) =>
            place == OutingPlace.InLodge || place == OutingPlace.MovedOn || place == OutingPlace.Gone || place == OutingPlace.AtLodge;

        /// <summary>The watch's overdue test (wrap-safe): OverdueHours since the release.</summary>
        public static bool Overdue(uint now, uint releasedAt) => Overdue(now, releasedAt, 0f);

        /// <summary>The watch's overdue test (wrap-safe): OverdueFrames(<paramref name="releaseDistM"/>) since the release.</summary>
        public static bool Overdue(uint now, uint releasedAt, float releaseDistM) =>
            (long)(int)(now - releasedAt) >= OverdueFrames(releaseDistM);

        /// <summary>OverdueHours plus the plausible walk from the release spot: WalkDetour x the straight distance (xz, m) to the lodge at
        /// vanilla's walking pace (WalkMps, as SkiLiftDayRules.WalkFrames). A negative or unknown distance counts as 0 (the old
        /// rule).</summary>
        public static long OverdueFrames(float releaseDistM)
        {
            float d = float.IsNaN(releaseDistM) || float.IsInfinity(releaseDistM) || releaseDistM < 0f ? 0f : releaseDistM;
            return (long)math.floor(OverdueHours * SkiDayRules.FramesPerHour) + (long)math.ceil(d * WalkDetour / WalkMps * FramesPerSecond);
        }

        /// <summary>OverdueFrames in game hours (the WARN and the day line).</summary>
        public static double OverdueHoursFor(float releaseDistM) => OverdueFrames(releaseDistM) / SkiDayRules.FramesPerHour;

        /// <summary>The door test's outcome for a tourist heading to <paramref name=lodge/>'s door, in the test's order (the first failing
        /// condition names it); None at the door (within <paramref name="radiusM"/>, the intercept radius).</summary>
        public static DoorMiss DoorMissOf(bool walker, bool inVehicle, bool hidden, bool targetHere, bool ours, float distM, float radiusM)
        {
            if (!walker)
                return DoorMiss.NoWalker;
            if (inVehicle)
                return DoorMiss.InVehicle;
            if (hidden)
                return DoorMiss.Hidden;
            if (!targetHere)
                return DoorMiss.OtherTarget;
            if (ours)
                return DoorMiss.Ours;
            return distM <= radiusM ? DoorMiss.None : DoorMiss.Far;
        }

        /// <summary>The band of an hour of the day (0..Bands-1), -1 outside 05:00-22:00 or for a bad clock.</summary>
        public static int HourBand(double hour)
        {
            if (!(hour >= 5.0) || !(hour < 22.0))
                return -1;
            if (hour < 8.0) return 0;
            if (hour < 11.0) return 1;
            if (hour < 14.0) return 2;
            if (hour < 17.0) return 3;
            return 4;
        }

        /// <summary>The band's clock label ("05-08").</summary>
        public static string BandName(int band)
        {
            switch (band)
            {
                case 0: return "05-08";
                case 1: return "08-11";
                case 2: return "11-14";
                case 3: return "14-17";
                case 4: return "17-21";
                default: return "--";
            }
        }
    }

    /// <summary>One game day of the outing measure for the `Riders [outings]` line (SkiRiderSystem.Outings.cs). Seen and taken count
    /// distinct citizens (the system keeps the sets); released counts every custody exit of an outing skier. Memory only: a load starts a
    /// partial day. Managed (not Burst).</summary>
    public sealed class SkiOutingDay
    {
        public uint Day = uint.MaxValue;
        public bool Partial;   // started after a load or mid-day: not a whole day
        public readonly int[] Seen = new int[SkiOutingRules.Bands];
        public readonly int[] Heading = new int[SkiOutingRules.Bands];          // distinct tourists whose outing headed to one of our lodges
        public readonly int[] NeverAtDoor = new int[(int)DoorMiss.Count];       // of Heading, never at a door that day, by the last miss
        // every tourist on an outing on its way to any target, and to a building with an attraction value (vanilla's attraction choice,
        // CitizenPathfindSetup.cs:912, 1.7.0f1). Our lodges' part of the second tells a vanilla volume change from a target choice change.
        public readonly int[] HeadingAny = new int[SkiOutingRules.Bands];
        public readonly int[] HeadingAttraction = new int[SkiOutingRules.Bands];
        // (the metric fix): of the tourists on their way anywhere, the ones whose target vanilla preset from their party's own household
        // Target (SkiOutingRules.PresetByVanilla: no attraction choice was made); of the ones to an attraction building, the ones that
        // chose it (not preset), and of those, the ones heading to our lodges. "Our lodges' part of the chosen ones" is the
        // attraction-choice share.
        public readonly int[] HeadingPreset = new int[SkiOutingRules.Bands];
        public readonly int[] HeadingChosen = new int[SkiOutingRules.Bands];
        public readonly int[] HeadingOursChosen = new int[SkiOutingRules.Bands];
        public readonly int[] Taken = new int[SkiOutingRules.Bands];
        public readonly int[] Released = new int[SkiOutingRules.Bands];
        public readonly int[] Skips = new int[(int)OutingSkip.Count];   // distinct citizens never taken that day, by their last reason
        public int TakenParties, ReleasedAtLodge, ReleasedElsewhere, Finished, Overdue, Adopted;
        public int Again;                                       // taken citizens back at a lodge door, not taken again (distinct)
        public int FinishedInLodge, FinishedMovedOn, FinishedGone;   // of Finished, by the citizen's place (SkiOutingRules.PlaceOf)
        public int FinishedAtLodge;                                  // of Finished, arrived and standing outside its lodge (AtLodge)

        /// <summary>Starts day <paramref name="day"/> (all counts 0).</summary>
        public void Reset(uint day, bool partial)
        {
            Day = day;
            Partial = partial;
            Array.Clear(Seen, 0, Seen.Length);
            Array.Clear(Heading, 0, Heading.Length);
            Array.Clear(NeverAtDoor, 0, NeverAtDoor.Length);
            Array.Clear(HeadingAny, 0, HeadingAny.Length);
            Array.Clear(HeadingAttraction, 0, HeadingAttraction.Length);
            Array.Clear(HeadingPreset, 0, HeadingPreset.Length);
            Array.Clear(HeadingChosen, 0, HeadingChosen.Length);
            Array.Clear(HeadingOursChosen, 0, HeadingOursChosen.Length);
            Array.Clear(Taken, 0, Taken.Length);
            Array.Clear(Released, 0, Released.Length);
            Array.Clear(Skips, 0, Skips.Length);
            TakenParties = ReleasedAtLodge = ReleasedElsewhere = Finished = Overdue = Adopted = 0;
            Again = FinishedInLodge = FinishedMovedOn = FinishedGone = FinishedAtLodge = 0;
        }

        public static int Sum(int[] a)
        {
            int n = 0;
            for (int i = 0; i < a.Length; i++)
                n += a[i];
            return n;
        }

        /// <summary>A band breakdown: "05-08 a, 08-11 b, 11-14 c, 14-17 d, 17-21 e".</summary>
        public static string BandText(int[] a)
        {
            var sb = new StringBuilder();
            for (int b = 0; b < SkiOutingRules.Bands; b++)
            {
                if (b > 0)
                    sb.Append(", ");
                sb.Append(SkiOutingRules.BandName(b)).Append(' ').Append(a[b].ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        /// <summary>Our part of a whole in whole percent, rounded; -1 for an empty whole.</summary>
        public static int SharePct(int part, int whole) => whole <= 0 ? -1 : (int)Math.Round(100.0 * part / whole, MidpointRounding.AwayFromZero);

        /// <summary>"P %" or "-" for an empty whole.</summary>
        public static string ShareText(int part, int whole)
        {
            int pct = SharePct(part, whole);
            return pct < 0 ? "-" : pct.ToString(CultureInfo.InvariantCulture) + " %";
        }

        /// <summary>The day line's body after the `Riders [outings] DAY` prefix. <paramref name="inCustody"/>: outing skiers in custody now
        /// (at a midnight roll: 0 expected, the closing sends everyone home); <paramref name="watched"/>: released outings not yet seen
        /// finished.</summary>
        public string Line(bool on, int inCustody, int watched)
        {
            int seen = Sum(Seen), taken = Sum(Taken), released = Sum(Released), notTaken = Sum(Skips);
            var ic = CultureInfo.InvariantCulture;
            return string.Format(ic,
                "{0}sightseeing tourists ski {1}: tourists on an outing heading to our lodges in lift hours {29} ({30}), never at a lodge door {31} " +
                "(inside a building or not walking {32}, in a vehicle {33}, hidden {34}, walking to another target {35}, in custody {36}, farther than the door {37}, other {38}); " +
                "tourists on an outing on their way to any target in lift hours {39} ({40}), to a building with an attraction value {41} ({42}), our lodges' part of those {43}; " +
                "of the ones on their way, sent by vanilla to their party's own target (a party with no hotel) {44} ({45}), on their way to a building " +
                "with an attraction value they chose {46} ({47}), our lodges' part of the chosen ones {48}; " +
                "tourists on an outing at a lodge door in lift hours {2} ({3}), taken into custody {4} ({5} families; {6}), not taken {7} (option off {8}, ticket price {23}, group could not ride {9}, no open lift in reach {10}, " +
                "too late in the day {11}, other {12}); released {13} ({14}: {15} at their lodge, {16} elsewhere), back at a lodge door and not taken again {24}; " +
                "after a release {17} outings finished ({25} inside their lodge, {28} arrived at their lodge and waiting outside it, {26} on a new trip, {27} gone from the city), {18} overdue " +
                "(on the way {19} game hours plus the walk from the release spot after the release), {20} still watched; {21} adopted at a load; {22} outing skiers in custody now",
                Partial ? "(partial day) " : "", on ? "on" : "off", seen, BandText(Seen), taken, TakenParties, BandText(Taken), notTaken,
                Skips[(int)OutingSkip.Off], Skips[(int)OutingSkip.Group], Skips[(int)OutingSkip.NoLift], Skips[(int)OutingSkip.Late],
                Skips[(int)OutingSkip.Other], released, BandText(Released), ReleasedAtLodge, ReleasedElsewhere, Finished, Overdue,
                SkiOutingRules.OverdueHours.ToString("0.#", ic), watched, Adopted, inCustody, Skips[(int)OutingSkip.Price], Again, FinishedInLodge,
                FinishedMovedOn, FinishedGone, FinishedAtLodge, Sum(Heading), BandText(Heading), Sum(NeverAtDoor),
                NeverAtDoor[(int)DoorMiss.NoWalker], NeverAtDoor[(int)DoorMiss.InVehicle], NeverAtDoor[(int)DoorMiss.Hidden],
                NeverAtDoor[(int)DoorMiss.OtherTarget], NeverAtDoor[(int)DoorMiss.Ours], NeverAtDoor[(int)DoorMiss.Far], NeverAtDoor[(int)DoorMiss.None],
                Sum(HeadingAny), BandText(HeadingAny), Sum(HeadingAttraction), BandText(HeadingAttraction), ShareText(Sum(Heading), Sum(HeadingAttraction)),
                Sum(HeadingPreset), BandText(HeadingPreset), Sum(HeadingChosen), BandText(HeadingChosen),
                ShareText(Sum(HeadingOursChosen), Sum(HeadingChosen)));
        }
    }

    /// <summary>One hour band of the outing tourists' targets for the `Riders [outings] targets HH` line. Vanilla ranks every building
    /// with an AttractivenessProvider by the path cost plus -100 x value x random (CitizenPathfindSetup.cs:912, SetupAttractionJob over the
    /// query of line 1466, 1.7.0f1), so the line names the two inputs this mod can see: our lodges' values as read back after our write
    /// (SkiResortAttractivenessSystem.WriteProviders), and the band's top targets with their value, their tourists and the tourists' mean
    /// straight distance to them. Keys are an entity's (index, version) packed into a long (KeyOf), so this file stays free of
    /// Unity.Entities. Memory only, managed (not Burst).</summary>
    public sealed class SkiOutingTargets
    {
        /// <summary>The targets the line names (by tourists, most first).</summary>
        public const int Top = 8;

        /// <summary>One target of the band.</summary>
        public sealed class Target
        {
            public long Key;
            public int Value = -1;        // its AttractivenessProvider value at its last counted tourist (-1: none)
            public int Tourists;          // distinct tourists of the band heading there
            public double DistSum;        // their straight distances (m), only the ones with a known place
            public int DistN;
            public bool Ours;             // one of our lodges (SkiRiderSystem.IsOutingLodge)
            // of its tourists, the ones vanilla preset there (SkiOutingRules.PresetByVanilla); their parties' lodging
            // (SkiOutingRules.Lodging*); their meeting phase's purpose; whether the target is a hotel (a lodging company rents it) at its
            // last counted tourist
            public int Preset, WithHotel, HotelGone, NoHotel, Sightseeing, Attractions, OtherPurpose;
            public bool Hotel;
        }

        /// <summary>One of our written lodges, read back over the band.</summary>
        public sealed class LodgeRead
        {
            public long Key;
            public bool Merged;           // a merged building: Written is the share P, the read is round(sqrt(V^2 + P^2))
            public int Written;           // what our write puts there at the last read
            public int Last = -1, Min = int.MaxValue, Max = int.MinValue;
            public int Reads;             // reads with a value
            public int Missing;           // reads without a provider
            public int RoadEdge = -1;     // at the last read, 1 = Building.m_RoadEdge set, 0 = none, -1 = not read (not a building)
        }

        private readonly Dictionary<long, Target> m_Targets = new Dictionary<long, Target>();
        private readonly List<LodgeRead> m_Lodges = new List<LodgeRead>(8);
        private readonly List<Target> m_Sorted = new List<Target>(64);

        public int Band { get; private set; } = -1;
        public bool Partial;              // the band started before this load (its first part is not counted)
        public int Tourists;              // distinct tourists counted in the band
        public int Placed;                // of them, with a known place
        public double NearSum;            // their straight distance to our nearest written lodge (m)
        public int NearN;
        public int Preset;                // of them, sent by vanilla to their party's own target (SkiOutingRules.PresetByVanilla)
        public int NoHotel;               // of them, of a party with no hotel (SkiOutingRules.LodgingNone)

        public int TargetCount => m_Targets.Count;

        /// <summary>Starts band <paramref name="band"/> (-1: outside the lift hours) with no counts.</summary>
        public void Reset(int band, bool partial)
        {
            Band = band;
            Partial = partial;
            Tourists = Placed = NearN = Preset = NoHotel = 0;
            NearSum = 0.0;
            m_Targets.Clear();
            m_Lodges.Clear();
        }

        /// <summary>One distinct tourist of the band heading to <paramref name="target"/>. <paramref name="value"/>: the target's
        /// AttractivenessProvider value (-1 none); <paramref name="distM"/> / <paramref name="nearLodgeM"/>: its straight distance to the target
        /// and to our nearest written lodge (negative: unknown).</summary>
        public void NoteTourist(long target, int value, float distM, float nearLodgeM, bool ours) =>
            NoteTourist(target, value, distM, nearLodgeM, ours, SkiOutingRules.PurposeUnknown, SkiOutingRules.LodgingUnknown, false, false);

        /// <summary>NoteTourist with the why of the target: the meeting phase's <paramref name="purpose"/> (SkiOutingRules.Purpose*), the
        /// party's <paramref name="lodging"/> (SkiOutingRules.Lodging*), <paramref name="preset"/> (SkiOutingRules.PresetByVanilla) and
        /// whether the target is a hotel (<paramref name="hotel"/>: a lodging company rents it).</summary>
        public void NoteTourist(long target, int value, float distM, float nearLodgeM, bool ours, int purpose, byte lodging, bool preset, bool hotel)
        {
            Tourists++;
            if (preset)
                Preset++;
            if (lodging == SkiOutingRules.LodgingNone)
                NoHotel++;
            if (distM >= 0f)
                Placed++;
            if (nearLodgeM >= 0f)
            {
                NearSum += nearLodgeM;
                NearN++;
            }
            if (!m_Targets.TryGetValue(target, out Target t))
            {
                t = new Target { Key = target };
                m_Targets[target] = t;
            }
            t.Tourists++;
            t.Value = value;
            t.Ours = ours;
            t.Hotel = hotel;
            if (preset)
                t.Preset++;
            if (lodging == SkiOutingRules.LodgingHotel)
                t.WithHotel++;
            else if (lodging == SkiOutingRules.LodgingGone)
                t.HotelGone++;
            else if (lodging == SkiOutingRules.LodgingNone)
                t.NoHotel++;
            if (purpose == SkiOutingRules.PurposeSightseeing)
                t.Sightseeing++;
            else if (purpose == SkiOutingRules.PurposeVisitAttractions)
                t.Attractions++;
            else
                t.OtherPurpose++;
            if (distM >= 0f)
            {
                t.DistSum += distM;
                t.DistN++;
            }
        }

        /// <summary>One read back of one of our written lodges (<paramref name="read"/> -1: it has no provider now).</summary>
        public void NoteRead(long lodge, bool merged, int written, int read) => NoteRead(lodge, merged, written, read, -1);

        /// <summary>NoteRead with the lodge's <paramref name="roadEdge"/> at the read (1 = Building.m_RoadEdge set, 0 = none, -1 = not a
        /// building): a building with no road edge has no lane for vanilla's pathfinder to reach.</summary>
        public void NoteRead(long lodge, bool merged, int written, int read, int roadEdge)
        {
            LodgeRead r = null;
            for (int i = 0; i < m_Lodges.Count; i++)
            {
                if (m_Lodges[i].Key == lodge)
                {
                    r = m_Lodges[i];
                    break;
                }
            }
            if (r == null)
            {
                r = new LodgeRead { Key = lodge };
                m_Lodges.Add(r);
            }
            r.Merged = merged;
            r.Written = written;
            r.RoadEdge = roadEdge;
            if (read < 0)
            {
                r.Missing++;
                return;
            }
            r.Last = read;
            r.Min = Math.Min(r.Min, read);
            r.Max = Math.Max(r.Max, read);
            r.Reads++;
        }

        /// <summary>The line's order: most tourists first, then the higher value, then the lower key (a stable answer for equal rows).</summary>
        public static int CompareTargets(Target a, Target b)
        {
            int c = b.Tourists.CompareTo(a.Tourists);
            if (c != 0)
                return c;
            c = b.Value.CompareTo(a.Value);
            return c != 0 ? c : a.Key.CompareTo(b.Key);
        }

        /// <summary>The top <paramref name="n"/> targets in the line's order (a list reused by the next call).</summary>
        public List<Target> TopTargets(int n)
        {
            m_Sorted.Clear();
            foreach (Target t in m_Targets.Values)
                m_Sorted.Add(t);
            m_Sorted.Sort(CompareTargets);
            if (m_Sorted.Count > n)
                m_Sorted.RemoveRange(n, m_Sorted.Count - n);
            return m_Sorted;
        }

        public static long KeyOf(int index, int version) => ((long)index << 32) | (uint)version;

        public static int IndexOf(long key) => (int)(key >> 32);

        public static int VersionOf(long key) => (int)(uint)key;

        /// <summary>"index:version", as the other lines name an entity.</summary>
        public static string IdOf(long key) =>
            IndexOf(key).ToString(CultureInfo.InvariantCulture) + ":" + VersionOf(key).ToString(CultureInfo.InvariantCulture);

        /// <summary>The band's first hour ("05", "08", "11", "14", "17"; "--" outside the lift hours).</summary>
        public static string HourOf(int band)
        {
            string name = SkiOutingRules.BandName(band);
            return name.Length >= 2 && name != "--" ? name.Substring(0, 2) : "--";
        }

        /// <summary>The band's first hour (5, 8, 11, 14, 17; -1 outside the lift hours).</summary>
        public static double BandStartHour(int band) => band == 0 ? 5.0 : band == 1 ? 8.0 : band == 2 ? 11.0 : band == 3 ? 14.0 : band == 4 ? 17.0 : -1.0;

        /// <summary>A band started at <paramref name="hour"/> more than a quarter hour after its first hour (a load mid-band) is partial: its
        /// first part is not counted. A band roll lands one intercept tick after the hour.</summary>
        public static bool StartsPartial(int band, double hour) => band >= 0 && hour - BandStartHour(band) > 0.25;

        /// <summary>A mean of <paramref name="n"/> distances in whole meters, "-" for none.</summary>
        public static string MeanMeters(double sum, int n) =>
            n <= 0 ? "-" : Math.Round(sum / n, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + " m";

        /// <summary>The line's body after the `Riders [outings] targets HH: ` prefix. <paramref name="nameOf"/>: a target's prefab name
        /// ("?" when unknown).</summary>
        /// <summary><paramref name="key"/> is a merged building our write reaches (a probe row flagged merged in this band).</summary>
        public bool IsMerged(long key)
        {
            for (int i = 0; i < m_Lodges.Count; i++)
                if (m_Lodges[i].Key == key)
                    return m_Lodges[i].Merged;
            return false;
        }

        /// <summary>", road edge yes" / ", road edge none" at the last read, "" when it was not read.</summary>
        public static string RoadEdgeText(int roadEdge) => roadEdge > 0 ? ", road edge yes" : roadEdge == 0 ? ", road edge none" : "";

        public string Line(Func<long, string> nameOf)
        {
            var ic = CultureInfo.InvariantCulture;
            var sb = new StringBuilder(512);
            sb.Append(Partial ? "(partial band) " : "").Append("band ").Append(SkiOutingRules.BandName(Band))
              .Append(": our written lodges' attraction value read back after our write: ");
            if (m_Lodges.Count == 0)
                sb.Append("none read");
            for (int i = 0; i < m_Lodges.Count; i++)
            {
                LodgeRead r = m_Lodges[i];
                sb.Append(i > 0 ? ", " : "").Append(IdOf(r.Key)).Append(r.Merged ? " (our merged) share " : " written ")
                  .Append(r.Written.ToString(ic)).Append(", read ");
                if (r.Reads > 0)
                    sb.Append(r.Last.ToString(ic)).Append(" (lowest ").Append(r.Min.ToString(ic)).Append(", highest ").Append(r.Max.ToString(ic));
                else
                    sb.Append("none (");
                sb.Append(r.Reads > 0 ? ", " : "").Append(r.Reads.ToString(ic)).Append(" read(s) with a value, ")
                  .Append(r.Missing.ToString(ic)).Append(" without a provider").Append(RoadEdgeText(r.RoadEdge)).Append(')');
            }
            sb.Append("; tourists on an outing heading out in this band ").Append(Tourists.ToString(ic))
              .Append(" (distinct in the band; sent by vanilla to their party's own target ").Append(Preset.ToString(ic))
              .Append(", of a party with no hotel ").Append(NoHotel.ToString(ic)).Append("), with a known place ").Append(Placed.ToString(ic))
              .Append(", their mean straight distance to our nearest written lodge ").Append(MeanMeters(NearSum, NearN))
              .Append("; targets ").Append(m_Targets.Count.ToString(ic)).Append(", the top ").Append(Top.ToString(ic)).Append(" by tourists: ");
            List<Target> top = TopTargets(Top);
            if (top.Count == 0)
                sb.Append("none");
            for (int i = 0; i < top.Count; i++)
            {
                Target t = top[i];
                string name = nameOf != null ? nameOf(t.Key) : null;
                sb.Append(i > 0 ? "; " : "").Append(i + 1).Append(". ").Append(string.IsNullOrEmpty(name) ? "?" : name).Append(' ').Append(IdOf(t.Key))
                  .Append(t.Ours ? " (our lodge)" : IsMerged(t.Key) ? " (our merged)" : "").Append(t.Hotel ? ", a hotel" : "")
                  .Append(", value ").Append(t.Value < 0 ? "none" : t.Value.ToString(ic))
                  .Append(", tourists ").Append(t.Tourists.ToString(ic)).Append(" (sent by vanilla to their party's own target ").Append(t.Preset.ToString(ic))
                  .Append(", parties with a hotel ").Append(t.WithHotel.ToString(ic)).Append(", their hotel gone ").Append(t.HotelGone.ToString(ic))
                  .Append(", no hotel ").Append(t.NoHotel.ToString(ic)).Append(", sightseeing ").Append(t.Sightseeing.ToString(ic))
                  .Append(", visiting attractions ").Append(t.Attractions.ToString(ic)).Append(", other ").Append(t.OtherPurpose.ToString(ic))
                  .Append("), their mean straight distance ").Append(MeanMeters(t.DistSum, t.DistN));
            }
            return sb.ToString();
        }
    }
}
