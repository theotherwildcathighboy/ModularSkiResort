// FinanceReferenceTests - tests for tests/ResortBatch: a midwinter month of reference resorts, computed from the catalog rows and the money
// rules, against the target bands: a mid-size resort runs about break-even to modestly positive at default prices, a small one may lose a
// little, a big well-run one profits, and a closed summer month costs a fraction of a winter one.
// One game month is one game day (daysPerYear 12), so a month bills wages and upkeep against one day of guests. The guest mix (who pays a
// ticket, holds a pass, takes a lesson, spends at the lodge) and the wage per job are measured at the field resort Mt Corwen in a February
// (513 guests: 389 tickets, 100 pass holders, 137 lessons, 474 lodge spends; 74 jobs cost 114,300). Building costs follow the running
// rows ResortParkRulesSystem writes to the prefabs (LodgeDef.Upkeep / Jobs).
// r51 re-anchor: the first in-game month on the r44 rules (r45-check, Mt Corwen February 2028, ticket 135) measured 784 guests (595 tickets,
// 129 destination-pass fees, 199 lessons, 727 lodge spenders) and income 201,753 = tickets 80,325 + pass 17,415 + lessons 40,397 + lodge
// spend 63,616: 257 a guest against this model's 232. Every cost line matched. The shares barely moved; the gap was (1) the pass fee
// (the field's pass price 960 puts the fee at the ticket, 135; the model used a pass price of 400, a fee of 100), (2) the arrival mix (the
// Grand takes about 75 % of the arrivals, its share of the two road lodges' ski-day capacity 1080 : 360, not the 35 % assumed) and
// (3) the lunch on the hill, which was rare (28 of 737 spends, not the lunch simulation's 49 %), so most lunch is booked at the
// arrival lodge's tier (34.4 each, as the model gives at a 75 % Grand mix).
// r44 lunch spend: the lodge spend splits into the arrival part (at the arrival lodge) and the lunch part (SkiMoneyRules.LunchSpendPercent,
// at the lodge where the guest lunches on the hill, else at the arrival lodge). LunchRate and each resort's Lunches (where the lunches
// go) come from the lunch simulation on the real Corwen link table (docs: R12-LUNCH2 "400 skiers, asked" shares, R14-LUNCH3 lunches a day).

using System;
using System.Collections.Generic;
using System.Globalization;
using SkiResortMod.Systems;

namespace ResortBatch
{
    public static class FinanceReferenceTests
    {
        private const string W = "finance";

        // r51: the mix, from the r45 measurement of Mt Corwen, February 2028 (784 guests; docs/research/field/2026-12-09/r45-check).
        // Before: 389 / 100 / 137 / 474 of 513 (the r43 month).
        private const double MeasuredGuests = 784.0;
        private const double PaidShare = 595.0 / MeasuredGuests;        // tickets paid (46 more could not pay)
        private const double PassShare = 129.0 / MeasuredGuests;        // destination-pass fees paid (17,415 at 135 each); 143 holders in all
        private const double LessonShare = 199.0 / MeasuredGuests;      // lessons taken (40,397 = 203 each at 1.5 x the 135 ticket)
        private const double SpendShare = 727.0 / MeasuredGuests;       // lodge spenders (63,616 = 87.5 each)
        private const double WagePerJob = 114300.0 / 74.0;
        /// <summary>The share of those spenders who still can pay at the raised lodge spend. An estimate, not measured: the money of vanilla
        /// tourist households (0 to 2,000 each, HouseholdInitializeSystem) after the tickets and lessons of the party gives 5 % fewer
        /// spenders than at the old spend. The measured months had far fewer guests short of money than that model, so it is on the safe side.</summary>
        private const double StillSpends = 0.95;
        /// <summary>The lodge spend of the measured months: option 30, tiers 1 / 1.5 / 3.</summary>
        private const int OldSpendDefault = 30;
        private static readonly Dictionary<string, float> OldSpendMultiplier = new Dictionary<string, float>
        {
            { "aFrame", 1f }, { "hut", 1f }, { "mid", 1.5f }, { "summit", 3f }, { "grand", 3f },
        };
        /// <summary>The field resort's pass price option (the plan's early price 960 at the 135 ticket): the destination fee is
        /// min(ticket, price / 4) = 135. The reference resorts at default prices take PassPriceDefault, the automatic price at the default ticket.</summary>
        private const int CorwenPassPrice = 960;
        /// <summary>r51: the measured February 2028 month at Corwen (income 201,753 of 784 guests; spend 63,616 of 727 spenders; net), FR13.</summary>
        private const double MeasuredPerGuest = 201753.0 / MeasuredGuests;
        private const double MeasuredSpendPerSpender = 63616.0 / 727.0;
        private const double MeasuredNet = 59114.0;
        /// <summary>r51: the share of guests who lunch on the hill, measured at Corwen in February 2028: 28 of 737 spends (the ticket dump's
        /// "on the hill 28 +595"; the other 402 lunches were booked at the arrival lodge, 34.4 each). The lunch simulation said 49 % (below).</summary>
        private const double LunchRate = 28.0 / 737.0;
        /// <summary>r44: the lunch simulation's real Corwen table at 400 skiers, 195 lunches a day (TakerPermille 775, about a quarter of the
        /// takers too late). The field did not match it (r51: 3.8 %); kept for FR10 / FR11, which hold the totals nearly independent of it.</summary>
        private const double SimLunchRate = 195.0 / 400.0;
        /// <summary>r43's mid-size reference net at 500 guests (the band FR1b keeps it in).</summary>
        private const double R43MidNet = 953.0;
        /// <summary>r43's Corwen-as-built net at a 135 ticket, 500 guests.</summary>
        private const double R43CorwenNet = -27665.0;

        /// <summary>The job numbers of the time when the lifts had no staff. The measured months ran on them, so the bands held against a measurement or
        /// against the first tuned net use the month at these numbers (Month.NetBefore / CostBefore).</summary>
        private static readonly Dictionary<string, int> JobsWithoutLiftStaff = new Dictionary<string, int>
        {
            { "aFrame", 2 }, { "hut", 2 }, { "mid", 6 }, { "summit", 4 }, { "grand", 10 }, { "school", 4 },
        };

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
            // r44: where the lunches on the hill go (weights sum to 1; merged buildings take no lunch)
            public readonly List<(string lodge, double weight)> Lunches = new List<(string, double)>();
        }

        private struct Month
        {
            public double Lifts, Runs, Upkeep, Jobs, LiftJobs, Wages, Bus, Cost, PerGuest, Spend, Income, Net;
            public double JobsBefore, NetBefore, CostBefore;   // the same month on JobsWithoutLiftStaff
            public Dictionary<string, double> LodgeSpend;   // r44: the month's lodge spend income per lodge id
        }

        public static void Run(Func<bool, string, string, bool> check)
        {
            // The load-time write only lowers what a shipped prefab has and never adds a Workplace to one without.
            foreach (LodgeDef d in SkiCatalog.Lodges)
                check(d.Upkeep > 0 && d.Upkeep <= d.PrefabUpkeep && d.Jobs >= 0 && d.Jobs <= d.PrefabJobs && (d.PrefabJobs > 0 || d.Jobs == 0), W,
                      $"FR0 {d.Id}: running upkeep {d.Upkeep} / jobs {d.Jobs} within the prefab file's {d.PrefabUpkeep} / {d.PrefabJobs}");

            // Two versions of a month: "old" books the lodge spend of the measured months (NetBefore: their jobs too, Net: today's jobs), the
            // other one today's spend and jobs. The bands tuned on or held against a measured month read the old one's NetBefore.
            Resort mid = MidReference();
            Month m500 = Winter(mid, guests: 500, ticket: SkiMoneyRules.TicketPriceDefault), old500 = Old(mid, 500, SkiMoneyRules.TicketPriceDefault);
            Month m450 = Winter(mid, guests: 450, ticket: SkiMoneyRules.TicketPriceDefault), old450 = Old(mid, 450, SkiMoneyRules.TicketPriceDefault);
            Print(mid.Name + ", 500 guests", m500, old500);
            Print(mid.Name + ", 450 guests", m450, old450);
            check(old500.NetBefore >= -10000 && old500.NetBefore <= 25000, W,
                  $"FR1 mid-size reference at default prices, 500 guests, old jobs and spend: net {old500.NetBefore:0} in -10,000..25,000 (about break-even)");
            check(old450.NetBefore >= -20000 && old450.NetBefore <= old500.NetBefore, W,
                  $"FR2 the same resort on a quieter month (450 guests), old jobs and spend: net {old450.NetBefore:0}, a small loss at most (>= -20,000)");
            check(m500.Lifts <= 0.3 * m500.Cost && m500.Wages <= 0.6 * m500.Cost, W,
                  $"FR3 no single line dominates: lifts {m500.Lifts:0} <= 30 %, wages {m500.Wages:0} <= 60 % of {m500.Cost:0} (r257: 50 % before the lifts had staff)");

            Resort small = Small();
            Month s150 = Winter(small, guests: 150, ticket: SkiMoneyRules.TicketPriceDefault);
            Month s100 = Winter(small, guests: 100, ticket: SkiMoneyRules.TicketPriceDefault);
            Month oldS150 = Old(small, 150, SkiMoneyRules.TicketPriceDefault), oldS100 = Old(small, 100, SkiMoneyRules.TicketPriceDefault);
            Print(small.Name + ", 150 guests", s150, oldS150);
            Print(small.Name + ", 100 guests", s100, oldS100);
            check(s150.Net >= -15000 && s150.Net <= 15000 && s100.Net >= -15000, W,
                  $"FR4 a small resort may lose a little: net {s150.Net:0} at 150 guests, {s100.Net:0} at 100 (both >= -15,000, never a windfall)");

            Resort big = Big();
            Month b = Winter(big, guests: 1000, ticket: SkiMoneyRules.TicketPriceDefault);
            Month oldB = Old(big, 1000, SkiMoneyRules.TicketPriceDefault);
            Print(big.Name + ", 1,000 guests", b, oldB);
            check(oldB.NetBefore >= 30000 && b.Net >= 30000, W, $"FR5 a big, busy resort profits: net {b.Net:0} >= 30,000 (old jobs and spend: {oldB.NetBefore:0})");
            check(b.Net / 1000.0 > m500.Net / 500.0, W, "FR6 net per guest grows with size (big beats mid)");

            Resort corwen = CorwenAsBuilt();
            Month c = Winter(corwen, guests: 500, ticket: 135, passPrice: CorwenPassPrice);
            Month oldC = Old(corwen, 500, 135, CorwenPassPrice);
            Print(corwen.Name + " at a 135 ticket, 500 guests", c, oldC);
            check(oldC.NetBefore >= -45000, W,
                  $"FR7 (old jobs and spend) the field resort as built (a chalet and a summit that only sell lunch, a merged hotel) at its 135 ticket: net {oldC.NetBefore:0} >= -45,000 " +
                  "(was about -147,000; r51: at 500 guests, not the measured 784, a month at the field mix is about -15,000)");
            PrintSpend(corwen.Name, c, WholeAtArrival(corwen, 500, 135));

            // FR13 (r51) the measured month: Corwen as built at its 784 February guests, 135 ticket, pass price 960. The field measured income
            // 257 a guest (201,753), lodge spend 87.5 a spender, net +59,114 (r45-check). The band keeps the model honest both ways.
            // The measured month ran on the old jobs and the old lodge spend, so f784 is the old month.
            Month f784 = Old(corwen, 784, 135, CorwenPassPrice), now784 = Winter(corwen, guests: 784, ticket: 135, passPrice: CorwenPassPrice);
            Print(corwen.Name + " at a 135 ticket, 784 guests (the measured February)", now784, f784);
            check(Math.Abs(f784.PerGuest / MeasuredPerGuest - 1.0) <= 0.04, W,
                  $"FR13a Corwen as built, 784 guests: income {f784.PerGuest:0} a guest within 4 % of the measured {MeasuredPerGuest:0}");
            double spendPerSpender = f784.Spend / (784 * SpendShare);
            check(Math.Abs(spendPerSpender / MeasuredSpendPerSpender - 1.0) <= 0.05, W,
                  $"FR13b Corwen as built: lodge spend {spendPerSpender:0.0} a spender within 5 % of the measured {MeasuredSpendPerSpender:0.0}");
            check(f784.NetBefore >= 20000 && f784.NetBefore <= 80000, W,
                  $"FR13c Corwen as built, 784 guests, on the jobs the measured month had: net {f784.NetBefore:0} in +20,000..+80,000 (measured {MeasuredNet:0}: the " +
                  $"cost lines matched, wages {f784.JobsBefore * WagePerJob:0} vs 67,400, cost {f784.CostBefore:0} vs 142,639)");
            check(Math.Abs(f784.CostBefore / 142639.0 - 1.0) <= 0.03, W,
                  $"FR13d Corwen as built, the same jobs: month cost {f784.CostBefore:0} within 3 % of the measured 142,639");

            // r44: the split moves the spend to where it happens. At the mid-size reference it stays within 10,000 of r43's tune.
            check(Math.Abs(old500.NetBefore - R43MidNet) <= 10000, W,
                  $"FR1b mid-size reference with the lunch split (old jobs and spend): net {old500.NetBefore:0} within 10,000 of r43's {R43MidNet:0}");
            // FR9 a lunch-only lodge earns: Corwen's chalet and summit have no arrivals and earn from the lunches they sell; the arrival
            // lodges keep the arrival part. Revert the split (LunchSpendOf 0, ArrivalSpendOf the whole spend) and the chalet earns 0.
            double chalet = c.LodgeSpend.TryGetValue("mid", out double cv) ? cv : 0, summit = c.LodgeSpend.TryGetValue("summit", out double sv) ? sv : 0;
            check(chalet > 0 && summit > 0, W,
                  $"FR9 lunch-only lodges earn at Corwen: chalet {chalet:0}, summit {summit:0} a month (r43: 0 and 0)");
            int aFrameArrival = SkiMoneyRules.ArrivalSpendOf(SkiMoneyRules.LodgeSpendDefault, Lodge("aFrame").SpendMultiplier, 100, true);
            int summitLunch = SkiMoneyRules.LunchSpendOf(SkiMoneyRules.LodgeSpendDefault, Lodge("summit").SpendMultiplier, 100);
            check(aFrameArrival == 48 && summitLunch == 56, W,
                  $"FR9b a guest arriving at the A-frame who lunches at the summit pays {aFrameArrival} + {summitLunch} = {aFrameArrival + summitLunch} " +
                  "(48 + 56 = 104)");
            check(oldC.NetBefore > R43CorwenNet, W,
                  $"FR7b Corwen as built earns more with lunch booked where it is eaten (old jobs and spend): net {oldC.NetBefore:0} > r43's {R43CorwenNet:0}");
            // FR10 a one-lodge resort earns what r43 tuned, at any lunch rate: the arrival part + the lunch part at one lodge = the whole spend.
            double whole = WholeAtArrival(small, 150, SkiMoneyRules.TicketPriceDefault);
            bool same = true;
            foreach (double rate in new[] { 0.0, LunchRate, SimLunchRate, 0.775, 1.0 })
                same &= Math.Abs(SpendOf(Winter(small, 150, SkiMoneyRules.TicketPriceDefault, rate)) - whole) < 0.01;
            check(same, W, $"FR10 the one-lodge resort's lodge spend is {whole:0} a month at lunch rates 0, {LunchRate:0.00}, {SimLunchRate:0.00}, 0.78 and 1 (r43: the same)");
            // FR11 lunch-rate sensitivity. r51: with the measured Grand-heavy arrivals (75 %), a lunch on the hill is booked at a lower tier
            // (hut, chalet, A-frame) than the Grand the guest arrived at, so each hill lunch costs the resort income: net falls about 3,500 at
            // 500 guests from no lunch on the hill to the takers share (0.775). Held under 5,000 (r43: 3,000). The measured rate 3.8 % moves it by
            // under 300; the lunch simulation said 49 % and the field did not show it.
            double c0 = Winter(corwen, 500, 135, 0.0, CorwenPassPrice).Net, c1 = Winter(corwen, 500, 135, 0.775, CorwenPassPrice).Net;
            double m0 = Winter(mid, 500, SkiMoneyRules.TicketPriceDefault, 0.0).Net, m1 = Winter(mid, 500, SkiMoneyRules.TicketPriceDefault, 0.775).Net;
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "INFO  {0}: lunch rate 0 / {1:0.00} / 0.775: Corwen {2:0} / {3:0} / {4:0}, mid-size {5:0} / {6:0} / {7:0}",
                W, LunchRate, c0, c.Net, c1, m0, m500.Net, m1));
            check(Math.Abs(c1 - c0) < 5000 && Math.Abs(m1 - m0) < 5000 && Math.Abs(c.Net - c0) < 1000 && Math.Abs(m500.Net - m0) < 1000, W,
                  $"FR11 lunch-rate sensitivity: Corwen {c0:0} .. {c1:0}, mid-size {m0:0} .. {m1:0} (rate 0 .. 0.775)");

            LunchWiring(check);

            Month summer = Summer(mid);
            Print(mid.Name + ", closed summer month", summer, summer);
            // The summer tram runs for sightseers and bills in full (about +5,300 over its old half share).
            // The caps moved with it: 30,000 to 32,500, a third of the winter month to 36 %.
            // The tram's three jobs stay in summer, +4,600: the cap is 32,500 without them and 37,500 with them (the 36 % of the winter month held).
            check(summer.CostBefore <= 32500 && summer.Cost <= 37500 && summer.Cost <= m500.Cost * 0.36, W,
                  $"FR8 a closed summer month costs {summer.Cost:0}: at most 37,500 (r117: the running tram in full, r257: its staff) and 36 % of the winter month ({m500.Cost:0})");

            // FR14 the raised lodge spend pays for the staff: at default prices the small and the mid-size resort run about break-even or better,
            // with the StillSpends allowance in. On the old spend the same staff put both at a loss.
            check(oldS150.Net < 0 && s150.Net >= 0 && s150.Net <= 15000, W,
                  $"FR14a small, 150 guests: net {s150.Net:0} in 0..15,000 (the same jobs on the old lodge spend: {oldS150.Net:0})");
            // A bus depot is no part a ski area must have. By hand, from the same month at the old costs (net 455, 2,000 upkeep and a
            // coach bill of 2,448): 4,903 without a depot, -2,097 with one at 7,000. The destination fee of 80 takes
            // 1,646 of both. The depot costs the income of about 30 guests.
            Resort noDepot = MidReference();
            noDepot.Depots = 0;
            Month mid0 = Winter(noDepot, guests: 500, ticket: SkiMoneyRules.TicketPriceDefault);
            check(old500.Net < 0 && mid0.Net >= 0 && mid0.Net <= 25000, W,
                  $"FR14b mid-size without a bus depot, 500 guests: net {mid0.Net:0} in 0..25,000 (the same jobs on the old lodge spend: {old500.Net:0})");
            check(m500.Net >= -5000 && m500.Net < 0 && Math.Abs(mid0.Net - m500.Net - SkiCatalog.Depots[0].Upkeep) < 0.5, W,
                  $"FR14d mid-size with a bus depot, 500 guests: net {m500.Net:0} in -5,000..0, less by the depot's upkeep and nothing else");
            check(now784.Net >= 20000 && now784.Net <= 80000, W,
                  $"FR14c Corwen as built, 784 guests: net {now784.Net:0} in 20,000..80,000 (the measured month: {MeasuredNet:0})");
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
            // r51: arrivals split by ski-day capacity (Grand 1080 : A-frame 360 = 75 : 25), the field's mix: Corwen's spenders averaged 87.5
            // and the 75 % Grand mix gives 87 at the 135 ticket (r43 assumed 35 : 65)
            double grandArrivals = (double)Lodge("grand").Capacity / (Lodge("grand").Capacity + Lodge("aFrame").Capacity);
            r.Arrivals.Add(("grand", grandArrivals));
            r.Arrivals.Add(("aFrame", 1.0 - grandArrivals));
            // the Corwen lunch shares of the three lodges it has (A-frame 19, Grand 16, Hut 13 of 48)
            r.Lunches.Add(("aFrame", 19.0 / 48.0));
            r.Lunches.Add(("grand", 16.0 / 48.0));
            r.Lunches.Add(("hut", 13.0 / 48.0));
            return r;
        }

        /// <summary>Mt Corwen as the field save holds it: the mid-size reference plus a chalet and a summit lodge (no ski-day target: since r44 they
        /// earn the lunches they sell) and a vanilla hotel merged at the Grand tier (no arrivals, no lunches: it earns nothing).</summary>
        private static Resort CorwenAsBuilt()
        {
            Resort r = MidReference();
            r.Name = "Mt Corwen as built";
            r.Lodges.AddRange(new[] { "mid", "summit" });
            r.Merged.Add("grand");
            // the lunch simulation on the real Corwen table, 400 skiers: A-frame 19, Grand 16, chalet 34, summit 18, hut 13 % (the merged hotel
            // is no lunch lodge: SkiDaySystem lists merged lodges as not lunch-eligible)
            r.Lunches.Clear();
            r.Lunches.Add(("aFrame", 0.19));
            r.Lunches.Add(("grand", 0.16));
            r.Lunches.Add(("mid", 0.34));
            r.Lunches.Add(("summit", 0.18));
            r.Lunches.Add(("hut", 0.13));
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
            r.Lunches.Add(("aFrame", 1.0));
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
            // assumed (no field table): half the lunches at the two Grands, a quarter each at the summit and the huts
            r.Lunches.Add(("grand", 0.5));
            r.Lunches.Add(("summit", 0.25));
            r.Lunches.Add(("hut", 0.25));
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

        /// <summary>The month on the lodge spend of the measured months.</summary>
        private static Month Old(Resort r, int guests, int ticket, int passPrice = SkiMoneyRules.PassPriceDefault)
            => Winter(r, guests, ticket, LunchRate, passPrice, oldSpend: true);

        private static Month Winter(Resort r, int guests, int ticket, double lunchRate = LunchRate, int passPrice = SkiMoneyRules.PassPriceDefault,
                                    bool oldSpend = false)
        {
            var m = new Month { LodgeSpend = new Dictionary<string, double>() };
            foreach ((string type, double km) in r.Lifts)
            {
                LiftTypeDef d = LiftType(type);
                m.Lifts += SkiMoneyRules.LiftRate(SkiMoneyRules.LiftBilling.Full, (float)(km * 1000.0), d.FixedPerMonth, d.PerKmPerMonth);
                m.LiftJobs += d.Jobs;
            }
            m.Runs = (r.RunHaGroomed + r.RunHaCatTrack) * SkiRunUpkeepRates.GroomedPerHaMonth + r.RunHaLightsStep * SkiRunUpkeepRates.LightsStepPerHaMonth;
            foreach (string id in r.Lodges)
            {
                LodgeDef d = Lodge(id);
                m.Upkeep += d.Upkeep;
                m.Jobs += d.Jobs + d.SignJobs;
                m.JobsBefore += JobsWithoutLiftStaff[id];
            }
            foreach (string id in r.Merged)
            {
                LodgeDef d = Lodge(id);
                m.Upkeep += d.Upkeep;   // the merge fee: the tier's upkeep less the building's own city upkeep (a hotel has none)
                m.Jobs += d.Jobs + d.SignJobs;
                m.JobsBefore += JobsWithoutLiftStaff[id];
            }
            // The measured months had a depot at 2,000 a month with a coach bill. Today's depot holds buses at 7,000 and has no coach.
            m.Upkeep += r.Schools * SkiCatalog.Schools[0].Upkeep + r.Patrols * SkiCatalog.Patrols[0].Upkeep +
                        r.Depots * (oldSpend ? SkiCatalog.Depots[0].PrefabUpkeep : SkiCatalog.Depots[0].Upkeep);
            m.Jobs += m.LiftJobs + r.Schools * SkiCatalog.Schools[0].Jobs + r.Patrols * (SkiCatalog.Patrols[0].Jobs + SkiCatalog.Patrols[0].SignJobs);
            m.JobsBefore += r.Schools * JobsWithoutLiftStaff["school"] + r.Patrols * 2;
            m.Wages = m.Jobs * WagePerJob;
            m.Bus = oldSpend ? r.Depots * SkiBusRules.MonthlyBill((float)(r.BusKm * 1000.0)) : 0.0;
            m.Cost = m.Lifts + m.Runs + m.Upkeep + m.Wages + m.Bus;

            // r44: each spending guest pays the arrival part at the arrival lodge, and the lunch part at the lodge it lunches at on the hill
            // (lunchRate of them, spread by r.Lunches) or, without a lunch on the hill, at the arrival lodge when the lunch window closes.
            int sd = oldSpend ? OldSpendDefault : SkiMoneyRules.LodgeSpendDefault;
            double spenders = guests * (oldSpend ? SpendShare : SpendShare * StillSpends);
            float MultiplierOf(string lodge) => oldSpend ? OldSpendMultiplier[lodge] : Lodge(lodge).SpendMultiplier;
            foreach ((string lodge, double weight) in r.Arrivals)
            {
                float mult = MultiplierOf(lodge);
                AddSpend(m, lodge, spenders * weight *
                         (SkiMoneyRules.ArrivalSpendOf(sd, mult, ticket, true) + (1.0 - lunchRate) * SkiMoneyRules.LunchSpendOf(sd, mult, ticket)));
            }
            foreach ((string lodge, double weight) in r.Lunches)
                AddSpend(m, lodge, spenders * lunchRate * weight * SkiMoneyRules.LunchSpendOf(sd, MultiplierOf(lodge), ticket));
            m.Spend = SpendOf(m);
            m.PerGuest = PaidShare * ticket
                         + PassShare * (oldSpend ? ticket : SkiPassRules.DestFee(passPrice, ticket))   // the measured months paid the full ticket
                         + (r.Schools > 0 ? LessonShare * SkiMoneyRules.LessonPrice(SkiMoneyRules.LessonMultiplierDefault, ticket) : 0)
                         + m.Spend / guests;
            m.Income = guests * m.PerGuest;
            m.Net = m.Income - m.Cost;
            m.CostBefore = m.Cost - (m.Jobs - m.JobsBefore) * WagePerJob;
            m.NetBefore = m.Income - m.CostBefore;
            return m;
        }

        /// <summary>FR12 (source guard): the r44 lunch spend is wired. The game code cannot run here, so the three links are read from the
        /// source: a lunch on the hill queues its note (SkiRiderSystem.SeatLunch), the ticket system turns notes and owed lunches into requests
        /// (BuildSlots), and the job books a lunch request's spend (TicketJob) into the area's ledger (ApplyResults).</summary>
        private static void LunchWiring(Func<bool, string, string, bool> check)
        {
            (string file, string[] needles)[] want =
            {
                ("mod/SkiResortMod/Systems/SkiRiderSystem.Lunch.cs", new[] { "SkiLiftTicketSystem.Current?.NoteLunch(r.Citizen, lodge)" }),
                ("mod/SkiResortMod/Systems/SkiLiftTicketSystem.cs", new[] { "BuildLunchRequests(spendSetting, lodgeDefs)", "if (q.Lunch != 0)",
                                                                             "ApplyLunchResult(q, r, sign, quiet)", "OweLunch(q, r.Spends, sign",
                                                                             "SkiMoneyRules.ArrivalSpendOf(spendSetting, multiplier, price, owes)" }),
                ("mod/SkiResortMod/Systems/SkiLiftTicketSystem.Lunch.cs", new[] { "SkiMoneyRules.LunchSpendOf(spendSetting, lodge.SpendMultiplier, o.Ticket)",
                                                                                  "SkiMoneyRules.LunchSpendOf(spendSetting, o.Multiplier, o.Ticket)",
                                                                                  "Ledger.AddLodgeSpend(Ref(sign), 0, r.SpendIncome)" }),
            };
            foreach ((string file, string[] needles) in want)
            {
                string path = CatalogGuardTests.RepoFile(file);
                string text = path != null ? System.IO.File.ReadAllText(path) : null;
                foreach (string n in needles)
                    check(text != null && text.Contains(n), W, $"FR12 lunch spend wiring: {file} holds \"{n}\"");
            }
        }

        private static void AddSpend(Month m, string lodge, double income)
        {
            m.LodgeSpend[lodge] = (m.LodgeSpend.TryGetValue(lodge, out double v) ? v : 0.0) + income;
        }

        private static double SpendOf(Month m)
        {
            double s = 0;
            foreach (double v in m.LodgeSpend.Values)
                s += v;
            return s;
        }

        /// <summary>r43's booking: the whole spend at the arrival lodge (the oracle the split must match at one lodge).</summary>
        private static double WholeAtArrival(Resort r, int guests, int ticket)
        {
            double s = 0;
            foreach ((string lodge, double weight) in r.Arrivals)
                s += guests * SpendShare * StillSpends * weight * SkiMoneyRules.LodgeSpendOf(SkiMoneyRules.LodgeSpendDefault, Lodge(lodge).SpendMultiplier, ticket);
            return s;
        }

        /// <summary>No counted run: stopped lifts bill a tenth, lodges and the school close (a tenth of the upkeep, no wages, a closed hut's
        /// carried jobs leave the sign), the patrols close too, and unsnowed runs bill nothing. The bus depot stays open: its buses run the
        /// city's lines all year.</summary>
        private static Month Summer(Resort r)
        {
            var m = new Month();
            foreach ((string type, double km) in r.Lifts)
            {
                LiftTypeDef d = LiftType(type);
                // The summer tram runs for sightseers and bills in full; the held lifts a tenth
                SkiMoneyRules.LiftBilling billing = d.Mover == MoverKind.Shuttle ? SkiMoneyRules.LiftBilling.Full : SkiMoneyRules.LiftBilling.NoOpenRun;
                m.LiftJobs += d.Mover == MoverKind.Shuttle ? d.Jobs : 0;
                m.Lifts += SkiMoneyRules.LiftRate(billing, (float)(km * 1000.0), d.FixedPerMonth, d.PerKmPerMonth, LiftClosedRule.NoOpenRunShare(d));
            }
            foreach (string id in r.Lodges)
                m.Upkeep += 0.1 * Lodge(id).Upkeep;
            m.Upkeep += 0.1 * (r.Schools * SkiCatalog.Schools[0].Upkeep + r.Patrols * SkiCatalog.Patrols[0].Upkeep) + r.Depots * SkiCatalog.Depots[0].Upkeep;
            m.Jobs = m.LiftJobs;
            m.JobsBefore = 0;
            m.Wages = m.Jobs * WagePerJob;
            m.Cost = m.Lifts + m.Upkeep + m.Wages;
            m.Net = -m.Cost;
            m.CostBefore = m.Cost - (m.Jobs - m.JobsBefore) * WagePerJob;
            m.NetBefore = -m.CostBefore;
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

        private static void PrintSpend(string name, Month m, double wholeAtArrival)
        {
            var sb = new System.Text.StringBuilder();
            foreach (KeyValuePair<string, double> kv in m.LodgeSpend)
                sb.Append(' ').Append(kv.Key).Append(' ').Append(kv.Value.ToString("0", CultureInfo.InvariantCulture)).Append(';');
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "INFO  {0}: {1}: lodge spend {2:0} a month (r43 booking {3:0}) by lodge:{4}", W, name, m.Spend, wholeAtArrival, sb));
        }

        private static void Print(string name, Month m, Month old)
        {
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "INFO  {0}: {1}: lifts {2:0}, runs {3:0}, upkeep {4:0}, {5:0} jobs ({12:0} at the lifts) = wages {6:0}, bus {7:0}; cost {8:0}; income {9:0} ({10:0} a guest); net {11:0} " +
                "(old spend: net {15:0}; old spend and jobs: {13:0} jobs, net {14:0})",
                W, name, m.Lifts, m.Runs, m.Upkeep, m.Jobs, m.Wages, m.Bus, m.Cost, m.Income, m.PerGuest, m.Net, m.LiftJobs, m.JobsBefore, old.NetBefore, old.Net));
        }
    }
}
