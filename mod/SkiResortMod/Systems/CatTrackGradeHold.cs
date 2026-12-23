// Grading only the end of a built cat track: the ground a solve must leave alone, and the ground a grade changed, for its undo.
//   * GradeHold: the bed of the track that stays, and the beds of the other cat tracks. A grade's raster ends in a round cap at both ends of
//     its path. Without the hold the cap at the inner end would flatten the track's own bed, and the other one the bed of the host.
//   * GroundPatch: the base heights of a rect before and after a write.
// Pure file: System + Unity.Mathematics (tests/GradeBatch EndStretch.cs). Engine notes: EngineNotes/TrailSystem.TrackEarth.md

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The ground an end stretch's grade keeps: every texel nearer to the kept part of the track than to the stretch, and every
    /// texel on another cat track.</summary>
    public sealed class GradeHold
    {
        private readonly float2[] m_Moved;
        private readonly List<float2> m_KeptA = new List<float2>(), m_KeptB = new List<float2>();
        private readonly float4[] m_Boxes;

        /// <summary>The outlines of the other cat tracks. The solve also takes them as crossed runs (GradeObstacles.Runs), so the bench meets
        /// their ground without a step.</summary>
        public readonly List<float2[]> Corridors;

        /// <param name="moved">The path of the regraded stretch (GradePath.Xz).</param>
        /// <param name="kept">The center line of the rest of the track, from the seam on.</param>
        /// <param name="corridors">The other cat tracks' outlines near the stretch.</param>
        /// <param name="reach">The raster's reach (GradeRaster.Bounds): a kept segment farther than that from the raster holds nothing.</param>
        public GradeHold(float2[] moved, IReadOnlyList<float2> kept, List<float2[]> corridors, float reach)
        {
            m_Moved = moved;
            Corridors = corridors ?? new List<float2[]>();
            m_Boxes = GradeRaster.KeepBoxes(Corridors, 0f) ?? new float4[0];
            float2 lo = new float2(float.MaxValue), hi = new float2(float.MinValue);
            foreach (float2 p in moved)
            {
                lo = math.min(lo, p);
                hi = math.max(hi, p);
            }
            lo -= 2f * reach;
            hi += 2f * reach;
            for (int i = 0; kept != null && i + 1 < kept.Count; i++)
                if (math.all(math.max(kept[i], kept[i + 1]) >= lo) && math.all(math.min(kept[i], kept[i + 1]) <= hi))
                {
                    m_KeptA.Add(kept[i]);
                    m_KeptB.Add(kept[i + 1]);
                }
        }

        public bool Keeps(float2 c)
        {
            for (int k = 0; k < Corridors.Count; k++)
            {
                float4 b = m_Boxes[k];
                if (c.x >= b.x && c.y >= b.y && c.x <= b.z && c.y <= b.w && RingMath.Inside(Corridors[k], c))
                    return true;
            }
            if (m_KeptA.Count == 0)
                return false;
            float moved = float.PositiveInfinity;
            for (int i = 0; i + 1 < m_Moved.Length; i++)
                moved = math.min(moved, RingMath.SegDistance(c, m_Moved[i], m_Moved[i + 1], out float _));
            for (int i = 0; i < m_KeptA.Count; i++)
                if (RingMath.SegDistance(c, m_KeptA[i], m_KeptB[i], out float _) <= moved)
                    return true;
            return false;
        }

        /// <summary>Puts the kept texels of a built raster back to their ground (no zone, so no guard reads them) and counts the changed
        /// texels and the earthwork again.</summary>
        public void Apply(GradeMap map, GradeRaster r)
        {
            r.Changed = 0;
            r.CutM3 = r.FillM3 = r.MaxCutM = r.MaxFillM = 0f;
            for (int t = 0; t < r.Zone.Length; t++)
            {
                if (r.Zone[t] == 0 && r.After[t] == r.Before[t])
                    continue;
                if (Keeps(map.TexelCenter(r.X0 + t % r.W, r.Z0 + t / r.W)))
                {
                    r.After[t] = r.Before[t];
                    r.Zone[t] = 0;
                    continue;
                }
                float dh = r.After[t] - r.Before[t];
                if (dh == 0f)
                    continue;
                r.Changed++;
                if (dh < 0f)
                {
                    r.CutM3 += -dh * r.TexelAreaM2;
                    r.MaxCutM = math.max(r.MaxCutM, -dh);
                }
                else
                {
                    r.FillM3 += dh * r.TexelAreaM2;
                    r.MaxFillM = math.max(r.MaxFillM, dh);
                }
            }
        }
    }

    /// <summary>The base heights of one written rect, for the undo of the write. Never saved.</summary>
    public sealed class GroundPatch
    {
        public int4 Rect;
        public ushort[] Pre, After;

        /// <summary>The rect's heights with this write taken back: a texel that still holds what was written gets its old height, one that
        /// was changed since keeps its ground (<paramref name="foreign"/> counts those). <paramref name="now"/> is not changed.</summary>
        public ushort[] TakeBack(ushort[] now, out int restored, out int foreign)
        {
            restored = foreign = 0;
            var r = (ushort[])now.Clone();
            for (int t = 0; t < r.Length; t++)
            {
                if (After[t] == Pre[t])
                    continue;
                if (now[t] == After[t])
                {
                    r[t] = Pre[t];
                    restored++;
                }
                else
                    foreign++;
            }
            return r;
        }
    }
}
