// tools/testbridge/SystemCostRules.cs - which mod systems the bridge's `perf systemCost` may Update extra times (TestBridgeSystem.Perf.cs).
// Pure file: System and System.Collections.Generic only (tests/ResortBatch links it: SystemCostTests).
using System;
using System.Collections.Generic;

namespace SkiTestBridge
{
    /// <summary>The phase rule of the system cost op. Phases are Game.SystemUpdatePhase names.</summary>
    public static class SystemCostRules
    {
        /// <summary>The per-frame phases. Every other phase runs once per load, save or tool apply (Deserialize: a load clear that
        /// destroys every trail, a structural retrofit that exits a running city), and a name not listed (a phase a game patch adds)
        /// counts as one of those.</summary>
        public static readonly HashSet<string> PerFramePhases = new HashSet<string>(StringComparer.Ordinal)
        {
            "MainLoop", "LateUpdate",
            "Modification1", "Modification2", "Modification2B", "Modification3", "Modification4", "Modification4B", "Modification5",
            "ModificationEnd",
            "PreSimulation", "PostSimulation", "GameSimulation", "EditorSimulation",
            "Rendering", "PreCulling", "CompleteRendering",
            "PreTool", "PostTool", "ToolUpdate",
            "UIUpdate", "UITooltip", "Raycast",
        };

        /// <summary>Null when a system registered in <paramref name="phases"/> may get extra Updates, else why not: "no phase" (no
        /// phase runs it, so another system's own code drives it) or the phases, comma-separated, when any of them is not per-frame.</summary>
        public static string SkipReason(IReadOnlyCollection<string> phases)
        {
            if (phases == null || phases.Count == 0)
                return "no phase";
            foreach (string p in phases)
                if (!PerFramePhases.Contains(p))
                    return string.Join(",", phases);
            return null;
        }
    }
}
