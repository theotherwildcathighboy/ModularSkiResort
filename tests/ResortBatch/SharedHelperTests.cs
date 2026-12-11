// Tests for the shared helpers of the r99 cleanup (one rule per helper, the copies they replaced as the oracle).
//   SH-RS SkiCatalog.RunSurfaces: the run SurfacePrefab tables the run systems used to copy
//   SH-RM RingMath: Inside, SegDistance and RectLength against the copies they replaced (bit-identical)
//   SH-FN SkiMath: IsFinite / Fin against the private copies they replaced

using System;
using System.Linq;
using Unity.Mathematics;
using SkiResortMod.Systems;

namespace ResortBatch
{
    public static class SharedHelperTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            RunSurfaces();
            RingMathCopies();
            FiniteCopies();
        }

        private static void C(bool ok, string where, string msg) => s_Check(ok, where, msg);

        private static bool Same(string[] a, params string[] b) => a.SequenceEqual(b);

        // SH-RS
        private static void RunSurfaces()
        {
            const string W = "helpers SH-RS run surfaces";
            C(Same(SkiCatalog.RunSurfaces(false, false), "SkiRunGroomedA", "SkiRunSnowmakingA", "SkiRunNightA"), W,
                "the three injected runs (prop snow dress)");
            C(Same(SkiCatalog.RunSurfaces(true, false), "SkiRunGroomedA", "SkiRunSnowmakingA", "SkiRunNightA", "SkiRunNaturalA"), W,
                "plus the natural run (glades, outline)");
            C(Same(SkiCatalog.RunSurfaces(false, true), "SkiRunGroomedA", "SkiRunSnowmakingA", "SkiRunNightA", "SkiRunCatTrackA"), W,
                "plus the cat track (props, plumes)");
            C(Same(SkiCatalog.RunSurfaces(true, true), "SkiRunGroomedA", "SkiRunSnowmakingA", "SkiRunNightA", "SkiRunNaturalA",
                "SkiRunCatTrackA"), W, "all five in RunKind order (ownership's sets)");
            C(!ReferenceEquals(SkiCatalog.RunSurfaces(true, true), SkiCatalog.RunSurfaces(true, true)), W, "a new array per call");
            foreach (string name in SkiCatalog.RunSurfaces(true, true))
                C(SkiCatalog.RunByPrefab(name) != null, W, name + " is a catalog run");
        }

        // SH-RM: the old copies, verbatim, as the oracle over random rings, points and segments.
        private static bool OldInside(float2[] poly, float2 c)
        {
            bool inside = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
            {
                if ((poly[i].y > c.y) != (poly[j].y > c.y) &&
                    c.x < (poly[j].x - poly[i].x) * (c.y - poly[i].y) / (poly[j].y - poly[i].y) + poly[i].x)
                    inside = !inside;
            }
            return inside;
        }

        private static float OldSeg(float2 p, float2 a, float2 b, out float u)
        {
            float2 ab = b - a;
            float l2 = math.lengthsq(ab);
            u = l2 > 1e-8f ? math.saturate(math.dot(p - a, ab) / l2) : 0f;
            return math.distance(p, a + u * ab);
        }

        private static float OldGladeSeg(float2 p, float2 a, float2 b)
        {
            float2 ab = b - a;
            float len2 = math.dot(ab, ab);
            float t = len2 > 1e-8f ? math.clamp(math.dot(p - a, ab) / len2, 0f, 1f) : 0f;
            return math.distance(p, a + ab * t);
        }

        private static double OldRect(float3[] pts, int m)
        {
            double x0 = pts[0].x, z0 = pts[0].z;
            double per = 0.0, s2 = 0.0;
            for (int k = 0; k < m; k++)
            {
                int l = k + 1 < m ? k + 1 : 0;
                double ax = pts[k].x - x0, az = pts[k].z - z0, bx = pts[l].x - x0, bz = pts[l].z - z0;
                double dx = bx - ax, dz = bz - az;
                per += math.sqrt(dx * dx + dz * dz);
                s2 += ax * bz - bx * az;
            }
            double area = math.abs(0.5 * s2);
            double disc = per * per - 16.0 * area;
            if (!(disc > 0.0))
                disc = 0.0;
            return (per + math.sqrt(disc)) * 0.25;
        }

        private static void RingMathCopies()
        {
            const string W = "helpers SH-RM ring math";
            var rng = new System.Random(9901);
            float R(float span) => (float)(rng.NextDouble() * 2.0 - 1.0) * span;
            int bad = 0, badSeg = 0, badRect = 0;
            for (int t = 0; t < 4000; t++)
            {
                int n = 3 + rng.Next(10);
                float2[] ring = new float2[n];
                float3[] pts = new float3[n];
                for (int i = 0; i < n; i++)
                {
                    ring[i] = new float2(R(500f), R(500f));
                    pts[i] = new float3(ring[i].x, R(80f), ring[i].y);
                }
                for (int q = 0; q < 8; q++)
                {
                    float2 p = new float2(R(600f), R(600f));
                    if (q == 0)
                        p = ring[0];
                    if (RingMath.Inside(ring, p) != OldInside(ring, p))
                        bad++;
                    float2 a = ring[q % n], b = q == 1 ? a + new float2(1e-5f, 0f) : ring[(q + 1) % n];
                    float d = RingMath.SegDistance(p, a, b, out float u), d0 = OldSeg(p, a, b, out float u0);
                    if (math.asuint(d) != math.asuint(d0) || math.asuint(u) != math.asuint(u0) ||
                        math.asuint(RingMath.SegDistance(p, a, b)) != math.asuint(OldGladeSeg(p, a, b)))
                        badSeg++;
                }
                if (BitConverter.DoubleToInt64Bits(RingMath.RectLength(pts, n)) != BitConverter.DoubleToInt64Bits(OldRect(pts, n)))
                    badRect++;
            }
            C(bad == 0, W, $"Inside matches the even-odd copy on 32000 random cases ({bad} differ)");
            C(badSeg == 0, W, $"SegDistance matches both 1e-8 copies bit for bit, short segment included ({badSeg} differ)");
            C(badRect == 0, W, $"RectLength matches EquivalentRectLength bit for bit on 4000 rings ({badRect} differ)");
            C(!RingMath.Inside(null, float2.zero) && !RingMath.Inside(new[] { float2.zero, new float2(1f, 0f) }, new float2(0.5f, 0f)), W,
                "null and a 2-point ring are never inside");
            float3[] rect = { new float3(0f, 0f, 0f), new float3(40f, 0f, 0f), new float3(40f, 0f, 10f), new float3(0f, 0f, 10f) };
            C(math.abs(RingMath.RectLength(rect, 4) - 40.0) < 1e-9, W, "a 40 x 10 rectangle reads 40 m");
        }

        // SH-FN
        private static void FiniteCopies()
        {
            const string W = "helpers SH-FN finite";
            float[] fs = { 0f, -0f, 1.5f, -2e30f, float.MaxValue, float.MinValue, float.Epsilon, float.NaN, float.PositiveInfinity, float.NegativeInfinity };
            foreach (float v in fs)
            {
                bool old = !float.IsNaN(v) && !float.IsInfinity(v);
                C(SkiMath.IsFinite(v) == old, W, $"IsFinite({v}) float");
                C(SkiMath.IsFinite((double)v) == old, W, $"IsFinite({v}) double");
                float oldFin = float.IsNaN(v) || float.IsInfinity(v) ? 0f : v;
                C(BitConverter.ToInt32(BitConverter.GetBytes(SkiMath.Fin(v)), 0) == BitConverter.ToInt32(BitConverter.GetBytes(oldFin), 0), W,
                    $"Fin({v}) bit for bit");
            }
            C(!SkiMath.IsFinite(double.NaN) && !SkiMath.IsFinite(double.NegativeInfinity) && SkiMath.IsFinite(double.MaxValue), W,
                "double NaN / infinity / max");
        }
    }
}
