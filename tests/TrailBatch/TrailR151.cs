// r151 D17: the draw tooltip and the built trail show one rating.
//   TB-R151a  TrailRules.RatingShown: the area rater's band and grade when it rated (the 13 % spine window loses to the 14 % ring
//             crux), the spine profile's steepest window when it did not (no terrain heights)
//   TB-R151b  every reader goes through it: the draw readout (TrailStrokeToolSystem.Readout), the hover, the BUILT notice
//             (TrailSystem.Create), and the draw tooltip reads live.Band / live.Grade, not the profile

using System;
using System.IO;
using SkiResortMod.Systems;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void R151RatingShownTests()
        {
            var profile = new TrailProfile { MaxGrade = 0.13f, Band = SlopeBand.Blue };
            TrailRules.RatingShown(profile, true, SlopeBand.Black, 0.14f, out SlopeBand band, out float grade);
            Check(band == SlopeBand.Black && Math.Abs(grade - 0.14f) < 1e-6f, "TB-R151a", $"rated: the ring's {band} {grade:P0}, not the window's");
            TrailRules.RatingShown(profile, false, SlopeBand.Black, 0.14f, out band, out grade);
            Check(band == SlopeBand.Blue && Math.Abs(grade - 0.13f) < 1e-6f, "TB-R151a", $"not rated: the window's {band} {grade:P0}");
            TrailRules.RatingShown(default, false, SlopeBand.Flat, 0f, out band, out grade);
            Check(band == SlopeBand.Flat && grade == 0f, "TB-R151a", "an empty profile reads flat 0");

            string sys = Path.Combine(FindRepoRoot(), "mod", "SkiResortMod", "Systems");
            string tool = File.ReadAllText(Path.Combine(sys, "TrailStrokeToolSystem.cs"));
            string create = File.ReadAllText(Path.Combine(sys, "TrailSystem.cs"));
            string tip = File.ReadAllText(Path.Combine(sys, "TrailTooltipSystem.cs"));
            Check(tool.Contains("RatingShown(live.Profile, ringRated, ringBand, ringGrade, out live.Band, out live.Grade)") &&
                  tool.Contains("RatingShown(HoverProfile, rated, band, grade,"), "TB-R151b", "the draw readout and the hover use RatingShown");
            Check(create.Contains("TrailRules.RatingShown(profile, ringRated, ringBand, ringGrade, out SlopeBand band"), "TB-R151b", "Create (the BUILT notice) uses RatingShown");
            Check(tip.Contains("Band(live.Band, live.Grade)") && tip.Contains("DisplayText.Slope(live.Grade)") && !tip.Contains("Slope(p.MaxGrade)"),
                  "TB-R151b", "the draw tooltip reads the shown rating, not the profile's window");
        }
    }
}
