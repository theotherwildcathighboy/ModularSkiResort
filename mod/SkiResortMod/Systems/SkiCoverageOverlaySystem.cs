// The coverage colors on the trails while a grooming shed or a pump house is placed or selected: green = covered already, bright blue = by
// the first groomer or pump of this building, light blue = by all four, gray = not covered (SkiOperationsSystem.Coverage, CoverageColors).
// An avalanche cannon colors the trails with a start zone: blue = this one reaches it, green = another one does (SkiHazardSystem.CannonLooks).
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
        private readonly Dictionary<Entity, CoverageLook> m_CannonLook = new Dictionary<Entity, CoverageLook>(), m_CannonNext = new Dictionary<Entity, CoverageLook>();
        private int m_CannonLookVersion = 1;   // Draw gets it negative: never a look version of the sheds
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
        private int m_BuiltLook = int.MinValue, m_BuiltTrails = int.MinValue;
        private float m_BuiltScale;
        private bool m_Game, m_Disabled, m_On;
        private ErrorLatch m_Error;

        /// <summary>The avalanche cannon in the hand, for the line at the cursor.</summary>
        internal struct CannonGhost
        {
            public bool Shown;
            public CannonWork Work;
            public int Gained;   // the trails in its reach that no other cannon reaches
        }

        internal CannonGhost Ghost { get; private set; }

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
            m_BuiltLook = m_BuiltTrails = int.MinValue;
            m_CannonLook.Clear();
            Ghost = default;
            if (m_Game)
                SkiLog.Armed("Coverage", "Coverage: ARMED, colors the trails while a grooming shed, a pump house or an avalanche cannon is placed or selected");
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
                Ghost = default;
                bool any = TryBuilding(out bool shed, out bool cannon, out float3 at, out quaternion turn, out float2 door, out Entity selected);
                if (m_On && (!any || cannon || m_Rendering.hideOverlay))
                {
                    m_Operations.CoverageOff();
                    m_On = false;
                }
                if (cannon)
                    TakeCannon(at, turn, selected);   // the line at the cursor stands without the colors too
                if (!any || m_Rendering.hideOverlay)
                    return;
                m_On = !cannon;
                IReadOnlyDictionary<Entity, CoverageLook> looks = cannon ? m_CannonLook : m_Operations.Coverage(shed, door, selected);
                if (looks.Count == 0 && !cannon)
                    return;
                float zoom = m_Camera.activeCameraController != null ? m_Camera.activeCameraController.zoom : 0f;
                Draw(looks, cannon ? -m_CannonLookVersion : m_Operations.LookVersion, VanillaOutline.Read(m_OutlineQuery).LineScaleAt(zoom), cannon, at);
            }
            catch (Exception e)
            {
                m_Disabled = true;
                Ghost = default;
                m_Error.Fail(nameof(SkiCoverageOverlaySystem), " — no coverage colors on the trails until the next game load", e);
            }
        }

        private void TakeCannon(float3 at, quaternion turn, Entity selected)
        {
            SkiHazardSystem.CannonLooks(at, selected, m_CannonNext, out int gained);
            bool same = m_CannonNext.Count == m_CannonLook.Count;
            foreach (KeyValuePair<Entity, CoverageLook> k in m_CannonNext)
                same &= m_CannonLook.TryGetValue(k.Key, out CoverageLook was) && was == k.Value;
            if (!same)
            {
                m_CannonLook.Clear();
                foreach (KeyValuePair<Entity, CoverageLook> k in m_CannonNext)
                    m_CannonLook.Add(k.Key, k.Value);
                m_CannonLookVersion++;
            }
            if (selected == Entity.Null && SkiHazardSystem.CannonUse(Entity.Null, at, turn, out CannonWork work))
                Ghost = new CannonGhost { Shown = true, Work = work, Gained = gained };
        }

        private bool IsOurs(Entity prefab) => m_PrefabCatalog.OperationsPrefabSet.Contains(prefab) || m_PrefabCatalog.CannonPrefabSet.Contains(prefab);

        /// <summary>The building in question: the object tool's ghost, or the selected one.</summary>
        private bool TryBuilding(out bool shed, out bool cannon, out float3 at, out quaternion turn, out float2 door, out Entity selected)
        {
            shed = cannon = false;
            at = default;
            turn = quaternion.identity;
            door = default;
            selected = Entity.Null;
            Entity building = Entity.Null, prefab = Entity.Null;
            if (m_ToolSystem.activeTool == m_ObjectTool)
            {
                if (m_Ghosts.IsEmptyIgnoreFilter)
                    return false;
                m_PrefabRO.Update(this);
                m_TempRO.Update(this);
                using (NativeArray<Entity> ghosts = m_Ghosts.ToEntityArray(Allocator.Temp))
                    for (int i = 0; i < ghosts.Length && building == Entity.Null; i++)
                        if (IsOurs(m_PrefabRO[ghosts[i]].m_Prefab) && m_TempRO[ghosts[i]].m_Original == Entity.Null)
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
                if (!m_PrefabRO.TryGetComponent(e, out PrefabRef p) || !IsOurs(p.m_Prefab))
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
            cannon = m_PrefabCatalog.CannonPrefabSet.Contains(prefab);
            at = t.m_Position;
            turn = t.m_Rotation;
            door = EntityManager.HasComponent<BuildingData>(prefab)
                ? BuildingUtils.CalculateFrontPosition(t, EntityManager.GetComponentData<BuildingData>(prefab).m_LotSize.y).xz : t.m_Position.xz;
            return true;
        }

        private void Draw(IReadOnlyDictionary<Entity, CoverageLook> looks, int version, float scale, bool ring, float3 at)
        {
            // the widths follow the zoom in steps of a tenth
            if (version != m_BuiltLook || m_Trails.Version != m_BuiltTrails || math.abs(scale - m_BuiltScale) > 0.1f * m_BuiltScale)
            {
                m_BuiltLook = version;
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
                if (ring)
                    m_Queue.Add(default);   // the ring moves with the cursor: set below
            }
            if (m_Queue.Length == 0)
                return;
            m_DrawJob.Complete();       // last frame's: the renderer waited for it
            if (ring)
                m_Queue[m_Queue.Length - 1] = CoverageColors.Reach(at, m_BuiltScale);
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
