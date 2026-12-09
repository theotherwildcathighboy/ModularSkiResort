// FinanceReferenceTests - tests for tests/ResortBatch: a midwinter month of reference resorts, computed from the catalog rows and the money
// rules, against the target bands: a mid-size resort runs about break-even to modestly positive at default prices, a small one may lose a
// little, a big well-run one profits, and a closed summer month costs a fraction of a winter one.
// One game month is one game day (daysPerYear 12), so a month bills wages and upkeep against one day of guests. The guest mix (who pays a
// ticket, holds a pass, takes a lesson, spends at the lodge) and the wage per job are measured at the field resort Mt Corwen in a February
// (513 guests: 389 tickets, 100 pass holders, 137 lessons, 474 lodge spends; 74 jobs cost 114,300). Building costs follow the running
// rows ResortParkRulesSystem writes to the prefabs (LodgeDef.Upkeep / Jobs).

using System;
using System.Collections.Generic;
using System.Globalization;
using SkiResortMod.Systems;

namespace ResortBatch
{
    public static class FinanceReferenceTests
    {
        private const string W = "finance";

        private const double PaidShare = 389.0 / 513.0;
        private const double PassShare = 100.0 / 513.0;
        private const double LessonShare = 137.0 / 513.0;
        private const double SpendShare = 474.0 / 513.0;
        private const double WagePerJob = 114300.0 / 74.0;

        private sealed class Resort
        {
            public string Name;
            public readonly List<(string type, double km)> Lifts = new List<(string, double)>();
            public double RunHaGroomed, RunHaLightsStep, RunHaCatTrack;
            public readonly List<string> Lodges = new List<string>();
            public readonly List<string> Merged = new List<string>();   // vanilla buildings merged at a lodge tier (no city upkeep of their own)
            public int Schools, Patrols, Depots;
            public double BusKm;
            public readonly List<(string lodge, double weight)> Arrivals = new List<(string, double)>();
        }

        private struct Month
        {
            public double Lifts, Runs, Upkeep, Jobs, Wages, Bus, Cost, PerGuest, Income, Net;
        }

        public static void Run(Func<bool, string, string, bool> check)
        {
            // The load-time write only lowers what a shipped prefab has and never adds a Workplace to one without.
            foreach (LodgeDef d in SkiCatalog.Lodges)
                check(d.Upkeep > 0 && d.Upkeep <= d.PrefabUpkeep && d.Jobs >= 0 && d.Jobs <= d.PrefabJobs && (d.PrefabJobs > 0 || d.Jobs == 0), W,
                      $"FR0 {d.Id}: running upkeep {d.Upkeep} / jobs {d.Jobs} within the prefab file's {d.PrefabUpkeep} / {d.PrefabJobs}");

            Resort mid = MidReference();
            Month m500 = Winter(mid, guests: 500, ticket: SkiMoneyRules.TicketPriceDefault);
            Month m450 = Winter(mid, guests: 450, ticket: SkiMoneyRules.TicketPriceDefault);
            Print(mid.Name + ", 500 guests", m500);
            Print(mid.Name + ", 450 guests", m450);
            check(m500.Net >= -10000 && m500.Net <= 25000, W,
                  $"FR1 mid-size reference at default prices, 500 guests: net {m500.Net:0} in -10,000..25,000 (about break-even)");
            check(m450.Net >= -20000 && m450.Net <= m500.Net, W,
                  $"FR2 the same resort on a quieter month (450 guests): net {m450.Net:0}, a small loss at most (>= -20,000)");
            check(m500.Lifts <= 0.3 * m500.Cost && m500.Wages <= 0.5 * m500.Cost, W,
                  $"FR3 no single line dominates: lifts {m500.Lifts:0} <= 30 %, wages {m500.Wages:0} <= 50 % of {m500.Cost:0}");

            Resort small = Small();
            Month s150 = Winter(small, guests: 150, ticket: SkiMoneyRules.TicketPriceDefault);
            Month s100 = Winter(small, guests: 100, ticket: SkiMoneyRules.TicketPriceDefault);
            Print(small.Name + ", 150 guests", s150);
            Print(small.Name + ", 100 guests", s100);
            check(s150.Net >= -15000 && s150.Net <= 15000 && s100.Net >= -15000, W,
                  $"FR4 a small resort may lose a little: net {s150.Net:0} at 150 guests, {s100.Net:0} at 100 (both >= -15,000, never a windfall)");

            Resort big = Big();
            Month b = Winter(big, guests: 1000, ticket: SkiMoneyRules.TicketPriceDefault);
            Print(big.Name + ", 1,000 guests", b);
            check(b.Net >= 30000, W, $"FR5 a big, busy resort profits: net {b.Net:0} >= 30,000");
            check(b.Net / 1000.0 > m500.Net / 500.0, W, "FR6 net per guest grows with size (big beats mid)");

            Resort corwen = CorwenAsBuilt();
            Month c = Winter(corwen, guests: 500, ticket: 135);
            Print(corwen.Name + " at a 135 ticket, 500 guests", c);
            check(c.Net >= -45000, W,
                  $"FR7 the field resort as built (three lodges that sell nothing, a merged hotel) at its 135 ticket: net {c.Net:0} >= -45,000 " +
                  "(was about -147,000)");

            Month summer = Summer(mid);
            Print(mid.Name + ", closed summer month", summer);
            check(summer.Cost <= 30000 && summer.Cost <= m500.Cost / 3.0, W,
                  $"FR8 a closed summer month costs {summer.Cost:0}: at most 30,000 and a third of the winter month ({m500.Cost:0})");
        }

        /// <summary>Mt Corwen's hill (two fixed grips, a detachable, a gondola and a tram, 5.8 km; its runs) with the lodges a mid-size
        /// resort needs: a Grand and an A-frame at the road, a hut on the hill, the school, three patrols and a ski bus.</summary>
        private static Resort MidReference()
        {
            var r = new Resort { Name = "mid-size reference" };
            AddCorwenHill(r);
            r.Lodges.AddRange(new[] { "grand", "aFrame", "hut" });
            r.Schools = 1;
            r.Patrols = 3;
            r.Depots = 1;
            r.BusKm = 3.16;
            r.Arrivals.Add(("grand", 0.35));
            r.Arrivals.Add(("aFrame", 0.65));
            return r;
        }

        /// <summary>Mt Corwen as the field save holds it: the mid-size reference plus a chalet and a summit lodge (no ski-day target, so no
        /// spend) and a vanilla hotel merged at the Grand tier.</summary>
        private static Resort CorwenAsBuilt()
        {
            Resort r = MidReference();
            r.Name = "Mt Corwen as built";
            r.Lodges.AddRange(new[] { "mid", "summit" });
            r.Merged.Add("grand");
            return r;
        }

        private static Resort Small()
        {
            var r = new Resort { Name = "small (one fixed grip, A-frame, school)" };
            r.Lifts.Add(("fixedGrip", 1.0));
            r.RunHaGroomed = 6.0;
            r.Lodges.Add("aFrame");
            r.Schools = 1;
            r.Patrols = 1;
            r.Arrivals.Add(("aFrame", 1.0));
            return r;
        }

        private static Resort Big()
        {
            var r = new Resort { Name = "big (8 lifts, two Grands)" };
            for (int i = 0; i < 4; i++) r.Lifts.Add(("detachable", 1.2));
            for (int i = 0; i < 2; i++) r.Lifts.Add(("gondola", 1.8));
            for (int i = 0; i < 2; i++) r.Lifts.Add(("fixedGrip", 0.8));
            r.RunHaGroomed = 32.0;
            r.RunHaLightsStep = 12.0;
            r.RunHaCatTrack = 12.0;
            r.Lodges.AddRange(new[] { "grand", "grand", "summit", "hut", "hut" });
            r.Schools = 1;
            r.Patrols = 4;
            r.Depots = 2;
            r.BusKm = 3.0;
            r.Arrivals.Add(("grand", 1.0));
            return r;
        }

        /// <summary>The field log's hill: fixed grips 1.691 km together, detachable 1.1525, gondola 1.664, tram 1.334; grooming 18.6 ha,
        /// lights 7.8 ha, cat tracks 7.7 ha (6,295 a month).</summary>
        private static void AddCorwenHill(Resort r)
        {
            r.Lifts.Add(("fixedGrip", 0.8455));
            r.Lifts.Add(("fixedGrip", 0.8455));
            r.Lifts.Add(("detachable", 1.1525));
            r.Lifts.Add(("gondola", 1.664));
            r.Lifts.Add(("tram", 1.334));
            r.RunHaGroomed = 18.6;
            r.RunHaLightsStep = 7.8;
            r.RunHaCatTrack = 7.7;
        }

        private static Month Winter(Resort r, int guests, int ticket)
        {
            var m = new Month();
            foreach ((string type, double km) in r.Lifts)
            {
                LiftTypeDef d = LiftType(type);
                m.Lifts += SkiMoneyRules.LiftRate(SkiMoneyRules.LiftBilling.Full, (float)(km * 1000.0), d.FixedPerMonth, d.PerKmPerMonth);
            }
            m.Runs = (r.RunHaGroomed + r.RunHaCatTrack) * SkiRunUpkeepRates.GroomedPerHaMonth + r.RunHaLightsStep * SkiRunUpkeepRates.LightsStepPerHaMonth;
            foreach (string id in r.Lodges)
            {
                LodgeDef d = Lodge(id);
                m.Upkeep += d.Upkeep;
                m.Jobs += d.Jobs + d.SignJobs;
            }
            foreach (string id in r.Merged)
            {
                LodgeDef d = Lodge(id);
                m.Upkeep += d.Upkeep;   // the merge fee: the tier's upkeep less the building's own city upkeep (a hotel has none)
                m.Jobs += d.Jobs + d.SignJobs;
            }
            m.Upkeep += r.Schools * SkiCatalog.Schools[0].Upkeep + r.Patrols * SkiCatalog.Patrols[0].Upkeep + r.Depots * SkiCatalog.Depots[0].Upkeep;
            m.Jobs += r.Schools * SkiCatalog.Schools[0].Jobs + r.Patrols * (SkiCatalog.Patrols[0].Jobs + SkiCatalog.Patrols[0].SignJobs);
            m.Wages = m.Jobs * WagePerJob;
            m.Bus = r.Depots * SkiBusRules.MonthlyBill((float)(r.BusKm * 1000.0));
            m.Cost = m.Lifts + m.Runs + m.Upkeep + m.Wages + m.Bus;

            double spend = 0;
            foreach ((string lodge, double weight) in r.Arrivals)
                spend += weight * SkiMoneyRules.LodgeSpendOf(SkiMoneyRules.LodgeSpendDefault, Lodge(lodge).SpendMultiplier, ticket);
            m.PerGuest = PaidShare * ticket
                         + PassShare * SkiPassRules.DestFee(SkiMoneyRules.PassPriceDefault, ticket)
                         + (r.Schools > 0 ? LessonShare * SkiMoneyRules.LessonPrice(SkiMoneyRules.LessonMultiplierDefault, ticket) : 0)
                         + SpendShare * spend;
            m.Income = guests * m.PerGuest;
            m.Net = m.Income - m.Cost;
            return m;
        }

        /// <summary>No counted run: stopped lifts bill their reduced share (a shuttle half), lodges and the school close (a tenth of the
        /// upkeep, no wages, a closed hut's carried jobs leave the sign), patrols keep their staff, the depot and the coach still bill, and
        /// unsnowed runs bill nothing.</summary>
        private static Month Summer(Resort r)
        {
            var m = new Month();
            foreach ((string type, double km) in r.Lifts)
            {
                LiftTypeDef d = LiftType(type);
                float share = d.Mover == MoverKind.Shuttle ? SkiMoneyRules.ShuttleNoOpenRunShare : SkiMoneyRules.LiftReducedShare;
                m.Lifts += SkiMoneyRules.LiftRate(SkiMoneyRules.LiftBilling.NoOpenRun, (float)(km * 1000.0), d.FixedPerMonth, d.PerKmPerMonth, share);
            }
            foreach (string id in r.Lodges)
                m.Upkeep += 0.1 * Lodge(id).Upkeep;
            m.Upkeep += r.Schools * 0.1 * SkiCatalog.Schools[0].Upkeep + r.Patrols * SkiCatalog.Patrols[0].Upkeep + r.Depots * SkiCatalog.Depots[0].Upkeep;
            m.Jobs = r.Patrols * (SkiCatalog.Patrols[0].Jobs + SkiCatalog.Patrols[0].SignJobs);
            m.Wages = m.Jobs * WagePerJob;
            m.Bus = r.Depots * SkiBusRules.MonthlyBill((float)(r.BusKm * 1000.0));
            m.Cost = m.Lifts + m.Upkeep + m.Wages + m.Bus;
            m.Net = -m.Cost;
            return m;
        }

        private static LiftTypeDef LiftType(string id)
        {
            foreach (LiftTypeDef d in SkiCatalog.Lifts)
                if (d.Id == id)
                    return d;
            throw new ArgumentException("no lift type " + id);
        }

        private static LodgeDef Lodge(string id)
        {
            foreach (LodgeDef d in SkiCatalog.Lodges)
                if (d.Id == id)
                    return d;
            throw new ArgumentException("no lodge " + id);
        }

        private static void Print(string name, Month m)
        {
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "INFO  {0}: {1}: lifts {2:0}, runs {3:0}, upkeep {4:0}, {5:0} jobs = wages {6:0}, bus {7:0}; cost {8:0}; income {9:0} ({10:0} a guest); net {11:0}",
                W, name, m.Lifts, m.Runs, m.Upkeep, m.Jobs, m.Wages, m.Bus, m.Cost, m.Income, m.PerGuest, m.Net));
        }
    }
}
