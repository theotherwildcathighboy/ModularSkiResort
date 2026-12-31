// Dev-only companion mod (README.md). Inert unless the game starts with --uiDeveloperMode. This flag opens the
// UI debug port the commands arrive through.

using System;
using System.Linq;
using Colossal.Logging;
using Game;
using Game.Modding;

namespace SkiTestBridge
{
    public sealed partial class Mod : IMod
    {
        internal static readonly ILog Log = LogManager.GetLogger(nameof(SkiTestBridge)).SetShowsErrorsInUI(false);

        public void OnLoad(UpdateSystem updateSystem)
        {
            bool devMode = Environment.GetCommandLineArgs()
                .Any(a => a.IndexOf("uiDeveloperMode", StringComparison.OrdinalIgnoreCase) >= 0);
            if (!devMode)
            {
                Log.Info("Inert: the game was launched without --uiDeveloperMode.");
                return;
            }
            NativeInput.CheckLayout();
            updateSystem.UpdateAt<TestBridgeSystem>(SystemUpdatePhase.UIUpdate);
            // Before InitializeSystem (Modification2): an Updated tag added in UIUpdate is cleaned up that same frame, unseen.
            updateSystem.UpdateAt<TestBridgeOffGridSystem>(SystemUpdatePhase.Modification1);
            // Op guard: after the start-of-frame barrier played its commands, after the modification phases, before the UI, at the end of the frame.
            updateSystem.UpdateAfter<TestBridgeGuardSystem, Game.EndFrameBarrier>(SystemUpdatePhase.MainLoop);
            updateSystem.UpdateAt<TestBridgeGuardSystem>(SystemUpdatePhase.ModificationEnd);
            updateSystem.UpdateBefore<TestBridgeGuardSystem>(SystemUpdatePhase.UIUpdate);
            updateSystem.UpdateAfter<TestBridgeGuardSystem>(SystemUpdatePhase.LateUpdate);
            RegisterExtra(updateSystem);
            Log.Info("Active: commands on engine.call(\"skitest.cmd\", json).");
        }

        public void OnDispose()
        {
            NativeInput.ReleaseAll();
        }
    }
}
