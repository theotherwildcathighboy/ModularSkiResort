// Which news entries the hub keeps (SkiNews): the oldest first, at most Max. Events of the same thing join in one entry, which then stands at the
// end again and counts as new: a goal more of the season, a day more with trails closed for avalanche danger, a worse avalanche of the day.
// Pure: SaveBatch SL-NW.

using System;
using System.Collections.Generic;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    internal static class SkiNewsRules
    {
        /// <summary>The oldest entry leaves first: about four to seven years.</summary>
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
                rows.RemoveAt(0);
            return true;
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

        /// <summary>The player closed the hub.</summary>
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
