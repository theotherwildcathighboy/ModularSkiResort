// The pure rules of the season report: which season the hub shows, and what cost money in the last one that is over without need.
// A finding that could be wrong is not shown: a month counts only with a whole money record and with its own watched hours. The dates come
// first, they save money (SeasonFinding.Worth). A lift without snow guns and a depot without a line only name a cost. At most MaxFindings.
// Months are SkiMoneyRules.MonthKey, a season is SkiMoneyRules.SeasonKeyOf (the year of its first month). Tests: ResortBatch SR-*.
// Engine notes: EngineNotes/SkiSeasonReportSystem.md

using System;
using System.Collections.Generic;

namespace SkiResortMod.Systems
{
    /// <summary>What the player could change. The numbers go to the hub (bindings.ts SEASON_FINDING).</summary>
    internal enum SeasonFindingKind : byte { None = 0, EndEarlier = 1, OpenLater = 2, LiftNoTrail = 3, DepotNoLine = 4, LiftNoPower = 5 }

    /// <summary>One closed month of the area as the history has it.</summary>
    internal struct SeasonMoneyMonth
    {
        public int Key;
        public bool Known;           // a whole month with every cost known
        public int Guests;
        public long Income;          // of the month itself: tickets, lodges, lessons
        public long PassIncome;      // of a whole season, booked in the month of the sale
        public long Costs;
        public long Trails;          // of Costs: grooming and snow guns
    }

    /// <summary>The season the findings are about, and the area's dates as saved today.</summary>
    internal struct SeasonDates
    {
        public int Season, FirstMonth;           // the year of its first month; that month, 1..12
        public int OpenMonth, CloseMonth;        // 0..11
        public bool Count;           // the dates open and close trails ("Trails need snow to open" is on)
    }

    /// <summary>One lift as the findings read it.</summary>
    internal sealed class SeasonLift
    {
        public int Id;               // the caller's index
        public float FullPerMonth;   // its price at full billing
        public bool GunsHelp;        // one of the groomed trails at its top has no snow guns
        public readonly List<SkiSeasonMonthRow> Months = new List<SkiSeasonMonthRow>();
    }

    internal struct SeasonFinding
    {
        public SeasonFindingKind Kind;
        public int MonthMask;        // the calendar months it is about, bit 0 = January
        public int Month;            // EndEarlier: the new last month, OpenLater: the new first month (0..11), else -1
        public int Guests;           // of those months
        public long Cost;            // what those months (that lift, that depot) cost
        public long Worth;           // EndEarlier, OpenLater: what the change saves in a year. 0 = the change costs money too
        public int Lift;             // LiftNoTrail, LiftNoPower: SeasonLift.Id, else -1
    }

    internal static class SeasonReportRules
    {
        public const int MaxFindings = 3;
        public const int Months = 12;
        /// <summary>A finding is worth (a cost without a saving: cost) at least this, a saving also this share of the season's costs.</summary>
        public const long MinWorth = 1000;
        public const double MinWorthShare = 0.02;
        /// <summary>A lift month counts when its trails were shut in this share of the lift hours, and it was billed in full this long.</summary>
        public const double ShutShare = 0.98, BilledShare = 0.5;
        /// <summary>A lift month counts as one without power from this share of its lift hours on.</summary>
        public const double NoPowerShare = 0.5;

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

        /// <summary>The months the card of the last season waits in where the lifts run on over the turn of the season.</summary>
        public const int CardMonths = 2;

        /// <summary>The season whose card waits, -1 = none. It is over: from the end of its dates to the next opening. For a season of all year and for
        /// dates over the turn of the season: in the first CardMonths months of the season that runs.</summary>
        public static int CardSeason(int nowKey, int firstMonth, int openMonth, int closeMonth)
        {
            int season = SeasonOfKey(nowKey, firstMonth), place = nowKey - FirstKey(season, firstMonth);
            if (!DatesInside(openMonth, closeMonth, firstMonth))
                return place < CardMonths ? season - 1 : -1;
            return place > PlaceOf(closeMonth, firstMonth) ? season : place < PlaceOf(openMonth, firstMonth) ? season - 1 : -1;
        }

        /// <summary>The hours of one pass of an area (<paramref name="day"/>: frames in its lift hours) by what kept its lifts from running. With
        /// open trails: the shares of its lifts a storm held, that stood (<paramref name="off"/>), and of those the ones the player closed. Without an
        /// open trail the lifts the player left open wait for snow, and the closed ones stay his choice. An area without a finished lift stood.</summary>
        public static SkiSeasonMonthRow AreaHours(int day, bool noTrail, int lifts, int storm, int off, int closed)
        {
            int Part(int n) => lifts > 0 ? (int)((long)day * n / lifts) : 0;
            int shut = Part(closed);
            return noTrail
                ? new SkiSeasonMonthRow { Day = day, Snow = day - shut, Off = shut, Closed = shut }
                : new SkiSeasonMonthRow { Day = day, Storm = Part(storm), Off = lifts > 0 ? Part(off) : day, Closed = shut };
        }

        /// <summary>Months that a Welcome Sign keeps, twenty years: the resort stars count good months over the whole game. The hub reads the newest.</summary>
        public const int AreaMonths = 240, HubMonths = 36;

        /// <summary>A watched month without the hours in which the player had lifts closed (an area: their share of its lifts), for the hub's
        /// "Lifts open": a choice of the player is no fault. The findings read the whole month.</summary>
        public static SkiSeasonMonthRow InService(SkiSeasonMonthRow m)
        {
            int closed = Math.Max(0, Math.Min(m.Closed, Math.Min(m.Day, m.Off)));
            m.Full = m.Day > 0 ? (int)((long)m.Full * (m.Day - closed) / m.Day) : m.Full;
            m.Day -= closed;
            m.Off -= closed;
            m.Closed -= closed;
            return m;
        }

        /// <summary>What a closed month costs: the first one after the season's last month (<paramref name="to"/>), before the next opening. An
        /// older one can be from before the resort grew. -1 = none yet.</summary>
        public static long ClosedCost(List<SeasonMoneyMonth> months, List<SkiSeasonMonthRow> area, int to, int nextOpening)
        {
            for (int k = to + 1; k < nextOpening; k++)
                if (Find(months, k, out SeasonMoneyMonth m) && m.Known && m.Guests == 0 && Watched(area, k).Day == 0)
                    return m.Costs;
            return -1;
        }

        /// <summary>The findings of a season. <paramref name="months"/> = the area's months, <paramref name="area"/> = its watched rows, both
        /// oldest first; <paramref name="depotIdle"/> = still no line helps its depots; <paramref name="monthFrames"/> = the frames of one month;
        /// <paramref name="passKept"/> = the share of the pass income that stays with other dates (first month, last month), NaN = not
        /// known.</summary>
        public static void Findings(in SeasonDates d, List<SeasonMoneyMonth> months, List<SkiSeasonMonthRow> area, bool depotIdle, List<SeasonLift> lifts,
            double monthFrames, Func<int, int, double> passKept, List<SeasonFinding> into)
        {
            into.Clear();
            int first = FirstKey(d.Season, d.FirstMonth);
            long costs = 0;
            for (int i = 0; i < months.Count; i++)
                if (months[i].Known && months[i].Key >= first && months[i].Key < first + Months)
                    costs += months[i].Costs;
            if (costs <= 0 || !(monthFrames > 0.0))
                return;
            if (d.Count && DatesInside(d.OpenMonth, d.CloseMonth, d.FirstMonth))
                Dates(d, first, months, area, passKept, Math.Max(MinWorth, (long)(costs * MinWorthShare)), into);
            for (int i = 0; i < lifts.Count; i++)
                Lift(lifts[i], first, monthFrames, into);
            if (depotIdle)
                Depot(area, first, monthFrames, into);

            into.Sort((a, b) => a.Worth != b.Worth ? b.Worth.CompareTo(a.Worth) : a.Cost != b.Cost ? b.Cost.CompareTo(a.Cost) :
                                a.Kind != b.Kind ? a.Kind.CompareTo(b.Kind) : a.Lift.CompareTo(b.Lift));
            if (into.Count > MaxFindings)
                into.RemoveRange(MaxFindings, into.Count - MaxFindings);
        }

        /// <summary>The months at the end and at the start of the dates that lost more than closed ones cost. Fewer months sell the season pass
        /// for less, so of all the new dates the one that saves most counts. The whole season up to its last month must be on record, or
        /// its pass income is not known.</summary>
        private static void Dates(in SeasonDates d, int first, List<SeasonMoneyMonth> months, List<SkiSeasonMonthRow> area, Func<int, int, double> passKept, long least,
            List<SeasonFinding> into)
        {
            int from = first + PlaceOf(d.OpenMonth, d.FirstMonth), to = first + PlaceOf(d.CloseMonth, d.FirstMonth);
            long closed = ClosedCost(months, area, to, from + Months), passes = 0;
            for (int k = first; k <= to; k++)
            {
                if (!Find(months, k, out SeasonMoneyMonth m) || !m.Known)
                    return;
                passes += m.PassIncome;
            }
            if (closed < 0)
                return;
            int end = to, start = from;
            while (end >= from && Wasted(months, area, end, closed, out _))
                end--;
            while (start <= to && Wasted(months, area, start, closed, out _))
                start++;
            if (end < start)
                return;   // no month earned its keep: the dates are not what is wrong
            bool guests = false;
            for (int k = start; k <= end && !guests; k++)
                guests = Find(months, k, out SeasonMoneyMonth m) && m.Guests > 0;
            if (!guests)
                return;

            SeasonFinding best = default;
            for (int k = to - 1; k >= end; k--)
                Better(ref best, Run(SeasonFindingKind.EndEarlier, months, area, k + 1, to, closed, k % Months), passes, passKept, d.OpenMonth, k % Months);
            if (best.Worth >= least)
                into.Add(best);
            best = default;
            // The snow guns and their buildings run in the month before the opening: that month stays as dear as the one before today's.
            bool guns = Find(months, from - 1, out SeasonMoneyMonth before) && before.Known;
            for (int k = from + 1; guns && k <= start; k++)
            {
                SeasonFinding f = Run(SeasonFindingKind.OpenLater, months, area, from, k - 1, closed, k % Months);
                Find(months, k - 1, out SeasonMoneyMonth last);
                f.Worth -= Math.Max(last.Trails, before.Costs - closed);
                Better(ref best, f, passes, passKept, k % Months, d.CloseMonth);
            }
            if (best.Worth >= least)
                into.Add(best);
        }

        /// <summary>Takes <paramref name="f"/>, less the pass income its dates cost, when it saves more.</summary>
        private static void Better(ref SeasonFinding best, SeasonFinding f, long passes, Func<int, int, double> passKept, int openMonth, int closeMonth)
        {
            double kept = passes > 0 ? passKept(openMonth, closeMonth) : 1.0;
            if (double.IsNaN(kept))
                return;
            f.Worth -= (long)Math.Round(passes * (1.0 - Math.Max(0.0, Math.Min(1.0, kept))));
            if (f.Worth > best.Worth)
                best = f;
        }

        /// <summary>A month that lost more than a closed one costs, and not for the lack of snow, a storm or lifts that stood: those stood in under
        /// half of its lift hours. Without watched hours it never counts. Nor does a month without a guest in which pass holders rode.</summary>
        private static bool Wasted(List<SeasonMoneyMonth> months, List<SkiSeasonMonthRow> area, int key, long closed, out long loss)
        {
            loss = 0;
            SkiSeasonMonthRow w = Watched(area, key);
            if (!Find(months, key, out SeasonMoneyMonth m) || !m.Known || w.Day <= 0 || 2L * ((long)w.Snow + w.Storm + w.Off) >= w.Day || (m.Guests == 0 && w.Rides > 0))
                return false;
            loss = m.Costs - m.Income - closed;
            return loss > 0;
        }

        private static SeasonFinding Run(SeasonFindingKind kind, List<SeasonMoneyMonth> months, List<SkiSeasonMonthRow> area, int from, int to, long closed, int month)
        {
            var f = new SeasonFinding { Kind = kind, Month = month, Lift = -1 };
            for (int k = from; k <= to; k++)
            {
                Wasted(months, area, k, closed, out long loss);
                Find(months, k, out SeasonMoneyMonth m);
                f.Worth += loss;
                f.Cost += m.Costs;
                f.Guests += m.Guests;
                f.MonthMask |= 1 << (k % Months);
            }
            return f;
        }

        private static bool Find(List<SeasonMoneyMonth> months, int key, out SeasonMoneyMonth month)
        {
            for (int i = 0; i < months.Count; i++)
                if (months[i].Key == key)
                {
                    month = months[i];
                    return true;
                }
            month = default;
            return false;
        }

        /// <summary>The watched row of a month, all 0 without one.</summary>
        private static SkiSeasonMonthRow Watched(List<SkiSeasonMonthRow> rows, int key)
        {
            for (int i = 0; i < rows.Count; i++)
                if (rows[i].Key == key)
                    return rows[i];
            return default;
        }

        /// <summary>A lift that was paid in full for months without a rider, because no trail at its top was open.</summary>
        private static void Lift(SeasonLift lift, int first, double monthFrames, List<SeasonFinding> into)
        {
            if (!lift.GunsHelp || !(lift.FullPerMonth > 0f))
                return;
            var f = new SeasonFinding { Kind = SeasonFindingKind.LiftNoTrail, Month = -1, Lift = lift.Id };
            double cost = 0.0;
            for (int i = 0; i < lift.Months.Count; i++)
            {
                SkiSeasonMonthRow m = lift.Months[i];
                if (m.Key < first || m.Key >= first + Months || m.Rides > 0 || m.Day <= 0 || m.Snow < ShutShare * m.Day || m.Off > (1.0 - ShutShare) * m.Day ||
                    m.Full < BilledShare * monthFrames)
                    continue;
                cost += lift.FullPerMonth * Math.Min(1.0, m.Full / monthFrames);
                f.MonthMask |= 1 << (m.Key % Months);
            }
            f.Cost = (long)Math.Round(cost);
            if (f.Cost >= MinWorth)
                into.Add(f);
        }

        /// <summary>The lifts that had no power for at least NoPowerShare of the lift hours of a month in <paramref name="season"/>, the longest
        /// first, at most MaxFindings. Hours in which the player had the lift closed do not count. No cost and no worth: it is not known what
        /// the lift would have earned.</summary>
        public static void NoPower(int season, int firstMonth, List<SeasonLift> lifts, List<SeasonFinding> into)
        {
            into.Clear();
            int first = FirstKey(season, firstMonth);
            var stood = new Dictionary<int, long>();
            foreach (SeasonLift lift in lifts)
            {
                var f = new SeasonFinding { Kind = SeasonFindingKind.LiftNoPower, Month = -1, Lift = lift.Id };
                long frames = 0;
                foreach (SkiSeasonMonthRow m in lift.Months)
                {
                    int dark = m.Off - m.Closed;
                    if (m.Key < first || m.Key >= first + Months || m.Day <= 0 || dark < NoPowerShare * m.Day)
                        continue;
                    frames += dark;
                    f.MonthMask |= 1 << (m.Key % Months);
                }
                if (f.MonthMask == 0)
                    continue;
                stood[lift.Id] = frames;
                into.Add(f);
            }
            into.Sort((a, b) => stood[a.Lift] != stood[b.Lift] ? stood[b.Lift].CompareTo(stood[a.Lift]) : a.Lift.CompareTo(b.Lift));
            if (into.Count > MaxFindings)
                into.RemoveRange(MaxFindings, into.Count - MaxFindings);
        }

        /// <summary>The upkeep of the bus depots in the months without a bus line to a lodge, as billed then.</summary>
        private static void Depot(List<SkiSeasonMonthRow> area, int first, double monthFrames, List<SeasonFinding> into)
        {
            var f = new SeasonFinding { Kind = SeasonFindingKind.DepotNoLine, Month = -1, Lift = -1 };
            long cents = 0;
            for (int i = 0; i < area.Count; i++)
            {
                SkiSeasonMonthRow m = area[i];
                if (m.Key < first || m.Key >= first + Months || m.Depot < BilledShare * monthFrames)
                    continue;
                cents += m.DepotCents;
                f.MonthMask |= 1 << (m.Key % Months);
            }
            f.Cost = (cents + 50) / 100;
            if (f.Cost >= MinWorth)
                into.Add(f);
        }
    }
}
