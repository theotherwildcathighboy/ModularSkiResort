// SkiWorldPickSystem: a plain left click with the default tool on a skiing cim selects
// that citizen (the vanilla info panel and follow camera), and on a trail opens the hub on it (Trails view, that trail picked, camera
// unchanged). Vanilla selection always wins: the pick acts only when the default tool's own click selected nothing.
// - Order (decompile 1.7.0f1): MainLoop runs ToolSystem (PreTool, ToolUpdate, PostTool) before UIUpdateSystem (SystemOrder.cs:58, :67).
//   DefaultToolSystem.OnUpdate (ToolUpdate) handles the press: Apply -> SelectTempEntity sets ToolSystem.selected to the hovered object,
//   or to Null when nothing is hovered (DefaultToolSystem.cs:905, :946-956, :1145-1149), synchronously (jobHandle.Complete). This system
//   runs at PostTool, after it, so ToolSystem.selected already holds vanilla's answer: not Null = vanilla won, we do nothing. A cim
//   selection written here reaches SelectedInfoUISystem at UIUpdate in the same frame (SystemOrder.cs:1023), so nothing clears it.
// - The click: Mouse.current.leftButton pressed this frame (the default tool's "Mouse Apply" action is the left button; its binding lives
//   in the input asset, not the decompile, so the button is read directly, the SkiMergeOverlaySystem idiom), the default tool active,
//   and the raycast flags without DebugDisable / UIDisable (the default tool's own gate, DefaultToolSystem.cs:903; UIDisable mirrors
//   InputManager.controlOverWorld, ToolRaycastSystem.cs:105-112).
// - What the click tests (WorldPickRules): the camera ray (ToolRaycastSystem.CalculateRaycastLine, the tool raycast's own line) marched to
//   the terrain, the visible riders (SkiRiderSystem.VisibleBodies, composed poses) as capsules in front of that terrain point, then the
//   catalog outlines (every row: trails, cat tracks, bowls, 1.0.x run areas) at that point, the smallest first.
// - An empty click while an info panel is open only closes the panel (vanilla), so it opens no trail (WorldPickRules.Decide).
// - The cim: SelectedInfoUISystem.SetSelection(body), as the hub's rider-name click (SkiResortHubUISystem.Riders.cs ApplySelectRider),
//   plus vanilla's citizen selection sound (DefaultToolSystem.PlaySelectedSound, :880-897). No hover highlight on a cim: vanilla's is a
//   Temp copy of the hovered object (CreateDefinitionsJob), which on a rider in custody would make a second creature the custody core
//   does not know.
// - The trail: SkiResortHubUISystem.QueueWorldPick (applied at UIUpdate: the area switch, the hub open, the worldPick binding the UI
//   turns into the Trails view with that trail picked).
// - Hover: while the hub shows its piste map (SkiResortHubUISystem.PisteMapVisible) and the default tool is active, the trail of the shown
//   area under the cursor gets the piste map's own hover emphasis (SkiResortHubUISystem.SetWorldHover; a hub row hover wins). It
//   re-tests only when the camera ray or the catalog moved. Nothing per frame otherwise: two bool reads and a return.
// Phase: PostTool (Mod.cs). Main thread. Game mode only.
// LOG DISCIPLINE: ARMED once per load; one "Pick [cim]" line per cim pick and one "Hub [pick]" line (SkiResortHubUISystem) per trail pick; the first click of a
// load that picked nothing says why (one line); a slow pick or hover (over SlowMs) once per load; an EXCEPTION line that disables the
// system for the load. Lines written inside the timed click go through m_Lines (flushed after the timing).
// Engine notes: EngineNotes/SkiWorldPickSystem.md

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Audio;
using Game.Citizens;
using Game.Common;
using Game.Prefabs;
using Game.Rendering;
using Game.Simulation;
using Game.Tools;
using Game.UI.InGame;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;
using Purpose = Colossal.Serialization.Entities.Purpose;   // Game.Citizens has a Purpose too

namespace SkiResortMod.Systems
{
    public sealed partial class SkiWorldPickSystem : GameSystemBase
    {
        private static class Tuning
        {
            /// <summary>A click or a hover test slower than this (ms) is logged once per load.</summary>
            public const double SlowMs = 2.0;
            /// <summary>The camera ray moved less than this (m, either end): the hover keeps its last answer.</summary>
            public const float RayStillM = 0.01f;
        }

        private ToolSystem m_ToolSystem;
        private DefaultToolSystem m_DefaultTool;
        private ToolRaycastSystem m_ToolRaycast;
        private SelectedInfoUISystem m_SelectedInfo;
        private CameraUpdateSystem m_Camera;
        private TerrainSystem m_Terrain;
        private AudioManager m_Audio;
        private SkiRiderSystem m_Riders;
        private SkiRunCatalogSystem m_Catalog;
        private SkiResortHubUISystem m_Hub;

        private TerrainHeightData m_Heights;
        private Func<float2, float> m_HeightAt;

        private readonly List<Entity> m_Bodies = new List<Entity>(256);
        private readonly List<WorldPickRules.Body> m_Poses = new List<WorldPickRules.Body>(256);
        private readonly List<float2[]> m_Rings = new List<float2[]>(128);
        private readonly List<int> m_RingRows = new List<int>(128);
        private readonly List<string> m_Lines = new List<string>(4);

        private bool m_Game, m_Disabled, m_ErrorLogged, m_NoneLogged, m_SlowLogged, m_HoverLogged;
        private Entity m_Hover;
        private float3 m_HoverA, m_HoverB;
        private Entity m_HoverShown;
        private int m_HoverRevision = int.MinValue;

        /// <summary>Counters for the dev tab / DUMP: clicks that qualified, vanilla wins, cims, trails, panel closes, misses, hover tests.</summary>
        public int Clicks, VanillaWins, CimPicks, TrailPicks, PanelCloses, Misses, HoverTests;
        public double MaxClickMs, MaxHoverMs;

        public string StateText() =>
            $"game {m_Game}, disabled {m_Disabled}; clicks {Clicks}: vanilla {VanillaWins}, cim {CimPicks}, trail {TrailPicks}, " +
            $"panel closed {PanelCloses}, nothing {Misses}; max click {MaxClickMs:F2} ms; hover tests {HoverTests}, max {MaxHoverMs:F2} ms, " +
            $"hovered {SkiLog.Ent(m_Hover)}";

        protected override void OnCreate()
        {
            base.OnCreate();
            m_ToolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            m_DefaultTool = World.GetOrCreateSystemManaged<DefaultToolSystem>();
            m_ToolRaycast = World.GetOrCreateSystemManaged<ToolRaycastSystem>();
            m_SelectedInfo = World.GetOrCreateSystemManaged<SelectedInfoUISystem>();
            m_Camera = World.GetOrCreateSystemManaged<CameraUpdateSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Audio = World.GetOrCreateSystemManaged<AudioManager>();
            m_Riders = World.GetOrCreateSystemManaged<SkiRiderSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiRunCatalogSystem>();
            m_Hub = World.GetOrCreateSystemManaged<SkiResortHubUISystem>();
            m_HeightAt = p => TerrainUtils.SampleHeight(ref m_Heights, new float3(p.x, 0f, p.y));
            Mod.Log.Info($"{nameof(SkiWorldPickSystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Game = mode == GameMode.Game;
            m_Disabled = m_ErrorLogged = m_NoneLogged = m_SlowLogged = m_HoverLogged = false;
            m_Hover = Entity.Null;
            m_HoverShown = Entity.Null;
            m_HoverRevision = int.MinValue;
            m_HoverA = m_HoverB = new float3(float.NaN);
            Clicks = VanillaWins = CimPicks = TrailPicks = PanelCloses = Misses = HoverTests = 0;
            MaxClickMs = MaxHoverMs = 0;
            m_Lines.Clear();
            if (m_Game)
                SkiLog.Armed("WorldPick", "Pick: ARMED. A left click with the default tool that vanilla selects nothing with picks a visible " +
                             $"cim (a {WorldPickRules.BodyHeightM:F1} x {WorldPickRules.BodyRadiusM:F1} m capsule, {WorldPickRules.ScreenFrac:P0} " +
                             "of the half view far away, never behind the terrain) and selects it, else the smallest trail outline at the " +
                             "terrain point and opens the hub on it (not when the click only closed an info panel); the trail under the " +
                             "cursor is emphasized while the hub shows its piste map");
        }

        protected override void OnUpdate()
        {
            if (m_Disabled || !m_Game)
                return;
            try
            {
                bool defaultTool = m_ToolSystem.activeTool == m_DefaultTool;
                bool overWorld = (m_ToolRaycast.raycastFlags & (RaycastFlags.DebugDisable | RaycastFlags.UIDisable)) == 0;
                UpdateHover(defaultTool, overWorld);
                UnityEngine.InputSystem.Mouse mouse = UnityEngine.InputSystem.Mouse.current;
                bool pressed = mouse != null && mouse.leftButton.wasPressedThisFrame;
                if (WorldPickRules.ClickQualifies(m_Game, defaultTool, pressed, overWorld))
                    Click();
            }
            catch (Exception e)
            {
                m_Disabled = true;
                ClearHover();
                if (!m_ErrorLogged)
                {
                    m_ErrorLogged = true;
                    Mod.Log.Error($"!!! {nameof(SkiWorldPickSystem)} EXCEPTION: clicking a cim or a trail picks nothing until the next game load:\n{e}");
                }
            }
            finally
            {
                if (m_Lines.Count > 0)
                {
                    foreach (string line in m_Lines)
                        Mod.Log.Info(line);
                    m_Lines.Clear();
                }
            }
        }

        // ================================================================ the click

        private void Click()
        {
            long t0 = Stopwatch.GetTimestamp();
            Clicks++;
            Entity vanilla = m_ToolSystem.selected;
            if (vanilla != Entity.Null)
            {
                VanillaWins++;   // the default tool's click selected something this frame: it wins, no ray work
                return;
            }
            // The panel the player saw before this click: SelectedInfoUISystem refreshes at UIUpdate, later this frame.
            bool panelWasOpen = m_SelectedInfo.selectedEntity != Entity.Null;
            if (!Ray(out float3 o, out float3 d, out float len, out float fovTan))
                return;
            m_Heights = m_Terrain.GetHeightData();
            float tTerrain = float.PositiveInfinity;
            bool terrain = m_Heights.isCreated && WorldPickRules.TerrainHit(o, d, len, m_HeightAt, out tTerrain, out _);
            if (!terrain)
                tTerrain = float.PositiveInfinity;

            int tested = CollectBodies();
            int cim = WorldPickRules.PickBody(o, d, len, m_Poses, fovTan, tTerrain + WorldPickRules.TerrainSlackM, out float tCim);
            int ring = -1;
            float areaM2 = 0f;
            if (cim < 0 && terrain && !panelWasOpen)
            {
                CollectRings(Entity.Null, false);
                ring = WorldPickRules.PickOutline((o + d * tTerrain).xz, m_Rings, out areaM2);
            }
            WorldPickRules.PickKind kind = WorldPickRules.Decide(false, cim >= 0, ring >= 0, panelWasOpen);
            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            MaxClickMs = Math.Max(MaxClickMs, ms);
            switch (kind)
            {
                case WorldPickRules.PickKind.Skier:
                {
                    Entity body = m_Bodies[cim];
                    m_SelectedInfo.SetSelection(body);
                    m_ToolSystem.selectedIndex = -1;
                    PlayCitizenSound(body);
                    CimPicks++;
                    m_Lines.Add($"Pick [cim] selected {SkiLog.Ent(body)} at {tCim:F0} m ({m_Poses.Count} visible of {tested} riders, terrain " +
                                $"{(terrain ? tTerrain.ToString("F0") + " m" : "none")}, {ms:F2} ms)");
                    break;
                }
                case WorldPickRules.PickKind.Trail:
                {
                    SkiRunCatalogSystem.RunRow row = m_Catalog.GetRow(m_RingRows[ring]);
                    TrailPicks++;
                    m_Hub.QueueWorldPick(row.Entity, row.Gate, $"click at {tTerrain:F0} m, {areaM2:F0} m² outline of {m_Rings.Count}, {ms:F2} ms");
                    break;
                }
                default:
                    if (panelWasOpen && cim < 0)
                        PanelCloses++;
                    else
                        Misses++;
                    if (!m_NoneLogged)
                    {
                        m_NoneLogged = true;
                        m_Lines.Add($"Pick [none] first empty click this load: {(panelWasOpen ? "it closed an info panel (no trail opens)" : terrain ? "no cim, no trail outline at the terrain point" : "the ray met no terrain")}; " +
                                    $"{m_Poses.Count} visible riders tested, {ms:F2} ms; later ones are counted (DUMP)");
                    }
                    break;
            }
            if (ms > Tuning.SlowMs && !m_SlowLogged)
            {
                m_SlowLogged = true;
                m_Lines.Add($"Pick [slow] a click took {ms:F2} ms ({m_Poses.Count} riders, {m_Rings.Count} outlines); later ones only raise the max (DUMP)");
            }
        }

        /// <summary>The tool raycast's own line (ToolRaycastSystem.CalculateRaycastLine, :69-78): origin, unit direction, length, and
        /// tan(fov / 2) as RaycastSystem.PerformRaycast uses it.</summary>
        private bool Ray(out float3 o, out float3 d, out float len, out float fovTan)
        {
            o = d = default;
            len = fovTan = 0f;
            if (!m_Camera.TryGetViewer(out Viewer viewer) || viewer.camera == null)
                return false;
            Line3.Segment line = ToolRaycastSystem.CalculateRaycastLine(viewer.camera);
            o = line.a;
            len = math.distance(line.a, line.b);
            if (len < 1e-3f)
                return false;
            d = (line.b - line.a) / len;
            fovTan = math.tan(math.radians(viewer.camera.fieldOfView) * 0.5f);
            return true;
        }

        private int CollectBodies()
        {
            m_Bodies.Clear();
            m_Poses.Clear();
            if (m_Riders == null)
                return 0;
            int read = m_Riders.VisibleBodies(m_Bodies);
            for (int i = 0; i < m_Bodies.Count; i++)
            {
                Transform pose = m_Riders.ComposedPose(m_Bodies[i]);
                m_Poses.Add(new WorldPickRules.Body { Feet = pose.m_Position, Up = math.mul(pose.m_Rotation, new float3(0f, 1f, 0f)) });
            }
            return read;
        }

        /// <summary>The catalog outlines: all rows, or (onlyShown) the rows of one area (the hover: the piste map draws only those).</summary>
        private void CollectRings(Entity shown, bool onlyShown)
        {
            m_Rings.Clear();
            m_RingRows.Clear();
            int n = m_Catalog.RowCount;
            for (int i = 0; i < n; i++)
            {
                SkiRunCatalogSystem.RunRow row = m_Catalog.GetRow(i);
                if (onlyShown && row.Gate != shown)
                    continue;
                if (row.OutlineXZ == null || row.OutlineXZ.Length < 3)
                    continue;
                m_Rings.Add(row.OutlineXZ);
                m_RingRows.Add(i);
            }
        }

        /// <summary>Vanilla's citizen selection sound (DefaultToolSystem.PlaySelectedSound, 1.7.0f1:880-897; CitizenUtils.GetCitizenSelectedSound).
        /// Silent when the creature has no citizen.</summary>
        private void PlayCitizenSound(Entity body)
        {
            EntityManager em = EntityManager;
            if (!em.HasComponent<Game.Creatures.Resident>(body))
                return;
            Entity citizen = em.GetComponentData<Game.Creatures.Resident>(body).m_Citizen;
            if (!em.Exists(citizen) || !em.HasComponent<Citizen>(citizen) || !em.HasComponent<PrefabRef>(citizen))
                return;
            Entity clip = CitizenUtils.GetCitizenSelectedSound(em, citizen, em.GetComponentData<Citizen>(citizen),
                em.GetComponentData<PrefabRef>(citizen).m_Prefab);
            if (clip != Entity.Null)
                m_Audio.PlayUISound(clip);
        }

        // ================================================================ the hover

        private void UpdateHover(bool defaultTool, bool overWorld)
        {
            if (!WorldPickRules.HoverQualifies(m_Game, defaultTool, overWorld, m_Hub.PisteMapVisible))
            {
                ClearHover();
                return;
            }
            if (!Ray(out float3 o, out float3 d, out float len, out _))
            {
                ClearHover();
                return;
            }
            float3 b = o + d * len;
            Entity shown = m_Hub.ShownSign;
            int revision = m_Catalog.Revision;
            if (shown == m_HoverShown && revision == m_HoverRevision && math.distance(o, m_HoverA) < Tuning.RayStillM &&
                math.distance(b, m_HoverB) < Tuning.RayStillM)
                return;   // the ray and the outlines are where they were: same answer
            long t0 = Stopwatch.GetTimestamp();
            m_HoverA = o;
            m_HoverB = b;
            m_HoverShown = shown;
            m_HoverRevision = revision;
            HoverTests++;
            Entity hit = Entity.Null;
            m_Heights = m_Terrain.GetHeightData();
            if (m_Heights.isCreated && WorldPickRules.TerrainHit(o, d, len, m_HeightAt, out float t, out _))
            {
                CollectRings(shown, true);
                int ring = WorldPickRules.PickOutline((o + d * t).xz, m_Rings, out _);
                if (ring >= 0)
                    hit = m_Catalog.GetRow(m_RingRows[ring]).Entity;
            }
            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            MaxHoverMs = Math.Max(MaxHoverMs, ms);
            if (hit != m_Hover)
            {
                m_Hover = hit;
                m_Hub.SetWorldHover(hit);
                if (hit != Entity.Null && !m_HoverLogged)
                {
                    m_HoverLogged = true;
                    m_Lines.Add($"Pick [hover] first world hover this load: trail {SkiLog.Ent(hit)} ({m_Rings.Count} outlines of the shown area, {ms:F2} ms); later ones are counted (DUMP)");
                }
            }
            if (ms > Tuning.SlowMs && !m_SlowLogged)
            {
                m_SlowLogged = true;
                m_Lines.Add($"Pick [slow] a hover test took {ms:F2} ms ({m_Rings.Count} outlines); later ones only raise the max (DUMP)");
            }
        }

        private void ClearHover()
        {
            m_HoverA = m_HoverB = new float3(float.NaN);
            m_HoverRevision = int.MinValue;
            if (m_Hover == Entity.Null)
                return;
            m_Hover = Entity.Null;
            m_Hub?.SetWorldHover(Entity.Null);
        }
    }
}
