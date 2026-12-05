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
// - PR-9 the committed picture: tests/PanoramaBatch/data/ashflat-auto-384.png is the current rules' auto view of the fixture at 384 x 384
//        (the TB-M9 pattern): a rule or constant change without a new picture fails; rerun with --write-ref (from the repo root).
// Run from the repo root:
//   dotnet run --project tests/PanoramaBatch/PanoramaBatch.csproj -c Release -- --out <dir> [--full] [--iter N] [--scene <dir>] [--no-labels]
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
            Directory.CreateDirectory(outDir);

            ViewTests();
            PaletteTests();
            if (sceneDir == null)
            {
                sceneDir = Path.Combine(outDir, "fixture-ashflat");
                Fixture.Write(sceneDir);
            }
            Scene scene = Scene.Load(sceneDir);
            FormatTests(scene, sceneDir);
            Prepared prep = Prepared.Of(scene);
            s_Prep = prep;
            Info($"scene {scene.Name}: {scene.Trees.Count} trees read ({scene.TreesSkipped} skipped), {prep.Trees.Count} kept after trail / lift cuts " +
                 $"({prep.TreesSuppressed} suppressed), {scene.Trails.Count} trails, {scene.Lifts.Count} lifts, {scene.Buildings.Count} buildings; " +
                 $"resort heights {prep.HLo:F0}..{prep.HHi:F0} m");
            Check(Coverage(prep), "PR-8", "no kept tree stands inside a groomed swath");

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
                 $"light {a2.MsLight:F0}, shade {a2.MsShade:F0}, strokes {a2.MsStrokes:F0}, lifts {a2.MsLifts:F0}); {a2.Samples:N0} march samples, {a2.TreesDrawn:N0} trees drawn");
            Check(a2.MsTotal < 3000.0, "PR-7", $"1024 x 1024 under 3 s managed ({a2.MsTotal:F0} ms warm)");
            Check(a1.VisibleShare >= 0.9f, "PR-5", $"at least 90 % of the trail length visible ({a1.VisibleShare * 100f:F1} %)");
            Check(a1.HiddenLiftEnds == a1.LiftFlags.Count, "PR-5", "every hidden lift end is flagged");
            Check(a1.BackdropShare <= 0.25f && a1.BackdropShare90 <= 0.30f, "PR-5", $"the far range at most 25 % of the frame height (median column {a1.BackdropShare * 100f:F1} %, 90th pct {a1.BackdropShare90 * 100f:F1} %)");
            ContrastTests(a1);
            TrailLumaTests(prep, a1);

            Write(prep, a1, outDir, "pano-ashflat-auto-1024", labels);
            if (scene.Name == "fixture-ashflat")
                ReferencePicture(prep, az, Array.IndexOf(args, "--write-ref") >= 0);
            if (iter != null)
            {
                string d = Path.Combine(outDir, "iter-" + iter);
                Directory.CreateDirectory(d);
                Write(prep, a1, d, "after-auto-1024", labels);
            }
            if (full)
            {
                foreach (float dAz in new[] { -45f, 45f })
                {
                    ViewResult rr = Renderer.Render(prep, (az + dAz + 360f) % 360f, 1024, 1024);
                    Report($"rotated {dAz:+0;-0} (az {rr.V.AzDeg:F0}) 1024", rr);
                    Write(prep, rr, outDir, $"pano-ashflat-rot{dAz:+0;-0}-1024", labels);
                }
                ViewResult poster = Renderer.Render(prep, az, 2048, 1434);
                Report("auto poster 2048 x 1434", poster);
                Info($"timing 2048 x 1434: {poster.MsTotal:F0} ms (light {poster.MsLight:F0}, shade {poster.MsShade:F0}, strokes {poster.MsStrokes:F0})");
                Write(prep, poster, outDir, "pano-ashflat-poster-2048", labels);
                ViewResult land = Renderer.Render(prep, az, 1434, 1024);
                Report("auto landscape 1434 x 1024", land);
                Write(prep, land, outDir, "pano-ashflat-landscape-1434", labels);
                // the close-up: trails through forest, 1:1 pixels of the 2048 render around the densest trail-and-forest area
                byte[] prgb = Renderer.ToRgb(poster.Img);
                int2 c = CloseupCenter(prep, poster);
                int cw = 900, ch = 600;
                int x0 = math.clamp(c.x - cw / 2, 0, poster.V.Width - cw), y0 = math.clamp(c.y - ch / 2, 0, poster.V.Height - ch);
                File.WriteAllBytes(Path.Combine(outDir, "pano-ashflat-closeup-trails-forest.png"), Png.EncodeRgb(Png.Crop(prgb, poster.V.Width, x0, y0, cw, ch), cw, ch));
                Info($"close-up: 900 x 600 at ({x0}, {y0}) of the 2048 poster");
            }
            File.WriteAllText(Path.Combine(outDir, "stats.txt"), s_Stats.ToString());
            Console.WriteLine($"SUMMARY PanoramaBatch: {s_Checks} checks, {s_Failures} failure(s)");
            Environment.ExitCode = s_Failures;
            return s_Failures;
        }

        private const string RefPath = "tests/PanoramaBatch/data/ashflat-auto-384.png";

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
                            else if (p.CoverAt(r.Wx[i], r.Wz[i]) > 0.6f)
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
            Check(Luma(PanoramaRules.SnowColor(PanoramaRules.ToneFlat, 0.5f)) > 200f, W, "flat lit snow reads near white");
            float3 sun = PanoramaRules.SunDir(0f);
            Check(sun.x < 0f && sun.y > 0.4f, W, $"looking north the sun stands to the left (west) and {PanoramaRules.SunAltDeg} deg up");
            var tf = new FlatField();
            float4 flat = PanoramaRules.LightCell(ref tf, 0f, 0f, 6f, sun);
            Check(Near(flat.x, PanoramaRules.ToneFlat, 1e-4f) && Near(flat.y, 1f, 1e-4f) && flat.z < 0.01f, W, $"flat open ground: tone {flat.x:F3}, open {flat.y:F3}, slope {flat.z:F2}");
        }

        private struct FlatField : PanoramaRules.IHeightField
        {
            public float Height(float x, float z) => 0f;
        }

        // ---- PR-3 -----------------------------------------------------------------------------------------------------------------------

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
            Check(meadow.Name == "Ash Flat Meadow" && meadow.Kind == PanoramaRules.KindGroomed && Near(meadow.Pts[0].x, -800f + 180f * 1.6f, 1e-3f) &&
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
                else if (p.CoverAt(r.Wx[i], r.Wz[i]) > 0.8f)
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
