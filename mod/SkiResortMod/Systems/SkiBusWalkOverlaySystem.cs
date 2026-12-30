// Who lives near a Ski Bus Stop while it is on the cursor, new or being moved: a turquoise circle of the walk (SkiBusPlanRules.WalkM), a dot at
// the sidewalk of each home that counts, and the number of people for the line at the cursor (SkiParkingRingTooltipSystem reads People).
// A home counts when this stop is its nearest one and no lodge with a road is within a walk, as for the bus itself (SkiBusHomes).
// The stop comes from SkiAreaRingOverlaySystem.Depot, which knows every prefab of the catalog's depot list.
// Jobs: CountJob finds the homes and counts the people, one at a time (SkiBusWalkRules.CountDue). DrawJob writes the circle and the dots each
// frame. The main thread reads one number and swaps two lists. The old dots and the old number stay until the new ones are ready.
// Phase Rendering, before OverlayRenderSystem (it uploads and clears its lists in the same frame). Game mode only, writes nothing.
// Logs: ARMED once per load. An exception switches it off until the next load. Engine notes: EngineNotes/SkiAreaRadius.md

using System;
using System.Collections.Generic;
using Colossal.Collections;
using Game;
using Game.Buildings;
using Game.Citizens;
using Game.Common;
using Game.Prefabs;
using Game.Rendering;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Color = UnityEngine.Color;
using Purpose = Colossal.Serialization.Entities.Purpose;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiBusWalkOverlaySystem : GameSystemBase
    {
        // Turquoise: the ski area is amber, parking blue, the bases violet, the snow line ice, covered trails green (sRGB / 255).
        private static readonly Color s_Edge = new Color(38f / 255f, 208f / 255f, 190f / 255f, 0.95f), s_Area = new Color(38f / 255f, 208f / 255f, 190f / 255f, 0.08f);
        private static readonly Color s_Dot = new Color(38f / 255f, 208f / 255f, 190f / 255f, 0.95f), s_DotEdge = new Color(1f, 1f, 1f, 0.9f);
        private const float EdgeWidthM = 3f;   // at line scale 1

        private SkiAreaRingOverlaySystem m_Rings;
        private SkiResortAttractivenessSystem m_Attractiveness;
        private SkiPrefabCatalogSystem m_Catalog;
        private OffSeasonStaffSystem m_OffSeason;
        private Game.Objects.SearchSystem m_Objects;
        private OverlayRenderSystem m_Overlay;
        private RenderingSystem m_Rendering;
        private CameraUpdateSystem m_Camera;
        private EntityQuery m_OutlineQuery;
        private ComponentLookup<Building> m_BuildingRO;
        private ComponentLookup<Game.Objects.Transform> m_TransformRO;
        private ComponentLookup<PrefabRef> m_PrefabRefRO;
        private ComponentLookup<BuildingData> m_BuildingDataRO;
        private ComponentLookup<HomelessHousehold> m_HomelessRO;
        private BufferLookup<Renter> m_RenterRO;
        private BufferLookup<HouseholdCitizen> m_CitizenRO;

        private readonly List<Entity> m_Top = new List<Entity>(16), m_TopSigns = new List<Entity>(16);
        private NativeList<float2> m_Stops, m_Lodges;    // the count's input. Stops[0]: the one on the cursor
        private NativeList<HomeDot> m_Found, m_Homes;    // the count writes the one, the map shows the other
        private NativeArray<int> m_FoundPeople;
        private JobHandle m_CountJob, m_DrawJob;
        private bool m_Counting, m_Drop, m_Game, m_Disabled;   // m_Drop: the stop is gone, nobody wants this count
        private float2 m_CountedAt;
        private float m_CountStarted, m_LastSeen;
        private ErrorLatch m_Error;

        /// <summary>Where a home's people step onto the sidewalk (SkiBusWalkRules.DotAt).</summary>
        private struct HomeDot
        {
            public float2 Front, Street;
        }

        /// <summary>The people who live within the walk of the stop on the cursor and count for it. Below 0: no stop, or not counted yet.</summary>
        internal int People { get; private set; } = -1;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Rings = World.GetOrCreateSystemManaged<SkiAreaRingOverlaySystem>();
            m_Attractiveness = World.GetOrCreateSystemManaged<SkiResortAttractivenessSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_OffSeason = World.GetOrCreateSystemManaged<OffSeasonStaffSystem>();
            m_Objects = World.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();
            m_Overlay = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            m_Rendering = World.GetOrCreateSystemManaged<RenderingSystem>();
            m_Camera = World.GetOrCreateSystemManaged<CameraUpdateSystem>();
            m_OutlineQuery = GetEntityQuery(ComponentType.ReadOnly<AreaOutlineSettingsData>());
            m_BuildingRO = GetComponentLookup<Building>(isReadOnly: true);
            m_TransformRO = GetComponentLookup<Game.Objects.Transform>(isReadOnly: true);
            m_PrefabRefRO = GetComponentLookup<PrefabRef>(isReadOnly: true);
            m_BuildingDataRO = GetComponentLookup<BuildingData>(isReadOnly: true);
            m_HomelessRO = GetComponentLookup<HomelessHousehold>(isReadOnly: true);
            m_RenterRO = GetBufferLookup<Renter>(isReadOnly: true);
            m_CitizenRO = GetBufferLookup<HouseholdCitizen>(isReadOnly: true);
            m_Stops = new NativeList<float2>(8, Allocator.Persistent);
            m_Lodges = new NativeList<float2>(8, Allocator.Persistent);
            m_Found = new NativeList<HomeDot>(256, Allocator.Persistent);
            m_Homes = new NativeList<HomeDot>(256, Allocator.Persistent);
            m_FoundPeople = new NativeArray<int>(1, Allocator.Persistent);
            IJobExtensions.EarlyJobInit<CountJob>();
            IJobExtensions.EarlyJobInit<DrawJob>();
            Mod.Log.Info($"{nameof(SkiBusWalkOverlaySystem)} created");
        }

        protected override void OnDestroy()
        {
            m_CountJob.Complete();
            m_DrawJob.Complete();
            m_Stops.Dispose();
            m_Lodges.Dispose();
            m_Found.Dispose();
            m_Homes.Dispose();
            m_FoundPeople.Dispose();
            base.OnDestroy();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_CountJob.Complete();
            m_Counting = m_Drop = false;
            m_Game = mode == GameMode.Game;
            m_Disabled = false;
            People = -1;
            if (m_Game)
                SkiLog.Armed("BusWalk", $"BusWalk: ARMED, shows who lives within {SkiBusPlanRules.WalkM:F0} m of a Ski Bus Stop while it is placed or moved");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiBusWalkOverlaySystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Disabled || !m_Game)
                return;
            try
            {
                float now = UnityEngine.Time.realtimeSinceStartup;
                if (m_Counting && m_CountJob.IsCompleted)
                    TakeCount();
                SkiAreaRingOverlaySystem.DepotInHand depot = m_Rings.Depot;
                if (!depot.Shown || m_Rings.DepotSpot == SkiDayRules.DepotSpot.DropOff)   // nobody sets out from a drop-off at the hill
                {
                    if (now - m_LastSeen > SkiBusWalkRules.HoldSeconds)
                    {
                        People = -1;
                        m_Drop = m_Counting;
                    }
                    return;
                }
                m_LastSeen = now;
                if (SkiBusWalkRules.CountDue(m_Counting, People >= 0, now - m_CountStarted, math.distance(depot.At, m_CountedAt)))
                    StartCount(depot, now);
                if (!m_Rendering.hideOverlay && (Mod.Settings == null || Mod.Settings.ShowSkiAreaRadius))
                    Draw(depot.At);
            }
            catch (Exception e)
            {
                m_Disabled = true;
                People = -1;
                m_Error.Fail(nameof(SkiBusWalkOverlaySystem), " — the map does not show who lives near a new Ski Bus Stop until the next game load", e);
            }
        }

        private void TakeCount()
        {
            m_CountJob.Complete();
            m_Counting = false;
            if (m_Drop)
            {
                m_Drop = false;
                return;
            }
            m_DrawJob.Complete();   // last frame's reads the list: the renderer waited for it
            (m_Homes, m_Found) = (m_Found, m_Homes);
            People = m_FoundPeople[0];
        }

        private void StartCount(in SkiAreaRingOverlaySystem.DepotInHand depot, float now)
        {
            m_CountedAt = depot.At;
            m_CountStarted = now;
            m_Stops.Clear();
            m_Stops.Add(depot.At);
            m_Attractiveness.CopyTopLevelLinks(m_Top, m_TopSigns);
            foreach (Entity stop in m_Top)
                if (stop != depot.Moved && IsOtherStop(stop, out float2 at))
                    m_Stops.Add(at);
            m_Lodges.Clear();
            foreach (float2 lodge in m_Rings.DepotRoadLodges)
                m_Lodges.Add(lodge);
            m_BuildingRO.Update(this);
            m_TransformRO.Update(this);
            m_PrefabRefRO.Update(this);
            m_BuildingDataRO.Update(this);
            m_HomelessRO.Update(this);
            m_RenterRO.Update(this);
            m_CitizenRO.Update(this);
            var job = new CountJob
            {
                Objects = m_Objects.GetStaticSearchTree(readOnly: true, out JobHandle objects),
                Buildings = m_BuildingRO, Transforms = m_TransformRO, Homeless = m_HomelessRO, Renters = m_RenterRO, Citizens = m_CitizenRO,
                Prefabs = m_PrefabRefRO, BuildingDatas = m_BuildingDataRO,
                Stops = m_Stops, Lodges = m_Lodges, Homes = m_Found, People = m_FoundPeople,
            };
            m_CountJob = job.Schedule(JobHandle.CombineDependencies(Dependency, objects));
            m_Objects.AddStaticSearchTreeReader(m_CountJob);
            Dependency = m_CountJob;
            m_Counting = true;
        }

        /// <summary>A standing stop that takes people. One that the player switched off takes none. One that the resort closed for the summer does.</summary>
        private bool IsOtherStop(Entity e, out float2 at)
        {
            at = default;
            if (!EntityManager.Exists(e) || EntityManager.HasComponent<Deleted>(e) || EntityManager.HasComponent<Destroyed>(e) ||
                !m_Catalog.DepotPrefabSet.Contains(EntityManager.GetComponentData<PrefabRef>(e).m_Prefab))
                return false;
            if (BuildingUtils.CheckOption(EntityManager.GetComponentData<Building>(e), BuildingOption.Inactive) && !m_OffSeason.IsClosedByResort(e))
                return false;
            at = EntityManager.GetComponentData<Game.Objects.Transform>(e).m_Position.xz;
            return true;
        }

        private void Draw(float2 at)
        {
            float zoom = m_Camera.activeCameraController != null ? m_Camera.activeCameraController.zoom : 0f;
            float scale = VanillaOutline.Read(m_OutlineQuery).LineScaleAt(zoom);
            OverlayRenderSystem.Buffer buffer = m_Overlay.GetBuffer(out JobHandle deps);
            m_DrawJob = new DrawJob
            {
                Homes = m_Homes.AsArray(), Count = People >= 0 ? m_Homes.Length : 0, At = at, EdgeM = EdgeWidthM * scale, DotM = SkiBusWalkRules.DotM(zoom),
                Edge = s_Edge, Area = s_Area, Dot = s_Dot, DotEdge = s_DotEdge, Overlay = buffer,
            }.Schedule(deps);
            m_Overlay.AddBufferWriter(m_DrawJob);
        }

        /// <summary>The homes whose nearest stop is Stops[0] and that no lodge is near, and the people in them. Hotel guests and the homeless are no
        /// people who live there.</summary>
        [BurstCompile]
        private struct CountJob : IJob
        {
            [ReadOnly] public NativeQuadTree<Entity, QuadTreeBoundsXZ> Objects;
            [ReadOnly] public ComponentLookup<Building> Buildings;
            [ReadOnly] public ComponentLookup<Game.Objects.Transform> Transforms;
            [ReadOnly] public ComponentLookup<PrefabRef> Prefabs;
            [ReadOnly] public ComponentLookup<BuildingData> BuildingDatas;
            [ReadOnly] public ComponentLookup<HomelessHousehold> Homeless;
            [ReadOnly] public BufferLookup<Renter> Renters;
            [ReadOnly] public BufferLookup<HouseholdCitizen> Citizens;
            [ReadOnly] public NativeList<float2> Stops, Lodges;
            public NativeList<HomeDot> Homes;
            public NativeArray<int> People;

            public void Execute()
            {
                Homes.Clear();
                int all = 0;
                var found = new NativeList<Entity>(256, Allocator.Temp);
                SkiBusHomes.Around(Objects, Stops[0], found);
                for (int i = 0; i < found.Length; i++)
                {
                    if (!SkiBusHomes.TryRented(found[i], Buildings, Transforms, Renters, out DynamicBuffer<Renter> rented, out float2 home) || !Counts(home))
                        continue;
                    int people = 0;
                    for (int r = 0; r < rented.Length; r++)
                        if (Citizens.TryGetBuffer(rented[r].m_Renter, out DynamicBuffer<HouseholdCitizen> family) && !Homeless.HasComponent(rented[r].m_Renter))
                            people += family.Length;
                    if (people == 0)
                        continue;
                    Homes.Add(DotOf(found[i]));
                    all += people;
                }
                found.Dispose();
                People[0] = all;
            }

            /// <summary>The front of the lot, which is where the game connects a building to its road (BuildingUtils.CalculateFrontPosition).</summary>
            private HomeDot DotOf(Entity building)
            {
                Game.Objects.Transform t = Transforms[building];
                float2 street = math.normalizesafe(math.mul(t.m_Rotation, new float3(0f, 0f, 1f)).xz);
                float depthM = Prefabs.TryGetComponent(building, out PrefabRef prefab) && BuildingDatas.TryGetComponent(prefab.m_Prefab, out BuildingData data) ? 4f * data.m_LotSize.y : 0f;
                return new HomeDot { Front = t.m_Position.xz + depthM * street, Street = street };
            }

            private bool Counts(float2 home)
            {
                int nearest = -1;
                float best = SkiBusPlanRules.WalkM;
                for (int s = 0; s < Stops.Length; s++)
                    SkiBusWalkRules.TakeStop(home, Stops[s], s, ref nearest, ref best);
                if (nearest != 0)
                    return false;
                for (int l = 0; l < Lodges.Length; l++)
                    if (SkiBusWalkRules.WalksToLodge(home, Lodges[l]))
                        return false;
                return true;
            }
        }

        /// <summary>The circle, then the dots.</summary>
        [BurstCompile]
        private struct DrawJob : IJob
        {
            [ReadOnly] public NativeArray<HomeDot> Homes;
            public int Count;
            public float2 At;
            public float EdgeM, DotM;
            public Color Edge, Area, Dot, DotEdge;
            public OverlayRenderSystem.Buffer Overlay;

            public void Execute()
            {
                var up = new float2(0f, 1f);
                Overlay.DrawCircle(Edge, Area, EdgeM, OverlayRenderSystem.StyleFlags.Projected, up, new float3(At.x, 0f, At.y), 2f * SkiBusPlanRules.WalkM);
                for (int i = 0; i < Count; i++)
                {
                    float2 dot = SkiBusWalkRules.DotAt(Homes[i].Front, Homes[i].Street, DotM);
                    Overlay.DrawCircle(DotEdge, Dot, 0.12f * DotM, OverlayRenderSystem.StyleFlags.Projected, up, new float3(dot.x, 0f, dot.y), DotM);
                }
            }
        }
    }
}
