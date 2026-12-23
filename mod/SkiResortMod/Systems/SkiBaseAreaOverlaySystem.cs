// The base areas on the ground while the hub is open: the shown ski area's outlines (SkiBaseAreaSystem) as thin projected lines, and each
// base's name below its outline as the camera sees it, so the name never lies under the base's own buildings.
// Projected lines cover the whole terrain height range, so no terrain sampling is needed for them. The width is the piste map's line scale
// (VanillaOutline). One Burst job writes them (TrailOverlayBurst's pattern). The names are the same TextMeshPro ground labels as
// ResortPlanLabelSystem, on vanilla's district name size curve, and are built only when the bases, the ski area or the language change.
// Phase Rendering, before OverlayRenderSystem: that renderer uploads and clears its lists in the same frame. Game mode only.
// Logs: ARMED once per load, one WARN without the overlay text material. An exception switches it off until the next load.

using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Areas;
using Game.City;
using Game.Prefabs;
using Game.Rendering;
using Game.Simulation;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiBaseAreaOverlaySystem : GameSystemBase
    {
        private static class Tuning
        {
            public const float WidthM = 4f;          // at line scale 1: a step wider than the faint ski area ring
            public const float LiftM = 2f;           // label height above the terrain
            public const float ScaleK = 0.7f;        // x AreaUtils.CalculateLabelScale: a step larger than a trail name
            public const float FontSize = 200f;      // = SkiRunLabelSystem
            public const float SizeW = 400f, SizeH = 100f;
        }

        // Violet: the trail ratings, the snow line, the parking and the ski area rings have other colors. The text is a lighter tint of it.
        private static readonly Color s_Line = new Color(176f / 255f, 132f / 255f, 1f, 0.60f);
        private static readonly Color32 s_Text = new Color32(226, 210, 255, 255);

        private sealed class Label
        {
            public BaseGroup Base;
            public float2[] Members;
            public float TextWidth, TextHeight;   // local units of the mesh (before the scale)
            public readonly List<KeyValuePair<Mesh, Material>> Parts = new List<KeyValuePair<Mesh, Material>>(1);
        }

        private SkiResortHubUISystem m_Hub;
        private SkiBaseAreaSystem m_Bases;
        private PrefabSystem m_PrefabSystem;
        private OverlayRenderSystem m_Overlay;
        private CameraUpdateSystem m_Camera;
        private TerrainSystem m_Terrain;
        private RenderingSystem m_Rendering;
        private CitySystem m_CitySystem;
        private EntityQuery m_OutlineQuery, m_OverlayConfigQuery;

        private readonly List<Label> m_Labels = new List<Label>(8);
        private readonly Dictionary<Texture, Material> m_Materials = new Dictionary<Texture, Material>();
        private Material m_TextSource;
        private int m_LabelQueue;                 // RunLabelRules.QueueAbove: the names draw over the outlines
        private ResortBases m_BuiltFor;           // a reference compare: a new object per change
        private string m_BuiltLocale;
        private NativeArray<float4> m_Segments;   // the outlines of m_SegmentsFor: a line's two ends (x, z, x, z)
        private ResortBases m_SegmentsFor;
        private JobHandle m_DrawJob;
        private bool m_Armed, m_Disabled, m_NoMaterialLogged;
        private ErrorLatch m_Error;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Hub = World.GetOrCreateSystemManaged<SkiResortHubUISystem>();
            m_Bases = World.GetOrCreateSystemManaged<SkiBaseAreaSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Overlay = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            m_Camera = World.GetOrCreateSystemManaged<CameraUpdateSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Rendering = World.GetOrCreateSystemManaged<RenderingSystem>();
            m_CitySystem = World.GetOrCreateSystemManaged<CitySystem>();
            m_OutlineQuery = GetEntityQuery(ComponentType.ReadOnly<AreaOutlineSettingsData>());
            m_OverlayConfigQuery = GetEntityQuery(ComponentType.ReadOnly<OverlayConfigurationData>());
            Mod.Log.Info($"{nameof(SkiBaseAreaOverlaySystem)} created");
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            m_Armed = false;
            ReleaseAll();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            ReleaseAll();
            m_Disabled = m_NoMaterialLogged = false;
            m_Armed = mode == GameMode.Game;
            if (m_Armed)
                SkiLog.Armed("BaseAreaOverlay", "BaseAreaOverlay: ARMED — draws the shown ski area's base outlines and names on the ground while the hub is open");
        }

        protected override void OnDestroy()
        {
            ReleaseAll();
            base.OnDestroy();
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiBaseAreaOverlaySystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Disabled || !m_Armed)
                return;
            try
            {
                ResortBases resort = m_Hub.IsOpen ? m_Bases.Of(m_Hub.ShownSign) : null;
                if (resort == null || resort.Bases.Count == 0)
                {
                    if (m_BuiltFor != null)
                        ReleaseLabels();
                    if (m_SegmentsFor != null)
                        ReleaseSegments();
                    return;
                }
                Camera cam = m_Camera.activeCamera;
                if (m_Rendering.hideOverlay || cam == null)
                    return;
                float zoom = m_Camera.activeCameraController != null ? m_Camera.activeCameraController.zoom : 0f;
                DrawOutlines(resort, zoom);
                string locale = Game.SceneFlow.GameManager.instance?.localizationManager?.activeLocaleId;
                if (!ReferenceEquals(resort, m_BuiltFor) || locale != m_BuiltLocale)
                    BuildLabels(resort, locale);
                if (zoom > RunLabelRules.ZoomHideBelowM)
                    DrawLabels(cam);
            }
            catch (Exception e)
            {
                m_Disabled = true;
                m_Error.Fail(nameof(SkiBaseAreaOverlaySystem), " — no base outlines and names until the next game load (everything else keeps working). " +
                                                              "Please report this stack", e);
                ReleaseAll();
            }
        }

        private void DrawOutlines(ResortBases resort, float zoom)
        {
            if (!ReferenceEquals(resort, m_SegmentsFor))
                BuildSegments(resort);
            OverlayRenderSystem.Buffer buffer = m_Overlay.GetBuffer(out JobHandle deps);
            var job = new BaseOutlineBurst.DrawJob
            {
                Segments = m_Segments,
                Color = s_Line,
                Width = Tuning.WidthM * VanillaOutline.Read(m_OutlineQuery).LineScaleAt(zoom),
                Overlay = buffer,
            };
            if (!GameLayoutGuardSystem.BurstOk(nameof(BaseOutlineBurst)))
            {
                deps.Complete();
                job.Execute();
                return;
            }
            m_DrawJob = job.Schedule(deps);
            m_Overlay.AddBufferWriter(m_DrawJob);
        }

        private void BuildSegments(ResortBases resort)
        {
            ReleaseSegments();
            int count = 0;
            foreach (List<float2[]> outline in resort.Outlines)
                foreach (float2[] line in outline)
                    count += math.max(0, line.Length - 1);
            m_Segments = new NativeArray<float4>(count, Allocator.Persistent);
            int n = 0;
            foreach (List<float2[]> outline in resort.Outlines)
                foreach (float2[] line in outline)
                    for (int i = 1; i < line.Length; i++)
                        m_Segments[n++] = new float4(line[i - 1], line[i]);
            m_SegmentsFor = resort;
        }

        private void ReleaseSegments()
        {
            m_DrawJob.Complete();   // it reads the array
            m_DrawJob = default;
            if (m_Segments.IsCreated)
                m_Segments.Dispose();
            m_SegmentsFor = null;
        }

        private void BuildLabels(ResortBases resort, string locale)
        {
            ReleaseLabels();
            m_BuiltFor = resort;
            m_BuiltLocale = locale;
            // The overlay text material reads vertex colors as linear
            var color = new Color32(RunLabelRules.VertexByte(s_Text.r), RunLabelRules.VertexByte(s_Text.g), RunLabelRules.VertexByte(s_Text.b), s_Text.a);
            foreach (BaseGroup g in resort.Bases)
            {
                string name = SkiBaseAreaSystem.NameOf(g);
                if (name.Length == 0)
                    continue;
                var label = new Label { Base = g, Members = new float2[g.Members.Length] };
                for (int i = 0; i < g.Members.Length; i++)
                    label.Members[i] = resort.MemberXz[g.Members[i]];
                TextLabelMesh.Build(m_Overlay.GetTextMesh(), name, color, new Vector2(Tuning.SizeW, Tuning.SizeH), Tuning.FontSize, "BaseAreaLabel " + name,
                    MaterialFor, (mesh, material, _) => label.Parts.Add(new KeyValuePair<Mesh, Material>(mesh, material)), out label.TextWidth, out label.TextHeight);
                if (label.Parts.Count != 0)
                    m_Labels.Add(label);
            }
        }

        private Material MaterialFor(Material tmpMaterial)
        {
            Texture atlas = tmpMaterial != null ? tmpMaterial.mainTexture : null;
            if (atlas == null)
                return null;
            if (m_Materials.TryGetValue(atlas, out Material cached) && cached != null)
                return cached;
            if (m_TextSource == null)
            {
                if (m_OverlayConfigQuery.IsEmptyIgnoreFilter ||
                    !m_PrefabSystem.TryGetSingletonPrefab(m_OverlayConfigQuery, out OverlayConfigurationPrefab config) || config.m_TextMaterial == null)
                {
                    if (!m_NoMaterialLogged)
                        Mod.Log.Warn("BaseAreaOverlay: the overlay text material is not available - no base names until the next load");
                    m_NoMaterialLogged = true;
                    return null;
                }
                m_TextSource = config.m_TextMaterial;
                int textQ = m_TextSource.renderQueue, curveQ = config.m_CurveMaterial != null ? config.m_CurveMaterial.renderQueue : -1;
                m_LabelQueue = curveQ >= 0 ? RunLabelRules.QueueAbove(textQ, curveQ) : textQ;
            }
            var material = new Material(m_TextSource) { name = "BaseAreaLabel text" };
            m_Overlay.CopyFontAtlasParameters(tmpMaterial, material);
            if (m_LabelQueue > 0)
                material.renderQueue = m_LabelQueue;
            m_Materials[atlas] = material;
            return material;
        }

        private void DrawLabels(Camera cam)
        {
            float3 camPos = m_Camera.position;
            float nameScale = VanillaNameScale.Read(EntityManager, m_CitySystem.City);
            quaternion q = AreaUtils.CalculateLabelRotation(cam.transform.right);
            float3 axisX = math.rotate(q, new float3(1f, 0f, 0f)), axisY = math.rotate(q, new float3(0f, 1f, 0f));
            TerrainHeightData hd = m_Terrain.GetHeightData();
            foreach (Label label in m_Labels)
            {
                float scale = AreaUtils.CalculateLabelScale(camPos, label.Base.Center) * Tuning.ScaleK * nameScale;
                if (!RunLabelRules.InLabelDistance(scale))
                    continue;
                scale = RunLabelRules.FitScale(scale, label.TextWidth, label.Base.SpanM + 2f * BaseAreaRules.OutlineM);
                float halfH = 0.5f * label.TextHeight * scale;
                float2 at = BaseAreaRules.LabelAt(label.Members, label.Base.Center.xz, -axisY.xz, halfH);
                var pos = new float3(at.x, 0f, at.y);
                pos.y = TerrainUtils.SampleHeight(ref hd, pos) + Tuning.LiftM;
                pos.y = SkiRunLabelSystem.ClearY(ref hd, pos, axisX, axisY, 0.5f * label.TextWidth * scale, halfH, Tuning.LiftM);
                Matrix4x4 matrix = Matrix4x4.TRS(pos, q, new Vector3(scale, scale, scale));
                foreach (KeyValuePair<Mesh, Material> part in label.Parts)
                    Graphics.DrawMesh(part.Key, matrix, part.Value, 0, cam, 0, null, false, false);
            }
        }

        private void ReleaseLabels()
        {
            foreach (Label label in m_Labels)
                foreach (KeyValuePair<Mesh, Material> part in label.Parts)
                    if (part.Key != null)
                        UnityEngine.Object.Destroy(part.Key);
            m_Labels.Clear();
            m_BuiltFor = null;
        }

        private void ReleaseAll()
        {
            ReleaseLabels();
            ReleaseSegments();
            foreach (Material m in m_Materials.Values)
                if (m != null)
                    UnityEngine.Object.Destroy(m);
            m_Materials.Clear();
            m_TextSource = null;
            m_LabelQueue = 0;
        }
    }

    internal static class BaseOutlineBurst
    {
        [BurstCompile]
        internal struct DrawJob : IJob
        {
            [ReadOnly] public NativeArray<float4> Segments;
            public Color Color;
            public float Width;
            public OverlayRenderSystem.Buffer Overlay;

            public void Execute()
            {
                for (int i = 0; i < Segments.Length; i++)
                {
                    float4 s = Segments[i];
                    Overlay.DrawLine(Color, Color, 0f, OverlayRenderSystem.StyleFlags.Projected,
                        new Line3.Segment(new float3(s.x, 0f, s.y), new float3(s.z, 0f, s.w)), Width, new float2(1f, 1f));
                }
            }
        }
    }
}
