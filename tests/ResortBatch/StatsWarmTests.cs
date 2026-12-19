// The hub Stats rebuild's warm-up steps (StatsWarmRules.Next): a cold rebuild takes the loose ends and the run-link worker on frames of
// their own, each once, and waits a bounded time for the worker; a warm rebuild runs at once. SW-5..SW-9: a trail edit rebuilds at once. SW-10:
// paused, the heartbeat skips its rebuild unless the world, an Options value or an area price moved (SW-11).

using System;
using System.IO;
using System.Text.RegularExpressions;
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

            // a trail edit rebuilds the hub rows at once (park on shows its Edit within a frame or two, not at the heartbeat)
            const float gap = StatsWarmRules.TrailEditMinIntervalS;
            check(StatsWarmRules.TrailEditNow(8, 7, 100.2f, 100f), "SW-5",
                  "a trail edit 0.2 s after a heartbeat rebuild: rebuilt now (no quiet wait, no heartbeat)");
            check(!StatsWarmRules.TrailEditNow(7, 7, 105f, 100f), "SW-6", "no trail edit since the last rebuild: no trail-edit rebuild");
            check(!StatsWarmRules.TrailEditNow(9, 8, 100f + gap * 0.5f, 100f) && StatsWarmRules.TrailEditNow(9, 8, 100f + gap * 1.01f, 100f), "SW-7",
                  $"an edit inside the {gap} s gap waits for its end, then rebuilds (a burst costs at most {1f / gap:F0} rebuilds a second)");
            check(gap <= 0.2f, "SW-8", $"the gap {gap} s stays under the 200 ms a click may take to show");

            // the system must call the rule with the trails' Version and remember the Version it rebuilt from
            string src = Regex.Replace(File.ReadAllText(Path.Combine("mod", "SkiResortMod", "Systems", "SkiResortStatsSystem.cs")), @"\s+", " ");
            check(src.Contains("StatsWarmRules.TrailEditNow(m_FrozenTrails.Version, m_SigTrails, now, m_LastRebuildTime)") &&
                  src.Contains("m_SigTrails = m_FrozenTrails.Version;"), "SW-9",
                  "SkiResortStatsSystem.OnUpdate asks TrailEditNow with TrailSystem.Version, and Rebuild stores m_SigTrails");

            // SW-10: paused with nothing moved, the heartbeat does not rebuild; a move or the running game does
            check(StatsWarmRules.HeartbeatRebuilds(false, 5, 5), "SW-10", "running: every due heartbeat rebuilds");
            check(!StatsWarmRules.HeartbeatRebuilds(true, 5, 5), "SW-10", "paused, the world signature unchanged: no rebuild");
            check(StatsWarmRules.HeartbeatRebuilds(true, 6, 5), "SW-10", "paused, a placement / road / rename moved the signature: rebuild");
            check(src.Contains("StatsWarmRules.HeartbeatRebuilds(") && src.Contains("m_WorldSigAtRebuild = "), "SW-10",
                  "SkiResortStatsSystem asks HeartbeatRebuilds and stores the signature at each rebuild");
            // SW-11: paused, an Options edit, a default price or a hub area price / pass plan / "Use default" edit moves the signature
            ulong sig0 = StatsWarmRules.PausedWorldSig(7, 8, 9, 3, 4);
            check(sig0 == StatsWarmRules.PausedWorldSig(7, 8, 9, 3, 4), "SW-11", "the same counters: the same signature (no rebuild)");
            check(StatsWarmRules.HeartbeatRebuilds(true, StatsWarmRules.PausedWorldSig(7, 8, 9, 4, 4), sig0), "SW-11",
                  "paused, an Options edit or a Money view default price (settings applied): rebuild");
            check(StatsWarmRules.HeartbeatRebuilds(true, StatsWarmRules.PausedWorldSig(7, 8, 9, 3, 5), sig0), "SW-11",
                  "paused, a hub area price / pass plan / Use default edit: rebuild");
            check(StatsWarmRules.HeartbeatRebuilds(true, StatsWarmRules.PausedWorldSig(8, 8, 9, 3, 4), sig0), "SW-11",
                  "paused, a placement still moves it");
            check(src.Contains("SkiResortSettings.AppliedCount") && src.Contains("m_LiftTicket.AreaEditCount"), "SW-11",
                  "the stats' WorldSig reads the settings apply count and the area edit count");
            string set = Regex.Replace(File.ReadAllText(Path.Combine("mod", "SkiResortMod", "Settings", "SkiResortSettings.cs")), @"\s+", " ");
            check(set.Contains("public override void Apply() { base.Apply(); AppliedCount++; }"), "SW-11", "SkiResortSettings.Apply bumps AppliedCount");
            string prices = File.ReadAllText(Path.Combine("mod", "SkiResortMod", "Systems", "SkiLiftTicketSystem.Prices.cs"));
            int edit = prices.IndexOf("internal string EditArea(", StringComparison.Ordinal);
            check(edit > 0 && prices.IndexOf("AreaEditCount++;", edit, StringComparison.Ordinal) > edit, "SW-11", "EditArea bumps AreaEditCount");
        }
    }
}
