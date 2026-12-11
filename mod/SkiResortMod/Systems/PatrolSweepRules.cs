// Pure rules of the ski patrol sweep at closing (1.1 T319, docs/research/1.1/R18-PATROL-REPORT.md, RESORT-LIFE-RESEARCH.md section 1).
// SkiPatrolSweepSystem applies them; the carrier side is SkiCarrierSystem.Patrol.cs; tests/LiftBatch PatrolSweepTests (PS-*) pins them.
//   who      the patrol buildings carry no Workplace: their jobs ride on the area's carrier (the Welcome Sign or the carrier road lodge,
//            MountainJobsRules). "Patrollers" are attribution: of the carrier's staff ON DUTY at the call (at the workplace, TravelPurpose
//            Working, nothing else going on: OnDuty), the P with the lowest RankOf, P = the SignJobs of the area's live patrol buildings.
//   call     CallLeadHours before the area's first patrol boarding (CallHourOf: the longest ride of the area's lifts sets it), never
//            earlier than MaxCallLeadHours and never later than CallLeadHours before the closing (16:30, 21:00 with an open night run). The
//            sweep is the vanilla clock-out plus one vanilla trip (the spike verdict, report section 2): TravelPurpose Working removed (what
//            WorkerSystem's shift-end job does) and one TripNeeded to a building at the lift's base. Nothing else on the citizen is written:
//            job, home and pay stay (Worker, household, PayWageSystem reads Worker only).
//   spread   the patrollers go to the lifts whose tops offer open trails, over the trail ids (r20): one per group of lifts whose tops
//            share trails first (most distinct trails first), the rest to the lift with the most trails nobody is planned for; never more
//            patrollers than trails at a lift or distinct trails in the area (r18 counted trails per top and sent two patrollers to one
//            pair of shared tops).
//   order    (r20, test slot 13) a ride up takes game hours (Gully Express: 1,284 m at 2.5 m/s = 2.82 h), so the order is in ride terms. The
//            last public skier reaches a top by LastPublicArrival (MayBoard: no day rider boards after the closing, nor when its ride ends
//            past the closing + LastRideGraceFrames). SweepStartAt is one frame later, over every lift whose top offers the same trails.
//            BoardAt = SweepStartAt - the patroller's own shortest ride: it boards AHEAD of the public line (the custody core seats a
//            patroller first) and reaches the top at SweepStartAt or later, then skis at SweepSpeedMps, never faster than the slowest skier
//            (LiftBatch PS-SPEED): no skier is behind the sweep on its trail. It may board before the closing on a long lift (the last
//            public chair), after it on a short one (the lift keeps loading patrollers only: day riders stop at MayBoard).
//   cap      a patroller boards by BoardEnd (the later of its BoardAt and the end of its own hidden walk to the line, + BoardWindowHours,
//            never past LastBoard) or goes back to vanilla; one not at its lift by LastBoard (the closing + LapEndHours less its ride up) goes
//            back too. r47 (r45 check, slots 13 / 15: "sweep from 22:00, over at 21:40", 0 swept on every night close): r20 ran the window
//            from the call + CallLeadHours, but the trip to the target and the hidden walk from there to the line take game hours (a walk of
//            300 m is one game hour), so every patroller still walked hidden at the window's end and was let go before the sweep start.
//            A lap starts only when it ends by the closing + LapEndHours; at the closing + HardEndHours every patroller still out finishes
//            as a plain rider. The day resets at ResetHour (04:00), not at midnight: the r18 midnight reset dropped a patroller in the middle
//            of its descent.
//   roster   (r47) the patrollers are the P lowest ranks of the staff on duty, then (when fewer than P are on duty) of the patrol staff
//            called in from home (CalledIn: at home, idle). A night close (21:00) calls at about 19:10 (20:10 before r47's CallLeadHours
//            1.5), still after every day shift's end (15:00 to 17:00); the Welcome Sign carries day shifts only, so r20 found 0-3 of 30-50
//            staff on duty and swept nothing on those nights. A day close (16:30) now calls while most of the day shift is on duty (PS-DAY).
//   reach    (r54, r49 check: nights 1-2 swept 0 of 6, 0 of 30 staff on duty, 6 called in from home, 5 never reached the lift, the one in
//            line had a hidden walk of 5.2 game hours, about 1,550 m, and stood ready after its LastBoard) the target a trip can reach is a
//            road lodge or the Welcome Sign, and on Corwen the nearest one lies about 1.5 km from Lift 4's loading point: the hidden walk
//            from the target to the line alone (304 m a game hour) outlasted the r47 call (17:41) to LastBoard (22:40). The hidden move now
//            goes at the patrol pace (PatrolMoveMps 20 km/h, MoveFrames: 1.6 h for that line), and the call also comes NeedHourOf before
//            each planned lift's LastBoard (ReadySlackHours, the move from its target to its loading point, TripAllowanceHours for the trip
//            to the target), never earlier than MaxWalkCallLeadHours before the closing (CallHourFor). A short move keeps the r47 call. Called-in staff are ranked by the home's distance to the carrier (HomeRank, nearest first)
//            and get vanilla's own car reservation before their trip (the commute handshake WorkerSystem does: without it a citizen at
//            home holds no car and travels on foot, by taxi or by transit only, TripNeededSystem.cs:1123-1183 1.7.0f1).
//   share    at a top, NextTrail gives the hardest unswept open trail (band, then length, then id); a claimed, swept or closed trail is never
//            given. r71 (r68 night C: First Time's only patroller took the trail Lift 4's top shares, the one only First Time's top offers
//            stayed unclaimed, Lift 4's 4th patroller found all its trails claimed): HandOutTrail takes first a trail no other top with
//            patrollers still coming offers, then the shared one the fewest of them can reach (OthersComing), then the hardest; a patroller
//            that finds every trail at its top swept or claimed descends toward a lift whose top has a trail left for nobody
//            (DescentToward), and AnotherLap takes it up there. At the trail's end AnotherLap sends the patroller up again while the lift at the bottom has an unswept open trail at its
//            top, within MaxTrailsPerPatroller and the lap cap. Trails nobody reached stay unswept (the share when trails outnumber the
//            sweep's laps: a lap on a long lift costs hours, so the share is the patrol's head count on most hills).
//   allow    (r57, r56 check: the call at 17:36 every night; night B 0 of 6 (six called-in trips by walk / transit still not at the target
//            after 4.5-5.3 h), night C two at the target at 21:30 / 21:38 after 3.8-4.0 h trips, ready 1-10 min after LastBoard 22:40) a
//            called-in trip took 2.45-4.18 h when it arrived, never the 1.5 h TripAllowanceHours, and its time does not follow the home's
//            distance (810-1,363 m homes, r = 0.02; the two late ones on night C lived nearest). The allowance of a called-in trip is the
//            city's own: TripMemory keeps the ski-day guests' door-to-arrival time (SkiDays [trips] cells, the last GuestDaysKept finished days
//            and today; a cell's mean capped at TripCapHours) and the patrol's own called-in trips (a trip still not at its target counts
//            TripMargin x its hours so far); TripAllowance = max(TripMargin x the guests' mean, the patrol's slowest), within
//            [TripFloorHours, TripCapHours]; TripCapHours before anything is measured. One area call at that allowance for every called-in
//            pick (NeedHourOf with the allowance: the worst case, not a per-home time). The roster comes no later than just before the
//            day shift's earliest end when the area closes after it (RosterCallHour: a night close's roster finds today's whole day shift
//            on duty, the transit-free path); an on-duty pick leaves for its line at its lift's own call or just before its own shift ends
//            (DutyDueHour, the vanilla shift end), so it never goes home first; called-in picks are the fallback for the rest. A called-in pick whose trip was dropped, who is still at home StuckHomeHours after the
//            call, or who is clearly behind at its check (ClearlyBehind) is replaced once by the next free staff member who can still reach
//            the line (CanStillReach), at most the area's patrol jobs a day.
//   r64      (r63 check: the allowance climbed 3.81 -> 4.70 -> 5.79 h because a trip that reached its target too late to help still counted
//            as "arrived"; 1-3 of 30 staff on duty at the roster, so 4-6 of 6 picks came from home and about half of those trips made it)
//            in time   a called-in trip feeds the allowance only when its patroller stood in line by the plan's own ready time (InTime:
//                      LastBoard - ReadySlackHours, NeedHourOf's target). Such a trip never took longer than the allowance it was sent with
//                      (sent at its due hour), so the patrol's own trips can no longer ratchet the allowance up; a late one is counted
//                      for the log only (TripMemory.PatrolLate).
//            standby   one more called-in pick per called-in pick (StandbyCount, the next nearest homes), sent with it to the same target.
//                      The first arrivals take the lifts: at its target a called-in patroller takes its own lift when that lift still
//                      needs one, else the lift at the same target that needs one with the earliest LastBoard it can still reach
//                      (ChooseLift); when no lift at its target needs one it stands down (its vanilla trip goes on).
//            no shifts vanilla's work-day draw (WorkerSystem.IsTodayOffDay, 1.7.0f1 WorkerSystem.cs:371-380; CitizenBehaviorSystem.cs:874)
//                      sends a worker to work on about (min(40, 100 / sqrt(0.0004 x population)) + 1) % of days, whatever its shift, so
//                      the staff on duty at any hour are at most that share of the carrier's staff; an evening shift moves them in time,
//                      it does not add any (LiftBatch PS-SHIFT). The roster takes on-duty staff at each pick's send as well (the late
//                      roster: an evening-shift worker at work then goes instead of a pick from home).
//   r71      (r68 night A: nine callers 1.4-1.7 km from the target, "mode at home, walk", out about 5 h on a 2.60 h allowance, none at a
//            lift; one was farther from the target after 1.3 h) a walk in game time is slow: the vanilla walk is 6 km/h (HumanPrefab.cs:14,
//            :43), 1/60 s of movement a frame (HumanMoveSystem.cs:343 timeStep 4/15 s per 16-frame update, :767) and 10,923 frames a game
//            hour (TimeSystem.cs:18), so 304 m a game hour; 1.5 km is 5 game hours in a straight line. A trip from home goes by car only when
//            the caller keeps one (TripNeededSystem.cs:1128 pedestrian / taxi / transit, :1169 the car with a CarKeeper), and vanilla's
//            reservation gives one only from a free household car (CitizenBehaviorSystem.cs:89-110, HouseholdBehaviorSystem.cs:490-506):
//            "car asked" on every [patroller] line said nothing about a car. The allowance is the guests' measured trips (mostly car and
//            bus) and stays the area's call; a caller is planned with CallerTripHours, ranked by CallerRank, called by its own NeedHourOf,
//            and skipped when PredictedLate.
//   r75      (r73 nights 1-2: "car kept" callers 1.4-1.6 km away walked and came late or were Lost) a car counts for the plan only
//            when parked within CarNearHomeM of the home (CarCounts): TripNeededSystem.cs:1169-1188 starts the car trip at its parked lane.
//   r79      (r77 night 4, the season end: the call planned 6 trails, the snow went bare, the hill closed at 13:47; the summary said "1 of 6
//            swept (0 closed since the call)" and sent a Partial chirp; two "car kept" callers with the car 28 m and 77 m from home walked)
//            closed    a trail counts as open only while the carrier lists it, its snow holds it open and its hill is open (TrailOpenNow);
//                      at the summary an unswept trail that is not open counts as closed since the call (SummaryState). A hill that closed
//                      since the call (LiftClosedRule's published state) ends the day's sweep: patrollers in line leave, those on their
//                      way stand down, no further send, and no chirp (SweepFlagAfter).
//            mode      a kept car adds the car's methods, but vanilla's pathfinder picks the cheapest path by the citizen's weights (time,
//                      money from the household's consumption, comfort: CitizenUtils.cs:81-89) and a full lot offers no space
//                      (PathUtils.cs:1204), so a car near home does not decide the mode. The caller's own path (its creature's PathElement
//                      buffer at the departure) does: PathDrives. A caller planned with a car whose path holds no car or parking lane is
//                      planned again on foot (CallerTripHours without the car) and replaced at once when that plan is late.
//   r83      (r82 night 2: 3 of 6 swept; Lift 4's callers "with a household car" were called at 17:36-17:39 at the 2.10 h allowance, two
//            had no kept car at the send and walked 5.43 / 5.77 h, a driver was out 5.04 h with no line)
//            call      a caller from home is called for its slowest plausible mode, on foot (CallerCallHour), whatever its car
//                      promises; the pick and its rank keep its plausible trip. A car seen at the roster is no promise.
//            send      a caller planned with its car that keeps no parked car after vanilla's reservation is planned on foot at its send,
//                      and a free staff member who can still make it goes instead when that walk is late (SendCarOf).
//            driver    a caller seen in a car or taxi is checked once at DriverLateShare x its allowance (DriverLate): one [mode] line
//                      with what its car did (parking target changes, blocked passes, distance), and a replacement.
//   r104     (r85 night 01-03, r100 night A 01-04: callers from home 1.3-1.6 km out, called at the 14:45 roster, still walking at their
//            last useful boarding) the roster runs no later than the walker roster (RosterHour: WalkerRosterHour 13:00, the 21:00
//            closing's walk cap), so each caller's own walk call (CallerCallHour) is no longer held to 14:45. The pick rules keep the
//            r57 roster (PredictedLate from it, the on-duty sends and an open slot's call never before it): only the calls move.
//   r106     (r105 B: a load at 12:36 on a night-run day called at 12:37 with the closing 16:30 and the 6 h cap) after a load no area is
//            planned or called until its night-run state is known (PlanHeld), and a plan from nothing measured uses the floor, not the cap
//            (PlanAllowance), made again at the first measurement before the call (PlanAgain).
// Nothing here is saved. Pure file: System, System.Collections.Generic, Unity.Mathematics and SkiLiftDayRules (pure) only.

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>A trail's sweep state for the day (memory only).</summary>
    public enum PatrolTrailState : byte { Unswept = 0, Claimed = 1, Swept = 2, Closed = 3 }

    /// <summary>Where an area's day stands for the sweep.</summary>
    public enum PatrolPhase : byte { Before = 0, Call = 1, Sweep = 2 }

    public static class PatrolSweepRules
    {
        /// <summary>The call goes out this long before the area's first patrol boarding (h): time for the trip from the carrier to the lift.
        /// Also the latest call: this long before the closing. r47 (r45 check: a night call at 20:10 left a patroller about 2.5 game hours,
        /// 760 m on foot at 300 m a game hour, to reach its line by LastBoard): 1.5 h, so the reach is 1,064 m on the r45 night close
        /// (LiftBatch PS-NIGHT prints the reach for every lead). The reach grows 304 m an hour of lead with no knee; 3,000 m would need the
        /// call 8.2 h before the closing, past MaxCallLeadHours. A day close calls more of the day shift while it is still on duty
        /// (PS-DAY). The call moves nothing else: BoardAt, the sweep start and LastBoard come from the closing and the rides.</summary>
        public const double CallLeadHours = 1.5;

        /// <summary>r22 (test slot 14: one 5.68 ms call slice in the first passes after a load): after a load no call slice runs for this
        /// many passes (the first frames sync the jobs and fill the caches); longer, up to LoadSettleMaxPasses, while the patrol warm-up
        /// (SkiPatrolSweepSystem.Warm.cs) still compiles.</summary>
        public const int LoadSettlePasses = 8, LoadSettleMaxPasses = 32;

        /// <summary>r22: no call slice in pass <paramref name="passesSinceLoad"/> (0 = the first pass after the load).</summary>
        public static bool CallHeld(int passesSinceLoad, bool warmDone) =>
            passesSinceLoad < LoadSettlePasses || (!warmDone && passesSinceLoad < LoadSettleMaxPasses);
        /// <summary>The earliest call: this long before the closing (h), however long the area's longest ride.</summary>
        public const double MaxCallLeadHours = 4.0;

        /// <summary>(r54) The earliest call when a planned lift's walk from its target to its loading point needs it (h before the closing):
        /// 13:00 for a 21:00 closing, 08:30 for 16:30. At the patrol pace this cap reaches a line about 7 km from its target on Lift 4
        /// (LiftBatch PS-NIGHT reach prints the reach per lift); it guards a bad layout, Corwen's lines never need it.</summary>
        public const double MaxWalkCallLeadHours = 8.0;

        /// <summary>(r54) A called patroller should stand in line this long before its LastBoard (h): a held lift or a slow trip still
        /// boards.</summary>
        public const double ReadySlackHours = 1.0;

        /// <summary>(r54) The time allowed for the vanilla trip from the carrier to the walk target (h): CallLeadHours, the r47 lead that
        /// covered the trip from the carrier. r57: an on-duty pick's allowance only; a called-in pick's is TripAllowance (the city's own).</summary>
        public const double TripAllowanceHours = CallLeadHours;

        /// <summary>(r57) The shortest allowance of a called-in trip (h): r54's TripAllowanceHours, so the call never comes later than r54's.</summary>
        public const double TripFloorHours = TripAllowanceHours;

        /// <summary>(r57) The longest allowance of a called-in trip (h), and the allowance before any trip of this city is measured (an early
        /// call costs hidden standing time in line, a late one the sweep). Why 6 h: with it a night close calls in the afternoon (Lift 4 on
        /// Corwen, LastBoard 22:40 and a 1,173 m move: 14:30), while vanilla's day shift (ends 15:00-17:00) is still on duty, and inside
        /// MaxWalkCallLeadHours. A trip longer than this is not planned for: the on-duty picks and the replacement carry it.</summary>
        public const double TripCapHours = 6.0;

        /// <summary>(r57) The guests' door-to-arrival time is a mean (half the trips take longer); the allowance is this many times the mean,
        /// and a patrol trip that never reached its target counts this many times its hours so far (it would have taken longer).</summary>
        public const double TripMargin = 1.25;

        /// <summary>(r57) The guests' mean counts only over at least this many arrived trips (fewer: the patrol's own trips or the cap).</summary>
        public const int MinTripsMeasured = 20;

        /// <summary>(r57) Finished guest days pooled with today, and the patrol's own called-in trips kept (memory only).</summary>
        public const int GuestDaysKept = 3, PatrolTripsKept = 12;

        /// <summary>(r57) An on-duty pick leaves for its line this long before its own shift ends (h): vanilla's shift-end job (WorkerSystem,
        /// every 16 frames) removes TravelPurpose Working at the rounded end hour, and the pick would go home.</summary>
        public const double ShiftEndMarginHours = 0.25;

        /// <summary>(r57) A called-in pick still at home this long after its call (h) never got its trip going: replaced. r56: every called-in
        /// pick left within a game minute of its call.</summary>
        public const double StuckHomeHours = 0.5;

        /// <summary>(r57) A called-in pick on its way is checked once, this share of its allowance after its call (ClearlyBehind).</summary>
        public const double BehindCheckShare = 0.5;
        /// <summary>A patroller not on a chair by its BoardAt (or its arrival) + this (h) leaves the sweep (the lift held or closed).</summary>
        public const double BoardWindowHours = 1.0;
        /// <summary>A lap (the ride up again and the descent) starts only when it ends by the closing + this (h): 21:00 -> 00:00.</summary>
        public const double LapEndHours = 3.0;
        /// <summary>The sweep's hard end after the closing (h): every patroller still out finishes as a plain rider, the summary is written.
        /// 21:00 -> 02:00, before ResetHour.</summary>
        public const double HardEndHours = 5.0;
        /// <summary>The day's reset (h): the Before phase runs from here to the call.</summary>
        public const double ResetHour = 4.0;
        /// <summary>Trails one patroller sweeps in a day at most (laps).</summary>
        public const int MaxTrailsPerPatroller = 4;
        /// <summary>The sweep pace (m/s along the line): not above the slowest skier's line speed (SkiCarrierRules.SpeedMps[0] x 0.9 x
        /// (1 - SkiAbilityRules.SpeedSpan) = 4.788; LiftBatch PS-SPEED reads both).</summary>
        public const float SweepSpeedMps = 4.7f;
        /// <summary>The trip's priority (the claim's and LeisureSystem's value).</summary>
        public const byte TripPriority = 128;

        private const uint RankSalt = 0x51A7E0B5u;

        // ================================================================ who

        /// <summary>The staff facts OnDuty reads (the caller fills them from the citizen's components).</summary>
        public struct Staff
        {
            public bool WorksHere;      // Worker.m_Workplace == the carrier
            public bool AtWorkplace;    // CurrentBuilding == the carrier
            public bool Working;        // TravelPurpose.m_Purpose == Working
            public bool Engaged;        // EngagedInActivity (custody, a vanilla activity)
            public bool Sick;           // HealthProblem
            public bool HasLeisure;     // Leisure
            public bool InMeeting;      // AttendingMeeting
            public bool MovingAway;     // CitizenFlags.MovingAwayReachOC or the household MovingAway
            public bool HasHousehold;   // HouseholdMember (TripNeededSystem's query needs it)
            public bool BuysResource;   // ResourceBuyer (TripNeededSystem's query excludes it)
            public int TripsQueued;     // TripNeeded buffer length
            public bool AtHome;         // (r47) CurrentBuilding == the household's rented home (PropertyRenter.m_Property)
            public bool Idle;           // (r47) no TravelPurpose at all (CitizenBehaviorSystem's idle query: not sleeping, not out)
        }

        /// <summary>On duty at the carrier now and free: inside it with TravelPurpose Working, no trip queued, no activity, not sick, no
        /// leisure, no meeting, not moving away, in a household, not buying.</summary>
        public static bool OnDuty(in Staff s) =>
            s.WorksHere && s.AtWorkplace && s.Working && Free(s);

        /// <summary>(r47) Off shift and free to be called in: the carrier's staff, at home with no TravelPurpose (awake, going nowhere), and
        /// free as OnDuty reads it. Called only when fewer than the patrol jobs are on duty (the night close).</summary>
        public static bool CalledIn(in Staff s) =>
            s.WorksHere && s.AtHome && s.Idle && !s.Working && Free(s);

        private static bool Free(in Staff s) =>
            !s.Engaged && !s.Sick && !s.HasLeisure && !s.InMeeting && !s.MovingAway && s.HasHousehold && !s.BuysResource && s.TripsQueued == 0;

        /// <summary>(r47) The roster: the indices (into the on-duty lists, then into the called-in lists, offset by the on-duty count) of the
        /// <paramref name="jobs"/> patrollers: the lowest (rank, id) on duty first, then the lowest called in for the rest.
        /// <paramref name="picked"/> is cleared first; <paramref name="scratch"/> is a work list.</summary>
        public static int Roster(IReadOnlyList<uint> dutyRanks, IReadOnlyList<int> dutyIds, IReadOnlyList<uint> homeRanks,
                                 IReadOnlyList<int> homeIds, int jobs, List<int> picked, List<int> scratch)
        {
            Pick(dutyRanks, dutyIds, jobs, picked);
            int onDuty = Math.Min(dutyRanks?.Count ?? 0, dutyIds?.Count ?? 0);
            Pick(homeRanks, homeIds, jobs - picked.Count, scratch);
            foreach (int i in scratch)
                picked.Add(onDuty + i);
            return picked.Count;
        }

        /// <summary>A citizen's stable rank from its saved Citizen.m_PseudoRandom (lower is called first).</summary>
        public static uint RankOf(ushort pseudoRandom) => math.hash(new uint2(pseudoRandom, RankSalt));

        /// <summary>The indices of the <paramref name="jobs"/> lowest (rank, id) entries, lowest first. Lists of unequal length use the
        /// shortest. <paramref name="picked"/> is cleared first.</summary>
        public static void Pick(IReadOnlyList<uint> ranks, IReadOnlyList<int> ids, int jobs, List<int> picked)
        {
            picked.Clear();
            int n = Math.Min(ranks?.Count ?? 0, ids?.Count ?? 0);
            if (jobs <= 0 || n == 0)
                return;
            var order = new List<int>(n);
            for (int i = 0; i < n; i++)
                order.Add(i);
            order.Sort((a, b) =>
            {
                int c = ranks[a].CompareTo(ranks[b]);
                return c != 0 ? c : ids[a].CompareTo(ids[b]);
            });
            for (int i = 0; i < n && picked.Count < jobs; i++)
                picked.Add(order[i]);
        }

        // ================================================================ spread

        /// <summary>Patrollers per lift over the trails each lift's top offers (trail ids; r20: tops that share trails, Gully Express and
        /// its neighbor on Corwen, wasted patrollers under r18's count-only spread). A lift with no open trail at its top gets none. First
        /// one patroller per group of lifts whose tops share trails (the group with the most distinct trails first, ties: the lower lift
        /// index), on the group's lift with the most trails nobody is planned for; then each next patroller to the lift with the most such
        /// trails (ties: the lower index); none when every trail has a patroller. Each placed patroller plans one trail of its lift: the one
        /// the fewest lifts offer (ties: the lower id). So never more patrollers than trails at a lift, nor than distinct trails. Returns the
        /// patrollers placed. <paramref name="perLift"/> holds at least trailsAtTop.Count entries; it is cleared first.</summary>
        public static int Spread(IReadOnlyList<IReadOnlyList<int>> trailsAtTop, int patrollers, int[] perLift)
        {
            int n = trailsAtTop?.Count ?? 0;
            for (int i = 0; i < n; i++)
                perLift[i] = 0;
            int left = Math.Max(0, patrollers), placed = 0;
            var offeredBy = new Dictionary<int, int>();
            var group = new int[n];
            for (int i = 0; i < n; i++)
            {
                group[i] = i;
                if (trailsAtTop[i] == null)
                    continue;
                foreach (int t in trailsAtTop[i])
                    offeredBy[t] = (offeredBy.TryGetValue(t, out int c) ? c : 0) + 1;
            }
            // groups: lifts whose tops share a trail (a tiny union-find)
            int Root(int a)
            {
                while (group[a] != a)
                    a = group[a] = group[group[a]];
                return a;
            }
            var firstLift = new Dictionary<int, int>();
            for (int i = 0; i < n; i++)
                if (trailsAtTop[i] != null)
                    foreach (int t in trailsAtTop[i])
                    {
                        if (firstLift.TryGetValue(t, out int j))
                        {
                            int ra = Root(i), rb = Root(j);
                            if (ra != rb)
                                group[Math.Max(ra, rb)] = Math.Min(ra, rb);
                        }
                        else
                            firstLift[t] = i;
                    }
            var planned = new HashSet<int>();
            int Free(int l)
            {
                int f = 0;
                if (trailsAtTop[l] != null)
                    foreach (int t in trailsAtTop[l])
                        if (!planned.Contains(t))
                            f++;
                return f;
            }
            void Place(int l)
            {
                int best = int.MaxValue, bestBy = int.MaxValue;
                foreach (int t in trailsAtTop[l])
                    if (!planned.Contains(t) && (offeredBy[t] < bestBy || (offeredBy[t] == bestBy && t < best)))
                    {
                        best = t;
                        bestBy = offeredBy[t];
                    }
                planned.Add(best);
                perLift[l]++;
                left--;
                placed++;
            }
            // first one per group, the group with the most distinct trails first
            var groups = new List<int>();
            var distinct = new Dictionary<int, HashSet<int>>();
            for (int i = 0; i < n; i++)
            {
                if (trailsAtTop[i] == null || trailsAtTop[i].Count == 0)
                    continue;
                int r = Root(i);
                if (!distinct.TryGetValue(r, out HashSet<int> set))
                {
                    distinct[r] = set = new HashSet<int>();
                    groups.Add(r);
                }
                foreach (int t in trailsAtTop[i])
                    set.Add(t);
            }
            groups.Sort((a, b) => distinct[a].Count != distinct[b].Count ? distinct[b].Count.CompareTo(distinct[a].Count) : a.CompareTo(b));
            foreach (int g in groups)
            {
                if (left == 0)
                    return placed;
                int bestL = -1, bestF = 0;
                for (int i = 0; i < n; i++)
                {
                    if (Root(i) != g)
                        continue;
                    int f = Free(i);
                    if (f > bestF)
                    {
                        bestF = f;
                        bestL = i;
                    }
                }
                if (bestL >= 0)
                    Place(bestL);
            }
            // then the lift with the most trails nobody is planned for
            while (left > 0)
            {
                int bestL = -1, bestF = 0;
                for (int i = 0; i < n; i++)
                {
                    int f = Free(i);
                    if (f > bestF)
                    {
                        bestF = f;
                        bestL = i;
                    }
                }
                if (bestL < 0)
                    break;
                Place(bestL);
            }
            return placed;
        }

        // ================================================================ order

        /// <summary>The latest frame a public (day) skier reaches the top of a lift whose ride takes <paramref name="rideFrames"/>: MayBoard
        /// lets the last one board at min(closing, closing + LastRideGraceFrames - ride), so it arrives by closing + min(ride, grace).</summary>
        public static uint LastPublicArrival(uint closingFrame, uint rideFrames) =>
            closingFrame + math.min(rideFrames, SkiLiftDayRules.LastRideGraceFrames);

        /// <summary>The first frame a patroller may start down a trail: one frame past the last public arrival at any top that offers it
        /// (<paramref name="longestPublicRideFrames"/>: the longest ride, as the boarding rule reads it, of the lifts whose tops offer the
        /// trails of this lift's top, this lift included).</summary>
        public static uint SweepStartAt(uint closingFrame, uint longestPublicRideFrames) =>
            LastPublicArrival(closingFrame, longestPublicRideFrames) + 1u;

        /// <summary>The frame a patroller boards (ahead of the public line): its shortest ride (<paramref name="ownShortestRideFrames"/>, the
        /// rope's length over its speed: a real ride is never shorter) before <paramref name="sweepStart"/>, so it reaches the top at the
        /// sweep start or later. Wrap-safe; it may lie before the closing (a long lift: the last public chair).</summary>
        public static uint BoardAt(uint sweepStart, uint ownShortestRideFrames) => sweepStart - ownShortestRideFrames;

        /// <summary>(r47) The last useful boarding: a patroller that boards later reaches its top (after <paramref name="ownShortestRideFrames"/>)
        /// only after the lap cap (<paramref name="lapEnd"/>, the closing + LapEndHours). Wrap-safe. A Called patroller not taken into its
        /// line by then leaves the sweep (its vanilla trip goes on).</summary>
        public static uint LastBoard(uint lapEnd, uint ownShortestRideFrames) => lapEnd - ownShortestRideFrames;

        /// <summary>A patroller in line boards by this frame or leaves the sweep: the later of its BoardAt and <paramref name="readyAt"/>
        /// (the end of its own hidden walk to the line, known at the take), plus BoardWindowHours (a held lift), never past
        /// <paramref name="lastBoard"/>. r47: r20 ran the window from the call + CallLeadHours, which a long walk outlasts (the r45 check:
        /// window end 21:40 before the sweep start 22:00, 0 swept).</summary>
        public static uint BoardEnd(uint boardAt, uint readyAt, uint lastBoard)
        {
            uint end = (SkiLiftDayRules.AtOrAfter(boardAt, readyAt) ? boardAt : readyAt) + Frames(BoardWindowHours);
            return SkiLiftDayRules.AtOrAfter(end, lastBoard) ? lastBoard : end;
        }

        /// <summary>The call hour of an area that closes at <paramref name="closeHour"/>: CallLeadHours before its first patrol boarding
        /// (BoardAt on the lift with the longest ride, <paramref name="longestRideHours"/>), within [closeHour - MaxCallLeadHours,
        /// closeHour - CallLeadHours]. A bad ride reads 0 (the latest call).</summary>
        public static double CallHourOf(double closeHour, double longestRideHours)
        {
            double ride = longestRideHours > 0.0 && !double.IsInfinity(longestRideHours) ? longestRideHours : 0.0;
            double grace = SkiLiftDayRules.LastRideGraceFrames / (262144.0 / 24.0);
            double firstBoard = closeHour + Math.Min(ride, grace) - ride;
            double call = firstBoard - CallLeadHours;
            return Math.Max(closeHour - MaxCallLeadHours, Math.Min(closeHour - CallLeadHours, call));
        }

        /// <summary>(r54) Game hours of a walk of <paramref name="walkM"/> meters at the guests' pace (SkiLiftDayRules.WalkFrames: 304 m an
        /// hour). Reports only; a patroller's hidden move uses MoveHours.</summary>
        public static double WalkHours(float walkM) => SkiLiftDayRules.WalkFrames(walkM) / (262144.0 / 24.0);

        /// <summary>(r54) The patrol pace (m/s) of a patroller's hidden move from its trip target to the loading point: 20 km/h, a patrol
        /// snowmobile (or a patroller skating on skis) through the base area. Why this number: vanilla's people walk 6 km/h and run 12 km/h
        /// (HumanPrefab.cs:14-16 1.7.0f1, WalkMps 1.67 mirrors the walk); a snowmobile among people is held to about 15 mph (24 km/h, US
        /// winter trail rules near developed areas); 20 km/h sits under that, 3.3 x the walk (1,012 m a game hour instead of 304 m). Guests
        /// keep the walk (SkiLiftDayRules.WalkFrames): the pace is the patrol's tool, not a rule of the line.</summary>
        public const float PatrolMoveMps = 20f / 3.6f;

        /// <summary>(r54) Frames of the hidden move of <paramref name="distanceM"/> at PatrolMoveMps (rounded up, as WalkFrames).</summary>
        public static uint MoveFrames(float distanceM) =>
            (uint)math.ceil(math.max(0f, distanceM) / PatrolMoveMps * SkiLiftDayRules.FramesPerSecond);

        /// <summary>(r54) Game hours of the hidden move of <paramref name="walkM"/> meters (MoveFrames): what the call plans and the take
        /// waits, the same number.</summary>
        public static double MoveHours(float walkM) => MoveFrames(walkM) / (262144.0 / 24.0);

        /// <summary>(r54) The latest call hour that still puts a patroller of this lift in line ReadySlackHours before its LastBoard
        /// (<paramref name="lastBoardHour"/>, may run past 24): the trip to the target (TripAllowanceHours) and the hidden move of
        /// <paramref name="walkM"/> from the target to the loading point at the patrol pace (MoveHours) come first. NaN for a bad walk.</summary>
        public static double NeedHourOf(double lastBoardHour, float walkM) => NeedHourOf(lastBoardHour, walkM, TripAllowanceHours);

        /// <summary>(r57) NeedHourOf with the trip's own allowance <paramref name="tripHours"/> (TripAllowance for a called-in pick,
        /// TripAllowanceHours for an on-duty one). NaN for a bad walk or allowance.</summary>
        public static double NeedHourOf(double lastBoardHour, float walkM, double tripHours)
        {
            if (!(walkM >= 0f) || float.IsInfinity(walkM) || double.IsNaN(lastBoardHour) || !(tripHours >= 0.0) || double.IsInfinity(tripHours))
                return double.NaN;
            return lastBoardHour - ReadySlackHours - MoveHours(walkM) - tripHours;
        }

        // ================================================================ the trip allowance (r57)

        /// <summary>(r57) One day of the guests' trip cells (SkiDayTripDay: arrivals and the four phase sums per cell, moved off to the
        /// arrival): the trips and the sum of their hours with each cell's mean capped at TripCapHours (r56: cells of 6.6-12.5 h walks
        /// on foot would set the cap alone). Lists of unequal length use the shortest; a cell with no trips or a bad sum adds nothing.</summary>
        public static void GuestDaySum(IReadOnlyList<int> n, IReadOnlyList<double> walkTo, IReadOnlyList<double> wait, IReadOnlyList<double> ride,
                                       IReadOnlyList<double> walkFrom, out int trips, out double cappedHours)
        {
            trips = 0;
            cappedHours = 0.0;
            int cells = Math.Min(Math.Min(n?.Count ?? 0, walkTo?.Count ?? 0), Math.Min(Math.Min(wait?.Count ?? 0, ride?.Count ?? 0), walkFrom?.Count ?? 0));
            for (int c = 0; c < cells; c++)
            {
                if (n[c] <= 0)
                    continue;
                double sum = walkTo[c] + wait[c] + ride[c] + walkFrom[c];
                if (!(sum >= 0.0) || double.IsInfinity(sum))
                    continue;
                trips += n[c];
                cappedHours += n[c] * Math.Min(sum / n[c], TripCapHours);
            }
        }

        /// <summary>(r57) The allowance of a called-in trip (h): the larger of TripMargin x the guests' mean door-to-arrival time
        /// (<paramref name="guestMeanHours"/>, NaN = too few trips) and the patrol's slowest own trip (<paramref name="patrolSlowHours"/>, NaN =
        /// none), within [TripFloorHours, TripCapHours]; TripCapHours when neither is known.</summary>
        public static double TripAllowance(double guestMeanHours, double patrolSlowHours)
        {
            bool g = guestMeanHours >= 0.0 && !double.IsInfinity(guestMeanHours), p = patrolSlowHours >= 0.0 && !double.IsInfinity(patrolSlowHours);
            if (!g && !p)
                return TripCapHours;
            double a = Math.Max(g ? TripMargin * guestMeanHours : 0.0, p ? patrolSlowHours : 0.0);
            return Math.Max(TripFloorHours, Math.Min(TripCapHours, a));
        }

        /// <summary>(r57, r60) A patrol trip for TripMemory (h): an arrived trip as it took. A trip that never reached its target is NaN
        /// (ignored): it is a failure, not a travel time, and r59 night B showed that one such sample (5.06 h x the margin = 6.32 h)
        /// pinned the allowance at the cap and moved the call to 14:00. NaN for a bad time.</summary>
        public static double PatrolTripSample(double hours, bool arrived) =>
            arrived && hours >= 0.0 && !double.IsInfinity(hours) ? hours : double.NaN;

        /// <summary>(r64) The patroller stood in line in time: by the plan's own ready time, <paramref name="lastBoard"/> less ReadySlackHours
        /// (what NeedHourOf plans for). Only such an arrival is a trip sample (PatrolTripSample's <c>arrived</c>): r63 counted a 4.70 h trip
        /// in line at 22:37 (LastBoard 22:40, swept 0) and a 5.79 h trip refused as late, and the allowance climbed 3.81 -> 4.70 -> 5.79 h.
        /// A pick sent at its due hour (LastBoard - slack - move - allowance) is in time only after a trip no longer than that allowance.
        /// Wrap-safe; <paramref name="readyAt"/> is the end of its hidden move (never before its BoardAt, which lies at least 1 h before that
        /// time: LastBoard - BoardAt = LapEndHours less min(ride, LastRideGraceFrames)).</summary>
        public static bool InTime(uint readyAt, uint lastBoard) =>
            !SkiLiftDayRules.AtOrAfter(readyAt, lastBoard - Frames(ReadySlackHours) + 1u);

        /// <summary>(r64) Standby picks called in per pick called in from home: the first arrivals take the lifts (ChooseLift). Why 1: r59
        /// and r63 logged 20 called-in trips on their counted nights, 11 of them in line in time (0.55); with one standby each, 2-6 picks
        /// from home are all covered with a chance of about 74-76 % instead of 3-30 % (LiftBatch PS-STANDBY). The cost: twice as many
        /// called-in trips to the lodge on a night close (the ones not needed stand down and go on as vanilla leisure trips).</summary>
        public const int StandbyPerCalledIn = 1;

        /// <summary>(r64) Standby picks for <paramref name="calledIn"/> picks from home, at most the staff still free at home after the
        /// roster (<paramref name="freeAtHomeLeft"/>).</summary>
        public static int StandbyCount(int calledIn, int freeAtHomeLeft) =>
            Math.Max(0, Math.Min(calledIn * StandbyPerCalledIn, freeAtHomeLeft));

        /// <summary>(r64) ChooseLift's answer when no lift at the target needs a patroller: the arrival stands down.</summary>
        public const int StandDown = -1;

        /// <summary>(r64) The lift a called-in patroller takes at its target (an index into the lists: the area's planned lifts at that
        /// target). <paramref name="shortBy"/>: patrollers each lift still needs (planned less those in line, swept, or on duty on their
        /// way); <paramref name="moveFrames"/>: the patroller's hidden move to each loading point; <paramref name="own"/>: the lift it was
        /// sent for (-1: none). Its own lift when that needs one and it can still stand in line before LastBoard; else the lift that needs
        /// one with the earliest LastBoard it can still reach (ties: the lower index); StandDown when no lift needs one; its own lift when
        /// one needs it but none is reachable (the take refuses it as late). Lists of unequal length use the shortest.</summary>
        public static int ChooseLift(IReadOnlyList<int> shortBy, IReadOnlyList<uint> lastBoard, IReadOnlyList<uint> moveFrames, int own, uint now)
        {
            int n = Math.Min(shortBy?.Count ?? 0, Math.Min(lastBoard?.Count ?? 0, moveFrames?.Count ?? 0));
            bool Reach(int i) => !SkiLiftDayRules.AtOrAfter(now + moveFrames[i], lastBoard[i]);
            if (own >= 0 && own < n && shortBy[own] > 0 && Reach(own))
                return own;
            bool any = false;
            int best = -1;
            for (int i = 0; i < n; i++)
            {
                if (shortBy[i] <= 0)
                    continue;
                any = true;
                if (!Reach(i))
                    continue;
                if (best < 0 || (lastBoard[i] != lastBoard[best] && SkiLiftDayRules.AtOrAfter(lastBoard[best], lastBoard[i])))
                    best = i;
            }
            if (!any)
                return StandDown;
            return best >= 0 ? best : own;
        }

        /// <summary>(r64) The [sweep] line's replacement count: the replacements that went (<paramref name="sent"/>) and the ones asked
        /// (<paramref name="asked"/>, the day's bound counts these). r63 night B printed "4 replacement(s)" for 2 that went.</summary>
        public static string ReplacementText(int sent, int asked) =>
            asked > sent ? $"{sent} replacement(s) ({asked} asked)" : $"{sent} replacement(s)";

        /// <summary>(r57) The city's trip times (memory only, the system forgets them at a load: another city): the guests' trip days (the
        /// last GuestDaysKept finished days and today's latest totals) and the patrol's last PatrolTripsKept called-in trips.</summary>
        public sealed class TripMemory
        {
            private int m_TodayKey = int.MinValue, m_TodayTrips;
            private double m_TodayHours;
            private readonly int[] m_DayTrips = new int[GuestDaysKept];
            private readonly double[] m_DayHours = new double[GuestDaysKept];
            private int m_Days, m_NextDay;
            private readonly double[] m_Patrol = new double[PatrolTripsKept];
            private int m_PatrolN, m_NextPatrol, m_PatrolLost, m_PatrolLate;

            /// <summary>Today's guest totals so far (cumulative; the latest call replaces the earlier). A new <paramref name="dayKey"/> files
            /// the day before as finished.</summary>
            public void NoteGuests(int dayKey, int trips, double cappedHours)
            {
                if (dayKey != m_TodayKey)
                {
                    if (m_TodayKey != int.MinValue && m_TodayTrips > 0)
                    {
                        m_DayTrips[m_NextDay] = m_TodayTrips;
                        m_DayHours[m_NextDay] = m_TodayHours;
                        m_NextDay = (m_NextDay + 1) % GuestDaysKept;
                        m_Days = Math.Min(GuestDaysKept, m_Days + 1);
                    }
                    m_TodayKey = dayKey;
                }
                m_TodayTrips = Math.Max(0, trips);
                m_TodayHours = cappedHours >= 0.0 && !double.IsInfinity(cappedHours) ? cappedHours : 0.0;
            }

            /// <summary>One called-in patrol trip (PatrolTripSample). A bad sample is ignored.</summary>
            public void NotePatrol(double sampleHours)
            {
                if (!(sampleHours >= 0.0) || double.IsInfinity(sampleHours))
                    return;
                m_Patrol[m_NextPatrol] = sampleHours;
                m_NextPatrol = (m_NextPatrol + 1) % PatrolTripsKept;
                m_PatrolN = Math.Min(PatrolTripsKept, m_PatrolN + 1);
            }

            /// <summary>(r60) A called-in trip that left home and never reached its target. Counted for the log only: it never enters the
            /// allowance.</summary>
            public void NotePatrolLost() => m_PatrolLost++;

            /// <summary>Called-in trips lost since the load (log only).</summary>
            public int PatrolLost => m_PatrolLost;

            /// <summary>(r64) A called-in trip that reached its target but stood in line after the plan's ready time (InTime). Counted for
            /// the log only: it never enters the allowance (r63: two such trips raised it 3.81 -> 4.70 -> 5.79 h).</summary>
            public void NotePatrolLate() => m_PatrolLate++;

            /// <summary>(r64) Called-in trips late since the load (log only).</summary>
            public int PatrolLate => m_PatrolLate;

            /// <summary>The guests' arrived trips pooled (finished days kept and today).</summary>
            public int GuestTrips
            {
                get
                {
                    int n = m_TodayTrips;
                    for (int i = 0; i < m_Days; i++)
                        n += m_DayTrips[i];
                    return n;
                }
            }

            /// <summary>The guests' mean door-to-arrival time (h), NaN under MinTripsMeasured trips.</summary>
            public double GuestMeanHours
            {
                get
                {
                    int n = GuestTrips;
                    if (n < MinTripsMeasured)
                        return double.NaN;
                    double h = m_TodayHours;
                    for (int i = 0; i < m_Days; i++)
                        h += m_DayHours[i];
                    return h / n;
                }
            }

            /// <summary>The patrol's own trips kept.</summary>
            public int PatrolTrips => m_PatrolN;

            /// <summary>The slowest patrol trip kept (h), NaN with none.</summary>
            public double PatrolSlowestHours
            {
                get
                {
                    double s = double.NaN;
                    for (int i = 0; i < m_PatrolN; i++)
                        if (double.IsNaN(s) || m_Patrol[i] > s)
                            s = m_Patrol[i];
                    return s;
                }
            }

            /// <summary>TripAllowance from the memory.</summary>
            public double AllowanceHours => TripAllowance(GuestMeanHours, PatrolSlowestHours);

            /// <summary>The allowance and where it came from, for the [call] line.</summary>
            public string Text()
            {
                double g = GuestMeanHours, p = PatrolSlowestHours, a = AllowanceHours;
                string gs = double.IsNaN(g) ? $"guests {GuestTrips} trips (under {MinTripsMeasured})" : $"guests {g.ToString("0.00", Inv)} h x {TripMargin.ToString("0.##", Inv)} over {GuestTrips} trips";
                string ps = double.IsNaN(p) ? "patrol none in time" : $"patrol slowest in time {p.ToString("0.00", Inv)} h of {PatrolTrips}";
                if (m_PatrolLate > 0 || m_PatrolLost > 0)
                    ps += $", {m_PatrolLate} late, {m_PatrolLost} lost (not counted)";
                string why = double.IsNaN(g) && double.IsNaN(p) ? "nothing measured: the cap" : a <= TripFloorHours ? "the floor" : a >= TripCapHours ? "the cap" : "measured";
                return $"trip allowance {a.ToString("0.00", Inv)} h ({why}; {gs}; {ps}; floor {TripFloorHours.ToString("0.##", Inv)}, cap {TripCapHours.ToString("0.##", Inv)})";
            }

            /// <summary>(r106) Something of this city is measured: the guests' mean (MinTripsMeasured trips or more) or a patrol trip in
            /// time. The memory is forgotten at a load, so false means "nothing measured since the load".</summary>
            public bool Measured => !double.IsNaN(GuestMeanHours) || !double.IsNaN(PatrolSlowestHours);

            /// <summary>(r106) The allowance the call plans with: PlanAllowance (AllowanceHours once measured, else the floor).</summary>
            public double PlanHours => PlanAllowance(Measured, AllowanceHours);

            /// <summary>(r106) The [call] line's allowance text: Text() once measured; else the floor and why it is not the cap.</summary>
            public string PlanText()
            {
                if (Measured)
                    return Text();
                string t = Text();
                int i = t.IndexOf("(nothing measured: the cap; ", StringComparison.Ordinal);
                string rest = i >= 0 ? t.Substring(i + "(nothing measured: the cap; ".Length) : t;
                return $"trip allowance {PlanHours.ToString("0.00", Inv)} h (nothing measured since the load: the floor, not the cap " +
                       $"{TripCapHours.ToString("0.##", Inv)} h, which plans the call hours early; planned again at the first measurement before " +
                       $"the call; {rest}";
            }

            private static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;
        }

        /// <summary>(r57) Hours from <paramref name="nowHour"/> to the end of a shift that ends at <paramref name="endOfDay"/> (a fraction of
        /// the day, vanilla WorkerSystem.GetTimeToWork's y), 0..24. NaN for a bad input.</summary>
        public static double HoursToShiftEnd(double endOfDay, double nowHour)
        {
            if (!(endOfDay >= 0.0 && endOfDay <= 1.0) || !(nowHour >= 0.0) || double.IsInfinity(nowHour))
                return double.NaN;
            double d = endOfDay - nowHour / 24.0;
            d -= Math.Floor(d);
            return d * 24.0;
        }

        /// <summary>(r57) The earliest end of vanilla's day shift (game hour): WorkerSystem.GetTimeToWork's end, m_WorkDayEnd plus the
        /// citizen's offset (GetWorkOffset: -10922..10922 of 262,144 frames, about +-1 h), rounded to the hour (Mathf.RoundToInt: to even),
        /// at the lowest offset (1.7.0f1 WorkerSystem.cs:365-424; m_WorkDayEnd 0.6833 gives 15:00). NaN for a bad value.</summary>
        public static double EarliestDayShiftEndHour(float workDayEnd)
        {
            if (!(workDayEnd > 0f && workDayEnd < 1f))
                return double.NaN;
            float lo = workDayEnd + -10922f / 262144f;
            double h = Math.Round(24f * lo, MidpointRounding.ToEven);
            return ((h % 24.0) + 24.0) % 24.0;
        }

        /// <summary>(r57) The roster's hour: the call for the trips (<paramref name="tripCallHour"/>, CallHourFor), but no later than
        /// ShiftEndMarginHours before the day shift's earliest end (<paramref name="dayShiftEndHour"/>) when the area closes after it, so a
        /// night close's roster finds today's whole day shift on duty (r56: the 17:36 call found 0-1 of 30; the same carrier's day-close
        /// call at 14:11 in the hub-shots log found 8 of 52). Never earlier than MaxWalkCallLeadHours before the closing. NaN shift end: the
        /// trip call.</summary>
        public static double RosterCallHour(double closeHour, double tripCallHour, double dayShiftEndHour)
        {
            if (double.IsNaN(dayShiftEndHour) || double.IsInfinity(dayShiftEndHour) || !(closeHour > dayShiftEndHour))
                return tripCallHour;
            double day = dayShiftEndHour - ShiftEndMarginHours;
            if (day >= tripCallHour)
                return tripCallHour;
            return Math.Max(closeHour - MaxWalkCallLeadHours, day);
        }

        // ================================================================ r104: the walker roster
        // r85 night 01-03, r100 nights A 01-04 and B 01-03: callers from home 1.3-1.6 km from their target, 5.9-7.0 h on foot by the
        // forecast (7.4-8.8 h at the walk factor 1.25), were called at 14:48-14:50: the roster came at 14:45 (RosterCallHour, before the day
        // shift's earliest end), while their own walk calls (CallerCallHour) wanted 13:00-13:54. Of those roster callers, two on r85, three
        // on r100 A and one on r100 B were still walking at their last useful boarding. CallHourFor already lets a walk call come at the walk cap
        // (MaxWalkCallLeadHours before the closing: 13:00 for 21:00); only the roster held it later. LiftBatch PS104-NIGHT replays the nights.

        /// <summary>(r104) The walker roster (game hour): the roster runs no later than this, so a caller from home can walk from then.
        /// 13:00 = the 21:00 night close less MaxWalkCallLeadHours, the earliest call any walk gets (CallHourFor's cap).</summary>
        public const double WalkerRosterHour = 13.0;

        /// <summary>(r104) The walker roster for a closing at <paramref name="closeHour"/>: WalkerRosterHour, never earlier than the walk cap
        /// (MaxWalkCallLeadHours before the closing) and never later than the latest call (CallLeadHours before it). 13:00 for 21:00 and
        /// for 16:30. NaN for a bad closing.</summary>
        public static double WalkerRosterHourOf(double closeHour)
        {
            if (!(closeHour > 0.0) || double.IsInfinity(closeHour))
                return double.NaN;
            return Math.Max(closeHour - MaxWalkCallLeadHours, Math.Min(WalkerRosterHour, closeHour - CallLeadHours));
        }

        /// <summary>(r104) The hour the area's roster runs: the r57 roster (<paramref name="r57Roster"/>, RosterCallHour: the trips' call,
        /// before the day shift's earliest end on a later closing), but no later than the walker roster (WalkerRosterHourOf). Only the
        /// callers' own walk calls read this hour (CallerCallHour, a car caller too: r83). The pick rules keep the r57 roster: PredictedLate
        /// reads from it (the same callers, standbys and open slots), and the on-duty sends (DutyDueHour) and an open slot's call are never
        /// before it. A bad closing: the r57 roster.</summary>
        public static double RosterHour(double closeHour, double r57Roster)
        {
            double r57 = r57Roster;
            double walkers = WalkerRosterHourOf(closeHour);
            if (double.IsNaN(walkers))
                return r57;
            return double.IsNaN(r57) || double.IsInfinity(r57) ? walkers : Math.Min(r57, walkers);
        }

        /// <summary>(r57) An on-duty pick's send hour: its lift's own call for an on-duty trip (<paramref name="dutyDueHour"/>), but
        /// ShiftEndMarginHours before its own shift ends when that comes first (<paramref name="shiftEndHour"/>; NaN: unknown, it goes at
        /// the area's call), never before the area's call (<paramref name="callHour"/>). It stays: it never goes home first.</summary>
        public static double DutyDueHour(double callHour, double dutyDueHour, double shiftEndHour)
        {
            if (double.IsNaN(shiftEndHour) || double.IsInfinity(shiftEndHour))
                return callHour;
            double due = double.IsNaN(dutyDueHour) ? callHour : Math.Min(dutyDueHour, shiftEndHour - ShiftEndMarginHours);
            return Math.Max(callHour, due);
        }

        /// <summary>(r57) A called-in pick still at home, never seen away, StuckHomeHours or more after its call (<paramref name="sentAt"/>,
        /// wrap-safe frames).</summary>
        public static bool StuckAtHome(bool atHome, bool everLeft, uint sentAt, uint now) =>
            atHome && !everLeft && SkiLiftDayRules.AtOrAfter(now, sentAt + Frames(StuckHomeHours));

        /// <summary>(r57) The frame of a called-in pick's one check on its way: BehindCheckShare of its allowance after its call.</summary>
        public static uint BehindCheckAt(uint sentAt, double allowanceHours) => sentAt + Frames(BehindCheckShare * allowanceHours);

        /// <summary>(r57) Clearly behind: at the allowance's mean pace (<paramref name="homeM"/> in <paramref name="allowanceHours"/>, waits
        /// included) the rest of the way (<paramref name="leftM"/>, the straight distance now) and the move to the line
        /// (<paramref name="moveFrames"/>) end at or after <paramref name="lastBoard"/>. False for a bad distance.</summary>
        public static bool ClearlyBehind(uint now, uint lastBoard, uint moveFrames, double allowanceHours, float leftM, float homeM)
        {
            if (!(homeM > 0f) || float.IsInfinity(homeM) || !(leftM >= 0f) || float.IsInfinity(leftM) || !(allowanceHours > 0.0))
                return false;
            uint rest = Frames(allowanceHours * (leftM / (double)homeM));
            return SkiLiftDayRules.AtOrAfter(now + rest + moveFrames, lastBoard);
        }

        // ================================================================ the caller's own trip (r71)

        /// <summary>(r71) A walk's route against the straight home-to-target distance: an assumption, not measured on a road graph. The
        /// r68 / r66 arrivals on foot read 1.43 (306 m in 1.16 h) and 1.49 (810 m on foot and transit in 3.97 h) from the straight distance
        /// less InterceptRadiusM at 304 m a game hour; city road nets run about 1.2-1.4.</summary>
        public const double WalkDetour = 1.4;

        /// <summary>(r71) A called-in trip without a car (h): on foot along WalkDetour x the straight distance (less the intercept radius:
        /// the take is within it) at the vanilla walk, 304 m a game hour (WalkHours: HumanPrefab.cs:14 + :43, 6 km/h = 1.67 m/s;
        /// HumanMoveSystem.cs:343 + :767, 4/15 s of movement per 16-frame update = 1/60 s a frame; TimeSystem.cs:18, 262,144 frames a day,
        /// so 182 s of movement a game hour; 1.7.0f1). Transit is not modeled: r68 carless trips with transit legs took about as long as
        /// the walk (810 m 3.97 h, 1,609 m 5.01 h). NaN for a bad distance.</summary>
        public static double CarlessTripHours(float homeM)
        {
            if (!(homeM >= 0f) || float.IsInfinity(homeM))
                return double.NaN;
            float path = (float)(Math.Max(0f, homeM - SkiLiftDayRules.InterceptRadiusM) * WalkDetour);
            return WalkHours(path);
        }

        /// <summary>(r71) The trip a called-in caller is planned with (h): with a car (its household has a free car for vanilla's reservation,
        /// or it keeps one) the day's measured allowance (<paramref name="allowanceHours"/>, TripAllowance: the guests' trips, mostly by car
        /// and bus); without, the longer of the allowance and the walk (CarlessTripHours). r68 night A: nine carless callers 1.4-1.7 km away
        /// were sent with 2.60 h, walked about 5 h and never reached a lift. NaN distance: the allowance.</summary>
        public static double CallerTripHours(bool hasCar, float homeM, double allowanceHours)
        {
            double walk = CarlessTripHours(homeM);
            return hasCar || double.IsNaN(walk) ? allowanceHours : Math.Max(allowanceHours, walk);
        }

        /// <summary>(r75) The farthest a caller's car may stand from its home (m, straight) to plan the caller with a car. A trip from home
        /// with a kept car starts at that car's parked lane (TripNeededSystem.cs:1169-1188 1.7.0f1: m_ParkingTarget is the ParkedCar's
        /// lane, and only a ParkedCar adds the car's methods), so a car parked away from home is a walk to the car first. r73 night 1 and
        /// night 2: the "car kept" callers 816-882 m away drove (0.89-2.09 h), the five 1,411-1,648 m away walked (one Lost after 3.48 h,
        /// two reached their car only after a long walk: 4.13 h and 1.89 h on a 1.69 h allowance). The log did not show where those cars
        /// stood (unverified: the [patroller] line now names it). 150 m: a car on the home's lot or its street.</summary>
        public const float CarNearHomeM = 150f;

        /// <summary>(r75) The caller's car counts for its plan: parked (a ParkedCar: a moving or missing car adds no car methods) and at
        /// most CarNearHomeM from its home. A bad distance does not count.</summary>
        public static bool CarCounts(bool parked, float carFromHomeM) =>
            parked && carFromHomeM >= 0f && carFromHomeM <= CarNearHomeM;

        // ================================================================ r79: closed since the call, the caller's real mode

        /// <summary>(r79) A trail the sweep counts as open now: the carrier lists it at its top (<paramref name="listedAtTop"/>: the player's
        /// Close and a hazard, HazardRules.TakesSkiers), its snow holds it open (<paramref name="snowOpen"/>: SkiTrail TrailRules.FlagOpen, the
        /// bit the trail signs read, TrailSignRules.ShowsClosed; a run with no SkiTrail: true) and its hill is open (<paramref name="hillOpen"/>:
        /// LiftClosedRule's published state, no counted run for one game hour).</summary>
        public static bool TrailOpenNow(bool listedAtTop, bool snowOpen, bool hillOpen) => listedAtTop && snowOpen && hillOpen;

        /// <summary>(r79) A trail's state at the summary: an unswept or claimed trail that is not open now (TrailOpenNow) closed since the
        /// call. A swept or closed one stays.</summary>
        public static PatrolTrailState SummaryState(PatrolTrailState state, bool openNow) =>
            (state == PatrolTrailState.Unswept || state == PatrolTrailState.Claimed) && !openNow ? PatrolTrailState.Closed : state;

        /// <summary>(r79) The ledger's sweep flag (0 = no chirp, SkiChirpRules.SweepFlag's numbers: 1 every open trail swept, 2 some not):
        /// none when the hill closed since the call (r77 night 4: a Partial chirp on a day with no open run; an all-clear for a closed hill
        /// reads wrong too), else the count's. Mirrors SkiChirpRules.SweepFlag, which this pure file cannot reference.</summary>
        public static int SweepFlagAfter(int swept, int open, bool hillClosedSinceCall) =>
            hillClosedSinceCall || swept <= 0 || open <= 0 ? 0 : swept >= open ? 1 : 2;

        /// <summary>(r79) The caller's own path drives: one of its elements is a car lane or a parking lane (<paramref name="carOrParking"/>
        /// elements of <paramref name="elements"/>). A walk or transit path holds pedestrian, connection and route elements only; a taxi
        /// counts as driving (as fast as the car). Null while the path is not known yet (no element).</summary>
        public static bool? PathDrives(int elements, int carOrParking) => elements <= 0 ? (bool?)null : carOrParking > 0;

        /// <summary>(r79) A caller planned with a car (<paramref name="plannedWithCar"/>: CarCounts at the pick, not planned on foot) whose
        /// own path does not drive (PathDrives false) is planned again on foot.</summary>
        public static bool ReplanOnFoot(bool plannedWithCar, bool? pathDrives) => plannedWithCar && pathDrives == false;

        // ================================================================ r81: the mode on the way, every replacement ask answered

        /// <summary>(r81) A car-planned caller's mode on its way after a departure path that drove. InCar: in a car or a taxi now or seen in
        /// one before (the plan holds, its last walk included). Transit: on a vehicle that is no car or taxi (a bus, a train, a bicycle).
        /// PathNoCar: walking on a path whose elements ahead hold no car or parking lane (vanilla planned it again without the car).
        /// OnTheWay: walking to its car. Unknown: no path to read (pending, obsolete, ended).</summary>
        public enum ModeNow : byte { Unknown = 0, InCar = 1, Transit = 2, PathNoCar = 3, OnTheWay = 4 }

        /// <summary>(r81, 678511:5 on the r80 night 2: its departure path held 137 of 212 elements on car or parking lanes, the trip went
        /// walk and transit, lost at 4.62 of 2.21 h) The mode now. Vanilla 1.7.0f1: a resident re-plans from where it stands
        /// (ResidentAISystem.FindNewPath, origin CurrentLocation) when its path turns obsolete (the car's parking space reached with the car
        /// no longer parked, ResidentAISystem.cs:3061-3081; a lane of the path gone, HumanNavigationSystem.cs:621-660; a transport wait run
        /// out, ResidentAISystem.cs:1630-1646), and adds the car's methods only while the car stands parked (ResidentAISystem.cs:3303-3313);
        /// the citizen's weights then may pick a walk or transit path.</summary>
        public static ModeNow ModeOnTheWay(bool seenInCar, bool onVehicle, bool carOrTaxi, bool pathPending, int elementsAhead, int carLanesAhead)
        {
            if (seenInCar || (onVehicle && carOrTaxi))
                return ModeNow.InCar;
            if (onVehicle)
                return ModeNow.Transit;
            if (pathPending || elementsAhead <= 0)
                return ModeNow.Unknown;
            return carLanesAhead > 0 ? ModeNow.OnTheWay : ModeNow.PathNoCar;
        }

        /// <summary>(r81) A caller planned with its car whose mode on the way is no longer its car's (Transit, PathNoCar) is planned again
        /// on foot and a replacement is asked at once (the replacement's own [replace] line says when it is not needed).</summary>
        public static bool ReplanOnTheWay(bool plannedWithCar, bool alreadyReplanned, ModeNow mode) =>
            plannedWithCar && !alreadyReplanned && (mode == ModeNow.Transit || mode == ModeNow.PathNoCar);

        /// <summary>(r81, 689747:5 on the r80 night 2: "[mode] ... a replacement is asked" and no [replace] line: a standby, refused without
        /// a line) Why a replacement ask is not queued. None: queued (its send writes the [replace] line; PickReplacement names the cover
        /// when the lift no longer needs it). AlreadyAsked: the first ask's line stands. Every other value writes one [replace] line at the ask.</summary>
        public enum ReplaceSkip : byte { None = 0, NoArea = 1, DayOver = 2, AlreadyAsked = 3, IsReplacement = 4, Standby = 5, Cap = 6 }

        /// <summary>(r81) The ask's answer, in the r57 / r64 order: no area, its day summarized or skipped, one asked already, the caller
        /// replaces another, a standby (the over-call itself), the day's cap (<paramref name="asked"/> of <paramref name="jobs"/>).</summary>
        public static ReplaceSkip ReplaceSkipOf(bool hasArea, bool dayOver, bool replaced, bool replaces, bool standby, int asked, int jobs)
        {
            if (!hasArea)
                return ReplaceSkip.NoArea;
            if (dayOver)
                return ReplaceSkip.DayOver;
            if (replaced)
                return ReplaceSkip.AlreadyAsked;
            if (replaces)
                return ReplaceSkip.IsReplacement;
            if (standby)
                return ReplaceSkip.Standby;
            if (asked >= jobs)
                return ReplaceSkip.Cap;
            return ReplaceSkip.None;
        }

        /// <summary>(r81) The [replace] line's answer for a skipped ask (empty for None and AlreadyAsked): <paramref name="coveredByOthers"/>
        /// patrollers other than the caller cover its lift (in line, swept, or on duty on their way) of <paramref name="planned"/>.</summary>
        public static string ReplaceSkipText(ReplaceSkip skip, int coveredByOthers, int planned, int asked, int jobs)
        {
            switch (skip)
            {
                case ReplaceSkip.NoArea: return "not replaced: its ski area has no patrol day now";
                case ReplaceSkip.DayOver: return "not replaced: the area's sweep day is over or skipped";
                case ReplaceSkip.IsReplacement: return $"not replaced: it is itself a replacement, the lift covered by {coveredByOthers} of {planned} planned";
                case ReplaceSkip.Standby: return $"not needed: a standby is the over-call itself, the lift covered by {coveredByOthers} of {planned} planned";
                case ReplaceSkip.Cap: return $"not replaced: {asked} of {jobs} replacements asked today";
                default: return "";
            }
        }

        // ================================================================ r83: the call for the slowest plausible mode, the car at the send, the driver
        //
        // r82 night 2 (01-03, 3 of 6 swept): the roster at 14:45 planned five of Lift 4's six callers from home "with a household car" at the
        // measured allowance (2.10 h) and called them at 17:36-17:39. At the send two had no car any more (710501:1 none, 879635:1 not kept)
        // and walked 5.43 / 5.77 h, past the last useful boarding 22:40; three more were no longer free at 17:36; nobody at home could still
        // make it on foot. A car seen at the roster is no promise: a household member takes it, vanilla's reservation may not keep it, a
        // kept car's path may walk (r79, r81). A real patrol dispatcher calls the crew early enough that a member without a ride still
        // makes it, and checks the ride when the call goes out.

        /// <summary>(r83) The trip a caller from home is CALLED for: its slowest plausible mode, on foot (CarlessTripHours, never shorter
        /// than the allowance <paramref name="allowanceHours"/>), whatever its car promises. The pick and its rank keep its plausible trip
        /// (CallerTripHours: the allowance with a car); only the hour it is called moves earlier. A caller who drives after all stands in
        /// line early (hidden, as an on-duty pick does from its shift end). NaN distance: the allowance.</summary>
        public static double CallerCallTripHours(float homeM, double allowanceHours) => CallerTripHours(false, homeM, allowanceHours);

        /// <summary>(r86) CallerCallTripHours with the walk forecast scaled by <paramref name="walkFactor"/> (WalkMemory.Factor): the longer of
        /// the allowance and WalkFactor x the walk. A bad factor counts as 1. NaN distance: the allowance.</summary>
        public static double CallerCallTripHours(float homeM, double allowanceHours, double walkFactor)
        {
            double walk = CarlessTripHours(homeM) * SafeWalkFactor(walkFactor);
            return double.IsNaN(walk) ? allowanceHours : Math.Max(allowanceHours, walk);
        }

        // ================================================================ the walk forecast (r86)
        // r86 (the r85 check, night 01-03): two callers from home 1,344-1,345 m away were sent on foot with the walk forecast 5.91-5.92 h
        // (CarlessTripHours) and were still out, farther from their target than their home, at their last useful boarding 6.29-6.31 h
        // later. The same night two walkers with transit legs took 0.54-0.61 x their forecast and one walker 1.25 x. The forecast is one
        // assumption (WalkDetour at the vanilla walk); vanilla's pedestrian path and its transit legs make the real trip shorter or much
        // longer. The CALL now plans each walk with this city's slowest measured ratio (WalkMemory: called-in trips without a car, an
        // arrival as it took, a lost trip as a lower bound), TripMargin before WalkMinSamples are kept. The pick and its rank keep the plain
        // forecast (PredictedLate, CallerRank): the scale only calls earlier, it never rules a caller out.

        /// <summary>(r86) The walk factor before WalkMinSamples trips are measured: TripMargin, the margin the allowance carries over the
        /// guests' mean trip.</summary>
        public const double WalkFactorDefault = TripMargin;

        /// <summary>(r86) The walk factor's bounds. Below 1 the call would be later than the plain walk (transit may be faster, but a caller
        /// gets no transit promise). 1.6: above the slowest trips seen against their forecast (r85 an arrival at 1.25, r80 one lost at 1.42 or
        /// more, r82 one lost at 1.16 or more). The call stays bounded by MaxWalkCallLeadHours before the closing and by
        /// the area's roster.</summary>
        public const double WalkFactorMin = 1.0, WalkFactorCap = 1.6;

        /// <summary>(r86) On-foot trips kept (the last ones), and the fewest that set the factor (fewer: WalkFactorDefault).</summary>
        public const int WalkTripsKept = 12, WalkMinSamples = 3;

        /// <summary>(r86) A trip whose walk forecast is shorter than this is no sample: near the target the take radius and the move
        /// dominate the ratio.</summary>
        public const double WalkMinForecastHours = 1.0;

        private static double SafeWalkFactor(double f) => f > 0.0 && !double.IsInfinity(f) ? f : 1.0;

        /// <summary>(r86) A trip's ratio to its walk forecast: <paramref name="outHours"/> (call to the target) / CarlessTripHours. NaN when the
        /// forecast is under WalkMinForecastHours or an input is bad.</summary>
        public static double WalkRatio(double outHours, float homeM)
        {
            double f = CarlessTripHours(homeM);
            if (!(f >= WalkMinForecastHours) || !(outHours > 0.0) || double.IsInfinity(outHours))
                return double.NaN;
            return outHours / f;
        }

        /// <summary>(r86) The walk factor from <paramref name="samples"/> kept trips and their slowest ratio: WalkFactorDefault under
        /// WalkMinSamples (or a bad ratio), else that ratio within WalkFactorMin..WalkFactorCap.</summary>
        public static double WalkFactorOf(int samples, double slowestRatio)
        {
            if (samples < WalkMinSamples || double.IsNaN(slowestRatio) || double.IsInfinity(slowestRatio))
                return WalkFactorDefault;
            return Math.Min(WalkFactorCap, Math.Max(WalkFactorMin, slowestRatio));
        }

        /// <summary>(r86) The city's on-foot trips (memory only, the system forgets them at a load: another city): the last WalkTripsKept
        /// called-in trips planned on foot, each as its ratio to the walk forecast (WalkRatio). A trip lost on its way counts as a lower
        /// bound (it was out that long and never arrived).</summary>
        public sealed class WalkMemory
        {
            private readonly double[] m_Ratio = new double[WalkTripsKept];
            private readonly bool[] m_Lost = new bool[WalkTripsKept];
            private int m_N, m_Next;

            /// <summary>One trip: <paramref name="outHours"/> from its call to its target (an arrival), or to its loss (<paramref name="lost"/>).
            /// False when it is no sample (WalkRatio NaN).</summary>
            public bool Note(double outHours, float homeM, bool lost)
            {
                double r = WalkRatio(outHours, homeM);
                if (double.IsNaN(r))
                    return false;
                m_Ratio[m_Next] = r;
                m_Lost[m_Next] = lost;
                m_Next = (m_Next + 1) % WalkTripsKept;
                m_N = Math.Min(WalkTripsKept, m_N + 1);
                return true;
            }

            public int Samples => m_N;

            public int LostSamples
            {
                get
                {
                    int n = 0;
                    for (int i = 0; i < m_N; i++)
                        if (m_Lost[i])
                            n++;
                    return n;
                }
            }

            /// <summary>The slowest ratio kept (NaN with none).</summary>
            public double SlowestRatio
            {
                get
                {
                    double s = double.NaN;
                    for (int i = 0; i < m_N; i++)
                        if (double.IsNaN(s) || m_Ratio[i] > s)
                            s = m_Ratio[i];
                    return s;
                }
            }

            /// <summary>WalkFactorOf from the memory.</summary>
            public double Factor => WalkFactorOf(m_N, SlowestRatio);

            /// <summary>The factor and where it came from, for the [call] line.</summary>
            public string Text()
            {
                double s = SlowestRatio, f = Factor;
                string why = m_N < WalkMinSamples ? $"the default: {m_N} on-foot trip(s) measured, under {WalkMinSamples}"
                    : f >= WalkFactorCap ? "the cap" : f <= WalkFactorMin ? "the floor" : "measured";
                string kept = m_N == 0 ? "none kept"
                    : $"slowest {s.ToString("0.00", Inv)} x the forecast of {m_N} kept, {LostSamples} of them lost on the way (counted as at least that slow)";
                return $"walk forecast x {f.ToString("0.00", Inv)} for the call ({why}, {kept}, {WalkFactorMin.ToString("0.0#", Inv)}-{WalkFactorCap.ToString("0.0#", Inv)})";
            }

            private static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;
        }

        /// <summary>(r83) The hour a caller from home is called: the latest call that still puts it in line ReadySlackHours before
        /// <paramref name="lastBoardHour"/> after its walk (CallerCallTripHours) and the move of <paramref name="walkM"/> (CallHourFor, the
        /// r47 call when that is earlier), never before <paramref name="rosterHour"/> (the area's call). r82 night 2: 879635:1 (1,313 m, its
        /// car 58 m from home) 14:45 instead of 17:39; 710501:1 (1,240 m) 15:04 instead of 17:38.</summary>
        public static double CallerCallHour(double rosterHour, double closeHour, double longestRideHours, double lastBoardHour, float walkM,
                                            float homeM, double allowanceHours) =>
            CallerCallHour(rosterHour, closeHour, longestRideHours, lastBoardHour, walkM, homeM, allowanceHours, 1.0);

        /// <summary>(r86) CallerCallHour with the walk forecast scaled by <paramref name="walkFactor"/> (WalkMemory.Factor).</summary>
        public static double CallerCallHour(double rosterHour, double closeHour, double longestRideHours, double lastBoardHour, float walkM,
                                            float homeM, double allowanceHours, double walkFactor) =>
            Math.Max(rosterHour, CallHourFor(closeHour, longestRideHours, NeedHourOf(lastBoardHour, walkM, CallerCallTripHours(homeM, allowanceHours, walkFactor))));

        /// <summary>(r83) What the send does with a caller planned with its car, read after vanilla's reservation ran (AskCar, one pass
        /// earlier). Drive: it keeps a car and that car stands parked (TripNeededSystem.cs:1169-1188 1.7.0f1: only a kept ParkedCar adds the
        /// car's methods). Else its trip has no car (pedestrian, taxi and transit, :1128): OnFoot when its walk (CallerCallTripHours) still
        /// stands in line by its last useful boarding, StandIn when it does not (a free staff member who can still make it goes instead;
        /// none: it goes on foot anyway). A caller not planned with a car, or one that is itself a replacement: Drive (nothing to decide).</summary>
        public enum SendCar : byte { Drive = 0, OnFoot = 1, StandIn = 2 }

        public static SendCar SendCarOf(bool plannedWithCar, bool keepsCar, bool carParked, bool footInTime, bool isReplacement)
        {
            if (!plannedWithCar || (keepsCar && carParked))
                return SendCar.Drive;
            return footInTime || isReplacement ? SendCar.OnFoot : SendCar.StandIn;
        }

        /// <summary>(r83) A caller seen in its car (or a taxi) is checked once on its way at this share of its allowance after its call
        /// (DriverLate): TripMargin, the margin the allowance itself carries over the guests' mean trip. r82 night 2: 724763:1 drove 79 of 97
        /// path elements on car or parking lanes and was out 5.04 h of 2.10 h with no line at all (RecheckMode stops once a caller is seen
        /// in its car; ClearlyBehind measures the straight distance, which a car near its target never fails).</summary>
        public const double DriverLateShare = TripMargin;

        /// <summary>(r83) A driver late against its plan: seen in a car or taxi (<paramref name="seenInCar"/>), not at its target yet, and
        /// out DriverLateShare x its allowance (<paramref name="tripHours"/>) since its call (<paramref name="sentAt"/>, wrap-safe). Vanilla
        /// 1.7.0f1 can keep a driver out for hours: a parking space taken before it arrives marks the path obsolete and the car plans again
        /// from where it is (PersonalCarAISystem.cs:397-453, :384-388), a full lot near the target sends it to a far one and the walk from
        /// there goes at 304 m a game hour (FindNewPath :738-870, a pedestrian destination :763-769: the pathfinder picks the parking), a gridlock marks it Stuck
        /// (StuckMovingObjectSystem.cs:158) and the passenger gets out where the car stands (:290-307). False for a bad allowance.</summary>
        public static bool DriverLate(bool seenInCar, uint sentAt, double tripHours, uint now) =>
            seenInCar && tripHours > 0.0 && !double.IsInfinity(tripHours) && SkiLiftDayRules.AtOrAfter(now, sentAt + Frames(DriverLateShare * tripHours));

        /// <summary>(r83) What the driver is doing, for the [mode] and [patroller] lines (the watch reads it each pass): in its car
        /// (moving, or held by a blocker), out of it after the drive (the walk from its parking), or never seen in a car.</summary>
        public enum DriveNow : byte { NotSeen = 0, InCar = 1, InCarBlocked = 2, WalkFromCar = 3 }

        /// <summary>(r83) DriveNow from the reads: seen in a car before, in a car or taxi now, that car held by a blocker now.</summary>
        public static DriveNow DriveNowOf(bool seenInCar, bool inCarNow, bool blockedNow) =>
            inCarNow ? (blockedNow ? DriveNow.InCarBlocked : DriveNow.InCar) : seenInCar ? DriveNow.WalkFromCar : DriveNow.NotSeen;

        /// <summary>(r71) The caller is planned on foot: no car and a walk longer than the allowance. Its trip is not an allowance sample
        /// (the allowance plans the callers with a car; r63's ratchet came from samples longer than the trips they planned).</summary>
        public static bool PlannedOnFoot(bool hasCar, float homeM, double allowanceHours) =>
            !hasCar && CarlessTripHours(homeM) > allowanceHours;

        /// <summary>(r71) A caller predicted late: sent at <paramref name="earliestSendHour"/> (the roster, or now) with its own trip
        /// (<paramref name="tripHours"/>, CallerTripHours), it would stand in line only after the plan's ready time (NeedHourOf: LastBoard
        /// less ReadySlackHours, the move and the trip). Such a caller is not picked. False for a bad input.</summary>
        public static bool PredictedLate(double earliestSendHour, double lastBoardHour, float walkM, double tripHours)
        {
            double need = NeedHourOf(lastBoardHour, walkM, tripHours);
            return !double.IsNaN(need) && !double.IsNaN(earliestSendHour) && need < earliestSendHour - 1e-9;
        }

        /// <summary>(r71) A called-in candidate's rank (lower first): its planned trip in whole minutes (CallerTripHours), then its home's
        /// straight distance (m). Callers with a car and callers near enough to walk within the allowance tie on the allowance and go nearest
        /// first (r54's HomeRank); a long walk ranks after them. A bad trip or distance ranks last.</summary>
        public static uint CallerRank(double tripHours, float homeM)
        {
            if (!(tripHours >= 0.0) || double.IsInfinity(tripHours) || !(homeM >= 0f) || float.IsInfinity(homeM))
                return uint.MaxValue;
            uint minutes = (uint)Math.Min(4095.0, Math.Round(tripHours * 60.0));
            uint meters = (uint)Math.Min(1048575.0, Math.Round(homeM));
            return (minutes << 20) | meters;
        }

        /// <summary>(r57) A replacement sent now with a trip of <paramref name="tripHours"/> and the move to the line still stands in line
        /// before <paramref name="lastBoard"/> (TakePatroller refuses one at or after it).</summary>
        public static bool CanStillReach(uint now, double tripHours, uint moveFrames, uint lastBoard) =>
            !SkiLiftDayRules.AtOrAfter(now + Frames(tripHours) + moveFrames, lastBoard);

        /// <summary>(r54) The call hour with the walks: the r47 call (CallHourOf), or the earliest NeedHourOf of the planned lifts
        /// (<paramref name="earliestNeedHour"/>; NaN = none) when that is earlier, never earlier than MaxWalkCallLeadHours before the
        /// closing. A short walk keeps the r47 call, so the on-duty rules and a day close without a far line stay as they were.</summary>
        public static double CallHourFor(double closeHour, double longestRideHours, double earliestNeedHour)
        {
            double call = CallHourOf(closeHour, longestRideHours);
            if (double.IsNaN(earliestNeedHour) || double.IsInfinity(earliestNeedHour) || earliestNeedHour >= call)
                return call;
            return Math.Max(closeHour - MaxWalkCallLeadHours, earliestNeedHour);
        }

        /// <summary>(r54) A called-in candidate's rank: the straight distance (m) from its home to the carrier, rounded; nearest first
        /// (Roster's home list). A bad distance ranks last.</summary>
        public static uint HomeRank(float homeM) =>
            homeM >= 0f && homeM < 4.0e9f ? (uint)math.round(homeM) : uint.MaxValue;

        /// <summary>(r54) How a called patroller travels, as the watch saw it (bits; the per-patroller log line names them).</summary>
        [Flags]
        public enum TripMode : byte { None = 0, Home = 1, Walk = 2, Car = 4, Taxi = 8, Transit = 16, Bike = 32, Other = 64 }

        /// <summary>(r54) The modes seen, in words ("car, walk"; "not seen" for none).</summary>
        public static string ModeText(TripMode m)
        {
            if (m == TripMode.None)
                return "not seen";
            var parts = new List<string>(4);
            if ((m & TripMode.Home) != 0) parts.Add("at home");
            if ((m & TripMode.Walk) != 0) parts.Add("walk");
            if ((m & TripMode.Car) != 0) parts.Add("car");
            if ((m & TripMode.Taxi) != 0) parts.Add("taxi");
            if ((m & TripMode.Transit) != 0) parts.Add("transit");
            if ((m & TripMode.Bike) != 0) parts.Add("bike");
            if ((m & TripMode.Other) != 0) parts.Add("other vehicle");
            return string.Join(", ", parts);
        }

        /// <summary>(r54) The trip was dropped: a called patroller still at home, never seen away, with no trip queued (vanilla removes a
        /// trip whose path failed, TripNeededSystem), and its send at least 2 passes (128 frames) ago (<paramref name="passesSinceSend"/>).</summary>
        public static bool TripDropped(bool atHome, bool everLeft, int tripsQueued, int passesSinceSend) =>
            atHome && !everLeft && tripsQueued == 0 && passesSinceSend >= 2;

        /// <summary>Frames of a descent of <paramref name="lengthM"/> at the sweep pace (60 frames a second, the carrier's clock).</summary>
        public static uint DescentFrames(float lengthM) =>
            math.isfinite(lengthM) && lengthM > 0f ? (uint)math.ceil(lengthM / SweepSpeedMps * SkiLiftDayRules.FramesPerSecond) : 0u;

        // ================================================================ share

        /// <summary>The trail a patroller takes at a top: among the entries with state Unswept, the hardest band (higher first; a negative
        /// band = unrated reads as blue, 2), then the longest, then the lowest id. -1 when none. Lists of unequal length use the
        /// shortest.</summary>
        public static int NextTrail(IReadOnlyList<sbyte> bands, IReadOnlyList<float> lengths, IReadOnlyList<int> ids,
                                    IReadOnlyList<PatrolTrailState> states) => HandOutTrail(bands, lengths, ids, states, null);

        /// <summary>(r71) The trail a patroller takes at a top: among the entries with state Unswept, the one the fewest patrollers still
        /// coming to OTHER tops can reach (<paramref name="othersComing"/>, OthersComing: 0 = no other top with a patroller on its way offers
        /// it, so only this top's patrollers can sweep it), then NextTrail's order (the hardest band, the longest, the lowest id). r68 night C:
        /// the hardest-first handout gave First Time's only patroller the trail Lift 4's top also offers (68470), the one only First Time's
        /// top offers (65112) was never claimed, and Lift 4's 4th patroller found all 4 of its trails claimed. Null or a short
        /// <paramref name="othersComing"/> reads 0 (NextTrail). -1 when none.</summary>
        public static int HandOutTrail(IReadOnlyList<sbyte> bands, IReadOnlyList<float> lengths, IReadOnlyList<int> ids,
                                       IReadOnlyList<PatrolTrailState> states, IReadOnlyList<int> othersComing)
        {
            int n = Math.Min(Math.Min(bands?.Count ?? 0, lengths?.Count ?? 0), Math.Min(ids?.Count ?? 0, states?.Count ?? 0));
            int best = -1, bestOthers = 0;
            for (int i = 0; i < n; i++)
            {
                if (states[i] != PatrolTrailState.Unswept)
                    continue;
                int others = othersComing != null && i < othersComing.Count ? Math.Max(0, othersComing[i]) : 0;
                if (best < 0 || others < bestOthers ||
                    (others == bestOthers && Before(BandOf(bands[i]), lengths[i], ids[i], BandOf(bands[best]), lengths[best], ids[best])))
                {
                    best = i;
                    bestOthers = others;
                }
            }
            return best;
        }

        /// <summary>(r71) For each trail id at a top (<paramref name="trailIds"/>): the patrollers still coming to the other tops that offer
        /// it (HandOutTrail's key). <paramref name="topKeys"/>, <paramref name="trailsAtTop"/> and <paramref name="comingAtTop"/> describe
        /// the area's planned tops (a key per top, its trail ids, its patrollers still on their way: called and not lost, in line or riding
        /// up, no trail handed out yet); a top whose key is <paramref name="ownTop"/> is this top and never counts. Lists of unequal length
        /// use the shortest. <paramref name="result"/> is cleared first and gets one entry per trail id.</summary>
        public static void OthersComing(IReadOnlyList<int> trailIds, int ownTop, IReadOnlyList<int> topKeys,
                                        IReadOnlyList<IReadOnlyList<int>> trailsAtTop, IReadOnlyList<int> comingAtTop, List<int> result)
        {
            result.Clear();
            int n = trailIds?.Count ?? 0;
            int tops = Math.Min(topKeys?.Count ?? 0, Math.Min(trailsAtTop?.Count ?? 0, comingAtTop?.Count ?? 0));
            for (int i = 0; i < n; i++)
            {
                int c = 0;
                for (int k = 0; k < tops; k++)
                {
                    if (topKeys[k] == ownTop || comingAtTop[k] <= 0 || trailsAtTop[k] == null)
                        continue;
                    for (int j = 0; j < trailsAtTop[k].Count; j++)
                        if (trailsAtTop[k][j] == trailIds[i])
                        {
                            c += comingAtTop[k];
                            break;
                        }
                }
                result.Add(c);
            }
        }

        /// <summary>(r71) The plain descent's run when every open trail at a top is swept or claimed (index into the top's open runs):
        /// the run whose end leads to the lift whose top has the most trails left for nobody (<paramref name="spareAtBottomTop"/>: its
        /// open trails neither swept nor claimed, less the patrollers still coming to that top), so AnotherLap can send the patroller up
        /// there for one; ties: the lower index. 0 (the first open run, the r20 plain descent) when no run's lift has a spare trail.</summary>
        public static int DescentToward(IReadOnlyList<int> spareAtBottomTop)
        {
            int best = 0, bestSpare = 0;
            for (int i = 0; i < (spareAtBottomTop?.Count ?? 0); i++)
                if (spareAtBottomTop[i] > bestSpare)
                {
                    best = i;
                    bestSpare = spareAtBottomTop[i];
                }
            return best;
        }

        private static int BandOf(sbyte band) => band < 0 ? 2 : band;

        private static bool Before(int bandA, float lenA, int idA, int bandB, float lenB, int idB)
        {
            if (bandA != bandB)
                return bandA > bandB;
            float la = math.isfinite(lenA) ? lenA : 0f, lb = math.isfinite(lenB) ? lenB : 0f;
            if (la != lb)
                return la > lb;
            return idA < idB;
        }

        /// <summary>Up again at a trail's end: fewer than MaxTrailsPerPatroller swept, the lift at the bottom takes riders, its top has an
        /// unswept open trail, and the lap (<paramref name="lapFrames"/>: the ride up and the descent) ends by <paramref name="lapEnd"/>
        /// (the closing + LapEndHours, wrap-safe).</summary>
        public static bool AnotherLap(int sweptByThis, uint now, uint lapFrames, uint lapEnd, bool unsweptAtThatTop, bool liftTakesRiders) =>
            sweptByThis < MaxTrailsPerPatroller && liftTakesRiders && unsweptAtThatTop && (int)(lapEnd - (now + lapFrames)) >= 0;

        // ================================================================ the day

        /// <summary>The area's sweep phase at this hour: Before from ResetHour to <paramref name="callHour"/>, Call from it to the closing,
        /// Sweep from the closing through midnight to ResetHour (a sweep may run past midnight; the summary ends it, HardEndHours at the
        /// latest). NaN or a bad hour reads Before.</summary>
        public static PatrolPhase PhaseOf(double hour, double closeHour, double callHour)
        {
            if (!(hour >= 0.0) || !(closeHour > 0.0) || !(callHour > 0.0))
                return PatrolPhase.Before;
            if (hour >= ResetHour && hour < callHour)
                return PatrolPhase.Before;
            if (hour >= callHour && hour < closeHour)
                return PatrolPhase.Call;
            return PatrolPhase.Sweep;
        }

        /// <summary>The sweep is over: nobody is out any more, or the hard end passed.</summary>
        public static bool SweepOver(uint now, uint hardEnd, int patrollersOut) =>
            patrollersOut <= 0 || SkiLiftDayRules.AtOrAfter(now, hardEnd);

        /// <summary>(r86, the r85 check: a reload printed a [sweep] summary and a chirp for the chain it unloaded) The one line an area
        /// whose sweep had not ended writes at the unload (SkiPatrolSweepSystem.OnGamePreload), after "Patrol [sweep] area X: ". Names the
        /// trails swept so far of the day's trails and the patrollers still out. No summary and no chirp follow it.</summary>
        public static string UnloadSkipText(int swept, int trails, int stillOut) =>
            $"skipped: the save was unloaded before the sweep ended ({swept} of {trails} trails swept so far, {stillOut} patroller(s) still out, " +
            "no summary, no chirp)";

        // ================================================================ r106: the call after a load
        // r105 B (Corwen, bridgeR105lunch saved 12:34 on a night-run day, loaded 12:36): the first [call] said "closing 16:30" and "called
        // at 12:37: trip allowance 6.00 h (nothing measured: the cap)", 1 called of 6 picked, 5 slots "from home could not with 6.00 h";
        // the same area closed at 21:00 in Part A. The ski-day passes after a load run on a held score (the attractiveness first write waits
        // for the snow and the ratings: "SkiDays [area] ... waiting for its first score" until 12:37), and a held or missing score reads "no
        // night run" (SkiDaySystem: NightRunOpen = known && NightRunsCounted > 0). So the plan took 16:30; with the cap the trips' call came
        // at 09:30 (Lift 93941's need), the phase read Call at 12:37, and CallPlan froze the closing at 16:30 for the day. Main before r104
        // (4b75f8a2) did the same: its call was the r57 roster, 09:30 too (LiftBatch PS106-LOAD replays it).

        /// <summary>(r106) The area's call is neither planned nor made while its night-run state is not known (no ski-day pass on a known,
        /// released score since the load: SkiDaySystem.TryNightRunKnown). The closing (16:30 or 21:00) sets every hour of the plan, and a
        /// call freezes it for the day. An area already called keeps its closing.</summary>
        public static bool PlanHeld(bool called, bool nightKnown) => !called && !nightKnown;

        /// <summary>(r106) The allowance the call plans with: the measured one (TripAllowance) once anything is measured, else
        /// TripFloorHours. The memory is forgotten at a load and refills slowly after it (r105 B: 15 ski-day trips sent and 1 arrived from
        /// 12:35 to 14:07, 73 % of a day's sends go by 11:00), so waiting for a measurement after a midday load waits all day. Why the floor,
        /// not the cap: the floor gives the latest call of any allowance (CallHourFor, NeedHourOf), so a load never calls early; the cap
        /// (r57's "nothing measured" value) planned Corwen's 16:30 call at 09:30 and ruled every caller from home out after a midday load
        /// ("from home could not with 6.00 h"). Since r83 / r86 a caller from home is called for its walk x the walk factor whenever that is
        /// longer than the allowance (CallerCallTripHours), and since r104 a night close's roster is 13:00 whatever the allowance, so the
        /// cap's r57 reasons (a night roster while the day shift is on duty, callers walking in time) no longer need it.</summary>
        public static double PlanAllowance(bool measured, double measuredAllowance) => measured ? measuredAllowance : TripFloorHours;

        /// <summary>(r106) A plan made from nothing measured is made again once something is measured, until the call: the day's first
        /// measurement replaces the floor (a call it moves into the past goes at once).</summary>
        public static bool PlanAgain(bool plannedUnmeasured, bool measuredNow, bool called) => plannedUnmeasured && measuredNow && !called;

        /// <summary>(r106) The [call] line's note on why the call waited after the load: <paramref name="settlePasses"/> passes of the
        /// load settle (CallHeld) and <paramref name="nightPasses"/> passes without the night-run state, from <paramref name="from"/> to
        /// <paramref name="to"/> (clock text). "" when it did not wait. <paramref name="replanAt"/>: the clock of a plan made again at the
        /// first measurement ("" for none).</summary>
        public static string CallWaitText(int settlePasses, int nightPasses, string from, string to, string replanAt)
        {
            string s = "";
            if (nightPasses > 0)
                s += $" the call waited from {from} to {to} ({nightPasses} pass(es)) for the area's night-run state: no ski-day pass on a known, " +
                     "released score since the load, so its closing (16:30, or 21:00 with the night run) was not known;";
            if (settlePasses > 0)
                s += $" {settlePasses} pass(es) held while the load settled;";
            if (!string.IsNullOrEmpty(replanAt))
                s += $" planned again at {replanAt} at the first measurement;";
            return s;
        }

        /// <summary>Hours to simulation frames (a game hour is 262,144 / 24 frames), rounded down.</summary>
        public static uint Frames(double hours) => hours > 0.0 ? (uint)math.floor(hours * (262144.0 / 24.0)) : 0u;
    }
}
