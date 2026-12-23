// WorthTests - tests for tests/ResortBatch: what a day at a ski area is worth (SkiWorthRules: the price curves, the residents' cap, the ticket a
// pass and a lesson are judged against, the lodge that carries the attraction) and the pass limit (SkiPassRules.PassLimit,
// SkiDayRules.FullDayRoom). A `public static class WorthTests` with `Run(check)`. Program.Main calls it. W-1..W-11.

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;
using D = SkiResortMod.Systems.SkiDayRules;
using W = SkiResortMod.Systems.SkiWorthRules;

namespace ResortBatch
{
    public static class WorthTests
    {
        private static string S(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);
        private static bool Near(double a, double b) => Math.Abs(a - b) < 1e-9;
        private static bool Same(double a, double b) => BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);

        public static void Run(Func<bool, string, string, bool> check)
        {
            Worth(check);
            SmallResortsUnchanged(check);
            Curves(check);
            Judged(check);
            Cap(check);
            Room(check);
            Limit(check);
            SaleWithReload(check);
            Carrier(check);
            OnePlace(check);
        }

        private static void Worth(Func<bool, string, string, bool> check)
        {
            foreach (int a in new[] { -5, 0, 44, 99, 100 })
                check(W.DayWorth(a) == 1.0, "W-1 a day is worth exactly 1 at attraction " + a, S(W.DayWorth(a)));
            check(W.DayWorth(157) == 1.57 && W.DayWorth(188) == 1.88 && W.DayWorth(200) == 2.0 && W.DayWorth(999) == 2.0, "W-1 one hundredth a point above 100, 2 at most", "");
            check(SkiResortScore.MaxAttraction == W.MaxAttraction, "W-1 the ceiling is the score's", "");
            check(W.Clean(double.NaN) == 1.0 && W.Clean(-1) == 1.0 && W.Clean(double.PositiveInfinity) == 1.0 && W.Clean(1.5) == 1.5, "W-1 a bad worth reads 1", "");
        }

        /// <summary>At a worth of 1 every price the slider had before (0 to 200) gives what the rule before gave, bit for bit.</summary>
        private static void SmallResortsUnchanged(Func<bool, string, string, bool> check)
        {
            bool day = true, party = true, chance = true;
            var k = new D.Knobs { LocalsPct = 20, TouristsPct = 25, ReachKm = 10, PowderPct = 100 };
            foreach (int t in new[] { 0, 20, 40 })
                for (int p = 0; p <= 200; p++)
                {
                    day &= Same(D.PriceFactor(p, t, W.DayWorth(80)), Math.Min(1.0, Math.Max(0.0, (240 + t - p) / 200.0)));
                    party &= Same(D.PartyPriceFactor(p, t, 1.0), Math.Min(1.0, Math.Max(0.0, (300 + t - p) / 200.0)));
                    foreach (D.GuestKind who in new[] { D.GuestKind.Resident, D.GuestKind.Tourist })
                        foreach (int a in new[] { 20, 75, 100 })
                            foreach (double km in new[] { 0.3, 3.4, 9.0 })
                                chance &= Same(D.Chance(who, a, km, 0.8, 0.3, p, t, 1.2, 0.9, k, false, 0.9, W.DayWorth(a)),
                                               D.Chance(who, a, km, 0.8, 0.3, p, t, 1.2, 0.9, k, false) * 0.9);
                }
            check(day, "W-2 the ticket curve at attraction 100 or less is the old one, prices 0 to 200", "");
            check(party, "W-2 the tourist group curve at a worth of 1 is the old one", "");
            check(chance, "W-2 the chance at attraction 100 or less is the old one", "");
        }

        private static void Curves(Func<bool, string, string, bool> check)
        {
            bool scale = true, rises = true;
            for (int a = 100; a <= 200; a += 10)
                for (int p = 0; p <= 200; p += 10)
                {
                    double q = W.DayWorth(a);
                    if (p * a % 100 == 0)
                    {
                        scale &= Near(D.PriceFactor(p * a / 100, 0, q), D.PriceFactor(p, 0, 1.0));
                        scale &= Near(D.PartyPriceFactor(p * a / 100, 0, q), D.PartyPriceFactor(p, 0, 1.0));
                    }
                    rises &= D.PriceFactor(p, 20, q) >= D.PriceFactor(p, 20, 1.0) && D.PartyPriceFactor(p, 20, q) >= D.PriceFactor(p, 20, q);
                }
            check(scale, "W-3 every price stretches with the worth: Q times the price, the same share of guests", "");
            check(rises, "W-3 a better resort never loses guests at a price, and tourist groups stay gentler than the ski days", "");
            // attraction 188 with a luxury lodge (tolerance 40): the prices to compare in the game
            var rows = new (int price, double before, double now)[] { (100, 0.9, 1.0), (130, 0.75, 0.960638298), (200, 0.4, 0.774468085), (220, 0.3, 0.721276596), (300, 0.0, 0.508510638), (400, 0.0, 0.242553191) };
            foreach (var r in rows)
                check(Near(D.PriceFactor(r.price, 40), r.before) && Math.Abs(D.PriceFactor(r.price, 40, W.DayWorth(188)) - r.now) < 1e-8,
                      "W-3 price " + r.price + " at attraction 188", "got " + S(D.PriceFactor(r.price, 40, W.DayWorth(188))));
            // price x share of guests peaks at 120 Q (no tolerance)
            foreach (int a in new[] { 60, 100, 150, 200 })
            {
                int best = Enumerable.Range(0, D.PriceMax + 1).OrderByDescending(p => p * D.PriceFactor(p, 0, W.DayWorth(a))).First();
                check(Math.Abs(best - 120 * W.DayWorth(a)) <= 1, "W-3 the best ticket at attraction " + a, "got " + best);
            }
            check(D.PriceMax == SkiMoneyRules.TicketPriceMax && D.PriceFactor(400, 40, 2.0) == 0.3 && D.PriceFactor(9999, 0, 2.0) == D.PriceFactor(400, 0, 2.0),
                  "W-3 the slider's end is 400 and the curve holds there", "");
        }

        private static void Judged(Func<bool, string, string, bool> check)
        {
            bool same = true;
            for (int t = 0; t <= 200; t++)
                same &= W.JudgedTicket(t, 1.0) == t;
            check(same, "W-4 a ticket up to 200 is judged as itself", "");
            check(W.JudgedTicket(400, 1.0) == 200 && W.JudgedTicket(400, 1.5) == 300 && W.JudgedTicket(400, 2.0) == 400 && W.JudgedTicket(-5, 2.0) == 0 &&
                  W.JudgedTicket(400, double.NaN) == 200, "W-4 above that no more than 200 x the worth", "");
            check(SkiMoneyRules.PassFactor(1600, W.JudgedTicket(400, 1.0)) == SkiMoneyRules.PassFactor(1600, 200),
                  "W-4 a small hill sells no more passes behind a ticket nobody pays", "");
            check(4 * SkiMoneyRules.TicketPriceMax <= SkiMoneyRules.PassPriceMax, "W-4 the pass slider still reaches 4 x the dearest ticket", "");
        }

        private static void Cap(Func<bool, string, string, bool> check)
        {
            var k = new D.Knobs { LocalsPct = 20, TouristsPct = 25, ReachKm = 10, PowderPct = 0 };
            double At(D.GuestKind who, int a, bool pass) => D.Chance(who, a, 0.3, 1, 0, 0, 0, 1, 1, k, pass, 1.0, W.DayWorth(a));
            check(Near(At(D.GuestKind.Resident, 100, false), 0.20) && Near(At(D.GuestKind.Resident, 150, false), 0.30) && Near(At(D.GuestKind.Resident, 200, false), 0.40),
                  "W-5 residents next door: 20 % at 100, 30 % at 150, 40 % at 200", "");
            check(Near(At(D.GuestKind.Resident, 200, true), 0.40), "W-5 pass holders have the same cap", "");
            check(Near(At(D.GuestKind.Tourist, 200, false), D.Chance(D.GuestKind.Tourist, 200, 0.3, 1, 0, 0, 0, 1, 1, k, false)), "W-5 the tourists' cap stays", "");
        }

        private static void Room(Func<bool, string, string, bool> check)
        {
            check(D.FullDayRoom(634, 3920, 2, 5000) == 634, "W-6 the runs limit the room", "");
            check(D.FullDayRoom(5000, 720, 2, 900) == 720 && D.FullDayRoom(5000, 1080, 1, 700) == 700, "W-6 the lodges and the lifts do", "");
            check(D.FullDayRoom(634, 0, 0, 900) == 0 && D.FullDayRoom(double.NaN, 720, 1, 900) == 0, "W-6 no lodge or no trail: no room", "");
            check(D.FullDayRoom(634, 720, 1, -1) == 634, "W-6 an area without lifts is not limited by them", "");
        }

        private static void Limit(Func<bool, string, string, bool> check)
        {
            check(SkiPassRules.PassLimit(634, 1.0) == 634 && SkiPassRules.PassLimit(634, 0.5) == 317 && SkiPassRules.PassLimit(634, 0.0) == 0 &&
                  SkiPassRules.PassLimit(634, 1.7) == 634 && SkiPassRules.PassLimit(634, double.NaN) == 0, "W-7 the limit is the room x the demand", "");
            check(SkiPassRules.PassLimit(-1, 1.0) == -1 && SkiPassRules.PassesLeft(-1, 5000) == int.MaxValue, "W-7 no room known: no limit", "");
            check(SkiPassRules.PassesLeft(634, 600) == 34 && SkiPassRules.PassesLeft(634, 1319) == 0 && SkiPassRules.PassesLeft(634, -1) == 634,
                  "W-7 sold passes above a new limit stay, and no more are sold", "");
            // Income of a sold-out hill = price x limit(price). With the limit x the demand it has its best price at 6 x the ticket, not at the
            // slider's end (a fixed limit would earn most at 11 x).
            foreach (int ticket in new[] { 60, 100, 200, 300 })
            {
                int best = Enumerable.Range(1, SkiMoneyRules.PassPriceMax / 20).Select(i => i * 20)
                    .OrderByDescending(p => (long)p * SkiPassRules.PassLimit(100000, SkiMoneyRules.PassFactor(p, ticket))).First();
                check(Math.Abs(best - 6 * ticket) <= 20, "W-7 the best pass price of a full hill at ticket " + ticket, "got " + best);
            }
        }

        /// <summary>The hourly sale with the count taken from the standings every run: a load between two runs changes nothing, a dearer price
        /// stops it, a lower one or more room sells again.</summary>
        private static void SaleWithReload(Func<bool, string, string, bool> check)
        {
            int Sell(int[] buyers, int[] limits)
            {
                int standings = 0;   // the saved households with a pass: the only state
                for (int h = 0; h < buyers.Length; h++)
                    standings += Math.Min(buyers[h], SkiPassRules.PassesLeft(limits[h], standings));
                return standings;
            }
            check(Sell(new[] { 100, 100, 100, 100 }, new[] { 250, 250, 250, 250 }) == 250, "W-8 the sale stops at the limit", "");
            check(Sell(new[] { 100, 100, 100, 100 }, new[] { 250, 250, 120, 120 }) == 200, "W-8 a lower limit takes no pass back", "");
            check(Sell(new[] { 100, 100, 100, 100 }, new[] { 150, 150, 150, 400 }) == 250, "W-8 more room sells again", "");
        }

        private static void Carrier(Func<bool, string, string, bool> check)
        {
            var grand = new W.Carrier { Road = true, Capacity = 1080, Index = 9 };
            var frame = new W.Carrier { Road = true, Capacity = 360, Index = 1 };
            var summit = new W.Carrier { Road = false, Capacity = 1800, Index = 2 };
            var hotel = new W.Carrier { Road = false, Merged = true, Capacity = 5000, Index = 3 };
            var frame2 = new W.Carrier { Road = true, Capacity = 360, Index = 4 };
            var want = new[] { grand, frame, frame2, summit, hotel };
            for (int i = 0; i < want.Length; i++)
                for (int j = 0; j < want.Length; j++)
                    check(W.CarriesBefore(want[i], want[j]) == i < j, "W-9 the lodge that carries the attraction: " + i + " before " + j, "");
            // the city's tourism sums squares: one lodge with A adds what N lodges with A / sqrt(N) added
            check(Near(5 * Math.Pow(188 / Math.Sqrt(5), 2), 188.0 * 188.0), "W-9 the city's total is the same", "");
        }

        /// <summary>The worth is worked out in one place, from the fully open attraction; nobody writes it into a save.</summary>
        private static void OnePlace(Func<bool, string, string, bool> check)
        {
            string root = Path.GetDirectoryName(typeof(WorthTests).Assembly.Location) ?? ".";
            while (root != null && !Directory.Exists(Path.Combine(root, "mod", "SkiResortMod", "Systems")))
                root = Path.GetDirectoryName(root);
            string dir = Path.Combine(root ?? ".", "mod", "SkiResortMod", "Systems");
            string[] uses = Directory.GetFiles(dir, "*.cs").Where(f => !f.EndsWith("SkiWorthRules.cs") && File.ReadAllLines(f).Any(l => !l.TrimStart().StartsWith("//") && l.Contains("SkiWorthRules.DayWorth(")))
                .Select(Path.GetFileName).ToArray();
            check(uses.Length == 1 && uses[0] == "SkiLiftTicketSystem.Prices.cs", "W-10 one place works out the worth of a day", string.Join(", ", uses));
            string prices = File.ReadAllText(Path.Combine(dir, "SkiLiftTicketSystem.Prices.cs"));
            check(prices.Contains("SkiWorthRules.DayWorth(view.PresaleResult.Attraction)"), "W-10 from the attraction of the fully open area", "");
            string sale = File.ReadAllText(Path.Combine(dir, "SkiLiftTicketSystem.Presale.cs"));
            int held = sale.IndexOf("res.Held++", StringComparison.Ordinal), hour = sale.IndexOf("SkiPassRules.HourCome(hh.Index", StringComparison.Ordinal);
            check(held > 0 && hour > held && sale.Contains("sold.m_Sign == Sign"), "W-11 every run counts all of the area's passes in force, whatever their buy hour", "");
            check(!File.ReadAllText(Path.Combine(dir, "SaveLayouts.cs")).Contains("Worth"), "W-11 nothing new in a save", "");
        }
    }
}
