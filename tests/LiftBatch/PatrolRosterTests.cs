// r104 (DECISIONS 846 / 865): the walker roster at 13:00.
// - PS104-ROSTER the rule (PatrolSweepRules.WalkerRosterHourOf, RosterHour): 13:00 for a 21:00 and a 16:30 closing, an earlier r57
//                roster kept, never later than the r57 roster
// - PS104-DUE    what moves: a caller's walk call (CallerCallHour) from 13:00 (a car caller too: r83); what stays: the pick (PredictedLate
//                from the r57 roster, the plain forecast), the on-duty sends (DutyDueHour from the r57 roster), an open slot's call
// - PS104-NIGHT  three logged nights replayed with the r57 roster's calls and with the 13:00 calls (r86 rules, walk factor 1.25): r85
//                01-03, r100 A 01-04, r100 B 01-03; the same picks, each with the trip it had on the night; a walker that never reached
//                its target is read four ways; the swept counts are pinned per reading
// - PS104-SRC    the wiring: the roster hour, the pick and the on-duty sends on the r57 roster, the [armed] and [call] text
// Where-tags `patrol/PS104-*`.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;

namespace LiftBatch
{
    public static class PatrolRosterTests
    {
        public static readonly List<string> Report = new List<string>();
        private const string Dir = "mod/SkiResortMod/Systems";
        private const double DayEnd = 15.0, Old = 14.75, New = 13.0;

        public static void Run(Func<bool, string, string, bool> check)
        {
            Report.Clear();
            Roster(check);
            Due(check);
            Nights(check);
            Sources(check);
        }

        private static double H(int h, int m) => h + m / 60.0;

        /// <summary>The roster hour the plan computes: RosterHour over the r57 roster (RosterCallHour).</summary>
        private static double RH(double close, double tripCall, double dayEnd) =>
            PatrolSweepRules.RosterHour(close, PatrolSweepRules.RosterCallHour(close, tripCall, dayEnd));

        // PS104-ROSTER
        private static void Roster(Func<bool, string, string, bool> check)
        {
            const string W = "patrol/PS104-ROSTER";
            double dayEnd = PatrolSweepRules.EarliestDayShiftEndHour(0.6833f);
            check(dayEnd == DayEnd && PatrolSweepRules.WalkerRosterHour == 21.0 - PatrolSweepRules.MaxWalkCallLeadHours, W,
                  "the walker roster 13:00 is the 21:00 closing's walk cap (MaxWalkCallLeadHours 8 h)");
            check(PatrolSweepRules.WalkerRosterHourOf(21.0) == 13.0 && PatrolSweepRules.WalkerRosterHourOf(16.5) == 13.0 &&
                  PatrolSweepRules.WalkerRosterHourOf(23.5) == 23.5 - PatrolSweepRules.MaxWalkCallLeadHours &&
                  PatrolSweepRules.WalkerRosterHourOf(14.0) == 14.0 - PatrolSweepRules.CallLeadHours &&
                  double.IsNaN(PatrolSweepRules.WalkerRosterHourOf(double.NaN)) && double.IsNaN(PatrolSweepRules.WalkerRosterHourOf(0.0)), W,
                  "13:00 for 21:00 and 16:30; guards on closings the mod does not have (23:30, 14:00): never before the walk cap, never after " +
                  "the latest call; NaN for a bad closing");
            check(PatrolSweepRules.RosterHour(21.0, Old) == New && PatrolSweepRules.RosterHour(16.5, 12.0) == 12.0 &&
                  PatrolSweepRules.RosterHour(21.0, double.NaN) == New && PatrolSweepRules.RosterHour(double.NaN, Old) == Old, W,
                  "RosterHour over the r57 roster: the earlier of the two; a bad r57 roster: the walker roster; a bad closing: the r57 roster");
            // the r100 / r85 nights: the trips called at 16:35 / 17:36 / 17:36, the r57 roster 14:45, now 13:00
            check(PatrolSweepRules.RosterCallHour(21.0, H(16, 35), dayEnd) == Old && RH(21.0, H(16, 35), dayEnd) == New &&
                  RH(21.0, 17.6, dayEnd) == New && RH(21.0, 17.6, double.NaN) == New, W,
                  "a 21:00 closing: the roster at 13:00 (r57: 14:45), with or without a known shift end");
            check(RH(16.5, 15.0, dayEnd) == New && RH(16.5, 12.0, dayEnd) == 12.0 &&
                  RH(16.5, 8.5, dayEnd) == 8.5 && RH(23.5, 18.0, dayEnd) == 15.5, W,
                  "a 16:30 closing: 13:00, an earlier trips' call kept (12:00, the walk cap 08:30); 23:30 (a guard): the walk cap");
            check(RH(21.0, double.NaN, dayEnd) == New && RH(double.NaN, 17.6, dayEnd) == 17.6, W,
                  "a bad trips' call: the walker roster; a bad closing: the r57 roster");
            bool never = true;
            for (int c = 0; c < 2; c++)
                for (double trip = 8.0; trip <= 20.0; trip += 0.25)
                {
                    double close = c == 0 ? 16.5 : 21.0;
                    double tripCall = PatrolSweepRules.CallHourFor(close, 1.0, trip);
                    double r57 = PatrolSweepRules.RosterCallHour(close, tripCall, dayEnd), r = PatrolSweepRules.RosterHour(close, r57);
                    never &= r <= r57 + 1e-12 && r <= New + 1e-12 && r >= close - PatrolSweepRules.MaxWalkCallLeadHours - 1e-12 &&
                             r <= close - PatrolSweepRules.CallLeadHours + 1e-12;
                }
            check(never, W, "over the trips' calls of both closings: never later than the r57 roster or 13:00, within the walk cap and the latest call");
            Report.Add($"PS104-ROSTER the roster at {RH(21.0, 17.6, dayEnd):0.00} h for 21:00 (r57 {Old:0.00} h), " +
                       $"{RH(16.5, 15.0, dayEnd):0.00} h for 16:30 (r57 {PatrolSweepRules.RosterCallHour(16.5, 15.0, dayEnd):0.00} h)");
        }

        // PS104-DUE
        private static void Due(Func<bool, string, string, bool> check)
        {
            const string W = "patrol/PS104-DUE";
            double ride = Ride(17.6), f = PatrolSweepRules.WalkFactorDefault;
            // r100 A Lift 86671: LastBoard 22:40, a 1,173 m move; 561815:1 1,471 m from its target, allowance 3.42 h
            double lb = H(22, 40);
            double before = PatrolSweepRules.CallerCallHour(Old, 21.0, ride, lb, 1173f, 1471f, 3.42, f),
                   after = PatrolSweepRules.CallerCallHour(New, 21.0, ride, lb, 1173f, 1471f, 3.42, f);
            check(before == Old && after == New, W, $"a 1,471 m walker for Lift 86671: called at the roster, {before:0.00} -> {after:0.00} h");
            // a car caller is called for the walk (r83): the same call with or without its car
            double nearBefore = PatrolSweepRules.CallerCallHour(Old, 21.0, ride, H(23, 2), 49f, 1504f, 3.42, f),
                   nearAfter = PatrolSweepRules.CallerCallHour(New, 21.0, ride, H(23, 2), 49f, 1504f, 3.42, f);
            check(nearBefore == Old && nearAfter > New && nearAfter < Old, W,
                  $"486165:1 (1,504 m, Lift 54820 23:02): its own walk call {nearAfter:0.00} h once the roster no longer holds it");
            double shortWalk = PatrolSweepRules.CallerCallHour(New, 21.0, ride, lb, 1173f, 400f, 3.42, f);
            check(shortWalk == PatrolSweepRules.CallerCallHour(Old, 21.0, ride, lb, 1173f, 400f, 3.42, f) && shortWalk > Old, W,
                  $"a short walk keeps its own later call ({shortWalk:0.00} h): the roster only stops holding the long walks");
            // on-duty picks: DutyDueHour from the r57 roster (the system passes it, not the walker roster): r100 A 15:45 for a 16:00 shift
            // end, 16:44 for 16:59, 14:45 for an unknown one, as before
            double dutyNeed = PatrolSweepRules.CallHourFor(21.0, ride, PatrolSweepRules.NeedHourOf(lb, 1173f, PatrolSweepRules.TripAllowanceHours));
            check(PatrolSweepRules.DutyDueHour(Old, dutyNeed, 16.0) == 15.75 && PatrolSweepRules.DutyDueHour(Old, dutyNeed, H(16, 59)) == H(16, 59) - 0.25 &&
                  PatrolSweepRules.DutyDueHour(Old, dutyNeed, DayEnd) == DayEnd - 0.25 && PatrolSweepRules.DutyDueHour(Old, dutyNeed, double.NaN) == Old, W,
                  "an on-duty pick leaves as before: just before its shift ends (14:45 / 15:45 / 16:44), the r57 roster when its shift end is unknown");
            // the pick: PredictedLate from the r57 roster with the plain forecast. r100 B Lift 892715 (LastBoard 21:06, 102 m): a 1,345 m
            // walker is predicted late from 14:45, so its slot stays open and is filled at the lift's own call (17:37 on the night), as before.
            // From 13:00 it would be picked: the pick does not read the walker roster
            double plain = PatrolSweepRules.CallerTripHours(false, 1345f, 1.85);
            check(PatrolSweepRules.PredictedLate(Old, H(21, 6), 102f, plain) && !PatrolSweepRules.PredictedLate(New, H(21, 6), 102f, plain), W,
                  $"a 1,345 m walker for Lift 892715 ({plain:0.00} h plain): predicted late from the r57 roster (not picked, as before); it would not be from 13:00");
            Report.Add($"PS104-DUE 561815:1 called {before:0.00} -> {after:0.00} h; 486165:1 {nearBefore:0.00} -> {nearAfter:0.00} h; the pick, the open slots " +
                       "and the on-duty sends unchanged (r57 roster)");
        }

        // ---------------------------------------------------------------- PS104-NIGHT
        private sealed class Lift
        {
            public string Name;
            public int Planned;
            public double LastBoard;
            public float WalkM;
        }

        private enum Kind { Caller, Duty, Fixed }

        private sealed class Pick
        {
            public string Id;
            public int Lift;
            public Kind Kind;
            public float HomeM = float.NaN;    // a caller (or a walker sent later) from home: its home to the target (m)
            public double At = double.NaN;     // Duty: its own shift end; Fixed: its logged send (a replacement or an open slot, not the roster's)
            public double Trip = double.NaN;   // the trip it had to its target (h); NaN: it never got there
            public double Out = double.NaN;    // never there: hours out from its call to its loss (a lower bound of its trip)
            public bool Walker;                // went on foot from home
            public double Logged = double.NaN; // a roster caller's logged call
        }

        private sealed class Night
        {
            public string Name;
            public double Allowance, R47Call, Factor, LoggedFactor;
            public Lift[] Lifts;
            public Pick[] Picks;
            public int LoggedSwept;
        }

        /// <summary>How a walker that never reached its target is read. Lost: lost again (the pessimistic edge). LowerBound: there the moment
        /// it was lost on the night (the optimistic edge: its trip took at least that). Default: the walk factor the call plans with (1.25 x
        /// the forecast, at least the lower bound). Cap: the walk factor's cap (1.6 x).</summary>
        private enum Reading { Lost, LowerBound, Default, Cap }

        private static double Ride(double r47Call) =>
            SkiLiftDayRules.LastRideGraceFrames / (262144.0 / 24.0) + (21.0 - PatrolSweepRules.CallLeadHours - r47Call);

        private static double TripOf(Pick p, Reading r)
        {
            if (!double.IsNaN(p.Trip))
                return p.Trip;
            double forecast = PatrolSweepRules.CarlessTripHours(p.HomeM);
            switch (r)
            {
                case Reading.LowerBound: return p.Out;
                case Reading.Default: return Math.Max(p.Out, PatrolSweepRules.WalkFactorDefault * forecast);
                case Reading.Cap: return Math.Max(p.Out, PatrolSweepRules.WalkFactorCap * forecast);
                default: return double.PositiveInfinity;
            }
        }

        private static double SendOf(Night n, Pick p, double roster)
        {
            Lift l = n.Lifts[p.Lift];
            double ride = Ride(n.R47Call);
            switch (p.Kind)
            {
                case Kind.Caller:
                    // its own walk call from the roster, plus the send's logged lag behind its rule call (passes, a car ask first: 0-5 min)
                    double rule = PatrolSweepRules.CallerCallHour(Old, 21.0, ride, l.LastBoard, l.WalkM, p.HomeM, n.Allowance, n.LoggedFactor);
                    double lag = Math.Max(0.0, Math.Min(0.1, p.Logged - rule));
                    return PatrolSweepRules.CallerCallHour(roster, 21.0, ride, l.LastBoard, l.WalkM, p.HomeM, n.Allowance, n.Factor) + lag;
                case Kind.Duty:
                    // the system passes the r57 roster to DutyDueHour whatever the walker roster
                    double need = PatrolSweepRules.CallHourFor(21.0, ride, PatrolSweepRules.NeedHourOf(l.LastBoard, l.WalkM, PatrolSweepRules.TripAllowanceHours));
                    return PatrolSweepRules.DutyDueHour(Old, need, p.At);
                default:
                    return p.At;
            }
        }

        /// <summary>One night with the callers' calls from <paramref name="roster"/> (14:45: the r57 roster; 13:00: the walker roster). The
        /// picks are the night's own (r104 keeps the pick on the r57 roster). Each pick sent at its due (a roster caller at CallerCallHour
        /// plus its logged lag, an on-duty pick at DutyDueHour from the r57 roster, a replacement or an open-slot fill at its logged send), at its target after the trip it had (a walker that never got
        /// there: <paramref name="r"/>), in line after the move. In arrival order a pick takes its lift while the lift still needs one and it
        /// stands in line before the last boarding. Swept: the lifts' slots taken (one trail each, as the nights swept them). Walkers in line:
        /// those from home in line before their last boarding (taken or spare).</summary>
        private static int Replay(Night n, double roster, Reading r, out int walkersIn, out int walkers, out int ready, out string trace)
        {
            var taken = new int[n.Lifts.Length];
            var arrive = new List<(double at, Pick p)>();
            var sb = new StringBuilder();
            walkersIn = walkers = ready = 0;
            foreach (Pick p in n.Picks)
            {
                Lift l = n.Lifts[p.Lift];
                double send = SendOf(n, p, roster), trip = TripOf(p, r), inLine = send + trip + PatrolSweepRules.MoveHours(l.WalkM);
                if (p.Walker)
                {
                    walkers++;
                    if (inLine < l.LastBoard)
                        walkersIn++;
                }
                sb.Append($"{p.Id} {send:0.00}+{(double.IsInfinity(trip) ? "lost" : trip.ToString("0.00"))}; ");
                if (!double.IsInfinity(trip))
                    arrive.Add((send + trip, p));
            }
            arrive.Sort((a, b) => a.at.CompareTo(b.at));
            int swept = 0;
            foreach ((double at, Pick p) in arrive)
            {
                Lift l = n.Lifts[p.Lift];
                double inLine = at + PatrolSweepRules.MoveHours(l.WalkM);
                if (taken[p.Lift] >= l.Planned || !(inLine < l.LastBoard))
                    continue;
                taken[p.Lift]++;
                swept++;
                if (inLine <= l.LastBoard - PatrolSweepRules.ReadySlackHours + 1e-9)
                    ready++;
            }
            trace = sb.ToString();
            return swept;
        }

        private static Night R85()
        {
            return new Night
            {
                Name = "r85 01-03", Allowance = 1.50, R47Call = 17.6, Factor = PatrolSweepRules.WalkFactorDefault, LoggedFactor = 1.0, LoggedSwept = 4,
                Lifts = new[]
                {
                    new Lift { Name = "881246", Planned = 4, LastBoard = H(21, 6), WalkM = 102f },   // 2 of its 4 slots open all night (0 on duty)
                    new Lift { Name = "844183", Planned = 1, LastBoard = H(23, 2), WalkM = 49f },
                    new Lift { Name = "808505", Planned = 1, LastBoard = H(22, 16), WalkM = 152f },
                },
                Picks = new[]
                {
                    new Pick { Id = "834527", Lift = 0, Kind = Kind.Caller, HomeM = 1345f, Out = 6.31, Walker = true, Logged = H(14, 48) },
                    new Pick { Id = "711650", Lift = 0, Kind = Kind.Caller, HomeM = 1344f, Out = 6.29, Walker = true, Logged = H(14, 49) },
                    new Pick { Id = "711659", Lift = 0, Kind = Kind.Caller, HomeM = 835f, Trip = 1.70, Logged = H(16, 27) },   // drove
                    new Pick { Id = "213248s", Lift = 0, Kind = Kind.Caller, HomeM = 760f, Trip = 4.04, Walker = true, Logged = H(16, 47) },
                    new Pick { Id = "689435", Lift = 1, Kind = Kind.Caller, HomeM = 1352f, Trip = 3.24, Walker = true, Logged = H(16, 2) },
                    new Pick { Id = "711370", Lift = 2, Kind = Kind.Caller, HomeM = 1434f, Trip = 3.87, Walker = true, Logged = H(14, 49) },
                    // left out: 835376s, a standby stood down on its way (its lift covered)
                },
            };
        }

        private static Night R100A()
        {
            return new Night
            {
                Name = "r100 A 01-04", Allowance = 3.42, R47Call = 17.6, Factor = PatrolSweepRules.WalkFactorDefault, LoggedFactor = PatrolSweepRules.WalkFactorDefault, LoggedSwept = 5,
                Lifts = new[]
                {
                    new Lift { Name = "523860", Planned = 2, LastBoard = H(22, 16), WalkM = 152f },
                    new Lift { Name = "86671", Planned = 3, LastBoard = H(22, 40), WalkM = 1173f },
                    new Lift { Name = "54820", Planned = 1, LastBoard = H(23, 2), WalkM = 49f },
                },
                Picks = new[]
                {
                    new Pick { Id = "97831", Lift = 0, Kind = Kind.Duty, At = 16.0, Trip = 0.14 },
                    new Pick { Id = "98074", Lift = 0, Kind = Kind.Duty, At = H(16, 59), Trip = 0.06 },
                    new Pick { Id = "437168", Lift = 1, Kind = Kind.Duty, At = 16.0, Trip = 0.54 },
                    new Pick { Id = "561815", Lift = 1, Kind = Kind.Caller, HomeM = 1471f, Out = 7.87, Walker = true, Logged = H(14, 48) },   // car not kept
                    new Pick { Id = "561202s", Lift = 1, Kind = Kind.Caller, HomeM = 1450f, Out = 7.86, Walker = true, Logged = H(14, 49) },  // its path had no car
                    new Pick { Id = "429135r", Lift = 1, Kind = Kind.Fixed, At = H(15, 48), HomeM = 1435f, Out = 6.87, Walker = true },     // for 560788 (no longer free)
                    new Pick { Id = "561049r", Lift = 1, Kind = Kind.Fixed, At = H(18, 52), Trip = 0.58 },                                   // on duty, for 561815
                    new Pick { Id = "486165", Lift = 2, Kind = Kind.Caller, HomeM = 1504f, Trip = 5.52, Walker = true, Logged = H(14, 49) },
                    new Pick { Id = "60343s", Lift = 2, Kind = Kind.Caller, HomeM = 1580f, Out = 8.19, Walker = true, Logged = H(14, 50) },
                },
            };
        }

        private static Night R100B()
        {
            return new Night
            {
                Name = "r100 B 01-03", Allowance = 1.85, R47Call = 17.6, Factor = PatrolSweepRules.WalkFactorDefault, LoggedFactor = PatrolSweepRules.WalkFactorDefault, LoggedSwept = 6,
                Lifts = new[]
                {
                    new Lift { Name = "892715", Planned = 4, LastBoard = H(21, 6), WalkM = 102f },
                    new Lift { Name = "866971", Planned = 1, LastBoard = H(23, 2), WalkM = 49f },
                    new Lift { Name = "831491", Planned = 1, LastBoard = H(22, 16), WalkM = 152f },
                },
                Picks = new[]
                {
                    new Pick { Id = "759899r", Lift = 0, Kind = Kind.Fixed, At = H(15, 59), Trip = 0.01 },                                   // on duty, for 108942
                    new Pick { Id = "857315s", Lift = 0, Kind = Kind.Caller, HomeM = 1345f, Out = 6.31, Walker = true, Logged = H(14, 48) }, // car not kept
                    new Pick { Id = "858173o", Lift = 0, Kind = Kind.Fixed, At = H(17, 37), Trip = 0.01 },                                   // open slot, on duty
                    new Pick { Id = "757498o", Lift = 0, Kind = Kind.Fixed, At = H(17, 37), HomeM = 796f, Trip = 2.10, Walker = true },      // open slot
                    new Pick { Id = "764124o", Lift = 0, Kind = Kind.Fixed, At = H(17, 38), Trip = 2.02 },                                   // open slot, drove
                    new Pick { Id = "762530r", Lift = 0, Kind = Kind.Fixed, At = H(17, 39), HomeM = 1434f, Out = 3.46, Walker = true },     // for 757498
                    new Pick { Id = "762819s", Lift = 1, Kind = Kind.Caller, HomeM = 1465f, Trip = 5.51, Walker = true, Logged = H(14, 49) },
                    new Pick { Id = "857654", Lift = 2, Kind = Kind.Caller, HomeM = 1354f, Trip = 6.82, Walker = true, Logged = H(14, 50) },
                    // left out: 751714 and 757849r, stood down on their way (their lifts covered); 108942, no longer free at its send
                },
            };
        }

        private static void Nights(Func<bool, string, string, bool> check)
        {
            const string W = "patrol/PS104-NIGHT";
            var rows = new StringBuilder();
            foreach (Night n in new[] { R85(), R100A(), R100B() })
            {
                // the logged calls: r85 ran the r83 rules (walk factor 1), r100 the r86 rules (1.25), both at the 14:45 roster
                double loggedFactor = n.Name.StartsWith("r85", StringComparison.Ordinal) ? 1.0 : PatrolSweepRules.WalkFactorDefault;
                bool calls = true;
                var off = new StringBuilder();
                foreach (Pick p in n.Picks)
                {
                    if (p.Kind != Kind.Caller)
                        continue;
                    Lift l = n.Lifts[p.Lift];
                    double call = PatrolSweepRules.CallerCallHour(Old, 21.0, Ride(n.R47Call), l.LastBoard, l.WalkM, p.HomeM, n.Allowance, loggedFactor);
                    bool near = Math.Abs(call - p.Logged) <= 6.0 / 60.0;   // a pass every 64 frames; one send per pass, a car ask first
                    calls &= near;
                    if (!near)
                        off.Append($" {p.Id} {call:0.00} vs {p.Logged:0.00}");
                }
                check(calls, W, $"{n.Name}: every roster caller's call within 6 minutes of the log at the 14:45 roster{off}");
                if (n.Name.StartsWith("r100 A", StringComparison.Ordinal))
                {
                    double ride = Ride(n.R47Call);
                    double need = PatrolSweepRules.CallHourFor(21.0, ride, PatrolSweepRules.NeedHourOf(n.Lifts[1].LastBoard, n.Lifts[1].WalkM, PatrolSweepRules.TripAllowanceHours));
                    check(Math.Abs(PatrolSweepRules.DutyDueHour(Old, need, 16.0) - H(15, 45)) < 1e-9 &&
                          Math.Abs(PatrolSweepRules.DutyDueHour(Old, need, H(16, 59)) - H(16, 44)) < 1e-9, W,
                          "r100 A: the on-duty sends 15:45 and 16:44 as logged");
                }
                int logged = Replay(n, Old, Reading.Lost, out int wIn0, out int w0, out int ready0, out string trace0);
                check(logged == n.LoggedSwept, W, $"{n.Name}: the 14:45 roster, a walker lost on the night lost again, reproduces the night: " +
                                                  $"{logged} of 6 swept (logged {n.LoggedSwept}), {wIn0} of {w0} walkers in line: {trace0}");
                foreach (Reading r in new[] { Reading.Lost, Reading.LowerBound, Reading.Default, Reading.Cap })
                {
                    int b = Replay(n, Old, r, out int wb, out int w, out int rb, out _);
                    int a = Replay(n, New, r, out int wa, out _, out int ra, out string ta);
                    string got = $"{b}>{a} w{wb}>{wa} r{rb}>{ra}";
                    string want = Pinned(n.Name, r);
                    check(got == want, W, $"{n.Name}, {r}: swept {b} -> {a} of 6, walkers in line {wb} -> {wa} of {w}, by the ready time {rb} -> {ra} " +
                                          $"(pinned {want})");
                    rows.Append($"{n.Name} {r}: swept {b} -> {a} of 6, walkers in line {wb} -> {wa} of {w}, by the ready time {rb} -> {ra}; ");
                    if (r == Reading.LowerBound)
                        Report.Add($"PS104-NIGHT {n.Name} 13:00 calls ({r}): {ta}");
                }
                // the slowest walk each lost roster walker could have had and still stood in line: from its logged call and from 13:00
                var even = new StringBuilder();
                foreach (Pick p in n.Picks)
                {
                    if (p.Kind != Kind.Caller || !double.IsNaN(p.Trip))
                        continue;
                    Lift l = n.Lifts[p.Lift];
                    double forecast = PatrolSweepRules.CarlessTripHours(p.HomeM), room = l.LastBoard - PatrolSweepRules.MoveHours(l.WalkM);
                    double at13 = SendOf(n, p, New);
                    even.Append($" {p.Id} {(room - p.Logged) / forecast:0.00} -> {(room - at13) / forecast:0.00} x (at least {p.Out / forecast:0.00} on the night);");
                }
                if (even.Length > 0)
                    Report.Add($"PS104-NIGHT {n.Name} break-even walk ratio (x the forecast) from the logged call -> from 13:00:{even}");
            }
            Report.Add("PS104-NIGHT " + rows);
        }

        /// <summary>The replay's numbers per night and reading: "swept before>after w(walkers in line) before>after r(by the ready time)
        /// before>after". A change of the rules or the replay that moves one fails here.</summary>
        private static string Pinned(string night, Reading r)
        {
            switch (night + "|" + r)
            {
                case "r85 01-03|Lost": return "4>4 w3>3 r3>3";
                case "r85 01-03|LowerBound": return "4>6 w3>5 r3>5";
                case "r85 01-03|Default": return "4>6 w3>5 r3>3";
                case "r85 01-03|Cap": return "4>4 w3>3 r3>3";
                case "r100 A 01-04|Lost": return "5>5 w1>1 r5>5";
                case "r100 A 01-04|LowerBound": return "5>6 w1>4 r5>5";
                case "r100 A 01-04|Default": return "5>6 w1>4 r5>5";
                case "r100 A 01-04|Cap": return "5>5 w1>1 r5>5";
                case "r100 B 01-03|Lost": return "6>6 w3>3 r5>6";
                case "r100 B 01-03|LowerBound": return "6>6 w3>4 r5>6";
                case "r100 B 01-03|Default": return "6>6 w3>4 r5>6";
                case "r100 B 01-03|Cap": return "6>6 w3>3 r5>6";
                default: return "?";
            }
        }

        // PS104-SRC
        private static void Sources(Func<bool, string, string, bool> check)
        {
            const string W = "patrol/PS104-SRC";
            string s = File.ReadAllText(Path.Combine(Dir, "SkiPatrolSweepSystem.cs"));
            string plan = Body(s, "private double PlanCallHour(");
            check(plan.Contains("area.ShiftRosterHour = PatrolSweepRules.RosterCallHour(close, area.TripCallHour, area.DayShiftEndHour);") &&
                  plan.Contains("area.CallHour = PatrolSweepRules.RosterHour(close, area.ShiftRosterHour);") &&
                  Regex.Matches(s, @"PatrolSweepRules\.RosterCallHour\(").Count == 1 && !Regex.IsMatch(s, @"area\.CallHour = PatrolSweepRules\.RosterCallHour\("), W,
                  "the plan computes the r57 roster once and runs the roster at RosterHour over it");
            string staff = Body(s, "private void CallStaff(");
            check(staff.Contains("double pickRoster = double.IsNaN(area.ShiftRosterHour) ? area.CallHour : area.ShiftRosterHour;") &&
                  staff.Contains("double earliest = Math.Max(hour, pickRoster);") && staff.Contains("double due = Math.Max(pickRoster, ") &&
                  staff.Contains("PatrolSweepRules.DutyDueHour(pickRoster, dutyNeed, shiftEnd)") &&
                  staff.Contains("PatrolSweepRules.CallerRank(PatrolSweepRules.CallerTripHours(car, toCarrier, area.TripHours), toCarrier)"), W,
                  "the pick (PredictedLate, plain forecast), the open slots' call and the on-duty sends read the r57 roster, as before");
            check(Regex.Matches(staff, @"area\.CallHour").Count == 2 &&
                  staff.Contains("PatrolSweepRules.CallerCallHour(area.CallHour, area.CloseHour, area.LongestRideHours, lastBoardHour, walkM,"), W,
                  "only the callers' walk call reads the roster hour (the walker roster); the other read is pickRoster's NaN fallback");
            check(!s.Contains("LogAfterPass") && !s.Contains("Patrol [roster]") &&
                  Body(s, "protected override void OnGameLoadingComplete(").Contains("walker roster \" +"), W,
                  "no [roster] line of its own: the [armed] text names the walker roster");
            string finish = Body(s, "private void FinishCall(");
            check(finish.Contains("area.CallHour < area.ShiftRosterHour - 1e-6") && finish.Contains("the walker roster: callers from home are called for their walk from then (the pick and the on-duty sends keep the shift roster"), W,
                  "the [call] line names the walker roster and the shift roster when the walker roster set it");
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
