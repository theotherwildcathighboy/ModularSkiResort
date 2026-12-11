// RingMath: the plan-geometry formulas that several pure files carried as exact copies (same arithmetic, same epsilon). Only exact copies
// moved here; a copy with another epsilon stays where it is (QuickRunsPlanRules.SegDistance 1e-6, RunsFirstPlanner.SegDist max 1e-3,
// TrailMapRules.DistanceToSegment > 0; the two Centroid and the ring-area variants also differ in epsilon or summation order).
// Pure on purpose: System and Unity.Mathematics only, so the file links into every test host that links a caller.

using System;
using System.Runtime.CompilerServices;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class RingMath
    {
        /// <summary>Even-odd point in ring (plan, either winding, no closing duplicate). False for null and for fewer than 3 points (the
        /// formula gives false there anyway).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool Inside(float2[] ring, float2 p)
        {
            int n = ring == null ? 0 : ring.Length;
            bool inside = false;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                float2 a = ring[i], b = ring[j];
                if ((a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
            }
            return inside;
        }

        /// <summary>Plan distance from p to the segment a-b; u is the segment parameter of the nearest point (0 for a segment shorter
        /// than 1e-4 m).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float SegDistance(float2 p, float2 a, float2 b, out float u)
        {
            float2 ab = b - a;
            float l2 = math.lengthsq(ab);
            u = l2 > 1e-8f ? math.saturate(math.dot(p - a, ab) / l2) : 0f;
            return math.distance(p, a + u * ab);
        }

        /// <summary>SegDistance without the parameter.</summary>
        public static float SegDistance(float2 p, float2 a, float2 b) => SegDistance(p, a, b, out _);

        /// <summary>The centerline length of the rectangle with the ring's plan perimeter P and area A, (P + sqrt(max(0, P^2 - 16 A))) / 4,
        /// in double over the xz of at(0..m-1) (m >= 1). The ring is implicitly closed (point m - 1 connects to point 0); A = |shoelace|
        /// relative to point 0. Exact for an L x W rectangle and for any constant-width band. Not checked for finite: the callers do.
        /// SkiSlopeClassifier.EquivalentRectLength and RunSourceRules.RingFacts (the catalog's LengthRect) share it. The points come
        /// through a struct accessor, so the call allocates nothing (the classifier's zero-allocation rule).</summary>
        public static double RectLength<T>(int m, ref T at) where T : struct, IRingPoints
        {
            float3 p0 = at.At(0);
            double x0 = p0.x, z0 = p0.z;
            double per = 0.0, s2 = 0.0;
            for (int k = 0; k < m; k++)
            {
                float3 pk = at.At(k), pl = at.At(k + 1 < m ? k + 1 : 0);
                double ax = pk.x - x0, az = pk.z - z0, bx = pl.x - x0, bz = pl.z - z0;
                double dx = bx - ax, dz = bz - az;
                per += Math.Sqrt(dx * dx + dz * dz);
                s2 += ax * bz - bx * az;
            }
            double area = Math.Abs(0.5 * s2);
            double disc = per * per - 16.0 * area;
            if (!(disc > 0.0))
                disc = 0.0;
            return (per + Math.Sqrt(disc)) * 0.25;
        }

        /// <summary>RectLength over the first m points of an array.</summary>
        public static double RectLength(float3[] pts, int m)
        {
            var at = new ArrayPoints(pts);
            return RectLength(m, ref at);
        }
    }

    /// <summary>Point k of a ring, as stored (x, y, z).</summary>
    public interface IRingPoints
    {
        float3 At(int k);
    }

    /// <summary>The ring is a float3 array.</summary>
    public struct ArrayPoints : IRingPoints
    {
        private readonly float3[] m_Points;
        public ArrayPoints(float3[] points) { m_Points = points; }
        public float3 At(int k) => m_Points[k];
    }
}
