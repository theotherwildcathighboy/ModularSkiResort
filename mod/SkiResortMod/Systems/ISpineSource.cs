// The spine seam between the trails (T2a) and the ski carriers (S1a, PLAN-1.1 wave 1): a carrier moves along "a spine", whatever owns it.
// S1a backs it with GroomerCenterline spines of corridor runs until trails merge, T2a backs it with trail entities (TrailSpines: a
// managed PolylineSpine per trail, or the Burst-friendly TrailBufferSpine over a SkiTrailPoint buffer). One contract for both:
//   * arc length s in meters from the top (the first point; order = skiing direction), clamped to [0, LengthM];
//   * position in plan (x, z) in meters, unit tangent in plan pointing downhill along the trail, half the trail width in meters;
//   * the spine is the polyline through the points, width linear between two points (the SkiTrailPoint save contract).
// Heights are not part of it: the terrain is the truth (TerrainUtils.SampleHeight at the position).
// If S1a lands its own ISpineSource first, keep ONE interface with this contract (the wave-2 merge resolves it).
// S1a copy (r8/ski-carriers): the interface and SpineMath are byte-identical to r8/trails-a; PolylineSpine keeps its own arc table here
// (r8/custody has no TrailRules). Wave merge: take r8/trails-a's file; S1a uses only ISpineSource, the (float2[], float[]) constructor and
// SpineMath.Offset, which it keeps. Then link TrailRules.cs into tests/LiftBatch next to this file.
// Pure file: Unity.Mathematics only (host-linked by tests/LiftBatch).

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public interface ISpineSource
    {
        /// <summary>The spine length in plan (m).</summary>
        float LengthM { get; }

        /// <summary>Position (plan x, z in m), unit tangent in skiing direction and half-width (m) at arc length s (clamped).</summary>
        void Sample(float s, out float2 position, out float2 tangent, out float halfWidthM);
    }

    /// <summary>A spine over managed arrays (positions in m, full widths in m). The arc table is built once.</summary>
    public sealed class PolylineSpine : ISpineSource
    {
        private readonly float2[] m_Pos;
        private readonly float[] m_Width;
        private readonly float[] m_Arc;

        public PolylineSpine(float2[] pos, float[] fullWidth)
        {
            m_Pos = pos;
            m_Width = fullWidth;
            m_Arc = new float[pos.Length];
            for (int i = 1; i < pos.Length; i++)
                m_Arc[i] = m_Arc[i - 1] + math.distance(pos[i - 1], pos[i]);
        }

        public float LengthM => m_Arc.Length > 0 ? m_Arc[m_Arc.Length - 1] : 0f;

        public void Sample(float s, out float2 position, out float2 tangent, out float halfWidthM)
        {
            if (m_Pos.Length < 2)
            {
                position = m_Pos.Length > 0 ? m_Pos[0] : float2.zero;
                tangent = new float2(0f, 1f);
                halfWidthM = m_Width.Length > 0 ? m_Width[0] * 0.5f : 0f;
                return;
            }
            float d = math.clamp(s, 0f, LengthM);
            int lo = 0, hi = m_Arc.Length - 1;   // the segment k with m_Arc[k] <= d < m_Arc[k + 1]
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (m_Arc[mid] <= d)
                    lo = mid;
                else
                    hi = mid;
            }
            int k = lo;
            float seg = m_Arc[k + 1] - m_Arc[k];
            float f = seg > 1e-6f ? math.saturate((d - m_Arc[k]) / seg) : 0f;
            position = math.lerp(m_Pos[k], m_Pos[k + 1], f);
            tangent = SpineMath.Tangent(m_Pos[k], m_Pos[k + 1]);
            halfWidthM = 0.5f * math.lerp(m_Width[k], m_Width[k + 1], f);
        }
    }

    public static class SpineMath
    {
        /// <summary>The unit direction from a to b; (0, 1) for a zero-length segment.</summary>
        public static float2 Tangent(float2 a, float2 b)
        {
            float2 d = b - a;
            float l = math.length(d);
            return l > 1e-6f ? d / l : new float2(0f, 1f);
        }

        /// <summary>The point at lateral offset <paramref name="lateralM"/> from the spine (positive = right of the skiing direction).</summary>
        public static float2 Offset(float2 position, float2 tangent, float lateralM) => position + new float2(tangent.y, -tangent.x) * lateralM;
    }
}
