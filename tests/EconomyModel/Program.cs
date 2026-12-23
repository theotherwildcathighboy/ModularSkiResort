// The offline year of a ski resort's money. Run: node tools/economy-model.js (from the repo root), which builds this host on two sets of
// rule files (this tree, and tag v1.1.3) and prints the tables. One run prints tab-separated rows, the first field names the table.
//
// What is real: the snow of every trail (TrailSnowRules.Step on the climate CSVs), the open bars, the shed and pump capacity, the season
// states of lifts and lodges, every rate and price (SkiCatalog, SkiMoneyRules, OperationsPrices, ...), the chance curve of the guests.
// What is assumed: how many guests a full day has (Resort.FullGuests) and who they are (City). Those depend on the city.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SkiResortMod.Systems;

namespace EconomyModel
{
    internal static class Program
    {
#if RULES_113
        private const string Rules = "1.1.3";
#else
        private const string Rules = "1.2";
#endif

        private static readonly City City = new City();

        private static string F(double v, string f = "0") => double.IsNaN(v) ? "-" : v.ToString(f, CultureInfo.InvariantCulture);
        private static void Row(params string[] cells) => Console.WriteLine(string.Join("\t", cells));

        private static void YearRow(string table, Resort r, Climate c, double lat, string setup, int g, int p, SnowYear s, Year y, Policy pol)
        {
            Row(table, Rules, r.Id, c.Id, F(lat), setup, F(g), F(p), pol.Id, F(Enumerable.Range(0, 12).Sum(m => s.OpenHours(m)) / 24.0, "0.0"), F(y.Guests.Sum()),
                F(y.IncomeYear), F(y.Lift.Sum()), F(y.Run.Sum()), F(y.Buildings.Sum()), F(y.Ops.Sum()), F(y.Wages.Sum()), F(y.Bus.Sum()), F(y.CostYear), F(y.Net),
                F(Money.OpsBuild(pol, g, p)), F(y.ClosedMonths), F(y.ClosedCost), F(s.GroomedShare, "0.00"), F(s.FedShare, "0.00"), F(Money.Presale(r, City)));
        }

        private static void Main(string[] args)
        {
            string dir = args[0];
            var climates = new[]
            {
                Climate.Load(dir, "mild", "mild (Temperate River Delta)", "TemperateRiverDeltaClimate.csv"),
                Climate.Load(dir, "normal", "normal (Continental Mountain Village)", "ContinentalMountainVillageClimate.csv"),
                Climate.Load(dir, "snowy", "snowy (Continental Lakeland)", "ContinentalLakelandClimate.csv"),
                Climate.Load(dir, "polar", "cold and dry (Polar Twin Mountain)", "PolarTwinMountainClimate.csv"),
            };
            Check.Run(climates[1], Climate.Load(dir, "corwen", "Corwen, field calibrated", "CorwenFieldCalibratedClimate.csv"));
            foreach (Resort r in Resort.All)
                foreach (Climate c in climates)
                    foreach (double lat in new[] { 47.0, 60.0 })
                        foreach ((string setup, int g, int p, bool free, int nights) in Setups(r))
                        {
                            SnowYear s = SnowYear.Run(r, c, lat, g, p, free, nights);
                            foreach (Policy pol in Policies())
                            {
                                Year y = Money.Of(r, s, City, pol, g, p);
                                YearRow("YEAR", r, c, lat, setup, g, p, s, y, pol);
                                if (lat == 47.0 && (setup == "enough" || setup == "all" || setup == "none") && (pol.Id == "today" || pol.Id == "proposal"))
                                    for (int m = 0; m < 12; m++)
                                        Row("MONTH", Rules, r.Id, c.Id, setup, pol.Id, F(m + 1), F(s.OpenHours(m)), F(y.Guests[m]), F(y.Income(m)), F(y.Lift[m]), F(y.Run[m]),
                                            F(y.Buildings[m]), F(y.Ops[m]), F(y.Wages[m]), F(y.Bus[m]), F(y.Income(m) - y.Cost(m)), F(s.Sun[m].Sunset, "0.0"));
                            }
                            // what the city decides: the guests of a full day and who they are; and the sun
                            if (setup == "2nd night" || setup == "half" || setup == "many")
                                continue;
                            foreach (double scale in new[] { 0.5, 1.0, 1.5, 2.0 })
                                foreach (double residents in new[] { 0.25, 0.96 })
                                    foreach (Policy pol in Policies().Where(q => q.Id == "today" || q.Id == "proposal"))
                                    {
                                        var city = new City { GuestScale = scale, Residents = residents };
                                        Year y = Money.Of(r, s, city, pol, g, p);
                                        Row("SENS", Rules, r.Id, c.Id, F(lat), setup, pol.Id, F(scale, "0.0"), F(residents, "0.00"), F(y.Guests.Sum()), F(y.IncomeYear), F(y.Net), F(Money.OpsBuild(pol, g, p)));
                                    }
                        }
            // the hours guests set out in, against a 16:30 close
            foreach (double lat in new[] { 47.0, 60.0 })
                for (int m = 0; m < 12; m++)
                {
                    Daylight sun = DaylightRules.OfGameDay(2028, m / 12.0, 12, lat, 0.0);
                    Row("SUN", Rules, F(lat), F(m + 1), F(sun.Sunrise, "0.00"), F(sun.Sunset, "0.00"), F(Money.SetOutHours(sun) / Money.BaseHours, "0.00"));
                }
#if !RULES_113
            // lights on every groomed trail: the lifts run to 22:00
            foreach (Resort r in Resort.All)
                foreach (double lat in new[] { 47.0, 60.0 })
                    foreach (bool lit in new[] { false, true })
                    {
                        int g = SnowYear.GroomersFor(r), p = SnowYear.PumpsFor(r);
                        SnowYear s = SnowYear.Run(r, climates[2], lat, g, p, false, 1, lit);
                        foreach (double residents in new[] { 0.25, 0.5, 0.96 })
                        {
                            Year y = Money.Of(r, s, new City { Residents = residents }, new Policy(), g, p);
                            Row("LIGHT", Rules, r.Id, F(lat), lit ? "lit" : "unlit", F(residents, "0.00"), F(y.Guests.Sum()), F(y.IncomeYear), F(y.Run.Sum()), F(y.Net),
                                F(r.Trails.Where(t => t.Groomed).Sum(t => SkiRunFees.LightsStepBase + SkiRunFees.LightsStepPerHa * t.Ha)));
                        }
                    }
#endif
        }

        private static IEnumerable<Policy> Policies()
        {
            yield return new Policy();
#if !RULES_113
            double[] demand = { 1.00, 0.95, 0.85, 0.75 };   // docs OPERATIONS section 3
            yield return new Policy { Id = "ops off", OpsClosedShare = Money.VanillaInactive };
            yield return new Policy { Id = "demand", Demand = demand };
            yield return new Policy { Id = "patrol off", PatrolSeasonal = true };
            yield return new Policy { Id = "lift off", LiftClosedShare = Money.VanillaInactive };
            yield return new Policy { Id = "bus off", BusClosedShare = Money.VanillaInactive };
            yield return new Policy { Id = "spring", SpringEnds = true };
            yield return new Policy { Id = "waiting", WaitingHalf = true };
            yield return new Policy { Id = "units", GroomerBuy = 30000, GroomerUpkeep = 500, PumpBuy = 30000, PumpUpkeep = 500 };
            yield return new Policy
            {
                Id = "proposal", Demand = demand, OpsClosedShare = Money.VanillaInactive, PatrolSeasonal = true, LiftClosedShare = Money.VanillaInactive,
                BusClosedShare = Money.VanillaInactive, WaitingHalf = true,
            };
            yield return new Policy
            {
                Id = "with units", Demand = demand, OpsClosedShare = Money.VanillaInactive, PatrolSeasonal = true, LiftClosedShare = Money.VanillaInactive,
                BusClosedShare = Money.VanillaInactive, WaitingHalf = true, GroomerBuy = 30000, GroomerUpkeep = 500, PumpBuy = 30000, PumpUpkeep = 500,
            };
            yield return new Policy
            {
                Id = "with spring", Demand = demand, OpsClosedShare = Money.VanillaInactive, PatrolSeasonal = true, LiftClosedShare = Money.VanillaInactive,
                BusClosedShare = Money.VanillaInactive, WaitingHalf = true, SpringEnds = true,
            };
#endif
        }

        private static IEnumerable<(string, int, int, bool, int)> Setups(Resort r)
        {
#if RULES_113
            yield return ("all", 0, 0, true, 1);
#else
            int g = SnowYear.GroomersFor(r), p = SnowYear.PumpsFor(r);
            yield return ("none", 0, 0, false, 1);
            yield return ("shed", g, 0, false, 1);
            yield return ("pumps", 0, p, false, 1);
            yield return ("2nd night", SnowYear.GroomersFor(r, 2), 0, false, 2);
            if (g > 1 || p > 1)
                yield return ("half", (g + 1) / 2, (p + 1) / 2, false, 1);
            yield return ("enough", g, p, false, 1);
            yield return ("many", 2 * g, 2 * p, false, 1);
#endif
        }
    }
}
