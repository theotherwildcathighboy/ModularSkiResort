// The slope band colors of every overlay (the run heat map, the slope overlay, the trail tool): one table per grading scheme, one
// alpha per strip key. The alpha look and its reasons: EngineNotes/SkiRunDrawFeedbackSystem.md, Overlay.

namespace SkiResortMod.Systems
{
    internal static class SlopeBandColors
    {
        /// <summary>Fill alpha per strip key (DisplayUnits.StripKey 0..5): flat, green, blue band (European red), black, double black
        /// (European ski route), European blue. One table for the heat-map and the slope overlay (the heat-map takes
        /// the overlay's softer alphas).</summary>
        public static readonly float[] KeyAlpha = { 0.35f, 0.35f, 0.40f, 0.55f, 0.50f, 0.40f };
        /// <summary>Black cells: a lighter black, so the band reads in low evening light. The European black uses the same.</summary>
        public const float BlackGray = 0.15f;

        /// <summary>Band colors, index = (int)SlopeBand = the North American strip key. Alpha KeyAlpha (black: the lighter
        /// BlackGray).</summary>
        internal static readonly UnityEngine.Color[] BandColors =
        {
            new UnityEngine.Color(0.60f, 0.60f, 0.60f, KeyAlpha[0]),
            new UnityEngine.Color(0.20f, 0.75f, 0.30f, KeyAlpha[1]),
            new UnityEngine.Color(0.20f, 0.45f, 0.95f, KeyAlpha[2]),
            new UnityEngine.Color(BlackGray, BlackGray, BlackGray, KeyAlpha[3]),
            new UnityEngine.Color(0.85f, 0.20f, 0.10f, KeyAlpha[4]),
        };

        /// <summary>The same in European grading (display only), index = the cell key (CellKey): green band under 15 % = green
        /// piste, blue band = red piste, black, double black = the ski route's orange, and key 5 = a green-band cell at 15 % or more (the
        /// blue piste). The North American table never sees key 5.</summary>
        internal static readonly UnityEngine.Color[] BandColorsEu =
        {
            new UnityEngine.Color(0.60f, 0.60f, 0.60f, KeyAlpha[0]),
            new UnityEngine.Color(0.20f, 0.75f, 0.30f, KeyAlpha[1]),
            new UnityEngine.Color(0.85f, 0.15f, 0.12f, KeyAlpha[2]),
            new UnityEngine.Color(BlackGray, BlackGray, BlackGray, KeyAlpha[3]),
            new UnityEngine.Color(0.95f, 0.55f, 0.05f, KeyAlpha[4]),
            new UnityEngine.Color(0.20f, 0.45f, 0.95f, KeyAlpha[5]),
        };

        /// <summary>The strip key of a cell or segment (DisplayUnits.StripKey, shared with the slope overlay).</summary>
        private static byte CellKey(byte band, float grade, bool eu) => DisplayUnits.StripKey(band, grade, eu);

        /// <summary>THE band color of a stretch in the grading scheme shown: the North American table at the band, or the European table
        /// at the cell key (DisplayUnits.StripKey: a green-band stretch at 15 % or more is the blue piste, the blue band the red piste, double
        /// black the route). The run heat map's strips and the trail tool (stroke, built trails, steepest bar, fall lines) both use it. A band
        /// past DoubleBlack (none is drawn) reads Flat gray.</summary>
        internal static UnityEngine.Color SchemeColor(byte band, float grade, bool eu)
        {
            if (band > (byte)SlopeBand.DoubleBlack)
                band = (byte)SlopeBand.Flat;
            return eu ? BandColorsEu[CellKey(band, grade, true)] : BandColors[band];
        }

        /// <summary>The grading scheme the overlays draw in (Options, or the city theme for Auto).</summary>
        internal static bool EuNow => DisplayState.Scheme == GradeScheme.European;
    }
}
