// r108: one area-season state, the hub's night word, the snow-open churn while "Patchy". Where-tags `season/SE108-*`.
// - SE108-SEASON  SkiResortScore.SeasonRunsOf: the score's SummerMode (no counted run other than a cat track) reads 0, so an open cat
//                 track alone keeps no area open; a winter count passes; unknown (-1) reads 0. Result.SeasonRuns is the same rule.
// - SE108-NIGHT   HubRules.LiftClosedWhyOf: outside the lift hours is Night, the last reason (a ruin, debris, the player's Close, a storm,
//                 a blocked top and a timed opening each win over it); value 7 (bindings.ts LIFT_CLOSED_WHY, gate R17).
// - SE108-CHURN   P24: routing now reads the snow-open bit, so its churn is measured. RunSnowRules.NextState over a share that wanders
//                 inside the "Patchy" band (CloseBelowShare to OpenAtShare) never flips; a noisy share around the band's middle flips far
//                 less than a plain 50 % threshold would.
// - SE108-SRC     every season consumer reads Result.SeasonRuns (ski days, off-season staff, tourism bonus, tickets, hub, lift billing).

using System;
using System.IO;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;

namespace ResortBatch
{
    public static class R108Tests
    {
        private const string Dir = "mod/SkiResortMod/Systems";

        public static void Run(Func<bool, string, string, bool> check)
        {
            Season(check);
            Night(check);
            Churn(check);
            Sources(check);
        }

        private static void Season(Func<bool, string, string, bool> check)
        {
            var summer = SkiResortScore.ScoreFlags.SummerMode;
            check(SkiResortScore.SeasonRunsOf(3, summer) == 0, "SE108-SEASON", "a summer area (cat tracks only) reads open runs");
            check(SkiResortScore.SeasonRunsOf(3, summer | SkiResortScore.ScoreFlags.OpenEstimated) == 0, "SE108-SEASON",
                  "SummerMode with another flag reads open runs");
            check(SkiResortScore.SeasonRunsOf(4, SkiResortScore.ScoreFlags.None) == 4, "SE108-SEASON", "a winter count is not passed through");
            check(SkiResortScore.SeasonRunsOf(0, SkiResortScore.ScoreFlags.None) == 0, "SE108-SEASON", "no counted run reads open");
            check(SkiResortScore.SeasonRunsOf(-1, SkiResortScore.ScoreFlags.None) == 0, "SE108-SEASON", "an unknown count reads open");
            var r = new SkiResortScore.Result { RunsCounted = 5, Flags = summer };
            check(r.SeasonRuns == 0 && r.RunsCounted == 5, "SE108-SEASON", "Result.SeasonRuns does not follow SeasonRunsOf (or changed RunsCounted)");
            r.Flags = SkiResortScore.ScoreFlags.None;
            check(r.SeasonRuns == 5, "SE108-SEASON", "Result.SeasonRuns drops a winter count");
        }

        private static void Night(Func<bool, string, string, bool> check)
        {
            check((byte)LiftClosedWhy.Night == 7, "SE108-NIGHT", "LiftClosedWhy.Night is not 7 (bindings.ts pairs it)");
            check(HubRules.LiftClosedWhyOf(false, false, false, false, false, false, true) == LiftClosedWhy.Night, "SE108-NIGHT",
                  "outside the hours is not Night");
            check(HubRules.LiftClosedWhyOf(false, false, false, false, false, false, false) == LiftClosedWhy.None, "SE108-NIGHT",
                  "inside the hours is not None");
            check(HubRules.LiftClosedWhyOf(false, false, false, false, false) == LiftClosedWhy.None, "SE108-NIGHT",
                  "the old call (no night input) is not None");
            check(HubRules.LiftClosedWhyOf(true, false, false, false, false, false, true) == LiftClosedWhy.Player &&
                  HubRules.LiftClosedWhyOf(false, true, false, false, false, false, true) == LiftClosedWhy.NoTrail &&
                  HubRules.LiftClosedWhyOf(false, true, true, false, false, false, true) == LiftClosedWhy.Opening &&
                  HubRules.LiftClosedWhyOf(false, false, false, true, false, false, true) == LiftClosedWhy.Destroyed &&
                  HubRules.LiftClosedWhyOf(false, false, false, false, true, false, true) == LiftClosedWhy.Debris &&
                  HubRules.LiftClosedWhyOf(false, false, false, false, false, true, true) == LiftClosedWhy.Storm,
                  "SE108-NIGHT", "a real reason does not win over the night");
        }

        private static void Churn(Func<bool, string, string, bool> check)
        {
            // Inside the band, from either side: no flip in 10,000 passes.
            var rng = new Random(108);
            foreach (RunSnowState start in new[] { RunSnowState.Open, RunSnowState.Closed })
            {
                RunSnowState s = start;
                int flips = 0;
                for (int i = 0; i < 10000; i++)
                {
                    float share = RunSnowRules.CloseBelowShare + (float)rng.NextDouble() * (RunSnowRules.OpenAtShare - RunSnowRules.CloseBelowShare) * 0.999f;
                    RunSnowState n = RunSnowRules.NextState(s, share);
                    if (n != s) flips++;
                    s = n;
                }
                check(flips == 0, "SE108-CHURN", $"a {start} trail flips {flips} times while its share stays Patchy");
            }
            // A share that drifts (a random walk, +-1 point a pass, kept in 0.30-0.70: past both bars) and a worst case of white noise
            // (+-12 points every pass): the hysteresis vs a plain 50 % bar. Real shares drift; the noise case is a bound, reported.
            Walk(check, rng, true, 0.01f, 10);
            Walk(check, rng, false, 0.12f, 4);
        }

        private static void Walk(Func<bool, string, string, bool> check, Random rng, bool drift, float step, int factor)
        {
            RunSnowState h = RunSnowState.Open;
            bool plain = true;
            int hFlips = 0, pFlips = 0;
            float share = 0.5f;
            for (int i = 0; i < 10000; i++)
            {
                float d = ((float)rng.NextDouble() * 2f - 1f) * step;
                share = drift ? Math.Max(0.30f, Math.Min(0.70f, share + d)) : 0.5f + d;
                RunSnowState n = RunSnowRules.NextState(h, share);
                if (n != h) hFlips++;
                h = n;
                bool p = share >= 0.5f;
                if (p != plain) pFlips++;
                plain = p;
            }
            string what = drift ? $"a drifting share (+-{step:F2} a pass)" : $"white noise around 0.50 (+-{step:F2})";
            Console.WriteLine($"R108  SE108-CHURN {what}, 10,000 passes: {hFlips} flips with the hysteresis, {pFlips} with a plain 50 % bar");
            check(hFlips * factor <= pFlips, "SE108-CHURN", $"{what}: the hysteresis does not damp the churn {factor}x ({hFlips} vs {pFlips})");
        }

        private static void Sources(Func<bool, string, string, bool> check)
        {
            Pin(check, "SkiDaySystem.cs", "RunsCounted = known ? r.SeasonRuns : 0", 1);
            Pin(check, "OffSeasonStaffSystem.cs", "v.Result.SeasonRuns == 0", 1);
            Pin(check, "ResortTourismBonusSystem.cs", "ColdTourismRules.IsOpenArea(r.Efficiency, r.SeasonRuns)", 1);
            Pin(check, "SkiLiftTicketSystem.cs", "view.Result.SeasonRuns : 0", 2);
            Pin(check, "SkiResortStatsSystem.cs", "? r.SeasonRuns : 0", 2);
            Pin(check, "SkiLiftChargeSystem.cs", "v.Result.SeasonRuns : 0", 1);
        }

        private static void Pin(Func<bool, string, string, bool> check, string file, string text, int count)
        {
            string s = File.ReadAllText(Path.Combine(Dir, file));
            int n = Regex.Matches(s, Regex.Escape(text)).Count;
            check(n == count, "SE108-SRC", $"{file}: \"{text}\" found {n} times, expected {count}");
        }
    }
}
