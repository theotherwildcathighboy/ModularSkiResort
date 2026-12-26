// LineWaitTests: a line that waits for avalanche control for too long (LineWaitRules.cs). Where-tags `linewait/...`.
// - LW-1 the clock: the latest of the arrival, the block and today's opening; a line before the first chair never counts.
// - LW-2 the patience: one to one and a third game hours, the same for a family, spread over a line. LW-3 a near opening keeps the line.
// - LW-4 a morning: a line at a lift that opens late thins out within minutes of each other; one that opens soon stays whole.
// - LW-5 the opening frame reaches a lift over its top transfer, as at a gondola below a controlled summit.
// - LW-6 the systems (source): the order lift, lunch, home, only open lifts, the budgets, the family, no way back into the line.

using System;
using System.Collections.Generic;
using System.IO;
using SkiResortMod.Systems;

namespace LiftBatch
{
    public static class LineWaitTests
    {
        public static readonly List<string> Report = new List<string>();
        private static Func<bool, string, string, bool> s_Check;
        private const string Dir = "mod/SkiResortMod/Systems";
        private const uint Hour = SkiCustodyRules.HoldWindowFrames;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Lw1Clock();
            Lw2Patience();
            Lw3Soon();
            Lw4Morning();
            Lw5Transfer();
            Lw6Systems();
        }

        private static uint At(double hour) => 24_000_000u + (uint)(hour * Hour);

        private static uint From(double ready, double blocked, double now) =>
            LineWaitRules.WaitFrom(At(ready), At(blocked), LineWaitRules.OpenedAt(At(now), now, SkiDayRules.LiftsOpenHour));

        private static bool Near(uint a, uint b) => Math.Abs((long)a - b) <= 2;

        private static void Lw1Clock()
        {
            const string W = "linewait/LW-1";
            s_Check(Near(From(8.5, 5.0, 9.5), At(9.0)), W, "a line before the first chair counts from the opening");
            s_Check(Near(From(9.7, 5.0, 11.0), At(9.7)), W, "a later guest counts from its arrival");
            s_Check(Near(From(10.0, 14.0, 14.5), At(14.0)), W, "a line of a lift that closed at 14:00 counts from then");
            s_Check(!LineWaitRules.WaitedOut(At(8.9), From(7.0, 5.0, 8.9), LineWaitRules.PatienceFrames), W, "nobody leaves before the first chair");
            s_Check(!LineWaitRules.WaitedOut(At(9.99), From(7.0, 5.0, 9.99), LineWaitRules.PatienceFrames), W, "nobody leaves before 10:00");
            s_Check(LineWaitRules.WaitedOut(At(10.01), From(7.0, 5.0, 10.01), LineWaitRules.PatienceFrames), W, "an hour after the opening it is over");
            uint wrap = uint.MaxValue - 100u;
            s_Check(LineWaitRules.WaitFrom(wrap, 50u, wrap - 7u) == 50u && LineWaitRules.WaitedOut(unchecked(wrap + Hour), wrap, Hour), W, "wrap-safe");
        }

        private static void Lw2Patience()
        {
            const string W = "linewait/LW-2";
            var bins = new int[4];
            bool inRange = true;
            for (int i = 0; i < 4000; i++)
            {
                uint p = LineWaitRules.PatienceOf(1000 + i, 1, 812);
                inRange &= p >= Hour && p < Hour + LineWaitRules.SpreadFrames;
                bins[Math.Min(3, (int)((p - Hour) * 4 / LineWaitRules.SpreadFrames))]++;
            }
            s_Check(inRange, W, "the patience left one hour to one hour twenty");
            s_Check(Array.TrueForAll(bins, n => n > 850 && n < 1150), W, "the patience is not spread evenly: " + string.Join(" ", bins));
            s_Check(LineWaitRules.PatienceOf(77, -1, 812) == LineWaitRules.PatienceOf(77, -1, 812) &&
                    LineWaitRules.PatienceOf(77, -1, 812) != LineWaitRules.PatienceOf(77, -1, 813), W, "stable for a family in a day, new the next day");
        }

        private static void Lw3Soon()
        {
            const string W = "linewait/LW-3";
            uint now = At(10.2);
            s_Check(LineWaitRules.OpensSoon(At(10.8), now) && LineWaitRules.OpensSoon(now, now), W, "an opening within the hour keeps the line");
            s_Check(!LineWaitRules.OpensSoon(At(11.3), now), W, "an opening over an hour away keeps the line");
            s_Check(LineWaitRules.OpensSoon(At(10.1), now) && !LineWaitRules.OpensSoon(At(9.1), now), W, "an opening that just passed counts, an old one does not");
            s_Check(!LineWaitRules.OpensSoon(0u, now), W, "an unknown opening keeps the line");
        }

        /// <summary>A line at a lift with no other lift in reach, blocked from 05:00 and open at <paramref name="opens"/>: passes every 16
        /// frames, LinePassReleases a pass, as LeavesTheWait decides. Returns the guests still there at the opening.</summary>
        private static int Morning(double opens, int guests, out double first, out double last, out int burst)
        {
            var ready = new List<uint>();
            var check = new List<uint>();
            var key = new List<int>();
            for (int i = 0; i < guests; i++)
            {
                ready.Add(At(8.5 + 0.9 * i / guests));
                check.Add(0u);
                key.Add(5000 + 7 * i);
            }
            first = last = 0.0;
            burst = 0;
            for (uint now = At(8.5); now < At(opens); now += 16u)
            {
                double hour = (now - 24_000_000u) / (double)Hour;
                uint opened = LineWaitRules.OpenedAt(now, hour, SkiDayRules.LiftsOpenHour);
                int budget = SkiLiftDayRules.LinePassReleases, left = 0;
                for (int i = ready.Count - 1; i >= 0 && budget > 0; i--)
                {
                    if (!SkiLiftDayRules.AtOrAfter(now, ready[i]) || !SkiLiftDayRules.AtOrAfter(now, check[i]) ||
                        !LineWaitRules.WaitedOut(now, LineWaitRules.WaitFrom(ready[i], At(5.0), opened), LineWaitRules.PatienceOf(key[i], 1, 812)))
                        continue;
                    if (LineWaitRules.OpensSoon(At(opens), now))
                    {
                        check[i] = now + LineWaitRules.RecheckFrames;
                        continue;
                    }
                    budget--;
                    left++;
                    if (first == 0.0)
                        first = hour;
                    last = hour;
                    ready.RemoveAt(i);
                    check.RemoveAt(i);
                    key.RemoveAt(i);
                }
                burst = Math.Max(burst, left);
            }
            return ready.Count;
        }

        private static void Lw4Morning()
        {
            const string W = "linewait/LW-4";
            int soon = Morning(10.8, 40, out _, out _, out _);
            s_Check(soon == 40, W, $"the earliest control opening (10:48) keeps the line: {soon} of 40 stayed");
            int late = Morning(13.0, 40, out double first, out double last, out int burst);
            Report.Add($"a lift that opens at 13:00, 40 guests from 08:30: the first leaves at {first:0.00} h, the last at {last:0.00} h, at most {burst} in one pass");
            s_Check(late == 0 && first >= 10.0 && last <= 9.4 + 1.0 + 1.0 / 3.0 + 0.01, W, $"opens at 13:00: {late} still in line, first {first:0.00}, last {last:0.00}");
            s_Check(burst <= 3, W, $"{burst} guests left in one pass");
        }

        private static void Lw5Transfer()
        {
            const string W = "linewait/LW-5";
            var lg = new LiftGraph { Links = new[] { new List<LiftLink> { new LiftLink { Target = 1, DistanceM = 40f } }, new List<LiftLink>() } };
            var tops = new[] { new TopTally(), new TopTally { Runs = 3, Timed = 3, OpensAt = At(13.0) } };
            TopTally gondola = SkiRunGraphRules.TopReachOf(lg, 0, tops);
            s_Check(HazardRules.TopWaitsForOpening(gondola.Runs, gondola.Open, gondola.Timed, 0, false) && gondola.OpensAt == At(13.0), W,
                    "the gondola below a controlled summit waits, and its opening is the summit's");
            tops[0] = new TopTally { Runs = 1, Timed = 1, OpensAt = At(11.0) };
            s_Check(SkiRunGraphRules.TopReachOf(lg, 0, tops).OpensAt == At(11.0), W, "the first opening in reach counts");
            s_Check(SkiRunGraphRules.TopReachOf(lg, 0, tops).LitOpensAt == 0u, W, "a lit opening with no lit trail");
            tops[1].LitOpensAt = At(15.0);
            TopTally lit = SkiRunGraphRules.TopReachOf(lg, 0, tops);
            s_Check(lit.OpensAt == At(11.0) && lit.LitOpensAt == At(15.0), W, "the first lit opening is not kept beside the first of all");
            tops[0] = new TopTally();
            tops[1] = new TopTally { Runs = 3, Timed = 2, OpensAt = At(13.0) };
            s_Check(SkiRunGraphRules.TopReachOf(lg, 0, tops).OpensAt == 0u, W, "a top with a real closed trail gave an opening");
            s_Check(SkiRunGraphRules.EarlierOpening(0u, 5u) == 5u && SkiRunGraphRules.EarlierOpening(5u, 0u) == 5u &&
                    SkiRunGraphRules.EarlierOpening(uint.MaxValue - 3u, 4u) == uint.MaxValue - 3u, W, "the earlier opening, wrap-safe");
        }

        private static void Lw6Systems()
        {
            const string W = "linewait/LW-6";
            string day = Read("SkiRiderSystem.Day.cs"), wait = Read("SkiRiderSystem.WaitOut.cs"), door = Read("SkiRiderSystem.Door.cs");
            string party = Read("SkiRiderSystem.PartyLine.cs"), lunch = Read("SkiRiderSystem.Lunch.cs"), graph = Read("SkiCarrierSystem.Graph.cs");
            string pass = Body(day, "private void LinePassBudgeted(uint now)"), leaves = Body(wait, "private bool LeavesTheWait(Rider r, uint now)");
            s_Check(Order(pass, "Reroute(r, now);", "if (!closed && m_TopBlocked.Contains(r.Host) && LeavesTheWait(r, now))", "LineExit.Leave"), W,
                    "the line pass does not ask a waiting line after the close");
            s_Check(Order(leaves, "r.Patrol", "WaitedOut(r, p, now)", "m_VisBudget <= 0 || m_ReleaseBudget <= 0", "RerouteTarget(r, r.Host, true)",
                          "TryLunch(r, r.Host, false, r.Host, true)", "LineWaitRules.OpensSoon(", "NoteGaveUp(r, p);", "StartLeaving(r, now, r.Host);",
                          "PartyFollowsHome(r, now);"), W, "the order: wait over, budget, open lift, lunch, near opening, home with the family");
            s_Check(Body(party, "private Entity RerouteTarget(Rider r, Entity from, bool openOnly)").Contains("openOnly ? NearestLift(near, from, false)"), W,
                    "the way out of a wait can lead to another waiting lift");
            s_Check(Body(day, "private OutingSkip TakeSoloNow(").Contains("EntryLiftOf(lodge, citizen)") &&
                    Body(door, "private bool WatchToDoor(").Contains("EntryLiftOf(lodge, citizen)") &&
                    Body(wait, "private Entity EntryLiftOf(").Contains("m_WaitGaveUp.Contains(citizen)"), W,
                    "a guest that gave up walks from its lodge back into the same line");
            s_Check(Body(lunch, "private bool TryLunchCore(").Contains("int hungry = waited ? minute"), W, "a guest that waited is not hungry now");
            s_Check(Order(Body(graph, "private void PublishTopBlocked()"), "reach.OpensAt", "SetTopOpensAt(m_TopOpensAtScratch, "), W, "the opening is not published");
            s_Check(day.Contains("ForgetWaits();") && day.Contains("rerouted{WaitText()}") && day.Contains("sb.Append(WaitText());"), W, "not cleared at a load, or not logged");
        }

        private static string Read(string file) => File.ReadAllText(Path.Combine(Dir, file)).Replace("\r\n", "\n");

        private static string Body(string text, string signature)
        {
            int a = text.IndexOf(signature, StringComparison.Ordinal);
            if (a < 0)
                return "";
            int b = text.IndexOf("\n        }\n", a, StringComparison.Ordinal), c = text.IndexOf("\n\n", a, StringComparison.Ordinal);
            return b > a ? text.Substring(a, b - a) : text.Substring(a, Math.Max(0, c - a));
        }

        private static bool Order(string text, params string[] parts)
        {
            int at = 0;
            foreach (string p in parts)
            {
                at = text.IndexOf(p, at, StringComparison.Ordinal);
                if (at < 0)
                    return false;
                at += p.Length;
            }
            return true;
        }
    }
}
