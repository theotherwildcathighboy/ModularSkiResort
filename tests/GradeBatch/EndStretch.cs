// GR-33: only the end stretch of a built cat track is graded again (GradeHold, GradeSolveInput.Hold), and the undo of that write
// (GroundPatch). A track and a second one across its end are graded on a hillside; then the first one's end bends onto the second.
//   (a) without the hold the round cap at the seam and the one at the host change both beds: the fault the hold is for
//   (b) with it, no texel nearer to the kept bed and none on the host changes, and the totals count only what is left
//   (c) the new bench meets the bed at the seam and the host's ground, within the grade limit
//   (d) taking the write back gives the ground before it bit for bit, and ground changed since stays

using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace GradeBatch
{
    internal static partial class Program
    {
        /// <summary>Grades <paramref name="pts"/> on <paramref name="ground"/> (the full solve) and returns the ground with it.</summary>
        private static Func<float2, float> EsGrade(IList<float2> pts, Func<float2, float> ground, GradeParams p, GradeHold hold, IEnumerable<float2[]> runs,
                                                   out GradeSolveResult res)
        {
            GradePath path = GradePath.Build(pts, p.SampleStepM);
            GradeRaster.Bounds(Map, path, null, p, out int4 rect, out float reach);
            var obs = new GradeObstacles();
            obs.Runs.AddRange(runs);
            var inp = new GradeSolveInput
            {
                Map = Map, Path = path, Ground = path.Xz.Select(ground).ToArray(), Params = p, Rect = rect, Reach = reach, Obstacles = obs, Hold = hold,
                Height = w => ground(w.xz), RateOrigin = new double2(-7168.0, -7168.0), RateTexel = Map.Cell.x,
            };
            GradeSolveResult r = GradeSolver.Run(inp);
            res = r;
            return xz =>
            {
                float2 t = Map.ToTexel(xz);
                bool inside = t.x >= rect.x && t.y >= rect.y && t.x < rect.x + rect.z - 1 && t.y < rect.y + rect.w - 1;
                return inside ? r.Raster.SampleAt(Map, r.Raster.After, xz) : ground(xz);
            };
        }

        private static float2[] EsRing(IList<float2> pts, float width) =>
            GradeRibbon.Build(GradePath.Build(pts, 2f), 0.5f * width, out GradeRibbonFail _);

        private static void EndStretch()
        {
            const string W = "GR-33";
            var p = new GradeParams { TopWidthM = 12f };
            Func<float2, float> hill = xz => 900f + 0.30f * xz.y + 0.04f * xz.x;
            IList<float2> track = Line(new float2(0f, 0f), new float2(300f, 0f)), host = Line(new float2(345f, -200f), new float2(345f, 200f));
            Func<float2, float> bed = EsGrade(host, EsGrade(track, hill, p, null, new float2[0][], out GradeSolveResult _), p, null, new float2[0][],
                                              out GradeSolveResult hostSolve);
            Check(hostSolve.Raster.Changed > 0, W, "the host track is graded");

            // the join: the last 135 m bend up to the host, 45 m away
            var kept = new List<float2>();
            var moved = new List<float2>();
            for (int i = 0; i <= 33; i++)
                kept.Add(new float2(i * 5f, 0f));
            moved.Add(new float2(165f, 0f));
            float2 to = new float2(45f, 20f);
            for (int i = 1; i <= 27; i++)
            {
                float u = i / 27f, w = u * u * (3f - 2f * u);
                moved.Add(new float2(165f + 135f * u, 0f) + to * w);
            }
            float2[] ring = EsRing(host, 12f);
            GradePath path = GradePath.Build(moved, p.SampleStepM);
            var hold = new GradeHold(path.Xz, kept, new List<float2[]> { ring }, 0.5f * p.TopWidthM + p.MaxSideM);

            int KeptChanged(GradeRaster r, out int host2)
            {
                int own = 0;
                host2 = 0;
                for (int t = 0; t < r.Zone.Length; t++)
                {
                    if (r.After[t] == r.Before[t])
                        continue;
                    float2 c = Map.TexelCenter(r.X0 + t % r.W, r.Z0 + t / r.W);
                    if (RingMath.Inside(ring, c))
                        host2++;
                    else if (RingMath.SegDistance(c, kept[0], kept[kept.Count - 1], out float _) <= path.Nearest(c, out float _, out int _))
                        own++;
                }
                return own;
            }
            EsGrade(moved, bed, p, null, new float2[0][], out GradeSolveResult bare);
            int ownBare = KeptChanged(bare.Raster, out int hostBare);
            Check(ownBare + hostBare > 0, W + "a", $"without the hold the beds around the stretch change ({ownBare} own, {hostBare} host texel(s))");
            Func<float2, float> after = EsGrade(moved, bed, p, hold, hold.Corridors, out GradeSolveResult res);
            int own = KeptChanged(res.Raster, out int onHost);
            GradeRaster ra = res.Raster;
            Check(own == 0 && onHost == 0 && ra.Changed > 0, W + "b", $"the kept bed and the host keep every texel ({own} own, {onHost} host), {ra.Changed} change");
            int changed = 0;
            float cut = 0f, fill = 0f;
            for (int t = 0; t < ra.Zone.Length; t++)
            {
                float dh = ra.After[t] - ra.Before[t];
                changed += dh != 0f ? 1 : 0;
                cut += math.max(0f, -dh) * ra.TexelAreaM2;
                fill += math.max(0f, dh) * ra.TexelAreaM2;
            }
            Check(changed == ra.Changed && math.abs(cut - ra.CutM3) < 1f && math.abs(fill - ra.FillM3) < 1f, W + "b",
                  $"the totals count what is left ({ra.Changed} texel(s), cut {ra.CutM3:F0}, fill {ra.FillM3:F0} m3)");
            Check(res.Guard == GradeGuardKind.None && res.Prof.Feasible, W + "c", $"the stretch can be graded (guard {res.Guard}, feasible {res.Prof.Feasible})");
            float2 seam = path.Xz[0], end = path.Xz[path.Count - 1];
            Check(math.abs(res.Prof.Y[0] - bed(seam)) < 0.05f && math.abs(res.Prof.Y[path.Count - 1] - bed(end)) < 0.05f, W + "c", "its profile starts on the bed and ends on the host's ground");
            float worst = 0f;
            for (int i = 0; i + 1 < path.Count; i++)
                worst = math.max(worst, math.abs(after(path.Xz[i + 1]) - after(path.Xz[i])) / (path.S[i + 1] - path.S[i]));
            Check(worst <= p.MaxGrade + GradeRaster.AlongTrackSlack, W + "c", $"the built center line stays within the limit (steepest {worst * 100f:F1} %)");
            Console.WriteLine($"GR-33 end stretch: {path.LengthM:F0} m, {ra.Changed} texel(s) changed ({bare.Raster.Changed} without the hold), steepest {worst * 100f:F1} %");

            var patch = new GroundPatch { Rect = new int4(ra.X0, ra.Z0, ra.W, ra.H), Pre = new ushort[ra.Zone.Length], After = new ushort[ra.Zone.Length] };
            for (int t = 0; t < ra.Zone.Length; t++)
            {
                patch.Pre[t] = Map.ToU16(ra.Before[t]);
                patch.After[t] = ra.After[t] != ra.Before[t] ? Map.ToU16(ra.After[t]) : patch.Pre[t];
            }
            ushort[] back = patch.TakeBack(patch.After, out int restored, out int foreign);
            Check(back.SequenceEqual(patch.Pre) && restored > 0 && foreign == 0, W + "d", $"the undo gives the ground back bit for bit ({restored} texel(s))");
            var dug = (ushort[])patch.After.Clone();
            // the player terraformed one graded texel and one the grade left alone
            int mine = Enumerable.Range(0, dug.Length).First(t => patch.After[t] != patch.Pre[t]);
            int beside = Enumerable.Range(0, dug.Length).First(t => patch.After[t] == patch.Pre[t]);
            dug[mine] += 500;
            dug[beside] += 500;
            ushort[] back2 = patch.TakeBack(dug, out int restored2, out int foreign2);
            Check(foreign2 == 1 && restored2 == restored - 1 && back2[mine] == dug[mine] &&
                  Enumerable.Range(0, dug.Length).Count(t => back2[t] != patch.Pre[t]) == 2, W + "d", "ground changed since the write keeps its height");
        }
    }
}
