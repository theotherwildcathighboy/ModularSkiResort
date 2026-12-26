// Storm holds (1.1 T354e, T354-DESIGN section 5, owner call 9): the pure rules of StormRules and the source gates of the reader.
//   AV-W1  Severity and level: precipitation + 0.3 x cloudiness, the thresholds (chair 0.65, gondola 0.80, tram 1.00), no fog and no
//          frequency in the severity (critique M1, M5), dull cloud alone never holds (MinPrecip), NaN reads 0.
//   AV-W2  Classes: fixedGrip and detachable are chairs, gondola 2, tram 3, unknown 0 (never held); the order chair first, tram last.
//   AV-W3  The fixture climates' years (the plan): INFO per climate; events of at most 3 hours, one a day, the budget chairs 12 / gondolas 6 /
//          trams 3 hours, never over 8 % of the year (critique H2).
//   AV-W4  Hold-over and the live check: a lift stays held through the hour after the plan's hour; the plan needs the live precipitation at
//          MinPrecip (a weather pinned after the table was sampled holds nothing); the table wraps.
//   AV-W5  Exposed: the upper third of an area with 30 m of vertical or more, and within 300 m of the nearest trail top (critique M4).
//   AV-W6  Frequency scales the budget (25 % holds fewer hours than 100 %, 200 % more), never the class order.
//   AV-W7  Source gates: the readers (SkiRiderSystem.Day.cs) read StormHeld in the boarding, the wait, the loop and the line inputs; the storm file
//          calls no custody API; the setting exists with its locale; the ribbon passes the debris span to Lay; no fog in the storm code.
//   AV-W8  A pinned weather (the table in storm over a quarter of the year) holds nothing; a table with one long storm is cut to one event.
//   AV-W9  Critique H1: a storm hold is a timed wait: a one-lift resort in a 3-hour storm waits (WaitsForOpening), counts for the ski day,
//          stops boarding and the loop (its line still leaves: HazardRules.LineWaitsOut, LiftBatch TS125-STORM); a real close (the player's, a destroyed station, debris, a real top block) is not a wait.
//   AV-W10 r13 batch 5 seams (T354c x T354e x T354d): the hub reason of a storm-held lift is Storm (after a ruin and debris, before the
//          player's Close: pure, HubRules.LiftClosedWhyOf); ClosedWhyOf passes ReadClose's storm (no seam stub left); the two storm event
//          lines each raise their ledger kind (NoteStormEvent true at "stopped: storm", false at "open again", with the level left); NoteStormEvent
//          maps held to StormStop / StormOver (kinds 16 / 17); the powder rush line raises PowderRush (kind 10) with the line length and the
//          base station, only at RushLineMark or more; DropStormHolds (the option or the switch off) raises StormOver for each lift it
//          releases.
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
            Pinned();
            Wait();
            Sources();
            Seams();
        }

        private static void Levels()
        {
            Check(StormRules.LevelOf(0.64f) == 0 && StormRules.LevelOf(0.65f) == 1 && StormRules.LevelOf(0.79f) == 1 && StormRules.LevelOf(0.80f) == 2 &&
                  StormRules.LevelOf(0.99f) == 2 && StormRules.LevelOf(1.00f) == 3, "AV-W1", "levels: 0.65 chairs, 0.80 gondolas, 1.00 trams");
            Check(StormRules.Severity(0.2f, 1f) == 0f, "AV-W1", "drizzle under MinPrecip never holds, whatever the cloud");
            Check(Math.Abs(StormRules.Severity(0.5f, 0.6f) - (0.5f + 0.3f * 0.6f)) < 1e-5f, "AV-W1", "severity = precipitation + 0.3 x cloudiness");
            Check(StormRules.Severity(float.NaN, 0.5f) == 0f && StormRules.Severity(0.5f, float.NaN) > 0f, "AV-W1", "NaN precipitation reads 0, NaN cloud reads 0");
            Check(StormRules.LevelOf(float.NaN) == 0, "AV-W1", "NaN severity holds nothing");
        }

        private static void Classes()
        {
            Check(StormRules.ClassOf("fixedGrip") == 1 && StormRules.ClassOf("detachable") == 1 && StormRules.ClassOf("gondola") == 2 &&
                  StormRules.ClassOf("tram") == 3 && StormRules.ClassOf("") == 0 && StormRules.ClassOf(null) == 0 &&
                  StormRules.ClassOf("tbar") == 0 && !StormRules.Holds(StormRules.ClassOf("tbar"), 3), "AV-W2", "classes: chairs 1, gondola 2, tram 3, unknown 0");
            Check(StormRules.Holds(1, 1) && !StormRules.Holds(2, 1) && StormRules.Holds(2, 2) && !StormRules.Holds(3, 2) && StormRules.Holds(3, 3) &&
                  !StormRules.Holds(0, 3) && !StormRules.Holds(1, 0), "AV-W2", "a chair stops first, the tram last, an unknown type never");
        }

        private static void ReadFixture(string name, out float[] precip, out float[] cloud)
        {
            string[] lines = File.ReadAllLines(Path.Combine(ClimateDir, name + ".csv")).Skip(1).Where(l => l.Length > 0).ToArray();
            precip = new float[lines.Length];
            cloud = new float[lines.Length];
            for (int i = 0; i < lines.Length; i++)
            {
                string[] c = lines[i].Split(',');
                precip[i] = float.Parse(c[3], CultureInfo.InvariantCulture);
                cloud[i] = float.Parse(c[5], CultureInfo.InvariantCulture);
            }
        }

        private static readonly string[] s_Fixtures =
            { "ContinentalMountainVillageClimate", "PolarTwinMountainClimate", "R2cgHighTopCalibratedClimate", "TemperateRiverDeltaClimate" };

        private static void Years()
        {
            foreach (string name in s_Fixtures)
            {
                if (!Check(File.Exists(Path.Combine(ClimateDir, name + ".csv")), "AV-W3", "missing fixture " + name))
                    continue;
                ReadFixture(name, out float[] precip, out float[] cloud);
                byte[] plan = StormRules.BuildPlan(precip, cloud, 100, out int raw, out bool pinned);
                int[] n = StormRules.YearHours(plan);
                Console.WriteLine($"INFO  AV-W3 {name}: {raw} storm hours of {precip.Length}, {n[0]} held after the budget (chairs {n[1]}, gondolas {n[2]}, trams {n[3]})");
                Check(!pinned, "AV-W3", $"{name}: a real climate is not read as pinned");
                Check(n[1] <= StormRules.ChairHours && n[2] <= StormRules.GondolaHours && n[3] <= StormRules.TramHours && n[0] == n[1], "AV-W3",
                    $"{name}: within the budget chairs {StormRules.ChairHours} / gondolas {StormRules.GondolaHours} / trams {StormRules.TramHours}");
                Check(n[1] >= n[2] && n[2] >= n[3], "AV-W3", $"{name}: chairs hold at least as long as gondolas, gondolas as long as trams");
                Check(n[0] * 100 <= precip.Length * 8, "AV-W3", $"{name}: at most 8 % of the year ({n[0]} of {precip.Length})");
                // events: at most 3 consecutive hours, one a day
                var perDay = new System.Collections.Generic.Dictionary<int, int>();
                int run = 0, longest = 0;
                for (int h = 0; h < plan.Length; h++)
                {
                    run = plan[h] > 0 ? run + 1 : 0;
                    longest = Math.Max(longest, run);
                    if (plan[h] > 0)
                        perDay[h / 24] = perDay.TryGetValue(h / 24, out int d) ? d + 1 : 1;
                }
                Check(longest <= StormRules.MaxEventHours && perDay.Values.All(v => v <= StormRules.MaxEventHours), "AV-W3",
                    $"{name}: no event over {StormRules.MaxEventHours} hours, one event a day (longest {longest})");
                if (name.StartsWith("R2cg", StringComparison.Ordinal))
                    Check(n[1] >= 4, "AV-W3", $"the calibrated high-top climate still holds chairs a few hours a year ({n[1]})");
            }
        }

        private static void HoldOver()
        {
            var p = new float[48];
            var c = new float[48];
            p[10] = 0.6f;
            c[10] = 0.9f;   // severity 0.87: gondolas
            byte[] plan = StormRules.BuildPlan(p, c, 100, out _, out _);
            Check(plan[10] == 2 && StormRules.LevelAt(plan, 10, 0.6f) == 2 && StormRules.LevelAt(plan, 11, 0f) == 2 && StormRules.LevelAt(plan, 12, 0.6f) == 0 &&
                  StormRules.LevelAt(plan, 9, 0.6f) == 0, "AV-W4", "a planned hour holds through the next hour only (the hold-over needs no live rain)");
            Check(StormRules.LevelAt(plan, 10, 0.1f) == 0 && StormRules.LevelAt(plan, 10, float.NaN) == 0, "AV-W4", "the planned hour itself needs the live precipitation at MinPrecip");
            p[10] = 0f;
            p[47] = 0.6f;
            c[47] = 0.9f;
            plan = StormRules.BuildPlan(p, c, 100, out _, out _);
            Check(StormRules.LevelAt(plan, 0, 0f) == 2, "AV-W4", "the table wraps: hour 0 follows the year's last hour");
            Check(StormRules.LevelAt(plan, -1, 1f) == 0 && StormRules.LevelAt(plan, 48, 1f) == 0 && StormRules.LevelAt(null, 0, 1f) == 0, "AV-W4", "an hour outside the table or no table holds nothing");
        }

        private static void Exposure()
        {
            Check(StormRules.Exposed(900f, 0f, 1000f) && StormRules.Exposed(667f, 0f, 1000f) && !StormRules.Exposed(660f, 0f, 1000f), "AV-W5", "the top third of a 1,000 m vertical");
            Check(!StormRules.Exposed(125f, 100f, 120f) && !StormRules.Exposed(120f, 100f, 125f) && StormRules.Exposed(125f, 100f, 130f), "AV-W5", "an area needs 30 m of vertical");
            Check(!StormRules.Exposed(float.NaN, 0f, 1000f), "AV-W5", "an unknown top height is never exposed");
            Check(StormRules.NearTrail(300f * 300f) && !StormRules.NearTrail(301f * 301f) && !StormRules.NearTrail(float.MaxValue), "AV-W5", "a lift top more than 300 m from every trail top is not judged");
        }

        private static void Frequency()
        {
            ReadFixture("R2cgHighTopCalibratedClimate", out float[] p, out float[] c);
            int Hours(int f, int cls) => StormRules.YearHours(StormRules.BuildPlan(p, c, f, out _, out _))[cls];
            Check(Hours(25, 0) <= Hours(100, 0) && Hours(100, 0) <= Hours(200, 0) && Hours(25, 0) < Hours(200, 0), "AV-W6",
                $"held hours grow with the frequency option ({Hours(25, 0)} / {Hours(100, 0)} / {Hours(200, 0)} at 25 / 100 / 200 %)");
            Check(Hours(200, 3) <= 2 * StormRules.TramHours && Hours(200, 1) >= Hours(200, 2) && Hours(200, 2) >= Hours(200, 3) && Hours(200, 0) * 100 <= p.Length * 8, "AV-W6",
                "at 200 % the class order holds, the budget doubles at most, and the 8 % cap stands");
            // weak weather at 200 % does not turn into trams (the old frequency factor on precipitation did)
            var wp = new float[288];
            var wc = new float[288];
            for (int h = 10; h < 288; h += 40)
            {
                wp[h] = 0.4f;
                wc[h] = 0.6f;   // severity 0.58: no level
            }
            Check(StormRules.YearHours(StormRules.BuildPlan(wp, wc, 200, out _, out _))[0] == 0, "AV-W6", "frequency never lifts a calm hour over a threshold");
        }

        private static void Pinned()
        {
            var p = new float[288];
            var c = new float[288];
            for (int h = 0; h < 288; h++)
            {
                p[h] = 0.7f;
                c[h] = 0.5f;
            }
            byte[] plan = StormRules.BuildPlan(p, c, 100, out int raw, out bool pinned);
            Check(pinned && raw == 288 && StormRules.YearHours(plan)[0] == 0, "AV-W8", "a weather pinned all year holds nothing");
            // one 12-hour storm (fresh table, 4 % of the year): cut to one event of 3 hours; two storms on one day: the stronger one
            p = new float[288];
            c = new float[288];
            for (int h = 30; h < 42; h++)
            {
                p[h] = 0.8f;
                c[h] = 0.5f;
            }
            plan = StormRules.BuildPlan(p, c, 100, out raw, out pinned);
            int n = StormRules.YearHours(plan)[0];
            Check(!pinned && raw == 12 && n == 3, "AV-W8", $"a 12-hour storm holds one event of {StormRules.MaxEventHours} hours ({n})");
            p[26] = 0.7f;
            c[26] = 0.5f;   // a weaker storm earlier the same day (hours 24-47 are day 1)
            plan = StormRules.BuildPlan(p, c, 100, out _, out _);
            Check(plan[26] == 0 && StormRules.YearHours(plan)[0] == 3, "AV-W8", "two storms on one day: only the stronger one is held");
        }

        private static void Wait()
        {
            // a one-lift resort, a 3-hour storm: the line waits, the day counts the lift, boarding and the loop stop
            bool closedRiders = HazardRules.IsClosedForRiders(false, false, false, false, true);
            bool waits = HazardRules.WaitsForOpening(false, false, false, false, false, false, true);
            Check(closedRiders && waits && HazardRules.CountsForDay(closedRiders, waits), "AV-W9", "a storm hold stops boarding, waits and the ski day counts the lift");
            Check(HazardRules.IsClosedForLoop(false, false, true), "AV-W9", "the loop gate holds the carriers once empty in a storm");
            Check(!HazardRules.WaitsForOpening(true, false, false, false, false, false, true) && !HazardRules.WaitsForOpening(false, false, false, true, false, false, true) &&
                  !HazardRules.WaitsForOpening(false, false, false, false, true, false, true) && !HazardRules.WaitsForOpening(false, false, false, false, false, true, true), "AV-W9",
                "the player's Close, a destroyed station and debris are real closes: no wait even in a storm");
            Check(!HazardRules.WaitsForOpening(false, true, false, false, false, false, true) && HazardRules.WaitsForOpening(false, true, true, false, false, false, true), "AV-W9",
                "a real top block is no wait in a storm, a timed one still waits");
            Check(!HazardRules.WaitsForOpening(false, false, false, false, false, false, false), "AV-W9", "no storm and no timed block: nothing to wait for");
            Check(HazardRules.WaitsForOpening(false, true, true, false, false, false) == HazardRules.WaitsForOpening(false, true, true, false, false, false, false), "AV-W9", "the six-argument form is the timed-block wait");
        }

        private static void Sources()
        {
            string day = Path.Combine(SystemsDir, "SkiRiderSystem.Day.cs"), storm = Path.Combine(SystemsDir, "SkiHazardSystem.Storm.cs");
            string rib = Path.Combine(SystemsDir, "TrailRibbonSystem.cs"), set = "mod/SkiResortMod/Settings/SkiResortSettings.cs", loc = "mod/SkiResortMod/Settings/LocaleEN.cs";
            if (!Check(File.Exists(day) && File.Exists(storm) && File.Exists(rib), "AV-W7", "no source files (run from the repo root)"))
                return;
            string d = File.ReadAllText(day), s = File.ReadAllText(storm);
            Check(System.Text.RegularExpressions.Regex.Matches(d, @"SkiHazardSystem\.StormHeld\(").Count == 4, "AV-W7", "SkiRiderSystem.Day.cs reads StormHeld four times (the boarding inputs, the wait, the loop gate and the line's wait-out)");
            Check(!s.ToLowerInvariant().Contains("fog") && !File.ReadAllText(Path.Combine(SystemsDir, "StormRules.cs")).Replace("fog term", "").ToLowerInvariant().Contains("fog("), "AV-W7", "no fog read in the storm code");
            Check(!s.Contains("Custody") && !s.Contains("ReleaseRider") && !s.Contains("Teleport"), "AV-W7", "the storm file calls no custody API");
            Check(File.ReadAllText(rib).Contains("TrailRibbonRules.Lay(shape, at => TrailRibbonRules.SegmentAt(segs, stepM, at, groomedDefault), keep, seed, true, look, end0, end1, show, melt, clip: stations, natural: natural)"), "AV-W7", "the ribbon passes the slide look (r21: the debris span and its stage), the joins (r110), the melt and the natural look to Lay");
            Check(File.ReadAllText(set).Contains("public bool StormHolds") && File.ReadAllText(loc).Contains("nameof(SkiResortSettings.StormHolds)"), "AV-W7", "the Storm holds option and its locale exist");
        }

        private static void Seams()
        {
            Check(HubRules.LiftClosedWhyOf(false, false, false, false, false, true) == LiftClosedWhy.Storm, "AV-W10", "a storm hold alone reads Storm");
            Check(HubRules.LiftClosedWhyOf(true, true, true, false, false, true) == LiftClosedWhy.Storm && HubRules.LiftClosedWhyOf(false, false, false, true, true, true) == LiftClosedWhy.Destroyed &&
                  HubRules.LiftClosedWhyOf(false, false, false, false, true, true) == LiftClosedWhy.Debris, "AV-W10", "Storm after a ruin and debris, before the player's Close and a top block");
            Check((int)SkiDayEventKind.PowderRush == 10 && (int)SkiDayEventKind.StormStop == 16 && (int)SkiDayEventKind.StormOver == 17, "AV-W10", "the ledger kinds 10 / 16 / 17");
            string day = Path.Combine(SystemsDir, "SkiRiderSystem.Day.cs"), storm = Path.Combine(SystemsDir, "SkiHazardSystem.Storm.cs");
            string hz = Path.Combine(SystemsDir, "SkiHazardSystem.cs"), led = Path.Combine(SystemsDir, "SkiResortDaySystem.cs");
            if (!Check(File.Exists(day) && File.Exists(storm) && File.Exists(hz) && File.Exists(led), "AV-W10", "no source files (run from the repo root)"))
                return;
            // whitespace collapsed to one space, comments kept: the checks read statement order, not layout
            string d = Flat(File.ReadAllText(day)), s = Flat(File.ReadAllText(storm)), h = Flat(File.ReadAllText(hz)), l = Flat(File.ReadAllText(led));
            Check(!d.Contains("StormHeldSeam") && d.Contains("ReadClose(baseStation, top, out bool player, out bool debris, out bool storm, out bool baseDestroyed, out bool topDestroyed); " +
                "return HubRules.LiftClosedWhyOf(player, m_TopBlocked.Contains(baseStation), m_TopWaits.Contains(baseStation), baseDestroyed || topDestroyed, debris, storm, night, DarkNow(baseStation));"),
                "AV-W10", "ClosedWhyOf passes ReadClose's storm to LiftClosedWhyOf; no seam stub left");
            Check(s.Contains("stopped: storm (level {m_StormLevel})\"); NoteStormEvent(b, true);") &&
                  s.Contains(": \"storm over\")); NoteStormEvent(b, false, m_StormLevel);") &&
                  Count(s, "NoteStormEvent(") == 3, "AV-W10", "each storm event line raises its ledger event, once (an opening carries the storm level left: r191 H6)");
            Check(h.Contains("held ? 0 : Math.Max(0, levelLeft)"), "AV-W10", "r191 H6: StormOver's Count is the level left (0 = over, above 0 = easing); StormStop's 0");
            int drop = s.IndexOf("private void DropStormHolds(string why)", StringComparison.Ordinal);
            int dropEnd = drop >= 0 ? s.IndexOf("Hazard [storm] holds released", drop, StringComparison.Ordinal) : -1;
            Check(drop >= 0 && dropEnd > drop && s.Substring(drop, dropEnd - drop).Contains("m_Riders.NoteLiftService(b, why); NoteStormEvent(b, false);"), "AV-W10",
                "DropStormHolds raises StormOver for each lift it releases (the option or the switch off)");
            Check(h.Contains("held ? SkiDayEventKind.StormStop : SkiDayEventKind.StormOver"), "AV-W10", "NoteStormEvent maps held to StormStop, else StormOver");
            int guard = l.IndexOf("if (best < SkiDayRules.RushLineMark) return;", StringComparison.Ordinal);
            int note = l.IndexOf("NoteHazardEvent(Entity.Null, SkiDayEventKind.PowderRush, at, best);", StringComparison.Ordinal);
            Check(guard >= 0 && note > guard && note - guard < 400 && Count(l, "SkiDayEventKind.PowderRush") == 1, "AV-W10",
                "the rush line raises PowderRush (count = the line, subject = the base station) at RushLineMark or more, once");
        }

        private static string Flat(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ");

        private static int Count(string text, string what)
        {
            int n = 0;
            for (int i = text.IndexOf(what, StringComparison.Ordinal); i >= 0; i = text.IndexOf(what, i + what.Length, StringComparison.Ordinal))
                n++;
            return n;
        }
    }
}
