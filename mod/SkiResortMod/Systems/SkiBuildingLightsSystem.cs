// SkiBuildingLightsSystem - lit night windows that follow the resort. Pure rules and the lit-share math: BuildingLightRules.cs.
// Every 64 sim frames, right after vanilla CitizenPresenceSystem (UpdateAfter, same interval: Mod.cs), it writes CitizenPresence.m_Presence
// of our lodges, school, patrol buildings, lift stations, grooming shed and pump house to BuildingLightRules.TargetPresence; a write in
// that frame shows at once.
// Only buildings whose prefab is ours (BuildingLightRules.KindOf) are touched; m_Delta (vanilla's pending arrivals) is left alone.
// The write is a Burst job on Dependency (sync points, saves, paused frames: the engine notes).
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
using Game.City;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiBuildingLightsSystem : GameSystemBase
    {
        internal const int IntervalFrames = 64;   // = CitizenPresenceSystem.GetUpdateInterval (CitizenPresenceSystem.cs:159)

        private SkiPrefabCatalogSystem m_PrefabCatalog;
        private SkiResortAttractivenessSystem m_Attractiveness;
        private SkiDaySystem m_Day;
        private SkiDaylightSystem m_Daylight;
        private SkiDayLunchShareSystem m_Lunch;
        private OffSeasonStaffSystem m_OffSeason;
        private TimeSystem m_Time;

        private bool m_Armed, m_Disabled, m_FirstLogged;
        private ErrorLatch m_Error;
        private int m_Passes, m_Writes, m_SeatKnown, m_SeatUnknown;
        private readonly List<Entity> m_Buildings = new List<Entity>(16);
        private readonly List<Entity> m_Signs = new List<Entity>(16);
        private readonly List<Row> m_Rows = new List<Row>(16);
        // the lift stations' pass (SyncStations)
        private SkiLiftChargeSystem m_Charge;
        private readonly List<(Entity Base, Entity Top, Entity Sign, bool Runs, bool NightElsewhere)> m_StationLifts = new List<(Entity, Entity, Entity, bool, bool)>(16);
        private readonly Dictionary<Entity, int> m_StationTarget = new Dictionary<Entity, int>(32);
        private readonly Dictionary<Entity, (Entity Sign, double Close, bool Runs)> m_StationSign = new Dictionary<Entity, (Entity, double, bool)>(32);

        // the grooming shed and the pump house (SyncOperations): no sign link, so they are not in CopyTopLevelLinks
        private EntityQuery m_ServiceBuildings;

        /// <summary>One presence write for the job: the target while the building is switched on, and while it is off (Inactive).</summary>
        private struct LightTarget
        {
            public Entity Building;
            public int TargetOn, TargetOff;
            public bool UseOption;   // false = the station rule (no on/off option read)
        }

        [BurstCompile]
        private struct WritePresenceJob : IJob
        {
            [ReadOnly] public NativeList<LightTarget> Targets;
            [ReadOnly] public ComponentLookup<Building> Buildings;
            public ComponentLookup<CitizenPresence> Presence;
            public NativeList<int3> Out;   // before (-1 = no presence), target, switched on (0 / 1)
            public NativeArray<int> Writes;

            public void Execute()
            {
                Out.Clear();
                for (int i = 0; i < Targets.Length; i++)
                {
                    LightTarget l = Targets[i];
                    bool on = !l.UseOption || (Buildings.TryGetComponent(l.Building, out Building b) && !BuildingUtils.CheckOption(b, BuildingOption.Inactive));
                    int target = on ? l.TargetOn : l.TargetOff;
                    if (!Presence.TryGetComponent(l.Building, out CitizenPresence cp))
                    {
                        Out.Add(new int3(-1, target, on ? 1 : 0));
                        continue;
                    }
                    int before = cp.m_Presence;
                    if (target >= 0 && target != before)
                    {
                        cp.m_Presence = (byte)target;   // m_Delta untouched: vanilla's pending arrivals apply on its next tick, this pass corrects
                        Presence[l.Building] = cp;
                        Writes[0] = Writes[0] + 1;
                    }
                    Out.Add(new int3(before, target, on ? 1 : 0));
                }
            }
        }

        private ComponentLookup<Building> m_BuildingRO;
        private ComponentLookup<CitizenPresence> m_PresenceRW;
        private ComponentLookup<PrefabRef> m_PrefabRO;
        private NativeList<LightTarget> m_Targets;
        private NativeList<int3> m_Out;
        private NativeArray<int> m_JobWrites;
        private JobHandle m_Job;
        private bool m_JobLive;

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
            m_Daylight = World.GetOrCreateSystemManaged<SkiDaylightSystem>();
            m_Lunch = World.GetOrCreateSystemManaged<SkiDayLunchShareSystem>();
            m_OffSeason = World.GetOrCreateSystemManaged<OffSeasonStaffSystem>();
            m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            m_ServiceBuildings = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<CityServiceUpkeep>(), ComponentType.ReadOnly<PrefabRef>(),
                    ComponentType.ReadOnly<CitizenPresence>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Destroyed>(),
                    ComponentType.ReadOnly<Owner>(),
                },
            });
            m_BuildingRO = GetComponentLookup<Building>(isReadOnly: true);
            m_PresenceRW = GetComponentLookup<CitizenPresence>(isReadOnly: false);
            m_PrefabRO = GetComponentLookup<PrefabRef>(isReadOnly: true);
            m_Targets = new NativeList<LightTarget>(32, Allocator.Persistent);
            m_Out = new NativeList<int3>(32, Allocator.Persistent);
            m_JobWrites = new NativeArray<int>(1, Allocator.Persistent);
            Mod.Log.Info($"{nameof(SkiBuildingLightsSystem)} created (lodge, school, patrol and lift station windows follow opening hours and guests; " +
                         "grooming shed and pump house stay lit)");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Armed = mode == GameMode.Game;
            m_Disabled = m_FirstLogged = false;
            m_Passes = m_Writes = m_SeatKnown = m_SeatUnknown = 0;
            m_Rows.Clear();
            m_Job.Complete();
            m_JobLive = false;
            m_Targets.Clear();
            m_JobWrites[0] = 0;
            if (m_Armed)
                SkiLog.Armed("Lights", "Lights: ARMED — every " + IntervalFrames + " sim frames after CitizenPresenceSystem: lodges " +
                             BuildingLightRules.OpenBase + "-255 from 05:00 to the lift close + " + BuildingLightRules.TailHours.ToString(CultureInfo.InvariantCulture) +
                             " h by the guests inside (hut / summit at most " + BuildingLightRules.RoadlessCap + "), then down to " + BuildingLightRules.NightFloor +
                             " over " + BuildingLightRules.RampHours.ToString(CultureInfo.InvariantCulture) + " h; school " + BuildingLightRules.SchoolOpen +
                             " in lift hours; patrol " + BuildingLightRules.Patrol +
                             "; grooming shed and pump house " + BuildingLightRules.Operations + "; lift stations " + BuildingLightRules.StationOpen +
                             " while the lift runs (from " + BuildingLightRules.StationLeadHours.ToString(CultureInfo.InvariantCulture) +
                             " h before the lifts open to " + BuildingLightRules.StationTailHours.ToString(CultureInfo.InvariantCulture) +
                             " h after the close); closed " + BuildingLightRules.NightFloor + "; nothing saved");
        }

        protected override void OnDestroy()
        {
            m_Job.Complete();
            if (m_Targets.IsCreated)
            {
                m_Targets.Dispose();
                m_Out.Dispose();
                m_JobWrites.Dispose();
            }
            base.OnDestroy();
        }

        /// <summary>A finished job's results into the rows (DevRead) and the write count. False while the last job still runs (the pass is
        /// skipped: no wait, and the job's lists stay untouched).</summary>
        private bool SettleJob()
        {
            if (!m_JobLive)
                return true;
            if (!m_Job.IsCompleted)
                return false;
            m_Job.Complete();   // perf-sync-ok: the job is finished (IsCompleted), this only releases the handle
            m_JobLive = false;
            m_Writes = m_JobWrites[0];
            for (int i = 0; i < m_Rows.Count && i < m_Out.Length; i++)
            {
                Row r = m_Rows[i];
                int3 o = m_Out[i];
                r.Before = o.x;
                r.Target = o.y;
                if (r.Kind != BuildingLightKind.Station)
                    r.Open = r.Open && o.z != 0;
                m_Rows[i] = r;
            }
            return true;
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiBuildingLightsSystem), perfT0);
        }

        private void OnUpdateBody()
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
                m_Error.Fail(nameof(SkiBuildingLightsSystem), " - resort windows keep their last value until the next game load " +
                                                              "(vanilla's staff count takes over as people come and go). Please report " +
                                                              "this stack", e);
            }
        }

        private void Sync()
        {
            if (!m_PrefabCatalog.IsResolved || !SettleJob())
                return;
            m_Passes++;
            m_PrefabRO.Update(this);
            m_Targets.Clear();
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
                if (!m_PrefabRO.TryGetComponent(b, out PrefabRef pr) || !EntityManager.HasComponent<CitizenPresence>(b))
                    continue;   // our building's PrefabRef through the read-only lookup (no job writes it); presence in the job
                string name = lodges.TryGetValue(pr.m_Prefab, out LodgeDef ld) ? ld.Prefab
                            : patrols.TryGetValue(pr.m_Prefab, out PatrolDef pd) ? pd.Prefab
                            : schools.Contains(pr.m_Prefab) ? SkiCatalog.Names.School : null;
                BuildingLightKind kind = name != null ? BuildingLightRules.KindOf(name) : BuildingLightKind.None;
                if (kind == BuildingLightKind.None)
                    continue;   // the depot, a merged lodge (a vanilla prefab), anything not ours
                Entity sign = m_Signs[i];
                bool night = sign != Entity.Null && m_Day.TryNightRunOpen(sign, out bool nightOpen) && nightOpen;
                double close = SkiDayRules.CloseHourOf(night, m_Daylight.DayClose);
                bool offSeason = m_OffSeason.IsOffSeason(sign);   // switched on / off is read in the job (Building.m_OptionMask)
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
                int targetClosed = BuildingLightRules.TargetPresence(kind, hour, SkiDayRules.ClaimStartHour, SkiDayRules.LiftsOpenHour, close, false, inside, seats);
                int targetOpen = offSeason ? targetClosed
                    : BuildingLightRules.TargetPresence(kind, hour, SkiDayRules.ClaimStartHour, SkiDayRules.LiftsOpenHour, close, true, inside, seats);
                m_Targets.Add(new LightTarget { Building = b, TargetOn = targetOpen, TargetOff = targetClosed, UseOption = true });
                m_Rows.Add(new Row
                {
                    Building = b, Sign = sign, Kind = kind, Open = !offSeason, SeatKnown = seatKnown, Inside = inside, Seats = seats,
                    Target = targetOpen, Before = -1, Close = close,
                });
            }
            int stations = SyncStations(hour);
            SyncOperations(hour);
            if (m_Targets.Length > 0)
            {
                m_BuildingRO.Update(this);
                m_PresenceRW.Update(this);
                m_Job = new WritePresenceJob
                {
                    Targets = m_Targets,
                    Buildings = m_BuildingRO,
                    Presence = m_PresenceRW,
                    Out = m_Out,
                    Writes = m_JobWrites,
                }.Schedule(Dependency);
                Dependency = m_Job;
                m_JobLive = true;
            }
            if (!m_FirstLogged && m_Rows.Count > 0)
            {
                m_FirstLogged = true;
                Mod.Log.Info($"Lights [first pass] at {hour.ToString("0.00", CultureInfo.InvariantCulture)} h: {m_Rows.Count} building(s) " +
                             $"({stations} lift station(s)), targets written by a job, guests known for {m_SeatKnown} lodge read(s), unknown for " +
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
            foreach ((Entity Base, Entity Top, Entity Sign, bool Runs, bool NightElsewhere) l in m_StationLifts)
            {
                bool night = l.NightElsewhere || l.Sign != Entity.Null && m_Day.TryNightRunOpen(l.Sign, out bool nightOpen) && nightOpen;
                double close = SkiDayRules.CloseHourOf(night, m_Daylight.DayClose);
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
                    EntityManager.HasComponent<Destroyed>(b) || !EntityManager.HasComponent<CitizenPresence>(b))
                    continue;
                m_Targets.Add(new LightTarget { Building = b, TargetOn = kv.Value, TargetOff = kv.Value, UseOption = false });
                (Entity sign, double close, bool runs) = m_StationSign[b];
                m_Rows.Add(new Row
                {
                    Building = b, Sign = sign, Kind = BuildingLightKind.Station, Open = runs, Inside = -1, Seats = -1,
                    Target = kv.Value, Before = -1, Close = close,
                });
                n++;
            }
            return n;
        }

        /// <summary>The grooming sheds and pump houses: lit at every hour and in every season (BuildingLightKind.Operations), down to the night
        /// floor when switched off. Reads the city's service buildings only, and none while the city can have neither building.</summary>
        private void SyncOperations(double hour)
        {
            HashSet<Entity> prefabs = m_PrefabCatalog.OperationsPrefabSet;
            if (prefabs.Count == 0 || m_ServiceBuildings.IsEmptyIgnoreFilter)
                return;
            const BuildingLightKind kind = BuildingLightKind.Operations;
            double close = SkiDayRules.CloseHourOf(false, m_Daylight.DayClose);
            int on = BuildingLightRules.TargetPresence(kind, hour, SkiDayRules.ClaimStartHour, SkiDayRules.LiftsOpenHour, close, true, -1, -1);
            int off = BuildingLightRules.TargetPresence(kind, hour, SkiDayRules.ClaimStartHour, SkiDayRules.LiftsOpenHour, close, false, -1, -1);
            using (NativeArray<Entity> found = m_ServiceBuildings.ToEntityArray(Allocator.Temp))   // perf-sync-ok: no enableable type, no change filter: no wait
            {
                for (int i = 0; i < found.Length; i++)
                {
                    if (!m_PrefabRO.TryGetComponent(found[i], out PrefabRef pr) || !prefabs.Contains(pr.m_Prefab))
                        continue;
                    m_Targets.Add(new LightTarget { Building = found[i], TargetOn = on, TargetOff = off, UseOption = true });
                    m_Rows.Add(new Row
                    {
                        Building = found[i], Sign = Entity.Null, Kind = kind, Open = true, Inside = -1, Seats = -1,
                        Target = on, Before = -1, Close = close,
                    });
                }
            }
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
            // The pass's job writes before / target / switched off into the rows when it is settled. A job that already finished is settled
            // here (no wait), so the rows show the pass, not the open target with before = -1. "settled": false while it still runs.
            bool settled = SettleJob();
            var sb = new StringBuilder(512);
            sb.Append("{\"armed\":").Append(m_Armed ? "true" : "false").Append(",\"settled\":").Append(settled ? "true" : "false").Append(",\"disabled\":").Append(m_Disabled ? "true" : "false")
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
