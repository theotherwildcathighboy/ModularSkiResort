// Host mode of the plans to pick from (PlanChoiceRules):
//   rf-choices <out html> [regions file]: each region at Normal density through the tool's scan job. One line per plan: lifts, trails by
//   color, kilometers, price, open ends. The page draws each plan beside the others (strong = in the plan, faint = the rest).
// No regions file = the regions of rf-scan. Report only, no checks. Run from the repo root:
//   dotnet run --project tests/AutoGenBatch/AutoGenBatch.csproj -c Release -- rf-choices choices.html [regions file]

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace AutoGenBatch
{
    internal static class ChoiceHost
    {
        private static readonly string[] BandColor = { "#3a9d4a", "#3a9d4a", "#2f6fd0", "#222", "#c0392b" };

        public static int Run(string[] args)
        {
            string outFile = args.Length > 1 ? args[1] : "choices.html";
            var html = new StringBuilder("<!DOCTYPE html><meta charset=utf-8><title>Plans to pick from</title><style>body{font:14px sans-serif;background:#eee}" +
                                         ".r{display:flex;gap:12px;margin:8px 0}.c{background:#fff;padding:8px}</style>\n");
            var files = new Dictionary<string, HeightmapFile>();
            foreach (var (fx, id, ring) in ScanHost.Regions(args.Length > 2 ? args[2] : null))
            {
                if (!files.TryGetValue(fx, out HeightmapFile hf))
                {
                    if (!Heightmap.TryOpen(fx, out hf, out string why))
                    {
                        Console.WriteLine($"SKIP rf-choices {id}: {why}");
                        continue;
                    }
                    files[fx] = hf;
                }
                AutoPlanInput input = RealizerHost.InputOf(Heightmap.Snapshot(hf, ring), ring);
                input.MaxAreaM2 = PlanGeometry.V1MaxAreaM2 * 1.01f;
                var job = new QuickRunsScanJob(input, RunsFirstOptions.ForDensity(AutoDensity.Normal), QuickRunsScanJob.InputsFrom(input, false), null, id);
                job.Run();
                if (job.Result?.Resort == null)
                {
                    Console.WriteLine($"CHOICES {id}: no plan ({job.Result?.Status.ToString() ?? "none"})");
                    continue;
                }
                AutoPlanResult r = job.Result;
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "CHOICES {0}: {1:F1} km2, {2} plan(s) in {3:F2} ms, the scan {4:F0} ms, lift starts in the valley {5}",
                    id, PlanGeometry.PolygonArea(ring) / 1e6, job.Choices.Length, job.ChoicesMs, job.TotalMs,
                    string.Join("", r.Resort.Lifts.Select(l => l.BottomPad >= 0 && (r.Resort.Pads[l.BottomPad].IsBase || r.Resort.Pads[l.BottomPad].TouchesBase) ? "v" : "m"))));
                html.Append($"<h3>{id}</h3><div class=r>");
                foreach (PlanChoice c in job.Choices)
                {
                    string row = Row(r, c);
                    Console.WriteLine("  " + row);
                    html.Append("<div class=c>").Append(Svg(r, c, ring)).Append("<br>").Append(row).Append("</div>");
                }
                html.Append("</div>\n");
            }
            File.WriteAllText(outFile, html.ToString());
            return 0;
        }

        private static string Row(AutoPlanResult r, PlanChoice c)
        {
            var n = new int[5];
            double km = 0.0;
            int tracks = 0;
            for (int i = 0; i < c.Runs.Length; i++)
            {
                if (!c.Runs[i])
                    continue;
                if (r.Runs[i].Kind == RunKind.CatTrack)
                {
                    tracks++;
                    continue;
                }
                n[math.clamp((int)r.Runs[i].Band, 1, 4)]++;
                km += r.Runs[i].LengthM / 1000.0;
            }
            string lifts = string.Join(" ", Enumerable.Range(0, c.Lifts.Length).Where(l => c.Lifts[l]).Select(l =>
                SkiCatalog.Lifts[r.Resort.Lifts[l].TypeIndex].Id + (r.Resort.Lifts[l].HandFit ? "!" : "") + ":" + (int)r.Resort.Lifts[l].LengthM));
            return string.Format(CultureInfo.InvariantCulture, "{0,-8} {1} lift(s), {2} trails ({3} green {4} blue {5} black {6} double), {7} track(s), {8:F1} km, {9:N0}; open ends {10}; {11}",
                c.Size, c.LiftCount, c.Trails, n[1], n[2], n[3], n[4], tracks, km, c.Price, ChoiceCheck.OpenEnds(r, c), lifts);
        }

        private static string Svg(AutoPlanResult r, PlanChoice c, float2[] ring)
        {
            float2 lo = ring[0], hi = ring[0];
            foreach (float2 p in ring)
            {
                lo = math.min(lo, p);
                hi = math.max(hi, p);
            }
            float k = 420f / math.max(hi.x - lo.x, hi.y - lo.y);
            string Pts(IEnumerable<float2> pts) => string.Join(" ", pts.Select(p => string.Format(CultureInfo.InvariantCulture, "{0:F0},{1:F0}", (p.x - lo.x) * k, (hi.y - p.y) * k)));
            var sb = new StringBuilder("<svg width=420 height=420>");
            sb.Append($"<polygon points='{Pts(ring)}' fill='#f4f6f8' stroke='#999'/>");
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < c.Runs.Length; i++)
                    if (c.Runs[i] == (pass == 1) && r.Runs[i].Centerline != null)
                        sb.Append($"<polyline points='{Pts(r.Runs[i].Centerline)}' fill='none' stroke='{(r.Runs[i].Kind == RunKind.CatTrack ? "#b08040" : BandColor[math.clamp((int)r.Runs[i].Band, 0, 4)])}' " +
                                  $"stroke-width='{(pass == 1 ? 3 : 1)}' opacity='{(pass == 1 ? "1" : "0.25")}'/>");
                for (int l = 0; l < c.Lifts.Length; l++)
                    if (c.Lifts[l] == (pass == 1))
                        sb.Append($"<polyline points='{Pts(new[] { r.Resort.Lifts[l].Bottom.xz, r.Resort.Lifts[l].Top.xz })}' fill='none' stroke='#d08000' stroke-width='{(pass == 1 ? 3 : 1)}' stroke-dasharray='6 3' opacity='{(pass == 1 ? "1" : "0.3")}'/>");
            }
            return sb.Append("</svg>").ToString();
        }
    }

    /// <summary>What a plan of PlanChoiceRules must keep, checked without its code: over the plan's graph, lifts and runs reached from the
    /// valley, and ends where a skier cannot go on.</summary>
    internal static class ChoiceCheck
    {
        /// <summary>Per kept run: a skier of this plan can stand at its top. Lifts too (liftOk). Starts at the valley lifts.</summary>
        public static bool[] Reached(AutoPlanResult r, PlanChoice c, out bool[] liftOk)
        {
            ResortPlan p = r.Resort;
            int L = p.Lifts.Length, A = r.Runs.Count, entry = 2 * L, exit = entry + A;
            liftOk = new bool[L];
            var run = new bool[A];
            for (int l = 0; l < L; l++)
                liftOk[l] = c.Lifts[l] && p.Lifts[l].BottomPad >= 0 && (p.Pads[p.Lifts[l].BottomPad].IsBase || p.Pads[p.Lifts[l].BottomPad].TouchesBase);
            for (bool more = true; more;)
            {
                more = false;
                for (int a = 0; a < L; a++)
                    for (int b = 0; b < L; b++)
                        if (liftOk[a] && c.Lifts[b] && !liftOk[b] && math.distance(p.Lifts[a].Top.xz, p.Lifts[b].Bottom.xz) <= 80f)
                            liftOk[b] = more = true;
                foreach (PlanEdge e in p.Graph)
                {
                    bool from = e.From < L ? liftOk[e.From] : e.From >= exit && e.From < exit + A && run[e.From - exit];
                    if (!from)
                        continue;
                    if (e.To >= entry && e.To < exit && c.Runs[e.To - entry] && !run[e.To - entry])
                        run[e.To - entry] = more = true;
                    else if (e.To >= L && e.To < entry && c.Lifts[e.To - L] && !liftOk[e.To - L])
                        liftOk[e.To - L] = more = true;
                }
            }
            return run;
        }

        /// <summary>Kept runs that end where this plan has no kept run, no kept lift and no valley, but the whole plan has one.</summary>
        public static int OpenEnds(AutoPlanResult r, PlanChoice c)
        {
            ResortPlan p = r.Resort;
            int L = p.Lifts.Length, A = r.Runs.Count, entry = 2 * L, exit = entry + A, open = 0;
            for (int i = 0; i < A; i++)
            {
                if (!c.Runs[i] || r.Runs[i].TouchesBase)
                    continue;
                bool any = false, kept = false;
                foreach (PlanEdge e in p.Graph)
                {
                    if (e.From != exit + i)
                        continue;
                    any = true;
                    kept |= e.To >= entry && e.To < exit ? c.Runs[e.To - entry] : e.To >= L && e.To < entry ? c.Lifts[e.To - L] : e.To >= exit + A && c.Lifts[e.To - exit - A];
                }
                if (any && !kept)
                    open++;
            }
            return open;
        }
    }
}
