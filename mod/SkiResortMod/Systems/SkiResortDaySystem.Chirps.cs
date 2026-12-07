// The day ledger's H-D part (1.1 T321, docs/research/1.1/DESIGN-HUB-LIFE.md section 3.3): the two detectors that read the saved history
// (SeasonOpen, Record: the kinds T342 reserved) and the hand-over of every ledger event to the chirps (SkiChirpSystem.OfferFromLedger).
// The events go into the area's ring like the others, so the Today card shows them with chirps on or off. Nothing is saved.
//   SeasonOpen  at a pass in lift hours where the area is Patchy or Open (SkiResortStatsSystem live row): the area's history (saved months)
//               plus SkiDaySystem's last month and month in progress have no ski day this season (SkiChirpRules.SeasonOpenState). Checked
//               once per area and season in this load; a partial ledger day (a load after 05:15) is Unknown, so a reload the same day cannot
//               repeat it, and an Unknown history stays quiet.
//   Record      this month's ski days (= today's: one game day is one month) cross SkiChirpRules.RecordBar between two passes of a whole
//               ledger day. Once per area and day.

using System.Collections.Generic;
using Game.Prefabs;
using Game.Simulation;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortDaySystem
    {
        private SkiResortStatsSystem m_SeasonStats;
        private ClimateSystem m_SeasonClimate;
        private PrefabSystem m_SeasonPrefabs;
        private long m_SeasonDay = long.MinValue;
        private readonly HashSet<(Entity, int)> m_SeasonChecked = new HashSet<(Entity, int)>();
        private readonly HashSet<Entity> m_SeasonUnknownToday = new HashSet<Entity>(), m_RecordToday = new HashSet<Entity>();
        private readonly Dictionary<Entity, int> m_RecordPrev = new Dictionary<Entity, int>();
        private readonly List<SkiMonthSkiDays> m_MonthScratch = new List<SkiMonthSkiDays>(32);

        private void ResetSeasonWatch()
        {
            m_SeasonDay = long.MinValue;
            m_SeasonChecked.Clear();
            m_SeasonUnknownToday.Clear();
            m_RecordToday.Clear();
            m_RecordPrev.Clear();
        }

        /// <summary>Every ledger event also goes to the chirps (they apply the toggle and the rate rules). Never throws.</summary>
        private static void OfferChirp(Entity sign, SkiDayEventKind kind, long subject, int count = 0, long slide = 0L, int flag = 0) =>
            SkiChirpSystem.Current?.OfferFromLedger(sign, kind, subject, count, slide, flag);

        /// <summary>The SeasonOpen and Record detectors (each pass, after the lift and trail watches).</summary>
        private void WatchSeason(double hour, int minute)
        {
            if (m_SeasonStats == null)
            {
                m_SeasonStats = World.GetOrCreateSystemManaged<SkiResortStatsSystem>();
                m_SeasonClimate = World.GetOrCreateSystemManaged<ClimateSystem>();
                m_SeasonPrefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            }
            if (m_SeasonDay != m_DayStart)
            {
                m_SeasonDay = m_DayStart;
                m_SeasonUnknownToday.Clear();
                m_RecordToday.Clear();
                m_RecordPrev.Clear();
            }
            int thisKey = m_SkiDays.MonthKey;
            if (thisKey == SkiDayRules.NoMonth || !m_SkiDays.IsArmed)
                return;
            bool whole = !m_DaySinceLoad;
            int firstMonth = SkiClimateCalendar.SeasonFirstMonth(m_SeasonClimate, m_SeasonPrefabs);
            int season = SkiChirpRules.SeasonOfKey(thisKey, firstMonth);
            for (int i = 0; i < m_SeasonStats.ResortLiveCount; i++)
            {
                ResortLiveStats live = m_SeasonStats.GetResortLive(i);
                Entity sign = live.Sign;
                if (sign == Entity.Null || !m_Areas.TryGetValue(sign, out SkiDayArea area) || !m_SkiDays.TryGetArea(sign, out SkiDayAreaView view))
                    continue;
                bool history = false;
                // opening day
                bool open = live.Status == (int)ResortStatus.Partly || live.Status == (int)ResortStatus.Open;
                if (open && whole && !m_SeasonUnknownToday.Contains(sign) && !m_SeasonChecked.Contains((sign, season)))
                {
                    m_SkiDays.TryNightRunOpen(sign, out bool night);
                    if (SkiResortDayRules.InLiftHours(hour, night))
                    {
                        history = ReadMonths(sign);
                        SkiSeasonOpenState st = SkiChirpRules.SeasonOpenState(m_MonthScratch, thisKey, view.ArrivedThisMonth, view.ArrivedLastMonth,
                                                                               firstMonth, whole);
                        if (st == SkiSeasonOpenState.Unknown)
                            m_SeasonUnknownToday.Add(sign);
                        else
                        {
                            m_SeasonChecked.Add((sign, season));
                            if (st == SkiSeasonOpenState.NotYet)
                                AddEvent(sign, area, SkiDayEventKind.SeasonOpen, minute, KeyOf(sign));
                        }
                    }
                }
                // record day
                int now = view.ArrivedThisMonth;
                int prev = m_RecordPrev.TryGetValue(sign, out int p) ? p : -1;
                m_RecordPrev[sign] = now;
                if (whole && now >= SkiChirpRules.RecordMin && now > prev && !m_RecordToday.Contains(sign))
                {
                    if (!history)
                        ReadMonths(sign);
                    if (SkiChirpRules.RecordBar(m_MonthScratch, out int bar) && SkiChirpRules.RecordCrossed(prev, now, bar, whole))
                    {
                        m_RecordToday.Add(sign);
                        AddEvent(sign, area, SkiDayEventKind.Record, minute, KeyOf(sign));
                    }
                }
            }
        }

        /// <summary>The area's closed months (SkiResortHistoryMonth on its sign) into m_MonthScratch. Always true (the scratch is filled).</summary>
        private bool ReadMonths(Entity sign)
        {
            m_MonthScratch.Clear();
            if (!EntityManager.HasBuffer<SkiResortHistoryMonth>(sign))
                return true;
            DynamicBuffer<SkiResortHistoryMonth> months = EntityManager.GetBuffer<SkiResortHistoryMonth>(sign, true);
            for (int i = 0; i < months.Length; i++)
            {
                SkiResortHistoryMonth m = months[i];
                m_MonthScratch.Add(new SkiMonthSkiDays { Key = m.m_MonthKey, SkiDays = m.m_SkiDays, Gap = m.IsGap });
            }
            return true;
        }
    }
}
