// BudgetTests - tests for tests/ResortBatch: a guest's own budget (SkiBudgetRules: residents by income after rent and household size, tourists by
// the party's money per person), where it counts, and the shares the hub shows. A `public static class BudgetTests` with `Run(check)`.
// Program.Main calls it. GB-1..GB-11. tools/test-hub-rules.js T317 holds the same literal rows as GB-7.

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
            SmallHillsUnchanged(check);
            NoJump(check);
            AverageUnchanged(check);
            NeutralOnAverage(check);
            Shares(check);
            Passes(check);
            Cap(check);
            Sources(check);
        }

        private static void Factors(Func<bool, string, string, bool> check)
        {
            check(Near(B.Resident(1700, 500, 1, Refs), 1.0) && Near(B.Tourist(3000, 2, Refs), 1.0), "GB-1 1,200 a person after rent and 1,500 in the purse are a budget of 1", "");
            check(B.Resident(100, 90, 4, Refs) == 0.7 && B.Resident(100000, 0, 1, Refs) == 1.4, "GB-1 residents 0.7 to 1.4", "");
            check(B.Tourist(0, 2, Refs) == 0.7 && B.Tourist(-500, 2, Refs) == 0.7 && B.Tourist(int.MaxValue, 1, Refs) == 1.4, "GB-1 tourists 0.7 to 1.4", "");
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
            check(Near(B.Resident(2800, 400, 4, Refs), 1.0), "GB-1 four people need twice the money of one", S(B.Resident(2800, 400, 4, Refs)));
        }

        private static void NotKnown(Func<bool, string, string, bool> check)
        {
            check(B.Resident(0, 0, 2, Refs) == 0.7 && B.Resident(1, 0, 2, Refs) == 0.7 && B.Resident(-5, 300, 2, Refs) == 0.7, "GB-2 a household without an income has the smallest budget", "");
            check(B.Resident(2000, 300, 0, Refs) == 1.0 && B.Tourist(5000, 0, Refs) == 1.0, "GB-2 a household without people", "");
            foreach ((int wage, int purse) in new[] { (0, 0), (-1, -1), (int.MinValue, int.MinValue) })
            {
                B.Refs none = B.RefsOf(wage, purse);
                check(!none.Known && B.Resident(100, 90, 4, none) == 1.0 && B.Tourist(1, 4, none) == 1.0, "GB-2 no numbers from the game: everybody has a budget of 1", wage + " " + purse);
            }
            check(B.Resident(100, 90, 4, default) == 1.0 && B.Tourist(1, 4, default) == 1.0, "GB-2 the same before the first pass", "");
            check(B.GuestWorth(1.88, double.NaN) == 1.88 && B.GuestWorth(1.88, 0.0) == 1.88 && B.GuestWorth(1.88, double.PositiveInfinity) == 1.88 && B.GuestWorth(double.NaN, 1.2) == 1.0,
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

        private static void SmallHillsUnchanged(Func<bool, string, string, bool> check)
        {
            bool ok = true;
            foreach (int attraction in new[] { 0, 44, 99, 100 })
                foreach (int tol in new[] { 0, 20, 40 })
                    for (double w = 0.7; w <= 1.4001; w += 0.05)
                        for (int p = 0; p <= 400; p += 5)
                            ok &= D.PriceFactor(p, tol, B.GuestWorth(SkiWorthRules.DayWorth(attraction), w)) == D.PriceFactor(p, tol, 1.0) &&
                                  D.PartyPriceFactor(p, tol, B.GuestWorth(SkiWorthRules.DayWorth(attraction), w)) == D.PartyPriceFactor(p, tol, 1.0);
            check(ok, "GB-4 at an attraction of 100 or less every guest decides as without budgets", "");
            check(B.PassDemand(560, 100, 1.0, 1.0, 0.7) == SkiPassPlanRules.Demand(560, 100, 1.0) && B.PassDemand(560, 100, 1.0, 1.0, 1.4) == SkiPassPlanRules.Demand(560, 100, 1.0), "GB-4 the same for the season pass", "");
        }

        private static void NoJump(Func<bool, string, string, bool> check)
        {
            double worst = 0.0;
            foreach (double w in new[] { 0.7, 0.85, 1.2, 1.4 })
                for (int p = 0; p <= 400; p += 10)
                    for (int a = 90; a < 300; a++)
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

        /// <summary>Budgets add character, they do not cost a resort income. The incomes after rent and the purses are the 10, 25, 50, 75 and 90 percent
        /// points of two measured cities, a straight line between them.</summary>
        private static void NeutralOnAverage(Func<bool, string, string, bool> check)
        {
            double[] tappanLeft = { 788, 1191, 2244, 3076, 4122 }, corwenLeft = { 794, 1426, 1898, 2862, 3976 };
            double[] tappanPurse = { 330, 800, 1750, 3050, 4770 }, corwenPurse = { 389, 812, 1630, 2821, 4364 };
            var all = new[]
            {
                ("Old Tappan", 2.0, 0.96, 2.36, tappanLeft, tappanPurse, 260), ("Corwen", 1.59, 0.25, 1.71, corwenLeft, corwenPurse, 210),
            };
            foreach ((string name, double q, double residents, double size, double[] left, double[] purse, int wantBest) in all)
            {
                double Now(int price, double by) => residents * MeanOf(left, v => D.PriceFactor(price, 40, B.GuestWorth(q, B.Resident((int)(v * by / Math.Sqrt(size)), 0, 1, Refs)))) +
                                                    (1.0 - residents) * MeanOf(purse, v => D.PriceFactor(price, 40, B.GuestWorth(q, B.Tourist((int)v, 1, Refs))));
                foreach (int price in new[] { 130, 200, 300 })
                    check(Near(Now(price, 1.0), D.PriceFactor(price, 40, q), 0.015), "GB-11 " + name + ": the average guest at " + price + " as without budgets",
                          S(Now(price, 1.0)) + " against " + S(D.PriceFactor(price, 40, q)));
                int best = Enumerable.Range(1, 80).Select(i => i * 5).OrderByDescending(p => p * Now(p, 1.0)).First();
                check(Math.Abs(best - wantBest) <= 10, "GB-11 " + name + ": the best ticket stays", "got " + best);
                check(Now(200, 0.6) < Now(200, 1.0) - 0.01 && Now(200, 1.5) > Now(200, 1.0) + 0.005, "GB-11 " + name + " with poorer people is below, with richer ones above",
                      S(Now(200, 0.6)) + " " + S(Now(200, 1.0)) + " " + S(Now(200, 1.5)));
            }
        }

        private static double MeanOf(double[] points, Func<double, double> f)
        {
            double[] at = { 0.1, 0.25, 0.5, 0.75, 0.9 };
            double sum = 0.0;
            for (int i = 0; i < 200; i++)
            {
                double u = (i + 0.5) / 200.0;
                int k = 0;
                while (k < 3 && u > at[k + 1])
                    k++;
                sum += f(Math.Max(0.0, points[k] + (points[k + 1] - points[k]) * (u - at[k]) / (at[k + 1] - at[k]))) / 200.0;
            }
            return sum;
        }

        private static void Shares(Func<bool, string, string, bool> check)
        {
            check(Enumerable.Range(0, B.Rows).All(r => B.Row(r >= B.Steps, B.RowBudget(r)) == r) && B.RowBudget(3) == 1.0, "GB-7 every row holds its own budget", "");
            check(B.Row(false, 0.75001) == 1 && B.Row(false, 0.7499) == 0 && B.Row(true, 99) == 15 && B.Row(false, -1) == 0, "GB-7 rounded to the nearest step", "");
            int[] start = B.Shares(B.StartCounts(true)), none = B.Shares(B.StartCounts(false));
            check(start.Sum() >= 990 && start.Sum() <= 1010, "GB-7 the shares are parts of 1,000", start.Sum().ToString());
            check(string.Join(" ", start) == "144 72 63 117 108 99 90 207 26 7 8 8 7 7 8 29", "GB-7 the start shares (the hub test has the same row)", string.Join(" ", start));
            int[] prices = { 100, 130, 160, 200, 300, 400 };
            string big = string.Join(" ", prices.Select(p => HubRules.Percent(B.MeanPriceFactor(start, p, 40, 2.0)))), small = string.Join(" ", prices.Select(p => HubRules.Percent(B.MeanPriceFactor(start, p, 0, 1.0))));
            check(big == "100 97 91 81 56 33", "GB-7 the average guest at attraction 200 (the hub test has the same row)", big);
            check(small == "70 55 40 20 0 0", "GB-7 the average guest of a small hill (the hub test has the same row)", small);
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
            check(Near(mean, exact, 0.01), "GB-7 eight steps are within 1 point of the guests one by one", S(mean) + " against " + S(exact));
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
            check(jobs.Contains("if (judgedA < 0 && !onPass)") && jobs.Contains("bestOnPass = onPass;") && jobs.Split(new[] { "if (!bestOnPass)" }, StringSplitOptions.None).Length == 3,
                  "GB-10 a guest on a pass judges no ticket price, so the hub's mix leaves it out", "");
            check(gate.Contains("LetIn = (byte)(a.Tourist && !a.OnLeisure && LetInAtDoor(a.Household, a.Sign) ? 1 : 0),") && gate.Contains("bool asked = q.Outing != 0 && q.LetIn == 0;") &&
                  gate.Contains("PartyWalksAway(asked, "), "GB-10 the gate takes a party that the lodge door let in", "");
            check(!Read("SaveLayouts.cs").Contains("Budget"), "GB-10 nothing new in a save", "");
        }
    }
}
