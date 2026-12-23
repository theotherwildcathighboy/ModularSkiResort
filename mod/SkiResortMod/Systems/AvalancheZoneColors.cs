// AvalancheZoneColors: how the map's avalanche paths are drawn (SkiAvalancheMapSystem). Pure. The color is the largest slide a path can
// carry, sizes 2 to 5: four steps of brightness from pale yellow to dark purple, so they stay apart without color vision, and the band is as
// wide as that slide. Pale bands have a dark edge and dark ones a white edge: readable on snow, on grass and on the info view's gray.
// tests/TrailBatch checks both (AV-M6).

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    internal static class AvalancheZoneColors
    {
        /// <summary>The edge around a band (m on each side) and the thinnest band, at line scale 1. Both grow with the zoom.</summary>
        public const float EdgeM = 2f, ThinM = 4f;
        /// <summary>A path with a building, a road or a track in it has a wider edge.</summary>
        public const float ExposedEdge = 2.5f;

        /// <summary>sRGB.</summary>
        public static float4 Fill(byte size)
        {
            switch (size)
            {
                case 5: return new float4(0.30f, 0.05f, 0.33f, 1f);
                case 4: return new float4(0.75f, 0.12f, 0.20f, 1f);
                case 3: return new float4(0.98f, 0.55f, 0.15f, 1f);
                default: return new float4(1.00f, 0.90f, 0.45f, 1f);
            }
        }

        public static float4 Edge(byte size) => size >= 4 ? new float4(1f, 1f, 1f, 1f) : new float4(0.16f, 0.08f, 0.02f, 1f);

        /// <summary>All paths as draw calls: the small sizes lowest, each size its edges before its bands. Projected lines need no height.</summary>
        public static void Draw<Z, S>(ref Z zones, float lineScale, ref S to) where Z : struct, IZoneList where S : struct, ITrailOverlaySink
        {
            for (byte size = 2; size <= AvalancheSizeRules.Max; size++)
                for (int pass = 0; pass < 2; pass++)
                    for (int k = 0; k < zones.Count; k++)
                    {
                        AvalancheZone z = zones.Zone(k);
                        if (z.Size != size)
                            continue;
                        float width = math.max(2f * z.HalfM, ThinM * lineScale);
                        if (pass == 0)
                            width += 2f * EdgeM * math.max(1f, 0.5f * lineScale) * (z.Exposed != 0 ? ExposedEdge : 1f);
                        float4 color = pass == 0 ? Edge(size) : Fill(size);
                        for (int i = z.From + 1; i < z.From + z.Count; i++)
                        {
                            float3 a = zones.Point(i - 1), b = zones.Point(i);
                            to.Draw(new TrailOverlayCmd
                            {
                                Kind = TrailOverlayCmd.Line, Style = 2, Outline = color, Fill = color, Round = new float2(1f, 1f),
                                A = new float3(a.x, 0f, a.z), B = new float3(b.x, 0f, b.z), Width = width,
                            });
                        }
                    }
        }
    }
}
