// The season pass by the season dates (SkiPassSeasonRules.cs). The oracle of "today" is SkiPassPlanRules without a season.
// PS-1 with the map's own dates everything is as before, bit for bit. PS-2 the worth of a pass, by hand. PS-3 the worth of every month pair:
// more months never lower it, June to May sells no more than the months with snow. PS-4 the default plan's sale months, every pair, in both
// hemispheres. PS-5 the value left, every pair. PS-6 months changed while a season's sale runs or is over: the lock holds, no second sale.
// PS-7 an own plan with only a price follows the season, months picked on the strip stay.

using System;
using System.Linq;
using SkiResortMod.Systems;
using Plan = SkiResortMod.Systems.SkiPassPlanRules.Plan;

namespace ResortBatch
{
    public static class PassSeasonTests
    {
        private const float Lapse = 0.01f;
        private static readonly float[] Normal = { -6.6f, -6.6f, -1.9f, 2.8f, 9.1f, 16.5f, 21.1f, 16.9f, 8.6f, 0.7f, -7.7f, -8.2f };
        private static readonly float[] Arctic = { -20f, -19f, -15f, -9f, -3f, 2f, 5f, 3f, -1f, -8f, -14f, -18f };
        private static readonly float[] Warm = { 8.7f, 10.8f, 13.7f, 16.8f, 18.7f, 22.4f, 26.7f, 23.7f, 17.8f, 16.6f, 14.2f, 9.2f };
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            MapDates();
            ByHand();
            EveryPair();
            Sales();
            ValueLeft();
            Locked();
            OwnPrice();
            s_Check = null;
        }

        private static bool Check(bool ok, string where, string msg) => s_Check(ok, where, msg);

        private static SeasonClimate December(float[] months) => new SeasonClimate
        {
            WinterStart = 11f / 12f, WinterEnd = 14f / 12f, SummerStart = new[] { 5f / 12f }, SummerSpan = new[] { 0.25f }, MonthC = months,
        };

        private static SeasonClimate June(float[] december) => new SeasonClimate
        {
            WinterStart = 5f / 12f, WinterEnd = 8f / 12f, SummerStart = new[] { 11f / 12f }, SummerSpan = new[] { 0.25f },
            MonthC = Enumerable.Range(0, 12).Select(m => december[(m + 6) % 12]).ToArray(),
        };

        private static SeasonWindow Map(SeasonClimate c, float height) => SeasonWindowRules.Automatic(c, SeasonWindowRules.ColdMonths(c, height, 0f, Lapse));

        private static PassSeason Own(SeasonClimate c, float height, int open, int close) =>
            SkiPassSeasonRules.Of(SeasonWindowRules.OwnMonths(c, open, close), Map(c, height), c, height, 0f, Lapse, SkiMoneyRules.SeasonFirstMonthOf(c.WinterStart));

        private static void MapDates()
        {
            int wrong = 0;
            foreach (SeasonClimate c in new[] { December(Normal), December(Arctic), December(Warm), June(Normal), June(Arctic) })
                foreach (float height in new[] { 0f, 600f, 2500f, float.NaN })
                {
                    SeasonWindow map = Map(c, height);
                    PassSeason s = SkiPassSeasonRules.Of(map, map, c, height, 0f, Lapse, SkiMoneyRules.SeasonFirstMonthOf(c.WinterStart));
                    if (s.Own || s.Worth != 1.0 || s.SaleMask != SkiPassPlanRules.DefaultSaleMask || s.RiseMask != SkiPassPlanRules.DefaultRiseMask)
                        wrong++;
                    foreach (int ticket in new[] { 0, 5, 65, 120, 246, 500 })
                    {
                        if (SkiPassSeasonRules.Ticket(ticket, s.Worth) != ticket)
                            wrong++;
                        var a = SkiPassPlanRules.Resolve(false, 0, 0, default, SkiPassPlanRules.NoLock, default, 2030, ticket, 400);
                        var b = SkiPassPlanRules.Resolve(false, 0, 0, default, SkiPassPlanRules.NoLock, default, 2030, ticket, 400, s.SaleMask, s.RiseMask);
                        if (!a.Plan.SameAs(b.Plan) || !a.Next.SameAs(b.Next) || a.OnDefault != b.OnDefault)
                            wrong++;
                        for (int k = 0; k < 12 * 24; k++)
                            if (SkiPassPlanRules.SalePrice(a.Plan, a.Ticket, k / 24.0) != SkiPassPlanRules.SalePrice(b.Plan, b.Ticket, k / 24.0) ||
                                SkiPassPlanRules.WindowPosition(a.Plan, k / 24.0) != SkiPassPlanRules.WindowPosition(b.Plan, k / 24.0))
                                wrong++;
                    }
                }
            Check(wrong == 0, "PS-1", wrong + " numbers moved with the map's own dates");
        }

        private static void ByHand()
        {
            SeasonClimate n = December(Normal), a = December(Arctic), w = December(Warm);
            void Is(SeasonClimate c, float height, int open, int close, double want, string what)
            {
                double got = Own(c, height, open, close).Worth;
                Check(Math.Abs(got - want) < 0.005, "PS-2", $"{what}: a pass is worth {got:F3}, want {want:F2}");
            }
            // normal: Nov to Feb 1 each, Mar 0.69, Apr and May 0.25 (the map's own months), Oct 0.43: the map's season has 5.19
            Is(n, 0f, 11, 1, 0.578, "normal, December to February");
            Is(n, 0f, 11, 2, 0.711, "normal, December to March");
            Is(n, 0f, 9, 4, 1.083, "normal, October to May");
            Is(n, 0f, 5, 4, 1.083, "normal, June to May");
            Is(n, 0f, 10, 3, 0.952, "normal, November to April");
            // arctic at +600 m: September to May 1 each, June 0.9, July 0.6, August 0.8
            Is(a, 600f, 11, 1, 0.5, "arctic, December to February (floor)");
            Is(a, 600f, 11, 2, 0.5, "arctic, December to March (floor)");
            Is(a, 600f, 9, 4, 8.0 / 9.0, "arctic, October to May");
            Is(a, 600f, 5, 4, 1.25, "arctic, June to May (cap)");
            Is(w, 0f, 5, 4, 1.0, "warm, June to May");
            Is(w, 0f, 11, 2, 4.0 / 7.0, "warm, December to March");
            Is(n, float.NaN, 11, 1, 1.0, "height unknown");
            Check(SkiPassSeasonRules.Ticket(100, 0.5) == 50 && SkiPassSeasonRules.Ticket(65, 0.711) == 46 && SkiPassSeasonRules.Ticket(0, 1.25) == 0, "PS-2", "the ticket a pass is judged against");
        }

        private static void EveryPair()
        {
            foreach (SeasonClimate c in new[] { December(Normal), December(Arctic), December(Warm), June(Normal) })
                foreach (float height in new[] { 0f, 300f, 600f })
                {
                    int wrong = 0;
                    double most = 0.0;
                    for (int open = 0; open < 12; open++)
                        for (int len = 1; len <= 12; len++)
                        {
                            double worth = Own(c, height, open, (open + len - 1) % 12).Worth;
                            most = Math.Max(most, worth);
                            if (!(worth >= SkiPassSeasonRules.WorthMin && worth <= SkiPassSeasonRules.WorthMax))
                                wrong++;
                            if (len > 1 && worth < Own(c, height, open, (open + len - 2) % 12).Worth)
                                wrong++;
                        }
                    Check(wrong == 0, "PS-3", $"+{height} m: {wrong} month pairs out of range or worth less with a month more");
                    // the months without snow sell nothing: a whole year is worth exactly its months with snow
                    double cold = Enumerable.Range(0, 12).Sum(m => SkiPassSeasonRules.SnowMonth(c, m, Map(c, height), height, 0f, Lapse));
                    double map = Enumerable.Range(0, 12).Where(m => SeasonWindowRules.InDates(Map(c, height), (m + 0.5f) / 12f)).Sum(m => SkiPassSeasonRules.SnowMonth(c, m, Map(c, height), height, 0f, Lapse));
                    Check(Math.Abs(most - Math.Min(SkiPassSeasonRules.WorthMax, cold / map)) < 1e-9, "PS-3", $"+{height} m: the best season is worth {most:F3}, its months with snow {cold / map:F3}");
                }
        }

        private static void Sales()
        {
            (int Sale, int Rise) Of(int open, int close)
            {
                PassSeason s = Own(December(Normal), 0f, open, close);
                return (s.SaleMask, s.RiseMask);
            }
            Check(Of(10, 4) == (0x01E, 0x008) && Of(10, 2) == (0x01E, 0x008), "PS-4", "a November opening does not sell as the map's season");
            Check(Of(11, 1) == (0x03C, 0x010) && Of(0, 2) == (0x078, 0x020), "PS-4", "December (January) sells September (October) to its opening");
            Check(Of(9, 4) == (0x00F, 0x004) && Of(8, 4) == (0x007, 0x004) && Of(7, 4) == (0x003, 0x002), "PS-4", "October, September and August start at the turn and end at the opening");
            Check(Of(6, 4) == (0x00F, 0x004) && Of(5, 4) == (0x00F, 0x004) && Of(4, 3) == (0x00F, 0x004) && Of(2, 9) == (0x00F, 0x004), "PS-4", "a season that runs over the turn sells from the turn on");
            Check(Of(3, 5) == (0x3C0, 0x100) && Of(5, 5) == (0xF00, 0x400), "PS-4", "a short spring season does not sell before its opening");
            Check(Of(6, 7) == (0x003, 0x002) && Of(6, 6) == (0x001, 0) && Of(5, 6) == (0x001, 0) && Of(4, 7) == (0x003, 0x002) && Of(5, 8) == (0x007, 0x004), "PS-4", "a short summer season sells after its last month");
            int wrong = 0, south = 0, closed = 0;
            for (int open = 0; open < 12; open++)
                for (int close = 0; close < 12; close++)
                {
                    PassSeason s = Own(December(Normal), 0f, open, close), j = Own(June(Normal), 0f, (open + 6) % 12, (close + 6) % 12);
                    Plan p = SkiPassPlanRules.DefaultPlan(400, s.SaleMask, s.RiseMask);
                    if (!SkiPassPlanRules.Sanitize(p).SameAs(p) || SkiPassPlanRules.Count(s.SaleMask) > SkiPassSeasonRules.SaleMonths ||
                        SkiPassPlanRules.Count(s.SaleMask) < 1 || SkiPassPlanRules.Count(s.RiseMask) != (SkiPassPlanRules.Count(s.SaleMask) > 1 ? 1 : 0))
                        wrong++;
                    if (!SeasonWindowRules.InDates(SeasonWindowRules.OwnMonths(December(Normal), open, close), ((6 + SkiPassPlanRules.LastBit(s.SaleMask)) % 12 + 0.5f) / 12f))
                        closed++;
                    if (s.SaleMask != j.SaleMask || s.RiseMask != j.RiseMask || Math.Abs(s.Worth - j.Worth) > 1e-6)
                        south++;
                }
            Check(wrong == 0, "PS-4", wrong + " month pairs without a sale of one to four months, at two prices from two months on");
            Check(closed == 0, "PS-4", closed + " month pairs sell passes after the area closed");
            Check(south == 0, "PS-4", south + " month pairs differ on a June winter");
        }

        private static void ValueLeft()
        {
            foreach (SeasonClimate c in new[] { December(Normal), December(Arctic), June(Normal) })
            {
                int first = SkiMoneyRules.SeasonFirstMonthOf(c.WinterStart) - 1, wrong = 0, early = 0, more = 0;
                SkiPassPlanRules.WinterSpan(c.WinterStart, c.WinterEnd, first + 1, out double ws, out double we);
                SeasonWindow map = Map(c, 300f);
                int mapLast = Enumerable.Range(0, 12).Last(i => SeasonWindowRules.InDates(map, ((first + i) % 12 + 0.5f) / 12f));
                for (int open = 0; open < 12; open++)
                    for (int close = 0; close < 12; close++)
                    {
                        PassSeason s = Own(c, 300f, open, close);
                        int start = (open - first + 12) % 12, last = (close - first + 12) % 12, sale = SkiPassPlanRules.LastBit(s.SaleMask);
                        double was = 1.0;
                        for (int k = 0; k <= 12 * 24; k++)
                        {
                            double pos = k / 24.0, v = SkiPassSeasonRules.ValueLeft(s, pos, ws, we);
                            if (pos >= s.FullUntil && start <= last && last <= mapLast && v > SkiPassPlanRules.ValueLeft(pos, ws, we))
                                more++;
                            if (!(v >= 0.0 && v <= was + 1e-12) || (pos < s.FullUntil && v != 1.0))
                                wrong++;
                            // the sale before an opening: no buyer of the default plan weighs a part of a season
                            if (sale == start && s.FullUntil == start + 1 && pos < sale + 1 && v != 1.0)
                                early++;
                            // the end: the last month's, when the season does not run over the turn
                            if (last > start && pos >= last + 1 && v != 0.0)
                                wrong++;
                            was = v;
                        }
                        if (SkiPassSeasonRules.ValueLeft(s, 12.0, ws, we) != 0.0 || SkiPassSeasonRules.ValueLeft(s, double.NaN, ws, we) != 0.0)
                            wrong++;
                    }
                Check(wrong == 0, "PS-5", wrong + " positions where the value left rises, is not full before the season or not 0 after it");
                Check(more == 0, "PS-5", more + " positions where a season that closes no later than the map's has more left for a late buyer");
                Check(early == 0, "PS-5", early + " positions of a sale before the opening with less than the full value");
            }
            double Left(PassSeason s, double pos) => SkiPassSeasonRules.ValueLeft(s, pos, 5.0, 8.0);
            PassSeason april = Own(December(Normal), 0f, 10, 3);   // the winter counts, as with the map's dates
            Check(Math.Abs(Left(april, 7.5) - 1.0 / 6.0) < 1e-9 && Left(april, 8.0) == 0.0 && Left(april, 4.9) == 1.0, "PS-5", "November to April: February as with the map's months");
            PassSeason june = Own(December(Arctic), 600f, 8, 5);   // September to June: October to May 1 each, June 0.9
            Check(june.Later && Math.Abs(Left(june, 8.0) - 3.9 / 8.9) < 0.001 && Math.Abs(Left(june, 11.0) - 0.9 / 8.9) < 0.001, "PS-5", "arctic, September to June: March 1 and June 1");
            Check(!Own(December(Normal), 0f, 10, 5).Later, "PS-5", "a June without snow leaves a late buyer more");
            PassSeason january = Own(December(Normal), 0f, 0, 2);
            Check(Left(january, 6.9) == 1.0 && Left(january, 7.0) <= 1.0 / 3.0 + 1e-9, "PS-5", "January to March: all of it is ahead up to the opening month");
            Check(Left(Own(December(Normal), 0f, 5, 4), 3.0) == 1.0, "PS-5", "June to May on a normal map: the snowless summer months count down");
        }

        private static void OwnPrice()
        {
            const byte own = SkiPassPlanRules.FlagOwnPlan;
            PassSeason year = Own(December(Normal), 0f, 5, 4), map = SkiPassSeasonRules.Automatic;
            SkiPassPlanRules.Resolved At(Plan p, PassSeason s) => SkiPassPlanRules.Resolve(true, own, 0, p, SkiPassPlanRules.NoLock, default, 2030, 100, 400, s.SaleMask, s.RiseMask);
            // a plan of 1.0.x to 1.1.x: a price of the area's own, the months of that time
            var old = new Plan(300, 20, 0x01E, 0x008);
            Check(At(old, map).Plan.SameAs(old), "PS-7", "an old plan sells as before with the map's months");
            Check(At(old, year).Plan.SameAs(new Plan(300, 20, 0x00F, 0x004)) && At(old, year).OnDefault == 0, "PS-7", "an old plan with only a price does not follow June to May");
            // June to May first, then a price, then a rise, then back to the map's months
            var next = SkiPassPlanRules.Resolve(false, 0, 0, default, SkiPassPlanRules.NoLock, default, 2030, 100, 400, year.SaleMask, year.RiseMask).Next;
            Plan p1 = SkiPassPlanRules.EditSeed(false, default, next);
            p1.Early = 500;
            Plan p2 = SkiPassPlanRules.EditSeed(true, SkiPassPlanRules.Sanitize(p1), next);
            p2.RisePct = 0;
            p2 = SkiPassPlanRules.Sanitize(p2);
            Check(At(p2, year).Plan.SameAs(new Plan(500, 0, 0x00F, 0x004)), "PS-7", "a price and a rise set in June to May");
            Check(At(p2, map).Plan.SameAs(new Plan(500, 0, 0x01E, 0x008)), "PS-7", "back to the map's months: August to November");
            // months from the strip stay, whatever the season and the later price edits
            var strip = new Plan(500, 15, 0x01C, 0x008);
            Plan p3 = SkiPassPlanRules.EditSeed(true, strip, next);
            Check(SkiPassPlanRules.MonthsSet(strip) && p3.SameAs(strip) && At(strip, year).Plan.SameAs(strip) && At(strip, map).Plan.SameAs(strip), "PS-7", "the player's own months moved");
            // with the map's months every plan resolves to itself
            int moved = 0;
            for (int sale = 0; sale < 4096; sale++)
                for (int rise = 0; rise < 4096; rise += 4)
                {
                    Plan p = SkiPassPlanRules.Sanitize(new Plan(260, 15, sale, rise));
                    if (!At(p, map).Plan.SameAs(p))
                        moved++;
                }
            Check(moved == 0, "PS-7", moved + " own plans move with the map's months");
        }

        private static void Locked()
        {
            int wrong = 0, second = 0;
            for (int pair = 0; pair < 144; pair++)
            {
                PassSeason a = Own(December(Normal), 0f, pair / 12, pair % 12);
                for (int other = 0; other < 145; other++)
                {
                    PassSeason b = other == 144 ? SkiPassSeasonRules.Automatic : Own(December(Normal), 0f, other / 12, other % 12);
                    var before = SkiPassPlanRules.Resolve(false, 0, 0, default, SkiPassPlanRules.NoLock, default, 2030, 100, 400, a.SaleMask, a.RiseMask);
                    double over = SkiPassPlanRules.LastBit(a.SaleMask) + 1;
                    if ((over < 12 && !SkiPassPlanRules.LockDue(before, over, true)) || SkiPassPlanRules.LockDue(before, over - 0.01, true))
                        wrong++;
                    // a pass is sold: the plan is locked, then the months change
                    var after = SkiPassPlanRules.Resolve(true, SkiPassPlanRules.FlagLockedDefault, 0, default, 2030, before.Plan, 2030, 100, 400, b.SaleMask, b.RiseMask);
                    var next = SkiPassPlanRules.Resolve(true, SkiPassPlanRules.FlagLockedDefault, 0, default, 2030, before.Plan, 2031, 100, 400, b.SaleMask, b.RiseMask);
                    for (int m = 0; m < 12; m++)
                        if (SkiPassPlanRules.SalePrice(after.Plan, 100, m + 0.5) != SkiPassPlanRules.SalePrice(before.Plan, 100, m + 0.5))
                            second++;
                    if (after.OnDefault != 1 || after.Next.SaleMask != b.SaleMask || next.Plan.SaleMask != b.SaleMask || next.OnDefault != 1 || SkiPassPlanRules.LockDue(after, 11.9, true))
                        wrong++;
                }
            }
            Check(second == 0, "PS-6", second + " months in which new season months move or repeat a sale that has started");
            Check(wrong == 0, "PS-6", wrong + " changes that miss the next year's sale or lose the pool pass");
        }
    }
}
