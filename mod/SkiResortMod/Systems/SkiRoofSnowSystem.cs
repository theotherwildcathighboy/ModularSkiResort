// The roofs of our buildings carry as much snow as the ground beside them (RoofSnowRules). The game whitens every building from the city's
// temperature alone (WetnessSystem), so a lodge high on the mountain stays bare in deep snow.
// Phase and interval are load-bearing: UpdateAfter<WetnessSystem> at its interval of 256, so the game's own step is never seen.
// Only our building prefabs. Other buildings are read, never written: a few of them show what the game itself would put on a roof. No wait:
// the building scan and the write run in Burst jobs, and a pass reads the scan of the pass before.
// The two snow values go together with SkiSeasonDressSystem (DressOf). Nothing is saved but the game's own Surface component. The ground of the
// Ski Bus Station stays plowed: it has a Surface of its own (FindPlowed), and PlowJob clears it.
// Logs: ARMED, [snow] when the cover moved, one [cost] line per load, "!!!" turns it off. Engine notes: EngineNotes/SkiRoofSnowSystem.md

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Prefabs;
using Game.Tools;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Surface = Game.Objects.Surface;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRoofSnowSystem : GameSystemBase
    {
        private const string Tag = "Roofs";
        private const int WetnessInterval = 256;   // must match WetnessSystem's interval or the anchored offset is not inherited
        private const int SampleCount = 15;        // buildings that are not ours, one per chunk: their median is the game's own value
        private const int CostPasses = 32;
        private const int LogStep = 32;            // a [snow] line when the mean cover moved by this many steps of 255

        private struct Found
        {
            public Entity Building, Prefab;
            public float2 Xz, Right;   // the center and the local x axis in plan
        }

        private struct Write
        {
            public Entity Building;
            public byte Roof;
            public RoofDress Dress;
            public RoofWrite Kind;
        }

        /// <summary>The piece of a mid station at an angle takes the values of its station.</summary>
        private struct Copy
        {
            public Entity From, To;
        }

        private SkiPrefabCatalogSystem m_Catalog;
        private SkiSnowInjectionSystem m_Ground;
        private SkiSeasonDressSystem m_Dress;
        private MidStationSystem m_Mid;
        private PrefabSystem m_Prefabs;
        private EntityQuery m_Buildings, m_ObjectPrefabs;

        private NativeParallelHashSet<Entity> m_Ours;
        private NativeList<Found> m_Found;
        private NativeList<Entity> m_Others;
        private NativeList<Write> m_Writes;
        private NativeList<Copy> m_Copies;
        private NativeArray<int> m_City;   // the game's own two values, from the last write job that saw another building. -1: not known yet
        private JobHandle m_Jobs;

        private Dictionary<Entity, RoofState> m_Roofs = new Dictionary<Entity, RoofState>(), m_RoofsNext = new Dictionary<Entity, RoofState>();
        private readonly Dictionary<Entity, float2> m_LotHalf = new Dictionary<Entity, float2>();   // per prefab, meters
        private Entity m_Plowed, m_PlowedLot;   // the prefabs RoofSnowRules.PlowedPrefab and of its building. Null: not loaded
        private bool m_Armed, m_Scanned;
        private ErrorLatch m_Error;
        private int m_CostCount, m_LastMean = -1, m_LastSnowy = -1, m_LastCount = -1;
        private double m_CostSum, m_CostMax;
        private readonly FoldedLog m_Log = new FoldedLog(Tag + " [snow]: ", "cover line(s)", 10f);

        /// <summary>Our buildings of the last pass, and those with snow of ours (dev / bridge).</summary>
        public int BuildingsNow { get; private set; }
        public int SnowyNow { get; private set; }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Catalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_Ground = World.GetOrCreateSystemManaged<SkiSnowInjectionSystem>();
            m_Dress = World.GetOrCreateSystemManaged<SkiSeasonDressSystem>();
            m_Mid = World.GetOrCreateSystemManaged<MidStationSystem>();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_ObjectPrefabs = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<ObjectData>());
            m_Buildings = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Game.Buildings.Building>(),
                    ComponentType.ReadOnly<PrefabRef>(),
                    ComponentType.ReadOnly<Transform>(),
                },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            GetEntityTypeHandle();
            GetComponentTypeHandle<PrefabRef>(true);
            GetComponentTypeHandle<Transform>(true);
            GetComponentLookup<Surface>(false);
            GetComponentLookup<PrefabRef>(true);
            GetBufferLookup<Game.Objects.SubObject>(true);
            m_Ours = new NativeParallelHashSet<Entity>(64, Allocator.Persistent);
            m_Found = new NativeList<Found>(64, Allocator.Persistent);
            m_Others = new NativeList<Entity>(SampleCount, Allocator.Persistent);
            m_Writes = new NativeList<Write>(64, Allocator.Persistent);
            m_Copies = new NativeList<Copy>(4, Allocator.Persistent);
            m_City = new NativeArray<int>(2, Allocator.Persistent);
            Mod.Log.Info($"{nameof(SkiRoofSnowSystem)} created");
        }

        protected override void OnDestroy()
        {
            m_Jobs.Complete();
            m_Ours.Dispose();
            m_Found.Dispose();
            m_Others.Dispose();
            m_Writes.Dispose();
            m_Copies.Dispose();
            m_City.Dispose();
            base.OnDestroy();
        }

        /// <summary>Must equal WetnessSystem's 256: UpdateSystem inherits an anchor's offset only when the intervals match.</summary>
        public override int GetUpdateInterval(SystemUpdatePhase phase) => WetnessInterval;

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Jobs.Complete();
            m_Found.Clear();
            m_Others.Clear();
            m_Writes.Clear();
            m_Roofs.Clear();
            m_LotHalf.Clear();
            m_Plowed = m_PlowedLot = Entity.Null;
            m_City[0] = m_City[1] = -1;
            m_Scanned = false;
            m_CostCount = 0;
            m_CostSum = m_CostMax = 0.0;
            m_LastMean = m_LastSnowy = m_LastCount = -1;
            BuildingsNow = SnowyNow = 0;
            m_Log.Reset();
            m_Armed = mode == GameMode.Game;
            if (m_Armed)
                FindPlowed();
            if (m_Armed)
                SkiLog.Armed(Tag, $"{Tag}: ARMED (our buildings carry the ground's snow: bare under {RoofSnowRules.FromM:F2} m, white from " +
                                  $"{RoofSnowRules.FullM:F2} m, {RoofSnowRules.StepPerPass}/255 per pass; every {WetnessInterval} simulation steps, " +
                                  "right after the game's own write; a higher value of the game stays; " +
                                  $"without measured snow for {RoofSnowRules.HoldPasses} passes the cover goes down again)");
        }

        /// <summary>At a load, before the game makes another station: the plowed part gets a Surface of its own, else it takes that of its building. The game makes
        /// every such object from the archetype of its prefab, also the one on the cursor and the one a rebuild adds, so all of them have it from their first frame.
        /// The game makes that archetype again at every start. A part in the save that has no Surface gets one here.</summary>
        private void FindPlowed()
        {
            try
            {
                m_Plowed = PrefabLookup.Resolve(m_Prefabs, m_ObjectPrefabs, nameof(StaticObjectPrefab), RoofSnowRules.PlowedPrefab);
                m_PlowedLot = PrefabLookup.Resolve(m_Prefabs, m_ObjectPrefabs, nameof(BuildingPrefab), SkiCatalog.Names.BusStation);
                if (m_Plowed == Entity.Null || m_PlowedLot == Entity.Null)
                    return;
                ObjectData data = EntityManager.GetComponentData<ObjectData>(m_Plowed);
                bool has = false;
                if (data.m_Archetype.Valid)
                    using (NativeArray<ComponentType> types = data.m_Archetype.GetComponentTypes(Allocator.Temp))
                        foreach (ComponentType type in types)
                            has |= type.TypeIndex == ComponentType.ReadWrite<Surface>().TypeIndex;
                if (!has && data.m_Archetype.Valid)
                {
                    data.m_Archetype = PrefabLookup.With(EntityManager, data.m_Archetype, ComponentType.ReadWrite<Surface>());
                    has = data.m_Archetype.Valid;
                    if (has)
                        EntityManager.SetComponentData(m_Plowed, data);   // perf-sync-ok: once per load, a prefab entity
                }
                int added = 0, parts = AddSurfaces(ref added);
                Mod.Log.Info($"{Tag} [plowed]: {RoofSnowRules.PlowedPrefab} {(has ? "has its own snow values" : "!!! could not get its own snow values, new ones show the snow of their building")}; " +
                             $"{parts} in this city, {added} of them had none");
            }
            catch (Exception e)
            {
                m_Plowed = Entity.Null;
                Mod.Log.Error(e, $"{Tag} [plowed]: !!! the ground of the Ski Bus Stations shows snow until the next game load. Please report this stack");
            }
        }

        private int AddSurfaces(ref int added)
        {
            int parts = 0;
            var bare = new List<Entity>();
            using (NativeArray<Entity> buildings = m_Buildings.ToEntityArray(Allocator.Temp))   // perf-sync-ok: once per load
            using (NativeArray<PrefabRef> prefabs = m_Buildings.ToComponentDataArray<PrefabRef>(Allocator.Temp))   // perf-sync-ok: once per load
                for (int i = 0; i < buildings.Length; i++)
                {
                    if (prefabs[i].m_Prefab != m_PlowedLot || !EntityManager.TryGetBuffer(buildings[i], true, out DynamicBuffer<Game.Objects.SubObject> subs))
                        continue;
                    for (int k = 0; k < subs.Length; k++)
                    {
                        Entity part = subs[k].m_SubObject;
                        if (!EntityManager.TryGetComponent(part, out PrefabRef its) || !RoofSnowRules.IsPlowed(its.m_Prefab.Index, m_Plowed.Index))   // perf-sync-ok: once per load
                            continue;
                        parts++;
                        if (!EntityManager.HasComponent<Surface>(part))
                            bare.Add(part);
                    }
                }
            foreach (Entity part in bare)
                EntityManager.AddComponent<Surface>(part);   // perf-sync-ok: once per load
            added = bare.Count;
            return parts;
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiRoofSnowSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_Armed || (!ResortPresence.Present && m_Roofs.Count == 0))
                return;
            try
            {
                long t0 = Stopwatch.GetTimestamp();
                m_Jobs.Complete();   // perf-sync-ok: our own jobs of the pass before, 256 steps ago
                if (!m_Scanned)
                {
                    Scan(Dependency);
                    m_Jobs.Complete();   // perf-sync-ok: once per load, so that the first pass already knows our buildings
                }
                Plan(!m_Scanned);
                m_Copies.Clear();
                for (int i = 0; i < m_Mid.Bends.Count; i++)
                    m_Copies.Add(new Copy { From = m_Mid.Bends[i].Base, To = m_Mid.Bends[i].Prop });
                m_Scanned = true;
                JobHandle write = new WriteJob
                {
                    Others = m_Others.AsArray(),
                    Writes = m_Writes.AsArray(),
                    Copies = m_Copies.AsArray(),
                    City = m_City,
                    Surfaces = GetComponentLookup<Surface>(false),
                }.Schedule(Dependency);
                Dependency = m_Jobs = write;   // known at once: a fault in Scan must not leave a writer that nobody waits for
                Scan(write);
                Dependency = m_Jobs;
                Cost(SkiPerfMeter.TicksMs(Stopwatch.GetTimestamp() - t0));
            }
            catch (Exception e)
            {
                m_Armed = false;
                m_Error.Fail(nameof(SkiRoofSnowSystem), " - the roof snow stops until the next game load (roofs follow the city's weather). " +
                                                        "Please report this stack", e);
            }
        }

        /// <summary>The next pass's list of our buildings and the sample of others. It runs after the write job, which reads the sample. The plowed ground takes
        /// the new list at once: a station that was built a moment ago shows no snow either.</summary>
        private void Scan(JobHandle after)
        {
            m_Jobs = new ScanJob
            {
                EntityType = GetEntityTypeHandle(),
                PrefabType = GetComponentTypeHandle<PrefabRef>(true),
                TransformType = GetComponentTypeHandle<Transform>(true),
                Ours = OurPrefabs(),
                Found = m_Found,
                Others = m_Others,
            }.Schedule(m_Buildings, new ClearJob { Found = m_Found, Others = m_Others }.Schedule(after));
            if (m_Plowed != Entity.Null && m_PlowedLot != Entity.Null)
                m_Jobs = new PlowJob
                {
                    Found = m_Found, Lot = m_PlowedLot, Plowed = m_Plowed.Index, SubObjects = GetBufferLookup<Game.Objects.SubObject>(true),
                    Prefabs = GetComponentLookup<PrefabRef>(true), Surfaces = GetComponentLookup<Surface>(false),
                }.Schedule(m_Jobs);
        }

        private NativeParallelHashSet<Entity> OurPrefabs()
        {
            m_Ours.Clear();
            Add(m_Catalog.StationPrefabSet);
            Add(m_Catalog.LodgePrefabSet);
            Add(m_Catalog.DepotPrefabSet);
            Add(m_Catalog.SchoolPrefabSet);
            Add(m_Catalog.PatrolPrefabSet);
            Add(m_Catalog.OperationsPrefabSet);
            Add(m_Catalog.CannonPrefabSet);
            Add(m_Catalog.SignPrefabSet);
            return m_Ours;
        }

        private void Add(HashSet<Entity> prefabs)
        {
            foreach (Entity p in prefabs)
                m_Ours.Add(p);
        }

        /// <summary>Each building one step toward its ground, and the write list. A roof that stood at the load takes its value at once, a new
        /// one starts bare (RoofState.Step).</summary>
        private void Plan(bool load)
        {
            m_Writes.Clear();
            m_RoofsNext.Clear();
            bool cityKnown = m_City[0] >= 0 || m_Others.Length > 0;
            int snowy = 0, sum = 0;
            for (int i = 0; i < m_Found.Length; i++)
            {
                Found f = m_Found[i];
                if (!m_Roofs.TryGetValue(f.Building, out RoofState roof))
                    roof.Old = load;
                bool measured = m_Ground.TrySampleLotDepthM(f.Xz, f.Right, LotHalf(f.Prefab), out float depth);
                RoofWrite kind = roof.Step(RoofSnowRules.Cover(measured ? depth : float.NaN), cityKnown);
                m_RoofsNext[f.Building] = roof;
                if (roof.Snow > 0)
                    snowy++;
                sum += roof.Snow;
                if (kind != RoofWrite.None)
                    m_Writes.Add(new Write { Building = f.Building, Roof = (byte)roof.Snow, Dress = m_Dress.DressOf(f.Building), Kind = kind });
            }
            (m_Roofs, m_RoofsNext) = (m_RoofsNext, m_Roofs);
            BuildingsNow = m_Found.Length;
            SnowyNow = snowy;
            Log(snowy, m_Found.Length > 0 ? sum / m_Found.Length : 0);
        }

        /// <summary>Half a building prefab's lot in meters (cells of 8 m). Zero without a lot: the one texel under the center counts.</summary>
        private float2 LotHalf(Entity prefab)
        {
            if (!m_LotHalf.TryGetValue(prefab, out float2 half))
            {
                if (EntityManager.HasComponent<BuildingData>(prefab))
                    half = (float2)EntityManager.GetComponentData<BuildingData>(prefab).m_LotSize * 4f;
                m_LotHalf[prefab] = half;
            }
            return half;
        }

        private void Log(int snowy, int mean)
        {
            if (m_LastMean >= 0 && math.abs(mean - m_LastMean) < LogStep && snowy > 0 == m_LastSnowy > 0 && BuildingsNow == m_LastCount)
            {
                m_Log.Tick();
                return;
            }
            m_LastMean = mean;
            m_LastSnowy = snowy;
            m_LastCount = BuildingsNow;
            m_Log.Offer($"{snowy} of {BuildingsNow} building(s) with snow from the ground, mean cover {mean}/255 " +
                        $"(the game's own value {m_City[0]}/255, accumulated {m_City[1]}/255; -1: not known yet)", false, mean);
        }

        private void Cost(double ms)
        {
            if (m_CostCount >= CostPasses || BuildingsNow == 0)
                return;
            m_CostSum += ms;
            m_CostMax = math.max(m_CostMax, ms);
            if (++m_CostCount == CostPasses)
                Mod.Log.Info($"{Tag} [cost]: main thread {m_CostSum / CostPasses:F3} ms mean, {m_CostMax:F3} ms max per pass over {CostPasses} passes, " +
                             $"one pass every {WetnessInterval} simulation steps, {BuildingsNow} building(s) of ours; the scan and the write run in jobs");
        }

        /// <summary>No snow on the ground object of the stations in the list. A station without that object is left alone.</summary>
        [BurstCompile]
        private struct PlowJob : IJob
        {
            [ReadOnly] public NativeList<Found> Found;
            public Entity Lot;
            public int Plowed;
            [ReadOnly] public BufferLookup<Game.Objects.SubObject> SubObjects;
            [ReadOnly] public ComponentLookup<PrefabRef> Prefabs;
            public ComponentLookup<Surface> Surfaces;

            public void Execute()
            {
                for (int i = 0; i < Found.Length; i++)
                {
                    if (Found[i].Prefab != Lot || !SubObjects.TryGetBuffer(Found[i].Building, out DynamicBuffer<Game.Objects.SubObject> subs))
                        continue;
                    for (int k = 0; k < subs.Length; k++)
                    {
                        Entity part = subs[k].m_SubObject;
                        if (!Prefabs.TryGetComponent(part, out PrefabRef its) || !RoofSnowRules.IsPlowed(its.m_Prefab.Index, Plowed) || !Surfaces.TryGetComponent(part, out Surface s))
                            continue;
                        RoofSnowRules.Plow(ref s.m_SnowAmount, ref s.m_AccumulatedSnow);
                        Surfaces[part] = s;
                    }
                }
            }
        }

        [BurstCompile]
        private struct ClearJob : IJob
        {
            public NativeList<Found> Found;
            public NativeList<Entity> Others;

            public void Execute()
            {
                Found.Clear();
                Others.Clear();
            }
        }

        /// <summary>Our buildings with their places, and the first building of each of the first chunks without one of ours.</summary>
        [BurstCompile]
        private struct ScanJob : IJobChunk
        {
            [ReadOnly] public EntityTypeHandle EntityType;
            [ReadOnly] public ComponentTypeHandle<PrefabRef> PrefabType;
            [ReadOnly] public ComponentTypeHandle<Transform> TransformType;
            [ReadOnly] public NativeParallelHashSet<Entity> Ours;
            public NativeList<Found> Found;
            public NativeList<Entity> Others;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Entity> entities = chunk.GetNativeArray(EntityType);
                NativeArray<PrefabRef> prefabs = chunk.GetNativeArray(ref PrefabType);
                NativeArray<Transform> transforms = chunk.GetNativeArray(ref TransformType);
                bool sampled = Others.Length >= SampleCount;
                for (int i = 0; i < prefabs.Length; i++)
                {
                    if (Ours.Contains(prefabs[i].m_Prefab))
                        Found.Add(new Found
                        {
                            Building = entities[i], Prefab = prefabs[i].m_Prefab, Xz = transforms[i].m_Position.xz,
                            Right = math.normalizesafe(math.mul(transforms[i].m_Rotation, new float3(1f, 0f, 0f)).xz, new float2(1f, 0f)),
                        });
                    else if (!sampled)
                    {
                        Others.Add(entities[i]);
                        sampled = true;
                    }
                }
            }
        }

        /// <summary>The game's own two values (the median of the sample; an empty sample keeps the last ones), then our roofs. A building
        /// without its own Surface is left out.</summary>
        [BurstCompile]
        private struct WriteJob : IJob
        {
            [ReadOnly] public NativeArray<Entity> Others;
            [ReadOnly] public NativeArray<Write> Writes;
            [ReadOnly] public NativeArray<Copy> Copies;
            public NativeArray<int> City;
            public ComponentLookup<Surface> Surfaces;

            public void Execute()
            {
                var snow = new NativeList<byte>(Others.Length, Allocator.Temp);
                var accumulated = new NativeList<byte>(Others.Length, Allocator.Temp);
                for (int i = 0; i < Others.Length; i++)
                    if (Surfaces.TryGetComponent(Others[i], out Surface s))
                    {
                        snow.Add(s.m_SnowAmount);
                        accumulated.Add(s.m_AccumulatedSnow);
                    }
                snow.Sort();
                accumulated.Sort();
                if (snow.Length > 0)
                {
                    City[0] = snow[snow.Length / 2];
                    City[1] = accumulated[accumulated.Length / 2];
                }
                for (int i = 0; i < Writes.Length; i++)
                {
                    Write w = Writes[i];
                    if (!Surfaces.TryGetComponent(w.Building, out Surface s) ||
                        !RoofSnowRules.Touch(w.Kind, s.m_SnowAmount, City[0]))
                        continue;
                    bool slow = w.Kind == RoofWrite.Slow;
                    s.m_SnowAmount = (byte)RoofSnowRules.Snow(s.m_SnowAmount, RoofSnowRules.CityFor(s.m_SnowAmount, City[0], slow), w.Roof);
                    s.m_AccumulatedSnow = (byte)RoofSnowRules.Accumulated(s.m_AccumulatedSnow,
                                                                         RoofSnowRules.CityFor(s.m_AccumulatedSnow, City[1], slow), w.Roof, w.Dress);
                    Surfaces[w.Building] = s;
                }
                for (int i = 0; i < Copies.Length; i++)
                    if (Surfaces.HasComponent(Copies[i].To) && Surfaces.TryGetComponent(Copies[i].From, out Surface of))
                        Surfaces[Copies[i].To] = of;
            }
        }
    }
}
