// What the season report needs and nothing else stored: the hours a ski area and each lift could not run, the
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
        /// <summary>Months kept on a lift; on a Welcome Sign SeasonReportRules.AreaMonths.</summary>
        private const int LiftMonths = 24;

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
        private SkiOperationsSystem m_Operations;

        private bool m_Armed, m_Disabled, m_FrameKnown;
        private uint m_LastFrame;
        private ErrorLatch m_Error;
        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        private struct AreaNow
        {
            public bool InHours, NoTrail;
            public double FullWeight;   // DaylightRules.FullWeight while it is full, else 0
            public SkiDayLimit FullBy;
            public int Lifts, StormHeld, Off, Closed, Rides;   // Closed = of Off, by the player
            public int GroomDue, Groomed;   // of the night that just ended, once
        }

        private readonly List<Entity> m_Signs = new List<Entity>(8);
        private readonly Dictionary<Entity, AreaNow> m_Areas = new Dictionary<Entity, AreaNow>();
        private readonly List<SkiLiftChargeSystem.LiftSeasonRow> m_Lifts = new List<SkiLiftChargeSystem.LiftSeasonRow>(32);
        private readonly List<SeasonLift> m_LiftPool = new List<SeasonLift>(32);   // CopyLifts' rows, used again
        private readonly Dictionary<Entity, int> m_Rides = new Dictionary<Entity, int>();   // boarded since the last pass, by base station
        private readonly Dictionary<Entity, int> m_RodeOn = new Dictionary<Entity, int>();   // came on their seat from the lift below a mid station
        private readonly Dictionary<Entity, int> m_BusGuests = new Dictionary<Entity, int>();   // the Ski Bus brought them since the last pass, by Welcome Sign
        private readonly Dictionary<Entity, int> m_NightSeen = new Dictionary<Entity, int>();   // the last night that counted, by Welcome Sign
        private readonly HashSet<Entity> m_Avalanche = new HashSet<Entity>();   // the areas with a trail shut for avalanches now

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
            m_Operations = World.GetOrCreateSystemManaged<SkiOperationsSystem>();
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
            m_RodeOn.Clear();
            m_BusGuests.Clear();
            m_NightSeen.Clear();
            m_Armed = mode == GameMode.Game;
            if (m_Armed)
                SkiLog.Armed("Season report", $"Season report: ARMED (lift hours, hours without a trail, storm hours, hours without a lift, riders, full billing, guests by Ski Bus, groomed trails and avalanche closures per month, saved on the " +
                             $"Welcome Sign for {SeasonReportRules.AreaMonths} months and on a lift for {LiftMonths}; a pass every {PassFrames} frames)");
        }

        /// <summary>SkiRiderSystem.BoardFrom: riders who boarded from the line at this base station.</summary>
        internal void NoteRides(Entity baseStation, int count)
        {
            if (!m_Armed || m_Disabled || count <= 0)
                return;
            m_Rides.TryGetValue(baseStation, out int n);
            m_Rides[baseStation] = n + count;
        }

        /// <summary>SkiRiderSystem.CrossSeam: riders who went on with this lift on their seats. The lift had riders, the area no more rides.</summary>
        internal void NoteRodeOn(Entity baseStation, int count)
        {
            if (!m_Armed || m_Disabled || count <= 0)
                return;
            m_RodeOn.TryGetValue(baseStation, out int n);
            m_RodeOn[baseStation] = n + count;
        }

        /// <summary>SkiDaySystem's pass: guests of this area who came by Ski Bus.</summary>
        internal void NoteBusGuests(Entity sign, int count)
        {
            if (!m_Armed || m_Disabled || count <= 0)
                return;
            m_BusGuests.TryGetValue(sign, out int n);
            m_BusGuests[sign] = n + count;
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
                m_RodeOn.Clear();
                m_BusGuests.Clear();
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
            double hour = SkiResortDayRules.HourOf(m_Time.normalizedTime), dayClose = m_Daylight.DayClose;
            Daylight today = m_Daylight.Today;
            SkiHazardSystem.ShutAreas(m_Avalanche, !SkiResortDayRules.InLiftHours(hour, false, dayClose));
            foreach (Entity sign in m_Signs)
            {
                if (!EntityManager.LiveObject(sign))
                    continue;
                m_SkiDays.TryNightRunOpen(sign, out bool night);
                bool scored = m_Attractiveness.TryGetAreaScore(sign, out SkiResortAttractivenessSystem.AreaScoreView v) && !v.WriteHeld;
                double weight = m_SkiDays.IsFull(sign, out SkiDayLimit limit) ? DaylightRules.FullWeight(hour, night, today) : 0.0;
                int due = 0, groomed = 0;
                if (m_Season.IsOpen(sign) && m_Operations.TryNightEnd(sign, hour, out int ended, out int d, out int g) && (!m_NightSeen.TryGetValue(sign, out int seen) || seen != ended))
                {
                    m_NightSeen[sign] = ended;
                    due = d;
                    groomed = g;
                }
                m_Areas[sign] = new AreaNow
                {
                    GroomDue = due, Groomed = groomed,
                    InHours = scored && m_Season.IsOpen(sign) && SkiResortDayRules.InLiftHours(hour, night, dayClose),
                    NoTrail = scored && v.Result.SeasonRuns == 0,
                    FullWeight = weight, FullBy = weight > 0.0 ? limit : SkiDayLimit.None,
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
                bool closed = lift.PlayerClosed, storm = !closed && SkiHazardSystem.StormHeld(lift.Base), off = closed || (!storm && lift.NoPower);
                // A ruin stands too, but its own months count it as closed: "no power" would send the player to a power line.
                m_Rides.TryGetValue(lift.Base, out int rides);
                m_RodeOn.TryGetValue(lift.Base, out int rodeOn);
                int trails = 0, open = 0;
                if (a.InHours && !a.NoTrail)
                    m_Carriers?.TrailCountAtTop(lift.Top, out trails, out open);
                a.Lifts++;
                a.StormHeld += storm ? 1 : 0;
                a.Off += off ? 1 : 0;
                a.Closed += closed ? 1 : 0;
                a.Rides += rides;
                m_Areas[lift.Sign] = a;
                int day = a.InHours ? passed : 0;
                Add(lift.Base, LiftMonths, lift.Sign, new SkiSeasonMonthRow
                {
                    Key = key, Day = day, Snow = trails > 0 && open == 0 ? passed : 0, Storm = storm ? day : 0, Off = off ? day : 0, Closed = closed || lift.Ruin ? day : 0, Full = lift.Full ? passed : 0, Rides = rides + rodeOn,
                });
            }
        }

        private void Store(int key, int passed)
        {
            foreach (KeyValuePair<Entity, AreaNow> kv in m_Areas)
            {
                AreaNow a = kv.Value;
                int day = a.InHours ? passed : 0;
                SkiSeasonMonthRow row = SeasonReportRules.AreaHours(day, a.NoTrail, a.Lifts, a.StormHeld, a.Off, a.Closed);
                row.Key = key;
                row.Full = (int)Math.Round(day * a.FullWeight);
                row.FullBy = a.FullBy;
                row.Rides = a.Rides;
                row.GroomDue = a.GroomDue;
                row.Groomed = a.Groomed;
                row.Avalanche = a.InHours && m_Avalanche.Contains(kv.Key);
                m_BusGuests.TryGetValue(kv.Key, out row.BusGuests);
                Add(kv.Key, SeasonReportRules.AreaMonths, Entity.Null, row);
            }
        }

        private void Add(Entity owner, int keep, Entity area, in SkiSeasonMonthRow add)
        {
            int key = add.Key;
            if (add.Day == 0 && add.Full == 0 && add.Rides == 0 && add.GroomDue == 0 && add.BusGuests == 0)
                return;
            if (!EntityManager.HasBuffer<SkiSeasonMonth>(owner))
                EntityManager.AddBuffer<SkiSeasonMonth>(owner);   // perf-sync-ok: once per owner and city
            DynamicBuffer<SkiSeasonMonth> rows = EntityManager.GetBuffer<SkiSeasonMonth>(owner);
            while (rows.Length > 0 && rows[rows.Length - 1].m_MonthKey > key)
                rows.RemoveAt(rows.Length - 1);   // the calendar went back (a tool): those months come again
            int at = rows.Length - 1;
            while (at >= 0 && rows[at].m_MonthKey == key && rows[at].m_Area != area)
                at--;   // a lift that changed its area this month has a row for each
            if (at < 0 || rows[at].m_MonthKey != key)
            {
                rows.Add(SkiSeasonMonth.New(key, area));   // SPARE-OK: a new month
                at = rows.Length - 1;
            }
            rows[at] = rows[at].Plus(add);
            if (rows.Length > keep)
                rows.RemoveRange(0, rows.Length - keep);
        }

        // ------------------------------------------------------------------------------------------------ the hub's reads

        /// <summary>The watched months of a Welcome Sign (<paramref name="area"/> Null), or of a base station while its lift belonged to
        /// <paramref name="area"/>, oldest first, of its newest <paramref name="newest"/> rows. Clears <paramref name="into"/>.</summary>
        internal void CopyMonths(Entity owner, Entity area, List<SkiSeasonMonthRow> into, int newest = int.MaxValue)
        {
            into.Clear();
            if (owner == Entity.Null || !EntityManager.HasBuffer<SkiSeasonMonth>(owner))
                return;
            DynamicBuffer<SkiSeasonMonth> rows = EntityManager.GetBuffer<SkiSeasonMonth>(owner, isReadOnly: true);
            for (int i = Math.Max(0, rows.Length - newest); i < rows.Length; i++)
            {
                SkiSeasonMonth m = rows[i];
                if (m.m_Area != area)
                    continue;
                into.Add(new SkiSeasonMonthRow
                {
                    Key = m.m_MonthKey, Day = m.m_DayFrames, Snow = m.m_SnowFrames, Storm = m.m_StormFrames, Off = m.m_OffFrames, Closed = m.m_ClosedFrames, Full = m.m_FullFrames,
                    Rides = m.m_Rides, FullBy = m.FullBy,
                    GroomDue = m.GroomKnown ? m.m_GroomDue : 0, Groomed = m.GroomKnown ? m.m_Groomed : 0, BusGuests = m.BusGuests, Avalanche = m.Avalanche,
                });
            }
        }

        /// <summary>The area's lifts for the findings; SeasonLift.Id = the place in <paramref name="bases"/>. The rows belong to this system:
        /// they hold until the next call.</summary>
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
                if (into.Count == m_LiftPool.Count)
                    m_LiftPool.Add(new SeasonLift());
                SeasonLift lift = m_LiftPool[into.Count];
                lift.Id = bases.Count;
                lift.FullPerMonth = row.FullPerMonth;
                lift.GunsHelp = !row.PlayerClosed && !row.NoPower && GunsHelp(row.Top);
                CopyMonths(row.Base, sign, lift.Months);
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
    }
}
