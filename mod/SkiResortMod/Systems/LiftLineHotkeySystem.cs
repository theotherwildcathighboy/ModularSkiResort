// LiftLineHotkeySystem - the lift-line tool's two keys:
//   ToggleLiftLineTool (default Ctrl+Shift+L) calls LiftLineToolSystem.TryActivate("hotkey") or Deactivate, in a loaded city.
//   BuildLiftLine (default Enter) calls LiftLineToolSystem.RequestBuild(). It is live only while the tool is active.
// This system is the one writer of shouldBeEnabled for the Build key. The key is live while the lift tool, the grading tool or the Quick
// runs tool is open, or the trail tool holds a pending trail (TrailHotkeySystem reads the press and creates it). Two writers would fight every frame. CatTrackGradeHotkeySystem and QuickRunsHotkeySystem read the press for their own
// tools.
// The hotkey opens the tool with no lift type. The first station or loose end sets the type. The hub's line tiles open the tool with their
// type (SkiResortHubUISystem.ApplyLaunch). The system also tells the tool when a lift station is on the object tool, or when the vanilla
// Rebuild of a destroyed building is on (the upgrade tool with no prefab). The tool never ticks then.
// Engine notes: EngineNotes/LiftLineHotkeySystem.md

using System;
using Colossal.Serialization.Entities;
using Game;
using Game.Input;
using Game.SceneFlow;
using Game.Tools;
using SkiResortMod.Settings;

namespace SkiResortMod.Systems
{
    public sealed partial class LiftLineHotkeySystem : GameSystemBase
    {
        private LiftLineToolSystem m_Tool;
        private CatTrackGradeToolSystem m_Grade;
        private QuickRunsToolSystem m_QuickRuns;
        private TrailStrokeToolSystem m_Trail;   // Enter creates its pending trail (TrailHotkeySystem reads the press)
        private ToolSystem m_ToolSystem;
        private ObjectToolSystem m_ObjectTool;
        private UpgradeToolSystem m_UpgradeTool;
        private ProxyAction m_Toggle, m_Build;
        private HotkeyState m_State;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Tool = World.GetOrCreateSystemManaged<LiftLineToolSystem>();
            m_Grade = World.GetOrCreateSystemManaged<CatTrackGradeToolSystem>();
            m_QuickRuns = World.GetOrCreateSystemManaged<QuickRunsToolSystem>();
            m_Trail = World.GetOrCreateSystemManaged<TrailStrokeToolSystem>();
            m_ToolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            m_ObjectTool = World.GetOrCreateSystemManaged<ObjectToolSystem>();
            m_UpgradeTool = World.GetOrCreateSystemManaged<UpgradeToolSystem>();
            Mod.Log.Info($"{nameof(LiftLineHotkeySystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_State.Reset();
            try
            {
                m_Toggle = Hotkeys.TryGet(SkiResortSettings.ActToggleLiftLine);
                m_Build = Hotkeys.TryGet(SkiResortSettings.ActBuildLiftLine);
                bool inGame = mode.IsGame();
                if (m_Toggle != null)
                    m_Toggle.shouldBeEnabled = inGame;
                if (m_Build != null)
                    m_Build.shouldBeEnabled = false;
                if (!inGame)
                    return;
                if (m_Toggle == null || m_Build == null)
                {
                    Hotkeys.WarnInert("LiftLine", m_Toggle, SkiResortSettings.ActToggleLiftLine, m_Build);
                    return;
                }
                m_State.Arm();
                SkiLog.Armed("LiftLine [keys]", $"LiftLine [keys]: ARMED — {SkiResortSettings.ActToggleLiftLine} toggles the lift-line tool, " +
                             $"{SkiResortSettings.ActBuildLiftLine} builds (live only while the tool is open); rebind in Options ▸ Modular Ski Resort ▸ Key bindings");
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        // r238: PrefabBase.name makes a new string on every call (every frame while any object is placed); the answer is cached per prefab.
        private Game.Prefabs.PrefabBase m_LastPrefab;
        private bool m_LastIsStation;

        private bool IsStationPrefab(Game.Prefabs.PrefabBase prefab)
        {
            if (prefab == null)
                return false;
            if (!ReferenceEquals(prefab, m_LastPrefab))
            {
                m_LastPrefab = prefab;
                m_LastIsStation = SkiCatalog.StationByPrefab(prefab.name) != null;
            }
            return m_LastIsStation;
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(LiftLineHotkeySystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_State.Armed || m_State.Disabled)
                return;
            try
            {
                GameManager gm = GameManager.instance;
                if (gm == null || gm.isGameLoading)
                    return;
                bool active = m_Tool.IsActive;
                // The carrier window (LiftLineToolSystem.SetStationPlacing): a station on the object tool, or the vanilla Rebuild of a
                // destroyed building. Rebuild is the upgrade tool with no prefab (DestroyedBuildingSection.cs:85-94,
                // 1.7.0f1). Its Temp copy of a destroyed station also copies the line's end spans, their chairs and the next tower, and
                // ValidationHelpers checks them against the permanent chairs parked in the station (OverlapExisting, Error on 16 chairs).
                // The window is set here in UIUpdate; the tool emits its Temps no sooner than the frame after the toggle (ToolSystem
                // RequireFullUpdate, UpgradeToolSystem.cs:187), so the first validation already sees passable carriers.
                bool stationPlacing = m_ToolSystem.activeTool == m_ObjectTool && IsStationPrefab(m_ObjectTool.prefab);
                bool rebuilding = m_ToolSystem.activeTool == m_UpgradeTool && m_UpgradeTool.prefab == null;
                m_Tool.SetStationPlacing(stationPlacing || rebuilding);
                bool buildLive = active || m_Grade.IsActive || m_QuickRuns.IsActive || (m_Trail.Active && m_Trail.HasPending);
                if (m_Build.shouldBeEnabled != buildLive)
                    m_Build.shouldBeEnabled = buildLive;
                m_State.Probe("LiftLine", m_Toggle, SkiResortSettings.ActToggleLiftLine);
                if (m_Toggle.WasPressedThisFrame())
                {
                    if (active)
                        m_Tool.Deactivate();
                    else
                        m_Tool.TryActivate("hotkey");
                }
                if (active && m_Build.WasPressedThisFrame())
                    m_Tool.RequestBuild();
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        private void Fail(Exception e) =>
            m_State.Fail(nameof(LiftLineHotkeySystem), " — lift-line keys disabled until the next game load", e);
    }
}
