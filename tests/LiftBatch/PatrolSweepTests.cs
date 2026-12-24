// PS-1 to PS-9, PS-SPEED, PS-SRC, PS-WALK: the ski patrol sweep at closing (1.1 T319, mod/SkiResortMod/Systems/PatrolSweepRules.cs,
// docs/research/1.1/R18-PATROL-REPORT.md). Oracles are literal hand values; PS-8 is a seeded simulation of whole sweeps.
// - PS-1 who: OnDuty only for staff inside the carrier, TravelPurpose Working, nothing queued or going on (each disqualifier alone).
// - PS-2 the pick: the P lowest (rank, id), stable under reordering; RankOf depends on the saved seed only.
// - PS-3 the spread: one patroller per group of tops that share trails first, then the lift with the most unplanned trails.
// - PS-4 the order: no skier of any lift to the same trails reaches the top after the patroller, and none boards its lift after it
//   (seeded rides).
// - PS-5 the trail at a top: the hardest unswept one; a claimed, swept or closed trail is never given.
// - PS-6 the lap at a trail's end: each condition alone stops it.
// - PS-7 the day's phases at the day and night closings.
// - PS-8 whole sweeps (seeded): every open trail is swept when the sweep's laps cover them; else the share sweeps the hardest first, each
//   patroller at most MaxTrailsPerPatroller; a trail closed mid-sweep is never taken; no trail is swept twice.
// - PS-SPEED the sweep pace is not above the slowest skier's line speed (every skill and seeded hashes).
// - PS-SRC source pins: the call writes only the clock-out and one trip (no Worker, household or home write), the two carrier hooks,
//   the phase registration.
// - PS-WALK (batch 9 merge with r18/bootwalk): patrollers stay hidden on the way to the line; the boot walk is for day riders only.
// - r20 (test slot 13 FAIL 1-2, docs/research/1.1/R20-PATROL-REPORT.md): PS-3 the spread over trail ids (shared tops), PS-4 the order in
//   ride terms (SweepStartAt, BoardAt by the shortest ride, the call hour), PS-6 the lap cap, PS-7 the 04:00 reset, PS-CAUSE the slot's
//   numbers through r18's rules, PS-SLOT13 the Corwen scenario under the new rules, PS-BENCH the call's rule work at Corwen size, PS-SRC
//   the line priority, the release moved to the line pass and the bridge's looks reset.
// - r22 (test slot 14 item 5a): PS-SETTLE no call slice in the first LoadSettlePasses passes after a load, longer while the warm-up runs.
// - r47 (r45 check, slots 13 / 15: "sweep from 22:00, over at 21:40" on every night close): PS-NIGHT the board window from the patroller's
//   own ready frame up to LastBoard (r20's window from the call is reproduced and fails), the roster called in from home; PS-1 CalledIn.
//   The call lead 0.5 -> 1.5 h: PS-NIGHT prints the reach and the lost walks for every lead; PS-DAY the day close (nobody boards before its
//   BoardAt or is let go before BoardAt + window, the day shift on duty at the call by the vanilla shift model).
// - r54 (r49 check, Corwen nights 1-2: 0 of 6 swept, 5 called in from home never reached the lift, the one in line had a hidden walk of
//   5.2 game hours and stood ready after its LastBoard): PS-NIGHT reach, the hidden move at the patrol pace (MoveFrames, 20 km/h) and
//   the call timed by each lift's move from its target to its line (NeedHourOf / CallHourFor) board a called-in crew with moves up to 5 km
//   and trips up to TripAllowanceHours before LastBoard, the r47 call and the r54 walk model are reproduced and lose some; nearest home first (HomeRank); TripDropped / ModeText (the [patroller] line); PS-SRC the car
//   reservation through vanilla's queue, the late take refused, the pick read again at its lift's call.
// - r57 (r56 check, three Corwen nights: calls at 17:36; A 5 of 6, B 0 of 6, C 4 of 6; called-in trips 2.45-4.18 h or never in 5 h):
//   PS-ALLOW the city's own trip allowance (GuestDaySum, TripAllowance, TripMemory); PS-R56 the three nights replayed from the logged
//   numbers (homes, sends, arrivals, moves, LastBoards, the guest trip cells of each day) under r54 (reproduces 5 / 0 / 4) and r57; PS-CITY a
//   fast-transit and a no-transit city; PS-DUTY the roster before the day shift ends and an on-duty pick's own send; PS-REPLACE the
//   replacement rules; PS-SRC the final-count chirp and the [replace] path.
// - r64 (r63 check, Corwen nights A-C: allowance 3.81 -> 4.70 -> 5.79 h, 1-3 of 30 staff on duty at the roster, night B 4 of 6): PS-R63 the
//   allowance ratchet replayed from the logged trips (main's rule reproduces it, r64's in-time rule has none), PS-INTIME no patrol trip
//   ever raises the allowance it was sent with (seeded heavy-tailed trips over many nights), PS-STANDBY the over-call and the first
//   arrivals' lift choice (r63 nights A / B replayed at the target) with the coverage odds from the r59 + r63 called-in trips, PS-SHIFT
//   vanilla's work-day draw and shift model: the staff on duty at any hour are at most the day's attendance, whatever the shift mix (why
//   r64 changes no shift), PS-COUNT the [sweep] replacement count.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;
using R = SkiResortMod.Systems.PatrolSweepRules;

namespace LiftBatch
{
    public static class PatrolSweepTests
    {
        private static Func<bool, string, string, bool> s_Check;
        private const double FramesPerHour = 262144.0 / 24.0;   // SkiDayRules.FramesPerHour (not linked here)
        public static readonly List<string> Report = new List<string>();

        private static bool Check(bool ok, string where, string msg) => s_Check(ok, "patrol/" + where, msg);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Report.Clear();
            OnDuty();
            Pick();
            Spread();
            BoardAt();
            NextTrail();
            AnotherLap();
            Phases();
            Sweeps();
            Speed();
            Cause();
            Slot13();
            Bench();
            Source();
            Settle();
            Night();
            NightReach();
            Day();
            Allow();
            Replay56();
            Cities();
            DutyAndReplace();
            Ratchet63();
            InTimeBound();
            Standby();
            ShiftMix();
            Count();
        }

        // ---------------------------------------------------------------- PS-NIGHT (r47)
        // The r45 check on Corwen (and slots 13 / 15, every night close): "[call] ... lift 410210 (4 open trails): 3 to <sign>, boarding from
        // 20:40 ahead of the line, sweep from 22:00", then "[sweep] 0 of 6 open trails swept by 3 patrollers (3 done ...); sweep from 22:00,
        // over at 21:40". Lift 4 is a detachable at 5 m/s with a 1,209 m rope (ride 242 s = 1.33 game hours); the call is 30 min before its
        // BoardAt. r20's window ran from the call + CallLeadHours: it ended at 21:40 for every patroller, whatever its walk, so one still on
        // its hidden walk to the line was let go before the sweep start. r47: the window runs from the patroller's own ready frame, up to
        // LastBoard. And the roster: at 20:10 every day shift is over, so the night call fills from staff called in from home.
        /// <summary>r20's call lead (h): the r45 logs' plan ("boarding from 20:40", the call at 20:10). r47 raised R.CallLeadHours to 1.5.</summary>
        private const double R20CallLeadHours = 0.5;

        /// <summary>CallHourOf's rule with another lead (h): the lead before the first patrol boarding, never later than the lead before the
        /// closing, never earlier than MaxCallLeadHours before it. For the lead table only; the system reads R.CallHourOf.</summary>
        private static double CallHourWith(double lead, double closeHour, double rideHours)
        {
            double grace = SkiLiftDayRules.LastRideGraceFrames / FramesPerHour;
            double firstBoard = closeHour + Math.Min(rideHours, grace) - rideHours;
            return Math.Max(closeHour - R.MaxCallLeadHours, Math.Min(closeHour - lead, firstBoard - lead));
        }

        /// <summary>Walks of 0..2 x LiftReachM (25 m steps) from <paramref name="call"/>: how many are not in line by LastBoard.</summary>
        private static int LostWalks(uint call, uint boardAt, uint lastBoard, out int walks)
        {
            int lost = 0;
            walks = 0;
            for (float m = 0f; m <= 2f * SkiLiftDayRules.LiftReachM; m += 25f)
            {
                walks++;
                uint ready = call + SkiLiftDayRules.WalkFrames(m);
                uint lineReady = SkiLiftDayRules.AtOrAfter(boardAt, ready) ? boardAt : ready;
                if (SkiLiftDayRules.AtOrAfter(lineReady, lastBoard))
                    lost++;
            }
            return lost;
        }

        /// <summary>The walk (m) a patroller called at <paramref name="call"/> can make and still stand in line by LastBoard.</summary>
        private static float ReachM(uint call, uint lastBoard) =>
            (lastBoard - call) / (float)SkiLiftDayRules.FramesPerSecond * SkiLiftDayRules.WalkMps;

        private static void Night()
        {
            const uint C = 9000000u;                                   // the closing, 21:00
            double fph = FramesPerHour;
            uint g = SkiLiftDayRules.LastRideGraceFrames;
            uint ride = SkiLiftDayRules.RideFrames(1209f, 5.0f);        // the rope's ride (the [call] line's "boarding from 20:40")
            uint sweepStart = R.SweepStartAt(C, Math.Max(ride, g));     // the 4 trails are shared with a longer lift: closing + grace + 1
            uint boardAt = R.BoardAt(sweepStart, ride);
            uint oldCall = boardAt - R.Frames(R20CallLeadHours);       // r20 (the r45 logs)
            uint At(double hour) => C - (uint)Math.Round((21.0 - hour) * fph);
            uint call = At(R.CallHourOf(21.0, ride / fph));             // r47: CallLeadHours 1.5 before the first patrol boarding
            uint lapEnd = C + R.Frames(R.LapEndHours), hardEnd = C + R.Frames(R.HardEndHours);
            uint lastBoard = R.LastBoard(lapEnd, ride);
            double H(uint f) => 21.0 + (int)(f - C) / fph;
            Check(Math.Abs(H(sweepStart) - 22.0) < 1.0 / 60.0 && Math.Abs(H(boardAt) - (20.0 + 40.0 / 60.0)) < 1.0 / 60.0 &&
                  Math.Abs(H(oldCall) - (20.0 + 10.0 / 60.0)) < 1.0 / 60.0 && Math.Abs(H(call) - (19.0 + 10.0 / 60.0)) < 1.0 / 60.0, "PS-NIGHT",
                  $"the r45 plan: call {H(oldCall):0.00} h (r47: {H(call):0.00} h), BoardAt {H(boardAt):0.00} h, sweep start {H(sweepStart):0.00} h");
            // r20's window, literally: the later of BoardAt and the call + its lead, + BoardWindowHours
            uint arrive = oldCall + R.Frames(R20CallLeadHours);
            uint oldEnd = (SkiLiftDayRules.AtOrAfter(boardAt, arrive) ? boardAt : arrive) + R.Frames(R.BoardWindowHours);
            Check(Math.Abs(H(oldEnd) - (21.0 + 40.0 / 60.0)) < 1.0 / 60.0 && !SkiLiftDayRules.AtOrAfter(oldEnd, sweepStart), "PS-NIGHT",
                  $"reproduced: r20's board window ends at {H(oldEnd):0.00} h (the log's 21:40), before the sweep start 22:00");
            // the walk between the call and the line r20 tolerated: 1.5 game hours of walking (the trip plus the hidden walk)
            float oldMaxWalkM = (oldEnd - oldCall) / (float)SkiLiftDayRules.FramesPerSecond * SkiLiftDayRules.WalkMps;
            Report.Add($"PS-NIGHT r45 Corwen night close: call {H(oldCall):0.00} h (r47 {H(call):0.00} h), BoardAt {H(boardAt):0.00} h, sweep start " +
                       $"{H(sweepStart):0.00} h, r20 window end {H(oldEnd):0.00} h (tolerates {oldMaxWalkM:0} m of walking from the call to the line), " +
                       $"LastBoard {H(lastBoard):0.00} h");
            // every walk from the carrier to the line up to two lift reaches (the trip to the target plus the hidden walk): r47 boards the
            // patroller whenever it is ready by LastBoard, it reaches the top at the sweep start or later and the first descent ends
            // before the hard end; r20 let it go for every walk past its tolerance
            int oldLost = 0, walks = 0;
            bool ok = true;
            for (float m = 0f; m <= 2f * SkiLiftDayRules.LiftReachM; m += 25f)
            {
                walks++;
                uint oldReady = oldCall + SkiLiftDayRules.WalkFrames(m);
                if (SkiLiftDayRules.AtOrAfter(SkiLiftDayRules.AtOrAfter(boardAt, oldReady) ? boardAt : oldReady, oldEnd))
                    oldLost++;
                uint ready = call + SkiLiftDayRules.WalkFrames(m);
                uint lineReady = SkiLiftDayRules.AtOrAfter(boardAt, ready) ? boardAt : ready;   // TakePatroller's ReadyAt
                if (SkiLiftDayRules.AtOrAfter(lineReady, lastBoard))
                    continue;   // not taken by LastBoard: Lost (its vanilla trip goes on), as the system reads it
                uint end = R.BoardEnd(boardAt, lineReady, lastBoard);
                uint top = lineReady + ride;
                ok &= SkiLiftDayRules.AtOrAfter(end, lineReady + 1u) && !SkiLiftDayRules.AtOrAfter(end, lastBoard + 1u);
                ok &= SkiLiftDayRules.AtOrAfter(top, sweepStart) && !SkiLiftDayRules.AtOrAfter(top, lapEnd + 1u);
                ok &= !SkiLiftDayRules.AtOrAfter(top + R.DescentFrames(1278f), hardEnd);   // the longest Corwen trail
                if (!ok)
                {
                    Check(false, "PS-NIGHT", $"a walk of {m} m: ready {H(lineReady):0.00} h, board end {H(end):0.00} h, top {H(top):0.00} h");
                    break;
                }
            }
            int lateLost = LostWalks(oldCall, boardAt, lastBoard, out _), newLost = LostWalks(call, boardAt, lastBoard, out _);
            Check(ok && oldLost > 0 && lateLost < oldLost && newLost < lateLost, "PS-NIGHT",
                  $"r47 boards every patroller ready by LastBoard; the 1.5 h lead loses {newLost} of {walks} walks, the 0.5 h lead {lateLost}, r20 {oldLost}");
            Report.Add($"PS-NIGHT walks 0-{2f * SkiLiftDayRules.LiftReachM:0} m ({walks}): r20 let {oldLost} go before the sweep start; r47 window at the " +
                       $"20:10 call loses {lateLost} (reach {ReachM(oldCall, lastBoard):0} m), at the r47 call {H(call):0.00} h {newLost} " +
                       $"(reach {ReachM(call, lastBoard):0} m); 0 released early either way");
            // the lead table: the reach grows WalkMps x 3600 / 60 x (frames an hour) = 304 m an hour of lead, no knee; the 4 h cap stops it
            var row = new System.Text.StringBuilder();
            foreach (double lead in new[] { 0.5, 1.0, 1.5, 2.0, 2.5, 3.0, 3.5, 4.0 })
            {
                uint c = At(CallHourWith(lead, 21.0, ride / fph));
                row.Append($" | lead {lead:0.0} h: call {H(c):0.00}, reach {ReachM(c, lastBoard):0} m, lost {LostWalks(c, boardAt, lastBoard, out _)}");
            }
            float far = 2f * SkiLiftDayRules.LiftReachM;
            double need = H(lastBoard - SkiLiftDayRules.WalkFrames(far));
            Check(21.0 - need > R.MaxCallLeadHours, "PS-NIGHT",
                  $"a {far:0} m walker needs the call at {need:0.00} h, {21.0 - need:0.0} h before the closing: past the {R.MaxCallLeadHours} h cap");
            Report.Add($"PS-NIGHT leads{row}; a {far:0} m walk needs the call at {need:0.00} h ({21.0 - need:0.0} h before the closing, cap {R.MaxCallLeadHours} h)");
            // the shift model at the call (vanilla WorkerSystem.GetTimeToWork / IsTimeToWork: start and end rounded to the hour from
            // m_WorkDayStart 0.35 / m_WorkDayEnd 0.6833 plus the citizen's offset, -10922..10922 of 262144; the evening shift + 0.33 day;
            // the commute ignored): at 20:10 and at 19:10 no day shift is on duty, so the night roster needs CalledIn as before
            Report.Add($"PS-NIGHT on duty at the call (vanilla shift model): day shift {OnDutyShare(H(oldCall), 0.0):P0} at {H(oldCall):0.00} h, " +
                       $"{OnDutyShare(H(call), 0.0):P0} at {H(call):0.00} h; evening shift {OnDutyShare(H(oldCall), 0.33):P0} / {OnDutyShare(H(call), 0.33):P0}");
            Check(OnDutyShare(H(call), 0.0) == 0.0 && OnDutyShare(H(oldCall), 0.0) == 0.0, "PS-NIGHT",
                  "a night call (after 17:00) finds no day shift on duty, at the old and the new lead: CalledIn stays the night fallback");
            // the roster: none on duty at 20:10 (the r45 load: "none of the 30 staff is on duty"), 5 free at home: 5 called in; 3 on duty
            // and 10 at home with 6 jobs: the 3 on duty first, then the 3 lowest ranks at home
            var picked = new List<int>();
            var scratch = new List<int>();
            R.Roster(new List<uint>(), new List<int>(), new List<uint> { 5, 1, 4, 2, 3 }, new List<int> { 10, 11, 12, 13, 14 }, 6, picked, scratch);
            Check(picked.Count == 5 && picked[0] == 1 && picked[1] == 3 && picked[2] == 4 && picked[3] == 2 && picked[4] == 0, "PS-NIGHT",
                  $"nobody on duty: every free one at home is called in, lowest rank first (got {string.Join(",", picked)})");
            R.Roster(new List<uint> { 9, 7, 8 }, new List<int> { 1, 2, 3 }, new List<uint> { 6, 1, 5, 2, 9, 3, 8, 4, 7, 0 },
                     new List<int> { 20, 21, 22, 23, 24, 25, 26, 27, 28, 29 }, 6, picked, scratch);
            Check(picked.Count == 6 && picked[0] == 1 && picked[1] == 2 && picked[2] == 0 && picked[3] == 3 + 9 && picked[4] == 3 + 1 &&
                  picked[5] == 3 + 3, "PS-NIGHT", $"on duty first, then the lowest ranks at home (got {string.Join(",", picked)})");
            R.Roster(new List<uint> { 1, 2, 3, 4, 5, 6, 7 }, new List<int> { 1, 2, 3, 4, 5, 6, 7 }, new List<uint> { 0 }, new List<int> { 9 }, 6,
                     picked, scratch);
            Check(picked.Count == 6 && !picked.Contains(7), "PS-NIGHT", "enough on duty: nobody is called in");
        }

        // ---------------------------------------------------------------- PS-NIGHT reach (r54)
        // The r49 check on Corwen, night 2 (docs/research/field/2026-12-09/r49-check): "[call] ... 0 of 30 staff on duty, 9 free at home, 6
        // called of 6 picked; lift 410211 (4 open trails): 4 to 144408:1 (4 called in from home), boarding from 20:40 ..., by 22:40 at the
        // latest"; lift 116115 by 23:02, lift 137663 by 22:16; the call at about 17:40 (Gully Express, 1,284 m at 2.5 m/s, sets the area's
        // r47 call). The one patroller taken had a hidden walk of 5.2 game hours from its target (the Welcome Sign) to Lift 4's line and
        // stood ready after 22:40: Lost with the other five.
        private static void NightReach()
        {
            const uint C = 9000000u;                                   // the closing, 21:00
            double fph = FramesPerHour;
            uint At(double hour) => C - (uint)Math.Round((21.0 - hour) * fph);
            double H(uint f) => 21.0 + (int)(f - C) / fph;
            uint ride4 = SkiLiftDayRules.RideFrames(1209f, 5.0f), gully = SkiLiftDayRules.RideFrames(1284f, 2.5f);
            double longestH = gully / fph;
            uint lapEnd = C + R.Frames(R.LapEndHours), hardEnd = C + R.Frames(R.HardEndHours);
            uint sweepStart = R.SweepStartAt(C, Math.Max(ride4, SkiLiftDayRules.LastRideGraceFrames));
            uint boardAt = R.BoardAt(sweepStart, ride4), lastBoard = R.LastBoard(lapEnd, ride4);
            double lastBoardH = H(lastBoard);
            // the measured walk: 5.2 game hours at the guests' walk pace (WalkMps, 304 m a game hour); the patrol pace moves it in about 1.6 h
            float measuredM = (float)(5.2 * fph / SkiLiftDayRules.FramesPerSecond * SkiLiftDayRules.WalkMps);
            double paceX = R.PatrolMoveMps / SkiLiftDayRules.WalkMps;
            Check(Math.Abs(R.WalkHours(measuredM) - 5.2) < 0.01 && measuredM > 1500f && measuredM < 1650f && Math.Abs(lastBoardH - (22.0 + 40.0 / 60.0)) < 1.0 / 60.0 &&
                  paceX >= 3.0 && paceX <= 4.0 && Math.Abs(R.MoveHours(measuredM) * paceX - 5.2) < 0.01, "PS-NIGHT",
                  $"the measured walk: 5.2 h = {measuredM:0} m, {R.MoveHours(measuredM):0.00} h at the patrol pace ({paceX:0.00} x the walk); Lift 4's LastBoard {lastBoardH:0.00} h (the log's 22:40)");
            // reproduced: the r47 call (about 17:40) with no trip time at all still puts the walking patroller in line after LastBoard
            double r47 = R.CallHourOf(21.0, longestH);
            uint oldReady = At(r47) + SkiLiftDayRules.WalkFrames(measuredM);
            Check(Math.Abs(r47 - (17.0 + 41.0 / 60.0)) < 2.0 / 60.0 && SkiLiftDayRules.AtOrAfter(oldReady, lastBoard), "PS-NIGHT",
                  $"reproduced: the r47 call {r47:0.00} h + the 5.2 h walk = ready {H(oldReady):0.00} h, after LastBoard {lastBoardH:0.00} h (Lost)");
            // two areas: Corwen as measured (Gully Express sets the r47 call, 17:41) and Lift 4 alone (r47 call 19:10). Three models over every
            // move 0-5,000 m (25 m steps) and every trip 0-TripAllowanceHours (15 min steps): r47 (its call, the walk), r54 walk (e5f74acf:
            // the call from the walk, the walk) and r54 now (the call from the patrol pace, the patrol pace; CallHourFor and TakePatroller
            // share MoveFrames)
            var rep = new System.Text.StringBuilder();
            bool ok = true;
            int walks = 0, lostPaceAll = 0, lostWalkAll = 0, lostR47All = 0;
            double callA = double.NaN, callB = double.NaN, r47B = double.NaN;
            foreach ((string area, double longest) in new[] { ("Corwen (Gully sets the r47 call)", longestH), ("Lift 4 alone", ride4 / fph) })
            {
                double r47c = R.CallHourOf(21.0, longest);
                int lostPace = 0, lostWalk = 0, lostR47 = 0, earlier = 0, moves = 0;
                float firstEarlierM = float.NaN;
                for (float m = 0f; m <= 5000f; m += 25f)
                {
                    moves++;
                    double duePace = R.CallHourFor(21.0, longest, R.NeedHourOf(lastBoardH, m));
                    double dueWalk = R.CallHourFor(21.0, longest, lastBoardH - R.ReadySlackHours - R.WalkHours(m) - R.TripAllowanceHours);
                    if (duePace < r47c)
                    {
                        earlier++;
                        if (float.IsNaN(firstEarlierM))
                            firstEarlierM = m;
                    }
                    for (double trip = 0.0; trip <= R.TripAllowanceHours + 1e-9; trip += 0.25)
                    {
                        walks++;
                        for (int model = 0; model < 3; model++)
                        {
                            double callH = model == 0 ? duePace : model == 1 ? dueWalk : r47c;
                            uint move = model == 0 ? R.MoveFrames(m) : SkiLiftDayRules.WalkFrames(m);
                            uint moveEnd = At(callH) + R.Frames(trip) + move;
                            uint lineReady = SkiLiftDayRules.AtOrAfter(boardAt, moveEnd) ? boardAt : moveEnd;   // TakePatroller's ReadyAt
                            if (SkiLiftDayRules.AtOrAfter(lineReady, lastBoard))                               // refused (late): Lost
                            {
                                if (model == 0) lostPace++; else if (model == 1) lostWalk++; else lostR47++;
                                continue;
                            }
                            if (model != 0)
                                continue;
                            uint end = R.BoardEnd(boardAt, lineReady, lastBoard);
                            uint top = lineReady + ride4;
                            ok &= SkiLiftDayRules.AtOrAfter(lineReady, boardAt) && SkiLiftDayRules.AtOrAfter(end, lineReady + 1u) &&
                                  SkiLiftDayRules.AtOrAfter(top, sweepStart) && !SkiLiftDayRules.AtOrAfter(top + R.DescentFrames(1278f), hardEnd);
                        }
                    }
                }
                lostPaceAll += lostPace;
                lostWalkAll += lostWalk;
                lostR47All += lostR47;
                double callMeasured = R.CallHourFor(21.0, longest, R.NeedHourOf(lastBoardH, measuredM));
                if (double.IsNaN(callA)) callA = callMeasured; else { callB = callMeasured; r47B = r47c; }
                int grid = moves * 7;
                rep.Append($" | {area}: r47 call {r47c:0.00} h, lost r47 {lostR47} / r54 walk {lostWalk} / r54 pace {lostPace} of {grid}; the move sets an " +
                           $"earlier call for {earlier} of {moves} moves (from {firstEarlierM:0} m); the measured line calls at {callMeasured:0.00} h");
            }
            Check(ok && lostPaceAll == 0 && lostWalkAll > 0 && lostR47All > lostWalkAll, "PS-NIGHT",
                  $"r54 boards every called-in patroller with a move up to 5,000 m and a trip up to {R.TripAllowanceHours} h before LastBoard at the patrol " +
                  $"pace (lost {lostPaceAll}; at the walk {lostWalkAll}, r47 {lostR47All})");
            // the measured line: on Corwen the r47 call (Gully) already covers it; Lift 4 alone calls earlier
            uint ready = At(callA) + R.Frames(R.TripAllowanceHours) + R.MoveFrames(measuredM);
            Check(callA == r47 && !SkiLiftDayRules.AtOrAfter(ready + R.Frames(R.ReadySlackHours) - 1u, lastBoard), "PS-NIGHT",
                  $"r54: Corwen's call stays the r47 call {r47:0.00} h; after a {R.TripAllowanceHours} h trip and the {R.MoveHours(measuredM):0.00} h move it " +
                  $"stands in line at {H(ready):0.00} h, {R.ReadySlackHours} h or more before LastBoard");
            Check(callB < r47B && callB > r47B - 1.0, "PS-NIGHT", $"r54: Lift 4 alone calls at {callB:0.00} h, before its r47 call {r47B:0.00} h");
            // the r47 rules stand where the move is short: no need, or a need later than the r47 call, gives the r47 call
            Check(R.CallHourFor(21.0, longestH, double.NaN) == r47 && R.CallHourFor(21.0, longestH, R.NeedHourOf(lastBoardH, 100f)) == r47 &&
                  R.CallHourFor(16.5, 0.5, R.NeedHourOf(19.4, 300f)) == R.CallHourOf(16.5, 0.5), "PS-NIGHT",
                  "a short move keeps the r47 call (the on-duty rules and a near line unchanged)");
            Check(R.CallHourFor(21.0, longestH, 5.0) == 21.0 - R.MaxWalkCallLeadHours && double.IsNaN(R.NeedHourOf(22.0, float.NaN)) &&
                  double.IsNaN(R.NeedHourOf(22.0, -1f)), "PS-NIGHT", $"the call is never earlier than {R.MaxWalkCallLeadHours} h before the closing; a bad move gives no need");
            // the reach at the cap per measured lift (LastBoard from the r49 [call] line), at the patrol pace
            var reach = new System.Text.StringBuilder();
            foreach ((string name, double lb) in new[] { ("410211 Lift 4", lastBoardH), ("116115", 23.0 + 2.0 / 60.0), ("137663", 22.0 + 16.0 / 60.0),
                                                         ("Gully Express", 24.0 - longestH) })
            {
                double hours = lb - R.ReadySlackHours - R.TripAllowanceHours - (21.0 - R.MaxWalkCallLeadHours);
                float m = (float)(hours * fph / SkiLiftDayRules.FramesPerSecond * R.PatrolMoveMps);
                reach.Append($" | {name}: LastBoard {lb:0.00} h, reach {m:0} m");
                if (name.StartsWith("410211"))
                    Check(m >= 2000f, "PS-NIGHT", $"at the {R.MaxWalkCallLeadHours} h cap a Lift 4 patroller reaches a line {m:0} m from its target");
            }
            Report.Add($"PS-NIGHT reach (r54): measured walk 5.2 h = {measuredM:0} m = {R.MoveHours(measuredM):0.00} h at {R.PatrolMoveMps * 3.6f:0} km/h " +
                       $"({paceX:0.00} x); r47 call {r47:0.00} h + the walk -> ready {H(oldReady):0.00} h (Lost); Corwen now calls {callA:0.00} h -> in line " +
                       $"{H(ready):0.00} h{rep}; day shift on duty at {callA:0.00} h {OnDutyShare(callA, 0.0):P0}, at {callB:0.00} h {OnDutyShare(callB, 0.0):P0}; " +
                       $"reach at the {R.MaxWalkCallLeadHours} h cap{reach}");
            // the day close (16:30): Lift 4's far line calls at
            double dayLb = 16.5 + R.LapEndHours - ride4 / fph;
            double dayCall = R.CallHourFor(16.5, longestH, R.NeedHourOf(dayLb, measuredM));
            Report.Add($"PS-NIGHT reach, day close 16:30: Lift 4 with the measured line calls at {dayCall:0.00} h (r47 {R.CallHourOf(16.5, longestH):0.00} h)");
            // nearest home first (HomeRank): homes 1,800 / 250 / 900 / 4,000 m and one without a place; 3 jobs: 250, 900, 1,800 m
            var picked = new List<int>();
            var scratch = new List<int>();
            R.Roster(new List<uint>(), new List<int>(), new List<uint> { R.HomeRank(1800f), R.HomeRank(250f), R.HomeRank(900f), R.HomeRank(4000f), R.HomeRank(float.NaN) },
                     new List<int> { 10, 11, 12, 13, 14 }, 3, picked, scratch);
            Check(picked.Count == 3 && picked[0] == 1 && picked[1] == 2 && picked[2] == 0 && R.HomeRank(float.NaN) == uint.MaxValue, "PS-NIGHT",
                  $"called in nearest home first (got {string.Join(",", picked)})");
            // the [patroller] line's trip reading
            Check(R.TripDropped(true, false, 0, 2) && !R.TripDropped(false, false, 0, 2) && !R.TripDropped(true, true, 0, 2) &&
                  !R.TripDropped(true, false, 1, 2) && !R.TripDropped(true, false, 0, 1), "PS-NIGHT",
                  "a trip counts as dropped only at home, never left, none queued, 2 passes after the send (each condition alone)");
            Check(R.ModeText(R.TripMode.None) == "not seen" && R.ModeText(R.TripMode.Car | R.TripMode.Walk) == "walk, car" &&
                  R.ModeText(R.TripMode.Home | R.TripMode.Transit) == "at home, transit", "PS-NIGHT", "the [patroller] line names the modes seen");
        }

        /// <summary>Vanilla's share of one shift's workers on duty at <paramref name="hour"/> (WorkerSystem.GetTimeToWork / IsTimeToWork,
        /// 1.7.0f1 WorkerSystem.cs:366-424: start and end rounded to the hour from m_WorkDayStart 0.35 / m_WorkDayEnd 0.6833, the dump's
        /// EconomyParameters, plus the citizen's offset -10922..10922 of 262144; <paramref name="shift"/> 0 day, 0.33 evening; the commute
        /// that moves the start earlier is left out). Every offset counted once.</summary>
        private static double OnDutyShare(double hour, double shift)
        {
            float t = (float)(hour / 24.0);
            int on = 0, n = 0;
            for (int k = -10922; k <= 10922; k++, n++)
            {
                float o = k / 262144f + (float)shift;
                float x = (float)(Math.Round(24f * (0.35f + o)) / 24.0); x -= (float)Math.Floor(x);
                float y = (float)(Math.Round(24f * (0.6833f + o)) / 24.0); y -= (float)Math.Floor(y);
                bool work = x < y ? t >= x && t <= y : t >= x || t <= y;
                if (work)
                    on++;
            }
            return on / (double)n;
        }

        // ---------------------------------------------------------------- PS-DAY (r47)
        // The day close (16:30) with the 1.5 h lead: Gully Express (1,284 m at 2.5 m/s, 2.82 h, the area's longest ride, sets the call) and
        // Lift 4 (1,209 m at 5 m/s). The call moves nothing but the clock-out: BoardAt, the sweep start and LastBoard come from the closing
        // and the rides, so a patroller called early stands hidden in line until its BoardAt (BoardFrom skips a rider whose ReadyAt is
        // ahead; the line has no cap, so no skier waits behind it), reaches its top after the last public arrival, and the watchdog never
        // lets it go before its BoardAt + BoardWindowHours (or LastBoard).
        private static void Day()
        {
            const uint C = 4000000u;
            const double close = 16.5;
            double fph = FramesPerHour;
            uint At(double hour) => C - (uint)Math.Round((close - hour) * fph);
            double H(uint f) => close + (int)(f - C) / fph;
            var lifts = new[] { ("Gully Express", SkiLiftDayRules.RideFrames(1284f, 2.5f)), ("Lift 4", SkiLiftDayRules.RideFrames(1209f, 5.0f)) };
            uint longest = Math.Max(lifts[0].Item2, lifts[1].Item2);
            double newHour = R.CallHourOf(close, longest / fph), oldHour = CallHourWith(R20CallLeadHours, close, longest / fph);
            uint call = At(newHour), oldCall = At(oldHour);
            uint lapEnd = C + R.Frames(R.LapEndHours);
            bool ok = true;
            var rep = new System.Text.StringBuilder();
            foreach ((string name, uint ride) in lifts)
            {
                uint sweepStart = R.SweepStartAt(C, ride);
                uint boardAt = R.BoardAt(sweepStart, ride), lastBoard = R.LastBoard(lapEnd, ride);
                uint window = boardAt + R.Frames(R.BoardWindowHours);
                uint floor = SkiLiftDayRules.AtOrAfter(window, lastBoard) ? lastBoard : window;
                ok &= SkiLiftDayRules.AtOrAfter(sweepStart, R.LastPublicArrival(C, ride) + 1u);
                for (float m = 0f; m <= 2f * SkiLiftDayRules.LiftReachM; m += 25f)
                {
                    uint ready = call + SkiLiftDayRules.WalkFrames(m);
                    uint lineReady = SkiLiftDayRules.AtOrAfter(boardAt, ready) ? boardAt : ready;
                    if (SkiLiftDayRules.AtOrAfter(lineReady, lastBoard))
                        continue;
                    uint end = R.BoardEnd(boardAt, lineReady, lastBoard);
                    bool one = SkiLiftDayRules.AtOrAfter(lineReady, boardAt) && SkiLiftDayRules.AtOrAfter(lineReady + ride, sweepStart) &&
                               SkiLiftDayRules.AtOrAfter(end, floor);
                    if (!one)
                        Check(false, "PS-DAY", $"{name}, a walk of {m} m: ready {H(lineReady):0.00} h, board end {H(end):0.00} h, BoardAt {H(boardAt):0.00} h");
                    ok &= one;
                }
                rep.Append($" | {name}: BoardAt {H(boardAt):0.00}, sweep start {H(sweepStart):0.00}, LastBoard {H(lastBoard):0.00}, lost " +
                           $"{LostWalks(oldCall, boardAt, lastBoard, out int walks)} -> {LostWalks(call, boardAt, lastBoard, out _)} of {walks}");
            }
            Check(ok, "PS-DAY", "an early call boards nobody before its BoardAt, every top after the last public arrival, no release before BoardAt + window");
            Check(newHour >= close - R.MaxCallLeadHours && newHour <= close - R.CallLeadHours && newHour < oldHour, "PS-DAY",
                  $"the day call moves from {oldHour:0.00} h to {newHour:0.00} h, within the {R.MaxCallLeadHours} h cap");
            double dayOld = OnDutyShare(oldHour, 0.0), dayNew = OnDutyShare(newHour, 0.0);
            double shortOld = OnDutyShare(CallHourWith(R20CallLeadHours, close, lifts[1].Item2 / fph), 0.0);
            double shortNew = OnDutyShare(R.CallHourOf(close, lifts[1].Item2 / fph), 0.0);
            Check(dayNew >= dayOld && shortNew >= shortOld, "PS-DAY", "an earlier day call finds at least as much of the day shift on duty");
            Report.Add($"PS-DAY 16:30 close, call {oldHour:0.00} -> {newHour:0.00} h{rep}; day shift on duty at the call {dayOld:P0} -> {dayNew:P0}; " +
                       $"an area whose longest ride is Lift 4's: call {CallHourWith(R20CallLeadHours, close, lifts[1].Item2 / fph):0.00} -> " +
                       $"{R.CallHourOf(close, lifts[1].Item2 / fph):0.00} h, day shift on duty {shortOld:P0} -> {shortNew:P0}");
            string rider = File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiRiderSystem.cs"));
            Check(rider.Contains("if (r.Leaving || !SkiLiftDayRules.AtOrAfter(now, r.ReadyAt) || (r.Day && !dayOpen))") &&
                  rider.Contains("a.Patrol != b.Patrol ? (a.Patrol ? -1 : 1)"), "PS-DAY",
                  "BoardFrom seats no rider before its ReadyAt (an early patroller stands hidden, takes no seat) and a ready patroller first");
        }

        // ---------------------------------------------------------------- r57: the city's own trip allowance
        // Field facts (docs/research/field/2026-12-09/r56-check/logs, "Patrol [" and "SkiDays [trips]"): three Corwen nights, closing 21:00,
        // the call at 17:36 every night; Lift 4 (410211) LastBoard 22:40 with a 1,173 m move, 116115 23:02 / 49 m, 137663 22:16 / 152 m.

        /// <summary>A guest trip cell from a `SkiDays [trips]` line: arrivals and the four phase means (h).</summary>
        private static double[] Cell(int n, double walkTo, double wait, double ride, double walkFrom) => new double[] { n, walkTo, wait, ride, walkFrom };

        // 2028-02 (day A), 2028-03 (day B), 2028-04 (day C): every cell of the day line, as logged
        private static readonly double[][] TripsFeb =
        {
            Cell(7, 0.40, 0, 0, 0), Cell(2, 0.33, 0, 1.12, 0.13), Cell(16, 1.04, 0.86, 0.93, 0.00), Cell(26, 0.94, 0, 1.96, 0),
            Cell(71, 2.20, 1.28, 1.16, 0.02), Cell(32, 1.98, 1.30, 1.45, 0.02),
        };
        private static readonly double[][] TripsMar =
        {
            Cell(70, 0.56, 0, 0, 0), Cell(1, 0.19, 0, 0.75, 0), Cell(12, 0.89, 1.06, 2.00, 0.01), Cell(6, 6.56, 4.52, 0, 0),
            Cell(33, 1.37, 2.06, 2.00, 0.06), Cell(31, 1.86, 1.63, 1.71, 0.01), Cell(8, 9.51, 2.24, 0, 0), Cell(30, 1.72, 1.73, 2.01, 0.02),
            Cell(2, 0, 0, 4.21, 7.27),
        };
        private static readonly double[][] TripsApr =
        {
            Cell(42, 0.54, 0, 0, 0), Cell(2, 0.59, 0, 1.22, 0), Cell(6, 0.72, 1.64, 1.18, 0.02), Cell(29, 1.29, 1.49, 1.98, 0.10),
            Cell(38, 2.03, 2.40, 1.49, 0.01), Cell(5, 12.45, 0, 0, 0), Cell(21, 1.75, 1.66, 2.36, 0.02),
        };

        private static void DaySum(double[][] cells, out int trips, out double capped)
        {
            var n = new List<int>();
            var a = new List<double>();
            var b = new List<double>();
            var c = new List<double>();
            var d = new List<double>();
            foreach (double[] row in cells)
            {
                n.Add((int)row[0]);
                a.Add(row[0] * row[1]);
                b.Add(row[0] * row[2]);
                c.Add(row[0] * row[3]);
                d.Add(row[0] * row[4]);
            }
            R.GuestDaySum(n, a, b, c, d, out trips, out capped);
        }

        private static double H(int h, int m) => h + m / 60.0;

        /// <summary>One logged patroller: its lift (0 = 410211, 1 = 116115, 2 = 137663), home (or carrier) distance, the send, the end of its
        /// move to the line (the [patroller] line's readyAt when it was the move's end, else the arrival + the move; NaN: never at the target,
        /// Lost at LastBoard), on duty.</summary>
        private struct Pk
        {
            public int Lift;
            public float HomeM;
            public double Sent, MoveEnd;
            public bool OnDuty;
            public string Who;
        }

        private static Pk P(string who, int lift, float homeM, double sent, double moveEnd, bool onDuty = false) =>
            new Pk { Who = who, Lift = lift, HomeM = homeM, Sent = sent, MoveEnd = moveEnd, OnDuty = onDuty };

        private static readonly double[] LiftLb = { H(22, 40), H(23, 2), H(22, 16) };
        private static readonly float[] LiftMoveM = { 1173f, 49f, 152f };
        private const double LoggedCall = 17.6;   // "called at 17:36" every night

        /// <summary>The arrival + the move (h) when the logged readyAt was the boarding hour (the move ended earlier).</summary>
        private static double Arr(int lift, double at) => at + R.MoveHours(LiftMoveM[lift]);

        private static readonly Pk[] NightA =
        {
            P("76609", 0, 1408f, H(17, 41), double.NaN), P("130462", 1, 1363f, H(17, 42), H(21, 18)), P("128705", 0, 1030f, H(17, 40), H(21, 19)),
            P("130359", 0, 816f, H(17, 39), H(22, 27)), P("468838", 2, 1354f, H(17, 43), H(21, 41)), P("130102", 0, 1240f, H(17, 41), H(22, 27)),
        };
        private static readonly Pk[] NightB =
        {
            P("468838", 2, 1354f, H(17, 43), double.NaN), P("54315", 0, 1352f, H(17, 41), double.NaN), P("130462", 0, 1363f, H(17, 41), double.NaN),
            P("73882", 0, 1356f, H(17, 40), double.NaN), P("76609", 0, 1408f, H(17, 39), double.NaN), P("384212", 1, 1465f, H(17, 42), double.NaN),
        };
        private static readonly Pk[] NightC =
        {
            P("468838", 0, 810f, H(17, 40), H(22, 41)), P("404074", 0, 882f, H(17, 40), H(22, 50)), P("54612", 1, 1254f, H(17, 42), H(21, 56)),
            P("513604", 0, 882f, H(17, 41), Arr(0, H(18, 56))), P("470359", 0, 190f, H(17, 39), Arr(0, H(18, 11)), true),
            P("130359", 2, 1200f, H(17, 42), H(20, 59)),
        };

        /// <summary>Replays one logged night under r54 (the logged call and allowance) or r57 (the allowance <paramref name="allow"/>, the
        /// roster before the day shift ends, each pick at its own due). Each pick keeps its logged trip and move (shifted with its send);
        /// a trip that never reached its target stays lost (its time is unknown past its Lost). Returns the boarded count; feeds the patrol
        /// samples the night leaves (r57) into <paramref name="mem"/>.</summary>
        private static int ReplayNight(Pk[] night, bool r57, double allow, R.TripMemory mem, out double roster, out double[] room, out double[] bound)
        {
            double gully = SkiLiftDayRules.RideFrames(1284f, 2.5f) / FramesPerHour;
            double need = double.NaN;
            for (int k = 0; k < LiftLb.Length; k++)
            {
                double n = R.NeedHourOf(LiftLb[k], LiftMoveM[k], allow);
                if (double.IsNaN(need) || n < need)
                    need = n;
            }
            double tripCall = R.CallHourFor(21.0, gully, need);
            roster = r57 ? R.RosterCallHour(21.0, tripCall, R.EarliestDayShiftEndHour(0.6833f)) : LoggedCall;
            int boards = 0;
            room = new double[night.Length];
            bound = new double[night.Length];
            for (int i = 0; i < night.Length; i++)
            {
                Pk p = night[i];
                int k = p.Lift;
                double due;
                if (!r57)
                    due = LoggedCall;
                else if (p.OnDuty)
                    due = R.DutyDueHour(roster, R.CallHourFor(21.0, gully, R.NeedHourOf(LiftLb[k], LiftMoveM[k], R.TripAllowanceHours)), double.NaN);
                else
                    due = Math.Max(roster, R.CallHourFor(21.0, gully, R.NeedHourOf(LiftLb[k], LiftMoveM[k], allow)));
                double shift = due - LoggedCall, sent = p.Sent + shift;
                room[i] = LiftLb[k] - R.MoveHours(LiftMoveM[k]) - sent;   // the longest trip that still boards
                bound[i] = LiftLb[k] - p.Sent;                              // a never-arrived trip took longer than this (logged)
                if (double.IsNaN(p.MoveEnd))
                {
                    if (r57 && !p.OnDuty)
                        mem.NotePatrol(R.PatrolTripSample(LiftLb[k] - sent, false));   // Lost at LastBoard, still away
                    continue;
                }
                if (p.MoveEnd + shift < LiftLb[k])
                    boards++;
                if (r57 && !p.OnDuty)   // r64: a sample only when in line by the plan's ready time
                    mem.NotePatrol(R.PatrolTripSample(p.MoveEnd - R.MoveHours(LiftMoveM[k]) - p.Sent, p.MoveEnd + shift <= LiftLb[k] - R.ReadySlackHours));
            }
            return boards;
        }

        private static void Allow()
        {
            // the allowance from its parts
            Check(R.TripAllowance(double.NaN, double.NaN) == R.TripCapHours && R.TripAllowance(1.0, double.NaN) == R.TripFloorHours &&
                  Math.Abs(R.TripAllowance(3.96, double.NaN) - 3.96 * R.TripMargin) < 1e-9 && R.TripAllowance(3.0, 5.5) == 5.5 &&
                  R.TripAllowance(10.0, double.NaN) == R.TripCapHours && R.TripAllowance(double.NaN, 9.0) == R.TripCapHours &&
                  R.TripFloorHours == 1.5 && R.TripCapHours >= R.TripFloorHours, "PS-ALLOW",
                  "the allowance: the cap with nothing measured, the floor, the guests' mean x the margin, the patrol's slowest, the cap");
            Check(Math.Abs(R.PatrolTripSample(4.0, true) - 4.0) < 1e-9 && double.IsNaN(R.PatrolTripSample(4.0, false)) &&
                  double.IsNaN(R.PatrolTripSample(-1.0, true)), "PS-ALLOW", "r60: a trip that never reached its target is no sample (a failure, not a travel time)");
            // the day sums: a 12.45 h walk on foot (r56 day C, 5 trips) counts as the cap; the rest as logged
            DaySum(TripsFeb, out int nF, out double hF);
            DaySum(TripsMar, out int nM, out double hM);
            DaySum(TripsApr, out int nA, out double hA);
            Check(nF == 154 && nM == 193 && nA == 143, "PS-ALLOW", $"the logged arrivals: Feb {nF} (154), Mar {nM} (193), Apr {nA} (143)");
            R.GuestDaySum(new[] { 5 }, new[] { 5 * 12.45 }, new[] { 0.0 }, new[] { 0.0 }, new[] { 0.0 }, out int n1, out double h1);
            Check(n1 == 5 && Math.Abs(h1 - 5 * R.TripCapHours) < 1e-9, "PS-ALLOW", "a cell's mean is capped at TripCapHours");
            // the memory: under MinTripsMeasured no guest mean; a new day files the old one; GuestDaysKept days kept; the patrol ring
            var mem = new R.TripMemory();
            mem.NoteGuests(1, R.MinTripsMeasured - 1, 19.0);
            bool few = double.IsNaN(mem.GuestMeanHours) && mem.AllowanceHours == R.TripCapHours;
            mem.NoteGuests(1, nF, hF);
            double feb = mem.GuestMeanHours;
            mem.NoteGuests(2, nM, hM);
            double febMar = mem.GuestMeanHours;
            for (int d = 3; d < 3 + R.GuestDaysKept + 2; d++)
                mem.NoteGuests(d, 100, 100.0);
            bool rolled = Math.Abs(mem.GuestMeanHours - 1.0) < 1e-9 && mem.GuestTrips == 100 * (R.GuestDaysKept + 1);
            for (int i = 0; i < R.PatrolTripsKept + 3; i++)
                mem.NotePatrol(i == 1 ? 9.0 : 2.0);
            Check(few && Math.Abs(feb - hF / nF) < 1e-9 && Math.Abs(febMar - (hF + hM) / (nF + nM)) < 1e-9 && rolled &&
                  mem.PatrolTrips == R.PatrolTripsKept && mem.PatrolSlowestHours == 2.0, "PS-ALLOW",
                  $"the memory pools {R.GuestDaysKept} finished days and today, keeps the last {R.PatrolTripsKept} patrol trips (Feb {feb:0.00} h, Feb+Mar {febMar:0.00} h)");
            // r60 (r59 night B): guests 2.67 h over 338 trips, the patrol's arrived 3.18 h, and one called-in pick Lost after 5.06 h. On main the
            // lost trip counted 1.25 x its hours (6.32 h), the slowest, and pinned the allowance at the 6 h cap; now it is not a travel time
            var nb = new R.TripMemory();
            nb.NoteGuests(1, 338, 338 * 2.67);
            nb.NotePatrol(R.PatrolTripSample(3.18, true));
            nb.NotePatrol(R.PatrolTripSample(5.06, false));   // a lost trip: no sample
            nb.NotePatrolLost();
            double nbAllow = nb.AllowanceHours;
            Check(nbAllow < R.TripCapHours - 1.0 && Math.Abs(nbAllow - 1.25 * 2.67) < 1e-9 && nb.PatrolTrips == 1 && nb.PatrolLost == 1 &&
                  nb.PatrolSlowestHours == 3.18 && nb.Text().Contains("1 lost"), "PS-ALLOW",
                  $"r59 night B: a lost 5.06 h trip no longer feeds the slowest (allowance {nbAllow:0.00} h, not the 6.00 h cap)");
            // lost trips alone never reach the cap or any allowance: nothing measured is still the cap, but only by being unmeasured
            var lostOnly = new R.TripMemory();
            lostOnly.NoteGuests(1, 338, 338 * 2.67);
            for (int i = 0; i < 12; i++)
                lostOnly.NotePatrol(R.PatrolTripSample(7.0 + i, false));
            Check(Math.Abs(lostOnly.AllowanceHours - 1.25 * 2.67) < 1e-9 && lostOnly.PatrolTrips == 0, "PS-ALLOW",
                  "twelve lost trips leave the allowance at the guests' measure");
            // r60 task 3: with that allowance, a from-home replacement (own trip allowance + the move) still stands in line at Lift 4 (LastBoard
            // 22:40, 1,173 m) when the drop is seen up to this hour; at the capped 6.00 h only until the earlier hour
            double moveH = R.MoveHours(LiftMoveM[0]);
            double latestNew = LiftLb[0] - moveH - nbAllow, latestOld = LiftLb[0] - moveH - R.TripCapHours;
            uint frLb = R.Frames(LiftLb[0]);
            Check(R.CanStillReach(R.Frames(latestNew - 0.05), nbAllow, R.MoveFrames(LiftMoveM[0]), frLb) &&
                  !R.CanStillReach(R.Frames(latestNew + 0.05), nbAllow, R.MoveFrames(LiftMoveM[0]), frLb) && latestNew > latestOld + 2.0, "PS-REPLACE",
                  $"night B numbers: a from-home rescue of Lift 4 is possible until {latestNew:0.00} h at the measured {nbAllow:0.00} h allowance (until {latestOld:0.00} h at the 6.00 h cap)");
            Report.Add($"PS-ALLOW r59 night B recomputed: allowance {nbAllow:0.00} h (main: 6.00 h); from-home rescue at Lift 4 possible until {latestNew:0.00} h (main {latestOld:0.00} h)");
            Report.Add($"PS-ALLOW guest door-to-arrival means (capped cells): Feb {hF / nF:0.00} h over {nF}, Mar {hM / nM:0.00} h over {nM}, Apr {hA / nA:0.00} h over {nA}; " +
                       $"allowance = clamp(max({R.TripMargin} x mean, patrol slowest), {R.TripFloorHours}, {R.TripCapHours}) h, {R.TripCapHours} h before anything is measured");
        }

        // ---------------------------------------------------------------- PS-R56 (r57)
        // The three r56 nights from the logged numbers. r54 (the logged call 17:36, a 1.5 h trip allowance) reproduces the logged boards
        // 5 / 0 / 4. r57: the memory sees what the session saw (night 0's six picks after the load at 20:21, called at 20:24: one walk of 1.17 h,
        // five still away at LastBoard; then each night's guest day and the replayed nights before it), the allowance from it, the roster
        // before the day shift's earliest end (15:00), each called-in pick at its lift's due, each pick with its logged trip.
        private static void Replay56()
        {
            var mem = new R.TripMemory();
            // night 0 (2028-01, no guest trip measured): called at once after the load, the same under r57; its patrol samples as logged
            mem.NotePatrol(R.PatrolTripSample(H(21, 37) - H(20, 27), true));
            foreach ((double sent, double lost) in new[] { (H(20, 30), H(22, 16)), (H(20, 27), H(22, 40)), (H(20, 28), H(22, 40)), (H(20, 29), H(22, 40)), (H(20, 30), H(23, 2)) })
                mem.NotePatrol(R.PatrolTripSample(lost - sent, false));
            var nights = new[] { ("A", NightA, TripsFeb, 5), ("B", NightB, TripsMar, 0), ("C", NightC, TripsApr, 4) };
            var rep = new System.Text.StringBuilder();
            int day = 2;
            bool oldOk = true, newOk = true;
            int[] newBoards = new int[3];
            double rosterB = double.NaN, allowB = double.NaN;
            double[] roomB = null, boundB = null;
            for (int i = 0; i < nights.Length; i++)
            {
                (string name, Pk[] picks, double[][] cells, int logged) = nights[i];
                DaySum(cells, out int n, out double h);
                mem.NoteGuests(day++, n, h);   // the day's line (the plan at 13:00 sees the morning's part: the full day stands in for it)
                double allow = mem.AllowanceHours;
                string src = mem.Text();
                int old = ReplayNight(picks, false, R.TripAllowanceHours, new R.TripMemory(), out _, out _, out _);
                int now = ReplayNight(picks, true, allow, mem, out double roster, out double[] room, out double[] bound);
                newBoards[i] = now;
                oldOk &= old == logged;
                if (name == "B")
                {
                    rosterB = roster;
                    allowB = allow;
                    roomB = room;
                    boundB = bound;
                }
                else
                    newOk &= now >= 5;
                rep.Append($" | night {name}: logged {logged}, r54 replay {old}, r57 {now} of {picks.Length} ({src}; roster {roster:0.00} h, " +
                           $"Lift 4's called-in due {Math.Max(roster, R.NeedHourOf(LiftLb[0], LiftMoveM[0], allow)):0.00} h)");
            }
            Check(oldOk, "PS-R56", "the replay under r54 (call 17:36, 1.5 h allowance) reproduces the logged boards 5 / 0 / 4");
            Check(newOk && newBoards[0] >= 5 && newBoards[2] == 6, "PS-R56",
                  $"r57 boards {newBoards[0]} of 6 on night A and {newBoards[2]} of 6 on night C from their logged trips (r54: 5 and 4)");
            // night B: all six trips never reached their target (4.5-5.3 h after the send, logged): no allowance can be proven from them. r57
            // gives each of them more room, and its roster comes while the whole day shift is on duty (an on-duty pick's trip is the carrier's
            // walk: 0.53 h on night C), so night B boards one patroller per day-shift worker at work, up to 6. r60: the lost trips are no sample, so the
            // allowance is the guests' (4.68 h) and the gain over the proven-exceeded hours is smaller than with the old 6 h cap (0.25 h, not 1.0 h)
            double minGain = double.MaxValue;
            for (int i = 0; i < roomB.Length; i++)
                minGain = Math.Min(minGain, roomB[i] - boundB[i]);
            Check(minGain >= 0.25 && rosterB <= R.EarliestDayShiftEndHour(0.6833f) - R.ShiftEndMarginHours + 1e-9 && OnDutyShare(rosterB, 0.0) == 1.0,
                  "PS-R56", $"night B: every called-in trip gets at least {minGain:0.00} h more room than it was proven to exceed, and the roster " +
                  $"({rosterB:0.00} h) finds the whole day shift on duty (vanilla shift model)");
            // the expected day shift at work: the same carrier's day-close call at 14:11 (hub-shots log 2026-12-08, r20 lead 0.5 h; the vanilla
            // model has all of the day shift on duty then) found 8 of its 52 staff on duty: a share of 8/52 at work that day; r56's carrier has 30
            double gullyH = SkiLiftDayRules.RideFrames(1284f, 2.5f) / FramesPerHour;
            double dayCloseCall = CallHourWith(R20CallLeadHours, 16.5, gullyH);
            double share = 8.0 / 52.0 / OnDutyShare(dayCloseCall, 0.0);
            double atLeast5 = 0.0;
            for (int d = 5; d <= 30; d++)
                atLeast5 += Binomial(30, d, share);
            Check(Math.Abs(dayCloseCall - H(14, 11)) < 2.0 / 60.0 && OnDutyShare(dayCloseCall, 0.0) == 1.0, "PS-R56",
                  $"the measured day-shift share comes from a call at {dayCloseCall:0.00} h, when the vanilla model has the whole day shift on duty");
            Report.Add($"PS-R56 r56 nights replayed{rep} | night B: room {string.Join("/", Array.ConvertAll(roomB, r => r.ToString("0.0")))} h for trips logged " +
                       $"over {string.Join("/", Array.ConvertAll(boundB, b => b.ToString("0.0")))} h (allowance {allowB:0.00} h); the roster at {rosterB:0.00} h finds the day shift: " +
                       $"{30 * share:0.0} of 30 at work expected (8 of 52 at the 14:11 day-close call), P(5 or more) {atLeast5:P0}; each one boards (0.53 h carrier walk)");
        }

        private static double Binomial(int n, int k, double p)
        {
            double c = 1.0;
            for (int i = 1; i <= k; i++)
                c = c * (n - k + i) / i;
            return c * Math.Pow(p, k) * Math.Pow(1.0 - p, n - k);
        }

        // ---------------------------------------------------------------- PS-CITY (r57)
        // Two made-up cities on Corwen's lifts (Lift 4: LastBoard 22:40, a 1,173 m move). Fast transit: guests arrive in 0.3-0.9 h, staff
        // in 0.3-1.4 h. No transit: guests walk or drive (0.8-3.0 h), staff walk 900-1,500 m at the guests' pace over a 1.3 path factor
        // (3.8-6.4 h), nobody on duty. Night 1 learns from its own trips; night 2 boards.
        private static void Cities()
        {
            double gully = SkiLiftDayRules.RideFrames(1284f, 2.5f) / FramesPerHour;
            double dayEnd = R.EarliestDayShiftEndHour(0.6833f);
            int cityLost = 0;
            int Night(R.TripMemory mem, double[] trips, out double allow, out double due)
            {
                allow = mem.AllowanceHours;
                double tripCall = R.CallHourFor(21.0, gully, R.NeedHourOf(LiftLb[0], LiftMoveM[0], allow));
                double roster = R.RosterCallHour(21.0, tripCall, dayEnd);
                due = Math.Max(roster, tripCall);
                int boards = 0;
                foreach (double t in trips)
                {
                    bool ok = due + t + R.MoveHours(LiftMoveM[0]) < LiftLb[0];
                    if (ok)
                        boards++;
                    mem.NotePatrol(R.PatrolTripSample(ok ? t : LiftLb[0] - due, ok));
                    if (!ok)
                        cityLost++;
                }
                return boards;
            }
            // fast transit
            var fast = new R.TripMemory();
            R.GuestDaySum(new[] { 40, 80, 80 }, new[] { 40 * 0.3, 80 * 0.2, 80 * 0.3 }, new[] { 0.0, 0.0, 80 * 0.3 }, new[] { 0.0, 80 * 0.4, 80 * 0.3 },
                          new[] { 0.0, 0.0, 0.0 }, out int fn, out double fh);
            fast.NoteGuests(1, fn, fh);
            double[] fastTrips = { 0.3, 0.6, 0.8, 1.0, 1.2, 1.4 };
            int f1 = Night(fast, fastTrips, out double fastAllow, out double fastDue);
            Check(f1 == 6 && fastAllow == R.TripFloorHours && Math.Abs(fastDue - R.CallHourOf(21.0, gully)) < 1e-9, "PS-CITY",
                  $"fast transit (guests {fh / fn:0.00} h): the floor allowance {fastAllow} h, called-in picks at the r47 call {fastDue:0.00} h, 6 of 6 board");
            // every called-in trip up to the allowance + the ready slack boards at the fast city's due
            Check(fastDue + R.TripFloorHours + R.ReadySlackHours - 0.01 + R.MoveHours(LiftMoveM[0]) < LiftLb[0], "PS-CITY",
                  "a called-in trip of the allowance + the ready slack still boards");
            // no transit
            var walk = new R.TripMemory();
            R.GuestDaySum(new[] { 60, 90, 30 }, new[] { 60 * 0.8, 90 * 0.3, 30 * 3.0 }, new[] { 0.0, 0.0, 0.0 }, new[] { 0.0, 90 * 1.1, 0.0 },
                          new[] { 0.0, 0.0, 0.0 }, out int wn, out double wh);
            walk.NoteGuests(1, wn, wh);
            var walkTrips = new double[6];
            for (int i = 0; i < 6; i++)
                walkTrips[i] = 1.3 * (900.0 + 120.0 * i) / (SkiLiftDayRules.WalkMps * 3600.0 * FramesPerHour / (SkiLiftDayRules.FramesPerSecond * 3600.0));
            int w1 = Night(walk, walkTrips, out double walkAllow1, out double walkDue1);
            walk.NoteGuests(2, wn, wh);
            int w2 = Night(walk, walkTrips, out double walkAllow2, out double walkDue2);
            // r60: every called-in trip of this city is lost, and a lost trip is no sample: night 2 learns nothing from it (before: a lower bound
            // x the margin raised the allowance toward the cap). Known limit of the r60 rule: a city whose staff never arrive stays at the guests' measure
            Check(w1 == 0 && w2 == 0 && walkAllow2 == walkAllow1 && walkDue2 == walkDue1 && cityLost == 6 * 2, "PS-CITY",
                  $"no transit: night 1 boards {w1} of 6 (allowance {walkAllow1:0.00} h from the guests), night 2 {w2} of 6 (allowance {walkAllow2:0.00} h: lost trips are not measured, {cityLost} lost)");
            Report.Add($"PS-CITY fast transit: guests {fh / fn:0.00} h, allowance {fastAllow:0.00} h, due {fastDue:0.00} h, {f1} of 6 | no transit: staff walks " +
                       $"{walkTrips[0]:0.0}-{walkTrips[5]:0.0} h, guests {wh / wn:0.00} h; night 1 allowance {walkAllow1:0.00} h due {walkDue1:0.00} h: {w1} of 6; " +
                       $"night 2 allowance {walkAllow2:0.00} h due {walkDue2:0.00} h: {w2} of 6 (and the day shift on duty at the {R.RosterCallHour(21.0, 17.68, dayEnd):0.00} h roster)");
        }

        // ---------------------------------------------------------------- PS-DUTY, PS-REPLACE (r57)
        private static void DutyAndReplace()
        {
            double dayEnd = R.EarliestDayShiftEndHour(0.6833f);
            Check(dayEnd == 15.0 && R.EarliestDayShiftEndHour(0.75f) == 17.0 && double.IsNaN(R.EarliestDayShiftEndHour(0f)), "PS-DUTY",
                  $"the day shift's earliest end from m_WorkDayEnd 0.6833: {dayEnd} h (vanilla's offsets, rounded to the hour)");
            Check(R.RosterCallHour(21.0, 17.68, dayEnd) == dayEnd - R.ShiftEndMarginHours && R.RosterCallHour(21.0, 14.0, dayEnd) == 14.0 &&
                  R.RosterCallHour(16.5, 13.18, dayEnd) == 13.18 && R.RosterCallHour(14.5, 13.0, dayEnd) == 13.0 &&
                  R.RosterCallHour(21.0, 17.68, double.NaN) == 17.68 && R.RosterCallHour(23.5, 18.0, 15.0) == 23.5 - R.MaxWalkCallLeadHours, "PS-DUTY",
                  "the roster: before the day shift's earliest end for a night close, the trips' call when earlier, a day close unchanged, the 8 h cap");
            Check(OnDutyShare(dayEnd - R.ShiftEndMarginHours, 0.0) == 1.0 && OnDutyShare(17.6, 0.0) == 0.0, "PS-DUTY",
                  "the vanilla shift model: the whole day shift on duty at the r57 roster, none at r54's 17:36 call");
            Check(R.DutyDueHour(14.75, 17.68, 15.0) == 14.75 && R.DutyDueHour(14.75, 17.68, 17.0) == 16.75 && R.DutyDueHour(13.18, 15.0, 16.0) == 15.0 &&
                  R.DutyDueHour(14.75, 17.68, double.NaN) == 14.75 && R.DutyDueHour(16.0, 15.0, 16.1) == 16.0, "PS-DUTY",
                  "an on-duty pick leaves at its lift's call or just before its own shift ends, never before the roster");
            Check(Math.Abs(R.HoursToShiftEnd(16.0 / 24.0, 14.75) - 1.25) < 1e-9 && Math.Abs(R.HoursToShiftEnd(0.0, 20.0) - 4.0) < 1e-9 &&
                  double.IsNaN(R.HoursToShiftEnd(1.5, 10.0)), "PS-DUTY", "the hours to a shift's end wrap at midnight");
            // replacement rules
            uint sent = 9000000u, lb = sent + R.Frames(6.0);
            Check(R.StuckAtHome(true, false, sent, sent + R.Frames(R.StuckHomeHours)) && !R.StuckAtHome(true, false, sent, sent + R.Frames(R.StuckHomeHours) - 64u) &&
                  !R.StuckAtHome(false, false, sent, sent + R.Frames(1.0)) && !R.StuckAtHome(true, true, sent, sent + R.Frames(1.0)), "PS-REPLACE",
                  "still at home: at home, never left, StuckHomeHours after the call (each condition alone)");
            // Lift 4 at a 5 h allowance: sent at LastBoard - slack - move - 5 h; the check at half the allowance
            uint move = R.MoveFrames(LiftMoveM[0]);
            uint lb4 = sent + R.Frames(R.ReadySlackHours + 5.0) + move;
            uint check = R.BehindCheckAt(sent, 5.0);
            Check(check == sent + R.Frames(2.5) && R.ClearlyBehind(check, lb4, move, 5.0, 1300f, 1400f) && !R.ClearlyBehind(check, lb4, move, 5.0, 400f, 1400f) &&
                  !R.ClearlyBehind(check, lb4, move, 5.0, 1300f, float.NaN) && !R.ClearlyBehind(check, lb4, move, 5.0, 1300f, 0f), "PS-REPLACE",
                  "clearly behind at half the allowance: 1,300 of 1,400 m to go is late at the allowance's pace, 400 m is not; a bad distance never");
            string within = R.BehindText("17:31", 994f, 1402f, 7.73), farther = R.BehindText("17:31", 981f, 816f, 6.0);
            Check(within == "clearly behind at 17:31: 994 of 1402 m still to go in a straight line, 7.73 h allowed" &&
                  farther == "clearly behind at 17:31: 981 m from the target in a straight line, farther than its home (816 m), 6.00 h allowed",
                  "PS-REPLACE", $"the behind text never reads more left than the trip: '{within}' / '{farther}'");
            Check(R.CanStillReach(sent, 1.5, move, sent + R.Frames(1.5) + move + 1u) && !R.CanStillReach(sent, 1.5, move, sent + R.Frames(1.5) + move) &&
                  R.CanStillReach(sent, 5.0, 0u, lb) && !R.CanStillReach(sent, 6.0, 0u, lb), "PS-REPLACE",
                  "a replacement goes only when its own trip and the move end before LastBoard (TakePatroller refuses at it)");
            Report.Add($"PS-DUTY roster {R.RosterCallHour(21.0, 17.68, dayEnd):0.00} h for a 21:00 close (day shift ends from {dayEnd:0} h); PS-REPLACE stuck at home " +
                       $"{R.StuckHomeHours} h, one check at {R.BehindCheckShare:P0} of the allowance, at most the area's patrol jobs a day");
        }

        // ---------------------------------------------------------------- r64: PS-R63, PS-INTIME, PS-STANDBY, PS-SHIFT, PS-COUNT
        // Field facts: docs/research/field/2026-12-09/r63-check/logs (SkiResortMod.Mod-nightC.log holds the load night and nights A-C) and
        // r59-check/logs, the "Patrol [call]" and "Patrol [patroller]" lines. Lifts as in PS-R56: 410211 LastBoard 22:40 / 1,173 m move,
        // 116115 23:02 / 49 m, 137663 22:16 / 152 m; 410211 and 116115 share the target (the Welcome Sign), 137663 walks from a lodge.

        /// <summary>One logged called-in trip: the call to the target (h), the end of its move to the line (readyAt, h), its lift's LastBoard
        /// (h); NaN trip = never at its target.</summary>
        private static (double trip, double ready, double lb) Tr(double trip, double ready, double lb) => (trip, ready, lb);

        /// <summary>Feeds a night's called-in trips to the memory under main's rule (an arrival is a sample) or r64's (in line by the plan's
        /// ready time); returns the samples it counted.</summary>
        private static int Feed(R.TripMemory mem, bool r64, params (double trip, double ready, double lb)[] trips)
        {
            int n = 0;
            foreach ((double trip, double ready, double lb) in trips)
            {
                bool arrived = !double.IsNaN(trip);
                bool ok = arrived && (!r64 || R.InTime(R.Frames(ready), R.Frames(lb)));
                if (!double.IsNaN(R.PatrolTripSample(arrived ? trip : 0.0, ok)))
                    n++;
                mem.NotePatrol(R.PatrolTripSample(arrived ? trip : 0.0, ok));
                if (arrived && !ok)
                    mem.NotePatrolLate();
                else if (!arrived)
                    mem.NotePatrolLost();
            }
            return n;
        }

        private static void Ratchet63()
        {
            double lb4 = H(22, 40), lb1 = H(23, 2), lb3 = H(22, 16);
            var load = new[] { Tr(1.30, H(22, 56), lb4), Tr(double.NaN, 0, lb3), Tr(double.NaN, 0, lb4), Tr(double.NaN, 0, lb4), Tr(double.NaN, 0, lb4), Tr(double.NaN, 0, lb1) };
            // night A: 130359 16:42 -> 18:04, 458099 0.01 h, 529322 17:37 -> 20:08 (lift 116115), 76609 4.70 h in line 22:37 (swept 0)
            var nightA = new[] { Tr(H(18, 4) - H(16, 42), H(20, 40), lb4), Tr(0.01, H(20, 16), lb3), Tr(H(20, 8) - H(17, 37), H(21, 2), lb1), Tr(4.70, H(22, 37), lb4) };
            // night B: 150894 1.13 h, 529322 5.79 h at its target 21:37 (move ends 22:49, refused late), 467328 and 129080 never at the target
            var nightB = new[] { Tr(1.13, H(20, 40), lb4), Tr(5.79, H(22, 49), lb4), Tr(double.NaN, 0, lb3), Tr(double.NaN, 0, lb1) };
            double[] logged = { 3.81, 4.70, 5.79 };
            var allow = new double[2][];
            for (int rule = 0; rule < 2; rule++)
            {
                bool r64 = rule == 1;
                var mem = new R.TripMemory();
                allow[rule] = new double[3];
                // the guests as the [call] lines pooled them: A 3.048 h over 68 (x 1.25 = 3.81), B 3.43 over 251, C 3.82 over 461
                mem.NoteGuests(1, 68, 68 * 3.048);
                Feed(mem, r64, load);
                allow[rule][0] = mem.AllowanceHours;
                Feed(mem, r64, nightA);
                mem.NoteGuests(2, 251 - 68, 251 * 3.43 - 68 * 3.048);
                allow[rule][1] = mem.AllowanceHours;
                Feed(mem, r64, nightB);
                mem.NoteGuests(3, 461 - 251, 461 * 3.82 - 251 * 3.43);
                allow[rule][2] = mem.AllowanceHours;
            }
            bool reproduced = true;
            for (int i = 0; i < 3; i++)
                reproduced &= Math.Abs(allow[0][i] - logged[i]) < 0.006;
            Check(reproduced, "PS-R63", $"main's rule (an arrival is a sample) reproduces the logged ratchet {allow[0][0]:0.00} -> {allow[0][1]:0.00} -> {allow[0][2]:0.00} h (logged 3.81 -> 4.70 -> 5.79)");
            double gB = R.TripMargin * 3.43, gC = R.TripMargin * 3.82;
            Check(Math.Abs(allow[1][0] - 3.81) < 0.006 && Math.Abs(allow[1][1] - gB) < 1e-9 && Math.Abs(allow[1][2] - gC) < 1e-9 &&
                  allow[1][1] < allow[0][1] - 0.4 && allow[1][2] < allow[0][2] - 1.0, "PS-R63",
                  $"r64 (a sample only when in line by LastBoard - {R.ReadySlackHours} h): {allow[1][0]:0.00} -> {allow[1][1]:0.00} -> {allow[1][2]:0.00} h, the guests' measure each night (no ratchet)");
            // the two trips main counted: 76609 (in line 22:37 for LastBoard 22:40, swept 0) and 529322 (refused late) are not in time
            Check(!R.InTime(R.Frames(H(22, 37)), R.Frames(lb4)) && !R.InTime(R.Frames(H(22, 49)), R.Frames(lb4)) &&
                  R.InTime(R.Frames(H(21, 40)), R.Frames(lb4)) && !R.InTime(R.Frames(H(21, 41)), R.Frames(lb4)) && R.InTime(R.Frames(H(20, 40)), R.Frames(lb4)), "PS-R63",
                  "in time: in line by LastBoard - ReadySlackHours (21:40 for Lift 4); 22:37 and the refused 22:49 are late");
            var txt = new R.TripMemory();
            txt.NoteGuests(1, 68, 68 * 3.048);
            Feed(txt, true, nightB);
            Check(txt.Text().Contains("patrol slowest in time 1.13 h of 1, 1 late, 2 lost (not counted)"), "PS-R63", "the [call] text names the in-time, late and lost trips: " + txt.Text());
            // a from-home rescue for Lift 4 (1,173 m move): the latest send at each night-B allowance
            double move = R.MoveHours(LiftMoveM[0]);
            Report.Add($"PS-R63 allowance by night A / B / C: main {allow[0][0]:0.00} / {allow[0][1]:0.00} / {allow[0][2]:0.00} h (logged), r64 {allow[1][0]:0.00} / " +
                       $"{allow[1][1]:0.00} / {allow[1][2]:0.00} h; night B's latest from-home rescue for Lift 4: main {lb4 - move - allow[0][1]:0.00} h, r64 {lb4 - move - allow[1][1]:0.00} h " +
                       "(r63 asked at 18:11 and 19:38: still too late; the standby and the late roster carry those nights)");
        }

        private static void InTimeBound()
        {
            // Seeded: a city whose called-in trips are heavy-tailed (0.5-12 h), 60 nights, 6 trips a night, each sent at its due hour for the
            // night's allowance. r64: a counted trip never exceeds the allowance it was sent with, so the allowance stays at the guests'
            // measure; main's rule climbs to the cap.
            var rng = new Random(64);
            double guests = 2.9, start = R.TripMargin * guests;
            var memOld = new R.TripMemory();
            var memNew = new R.TripMemory();
            memOld.NoteGuests(1, 200, 200 * guests);
            memNew.NoteGuests(1, 200, 200 * guests);
            bool bound = true;
            double maxNew = 0.0, maxOld = 0.0;
            for (int night = 0; night < 60; night++)
            {
                foreach (R.TripMemory mem in new[] { memOld, memNew })
                {
                    bool r64 = mem == memNew;
                    double a = mem.AllowanceHours;
                    for (int i = 0; i < 6; i++)
                    {
                        int k = i % 3;
                        double lb = LiftLb[k], mv = R.MoveHours(LiftMoveM[k]);
                        double due = R.NeedHourOf(lb, LiftMoveM[k], a);
                        double u = rng.NextDouble();
                        double trip = 0.5 + 11.5 * u * u * u;
                        double ready = Math.Max(lb - 2.0, due + trip + mv);
                        bool arrived = due + trip < lb;   // later: Lost at LastBoard, never at its target (no sample since r60)
                        bool ok = arrived && (!r64 || R.InTime(R.Frames(ready), R.Frames(lb)));
                        if (r64 && ok && trip > a + 1.0 / 60.0)
                            bound = false;
                        mem.NotePatrol(R.PatrolTripSample(trip, ok));
                    }
                    double next = mem.AllowanceHours;
                    if (r64)
                        maxNew = Math.Max(maxNew, next);
                    else
                        maxOld = Math.Max(maxOld, next);
                }
            }
            Check(bound && Math.Abs(maxNew - start) < 1e-9 && maxOld >= R.TripCapHours - 0.25, "PS-INTIME",
                  $"60 seeded nights of 0.5-12 h trips: a counted trip never exceeds its own allowance; r64 stays at {maxNew:0.00} h (the guests' " +
                  $"{start:0.00} h), main's rule reaches {maxOld:0.00} h (cap {R.TripCapHours} h)");
            Report.Add($"PS-INTIME 60 seeded nights, 6 trips each of 0.5-12 h: allowance max r64 {maxNew:0.00} h (guests x {R.TripMargin} = {start:0.00} h), main's rule {maxOld:0.00} h");
        }

        private static void Standby()
        {
            Check(R.StandbyCount(5, 13) == 5 && R.StandbyCount(5, 2) == 2 && R.StandbyCount(0, 9) == 0 && R.StandbyCount(4, -1) == 0 &&
                  R.StandbyPerCalledIn == 1, "PS-STANDBY", "one standby per pick from home, at most the staff still free at home");
            uint F(double h) => R.Frames(h);
            uint Mv(float m) => R.MoveFrames(m);
            // lift order at the Welcome Sign: [0] 410211 (LastBoard 22:40, 1,173 m), [1] 116115 (23:02, 49 m)
            var lb = new List<uint> { F(H(22, 40)), F(H(23, 2)) };
            var mv = new List<uint> { Mv(1173f), Mv(49f) };
            Check(R.ChooseLift(new List<int> { 1, 1 }, lb, mv, 0, F(H(19, 0))) == 0, "PS-STANDBY", "its own lift when that needs one and is reachable");
            Check(R.ChooseLift(new List<int> { 0, 1 }, lb, mv, 0, F(H(19, 0))) == 1, "PS-STANDBY", "another lift at the target when its own has its patrollers");
            Check(R.ChooseLift(new List<int> { 0, 0 }, lb, mv, 0, F(H(19, 0))) == R.StandDown &&
                  R.ChooseLift(new List<int> { 0, -1 }, lb, mv, 1, F(H(19, 0))) == R.StandDown, "PS-STANDBY", "stands down when no lift at its target needs one");
            Check(R.ChooseLift(new List<int> { 1, 1 }, new List<uint> { F(H(23, 2)), F(H(22, 40)) }, new List<uint> { 0u, 0u }, -1, F(H(19, 0))) == 1 &&
                  R.ChooseLift(new List<int> { 1, 1 }, new List<uint> { F(H(22, 40)), F(H(22, 40)) }, new List<uint> { 0u, 0u }, -1, F(H(19, 0))) == 0,
                  "PS-STANDBY", "a standby takes the lift with the earliest LastBoard (ties: the lower index)");
            Check(R.ChooseLift(new List<int> { 1, 1 }, lb, mv, 0, F(H(23, 30))) == 0, "PS-STANDBY",
                  "its own lift when one needs it but none is reachable (the take refuses it as late)");
            // r63 night B, 21:37: 529322 at the sign for 410211 (468496, 464315 on duty and 150894 in line: short 1, its own), move ends 22:49
            // after LastBoard 22:40; 116115's pick 129080 still on its way (a called-in pick on its way covers nothing): r64 takes 116115
            int b = R.ChooseLift(new List<int> { 1, 1 }, lb, mv, 0, F(H(21, 37)));
            Check(b == 1 && !SkiLiftDayRules.AtOrAfter(F(H(21, 37)) + Mv(49f), lb[1]), "PS-STANDBY",
                  "r63 night B: 529322 (late for Lift 4 at 21:37) takes 116115 at the same target; 5 patrollers board instead of the logged 4");
            // r63 night A, 21:25: 76609 at the sign, 410211 covered by 4 (2 on duty + 130359 + the replacement 472947), 116115 by 529322 in line
            Check(R.ChooseLift(new List<int> { 0, 0 }, lb, mv, 0, F(H(21, 25))) == R.StandDown, "PS-STANDBY",
                  "r63 night A: 76609 (in line 22:37, swept 0) stands down at its target instead");
            // the odds from the logged called-in trips of the counted nights (load nights left out): in line by LastBoard - 1 h or not
            // r59 A: 128195 lost, 475169 21:02 / 23:02, 76609 22:20 / 22:40; B: 130359 lost, 130462 21:02 / 23:02, 468838 lost, 475169 20:40 / 22:40,
            // 472947 20:40 / 22:40; C: 472947 20:37 / 22:16. r63 A: 130359, 458099, 529322 in time, 76609 late; B: 150894 in time, 529322 late,
            // 467328 and 129080 lost; C: 130359 and 129080 in time, 393048 late.
            bool[] logged = { false, true, false, false, true, false, true, true, true, true, true, true, false, true, false, false, false, true, true, false };
            int inTime = 0;
            foreach (bool t in logged)
                if (t)
                    inTime++;
            double q = inTime / (double)logged.Length;
            var rep = new System.Text.StringBuilder();
            bool better = true;
            for (int k = 2; k <= 6; k++)
            {
                double alone = Math.Pow(q, k), with = 0.0;
                for (int j = k; j <= 2 * k; j++)
                    with += Binomial(2 * k, j, q);
                better &= with >= 2.0 * alone && with >= 0.7;
                rep.Append($" {k} from home: {alone:P0} -> {with:P0};");
            }
            Check(logged.Length == 20 && inTime == 11 && better, "PS-STANDBY",
                  $"{inTime} of {logged.Length} logged called-in trips were in time (q {q:0.00}); every pick from home covered:{rep}");
            Report.Add($"PS-STANDBY q = {inTime}/{logged.Length} = {q:0.00} (r59 + r63 counted nights); P(every pick from home covered) without -> with one standby each:{rep} " +
                       "r63 replays: night B 4 -> 5 boarded (529322 takes 116115), night A 76609 stands down");
        }

        /// <summary>(r64) Vanilla's share of workers who go to work today: WorkerSystem.IsTodayOffDay (1.7.0f1 WorkerSystem.cs:371-380) works
        /// a day when Random(seed + day).NextInt(100) &lt;= min(40, RoundToInt(100 / max(1, sqrt(m_TrafficReduction x population)))),
        /// m_TrafficReduction 0.0004 (EconomyPrefab.cs:98); CitizenBehaviorSystem.cs:874 and the go-to-work job (WorkerSystem.cs:109) read it.</summary>
        private static double WorkTodayShare(double population)
        {
            int num = Math.Min(40, (int)Math.Round(100.0 / Math.Max(1.0, Math.Sqrt(0.0004 * population)), MidpointRounding.ToEven));
            return (num + 1) / 100.0;
        }

        private static void ShiftMix()
        {
            // the hire draw (FindJobSystem.cs:342-350): evening with m_EveningShiftProbability, night with m_NightShiftProbability, else
            // day; our lodges carry 0.3 / 0, the Welcome Sign 0 / 0 (gamedata-mirror). The work-day draw is the citizen's, not the shift's.
            Check(Math.Abs(WorkTodayShare(10000) - 0.41) < 1e-9 && Math.Abs(WorkTodayShare(100000) - 0.17) < 1e-9 && Math.Abs(WorkTodayShare(250000) - 0.11) < 1e-9,
                  "PS-SHIFT", "vanilla's work-day share: 41 % up to about 16,000 people, 17 % at 100,000, 11 % at 250,000");
            const int staff = 30;
            double roster = R.EarliestDayShiftEndHour(0.6833f) - R.ShiftEndMarginHours;   // 14:45
            bool capped = true, sumIsAttendance = true;
            var rep = new System.Text.StringBuilder();
            foreach (double pop in new[] { 10000.0, 50000.0, 100000.0, 300000.0, 1000000.0 })
            {
                double p = WorkTodayShare(pop);
                rep.Append($" pop {pop / 1000:0}k ({p:P0} at work):");
                foreach (double eve in new[] { 0.0, 0.3, 1.0 })
                {
                    double OnDuty(double h) => staff * p * ((1.0 - eve) * OnDutyShare(h, 0.0) + eve * OnDutyShare(h, 0.33));
                    for (double h = 0.0; h < 24.0; h += 0.25)
                        capped &= OnDuty(h) <= staff * p + 1e-9;
                    double dayAtRoster = staff * p * (1.0 - eve) * OnDutyShare(roster, 0.0);
                    double eveLater = staff * p * eve * OnDutyShare(19.0, 0.33);
                    sumIsAttendance &= Math.Abs(dayAtRoster + eveLater - staff * p) < 1e-9;
                    rep.Append($" evening {eve:0.#}: {dayAtRoster:0.0} at 14:45 + {eveLater:0.0} at 19:00, {OnDuty(22.0):0.0} at 22:00;");
                }
            }
            Check(capped && sumIsAttendance, "PS-SHIFT",
                  "for every shift mix the staff on duty at any hour are at most the day's attendance (30 x share), and the day shift at the " +
                  "14:45 roster plus the evening shift at 19:00 add up to exactly that: an evening share moves the on-duty staff in time, it adds none");
            double needShare = 6.0 / staff;
            Report.Add($"PS-SHIFT expected on duty of {staff} staff:{rep} 6 patrollers from on-duty staff alone need a share of {needShare:P0} " +
                       $"(cities under about 70,000 people on an average day)");
        }

        private static void Count()
        {
            Check(R.ReplacementText(2, 4) == "2 replacement(s) (4 asked)" && R.ReplacementText(1, 2) == "1 replacement(s) (2 asked)" &&
                  R.ReplacementText(3, 3) == "3 replacement(s)" && R.ReplacementText(0, 0) == "0 replacement(s)", "PS-COUNT",
                  "the [sweep] line counts the replacements that went and names the asked ones (r63 night B: 2 of 4)");
            string s = File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiPatrolSweepSystem.cs"));
            string sendSrc = Body(s, "private void CallSend(", "private void SendTo(");
            Check(s.Contains("PatrolSweepRules.ReplacementText(area.ReplacedSent, area.Replacements)") && s.Contains("area.ReplacedSent++;") &&
                  s.Contains("bool inTime = PatrolSweepRules.InTime(p.ReadyAt, p.LastBoard);") &&
                  s.Contains("if ((p.CalledIn || p.Standby) && !TakeNeededLift(p, ct2.m_Position, now))") &&
                  sendSrc != null && sendSrc.IndexOf("OnDutyInstead(area, ref s, now, hour)", StringComparison.Ordinal) > 0 &&
                  sendSrc.IndexOf("OnDutyInstead(", StringComparison.Ordinal) < sendSrc.IndexOf("AskCar(s.Citizen)", StringComparison.Ordinal), "PS-SRC",
                  "r64: the replacements that went, the in-time sample, the lift choice at the target, the late roster before the car ask");
            // r67: a StoodDown patroller is final (night C: logged again as "Lost: creature gone", counted as lost); the late roster's wording
            // does not promise the swapped pick stays home (it is still free for a replacement); a patroller's line names its trail handouts
            string watch = Body(s, "private void Watch(", "private bool TryTake(");
            Check(watch != null && Regex.IsMatch(watch, @"if \(p\.Stage == Stage\.Done \|\| p\.Stage == Stage\.Lost \|\| p\.Stage == Stage\.StoodDown\)"), "PS-STOOD",
                  "r67: Watch skips a StoodDown patroller (no second [patroller] line, no Lost count)");
            Check(!s.Contains("from home (stays home)") && s.Contains("from home (not sent now; it stays free for a replacement)"), "PS-LATEWORD",
                  "r67: the late roster says the swapped pick is not sent now, not that it stays home");
            Check(s.Contains("; trails: {p.Trace}") && s.Contains("plain descent (") && s.Contains("left custody ({why}) with trail"), "PS-TRACE",
                  "r67: the [patroller] line names the trail given, a plain descent and a claim freed at release");
        }

        // ---------------------------------------------------------------- PS-SETTLE (r22)
        private static void Settle()
        {
            bool held = true;
            for (int p = 0; p < R.LoadSettlePasses; p++)
                held &= R.CallHeld(p, true);
            Check(held && !R.CallHeld(R.LoadSettlePasses, true), "PS-SETTLE", $"no call slice in the first {R.LoadSettlePasses} passes after a load");
            Check(R.CallHeld(R.LoadSettlePasses, false) && R.CallHeld(R.LoadSettleMaxPasses - 1, false) && !R.CallHeld(R.LoadSettleMaxPasses, false),
                  "PS-SETTLE", $"held while the warm-up runs, at most {R.LoadSettleMaxPasses} passes");
            Report.Add($"PS-SETTLE the first call slice waits {R.LoadSettlePasses}-{R.LoadSettleMaxPasses} passes after a load ({R.LoadSettlePasses * 64}-{R.LoadSettleMaxPasses * 64} frames)");
        }

        // ---------------------------------------------------------------- PS-1
        private static R.Staff Free() => new R.Staff
        {
            WorksHere = true, AtWorkplace = true, Working = true, HasHousehold = true,
        };

        private static void OnDuty()
        {
            Check(R.OnDuty(Free()), "PS-1", "a free worker inside its workplace is on duty");
            var cases = new List<(string, R.Staff)>();
            R.Staff s;
            s = Free(); s.WorksHere = false; cases.Add(("works elsewhere", s));
            s = Free(); s.AtWorkplace = false; cases.Add(("not inside", s));
            s = Free(); s.Working = false; cases.Add(("not Working", s));
            s = Free(); s.Engaged = true; cases.Add(("engaged", s));
            s = Free(); s.Sick = true; cases.Add(("sick", s));
            s = Free(); s.HasLeisure = true; cases.Add(("leisure", s));
            s = Free(); s.InMeeting = true; cases.Add(("meeting", s));
            s = Free(); s.MovingAway = true; cases.Add(("moving away", s));
            s = Free(); s.HasHousehold = false; cases.Add(("no household", s));
            s = Free(); s.BuysResource = true; cases.Add(("buying", s));
            s = Free(); s.TripsQueued = 1; cases.Add(("trip queued", s));
            foreach ((string why, R.Staff st) in cases)
                Check(!R.OnDuty(st), "PS-1", why + " must not be on duty");
            // r47: off shift at home, idle: called in (never when on duty, out, asleep or busy)
            R.Staff h = Home();
            Check(R.CalledIn(h) && !R.OnDuty(h), "PS-1", "a free worker idle at home is called in, not on duty");
            Check(!R.CalledIn(Free()), "PS-1", "a worker on duty is not called in");
            var homeCases = new List<(string, R.Staff)>();
            s = Home(); s.WorksHere = false; homeCases.Add(("works elsewhere", s));
            s = Home(); s.AtHome = false; homeCases.Add(("not at home", s));
            s = Home(); s.Idle = false; homeCases.Add(("asleep or going somewhere (a TravelPurpose)", s));
            s = Home(); s.Sick = true; homeCases.Add(("sick", s));
            s = Home(); s.HasLeisure = true; homeCases.Add(("leisure", s));
            s = Home(); s.TripsQueued = 1; homeCases.Add(("trip queued", s));
            s = Home(); s.MovingAway = true; homeCases.Add(("moving away", s));
            s = Home(); s.Engaged = true; homeCases.Add(("engaged", s));
            foreach ((string why, R.Staff st) in homeCases)
                Check(!R.CalledIn(st), "PS-1", why + " must not be called in");
        }

        private static R.Staff Home() => new R.Staff { WorksHere = true, AtHome = true, Idle = true, HasHousehold = true };

        // ---------------------------------------------------------------- PS-2
        private static void Pick()
        {
            var ranks = new List<uint> { 50, 10, 30, 10, 99 };
            var ids = new List<int> { 1, 7, 3, 4, 5 };
            var picked = new List<int>();
            R.Pick(ranks, ids, 3, picked);
            Check(picked.Count == 3 && picked[0] == 3 && picked[1] == 1 && picked[2] == 2, "PS-2",
                  $"lowest (rank, id) first: want [3,1,2], got [{string.Join(",", picked)}]");
            R.Pick(ranks, ids, 9, picked);
            Check(picked.Count == 5, "PS-2", "more jobs than staff picks every one");
            R.Pick(ranks, ids, 0, picked);
            Check(picked.Count == 0, "PS-2", "no jobs, no patroller");
            R.Pick(new List<uint>(), new List<int>(), 2, picked);
            Check(picked.Count == 0, "PS-2", "no staff on duty, no patroller");
            // stable: the same citizens in another order pick the same citizens
            var rnd = new Random(31);
            for (int t = 0; t < 200; t++)
            {
                int n = rnd.Next(1, 12);
                var r = new List<uint>();
                var id = new List<int>();
                for (int i = 0; i < n; i++)
                {
                    r.Add(R.RankOf((ushort)rnd.Next(0, 65536)));
                    id.Add(1000 + i);
                }
                int jobs = rnd.Next(0, 6);
                R.Pick(r, id, jobs, picked);
                var a = new HashSet<int>();
                foreach (int i in picked)
                    a.Add(id[i]);
                var perm = new List<int>();
                for (int i = 0; i < n; i++)
                    perm.Add(i);
                for (int i = n - 1; i > 0; i--)
                {
                    int j = rnd.Next(i + 1);
                    (perm[i], perm[j]) = (perm[j], perm[i]);
                }
                var r2 = new List<uint>();
                var id2 = new List<int>();
                foreach (int i in perm)
                {
                    r2.Add(r[i]);
                    id2.Add(id[i]);
                }
                R.Pick(r2, id2, jobs, picked);
                var b = new HashSet<int>();
                foreach (int i in picked)
                    b.Add(id2[i]);
                if (!Check(a.SetEquals(b) && a.Count == Math.Min(jobs, n), "PS-2", $"trial {t}: the pick changed with the order"))
                    break;
            }
            Check(R.RankOf(1234) == R.RankOf(1234) && R.RankOf(1234) != R.RankOf(1235), "PS-2", "RankOf: the seed alone");
        }

        // ---------------------------------------------------------------- PS-3
        private static List<IReadOnlyList<int>> Tops(params int[][] tops)
        {
            var l = new List<IReadOnlyList<int>>();
            foreach (int[] t in tops)
                l.Add(t);
            return l;
        }

        private static string Per(int[] per, int n) => "[" + string.Join(",", per, 0, n) + "]";

        private static void Spread()
        {
            int[] per = new int[8];
            // disjoint tops (3, 0, 1, 2 trails): the r18 answers stand
            var disjoint = Tops(new[] { 1, 2, 3 }, new int[0], new[] { 4 }, new[] { 5, 6 });
            int placed = R.Spread(disjoint, 2, per);
            Check(placed == 2 && per[0] == 1 && per[1] == 0 && per[2] == 0 && per[3] == 1, "PS-3",
                  $"2 patrollers go to the two lifts with most trails: got {Per(per, 4)}");
            placed = R.Spread(disjoint, 5, per);
            Check(placed == 5 && per[0] == 3 && per[1] == 0 && per[2] == 1 && per[3] == 1, "PS-3",
                  $"5: one each, then the most free trails, ties to the lower index: want [3,0,1,1], got {Per(per, 4)}");
            placed = R.Spread(disjoint, 10, per);
            Check(placed == 6 && per[0] == 3 && per[2] == 1 && per[3] == 2, "PS-3",
                  $"never more patrollers than trails at a lift: placed {placed} {Per(per, 4)}");
            placed = R.Spread(Tops(new int[0], new int[0]), 3, per);
            Check(placed == 0 && per[0] == 0 && per[1] == 0, "PS-3", "no open trail, nobody sent");
            // r20: Corwen (slot 13): Gully Express and its neighbor share 4 trails, the gondola and the tram share 1, First Time has 1
            var corwen = Tops(new[] { 1, 2, 3, 4 }, new[] { 1, 2, 3, 4 }, new[] { 5 }, new[] { 5 }, new[] { 6 });
            placed = R.Spread(corwen, 4, per);
            Check(placed == 4 && per[0] == 2 && per[1] == 0 && per[2] == 1 && per[3] == 0 && per[4] == 1, "PS-3",
                  $"Corwen, 4 patrollers: one per group of shared tops first, then the most free trails: want [2,0,1,0,1], got {Per(per, 5)}");
            placed = R.Spread(corwen, 6, per);
            Check(placed == 6 && per[0] + per[1] == 4 && per[2] + per[3] == 1 && per[4] == 1, "PS-3",
                  $"Corwen, 6 patrollers: one per trail: got {Per(per, 5)}");
            placed = R.Spread(corwen, 9, per);
            Check(placed == 6, "PS-3", $"never more patrollers than distinct trails: placed {placed}");
            var rnd = new Random(77);
            for (int t = 0; t < 500; t++)
            {
                int n = rnd.Next(1, 7);
                var tops = new List<IReadOnlyList<int>>();
                var all = new HashSet<int>();
                for (int i = 0; i < n; i++)
                {
                    var at = new List<int>();
                    int k = rnd.Next(0, 5);
                    for (int j = 0; j < k; j++)
                    {
                        int id = rnd.Next(1, 12);   // ids repeat across tops: shared trails
                        if (!at.Contains(id))
                            at.Add(id);
                    }
                    foreach (int id in at)
                        all.Add(id);
                    tops.Add(at);
                }
                // groups of tops that share a trail (the reference: a flood fill)
                var groupOf = new int[n];
                for (int i = 0; i < n; i++)
                    groupOf[i] = -1;
                int groups = 0;
                for (int i = 0; i < n; i++)
                {
                    if (groupOf[i] >= 0 || tops[i].Count == 0)
                        continue;
                    var stack = new Stack<int>();
                    stack.Push(i);
                    groupOf[i] = groups;
                    while (stack.Count > 0)
                    {
                        int a = stack.Pop();
                        for (int b = 0; b < n; b++)
                        {
                            if (groupOf[b] >= 0 || tops[b].Count == 0)
                                continue;
                            bool share = false;
                            foreach (int id in tops[a])
                                share |= ((List<int>)tops[b]).Contains(id);
                            if (share)
                            {
                                groupOf[b] = groups;
                                stack.Push(b);
                            }
                        }
                    }
                    groups++;
                }
                int p = rnd.Next(0, 12);
                int[] q = new int[n];
                placed = R.Spread(tops, p, q);
                int sum = 0;
                bool cap = true;
                var covered = new HashSet<int>();
                for (int i = 0; i < n; i++)
                {
                    sum += q[i];
                    cap &= q[i] <= tops[i].Count;
                    if (q[i] > 0)
                        covered.Add(groupOf[i]);
                }
                bool ok = sum == placed && placed == Math.Min(p, all.Count) && cap && covered.Count == Math.Min(p, groups);
                if (!Check(ok, "PS-3", $"trial {t}: p {p} -> {Per(q, n)} placed {placed}, {all.Count} trails, {groups} groups"))
                    break;
            }
        }

        // ---------------------------------------------------------------- PS-4
        private static void BoardAt()
        {
            uint g = SkiLiftDayRules.LastRideGraceFrames;
            Check(R.LastPublicArrival(1000u, 500u) == 1500u && R.LastPublicArrival(1000u, 30000u) == 1000u + g, "PS-4",
                  "the last public skier reaches a top by closing + min(ride, grace)");
            Check(R.SweepStartAt(1000u, 500u) == 1501u && R.BoardAt(1501u, 500u) == 1001u, "PS-4",
                  "a short lift alone: board one frame past the closing (as r18)");
            Check(R.BoardAt(R.SweepStartAt(1000u, 30816u), 30816u) == 1000u + g + 1u - 30816u, "PS-4",
                  "Gully Express (2.82 h): board before the closing, behind the last public chair");
            Check(R.BoardAt(R.SweepStartAt(uint.MaxValue - 10u, 50u), 50u) == unchecked(uint.MaxValue - 10u + 1u), "PS-4", "wraps like vanilla frames");
            Check(R.BoardEnd(50000u, 1000u, 900000u) == 50000u + R.Frames(R.BoardWindowHours) &&
                  R.BoardEnd(1000u, 5000u, 900000u) == 5000u + R.Frames(R.BoardWindowHours), "PS-4",
                  "the board window runs from the later of BoardAt and the patroller's own ready frame (r47)");
            Check(R.BoardEnd(1000u, 5000u, 6000u) == 6000u && R.LastBoard(100000u, 30000u) == 70000u &&
                  R.BoardEnd(uint.MaxValue - 10u, 5u, uint.MaxValue - 10u + R.Frames(5.0)) == 5u + R.Frames(R.BoardWindowHours),
                  "PS-4", "never past LastBoard (the lap cap less the ride up); wrap-safe");
            double gully = R.CallHourOf(21.0, 30816 / FramesPerHour);
            Check(Math.Abs(gully - (21.0 + 1.0 - 30816 / FramesPerHour - 1.5)) < 0.01, "PS-4",
                  $"Corwen's call: 1.5 h before Gully's first patrol boarding (19:11; r47, was 0.5 h): got {gully:0.###} h");
            Check(R.CallHourOf(21.0, 0.0) == 19.5 && R.CallHourOf(16.5, 0.5) == 15.0 && R.CallHourOf(21.0, 10.0) == 17.0 &&
                  R.CallHourOf(21.0, double.NaN) == 19.5, "PS-4", "the call: never later than 1.5 h (r47) nor earlier than 4 h before the closing");
            // the order (seeded): every day skier's last boarding is MayBoard's; the patroller (shortest ride <= the boarding rule's ride)
            // reaches its top after every public arrival at any top offering the same trails, and no public skier boards its lift after it
            var rnd = new Random(5);
            for (int t = 0; t < 2000; t++)
            {
                uint closing = (uint)rnd.Next(0, int.MaxValue);
                int lifts = rnd.Next(1, 5);
                var rides = new uint[lifts];
                for (int i = 0; i < lifts; i++)
                    rides[i] = (uint)rnd.Next(600, 40000);
                int own = rnd.Next(lifts);
                uint longest = 0;
                for (int i = 0; i < lifts; i++)
                    longest = Math.Max(longest, rides[i]);
                uint shortest = rides[own] - (uint)rnd.Next(0, (int)Math.Min(600u, rides[own]));   // the rope's ride, <= the boarding rule's
                uint at = R.BoardAt(R.SweepStartAt(closing, longest), shortest);
                bool ok = !SkiLiftDayRules.MayBoard(at, closing, rides[own]);
                for (int i = 0; i < lifts; i++)
                {
                    uint last = rides[i] <= g ? closing : closing + g - rides[i];   // MayBoard's last boarding: min(closing, closing + g - ride)
                    ok &= SkiLiftDayRules.MayBoard(last, closing, rides[i]) && !SkiLiftDayRules.MayBoard(last + 1u, closing, rides[i]);
                    ok &= (int)(at + shortest - (last + rides[i])) > 0;   // after the last public arrival at that top
                }
                if (!Check(ok, "PS-4", $"trial {t}: a skier reaches the top after the patroller (own {rides[own]}, longest {longest})"))
                    break;
            }
        }

        // ---------------------------------------------------------------- PS-5
        private static void NextTrail()
        {
            var bands = new List<sbyte> { 1, 3, 3, -1, 4 };
            var lengths = new List<float> { 900f, 400f, 700f, 1200f, 300f };
            var ids = new List<int> { 10, 11, 12, 13, 14 };
            var st = new List<PatrolTrailState>
                { PatrolTrailState.Unswept, PatrolTrailState.Unswept, PatrolTrailState.Unswept, PatrolTrailState.Unswept, PatrolTrailState.Unswept };
            Check(R.NextTrail(bands, lengths, ids, st) == 4, "PS-5", "the hardest band first (double black)");
            st[4] = PatrolTrailState.Claimed;
            Check(R.NextTrail(bands, lengths, ids, st) == 2, "PS-5", "a claimed trail is never given; same band: the longer");
            st[2] = PatrolTrailState.Swept;
            Check(R.NextTrail(bands, lengths, ids, st) == 1, "PS-5", "a swept trail is never given");
            st[1] = PatrolTrailState.Closed;
            Check(R.NextTrail(bands, lengths, ids, st) == 3, "PS-5", "a closed trail is never given; unrated reads as blue (above green)");
            st[3] = PatrolTrailState.Swept;
            Check(R.NextTrail(bands, lengths, ids, st) == 0, "PS-5", "the last unswept one");
            st[0] = PatrolTrailState.Closed;
            Check(R.NextTrail(bands, lengths, ids, st) == -1, "PS-5", "none left: -1");
            Check(R.NextTrail(new List<sbyte> { 2, 2 }, new List<float> { 500f, 500f }, new List<int> { 9, 8 },
                                new List<PatrolTrailState> { PatrolTrailState.Unswept, PatrolTrailState.Unswept }) == 1, "PS-5", "full tie: the lower id");
            Check(R.NextTrail(new List<sbyte> { 2, 2 }, new List<float> { float.NaN, 10f }, new List<int> { 1, 2 },
                                new List<PatrolTrailState> { PatrolTrailState.Unswept, PatrolTrailState.Unswept }) == 1, "PS-5", "NaN length reads 0");
        }

        // ---------------------------------------------------------------- PS-6
        private static void AnotherLap()
        {
            Check(R.AnotherLap(1, 100u, 50u, 200u, true, true), "PS-6", "the base case laps");
            Check(!R.AnotherLap(R.MaxTrailsPerPatroller, 100u, 50u, 200u, true, true), "PS-6", "the share is used up");
            Check(!R.AnotherLap(1, 100u, 101u, 200u, true, true), "PS-6", "the lap would end after the lap cap");
            Check(R.AnotherLap(1, 100u, 100u, 200u, true, true), "PS-6", "a lap that ends at the cap is allowed");
            Check(!R.AnotherLap(1, 100u, 50u, 200u, false, true), "PS-6", "nothing unswept at that top");
            Check(!R.AnotherLap(1, 100u, 50u, 200u, true, false), "PS-6", "the lift takes no riders");
            Check(R.AnotherLap(0, uint.MaxValue - 5u, 5u, 10u, true, true), "PS-6", "wrap-safe cap");
            Check(Math.Abs((int)R.DescentFrames(470f) - 6000) <= 1 && R.DescentFrames(float.NaN) == 0u && R.DescentFrames(-1f) == 0u, "PS-6",
                  "a descent at the sweep pace: 470 m at 4.7 m/s = 100 s = 6000 frames");
        }

        // ---------------------------------------------------------------- PS-7
        private static void Phases()
        {
            double day = 16.5, night = 21.0;   // SkiDayRules.CloseHour, NightCloseHour (not linked here)
            Check(R.PhaseOf(15.99, day, 16.0) == PatrolPhase.Before && R.PhaseOf(16.0, day, 16.0) == PatrolPhase.Call &&
                  R.PhaseOf(16.49, day, 16.0) == PatrolPhase.Call, "PS-7", "the call opens at its hour");
            Check(R.PhaseOf(16.5, day, 16.0) == PatrolPhase.Sweep && R.PhaseOf(23.9, day, 16.0) == PatrolPhase.Sweep, "PS-7",
                  "the sweep runs from the closing");
            Check(R.PhaseOf(18.0, night, 18.68) == PatrolPhase.Before && R.PhaseOf(18.7, night, 18.68) == PatrolPhase.Call &&
                  R.PhaseOf(22.0, night, 18.68) == PatrolPhase.Sweep, "PS-7", "a night-run area: an early call on Corwen, the 21:00 closing");
            Check(R.PhaseOf(0.0, night, 18.68) == PatrolPhase.Sweep && R.PhaseOf(3.99, night, 18.68) == PatrolPhase.Sweep &&
                  R.PhaseOf(R.ResetHour, night, 18.68) == PatrolPhase.Before, "PS-7",
                  "r20: no reset at midnight (slot 13 dropped a patroller mid-descent at 00:00); the day resets at 04:00");
            Check(R.PhaseOf(double.NaN, day, 16.0) == PatrolPhase.Before && R.PhaseOf(12.0, 0.0, 16.0) == PatrolPhase.Before &&
                  R.PhaseOf(12.0, day, double.NaN) == PatrolPhase.Before, "PS-7", "bad input reads Before");
            Check(R.Frames(1.0) == 10922u && R.Frames(0.0) == 0u && R.Frames(-1.0) == 0u, "PS-7", "a game hour is 262,144 / 24 frames");
            Check(R.SweepOver(100u, 200u, 0) && !R.SweepOver(100u, 200u, 1) && R.SweepOver(200u, 200u, 1), "PS-7",
                  "the sweep is over when nobody is out or at the hard end");
            foreach (double close in new[] { day, night })
            {
                double hard = close + R.HardEndHours, lap = close + R.LapEndHours;
                Check(lap < hard && (hard < 24.0 || hard - 24.0 < R.ResetHour), "PS-7",
                      $"the lap cap ({lap:0.#} h) comes before the hard end ({hard:0.#} h), and the hard end before the next reset");
            }
            Check(!SkiLiftDayRules.MayBoard(1001u, 1000u, 0u) && SkiLiftDayRules.MayBoard(1000u, 1000u, 0u), "PS-7",
                  "the lift stops loading the public at the closing (MayBoard): only patrollers board after it");
        }

        // ---------------------------------------------------------------- PS-8
        private sealed class SimTrail
        {
            public int Id, Top;
            public sbyte Band;
            public float Len;
            public bool Closed;
            public PatrolTrailState State;
            public int SweptBy = -1, Times;
        }

        private static void Sweeps()
        {
            var rnd = new Random(2026);
            int full = 0, share = 0;
            for (int t = 0; t < 400; t++)
            {
                int lifts = rnd.Next(1, 5);
                var trails = new List<SimTrail>();
                var atTop = new List<IReadOnlyList<int>>();
                for (int l = 0; l < lifts; l++)
                    atTop.Add(new List<int>());
                for (int l = 0; l < lifts; l++)
                {
                    int k = rnd.Next(0, 5);
                    for (int i = 0; i < k; i++)
                    {
                        ((List<int>)atTop[l]).Add(trails.Count);
                        trails.Add(new SimTrail { Id = trails.Count, Top = l, Band = (sbyte)rnd.Next(-1, 5), Len = rnd.Next(200, 2000) });
                    }
                }
                int p = rnd.Next(1, 6);
                int[] per = new int[lifts];
                int placed = R.Spread(atTop, p, per);
                // a trail closes mid-sweep (a hazard) in a third of the trials
                int closeAfterLaps = rnd.Next(3) == 0 && trails.Count > 0 ? rnd.Next(0, 4) : -1;
                int closeId = closeAfterLaps >= 0 ? rnd.Next(trails.Count) : -1;
                // each patroller laps its own lift (each trail ends at the base it started from in this model) until AnotherLap says no
                int lapsDone = 0;
                bool ok = true;
                var patrollerLift = new List<int>();
                for (int l = 0; l < lifts; l++)
                    for (int j = 0; j < per[l]; j++)
                        patrollerLift.Add(l);
                var swept = new int[patrollerLift.Count];
                bool[] active = new bool[patrollerLift.Count];
                for (int i = 0; i < active.Length; i++)
                    active[i] = true;
                uint now = 0, sweepEnd = 1000;
                bool any = true;
                while (any)
                {
                    any = false;
                    for (int i = 0; i < patrollerLift.Count; i++)
                    {
                        if (!active[i])
                            continue;
                        if (lapsDone == closeAfterLaps && closeId >= 0)
                            trails[closeId].Closed = true;
                        int l = patrollerLift[i];
                        var bands = new List<sbyte>();
                        var lens = new List<float>();
                        var ids = new List<int>();
                        var st = new List<PatrolTrailState>();
                        var at = new List<SimTrail>();
                        foreach (SimTrail tr in trails)
                            if (tr.Top == l && !tr.Closed)   // the carrier offers open runs only (CandidatesAt)
                            {
                                bands.Add(tr.Band);
                                lens.Add(tr.Len);
                                ids.Add(tr.Id);
                                st.Add(tr.State);
                                at.Add(tr);
                            }
                        int pick = swept[i] < R.MaxTrailsPerPatroller ? R.NextTrail(bands, lens, ids, st) : -1;
                        if (pick < 0)
                        {
                            active[i] = false;
                            continue;
                        }
                        SimTrail chosen = at[pick];
                        ok &= !chosen.Closed && chosen.State == PatrolTrailState.Unswept;
                        // no harder unswept open trail was left at this top
                        foreach (SimTrail o in at)
                            if (o.State == PatrolTrailState.Unswept && (o.Band < 0 ? 2 : o.Band) > (chosen.Band < 0 ? 2 : chosen.Band))
                                ok = false;
                        chosen.State = PatrolTrailState.Swept;
                        chosen.SweptBy = i;
                        chosen.Times++;
                        swept[i]++;
                        lapsDone++;
                        now += 10;
                        bool unswept = false;
                        foreach (SimTrail o in trails)
                            if (o.Top == l && !o.Closed && o.State == PatrolTrailState.Unswept)
                                unswept = true;
                        active[i] = R.AnotherLap(swept[i], now, 10u, sweepEnd, unswept, true);
                        any = true;
                    }
                }
                int open = 0, sweptN = 0, cap = 0;
                foreach (SimTrail tr in trails)
                {
                    ok &= tr.Times <= 1;
                    if (tr.Closed && tr.State != PatrolTrailState.Swept)
                        continue;
                    open++;
                    if (tr.State == PatrolTrailState.Swept)
                        sweptN++;
                }
                for (int l = 0; l < lifts; l++)
                {
                    int openAt = 0;
                    foreach (SimTrail tr in trails)
                        if (tr.Top == l && (!tr.Closed || tr.State == PatrolTrailState.Swept))
                            openAt++;
                    cap += Math.Min(openAt, per[l] * R.MaxTrailsPerPatroller);
                }
                foreach (int s in swept)
                    ok &= s <= R.MaxTrailsPerPatroller;
                ok &= sweptN == cap;   // every open trail swept, or exactly the laps the share allows
                if (sweptN == open)
                    full++;
                else
                    share++;
                if (!Check(ok, "PS-8", $"trial {t}: lifts {lifts}, patrollers {p} (placed {placed}), swept {sweptN} of {open}, capacity {cap}"))
                    break;
            }
            Report.Add($"PS-8 400 seeded sweeps: {full} swept every open trail, {share} swept the share (fewer patrollers than lifts with trails or laps)");
        }

        // ---------------------------------------------------------------- PS-CAUSE (r20 spike, test slot 13 section B)
        // Why the patroller never swept on Corwen (bridgeTS8we, closing 21:00, call 20:30), from the slot's own numbers and r18's rules
        // (r18 constants as literals: BoardAt = closing + 1 + (longest other ride - own ride), BoardEnd = closing + 1 h, summary at closing +
        // 2 h, reset when the hour reads Before again, i.e. at midnight). Rides: SkiLiftDayRules.RideFrames(length, catalog speed), the
        // same estimate the [call] line printed ("boarding from 22:33" = 21:00 + 1.556 h).
        private static void Cause()
        {
            const uint C = 9042345u;                                   // the slot's closing frame (patrol read 0102-2039)
            double fph = FramesPerHour;
            uint gully = SkiLiftDayRules.RideFrames(1284f, 2.5f);      // 'Gully Express', fixedGrip, 1284 m (Lifts [state])
            uint dq = SkiLiftDayRules.RideFrames(1152f, 5.0f);         // lift 144266, detachable, 1152 m
            Check(gully == 30816u && dq == 13824u, "PS-CAUSE", $"rides: Gully {gully} frames ({gully / fph:0.00} h), 144266 {dq} ({dq / fph:0.00} h)");
            // (a) the load evening's second patroller: r18 BoardAt 22:33 lies past r18's board window end 22:00
            uint boardOld = C + 1u + (gully - dq);
            uint boardEndOld = C + R.Frames(1.0);
            double boardHour = 21.0 + (boardOld - C) / fph;
            Check(Math.Abs(boardHour - (22.0 + 33.0 / 60.0)) < 1.0 / 60.0 && SkiLiftDayRules.AtOrAfter(boardOld, boardEndOld), "PS-CAUSE",
                  $"lift 144266: r18 BoardAt {boardHour:0.000} h (the log's 22:33) is after its board window end 22:00: released in line " +
                  "(\"still in line at the board window\", the only Done of every evening)");
            // (b) the Gully patroller boarded at 21:00 (ReadyAt) and rode 2.82 h: top at 23:49
            uint topAt = C + 1u + gully;
            double topHour = 21.0 + (topAt - C) / fph;
            Check(topHour > 23.0 + 43.0 / 60.0 && topHour <= 23.0 + 56.0 / 60.0, "PS-CAUSE",
                  $"Gully: boarded at 21:00, top at {topHour:0.000} h, between the reads Taken 23:43 and Claimed 23:56: it boarded within " +
                  "7 minutes of 21:00, so the ~100 riders in the base line did not hold it (day riders cannot board after MayBoard)");
            uint summaryOld = C + R.Frames(2.0);
            uint midnight = C + R.Frames(3.0);
            uint descentEnd = topAt + R.DescentFrames(667f);            // the shortest trail there is longer than 667 m (63097, Steep Gullies)
            Check(SkiLiftDayRules.AtOrAfter(topAt, summaryOld) && SkiLiftDayRules.AtOrAfter(descentEnd, midnight), "PS-CAUSE",
                  $"Gully: the summary ran at 23:00, before the top ({topHour:0.00} h); the descent ends after {21.0 + (descentEnd - C) / fph - 24.0:0.00} h " +
                  "past midnight, where r18's reset dropped the patroller: 0 swept by construction");
            Report.Add($"PS-CAUSE slot 13 replayed: 144266 boards {boardHour:0.00} h > window 22:00; Gully top {topHour:0.00} h > summary 23:00; " +
                       "the midnight reset ends the descent. The line wait is not the cause.");
        }

        // ---------------------------------------------------------------- PS-SLOT13 (r20: the slot 13 scenario under the new rules)
        // Corwen at the call: 6 open trails at 5 lift tops (Gully and 144266 share 4, the gondola and the tram share 1, First Time 1), a
        // base line of ~100 day skiers at Gully that refills until the closing, closing 21:00. The simulation boards chair by chair:
        // patrollers first (BoardFrom's sort), then day skiers while MayBoard. Each patroller takes NextTrail at its top, descends at the
        // sweep pace, laps while AnotherLap. Checks: no public skier boards after the closing; every sweep starts after the last public
        // arrival at any top that offers its trail; no public chair follows a patroller up its lift (it rides behind the last public
        // chair); nothing is swept twice; the share by patrol head count; and the summary before the hard end.
        private sealed class SimLift
        {
            public string Name;
            public uint Ride, Gap;
            public int Seats;
            public int[] Trails;
        }

        private static void Slot13()
        {
            const uint C = 1000000u;
            var lifts = new[]
            {
                new SimLift { Name = "Gully", Ride = SkiLiftDayRules.RideFrames(1284f, 2.5f), Gap = 228, Seats = 3, Trails = new[] { 0, 1, 2, 3 } },
                new SimLift { Name = "144266", Ride = SkiLiftDayRules.RideFrames(1152f, 5.0f), Gap = 360, Seats = 4, Trails = new[] { 0, 1, 2, 3 } },
                new SimLift { Name = "gondola", Ride = SkiLiftDayRules.RideFrames(1664f, 5.5f), Gap = 900, Seats = 8, Trails = new[] { 4 } },
                new SimLift { Name = "tram", Ride = SkiLiftDayRules.RideFrames(1334f, 10.0f), Gap = 3000, Seats = 100, Trails = new[] { 4 } },
                new SimLift { Name = "First Time", Ride = SkiLiftDayRules.RideFrames(407f, 2.5f), Gap = 228, Seats = 3, Trails = new[] { 5 } },
            };
            float[] len = { 1278f, 1222f, 1100f, 900f, 667f, 400f };
            sbyte[] band = { 3, 3, 2, 2, 4, 0 };
            uint midnight = C + R.Frames(3.0);
            uint lapEnd = C + R.Frames(R.LapEndHours), hardEnd = C + R.Frames(R.HardEndHours);
            var tops = new List<IReadOnlyList<int>>();
            foreach (SimLift l in lifts)
                tops.Add(l.Trails);
            // the last public arrival per trail (MayBoard over chair departures; the line never empties at Gully, the others carry riders all day)
            var lastPublic = new uint[len.Length];
            var lastBoardOf = new uint[lifts.Length];
            bool publicAfterClose = false;
            for (int li = 0; li < lifts.Length; li++)
            {
                SimLift l = lifts[li];
                uint lastBoard = 0;
                for (uint f = C - R.Frames(6.0); SkiLiftDayRules.AtOrAfter(C + R.Frames(2.0), f); f += l.Gap)
                    if (SkiLiftDayRules.MayBoard(f, C, l.Ride))
                    {
                        lastBoard = f;
                        publicAfterClose |= SkiLiftDayRules.AtOrAfter(f, C + 1u);
                    }
                lastBoardOf[li] = lastBoard;
                foreach (int t in l.Trails)
                    if (SkiLiftDayRules.AtOrAfter(lastBoard + l.Ride, lastPublic[t]))
                        lastPublic[t] = lastBoard + l.Ride;
            }
            Check(!publicAfterClose, "PS-SLOT13", "no day skier boards after the closing");
            int[] heads = { 1, 2, 4, 6 };
            var line = new List<string>();
            foreach (int p in heads)
            {
                int[] per = new int[lifts.Length];
                R.Spread(tops, p, per);
                // the plan: SweepStartAt over the lifts sharing trails, BoardAt by the own (shortest) ride
                var states = new PatrolTrailState[len.Length];
                var sweptAt = new uint[len.Length];
                var times = new int[len.Length];
                var startAt = new uint[len.Length];
                bool ok = true;
                int boardLate = 0;
                uint callFrame = C - (uint)((21.0 - R.CallHourOf(21.0, lifts[0].Ride / FramesPerHour)) * FramesPerHour);
                var events = new List<(uint at, int lift, int swept)>();   // a patroller ready to board lift `lift` at `at`
                for (int k = 0; k < lifts.Length; k++)
                {
                    uint longest = 0;
                    for (int o = 0; o < lifts.Length; o++)
                    {
                        bool share = false;
                        foreach (int t in lifts[o].Trails)
                            share |= Array.IndexOf(lifts[k].Trails, t) >= 0;
                        if (share)
                            longest = Math.Max(longest, lifts[o].Ride);
                    }
                    uint boardAt = R.BoardAt(R.SweepStartAt(C, longest), lifts[k].Ride);
                    uint walkEnd = callFrame + R.Frames(0.25);
                    uint ready = SkiLiftDayRules.AtOrAfter(boardAt, walkEnd) ? boardAt : walkEnd;
                    for (int j = 0; j < per[k]; j++)
                        events.Add((ready, k, 0));
                }
                // run the patrollers: board on the first chair at or after ready (ahead of the line), ride, sweep, maybe lap
                while (events.Count > 0)
                {
                    events.Sort((a, b) => a.at.CompareTo(b.at));
                    (uint ready, int k, int swept) = events[0];
                    events.RemoveAt(0);
                    SimLift l = lifts[k];
                    uint board = ready + (l.Gap - (ready % l.Gap)) % l.Gap;   // the next chair: patrollers board ahead of the line
                    if (!SkiLiftDayRules.AtOrAfter(board, lastBoardOf[k] + 1u))
                        boardLate++;   // a public chair would follow it up
                    uint top = board + l.Ride;
                    if (SkiLiftDayRules.AtOrAfter(top, hardEnd))
                        continue;
                    var b = new List<sbyte>();
                    var ls = new List<float>();
                    var ids = new List<int>();
                    var st = new List<PatrolTrailState>();
                    foreach (int t in l.Trails)
                    {
                        b.Add(band[t]);
                        ls.Add(len[t]);
                        ids.Add(t);
                        st.Add(states[t]);
                    }
                    int pick = swept < R.MaxTrailsPerPatroller ? R.NextTrail(b, ls, ids, st) : -1;
                    if (pick < 0)
                        continue;   // a plain descent home
                    int tr = l.Trails[pick];
                    states[tr] = PatrolTrailState.Claimed;
                    startAt[tr] = top;
                    ok &= SkiLiftDayRules.AtOrAfter(top, lastPublic[tr] + 1u);   // after the last skier
                    uint end = top + R.DescentFrames(len[tr]);
                    if (SkiLiftDayRules.AtOrAfter(end, hardEnd))
                    {
                        states[tr] = PatrolTrailState.Unswept;   // let go at the hard end, mid-descent
                        continue;
                    }
                    states[tr] = PatrolTrailState.Swept;
                    sweptAt[tr] = end;
                    times[tr]++;
                    swept++;
                    // the lap: the trail ends at this lift's base in the model
                    float longestLeft = 0f;
                    bool unswept = false;
                    foreach (int t in l.Trails)
                        if (states[t] == PatrolTrailState.Unswept)
                        {
                            unswept = true;
                            longestLeft = Math.Max(longestLeft, len[t]);
                        }
                    if (R.AnotherLap(swept, end, l.Ride + R.DescentFrames(longestLeft), lapEnd, unswept, true))
                        events.Add((end, k, swept));
                }
                int byMidnight = 0, total = 0;
                for (int t = 0; t < len.Length; t++)
                {
                    ok &= times[t] <= 1;
                    if (states[t] == PatrolTrailState.Swept)
                    {
                        total++;
                        if (!SkiLiftDayRules.AtOrAfter(sweptAt[t], midnight))
                            byMidnight++;
                    }
                }
                ok &= boardLate == 0;
                int want = Math.Min(p, len.Length);   // the share: one trail per patroller on Corwen (a lap costs 2-4 h)
                Check(ok && byMidnight >= want, "PS-SLOT13",
                      $"{p} patroller(s): {byMidnight} of 6 trails swept by midnight ({total} by the hard end), want >= {want}; public chairs behind a patroller {boardLate}");
                line.Add($"{p} -> {byMidnight}/6 by 00:00");
            }
            Report.Add("PS-SLOT13 Corwen (closing 21:00, Gully 2.82 h ride, ~100 in line): " + string.Join(", ", line) +
                       "; sweep starts after the last public arrival; no public boarding after 21:00");
        }

        // ---------------------------------------------------------------- PS-BENCH (r20: the pass's pure work at Corwen size)
        // Host bench of the rule work one pass or call slice does at Corwen size (5 lifts, 6 trails, 50 staff, 4 patrollers): the spread, the
        // plan's SweepStartAt / BoardAt per lift, the pick over 50 staff, NextTrail, the summary loops. The ECS reads and the one structural
        // write per pass are not here (the game's [sweep] line counts the passes over 1 ms).
        private static void Bench()
        {
            var corwen = Tops(new[] { 1, 2, 3, 4 }, new[] { 1, 2, 3, 4 }, new[] { 5 }, new[] { 5 }, new[] { 6 });
            uint[] rides = { 30816u, 13824u, 18153u, 8004u, 9768u };
            var ranks = new List<uint>();
            var ids = new List<int>();
            for (int i = 0; i < 50; i++)
            {
                ranks.Add(R.RankOf((ushort)(i * 7919)));
                ids.Add(1000 + i);
            }
            var bands = new List<sbyte> { 3, 3, 2, 2 };
            var lens = new List<float> { 1278f, 1222f, 1100f, 900f };
            var tids = new List<int> { 1, 2, 3, 4 };
            var st = new List<PatrolTrailState> { PatrolTrailState.Unswept, PatrolTrailState.Claimed, PatrolTrailState.Unswept, PatrolTrailState.Swept };
            var picked = new List<int>();
            int[] per = new int[5];
            double worst = 0, sum = 0;
            const int runs = 20000;
            var samples = new List<double>(runs);
            int sink = 0;
            for (int r = 0; r < runs; r++)
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                sink += R.Spread(corwen, 4, per);
                for (int k = 0; k < 5; k++)
                    sink += (int)(R.BoardAt(R.SweepStartAt(1000000u, rides[0]), rides[k]) & 1u);
                R.Pick(ranks, ids, 4, picked);
                sink += picked.Count + R.NextTrail(bands, lens, tids, st);
                sink += R.SweepOver(5u, 10u, 3) ? 1 : 0;
                double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                if (r >= 100)
                {
                    worst = Math.Max(worst, ms);
                    sum += ms;
                    samples.Add(ms);
                }
            }
            double mean = sum / (runs - 100);
            samples.Sort();
            double p99 = samples[(int)(samples.Count * 0.99)], p999 = samples[(int)(samples.Count * 0.999)];
            Check(p99 < 0.2 && sink != 0, "PS-BENCH", $"the pure work of a call at Corwen size: p99 {p99:0.0000} ms (budget 1 ms)");
            Report.Add($"PS-BENCH Corwen-size call rules (spread, plan, pick of 50, next trail): mean {mean * 1000.0:0.0} us, p99 {p99 * 1000.0:0.0} us, p99.9 {p999 * 1000.0:0.0} us, worst {worst:0.000} ms (OS jitter) " +
                       $"over {runs - 100} runs (host); the in-game pass adds the ECS reads and at most one structural write");
        }

        // ---------------------------------------------------------------- PS-SPEED
        private static void Speed()
        {
            float slowest = float.MaxValue;
            var rnd = new Random(11);
            for (int skill = 0; skill <= SkiAbilityRules.SkillMax; skill += 37)
                for (int h = 0; h < 40; h++)
                {
                    SkiLine line = SkiAbilityRules.LineOf(skill, (uint)rnd.Next());
                    if (line.SpeedMps < slowest)
                        slowest = line.SpeedMps;
                }
            float analytic = SkiCarrierRules.SpeedMps[0] * 0.9f * (1f - SkiAbilityRules.SpeedSpan);
            Check(R.SweepSpeedMps <= analytic && R.SweepSpeedMps <= slowest, "PS-SPEED",
                  $"the sweep pace {R.SweepSpeedMps} must not pass the slowest skier ({analytic:0.###} bound, {slowest:0.###} seen)");
            Check(R.SweepSpeedMps >= SkiCarrierRules.GlideSpeedMps, "PS-SPEED", "the sweep is a ski, not a glide");
            Report.Add($"PS-SPEED sweep {R.SweepSpeedMps} m/s; slowest skier bound {analytic:0.###}, slowest seen {slowest:0.###}");
        }

        // ---------------------------------------------------------------- PS-SRC
        private static void Source()
        {
            string sys = CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiPatrolSweepSystem.cs");
            string car = CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiCarrierSystem.cs");
            string graph = CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiCarrierSystem.Graph.cs");
            string mod = CatalogTests.RepoFile("mod/SkiResortMod/Mod.cs");
            if (!Check(sys != null && car != null && graph != null && mod != null, "PS-SRC", "source files not found"))
                return;
            string s = File.ReadAllText(sys);
            Check(Regex.Matches(s, @"\.RemoveComponent<").Count == 1 && s.Contains("em.RemoveComponent<TravelPurpose>(citizen)"), "PS-SRC",
                  "the call's only component removal is the clock-out (TravelPurpose)");
            Check(Regex.Matches(s, @"trips\.Add\(").Count == 1 && Regex.Matches(s, @"\.AddComponent").Count == 0 &&
                  Regex.Matches(s, @"\.SetComponentData").Count == 0, "PS-SRC", "one trip added, no other component written");
            foreach (string never in new[] { "<Worker>(", "<HouseholdMember>(", "<PropertyRenter>(", "<Household>(" })
                Check(!Regex.IsMatch(s, @"(Remove|Add|Set)Component(Data)?" + Regex.Escape(never)), "PS-SRC", "never writes " + never);
            Check(File.ReadAllText(car).Contains("if (TryPatrolHandoff(creature, topStation, list, out bool patrolTaken))"), "PS-SRC",
                  "OnTopHandoff asks the sweep first");
            Check(File.ReadAllText(graph).Contains("bool patrolLap = PatrolAtEnd(c.Body, c.Run, bottom, accepts);") &&
                  File.ReadAllText(graph).Contains("(m_DevEndless || patrolLap) && accepts"), "PS-SRC", "DecideOwn marks the sweep and asks for the lap");
            Check(File.ReadAllText(mod).Contains("updateSystem.UpdateBefore<SkiPatrolSweepSystem, SkiRiderSystem>(SystemUpdatePhase.Modification4B);"),
                  "PS-SRC", "the sweep runs at Modification4B before the custody core");
            // r20 (test slot 13): patrollers board ahead of the line; the sweep's pass never releases (the line pass does, in its budget)
            string rider = CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiRiderSystem.cs");
            string patrolRider = CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiRiderSystem.Patrol.cs");
            string looks = CatalogTests.RepoFile("tools/testbridge/Ski/TestBridgeSystem.Looks.cs");
            if (Check(rider != null && patrolRider != null && looks != null, "PS-SRC", "r20 source files not found"))
            {
                Check(File.ReadAllText(rider).Contains("m_Scratch.Sort((a, b) => a.Patrol != b.Patrol ? (a.Patrol ? -1 : 1) : CompareLine(a, b, true));"),
                      "PS-SRC", "BoardFrom seats patrollers ahead of the public line");
                string release = Body(File.ReadAllText(patrolRider), "internal bool ReleasePatroller(", "internal void EndPatrol(");
                Check(release != null && !release.Contains("ReleaseRider(") && release.Contains("r.Leaving = true"), "PS-SRC",
                      "ReleasePatroller only marks the patroller Leaving (the line pass releases it within its budget)");
                Check(!s.Contains("ReleaseRider(") && !s.Contains("AddLanesAround("), "PS-SRC", "the sweep's pass never runs a release or a lane search");
                // r21 looks: the spray prefab and the bridge's spray action are gone (T323 keeps the vapor), so reset can no longer
                // touch a prefab that a PLAYER world lacks (slot 13's failure); it must not name one again.
                string looksSrc = File.ReadAllText(looks);
                string reset = Body(looksSrc, "private JObject LooksReset()", "int lights = LooksLightsReset");
                Check(reset != null && !looksSrc.Contains("SkiSnowGunSpray\"") && !looksSrc.Contains("case \"spray\"") &&
                      !reset.Contains("FindPrefabEntity("), "PS-SRC",
                      "bridge looks reset names no prefab a PLAYER world may lack (spray removed in r21, slot 13)");
            }
            // r54: the car through vanilla's reserve queue (one Enqueue, the writers completed first); the late take refused before any seat;
            // the pick read again at its lift's call
            Check(s.Contains("m_Behavior.GetCarReserveQueue(out Unity.Jobs.JobHandle deps);") && s.Contains("deps.Complete();") &&
                  Regex.Matches(s, @"\.Enqueue\(").Count == 1, "PS-SRC", "r54: the car reservation goes through vanilla's queue, one Enqueue");
            string takeSrc = patrolRider == null ? null : Body(File.ReadAllText(patrolRider), "internal bool TakePatroller(", "/// <summary>");
            Check(takeSrc != null && takeSrc.Contains("if (SkiLiftDayRules.AtOrAfter(inLine, lastBoard))") &&
                  takeSrc.IndexOf("late = true", StringComparison.Ordinal) < takeSrc.IndexOf("AnchorAt(", StringComparison.Ordinal), "PS-SRC",
                  "r54: a take that would stand in line at or after LastBoard is refused before it is seated");
            Check(takeSrc != null && takeSrc.Contains("PatrolSweepRules.MoveFrames(") && !takeSrc.Contains("SkiLiftDayRules.WalkFrames("), "PS-SRC",
                  "r54: the patroller's hidden move goes at the patrol pace (MoveFrames, the call's number), not the guests' walk");
            string sendSrc = Body(s, "private void CallSend(", "private void SendTo(");
            Check(sendSrc != null && sendSrc.Contains("Availability(s.Citizen, area.Carrier, out _, out _)") && sendSrc.Contains("AskCar(s.Citizen)"),
                  "PS-SRC", "r54: each pick is read again at its lift's call; a called-in one gets the car ask first");
            // r57: the roster before the day shift ends; the city's own allowance; a replacement for a dropped / stuck / clearly late pick
            // goes through the same send (the read again, the car ask); the chirp from the final count, once (Summarize only)
            // r104: the r57 roster keeps the pick rules; the roster runs at RosterHour (no later than the walker roster)
            // the plan reads AllowanceFor (the measured allowance; nothing measured: the largest whose call is still ahead, PS106-ALLOW)
            Check(s.Contains("area.ShiftRosterHour = PatrolSweepRules.RosterCallHour(close, area.TripCallHour, area.DayShiftEndHour);") &&
                  s.Contains("area.CallHour = PatrolSweepRules.RosterHour(close, area.ShiftRosterHour);") &&
                  s.Contains("area.TripHours = m_TripMemory.AllowanceFor(unmeasured);") && s.Contains("m_SkiDays.TryTripSample(") &&
                  s.Contains("m_TripMemory.NotePatrol(PatrolSweepRules.PatrolTripSample("), "PS-SRC",
                  "r57: the roster before the day shift's end, the allowance from the city's own trips (guests and patrol)");
            Check(sendSrc != null && sendSrc.Contains("if (s.Citizen == Entity.Null && !PickReplacement(area, ref s, now))") &&
                  sendSrc.IndexOf("PickReplacement(", StringComparison.Ordinal) < sendSrc.IndexOf("Availability(s.Citizen", StringComparison.Ordinal) &&
                  Regex.Matches(s, @"RequestReplacement\(p, ").Count == 5, "PS-SRC",
                  "r57: a replacement is picked in the send and read again like any pick; asked for a dropped / stuck or a clearly late pick (r79: or a path with no car, r81: or not in its car on its way, r83: or a driver late)");
            Check(Regex.Matches(s, @"NotePatrolSweep\(").Count == 1 && s.Contains("NotePatrolSweep(area.Sign, swept, swept + unswept, calledIn,"), "PS-SRC",
                  "r57: the sweep notes its chirp once, from the final count");
            string daySys = CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiResortDaySystem.cs");
            Check(daySys != null && File.ReadAllText(daySys).Contains("SkiChirpRules.SweepFlag(swept, open)"), "PS-SRC",
                  "r57: the day's sweep event carries the final count's flag (no all-home condition)");
            BootWalkSeam();
        }

        // ---------------------------------------------------------------- PS-WALK (r18 batch 9 merge: patrol x boot walk)
        // Patrollers stay hidden on the way to the line: the boot walk (r18/bootwalk) is for day riders only. TakePatroller seats a non-day
        // rider (Day false) and plans no walk; PlanBootWalk and TryHomeWalk refuse a non-day rider; WalkPlanned is set in PlanBootWalk only;
        // a patroller's ski carrier is hosted on its run, so a load never adopts it as a walker (AdoptWalker skips a run host).
        private static string Body(string src, string start, string end)
        {
            int a = src.IndexOf(start, StringComparison.Ordinal);
            if (a < 0)
                return null;
            int b = end == null ? -1 : src.IndexOf(end, a + start.Length, StringComparison.Ordinal);
            return b < 0 ? src.Substring(a) : src.Substring(a, b - a);
        }

        private static void BootWalkSeam()
        {
            string patrolRider = CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiRiderSystem.Patrol.cs");
            string walkRider = CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiRiderSystem.BootWalk.cs");
            string patrolCar = CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiCarrierSystem.Patrol.cs");
            string walkCar = CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiCarrierSystem.BootWalk.cs");
            if (!Check(patrolRider != null && walkRider != null && patrolCar != null && walkCar != null, "PS-WALK",
                       "source files not found"))
                return;
            string take = Body(File.ReadAllText(patrolRider), "internal bool TakePatroller(", "internal bool PatrolInLine(");
            Check(take != null && take.Contains("Day = false") && !take.Contains("PlanBootWalk") && !take.Contains("WalkPlanned"), "PS-WALK",
                  "TakePatroller seats a non-day rider and plans no boot walk");
            string walk = File.ReadAllText(walkRider);
            string plan = Body(walk, "private void PlanBootWalk(", "private bool TryBootWalk(");
            Check(plan != null && Regex.IsMatch(plan, @"if \([^\n]*!r\.Day[^\n]*\)\s*return;") &&
                  plan.IndexOf("!r.Day", StringComparison.Ordinal) < plan.IndexOf("r.WalkPlanned = true", StringComparison.Ordinal), "PS-WALK",
                  "PlanBootWalk refuses a non-day rider before it plans");
            string home = Body(walk, "private bool TryHomeWalk(", "private int PartyIndexOf(");
            Check(home != null && Regex.IsMatch(home, @"if \([^)]*!r\.Day[^;]*return false;"), "PS-WALK", "TryHomeWalk refuses a non-day rider");
            int setters = 0;
            string sysDir = Path.GetDirectoryName(walkRider);
            foreach (string f in Directory.GetFiles(sysDir, "*.cs", SearchOption.TopDirectoryOnly))
                setters += Regex.Matches(File.ReadAllText(f), @"\.WalkPlanned\s*=\s*true").Count;
            Check(setters == 1, "PS-WALK", $"WalkPlanned is set true in PlanBootWalk only ({setters} setter(s))");
            string start = Body(File.ReadAllText(patrolCar), "private bool StartPatrol(", "private bool PatrolAtEnd(");
            Check(start != null && start.Contains("CreateCarrier(sp.Run, pose, skill)") && start.Contains("baseLine.Board = SkiCarrierRules.BoardNone"),
                  "PS-WALK", "a patroller's ski carrier is hosted on its run (on skis)");
            string adopt = Body(File.ReadAllText(walkCar), "private bool AdoptWalker(", "RefreshLifts();");
            Check(adopt != null && adopt.Contains("m_Runs.ContainsKey(mark.m_Host)") && adopt.Contains("return false;"), "PS-WALK",
                  "AdoptWalker skips a carrier hosted on a run (a patroller's carrier is never read as a walker at a load)");
            // r22: the planned walk home (the base exits) is for day riders only
            string planHome = Body(walk, "private void PlanHomeWalk(", "private bool TryPlannedHomeWalk(");
            string fromBase = Body(walk, "private void HomeFromBase(", "internal bool TakeIntoLineWalkHome(");
            string takeHome = Body(walk, "internal bool TakeIntoLineWalkHome(", "private bool TryHomeWalk(");
            Check(planHome != null && Regex.IsMatch(planHome, @"if \(!r\.Day\)\s*return;") && fromBase != null && fromBase.Contains("if (r.Day &&") &&
                  takeHome != null && takeHome.Contains("!d.Day"), "PS-WALK", "r22: the planned walk home, the party walk and the run's-end walk refuse a non-day rider");
            Report.Add("PS-WALK patrollers stay hidden on the way to the line (no boot walk); 1 WalkPlanned setter");
        }
    }
}
