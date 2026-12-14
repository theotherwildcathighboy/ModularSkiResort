// The open slots of the patrol roster and the late roster (a field check, night B: three slots of one lift stayed open all night).
// - PS107-OPEN   night B replayed minute by minute from the roster: LastBoard 22:40, a move of 1173 m, the allowance 3.07 h, one staff
//                member on duty from 13:41 to 16:00, nobody on duty at the slots' call 17:26, ten at home on foot 1.4 km or more away.
//                The old rules swap the staff member on duty in for a caller from home and leave all three slots open. The current
//                rules fill one slot with it (at the late roster or at the slots' first try), and the caller from home still goes.
// - PS107-EVEN   the evening case: nobody free on duty at the first try, an evening worker and two car owners at the slots' call
//                17:37: the same three fills under both rules. A caller from home sent after the evening worker came in: the old
//                rules swap, the current rules fill a slot
// - PS107-KEEP   a slot filled before its own call whose staff member is gone at the send: the slot keeps its call and the full search
//                then (a car owner home by 17:00 takes it), not a search at once that leaves it done hours early
// - PS107-NONE   nobody on duty all day: the slots keep their call and the full search, the same result as the old rules; the
//                [replace] text does not say that on-duty staff could make it
// - PS107-RULES  OpenSlotTryHour, OpenSlotFirstTryOnDuty, LateRosterOf, OpenSlotFor, PlanLineText, NoStandInText
// - PS107-SRC    the wiring in SkiPatrolSweepSystem
// Where-tags `patrol/PS107-*`.

using System;
using System.Collections.Generic;
using System.IO;
using SkiResortMod.Systems;
using R = SkiResortMod.Systems.PatrolSweepRules;

namespace LiftBatch
{
    public static class PatrolOpenSlotTests
    {
        public static readonly List<string> Report = new List<string>();
        private const string Dir = "mod/SkiResortMod/Systems";
        private const double Close = 21.0;
        private const double Longest = 2.9;          // the area's longest ride (h): the plain call 17:36, as on the field [call] line
        private const double Roster = 13.0;          // the walker roster: the roster runs then
        private const double PickRoster = 14.75;     // the shift roster: the pick rules and the open slots' first try
        private static readonly double OpenLastBoard = H(22, 40), CallerLastBoard = H(22, 16);
        private const float OpenMoveM = 1173f, CallerMoveM = 152f;

        public static void Run(Func<bool, string, string, bool> check)
        {
            Report.Clear();
            Rules(check);
            NightB(check);
            Evening(check);
            KeepCall(check);
            NoneOnDuty(check);
            Sources(check);
        }

        private static double H(int h, int m) => h + m / 60.0;

        private static string Clock(double h)
        {
            if (double.IsNaN(h))
                return "-";
            int m = (int)Math.Round(h * 60.0);
            return $"{m / 60 % 24:00}:{m % 60:00}";
        }

        // ---------------------------------------------------------------- the model
        private sealed class Worker
        {
            public string Id;
            public double OnFrom = double.NaN, OnUntil = double.NaN;   // on duty from / until (h); NaN: never on duty
            public float HomeM = float.NaN;                            // home to the slot's target (m); NaN: never free at home
            public double HomeFrom;                                    // free at home from (h)
            public bool Car;
            public bool Taken;
            public bool OnDuty(double h) => !double.IsNaN(OnFrom) && h >= OnFrom - 1e-9 && h < OnUntil - 1e-9;
            public bool AtHome(double h) => !float.IsNaN(HomeM) && h >= HomeFrom - 1e-9 && !OnDuty(h);
        }

        private sealed class Slot
        {
            public string Lift, Who, How, Text = "", InsteadOf, Lost;
            public double LastBoardH, Due, OpenCall, At = double.NaN;
            public float MoveM;
            public bool Open, DutyTry, Done, Pending;   // Pending: filled, its send on the next pass
        }

        private sealed class Night
        {
            public readonly List<Slot> Sends = new List<Slot>();
            public readonly List<Worker> Staff = new List<Worker>();
            public double Allowance;
            public bool KeepCall = true;   // a filled slot whose staff member is gone before its call keeps the call (false: a search at once)
            public int Swaps, LateFills;
        }

        private static double SlotCall(double allowance) =>
            Math.Max(PickRoster, R.CallHourFor(Close, Longest, R.NeedHourOf(OpenLastBoard, OpenMoveM, allowance)));

        /// <summary>A night: <paramref name="open"/> open slots of the far lift, an optional caller from home sent at <paramref
        /// name="callerAt"/>, the staff. <paramref name="current"/>: the open slots get their first try (OpenSlotTryHour).</summary>
        private static Night Make(bool current, double allowance, int open, double callerAt, List<Worker> staff, double rosterHour = Roster)
        {
            var n = new Night { Allowance = allowance };
            n.Staff.AddRange(staff);
            if (!double.IsNaN(callerAt))
                n.Sends.Add(new Slot { Lift = "864840", Who = "775958:1", LastBoardH = CallerLastBoard, MoveM = CallerMoveM, Due = callerAt });
            double due = SlotCall(allowance);
            double tryAt = R.OpenSlotTryHour(Math.Max(rosterHour, PickRoster), due);
            bool dutyTry = current && R.OpenSlotFirstTryOnDuty(tryAt, due, rosterHour);
            for (int i = 0; i < open; i++)
                n.Sends.Add(new Slot
                {
                    Lift = "116403", LastBoardH = OpenLastBoard, MoveM = OpenMoveM, Open = true, Due = dutyTry ? tryAt : due, OpenCall = due,
                    DutyTry = dutyTry,
                });
            return n;
        }

        private static bool Reaches(double h, double trip, Slot s) =>
            R.CanStillReach(R.Frames(h), trip, R.MoveFrames(s.MoveM), R.Frames(s.LastBoardH));

        private static Worker FreeOnDuty(Night n, double h)
        {
            foreach (Worker w in n.Staff)
                if (!w.Taken && w.OnDuty(h))
                    return w;
            return null;
        }

        /// <summary>The send of one slot at <paramref name="h"/>, as CallSend over the pure rules (FindStandIn: on duty first, then the
        /// lowest CallerRank at home that can still reach the line).</summary>
        private static void SendOne(Night n, Slot s, double h, bool current)
        {
            if (s.Open && s.Pending)
            {
                // the send of a filled slot: its staff member read again
                Worker w = n.Staff.Find(x => x.Id == s.Who);
                s.Pending = false;
                if (w.OnDuty(h) || w.AtHome(h))
                {
                    s.Done = true;
                    return;
                }
                s.Lost = s.Who;
                s.Who = s.How = null;
                s.At = double.NaN;
                s.DutyTry = false;
                s.Due = n.KeepCall && h < s.OpenCall - 1e-9 ? s.OpenCall : h;
                return;
            }
            if (s.Who == null && s.Open)
            {
                bool dutyOk = Reaches(h, R.TripAllowanceHours, s);
                Worker duty = dutyOk ? FreeOnDuty(n, h) : null;
                if (current && s.DutyTry)
                {
                    s.DutyTry = false;
                    if (duty == null)
                    {
                        s.Due = s.OpenCall;   // nobody free on duty: its own call and the full search then
                        return;
                    }
                    Fill(s, duty, h, "first try on duty");
                    return;
                }
                if (duty != null)
                {
                    Fill(s, duty, h, "call, on duty");
                    return;
                }
                bool homeOk = Reaches(h, n.Allowance, s);
                Worker best = null;
                uint bestRank = uint.MaxValue;
                int dutyFree = 0, atHome = 0, homeLate = 0;
                foreach (Worker w in n.Staff)
                {
                    if (w.Taken)
                        continue;
                    if (w.OnDuty(h))
                        dutyFree++;
                    if (!w.AtHome(h))
                        continue;
                    atHome++;
                    if (!homeOk)
                        continue;
                    double trip = R.CallerTripHours(w.Car, w.HomeM, n.Allowance);
                    if (!Reaches(h, trip, s))
                    {
                        homeLate++;
                        continue;
                    }
                    uint rank = R.CallerRank(trip, w.HomeM);
                    if (rank < bestRank)
                    {
                        best = w;
                        bestRank = rank;
                    }
                }
                if (best != null)
                {
                    Fill(s, best, h, best.Car ? "call, a car owner" : "call, from home");
                    return;
                }
                s.Done = true;
                s.At = h;
                s.Text = current
                    ? R.NoStandInText(Clock(s.LastBoardH), dutyOk, homeOk, n.Allowance, homeLate, true, dutyFree, atHome)
                    : OldNoStandInText(Clock(s.LastBoardH), dutyOk, homeOk, n.Allowance, homeLate, true, dutyFree, atHome);
                return;
            }
            // a pick from home at its send: the late roster
            Worker on = FreeOnDuty(n, h);
            bool reachesOwn = Reaches(h, R.TripAllowanceHours, s);
            R.LateRoster plan;
            int fill = -1;
            if (current)
            {
                var openAt = new List<int>();
                var lastBoard = new List<uint>();
                var move = new List<uint>();
                for (int i = 0; i < n.Sends.Count; i++)
                    if (n.Sends[i].Open && !n.Sends[i].Done && n.Sends[i].Who == null)
                    {
                        openAt.Add(i);
                        lastBoard.Add(R.Frames(n.Sends[i].LastBoardH));
                        move.Add(R.MoveFrames(n.Sends[i].MoveM));
                    }
                int slot = R.OpenSlotFor(lastBoard, move, R.Frames(h));
                plan = R.LateRosterOf(openAt.Count > 0, slot >= 0, reachesOwn);
                if (slot >= 0)
                    fill = openAt[slot];
            }
            else
                plan = reachesOwn ? R.LateRoster.Swap : R.LateRoster.None;   // the old late roster: always the swap
            if (on != null && plan == R.LateRoster.FillOpen)
            {
                Fill(n.Sends[fill], on, h, "late roster, on duty");
                n.LateFills++;
            }
            else if (on != null && plan == R.LateRoster.Swap)
            {
                s.InsteadOf = s.Who;
                s.Who = on.Id;
                on.Taken = true;
                n.Swaps++;
            }
            s.Done = true;
            s.At = h;
        }

        private static void Fill(Slot s, Worker w, double h, string how)
        {
            s.Who = w.Id;
            s.How = how;
            s.At = h;
            s.Pending = true;   // sent on the next pass, read again then
            s.Due = h + 1.0 / 60;
            w.Taken = true;
        }

        /// <summary>The night minute by minute from the roster: one send a minute, the first due in the roster's order.</summary>
        private static void Replay(Night n, bool current)
        {
            for (int m = (int)(Roster * 60); m < 24 * 60; m++)
            {
                double h = m / 60.0;
                foreach (Slot s in n.Sends)
                    if (!s.Done && h >= s.Due - 1e-9)
                    {
                        SendOne(n, s, h, current);
                        break;
                    }
            }
        }

        private static int Filled(Night n)
        {
            int k = 0;
            foreach (Slot s in n.Sends)
                if (s.Open && s.Who != null)
                    k++;
            return k;
        }

        private static string Text(Night n)
        {
            var parts = new List<string>();
            foreach (Slot s in n.Sends)
                parts.Add(s.Open
                    ? $"open {s.Lift}: " + (s.Who != null ? $"{s.Who} ({s.How}) {Clock(s.At)}" : $"not filled {Clock(s.At)}")
                    : $"caller {s.Lift}: {s.Who}" + (s.InsteadOf != null ? $" instead of {s.InsteadOf}" : "") + $" {Clock(s.At)}");
            return string.Join("; ", parts);
        }

        /// <summary>The [replace] text before the rule: it said "on duty could" with nobody free on duty.</summary>
        private static string OldNoStandInText(string lastBoard, bool dutyOk, bool homeOk, double trip, int homeLate, bool searched, int dutyFree, int atHome) =>
            $"no free staff member can still stand in line by {lastBoard} (on duty {(dutyOk ? "could" : "could not")} with a " +
            $"{R.TripAllowanceHours:0.0} h trip, from home {(homeOk ? "could" : "could not")} with {trip:0.00} h" +
            (homeLate > 0 ? $", {homeLate} at home predicted late on foot" : "") +
            (searched ? $", {dutyFree} on duty and {atHome} at home not in the day's sends" : "");

        // ---------------------------------------------------------------- the staff of the nights
        private static List<Worker> NightBStaff(bool withOnDuty)
        {
            var staff = new List<Worker>();
            if (withOnDuty)
                staff.Add(new Worker { Id = "131338:3", OnFrom = H(13, 41), OnUntil = 16.0 });
            for (int i = 0; i < 10; i++)
                staff.Add(new Worker { Id = $"home{i + 1}", HomeM = 1400f + 100f * i, HomeFrom = 0.0 });
            return staff;
        }

        private static List<Worker> EveningStaff()
        {
            var staff = new List<Worker>
            {
                new Worker { Id = "evening", OnFrom = 17.0, OnUntil = 25.0 },
                new Worker { Id = "car800", HomeM = 800f, HomeFrom = 16.5, Car = true },
                new Worker { Id = "car1000", HomeM = 1000f, HomeFrom = 16.5, Car = true },
            };
            for (int i = 0; i < 4; i++)
                staff.Add(new Worker { Id = $"walk{i + 1}", HomeM = 1500f + 200f * i, HomeFrom = 0.0 });
            return staff;
        }

        // ---------------------------------------------------------------- PS107-OPEN
        private static void NightB(Func<bool, string, string, bool> check)
        {
            const string W = "patrol/PS107-OPEN";
            const double Allow = 3.07;
            double due = SlotCall(Allow);
            check(Math.Abs(due - H(17, 26)) < 2.0 / 60, W, $"the slots' call at the allowance is {Clock(due)} (field: 17:26)");
            bool allLate = true;
            foreach (Worker w in NightBStaff(false))
                allLate &= R.PredictedLate(PickRoster, OpenLastBoard, OpenMoveM, R.CallerTripHours(w.Car, w.HomeM, Allow));
            check(allLate, W, "every caller at home 1.4 km or more away on foot is predicted late at the shift roster: the slots stay open");
            bool noneAtCall = true;
            foreach (Worker w in NightBStaff(false))
                noneAtCall &= !R.CanStillReach(R.Frames(due), R.CallerTripHours(w.Car, w.HomeM, Allow), R.MoveFrames(OpenMoveM), R.Frames(OpenLastBoard));
            check(noneAtCall, W, "nobody at home can still reach the line at the slots' call (homes within about 0.9 km could)");

            // the caller from home sent at 13:41, as in the field
            Night old = Make(false, Allow, 3, H(13, 41), NightBStaff(true));
            Replay(old, false);
            Night cur = Make(true, Allow, 3, H(13, 41), NightBStaff(true));
            Replay(cur, true);
            Report.Add("PS107-OPEN night B, the old rules:     " + Text(old));
            Report.Add("PS107-OPEN night B, the current rules: " + Text(cur));
            check(old.Swaps == 1 && Filled(old) == 0 && old.Sends[0].Who == "131338:3" && old.Sends[0].InsteadOf == "775958:1", W,
                  "the old rules: the late roster swaps 131338:3 in for 775958:1 at 13:41, no open slot is filled (the field result)");
            check(cur.Swaps == 0 && cur.LateFills == 1 && Filled(cur) == 1 && cur.Sends[0].Who == "775958:1" && cur.Sends[0].InsteadOf == null &&
                  cur.Sends[1].Who == "131338:3" && Math.Abs(cur.Sends[1].At - H(13, 41)) < 1e-6, W,
                  "the current rules: 131338:3 fills an open slot at 13:41 and 775958:1 from home still goes");
            check(!cur.Sends[2].DutyTry && cur.Sends[2].Who == null && Math.Abs(cur.Sends[2].At - due) < 1.5 / 60 &&
                  cur.Sends[3].Who == null, W, "the other two slots found nobody on duty at 14:45 and kept their call and its full search");

            // the caller sent after the first try: the first try at the shift roster fills the slot
            Night first = Make(true, Allow, 3, H(15, 10), NightBStaff(true));
            Replay(first, true);
            Report.Add("PS107-OPEN caller at 15:10, the current rules: " + Text(first));
            check(Filled(first) == 1 && first.Sends[1].Who == "131338:3" && first.Sends[1].How == "first try on duty" &&
                  Math.Abs(first.Sends[1].At - PickRoster) < 1e-6 && first.Sends[0].Who == "775958:1" && first.Swaps == 0, W,
                  "the first try at 14:45 takes 131338:3 (on duty until 16:00); the caller from home goes at 15:10, no swap");
        }

        // ---------------------------------------------------------------- PS107-EVEN
        private static void Evening(Func<bool, string, string, bool> check)
        {
            const string W = "patrol/PS107-EVEN";
            const double Allow = 2.89;
            double due = SlotCall(Allow);
            check(Math.Abs(due - H(17, 37)) < 2.0 / 60, W, $"the slots' call at the allowance is {Clock(due)} (field: 17:37)");
            Night old = Make(false, Allow, 3, double.NaN, EveningStaff());
            Replay(old, false);
            Night cur = Make(true, Allow, 3, double.NaN, EveningStaff());
            Replay(cur, true);
            Report.Add("PS107-EVEN the old rules:     " + Text(old));
            Report.Add("PS107-EVEN the current rules: " + Text(cur));
            check(Text(old) == Text(cur) && Filled(cur) == 3 && cur.Sends[0].Who == "evening" && cur.Sends[1].Who == "car800" &&
                  cur.Sends[2].Who == "car1000" && Math.Abs(cur.Sends[0].At - due) < 1.5 / 60, W,
                  "nobody free on duty at the first try: at the slots' call the evening worker and the two car owners fill them, as before");

            Night oldLate = Make(false, Allow, 3, H(17, 20), EveningStaff());
            Replay(oldLate, false);
            Night curLate = Make(true, Allow, 3, H(17, 20), EveningStaff());
            Replay(curLate, true);
            Report.Add("PS107-EVEN caller at 17:20, the old rules:     " + Text(oldLate));
            Report.Add("PS107-EVEN caller at 17:20, the current rules: " + Text(curLate));
            check(oldLate.Swaps == 1 && Filled(oldLate) == 2 && curLate.Swaps == 0 && Filled(curLate) == 3 && curLate.Sends[0].Who == "775958:1", W,
                  "a caller from home sent after the evening worker came in: the old swap leaves a slot open, the fill leaves none");
        }

        // ---------------------------------------------------------------- PS107-KEEP
        private static void KeepCall(Func<bool, string, string, bool> check)
        {
            const string W = "patrol/PS107-KEEP";
            const double Allow = 3.07;
            double due = SlotCall(Allow);
            // far walkers (2.0-2.9 km: nobody on foot reaches the line from 13:42), a staff member gone before the send, a car owner
            List<Worker> Staff(float nearestM)
            {
                var staff = new List<Worker>();
                for (int i = 0; i < 10; i++)
                    staff.Add(new Worker { Id = $"home{i + 1}", HomeM = nearestM + 100f * i, HomeFrom = 0.0 });
                staff.Add(new Worker { Id = "brief", OnFrom = H(13, 41), OnUntil = H(13, 42) });   // gone before the slot's send
                staff.Add(new Worker { Id = "car900", HomeM = 900f, HomeFrom = 17.0, Car = true });   // home with its car by 17:00
                return staff;
            }
            Night keep = Make(true, Allow, 1, H(13, 41), Staff(2000f));
            Replay(keep, true);
            Night atOnce = Make(true, Allow, 1, H(13, 41), Staff(2000f));
            atOnce.KeepCall = false;
            Replay(atOnce, true);
            Report.Add("PS107-KEEP the slot keeps its call:   " + Text(keep));
            Report.Add("PS107-KEEP a search at once instead: " + Text(atOnce));
            check(keep.LateFills == 1 && keep.Sends[1].Lost == "brief" && keep.Sends[1].Who == "car900" &&
                  Math.Abs(keep.Sends[1].At - due) < 1.5 / 60 && keep.Sends[0].Who == "775958:1", W,
                  "the late roster fills the slot at 13:41, its staff member is gone at 13:42: the slot keeps its call and a car owner takes it then");
            check(atOnce.Sends[1].Who == null && atOnce.Sends[1].At < 14.0, W,
                  "a search at once (13:42) finds nobody and leaves the slot done hours before its call");
            // the trade: with walkers from 1.4 km, a search at once still finds one, the kept call does not (reported, no check)
            Night nearKeep = Make(true, Allow, 1, H(13, 41), Staff(1400f));
            Replay(nearKeep, true);
            Night nearOnce = Make(true, Allow, 1, H(13, 41), Staff(1400f));
            nearOnce.KeepCall = false;
            Replay(nearOnce, true);
            Report.Add("PS107-KEEP walkers from 1.4 km, the slot keeps its call:   " + Text(nearKeep));
            Report.Add("PS107-KEEP walkers from 1.4 km, a search at once instead: " + Text(nearOnce));
        }

        // ---------------------------------------------------------------- PS107-NONE
        private static void NoneOnDuty(Func<bool, string, string, bool> check)
        {
            const string W = "patrol/PS107-NONE";
            const double Allow = 3.07;
            Night old = Make(false, Allow, 3, H(13, 41), NightBStaff(false));
            Replay(old, false);
            Night cur = Make(true, Allow, 3, H(13, 41), NightBStaff(false));
            Replay(cur, true);
            Report.Add("PS107-NONE the old rules:     " + Text(old));
            Report.Add("PS107-NONE the current rules: " + Text(cur));
            Report.Add("PS107-NONE [replace] text before: " + old.Sends[1].Text);
            Report.Add("PS107-NONE [replace] text now:    " + cur.Sends[1].Text);
            check(Text(old) == Text(cur) && Filled(cur) == 0 && cur.Sends[0].Who == "775958:1", W,
                  "nobody on duty: the slots keep their call and the full search, the same result as before");
            check(old.Sends[1].Text.Contains("on duty could with a 1.5 h trip") && !cur.Sends[1].Text.Contains("on duty could") &&
                  cur.Sends[1].Text.Contains("(nobody free on duty, from home could with 3.07 h, 10 at home predicted late on foot, 10 at home not in the day's sends"), W,
                  "the [replace] text says nobody was free on duty instead of \"on duty could\"");
        }

        // ---------------------------------------------------------------- PS107-RULES
        private static void Rules(Func<bool, string, string, bool> check)
        {
            const string W = "patrol/PS107-RULES";
            check(R.OpenSlotTryHour(14.75, 17.43) == 14.75 && R.OpenSlotTryHour(18.0, 17.43) == 17.43 && R.OpenSlotTryHour(double.NaN, 17.43) == 17.43 &&
                  R.OpenSlotTryHour(14.75, double.NaN) == 14.75, W, "the first try: the shift roster or now, never after the slot's call");
            check(R.OpenSlotFirstTryOnDuty(14.75, 17.43, 13.0) && !R.OpenSlotFirstTryOnDuty(17.43, 17.43, 13.0) &&
                  !R.OpenSlotFirstTryOnDuty(double.NaN, 17.43, 13.0) && !R.OpenSlotFirstTryOnDuty(14.75, double.NaN, 13.0) &&
                  !R.OpenSlotFirstTryOnDuty(14.75, 17.43, 14.75) && !R.OpenSlotFirstTryOnDuty(14.75, 17.43, double.NaN), W,
                  "a first try with on-duty staff only after the roster's own hour and before the slot's call");
            Night same = Make(true, 3.07, 3, double.NaN, NightBStaff(true), PickRoster);
            check(!same.Sends[0].DutyTry && Math.Abs(same.Sends[0].Due - SlotCall(3.07)) < 1e-9, W,
                  "a roster at the shift roster's hour: no first try (it took every staff member on duty), the slot goes to its call");
            check(R.LateRosterOf(true, true, true) == R.LateRoster.FillOpen && R.LateRosterOf(true, true, false) == R.LateRoster.FillOpen &&
                  R.LateRosterOf(true, false, true) == R.LateRoster.None && R.LateRosterOf(true, false, false) == R.LateRoster.None &&
                  R.LateRosterOf(false, false, true) == R.LateRoster.Swap && R.LateRosterOf(false, false, false) == R.LateRoster.None, W,
                  "an open slot waits: fill it or change nothing (no swap); none waits: the swap as before");
            uint now = R.Frames(H(13, 41));
            var lb = new List<uint> { R.Frames(OpenLastBoard), R.Frames(H(22, 10)), R.Frames(H(15, 0)) };
            var mv = new List<uint> { R.MoveFrames(OpenMoveM), R.MoveFrames(100f), R.MoveFrames(100f) };
            check(R.OpenSlotFor(lb, mv, now) == 1 && R.OpenSlotFor(new List<uint> { lb[2] }, new List<uint> { mv[2] }, now) == -1 &&
                  R.OpenSlotFor(new List<uint>(), new List<uint>(), now) == -1 &&
                  R.OpenSlotFor(new List<uint> { lb[0], lb[0] }, new List<uint> { mv[0], mv[0] }, now) == 0, W,
                  "the earliest LastBoard it can still reach (one at 15:00 is out of reach with a 1.5 h trip); a tie takes the first");
            string plan = R.PlanLineText("131628:3", "13:00", 8, 0, 4, 1, 3, "13:01", "17:36");
            Report.Add("PS107-RULES " + plan);
            check(plan == "Patrol [plan] area 131628:3 at 13:00: 8 picked (0 on duty, 4 from home, 1 standby, 3 open slots), sends 13:01-17:36; " +
                         "the [call] line follows the last send" && !plan.Contains("Patrol [roster]") && !plan.Contains("[call] area") &&
                  !System.Text.RegularExpressions.Regex.IsMatch(plan, @"Patrol \[call\] area \S+: \d+ patrol jobs"), W,
                  "the [plan] line: its own tag, never the [roster] tag, never the [call] line's pattern of the field scripts");
            string some = R.NoStandInText("22:40", false, true, 3.07, 2, true, 1, 4);
            check(some == "no free staff member can still stand in line by 22:40 (on duty could not with a 1.5 h trip, from home could with 3.07 h, " +
                          "2 at home predicted late on foot, 1 on duty and 4 at home not in the day's sends" &&
                  R.NoStandInText("22:40", false, false, 3.07, 0, false, 0, 0) ==
                  "no free staff member can still stand in line by 22:40 (on duty could not with a 1.5 h trip, from home could not with 3.07 h", W,
                  "with staff on duty, or with no search, the text is as before");
        }

        // ---------------------------------------------------------------- PS107-SRC
        private static void Sources(Func<bool, string, string, bool> check)
        {
            const string W = "patrol/PS107-SRC";
            string s = File.ReadAllText(Path.Combine(Dir, "SkiPatrolSweepSystem.cs"));
            string staff = Body(s, "private void CallStaff(");
            check(staff.Contains("double tryAt = PatrolSweepRules.OpenSlotTryHour(earliest, due);") &&
                  staff.Contains("bool dutyTry = PatrolSweepRules.OpenSlotFirstTryOnDuty(tryAt, due, hour);") &&
                  staff.Contains("DueHour = dutyTry ? tryAt : due, OpenCall = due, DutyTry = dutyTry,") &&
                  staff.Contains("Open = true"), W, "an open slot's first try at the shift roster (earliest), its own call kept for the full search");
            int step = staff.IndexOf("area.Step = CallStep.Send;", StringComparison.Ordinal);
            check(step > 0 && staff.IndexOf("Mod.Log.Info(PlanLine(area, hour));", StringComparison.Ordinal) > step &&
                  Body(s, "private string PlanLine(").Contains("PatrolSweepRules.PlanLineText(") && !s.Contains("Patrol [roster]"), W,
                  "the [plan] line is written straight to the log at the end of the roster (not held)");
            string send = Body(s, "private void CallSend(");
            int duty = send.IndexOf("s.DutyTry && LiftNeeds(area, s.Base) && !OpenSlotDutyTry(area, ref s, now, hour)", StringComparison.Ordinal);
            check(duty > 0 && duty < send.IndexOf("PickReplacement(area, ref s, now)", StringComparison.Ordinal), W,
                  "the send tries an open slot with on-duty staff first, before the full search");
            int keep = send.IndexOf("if (now2 == 0 && s.Open && !double.IsNaN(s.OpenCall) && hour < s.OpenCall - 1e-9)", StringComparison.Ordinal);
            check(keep > 0 && keep < send.IndexOf("else if (now2 == 0)", StringComparison.Ordinal) &&
                  send.Substring(keep, send.IndexOf("else if (now2 == 0)", StringComparison.Ordinal) - keep).Contains("s.DueHour = s.OpenCall;") &&
                  send.Substring(keep, send.IndexOf("else if (now2 == 0)", StringComparison.Ordinal) - keep).Contains("s.Citizen = Entity.Null;"), W,
                  "a slot filled before its call whose staff member is no longer free keeps its call (no replacement at once)");
            string first = Body(s, "private bool OpenSlotDutyTry(");
            check(first.Contains("s.DutyTry = false;") && first.Contains("FindStandIn(area, s, now, out StandIn r) && r.Kind == 1") &&
                  first.Contains("s.DueHour = s.OpenCall;"), W, "the first try takes on-duty staff only, else the slot waits for its own call");
            string late = Body(s, "private bool OnDutyInstead(");
            int fill = late.IndexOf("FillOpenSlot(area, openAt[slot], best, s, now, hour);", StringComparison.Ordinal);
            check(late.Contains("o.Open && !o.Done && o.Citizen == Entity.Null && LiftNeeds(area, o.Base)") &&
                  late.Contains("PatrolSweepRules.OpenSlotFor(openLastBoard, openMove, now)") && late.Contains("PatrolSweepRules.LateRosterOf(") &&
                  late.Contains("if (plan == PatrolSweepRules.LateRoster.None)") && fill > 0 && fill < late.IndexOf("s.InsteadOf = fromHome;", StringComparison.Ordinal), W,
                  "the late roster fills a waiting open slot before it would swap, and makes no swap while one waits");
            string fillBody = Body(s, "private void FillOpenSlot(");
            check(fillBody.Contains("ApplyStandIn(area, ref o, new StandIn { Best = onDuty, Kind = 1 });") && fillBody.Contains("o.DutyTry = false;") && fillBody.Contains("area.Sends[at] = o;") &&
                  fillBody.Contains("AreaLog(area, $\"Patrol [late roster] area"), W, "the filled slot is sent next; its [late roster] line is held as the others");
            int text = s.IndexOf("private string NoStandInText(", StringComparison.Ordinal);
            check(text > 0 && s.Substring(text, s.IndexOf(';', text) - text).Contains("PatrolSweepRules.NoStandInText(") &&
                  Body(s, "private void FinishCall(").Contains("Patrol [call] area {Name(area.Sign)}: {area.Jobs} patrol jobs on"), W,
                  "the [replace] text comes from the pure rule; the [call] line keeps the pattern the field scripts read");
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
