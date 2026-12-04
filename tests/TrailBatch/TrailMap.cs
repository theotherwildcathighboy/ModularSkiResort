// T6 (PLAN-1.1, the hub's trail map): the pure rules, TrailMapRules.cs. Cases TB-M1..TB-M6:
// - TB-M1 the box: square, around every point with the margin, centered, never under MinSizeM; no points = false
// - TB-M2 ToMap: corners map to 0 / MapUnits, north is up (a larger z is a smaller y), points outside clamp
// - TB-M3 Simplify: a straight line keeps its two ends, a corner is kept, the cap holds (tolerance doubles), tiny inputs pass through
// - TB-M4 Shade (wave 4, R1: three lights, a slope term, 12 tones x 3 bands in one base-36 character): flat ground is the flat tone in
//         the valley band; the four aspects at 25 degrees (northwest lighter than flat by a step, northeast and southwest at least 2 darker,
//         southeast darkest); the slope term is capped; bands follow height and a low-relief box is all valley; the character round trip;
//         bad grids answer null; the dead band keeps a 1 degree tilt flat; the 3 x 3 blur calms speckle; the run count at 96 cells stays
//         sane with the most common code left out (trailMapRules.ts draws it as the background)
// - TB-M7 Peak / PickSpots (R2 spot heights): a hill's top is the summit, ground that keeps rising past the box edge has none, flat ground
//         none; spots in priority order, apart, capped
// - TB-M5 Stretches: runs of a bit as (first, last + 1) pairs, the count of segments, an edge run at either end
// - TB-M6 SnowMarks: thin meters and stretches only while some of the trail has snow; a trail bare end to end reads none; icy meters

using System;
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
            MapSpots();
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

        // One cell's tone step and band from a Shade character.
        private static int ToneOf(char ch) => TrailMapRules.ShadeCode(ch) / TrailMapRules.ShadeBands;
        private static int BandOfChar(char ch) => TrailMapRules.ShadeCode(ch) % TrailMapRules.ShadeBands;

        // A plane over a cells x cells grid of 10 m cells, rising `deg` degrees toward the plan direction `up` (x east, y north).
        private static float[] Plane(int cells, float deg, float2 up)
        {
            int n1 = cells + 1;
            var h = new float[n1 * n1];
            float g = math.tan(math.radians(deg));
            float2 u = math.normalizesafe(up);
            for (int r = 0; r < n1; r++)
                for (int c = 0; c < n1; c++)
                    h[r * n1 + c] = g * 10f * (u.x * c - u.y * r);   // row r lies r x 10 m south of the north edge
            return h;
        }

        private static void MapShade()
        {
            const string W = "trail-map/TB-M4";
            const int cells = 4, n1 = cells + 1;
            var flat = new float[n1 * n1];
            string s = TrailMapRules.Shade(flat, cells, 10f);
            Check(s != null && s.Length == cells * cells, W, "one character per cell");
            bool allFlat = true;
            for (int i = 0; s != null && i < s.Length; i++)
                allFlat &= ToneOf(s[i]) == TrailMapRules.ShadeFlatTone && BandOfChar(s[i]) == 0;
            Check(allFlat, W, $"flat ground reads the flat tone {TrailMapRules.ShadeFlatTone} in the valley band: {s?[0]}");
            Check(TrailMapRules.ShadeFlatTone == TrailMapRules.ToneStep(TrailMapRules.ToneFlat) && TrailMapRules.ShadeTones == 12 &&
                  TrailMapRules.ShadeBands == 3 && TrailMapRules.ShadeFlatTone == 9, W,
                  "the decode constants trailMapRules.ts mirrors (SHADE_TONES 12, SHADE_BANDS 3, SHADE_FLAT_TONE 9; test-hub-rules T-map.3)");
            Check(Near(TrailMapRules.Relief(math.SQRT2 * 0.5f, math.SQRT2 * 0.5f, math.SQRT2 * 0.5f, 0f), TrailMapRules.ToneFlat, 1e-5f), W,
                  "Relief of flat ground = ToneFlat");
            // the four aspects at 25 degrees: the face looks the way the ground falls (a northwest face rises to the southeast)
            int Aspect(float2 faces)
            {
                string t = TrailMapRules.Shade(Plane(cells, 25f, -faces), cells, 10f);
                return t == null ? -1 : ToneOf(t[5]);
            }
            int nw = Aspect(new float2(-1f, 1f)), ne = Aspect(new float2(1f, 1f)), sw = Aspect(new float2(-1f, -1f)), se = Aspect(new float2(1f, -1f));
            int f0 = TrailMapRules.ShadeFlatTone;
            Console.WriteLine($"INFO  {W}: tone steps at 25 degrees: northwest {nw}, northeast {ne}, southwest {sw}, southeast {se}, flat {f0}");
            Check(nw > f0, W, $"a 25 degree northwest face is lighter than flat ({nw} vs {f0})");
            Check(ne <= f0 - 2 && sw <= f0 - 2, W, $"northeast and southwest faces read (at least 2 steps darker; one light gave them flat): {ne}, {sw}");
            Check(ne == sw, W, $"northeast and southwest are symmetric about the 315 degree light: {ne} / {sw}");
            Check(se < ne && se <= f0 - 4, W, $"southeast is the darkest aspect: {se}");
            // the slope term: steeper reads darker whatever the aspect, capped at ToneSlopeCapDeg
            float r40 = TrailMapRules.Relief(1f, 1f, 1f, 40f), r70 = TrailMapRules.Relief(1f, 1f, 1f, 70f), r20 = TrailMapRules.Relief(1f, 1f, 1f, 20f);
            Check(r20 > r40 && Near(r40, r70, 1e-6f), W, $"the slope term darkens up to {TrailMapRules.ToneSlopeCapDeg} degrees, not past it ({r20:F3}, {r40:F3}, {r70:F3})");
            Check(TrailMapRules.Relief(0f, 0f, 0f, 90f) == 0f && TrailMapRules.Relief(1f, 1f, 1f, 0f) == 1f, W, "Relief clamps to 0..1");
            // the character round trip: 36 codes, '0'..'9' then 'a'..'z'
            bool trip = true;
            for (int t = 0; t < TrailMapRules.ShadeTones; t++)
                for (int band = 0; band < TrailMapRules.ShadeBands; band++)
                {
                    char ch = TrailMapRules.ShadeChar(t, band);
                    trip &= ToneOf(ch) == t && BandOfChar(ch) == band;
                }
            Check(trip && TrailMapRules.ShadeChar(0, 0) == '0' && TrailMapRules.ShadeChar(11, 2) == 'z' && TrailMapRules.ShadeCode('#') == -1, W,
                  "tone x 3 + band in base 36 round-trips; '0' darkest valley, 'z' lightest summit");
            Check(TrailMapRules.ToneStep(2f) == TrailMapRules.ShadeTones - 1 && TrailMapRules.ToneStep(-1f) == 0, W, "steps clamp to 0..11");
            // bands: a 300 m rise over the grid puts the south row low, the north row high; a 12 m rise is all valley
            var rise = Plane(cells, 0f, new float2(0f, 1f));
            for (int r = 0; r < n1; r++)
                for (int c = 0; c < n1; c++)
                    rise[r * n1 + c] = (cells - r) * 75f;
            string rs = TrailMapRules.Shade(rise, cells, 1000f);
            Check(rs != null && BandOfChar(rs[0]) == 2 && BandOfChar(rs[cells * cells - 1]) == 0, W,
                  $"bands follow height: the north row summit (2), the south row valley (0): {rs?[0]} / {rs?[cells * cells - 1]}");
            var low = new float[n1 * n1];
            for (int i = 0; i < low.Length; i++)
                low[i] = (i % n1) * 5f;   // 20 m across
            string ls = TrailMapRules.Shade(low, cells, 1000f);
            bool allValley = true;
            for (int i = 0; ls != null && i < ls.Length; i++)
                allValley &= BandOfChar(ls[i]) == 0;
            Check(allValley, W, $"a box with 20 m of relief is all valley (the bands span at least {TrailMapRules.BandMinReliefM} m)");
            Check(TrailMapRules.Shade(new float[3], cells, 10f) == null && TrailMapRules.Shade(flat, cells, 0f) == null, W, "a bad grid: null");
            // the dead band: a 1 degree tilt in six directions stays flat; 10 degrees toward / away from the light leaves it
            bool bandFlat = true;
            foreach (float2 dir in new[] { new float2(1f, 0f), new float2(-1f, 0f), new float2(0f, 1f), new float2(0f, -1f), new float2(-1f, 1f), new float2(1f, -1f) })
            {
                string ts = TrailMapRules.Shade(Plane(cells, 1f, dir), cells, 10f);
                for (int i = 0; ts != null && i < ts.Length; i++)
                    bandFlat &= ToneOf(ts[i]) == f0;
            }
            Check(bandFlat, W, "a 1 degree tilt in six directions stays flat (dead band)");
            string tw = TrailMapRules.Shade(Plane(cells, 10f, new float2(1f, -1f)), cells, 10f), aw = TrailMapRules.Shade(Plane(cells, 10f, new float2(-1f, 1f)), cells, 10f);
            Check(tw != null && aw != null && ToneOf(aw[5]) < f0 && ToneOf(tw[5]) >= f0, W,
                  $"a 10 degree face away from the light leaves the dead band; one toward it does not go darker ({tw?[5]} / {aw?[5]})");
            // the blur: noisy flat ground (per-corner noise of +-1 m on 10 m cells) leaves far fewer odd cells than the unblurred steps
            const int nc = 32, nn1 = nc + 1;
            var noisy = new float[nn1 * nn1];
            for (int i = 0; i < noisy.Length; i++)
                noisy[i] = (Hash01(i) - 0.5f) * 2f;
            string blurred = TrailMapRules.Shade(noisy, nc, 10f);
            // speckle = neighbors (east and south) in different steps. The slope term darkens this noise evenly (about a third of a step:
            // a bias, not speckle), which parks the blurred mean near a step edge, so the bar is 2x here (the one-light digits made 4x)
            var raw = new int[nc * nc];
            for (int r = 0; r < nc; r++)
                for (int c = 0; c < nc; c++)
                    raw[r * nc + c] = TrailMapRules.ToneStep(math.saturate(RawTone(noisy, nn1, r, c, 10f)));
            int edgeBlur = 0, edgeRaw = 0;
            for (int r = 0; r < nc; r++)
                for (int c = 0; c < nc; c++)
                {
                    if (c + 1 < nc && ToneOf(blurred[r * nc + c]) != ToneOf(blurred[r * nc + c + 1])) edgeBlur++;
                    if (r + 1 < nc && ToneOf(blurred[r * nc + c]) != ToneOf(blurred[(r + 1) * nc + c])) edgeBlur++;
                    if (c + 1 < nc && raw[r * nc + c] != raw[r * nc + c + 1]) edgeRaw++;
                    if (r + 1 < nc && raw[r * nc + c] != raw[(r + 1) * nc + c]) edgeRaw++;
                }
            Check(edgeRaw > 200 && edgeBlur * 2 < edgeRaw, W, $"the 3 x 3 blur calms speckle: {edgeBlur} step edges blurred vs {edgeRaw} raw ({nc} x {nc} noisy flat ground)");
            // the rect count: runs of equal characters (the most common one left out: the map's background), 48 vs 96 cells
            int r48 = ShadeRunCount(48), r96 = ShadeRunCount(96);
            Console.WriteLine($"INFO  trail-map/TB-M4: synthetic mountain over a plain, 3.2 km box: {r48} terrain rects at 48 cells, {r96} at 96 (merged across rows)");
            Check(r96 > 0 && r96 <= 2000, W, $"96-cell terrain rect count stays sane ({r96}, cap 2000; the research mock read 1,525)");
        }

        private static void MapSpots()
        {
            const string W = "trail-map/TB-M7";
            const int n1 = 9;
            var hill = new float[n1 * n1];
            for (int r = 0; r < n1; r++)
                for (int c = 0; c < n1; c++)
                    hill[r * n1 + c] = 100f - 10f * (math.abs(r - 3) + math.abs(c - 5));   // top at row 3, column 5
            Check(TrailMapRules.Peak(hill, n1, out int at) && at == 3 * n1 + 5, W, $"a hill's top is the summit (index {at})");
            var ramp = new float[n1 * n1];
            for (int r = 0; r < n1; r++)
                for (int c = 0; c < n1; c++)
                    ramp[r * n1 + c] = 20f * c;   // keeps rising to the east edge
            Check(!TrailMapRules.Peak(ramp, n1, out int _), W, "ground that keeps rising past the box edge: no summit");
            Check(!TrailMapRules.Peak(new float[n1 * n1], n1, out int _), W, "flat ground: no summit");
            var bump = new float[n1 * n1];
            bump[4 * n1 + 4] = TrailMapRules.PeakMinReliefM * 0.5f;
            Check(!TrailMapRules.Peak(bump, n1, out int _) && !TrailMapRules.Peak(null, n1, out int _), W, $"a bump under {TrailMapRules.PeakMinReliefM} m, or no grid: none");
            var keep = new List<int>();
            var spots = new List<int2> { new int2(500, 200), new int2(300, 900), new int2(520, 230), new int2(800, 400), new int2(100, 100) };
            TrailMapRules.PickSpots(spots, keep);
            Check(keep.Count == TrailMapRules.SpotCap && keep[0] == 0 && keep[1] == 1 && keep[2] == 3, W,
                  $"priority order, a spot within {TrailMapRules.SpotApartU} units of a kept one left out, capped at {TrailMapRules.SpotCap}: {string.Join(", ", keep)}");
            TrailMapRules.PickSpots(null, keep);
            Check(keep.Count == 0, W, "no candidates: none");
        }

        private static float Hash01(int i)
        {
            uint x = (uint)i * 2654435761u;
            x ^= x >> 15;
            x *= 2246822519u;
            x ^= x >> 13;
            return (x & 0xFFFFFF) / (float)0x1000000;
        }

        private static float RawTone(float[] h, int n1, int r, int c, float cellM)
        {
            float nw = h[r * n1 + c], ne = h[r * n1 + c + 1], sw = h[(r + 1) * n1 + c], se = h[(r + 1) * n1 + c + 1];
            float dzdx = ((ne + se) - (nw + sw)) * 0.5f / cellM, dzdy = ((nw + ne) - (sw + se)) * 0.5f / cellM;
            return TrailMapRules.ReliefOfGradient(dzdx, dzdy);
        }

        // Smooth value noise on a lattice (bilinear with smoothstep): the synthetic terrain of the rect-count check.
        private static float Noise(float x, float z, int seed)
        {
            int x0 = (int)math.floor(x), z0 = (int)math.floor(z);
            float fx = x - x0, fz = z - z0;
            fx = fx * fx * (3f - 2f * fx);
            fz = fz * fz * (3f - 2f * fz);
            float a = Hash01(x0 * 73856093 ^ z0 * 19349663 ^ seed), b = Hash01((x0 + 1) * 73856093 ^ z0 * 19349663 ^ seed);
            float c = Hash01(x0 * 73856093 ^ (z0 + 1) * 19349663 ^ seed), d = Hash01((x0 + 1) * 73856093 ^ (z0 + 1) * 19349663 ^ seed);
            return math.lerp(math.lerp(a, b, fx), math.lerp(c, d, fx), fz);
        }

        // A 3.2 km box: a ridged mountain with noise over the north two thirds, a nearly flat plain (+-0.4 m noise) over the south third.
        private static float SyntheticHeight(float x, float z)
        {
            float u = x / 3200f, v = z / 3200f;   // v 0 = north
            float mountain = 0f, amp = 380f, f = 3f;
            for (int o = 0; o < 4; o++)
            {
                mountain += amp * Noise(u * f, v * f, 11 * o + 3);
                amp *= 0.5f;
                f *= 2f;
            }
            float rise = math.saturate((0.66f - v) / 0.3f);
            float plain = 0.4f * Noise(u * 40f, v * 40f, 99);
            return plain + rise * rise * (mountain - 100f);
        }

        private static int ShadeRunCount(int cells)
        {
            int n1 = cells + 1;
            float cellM = 3200f / cells;
            var h = new float[n1 * n1];
            for (int r = 0; r < n1; r++)
                for (int c = 0; c < n1; c++)
                    h[r * n1 + c] = SyntheticHeight(c * cellM, r * cellM);
            string s = TrailMapRules.Shade(h, cells, cellM);
            // rects as the map draws them (trailMapRules.shadeRuns): the most common character is the background, equal characters per row
            // merged, then a run equal to the one above merged down into a taller rect
            var counts = new Dictionary<char, int>();
            foreach (char ch in s)
                counts[ch] = counts.TryGetValue(ch, out int k) ? k + 1 : 1;
            char mode = '\0';
            foreach (KeyValuePair<char, int> kv in counts)
                if (mode == '\0' || kv.Value > counts[mode] || (kv.Value == counts[mode] && kv.Key < mode))
                    mode = kv.Key;
            int rects = 0;
            var above = new HashSet<(int, int, int)>();
            for (int r = 0; r < cells; r++)
            {
                var row = new HashSet<(int, int, int)>();
                for (int c = 0; c < cells;)
                {
                    int d = s[r * cells + c], e = c + 1;
                    while (e < cells && s[r * cells + e] == d)
                        e++;
                    if (d != mode)
                    {
                        row.Add((c, e, d));
                        if (!above.Contains((c, e, d)))
                            rects++;
                    }
                    c = e;
                }
                above = row;
            }
            return rects;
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
