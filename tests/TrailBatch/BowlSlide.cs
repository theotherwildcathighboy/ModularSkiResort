// A slide in a bowl (AV-BS*): a bowl has no ribbon, so the slide's own relief (AvalancheLookRules.Curb and Pile) draws all of it.
//   AV-BS1 the whole bed is drawn, out to the slide's line; AV-BS2 the ground never stands over it (nor on a rough slope; without the chord
//   it does) and its hem lies in the ground; AV-BS3 the crown step, the pile, the caps and the first stage; AV-BS4 the game's code: a bowl
//   has a record, no ribbon, and a slide from another trail is drawn once.
//   Terrain: the bowl of the fixture (data/slide-terrain.json.gz, kind 4), sizes 1 to the largest it carries.
// TB_BOWLSLIDE_DIR=<dir> with TB_BOWLSLIDE_TERRAIN=<4096 x 4096 u16, 1/16 m> and TB_BOWLSLIDE_TRAILS=<trails.json of a city> writes the
//   scenes of the city's bowls for avalook_render.py (one per bowl and size in TB_BOWLSLIDE_SIZES, "entity:size entity:size").

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        /// <summary>The slide look of one size down a bowl, as SkiHazardSystem.PathLook makes it: no trail's ribbon draws its bed.</summary>
        private static SlideLook BowlSlideLook(Func<float2, float> h, TrailShape spine, byte size, out float2[] path)
        {
            TrailProfile p = TrailRules.Profile(spine, h);
            float[] arc = TrailRules.Arc(spine.Pos);
            float2 release = SlidePathRules.UpperEnd(h, TrailRules.PointAt(spine.Pos, arc, p.SteepFromM), TrailRules.PointAt(spine.Pos, arc, p.SteepToM));
            path = SlidePathRules.Path(h, release, AvalancheSizeRules.PathM(size));
            float len = SlidePathRules.Length(path);
            TrailRules.DistanceToSpine(spine, release, out _, out float width);
            float half = SlidePathRules.HalfWidth(AvalancheSizeRules.HalfWidthM(size, len), 0.5f * width);
            SlideLook k = SlideLook.Of(SlidePathRules.AboveM + SlidePathRules.ZoneOf(len), SlidePathRules.AboveM + len);
            k.Shape = SlidePathRules.Frame(path, half);
            k.HalfCapM = half / AvalancheSlabRules.DepositFan;
            k.Seed = 77u;
            GameSides(ref k, h, path, half, k.Seed);
            k.SizeClass = size;
            k.Over = Array.Empty<TrailShape>();
            return k;
        }

        private static ReliefPlan BowlCurb(SlideLook k) => AvalancheLookRules.Curb(k.Shape, k, k.Seed, p => AvalancheLookRules.Covered(k.Over, p));

        private static void BowlSlideTests()
        {
            List<SlideSite> bowls = SlideSites().Where(s => s.Kind == TrailRules.TrailBowl).ToList();
            Check(bowls.Count > 0, "AV-BS1", "the fixture has no bowl");
            foreach (SlideSite bowl in bowls)
                foreach (byte size in new byte[] { 1, 2, 3, 4 })
                    BowlSlideDrawn($"{bowl.Map} bowl {bowl.Trail}, size {size}", BowlSlideLook(bowl.Height, bowl.Shape, size, out _));
            // the ground under the bed: a rough steep slope in the game's height steps
            HostTerrain rough = HostTerrain.Rough(256, new float2(0.04f, -0.7f), 4f, 9u);
            SlideLook r = BowlSlideLook(q => rough.Sample(q), TrailRules.Line(new float2(440f, 60f), new float2(440f, 820f), 80f), 4, out _);
            ReliefPlan c = BowlCurb(r);
            float with = BedUnderGround(c, rough, c.GroundChordM, out float worst), without = BedUnderGround(c, rough, 0f, out float plain);
            Console.WriteLine($"INFO  AV-BS2 a rough 70 % slope over the bed: {with:P2} ({worst:F2} m), on the plain drape {without:P2} ({plain:F2} m)");
            Check(c.GroundChordM > 0f && with < 0.002f && worst > -0.15f, "AV-BS2", $"on a rough 70 % slope the ground stands over {with:P2} of the bed ({worst:F2} m at most)");
            Check(without > 4f * with && without > 0.002f, "AV-BS2", $"FAULT FIXTURE: on the plain drape it stands over {without:P2} ({plain:F2} m) and fails the gate");
            var onTrail = r;
            onTrail.Over = new[] { r.Shape };
            Check(BowlCurb(onTrail).GroundChordM == 0f && AvalancheLookRules.Curb(r.Shape, r, r.Seed).GroundChordM == 0f, "AV-BS2", "a slide on a trail's ribbon keeps the plain drape");
            // the game's code (it needs the engine): one skip and the record's rules
            string sys = Path.Combine(FindRepoRoot(), "mod", "SkiResortMod", "Systems");
            string rib = File.ReadAllText(Path.Combine(sys, "TrailRibbonSystem.cs")), path = File.ReadAllText(Path.Combine(sys, "SkiHazardSystem.Path.cs"));
            Check(TrailRibbonRules.NoRibbon(TrailRules.TrailBowl) && !TrailRibbonRules.NoRibbon(TrailRules.TrailNatural) && !TrailRibbonRules.NoRibbon(TrailRules.TrailGroomed), "AV-BS4",
                "only a bowl has no ribbon");
            Check(rib.Contains("noRibbon ? !look.Any || look.Crossed") && !rib.Contains("TrailRules.TrailBowl"), "AV-BS4", "the ribbon system skips the bowls again, or draws a slide from another trail twice");
            Check(path.Contains("if (TrailRibbonRules.NoRibbon(e.Trail.m_Kind))"), "AV-BS4", "a bowl counts as a trail whose ribbon draws the bed");
        }

        private static void BowlSlideDrawn(string where, SlideLook k)
        {
            ReliefPlan curb = BowlCurb(k), pile = AvalancheLookRules.Pile(k.Shape, k, k.Seed, 0), pile1 = AvalancheLookRules.Pile(k.Shape, k, k.Seed, 1);
            int[] tri = curb.Tri[AvalancheLookRules.ReliefBed];
            var bed = new AvaSurface(curb.Xz, curb.Lift, tri);
            var field = new SlideField(k);
            var frame = new SpineFrame(k.Shape);
            int inside = 0, bare = 0;
            for (float at = k.CrownM; at <= k.ToM; at += 2f)
                for (float side = -1f; side <= 1f; side += 0.05f)
                {
                    float2 p = frame.Point(at, side * AvalancheSlabRules.DepositFan * k.HalfCap);
                    if (field.At(p) < 0.35f)   // the crown face's foot stands this far inside the line
                        continue;
                    inside++;
                    if (!bed.TryHeight(p, out float lift) || lift <= 0f)
                        bare++;
                }
            Check(inside > 100 && bare <= 0.004f * inside, "AV-BS1", $"{where}: {bare} of {inside} points of the bed are bare");
            // the hem: every open edge of the bed ends in the ground
            var edges = new Dictionary<(int, int), int>();
            for (int i = 0; i + 2 < tri.Length; i += 3)
                for (int e = 0; e < 3; e++)
                {
                    int a = tri[i + e], b = tri[i + (e + 1) % 3];
                    edges.TryGetValue((math.min(a, b), math.max(a, b)), out int n);
                    edges[(math.min(a, b), math.max(a, b))] = n + 1;
                }
            int open = 0, floats = 0;
            foreach (KeyValuePair<(int, int), int> e in edges)
                if (e.Value == 1)
                {
                    open++;
                    if (curb.Lift[e.Key.Item1] > -0.1f || curb.Lift[e.Key.Item2] > -0.1f)
                        floats++;
                }
            Check(open > 20 && floats == 0, "AV-BS2", $"{where}: {floats} of {open} edges of the bed float over the ground");
            Check(curb.Tri[AvalancheLookRules.ReliefSlab].Length > 0 && curb.Tri[AvalancheLookRules.ReliefFace].Length > 0 && curb.Vertices <= AvalancheLookRules.ReliefVertexCap &&
                  pile.Vertices > 0 && pile.Vertices <= AvalancheLookRules.ReliefVertexCap && pile1.Vertices > 0 && pile1.Vertices < pile.Vertices, "AV-BS3",
                  $"{where}: curb and bed {curb.Vertices} vertices, pile {pile.Vertices} and {pile1.Vertices} (cap {AvalancheLookRules.ReliefVertexCap} each)");
            // the first stage: the start zone alone
            SlideLook first = k;
            first.ShownToM = k.FromM;
            ReliefPlan start = BowlCurb(first);
            float low = 0f;
            foreach (int i in start.Tri[AvalancheLookRules.ReliefBed])
                low = math.max(low, field.Locate(start.Xz[i]).x);
            Check(start.Tri[AvalancheLookRules.ReliefBed].Length > 0 && low < k.FromM + 2f && start.Vertices < curb.Vertices, "AV-BS3", $"{where}: the first stage draws down to {low:F0} m, the start zone ends at {k.FromM:F0}");
        }

        /// <summary>The share of the drawn bed's plan area (its triangles with a lift over 0) where the ground stands over it, and the most (m).</summary>
        private static float BedUnderGround(ReliefPlan curb, HostTerrain ter, float chordM, out float worst)
        {
            var hh = new HostHeight { T = ter };
            int[] tri = curb.Tri[AvalancheLookRules.ReliefBed];
            var y = new float[curb.Vertices];
            foreach (int i in tri)
                y[i] = AvalancheLookRules.PileGround(ref hh, curb.Xz[i], curb.Lift[i] >= curb.ChordFromM ? chordM : 0f) + curb.Lift[i];
            int probes = 0, under = 0;
            worst = 0f;
            for (int i = 0; i + 2 < tri.Length; i += 3)
            {
                int a = tri[i], b = tri[i + 1], c = tri[i + 2];
                if (curb.Lift[a] <= 0f || curb.Lift[b] <= 0f || curb.Lift[c] <= 0f)
                    continue;
                for (int u = 0; u < 3; u++)
                    for (int v = 0; u + v < 3; v++)
                    {
                        float3 w = new float3(u + 1f / 3f, v + 1f / 3f, 0f) / 3f;
                        w.z = 1f - w.x - w.y;
                        float gap = w.x * y[a] + w.y * y[b] + w.z * y[c] - ter.Sample(w.x * curb.Xz[a] + w.y * curb.Xz[b] + w.z * curb.Xz[c]);
                        probes++;
                        if (gap < 0f)
                            under++;
                        worst = math.min(worst, gap);
                    }
            }
            return under / (float)math.max(1, probes);
        }

        private static void BowlSlidePreview()
        {
            string dir = Environment.GetEnvironmentVariable("TB_BOWLSLIDE_DIR");
            if (string.IsNullOrEmpty(dir))
                return;
            Directory.CreateDirectory(dir);
            AvaTextures(dir, "after");
            byte[] raw = File.ReadAllBytes(Environment.GetEnvironmentVariable("TB_BOWLSLIDE_TERRAIN"));
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Environment.GetEnvironmentVariable("TB_BOWLSLIDE_TRAILS")));
            foreach (string pick in Environment.GetEnvironmentVariable("TB_BOWLSLIDE_SIZES").Split(' '))
            {
                string[] at = pick.Split(':');
                JsonElement row = doc.RootElement.GetProperty("rows").EnumerateArray().First(r => r.GetProperty("entity").GetString().StartsWith(at[0] + ":"));
                JsonElement[] pts = row.GetProperty("SkiTrailPoint").GetProperty("elements").EnumerateArray().ToArray();
                var spine = new TrailShape(pts.Length);
                for (int i = 0; i < pts.Length; i++)
                {
                    spine.Pos[i] = new float2(pts[i].GetProperty("m_X").GetInt32(), pts[i].GetProperty("m_Z").GetInt32()) / 100f;
                    spine.Width[i] = pts[i].GetProperty("m_Width").GetInt32() / 100f;
                }
                // a 1024 texel window (3.6 km) around the bowl, in world coordinates
                const int n = 1024;
                float2 mid = 0.5f * (spine.Pos[0] + spine.Pos[spine.Count - 1]);
                int2 lo = math.clamp((int2)math.round((mid + 7168f) / 3.5f) - n / 2, 0, 4096 - n);
                var ter = new HostTerrain(n) { Offset = new float3(7168f - 1.75f - 3.5f * lo.x, 0f, 7168f - 1.75f - 3.5f * lo.y) };
                for (int z = 0; z < n; z++)
                    Buffer.BlockCopy(raw, 2 * ((lo.y + z) * 4096 + lo.x), ter.H, 2 * z * n, 2 * n);
                BowlSlideScene(dir, $"bowl{at[0]}-size{at[1]}", ter, spine, byte.Parse(at[1]));
            }
        }

        private static void BowlSlideScene(string dir, string name, HostTerrain ter, TrailShape spine, byte size)
        {
            SlideLook k = BowlSlideLook(q => ter.Sample(q), spine, size, out float2[] path);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            ReliefPlan curb = BowlCurb(k), pile = AvalancheLookRules.Pile(k.Shape, k, k.Seed, 0);
            double ms = sw.Elapsed.TotalMilliseconds;
            float plain = BedUnderGround(curb, ter, 0f, out float w0), chord = BedUnderGround(curb, ter, AvalancheLookRules.BedCellM, out float w1);
            Console.WriteLine($"INFO  {name}: {SlidePathRules.Length(path):F0} m down, {k.Shape.Width[0]:F0} m wide, {ter.Sample(path[0]) - ter.Sample(path[path.Length - 1]):F0} m lower; curb and bed {curb.Vertices} " +
                              $"vertices, pile {pile.Vertices} (top {pile.TopM:F1} m), {ms:F0} ms; the ground over the bed: {plain:P1} ({w0:F2} m) on the plain drape, {chord:P1} ({w1:F2} m) with a chord of {AvalancheLookRules.BedCellM} m");
            var parts = new List<ObjPart>();
            AvaRelief(parts, "curb", curb, ter, new[] { "curb_slab_natural", "curb_face", null, "curb_bed" });
            AvaRelief(parts, "pile", pile, ter, new[] { null, null, "pile_blocks" });
            AvaObj(Path.Combine(dir, name + "-after.obj"), parts);
            AvaObj(Path.Combine(dir, name + "-before.obj"), new List<ObjPart>());
            AvaTerrain(dir, name, ter, curb.Xz);
            var frame = new SpineFrame(k.Shape);
            string P(float s)
            {
                float2 q = frame.Point(s, 0f);
                return string.Format(CultureInfo.InvariantCulture, "[{0:F2}, {1:F2}, {2:F2}]", q.x, ter.Sample(q), q.y);
            }
            float2 down = math.normalizesafe(frame.Point(k.ToM, 0f) - frame.Point(k.CrownM, 0f), new float2(0f, 1f));
            string js = string.Format(CultureInfo.InvariantCulture, "{{ \"name\": \"{0}\", \"halfWidth\": {1:F1}, \"down\": [{2:F4}, {3:F4}], ", name, 0.5f * k.Shape.Width[0], down.x, down.y) +
                        $"\"crown\": {P(k.CrownM)}, \"start\": {P(0.5f * (k.CrownM + k.FromM))}, \"track\": {P(0.5f * (k.FromM + k.HeadM))}, " +
                        $"\"deposit\": {P(0.5f * (k.HeadM + k.ToM))}, \"toe\": {P(k.ToM)}, \"middle\": {P(0.5f * (k.CrownM + k.ToM))} }}";
            foreach (string tag in new[] { "before", "after" })
                File.WriteAllText(Path.Combine(dir, $"{name}-{tag}.json"), js);
        }
    }
}
