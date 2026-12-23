// The coverage colors on the trails while a grooming shed or a pump house is placed or selected: green = covered already, bright blue = by
// the first groomer or pump of this building, light blue = by all four, gray = not covered (SkiOperationsSystem.Coverage, CoverageColors).
// As vanilla colors the roads around a service building (CoveragePreviewSystem, NetColorSystem): new colors only when the building moved, and
// the old ones stay until they are ready. The lines go through the trail tool's draw job (TrailOverlayBurst) with an empty trail list.
// Only with the object tool or the default tool, so it never lies on the trail tool's own lines. Moving a standing building shows nothing.
// Phase Rendering, before OverlayRenderSystem (it uploads and clears its lists in the same frame). Game mode only, writes nothing.
// Logs: ARMED once per load. An exception switches it off until the next load. Engine notes: EngineNotes/SkiCoverageOverlaySystem.md

using System;
using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Prefabs;
using Game.Rendering;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCoverageOverlaySystem : GameSystemBase
    {
        private ToolSystem m_ToolSystem;
        private ObjectToolSystem m_ObjectTool;
        private DefaultToolSystem m_DefaultTool;
        private PrefabSystem m_PrefabSystem;
        private SkiPrefabCatalogSystem m_PrefabCatalog;
        private SkiOperationsSystem m_Operations;
        private TrailSystem m_Trails;
        private OverlayRenderSystem m_Overlay;
        private CameraUpdateSystem m_Camera;
        private RenderingSystem m_Rendering;
        private EntityQuery m_Ghosts, m_OutlineQuery;
        private ComponentLookup<PrefabRef> m_PrefabRO;
        private ComponentLookup<Transform> m_TransformRO;   // no wait on the move jobs: a building's pose is not theirs
        private ComponentLookup<Temp> m_TempRO;

        private readonly List<TrailOverlayCmd> m_Lines = new List<TrailOverlayCmd>();
        private readonly List<KeyValuePair<TrailShape, CoverageLook>> m_Shapes = new List<KeyValuePair<TrailShape, CoverageLook>>();
        private NativeArray<float3> m_NoPoints;
        private NativeArray<float4> m_NoColors;
        private NativeArray<TrailOverlayRange> m_NoTrails;
        private NativeArray<int> m_RanBurst;
        private NativeList<TrailOverlayCmd> m_Queue;
        private JobHandle m_DrawJob;
        private int m_BuiltLook = -1, m_BuiltTrails = -1;
        private float m_BuiltScale;
        private bool m_Game, m_Disabled, m_On;
        private ErrorLatch m_Error;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_ToolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            m_ObjectTool = World.GetOrCreateSystemManaged<ObjectToolSystem>();
            m_DefaultTool = World.GetOrCreateSystemManaged<DefaultToolSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_PrefabCatalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_Operations = World.GetOrCreateSystemManaged<SkiOperationsSystem>();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Overlay = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            m_Camera = World.GetOrCreateSystemManaged<CameraUpdateSystem>();
            m_Rendering = World.GetOrCreateSystemManaged<RenderingSystem>();
            m_OutlineQuery = GetEntityQuery(ComponentType.ReadOnly<AreaOutlineSettingsData>());
            m_Ghosts = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Transform>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Deleted>() },
            });
            m_PrefabRO = GetComponentLookup<PrefabRef>(isReadOnly: true);
            m_TransformRO = GetComponentLookup<Transform>(isReadOnly: true);
            m_TempRO = GetComponentLookup<Temp>(isReadOnly: true);
            m_NoPoints = new NativeArray<float3>(1, Allocator.Persistent);
            m_NoColors = new NativeArray<float4>(1, Allocator.Persistent);
            m_NoTrails = new NativeArray<TrailOverlayRange>(1, Allocator.Persistent);
            m_RanBurst = new NativeArray<int>(1, Allocator.Persistent);
            m_Queue = new NativeList<TrailOverlayCmd>(1024, Allocator.Persistent);
            Mod.Log.Info($"{nameof(SkiCoverageOverlaySystem)} created");
        }

        protected override void OnDestroy()
        {
            m_DrawJob.Complete();
            m_NoPoints.Dispose();
            m_NoColors.Dispose();
            m_NoTrails.Dispose();
            m_RanBurst.Dispose();
            m_Queue.Dispose();
            base.OnDestroy();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Game = mode == GameMode.Game;
            m_Disabled = m_On = false;
            m_BuiltLook = m_BuiltTrails = -1;
            if (m_Game)
                SkiLog.Armed("Coverage", "Coverage: ARMED, colors the trails while a grooming shed or a pump house is placed or selected");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiCoverageOverlaySystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Disabled || !m_Game)
                return;
            try
            {
                if (m_Rendering.hideOverlay || !TryBuilding(out bool shed, out float2 door, out Entity selected))
                {
                    if (m_On)
                        m_Operations.CoverageOff();
                    m_On = false;
                    return;
                }
                m_On = true;
                IReadOnlyDictionary<Entity, CoverageLook> looks = m_Operations.Coverage(shed, door, selected);
                if (looks.Count == 0)
                    return;
                float zoom = m_Camera.activeCameraController != null ? m_Camera.activeCameraController.zoom : 0f;
                Draw(looks, VanillaOutline.Read(m_OutlineQuery).LineScaleAt(zoom));
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Error.Fail(nameof(SkiCoverageOverlaySystem), " — no coverage colors on the trails until the next game load", e);
            }
        }

        /// <summary>The shed or pump house in question: the object tool's ghost, or the selected building.</summary>
        private bool TryBuilding(out bool shed, out float2 door, out Entity selected)
        {
            shed = false;
            door = default;
            selected = Entity.Null;
            Entity building = Entity.Null, prefab = Entity.Null;
            if (m_ToolSystem.activeTool == m_ObjectTool)
            {
                if (m_Ghosts.IsEmptyIgnoreFilter)
                    return false;
                HashSet<Entity> ours = m_PrefabCatalog.OperationsPrefabSet;
                m_PrefabRO.Update(this);
                m_TempRO.Update(this);
                using (NativeArray<Entity> ghosts = m_Ghosts.ToEntityArray(Allocator.Temp))
                    for (int i = 0; i < ghosts.Length && building == Entity.Null; i++)
                        if (ours.Contains(m_PrefabRO[ghosts[i]].m_Prefab) && m_TempRO[ghosts[i]].m_Original == Entity.Null)
                        {
                            building = ghosts[i];
                            prefab = m_PrefabRO[building].m_Prefab;
                        }
            }
            else if (m_ToolSystem.activeTool == m_DefaultTool)
            {
                Entity e = m_ToolSystem.selected;
                if (e == Entity.Null || !EntityManager.Exists(e) || EntityManager.HasComponent<Deleted>(e))
                    return false;
                m_PrefabRO.Update(this);
                if (!m_PrefabRO.TryGetComponent(e, out PrefabRef p) || !m_PrefabCatalog.OperationsPrefabSet.Contains(p.m_Prefab))
                    return false;
                building = selected = e;
                prefab = p.m_Prefab;
            }
            if (building == Entity.Null)
                return false;
            m_TransformRO.Update(this);
            if (!m_TransformRO.TryGetComponent(building, out Transform t) || !math.all(math.isfinite(t.m_Position)))
                return false;
            shed = m_PrefabSystem.GetPrefabName(prefab) == SkiCatalog.Names.GroomingShed;
            door = EntityManager.HasComponent<BuildingData>(prefab)
                ? BuildingUtils.CalculateFrontPosition(t, EntityManager.GetComponentData<BuildingData>(prefab).m_LotSize.y).xz : t.m_Position.xz;
            return true;
        }

        private void Draw(IReadOnlyDictionary<Entity, CoverageLook> looks, float scale)
        {
            // the widths follow the zoom in steps of a tenth
            if (m_Operations.LookVersion != m_BuiltLook || m_Trails.Version != m_BuiltTrails || math.abs(scale - m_BuiltScale) > 0.1f * m_BuiltScale)
            {
                m_BuiltLook = m_Operations.LookVersion;
                m_BuiltTrails = m_Trails.Version;
                m_BuiltScale = scale;
                m_Shapes.Clear();
                foreach (KeyValuePair<Entity, CoverageLook> k in looks)
                    if (m_Trails.IsLiveTrail(k.Key))
                        m_Shapes.Add(new KeyValuePair<TrailShape, CoverageLook>(m_Trails.ShapeOf(k.Key), k.Value));
                CoverageColors.Draw(m_Shapes, scale, m_Lines);
                m_DrawJob.Complete();   // it reads the queue
                m_Queue.Clear();
                foreach (TrailOverlayCmd c in m_Lines)
                    m_Queue.Add(c);
            }
            if (m_Queue.Length == 0)
                return;
            m_DrawJob.Complete();       // last frame's: the renderer waited for it
            OverlayRenderSystem.Buffer buffer = m_Overlay.GetBuffer(out JobHandle deps);
            var job = new TrailOverlayBurst.DrawJob
            {
                Points = m_NoPoints, Colors = m_NoColors, Ranges = m_NoTrails, Trails = 0, Hover = -1, Skip = -1,
                Queue = m_Queue.AsArray(), QueueCount = m_Queue.Length, RanBurst = m_RanBurst, Overlay = buffer,
            };
            if (!GameLayoutGuardSystem.BurstOk(nameof(TrailOverlayBurst)))
            {
                deps.Complete();
                job.Execute();
                return;
            }
            m_DrawJob = job.Schedule(deps);
            m_Overlay.AddBufferWriter(m_DrawJob);
        }
    }
}
