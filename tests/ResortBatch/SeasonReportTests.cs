// The season report's pure rules (SeasonReportRules).
//   SR-1  The season of a month, the last season that is over, the one the hub shows.
//   SR-2  End earlier and open later: the loss over a closed month's cost, less the pass income, only with lift hours, open trails and a
//         closed month after the season. SR-3 a lift: no rider, no open trail, paid in full, and guns would help. SR-4 the depot without a line.
//   SR-5  The order, the smallest worth and the limit of three. SR-6 what the page says after First Town's third winter. SR-7 SkiPassSeasonRules.Kept. SR-8 no power.

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;

namespace ResortBatch
{
    public static class SeasonReportTests
    {
        private const int First = 7, Open = 10, Close = 4;   // the season starts in July; November to May
        private const double MonthFrames = 262144.0;
        private static readonly int Key0 = SeasonReportRules.FirstKey(2028, First);   // July 2028
        private static Func<bool, string, string, bool> Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            Check = check;
            Seasons();
            Dates();
            Lifts();
            NoPower();
            Depots();
            Order();
            FirstTown();
            Kept();
        }

        /// <summary>July to June: closed months cost 8,500, open ones 34,600; guests and income from December to March.</summary>
        private static List<SeasonMoneyMonth> Year()
        {
            var y = new List<SeasonMoneyMonth>();
            for (int i = 0; i < 12; i++)
            {
                bool dates = i >= 4 && i <= 10, busy = i >= 5 && i <= 8;
                y.Add(new SeasonMoneyMonth { Key = Key0 + i, Known = true, Guests = busy ? 900 : 0, Income = busy ? 60000 : 0, Costs = dates ? 34600 : 8500 });
            }
            return y;
        }

        /// <summary>Its watched hours: open trails in every month of the dates, riders from December to March.</summary>
        private static List<SkiSeasonMonthRow> Hours()
        {
            var h = new List<SkiSeasonMonthRow>();
            for (int i = 4; i <= 10; i++) h.Add(Row(i, rides: i >= 5 && i <= 8 ? 2000 : 0));
            return h;
        }

        private static readonly Func<int, int, double> NoPasses = (open, close) => double.NaN;

        private static List<SeasonFinding> Of(List<SeasonMoneyMonth> months, List<SkiSeasonMonthRow> area = null, bool depot = false, List<SeasonLift> lifts = null,
            int open = Open, int close = Close, bool count = true, Func<int, int, double> kept = null)
        {
            var f = new List<SeasonFinding>();
            var d = new SeasonDates { Season = 2028, FirstMonth = First, OpenMonth = open, CloseMonth = close, Count = count };
            SeasonReportRules.Findings(d, months, area ?? Hours(), depot, lifts ?? new List<SeasonLift>(), MonthFrames, kept ?? NoPasses, f);
            return f;
        }

        private static bool Has(List<SeasonFinding> f, SeasonFindingKind kind) => f.Exists(x => x.Kind == kind);

        private static void Seasons()
        {
            Check(Key0 == 2028 * 12 + 6 && SeasonReportRules.SeasonOfKey(Key0, First) == 2028 && SeasonReportRules.SeasonOfKey(Key0 - 1, First) == 2027 &&
                  SeasonReportRules.SeasonOfKey(Key0 + 11, First) == 2028, "SR-1", "a season is not its twelve months from July");
            Check(SeasonReportRules.LastOver(Key0 + 10, First, Open, Close) == 2027 && SeasonReportRules.LastOver(Key0 + 11, First, Open, Close) == 2028 &&
                  SeasonReportRules.LastOver(Key0 + 12, First, Open, Close) == 2028, "SR-1", "a season is not over from the month after its last");
            Check(SeasonReportRules.LastOver(Key0 + 11, First, 5, 4) == 2027 && SeasonReportRules.LastOver(Key0 + 3, First, -1, -1) == 2027, "SR-1", "a season of all year is over before its twelve months are");
            int Shown(int place, int stored = 0) => SeasonReportRules.Shown(Key0 + place, First, Open, Close, stored);
            Check(Shown(3) == 2027 && Shown(4) == 2028 && Shown(10) == 2028 && Shown(11) == 2028 && Shown(12) == 2028 && Shown(15) == 2028 && Shown(16) == 2029, "SR-1",
                  "the hub shows the last season until the next one opens");
            Check(Shown(3, Key0) == 2028, "SR-1", "a last season without a month on record is shown");
            int Card(int place, int open, int close) => SeasonReportRules.CardSeason(Key0 + place, First, open, close);
            Check(Card(3, Open, Close) == 2027 && Card(4, Open, Close) == -1 && Card(10, Open, Close) == -1 && Card(11, Open, Close) == 2028 && Card(15, Open, Close) == 2028 && Card(16, Open, Close) == -1, "SR-1",
                  "the card waits from the end of the dates to the next opening, and not after it");
            Check(Card(0, -1, -1) == 2027 && Card(1, -1, -1) == 2027 && Card(2, -1, -1) == -1 && Card(11, -1, -1) == -1 && Card(12, -1, -1) == 2028 && Card(0, 5, 4) == 2027 && Card(2, 5, 4) == -1, "SR-1",
                  "open all year or over the turn: the first two months after it");
            Check(!SeasonReportRules.DatesInside(5, 4, First) && !SeasonReportRules.DatesInside(4, 8, First) && SeasonReportRules.DatesInside(Open, Close, First) &&
                  SeasonReportRules.DatesInside(0, 0, First), "SR-1", "DatesInside");
        }

        private static void Dates()
        {
            List<SeasonFinding> f = Of(Year());
            Check(f.Count == 2 && f[0].Kind == SeasonFindingKind.EndEarlier && f[0].Month == 2 && f[0].MonthMask == ((1 << 3) | (1 << 4)) && f[0].Guests == 0 && f[0].Cost == 69200 &&
                  f[0].Worth == 2 * (34600 - 8500), "SR-2", "April and May without a guest: end the season in March, 52,200");
            Check(f.Count == 2 && f[1].Kind == SeasonFindingKind.OpenLater && f[1].Month == 11 && f[1].MonthMask == 1 << 10 && f[1].Worth == 26100, "SR-2", "November without a guest: open in December");
            Check(Of(Year(), count: false).Count == 0, "SR-2", "dates that open and close nothing get a finding");

            List<SeasonMoneyMonth> y = Year();
            y[10] = With(y[10], known: false);
            Check(Of(y).Count == 0, "SR-2", "a month that is not known gives a finding about the dates");
            y = Year();
            y[1] = With(y[1], known: false);
            Check(Of(y).Count == 0, "SR-2", "a season that is not whole on record gives a finding: its pass income is not known");
            y = Year();
            y.RemoveAt(11);
            Check(Of(y).Count == 0, "SR-2", "the closed months before the season are the ones to compare with");
            y = Year();
            y[11] = With(y[11], costs: 30000);
            f = Of(y);
            Check(f.Count == 1 && f[0].Worth == 9200, "SR-2", "the resort grew: a closed month costs 30,000 now, so April and May cost 9,200 more than closed ones");
            y = Year();
            for (int i = 5; i < 9; i++) y[i] = new SeasonMoneyMonth { Key = y[i].Key, Known = true, Costs = 34600 };
            Check(Of(y).Count == 0, "SR-2", "a season without a guest gives a finding about its dates");
            y = Year();
            y[9] = new SeasonMoneyMonth { Key = y[9].Key, Known = true, Guests = 40, Income = 2600, Costs = 34600 };
            f = Of(y);
            Check(f[0].Kind == SeasonFindingKind.EndEarlier && f[0].Month == 2 && f[0].Guests == 40 && f[0].Worth == 52200 - 2600, "SR-2", "a few guests in April do not pay for it: the worth is less by what they paid");
            y[9] = new SeasonMoneyMonth { Key = y[9].Key, Known = true, Guests = 500, Income = 30000, Costs = 34600 };
            f = Of(y);
            Check(f.Exists(x => x.Kind == SeasonFindingKind.EndEarlier && x.Month == 3 && x.Worth == 26100), "SR-2", "an April that pays for itself stays");
            Check(Of(Year(), open: 5, close: 4).Count == 0, "SR-2", "a season of all year gives a finding about its dates");

            // the lift hours: no row, no open trail, a storm, lifts that stood
            List<SkiSeasonMonthRow> h = Hours();
            h.RemoveAll(r => r.Key == Key0 + 4 || r.Key == Key0 + 10);
            Check(Of(Year(), h).Count == 0, "SR-2", "a month without watched hours gives a finding");
            foreach (SkiSeasonMonthRow poor in new[] { Row(4, snow: 45000), Row(4, storm: 45000), Row(4, off: 45000), Row(4, snow: 20000, storm: 15000, off: 10000) })
            {
                h = Hours();
                h[0] = poor;
                Check(!Has(Of(Year(), h), SeasonFindingKind.OpenLater), "SR-2", "late snow, storms or lifts that stood for half of November ask for a later opening");
            }
            // "Lifts open" leaves out what the player closed: half of the lifts, all of them, none; the findings read the whole month
            SkiSeasonMonthRow half = Row(4, storm: 9000, off: 54000), all = Row(4, off: 90000), none = Row(4, off: 9000);
            half.Closed = 45000;
            all.Closed = 90000;
            SkiSeasonMonthRow s = SeasonReportRules.InService(half);
            Check(s.Day == 45000 && s.Storm == 9000 && s.Off == 9000 && s.Closed == 0 && s.Key == half.Key, "SR-2", "a lift the player closed still counts against the lifts open");
            s = SeasonReportRules.InService(all);
            Check(s.Day == 0 && s.Off == 0 && SeasonReportRules.InService(none).Equals(none), "SR-2", "hours with every lift closed by the player count, or a month without a closed lift changed");
            // hours without an open trail: the lifts the player left open waited for snow, and the closed ones stay his choice
            var month = new SkiSeasonMonthRow { Key = Key0 + 4 };
            for (int pass = 0; pass < 100; pass++)
            {
                SkiSeasonMonthRow p = SeasonReportRules.AreaHours(1000, noTrail: pass >= 80, lifts: 4, storm: 0, off: 3, closed: 3);
                month.Day += p.Day;
                month.Snow += p.Snow;
                month.Off += p.Off;
                month.Closed += p.Closed;
            }
            s = SeasonReportRules.InService(month);
            Check(month.Day == 100000 && s.Day == 25000 && s.Snow * 5 == s.Day && s.Off == 0, "SR-2", "3 of 4 lifts closed, a fifth of the hours without a trail: not 80 / 20");
            foreach (bool snowed in new[] { false, true })
                Check(SeasonReportRules.InService(SeasonReportRules.AreaHours(1000, !snowed, 4, 0, 4, 4)).Day == 0, "SR-2", "every lift closed by the player leaves hours to show");
            s = SeasonReportRules.AreaHours(1000, true, 4, 0, 1, 0);
            Check(s.Snow == 1000 && s.Off == 0 && s.Closed == 0 && SeasonReportRules.AreaHours(1000, true, 0, 0, 0, 0).Snow == 1000 &&
                  SeasonReportRules.AreaHours(1000, false, 0, 0, 0, 0).Off == 1000, "SR-2", "hours without a trail or without a lift changed for a player who closed nothing");
            h = Hours();
            h[0] = half;
            Check(!Has(Of(Year(), h), SeasonFindingKind.OpenLater), "SR-2", "a November in which the player closed half of the lifts asks for a later opening");
            h = Hours();
            h[0] = Row(4, snow: 44000);
            Check(Has(Of(Year(), h), SeasonFindingKind.OpenLater), "SR-2", "trails open for more than half of November, and nobody came");

            // the last season by today's dates: a month it did not have open is not one of its months
            h = Hours();
            h.RemoveAll(r => r.Key == Key0 + 4);
            Check(!Has(Of(Year(), h), SeasonFindingKind.OpenLater), "SR-2", "the player opens a month earlier since: the last season had no such month");
            y = Year();
            f = Of(y, close: 2);
            Check(!Has(f, SeasonFindingKind.EndEarlier), "SR-2", "months the player has closed since are named again");
            Check(Has(f, SeasonFindingKind.OpenLater) && f[0].Worth == 26100, "SR-2", "April and May ran: they are no closed months, June is");

            // season passes: 100,000 sold in summer
            y = Year();
            y[2] = With(y[2], passes: 60000);
            y[4] = With(y[4], passes: 40000);
            Check(Of(y).Count == 0, "SR-2", "a finding while the pass income of other dates is not known");
            double Kept(int open, int close) => 1.0 - 0.1 * (SeasonReportRules.PlaceOf(open, First) - 4) - 0.1 * (10 - SeasonReportRules.PlaceOf(close, First));
            f = Of(y, kept: Kept);
            Check(f.Count == 2 && f[0].Month == 2 && f[0].Worth == 52200 - 20000 && f[1].Worth == 26100 - 10000, "SR-2", "a pass for fewer months sells for less: that income is not taken off");
            f = Of(y, kept: (open, close) => close == 3 ? 0.99 : close == 2 ? 0.6 : 0.5);
            Check(f.Count == 1 && f[0].Month == 3 && f[0].MonthMask == 1 << 4 && f[0].Worth == 25100, "SR-2", "of the new dates the one that saves most counts");
            Check(Of(y, kept: (open, close) => 0.4).Count == 0, "SR-2", "months that cost less than the passes they sell are named");
            h = Hours();
            h[5] = Row(9, rides: 53);
            Check(Of(Year(), h).Exists(x => x.Kind == SeasonFindingKind.EndEarlier && x.Month == 3 && x.Worth == 26100), "SR-2", "a month without a guest in which pass holders rode counts as empty");

            // the snow guns run in the month before the opening
            y = Year();
            y[4] = With(y[4], trails: 7000);
            f = Of(y);
            Check(f[1].Kind == SeasonFindingKind.OpenLater && f[1].Worth == 26100 - 7000, "SR-2", "the snow guns of the month before the new opening are saved");
            y[3] = With(y[3], costs: 20500);
            f = Of(y);
            Check(f[1].Kind == SeasonFindingKind.OpenLater && f[1].Worth == 26100 - 12000, "SR-2", "that month costs less than the one before today's opening");
        }

        private static SeasonMoneyMonth With(SeasonMoneyMonth m, bool? known = null, long? costs = null, long passes = 0, long trails = 0) => new SeasonMoneyMonth
        {
            Key = m.Key, Known = known ?? m.Known, Guests = m.Guests, Income = m.Income, PassIncome = passes, Costs = costs ?? m.Costs, Trails = trails,
        };

        private static SeasonLift LiftOf(int id, bool guns, params SkiSeasonMonthRow[] months)
        {
            var l = new SeasonLift { Id = id, FullPerMonth = 9000f, GunsHelp = guns };
            l.Months.AddRange(months);
            return l;
        }

        private static SkiSeasonMonthRow Row(int place, int day = 90000, int snow = 0, int storm = 0, int off = 0, int full = (int)MonthFrames, int rides = 0, int depot = 0, int cents = 0) =>
            new SkiSeasonMonthRow { Key = Key0 + place, Day = day, Snow = snow, Storm = storm, Off = off, Full = full, Rides = rides, Depot = depot, DepotCents = cents };

        private static List<SeasonFinding> LiftFindings(params SeasonLift[] lifts)
        {
            List<SeasonFinding> f = Of(Year(), lifts: new List<SeasonLift>(lifts));
            f.RemoveAll(x => x.Kind != SeasonFindingKind.LiftNoTrail);
            return f;
        }

        private static void Lifts()
        {
            List<SeasonFinding> f = LiftFindings(LiftOf(3, true, Row(7, rides: 800), Row(8, snow: 90000)));
            Check(f.Count == 1 && f[0].Lift == 3 && f[0].MonthMask == 1 << 2 && f[0].Cost == 9000, "SR-3", "a lift without an open trail all March");
            Check(f.Count == 1 && f[0].Worth == 0, "SR-3", "snow guns cost money: the lift's price reads as a saving");
            Check(LiftFindings(LiftOf(0, false, Row(8, snow: 90000))).Count == 0, "SR-3", "all its trails have guns");
            Check(LiftFindings(LiftOf(0, true, Row(8, snow: 90000, rides: 1))).Count == 0, "SR-3", "somebody rode it");
            Check(LiftFindings(LiftOf(0, true, Row(8, snow: 85000))).Count == 0, "SR-3", "a trail of it was open for a while");
            Check(LiftFindings(LiftOf(0, true, Row(8, snow: 90000, off: 40000))).Count == 0, "SR-3", "the player closed it, or it had no power");
            Check(LiftFindings(LiftOf(0, true, Row(8, snow: 90000, full: 1000))).Count == 0, "SR-3", "it was not paid in full");
            Check(LiftFindings(LiftOf(0, true, Row(-3, snow: 90000), Row(12, snow: 90000))).Count == 0, "SR-3", "months of other seasons count");
        }

        /// <summary>SR-8: the lifts that had no power, by name. The hours in which the player had closed the lift are his choice.</summary>
        private static void NoPower()
        {
            SkiSeasonMonthRow Dark(int place, int off, int closed = 0, int day = 90000)
            {
                SkiSeasonMonthRow m = Row(place, day: day, off: off);
                m.Closed = closed;
                return m;
            }
            List<SeasonFinding> Of(params SeasonLift[] lifts)
            {
                var into = new List<SeasonFinding> { new SeasonFinding { Lift = 99 } };
                SeasonReportRules.NoPower(2028, First, new List<SeasonLift>(lifts), into);
                return into;
            }
            List<SeasonFinding> f = Of(LiftOf(2, true, Dark(4, 44999), Dark(5, 90000), Dark(6, 45000), Dark(12, 90000), Dark(-1, 90000)));
            Check(f.Count == 1 && f[0].Kind == SeasonFindingKind.LiftNoPower && f[0].Lift == 2 && f[0].MonthMask == ((1 << 11) | 1) && f[0].Cost == 0 && f[0].Worth == 0 && f[0].Month == -1,
                  "SR-8", "a lift without power in December and in half of January is not named with its two months");
            Check(Of(LiftOf(0, true, Dark(5, 90000, closed: 90000), Dark(6, 90000, closed: 50000), Dark(7, 0, day: 0))).Count == 0, "SR-8", "a lift the player closed, or a month without lift hours, reads as no power");
            f = Of(LiftOf(0, true, Dark(5, 50000)), LiftOf(1, true, Dark(5, 90000), Dark(6, 90000)), LiftOf(2, true, Dark(5, 60000)), LiftOf(3, true, Dark(5, 50000)));
            Check(f.Count == 3 && f[0].Lift == 1 && f[1].Lift == 2 && f[2].Lift == 0, "SR-8", "the longest first, at most three");
        }

        /// <summary>A year with a depot and no line: 4,000 a month.</summary>
        private static List<SkiSeasonMonthRow> IdleDepot()
        {
            var rows = new List<SkiSeasonMonthRow>();
            for (int i = 0; i < 12; i++) rows.Add(Row(i, day: 0, depot: (int)MonthFrames, cents: 400000));
            return rows;
        }

        private static void Depots()
        {
            List<SeasonFinding> f = Of(Year(), IdleDepot(), true);
            Check(f.Count == 1 && f[0].Kind == SeasonFindingKind.DepotNoLine && f[0].Cost == 48000 && f[0].Worth == 0 && f[0].MonthMask == 0xFFF, "SR-4", "a depot without a line for a year costs 48,000, no saving");
            Check(Of(Year(), IdleDepot()).Count == 0, "SR-4", "a line serves a lodge now");
            var rows = new List<SkiSeasonMonthRow> { Row(5, depot: 60000, cents: 100000) };
            Check(!Has(Of(Year(), rows, true), SeasonFindingKind.DepotNoLine), "SR-4", "a week without a line counts");
            rows = IdleDepot();
            for (int i = 6; i < 12; i++) rows[i] = Row(i, day: 0, depot: (int)MonthFrames, cents: 800000);
            f = Of(Year(), rows, true);
            Check(f.Count == 1 && f[0].Cost == 72000, "SR-4", "a second depot from January on: not the cost of that time");
        }

        private static void Order()
        {
            var lifts = new List<SeasonLift> { LiftOf(0, true, Row(8, snow: 90000)), LiftOf(1, true, Row(7, snow: 90000), Row(8, snow: 90000)) };
            List<SkiSeasonMonthRow> rows = IdleDepot();
            foreach (SkiSeasonMonthRow r in Hours()) rows[r.Key - Key0] = Row(r.Key - Key0, rides: r.Rides, depot: (int)MonthFrames, cents: 400000);
            List<SeasonFinding> f = Of(Year(), rows, true, lifts);
            Check(f.Count == SeasonReportRules.MaxFindings && f[0].Worth == 52200 && f[1].Worth == 26100 && f[2].Kind == SeasonFindingKind.DepotNoLine, "SR-5",
                  "savings first, the largest first, then the largest cost");
            f = Of(Year(), IdleDepot(), true, lifts);
            Check(f.Count == 3 && f[1].Lift == 1 && f[2].Lift == 0, "SR-5", "the dearer lift first");
            List<SeasonMoneyMonth> rich = Year();
            rich[6] = new SeasonMoneyMonth { Key = rich[6].Key, Known = true, Guests = 9000, Income = 9000000, Costs = 4000000 };
            Check(Of(rich).Count == 0, "SR-5", "a finding below a fiftieth of the season's costs is named");
            Check(Of(new List<SeasonMoneyMonth>(), rows, true, lifts).Count == 0, "SR-5", "a season without a month on record gives findings");
        }

        /// <summary>First Town, its third winter: measured from August to March, April to June as the resort's year is estimated (34,600 for a
        /// season month without a guest, 8,500 for a closed one). No snow in November and December. In March the top trails of lift 2 had melted.</summary>
        private static List<SeasonMoneyMonth> Town()
        {
            var y = new List<SeasonMoneyMonth>();
            void Add(int guests, long income, long passes, long costs) =>
                y.Add(new SeasonMoneyMonth { Key = Key0 + y.Count, Known = true, Guests = guests, Income = income, PassIncome = passes, Costs = costs });
            Add(0, 0, 0, 8500);
            Add(0, 0, 174140, 8500);
            Add(0, 0, 0, 8500);
            Add(0, 0, 0, 8500);
            Add(0, 0, 0, 16999);
            Add(0, 0, 0, 13131);
            Add(121, 27805, 405, 46954);
            Add(218, 55317, 1755, 47963);
            Add(105, 26138, 675, 47883);
            Add(0, 0, 0, 34600);
            Add(0, 0, 0, 34600);
            Add(0, 0, 0, 8500);
            return y;
        }

        /// <summary>The snow months of a season there: a quarter for each warm one of the map's dates, half of March.</summary>
        private static double TownPasses(int open, int close)
        {
            double sum = 0.0;
            for (int p = SeasonReportRules.PlaceOf(open, First); p <= SeasonReportRules.PlaceOf(close, First); p++)
                sum += p == 6 || p == 7 ? 1.0 : p == 8 ? 0.5 : 0.25;
            return sum / 3.5;
        }

        private static void FirstTown()
        {
            var lift2 = new SeasonLift { Id = 1, FullPerMonth = 3051f, GunsHelp = true };
            lift2.Months.AddRange(new[] { Row(6, rides: 44), Row(7, rides: 75), Row(8, snow: 90000) });
            var lifts = new List<SeasonLift> { lift2 };
            var melted = new List<SkiSeasonMonthRow> { Row(4, snow: 90000), Row(5, snow: 90000), Row(6, rides: 300), Row(7, rides: 500), Row(8, rides: 250), Row(9, snow: 90000), Row(10, snow: 90000) };
            List<SeasonFinding> f = Of(Town(), melted, lifts: lifts, kept: TownPasses);
            Check(f.Count == 1 && f[0].Kind == SeasonFindingKind.LiftNoTrail && f[0].Lift == 1 && f[0].MonthMask == 1 << 2 && f[0].Cost == 3051 && f[0].Worth == 0, "SR-6",
                  "the trails melted in April: only lift 2 without an open trail in March is named");

            // the guns' snow held in April and May, and nobody came
            var held = new List<SkiSeasonMonthRow>(melted) { [5] = Row(9), [6] = Row(10) };
            f = Of(Town(), held, lifts: lifts, kept: TownPasses);
            Check(f.Count == 2 && f[0].Kind == SeasonFindingKind.EndEarlier && f[0].Month == 2 && f[0].MonthMask == ((1 << 3) | (1 << 4)) && f[0].Worth == 52200 - 25282, "SR-6",
                  "end in March saves 26,918, not 52,200: the passes sell for 25,282 less. March with its guests stays");
            Check(!Has(f, SeasonFindingKind.OpenLater), "SR-6", "no snow in November and December asks for a later opening");
            held[5] = Row(9, rides: 53);
            held[6] = Row(10, rides: 20);
            Check(!Has(Of(Town(), held, lifts: lifts, kept: TownPasses), SeasonFindingKind.EndEarlier), "SR-6", "pass holders skied in April and May: the months are not empty");
            List<SeasonMoneyMonth> may = Town();
            may.RemoveAt(11);
            held[5] = Row(9);
            held[6] = Row(10);
            Check(!Has(Of(may, held, lifts: lifts, kept: TownPasses), SeasonFindingKind.EndEarlier), "SR-6", "June still runs: no closed month to compare with yet");
        }

        private static void Kept()
        {
            Check(SkiPassSeasonRules.Kept(true, 720, 90, 1.0, 0.75) == 0.75 && SkiPassSeasonRules.Kept(true, 720, 90, 1.0, 1.2) == 1.0, "SR-7", "an automatic price does not follow the worth");
            Check(Math.Abs(SkiPassSeasonRules.Kept(false, 800, 100, 1.0, 0.8) - 0.5) < 1e-9, "SR-7", "a price of 8 tickets the player set: 10 tickets then, half of the buyers");
            Check(SkiPassSeasonRules.Kept(false, 200, 100, 1.0, 0.8) == 1.0, "SR-7", "a price below the full demand loses buyers");
            Check(double.IsNaN(SkiPassSeasonRules.Kept(true, 720, 90, 1.0, double.NaN)) && double.IsNaN(SkiPassSeasonRules.Kept(false, 2000, 100, 1.0, 0.8)), "SR-7", "not known, and no buyer to begin with");
        }
    }
}
