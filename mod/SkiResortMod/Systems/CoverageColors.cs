// CoverageColors: how a trail is drawn while a grooming shed, a pump house or an avalanche cannon is placed or selected (SkiCoverageOverlaySystem). Pure.
// Four steps of brightness, so they stay apart without color vision, and an uncovered trail is also drawn narrower. Dark colors have a white
// edge and light ones a dark edge: readable on snow and on summer grass. tests/TrailBatch checks both (TB-CC).

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    internal static class CoverageColors
    {
        /// <summary>The band takes this part of the trail's width, inside these limits (m): the snow beside it stays visible.</summary>
        private const float WidthShare = 0.45f, MinWidthM = 4f, MaxWidthM = 14f, NotCoveredShare = 0.6f;

        /// <summary>The edge around the band (m on each side), and the thinnest band, at line scale 1. Both grow with the zoom.</summary>
        public const float EdgeM = 1.2f, ThinM = 3f;

        /// <summary>sRGB.</summary>
        public static float4 Fill(CoverageLook look)
        {
            switch (look)
            {
                case CoverageLook.Covered: return new float4(0.05f, 0.50f, 0.20f, 1f);
                case CoverageLook.ByFirst: return new float4(0.10f, 0.62f, 1.00f, 1f);
                case CoverageLook.ByAll: return new float4(0.70f, 0.90f, 1.00f, 1f);
                default: return new float4(0.24f, 0.24f, 0.26f, 1f);
            }
        }

        public static float4 Edge(CoverageLook look) =>
            look == CoverageLook.ByFirst || look == CoverageLook.ByAll ? new float4(0.03f, 0.10f, 0.22f, 1f) : new float4(1f, 1f, 1f, 1f);

        public static float WidthM(CoverageLook look, float trailM, float lineScale)
        {
            float w = math.clamp(WidthShare * trailM, MinWidthM, MaxWidthM);
            return math.max(look == CoverageLook.Not ? NotCoveredShare * w : w, (look == CoverageLook.Not ? NotCoveredShare : 1f) * ThinM * lineScale);
        }

        /// <summary>The color of one trail while a cannon is placed or selected (<paramref name="placing"/>): a cannon in the hand gains
        /// nothing on a trail that another one reaches.</summary>
        public static CoverageLook ForCannon(bool byThis, bool byOther, bool placing) =>
            byThis && !(placing && byOther) ? CoverageLook.ByFirst : byOther ? CoverageLook.Covered : CoverageLook.Not;

        /// <summary>The ring around a cannon at <paramref name="at"/>: it reaches a start zone inside.</summary>
        public static TrailOverlayCmd Reach(float3 at, float lineScale) => new TrailOverlayCmd
        {
            Kind = TrailOverlayCmd.Circle, Style = 2, Outline = Fill(CoverageLook.ByFirst), Fill = new float4(Fill(CoverageLook.ByFirst).xyz, 0f),
            OutlineWidth = 3f * lineScale, A = at, Width = 2f * AvalancheCannonRules.ReachM, Round = new float2(0f, 1f),
        };

        /// <summary>The bands of all trails as draw calls: the uncovered ones lowest, each color its edges before its bands, so where trails
        /// join the edges do not cut through. Projected lines need no height.</summary>
        public static void Draw(IEnumerable<KeyValuePair<TrailShape, CoverageLook>> trails, float lineScale, List<TrailOverlayCmd> into)
        {
            into.Clear();
            var order = new[] { CoverageLook.Not, CoverageLook.ByAll, CoverageLook.ByFirst, CoverageLook.Covered };
            foreach (CoverageLook look in order)
                for (int pass = 0; pass < 2; pass++)
                    foreach (KeyValuePair<TrailShape, CoverageLook> t in trails)
                    {
                        if (t.Value != look)
                            continue;
                        float4 color = pass == 0 ? Edge(look) : Fill(look);
                        TrailShape s = t.Key;
                        for (int i = 1; i < s.Count; i++)
                            into.Add(new TrailOverlayCmd
                            {
                                Kind = TrailOverlayCmd.Line, Style = 2, Outline = color, Fill = color, Round = new float2(1f, 1f),
                                A = new float3(s.Pos[i - 1].x, 0f, s.Pos[i - 1].y), B = new float3(s.Pos[i].x, 0f, s.Pos[i].y),
                                Width = WidthM(look, 0.5f * (s.Width[i - 1] + s.Width[i]), lineScale) + (pass == 0 ? 2f * EdgeM * math.max(1f, 0.5f * lineScale) : 0f),
                            });
                    }
        }
    }
}
