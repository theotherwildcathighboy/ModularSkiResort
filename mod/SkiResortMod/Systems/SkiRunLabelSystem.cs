// The run names on the hill: each run's name lies on the ground at its center, along the run and tilted with the slope, never upside down
// (RunLabelRules). Built like the vanilla district labels (own TMP mesh per run, Graphics.DrawMesh): vanilla's label paths cannot target a
// Surface-area run. Default on (option ShowRunNamesOnTheHill).
// The open hub shows every name. With it closed the names follow the snow (RunLabelRules.NameShow).
// Phase: Rendering, NOT anchored to OverlayRenderSystem (nothing is written to its buffers). Labels rebuild when the catalog rebuilds (its
// heartbeat: every 2 s with the hub open), so a label is placed again only when its outline or center moved.
// Logs: one INFO line per load, one WARN if the overlay text material is missing, a one-shot `!!!` that switches labels off.
// Engine notes: EngineNotes/SkiRunLabelSystem.md

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Colossal.Serialization.Entities;
using Game;
using Game.Areas;
using Game.Prefabs;
using Game.Rendering;
using Game.Simulation;
using Game.Tools;
using TMPro;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRunLabelSystem : GameSystemBase
    {
        private static class Tuning
        {
            public const float LiftM = 1.5f;          // label height above the terrain at the run's center
            public const float ScaleK = RunLabelRules.NameScaleK;   // x AreaUtils.CalculateLabelScale (a large district's name is 1.0, a small one's 0.7)
            public const float FontSize = 200f;       // = OverlayRenderSystem.GetTextRenderItems / AreaBufferSystem.UpdateLabelVertices
            public const float SizeW = 250f, SizeH = 100f;
            public const float MinSlopeSpanM = 20f;   // half the span the slope is read over, so a tiny label does not follow one bump
            public const int MaxLabels = 512;         // a hard cap on the cache (a resort has tens of runs)
        }

        /// <summary>One mesh of a label (one per font atlas page the text touches, normally one).</summary>
        private sealed class Part
        {
            public Mesh Mesh;
            public Material Material;
            public Color32[] Colours;   // the vertex colors at alpha 255 (rgb = the band color)
            public Color32[] Scratch;   // the colors with the current alpha step applied
        }

        private sealed class Label
        {
            public Entity Run;
            public string Text;
            public sbyte Band;
            public float GradePct;      // the crux, % (European grading reads its class from it)
            public GradeScheme Scheme;  // the grading the meshes were colored with (a switch recolors them)
            public bool Dark;           // colored for the night (RunLabelRules.LabelRgb: a black name reads light)
            public float3 Pos;          // world (x, terrain + LiftM, z)
            public float TextWidth;     // local units of the mesh (before the scale)
            public float TextHeight;    // the same
            public float ExtentM;       // RunLabelRules.Extent of the outline
            public float AcrossM;       // RunLabelRules.AcrossAt, the clear width across the trail at the label (0 = unknown)
            public RunLabelRules.ClearProfile Profile;   // the room along the whole text (a label with a direction)
            public bool OffRun;         // no spot on the run (RunLabelRules.Place): hidden
            public bool NarrowHidden;   // hidden last frame because the trail is too narrow for the name (FitLabel hysteresis)
            public bool IsTrail;        // a trail row: the name follows the ribbon's shown share (ShowKey)
            public bool IsBowl;         // a bowl: no ribbon, the name follows its measured snow
            public bool BowlSnow;       // RunLabelRules.BowlHasSnow at the last rebuild
            public float2[] PlacedOutline;   // the outline and center the place below was found for (the catalog keeps the array until it moves)
            public float2 PlacedCenter;
            public float2 PlacedXZ;     // RunLabelRules.Place's spot
            public int ShowKey = TrailRibbonRules.ShowSteps;   // the trail's shown share step (TrailRibbonRules.ShowKey), ShowSteps for a run area
            public bool HasAxis;        // RunLabelRules.LongAxis found a direction
            public float2 Axis;
            public bool Flipped;        // RunLabelRules.ReadsFlipped, kept between frames
            public int AppliedStep = -1;
            public readonly List<Part> Parts = new List<Part>(1);
        }

        private ToolSystem m_ToolSystem;
        private AreaToolSystem m_AreaTool;
        private PrefabSystem m_PrefabSystem;
        private SkiRunOwnershipSystem m_Ownership;
        private SkiRunCatalogSystem m_Catalog;
        private SkiGladeToolSystem m_GladeTool;
        private TrailRibbonSystem m_Ribbon;   // the trails' shown snow (LabelShowOf)
        private TrailSystem m_Trails;         // which rows are bowls
        private SkiSnowInjectionSystem m_Injection;   // a bowl's measured snow
        private SkiResortHubUISystem m_Hub;   // the open hub shows every name
        private OverlayRenderSystem m_Overlay;
        private CameraUpdateSystem m_Camera;
        private TerrainSystem m_Terrain;
        private RenderingSystem m_Rendering;
        private CitySystem m_CitySystem;   // the player's district name scale (VanillaNameScale)
        private EntityQuery m_OverlayConfigQuery, m_TempQuery, m_OutlineQuery;

        // The cache.
        private readonly Dictionary<Entity, Label> m_Labels = new Dictionary<Entity, Label>();
        private readonly List<Label> m_Draw = new List<Label>(64);
        private readonly Dictionary<Texture, Material> m_Materials = new Dictionary<Texture, Material>();
        private readonly HashSet<Entity> m_Seen = new HashSet<Entity>();
        private readonly List<Entity> m_Gone = new List<Entity>(8);
        private readonly HashSet<Entity> m_Editing = new HashSet<Entity>();
        private Material m_TextMaterialSource;
        private int m_LabelQueue;            // the labels' render queue (RunLabelRules.QueueAbove: over the piste map outlines), 0 = the source's own
        private int m_BuiltRevision = int.MinValue;
        private long m_BuiltRebuilds = -1;
        private GradeScheme m_BuiltScheme;   // the label color follows the run grading: a change rebuilds
        private SkiDarkSignalSystem m_DarkSignal;   // night recolors the dark names (RunLabelRules.LabelRgb)
        private bool m_BuiltDark;
        private int m_Step = -1;

        // tool prefab reference → "is one of our run prefabs" cache (re-resolved only when the reference changes).
        private PrefabBase m_AreaPrefabRef;
        private bool m_AreaPrefabIsRun;

        // Per-load state.
        private bool m_Armed, m_Disabled, m_NoMaterialLogged;
        private ErrorLatch m_Error;

        /// <summary>Counters this load (dev tab, DUMP).</summary>
        public int Rebuilds, MeshBuilds, Draws, Places;
        public int LastDrawn { get; private set; }
        public int LastNarrow { get; private set; }   // labels hidden last frame because their trail is too narrow on screen
        public int LastBeyond { get; private set; }   // labels not drawn last frame because the game's label scale is 0 there
        public float LastStrokeM { get; private set; }  // the outline clearance of the last label drawn or fitted (m)
        public float LastNameScale { get; private set; } = 1f;   // the player's district name scale last frame (VanillaNameScale)

        public string StateText()
        {
            return $"armed {m_Armed}, disabled {m_Disabled}, {m_Labels.Count} label(s), last drawn {LastDrawn}, hidden as too narrow {LastNarrow}, " +
                   $"beyond the label distance {LastBeyond}, size {Tuning.ScaleK.ToString("0.00", CultureInfo.InvariantCulture)} x the game's label scale " +
                   $"x the district name scale {LastNameScale.ToString("0.00", CultureInfo.InvariantCulture)}, " +
                   $"last outline clearance {LastStrokeM.ToString("0.00", CultureInfo.InvariantCulture)} m, step {m_Step}, rebuilds {Rebuilds}, places {Places}, mesh builds {MeshBuilds}";
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_ToolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            m_AreaTool = World.GetOrCreateSystemManaged<AreaToolSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Ownership = World.GetOrCreateSystemManaged<SkiRunOwnershipSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiRunCatalogSystem>();
            m_DarkSignal = World.GetOrCreateSystemManaged<SkiDarkSignalSystem>();
            m_GladeTool = World.GetOrCreateSystemManaged<SkiGladeToolSystem>();
            m_Ribbon = World.GetOrCreateSystemManaged<TrailRibbonSystem>();
            m_Trails = World.GetOrCreateSystemManaged<TrailSystem>();
            m_Injection = World.GetOrCreateSystemManaged<SkiSnowInjectionSystem>();
            m_Hub = World.GetOrCreateSystemManaged<SkiResortHubUISystem>();
            m_Overlay = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            m_Camera = World.GetOrCreateSystemManaged<CameraUpdateSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Rendering = World.GetOrCreateSystemManaged<RenderingSystem>();
            m_CitySystem = World.GetOrCreateSystemManaged<CitySystem>();
            m_OverlayConfigQuery = GetEntityQuery(ComponentType.ReadOnly<OverlayConfigurationData>());
            m_TempQuery = GetEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Surface>());
            m_OutlineQuery = GetEntityQuery(ComponentType.ReadOnly<AreaOutlineSettingsData>());   // the piste map's line width (VanillaOutline)
            Mod.Log.Info($"{nameof(SkiRunLabelSystem)} created");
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
            m_Disabled = false;
            m_NoMaterialLogged = false;
            m_AreaPrefabRef = null;
            m_AreaPrefabIsRun = false;
            Rebuilds = MeshBuilds = Draws = Places = 0;
            LastDrawn = 0;
            LastNarrow = 0;
            LastBeyond = 0;
            LastStrokeM = 0f;
            LastNameScale = 1f;
            m_Armed = mode == GameMode.Game;
            if (!m_Armed)
                return;
            SkiResortMod.Settings.SkiResortSettings s = Mod.Settings;
            SkiLog.Armed("RunLabels", "RunLabels: ARMED — writes each run's name on the ground along the run at its center (Geometry.m_CenterPosition, the " +
                         "district-label anchor), in the piste-map color of its band, with the game's own TextMeshPro text mesh and overlay " +
                         $"text material (option ShowRunNamesOnTheHill, now {(s == null ? "default on" : s.ShowRunNamesOnTheHill ? "on" : "off")}); " +
                         $"visible between camera zoom {RunLabelRules.ZoomHideBelowM:0} and {RunLabelRules.ZoomHideAboveM:0} m (full " +
                         $"{RunLabelRules.ZoomFullFromM:0}-{RunLabelRules.ZoomFullToM:0} m, {RunLabelRules.AlphaSteps} alpha steps); hidden while " +
                         "a run is drawn or edited, with the tree tool and in photo mode; rebuilt only when the catalog moves; halfway across " +
                         $"the trail, text height + {RunLabelRules.GapFraction:0.00} of it each side inside the outline, hidden under " +
                         $"{RunLabelRules.MinFitFraction:0.00} of its zoom size (back from {RunLabelRules.MinFitFraction + RunLabelRules.FitHysteresis:0.00}); " +
                         $"size {Tuning.ScaleK:0.00} × the game's label scale (as large as at game 1.6 at {RunLabelRules.MidZoomM:0} m), none " +
                         $"where the game's label scale is 0 (from {RunLabelRules.LabelHiddenFromM:0} m)");
        }

        protected override void OnStopRunning()
        {
            ReleaseAll();
            base.OnStopRunning();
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
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiRunLabelSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Disabled || !m_Armed)
                return;
            try
            {
                SkiResortMod.Settings.SkiResortSettings s = Mod.Settings;
                if (s != null && !s.ShowRunNamesOnTheHill)
                {
                    if (m_Labels.Count != 0)
                        ReleaseAll();                       // the option was switched off: release the memory
                    return;
                }
                if (m_Rendering.hideOverlay)
                    return;                                 // photo mode / screenshot, as the district names
                if (!VanillaNameScale.NamesShown(EntityManager, m_CitySystem.City))
                    return;                                 // the district panel's names are off (Marker only), as the district names

                float zoom = ReadZoom();
                int step = RunLabelRules.AlphaStep(RunLabelRules.FadeAlpha(zoom));
                if (step == 0)
                {
                    m_Step = 0;
                    return;
                }
                if (ToolHidesAll())
                    return;
                Camera cam = m_Camera.activeCamera;
                if (cam == null)
                    return;

                int revision = m_Catalog.Revision;
                long rebuilds = m_Catalog.Rebuilds;
                if (revision != m_BuiltRevision || rebuilds != m_BuiltRebuilds || m_BuiltScheme != DisplayState.Scheme || DarkNow() != m_BuiltDark)
                    Rebuild(revision, rebuilds);
                if (m_Labels.Count == 0)
                    return;
                bool shown = RefreshShown();
                if (step != m_Step || shown)
                {
                    m_Step = step;
                    ApplyAlpha(step);
                }
                CollectEditing();
                Draw(cam, zoom);
            }
            catch (Exception e)
            {
                HandleException(e);
            }
        }


        /// <summary>The area tool holding one of our run prefabs (drawing) or the tree tool: no labels at all.</summary>
        private bool ToolHidesAll()
        {
            ToolBaseSystem tool = m_ToolSystem.activeTool;
            if (tool == null)
                return false;
            if (tool == m_AreaTool)
            {
                PrefabBase prefab = m_AreaTool.prefab;
                if (!ReferenceEquals(prefab, m_AreaPrefabRef))
                {
                    m_AreaPrefabRef = prefab;
                    m_AreaPrefabIsRun = !ReferenceEquals(prefab, null) &&
                                        m_PrefabSystem.TryGetEntity(prefab, out Entity e) && m_Ownership.IsRunPrefab(e);
                }
                return m_AreaPrefabIsRun;
            }
            return m_GladeTool != null && m_GladeTool.IsActive;
        }

        /// <summary>Runs with a Temp copy (an edit of an existing run by the area tool or the bulldozer): their labels hide during
        /// the edit. The system walks them only while the area tool is active and a Temp surface exists.</summary>
        private void CollectEditing()
        {
            m_Editing.Clear();
            if (m_ToolSystem.activeTool == null || m_TempQuery.IsEmptyIgnoreFilter)
                return;
            NativeArray<Temp> temps = m_TempQuery.ToComponentDataArray<Temp>(Allocator.Temp);
            for (int i = 0; i < temps.Length; i++)
            {
                if (temps[i].m_Original != Entity.Null)
                    m_Editing.Add(temps[i].m_Original);
            }
            temps.Dispose();
        }


        private void Rebuild(int revision, long rebuilds)
        {
            m_BuiltRevision = revision;
            m_BuiltRebuilds = rebuilds;
            m_BuiltScheme = DisplayState.Scheme;
            m_BuiltDark = DarkNow();
            Rebuilds++;
            m_Seen.Clear();
            m_Draw.Clear();
            TerrainHeightData hd = m_Terrain.GetHeightData();
            int n = m_Catalog.RowCount;
            for (int i = 0; i < n; i++)
            {
                SkiRunCatalogSystem.RunRow row = m_Catalog.GetRow(i);
                if (row.Entity == Entity.Null || !SkiMath.IsFinite(row.CenterX) || !SkiMath.IsFinite(row.CenterZ))
                    continue;
                string text = RunLabelRules.CleanText(row.Name);
                if (text.Length == 0)
                    continue;
                m_Seen.Add(row.Entity);
                if (!m_Labels.TryGetValue(row.Entity, out Label label))
                {
                    if (m_Labels.Count >= Tuning.MaxLabels)
                        continue;
                    label = new Label { Run = row.Entity };
                    m_Labels[row.Entity] = label;
                }
                label.IsTrail = row.IsTrail;
                label.IsBowl = row.IsTrail && m_Trails.IsBowl(row.Entity);
                if (label.IsBowl)
                {
                    RunSnow snow = m_Injection.GetRunSnow(row.Entity, (RunKind)row.Kind, row.NodeBottomM, row.NodeTopM);
                    label.BowlSnow = RunLabelRules.BowlHasSnow(snow.State == RunSnowState.Open, snow.MeanDepthM);
                }
                // the spot halfway across the trail, its direction and the room along the whole text (RunLabelRules.Place)
                var center = new float2(row.CenterX, row.CenterZ);
                if (label.PlacedOutline == null || !ReferenceEquals(label.PlacedOutline, row.OutlineXZ) || !label.PlacedCenter.Equals(center))
                {
                    RunLabelRules.LabelPlace place = RunLabelRules.Place(row.OutlineXZ, center);
                    label.PlacedOutline = row.OutlineXZ;
                    label.PlacedCenter = center;
                    label.PlacedXZ = place.Pos;
                    label.HasAxis = place.HasAxis;
                    label.Axis = place.Axis;
                    label.AcrossM = place.AcrossM;
                    label.Profile = place.Profile;
                    label.OffRun = place.OffRun;
                    label.ExtentM = RunLabelRules.Extent(row.OutlineXZ);
                    Places++;
                }
                float3 pos = new float3(label.PlacedXZ.x, 0f, label.PlacedXZ.y);   // the height each time: the ground may have been graded
                pos.y = TerrainUtils.SampleHeight(ref hd, pos) + Tuning.LiftM;
                label.Pos = pos;
                if (label.Parts.Count == 0 || label.Text != text || label.Band != row.Band || label.GradePct != row.GradePct ||
                    label.Scheme != m_BuiltScheme || label.Dark != m_BuiltDark)
                {
                    label.Dark = m_BuiltDark;
                    label.Text = text;
                    label.Band = row.Band;
                    label.GradePct = row.GradePct;
                    label.Scheme = m_BuiltScheme;
                    BuildMeshes(label);
                    label.AppliedStep = -1;
                    m_Step = -1;                            // the new meshes carry alpha 255: re-apply the current step
                }
            }
            m_Gone.Clear();
            foreach (KeyValuePair<Entity, Label> kv in m_Labels)
            {
                if (!m_Seen.Contains(kv.Key))
                    m_Gone.Add(kv.Key);
            }
            for (int i = 0; i < m_Gone.Count; i++)
            {
                DisposeLabel(m_Labels[m_Gone[i]]);
                m_Labels.Remove(m_Gone[i]);
            }
            foreach (KeyValuePair<Entity, Label> kv in m_Labels)
                m_Draw.Add(kv.Value);
        }

        /// <summary>Night by the dark signal (the lights' own window); false until it is ready.</summary>
        private bool DarkNow() => m_DarkSignal != null && m_DarkSignal.Ready && m_DarkSignal.DarkNow;

        /// <summary>The game's TextMeshPro text mesh -> one Mesh per atlas page, vertex colors = the band color (TextLabelMesh).</summary>
        private void BuildMeshes(Label label)
        {
            DisposeParts(label);
            RunLabelRules.LabelRgb(label.Band, m_BuiltScheme, label.GradePct, label.Dark, out byte r, out byte g, out byte b);
            // the overlay text material reads vertex colors as linear: hand it the linear form, so the name draws in the band's color
            var colour = new Color32(RunLabelRules.VertexByte(r), RunLabelRules.VertexByte(g), RunLabelRules.VertexByte(b), 255);
            TextLabelMesh.Build(m_Overlay.GetTextMesh(), label.Text, colour, new Vector2(Tuning.SizeW, Tuning.SizeH),
                Tuning.FontSize, "SkiRunLabel " + label.Text, MaterialFor,
                (mesh, material, colours) => label.Parts.Add(new Part { Mesh = mesh, Material = material, Colours = colours, Scratch = new Color32[colours.Length] }),
                out label.TextWidth, out label.TextHeight);
            MeshBuilds++;
        }

        /// <summary>A material per font atlas texture: the game's overlay text material with the atlas parameters copied from TMP's.</summary>
        private Material MaterialFor(Material tmpMaterial)
        {
            if (tmpMaterial == null)
                return null;
            Texture atlas = tmpMaterial.mainTexture;
            if (atlas == null)
                return null;
            if (m_Materials.TryGetValue(atlas, out Material cached) && cached != null)
                return cached;
            if (m_TextMaterialSource == null)
            {
                if (m_OverlayConfigQuery.IsEmptyIgnoreFilter ||
                    !m_PrefabSystem.TryGetSingletonPrefab(m_OverlayConfigQuery, out OverlayConfigurationPrefab config) ||
                    config.m_TextMaterial == null)
                {
                    if (!m_NoMaterialLogged)
                    {
                        m_NoMaterialLogged = true;
                        Mod.Log.Warn("RunLabels: the overlay text material is not available — no run names until the next load");
                    }
                    return null;
                }
                m_TextMaterialSource = config.m_TextMaterial;
                // The piste map outlines (overlay curves, config.m_CurveMaterial) would draw over the names. The labels take the queue after
                // the curves when it stays in their HDRP band (RunLabelRules.QueueAbove), as the plan labels do.
                int textQ = m_TextMaterialSource.renderQueue, curveQ = config.m_CurveMaterial != null ? config.m_CurveMaterial.renderQueue : -1;
                m_LabelQueue = curveQ >= 0 ? RunLabelRules.QueueAbove(textQ, curveQ) : textQ;
                Mod.Log.Info($"RunLabels: text queue {textQ}, outline queue {curveQ}, labels drawn at {m_LabelQueue}" +
                             (m_LabelQueue > curveQ ? " (over the piste map outlines)" : " (NOT over the outlines: another HDRP band or no room in it)"));
            }
            var material = new Material(m_TextMaterialSource) { name = "SkiRunLabel text" };    // as GetOverlayTextMaterial :1147-1153
            m_Overlay.CopyFontAtlasParameters(tmpMaterial, material);                           // :667-672
            if (m_LabelQueue > 0)
                material.renderQueue = m_LabelQueue;
            m_Materials[atlas] = material;
            return material;
        }

        /// <summary>Each trail label's shown share step (RunLabelRules.NameShow). True when one moved (the alpha is applied again).</summary>
        private bool RefreshShown()
        {
            bool moved = false, hubOpen = m_Hub.IsOpen, followsSnow = m_Ribbon.NamesFollowSnow;
            foreach (Label label in m_Labels.Values)
            {
                int key = !label.IsTrail ? TrailRibbonRules.ShowSteps
                    : TrailRibbonRules.ShowKey(RunLabelRules.NameShow(hubOpen, followsSnow, label.IsBowl, label.BowlSnow,
                        label.IsBowl ? 1f : m_Ribbon.LabelShowOf(label.Run)));
                if (key != label.ShowKey)
                {
                    label.ShowKey = key;
                    moved = true;
                }
            }
            return moved;
        }

        /// <summary>The fade: vertex alpha = step / AlphaSteps of every label, times its trail's shown share (TrailRibbonRules.LabelAlpha).
        /// Only when the step or a shown share moves.</summary>
        private void ApplyAlpha(int step)
        {
            byte zoomA = RunLabelRules.AlphaByte(step);
            foreach (Label label in m_Labels.Values)
            {
                int applied = step * (TrailRibbonRules.ShowSteps + 1) + label.ShowKey;
                if (label.AppliedStep == applied)
                    continue;
                label.AppliedStep = applied;
                byte a = TrailRibbonRules.LabelAlpha(zoomA, label.ShowKey);
                for (int p = 0; p < label.Parts.Count; p++)
                {
                    Part part = label.Parts[p];
                    for (int k = 0; k < part.Colours.Length; k++)
                    {
                        Color32 c = part.Colours[k];
                        c.a = (byte)(c.a * a / 255);
                        part.Scratch[k] = c;
                    }
                    part.Mesh.colors32 = part.Scratch;
                }
            }
        }


        private void Draw(Camera cam, float zoom)
        {
            float3 camPos = m_Camera.position;
            float3 pivot = Pivot(camPos);
            float3 right = cam.transform.right;
            float2 cameraRight = math.normalizesafe(right.xz, new float2(1f, 0f));
            TerrainHeightData hd = m_Terrain.GetHeightData();
            VanillaOutline outline = VanillaOutline.Read(m_OutlineQuery);
            float nameScale = VanillaNameScale.Read(EntityManager, m_CitySystem.City);   // the district panel's name size, as vanilla's names
            LastNameScale = nameScale;
            int drawn = 0, narrow = 0, beyond = 0;
            for (int i = 0; i < m_Draw.Count; i++)
            {
                Label label = m_Draw[i];
                if (m_Editing.Contains(label.Run) || label.ShowKey == 0)
                    continue;   // an edit hides it; with the hub closed a trail with no snow has no name on the ground
                if (!RunLabelRules.InRange(label.Pos.x - pivot.x, label.Pos.z - pivot.z, zoom))
                    continue;
                float natural = AreaUtils.CalculateLabelScale(camPos, label.Pos) * Tuning.ScaleK * nameScale;   // :127-132 at 1.7.0f1
                if (!RunLabelRules.InLabelDistance(natural))
                {
                    label.NarrowHidden = false;
                    beyond++;
                    continue;                                       // beyond vanilla's label distance (district names are hidden there too)
                }
                // the outline's inner half at the label's distance, as the piste map sizes the segments around it
                float stroke = RunLabelRules.StrokeInside(outline.LineScaleAt(math.distance(camPos, label.Pos)));
                LastStrokeM = stroke;
                // fitted along and across the trail; a trail too narrow on screen for its name hides the name,
                // along the whole text where the label has a direction (its ends must stay inside a bending trail too)
                float scale = 0f;
                bool fits = !label.OffRun && (label.Profile.Known
                    ? RunLabelRules.FitLabel(natural, label.TextWidth, label.TextHeight, label.ExtentM, label.Profile, stroke, label.NarrowHidden, out scale)
                    : RunLabelRules.FitLabel(natural, label.TextWidth, label.TextHeight, label.ExtentM, label.AcrossM, stroke, label.NarrowHidden, out scale));
                label.NarrowHidden = !fits;
                if (!fits)
                {
                    narrow++;
                    continue;
                }
                float halfWidth = 0.5f * label.TextWidth * scale, halfHeight = 0.5f * label.TextHeight * scale;
                float2 direction = cameraRight;
                if (label.HasAxis)
                {
                    label.Flipped = RunLabelRules.ReadsFlipped(label.Axis, cameraRight, label.Flipped);
                    direction = label.Flipped ? -label.Axis : label.Axis;
                }
                float2 side = new float2(-direction.y, direction.x);
                float slopeAlong = SlopeOver(ref hd, label.Pos, direction, math.max(halfWidth, Tuning.MinSlopeSpanM));
                float slopeAcross = SlopeOver(ref hd, label.Pos, side, math.max(halfHeight, Tuning.MinSlopeSpanM));
                RunLabelRules.TextBasis(direction, slopeAlong, slopeAcross, out float3 axisX, out float3 axisY, out float3 normal);
                quaternion q = quaternion.LookRotation(-normal, axisY);                   // as AreaUtils.CalculateLabelRotation (:115-119), on the slope
                Quaternion rotation = new Quaternion(q.value.x, q.value.y, q.value.z, q.value.w);
                float y = ClearY(ref hd, label.Pos, axisX, axisY, halfWidth, halfHeight, Tuning.LiftM);
                Matrix4x4 matrix = Matrix4x4.TRS(new Vector3(label.Pos.x, y, label.Pos.z), rotation, new Vector3(scale, scale, scale));
                for (int p = 0; p < label.Parts.Count; p++)
                {
                    Part part = label.Parts[p];
                    Graphics.DrawMesh(part.Mesh, matrix, part.Material, 0, cam, 0, null, false, false);
                }
                drawn++;
            }
            LastDrawn = drawn;
            LastNarrow = narrow;
            LastBeyond = beyond;
            Draws++;
        }

        /// <summary>The center height that keeps the text's plane above the ground under all of it (RunLabelRules.ClearAlong). Never below the anchor's own height.</summary>
        internal static float ClearY(ref TerrainHeightData hd, float3 center, float3 axisX, float3 axisY, float halfWidth, float halfHeight, float lift)
        {
            float top = center.y - lift;
            for (int i = 0; i < RunLabelRules.ClearAlong; i++)
            {
                float3 along = axisX * (halfWidth * RunLabelRules.ClearFraction(i, RunLabelRules.ClearAlong));
                for (int j = 0; j < RunLabelRules.ClearAcross; j++)
                {
                    float3 offset = along + axisY * (halfHeight * RunLabelRules.ClearFraction(j, RunLabelRules.ClearAcross));
                    top = math.max(top, TerrainUtils.SampleHeight(ref hd, center + offset) - offset.y);
                }
            }
            return top + lift;
        }

        private static float SlopeOver(ref TerrainHeightData hd, float3 center, float2 direction, float span)
        {
            float3 step = new float3(direction.x, 0f, direction.y) * span;
            return (TerrainUtils.SampleHeight(ref hd, center + step) - TerrainUtils.SampleHeight(ref hd, center - step)) / (2f * span);
        }

        private float3 Pivot(float3 fallback)
        {
            try
            {
                IGameCameraController controller = m_Camera.activeCameraController;
                if (controller != null)
                {
                    Vector3 p = controller.pivot;
                    return new float3(p.x, p.y, p.z);
                }
            }
            catch (Exception)
            {
                // a controller being torn down: the camera position
            }
            return fallback;
        }

        private float ReadZoom()
        {
            try
            {
                IGameCameraController controller = m_Camera.activeCameraController;
                return controller != null ? controller.zoom : 0f;
            }
            catch (Exception)
            {
                return 0f;   // a controller being torn down: the labels are hidden for the frame
            }
        }


        private static void DisposeParts(Label label)
        {
            for (int p = 0; p < label.Parts.Count; p++)
            {
                if (label.Parts[p].Mesh != null)
                    UnityEngine.Object.Destroy(label.Parts[p].Mesh);
            }
            label.Parts.Clear();
        }

        private static void DisposeLabel(Label label) => DisposeParts(label);

        private void ReleaseAll()
        {
            foreach (Label label in m_Labels.Values)
                DisposeLabel(label);
            m_Labels.Clear();
            m_Draw.Clear();
            m_Editing.Clear();
            foreach (Material m in m_Materials.Values)
            {
                if (m != null)
                    UnityEngine.Object.Destroy(m);
            }
            m_Materials.Clear();
            m_TextMaterialSource = null;
            m_LabelQueue = 0;
            m_BuiltRevision = int.MinValue;
            m_BuiltRebuilds = -1;
            m_Step = -1;
        }

        private void HandleException(Exception e)
        {
            m_Disabled = true;
            m_Error.Fail(nameof(SkiRunLabelSystem), " — the run names on the hill are off until the next game load (everything else keeps " +
                                                    "working). Please report this stack", e);
            try
            {
                ReleaseAll();
            }
            catch (Exception)
            {
                // already in the failure path. The "!!!" line carries the cause
            }
        }
    }
}
