// SkiBuildingLightsSystem - lit night windows that follow the resort. Pure rules and the lit-share math:
// BuildingLightRules.cs.
// Every 64 sim frames, right after vanilla CitizenPresenceSystem (same interval, the offset inherited through UpdateAfter: Mod.cs), it
// writes CitizenPresence.m_Presence on each of our top-level lodges, the ski school and the patrol buildings to
// BuildingLightRules.TargetPresence: the hour, the linked ski area's lift close (a night run moves it to 21:00), open or closed (off-season,
// switched off) and the guests inside (SkiDayLunchShareSystem's seat numbers: vanilla's LocationVisitor count and the lodge's seats, read
// by its own job whatever the hub shows). BatchDataSystem re-stamps every building's state when CitizenPresenceSystem's version moves
// (BatchDataSystem.cs:2612-2619, 1.7.0f1), so a write in the same frame shows at once.
// then the lift stations (BuildingLightKind.Station): every base and top of a complete lift (SkiLiftChargeSystem.CopyStationLifts,
// the last lift snapshot) lights its _Win panes while the lift runs (in its hours, not closed, powered), y 0.2 otherwise. Old saves too.
// Only buildings whose prefab is one of ours (BuildingLightRules.KindOf over the catalog rows) are touched; m_Delta (vanilla's pending
// arrivals) is left alone. Nothing of ours is saved: CitizenPresence is vanilla saved data and this system recomputes it every pass, so an
// old save gets the curve at the first pass and a save without the mod resumes vanilla's count from the last byte. Presence feeds only the
// renderer (BatchDataHelpers.cs:59-66; the other reader is an Editor panel), so nothing in the simulation changes.
// Paused: GameSimulation does not run, so the value holds. Destroyed / abandoned buildings are skipped (vanilla's y is 0 there).
// Logs: "created", ARMED once per load, one "Lights [first pass]" line per load, "!!!" once on a throw (then off until the next load).
// Engine notes: EngineNotes/SkiBuildingLightsSystem.md

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiBuildingLightsSystem : GameSystemBase
    {
        internal const int IntervalFrames = 64;   // = CitizenPresenceSystem.GetUpdateInterval (CitizenPresenceSystem.cs:159)

        private SkiPrefabCatalogSystem m_PrefabCatalog;
        private SkiResortAttractivenessSystem m_Attractiveness;
        private SkiDaySystem m_Day;
        private SkiDayLunchShareSystem m_Lunch;
        private OffSeasonStaffSystem m_OffSeason;
        private TimeSystem m_Time;

        private bool m_Armed, m_Disabled, m_ErrorLogged, m_FirstLogged;
        private int m_Passes, m_Writes, m_SeatKnown, m_SeatUnknown;
        private readonly List<Entity> m_Buildings = new List<Entity>(16);
        private readonly List<Entity> m_Signs = new List<Entity>(16);
        private readonly List<Row> m_Rows = new List<Row>(16);
        // the lift stations' pass (SyncStations)
        private SkiLiftChargeSystem m_Charge;
        private readonly List<(Entity Base, Entity Top, Entity Sign, bool Runs)> m_StationLifts = new List<(Entity, Entity, Entity, bool)>(16);
        private readonly Dictionary<Entity, int> m_StationTarget = new Dictionary<Entity, int>(32);
        private readonly Dictionary<Entity, (Entity Sign, double Close, bool Runs)> m_StationSign = new Dictionary<Entity, (Entity, double, bool)>(32);

        /// <summary>One building at the last pass (DevRead).</summary>
        private struct Row
        {
            public Entity Building, Sign;
            public BuildingLightKind Kind;
            public bool Open, SeatKnown;
            public int Inside, Seats, Target, Before;
            public double Close;
        }

        public override int GetUpdateInterval(SystemUpdatePhase phase) => IntervalFrames;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_Attractiveness = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_Day = World.GetOrCreateSystemManaged<SkiDaySystem>();
            m_Lunch = World.GetOrCreateSystemManaged<SkiDayLunchShareSystem>();
            m_OffSeason = World.GetOrCreateSystemManaged<OffSeasonStaffSystem>();
            m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            Mod.Log.Info($"{nameof(SkiBuildingLightsSystem)} created (lodge, school, patrol and lift station windows follow opening hours and guests)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Armed = mode == GameMode.Game;
            m_Disabled = m_ErrorLogged = m_FirstLogged = false;
            m_Passes = m_Writes = m_SeatKnown = m_SeatUnknown = 0;
            m_Rows.Clear();
            if (m_Armed)
                SkiLog.Armed("Lights", "Lights: ARMED — every " + IntervalFrames + " sim frames after CitizenPresenceSystem: lodges " +
                             BuildingLightRules.OpenBase + "-255 from 05:00 to the lift close + " + BuildingLightRules.TailHours.ToString(CultureInfo.InvariantCulture) +
                             " h by the guests inside (hut / summit at most " + BuildingLightRules.RoadlessCap + "), then down to " + BuildingLightRules.NightFloor +
                             " over " + BuildingLightRules.RampHours.ToString(CultureInfo.InvariantCulture) + " h; school " + BuildingLightRules.SchoolOpen +
                             " in lift hours; patrol " + BuildingLightRules.Patrol + "; lift stations " + BuildingLightRules.StationOpen +
                             " while the lift runs (from " + BuildingLightRules.StationLeadHours.ToString(CultureInfo.InvariantCulture) +
                             " h before the lifts open to " + BuildingLightRules.StationTailHours.ToString(CultureInfo.InvariantCulture) +
                             " h after the close); closed " + BuildingLightRules.NightFloor + "; nothing saved");
        }

        protected override void OnUpdate()
        {
            if (!m_Armed || m_Disabled)
                return;
            try
            {
                Sync();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                if (!m_ErrorLogged)
                {
                    m_ErrorLogged = true;
                    Mod.Log.Error($"!!! {nameof(SkiBuildingLightsSystem)} EXCEPTION - resort windows keep their last value until the next game load " +
                                  $"(vanilla's staff count takes over as people come and go). Please report this stack:\n{e}");
                }
            }
        }

        private void Sync()
        {
            if (!m_PrefabCatalog.IsResolved)
                return;
            m_Passes++;
            double hour = SkiDayRules.HourOf(m_Time.normalizedTime);
            IReadOnlyDictionary<Entity, LodgeDef> lodges = m_PrefabCatalog.LodgeDefs;
            IReadOnlyDictionary<Entity, PatrolDef> patrols = m_PrefabCatalog.PatrolDefs;
            HashSet<Entity> schools = m_PrefabCatalog.SchoolPrefabSet;
            m_Attractiveness.CopyTopLevelLinks(m_Buildings, m_Signs);
            m_Rows.Clear();
            for (int i = 0; i < m_Buildings.Count; i++)
            {
                Entity b = m_Buildings[i];
                if (!EntityManager.Exists(b) || EntityManager.HasComponent<Deleted>(b) || EntityManager.HasComponent<Temp>(b) ||
                    EntityManager.HasComponent<Destroyed>(b) || EntityManager.HasComponent<Abandoned>(b))
                    continue;
                if (!EntityManager.TryGetComponent(b, out PrefabRef pr) || !EntityManager.TryGetComponent(b, out CitizenPresence cp))
                    continue;
                string name = lodges.TryGetValue(pr.m_Prefab, out LodgeDef ld) ? ld.Prefab
                            : patrols.TryGetValue(pr.m_Prefab, out PatrolDef pd) ? pd.Prefab
                            : schools.Contains(pr.m_Prefab) ? SkiCatalog.Names.School : null;
                BuildingLightKind kind = name != null ? BuildingLightRules.KindOf(name) : BuildingLightKind.None;
                if (kind == BuildingLightKind.None)
                    continue;   // the depot, a merged lodge (a vanilla prefab), anything not ours
                Entity sign = m_Signs[i];
                bool night = sign != Entity.Null && m_Day.TryNightRunOpen(sign, out bool nightOpen) && nightOpen;
                double close = SkiDayRules.CloseHourOf(night);
                bool switchedOn = EntityManager.TryGetComponent(b, out Building data) && !BuildingUtils.CheckOption(data, BuildingOption.Inactive);
                bool open = switchedOn && !m_OffSeason.IsOffSeason(sign);
                int inside = -1, seats = -1;
                bool seatKnown = false;
                if (kind == BuildingLightKind.Lodge || kind == BuildingLightKind.RoadlessLodge)
                {
                    seatKnown = m_Lunch.TryGetSeat(b, out SkiDayLunchShareSystem.SeatStat st) && st.Seats > 0 && st.Inside >= 0;
                    if (seatKnown)
                    {
                        inside = st.Inside;
                        seats = st.Seats;
                        m_SeatKnown++;
                    }
                    else
                        m_SeatUnknown++;
                }
                int target = BuildingLightRules.TargetPresence(kind, hour, SkiDayRules.ClaimStartHour, SkiDayRules.LiftsOpenHour, close, open, inside, seats);
                int before = cp.m_Presence;
                if (target >= 0 && target != before)
                {
                    cp.m_Presence = (byte)target;   // m_Delta untouched: vanilla's pending arrivals apply on its next tick, this pass corrects
                    EntityManager.SetComponentData(b, cp);
                    m_Writes++;
                }
                m_Rows.Add(new Row
                {
                    Building = b, Sign = sign, Kind = kind, Open = open, SeatKnown = seatKnown, Inside = inside, Seats = seats,
                    Target = target, Before = before, Close = close,
                });
            }
            int stations = SyncStations(hour);
            if (!m_FirstLogged && m_Rows.Count > 0)
            {
                m_FirstLogged = true;
                Mod.Log.Info($"Lights [first pass] at {hour.ToString("0.00", CultureInfo.InvariantCulture)} h: {m_Rows.Count} building(s) " +
                             $"({stations} lift station(s)), {m_Writes} write(s), guests known for {m_SeatKnown} lodge read(s), unknown for " +
                             $"{m_SeatUnknown} (half full assumed)");
            }
        }

        /// <summary>the lift stations' halls. Every base and top of a complete lift (SkiLiftChargeSystem.CopyStationLifts) gets
        /// BuildingLightRules' Station presence: lit while its lift runs, from before the lifts open to after the area's close; a station
        /// two lifts share is lit when either runs. Returns the stations written or checked.</summary>
        private int SyncStations(double hour)
        {
            if (m_Charge == null)
                m_Charge = World.GetExistingSystemManaged<SkiLiftChargeSystem>();
            if (m_Charge == null)
                return 0;
            m_Charge.CopyStationLifts(m_StationLifts);
            m_StationTarget.Clear();
            m_StationSign.Clear();
            foreach ((Entity Base, Entity Top, Entity Sign, bool Runs) l in m_StationLifts)
            {
                bool night = l.Sign != Entity.Null && m_Day.TryNightRunOpen(l.Sign, out bool nightOpen) && nightOpen;
                double close = SkiDayRules.CloseHourOf(night);
                int target = BuildingLightRules.TargetPresence(BuildingLightKind.Station, hour, SkiDayRules.ClaimStartHour, SkiDayRules.LiftsOpenHour,
                                                               close, l.Runs, -1, -1);
                NoteStation(l.Base, target, l.Sign, close, l.Runs);
                NoteStation(l.Top, target, l.Sign, close, l.Runs);
            }
            int n = 0;
            foreach (KeyValuePair<Entity, int> kv in m_StationTarget)
            {
                Entity b = kv.Key;
                if (!EntityManager.Exists(b) || EntityManager.HasComponent<Deleted>(b) || EntityManager.HasComponent<Temp>(b) ||
                    EntityManager.HasComponent<Destroyed>(b) || !EntityManager.TryGetComponent(b, out CitizenPresence cp))
                    continue;
                int before = cp.m_Presence;
                if (kv.Value >= 0 && kv.Value != before)
                {
                    cp.m_Presence = (byte)kv.Value;
                    EntityManager.SetComponentData(b, cp);
                    m_Writes++;
                }
                (Entity sign, double close, bool runs) = m_StationSign[b];
                m_Rows.Add(new Row
                {
                    Building = b, Sign = sign, Kind = BuildingLightKind.Station, Open = runs, Inside = -1, Seats = -1,
                    Target = kv.Value, Before = before, Close = close,
                });
                n++;
            }
            return n;
        }

        /// <summary>A station of a lift with this target: the brighter of its lifts wins (a shared base is lit when either runs).</summary>
        private void NoteStation(Entity s, int target, Entity sign, double close, bool runs)
        {
            if (s == Entity.Null || (m_StationTarget.TryGetValue(s, out int t) && target <= t))
                return;
            m_StationTarget[s] = target;
            m_StationSign[s] = (sign, close, runs);
        }

        /// <summary>The last pass for the bridge (op windows, action lights): per building its kind, inputs, the presence before the pass and
        /// the target. Dev only, read-only.</summary>
        internal string DevRead()
        {
            var sb = new StringBuilder(512);
            sb.Append("{\"armed\":").Append(m_Armed ? "true" : "false").Append(",\"disabled\":").Append(m_Disabled ? "true" : "false")
              .Append(",\"hour\":").Append(SkiDayRules.HourOf(m_Time.normalizedTime).ToString("0.000", CultureInfo.InvariantCulture))
              .Append(",\"passes\":").Append(m_Passes).Append(",\"writes\":").Append(m_Writes)
              .Append(",\"seatKnown\":").Append(m_SeatKnown).Append(",\"seatUnknown\":").Append(m_SeatUnknown).Append(",\"rows\":[");
            for (int i = 0; i < m_Rows.Count; i++)
            {
                Row r = m_Rows[i];
                if (i > 0)
                    sb.Append(',');
                sb.Append("{\"id\":\"").Append(r.Building.Index).Append(':').Append(r.Building.Version).Append("\",\"kind\":\"").Append(r.Kind)
                  .Append("\",\"sign\":").Append(r.Sign == Entity.Null ? -1 : r.Sign.Index).Append(",\"open\":").Append(r.Open ? "true" : "false")
                  .Append(",\"close\":").Append(r.Close.ToString("0.0", CultureInfo.InvariantCulture))
                  .Append(",\"seatKnown\":").Append(r.SeatKnown ? "true" : "false").Append(",\"inside\":").Append(r.Inside).Append(",\"seats\":").Append(r.Seats)
                  .Append(",\"before\":").Append(r.Before).Append(",\"target\":").Append(r.Target).Append('}');
            }
            return sb.Append("]}").ToString();
        }
    }
}
