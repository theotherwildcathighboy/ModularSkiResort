// Pure rules of the hub's trail map and the run rows' snow marks.
// * Box: the square the map shows, around every trail and lift (a margin each side, never smaller than MinSizeM).
// * ToMap: a plan coordinate in map units, 0..MapUnits (the SVG view box of TrailMap.tsx), x right, z down the page (north up).
// * Simplify: Douglas-Peucker on a spine or an outline, with a point cap (the binding stays small).
// * Shade: the terrain under the trails, one base-36 character per
//   cell = tone x ShadeBands + band. Tone (0 dark .. ShadeTones - 1 light) is the Relief of three lights from the northwest quadrant (315
//   degrees weight 0.5, 270 and 0 degrees 0.25 each, all at 45 degrees up) minus a slope term (steep reads darker whatever its aspect,
//   capped at ToneSlopeCapDeg so a cliff face does not go black), one 3 x 3 blur, then steps centered on flat ground (ShadeFlatTone, a
//   dead band of half a step around it). Band (0 valley .. ShadeBands - 1 summit) is the cell's height in the box's height range.
//   trailMapRules.ts shadeFill turns a code into a color (the shadow hue toward the band's snow tint). Relief is per cell here and per
//   pixel in the per-pixel texture: one pure rule.
// * Peak / PickSpots: the spot heights (the summit in the box, the lowest lift base, the lift tops), at most SpotCap, apart.
// * Stretches / SnowMarks: the runs of equal-length snow segments (TrailSnowModel.Flags) that carry one TrailSnowRules.Seg* bit: the thin
//   stretches (SegBare while some of the trail still has snow) and the icy ones, for the run tooltip and the map's marks.
// * ReliefColor / ReliefPixelOf / ForestShares / ForestAt: the same relief per pixel for one texture (no steps, the snow
//   tint continuous through the band colors and through the shadow floor ShadowCurve), the forest tint from tree counts
//   (a blurred density, soft-edged stands) and water. Burst-safe (TrailMapReliefSystem's jobs).
// Pure: System, System.Collections.Generic, System.Text, Unity.Mathematics. Linked into tests/TrailBatch (TB-M).

using System.Collections.Generic;
using System.Text;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class TrailMapRules
    {
        /// <summary>Map units per side (bindings.ts TRAIL_MAP_UNITS).</summary>
        public const int MapUnits = 1000;

        /// <summary>The corner the hub's compass takes of a painted picture (top right, a share of its side): trailMapRules.ts panoCompassZone.</summary>
        public const float PanoCompassShare = 0.1f;

        /// <summary>The smallest side the map shows (m): one short trail still reads at a sensible scale.</summary>
        public const float MinSizeM = 600f;

        /// <summary>The margin each side, as a share of the content's larger extent.</summary>
        public const float MarginShare = 0.08f;

        /// <summary>Hillshade cells per side (bindings.ts TrailMapState.grid).</summary>
        public const int ShadeCells = 96;

        /// <summary>Points kept per trail after Simplify, and the tolerance as a share of the map side.</summary>
        public const int MaxPointsPerTrail = 64;
        public const float SimplifyShare = 0.002f;

        /// <summary>Trails and lifts sent at most (the rest is `more`).</summary>
        public const int MaxTrails = 160, MaxLifts = 64;

        /// <summary>The square around <paramref name="pts"/>: false for no points. <paramref name="min"/> = its southwest (min x, min z)
        /// corner, <paramref name="size"/> its side (m).</summary>
        public static bool Box(IReadOnlyList<float2> pts, out float2 min, out float size)
        {
            min = float2.zero;
            size = MinSizeM;
            if (pts == null || pts.Count == 0)
                return false;
            float2 lo = pts[0], hi = pts[0];
            for (int i = 1; i < pts.Count; i++)
            {
                lo = math.min(lo, pts[i]);
                hi = math.max(hi, pts[i]);
            }
            float extent = math.max(hi.x - lo.x, hi.y - lo.y);
            size = math.max(MinSizeM, extent * (1f + 2f * MarginShare));
            float2 center = (lo + hi) * 0.5f;
            min = center - size * 0.5f;
            return true;
        }

        /// <summary>A plan point in map units: x grows east, y grows south (the page's down is the world's -z, so north is up).</summary>
        public static int2 ToMap(float2 p, float2 min, float size)
        {
            if (!(size > 0f))
                return int2.zero;
            float u = (p.x - min.x) / size * MapUnits;
            float v = (1f - (p.y - min.y) / size) * MapUnits;
            return new int2(Clamp((int)math.round(u)), Clamp((int)math.round(v)));
        }

        private static int Clamp(int v) => v < 0 ? 0 : v > MapUnits ? MapUnits : v;

        /// <summary>The indices Douglas-Peucker keeps at tolerance <paramref name="tolM"/> (both ends always), into <paramref name="keep"/>
        /// (cleared first, ascending). When more than <paramref name="cap"/> survive, the tolerance doubles until they fit.</summary>
        public static void Simplify(float2[] pts, float tolM, int cap, List<int> keep)
        {
            keep.Clear();
            if (pts == null || pts.Length == 0)
                return;
            if (pts.Length <= 2)
            {
                for (int i = 0; i < pts.Length; i++)
                    keep.Add(i);
                return;
            }
            float tol = math.max(tolM, 0.01f);
            var marks = new bool[pts.Length];
            var stack = new Stack<int2>();
            for (int round = 0; round < 24; round++)
            {
                System.Array.Clear(marks, 0, marks.Length);
                marks[0] = marks[pts.Length - 1] = true;
                stack.Clear();
                stack.Push(new int2(0, pts.Length - 1));
                while (stack.Count > 0)
                {
                    int2 s = stack.Pop();
                    float worst = -1f;
                    int at = -1;
                    for (int i = s.x + 1; i < s.y; i++)
                    {
                        float d = DistanceToSegment(pts[i], pts[s.x], pts[s.y]);
                        if (d > worst)
                        {
                            worst = d;
                            at = i;
                        }
                    }
                    if (at >= 0 && worst > tol)
                    {
                        marks[at] = true;
                        stack.Push(new int2(s.x, at));
                        stack.Push(new int2(at, s.y));
                    }
                }
                keep.Clear();
                for (int i = 0; i < marks.Length; i++)
                    if (marks[i])
                        keep.Add(i);
                if (cap <= 2 || keep.Count <= cap)
                    return;
                tol *= 2f;
            }
        }

        public static float DistanceToSegment(float2 p, float2 a, float2 b)
        {
            float2 ab = b - a;
            float len2 = math.lengthsq(ab);
            float t = len2 > 0f ? math.saturate(math.dot(p - a, ab) / len2) : 0f;
            return math.distance(p, a + ab * t);
        }

        /// <summary>Tones per band and elevation bands (trailMapRules.ts SHADE_TONES, SHADE_BANDS; test-hub-rules T-map.3 reads these).
        /// One cell = one base-36 character, tone x ShadeBands + band: 36 codes.</summary>
        public const int ShadeTones = 12, ShadeBands = 3;

        /// <summary>Relief: the tone of flat ground (0 shadow .. 1 snow; trailMapRules.ts TONE_FLAT), the gain on the weighted lit share
        /// around flat, and the darkening per degree of slope up to the cap.</summary>
        public const float ToneFlat = 0.86f, ToneGain = 1.25f, ToneSlopePerDeg = 0.0065f, ToneSlopeCapDeg = 40f;

        /// <summary>The three lights' weights: 315 degrees (northwest), 270 (west), 0 (north). A face that runs along one light still
        /// faces another, so a northeast or southwest slope does not read flat.</summary>
        public const float LightWeightNw = 0.5f, LightWeightW = 0.25f, LightWeightN = 0.25f;

        /// <summary>The height range the bands span at least (m): a gentle box stays in the valley band (20 m of relief is 0.2 of the
        /// span, band 0), not three bands over a few meters.</summary>
        public const float BandMinReliefM = 100f;

        /// <summary>cos 45 degrees: the lights' elevation share. The three light vectors below are Light(315), Light(270) and Light(0) as
        /// literals (TB-M8 checks them against Light), so the per-pixel rule needs no static field (a Burst job calls it).</summary>
        private const float Cos45 = 0.70710678f;

        /// <summary>A light from azimuth <paramref name="azimuthDeg"/> (0 north, 90 east) at 45 degrees up: x east, y north, z up.</summary>
        public static float3 Light(float azimuthDeg)
        {
            float a = math.radians(azimuthDeg), e = math.radians(45f);
            return new float3(math.sin(a) * math.cos(e), math.cos(a) * math.cos(e), math.sin(e));
        }

        /// <summary>The three lights as literals: 315 degrees (-0.5, 0.5, cos 45), 270 (-cos 45, 0, cos 45), 0 (0, cos 45, cos 45).</summary>
        public static float3 LightNw => new float3(-0.5f, 0.5f, Cos45);
        public static float3 LightW => new float3(-Cos45, 0f, Cos45);
        public static float3 LightN => new float3(0f, Cos45, Cos45);

        /// <summary>The relief tone 0 (shadow) .. 1 (snow) of a face from its lit shares under the three lights and its slope: ToneFlat +
        /// ToneGain x (weighted lit - cos 45 degrees) - ToneSlopePerDeg x min(slope, ToneSlopeCapDeg), clamped. Flat ground = ToneFlat.</summary>
        public static float Relief(float litNw, float litW, float litN, float slopeDeg) => math.saturate(ReliefRaw(litNw, litW, litN, slopeDeg));

        private static float ReliefRaw(float litNw, float litW, float litN, float slopeDeg)
        {
            float mdow = LightWeightNw * litNw + LightWeightW * litW + LightWeightN * litN;
            return ToneFlat + ToneGain * (mdow - Cos45) - ToneSlopePerDeg * math.clamp(slopeDeg, 0f, ToneSlopeCapDeg);
        }

        /// <summary>The relief tone of a face with gradient (<paramref name="dzdx"/> rise to the east, <paramref name="dzdy"/> rise to the
        /// north), unclamped (the blur averages these, then Shade clamps).</summary>
        public static float ReliefOfGradient(float dzdx, float dzdy)
        {
            float3 normal = math.normalize(new float3(-dzdx, -dzdy, 1f));
            float slope = math.degrees(math.atan(math.sqrt(dzdx * dzdx + dzdy * dzdy)));
            return ReliefRaw(math.saturate(math.dot(normal, LightNw)), math.saturate(math.dot(normal, LightW)), math.saturate(math.dot(normal, LightN)), slope);
        }

        /// <summary>The tone step of flat ground: ShadeTones - 3 = 9 of 0..11 (round(ToneFlat x 11) would sit on a step's edge, and a
        /// 1 degree tilt would flicker between two steps). Steps are centered on it.</summary>
        public const int ShadeFlatTone = 9;

        /// <summary>A relief tone as a step 0..ShadeTones - 1: ShadeFlatTone + round((tone - ToneFlat) x (ShadeTones - 1)), clamped.</summary>
        public static int ToneStep(float tone)
        {
            int d = ShadeFlatTone + (int)math.round((tone - ToneFlat) * (ShadeTones - 1));
            return d > ShadeTones - 1 ? ShadeTones - 1 : d < 0 ? 0 : d;
        }

        /// <summary>The elevation band of height <paramref name="hM"/> in a box whose heights run <paramref name="lo"/> .. <paramref name="hi"/>:
        /// round(share x (ShadeBands - 1)), the share over at least BandMinReliefM.</summary>
        public static int BandOf(float hM, float lo, float hi)
        {
            float span = math.max(hi - lo, BandMinReliefM);
            return (int)math.round(math.saturate((hM - lo) / span) * (ShadeBands - 1));
        }

        /// <summary>One cell's character: tone x ShadeBands + band in base 36 ('0'..'9', 'a'..'z').</summary>
        public static char ShadeChar(int tone, int band)
        {
            int code = math.clamp(tone, 0, ShadeTones - 1) * ShadeBands + math.clamp(band, 0, ShadeBands - 1);
            return code < 10 ? (char)('0' + code) : (char)('a' + code - 10);
        }

        /// <summary>A cell character's code 0..35, -1 for anything else (the inverse of ShadeChar).</summary>
        public static int ShadeCode(char ch) => ch >= '0' && ch <= '9' ? ch - '0' : ch >= 'a' && ch <= 'z' ? ch - 'a' + 10 : -1;

        /// <summary>The terrain of a <paramref name="cells"/> x <paramref name="cells"/> grid from the heights at its corners
        /// (<paramref name="h"/>: (cells + 1)^2 values, row by row from the north edge, west to east; <paramref name="cellM"/> = a cell's
        /// side). One ShadeChar per cell, rows from the north (file header). Null for a bad grid.</summary>
        public static string Shade(float[] h, int cells, float cellM)
        {
            int n1 = cells + 1;
            if (h == null || cells <= 0 || h.Length < n1 * n1 || !(cellM > 0f))
                return null;
            float lo = float.MaxValue, hi = float.MinValue;
            for (int i = 0; i < n1 * n1; i++)
            {
                lo = math.min(lo, h[i]);
                hi = math.max(hi, h[i]);
            }
            var tone = new float[cells * cells];
            var band = new int[cells * cells];
            for (int r = 0; r < cells; r++)
            {
                for (int c = 0; c < cells; c++)
                {
                    float nw = h[r * n1 + c], ne = h[r * n1 + c + 1], sw = h[(r + 1) * n1 + c], se = h[(r + 1) * n1 + c + 1];
                    float dzdx = ((ne + se) - (nw + sw)) * 0.5f / cellM;   // rise to the east
                    float dzdy = ((nw + ne) - (sw + se)) * 0.5f / cellM;   // rise to the north (row 0 is the north edge)
                    tone[r * cells + c] = ReliefOfGradient(dzdx, dzdy);
                    band[r * cells + c] = BandOf((nw + ne + sw + se) * 0.25f, lo, hi);
                }
            }
            // one 3 x 3 box pass over the tones (edge cells average the neighbors they have) removes the single-cell speckle before the
            // steps; the bands are not blurred (a band edge is a height, not a speckle)
            var sb = new StringBuilder(cells * cells);
            for (int r = 0; r < cells; r++)
            {
                for (int c = 0; c < cells; c++)
                {
                    float sum = 0f;
                    int n = 0;
                    for (int dr = -1; dr <= 1; dr++)
                    {
                        int rr = r + dr;
                        if (rr < 0 || rr >= cells)
                            continue;
                        for (int dc = -1; dc <= 1; dc++)
                        {
                            int cc = c + dc;
                            if (cc < 0 || cc >= cells)
                                continue;
                            sum += tone[rr * cells + cc];
                            n++;
                        }
                    }
                    sb.Append(ShadeChar(ToneStep(math.saturate(sum / n)), band[r * cells + c]));
                }
            }
            return sb.ToString();
        }

        // ---- the relief as one texture, per pixel ---------------------------------------------------------------------
        // The same Relief and the same colors as the cells above, without the steps: the tone is continuous, the snow tint runs through the
        // three band colors by the height share (valley at 0, middle at 0.5, summit at 1, the bands' centers). Then the forest tint (tree
        // density from the static search tree) and water (WaterUtils depth). Burst-safe: constants and Unity.Mathematics only, no
        // static field, no managed object (TrailMapReliefSystem's job calls ReliefPixelOf per pixel; TrailBatch TB-M8 / TB-M9 call it too).

        /// <summary>The texture's side in pixels (RGBA32, 1 MB). The map box is 520 rem: about 1:1 at 1080, 2x at 2160.</summary>
        public const int ReliefPx = 512;

        /// <summary>Forest density cells per side at most (the tree count grid the pixels sample bilinearly; ForestCellsFor).</summary>
        public const int ForestCells = 512;

        /// <summary>Forest is drawn as stands, the way a printed resort map draws it, from the tree density (trees per hectare after
        /// a Gaussian blur of ForestBlurM): none under ForestEdgePerHa, full from ForestFullPerHa, a smoothstep between (a soft edge).
        /// Derived from the vanilla crown of the adult spruce, the snow map conifer (prefab dump, RenderPrefab "SpruceTreeAdult01 Mesh"
        /// m_Bounds 9.4 x 8.1 m, an ellipse of 60.2 m2 crown; the adult pine is 91.3 m2): full at 60 % crown cover (0.6 x 10,000 / 60.2 = 100 per
        /// ha, a closed stand), none under 20 % (33 per ha, open woodland: scattered trees stay snow).</summary>
        public const float ForestFullPerHa = 100f, ForestEdgePerHa = 33f;

        /// <summary>The blur radius (Gaussian sigma, m) of the tree density. A lone tree peaks at 1 / (2 pi sigma^2) = 11 trees per ha,
        /// under ForestEdgePerHa, so single trees never speckle; a 30 m trail through a 150 per ha stand keeps 32 per ha at its center,
        /// under the edge too, so a trail cuts the stand cleanly. ForestKernelMaxCells caps the kernel (Burst job cost).</summary>
        public const float ForestBlurM = 12f;
        public const int ForestKernelMaxCells = 8;

        /// <summary>The shadow hue (trailMapRules.ts SHADE_SHADOW) and the three snow tints by height (SHADE_SNOW): valley, middle, summit.
        /// The valley is light so flat valley ground does not read darker than the paper strip. The middle is the valley-to-
        /// summit mix at 0.5 ^ 0.8 (the research mock's height curve), rounded: test-hub-rules T-map.3 checks it, so the valley is the one
        /// tuned constant. TB-M8 holds the flat valley's color.</summary>
        public const int ShadowR = 62, ShadowG = 78, ShadowB = 104;
        public const int ValleyR = 240, ValleyG = 244, ValleyB = 250;
        public const int MiddleR = 247, MiddleG = 249, MiddleB = 253;
        public const int SummitR = 252, SummitG = 253, SummitB = 255;

        /// <summary>Forest: the green a full cell multiplies the relief color toward, and how far (0..1). Multiplying keeps the relief: a
        /// shadow side under trees is a darker green than a lit one.</summary>
        public const int ForestR = 92, ForestG = 140, ForestB = 96;
        public const float ForestAlpha = 0.62f;

        /// <summary>Water: a pale gray-blue (not a rating blue), full from WaterFullDepthM, none under WaterMinDepthM (wet ground).</summary>
        public const int WaterR = 158, WaterG = 188, WaterB = 210;
        public const float WaterMinDepthM = 0.3f, WaterFullDepthM = 1.5f;

        /// <summary>The height share of <paramref name="hM"/> in the box's range (BandOf's share before the rounding).</summary>
        public static float HeightShare(float hM, float lo, float hi) => math.saturate((hM - lo) / math.max(hi - lo, BandMinReliefM));

        /// <summary>The snow tint at height share <paramref name="share"/> (0..1): valley to middle over the lower half, middle to summit
        /// over the upper half (RGB 0..255).</summary>
        public static float3 SnowTint(float share)
        {
            float s = math.saturate(share);
            float3 valley = new float3(ValleyR, ValleyG, ValleyB), middle = new float3(MiddleR, MiddleG, MiddleB), summit = new float3(SummitR, SummitG, SummitB);
            return s <= 0.5f ? math.lerp(valley, middle, s * 2f) : math.lerp(middle, summit, (s - 0.5f) * 2f);
        }

        /// <summary>The forest cover (0..1) of a tree density in trees per hectare: smoothstep from ForestEdgePerHa to ForestFullPerHa.</summary>
        public static float ForestCover(float perHa) => math.smoothstep(ForestEdgePerHa, ForestFullPerHa, perHa);

        /// <summary>The shadow floor: tones under ToneKnee bend up toward ToneFloor, so the steepest shadow face is
        /// a slate gray-blue (the shadow hue a quarter of the way to the snow), never the bare shadow hue; tones from the knee up are
        /// unchanged (flat ground, lit faces, the paper-light valley). floor + (knee - floor) x (t / knee)^p with p = knee / (knee - floor):
        /// continuous and with slope 1 at the knee (no visible step), rising everywhere. trailMapRules.ts shadeTone holds the same curve.</summary>
        public const float ToneFloor = 0.25f, ToneKnee = 0.55f;

        public static float ShadowCurve(float tone)
        {
            float t = math.saturate(tone);
            if (t >= ToneKnee)
                return t;
            return ToneFloor + (ToneKnee - ToneFloor) * math.pow(t / ToneKnee, ToneKnee / (ToneKnee - ToneFloor));
        }

        /// <summary>One pixel as RGB 0..255: the shadow hue toward the snow tint by the relief tone (through ShadowCurve), the forest
        /// tint, then water. <paramref name="dzdx"/> rise to the east, <paramref name="dzdy"/> rise to the north (m per m).</summary>
        public static float3 ReliefColor(float dzdx, float dzdy, float hM, float lo, float hi, float forest, float waterDepthM)
        {
            float tone = ShadowCurve(ReliefOfGradient(dzdx, dzdy));
            float3 c = math.lerp(new float3(ShadowR, ShadowG, ShadowB), SnowTint(HeightShare(hM, lo, hi)), tone);
            float f = math.saturate(forest) * ForestAlpha;
            c = math.lerp(c, c * (new float3(ForestR, ForestG, ForestB) / 255f), f);
            float w = math.saturate((waterDepthM - WaterMinDepthM) / (WaterFullDepthM - WaterMinDepthM));
            return math.lerp(c, new float3(WaterR, WaterG, WaterB), w);
        }

        /// <summary>RGB 0..255 as one RGBA32 texel for Texture2D.SetPixelData&lt;uint&gt; (bytes R, G, B, A in memory: little endian), opaque.</summary>
        public static uint PackRgba(float3 rgb)
        {
            uint3 b = (uint3)math.clamp(math.round(rgb), 0f, 255f);
            return b.x | (b.y << 8) | (b.z << 16) | 0xFF000000u;
        }

        /// <summary>A pixel from five heights: its center and the ground <paramref name="spanM"/> east, west, north and south of it (central
        /// differences; the caller takes the span at least one heightmap texel wide, so the bilinear facets of the terrain do not show).</summary>
        public static uint ReliefPixelOf(float hC, float hE, float hW, float hN, float hS, float spanM, float lo, float hi, float forest, float waterDepthM)
        {
            float inv = spanM > 0f ? 0.5f / spanM : 0f;
            return PackRgba(ReliefColor((hE - hW) * inv, (hN - hS) * inv, hC, lo, hi, forest, waterDepthM));
        }

        /// <summary>The forest grid's side in meters per cell: about ForestCellM whatever the box (a fixed world size keeps the count noise
        /// the same at every scale), between ForestMinCells and ForestCells per side. 8 m is fine enough for the ForestBlurM kernel (1.5
        /// cells), so a 30 m trail corridor through a stand stays open (a 3 x 3 pass over raw 8 m counts would draw every lone tree
        /// as a full square).</summary>
        public const float ForestCellM = 8f;
        public const int ForestMinCells = 8;

        /// <summary>The forest grid's cells per side for a box <paramref name="sizeM"/> wide.</summary>
        public static int ForestCellsFor(float sizeM) =>
            sizeM > 0f ? math.clamp((int)math.ceil(sizeM / ForestCellM), ForestMinCells, ForestCells) : ForestMinCells;

        /// <summary>A float grid the forest rules read and write: a NativeArray in the job (TrailMapReliefSystem), a float[] in TrailBatch.
        /// A struct constraint, so Burst calls it without a virtual call.</summary>
        public interface IFloatGrid
        {
            float Get(int i);
            void Set(int i, float v);
        }

        /// <summary>The forest share at pixel (<paramref name="px"/>, <paramref name="py"/>) of a <paramref name="size"/>-pixel texture from
        /// a cells x cells grid of shares (row 0 = south, as the texture's rows): bilinear between cell centers, clamped at the edges.</summary>
        public static float ForestAt<T>(ref T grid, int cells, int px, int py, int size) where T : struct, IFloatGrid
        {
            if (cells <= 0 || size <= 0)
                return 0f;
            float gx = (px + 0.5f) * cells / size - 0.5f, gy = (py + 0.5f) * cells / size - 0.5f;
            int x0 = (int)math.floor(gx), y0 = (int)math.floor(gy);
            float tx = gx - x0, ty = gy - y0;
            int xa = math.clamp(x0, 0, cells - 1), xb = math.clamp(x0 + 1, 0, cells - 1);
            int ya = math.clamp(y0, 0, cells - 1), yb = math.clamp(y0 + 1, 0, cells - 1);
            float a = math.lerp(grid.Get(ya * cells + xa), grid.Get(ya * cells + xb), tx);
            float b = math.lerp(grid.Get(yb * cells + xa), grid.Get(yb * cells + xb), tx);
            return math.lerp(a, b, ty);
        }

        /// <summary>Tree counts per cell (<paramref name="counts"/>, cells x cells, side <paramref name="cellM"/> m) to forest cover 0..1 in
        /// <paramref name="shares"/>: a separable Gaussian blur of ForestBlurM (the kernel renormalized at the grid edge, so the box
        /// edge does not thin the forest), the blurred count as trees per hectare, then ForestCover. <paramref name="counts"/> is the scratch
        /// of the second pass: it holds the blurred count afterward, not the raw one. Returns how many cells are at least half forest.</summary>
        public static int ForestShares<T>(ref T counts, ref T shares, int cells, float cellM) where T : struct, IFloatGrid
        {
            if (cells <= 0 || !(cellM > 0f))
                return 0;
            float sigma = math.max(ForestBlurM / cellM, 0.3f);
            int radius = math.clamp((int)math.ceil(2.5f * sigma), 1, ForestKernelMaxCells);
            BlurPass(ref counts, ref shares, cells, sigma, radius, true);    // rows: counts -> shares
            BlurPass(ref shares, ref counts, cells, sigma, radius, false);   // columns: shares -> counts
            float perHa = 10000f / (cellM * cellM);
            int forested = 0;
            for (int i = 0; i < cells * cells; i++)
            {
                float cover = ForestCover(counts.Get(i) * perHa);
                shares.Set(i, cover);
                if (cover >= 0.5f)
                    forested++;
            }
            return forested;
        }

        /// <summary>One direction of the Gaussian blur, from <paramref name="src"/> into <paramref name="dst"/>. The weights exp(-k^2 / 2 s^2)
        /// come from a recurrence (w(k+1) = w(k) x q r^k), so no table and no exp per tap: Burst-safe and allocation free.</summary>
        private static void BlurPass<T>(ref T src, ref T dst, int cells, float sigma, int radius, bool alongRow) where T : struct, IFloatGrid
        {
            float q = math.exp(-1f / (2f * sigma * sigma)), r2 = q * q;
            for (int a = 0; a < cells; a++)
                for (int b = 0; b < cells; b++)
                {
                    int at = alongRow ? a * cells + b : b * cells + a;   // alongRow: a = row, b = column; else a = column, b = row
                    float sum = src.Get(at), wsum = 1f, w = 1f, g = q;
                    for (int k = 1; k <= radius; k++)
                    {
                        w *= g;
                        g *= r2;
                        int lo = b - k, hi = b + k;
                        if (lo >= 0)
                        {
                            sum += w * src.Get(alongRow ? a * cells + lo : lo * cells + a);
                            wsum += w;
                        }
                        if (hi < cells)
                        {
                            sum += w * src.Get(alongRow ? a * cells + hi : hi * cells + a);
                            wsum += w;
                        }
                    }
                    dst.Set(at, sum / wsum);
                }
        }

        /// <summary>The forest cell (column, row from the south) of a tree at <paramref name="x"/>, <paramref name="z"/> in a box with
        /// southwest corner <paramref name="min"/> and side <paramref name="sizeM"/>; -1 outside the box.</summary>
        public static int ForestCellOf(float x, float z, float2 min, float sizeM, int cells)
        {
            if (!(sizeM > 0f) || cells <= 0)
                return -1;
            float u = (x - min.x) / sizeM, v = (z - min.y) / sizeM;
            if (!(u >= 0f && u < 1f && v >= 0f && v < 1f))
                return -1;
            int c = math.min((int)(u * cells), cells - 1), r = math.min((int)(v * cells), cells - 1);
            return r * cells + c;
        }

        /// <summary>Spot heights shown at most (they are the lowest-priority labels of a placer that already drops names).</summary>
        public const int SpotCap = 3;

        /// <summary>Spot heights closer than this (map units) to one already kept are left out (a lift top on the summit).</summary>
        public const int SpotApartU = 80;

        /// <summary>A peak lower than this above the box's lowest corner is no summit (m).</summary>
        public const float PeakMinReliefM = 10f;

        /// <summary>The summit in a (n1 x n1) corner height grid (Shade's layout): the highest corner off the outer ring that is no lower than
        /// its 8 neighbors and at least PeakMinReliefM above the lowest corner. False when the ground keeps rising past the box edge (the
        /// highest inner corner is not a local top) or there is no relief. <paramref name="index"/> = r x n1 + c.</summary>
        public static bool Peak(float[] h, int n1, out int index)
        {
            index = -1;
            if (h == null || n1 < 3 || h.Length < n1 * n1)
                return false;
            float lo = float.MaxValue, best = float.MinValue;
            for (int i = 0; i < n1 * n1; i++)
                lo = math.min(lo, h[i]);
            for (int r = 1; r < n1 - 1; r++)
                for (int c = 1; c < n1 - 1; c++)
                    if (h[r * n1 + c] > best)
                    {
                        best = h[r * n1 + c];
                        index = r * n1 + c;
                    }
            if (index < 0 || best - lo < PeakMinReliefM)
            {
                index = -1;
                return false;
            }
            int pr = index / n1, pc = index % n1;
            for (int dr = -1; dr <= 1; dr++)
                for (int dc = -1; dc <= 1; dc++)
                    if (h[(pr + dr) * n1 + pc + dc] > best)
                    {
                        index = -1;
                        return false;
                    }
            return true;
        }

        /// <summary>The spot heights to show, from candidates in priority order (the caller's: summit, base, lift tops highest first), each
        /// (map x, map y): the first SpotCap that lie at least SpotApartU from every one kept, as indices into <paramref name="keep"/>
        /// (cleared first, ascending).</summary>
        public static void PickSpots(IReadOnlyList<int2> spots, List<int> keep, int cap = SpotCap)
        {
            keep.Clear();
            if (spots == null)
                return;
            for (int i = 0; i < spots.Count && keep.Count < cap; i++)
            {
                bool clear = true;
                for (int k = 0; k < keep.Count && clear; k++)
                    clear = math.distancesq((float2)spots[i], (float2)spots[keep[k]]) >= SpotApartU * SpotApartU;
                if (clear)
                    keep.Add(i);
            }
        }

        // ---- the base area, the lowest-point mark and the secondary peaks ------------------------------------------------------

        /// <summary>A base area's outline (plan, m) in map units, one flat x, y list per line. Not clamped to the map, so a line that leaves it
        /// keeps its shape (the picture cuts it). Empty when no point lies on the map.</summary>
        public static List<List<int>> OutlineOnMap(IReadOnlyList<float2[]> outline, float2 min, float size)
        {
            var lines = new List<List<int>>();
            bool seen = false;
            for (int i = 0; size > 0f && i < outline.Count; i++)
            {
                var line = new List<int>(outline[i].Length * 2);
                foreach (float2 p in outline[i])
                {
                    float2 u = (p - min) / size;
                    seen |= math.all(u >= 0f) && math.all(u <= 1f);
                    line.Add((int)math.round(u.x * MapUnits));
                    line.Add((int)math.round((1f - u.y) * MapUnits));
                }
                lines.Add(line);
            }
            if (!seen)
                lines.Clear();
            return lines;
        }

        /// <summary>Lift bottoms within this distance (m, single linkage) of each other make one base cluster; a road lodge or the Welcome
        /// Sign counts for a cluster when it lies within this of one of its bottoms.</summary>
        public const float BaseClusterM = 250f;

        /// <summary>The lowest trail point gets its own quiet height mark when it lies at least this far (m; 100 ft) below the base.</summary>
        public const float LowMarkM = 30.48f;

        /// <summary>Lift tops within PeakClusterM (m) of each other are one peak; a peak counts when it is at least PeakApartM from the
        /// summit and its height is at least base + PeakMinShare of the summit's height over the base; at most PeakMax are shown.</summary>
        public const float PeakClusterM = 300f, PeakApartM = 400f, PeakMinShare = 0.6f;
        public const int PeakMax = 2;

        /// <summary>Spot heights the Plan shows at most: the summit, the base, the lowest-point mark and the secondary peaks.</summary>
        public const int SpotCapPlan = 5;

        /// <summary>The base area, the cluster where most lifts start. Candidates are the lift bottoms
        /// (<paramref name="bottoms"/> / <paramref name="bottomM"/>), linked at BaseClusterM (single linkage). A cluster scores 2 per lift bottom,
        /// +1 per entry of <paramref name="lodges"/> (the road lodges) and +1 for the Welcome Sign (<paramref name="sign"/>, when
        /// <paramref name="hasSign"/>) within BaseClusterM of one of its bottoms. The highest score wins, ties go to the lower cluster (its lowest
        /// bottom). The result is that cluster's lowest lift bottom: its index (-1 when there is no lift), with <paramref name="members"/>
        /// (cleared first) holding every bottom of the winning cluster and <paramref name="score"/> its score.</summary>
        public static int BaseArea(IReadOnlyList<float2> bottoms, IReadOnlyList<float> bottomM, IReadOnlyList<float2> lodges, bool hasSign, float2 sign,
            List<int> members, out int score)
        {
            members.Clear();
            score = 0;
            int n = bottoms?.Count ?? 0;
            if (n == 0 || bottomM == null || bottomM.Count < n)
                return -1;
            int[] label = BaseAreaRules.Link(bottoms, n, BaseClusterM);
            int best = -1, bestScore = -1, bestAnchor = -1;
            for (int c = 0; c < n; c++)
            {
                int anchor = -1, count = 0;
                for (int i = 0; i < n; i++)
                {
                    if (label[i] != c)
                        continue;
                    count++;
                    if (anchor < 0 || bottomM[i] < bottomM[anchor])
                        anchor = i;
                }
                if (count == 0)
                    continue;
                int sc = 2 * count;
                if (lodges != null)
                    for (int l = 0; l < lodges.Count; l++)
                        if (NearCluster(lodges[l], bottoms, label, c))
                            sc++;
                if (hasSign && NearCluster(sign, bottoms, label, c))
                    sc++;
                if (sc > bestScore || (sc == bestScore && bottomM[anchor] < bottomM[bestAnchor]))
                {
                    best = c;
                    bestScore = sc;
                    bestAnchor = anchor;
                }
            }
            for (int i = 0; i < n; i++)
                if (label[i] == best)
                    members.Add(i);
            score = bestScore;
            return bestAnchor;
        }

        private static bool NearCluster(float2 p, IReadOnlyList<float2> pts, int[] label, int cluster)
        {
            for (int i = 0; i < label.Length; i++)
                if (label[i] == cluster && math.distance(p, pts[i]) <= BaseClusterM)
                    return true;
            return false;
        }

        /// <summary>Does the lowest trail point get its own quiet height mark? Only when it lies LowMarkM or more
        /// below the base (the hub's Vertical stays summit to lowest trail point).</summary>
        public static bool ShowLowMark(float lowM, float baseM) =>
            !float.IsNaN(lowM) && !float.IsNaN(baseM) && baseM - lowM >= LowMarkM;

        /// <summary>The secondary peaks. Lift tops (<paramref name="tops"/> / <paramref name="topM"/>) are linked
        /// at PeakClusterM; each cluster is its highest top. A peak is kept when it lies at least PeakApartM from the summit point and stands at
        /// least baseM + PeakMinShare x (summitM - baseM). At most PeakMax, highest first (ties: lower index); <paramref name="keep"/> (cleared
        /// first) holds the top indices.</summary>
        public static void SecondaryPeaks(IReadOnlyList<float2> tops, IReadOnlyList<float> topM, float2 summitAt, float summitM, float baseM, List<int> keep)
        {
            keep.Clear();
            int n = tops?.Count ?? 0;
            if (n == 0 || topM == null || topM.Count < n || float.IsNaN(summitM) || float.IsNaN(baseM) || !math.all(math.isfinite(summitAt)))
                return;
            int[] label = BaseAreaRules.Link(tops, n, PeakClusterM);
            float need = baseM + PeakMinShare * (summitM - baseM);
            var cands = new List<int>();
            for (int c = 0; c < n; c++)
            {
                int top = -1;
                for (int i = 0; i < n; i++)
                    if (label[i] == c && (top < 0 || topM[i] > topM[top]))
                        top = i;
                if (top < 0 || topM[top] < need || math.distance(tops[top], summitAt) < PeakApartM)
                    continue;
                cands.Add(top);
            }
            cands.Sort((a, b) => topM[b].CompareTo(topM[a]) != 0 ? topM[b].CompareTo(topM[a]) : a.CompareTo(b));
            for (int i = 0; i < cands.Count && keep.Count < PeakMax; i++)
                keep.Add(cands[i]);
        }

        /// <summary>The runs of consecutive segments that carry <paramref name="bit"/>, as (first, last + 1) segment index pairs into
        /// <paramref name="into"/> (cleared first, may be null). Returns how many segments carry it.</summary>
        public static int Stretches(int[] flags, int count, int bit, List<int2> into)
        {
            into?.Clear();
            if (flags == null)
                return 0;
            int n = math.min(count, flags.Length), total = 0, start = -1;
            for (int i = 0; i <= n; i++)
            {
                bool on = i < n && (flags[i] & bit) != 0;
                if (on)
                {
                    total++;
                    if (start < 0)
                        start = i;
                }
                else if (start >= 0)
                {
                    into?.Add(new int2(start, i));
                    start = -1;
                }
            }
            return total;
        }

        /// <summary>A trail's snow marks for the run tooltip (RunLive thinM, thinCount, icyM): the meters and stretches too thin to ski
        /// (SegBare), only while some of the trail is not bare (a trail bare end to end is simply closed: the open line says so), and the
        /// icy meters. Segments are <paramref name="stepM"/> long each.</summary>
        public static void SnowMarks(int[] flags, int count, float stepM, int bareBit, int icyBit, List<int2> scratch,
            out int thinM, out int thinCount, out int icyM)
        {
            thinM = thinCount = icyM = 0;
            if (flags == null || count <= 0 || !(stepM > 0f))
                return;
            int bare = Stretches(flags, count, bareBit, scratch);
            if (bare > 0 && bare < math.min(count, flags.Length))
            {
                thinM = (int)math.round(bare * stepM);
                thinCount = scratch != null ? scratch.Count : 0;
            }
            int icy = Stretches(flags, count, icyBit, null);
            icyM = (int)math.round(icy * stepM);
        }

        /// <summary>A segment boundary as a share of the trail in permille (0..1000), for the map's marks along a spine.</summary>
        public static int Permille(int segment, int count) =>
            count <= 0 ? 0 : (int)math.round(math.clamp(segment, 0, count) * 1000f / count);
    }
}
