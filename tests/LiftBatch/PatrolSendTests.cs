// r83, the r82 check's night 2 and route steps.
// - PS83-DUE   a caller from home is called for its walk, whatever its car promises (PatrolSweepRules.CallerCallHour): 879635:1
//              (1,313 m) at the roster 14:45, 710501:1 (1,240 m) at 15:04, a short walk keeps the r47 call
// - PS83-CAR   the car at the send (PatrolSweepRules.SendCarOf): drive only with a kept, parked car; else on foot, or a stand-in when
//              the walk is late
// - PS83-DRIVER a driver late against its plan (PatrolSweepRules.DriverLate, DriveNowOf): 724763:1, out 5.04 h of 2.10 h, is caught at
//              DriverLateShare x 2.10 h
// - PS83-NIGHT2 the night replayed (the roster's picks, their homes and cars, what each did on night 2): the r82 rules give 3 of 6 as
//              observed, the r83 rules at least 5 of 6 with the pessimistic reading (a car never kept unless seen kept, a pick not free at
//              17:36 not free at any later call, a driver lost, no replacement)
// - BW83-1..3  a route step stops before its budget (BootWalkRules.UnitFits, LegMemo.LongestLegTicks) with a fake clock; plans stay
//              exact; the host measurement
// - PS83-SRC, BW83-SRC the wiring
// Where-tags `patrol/PS83-*`, `bootwalk/BW83-*`.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;
using SendCar = SkiResortMod.Systems.PatrolSweepRules.SendCar;
using DriveNow = SkiResortMod.Systems.PatrolSweepRules.DriveNow;

namespace LiftBatch
{
    public static class PatrolSendTests
    {
        public static readonly List<string> Report = new List<string>();
        private const string Dir = "mod/SkiResortMod/Systems";

        // night 2 (r82 check, 01-03): the roster at 14:45, the close 21:00, the measured allowance 2.10 h, the r47 call 17:36
        private const double Roster = 14.75, Close = 21.0, Allowance = 2.10, R47Call = 17.6;
        private static readonly double Ride = SkiLiftDayRules.LastRideGraceFrames / (262144.0 / 24.0) + (Close - PatrolSweepRules.CallLeadHours - R47Call);

        private static double H(int h, int m) => h + m / 60.0;

        public static void Run(Func<bool, string, string, bool> check)
        {
            Report.Clear();
            Due(check);
            Car(check);
            Driver(check);
            Night2(check);
            Steps(check);
            Sources(check);
        }

        // PS83-DUE
        private static void Due(Func<bool, string, string, bool> check)
        {
            double lb = H(22, 40);
            const float walk = 1173f;
            check(Math.Abs(PatrolSweepRules.CallHourOf(Close, Ride) - R47Call) < 1e-6, "patrol/PS83-DUE",
                  $"the replay's ride gives night 2's r47 call 17:36 ({PatrolSweepRules.CallHourOf(Close, Ride):0.000})");
            double c879635 = PatrolSweepRules.CallerCallHour(Roster, Close, Ride, lb, walk, 1313f, Allowance);
            double c710501 = PatrolSweepRules.CallerCallHour(Roster, Close, Ride, lb, walk, 1240f, Allowance);
            double c709667 = PatrolSweepRules.CallerCallHour(Roster, Close, Ride, lb, walk, 306f, Allowance);
            double old710501 = Math.Max(Roster, PatrolSweepRules.CallHourFor(Close, Ride,
                PatrolSweepRules.NeedHourOf(lb, walk, PatrolSweepRules.CallerTripHours(true, 1240f, Allowance))));
            check(Math.Abs(c879635 - Roster) < 1e-9, "patrol/PS83-DUE", $"879635:1 (1,313 m, a car near home) is called at the roster 14:45, its walk {PatrolSweepRules.CallerCallTripHours(1313f, Allowance):0.00} h ({c879635:0.000})");
            check(c710501 > Roster && c710501 < H(15, 10) && Math.Abs(old710501 - R47Call) < 1e-9, "patrol/PS83-DUE",
                  $"710501:1 (1,240 m, a car at the roster) at {c710501:0.000} (15:04), the r82 rule at {old710501:0.000} (17:36)");
            check(Math.Abs(c709667 - R47Call) < 1e-9, "patrol/PS83-DUE", "709667:1 (306 m, on foot 1.15 h): a short walk keeps the r47 call 17:36");
            check(PatrolSweepRules.CallerCallHour(Roster, Close, Ride, lb, walk, float.NaN, Allowance) == R47Call &&
                  PatrolSweepRules.CallerCallHour(16.0, Close, Ride, lb, walk, 1313f, Allowance) == 16.0, "patrol/PS83-DUE",
                  "a home of unknown distance is called at the allowance (the r47 call here); never before the roster");
            check(PatrolSweepRules.CallerCallTripHours(1240f, Allowance) == PatrolSweepRules.CallerTripHours(false, 1240f, Allowance) &&
                  PatrolSweepRules.CallerTripHours(true, 1240f, Allowance) == Allowance, "patrol/PS83-DUE",
                  "the call takes the walk; the pick and its rank keep the plausible trip (the allowance with a car)");
        }

        // PS83-CAR (plannedWithCar, keepsCar, carParked, footInTime, isReplacement)
        private static void Car(Func<bool, string, string, bool> check)
        {
            check(PatrolSweepRules.SendCarOf(true, true, true, false, false) == SendCar.Drive, "patrol/PS83-CAR", "a kept, parked car: it drives (724763:1)");
            check(PatrolSweepRules.SendCarOf(true, false, false, true, false) == SendCar.OnFoot &&
                  PatrolSweepRules.SendCarOf(true, false, true, true, false) == SendCar.OnFoot &&
                  PatrolSweepRules.SendCarOf(true, true, false, true, false) == SendCar.OnFoot, "patrol/PS83-CAR",
                  "no car (710501:1), a car not kept (879635:1), a kept car that is not parked: on foot when the walk is in time");
            check(PatrolSweepRules.SendCarOf(true, false, false, false, false) == SendCar.StandIn &&
                  PatrolSweepRules.SendCarOf(true, false, false, false, true) == SendCar.OnFoot, "patrol/PS83-CAR",
                  "the walk late: a stand-in goes instead; a replacement itself goes on foot (one replacement per slot)");
            check(PatrolSweepRules.SendCarOf(false, false, false, false, false) == SendCar.Drive, "patrol/PS83-CAR",
                  "a caller planned on foot: nothing to decide at the send");
        }

        // PS83-DRIVER
        private static void Driver(Func<bool, string, string, bool> check)
        {
            uint sent = 4000000000u;   // wraps within the check
            uint at = sent + PatrolSweepRules.Frames(PatrolSweepRules.DriverLateShare * Allowance);
            check(!PatrolSweepRules.DriverLate(true, sent, Allowance, at - 1) && PatrolSweepRules.DriverLate(true, sent, Allowance, at) &&
                  PatrolSweepRules.DriverLate(true, sent, Allowance, sent + PatrolSweepRules.Frames(5.04)), "patrol/PS83-DRIVER",
                  $"724763:1, out 5.04 h of 2.10 h: caught at {PatrolSweepRules.DriverLateShare * Allowance:0.00} h after its call (wrap-safe)");
            check(!PatrolSweepRules.DriverLate(false, sent, Allowance, sent + PatrolSweepRules.Frames(5.04)) &&
                  !PatrolSweepRules.DriverLate(true, sent, double.NaN, sent + PatrolSweepRules.Frames(5.04)) &&
                  !PatrolSweepRules.DriverLate(true, sent, 0.0, sent + PatrolSweepRules.Frames(5.04)), "patrol/PS83-DRIVER",
                  "never seen in a car (the walk checks read it), or a bad allowance: no driver check");
            check(PatrolSweepRules.DriverLateShare > PatrolSweepRules.BehindCheckShare, "patrol/PS83-DRIVER",
                  "the driver check comes after the halfway distance check (a driver near its target passes that one)");
            check(PatrolSweepRules.DriveNowOf(false, false, false) == DriveNow.NotSeen && PatrolSweepRules.DriveNowOf(false, true, false) == DriveNow.InCar &&
                  PatrolSweepRules.DriveNowOf(true, true, true) == DriveNow.InCarBlocked && PatrolSweepRules.DriveNowOf(true, false, false) == DriveNow.WalkFromCar,
                  "patrol/PS83-DRIVER", "the drive state for the lines: not seen, in the car, held by a blocker, the walk from its parking");
        }

        private sealed class Lift
        {
            public string Name;
            public int Target, Planned, Covered;
            public double LastBoard;
            public float WalkM;
        }

        private sealed class Caller
        {
            public string Id;
            public int Lift;
            public float HomeM;
            public bool Car, KeptParked, Free1736, Duty;
            public double DutyArrive, TripFoot, TripDrive;   // observed on night 2 (or night 1, named), +inf: never arrived
        }

        /// <summary>One night under the r82 rules (<paramref name="r83"/> false) or the r83 rules; the arrivals in order, each taking its
        /// own lift or another that shares its target (ChooseLift) while it still stands in line by that lift's last boarding.</summary>
        private static int Replay(bool r83, Lift[] lifts, Caller[] callers, out int arrivals, out string trace)
        {
            foreach (Lift l in lifts)
                l.Covered = 0;
            var arrive = new List<(double at, Caller c)>();
            var sb = new System.Text.StringBuilder();
            foreach (Caller c in callers)
            {
                Lift l = lifts[c.Lift];
                if (c.Duty)
                {
                    arrive.Add((c.DutyArrive, c));
                    continue;
                }
                double call = r83
                    ? PatrolSweepRules.CallerCallHour(Roster, Close, Ride, l.LastBoard, l.WalkM, c.HomeM, Allowance)
                    : Math.Max(Roster, PatrolSweepRules.CallHourFor(Close, Ride,
                        PatrolSweepRules.NeedHourOf(l.LastBoard, l.WalkM, PatrolSweepRules.CallerTripHours(c.Car, c.HomeM, Allowance))));
                // free at its call: picked free at the roster; at 17:36 as seen on night 2; between, only when free at both (pessimistic)
                bool free = call <= Roster + 1.0 / 60.0 || c.Free1736;
                if (!free)
                {
                    sb.Append($"{c.Id} called {call:0.00} not free; ");
                    continue;
                }
                double trip;
                if (!c.Car)
                    trip = c.TripFoot;
                else if (!r83)
                    trip = c.KeptParked ? c.TripDrive : c.TripFoot;   // r82: sent as planned; vanilla walks without a kept car
                else
                {
                    double foot = PatrolSweepRules.CallerCallTripHours(c.HomeM, Allowance);
                    bool footOk = call + foot + PatrolSweepRules.MoveHours(l.WalkM) < l.LastBoard;
                    SendCar plan = PatrolSweepRules.SendCarOf(true, c.KeptParked, c.KeptParked, footOk, false);
                    trip = plan == SendCar.Drive ? c.TripDrive : c.TripFoot;   // StandIn: none counted (pessimistic), it goes on foot anyway
                }
                sb.Append($"{c.Id} called {call:0.00} trip {trip:0.00}; ");
                if (!double.IsInfinity(trip))
                    arrive.Add((call + trip, c));
            }
            arrive.Sort((a, b) => a.at.CompareTo(b.at));
            arrivals = arrive.Count;
            int covered = 0;
            foreach ((double at, Caller c) in arrive)
            {
                Lift own = lifts[c.Lift];
                Lift take = null;
                if (own.Covered < own.Planned && at + PatrolSweepRules.MoveHours(own.WalkM) < own.LastBoard)
                    take = own;
                else
                    foreach (Lift o in lifts)
                        if (o.Target == own.Target && o.Covered < o.Planned && at + PatrolSweepRules.MoveHours(o.WalkM) < o.LastBoard)
                        {
                            take = o;
                            break;
                        }
                sb.Append($"{c.Id} at {at:0.00} -> {(take == null ? "spare" : take.Name)}; ");
                if (take != null)
                {
                    take.Covered++;
                    covered++;
                }
            }
            trace = sb.ToString();
            return covered;
        }

        private static Lift[] Lifts() => new[]
        {
            new Lift { Name = "780061", Target = 697227, Planned = 4, LastBoard = H(22, 40), WalkM = 1173f },
            new Lift { Name = "718183", Target = 697227, Planned = 1, LastBoard = H(23, 2), WalkM = 49f },
            new Lift { Name = "703062", Target = 861803, Planned = 1, LastBoard = H(22, 16), WalkM = 152f },   // the open slot: nobody
        };

        private static Caller[] Callers(double drive724763)
        {
            double inf = double.PositiveInfinity;
            return new[]
            {
                new Caller { Id = "724581", Lift = 0, Duty = true, DutyArrive = H(16, 20) },
                new Caller { Id = "709667", Lift = 0, HomeM = 306f, Free1736 = true, TripFoot = 1.15 },
                new Caller { Id = "710501", Lift = 0, HomeM = 1240f, Car = true, Free1736 = true, TripFoot = PatrolSweepRules.CallerCallTripHours(1240f, Allowance), TripDrive = inf },
                new Caller { Id = "722432", Lift = 0, HomeM = 1471f, Car = true, Free1736 = false, TripFoot = 6.1, TripDrive = inf },   // night 1: walk and transit 6.1 h
                new Caller { Id = "879635s", Lift = 0, HomeM = 1313f, Car = true, Free1736 = true, TripFoot = 3.09, TripDrive = inf },
                new Caller { Id = "724763s", Lift = 0, HomeM = 816f, Car = true, KeptParked = true, Free1736 = true, TripFoot = inf, TripDrive = drive724763 },
                new Caller { Id = "879362s", Lift = 0, HomeM = float.NaN, Car = true, Free1736 = false, TripFoot = inf, TripDrive = inf },
                new Caller { Id = "723289", Lift = 1, HomeM = 821f, Free1736 = false, TripFoot = 3.5 },
                new Caller { Id = "724304s", Lift = 1, HomeM = 1465f, Free1736 = true, TripFoot = inf },   // sent 15:31, never arrived
            };
        }

        // PS83-NIGHT2
        private static void Night2(Func<bool, string, string, bool> check)
        {
            Lift[] lifts = Lifts();
            int old = Replay(false, lifts, Callers(double.PositiveInfinity), out int oldArr, out string oldTrace);
            check(old == 3, "patrol/PS83-NIGHT2", $"the r82 rules reproduce night 2: {old} of 6 swept ({oldArr} arrivals): {oldTrace}");
            int now = Replay(true, lifts, Callers(double.PositiveInfinity), out int newArr, out string newTrace);
            check(now >= 5, "patrol/PS83-NIGHT2", $"the r83 rules, pessimistic: {now} of 6 swept ({newArr} arrivals): {newTrace}");
            int night1 = Replay(true, lifts, Callers(3.87), out int n1Arr, out _);
            Report.Add($"PS83-NIGHT2 r82 rules {old} of 6 ({oldArr} arrivals); r83 rules {now} of 6 ({newArr} arrivals, 724763:1 lost in its car); " +
                       $"with 724763:1 driving as on night 1 (3.87 h) {night1} of 6 ({n1Arr} arrivals, one spare); 703062's open slot unfilled in all");
        }

        // BW83: a fake clock, each terrain test costs ticks (the geometry costs none)
        private static void Steps(Func<bool, string, string, bool> check)
        {
            check(BootWalkRules.UnitFits(100, 0, 0) && BootWalkRules.UnitFits(100, 50, 151) && !BootWalkRules.UnitFits(100, 50, 150) &&
                  !BootWalkRules.UnitFits(150, 0, 150) && BootWalkRules.UnitFits(100, -5, 101), "bootwalk/BW83-1",
                  "a unit starts only when its last measured cost ends before the step's end; no end: always");
            var rnd = new Unity.Mathematics.Random(83u);
            var memo = new LegMemo();
            float2[] a = new float2[8], b = new float2[8];
            int towns = 0, bad = 0, late = 0, lateVar = 0, steps = 0, stalled = 0, legsVar = 0;
            string first = null;
            foreach (bool vary in new[] { false, true })
                for (int i = 0; i < 1500; i++)
                {
                    RouteMemoTests.Town t = RouteMemoTests.RandomTown(ref rnd);
                    towns++;
                    WalkRoute k0 = RouteMemoTests.Plan(t, null, a, out int n0, out float l0);
                    long clock = 0;
                    var lr = new Unity.Mathematics.Random((uint)(i + 1));
                    Func<float2, float2, bool> blocked = (p, q) =>
                    {
                        clock += vary ? lr.NextInt(20, 200) : 100;
                        return t.Blocked(p, q);
                    };
                    memo.Clear();
                    memo.Clock = () => clock;
                    WalkRoute k1 = WalkRoute.NoDoor;
                    int n1 = 0;
                    float l1 = 0f;
                    for (int guard = 0; guard < 100000; guard++)
                    {
                        int before = memo.Computed;
                        memo.BeginStep(-1, clock + 350);
                        k1 = BootWalkRules.PlanRoute(t.Start, t.End, t.Boxes, t.NB, t.Circles, t.NC, t.Roads, t.NR, t.Crossings, t.NX, blocked, b,
                                                     out n1, out l1, memo);
                        steps++;
                        if (memo.Computed == before && memo.OutOfBudget)
                            stalled++;
                        if (!memo.OutOfBudget)
                            break;
                    }
                    if (vary)
                    {
                        lateVar += memo.LateLegs;
                        legsVar += memo.Computed;
                    }
                    else
                        late += memo.LateLegs;
                    if (!RouteMemoTests.Same(k0, n0, l0, a, k1, n1, l1, b))
                    {
                        bad++;
                        first = first ?? $"town {i}: {k0} {n0} {l0:F2} vs stepped {k1} {n1} {l1:F2}";
                    }
                }
            memo.Clock = null;
            check(late == 0 && stalled == 0, "bootwalk/BW83-2",
                  $"legs of 100 ticks, steps of 350: no leg ends after its step's end ({late} late), every step tests a leg ({stalled} without), {steps} steps");
            check(bad == 0, "bootwalk/BW83-2", $"stepped plans with the fake clock equal the plain plan in {towns - bad} of {towns} towns{(first != null ? "; first: " + first : "")}");
            Report.Add($"BW83-2 {towns} towns with a fake clock: constant legs {late} late; legs of 20-200 ticks {lateVar} late of {legsVar} " +
                       "(a leg longer than any before in its build)");

            // BW83-3 the host measurement with the real clock: the Corwen-like pairs built frame by frame as StepRoute does (a frame's
            // first plan step always runs; a later one only when the last replay and the longest leg fit), how far a frame runs past it
            foreach (double budgetMs in new[] { 0.25, 1.5 })
                foreach (bool isBlocked in new[] { true, false })
                {
                    RouteMemoTests.Town t = RouteMemoTests.CorwenBlocked(isBlocked);
                    long budget = (long)(budgetMs * Stopwatch.Frequency / 1000.0);
                    memo.Clear();
                    long worst = 0, worstStep = 0;
                    int frames = 0, steps3 = 0, over = 0;
                    bool done = false;
                    for (int guard = 0; guard < 100000 && !done; guard++)
                    {
                        frames++;
                        long f0 = Stopwatch.GetTimestamp(), end = f0 + budget;
                        for (bool firstOfFrame = true; ; firstOfFrame = false)
                        {
                            long s0 = Stopwatch.GetTimestamp();
                            if (!firstOfFrame && !BootWalkRules.UnitFits(s0, memo.ReplayTicks + memo.LongestLegTicks, end))
                                break;
                            memo.BeginStep(-1, end);
                            RouteMemoTests.Plan(t, memo, b, out _, out _);
                            steps3++;
                            worstStep = Math.Max(worstStep, Stopwatch.GetTimestamp() - s0);
                            if (!memo.OutOfBudget)
                            {
                                done = true;
                                break;
                            }
                        }
                        long past = Stopwatch.GetTimestamp() - end;
                        if (past > 0)
                            over++;
                        worst = Math.Max(worst, past);
                    }
                    check(done, "bootwalk/BW83-3", $"the measured build ends ({frames} frames of {budgetMs} ms)");
                    double us(long ticks) => ticks * 1e6 / Stopwatch.Frequency;
                    Report.Add(FormattableString.Invariant(
                        $"BW83-3 Corwen-like {(isBlocked ? "Blocked" : "Detour")} pair, frames of {budgetMs} ms (host): {frames} frames, {steps3} plan steps, ") +
                        FormattableString.Invariant(
                        $"{over} frames past their budget, the worst {us(worst):F1} us past; the longest step {us(worstStep):F1} us, the last replay {us(memo.ReplayTicks):F1} us, ") +
                        FormattableString.Invariant($"the longest leg {us(memo.LongestLegTicks):F1} us, {memo.LateLegs} late legs"));
                }
        }

        private static void Sources(Func<bool, string, string, bool> check)
        {
            string patrol = Path.Combine(Dir, "SkiPatrolSweepSystem.cs"), walk = Path.Combine(Dir, "SkiCarrierSystem.BootWalk.cs"), rules = Path.Combine(Dir, "BootWalkRules.cs");
            foreach (string f in new[] { patrol, walk, rules })
                if (!check(File.Exists(f), "r83/SRC", f + " missing (run from the repo root)"))
                    return;
            string p = File.ReadAllText(patrol), w = File.ReadAllText(walk), r = File.ReadAllText(rules);
            const string P = "patrol/PS83-SRC", B = "bootwalk/BW83-SRC";
            check(p.Contains("PatrolSweepRules.CallerCallHour(area.CallHour, area.CloseHour, area.LongestRideHours, lastBoardHour, walkM,") &&
                  !p.Contains("PatrolSweepRules.NeedHourOf(lastBoardHour, walkM, trip)"), P, "AddCaller calls each caller from home for its walk");
            check(p.Contains("else if (now2 == 2 && s.Car && !CarAtSend(area, ref s, now))") && p.Contains("PatrolSweepRules.SendCarOf(") &&
                  p.Contains("FindStandIn(area, s, now, out r)") && p.Contains("if (!FindStandIn(area, s, now, out StandIn r))"), P,
                  "the send reads the car after vanilla's reservation; PickReplacement and the send share FindStandIn");
            check(p.Contains("CheckDriver(p, now);") && p.Contains("PatrolSweepRules.DriverLate(") && p.Contains("NoteDrive(p, body, now);") &&
                  p.Contains("p.InCarAt != 0 ? $\"; drive: {DriveText(p, now)}\""), P,
                  "the watch notes the drive each pass, checks a driver once, and the [patroller] line names the drive");
            check(p.Contains("Game.Vehicles.Blocker") && p.Contains("Game.Net.ParkingLane") && p.Contains("Game.Net.GarageLane") && p.Contains("owner.m_ElementIndex"), P,
                  "the drive reads the blocker and the parking target of the path ahead");
            check(r.Contains("if (memo.OutOfBudget)\n                return false;") || r.Contains("if (memo.OutOfBudget)\r\n                return false;"), B,
                  "Leg stops at once after the step's budget");
            check(r.Contains("BootWalkRules.UnitFits(now, LongestLegTicks, m_StepEnd)") && r.Contains("Spent(memo)"), B,
                  "a leg starts only when the longest leg fits; the search stops enumerating once spent");
            check(w.Contains("BootWalkRules.UnitFits(System.Diagnostics.Stopwatch.GetTimestamp(), StageTicks(), end)") && w.Contains("m_PlanSetupTicks = ") &&
                  w.Contains("m_RouteMemo.ReplayTicks + m_RouteMemo.LongestLegTicks") && w.Contains("m_RouteFrameMs > 0.0 && !BootWalkRules.UnitFits(t0, StageTicks(), end)"), B,
                  "StepRoute starts a later unit only when its last cost fits (a plan step: setup, replay, longest leg); only a frame's first unit runs regardless");
        }
    }
}
