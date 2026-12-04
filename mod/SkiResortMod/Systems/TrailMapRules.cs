// Pure rules of the hub's trail map and the run rows' snow marks (1.1 T6, PLAN-1.1 "T6 Trail map and hub trails").
// * Box: the square the map shows, around every trail and lift (a margin each side, never smaller than MinSizeM).
// * ToMap: a plan coordinate in map units, 0..MapUnits (the SVG view box of TrailMap.tsx), x right, z down the page (north up).
// * Simplify: Douglas-Peucker on a spine or an outline, with a point cap (the binding stays small).
// * Shade (wave 4, R1 of docs research TRAILMAP-TERRAIN-RESEARCH section 5): the terrain under the trails, one base-36 character per
//   cell = tone x ShadeBands + band. Tone (0 dark .. ShadeTones - 1 light) is the Relief of three lights from the northwest quadrant (315
//   degrees weight 0.5, 270 and 0 degrees 0.25 each, all at 45 degrees up) minus a slope term (steep reads darker whatever its aspect,
//   capped at ToneSlopeCapDeg so a cliff face does not go black), one 3 x 3 blur, then steps centered on flat ground (ShadeFlatTone, a
//   dead band of half a step around it). Band (0 valley .. ShadeBands - 1 summit) is the cell's height in the box's height range.
//   trailMapRules.ts shadeFill turns a code into a color (the shadow hue toward the band's snow tint). Relief is per cell here and per
//   pixel in a later texture (R3): one pure rule.
// * Peak / PickSpots (R2): the spot heights (the summit in the box, the lowest lift base, the lift tops), at most SpotCap, apart.
// * Stretches / SnowMarks: the runs of equal-length snow segments (TrailSnowModel.Flags) that carry one TrailSnowRules.Seg* bit: the thin
//   stretches (SegBare while some of the trail still has snow) and the icy ones, for the run tooltip and the map's marks.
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
        /// faces another, so a northeast or southwest slope no longer reads flat.</summary>
        public const float LightWeightNw = 0.5f, LightWeightW = 0.25f, LightWeightN = 0.25f;

        /// <summary>The height range the bands span at least (m): a gentle box stays in the valley band (20 m of relief is 0.2 of the
        /// span, band 0), not three bands over a few meters.</summary>
        public const float BandMinReliefM = 100f;

        private static readonly float3 LightNw = Light(315f), LightW = Light(270f), LightN = Light(0f);

        /// <summary>A light from azimuth <paramref name="azimuthDeg"/> (0 north, 90 east) at 45 degrees up: x east, y north, z up.</summary>
        public static float3 Light(float azimuthDeg)
        {
            float a = math.radians(azimuthDeg), e = math.radians(45f);
            return new float3(math.sin(a) * math.cos(e), math.cos(a) * math.cos(e), math.sin(e));
        }

        /// <summary>The relief tone 0 (shadow) .. 1 (snow) of a face from its lit shares under the three lights and its slope: ToneFlat +
        /// ToneGain x (weighted lit - cos 45 degrees) - ToneSlopePerDeg x min(slope, ToneSlopeCapDeg), clamped. Flat ground = ToneFlat.</summary>
        public static float Relief(float litNw, float litW, float litN, float slopeDeg) => math.saturate(ReliefRaw(litNw, litW, litN, slopeDeg));

        private static float ReliefRaw(float litNw, float litW, float litN, float slopeDeg)
        {
            float mdow = LightWeightNw * litNw + LightWeightW * litW + LightWeightN * litN;
            return ToneFlat + ToneGain * (mdow - math.SQRT2 * 0.5f) - ToneSlopePerDeg * math.clamp(slopeDeg, 0f, ToneSlopeCapDeg);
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

        /// <summary>Spot heights shown at most (R2: they are the lowest-priority labels of a placer that already drops names).</summary>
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
        public static void PickSpots(IReadOnlyList<int2> spots, List<int> keep)
        {
            keep.Clear();
            if (spots == null)
                return;
            for (int i = 0; i < spots.Count && keep.Count < SpotCap; i++)
            {
                bool clear = true;
                for (int k = 0; k < keep.Count && clear; k++)
                    clear = math.distancesq((float2)spots[i], (float2)spots[keep[k]]) >= SpotApartU * SpotApartU;
                if (clear)
                    keep.Add(i);
            }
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
