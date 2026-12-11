// WetMask: the wet layer of a texel rect, shared by the cat track tool's guard and the Quick runs scan. WaterUtils.SampleDepth over a
// depth at each texel center, sampled only where one of the four water nodes the bilinear sample reads is deeper than the depth less a
// margin: a bilinear sample never exceeds its largest node, so every skipped texel is dry. Node indices are clamped exactly as SampleDepth
// clamps them (WaterUtils.cs:80-96). At the 9 km2 cap a full sample per texel would cost a long frame; dry land costs a few table reads
// per texel. Main thread; the scratch arrays are reused.

using System;
using Game.Simulation;
using Unity.Collections;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    internal sealed class WetMask
    {
        private int[] m_A0 = new int[0], m_A1 = new int[0], m_B0 = new int[0], m_B1 = new int[0];
        private float[] m_X = new float[0], m_Z = new float[0];
        private bool[] m_Node = new bool[0];

        /// <summary>Sets wet[l * w + k] = 1 where the water at the texel center (xOf(k), zOf(l)) is deeper than wetDepthM. The caller
        /// clears wet; the rest is left as it was.</summary>
        public void Fill(ref WaterSurfaceData<SurfaceWater> water, int w, int d, Func<int, float> xOf, Func<int, float> zOf, float wetDepthM,
            byte[] wet)
        {
            int3 res = water.resolution;
            float3 sc = water.scale, of = water.offset;
            if (m_A0.Length < w)
            {
                m_A0 = new int[w];
                m_A1 = new int[w];
                m_X = new float[w];
            }
            if (m_B0.Length < d)
            {
                m_B0 = new int[d];
                m_B1 = new int[d];
                m_Z = new float[d];
            }
            int a0 = int.MaxValue, a1 = int.MinValue, b0 = int.MaxValue, b1 = int.MinValue;
            for (int k = 0; k < w; k++)
            {
                m_X[k] = xOf(k);
                int f = (int)math.floor((m_X[k] + of.x) * sc.x);
                m_A0[k] = math.clamp(f, 0, res.x - 1);
                m_A1[k] = math.clamp(f + 1, 0, res.x - 1);
                a0 = Math.Min(a0, m_A0[k]);
                a1 = Math.Max(a1, m_A1[k]);
            }
            for (int l = 0; l < d; l++)
            {
                m_Z[l] = zOf(l);
                int f = (int)math.floor((m_Z[l] + of.z) * sc.z);
                m_B0[l] = math.clamp(f, 0, res.z - 1);
                m_B1[l] = math.clamp(f + 1, 0, res.z - 1);
                b0 = Math.Min(b0, m_B0[l]);
                b1 = Math.Max(b1, m_B1[l]);
            }
            int nw = a1 - a0 + 1, nd = b1 - b0 + 1;
            if (m_Node.Length < nw * nd)
                m_Node = new bool[nw * nd];
            NativeArray<SurfaceWater> depths = water.depths;
            for (int j = 0; j < nd; j++)
                for (int i = 0; i < nw; i++)
                    m_Node[j * nw + i] = WaterUtils.ToWorldSpace(ref water, depths[(b0 + j) * res.x + a0 + i].m_Depth) > wetDepthM - 0.01f;
            for (int l = 0; l < d; l++)
            {
                int r0 = (m_B0[l] - b0) * nw - a0, r1 = (m_B1[l] - b0) * nw - a0;
                for (int k = 0; k < w; k++)
                {
                    int i0 = m_A0[k], i1 = m_A1[k];
                    if (!m_Node[r0 + i0] && !m_Node[r0 + i1] && !m_Node[r1 + i0] && !m_Node[r1 + i1])
                        continue;
                    if (WaterUtils.SampleDepth(ref water, new float3(m_X[k], 0f, m_Z[l])) > wetDepthM)
                        wet[l * w + k] = 1;
                }
            }
        }
    }
}
