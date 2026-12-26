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

        /// <summary>The starting line is an arch, lowest at its two ends (AvalancheLookRules.CrownAt): each row beside it keeps only its part
        /// below that line, from the path outward.</summary>
        private static void TrimHead(List<SlideRow> rows, float2[] sides, float lengthM, float halfM, uint seed)
        {
            SlideLook k = SlideLook.Of(SlidePathRules.AboveM + SlidePathRules.ZoneOf(lengthM), SlidePathRules.AboveM + lengthM);
            k.HalfCapM = halfM / AvalancheSlabRules.DepositFan;
            k.Sides = sides;
            float room = halfM + AvalancheSlabRules.WallInsetM, deepest = AvalancheLookRules.CrownArchMaxM * 1.44f + AvalancheLookRules.CrownJagM + AvalancheLookRules.CrownStepShare * room;
            const float step = 0.5f;
            int above = 0;
            for (int i = 0; i < rows.Count && rows[i].AtM < deepest; i++)
            {
                SlideRow r = rows[i];
                float2 Part(float2 edge, float side)
                {
                    float w = math.distance(r.Mid.xz, edge), o = 0f;
                    while (o < w && AvalancheLookRules.CrownAt(side * math.min(w, o + step), room, k, seed) <= SlidePathRules.AboveM + r.AtM)
                        o = math.min(w, o + step);
                    return w > 0f ? math.lerp(r.Mid.xz, edge, o / w) : edge;
                }
                if (AvalancheLookRules.CrownAt(0f, room, k, seed) > SlidePathRules.AboveM + r.AtM)
                    above = i + 1;
                r.Left = Part(r.Left, -1f);
                r.Right = Part(r.Right, 1f);
                rows[i] = r;
            }
            rows.RemoveRange(0, above);
        }

        /// <summary>A slide on a trail: its saved row's <paramref name="path"/>, <paramref name="release"/> and <paramref name="halfM"/>, as the look
        /// takes them. Nothing farther than <paramref name="reachM"/> from the <paramref name="runout"/> is hit.</summary>
        public static SlideSnow OnTrail(Func<float2, float> h, float2[] path, float2 release, float halfM, byte size, float2[] runout, float reachM)
        {
            var rows = new List<SlideRow>();
            uint seed = SlideWidthRules.SeedOf(release);
            float2[] sides = SlideWidthRules.Sides(h, path, halfM, seed);
            SlideWidthRules.Rows(h, path, sides, halfM, rows);
            var zone = new AvalancheZone { Release = release, TopY = h(path[0]), LengthM = SlidePathRules.Length(path), HalfM = halfM, Size = size };
            TrimHead(rows, sides, zone.LengthM, halfM, seed);
            return new SlideSnow(zone, rows, runout, reachM);
        }

        /// <summary>The size that arrives at a point, 0 beside the snow and where only a size 1 slide arrives.</summary>
        public byte Arrives(float2 p) => AvalancheAreaRules.Arrives(ref m_Rows, m_Zone, m_Toe, p);

        /// <summary>The slide hits this point (a skier, a place on a road).</summary>
        public bool Hits(float2 p) => m_Runout == null ? Arrives(p) > 0 :
            HazardSlideRules.PolylineDist2(m_Runout, p) <= m_ReachM * m_ReachM && AvalancheAreaRules.Covers(ref m_Rows, m_Zone, m_Toe, p);

        /// <summary>A slide on a trail hits a building (its plan corners in order).</summary>
        public bool Hits(float2 c0, float2 c1, float2 c2, float2 c3) =>
            HazardSlideRules.QuadInCorridor(m_Runout, m_ReachM, c0, c1, c2, c3) && AvalancheAreaRules.Touches(ref m_Rows, m_Zone, m_Toe, c0, c1, c2, c3);

        /// <summary>A slide on a trail runs under a lift's line.</summary>
        public bool Under(float2 a, float2 b) =>
            HazardSlideRules.ChordInCorridor(m_Runout, m_ReachM, a, b) && AvalancheAreaRules.Over(ref m_Rows, m_Zone, m_Toe, a, b);
    }
}
