using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SkiResortMod.Systems;

namespace EconomyModel
{
    /// <summary>The model against numbers the mod logged in real cities. The logged numbers are measurements, so they
    /// stand here as they are; nothing in the model reads them but the city's own facts (price, staff, budget).</summary>
    internal static class Check
    {
        private static string F(double v, string f = "0") => v.ToString(f, CultureInfo.InvariantCulture);
        private static void Row(params string[] cells) => Console.WriteLine(string.Join("\t", cells));

        // the test city: the History [month] lines of a winter, November to June
        // the last row is a whole closed month: June in the log, July in the model (its trails hold a little longer in May)
        // calendar month, trails open in the morning of 21, lift charge with the bus, run upkeep, buildings, wages
        private static readonly (int month, int open, double lift, double run, double buildings, double wages)[] City =
        {
            (11, 0, 33269, 5039, 31915, 87500), (12, 1, 37689, 5986, 31915, 87500), (1, 4, 40319, 4669, 31915, 87500), (2, 21, 40319, 3624, 31915, 87500),
            (3, 19, 41035, 3319, 31915, 87500), (4, 13, 41035, 27, 31915, 87500), (5, 0, 26737, 0, 18179, 78600), (7, 0, 21565, 0, 18179, 29000),
        };

        // Mt Corwen, a whole year: guests a month, August to July
        private static readonly double[] CorwenGuests = { 14, 10, 633, 861, 777, 921, 862, 804, 886, 596, 13, 6 };

        /// <summary>The test city's prices and staff in that run: 57 of 65 places filled, and buildings billed at 0.925 of the catalog (the
        /// city's service budget; solved from the open and the closed month, which agree to a few units).</summary>
        public static readonly City TestCity = new City { Residents = 0.96, Ticket = 130, Staffed = 57.0 / 65.0, WagePerJob = 87500.0 / 57.0, Budget = 0.92507 };

        public static void Run(Climate normal, Climate corwen)
        {
            Resort large = Resort.All.First(r => r.Id == "large"), medium = Resort.All.First(r => r.Id == "medium");
#if RULES_113
            SnowYear s = SnowYear.Run(large, normal, 47.26, 0, 0, true);
            Year y = Money.Of(large, s, TestCity, Policy.Before("1.1.3"), 0, 0);
            foreach ((int month, int open, double lift, double run, double buildings, double wages) in City)
            {
                int m = month - 1;
                Row("CHECK-CITY", F(month), F(open), F(y.OpenAtEight[m]), F(lift), F(y.Lift[m] + y.Bus[m]), F(run), F(y.Run[m]), F(buildings), F(y.Buildings[m]), F(wages), F(y.Wages[m]));
            }
            // December 57 and January 217 guests, income 18,855 and 73,046 (winter-run-fixed, the lodge road repaired)
            Row("CHECK-GUESTS", "city", "57", "217", F(y.Guests[11]), F(y.Guests[0]), F(73046.0 / 217.0), F(y.Income(0) / y.Guests[0]), F(18855.0 / 57.0), F(y.Income(11) / y.Guests[11]));
            SnowYear c = SnowYear.Run(medium, corwen, 47.0, 0, 0, true);
            Year cy = Money.Of(medium, c, new City { Residents = 0.25, Ticket = 80 }, Policy.Before("1.1.3"), 0, 0);
            for (int k = 0; k < 12; k++)
            {
                int m = (7 + k) % 12;
                Row("CHECK-CORWEN", F(m + 1), F(CorwenGuests[k]), F(cy.Guests[m]), F(c.OpenHours(m)));
            }
#else
            GroomPlan two = SnowYear.PlanOf(large, 2, 1, out _);
            Row("CHECK-1.2", "groomed ha a night by 2 groomers", "11.6", F(two.DoneHa, "0.0"));
            Row("CHECK-1.2", "ha fed by 2 pumps at -9.7 C", "18.0", F(SnowCapacityRules.CapacityM2(2, -9.7f) / 10000.0, "0.0"));
            // one shed and two pump houses stand there, the bus depot at the 2,000 it cost in that month: 36,079 before and 36,829 after one groomer was bought
            double b = new[] { "grand", "aFrame", "mid", "summit", "hut" }.Sum(id => (double)SkiCatalog.Lodges.First(d => d.Id == id).Upkeep) + SkiCatalog.Schools[0].Upkeep +
                       3 * SkiCatalog.Patrols[0].Upkeep + SkiCatalog.Depots[0].PrefabUpkeep + SkiCatalog.Operations[0].Upkeep + 2 * SkiCatalog.Operations[1].Upkeep;
            Row("CHECK-1.2", "buildings a month", "36079", F(b * TestCity.Budget));
            Row("CHECK-1.2", "wages a month, 65 of 65 filled", "99900", F(65 * TestCity.WagePerJob));
            Row("CHECK-1.2", "buildings a month after one groomer was bought", "36829", F(b * TestCity.Budget + OperationsPrices.UnitUpkeep(true, 2, true)));
#endif
        }
    }
}
