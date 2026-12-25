// LiftSpreadTests - the lift spread of r62 (SkiLiftSpreadRules.cs, RunGraph.NearBases). Where-tags `spread/...`.
// The synthetic resort (plan m, y up):
//   A  the lodge's lift: base (0, 0), top (0, 1000). Its top offers R0 (green, ends 50 m from A only) and R1 (blue, ends in the base area:
//      50 m from A, 85 m from B, and on the start of the green connector R7 toward C).
//   B  shares the base area: base (120, 0), top (300, 900). R2 (green) ends there (28 m from B, 102 m from A); R3 (blue) runs to C.
//   C  reachable only by skiing: base (700, -300), top (900, 600). R4 (green) home, R5 (black) back near A, R8 (blue) back near B.
//   D  unreachable: base (3000, 0), its own loop R6; no lodge within 1500 m, no run from another lift ends near it.
//   E  unreachable: base (-2000, 0), no run at all.
//   The lodge at (-60, 40): A is 72 m away, B 186 m (114 m farther: inside EntryExtraM).
// - LS-1 weights: LineFactor (1 empty, 0.5 at a wait as long as the ride, the floor), LiftFactor's products, OptionWeight (a chain the band
//        does not fit weighs 0), EntryWeight (1 next door, 0.5 at 150 m, 0 past it), Pick (proportional, deterministic, -1 with no weight).
// - LS-2 the graph: NearBases (the LiftBase exit's lift first, then the base area), LeadLift, Reachable unchanged by default.
// - LS-3 feed: A by a lodge, B and C by skiing, D only from unfed lifts, E no way in. LS-3Q: a lodge no guest came to yet. LS-3O: a lift out of service. LS-3R: a lift with riders. LS-3S: a lift fed only through a branch (a Split).
// - LS-4 a day on main (lodge -> nearest lift, lap the nearest base): every ride on A.
// - LS-5 a day with the hill rules (r62 at the tops and the run ends): riders reach B and C, D and E stay empty, skiers ride more than one
//        lift and move between lifts; greens keep to green runs and never reach C (no green way there).
// - LS-6 a day with the hill rules and the entry spread: the lodge also feeds B; greens then lap A and B.
// - LS-7 determinism: the same day twice gives the same picks (checksum).
// - LS-8 lines and the favorite: a long line at B halves its share at R1's end; a skier that rode A and B laps the lift it just rode
//        about 1.5 / 2.5 of the time at a two-lift base area.
// - LS-P the decision cost (pure part: options, weights and the draw), us per decision.
// - LS-SRC source pins: DecideOwn asks TrySpread before the lap; OnTopHandoff notes the ride and weighs the lift factor; the intercept
//          walks to EntryLift's pick.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace LiftBatch
{
    public static class LiftSpreadTests
    {
        public static readonly List<string> Report = new List<string>();
        private static Func<bool, string, string, bool> s_Check;

        private const int A = 0, B = 1, C = 2, D = 3, E = 4, NL = 5;
        private static readonly string[] Names = { "A", "B", "C", "D", "E" };
        private static readonly float2 Lodge = new float2(-60f, 40f);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Report.Clear();
            Ls1Weights();
            Ls2Graph();
            Ls3Feed();
            Ls4to7Days();
            Ls8LinesAndFavorite();
            LsPerf();
            LsSource();
            s_Check = null;
        }

        // ---------------------------------------------------------------- the resort

        private sealed class Resort
        {
            public List<GraphRun> Runs;
            public List<GraphLift> Lifts;
            public RunGraph G;
            public LiftGraph Lg;
            public List<List<int>> TopRuns;
        }

        private static GraphRun R(float ax, float az, float bx, float bz, float endY, sbyte band, int group) =>
            new GraphRun { Shape = TrailRules.Line(new float2(ax, az), new float2(bx, bz), 30f), EndY = endY, Band = band, Group = group };

        private static GraphLift L(float bx, float bz, float by, float tx, float tz, float ty) =>
            new GraphLift { Base = new float2(bx, bz), BaseY = by, Top = new float2(tx, tz), TopY = ty };

        private static Resort Build()
        {
            var runs = new List<GraphRun>
            {
                R(0, 980, -40, -30, 1000, 1, 100),     // R0 A home (green)
                R(20, 980, 40, -30, 1000, 2, 101),     // R1 A to the base area (blue): A 50 m, B 85 m, on R7's start
                R(300, 880, 100, -20, 1000, 1, 102),   // R2 B home (green): B 28 m, A 102 m
                R(320, 880, 690, -280, 905, 2, 103),   // R3 B to C (blue)
                R(900, 580, 720, -320, 905, 1, 104),   // R4 C home (green)
                R(880, 600, -30, -50, 1000, 3, 105),   // R5 C back to A (black)
                R(3000, 780, 3000, -30, 1000, 1, 106), // R6 D's own loop (green)
                R(40, -40, 690, -310, 905, 1, 107),    // R7 the green connector from the base area to C
                R(920, 600, 130, -30, 1000, 2, 108),   // R8 C back to the base area (blue): B 32 m, A 133 m
            };
            var lifts = new List<GraphLift>
            {
                L(0, 0, 1000, 0, 1000, 1400),
                L(120, 0, 1000, 300, 900, 1350),
                L(700, -300, 900, 900, 600, 1300),
                L(3000, 0, 1000, 3000, 800, 1300),
                L(-2000, 0, 1000, -2000, 800, 1300),
            };
            RunGraph g = SkiRunGraphRules.Build(runs, lifts);
            var tops = new List<List<int>>();
            for (int l = 0; l < lifts.Count; l++)
            {
                var t = new List<int>();
                for (int r = 0; r < runs.Count; r++)
                    if (math.distance(runs[r].Shape.Pos[0], lifts[l].Top) <= SkiCarrierRules.GlideMaxM)
                        t.Add(r);
                tops.Add(t);
            }
            return new Resort { Runs = runs, Lifts = lifts, G = g, Lg = SkiRunGraphRules.BuildLifts(lifts, tops, g, runs), TopRuns = tops };
        }

        // ---------------------------------------------------------------- LS-1

        private static void Ls1Weights()
        {
            const string W = "spread/LS-1";
            s_Check(SkiLiftSpreadRules.LineFactor(0f, 300f) == 1f, W, "an empty line weighs 1");
            s_Check(math.abs(SkiLiftSpreadRules.LineFactor(300f, 300f) - 0.5f) < 1e-5f, W, "a wait as long as the ride halves it");
            s_Check(math.abs(SkiLiftSpreadRules.LineFactor(30f, 10f) - 0.8f) < 1e-5f, W, "a short ride's knee is LineKneeMinS");
            s_Check(SkiLiftSpreadRules.LineFactor(1e6f, 300f) == SkiLiftSpreadRules.LineFloor, W, "the floor");
            float f = SkiLiftSpreadRules.LiftFactor(0f, 300f, false, false, true);
            s_Check(f == SkiLiftSpreadRules.ExploreBonus, W, "a lift not ridden today: the explore bonus");
            s_Check(SkiLiftSpreadRules.LiftFactor(0f, 300f, true, true, true) == SkiLiftSpreadRules.StayBonus, W, "the lift just ridden: the stay bonus");
            s_Check(SkiLiftSpreadRules.LiftFactor(0f, 300f, true, false, false) == SkiLiftSpreadRules.ClosedShare, W, "a closed lift: the closed share");
            s_Check(SkiLiftSpreadRules.OptionWeight(SpreadKind.Chain, SkiCarrierRules.TierGreen, 2, 1f) == 0f, W, "a green skier never takes a blue connector");
            s_Check(SkiLiftSpreadRules.OptionWeight(SpreadKind.Chain, SkiCarrierRules.TierGreen, 1, 2f) == SkiLiftSpreadRules.ChainShare * 2f, W, "a green connector");
            s_Check(SkiLiftSpreadRules.OptionWeight(SpreadKind.Base, SkiCarrierRules.TierGreen, 4, 2f) == 2f, W, "a lead-out has no band");
            s_Check(SkiLiftSpreadRules.EntryWeight(0f, 0f) == 1f, W, "the nearest lift with an empty line weighs 1");
            s_Check(math.abs(SkiLiftSpreadRules.EntryWeight(SkiLiftSpreadRules.EntryExtraM, 0f) - 0.5f) < 1e-4f, W, "150 m farther halves it");
            s_Check(SkiLiftSpreadRules.EntryWeight(SkiLiftSpreadRules.EntryExtraM + 1f, 0f) == 0f, W, "past the bound: 0");
            s_Check(math.abs(SkiLiftSpreadRules.EntryKneeS - 89.82f) < 0.05f, W, "the entry knee is 150 m at the walk speed (90 s)");
            var w = new List<float> { 1f, 3f };
            int hits = 0;
            const int N = 100000;
            for (uint s = 0; s < N; s++)
                if (SkiLiftSpreadRules.Pick(w, 2, math.hash(new uint2(s, 7u))) == 1)
                    hits++;
            s_Check(math.abs(hits / (float)N - 0.75f) < 0.01f, W, $"Pick is proportional ({hits / (float)N:0.000} for 0.75)");
            s_Check(SkiLiftSpreadRules.Pick(w, 2, 12345u) == SkiLiftSpreadRules.Pick(w, 2, 12345u), W, "Pick is deterministic");
            s_Check(SkiLiftSpreadRules.Pick(new List<float> { 0f, 0f }, 2, 1u) == -1, W, "no weight: -1");
            s_Check(SkiLiftSpreadRules.DayOf(SkiLiftSpreadRules.DayFrames * 3 + 5) == 3, W, "the day stamp");
            // r65: the spread day is the calendar day (SkiDayRules.DayKey), so it rolls at midnight, not mid-morning of the next frame day
            s_Check(SkiLiftSpreadRules.DayStamp(2, 0.0f, 12) == 24u && SkiLiftSpreadRules.DayStamp(2, 0.08f, 12) == 24u, W, "one day stamp from midnight to the next midnight");
            s_Check(SkiLiftSpreadRules.DayStamp(2, 1f / 12f + 0.001f, 12) == 25u && SkiLiftSpreadRules.DayStamp(3, 0f, 12) == 36u, W, "the next date and the next year roll it");
            // MoveInTime: the lap budget plus the longer walk home must fit before the deadline (no home margin, SkiCarrierRules.LapFits)
            const uint lapF = 20000u, now = 1000000u;
            uint walk300 = SkiLiftDayRules.WalkFrames(300f);
            uint need = lapF + walk300;
            s_Check(SkiLiftSpreadRules.MoveInTime(now, now + need, true, lapF, 300f), W, "a move that just fits its walk home");
            s_Check(!SkiLiftSpreadRules.MoveInTime(now, now + need - 1, true, lapF, 300f), W, "one frame short: no move");
            s_Check(SkiLiftSpreadRules.MoveInTime(now, now + need - 1, true, lapF, 0f), W, "the same lap with no longer walk home fits");
            s_Check(!SkiLiftSpreadRules.MoveInTime(now, now + 10u * need, false, lapF, 0f), W, "no deadline: no move (S1a: home)");
            s_Check(walk300 > 10000u && walk300 < 11000u, W, "300 m of hidden walk is about one game hour (10,923 frames)");
        }

        // ---------------------------------------------------------------- LS-2

        private static void Ls2Graph()
        {
            const string W = "spread/LS-2";
            Resort rs = Build();
            RunGraph g = rs.G;
            s_Check(g.NearBases[0].Count == 1 && g.NearBases[0][0] == A, W, "R0's end reaches A only");
            s_Check(g.NearBases[1].Count == 2 && g.NearBases[1][0] == A && g.NearBases[1][1] == B, W, "R1's end: A first (the LiftBase exit), then B");
            s_Check(g.NearBases[2].Count == 2 && g.NearBases[2][0] == B && g.NearBases[2][1] == A, W, "R2's end: B, then A");
            s_Check(g.First(1, RunExitKind.LiftBase).Target == A, W, "R1's LiftBase exit stays the nearest (A)");
            RunExit chain = g.First(1, RunExitKind.Run);
            s_Check(chain.Kind == RunExitKind.Run && chain.Target == 7, W, "R1's end joins the connector R7");
            s_Check(SkiLiftSpreadRules.LeadLift(g, 1) == A && SkiLiftSpreadRules.LeadLift(g, 7) == C && SkiLiftSpreadRules.LeadLift(g, 3) == C, W, "lead lifts");
            s_Check(rs.TopRuns[A].Count == 2 && rs.TopRuns[B].Count == 2 && rs.TopRuns[C].Count == 3 && rs.TopRuns[E].Count == 0, W, "top runs");
            RunGraph open = SkiRunGraphRules.WithOpen(SkiRunGraphRules.BuildGeometry(rs.Runs, rs.Lifts), rs.Runs);
            s_Check(open.NearBases != null && open.NearBases[1].Count == 2, W, "WithOpen keeps the geometry's NearBases");
            // A's top with one run into the base area (A nearest, B in reach): the S1b closure feeds only A, the near-base closure both
            var pairRuns = new List<GraphRun> { R(20, 980, 40, -30, 1000, 2, 101) };
            var pair = new List<GraphLift> { rs.Lifts[A], rs.Lifts[B] };
            RunGraph pg = SkiRunGraphRules.Build(pairRuns, pair);
            LiftGraph plg = SkiRunGraphRules.BuildLifts(pair, new List<List<int>> { new List<int> { 0 }, new List<int>() }, pg, pairRuns);
            SkiRunGraphRules.Reachable(pg, plg, new List<bool> { true, false }, out bool[] plain);
            SkiRunGraphRules.Reachable(pg, plg, new List<bool> { true, false }, out bool[] withNear, nearBases: true);
            s_Check(plain[0] && !plain[1], W, "Reachable by default: the S1b closure (B is never the nearest base)");
            s_Check(withNear[0] && withNear[1], W, "Reachable with nearBases: B of the base area is fed");
        }

        // ---------------------------------------------------------------- LS-3

        private static void Ls3Feed()
        {
            const string W = "spread/LS-3";
            Resort rs = Build();
            LiftFeed[] f = SkiLiftSpreadRules.Feed(rs.G, rs.Lg, new List<bool> { true, false, false, false, false });
            s_Check(f[A] == LiftFeed.Lodge, W, "A: a lodge");
            s_Check(f[B] == LiftFeed.Skiing && f[C] == LiftFeed.Skiing, W, "B (the base area) and C (by R1 -> R7, R3) by skiing");
            s_Check(f[D] == LiftFeed.NoWayIn, W, "D: only its own loop reaches its base (an island: NoWayIn)");
            s_Check(f[E] == LiftFeed.NoWayIn, W, "E: no run and no transfer reaches it");
            s_Check(SkiLiftSpreadRules.WhyText(LiftFeed.NoWayIn).Length > 0 && SkiLiftSpreadRules.WhyText(LiftFeed.OnlyFromUnfed) !=
                    SkiLiftSpreadRules.WhyText(LiftFeed.NoWayIn), W, "the reasons read apart");
            // no lodge at all: B and C are reached from other (unfed) lifts; the islands D and E have no way in
            LiftFeed[] none = SkiLiftSpreadRules.Feed(rs.G, rs.Lg, new List<bool> { false, false, false, false, false });
            s_Check(none[B] == LiftFeed.OnlyFromUnfed && none[C] == LiftFeed.OnlyFromUnfed, W, $"no lodge: B {none[B]}, C {none[C]} (reached from unfed lifts)");
            s_Check(none[D] == LiftFeed.NoWayIn && none[E] == LiftFeed.NoWayIn, W, $"no lodge: D {none[D]}, E {none[E]} (islands)");
            Report.Add($"LS-3 feed: {string.Join(", ", Array.ConvertAll(new[] { A, B, C, D, E }, l => Names[l] + " " + f[l]))}");
            Ls3Split();
            Ls3LodgeText();
            Ls3Layout();
            Ls3Quiet();
            Ls3OutOfService();
            Ls3Ridden();
        }

        /// <summary>LS-3R: a lift with a rider today never reads as unreached; the riders of the day before count until the first lift hour is
        /// over.</summary>
        private static void Ls3Ridden()
        {
            const string W = "spread/LS-3R";
            const double Noon = 12.0, Midnight = 0.0, End = SkiLiftSpreadRules.RiddenUntilHour;
            foreach (LiftFeed no in new[] { LiftFeed.NoWayIn, LiftFeed.OnlyFromUnfed })
            {
                s_Check(SkiLiftSpreadRules.FeedShown(no, true, false, Noon) == LiftFeed.Unknown, W, $"{no}: a rider today");
                s_Check(SkiLiftSpreadRules.FeedShown(no, false, false, Noon) == no && SkiLiftSpreadRules.FeedShown(no, false, false, Midnight) == no, W, $"{no}: no rider, it reports");
                s_Check(SkiLiftSpreadRules.FeedShown(no, false, true, Midnight) == LiftFeed.Unknown &&
                        SkiLiftSpreadRules.FeedShown(no, false, true, SkiDayRules.LiftsOpenHour) == LiftFeed.Unknown, W, $"{no}: after midnight the day before counts");
                s_Check(SkiLiftSpreadRules.FeedShown(no, false, true, End) == no && SkiLiftSpreadRules.FeedShown(no, true, true, End) == LiftFeed.Unknown, W,
                        $"{no}: from the end of the first lift hour only today counts");
            }
            foreach (LiftFeed f in new[] { LiftFeed.Unknown, LiftFeed.Lodge, LiftFeed.Skiing })
                s_Check(SkiLiftSpreadRules.FeedShown(f, true, true, Noon) == f && SkiLiftSpreadRules.FeedShown(f, false, false, Noon) == f, W, $"{f}: as it is");
            string src = System.IO.File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiCarrierSystem.Spread.cs"));
            s_Check(src.Contains("FeedShown(f, m_LiftDay.ContainsKey(baseStation), m_RiddenYesterday.Contains(baseStation), hour)") &&
                    src.Contains("day == m_SpreadDay + 1u"), W, "FeedOf asks it with the day's rides and the day before's");
        }

        /// <summary>LS-3Q: a standing lodge feeds its lift before the first guest. D is the lift of a second ski area with its lodge 100 m away, C a
        /// second base of the first area with its own lodge and no trail to it. Guests came to A's lodge only.</summary>
        private static void Ls3Quiet()
        {
            const string W = "spread/LS-3Q";
            Resort rs = Build();
            var ofA = new List<float2> { Lodge };
            var all = new List<float2> { Lodge, new float2(3000f, -100f) };
            LiftFeed[] before = SkiLiftSpreadRules.Feed(rs.G, rs.Lg, SkiLiftSpreadRules.LodgeFedByLayout(ofA, rs.Lifts, null, null));
            LiftFeed[] after = SkiLiftSpreadRules.Feed(rs.G, rs.Lg, SkiLiftSpreadRules.LodgeFedByLayout(all, rs.Lifts, null, null));
            s_Check(before[D] == LiftFeed.NoWayIn, W, $"without its lodge D has no way in ({before[D]})");
            s_Check(after[D] == LiftFeed.Lodge, W, $"two areas: the quiet lodge at D feeds it ({after[D]})");
            s_Check(after[E] == LiftFeed.NoWayIn, W, $"a lift with no lodge and no trail still reports ({after[E]})");
            for (int l = 0; l <= C; l++)
                s_Check(after[l] == before[l], W, $"{Names[l]}: the first area reads as before ({after[l]})");
            var noRuns = new List<GraphRun>();
            var noTops = new List<List<int>>();
            for (int l = 0; l < NL; l++)
                noTops.Add(new List<int>());
            RunGraph g = SkiRunGraphRules.Build(noRuns, rs.Lifts);
            LiftGraph lg = SkiRunGraphRules.BuildLifts(rs.Lifts, noTops, g, noRuns);
            LiftFeed[] one = SkiLiftSpreadRules.Feed(g, lg, SkiLiftSpreadRules.LodgeFedByLayout(ofA, rs.Lifts, null, null));
            LiftFeed[] two = SkiLiftSpreadRules.Feed(g, lg, SkiLiftSpreadRules.LodgeFedByLayout(new List<float2> { Lodge, new float2(760f, -300f) }, rs.Lifts, null, null));
            s_Check(one[C] == LiftFeed.NoWayIn && two[C] == LiftFeed.Lodge, W, $"second base: C {one[C]} without its lodge, {two[C]} with it");

            s_Check(SkiLiftSpreadRules.TakesArrivals(true, false, false, true, true, false) && SkiLiftSpreadRules.TakesArrivals(true, false, false, true, false, true), W,
                    "a lodge at a road counts, also while the resort keeps it closed");
            s_Check(!SkiLiftSpreadRules.TakesArrivals(false, false, false, true, true, false) && !SkiLiftSpreadRules.TakesArrivals(true, true, false, true, true, false) &&
                    !SkiLiftSpreadRules.TakesArrivals(true, false, true, true, true, false) && !SkiLiftSpreadRules.TakesArrivals(true, false, false, false, true, false) &&
                    !SkiLiftSpreadRules.TakesArrivals(true, false, false, true, false, false), W,
                    "no road, merged, destroyed, too far from the slopes or switched off by the player: no");
            s_Check(SkiLiftSpreadRules.ReadLodgesAgain(false, 1, 1, 5, 5) && SkiLiftSpreadRules.ReadLodgesAgain(true, 2, 1, 5, 5) &&
                    SkiLiftSpreadRules.ReadLodgesAgain(true, 1, 1, 6, 5) && !SkiLiftSpreadRules.ReadLodgesAgain(true, 1, 1, 5, 5), W,
                    "the lodges are read once a load, at a new set and after every recompute (a moved lodge, a road cut at a closed one)");
            string src = System.IO.File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiCarrierSystem.Spread.cs"));
            s_Check(src.Contains("LodgeFedByLayout(m_StandingLodges, m_GraphLifts, m_GraphLiftShuttle, m_LiftsOut), m_LiftsOut)") && src.Contains("LayoutFeed();") &&
                    src.Contains("if (!m_StandingRead)"), W, "the layout reads the lodges as they stand, never the ones seen this load, and waits for them");
            s_Check(src.Contains("ReadLodgesAgain(m_StandingRead, set, m_StandingSetRev, recompute, m_StandingRecompute)") && src.Contains("!lodgesMoved && !liftsMoved"), W,
                    "the feed follows the recomputes and the lifts out of service");
        }

        /// <summary>LS-3O: guests walk past a lift the player closed or one without power. The lodge has lift 0 at 60 m, lift 1 at 400 m, lift 2 at
        /// 500 m and lift 3 out of reach.</summary>
        private static void Ls3OutOfService()
        {
            const string W = "spread/LS-3O";
            var lifts = new List<GraphLift>
            {
                L(60, 0, 1000, 0, 1000, 1400), L(400, 0, 1000, 400, 1000, 1400), L(-500, 0, 1000, -500, 1000, 1400), L(1700, 0, 1000, 1700, 1000, 1400),
            };
            var lodge = new List<float2> { float2.zero };
            string Fed(IReadOnlyList<bool> stops)
            {
                bool[] fed = SkiLiftSpreadRules.LodgeFedByLayout(lodge, lifts, null, stops);
                return string.Concat(Array.ConvertAll(fed, x => x ? "1" : "0"));
            }
            s_Check(Fed(null) == "1000" && Fed(new List<bool> { false, false, false, false }) == "1000", W, $"every lift in service: the nearest only ({Fed(null)})");
            s_Check(Fed(new List<bool> { true, false, false, false }) == "1110", W, "the nearest is closed: the next one and the one 100 m farther are fed, the closed one keeps its place");
            s_Check(Fed(new List<bool> { false, true, true, false }) == "1000", W, "a farther one is closed: nothing changes");
            s_Check(Fed(new List<bool> { true, true, true, false }) == "1000", W, "all in reach are closed: the nearest counts, the one out of reach never");
            s_Check(Fed(new List<bool> { true }) == "1110", W, "a short list: the rest is in service");
            // A stands at the lodge; B, out of the lodge's reach, is above A: A's trail ends at its base
            var hill = new List<GraphLift> { L(0, 0, 1000, 0, 1000, 1400), L(1700, 0, 1010, 1700, 1000, 1400) };
            var down = new List<GraphRun> { R(0, 990, 1700, 20, 1012, 1, 0), R(1700, 990, 1700, 20, 1012, 1, 1) };
            RunGraph hg = SkiRunGraphRules.Build(down, hill);
            LiftGraph hl = SkiRunGraphRules.BuildLifts(hill, new List<List<int>> { new List<int> { 0 }, new List<int> { 1 } }, hg, down);
            LiftFeed[] Feeds(IReadOnlyList<bool> stops) => SkiLiftSpreadRules.Feed(hg, hl, SkiLiftSpreadRules.LodgeFedByLayout(lodge, hill, null, stops), stops);
            LiftFeed[] runs = Feeds(null), shut = Feeds(new List<bool> { true, false }), upper = Feeds(new List<bool> { false, true });
            s_Check(runs[0] == LiftFeed.Lodge && runs[1] == LiftFeed.Skiing, W, $"both run: the lodge feeds A and A feeds B ({runs[0]}, {runs[1]})");
            s_Check(shut[0] == LiftFeed.Lodge && shut[1] == LiftFeed.OnlyFromUnfed, W, $"A is closed: nobody comes to B ({shut[0]}, {shut[1]})");
            s_Check(upper[0] == LiftFeed.Lodge && upper[1] == LiftFeed.Skiing, W, $"B is closed: skiers still reach its base ({upper[0]}, {upper[1]})");
            string riders = System.IO.File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiRiderSystem.Day.cs"));
            s_Check(riders.Contains("IsPlayerClosed(baseStation) || IsPlayerClosed(top) || (m_Charge != null && top != Entity.Null && m_Charge.IsNoPowerHeld(baseStation, top))"), W,
                    "out of service: the player or the power, not the snow, the night or the season");
        }

        /// <summary>LS-3L: the hub's "no skiers reach it" is a fault of the layout, never of the snow. With every way to C closed today's feed
        /// has no way in, the feed with every run open (SkiCarrierSystem.LayoutFeed: WithOpen everyRunOpen, each top's whole reach) still
        /// reaches it; the island D stays a fault in both. The lodge side: a base the lodge would feed once its lift opens.</summary>
        private static void Ls3Layout()
        {
            const string W = "spread/LS-3L";
            Resort rs = Build();
            foreach (int r in new[] { 0, 1, 2, 3, 7 })
                rs.Runs[r].Open = false;
            RunGraph geo = SkiRunGraphRules.BuildGeometry(rs.Runs, rs.Lifts);
            var openTops = new List<List<int>>();
            foreach (List<int> t in rs.TopRuns)
                openTops.Add(t.FindAll(r => rs.Runs[r].Open));
            var lodge = new List<bool> { true, false, false, false, false };
            RunGraph now = SkiRunGraphRules.WithOpen(geo, rs.Runs);
            LiftFeed[] today = SkiLiftSpreadRules.Feed(now, SkiRunGraphRules.BuildLifts(rs.Lifts, openTops, now, rs.Runs), lodge);
            RunGraph all = SkiRunGraphRules.WithOpen(geo, rs.Runs, everyRunOpen: true);
            LiftFeed[] layout = SkiLiftSpreadRules.Feed(all, SkiRunGraphRules.BuildLifts(rs.Lifts, rs.TopRuns, all, rs.Runs), lodge);
            s_Check(today[C] != LiftFeed.Skiing && today[C] != LiftFeed.Lodge, W, $"the closed trails do not cut C off today ({today[C]})");
            s_Check(layout[B] == LiftFeed.Skiing && layout[C] == LiftFeed.Skiing, W, $"a snow closure reads as a layout fault: B {layout[B]}, C {layout[C]}");
            s_Check(layout[D] == LiftFeed.NoWayIn && layout[E] == LiftFeed.NoWayIn, W, $"a real island is quiet: D {layout[D]}, E {layout[E]}");
            var spots = new List<float2> { new float2(-60f, 0f) };
            bool[] fed = SkiLiftSpreadRules.LodgeFedByLayout(spots, rs.Lifts, null, null);
            s_Check(fed[A] && fed[B] && !fed[C] && !fed[D] && !fed[E], W, "the lodge's nearest base and the one 120 m farther");
            s_Check(!Array.Exists(SkiLiftSpreadRules.LodgeFedByLayout(new List<float2> { new float2(0f, -9000f) }, rs.Lifts, null, null), x => x), W,
                    "a lodge past the walk feeds nothing");
        }

        /// <summary>LS-3S: a lift whose only way in is a trail that starts on another trail (a Split exit): A's top offers H only, the
        /// branch starts beside H's middle and ends at C's base. C is reached by skiing; 1 m past the corridor rule it has no way in.</summary>
        private static void Ls3Split()
        {
            const string W = "spread/LS-3S";
            foreach (float off in new[] { 55f, 56f })
            {
                var runs = new List<GraphRun>
                {
                    R(0, 990, 0, 20, 1000, 1, 100),        // H: A's top to A's base
                    R(off, 500, 700, -300, 905, 2, 101),   // the branch: beside H's middle to C's base
                };
                var lifts = new List<GraphLift> { L(0, 0, 1000, 0, 1000, 1400), L(720, -320, 900, 900, 600, 1300) };
                RunGraph g = SkiRunGraphRules.Build(runs, lifts);
                LiftGraph lg = SkiRunGraphRules.BuildLifts(lifts, new List<List<int>> { new List<int> { 0 }, new List<int>() }, g, runs);
                LiftFeed[] f = SkiLiftSpreadRules.Feed(g, lg, new List<bool> { true, false });
                if (off < 55.5f)
                    s_Check(f[0] == LiftFeed.Lodge && f[1] == LiftFeed.Skiing && g.Splits == 1, W, $"C through the branch: {f[1]} ({g.Splits} splits)");
                else
                    s_Check(f[1] == LiftFeed.NoWayIn && g.Splits == 0, W, $"1 m past the corridor rule: C {f[1]}");
            }
        }

        /// <summary>LS-3L: the "Skiers [lifts]" lodge phrase and its compare key (a distance wobble does not rewrite the line).</summary>
        private static void Ls3LodgeText()
        {
            const string W = "spread/LS-3L";
            float reach = SkiLiftDayRules.LiftReachM;
            string far812 = SkiLiftSpreadRules.LodgeText(reach + 662f, true);
            s_Check(far812.Contains($"{reach + 662f:F0} m away") && far812.Contains("past the"), W, "a far lodge names its distance and the walk: " + far812);
            s_Check(SkiLiftSpreadRules.LodgeText(reach + 662f, false) == SkiLiftSpreadRules.LodgeText(reach + 665.4f, false), W,
                    "the key of two far distances is the same");
            s_Check(SkiLiftSpreadRules.LodgeText(reach + 662f, true) != SkiLiftSpreadRules.LodgeText(reach + 665.4f, true), W,
                    "the written line keeps the distance");
            s_Check(SkiLiftSpreadRules.LodgeText(reach - 20f, false) == SkiLiftSpreadRules.LodgeText(reach - 60f, false) &&
                    SkiLiftSpreadRules.LodgeText(reach - 20f, true).Contains("feeds a nearer lift"), W, "the key of two near distances is the same");
            s_Check(SkiLiftSpreadRules.LodgeText(reach + 1f, false) != SkiLiftSpreadRules.LodgeText(reach - 1f, false), W,
                    "past the walk or not: the key changes (the reason changed)");
            s_Check(SkiLiftSpreadRules.LodgeText(null, false) == SkiLiftSpreadRules.LodgeText(null, true) &&
                    SkiLiftSpreadRules.LodgeText(null, true).Contains("no lodge stands"), W, "no lodge: one text, key and line alike");
            string src = System.IO.File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiCarrierSystem.Spread.cs"));
            s_Check(src.Contains("if (key == m_FeedKey)") && src.Contains("LodgeText(nearest, false)"), W,
                    "MaybeLogLiftFeed compares the key without the distances");
        }

        // ---------------------------------------------------------------- LS-4..LS-7: a day

        private enum Policy { Main, Hill, Full }

        private sealed class Day
        {
            public int[] Rides = new int[NL], Skiers = new int[NL], Entries = new int[NL];
            public int Moves, GreenOverBand, GreenOnC, Riders, Chains, BaseMoves;
            public double LiftsPerSkier;
            public ulong Checksum = 14695981039346656037UL;
            public void Mix(int v) => Checksum = (Checksum ^ (uint)v) * 1099511628211UL;
        }

        private const int Skiers = 400, Rounds = 8, Seats = 3;
        private const float Speed = 2.5f, Spacing = 12f;

        private static Day Simulate(Resort rs, Policy p)
        {
            var day = new Day();
            RunGraph g = rs.G;
            var cur = new int[Skiers];
            var mask = new int[Skiers];
            var last = new int[Skiers];
            var lastRun = new int[Skiers];
            var hash = new uint[Skiers];
            var skill = new int[Skiers];
            var ride = new float[NL];
            for (int l = 0; l < NL; l++)
                ride[l] = math.distance(new float3(rs.Lifts[l].Base.x, rs.Lifts[l].BaseY, rs.Lifts[l].Base.y),
                                        new float3(rs.Lifts[l].Top.x, rs.Lifts[l].TopY, rs.Lifts[l].Top.y)) / Speed;
            // the lodge's entry set: the nearest lift and the lifts at most EntryExtraM farther, within LiftReachM
            int nearest = 0;
            for (int l = 1; l < NL; l++)
                if (math.distance(rs.Lifts[l].Base, Lodge) < math.distance(rs.Lifts[nearest].Base, Lodge))
                    nearest = l;
            float dn = math.distance(rs.Lifts[nearest].Base, Lodge);
            var entry = new List<int>();
            var extra = new List<float>();
            for (int l = 0; l < NL; l++)
            {
                float d = math.distance(rs.Lifts[l].Base, Lodge);
                if (d <= SkiLiftDayRules.LiftReachM && d - dn <= SkiLiftSpreadRules.EntryExtraM)
                {
                    entry.Add(l);
                    extra.Add(d - dn);
                }
            }
            var entryLine = new int[NL];
            var ew = new List<float>();
            for (int i = 0; i < Skiers; i++)
            {
                hash[i] = SkiCarrierRules.SkierHash((ushort)(i * 7919), (short)(i % 300));
                skill[i] = SkiAbilityRules.StartSkill(hash[i], SkiAbilityRules.AgeAdult);
                last[i] = lastRun[i] = -1;
                int at = nearest;
                if (p == Policy.Full)
                {
                    ew.Clear();
                    for (int k = 0; k < entry.Count; k++)
                        ew.Add(SkiLiftSpreadRules.EntryWeight(extra[k], SkiCarrierRules.LineWaitS(entryLine[entry[k]], Seats, Speed, Spacing)));
                    at = entry[SkiLiftSpreadRules.Pick(ew, ew.Count, SkiAbilityRules.PickSeed(hash[i], 0u, 0x45u))];
                }
                entryLine[at]++;
                day.Entries[at]++;
                cur[i] = at;
            }
            var line = new int[NL];
            var bands = new List<sbyte>();
            var reach = new List<bool>();
            var weights = new List<float>();
            var none = new List<sbyte>();
            var noneB = new List<bool>();
            var opt = new List<float>();
            var optLift = new List<int>();
            for (int round = 0; round < Rounds; round++)
            {
                Array.Clear(line, 0, NL);
                for (int i = 0; i < Skiers; i++)
                    line[cur[i]]++;
                float Wait(int l) => SkiCarrierRules.LineWaitS(line[l], Seats, Speed, Spacing);
                for (int i = 0; i < Skiers; i++)
                {
                    int lift = cur[i];
                    byte tier = SkiAbilityRules.TierOf(skill[i]);
                    // the ride (NoteRide)
                    day.Rides[lift]++;
                    if ((mask[i] & (1 << lift)) == 0)
                        day.Skiers[lift]++;
                    if (last[i] >= 0 && last[i] != lift)
                        day.Moves++;
                    mask[i] |= 1 << lift;
                    last[i] = lift;
                    if (tier == SkiCarrierRules.TierGreen && lift == C)
                        day.GreenOnC++;
                    // the top (OnTopHandoff: RouteWeights x TopLiftFactors, PickTop)
                    List<int> tops = rs.TopRuns[lift];
                    if (tops.Count == 0)
                        continue;
                    bands.Clear();
                    reach.Clear();
                    weights.Clear();
                    foreach (int r in tops)
                    {
                        bands.Add(rs.Runs[r].Band);
                        reach.Add(g.ReachesLift[r]);
                        float wgt = SkiAbilityRules.RouteWeight(skill[i], rs.Runs[r].Band, 0f, r == lastRun[i]);
                        if (p != Policy.Main)
                        {
                            int lead = SkiLiftSpreadRules.LeadLift(g, r);
                            if (lead >= 0)
                                wgt *= SkiLiftSpreadRules.LiftFactor(Wait(lead), ride[lead], (mask[i] & (1 << lead)) != 0, lead == last[i], true);
                        }
                        weights.Add(wgt);
                    }
                    uint frame = (uint)(round * 8 + 1) << SkiAbilityRules.SeedWindowShift;
                    TopPick tp = SkiRunGraphRules.PickTop(tier, bands, reach, none, noneB, noneB, SkiAbilityRules.PickSeed(hash[i], frame, 1u), weights, null);
                    int run = tops[tp.Index];
                    lastRun[i] = run;
                    if (tier == SkiCarrierRules.TierGreen && rs.Runs[run].Band > 1)
                        day.GreenOverBand++;
                    day.Mix(run);
                    // the run's end (DecideOwn: the lap, or TrySpread)
                    int lb = SkiLiftSpreadRules.LeadLift(g, run);
                    int next = lb;
                    if (p != Policy.Main)
                        next = SpreadPick(g, rs.Runs, run, lb, tier, mask[i], last[i], Wait, ride, SkiAbilityRules.PickSeed(hash[i], frame + 4096u, 64u),
                                          opt, optLift, day);
                    day.Mix(next);
                    cur[i] = next;
                }
            }
            int lifts = 0;
            for (int i = 0; i < Skiers; i++)
            {
                if (mask[i] != 0)
                    day.Riders++;
                for (int l = 0; l < NL; l++)
                    if ((mask[i] & (1 << l)) != 0)
                        lifts++;
            }
            day.LiftsPerSkier = lifts / (double)Math.Max(1, day.Riders);
            return day;
        }

        /// <summary>TrySpread's option build and draw over the pure rules (the lap, the base area, one-hop runs toward another lift).</summary>
        private static int SpreadPick(RunGraph g, List<GraphRun> runs, int run, int lb, byte tier, int mask, int justRidden, Func<int, float> wait,
                                      float[] ride, uint seed, List<float> opt, List<int> optLift, Day day)
        {
            opt.Clear();
            optLift.Clear();
            float F(int l) => SkiLiftSpreadRules.LiftFactor(wait(l), ride[l], (mask & (1 << l)) != 0, l == justRidden, true);
            opt.Add(SkiLiftSpreadRules.OptionWeight(SpreadKind.Lap, tier, 0, F(lb)));
            optLift.Add(lb);
            foreach (int l in g.NearBases[run])
                if (l != lb && opt.Count < SkiLiftSpreadRules.MaxOptions)
                {
                    opt.Add(SkiLiftSpreadRules.OptionWeight(SpreadKind.Base, tier, 0, F(l)));
                    optLift.Add(l);
                }
            int firstChain = opt.Count;
            foreach (RunExit e in g.Exits[run])
            {
                if (e.Kind != RunExitKind.Run || opt.Count >= SkiLiftSpreadRules.MaxOptions)
                    continue;
                int lt = SkiLiftSpreadRules.LeadLift(g, e.Target);
                if (lt < 0 || lt == lb)
                    continue;
                opt.Add(SkiLiftSpreadRules.OptionWeight(SpreadKind.Chain, tier, runs[e.Target].Band, F(lt)));
                optLift.Add(lt);
            }
            if (opt.Count < 2)
                return lb;
            int k = SkiLiftSpreadRules.Pick(opt, opt.Count, seed);
            if (k <= 0)
                return lb;
            if (day != null)
            {
                if (k >= firstChain)
                    day.Chains++;
                else
                    day.BaseMoves++;
            }
            return optLift[k];
        }

        private static string Text(Day d) =>
            $"rides A/B/C/D/E {d.Rides[A]}/{d.Rides[B]}/{d.Rides[C]}/{d.Rides[D]}/{d.Rides[E]}, entries A/B {d.Entries[A]}/{d.Entries[B]}, " +
            $"{d.LiftsPerSkier:0.00} lifts per skier, {d.Moves} moves ({d.BaseMoves} to another base, {d.Chains} onto a connector), " +
            $"A share {d.Rides[A] / (double)(Skiers * Rounds):P0}";

        private static void Ls4to7Days()
        {
            Resort rs = Build();
            Day main = Simulate(rs, Policy.Main);
            Day hill = Simulate(rs, Policy.Hill);
            Day full = Simulate(rs, Policy.Full);
            Report.Add($"LS-4 main: {Text(main)}");
            Report.Add($"LS-5 hill: {Text(hill)}");
            Report.Add($"LS-6 hill + entry: {Text(full)}");
            const string W4 = "spread/LS-4";
            s_Check(main.Rides[A] == Skiers * Rounds && main.Rides[B] + main.Rides[C] + main.Rides[D] + main.Rides[E] == 0 && main.Moves == 0, W4,
                    "on main every ride is on the lodge's lift");
            const string W5 = "spread/LS-5";
            s_Check(hill.Rides[B] > 0.15 * Skiers * Rounds, W5, $"B (the base area) gets riders ({hill.Rides[B]})");
            s_Check(hill.Rides[C] > 0.1 * Skiers * Rounds, W5, $"C (only by skiing) gets riders ({hill.Rides[C]})");
            s_Check(hill.Rides[D] == 0 && hill.Rides[E] == 0, W5, "D and E stay empty");
            s_Check(hill.Rides[A] < 0.6 * Skiers * Rounds, W5, $"A no longer holds everyone ({hill.Rides[A]})");
            s_Check(hill.LiftsPerSkier > 1.8 && hill.Moves > Skiers, W5, $"skiers explore ({hill.LiftsPerSkier:0.00} lifts, {hill.Moves} moves)");
            s_Check(hill.BaseMoves > 0 && hill.Chains > 0, W5, "both the base area and the connector are taken");
            const string W7b = "spread/LS-5b";
            s_Check(main.GreenOverBand == 0 && hill.GreenOverBand == 0 && full.GreenOverBand == 0, W7b, "greens never pick a run above green");
            s_Check(main.GreenOnC == 0 && hill.GreenOnC == 0 && full.GreenOnC == 0, W7b, "greens never reach C (no green way there)");
            const string W6 = "spread/LS-6";
            s_Check(full.Entries[B] > 0 && full.Entries[B] < full.Entries[A], W6, $"the lodge feeds B too, less than its nearest A ({full.Entries[A]}/{full.Entries[B]})");
            s_Check(full.Rides[D] == 0 && full.Rides[E] == 0 && full.Rides[B] > hill.Rides[B], W6, "more on B, D and E still empty");
            const string W7 = "spread/LS-7";
            Day again = Simulate(rs, Policy.Full);
            s_Check(again.Checksum == full.Checksum && again.Rides[B] == full.Rides[B], W7, "the same day twice: the same picks");
            Day hillAgain = Simulate(rs, Policy.Hill);
            s_Check(hillAgain.Checksum == hill.Checksum, W7, "the hill rules are deterministic too");
        }

        // ---------------------------------------------------------------- LS-8

        private static void Ls8LinesAndFavorite()
        {
            const string W = "spread/LS-8";
            Resort rs = Build();
            var ride = new float[NL];
            for (int l = 0; l < NL; l++)
                ride[l] = 400f;
            var opt = new List<float>();
            var optLift = new List<int>();
            int Share(Func<int, float> wait, int mask, int just, byte tier)
            {
                int toA = 0;
                for (uint s = 0; s < 20000; s++)
                    if (SpreadPick(rs.G, rs.Runs, 2, B, tier, mask, just, wait, ride, math.hash(new uint2(s, 99u)), opt, optLift, null) == A)
                        toA++;
                return toA;
            }
            // at R2's end (B's base, A 102 m away): A's share with an empty line and with a line three rides long; both ridden, B just ridden
            int idle = Share(l => 0f, (1 << A) | (1 << B), B, SkiCarrierRules.TierBlue);
            int busy = Share(l => l == A ? 1200f : 0f, (1 << A) | (1 << B), B, SkiCarrierRules.TierBlue);
            s_Check(math.abs(idle / 20000f - 1f / 2.5f) < 0.015f, W, $"both ridden, B just ridden: A takes 1 / 2.5 ({idle / 20000f:0.000})");
            s_Check(busy < idle / 4, W, $"a line three rides long at A: far fewer go there ({busy} vs {idle})");
            int fresh = Share(l => 0f, 1 << B, B, SkiCarrierRules.TierBlue);
            s_Check(math.abs(fresh / 20000f - 2f / 3.5f) < 0.015f, W, $"A not ridden yet: the explore bonus ({fresh / 20000f:0.000} for 2 / 3.5)");
            Report.Add($"LS-8 at a two-lift base area: other lift {idle / 200f:0.0} % (both ridden), {fresh / 200f:0.0} % (not ridden yet), {busy / 200f:0.0} % (its line 3 rides long)");
        }

        // ---------------------------------------------------------------- LS-P

        private static void LsPerf()
        {
            const string W = "spread/LS-P";
            Resort rs = Build();
            var ride = new float[NL];
            for (int l = 0; l < NL; l++)
                ride[l] = 400f;
            var opt = new List<float>();
            var optLift = new List<int>();
            Func<int, float> wait = l => 30f * l;
            const int N = 1000000;
            int sum = 0;
            for (int i = 0; i < 20000; i++)
                sum += SpreadPick(rs.G, rs.Runs, 1, A, SkiCarrierRules.TierBlue, 3, A, wait, ride, (uint)i, opt, optLift, null);
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < N; i++)
                sum += SpreadPick(rs.G, rs.Runs, 1, A, SkiCarrierRules.TierBlue, 3, A, wait, ride, (uint)i * 2654435761u, opt, optLift, null);
            sw.Stop();
            double us = sw.Elapsed.TotalMilliseconds * 1000.0 / N;
            s_Check(us < 5.0, W, $"a run-end decision with 3 options costs {us:0.000} us (pure part)");
            Report.Add($"LS-P pure decision (3 options: lap, base, connector) {us:0.000} us mean over {N} ({sum % 7})");
        }

        // ---------------------------------------------------------------- LS-SRC

        private static void LsSource()
        {
            const string W = "spread/LS-SRC";
            string graph = System.IO.File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiCarrierSystem.Graph.cs"));
            string sys = System.IO.File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiCarrierSystem.cs"));
            string day = System.IO.File.ReadAllText(CatalogTests.RepoFile("mod/SkiResortMod/Systems/SkiRiderSystem.Day.cs"));
            int ask = graph.IndexOf("TrySpread(ref c, sp, gi, end, bottom", StringComparison.Ordinal);
            int lap = graph.IndexOf("if (choice == BottomChoice.AnotherLap)", StringComparison.Ordinal);
            s_Check(ask > 0 && lap > ask, W, "DecideOwn asks TrySpread before the lap");
            int patrol = sys.IndexOf("TryPatrolHandoff(creature, topStation, list", StringComparison.Ordinal);
            int note = sys.IndexOf("NoteRide(creature, topStation);", StringComparison.Ordinal);
            int xw = sys.IndexOf("TransferWeights(skill);", StringComparison.Ordinal);
            int lf = sys.IndexOf("TopLiftFactors(creature, list);", StringComparison.Ordinal);
            int pick = sys.IndexOf("SkiRunGraphRules.PickTop(tier", StringComparison.Ordinal);
            s_Check(patrol > 0 && note > patrol && xw > note && lf > xw && pick > lf, W, "OnTopHandoff: patrol, NoteRide, weights, lift factors, PickTop");
            s_Check(day.Contains("Entity lift = EntryLift(lodge, nearest, CitizenHash(citizen), now);"), W, "the intercept walks to EntryLift's pick");
        }
    }
}
