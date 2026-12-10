// SkiDaySystem.Warm (r88, the r87 check): the ski-day pass's call tree is compiled on a worker thread at the first Game-mode preload, once
// per process (SkiWarmUp, the T349 pattern of SkiResortStatsSystem.Warm.cs and SkiRiderSystem.DayWarm.cs), so the first passes of the
// process do not pay Mono's first-use compile on a game frame.
// Why (logs of r85 and r87, docs research field 2026-12-10): "SkiDays [cost] main thread per pass: mean 0.269 ms, max 9.363 ms over 64
// passes" at the first measurement of the game run (r87; r85: max 6.975 ms), where every later load of the same game run measured max
// 0.83-1.28 ms on the same save family. The first pass with work is left out of the measurement already (RecordCost: the one-off compile
// of Schedule); the max is a later pass that runs a path for the first time in the process (the first fresh decision, the first census or
// walker scan applied, the first month or hour step), which only a per-process cost explains. Which step it was is not in the logs;
// the [cost] line now names the slowest pass's steps (SkiDaySystem.cs RecordCost) for the next check.
// Roots: SkiDaySystem (every partial file, its nested types: the jobs' Execute bodies compile for Mono too, harmless: Burst runs them) and
// the pure rules of the day. Nothing runs, nothing is written: only code is compiled. One "SkiDays [warm]" line at the first pass with
// work, with "ready" yes / no.

using System;
using System.Threading.Tasks;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiDaySystem
    {
        private static bool s_WarmStarted, s_WarmNoted, s_WarmLogged;
        private static volatile bool s_WarmDone;
        private static volatile string s_WarmText;
        private static string s_WarmAtPass;

        /// <summary>The walk's roots (every method, nested types, the call tree below).</summary>
        internal static readonly Type[] WarmRoots = { typeof(SkiDaySystem), typeof(SkiDayRules), typeof(SkiDayTiming) };

        /// <summary>Once per process, at the first Game-mode preload (the loading screen): the walk on a worker thread.</summary>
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
                    s_WarmText = $"stopped: {e.GetType().Name}: {e.Message} (the first passes pay their first-use cost)";
                }
                s_WarmDone = true;
            });
        }

        /// <summary>At the first pass with work of the process: was the walk done.</summary>
        private static void NoteWarmAtPass()
        {
            if (s_WarmNoted)
                return;
            s_WarmNoted = true;
            s_WarmAtPass = s_WarmDone ? "ready at the first pass with work" : "NOT ready at the first pass with work (it paid part of the first-use compile)";
        }

        /// <summary>The warm line, once per process, after the pass's timer (PIPELINE: no log line in a timed region).</summary>
        private static void FlushWarmLine()
        {
            if (s_WarmAtPass == null || s_WarmLogged)
                return;
            s_WarmLogged = true;
            Mod.Log.Info($"SkiDays [warm]: the ski-day pass's call tree: {(s_WarmDone ? s_WarmText ?? "done" : "still compiling")}; {s_WarmAtPass}");
        }
    }
}
