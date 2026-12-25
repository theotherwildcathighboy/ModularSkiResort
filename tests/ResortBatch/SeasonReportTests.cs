// The season report's pure rules (SeasonReportRules).
//   SR-1  The season of a month, the last season that is over, the one the hub shows.
//   SR-2  End earlier and open later: the loss over a closed month's cost; the run stops at an unknown month and leaves the months with guests.
//   SR-3  A lift: no rider, no open trail in nine tenths of the lift hours, paid in full, and guns would help.
//   SR-4  The depot without a line. SR-5 the order, the smallest worth and the limit of three.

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
            Depots();
            Order();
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

        private static List<SeasonFinding> Of(List<SeasonMoneyMonth> months, List<SkiSeasonMonthRow> area = null, float depot = 0f, List<SeasonLift> lifts = null, int open = Open, int close = Close)
        {
            var f = new List<SeasonFinding>();
            SeasonReportRules.Findings(2028, First, open, close, months, area ?? new List<SkiSeasonMonthRow>(), depot, lifts ?? new List<SeasonLift>(), MonthFrames, f);
            return f;
        }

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
            Check(!SeasonReportRules.DatesInside(5, 4, First) && !SeasonReportRules.DatesInside(4, 8, First) && SeasonReportRules.DatesInside(Open, Close, First) &&
                  SeasonReportRules.DatesInside(0, 0, First), "SR-1", "DatesInside");
        }

        private static void Dates()
        {
            List<SeasonFinding> f = Of(Year());
            Check(f.Count == 2 && f[0].Kind == SeasonFindingKind.EndEarlier && f[0].Month == 2 && f[0].MonthMask == ((1 << 3) | (1 << 4)) && f[0].Guests == 0 && f[0].Cost == 69200 &&
                  f[0].Worth == 2 * (34600 - 8500), "SR-2", "April and May without a guest: end the season in March, 52,200");
            Check(f.Count == 2 && f[1].Kind == SeasonFindingKind.OpenLater && f[1].Month == 11 && f[1].MonthMask == 1 << 10 && f[1].Worth == 26100, "SR-2", "November without a guest: open in December");

            List<SeasonMoneyMonth> y = Year();
            y[10] = With(y[10], known: false);
            Check(Of(y).TrueForAll(x => x.Kind != SeasonFindingKind.EndEarlier), "SR-2", "a last month that is not known gives a finding");
            y = Year();
            for (int i = 0; i < 4; i++) y[i] = With(y[i], known: false);
            y.RemoveAt(11);
            Check(Of(y).Count == 0, "SR-2", "a finding without a closed month to compare with");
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
            Check(Of(Year(), close: 2).TrueForAll(x => x.Kind != SeasonFindingKind.EndEarlier), "SR-2", "months the player has closed since are named again");
        }

        private static SeasonMoneyMonth With(SeasonMoneyMonth m, bool known) => new SeasonMoneyMonth { Key = m.Key, Known = known, Guests = m.Guests, Income = m.Income, Costs = m.Costs };

        private static SeasonLift LiftOf(int id, bool guns, params SkiSeasonMonthRow[] months)
        {
            var l = new SeasonLift { Id = id, FullPerMonth = 9000f, GunsHelp = guns };
            l.Months.AddRange(months);
            return l;
        }

        private static SkiSeasonMonthRow Row(int place, int day = 90000, int snow = 0, int full = (int)MonthFrames, int rides = 0, int depot = 0) =>
            new SkiSeasonMonthRow { Key = Key0 + place, Day = day, Snow = snow, Full = full, Rides = rides, Depot = depot };

        private static List<SeasonFinding> LiftFindings(params SeasonLift[] lifts)
        {
            List<SeasonFinding> f = Of(Year(), lifts: new List<SeasonLift>(lifts));
            f.RemoveAll(x => x.Kind != SeasonFindingKind.LiftNoTrail);
            return f;
        }

        private static void Lifts()
        {
            List<SeasonFinding> f = LiftFindings(LiftOf(3, true, Row(7, rides: 800), Row(8, snow: 90000)));
            Check(f.Count == 1 && f[0].Lift == 3 && f[0].MonthMask == 1 << 2 && f[0].Worth == 9000 && f[0].Cost == 9000, "SR-3", "a lift without an open trail all March");
            Check(LiftFindings(LiftOf(0, false, Row(8, snow: 90000))).Count == 0, "SR-3", "all its trails have guns");
            Check(LiftFindings(LiftOf(0, true, Row(8, snow: 90000, rides: 1))).Count == 0, "SR-3", "somebody rode it");
            Check(LiftFindings(LiftOf(0, true, Row(8, snow: 80000))).Count == 0, "SR-3", "its trails were open for a ninth of the hours");
            Check(LiftFindings(LiftOf(0, true, Row(8, snow: 90000, full: 1000))).Count == 0, "SR-3", "it was not paid in full");
            Check(LiftFindings(LiftOf(0, true, Row(-3, snow: 90000), Row(12, snow: 90000))).Count == 0, "SR-3", "months of other seasons count");
        }

        private static void Depots()
        {
            var rows = new List<SkiSeasonMonthRow>();
            for (int i = 0; i < 12; i++) rows.Add(Row(i, depot: (int)MonthFrames));
            List<SeasonFinding> f = Of(Year(), rows, 4000f);
            Check(f.Exists(x => x.Kind == SeasonFindingKind.DepotNoLine && x.Worth == 48000 && x.MonthMask == 0xFFF), "SR-4", "a depot without a line for a year costs 48,000");
            Check(Of(Year(), rows, 0f).TrueForAll(x => x.Kind != SeasonFindingKind.DepotNoLine), "SR-4", "a line serves a lodge now");
            rows.Clear();
            rows.Add(Row(5, depot: 60000));
            Check(Of(Year(), rows, 4000f).TrueForAll(x => x.Kind != SeasonFindingKind.DepotNoLine), "SR-4", "a week without a line counts");
        }

        private static void Order()
        {
            var lifts = new List<SeasonLift> { LiftOf(0, true, Row(8, snow: 90000)), LiftOf(1, true, Row(7, snow: 90000), Row(8, snow: 90000)) };
            var rows = new List<SkiSeasonMonthRow>();
            for (int i = 0; i < 12; i++) rows.Add(Row(i, depot: (int)MonthFrames));
            List<SeasonFinding> f = Of(Year(), rows, 4000f, lifts);
            Check(f.Count == SeasonReportRules.MaxFindings && f[0].Worth == 52200 && f[1].Kind == SeasonFindingKind.DepotNoLine && f[2].Kind == SeasonFindingKind.OpenLater, "SR-5", "not the three largest, largest first");
            List<SeasonMoneyMonth> rich = Year();
            rich[6] = new SeasonMoneyMonth { Key = rich[6].Key, Known = true, Guests = 9000, Income = 9000000, Costs = 4000000 };
            Check(Of(rich).Count == 0, "SR-5", "a finding below a fiftieth of the season's costs is named");
            Check(Of(new List<SeasonMoneyMonth>(), rows, 4000f, lifts).Count == 0, "SR-5", "a season without a month on record gives findings");
        }
    }
}
