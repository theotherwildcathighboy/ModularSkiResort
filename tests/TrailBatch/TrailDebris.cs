// T354e (1.1): the debris look of a trail ribbon after a slide (TrailRibbonRules: SurfaceDebris, the debris lift, the textures).
//   TB-R12a  a trail with no debris span lays bit for bit as before (the span argument is inert at or under from)
//   TB-R12b  the span's cells are Debris, the cells outside are not; the span ignores bare ground and thin snow, never a keep-clear circle
//   TB-R12c  the lift: the middle of the span rises DebrisLiftM over the packed lift, ramps over DebrisRampRows rows, tapers at the walls
//   TB-R12d  triangles: one submesh per surface, the debris one holds two triangles per Debris cell
//   TB-R12e  the textures: albedo mean ~0.80 and no seam worse than an interior step, normals valid and chunkier than the packed one
//   TB-R12g  r17: the debris meets the snow on one smooth line on its field's zero, the gaps are round closed loops, one closed sheet
//            (the old cell squares and square holes); also on the lit preview and with the toe on bare ground
//   TB-R12f  the debris look preview (TB_PREVIEW_DIR): the two textures, a plan with the span, and a lit render of a 36 m stretch
// With TB_PREVIEW_DIR set, writes debris-albedo.png, debris-normal.png, debris-plan.png and debris-lit.png there.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void TrailDebrisTests()
        {
            DebrisLay();
            DebrisTextures();
            DebrisPreview();
        }

        private static TrailShape DebrisTrail() => TrailRules.Line(float2.zero, new float2(0f, 200f), 24f);

        private static void DebrisLay()
        {
            TrailShape s = DebrisTrail();
            RibbonPlan none = TrailRibbonRules.Lay(s, _ => Seg(1f), null, 9u);
            RibbonPlan inert = TrailRibbonRules.Lay(s, _ => Seg(1f), null, 9u, new float2(80f, 80f));
            RibbonPlan inert2 = TrailRibbonRules.Lay(s, _ => Seg(1f), null, 9u, new float2(120f, 60f));
            Check(none.Cell.AsSpan().SequenceEqual(inert.Cell) && none.Lift.AsSpan().SequenceEqual(inert.Lift) && none.Cell.AsSpan().SequenceEqual(inert2.Cell) &&
                  none.Lift.AsSpan().SequenceEqual(inert2.Lift), "TB-R12a", "no span (to at or under from): the same plan bit for bit");

            // span 60..120 m; bare ground between 90 and 100 m (a slide buries it); a keep-clear circle inside the span near a wall
            var keep = new[] { new float3(8f, 105f, 3f) };
            Func<float, RibbonSegment> seg = at => at >= 90f && at <= 100f ? Seg(0f) : Seg(1f);
            RibbonPlan p = TrailRibbonRules.Lay(s, seg, keep, 9u, new float2(60f, 120f));
            RibbonPlan bare = TrailRibbonRules.Lay(s, seg, keep, 9u);
            SlideLook lk = SlideLook.Of(60f, 120f);   // r21: the slide draws from its crown (the start zone above the span) to the toe
            int inside = 0, outsideDebris = 0, bareRowDebris = 0, bareRowAll = 0, keepDebris = 0, keepHoles = 0;
            for (int k = 0; k < p.Rows - 1; k++)
            {
                float a = p.Uv[k * p.Cols].y * TrailRibbonRules.TileM, b = p.Uv[(k + 1) * p.Cols].y * TrailRibbonRules.TileM;
                bool rowIn = a >= 66f && b <= 116f, rowOut = b < lk.CrownM - 4f || a > 128f;   // the tongue runs up to 3 rows (6 m) past the toe; r21: the start zone above the span is slide too
                for (int c = 0; c < p.Cols - 1; c++)
                {
                    byte cell = p.Cell[p.CellIndex(k, c)];
                    if (cell == TrailRibbonRules.SurfaceDebris && rowOut)
                        outsideDebris++;
                    if (rowIn && c > 2 && c < p.Cols - 4)
                    {
                        if (cell == TrailRibbonRules.SurfaceDebris)
                            inside++;
                        if (a >= 90f && b <= 100f)
                        {
                            bareRowAll++;
                            if (cell == TrailRibbonRules.SurfaceDebris)
                                bareRowDebris++;
                        }
                    }
                    float2 q = 0.25f * (p.Xz[k * p.Cols + c] + p.Xz[k * p.Cols + c + 1] + p.Xz[(k + 1) * p.Cols + c] + p.Xz[(k + 1) * p.Cols + c + 1]);
                    if (a >= 66f && b <= 116f && math.distance(q, keep[0].xy) < keep[0].z - 0.5f)
                    {
                        if (cell == TrailRibbonRules.SurfaceDebris)
                            keepDebris++;
                        else if (cell == TrailRibbonRules.Hole)
                            keepHoles++;
                    }
                }
            }
            Console.WriteLine($"INFO  TB-R12 span 60-120 m on a 200 m x 24 m trail: {inside} inner Debris cells");
            Check(inside > 80 && outsideDebris == 0, "TB-R12b", $"the span draws Debris, nothing far outside it does ({inside} inside, {outsideDebris} outside)");
            Check(bareRowAll > 0 && bareRowDebris * 10 >= bareRowAll * 8, "TB-R12b",
                $"bare ground inside the span is buried too ({bareRowDebris} of {bareRowAll} cells; the empty cells take a few)");
            float keepNear = MinDrawnDistance(p, keep[0].xy);
            Check(keepNear >= keep[0].z - 0.5f && keepHoles > 0, "TB-R12b", $"a keep-clear circle inside the span stays clear (nearest drawn point {keepNear:F2} m, radius {keep[0].z}; {keepHoles} whole-cell holes inside it)");
            _ = keepDebris;
            int bareHoles = 0;
            for (int k = 0; k < bare.Rows - 1; k++)
            {
                float a = bare.Uv[k * bare.Cols].y * TrailRibbonRules.TileM;
                if (a >= 90f && a < 99f && bare.Cell[bare.CellIndex(k, bare.Cols / 2)] == TrailRibbonRules.Hole)
                    bareHoles++;
            }
            Check(bareHoles > 0, "TB-R12b", "(control) without the span the same bare stretch is a hole");

            // ragged, tongue-shaped ends: the last Debris row differs by column and runs furthest in the middle
            int cols = p.Cols;
            var lastRow = new int[cols - 1];
            for (int c = 0; c < cols - 1; c++)
                for (int k = p.Rows - 2; k >= 0; k--)
                    if (p.Cell[p.CellIndex(k, c)] == TrailRibbonRules.SurfaceDebris)
                    {
                        lastRow[c] = k;
                        break;
                    }
            int distinct = lastRow.Skip(1).Take(cols - 3).Distinct().Count();   // r17: a smooth line across, no longer a hash per column
            Check(distinct >= 2 && lastRow[(cols - 1) / 2] >= lastRow[1] + 1 && lastRow[(cols - 1) / 2] >= 60 && lastRow[(cols - 1) / 2] <= 66, "TB-R12c",
                $"the toe is a tongue: last Debris row by column {string.Join(",", lastRow)} (middle at least one row past the wall, 120-132 m)");

            // r21: the ribbon's part of a slide is the scoured bed, FLAT at BedLiftM under the snow around it (the r19 lumps, 0.2-1.2 m of
            // lift on the ribbon's own vertices, are gone: the height is the pile's, a separate relief object)
            float Base(int k) => TrailRibbonRules.BaseLiftM + TrailRibbonRules.OverlapBias(9u) + (p.Uv[k * cols].y * TrailRibbonRules.TileM >= 90f && p.Uv[k * cols].y * TrailRibbonRules.TileM <= 100f ? 0f
                : math.min(TrailRibbonRules.MaxDepthLiftM, TrailRibbonRules.DepthLiftPerM * 1f));
            float bed = AvalancheLookRules.BedLiftM + TrailRibbonRules.OverlapBias(9u), bedOff = 0f;
            int bedN = 0;
            for (int k = 0; k < p.Rows; k++)
                for (int c = 0; c < cols; c++)
                {
                    float2 q = p.Xz[k * cols + c];
                    if (AvalancheLookRules.Distance(q.y, q.x, 12f, lk, 9u) < AvalancheLookRules.BedBlendM + 0.5f || p.Field[k * cols + c] < TrailRibbonRules.FeatherM)
                        continue;   // within the blend at the slide's line, or the taper of an outline (the circle)
                    bedOff = math.max(bedOff, math.abs(p.Lift[k * cols + c] - bed));
                    bedN++;
                }
            Console.WriteLine($"INFO  TB-R12 the slide's bed: {bedN} vertices well inside the line, at most {bedOff * 1000f:F1} mm off the bed lift {bed:F3} m");
            Check(bedN > 150 && bedOff <= 0.002f && bed < Base(40) - 0.05f, "TB-R12c",
                $"the slide's bed is flat at the bed lift, under the snow around it ({bedN} vertices, at most {bedOff * 1000f:F1} mm off; bed {bed:F3} m, snow {Base(40):F3} m)");
            int mid = cols / 2, crownRow = (int)math.round(lk.CrownM / TrailRibbonRules.RowStepM);
            float l0 = p.Lift[(crownRow - 4) * cols + mid], l2 = p.Lift[(crownRow + 4) * cols + mid];
            Check(Near(l0, Base(crownRow - 4), 1e-3f) && Near(l2, bed, 2e-3f), "TB-R12c",
                $"the lift turns from snow to bed across the crown (4 rows above {l0:F3}, 4 rows below {l2:F3} m)");
            // the height is the pile's: a mound PileMinM..PileMaxM high by the slide's size (plus blocks), higher toward the toe
            ReliefPlan pile = AvalancheLookRules.Pile(s, lk, 9u, 0);
            double headSum = 0, toeSum = 0;
            int headN = 0, toeN = 0;
            float third = (lk.ToM - lk.HeadM) / 3f;
            for (int i = 0; i < pile.Vertices; i++)
            {
                if (!pile.Anchor[i].Equals(pile.Xz[i]) || pile.Lift[i] <= AvalancheLookRules.BedLiftM || math.abs(pile.Xz[i].x) > 3f)
                    continue;   // the base grid's middle, where debris lies
                float at = pile.Xz[i].y;
                if (at >= lk.HeadM && at < lk.HeadM + third) { headSum += pile.Lift[i]; headN++; }
                if (at >= lk.ToM - third - 2f && at < lk.ToM - 2f) { toeSum += pile.Lift[i]; toeN++; }
            }
            float pileWant = math.lerp(AvalancheLookRules.PileMinM, AvalancheLookRules.PileMaxM, AvalancheLookRules.Size(lk));
            Console.WriteLine($"INFO  TB-R12 the pile: {pile.Vertices} vertices, top {pile.TopM:F2} m (mound {pileWant:F2} m by size); mean lift at the head {headSum / Math.Max(1, headN):F2} m, at the toe {toeSum / Math.Max(1, toeN):F2} m");
            Check(pile.TopM >= 0.6f * pileWant && pile.TopM <= pileWant + AvalancheLookRules.BlockMaxHeightM + 0.6f, "TB-R12c",
                $"the pile is {AvalancheLookRules.PileMinM}-{AvalancheLookRules.PileMaxM} m high by size, plus its blocks (top {pile.TopM:F2} m, mound {pileWant:F2} m)");
            Check(headN > 10 && toeN > 10 && toeSum / toeN > headSum / headN + 0.05, "TB-R12c", "the pile is deeper toward the toe than at the head");
            Check(Near(p.Lift[(int)(70f / TrailRibbonRules.RowStepM) * cols], TrailRibbonRules.EdgeLiftM, 1e-4f), "TB-R12c", "the wall stays at the edge lift: the pile tapers into the wall");

            // triangles
            int[][] t = TrailRibbonRules.Triangles(p, false);
            int debrisWhole = 0, debrisClipped = 0;
            for (int i = 0; i < p.Cell.Length; i++)
                if (p.Cell[i] == TrailRibbonRules.SurfaceDebris)
                {
                    if (p.Part[i] == 2) debrisWhole++;
                    else debrisClipped++;
                }
            int debrisTop = 0, wrongSide = 0;
            bool debrisInSpan = true;
            float2 span = new float2(60f, 120f);
            for (int sIdx = 0; sIdx < t.Length; sIdx++)
            {
                int[] list = t[sIdx];
                for (int i = 0; i < list.Length; i += 3)
                {
                    if (!IsTop(p, list, i))
                        continue;
                    float2 m = (p.Xz[list[i]] + p.Xz[list[i + 1]] + p.Xz[list[i + 2]]) / 3f;
                    float d = TrailRibbonRules.DebrisDistance(m.y, m.x, 12f, span, 9u);
                    if (sIdx == TrailRibbonRules.SurfaceDebris)
                    {
                        debrisTop++;
                        if (d < -0.15f) wrongSide++;
                        for (int j = 0; j < 3; j++)
                            if (p.Xz[list[i + j]].y < lk.CrownM - AvalancheLookRules.CrownJagM - 2f * TrailRibbonRules.RowStepM - 1f || p.Xz[list[i + j]].y > 120f + (TrailRibbonRules.DebrisTongueRows + 1f) * TrailRibbonRules.RowStepM + 1f)
                                debrisInSpan = false;
                    }
                    else if (d > 0.15f)
                        wrongSide++;
                }
            }
            Check(t.Length == TrailRibbonRules.Surfaces && debrisTop >= 2 * debrisWhole && debrisInSpan && wrongSide == 0, "TB-R12d",
                $"{TrailRibbonRules.Surfaces} submeshes, the debris one holds its {debrisWhole} whole cells x 2 triangles plus the split and clipped parts ({debrisTop} top triangles), " +
                $"all inside the span; every triangle on its side of the debris line ({wrongSide} on the wrong side by over 0.15 m)");
            RibbonPlan again = TrailRibbonRules.Lay(s, seg, keep, 9u, new float2(60f, 120f));
            Check(again.Cell.AsSpan().SequenceEqual(p.Cell) && again.Lift.AsSpan().SequenceEqual(p.Lift), "TB-R12d", "a rebuild lays the same plan (stable for a seed)");
            // the prefilter reference holds with a span
            RibbonPlan full = TrailRibbonRules.Lay(s, seg, keep, 9u, false, new float2(60f, 120f));
            Check(full.Cell.AsSpan().SequenceEqual(p.Cell) && full.Lift.AsSpan().SequenceEqual(p.Lift), "TB-R12d", "the keep-clear prefilter lays the same plan with a span");
            Check(TrailRibbonRules.Smoothness(TrailRibbonRules.SurfaceDebris) > TrailRibbonRules.Smoothness(TrailRibbonRules.SurfaceGroomed) &&
                  TrailRibbonRules.Smoothness(TrailRibbonRules.SurfaceDebris) < TrailRibbonRules.Smoothness(TrailRibbonRules.SurfaceIcy) &&
                  AvalancheLookRules.BlockSmoothness < TrailRibbonRules.Smoothness(TrailRibbonRules.SurfaceGroomed), "TB-R12d",
                "r21: the scoured bed is harder than corduroy and softer than ice; the pile's blocks are rougher than corduroy");

            DebrisSmooth("200 m x 24 m, span 60-120 m, bare stretch and a circle inside", p, span, 9u, 12f);
            TrailShape lit = TrailRules.Line(float2.zero, new float2(0f, 48f), 22f);
            RibbonPlan l = TrailRibbonRules.Lay(lit, at => at < 30f ? Seg(1f) : Seg(1f, groomed: false), null, 5u, new float2(14f, 32f));
            DebrisSmooth("the lit preview (48 m x 22 m, span 14-32 m)", l, new float2(14f, 32f), 5u, 11f);
            // the toe runs onto bare ground: the debris ends on a smooth line short of its field's zero, with no snow sliver beyond it
            RibbonPlan onBare = TrailRibbonRules.Lay(s, at => at > 110f ? Seg(0f) : Seg(1f), null, 9u, span);
            DebrisSmooth("toe on bare ground (bare from 110 m)", onBare, span, 9u, 12f);
            int sliver = 0;
            foreach (int[] list in onBare.Tri.Where((_, i) => i != TrailRibbonRules.SurfaceDebris))
                for (int i = 0; i < list.Length; i += 3)
                    if (IsTop(onBare, list, i) && (onBare.Xz[list[i]].y + onBare.Xz[list[i + 1]].y + onBare.Xz[list[i + 2]].y) / 3f > 112f)
                        sliver++;
            Check(sliver == 0, "TB-R12g", $"toe on bare ground: nothing but debris draws on the bare stretch ({sliver} snow triangles past 112 m)");
            // a long slide has gaps, all round
            TrailShape longS = TrailRules.Line(float2.zero, new float2(0f, 300f), 30f);
            RibbonPlan lg = TrailRibbonRules.Lay(longS, _ => Seg(1f), null, 21u, new float2(40f, 260f));
            DebrisSmooth("a long slide (300 m x 30 m, span 40-260 m)", lg, new float2(40f, 260f), 21u, 15f, 0);   // r21: 0 gaps (the bed has none: where the debris is a film, the pile's own vertices hide)
        }

        /// <summary>TB-R12g (r17 follow-up: "the debris met the snow in squares, and its gaps were square holes"): the debris line is
        /// one smooth polyline on the field's zero, the gaps are smooth closed loops, and the sheet stays closed.</summary>
        private static void DebrisSmooth(string name, RibbonPlan p, float2 span, uint seed, float half, int minGaps = 0)
        {
            // the debris line: top edges shared by a debris triangle and a snow triangle
            var owner = new Dictionary<long, int>();   // edge -> bit 1 debris, bit 2 snow
            long Key(int a, int b) => (long)math.min(a, b) * p.Xz.Length + math.max(a, b);
            for (int s = 0; s < p.Tri.Length; s++)
            {
                int[] list = p.Tri[s];
                for (int i = 0; i < list.Length; i += 3)
                {
                    if (!IsTop(p, list, i))
                        continue;
                    for (int e = 0; e < 3; e++)
                    {
                        long k = Key(list[i + e], list[i + (e + 1) % 3]);
                        owner.TryGetValue(k, out int bits);
                        owner[k] = bits | (s == TrailRibbonRules.SurfaceDebris ? 1 : 2);
                    }
                }
            }
            var adj = new Dictionary<int, List<int>>();
            foreach (var kv in owner)
            {
                if (kv.Value != 3)
                    continue;
                int a = (int)(kv.Key / p.Xz.Length), b = (int)(kv.Key % p.Xz.Length);
                if (!adj.TryGetValue(a, out var la)) adj[a] = la = new List<int>();
                if (!adj.TryGetValue(b, out var lb)) adj[b] = lb = new List<int>();
                la.Add(b);
                lb.Add(a);
            }
            var turns = new List<float>();
            float offLine = 0f;
            int branch = 0;
            foreach (var kv in adj)
            {
                float2 q = p.Xz[kv.Key];
                offLine = math.max(offLine, math.abs(TrailRibbonRules.DebrisDistance(q.y, q.x, half, span, seed)));
                if (kv.Value.Count > 2)
                    branch++;
                if (kv.Value.Count != 2)
                    continue;
                float2 d1 = q - p.Xz[kv.Value[0]], d2 = p.Xz[kv.Value[1]] - q;
                if (math.length(d1) < 0.05f || math.length(d2) < 0.05f)
                    continue;
                turns.Add(math.degrees(math.acos(math.clamp(math.dot(math.normalize(d1), math.normalize(d2)), -1f, 1f))));
            }
            turns.Sort();
            float p95 = turns.Count > 0 ? turns[(int)(0.95f * (turns.Count - 1))] : 0f, max = turns.Count > 0 ? turns[turns.Count - 1] : 0f;
            // the gaps: closed outline loops with every point inside the span, away from the walls
            Turning(p, out _, out _, out int loops, out bool closed, 0f, out _, out _);
            GapLoops(p, span, half, out int gaps, out float gapRound, out int gapFewPoints);
            Console.WriteLine($"INFO  TB-R12g {name}: debris line {adj.Count} points, turning p95 {p95:F1} deg, max {max:F1} deg, {branch} branch point(s), " +
                              $"at most {offLine:F2} m off the field's zero; {gaps} gap loop(s), least round {gapRound:F2} (4 pi area / perimeter^2: circle 1, square 0.79), {gapFewPoints} under 6 points");
            // r19: the line now also runs along the debris sides and rounds two corners per end (DebrisRoundM), so it turns a little more
            // and its field bends more between grid points: p95 28 (was 20; a short slide is mostly rounded corners), 0.25 m off the zero (was 0.2)
            // r21: the line now also runs around the start zone (a crown with small jags, CrownJagM, and two rounded crown corners): max 60
            // (was 45), 0.3 m off the zero (was 0.25)
            Check(adj.Count > 8 && p95 <= 28f && max <= 60f && branch == 0 && offLine <= 0.3f, "TB-R12g",
                $"{name}: the slide meets the snow on one smooth line (p95 {p95:F1} deg, want 28; max {max:F1}, want 60; the old cells turned 90 at every corner), on its field's zero ({offLine:F2} m, want 0.3)");
            Check(closed && gaps >= minGaps && (minGaps > 0 || gaps == 0) && gapRound >= 0.82f && gapFewPoints == 0, "TB-R12g",
                $"{name}: {gaps} gap(s), each a closed round loop of 6 points or more (roundness at least {gapRound:F2}, want 0.82; a square cell hole is 0.79, the two-lobe wobble alone 0.96)");
            Check(Watertight(p, out string why), "TB-R12g", $"{name}: one sheet whose open edges are exactly the outline ({why})");
        }

        /// <summary>The outline loops that lie wholly inside the span and 3 m in from the walls (the debris gaps): count, the least
        /// roundness (4 pi area / perimeter squared) and how many have under 6 points.</summary>
        private static void GapLoops(RibbonPlan p, float2 span, float half, out int gaps, out float minRound, out int fewPoints)
        {
            var next = new Dictionary<int, int>();
            for (int i = 0; i < p.OutlineSegments; i++)
                next[p.Segments[2 * i]] = p.Segments[2 * i + 1];
            var seen = new HashSet<int>();
            gaps = 0; minRound = 1f; fewPoints = 0;
            foreach (int start in next.Keys)
            {
                if (seen.Contains(start))
                    continue;
                var q = new List<float2>();
                int v = start;
                bool inside = true;
                while (seen.Add(v))
                {
                    float2 pt = p.Xz[v];
                    if (pt.y < span.x || pt.y > span.y || math.abs(pt.x) > half - 3f)
                        inside = false;
                    if (q.Count == 0 || math.distance(pt, q[q.Count - 1]) > 0.05f)
                        q.Add(pt);
                    if (!next.TryGetValue(v, out v))
                        break;
                }
                while (q.Count > 2 && math.distance(q[0], q[q.Count - 1]) <= 0.05f)
                    q.RemoveAt(q.Count - 1);
                if (!inside)
                    continue;
                gaps++;
                if (q.Count < 6)
                    fewPoints++;
                double area = 0, perimeter = 0;
                for (int j = 0; j < q.Count; j++)
                {
                    float2 a = q[j], b = q[(j + 1) % q.Count];
                    area += 0.5 * (a.x * b.y - b.x * a.y);
                    perimeter += math.distance(a, b);
                }
                minRound = math.min(minRound, (float)(4.0 * Math.PI * Math.Abs(area) / (perimeter * perimeter)));
            }
        }

        private static void DebrisTextures()
        {
            const int n = 256;
            byte[] alb = TrailRibbonRules.DebrisAlbedo(n), nrm = TrailRibbonRules.DebrisNormal(n), packedN = TrailRibbonRules.PackedNormal(n);
            Luma(alb, out float mean, out float min);
            Console.WriteLine($"INFO  TB-R12 debris albedo mean {mean:F3}, min {min:F3}");
            Check(alb.Length == n * n * 4 && nrm.Length == n * n * 4, "TB-R12e", "RGBA32 at the texture size");
            Check(math.abs(mean - TrailRibbonRules.DebrisAlbedoMean) <= 0.05f && min >= 0.40f && min <= 0.62f, "TB-R12e", $"debris albedo about {TrailRibbonRules.DebrisAlbedoMean} with dark dirt streaks (mean {mean:F3}, min {min:F3})");
            Check(NormalsValid(nrm), "TB-R12e", "the normal map points out of the surface (b over 128)");
            Check(NormalDeviation(nrm, n) > 1.4f * NormalDeviation(packedN, n), "TB-R12e",
                $"chunky: the debris normal bends far more than the packed one ({NormalDeviation(nrm, n):F1} vs {NormalDeviation(packedN, n):F1})");
            Check(WrapStep(alb, n) <= InteriorMaxStep(alb, n) && WrapStep(nrm, n) <= InteriorMaxStep(nrm, n), "TB-R12e",
                "the tiles wrap without a seam (the step across the edge is no larger than the largest interior step)");
            Check(math.abs(TrailRibbonRules.DebrisHeight(0.3f, 0.7f) - TrailRibbonRules.DebrisHeight(1.3f, 2.7f)) < 1e-4f, "TB-R12e", "the block field wraps by whole tiles");
        }

        private static float NormalDeviation(byte[] px, int n)
        {
            double sum = 0;
            for (int i = 0; i < n * n; i++)
                sum += Math.Abs(px[i * 4] - 128) + Math.Abs(px[i * 4 + 1] - 128);
            return (float)(sum / (n * n));
        }

        private static int WrapStep(byte[] px, int n)
        {
            int worst = 0;
            for (int y = 0; y < n; y++)
                for (int ch = 0; ch < 3; ch++)
                    worst = Math.Max(worst, Math.Abs(px[(y * n) * 4 + ch] - px[(y * n + n - 1) * 4 + ch]));
            for (int x = 0; x < n; x++)
                for (int ch = 0; ch < 3; ch++)
                    worst = Math.Max(worst, Math.Abs(px[x * 4 + ch] - px[((n - 1) * n + x) * 4 + ch]));
            return worst;
        }

        private static int InteriorMaxStep(byte[] px, int n)
        {
            int worst = 0;
            for (int y = 0; y < n; y++)
                for (int x = 1; x < n; x++)
                    for (int ch = 0; ch < 3; ch++)
                        worst = Math.Max(worst, Math.Abs(px[(y * n + x) * 4 + ch] - px[(y * n + x - 1) * 4 + ch]));
            for (int y = 1; y < n; y++)
                for (int x = 0; x < n; x++)
                    for (int ch = 0; ch < 3; ch++)
                        worst = Math.Max(worst, Math.Abs(px[(y * n + x) * 4 + ch] - px[((y - 1) * n + x) * 4 + ch]));
            return worst;
        }

        // TB-R12f
        private static void DebrisPreview()
        {
            string dir = Environment.GetEnvironmentVariable("TB_PREVIEW_DIR");
            if (string.IsNullOrEmpty(dir))
                return;
            Directory.CreateDirectory(dir);
            const int n = 256;
            byte[] alb = TrailRibbonRules.DebrisAlbedo(n), nrm = TrailRibbonRules.DebrisNormal(n);
            Png(Path.Combine(dir, "debris-albedo.png"), alb, n, n);
            Png(Path.Combine(dir, "debris-normal.png"), nrm, n, n);
            // a bend trail with a slide on its second leg: the plan (debris brown-gray), and the lit render
            TrailShape bend = Bend();
            var keep = new[] { new float3(bend.Pos[0], 14f) };
            Func<float, RibbonSegment> seg = at => at > 300f ? Seg(0.8f, groomed: false) : Seg(1f);
            RibbonPlan b = TrailRibbonRules.Lay(bend, seg, keep, 11u, new float2(170f, 230f));
            PlanPng(Path.Combine(dir, "debris-plan.png"), b);
            // lit render of a straight 36 m stretch: the same plan code, corduroy before the slide and packed after it, debris between
            TrailShape s = TrailRules.Line(float2.zero, new float2(0f, 48f), 22f);
            RibbonPlan lit = TrailRibbonRules.Lay(s, at => at < 30f ? Seg(1f) : Seg(1f, groomed: false), null, 5u, new float2(14f, 32f));
            LitPng(Path.Combine(dir, "debris-lit.png"), lit, 16f, 1);
            // the long view (a 150 m trail, a 70 m slide) and the same seen from far: box-filtered 8x (about 100-300 m on a city camera), shown 3x
            TrailShape longTrail = TrailRules.Line(float2.zero, new float2(0f, 150f), 30f);
            RibbonPlan far = TrailRibbonRules.Lay(longTrail, at => at < 80f ? Seg(1f) : Seg(1f, groomed: false), null, 21u, new float2(40f, 110f));
            LitPng(Path.Combine(dir, "debris-lit-long.png"), far, 8f, 1);
            LitPng(Path.Combine(dir, "debris-distance.png"), far, 8f, 8);
            Console.WriteLine("INFO  TB-R12 debris previews written: textures, plan (corduroy white, packed gray, debris tan), lit stretch (light from the upper left)");
        }

        /// <summary>A lit plan render: per pixel the cell's surface texture (albedo x a lambert term of the normal map and the lift's slope)
        /// with the light from the upper left at 35 degrees over the horizon, 8 px per m. A preview, not the game's lighting.</summary>
        private static void LitPng(string path, RibbonPlan p, float pxPerM, int boxFilter)
        {
            Bounds(p, null, null, out float2 lo, out float2 hi);
            const int pad = 8;
            int w = (int)math.ceil((hi.x - lo.x) * pxPerM) + 2 * pad, h = (int)math.ceil((hi.y - lo.y) * pxPerM) + 2 * pad;
            w -= w % boxFilter;
            h -= h % boxFilter;
            var img = new byte[w * h * 4];
            for (int i = 0; i < img.Length; i += 4)
            {
                img[i] = 92; img[i + 1] = 74; img[i + 2] = 58; img[i + 3] = 255;
            }
            // per surface its own texture size and material tiling (natural 512 px over 44.8 m, chop 512 px over 22.4 m)
            int[] texN = new int[TrailRibbonRules.Surfaces];
            float[] tile = new float[TrailRibbonRules.Surfaces];
            for (byte k = 0; k < TrailRibbonRules.Surfaces; k++)
            {
                texN[k] = TrailRibbonRules.TextureSizeOf(k, 256);
                tile[k] = TrailRibbonRules.TileScale(k);
            }
            byte[][] alb = { TrailRibbonRules.CorduroyAlbedo(texN[0]), TrailRibbonRules.PackedAlbedo(texN[1]), TrailRibbonRules.IcyAlbedo(texN[2]),
                             TrailRibbonRules.DebrisAlbedo(texN[3]), TrailRibbonRules.NaturalAlbedo(texN[4]) };
            byte[][] nrm = { TrailRibbonRules.CorduroyNormal(texN[0]), TrailRibbonRules.PackedNormal(texN[1]), TrailRibbonRules.IcyNormal(texN[2]),
                             TrailRibbonRules.DebrisNormal(texN[3]), TrailRibbonRules.NaturalNormal(texN[4]) };
            float3 light = math.normalize(new float3(-0.6f, 0.55f, 0.6f));   // x right, y up (plan north in the image), z up out of the surface
            // r17: per triangle (the clipped outline included), the lift's slope over the triangle (a rough geometric normal added to the
            // texture normal) and the UV by barycentric weights
            RasterTop(p, lo, pxPerM, w, h, pad, (s, i0, i1, i2, bc, x, y) =>
            {
                float2 a = p.Xz[i0], b = p.Xz[i1], c = p.Xz[i2];
                float det = (b.x - a.x) * (c.y - a.y) - (c.x - a.x) * (b.y - a.y);
                float la = p.Lift[i0], lb = p.Lift[i1], lc = p.Lift[i2];
                float dLx = ((lb - la) * (c.y - a.y) - (lc - la) * (b.y - a.y)) / det;
                float dLy = ((lc - la) * (b.x - a.x) - (lb - la) * (c.x - a.x)) / det;
                float2 uv = (bc.x * p.Uv[i0] + bc.y * p.Uv[i1] + bc.z * p.Uv[i2]) * tile[s];
                int tex = texN[s];
                int tx = ((int)math.floor((uv.x - math.floor(uv.x)) * tex)) % tex, ty = ((int)math.floor((uv.y - math.floor(uv.y)) * tex)) % tex;
                int ti = (ty * tex + tx) * 4;
                float3 col = new float3(alb[s][ti], alb[s][ti + 1], alb[s][ti + 2]) / 255f;
                float3 tn = math.normalize(new float3(nrm[s][ti] / 255f * 2f - 1f, nrm[s][ti + 1] / 255f * 2f - 1f, nrm[s][ti + 2] / 255f * 2f - 1f));
                float3 nn = math.normalize(new float3(tn.x - dLx, tn.y - dLy, tn.z));
                float lam = math.saturate(math.dot(nn, light));
                float shade = 0.28f + 0.95f * lam;
                int o = (y * w + x) * 4;
                img[o] = (byte)(math.saturate(col.x * shade) * 255f);
                img[o + 1] = (byte)(math.saturate(col.y * shade) * 255f);
                img[o + 2] = (byte)(math.saturate(col.z * shade) * 255f);
            });
            if (boxFilter > 1)
            {
                // filter down, then show 3x (nearest) so the file is big enough to look at
                int bw = w / boxFilter, bh = h / boxFilter, z = 3;
                var big = new byte[bw * z * bh * z * 4];
                for (int y = 0; y < bh; y++)
                    for (int x = 0; x < bw; x++)
                    {
                        float r = 0, g = 0, b = 0;
                        for (int yy = 0; yy < boxFilter; yy++)
                            for (int xx = 0; xx < boxFilter; xx++)
                            {
                                int o = ((y * boxFilter + yy) * w + x * boxFilter + xx) * 4;
                                r += img[o]; g += img[o + 1]; b += img[o + 2];
                            }
                        float n2 = boxFilter * boxFilter;
                        for (int yy = 0; yy < z; yy++)
                            for (int xx = 0; xx < z; xx++)
                            {
                                int o = ((y * z + yy) * bw * z + x * z + xx) * 4;
                                big[o] = (byte)(r / n2); big[o + 1] = (byte)(g / n2); big[o + 2] = (byte)(b / n2); big[o + 3] = 255;
                            }
                    }
                PngTopDown(path, big, bw * z, bh * z);
                return;
            }
            PngTopDown(path, img, w, h);
        }
    }
}
