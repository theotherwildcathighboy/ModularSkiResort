#if !RULES_113
using System;
using System.Globalization;
using System.Linq;
using SkiResortMod.Systems;

namespace EconomyModel
{
    /// <summary>What the guests' own budgets (SkiBudgetRules) do to the tickets of three areas. The incomes and purses are measurements of two
    /// cities (the 10, 25, 50, 75 and 90 percent points, a straight line between them). The poor town is Corwen at half the income: an assumption.</summary>
    internal static class Budgets
    {
        private const int Guests = 200;
        private static readonly double[] CorwenLeft = { 794, 1426, 1898, 2862, 3976 };

        private struct Case { public string Id; public int Attraction, Tolerance; public double Residents, Size; public double[] Left, Purse; }

        private static readonly Case[] Cases =
        {
            new Case { Id = "Old Tappan", Attraction = 208, Tolerance = 40, Residents = 0.96, Size = 2.36, Left = new double[] { 788, 1191, 2244, 3076, 4122 }, Purse = new double[] { 330, 800, 1750, 3050, 4770 } },
            new Case { Id = "Old Tappan's guests at 300", Attraction = 300, Tolerance = 40, Residents = 0.96, Size = 2.36, Left = new double[] { 788, 1191, 2244, 3076, 4122 }, Purse = new double[] { 330, 800, 1750, 3050, 4770 } },
            new Case { Id = "Corwen", Attraction = 159, Tolerance = 40, Residents = 0.25, Size = 1.71, Left = CorwenLeft, Purse = new double[] { 389, 812, 1630, 2821, 4364 } },
            new Case { Id = "small hill, poor town", Attraction = 60, Tolerance = 0, Residents = 0.9, Size = 1.71, Left = CorwenLeft.Select(v => v / 2.0).ToArray(), Purse = new double[] { 389, 812, 1630, 2821, 4364 } },
        };

        private static string F(double v, string f = "0") => v.ToString(f, CultureInfo.InvariantCulture);

        private static double[] Spread(double[] points)
        {
            double[] at = { 0.1, 0.25, 0.5, 0.75, 0.9 };
            return Enumerable.Range(0, Guests).Select(i =>
            {
                double u = (i + 0.5) / Guests;
                int k = 0;
                while (k < 3 && u > at[k + 1])
                    k++;
                return Math.Max(0.0, points[k] + (points[k + 1] - points[k]) * (u - at[k]) / (at[k + 1] - at[k]));
            }).ToArray();
        }

        /// <summary>Rows: area, ticket, guests who accept it before and now in percent, the poorest and the richest tenth of the residents now, and
        /// the ticket money of 100 asked guests before and now.</summary>
        public static void Run()
        {
            // the game's own default numbers: the middle wage 2,000, the average purse 3,000
            SkiBudgetRules.Refs refs = SkiBudgetRules.RefsOf(2000, 3000);
            foreach (Case c in Cases)
            {
                double q = SkiWorthRules.DayWorth(c.Attraction);
                double[] res = Spread(c.Left).Select(v => SkiBudgetRules.Resident((int)(v / Math.Sqrt(c.Size)), 0, 1, refs)).ToArray();
                double[] tour = Spread(c.Purse).Select(v => SkiBudgetRules.Tourist((int)v, 1, refs)).ToArray();
                foreach (int price in new[] { 60, 100, 130, 160, 200, 250, 300, 400 })
                {
                    double P(double budget) => 100.0 * SkiDayRules.PriceFactor(price, c.Tolerance, SkiBudgetRules.GuestWorth(q, budget));
                    double now = c.Residents * res.Average(P) + (1.0 - c.Residents) * tour.Average(P);
                    Console.WriteLine(string.Join("\t", "BUDGET", c.Id, F(price), F(P(1.0)), F(now), F(P(res[Guests / 10])), F(P(res[9 * Guests / 10])), F(P(1.0) * price), F(now * price)));
                }
            }
        }
    }
}
#endif
