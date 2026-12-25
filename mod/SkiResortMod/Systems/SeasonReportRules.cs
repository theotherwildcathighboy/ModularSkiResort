// The pure rules of the season report: which season the hub shows, and what would have saved money in the last one that is over.
// A finding needs a lever in the hub and is worth money (MinWorth); at most MaxFindings, the largest first. Months are SkiMoneyRules.MonthKey,
// a season is SkiMoneyRules.SeasonKeyOf (the year of its first month). Linked into tests/ResortBatch (SR-*).
// Engine notes: EngineNotes/SkiSeasonReportSystem.md

using System;
using System.Collections.Generic;

namespace SkiResortMod.Systems
{
    /// <summary>What the player could change. The numbers go to the hub (bindings.ts SEASON_FINDING).</summary>
    internal enum SeasonFindingKind : byte { None = 0, EndEarlier = 1, OpenLater = 2, LiftNoTrail = 3, DepotNoLine = 4 }

    /// <summary>One closed month of the area as the history has it.</summary>
    internal struct SeasonMoneyMonth
    {
        public int Key;
        public bool Known;           // a whole month with every cost known
        public int Guests;
        public long Income, Costs;
    }

    /// <summary>One lift as the findings read it.</summary>
    internal sealed class SeasonLift
    {
        public int Id;               // the caller's index
        public float FullPerMonth;   // its price at full billing
        public bool GunsHelp;        // one of the groomed trails at its top has no snow guns
        public readonly List<SkiSeasonMonthRow> Months = new List<SkiSeasonMonthRow>();
    }

    /// <summary>The fields of SkiSeasonMonth the findings read (no engine type here).</summary>
    internal struct SkiSeasonMonthRow
    {
        public int Key, Day, Snow, Storm, Full, Depot, Rides;
    }

    internal struct SeasonFinding
    {
        public SeasonFindingKind Kind;
        public int MonthMask;        // the calendar months it is about, bit 0 = January
        public int Month;            // EndEarlier: the new last month, OpenLater: the new first month (0..11), else -1
        public int Guests;           // of those months
        public long Cost;            // what those months (that lift, that depot) cost
        public long Worth;           // what the change saves in a year
        public int Lift;             // LiftNoTrail: SeasonLift.Id, else -1
    }

    internal static class SeasonReportRules
    {
        public const int MaxFindings = 3;
        public const int Months = 12;
        /// <summary>A finding is worth at least this, and this share of the season's costs.</summary>
        public const long MinWorth = 1000;
        public const double MinWorthShare = 0.02;
        /// <summary>A lift month counts when its trails were shut in this share of the lift hours, and it was billed in full this long.</summary>
        public const double ShutShare = 0.9, BilledShare = 0.5;

        public static int SeasonOfKey(int monthKey, int firstMonth) =>
            SkiMoneyRules.SeasonKeyOf(SkiMoneyRules.YearOfKey(monthKey), SkiMoneyRules.MonthOfKey(monthKey), firstMonth);

        /// <summary>The month key of the season's first month (<paramref name="firstMonth"/> 1..12).</summary>
        public static int FirstKey(int season, int firstMonth) => season * Months + Math.Max(1, Math.Min(Months, firstMonth)) - 1;

        /// <summary>The place of a calendar month (0..11) in the season, 0 = its first month.</summary>
        public static int PlaceOf(int month0, int firstMonth) => ((month0 - (firstMonth - 1)) % Months + Months) % Months;

        /// <summary>The dates lie in one season: they open and close in it, with a closed month before or after. False for a season of all year
        /// and for dates over the turn of the season.</summary>
        public static bool DatesInside(int openMonth, int closeMonth, int firstMonth) =>
            openMonth >= 0 && openMonth < Months && closeMonth >= 0 && closeMonth < Months && PlaceOf(openMonth, firstMonth) <= PlaceOf(closeMonth, firstMonth) &&
            PlaceOf(closeMonth, firstMonth) - PlaceOf(openMonth, firstMonth) < Months - 1;

        /// <summary>The newest season whose dates are over at <paramref name="nowKey"/>: this one from the month after its last on, else the last one.</summary>
        public static int LastOver(int nowKey, int firstMonth, int openMonth, int closeMonth)
        {
            int season = SeasonOfKey(nowKey, firstMonth);
            int place = nowKey - FirstKey(season, firstMonth);
            return DatesInside(openMonth, closeMonth, firstMonth) && place > PlaceOf(closeMonth, firstMonth) ? season : season - 1;
        }

        /// <summary>The season the hub names first: the last one until the next opens, then the one that runs. A last season without a month
        /// on record gives the running one.</summary>
        public static int Shown(int nowKey, int firstMonth, int openMonth, int closeMonth, int firstStoredKey)
        {
            int season = SeasonOfKey(nowKey, firstMonth), over = LastOver(nowKey, firstMonth, openMonth, closeMonth);
            bool closed = over == season || (DatesInside(openMonth, closeMonth, firstMonth) && nowKey - FirstKey(season, firstMonth) < PlaceOf(openMonth, firstMonth));
            return closed && FirstKey(over, firstMonth) + Months - 1 >= firstStoredKey ? over : season;
        }

        /// <summary>The newest stored month outside the dates and without a guest: what a closed month costs here. -1 = none yet.</summary>
        public static long ClosedCost(IReadOnlyList<SeasonMoneyMonth> months, int openMonth, int closeMonth, int firstMonth)
        {
            for (int i = months.Count - 1; i >= 0; i--)
            {
                SeasonMoneyMonth m = months[i];
                int place = PlaceOf(m.Key % Months, firstMonth);
                if (m.Known && m.Guests == 0 && (place < PlaceOf(openMonth, firstMonth) || place > PlaceOf(closeMonth, firstMonth)))
                    return m.Costs;
            }
            return -1;
        }

        /// <summary>The findings of <paramref name="season"/>. <paramref name="months"/> = the area's months, oldest first;
        /// <paramref name="area"/> = its watched rows; <paramref name="depotPerMonth"/> = the upkeep of its depots that no line helps now, else 0;
        /// <paramref name="monthFrames"/> = the frames of one month.</summary>
        public static void Findings(int season, int firstMonth, int openMonth, int closeMonth, IReadOnlyList<SeasonMoneyMonth> months,
            IReadOnlyList<SkiSeasonMonthRow> area, float depotPerMonth, IReadOnlyList<SeasonLift> lifts, double monthFrames, List<SeasonFinding> into)
        {
            into.Clear();
            int first = FirstKey(season, firstMonth);
            long costs = 0;
            foreach (SeasonMoneyMonth m in months)
                if (m.Known && m.Key >= first && m.Key < first + Months)
                    costs += m.Costs;
            if (costs <= 0 || !(monthFrames > 0.0))
                return;
            if (DatesInside(openMonth, closeMonth, firstMonth))
                Dates(first, firstMonth, openMonth, closeMonth, months, into);
            foreach (SeasonLift lift in lifts)
                Lift(lift, first, monthFrames, into);
            Depot(area, first, depotPerMonth, monthFrames, into);

            long least = Math.Max(MinWorth, (long)(costs * MinWorthShare));
            into.RemoveAll(f => f.Worth < least);
            into.Sort((a, b) => a.Worth != b.Worth ? b.Worth.CompareTo(a.Worth) : a.Kind != b.Kind ? a.Kind.CompareTo(b.Kind) : a.Lift.CompareTo(b.Lift));
            if (into.Count > MaxFindings)
                into.RemoveRange(MaxFindings, into.Count - MaxFindings);
        }

        /// <summary>The months at the end (the start) of the dates that lost more than closed ones cost. A month that is not known ends the
        /// run, and a month with guests stays between the two.</summary>
        private static void Dates(int first, int firstMonth, int openMonth, int closeMonth, IReadOnlyList<SeasonMoneyMonth> months, List<SeasonFinding> into)
        {
            long closed = ClosedCost(months, openMonth, closeMonth, firstMonth);
            if (closed < 0)
                return;
            int from = first + PlaceOf(openMonth, firstMonth), to = first + PlaceOf(closeMonth, firstMonth);
            int end = to, start = from;
            while (end >= from && Wasted(months, end, closed, out _))
                end--;
            while (start <= to && Wasted(months, start, closed, out _))
                start++;
            if (end < start)
                return;   // no month earned its keep: the dates are not what is wrong
            bool guests = false;
            for (int k = start; k <= end && !guests; k++)
                guests = Find(months, k, out SeasonMoneyMonth m) && m.Guests > 0;
            if (!guests)
                return;
            if (end < to)
                into.Add(Run(SeasonFindingKind.EndEarlier, months, end + 1, to, closed, end % Months));
            if (start > from)
                into.Add(Run(SeasonFindingKind.OpenLater, months, from, start - 1, closed, start % Months));
        }

        private static bool Wasted(IReadOnlyList<SeasonMoneyMonth> months, int key, long closed, out long loss)
        {
            bool known = Find(months, key, out SeasonMoneyMonth m) && m.Known;
            loss = known ? m.Costs - m.Income - closed : 0;
            return loss > 0;
        }

        private static SeasonFinding Run(SeasonFindingKind kind, IReadOnlyList<SeasonMoneyMonth> months, int from, int to, long closed, int month)
        {
            var f = new SeasonFinding { Kind = kind, Month = month, Lift = -1 };
            for (int k = from; k <= to; k++)
            {
                Wasted(months, k, closed, out long loss);
                Find(months, k, out SeasonMoneyMonth m);
                f.Worth += loss;
                f.Cost += m.Costs;
                f.Guests += m.Guests;
                f.MonthMask |= 1 << (k % Months);
            }
            return f;
        }

        private static bool Find(IReadOnlyList<SeasonMoneyMonth> months, int key, out SeasonMoneyMonth month)
        {
            foreach (SeasonMoneyMonth m in months)
                if (m.Key == key)
                {
                    month = m;
                    return true;
                }
            month = default;
            return false;
        }

        /// <summary>A lift that was paid in full for months without a rider, because no trail at its top was open.</summary>
        private static void Lift(SeasonLift lift, int first, double monthFrames, List<SeasonFinding> into)
        {
            if (!lift.GunsHelp || !(lift.FullPerMonth > 0f))
                return;
            var f = new SeasonFinding { Kind = SeasonFindingKind.LiftNoTrail, Month = -1, Lift = lift.Id };
            double cost = 0.0;
            foreach (SkiSeasonMonthRow m in lift.Months)
            {
                if (m.Key < first || m.Key >= first + Months || m.Rides > 0 || m.Day <= 0 || m.Snow < ShutShare * m.Day || m.Full < BilledShare * monthFrames)
                    continue;
                cost += lift.FullPerMonth * Math.Min(1.0, m.Full / monthFrames);
                f.MonthMask |= 1 << (m.Key % Months);
            }
            f.Cost = f.Worth = (long)Math.Round(cost);
            if (f.MonthMask != 0)
                into.Add(f);
        }

        private static void Depot(IReadOnlyList<SkiSeasonMonthRow> area, int first, float perMonth, double monthFrames, List<SeasonFinding> into)
        {
            if (!(perMonth > 0f))
                return;
            var f = new SeasonFinding { Kind = SeasonFindingKind.DepotNoLine, Month = -1, Lift = -1 };
            double share = 0.0;
            foreach (SkiSeasonMonthRow m in area)
            {
                if (m.Key < first || m.Key >= first + Months || m.Depot < BilledShare * monthFrames)
                    continue;
                share += Math.Min(1.0, m.Depot / monthFrames);
                f.MonthMask |= 1 << (m.Key % Months);
            }
            f.Cost = f.Worth = (long)Math.Round(share * perMonth);
            if (f.MonthMask != 0)
                into.Add(f);
        }
    }
}
