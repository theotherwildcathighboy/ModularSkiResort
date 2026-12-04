// T0 trail spikes (PLAN-1.1 round T0). Run from the ModularSkiResort root:
//   dotnet run --project tests/TrailSpikes/TrailSpikes.csproj -c Release -- s1 <out dir>
//   dotnet run --project tests/TrailSpikes/TrailSpikes.csproj -c Release -- s0 <climate csv dir> <out dir>
//   dotnet run --project tests/TrailSpikes/TrailSpikes.csproj -c Release -- all <climate csv dir> <out dir>
// The climate CSVs are the T222 appendix (docs/research/round2-2026-11-16/snowpack/appendix in the main checkout: hourly vanilla climate
// curves). Each mode writes <out dir>/<mode>.md (the report tables) and TSVs per run. Report tool: exit 0 unless the input is missing.
// Data: tests/SlopeBatch/captures (hand-drawn runs), tests/TrailSpikes/data (Ash Flat run census, realized planner runs).
using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace TrailSpikes
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            string root = FindRoot();
            if (root == null || args.Length < 2)
            {
                Console.WriteLine("usage: TrailSpikes s1 <out dir> | s0 <climate csv dir> <out dir> | all <climate csv dir> <out dir>  (run from the ModularSkiResort root)");
                return 2;
            }
            string mode = args[0];
            if (mode == "fit")
            {
                // fit <run id>: the stored spines of one run (x z width per point), for debugging a fit
                var all = new System.Collections.Generic.List<RunShape>();
                all.AddRange(Corpus.Captures(Path.Combine(root, "tests", "SlopeBatch", "captures")));
                all.AddRange(Corpus.Realized(Path.Combine(root, "tests", "TrailSpikes", "data", "realized-ft5.rings")));
                all.AddRange(Corpus.Realized(Path.Combine(root, "tests", "TrailSpikes", "data", "corwen-1.0.5.rings"), "corwen"));
                all.AddRange(Corpus.Realized(Path.Combine(root, "tests", "TrailSpikes", "data", "torture-1.0.5.rings"), "torture"));
                all.AddRange(Corpus.Synthetic());
                RunShape s = all.Find(x => x.Id == args[1]);
                if (s == null)
                    return 2;
                FitRow r = S1Fit.Measure(s, new TrailFitOptions());
                Console.WriteLine($"{s.Id}: area err {r.AreaErr:P1} xor {r.Xor:P1} haus {r.Haus:F1} m, class {r.Class}, aspect {r.Fit.Aspect:F2}, route {r.Fit.MainRouteM:F0} m");
                foreach (Spine sp in r.Fit.Stored)
                {
                    Console.WriteLine($"spine parent {sp.Parent} depth {sp.Depth} points {sp.P.Count} length {sp.LengthM:F0} m");
                    for (int i = 0; i < sp.P.Count; i++)
                        Console.WriteLine($"  {sp.P[i].x:F1} {sp.P[i].y:F1} w {sp.W[i]:F1}");
                }
                return 0;
            }
            string outDir = mode == "s1" ? args[1] : args.Length > 2 ? args[2] : null;
            if (outDir == null)
            {
                Console.WriteLine("missing <out dir>");
                return 2;
            }
            Directory.CreateDirectory(outDir);
            int rc = 0;
            if (mode == "s1" || mode == "all")
            {
                var md = new StringBuilder();
                rc |= S1Fit.Run(root, outDir, md);
                File.WriteAllText(Path.Combine(outDir, "s1.md"), md.ToString());
            }
            if (mode == "s0" || mode == "all")
            {
                var md = new StringBuilder();
                rc |= S0Snow.Run(root, args[1], outDir, md);
                File.WriteAllText(Path.Combine(outDir, "s0.md"), md.ToString());
            }
            return rc;
        }

        private static string FindRoot()
        {
            string d = Directory.GetCurrentDirectory();
            while (d != null)
            {
                if (Directory.Exists(Path.Combine(d, "tests", "TrailSpikes")) && Directory.Exists(Path.Combine(d, "mod")))
                    return d;
                d = Path.GetDirectoryName(d);
            }
            return null;
        }
    }
}
