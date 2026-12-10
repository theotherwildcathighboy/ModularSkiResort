// Host mode rf-anchor (r72): the tower plan of every planned lift as the queue plans it (LiftLineInput.PlanQueueLine), for a review of a
// change to that line (r72: the end spans hang from the stations' rope anchors). Per region: the plan hash, the planner's towers log, and
// per lift its fit (the planner's PlanFit rule), towers (member @ along), the end spans as the planner judges them and as the check
// judges the built lanes (the engine's rope lane from each station's catalog anchor, StationDef.RopeAnchorRunM, at +-GaugeHalfM, the
// LaneFitTests.CheckLane model), and the flags. Run it on two builds and diff the files. Report only, no checks. From the repo root:
//   dotnet run --project tests/AutoGenBatch/AutoGenBatch.csproj -c Release -- rf-anchor <out file>
// rf-anchor-sweep <out file>: the same rows for the lines of the realizer's R2-l over-limit sweep (RealizerTests).
// Regions: the recorded goldens (RunsFirstGolden: Alpine1, Benched1, Steep1 full) and the field test 5 real sets (MountainVillage,
// skipped when the fixture is missing). RF_NOTOWERS=1: the planner skips its Towers pass, so both builds judge the lifts at the same spots.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace AutoGenBatch
{
    internal static class AnchorHost
    {
        private static readonly CultureInfo Ci = CultureInfo.InvariantCulture;
        private static float2 P(float x, float z) => new float2(x, z);

        // the field test 5 regions (RunsFirst.Regions, private there)
        private static readonly (string Id, float2[] Ring)[] Field =
        {
            ("ft5-r1", new[] { P(3372, -1943), P(3462, -3193), P(6386, -2246), P(6244, -1083) }),
            ("ft5-r2", new[] { P(2688, -1711), P(2768, -2269), P(2717, -2714), P(3317, -3708), P(3593, -3839), P(6312, -2292), P(7148, -1835),
                P(6951, -983), P(5793, -1107), P(4905, -1124), P(4047, -1423), P(3703, -1716), P(3358, -1858) }),
            ("ft5-r3", new[] { P(6276, -966), P(5976, 559), P(5020, 1226), P(2076, -686), P(3790, -756), P(4412, -411), P(4942, -362), P(5651, -1175) }),
            ("ft5-r4", new[] { P(-2941, -4929), P(-978, -5499), P(-339, -4233), P(-1945, -3261), P(-2580, -3672) }),
        };

        public static int Run(string[] args)
        {
            string outPath = args.Length > 1 ? args[1] : "rf-anchor.txt";
            var rows = new List<string>();
            if (args[0] == "rf-anchor-sweep")
                return Sweep(outPath, rows);
            var syn = V2Fixtures.Synthetic();
            foreach (string id in new[] { "Alpine1 full", "Benched1 full", "Steep1 full" })
            {
                V2Case c = syn.First(x => x.Id == id);
                Region(rows, id, c.Snap(), c.Region);
            }
            if (Heightmap.TryOpen("MountainVillage", out HeightmapFile file, out string why))
                foreach (var (id, ring) in Field)
                    Region(rows, id, Heightmap.Snapshot(file, ring), ring);
            else
                rows.Add("SKIP field sets: " + why);
            File.WriteAllLines(outPath, rows);
            Console.WriteLine($"rf-anchor: wrote {rows.Count} line(s) to {outPath}");
            return 0;
        }

        /// <summary>rf-anchor-sweep: the lines of the realizer's R2-l over-limit sweep (RealizerTests.RealizerOverLimitLifts: a 900 m line
        /// over a lip profile, every lift type), one row each as Lift prints it.</summary>
        private static int Sweep(string outPath, List<string> rows)
        {
            var shapes = new List<(string Name, double[] Seg)>();
            foreach (double face in new[] { 0.3, 0.35, 0.4, 0.45, 0.5, 0.65, 0.8 })
                foreach (double crest in new[] { 12.0, 20.0, 35.0 })
                    foreach (double low in new[] { 0.12, 0.25 })
                        shapes.Add(($"lip face {face:F2} crest {crest:F0} low {low:F2}", new[] { 640.0 - crest, low, 260.0, face, crest, 0.0 }));
            foreach (double face in new[] { 0.65, 0.8 })
                shapes.Add(($"two lips face {face:F2}", new[] { 150.0, 0.15, 150.0, face, 20.0, 0.0, 300.0, 0.15, 160.0, face, 20.0, 0.0, 100.0, 0.0 }));
            int id = 0;
            foreach (string type in new[] { "fixedGrip", "detachable", "gondola", "tram" })
                foreach (var (name, sg) in shapes)
                {
                    HeightFn f = (x, z) =>
                    {
                        double u = 450.0 - z, y = 1000.0;
                        for (int i = 0; i + 1 < sg.Length && u > 0.0; i += 2)
                        {
                            double d = Math.Min(u, sg[i]);
                            y += d * sg[i + 1];
                            u -= d;
                        }
                        return y;
                    };
                    HeightSnapshot snap = Terrain.Snapshot(f, Terrain.Square(0f, 0f, 600f));
                    var lf = new RunsFirstResult.Lift { Id = ++id, Type = type, Bottom = new float3(0f, (float)f(0, 450), 450f), Top = new float3(0f, (float)f(0, -450), -450f) };
                    rows.Add("SWEEP " + name + " | " + Lift(snap, lf));
                }
            File.WriteAllLines(outPath, rows);
            Console.WriteLine($"rf-anchor-sweep: wrote {rows.Count} line(s) to {outPath}");
            return 0;
        }

        private static void Region(List<string> rows, string id, HeightSnapshot snap, float2[] ring)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            RunsFirstResult r = RunsFirst.PlanRegion(snap, ring, new RunsFirstOptions { ScanThreads = 4, Towers = Environment.GetEnvironmentVariable("RF_NOTOWERS") != "1" }, id);
            long ms = sw.ElapsedMilliseconds;
            rows.Add($"REGION {id}: hash {r.Hash():x16}, {r.Runs.Count} runs, {r.Lifts.Count} lifts, {r.Connectors.Count} connectors, {ms} ms");
            foreach (string l in r.Log)
                if (l.StartsWith("towers"))
                    rows.Add("  LOG " + l);
            foreach (RunsFirstResult.Lift lf in r.Lifts)
                rows.Add("  " + Lift(snap, lf));
        }

        private static string S(float v, string f = "F2") => v.ToString(f, Ci);
        private static string Sg(float v) => (v >= 0f ? "+" : "") + v.ToString("F2", Ci);

        /// <summary>One lift: the queue's tower plan and the end spans, planner against check.</summary>
        private static string Lift(HeightSnapshot snap, RunsFirstResult.Lift lf)
        {
            byte t = RunsFirstRealizer.TypeIndexOf(lf.Type);
            LiftTypeDef def = SkiCatalog.Lifts[t];
            LiftTowerPlanConstants k = LiftTowerPlanConstants.For(def);
            StationDef sb = SkiCatalog.StationOf(t, StationRole.Base), st = SkiCatalog.StationOf(t, StationRole.Top);
            int misses = 0;
            float last = snap.Sample(new float3(lf.Bottom.x, 0f, lf.Bottom.z));
            if (float.IsNaN(last))
                last = lf.Bottom.y;
            Func<float3, float> ground = p =>
            {
                float h = snap.Sample(new float3(p.x, 0f, p.z));
                if (float.IsNaN(h))
                {
                    misses++;
                    return last;
                }
                last = h;
                return h;
            };
            string head = $"L{lf.Id} {lf.Type} ({S(lf.Bottom.x, "F0")}, {S(lf.Bottom.z, "F0")}) -> ({S(lf.Top.x, "F0")}, {S(lf.Top.z, "F0")})";
            LiftTowerPlan plan = LiftLineInput.PlanQueueLine(k, sb, st, lf.Bottom.xz, lf.Top.xz, ground, new LiftTowerPlanner(),
                out StationAlign.QueueStation qb, out StationAlign.QueueStation qt, out LiftLineEdit e);
            if (plan == null)
                return head + ": no plan";
            // the planner's PlanFit rule (RunsFirstPlanner.Towers.cs)
            bool edgeClear = misses == 0 && plan.Clear && plan.MaxEdgeSlope <= 0.97f * k.MaxEdgeSlope;
            LiftQueueBuild q = plan.PlanBuild;
            string fit = edgeClear && q == LiftQueueBuild.Build ? "Sound" : edgeClear && q == LiftQueueBuild.BuildFlagged ? "Flagged" : "HandFit";
            var towers = new List<string>();
            for (int i = 1; i < plan.Nodes.Length - 1; i++)
                towers.Add(k.NameOf(plan.Nodes[i].Member, plan.Nodes[i].Head) + "@" + S(plan.Nodes[i].AlongM, "F0") + "(E" +
                           S(LiftTowerEdit.ElevationM(k, plan.Nodes[i].Member, plan.Nodes[i].Head), "F1") + ")");
            // the check: the built lanes hang from the stations' catalog anchors, over the ground the queue line plans on
            LiftTerrainSampler g = (s, l) => ground(e.PointAt(s, l));
            g = LiftLineInput.PadSampler(g, e.LengthM, false, sb, qb.StationY, st, qt.StationY, LiftLineInput.PlacedPadReachM);
            int n = plan.Nodes.Length, ls = plan.Spans.Length - 1;
            float runA = sb.RopeAnchorRunM, runB = st.RopeAnchorRunM;
            float CheckSpan(int span)
            {
                LiftPlanNode a = plan.Nodes[span], b = plan.Nodes[span + 1];
                float sa = span == 0 ? -runA : a.AnchorAlongM, sbb = span + 1 == n - 1 ? e.LengthM + runB : b.AnchorAlongM;
                float ya = span == 0 ? a.RopeM : a.AnchorRopeM, yb = span + 1 == n - 1 ? b.RopeM : b.AnchorRopeM;
                float worst = float.MaxValue;
                foreach (float lat in new[] { -def.GaugeHalfM, def.GaugeHalfM })
                    worst = math.min(worst, CheckLane(k, g, sa, ya, sbb, yb, lat, 0f, true, e.LengthM, true));
                return worst;
            }
            // the planner's own floor rule (rope - carrier drop - high side - floor, the approach floor near a station) on the rope hung
            // from the catalog anchors: what the plan's end span gives on the built lane, by the planner's rule
            float AnchoredMargin(int span)
            {
                LiftPlanNode a = plan.Nodes[span], b = plan.Nodes[span + 1];
                float sa = span == 0 ? -runA : a.AnchorAlongM, sbb = span + 1 == n - 1 ? e.LengthM + runB : b.AnchorAlongM;
                float ya = span == 0 ? a.RopeM : a.AnchorRopeM, yb = span + 1 == n - 1 ? b.RopeM : b.AnchorRopeM;
                float worst = float.MaxValue;
                for (int qi = 0; qi < plan.SampleAlongM.Length; qi++)
                {
                    float s = plan.SampleAlongM[qi];
                    if (s < sa - 1e-3f || s > sbb + 1e-3f)
                        continue;   // the samples under the rope, anchor to anchor (a leaned head overhangs the rest, Build)
                    if ((a.IsStation && s < a.AlongM + 1e-3f) || (b.IsStation && s > b.AlongM - 1e-3f))
                        continue;   // a station's own sample is not judged (Build)
                    float rope = LiftTowerEdit.SpanRopeY(sa, ya, sbb, yb, k.SagRatio, s);
                    worst = math.min(worst, rope - k.CarrierDropM - plan.SampleHighM[qi] - (plan.SampleFloorM != null ? plan.SampleFloorM[qi] : k.FloorM));
                }
                return worst;
            }
            string End(string name, int span)
            {
                LiftPlanSpan p = plan.Spans[span];
                float chk = CheckSpan(span);
                return $"{name} span {S(p.LengthM, "F0")} m: planner {Sg(p.MinChairAboveGroundM)} (margin {Sg(p.MinFloorMarginM)}{(p.FloorViolated ? " LOW" : "")}, anchored {Sg(AnchoredMargin(span))})" +
                       $", check {(chk == float.MaxValue ? "n/a (inside the station run-outs)" : Sg(chk) + (LiftTowerPlanner.LowSpan(chk, k.FloorM) ? " LOW" : ""))}";
            }
            string ends = ls == 0 ? End("only", 0) : End("first", 0) + "; " + End("last", ls);
            if (Environment.GetEnvironmentVariable("RF_NOTES") == "1")
            {
                var dd = new List<string>();
                for (int i = 0; i < n; i++)
                    if (plan.Nodes[i].HasAngles)
                        dd.Add(S(plan.Nodes[i].AlongM, "F0") + ":" + S(plan.Nodes[i].DeflectionDeg, "F1") + "/" + S(plan.Nodes[i].CapDeg, "F0") + (plan.IsOverCap(i) ? "!" : ""));
                ends += " || defl " + string.Join(" ", dd) + " || notes " + string.Join(" | ", plan.AngleNotes);
            }
            return $"{head}, {S(e.LengthM, "F0")} m: {fit} ({plan.Verdict}, queue {q}), {plan.LineTowers} tower(s) [{string.Join(" ", towers)}]; " +
                   $"min margin {Sg(plan.MinFloorMarginM)}; {ends}; floor {S(k.FloorM, "F1")}, runs {S(runA, "F3")} / {S(runB, "F3")}, plan anchors {S(plan.Nodes[0].AnchorAlongM)} / {S(plan.Nodes[n - 1].AnchorAlongM - e.LengthM)}";
        }

        /// <summary>The lowest carrier over the ground on the engine's rope lane of a span (LaneFitTests.CheckLane, LiftBatch; the
        /// LiftClearanceSystem.MeasureEdge sampling): the lane runs <paramref name="lateral"/> off the node chord from (sa, ya) to (sb, yb),
        /// samples within StationClearM of a station end node are skipped.</summary>
        private static float CheckLane(LiftTowerPlanConstants c, LiftTerrainSampler ground, float sa, float ya, float sb, float yb, float lateral,
                                       float nodeA, bool stationA, float nodeB, bool stationB)
        {
            float3 a = new float3(sa, ya, lateral), d = new float3(sb, yb, lateral);
            LiftTowerEdit.HangingCurve(a, d, c.SagRatio, out float3 b, out float3 cc);
            float len = 0f;
            float3 prev = a;
            for (int i = 1; i <= 256; i++)
            {
                float tt = i / 256f, u = 1f - tt;
                float3 p = u * u * u * a + 3f * u * u * tt * b + 3f * u * tt * tt * cc + tt * tt * tt * d;
                len += math.distance(prev, p);
                prev = p;
            }
            int n = math.clamp((int)math.ceil(len / c.StepM), 4, 400);
            float worst = float.MaxValue;
            for (int q = 0; q <= n; q++)
            {
                float tt = q / (float)n, u = 1f - tt;
                float3 p = u * u * u * a + 3f * u * u * tt * b + 3f * u * tt * tt * cc + tt * tt * tt * d;
                if ((stationA && math.length(new float2(p.x - nodeA, p.z)) < c.StationClearM) ||
                    (stationB && math.length(new float2(p.x - nodeB, p.z)) < c.StationClearM))
                    continue;
                worst = math.min(worst, p.y - c.CarrierDropM - ground(p.x, p.z));
            }
            return worst;
        }
    }
}
