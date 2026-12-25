// The season of each ski area: when its closed trails may open, when its snow guns may run, and when the player's own season is over.
// It holds one SeasonWindow per Welcome Sign, and Entity.Null = trails without an area. The windows are computed when somebody asks, and
// again when the trails, the ground, the climate, the option or the player's months change, never per frame. Its own update only puts the
// player's new months in force after a while and drops saved months that equal the map's.
// Rules: SeasonWindowRules. Saved: SkiSeasonDates on the sign, written here only.
// Engine notes: EngineNotes/SkiSeasonSystem.md

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Prefabs;
using Game.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiSeasonSystem : GameSystemBase
    {
        private const string Tag = "Season";
        private const int UpdateFrames = 512;

        private struct Mountain
        {
            public double AreaM2, HeightTimesArea;
        }

        /// <summary>The player changed the months a moment ago: the ones that stay in force (-1 = automatic), and the last click.</summary>
        private struct PendingEdit
        {
            public int OpenMonth, CloseMonth;
            public uint Frame;
        }

        private TrailSystem m_Trails;
        private SkiRunOwnershipSystem m_Ownership;
        private SnowLineSystem m_SnowLine;
        private ClimateSystem m_Climate;
        private TimeSystem m_Time;
        private SimulationSystem m_Simulation;
        private PrefabSystem m_Prefabs;

        private readonly Dictionary<Entity, SeasonWindow> m_Windows = new Dictionary<Entity, SeasonWindow>();     // the dates in force
        private readonly Dictionary<Entity, SeasonWindow> m_Automatic = new Dictionary<Entity, SeasonWindow>();   // the map's own dates
        private readonly Dictionary<Entity, PassSeason> m_Passes = new Dictionary<Entity, PassSeason>();          // what the season passes read of them
        private readonly Dictionary<Entity, Mountain> m_Mountains = new Dictionary<Entity, Mountain>();
        private readonly Dictionary<Entity, PendingEdit> m_Edits = new Dictionary<Entity, PendingEdit>();         // not saved: a load applies the months
        private readonly HashSet<Entity> m_Equal = new HashSet<Entity>();   // saved months equal to the map's: the next update drops them

        // What the windows were computed from
        private bool m_Built, m_Gating;
        private int m_TrailVersion, m_Binds, m_TerrainKey;
        private Entity m_ClimateOf;
        private float m_BaseHeight, m_LapsePerM;
        // The date the last check ran at, and the climate's own answers for it
        private float m_Date;
        private int m_Year;
        private bool m_OpenToday, m_GunsToday;
        private float m_NightDate;             // SeasonWindowRules.NightDate, and the climate's two answers for it
        private bool m_OpenNight, m_GunsNight;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Ownership = World.GetOrCreateSystemManaged<SkiRunOwnershipSystem>();
            m_SnowLine = World.GetOrCreateSystemManaged<SnowLineSystem>();
            m_Climate = World.GetOrCreateSystemManaged<ClimateSystem>();
            m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            Mod.Log.Info($"{nameof(SkiSeasonSystem)} created (season dates per ski area)");
        }

        public override int GetUpdateInterval(SystemUpdatePhase phase) => UpdateFrames;

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiSeasonSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Edits.Count > 0)
                EndEdits();
            if (m_Equal.Count > 0)
                DropEqual();
        }

        /// <summary>The player's new months take effect once they have not changed for SeasonWindowRules.EditFrames.</summary>
        private void EndEdits()
        {
            m_Scratch.Clear();
            foreach (KeyValuePair<Entity, PendingEdit> kv in m_Edits)
                if (SeasonWindowRules.EditDone(kv.Value.Frame, m_Simulation.frameIndex))
                    m_Scratch.Add(kv.Key);
            for (int i = 0; i < m_Scratch.Count; i++)
            {
                m_Edits.Remove(m_Scratch[i]);
                m_Windows.Remove(m_Scratch[i]);
                m_Passes.Remove(m_Scratch[i]);
                Mod.Log.Info($"{Tag} [dates] ski area {SkiLog.Ent(m_Scratch[i])}: the new months are in force");
            }
        }

        /// <summary>Saved months that the map's have become equal to go, as at a click. Not before the heights and the climate are known: until
        /// then the map's months are a guess.</summary>
        private void DropEqual()
        {
            Check();
            if ((m_TerrainKey & 1) == 0 || m_ClimateOf == Entity.Null)
                return;
            foreach (Entity sign in m_Equal)
                if (EntityManager.LiveObject(sign) && TryOwn(sign, out int open, out int close) && SeasonWindowRules.SameMonths(AutomaticOf(sign), open, close))
                {
                    Drop(sign);
                    Mod.Log.Info($"{Tag} [dates] ski area {SkiLog.Ent(sign)}: the map's months are now {open + 1} to {close + 1}, as the player set them: automatic from here on");
                }
            m_Equal.Clear();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Edits.Clear();
            Forget();
        }

        /// <summary>The windows are computed again at the next question.</summary>
        internal void Forget()
        {
            m_Built = false;
            ClearWindows();
        }

        private void ClearWindows()
        {
            m_Windows.Clear();
            m_Automatic.Clear();
            m_Passes.Clear();
            m_Equal.Clear();
        }

        // ------------------------------------------------------------------------------------------------ the answers

        /// <summary>The ski area a trail belongs to, Entity.Null = none (then the automatic dates count).</summary>
        internal Entity AreaOf(Entity run) => m_Ownership.TryGetBoundGate(run, out Entity gate) ? gate : Entity.Null;

        /// <summary>The area's dates in force (Entity.Null: the trails without an area). New months of the player join after a while (PendingEdit).</summary>
        internal SeasonWindow WindowOf(Entity sign)
        {
            Check();
            if (m_Windows.TryGetValue(sign, out SeasonWindow w))
                return w;
            w = m_Edits.TryGetValue(sign, out PendingEdit e) ? InForce(sign, e.OpenMonth, e.CloseMonth) : SavedOf(sign);
            m_Windows[sign] = w;
            return w;
        }

        /// <summary>The area's dates as saved, new ones of the player at once: what the hub shows.</summary>
        internal SeasonWindow SavedOf(Entity sign)
        {
            Check();
            bool saved = TryOwn(sign, out int open, out int close);
            SeasonWindow w = InForce(sign, open, close);
            if (saved && m_Gating && !w.Own)
                m_Equal.Add(sign);
            return w;
        }

        private SeasonWindow InForce(Entity sign, int openMonth, int closeMonth)
        {
            SeasonWindow map = AutomaticOf(sign);
            return SeasonWindowRules.InForce(map, SkiClimateCalendar.Seasons(m_Climate, m_Prefabs), m_Gating, openMonth, closeMonth);
        }

        /// <summary>The map's own dates for the area, also while the player's months are in force.</summary>
        internal SeasonWindow AutomaticOf(Entity sign)
        {
            Check();
            if (m_Automatic.TryGetValue(sign, out SeasonWindow w))
                return w;
            SeasonClimate climate = SkiClimateCalendar.Seasons(m_Climate, m_Prefabs);
            float height = HeightOf(sign);
            int cold = SeasonWindowRules.ColdMonths(climate, height, m_BaseHeight, m_LapsePerM);
            w = SeasonWindowRules.Automatic(climate, cold);
            SkiLog.OnChange($"{Tag}.{sign.Index}", $"{Tag} [dates] ski area {SkiLog.Ent(sign)}: the map's months are {SeasonWindowRules.OpenMonth(w) + 1} to " +
                                                   $"{SeasonWindowRules.CloseMonth(w) + 1}{(w.Earlier ? " (opens early)" : "")}, mean trail height {height:F0} m, " +
                                                   $"cold months mask 0x{cold:X3}");
            m_Automatic[sign] = w;
            return w;
        }

        /// <summary>What the season pass reads of the area's dates in force: its worth, the default plan's sale months and the value left.</summary>
        internal PassSeason PassSeasonOf(Entity sign)
        {
            SeasonWindow w = WindowOf(sign);
            if (m_Passes.TryGetValue(sign, out PassSeason p))
                return p;
            SeasonWindow map = AutomaticOf(sign);
            p = SkiPassSeasonRules.Of(w, map, SkiClimateCalendar.Seasons(m_Climate, m_Prefabs), w.Own ? HeightOf(sign) : float.NaN, m_BaseHeight, m_LapsePerM,
                                      SkiMoneyRules.SeasonFirstMonthOf(w.WinterStart));
            m_Passes[sign] = p;
            if (p.Own)
                SkiLog.OnChange($"{Tag}.pass.{sign.Index}", $"{Tag} [pass] ski area {SkiLog.Ent(sign)}: months {SeasonWindowRules.OpenMonth(w) + 1} to {SeasonWindowRules.CloseMonth(w) + 1}, " +
                                                            $"a pass is worth {p.Worth * 100.0:F0} % of one for the map's season, default sale mask 0x{p.SaleMask:X3}, rise 0x{p.RiseMask:X3}");
            return p;
        }

        /// <summary>The dates open and close trails ("Trails need snow to open" is on). Off: the player's months do nothing.</summary>
        internal bool DatesCount
        {
            get
            {
                Check();
                return m_Gating;
            }
        }

        /// <summary>PassSeason.Worth with other months (0..11) for the area. NaN while the height of its trails or the climate is not known.</summary>
        internal double PassWorthWith(Entity sign, int openMonth, int closeMonth)
        {
            SeasonWindow map = AutomaticOf(sign), w = InForce(sign, openMonth, closeMonth);
            SeasonClimate climate = SkiClimateCalendar.Seasons(m_Climate, m_Prefabs);
            float height = HeightOf(sign);
            return climate?.MonthC == null || !math.isfinite((height - m_BaseHeight) * m_LapsePerM) ? double.NaN
                : SkiPassSeasonRules.Worth(w, map, climate, height, m_BaseHeight, m_LapsePerM);
        }

        /// <summary>A closed trail of the area may open now.</summary>
        internal bool IsOpen(Entity sign)
        {
            SeasonWindow w = WindowOf(sign);
            return SeasonWindowRules.Open(w, m_Date, m_OpenToday);
        }

        /// <summary>Some area with trails is in its open season; without an area, the automatic one.</summary>
        internal bool AnyOpen()
        {
            Areas(m_Scratch);
            for (int i = m_Scratch.Count > 1 ? 1 : 0; i < m_Scratch.Count; i++)
                if (IsOpen(m_Scratch[i]))
                    return true;
            return false;
        }

        private readonly List<Entity> m_Scratch = new List<Entity>();

        /// <summary>The area's snow guns may run now (the temperature then decides).</summary>
        internal bool GunsMayRun(Entity sign)
        {
            SeasonWindow w = WindowOf(sign);
            return SeasonWindowRules.Guns(w, m_Date, m_GunsToday);
        }

        /// <summary>The number of the area's season (SeasonWindowRules.Key).</summary>
        internal int KeyOf(Entity sign)
        {
            SeasonWindow w = WindowOf(sign);
            return SeasonWindowRules.Key(w, m_Year, m_Date);
        }

        /// <summary>KeyOf by the map's own dates, whatever the player has set.</summary>
        internal int AutomaticKeyOf(Entity sign)
        {
            SeasonWindow w = AutomaticOf(sign);
            return SeasonWindowRules.Key(w, m_Year, m_Date);
        }

        /// <summary>The number of the season by the climate alone, without an area (SnowGunPlumeRules.OpenSeasonKey).</summary>
        internal int ClimateKey
        {
            get
            {
                SeasonWindow w = WindowOf(Entity.Null);
                return SnowGunPlumeRules.OpenSeasonKey(m_Year, m_Date, w.WinterStart);
            }
        }

        /// <summary>The date is outside the area's own months: its open trails close from midnight on. Never in automatic.</summary>
        internal bool IsOver(Entity sign) => OverAt(sign, true);

        /// <summary>IsOver for the coming morning (from noon on: tomorrow): no trail of the area opens then, whatever snow lies.</summary>
        internal bool IsOverByMorning(Entity sign) => OverAt(sign, false);

        private bool OverAt(Entity sign, bool now)
        {
            SeasonWindow w = WindowOf(sign);
            SeasonWindow saved = m_Edits.ContainsKey(sign) ? SavedOf(sign) : w;   // new months that wait to join
            return SeasonWindowRules.Over(w, saved, now ? m_Date : m_NightDate);
        }

        /// <summary>Snowcats work in the area tonight (OffSeasonRules.GroomsTonight). <paramref name="trailOpen"/>: one of its groomed trails is
        /// open now.</summary>
        internal bool GroomsTonight(Entity sign, bool trailOpen)
        {
            SeasonWindow w = WindowOf(sign);
            return OffSeasonRules.GroomsTonight(SeasonWindowRules.Guns(w, m_NightDate, m_GunsNight), SeasonWindowRules.Open(w, m_NightDate, m_OpenNight),
                                                IsOverByMorning(sign), trailOpen);
        }

        /// <summary>Fills <paramref name="into"/> with the areas that have trails, and Entity.Null.</summary>
        internal void Areas(List<Entity> into)
        {
            into.Clear();
            Check();
            into.Add(Entity.Null);
            foreach (Entity sign in m_Mountains.Keys)
                if (sign != Entity.Null)
                    into.Add(sign);
        }

        // ------------------------------------------------------------------------------------------------ the player's months

        /// <summary>The area's own months as saved, false = automatic (none, or a month out of range).</summary>
        internal bool TryOwn(Entity sign, out int openMonth, out int closeMonth)
        {
            openMonth = closeMonth = -1;
            if (sign == Entity.Null || !EntityManager.TryGetComponent(sign, out SkiSeasonDates v) || !v.IsOwn ||
                !SeasonWindowRules.ValidMonths(v.m_OpenMonth, v.m_CloseMonth))
                return false;
            openMonth = v.m_OpenMonth;
            closeMonth = v.m_CloseMonth;
            return true;
        }

        /// <summary>The player sets the area's months (0..11). Months equal to the map's own give the automatic dates back. They are saved and
        /// shown at once. The dates before the first click stay in force until the clicks have ended (EndEdits), so a month passed on the
        /// way closes no trail and sends no staff home.</summary>
        internal void Edit(Entity sign, int openMonth, int closeMonth, string source)
        {
            if (!EntityManager.LiveObject(sign) || !SeasonWindowRules.ValidMonths(openMonth, closeMonth))
                return;
            SeasonWindow map = AutomaticOf(sign);
            bool own = !SeasonWindowRules.SameMonths(map, openMonth, closeMonth);
            bool has = EntityManager.TryGetComponent(sign, out SkiSeasonDates v);
            if (!m_Edits.TryGetValue(sign, out PendingEdit e))
                TryOwn(sign, out e.OpenMonth, out e.CloseMonth);
            if (own && has)
                EntityManager.SetComponentData(sign, v.Own(openMonth, closeMonth));
            else if (own)
                EntityManager.AddComponentData(sign, new SkiSeasonDates(openMonth, closeMonth));   // SPARE-OK: the sign has none yet
            else if (has)
                Drop(sign);
            else
                return;
            e.Frame = m_Simulation.frameIndex;
            m_Edits[sign] = e;
            Forget();
            Mod.Log.Info($"{Tag} [dates] ski area {SkiLog.Ent(sign)}: {(own ? "own months" : "automatic, the map's months")} {openMonth + 1} to {closeMonth + 1} ({source})");
        }

        /// <summary>Back to the automatic dates: the saved value goes, or only its flag when a later build has put more into it.</summary>
        private void Drop(Entity sign)
        {
            SkiSeasonDates v = EntityManager.GetComponentData<SkiSeasonDates>(sign).Automatic();
            if (v.IsEmpty)
                EntityManager.RemoveComponent<SkiSeasonDates>(sign);
            else
                EntityManager.SetComponentData(sign, v);
        }

        // ------------------------------------------------------------------------------------------------ the cache

        /// <summary>Clears the windows when something they come from moved, and reads the climate's own season for the date. A few compares
        /// while neither the date nor the trails moved.</summary>
        private void Check()
        {
            float date = m_Time.normalizedDate;
            int year = m_Time.year, trails = m_Trails.Version, binds = m_Ownership.BindGeneration;   // a new sign can take over trails
            bool gating = m_SnowLine.IsSnowGatingEnabled();
            if (m_Built && date == m_Date && year == m_Year && trails == m_TrailVersion && binds == m_Binds && gating == m_Gating)
                return;
            Entity climate = m_Climate.currentClimate;
            float baseHeight = m_SnowLine.GetBaseHeight(), lapse = m_SnowLine.GetLapsePerM();
            int terrain = m_Trails.TerrainKey;
            if (!m_Built || trails != m_TrailVersion || binds != m_Binds || gating != m_Gating || terrain != m_TerrainKey || climate != m_ClimateOf ||
                baseHeight != m_BaseHeight || lapse != m_LapsePerM)
            {
                m_Built = true;
                m_Gating = gating;
                m_TrailVersion = trails;
                m_Binds = binds;
                m_TerrainKey = terrain;
                m_ClimateOf = climate;
                m_BaseHeight = baseHeight;
                m_LapsePerM = lapse;
                ClearWindows();
                ReadMountains();
            }
            m_Date = date;
            m_Year = year;
            SkiClimateCalendar.WinterWindow(m_Climate, m_Prefabs, out float start, out float end);   // cached per climate
            string season = m_Climate.currentSeasonName;
            m_OpenToday = SnowGunPlumeRules.InOpenSeason(season, date, start, end);
            m_GunsToday = SnowGunPlumeRules.InGunSeason(season, date, start, end);
            m_NightDate = SeasonWindowRules.NightDate(date, SkiDayRules.HourOf(m_Time.normalizedTime), m_Time.daysPerYear);
            m_OpenNight = SnowGunPlumeRules.InOpenSeason(season, m_NightDate, start, end);
            m_GunsNight = SnowGunPlumeRules.InGunSeason(season, m_NightDate, start, end);
        }

        /// <summary>The ground height of each area's trails, weighted by their surface. Cat tracks are roads and do not count.</summary>
        private void ReadMountains()
        {
            m_Mountains.Clear();
            bool ground = (m_TerrainKey & 1) != 0;   // the heights are up; before, HeightsAt gives zeros
            IReadOnlyList<TrailSystem.Entry> trails = m_Trails.Trails();
            for (int i = 0; i < trails.Count; i++)
            {
                TrailSystem.Entry t = trails[i];
                if (t.Trail.m_Kind == TrailRules.TrailCatTrack)
                    continue;
                Entity sign = AreaOf(t.Entity);
                m_Mountains.TryGetValue(sign, out Mountain m);
                if (ground)
                {
                    float[] y = m_Trails.HeightsAt(t.Shape.Pos, false);
                    for (int k = 1; k < t.Shape.Count; k++)
                    {
                        double area = math.distance(t.Shape.Pos[k - 1], t.Shape.Pos[k]) * 0.5 * (t.Shape.Width[k - 1] + t.Shape.Width[k]);
                        m.AreaM2 += area;
                        m.HeightTimesArea += area * 0.5 * (y[k - 1] + y[k]);
                    }
                }
                m_Mountains[sign] = m;
            }
        }

        /// <summary>The mean height of the area's trails; an area without a trail: its sign's own; NaN = unknown (today's dates).</summary>
        private float HeightOf(Entity sign)
        {
            if (m_Mountains.TryGetValue(sign, out Mountain m) && m.AreaM2 > 0.0)
                return (float)(m.HeightTimesArea / m.AreaM2);
            return sign != Entity.Null && !m_Mountains.ContainsKey(sign) && EntityManager.TryGetComponent(sign, out Game.Objects.Transform at)   // perf-sync-ok: an area without a trail, once per change
                ? at.m_Position.y : float.NaN;
        }
    }
}
