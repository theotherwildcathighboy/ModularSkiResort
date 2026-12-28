// r37: the 1.1 trail tool painted its stretches with the North American table in both grading schemes (TrailStrokeToolSystem used
// the band table directly), so a European black stretch showed the North American double-black red. Both tools now
// color a stretch through SlopeBandColors.SchemeColor: the North American table at the band, or the European table at the cell
// key (DisplayUnits.StripKey). The tables are UnityEngine colors in a game system (not linked here): the key is tested, the wiring by source.
// - TB-SC1 the color index of a stretch by scheme, band and grade (the stroke's inputs: SkiSlopeClassifier.BandOf of the stretch grade)
// - TB-SC2 the tables: European key 3 is black and key 4 the route's orange; North American key 4 (double black) is red
// - TB-SC3 SchemeColor picks the table by scheme, and every trail tool color site goes through it (no bare BandColors left)

using System.IO;
using SkiResortMod.Systems;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void SchemeColorTests()
        {
            byte Key(float grade, bool eu) => DisplayUnits.StripKey((byte)SkiSlopeClassifier.BandOf(grade), grade, eu);
            // TB-SC1: NA keys are the bands; EU: 10 % green, 20 % the blue piste (key 5), the blue band the red piste (2), black 3, route 4
            float[] grades = { 0.03f, 0.10f, 0.20f, 0.30f, 0.45f, 0.70f };
            var na = new byte[grades.Length];
            var eu = new byte[grades.Length];
            for (int i = 0; i < grades.Length; i++)
            {
                na[i] = Key(grades[i], false);
                eu[i] = Key(grades[i], true);
            }
            Check(string.Join(",", na) == "0,1,1,2,3,4", "TB-SC1", "North American stretch keys are " + string.Join(",", na) + " (want 0,1,1,2,3,4)");
            Check(string.Join(",", eu) == "0,1,5,2,3,4", "TB-SC1", "European stretch keys are " + string.Join(",", eu) + " (want 0,1,5,2,3,4)");

            string root = FindRepoRoot();
            string sys = Path.Combine(root, "mod", "SkiResortMod", "Systems");
            string fb = File.ReadAllText(Path.Combine(sys, "SlopeBandColors.cs"));
            string heat = File.ReadAllText(Path.Combine(sys, "SkiRunDrawFeedbackSystem.cs"));
            // TB-SC2: the table rows (index order) as written
            int naAt = fb.IndexOf("internal static readonly UnityEngine.Color[] BandColors =", System.StringComparison.Ordinal);
            int euAt = fb.IndexOf("internal static readonly UnityEngine.Color[] BandColorsEu =", System.StringComparison.Ordinal);
            string[] naRows = naAt >= 0 ? fb.Substring(naAt).Split('}')[0].Split('\n') : new string[0];
            string[] euRows = euAt >= 0 ? fb.Substring(euAt).Split('}')[0].Split('\n') : new string[0];
            System.Collections.Generic.List<string> Colors(string[] rows)
            {
                var l = new System.Collections.Generic.List<string>();
                foreach (string r in rows)
                    if (r.Contains("new UnityEngine.Color("))
                        l.Add(r.Trim());
                return l;
            }
            var naC = Colors(naRows);
            var euC = Colors(euRows);
            Check(naC.Count == 5 && euC.Count == 6 && naC[4].Contains("0.85f, 0.20f, 0.10f") && euC[3].Contains("(BlackGray, BlackGray") &&
                  euC[4].Contains("0.95f, 0.55f, 0.05f") && euC[2].Contains("0.85f, 0.15f, 0.12f") && euC[5] == naC[2].Replace("KeyAlpha[2]", "KeyAlpha[5]"),
                  "TB-SC2", "the color tables no longer read NA double black red, EU red / black / route orange / blue piste at keys 2..5");

            // TB-SC3: the helper and its callers
            Check(fb.Contains("return eu ? BandColorsEu[CellKey(band, grade, true)] : BandColors[band];") &&
                  heat.Contains("Color = SlopeBandColors.SchemeColor(b, segGrade != null && s < segGrade.Length ? segGrade[s] : 0f, eu),") &&
                  fb.Contains("internal static bool EuNow => DisplayState.Scheme == GradeScheme.European;"), "TB-SC3",
                  "SchemeColor does not pick the table by scheme, or the run heat map does not use it");
            string tool = File.ReadAllText(Path.Combine(sys, "TrailStrokeToolSystem.cs"));
            string area = File.ReadAllText(Path.Combine(sys, "TrailStrokeToolSystem.Area.cs"));
            int uses = 0;
            foreach (string src in new[] { tool, area })
                for (int at = src.IndexOf("SlopeBandColors.SchemeColor(", System.StringComparison.Ordinal); at >= 0;
                     at = src.IndexOf("SlopeBandColors.SchemeColor(", at + 1, System.StringComparison.Ordinal))
                    uses++;
            Check(!tool.Contains("SlopeBandColors.BandColors") && !area.Contains("SlopeBandColors.BandColors") && uses == 4 &&
                  tool.Contains("SchemeColor((byte)(drop ? p.Band : p.SteepBand), drop ? p.DropGrade : p.MaxGrade, SlopeBandColors.EuNow)") &&
                  // the overlay rebuilds on a scheme change (BuildDrawn's rule is TrailOverlayRules.RedrawDue, TB-OV4)
                  tool.Contains("RedrawEveryFrames, m_DrawnEu,") && tool.Contains("SlopeBandColors.EuNow))"), "TB-SC3",
                  $"the trail tool still paints a stretch without the scheme ({uses} SchemeColor site(s), want 4: built trails, the stroke's and pending lines (Lines), steepest bar, fall line)");
        }
    }
}
