// TB-GD: what missed grooming costs in guests (GroomDemandRules.cs, SkiDayRules.Chance).
// TB-OP: when the grooming shed and the pump house are needed, and the number of a night (OperationsRules.cs).
//   TB-OP1 an older city is free in the season it is loaded in, loaded on any date, and needs the buildings from the next open season on,
//          for good; saved and loaded again in between changes nothing. TB-OP2 a new city needs them from its first day.
//   TB-OP3 one night has one number from noon to noon, over midnight and the New Year, and the next night the next number.
//   TB-OP5 a trail the player closed asks for no groomer; opened again it does. A natural trail and a cat track never do.
//   TB-OP6 per ski area: from the day its own next season opens, for good.
//   TB-OP4 a trail is under its bar while it is closed and too little of it is covered; an unknown share counts as not covered.

using System;
using System.Linq;
using SkiResortMod.Systems;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void OperationsTests()
        {
            const float winter = 11f / 12f;   // a December winter: the open season starts in November
            int bad = 0, turned = 0;
            for (int loadMonth = 0; loadMonth < 12; loadMonth++)
            {
                int first = SnowGunPlumeRules.OpenSeasonKey(2030, loadMonth / 12f, winter);
                int stored = OperationsRules.FirstValue(false, first);
                bool was = false;
                int from = -1;
                for (int m = loadMonth; m < loadMonth + 40; m++)
                {
                    int key = SnowGunPlumeRules.OpenSeasonKey(2030 + m / 12, m % 12 / 12f, winter);
                    bool force = OperationsRules.InForce(stored, key);
                    if (was && !force)
                        bad++;
                    if (force && !was)
                        from = m;
                    was = force;
                }
                // the first November after the load month (a load in November is in that season already)
                int next = loadMonth < 10 ? 10 : 22;
                if (from != next)
                    turned++;
            }
            Check(bad == 0, "TB-OP1", "the buildings were needed and then not again");
            Check(turned == 0, "TB-OP1", turned + " of 12 load months did not end the free season with the next November");
            Check(!OperationsRules.InForce(7, 7) && !OperationsRules.InForce(7, 6) && OperationsRules.InForce(7, 8), "TB-OP1", "the last free season itself is not free");
            int fresh = OperationsRules.FirstValue(true, 2030);
            Check(fresh == OperationsRules.NeverFree && OperationsRules.InForce(fresh, 0) && OperationsRules.InForce(fresh, -5) && OperationsRules.InForce(fresh, 2030),
                  "TB-OP2", "a new city has a free season");

            int nights = 0, last = OperationsRules.NightOf(2030 * 12 + 10, 12.0);
            bool steps = true;
            for (int h = 13; h < 13 + 24 * 5; h++)   // the last two days of a year and the first of the next
            {
                int night = OperationsRules.NightOf(2030 * 12 + 10 + h / 24, h % 24);
                if (night != last)
                {
                    nights++;
                    steps &= night == last + 1 && h % 24 == 12;
                }
                last = night;
            }
            Check(steps && nights == 5, "TB-OP3", "the night's number turned " + nights + " times in five days, or not at noon by one");
            Check(OperationsRules.AsksForGroomer(TrailRules.TrailGroomed, 0) && OperationsRules.AsksForGroomer(TrailRules.TrailGroomed, TrailRules.FlagSnowmaking) &&
                  !OperationsRules.AsksForGroomer(TrailRules.TrailGroomed, TrailRules.FlagClosed) &&
                  !OperationsRules.AsksForGroomer(TrailRules.TrailGroomed, TrailRules.FlagClosed | TrailRules.FlagSnowmaking) &&
                  !OperationsRules.AsksForGroomer(TrailRules.TrailNatural, 0) && !OperationsRules.AsksForGroomer(TrailRules.TrailCatTrack, 0),
                  "TB-OP5", "a closed trail takes a groomer's time, or an open groomed one does not");
            Check(OperationsRules.NightOf(100, 23.9) == OperationsRules.NightOf(101, 0.1), "TB-OP3", "midnight splits a night");

            Check(OperationsRules.UnderBar(false, 0.2f, 0.95f) && OperationsRules.UnderBar(false, float.NaN, 0.95f) && !OperationsRules.UnderBar(true, 0.2f, 0.95f) &&
                  !OperationsRules.UnderBar(false, 0.95f, 0.95f), "TB-OP4", "under the bar = closed and not covered");
            OperationsAreas(winter);
            OperationsBill();
            GroomDemand();
        }

        /// <summary>TB-OP6: the free season per ski area. A save stores the latest key of its areas by the map's own dates (AutomaticKeyOf). The
        /// player's months join after that, on the same day at the earliest: each area then needs the buildings from the day its own next season
        /// opens (FreeUntilMonth), at once when that has opened already, and from the climate's next opening on in any case. No months set before
        /// the value is stored, and no later change, buy another free winter.</summary>
        private static void OperationsAreas(float winter)
        {
            var climate = new SeasonClimate { WinterStart = winter, WinterEnd = 14f / 12f };
            int KeyOf(in SeasonWindow w, int m) => SeasonWindowRules.Key(w, 2030 + m / 12, m % 12 / 12f);
            int Climate(int m) => SnowGunPlumeRules.OpenSeasonKey(2030 + m / 12, m % 12 / 12f, winter);
            // the map's dates: a normal mountain, October to May, September to June, all year
            SeasonWindow[] maps = new[] { 0, 1 << 9 | 1 << 4, 1 << 8 | 1 << 9 | 1 << 4 | 1 << 5, 0xFFF }.Select(cold => SeasonWindowRules.Automatic(climate, cold)).ToArray();
            int wrong = 0, bought = 0;
            foreach (SeasonWindow map in maps)
            for (int open = 0; open < 12; open++)
                for (int close = 0; close < 12; close++)
                    for (int load = 0; load < 12; load++)
                    {
                        SeasonWindow w = SeasonWindowRules.OwnMonths(climate, open, close);
                        int Key(int m) => KeyOf(w, m);
                        int stored = OperationsRules.FirstValue(false, Math.Max(KeyOf(map, load), Climate(load)));
                        if (OperationsRules.InForceFor(stored, KeyOf(map, load), Climate(load)))
                            wrong++;   // before the player's months: the season that runs is free
                        bool was = false;
                        for (int m = load; m < load + 40; m++)
                        {
                            bool force = OperationsRules.InForceFor(stored, Key(m), Climate(m));
                            if (Key(m) < Climate(m) - 1 || Key(m) > Climate(m) + 1)
                                wrong++;
                            if ((was && !force) || (force && !was && m > load && m % 12 != SeasonWindowRules.FreeUntilMonth(w)) ||
                                (force && m == load && Key(load) <= stored) || (!force && m >= load + (map.Earlier ? 14 : 12)))   // a map that opens in September: loaded there, the November after next
                                wrong++;
                            if (!force && Climate(m) > stored)
                                bought++;
                            was = force;
                        }
                    }
            Check(wrong == 0, "TB-OP6", wrong + " months where an area needs the buildings too early, at a day that is no opening, or not for good");
            Check(bought == 0, "TB-OP6", bought + " months of a free winter bought by own months set before the value was stored");
            Check(OperationsRules.InForceFor(7, 7, 8) && OperationsRules.InForceFor(7, 8, 7) && !OperationsRules.InForceFor(7, 7, 7) &&
                  OperationsRules.InForceFor(OperationsRules.NeverFree, -5, -5), "TB-OP6", "moving the dates later gives an area a second free season, or a new city one");
            Check(SeasonWindowRules.FreeUntilMonth(SeasonWindowRules.Automatic(climate, 0)) == 10 && SeasonWindowRules.FreeUntilMonth(SeasonWindowRules.OwnMonths(climate, 1, 0)) == 10 &&
                  SeasonWindowRules.FreeUntilMonth(SeasonWindowRules.OwnMonths(climate, 5, 4)) == 5 && SeasonWindowRules.FreeUntilMonth(new SeasonWindow { WinterStart = winter }) == 10,
                  "TB-OP6", "the hub names another month than the one the free season ends in");

            // the months change later: every pair, from each of the next 15 months on
            int again = 0;
            foreach (SeasonWindow map in maps)
                for (int pair = 0; pair < 144; pair++)
                {
                    SeasonWindow b = SeasonWindowRules.OwnMonths(climate, pair / 12, pair % 12);
                    for (int load = 0; load < 12; load++)
                    {
                        int stored = OperationsRules.FirstValue(false, Math.Max(KeyOf(map, load), Climate(load)));
                        for (int change = load + 1; change <= load + 15; change++)
                        {
                            bool was = false;
                            for (int m = change; m < change + 14; m++)
                            {
                                bool force = OperationsRules.InForceFor(stored, KeyOf(b, m), Climate(m));
                                if ((was && !force) || (!force && Climate(m) > stored))
                                    again++;
                                was = force;
                            }
                        }
                    }
                }
            Check(again == 0, "TB-OP6", again + " months in which an area with new months is free again although the next season has opened");
            // the reported case: a 1.1 save loaded in July, needed from November 1, then the months May to April
            SeasonWindow mayToApril = SeasonWindowRules.OwnMonths(climate, 4, 3);
            Check(OperationsRules.InForceFor(SeasonWindowRules.Key(maps[0], 2030, 6.5f / 12f), SeasonWindowRules.Key(mayToApril, 2030, 10.5f / 12f),
                  SnowGunPlumeRules.OpenSeasonKey(2030, 10.5f / 12f, winter)), "TB-OP6", "May to April gives the free season back in November");
            // the same months set while the loaded city is still paused in July: the value comes from the map's dates, so November needs the buildings
            string poll = System.IO.File.ReadAllText(System.IO.Path.Combine("mod", "SkiResortMod", "Systems", "SkiOperationsSystem.cs"));
            int begin = poll.IndexOf("int latest = m_Seasons.ClimateKey;", StringComparison.Ordinal), end = begin < 0 ? -1 : poll.IndexOf("StoreGrace(", begin, StringComparison.Ordinal);
            string store = end > begin ? poll.Substring(begin, end - begin) : string.Empty;
            Check(store.Contains("m_Seasons.AutomaticKeyOf(") && !store.Contains("m_Seasons.KeyOf("), "TB-OP6", "the stored season comes from the player's months");
        }

        /// <summary>TB-GD1, the four plans. TB-GD2, a trail groomed in part lies between its plan and never. TB-GD3, the area's mean: by
        /// each open trail's worth, a natural trail as a whole one, closed and snowless trails left out. TB-GD4, the factor in the ski-day
        /// chance: once, for residents and tourists, also over the caps, and nothing at 1. TB-GD5, the percent the hub shows.</summary>
        private static void GroomDemand()
        {
            float F(int days, float share) => GroomDemandRules.TrailFactor(true, days, share);
            Check(F(1, 1f) == 1f && Near(F(2, 1f), 0.95f, 1e-6f) && Near(F(4, 1f), 0.85f, 1e-6f) && F(0, 1f) == 0.75f, "TB-GD1", "the plans' factors are not 1.00, 0.95, 0.85, 0.75");
            bool order = true;
            foreach (byte plan in new byte[] { 0, 1, 2, 3 })
                order &= F(TrailSnowRules.GroomIntervalDays(plan), 1f) >= 0.75f && F(TrailSnowRules.GroomIntervalDays(plan), 1f) <= 1f;
            Check(order, "TB-GD1", "a plan of the game is outside 0.75 to 1");
            Check(F(1, 0f) == 0.75f && Near(F(1, 0.5f), 0.875f, 1e-6f) && Near(F(4, 0.5f), 0.8f, 1e-6f) && F(1, float.NaN) == 0.75f && F(1, 7f) == 1f && F(0, 0.5f) == 0.75f,
                  "TB-GD2", "a trail groomed in part");
            Check(GroomDemandRules.TrailFactor(false, 0, 0f) == 1f, "TB-GD3", "a trail that asks for no groomer is judged");

            var mean = new GroomDemandRules.Mean();
            Check(mean.Factor == 1.0, "TB-GD3", "no open trail costs guests");
            mean.Add(0.0, 0.75f);
            mean.Add(-3.0, 0.75f);
            mean.Add(double.NaN, 0.75f);
            Check(mean.Factor == 1.0, "TB-GD3", "a closed trail costs guests");
            mean.Add(30.0, 0.75f);
            Check(Math.Abs(mean.Factor - 0.75) < 1e-9, "TB-GD3", "one ungroomed trail alone gives " + mean.Factor);
            mean.Add(10.0, GroomDemandRules.TrailFactor(false, 0, 0f));
            Check(Math.Abs(mean.Factor - 0.8125) < 1e-9, "TB-GD3", "with a natural trail of a quarter of the worth " + mean.Factor);

            SkiDayRules.Knobs k = SkiDayRules.DefaultKnobs();
            foreach (SkiDayRules.GuestKind who in new[] { SkiDayRules.GuestKind.Resident, SkiDayRules.GuestKind.Tourist })
                foreach (int attraction in new[] { 40, 200 })   // 200 is over the residents' cap
                {
                    double all = SkiDayRules.Chance(who, attraction, 1.0, 0.9, 0.2, 60, 0, 1.2, 1.0, k, false);
                    double judged = SkiDayRules.Chance(who, attraction, 1.0, 0.9, 0.2, 60, 0, 1.2, 1.0, k, false, 0.75, 1.0);
                    Check(all > 0.0 && Math.Abs(judged - 0.75 * all) < 1e-12, "TB-GD4", who + " at " + attraction + ": " + judged + " of " + all);
                    bool same = true;
                    foreach (double f in new[] { 1.0, 1.5, -1.0, double.NaN })
                        same &= BitConverter.DoubleToInt64Bits(SkiDayRules.Chance(who, attraction, 1.0, 0.9, 0.2, 60, 0, 1.2, 1.0, k, false, f, 1.0)) == BitConverter.DoubleToInt64Bits(all);
                    Check(same, "TB-GD4", "a factor of 1, or one that is no share, moves the chance");
                }
            Check(GroomDemandRules.LossPct(1.0) == 0 && GroomDemandRules.LossPct(0.999) == 1 && GroomDemandRules.LossPct(0.75) == 25 && GroomDemandRules.LossPct(0.8125) == 19 &&
                  GroomDemandRules.LossPct(double.NaN) == 0, "TB-GD5", "the percent the hub shows");
            string dir = System.IO.Path.Combine("mod", "SkiResortMod", "Systems");
            string jobs = System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "SkiDaySystem.Jobs.cs"));
            Check(jobs.Split(new[] { "aj.GroomFactor, aj.Worth, guestWorth)" }, StringSplitOptions.None).Length == 3, "TB-GD4", "the claim and its measure do not both take the area's factor");
            string answers = System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "SkiOperationsSystem.Answers.cs"));
            string demand = answers.Substring(answers.IndexOf("internal double GroomDemandOf", StringComparison.Ordinal), 700);
            string force = answers.Substring(answers.IndexOf("internal bool InForceFor(Entity gate)", StringComparison.Ordinal), 1100);   // with InForceForTrail and InForce
            Check(demand.Contains("if (!InForceFor(gate) || !m_Rated ||") && force.StartsWith("internal bool InForceFor(Entity gate) => InForce && ForceOf(gate);", StringComparison.Ordinal) &&
                  force.Contains("ReadSeason(store: false);"), "TB-GD6", "the claim pass judges an area in its free season");
            Check(!demand.Contains("Ready()") && !demand.Contains("ReadBuildings") && !force.Contains("Ready()") && !force.Contains("ReadBuildings"), "TB-GD6",
                  "the claim pass reads the buildings");
            string text = System.IO.File.ReadAllText(System.IO.Path.Combine("mod", "SkiResortMod", "LocaleEN.cs"));
            Check(text.Contains($"never groomed draws {100 - (int)Math.Round(100 * GroomDemandRules.Never)}% fewer guests"), "TB-GD5", "the tooltip names other numbers than the rule");
            Check(OperationsPrices.SnowmakingPerHaMonth(true) == 88 && OperationsPrices.SnowmakingPerHaMonth(false) == 350, "TB-OP8", "the Trail tile names another snowmaking charge than the bill");
            Check(SkiMoneyRules.LiftClosedShare == OperationsPrices.OffShare, "TB-OP7", "a closed lift and a closed building pay different parts");
        }

        /// <summary>TB-OP6, the trail's bill: during the free season as in 1.1. With the buildings needed, grooming follows the part really
        /// groomed and snowmaking the part really fed, both at PerHaShare. Lights and a cat track's grooming stay whole.
        /// TB-OP7, the bought units: none for the first, a tenth while switched off. A sale brings back less than the price.</summary>
        private static void OperationsBill()
        {
            TrailSnowModel Line(byte kind, int flags, float gunShare)
            {
                uint frame = 1;
                TrailSnowModel m = SnowLine(800f, 20f, kind, flags, 1000f, 400f);
                m.GunShare = gunShare;
                SnowRun(m, 0.25f, 0f, 500f, Fill(80, 0f), ref frame);
                return m;
            }

            TrailSnowModel full = Line(TrailRules.TrailGroomed, TrailRules.FlagSnowmaking | TrailRules.FlagLights, 1f);
            RunUpkeep free = TrailSnowRules.Upkeep(full, true);
            full.BilledAtBuildings = true;
            RunUpkeep all = TrailSnowRules.Upkeep(full, true);
            full.GroomShare = 0.5f;
            RunUpkeep half = TrailSnowRules.Upkeep(full, true);
            full.GroomShare = 0f;
            RunUpkeep none = TrailSnowRules.Upkeep(full, true);
            full.GroomShare = float.NaN;
            RunUpkeep nan = TrailSnowRules.Upkeep(full, true);
            const float s = OperationsPrices.PerHaShare;
            Check(free.Grooming > 0f && free.Snowmaking > 0f && free.Lights > 0f && Near(all.Grooming, free.Grooming * s, 0.01f) && Near(all.Snowmaking, free.Snowmaking * s, 0.01f) &&
                  all.Lights == free.Lights && all.GroomedHa == free.GroomedHa, "TB-OP6", $"with the buildings a trail pays {all.Grooming:F0} + {all.Snowmaking:F0}, before {free.Grooming:F0} + {free.Snowmaking:F0}");
            Check(Near(half.Grooming, all.Grooming * 0.5f, 0.01f) && Near(half.GroomedHa, all.GroomedHa * 0.5f, 0.001f) && half.Snowmaking == all.Snowmaking && none.Grooming == 0f &&
                  none.GroomedHa == 0f && nan.Grooming == 0f && none.Lights == all.Lights, "TB-OP6", "the grooming bill does not follow the part really groomed");
            TrailSnowModel part = Line(TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 0.5f), dry = Line(TrailRules.TrailGroomed, TrailRules.FlagSnowmaking, 0f);
            part.BilledAtBuildings = dry.BilledAtBuildings = true;
            Check(Near(TrailSnowRules.Upkeep(part, true).Snowmaking, all.Snowmaking * 0.5f, all.Snowmaking * 0.02f) && TrailSnowRules.Upkeep(dry, true).Snowmaking == 0f, "TB-OP6",
                "the snowmaking bill does not follow the part really fed");
            TrailSnowModel track = Line(TrailRules.TrailCatTrack, TrailRules.FlagSnowmaking, 1f);
            RunUpkeep before = TrailSnowRules.Upkeep(track, true);
            track.BilledAtBuildings = true;
            RunUpkeep after = TrailSnowRules.Upkeep(track, true);
            Check(before.Snowmaking > 0f && after.Grooming == before.Grooming && Near(after.Snowmaking, before.Snowmaking * s, 0.01f), "TB-OP6",
                "a cat track pays its grooming in full (it needs no shed) and the share of its snowmaking");

            foreach (bool shed in new[] { true, false })
            {
                float unit = shed ? OperationsPrices.GroomerUpkeep : OperationsPrices.PumpUpkeep;
                Check(OperationsPrices.UnitUpkeep(shed, 1, true) == 0f && OperationsPrices.UnitUpkeep(shed, 0, true) == 0f && OperationsPrices.UnitUpkeep(shed, 4, true) == 3f * unit &&
                      Near(OperationsPrices.UnitUpkeep(shed, 4, false), 0.3f * unit, 0.01f) && OperationsPrices.Sell(shed) > 0 && OperationsPrices.Sell(shed) < OperationsPrices.Buy(shed),
                      "TB-OP7", (shed ? "groomers" : "pumps") + ": the first is free, three more pay three, off a tenth");
            }
        }
    }
}
