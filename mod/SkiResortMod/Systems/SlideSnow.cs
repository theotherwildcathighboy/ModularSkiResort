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
        }

        /// <summary>A slide on a trail: its saved row's <paramref name="path"/>, <paramref name="release"/> and <paramref name="halfM"/>, as the look
        /// takes them. Nothing farther than <paramref name="reachM"/> from the <paramref name="runout"/> is hit.</summary>
        public static SlideSnow OnTrail(Func<float2, float> h, float2[] path, float2 release, float halfM, byte size, float2[] runout, float reachM)
        {
            var rows = new List<SlideRow>();
            SlideWidthRules.Rows(h, path, SlideWidthRules.Sides(h, path, halfM, SlideWidthRules.SeedOf(release)), halfM, rows);
            var zone = new AvalancheZone { Release = release, TopY = h(path[0]), LengthM = SlidePathRules.Length(path), HalfM = halfM, Size = size };
            return new SlideSnow(zone, rows, runout, reachM);
        }

        /// <summary>The size that arrives at a point, 0 beside the snow and where only a size 1 slide arrives.</summary>
        public byte Arrives(float2 p) => AvalancheAreaRules.Arrives(ref m_Rows, m_Zone, m_Toe, p);

        /// <summary>The slide hits this point (a skier, a place on a road).</summary>
        public bool Hits(float2 p) => m_Runout == null ? Arrives(p) > 0 :
            HazardSlideRules.PolylineDist2(m_Runout, p) <= m_ReachM * m_ReachM && AvalancheAreaRules.Covers(ref m_Rows, m_Zone, m_Toe, p);
    }
}
