using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;

namespace EconomyModel
{
    /// <summary>Which rules for closed months and grooming are on. The defaults are the shipped rules of this tree. Version 1.1.3 has none of
    /// them (Before). No field holds a copy of a shipped number.</summary>
    internal sealed class Policy
    {
        public string Id = "shipped";
        public bool UnitsRest = true;        // grooming sheds, pump houses and their bought units close off-season
        public bool LiftTenth = true;        // a lift with no open trail pays LiftClosedShare; off = LiftReducedShare, as an unfinished one
        public bool CoachBill;               // the bus depot runs a coach on a bill, at the upkeep of its prefab file; off = a bus depot of the city
        public bool WaitingHalf = true;      // in season with no open trail for 12 hours: lodges and school stay open on half staff
        public bool GroomDemand = true;      // guests answer to missed grooming
        public bool PatrolRests = true;      // the patrols close off-season

        /// <summary>None of them.</summary>
        public static Policy Before(string id) =>
            new Policy { Id = id, UnitsRest = false, LiftTenth = false, CoachBill = true, WaitingHalf = false, GroomDemand = false, PatrolRests = false };
    }

    /// <summary>The inputs the city decides, and the player's prices.</summary>
    internal sealed class City
    {
        public double GuestScale = 1.0;      // of Resort.FullGuests
        public double Residents = 0.5;       // their part of a full day's guests (measured: 96 % in the test city, 25 % at Mt Corwen)
        public double DistanceKm = 2.0;
        public int Ticket = SkiMoneyRules.TicketPriceDefault, PassPrice = SkiMoneyRules.PassPriceDefault, LodgeSpend = SkiMoneyRules.LodgeSpendDefault;
        /// <summary>The mix of a measured month (Mt Corwen, February 2028, 784 guests: ResortBatch FinanceReferenceTests, which holds them).</summary>
        public double PaidShare = 595.0 / 784.0, PassShare = 129.0 / 784.0, LessonShare = 199.0 / 784.0, SpendShare = 727.0 / 784.0 * 0.95;
        public double PassesPerGuest = 0.6;  // passes sold before the season per guest of a full day (the low one of two measured cities)
        public double WagePerJob = 114300.0 / 74.0;
        public double Staffed = 1.0;         // the part of the workplaces that is filled
        public double Budget = 1.0;          // the city's service budget, on building upkeep
    }

    internal sealed class Year
    {
        public readonly double[] Guests = new double[12], Tickets = new double[12], Spend = new double[12], Lessons = new double[12], DestPass = new double[12];
        public readonly double[] Lift = new double[12], Run = new double[12], Buildings = new double[12], Ops = new double[12], Wages = new double[12], Bus = new double[12];
        public readonly double[] OffHours = new double[12], OpenAtEight = new double[12], OpenShare = new double[12];

        public double Income(int m) => Tickets[m] + Spend[m] + Lessons[m] + DestPass[m];
        public double Cost(int m) => Lift[m] + Run[m] + Buildings[m] + Ops[m] + Wages[m] + Bus[m];
        public double IncomeYear => Sum(Income);
        public double CostYear => Sum(Cost);
        public double Net => IncomeYear - CostYear;
        /// <summary>A month counts as closed when the area is off-season for more than half of it.</summary>
        public bool Closed(int m) => OffHours[m] > 12.0;
        public double ClosedCost => Sum(m => Closed(m) ? Cost(m) : 0.0);
        public int ClosedMonths => Enumerable.Range(0, 12).Count(Closed);

        public static double Sum(Func<int, double> f)
        {
            double s = 0;
            for (int m = 0; m < 12; m++)
                s += f(m);
            return s;
        }
    }

    internal static class Money
    {
        /// <summary>Vanilla's part of the upkeep of a switched-off building (CityServiceBudgetSystem, 1.7.0f1: value *= 0.1f, no wages).</summary>
        public const double VanillaInactive = 0.1;

        private static LodgeDef Lodge(string id) => SkiCatalog.Lodges.First(d => d.Id == id);

        private static double DepotUpkeep(Policy p)
        {
#if RULES_113
            return SkiCatalog.Depots[0].Upkeep;
#else
            return p.CoachBill ? SkiCatalog.Depots[0].PrefabUpkeep : SkiCatalog.Depots[0].Upkeep;
#endif
        }
        private static LiftTypeDef Lift(string id) => SkiCatalog.Lifts.First(d => d.Id == id);

        private static double CloseHour(bool lit, in Daylight sun)
        {
#if RULES_113
            return SkiDayRules.CloseHourOf(lit);
#else
            return SkiDayRules.CloseHourOf(lit, DaylightRules.DayCloseHour(sun));
#endif
        }

        /// <summary>The hours a guest can still set out in: from the first claim to MinStayHours before the close.</summary>
        public static double SetOutHours(in Daylight sun) => Math.Max(0.0, CloseHour(false, sun) - SkiDayRules.MinStayHours - SkiDayRules.ClaimStartHour);
        public const double BaseHours = SkiDayRules.CloseHour - SkiDayRules.MinStayHours - SkiDayRules.ClaimStartHour;

        private static double Tilt(double hour, bool lit, double close)
        {
#if RULES_113
            return SkiDayRules.MorningTilt(SkiDayRules.GuestKind.Resident, hour, lit, true);
#else
            return SkiDayRules.MorningTilt(SkiDayRules.GuestKind.Resident, hour, lit, true, close);
#endif
        }

        /// <summary>The chance that a guest goes skiing with the trails as open as <paramref name="open"/> says (SkiResortScore and SkiDayRules).
        /// null = all of them.</summary>
        private static double Chance(Resort r, City c, float[] open, SkiDayRules.GuestKind who, List<SkiResortScore.RunInput> runs, List<SkiResortScore.LiftInput> lifts,
                                     List<SkiResortScore.LodgeInput> lodges, SnowYear judged, bool lit = false)
        {
            var parts = new List<SkiResortScore.RunPart>();
            runs.Clear();
            for (int i = 0; i < r.Trails.Count; i++)
            {
                Trail t = r.Trails[i];
                runs.Add(new SkiResortScore.RunInput
                {
                    Kind = t.Groomed ? lit ? SkiResortScore.KindNight : t.Guns ? SkiResortScore.KindSnowmaking : SkiResortScore.KindGroomed : SkiResortScore.KindNatural,
                    State = SkiResortScore.BandState.Rated, Band = t.Band, AreaM2 = t.Ha * 10000.0, Served = true, OpenFactor = open == null ? 1.0 : open[i],
                    TopM = t.TopM, BottomM = t.BottomM, Patrolled = true,
                });
            }
            var area = new SkiResortScore.AreaInput
            {
                ActiveLodges = lodges.Count, Lodges = lodges, Efficiency = 1.0, SchoolActive = r.Schools > 0,
                Settings = new SkiResortScore.ScoreSettings { K = 4, BackcountryPercent = 50, SnowGating = true },   // SkiResortSettings' defaults
            };
            SkiResortScore.Result s = SkiResortScore.Compute(area, runs, lifts, parts);
            var knobs = new SkiDayRules.Knobs
            {
                LocalsPct = SkiDayRules.LocalsPctDefault, TouristsPct = SkiDayRules.TouristsPctDefault, ReachKm = SkiDayRules.ReachKmDefault,
                PowderPct = SkiDayRules.PowderPctDefault,
            };
            double share = SkiDayRules.OpenShare(s.RunsValue, s.RunsValueFull);
#if RULES_113
            return SkiDayRules.Chance(who, s.Attraction, c.DistanceKm, share, 0.0, c.Ticket, s.PriceTolerance, 1.0, 1.0, knobs);
#else
            // as SkiLiftTicketSystem.Compose: what a day is worth comes from the attraction of the fully open area
            area.Settings.SnowGating = false;
            double worth = SkiWorthRules.DayWorth(SkiResortScore.Compute(area, runs, lifts, new List<SkiResortScore.RunPart>()).Attraction);
            // as SkiOperationsSystem.GroomDemandOf
            var mean = new GroomDemandRules.Mean();
            for (int i = 0; i < parts.Count && judged != null; i++)
                mean.Add(parts[i].Value, GroomDemandRules.TrailFactor(r.Trails[i].Groomed, judged.Nights, judged.TrailShare[i]));
            return SkiDayRules.Chance(who, s.Attraction, c.DistanceKm, share, 0.0, c.Ticket, s.PriceTolerance, 1.0, 1.0, knobs, false, mean.Factor, worth);
#endif
        }

        /// <summary>One guest's lodge spend by the arrival lodges (the road lodges, by their ski-day capacity).</summary>
        private static double SpendPerGuest(Resort r, City c)
        {
            LodgeDef[] road = r.Lodges.Select(Lodge).Where(d => d.RoadRule != LodgeRoadRule.Mountain).ToArray();
            double cap = road.Sum(d => (double)d.Capacity), s = 0.0;
            foreach (LodgeDef d in road)
                s += d.Capacity / cap * SkiMoneyRules.LodgeSpendOf(c.LodgeSpend, d.SpendMultiplier, c.Ticket);
            return s * c.SpendShare;
        }

        /// <summary>The season passes sold before the season, an assumption on top of the year: passes per full-day guest x the opening price for
        /// the first two months' buyers and the stepped one for the rest.</summary>
        public static double Presale(Resort r, City c)
        {
            double early = 0.5 * (2.0 - 0.5);   // SkiPassRules.BuyPosition: P(b < x) = 2x - x^2 at the half of the window
            return r.FullGuests * c.GuestScale * c.PassesPerGuest * (early * c.PassPrice + (1.0 - early) * SkiPassRules.SteppedPrice(c.PassPrice));
        }

        public static Year Of(Resort r, SnowYear snow, City c, Policy p, int groomers, int pumps)
        {
            var y = new Year();
            var runs = new List<SkiResortScore.RunInput>();
            var lodges = r.Lodges.Select(id => new SkiResortScore.LodgeInput { LodgeIndex = Lodge(id).Index, SummitServed = false }).ToList();
            var lifts = r.Lifts.Select(l => new SkiResortScore.LiftInput { Complete = true, Powered = true, TypeIndex = Lift(l.type).Index }).ToList();
            double fullRes = Chance(r, c, null, SkiDayRules.GuestKind.Resident, runs, lifts, lodges, null), fullTour = Chance(r, c, null, SkiDayRules.GuestKind.Tourist, runs, lifts, lodges, null);
            SnowYear judged = p.GroomDemand ? snow : null;
            double full = r.FullGuests * c.GuestScale;
            double spend = SpendPerGuest(r, c), lesson = r.Schools > 0 ? c.LessonShare * SkiMoneyRules.LessonPrice(SkiMoneyRules.LessonMultiplierDefault, c.Ticket) : 0.0;
            double dest = c.PassShare * SkiPassRules.DestFee(c.PassPrice, c.Ticket);
            bool intake = r.TramLodges.Length > 0;

            var closed = new AreaClosedState();
            var off = new OffSeasonState();
            var noSnow = new OffSeasonState();
            var shed = new Rest();
            var pump = new Rest();
            var patrol = new Rest();
            int openedKey = OffSeasonRules.NeverOpened;
            const uint step = (uint)(SkiDayRules.TicksPerDay / 24 / SnowYear.Sub);
            uint frame = 1;
            float[] lastOpen = null;
            double res = 0.0, tour = 0.0;
            for (int round = 0; round < 2; round++)   // the first year settles the two season states
                for (int pass = 0; pass < SnowYear.Hours * SnowYear.Sub; pass++)
                {
                    frame += step;
                    int month = pass / (24 * SnowYear.Sub);
                    double hour = pass % (24 * SnowYear.Sub) / (double)SnowYear.Sub;
                    float date = pass / (float)(SnowYear.Hours * SnowYear.Sub);
                    float[] open = snow.Open[pass];
                    bool any = open.Any(v => v > 0f);
                    bool shut = LiftClosedRule.Step(ref closed, any, frame);
                    bool calendar = SnowGunPlumeRules.InOpenSeason(SnowYear.Season, date, SnowYear.WinterStart, SnowYear.WinterEnd);
                    bool guns = SnowGunPlumeRules.InGunSeason(SnowYear.Season, date, SnowYear.WinterStart, SnowYear.WinterEnd);
                    int key = SnowGunPlumeRules.OpenSeasonKey(2027 + round, date, SnowYear.WinterStart);
                    bool isOff = OffSeasonRules.Step(ref off, !any, frame, OffSeasonRules.StaysInSeason(calendar, openedKey, key));
                    if (OffSeasonRules.MarksOpened(off, !any, calendar))
                        openedKey = key;
                    bool half = OffSeasonRules.Step(ref noSnow, !any, frame, false) && p.WaitingHalf || isOff;
                    bool shedOff = false, pumpOff = false, patrolOff = false;
#if !RULES_113
                    shedOff = p.UnitsRest && shed.Step(OffSeasonRules.CloseKind.GroomingShed, isOff, guns, calendar, snow.SnowToGroom[pass], false);
                    pumpOff = p.UnitsRest && pump.Step(OffSeasonRules.CloseKind.PumpHouse, isOff, guns, calendar, snow.GunsWant[pass], false);
                    bool patrolSeason = OffSeasonRules.WorkSeason(OffSeasonRules.CloseKind.Patrol, guns, calendar);
                    patrolOff = p.PatrolRests && patrol.Step(OffSeasonRules.CloseKind.Patrol, isOff, guns, calendar,
                        OffSeasonRules.PatrolWork(patrolSeason, -1, any, snow.SnowOnTrail[pass]), false);   // the danger is not modeled
#endif
                    if (round == 0)
                        continue;

                    double part = SnowYear.Dt / 24.0;   // of a month
                    if (isOff)
                        y.OffHours[month] += SnowYear.Dt;
                    if (hour == 8.0)
                        y.OpenAtEight[month] = open.Count(v => v > 0f);
                    y.Run[month] += part * snow.RunRate[pass];
                    int jobs = 0;
                    foreach ((string type, double km) in r.Lifts)
                    {
                        LiftTypeDef d = Lift(type);
                        bool tram = d.Mover == MoverKind.Shuttle, held = LiftClosedRule.ClosedForLift(shut, d, intake);
                        float share = p.LiftTenth ? LiftClosedRule.NoOpenRunShare(d) : SkiMoneyRules.LiftReducedShare;
                        y.Lift[month] += part * SkiMoneyRules.LiftRate(held ? SkiMoneyRules.LiftBilling.NoOpenRun : SkiMoneyRules.LiftBilling.Full, (float)(km * 1000.0),
                            d.FixedPerMonth, d.PerKmPerMonth, share);
                        jobs += MountainJobsRules.LiftStaffed(isOff, tram, intake) ? d.Jobs : 0;
                    }
                    double upkeep = 0.0;
                    foreach (string id in r.Lodges)
                    {
                        LodgeDef d = Lodge(id);
                        bool shutLodge = isOff && !r.TramLodges.Contains(id);
                        upkeep += d.Upkeep * (shutLodge ? VanillaInactive : 1.0);
                        jobs += shutLodge ? 0 : OffSeasonRules.Target(d.Jobs, half, true) + OffSeasonRules.Target(d.SignJobs, half, true);
                    }
                    upkeep += r.Schools * SkiCatalog.Schools[0].Upkeep * (isOff ? VanillaInactive : 1.0);
                    jobs += isOff ? 0 : r.Schools * OffSeasonRules.Target(SkiCatalog.Schools[0].Jobs, half, true);
                    upkeep += r.Patrols * SkiCatalog.Patrols[0].Upkeep * (patrolOff ? VanillaInactive : 1.0);
                    jobs += patrolOff ? 0 : r.Patrols * (SkiCatalog.Patrols[0].Jobs + SkiCatalog.Patrols[0].SignJobs);
                    upkeep += r.Depots * DepotUpkeep(p);
                    // the coach does not drive while every lodge is closed (SkiDayRules.CheckDepot: no hill lodge)
                    y.Bus[month] += !p.CoachBill || isOff && !intake ? 0.0 : part * r.Depots * SkiBusRules.MonthlyBill((float)(r.BusKm * 1000.0));
                    y.Buildings[month] += part * upkeep * c.Budget;
                    y.Wages[month] += part * jobs * c.Staffed * c.WagePerJob;
                    y.Ops[month] += part * OpsRate(groomers, pumps, shedOff, pumpOff);

                    bool lit = snow.Lit && r.Trails.Where((t, i) => t.Groomed && open[i] > 0f).Any();
                    double close = CloseHour(lit, snow.Sun[month]), window = close - SkiDayRules.MinStayHours - SkiDayRules.ClaimStartHour;
                    if (!any || window <= 0.0 || hour < SkiDayRules.ClaimStartHour || hour >= close - SkiDayRules.MinStayHours)
                        continue;
                    if (lastOpen == null || !open.SequenceEqual(lastOpen))
                    {
                        lastOpen = open;
                        res = Chance(r, c, open, SkiDayRules.GuestKind.Resident, runs, lifts, lodges, judged, snow.Lit) / fullRes;
                        tour = Chance(r, c, open, SkiDayRules.GuestKind.Tourist, runs, lifts, lodges, judged, snow.Lit) / fullTour;
                    }
                    // a resident decides again and again (more hours, more guests), a tourist party rolls once a day
                    double g = full * (c.Residents * res * Tilt(hour, lit, close) * SnowYear.Dt / BaseHours + (1.0 - c.Residents) * tour * SnowYear.Dt / window);
                    y.Guests[month] += g;
                    y.Tickets[month] += g * c.PaidShare * c.Ticket;
                    y.DestPass[month] += g * dest;
                    y.Lessons[month] += g * lesson;
                    y.Spend[month] += g * spend;
                }
            return y;
        }

        /// <summary>One building of an area that closes off-season, stepped as OffSeasonStaffSystem steps it.</summary>
        private sealed class Rest
        {
#if !RULES_113
            private OffSeasonRules.RestState m_Rest;
            private bool m_Closed;

            /// <summary>True while the resort has it closed.</summary>
            public bool Step(OffSeasonRules.CloseKind kind, bool off, bool guns, bool openSeason, bool work, bool servesTram)
            {
                bool season = OffSeasonRules.WorkSeason(kind, guns, openSeason), due = OffSeasonRules.RestDue(ref m_Rest, off && !season, false);
                switch (OffSeasonRules.ServiceActionOf(true, true, true, off, season, work, due, m_Closed, m_Closed, servesTram))
                {
                    case OffSeasonRules.CloseAction.Close: m_Closed = true; break;
                    case OffSeasonRules.CloseAction.Open: m_Closed = false; break;
                }
                return m_Closed;
            }
#endif
        }

        /// <summary>The upkeep of the sheds and pump houses a month: vanilla's part for the buildings, OperationsPrices for the bought units.</summary>
        public static double OpsRate(int groomers, int pumps, bool shedsOff, bool pumpsOff)
        {
#if RULES_113
            return 0.0;
#else
            double Of(string prefab, bool shed, int units, int most, bool off)
            {
                double rate = 0.0;
                for (int left = units; left > 0; left -= most)
                    rate += SkiCatalog.OperationsByPrefab(prefab).Upkeep * (off ? VanillaInactive : 1.0) + OperationsPrices.UnitUpkeep(shed, Math.Min(left, most), !off);
                return rate;
            }
            return Of(SkiCatalog.Names.GroomingShed, true, groomers, GroomCapacityRules.MaxGroomers, shedsOff) +
                   Of(SkiCatalog.Names.PumpHouse, false, pumps, SnowCapacityRules.MaxPumps, pumpsOff);
#endif
        }

        public static double OpsBuild(int groomers, int pumps)
        {
#if RULES_113
            return 0.0;
#else
            double Of(string prefab, bool shed, int units, int most)
            {
                double sum = 0.0;
                for (int left = units; left > 0; left -= most)
                    sum += SkiCatalog.OperationsByPrefab(prefab).BuildCost + (Math.Min(left, most) - 1) * (double)OperationsPrices.Buy(shed);
                return sum;
            }
            return Of(SkiCatalog.Names.GroomingShed, true, groomers, GroomCapacityRules.MaxGroomers) + Of(SkiCatalog.Names.PumpHouse, false, pumps, SnowCapacityRules.MaxPumps);
#endif
        }
    }
}
