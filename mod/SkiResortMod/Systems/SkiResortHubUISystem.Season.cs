// SkiResortHubUISystem, the season report's binding.
//   `seasonReport` (bindings.ts SeasonReportArea): per ski area with a month on record the season the hub names first, its result, the
//            findings of the last season that is over (SeasonReportRules) and the watched lift hours by month (SkiSeasonMonth). The money and
//            the guests come from the same rows as `history`, so both show one number. Panel binding, no Demand: built only while observed,
//            at most every SeasonRefreshS seconds.
// One shape per TypeBegin: every element writes every field ("one-shape crash", PIPELINE).

using System;
using System.Collections.Generic;
using Colossal.UI.Binding;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortHubUISystem
    {
        private const float SeasonRefreshS = 5f;
        /// <summary>History bits that make a month no whole measured one (HistoryFlags; the month in progress too).</summary>
        private const int SeasonUnknownFlags = HistoryFlags.Gap | HistoryFlags.Partial | HistoryFlags.Short | HistoryFlags.SnapshotMissing | HistoryFlagCurrent;

        private RawValueBinding m_SeasonBinding;
        private SkiSeasonReportSystem m_SeasonReport;
        private bool m_SeasonWasActive;
        private float m_SeasonNextPush;

        private readonly List<SeasonMoneyMonth> m_SeasonMonths = new List<SeasonMoneyMonth>(64);
        private readonly List<SkiSeasonMonthRow> m_SeasonWatch = new List<SkiSeasonMonthRow>(36);
        private readonly List<SeasonLift> m_SeasonLifts = new List<SeasonLift>(16);
        private readonly List<Entity> m_SeasonBases = new List<Entity>(16);
        private readonly List<SeasonFinding> m_SeasonFindings = new List<SeasonFinding>(8);

        private void PushSeason()
        {
            bool active = m_SeasonBinding.active;
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (active && (!m_SeasonWasActive || now >= m_SeasonNextPush))
            {
                m_SeasonNextPush = now + SeasonRefreshS;
                m_SeasonBinding.Update();
            }
            m_SeasonWasActive = active;
        }

        private void WriteSeasonReport(IJsonWriter writer)
        {
            CollectHistory();
            m_SeasonReport ??= World.GetExistingSystemManaged<SkiSeasonReportSystem>();
            int firstMonth = SkiClimateCalendar.SeasonFirstMonth(m_ClimateSystem, m_PrefabSystem);
            writer.ArrayBegin((uint)m_HistoryRowCount);
            for (int i = 0; i < m_HistoryRowCount; i++)
                WriteSeasonArea(writer, m_HistoryRows[i], firstMonth);
            writer.ArrayEnd();
        }

        private void WriteSeasonArea(IJsonWriter writer, HistoryRow row, int firstMonth)
        {
            SeasonWindow dates = m_Seasons.SavedOf(row.Sign);
            int open = SeasonWindowRules.OpenMonth(dates), close = SeasonWindowRules.CloseMonth(dates);
            int nowKey = row.FirstKey + row.Count - 1;   // the month in progress ends the row
            int over = SeasonReportRules.LastOver(nowKey, firstMonth, open, close);
            int season = SeasonReportRules.Shown(nowKey, firstMonth, open, close, row.FirstKey);
            CollectSeasonMonths(row, SeasonReportRules.FirstKey(season, firstMonth), out int months, out long net);
            m_SeasonFindings.Clear();
            m_SeasonWatch.Clear();
            m_SeasonBases.Clear();
            if (m_SeasonReport != null)
            {
                m_SeasonReport.CopyMonths(row.Sign, m_SeasonWatch);
                m_SeasonReport.CopyLifts(row.Sign, m_SeasonLifts, m_SeasonBases);
                SeasonReportRules.Findings(over, firstMonth, open, close, m_SeasonMonths, m_SeasonWatch, m_SeasonReport.IdleDepotCost(row.Sign), m_SeasonLifts,
                                           SkiMoneyRules.MonthFrames(m_Time.daysPerYear), m_SeasonFindings);
            }

            writer.TypeBegin("SkiResortMod.SeasonReportArea");
            writer.PropertyName("sign");
            UnityWriters.Write(writer, row.Sign);
            writer.PropertyName("season");
            writer.Write(season);
            writer.PropertyName("over");
            writer.Write(over);
            writer.PropertyName("months");
            writer.Write(months);
            writer.PropertyName("net");
            writer.Write((int)Math.Max(int.MinValue, Math.Min(int.MaxValue, net)));
            writer.PropertyName("findings");
            writer.ArrayBegin((uint)m_SeasonFindings.Count);
            foreach (SeasonFinding f in m_SeasonFindings)
            {
                writer.TypeBegin("SkiResortMod.SeasonFinding");
                writer.PropertyName("kind");
                writer.Write((int)f.Kind);
                writer.PropertyName("monthMask");
                writer.Write(f.MonthMask);
                writer.PropertyName("month");
                writer.Write(f.Month);
                writer.PropertyName("guests");
                writer.Write(f.Guests);
                writer.PropertyName("cost");
                writer.Write((int)Math.Min(int.MaxValue, f.Cost));
                writer.PropertyName("worth");
                writer.Write((int)Math.Min(int.MaxValue, f.Worth));
                writer.PropertyName("lift");
                UnityWriters.Write(writer, f.Lift >= 0 && f.Lift < m_SeasonBases.Count ? m_SeasonBases[f.Lift] : Entity.Null);
                writer.TypeEnd();
            }
            writer.ArrayEnd();
            writer.PropertyName("watch");
            writer.ArrayBegin((uint)m_SeasonWatch.Count);
            foreach (SkiSeasonMonthRow m in m_SeasonWatch)
            {
                writer.TypeBegin("SkiResortMod.SeasonWatchMonth");
                writer.PropertyName("key");
                writer.Write(m.Key);
                writer.PropertyName("dayMin");
                writer.Write(SeasonMinutes(m.Day));
                writer.PropertyName("snowMin");
                writer.Write(SeasonMinutes(m.Snow));
                writer.PropertyName("stormMin");
                writer.Write(SeasonMinutes(m.Storm));
                writer.TypeEnd();
            }
            writer.ArrayEnd();
            writer.TypeEnd();
        }

        private static int SeasonMinutes(int frames) => (int)Math.Round(frames * 1440.0 / SkiMoneyRules.TicksPerDay);

        /// <summary>The row's months for the rules, and the months and the result of the shown season (HubRules.NetMonth's sum: an unknown part
        /// reads 0, the month in progress counts).</summary>
        private void CollectSeasonMonths(HistoryRow row, int firstKey, out int months, out long net)
        {
            m_SeasonMonths.Clear();
            months = 0;
            net = 0;
            List<int>[] s = row.Series;
            for (int i = 0; i < row.Count; i++)
            {
                int key = row.FirstKey + i, flags = s[HsFlags][i];
                if ((flags & HistoryFlags.Gap) != 0)
                    continue;
                long income = (long)Part(s, HsTicketIncome, i) + Part(s, HsLodgeIncome, i) + Part(s, HsPassIncome, i) + Part(s, HsLessonIncome, i);
                long costs = (long)Part(s, HsLiftCost, i) + Part(s, HsRunCost, i) + Part(s, HsBuildingsCost, i) + Part(s, HsWagesCost, i);
                m_SeasonMonths.Add(new SeasonMoneyMonth
                {
                    Key = key, Guests = Part(s, HsTourists, i) + Part(s, HsResidents, i), Income = income, Costs = costs,
                    Known = (flags & SeasonUnknownFlags) == 0 && s[HsBuildingsCost][i] >= 0 && s[HsWagesCost][i] >= 0,
                });
                if (key < firstKey || key >= firstKey + SeasonReportRules.Months)
                    continue;
                months++;
                net += income - costs;
            }
        }

        private static int Part(List<int>[] series, int column, int i) => Math.Max(0, series[column][i]);
    }
}
