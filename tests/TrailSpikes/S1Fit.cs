// S1: the width-profile fit over every run polygon the repo holds. Per run: TrailFit with branches and without, the regenerated outline
// (the ribbons of the STORED points, what T2a would save) against the original: signed area error, XOR share, symmetric Hausdorff of the
// two outlines; the stored point count; for realized runs the distance of the realizer's own centerline to the fitted main spine.
// Then the routing (corridor / network / bowl / lost) under the proposed thresholds, a threshold sweep and the refund table.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailSpikes
{
    internal sealed class FitRow
    {
        public RunShape Shape;
        public TrailFitResult Fit, Fit0, Fit2;
        public double MeanW, AreaErr = double.NaN, Xor = double.NaN, Haus = double.NaN, AreaErr0 = double.NaN, Xor0 = double.NaN, Haus0 = double.NaN, AreaErr2 = double.NaN, Xor2 = double.NaN, Haus2 = double.NaN;
        public double TruthDev = double.NaN, TrailAreaM2 = double.NaN;
        public string Class;
        public double HausRel => Haus / Math.Max(MeanW, 1.0);
        public bool Groomed => Shape.Kind == "Groomed" || Shape.Kind == "Snowmaking" || Shape.Kind == "Night";
    }

    internal static class S1Fit
    {
        // ---- the proposed T5 thresholds (see the report): a corridor fit passes on all three
        public const double CorridorAreaTol = 0.10;      // |regenerated - original| / original
        public const double CorridorXorTol = 0.25;       // symmetric difference / original
        public const double CorridorHausAbsM = 20.0;     // Hausdorff of the outlines, at most max(this, CorridorHausPerWidth x mean width)
        public const double CorridorHausPerWidth = 1.0;
        public const double MinAspect = GroomerCenterline.MinAspect;   // route^2 / area under this: a blob, never a corridor
        public const double BowlMinM2 = 2500.0;          // a piste that fails the fit becomes a bowl from this area on, else lost

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static bool CorridorPass(double areaErr, double xor, double haus, double meanW, double aspect,
            double areaTol = CorridorAreaTol, double xorTol = CorridorXorTol, double hausAbs = CorridorHausAbsM, double hausPerW = CorridorHausPerWidth)
        {
            if (double.IsNaN(areaErr))
                return false;
            // PLAN-1.1 rev 6: the route aspect is only a pre-check, never the filter (blobs at 2.8 fail on area, a 160 x 240 m rectangle at 2.51 passes)
            return Math.Abs(areaErr) <= areaTol && xor <= xorTol && haus <= Math.Max(hausAbs, hausPerW * meanW);
        }

        public static FitRow Measure(RunShape s, TrailFitOptions o)
        {
            var row = new FitRow { Shape = s };
            row.Fit = TrailFit.Fit(s.Ring, o);
            var o0 = new TrailFitOptions { Branches = false, SampleStepM = o.SampleStepM, WidthCapR = o.WidthCapR, PosTolM = o.PosTolM, WidthTolM = o.WidthTolM };
            row.Fit0 = TrailFit.Fit(s.Ring, o0);
            var o2 = new TrailFitOptions { HalfWidths = true, SampleStepM = o.SampleStepM, WidthCapR = o.WidthCapR, PosTolM = o.PosTolM, WidthTolM = o.WidthTolM };
            row.Fit2 = TrailFit.Fit(s.Ring, o2);
            double area = Geo.Area(s.Ring);
            row.MeanW = row.Fit.MainRouteM > 0 ? area / row.Fit.MainRouteM : 2.0 * area / Geo.Perimeter(s.Ring);
            if (row.Fit.Fail == null)
            {
                Compare(s, row.Fit, row.MeanW, out row.AreaErr, out row.Xor, out row.Haus, out row.TrailAreaM2);
                if (s.Truth != null && s.Truth.Count > 1 && row.Fit.Spines.Count > 0)
                {
                    var main = Dense(row.Fit.Spines[0].P);
                    double sum = 0.0;
                    foreach (double2 q in s.Truth)
                    {
                        double best = double.MaxValue;
                        for (int i = 0; i + 1 < main.Count; i++)
                            best = Math.Min(best, Geo.DistToSegment(q, main[i], main[i + 1]));
                        sum += best;
                    }
                    row.TruthDev = sum / s.Truth.Count;
                }
            }
            if (row.Fit2.Fail == null)
                Compare(s, row.Fit2, row.MeanW, out row.AreaErr2, out row.Xor2, out row.Haus2, out _);
            if (row.Fit0.Fail == null)
                Compare(s, row.Fit0, row.MeanW, out row.AreaErr0, out row.Xor0, out row.Haus0, out _);
            row.Class = Route(row);
            return row;
        }

        public static string Route(FitRow r)
        {
            if (r.Fit.Fail != null)
                return "lost";
            if (CorridorPass(r.AreaErr, r.Xor, r.Haus, r.MeanW, r.Fit.Aspect))
                return r.Fit.Spines.Count > 1 ? "network" : "corridor";
            if (r.Shape.Kind == "CatTrack")
                return "lost";   // a cat track is a trail or nothing: a mask has no graded center line
            return Geo.Area(r.Shape.Ring) >= BowlMinM2 ? "bowl" : "lost";
        }

        private static List<double2> Dense(List<double2> p) => TrailFit.Resample(p, 1.0);

        private static void Compare(RunShape s, TrailFitResult fit, double meanW, out double areaErr, out double xor, out double haus, out double trailArea)
        {
            double cell = Math.Min(Math.Max(meanW / 12.0, 0.5), 2.0);
            var pts = new List<float2>(s.Ring);
            foreach (Spine sp in fit.Stored)
                foreach (double2 p in sp.P)
                    pts.Add((float2)p);
            double maxW = fit.Stored.Count > 0 ? fit.Stored.Max(x => x.W.Count > 0 ? x.W.Max() : 0.0) : 0.0;
            Raster a = Raster.Around(pts, cell, 0.6 * maxW + 4.0 * cell);
            Raster b = a.Blank();
            a.FillPolygon(s.Ring);
            TrailFit.Rasterize(fit.Stored, b);
            double aa = a.AreaM2, bb = b.AreaM2;
            trailArea = bb;
            areaErr = aa > 0 ? (bb - aa) / aa : double.NaN;
            xor = aa > 0 ? Raster.XorCount(a, b) * cell * cell / aa : double.NaN;
            haus = bb > 0 ? Raster.Hausdorff(a, b, out _) : double.NaN;
        }

        // ------------------------------------------------------------------ fees (SkiRunFees, SkiRunBindingRules.cs:56-70)
        public static long Fee(string kind, double areaM2)
        {
            double ha = Math.Min(Math.Max(areaM2, 0.0) / 10000.0, 2000.0);
            (int b, int p) = kind switch
            {
                "Natural" => (500, 250),
                "Snowmaking" => (4000, 4000),
                "Night" => (6000, 7000),
                _ => (2000, 1000),   // Groomed and CatTrack
            };
            return (long)Math.Round((b + p * ha) / 10.0) * 10;
        }

        /// <summary>The one-time fee of a run that paid these steps (SkiRunFees.FeeOfSteps, SkiRunBindingRules.cs:95-127): a cat track pays the
        /// cat-track fee; a piste the natural fee plus each paid step (groomed 4, snowmaking 8, lights 16 in SkiRunBinding.m_Flags).</summary>
        public static long FeeOfSteps(string kind, int flags, double areaM2)
        {
            double ha = Math.Min(Math.Max(areaM2, 0.0) / 10000.0, 2000.0);
            int b, p;
            if (kind == "CatTrack")
            {
                b = 2000; p = 1000;
            }
            else
            {
                b = 500 + ((flags & 4) != 0 ? 1500 : 0) + ((flags & 8) != 0 ? 2000 : 0) + ((flags & 16) != 0 ? 2000 : 0);
                p = 250 + ((flags & 4) != 0 ? 750 : 0) + ((flags & 8) != 0 ? 3000 : 0) + ((flags & 16) != 0 ? 3000 : 0);
            }
            return (long)(Math.Floor((b + p * ha) / 10.0 + 0.5) * 10);
        }

        public static string Steps(string kind, int flags) => kind == "CatTrack" ? "track" :
            string.Join("+", new[] { (flags & 4) != 0 ? "groomed" : null, (flags & 8) != 0 ? "snow" : null, (flags & 16) != 0 ? "lights" : null }.Where(x => x != null).DefaultIfEmpty("natural"));

        /// <summary>The runs of one saved city (Corwen, the torture save) one by one: class, fit error, real paid amount vs the trail's value, and what would get worse.</summary>
        private static void SavedSection(string root, List<FitRow> rows, StringBuilder md, string source, string fixture, string title)
        {
            var sel = rows.Where(r => r.Shape.Source == source).ToList();
            if (sel.Count == 0)
                return;
            var meta = Corpus.SavedMeta(Path.Combine(root, "tests", "TrailSpikes", "data", fixture + ".tsv"), fixture);
            md.AppendLine("### " + title);
            md.AppendLine();
            md.AppendLine("Fee now = the fee rule on the outline's plan area with the paid steps; trail value = the same on the regenerated area. " +
                "Worse = the trail covers more than 5 % less than the 1.0.5 outline, the Hausdorff distance exceeds the rule, or the run does not stay a trail.");
            md.AppendLine();
            md.AppendLine("| run | kind (paid steps) | trees | nodes | area m2 | mean w | aspect | spines | class | area err | XOR | Hausdorff m (limit) | 2hw area err / Haus | paid | fee now | trail value | trail - paid | worse than 1.0.5 |");
            md.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|");
            long sp = 0, sv = 0;
            foreach (FitRow r in sel)
            {
                meta.TryGetValue(r.Shape.Id, out Corpus.SavedRun m);
                int flags = m?.Flags ?? 0, paid = m?.Paid ?? 0;
                double area = Geo.Area(r.Shape.Ring);
                long now = FeeOfSteps(r.Shape.Kind, flags, area);
                bool trail = r.Class == "corridor" || r.Class == "network";
                long value = trail ? FeeOfSteps(r.Shape.Kind, flags, r.TrailAreaM2) : r.Class == "bowl" ? now : 0;
                double lim = Math.Max(CorridorHausAbsM, CorridorHausPerWidth * r.MeanW);
                var worse = new List<string>();
                if (!trail) worse.Add(r.Class == "bowl" ? "bowl (keeps the outline as a mask; needs T4)" : "lost");
                if (trail && !double.IsNaN(r.AreaErr) && r.AreaErr < -0.05) worse.Add($"area {P(r.AreaErr)}");
                if (trail && !double.IsNaN(r.Haus) && r.Haus > lim) worse.Add("Hausdorff");
                sp += paid; sv += value;
                md.AppendLine($"| {r.Shape.Id.Replace(fixture + "#", "")} | {m?.Prefab.Replace("SkiRun", "").Replace("A", "") ?? r.Shape.Kind} ({Steps(r.Shape.Kind, flags)}{((flags & 2) != 0 ? ", restored" : "")}) | {m?.Trees ?? 0} | {r.Shape.Ring.Length} | {area:F0} | {r.MeanW:F0} | {r.Fit.Aspect:F2} | {r.Fit.Spines.Count} | {r.Class} | " +
                    $"{P(r.AreaErr)} | {P(r.Xor)} | {F(r.Haus, 1)} ({lim:F0}) | {P(r.AreaErr2)} / {F(r.Haus2, 1)} | {paid:N0} | {now:N0} | {value:N0} | {value - paid:+#,0;-#,0;0} | {(worse.Count == 0 ? "no" : string.Join(", ", worse))} |");
            }
            md.AppendLine($"| **sum** | | | | | | | | | | | | | **{sp:N0}** | | **{sv:N0}** | **{sv - sp:+#,0;-#,0;0}** | |");
            md.AppendLine();
        }

        // ------------------------------------------------------------------ the report
        public static int Run(string root, string outDir, StringBuilder md)
        {
            var o = new TrailFitOptions();
            var shapes = new List<RunShape>();
            shapes.AddRange(Corpus.Captures(Path.Combine(root, "tests", "SlopeBatch", "captures")));
            shapes.AddRange(Corpus.Realized(Path.Combine(root, "tests", "TrailSpikes", "data", "realized-ft5.rings")));
            shapes.AddRange(Corpus.Realized(Path.Combine(root, "tests", "TrailSpikes", "data", "corwen-1.0.5.rings"), "corwen"));
            shapes.AddRange(Corpus.Realized(Path.Combine(root, "tests", "TrailSpikes", "data", "torture-1.0.5.rings"), "torture"));
            shapes.AddRange(Corpus.Synthetic());
            var rows = new List<FitRow>();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (RunShape s in shapes)
                rows.Add(Measure(s, o));
            double ms = sw.Elapsed.TotalMilliseconds;

            var tsv = new StringBuilder("id\tsource\tkind\tfamily\tareaM2\tmeanW\taspect\tgroomer\tfail\tspines\trejected\tareaErr\txor\thausM\thausRel\tstoredPts\tptsPerKm\ttruthDevM\tareaErr0\txor0\thaus0\tareaErr2\txor2\thaus2\tclass\n");
            foreach (FitRow r in rows)
            {
                double km = r.Fit.Spines.Sum(x => x.LengthM) / 1000.0;
                tsv.Append(string.Join("\t", r.Shape.Id, r.Shape.Source, r.Shape.Kind, r.Shape.Family, F(Geo.Area(r.Shape.Ring), 0), F(r.MeanW, 1), F(r.Fit.Aspect, 2),
                    r.Fit.Groomer, r.Fit.Fail ?? "-", r.Fit.Spines.Count, r.Fit.BranchesRejected, F(r.AreaErr, 3), F(r.Xor, 3), F(r.Haus, 1), F(r.HausRel, 2),
                    r.Fit.StoredPoints, F(km > 0 ? r.Fit.StoredPoints / km : double.NaN, 1), F(r.TruthDev, 1), F(r.AreaErr0, 3), F(r.Xor0, 3), F(r.Haus0, 1), F(r.AreaErr2, 3), F(r.Xor2, 3), F(r.Haus2, 1), r.Class)).Append('\n');
            }
            File.WriteAllText(Path.Combine(outDir, "s1-runs.tsv"), tsv.ToString());

            md.AppendLine("## S1 width-profile fit");
            md.AppendLine();
            md.AppendLine($"{rows.Count} polygons ({ms / Math.Max(1, rows.Count):F0} ms per run, both fits). Options: sample {o.SampleStepM} m, branches depth <= {o.MaxDepth}, " +
                $"branch reach >= max({o.BranchMinReachM} m, {o.BranchReachPerWidth} x its width), width cap {o.WidthCapR} x inscribed radius per side, " +
                $"storage tolerance {o.PosTolM} m / {o.WidthTolM} m width. Corridor = |area error| <= {CorridorAreaTol:P0}, XOR <= {CorridorXorTol:P0}, " +
                $"Hausdorff <= max({CorridorHausAbsM} m, {CorridorHausPerWidth} x mean width); the route aspect (>= {MinAspect}) is not part of the rule (PLAN-1.1 rev 6).");
            md.AppendLine();
            md.AppendLine("| set | runs | corridor | network | bowl | lost | corridor + network within 10 % area | median abs area err | median XOR | median Hausdorff m | p90 Hausdorff m | pts / km | truth dev m |");
            md.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|");
            foreach (var (name, sel) in Sets(rows))
                md.AppendLine(SetLine(name, sel));
            md.AppendLine();

            // the target: groomed pistes (hand-drawn and planner) as corridors within 10 % area error
            var target = rows.Where(r => r.Shape.Source != "synthetic" && r.Groomed).ToList();
            int corr = target.Count(r => r.Class == "corridor" || r.Class == "network");
            int corrSingle = target.Count(r => r.Class == "corridor");
            md.AppendLine($"**Target (est. >= 85 % of groomed runs as corridors within 10 % area error):** {corr}/{target.Count} = {Pct(corr, target.Count)} " +
                $"(single-spine corridors {corrSingle}, networks {corr - corrSingle}). Without branches: " +
                $"{target.Count(r => CorridorPass(r.AreaErr0, r.Xor0, r.Haus0, r.MeanW, r.Fit0.Aspect))}/{target.Count}. " +
                $"Area error alone within 10 %: {target.Count(r => Math.Abs(r.AreaErr) <= 0.10)}/{target.Count}.");
            md.AppendLine();

            // one width per point vs two half widths (the SkiTrailPoint layout question, LAYOUT-REVIEW)
            md.AppendLine("One width per point (re-centered spine) vs two half widths (left and right of the chordal-axis spine, no re-centering), same tolerances:");
            md.AppendLine();
            md.AppendLine("| set | runs | median abs area err 1w / 2hw | p90 abs area err 1w / 2hw | median Hausdorff m 1w / 2hw | p90 Hausdorff m 1w / 2hw | corridor pass 1w / 2hw | stored pts / km 1w / 2hw |");
            md.AppendLine("|---|---|---|---|---|---|---|---|");
            foreach (var (name, sel) in Sets(rows))
            {
                var f = sel.Where(r => !double.IsNaN(r.AreaErr) && !double.IsNaN(r.AreaErr2)).ToList();
                if (f.Count == 0) continue;
                double km1 = f.Sum(r => r.Fit.Spines.Sum(x => x.LengthM)) / 1000.0, km2 = f.Sum(r => r.Fit2.Spines.Sum(x => x.LengthM)) / 1000.0;
                md.AppendLine($"| {name} | {f.Count} | {P(Median(f.Select(r => Math.Abs(r.AreaErr))))} / {P(Median(f.Select(r => Math.Abs(r.AreaErr2))))} | " +
                    $"{P(Quantile(f.Select(r => Math.Abs(r.AreaErr)), 0.9))} / {P(Quantile(f.Select(r => Math.Abs(r.AreaErr2)), 0.9))} | " +
                    $"{F(Median(f.Select(r => r.Haus)), 1)} / {F(Median(f.Select(r => r.Haus2)), 1)} | {F(Quantile(f.Select(r => r.Haus), 0.9), 1)} / {F(Quantile(f.Select(r => r.Haus2), 0.9), 1)} | " +
                    $"{Pct(f.Count(r => CorridorPass(r.AreaErr, r.Xor, r.Haus, r.MeanW, r.Fit.Aspect)), f.Count)} / {Pct(f.Count(r => CorridorPass(r.AreaErr2, r.Xor2, r.Haus2, r.MeanW, r.Fit2.Aspect)), f.Count)} | " +
                    $"{F(f.Sum(r => r.Fit.StoredPoints) / km1, 0)} / {F(f.Sum(r => r.Fit2.StoredPoints) / km2, 0)} |");
            }
            md.AppendLine();

            // the sweep: corridor share of the non-synthetic pistes by area tolerance and Hausdorff rule
            md.AppendLine("Threshold sweep, real + realized pistes (groomed and natural, cat tracks apart): share that passes as corridor or network.");
            md.AppendLine();
            md.AppendLine("| area tol | XOR tol | Hausdorff rule | pistes | cat tracks |");
            md.AppendLine("|---|---|---|---|---|");
            var pistes = rows.Where(r => r.Shape.Source != "synthetic" && r.Shape.Kind != "CatTrack").ToList();
            var tracks = rows.Where(r => r.Shape.Source != "synthetic" && r.Shape.Kind == "CatTrack").ToList();
            foreach (double at in new[] { 0.05, 0.10, 0.15, 0.20 })
                foreach (double xt in new[] { 0.15, 0.25, 0.35 })
                    foreach ((double ha, double hw) in new[] { (8.0, 0.4), (12.0, 0.6), (20.0, 1.0) })
                    {
                        int pp = pistes.Count(r => CorridorPass(r.AreaErr, r.Xor, r.Haus, r.MeanW, r.Fit.Aspect, at, xt, ha, hw));
                        int tt = tracks.Count(r => CorridorPass(r.AreaErr, r.Xor, r.Haus, r.MeanW, r.Fit.Aspect, at, xt, ha, hw));
                        md.AppendLine($"| {at:P0} | {xt:P0} | max({ha} m, {hw} w) | {Pct(pp, pistes.Count)} | {Pct(tt, tracks.Count)} |");
                    }
            md.AppendLine();

            // the shapes that fail
            md.AppendLine("Shapes that fail or need a branch (all sets):");
            md.AppendLine();
            md.AppendLine("| run | source | kind | family | area m2 | mean w | aspect | groomer | spines | area err | XOR | Hausdorff m | class | no-branch area err / Hausdorff |");
            md.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|");
            foreach (FitRow r in rows.Where(r => r.Class != "corridor").OrderBy(r => r.Shape.Source).ThenBy(r => r.Class))
                md.AppendLine($"| {r.Shape.Id} | {r.Shape.Source} | {r.Shape.Kind} | {r.Shape.Family} | {Geo.Area(r.Shape.Ring):F0} | {r.MeanW:F0} | {r.Fit.Aspect:F2} | {r.Fit.Groomer} | " +
                    $"{r.Fit.Spines.Count} | {P(r.AreaErr)} | {P(r.Xor)} | {F(r.Haus, 1)} | {r.Class}{(r.Fit.Fail != null ? " (" + r.Fit.Fail + ")" : "")} | {P(r.AreaErr0)} / {F(r.Haus0, 1)} |");
            md.AppendLine();
            md.AppendLine("Synthetic families (each shape):");
            md.AppendLine();
            md.AppendLine("| run | mean w | aspect | groomer | spines | area err | XOR | Hausdorff m | class |");
            md.AppendLine("|---|---|---|---|---|---|---|---|---|");
            foreach (FitRow r in rows.Where(r => r.Shape.Source == "synthetic"))
                md.AppendLine($"| {r.Shape.Id} | {r.MeanW:F0} | {r.Fit.Aspect:F2} | {r.Fit.Groomer} | {r.Fit.Spines.Count} | {P(r.AreaErr)} | {P(r.Xor)} | {F(r.Haus, 1)} | {r.Class} |");
            md.AppendLine();

            // refund table
            md.AppendLine("Refund table (all but Corwen, whose real paid amounts are in its own section; one-time fee by plan area, SkiRunFees; trail value = the same rule on the regenerated area; network = one trail fee on the union):");
            md.AppendLine();
            md.AppendLine("| class | runs | paid (sum) | trail value (sum) | delta | mean delta / run | worst under-value | worst over-value | refund if converted runs are deleted (carry paid) |");
            md.AppendLine("|---|---|---|---|---|---|---|---|---|");
            foreach (string cls in new[] { "corridor", "network", "bowl", "lost" })
            {
                var sel = rows.Where(r => r.Shape.Source != "synthetic" && r.Shape.Source != "corwen" && r.Shape.Source != "torture" && r.Class == cls).ToList();
                if (sel.Count == 0)
                {
                    md.AppendLine($"| {cls} | 0 | - | - | - | - | - | - | - |");
                    continue;
                }
                long paid = sel.Sum(r => Fee(r.Shape.Kind, Geo.Area(r.Shape.Ring)));
                long value = sel.Sum(r => cls == "corridor" || cls == "network" ? Fee(r.Shape.Kind, r.TrailAreaM2) : cls == "bowl" ? Fee(r.Shape.Kind, Geo.Area(r.Shape.Ring)) : 0);
                var deltas = sel.Select(r =>
                {
                    long pd = Fee(r.Shape.Kind, Geo.Area(r.Shape.Ring));
                    long v = cls == "corridor" || cls == "network" ? Fee(r.Shape.Kind, r.TrailAreaM2) : cls == "bowl" ? pd : 0;
                    return v - pd;
                }).ToList();
                md.AppendLine($"| {cls} | {sel.Count} | {paid:N0} | {value:N0} | {value - paid:+#,0;-#,0;0} | {deltas.Average():+0;-0;0} | {deltas.Min():+#,0;-#,0;0} | {deltas.Max():+#,0;-#,0;0} | " +
                    $"{(cls == "lost" ? paid.ToString("N0", Inv) + " at conversion" : paid.ToString("N0", Inv))} |");
            }
            md.AppendLine();
            SavedSection(root, rows, md, "corwen", "corwen-1.0.5", "Corwen 1.0.5 (the save's bound runs)");
            SavedSection(root, rows, md, "torture", "torture-1.0.5", "Torture save 1.0.5 (the save's bound runs)");
            Console.WriteLine($"S1: {rows.Count} runs, target {corr}/{target.Count} = {Pct(corr, target.Count)} groomed as corridor or network");
            return 0;
        }

        private static IEnumerable<(string, List<FitRow>)> Sets(List<FitRow> rows)
        {
            yield return ("hand-drawn captures (all groomed)", rows.Where(r => r.Shape.Source == "capture").ToList());
            yield return ("realized: groomed", rows.Where(r => r.Shape.Source == "realized" && r.Shape.Kind == "Groomed").ToList());
            yield return ("realized: natural", rows.Where(r => r.Shape.Source == "realized" && r.Shape.Kind == "Natural").ToList());
            yield return ("realized: cat tracks", rows.Where(r => r.Shape.Source == "realized" && r.Shape.Kind == "CatTrack").ToList());
            yield return ("Corwen 1.0.5 (player-built, all kinds)", rows.Where(r => r.Shape.Source == "corwen").ToList());
            yield return ("torture save 1.0.5 (all kinds)", rows.Where(r => r.Shape.Source == "torture").ToList());
            yield return ("synthetic shapes", rows.Where(r => r.Shape.Source == "synthetic").ToList());
        }

        private static string SetLine(string name, List<FitRow> sel)
        {
            if (sel.Count == 0)
                return $"| {name} | 0 | | | | | | | | | | | |";
            int c = sel.Count(r => r.Class == "corridor"), n = sel.Count(r => r.Class == "network"), b = sel.Count(r => r.Class == "bowl"), l = sel.Count(r => r.Class == "lost");
            int t10 = sel.Count(r => (r.Class == "corridor" || r.Class == "network") && Math.Abs(r.AreaErr) <= 0.10);
            var fit = sel.Where(r => !double.IsNaN(r.AreaErr)).ToList();
            double km = fit.Sum(r => r.Fit.Spines.Sum(x => x.LengthM)) / 1000.0;
            int pts = fit.Sum(r => r.Fit.StoredPoints);
            var dev = sel.Where(r => !double.IsNaN(r.TruthDev)).Select(r => r.TruthDev).ToList();
            return $"| {name} | {sel.Count} | {c} | {n} | {b} | {l} | {Pct(t10, sel.Count)} | {P(Median(fit.Select(r => Math.Abs(r.AreaErr))))} | {P(Median(fit.Select(r => r.Xor)))} | " +
                   $"{F(Median(fit.Select(r => r.Haus)), 1)} | {F(Quantile(fit.Select(r => r.Haus), 0.9), 1)} | {F(km > 0 ? pts / km : double.NaN, 0)} | {(dev.Count > 0 ? F(Median(dev), 1) : "-")} |";
        }

        public static double Median(IEnumerable<double> v) => Quantile(v, 0.5);

        public static double Quantile(IEnumerable<double> v, double q)
        {
            var a = v.Where(x => !double.IsNaN(x)).OrderBy(x => x).ToList();
            if (a.Count == 0)
                return double.NaN;
            double pos = q * (a.Count - 1);
            int i = (int)Math.Floor(pos);
            return i + 1 < a.Count ? a[i] + (pos - i) * (a[i + 1] - a[i]) : a[i];
        }

        public static string F(double v, int d) => double.IsNaN(v) ? "-" : v.ToString("F" + d, Inv);
        public static string P(double v) => double.IsNaN(v) ? "-" : (v * 100.0).ToString("+0.0;-0.0;0.0", Inv) + " %";
        public static string Pct(int a, int b) => b > 0 ? (100.0 * a / b).ToString("F0", Inv) + " %" : "-";
    }
}
