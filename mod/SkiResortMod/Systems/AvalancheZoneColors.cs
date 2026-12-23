// AvalancheZoneColors: the colors of the map's avalanche areas (SkiAvalancheMapSystem). Pure. Three classes (AvalancheAreaRules) as three
// steps of brightness from yellow over red to dark purple, so they stay apart without color vision. The fill lets the ground show through,
// one dark edge runs around the whole area. tests/TrailBatch checks both on snow, on grass and on the info view's gray (AV-M6).
// The legend beside the game's panel gets the same values (Css), so there is no second copy.

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    internal static class AvalancheZoneColors
    {
        public const float FillAlpha = 0.72f;
        /// <summary>The edge's width (m) at line scale 1. It grows with the zoom, but not past what its box holds on a steep slope.</summary>
        public const float EdgeM = 3f, EdgeMaxM = 14f;

        /// <summary>sRGB. Class 0 is the edge.</summary>
        public static float4 Of(byte cls)
        {
            switch (cls)
            {
                case 0: return new float4(0.13f, 0.05f, 0.10f, 0.9f);
                case AvalancheAreaRules.Small: return new float4(1.00f, 0.86f, 0.25f, FillAlpha);
                case AvalancheAreaRules.Large: return new float4(0.90f, 0.27f, 0.13f, FillAlpha);
                default: return new float4(0.33f, 0.04f, 0.36f, FillAlpha);
            }
        }

        /// <summary>The color of a class as the UI reads it ("#rrggbb"), without the alpha: a legend swatch has no ground under it.</summary>
        public static string Css(byte cls)
        {
            int3 c = (int3)math.round(Of(cls).xyz * 255f);
            return $"#{c.x:x2}{c.y:x2}{c.z:x2}";
        }

        public static float Width(in AreaLine line, float lineScale) => line.Class == 0 ? math.clamp(EdgeM * lineScale, EdgeM, EdgeMaxM) : line.Width;
    }
}
