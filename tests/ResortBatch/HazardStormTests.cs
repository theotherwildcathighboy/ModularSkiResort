// Storm holds (1.1 T354e, T354-DESIGN section 5, owner call 9): the pure rules of StormRules and the source gates of the reader.
//   AV-W1  Severity and level: the thresholds (chair 0.65, gondola 0.80, tram 1.00), dull cloud alone never holds (MinPrecip), NaN reads 0.
//   AV-W2  Classes: fixedGrip and detachable are chairs, gondola 2, tram 3, unknown 0 (never held); the order chair first, tram last.
//   AV-W3  The fixture climates' years: INFO per climate (storm hours per class at 100 %); chairs hold at least as long as gondolas, gondolas
//          as long as trams, no climate holds more than 8 % of its year, the calibrated high-top climate holds a few hours.
//   AV-W4  Hold-over: a lift stays held through the hour after the storm; the year table wraps.
//   AV-W5  Exposed: the upper third of an area with 30 m of vertical or more.
//   AV-W6  Frequency: 200 % holds at least as many hours as 100 %, 25 % at most as many.
//   AV-W7  Source gates: the readers (SkiRiderSystem.Day.cs) read StormHeld in the boarding and the loop inputs; the storm file calls no
//          custody API; the setting exists with its locale; the ribbon passes the debris span to Lay.
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;

namespace ResortBatch
{
    public static class HazardStormTests
    {
        private const string ClimateDir = "tests/ResortBatch/fixtures/climate";
        private const string SystemsDir = "mod/SkiResortMod/Systems";
        private static Func<bool, string, string, bool> s_Check;
        private static bool Check(bool ok, string id, string msg) => s_Check(ok, "hazard/" + id, msg);

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Levels();
            Classes();
            Years();
            HoldOver();
            Exposure();
            Frequency();
            Sources();
        }

        private static void Levels()
        {
            Check(StormRules.LevelOf(0.64f) == 0 && StormRules.LevelOf(0.65f) == 1 && StormRules.LevelOf(0.79f) == 1 && StormRules.LevelOf(0.80f) == 2 &&
                  StormRules.LevelOf(0.99f) == 2 && StormRules.LevelOf(1.00f) == 3, "AV-W1", "levels: 0.65 chairs, 0.80 gondolas, 1.00 trams");
            Check(StormRules.Severity(0.2f, 1f, 1f, 100) == 0f, "AV-W1", "drizzle under MinPrecip never holds, whatever the cloud");
            Check(Math.Abs(StormRules.Severity(0.5f, 0.6f, 0.2f, 100) - (0.5f + 0.3f * 0.6f)) < 1e-5f, "AV-W1", "severity = precipitation x f + 0.3 x the worse of cloud and fog");
            Check(Math.Abs(StormRules.Severity(0.5f, 0.2f, 0.9f, 100) - (0.5f + 0.3f * 0.9f)) < 1e-5f, "AV-W1", "fog counts when it is the worse");
            Check(StormRules.Severity(float.NaN, 0.5f, 0.5f, 100) == 0f && StormRules.Severity(0.5f, float.NaN, float.NaN, 100) > 0f, "AV-W1", "NaN precipitation reads 0, NaN cloud reads 0");
            Check(StormRules.LevelOf(0.5f * 0.5f) == 0 && StormRules.LevelOf(float.NaN) == 0, "AV-W1", "NaN severity holds nothing");
        }

        private static void Classes()
        {
            Check(StormRules.ClassOf("fixedGrip") == 1 && StormRules.ClassOf("detachable") == 1 && StormRules.ClassOf("gondola") == 2 &&
                  StormRules.ClassOf("tram") == 3 && StormRules.ClassOf("") == 0 && StormRules.ClassOf(null) == 0, "AV-W2", "classes: chairs 1, gondola 2, tram 3, unknown 0");
            Check(StormRules.Holds(1, 1) && !StormRules.Holds(2, 1) && StormRules.Holds(2, 2) && !StormRules.Holds(3, 2) && StormRules.Holds(3, 3) &&
                  !StormRules.Holds(0, 3) && !StormRules.Holds(1, 0), "AV-W2", "a chair stops first, the tram last, an unknown type never");
        }

        private static void Years()
        {
            foreach (string name in new[] { "ContinentalMountainVillageClimate", "PolarTwinMountainClimate", "R2cgHighTopCalibratedClimate", "TemperateRiverDeltaClimate" })
            {
                string path = Path.Combine(ClimateDir, name + ".csv");
                if (!Check(File.Exists(path), "AV-W3", "missing " + path))
                    continue;
                string[] lines = File.ReadAllLines(path).Skip(1).Where(l => l.Length > 0).ToArray();
                var precip = new float[lines.Length];
                var cloud = new float[lines.Length];
                for (int i = 0; i < lines.Length; i++)
                {
                    string[] c = lines[i].Split(',');
                    precip[i] = float.Parse(c[3], CultureInfo.InvariantCulture);
                    cloud[i] = float.Parse(c[5], CultureInfo.InvariantCulture);
                }
                int[] n = StormRules.YearHours(precip, cloud, null, 100);
                Console.WriteLine($"INFO  AV-W3 {name}: {n[0]} storm hours of {precip.Length} (chairs {n[1]}, gondolas {n[2]}, trams {n[3]})");
                Check(n[1] >= n[2] && n[2] >= n[3] && n[0] == n[1], "AV-W3", $"{name}: chairs hold at least as long as gondolas, gondolas as long as trams");
                Check(n[0] * 100 <= precip.Length * 8, "AV-W3", $"{name}: at most 8 % of the year ({n[0]} of {precip.Length})");
                if (name.StartsWith("R2cg", StringComparison.Ordinal))
                    Check(n[1] >= 4 && n[1] <= 24, "AV-W3", $"the calibrated high-top climate holds chairs a few hours a year ({n[1]})");
            }
        }

        private static void HoldOver()
        {
            var p = new float[48];
            var c = new float[48];
            p[10] = 0.6f;
            c[10] = 0.9f;
            Check(StormRules.LevelAt(p, c, null, 10, 100) == 2 && StormRules.LevelAt(p, c, null, 11, 100) == 2 && StormRules.LevelAt(p, c, null, 12, 100) == 0 &&
                  StormRules.LevelAt(p, c, null, 9, 100) == 0, "AV-W4", "a storm hour holds through the next hour only");
            p[10] = 0f;
            p[47] = 0.6f;
            c[47] = 0.9f;
            Check(StormRules.LevelAt(p, c, null, 0, 100) == 2, "AV-W4", "the table wraps: hour 0 follows the year's last hour");
            Check(StormRules.LevelAt(p, c, null, -1, 100) == 0 && StormRules.LevelAt(p, c, null, 48, 100) == 0 && StormRules.LevelAt(null, c, null, 0, 100) == 0, "AV-W4", "an hour outside the table or no table holds nothing");
        }

        private static void Exposure()
        {
            Check(StormRules.Exposed(900f, 0f, 1000f) && StormRules.Exposed(667f, 0f, 1000f) && !StormRules.Exposed(660f, 0f, 1000f), "AV-W5", "the top third of a 1,000 m vertical");
            Check(!StormRules.Exposed(125f, 100f, 120f) && !StormRules.Exposed(120f, 100f, 125f) && StormRules.Exposed(125f, 100f, 130f), "AV-W5", "an area needs 30 m of vertical");
            Check(!StormRules.Exposed(float.NaN, 0f, 1000f), "AV-W5", "an unknown top height is never exposed");
        }

        private static void Frequency()
        {
            var p = new float[96];
            var c = new float[96];
            for (int i = 0; i < 96; i += 6)
            {
                p[i] = 0.3f + 0.01f * i;
                c[i] = 0.6f;
            }
            int lo = StormRules.YearHours(p, c, null, 25)[0], mid = StormRules.YearHours(p, c, null, 100)[0], hi = StormRules.YearHours(p, c, null, 200)[0];
            Check(lo <= mid && mid <= hi && hi > lo, "AV-W6", $"storm hours grow with the frequency option ({lo} / {mid} / {hi} at 25 / 100 / 200 %)");
        }

        private static void Sources()
        {
            string day = Path.Combine(SystemsDir, "SkiRiderSystem.Day.cs"), storm = Path.Combine(SystemsDir, "SkiHazardSystem.Storm.cs");
            string rib = Path.Combine(SystemsDir, "TrailRibbonSystem.cs"), set = "mod/SkiResortMod/Settings/SkiResortSettings.cs", loc = "mod/SkiResortMod/Settings/LocaleEN.cs";
            if (!Check(File.Exists(day) && File.Exists(storm) && File.Exists(rib), "AV-W7", "no source files (run from the repo root)"))
                return;
            string d = File.ReadAllText(day), s = File.ReadAllText(storm);
            Check(System.Text.RegularExpressions.Regex.Matches(d, @"SkiHazardSystem\.StormHeld\(").Count == 2, "AV-W7", "SkiRiderSystem.Day.cs reads StormHeld twice (the boarding inputs and the loop gate)");
            Check(!s.Contains("Custody") && !s.Contains("ReleaseRider") && !s.Contains("Teleport"), "AV-W7", "the storm file calls no custody API");
            Check(File.ReadAllText(rib).Contains("TrailRibbonRules.Lay(shape, at => TrailRibbonRules.SegmentAt(segs, stepM, at), keep, seed, debris)"), "AV-W7", "the ribbon passes the debris span to Lay");
            Check(File.ReadAllText(set).Contains("public bool StormHolds") && File.ReadAllText(loc).Contains("nameof(SkiResortSettings.StormHolds)"), "AV-W7", "the Storm holds option and its locale exist");
        }
    }
}
