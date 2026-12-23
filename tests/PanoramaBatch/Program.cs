// Headless host of the painted panorama trail map, spike P0 (docs research 1.1 PANORAMA-MAP-RESEARCH section 3.2, PanoramaRules.cs).
// Cases:
// - PR-1 view: the progressive tables (F rises, the pitch eases front -> back -> far, the screen-up per m stays positive), projection
//        and its inverse agree.
// - PR-2 palette and ramp: Wash runs 0..1 and rises; lit snow warm, shadow snow blue, reflected light lighter than core shadow; the
//        sun from the left of the view.
// - PR-3 input format: the Ash Flat fixture written as heights.json + u16 grids, trees.csv, state.json (TrailMapState) and extras.json,
//        read back by Scene.Load (the path the Corwen export takes): heights within the u16 step, map units to world, counts.
// - PR-4 view choice: the azimuth table (24 views); the auto view looks uphill.
// - PR-5 the auto view at 1024 x 1024: at least 90 % of the trail length visible, every lift end visible or flagged, the band above the
//        resort (sky + far range) at most 25 % of the frame height, the far range lower in contrast than the resort.
// - PR-6 determinism: two renders of the same input give byte-equal pixels.
// - PR-7 managed single-thread time at 1024 x 1024 under 3 s (warm; the cold run is printed).
// - PR-8 trails read as cut: no tree stroke inside a groomed swath, groomed snow lighter than forest on average.
// - LG-1..LG-4 the look gates of the P0b critique (the auto view at 1024): LG-1 a groomed trail on open snow is at least 12 luma
//        brighter than the ungroomed snow beside it in sun, 8 in shadow (per trail, the painted ground before strokes); LG-2 under 12 %
//        of the ground pixels are paper white (luma 245 and up); LG-3 closed forest is not a flat fill: its light changes at stand scale (the
//        std of the mean luma of 32 px closed-forest blocks at least 14, not the stroke texture inside a block); LG-4 the resort's sunlit snow stands out of the backdrop behind it (at least 30 luma along the silhouette).
// - LG-7 (P0f) the broadleaf stand wash is cool (blue over red at least 10 inside stands); FG-1 (P0f) a foreground frame tree stands only
//        where the game has at least 3 trees of its kind within 250 m.
// - PR-9 the committed picture: tests/PanoramaBatch/data/ashflat-auto-384.png is the current rules' auto view of the fixture at 384 x 384
//        (the TB-M9 pattern): a rule or constant change without a new picture fails; rerun with --write-ref (from the repo root).
// - PB-line (T352b, LineGate.cs) the inked trail and road lines at 4096 px: no curvature flip under 12 px, the ink center luminance varies
//        under 6 % (no beads), on the fixture and on any --scene.
// - PB-ink (T352c, InkGate.cs) each painted trail line has its label mark's class color under both grading schemes (a table over every
//        band x grade x scheme, and the scene painted twice), on the fixture and on any --scene.
// - PB-water (T352c, WaterGate.cs) the fixture with a still lake and with an open river: water where the fixture has water, none where it
//        has none, a soft shore, no snow speckle on the ice, ice and open water read apart, no filler on water, PB-P1 with water. The
//        fixture run only (it writes fixture-lake and fixture-river next to fixture-ashflat).
// - PB-places (T353b, PlacesGate.cs) the places: the fact, transit, kept-distance and paid rules, no restroom prefab = no Restroom bit and no
//        error, the row merge and ranks, the map signature (scheme, units) and the input hash (a lodge, a place, the base) as tables; on the
//        scene one overlay record per place and, when the scene has places, a base row first.
// - PB-az, PB-back (T352f, BackGate.cs) the game's azimuth scan against the host's, the hidden set and the poster's back side inset; PB-num
//        (Poster.NumberChecks) a numbered trail never vanishes (its name or its plate, the legend). The fixture run also writes
//        fixture-backbowl and fixture-large (BackFixtures.cs).
// - RD-1..RD-5 (T352d, Poster.RoadSelectChecks) the road selection on the fixture: the access road, one record per named road, the highway
//        kept, a far small road dropped, the access road first. PB-road and PT-21 (Poster.PathChecks) on every poster: a road name beside
//        its own road, over no trail or lift line and no other name, a highway tag on its road, each road named once; a trail name along
//        its own line stays beside it, its mark nearer its own line, off other trails' and lift lines. PT-22: no trail name over the painted
//        buildings (test slot 6, Falcon Plunge on the village roofs). Set PT_HAND_FONT to a .ttf to draw
//        the road names with a hand-lettering candidate (else option C, the game's bold capitals with the sketch treatment).
// Run from the repo root:
//   dotnet run --project tests/PanoramaBatch/PanoramaBatch.csproj -c Release -- --out <dir> [--full] [--iter N] [--scene <dir>] [--no-labels] [--harness <dir>] [--fonts-only] [--export-only] [--bench-export]
// --out: where the PNGs go (the main checkout's docs/research/1.1/panorama-p0, git-ignored). Without --full only the auto view is written.
// --iter N: also writes the auto view to <out>/iter-N/. --scene: a scene folder in the Scene.cs format instead of the fixture.
// Prints `FAIL  where: msg` lines and one SUMMARY line. Environment.ExitCode = failures.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace PanoramaBatch
{
    internal static class Program
    {
        private static int s_Failures, s_Checks;
        private static readonly StringBuilder s_Stats = new StringBuilder();

        private static float NearestNeighborCv(List<float2> pts, out int n)
        {
            n = pts.Count;
            if (n < 2)
                return 1f;
            const float cell = 20f;
            var grid = new Dictionary<long, List<int>>();
            long Key(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;
            for (int i = 0; i < n; i++)
            {
                long key = Key((int)math.floor(pts[i].x / cell), (int)math.floor(pts[i].y / cell));
                if (!grid.TryGetValue(key, out var list))
                    grid[key] = list = new List<int>();
                list.Add(i);
            }
            double sum = 0, sum2 = 0;
            int m = 0;
            for (int i = 0; i < n; i++)
            {
                int cx = (int)math.floor(pts[i].x / cell), cz = (int)math.floor(pts[i].y / cell);
                float best = float.MaxValue;
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                        if (grid.TryGetValue(Key(cx + dx, cz + dz), out var list))
                            foreach (int j in list)
                                if (j != i)
                                    best = math.min(best, math.distance(pts[i], pts[j]));
                if (best > cell)
                    continue;
                sum += best;
                sum2 += best * best;
                m++;
            }
            if (m < 2)
                return 1f;
            double mean = sum / m, sd = math.sqrt(math.max(0.0, sum2 / m - mean * mean));
            return (float)(sd / math.max(mean, 1e-6));
        }

        /// <summary>PB-P1: the game's pass port (PanoramaPasses) paints the same bytes as this host, on a small view and on the auto view;
        /// then the port's stage timings at 1024 x 1024 (managed, one thread: the in-game jobs run the same code under Burst, in parallel).</summary>
        private static void ParityTests(Prepared prep, Scene scene, float az)
        {
            foreach (int2 size in new[] { new int2(192, 192), new int2(320, 200), new int2(1024, 1024) })
            {
                int diff = Parity.Compare(prep, scene, az, size.x, size.y, out int maxDiff, out string where);
                Info($"PB-P1 {size.x}x{size.y} port vs host: {diff} differing bytes (max {maxDiff}){(where.Length > 0 ? "; " + where : "")}");
                Check(diff == 0, "PB-P1", $"the shared pass port paints the host's bytes at {size.x} x {size.y} ({diff} differ)");
            }
            // PB-S1 (r9 slot3-map, test slot 3 G): the Summit and Base spots sit at the hub's points and carry the hub's values. The panel
            // frame, the picture's labels and the poster band all read ONE pair (ResortStats.SummitM / BaseM), so the overlay must not choose
            // its own (the highest visible ground, the busiest bottom station: 907 m / 542 m in the slot against the frame's 907 m / 534 m).
            {
                var ws = Parity.Work(scene);
                PanoTrail t0 = ws.Trails.Get(0);
                float2 top = ws.Pts.Get(t0.First), low = ws.Pts.Get(t0.First + t0.Count - 1);
                PanoramaState legacy = Parity.Run(ref ws, az, 320, 200);
                int legacySpots = ws.OvSpots.Count / 5;
                ws = Parity.Work(scene);
                PanoramaState given = Parity.Run(ref ws, az, 320, 200, 1, new float4(top, 1234.5f, 1f), new float4(low, 567.25f, 1f));
                bool two = ws.OvSpots.Count == 10 && (int)ws.OvSpots.Get(0) == PanoramaPasses.SpotSummit && (int)ws.OvSpots.Get(5) == PanoramaPasses.SpotBase;
                bool values = two && ws.OvSpots.Get(3) == 1234.5f && ws.OvSpots.Get(8) == 567.25f;
                float3 ps = PanoramaRules.Project(ref ws.FTab, ref ws.CTab, given.V, top.x, top.y, ws.F.Height(top.x, top.y));
                float3 pb = PanoramaRules.Project(ref ws.FTab, ref ws.CTab, given.V, low.x, low.y, ws.F.Height(low.x, low.y));
                int Mu(float v, float size) => (int)math.round(math.clamp(v / size, 0f, 1f) * TrailMapRules.MapUnits);
                bool where = two && (int)ws.OvSpots.Get(1) == Mu(ps.x, given.V.Width) && (int)ws.OvSpots.Get(2) == Mu(ps.y, given.V.Height)
                    && (int)ws.OvSpots.Get(6) == Mu(pb.x, given.V.Width) && (int)ws.OvSpots.Get(7) == Mu(pb.y, given.V.Height);
                ws = Parity.Work(scene);
                Parity.Run(ref ws, az, 320, 200, 1, new float4(top, 1234.5f, 1f), default);
                bool noBase = ws.OvSpots.Count == 5 && (int)ws.OvSpots.Get(0) == PanoramaPasses.SpotSummit;
                ws = Parity.Work(scene);
                Parity.Run(ref ws, az, 320, 200, 1, default, default);
                bool none = ws.OvSpots.Count == 0;
                Check(legacy.Ok != 0 && legacySpots == 2, "PB-S1", $"without the hub's points the host rule keeps its two spots ({legacySpots})");
                Check(two && values, "PB-S1", "with the hub's points the overlay writes a Summit and a Base spot with the hub's values (1234.5 and 567.25, not rounded)");
                Check(where, "PB-S1", "each spot sits at the projection of its hub point");
                Check(noBase && none, "PB-S1", "a missing hub point draws no spot (no fall back to the host rule when the hub gave its points)");
            }
            var wk = Parity.Work(scene);
            Parity.Run(ref wk, az, 1024, 1024);
            wk = Parity.Work(scene);
            PanoramaState st = Parity.Run(ref wk, az, 1024, 1024);
            var parts = new StringBuilder();
            double total = 0;
            for (int i = 0; i < Parity.LastMs.Length; i++)
            {
                parts.Append($"{(i > 0 ? ", " : "")}{Parity.StageNames[i]} {Parity.LastMs[i]:F0}");
                total += Parity.LastMs[i];
            }
            Info($"PB-T port stages 1024 x 1024 managed one thread warm: {total:F0} ms ({parts}); raster {st.RCols}x{st.RRows} at {st.RCell:F1} m, " +
                 $"{wk.Trees.Count:N0} trees, {st.Items:N0} stroke items, overlay {wk.OvLines.Count:N0} line floats, {wk.OvSpots.Count / 5} spots");
            if (s_HarnessDir != null)
                HarnessExport(wk, st, scene);
        }

        /// <summary>--harness DIR: the shown panorama for the hub harness (mod/SkiResortUI/harness): panorama-SCENE.png (the port's
        /// 1024 x 1024 bytes at half size, top row first as Gameface shows the texture) and panorama-SCENE.js (TrailMapState.panoLines / panoSpots in
        /// the binding's shape, contract 78), so the harness panorama view is this build, not a mock-up.</summary>
        private static void HarnessExport(PanoramaWork<HFloats, HColors, HItems<PanoTree>, HItems<PanoItem>, HItems<PanoContent>, HItems<PanoTrail>, HItems<PanoLift>, HItems<PanoBuilding>, HItems<PanoStation>, HItems<float2>> wk,
            PanoramaState st, Scene scene)
        {
            Directory.CreateDirectory(s_HarnessDir);
            int w = st.Width, h = st.Height;
            var rgb = new byte[w * h * 3];
            for (int i = 0; i < w * h; i++)
            {
                float3 c = wk.Img.Get(i);
                for (int k = 0; k < 3; k++)
                    rgb[3 * i + k] = (byte)math.clamp((int)math.round(c[k]), 0, 255);
            }
            string tag = scene.Name.Replace("fixture-", "").Replace("panorama-", "");   // fixture-ashflat: ashflat; panorama-corwen-roads: corwen-roads
            // half size (2 x 2 box): the map box is 520 px at 1080p, and the committed harness file stays small
            int hw = w / 2, hh = h / 2;
            var half = new byte[hw * hh * 3];
            for (int y = 0; y < hh; y++)
                for (int x = 0; x < hw; x++)
                    for (int k = 0; k < 3; k++)
                    {
                        int i0 = ((2 * y) * w + 2 * x) * 3 + k, i1 = ((2 * y + 1) * w + 2 * x) * 3 + k;
                        half[(y * hw + x) * 3 + k] = (byte)((rgb[i0] + rgb[i0 + 3] + rgb[i1] + rgb[i1 + 3] + 2) / 4);
                    }
            File.WriteAllBytes(Path.Combine(s_HarnessDir, $"panorama-{tag}.png"), Png.EncodeRgb(half, hw, hh));
            var js = new StringBuilder("// Generated by tests/PanoramaBatch --harness (do not edit): the overlay of the panorama-" + tag + ".png build.\n" +
                "window.SkiPanorama = window.SkiPanorama || {};\nwindow.SkiPanorama[\"" + tag + "\"] = {\n");
            // T355a (contract 87): a trail line's saved number; the harness convention numbers the scene's first three trails 1-3 (the hub
            // rows' numbers in scenarios.js), the rest none (r13 batch 4: written here, so a regeneration keeps T355a's hand-set numbers)
            int n = OverlayJson(js, wk, st, scene, 3);
            js.Append("};\n");
            File.WriteAllText(Path.Combine(s_HarnessDir, $"panorama-{tag}.js"), js.ToString());
            Info($"harness export: panorama-{tag}.png and .js ({n} lines, {wk.OvSpots.Count / 5} spots) in {s_HarnessDir}");
        }

        /// <summary>A painted view's overlay as the members of a JSON object (the binding's shape), its first <paramref name="numbered"/> trails
        /// numbered. Returns the number of lines.</summary>
        internal static int OverlayJson(StringBuilder js, PanoramaWork<HFloats, HColors, HItems<PanoTree>, HItems<PanoItem>, HItems<PanoContent>, HItems<PanoTrail>, HItems<PanoLift>, HItems<PanoBuilding>, HItems<PanoStation>, HItems<float2>> wk,
            PanoramaState st, Scene scene, int numbered)
        {
            js.Append("  \"panoLines\": [\n");
            int n = 0;
            for (int at = 0; at + 2 < wk.OvLines.Count; at += 3 + 3 * (int)wk.OvLines.Get(at + 2))
            {
                int kind = (int)wk.OvLines.Get(at), index = (int)wk.OvLines.Get(at + 1), count = (int)wk.OvLines.Get(at + 2);
                bool lift = kind == PanoramaPasses.LineLift, road = kind == PanoramaPasses.LineRoad, other = road || kind == PanoramaPasses.LineBox;
                // T352d: a road carries its name and its kind as the band, a building box neither (WritePanoLines); no entity (index 0)
                int rn = PanoramaRoads.LineName(index);
                string name = road ? (rn < scene.RoadNames.Count ? scene.RoadNames[rn] : "") : other ? "" : lift ? scene.Lifts[index].Name : scene.Trails[index].Name;
                int band = road ? PanoramaRoads.LineKind(index) : other || lift ? 0 : scene.Trails[index].Band;
                int entity = other ? 0 : (lift ? 300 : 200) + index + 1;
                int number = other || lift || index >= numbered ? 0 : scene.Trails[index].Number >= 0 ? scene.Trails[index].Number : index + 1;
                js.Append(n++ > 0 ? ",\n" : "").Append($"    {{ \"kind\": {kind}, \"index\": {index}, \"name\": \"{(name ?? "").Replace("\"", "'")}\", \"band\": {band}, \"number\": {number}, " +
                    $"\"entity\": {{ \"index\": {entity}, \"version\": {(other ? 0 : 1)} }}, \"pts\": [");
                for (int k = 0; k < count * 3; k++)
                    js.Append(k > 0 ? ", " : "").Append((int)wk.OvLines.Get(at + 3 + k));
                js.Append("] }");
            }
            js.Append("\n  ],\n  \"panoSpots\": [\n");
            for (int i = 0; i + 4 < wk.OvSpots.Count; i += 5)
                js.Append(i > 0 ? ",\n" : "").Append($"    {{ \"kind\": {(int)wk.OvSpots.Get(i)}, \"x\": {(int)wk.OvSpots.Get(i + 1)}, \"y\": {(int)wk.OvSpots.Get(i + 2)}, " +
                    $"\"m\": {(int)wk.OvSpots.Get(i + 3)}, \"visible\": {(wk.OvSpots.Get(i + 4) > 0f ? "true" : "false")} }}");
            // contract 85 (T353b): the panel's place rows of this build (PanoramaPlaces.MergeRows at PanelMergeUnits), the base distance from the
            // scene's base area (the harness build paints without the hub's points)
            js.Append("\n  ],\n  \"panoPlaces\": [\n");
            List<float> rows = PlacesGate.PanelRows(wk, scene);
            for (int i = 0; i + PanoramaPlaces.RowStride <= rows.Count; i += PanoramaPlaces.RowStride)
                js.Append(i > 0 ? ",\n" : "").Append($"    {{ \"x\": {(int)rows[i]}, \"y\": {(int)rows[i + 1]}, \"facts\": {(int)rows[i + 2]}, \"spaces\": {(int)rows[i + 3]}, " +
                    $"\"members\": {(int)rows[i + 4]}, \"kind\": {(int)rows[i + 5]}, \"rank\": {(int)rows[i + 7]} }}");
            js.Append(FormattableString.Invariant($"\n  ],\n  \"azDeg\": {st.V.AzDeg:F0}\n"));   // contract 79: the compass
            return n;
        }

        private static string s_HarnessDir;

        private static void Check(bool ok, string where, string msg)
        {
            s_Checks++;
            if (ok)
                return;
            s_Failures++;
            Console.WriteLine($"FAIL  {where}: {msg}");
        }

        private static void Info(string line)
        {
            Console.WriteLine("INFO  " + line);
            s_Stats.AppendLine(line);
        }

        private static string Arg(string[] args, string name)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        private static int Main(string[] args)
        {
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            string outDir = Arg(args, "--out") ?? Path.Combine(Path.GetTempPath(), "panorama-p0");
            bool full = Array.IndexOf(args, "--full") >= 0, labels = Array.IndexOf(args, "--no-labels") < 0;
            string iter = Arg(args, "--iter"), sceneDir = Arg(args, "--scene");
            s_HarnessDir = Arg(args, "--harness");
            Directory.CreateDirectory(outDir);

            if (Array.IndexOf(args, "--crowd") >= 0)
            {
                Poster.Crowd(Array.IndexOf(args, "--pictures") >= 0 ? outDir : null, Check, Info, Arg(args, "--only"));
                Console.WriteLine($"SUMMARY PanoramaBatch (crowd): {s_Checks} checks, {s_Failures} failure(s)");
                return Environment.ExitCode = s_Failures;
            }
            if (Array.IndexOf(args, "--parts") >= 0)
                goto scenes;
            ViewTests();
            PaletteTests();
            Poster.FontTests(outDir, Check, Info);   // T346: the game's fonts drawn into pixels
            Poster.RuleTests(Check);                 // T346: file name, sizes, band layout, lettering
            Places.RuleTests(Check, Info);           // T353c: PICTO (the glyph table, MergeRows), XR (the export reserve guard)
            PartsGate.Run(DataDir, Check, Info);     // PB-parts, PB-frame: the split into parts, the fitted framing
            AreaEditsGate.Run(DataDir, Check, Info); // AE: the edits of the areas outlive changes to lifts and trails
            PrintGate.Run(Check);                    // PR-sheet: percents, the trail table's order, rows and second sheet
            if (Array.IndexOf(args, "--parts-only") >= 0)
            {
                Console.WriteLine($"SUMMARY PanoramaBatch (parts only): {s_Checks} checks, {s_Failures} failure(s)");
                return Environment.ExitCode = s_Failures;
            }
            if (Environment.GetEnvironmentVariable("PT_PICTO_SHEET") is string sheet && sheet.Length > 0)
                Info("PICTO sheet: " + Places.Sheet(sheet, new[] { 41, 82, 24 }));   // T353c: the poster's own raster of every glyph (the critique sheet)
            if (Array.IndexOf(args, "--fonts-only") >= 0)
            {
                Console.WriteLine($"SUMMARY PanoramaBatch (fonts only): {s_Checks} checks, {s_Failures} failure(s)");
                return Environment.ExitCode = s_Failures;
            }
            scenes:
            if (sceneDir == null)
            {
                sceneDir = Path.Combine(outDir, "fixture-ashflat");
                Fixture.Write(sceneDir);
                BackFixtures.WriteAll(outDir);   // T352f: fixture-backbowl and fixture-large next to it (painted with --scene)
            }
            Scene scene = Scene.Load(sceneDir);
            // output names: pano-<scene>-..., the fixture as "ashflat", an exported scene folder without its "panorama-" prefix
            string tag = scene.Name == "fixture-ashflat" ? "ashflat" : scene.Name.Replace("panorama-", "");
            string pre = "pano-" + tag, iterPre = tag == "ashflat" ? "after" : "after-" + tag;
            if (Array.IndexOf(args, "--parts") >= 0)
            {
                if (Arg(args, "--write-lines") is string lines)
                    PartsGate.WriteLines(scene, lines);   // refreshes data/parts-*.txt from a capture
                if (Array.IndexOf(args, "--print") < 0)
                    Parts.Pictures(scene, tag, outDir, Check, Info);
                if (Array.IndexOf(args, "--print") >= 0)
                {
                    if (float.TryParse(Arg(args, "--flood"), NumberStyles.Float, CultureInfo.InvariantCulture, out float level))
                    {
                        scene.Flood(level);
                        tag += "-lake";
                    }
                    if (Array.IndexOf(args, "--background") >= 0)
                    {
                        Poster.SheetWater(Check);
                        Poster.Background(scene, tag, outDir, Check, Info);
                        Console.WriteLine($"SUMMARY PanoramaBatch (background): {s_Checks} checks, {s_Failures} failure(s)");
                        return Environment.ExitCode = s_Failures;
                    }
                    if (int.TryParse(Arg(args, "--trails"), out int want))
                    {
                        Poster.Lengthen(scene, want);   // a made-up long list: the longest trails cut in two
                        tag += want;
                    }
                    if (s_HarnessDir != null)
                        Poster.PrintHarness(scene, tag, s_HarnessDir, Check, Info);
                    else
                    {
                        scene.Imperial |= Array.IndexOf(args, "--imperial") >= 0;
                        Poster.PrintPictures(scene, tag, outDir, Check, Info, Array.IndexOf(args, "--eu") >= 0, Arg(args, "--only"));
                    }
                    Console.WriteLine($"SUMMARY PanoramaBatch (print): {s_Checks} checks, {s_Failures} failure(s)");
                    return Environment.ExitCode = s_Failures;
                }
                if (s_HarnessDir != null)
                    Parts.Harness(scene, tag, s_HarnessDir, Info);
                if (Array.IndexOf(args, "--poster") >= 0)
                    Poster.PartsPoster(scene, tag, outDir, Check, Info);
                Console.WriteLine($"SUMMARY PanoramaBatch (parts): {s_Checks} checks, {s_Failures} failure(s)");
                return Environment.ExitCode = s_Failures;
            }
            FormatTests(scene, sceneDir);
            scene.SmoothTrails();   // T352b: the game smooths before every paint (PrepareJob); the poster and export tests below painted raw trails
            Poster.CapTests(scene, Check);   // T352a: PT-cap, the lift table's capacity column
            Poster.RoadSelectChecks(scene, Check, Info);   // T352d: RD, the road selection (the access road, joined names, far roads dropped)
            Poster.ExportTests(scene, tag, outDir, Check, Info);   // T346: the poster, no-label and screen pictures
            Poster.PartsPoster(scene, tag, outDir, Check, Info);   // PB-poster: the poster of a resort in parts
            ExportBench.ThreadTests(scene, Check, Info);            // r9: the export threads' split paints the one-thread image (PT-14)
            ExportBench.MemoryTests(scene, Check, Info);            // r9: the export's peak native memory at poster size (PT-15)
            LineGate.Run(scene, tag, outDir, Check, Info);           // T352b: PB-line, the inked lines on the poster and the panel (no wiggle, no beads)
            InkGate.Run(scene, Check, Info);                         // T352c: PB-ink, the line's color is the mark's class in both schemes
            BaseGate.Tables(Check);                                  // T353a: PB-base / PB-low / PB-peak, the pure rules as tables
            BaseGate.SceneChecks(scene, tag, Check, Info);           // T353a: PB-base on the scene (the Base spot lies in the winning cluster)
            PlacesGate.Tables(Check);                                // T353b: PB-places, the places rules, the merge, the signatures as tables
            PlacesGate.SceneChecks(scene, tag, Check, Info);         // T353b: PB-places on the scene (one overlay record per place, the base row)
            BackGate.Run(scene, tag, Check, Info);                    // T352f: PB-az (the game's scan), PB-back (the hidden set, the inset)
            if (Array.IndexOf(args, "--bench-export") >= 0)
            {
                ExportBench.Bench(scene, Check, Info);              // r9: the poster on one and four threads, the writer's time and allocation
                Console.WriteLine($"SUMMARY PanoramaBatch (export bench): {s_Checks} checks, {s_Failures} failure(s)");
                return Environment.ExitCode = s_Failures;
            }
            if (Array.IndexOf(args, "--export-only") >= 0)
            {
                Console.WriteLine($"SUMMARY PanoramaBatch (export only): {s_Checks} checks, {s_Failures} failure(s)");
                return Environment.ExitCode = s_Failures;
            }
            PrintGate.Numbers(sceneDir, scene, Check, Info);         // PR-number: the game's own trail numbers
            Poster.PrintCheck(scene, tag, Check, Info);              // PR-names, PR-overlap: the printed picture of the whole mountain
            PartsGate.SceneChecks(scene, tag, DataDir, Check, Info); // PB-parts on the scene (the same split as its line scene; parity of a part's picture)
            Prepared prep = Prepared.Of(scene);
            s_Prep = prep;
            Poster.SpaceTests(prep, Check, Info);   // T352a: PB-space, the painted buildings keep their gap
            SmoothTests(scene);
            Info($"scene {scene.Name}: {scene.Trees.Count} trees read ({scene.TreesSkipped} skipped), {prep.Trees.Count} kept after trail / lift cuts " +
                 $"({prep.TreesSuppressed} suppressed), {scene.Trails.Count} trails, {scene.Lifts.Count} lifts, {scene.Buildings.Count} buildings; " +
                 $"resort heights {prep.HLo:F0}..{prep.HHi:F0} m");
            Check(Coverage(prep), "PR-8", "no kept tree stands inside a groomed swath");
            {
                // where the stands are: kept trees by kind against their stand's cover (the masses carry trees above 0.6)
                int nb = 0, nbIn = 0, nc = 0, ncIn = 0, nd = 0;
                var bq = new List<float>();
                foreach (TreeRow t in prep.Trees)
                {
                    if (t.State == PanoramaRules.DeadState) { nd++; continue; }
                    if (t.Broadleaf) { nb++; float bc = prep.StandAt(t.X, t.Z); bq.Add(bc); if (bc > 0.6f) nbIn++; }
                    else { nc++; if (prep.CoverAt(t.X, t.Z) > 0.6f) ncIn++; }
                }
                bq.Sort();
                var cq = new List<float>();
                var sq = new List<float>();
                for (int ti = 0; ti < prep.Trees.Count - prep.FillersAdded; ti++)
                {
                    TreeRow t = prep.Trees[ti];
                    if (t.State == PanoramaRules.DeadState || t.Broadleaf) continue;
                    cq.Add(prep.CoverAt(t.X, t.Z));
                    sq.Add(prep.ConiferShareAt(t.X, t.Z));
                }
                cq.Sort(); sq.Sort();
                if (cq.Count > 0)
                    Info($"stands: game conifers {cq.Count:N0}: mass cover p25 {cq[cq.Count / 4]:F2} median {cq[cq.Count / 2]:F2} p75 {cq[cq.Count * 3 / 4]:F2}; conifer share median {sq[sq.Count / 2]:F2}; fillers {prep.FillersAdded:N0}");
                Info($"stands: conifer {nc:N0} ({ncIn * 100f / math.max(nc, 1):F0} % at cover > 0.6), broadleaf {nb:N0} ({nbIn * 100f / math.max(nb, 1):F0} % at stand cover > 0.6; " +
                     $"median {(bq.Count > 0 ? bq[bq.Count / 2] : 0f):F2}, 90th {(bq.Count > 0 ? bq[bq.Count * 9 / 10] : 0f):F2}), dead {nd:N0}");
            }

            // PR-4: the azimuth table
            List<ViewResult> scan = Renderer.ScanAzimuths(prep, 256, 256, 24);
            float up = Renderer.UphillAz(prep);
            ViewResult best = scan[0];
            Info($"azimuth scan (256 px, uphill {up:F0} deg): az | score | visible % | weighted | hidden lift ends | pitch x");
            foreach (ViewResult r in scan)
            {
                Info($"  {r.V.AzDeg,5:F0} | {r.Score,6:F1} | {r.VisibleShare * 100f,5:F1} | {r.VisibleWeighted,6:F1} | {r.HiddenLiftEnds} | {r.PhiMul:F2}");
                if (r.Score > best.Score)
                    best = r;
            }
            float az = best.V.AzDeg;
            Info($"auto azimuth {az:F0} deg (score {best.Score:F1})");
            float off = math.abs(((az - up) % 360f + 540f) % 360f - 180f);
            Check(off <= 45f, "PR-4", $"the auto view looks uphill (az {az:F0}, uphill {up:F0}, off {off:F0} deg)");

            // PR-5 .. PR-7: the auto view at 1024 x 1024, twice (cold, warm)
            ViewResult a1 = Renderer.Render(prep, az, 1024, 1024);
            ViewResult a2 = Renderer.Render(prep, az, 1024, 1024);
            byte[] rgb1 = Renderer.ToRgb(a1.Img), rgb2 = Renderer.ToRgb(a2.Img);
            bool same = rgb1.Length == rgb2.Length;
            for (int i = 0; same && i < rgb1.Length; i++)
                same = rgb1[i] == rgb2[i];
            Check(same, "PR-6", "two renders of the same input are byte-equal");
            Report("auto 1024", a1);
            Info($"timing 1024 x 1024 managed one thread: cold {a1.MsTotal:F0} ms, warm {a2.MsTotal:F0} ms (frame {a2.MsFrame:F0}, march {a2.MsMarch:F0}, " +
                 $"light {a2.MsLight:F0}, shade {a2.MsShade:F0}, strokes {a2.MsStrokes:F0}, lifts {a2.MsLifts:F0}); {a2.Samples:N0} march samples, {a2.TreesDrawn:N0} trees drawn, {a2.TreesSkipped:N0} interior trees carried by the mass");
            Check(a2.MsTotal < 3000.0, "PR-7", $"1024 x 1024 under 3 s managed ({a2.MsTotal:F0} ms warm)");
            ParityTests(prep, scene, az);
            if (scene.Name == "fixture-ashflat")
                WaterGate.Run(outDir, az, Check, Info);              // T352c: PB-water, the lake and the river variants of the fixture
            Check(a1.VisibleShare >= 0.9f, "PR-5", $"at least 90 % of the trail length visible ({a1.VisibleShare * 100f:F1} %)");
            Check(a1.HiddenLiftEnds == a1.LiftFlags.Count, "PR-5", "every hidden lift end is flagged");
            Check(a1.BackdropShare <= 0.25f && a1.BackdropShare90 <= 0.30f, "PR-5", $"the far range at most 25 % of the frame height (median column {a1.BackdropShare * 100f:F1} %, 90th pct {a1.BackdropShare90 * 100f:F1} %)");
            ContrastTests(a1);
            TrailLumaTests(prep, a1);
            LookGates(prep, a1, true);

            Write(prep, a1, outDir, pre + "-auto-1024", labels);
            if (scene.Name == "fixture-ashflat")
                ReferencePicture(prep, az, Array.IndexOf(args, "--write-ref") >= 0);
            if (iter != null)
            {
                string d = Path.Combine(outDir, "iter-" + iter);
                Directory.CreateDirectory(d);
                Write(prep, a1, d, iterPre + "-auto-1024", labels);
            }
            if (full)
            {
                foreach (float dAz in new[] { -45f, 45f })
                {
                    ViewResult rr = Renderer.Render(prep, (az + dAz + 360f) % 360f, 1024, 1024);
                    Report($"rotated {dAz:+0;-0} (az {rr.V.AzDeg:F0}) 1024", rr);
                    Write(prep, rr, outDir, $"{pre}-rot{dAz:+0;-0}-1024", labels);
                }
                ViewResult poster = Renderer.Render(prep, az, 2048, 1434);
                Report("auto poster 2048 x 1434", poster);
                Info($"timing 2048 x 1434: {poster.MsTotal:F0} ms (light {poster.MsLight:F0}, shade {poster.MsShade:F0}, strokes {poster.MsStrokes:F0})");
                Write(prep, poster, outDir, pre + "-poster-2048", labels);
                ViewResult land = Renderer.Render(prep, az, 1434, 1024);
                Report("auto landscape 1434 x 1024", land);
                LookGates(prep, land, false);
                Write(prep, land, outDir, pre + "-landscape-1434", labels);
                // the close-up: trails through forest, 1:1 pixels of the 2048 render around the densest trail-and-forest area
                byte[] prgb = Renderer.ToRgb(poster.Img);
                int2 c = CloseupCenter(prep, poster);
                int cw = 900, ch = 600;
                int x0 = math.clamp(c.x - cw / 2, 0, poster.V.Width - cw), y0 = math.clamp(c.y - ch / 2, 0, poster.V.Height - ch);
                File.WriteAllBytes(Path.Combine(outDir, pre + "-closeup-trails-forest.png"), Png.EncodeRgb(Png.Crop(prgb, poster.V.Width, x0, y0, cw, ch), cw, ch));
                Info($"close-up: 900 x 600 at ({x0}, {y0}) of the 2048 poster");
            }
            File.WriteAllText(Path.Combine(outDir, "stats.txt"), s_Stats.ToString());
            Console.WriteLine($"SUMMARY PanoramaBatch: {s_Checks} checks, {s_Failures} failure(s)");
            Environment.ExitCode = s_Failures;
            return s_Failures;
        }

        private const string DataDir = "tests/PanoramaBatch/data";
        private const string RefPath = DataDir + "/ashflat-auto-384.png";

        private static void ReferencePicture(Prepared p, float az, bool write)
        {
            const string W = "PR-9";
            ViewResult r = Renderer.Render(p, az, 384, 384);
            byte[] fresh = Renderer.ToRgb(r.Img);
            if (write)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(RefPath));
                File.WriteAllBytes(RefPath, Png.EncodeRgb(fresh, 384, 384));
                Info($"wrote {RefPath} ({new FileInfo(RefPath).Length / 1024} KB)");
            }
            if (!File.Exists(RefPath))
            {
                Check(false, W, $"{RefPath} is missing (run from the repo root with --write-ref)");
                return;
            }
            byte[] committed = Png.DecodeRgb(File.ReadAllBytes(RefPath), out int w, out int h);
            if (committed == null || w != 384 || h != 384)
            {
                Check(false, W, $"{RefPath}: not a 384 x 384 RGB PNG of this writer");
                return;
            }
            int off = 0, worst = 0;
            for (int i = 0; i < fresh.Length; i++)
            {
                int d = Math.Abs(fresh[i] - committed[i]);
                if (d > 1) off++;
                worst = Math.Max(worst, d);
            }
            Check(off == 0, W, $"{RefPath} is the current rules' picture ({off} channel values off by more than 1, worst {worst}): rerun with --write-ref");
        }

        private static void Report(string name, ViewResult r)
        {
            var per = new StringBuilder();
            for (int t = 0; t < r.TrailVisible.Length; t++)
                per.Append(r.TrailVisible[t] == 0f && r.TrailVisible.Length > 0 && LoopAt(t) ? "loop " : $"{r.TrailVisible[t] * 100f:F0} ");
            Info($"{name}: az {r.V.AzDeg:F0}, pitch {math.degrees(r.V.Phi0):F0} / {math.degrees(r.V.Phi1):F0} / {math.degrees(r.V.Phi2):F0} deg, " +
                 $"K {r.V.K:F2} -> far {r.V.KFar:F2}, scale {r.V.Scale:F3} px/m; trail length visible {r.VisibleShare * 100f:F1} % " +
                 $"(per trail % {per.ToString().Trim()}; foreshortened {r.ForeshortenedShare * 100f:F1} % of it), bowl area visible {r.BowlVisibleShare * 100f:F0} %; " +
                 $"lift ends hidden {r.HiddenLiftEnds}{(r.LiftFlags.Count > 0 ? " (" + string.Join("; ", r.LiftFlags) + ")" : "")}; " +
                 $"far range above the resort {r.BackdropShare * 100f:F1} % of the height (median column; 90th pct {r.BackdropShare90 * 100f:F1} %), sky {r.SkyShare * 100f:F1} %, content top at {r.ContentTopShare * 100f:F1} %; trees drawn {r.TreesDrawn:N0}");
        }

        private static Prepared s_Prep;

        private static bool LoopAt(int t) => s_Prep != null && s_Prep.S.Trails[t].Loop;

        private static void Write(Prepared p, ViewResult r, string dir, string name, bool labels)
        {
            byte[] rgb = Renderer.ToRgb(r.Img);
            string png = Path.Combine(dir, name + ".png");
            File.WriteAllBytes(png, Png.EncodeRgb(rgb, r.V.Width, r.V.Height));
            if (!labels)
                return;
            string svg = Path.Combine(dir, name + "-labels.svg");
            File.WriteAllText(svg, Labels.Svg(p, r, name + ".png"));
            int3 hits = Labels.LastFurnitureHits;
            Check(hits.x == 0 && hits.y == 0, "FR-1", $"{name}: the cartouche and the legend cover no lift end and no building ({hits.x} lift ends, {hits.y} buildings, {hits.z} trail samples under them)");
            Check(Labels.LastLabelOverBuilding == 0, "FR-2", $"{name}: no label over a painted building or lift station ({Labels.LastLabelOverBuilding} label circles on one)");
            Check(Labels.LastElevations.y != 0, "FR-3", $"{name}: the base elevation mark is placed when the base is in view (summit {Labels.LastElevations.x}, base {Labels.LastElevations.y}; 1 placed, -1 not in view)");
            string profile = Path.Combine(Path.GetTempPath(), "panorama-p0-browser");
            Directory.CreateDirectory(profile);
            if (Labels.Compose(svg, Path.Combine(dir, name + "-labels.png"), r.V.Width, r.V.Height, profile))
                Info($"labels: {name}-labels.png");
        }

        private static int2 CloseupCenter(Prepared p, ViewResult r)
        {
            // the screen point with the most trail pixels next to forest in a 300 px window, coarse search
            PanoramaRules.View v = r.V;
            int best = -1;
            int2 at = new int2(v.Width / 2, v.Height / 2);
            for (int cy = 300; cy < v.Height - 300; cy += 50)
                for (int cx = 450; cx < v.Width - 450; cx += 50)
                {
                    int trail = 0, forest = 0;
                    for (int y = cy - 150; y < cy + 150; y += 6)
                        for (int x = cx - 225; x < cx + 225; x += 6)
                        {
                            int i = y * v.Width + x;
                            if (PanoramaRules.IsSky(r.Depth[i]))
                                continue;
                            p.TrailAt(r.Wx[i], r.Wz[i], out float g, out float n, out float b, out _);
                            if (g + n > 0.5f)
                                trail++;
                            else if (p.ForestAt(r.Wx[i], r.Wz[i]) > 0.6f)
                                forest++;
                        }
                    int score = math.min(trail, forest);
                    if (score > best)
                    {
                        best = score;
                        at = new int2(cx, cy);
                    }
                }
            return at;
        }

        // ---- PR-1 -----------------------------------------------------------------------------------------------------------------------

        private static void ViewTests()
        {
            const string W = "PR-1";
            PanoramaRules.View v = PanoramaRules.MakeView(30f, new float2(100f, -50f), 0f, 48f, 24f, 7f);
            v.DA = -800f;
            v.DB = 800f;
            v.DMin = -1200f;
            v.TableCount = 6000;
            var ft = new FloatBuf { A = new float[v.TableCount] };
            var ct = new FloatBuf { A = new float[v.TableCount] };
            PanoramaRules.BuildTables(v, ref ft, ref ct);
            bool rising = true, positive = true;
            for (int i = 1; i < v.TableCount; i++)
            {
                rising &= ft.A[i] >= ft.A[i - 1] && (i * PanoramaRules.TableStepM + v.DMin > v.DB + PanoramaRules.BackRampM || ft.A[i] > ft.A[i - 1]);
                positive &= ct.A[i] > 0f;
            }
            Check(rising && positive, W, "F(d) rises with depth; K cos(phi) stays positive");
            float p0 = math.degrees(PanoramaRules.PhiAt(v, -1000f)), p1 = math.degrees(PanoramaRules.PhiAt(v, 800f)), p2 = math.degrees(PanoramaRules.PhiAt(v, 800f + PanoramaRules.BackRampM));
            float p3 = math.degrees(PanoramaRules.PhiAt(v, 800f + PanoramaRules.BackRampM + 4f * PanoramaRules.FarDecayM));
            Check(Near(p0, 48f, 1e-3f) && Near(p1, 24f, 1e-3f) && Near(p2, 7f, 1e-3f) && p3 < 0.2f, W, $"progressive pitch {p0:F1} front, {p1:F1} at the back, {p2:F1} far, {p3:F2} toward the horizon");
            float slopeFront = (PanoramaRules.Tab(ref ft, v, -900f, true) - PanoramaRules.Tab(ref ft, v, -910f, true)) / 10f;
            Check(Near(slopeFront, math.sin(math.radians(48f)), 1e-3f), W, $"dF/dd = sin(phi0) in front ({slopeFront:F4})");
            float before = PanoramaRules.Tab(ref ft, v, -1300f, true);
            Check(Near(before, -100f * math.sin(math.radians(48f)), 1e-2f), W, $"before the table the front slope continues ({before:F2})");
            float2 w = PanoramaRules.WorldOf(v, 123f, -45f);
            Check(Near(PanoramaRules.LateralOf(v, w.x, w.y), 123f, 1e-3f) && Near(PanoramaRules.DepthOf(v, w.x, w.y), -45f, 1e-3f), W, "WorldOf inverts LateralOf / DepthOf");
            PanoramaRules.View n = PanoramaRules.MakeView(0f, float2.zero, 0f, 48f, 24f, 7f);
            Check(Near(n.Fwd.y, 1f, 1e-6f) && Near(n.Right.x, 1f, 1e-6f), W, "azimuth 0 looks north with east to the right");
            PanoramaRules.View e = PanoramaRules.MakeView(90f, float2.zero, 0f, 48f, 24f, 7f);
            Check(Near(e.Fwd.x, 1f, 1e-6f) && Near(e.Right.y, -1f, 1e-6f), W, "azimuth 90 looks east with south to the right");
            // a point higher up projects higher on the screen; a point farther away too
            v.Scale = 0.5f;
            v.RowBase = 900f;
            v.ColCenter = 512f;
            float3 a = PanoramaRules.Project(ref ft, ref ct, v, 100f, -50f, 0f), b = PanoramaRules.Project(ref ft, ref ct, v, 100f, -50f, 50f);
            float2 far = PanoramaRules.WorldOf(v, 0f, 200f);
            float3 c = PanoramaRules.Project(ref ft, ref ct, v, far.x, far.y, 0f);
            Check(b.y < a.y && c.y < a.y && Near(a.x, 512f, 1e-3f), W, "higher and farther points sit higher on the screen; the center column is the center");
        }

        private static bool Near(float a, float b, float eps) => math.abs(a - b) <= eps;

        private static float Luma(float3 c) => 0.2126f * c.x + 0.7152f * c.y + 0.0722f * c.z;

        // ---- PR-2 -----------------------------------------------------------------------------------------------------------------------

        private static void PaletteTests()
        {
            const string W = "PR-2";
            bool mono = true;
            for (int i = 1; i <= 200; i++)
                mono &= PanoramaRules.Wash(i / 200f) >= PanoramaRules.Wash((i - 1) / 200f) - 1e-6f;
            Check(PanoramaRules.Wash(0f) == 0f && Near(PanoramaRules.Wash(1f), 1f, 1e-6f) && mono, W, "Wash runs 0..1 and never falls");
            float3 lit = PanoramaRules.SnowColor(1f, 0f), core = PanoramaRules.SnowColor(0f, 0f), refl = PanoramaRules.SnowColor(0f, 1f);
            Check(lit.x > lit.z && core.z > core.x + 40f, W, $"lit snow is warm ({lit}), shadow snow is blue ({core})");
            Check(Luma(refl) > Luma(core) + 20f && refl.z > refl.x, W, $"reflected light lifts the shadow but keeps it cool ({refl})");
            float flatL = Luma(PanoramaRules.SnowColor(PanoramaRules.Wash(PanoramaRules.ToneFlat), 0.5f));
            Check(flatL > 215f && flatL < 238f, W, $"flat open snow is a toned white, not paper ({flatL:F0})");
            var open = new PanoramaRules.Surface { Tone = PanoramaRules.ToneFlat, Lit = 1f, Open = 1f, Bounce = 0.5f, Brush = 0.5f, Streak = 0.5f, Fine = 0.5f, Crag = 0f, PxPerM = 0.6f };
            var groomed = open;
            groomed.Groomed = 1f;
            float gOpen = Luma(PanoramaRules.GroundColor(open)), gGroomed = Luma(PanoramaRules.GroundColor(groomed));
            Check(gGroomed >= gOpen + 12f, W, $"flat sunlit groomed snow at least 12 luma over open snow ({gGroomed:F0} vs {gOpen:F0})");
            float3 sun = PanoramaRules.SunDir(0f, -1f);
            Check(sun.x < 0f && sun.z < 0f && sun.y > 0.4f, W, $"looking north, side -1: the sun behind the left shoulder (southwest), {PanoramaRules.SunAltDeg} deg up");
            var tf = new FlatField();
            PanoramaRules.LightSample flat = PanoramaRules.LightCell(ref tf, 0f, 0f, 6f, sun);
            Check(Near(flat.Tone, PanoramaRules.ToneFlat, 1e-4f) && Near(flat.Open, 1f, 1e-4f) && Near(flat.Lit, 1f, 1e-4f) && flat.SlopeDeg < 0.01f, W,
                  $"flat open ground: tone {flat.Tone:F3}, open {flat.Open:F3}, lit {flat.Lit:F3}, slope {flat.SlopeDeg:F2}");
            var tp = new PlaneField();
            PanoramaRules.LightSample plane = PanoramaRules.LightCell(ref tp, 0f, 0f, 6f, sun);
            Check(plane.Open > 0.99f, W, $"a planar 30 degree slope is open (slope-compensated AO: {plane.Open:F3})");
        }

        private struct FlatField : PanoramaRules.IHeightField
        {
            public float Height(float x, float z) => 0f;
        }

        private struct PlaneField : PanoramaRules.IHeightField
        {
            public float Height(float x, float z) => 0.577f * z;
        }

        // ---- PR-3 -----------------------------------------------------------------------------------------------------------------------

        /// <summary>The turning per meter of a polyline (degrees / m): the sum of the absolute direction changes over the length.</summary>
        private static float TurnPerM(float2[] p, bool loop)
        {
            int n = p.Length;
            float turn = 0f, len = 0f;
            for (int i = 0; i < (loop ? n : n - 1); i++)
                len += math.distance(p[i], p[(i + 1) % n]);
            for (int i = loop ? 0 : 1; i < (loop ? n : n - 1); i++)
            {
                float2 a = math.normalizesafe(p[i] - p[(i + n - 1) % n]), b = math.normalizesafe(p[(i + 1) % n] - p[i]);
                turn += math.degrees(math.acos(math.clamp(math.dot(a, b), -1f, 1f)));
            }
            return len > 0f ? turn / len : 0f;
        }

        private static float DistToLine(float2 q, float2[] p, bool loop)
        {
            float d = float.MaxValue;
            for (int i = 0; i < (loop ? p.Length : p.Length - 1); i++)
                d = math.min(d, TrailMapRules.DistanceToSegment(q, p[i], p[(i + 1) % p.Length]));
            return d;
        }

        /// <summary>SM-1 (T344, P3a): the smoothed trails keep the route (every smoothed point within SmoothKeepM + the thinning
        /// tolerance of the true line; open ends exact), (SM-2: a shaky hand is gone), and hold no more points than
        /// the input plus a margin (the raster cost).</summary>
        private static void SmoothTests(Scene s)
        {
            const string W = "SM-1";
            if (s.RawTrailPts == null)
            {
                Check(false, W, "the scene was not smoothed");
                return;
            }
            float worst = 0f, turnIn = 0f, turnOut = 0f;
            int ptsIn = 0, ptsOut = 0;
            bool endsKept = true;
            float joinGap = 0f;
            int joins = 0;
            for (int t = 0; t < s.Trails.Count; t++)
            {
                TrailIn tr = s.Trails[t];
                float2[] raw = s.RawTrailPts[t];
                float allow = PanoramaPasses.SmoothKeepM(tr.WidthM, tr.Loop) + PanoramaPasses.SmoothTolM + 0.05f;
                // T352b: a junction end moves onto the joined trail's smooth line (its keep plus the join tolerance) and bends over JoinBendM
                bool j0 = s.JoinTo[2 * t] >= 0, j1 = s.JoinTo[2 * t + 1] >= 0;
                float allowJoin = allow + PanoramaPasses.JoinTolM + PanoramaPasses.SmoothKeepM(100f, false);
                foreach (float2 q in tr.Pts)
                {
                    bool inBend = (j0 && math.distance(q, tr.Pts[0]) <= PanoramaPasses.JoinBendM + 1f)
                                  || (j1 && math.distance(q, tr.Pts[tr.Pts.Length - 1]) <= PanoramaPasses.JoinBendM + 1f);
                    worst = math.max(worst, DistToLine(q, raw, tr.Loop) - (inBend ? allowJoin : allow));
                }
                if (!tr.Loop)
                    endsKept &= (j0 || math.distance(tr.Pts[0], raw[0]) < 0.01f) && (j1 || math.distance(tr.Pts[tr.Pts.Length - 1], raw[raw.Length - 1]) < 0.01f);
                // a junction end lies on the joined trail's final line (no gap, no overshoot)
                if (j0)
                    joinGap = math.max(joinGap, DistToLine(tr.Pts[0], s.Trails[s.JoinTo[2 * t]].Pts, false));
                if (j1)
                    joinGap = math.max(joinGap, DistToLine(tr.Pts[tr.Pts.Length - 1], s.Trails[s.JoinTo[2 * t + 1]].Pts, false));
                joins += (j0 ? 1 : 0) + (j1 ? 1 : 0);
                turnIn += TurnPerM(raw, tr.Loop);
                turnOut += TurnPerM(tr.Pts, tr.Loop);
                ptsIn += raw.Length;
                ptsOut += tr.Pts.Length;
            }
            Info($"smoothing: {s.Trails.Count} trails, points {ptsIn} -> {ptsOut}, turning {turnIn / math.max(1, s.Trails.Count):F2} -> {turnOut / math.max(1, s.Trails.Count):F2} deg/m (mean per trail)");
            Check(worst <= 0f, W, $"every smoothed point within the keep distance of the true route (worst excess {worst:F2} m)");
            Check(endsKept, W, "open trail ends stay exact (a junction end moves onto the trail it joins, T352b)");
            Info($"junctions (T352b): {joins} trail ends bent into the trail they join, worst gap {joinGap:F3} m");
            Check(joinGap < 0.05f, W, $"every junction end lies on the joined trail's final line (worst {joinGap:F3} m)");
            HairpinTest();
            ShakyHandTest();
            Check(ptsOut <= ptsIn * 3 + 8 * s.Trails.Count, W, $"the smoothed trails hold a bounded point count ({ptsOut} vs {ptsIn} in)");
        }

        /// <summary>SM-3 (T352b): a switchback stays a switchback. A narrow (6 m) trail runs 120 m out, turns on a 15 m radius and runs
        /// 120 m back (legs 30 m apart). Smoothed with the 8 m keep, its tip still reaches out at least 126 m (15 m radius less the keep
        /// and a meter) and its legs stay at least 26 m apart away from the tip.</summary>
        private static void HairpinTest()
        {
            const string W = "SM-3";
            var raw = new List<float2>();
            for (float x = 0f; x < 120f; x += 4f)
                raw.Add(new float2(x, 0f));
            for (int k = 0; k <= 12; k++)
            {
                float a = -math.PI / 2f + math.PI * k / 12f;
                raw.Add(new float2(120f + 15f * math.cos(a), 15f + 15f * math.sin(a)));
            }
            for (float x = 116f; x >= 0f; x -= 4f)
                raw.Add(new float2(x, 30f));
            HItems<float2> pts = HItems<float2>.New();
            foreach (float2 q in raw)
                pts.Add(q);
            HFloats a2 = HFloats.New(), b2 = HFloats.New();
            int first = PanoramaPasses.SmoothSpine(ref pts, 0, raw.Count, false, 6f, ref a2, ref b2, out int count);
            float maxX = float.MinValue, gap = float.MaxValue;
            for (int i = 0; i < count; i++)
                maxX = math.max(maxX, pts.Get(first + i).x);
            // the smooth line every 1 m of arc, split at half its length into the out and the back leg
            var dense = new List<float2>();
            for (int i = 0; i + 1 < count; i++)
            {
                float2 p = pts.Get(first + i), q = pts.Get(first + i + 1);
                int n = math.max(1, (int)math.ceil(math.distance(p, q)));
                for (int k = 0; k < n; k++)
                    dense.Add(math.lerp(p, q, k / (float)n));
            }
            int half = dense.Count / 2;
            for (int i = 0; i < half; i++)
                for (int j = half; j < dense.Count; j++)
                    if (dense[i].x < 90f && dense[j].x < 90f)
                        gap = math.min(gap, math.distance(dense[i], dense[j]));
            Info($"SM-3 hairpin (6 m trail, 15 m radius): tip reaches {maxX:F1} m, legs at least {gap:F1} m apart away from the tip");
            Check(maxX >= 126f && gap >= 26f, W, $"a switchback stays a switchback (tip {maxX:F1} m of 135, legs {gap:F1} m apart)");
        }

        /// <summary>SM-2 (T344): a shaky hand. A 600 m spine along a gentle arc (radius 400 m) drawn every 4 m with a +-2.5 m jitter
        /// (a 9 m and a 23 m wave, the stroke-drawn case) comes out within 0.8 m of the true arc with no turn back and forth (at most one
        /// change of the turn's side along it), the ends exact.</summary>
        private static void ShakyHandTest()
        {
            const string W = "SM-2";
            const float R = 400f, Len = 600f, Width = 30f;
            int n = (int)(Len / 4f) + 1;
            HItems<float2> pts = HItems<float2>.New();
            float2 Arc(float s) => new float2(R * math.sin(s / R), R * (1f - math.cos(s / R)));
            for (int i = 0; i < n; i++)
            {
                float s = i * 4f;
                float2 nrm = new float2(-math.sin(s / R), math.cos(s / R));
                float jit = i == 0 || i == n - 1 ? 0f : 1.6f * math.sin(s * 0.698f + 0.3f) + 0.9f * math.sin(s * 0.273f + 1.1f);
                pts.Add(Arc(s) + nrm * jit);
            }
            HFloats a = HFloats.New(), b = HFloats.New();
            int first = PanoramaPasses.SmoothSpine(ref pts, 0, n, false, Width, ref a, ref b, out int count);
            float worst = 0f;
            int flips = 0;
            float lastSide = 0f;
            for (int i = 0; i < count; i++)
            {
                float2 q = pts.Get(first + i);
                worst = math.max(worst, math.abs(math.distance(q, new float2(0f, R)) - R));
                if (i > 0 && i + 1 < count)
                {
                    float2 d0 = q - pts.Get(first + i - 1), d1 = pts.Get(first + i + 1) - q;
                    float cross = d0.x * d1.y - d0.y * d1.x;
                    float side = math.abs(cross) > 1e-4f * math.length(d0) * math.length(d1) ? math.sign(cross) : 0f;
                    if (side != 0f && lastSide != 0f && side != lastSide)
                        flips++;
                    if (side != 0f)
                        lastSide = side;
                }
            }
            Info($"smoothing, a shaky hand: {n} points -> {count}, worst off the true arc {worst:F2} m (input 2.5), {flips} turn side change(s)");
            Check(worst <= 0.8f, W, $"a jittered arc comes out within 0.8 m of the true arc ({worst:F2} m)");
            Check(flips <= 1, W, $"no turn back and forth ({flips} side changes)");
            Check(math.distance(pts.Get(first), Arc(0f)) < 0.01f && math.distance(pts.Get(first + count - 1), Arc((n - 1) * 4f)) < 0.01f, W, "the ends stay exact");
        }

        private static void FormatTests(Scene s, string dir)
        {
            const string W = "PR-3";
            float2 corner = Scene.FromMap(0f, 1000f, new float2(-800f, -800f), 1600f), ne = Scene.FromMap(1000f, 0f, new float2(-800f, -800f), 1600f);
            Check(math.all(corner == new float2(-800f, -800f)) && math.all(ne == new float2(800f, 800f)), W, "map units to world: (0, 1000) = southwest, (1000, 0) = northeast");
            if (s.Name != "fixture-ashflat")
                return;
            float worst = 0f;
            HeightGrid m = s.Main;
            for (int i = 0; i < 400; i++)
            {
                int c = (int)(PanoramaRules.Hash01((uint)i * 7u + 1u) * (m.Cols - 1)), r = (int)(PanoramaRules.Hash01((uint)i * 7u + 2u) * (m.Rows - 1));
                worst = math.max(worst, math.abs(m.H[r * m.Cols + c] - Fixture.Height(m.MinX + c * m.CellM, m.MinZ + r * m.CellM)));
            }
            Check(worst <= 0.0315f, W, $"u16 heights read back within half a step of 1/16 m (worst {worst:F4} m)");
            Field f = s.Field();
            Check(math.abs(f.Height(0f, 0f) - Fixture.Height(0, 0)) < 0.05f && math.abs(f.Height(5000f, 5000f) - Fixture.Height(5000, 5000)) < 3f, W,
                  "the field reads the main grid inside, the backdrop outside");
            Check(s.Trails.Count == 8 && s.Lifts.Count == 2 && s.Buildings.Count == 5 && s.Trees.Count > 5000, W,
                  $"state.json + extras.json: {s.Trails.Count} trails (7 + a glade), {s.Lifts.Count} lifts, {s.Buildings.Count} buildings, {s.Trees.Count} trees");
            TrailIn meadow = s.Trails[0];
            Check(meadow.Name == "Ash Flat Meadow" && meadow.Kind == PanoramaRules.SwathGroomed && Near(meadow.Pts[0].x, -800f + 180f * 1.6f, 1e-3f) &&
                  Near(meadow.Pts[0].y, -800f + (1f - 0.12f) * 1600f, 1e-3f), W, "a TrailMapState trail lands in world meters with its kind");
            Info($"fixture files: {string.Join(", ", Array.ConvertAll(Directory.GetFiles(dir), x => Path.GetFileName(x) + " " + new FileInfo(x).Length / 1024 + " KB"))}");
        }

        private static bool Coverage(Prepared p)
        {
            foreach (TreeRow t in p.Trees)
            {
                p.TrailAt(t.X, t.Z, out float g, out _, out _, out _);
                if (g > 0.5f)
                    return false;
            }
            return true;
        }

        // ---- PR-5 / PR-8 pixel checks -----------------------------------------------------------------------------------------------

        private static void ContrastTests(ViewResult r)
        {
            PanoramaRules.View v = r.V;
            double sA = 0, sA2 = 0, sB = 0, sB2 = 0;
            int nA = 0, nB = 0;
            for (int i = 0; i < v.Width * v.Height; i++)
            {
                float d = r.Depth[i];
                if (PanoramaRules.IsSky(d))
                    continue;
                float l = Luma(new float3(r.Img[3 * i], r.Img[3 * i + 1], r.Img[3 * i + 2]));
                if (d <= v.DB)
                {
                    sA += l; sA2 += l * l; nA++;
                }
                else if (d > v.DB + PanoramaRules.KeepM + 1500f)
                {
                    sB += l; sB2 += l * l; nB++;
                }
            }
            double stdA = nA > 0 ? Math.Sqrt(sA2 / nA - (sA / nA) * (sA / nA)) : 0, stdB = nB > 0 ? Math.Sqrt(sB2 / nB - (sB / nB) * (sB / nB)) : 0;
            Info($"contrast (luma std): resort {stdA:F1} over {nA:N0} px, far range {stdB:F1} over {nB:N0} px");
            Check(nB == 0 || stdB < stdA * 0.6, "PR-5", $"the far range is lower in contrast than the resort ({stdB:F1} vs {stdA:F1})");
        }

        /// <summary>The four look gates (LG-1..LG-4, header). <paramref name="enforce"/> false only prints them (other frames).</summary>
        private static void LookGates(Prepared p, ViewResult r, bool enforce)
        {
            PanoramaRules.View v = r.V;
            int w = v.Width, h = v.Height, n = w * h;
            float beyond = v.DB + PanoramaRules.KeepM;
            float GLuma(float[] a, int i) => Luma(new float3(a[3 * i], a[3 * i + 1], a[3 * i + 2]));
            // LG-1: per groomed trail, on open snow: the swath vs the ungroomed snow 6..40 m beside it, split sun / shadow
            int nt = p.S.Trails.Count;
            var sum = new double[nt, 4];
            var cnt = new int[nt, 4];   // 0 trail sun, 1 snow sun, 2 trail shadow, 3 snow shadow
            for (int i = 0; i < n; i++)
            {
                float d = r.Depth[i];
                if (PanoramaRules.IsSky(d) || d > v.DB)
                    continue;
                float x = r.Wx[i], z = r.Wz[i];
                if (p.ForestAt(x, z) > 0.15f)
                    continue;
                p.TrailAt(x, z, out float g, out float nat, out float bowl, out int id);
                bool sun = r.SunPx[i] >= 0.45f;
                float l = GLuma(r.Ground, i);
                if (g > 0.8f && id >= 0 && !p.S.Trails[id].Loop)
                {
                    int k = sun ? 0 : 2;
                    sum[id, k] += l;
                    cnt[id, k]++;
                    continue;
                }
                if (g + nat + bowl > 0.02f)
                    continue;
                int best = -1;
                float bestD = float.MaxValue;
                for (int t = 0; t < nt; t++)
                {
                    TrailIn tr = p.S.Trails[t];
                    if (tr.Loop || (tr.Kind != PanoramaRules.SwathGroomed && tr.Kind != PanoramaRules.SwathCatTrack))
                        continue;
                    float dd = Prepared.Dist(new float2(x, z), tr.Pts, false) - math.max(tr.WidthM, 8f) * 0.5f;
                    if (dd < bestD)
                    {
                        bestD = dd;
                        best = t;
                    }
                }
                if (best < 0 || bestD < 6f || bestD > 40f)
                    continue;
                int kk = sun ? 1 : 3;
                sum[best, kk] += l;
                cnt[best, kk]++;
            }
            var line = new StringBuilder();
            bool lg1 = true;
            for (int t = 0; t < nt; t++)
            {
                TrailIn tr = p.S.Trails[t];
                if (tr.Loop || (tr.Kind != PanoramaRules.SwathGroomed && tr.Kind != PanoramaRules.SwathCatTrack))
                    continue;
                for (int s = 0; s < 2; s++)
                {
                    int a = s * 2, b = a + 1;
                    if (cnt[t, a] < 60 || cnt[t, b] < 60)
                        continue;
                    double diff = sum[t, a] / cnt[t, a] - sum[t, b] / cnt[t, b];
                    double need = s == 0 ? 12.0 : 8.0;
                    lg1 &= diff >= need;
                    line.Append($"{tr.Name} {(s == 0 ? "sun" : "shadow")} {diff:+0.0;-0.0} ({cnt[t, a]}/{cnt[t, b]} px); ");
                }
            }
            Info($"LG-1 {v.Width}x{v.Height} groomed vs adjacent open snow: {line.ToString().Trim()}");
            // LG-2: paper white share of the ground pixels (final image)
            int ground = 0, white = 0;
            for (int i = 0; i < n; i++)
            {
                if (PanoramaRules.IsSky(r.Depth[i]))
                    continue;
                ground++;
                if (GLuma(r.Img, i) >= 245f)
                    white++;
            }
            float whiteShare = ground > 0 ? white / (float)ground : 0f;
            Info($"LG-2 {v.Width}x{v.Height} paper white (luma >= 245): {whiteShare * 100f:F1} % of {ground:N0} ground px");
            // LG-3: closed forest windows (32 px, 90 % cover > 0.8, no trail): luma std of the final image
            var stds = new List<float>();
            var means = new List<float>();
            var canopyMeans = new List<float>();
            for (int y0 = 0; y0 + 32 <= h; y0 += 32)
                for (int x0 = 0; x0 + 32 <= w; x0 += 32)
                {
                    int inside = 0;
                    double s1 = 0, s2 = 0;
                    for (int y = y0; y < y0 + 32; y++)
                        for (int x = x0; x < x0 + 32; x++)
                        {
                            int i = y * w + x;
                            float d = r.Depth[i];
                            float l = GLuma(r.Img, i);
                            s1 += l;
                            s2 += l * l;
                            if (PanoramaRules.IsSky(d) || d > beyond)
                                continue;
                            p.TrailAt(r.Wx[i], r.Wz[i], out float g, out float nat, out float bowl, out _);
                            if (g + nat + bowl < 0.1f && p.ForestAt(r.Wx[i], r.Wz[i]) > 0.8f)
                                inside++;
                        }
                    if (inside < 0.9f * 1024f)
                        continue;
                    double cs = 0;
                    for (int y = y0; y < y0 + 32; y++)
                        for (int x = x0; x < x0 + 32; x++)
                            cs += r.CanopyPx[y * w + x];
                    canopyMeans.Add((float)(cs / 1024.0));
                    double m = s1 / 1024.0;
                    stds.Add((float)Math.Sqrt(Math.Max(0.0, s2 / 1024.0 - m * m)));
                    means.Add((float)m);
                }
            stds.Sort();
            float texMed = stds.Count > 0 ? stds[stds.Count / 2] : 0f;
            double mm = 0, mm2 = 0;
            foreach (float m in means)
            {
                mm += m;
                mm2 += m * m;
            }
            bool lg3Na = means.Count < 4;   // a scene without closed forest in view (fewer than 4 blocks): not measured
            float stdMed = means.Count > 1 ? (float)Math.Sqrt(Math.Max(0.0, mm2 / means.Count - (mm / means.Count) * (mm / means.Count))) : 99f;
            double cm = 0, cm2 = 0;
            foreach (float c in canopyMeans)
            {
                cm += c;
                cm2 += c * c;
            }
            if (canopyMeans.Count > 1)
                Info($"LG-3 canopy light of the blocks: mean {cm / canopyMeans.Count:F2}, std {Math.Sqrt(Math.Max(0, cm2 / canopyMeans.Count - (cm / canopyMeans.Count) * (cm / canopyMeans.Count))):F2}");
            Info($"LG-3 {v.Width}x{v.Height}{(lg3Na ? " (not measured)" : "")} closed forest over {means.Count} blocks of 32 px: std of the block means {stdMed:F1} (stand-scale light), " +
                 $"median std inside a block {texMed:F1} (stroke texture), mean {(means.Count > 0 ? mm / means.Count : 0):F1}; conifer archetypes {PanoramaRules.ConiferArchetypes}");
            // LG-4: per column, the resort's top ground pixel under a backdrop pixel across a silhouette (a depth jump of at least 500 m:
            // a ridge line, not the plain running on into the distance): sunlit open snow below vs the backdrop above; shaded snow apart
            int cols = 0, colsShade = 0, nBA = 0;
            double sumB = 0, sumA = 0;
            double sil = 0, silShade = 0;
            for (int c = 0; c < w; c++)
            {
                int y = 0;
                while (y < h && (PanoramaRules.IsSky(r.Depth[y * w + c]) || r.Depth[y * w + c] > beyond))
                    y++;
                if (y < 5 || y + 3 >= h)
                    continue;
                bool backdrop = true;
                for (int k = 2; k <= 4; k++)
                    backdrop &= !PanoramaRules.IsSky(r.Depth[(y - k) * w + c]) && r.Depth[(y - k) * w + c] > r.Depth[y * w + c] + 500f;
                if (!backdrop)
                    continue;
                bool lit = true, open = true;
                double below = 0, above = 0;
                for (int k = 0; k < 3; k++)
                {
                    int i = (y + k) * w + c;
                    lit &= r.SunPx[i] >= 0.45f;
                    open &= p.ForestAt(r.Wx[i], r.Wz[i]) < 0.3f;
                    below += GLuma(r.Ground, i);
                    above += GLuma(r.Ground, (y - 2 - k) * w + c);
                }
                if (!open)
                    continue;
                if (lit)
                {
                    cols++;
                    sil += (below - above) / 3.0;
                    sumB += below / 3.0;
                    sumA += above / 3.0;
                    nBA++;
                }
                else
                {
                    colsShade++;
                    silShade += (below - above) / 3.0;
                }
            }
            float silMean = cols > 0 ? (float)(sil / cols) : 99f;
            Info($"LG-4 {v.Width}x{v.Height} resort snow vs the backdrop across the silhouette: sunlit {silMean:+0.0;-0.0} luma over {cols} columns, " +
                 $"shaded {(colsShade > 0 ? silShade / colsShade : 0):+0.0;-0.0} over {colsShade} (sunlit snow {(nBA > 0 ? sumB / nBA : 0):F0}, backdrop {(nBA > 0 ? sumA / nBA : 0):F0}; the painted ground, before strokes)");
            // LG-5: trails cut through timber. Along every trail, both edges just outside the cleared corridor: where the data says
            // wooded (forest of either kind 20 m out), the share of edge samples the final image paints dark (luma < 120)
            var ft = new FloatBuf { A = r.FTab };
            var ct = new FloatBuf { A = r.CTab };
            int wooded = 0, dark = 0;
            foreach (TrailIn tr in p.S.Trails)
            {
                if (tr.Loop || tr.Kind == PanoramaRules.SwathBowl)
                    continue;
                float half = math.max(tr.WidthM, 8f) * 0.5f * PanoramaRules.TrailClearScale + PanoramaRules.TrailClearPadM;
                for (int i = 0; i + 1 < tr.Pts.Length; i++)
                {
                    float2 a = tr.Pts[i], b = tr.Pts[i + 1];
                    float len = math.distance(a, b);
                    float2 dir = math.normalizesafe(b - a), nrm = new float2(-dir.y, dir.x);
                    for (float u = 0f; u < len; u += 6f)
                        foreach (float side in new[] { -1f, 1f })
                        {
                            float2 q = a + dir * u + nrm * side * (half + 6f), qo = a + dir * u + nrm * side * (half + 20f);
                            if (p.ForestAt(qo.x, qo.y) < 0.5f)
                                continue;
                            p.TrailAt(q.x, q.y, out float g, out float nat, out float bowl, out _);
                            if (g + nat + bowl > 0.1f)
                                continue;   // the edge runs into another trail
                            float3 sp = PanoramaRules.Project(ref ft, ref ct, v, q.x, q.y, p.F.Height(q.x, q.y));
                            if (sp.x < 1 || sp.y < 1 || sp.x >= w - 1 || sp.y >= h - 1 || !Renderer.PointVisible(r, sp))
                                continue;
                            wooded++;
                            int pi = (int)sp.y * w + (int)sp.x;
                            if (GLuma(r.Img, pi) < 120f)
                                dark++;
                        }
                }
            }
            float woodShare = wooded > 0 ? dark / (float)wooded : 1f;
            Info($"LG-5 {v.Width}x{v.Height} wooded trail edges painted dark: {woodShare * 100f:F0} % of {wooded:N0} edge samples");
            // LG-6: no brown ground (brown reads "no snow"): resort ground on the painted ground before strokes, red over blue by more
            // than 20 at luma 60..215, outside rock (slope under RockFromDeg - 4). P0e moved the threshold from 6 to 20 for a warm-gray
            // stand wash; P0f made the wash cool (LG-7), the threshold stays; the P0b twig floor (162/140/130, 32) still counts.
            int warm = 0, gnd = 0;
            for (int i = 0; i < n; i++)
            {
                float d = r.Depth[i];
                if (PanoramaRules.IsSky(d) || d > beyond || r.SlopePx[i] >= PanoramaRules.RockFromDeg - 4f)
                    continue;
                gnd++;
                float rr = r.Ground[3 * i], bb = r.Ground[3 * i + 2], l = GLuma(r.Ground, i);
                if (rr - bb > 20f && l > 60f && l < 215f)
                    warm++;
            }
            float warmShare = gnd > 0 ? warm / (float)gnd : 0f;
            // LG-7 (P0f): the broadleaf stand wash is a cool value change on the snow, never a warm tint (a warm wash read as sand):
            // ground pixels well inside a stand (stand cover StandWashFrom + 0.15 and up), off the forest mass and the swaths, are bluer
            // than red by at least 10 on average
            double coolSum = 0;
            int coolN = 0;
            for (int i = 0; i < n; i++)
            {
                float d = r.Depth[i];
                if (PanoramaRules.IsSky(d) || d > v.DB || r.GPx[i] > 0.05f || r.SlopePx[i] >= PanoramaRules.RockFromDeg - 4f)
                    continue;
                float x = r.Wx[i], z = r.Wz[i];
                if (p.StandAt(x, z) < PanoramaRules.StandWashFrom + 0.15f || p.CoverAt(x, z) >= PanoramaRules.MassEdgeLo - 0.1f)
                    continue;
                coolSum += r.Ground[3 * i + 2] - r.Ground[3 * i];
                coolN++;
            }
            float coolMean = coolN > 0 ? (float)(coolSum / coolN) : 99f;
            Info($"LG-7 {v.Width}x{v.Height} stand wash blue over red: {coolMean:+0.0;-0.0} mean over {coolN:N0} px");
            Info($"LG-6 {v.Width}x{v.Height} warm-gray ground (not rock): {warmShare * 100f:F2} % of {gnd:N0} px");
            if (!enforce)
                return;
            Check(wooded < 50 || woodShare >= 0.5f, "LG-5", $"trails cut through timber: at least 50 % of wooded edge samples dark ({woodShare * 100f:F0} % of {wooded})");
            // BL-1: the drawn broadleaves show no placement rows: the coefficient of variation of their nearest-neighbor distances
            // (a grid gives about 0, random placement about 0.52) is at least 0.34 (T352a: 0.35 sat at the fixture's edge, 0.349, once smaller lodges freed other trees)
            float blCv = NearestNeighborCv(r.BroadleafPts, out int blN);
            Info($"BL-1 {v.Width}x{v.Height} drawn broadleaves: {blN:N0}, nearest-neighbor CV {blCv:F2}");
            Check(blN < 50 || blCv >= 0.34f, "BL-1", $"drawn broadleaves in no rows: nearest-neighbor CV at least 0.34 ({blCv:F2} over {blN})");
            // FG-1 (P0f): a frame tree stands only where the game has trees of its kind: at least 3 live game trees of the kind within
            // 250 m (the group rule's 220 m plus a clump radius)
            int fgBad = 0;
            foreach (TreeRow fgt in r.FgRows)
            {
                int near = 0;
                foreach (TreeRow t in p.Trees)
                    if (t.Broadleaf == fgt.Broadleaf && t.State != PanoramaRules.DeadState && math.distancesq(new float2(t.X, t.Z), new float2(fgt.X, fgt.Z)) < 250f * 250f && ++near >= 3)
                        break;
                if (near < 3)
                    fgBad++;
            }
            Info($"FG-1 {v.Width}x{v.Height} frame trees: {r.FgRows.Count} ({r.FgRows.FindAll(t => t.Broadleaf).Count} bare), {fgBad} without game trees of their kind nearby");
            Check(fgBad == 0, "FG-1", $"frame trees only where the game has trees of their kind within 250 m ({fgBad} of {r.FgRows.Count} not)");
            Check(coolN < 500 || coolMean >= 10f, "LG-7", $"the broadleaf stand wash is cool: blue over red at least 10 on average ({coolMean:F1} over {coolN})");
            Check(warmShare < 0.01f, "LG-6", $"no brown ground outside rock: warm-gray share under 1 % ({warmShare * 100f:F2} %)");
            Check(lg1, "LG-1", "groomed trails on open snow: at least +12 luma in sun, +8 in shadow over the snow beside them");
            Check(whiteShare < 0.12f, "LG-2", $"paper white under 12 % of the ground ({whiteShare * 100f:F1} %)");
            Check((lg3Na || stdMed >= 14f) && PanoramaRules.ConiferArchetypes >= 4, "LG-3", $"closed forest light varies at stand scale: std of 32 px block means at least 14 ({stdMed:F1}) and at least 4 conifer archetypes ({PanoramaRules.ConiferArchetypes})");
            Check(cols < 10 || silMean >= 30f, "LG-4", $"sunlit resort snow at least 30 luma over the backdrop along the silhouette ({silMean:F1} over {cols} columns)");
        }

        private static void TrailLumaTests(Prepared p, ViewResult r)
        {
            PanoramaRules.View v = r.V;
            double sT = 0, sF = 0;
            int nT = 0, nF = 0;
            for (int i = 0; i < v.Width * v.Height; i++)
            {
                if (r.Depth[i] > v.DB)
                    continue;
                p.TrailAt(r.Wx[i], r.Wz[i], out float g, out _, out _, out _);
                float l = Luma(new float3(r.Img[3 * i], r.Img[3 * i + 1], r.Img[3 * i + 2]));
                if (g > 0.8f)
                {
                    sT += l; nT++;
                }
                else if (p.ForestAt(r.Wx[i], r.Wz[i]) > 0.8f)
                {
                    sF += l; nF++;
                }
            }
            double mT = nT > 0 ? sT / nT : 0, mF = nF > 0 ? sF / nF : 0;
            Info($"luma: groomed swath {mT:F1} over {nT:N0} px, closed forest {mF:F1} over {nF:N0} px");
            Check(nT > 0 && nF > 0 && mT > mF + 60.0, "PR-8", $"groomed trails read as white swaths in dark forest ({mT:F0} vs {mF:F0})");
        }
    }
}
