// Pure rules of the hub's trail map and the run rows' snow marks (1.1 T6, PLAN-1.1 "T6 Trail map and hub trails").
// * Box: the square the map shows, around every trail and lift (a margin each side, never smaller than MinSizeM).
// * ToMap: a plan coordinate in map units, 0..MapUnits (the SVG view box of TrailMap.tsx), x right, z down the page (north up).
// * Simplify: Douglas-Peucker on a spine or an outline, with a point cap (the binding stays small).
// * Shade: the hillshade under the trails, one digit 0 (dark) .. 9 (light) per cell, light from the northwest at 45 degrees. Flat ground is
//   the middle digit 5 with a dead band around it, and one 3 x 3 blur runs over the lit shares before the digits (T6b).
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

        /// <summary>The hillshade of a <paramref name="cells"/> x <paramref name="cells"/> grid from the heights at its corners
        /// (<paramref name="h"/>: (cells + 1)^2 values, row by row from the north edge, west to east; <paramref name="cellM"/> = a cell's
        /// side). One digit per cell, rows from the north: '0' darkest .. '9' lightest; flat ground reads ShadeFlat. Null for a bad grid.</summary>
        public static string Shade(float[] h, int cells, float cellM)
        {
            int n1 = cells + 1;
            if (h == null || cells <= 0 || h.Length < n1 * n1 || !(cellM > 0f))
                return null;
            // light from the northwest (azimuth 315 degrees) at 45 degrees: the map convention, slopes facing the viewer's top left are lit
            float3 light = math.normalize(new float3(-1f, 1f, math.SQRT2));   // x east, y north, z up
            var lit = new float[cells * cells];
            for (int r = 0; r < cells; r++)
            {
                for (int c = 0; c < cells; c++)
                {
                    float nw = h[r * n1 + c], ne = h[r * n1 + c + 1], sw = h[(r + 1) * n1 + c], se = h[(r + 1) * n1 + c + 1];
                    float dzdx = ((ne + se) - (nw + sw)) * 0.5f / cellM;   // rise to the east
                    float dzdy = ((nw + ne) - (sw + se)) * 0.5f / cellM;   // rise to the north (row 0 is the north edge)
                    float3 normal = math.normalize(new float3(-dzdx, -dzdy, 1f));
                    lit[r * cells + c] = math.saturate(math.dot(normal, light));
                }
            }
            // one 3 x 3 box pass (edge cells average the neighbors they have) removes the single-cell speckle before the digits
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
                            sum += lit[rr * cells + cc];
                            n++;
                        }
                    }
                    sb.Append((char)('0' + ShadeDigit(sum / n)));
                }
            }
            return sb.ToString();
        }

        /// <summary>The digit of flat ground (lit = cos 45 degrees): the middle of the scale, 5.</summary>
        public static int ShadeFlat => ShadeDigit(math.SQRT2 * 0.5f);

        /// <summary>Digits per unit of lit share around flat ground (one step is about 4 degrees of tilt; |lit - flat| under half a step
        /// stays flat: the dead band).</summary>
        public const float ShadeStepsPerLit = 14f;

        /// <summary>A lit share 0..1 as a digit 0..9, centered on flat ground: 5 + round((lit - flat) x ShadeStepsPerLit), clamped. Below 5
        /// the ground faces away from the light, above 5 toward it (TrailMap.tsx draws both sides in equal alpha steps).</summary>
        public static int ShadeDigit(float lit)
        {
            int d = 5 + (int)math.round((math.saturate(lit) - math.SQRT2 * 0.5f) * ShadeStepsPerLit);
            return d > 9 ? 9 : d < 0 ? 0 : d;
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
