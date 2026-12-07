// Pure rules of the ski patrol sweep at closing (1.1 T319, docs/research/1.1/R18-PATROL-REPORT.md, RESORT-LIFE-RESEARCH.md section 1).
// SkiPatrolSweepSystem applies them; the carrier side is SkiCarrierSystem.Patrol.cs; tests/LiftBatch PatrolSweepTests (PS-1..PS-9) pins them.
//   who      the patrol buildings carry no Workplace: their jobs ride on the area's carrier (the Welcome Sign or the carrier road lodge,
//            MountainJobsRules). "Patrollers" are attribution: of the carrier's staff ON DUTY at the call (at the workplace, TravelPurpose
//            Working, nothing else going on: OnDuty), the P with the lowest RankOf, P = the SignJobs of the area's live patrol buildings.
//   call     CallLeadHours before the area's closing (16:30, 21:00 with an open night run). The sweep is the vanilla clock-out plus one
//            vanilla trip (the spike verdict, report section 2): TravelPurpose Working removed (what WorkerSystem's shift-end job does) and one
//            TripNeeded to a building at the lift's base. Nothing else on the citizen is written: job, home and pay stay (Worker, household,
//            PayWageSystem reads Worker only).
//   spread   the patrollers go to the lifts whose tops offer open trails: one per such lift first (most trails first), the rest by the
//            largest trails / (patrollers + 1) (D'Hondt), never more patrollers than trails at a lift.
//   order    a patroller boards after the closing (BoardAt: closing + 1, and later by the longest ride of any other lift whose top offers the
//            same trails, so no skier from another lift reaches that top after it) and skis at SweepSpeedMps, never faster than the slowest
//            skier (LiftBatch PS-SPEED): no skier is behind the sweep on its trail.
//   share    at a top, NextTrail gives the hardest unswept open trail (band, then length, then id); a claimed, swept or closed trail is never
//            given. At the trail's end AnotherLap sends the patroller up again while the lift at the bottom has an unswept open trail at its
//            top, within MaxTrailsPerPatroller and the sweep window. Trails nobody reached stay unswept (the share when trails outnumber the
//            sweep's laps).
// Nothing here is saved. Pure file: System, System.Collections.Generic and Unity.Mathematics only.

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>A trail's sweep state for the day (memory only).</summary>
    public enum PatrolTrailState : byte { Unswept = 0, Claimed = 1, Swept = 2, Closed = 3 }

    /// <summary>Where an area's day stands for the sweep.</summary>
    public enum PatrolPhase : byte { Before = 0, Call = 1, Sweep = 2, Done = 3 }

    public static class PatrolSweepRules
    {
        /// <summary>The call goes out this long before the area's closing (h): time for the walk from the carrier to the lift.</summary>
        public const double CallLeadHours = 0.5;
        /// <summary>A patroller not on a chair by the closing + this (h) leaves custody (the lift held or closed for riders).</summary>
        public const double BoardWindowHours = 1.0;
        /// <summary>No new lap after the closing + this (h); trails not reached by then stay unswept.</summary>
        public const double SweepWindowHours = 2.0;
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
        }

        /// <summary>On duty at the carrier now and free: inside it with TravelPurpose Working, no trip queued, no activity, not sick, no
        /// leisure, no meeting, not moving away, in a household, not buying.</summary>
        public static bool OnDuty(in Staff s) =>
            s.WorksHere && s.AtWorkplace && s.Working && !s.Engaged && !s.Sick && !s.HasLeisure && !s.InMeeting && !s.MovingAway &&
            s.HasHousehold && !s.BuysResource && s.TripsQueued == 0;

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

        /// <summary>Patrollers per lift. A lift with no open trail at its top gets none. Each lift with trails gets one first (most trails
        /// first, ties: lower index), then the rest by the largest trails / (assigned + 1), never above the lift's trail count. Returns the
        /// patrollers placed (less than <paramref name="patrollers"/> when every lift is full). <paramref name="perLift"/> holds at least
        /// trailsAtTop.Count entries; it is cleared first.</summary>
        public static int Spread(IReadOnlyList<int> trailsAtTop, int patrollers, int[] perLift)
        {
            int n = trailsAtTop?.Count ?? 0;
            for (int i = 0; i < n; i++)
                perLift[i] = 0;
            int left = Math.Max(0, patrollers), placed = 0;
            var order = new List<int>(n);
            for (int i = 0; i < n; i++)
                if (trailsAtTop[i] > 0)
                    order.Add(i);
            order.Sort((a, b) => trailsAtTop[a] != trailsAtTop[b] ? trailsAtTop[b].CompareTo(trailsAtTop[a]) : a.CompareTo(b));
            foreach (int l in order)
            {
                if (left == 0)
                    return placed;
                perLift[l] = 1;
                left--;
                placed++;
            }
            while (left > 0)
            {
                int best = -1;
                double bestQ = -1.0;
                foreach (int l in order)
                {
                    if (perLift[l] >= trailsAtTop[l])
                        continue;
                    double q = trailsAtTop[l] / (double)(perLift[l] + 1);
                    if (q > bestQ)
                    {
                        bestQ = q;
                        best = l;
                    }
                }
                if (best < 0)
                    break;
                perLift[best]++;
                left--;
                placed++;
            }
            return placed;
        }

        // ================================================================ order

        /// <summary>The first frame a patroller may board: one frame past the closing (every day rider boards by its deadline, which is
        /// never past the closing), plus the amount by which the slowest other lift whose top offers the same trails rides longer than
        /// this one (its last skier reaches that top no later than the patroller then).</summary>
        public static uint BoardAt(uint closingFrame, uint ownRideFrames, uint longestOtherRideFrames) =>
            closingFrame + 1u + (longestOtherRideFrames > ownRideFrames ? longestOtherRideFrames - ownRideFrames : 0u);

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
        /// unswept open trail, and the sweep window is still open (now before <paramref name="sweepEnd"/>, wrap-safe).</summary>
        public static bool AnotherLap(int sweptByThis, uint now, uint sweepEnd, bool unsweptAtThatTop, bool liftTakesRiders) =>
            sweptByThis < MaxTrailsPerPatroller && liftTakesRiders && unsweptAtThatTop && (int)(sweepEnd - now) > 0;

        // ================================================================ the day

        /// <summary>The area's sweep phase at this hour: Call from closing - CallLeadHours to the closing, Sweep from the closing to the
        /// closing + SweepWindowHours, Done after it until midnight, Before otherwise (the morning: a new day). NaN reads Before.</summary>
        public static PatrolPhase PhaseOf(double hour, double closeHour)
        {
            if (!(hour >= 0.0) || !(closeHour > 0.0))
                return PatrolPhase.Before;
            if (hour < closeHour - CallLeadHours)
                return PatrolPhase.Before;
            if (hour < closeHour)
                return PatrolPhase.Call;
            return hour < closeHour + SweepWindowHours ? PatrolPhase.Sweep : PatrolPhase.Done;
        }

        /// <summary>Hours to simulation frames (a game hour is 262,144 / 24 frames), rounded down.</summary>
        public static uint Frames(double hours) => hours > 0.0 ? (uint)math.floor(hours * (262144.0 / 24.0)) : 0u;
    }
}
