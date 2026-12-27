// What beats a record of a ski area (SkiRecord), which one is news, and what the stored months of an older city give the book.
// News: a record is broken when it stands Bar above the one from before the season. At most one a day in the city (the first of Order), one per record
// and season, and none in the season of a kind's first value.
// Pure: SaveBatch SL-RC.

using System;
using System.Collections.Generic;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    /// <summary>One stored month of an area. SkiDays and Rides: -1 = not known, or no number of one day. Skied: it had skiers (SeasonGoalRules.SkiMonth).</summary>
    internal struct RecordMonth
    {
        public int Key, Guests, SkiDays, Net, Rides;
        public bool NetKnown, Skied;
    }

    internal static class SkiRecordRules
    {
        /// <summary>The kinds that can be news, the best one first. The others are none: a season's record stands in the line of its result, a slide that
        /// destroyed buildings has its own entry, a longer line is no good news, and a run without injuries grows every month.</summary>
        private static readonly SkiRecordKind[] Order =
        {
            SkiRecordKind.BusiestDay, SkiRecordKind.Depth, SkiRecordKind.NewSnow, SkiRecordKind.Vertical, SkiRecordKind.Rides, SkiRecordKind.Avalanche, SkiRecordKind.AvalanchesDay,
        };

        /// <summary>The least value that breaks a record of <paramref name="best"/> for the news: more than a tenth above it, and no small number. The
        /// day's avalanches count every step from 3 on. The largest avalanche is news from size 3 on: its record is its snow, so the size need not rise.</summary>
        public static int Bar(SkiRecordKind kind, int best) =>
            kind == SkiRecordKind.Avalanche ? Least(kind)
                : kind == SkiRecordKind.AvalanchesDay ? Math.Max(Least(kind), best + 1)
                : (int)Math.Min(int.MaxValue, Math.Max(Least(kind), (long)best * 11 / 10 + 1));

        private static int Least(SkiRecordKind kind) =>
            kind == SkiRecordKind.BusiestDay ? 50 : kind == SkiRecordKind.Rides ? 200 : kind == SkiRecordKind.Vertical ? 1000 : kind == SkiRecordKind.Depth ? 50 :
            kind == SkiRecordKind.NewSnow ? 15 : kind == SkiRecordKind.Avalanche || kind == SkiRecordKind.AvalanchesDay ? 3 : 1;

        /// <summary>The kinds whose record is the avalanche with the most snow (AvalancheLookRules.VolumeM3), not the largest size.</summary>
        public static bool ByVolume(SkiRecordKind kind) => kind == SkiRecordKind.Avalanche || kind == SkiRecordKind.BlastedAvalanche || kind == SkiRecordKind.CloseCall;

        /// <summary>An avalanche large enough to destroy a building that hurt nobody and destroyed none.</summary>
        public static bool CloseCall(int size, int lost, int hurt) => size >= 3 && lost == 0 && hurt == 0;

        public static int Find(List<SkiRecord> rows, SkiRecordKind kind)
        {
            for (int i = 0; i < rows.Count; i++)
                if (rows[i].Kind == kind)
                    return i;
            return -1;
        }

        /// <summary>A value of the month <paramref name="month"/>. False = it beats nothing.</summary>
        public static bool Raise(List<SkiRecord> rows, SkiRecordKind kind, int month, int firstMonth, int value, int extra = 0, Entity subject = default, int volumeM3 = 0)
        {
            if (value <= 0)
                return false;
            int at = Find(rows, kind);
            if (at < 0)
            {
                rows.Add(SkiRecord.New(kind, month, value, extra, subject, volumeM3));   // SPARE-OK: a new row
                return true;
            }
            SkiRecord r = rows[at];
            if (!Beats(kind, value, volumeM3, r))
                return false;
            if (Season(month, firstMonth) != Season(r.m_Month, firstMonth))
                r.m_Before = r.m_Value;
            r.m_Since = Math.Min(r.m_Since, month);
            r.m_Month = month;
            r.m_Value = value;
            r.m_Extra = extra;
            r.m_Subject = subject;
            if (ByVolume(kind))
                r.m_Spare = volumeM3;
            rows[at] = r;
            return true;
        }

        /// <summary>The stored months for FromMonths. <paramref name="watched"/>: the area's watched months in service (SeasonReportRules.InService), the oldest
        /// first. <paramref name="dayIsMonth"/>: the calendar has 12 days a year; with more, a month's counts are no record of a day.</summary>
        public static void Months(List<StarMonth> stored, List<SkiSeasonMonthRow> watched, bool dayIsMonth, List<RecordMonth> into)
        {
            into.Clear();
            foreach (StarMonth m in stored)
            {
                int at = watched.FindIndex(w => w.Key == m.Key);
                into.Add(new RecordMonth
                {
                    Key = m.Key, Guests = m.Guests, Net = m.Net, NetKnown = m.Known, Skied = SeasonGoalRules.SkiMonth(m, watched),
                    SkiDays = dayIsMonth ? m.SkiDays : -1, Rides = dayIsMonth && at >= 0 ? watched[at].Rides : -1,
                });
            }
        }

        /// <summary>The stored months, the oldest first. The same months again change nothing.</summary>
        public static bool FromMonths(List<SkiRecord> rows, List<RecordMonth> months, int firstMonth, int nowKey)
        {
            bool any = false;
            int now = Season(nowKey, firstMonth);
            for (int i = 0; i < months.Count;)
            {
                int season = Season(months[i].Key, firstMonth), skied = 0, last = 0, stored = 0;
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
                    stored++;
                    if (m.Skied)
                    {
                        skied++;
                        last = m.Key;
                    }
                }
                if (skied == 0)
                    continue;
                any |= Raise(rows, SkiRecordKind.SeasonGuests, last, firstMonth, Whole(guests));
                any |= Raise(rows, SkiRecordKind.SeasonMonths, last, firstMonth, skied);
                if (known && season < now && stored == SeasonReportRules.Months)   // a season with months missing misses their costs, one that runs those to come
                    any |= Raise(rows, SkiRecordKind.SeasonNet, last, firstMonth, Whole(net));
            }
            return any;
        }

        /// <summary>The count of months without an injured skier begins with the area's first skier.</summary>
        public static bool Watch(List<SkiRecord> rows, int month)
        {
            if (Find(rows, SkiRecordKind.NoInjury) >= 0 || (Find(rows, SkiRecordKind.BusiestDay) < 0 && Find(rows, SkiRecordKind.Rides) < 0))
                return false;
            rows.Add(SkiRecord.New(SkiRecordKind.NoInjury, month, 0, month));   // SPARE-OK: a new row
            return true;
        }

        /// <summary>No avalanche could injure anybody (HazardWorldRules.CanInjure) in the last <paramref name="months"/> months: they do not count.</summary>
        public static bool Pause(List<SkiRecord> rows, int months)
        {
            int at = Find(rows, SkiRecordKind.NoInjury);
            if (at < 0 || months <= 0)
                return false;
            SkiRecord r = rows[at];
            r.m_Extra += months;
            rows[at] = r;
            return true;
        }

        /// <summary>An avalanche injured a skier: the run of now is over.</summary>
        public static bool Injured(List<SkiRecord> rows, int month)
        {
            Watch(rows, month);
            int at = Find(rows, SkiRecordKind.NoInjury);
            if (at < 0 || (rows[at].m_Extra >= month && (rows[at].m_Flags & SkiRecord.FlagAfterInjury) != 0))
                return false;
            SkiRecord r = Ended(rows[at], month);
            r.m_Extra = month;
            r.m_Flags |= SkiRecord.FlagAfterInjury;
            rows[at] = r;
            return true;
        }

        /// <summary>The run of now as a finished one, when it is the longest.</summary>
        private static SkiRecord Ended(SkiRecord r, int month)
        {
            if (month - r.m_Extra <= r.m_Value)
                return r;
            r.m_Value = month - r.m_Extra;
            r.m_Month = month;
            return r;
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

        /// <summary>The news of the city among those of its ski areas: the first of Order, of one kind the higher value. -1 = none.</summary>
        public static int Best(List<(Entity Sign, SkiRecord Row)> found)
        {
            int best = -1;
            for (int i = 0; i < found.Count; i++)
                if (best < 0 || Place(found[i].Row) < Place(found[best].Row) || (Place(found[i].Row) == Place(found[best].Row) && Beats(found[i].Row, found[best].Row)))
                    best = i;
            return best;
        }

        private static int Place(in SkiRecord r) => Array.IndexOf(Order, r.Kind);

        private static bool Beats(in SkiRecord a, in SkiRecord b) => Beats(a.Kind, a.m_Value, a.m_Spare, b);

        /// <summary>Of one kind. Avalanches compare by their snow. A row without a volume loses to one of its size or larger that has one.</summary>
        private static bool Beats(SkiRecordKind kind, int value, int volumeM3, in SkiRecord b) =>
            !ByVolume(kind) || volumeM3 <= 0 ? value > b.m_Value :
            b.m_Spare <= 0 ? value >= b.m_Value :
            volumeM3 > b.m_Spare || (volumeM3 == b.m_Spare && value > b.m_Value);

        /// <summary>SkiNews.m_Key of a record: the season and the kind.</summary>
        public static int NewsKey(SkiRecordKind kind, int month, int firstMonth) => Season(month, firstMonth) * 32 + (int)kind;

        /// <summary>The book of a sign that is gone joins this one in <paramref name="month"/>: the better record of each kind.</summary>
        public static void Join(List<SkiRecord> rows, List<SkiRecord> other, int month)
        {
            foreach (SkiRecord o in other)
            {
                int at = Find(rows, o.Kind);
                if (at < 0)
                {
                    rows.Add(o);
                    continue;
                }
                SkiRecord mine = rows[at], best = o.Kind == SkiRecordKind.NoInjury ? JoinRuns(o, mine, month) : Beats(o, mine) ? o : mine;
                best.m_Since = Math.Min(o.m_Since, mine.m_Since);
                rows[at] = best;
            }
        }

        /// <summary>The joined run goes back to the last injury in either book, and without one to the older start. A longer run that ends here is kept as a
        /// finished one.</summary>
        private static SkiRecord JoinRuns(in SkiRecord a, in SkiRecord b, int month)
        {
            bool aHurt = (a.m_Flags & SkiRecord.FlagAfterInjury) != 0, bHurt = (b.m_Flags & SkiRecord.FlagAfterInjury) != 0;
            int start = aHurt && bHurt ? Math.Max(a.m_Extra, b.m_Extra) : aHurt ? a.m_Extra : bHurt ? b.m_Extra : Math.Min(a.m_Extra, b.m_Extra);
            SkiRecord x = a.m_Extra < start ? Ended(a, month) : a, y = b.m_Extra < start ? Ended(b, month) : b, best = x.m_Value > y.m_Value ? x : y;
            best.m_Extra = start;
            best.m_Flags = (byte)(aHurt || bHurt ? best.m_Flags | SkiRecord.FlagAfterInjury : best.m_Flags & ~SkiRecord.FlagAfterInjury);
            return best;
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
