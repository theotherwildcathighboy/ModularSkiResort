// The avalanche sizes 1 to 5 on trails (AvalancheSizeRules, pure) and where the game uses them.
//   AV-Z1 the table (literal), each size larger than the one before; AV-Z2 the roll: the shares, danger and load shift them, the same
//   answer from saved facts; AV-Z3 a short or a low slope caps the size; AV-Z4 long and narrow at every size; AV-Z5 source gates: the
//   dice come before the path, the size drives buildings, lifts, roads, cloud and clear time, people are read with injuries off only.

using System;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace ResortBatch
{
    public static class AvalancheSizeTests
    {
        private static Func<bool, string, string, bool> s_Check;

        private static void Check(bool ok, string id, string what) => s_Check(ok, id, what);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Table();
            Roll();
            Slope();
            Shape();
            Sources();
        }

        private static void Table()
        {
            float[] runout = { 60f, 120f, 250f, 450f, 800f }, half = { 7.5f, 12.5f, 20f, 30f, 45f }, margin = { 0f, 10f, 20f, 20f, 20f };
            int[] buildings = { 0, 0, 1, 3, 5 };
            double[] patrol = { 2, 6, 12, 24, 48 }, none = { 2, 12, 36, 48, 72 };
            for (byte s = 1; s <= 5; s++)
                Check(AvalancheSizeRules.RunoutM(s) == runout[s - 1] && AvalancheSizeRules.HalfWidthM(s, AvalancheSizeRules.PathM(s)) == half[s - 1] &&
                      AvalancheSizeRules.MarginM(s) == margin[s - 1] && AvalancheSizeRules.Buildings(s) == buildings[s - 1] &&
                      AvalancheSizeRules.ClearHours(s, true) == patrol[s - 1] && AvalancheSizeRules.ClearHours(s, false) == none[s - 1] &&
                      AvalancheSizeRules.Harms(s) == s > 1, "AV-Z1", $"size {s} is not the table's row");
            Check(AvalancheSizeRules.Legacy == 3 && AvalancheSizeRules.RunoutM(0) == 60f && AvalancheSizeRules.RunoutM(9) == 800f, "AV-Z1", "a saved slide without a size is not a 3, or a bad size is not clamped");
        }

        private static void Roll()
        {
            double[] share = { 0.50, 0.30, 0.15, 0.04, 0.01 };
            for (byte s = 1; s <= 5; s++)
                Check(Math.Abs(AvalancheSizeRules.ShareOf(s, 1.0) - share[s - 1]) < 1e-6, "AV-Z2", $"size {s}: share at even odds is not {share[s - 1]:P0}");
            Check(Math.Abs(AvalancheSizeRules.Odds(0.4, 0.0) - 0.6) < 1e-9 && Math.Abs(AvalancheSizeRules.Odds(1.0, 1.0) - 1.8) < 1e-9 &&
                  AvalancheSizeRules.Odds(double.NaN, double.NaN) >= 0.6, "AV-Z2", "the odds do not run from 0.6 to 1.8");
            foreach (double h in new[] { 0.45, 0.7, 1.0 })
            {
                var n = new int[6];
                const int days = 200000;
                for (int d = 0; d < days; d++)
                    n[AvalancheSizeRules.Roll(h, h, AvalancheSizeRules.Dice(-123456 + d % 97 * 1000, 98765, d, 0))]++;
                double odds = AvalancheSizeRules.Odds(h, h);
                bool fit = n[0] == 0;
                for (byte s = 1; s <= 5; s++)
                    fit &= Math.Abs(n[s] / (double)days - AvalancheSizeRules.ShareOf(s, odds)) < 0.005;
                Check(fit, "AV-Z2", $"danger and load {h:F2}: the rolled sizes ({n[1]}, {n[2]}, {n[3]}, {n[4]}, {n[5]} of {days}) do not follow the shares");
                Console.WriteLine($"INFO  AV-Z2 sizes at danger and load {h:F2}: {100.0 * n[1] / days:F0} / {100.0 * n[2] / days:F0} / {100.0 * n[3] / days:F0} / {100.0 * n[4] / days:F1} / {100.0 * n[5] / days:F1} %");
            }
            Check(AvalancheSizeRules.ShareOf(5, 1.8) > 4.0 * AvalancheSizeRules.ShareOf(5, 1.0) && AvalancheSizeRules.ShareOf(1, 1.8) < 0.35, "AV-Z2", "high danger does not make large slides likelier");
            Check(AvalancheSizeRules.Roll(0.5, 0.5, 0.0) == 1 && AvalancheSizeRules.Roll(0.5, 0.5, 0.999999) == 5, "AV-Z2", "the ends of the dice are not sizes 1 and 5");
            Check(AvalancheSizeRules.Dice(100, 200, 7, 0) == AvalancheSizeRules.Dice(100, 200, 7, 0) && AvalancheSizeRules.Dice(100, 200, 7, 0) != AvalancheSizeRules.Dice(100, 200, 7, 10) &&
                  AvalancheSizeRules.Dice(100, 200, 7, 0) != HazardSlideRules.Dice(100, 200, 7), "AV-Z2", "the size dice are not of their own, or change between two reads");
        }

        private static void Slope()
        {
            byte At(float path, float grade) => AvalancheSizeRules.MaxSize(path, m => grade * m);
            Check(At(80f, 0.6f) == 1 && At(120f, 0.6f) == 2 && At(200f, 0.6f) == 3 && At(300f, 0.6f) == 4 && At(500f, 0.6f) == 5, "AV-Z3",
                $"a steep slope 80, 120, 200, 300 and 500 m long carries sizes {At(80f, 0.6f)}, {At(120f, 0.6f)}, {At(200f, 0.6f)}, {At(300f, 0.6f)} and {At(500f, 0.6f)}, not 1 to 5");
            Check(At(90f, 0.6f) == 1 && At(91f, 0.6f) == 2, "AV-Z3", "a size needs a path longer than the smaller size runs");
            Check(At(830f, 0.20f) == 3 && At(830f, 0.12f) == 1, "AV-Z3", $"a long slope with little drop caps the size (got {At(830f, 0.20f)} and {At(830f, 0.12f)})");
            Check(AvalancheSizeRules.MaxSize(830f, m => float.NaN) == 1, "AV-Z3", "no height data still carries a large slide");
        }

        private static void Shape()
        {
            for (byte s = 1; s <= 5; s++)
                for (float len = 30f; len <= AvalancheSizeRules.PathM(s); len += 10f)
                {
                    float wide = 2f * AvalancheSizeRules.HalfWidthM(s, len);
                    if (len >= 40f && !AvalancheSlabRules.ReadsAsSlide(len, wide, 0f))
                        Check(false, "AV-Z4", $"a size {s} slide {len:F0} m long is {wide:F0} m wide");
                }
            Check(AvalancheSizeRules.HalfWidthM(5, 100f) == 20f, "AV-Z4", "a short slide is not narrower");
        }

        private static void Sources()
        {
            string Src(string f) => File.ReadAllText(Path.Combine("mod/SkiResortMod/Systems", f));
            string slide = Src("SkiHazardSystem.Slide.cs"), day = Src("SkiHazardSystem.Daytime.cs");
            int step = slide.IndexOf("private bool SlideStep(", StringComparison.Ordinal), dice = slide.IndexOf("dice < chance", step, StringComparison.Ordinal),
                aim = slide.IndexOf("Aimed(trail, m, size)", step, StringComparison.Ordinal), occ = slide.IndexOf("Occupancy(trail, aimed", step, StringComparison.Ordinal);
            Check(step > 0 && dice > step && aim > dice && occ > aim, "AV-Z5", "SlideStep does not roll the dice, then the size and the path, then the occupancy");
            Check(slide.Contains("AvalancheSizeRules.Buildings(m.Slide.m_Size)") && slide.Contains("AvalancheSizeRules.ClearHours(size, patrol)") &&
                  slide.Contains("if (!AvalancheSizeRules.Harms(m.Slide.m_Size))") && slide.Contains("if (AvalancheSizeRules.Harms(size))") && day.Contains("AvalancheSizeRules.Harms(m.Slide.m_Size)"),
                "AV-Z5", "the size does not drive the buildings, the clear time, the lifts, the roads and the injuries");
            Check(slide.Contains("SkiResortSettings.AvalancheInjuriesOn ? null : WithPeople(") && slide.Contains("Game.Citizens.CurrentBuilding"), "AV-Z5",
                "the people in the buildings are not read by vanilla's own test, or also with injuries on");
        }
    }
}
