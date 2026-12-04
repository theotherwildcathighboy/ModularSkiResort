// T6 (PLAN-1.1, the hub's trail map): the pure rules, TrailMapRules.cs. Cases TB-M1..TB-M6:
// - TB-M1 the box: square, around every point with the margin, centered, never under MinSizeM; no points = false
// - TB-M2 ToMap: corners map to 0 / MapUnits, north is up (a larger z is a smaller y), points outside clamp
// - TB-M3 Simplify: a straight line keeps its two ends, a corner is kept, the cap holds (tolerance doubles), tiny inputs pass through
// - TB-M4 Shade: flat ground is the flat digit, a slope facing northwest is lighter than one facing southeast, one digit per cell, bad
//         grids answer null
// - TB-M5 Stretches: runs of a bit as (first, last + 1) pairs, the count of segments, an edge run at either end
// - TB-M6 SnowMarks: thin meters and stretches only while some of the trail has snow; a trail bare end to end reads none; icy meters

using System.Collections.Generic;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void TrailMapTests()
        {
            MapBox();
            MapToMap();
            MapSimplify();
            MapShade();
            MapStretches();
            MapSnowMarks();
        }

        private static void MapBox()
        {
            const string W = "trail-map/TB-M1";
            Check(!TrailMapRules.Box(new List<float2>(), out _, out _), W, "no points: false");
            var pts = new List<float2> { new float2(0f, 0f), new float2(2000f, 500f) };
            Check(TrailMapRules.Box(pts, out float2 min, out float size), W, "two points: a box");
            Check(Near(size, 2000f * (1f + 2f * TrailMapRules.MarginShare), 0.01f), W, $"side = extent with the margin each side ({size})");
            Check(Near(min.x + size * 0.5f, 1000f, 0.01f) && Near(min.y + size * 0.5f, 250f, 0.01f), W, "centered on the content");
            Check(min.x < 0f && min.x + size > 2000f && min.y < 0f && min.y + size > 500f, W, "every point inside");
            var one = new List<float2> { new float2(10f, 10f), new float2(40f, 20f) };
            TrailMapRules.Box(one, out _, out float small);
            Check(Near(small, TrailMapRules.MinSizeM, 0.01f), W, "a short trail: never under MinSizeM");
        }

        private static void MapToMap()
        {
            const string W = "trail-map/TB-M2";
            float2 min = new float2(-500f, 100f);
            const float size = 1000f;
            int2 sw = TrailMapRules.ToMap(min, min, size);
            int2 ne = TrailMapRules.ToMap(min + size, min, size);
            Check(sw.x == 0 && sw.y == TrailMapRules.MapUnits, W, $"southwest corner = (0, MapUnits) ({sw})");
            Check(ne.x == TrailMapRules.MapUnits && ne.y == 0, W, $"northeast corner = (MapUnits, 0) ({ne})");
            int2 north = TrailMapRules.ToMap(new float2(0f, 900f), min, size), south = TrailMapRules.ToMap(new float2(0f, 200f), min, size);
            Check(north.y < south.y, W, "north is up: a larger z is a smaller y");
            int2 outside = TrailMapRules.ToMap(new float2(-9000f, 9000f), min, size);
            Check(outside.x == 0 && outside.y == 0, W, "outside the box clamps to the edge");
            Check(TrailMapRules.ToMap(new float2(1f, 1f), min, 0f).Equals(int2.zero), W, "a zero box: origin, no exception");
        }

        private static void MapSimplify()
        {
            const string W = "trail-map/TB-M3";
            var keep = new List<int>();
            var line = new float2[50];
            for (int i = 0; i < line.Length; i++)
                line[i] = new float2(i * 10f, 0f);
            TrailMapRules.Simplify(line, 1f, 64, keep);
            Check(keep.Count == 2 && keep[0] == 0 && keep[1] == 49, W, $"a straight line keeps its ends ({keep.Count})");
            var corner = new float2[21];
            for (int i = 0; i <= 10; i++)
                corner[i] = new float2(i * 10f, 0f);
            for (int i = 11; i <= 20; i++)
                corner[i] = new float2(100f, (i - 10) * 10f);
            TrailMapRules.Simplify(corner, 1f, 64, keep);
            Check(keep.Count == 3 && keep[1] == 10, W, $"an L keeps its corner ({string.Join(",", keep)})");
            var zig = new float2[400];
            for (int i = 0; i < zig.Length; i++)
                zig[i] = new float2(i * 5f, (i & 1) == 0 ? 0f : 20f);
            TrailMapRules.Simplify(zig, 1f, 32, keep);
            Check(keep.Count <= 32 && keep[0] == 0 && keep[keep.Count - 1] == 399, W, $"the cap holds with both ends ({keep.Count})");
            bool ascending = true;
            for (int i = 1; i < keep.Count; i++)
                ascending &= keep[i] > keep[i - 1];
            Check(ascending, W, "ascending indices");
            TrailMapRules.Simplify(new[] { new float2(1f, 1f) }, 1f, 8, keep);
            Check(keep.Count == 1 && keep[0] == 0, W, "one point passes through");
            TrailMapRules.Simplify(null, 1f, 8, keep);
            Check(keep.Count == 0, W, "null: none");
        }

        private static void MapShade()
        {
            const string W = "trail-map/TB-M4";
            const int cells = 4, n1 = cells + 1;
            var flat = new float[n1 * n1];
            string s = TrailMapRules.Shade(flat, cells, 10f);
            Check(s != null && s.Length == cells * cells, W, "one digit per cell");
            bool allFlat = true;
            for (int i = 0; s != null && i < s.Length; i++)
                allFlat &= s[i] - '0' == TrailMapRules.ShadeFlat;
            Check(allFlat, W, $"flat ground reads the flat digit {TrailMapRules.ShadeFlat}");
            // ground rising to the northwest faces the light (row 0 = north, column 0 = west)
            var nw = new float[n1 * n1];
            var se = new float[n1 * n1];
            for (int r = 0; r < n1; r++)
                for (int c = 0; c < n1; c++)
                {
                    nw[r * n1 + c] = (r + c) * 4f;          // lower to the north and west: faces northwest
                    se[r * n1 + c] = -(r + c) * 4f;         // higher to the north and west: faces southeast
                }
            string a = TrailMapRules.Shade(nw, cells, 10f), b = TrailMapRules.Shade(se, cells, 10f);
            Check(a != null && b != null && a[0] > b[0], W, $"a northwest face is lighter than a southeast one ({a?[0]} vs {b?[0]})");
            Check(a != null && a[0] - '0' > TrailMapRules.ShadeFlat && b[0] - '0' < TrailMapRules.ShadeFlat, W, "lit above flat, shaded below");
            Check(TrailMapRules.Shade(new float[3], cells, 10f) == null && TrailMapRules.Shade(flat, cells, 0f) == null, W, "a bad grid: null");
            Check(TrailMapRules.ShadeDigit(1f) == 9 && TrailMapRules.ShadeDigit(0f) == 0 && TrailMapRules.ShadeDigit(-1f) == 0, W, "digit range 0..9");
        }

        private static void MapStretches()
        {
            const string W = "trail-map/TB-M5";
            var runs = new List<int2>();
            int[] f = { 2, 2, 0, 0, 2, 0, 3, 2 };
            int n = TrailMapRules.Stretches(f, f.Length, 2, runs);
            Check(n == 5, W, $"five segments carry the bit ({n})");
            Check(runs.Count == 3 && runs[0].Equals(new int2(0, 2)) && runs[1].Equals(new int2(4, 5)) && runs[2].Equals(new int2(6, 8)), W,
                  "three runs, the first and the last at the edges");
            Check(TrailMapRules.Stretches(f, 3, 2, runs) == 2 && runs.Count == 1, W, "count limits the walk");
            Check(TrailMapRules.Stretches(null, 4, 2, runs) == 0 && runs.Count == 0, W, "null flags: none");
            Check(TrailMapRules.Permille(4, 8) == 500 && TrailMapRules.Permille(9, 8) == 1000 && TrailMapRules.Permille(1, 0) == 0, W, "permille");
        }

        private static void MapSnowMarks()
        {
            const string W = "trail-map/TB-M6";
            var scratch = new List<int2>();
            int bare = TrailSnowRules.SegBare, icy = TrailSnowRules.SegIcy;
            int[] f = { 0, bare, bare, 0, 0, bare | icy, icy, 0, 0, 0 };
            TrailMapRules.SnowMarks(f, f.Length, 12f, bare, icy, scratch, out int thinM, out int thinCount, out int icyM);
            Check(thinM == 36 && thinCount == 2, W, $"three thin segments of 12 m in two stretches ({thinM} m, {thinCount})");
            Check(icyM == 24, W, $"two icy segments ({icyM} m)");
            int[] allBare = { bare, bare, bare };
            TrailMapRules.SnowMarks(allBare, 3, 12f, bare, icy, scratch, out thinM, out thinCount, out icyM);
            Check(thinM == 0 && thinCount == 0 && icyM == 0, W, "bare end to end: no thin line (the open line says closed)");
            TrailMapRules.SnowMarks(new int[4], 4, 12f, bare, icy, scratch, out thinM, out thinCount, out icyM);
            Check(thinM == 0 && thinCount == 0 && icyM == 0, W, "full snow: none");
            TrailMapRules.SnowMarks(f, f.Length, 0f, bare, icy, scratch, out thinM, out _, out _);
            Check(thinM == 0, W, "no step: none");
        }
    }
}
