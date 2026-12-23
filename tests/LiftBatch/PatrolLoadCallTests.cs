// The patrol call after a load (a field check: a 12:36 load on a night-run day called at 12:37 with the closing 16:30).
// - PS106-LOAD   loads at 08:00, 12:36, 14:00 and 18:00 on a night-run and a day-close area (Corwen's four planned lifts from the field
//                [call] line), replayed minute by minute with the night-run state known 3 minutes after the load (the ski-day
//                passes ran on a held score until 12:37) and nothing measured: the old rules, the rules before the walker roster
//                (the call at the roster call hour) and the current rules (PlanHeld, UnmeasuredAllowance: the largest allowance whose call is
//                still ahead)
// - PS106-HOLD   a load shortly before a 16:30 closing: the hold ends before the closing, the plan and the call follow at once
// - PS106-ALLOW  the unmeasured allowance (the cap in the morning, the most that still fits at midday, the floor when even its call is
//                past), TripMemory's text, the measured allowance unchanged; why the cap ruled the field check's callers out
// - PS106-WAIT   the [call] line names only a wait that delayed the call (DelayedWaitFrom)
// - PS106-SRC    the wiring: TryNightRunKnown from a known, released score, the hold before the closing is read, the plan allowance,
//                the wait judged at the plan and cleared at the day's reset, the [call] line's wait text
// - LU106        the lunch deck after vanilla made a lodge's props again (a spring melt): ReseatPick, the sub-object check,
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
    public static class PatrolLoadCallTests
    {
        public static readonly List<string> Report = new List<string>();
        private const string Dir = "mod/SkiResortMod/Systems";
        private const double DayEnd = 15.0;          // EarliestDayShiftEndHour(0.6833): the day shift's earliest end
        private const double Longest = 2.82;         // Gully Express, the area's longest ride (h)
        private const double KnownAfter = 3.0 / 60;  // the night-run state known about 3 game minutes after the load (field check)

        // Corwen's planned lifts on the field check's [call] line (closing 16:30): the move from the target to the line (m) and the last boarding
        // ("by 18:10 at the latest"), so each lift's shortest ride is 16:30 + LapEndHours - that last boarding
        private static readonly string[] LiftName = { "93941 Gully Express", "607173 Lift 4", "887023 First Time", "511664 Village Gondola" };
        private static readonly float[] MoveM = { 102f, 1173f, 49f, 152f };
        private static readonly double[] DayLastBoard = { 16.0 + 36 / 60.0, 18.0 + 10 / 60.0, 18.0 + 32 / 60.0, 17.0 + 46 / 60.0 };

        private enum Rules { Old, Pre104, R106 }

        public static void Run(Func<bool, string, string, bool> check)
        {
            Report.Clear();
            Load(check);
            Hold(check);
            Allow(check);
            Wait(check);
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

        /// <summary>The earliest NeedHourOf of Corwen's planned lifts at <paramref name="close"/> with a zero allowance.</summary>
        private static double Need0(double close)
        {
            double need = double.NaN;
            for (int i = 0; i < MoveM.Length; i++)
            {
                double ride = 16.5 + R.LapEndHours - DayLastBoard[i];
                double n = R.NeedHourOf(close + R.LapEndHours - ride, MoveM[i], 0.0);
                if (double.IsNaN(need) || n < need)
                    need = n;
            }
            return need;
        }

        /// <summary>The plan's call hour (SkiPatrolSweepSystem.PlanCallHour over the pure rules): the earliest NeedHourOf of the lifts with
        /// the allowance, the trips' call (CallHourFor), the roster call (RosterCallHour) and, with the walker roster, RosterHour over it.</summary>
        private static double PlanCall(double close, double allowance, bool pre104, out double need)
        {
            need = Need0(close) - allowance;
            double trip = R.CallHourFor(close, Longest, need);
            double r57 = R.RosterCallHour(close, trip, DayEnd);
            return pre104 ? r57 : R.RosterHour(close, r57);
        }

        /// <summary>One load replayed minute by minute (the patrol pass, nothing measured): the hour of the call (CallPlan: the phase reads
        /// Call), the closing it froze and the plan's allowance. <paramref name="knownAfter"/>: the hold (h). NaN: no call that day.</summary>
        private static double Replay(double load, bool nightRun, Rules rules, out double closeAtCall, out double allowance, double knownAfter = KnownAfter)
        {
            closeAtCall = allowance = double.NaN;
            double planClose = double.NaN, callHour = double.NaN, planAllow = double.NaN;
            for (double h = load; h < 24.0; h += 1.0 / 60)
            {
                bool known = h >= load + knownAfter - 1e-9;
                if (rules == Rules.R106 && R.PlanHeld(false, known))
                    continue;
                bool night = known && nightRun;   // old rules: a held score reads "no night run"
                double close = SkiDayRules.CloseHourOf(night);
                double call;
                if (!double.IsNaN(callHour) && planClose == close)
                    call = callHour;
                else if (!(h >= close - R.MaxWalkCallLeadHours) || h >= close)
                    call = close - R.CallLeadHours;
                else
                {
                    planAllow = rules == Rules.R106 ? R.UnmeasuredAllowance(h, close, Longest, Need0(close), DayEnd) : R.TripCapHours;
                    call = callHour = PlanCall(close, planAllow, rules == Rules.Pre104, out _);
                    planClose = close;
                }
                if (R.PhaseOf(h, close, call) == PatrolPhase.Call)
                {
                    closeAtCall = close;
                    allowance = planAllow;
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
            var al = new double[3, 2, 4];
            for (int r = 0; r < 3; r++)
                for (int a = 0; a < 2; a++)
                    for (int l = 0; l < loads.Length; l++)
                    {
                        at[r, a, l] = Replay(loads[l], a == 0, (Rules)r, out double c, out double allow);
                        cl[r, a, l] = c;
                        al[r, a, l] = allow;
                    }
            string Row(int r, int a) =>
                $"{(Rules)r} {(a == 0 ? "night-run" : "day-close")}: " + string.Join(", ", Array.ConvertAll(new[] { 0, 1, 2, 3 },
                    l => $"{Clock(loads[l])} -> {Clock(at[r, a, l])}" +
                         (double.IsNaN(cl[r, a, l]) ? "" : $" ({Clock(cl[r, a, l])}, {al[r, a, l]:0.00} h)")));
            for (int r = 0; r < 3; r++)
                for (int a = 0; a < 2; a++)
                    rows.Add(Row(r, a));

            // the field finding reproduced: the old rules call at once with 16:30 after the 12:36 load, and so do the rules before the walker roster
            check(cl[0, 0, 1] == 16.5 && at[0, 0, 1] < H(12, 40) && cl[1, 0, 1] == 16.5 && at[1, 0, 1] < H(12, 40), W,
                  $"old and pre-r104 rules: the 12:36 load on a night-run area calls at {Clock(at[0, 0, 1])} / {Clock(at[1, 0, 1])} with the closing 16:30 " +
                  $"(the trips' call {Clock(PlanCall(16.5, R.TripCapHours, true, out double needCap))} at the cap, need {Clock(needCap)})");
            check(cl[0, 0, 2] == 16.5 && cl[1, 0, 2] == 16.5, W, "old and pre-r104: a 14:00 load on a night-run area also calls with 16:30");
            // current rules: the night-run area always calls with 22:00; a load before the 14:00 roster calls at 14:00 with the cap, a later one once
            // its state is known (every call hour then past: the floor)
            check(cl[2, 0, 0] == 22.0 && cl[2, 0, 1] == 22.0 && cl[2, 0, 2] == 22.0 && cl[2, 0, 3] == 22.0, W,
                  "r106: the night-run area calls with the closing 22:00 at every load hour");
            check(Math.Abs(at[2, 0, 0] - 14.0) < 1e-6 && Math.Abs(at[2, 0, 1] - 14.0) < 1e-6 &&
                  Math.Abs(at[2, 0, 2] - (14.0 + KnownAfter)) < 1e-6 && Math.Abs(at[2, 0, 3] - (18.0 + KnownAfter)) < 1e-6 &&
                  al[2, 0, 0] == R.TripCapHours && al[2, 0, 1] == R.TripCapHours && al[2, 0, 2] == R.TripFloorHours, W,
                  $"r106 night-run: 08:00 and 12:36 -> 14:00 at the cap (the walker roster is 14:00 at any allowance), 14:00 -> {Clock(at[2, 0, 2])}, " +
                  $"18:00 -> {Clock(at[2, 0, 3])} at the floor (once its state is known)");
            // the day-close area: never a wrong closing; a morning load keeps the cap's 09:30 call, a midday load gets the largest allowance
            // whose call is still ahead and calls about once its state is known, a 14:00 one at the floor
            bool dayClose = true;
            for (int r = 0; r < 3; r++)
                for (int l = 0; l < 3; l++)
                    dayClose &= cl[r, 1, l] == 16.5;
            check(dayClose && double.IsNaN(at[0, 1, 3]) && double.IsNaN(at[2, 1, 3]), W,
                  "a day-close area calls with 16:30 under every rule; after an 18:00 load it is past its closing: no call");
            check(Math.Abs(at[0, 1, 0] - 9.5) < 1.0 / 60 + 1e-9 && Math.Abs(at[2, 1, 0] - at[0, 1, 0]) < 1e-6 && al[2, 1, 0] == R.TripCapHours, W,
                  $"day-close 08:00: the cap's call {Clock(at[2, 1, 0])} as before r106 (a session's first day plans the same way)");
            check(at[2, 1, 1] >= H(12, 39) - 1e-9 && at[2, 1, 1] <= H(12, 41) + 1e-9 && al[2, 1, 1] > R.TripFloorHours && al[2, 1, 1] < R.TripCapHours &&
                  Math.Abs(at[2, 1, 2] - (14.0 + KnownAfter)) < 1e-6 && al[2, 1, 2] == R.TripFloorHours, W,
                  $"day-close 12:36: called at {Clock(at[2, 1, 1])} with {al[2, 1, 1]:0.00} h (the most that still fits); 14:00: {Clock(at[2, 1, 2])} at the floor");
            // the current rules never call before their own state is known, nor earlier than the old rules for the same closing
            bool never = true;
            for (int a = 0; a < 2; a++)
                for (int l = 0; l < loads.Length; l++)
                    if (!double.IsNaN(at[2, a, l]))
                        never &= at[2, a, l] >= loads[l] + KnownAfter - 1e-9 && (double.IsNaN(at[0, a, l]) || cl[0, a, l] != cl[2, a, l] || at[2, a, l] >= at[0, a, l] - 1e-9);
            check(never, W, "r106 never calls before the night-run state is known, nor earlier than the old rules for the same closing");
            foreach (string row in rows)
                Report.Add("PS106-LOAD " + row);
        }

        // PS106-HOLD
        private static void Hold(Func<bool, string, string, bool> check)
        {
            const string W = "patrol/PS106-HOLD";
            // a day-close load shortly before 16:30: the hold (3 min, or the 1.5 h worst case) ends before the closing: the plan and the call then
            double a1 = Replay(15.0, false, Rules.R106, out double c1, out _), a2 = Replay(H(16, 20), false, Rules.R106, out double c2, out _),
                   a3 = Replay(14.0, false, Rules.R106, out double c3, out _, 1.5), a4 = Replay(H(16, 28), false, Rules.R106, out _, out _),
                   o4 = Replay(H(16, 28), false, Rules.Old, out _, out _), n4 = Replay(H(16, 28), true, Rules.R106, out double cn4, out _);
            check(Math.Abs(a1 - (15.0 + KnownAfter)) < 1e-6 && c1 == 16.5 && Math.Abs(a2 - (H(16, 20) + KnownAfter)) < 1e-6 && c2 == 16.5 &&
                  Math.Abs(a3 - 15.5) < 1e-6 && c3 == 16.5, W,
                  $"day close: a 15:00 load calls at {Clock(a1)}, a 16:20 load at {Clock(a2)}, a 14:00 load with a 1.5 h hold at {Clock(a3)} (the call hour " +
                  "past: at once when the hold ends)");
            check(double.IsNaN(a4) && Math.Abs(o4 - H(16, 28)) < 1e-6 && Math.Abs(n4 - (H(16, 28) + KnownAfter)) < 1e-6 && cn4 == 22.0, W,
                  $"a 16:28 load whose hold ends after the 16:30 closing: no call on a day close (the old rules called at {Clock(o4)} with an unknown " +
                  $"closing), at {Clock(n4)} with 22:00 on a night-run area");
            Report.Add($"PS106-HOLD day close: 15:00 -> {Clock(a1)}, 16:20 -> {Clock(a2)}, 14:00 with a 1.5 h hold -> {Clock(a3)}, 16:28 -> {Clock(a4)} " +
                       $"(old {Clock(o4)}); night-run 16:28 -> {Clock(n4)} (22:00)");
        }

        // PS106-ALLOW
        private static void Allow(Func<bool, string, string, bool> check)
        {
            const string W = "patrol/PS106-ALLOW";
            // the unmeasured allowance: the largest whose call is still ahead; the call never moves into the past
            double n16 = Need0(16.5), n21 = Need0(21.0);
            check(R.UnmeasuredAllowance(H(8, 30), 16.5, Longest, n16, DayEnd) == R.TripCapHours &&
                  R.UnmeasuredAllowance(13.0, 21.0, Longest, n21, DayEnd) == R.TripCapHours &&
                  R.UnmeasuredAllowance(H(14, 3), 21.0, Longest, n21, DayEnd) == R.TripFloorHours &&
                  R.UnmeasuredAllowance(H(15, 3), 16.5, Longest, n16, DayEnd) == R.TripFloorHours, W,
                  "the cap at a morning plan (08:30, 16:30 closing) and at 13:00 (21:00); the floor when even its call is past (14:03 / 15:03)");
            bool fits = true;
            for (double h = H(8, 30); h < 16.5; h += 1.0 / 60)
            {
                double a = R.UnmeasuredAllowance(h, 16.5, Longest, n16, DayEnd);
                double call = R.PlanCallHourOf(16.5, Longest, n16, a, DayEnd);
                fits &= a >= R.TripFloorHours && a <= R.TripCapHours && (a == R.TripFloorHours || call >= h - R.PlanSlackHours - 1e-9) &&
                        (a >= R.TripCapHours - 1e-9 || R.PlanCallHourOf(16.5, Longest, n16, a + 1.0 / 60, DayEnd) < h - R.PlanSlackHours);
            }
            check(fits, W, "16:30 closing, every plan minute 08:30-16:29: within [floor, cap], its call not past (unless the floor), one more minute would be");
            check(Math.Abs(R.PlanCallHourOf(21.0, Longest, n21, 2.0, DayEnd) - PlanCall(21.0, 2.0, false, out _)) < 1e-9 &&
                  Math.Abs(R.PlanCallHourOf(16.5, Longest, double.NaN, 2.0, DayEnd) - R.RosterHour(16.5, R.RosterCallHour(16.5, R.CallHourOf(16.5, Longest), DayEnd))) < 1e-9, W,
                  "PlanCallHourOf is the plan's chain (CallHourFor, RosterCallHour, RosterHour); no need: the plain call");
            check(R.TripAllowance(double.NaN, double.NaN) == R.TripCapHours && R.TripAllowance(double.NaN, double.NaN, 2.5) == 2.5 &&
                  R.TripAllowance(double.NaN, double.NaN, 0.5) == R.TripFloorHours && R.TripAllowance(double.NaN, double.NaN, double.NaN) == R.TripCapHours &&
                  Math.Abs(R.TripAllowance(2.4, double.NaN, 1.5) - 3.0) < 1e-9, W,
                  "TripAllowance: nothing measured reads the plan's unmeasured value within [floor, cap] (the cap by default); a measured one ignores it");
            var mem = new R.TripMemory();
            check(mem.AllowanceFor(2.5) == 2.5 && mem.AllowanceHours == R.TripCapHours &&
                  mem.Text(2.5).StartsWith("trip allowance 2.50 h (nothing measured, the cap's call already past: the largest allowance whose call is still ahead;", StringComparison.Ordinal) &&
                  mem.Text(R.TripFloorHours).Contains("nothing measured, the call at any larger allowance already past: the floor") &&
                  mem.Text().Contains("nothing measured: the cap") && mem.Text() == mem.Text(R.TripCapHours), W, "TripMemory's text names the plan's allowance: " + mem.Text(2.5));
            mem.NoteGuests(1, 24, 24 * 2.4);
            check(Math.Abs(mem.AllowanceFor(1.5) - 3.0) < 1e-9 && mem.Text(1.5) == mem.Text(), W, "24 guest trips of 2.40 h: measured, 3.00 h whatever the plan offered");
            check(R.PlanHeld(false, false) && !R.PlanHeld(false, true) && !R.PlanHeld(true, false), W,
                  "held: not called and the night-run state not known; a called area keeps its closing");
            // field check: at 12:37 with the cap and the 16:30 closing, Lift 4's callers by car were predicted late (5 open slots)
            double lb4 = DayLastBoard[1];
            check(R.PredictedLate(H(12, 37), lb4, MoveM[1], R.TripCapHours) && !R.PredictedLate(13.0, lb4, MoveM[1], R.TripFloorHours), W,
                  "a 16:30 closing called at 12:37: a car caller for Lift 4 is late at the cap (the r105 B open slots), in time at the floor from 13:00");
            double lbNight = 21.0 + R.LapEndHours - (16.5 + R.LapEndHours - lb4);
            double r57Cap = R.RosterCallHour(21.0, R.CallHourFor(21.0, Longest, PlanNeed(21.0, R.TripCapHours)), DayEnd);
            check(!R.PredictedLate(r57Cap, lbNight, MoveM[1], R.TripCapHours), W,
                  $"21:00 after the load (the cap at the 13:00 plan): Lift 4's car callers in time from the r57 roster {Clock(r57Cap)}");
            Report.Add($"PS106-ALLOW unmeasured allowance, 16:30 closing: 08:30 {R.UnmeasuredAllowance(H(8, 30), 16.5, Longest, n16, DayEnd):0.00} h, " +
                       $"12:39 {R.UnmeasuredAllowance(H(12, 39), 16.5, Longest, n16, DayEnd):0.00} h, 15:03 {R.UnmeasuredAllowance(H(15, 3), 16.5, Longest, n16, DayEnd):0.00} h; " +
                       $"21:00 closing: 13:00 {R.UnmeasuredAllowance(13.0, 21.0, Longest, n21, DayEnd):0.00} h, 14:03 {R.UnmeasuredAllowance(H(14, 3), 21.0, Longest, n21, DayEnd):0.00} h");
        }

        // PS106-WAIT
        private static void Wait(Func<bool, string, string, bool> check)
        {
            const string W = "patrol/PS106-WAIT";
            var morning = new List<double> { H(8, 30), H(8, 31), H(8, 32) };
            var midday = new List<double> { H(12, 36), H(12, 37), H(12, 38) };
            var evening = new List<double> { 18.0, H(18, 1), H(18, 2) };
            check(R.DelayedWaitFrom(morning, 13.0) == -1 && R.DelayedWaitFrom(midday, 9.5) == 0 && R.DelayedWaitFrom(midday, H(12, 37)) == 1 &&
                  R.DelayedWaitFrom(evening, 15.0) == 0 && R.DelayedWaitFrom(null, 13.0) == -1 && R.DelayedWaitFrom(midday, double.NaN) == -1, W,
                  "a wait before the call hour delayed nothing (a morning load, a 13:00 call); one at or after it did, from the first such pass");
            check(R.CallWaitText(0, 0, "", "13:00") == "" &&
                  R.CallWaitText(8, 3, "12:36", "12:39").Contains(" the call waited from 12:36 to 12:39 (3 pass(es)) for the area's night-run state") &&
                  R.CallWaitText(8, 3, "12:36", "12:39").Contains(" 8 pass(es) held while the load settled;"), W, "the [call] line's wait text");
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
            int close = pass.IndexOf("double close = area.Called ? area.CloseHour : SkiDayRules.CloseHourOf(night, m_Daylight.DayClose);", StringComparison.Ordinal);
            check(pass.Contains("bool nightKnown = m_SkiDays.TryNightRunKnown(sign, out bool n);") && pass.Contains("bool night = nightKnown && n;") &&
                  hold > 0 && close > hold && !pass.Contains("TryNightRunOpen"), W,
                  "the pass reads the night-run state from a known, released score and holds the area before it reads the closing");
            string plan = Body(s, "private double PlanCallHour(");
            check(plan.Contains("double unmeasured = PatrolSweepRules.UnmeasuredAllowance(hour, close, area.LongestRideHours, need0, area.DayShiftEndHour);") &&
                  plan.Contains("area.TripHours = m_TripMemory.AllowanceFor(unmeasured);") && plan.Contains("area.TripText = m_TripMemory.Text(unmeasured);") &&
                  plan.Contains("PatrolSweepRules.NeedHourOf(lastBoard, walk, 0.0)") && plan.Contains("area.NeedHour = double.IsNaN(need0) ? double.NaN : need0 - area.TripHours;") &&
                  plan.IndexOf("area.TripHours = m_TripMemory.AllowanceFor(", StringComparison.Ordinal) < plan.IndexOf("area.TripCallHour = ", StringComparison.Ordinal) &&
                  !plan.Contains("m_TripMemory.AllowanceHours"), W, "the plan's allowance: the measured one, else the largest whose call is still ahead");
            int judge = pass.IndexOf("JudgeWait(area, callHour, now);", StringComparison.Ordinal);
            check(judge > pass.IndexOf("double callHour = ", StringComparison.Ordinal) && judge < pass.IndexOf("PatrolPhase phase = ", StringComparison.Ordinal) &&
                  pass.Contains("else if (area.NightWaitJudged || area.SettlePasses > 0)") && pass.Contains("ClearWait(area);") &&
                  Body(s, "private static void JudgeWait(").Contains("PatrolSweepRules.DelayedWaitFrom(area.NightWaitHours, callHour)"), W,
                  "the wait is judged against the plan's call right after the hold and cleared at the day's reset");
            check(s.Contains("allowanceHours\\\":\").Append(double.IsNaN(m_PlanTripHours) ? \"null\"") && s.Contains("m_PlanTripHours = area.TripHours;"), W,
                  "the bridge's tripMemory.allowanceHours is the plan's allowance");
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
            check(deckOf.Contains("else if (DeckSubChanged(d, false))") && deckOf.Contains("BuildDeckLodge(d);"), S,
                  "a seated check or a pick (DeckOf) caches the lodge again when its sub-object list changed");
            string build = Body(d, "private void BuildDeckLodge(");
            check(build.Contains("if (d.SigSet && sig != d.SubSig)") && Regex.Matches(d, @"m_DeckSubChanges\+\+").Count == 1 &&
                  build.Contains("m_DeckSubChanges++;") && build.Contains("d.SubSig = sig;"), S,
                  "every rebuild with a changed list counts (whichever path asked for it), only there");
            int busy = build.IndexOf("DeckBusyRead(d, at);", StringComparison.Ordinal);
            check(busy > 0 && busy < build.IndexOf("foreach (int o in m_DeckLost)", StringComparison.Ordinal) &&
                  build.Contains("if (m_DeckLost.Count + m_DeckLostHolds.Count > 0 && d.Reachable > 0)") &&
                  Body(d, "private int DeckSuccessor(").Contains("s.TakenBy == Entity.Null && !DeckHeld(d, i, now) && !s.Busy") &&
                  Body(d, "private int DeckSuccessor(").Contains("SkiLunchRules.ReseatPick(m_ReseatIn, old.PropPos, old.Pos)") &&
                  build.Contains("m_DeckReseated++;") && build.Contains("m_DeckLostSeat++;") && build.Contains("m_DeckHoldsCarried++;") &&
                  build.Contains("m_DeckLostHolds.Add(o);"), S,
                  "a luncher whose prop went takes the successor's open seat (no luncher, no live hold, no town visitor, read first), else stands up; " +
                  "a family's live hold moves with it");
            check(Body(d, "public string DevLunchSeats(").Contains("catch (System.Exception e)"), S, "the bridge read's rebuild turns the lunch off on an exception, as RefreshLunchLinks");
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
