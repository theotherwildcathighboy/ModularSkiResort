// The trail tool's toggle key. TrailStrokeToolSystem is a ToolBaseSystem, and an inactive tool never ticks
// (ToolSystem.cs:312-327), so the key is polled here, the QuickRunsHotkeySystem pattern (EngineNotes/LiftLineHotkeySystem.md):
//   * GetAction is null before RegisterKeyBindings (ModSetting.cs:289-292).
//   * Mod actions start disabled (ProxyAction.cs:322-349): enabled here in a loaded city.
// ToggleTrailTool (Options, no default key) cycles the trail tool: open, the bowl brush, closed. UIUpdate (SystemOrder.cs:67), every frame, paused or not.
// The Build key (BuildLiftLine, Enter by default, shared with the lift, grading and Quick runs tools) creates the trail tool's pending
// trail. LiftLineHotkeySystem stays the one writer of its shouldBeEnabled (live while a trail is pending); this system only reads the press.
// Logs: one ARMED line per load (or NOT REGISTERED), one line on the first press of a load.

using System;
using Colossal.Serialization.Entities;
using Game;
using Game.Input;
using SkiResortMod.Settings;

namespace SkiResortMod.Systems
{
    public sealed partial class TrailHotkeySystem : GameSystemBase
    {
        private const string Tag = "Trail tool";

        private TrailStrokeToolSystem m_Tool;
        private ProxyAction m_Toggle, m_Build;
        private bool m_Game, m_Disabled, m_KeyLogged;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Tool = World.GetOrCreateSystemManaged<TrailStrokeToolSystem>();
            Mod.Log.Info($"{nameof(TrailHotkeySystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Game = mode.IsGame();
            m_Disabled = m_KeyLogged = false;
            m_Toggle = Hotkeys.TryGet(SkiResortSettings.ActToggleTrailTool);
            m_Build = Hotkeys.TryGet(SkiResortSettings.ActBuildLiftLine);
            if (m_Toggle != null)
                m_Toggle.shouldBeEnabled = m_Game;
            if (m_Game)
                Mod.Log.Info(m_Toggle == null
                    ? $"{Tag} [keys]: NOT REGISTERED ({SkiResortSettings.ActToggleTrailTool}; RegisterKeyBindings missing or failed)"
                    : SkiLog.ArmedLine(Tag + " [keys]", $"{Tag} [keys]: ARMED, {SkiResortSettings.ActToggleTrailTool} cycles the trail tool: open, bowl brush, closed (default Ctrl+Shift+T)"));
        }

        protected override void OnUpdate()
        {
            if (!m_Game || m_Disabled)
                return;
            try
            {
                if (m_Build != null && m_Tool.Active && m_Tool.HasPending && m_Build.WasPressedThisFrame())
                {
                    string r = m_Tool.CreatePending("Build key");
                    Mod.Log.Info($"{Tag} [keys]: {m_Build.name} -> {r}");
                }
                ProxyAction a = m_Toggle;
                if (a == null || !a.WasPressedThisFrame())
                    return;
                if (!m_KeyLogged)
                {
                    m_KeyLogged = true;
                    Mod.Log.Info($"{Tag} [keys]: first press of {a.name} this load");
                }
                m_Tool.Toggle("key");
            }
            catch (Exception e)
            {
                m_Disabled = true;
                Mod.Log.Error($"!!! {nameof(TrailHotkeySystem)} EXCEPTION, the trail tool key is off until the next load:\n{e}");
            }
        }
    }
}
