// The grooming sheds and pump houses at work: finds the buildings, runs GroomCapacityRules and SnowCapacityRules per ski area, and limits
// the snow model (TrailSnowSystem calls Feed before each pass). Main thread, no job. During the grace of an older city
// (SkiOperationsGrace) nothing is limited, and the rules run only when somebody asks (the coverage colors).
// Every PollFrames sim frames: the buildings, the trails' facts and the night; a plan is made again only when one of them moved.
// Off-season the resort closes these buildings (OffSeasonStaffSystem). HasWork tells it when one is needed again.
// Logs: ARMED, [grace] once per load and when it ends, [night] per ski area and night, [trails] per new snow network, a one-shot "!!!".
// Answers for the hub, the colors and the snowcats: SkiOperationsSystem.Answers.cs. What the player buys, sells, orders and pays:
// SkiOperationsSystem.Money.cs. Engine notes: EngineNotes/SkiOperationsSystem.md

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiOperationsSystem : GameSystemBase
    {
        private const string Tag = "Operations";
        private const int PollFrames = 128;

        /// <summary>Sim frames a load may wait for the trails' ratings before the first plan (one game hour): a plan on half the ratings
        /// could groom other trails than the night before.</summary>
        private const uint RatingWaitFrames = (uint)RunSnowRules.FramesPerGameHour;

        /// <summary>One shed or pump house.</summary>
        private struct Unit
        {
            public Entity Building, Gate;
            public Game.Objects.Transform At;
            public float2 Door;
            public int Count;            // groomers or pumps
            public bool Shed;
            public bool On;              // false: switched off or without power, so it does nothing
            public bool Resting;         // not On because the resort closed it off-season (OffSeasonStaffSystem)
        }

        /// <summary>One ski area (Gate = its Welcome Sign, Null = the trails and buildings of none).</summary>
        private sealed class Area
        {
            public Entity Gate;
            public readonly List<Entity> Trails = new List<Entity>();         // the network's input: every trail a machine drives on
            public readonly List<GroomTrail> Facts = new List<GroomTrail>();
            public readonly List<Unit> Sheds = new List<Unit>();              // the working ones
            public readonly List<GroomShed> Doors = new List<GroomShed>();
            public int PumpHouses, Pumps;                                     // the working ones
            public int ShedsOff, PumpHousesOff;                               // switched off by the player, or without power
            public int ShedsResting, PumpHousesResting;
            public bool SnowToGroom;     // at the last pass: a trail that asks for a groomer has snow enough for one
            public ulong TrailSig, NetSig, ShedSig, PlanSig;
            public GroomNetwork Net;
            public GroomPlan Plan;
            public NightTours Tours;
            public bool[] Routed;        // per trail of Trails: a shed has a way over the snow to it
            // the last pass's pumps
            public readonly List<Entity> GunTrails = new List<Entity>();
            public readonly List<PumpTrail> Queue = new List<PumpTrail>();
            public int[] Waits = new int[8];     // per gun trail: its place among those that wait for a pump, 0 = it does not wait
            public float LowM, HighM, CapacityM2, WantM2, FedM2, AirC;
        }

        /// <summary>What the rules need to know of a trail besides its shape.</summary>
        private sealed class TrailFacts
        {
            public Area Area;
            public int Index = -1;       // in Area.Trails, -1 = no machine drives on it (a glade)
            public byte Band;
            public float Grade;
            public bool Lift;
            public float2 Start;
            public bool Guns, CatTrack;
            public float AreaM2;
            public int Rank;             // SkiSnowOrder, 0 = not ordered
        }

        private TrailSystem m_Trails;
        private SkiRunCatalogSystem m_Catalog;
        private SkiRunOwnershipSystem m_Ownership;
        private SkiPrefabCatalogSystem m_PrefabCatalog;
        private OffSeasonStaffSystem m_OffSeason;
        private SkiResortAttractivenessSystem m_Attractiveness;   // GroomDemandOf: what each open trail is worth now
        private PrefabSystem m_Prefabs;
        private CitySystem m_City;
        private TimeSystem m_Time;
        private SimulationSystem m_Simulation;
        private EntityQuery m_ServiceBuildings;
        private ComponentLookup<PrefabRef> m_PrefabRO;
        private ComponentLookup<Building> m_BuildingRO;
        private ComponentLookup<Game.Objects.Transform> m_TransformRO;   // no wait on the move jobs: a building's pose is not theirs

        private readonly Dictionary<Entity, Area> m_Areas = new Dictionary<Entity, Area>();
        private readonly Dictionary<Entity, TrailFacts> m_Facts = new Dictionary<Entity, TrailFacts>();
        private readonly List<Unit> m_Units = new List<Unit>();
        private readonly List<Unit> m_Found = new List<Unit>();
        private readonly List<Unit> m_Ruins = new List<Unit>();   // destroyed ones: the hub's rows only
        private readonly List<float2> m_Tops = new List<float2>(), m_Bottoms = new List<float2>();
        private float[] m_Share = new float[16];
        private readonly HashSet<Entity> m_PisteAreas = new HashSet<Entity>(), m_OpenAreas = new HashSet<Entity>();   // the areas with a new piste, with an open run (new or 1.0.x): the last snow pass
        private bool m_OpenRead;

        private bool m_Game, m_Disabled;
        private bool m_HasGrace;         // the city entity holds SkiOperationsGrace
        private int m_LastFreeKey;
        private bool m_InForce, m_SeasonRead;   // in force: in some ski area (InForceFor: in one)
        private int m_ForceSig;                 // the areas in force
        private SkiSeasonSystem m_Seasons;
        private readonly List<Entity> m_SeasonAreas = new List<Entity>();
        private int m_TrailVersion = -1;
        private long m_CatalogRebuilds = -1L;
        private bool m_Rated;            // every trail has its rating (or the wait is over)
        private uint m_LoadFrame;
        private int m_Night = int.MinValue;
        private double m_BuildMsMax, m_PlanMsMax;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiRunCatalogSystem>();
            m_Ownership = World.GetOrCreateSystemManaged<SkiRunOwnershipSystem>();
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_OffSeason = World.GetOrCreateSystemManaged<OffSeasonStaffSystem>();
            m_Seasons = World.GetOrCreateSystemManaged<SkiSeasonSystem>();
            m_Attractiveness = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_City = World.GetOrCreateSystemManaged<CitySystem>();
            m_Time = World.GetOrCreateSystemManaged<TimeSystem>();
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_ServiceBuildings = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Game.City.CityServiceUpkeep>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Owner>(),
                },
            });
            m_PrefabRO = GetComponentLookup<PrefabRef>(isReadOnly: true);
            m_BuildingRO = GetComponentLookup<Building>(isReadOnly: true);
            m_TransformRO = GetComponentLookup<Game.Objects.Transform>(isReadOnly: true);
            m_MoneyRW = GetComponentLookup<Game.City.PlayerMoney>(isReadOnly: false);   // AccrualMeter.Debit
            Mod.Log.Info($"{nameof(SkiOperationsSystem)} created (grooming sheds and pump houses: who is groomed tonight, whose guns run)");
        }

        public override int GetUpdateInterval(SystemUpdatePhase phase) => PollFrames;

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Game = mode.IsGame();
            m_Disabled = false;
            m_Areas.Clear();
            m_Facts.Clear();
            m_Units.Clear();
            m_Ruins.Clear();
            m_UnitSig = 0UL;
            m_UnitVersion++;
            m_TrailVersion = -1;
            m_CatalogRebuilds = -1L;
            m_Rated = false;
            m_LoadFrame = m_Simulation.frameIndex;
            m_Night = int.MinValue;
            m_BuildMsMax = m_PlanMsMax = 0.0;
            m_InForce = m_SeasonRead = false;
            m_OpenRead = false;
            m_ForceSig = 0;
            m_HasGrace = false;
            m_LastFreeKey = 0;
            m_Meter.Load(mode == GameMode.Game);   // its charge fold was flushed in OnGamePreload
            CoverageOff();
            Revision++;
            if (!m_Game)
                return;
            try
            {
                Entity city = m_City.City;
                bool newCity = purpose == Purpose.NewGame;
                if (city != Entity.Null && EntityManager.TryGetComponent(city, out SkiOperationsGrace grace) && !newCity)
                {
                    m_HasGrace = true;
                    m_LastFreeKey = grace.m_LastFreeKey;
                }
                else if (newCity)
                    StoreGrace(city, OperationsRules.FirstValue(true, 0));
                SkiLog.Armed(Tag, $"{Tag}: ARMED, a shed grooms {GroomCapacityRules.NightBudgetM:F0} m of driving a groomer and night (work = area / " +
                                  $"{GroomCapacityRules.WorkWidthM:F0} m), a pump feeds {SnowCapacityRules.PumpM2 / 10000f:F0} ha at -4 C; " +
                                  (m_HasGrace ? m_LastFreeKey == OperationsRules.NeverFree ? "this city needs the buildings from its start"
                                                                                          : $"this city is free up to season {m_LastFreeKey}"
                                              : "a save from before the buildings: free until the next season"));
            }
            catch (Exception ex)
            {
                Fail(ex);
            }
        }

        /// <summary>One write per city, on its own entity (it has no prefab: LeftoverRecords.Query leaves it out).</summary>
        private void StoreGrace(Entity city, int lastFreeKey)
        {
            if (city == Entity.Null)
                return;
            var v = new SkiOperationsGrace(lastFreeKey);
            if (EntityManager.HasComponent<SkiOperationsGrace>(city))
                EntityManager.SetComponentData(city, v);   // perf-sync-ok: once per city
            else
                EntityManager.AddComponentData(city, v);   // perf-sync-ok: once per city
            m_HasGrace = true;
            m_LastFreeKey = lastFreeKey;
        }

        private void Fail(Exception ex)
        {
            m_Disabled = true;
            m_InForce = false;           // nothing is limited then: the resort runs as before the buildings
            Revision++;
            Mod.Log.Error($"{Tag} !!! failed, grooming and snowmaking run without limits until the next load: {ex}");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiOperationsSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Game || m_Disabled)
                return;
            Charge();
            try
            {
                ReadSeason();
                if (m_UnitSig == 0UL)
                    ReadBuildings();     // once per load, also in the free season: AppendUnits
                if (!m_InForce)
                    return;
                Refresh();
                int night = Tonight();
                if (night == m_Night || !m_Rated)
                    return;
                m_Night = night;
                foreach (Area a in m_Areas.Values)
                    LogNight(a);
            }
            catch (Exception ex)
            {
                Fail(ex);
            }
        }

        /// <summary>Each area's season key against the last free one. A save from before the buildings stores the latest season one of its
        /// areas is in by the map's own dates, once (<paramref name="store"/>: from the simulation only). The player's months do not count
        /// here: a change made while the loaded city is still paused must not buy a free winter.</summary>
        private void ReadSeason(bool store = true)
        {
            m_Seasons.Areas(m_SeasonAreas);
            if (!m_HasGrace)
            {
                if (!store)
                    return;
                int latest = m_Seasons.ClimateKey;
                for (int i = 0; i < m_SeasonAreas.Count; i++)
                    latest = Math.Max(latest, m_Seasons.AutomaticKeyOf(m_SeasonAreas[i]));
                StoreGrace(m_City.City, OperationsRules.FirstValue(false, latest));
                if (!m_HasGrace)
                    return;
                Mod.Log.Info($"{Tag} [grace] stored: season {m_LastFreeKey} is free, grooming needs a shed and snowmaking a pump house from the next one on");
            }
            m_SeasonRead = true;
            int sig = 0;
            bool any = false;
            for (int i = 0; i < m_SeasonAreas.Count; i++)
            {
                if (!ForceOf(m_SeasonAreas[i]))
                    continue;
                any = true;
                unchecked { sig += (m_SeasonAreas[i].Index * 397 ^ m_SeasonAreas[i].Version) * 31 + 1; }
            }
            if (any == m_InForce && sig == m_ForceSig)
                return;
            m_InForce = any;
            m_ForceSig = sig;
            ForgetLooks();
            Revision++;
            Mod.Log.Info($"{Tag} [grace] season {m_Seasons.ClimateKey}, last free {(m_LastFreeKey == OperationsRules.NeverFree ? "none" : m_LastFreeKey.ToString())}: " +
                         (any ? "grooming needs a shed, snowmaking a pump house (in the areas whose next season has opened)" : "no building needed"));
        }

        private bool ForceOf(Entity sign) => OperationsRules.InForceFor(m_LastFreeKey, m_Seasons.KeyOf(sign), m_Seasons.ClimateKey);

        /// <summary>Snowcats work in the ski area tonight, by the season alone (SkiSeasonSystem.GroomsTonight): the snow model, the tours of the
        /// sheds and the machines on the tracks all ask here.</summary>
        internal bool GroomsTonight(Entity gate) =>
            m_Seasons.GroomsTonight(gate, gate == Entity.Null ? OffSeasonRules.TrailOpen(m_OpenRead, m_PisteAreas.Count > 0, m_OpenAreas.Count > 0)
                                                              : OffSeasonRules.TrailOpen(m_OpenRead, m_PisteAreas.Contains(gate), m_OpenAreas.Contains(gate)));

        private int Tonight() =>
            OperationsRules.NightOf(SkiDayRules.DayKey(m_Time.year, m_Time.normalizedDate, m_Time.daysPerYear), SkiDayRules.HourOf(m_Time.normalizedTime));

        // ------------------------------------------------------------------------------------------------ what the rules read

        /// <summary>Everything up to date: the buildings, the trails' facts, the plans. Cheap when nothing moved.</summary>
        private void Refresh()
        {
            ReadBuildings();
            bool units = m_UnitsMoved;
            m_UnitsMoved = false;
            bool trails = ReadTrails();
            if (units || trails)
            {
                ForgetLooks();
                foreach (Unit u in m_Units)
                    AreaAt(u.Gate);      // an area of buildings alone, too
            }
            foreach (Area a in m_Areas.Values)
            {
                if (units || trails)
                    TakeUnits(a);
                Plan(a);
            }
        }

        private Area AreaAt(Entity gate)
        {
            if (!m_Areas.TryGetValue(gate, out Area a))
                m_Areas[gate] = a = new Area { Gate = gate };
            return a;
        }

        private ulong m_UnitSig;
        private bool m_UnitsMoved;       // since the last Refresh
        private int m_UnitVersion;

        /// <summary>The placed sheds and pump houses. m_UnitsMoved and m_UnitVersion tell when one came, went, moved, or has another count.</summary>
        private void ReadBuildings()
        {
            m_Found.Clear();
            m_Ruins.Clear();
            HashSet<Entity> prefabs = m_PrefabCatalog.OperationsPrefabSet;
            ulong sig = SkiRunRatingRules.FnvOffset;
            if (prefabs.Count > 0 && !m_ServiceBuildings.IsEmptyIgnoreFilter)
            {
                m_PrefabRO.Update(this);
                m_BuildingRO.Update(this);
                m_TransformRO.Update(this);
                using (NativeArray<Entity> found = m_ServiceBuildings.ToEntityArray(Allocator.Temp))   // perf-sync-ok: no enableable type, no change filter: no wait
                    for (int i = 0; i < found.Length; i++)
                    {
                        Entity b = found[i];
                        if (!m_PrefabRO.TryGetComponent(b, out PrefabRef pr))
                            continue;
                        Entity prefab = pr.m_Prefab;
                        if (!prefabs.Contains(prefab) || !TryDoor(b, prefab, out Game.Objects.Transform at, out float2 door))
                            continue;
                        bool shed = m_Prefabs.GetPrefabName(prefab) == SkiCatalog.Names.GroomingShed;
                        int count = shed ? EntityManager.TryGetComponent(b, out SkiGroomingShed s) ? s.m_Groomers : 1
                                         : EntityManager.TryGetComponent(b, out SkiPumpHouse p) ? p.m_Pumps : 1;
                        if (!m_Ownership.TryNearestGateEntity(door, out Entity gate, out _))
                            gate = Entity.Null;
                        var u = new Unit
                        {
                            Building = b, Gate = gate, At = at, Door = door, Shed = shed,
                            Count = shed ? GroomCapacityRules.ClampGroomers(count) : SnowCapacityRules.ClampPumps(count), On = IsOn(b),
                        };
                        u.Resting = !u.On && m_OffSeason.IsClosedByResort(b);
                        sig = Mix(Mix(sig, b), gate);
                        if (EntityManager.HasComponent<Destroyed>(b))
                        {
                            m_Ruins.Add(u);
                            sig = SkiRunRatingRules.Mix(sig, 99u);
                            continue;
                        }
                        m_Found.Add(u);
                        sig = SkiRunRatingRules.Mix(SkiRunRatingRules.Mix(sig, math.asuint(door.x)), math.asuint(door.y));
                        sig = SkiRunRatingRules.Mix(SkiRunRatingRules.Mix(sig, (uint)(u.Count | (u.On ? 16 : 0) | (u.Resting ? 32 : 0))), math.asuint(at.m_Position.y));
                    }
            }
            if (sig == m_UnitSig)
                return;
            m_UnitSig = sig;
            m_UnitsMoved = true;
            m_UnitVersion++;
            m_Units.Clear();
            m_Units.AddRange(m_Found);
        }

        /// <summary>A switched-off building does nothing, and one that needs power and gets none does nothing. The two prefabs of 1.2 need no
        /// power: without the component nothing is read, so the main thread waits for no power job.</summary>
        private bool IsOn(Entity building)
        {
            if (m_BuildingRO.TryGetComponent(building, out Building data) && BuildingUtils.CheckOption(data, BuildingOption.Inactive))
                return false;
            return !EntityManager.HasComponent<ElectricityConsumer>(building) ||
                   !EntityManager.TryGetComponent(building, out ElectricityConsumer power) ||   // perf-sync-ok: neither prefab takes power, so this never runs today
                   power.m_WantedConsumption <= 0 || power.m_FulfilledConsumption > 0;
        }

        /// <summary>The front of a building's lot: the shed's doors open there.</summary>
        private bool TryDoor(Entity building, Entity prefab, out Game.Objects.Transform t, out float2 door)
        {
            door = default;
            if (!m_TransformRO.TryGetComponent(building, out t))
                return false;
            door = EntityManager.TryGetComponent(prefab, out BuildingData data) ? BuildingUtils.CalculateFrontPosition(t, data.m_LotSize.y).xz : t.m_Position.xz;
            return true;
        }

        private static ulong Mix(ulong h, Entity e) => SkiRunRatingRules.Mix(SkiRunRatingRules.Mix(h, (uint)e.Index), (uint)e.Version);

        /// <summary>The trails by ski area with their ratings. True when a trail or a rating changed.</summary>
        private bool ReadTrails()
        {
            if (m_Trails.Version == m_TrailVersion && m_Catalog.Rebuilds == m_CatalogRebuilds && m_Rated)
                return false;
            m_CatalogRebuilds = m_Catalog.Rebuilds;
            m_TrailVersion = m_Trails.Version;
            foreach (Area a in m_Areas.Values)
            {
                a.Trails.Clear();
                a.Facts.Clear();
                a.TrailSig = SkiRunRatingRules.FnvOffset;
            }
            m_Facts.Clear();
            m_Trails.LiftStations(m_Tops, m_Bottoms);
            int waiting = 0;
            foreach (TrailSystem.Entry t in m_Trails.Trails())
            {
                if (t.Trail.m_Kind == TrailRules.TrailBowl)
                    continue;   // no guns, no groomer, no machine
                bool rated = m_Catalog.TryGetRating(t.Entity, out _, out sbyte band, out _, out _);
                float grade = rated && m_Catalog.TryGetRow(t.Entity, out SkiRunCatalogSystem.RunRow row) ? row.GradePct : 0f;
                if (!rated || band < 0)
                    band = t.Trail.m_Rating > 0 && t.Trail.m_Rating <= (byte)SlopeBand.DoubleBlack ? (sbyte)t.Trail.m_Rating : (sbyte)SlopeBand.Blue;
                if (!rated)
                    waiting++;
                Area a = AreaAt(t.Gate);
                if (a.TrailSig == 0UL)
                    a.TrailSig = SkiRunRatingRules.FnvOffset;
                float2 start = t.Shape.Pos[0];
                RunFeatures f = TrailRules.FeaturesOf(t.Trail.m_Kind, t.Trail.m_Flags);
                float areaM2 = TrailRules.AreaM2(t.Shape);
                var facts = new TrailFacts
                {
                    Area = a, Band = (byte)band, Grade = grade, Start = start, Lift = NearAny(m_Tops, start) || NearAny(m_Tops, t.Shape.Pos[t.Shape.Count - 1]),
                    Guns = f.Snowmaking, CatTrack = f.IsCatTrack, AreaM2 = areaM2,
                    Rank = EntityManager.TryGetComponent(t.Entity, out SkiSnowOrder order) ? math.max(0, order.m_Rank) : 0,
                };
                m_Facts[t.Entity] = facts;
                bool needs = OperationsRules.AsksForGroomer(t.Trail.m_Kind, t.Trail.m_Flags);
                if (!needs && m_Trails.IsGladeTrail(t.Entity))
                    continue;   // trees stand on it
                facts.Index = a.Trails.Count;
                a.Trails.Add(t.Entity);
                var g = new GroomTrail
                {
                    Id = t.Entity.Index, Shape = t.Shape, AreaM2 = areaM2, Band = (byte)band, Grade = grade, NeedsGroomer = needs,
                    IntervalDays = needs ? TrailSnowRules.GroomIntervalDays(TrailSnowRules.PlanOf(t.Trail.m_Flags)) : 0,
                };
                a.Facts.Add(g);
                a.TrailSig = Mix(a.TrailSig, t.Entity, g);
            }
            bool was = m_Rated;
            m_Rated |= waiting == 0 || m_Simulation.frameIndex - m_LoadFrame > RatingWaitFrames;
            if (m_Rated && !was)
                Revision++;
            return true;
        }

        private static bool NearAny(List<float2> points, float2 p)
        {
            foreach (float2 q in points)
                if (math.distancesq(p, q) <= SkiCarrierRules.BottomReachM * SkiCarrierRules.BottomReachM)
                    return true;
            return false;
        }

        private static ulong Mix(ulong h, Entity e, in GroomTrail g)
        {
            h = Mix(h, e);
            h = SkiRunRatingRules.Mix(h, (uint)(g.Band | (g.IntervalDays << 8) | (g.NeedsGroomer ? 1 << 16 : 0)));
            h = SkiRunRatingRules.Mix(h, math.asuint(g.Grade));
            for (int i = 0; i < g.Shape.Count; i++)
            {
                h = SkiRunRatingRules.Mix(h, math.asuint(g.Shape.Pos[i].x));
                h = SkiRunRatingRules.Mix(h, math.asuint(g.Shape.Pos[i].y));
                h = SkiRunRatingRules.Mix(h, math.asuint(g.Shape.Width[i]));
            }
            return h;
        }

        private void TakeUnits(Area a)
        {
            a.Sheds.Clear();
            a.Doors.Clear();
            a.PumpHouses = a.Pumps = a.ShedsOff = a.PumpHousesOff = a.ShedsResting = a.PumpHousesResting = 0;
            ulong sig = SkiRunRatingRules.FnvOffset;
            foreach (Unit u in m_Units)
            {
                if (u.Gate != a.Gate)
                    continue;
                if (!u.On)
                {
                    if (u.Shed && u.Resting)
                        a.ShedsResting++;
                    else if (u.Shed)
                        a.ShedsOff++;
                    else if (u.Resting)
                        a.PumpHousesResting++;
                    else
                        a.PumpHousesOff++;
                    continue;
                }
                if (!u.Shed)
                {
                    a.PumpHouses++;
                    a.Pumps += u.Count;
                    continue;
                }
                a.Sheds.Add(u);
                a.Doors.Add(new GroomShed { Door = u.Door, Groomers = u.Count });
                sig = SkiRunRatingRules.Mix(SkiRunRatingRules.Mix(Mix(sig, u.Building), math.asuint(u.Door.x)), math.asuint(u.Door.y));
                sig = SkiRunRatingRules.Mix(sig, (uint)u.Count);
            }
            a.ShedSig = sig;
        }

        /// <summary>The network of an area when a trail changed, the plan when it or a shed did.</summary>
        private void Plan(Area a)
        {
            if (a.Net == null || a.NetSig != a.TrailSig)
            {
                long t0 = Stopwatch.GetTimestamp();
                a.Net = GroomNetwork.Build(a.Facts);
                a.NetSig = a.TrailSig;
                a.Plan = null;
                double ms = SkiFrameCost.Ms(t0);
                m_BuildMsMax = Math.Max(m_BuildMsMax, ms);
                SkiLog.OnChange($"{Tag}.net.{a.Gate.Index}", $"{Tag} [trails] ski area {SkiLog.Ent(a.Gate)}: {a.Net.TrailCount} trail(s) a snowcat can drive on, " +
                                                             $"{a.Net.Order.Length} to groom, in {a.Net.ComponentCount} joined part(s)");
            }
            if (a.Plan != null && a.PlanSig == a.ShedSig)
                return;
            long t1 = Stopwatch.GetTimestamp();
            GroomCapacityRules.Keep(a.Net, a.Doors);
            a.Plan = GroomCapacityRules.Assign(a.Net, a.Doors);
            a.PlanSig = a.ShedSig;
            a.Tours = null;
            a.Routed = GroomCapacityRules.Routed(a.Net, a.Doors);
            m_PlanMsMax = Math.Max(m_PlanMsMax, SkiFrameCost.Ms(t1));
            ForgetLooks();
            Revision++;
            if (m_Rated && InForceFor(a.Gate) && m_Night != int.MinValue)
                LogNight(a);
        }

        private void LogNight(Area a)
        {
            if (!InForceFor(a.Gate) || a.Plan == null || (a.Net.Order.Length == 0 && a.Sheds.Count == 0 && a.Pumps == 0))
                return;
            int groomers = 0;
            foreach (Unit u in a.Sheds)
                groomers += u.Count;
            Mod.Log.Info($"{Tag} [night] {m_Night}, ski area {SkiLog.Ent(a.Gate)}: {a.Sheds.Count} shed(s) with {groomers} groomer(s) do {a.Plan.DoneHa:F1} of " +
                         $"{a.Plan.NeedHa:F1} ha; {a.PumpHouses} pump house(s) with {a.Pumps} pump(s), at the last pass {a.FedM2 / 10000f:F1} of " +
                         $"{a.WantM2 / 10000f:F1} ha fed at {a.AirC:F1} C; network at most {m_BuildMsMax:F2} ms, plan {m_PlanMsMax:F2} ms");
        }

        // ------------------------------------------------------------------------------------------------ into the snow model

        /// <summary>Sets the limits of every trail model for the pass that follows (TrailSnowSystem.Pass, before it steps them): tonight's
        /// grooming window, the part of the guns that has water, and no free groomer snow. During the grace everything is open.</summary>
        internal void Feed(Dictionary<Entity, TrailSnowModel> models, SkiSnowInjectionSystem oldRuns, in TrailSnowEnv env)
        {
            m_PisteAreas.Clear();
            m_OpenAreas.Clear();
            foreach (KeyValuePair<Entity, TrailSnowModel> kv in models)
            {
                if (!kv.Value.Features.IsPiste)
                    continue;
                Entity gate = m_Seasons.AreaOf(kv.Key);
                m_PisteAreas.Add(gate);
                if (kv.Value.State == RunSnowState.Open)
                    m_OpenAreas.Add(gate);
            }
            oldRuns.AddOpenAreas(m_OpenAreas);
            m_OpenRead = true;
            try
            {
                if (m_Game && !m_Disabled)
                    ReadSeason();
                if (m_InForce && !m_Disabled)
                    Refresh();
                if (!m_InForce || m_Disabled)
                {
                    foreach (TrailSnowModel m in models.Values)
                        NoLimits(m);
                    return;
                }
                int night = Tonight();
                foreach (Area a in m_Areas.Values)
                {
                    a.GunTrails.Clear();
                    a.Queue.Clear();
                    a.SnowToGroom = false;
                    a.LowM = float.PositiveInfinity;
                    a.HighM = float.NegativeInfinity;
                }
                foreach (KeyValuePair<Entity, TrailSnowModel> kv in models)
                {
                    TrailSnowModel m = kv.Value;
                    m_Facts.TryGetValue(kv.Key, out TrailFacts t);
                    if (!InForceFor(t != null ? t.Area.Gate : m_Seasons.AreaOf(kv.Key)))
                    {
                        NoLimits(m);     // its area is still in its free season
                        continue;
                    }
                    m.FreeTopUp = false;
                    m.BilledAtBuildings = true;
                    // a cat track is a road: groomed without a shed
                    m.GroomLimited = !m.Features.IsCatTrack;
                    m.GroomFromM = m.GroomToM = 0f;
                    bool planned = m.GroomLimited && m_Rated && t != null && t.Index >= 0 && t.Area.Plan != null;
                    m.GroomShare = !m.GroomLimited ? 1f : planned ? t.Area.Plan.Share[t.Index] : 0f;   // the bill
                    if (planned && t.Area.Facts[t.Index].NeedsGroomer && m.MeanDepthM >= TrailSnowRules.GroomMinDepthM)
                        t.Area.SnowToGroom = true;
                    if (planned && t.Area.Plan.Share[t.Index] > 0f && t.Area.Net.DueOn(t.Area.Net.OfInput[t.Index], night))
                    {
                        m.GroomFromM = t.Area.Plan.FromM[t.Index];
                        m.GroomToM = t.Area.Plan.ToM[t.Index];
                    }
                    if (!m.Features.Snowmaking || t == null)
                    {
                        m.GunShare = m.Features.Snowmaking ? 0f : 1f;
                        continue;
                    }
                    Area a = t.Area;
                    a.GunTrails.Add(kv.Key);
                    a.LowM = math.min(a.LowM, m.BottomY);
                    a.HighM = math.max(a.HighM, m.TopY);
                    a.Queue.Add(new PumpTrail
                    {
                        Id = kv.Key.Index, AreaM2 = m.PlanAreaM2, WantM2 = m.WantAreaM2, CatTrack = m.Features.IsCatTrack, Lift = t.Lift, Band = t.Band, Grade = t.Grade,
                        Start = t.Start, Rank = t.Rank, UnderBar = OperationsRules.UnderBar(m.State == RunSnowState.Open, m.OpenShare, RunSnowRules.OpenAtShare),
                    });
                }
                foreach (Area a in m_Areas.Values)
                {
                    int n = a.Queue.Count;
                    if (m_Share.Length < n)
                        m_Share = new float[n * 2];
                    a.AirC = n > 0 ? env.AirAtBaseC - ((a.LowM + a.HighM) * 0.5f - env.BaseHeight) * env.LapsePerM : float.NaN;
                    a.CapacityM2 = n > 0 ? SnowCapacityRules.CapacityM2(a.Pumps, a.AirC) : 0f;
                    a.FedM2 = SnowCapacityRules.Assign(a.Queue, a.CapacityM2, m_Share);
                    if (a.Waits.Length < n)
                        a.Waits = new int[n * 2];
                    SnowCapacityRules.Waiting(a.Queue, m_Share, a.Waits);
                    a.WantM2 = 0f;
                    for (int i = 0; i < n; i++)
                    {
                        a.WantM2 += a.Queue[i].WantM2;
                        models[a.GunTrails[i]].GunShare = m_Share[i];
                    }
                }
            }
            catch (Exception ex)
            {
                Fail(ex);
                foreach (TrailSnowModel m in models.Values)
                    NoLimits(m);
            }
        }

        private static void NoLimits(TrailSnowModel m)
        {
            m.FreeTopUp = true;
            m.GroomLimited = false;
            m.GroomShare = 1f;
            m.GunShare = 1f;
            m.BilledAtBuildings = false;
        }
    }
}
