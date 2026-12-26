// The hub's news: what happened and is over (SkiNews, saved on the city entity; SkiNewsRules: which entries join). Nothing here tells the player:
// no chirp, no sound. The hub shows the entries (SkiResortHubUISystem.News.cs) and counts the new ones.
//   Note...  the systems that already know an event call these: the stars, the season goals, the opening guide, the avalanches, the records, the closed notices.
//            They write at once, also while paused, so a save has them.
//   Area...  a bulldozed Welcome Sign leaves its entries at one of its lifts, and the next sign with that lift takes them (as ResortStarSystem).
//   Pass     GameSimulation, every PassFrames: avalanche danger that keeps trails closed in the lift hours; when a month closed, the lift of
//            each area that had no power for the longest time; then and after a load the result of a season whose dates are over.
//   Load     a city without the buffer gets the results of its last seasons from the stored months, all read, before its first entry.

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.City;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Unity.Collections;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiNewsSystem : GameSystemBase
    {
        private const int PassFrames = 512;

        internal static SkiNewsSystem Current { get; private set; }

        private TimeSystem m_Time;
        private CitySystem m_City;
        private ClimateSystem m_Climate;
        private PrefabSystem m_Prefabs;
        private SkiGuestCounterSystem m_Counter;
        private SkiResortHistorySystem m_History;
        private SkiSeasonReportSystem m_SeasonReport;
        private SkiSeasonSystem m_Seasons;
        private SkiResortAttractivenessSystem m_Attractiveness;
        private SkiLiftChargeSystem m_LiftCharge;
        private SkiDaySystem m_SkiDays;
        private SkiDaylightSystem m_Daylight;
        private SkiHazardSystem m_Hazard;
        private EntityQuery m_Records;   // the ski areas with stored months

        private bool m_Armed, m_Disabled;
        private int m_Month;   // the month of the last pass, SkiResortLedger.NoMonth = none since the load
        private ErrorLatch m_Error;
        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        private readonly List<SkiNews> m_Rows = new List<SkiNews>(SkiNewsRules.Max + 1);
        private readonly List<Entity> m_Signs = new List<Entity>(8);
        private readonly Dictionary<Entity, int> m_Danger = new Dictionary<Entity, int>();
        private readonly List<SkiLiftChargeSystem.LiftSeasonRow> m_Lifts = new List<SkiLiftChargeSystem.LiftSeasonRow>(32);
        private readonly List<SkiSeasonMonthRow> m_Months = new List<SkiSeasonMonthRow>(24);
        private readonly Dictionary<Entity, (Entity Lift, int Hours)> m_Longest = new Dictionary<Entity, (Entity, int)>();

        /// <summary>Moves with every change of the entries and at every load.</summary>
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
            m_Seasons = World.GetOrCreateSystemManaged<SkiSeasonSystem>();
            m_Attractiveness = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_LiftCharge = World.GetOrCreateSystemManaged<SkiLiftChargeSystem>();
            m_SkiDays = World.GetOrCreateSystemManaged<SkiDaySystem>();
            m_Daylight = World.GetOrCreateSystemManaged<SkiDaylightSystem>();
            m_Hazard = World.GetOrCreateSystemManaged<SkiHazardSystem>();
            m_Records = GetEntityQuery(ComponentType.ReadOnly<SkiResortHistoryMonth>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Game.Tools.Temp>());
            Current = this;
            Mod.Log.Info($"{nameof(SkiNewsSystem)} created (what happened, {SkiNewsRules.Max} entries for the hub)");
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
            m_Month = SkiResortLedger.NoMonth;
            Revision++;
        }

        // ---- Events of other systems

        internal void NoteStar(Entity sign, int star) => Note(SkiNews.New(SkiNewsKind.Star, Now, sign, star));   // SPARE-OK: a new entry

        internal void NoteGoals(Entity sign, int season, int reached) => Note(SkiNews.New(SkiNewsKind.Goals, Now, sign, season, count: reached, total: SeasonGoalRules.Slots));   // SPARE-OK: a new entry

        internal void NoteFirstRide(Entity baseStation) => Note(SkiNews.New(SkiNewsKind.FirstRide, Now, Entity.Null, 0, baseStation));   // SPARE-OK: a new entry

        /// <summary>The player closed a notice: the entry is not new, the player has just read it.</summary>
        internal void NoteBuildingsNeeded(int fromMonth) => Note(Read(SkiNews.New(SkiNewsKind.BuildingsNeeded, Now, Entity.Null, fromMonth)));   // SPARE-OK: a new entry

        internal void NoteTrailsLost(int trails) => Note(Read(SkiNews.New(SkiNewsKind.TrailsLost, Now, Entity.Null, 0, count: trails)));   // SPARE-OK: a new entry

        /// <summary>An avalanche that injured skiers or did damage beyond the trail it came down on.</summary>
        internal void NoteAvalanche(Entity sign, Entity trail, int hurt)
        {
            if (sign != Entity.Null)
                Note(SkiNews.New(SkiNewsKind.Avalanche, Now, sign, Today, trail, hurt));   // SPARE-OK: a new entry
        }

        /// <summary>The ski area broke a record on the day that is over (SkiRecordSystem, at most one a day in the city).</summary>
        internal void NoteRecord(Entity sign, in SkiRecord r, int month, int key) => Note(SkiNews.New(SkiNewsKind.Record, month, sign, key, r.m_Subject, r.m_Value, r.m_Extra));   // SPARE-OK: a new entry

        /// <summary>The player closes the entry of a record.</summary>
        internal void CloseRecord(Entity sign, int key)
        {
            if (m_Armed && !m_Disabled && Load() && SkiNewsRules.Close(m_Rows, sign, key))
                Store();
        }

        /// <summary>A Welcome Sign is being bulldozed. Main thread, also while paused, before its lifts belong to another one.</summary>
        internal void AreaGone(Entity sign, List<SkiLiftChargeSystem.LiftSeasonRow> lifts)
        {
            if (!m_Armed || m_Disabled || !Load())
                return;
            Entity keeps = Entity.Null;
            foreach (SkiLiftChargeSystem.LiftSeasonRow lift in lifts)
                if (keeps == Entity.Null && lift.Sign == sign && EntityManager.LiveObject(lift.Base))
                    keeps = lift.Base;
            if (SkiNewsRules.AreaGone(m_Rows, sign, keeps))
                Store();
        }

        /// <summary>A sign without stars of its own: it takes the entries that wait at its lifts.</summary>
        internal void AreaBuilt(Entity sign, List<SkiLiftChargeSystem.LiftSeasonRow> lifts)
        {
            if (!m_Armed || m_Disabled || !Load())
                return;
            bool changed = false;
            foreach (SkiLiftChargeSystem.LiftSeasonRow lift in lifts)
                if (lift.Sign == sign && lift.Base != Entity.Null)
                    changed |= SkiNewsRules.MoveArea(m_Rows, lift.Base, sign);
            if (changed)
                Store();
        }

        /// <summary>The player closed the hub after a look at the News page: no entry is new any more.</summary>
        internal void MarkRead()
        {
            if (!m_Armed || m_Disabled || !Load() || !SkiNewsRules.MarkRead(m_Rows))
                return;
            Store();
        }

        private static SkiNews Read(SkiNews n)
        {
            n.m_Flags = 0;
            return n;
        }

        private void Note(in SkiNews n)
        {
            if (!m_Armed || m_Disabled)
                return;
            try
            {
                if (!Load())
                    OldSeasons(Now);   // below it
                Put(n);
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        private void Put(in SkiNews n)
        {
            if (!SkiNewsRules.Put(m_Rows, n))
                return;
            Store();
            Mod.Log.Info($"News [{n.Kind}] {(n.m_Area == Entity.Null ? "city" : "ski area " + SkiLog.Ent(n.m_Area))}, {SkiMoneyRules.YearOfKey(n.m_Month)}-{SkiMoneyRules.MonthOfKey(n.m_Month):00}: " +
                         $"key {n.m_Key}, {n.m_Count} of {n.m_Total}{(n.m_Subject == Entity.Null ? "" : ", " + SkiLog.Ent(n.m_Subject))}; {m_Rows.Count} entries");
        }

        // ---- The saved rows

        /// <summary>The entries, the oldest first. False = the city has no buffer yet.</summary>
        internal bool Copy(List<SkiNews> into)
        {
            into.Clear();
            Entity city = m_City.City;
            if (!m_Armed || city == Entity.Null || !EntityManager.HasBuffer<SkiNews>(city))
                return false;
            DynamicBuffer<SkiNews> rows = EntityManager.GetBuffer<SkiNews>(city, isReadOnly: true);
            for (int i = 0; i < rows.Length; i++)
                into.Add(rows[i]);
            return true;
        }

        private bool Load() => Copy(m_Rows);

        private void Store()
        {
            Entity city = m_City.City;
            if (city == Entity.Null)
                return;
            DynamicBuffer<SkiNews> rows = EntityManager.HasBuffer<SkiNews>(city) ? EntityManager.GetBuffer<SkiNews>(city) : EntityManager.AddBuffer<SkiNews>(city);   // perf-sync-ok: once per city
            rows.Clear();
            foreach (SkiNews r in m_Rows)
                rows.Add(r);
            Revision++;
        }

        // ---- The pass

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiNewsSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || m_Disabled || m_City.City == Entity.Null)
                return;
            try
            {
                int month = m_Counter.IsArmed ? m_Counter.Ledger.MonthKey : SkiResortLedger.NoMonth;
                if (month == SkiResortLedger.NoMonth || !m_History.Settled || !m_Attractiveness.HasSnapshot)
                    return;
                m_Attractiveness.CopySigns(m_Signs);
                if (!Load())
                    OldSeasons(month);
                if (month != m_Month)
                {
                    if (m_Month != SkiResortLedger.NoMonth)
                        PowerCuts(m_Month);
                    Results(month);
                    m_Month = month;
                }
                Danger(month);
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        /// <summary>The month <paramref name="over"/> closed: the lift of each area that had no power for the longest time.</summary>
        private void PowerCuts(int over)
        {
            m_LiftCharge.CopyLiftSeason(m_Lifts);
            m_Longest.Clear();
            foreach (SkiLiftChargeSystem.LiftSeasonRow lift in m_Lifts)
            {
                if (lift.Sign == Entity.Null || !EntityManager.LiveObject(lift.Base))
                    continue;
                m_SeasonReport.CopyMonths(lift.Base, lift.Sign, m_Months);
                int hours = 0;
                foreach (SkiSeasonMonthRow m in m_Months)
                    if (m.Key == over)
                        hours = SkiNewsRules.HoursOff(m.Off, m.Closed);
                if (hours > 0 && (!m_Longest.TryGetValue(lift.Sign, out (Entity Lift, int Hours) most) || hours > most.Hours))
                    m_Longest[lift.Sign] = (lift.Base, hours);
            }
            int season = SeasonReportRules.SeasonOfKey(over, FirstMonth);
            bool changed = false;
            foreach (KeyValuePair<Entity, (Entity Lift, int Hours)> kv in m_Longest)
                if (SkiNewsRules.Power(m_Rows, kv.Key, over, season, kv.Value.Lift, kv.Value.Hours))
                {
                    changed = true;
                    Mod.Log.Info($"News [NoPower] ski area {SkiLog.Ent(kv.Key)}, {SkiMoneyRules.YearOfKey(over)}-{SkiMoneyRules.MonthOfKey(over):00}: lift {SkiLog.Ent(kv.Value.Lift)} for {kv.Value.Hours} h");
                }
            if (changed)
                Store();
        }

        /// <summary>The season whose card waits now, by the dates of now: a change of the dates cannot make one go missing.</summary>
        private void Results(int now)
        {
            int first = FirstMonth;
            bool changed = false;
            foreach (Entity sign in m_Signs)
            {
                SeasonWindow dates = m_Seasons.SavedOf(sign);
                if (!SkiNewsRules.Result(m_Rows, sign, now, first, SeasonWindowRules.OpenMonth(dates), SeasonWindowRules.CloseMonth(dates), s => HadSkiers(sign, s, first)))
                    continue;
                changed = true;
                Mod.Log.Info($"News [SeasonResult] ski area {SkiLog.Ent(sign)}, season {m_Rows[m_Rows.Count - 1].m_Key}");
            }
            if (changed)
                Store();
        }

        /// <summary>A save from before the news: the results of the last seasons, read. The city has its buffer from here on.</summary>
        private void OldSeasons(int now)
        {
            int first = FirstMonth, count = 0;
            using NativeArray<Entity> signs = m_Records.ToEntityArray(Allocator.Temp);   // perf-sync-ok: once per city
            for (int back = SkiNewsRules.OldSeasons - 1; back >= 0; back--)
                foreach (Entity sign in signs)
                {
                    SeasonWindow dates = m_Seasons.SavedOf(sign);
                    int open = SeasonWindowRules.OpenMonth(dates), close = SeasonWindowRules.CloseMonth(dates);
                    int season = SeasonReportRules.LastOver(now, first, open, close) - back;
                    if (!HadSkiers(sign, season, first))
                        continue;
                    if (SkiNewsRules.Put(m_Rows, Read(SkiNews.New(SkiNewsKind.SeasonResult, SkiNewsRules.LastMonth(season, first, open, close), sign, season))))   // SPARE-OK: a new entry
                        count++;
                }
            Store();
            Mod.Log.Info($"News [load] a city from before the news: {count} season result(s) from its stored months");
        }

        private void Danger(int month)
        {
            m_Hazard.CountDanger(m_Danger);
            if (m_Danger.Count == 0)
                return;
            double hour = SkiResortDayRules.HourOf(m_Time.normalizedTime), dayClose = m_Daylight.DayClose;
            bool changed = false;
            foreach (KeyValuePair<Entity, int> kv in m_Danger)
            {
                if (!m_Signs.Contains(kv.Key) || !m_Seasons.IsOpen(kv.Key))
                    continue;
                m_SkiDays.TryNightRunOpen(kv.Key, out bool night);
                if (SkiResortDayRules.InLiftHours(hour, night, dayClose))   // a closure at night keeps nobody from skiing
                    changed |= SkiNewsRules.Danger(m_Rows, kv.Key, month, SeasonReportRules.SeasonOfKey(month, FirstMonth), Today, kv.Value);
            }
            if (changed)
                Store();
        }

        private bool HadSkiers(Entity sign, int season, int firstMonth)
        {
            if (!EntityManager.HasBuffer<SkiResortHistoryMonth>(sign))
                return false;
            int from = SeasonReportRules.FirstKey(season, firstMonth);
            DynamicBuffer<SkiResortHistoryMonth> months = EntityManager.GetBuffer<SkiResortHistoryMonth>(sign, isReadOnly: true);
            for (int i = 0; i < months.Length; i++)
                if (months[i].m_MonthKey >= from && months[i].m_MonthKey < from + SeasonReportRules.Months && OpeningGuide.MonthHadSkiers(months[i].m_SkiDays, months[i].m_TicketsPaid, 0))
                    return true;
            return false;
        }

        private int Now => SkiMoneyRules.MonthKey(m_Time.year, m_Time.normalizedDate);

        /// <summary>The ski day, from 05:00 to 05:00.</summary>
        private int Today => SkiDayRules.LearnDayKey(SkiDayRules.DayKey(m_Time.year, m_Time.normalizedDate, m_Time.daysPerYear), m_Time.normalizedTime * 24.0);

        private int FirstMonth => SkiClimateCalendar.SeasonFirstMonth(m_Climate, m_Prefabs);

        private void Fail(Exception e)
        {
            m_Disabled = true;
            m_Error.Fail(nameof(SkiNewsSystem), " — the hub's news stand still until the next game load. Please report this stack", e);
        }
    }
}
