// T352f: two invented scenes for the back side and the label hierarchy (T352-DESIGN section 8, bridge slot checks 8 and 9), written by
// the fixture run next to fixture-ashflat (like fixture-lake) and painted with `--scene <out>/fixture-backbowl` / `fixture-large`.
// - fixture-backbowl: an east-west ridge, two lifts on each face whose tops meet on the crest. Their up directions cancel, so the 1.1 P1
//   azimuth rule (the lifts' summed direction) turned the view sideways. Every trail runs in its own couloir (GullyM deep): a view along
//   the ridge looks across the couloirs, a view down a face cannot see the other one, so one face is always the back side (the hidden set).
//   A plain soft ridge was not enough: the view from its end saw both faces whole (the far rows' pitch is 16-30 deg).
//   Its main grid is the box plus 900 m (the game's PanoramaSystem.MarginM) and its trees cover the main grid, as the game reads them.
//   T352f fix round (M10): the trees covered only the box plus 300 m, and the inset's view showed the forest stopping on a straight line
//   (a vertical wall); the painting now thins the forest over PanoramaRules.TreeEdgeFadeM before the main grid's edge.
// - fixture-large: a 5.2 km wide range of four peaks, seven lifts and 42 trails (six per lift, fanning down to the valley): the label
//   hierarchy's load test (drop counts, export time, peak memory).
// Both use the scene format of Fixture.cs (heights.json + u16 grids, state.json in map units, extras.json, trees.csv). Pure inventions:
// no game capture behind them (the report says so).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace PanoramaBatch
{
    internal static class BackFixtures
    {
        public const string BowlName = "fixture-backbowl", LargeName = "fixture-large", HillName = "fixture-hill", FlatName = "fixture-flat";

        private sealed class Spec
        {
            public string Title;
            public float BoxMin, BoxSize;
            public Func<double, double, float> Height;
            public float MainHalf, MainCell, BackHalf, BackCell, TreeStep, TreeLine;
            public readonly List<(string name, int band, int kind, float w, float2[] pts)> Trails = new List<(string, int, int, float, float2[])>();
            public readonly List<(string name, string type, float2 b, float2 t)> Lifts = new List<(string, string, float2, float2)>();
            public readonly List<(string name, string kind, float2 p, float w, float d, float h)> Buildings = new List<(string, string, float2, float, float, float)>();
            public readonly List<(float w, string kind, string name, float2[] pts)> Roads = new List<(float, string, string, float2[])>();
        }

        private static double Smooth(double e0, double e1, double x)
        {
            double t = Math.Max(0.0, Math.Min(1.0, (x - e0) / (e1 - e0)));
            return t * t * (3.0 - 2.0 * t);
        }

        /// <summary>The backdrop ring of Fixture.Height (ranges 2-8 km out), around <paramref name="c"/> from <paramref name="r0"/> out.</summary>
        private static double Ring(double x, double z, double r0)
        {
            double r = Math.Sqrt(x * x + z * z);
            double ring = Smooth(r0, r0 + 2400.0, r);
            if (ring <= 0.0)
                return 0.0;
            double n = 0, amp = 1, f = 1;
            for (int o = 0; o < 4; o++)
            {
                double q = PanoramaRules.Noise((float)(x / 1500.0 * f + 11.0 * o), (float)(z / 1500.0 * f + 3.0 * o), 77u);
                n += amp * (1.0 - Math.Abs(q * 2.0 - 1.0));
                amp *= 0.5;
                f *= 2.03;
            }
            return ring * (180.0 + 900.0 * Math.Pow(n / 1.875, 1.6));
        }

        // ---- the back bowl --------------------------------------------------------------------------------------------------------------

        /// <summary>The bowl's trail lines (map meters): four on the south face (z &lt; 0), four on the north face, each in its own couloir.</summary>
        private static readonly float2[][] BowlLines =
        {
            new[] { new float2(-120f, -90f), new float2(-260f, -420f), new float2(-360f, -760f), new float2(-330f, -1010f) },
            new[] { new float2(-40f, -100f), new float2(40f, -420f), new float2(-60f, -760f), new float2(-200f, -1030f) },
            new[] { new float2(260f, -100f), new float2(400f, -420f), new float2(420f, -720f), new float2(360f, -960f) },
            new[] { new float2(240f, -460f), new float2(150f, -720f), new float2(260f, -1000f) },
            new[] { new float2(-110f, 90f), new float2(-240f, 420f), new float2(-380f, 720f), new float2(-340f, 990f) },
            new[] { new float2(-20f, 100f), new float2(60f, 420f), new float2(-40f, 760f), new float2(-220f, 1010f) },
            new[] { new float2(190f, 90f), new float2(330f, 400f), new float2(440f, 700f), new float2(360f, 970f) },
            new[] { new float2(250f, 440f), new float2(160f, 720f), new float2(250f, 990f) },
        };

        /// <summary>How deep the couloirs cut (m) and their half-width scale (m, a Gaussian).</summary>
        private const double GullyM = 85.0, GullyW = 50.0;

        /// <summary>The ridge along z = 0 (crest about 640 m), both faces falling to valleys at about 60 m, every trail in a couloir GullyM
        /// deep. A view along the ridge looks across the couloirs and their walls hide the floors; a view down one face looks along its
        /// couloirs and the crest hides the other face: no view shows both faces, so one is always the back side.</summary>
        public static float BowlHeight(double x, double z)
        {
            double crest = 580.0 * Math.Exp(-Math.Pow(z / 560.0, 2.0)) * (1.0 + 0.08 * Math.Sin(x / 260.0)) * Smooth(2000.0, 1100.0, Math.Abs(x));
            double cut = 0.0;
            foreach (float2[] line in BowlLines)
            {
                double along = 0.0;
                for (int i = 0; i + 1 < line.Length; i++)
                {
                    double ax = line[i].x, az = line[i].y, dx = line[i + 1].x - ax, dz = line[i + 1].y - az;
                    double len = Math.Sqrt(dx * dx + dz * dz);
                    double t = Math.Max(0.0, Math.Min(1.0, ((x - ax) * dx + (z - az) * dz) / (len * len)));
                    double ex = x - ax - t * dx, ez = z - az - t * dz;
                    double depth = GullyM * Smooth(0.0, 220.0, along + t * len) * Math.Exp(-(ex * ex + ez * ez) / (GullyW * GullyW));
                    cut = Math.Max(cut, depth);
                    along += len;
                }
            }
            crest = Math.Max(0.0, crest - cut * Smooth(30.0, 160.0, crest));
            double floor = 60.0 + 25.0 * Math.Sin(x / 900.0);
            double bumps = 8.0 * (PanoramaRules.Noise((float)(x / 140.0), (float)(z / 140.0), 5u) - 0.5);
            return (float)(floor + crest + bumps + Ring(x, z, 2600.0));
        }

        private static Spec Bowl()
        {
            var s = new Spec { Title = "Twin Ridge", BoxMin = -1200f, BoxSize = 2400f, Height = BowlHeight, MainHalf = 2100f, MainCell = 4f, BackHalf = 8000f, BackCell = 32f, TreeStep = 9f, TreeLine = 0.72f };
            // the front face (south, z < 0) and the back face (north): each lift's top on the crest, the two tops of a pair 120 m apart
            s.Lifts.Add(("South Express", "detachable", new float2(-300f, -1000f), new float2(-80f, -60f)));
            s.Lifts.Add(("Ridge Quad", "fixedGrip", new float2(340f, -940f), new float2(150f, -60f)));
            s.Lifts.Add(("Bowl Chair", "fixedGrip", new float2(-320f, 980f), new float2(-80f, 60f)));
            s.Lifts.Add(("North Face Lift", "detachable", new float2(330f, 960f), new float2(150f, 60f)));
            s.Trails.Add(("Sunny Side", 1, 1, 40f, BowlLines[0]));
            s.Trails.Add(("Front Runner", 2, 1, 30f, BowlLines[1]));
            s.Trails.Add(("Crest Cruiser", 2, 1, 30f, BowlLines[2]));
            s.Trails.Add(("Lower Meadow", 1, 1, 40f, BowlLines[3]));
            s.Trails.Add(("Back Bowl Chute", 3, 2, 30f, BowlLines[4]));
            s.Trails.Add(("Powder Glades", 2, 2, 35f, BowlLines[5]));
            s.Trails.Add(("North Couloir", 4, 2, 25f, BowlLines[6]));
            s.Trails.Add(("Hidden Valley", 2, 1, 30f, BowlLines[7]));
            s.Buildings.Add(("Twin Ridge Lodge", "lodge", new float2(20f, -1090f), 44f, 20f, 10f));
            s.Buildings.Add(("North Hut", "lodge", new float2(-20f, 1080f), 26f, 14f, 8f));
            s.Roads.Add((18f, "major", "South Valley Road", new[] { new float2(-1500f, -1180f), new float2(-500f, -1150f), new float2(400f, -1160f), new float2(1500f, -1190f) }));
            s.Roads.Add((12f, "small", "Lodge Lane", new[] { new float2(-100f, -1153f), new float2(10f, -1110f) }));
            return s;
        }

        // ---- the large area -------------------------------------------------------------------------------------------------------------

        private static readonly float[] PeakX = { -1900f, -650f, 650f, 1900f }, PeakH = { 980f, 1240f, 1120f, 1010f };

        /// <summary>Four peaks on an east-west range at z = 700, its south slope down to a valley at z = -2300 (about 80 m), a steep north side.</summary>
        public static float LargeHeight(double x, double z)
        {
            double top = 0;
            for (int i = 0; i < PeakX.Length; i++)
                top = Math.Max(top, PeakH[i] * Math.Exp(-Math.Pow((x - PeakX[i]) / 760.0, 2.0)));
            top = Math.Max(top, 640.0 * Smooth(3400.0, 2200.0, Math.Abs(x)));
            double fall = z < 700.0 ? Math.Pow(Smooth(-2400.0, 700.0, z), 1.35) : Smooth(1900.0, 700.0, z);
            double bumps = 14.0 * (PanoramaRules.Noise((float)(x / 220.0), (float)(z / 220.0), 6u) - 0.5)
                           + 30.0 * (PanoramaRules.Noise((float)(x / 700.0), (float)(z / 700.0), 7u) - 0.5);
            return (float)(80.0 + top * fall + bumps + 0.45 * Ring(x, z, 4200.0));   // a low backdrop: the range fills the frame, so a tall one leaves no sky corner (PT-cart)
        }

        private static readonly string[] LargeNames =
        {
            "Falcon Plunge", "Larch Run", "Upper Ermine", "Silver Fox", "Cornice Way", "Bobcat Bend", "Granite Glades", "Kestrel", "Long Meadow",
            "Avalanche Alley", "Shadow Chute", "Timberline", "Juniper", "Snow Owl", "Lynx Ridge", "Morning Star", "Rockfall", "Pine Hollow",
            "Wolverine", "Spruce Trail", "High Traverse", "Moonlight", "Elk Park", "Saddle Run", "Ptarmigan", "The Wall", "Cedar Lane",
            "Glacier Road", "Wildcat", "Aspen Way", "Thunderbolt", "Marmot", "Summit Bowl", "Lower Ermine", "Raven", "Windy Point",
            "Black Diamond", "Bluebird", "Hare Run", "Last Chance", "Big Horn", "Cascade",
        };

        private static Spec Large()
        {
            var s = new Spec { Title = "Four Peaks", BoxMin = -2600f, BoxSize = 5200f, Height = LargeHeight, MainHalf = 3400f, MainCell = 8f, BackHalf = 9000f, BackCell = 36f, TreeStep = 16f, TreeLine = 0.70f };
            float[] liftX = { -2200f, -1500f, -800f, 0f, 700f, 1400f, 2150f };
            int n = 0;
            for (int l = 0; l < liftX.Length; l++)
            {
                float bx = liftX[l], tx = liftX[l] * 0.92f + (l % 2 == 0 ? 60f : -60f);
                float2 b = new float2(bx, -1950f), t = new float2(tx, 250f + 80f * (l % 3));
                s.Lifts.Add(($"Lift {(char)('A' + l)}", l % 2 == 0 ? "detachable" : "fixedGrip", b, t));
                for (int k = 0; k < 6; k++)
                {
                    float side = (k - 2.5f) / 2.5f;   // -1 .. 1: the fan from west to east
                    float2 a = t + new float2(side * 140f, -60f - 30f * math.abs(side));
                    float len = 1.0f - 0.12f * (k % 3);   // some trails end above the valley (shorter: the hierarchy's small ones)
                    var pts = new List<float2> { a };
                    for (int j = 1; j <= 4; j++)
                    {
                        float f = j / 4f * len;
                        float lateral = side * (220f + 180f * math.sin(f * 3.1f)) + 40f * math.sin(j * 1.7f + k);
                        pts.Add(new float2(math.lerp(a.x, bx, f) + lateral * (1f - f * 0.6f), math.lerp(a.y, -1900f, f)));
                    }
                    int band = 1 + (k + l) % 4;
                    s.Trails.Add((LargeNames[n % LargeNames.Length], band, band >= 3 ? 2 : 1, band >= 3 ? 25f : 35f, pts.ToArray()));
                    n++;
                }
            }
            s.Buildings.Add(("Four Peaks Lodge", "lodge", new float2(0f, -2080f), 50f, 22f, 11f));
            s.Buildings.Add(("East Base Lodge", "lodge", new float2(1400f, -2070f), 30f, 16f, 9f));
            s.Roads.Add((18f, "major", "Range Road", new[] { new float2(-3300f, -2250f), new float2(-1000f, -2190f), new float2(1000f, -2200f), new float2(3300f, -2260f) }));
            return s;
        }

        /// <summary>A hill of 40 m on a plain: the smallest ski area, without a mountain behind it.</summary>
        private static Spec Hill()
        {
            var s = new Spec { Title = "Mill Hill", BoxMin = -400f, BoxSize = 800f, Height = (x, z) => 100f + 40f * (float)Math.Exp(-(x * x + z * z) / (2.0 * 170.0 * 170.0)), MainHalf = 1300f, MainCell = 8f, BackHalf = 7200f, BackCell = 36f, TreeStep = 24f, TreeLine = 0.9f };
            s.Lifts.Add(("Rope Hill", "tbar", new float2(-30f, -330f), new float2(0f, -10f)));
            s.Trails.Add(("Easy Way", 1, 1, 30f, new[] { new float2(20f, -15f), new float2(110f, -120f), new float2(90f, -240f), new float2(10f, -330f) }));
            s.Trails.Add(("Straight", 2, 1, 25f, new[] { new float2(-20f, -15f), new float2(-90f, -160f), new float2(-60f, -330f) }));
            s.Buildings.Add(("Hill Lodge", "lodge", new float2(20f, -365f), 24f, 14f, 8f));
            return s;
        }

        /// <summary>A plain with a bank of 10 m: the flattest ski area a player can build a lift in.</summary>
        private static Spec Flat()
        {
            var s = new Spec { Title = "Plain View", BoxMin = -400f, BoxSize = 800f, Height = (x, z) => 100f + 10f / (1f + (float)Math.Exp(-z / 45.0)) + 0.6f * (float)Math.Sin(x / 90.0), MainHalf = 1300f, MainCell = 8f, BackHalf = 7200f, BackCell = 36f, TreeStep = 24f, TreeLine = 0.9f };
            s.Lifts.Add(("Tow", "tbar", new float2(-10f, -170f), new float2(10f, 170f)));
            s.Trails.Add(("Easy Way", 1, 1, 30f, new[] { new float2(30f, 165f), new float2(100f, 40f), new float2(80f, -90f), new float2(10f, -170f) }));
            s.Buildings.Add(("Plain Lodge", "lodge", new float2(40f, -205f), 24f, 14f, 8f));
            return s;
        }

        // ---- writing --------------------------------------------------------------------------------------------------------------------

        /// <summary>Writes the scenes into <paramref name="outDir"/> (fixture-backbowl, fixture-large, fixture-hill, fixture-flat).</summary>
        public static void WriteAll(string outDir)
        {
            Write(Path.Combine(outDir, BowlName), Bowl());
            Write(Path.Combine(outDir, LargeName), Large());
            Write(Path.Combine(outDir, HillName), Hill());
            Write(Path.Combine(outDir, FlatName), Flat());
        }

        private static float2 ToMap(float2 p, Spec s) =>
            new float2((p.x - s.BoxMin) / s.BoxSize * TrailMapRules.MapUnits, (1f - (p.y - s.BoxMin) / s.BoxSize) * TrailMapRules.MapUnits);

        private static void Write(string dir, Spec s)
        {
            Directory.CreateDirectory(dir);
            const float scale = 0.0625f, offset = -50f;
            HeightGrid main = Grid(s, -s.MainHalf, s.MainCell), back = Grid(s, -s.BackHalf, s.BackCell);
            using (var ms = new MemoryStream())
            {
                using (var j = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
                {
                    j.WriteStartObject();
                    j.WriteString("format", "msr-heights-1");
                    j.WritePropertyName("main");
                    Scene.WriteGrid(dir, "heights-main.u16", main, offset, scale, j);
                    j.WritePropertyName("backdrop");
                    Scene.WriteGrid(dir, "heights-backdrop.u16", back, offset, scale, j);
                    j.WriteEndObject();
                }
                File.WriteAllBytes(Path.Combine(dir, "heights.json"), ms.ToArray());
            }
            using (var ms = new MemoryStream())
            {
                using (var j = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
                {
                    j.WriteStartObject();
                    j.WriteBoolean("open", true);
                    j.WriteBoolean("ready", true);
                    j.WriteNumber("minX", s.BoxMin);
                    j.WriteNumber("minZ", s.BoxMin);
                    j.WriteNumber("sizeM", s.BoxSize);
                    j.WriteStartArray("trails");
                    foreach (var t in s.Trails)
                    {
                        j.WriteStartObject();
                        j.WriteString("name", t.name);
                        j.WriteNumber("band", t.band);
                        j.WriteNumber("trailKind", t.kind);
                        j.WriteBoolean("loop", false);
                        j.WriteNumber("widthM", t.w);
                        j.WriteStartArray("pts");
                        foreach (float2 p in t.pts)
                        {
                            float2 m = ToMap(p, s);
                            j.WriteNumberValue(m.x);
                            j.WriteNumberValue(m.y);
                        }
                        j.WriteEndArray();
                        j.WriteEndObject();
                    }
                    j.WriteEndArray();
                    j.WriteStartArray("lifts");
                    foreach (var l in s.Lifts)
                    {
                        float2 b = ToMap(l.b, s), t = ToMap(l.t, s);
                        j.WriteStartObject();
                        j.WriteString("name", l.name);
                        j.WriteNumber("x0", b.x);
                        j.WriteNumber("y0", b.y);
                        j.WriteNumber("x1", t.x);
                        j.WriteNumber("y1", t.y);
                        j.WriteEndObject();
                    }
                    j.WriteEndArray();
                    j.WriteEndObject();
                }
                File.WriteAllBytes(Path.Combine(dir, "state.json"), ms.ToArray());
            }
            using (var ms = new MemoryStream())
            {
                using (var j = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
                {
                    j.WriteStartObject();
                    j.WriteString("title", s.Title);
                    j.WriteStartArray("buildings");
                    foreach (var b in s.Buildings)
                    {
                        j.WriteStartObject();
                        j.WriteString("name", b.name);
                        j.WriteString("kind", b.kind);
                        j.WriteNumber("x", b.p.x);
                        j.WriteNumber("z", b.p.y);
                        j.WriteNumber("w", b.w);
                        j.WriteNumber("d", b.d);
                        j.WriteNumber("h", b.h);
                        j.WriteNumber("angleDeg", 0);
                        j.WriteEndObject();
                    }
                    j.WriteEndArray();
                    j.WriteStartArray("roads");
                    foreach (var rd in s.Roads)
                    {
                        j.WriteStartObject();
                        j.WriteNumber("widthM", rd.w);
                        j.WriteBoolean("highway", rd.kind == "highway");
                        j.WriteString("kind", rd.kind);
                        j.WriteString("name", rd.name);
                        j.WriteStartArray("pts");
                        foreach (float2 p in rd.pts)
                        {
                            j.WriteNumberValue(p.x);
                            j.WriteNumberValue(p.y);
                        }
                        j.WriteEndArray();
                        j.WriteEndObject();
                    }
                    j.WriteEndArray();
                    j.WriteStartArray("lifts");
                    foreach (var l in s.Lifts)
                    {
                        j.WriteStartObject();
                        j.WriteString("name", l.name);
                        j.WriteString("type", l.type);
                        j.WriteEndObject();
                    }
                    j.WriteEndArray();
                    j.WriteStartArray("places");
                    foreach (var b in s.Buildings)
                    {
                        j.WriteStartObject();
                        j.WriteNumber("kind", PanoramaPlaces.KindResort);
                        j.WriteNumber("x", b.p.x);
                        j.WriteNumber("z", b.p.y);
                        j.WriteNumber("facts", PanoramaPlaces.FactFood | (b.w > 40f ? PanoramaPlaces.FactTickets : 0));
                        j.WriteNumber("spaces", 0);
                        j.WriteNumber("heightM", b.h);
                        j.WriteEndObject();
                    }
                    j.WriteEndArray();
                    j.WriteNumber("capacityPerHour", 1800 * s.Lifts.Count);
                    j.WriteNumber("snowmakingPct", 40);
                    j.WriteEndObject();
                }
                File.WriteAllBytes(Path.Combine(dir, "extras.json"), ms.ToArray());
            }
            WriteTrees(dir, s);
        }

        private static HeightGrid Grid(Spec s, float min, float cell)
        {
            int n = (int)math.round(-2f * min / cell) + 1;
            var g = new HeightGrid { MinX = min, MinZ = min, CellM = cell, Cols = n, Rows = n, H = new float[n * n] };
            System.Threading.Tasks.Parallel.For(0, n, r =>
            {
                for (int c = 0; c < n; c++)
                    g.H[r * n + c] = s.Height(min + c * cell, min + r * cell);
            });
            return g;
        }

        private static float SegDist(float2 p, float2[] pts)
        {
            float best = float.MaxValue;
            for (int i = 0; i + 1 < pts.Length; i++)
                best = math.min(best, TrailMapRules.DistanceToSegment(p, pts[i], pts[i + 1]));
            return best;
        }

        /// <summary>A forest like Fixture.WriteTrees, simpler: stands below a ragged tree line (a share of the scene's relief), every trail,
        /// lift line and building cut out.</summary>
        private static void WriteTrees(string dir, Spec s)
        {
            var cuts = new List<(float2[] pts, float half)>();
            foreach (var t in s.Trails)
                cuts.Add((t.pts, t.w * 0.5f + 4f));
            foreach (var l in s.Lifts)
                cuts.Add((new[] { l.b, l.t }, 10f));
            foreach (var b in s.Buildings)
                cuts.Add((new[] { b.p, b.p }, math.max(b.w, b.d) + 40f));
            float lo = float.MaxValue, hi = float.MinValue;
            for (float z = s.BoxMin; z <= s.BoxMin + s.BoxSize; z += 100f)
                for (float x = s.BoxMin; x <= s.BoxMin + s.BoxSize; x += 100f)
                {
                    float h = s.Height(x, z);
                    lo = math.min(lo, h);
                    hi = math.max(hi, h);
                }
            var sb = new StringBuilder("x,z,y,crownW,height,state,kind\n");
            float step = s.TreeStep, ext = s.MainHalf;   // T352f fix round (M10): over the main grid, as the game reads them (the box plus MarginM)
            int site = 0;
            for (float z = -ext; z < ext; z += step)
                for (float x = -ext; x < ext; x += step)
                {
                    site++;
                    uint us = (uint)site;
                    float jx = x + (PanoramaRules.Hash01(us * 3u + 1u) - 0.5f) * step, jz = z + (PanoramaRules.Hash01(us * 3u + 2u) - 0.5f) * step;
                    float h = s.Height(jx, jz);
                    float share = math.saturate((h - lo) / math.max(hi - lo, 1f));
                    float line = s.TreeLine + 0.18f * (PanoramaRules.Noise(jx / 160f, jz / 160f, 5u) - 0.5f);
                    float stand = math.smoothstep(0.30f, 0.42f, PanoramaRules.Noise(jx / 130f + 7f, jz / 130f, 9u) * 0.75f + PanoramaRules.Noise(jx / 40f, jz / 40f, 10u) * 0.25f);
                    float below = 1f - math.smoothstep(line - 0.06f, line + 0.02f, share);
                    float perHa = stand * below * 130f + (1f - below) * 4f;
                    if (PanoramaRules.Hash01(us * 3u + 3u) >= perHa * step * step / 10000f)
                        continue;
                    float2 p = new float2(jx, jz);
                    float rag = (PanoramaRules.Noise(jx / 18f, jz / 18f, 21u) - 0.5f) * 7f;
                    bool cut = false;
                    foreach (var c in cuts)
                        if (SegDist(p, c.pts) < c.half + rag)
                        {
                            cut = true;
                            break;
                        }
                    if (cut)
                        continue;
                    float tall = math.lerp(20f, 11f, share) * (0.78f + 0.44f * PanoramaRules.Hash01(us * 13u));
                    sb.Append(jx.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                      .Append(jz.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                      .Append(h.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                      .Append((tall * 0.48f).ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                      .Append(tall.ToString("F2", CultureInfo.InvariantCulture)).Append(",2,c\n");
                }
            File.WriteAllText(Path.Combine(dir, "trees.csv"), sb.ToString());
        }
    }
}
