// Which news entries the hub keeps (SkiNews): the oldest first, at most Max. Events of the same thing join in one entry, which then stands at the
// end again and counts as new: a goal more of the season, a day more with trails closed for avalanche danger, a month more with a lift without power,
// a worse avalanche of the day.
// Pure: SaveBatch SL-NW.

using System;
using System.Collections.Generic;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    internal static class SkiNewsRules
    {
        /// <summary>From a full list the oldest record leaves first, then the oldest entry, but stars, the first ride and season results stay as long as there is
        /// another one.</summary>
        public const int Max = 30;
        /// <summary>A lift without power this long in a month is news. A ski season of an old save that gets its result at the first load.</summary>
        public const int MinHours = 1, OldSeasons = 3;
        /// <summary>TimeSystem.kTicksPerDay / 24.</summary>
        public const double HourFrames = 262144.0 / 24.0;

        /// <summary>Writes an entry. False = nothing changed: the same is there already, or it says more.</summary>
        public static bool Put(List<SkiNews> rows, SkiNews n)
        {
            int at = Find(rows, n.Kind, n.m_Area, n.m_Key);
            if (at >= 0)
            {
                SkiNews old = rows[at];
                if (n.m_Count <= old.m_Count || (n.Kind != SkiNewsKind.Goals && n.Kind != SkiNewsKind.Avalanche))
                    return false;
                old.m_Count = n.m_Count;
                old.m_Total = n.m_Total;
                old.m_Subject = n.m_Subject;
                Again(rows, at, old, n.m_Month);
                return true;
            }
            rows.Add(n);
            while (rows.Count > Max)
            {
                int leaves = rows.FindIndex(0, rows.Count - 1, r => r.Kind == SkiNewsKind.Record);
                if (leaves < 0)
                    leaves = rows.FindIndex(0, rows.Count - 1, r => r.Kind != SkiNewsKind.Star && r.Kind != SkiNewsKind.FirstRide && r.Kind != SkiNewsKind.SeasonResult);
                if (leaves < 0 && n.Kind == SkiNewsKind.Record)
                {
                    rows.RemoveAt(rows.Count - 1);   // a record drives out no star
                    return false;
                }
                rows.RemoveAt(Math.Max(0, leaves));
            }
            return true;
        }

        /// <summary>The result of the season whose card waits at the month <paramref name="now"/>, once. It stands in the last month of its dates.</summary>
        public static bool Result(List<SkiNews> rows, Entity area, int now, int firstMonth, int openMonth, int closeMonth, Func<int, bool> hadSkiers)
        {
            int season = SeasonReportRules.CardSeason(now, firstMonth, openMonth, closeMonth);
            return season >= 0 && hadSkiers(season) &&
                Put(rows, SkiNews.New(SkiNewsKind.SeasonResult, LastMonth(season, firstMonth, openMonth, closeMonth), area, season));   // SPARE-OK: a new entry
        }

        /// <summary>The month key in which the dates of a season end.</summary>
        public static int LastMonth(int season, int firstMonth, int openMonth, int closeMonth) => SeasonReportRules.FirstKey(season, firstMonth) +
            (SeasonReportRules.DatesInside(openMonth, closeMonth, firstMonth) ? SeasonReportRules.PlaceOf(closeMonth, firstMonth) : SeasonReportRules.Months - 1);

        /// <summary>The worst lift of an area without power in a closed month: one entry per season with its worst lift, a month counts once.</summary>
        public static bool Power(List<SkiNews> rows, Entity area, int month, int season, Entity lift, int hours)
        {
            if (hours < MinHours)
                return false;
            int at = Find(rows, SkiNewsKind.NoPower, area, season);
            if (at < 0)
            {
                SkiNews first = SkiNews.New(SkiNewsKind.NoPower, month, area, season, lift, hours, 1);   // SPARE-OK: a new entry
                first.m_Day = month;
                return Put(rows, first);
            }
            SkiNews row = rows[at];
            if (row.m_Day == month)
                return false;
            row.m_Day = month;
            row.m_Total++;
            if (hours > row.m_Count)
            {
                row.m_Count = hours;
                row.m_Subject = lift;
            }
            Again(rows, at, row, month);
            return true;
        }

        /// <summary>A Welcome Sign is bulldozed: its entries wait at one of its lifts (<paramref name="lift"/>, Null = none, they leave). The season results
        /// leave too: their guests and money were the sign's.</summary>
        public static bool AreaGone(List<SkiNews> rows, Entity sign, Entity lift)
        {
            bool any = rows.RemoveAll(r => r.m_Area.Equals(sign) && (r.Kind == SkiNewsKind.SeasonResult || lift.Equals(Entity.Null))) > 0;
            return MoveArea(rows, sign, lift) || any;
        }

        /// <summary>The entries of <paramref name="from"/> belong to <paramref name="to"/> now. One that is there already stays as it is.</summary>
        public static bool MoveArea(List<SkiNews> rows, Entity from, Entity to)
        {
            bool any = false;
            for (int i = rows.Count - 1; i >= 0; i--)
            {
                SkiNews r = rows[i];
                if (!r.m_Area.Equals(from))
                    continue;
                any = true;
                r.m_Area = to;
                if (Find(rows, r.Kind, to, r.m_Key) >= 0)
                    rows.RemoveAt(i);
                else
                    rows[i] = r;
            }
            return any;
        }

        /// <summary>Avalanche danger keeps <paramref name="trails"/> trails of an area closed on a ski day: one entry per season, a day counts once.</summary>
        public static bool Danger(List<SkiNews> rows, Entity area, int month, int season, int day, int trails)
        {
            int at = Find(rows, SkiNewsKind.Danger, area, season);
            if (trails <= 0 || (at >= 0 && rows[at].m_Day == day && trails <= rows[at].m_Total))
                return false;
            if (at < 0)
            {
                SkiNews first = SkiNews.New(SkiNewsKind.Danger, month, area, season, count: 1, total: trails);   // SPARE-OK: a new entry
                first.m_Day = day;
                return Put(rows, first);
            }
            SkiNews row = rows[at];
            bool another = row.m_Day != day;
            row.m_Total = Math.Max(row.m_Total, trails);
            row.m_Day = day;
            if (another)
            {
                row.m_Count++;
                Again(rows, at, row, month);
            }
            else
                rows[at] = row;
            return true;
        }

        /// <summary>The player closes a record's entry. The other kinds stay: a season's result would come back by itself.</summary>
        public static bool Close(List<SkiNews> rows, Entity area, int key)
        {
            int at = Find(rows, SkiNewsKind.Record, area, key);
            if (at < 0)
                return false;
            rows.RemoveAt(at);
            return true;
        }

        /// <summary>The player closed the hub after a look at the News page.</summary>
        public static bool MarkRead(List<SkiNews> rows)
        {
            bool any = false;
            for (int i = 0; i < rows.Count; i++)
            {
                SkiNews r = rows[i];
                if ((r.m_Flags & SkiNews.FlagNew) == 0)
                    continue;
                r.m_Flags &= unchecked((byte)~SkiNews.FlagNew);
                rows[i] = r;
                any = true;
            }
            return any;
        }

        /// <summary>Whole hours without power of a month (<paramref name="off"/> with those the player had the lift <paramref name="closed"/>).</summary>
        public static int HoursOff(int off, int closed) => (int)Math.Round(Math.Max(0, off - Math.Max(0, closed)) / HourFrames);

        private static void Again(List<SkiNews> rows, int at, SkiNews row, int month)
        {
            row.m_Month = month;
            row.m_Flags |= SkiNews.FlagNew;
            rows.RemoveAt(at);
            rows.Add(row);
        }

        private static int Find(List<SkiNews> rows, SkiNewsKind kind, Entity area, int key)
        {
            if (kind == SkiNewsKind.TrailsLost)
                return -1;
            for (int i = rows.Count - 1; i >= 0; i--)
                if (rows[i].Kind == kind && rows[i].m_Area.Equals(area) && rows[i].m_Key == key)
                    return i;
            return -1;
        }
    }
}
