// The slide's path down the slope (SlidePathRules) on the ground of two real cities, and the slide drawn on it.
//   AV-P1  the path against the fall line on 14 real trails of two cities (data/slide-terrain.json.gz: their points and the terrain
//          around them): median under 10 degrees, 95th percentile under 25 on each city. Fault fixture: the trails' own spines fail it.
//   AV-P2  a bench and a cat track across the slope do not turn the slide along themselves; small gullies do not make it zigzag.
//   AV-P3  a trail drawn uphill: the slide starts at the higher end and runs down.
//   AV-P4  the end: flat ground, a rise, the length asked for; a longer walk starts as a shorter one; a saved slide walks the same line.
//   AV-P5  Span: the trails the debris reaches, and how far; Legacy: debris saved without a record.
//   AV-P6  the drawn slide: a ribbon finds its place in the slide's frame, and the bed is drawn everywhere, once: on the trail by the
//          ribbon, off it by the curb's bed.
// TB_SLIDEPATH_DIR=<dir>: writes the paths as paths.json for the pictures.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private sealed class SlideSite
        {
            public string Map;
            public int Trail, Kind, Cols, Rows;
            public TrailShape Shape;
            public float CellM, MinX, MinZ;
            public float[] H;

            public float Height(float2 p)
            {
                float fx = math.clamp((p.x - MinX) / CellM, 0f, Cols - 1.001f), fz = math.clamp((p.y - MinZ) / CellM, 0f, Rows - 1.001f);
                int c = (int)fx, r = (int)fz;
                float a = fx - c, b = fz - r;
                return math.lerp(math.lerp(H[r * Cols + c], H[r * Cols + c + 1], a), math.lerp(H[(r + 1) * Cols + c], H[(r + 1) * Cols + c + 1], a), b);
            }
        }

        private static List<SlideSite> SlideSites()
        {
            var sites = new List<SlideSite>();
            using (var gz = new GZipStream(File.OpenRead(Path.Combine(FindRepoRoot(), "tests", "TrailBatch", "data", "slide-terrain.json.gz")), CompressionMode.Decompress))
            using (JsonDocument doc = JsonDocument.Parse(gz))
                foreach (JsonElement e in doc.RootElement.EnumerateArray())
                {
                    int[] pts = e.GetProperty("points").EnumerateArray().Select(v => v.GetInt32()).ToArray();
                    var s = new SlideSite
                    {
                        Map = e.GetProperty("map").GetString(), Trail = e.GetProperty("trail").GetInt32(), Kind = e.GetProperty("kind").GetInt32(),
                        Cols = e.GetProperty("cols").GetInt32(), Rows = e.GetProperty("rows").GetInt32(), CellM = e.GetProperty("cellM").GetSingle(),
                        MinX = e.GetProperty("minX").GetSingle(), MinZ = e.GetProperty("minZ").GetSingle(), Shape = new TrailShape(pts.Length / 3),
                    };
                    for (int i = 0; i < s.Shape.Count; i++)
                    {
                        s.Shape.Pos[i] = new float2(pts[3 * i], pts[3 * i + 1]) / 100f;
                        s.Shape.Width[i] = pts[3 * i + 2] / 100f;
                    }
                    // row by row the change to the cell before; a row's first cell against the row above
                    int[] d = e.GetProperty("delta").EnumerateArray().Select(v => v.GetInt32()).ToArray();
                    var dm = new int[d.Length];
                    for (int i = 0; i < d.Length; i++)
                        dm[i] = d[i] + (i % s.Cols > 0 ? dm[i - 1] : i > 0 ? dm[i - s.Cols] : 0);
                    s.H = dm.Select(v => v / 10f).ToArray();
                    sites.Add(s);
                }
            return sites;
        }

        private static float2 SlideRelease(SlideSite s, out float2 a, out float2 b)
        {
            TrailProfile p = TrailRules.Profile(s.Shape, s.Height);
            float[] arc = TrailRules.Arc(s.Shape.Pos);
            a = TrailRules.PointAt(s.Shape.Pos, arc, p.SteepFromM);
            b = TrailRules.PointAt(s.Shape.Pos, arc, p.SteepToM);
            return SlidePathRules.Release(s.Height, a, b);
        }

        private static (float med, float p95) Spread(List<float> a)
        {
            a.Sort();
            return (a[a.Count / 2], a[(int)(0.95f * a.Count)]);
        }

        private static void SlidePathTests()
        {
            const float cap = SlidePathRules.StartZoneM + HazardSlideRules.RunoutMaxM, window = 12f;
            List<SlideSite> sites = SlideSites();
            var export = new List<object>();
            int uphill = 0;
            foreach (IGrouping<string, SlideSite> map in sites.GroupBy(s => s.Map))
            {
                var path = new List<float>();
                var spine = new List<float>();
                var fine = new List<float>();
                foreach (SlideSite s in map)
                {
                    float2 rel = SlideRelease(s, out float2 a, out float2 b);
                    float2[] q = SlidePathRules.Path(s.Height, rel, cap);
                    Check(q != null, "AV-P1", $"{s.Map} trail {s.Trail}: a slide runs from its start zone");
                    if (q == null)
                        continue;
                    path.AddRange(SlidePathRules.Angles(s.Height, q, window, 5f, SlidePathRules.FlatGrade));
                    fine.AddRange(SlidePathRules.Angles(s.Height, q, 20f, 5f, SlidePathRules.FlatGrade));
                    // the trail's own spine over the same stretch: where the slides ran before
                    TrailProfile p = TrailRules.Profile(s.Shape, s.Height);
                    float[] arc = TrailRules.Arc(s.Shape.Pos);
                    var line = new List<float2>();
                    for (float d = p.SteepFromM; d <= math.min(p.LengthM, p.SteepFromM + SlidePathRules.Length(q)); d += 4f)
                        line.Add(TrailRules.PointAt(s.Shape.Pos, arc, d));
                    if (line.Count > 2)
                        spine.AddRange(SlidePathRules.Angles(s.Height, line.ToArray(), window, 5f, SlidePathRules.FlatGrade));
                    if (s.Height(b) > s.Height(a) + 1f)
                    {
                        uphill++;
                        Check(s.Height(rel) > s.Height(a) && s.Height(q[q.Length - 1]) < s.Height(rel) - 5f, "AV-P3",
                            $"{s.Map} trail {s.Trail} is drawn uphill: its slide starts at the higher end and ends {s.Height(rel) - s.Height(q[q.Length - 1]):F0} m lower");
                    }
                    float drop = s.Height(q[0]) - s.Height(q[q.Length - 1]);
                    float half = SlidePathRules.HalfWidth(AvalancheSlabRules.DepositHalfCap(SlidePathRules.Length(q)), 0.5f * s.Shape.Width[0]);
                    export.Add(new { map = s.Map, trail = s.Trail, half, drop, path = q.SelectMany(v => new[] { v.x, v.y }).ToArray() });
                }
                (float med, float p95) now = Spread(path), old = Spread(spine), wide = Spread(fine);
                Check(now.med < 10f && now.p95 < 25f, "AV-P1",
                    $"{map.Key}: the slides of {map.Count()} trails run {now.med:F1} degrees off the fall line in the median, {now.p95:F1} at the 95th percentile (want under 10 " +
                    $"and 25; over +-20 m of ground {wide.med:F1} and {wide.p95:F1})");
                Check(!(old.med < 10f && old.p95 < 25f), "AV-P1", $"FAULT FIXTURE: {map.Key}'s trail spines are {old.med:F1} and {old.p95:F1} degrees off and fail the gate");
            }
            Check(uphill > 0, "AV-P3", $"the sites hold {uphill} trail(s) drawn uphill");
            string dir = Environment.GetEnvironmentVariable("TB_SLIDEPATH_DIR");
            if (!string.IsNullOrEmpty(dir))
                File.WriteAllText(Path.Combine(dir, "paths.json"), JsonSerializer.Serialize(export));
            SlidePathGround();
            SlidePathEnds();
            SlidePathSpans();
            foreach (SlideSite s in sites)
                SlidePathDrawn(s);
        }

        private static float MostOff(float2[] q, float2 way)
        {
            float most = 0f;
            for (int i = 1; i < q.Length; i++)
                most = math.max(most, AvalancheSlabRules.AngleDeg(q[i] - q[i - 1], way));
            return most;
        }

        private static void SlidePathGround()
        {
            // an even 50 % slope down +x; a flat track cut into it runs across and falls 8 % along itself
            foreach (float w in new[] { 6f, 10f, 14f })
            {
                Func<float2, float> track = p =>
                {
                    float c = 100f + p.y * 0.08f / 0.5f, u = p.x - c;
                    float even = math.abs(u) <= 0.5f * w ? 0f : math.abs(u) <= w ? 2f * (math.abs(u) - 0.5f * w) * math.sign(u) : u;
                    return 500f - 0.5f * (c + even);
                };
                float2[] q = SlidePathRules.Walk(track, new float2(20f, 0f), 250f);
                float off = MostOff(q, new float2(1f, 0f)), side = math.abs(q[q.Length - 1].y);
                Check(off < 10f && side < 5f, "AV-P2", $"a {w:F0} m track across the slope turns the slide by {off:F1} degrees at most, {side:F1} m beside the straight way after 250 m");
            }
            Func<float2, float> gullies = p => 500f - 0.5f * p.x + 0.8f * math.sin(p.y / 5f) * math.sin(p.x / 8f);
            float2[] g = SlidePathRules.Walk(gullies, new float2(0f, 7f), 300f);
            Check(MostOff(g, new float2(1f, 0f)) < 8f, "AV-P2", $"gullies 0.8 m deep and 15 m apart turn the slide by {MostOff(g, new float2(1f, 0f)):F1} degrees at most");
            // a real valley turns it: a slope down +x that runs into a valley falling along +y
            Func<float2, float> valley = p => 500f - 0.3f * p.y + 0.004f * (p.x - 150f) * (p.x - 150f);
            float2[] v = SlidePathRules.Walk(valley, new float2(20f, 0f), 400f);
            float end = AvalancheSlabRules.AngleDeg(v[v.Length - 1] - v[v.Length - 6], new float2(0f, 1f));
            Check(end < 15f, "AV-P2", $"a valley leads the slide down along itself ({end:F0} degrees off its line at the end)");
        }

        private static void SlidePathEnds()
        {
            Func<float2, float> flatAfter = p => 500f - 0.5f * math.min(p.x, 120f) - 0.05f * math.max(0f, p.x - 120f);
            float2[] q = SlidePathRules.Path(flatAfter, float2.zero, 330f);
            float len = SlidePathRules.Length(q);
            Check(len > 120f && len < 165f, "AV-P4", $"flat ground 120 m below ends the slide after {len:F0} m (one flat window past it)");
            Func<float2, float> bank = p => 500f - 0.5f * math.min(p.x, 100f) + 0.5f * math.max(0f, p.x - 100f);
            float up = SlidePathRules.Length(SlidePathRules.Path(bank, float2.zero, 330f));
            Check(up > 95f && up < 125f, "AV-P4", $"a bank 100 m below stops the slide after {up:F0} m");
            Func<float2, float> even = p => 500f - 0.5f * p.x;
            Check(Near(SlidePathRules.Length(SlidePathRules.Path(even, float2.zero, 330f)), 330f, 0.1f) && SlidePathRules.Path(p => 500f, float2.zero, 330f) == null, "AV-P4",
                "an even slope runs the whole length; on flat ground there is no slide");
            Func<float2, float> rough = p => 500f - 0.4f * p.x - 0.1f * p.y + 5f * math.sin(p.x / 40f) * math.cos(p.y / 50f);
            float2[] a = SlidePathRules.Walk(rough, new float2(3f, 4f), 120f), b = SlidePathRules.Walk(rough, new float2(3f, 4f), 400f);
            float apart = 0f;
            for (int i = 0; i < a.Length; i++)
                apart = math.max(apart, math.distance(a[i], b[i]));
            float2[] made = SlidePathRules.Path(rough, new float2(3f, 4f), 330f), saved = SlidePathRules.Saved(rough, new float2(3f, 4f), SlidePathRules.Length(made));
            Check(apart < 1e-3f && made.Length == saved.Length && math.distance(made[made.Length - 1], saved[saved.Length - 1]) < 0.02f, "AV-P4",
                $"a longer walk starts as a shorter one ({apart:F4} m apart), and a saved slide walks the same line again");
        }

        private static void SlidePathSpans()
        {
            Func<float2, float> even = p => 500f - 0.5f * p.x;
            float2[] q = SlidePathRules.Path(even, float2.zero, 200f);
            TrailShape along = TrailRules.Line(new float2(-50f, 0f), new float2(350f, 0f), 30f), across = TrailRules.Line(new float2(150f, -200f), new float2(150f, 200f), 30f),
                       beside = TrailRules.Line(new float2(-50f, 60f), new float2(350f, 60f), 30f), past = TrailRules.Line(new float2(260f, -100f), new float2(260f, 100f), 30f);
            Check(SlidePathRules.Span(along, q, 20f, out float from, out float to) && from > 5f && from < 50f && to > 250f && to < 290f, "AV-P5",
                $"the slide's own trail is covered from {from:F0} to {to:F0} m (the slide lies at 50-250 m, 20 m wide each way)");
            Check(SlidePathRules.Span(across, q, 20f, out from, out to) && Near(0.5f * (from + to), 200f, 2f) && to - from > 50f && to - from < 80f, "AV-P5",
                $"a trail across it is covered from {from:F0} to {to:F0} m, where the slide crosses");
            Check(!SlidePathRules.Span(beside, q, 20f, out _, out _) && !SlidePathRules.Span(past, q, 20f, out _, out _), "AV-P5",
                "a trail beside the slide and one below its end stay open");
            // debris of an older version: 80-180 m along a trail that runs down the slope at an angle
            TrailShape slant = TrailRules.Line(float2.zero, new float2(300f, 170f), 40f);
            SlidePathRules.Legacy(even, slant, 80f, 180f, out float2 rel, out float len, out float half);
            float2[] old = SlidePathRules.Saved(even, rel, len);
            Check(Near(math.length(rel), 50f, 0.5f) && Near(len, 130f, 0.5f) && half >= 8f && half <= 25f && Near(old[old.Length - 1].y, rel.y, 0.5f), "AV-P5",
                $"debris saved at 80-180 m without a record: a slide from {math.length(rel):F0} m along the trail, {len:F0} m straight down the slope, {2f * half:F0} m wide");
        }

        /// <summary>The slide of one real trail as the game draws it: the ribbon's bed on the trail, the curb's bed off it.</summary>
        private static void SlidePathDrawn(SlideSite s)
        {
            float2[] q = SlidePathRules.Path(s.Height, SlideRelease(s, out _, out _), SlidePathRules.StartZoneM + HazardSlideRules.RunoutMaxM);
            float len = SlidePathRules.Length(q), half = SlidePathRules.HalfWidth(AvalancheSlabRules.DepositHalfCap(len), 0.5f * s.Shape.Width[0]);
            SlideLook k = SlideLook.Of(SlidePathRules.AboveM + SlidePathRules.ZoneOf(len), SlidePathRules.AboveM + len);
            k.Shape = SlidePathRules.Frame(q, half);
            k.HalfCapM = half / AvalancheSlabRules.DepositFan;
            k.Seed = 77u;
            k.Over = new[] { s.Shape };
            var frame = new SpineFrame(k.Shape);
            var field = new SlideField(k);
            Check(Near(k.CrownM, SlidePathRules.AboveM, 0.01f) && math.distance(frame.Point(k.CrownM, 0f), q[0]) < 0.05f, "AV-P6",
                $"{s.Map} trail {s.Trail}: the crown lies on the release point");
            // the ribbon's place in the slide's frame, over the whole slide
            float worst = 0f;
            int folded = 0, probes = 0;
            for (float at = k.CrownM; at <= k.ToM; at += 6f)
                for (float side = -0.9f; side <= 0.91f; side += 0.45f)
                {
                    float2 p = field.Locate(frame.Point(at, side * half));
                    float miss = math.distance(p, new float2(at, side * half));
                    probes++;
                    if (miss > 0.5f)
                        folded++;
                    else
                        worst = math.max(worst, miss);
                }
            Check(folded <= 0.03f * probes, "AV-P6",
                $"{s.Map} trail {s.Trail}: a ribbon finds its place in the slide's frame ({folded} of {probes} probes lie in a tight bend's fold, the others within {worst:F2} m)");
            // the bed: each point well inside the slide is drawn by the trail's ribbon or by the curb's bed
            RibbonPlan ribbon = TrailRibbonRules.Lay(s.Shape, _ => Seg(0.9f, groomed: false), null, 5u, k);
            ReliefPlan curb = AvalancheLookRules.Curb(k.Shape, k, k.Seed, p => AvalancheLookRules.Covered(k.Over, p));
            int[][] tris = TrailRibbonRules.Triangles(ribbon, false);
            var on = new AvaSurface(ribbon.Xz, ribbon.Lift, tris[TrailRibbonRules.SurfaceDebris]);
            var off = new AvaSurface(curb.Xz, curb.Lift, curb.Tri[AvalancheLookRules.ReliefBed]);
            int inside = 0, none = 0, onTrail = 0, outside = 0;
            for (float at = k.CrownM + 3f; at <= k.ToM - 6f; at += 3f)
                for (float side = -0.95f; side <= 0.96f; side += 0.19f)
                {
                    float2 p = frame.Point(at, side * half);
                    if (field.At(p) < 1.5f)
                        continue;
                    inside++;
                    bool a = on.TryHeight(p, out _), b = off.TryHeight(p, out float lift) && lift > 0f;
                    if (a)
                        onTrail++;
                    if (b && !a)
                        outside++;
                    if (!a && !b)
                        none++;
                }
            Check(inside > 60 && none <= 0.02f * inside, "AV-P6",
                $"{s.Map} trail {s.Trail}: {len:F0} m x {2f * half:F0} m of slide, {100f * onTrail / inside:F0} % of its bed on the trail's ribbon, {100f * outside / inside:F0} % off it, {none} of {inside} points undrawn");
        }
    }
}
