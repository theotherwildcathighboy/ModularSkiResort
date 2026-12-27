// The snow of one slide, for everything the game hits with it: the rows it is drawn with (SlideWidthRules.Rows) and its end. Pure.
//   A slide on a trail   hits what its snow covers, no farther up than its reach from the runout: the start zone itself hurts nothing.
//   A slide of the map   hits where the avalanche map says it arrives (AvalancheAreaRules.Arrives), on the same rows.
// EngineNotes/SlideWidthRules.md

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    internal sealed class SlideSnow
    {
        private struct RowList : ISlideRows
        {
            public SlideRow[] A;
            public SlideRow this[int i] => A[i];
        }

        private RowList m_Rows;
        private readonly AvalancheZone m_Zone;
        private readonly SlideToe m_Toe;
        private readonly float2[] m_Runout;   // null: a slide of the map
        private readonly float m_ReachM;
        private readonly float2 m_Lo, m_Hi;   // the box around everything within reach of the runout

        /// <summary>A slide of the map, by the rows it is drawn with.</summary>
        public SlideSnow(AvalancheZone zone, List<SlideRow> rows)
        {
            m_Rows = new RowList { A = rows.ToArray() };
            zone.RowFrom = 0;
            zone.RowCount = rows.Count;
            m_Zone = zone;
            m_Toe = SlideWidthRules.Toe(ref m_Rows, m_Zone);
        }

        private SlideSnow(AvalancheZone zone, List<SlideRow> rows, float2[] runout, float reachM) : this(zone, rows)
        {
            m_Runout = runout;
            m_ReachM = reachM;
            HazardSlideRules.CorridorBounds(runout, reachM + 0.1f, out m_Lo, out m_Hi);   // 0.1: more than the rounding
        }

        /// <summary>A slide on a trail: its saved row's <paramref name="path"/>, <paramref name="release"/> and <paramref name="halfM"/>, as the look
        /// takes them. Nothing farther than <paramref name="reachM"/> from the <paramref name="runout"/> is hit.</summary>
        public static SlideSnow OnTrail(Func<float2, float> h, float2[] path, float2 release, float halfM, byte size, float2[] runout, float reachM)
        {
            var work = new Work(h, path, release, halfM, size, runout, reachM);
            while (work.Step())
            {
            }
            return work.Snow;
        }

        /// <summary>The work of OnTrail in small parts, for a caller that spreads it over frames.</summary>
        internal sealed class Work
        {
            private const int RowsAStep = 32, HeadRowsAStep = 2;

            private readonly Func<float2, float> m_H;
            private readonly float2[] m_Path, m_Runout;
            private readonly float m_HalfM, m_ReachM, m_LengthM;
            private readonly byte m_Size;
            private readonly float2 m_Release;
            private readonly uint m_Seed;
            private readonly SlideWidthRules.SideWork m_Sides;
            private readonly SpineFrame m_Frame;
            private readonly List<SlideRow> m_Rows = new List<SlideRow>();
            private int m_Trimmed, m_Above;
            private bool m_SidesDone;

            /// <summary>The answer, after the last Step.</summary>
            public SlideSnow Snow { get; private set; }

            public Work(Func<float2, float> h, float2[] path, float2 release, float halfM, byte size, float2[] runout, float reachM)
            {
                m_H = h;
                m_Path = path;
                m_Release = release;
                m_HalfM = halfM;
                m_Size = size;
                m_Runout = runout;
                m_ReachM = reachM;
                m_LengthM = SlidePathRules.Length(path);
                m_Seed = SlideWidthRules.SeedOf(release);
                m_Sides = new SlideWidthRules.SideWork(h, path, halfM, m_Seed);
                m_Frame = new SpineFrame(SlidePathRules.Frame(path, halfM));
            }

            /// <summary>One part of the work. False: Snow is there.</summary>
            public bool Step()
            {
                int n = SlideWidthRules.RowCount(m_LengthM);
                if (!m_SidesDone)
                    m_SidesDone = !m_Sides.Step();
                else if (m_Rows.Count < n)
                    for (int to = math.min(n, m_Rows.Count + RowsAStep); m_Rows.Count < to; )
                        m_Rows.Add(SlideWidthRules.RowOf(m_H, m_Frame, m_Sides.Sides, m_LengthM, m_Rows.Count));
                else if (!TrimHead())
                {
                    m_Rows.RemoveRange(0, m_Above);
                    var zone = new AvalancheZone { Release = m_Release, TopY = m_H(m_Path[0]), LengthM = m_LengthM, HalfM = m_HalfM, Size = m_Size };
                    Snow = new SlideSnow(zone, m_Rows, m_Runout, m_ReachM);
                    return false;
                }
                return true;
            }

            /// <summary>The starting line is an arch, lowest at its two ends (AvalancheLookRules.CrownAt): each row beside it keeps only its part
            /// below that line, from the path outward. False: no row is left to look at.</summary>
            private bool TrimHead()
            {
                SlideLook k = SlideLook.Of(SlidePathRules.AboveM + SlidePathRules.ZoneOf(m_LengthM), SlidePathRules.AboveM + m_LengthM);
                k.HalfCapM = m_HalfM / AvalancheSlabRules.DepositFan;
                k.Sides = m_Sides.Sides;
                float room = m_HalfM + AvalancheSlabRules.WallInsetM, deepest = AvalancheLookRules.CrownArchMaxM * 1.44f + AvalancheLookRules.CrownJagM + AvalancheLookRules.CrownStepShare * room;
                const float step = 0.5f;
                for (int to = m_Trimmed + HeadRowsAStep; m_Trimmed < to; m_Trimmed++)
                {
                    if (m_Trimmed >= m_Rows.Count || m_Rows[m_Trimmed].AtM >= deepest)
                        return false;
                    SlideRow r = m_Rows[m_Trimmed];
                    float2 Part(float2 edge, float side)
                    {
                        float w = math.distance(r.Mid.xz, edge), o = 0f;
                        while (o < w && AvalancheLookRules.CrownAt(side * math.min(w, o + step), room, k, m_Seed) <= SlidePathRules.AboveM + r.AtM)
                            o = math.min(w, o + step);
                        return w > 0f ? math.lerp(r.Mid.xz, edge, o / w) : edge;
                    }
                    if (AvalancheLookRules.CrownAt(0f, room, k, m_Seed) > SlidePathRules.AboveM + r.AtM)
                        m_Above = m_Trimmed + 1;
                    r.Left = Part(r.Left, -1f);
                    r.Right = Part(r.Right, 1f);
                    m_Rows[m_Trimmed] = r;
                }
                return true;
            }
        }

        /// <summary>False: a slide on a trail hits nothing in this circle, by its distance from the runout. A cheap answer before the exact ones.</summary>
        public bool MayHit(float2 mid, float radiusM)
        {
            float far = m_ReachM + radiusM + 0.1f;   // more than the rounding
            return m_Runout == null || !(HazardSlideRules.PolylineDist2(m_Runout, mid) > far * far);
        }

        /// <summary>The size that arrives at a point, 0 beside the snow and where only a size 1 slide arrives.</summary>
        public byte Arrives(float2 p) => AvalancheAreaRules.Arrives(ref m_Rows, m_Zone, m_Toe, p);

        /// <summary>The slide hits this point (a skier, a place on a road).</summary>
        public bool Hits(float2 p) => m_Runout == null ? Arrives(p) > 0 :
            HazardSlideRules.PolylineDist2(m_Runout, p) <= m_ReachM * m_ReachM && AvalancheAreaRules.Covers(ref m_Rows, m_Zone, m_Toe, p);

        /// <summary>A slide on a trail hits a building (its plan corners in order).</summary>
        public bool Hits(float2 c0, float2 c1, float2 c2, float2 c3)
        {
            HazardSlideRules.Circle(c0, c1, c2, c3, out float2 mid, out float radius);
            return MayHit(mid, radius) && HazardSlideRules.QuadInCorridor(m_Runout, m_ReachM, c0, c1, c2, c3) && AvalancheAreaRules.Touches(ref m_Rows, m_Zone, m_Toe, c0, c1, c2, c3);
        }

        /// <summary>A slide on a trail runs under a lift's line. Most lines of a city lie outside its box, which costs next to nothing.</summary>
        public bool Under(float2 a, float2 b) =>
            !math.any(math.max(a, b) < m_Lo) && !math.any(math.min(a, b) > m_Hi) && HazardSlideRules.ChordInCorridor(m_Runout, m_ReachM, a, b) && AvalancheAreaRules.Over(ref m_Rows, m_Zone, m_Toe, a, b);
    }
}
