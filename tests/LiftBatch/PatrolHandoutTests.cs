// r71/patrol (r68 game check on 83676d8d, Mt Corwen nights A-C; docs/research/field/2026-12-09/r68-check/REPORT.md). Pure rules in
// mod/SkiResortMod/Systems/PatrolSweepRules.cs; the live wiring in SkiPatrolSweepSystem.cs and SkiCarrierSystem.Patrol.cs (source pins).
// - PS-HANDOUT the trail handout at a top (HandOutTrail, OthersComing): r68 night C's topology and arrival order (r67's hardest-first rule
//   reproduces "5 of 6, Lift 4's 4th patroller found all 4 trails claimed"; r71 sweeps 6 of 6), night B's order, every arrival order of
//   that night, a patroller that never comes, and seeded random hills against r67's rule.
// - PS-DESCENT a patroller that finds every trail at its top claimed descends toward a lift whose top has a trail left for nobody.
// - PS-CALLER the caller's own trip (CarlessTripHours, CallerTripHours, PlannedOnFoot, PredictedLate, CallerRank) and the walk model
//   against the logged arrivals on foot; PS-R68A night A replayed at its 14:45 roster.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;
using R = SkiResortMod.Systems.PatrolSweepRules;

namespace LiftBatch
{
    public static class PatrolHandoutTests
    {
        private static Func<bool, string, string, bool> s_Check;
        public static readonly List<string> Report = new List<string>();

        private static bool Check(bool ok, string where, string msg) => s_Check(ok, "patrol/" + where, msg);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Report.Clear();
            HandOutUnit();
            HandOutNightC();
            HandOutOrders();
            HandOutRandom();
            Descent();
            HandOutSource();
            CallerUnit();
            CallerCalibration();
            NightA();
            CallerSource();
            LineOrder();
        }

        // ---------------------------------------------------------------- PS-ORDER (r71 item 3)
        /// <summary>r68: `Patrol [replace]` lines printed before their night's `Patrol [call]` line (the call line waits for the day's last
        /// send at 17:3x; a pick no longer free at its send is replaced at once). Every day line but [call] / [sweep] goes through AreaLog,
        /// which holds it until the [call] line; FinishCall writes the held lines right after it, the summary and the reset never lose one.</summary>
        private static void LineOrder()
        {
            string s = File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiPatrolSweepSystem.cs"));
            int direct = Regex.Matches(s, @"Mod\.Log\.Info\(\$""Patrol \[(replace|late roster|patroller)\]").Count;
            int held = Regex.Matches(s, @"AreaLog\([^\n]*\$""Patrol \[(replace|late roster|patroller)\]").Count;
            Check(direct == 0 && held >= 6, "PS-ORDER", $"[replace] / [late roster] / [patroller] go through AreaLog ({held}), none straight to the log ({direct})");
            string finish = Body(s, "private void FinishCall(", "private void AreaLog(");
            Check(finish != null && finish.IndexOf("Patrol [call] area", StringComparison.Ordinal) > 0 &&
                  finish.IndexOf("FlushHeld(area, null)", StringComparison.Ordinal) > finish.IndexOf("Patrol [call] area", StringComparison.Ordinal),
                  "PS-ORDER", "the held lines follow the [call] line");
            string log = Body(s, "private void AreaLog(", "private void FlushHeld(");
            Check(log != null && log.Contains("area.CallLogged") && log.Contains("area.Held.Add(line)"), "PS-ORDER",
                  "a line is held only until the day's [call] line is written");
            string sum = Body(s, "private void Summarize(", "private static string ChirpText(");
            string reset = Body(s, "private void ResetArea(", "private void EndSweep(");
            string skip = Body(s, "private void SkipArea(", "private int PatrolJobsOf(");
            Check(sum != null && sum.IndexOf("FlushHeld(", StringComparison.Ordinal) < sum.IndexOf("Patrol [sweep]", StringComparison.Ordinal) &&
                  reset != null && reset.Contains("FlushHeld(") && skip != null && skip.Contains("FlushHeld("), "PS-ORDER",
                  "the summary (before its [sweep] line), the reset and a skipped day write any held line");
            // an area first seen in the Sweep phase with no call (a load after the call time, a sign built after the closing) says so once
            string pass = Body(s, "private void Pass(uint now)", "/// <summary>The area's call hour (PatrolSweepRules.CallHourOf)");
            int gate = pass == null ? -1 : pass.IndexOf("phase == PatrolPhase.Sweep && !area.Called && area.Skip == null", StringComparison.Ordinal);
            int slice = pass == null ? -1 : pass.IndexOf("bool waiting = ", StringComparison.Ordinal);
            int call = pass == null ? -1 : pass.IndexOf("CallSlice(area", StringComparison.Ordinal);
            Check(gate > 0 && gate < slice && slice < call && pass.IndexOf("SkipArea(area, $\"first seen at ", gate, StringComparison.Ordinal) > gate &&
                  pass.IndexOf("continue;", gate, StringComparison.Ordinal) < slice && pass.Contains("the call time had passed"), "PS-LATE",
                  "a first look in the Sweep phase with no call and no skip writes `no sweep today` (SkipArea, once per area and day) before any call slice");
        }

        // ---------------------------------------------------------------- PS-CALLER (r71 item 2)
        private static void CallerUnit()
        {
            // the vanilla walk in game time: 6 km/h (HumanPrefab.cs:14, :43), 1/60 s a frame, 262,144 frames a day -> about 304 m a game hour
            double perHour = 1.0 / R.WalkHours(1000f) * 1000.0;
            Check(Math.Abs(perHour - 304.0) < 1.0, "PS-CALLER", $"the walk is 304 m a game hour (got {perHour:0.0})");
            double w = R.CarlessTripHours(1450f);
            double expect = (1450.0 - SkiLiftDayRules.InterceptRadiusM) * R.WalkDetour / perHour;
            Check(Math.Abs(w - expect) < 0.01 && w > 6.0, "PS-CALLER", $"1,450 m on foot: {w:0.00} h (detour {R.WalkDetour}, less the intercept radius)");
            Check(R.CarlessTripHours(30f) == 0.0 && double.IsNaN(R.CarlessTripHours(float.NaN)) && double.IsNaN(R.CarlessTripHours(-1f)),
                  "PS-CALLER", "inside the intercept radius: 0 h; a bad distance: NaN");
            Check(R.CallerTripHours(true, 1450f, 2.6) == 2.6 && Math.Abs(R.CallerTripHours(false, 1450f, 2.6) - w) < 1e-9 &&
                  R.CallerTripHours(false, 300f, 2.6) == 2.6 && R.CallerTripHours(false, float.NaN, 2.6) == 2.6, "PS-CALLER",
                  "with a car: the allowance; without: the longer of the allowance and the walk; a bad distance: the allowance");
            Check(R.PlannedOnFoot(false, 1450f, 2.6) && !R.PlannedOnFoot(true, 1450f, 2.6) && !R.PlannedOnFoot(false, 300f, 2.6), "PS-CALLER",
                  "planned on foot only without a car and with a walk past the allowance");
            // Lift 4 on night A: LastBoard 22:40, a 1,173 m move to the line, the roster at 14:45
            double lb = 22.0 + 40.0 / 60.0, roster = 14.75;
            double need = R.NeedHourOf(lb, 1173f, w);
            Check(R.PredictedLate(roster, lb, 1173f, w) && need < roster, "PS-CALLER",
                  $"a 1,450 m walker for Lift 4: it would have to leave at {need:0.00} h, before the 14:45 roster: predicted late");
            Check(!R.PredictedLate(roster, lb, 1173f, 2.6) && !R.PredictedLate(double.NaN, lb, 1173f, w) && !R.PredictedLate(roster, lb, float.NaN, w),
                  "PS-CALLER", "a car caller at the allowance is not late; a bad input never reads late");
            Check(!R.PredictedLate(R.NeedHourOf(lb, 1173f, w), lb, 1173f, w) && R.PredictedLate(R.NeedHourOf(lb, 1173f, w) + 0.01, lb, 1173f, w),
                  "PS-CALLER", "sent exactly at its need hour it is in time; a little later it is not");
            uint carNear = R.CallerRank(2.6, 300f), carFar = R.CallerRank(2.6, 1800f), footFar = R.CallerRank(w, 1450f), footNear = R.CallerRank(2.6, 250f);
            Check(footNear < carNear && carNear < carFar && carFar < footFar && R.CallerRank(double.NaN, 10f) == uint.MaxValue &&
                  R.CallerRank(2.6, float.NaN) == uint.MaxValue, "PS-CALLER",
                  "rank: the allowance's callers (a car, or a walk within it) nearest first, a long walk after them, a bad value last");
        }

        /// <summary>The walk model against r66 / r68's arrivals on foot (the [patroller] lines: home to target, trip, modes).</summary>
        private static void CallerCalibration()
        {
            // pure walks that arrived: r68 night 1 citizen 210555 306 m in 1.16 h; night B citizen 531337 134 m in 0.38 h
            double a = R.CarlessTripHours(306f) / 1.16, b = R.CarlessTripHours(134f) / 0.38;
            Check(a > 0.8 && a < 1.2 && b > 0.8 && b < 1.2, "PS-CALLER",
                  $"the walk model against the walks that arrived: {a:0.00} and {b:0.00} of the trip taken");
            // r68 night A's eight walkers: out 2.15-5.35 h and never at the target; the model's walk is longer than every one of their times out
            var walkers = new (float m, double outH)[] { (1729f, 3.10), (1612f, 4.99), (1522f, 5.01), (1622f, 5.02), (1450f, 5.04), (1607f, 5.05),
                                                         (1684f, 5.33), (1433f, 5.35) };
            int consistent = 0;
            foreach (var x in walkers)
                if (R.CarlessTripHours(x.m) > x.outH)
                    consistent++;
            Check(consistent == walkers.Length, "PS-CALLER",
                  $"r68 night A: the model's walk outlasts the time out of all {walkers.Length} walkers who never arrived ({consistent})");
            Report.Add($"PS-CALLER walk model ({R.WalkDetour} x straight, 304 m a game hour): 306 m {R.CarlessTripHours(306f):0.00} h (took 1.16), 134 m " +
                       $"{R.CarlessTripHours(134f):0.00} h (took 0.38), 810 m {R.CarlessTripHours(810f):0.00} h (walk + transit took 3.97), 1,609 m " +
                       $"{R.CarlessTripHours(1609f):0.00} h (walk, transit, bike took 5.01); night A's 1,433-1,729 m walkers " +
                       $"{R.CarlessTripHours(1433f):0.00}-{R.CarlessTripHours(1729f):0.00} h (out 3.10-5.35 h, none arrived)");
        }

        /// <summary>r68 night A replayed at the roster (14:45, allowance 2.60 h): the lifts and the callers the logs name.</summary>
        private static void NightA()
        {
            double roster = 14.75, allow = 2.6;
            // lift: LastBoard (h), move to the line (m)
            var lifts = new Dictionary<string, (double lb, float move)>
            {
                ["Lift 4"] = (22.0 + 40.0 / 60.0, 1173f), ["First Time"] = (23.0 + 2.0 / 60.0, 49f), ["192706"] = (22.0 + 16.0 / 60.0, 152f),
            };
            // the callers: lift, home to target (m), a car (only 532657's trip showed one), when r57 sent it, what happened
            var callers = new (string lift, float m, bool car, double sent, bool arrivedInTime)[]
            {
                ("192706", 1729f, false, 17.0 + 43.0 / 60.0, false), ("Lift 4", 1612f, false, 17.0 + 40.0 / 60.0, false),
                ("Lift 4", 1522f, false, 17.0 + 40.0 / 60.0, false), ("Lift 4", 1622f, false, 17.0 + 39.0 / 60.0, false),
                ("Lift 4", 1450f, false, 17.0 + 38.0 / 60.0, false), ("Lift 4", 1607f, false, 17.0 + 37.0 / 60.0, false),
                ("First Time", 1684f, false, 17.0 + 42.0 / 60.0, false), ("First Time", 1433f, false, 17.0 + 41.0 / 60.0, false),
                ("192706", 1468f, true, 17.0 + 43.0 / 60.0, true),
            };
            int oldSentLate = 0, newLate = 0, newEarlier = 0, newSame = 0, modelAgrees = 0;
            var rows = new List<string>();
            foreach (var c in callers)
            {
                (double lb, float move) = lifts[c.lift];
                // r57: every caller at the allowance, at its lift's call
                double oldDue = Math.Max(roster, R.NeedHourOf(lb, move, allow));
                bool oldLate = R.PredictedLate(c.sent, lb, move, R.CallerTripHours(c.car, c.m, allow));
                if (oldLate)
                    oldSentLate++;
                if (oldLate != c.arrivedInTime)
                    modelAgrees++;
                double trip = R.CallerTripHours(c.car, c.m, allow);
                if (R.PredictedLate(roster, lb, move, trip))
                {
                    newLate++;
                    rows.Add($"{c.lift} {c.m:0} m: late (walk {trip:0.0} h)");
                    continue;
                }
                double due = Math.Max(roster, R.NeedHourOf(lb, move, trip));
                if (due < oldDue - 1e-6)
                    newEarlier++;
                else
                    newSame++;
                rows.Add($"{c.lift} {c.m:0} m: called {due:0.00} h ({(c.car ? "car" : "on foot")} {trip:0.0} h)");
            }
            Check(modelAgrees == callers.Length, "PS-R68A",
                  $"r57's sends on night A under the walk model: {oldSentLate} of {callers.Length} late, as the field had them (none of the walkers arrived, the car did)");
            Check(newLate == 7 && newEarlier == 1 && newSame == 1, "PS-R68A",
                  $"r71 at the 14:45 roster: 7 walkers predicted late (not picked, their slots filled at the call), First Time's 1,433 m walker called " +
                  $"earlier, the car caller kept at the allowance ({string.Join("; ", rows)})");
            Report.Add($"PS-R68A night A at the roster: {string.Join("; ", rows)}");
        }

        private static void CallerSource()
        {
            string s = File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiPatrolSweepSystem.cs"));
            string staff = Body(s, "private void CallStaff(", "private static bool SendDue(");
            Check(staff != null && staff.Contains("PatrolSweepRules.PredictedLate(earliest, lastBoardHour, walkM, t)") &&
                  staff.Contains("PatrolSweepRules.CallerRank(PatrolSweepRules.CallerTripHours(car, toCarrier, area.TripHours), toCarrier)") &&
                  staff.Contains("PatrolSweepRules.CallerCallHour(area.CallHour, area.CloseHour, area.LongestRideHours, lastBoardHour, walkM,") && staff.Contains("Open = true"), "PS-SRC",
                  "r71: the roster ranks by the caller's own trip, skips a caller predicted late, calls by its own need hour (r83: for its walk), leaves a slot open");
            string replace = Body(s, "private bool PickReplacement(", "private void RequestReplacement(");
            Check(replace != null && replace.Contains("PatrolSweepRules.CanStillReach(now, trip, move, s.LastBoard)") && replace.Contains("HasCarFor(c, home)"),
                  "PS-SRC", "r71: a replacement (or an open slot) from home is checked with its own trip");
            string finish = Body(s, "private void Finish(", "private bool SampleTrip(");
            Check(finish != null && Regex.IsMatch(finish, @"if \(!p\.OnFoot\)\s*m_TripMemory\.NotePatrol\("), "PS-SRC",
                  "r71: a trip planned on foot is no allowance sample");
            string car = Body(s, "private bool HasCarFor(", "private bool KeepsCar(");
            Check(car != null && car.Contains("car.m_Keeper == Entity.Null") && car.Contains("CitizenAge.Child") && car.Contains("PersonalCarFlags.HomeTarget") &&
                  !Regex.IsMatch(car, @"(Set|Add|Remove)Component"), "PS-SRC",
                  "r71: HasCarFor mirrors vanilla's reservation test (GetFreeCar, child, bicycle away) and writes nothing");
        }

        // ---------------------------------------------------------------- the hill model
        /// <summary>A hill for the handout: the trail ids each planned top offers, each trail's band and length (by id), and the planned
        /// patrollers per top.</summary>
        private sealed class Hill
        {
            public readonly List<int[]> Tops = new List<int[]>();
            public readonly Dictionary<int, sbyte> Band = new Dictionary<int, sbyte>();
            public readonly Dictionary<int, float> Len = new Dictionary<int, float>();
        }

        /// <summary>r68's Mt Corwen (the [patroller] trails lines): Lift 4's top 546013 offers 55370, 65109, 68469, 68470; First Time's top
        /// 638757 offers 65112 and 68470; 192706's top 210533 offers 55369. Bands and lengths are not logged: chosen so r67's hardest-first
        /// order gives what night C logged (Lift 4's first patroller 68469, First Time's 68470 over 65112).</summary>
        private static Hill Corwen()
        {
            var h = new Hill();
            h.Tops.Add(new[] { 55370, 65109, 68469, 68470 });   // 0: Lift 4 (472325), top 546013
            h.Tops.Add(new[] { 65112, 68470 });                 // 1: First Time (159518), top 638757
            h.Tops.Add(new[] { 55369 });                        // 2: lift 192706, top 210533
            void T(int id, sbyte band, float len)
            {
                h.Band[id] = band;
                h.Len[id] = len;
            }
            T(68469, 3, 900f);
            T(68470, 3, 700f);
            T(55370, 2, 800f);
            T(65109, 2, 600f);
            T(65112, 1, 500f);
            T(55369, 2, 650f);
            return h;
        }

        /// <summary>One night of handouts: each patroller (its top index) arrives in <paramref name="order"/> and asks once (one visit, no
        /// laps: r68 night C's patrollers each swept at most one). <paramref name="never"/>: patrollers counted as coming who never arrive.
        /// <paramref name="r71"/> false = r67's NextTrail. Returns the trails swept; <paramref name="log"/> gets "top:trail" per arrival
        /// (-1: a plain descent).</summary>
        private static int Night(Hill h, IReadOnlyList<int> order, bool r71, List<string> log, IReadOnlyList<int> never = null)
        {
            var state = new Dictionary<int, PatrolTrailState>();
            foreach (int[] top in h.Tops)
                foreach (int t in top)
                    state[t] = PatrolTrailState.Unswept;
            var coming = new int[h.Tops.Count];
            foreach (int top in order)
                coming[top]++;
            if (never != null)
                foreach (int top in never)
                    coming[top]++;
            var keys = new List<int>();
            var trails = new List<IReadOnlyList<int>>();
            for (int k = 0; k < h.Tops.Count; k++)
            {
                keys.Add(1000 + k);
                trails.Add(h.Tops[k]);
            }
            int swept = 0;
            var others = new List<int>();
            foreach (int top in order)
            {
                coming[top]--;   // this one is at its top now
                int[] here = h.Tops[top];
                var bands = new List<sbyte>();
                var lens = new List<float>();
                var ids = new List<int>();
                var st = new List<PatrolTrailState>();
                foreach (int t in here)
                {
                    bands.Add(h.Band[t]);
                    lens.Add(h.Len[t]);
                    ids.Add(t);
                    st.Add(state[t]);
                }
                int pick;
                if (r71)
                {
                    R.OthersComing(ids, 1000 + top, keys, trails, new List<int>(coming), others);
                    pick = R.HandOutTrail(bands, lens, ids, st, others);
                }
                else
                    pick = R.NextTrail(bands, lens, ids, st);
                log?.Add($"{top}:{(pick >= 0 ? here[pick] : -1)}");
                if (pick >= 0)
                {
                    state[here[pick]] = PatrolTrailState.Swept;
                    swept++;
                }
            }
            return swept;
        }

        // ---------------------------------------------------------------- PS-HANDOUT
        private static void HandOutUnit()
        {
            var bands = new List<sbyte> { 3, 1, 2 };
            var lens = new List<float> { 900f, 500f, 700f };
            var ids = new List<int> { 10, 11, 12 };
            var st = new List<PatrolTrailState> { PatrolTrailState.Unswept, PatrolTrailState.Unswept, PatrolTrailState.Unswept };
            Check(R.HandOutTrail(bands, lens, ids, st, null) == R.NextTrail(bands, lens, ids, st) && R.NextTrail(bands, lens, ids, st) == 0,
                  "PS-HANDOUT", "no others list: r67's hardest first (NextTrail)");
            Check(R.HandOutTrail(bands, lens, ids, st, new List<int> { 1, 0, 0 }) == 2, "PS-HANDOUT",
                  "a trail another top's coming patroller can reach goes after this top's own trails (the hardest of those first)");
            Check(R.HandOutTrail(bands, lens, ids, st, new List<int> { 2, 1, 3 }) == 1, "PS-HANDOUT",
                  "all shared: the one the fewest still-coming patrollers can reach, whatever its band");
            Check(R.HandOutTrail(bands, lens, ids, st, new List<int> { 1, 1 }) == 2, "PS-HANDOUT", "a short others list reads 0 for the rest");
            st[2] = PatrolTrailState.Claimed;
            Check(R.HandOutTrail(bands, lens, ids, st, new List<int> { 1, 1, 0 }) == 0, "PS-HANDOUT",
                  "a claimed trail is never given, however unshared; tie on others: the hardest");
            st[0] = st[1] = PatrolTrailState.Swept;
            Check(R.HandOutTrail(bands, lens, ids, st, new List<int> { 0, 0, 0 }) == -1, "PS-HANDOUT", "none unswept: -1 (a plain descent)");

            var others = new List<int>();
            var keys = new List<int> { 7, 8, 9, 8 };
            var trails = new List<IReadOnlyList<int>> { new[] { 1, 2 }, new[] { 2, 3 }, new[] { 2 }, new[] { 3 } };
            R.OthersComing(new List<int> { 1, 2, 3 }, 7, keys, trails, new List<int> { 5, 2, 0, 4 }, others);
            Check(others.Count == 3 && others[0] == 0 && others[1] == 2 && others[2] == 6, "PS-HANDOUT",
                  $"OthersComing: own top skipped, a top with nobody coming adds nothing, two lifts to one top add up ({string.Join(",", others)})");
            R.OthersComing(new List<int> { 2 }, 8, keys, trails, new List<int> { 5, 2, 1, 4 }, others);
            Check(others.Count == 1 && others[0] == 6, "PS-HANDOUT", "OthersComing: every entry keyed as the asker's top is its own top");
        }

        private static void HandOutNightC()
        {
            Hill h = Corwen();
            // night C: 210533's patroller, Lift 4's first, First Time's, then Lift 4's other three (the sweep times 22:14 / 22:29 / 22:56 /
            // 23:36 / 23:41 and the 4th's plain descent)
            int[] orderC = { 2, 0, 1, 0, 0, 0 };
            var oldLog = new List<string>();
            var newLog = new List<string>();
            int oldSwept = Night(h, orderC, false, oldLog), newSwept = Night(h, orderC, true, newLog);
            Check(oldSwept == 5 && oldLog[2] == "1:68470" && oldLog[5] == "0:-1", "PS-HANDOUT",
                  $"r68 night C reproduced under r67's rule: First Time takes 68470, Lift 4's 4th finds all claimed, 5 of 6 ({string.Join(" ", oldLog)})");
            Check(newSwept == 6 && newLog[2] == "1:65112", "PS-HANDOUT",
                  $"r71 on night C: First Time takes 65112 (only its top offers it), 6 of 6 ({string.Join(" ", newLog)})");
            // night B: Lift 4's on-duty three, its called-in fourth, 210533's, First Time's late standby last
            int[] orderB = { 0, 0, 0, 0, 2, 1 };
            var bLog = new List<string>();
            int bOld = Night(h, orderB, false, null), bNew = Night(h, orderB, true, bLog);
            Check(bOld == 6 && bNew == 6 && bLog[3] == "0:68470" && bLog[5] == "1:65112", "PS-HANDOUT",
                  $"r68 night B's order: 6 of 6 under both rules; r71 hands Lift 4 its own three first, the shared one last ({string.Join(" ", bLog)})");
            // First Time's patroller never comes (lost on its way, still counted until its last boarding): Lift 4's four still sweep its four
            int[] lift4 = { 0, 0, 0, 0 };
            int lost = Night(h, lift4, true, null, new[] { 1 });
            Check(lost == 4, "PS-HANDOUT", "a patroller who never comes costs nothing: Lift 4's four sweep its four (the shared one last)");
            Report.Add($"PS-HANDOUT r68 night C: r67 {oldSwept} of 6 ({string.Join(" ", oldLog)}), r71 {newSwept} of 6 ({string.Join(" ", newLog)})");
        }

        /// <summary>Every arrival order of night C's six patrollers (4 Lift 4, 1 First Time, 1 at 210533).</summary>
        private static void HandOutOrders()
        {
            Hill h = Corwen();
            var orders = new HashSet<string>();
            int[] a = { 0, 0, 0, 0, 1, 2 };
            void Permute(int k)
            {
                if (k == a.Length)
                {
                    orders.Add(string.Join(",", a));
                    return;
                }
                for (int i = k; i < a.Length; i++)
                {
                    (a[k], a[i]) = (a[i], a[k]);
                    Permute(k + 1);
                    (a[k], a[i]) = (a[i], a[k]);
                }
            }
            Permute(0);
            int oldShort = 0, newShort = 0;
            foreach (string o in orders)
            {
                int[] order = Array.ConvertAll(o.Split(','), int.Parse);
                if (Night(h, order, false, null) < 6)
                    oldShort++;
                if (Night(h, order, true, null) < 6)
                    newShort++;
            }
            Check(newShort == 0 && oldShort > 0, "PS-HANDOUT",
                  $"every arrival order of night C's six: r71 sweeps 6 of 6 in all {orders.Count}; r67 short in {oldShort}");
            Report.Add($"PS-HANDOUT night C arrival orders: {orders.Count} distinct, r67 short in {oldShort}, r71 in {newShort}");
        }

        /// <summary>Seeded hills: 2-5 tops, 1-4 trails each with shared trails, the patrollers spread by R.Spread, a random arrival order.
        /// The bound: no patroller can sweep more than one trail (one visit), so the best a night can do is a maximum matching of patrollers
        /// to trails their top offers.</summary>
        private static void HandOutRandom()
        {
            var rnd = new Random(7101);
            int trials = 4000, oldBest = 0, newBest = 0, newWorse = 0, newBetter = 0;
            for (int t = 0; t < trials; t++)
            {
                var h = new Hill();
                int tops = rnd.Next(2, 6), nextId = 1;
                var pool = new List<int>();
                for (int k = 0; k < tops; k++)
                {
                    var set = new List<int>();
                    int n = rnd.Next(1, 5);
                    for (int j = 0; j < n; j++)
                    {
                        int id;
                        if (pool.Count > 0 && rnd.NextDouble() < 0.35)
                            id = pool[rnd.Next(pool.Count)];
                        else
                        {
                            id = nextId++;
                            pool.Add(id);
                            h.Band[id] = (sbyte)rnd.Next(0, 5);
                            h.Len[id] = (float)rnd.Next(200, 1500);
                        }
                        if (!set.Contains(id))
                            set.Add(id);
                    }
                    h.Tops.Add(set.ToArray());
                }
                var perLift = new int[tops];
                var trailLists = new List<IReadOnlyList<int>>();
                foreach (int[] s in h.Tops)
                    trailLists.Add(s);
                R.Spread(trailLists, rnd.Next(1, 8), perLift);
                var order = new List<int>();
                for (int k = 0; k < tops; k++)
                    for (int j = 0; j < perLift[k]; j++)
                        order.Add(k);
                for (int i = order.Count - 1; i > 0; i--)
                {
                    int j = rnd.Next(i + 1);
                    (order[i], order[j]) = (order[j], order[i]);
                }
                int best = Matching(h, order);
                int o = Night(h, order, false, null), nw = Night(h, order, true, null);
                if (o == best)
                    oldBest++;
                if (nw == best)
                    newBest++;
                if (nw < o)
                    newWorse++;
                if (nw > o)
                    newBetter++;
            }
            Check(newBest > oldBest && newBetter > newWorse, "PS-HANDOUT",
                  $"seeded hills ({trials}): r71 reaches the best possible sweep in {newBest}, r67 in {oldBest}; r71 better in {newBetter}, worse in {newWorse}");
            Report.Add($"PS-HANDOUT seeded hills ({trials}, Spread plan, random arrival): best possible r67 {oldBest} / r71 {newBest}; r71 better in " +
                       $"{newBetter}, worse in {newWorse}");
        }

        /// <summary>The most trails the patrollers can sweep with one each (a maximum bipartite matching, augmenting paths).</summary>
        private static int Matching(Hill h, IReadOnlyList<int> patrollerTops)
        {
            var owner = new Dictionary<int, int>();
            bool Try(int p, HashSet<int> seen)
            {
                foreach (int t in h.Tops[patrollerTops[p]])
                {
                    if (!seen.Add(t))
                        continue;
                    if (!owner.TryGetValue(t, out int q) || Try(q, seen))
                    {
                        owner[t] = p;
                        return true;
                    }
                }
                return false;
            }
            int n = 0;
            for (int p = 0; p < patrollerTops.Count; p++)
                if (Try(p, new HashSet<int>()))
                    n++;
            return n;
        }

        // ---------------------------------------------------------------- PS-DESCENT
        private static void Descent()
        {
            Check(R.DescentToward(new List<int> { 0, 0, 0 }) == 0 && R.DescentToward(new List<int>()) == 0 && R.DescentToward(null) == 0,
                  "PS-DESCENT", "no lift below has a spare trail: the first open run (r20's plain descent)");
            Check(R.DescentToward(new List<int> { 0, 2, 1 }) == 1, "PS-DESCENT", "toward the lift whose top has the most trails left for nobody");
            Check(R.DescentToward(new List<int> { -2, 0, 1, 1 }) == 2, "PS-DESCENT", "ties: the lower index; a top with more coming than spare is not one");
        }

        private static void HandOutSource()
        {
            string s = File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiPatrolSweepSystem.cs"));
            string pick = Body(s, "internal int PickTrail(", "private int ComingTo(");
            Check(pick != null && pick.Contains("PatrolSweepRules.HandOutTrail(bands, lengths, m_IdScratch, m_StateScratch, m_OthersScratch)") &&
                  !pick.Contains("PatrolSweepRules.NextTrail(") && pick.IndexOf("p.Handouts++", StringComparison.Ordinal) <
                  pick.IndexOf("FillOthersComing(", StringComparison.Ordinal), "PS-SRC",
                  "r71: PickTrail hands out by HandOutTrail with the others' coming counts; the asker counts as arrived first");
            string car = File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiCarrierSystem.Patrol.cs"));
            Check(car.Contains("pick = patrol.PlainDescent(creature, m_PatrolBottoms);") && car.Contains("private Entity PatrolBottomOf(Spine sp)"),
                  "PS-SRC", "r71: a plain descent asks the sweep for the run toward a spare trail");
        }

        /// <summary>The text from <paramref name="start"/> to <paramref name="end"/> (null when either is missing).</summary>
        private static string Body(string s, string start, string end)
        {
            int a = s.IndexOf(start, StringComparison.Ordinal);
            if (a < 0)
                return null;
            int b = s.IndexOf(end, a + start.Length, StringComparison.Ordinal);
            return b < 0 ? null : s.Substring(a, b - a);
        }
    }
}
