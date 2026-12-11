// Tests for the shared helpers of the r99 cleanup (one rule per helper, the copies they replaced as the oracle).
//   SH-RS SkiCatalog.RunSurfaces: the run SurfacePrefab tables the run systems used to copy

using System;
using System.Linq;
using SkiResortMod.Systems;

namespace ResortBatch
{
    public static class SharedHelperTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            RunSurfaces();
        }

        private static void C(bool ok, string where, string msg) => s_Check(ok, where, msg);

        private static bool Same(string[] a, params string[] b) => a.SequenceEqual(b);

        // SH-RS
        private static void RunSurfaces()
        {
            const string W = "helpers SH-RS run surfaces";
            C(Same(SkiCatalog.RunSurfaces(false, false), "SkiRunGroomedA", "SkiRunSnowmakingA", "SkiRunNightA"), W,
                "the three injected runs (prop snow dress)");
            C(Same(SkiCatalog.RunSurfaces(true, false), "SkiRunGroomedA", "SkiRunSnowmakingA", "SkiRunNightA", "SkiRunNaturalA"), W,
                "plus the natural run (glades, outline)");
            C(Same(SkiCatalog.RunSurfaces(false, true), "SkiRunGroomedA", "SkiRunSnowmakingA", "SkiRunNightA", "SkiRunCatTrackA"), W,
                "plus the cat track (props, plumes)");
            C(Same(SkiCatalog.RunSurfaces(true, true), "SkiRunGroomedA", "SkiRunSnowmakingA", "SkiRunNightA", "SkiRunNaturalA",
                "SkiRunCatTrackA"), W, "all five in RunKind order (ownership's sets)");
            C(!ReferenceEquals(SkiCatalog.RunSurfaces(true, true), SkiCatalog.RunSurfaces(true, true)), W, "a new array per call");
            foreach (string name in SkiCatalog.RunSurfaces(true, true))
                C(SkiCatalog.RunByPrefab(name) != null, W, name + " is a catalog run");
        }
    }
}
