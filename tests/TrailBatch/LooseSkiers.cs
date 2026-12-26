// TB-LS: loose trail ends and the skiers' rule (SkiLinkRules.Passes) on a real city: 52 trails that two planner builds laid, one beside the
// other (data/loose-ends.txt.gz: the lift stations, then per trail its build and the height of its lower end). The hub listed 49 loose ends
// there; at 43 of them skiers got through. Terrain: known only at the trails' lower ends, which is all the rule compares.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void LooseSkierTests()
        {
            const string W = "loose ends and skiers/TB-LS1";
            var names = new List<string>();
            var shapes = new List<TrailShape>();
            var kinds = new List<byte>();
            var build = new List<int>();
            var endY = new List<float3>();
            var tops = new List<float3>();
            var bases = new List<float3>();
            using (var gz = new GZipStream(File.OpenRead(Path.Combine(FindRepoRoot(), "tests", "TrailBatch", "data", "loose-ends.txt.gz")), CompressionMode.Decompress))
            using (var r = new StreamReader(gz))
                for (string line = r.ReadLine(); line != null; line = r.ReadLine())
                {
                    string[] f = line.Split(' ');
                    float F(int i) => float.Parse(f[i], CultureInfo.InvariantCulture);
                    if (f[0] == "lift")
                    {
                        bases.Add(new float3(F(1), F(2), F(3)));
                        tops.Add(new float3(F(4), F(5), F(6)));
                        continue;
                    }
                    var pos = new List<float2>();
                    var width = new List<float>();
                    int2 at = 0;
                    foreach (string p in f.Skip(5))
                    {
                        int[] v = p.Split(',').Select(int.Parse).ToArray();
                        at += new int2(v[0], v[1]);
                        pos.Add(new float2(at) / 10f);
                        width.Add(v[2] / 10f);
                    }
                    names.Add(f[1]);
                    kinds.Add(byte.Parse(f[2]));
                    build.Add(int.Parse(f[3]));
                    var shape = new TrailShape(pos.Count);
                    pos.CopyTo(shape.Pos);
                    width.CopyTo(shape.Width);
                    shapes.Add(shape);
                    endY.Add(new float3(pos[pos.Count - 1].x, F(4), pos[pos.Count - 1].y));
                }
            var link = new SkiLinkInputs { Kinds = kinds, LiftTops = tops, LiftBases = bases, GroundY = p => endY.OrderBy(e => math.distancesq(e.xz, p)).First().y };
            List<LooseJoin> Loose(List<TrailShape> s, bool skiers)
            {
                SkiLinkInputs t = link;
                t.Trails = s;
                t.Boxes = TrailBox.Of(s);
                Func<TrailShape, int, bool, bool> passes = null;
                if (skiers)
                    passes = (x, i, atStart) => SkiLinkRules.Passes(x, i, atStart, t);
                return TrailJoinRules.LooseEnds(s, kinds, null, tops.Select(p => p.xz).ToList(), bases.Select(p => p.xz).ToList(), true, new List<float2[]>(), passes);
            }
            string Text(List<LooseJoin> l) => string.Join(", ", l.Select(j => names[j.Trail] + (j.AtStart ? " top" : " bottom") + " > " + names[j.Host]).OrderBy(x => x, StringComparer.Ordinal));
            List<LooseJoin> all = Loose(shapes, false), real = Loose(shapes, true);
            Check(shapes.Count == 52 && all.Count >= 49, W, $"{all.Count} ends of {shapes.Count} trails stop short of another trail, want the 49 the hub listed or more");
            const string Real = "Backbone bottom > Goshawk_Drop, Firebreak bottom > Bighorn_Chute, Homeward bottom > Byway, Osprey_Headwall bottom > Narrows, " +
                                "Rockslide bottom > Osprey_Headwall, Vertigo bottom > Bighorn_Chute";
            Check(Text(real) == Real, W, $"where skiers do not get through: {Text(real)}");

            // the second build beside the first one, as the planner lays it now
            const string W2 = "loose ends and skiers/TB-LS2";
            List<int> second = Enumerable.Range(0, shapes.Count).Where(i => build[i] == 2).ToList(), first = Enumerable.Range(0, shapes.Count).Where(i => build[i] == 1).ToList();
            List<TrailShape> planned = second.Select(i => shapes[i]).ToList();
            int joined = PlannerTrailRules.JoinEnds(planned, second.Select(i => kinds[i]).ToList(), first.Select(i => shapes[i]).ToList(), first.Select(i => kinds[i]).ToList(), link, null, null, out int left);
            var after = new List<TrailShape>(shapes);
            for (int k = 0; k < second.Count; k++)
                after[second[k]] = planned[k];
            List<LooseJoin> rest = Loose(after, true);
            Check(joined == 6 && left == 0 && rest.Count == 0, W2, $"{joined} end(s) joined, {left} left, then loose: {Text(rest)}");
            Check(second.Count(i => !TrailJoinRules.Same(after[i], shapes[i])) == 6 && after.All(s => TrailRules.Refusal(s) == null), W2, "only the six trails moved, and each is one the trail rules take");
            List<TrailShape> again = second.Select(i => shapes[i]).ToList();
            PlannerTrailRules.JoinEnds(again, second.Select(i => kinds[i]).ToList(), first.Select(i => shapes[i]).ToList(), first.Select(i => kinds[i]).ToList(), link, null, p => true, out int blocked);
            // The planner's cat track "Homeward" of that city ran in steps, 10 to 30 m each
            float2[] steps = LineSmoothRules.Even(shapes[names.IndexOf("Homeward")].Pos, LineSmoothRules.SampleM);
            float2[] smooth = LineSmoothRules.Smoothed(steps, true, p => LineSmoothRules.Free, p => 0f, 0.24f, 4f, out _);
            float Turned(float2[] l) => Enumerable.Range(1, l.Length - 2).Sum(i => math.degrees(math.acos(math.clamp(math.dot(math.normalizesafe(l[i] - l[i - 1]), math.normalizesafe(l[i + 1] - l[i])), -1f, 1f))));
            Check(smooth != null && Turned(steps) > 200f && Turned(smooth) < 0.5f * Turned(steps), "loose ends and skiers/TB-LS3", $"Homeward turns {Turned(steps):F0} degrees in all, smoothed {Turned(smooth ?? steps):F0}");
            SmoothBesideGully();
            Check(blocked == 6 && again.Select((s, k) => ReferenceEquals(s, shapes[second[k]])).All(x => x), W2, $"a join over blocked ground is not made ({blocked} left loose)");
        }

        /// <summary>The smoothing cuts the bend of a cat track around a gully. It may not lead skiers into the gully and up again on foot.</summary>
        private static void SmoothBesideGully()
        {
            float2[] bent = LineSmoothRules.Even(new[] { new float2(0f, 0f), new float2(160f, 0f), new float2(190f, 24f), new float2(210f, 24f), new float2(240f, 0f), new float2(400f, 0f) }, LineSmoothRules.SampleM);
            float Height(float2 p) => 100f - 0.03f * p.x - 25f * math.exp(-math.lengthsq((p.x - 200f) / 8f)) * (1f - math.smoothstep(20f, 23f, p.y));
            float Foot(float2[] l) => TrackClimbRules.OnGround(GradePath.Build(l, 2f), Height).ClimbM;
            float2[] Smooth(bool foot) => LineSmoothRules.Smoothed(bent, true, p => LineSmoothRules.Free, Height, 2f, 50f, out _, null, foot) ?? bent;
            float raw = Foot(bent), loose = Foot(Smooth(false)), held = Foot(Smooth(true));
            Check(raw < 1f && loose > LineSmoothRules.FootM && held <= LineSmoothRules.FootM, "loose ends and skiers/TB-LS4",
                  $"{raw:F1} m on foot on the planner's line, smoothed {held:F1} m, without the rule {loose:F1} m (it passes the gully at {Smooth(false).Min(p => math.abs(p.x - 200f) < 3f ? p.y : 99f):F1} m)");
        }
    }
}
