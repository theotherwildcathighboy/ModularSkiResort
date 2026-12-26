// PlanRulesTests - tests for tests/ResortBatch: SkiPassPlanRules (T284, 1.0.4), the per-area day ticket and season pass plan. It is a
// `public static class PlanRulesTests` with `Run(check)`. Program.Main calls PlanRulesTests.Run(Check).
// The key oracle: the default plan equals the 1.0.3 calendar of SkiPassRules (phase, price, window position) at every season position, and
// its demand before the winter equals SkiMoneyRules.PassFactor bit for bit. The other oracles are literal hand values; the hub's mirror
// (mod/SkiResortUI/tools/test-hub-rules.js T284.*) uses the same literals.
// Not testable headless (ECS): the lock on the sign, the ticket and sale jobs, the send. The bridge pass covers them.

using System;
using System.Globalization;
using SkiResortMod.Systems;
using Plan = SkiResortMod.Systems.SkiPassPlanRules.Plan;
using Phase = SkiResortMod.Systems.SkiPassRules.SalePhase;

namespace ResortBatch
{
    public static class PlanRulesTests
    {
        public static void Run(Func<bool, string, string, bool> check)
        {
            DefaultEqualsCalendar(check);
            Sanitize(check);
            CustomPlans(check);
            ValueLeftTable(check);
            DemandTable(check);
            Resolution(check);
            Validity(check);
            AutomaticTicket(check);
            Automatic(check);
            PoolPrices(check);
            OwnRise(check);
        }

        private static string S(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        private static void DefaultEqualsCalendar(Func<bool, string, string, bool> check)
        {
            bool phase = true, price = true, window = true, demand = true, started = true;
            string first = "";
            foreach (int setting in new[] { 20, 260, 400, 1000, 1980, 2000 })
            {
                Plan p = SkiPassPlanRules.Sanitize(SkiPassPlanRules.DefaultPlan(setting));
                foreach (int ticket in new[] { 0, 5, 80, 100, 200 })
                {
                    for (int k = 0; k < 12 * 64; k++)
                    {
                        double pos = k / 64.0;
                        Phase a = SkiPassPlanRules.PhaseAt(p, pos), b = SkiPassRules.PhaseOf(pos);
                        if (a != b) { phase = false; first = first == "" ? $"phase at {S(pos)}: {a} vs {b}" : first; }
                        int pa = SkiPassPlanRules.SalePrice(p, ticket, pos), pb = SkiPassRules.SalePrice(setting, ticket, b);
                        if (pa != pb) { price = false; first = first == "" ? $"price {setting}/{ticket} at {S(pos)}: {pa} vs {pb}" : first; }
                        if (SkiPassPlanRules.WindowPosition(p, pos) != SkiPassRules.WindowPosition(pos)) window = false;
                        // before the winter (December winter: position 5) value left is 1: the demand is PassFactor exactly
                        double vl = SkiPassPlanRules.ValueLeft(pos, 5.0, 8.0);
                        if (pos < 5.0 && SkiPassPlanRules.Demand(pa, ticket, vl) != SkiMoneyRules.PassFactor(pa, ticket)) demand = false;
                        if (SkiPassPlanRules.SaleOver(p, pos) != (pos >= 5.0)) started = false;
                    }
                }
            }
            check(phase, "T284.1 default plan phase == SkiPassRules.PhaseOf over a sweep", first);
            check(price, "T284.1 default plan price == SkiPassRules.SalePrice over a sweep (settings x tickets)", first);
            check(window, "T284.1 default plan window position == SkiPassRules.WindowPosition", "");
            check(demand, "T284.1 default plan demand before the winter == SkiMoneyRules.PassFactor bit for bit", "");
            check(started, "T284.1 default plan sale is over at season month 5", "");
            check(SkiPassPlanRules.DefaultSaleMask == 0x1E && SkiPassPlanRules.DefaultRiseMask == 0x8 && SkiPassPlanRules.DefaultRisePct == 15,
                  "T284.1 default calendar constants (months 1-4, rise month 3, +15 %)", "");
            // A climate whose winter starts half a month early (season position 4.5): value left stays 1 through the default run.
            SkiPassPlanRules.WinterSpan(10.5f / 12f, 13.5f / 12f, 7, out double ws, out double we);
            check(Math.Abs(ws - 5.0) < 1e-6 && Math.Abs(we - 7.5) < 1e-4, "T284.1 WinterSpan early winter: start held at 5, end 7.5", $"got {S(ws)} .. {S(we)}");
            check(SkiPassPlanRules.ValueLeft(4.99, ws, we) == 1.0, "T284.1 early winter: value left 1 in the default run", "");
            SkiPassPlanRules.WinterSpan(11f / 12f, 14f / 12f, 7, out ws, out we);
            check(Math.Abs(ws - 5.0) < 1e-5 && Math.Abs(we - 8.0) < 1e-4, "T284.1 WinterSpan December winter: 5 .. 8", $"got {S(ws)} .. {S(we)}");
            // June winter (first month January): the winter is season months 5..8 as well
            SkiPassPlanRules.WinterSpan(5f / 12f, 8f / 12f, 1, out ws, out we);
            check(Math.Abs(ws - 5.0) < 1e-5 && Math.Abs(we - 8.0) < 1e-4, "T284.1 WinterSpan June winter: 5 .. 8", $"got {S(ws)} .. {S(we)}");
        }

        private static void Sanitize(Func<bool, string, string, bool> check)
        {
            Plan a = SkiPassPlanRules.Sanitize(new Plan(410, 17, 0b10010, 0b11111111));
            check(a.Early == 420 && a.RisePct == 15 && a.SaleMask == 0b11110 && a.RiseMask == 0b11100,
                  "T284.2 Sanitize: early snapped, rise snapped, gap filled, rises inside the run and not on its first month",
                  $"got {a.Early} {a.RisePct} 0x{a.SaleMask:X} 0x{a.RiseMask:X}");
            Plan b = SkiPassPlanRules.Sanitize(new Plan(5, 90, 0, 0));
            check(b.Early == 20 && b.RisePct == 50 && b.SaleMask == SkiPassPlanRules.DefaultSaleMask && b.RiseMask == 0,
                  "T284.2 Sanitize: early clamped up, rise capped at 50, an empty strip reads the default run", $"got {b.Early} {b.RisePct} 0x{b.SaleMask:X}");
            Plan c = SkiPassPlanRules.Sanitize(new Plan(400, 10, 0xFFF, 0xFFF));
            check(c.SaleMask == 0xFFF && c.RiseMask == 0b1110, "T284.2 Sanitize: at most 3 rises, the first three after the run's first month",
                  $"got 0x{c.RiseMask:X}");
            Plan d = SkiPassPlanRules.Sanitize(new Plan(99999, -5, 0x801 | 0x1000, 0));
            check(d.Early == 3000 && d.RisePct == 0 && d.SaleMask == 0xFFF, "T284.2 Sanitize: early capped, rise floored, first..last filled, bits past month 11 dropped", "");
            check(SkiPassPlanRules.ClampRisePct(12) == 10 && SkiPassPlanRules.ClampRisePct(13) == 15 && SkiPassPlanRules.ClampRisePct(48) == 50,
                  "T284.2 ClampRisePct snaps to 5 (half up)", "");
        }

        private static void CustomPlans(Func<bool, string, string, bool> check)
        {
            // July to January (season months 0-6), three rises of +20 %: Sep, Nov, Jan.
            Plan p = SkiPassPlanRules.Sanitize(new Plan(300, 20, 0x7F, (1 << 2) | (1 << 4) | (1 << 6)));
            int[] want = { 300, 300, 360, 360, 440, 440, 520, 520 };
            bool ok = true;
            string got = "";
            for (int m = 0; m < 8; m++)
            {
                int v = SkiPassPlanRules.PriceInMonth(p, m);
                got += v + " ";
                ok &= v == want[m];
            }
            check(ok, "T284.3 three rises of +20 % from 300: 300, 360, 440, 520 (each snapped to 20)", got);
            check(SkiPassPlanRules.PhaseAt(p, 0.5) == Phase.Opening, "T284.3 July in the run: Opening", "");
            check(SkiPassPlanRules.SalePrice(p, 100, 6.5) == 520 && SkiPassPlanRules.PhaseAt(p, 6.5) == Phase.Stepped, "T284.3 a run into the winter sells in January", "");
            check(SkiPassPlanRules.SalePrice(p, 100, 7.0) == 0 && SkiPassPlanRules.PhaseAt(p, 7.0) == Phase.Closed, "T284.3 after the run: Closed, no price", "");
            check(SkiPassPlanRules.SalePrice(p, 0, 1.0) == 0, "T284.3 tickets off: no pass sale", "");
            check(Math.Abs(SkiPassPlanRules.WindowPosition(p, 3.5) - 0.5) < 1e-12, "T284.3 window position over a 7-month run", "");
            Plan one = SkiPassPlanRules.Sanitize(new Plan(400, 15, 1 << 9, 0));
            check(SkiPassPlanRules.PhaseAt(one, 8.9) == Phase.Before && SkiPassPlanRules.PhaseAt(one, 9.2) == Phase.Opening &&
                  SkiPassPlanRules.PhaseAt(one, 10.0) == Phase.Closed && Math.Abs(SkiPassPlanRules.WindowPosition(one, 9.25) - 0.25) < 1e-12,
                  "T284.3 a 1-month run (April)", "");
            check(SkiPassPlanRules.PriceAfter(new Plan(3000, 50, 0x1E, 0), 3) == 3000, "T284.3 an early price above 2,000 does not rise", "");
            check(SkiPassPlanRules.PriceAfter(new Plan(1900, 15, 0x1E, 0), 1) == 2000 && SkiPassPlanRules.PriceAfter(new Plan(1900, 15, 0x1E, 0), 2) == 2000 &&
                  SkiPassPlanRules.PriceAfter(new Plan(800, 50, 0x1E, 0), 2) == 1800 && SkiPassPlanRules.PriceAfter(new Plan(800, 50, 0x1E, 0), 3) == 2000,
                  "T320.1 a plan from before the 3,000 slider keeps its prices", "");
            check(SkiPassPlanRules.PriceAfter(new Plan(400, 15, 0x1E, 0), 1) == SkiPassRules.SteppedPrice(400), "T284.3 one +15 % rise == SteppedPrice", "");
        }

        private static void ValueLeftTable(Func<bool, string, string, bool> check)
        {
            (double pos, double want)[] rows = { (0.0, 1.0), (4.99, 1.0), (5.0, 1.0), (5.75, 0.75), (6.5, 0.5), (7.25, 0.25), (8.0, 0.0), (11.0, 0.0) };
            foreach (var r in rows)
            {
                double v = SkiPassPlanRules.ValueLeft(r.pos, 5.0, 8.0);
                check(Math.Abs(v - r.want) < 1e-12, "T284.4 ValueLeft(" + S(r.pos) + ", 5, 8)", "got " + S(v) + ", want " + S(r.want));
            }
            check(SkiPassPlanRules.ValueLeft(double.NaN, 5.0, 8.0) == 0.0, "T284.4 ValueLeft NaN position = 0", "");
            check(SkiPassPlanRules.ValueLeft(4.0, 5.0, 5.0) == 1.0 && SkiPassPlanRules.ValueLeft(5.0, 5.0, 5.0) == 0.0, "T284.4 degenerate span", "");
            bool mono = true;
            double last = 2.0;
            for (int k = 0; k <= 1200; k++)
            {
                double v = SkiPassPlanRules.ValueLeft(k / 100.0, 5.0, 8.0);
                mono &= v <= last && v >= 0.0 && v <= 1.0;
                last = v;
            }
            check(mono, "T284.4 ValueLeft monotone non-increasing in [0, 1]", "");
        }

        private static void DemandTable(Func<bool, string, string, bool> check)
        {
            // a 4-ticket price (400 at 100): steep in the winter
            (double s, double want)[] rows = { (1.0, 1.0), (0.8, 0.7), (0.5, 0.25), (0.25, 0.0), (0.0, 0.0) };
            foreach (var r in rows)
            {
                double d = SkiPassPlanRules.Demand(400, 100, r.s);
                check(Math.Abs(d - r.want) < 1e-12, "T284.5 Demand(400, 100, " + S(r.s) + ")", "got " + S(d) + ", want " + S(r.want));
            }
            check(SkiPassPlanRules.Demand(400, 100, double.NaN) == 0.0 && SkiPassPlanRules.Demand(400, 0, 0.5) == 0.0 && SkiPassPlanRules.Demand(0, 100, 0.5) == 0.0,
                  "T284.5 Demand NaN / tickets off / no price = 0", "");
            check(SkiPassPlanRules.Demand(2000, 1, 1e-12) == 0.0 && SkiPassPlanRules.Demand(int.MaxValue, 200, 1e-300) == 0.0, "T284.5 Demand no overflow as s goes to 0", "");
            bool mono = true;
            for (int p = 20; p <= 2000; p += 20)
            {
                double prev = -1.0;
                for (int k = 0; k <= 100; k++)
                {
                    double d = SkiPassPlanRules.Demand(p, 100, k / 100.0);
                    mono &= d >= prev - 1e-15 && d >= 0.0 && d <= 1.0;
                    prev = d;
                }
            }
            check(mono, "T284.5 Demand non-decreasing in value left, in [0, 1]", "");
        }

        private static void Resolution(Func<bool, string, string, bool> check)
        {
            const int season = 2027;
            Plan own = new Plan(300, 20, 0x7F, 1 << 3);
            // no component == the Options default
            var r0 = SkiPassPlanRules.Resolve(false, 0, 0, default, SkiPassPlanRules.NoLock, default, season, 120, 400);
            check(r0.Ticket == 120 && r0.Plan.SameAs(SkiPassPlanRules.DefaultPlan(400)) && r0.OnDefault == 1 && r0.Locked == 0 && r0.Next.SameAs(r0.Plan),
                  "T284.6 Resolve: no component = the Options ticket and default plan", "");
            // flags 0, no lock, junk own fields == no component (critic C#2: never read HasComponent as "edited")
            var r1 = SkiPassPlanRules.Resolve(true, 0, 999, own, SkiPassPlanRules.NoLock, own, season, 120, 400);
            check(r1.Ticket == r0.Ticket && r1.Plan.SameAs(r0.Plan) && r1.OnDefault == 1 && r1.Locked == 0 && r1.OwnTicket == 0 && r1.OwnPlan == 0,
                  "T284.6 Resolve: a component with flags 0 behaves as no component (Options ticket, not m_TicketPrice)", "");
            bool same = true;
            for (int k = 0; k < 12 * 8; k++)
            {
                double pos = k / 8.0;
                same &= SkiPassPlanRules.SalePrice(r1.Plan, r1.Ticket, pos) == SkiPassPlanRules.SalePrice(r0.Plan, r0.Ticket, pos) &&
                        SkiPassPlanRules.LockDue(r1, pos, true) == SkiPassPlanRules.LockDue(r0, pos, true);
            }
            check(same, "T284.6 Resolve: flags 0 == no component at every season position", "");
            // own ticket only: the plan keeps following the default
            var r2 = SkiPassPlanRules.Resolve(true, SkiPassPlanRules.FlagOwnTicket, 155, own, SkiPassPlanRules.NoLock, default, season, 120, 400);
            check(r2.Ticket == 155 && r2.OnDefault == 1 && r2.Plan.SameAs(r0.Plan), "T284.6 Resolve: own ticket only", "");
            // own plan only: the Options ticket
            var r3 = SkiPassPlanRules.Resolve(true, SkiPassPlanRules.FlagOwnPlan, 155, own, SkiPassPlanRules.NoLock, default, season, 120, 400);
            check(r3.Ticket == 120 && r3.OnDefault == 0 && r3.Plan.SameAs(SkiPassPlanRules.Sanitize(own)), "T284.6 Resolve: own plan only", "");
            // locked this season (default copy) + an own plan edited after the sale started: this season keeps the lock, the next gets the edit
            Plan lockedDef = SkiPassPlanRules.DefaultPlan(400);
            byte fl = SkiPassPlanRules.FlagOwnPlan | SkiPassPlanRules.FlagLockedDefault;
            var r4 = SkiPassPlanRules.Resolve(true, fl, 0, own, season, lockedDef, season, 120, 200);
            check(r4.Locked == 1 && r4.OnDefault == 1 && r4.Plan.SameAs(lockedDef) && r4.Next.SameAs(SkiPassPlanRules.Sanitize(own)),
                  "T284.6 Resolve: an edit after the sale started applies from the next season (the lock stands, pool flag kept)", "");
            check(SkiPassPlanRules.SalePrice(r4.Plan, 120, 1.5) == 400, "T284.6 no cut within a season: the Options default lowered to 200 after the lock still sells at 400", "");
            var r5 = SkiPassPlanRules.Resolve(true, fl, 0, own, season, lockedDef, season + 1, 120, 200);
            check(r5.Locked == 0 && r5.OnDefault == 0 && r5.Plan.SameAs(SkiPassPlanRules.Sanitize(own)), "T284.6 Resolve: the next season gets the own plan", "");
            check(!SkiPassPlanRules.LockDue(r0, 0.5, true) && !SkiPassPlanRules.LockDue(r0, 4.99, true) && SkiPassPlanRules.LockDue(r0, 5.0, true) && SkiPassPlanRules.LockDue(r0, 9.0, true) &&
                  !SkiPassPlanRules.LockDue(r0, 9.0, false) && !SkiPassPlanRules.LockDue(r4, 9.0, true), "T284.6 LockDue: once the last month on sale is over and a price is there, never twice", "");
            // a lock never lowers the season's price below what it would have sold at without the edit
            bool never = true;
            foreach (int early in new[] { 20, 200, 400, 2000 })
            {
                Plan cut = new Plan(early, 0, 0x1E, 0);
                var rl = SkiPassPlanRules.Resolve(true, SkiPassPlanRules.FlagOwnPlan | SkiPassPlanRules.FlagLockedDefault, 0, cut, season, lockedDef, season, 120, 400);
                for (int k = 8; k < 40; k++)
                    never &= SkiPassPlanRules.SalePrice(rl.Plan, 120, k / 8.0) == SkiPassPlanRules.SalePrice(lockedDef, 120, k / 8.0);
            }
            check(never, "T284.6 a locked season sells at the locked plan whatever the next plan says", "");
        }

        private static void Validity(Func<bool, string, string, bool> check)
        {
            check(SkiPassPlanRules.PassValidAt(false, 0, false, false, false, true, 0, 0), "T284.7 a 1.0.3 standing (no area) is good at every area", "");
            check(SkiPassPlanRules.PassValidAt(true, 0, true, false, false, true, 0, 0), "T284.7 an own-plan pass is good at its area", "");
            check(!SkiPassPlanRules.PassValidAt(true, 0, false, false, true, true, 0, 0), "T284.7 an own-plan pass is not good at another area", "");
            check(!SkiPassPlanRules.PassValidAt(true, 0, false, false, false, true, 0, 0), "T284.7 an own-plan pass is not good at another own-plan area", "");
            foreach (byte flags in new byte[] { 0, SkiPassPlanRules.AreaFlagPool, SkiPassPlanRules.PoolFlags(true) })
                check(SkiPassPlanRules.PassValidAt(true, flags, false, true, true, true, 260, 1200) && !SkiPassPlanRules.PassValidAt(true, flags, false, true, false, true, 260, 1200),
                      "R351 a pass of a bulldozed area is good at every default-plan area, whatever it cost", "");
            check(SkiPassPlanRules.PassValidAt(true, SkiPassPlanRules.AreaFlagPool, false, false, true, true, 0, 0), "T284.7 a pool pass is good at another default-plan area", "");
            check(!SkiPassPlanRules.PassValidAt(true, SkiPassPlanRules.AreaFlagPool, true, false, false, true, 0, 0), "T284.7 a pool pass is not good at an own-plan area", "");
            // critic must-fix 1: the area edited after the sale started keeps OnDefault from its lock this season, so the pool pass stays good
            const int season = 2027;
            Plan lockedDef = SkiPassPlanRules.DefaultPlan(400);
            var edited = SkiPassPlanRules.Resolve(true, SkiPassPlanRules.FlagOwnPlan | SkiPassPlanRules.FlagLockedDefault, 0, new Plan(300, 0, 0x1E, 0),
                                                  season, lockedDef, season, 120, 400);
            check(SkiPassPlanRules.PassValidAt(true, SkiPassPlanRules.AreaFlagPool, false, false, edited.OnDefault != 0, true, 0, 0),
                  "T284.7 area edited after the sale started: a pool holder is still good there this season", "");
            var nextSeason = SkiPassPlanRules.Resolve(true, SkiPassPlanRules.FlagOwnPlan | SkiPassPlanRules.FlagLockedDefault, 0, new Plan(300, 0, 0x1E, 0),
                                                      season, lockedDef, season + 1, 120, 400);
            check(!SkiPassPlanRules.PassValidAt(true, SkiPassPlanRules.AreaFlagPool, false, false, nextSeason.OnDefault != 0, true, 0, 0),
                  "T284.7 ... and not next season (the area's own plan then)", "");
        }

        /// <summary>The automatic day ticket: the attraction, at least 100. The attractions 86, 159 and 208 are those of real cities.</summary>
        private static void AutomaticTicket(Func<bool, string, string, bool> check)
        {
            foreach ((int attraction, int want) in new[] { (0, 100), (-5, 100), (40, 100), (86, 100), (104, 100), (105, 105), (159, 155), (208, 205), (300, 300), (9999, 500) })
                check(SkiMoneyRules.AutoTicket(attraction) == want, "R381 the automatic ticket", $"at {attraction}: {SkiMoneyRules.AutoTicket(attraction)}, want {want}");
            string bad = null;
            for (int a = 0; a <= SkiResortScore.MaxAttraction; a++)
            {
                int ticket = SkiMoneyRules.AutoTicket(a);
                double worth = SkiWorthRules.DayWorth(a);
                if (SkiMoneyRules.SnapTicketPrice(ticket) != ticket) bad = a + ": not a slider price";
                if (SkiDayRules.PartyPriceFactor(ticket, 0, worth) < 1.0 - 1e-9) bad = a + ": a tourist group walks away";
                if (SkiDayRules.PriceFactor(ticket, 0, worth) < 0.699) bad = a + ": more than 30 % of the guests stay away without a better lodge";
                if (ticket > SkiWorthRules.BestTicket(0, worth)) bad = a + ": above the ticket that earns the most";
            }
            check(bad == null, "R381 the automatic ticket never costs guests like a mistake", bad ?? "");
            // the area's own ticket stays, without it the automatic one is used, and the pass follows
            check(SkiPassPlanRules.TicketOf(true, SkiPassPlanRules.FlagOwnTicket, 130, SkiMoneyRules.AutoTicket(208)) == 130 &&
                  SkiPassPlanRules.TicketOf(true, SkiPassPlanRules.FlagOwnTicket, 0, SkiMoneyRules.AutoTicket(208)) == 0 &&
                  SkiPassPlanRules.TicketOf(true, 0, 130, SkiMoneyRules.AutoTicket(208)) == 205 && SkiPassPlanRules.TicketOf(false, 0, 0, SkiMoneyRules.AutoTicket(159)) == 155,
                  "R381 an own ticket stays, two areas have two automatic ones", "");
            check(SkiPassPlanRules.DefaultEarly(SkiMoneyRules.PassPriceAuto, SkiMoneyRules.AutoTicket(86)) == 600 &&
                  SkiPassPlanRules.DefaultEarly(SkiMoneyRules.PassPriceAuto, SkiMoneyRules.AutoTicket(159)) == 940 &&
                  SkiPassPlanRules.DefaultEarly(SkiMoneyRules.PassPriceAuto, SkiMoneyRules.AutoTicket(208)) == 1200, "R381 the pass follows the automatic ticket", "");
        }

        /// <summary>The automatic early price: 6 day tickets, at most 1,200. The rooms are those of four real cities.</summary>
        private static void Automatic(Func<bool, string, string, bool> check)
        {
            const int Auto = SkiMoneyRules.PassPriceAuto;
            // the ticket set, the best ticket there, the worth of its season, the room, then the price and the pass limit wanted
            foreach (var c in new[] { ("First Town", 135, 120, 1.0, 82, 720, 61), ("Mt Corwen", 400, 211, 1.0, 634, 1200, 500),
                                      ("Old Tappan", 130, 270, 1.0, 1129, 780, 1129), ("Village Hill", 60, 120, 0.7, 79, 260, 79) })
            {
                (string city, int ticket, int best, double worth, int room, int price, int limit) = c;
                int judged = SkiPassSeasonRules.Ticket(Math.Min(ticket, best), worth);
                int early = SkiPassPlanRules.DefaultEarly(Auto, judged);
                check(early == price, "R351 the automatic price of " + city, $"{early}, want {price}");
                int got = SkiPassRules.PassLimit(room, SkiPassRules.LimitDemand(early, ticket, SkiPassSeasonRules.Ticket(best, worth)));
                check(got == limit, "R351 the pass limit of " + city, $"{got}, want {limit}");
            }
            check(SkiPassPlanRules.DefaultEarly(Auto, 100) == 600 && SkiPassPlanRules.DefaultEarly(Auto, 200) == 1200 && SkiPassPlanRules.DefaultEarly(Auto, int.MaxValue) == 1200 &&
                  SkiPassPlanRules.DefaultEarly(Auto, 1) == 20 && SkiPassPlanRules.DefaultEarly(Auto, 0) == SkiMoneyRules.PassPriceDefault, "R351 the default ticket, the top, the least, no ticket", "");
            check(SkiPassPlanRules.DefaultEarly(1200, 130) == 1200 && SkiPassPlanRules.DefaultEarly(405, 130) == 400, "R351 a price the player set stays as it is", "");
            check(SkiMoneyRules.ClampPassSetting(0) == Auto && SkiMoneyRules.ClampPassSetting(-5) == Auto && SkiMoneyRules.ClampPassSetting(5) == 20 && SkiMoneyRules.ClampPassSetting(1200) == 1200,
                  "R351 the Options value: 0 = automatic, else a price", "");
            // no price is fixed before the area has a score, something built and a ticket; a price of the player's own always is
            check(!SkiPassPlanRules.Settled(true, false, 90, 100) && !SkiPassPlanRules.Settled(true, true, 0, 100) && !SkiPassPlanRules.Settled(true, true, 90, 0) &&
                  SkiPassPlanRules.Settled(true, true, 90, 100) && SkiPassPlanRules.Settled(false, false, 0, 0),
                  "R351 what an automatic price waits for", "");
            // an untouched 400 in the middle of its sale: this season keeps it, the next one is automatic. An own plan stays
            const int season = 2027;
            Plan old = SkiPassPlanRules.DefaultPlan(400), own = new Plan(300, 0, 0x1E, 0);
            int now = SkiPassPlanRules.DefaultEarly(Auto, 120);
            var mid = SkiPassPlanRules.Resolve(true, SkiPassPlanRules.FlagLockedDefault, 0, default, season, old, season, 135, now);
            check(mid.Plan.SameAs(old) && mid.OnDefault == 1 && mid.Next.Early == 720 && SkiPassPlanRules.SalePrice(mid.Plan, 135, 3.5) == 460, "R351 an untouched 400 on sale keeps its price and its rise", "");
            // no calendar lock in the sale months, whoever set the price
            var open = SkiPassPlanRules.Resolve(false, 0, 0, default, SkiPassPlanRules.NoLock, default, season, 135, now);
            var ownPrice = SkiPassPlanRules.Resolve(true, SkiPassPlanRules.FlagOwnPlan, 0, own, SkiPassPlanRules.NoLock, default, season, 135, now);
            check(SkiPassPlanRules.Automatic(open, Auto) && !SkiPassPlanRules.Automatic(open, 400) && !SkiPassPlanRules.Automatic(ownPrice, Auto) &&
                  !SkiPassPlanRules.LockDue(open, 3.0, true) && !SkiPassPlanRules.LockDue(ownPrice, 3.0, true) && SkiPassPlanRules.LockDue(ownPrice, 5.0, true) && !SkiPassPlanRules.LockDue(mid, 9.0, true),
                  "R351 what the calendar locks", "");
            // nothing sold yet: 900 corrected to 1,000 is this season's price
            var first = SkiPassPlanRules.Resolve(true, SkiPassPlanRules.FlagOwnPlan, 0, new Plan(900, 0, 0x1E, 0), SkiPassPlanRules.NoLock, default, season, 135, now);
            var second = SkiPassPlanRules.Resolve(true, SkiPassPlanRules.FlagOwnPlan, 0, new Plan(1000, 0, 0x1E, 0), SkiPassPlanRules.NoLock, default, season, 135, now);
            check(!SkiPassPlanRules.LockDue(first, 3.0, true) && second.Plan.Early == 1000 && SkiPassPlanRules.SalePrice(second.Plan, 135, 3.0) == 1000, "R351 a price corrected before the first pass is sold counts this season", "");
            // a large area that sold nothing, or opened in January: it locks in the winter, and a pass of 260 from another hill is no longer good there
            foreach (double pos in new[] { 5.0, 6.5, 11.9 })
            {
                var big = SkiPassPlanRules.Resolve(false, 0, 0, default, SkiPassPlanRules.NoLock, default, season, 400, 1200);
                bool due = SkiPassPlanRules.LockDue(big, pos, SkiPassPlanRules.Settled(SkiPassPlanRules.Automatic(big, Auto), true, 180, big.Ticket));
                var shut = SkiPassPlanRules.Resolve(true, SkiPassPlanRules.FlagLockedDefault, 0, default, season, big.Plan, season, 400, 1200);
                bool Good(in SkiPassPlanRules.Resolved r) => SkiPassPlanRules.PassValidAt(true, SkiPassPlanRules.PoolFlags(true), false, false, r.OnDefault != 0, r.Locked != 0, 260, r.Plan.Early);
                check(due && Good(big) && !Good(shut) && shut.Plan.Early == 1200, "R351 a cheap pass is not good all winter at an area that sold none", S(pos));
            }

            var next = SkiPassPlanRules.Resolve(true, SkiPassPlanRules.FlagLockedDefault, 0, default, season, old, season + 1, 135, now);
            check(next.Locked == 0 && next.Plan.Early == 720 && next.OnDefault == 1, "R351 ... and is automatic at the next sale", "");
            check(SkiPassPlanRules.Resolve(true, SkiPassPlanRules.FlagOwnPlan, 0, own, SkiPassPlanRules.NoLock, default, season, 135, now).Plan.Early == 300, "R351 an area's own price stays", "");
        }

        /// <summary>An area with a rise or months of its own keeps the default early price until the player sets the price. Another area does not notice.</summary>
        private static void OwnRise(Func<bool, string, string, bool> check)
        {
            // the automatic ticket beside a plan that was locked before there was one: it waits for the next season
            const int now = 2027;
            check(SkiPassPlanRules.TicketWaits(true, SkiPassPlanRules.FlagLockedDefault, now, now) && !SkiPassPlanRules.TicketWaits(true, SkiPassPlanRules.FlagLockedDefault, now, now + 1) &&
                  !SkiPassPlanRules.TicketWaits(true, SkiPassPlanRules.FlagLockedDefault | SkiPassPlanRules.FlagLockedTicket, now, now) && !SkiPassPlanRules.TicketWaits(false, 0, now, now) &&
                  !SkiPassPlanRules.TicketWaits(true, 0, SkiPassPlanRules.NoLock, now) && !SkiPassPlanRules.TicketWaits(true, 0, SkiPassPlanRules.NoLock, SkiPassPlanRules.NoLock),
                  "R381 the automatic ticket waits only while a plan of an older build runs", "");
            const byte Own = SkiPassPlanRules.FlagOwnPlan, Follow = SkiPassPlanRules.FlagDefaultEarly, Ticket = SkiPassPlanRules.FlagOwnTicket, LockedDef = SkiPassPlanRules.FlagLockedDefault;
            check(SkiPassPlanRules.EditFlags(0, false) == (Own | Follow) && SkiPassPlanRules.EditFlags(Own | Follow, false) == (Own | Follow) && SkiPassPlanRules.EditFlags(Own | Follow, true) == Own &&
                  SkiPassPlanRules.EditFlags(0, true) == Own && SkiPassPlanRules.EditFlags(Own, false) == Own && SkiPassPlanRules.EditFlags(Ticket | LockedDef, false) == (Ticket | LockedDef | Own | Follow),
                  "R351 only an edit of the price makes the price the area's own", "");
            const int season = 2027;
            SkiPassPlanRules.Resolved At(byte flags, int early, int lockSeason = SkiPassPlanRules.NoLock)
                => SkiPassPlanRules.Resolve(true, flags, 0, new Plan(720, 0, 0x1E, 0), lockSeason, new Plan(720, 0, 0x1E, 0), season, 135, early);
            var a = At(Own | Follow, 720);
            var b = At(Own | Follow, 780);
            check(a.Plan.SameAs(new Plan(720, 0, 0x1E, 0)) && b.Plan.SameAs(new Plan(780, 0, 0x1E, 0)) && b.OwnPlan == 1 && b.OwnEarly == 0 && b.OnDefault == 0, "R351 a rise of its own, the price follows the default one", "");
            var c = At(Own | Follow, 780, season);
            check(c.Plan.Early == 720 && c.Next.Early == 780 && c.Locked == 1, "R351 ... not in a season on sale", "");
            var d = At(Own, 780);
            check(d.Plan.Early == 720 && d.OwnEarly == 1, "R351 a price of its own stays, also one saved before the flag", "");
            var other = SkiPassPlanRules.Resolve(false, 0, 0, default, SkiPassPlanRules.NoLock, default, season, 135, 780);
            check(other.OwnEarly == 0 && other.OnDefault == 1 && other.Plan.SameAs(SkiPassPlanRules.DefaultPlan(780)), "R351 a second area stays on the default plan", "");
        }

        /// <summary>Areas on the default plan with different prices: a pass opens the ones that cost at most a quarter more.</summary>
        private static void PoolPrices(Func<bool, string, string, bool> check)
        {
            byte sold = SkiPassPlanRules.PoolFlags(true);
            const byte Old = SkiPassPlanRules.AreaFlagPool, No = SkiMoneyRules.PassFlagDeclined, Twice = No | SkiMoneyRules.PassFlagAskedTwice;
            bool Good(int price, int early, bool same = false, bool onDefault = true, byte flags = SkiPassPlanRules.AreaFlagPool | SkiPassPlanRules.AreaFlagPriced)
                => SkiPassPlanRules.PassValidAt(true, flags, same, false, onDefault, true, price, early);
            check(sold == 3 && (sold & Old) != 0 && SkiPassPlanRules.PoolFlags(false) == 0, "R351 the flags of a pool pass hold the bit an older version reads", "");
            check(Good(1200, 260) && !Good(260, 1200) && !Good(780, 1200) && Good(720, 740) && Good(740, 720) && Good(400, 500) && !Good(400, 520) && Good(20, 20) && !Good(20, 40) && Good(3000, 3000),
                  "R351 a pass is good where the early price is at most a quarter above its own", "");
            check(Good(260, 1200, same: true) && !Good(1200, 260, onDefault: false) && !Good(260, 260, same: true, onDefault: false), "R351 always at its own area, never at one with its own plan", "");
            check(Good(260, 1200, flags: Old) && Good(0, 3000, flags: Old) && SkiPassPlanRules.PassValidAt(false, 0, false, false, true, true, 260, 1200), "R351 a pass sold before this rule stays good everywhere it was", "");
            check(!Good(1200, 260, flags: 0) && Good(260, 1200, same: true, flags: 0), "R351 a pass for one area only ignores the price", "");
            check(SkiPassPlanRules.PassValidAt(true, sold, false, false, true, false, 260, 1200) && !SkiPassPlanRules.PassValidAt(true, sold, false, false, false, false, 1200, 260),
                  "R351 an area whose price can still move takes every pool pass", "");
            // a no: asked once more where the pass would not have been good, or costs less
            bool Again(int offered, int early, bool same, byte flags = No, byte pool = SkiPassPlanRules.AreaFlagPool | SkiPassPlanRules.AreaFlagPriced)
                => SkiPassPlanRules.AsksOnceMore(SkiMoneyRules.PassStandingOf(true, 2030, flags, 2030), flags, Good(offered, early, same, true, pool),
                                                 SkiPassPlanRules.CheaperHere(pool, same, offered, early));
            check(Again(260, 1200, false) && Again(1200, 260, false), "R351 two prices are two passes: a no at one is asked once more at the other", "");
            check(!Again(400, 400, false) && !Again(720, 740, false) && !Again(740, 720, false) && !Again(500, 400, false) && Again(520, 400, false), "R351 about the same price is the same pass: one answer", "");
            check(!Again(460, 400, true) && !Again(400, 460, true), "R351 one area never asks again", "");
            check(!Again(1200, 260, false, Twice) && !Again(260, 1200, false, Twice), "R351 no third question", "");
            check(!Again(0, 1200, false, No, Old) && !Again(1200, 260, false, 0), "R351 not after a no from before the rule, and not a holder", "");
            check(!SkiPassPlanRules.CheaperHere(sold, false, 1200, 0), "R351 no sale here now: nothing costs less", "");
        }
    }
}
