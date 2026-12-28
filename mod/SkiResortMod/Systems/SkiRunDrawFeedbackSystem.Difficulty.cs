// Difficulty view for the drawing tooltip: the crux band beside the readout's own (rated) band.
// Reads m_Result under TryGetReadout's gates, so it is valid only when the readout is.

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRunDrawFeedbackSystem
    {
        /// <summary>Easier: the rule rates the trail easier than the ground of its steepest pitch, and the band shown says so. A band that only
        /// the display hysteresis holds down is not easier.</summary>
        public struct Difficulty
        {
            public bool Valid;
            public SlopeBand CruxBand;
            public bool Easier;
        }

        /// <summary>True only when TryGetReadout is true (same gates, same one-frame lag).</summary>
        public bool TryGetDifficulty(out Difficulty d)
        {
            d = default;
            if (!TryGetReadout(out Readout r) || !r.Valid)
                return false;
            SlopeResult res = m_Result;
            d.Valid = true;
            d.CruxBand = res.CruxBand;
            d.Easier = res.Note == SlopeNote.Capped && r.Band < res.CruxBand;
            return true;
        }
    }
}
