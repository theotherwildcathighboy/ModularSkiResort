// What the season report needs and nothing else stored: the hours a ski area and each lift could not run, a depot without a bus line, the
// riders of a lift. Saved per month (SkiSeasonMonth) on the Welcome Sign and on the lift's base station, the running month in place.
// A pass every 512 frames in GameSimulation (pause stops it, the Editor never arms it), main thread; the frames since the last pass count.
// The findings themselves are pure (SeasonReportRules); SkiResortHubUISystem.Season.cs asks for them and sends them.
// Engine notes: EngineNotes/SkiSeasonReportSystem.md

using System;
using System.Collections.Generic;
using Colossal.Entities;   // EntityManager.TryGetComponent
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Simulation;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiSeasonReportSystem : GameSystemBase
    {
        private const int PassFrames = 512;
        /// <summary>Months kept on a Welcome Sign and on a lift.</summary>
        private const int AreaMonths = 36, LiftMonths = 24;

        internal static SkiSeasonReportSystem Current { get; private set; }

        private SimulationSystem m_Simulation;
        private TimeSystem m_Time;
        private SkiGuestCounterSystem m_Counter;
        private SkiResortAttractivenessSystem m_Attractiveness;
        private SkiDaySystem m_SkiDays;
        private SkiSeasonSystem m_Season;
        private SkiDaylightSystem m_Daylight;
        private SkiLiftChargeSystem m_LiftCharge;
        private SkiCarrierSystem m_Carriers;

        private bool m_Armed, m_Disabled, m_FrameKnown;
        private uint m_LastFrame;
        private ErrorLatch m_Error;
        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        private struct AreaNow
        {
            public bool InHours, NoTrail, DepotIdle;
            public int Lifts, StormHeld, Rides;
        }

        private readonly List<Entity> m_Signs = new List<Entity>(8), m_Depots = new List<Entity>(4);
        private readonly Dictionary<Entity, AreaNow> m_Areas = new Dictionary<Entity, AreaNow>();
        private readonly List<SkiLiftChargeSystem.LiftSeasonRow> m_Lifts = new List<SkiLiftChargeSystem.LiftSeasonRow>(32);
        private readonly Dictionary<Entity, int> m_Rides = new Dictionary<Entity, int>();   // boarded since the last pass, by base station

        public override int GetUpdateInterval(SystemUpdatePhase phase) => PassFrames;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            m_Counter = World.GetOrCreateSystemManaged<SkiGuestCounterSystem>();
            m_Attractiveness = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_SkiDays = World.GetOrCreateSystemManaged<SkiDaySystem>();
            m_Season = World.GetOrCreateSystemManaged<SkiSeasonSystem>();
            m_Daylight = World.GetOrCreateSystemManaged<SkiDaylightSystem>();
            m_LiftCharge = World.GetOrCreateSystemManaged<SkiLiftChargeSystem>();
            Current = this;
            Mod.Log.Info($"{nameof(SkiSeasonReportSystem)} created (what kept a ski area and its lifts from running, per month)");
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
            m_Disabled = false;
            m_FrameKnown = false;
            m_Rides.Clear();
            m_Armed = mode == GameMode.Game;
            if (m_Armed)
                SkiLog.Armed("Season report", $"Season report: ARMED (lift hours, hours without a trail, storm hours, riders and full billing per month, saved on the " +
                             $"Welcome Sign for {AreaMonths} months and on a lift for {LiftMonths}; a pass every {PassFrames} frames)");
        }

        /// <summary>SkiRiderSystem.BoardFrom: riders who boarded from the line at this base station.</summary>
        internal void NoteRides(Entity baseStation, int count)
        {
            if (!m_Armed || m_Disabled || count <= 0)
                return;
            m_Rides.TryGetValue(baseStation, out int n);
            m_Rides[baseStation] = n + count;
        }

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiSeasonReportSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || m_Disabled)
                return;
            try
            {
                uint frame = m_Simulation.frameIndex;
                // a pass after a pause or a load counts at most two intervals
                int passed = m_FrameKnown ? (int)Math.Min(unchecked(frame - m_LastFrame), 2u * PassFrames) : 0;
                m_LastFrame = frame;
                m_FrameKnown = true;
                int key = m_Counter.IsArmed ? m_Counter.Ledger.MonthKey : SkiResortLedger.NoMonth;
                if (passed <= 0 || key == SkiResortLedger.NoMonth || !m_Attractiveness.HasSnapshot)
                    return;
                Areas();
                Lifts(key, passed);
                Store(key, passed);
                m_Rides.Clear();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Error.Fail(nameof(SkiSeasonReportSystem), " (the season report counts no more hours and riders until the next game load; the money and the guests " +
                                                            "in it are not affected). Please report this stack", e);
            }
        }

        private void Areas()
        {
            m_Areas.Clear();
            m_Attractiveness.CopySigns(m_Signs);
            double hour = SkiResortDayRules.HourOf(m_Time.normalizedTime), close = m_Daylight.DayClose;
            foreach (Entity sign in m_Signs)
            {
                if (!EntityManager.LiveObject(sign))
                    continue;
                m_SkiDays.TryNightRunOpen(sign, out bool night);
                bool scored = m_Attractiveness.TryGetAreaScore(sign, out SkiResortAttractivenessSystem.AreaScoreView v) && !v.WriteHeld;
                m_Areas[sign] = new AreaNow
                {
                    InHours = scored && m_Season.IsOpen(sign) && SkiResortDayRules.InLiftHours(hour, night, close),
                    NoTrail = scored && v.Result.SeasonRuns == 0,
                    DepotIdle = m_SkiDays.TryGetArea(sign, out SkiDayAreaView day) && day.DepotNoLine != Entity.Null && m_Attractiveness.CopyActiveDepots(sign, m_Depots) > 0,
                };
            }
        }

        private void Lifts(int key, int passed)
        {
            m_Carriers ??= World.GetExistingSystemManaged<SkiCarrierSystem>();
            m_LiftCharge.CopyLiftSeason(m_Lifts);
            foreach (SkiLiftChargeSystem.LiftSeasonRow lift in m_Lifts)
            {
                if (lift.Sign == Entity.Null || !EntityManager.LiveObject(lift.Base) || !m_Areas.TryGetValue(lift.Sign, out AreaNow a))
                    continue;
                bool storm = SkiHazardSystem.StormHeld(lift.Base);
                m_Rides.TryGetValue(lift.Base, out int rides);
                int trails = 0, open = 0;
                if (a.InHours && !a.NoTrail)
                    m_Carriers?.TrailCountAtTop(lift.Top, out trails, out open);
                a.Lifts++;
                a.StormHeld += storm ? 1 : 0;
                a.Rides += rides;
                m_Areas[lift.Sign] = a;
                int day = a.InHours ? passed : 0;
                Add(lift.Base, key, LiftMonths, day, trails > 0 && open == 0 ? passed : 0, storm ? day : 0, lift.Full ? passed : 0, 0, rides);
            }
        }

        private void Store(int key, int passed)
        {
            foreach (KeyValuePair<Entity, AreaNow> kv in m_Areas)
            {
                AreaNow a = kv.Value;
                int day = a.InHours ? passed : 0;
                int storm = a.NoTrail || a.Lifts == 0 ? 0 : (int)((long)day * a.StormHeld / a.Lifts);
                Add(kv.Key, key, AreaMonths, day, a.NoTrail ? day : 0, storm, 0, a.DepotIdle ? passed : 0, a.Rides);
            }
        }

        private void Add(Entity owner, int key, int keep, int day, int snow, int storm, int full, int depot, int rides)
        {
            if (day == 0 && full == 0 && depot == 0 && rides == 0)
                return;
            if (!EntityManager.HasBuffer<SkiSeasonMonth>(owner))
                EntityManager.AddBuffer<SkiSeasonMonth>(owner);   // perf-sync-ok: once per owner and city
            DynamicBuffer<SkiSeasonMonth> rows = EntityManager.GetBuffer<SkiSeasonMonth>(owner);
            while (rows.Length > 0 && rows[rows.Length - 1].m_MonthKey > key)
                rows.RemoveAt(rows.Length - 1);   // the calendar went back (a tool): those months come again
            if (rows.Length == 0 || rows[rows.Length - 1].m_MonthKey != key)
                rows.Add(SkiSeasonMonth.New(key));   // SPARE-OK: a new month
            int last = rows.Length - 1;
            rows[last] = rows[last].Plus(day, snow, storm, full, depot, rides);
            if (rows.Length > keep)
                rows.RemoveRange(0, rows.Length - keep);
        }

        // ------------------------------------------------------------------------------------------------ the hub's reads

        /// <summary>The watched months of a Welcome Sign or a base station, oldest first. Clears <paramref name="into"/>.</summary>
        internal void CopyMonths(Entity owner, List<SkiSeasonMonthRow> into)
        {
            into.Clear();
            if (owner == Entity.Null || !EntityManager.HasBuffer<SkiSeasonMonth>(owner))
                return;
            DynamicBuffer<SkiSeasonMonth> rows = EntityManager.GetBuffer<SkiSeasonMonth>(owner, isReadOnly: true);
            for (int i = 0; i < rows.Length; i++)
            {
                SkiSeasonMonth m = rows[i];
                into.Add(new SkiSeasonMonthRow
                {
                    Key = m.m_MonthKey, Day = m.m_DayFrames, Snow = m.m_SnowFrames, Storm = m.m_StormFrames, Full = m.m_FullFrames, Depot = m.m_DepotFrames, Rides = m.m_Rides,
                });
            }
        }

        /// <summary>The area's lifts for the findings; SeasonLift.Id = the place in <paramref name="bases"/>.</summary>
        internal void CopyLifts(Entity sign, List<SeasonLift> into, List<Entity> bases)
        {
            into.Clear();
            bases.Clear();
            m_Carriers ??= World.GetExistingSystemManaged<SkiCarrierSystem>();
            m_LiftCharge.CopyLiftSeason(m_Lifts);
            foreach (SkiLiftChargeSystem.LiftSeasonRow row in m_Lifts)
            {
                if (row.Sign != sign || bases.Contains(row.Base))
                    continue;
                var lift = new SeasonLift { Id = bases.Count, FullPerMonth = row.FullPerMonth, GunsHelp = !row.PlayerClosed && GunsHelp(row.Top) };
                CopyMonths(row.Base, lift.Months);
                bases.Add(row.Base);
                into.Add(lift);
            }
        }

        /// <summary>A groomed trail at this top station has no snow guns and the player has not closed it.</summary>
        private bool GunsHelp(Entity top)
        {
            if (m_Carriers == null)
                return false;
            foreach ((Entity run, bool painted, bool _) in m_Carriers.TrailsAtTop(top))
                if (!painted && EntityManager.TryGetComponent(run, out SkiTrail t) && t.m_Kind == TrailRules.TrailGroomed &&
                    (t.m_Flags & (TrailRules.FlagSnowmaking | TrailRules.FlagClosed)) == 0)
                    return true;
            return false;
        }

        /// <summary>The upkeep a month of the area's bus depots while no line serves a lodge, 0 when a line does or there is no depot.</summary>
        internal float IdleDepotCost(Entity sign)
        {
            if (!m_SkiDays.TryGetArea(sign, out SkiDayAreaView day) || day.DepotNoLine == Entity.Null)
                return 0f;
            return m_Attractiveness.CopyActiveDepots(sign, m_Depots) * (float)SkiCatalog.Depots[0].Upkeep;
        }
    }
}
