// SkiResortStatsSystem.Warm (T349, TEST-SLOT-2-REPORT FAIL 2): the load hold's stats rebuild (T338: the boards' lift names and
// capacities at load) took 44.85 ms on the main thread on the first load of the process, 8.84 ms on the next load, ~0.5 ms later in the
// same load. Session 1 had the same shape (39.78 ms first, 2.3-6.8 ms on later loads). Its problems step: 2.61 / 2.34 ms on the first load
// of each session, 0.01 ms on every other load. The per-process part (~36 ms) is first-use cost: Mono compiles the rebuild's ~4,000 lines
// and every method it calls at the first call, on that game frame (SkiWarmUp header).
// Fix: the rebuild's call tree is compiled on a worker thread at the first Game-mode preload (during the loading screen), so it is done
// long before the load hold asks for the rebuild (1.3 s after the load in slot 2). The day ledger (SkiResortDaySystem: its first pass took
// 6.14 ms in session 1) rides along as a second root. The rebuild itself and its timing do not change.
// The per-load part (2.3-8.8 ms on later loads) is not proven: the first rebuild of a load waits on its query writers
// (CompleteDependency x 3) and builds the run-link graph. The "Stats [cost] first rebuild this load" line splits it by section and job
// wait for the next slot.
// One "Stats [warm]" line at the first rebuild after the walk finished, with "ready at the first rebuild" yes / no.

using System;
using System.Threading.Tasks;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiResortStatsSystem
    {
        private static bool s_WarmStarted, s_WarmAsked;
        private static volatile bool s_WarmDone;
        private static volatile string s_WarmText;
        private static string s_WarmAtRebuild;

        /// <summary>The walk's roots: the stats rebuild and the day ledger (every method, nested types, the call tree below).</summary>
        private static readonly Type[] WarmRoots = { typeof(SkiResortStatsSystem), typeof(SkiResortDaySystem) };

        /// <summary>Once per process, at the first Game-mode preload: the compile walk on a worker thread.</summary>
        private static void StartWarm()
        {
            if (s_WarmStarted)
                return;
            s_WarmStarted = true;
            Task.Run(() =>
            {
                try
                {
                    s_WarmText = SkiWarmUp.Run(WarmRoots, null).Text();
                }
                catch (Exception e)
                {
                    s_WarmText = $"stopped: {e.GetType().Name}: {e.Message} (the first rebuild pays its first-use cost)";
                }
                s_WarmDone = true;
            });
        }

        /// <summary>At the start of the first rebuild of the process: was the walk done.</summary>
        private static void NoteWarmAtRebuild()
        {
            if (s_WarmAsked)
                return;
            s_WarmAsked = true;
            s_WarmAtRebuild = s_WarmDone ? "ready at the first rebuild" : "NOT ready at the first rebuild (it paid part of the first-use compile)";
        }

        /// <summary>After a rebuild (outside its timer): the [warm] line once the walk finished.</summary>
        private static void LogWarm()
        {
            string text = s_WarmText;
            if (text == null)
                return;
            s_WarmText = null;
            if (SkiResortMod.Settings.SkiResortSettings.DiagnosticsOn)   // the slow-rebuild WARN stays on
                Mod.Log.Info($"Stats [warm]: the rebuild and the day ledger: {text}; {s_WarmAtRebuild}");
        }
    }
}
