// The avalanche paths of a whole map (AvalancheZoneRules) on the real terrain of two cities (data/avalanche-map-terrain.bin.gz: a 7 km square
// of each at the scan's 14 m) and on made slopes.
//   AV-M1 both cities: every path starts on a start cell, runs down the fall line, and its size is the one its length and drop allow;
//   AV-M2 the path is SlidePathRules.Path, the code of a trail's slide; AV-M3 the paths cover the start cells and lie beside each other;
//   AV-M4 plains, gentle slopes, cut banks, water and the map's edge; AV-M5 what stands in a path; AV-M6 the colors; AV-M7 the time;
//   AV-M8 the option in the source.
// TB_AVMAP_DIR=<dir with corwen.f32 and tappan.f32, 1024 x 1024 floats>: scans the whole maps and writes the paths for the pictures.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private struct HostGrid : IZoneGrid
        {
            public float[] H;
            public byte[] F;
            public int[] O;
            public List<AvalancheZone> Zones;
            public List<float3> Points;

            public static HostGrid Make(Func<int, int, float> h)
            {
                const int n = AvalancheZoneRules.Cells;
                var g = new HostGrid { H = new float[n * n], F = new byte[n * n], O = new int[n * n], Zones = new List<AvalancheZone>(), Points = new List<float3>() };
                for (int z = 0; z < n; z++)
                    for (int x = 0; x < n; x++)
                        g.H[z * n + x] = h(x, z);
                return g;
            }

            public float Height(int c) => H[c];
            public byte Flags(int c) => F[c];
            public void SetFlags(int c, byte f) => F[c] = f;
            public int Order(int i) => O[i];
            public void SetOrder(int i, int c) => O[i] = c;
            public void AddZone(in AvalancheZone z) => Zones.Add(z);
            public void AddPoint(float3 p) => Points.Add(p);

            public float At(float2 p)
            {
                const int n = AvalancheZoneRules.Cells;
                float2 f = math.clamp((p - AvalancheZoneRules.FirstM) / AvalancheZoneRules.CellM, 0f, n - 1.001f);
                int2 c = (int2)f;
                f -= c;
                int i = c.y * n + c.x;
                return math.lerp(math.lerp(H[i], H[i + 1], f.x), math.lerp(H[i + n], H[i + n + 1], f.x), f.y);
            }

            /// <summary>There is water within a cell or two of the point.</summary>
            public bool EndsWet(float2 p)
            {
                int2 c = (int2)math.round((p - AvalancheZoneRules.FirstM) / AvalancheZoneRules.CellM);
                for (int z = -2; z <= 2; z++)
                    for (int x = -2; x <= 2; x++)
                    {
                        int2 q = math.clamp(c + new int2(x, z), 0, AvalancheZoneRules.Cells - 1);
                        if ((F[q.y * AvalancheZoneRules.Cells + q.x] & AvalancheZoneRules.Wet) != 0)
                            return true;
                    }
                return false;
            }

            public float2[] Path(AvalancheZone z) => Points.Skip(z.From).Take(z.Count).Select(p => p.xz).ToArray();
        }

        private struct HostBuckets : IZoneBuckets
        {
            public int[] A;
            public int this[int i] { get => A[i]; set => A[i] = value; }
        }

        private struct HostZones : IZoneList
        {
            public List<AvalancheZone> Zones;
            public List<float3> Points;
            public int Count => Zones.Count;
            public AvalancheZone Zone(int i) => Zones[i];
            public float3 Point(int i) => Points[i];
        }

        private struct HostLines : ITrailOverlaySink
        {
            public List<TrailOverlayCmd> Into;
            public void Draw(in TrailOverlayCmd c) => Into.Add(c);
        }

        private static List<TrailOverlayCmd> DrawZones(List<AvalancheZone> zones, List<float3> points)
        {
            var z = new HostZones { Zones = zones, Points = points };
            var to = new HostLines { Into = new List<TrailOverlayCmd>() };
            AvalancheZoneColors.Draw(ref z, 1f, ref to);
            return to.Into;
        }

        private static ZoneCounts Scan(ref HostGrid g)
        {
            AvalancheZoneRules.Mark(ref g, 0, AvalancheZoneRules.Cells);
            var b = new HostBuckets { A = new int[AvalancheZoneRules.HeightBuckets] };
            var c = new ZoneCounts { StartCells = AvalancheZoneRules.Sort(ref g, ref b) };
            int k = SlidePathRules.WalkPoints(AvalancheSizeRules.PathM(AvalancheSizeRules.Max));
            SlideArray raw = new SlideArray { A = new float2[k] }, path = new SlideArray { A = new float2[k] }, line = new SlideArray { A = new float2[k] };
            for (int slices = 0; !c.Done && slices < 1000; slices++)
                AvalancheZoneRules.Find(ref g, ref c, 128, ref raw, ref path, ref line);
            return c;
        }

        /// <summary>The recorded squares, each in a full grid. Outside the square is water: no slide starts there or runs there.</summary>
        private static List<(string map, HostGrid g)> AvalancheMaps()
        {
            var all = new MemoryStream();
            using (var gz = new GZipStream(File.OpenRead(Path.Combine(FindRepoRoot(), "tests", "TrailBatch", "data", "avalanche-map-terrain.bin.gz")), CompressionMode.Decompress))
                gz.CopyTo(all);
            byte[] b = all.ToArray();
            int at = Array.IndexOf(b, (byte)'\n') + 1;
            var maps = new List<(string, HostGrid)>();
            using (JsonDocument doc = JsonDocument.Parse(System.Text.Encoding.UTF8.GetString(b, 0, at)))
                foreach (JsonElement e in doc.RootElement.EnumerateArray())
                {
                    int n = e.GetProperty("cells").GetInt32(), x0 = e.GetProperty("x0").GetInt32(), z0 = e.GetProperty("z0").GetInt32(), cells = n * n;
                    float step = e.GetProperty("stepM").GetSingle();
                    var v = new int[cells];
                    for (int k = 0; k < cells; k++)
                    {
                        // two byte planes, zigzag, each cell against the plane through its three neighbors before it
                        int q = b[at + k] | b[at + cells + k] << 8, x = k % n, z = k / n;
                        int before = x > 0 && z > 0 ? v[k - 1] + v[k - n] - v[k - n - 1] : x > 0 ? v[k - 1] : z > 0 ? v[k - n] : 0;
                        v[k] = before + (q >> 1 ^ -(q & 1));
                    }
                    at += 2 * cells;
                    HostGrid g = HostGrid.Make((x, z) => v[math.clamp(z - z0, 0, n - 1) * n + math.clamp(x - x0, 0, n - 1)] * step);
                    for (int c = 0; c < g.F.Length; c++)
                    {
                        int x = c % AvalancheZoneRules.Cells - x0, z = c / AvalancheZoneRules.Cells - z0;
                        if (x < 1 || z < 1 || x >= n - 1 || z >= n - 1)
                            g.F[c] = AvalancheZoneRules.Wet;
                    }
                    maps.Add((e.GetProperty("map").GetString(), g));
                }
            return maps;
        }

        private static void AvalancheMapTests()
        {
            foreach ((string map, HostGrid grid) in AvalancheMaps())
            {
                HostGrid g = grid;
                ZoneCounts c = Scan(ref g);
                Console.WriteLine($"AV-M {map}: {c.StartCells} start cells, {c.Zones} paths ({c.Size2} / {c.Size3} / {c.Size4} / {c.Size5} of size 2 / 3 / 4 / 5), {c.Points} points, {c.Small} small slopes");
                Check(c.Zones == g.Zones.Count && c.Points == g.Points.Count && c.Zones > 50 && !c.Full && c.Size2 + c.Size3 + c.Size4 + c.Size5 == c.Zones && c.Size5 > 0,
                    "AV-M1", $"{map}: {c.Zones} paths, counts that agree");
                var angles = new List<float>();
                float worst = 0f;
                foreach (AvalancheZone z in g.Zones)
                {
                    float2[] kept = g.Path(z);
                    float2[] same = SlidePathRules.Path(g.At, z.Release, AvalancheSizeRules.PathM(AvalancheSizeRules.Max));
                    if (g.EndsWet(kept[kept.Length - 1]))
                        continue;   // it ends at the square's border or in water, which the trail slides' code does not know
                    float[] arc = same == null ? new float[1] : TrailRules.Arc(same);
                    float len = arc[arc.Length - 1];
                    byte size = same == null ? (byte)0 : AvalancheSizeRules.MaxSize(z.LengthM, m => g.At(z.Release) - g.At(TrailRules.PointAt(same, arc, m)));
                    if (!(z.Size == size && z.Size >= 2 && math.abs(len - z.LengthM) < 5f && z.DropM > 0f && z.HalfM <= 45f && z.Count >= 2 && math.all(kept[0] == z.Release)))
                        Check(false, "AV-M1", $"{map}: the path at {z.Release} is size {z.Size}, {z.LengthM:F0} m long and falls {z.DropM:F0} m; the trail slides' code says size {size}, {len:F0} m");
                    for (int i = 0; same != null && i < same.Length && arc[i] <= z.LengthM; i++)
                        worst = math.max(worst, math.sqrt(HazardSlideRules.PolylineDist2(kept, same[i])) / z.HalfM);
                    angles.AddRange(SlidePathRules.Angles(g.At, same ?? kept, AvalancheZoneRules.CellM, 5f, SlidePathRules.FlatGrade));
                }
                Check(worst < AvalancheZoneRules.StraightShare + 0.01f, "AV-M2", $"{map}: a kept path lies {worst:P0} of its half width off the path of the trail slides' code");
                (float med, float p95) = Spread(angles);
                Check(med < 10f && p95 < 25f, "AV-M1", $"{map}: the angle to the fall line is {med:F1} degrees in the middle, {p95:F1} at 95 %");

                // the start cells of real slopes lie in a path, or beside one
                int slope = 0, covered = 0;
                for (int i = 0; i < g.O.Length && i < c.StartCells; i++)
                {
                    slope++;
                    covered += (g.F[g.O[i]] & AvalancheZoneRules.Taken) != 0 ? 1 : 0;
                }
                Check(covered > 0.85f * slope, "AV-M3", $"{map}: {covered} of {slope} start cells lie in or beside a path");
                float near = float.PositiveInfinity;
                for (int i = 0; i < g.Zones.Count; i++)
                    for (int j = 0; j < i; j++)   // the later path starts outside what the earlier one took
                        near = math.min(near, math.distance(g.Zones[i].Release, g.Zones[j].Release) - AvalancheZoneRules.TakeShare * g.Zones[j].HalfM);
                Check(near >= -0.1f, "AV-M3", $"{map}: two paths start {near:F0} m closer than their width");

                HostGrid again = grid;
                again.F = g.F.Select(f => (byte)(f & AvalancheZoneRules.Wet)).ToArray();
                again.O = new int[g.O.Length];
                again.Zones = new List<AvalancheZone>();
                again.Points = new List<float3>();
                var t = Stopwatch.StartNew();
                ZoneCounts d = Scan(ref again);
                double ms = t.Elapsed.TotalMilliseconds;
                Check(d.Zones == c.Zones && again.Points.SequenceEqual(g.Points), "AV-M1", $"{map}: a second scan finds other paths");
                Console.WriteLine($"AV-M7 {map}: {ms:F0} ms for the scan of one map (.NET, one thread)");
                Check(ms < 4000, "AV-M7", $"{map}: the scan takes {ms:F0} ms");
            }

            // made slopes: x runs down
            const float cell = AvalancheZoneRules.CellM;
            HostGrid Slope(float grade, float highM) => HostGrid.Make((x, z) => 1000f - math.clamp((x - 300) * cell * grade, 0f, highM));
            HostGrid flat = HostGrid.Make((x, z) => 500f), gentle = Slope(0.5f, 400f), steep = Slope(0.7f, 400f), low = Slope(0.7f, 60f);
            Check(Scan(ref flat).Zones == 0 && Scan(ref gentle).StartCells == 0, "AV-M4", "a plain or a 27 degree slope starts an avalanche");
            ZoneCounts s = Scan(ref steep), l = Scan(ref low);
            Check(s.Size5 > 0 && s.Size5 == s.Zones && steep.Zones.All(z => z.LengthM > 480f && z.DropM > 390f), "AV-M4", $"a 400 m high slope carries size 5: {s.Size5} of {s.Zones}");
            Check(l.Zones > 0 && l.Size2 == l.Zones, "AV-M4", $"a 60 m high slope carries size 2 at most: {l.Size2} of {l.Zones}");
            HostGrid bank = HostGrid.Make((x, z) => x >= 300 && x < 302 && z >= 300 && z < 302 ? 512f : 500f);
            Check(Scan(ref bank).Zones == 0, "AV-M4", "a small mound starts an avalanche");
            HostGrid lake = Slope(0.7f, 400f), sea = Slope(0.7f, 400f);
            for (int i = 0; i < lake.F.Length; i++)
            {
                lake.F[i] = lake.H[i] < 900f ? AvalancheZoneRules.Wet : (byte)0;
                sea.F[i] = AvalancheZoneRules.Wet;
            }
            ZoneCounts lk = Scan(ref lake);
            Check(Scan(ref sea).StartCells == 0 && lk.Zones > 0 && lake.Points.All(p => p.y > 895f), "AV-M4", "an avalanche starts under water or runs on along the lake's bed");
            HostGrid edge = HostGrid.Make((x, z) => 2000f - z * cell * 0.7f);
            Scan(ref edge);
            float half = 0.5f * AvalancheZoneRules.MapM;
            Check(edge.Zones.Count > 0 && edge.Zones.All(z => math.all(math.abs(z.Release) < half - 40f)), "AV-M4", "an avalanche starts at the map's edge");

            // what stands in a path
            AvalancheZone zone = steep.Zones[0];
            var pts = new SlideArray { A = steep.Points.Select(p => p.xz).ToArray() };
            float2 down = math.normalize(pts.A[zone.From + 1] - pts.A[zone.From]), mid = pts.A[zone.From] + 200f * down, side = down.yx * new float2(-1f, 1f);
            bool House(float off, float size)
            {
                float2 m = mid + off * side, e = 0.5f * size;
                return AvalancheZoneRules.Reaches(ref pts, zone, m + new float2(-e.x, -e.y), m + new float2(e.x, -e.y), m + new float2(e.x, e.y), m + new float2(-e.x, e.y));
            }
            float reach = zone.ReachM;
            Check(House(0f, 10f) && House(0f, 400f) && House(reach + 4f, 10f) && !House(reach + 10f, 10f), "AV-M5", $"a building counts when its footprint reaches into the {reach:F0} m corridor");
            Check(AvalancheZoneRules.Dist2(ref pts, zone, mid + 30f * side) < 31f * 31f && AvalancheZoneRules.Dist2(ref pts, zone, mid + 30f * side) > 29f * 29f, "AV-M5", "the distance of a road point");

            AvalancheMapColors();
            AvalancheMapSource();
            WholeMaps();
        }

        // AV-M6: four sizes apart in brightness and in width, readable on snow and on grass
        private static void AvalancheMapColors()
        {
            float Linear(float c) => c <= 0.04045f ? c / 12.92f : math.pow((c + 0.055f) / 1.055f, 2.4f);
            float Luminance(float4 c) => 0.2126f * Linear(c.x) + 0.7152f * Linear(c.y) + 0.0722f * Linear(c.z);
            float Lightness(float4 c) => 116f * math.pow(Luminance(c), 1f / 3f) - 16f;
            float Contrast(float4 a, float4 b) => (math.max(Luminance(a), Luminance(b)) + 0.05f) / (math.min(Luminance(a), Luminance(b)) + 0.05f);
            for (byte s = 3; s <= 5; s++)
                Check(Lightness(AvalancheZoneColors.Fill((byte)(s - 1))) - Lightness(AvalancheZoneColors.Fill(s)) >= 15f, "AV-M6",
                    $"sizes {s - 1} ({Lightness(AvalancheZoneColors.Fill((byte)(s - 1))):F0}) and {s} ({Lightness(AvalancheZoneColors.Fill(s)):F0}) are too alike in brightness");
            var grounds = new[] { new float4(0.93f, 0.95f, 0.98f, 1f), new float4(0.33f, 0.40f, 0.20f, 1f), new float4(0.55f, 0.55f, 0.55f, 1f) };   // snow, grass, the info view's gray
            for (byte s = 2; s <= 5; s++)
                foreach (float4 ground in grounds)
                    Check(math.max(Contrast(AvalancheZoneColors.Fill(s), ground), Contrast(AvalancheZoneColors.Edge(s), ground)) >= 2.5f &&
                          Contrast(AvalancheZoneColors.Fill(s), AvalancheZoneColors.Edge(s)) >= 2.5f, "AV-M6", $"size {s} is hard to see on {ground.xyz}");
            var pts = new List<float3> { new float3(0f, 500f, 0f), new float3(400f, 400f, 0f), new float3(800f, 300f, 100f) };
            var zones = new List<AvalancheZone>
            {
                new AvalancheZone { Size = 5, HalfM = 45f, From = 0, Count = 3 },
                new AvalancheZone { Size = 2, HalfM = 12.5f, From = 0, Count = 2, Exposed = AvalancheZone.Road },
                new AvalancheZone { Size = 2, HalfM = 12.5f, From = 0, Count = 2 },
            };
            List<TrailOverlayCmd> l = DrawZones(zones, pts);
            Check(l.Count == 8 && l[0].Fill.Equals(AvalancheZoneColors.Edge(2)) && l[2].Fill.Equals(AvalancheZoneColors.Fill(2)) && l[4].Fill.Equals(AvalancheZoneColors.Edge(5)) &&
                  l[7].Fill.Equals(AvalancheZoneColors.Fill(5)) && l[7].Width == 90f && l[0].Width > l[1].Width && l[1].Width > l[2].Width, "AV-M6",
                "edges under bands, the largest size on top, a band as wide as the slide, a wider edge with something in the path");
        }

        // AV-M8: the option is off by default and off means nothing runs; the jobs never hold the terrain for long
        private static void AvalancheMapSource()
        {
            string Read(params string[] at) => File.ReadAllText(Path.Combine(new[] { FindRepoRoot(), "mod", "SkiResortMod" }.Concat(at).ToArray()));
            string set = Read("Settings", "SkiResortSettings.cs"), sys = Read("Systems", "SkiAvalancheMapSystem.cs");
            Check(set.Contains("DefaultAvalanchesWholeMap = false") && set.Contains("AvalanchesWholeMap = DefaultAvalanchesWholeMap;") && set.Contains("DefaultAvalanchesWholeMap) && MountainHazardsOn && AvalanchesOn"),
                "AV-M8", "the whole-map option is off by default and needs Mountain hazards and Avalanches");
            int off = sys.IndexOf("if (!SkiResortSettings.AvalanchesWholeMapOn)", StringComparison.Ordinal), scan = sys.IndexOf("StepScan(view);", StringComparison.Ordinal);
            Check(off > 0 && off < scan && sys.IndexOf("Drop();", off, StringComparison.Ordinal) < scan, "AV-M8", "with the option off the system frees everything and returns before the scan");
            Check(sys.Split("AddCPUHeightReader").Length == 2 && sys.IndexOf("AddCPUHeightReader", StringComparison.Ordinal) < sys.IndexOf("private void Expose()", StringComparison.Ordinal), "AV-M8",
                "only the short copy reads the game's heights: the terrain system waits for its readers every frame");
        }

        private static void WholeMaps()
        {
            string dir = Environment.GetEnvironmentVariable("TB_AVMAP_DIR");
            if (string.IsNullOrEmpty(dir))
                return;
            foreach (string map in new[] { "corwen", "tappan" })
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(dir, map + ".f32"));
                var h = new float[raw.Length / 4];
                Buffer.BlockCopy(raw, 0, h, 0, raw.Length);
                HostGrid g = default;
                ZoneCounts c = default;
                var ms = new List<double>();
                for (int run = 0; run < 7; run++)
                {
                    g = HostGrid.Make((x, z) => h[z * AvalancheZoneRules.Cells + x]);
                    var t = Stopwatch.StartNew();
                    c = Scan(ref g);
                    ms.Add(t.Elapsed.TotalMilliseconds);
                }
                ms.Sort();
                Console.WriteLine($"MAP {map}: {ms[3]:F0} ms (median of 7, {ms[0]:F0} to {ms[6]:F0}), {c.StartCells} start cells, {c.Zones} paths ({c.Size2} / {c.Size3} / {c.Size4} / {c.Size5}), {c.Points} points, {c.Small} small, full {c.Full}");
                List<TrailOverlayCmd> lines = DrawZones(g.Zones, g.Points);
                Console.WriteLine($"MAP {map}: {lines.Count} lines to draw");
                File.WriteAllText(Path.Combine(dir, map + ".zones.json"), JsonSerializer.Serialize(new
                {
                    zones = g.Zones.Select(z => new { size = z.Size, half = z.HalfM, len = z.LengthM, drop = z.DropM, pts = g.Points.Skip(z.From).Take(z.Count).SelectMany(p => new[] { p.x, p.y, p.z }) }),
                    lines = lines.Select(x => new[] { x.A.x, x.A.z, x.B.x, x.B.z, x.Width, x.Fill.x, x.Fill.y, x.Fill.z }),
                }));
            }
        }
    }
}
