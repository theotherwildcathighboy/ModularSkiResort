// Dev-only companion mod (README.md). Inert unless the game starts with --uiDeveloperMode. This flag opens the
// UI debug port the commands arrive through.

using System;
using System.Linq;
using Colossal.Logging;
using Game;
using Game.Modding;

namespace SkiTestBridge
{
    public sealed class Mod : IMod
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
            // L1 hook proof (TestBridgeSystem.Hook.cs): idle until the hook op arms it. The hook sits in vanilla's ride release slot; the
            // test events where a bulldoze's Deleted stands (the SkiDeleteAllSystem slot).
            updateSystem.UpdateBefore<TestBridgeCustodyHookSystem, Game.Simulation.AmusementRideDeletedBuildingCleanupSystem>(SystemUpdatePhase.Modification4B);
            updateSystem.UpdateBefore<TestBridgeCustodyEventSystem, Game.Objects.SubElementDeleteSystem>(SystemUpdatePhase.PostTool);
            Log.Info("Active: commands on engine.call(\"skitest.cmd\", json).");
        }

        public void OnDispose()
        {
            NativeInput.ReleaseAll();
        }
    }
}
