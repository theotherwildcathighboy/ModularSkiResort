// Quick runs tool keys and the every-frame watch. The pattern is the same as CatTrackGradeHotkeySystem. EngineNotes/LiftLineHotkeySystem.md
// covers the action plumbing:
//   * An inactive tool never ticks (ToolSystem.cs:312-327).
//   * GetAction is null before RegisterKeyBindings (ModSetting.cs:289-292).
//   * Mod actions start disabled (ProxyAction.cs:322-349).
// ToggleQuickRunsTool (default Ctrl+Shift+Q) calls QuickRunsToolSystem.TryActivate("hotkey") or Deactivate, in a loaded city. It is inert
// while the Quick runs option is off (TryActivate refuses and logs).
// The Build key (BuildLiftLine, default Enter) is shared with the lift tool. LiftLineHotkeySystem keeps it live while any of our build
// tools is open (one writer of shouldBeEnabled). This system reads the press while the Quick runs tool is active and calls RequestEnter.
// The planner has no key for its knobs. The hub hides the Lifts, Mix, Shuffle and Way home knobs, so there is
// no key or key hint to remove here. The Build key builds the cat tracks and runs. The lifts have their own hub button.
// Every frame, the system also calls the tool's TickWatch. The bind line after a build also runs while the tool is closed.
// The system runs in UIUpdate (SystemOrder.cs:67), every frame, paused or not.
// Logs: one ARMED / INERT line per load. One line if the toggle is not live 120 frames after the load.

using System;
using Colossal.Serialization.Entities;
using Game;
using Game.Input;
using Game.SceneFlow;
using SkiResortMod.Settings;

namespace SkiResortMod.Systems
{
    public sealed partial class QuickRunsHotkeySystem : GameSystemBase
    {
        private QuickRunsToolSystem m_Tool;
        private ProxyAction m_Toggle, m_Build;
        private HotkeyState m_State;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Tool = World.GetOrCreateSystemManaged<QuickRunsToolSystem>();
            Mod.Log.Info($"{nameof(QuickRunsHotkeySystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_State.Reset();
            try
            {
                m_Toggle = Hotkeys.TryGet(SkiResortSettings.ActToggleQuickRuns);
                m_Build = Hotkeys.TryGet(SkiResortSettings.ActBuildLiftLine);
                bool inGame = mode.IsGame();
                if (m_Toggle != null)
                    m_Toggle.shouldBeEnabled = inGame;
                if (!inGame)
                    return;
                if (m_Toggle == null || m_Build == null)
                {
                    Hotkeys.WarnInert("QuickRuns", m_Toggle, SkiResortSettings.ActToggleQuickRuns, m_Build);
                    return;
                }
                m_State.Arm();
                SkiLog.Armed("QuickRuns [keys]", $"QuickRuns [keys]: ARMED — {SkiResortSettings.ActToggleQuickRuns} toggles the Quick runs tool (inert while the option " +
                             $"is off), {SkiResortSettings.ActBuildLiftLine} (shared with the lift tool) scans, builds or plants while it is open; " +
                             "rebind in Options ▸ Modular Ski Resort ▸ Key bindings");
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(QuickRunsHotkeySystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_State.Disabled)
                return;
            try
            {
                m_Tool.TickWatch();
                if (!m_State.Armed)
                    return;
                GameManager gm = GameManager.instance;
                if (gm == null || gm.isGameLoading)
                    return;
                bool active = m_Tool.IsActive;
                m_State.Probe("QuickRuns", m_Toggle, SkiResortSettings.ActToggleQuickRuns);
                if (m_Toggle.WasPressedThisFrame())
                {
                    if (active)
                        m_Tool.Deactivate();
                    else
                        m_Tool.TryActivate("hotkey");
                }
                if (active && m_Build.WasPressedThisFrame())
                    m_Tool.RequestEnter();
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        private void Fail(Exception e) =>
            m_State.Fail(nameof(QuickRunsHotkeySystem), " — Quick runs keys disabled until the next game load", e);
    }
}
