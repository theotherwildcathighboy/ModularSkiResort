// The road of the ski buses while a Ski Bus Stop or Station is selected, or while one is on the cursor that would share it: a turquoise line along the lanes from the stop where they sleep, over the
// other stops of the route, to the hill, and a dot at each stop. The one where the buses sleep has the large dot.
// The road is that of the road search (SkiCoachSystem.RoadOf). A bus in traffic can take another one.
// The main thread copies the lanes when the selection or the road changes. The job reads their curves and draws them each frame.
// Phase Rendering, before OverlayRenderSystem (it uploads and clears its lists in the same frame). Game mode only, writes nothing.
// An exception switches it off until the next load.

using System;
using Colossal.Mathematics;
using Game;
using Game.Net;
using Game.Pathfind;
using Game.Prefabs;
using Game.Rendering;
using Game.Tools;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Color = UnityEngine.Color;
using Purpose = Colossal.Serialization.Entities.Purpose;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiBusRoadOverlaySystem : GameSystemBase
    {
        // the turquoise of SkiBusWalkOverlaySystem
        private static readonly Color s_Line = new Color(38f / 255f, 208f / 255f, 190f / 255f, 0.85f), s_DotEdge = new Color(1f, 1f, 1f, 0.95f);
        private const float LineM = 5f, DotM = 16f, HomeDotM = 24f;   // at line scale 1

        private SkiCoachSystem m_Coaches;
        private ToolSystem m_Tool;
        private OverlayRenderSystem m_Overlay;
        private RenderingSystem m_Rendering;
        private CameraUpdateSystem m_Camera;
        private EntityQuery m_OutlineQuery;
        private ComponentLookup<Curve> m_CurveRO;
        private NativeList<PathElement> m_Road;
        private NativeList<float2> m_Stops;
        private JobHandle m_DrawJob;
        private Entity m_Of;
        private int m_Revision;
        private bool m_Known, m_Game, m_Disabled;
        private ErrorLatch m_Error;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Coaches = World.GetOrCreateSystemManaged<SkiCoachSystem>();
            m_Tool = World.GetOrCreateSystemManaged<ToolSystem>();
            m_Overlay = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            m_Rendering = World.GetOrCreateSystemManaged<RenderingSystem>();
            m_Camera = World.GetOrCreateSystemManaged<CameraUpdateSystem>();
            m_OutlineQuery = GetEntityQuery(ComponentType.ReadOnly<AreaOutlineSettingsData>());
            m_CurveRO = GetComponentLookup<Curve>(isReadOnly: true);
            m_Road = new NativeList<PathElement>(256, Allocator.Persistent);
            m_Stops = new NativeList<float2>(4, Allocator.Persistent);
            IJobExtensions.EarlyJobInit<DrawJob>();
            Mod.Log.Info($"{nameof(SkiBusRoadOverlaySystem)} created");
        }

        protected override void OnDestroy()
        {
            m_DrawJob.Complete();
            m_Road.Dispose();
            m_Stops.Dispose();
            base.OnDestroy();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Game = mode == GameMode.Game;
            m_Disabled = m_Known = false;
            m_Of = Entity.Null;
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiBusRoadOverlaySystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Disabled || !m_Game)
                return;
            try
            {
                Entity selected = m_Coaches.PreviewHome != Entity.Null ? m_Coaches.PreviewHome : m_Tool.selected;
                if (selected != m_Of || m_Revision != m_Coaches.RoadRevision)
                {
                    m_Of = selected;
                    m_Revision = m_Coaches.RoadRevision;
                    m_DrawJob.Complete();   // last frame's reads the lists: the renderer waited for it
                    m_Known = selected != Entity.Null && m_Coaches.RoadOf(selected, m_Road, m_Stops);
                }
                if (m_Known && !m_Rendering.hideOverlay)
                    Draw();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Error.Fail(nameof(SkiBusRoadOverlaySystem), " — the map does not show the road of a selected Ski Bus Stop until the next game load", e);
            }
        }

        private void Draw()
        {
            float zoom = m_Camera.activeCameraController != null ? m_Camera.activeCameraController.zoom : 0f;
            float scale = VanillaOutline.Read(m_OutlineQuery).LineScaleAt(zoom);
            m_CurveRO.Update(this);
            OverlayRenderSystem.Buffer buffer = m_Overlay.GetBuffer(out JobHandle deps);
            m_DrawJob = new DrawJob
            {
                Road = m_Road, Stops = m_Stops, Curves = m_CurveRO, Line = s_Line, Edge = s_DotEdge, Scale = scale, Overlay = buffer,
            }.Schedule(JobHandle.CombineDependencies(Dependency, deps));
            m_Overlay.AddBufferWriter(m_DrawJob);
            Dependency = m_DrawJob;
        }

        /// <summary>The lanes, then the dots. A lane that is gone leaves a gap until the next search.</summary>
        [BurstCompile]
        private struct DrawJob : IJob
        {
            [ReadOnly] public NativeList<PathElement> Road;
            [ReadOnly] public NativeList<float2> Stops;
            [ReadOnly] public ComponentLookup<Curve> Curves;
            public Color Line, Edge;
            public float Scale;
            public OverlayRenderSystem.Buffer Overlay;

            public void Execute()
            {
                for (int i = 0; i < Road.Length; i++)
                {
                    float2 part = Road[i].m_TargetDelta;
                    if (part.x != part.y && Curves.TryGetComponent(Road[i].m_Target, out Curve lane))
                        Overlay.DrawCurve(Line, Line, 0f, OverlayRenderSystem.StyleFlags.Projected, MathUtils.Cut(lane.m_Bezier, part), LineM * Scale, new float2(1f, 1f));
                }
                for (int i = Stops.Length - 1; i >= 0; i--)
                    Overlay.DrawCircle(Edge, Line, 2f * Scale, OverlayRenderSystem.StyleFlags.Projected, new float2(0f, 1f), new float3(Stops[i].x, 0f, Stops[i].y), (i == 0 ? HomeDotM : DotM) * Scale);
            }
        }
    }
}
