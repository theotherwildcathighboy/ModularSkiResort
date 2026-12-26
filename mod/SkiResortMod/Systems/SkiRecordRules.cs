// What beats a record of a ski area (SkiRecord), which one is news, and what the stored months of an older city give the book.
// News: a record is broken when it stands Bar above the one from before the season. At most one per area and day (the first of Order), one per record
// and season, and none in the season of a kind's first value.
// Pure: SaveBatch SL-RC.

using System;
using System.Collections.Generic;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    /// <summary>One stored month of an area. SkiDays and Rides: -1 = not known.</summary>
    internal struct RecordMonth
    {
        public int Key, Guests, SkiDays, Net, Rides;
        public bool NetKnown;
    }

    internal static class SkiRecordRules
    {
        /// <summary>The kinds that can be news, the rarest first. A season's record stands in the line of its result, and a run without injuries grows every month.</summary>
        private static readonly SkiRecordKind[] Order =
        {
            SkiRecordKind.Avalanche, SkiRecordKind.BuildingsLost, SkiRecordKind.AvalanchesDay, SkiRecordKind.BusiestDay, SkiRecordKind.Depth, SkiRecordKind.NewSnow,
            SkiRecordKind.Vertical, SkiRecordKind.Line, SkiRecordKind.Rides,
        };

        /// <summary>The least value that breaks a record of <paramref name="best"/> for the news: more than a tenth above it, and no small number. The
        /// avalanche kinds count every step.</summary>
        public static int Bar(SkiRecordKind kind, int best) =>
            kind == SkiRecordKind.Avalanche || kind == SkiRecordKind.AvalanchesDay || kind == SkiRecordKind.BuildingsLost
                ? best + 1
                : (int)Math.Min(int.MaxValue, Math.Max(Least(kind), (long)best * 11 / 10 + 1));

        private static int Least(SkiRecordKind kind) =>
            kind == SkiRecordKind.BusiestDay ? 50 : kind == SkiRecordKind.Rides ? 200 : kind == SkiRecordKind.Line ? 20 : kind == SkiRecordKind.Vertical ? 1000 :
            kind == SkiRecordKind.Depth ? 50 : kind == SkiRecordKind.NewSnow ? 15 : 1;

        public static int Find(List<SkiRecord> rows, SkiRecordKind kind)
        {
            for (int i = 0; i < rows.Count; i++)
                if (rows[i].Kind == kind)
                    return i;
            return -1;
        }

        /// <summary>A value of the month <paramref name="month"/>. False = it beats nothing.</summary>
        public static bool Raise(List<SkiRecord> rows, SkiRecordKind kind, int month, int firstMonth, int value, int extra = 0, Entity subject = default)
        {
            if (value <= 0)
                return false;
            int at = Find(rows, kind);
            if (at < 0)
            {
                rows.Add(SkiRecord.New(kind, month, value, extra, subject));   // SPARE-OK: a new row
                return true;
            }
            SkiRecord r = rows[at];
            if (value < r.m_Value || (value == r.m_Value && (kind != SkiRecordKind.Avalanche || extra <= r.m_Extra)))
                return false;
            if (Season(month, firstMonth) != Season(r.m_Month, firstMonth))
                r.m_Before = r.m_Value;
            r.m_Since = Math.Min(r.m_Since, month);
            r.m_Month = month;
            r.m_Value = value;
            r.m_Extra = extra;
            r.m_Subject = subject;
            rows[at] = r;
            return true;
        }

        /// <summary>The stored months, the oldest first. The same months again change nothing.</summary>
        public static bool FromMonths(List<SkiRecord> rows, List<RecordMonth> months, int firstMonth, int nowKey)
        {
            bool any = false;
            int now = Season(nowKey, firstMonth);
            for (int i = 0; i < months.Count;)
            {
                int season = Season(months[i].Key, firstMonth), skied = 0, last = 0;
                long guests = 0, net = 0;
                bool known = true;
                for (; i < months.Count && Season(months[i].Key, firstMonth) == season; i++)
                {
                    RecordMonth m = months[i];
                    any |= Raise(rows, SkiRecordKind.BusiestDay, m.Key, firstMonth, m.SkiDays);
                    any |= Raise(rows, SkiRecordKind.Rides, m.Key, firstMonth, m.Rides);
                    guests += Math.Max(0, m.Guests);
                    net += m.Net;
                    known &= m.NetKnown;
                    if (m.SkiDays > 0 || (m.SkiDays < 0 && m.Guests > 0))
                    {
                        skied++;
                        last = m.Key;
                    }
                }
                if (skied == 0)
                    continue;
                any |= Raise(rows, SkiRecordKind.SeasonGuests, last, firstMonth, Whole(guests));
                any |= Raise(rows, SkiRecordKind.SeasonMonths, last, firstMonth, skied);
                if (known && season < now)   // the money of a season can still fall while it runs
                    any |= Raise(rows, SkiRecordKind.SeasonNet, last, firstMonth, Whole(net));
            }
            return any;
        }

        /// <summary>The count of months without an injured skier begins with the area's first skier.</summary>
        public static bool Watch(List<SkiRecord> rows, int month)
        {
            if (Find(rows, SkiRecordKind.NoInjury) >= 0 || Find(rows, SkiRecordKind.BusiestDay) < 0)
                return false;
            rows.Add(SkiRecord.New(SkiRecordKind.NoInjury, month, 0, month));   // SPARE-OK: a new row
            return true;
        }

        /// <summary>An avalanche injured a skier: the run of now is over.</summary>
        public static bool Injured(List<SkiRecord> rows, int month)
        {
            Watch(rows, month);
            int at = Find(rows, SkiRecordKind.NoInjury);
            if (at < 0 || rows[at].m_Extra >= month)
                return false;
            SkiRecord r = rows[at];
            if (month - r.m_Extra > r.m_Value)
            {
                r.m_Value = month - r.m_Extra;
                r.m_Month = month;
            }
            r.m_Extra = month;
            rows[at] = r;
            return true;
        }

        /// <summary>This season is later than the one of the kind's first value.</summary>
        public static bool PastFirstSeason(in SkiRecord r, int month, int firstMonth) => Season(r.m_Since, firstMonth) < Season(month, firstMonth);

        /// <summary>The record that is the news of a day that is over, by its place in <paramref name="rows"/>. -1 = none.</summary>
        public static int News(List<SkiRecord> rows, int month, int firstMonth)
        {
            foreach (SkiRecordKind kind in Order)
            {
                int at = Find(rows, kind);
                if (at >= 0 && rows[at].m_Month == month && rows[at].m_Before > 0 && rows[at].m_Value >= Bar(kind, rows[at].m_Before) &&
                    rows[at].m_Told != Season(month, firstMonth) && PastFirstSeason(rows[at], month, firstMonth))
                    return at;
            }
            return -1;
        }

        /// <summary>SkiNews.m_Key of a record: the season and the kind.</summary>
        public static int NewsKey(SkiRecordKind kind, int month, int firstMonth) => Season(month, firstMonth) * 32 + (int)kind;

        /// <summary>The book of a sign that is gone joins this one: the better record of each kind.</summary>
        public static void Join(List<SkiRecord> rows, List<SkiRecord> other)
        {
            foreach (SkiRecord o in other)
            {
                int at = Find(rows, o.Kind);
                if (at < 0)
                {
                    rows.Add(o);
                    continue;
                }
                SkiRecord mine = rows[at], best = o.m_Value > mine.m_Value || (o.Kind == SkiRecordKind.Avalanche && o.m_Value == mine.m_Value && o.m_Extra > mine.m_Extra) ? o : mine;
                best.m_Since = Math.Min(o.m_Since, mine.m_Since);
                if (o.Kind == SkiRecordKind.NoInjury)
                    best.m_Extra = Math.Max(o.m_Extra, mine.m_Extra);
                rows[at] = best;
            }
        }

        /// <summary>The month (SkiMoneyRules.MonthKey) of a day (SkiDayRules.DayKey) at <paramref name="daysPerYear"/>. At 12 both are the same number.</summary>
        public static int MonthOfDay(int day, int daysPerYear)
        {
            int days = Math.Max(1, daysPerYear), year = (int)Math.Floor(day / (double)days);
            return year * 12 + (day - year * days) * 12 / days;
        }

        private static int Season(int month, int firstMonth) => SeasonReportRules.SeasonOfKey(month, firstMonth);

        private static int Whole(long v) => (int)Math.Max(0, Math.Min(int.MaxValue, v));
    }
}
