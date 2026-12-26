// The hub's key: ToggleHub (Options, default Ctrl+Shift+J) opens and closes it, as a click on its button does, also while the button is
// hidden in the options. The TrailHotkeySystem pattern (EngineNotes/LiftLineHotkeySystem.md). UIUpdate, every frame, paused or not.

using System;
using Colossal.Serialization.Entities;
using Game;
using Game.Input;
using SkiResortMod.Settings;

namespace SkiResortMod.Systems
{
    public sealed partial class HubHotkeySystem : GameSystemBase
    {
        private const string Tag = "Hub";

        private SkiResortHubUISystem m_Hub;
        private ProxyAction m_Toggle;
        private HotkeyState m_State;   // armed in a game, the fail latch
        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Hub = World.GetOrCreateSystemManaged<SkiResortHubUISystem>();
            Mod.Log.Info($"{nameof(HubHotkeySystem)} created");
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            bool game = mode.IsGame();
            m_State.Reset();
            m_Toggle = Hotkeys.TryGet(SkiResortSettings.ActToggleHub);
            if (m_Toggle != null)
                m_Toggle.shouldBeEnabled = game;
            if (!game)
                return;
            if (m_Toggle == null)
            {
                Mod.Log.Info($"{Tag} [keys]: NOT REGISTERED ({SkiResortSettings.ActToggleHub}; RegisterKeyBindings missing or failed)");
                return;
            }
            m_State.Arm();
            SkiLog.Armed(Tag + " [keys]", $"{Tag} [keys]: ARMED, {SkiResortSettings.ActToggleHub} opens and closes the hub (default Ctrl+Shift+J)");
        }

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(HubHotkeySystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (!m_State.Armed || m_State.Disabled)
                return;
            try
            {
                if (m_Toggle.WasPressedThisFrame())
                    m_Hub.ToggleByKey();
            }
            catch (Exception e)
            {
                m_State.Fail(nameof(HubHotkeySystem), ", the hub's key is off until the next load", e);
            }
        }
    }
}
