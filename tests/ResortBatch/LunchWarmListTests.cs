// LW-3 (r12, test slot 6 finding 2; r101: the rider system's WarmWalk replaced the lunch name lists, so LW-1 / LW-2 went with them): the
// rider system's warm walk starts at the Game-mode preload and the lunch pass notes whether it was ready.
// LW-4 (r12/lunch2, test slot 7): BoardFrom holds a ready taker for its lunch ask (HoldForLunchAsk) before it boards a line rider.

using System;
using System.IO;
using System.Text.RegularExpressions;

namespace ResortBatch
{
    public static class LunchWarmListTests
    {
        private const string LunchFile = "mod/SkiResortMod/Systems/SkiRiderSystem.Lunch.cs";
        private const string RiderFile = "mod/SkiResortMod/Systems/SkiRiderSystem.cs";
        private const string WarmFile = "mod/SkiResortMod/Systems/SkiRiderSystem.Warm.cs";

        public static void Run(Func<bool, string, string, bool> check)
        {
            if (!check(File.Exists(LunchFile) && File.Exists(WarmFile) && File.Exists(RiderFile), "LW-3",
                       "the lunch sources are found from " + Directory.GetCurrentDirectory()))
                return;
            string rider = File.ReadAllText(RiderFile), warm = File.ReadAllText(WarmFile), lunch = File.ReadAllText(LunchFile);
            check(warm.Contains("new WarmWalk(") && warm.Contains("typeof(SkiRiderSystem), typeof(SkiLunchRules), typeof(LunchBufferRule)"), "LW-3",
                  "the rider system's warm walk roots on the whole system and the lunch rules");
            check(Regex.IsMatch(rider, @"mode\s*==\s*GameMode\.Game\)\s*\{?\s*s_Warm\.Start\(\)"), "LW-3",
                  "OnGamePreload starts the warm walk in Game mode only");
            check(lunch.Contains("s_Warm.Note(\"lunch pass\");"), "LW-3", "the lunch pass notes whether the warm walk was ready");
            check(rider.Contains("FlushLunchLines();") && rider.Contains("s_Warm.Flush();"), "LW-3",
                  "the lunch and warm log lines are written after the frame's timer");
            // r12/lunch2 (test slot 7): the board pass holds a ready taker until the line pass asked its lunch decision
            check(rider.Contains("if (lunchAsk && HoldForLunchAsk(r, lunchDay, lunchMinute, now))") &&
                  rider.Contains("bool lunchAsk = dayOpen && LunchAskOpen(out lunchDay, out lunchMinute);"), "LW-4",
                  "BoardFrom asks HoldForLunchAsk before it boards a line rider (a base arrival is a lunch decision point)");
        }
    }
}
