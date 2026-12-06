// T324 (junction sign gantries, lift-base boards): the pure rules of JunctionSignRules.cs and the T7 lift-line rule. Cases TB-JS1..TB-JS14 (T325: TB-JS15, TB-JS16 below):
// - TB-JS1  arrows: within 20 degrees ahead = C, a left turn = L, a right turn = R (plan Left(d) is the reader's left)
// - TB-JS2  prefab names: the 27 object prefabs of T324-IMPORT.md section 1 are all in AllPrefabs; blade names per width / kind / side;
//           plates per look (EU = the disc in the class row); plate x per blade (the manifest's single / double symbol origins)
// - TB-JS3  row order: lifts first, then easiest to hardest (band, grade; unrated last), then name; Cap keeps every lift and one trail
//           per look over MaxRows
// - TB-JS4  width and gantry: names off = the 0.9 stub on a Gantry18; names on = 16 on a Gantry18, 20 (a long name) on a Gantry24
// - TB-JS5  pairing rule: back rows pair on one Gantry24 only with names on and at most one row apart; stubs never pair
// - TB-JS6  a branch: one gantry replaces the T7 signpost; 16 m uphill of the fork beside the approach's wall on the branch side,
//           facing uphill; rows: the branch (green, R) before the trail that goes on (blue, C)
// - TB-JS7  signs off: the branch's row goes; one row left = no gantry, the T7 signpost stays
// - TB-JS8  clearance: a lift line by the ideal spot moves the gantry (every post 8 m off the line, outside every trail); with no clear
//           spot the signpost stays; the T7 signpost by a line moves 6 m off it (the wave-5 gondola finding) or goes
// - TB-JS9  a lift top: the gantry 22 m below the station toward the exits, facing it; an exit ending at a lift base adds that lift's
//           blade first, with the lift plate
// - TB-JS10 seven ways on: two gantries side by side, at most 5 rows each, the L rows on the gantry to the reader's left
// - TB-JS11 parts: blades at the hang row minus k x pitch, plates on the front face at the blade's symbol x, color row Lift 0 / Trail 1;
//           a Gantry24 back face at z -0.03, turned 180 degrees
// - TB-JS12 two approaches from opposite sides: names off = two gantries facing each other's reader; names on = one Gantry24, both faces,
//           at the fork on the side away from the exits
// - TB-JS13 boards: behind the station on the reader's left, facing down the line, moved off a trail; the lamp's states
// - TB-JS14 keys: the same plan the same key; a rename changes it only with names on; T7 poles by a gantry go
// T325 (the optional Write Everywhere names, Integrations/WriteEverywhereIntegration.cs):
// - TB-JS15 board rows: gantries only with names (DECISIONS 770: no stub blades); the shown wait (fine minutes, then held 5 minute steps);
//           the last ride clock like the hub's clockText (24 h "16:20", 12 h "4:20 PM")
// - TB-JS16 the WE layouts (assets/we/junction/K45_WE/layouts): one <self> per <children> tree (WE reads one), every formula one of
//           WeFormulas, every file a JunctionSignRules prefab, the pivot on the alignment's side, blades in the frozen group and boards
//           in none, no hideMesh, and none of them in the listing's K45_WE folder (WE would load them twice); "BelzontWE" appears only in
//           mod/SkiResortMod/Integrations and never in the csproj (DECISIONS 752)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void JunctionTests()
        {
            JsArrows();
            JsPrefabs();
            JsOrder();
            JsWidth();
            JsPair();
            JsBranch();
            JsSignsOff();
            JsClearance();
            JsLiftTop();
            JsSideBySide();
            JsParts();
            JsTwoApproaches();
            JsBoards();
            JsKeys();
            JsBoardRows();
            JsWeLayouts();
            PlacementTests();
        }

        private static void JsBoardRows()
        {
            Check(!JunctionSignRules.GantriesOn(false, true) && !JunctionSignRules.GantriesOn(true, false) && JunctionSignRules.GantriesOn(true, true),
                "TB-JS15a", "gantries only with names and a gantry prefab: without WE the T7 signposts stay, no stub blades");
            Check(JunctionSignRules.WaitShownMin(false, 40, 600f, -1) == -1, "TB-JS15b", "not open: no wait shown");
            Check(JunctionSignRules.WaitShownMin(true, 0, 0f, 10) == 0, "TB-JS15c", "no line: No wait");
            Check(JunctionSignRules.WaitShownMin(true, 5, float.NaN, -1) == -1 && JunctionSignRules.WaitShownMin(true, 5, float.PositiveInfinity, -1) == -1,
                "TB-JS15d", "unknown capacity: nothing shown");
            int w30 = JunctionSignRules.WaitShownMin(true, 2, 30f, -1), w90 = JunctionSignRules.WaitShownMin(true, 6, 90f, -1),
                w264 = JunctionSignRules.WaitShownMin(true, 20, 264f, -1);
            Check(w30 == 1 && w90 == 2 && w264 == 5, "TB-JS15e", $"under 4.5 min: minutes rounded up (30 s {w30}, 90 s {w90}, 4.4 min {w264})");
            int w12 = JunctionSignRules.WaitShownMin(true, 50, 720f, -1), w13 = JunctionSignRules.WaitShownMin(true, 50, 780f, w12),
                w14 = JunctionSignRules.WaitShownMin(true, 50, 840f, w12), w3 = JunctionSignRules.WaitShownMin(true, 10, 180f, w12);
            Check(w12 == 10 && w13 == 10 && w14 == 15 && w3 == 3, "TB-JS15f",
                $"5 min steps held within 3.5 min (12 min {w12}, then 13 min {w13}, 14 min {w14}, 3 min {w3})");
            Check(JunctionSignRules.ClockText(980, false) == "16:20" && JunctionSignRules.ClockText(980, true) == "4:20 PM" &&
                  JunctionSignRules.ClockText(0, true) == "12:00 AM" && JunctionSignRules.ClockText(720, true) == "12:00 PM" &&
                  JunctionSignRules.ClockText(65, false) == "01:05" && JunctionSignRules.ClockText(1445, false) == "00:05" &&
                  JunctionSignRules.ClockText(-1, false) == null, "TB-JS15g", "the hub's clockText: 16:20 / 4:20 PM, 12 AM / 12 PM, wraps, none below 0");
        }

        private static void JsWeLayouts()
        {
            string root = FindRepoRoot();
            string dir = root == null ? null : Path.Combine(root, "assets", "we", "junction", "K45_WE", "layouts");
            if (dir == null || !Directory.Exists(dir))
            {
                Check(false, "TB-JS16a", "assets/we/junction/K45_WE/layouts not found");
                return;
            }
            string[] files = Directory.GetFiles(dir, "*.wedefault.xml").OrderBy(f => f, StringComparer.Ordinal).ToArray();
            string[] names = files.Select(f => Path.GetFileName(f).Replace(".wedefault.xml", "")).ToArray();
            // T355b2: the trailhead's name strip layout (A2 art C, SkiTrailheadNameStrip) is a 14th file once the art is merged; it names a derived prefab
            const string stripName = "SkiTrailheadNameStrip";
            string[] named = names.Where(n => n != stripName).ToArray();
            Check(files.Length - (names.Contains(stripName) ? 1 : 0) == 13 && named.All(JunctionSignRules.AllPrefabs.Contains) && names.Contains("SkiLiftBoard") &&
                  (!names.Contains(stripName) || TrailSignRules.DerivedPrefabs.Contains(stripName)), "TB-JS16a",
                $"13 layouts, each a JunctionSignRules prefab, plus the optional trailhead strip ({files.Length}: {string.Join(", ", named.Where(n => !JunctionSignRules.AllPrefabs.Contains(n)))})");

            // the blades' group id: the one the integration registers
            string integration = File.ReadAllText(Path.Combine(root, "mod", "SkiResortMod", "Integrations", "WriteEverywhereIntegration.cs"));
            const string bladeGroup = "0x53521401";
            Check(integration.Contains("BladeGroup = " + bladeGroup + "u;"), "TB-JS16b", "the layouts' blade group is WriteEverywhereIntegration.BladeGroup");

            var bad = new List<string>();
            foreach (string f in files)
            {
                string n = Path.GetFileName(f);
                bool board = n.StartsWith("SkiLiftBoard", StringComparison.Ordinal);
                bool strip = n.StartsWith("SkiTrailheadNameStrip", StringComparison.Ordinal);   // T355b2: its formula is TrailheadName, on the blade group
                XElement doc = XDocument.Load(f).Root;
                if (doc == null || doc.Name.LocalName != "WELayout")
                {
                    bad.Add(n + ": root is not WELayout");
                    continue;
                }
                List<XElement> trees = doc.Elements("children").ToList();
                if (trees.Count != (board ? 4 : 1))
                    bad.Add($"{n}: {trees.Count} <children> trees");
                foreach (XElement t in trees)
                {
                    List<XElement> selves = t.Elements("self").ToList();
                    if (selves.Count != 1)
                    {
                        bad.Add($"{n}: a <children> with {selves.Count} <self> (WE reads only one)");
                        continue;
                    }
                    XElement self = selves[0];
                    string formula = (string)self.Element("textMesh")?.Element("text")?.Attribute("formulae") ?? "";
                    const string prefix = "&SkiResortMod.SkiSignWe;";
                    string method = formula.StartsWith(prefix, StringComparison.Ordinal) ? formula.Substring(prefix.Length) : null;
                    if (method == null || !JunctionSignRules.WeFormulas.Contains(method))
                        bad.Add($"{n}: formula '{formula}' is not one of WeFormulas");
                    else if (strip ? method != "TrailheadName" : board == (method == "BladeText"))
                        bad.Add($"{n}: formula {method} on the wrong prefab");
                    XElement tr = self.Element("transform");
                    string align = (string)tr?.Attribute("alignment"), pivot = (string)tr?.Attribute("pivot");
                    // r15 art import: a Center text (the A2 trailhead name strip) pivots on its middle
                    if (pivot != (align == "Right" ? "MiddleRight" : align == "Center" ? "MiddleCenter" : "MiddleLeft"))
                        bad.Add($"{n}: pivot {pivot ?? "(none)"} for alignment {align}");
                    string[] groups = t.Elements("updateGroup").Select(g => g.Value.Trim()).ToArray();
                    if (board ? groups.Length != 0 : !(groups.Length == 1 && groups[0] == bladeGroup))
                        bad.Add($"{n}: update groups [{string.Join(",", groups)}]");
                    if (self.Descendants().Any(d => d.Name.LocalName == "hideMesh") || self.Attributes().Any(a => a.Name.LocalName == "hideMesh"))
                        bad.Add($"{n}: hideMesh");
                }
            }
            Check(bad.Count == 0, "TB-JS16c", bad.Count == 0 ? "one self per tree, known formulas, pivots, groups" : string.Join(" | ", bad));

            string listing = Path.Combine(root, "assets", "we", "K45_WE", "layouts");
            string[] twice = Directory.Exists(listing)
                ? Directory.GetFiles(listing, "*.wedefault.xml").Select(Path.GetFileName).Where(x => files.Select(Path.GetFileName).Contains(x)).ToArray()
                : new string[0];
            Check(twice.Length == 0, "TB-JS16d", $"no junction layout in the listing's K45_WE folder (WE would print every name twice): {string.Join(", ", twice)}");

            // DECISIONS 752: one isolated file per integration, never a hard dependency (no reference, no type named outside Integrations/)
            string mod = Path.Combine(root, "mod", "SkiResortMod");
            string[] leaks = Directory.GetFiles(mod, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains(Path.DirectorySeparatorChar + "Integrations" + Path.DirectorySeparatorChar) &&
                            !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) &&
                            File.ReadAllText(f).Contains("BelzontWE"))
                .Select(f => Path.GetFileName(f))
                .ToArray();
            bool referenced = File.ReadAllText(Path.Combine(mod, "SkiResortMod.csproj")).Contains("BelzontWE");
            Check(leaks.Length == 0 && !referenced, "TB-JS16e",
                $"BelzontWE named only in Integrations/ and never referenced by the csproj ({string.Join(", ", leaks)}{(referenced ? " csproj" : "")})");
        }

        private static string Describe(JunctionPlanOut j) => string.Join(" | ", j.Gantries.Select(g =>
            $"{g.Kind}/{g.Width} at ({g.Pos.x:F1}, {g.Pos.y:F1}) yaw {math.degrees(g.Yaw):F0}: " +
            string.Join(" ", g.Front.Select(r => $"{r.Kind}{r.Target}{r.Side}")) + (g.Back.Count > 0 ? " / back " + string.Join(" ", g.Back.Select(r => $"{r.Kind}{r.Target}{r.Side}")) : "")));

        /// <summary>T7 plan + junction plan, as TrailSignSystem.Replan runs them.</summary>
        private static JunctionPlanOut JPlan(List<SignTrail> t, out List<SignSpot> spots, List<float2> stations = null, List<float2> tops = null,
            List<float4> lines = null, List<SignLift> lifts = null, bool names = false, List<string> trailNames = null,
            GradeScheme scheme = GradeScheme.NorthAmerican, Func<float2, float> height = null, SignObstacles obstacles = null, bool gantries = true)
        {
            spots = new List<SignSpot>();
            var report = new SignPlanOut();
            TrailSignRules.Plan(t, stations, tops, lines, scheme, spots, report, obstacles);
            var j = new JunctionPlanOut();
            JunctionSignRules.Plan(t, report.Decisions, lifts, lines, stations, scheme, names, trailNames, height, gantries, true, j, obstacles);
            JunctionSignRules.DropReplaced(spots, j);
            JunctionSignRules.Unsigned(t, report.Decisions, spots, j, report);
            s_LastReport = report;
            s_LastSpots = spots;
            return j;
        }

        private static SignPlanOut s_LastReport;
        private static List<SignSpot> s_LastSpots;

        private static bool ClearOfTrails(List<SignTrail> t, float2 p, float margin) =>
            t.All(x => x.Shape == null || !TrailRules.Hits(x.Shape, p, margin, out _));

        private static void JsArrows()
        {
            var up = new float2(0f, 1f);
            Check(JunctionSignRules.SideOf(up, new float2(0.2f, 1f), out float a0) == BladeSide.C && math.abs(a0) < 20f, "TB-JS1a", "11 degrees off: straight on");
            Check(JunctionSignRules.SideOf(up, new float2(-1f, 1f), out float a1) == BladeSide.L && a1 > 0f, "TB-JS1b", "toward -x (the reader's left): L");
            Check(JunctionSignRules.SideOf(up, new float2(1f, 1f), out float a2) == BladeSide.R && a2 < 0f, "TB-JS1c", "toward +x: R");
            Check(JunctionSignRules.SideOf(new float2(1f, 0f), new float2(0f, 1f), out _) == BladeSide.L, "TB-JS1d", "heading east, a turn north is a left turn");
            // the prop frame agrees: local +X (the L blade's arrow end, "viewer's left") is the reader's left in plan
            float yaw = TrailSignRules.YawOf(-up);
            float2 lat = JunctionSignRules.LateralOf(yaw);
            Check(math.dot(lat, new float2(-1f, 0f)) > 0.99f, "TB-JS1e", $"a sign facing a reader heading +y has its local +X to the reader's left (-x): {lat}");
        }

        private static void JsPrefabs()
        {
            string[] imported =
            {
                "SkiSignGantry18", "SkiSignGantry24", "SkiSignBlade09L", "SkiSignBlade09R", "SkiSignBlade09C",
                "SkiSignBlade16LiftL", "SkiSignBlade16TrailL", "SkiSignBlade16LiftR", "SkiSignBlade16TrailR", "SkiSignBlade16LiftC", "SkiSignBlade16TrailC",
                "SkiSignBlade20LiftL", "SkiSignBlade20TrailL", "SkiSignBlade20LiftR", "SkiSignBlade20TrailR", "SkiSignBlade20LiftC", "SkiSignBlade20TrailC",
                "SkiSignPlateCircle", "SkiSignPlateSquare", "SkiSignPlateDiamond", "SkiSignPlateDouble", "SkiSignPlateLift",
                "SkiLiftBoard", "SkiLiftBoardPlain", "SkiLiftBoardLampOpen", "SkiLiftBoardLampClosed", "SkiTrailMapBoard",
            };
            string[] all = JunctionSignRules.AllPrefabs;
            string[] notPlaced = { "SkiTrailMapBoard" };   // the map board waits for the live map (DECISIONS 763)
            Check(imported.Length == 27 && imported.Where(n => !notPlaced.Contains(n)).All(all.Contains), "TB-JS2a",
                $"every imported object prefab but the map board is resolved: missing {string.Join(", ", imported.Where(n => !notPlaced.Contains(n) && !all.Contains(n)))}");
            Check(all.Except(imported).SequenceEqual(new[] { JunctionSignRules.PlateDisc }) && all.Distinct().Count() == all.Length, "TB-JS2b",
                $"the only name not imported is the EU disc plate (an art follow-up): {string.Join(", ", all.Except(imported))}");
            Check(JunctionSignRules.BladePrefab(9, RowKind.Lift, BladeSide.R) == "SkiSignBlade09R" &&
                  JunctionSignRules.BladePrefab(20, RowKind.Lift, BladeSide.C) == "SkiSignBlade20LiftC" &&
                  JunctionSignRules.BladePrefab(16, RowKind.Trail, BladeSide.L) == "SkiSignBlade16TrailL" &&
                  JunctionSignRules.BladePrefab(16, RowKind.Lodge, BladeSide.R) == "SkiSignBlade16LiftR" &&
                  JunctionSignRules.BladePrefab(20, RowKind.Lodge, BladeSide.C) == "SkiSignBlade20LiftC", "TB-JS2c",
                "blade names (a Lodge row takes the Lift object prefab, T355b2)");
            Check(JunctionSignRules.PlateOf(RowKind.Lift, SignStyle.None, out int v0, out _) == "SkiSignPlateLift" && v0 == -1 &&
                  JunctionSignRules.PlateOf(RowKind.Trail, SignStyle.NaDouble, out _, out _) == "SkiSignPlateDouble" &&
                  JunctionSignRules.PlateOf(RowKind.Trail, SignStyle.NaGreen, out _, out _) == "SkiSignPlateCircle" &&
                  JunctionSignRules.PlateOf(RowKind.Trail, SignStyle.None, out _, out _) == null, "TB-JS2d", "plates: lift icon, NA shapes, none unrated");
            Check(JunctionSignRules.PlateOf(RowKind.Trail, SignStyle.EuRed, out int v, out int vs) == "SkiSignPlateDisc" && v == 2 && vs == 5, "TB-JS2e",
                "EU: the disc plate in the class row (EuDiscColors order)");
            // manifest code_contract: single_symbol_origin_game x / double_symbol_origin_game x
            Check(Near(JunctionSignRules.PlateX(9, BladeSide.L, false), -0.14f, 1e-4f) && Near(JunctionSignRules.PlateX(9, BladeSide.R, true), 0.21f, 1e-4f) &&
                  Near(JunctionSignRules.PlateX(9, BladeSide.C, false), -0.14f, 1e-4f) &&
                  Near(JunctionSignRules.PlateX(16, BladeSide.L, false), 0.21f, 1e-4f) && Near(JunctionSignRules.PlateX(16, BladeSide.R, true), -0.14f, 1e-4f) &&
                  Near(JunctionSignRules.PlateX(16, BladeSide.C, true), 0.14f, 1e-4f) &&
                  Near(JunctionSignRules.PlateX(20, BladeSide.L, false), 0.41f, 1e-4f) && Near(JunctionSignRules.PlateX(20, BladeSide.R, false), -0.41f, 1e-4f) &&
                  Near(JunctionSignRules.PlateX(20, BladeSide.C, true), 0.34f, 1e-4f), "TB-JS2f", "plate x = the manifest's symbol origins");
        }

        private static BladeRow Row(RowKind k, int band, float grade, int target, string name = null, SignStyle style = SignStyle.None) =>
            new BladeRow { Kind = k, Band = band, GradePct = grade, Target = target, Name = name, Style = style };

        private static void JsOrder()
        {
            var rows = new List<BladeRow>
            {
                Row(RowKind.Trail, 3, 45f, 0, "Zed"), Row(RowKind.Trail, -1, 0f, 1), Row(RowKind.Trail, 1, 12f, 2, "B"),
                Row(RowKind.Lift, -1, 0f, 7, "Summit"), Row(RowKind.Trail, 1, 8f, 3, "C"), Row(RowKind.Trail, 1, 8f, 4, "A"),
            };
            rows.Sort(JunctionSignRules.Compare);
            string order = string.Join(",", rows.Select(r => (r.Kind == RowKind.Lift ? "L" : "T") + r.Target));
            Check(order == "L7,T4,T3,T2,T0,T1", "TB-JS3a", $"lifts, then band, grade, name; unrated last: {order}");
            var many = new List<BladeRow>();
            for (int i = 0; i < 9; i++)
                many.Add(Row(RowKind.Trail, 1, 5f + i, i, style: SignStyle.NaGreen));
            many.Add(Row(RowKind.Trail, 3, 40f, 20, style: SignStyle.NaBlack));
            many.Add(Row(RowKind.Lift, -1, 0f, 30));
            many.Add(Row(RowKind.Lift, -1, 0f, 31));
            many.Sort(JunctionSignRules.Compare);
            int dropped = JunctionSignRules.Cap(many);
            Check(many.Count == JunctionSignRules.MaxRows && dropped == 2 && many.Count(r => r.Kind == RowKind.Lift) == 2 && many.Any(r => r.Target == 20),
                "TB-JS3b", $"over 10: both lifts and the only black kept, two greens dropped ({dropped})");
            Check(many.Select(r => r.Target).SequenceEqual(many.OrderBy(r => r, Comparer<BladeRow>.Create(JunctionSignRules.Compare)).Select(r => r.Target)),
                "TB-JS3c", "the order is kept");
        }

        private static void JsWidth()
        {
            var shortNames = new List<BladeRow> { Row(RowKind.Trail, 1, 5f, 0, "Hot Cakes"), Row(RowKind.Lift, -1, 0f, 1, "Doe") };
            var longName = new List<BladeRow> { Row(RowKind.Trail, 1, 5f, 0, "Hot Cakes"), Row(RowKind.Lift, -1, 0f, 1, "Storm Peak Express") };
            Check(JunctionSignRules.BladeWidth(false, longName) == 9 && JunctionSignRules.GantryFor(9, false) == GantryKind.G18, "TB-JS4a",
                "names off: stubs on a Gantry18");
            Check(JunctionSignRules.BladeWidth(true, shortNames) == 16 && JunctionSignRules.GantryFor(16, false) == GantryKind.G18, "TB-JS4b",
                "names on, all fit: 1.6 on a Gantry18");
            Check(JunctionSignRules.BladeWidth(true, longName) == 20 && JunctionSignRules.GantryFor(20, false) == GantryKind.G24, "TB-JS4c",
                "a long name (18 characters): 2.0 on a Gantry24");
            Check(JunctionSignRules.GantryFor(16, true) == GantryKind.G24, "TB-JS4d", "two faces back to back: Gantry24");
        }

        private static void JsPair()
        {
            Check(JunctionSignRules.Pair(3, 0, true) == PairLayout.Single, "TB-JS5a", "no back rows: single");
            Check(JunctionSignRules.Pair(3, 3, true) == PairLayout.Paired && JunctionSignRules.Pair(4, 3, true) == PairLayout.Paired &&
                  JunctionSignRules.Pair(3, 4, true) == PairLayout.Paired, "TB-JS5b", "names on, equal or one apart: one Gantry24");
            Check(JunctionSignRules.Pair(5, 3, true) == PairLayout.Split && JunctionSignRules.Pair(2, 4, true) == PairLayout.Split, "TB-JS5c",
                "two or more apart: a gantry of its own");
            Check(JunctionSignRules.Pair(3, 3, false) == PairLayout.Split, "TB-JS5d", "stubs never pair (they look lost on the 2.4 m gantry)");
            Check(JunctionSignRules.Pair(6, 6, true) == PairLayout.Split, "TB-JS5e", "over StackMax: no pairing");
        }

        private static void JsBranch()
        {
            List<SignTrail> t = Branch();
            JunctionPlanOut j = JPlan(t, out List<SignSpot> s);
            Check(j.Gantries.Count == 1 && j.Signed.Count == 1, "TB-JS6a", $"one gantry at the fork: {j.Gantries.Count}");
            Check(Of(s, SignKind.Signpost).Count() == 0, "TB-JS6b", "it replaces the T7 signpost");
            if (j.Gantries.Count != 1)
                return;
            GantryPlan g = j.Gantries[0];
            Check(g.Kind == GantryKind.G18 && g.Width == 9, "TB-JS6c", $"names off: stubs on a Gantry18 ({g.Kind}, {g.Width})");
            float x = 15f + JunctionSignRules.WallGapM + JunctionSignRules.Half18;
            Check(Near(g.Pos.y, 300f - JunctionSignRules.GantrySetbackM, 0.01f) && Near(g.Pos.x, x, 0.01f), "TB-JS6d",
                $"16 m uphill of the fork, beside the wall on the branch side (+x {x}): {g.Pos}");
            Check(Near(math.abs(g.Yaw), math.PI, 1e-3f), "TB-JS6e", "facing uphill (the approaching skier)");
            string rows = string.Join(",", g.Front.Select(r => $"{r.Target}{r.Side}{r.Style}"));
            Check(rows == $"1R{SignStyle.NaGreen},0C{SignStyle.NaBlue}", "TB-JS6f", $"rows: the green branch (right) before the blue trail ahead: {rows}");
            Check(g.Back.Count == 0, "TB-JS6g", "one face");
        }

        private static void JsSignsOff()
        {
            JunctionPlanOut j = JPlan(Branch(flagsB: TrailRules.FlagSignsOff), out List<SignSpot> s);
            Check(j.Gantries.Count == 0 && j.FewRows == 1, "TB-JS7a", "B off: one row left, no gantry");
            Check(Of(s, SignKind.Signpost).Count() == 1, "TB-JS7b", "the T7 signpost (owned by A) stays");
            JunctionPlanOut both = JPlan(Branch(TrailRules.FlagSignsOff, TrailRules.FlagSignsOff), out List<SignSpot> s2);
            Check(both.Gantries.Count == 0 && s2.Count == 0, "TB-JS7c", "both off: nothing");
        }

        private static void JsClearance()
        {
            List<SignTrail> t = Branch();
            // a lift line along x = 22 from y 200 to 320: the ideal spot (x 17.8, y 284) is 4 m from it
            var line = new List<float4> { new float4(22f, 200f, 22f, 320f) };
            JunctionPlanOut j = JPlan(t, out List<SignSpot> _, lines: line);
            Console.WriteLine($"REPORT TB-JS8: {Describe(j)}");
            Check(j.Gantries.Count == 1, "TB-JS8a", $"still one gantry: {j.Gantries.Count}");
            if (j.Gantries.Count == 1)
            {
                GantryPlan g = j.Gantries[0];
                JunctionSignRules.Posts(g, out float2 a, out float2 b);
                float d = math.min(math.min(TrailSignRules.SegmentDistance(g.Pos, line[0].xy, line[0].zw), TrailSignRules.SegmentDistance(a, line[0].xy, line[0].zw)),
                                   TrailSignRules.SegmentDistance(b, line[0].xy, line[0].zw));
                Check(d >= JunctionSignRules.GantryLineClearM - 1e-3f, "TB-JS8b", $"every post 8 m off the line: {d:F2} at {g.Pos}");
                Check(new[] { g.Pos, a, b }.All(p => ClearOfTrails(t, p, JunctionSignRules.FootMarginM)), "TB-JS8c", "outside every trail");
            }
            // lines on both walls along the whole approach: no clear spot, the signpost stays (and moves off its own line)
            var walls = new List<float4> { new float4(20f, 0f, 20f, 320f), new float4(-20f, 0f, -20f, 320f) };
            JunctionPlanOut none = JPlan(t, out List<SignSpot> s2, lines: walls);
            Check(none.Gantries.Count == 0 && none.NoSpot == 1, "TB-JS8d", $"no clear spot: no gantry ({none.NoSpot})");
            Check(Of(s2, SignKind.Signpost).Count() <= 1 && Of(s2, SignKind.Signpost).All(p => !TrailSignRules.NearLine(p.Pos, walls, TrailSignRules.SignLineClearM)),
                "TB-JS8e", "the kept signpost (if any) stands 6 m off every line");
            // the T7 rule alone: a line through the signpost spot (16.5, 292)
            var report = new SignPlanOut();
            var spots = new List<SignSpot>();
            var through = new List<float4> { new float4(0f, 292f, 60f, 292f) };
            TrailSignRules.Plan(t, null, null, through, GradeScheme.NorthAmerican, spots, report);
            SignSpot[] posts = Of(spots, SignKind.Signpost).ToArray();
            Check(report.MovedForLifts + report.DroppedForLifts >= 1 && posts.All(p => !TrailSignRules.NearLine(p.Pos, through, TrailSignRules.SignLineClearM)),
                "TB-JS8f", $"T7: the signpost by a line moves 6 m off it or goes (moved {report.MovedForLifts}, dropped {report.DroppedForLifts})");
            Check(posts.All(p => ClearOfTrails(t, p.Pos, 0.5f)), "TB-JS8g", "a moved signpost never stands in a trail");
            // a tower (chord end) beside a pole spot: no pole within 4 m of it
            var tower = new List<float4> { new float4(16f, 125f, 80f, 125f) };
            TrailSignRules.Plan(t, null, null, tower, GradeScheme.NorthAmerican, spots, report);
            Check(spots.Where(x => x.Kind == SignKind.Pole || x.Kind == SignKind.Difficulty).All(x => math.distance(x.Pos, new float2(16f, 125f)) >= TrailSignRules.PoleTowerClearM),
                "TB-JS8h", "no pole or marker by a tower");
            // the terrain: a 2 m fall across the posts everywhere on the branch side: the gantry goes to the other wall
            JunctionPlanOut steep = JPlan(t, out List<SignSpot> _, height: p => p.x > 10f ? p.x : 0f);
            Check(steep.Gantries.Count == 1 && steep.Gantries[0].Pos.x < 0f, "TB-JS8i",
                $"too steep on the branch side: the other wall ({(steep.Gantries.Count > 0 ? steep.Gantries[0].Pos : float2.zero)})");
        }

        private static void JsLiftTop()
        {
            var top = new List<float2> { new float2(0f, 0f) };
            List<SignTrail> t = Loose();
            // a lift whose base lies 40 m from the end of A (-60, 700)
            var lifts = new List<SignLift>
            {
                new SignLift { Base = new float2(-60f, 740f), Axis = new float2(0f, -1f), HasBase = true, Complete = true },
                new SignLift { Base = new float2(500f, 500f), Axis = new float2(0f, 1f), HasBase = true, Complete = false },
            };
            JunctionPlanOut j = JPlan(t, out List<SignSpot> s, top, top, lifts: lifts);
            Console.WriteLine($"REPORT TB-JS9: {Describe(j)}");
            GantryPlan g = j.Gantries.FirstOrDefault(x => math.length(x.Pos) < 40f);
            Check(g != null, "TB-JS9a", $"a gantry at the lift top: {string.Join(" | ", j.Gantries.Select(x => x.Pos))}");
            if (g == null)
                return;
            Check(Near(math.length(g.Pos), JunctionSignRules.GantryAheadM, 2.6f) && g.Pos.y > 0f, "TB-JS9b", $"about 22 m from the station toward the exits: {g.Pos}");
            float2 face = new float2(math.sin(g.Yaw), math.cos(g.Yaw));
            Check(math.dot(face, math.normalize(-g.Pos)) > 0.95f, "TB-JS9c", "it faces the station (the unloading skier)");
            Check(g.Front.Count == 3 && g.Front[0].Kind == RowKind.Lift && g.Front[0].Target == 0, "TB-JS9d",
                $"A ends at lift 0's base: its blade first (an unfinished lift has none): {string.Join(",", g.Front.Select(r => r.Kind + "" + r.Target))}");
            Check(JunctionSignRules.PlateOf(g.Front[0].Kind, g.Front[0].Style, out _, out _) == JunctionSignRules.PlateLift, "TB-JS9e", "the lift plate");
            Check(g.Front.Where(r => r.Kind == RowKind.Trail).Select(r => r.Side).OrderBy(x => x).SequenceEqual(new[] { BladeSide.L, BladeSide.R }), "TB-JS9f",
                "A bears left, B bears right");
            Check(Of(s, SignKind.Signpost).All(p => math.length(p.Pos) > 40f), "TB-JS9g", "the top's T7 signpost is gone");
        }

        private static void JsSideBySide()
        {
            // seven trails fan out below one lift top
            var t = new List<SignTrail>();
            for (int i = 0; i < 7; i++)
            {
                float ang = math.radians(-75f + 25f * i);   // -75 .. +75 degrees from +y
                float2 dir = new float2(math.sin(ang), math.cos(ang));
                t.Add(ST(SL(dir * 60f, dir * 700f, 20f), band: 1 + i % 3, grade: 10f + i));
            }
            var top = new List<float2> { float2.zero };
            JunctionPlanOut j = JPlan(t, out List<SignSpot> _, top, top);
            Console.WriteLine($"REPORT TB-JS10: {Describe(j)}");
            Check(j.Gantries.Count == 2 && j.Gantries.All(g => g.Front.Count <= JunctionSignRules.StackMax) && j.Gantries.Sum(g => g.Front.Count) == 7,
                "TB-JS10a", $"two gantries, at most 5 rows each, 7 in all: {string.Join(" + ", j.Gantries.Select(g => g.Front.Count))}");
            if (j.Gantries.Count != 2)
                return;
            GantryPlan left = j.Gantries[0], right = j.Gantries[1];
            float2 readerLeft = JunctionSignRules.LateralOf(left.Yaw);
            Check(math.dot(left.Pos - right.Pos, readerLeft) > 0f, "TB-JS10b", "the L rows hang on the gantry to the reader's left");
            Check(left.Front.All(r => r.Side != BladeSide.R) && right.Front.All(r => r.Side != BladeSide.L), "TB-JS10c", "no R row on the left gantry, no L on the right");
            Check(math.distance(left.Pos, right.Pos) >= 2f * JunctionSignRules.Half18 && math.distance(left.Pos, right.Pos) < 4f, "TB-JS10d",
                $"side by side: {math.distance(left.Pos, right.Pos):F2} m apart");
        }

        private static void JsParts()
        {
            var g = new GantryPlan { Kind = GantryKind.G18, Width = 9, Pos = new float2(10f, 20f), Yaw = 0f };
            g.Front.Add(new BladeRow { Kind = RowKind.Lift, Side = BladeSide.L, Style = SignStyle.None, Target = 0 });
            g.Front.Add(new BladeRow { Kind = RowKind.Trail, Side = BladeSide.R, Style = SignStyle.NaDouble, Target = 1 });
            g.Front.Add(new BladeRow { Kind = RowKind.Trail, Side = BladeSide.C, Style = SignStyle.None, Target = 2 });   // unrated: no plate
            var parts = new List<SignPart>();
            JunctionSignRules.Parts(g, 100f, parts);
            Check(parts.Count == 1 + 3 + 2 && parts[0].Prefab == "SkiSignGantry18" && Near(parts[0].Pos.y, 100f, 1e-4f), "TB-JS11a",
                $"gantry + 3 blades + 2 plates: {string.Join(",", parts.Select(p => p.Prefab))}");
            SignPart[] blades = parts.Where(p => p.Role == SignPartRole.Blade).ToArray();
            Check(blades.Length == 3 && Enumerable.Range(0, 3).All(k => Near(blades[k].Pos.y, 100f + JunctionSignRules.HangY - k * JunctionSignRules.PitchM, 1e-4f)),
                "TB-JS11b", "blade k at the hang row minus k x 0.38 m");
            Check(blades[0].Prefab == "SkiSignBlade09L" && blades[0].Variation == 0 && blades[1].Prefab == "SkiSignBlade09R" && blades[1].Variation == 1 &&
                  blades.All(b => b.Variations == 2), "TB-JS11c", "stub sides; color row Lift 0, Trail 1");
            SignPart plate = parts.First(p => p.Prefab == "SkiSignPlateDouble");
            float3 expect = blades[1].Pos + new float3(0.21f, JunctionSignRules.FaceY, JunctionSignRules.FaceZ);
            Check(math.distance(plate.Pos, expect) < 1e-4f, "TB-JS11d", $"the double plate at the R stub's double symbol origin: {plate.Pos} vs {expect}");
            var g24 = new GantryPlan { Kind = GantryKind.G24, Width = 16, Pos = float2.zero, Yaw = 0f };
            g24.Front.Add(new BladeRow { Kind = RowKind.Trail, Side = BladeSide.L, Style = SignStyle.NaGreen });
            g24.Back.Add(new BladeRow { Kind = RowKind.Trail, Side = BladeSide.R, Style = SignStyle.NaBlue });
            parts.Clear();
            JunctionSignRules.Parts(g24, 0f, parts);
            SignPart front = parts.First(p => p.Role == SignPartRole.Blade && !p.Back), back = parts.First(p => p.Role == SignPartRole.Blade && p.Back);
            float3 backFace = math.mul(back.Rot, new float3(0f, 0f, 1f));
            Check(Near(front.Pos.z, JunctionSignRules.BackRowZ, 1e-4f) && Near(back.Pos.z, -JunctionSignRules.BackRowZ, 1e-4f) && backFace.z < -0.99f, "TB-JS11e",
                "Gantry24: front row at +0.03, back row at -0.03 turned 180 degrees");
            SignPart backPlate = parts.First(p => p.Role == SignPartRole.Plate && p.Back);
            Check(backPlate.Pos.z < back.Pos.z && Near(backPlate.Pos.x, 0.21f, 1e-4f), "TB-JS11f",
                $"the back plate sits on the back blade's face (its local +x is world -x): {backPlate.Pos}");
            var b = new BoardPlan { Pos = new float2(5f, 5f), Yaw = 0f, Names = false };
            SignPart lampOpen = JunctionSignRules.LampPart(b, 10f, true), board = JunctionSignRules.BoardPart(b, 10f);
            Check(board.Prefab == "SkiLiftBoardPlain" && lampOpen.Prefab == "SkiLiftBoardLampOpen" &&
                  math.distance(lampOpen.Pos, new float3(5f - 0.4f, 11.91f, 5.1156f)) < 1e-4f, "TB-JS11g", "the plain board and its lamp at lamp_origin_game");
            b.Names = true;
            Check(JunctionSignRules.BoardPart(b, 0f).Prefab == "SkiLiftBoard" && JunctionSignRules.LampPart(b, 0f, false).Prefab == "SkiLiftBoardLampClosed" &&
                  Near(JunctionSignRules.LampPart(b, 0f, false).Pos.x, 5.45f, 1e-4f), "TB-JS11h", "names on: the WE board, its lamp spot");
        }

        /// <summary>Two traverses arrive at one spot from the west and the east; two trails leave it downhill (-y).</summary>
        private static List<SignTrail> Crossing() => new List<SignTrail>
        {
            ST(SL(new float2(-400f, 600f), new float2(0f, 600f), 25f), band: 1, grade: 8f),
            ST(SL(new float2(400f, 600f), new float2(0f, 600f), 25f), band: 1, grade: 8f),
            ST(SL(new float2(0f, 600f), new float2(-250f, 0f), 25f), band: 2, grade: 25f),
            ST(SL(new float2(0f, 600f), new float2(250f, 0f), 25f), band: 3, grade: 40f),
        };

        private static void JsTwoApproaches()
        {
            List<SignTrail> t = Crossing();
            var report = new SignPlanOut();
            TrailSignRules.Plan(t, null, null, null, GradeScheme.NorthAmerican, new List<SignSpot>(), report);
            SignDecision dp = report.Decisions.FirstOrDefault(d => d.Exits.Count >= 2);
            Check(dp != null && dp.Approach >= 0 && dp.Approach2 >= 0, "TB-JS12a",
                $"one decision with two approaches from opposite sides: {(dp == null ? "none" : $"{dp.Approach} / {dp.Approach2}, exits {string.Join(",", dp.Exits)}")}");
            JunctionPlanOut off = JPlan(t, out List<SignSpot> _);
            Check(off.Gantries.Count == 2 && off.Gantries.All(g => g.Kind == GantryKind.G18 && g.Back.Count == 0), "TB-JS12b",
                $"names off: two Gantry18, one per reader: {string.Join(" | ", off.Gantries.Select(g => $"{g.Kind} {g.Front.Count}/{g.Back.Count} at {g.Pos}"))}");
            if (off.Gantries.Count == 2)
            {
                float2 f0 = new float2(math.sin(off.Gantries[0].Yaw), math.cos(off.Gantries[0].Yaw));
                float2 f1 = new float2(math.sin(off.Gantries[1].Yaw), math.cos(off.Gantries[1].Yaw));
                Check(math.dot(f0, f1) < -0.9f, "TB-JS12c", "they face opposite ways");
            }
            var names = new List<string> { "West Way", "East Way", "Bluebird", "Rattler" };
            JunctionPlanOut on = JPlan(t, out List<SignSpot> _, names: true, trailNames: names);
            Console.WriteLine($"REPORT TB-JS12: off {Describe(off)} || on {Describe(on)}");
            Check(on.Gantries.Count == 1 && on.Gantries[0].Kind == GantryKind.G24 && on.Gantries[0].Front.Count == 2 && on.Gantries[0].Back.Count == 2 &&
                  on.Paired == 1, "TB-JS12d",
                $"names on: one Gantry24, both faces: {string.Join(" | ", on.Gantries.Select(g => $"{g.Kind} {g.Front.Count}/{g.Back.Count}"))}");
            if (on.Gantries.Count == 1)
            {
                GantryPlan g = on.Gantries[0];
                Check(math.abs(g.Pos.x) <= JunctionSignRules.JunctionSlideSteps * JunctionSignRules.SlideStepM + 0.01f && g.Pos.y > 600f, "TB-JS12g",
                    $"the paired gantry stands at the fork (both readers meet it before they turn), away from the exits (north): {g.Pos}");
                Check(g.Front.All(r => r.Name != null) && g.Width == 16, "TB-JS12e", "names ride on the rows (the WE text); short names: 1.6 blades");
                // the readers turn opposite ways: what is a left turn for one is a right turn for the other
                BladeRow f = g.Front.First(r => r.Target == 2), bk = g.Back.First(r => r.Target == 2);
                Check(f.Side != bk.Side && f.Side != BladeSide.C && bk.Side != BladeSide.C, "TB-JS12f", $"Bluebird: {f.Side} on the front, {bk.Side} on the back");
            }
        }

        private static void JsBoards()
        {
            var lifts = new List<SignLift> { new SignLift { Base = new float2(0f, 0f), Axis = new float2(0f, 1f), HasBase = true, Complete = true } };
            var stations = new List<float2> { new float2(0f, 0f), new float2(0f, 800f) };
            var j = new JunctionPlanOut();
            JunctionSignRules.Plan(new List<SignTrail>(), new List<SignDecision>(), lifts, null, stations, GradeScheme.NorthAmerican, false, null, null, true, true, j);
            Check(j.Boards.Count == 1 && math.distance(j.Boards[0].Pos, new float2(-7f, -16f)) < 1e-3f && Near(math.abs(j.Boards[0].Yaw), math.PI, 1e-3f),
                "TB-JS13a", $"16 m behind the base on the reader's left (the corral lies right), facing down the line: {(j.Boards.Count > 0 ? j.Boards[0].Pos : float2.zero)}");
            // a trail runs through that spot: the board moves on
            var trail = new List<SignTrail> { ST(SL(new float2(-7f, 300f), new float2(-7f, -300f), 10f)) };
            JunctionSignRules.Plan(trail, new List<SignDecision>(), lifts, null, stations, GradeScheme.NorthAmerican, false, null, null, true, true, j);
            Check(j.Boards.Count == 1 && ClearOfTrails(trail, j.Boards[0].Pos, JunctionSignRules.BoardFootMarginM), "TB-JS13b",
                $"moved off the trail: {(j.Boards.Count > 0 ? j.Boards[0].Pos : float2.zero)}");
            lifts.Add(new SignLift { Base = new float2(300f, 0f), HasBase = true, Complete = false, Axis = new float2(0f, 1f) });
            lifts.Add(new SignLift { HasBase = false, Complete = true });
            JunctionSignRules.Plan(new List<SignTrail>(), null, lifts, null, stations, GradeScheme.NorthAmerican, false, null, null, false, true, j);
            Check(j.Boards.Count == 1 && j.Boards[0].Lift == 0, "TB-JS13c", "no board for an unfinished lift or one without a base");
            // the lamp
            const double open = 8.0;
            int last = 16 * 60 + 20;
            Check(JunctionSignRules.IsLampOpen(true, true, false, false, 10.0, open, last), "TB-JS13d", "mid-morning, all well: open");
            Check(!JunctionSignRules.IsLampOpen(true, true, false, false, 7.5, open, last), "TB-JS13e", "before the lifts open: closed");
            Check(JunctionSignRules.IsLampOpen(true, true, false, false, 16f + 20.5 / 60.0, open, last) &&
                  !JunctionSignRules.IsLampOpen(true, true, false, false, 16f + 21.0 / 60.0, open, last), "TB-JS13f", "open through the last ride minute, closed after it");
            Check(!JunctionSignRules.IsLampOpen(true, true, true, false, 10.0, open, last) && !JunctionSignRules.IsLampOpen(true, true, false, true, 10.0, open, last) &&
                  !JunctionSignRules.IsLampOpen(true, false, false, false, 10.0, open, last) && !JunctionSignRules.IsLampOpen(false, true, false, false, 10.0, open, last),
                "TB-JS13g", "Close lift, area closed, no power, unfinished: closed");
        }

        private static void JsKeys()
        {
            JunctionPlanOut a = JPlan(Branch(), out List<SignSpot> _), b = JPlan(Branch(), out List<SignSpot> _);
            Check(a.Gantries.Count == 1 && b.Gantries.Count == 1 && JunctionSignRules.Key(a.Gantries[0]) == JunctionSignRules.Key(b.Gantries[0]), "TB-JS14a",
                "the same plan, the same key");
            var n1 = new List<string> { "Main Street", "Hot Cakes" };
            var n2 = new List<string> { "Main Street", "Pancakes" };
            JunctionPlanOut c = JPlan(Branch(), out List<SignSpot> _, names: true, trailNames: n1), d = JPlan(Branch(), out List<SignSpot> _, names: true, trailNames: n2);
            Check(c.Gantries.Count == 1 && d.Gantries.Count == 1 && JunctionSignRules.Key(c.Gantries[0]) != JunctionSignRules.Key(d.Gantries[0]), "TB-JS14b",
                "names on: a rename re-keys the gantry");
            Check(JunctionSignRules.Key(a.Gantries[0]) != JunctionSignRules.Key(c.Gantries[0]), "TB-JS14c", "names on vs off: another gantry");
            JunctionPlanOut e = JPlan(Branch(), out List<SignSpot> s, names: false, trailNames: n2);
            Check(JunctionSignRules.Key(e.Gantries[0]) == JunctionSignRules.Key(a.Gantries[0]), "TB-JS14d", "names off: names are not read");
            Check(s.Where(x => x.Kind == SignKind.Pole || x.Kind == SignKind.Difficulty).All(x => math.distance(x.Pos, a.Gantries[0].Pos) >= JunctionSignRules.SignClearM),
                "TB-JS14e", "no T7 pole or marker within 6 m of the gantry");
        }
    }
}
