// BudgetTests - tests for tests/ResortBatch: a guest's own budget (SkiBudgetRules: residents by income after rent and household size, tourists by
// the party's money per person), where it counts, and the shares the hub shows. A `public static class BudgetTests` with `Run(check)`.
// Program.Main calls it. GB-1..GB-10. tools/test-hub-rules.js T317 holds the same literal rows as GB-7.

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;
using B = SkiResortMod.Systems.SkiBudgetRules;
using D = SkiResortMod.Systems.SkiDayRules;

namespace ResortBatch
{
    public static class BudgetTests
    {
        private static string S(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);
        private static bool Near(double a, double b, double by = 1e-9) => Math.Abs(a - b) < by;
        private static bool Same(double a, double b) => BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);
        private static readonly B.Refs Refs = B.RefsOf(2000, 3000);   // the game's own default numbers

        public static void Run(Func<bool, string, string, bool> check)
        {
            Factors(check);
            NotKnown(check);
            OtherEconomies(check);
            NobodyPoorerOnASmallHill(check);
            NoJump(check);
            AverageUnchanged(check);
            Shares(check);
            Passes(check);
            Cap(check);
            Sources(check);
        }

        private static void Factors(Func<bool, string, string, bool> check)
        {
            check(B.Resident(2100, 500, 1, Refs) == 1.0 && Near(B.Tourist(3300, 2, Refs), 1.0), "GB-1 1,600 a person after rent and 1,650 in the purse are a budget of 1", "");
            check(B.Resident(100, 90, 4, Refs) == 0.7 && B.Resident(100000, 0, 1, Refs) == 1.4, "GB-1 residents 0.7 to 1.4", "");
            check(B.Tourist(0, 2, Refs) == 0.6 && B.Tourist(-500, 2, Refs) == 0.6 && B.Tourist(int.MaxValue, 1, Refs) == 1.4, "GB-1 tourists 0.6 to 1.4", "");
            check(B.Resident(900, 1500, 2, Refs) == 0.7, "GB-1 a rent above the income is the smallest budget", S(B.Resident(900, 1500, 2, Refs)));
            double last = 0.0;
            bool rises = true, size = true;
            for (int income = 1; income <= 8000; income += 7)
            {
                double w = B.Resident(income, 400, 2, Refs);
                rises &= w >= last;
                size &= B.Resident(income, 400, 3, Refs) <= w;
                last = w;
            }
            check(rises && size, "GB-1 more income never gives less, more people never give more", "");
            check(Near(B.Resident(3600, 400, 4, Refs), 1.0), "GB-1 four people need twice the money of one", S(B.Resident(3600, 400, 4, Refs)));
        }

        private static void NotKnown(Func<bool, string, string, bool> check)
        {
            check(B.Resident(0, 0, 2, Refs) == 1.0 && B.Resident(-5, 300, 2, Refs) == 1.0, "GB-2 a household whose income is not worked out yet", "");
            check(B.Resident(2000, 300, 0, Refs) == 1.0 && B.Tourist(5000, 0, Refs) == 1.0, "GB-2 a household without people", "");
            foreach ((int wage, int purse) in new[] { (0, 0), (-1, -1), (int.MinValue, int.MinValue) })
            {
                B.Refs none = B.RefsOf(wage, purse);
                check(!none.Known && B.Resident(100, 90, 4, none) == 1.0 && B.Tourist(1, 4, none) == 1.0, "GB-2 no numbers from the game: everybody has a budget of 1", wage + " " + purse);
            }
            check(B.Resident(100, 90, 4, default) == 1.0 && B.Tourist(1, 4, default) == 1.0, "GB-2 the same before the first pass", "");
            check(B.GuestWorth(1.88, double.NaN) == 1.88 && B.GuestWorth(1.88, 0.0) == 1.88 && B.GuestWorth(1.88, double.PositiveInfinity) == 1.88 && B.GuestWorth(double.NaN, 1.2) == 1.2,
                  "GB-2 an odd budget or worth reads 1", "");
        }

        /// <summary>A mod or a difficulty that pays other wages gives the same budgets as long as incomes and rents move with them.</summary>
        private static void OtherEconomies(Func<bool, string, string, bool> check)
        {
            bool ok = true;
            foreach (int by in new[] { 2, 5, 40 })
            {
                B.Refs other = B.RefsOf(2000 * by, 3000 * by);
                for (int income = 500; income < 6000; income += 311)
                    ok &= Near(B.Resident(income * by, 450 * by, 3, other), B.Resident(income, 450, 3, Refs)) && Near(B.Tourist(income * by, 2, other), B.Tourist(income, 2, Refs));
            }
            check(ok, "GB-3 other wages in the whole city change no budget", "");
            check(B.Resident(3000, 450, 2, B.RefsOf(4000, 3000)) < B.Resident(3000, 450, 2, Refs), "GB-3 the wage is the game's, not a number of ours", "");
        }

        private static void NobodyPoorerOnASmallHill(Func<bool, string, string, bool> check)
        {
            bool ok = true;
            foreach (int attraction in new[] { 0, 44, 99, 100 })
                foreach (int tol in new[] { 0, 20, 40 })
                    for (double w = 0.6; w <= 1.4001; w += 0.05)
                        for (int p = 0; p <= 400; p += 5)
                            ok &= D.PriceFactor(p, tol, B.GuestWorth(SkiWorthRules.DayWorth(attraction), w)) >= D.PriceFactor(p, tol, 1.0) &&
                                  D.PartyPriceFactor(p, tol, B.GuestWorth(SkiWorthRules.DayWorth(attraction), w)) >= D.PartyPriceFactor(p, tol, 1.0);
            check(ok, "GB-4 at an attraction of 100 or less no guest accepts less than the plain curve", "");
            check(B.PassDemand(560, 100, 1.0, 1.0, 0.7) == SkiPassPlanRules.Demand(560, 100, 1.0), "GB-4 the same for the season pass", "");
        }

        private static void NoJump(Func<bool, string, string, bool> check)
        {
            double worst = 0.0;
            foreach (double w in new[] { 0.6, 0.7, 0.85, 1.2, 1.4 })
                for (int p = 0; p <= 400; p += 10)
                    for (int a = 90; a < 200; a++)
                        worst = Math.Max(worst, Math.Abs(D.PriceFactor(p, 40, B.GuestWorth(SkiWorthRules.DayWorth(a + 1), w)) - D.PriceFactor(p, 40, B.GuestWorth(SkiWorthRules.DayWorth(a), w))));
            check(worst < 0.03, "GB-5 one more point of attraction moves nobody by 3 points", S(worst));
        }

        /// <summary>A budget of 1 gives the area's own curve, the same double everywhere.</summary>
        private static void AverageUnchanged(Func<bool, string, string, bool> check)
        {
            var k = new D.Knobs { LocalsPct = 20, TouristsPct = 25, ReachKm = 10, PowderPct = 100 };
            bool ok = true;
            foreach (double q in new[] { 1.0, 1.57, 2.0 })
                foreach (D.GuestKind who in new[] { D.GuestKind.Resident, D.GuestKind.Tourist })
                    for (int p = 0; p <= 400; p += 3)
                        ok &= Same(B.GuestWorth(q, 1.0), q) && B.PassTicket(p, q, 1.0) == p &&
                              Same(D.Chance(who, 150, 2.5, 0.8, 0.2, p, 40, 1.05, 0.9, k, false, 0.95, q, B.GuestWorth(q, 1.0)), D.Chance(who, 150, 2.5, 0.8, 0.2, p, 40, 1.05, 0.9, k, false, 0.95, q));
            check(ok, "GB-6 a guest with a budget of 1 decides as before, bit for bit", "");
        }

        private static void Shares(Func<bool, string, string, bool> check)
        {
            check(Enumerable.Range(0, B.Rows).All(r => B.Row(r >= B.Steps, B.RowBudget(r)) == r) && B.RowBudget(4) == 1.0, "GB-7 every row holds its own budget", "");
            check(B.Row(false, 0.65001) == 1 && B.Row(false, 0.6499) == 0 && B.Row(true, 99) == 17 && B.Row(false, -1) == 0, "GB-7 rounded to the nearest step", "");
            int[] start = B.Shares(B.StartCounts(true)), none = B.Shares(B.StartCounts(false));
            check(start.Sum() >= 990 && start.Sum() <= 1010, "GB-7 the shares are parts of 1,000", start.Sum().ToString());
            check(string.Join(" ", start) == "0 198 117 153 126 108 81 54 63 18 10 9 10 10 9 8 8 18", "GB-7 the start shares (the hub test has the same row)", string.Join(" ", start));
            int[] prices = { 100, 130, 160, 200, 300, 400 };
            string big = string.Join(" ", prices.Select(p => HubRules.Percent(B.MeanPriceFactor(start, p, 40, 2.0)))), small = string.Join(" ", prices.Select(p => HubRules.Percent(B.MeanPriceFactor(start, p, 0, 1.0))));
            check(big == "100 95 87 76 49 24", "GB-7 the average guest at attraction 200 (the hub test has the same row)", big);
            check(small == "73 59 45 26 1 0", "GB-7 the average guest of a small hill (the hub test has the same row)", small);
            check(prices.All(p => Near(B.MeanPriceFactor(none, p, 40, 1.88), D.PriceFactor(p, 40, 1.88)) && Same(B.MeanPriceFactor(null, p, 40, 1.88), D.PriceFactor(p, 40, 1.88))),
                  "GB-7 without the game's numbers the hub shows the plain curve", "");
            // the average is the one of the guests: counted one by one against the rows
            var rng = new Random(317);
            var counts = new double[B.Rows];
            double exact = 0.0;
            for (int i = 0; i < 20000; i++)
            {
                double w = Math.Min(1.4, Math.Max(0.7, 0.6 + rng.NextDouble()));
                counts[B.Row(false, w)] += 1.0;
                exact += D.PriceFactor(260, 40, B.GuestWorth(2.0, w)) / 20000.0;
            }
            double mean = B.MeanPriceFactor(B.Shares(counts), 260, 40, 2.0);
            check(Near(mean, exact, 0.01), "GB-7 nine steps are within 1 point of the guests one by one", S(mean) + " against " + S(exact));
            check(Near(counts.Sum(), B.CountMax, 1.0), "GB-7 old decisions fade", S(counts.Sum()));
        }

        /// <summary>A budget counts once in a season pass: at the sale. The holder's chance does not read the price at all.</summary>
        private static void Passes(Func<bool, string, string, bool> check)
        {
            check(B.PassTicket(200, 2.0, 0.7) == 140 && B.PassTicket(200, 2.0, 1.4) == 280 && B.PassTicket(200, 1.2, 0.7) == 167, "GB-8 the ticket a household judges its pass by",
                  B.PassTicket(200, 2.0, 0.7) + " " + B.PassTicket(200, 1.2, 0.7));
            check(B.PassDemand(1000, 200, 1.0, 2.0, 0.7) < SkiPassPlanRules.Demand(1000, 200, 1.0) && B.PassDemand(1000, 200, 1.0, 2.0, 1.4) > SkiPassPlanRules.Demand(1000, 200, 1.0),
                  "GB-8 a poor household buys less often than the average, a rich one more often", "");
            var k = new D.Knobs { LocalsPct = 20, TouristsPct = 25, ReachKm = 10, PowderPct = 0 };
            double At(double w) => D.Chance(D.GuestKind.Resident, 200, 1.0, 1, 0, 400, 40, 1, 1, k, true, 1.0, 2.0, B.GuestWorth(2.0, w));
            check(Same(At(0.7), At(1.4)) && Same(At(1.0), At(1.4)), "GB-8 at the hill every pass holder decides alike", "");
        }

        /// <summary>The residents' cap is the area's: a big purse brings nobody closer.</summary>
        private static void Cap(Func<bool, string, string, bool> check)
        {
            var k = new D.Knobs { LocalsPct = 20, TouristsPct = 25, ReachKm = 10, PowderPct = 0 };
            double At(double w) => D.Chance(D.GuestKind.Resident, 200, 0.3, 1, 0, 0, 40, 1, 1, k, false, 1.0, 2.0, B.GuestWorth(2.0, w));
            check(Same(At(0.7), At(1.4)) && Near(At(1.4), 0.40), "GB-9 a free ticket brings rich and poor alike, at most the area's cap", S(At(1.4)));
        }

        private static void Sources(Func<bool, string, string, bool> check)
        {
            string root = Path.GetDirectoryName(typeof(BudgetTests).Assembly.Location) ?? ".";
            while (root != null && !Directory.Exists(Path.Combine(root, "mod", "SkiResortMod", "Systems")))
                root = Path.GetDirectoryName(root);
            string Read(string f) => File.ReadAllText(Path.Combine(root ?? ".", "mod", "SkiResortMod", "Systems", f));
            string days = Read("SkiDaySystem.cs"), jobs = Read("SkiDaySystem.Jobs.cs"), gate = Read("SkiLiftTicketSystem.cs"), sale = Read("SkiLiftTicketSystem.Presale.cs");
            check(days.Contains("SkiBudgetRules.RefsOf(economy.GetWage(SkiBudgetRules.WageLevel), economy.m_TouristInitialWealthOffset)"), "GB-10 the wage and the purse are read from the game", "");
            check(jobs.Contains("if (budget == 0.0)") && jobs.Contains("aj.GroomFactor, aj.Worth, guestWorth)"), "GB-10 one look per decision, and the cap keeps the area's worth", "");
            check(sale.Contains("SkiBudgetRules.PassDemand(PassPrice, PassTicket, ValueLeft, Worth, budget)") && gate.Contains("SkiBudgetRules.PassDemand(passPrice, qs.PassTicket, qs.ValueLeft, qs.Worth, budget)"),
                  "GB-10 both sales judge the pass by the household", "");
            check(gate.Contains("DestShare(PassShare, ap.R.Plan.Early, ap.PassTicket,") && !gate.Contains("DestShare(PassShare, ap.R.Plan.Early, SkiBudget"), "GB-10 the destination pass stays the area's", "");
            check(!Read("SaveLayouts.cs").Contains("Budget"), "GB-10 nothing new in a save", "");
        }
    }
}
