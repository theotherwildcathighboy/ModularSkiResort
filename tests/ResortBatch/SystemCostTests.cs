// Tests for the bridge's `perf systemCost` phase rule (tools/testbridge/SystemCostRules.cs): only systems that run in per-frame phases
// alone get extra Updates. A load-phase system updated mid-session changes the city (the trail load clear destroys every trail).

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using SkiTestBridge;

namespace ResortBatch
{
    public static class SystemCostTests
    {
        /// <summary>The phases that run once per load, save or tool apply, or that no mod system needs measured.</summary>
        private static readonly HashSet<string> NotPerFrame = new HashSet<string>(StringComparer.Ordinal)
        {
            "Deserialize", "Serialize", "ApplyTool", "ClearTool", "LoadSimulation", "PrefabUpdate", "PrefabReferences", "Cleanup",
            "DebugGizmos",
        };

        public static void Run(Func<bool, string, string, bool> check)
        {
            const string W = "SystemCost";
            check(SystemCostRules.SkipReason(new[] { "GameSimulation" }) == null, W, "a simulation system is measured");
            check(SystemCostRules.SkipReason(new[] { "Modification4B", "UIUpdate", "Rendering" }) == null, W,
                  "a system in several per-frame phases is measured");
            check(SystemCostRules.SkipReason(new[] { "Deserialize" }) == "Deserialize", W, "a load-only system is skipped");
            check(SystemCostRules.SkipReason(new[] { "Modification1", "Deserialize" }) == "Modification1,Deserialize", W,
                  "a system that also runs in a load phase is skipped, the reason names its phases");
            check(SystemCostRules.SkipReason(new[] { "ApplyTool" }) != null, W, "a tool apply system is skipped");
            check(SystemCostRules.SkipReason(new string[0]) == "no phase" && SystemCostRules.SkipReason(null) == "no phase", W,
                  "a system no phase runs (another system drives it) is skipped");
            check(SystemCostRules.SkipReason(new[] { "SomeNewPhase" }) != null, W, "an unknown phase name counts as not per-frame");
            foreach (string p in NotPerFrame)
                check(!SystemCostRules.PerFramePhases.Contains(p), W, $"{p} is not a per-frame phase");

            // Every phase the mod registers a system in is sorted: per-frame, or listed above as not per-frame. A new phase in Mod.cs
            // needs that decision here before the bridge measures it.
            string modCs = CatalogGuardTests.RepoFile("mod/SkiResortMod/Mod.cs");
            if (!check(modCs != null, W, "mod/SkiResortMod/Mod.cs found"))
                return;
            var used = new SortedSet<string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(File.ReadAllText(modCs), @"SystemUpdatePhase\.(\w+)"))
                used.Add(m.Groups[1].Value);
            var unsorted = new List<string>();
            foreach (string p in used)
                if (!SystemCostRules.PerFramePhases.Contains(p) && !NotPerFrame.Contains(p))
                    unsorted.Add(p);
            check(used.Contains("Deserialize") && unsorted.Count == 0, W,
                  $"every phase in Mod.cs is sorted ({used.Count} used{(unsorted.Count > 0 ? "; unsorted: " + string.Join(", ", unsorted) : "")})");

            // The op filters through the rule before it Updates anything.
            string perf = CatalogGuardTests.RepoFile("tools/testbridge/TestBridgeSystem.Perf.cs");
            check(perf != null && File.ReadAllText(perf).Contains("string skip = SystemCostRules.SkipReason(phases);"), W,
                  "perf systemCost filters every system through SystemCostRules.SkipReason");
        }
    }
}
