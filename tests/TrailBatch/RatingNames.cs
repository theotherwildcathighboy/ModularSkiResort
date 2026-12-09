// r39: the 1.1 trail tool's tooltip and notices named the North American band in both grading schemes (TrailTooltipSystem.Band read
// SkiResort.SlopeBand[..] through DisplayText.Key, which has no @EU variants), so a European player read "Black diamond". The names now come
// from DisplayUnits.RatingNameKey: the band name in North American grading, the piste class at the crux grade in European grading.
// - TB-RN1 the keys by scheme, band and grade (a fraction), and NaN (no grade: the hardest class the band can be)
// - TB-RN2 every key the rule returns exists in LocaleEN
// - TB-RN3 the wiring: TrailTooltipSystem's Band takes the grade and the scheme, and every BAND argument passes a grade

using System.IO;
using SkiResortMod.Systems;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void RatingNameTests()
        {
            string Na(int band, float g) => DisplayUnits.RatingNameKey(band, g, false);
            string Eu(int band, float g) => DisplayUnits.RatingNameKey(band, g, true);

            // TB-RN1
            Check(Na(0, 0.02f) == "SkiResort.SlopeBand[Flat]" && Na(1, 0.20f) == "SkiResort.SlopeBand[Green]" && Na(2, 0.30f) == "SkiResort.SlopeBand[Blue]" &&
                  Na(3, 0.45f) == "SkiResort.SlopeBand[Black]" && Na(4, 0.70f) == "SkiResort.SlopeBand[DoubleBlack]", "TB-RN1",
                  "North American names are not the band names");
            Check(Eu(0, 0.02f) == "SkiResort.SlopeBand[Flat]" && Eu(1, 0.10f) == "SkiResort.EuClass[Green]" && Eu(1, 0.20f) == "SkiResort.EuClass[Blue]" &&
                  Eu(2, 0.30f) == "SkiResort.EuClass[Red]" && Eu(3, 0.45f) == "SkiResort.EuClass[Black]" && Eu(4, 0.70f) == "SkiResort.EuClass[Route]", "TB-RN1",
                  $"European names by grade: {Eu(1, 0.10f)}, {Eu(1, 0.20f)}, {Eu(2, 0.30f)}, {Eu(3, 0.45f)}, {Eu(4, 0.70f)}");
            Check(Eu(1, float.NaN) == "SkiResort.EuClass[Blue]" && Eu(3, float.NaN) == "SkiResort.EuClass[Black]" && Na(3, float.NaN) == "SkiResort.SlopeBand[Black]",
                  "TB-RN1", "no grade: European green band should read the blue piste (never easier than it may be)");
            Check(Na(9, 0.5f) == "SkiResort.SlopeBand[Flat]" && Eu(-1, 0.5f) == "SkiResort.SlopeBand[Flat]", "TB-RN1", "an out-of-range band is not Flat");

            // TB-RN2
            string root = FindRepoRoot();
            string sys = Path.Combine(root, "mod", "SkiResortMod", "Systems");
            string locale = File.ReadAllText(Path.Combine(root, "mod", "SkiResortMod", "LocaleEN.cs"));
            foreach (bool eu in new[] { false, true })
                for (int b = 0; b <= 4; b++)
                    foreach (float g in new[] { 0.05f, 0.20f, float.NaN })
                    {
                        string key = DisplayUnits.RatingNameKey(b, g, eu);
                        Check(locale.Contains("{ \"" + key + "\","), "TB-RN2", $"no LocaleEN entry for {key}");
                    }

            // TB-RN3
            string tt = File.ReadAllText(Path.Combine(sys, "TrailTooltipSystem.cs")) + File.ReadAllText(Path.Combine(sys, "TrailTooltipSystem.Bowls.cs"));
            int bandArgs = 0, withGrade = 0;
            for (int at = tt.IndexOf("(\"BAND\", Band(", System.StringComparison.Ordinal); at >= 0;
                 at = tt.IndexOf("(\"BAND\", Band(", at + 1, System.StringComparison.Ordinal))
            {
                bandArgs++;
                int close = tt.IndexOf("))", at, System.StringComparison.Ordinal);
                if (close > at && tt.Substring(at, close - at).Contains(","))
                    withGrade += tt.Substring(at + 9, close - at - 9).Contains(", ") ? 1 : 0;
            }
            Check(tt.Contains("DisplayUnits.RatingNameKey((int)band, grade, DisplayState.Scheme == GradeScheme.European)") &&
                  !tt.Contains("\"SkiResort.SlopeBand[\" + band") && bandArgs == 5 && withGrade == 5, "TB-RN3",
                  $"the trail tooltip names a band without the scheme or a grade ({withGrade} of {bandArgs} BAND argument(s) pass a grade, want 5 of 5)");
        }
    }
}
