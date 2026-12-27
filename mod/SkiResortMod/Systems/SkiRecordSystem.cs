// The book of records of each ski area, and of the city for the avalanches outside the ski areas (SkiRecord, saved; SkiRecordRules: what beats what).
// It measures nothing itself:
//   Pass   GameSimulation, every PassFrames: the counters of the day ledger (SkiResortDaySystem) and today's ski days; when the stored months moved,
//          and once after a load, those too. So a city from before the records starts with what its months hold.
//   Note   a slide on a trail (SkiHazardSystem) and one outside the ski areas (SkiMapSlideSystem) report themselves. A blast that starts a real
//          one counts only for its own kind; the small snow that morning control clears is no record. SlideTreeSystem reports the broken trees.
//   Area   a bulldozed Welcome Sign leaves its book at one of its lifts, and the next new sign with that lift takes it (as SkiNewsSystem).
//   News   at 05:00 the city's best broken record of the day that is over is one line. Today's record event and the season card read the same book.

using System;
using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Game;
using Game.City;
using Game.Prefabs;
using Game.Simulation;
using SkiResortMod.Settings;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRecordSystem : GameSystemBase
    {
        private const int PassFrames = 512;

        internal static SkiRecordSystem Current { get; private set; }

        private TimeSystem m_Time;
        private CitySystem m_City;
        private ClimateSystem m_Climate;
        private PrefabSystem m_Prefabs;
        private SkiGuestCounterSystem m_Counter;
        private SkiResortHistorySystem m_History;
        private SkiSeasonReportSystem m_SeasonReport;
        private SkiDaySystem m_SkiDays;
        private SkiResortDaySystem m_Ledger;

        private bool m_Armed, m_Disabled;
        private int m_Day;   // the ski day of the last pass (DayNow), int.MinValue = none since the load
        private ErrorLatch m_Error;
        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        private readonly List<SkiRecord> m_Rows = new List<SkiRecord>(16), m_Other = new List<SkiRecord>(16);
        private readonly List<Entity> m_Signs = new List<Entity>(8);
        private readonly List<StarMonth> m_Stored = new List<StarMonth>(64);
        private readonly List<SkiSeasonMonthRow> m_Watched = new List<SkiSeasonMonthRow>(64);
        private readonly List<RecordMonth> m_Months = new List<RecordMonth>(64);
        private readonly List<(Entity Sign, SkiRecord Row)> m_Broken = new List<(Entity, SkiRecord)>(8);
        private readonly Dictionary<Entity, int> m_HistorySeen = new Dictionary<Entity, int>();
        private readonly Dictionary<Entity, (int Month, int Best)> m_BestBefore = new Dictionary<Entity, (int, int)>();   // the busiest day before the one of Month
        private readonly Dictionary<Entity, (int Day, int Count)> m_Slides = new Dictionary<Entity, (int, int)>();

        /// <summary>Moves with every change of a book and at every load.</summary>
        internal int Revision { get; private set; }

        public override int GetUpdateInterval(SystemUpdatePhase phase) => PassFrames;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            m_City = World.GetOrCreateSystemManaged<CitySystem>();
            m_Climate = World.GetOrCreateSystemManaged<ClimateSystem>();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Counter = World.GetOrCreateSystemManaged<SkiGuestCounterSystem>();
            m_History = World.GetOrCreateSystemManaged<SkiResortHistorySystem>();
            m_SeasonReport = World.GetOrCreateSystemManaged<SkiSeasonReportSystem>();
            m_SkiDays = World.GetOrCreateSystemManaged<SkiDaySystem>();
            m_Ledger = World.GetOrCreateSystemManaged<SkiResortDaySystem>();
            Current = this;
            Mod.Log.Info($"{nameof(SkiRecordSystem)} created (the records of each ski area)");
        }

        protected override void OnDestroy()
        {
            if (ReferenceEquals(Current, this))
                Current = null;
            base.OnDestroy();
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            m_Armed = false;
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Armed = mode == GameMode.Game;
            m_Disabled = false;
            m_Day = int.MinValue;
            m_HistorySeen.Clear();
            m_BestBefore.Clear();
            m_Slides.Clear();
            Revision++;
        }

        // ---- Read side

        /// <summary>False: no avalanche can injure anybody here (options, or the city's Natural disasters). The months without an injury then neither count nor show.</summary>
        internal static bool CanInjure => HazardWorldRules.CanInjure(SkiResortSettings.MountainHazardsOn, SkiResortSettings.AvalanchesOn, SkiResortSettings.AvalancheInjuriesOn,
                                                                     SkiHazardSystem.Current != null && SkiHazardSystem.Current.NaturalDisastersOn);

        /// <summary>The owner of the records outside the ski areas.</summary>
        internal Entity City => m_City.City;

        /// <summary>The records of a ski area or of the city. False = no book yet.</summary>
        internal bool Copy(Entity owner, List<SkiRecord> into)
        {
            into.Clear();
            if (!m_Armed || owner == Entity.Null || !EntityManager.HasBuffer<SkiRecord>(owner))
                return false;
            DynamicBuffer<SkiRecord> rows = EntityManager.GetBuffer<SkiRecord>(owner, isReadOnly: true);
            for (int i = 0; i < rows.Length; i++)
                into.Add(rows[i]);
            return true;
        }

        /// <summary>The skiers that make today (its month <paramref name="month"/>) the area's busiest day on record. False: it has none from before
        /// today, or this is the first season of its book.</summary>
        internal bool BusiestBar(Entity sign, int month, out int bar)
        {
            bar = int.MaxValue;
            if (!Copy(sign, m_Other))
                return false;
            int at = SkiRecordRules.Find(m_Other, SkiRecordKind.BusiestDay);
            if (at < 0 || !SkiRecordRules.PastFirstSeason(m_Other[at], month, FirstMonth))
                return false;
            int best = m_Other[at].m_Value;
            if (m_Other[at].m_Month == month)
            {
                if (!m_BestBefore.TryGetValue(sign, out (int Month, int Best) before) || before.Month != month)
                    return false;
                best = before.Best;
            }
            bar = SkiRecordRules.Bar(SkiRecordKind.BusiestDay, best);
            return true;
        }

        // ---- Events

        /// <summary>A slide came down on a trail of this ski area. <paramref name="price"/>: the build price of the <paramref name="lost"/> buildings.</summary>
        internal void NoteSlide(Entity sign, Entity trail, in SkiTrailSlide s, int lost, int price, int hurt) =>
            Slide(sign, trail, s.m_Size, s.LengthM, s.HalfWidthM, lost, price, hurt);

        /// <summary>The patrol or a cannon started this slide.</summary>
        internal void NoteBlast(Entity sign, Entity trail, in SkiTrailSlide s) => Raise(sign, SkiRecordKind.BlastedAvalanche, s.m_Size, (int)Math.Round(s.LengthM), trail,
            AvalancheLookRules.VolumeM3(s.m_Size, s.LengthM, s.HalfWidthM));

        /// <summary>The front of a slide on a trail (<paramref name="owner"/> = the sign) or outside the ski areas (the city) has passed all its trees.</summary>
        internal void NoteTrees(Entity owner, Entity trail, int trees) => Raise(owner, SkiRecordKind.TreesLost, trees, 0, trail, 0);

        private void Raise(Entity owner, SkiRecordKind kind, int value, int extra, Entity subject, int volumeM3)
        {
            if (!m_Armed || m_Disabled || owner == Entity.Null || !EntityManager.Live(owner))
                return;
            try
            {
                Copy(owner, m_Rows);
                if (SkiRecordRules.Raise(m_Rows, kind, MonthNow, FirstMonth, value, extra, subject, volumeM3))
                    Store(owner);
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        /// <summary>A slide outside the ski areas is down. <paramref name="place"/>: what it hit, Null = no building.</summary>
        internal void NoteMapSlide(Entity place, int size, float lengthM, float halfM, int lost) => Slide(m_City.City, place, size, lengthM, halfM, lost, 0, 0);

        private void Slide(Entity owner, Entity subject, int size, float lengthM, float halfM, int lost, int price, int hurt)
        {
            if (!m_Armed || m_Disabled || owner == Entity.Null)
                return;
            try
            {
                Copy(owner, m_Rows);
                int day = DayNow, month = MonthNow, first = FirstMonth;   // the ski day counts the slides, the calendar dates them
                int length = (int)Math.Round(lengthM), volume = AvalancheLookRules.VolumeM3((byte)size, lengthM, halfM);
                int count = (m_Slides.TryGetValue(owner, out (int Day, int Count) today) && today.Day == day ? today.Count : 0) + 1;
                m_Slides[owner] = (day, count);
                bool changed = SkiRecordRules.Raise(m_Rows, SkiRecordKind.Avalanche, month, first, size, length, subject, volume);
                changed |= SkiRecordRules.Raise(m_Rows, SkiRecordKind.AvalanchesDay, month, first, count);
                changed |= SkiRecordRules.Raise(m_Rows, SkiRecordKind.BuildingsLost, month, first, lost, 0, subject);
                if (owner != m_City.City)   // outside the ski areas nobody counts the injured, and a house has no build price
                {
                    changed |= SkiRecordRules.Raise(m_Rows, SkiRecordKind.AvalancheCost, month, first, price, 0, subject);
                    if (CanInjure && SkiRecordRules.CloseCall(size, lost, hurt))
                        changed |= SkiRecordRules.Raise(m_Rows, SkiRecordKind.CloseCall, month, first, size, length, subject, volume);
                }
                changed |= hurt > 0 && SkiRecordRules.Injured(m_Rows, MonthOf(day));
                if (changed)
                    Store(owner);
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        /// <summary>A Welcome Sign is being bulldozed. Main thread, also while paused, before its lifts belong to another one.</summary>
        internal void AreaGone(Entity sign, List<SkiLiftChargeSystem.LiftSeasonRow> lifts)
        {
            if (!m_Armed || m_Disabled || !Copy(sign, m_Rows))
                return;
            foreach (SkiLiftChargeSystem.LiftSeasonRow lift in lifts)
            {
                if (lift.Sign != sign || !EntityManager.LiveObject(lift.Base))
                    continue;
                if (Copy(lift.Base, m_Other))
                    SkiRecordRules.Join(m_Rows, m_Other, MonthOf(DayNow));
                Store(lift.Base);
                return;
            }
        }

        /// <summary>A sign without stars of its own: it takes the book that waits at its lifts.</summary>
        internal void AreaBuilt(Entity sign, List<SkiLiftChargeSystem.LiftSeasonRow> lifts)
        {
            if (!m_Armed || m_Disabled)
                return;
            foreach (SkiLiftChargeSystem.LiftSeasonRow lift in lifts)
            {
                if (lift.Sign != sign || !Copy(lift.Base, m_Other))
                    continue;
                Copy(sign, m_Rows);
                SkiRecordRules.Join(m_Rows, m_Other, MonthOf(DayNow));
                Store(sign);
                EntityManager.RemoveComponent<SkiRecord>(lift.Base);   // perf-sync-ok: once per new sign
                Mod.Log.Info($"Records [taken] ski area {SkiLog.Ent(sign)}: {m_Other.Count} record(s) of a Welcome Sign that is gone, from lift {SkiLog.Ent(lift.Base)}");
            }
        }

        // ---- The pass

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiRecordSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || m_Disabled || !m_Counter.IsArmed || !m_History.Settled)
                return;
            try
            {
                int day = DayNow, first = FirstMonth;
                bool over = m_Day != int.MinValue && day != m_Day;
                int paused = over && !CanInjure ? MonthOf(day) - MonthOf(m_Day) : 0;
                m_Broken.Clear();
                m_Ledger.CopyAreaSigns(m_Signs);
                foreach (Entity sign in m_Signs)
                {
                    if (!EntityManager.LiveObject(sign))
                        continue;
                    bool had = Copy(sign, m_Rows);
                    bool changed = Months(sign, first, !had);
                    int broken = over ? SkiRecordRules.News(m_Rows, MonthOf(m_Day), first) : -1;
                    if (broken >= 0)
                        m_Broken.Add((sign, m_Rows[broken]));   // before Today moves the row on
                    changed |= SkiRecordRules.Pause(m_Rows, paused);
                    changed |= Today(sign, MonthOf(day), first);
                    if (changed)
                        Store(sign);
                }
                if (m_Broken.Count > 0)
                    Tell(MonthOf(m_Day), first);
                m_Day = day;
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        /// <summary>The stored months, when they moved.</summary>
        private bool Months(Entity sign, int first, bool started)
        {
            int revision = m_History.Revision;
            if (m_HistorySeen.TryGetValue(sign, out int seen) && seen == revision)
                return false;
            m_HistorySeen[sign] = revision;
            ResortStarSystem.StoredMonths(EntityManager, sign, m_Stored);
            m_SeasonReport.CopyMonths(sign, Entity.Null, m_Watched);
            for (int i = 0; i < m_Watched.Count; i++)
                m_Watched[i] = SeasonReportRules.InService(m_Watched[i]);
            SkiRecordRules.Months(m_Stored, m_Watched, DayIsMonth, m_Months);
            if (!SkiRecordRules.FromMonths(m_Rows, m_Months, first, m_Counter.Ledger.MonthKey))
                return false;
            if (started)
                Mod.Log.Info($"Records [start] ski area {SkiLog.Ent(sign)}: {m_Rows.Count} record(s) from {m_Months.Count} stored month(s)");
            return true;
        }

        /// <summary>What the day has reached so far.</summary>
        private bool Today(Entity sign, int month, int first)
        {
            bool changed = false;
            if (DayIsMonth && m_SkiDays.IsArmed && m_SkiDays.MonthKey != SkiDayRules.NoMonth && m_SkiDays.TryGetArea(sign, out SkiDayAreaView view))
            {
                int at = SkiRecordRules.Find(m_Rows, SkiRecordKind.BusiestDay);
                SkiRecord old = at >= 0 ? m_Rows[at] : default;
                if (SkiRecordRules.Raise(m_Rows, SkiRecordKind.BusiestDay, m_SkiDays.MonthKey, first, view.ArrivedThisMonth))
                {
                    changed = true;
                    if (at >= 0 && old.m_Month != m_SkiDays.MonthKey)
                        m_BestBefore[sign] = (m_SkiDays.MonthKey, old.m_Value);
                }
            }
            if (m_Ledger.TryGetArea(sign, out SkiDayArea area))
            {
                changed |= SkiRecordRules.Raise(m_Rows, SkiRecordKind.Rides, month, first, area.Rides);
                if (area.LongestLine(out long lift, out int line, out _))
                    changed |= SkiRecordRules.Raise(m_Rows, SkiRecordKind.Line, month, first, line, 0, SkiResortDaySystem.EntityOf(lift));
                changed |= SkiRecordRules.Raise(m_Rows, SkiRecordKind.Vertical, month, first, (int)Math.Round(area.MostVerticalM), 0, SkiResortDaySystem.EntityOf(area.MostVerticalBy));
                changed |= SkiRecordRules.Raise(m_Rows, SkiRecordKind.Depth, month, first, area.SummitDepthCm);
                changed |= SkiRecordRules.Raise(m_Rows, SkiRecordKind.NewSnow, month, first, area.NewSnowCm);
            }
            return changed | SkiRecordRules.Watch(m_Rows, month);
        }

        /// <summary>The day that is over: the best of the broken records goes to the news. The others are not told.</summary>
        private void Tell(int month, int first)
        {
            (Entity sign, SkiRecord r) = m_Broken[SkiRecordRules.Best(m_Broken)];
            Copy(sign, m_Rows);
            int at = SkiRecordRules.Find(m_Rows, r.Kind);
            SkiRecord told = m_Rows[at];
            told.m_Told = SeasonReportRules.SeasonOfKey(month, first);
            m_Rows[at] = told;
            Store(sign);
            SkiNewsSystem.Current?.NoteRecord(sign, r, month, SkiRecordRules.NewsKey(r.Kind, month, first));
            Mod.Log.Info($"Records [{r.Kind}] ski area {SkiLog.Ent(sign)}, {SkiMoneyRules.YearOfKey(month)}-{SkiMoneyRules.MonthOfKey(month):00}: {r.m_Value}, before this season {r.m_Before}");
        }

        private void Store(Entity owner)
        {
            DynamicBuffer<SkiRecord> rows = EntityManager.HasBuffer<SkiRecord>(owner) ? EntityManager.GetBuffer<SkiRecord>(owner) : EntityManager.AddBuffer<SkiRecord>(owner);   // perf-sync-ok: once per ski area
            rows.Clear();
            foreach (SkiRecord r in m_Rows)
                rows.Add(r);
            Revision++;
        }

        private int CalendarDay => SkiDayRules.DayKey(m_Time.year, m_Time.normalizedDate, m_Time.daysPerYear);

        /// <summary>The ski day, from 05:00 to 05:00, as the day ledger counts it.</summary>
        private int DayNow => SkiDayRules.LearnDayKey(CalendarDay, m_Time.normalizedTime * 24.0);

        /// <summary>The month that the game shows. A slide of the hours after midnight has this date in the news too.</summary>
        private int MonthNow => MonthOf(CalendarDay);

        /// <summary>A month is one day. A mod can give the year more days: then a month's counts are no record of a day.</summary>
        private bool DayIsMonth => m_Time.daysPerYear == SeasonReportRules.Months;

        /// <summary>The month of a day: the day itself at the game's 12 days a year.</summary>
        private int MonthOf(int day) => SkiRecordRules.MonthOfDay(day, m_Time.daysPerYear);

        private int FirstMonth => SkiClimateCalendar.SeasonFirstMonth(m_Climate, m_Prefabs);

        private void Fail(Exception e)
        {
            m_Disabled = true;
            m_Error.Fail(nameof(SkiRecordSystem), " — the records of the ski areas stand still until the next game load. Please report this stack", e);
        }
    }
}
