// Cat track tool keys. Pattern of LiftLineHotkeySystem. Its engine notes (EngineNotes/LiftLineHotkeySystem.md) cover the action plumbing:
// an inactive tool never ticks (ToolSystem.cs:312-327). GetAction is null before RegisterKeyBindings (ModSetting.cs:289-292). Mod actions
// start disabled (ProxyAction.cs:322-349).
// ToggleCatTrackGradeTool (default Ctrl+Shift+K) calls CatTrackGradeToolSystem.TryActivate("hotkey") / Deactivate, in a loaded city.
// The Build key (BuildLiftLine, default Enter) is shared with the lift tool. LiftLineHotkeySystem keeps it live while either tool is open
// (one writer of shouldBeEnabled). This system reads the press while the grading tool is active and calls RequestApply.
// Two mode keys are live only while the tool is open (this system is their one writer): CatTrackDeleteMode (default Ctrl+Shift+D) toggles
// the tool's Delete mode, CatTrackSkiWay (default Ctrl+Shift+J) its Ski way profile. As they are enabled
// only while the tool is open, their liveness probe runs then: once per load, ProbeDelayFrames after the first opening, with a warning if
// the conflict resolver disabled one (InputConflictResolution.cs:138-198). A modifier binding conflicts with a plain vanilla key only when
// one side's composite disallows modifiers (ProxyBinding.cs:822-825). Ctrl+Shift+Q stays live beside
// the vanilla camera's Q (D and W are camera keys too).
// UIUpdate, SystemOrder.cs:67: every frame, paused or not. Logs: one ARMED / INERT line per load. One line if a key is not live 120 frames
// after the load (the toggle) or after the tool first opened (the mode keys).

using System;
using Colossal.Serialization.Entities;
using Game;
using Game.Input;
using Game.SceneFlow;
using SkiResortMod.Settings;

namespace SkiResortMod.Systems
{
    public sealed partial class CatTrackGradeHotkeySystem : GameSystemBase
    {
        /// <summary>A key that is live only while the tool is open, with its once-per-load liveness probe.</summary>
        private sealed class ModeKey
        {
            public string Name, ChipName;
            public ProxyAction Action;
            public int Probe = -1;
        }

        private CatTrackGradeToolSystem m_Tool;
        private ProxyAction m_Toggle, m_Build;
        private readonly ModeKey m_DeleteMode = new ModeKey { Name = SkiResortSettings.ActCatTrackDeleteMode, ChipName = "Delete cat tracks" };
        private readonly ModeKey m_SkiWay = new ModeKey { Name = SkiResortSettings.ActCatTrackSkiWay, ChipName = "Ski way" };
        private HotkeyState m_State;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Tool = World.GetOrCreateSystemManaged<CatTrackGradeToolSystem>();
            Mod.Log.Info($"{nameof(CatTrackGradeHotkeySystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_State.Reset();
            try
            {
                m_Toggle = Hotkeys.TryGet(SkiResortSettings.ActToggleCatTrackGrade);
                m_Build = Hotkeys.TryGet(SkiResortSettings.ActBuildLiftLine);
                foreach (ModeKey k in new[] { m_DeleteMode, m_SkiWay })
                {
                    k.Probe = -1;
                    k.Action = Hotkeys.TryGet(k.Name);
                    if (k.Action != null)
                        k.Action.shouldBeEnabled = false;
                }
                bool inGame = mode.IsGame();
                if (m_Toggle != null)
                    m_Toggle.shouldBeEnabled = inGame;
                if (!inGame)
                    return;
                if (m_Toggle == null || m_Build == null)
                {
                    Hotkeys.WarnInert("Grade", m_Toggle, SkiResortSettings.ActToggleCatTrackGrade, m_Build);
                    return;
                }
                m_State.Arm();
                SkiLog.Armed("Grade [keys]", $"Grade [keys]: ARMED — {SkiResortSettings.ActToggleCatTrackGrade} toggles the cat track tool, " +
                             $"{SkiResortSettings.ActBuildLiftLine} (shared with the lift tool) grades and builds while it is open, " +
                             $"{m_DeleteMode.Name} toggles its delete mode ({(m_DeleteMode.Action != null ? "registered" : "NOT registered")}), " +
                             $"{m_SkiWay.Name} its Ski way profile ({(m_SkiWay.Action != null ? "registered" : "NOT registered")}); " +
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
            SkiPerfMeter.End(ref m_PerfSlot, nameof(CatTrackGradeHotkeySystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_State.Disabled || !m_State.Armed)
                return;
            try
            {
                GameManager gm = GameManager.instance;
                if (gm == null || gm.isGameLoading)
                    return;
                bool active = m_Tool.IsActive;
                m_State.Probe("Grade", m_Toggle, SkiResortSettings.ActToggleCatTrackGrade);
                if (m_Toggle.WasPressedThisFrame())
                {
                    if (active)
                        m_Tool.Deactivate();
                    else
                        m_Tool.TryActivate("hotkey");
                }
                if (active && m_Build.WasPressedThisFrame())
                    m_Tool.RequestApply();
                if (Pressed(m_DeleteMode, active))
                    m_Tool.ToggleDeleteMode("key");
                if (Pressed(m_SkiWay, active))
                    m_Tool.ToggleSkiWay("key");
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        /// <summary>Keeps a mode key live exactly while the tool is open, runs its probe, and reads its press.</summary>
        private static bool Pressed(ModeKey k, bool active)
        {
            if (k.Action == null)
                return false;
            if (k.Action.shouldBeEnabled != active)
            {
                k.Action.shouldBeEnabled = active;
                if (active && k.Probe < 0)
                    k.Probe = Hotkeys.ProbeDelayFrames;   // once per load (0 = done)
            }
            if (active && k.Probe > 0 && --k.Probe == 0 && !k.Action.enabled)
                Mod.Log.Warn($"Grade [keys]: {k.Name} is not live {Hotkeys.ProbeDelayFrames} frames after the tool opened (probable key conflict with a " +
                             $"vanilla action, InputConflictResolution.cs:138-198) — rebind it; the hub's {k.ChipName} chip still works");
            return active && k.Action.WasPressedThisFrame();
        }

        private void Fail(Exception e) =>
            m_State.Fail(nameof(CatTrackGradeHotkeySystem), " — grading keys disabled until the next game load", e);
    }
}
