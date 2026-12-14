// r86, the r85 check: the first intercept pass, the walk forecast, the unload.
// - IC86-1   the intercept's frame budget (SkiLiftDayRules.InterceptGoesOn): the frame's first step always runs, a measured take only
//            when it fits, a kind never measured only first in a frame
// - IC86-2   a pass replayed under the budget with a fake clock (the r85 first pass: a family of 2 and 4 outing tourists, first-use
//            costs on the first take of each kind, the boot route step inside the first solo take): the takes in the same order as one
//            frame, the same takes, no frame over 5 ms; the one-frame pass of before for comparison
// - IC86-3   the op count: Board moves a walker in 2 archetype changes (was 9), Hide 1, the citizen 1
// - PS86-WALK the walk forecast (PatrolSweepRules.WalkMemory, WalkFactorOf, WalkRatio, the scaled CallerCallTripHours / CallerCallHour)
// - PS86-NIGHT the r85 night 01-03 replayed (the roster's picks, their homes and cars, what each did): the r85 rules give 4 of 6 as
//            observed; the r86 rules with the pessimistic reading (a walker lost on the night is lost again)
// - SW86     the unload: one "[sweep] skipped" line (PatrolSweepRules.UnloadSkipText), the wiring in OnGamePreload
// - SRC86    the wiring of the intercept pass, the walk memory and the [replace] counts
// Where-tags `intercept/IC86-*`, `patrol/PS86-*`, `patrol/SW86`, `r86/SRC86`.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;

namespace LiftBatch
{
    public static class InterceptBudgetTests
    {
        public static readonly List<string> Report = new List<string>();
        private const string Dir = "mod/SkiResortMod/Systems";

        public static void Run(Func<bool, string, string, bool> check)
        {
            Report.Clear();
            Budget(check);
            PassReplay(check);
            OpCount(check);
            Walk(check);
            Night(check);
            Unload(check);
            Sources(check);
        }

        // IC86-1
        private static void Budget(Func<bool, string, string, bool> check)
        {
            const string W = "intercept/IC86-1";
            double b = SkiLiftDayRules.InterceptBudgetMs;
            check(SkiLiftDayRules.InterceptGoesOn(false, 50.0, double.NaN) && SkiLiftDayRules.InterceptGoesOn(false, 0.0, 99.0), W,
                  "the frame's first step always runs (the pass moves on), whatever is spent or estimated");
            check(SkiLiftDayRules.InterceptGoesOn(true, 1.0, 0.5) && !SkiLiftDayRules.InterceptGoesOn(true, 1.0, b), W,
                  "a later take runs only when the spent time plus its last measured cost fits the budget");
            check(!SkiLiftDayRules.InterceptGoesOn(true, 0.01, double.NaN) && !SkiLiftDayRules.InterceptGoesOn(true, 0.01, double.PositiveInfinity), W,
                  "a kind of take never measured counts as the whole budget: only first in a frame");
            check(SkiLiftDayRules.InterceptGoesOn(true, b - 0.001, 0.0) && !SkiLiftDayRules.InterceptGoesOn(true, b + 0.001, 0.0), W,
                  "a walker that is only judged (estimate 0) runs while the budget is not spent");
            check(b > 0.0 && b <= 3.0, W, $"the budget {b} ms leaves room under 5 ms for one take that overruns it");
        }

        /// <summary>One candidate of a pass: a walker that is only judged (Kind 0), a solo take (1) or a family take (2).</summary>
        private struct Unit
        {
            public string Id;
            public int Kind;
            public double FirstMs, LaterMs;   // the cost the first time a take of this kind runs in the process, and later
        }

        /// <summary>A pass under the budget (or in one frame when <paramref name="budgeted"/> is false), as RunInterceptPass and OutingScan run
        /// it: the cursor, the estimates of each kind, the frame's first step always. The takes in order and each frame's ms.</summary>
        private static List<string> RunPass(Unit[] units, bool budgeted, out List<double> frames)
        {
            var order = new List<string>();
            frames = new List<double>();
            var seen = new HashSet<int>();
            double[] est = { 0.0, double.NaN, double.NaN };
            int next = 0;
            while (next < units.Length)
            {
                double spent = 0.0;
                bool moved = false;
                while (next < units.Length)
                {
                    Unit u = units[next];
                    if (budgeted && !SkiLiftDayRules.InterceptGoesOn(moved, spent, u.Kind == 0 ? 0.0 : est[u.Kind]))
                        break;
                    double ms = u.Kind == 0 ? 0.02 : seen.Add(u.Kind) ? u.FirstMs : u.LaterMs;
                    spent += ms;
                    if (u.Kind != 0)
                    {
                        est[u.Kind] = ms;
                        order.Add(u.Id);
                    }
                    moved = true;
                    next++;
                }
                frames.Add(spent);
                if (frames.Count > 1000)
                    break;
            }
            return order;
        }

        // IC86-2
        private static void PassReplay(Func<bool, string, string, bool> check)
        {
            const string W = "intercept/IC86-2";
            // The r85 first pass: 9.38 ms in all, 1.73 ms of it the boot route step (inside the first solo take). How the other 7.65 ms
            // split between the family take and the first solo take is not in the log (the r86 probe names it); two splits are replayed,
            // each take under 5 ms (one take is never split: one over 5 ms stays a spike, the probe names it).
            foreach ((string name, double family, double solo) in new[] { ("family-heavy", 4.5, 3.8), ("solo-heavy", 3.6, 4.7) })
            {
                Unit[] units =
                {
                    new Unit { Id = "judged-1", Kind = 0 }, new Unit { Id = "family-2", Kind = 2, FirstMs = family, LaterMs = 0.6 },
                    new Unit { Id = "judged-2", Kind = 0 }, new Unit { Id = "outing-1", Kind = 1, FirstMs = solo, LaterMs = 0.35 },
                    new Unit { Id = "outing-2", Kind = 1, FirstMs = solo, LaterMs = 0.35 }, new Unit { Id = "outing-3", Kind = 1, FirstMs = solo, LaterMs = 0.35 },
                    new Unit { Id = "outing-4", Kind = 1, FirstMs = solo, LaterMs = 0.35 },
                };
                List<string> one = RunPass(units, false, out List<double> oneFrames);
                List<string> split = RunPass(units, true, out List<double> frames);
                double max = 0.0;
                foreach (double f in frames)
                    max = Math.Max(max, f);
                check(string.Join(",", one) == string.Join(",", split), W, $"{name}: the same takes in the same order ({string.Join(",", split)})");
                check(max <= 5.0, W, $"{name}: no frame over 5 ms ({max:0.00} ms at most over {frames.Count} frames; one frame before: {oneFrames[0]:0.00} ms)");
                Report.Add($"IC86-2 {name}: one frame {oneFrames[0]:0.00} ms -> {frames.Count} frames, at most {max:0.00} ms " +
                           $"({string.Join(" | ", frames.ConvertAll(f => f.ToString("0.00")))})");
            }
            // a burst: 40 solo takes and 6 families, later costs only: the budget holds every frame but the first
            var burst = new List<Unit>();
            for (int i = 0; i < 46; i++)
                burst.Add(i % 8 == 7 ? new Unit { Id = "f" + i, Kind = 2, FirstMs = 0.6, LaterMs = 0.6 } : new Unit { Id = "s" + i, Kind = 1, FirstMs = 0.35, LaterMs = 0.35 });
            List<string> b1 = RunPass(burst.ToArray(), false, out _), b2 = RunPass(burst.ToArray(), true, out List<double> bf);
            double bmax = 0.0;
            foreach (double f in bf)
                bmax = Math.Max(bmax, f);
            check(string.Join(",", b1) == string.Join(",", b2) && bmax <= SkiLiftDayRules.InterceptBudgetMs + 0.6, W,
                  $"a burst of 46 takes: the same order, {bf.Count} frames, at most {bmax:0.00} ms");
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

        // IC86-3
        private static void OpCount(Func<bool, string, string, bool> check)
        {
            const string W = "intercept/IC86-3";
            string rs = File.ReadAllText(Path.Combine(Dir, "SkiRiderSystem.cs")), day = File.ReadAllText(Path.Combine(Dir, "SkiRiderSystem.Day.cs"));
            string board = Body(rs, "private void Board(Rider r, Entity vehicle, float3 offset, ActivityType activity)");
            string hide = Body(day, "private void Hide(Rider r)");
            var onCreature = new Regex(@"\b(em\.(Add|Remove)Component(Data)?\s*(<[^>]+>)?\s*\(\s*c\b|\bSet\s*\(\s*c\s*,)");
            int creature = onCreature.Matches(board).Count;
            int citizen = Regex.Matches(board, @"em\.AddComponent<EngagedInActivity>\(r\.Citizen\)").Count;
            int hides = Regex.Matches(hide, @"em\.AddComponent<Unspawned>\(r\.Body\)").Count;
            check(board.Length > 0 && creature == 2 && board.Contains("em.RemoveComponent(c, m_Grounded);") && board.Contains("em.AddComponent(c, m_SeatSet);"), W,
                  $"Board changes the walker's archetype {creature} time(s): the grounded set off, the seat set on (r85: 9 one-type changes)");
            check(rs.Contains("ComponentType.ReadWrite<CurrentVehicle>(), ComponentType.ReadWrite<Relative>(), ComponentType.ReadWrite<RidePassengerAnimation>(),") &&
                  rs.Contains("ComponentType.ReadWrite<Updated>(), ComponentType.ReadWrite<BatchesUpdated>(),"), W,
                  "the seat set holds the three seat components and the two update tags (the end state of the nine changes)");
            check(citizen == 1 && hides == 1, W, "the citizen's EngagedInActivity and Hide's Unspawned: one change each, as before");
            Report.Add($"IC86-3 archetype changes per solo take: walker {creature} + hide {hides} + citizen {citizen} = {creature + hides + citizen} (r85: 9 + 1 + 1 = 11)");
        }

        // PS86-WALK
        private static void Walk(Func<bool, string, string, bool> check)
        {
            const string W = "patrol/PS86-WALK";
            check(PatrolSweepRules.WalkFactorOf(0, double.NaN) == PatrolSweepRules.WalkFactorDefault &&
                  PatrolSweepRules.WalkFactorOf(2, 1.5) == PatrolSweepRules.WalkFactorDefault && PatrolSweepRules.WalkFactorDefault == PatrolSweepRules.TripMargin, W,
                  "under WalkMinSamples trips the default (TripMargin 1.25)");
            check(PatrolSweepRules.WalkFactorOf(3, 1.3) == 1.3 && PatrolSweepRules.WalkFactorOf(3, 0.55) == PatrolSweepRules.WalkFactorMin &&
                  PatrolSweepRules.WalkFactorOf(3, 2.4) == PatrolSweepRules.WalkFactorCap, W, "from 3 trips the slowest ratio, within 1.0-1.6");
            double f1345 = PatrolSweepRules.CarlessTripHours(1345f);
            check(Math.Abs(f1345 - 5.92) < 0.01 && double.IsNaN(PatrolSweepRules.WalkRatio(0.5, 200f)) && double.IsNaN(PatrolSweepRules.WalkRatio(-1.0, 1345f)), W,
                  $"WalkRatio: the 1,345 m forecast {f1345:0.00} h (the r85 [mode] line 5.92 h); a forecast under 1 h or a bad time is no sample");
            var m = new PatrolSweepRules.WalkMemory();
            // r85 night 01-03, in the order they ended: 711370:3 (1,434 m, 3.87 h), 689435:3 (1,352 m, 3.24 h), 213248:3 (760 m, 4.04 h), and
            // the two lost at their last useful boarding: 834527:3 (1,345 m, out 6.31 h), 711650:3 (1,344 m, out 6.29 h)
            m.Note(3.87, 1434f, false);
            m.Note(3.24, 1352f, false);
            double f2 = m.Factor;
            m.Note(4.04, 760f, false);
            double f3 = m.Factor, s3 = m.SlowestRatio;
            m.Note(6.31, 1345f, true);
            m.Note(6.29, 1344f, true);
            check(f2 == PatrolSweepRules.WalkFactorDefault && Math.Abs(s3 - 4.04 / PatrolSweepRules.CarlessTripHours(760f)) < 1e-9 && f3 == s3 && m.LostSamples == 2 && m.Samples == 5, W,
                  $"r85 night 01-03: 2 trips the default, from the third the slowest ({s3:0.00}, 213248:3), the lost ones kept as lower bounds ({m.Factor:0.00} after them)");
            var full = new PatrolSweepRules.WalkMemory();
            for (int i = 0; i < 20; i++)
                full.Note(i < 15 ? 6.0 : 3.0, 1345f, false);
            check(full.Samples == PatrolSweepRules.WalkTripsKept && Math.Abs(full.SlowestRatio - 6.0 / f1345) < 1e-9, W, "the last WalkTripsKept trips are kept");
            check(m.Text().Contains("walk forecast x ") && m.Text().Contains("2 of them lost") && new PatrolSweepRules.WalkMemory().Text().Contains("the default: 0 on-foot trip(s) measured"), W,
                  "the [call] text names the factor, its source, the lost lower bounds: " + m.Text());
            double old = PatrolSweepRules.CallerCallTripHours(1345f, 1.5), same = PatrolSweepRules.CallerCallTripHours(1345f, 1.5, 1.0),
                   scaled = PatrolSweepRules.CallerCallTripHours(1345f, 1.5, 1.25), near = PatrolSweepRules.CallerCallTripHours(200f, 1.5, 1.6),
                   bad = PatrolSweepRules.CallerCallTripHours(1345f, 1.5, double.NaN), nan = PatrolSweepRules.CallerCallTripHours(float.NaN, 1.5, 1.25);
            check(old == same && Math.Abs(scaled - 1.25 * f1345) < 1e-9 && near == 1.5 && bad == old && nan == 1.5, W,
                  "the scaled walk: factor 1 is the r83 call trip, 1.25 x the walk, never under the allowance, a bad factor counts as 1, NaN distance the allowance");
            double callOld = PatrolSweepRules.CallerCallHour(14.75, 21.0, 0.5, 23.0 + 2.0 / 60.0, 49f, 760f, 1.5),
                   callNew = PatrolSweepRules.CallerCallHour(14.75, 21.0, 0.5, 23.0 + 2.0 / 60.0, 49f, 760f, 1.5, 1.25),
                   callFar = PatrolSweepRules.CallerCallHour(14.75, 21.0, 0.5, 21.1, 102f, 1345f, 1.5, 1.6);
            check(callNew < callOld && callFar == 14.75, W, $"the scaled walk calls earlier ({callOld:0.00} -> {callNew:0.00} h), never before the roster");
        }

        private sealed class Lift
        {
            public string Name;
            public int Planned, Covered;
            public double LastBoard;
            public float WalkM;
        }

        private sealed class Caller
        {
            public string Id;
            public int Lift;
            public float HomeM;
            public bool Car, KeptParked;
            public double ObservedCall, TripFoot, TripDrive;   // observed on r85 night 01-03; +inf: never arrived
        }

        private const double Roster = 14.75, Close = 21.0, Allowance = 1.50, R47Call = 17.6;
        private static readonly double Ride = SkiLiftDayRules.LastRideGraceFrames / (262144.0 / 24.0) + (Close - PatrolSweepRules.CallLeadHours - R47Call);

        private static double H(int h, int m) => h + m / 60.0;

        /// <summary>One night with the walk factor <paramref name="factor"/> (1: the r85 rules). Each caller is called at its CallerCallHour
        /// (free from the roster to its observed call: it was picked free at the roster and was free at that call), sent with its car
        /// only when kept and parked (SendCarOf with the scaled walk), and arrives after the trip it had on the night. The arrivals in
        /// order take their lift while they stand in line by its last boarding. Swept: the lifts covered (no laps: 4 arrivals, 4 sweeps).</summary>
        private static int Replay(double factor, double roster, Lift[] lifts, Caller[] callers, out int ready, out string trace)
        {
            foreach (Lift l in lifts)
                l.Covered = 0;
            var arrive = new List<(double at, Caller c)>();
            var sb = new System.Text.StringBuilder();
            foreach (Caller c in callers)
            {
                Lift l = lifts[c.Lift];
                double call = PatrolSweepRules.CallerCallHour(roster, Close, Ride, l.LastBoard, l.WalkM, c.HomeM, Allowance, factor);
                double trip = c.TripFoot;
                if (c.Car)
                {
                    double foot = PatrolSweepRules.CallerCallTripHours(c.HomeM, Allowance, factor);
                    bool footOk = call + foot + PatrolSweepRules.MoveHours(l.WalkM) < l.LastBoard;
                    trip = PatrolSweepRules.SendCarOf(true, c.KeptParked, c.KeptParked, footOk, false) == PatrolSweepRules.SendCar.Drive ? c.TripDrive : c.TripFoot;
                }
                sb.Append($"{c.Id} called {call:0.00} trip {trip:0.00}; ");
                if (!double.IsInfinity(trip))
                    arrive.Add((call + trip, c));
            }
            arrive.Sort((a, b) => a.at.CompareTo(b.at));
            int covered = 0;
            ready = 0;
            foreach ((double at, Caller c) in arrive)
            {
                Lift own = lifts[c.Lift];
                bool takes = own.Covered < own.Planned && at + PatrolSweepRules.MoveHours(own.WalkM) < own.LastBoard;
                sb.Append($"{c.Id} at {at:0.00} -> {(takes ? own.Name : "spare")}; ");
                if (!takes)
                    continue;
                own.Covered++;
                covered++;
                if (at + PatrolSweepRules.MoveHours(own.WalkM) <= own.LastBoard - PatrolSweepRules.ReadySlackHours + 1e-9)
                    ready++;   // in line by the plan's ready time (ReadySlackHours before the last boarding)
            }
            trace = sb.ToString();
            return covered;
        }

        private static Lift[] Lifts() => new[]
        {
            new Lift { Name = "881246", Planned = 4, LastBoard = H(21, 6), WalkM = 102f },   // 2 of its 4 slots open: nobody at home in time
            new Lift { Name = "844183", Planned = 1, LastBoard = H(23, 2), WalkM = 49f },
            new Lift { Name = "808505", Planned = 1, LastBoard = H(22, 16), WalkM = 152f },
        };

        private static Caller[] Callers(double lostTrip)
        {
            double inf = double.PositiveInfinity;
            return new[]
            {
                new Caller { Id = "834527", Lift = 0, HomeM = 1345f, Car = true, KeptParked = false, ObservedCall = H(14, 48), TripFoot = lostTrip, TripDrive = inf },
                new Caller { Id = "711650", Lift = 0, HomeM = 1344f, Car = true, KeptParked = false, ObservedCall = H(14, 49), TripFoot = lostTrip, TripDrive = inf },   // kept, its path walked
                new Caller { Id = "711659", Lift = 0, HomeM = 835f, Car = true, KeptParked = true, ObservedCall = H(16, 27), TripFoot = inf, TripDrive = 1.70 },
                new Caller { Id = "213248s", Lift = 0, HomeM = 760f, ObservedCall = H(16, 47), TripFoot = 4.04 },
                new Caller { Id = "689435", Lift = 1, HomeM = 1352f, ObservedCall = H(16, 2), TripFoot = 3.24 },
                new Caller { Id = "835376s", Lift = 1, HomeM = 1352f, ObservedCall = H(16, 3), TripFoot = inf },   // stood down, moving away at 19:02
                new Caller { Id = "711370", Lift = 2, HomeM = 1434f, ObservedCall = H(14, 49), TripFoot = 3.87 },
            };
        }

        // PS86-NIGHT
        private static void Night(Func<bool, string, string, bool> check)
        {
            const string W = "patrol/PS86-NIGHT";
            Lift[] lifts = Lifts();
            Caller[] callers = Callers(double.PositiveInfinity);
            int old = Replay(1.0, Roster, lifts, callers, out int oldReady, out string oldTrace);
            bool calls = true;
            foreach (Caller c in callers)
            {
                Lift l = lifts[c.Lift];
                double call = PatrolSweepRules.CallerCallHour(Roster, Close, Ride, l.LastBoard, l.WalkM, c.HomeM, Allowance);
                calls &= Math.Abs(call - c.ObservedCall) <= 4.0 / 60.0;   // a pass every PassFrames; the send at the next pass
            }
            check(old == 4 && calls, W, $"the r85 rules reproduce night 01-03: {old} of 6 swept, every call within 4 minutes of the log: {oldTrace}");
            int now = Replay(PatrolSweepRules.WalkFactorDefault, Roster, lifts, callers, out int newReady, out string newTrace);
            check(now >= old && newReady >= oldReady, W, $"the r86 rules (walk x {PatrolSweepRules.WalkFactorDefault:0.00}), pessimistic: {now} of 6 swept, " +
                                                        $"{newReady} in line by the ready time (r85 rules {oldReady}): {newTrace}");
            // what the night was limited by: the two lost walkers were called at the roster already; walking at the slowest arrival's
            // ratio (213248:3, 1.25 x) they stand in line only after 21:06 from 14:45, in time from 13:00 (MaxWalkCallLeadHours)
            double slow = 4.04 / PatrolSweepRules.CarlessTripHours(760f);
            int fromRoster = Replay(PatrolSweepRules.WalkFactorDefault, Roster, lifts, Callers(slow * PatrolSweepRules.CarlessTripHours(1345f)), out _, out _);
            int from13 = Replay(PatrolSweepRules.WalkFactorDefault, Close - PatrolSweepRules.MaxWalkCallLeadHours, lifts,
                                Callers(slow * PatrolSweepRules.CarlessTripHours(1345f)), out _, out _);
            Report.Add($"PS86-NIGHT r85 rules {old} of 6 ({oldReady} by the ready time); r86 rules {now} of 6 ({newReady} by the ready time), the two lost " +
                       $"walkers lost again (pessimistic). If they had walked at {slow:0.00} x their forecast: {fromRoster} of 6 from the 14:45 roster, " +
                       $"{from13} of 6 from a 13:00 roster (not in r86: an owner call). 881246's 2 open slots unfilled in all (0 on duty all night)");
        }

        // SW86
        private static void Unload(Func<bool, string, string, bool> check)
        {
            const string W = "patrol/SW86";
            string t = PatrolSweepRules.UnloadSkipText(2, 6, 3);
            check(t.StartsWith("skipped: the save was unloaded before the sweep ended", StringComparison.Ordinal) && t.Contains("2 of 6 trails swept so far") &&
                  t.Contains("3 patroller(s) still out") && t.Contains("no summary, no chirp") && !t.Contains(";"), W, "the skip line names its numbers: " + t);
            string p = File.ReadAllText(Path.Combine(Dir, "SkiPatrolSweepSystem.cs")), warm = File.ReadAllText(Path.Combine(Dir, "SkiPatrolSweepSystem.Warm.cs"));
            string skip = Body(p, "private void SkipUnloadedSweep()");
            check(Regex.IsMatch(warm, @"base\.OnGamePreload\(purpose, mode\);\s*SkipUnloadedSweep\(\);[^\n]*\n\s*if \(mode != GameMode\.Game\)"), W,
                  "OnGamePreload skips an unfinished sweep at every load, before the Game-mode warm");
            check(skip.Contains("if (!area.Called || area.Summarized || area.Skip != null)") && skip.Contains("PatrolSweepRules.UnloadSkipText(") &&
                  !skip.Contains("Summarize(") && !skip.Contains("NotePatrolSweep") && !skip.Contains("EndSweep(") &&
                  skip.Contains("m_Armed = false;") && skip.Contains("Forget();") && skip.Contains("catch (Exception e)"), W,
                  "an area called and not summarized writes the skip line, no summary or chirp; no pass until the load completes; never throws");
        }

        // SRC86
        private static void Sources(Func<bool, string, string, bool> check)
        {
            const string W = "r86/SRC86";
            string day = File.ReadAllText(Path.Combine(Dir, "SkiRiderSystem.Day.cs")), outings = File.ReadAllText(Path.Combine(Dir, "SkiRiderSystem.Outings.cs")),
                   p = File.ReadAllText(Path.Combine(Dir, "SkiPatrolSweepSystem.cs"));
            check(day.Contains("if ((passFrame || m_PassOpen) && (m_DevDayOff & DayOffIntercept) == 0)") &&
                  day.Contains("if (!m_PassOpen && (!passFrame || !BeginInterceptPass(now)))") && day.Contains("m_PassOpen = false;   // a pass under way belongs to the city being left"), W,
                  "a pass under way goes on in every frame, a new one starts only at a pass frame, a load drops it");
            check(Regex.Matches(day, @"SkiLiftDayRules\.InterceptGoesOn\(").Count == 3 && Regex.Matches(outings, @"SkiLiftDayRules\.InterceptGoesOn\(").Count == 2 &&
                  day.Contains("TakeEstimate(true)") && day.Contains("TakeEstimate(false)") && outings.Contains("TakeEstimate(group)") &&
                  outings.Contains("OutingMeetingRow row = m_PassRows[m_PassNextRow];"), W,
                  "the claims and the outing rows: the budget before each walker and before each take, from the pass's snapshot");
            check(p.Contains("homeM, area.TripHours, area.WalkFactor);") && p.Contains("PatrolSweepRules.CallerCallTripHours(s.HomeM, area.TripHours, area.WalkFactor)") &&
                  Regex.Matches(p, @"PatrolSweepRules\.CallerCallTripHours\(p\.HomeM, planned, WalkFactorOf\(p\)\)").Count == 2 &&
                  p.Contains("m_WalkMemory.Note(outH, p.HomeM, p.WalkLost)") && p.Contains("{area.TripText}; {area.WalkText};") &&
                  p.Contains("m_WalkMemory = new PatrolSweepRules.WalkMemory();"), W,
                  "the call, the send and both replans use the scaled walk; an on-foot trip is a sample; the [call] line names it; a load forgets it");
            check(!Regex.IsMatch(p, @"PredictedLate\([^;]*WalkFactor") && !Regex.IsMatch(p, @"CallerRank\([^;]*WalkFactor"), W,
                  "the pick and its rank keep the plain forecast (the scale never rules a caller out)");
            // the [replace] text lives in the pure rule (PS107-RULES pins its wording); the system hands it the search's counts
            string rules = File.ReadAllText(Path.Combine(Dir, "PatrolSweepRules.cs"));
            check(rules.Contains("{dutyFree} on duty and {atHome} at home not in the day's sends") &&
                  p.Contains("PatrolSweepRules.NoStandInText(ClockOf(now, s.LastBoard), r.DutyOk, r.HomeOk, area.TripHours, r.HomeLate, r.Searched, r.DutyFree, r.AtHome)"),
                  W, "the [replace] line names the staff on duty and at home");
        }
    }
}
