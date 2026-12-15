// The hub Stats rebuild's warm-up steps (StatsWarmRules.Next): a cold rebuild takes the loose ends and the run-link worker on frames of
// their own, each once, and waits a bounded time for the worker; a warm rebuild runs at once.

using System;
using SkiResortMod.Systems;
using Act = SkiResortMod.Systems.StatsWarmRules.Act;

namespace ResortBatch
{
    public static class StatsWarmTests
    {
        private const int Max = 30;

        public static void Run(Func<bool, string, string, bool> check)
        {
            const string w = "SW-1";
            int step = 0, waited = 0;
            check(StatsWarmRules.Next(ref step, false, false, false, false, ref waited, Max) == Act.Rebuild && step == 0, w,
                  "warm (loose ends cached, the links built this load): the rebuild runs at once");

            // the first rebuild of a load: loose ends, start the worker, two frames of waiting, then its answers and the rebuild
            step = 0;
            Act[] seen =
            {
                StatsWarmRules.Next(ref step, true, true, false, false, ref waited, Max),
                StatsWarmRules.Next(ref step, true, true, false, false, ref waited, Max),
                StatsWarmRules.Next(ref step, true, false, true, false, ref waited, Max),
                StatsWarmRules.Next(ref step, true, false, true, false, ref waited, Max),
                StatsWarmRules.Next(ref step, true, false, true, true, ref waited, Max),
            };
            check(seen[0] == Act.LooseEnds && seen[1] == Act.StartLinks && seen[2] == Act.WaitLinks && seen[3] == Act.WaitLinks &&
                  seen[4] == Act.FinishLinks && step == 0, "SW-2",
                  $"first rebuild of a load: {string.Join(", ", seen)}; the loose ends stay stale meanwhile and are not run twice");

            // a worker that never finishes: the rebuild waits at most Max frames, then builds the graph itself
            step = 0;
            int held = 0;
            Act a;
            while ((a = StatsWarmRules.Next(ref step, false, held == 0, held > 0, false, ref waited, Max)) != Act.FinishLinks && held < 1000)
                held++;
            check(held == Max && step == 0, "SW-3", $"a stuck worker holds the rebuild {held} frame(s) (at most {Max}), then it rebuilds ({a})");

            // a trail edit later in the load: only the loose ends (the links were warmed this load); the next rebuild is warm again
            step = 0;
            Act e1 = StatsWarmRules.Next(ref step, true, false, false, false, ref waited, Max);
            Act e2 = StatsWarmRules.Next(ref step, true, false, false, false, ref waited, Max);
            Act e3 = StatsWarmRules.Next(ref step, false, false, false, false, ref waited, Max);
            check(e1 == Act.LooseEnds && e2 == Act.Rebuild && e3 == Act.Rebuild, "SW-4",
                  $"after a trail change: {e1}, then {e2} (even if the cache moved again meanwhile); the next one {e3}");
        }
    }
}
