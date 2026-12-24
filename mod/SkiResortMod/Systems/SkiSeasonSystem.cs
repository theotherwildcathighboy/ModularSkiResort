// The season of each ski area: when its closed trails may open, when its snow guns may run, and when the player's own season is over.
// Pull-based like SnowLineSystem (Enabled = false). It holds one SeasonWindow per Welcome Sign, and Entity.Null = trails without an area.
// The windows are computed again when the trails, the ground, the climate or the player's months change, never per frame.
// Rules: SeasonWindowRules. Saved: SkiSeasonDates on the sign, written by Edit only.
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

        private struct Mountain
        {
            public double AreaM2, HeightTimesArea;
        }

        private TrailSystem m_Trails;
        private SkiRunOwnershipSystem m_Ownership;
        private SnowLineSystem m_SnowLine;
        private ClimateSystem m_Climate;
        private TimeSystem m_Time;
        private PrefabSystem m_Prefabs;

        private readonly Dictionary<Entity, SeasonWindow> m_Windows = new Dictionary<Entity, SeasonWindow>();
        private readonly Dictionary<Entity, Mountain> m_Mountains = new Dictionary<Entity, Mountain>();
        private readonly Dictionary<Entity, double> m_ChangedAt = new Dictionary<Entity, double>();   // the player's edits of this load

        // What the windows were computed from
        private bool m_Built;
        private int m_TrailVersion, m_Binds, m_TerrainKey, m_DaysPerYear;
        private Entity m_ClimateOf;
        private float m_BaseHeight, m_LapsePerM;
        // The date the last check ran at, and the climate's own answers for it
        private float m_Date;
        private int m_Year;
        private bool m_OpenToday, m_GunsToday;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Ownership = World.GetOrCreateSystemManaged<SkiRunOwnershipSystem>();
            m_SnowLine = World.GetOrCreateSystemManaged<SnowLineSystem>();
            m_Climate = World.GetOrCreateSystemManaged<ClimateSystem>();
            m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            Enabled = false;
            Mod.Log.Info($"{nameof(SkiSeasonSystem)} created (season dates per ski area, pull-based)");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiSeasonSystem), perfT0);
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_ChangedAt.Clear();
            Forget();
        }

        /// <summary>The windows are computed again at the next question.</summary>
        internal void Forget()
        {
            m_Built = false;
            m_Windows.Clear();
        }

        // ------------------------------------------------------------------------------------------------ the answers

        /// <summary>The ski area a trail belongs to, Entity.Null = none (then the automatic dates count).</summary>
        internal Entity AreaOf(Entity run) => m_Ownership.TryGetBoundGate(run, out Entity gate) ? gate : Entity.Null;

        /// <summary>The area's dates (Entity.Null: the trails without an area).</summary>
        internal SeasonWindow WindowOf(Entity sign)
        {
            Check();
            if (m_Windows.TryGetValue(sign, out SeasonWindow w))
                return w;
            SeasonClimate climate = SkiClimateCalendar.Seasons(m_Climate, m_Prefabs);
            if (TryOwn(sign, out int open, out int close))
                w = SeasonWindowRules.OwnMonths(climate, open, close);
            else
            {
                float height = HeightOf(sign);
                int cold = SeasonWindowRules.ColdMonths(climate, height, m_BaseHeight, m_LapsePerM);
                w = SeasonWindowRules.Automatic(climate, cold);
                SkiLog.OnChange($"{Tag}.{sign.Index}", $"{Tag} [dates] ski area {SkiLog.Ent(sign)}: automatic, months {SeasonWindowRules.OpenMonth(w) + 1} to " +
                                                       $"{SeasonWindowRules.CloseMonth(w) + 1}{(w.Earlier ? " (opens early)" : "")}, mean trail height {height:F0} m, " +
                                                       $"cold months mask 0x{cold:X3}");
            }
            m_Windows[sign] = w;
            return w;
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

        /// <summary>The number of the season by the climate alone, without an area (SnowGunPlumeRules.OpenSeasonKey).</summary>
        internal int ClimateKey
        {
            get
            {
                SeasonWindow w = WindowOf(Entity.Null);
                return SnowGunPlumeRules.OpenSeasonKey(m_Year, m_Date, w.WinterStart);
            }
        }

        /// <summary>The player's season of this area is over: its trails close, whatever snow lies. Never in automatic.</summary>
        internal bool IsOver(Entity sign)
        {
            SeasonWindow w = WindowOf(sign);
            return w.Own && SeasonWindowRules.Over(w, m_Year, m_Date, m_ChangedAt.TryGetValue(sign, out double at) ? at : double.NegativeInfinity,
                                                   m_DaysPerYear, TrailSnowRules.MorningCheckHour);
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

        /// <summary>Gives the area its own months (0..11), or the automatic dates back (<paramref name="own"/> false). A player edit.</summary>
        internal void Edit(Entity sign, bool own, int openMonth, int closeMonth, string source)
        {
            if (!EntityManager.LiveObject(sign) || (own && !SeasonWindowRules.ValidMonths(openMonth, closeMonth)))
                return;
            bool has = EntityManager.TryGetComponent(sign, out SkiSeasonDates v);
            if (own && has)
                EntityManager.SetComponentData(sign, v.Own(openMonth, closeMonth));
            else if (own)
                EntityManager.AddComponentData(sign, new SkiSeasonDates(openMonth, closeMonth));   // SPARE-OK: the sign has none yet
            else if (has)
                EntityManager.SetComponentData(sign, v.Automatic());
            else
                return;
            m_ChangedAt[sign] = m_Time.year + (double)m_Time.normalizedDate;
            Forget();
            Mod.Log.Info($"{Tag} [dates] ski area {SkiLog.Ent(sign)}: {(own ? $"own months {openMonth + 1} to {closeMonth + 1}" : "automatic")} ({source})");
        }

        // ------------------------------------------------------------------------------------------------ the cache

        /// <summary>Clears the windows when something they come from moved, and reads the climate's own season for the date. A few compares
        /// while neither the date nor the trails moved.</summary>
        private void Check()
        {
            float date = m_Time.normalizedDate;
            int year = m_Time.year, trails = m_Trails.Version, binds = m_Ownership.BindGeneration;   // a new sign can take over trails
            if (m_Built && date == m_Date && year == m_Year && trails == m_TrailVersion && binds == m_Binds)
                return;
            Entity climate = m_Climate.currentClimate;
            float baseHeight = m_SnowLine.GetBaseHeight(), lapse = m_SnowLine.GetLapsePerM();
            int terrain = m_Trails.TerrainKey, days = Math.Max(1, m_Time.daysPerYear);
            if (!m_Built || trails != m_TrailVersion || binds != m_Binds || terrain != m_TerrainKey || climate != m_ClimateOf || days != m_DaysPerYear ||
                baseHeight != m_BaseHeight || lapse != m_LapsePerM)
            {
                m_Built = true;
                m_TrailVersion = trails;
                m_Binds = binds;
                m_TerrainKey = terrain;
                m_ClimateOf = climate;
                m_DaysPerYear = days;
                m_BaseHeight = baseHeight;
                m_LapsePerM = lapse;
                m_Windows.Clear();
                ReadMountains();
            }
            m_Date = date;
            m_Year = year;
            SkiClimateCalendar.WinterWindow(m_Climate, m_Prefabs, out float start, out float end);   // cached per climate
            string season = m_Climate.currentSeasonName;
            m_OpenToday = SnowGunPlumeRules.InOpenSeason(season, date, start, end);
            m_GunsToday = SnowGunPlumeRules.InGunSeason(season, date, start, end);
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
