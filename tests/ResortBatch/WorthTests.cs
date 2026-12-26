// WorthTests - tests for tests/ResortBatch: what a day at a ski area is worth (SkiWorthRules: the price curves, the residents' cap, the ticket a
// pass, a lesson and a pass limit are judged against, the lodge that carries the attraction) and the pass limit (SkiPassRules.PassLimit,
// SkiDayRules.FullDayRoom). A `public static class WorthTests` with `Run(check)`. Program.Main calls it. W-1..W-16.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;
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
            TwoAreaSale(check);
            TwoAreaArrival(check);
            SaleWithReload(check);
            Carrier(check);
            OnePlace(check);
            PassTicketRule(check);
            OneSale(check);
            PowerCut(check);
            NotReadyYet(check);
        }

        private static void Worth(Func<bool, string, string, bool> check)
        {
            foreach (int a in new[] { -5, 0, 44, 99, 100 })
                check(W.DayWorth(a) == 1.0, "W-1 a day is worth exactly 1 at attraction " + a, S(W.DayWorth(a)));
            check(W.DayWorth(157) == 1.57 && W.DayWorth(188) == 1.88 && W.DayWorth(200) == 2.0 && W.DayWorth(208) == 2.08 && W.DayWorth(300) == 3.0 && W.DayWorth(999) == 3.0, "W-1 one hundredth a point above 100, 3 at most", "");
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
            for (int a = 100; a <= 300; a += 10)
                for (int p = 0; p <= 200; p += 10)
                {
                    double q = W.DayWorth(a);
                    if (p * a % 100 == 0 && p * a / 100 <= D.PriceMax)   // the curve holds above the slider's end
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
            foreach (int a in new[] { 60, 100, 150, 200, 250, 300 })
            {
                int best = Enumerable.Range(0, D.PriceMax + 1).OrderByDescending(p => p * D.PriceFactor(p, 0, W.DayWorth(a))).First();
                check(Math.Abs(best - 120 * W.DayWorth(a)) <= 1, "W-3 the best ticket at attraction " + a, "got " + best);
            }
            check(D.PriceMax == SkiMoneyRules.TicketPriceMax && D.PriceFactor(400, 40, 2.0) == 0.3 && D.PriceFactor(9999, 0, 3.0) == D.PriceFactor(500, 0, 3.0) && D.PriceFactor(500, 0, 3.0) < D.PriceFactor(400, 0, 3.0),
                  "W-3 the slider's end is 500 and the curve holds there", "");
            check(Near(D.PriceFactor(380, 40, 3.0), 380.0 / 600.0) && Near(D.PriceFactor(500, 40, 3.0), 260.0 / 600.0), "W-3 at attraction 300 the best ticket still turns guests away", "");
        }

        private static void Judged(Func<bool, string, string, bool> check)
        {
            bool same = true;
            for (int t = 0; t <= 200; t++)
                same &= W.JudgedTicket(t, 1.0) == t;
            check(same, "W-4 a ticket up to 200 is judged as itself", "");
            check(W.JudgedTicket(400, 1.0) == 200 && W.JudgedTicket(400, 1.5) == 300 && W.JudgedTicket(400, 2.0) == 400 && W.JudgedTicket(-5, 2.0) == 0 &&
                  W.JudgedTicket(400, double.NaN) == 200, "W-4 above that no more than 200 x the worth", "");
            check(6 * SkiMoneyRules.TicketPriceMax <= SkiMoneyRules.PassPriceMax, "W-4 the pass slider reaches 6 x the dearest ticket, where a full hill earns the most", "");
            check(W.BestTicket(40, 3.0) < SkiMoneyRules.TicketPriceMax && 6 * W.BestTicket(40, 3.0) < SkiMoneyRules.PassPriceMax, "W-4 the best prices of the best resort lie inside the sliders", "");
        }

        private static void Cap(Func<bool, string, string, bool> check)
        {
            var k = new D.Knobs { LocalsPct = 20, TouristsPct = 25, ReachKm = 10, PowderPct = 0 };
            double At(D.GuestKind who, int a, bool pass) => D.Chance(who, a, 0.3, 1, 0, 0, 0, 1, 1, k, pass, 1.0, W.DayWorth(a));
            check(Near(At(D.GuestKind.Resident, 100, false), 0.20) && Near(At(D.GuestKind.Resident, 150, false), 0.30) && Near(At(D.GuestKind.Resident, 200, false), 0.40) &&
                  Near(At(D.GuestKind.Resident, 300, false), 0.60), "W-5 residents next door: 20 % at 100, 30 % at 150, 40 % at 200, 60 % at 300", "");
            check(Near(At(D.GuestKind.Resident, 200, true), 0.40), "W-5 pass holders have the same cap", "");
            check(Near(At(D.GuestKind.Tourist, 200, false), D.Chance(D.GuestKind.Tourist, 200, 0.3, 1, 0, 0, 0, 1, 1, k, false)), "W-5 the tourists' cap stays", "");
        }

        private static void Room(Func<bool, string, string, bool> check)
        {
            void Row(double runs, double lodges, int targets, int lifts, int want, SkiDayLimit by, string name)
            {
                int got = D.FullDayRoom(runs, lodges, targets, lifts, out SkiDayLimit limit);
                check(got == want && limit == by, "W-6 " + name, "got " + got + " by " + limit);
            }
            Row(634, 3920, 2, 5000, 634, SkiDayLimit.Runs, "the trails limit the room");
            Row(5000, 720, 2, 900, 720, SkiDayLimit.Lodges, "the lodges do");
            Row(5000, 1080, 1, 700, 700, SkiDayLimit.Lifts, "the lifts do");
            Row(634, 720, 1, -1, 634, SkiDayLimit.Runs, "an area without lifts is not limited by them");
            Row(0, 720, 1, 900, 720, SkiDayLimit.Lodges, "a tram without trails: the least of its lodges and lifts");
            Row(double.NaN, 1080, 1, 500, 500, SkiDayLimit.Lifts, "a tram without trails, its cabins smaller");
            Row(634, 720, 1, 0, 0, SkiDayLimit.Lifts, "every lift closed for a whole day: no room, not a room without lifts");
            Row(634, 0, 0, 900, 0, SkiDayLimit.Lodges, "no lodge: no room");
            Row(634, 720, 0, 900, 0, SkiDayLimit.Lodges, "no lodge a guest can reach: no room");
        }

        private static void Limit(Func<bool, string, string, bool> check)
        {
            check(SkiPassRules.PassLimit(634, 1.0) == 634 && SkiPassRules.PassLimit(634, 0.5) == 317 && SkiPassRules.PassLimit(634, 0.0) == 0 &&
                  SkiPassRules.PassLimit(634, 1.7) == 634 && SkiPassRules.PassLimit(634, double.NaN) == 0, "W-7 the limit is the room x the demand", "");
            check(SkiPassRules.PassLimit(-1, 1.0) == -1 && SkiPassRules.PassesLeft(-1, 5000) == int.MaxValue, "W-7 no room known: no limit", "");
            check(SkiPassRules.PassesLeft(634, 600) == 34 && SkiPassRules.PassesLeft(634, 1319) == 0 && SkiPassRules.PassesLeft(634, -1) == 634,
                  "W-7 sold passes above a new limit stay, and no more are sold", "");
            // Income of a sold-out hill = price x limit(price). With the limit x the demand it has its best price at 6 x the best ticket, not at the
            // slider's end (a fixed limit would earn most at 11 x).
            foreach (int ticket in new[] { 60, 100, 200, 300, 380 })
            {
                int best = Enumerable.Range(1, SkiMoneyRules.PassPriceMax / 20).Select(i => i * 20)
                    .OrderByDescending(p => (long)p * SkiPassRules.PassLimit(100000, SkiMoneyRules.PassFactor(p, ticket))).First();
                check(Math.Abs(best - 6 * ticket) <= 20, "W-7 the best pass price of a full hill at ticket " + ticket, "got " + best);
            }
        }

        /// <summary>Two areas on one line, A at 2 km and B at 6 km of a home at 0 (and other homes): which one asks before the season.</summary>
        private static void TwoAreaSale(Func<bool, string, string, bool> check)
        {
            const float A = 2000f, B = 6000f;
            const int ReachKm = 7;
            // Who asks a home at x: 1 = A, 2 = B, 3 = both, 0 = nobody
            int Asks(float x, bool aSells, bool aSoldOut, bool bSells, bool bSoldOut, bool twoAreas = true)
            {
                SkiPassRules.OtherAreas ofA = SkiPassRules.OtherAreas.None, ofB = SkiPassRules.OtherAreas.None;
                if (twoAreas)
                    ofA.Add(Math.Abs(x - B), bSells && !bSoldOut, bSoldOut);
                ofB.Add(Math.Abs(x - A), aSells && !aSoldOut, aSoldOut);
                bool byA = aSells && Math.Abs(x - A) <= ReachKm * 1000f && ofA.AskedHere(Math.Abs(x - A), aSoldOut, ReachKm);
                bool byB = twoAreas && bSells && Math.Abs(x - B) <= ReachKm * 1000f && ofB.AskedHere(Math.Abs(x - B), bSoldOut, ReachKm);
                return (byA ? 1 : 0) | (byB ? 2 : 0);
            }
            // The pass B sells a home at x, both areas on the default plan: where it is good, 1 = A, 2 = B, 3 = both
            int GoodAt(float x, bool aSoldOut, byte pool = SkiPassPlanRules.AreaFlagPool)
            {
                SkiPassRules.OtherAreas ofB = SkiPassRules.OtherAreas.None;
                ofB.Add(Math.Abs(x - A), !aSoldOut, aSoldOut);
                byte flags = ofB.PassFlags(pool, Math.Abs(x - B));
                return (SkiPassPlanRules.PassValidAt(true, flags, false, false, true, true, 0, 0) ? 1 : 0) | (SkiPassPlanRules.PassValidAt(true, flags, true, false, true, true, 0, 0) ? 2 : 0);
            }
            check(Asks(0f, true, true, true, false) == 2 && GoodAt(0f, true) == 2, "TA-4 A is sold out: the pass B sells A's household is good at B only", "got " + GoodAt(0f, true));
            check(Asks(4000f, true, true, true, false) == 2 && GoodAt(4000f, true) == 2, "TA-4 the same at a home halfway", "");
            check(Asks(5000f, true, true, true, false) == 2 && GoodAt(5000f, true) == 3, "TA-4 B's own household: good at both, A sold out or not", "");
            check(GoodAt(0f, false) == 3 && GoodAt(5000f, false) == 3, "TA-4 A has some left: good at both", "");
            check(GoodAt(0f, false, 0) == 2 && GoodAt(5000f, true, 0) == 2, "TA-4 an area with its own plan sells passes for itself only", "");
            check(SkiPassRules.OtherAreas.None.PassFlags(SkiPassPlanRules.AreaFlagPool, 6000f) == SkiPassPlanRules.AreaFlagPool, "TA-4 one area: its passes are as before", "");
            string job = File.ReadAllText(Path.Combine("mod", "SkiResortMod", "Systems", "SkiLiftTicketSystem.Presale.cs"));
            check(job.Contains("others.AskedHere(d, SoldOut != 0, Inputs.Knobs.ReachKm)") && job.Contains("Pool = others.PassFlags(Pool, d)") && job.Contains("others.NoStands(d)"),
                  "TA-4 the sale job asks the same rule", "");
            check(Asks(0f, true, false, true, false) == 1 && Asks(5000f, true, false, true, false) == 2 && Asks(4000f, true, false, true, false) == 3,
                  "TA-4 both sell: the nearest asks, a tie stays in both", "");
            check(Asks(0f, true, true, true, false) == 2, "TA-4 A is sold out: B asks its households", "");
            check(Asks(0f, false, false, true, false) == 2, "TA-4 A does not sell now: B asks", "");
            check(Asks(-3000f, true, true, true, false) == 1, "TA-4 A is sold out and B out of reach: A keeps the household on its list", "");
            check(Asks(0f, true, true, true, true) == 1 && Asks(5000f, true, true, true, true) == 2, "TA-4 both sold out: each keeps its own", "");
            check(Asks(0f, false, false, true, true) == 0, "TA-4 A does not sell now and B is sold out: nobody asks", "");
            bool same = true;
            for (float x = -6000f; x <= 10000f; x += 250f)
                foreach (bool soldOut in new[] { false, true })
                    same &= Asks(x, true, soldOut, false, false, false) == (Math.Abs(x - A) <= ReachKm * 1000f ? 1 : 0);
            check(same, "TA-4 one area asks everybody in its reach, sold out or not", "");
            check(SkiPassRules.NoStands(2000f, 6000f) && SkiPassRules.NoStands(2000f, 2000f) && SkiPassRules.NoStands(2000f, float.PositiveInfinity) &&
                  !SkiPassRules.NoStands(6000f, 2000f), "TA-4 a no at the far area leaves the near one its question", "");
        }

        /// <summary>TA-8: the first-arrival sale with two areas. The pass is good where the hourly sale would make it good, and a household that
        /// said no at one area is asked once more at an area where that pass would not be good.</summary>
        private static void TwoAreaArrival(Func<bool, string, string, bool> check)
        {
            const byte Pool = SkiPassPlanRules.AreaFlagPool, No = SkiMoneyRules.PassFlagDeclined, Twice = SkiMoneyRules.PassFlagDeclined | SkiMoneyRules.PassFlagAskedTwice;
            SkiPassRules.OtherAreas one = SkiPassRules.OtherAreas.None;
            check(one.PassFlags(Pool, 0f) == Pool && one.PassFlags(Pool, float.PositiveInfinity) == Pool && one.NoStands(0f) && one.NoStands(float.PositiveInfinity),
                  "TA-8 one area: a pool pass and a kept no, with a home or without", "");
            SkiPassRules.OtherAreas full = SkiPassRules.OtherAreas.None, open = SkiPassRules.OtherAreas.None, noHome = SkiPassRules.OtherAreas.None;
            full.Add(2000f, false, true);
            open.Add(2000f, false, false);
            noHome.Add(0f, false, true);
            check(full.PassFlags(Pool, 6000f) == 0 && full.PassFlags(Pool, 1000f) == Pool && open.PassFlags(Pool, 6000f) == Pool, "TA-8 a nearer area without a pass left: good here only", "");
            check(noHome.PassFlags(Pool, 0f) == 0 && noHome.NoStands(0f), "TA-8 a household without a home: good here only while another area is full", "");
            check(!open.NoStands(6000f) && open.NoStands(1000f), "TA-8 a no at the farther area is not kept", "");

            // The household at B (sign 2), 6 km from B's nearest lodge and 2 km from A's (sign 1). Areas stand in the list as they come.
            SkiPassRules.ArrivalView At(int here, bool aFull, bool bFull, bool home = true, bool twoAreas = true)
            {
                SkiPassRules.ArrivalView v = SkiPassRules.ArrivalView.From(home, new float2(0f, 0f));
                v.Add(new float2(9000f, 0f), 2, here, bFull);
                v.Add(new float2(0f, 6000f), 2, here, bFull);
                if (twoAreas)
                {
                    v.Add(new float2(-2000f, 0f), 1, here, aFull);
                    v.Add(new float2(-3000f, 0f), 1, here, aFull);
                }
                return v;
            }
            SkiPassRules.ArrivalView atB = At(2, true, false), atA = At(1, true, false);
            check(atB.OwnM == 6000f && atB.Others.NearestM == 2000f && atB.Others.SoldOutM == 2000f, "TA-8 at B: B is its own area, 6 km away, A the other one", "got " + S(atB.OwnM));
            check(atA.OwnM == 2000f && atA.Others.NearestM == 6000f && float.IsPositiveInfinity(atA.Others.SoldOutM), "TA-8 at A the two change places", "got " + S(atA.OwnM));
            check(atB.PassFlags(Pool) == 0 && !atB.NoStands() && atA.PassFlags(Pool) == Pool && atA.NoStands(), "TA-8 A is full: B's pass is good at B only, its no is not kept", "");
            check(At(2, false, false).PassFlags(Pool) == Pool && At(1, false, true).PassFlags(Pool) == Pool, "TA-8 nobody full, or the farther area: a pool pass", "");
            check(At(2, true, false, false).PassFlags(Pool) == 0 && At(2, false, false, false).PassFlags(Pool) == Pool && At(2, true, false, false).NoStands(), "TA-8 no home: every area is as near", "");
            check(At(2, false, true, true, false).PassFlags(Pool) == Pool && At(2, false, true, false, false).PassFlags(Pool) == Pool && At(2, false, true, true, false).NoStands(),
                  "TA-8 one area: always a pool pass and a kept no", "");
            check(SkiPassRules.ArrivalView.From(true, new float2(0f, 0f)).PassFlags(Pool) == Pool, "TA-8 no lodge listed: a pool pass", "");

            // The standing A left, seen from B: asked again?
            bool Again(byte flags, byte pool, bool sameSign, bool onDefault, bool hasArea = true) =>
                SkiPassPlanRules.AsksOnceMore(SkiMoneyRules.PassStandingOf(true, 2030, flags, 2030), flags, SkiPassPlanRules.PassValidAt(hasArea, pool, sameSign, false, onDefault, true, 0, 0), false);
            check(Again(No, 0, false, true) && Again(No, 0, false, false), "TA-8 no to A's own plan: asked once more at B", "");
            check(Again(No, Pool, false, false), "TA-8 no to the default plan at A: asked once more at B with its own plan", "");
            check(!Again(No, Pool, false, true), "TA-8 both on the default plan: the same pass, one answer", "");
            check(!Again(No, 0, true, false) && !Again(No, Pool, true, true), "TA-8 one area never asks again", "");
            check(!Again(Twice, 0, false, true) && !Again(Twice, Pool, false, false), "TA-8 asked twice: no third question", "");
            check(!Again(No, 0, false, true, false), "TA-8 a no from before the per-area prices counts everywhere", "");
            check(!Again(0, 0, false, true), "TA-8 a holder is not asked again", "");
            check(!SkiPassPlanRules.AsksOnceMore(SkiMoneyRules.PassStandingOf(true, 2029, No, 2030), No, false, true), "TA-8 last season's no is no answer: the plain first question", "");
            string job = File.ReadAllText(Path.Combine("mod", "SkiResortMod", "Systems", "SkiLiftTicketSystem.cs"));
            check(job.Contains("pool = view.PassFlags(pool);") && job.Contains("if (again || view.NoStands())") &&
                  job.Contains("ViewOf(q.Household, qs.Sign)") && job.Contains("view.Add(AllTargets[k], AllTargetSigns[k], here, AllSoldOut[k] != 0);") &&
                  job.Contains("AllSoldOut = m_ArrivalSoldOut.AsArray(),") &&
                  job.Contains("SkiPassPlanRules.AsksOnceMore(standing, flags, validHere, cheaper)"), "TA-8 the ticket job asks the same rules", "");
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
            var grand = new W.Carrier { Reachable = true, Capacity = 1080, Index = 9 };
            var frame = new W.Carrier { Reachable = true, Capacity = 360, Index = 1 };
            var frame2 = new W.Carrier { Reachable = true, Capacity = 360, Index = 4 };
            var hotel = new W.Carrier { Reachable = true, Merged = true, Capacity = 5000, Index = 3 };
            var summit = new W.Carrier { Capacity = 1800, Index = 2 };   // no road
            var far = new W.Carrier { Capacity = 1080, Index = 5 };      // a road, but too far from the runs
            var lost = new W.Carrier { Merged = true, Capacity = 9000, Index = 1 };
            // a merged hotel at a road comes before a mountain lodge without one
            var want = new[] { grand, frame, frame2, hotel, summit, far, lost };
            for (int i = 0; i < want.Length; i++)
                for (int j = 0; j < want.Length; j++)
                    check(W.CarriesBefore(want[i], want[j]) == i < j, "W-9 the lodge that carries the attraction: " + i + " before " + j, "");
            // the city's tourism sums squares: one lodge with A adds what N lodges with A / sqrt(N) added
            check(Near(5 * Math.Pow(188 / Math.Sqrt(5), 2), 188.0 * 188.0), "W-9 the city's total is the same", "");
            // the game's own sum (TourismSystem): 200 / (1 + e^(-0.3 x the sum of (a / 100)^2)) - 100. One lodge with 300 alone
            int Appeal(double others, int a) => (int)Math.Round(200.0 / (1.0 + Math.Exp(-0.3 * (others + a * a / 10000.0))) - 100.0);
            check(Appeal(0, 200) == 54 && Appeal(0, 208) == 57 && Appeal(0, 250) == 73 && Appeal(0, SkiResortScore.MaxAttraction) == 87 && Appeal(5, 300) == 97, "W-9 the city's appeal with one resort", "got " + Appeal(0, 300));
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
            check(prices.Contains("SkiWorthRules.DayWorth(w.Attraction)") && prices.Contains("view.PresaleResult.Attraction"), "W-10 from the attraction of the fully open area", "");
            string sale = File.ReadAllText(Path.Combine(dir, "SkiLiftTicketSystem.Presale.cs"));
            int held = sale.IndexOf("res.Held++", StringComparison.Ordinal), hour = sale.IndexOf("SkiPassRules.HourCome(hh.Index", StringComparison.Ordinal);
            check(held > 0 && hour > held && sale.Contains("sold.m_Sign == Sign"), "W-11 every run counts all of the area's passes in force, whatever their buy hour", "");
            check(!File.ReadAllText(Path.Combine(dir, "SaveLayouts.cs")).Contains("Worth"), "W-11 nothing new in a save", "");
            string score = File.ReadAllText(Path.Combine(dir, "SkiResortAttractivenessSystem.cs"));
            check(score.Contains("Reachable = info.HasRoad && (info.Merged || def == null || ") && score.Contains("                                Slopeside(info.Lodge, slot),"), "W-9 the carrying lodge has a road of its own, merged or not, and stands near the runs", "");
            check(score.Contains("SkiResortScore.Compute(input, m_PresaleRuns, m_PresaleLifts, null)"), "W-14 the fully open score reads the lifts as powered", "");
            string gate = File.ReadAllText(Path.Combine(dir, "SkiLiftTicketSystem.cs")), days = File.ReadAllText(Path.Combine(dir, "SkiDaySystem.cs"));
            check(gate.Contains("RunStateKnown = (byte)(known && ap.WorthKnown ? 1 : 0)") && gate.Contains("bool open = ap.WorthKnown && AreaGateNow(") &&
                  days.Contains("(v.WriteHeld || !areaPrice.WorthKnown)"), "W-15 no guest meets the price before the worth is known", "");
            check(prices.Contains("Demand(ap.SalePrice, ap.SeasonTicket, ap.ValueLeft)") && prices.Contains("SeasonTicket = SkiPassSeasonRules.Ticket(w.PassTicket, ps.Worth)") && gate.Contains("DestShare(PassShare, ap.R.Plan.Early, ap.PassTicket,") &&
                  sale.Contains("PassLimit(h.Room, ap.LimitDemand)") && sale.Contains("PassLimit(inputs.Room, ap.LimitDemand)") && !sale.Contains(".Room, ap.Demand)"),
                  "W-12 the sale, the limit and the destination pass read the counted ticket", "");
        }

        /// <summary>A pass counts the ticket only up to the one that earns the most from ski days, so a ticket nobody pays sells no pass more.</summary>
        private static void PassTicketRule(Func<bool, string, string, bool> check)
        {
            foreach (var (tol, worth, want) in new[] { (0, 1.0, 120), (40, 1.0, 140), (20, 1.5, 190), (40, 1.88, 246), (40, 2.0, 260), (40, 3.0, 380) })
            {
                check(W.BestTicket(tol, worth) == want, "W-12 the best ticket at a worth of " + S(worth) + ", tolerance " + tol, "got " + W.BestTicket(tol, worth));
                double top = Enumerable.Range(0, D.PriceMax + 1).Max(p => p * D.PriceFactor(p, tol, worth));
                check(want * D.PriceFactor(want, tol, worth) >= top - 0.5, "W-12 no ticket earns more than " + want, S(top));
                check(W.PassTicket(want, tol, worth) == want && W.PassTicket(want - 25, tol, worth) == want - 25 && W.PassTicket(400, tol, worth) == want && W.PassTicket(0, tol, worth) == 0,
                      "W-12 a ticket counts up to " + want, "");
                // The trick: a ticket of 400 for the sale, lowered to the best one for the winter
                long Sold(int judged) => Enumerable.Range(1, SkiMoneyRules.PassPriceMax / 20).Select(i => i * 20).Max(p => (long)(p * 6300.0 * SkiMoneyRules.PassFactor(p, judged)));
                check(Sold(W.PassTicket(400, tol, worth)) == Sold(W.PassTicket(want, tol, worth)), "W-12 a dear ticket for the sale earns nothing more at a worth of " + S(worth), "");
                check(worth > 2.0 || Sold(W.JudgedTicket(400, worth)) > Sold(want) * 1.3, "W-12 (the rule before paid it more than 30 %)", "");
                double fee = D.PriceFactor(100, tol, worth);
                check(SkiPassRules.DestShare(100, 1600, W.PassTicket(400, tol, worth), fee) == SkiPassRules.DestShare(100, 1600, want, fee), "W-12 the same for the destination pass", "");
            }
        }

        /// <summary>Within one sale the limit moves only when the area changes. A price step, a ticket cut or a shorter winter puts off buyers,
        /// and it closes no sale that has room.</summary>
        private static void OneSale(Func<bool, string, string, bool> check)
        {
            const int room = 634, early = 400;
            int best = W.BestTicket(0, 1.0);
            int LimitAt(int ticket) => SkiPassRules.PassLimit(room, SkiPassRules.LimitDemand(early, ticket, best));
            check(LimitAt(100) == room && LimitAt(60) == room && LimitAt(200) == room, "W-13 the ticket does not move the limit", "got " + LimitAt(60));
            check(LimitAt(0) == 0, "W-13 no limit to sell with lift tickets off", "");
            int stepped = SkiPassRules.SteppedPrice(early);
            int before = SkiPassRules.PassLimit(room, SkiPassPlanRules.Demand(stepped, 100, 0.6));
            check(before < 500 && SkiPassRules.PassesLeft(before, 500) == 0 && SkiPassRules.PassesLeft(LimitAt(100), 500) == 134,
                  "W-13 the default +15 % step in the winter: 134 left to sell (the rule before had closed the sale)", "before " + before);
            check(SkiPassPlanRules.Demand(stepped, 100, 0.6) < SkiPassPlanRules.Demand(early, 100, 1.0), "W-13 the step still puts buyers off", "");
            check(SkiPassRules.PassLimit(room, SkiPassRules.LimitDemand(960, 120, 120)) == room / 2, "W-13 a dear early price still lowers the limit", "");
        }

        /// <summary>A lift without power counts as standing in the fully open score.</summary>
        private static void PowerCut(Func<bool, string, string, bool> check)
        {
            LiftServedRule.Lift At(LiftPower power) => new LiftServedRule.Lift
            {
                Id = new EntityRef { Index = 7, Version = 1 }, Complete = true, Power = power, TopY = 900f, FirstChord = 0, ChordCount = 1, TopXZ = new float2(0f, 1000f),
            };
            var chords = new List<LiftServedRule.Chord> { new LiftServedRule.Chord { A = new float2(0f, 0f), B = new float2(0f, 1000f) } };
            var tops = new List<float3> { new float3(20f, 880f, 990f) };
            bool Served(List<LiftServedRule.Lift> lifts) => LiftServedRule.ServingLift(tops[0], lifts, chords, out _) >= 0;
            var full = new List<LiftServedRule.Lift>();
            foreach (LiftPower cut in new[] { LiftPower.NoPower, LiftPower.Pending })
            {
                var live = new List<LiftServedRule.Lift> { At(cut) };
                check(!Served(live) && LiftServedRule.AllPowered(live, full) && Served(full) && live[0].Power == cut, "W-14 a lift with " + cut + " still serves its trail in the fully open score", "");
            }
            check(!LiftServedRule.AllPowered(new List<LiftServedRule.Lift> { At(LiftPower.Powered) }, full) && full.Count == 1, "W-14 nothing to work out with power everywhere", "");
            var half = At(LiftPower.NoPower);
            half.Complete = false;
            check(!LiftServedRule.AllPowered(new List<LiftServedRule.Lift> { half }, full) && !Served(full), "W-14 an unfinished lift stays out", "");

            // As built, for the resort stars: a lift the player keeps closed for the day serves too, an unfinished one does not
            LiftServedRule.Lift dayOff = At(LiftPower.NoPower), unfinishedOff = half;
            dayOff.ClosedForDay = unfinishedOff.ClosedForDay = true;
            var shut = new List<LiftServedRule.Lift> { dayOff };
            LiftServedRule.AllPowered(shut, full);
            check(!Served(full) && LiftServedRule.AsBuilt(shut, full) && Served(full) && shut[0].ClosedForDay, "W-14 a lift closed for the day serves its trail as built", "");
            check(!LiftServedRule.AsBuilt(new List<LiftServedRule.Lift> { At(LiftPower.Powered) }, full), "W-14 nothing to work out without a lift closed for the day", "");
            check(!LiftServedRule.AsBuilt(new List<LiftServedRule.Lift> { unfinishedOff }, full) || !Served(full), "W-14 an unfinished lift does not serve as built either", "");

            var settings = new SkiResortScore.ScoreSettings { K = 60, BackcountryPercent = 50, SnowGating = false };
            int Attraction(List<SkiResortScore.RunInput> runs, List<SkiResortScore.LiftInput> lifts) => SkiResortScore.Compute(new SkiResortScore.AreaInput
            {
                ActiveLodges = 1, Efficiency = 1.0, Settings = settings, Lodges = new List<SkiResortScore.LodgeInput> { new SkiResortScore.LodgeInput { LodgeIndex = 0 } },
            }, runs, lifts, null).Attraction;
            var run = new SkiResortScore.RunInput { State = SkiResortScore.BandState.Rated, Band = 2, AreaM2 = 60000, Served = true, OpenFactor = 1, TopM = 900, BottomM = 500, Patrolled = true };
            var lift = new SkiResortScore.LiftInput { Complete = true, Powered = true };
            var cutRun = run;
            cutRun.Served = cutRun.Patrolled = false;
            var cutLift = new SkiResortScore.LiftInput { Complete = true, Powered = false, SeasonHeld = true, PlayerClosed = true };
            int whole = Attraction(new List<SkiResortScore.RunInput> { run }, new List<SkiResortScore.LiftInput> { lift });
            int dark = Attraction(new List<SkiResortScore.RunInput> { cutRun }, new List<SkiResortScore.LiftInput> { cutLift });
            int asOpen = Attraction(new List<SkiResortScore.RunInput> { SkiResortScore.AsIfOpen(cutRun, true, true) }, new List<SkiResortScore.LiftInput> { SkiResortScore.AsIfOpen(cutLift) });
            check(whole > dark && asOpen == whole, "W-14 a power cut and a closed patrol hut leave the fully open attraction where it was", whole + ", cut " + dark + ", as if open " + asOpen);
            check(Attraction(new List<SkiResortScore.RunInput> { SkiResortScore.AsIfOpen(cutRun, false, false) }, new List<SkiResortScore.LiftInput> { SkiResortScore.AsIfOpen(cutLift) }) < whole,
                  "W-14 a trail no lift reaches stays out", "");
            check(!SkiResortScore.AsIfOpen(new SkiResortScore.LiftInput { Complete = false }).Complete, "W-14 an unfinished lift stays unfinished", "");
        }

        /// <summary>Until the score is ready after a load, the ticket reads as accepted as 200 is at a worth of 1.</summary>
        private static void NotReadyYet(Func<bool, string, string, bool> check)
        {
            check(W.UnknownWorth(100) == 1.0 && W.UnknownWorth(200) == 1.0 && Near(W.UnknownWorth(246), 1.23) && W.UnknownWorth(400) == 2.0 && W.UnknownWorth(500) == 2.5 && W.UnknownWorth(0) == 1.0, "W-15 the worth before the first score", "");
            bool judged = true;
            for (int t = 0; t <= D.PriceMax; t += 5)
                judged &= W.JudgedTicket(t, W.UnknownWorth(t)) == t;
            check(judged, "W-15 the whole ticket counts until then", "");
            check(SkiMoneyRules.TicketGateOf(246, 1f, false, 5) == SkiMoneyRules.TicketGate.NotKnownYet, "W-15 the gate sells and turns away nobody until then", "");
        }
    }
}
