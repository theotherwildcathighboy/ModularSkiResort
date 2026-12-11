// r106: the patrol call after a load (the r105 B finding: a 12:36 load on a night-run day called at 12:37 with the closing 16:30).
// - PS106-LOAD   loads at 08:00, 12:36, 14:00 and 18:00 on a night-run and a day-close area (Corwen's four planned lifts from the r105
//                [call] line), replayed minute by minute with the night-run state known 3 minutes after the load (r105 B: the ski-day
//                passes ran on a held score until 12:37) and nothing measured: the old rules (main 68866dac), main before r104 (4b75f8a2,
//                the call at the r57 roster) and the r106 rules (PlanHeld, PlanAllowance)
// - PS106-ALLOW  the plan's allowance: the floor while nothing is measured (never an earlier call than any measured allowance), the
//                measured one after; PlanAgain; why the cap ruled the r105 B callers out
// - PS106-SRC    the wiring: TryNightRunKnown from a known, released score, the hold before the closing is read, the plan allowance,
//                the [call] line's wait text
// - LU106        the lunch deck after vanilla made a lodge's props again (the r105 A spring melt): ReseatPick, the sub-object check,
//                the live town-visitor count
// Where-tags `patrol/PS106-*`, `lunch/LU106-*`.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;
using Unity.Mathematics;
using R = SkiResortMod.Systems.PatrolSweepRules;

namespace LiftBatch
{
    public static class R106Tests
    {
        public static readonly List<string> Report = new List<string>();
        private const string Dir = "mod/SkiResortMod/Systems";
        private const double DayEnd = 15.0;          // EarliestDayShiftEndHour(0.6833): the day shift's earliest end
        private const double Longest = 2.82;         // Gully Express, the area's longest ride (h)
        private const double KnownAfter = 3.0 / 60;  // r105 B: the night-run state known about 3 game minutes after the load

        // Corwen's planned lifts on the r105 B [call] line (closing 16:30): the move from the target to the line (m) and the last boarding
        // ("by 18:10 at the latest"), so each lift's shortest ride is 16:30 + LapEndHours - that last boarding
        private static readonly string[] LiftName = { "93941 Gully Express", "607173 Lift 4", "887023 First Time", "511664 Village Gondola" };
        private static readonly float[] MoveM = { 102f, 1173f, 49f, 152f };
        private static readonly double[] DayLastBoard = { 16.0 + 36 / 60.0, 18.0 + 10 / 60.0, 18.0 + 32 / 60.0, 17.0 + 46 / 60.0 };

        private enum Rules { Old, Pre104, R106 }

        public static void Run(Func<bool, string, string, bool> check)
        {
            Report.Clear();
            Load(check);
            Allow(check);
            Sources(check);
            Reseat(check);
        }

        private static double H(int h, int m) => h + m / 60.0;

        private static string Clock(double h)
        {
            if (double.IsNaN(h))
                return "none";
            int m = (int)Math.Round(h * 60.0);
            return $"{m / 60:00}:{m % 60:00}";
        }

        /// <summary>The plan's call hour (SkiPatrolSweepSystem.PlanCallHour over the pure rules): the earliest NeedHourOf of the lifts with
        /// the allowance, the trips' call (CallHourFor), the r57 roster (RosterCallHour) and, from r104 on, RosterHour over it.</summary>
        private static double PlanCall(double close, double allowance, bool pre104, out double need)
        {
            need = double.NaN;
            for (int i = 0; i < MoveM.Length; i++)
            {
                double ride = 16.5 + R.LapEndHours - DayLastBoard[i];
                double n = R.NeedHourOf(close + R.LapEndHours - ride, MoveM[i], allowance);
                if (double.IsNaN(need) || n < need)
                    need = n;
            }
            double trip = R.CallHourFor(close, Longest, need);
            double r57 = R.RosterCallHour(close, trip, DayEnd);
            return pre104 ? r57 : R.RosterHour(close, r57);
        }

        /// <summary>One load replayed minute by minute (the patrol pass, nothing measured): the hour of the call (CallPlan: the phase reads
        /// Call) and the closing it froze. NaN: no call that day.</summary>
        private static double Replay(double load, bool nightRun, Rules rules, out double closeAtCall)
        {
            closeAtCall = double.NaN;
            double planClose = double.NaN, callHour = double.NaN;
            double allowance = rules == Rules.R106 ? R.PlanAllowance(false, R.TripCapHours) : R.TripCapHours;
            for (double h = load; h < 24.0; h += 1.0 / 60)
            {
                bool known = h >= load + KnownAfter - 1e-9;
                if (rules == Rules.R106 && R.PlanHeld(false, known))
                    continue;
                bool night = known && nightRun;   // before r106: a held score reads "no night run"
                double close = SkiDayRules.CloseHourOf(night);
                double call;
                if (!double.IsNaN(callHour) && planClose == close)
                    call = callHour;
                else if (!(h >= close - R.MaxWalkCallLeadHours) || h >= close)
                    call = close - R.CallLeadHours;
                else
                {
                    call = callHour = PlanCall(close, allowance, rules == Rules.Pre104, out _);
                    planClose = close;
                }
                if (R.PhaseOf(h, close, call) == PatrolPhase.Call)
                {
                    closeAtCall = close;
                    return h;
                }
            }
            return double.NaN;
        }

        // PS106-LOAD
        private static void Load(Func<bool, string, string, bool> check)
        {
            const string W = "patrol/PS106-LOAD";
            check(R.EarliestDayShiftEndHour(0.6833f) == DayEnd, W, "the day shift's earliest end 15:00 (m_WorkDayEnd 0.6833)");
            double[] loads = { 8.0, H(12, 36), 14.0, 18.0 };
            var rows = new List<string>();
            var at = new double[3, 2, 4];
            var cl = new double[3, 2, 4];
            for (int r = 0; r < 3; r++)
                for (int a = 0; a < 2; a++)
                    for (int l = 0; l < loads.Length; l++)
                    {
                        at[r, a, l] = Replay(loads[l], a == 0, (Rules)r, out double c);
                        cl[r, a, l] = c;
                    }
            string Row(int r, int a) =>
                $"{(Rules)r} {(a == 0 ? "night-run" : "day-close")}: " + string.Join(", ", Array.ConvertAll(new[] { 0, 1, 2, 3 },
                    l => $"{Clock(loads[l])} -> {Clock(at[r, a, l])}{(double.IsNaN(cl[r, a, l]) ? "" : $" ({Clock(cl[r, a, l])})")}"));
            for (int r = 0; r < 3; r++)
                for (int a = 0; a < 2; a++)
                    rows.Add(Row(r, a));

            // the r105 B finding reproduced: the old rules call at once with 16:30 after the 12:36 load, and so did main before r104
            check(cl[0, 0, 1] == 16.5 && at[0, 0, 1] < H(12, 40) && cl[1, 0, 1] == 16.5 && at[1, 0, 1] < H(12, 40), W,
                  $"old and pre-r104 rules: the 12:36 load on a night-run area calls at {Clock(at[0, 0, 1])} / {Clock(at[1, 0, 1])} with the closing 16:30 " +
                  $"(the trips' call {Clock(PlanCall(16.5, R.TripCapHours, true, out double needCap))} at the cap, need {Clock(needCap)})");
            check(cl[0, 0, 2] == 16.5 && cl[1, 0, 2] == 16.5, W, "old and pre-r104: a 14:00 load on a night-run area also calls with 16:30");
            // r106: the night-run area always calls with 21:00; a load before the 13:00 roster calls at 13:00, a later one once its state is known
            check(cl[2, 0, 0] == 21.0 && cl[2, 0, 1] == 21.0 && cl[2, 0, 2] == 21.0 && cl[2, 0, 3] == 21.0, W,
                  "r106: the night-run area calls with the closing 21:00 at every load hour");
            check(Math.Abs(at[2, 0, 0] - 13.0) < 1e-6 && Math.Abs(at[2, 0, 1] - 13.0) < 1e-6 &&
                  Math.Abs(at[2, 0, 2] - (14.0 + KnownAfter)) < 1e-6 && Math.Abs(at[2, 0, 3] - (18.0 + KnownAfter)) < 1e-6, W,
                  $"r106 night-run: 08:00 and 12:36 -> 13:00 (the walker roster), 14:00 -> {Clock(at[2, 0, 2])}, 18:00 -> {Clock(at[2, 0, 3])} (once its state is known)");
            // the day-close area: never a wrong closing; the old cap called at 09:30, r106 at 13:00 (the floor's trips' call, the walker roster)
            bool dayClose = true;
            for (int r = 0; r < 3; r++)
                for (int l = 0; l < 3; l++)
                    dayClose &= cl[r, 1, l] == 16.5;
            check(dayClose && double.IsNaN(at[0, 1, 3]) && double.IsNaN(at[2, 1, 3]), W,
                  "a day-close area calls with 16:30 under every rule; after an 18:00 load it is past its closing: no call");
            check(Math.Abs(at[0, 1, 0] - 9.5) < 1.0 / 60 + 1e-9 && Math.Abs(at[2, 1, 0] - 13.0) < 1e-6 && Math.Abs(at[2, 1, 1] - 13.0) < 1e-6 &&
                  Math.Abs(at[2, 1, 2] - (14.0 + KnownAfter)) < 1e-6, W,
                  $"day-close: the 08:00 load calls at {Clock(at[0, 1, 0])} with the cap (old), at {Clock(at[2, 1, 0])} with the floor (r106); 12:36 -> " +
                  $"{Clock(at[2, 1, 1])}, 14:00 -> {Clock(at[2, 1, 2])}");
            // r106 never calls before the old rules or the load, and never before its own state is known
            bool never = true;
            for (int a = 0; a < 2; a++)
                for (int l = 0; l < loads.Length; l++)
                    if (!double.IsNaN(at[2, a, l]))
                        never &= at[2, a, l] >= loads[l] + KnownAfter - 1e-9 && (double.IsNaN(at[0, a, l]) || cl[0, a, l] != cl[2, a, l] || at[2, a, l] >= at[0, a, l] - 1e-9);
            check(never, W, "r106 never calls before the night-run state is known, nor earlier than the old rules for the same closing");
            foreach (string row in rows)
                Report.Add("PS106-LOAD " + row);
        }

        // PS106-ALLOW
        private static void Allow(Func<bool, string, string, bool> check)
        {
            const string W = "patrol/PS106-ALLOW";
            check(R.PlanAllowance(false, R.TripCapHours) == R.TripFloorHours && R.PlanAllowance(true, 3.08) == 3.08 &&
                  R.PlanAllowance(true, R.TripCapHours) == R.TripCapHours, W, "nothing measured: the floor; measured: the measured allowance (the cap too)");
            bool latest = true;
            foreach (double close in new[] { 16.5, 21.0 })
            {
                double floor = PlanCall(close, R.TripFloorHours, false, out _);
                for (double a = R.TripFloorHours; a <= R.TripCapHours + 1e-9; a += 0.25)
                    latest &= floor >= PlanCall(close, a, false, out _) - 1e-9;
            }
            check(latest, W, "the floor's call is never earlier than the call of any allowance from the floor to the cap (both closings)");
            var mem = new R.TripMemory();
            check(!mem.Measured && mem.PlanHours == R.TripFloorHours && mem.AllowanceHours == R.TripCapHours &&
                  mem.PlanText().StartsWith("trip allowance 1.50 h (nothing measured since the load: the floor, not the cap 6 h", StringComparison.Ordinal) &&
                  mem.PlanText().Contains("guests 0 trips (under 20); patrol none in time; floor 1.5, cap 6)") &&
                  mem.Text().Contains("nothing measured: the cap"), W, "an empty memory plans with the floor and says so: " + mem.PlanText());
            mem.NoteGuests(1, 12, 12 * 2.4);
            check(!mem.Measured && mem.PlanHours == R.TripFloorHours, W, "12 guest trips (under 20): still nothing measured");
            mem.NoteGuests(1, 24, 24 * 2.4);
            check(mem.Measured && Math.Abs(mem.PlanHours - 3.0) < 1e-9 && mem.PlanText() == mem.Text(), W,
                  $"24 guest trips of 2.40 h: measured, {mem.PlanHours:0.00} h (1.25 x the mean), the plain text");
            var patrolOnly = new R.TripMemory();
            patrolOnly.NotePatrol(2.2);
            check(patrolOnly.Measured && patrolOnly.PlanHours == 2.2, W, "one patrol trip in time: measured");
            check(R.PlanAgain(true, true, false) && !R.PlanAgain(true, false, false) && !R.PlanAgain(false, true, false) && !R.PlanAgain(true, true, true), W,
                  "a plan from nothing measured is made again at the first measurement, never after the call");
            check(R.PlanHeld(false, false) && !R.PlanHeld(false, true) && !R.PlanHeld(true, false), W,
                  "held: not called and the night-run state not known; a called area keeps its closing");
            // r105 B: at 12:37 with the cap, Lift 4's callers by car were predicted late (5 open slots); with the floor they are picked
            double lb4 = DayLastBoard[1];
            check(R.PredictedLate(H(12, 37), lb4, MoveM[1], R.TripCapHours) && !R.PredictedLate(13.0, lb4, MoveM[1], R.TripFloorHours), W,
                  "a 16:30 closing called at 12:37: a car caller for Lift 4 is late at the cap (the r105 B open slots), in time at the floor from 13:00");
            // the night close after the 12:36 load (r106: called at 13:00): Lift 4's car callers are in time either way, but the cap calls a
            // caller 300 m from its target hours early (it stands hidden in line from about 16:00); the floor calls it for its walk
            double lbNight = 21.0 + R.LapEndHours - (16.5 + R.LapEndHours - lb4);
            double r57Cap = R.RosterCallHour(21.0, R.CallHourFor(21.0, Longest, PlanNeed(21.0, R.TripCapHours)), DayEnd);
            double r57Floor = R.RosterCallHour(21.0, R.CallHourFor(21.0, Longest, PlanNeed(21.0, R.TripFloorHours)), DayEnd);
            double f = R.WalkFactorDefault;
            double nearCap = R.CallerCallHour(13.0, 21.0, Longest, lbNight, MoveM[1], 300f, R.TripCapHours, f),
                   nearFloor = R.CallerCallHour(13.0, 21.0, Longest, lbNight, MoveM[1], 300f, R.TripFloorHours, f);
            check(!R.PredictedLate(r57Cap, lbNight, MoveM[1], R.TripCapHours) && !R.PredictedLate(r57Floor, lbNight, MoveM[1], R.TripFloorHours) &&
                  nearCap < nearFloor - 2.0, W,
                  $"21:00 after the load: Lift 4's car callers in time from either r57 roster ({Clock(r57Cap)} / {Clock(r57Floor)}); a caller 300 m out " +
                  $"is called at {Clock(nearCap)} at the cap, {Clock(nearFloor)} at the floor");
            check(R.CallWaitText(0, 0, "", "13:00", "") == "" &&
                  R.CallWaitText(8, 3, "12:36", "12:39", "").Contains(" the call waited from 12:36 to 12:39 (3 pass(es)) for the area's night-run state") &&
                  R.CallWaitText(8, 3, "12:36", "12:39", "").Contains(" 8 pass(es) held while the load settled;") &&
                  R.CallWaitText(0, 0, "", "", "10:12").Contains("planned again at 10:12 at the first measurement"), W, "the [call] line's wait text");
            Report.Add($"PS106-ALLOW Lift 4 night after a midday load: r57 roster {Clock(r57Cap)} at the cap, {Clock(r57Floor)} at the floor; " +
                       $"day close trips' call {Clock(PlanCall(16.5, R.TripCapHours, false, out _))} at the cap, {Clock(PlanCall(16.5, R.TripFloorHours, false, out _))} at the floor");
        }

        private static double PlanNeed(double close, double allowance)
        {
            PlanCall(close, allowance, false, out double need);
            return need;
        }

        // PS106-SRC
        private static void Sources(Func<bool, string, string, bool> check)
        {
            const string W = "patrol/PS106-SRC";
            string s = File.ReadAllText(Path.Combine(Dir, "SkiPatrolSweepSystem.cs"));
            string pass = Body(s, "private void Pass(");
            int hold = pass.IndexOf("if (PatrolSweepRules.PlanHeld(area.Called, nightKnown))", StringComparison.Ordinal);
            int close = pass.IndexOf("double close = area.Called ? area.CloseHour : SkiDayRules.CloseHourOf(night);", StringComparison.Ordinal);
            check(pass.Contains("bool nightKnown = m_SkiDays.TryNightRunKnown(sign, out bool n);") && pass.Contains("bool night = nightKnown && n;") &&
                  hold > 0 && close > hold && !pass.Contains("TryNightRunOpen"), W,
                  "the pass reads the night-run state from a known, released score and holds the area before it reads the closing");
            string plan = Body(s, "private double PlanCallHour(");
            check(plan.Contains("area.TripHours = m_TripMemory.PlanHours;") && plan.Contains("area.TripText = m_TripMemory.PlanText();") &&
                  plan.Contains("area.PlannedUnmeasured = !m_TripMemory.Measured;") &&
                  plan.Contains("PatrolSweepRules.PlanAgain(area.PlannedUnmeasured, m_TripMemory.Measured, area.Called)") &&
                  !plan.Contains("m_TripMemory.AllowanceHours"), W, "the plan's allowance: PlanHours, made again at the first measurement");
            check(Body(s, "private void FinishCall(").Contains("PatrolSweepRules.CallWaitText(area.SettlePasses, area.NightWaitPasses,"), W,
                  "the [call] line names the waits");
            string d = File.ReadAllText(Path.Combine(Dir, "SkiDaySystem.cs"));
            string known = Body(d, "internal bool TryNightRunKnown(");
            check(d.Contains("mem.NightKnown = scoreKnown && !held;") && known.Contains("mem.HasPass && mem.NightKnown"), W,
                  "SkiDaySystem: the night-run state is known only after a pass on a known, released score");
        }

        // LU106
        private static void Reseat(Func<bool, string, string, bool> check)
        {
            const string W = "lunch/LU106-RESEAT";
            // a table set (4 seats around a prop at (10, 0, 0)) replaced by a variant at the same pose; another table 6 m away
            var seats = new List<LunchReseatIn>();
            float3 prop = new float3(10f, 0f, 0f), other = new float3(16f, 0f, 0f);
            float3[] around = { new float3(0.8f, 0f, 0f), new float3(-0.8f, 0f, 0f), new float3(0f, 0f, 0.8f), new float3(0f, 0f, -0.8f) };
            foreach (float3 o in around)
                seats.Add(new LunchReseatIn(prop, prop + o, true));
            foreach (float3 o in around)
                seats.Add(new LunchReseatIn(other, other + o, true));
            check(SkiLunchRules.ReseatPick(seats, prop, prop + around[2]) == 2, W, "the successor prop's seat nearest the old seat");
            seats[2] = new LunchReseatIn(prop, prop + around[2], false);
            int next = SkiLunchRules.ReseatPick(seats, prop, prop + around[2]);
            check(next == 0 || next == 1 || next == 3, W, "that seat taken: another open seat of the same prop, never the other table");
            for (int i = 0; i < 4; i++)
                seats[i] = new LunchReseatIn(prop, prop + around[i], false);
            check(SkiLunchRules.ReseatPick(seats, prop, prop + around[2]) == -1, W, "the successor full: none (it stands up hidden), never another table");
            var moved = new List<LunchReseatIn> { new LunchReseatIn(prop + new float3(0.6f, 0f, 0.6f), prop + new float3(1.4f, 0f, 0.6f), true),
                                                  new LunchReseatIn(prop + new float3(1.2f, 0f, 0f), prop + new float3(1.2f, 0f, 0.8f), true) };
            check(SkiLunchRules.ReseatPick(moved, prop, prop + around[0]) == 0 && SkiLunchRules.ReseatPick(null, prop, prop) == -1 &&
                  SkiLunchRules.ReseatPick(new List<LunchReseatIn>(), prop, prop) == -1, W,
                  $"a variant within {SkiLunchRules.ReseatPropM} m of the old prop counts, one 1.2 m off does not; no seats: none");
            const string S = "lunch/LU106-SRC";
            string d = File.ReadAllText(Path.Combine(Dir, "SkiRiderSystem.DeckSeats.cs"));
            string deckOf = Body(d, "private DeckLodge DeckOf(");
            check(deckOf.Contains("else if (DeckSubChanged(d, false))") && deckOf.Contains("m_DeckSubChanges++;") && deckOf.Contains("BuildDeckLodge(d);"), S,
                  "a seated check or a pick (DeckOf) caches the lodge again when its sub-object list changed");
            string build = Body(d, "private void BuildDeckLodge(");
            check(build.Contains("d.SubSig = DeckSubSig(d.Lodge);") && build.Contains("SkiLunchRules.ReseatPick(m_ReseatIn, old.PropPos, old.Pos)") &&
                  build.Contains("m_DeckReseated++;") && build.Contains("m_DeckLostSeat++;"), S,
                  "the rebuild keeps the list it came from and moves a luncher whose prop went to the successor's seat, else stands it up");
            check(Body(d, "private bool DeckSubChanged(").Contains("unchecked(now - d.SigAt) < DeckSigFrames") &&
                  Body(d, "private void RebuildDeckSeats(").Contains("!DeckSubChanged(d, false)") &&
                  Body(d, "public string DevLunchSeats(").Contains("DeckSubChanged(dl, true)"), S,
                  "the list is read at most once per DeckSigFrames per lodge (the bridge read forces it); the link rebuild reads it too");
            string text = Body(d, "private string DeckText(");
            check(text.Contains("{DeckBusyNow()} seats held by town visitors at the ") && text.Contains("({m_DeckBusySeen} seat finds this load)") &&
                  !text.Contains("{m_DeckBusySeen} seats held by town visitors"), S,
                  "the hourly phrase: the seats held at the last checks, the load's finds named as such");
        }

        private static string Body(string text, string signature)
        {
            int i = text.IndexOf(signature, StringComparison.Ordinal);
            if (i < 0)
                return "";
            int open = text.IndexOf('{', i), depth = 0;
            for (int k = open; k < text.Length; k++)
            {
                if (text[k] == '{')
                    depth++;
                else if (text[k] == '}' && --depth == 0)
                    return text.Substring(open, k - open + 1);
            }
            return "";
        }
    }
}
