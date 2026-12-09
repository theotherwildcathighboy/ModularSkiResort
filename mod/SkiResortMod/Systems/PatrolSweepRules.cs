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
//            given. At the trail's end AnotherLap sends the patroller up again while the lift at the bottom has an unswept open trail at its
//            top, within MaxTrailsPerPatroller and the lap cap. Trails nobody reached stay unswept (the share when trails outnumber the
//            sweep's laps: a lap on a long lift costs hours, so the share is the patrol's head count on most hills).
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

        /// <summary>(r54) The time allowed for the vanilla trip from home or the carrier to the walk target (h): CallLeadHours, the r47 lead
        /// that covered the trip from the carrier.</summary>
        public const double TripAllowanceHours = CallLeadHours;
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
        public static double NeedHourOf(double lastBoardHour, float walkM)
        {
            if (!(walkM >= 0f) || float.IsInfinity(walkM) || double.IsNaN(lastBoardHour))
                return double.NaN;
            return lastBoardHour - ReadySlackHours - MoveHours(walkM) - TripAllowanceHours;
        }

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
                                    IReadOnlyList<PatrolTrailState> states)
        {
            int n = Math.Min(Math.Min(bands?.Count ?? 0, lengths?.Count ?? 0), Math.Min(ids?.Count ?? 0, states?.Count ?? 0));
            int best = -1;
            for (int i = 0; i < n; i++)
            {
                if (states[i] != PatrolTrailState.Unswept)
                    continue;
                if (best < 0 || Before(BandOf(bands[i]), lengths[i], ids[i], BandOf(bands[best]), lengths[best], ids[best]))
                    best = i;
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

        /// <summary>Hours to simulation frames (a game hour is 262,144 / 24 frames), rounded down.</summary>
        public static uint Frames(double hours) => hours > 0.0 ? (uint)math.floor(hours * (262144.0 / 24.0)) : 0u;
    }
}
