// Pure half of the halfpipe's earthworks: the pipe shapes its own bed when it is built, as real superpipes are earth-shaped
// to one steady pitch. Unity.Mathematics only: tests/TrailBatch links this file (TB-PE*). Engine half: TrailSystem.PipeEarth.cs.
//   * The bed: the footprint grown by BedMarginM; one plane, level across, pitched to the bed's least-squares grade clamped into the
//     pipe's window, at the height where cut = fill over the bed samples.
//   * The skirt: the edge's depth fades into the ground by a smoothstep over SkirtMinM + |depth| x SkirtRun (no step, no cliff).
// Engine notes: EngineNotes/PipeEarthworks.md

using System;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>A halfpipe's bed: the frame, its extent and the plane. The plane height at plan point p is H0 - Grade * t, t = the distance
    /// along the axis from the origin.</summary>
    public struct PipeBed
    {
        public float2 Origin, Axis;
        /// <summary>The bed along the axis [T0, T1] (the footprint 0..L grown by BedMarginM) and its half width across.</summary>
        public float T0, T1, HalfW;
        public float H0, Grade;
        /// <summary>The bed's own least-squares grade before the clamp (%), and the largest cut / fill over the bed samples (m).</summary>
        public float FitGradePct, MaxCutM, MaxFillM;
        public bool Valid;

        public float DepthM => math.max(MaxCutM, MaxFillM);
        public float PitchPct => Grade * 100f;
        public float2 Left => new float2(-Axis.y, Axis.x);

        public float Height(float2 p) => H0 - Grade * math.dot(p - Origin, Axis);

        /// <summary>The plan point in the bed's frame: x = along the axis, y = to the left.</summary>
        public float2 Local(float2 p)
        {
            float2 d = p - Origin;
            return new float2(math.dot(d, Axis), math.dot(d, Left));
        }

        public float2 World(float t, float x) => Origin + Axis * t + Left * x;

        /// <summary>The nearest point of the bed to <paramref name="p"/> and the plan distance to it (0 inside).</summary>
        public float2 Nearest(float2 p, out float distM)
        {
            float2 l = Local(p);
            float t = math.clamp(l.x, T0, T1), x = math.clamp(l.y, -HalfW, HalfW);
            float2 q = World(t, x);
            distM = math.distance(p, q);
            return q;
        }

        /// <summary>The bed's four corners (plan): T0 left, T0 right, T1 right, T1 left.</summary>
        public float2[] Corners() => new[] { World(T0, HalfW), World(T0, -HalfW), World(T1, -HalfW), World(T1, HalfW) };

        public string Describe() =>
            $"pitch {PitchPct:F1} % (ground {FitGradePct:F1} %), cut up to {MaxCutM:F1} m, fill up to {MaxFillM:F1} m";
    }

    /// <summary>The earthworks over one texel rect: heights in world meters, the zone per texel, the volumes.</summary>
    public sealed class PipeEarthRaster
    {
        public int X0, Z0, W, H;
        public float[] Before, After;
        /// <summary>Per texel: 0 untouched (it moves less than ChangeEpsM), 1 skirt, 2 bed.</summary>
        public byte[] Zone;
        public int Changed, BedTexels, SkirtTexels;
        public float CutM3, FillM3, MaxCutM, MaxFillM, TexelAreaM2;
        /// <summary>The steepest added slope of the skirt between neighbor texels (the change's own gradient, not the ground's).</summary>
        public float MaxSkirtSlope;

        public int Index(int i, int j) => (j - Z0) * W + (i - X0);

        public string Describe() =>
            $"rect ({X0}, {Z0}) {W} x {H}, {Changed} texel(s) changed ({BedTexels} bed, {SkirtTexels} skirt), cut {CutM3:F0} m3 (max {MaxCutM:F1} m), " +
            $"fill {FillM3:F0} m3 (max {MaxFillM:F1} m), skirt added slope up to {MaxSkirtSlope:F2}";
    }

    public static class PipeEarthworks
    {
        /// <summary>The bed reaches this far past the footprint on every side (the flags at the ends, the masts at 19.75 m).</summary>
        public const float BedMarginM = 3f;
        /// <summary>The deepest cut or fill a pipe bed may need over its samples. Deeper is refused: it would move a hillside, not shape a
        /// bed. A flat trail (0 %) pitched to 18 % over the 126 m bed needs 11.3 m at its ends.</summary>
        public const float EarthMaxM = 10f;
        public const float SkirtMinM = 4f, SkirtRun = 3f, SkirtMaxM = SkirtMinM + EarthMaxM * SkirtRun;
        /// <summary>The bed samples' spacing (the solve and the depth rule).</summary>
        public const float SampleM = 2f;
        /// <summary>A texel that moves less than this is not changed (no write, no guard).</summary>
        public const float ChangeEpsM = 0.01f;
        /// <summary>The earth cost: per m3 of cut plus fill, rounded to CostRoundTo. Not refunded: the ground stays when the pipe goes.</summary>
        public const float EarthPerM3 = 1f;
        public const int CostRoundTo = 10;

        /// <summary>The bed of a pipe with this frame and footprint over <paramref name="height"/> (the natural ground), pitched to its own
        /// least-squares grade clamped into [minPct, maxPct]. Invalid without terrain.</summary>
        public static PipeBed Solve(float2 origin, float2 axis, float lengthM, float widthM, float minPct, float maxPct, Func<float2, float> height)
        {
            var bed = new PipeBed
            {
                Origin = origin, Axis = math.normalizesafe(axis, new float2(0f, 1f)), T0 = -BedMarginM, T1 = lengthM + BedMarginM,
                HalfW = widthM * 0.5f + BedMarginM,
            };
            if (height == null)
                return bed;
            int nt = math.max(1, (int)math.ceil((bed.T1 - bed.T0) / SampleM)), nx = math.max(1, (int)math.ceil(2f * bed.HalfW / SampleM));
            int n = (nt + 1) * (nx + 1);
            var ts = new double[n];
            var hs = new double[n];
            double st = 0, sh = 0;
            int k = 0;
            for (int i = 0; i <= nt; i++)
                for (int j = 0; j <= nx; j++)
                {
                    float t = bed.T0 + (bed.T1 - bed.T0) * i / nt, x = -bed.HalfW + 2f * bed.HalfW * j / nx;
                    ts[k] = t;
                    hs[k] = height(bed.World(t, x));
                    st += t;
                    sh += hs[k];
                    k++;
                }
            double mt = st / n, mh = sh / n;
            // h = a + b t + c x on a grid symmetric in x: the x term decouples, so b is the plain along-axis slope of the centered samples
            double stt = 0, sth = 0;
            for (int i = 0; i < n; i++)
            {
                stt += (ts[i] - mt) * (ts[i] - mt);
                sth += (ts[i] - mt) * (hs[i] - mh);
            }
            double b = stt > 1e-9 ? sth / stt : 0.0;
            bed.FitGradePct = (float)(-b * 100.0);
            bed.Grade = math.clamp(bed.FitGradePct, minPct, maxPct) / 100f;
            // cut = fill over the samples: the plane passes the samples' mean height at their mean t
            bed.H0 = (float)(mh + bed.Grade * mt);
            for (int i = 0; i < n; i++)
            {
                double d = hs[i] - (bed.H0 - bed.Grade * ts[i]);   // > 0: ground above the plane (cut)
                bed.MaxCutM = (float)Math.Max(bed.MaxCutM, d);
                bed.MaxFillM = (float)Math.Max(bed.MaxFillM, -d);
            }
            bed.Valid = true;
            return bed;
        }

        /// <summary>The skirt's width for an edge depth (m): SkirtMinM + |depth| x SkirtRun, at most SkirtMaxM.</summary>
        public static float SkirtWidth(float depthM) => math.min(SkirtMaxM, SkirtMinM + math.abs(depthM) * SkirtRun);

        /// <summary>The skirt's share of the edge depth at distance <paramref name="d"/> from the bed: 1 at the edge, 0 at the toe and past
        /// it, smoothstep between (no slope step at either end).</summary>
        public static float SkirtWeight(float d, float widthM) => d >= widthM ? 0f : 1f - math.smoothstep(0f, widthM, d);

        /// <summary>The texel rect the bed and its widest skirt can touch, clamped to the map (res texels a side). False when it misses the
        /// map. Texel (i, j) has its center at offset + (i + 0.5, j + 0.5) x cell (GradeMap.TexelCenter).</summary>
        public static bool Rect(PipeBed bed, float2 offset, float2 cell, int2 res, out int4 rect)
        {
            float2 mn = new float2(float.MaxValue), mx = new float2(float.MinValue);
            foreach (float2 c in bed.Corners())
            {
                mn = math.min(mn, c);
                mx = math.max(mx, c);
            }
            float2 a = (mn - SkirtMaxM - offset) / cell - 0.5f, b = (mx + SkirtMaxM - offset) / cell - 0.5f;
            int x0 = math.max(0, (int)math.floor(a.x)), z0 = math.max(0, (int)math.floor(a.y));
            int x1 = math.min(res.x - 1, (int)math.ceil(b.x)), z1 = math.min(res.y - 1, (int)math.ceil(b.y));
            rect = new int4(x0, z0, x1 - x0 + 1, z1 - z0 + 1);
            return x1 >= x0 && z1 >= z0;
        }

        /// <summary>The earthworks over <paramref name="rect"/>: <paramref name="before"/>(i, j) = the ground at texel (i, j) in world meters.
        /// Inside the bed the plane; in the skirt the ground plus the nearest edge's depth faded by SkirtWeight (the edge's ground read
        /// bilinear from the same texels); elsewhere untouched.</summary>
        public static PipeEarthRaster Raster(PipeBed bed, float2 offset, float2 cell, int4 rect, Func<int, int, float> before)
        {
            var r = new PipeEarthRaster { X0 = rect.x, Z0 = rect.y, W = rect.z, H = rect.w, TexelAreaM2 = cell.x * cell.y };
            int n = rect.z * rect.w;
            r.Before = new float[n];
            r.After = new float[n];
            r.Zone = new byte[n];
            for (int j = 0; j < rect.w; j++)
                for (int i = 0; i < rect.z; i++)
                    r.Before[j * rect.z + i] = before(rect.x + i, rect.y + j);
            for (int j = 0; j < rect.w; j++)
                for (int i = 0; i < rect.z; i++)
                {
                    int k = j * rect.z + i;
                    float2 p = offset + (new float2(rect.x + i, rect.y + j) + 0.5f) * cell;
                    float g = r.Before[k];
                    float2 e = bed.Nearest(p, out float d);
                    float after, zone;
                    if (d <= 0f)
                    {
                        after = bed.Height(p);
                        zone = 2f;
                    }
                    else
                    {
                        float depth = bed.Height(e) - Sample(r, offset, cell, e);
                        after = g + depth * SkirtWeight(d, SkirtWidth(depth));
                        zone = 1f;
                    }
                    float delta = after - g;
                    if (math.abs(delta) < ChangeEpsM)
                    {
                        r.After[k] = g;
                        continue;
                    }
                    r.After[k] = after;
                    r.Zone[k] = (byte)zone;
                    r.Changed++;
                    if (zone > 1.5f)
                        r.BedTexels++;
                    else
                        r.SkirtTexels++;
                    if (delta > 0f)
                    {
                        r.FillM3 += delta * r.TexelAreaM2;
                        r.MaxFillM = math.max(r.MaxFillM, delta);
                    }
                    else
                    {
                        r.CutM3 -= delta * r.TexelAreaM2;
                        r.MaxCutM = math.max(r.MaxCutM, -delta);
                    }
                }
            // the skirt's own added slope between neighbor texels (a gate: no cliff)
            for (int j = 0; j < rect.w; j++)
                for (int i = 0; i < rect.z; i++)
                {
                    int k = j * rect.z + i;
                    if (r.Zone[k] != 1)
                        continue;
                    float dk = r.After[k] - r.Before[k];
                    if (i + 1 < rect.z && r.Zone[k + 1] != 2)
                        r.MaxSkirtSlope = math.max(r.MaxSkirtSlope, math.abs(r.After[k + 1] - r.Before[k + 1] - dk) / cell.x);
                    if (j + 1 < rect.w && r.Zone[k + rect.z] != 2)
                        r.MaxSkirtSlope = math.max(r.MaxSkirtSlope, math.abs(r.After[k + rect.z] - r.Before[k + rect.z] - dk) / cell.y);
                }
            return r;
        }

        /// <summary>The bilinear ground of the raster's Before at a plan point (clamped to the rect).</summary>
        public static float Sample(PipeEarthRaster r, float2 offset, float2 cell, float2 p)
        {
            float2 t = (p - offset) / cell - 0.5f;
            int i = (int)math.floor(t.x), j = (int)math.floor(t.y);
            float fx = math.saturate(t.x - i), fz = math.saturate(t.y - j);
            int i0 = math.clamp(i, r.X0, r.X0 + r.W - 1), j0 = math.clamp(j, r.Z0, r.Z0 + r.H - 1);
            int i1 = math.clamp(i + 1, r.X0, r.X0 + r.W - 1), j1 = math.clamp(j + 1, r.Z0, r.Z0 + r.H - 1);
            float a = r.Before[r.Index(i0, j0)], b = r.Before[r.Index(i1, j0)], c = r.Before[r.Index(i0, j1)], d = r.Before[r.Index(i1, j1)];
            return math.lerp(math.lerp(a, b, fx), math.lerp(c, d, fx), fz);
        }

        /// <summary>The earth cost of a raster: EarthPerM3 per m3 of cut plus fill, rounded to CostRoundTo (0 when nothing moves).</summary>
        public static int Cost(float cutM3, float fillM3)
        {
            double m3 = Math.Max(0.0, cutM3) + Math.Max(0.0, fillM3);
            return (int)(Math.Round(m3 * EarthPerM3 / CostRoundTo) * CostRoundTo);
        }

        /// <summary>The bed's check anchors (the takeoff, the middle and the end on the axis): the stand waits until the CPU heights there
        /// read the plane (ParkFeatureSystem after our own write).</summary>
        public static float2[] Anchors(PipeBed bed, float lengthM) =>
            new[] { bed.World(0f, 0f), bed.World(lengthM * 0.5f, 0f), bed.World(lengthM, 0f), bed.World(lengthM * 0.5f, bed.HalfW - BedMarginM),
                    bed.World(lengthM * 0.5f, -(bed.HalfW - BedMarginM)) };
    }
}
