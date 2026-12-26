// The avalanche paths of a whole map (AvalancheZoneRules) on the real terrain of two cities (data/avalanche-map-terrain.bin.gz: a 7 km square
// of each at the scan's 14 m) and on made slopes.
//   AV-M1 both cities: every path starts on a start cell, runs down the fall line, and its size is the one its length and drop allow;
//   AV-M2 the path is SlidePathRules.Path, the code of a trail's slide; AV-M3 the paths cover the start cells and lie beside each other;
//   AV-M4 plains, gentle slopes, cut banks, water and the map's edge; AV-M6 the colors; AV-M7 the time; AV-M8 the option in the
//   source; AV-A1 to A5 what arrives at a building or a road, and the drawn areas (AvalancheAreaRules).
// TB_AVMAP_DIR=<dir with corwen and tappan .f32 (1024 x 1024 floats) and .objects.json>: scans the whole maps, writes the areas for pictures.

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

        private struct HostPoints : IZonePoints
        {
            public float3[] A;
            public float3 this[int i] => A[i];
        }

        private struct HostArea : IAreaGrid
        {
            public float[] H;
            public byte[] C, S;
            public List<AreaLine> Lines;

            public static HostArea Make(float[] h) => new HostArea { H = h, C = new byte[h.Length], S = new byte[h.Length], Lines = new List<AreaLine>() };
            public float Height(int c) => H[c];
            public byte Class(int c) => C[c];
            public void SetClass(int c, byte v) => C[c] = v;
            public byte Spare(int c) => S[c];
            public void SetSpare(int c, byte v) => S[c] = v;
            public void AddLine(in AreaLine l) => Lines.Add(l);
        }

        private struct HostRow : IAreaRow
        {
            public float[] A;
            public float this[int i] { get => A[i]; set => A[i] = value; }
        }

        /// <summary>The areas of the paths that something stands in, as the scan's jobs make them.</summary>
        private static HostArea Areas(HostGrid g)
        {
            HostArea a = HostArea.Make(g.H);
            var pts = new HostPoints { A = g.Points.ToArray() };
            foreach (AvalancheZone z in g.Zones)
                if (z.Arrives != 0)
                    AvalancheAreaRules.Paint(ref a, ref pts, z);
            for (int pass = 0; pass < AvalancheAreaRules.ClosePasses; pass++)
                AvalancheAreaRules.Close(ref a, pass);
            HostRow low = new HostRow { A = new float[AvalancheZoneRules.Cells] }, high = new HostRow { A = new float[AvalancheZoneRules.Cells] };
            for (int z = 0; z < AvalancheZoneRules.Cells; z += 128)
                AvalancheAreaRules.Shape(ref a, z, z + 128, ref low, ref high);
            return a;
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

            AvalancheAreas(steep);
            AvalancheMapColors();
            AvalancheMapSource();
            WholeMaps();
        }

        // AV-A: what arrives at a building or a road, the areas, and the lines that draw them
        private static void AvalancheAreas(HostGrid steep)
        {
            AvalancheZone zone = steep.Zones[0];
            var pts = new HostPoints { A = steep.Points.ToArray() };
            float2 a = pts.A[zone.From].xz, down = math.normalize(pts.A[zone.From + 1].xz - a), side = down.yx * new float2(-1f, 1f);
            byte House(float along, float off, float size)
            {
                float2 m = a + along * down + off * side, e = 0.5f * size;
                return AvalancheAreaRules.Arrives(ref pts, zone, m + new float2(-e.x, -e.y), m + new float2(e.x, -e.y), m + new float2(e.x, e.y), m + new float2(-e.x, e.y));
            }
            float reach = zone.ReachM, len = zone.LengthM;
            Check(House(200f, 0f, 10f) > 0 && House(200f, 0f, 400f) > 0 && House(200f, reach + 4f, 10f) > 0 && House(200f, reach + 10f, 10f) == 0, "AV-A1",
                $"a building counts when its footprint reaches into the {reach:F0} m corridor");
            Check(AvalancheAreaRules.Arrives(ref pts, zone, a + 200f * down + (reach - 2f) * side) > 0 && AvalancheAreaRules.Arrives(ref pts, zone, a + 200f * down + (reach + 2f) * side) == 0,
                "AV-A1", "a road counts inside the corridor only");
            Check(zone.Size == 5 && House(0.5f * len, 0f, 1f) >= 3 && House(len - 90f, 0f, 1f) == 2, "AV-A2",
                $"a slide grows and dies out: size {House(0.5f * len, 0f, 1f)} halfway and {House(len - 90f, 0f, 1f)} near the end of {len:F0} m");
            float sluff = AvalancheSizeRules.PathM(1);
            Check(House(-30f, 0f, 20f) == 0 && House(0f, 0f, 20f) == 0 && House(0f, 40f, 20f) == 0 && House(sluff - 5f, 0f, 1f) == 0 && House(sluff + 5f, 0f, 1f) == 2, "AV-A5",
                $"a building on the ridge at the start of a path is in danger: size {House(-30f, 0f, 20f)} above it, {House(0f, 0f, 20f)} on it, {House(sluff - 5f, 0f, 1f)} and {House(sluff + 5f, 0f, 1f)} around {sluff:F0} m below it");
            Check(House(len - 10f, 0f, 1f) == 0 && AvalancheAreaRules.Arrives(ref pts, zone, a + 20f * down) == 0, "AV-A5", "a building or a road that only a size 1 slide reaches counts");
            int top = 0;
            for (byte s = 1; s <= 5; s++)
            {
                Check(AvalancheAreaRules.ClassOf(s) >= top && AvalancheAreaRules.ClassOf(s) <= AvalancheAreaRules.Classes, "AV-A2", "the classes follow the sizes");
                top = AvalancheAreaRules.ClassOf(s);
            }

            HostArea none = Areas(steep);
            Check(none.Lines.Count == 0, "AV-A3", "a map with nothing in its paths draws something");
            for (int i = 0; i < steep.Zones.Count; i++)
            {
                AvalancheZone z = steep.Zones[i];
                z.Arrives = 3;
                steep.Zones[i] = z;
            }
            HostArea area = Areas(steep);
            int Runs(int x)
            {
                int runs = 0;
                for (int z = 1; z < AvalancheZoneRules.Cells; z++)
                    runs += area.C[z * AvalancheZoneRules.Cells + x] != 0 && area.C[(z - 1) * AvalancheZoneRules.Cells + x] == 0 ? 1 : 0;
                return runs;
            }
            Check(steep.Zones.Count > 50 && Runs(315) <= 2, "AV-A3", $"{steep.Zones.Count} paths side by side on one slope are {Runs(315)} areas");
            Check(area.C.Max() == AvalancheAreaRules.VeryLarge, "AV-A3", "the slope has no very large class");
            int2 at = (int2)math.round((a + (len - 10f) * down - AvalancheZoneRules.FirstM) / AvalancheZoneRules.CellM);
            Check(area.C[at.y * AvalancheZoneRules.Cells + at.x] == AvalancheAreaRules.Small, "AV-A3", "the end of a drawn path is not yellow");
            CheckLines("the slope", area);
        }

        /// <summary>The strips cover each place once and as much as the raster does; each box holds the ground under its line.</summary>
        private static void CheckLines(string what, HostArea area)
        {
            const float cell = AvalancheZoneRules.CellM;
            double strips = 0, raster = area.C.Count(c => c != 0) * (double)(cell * cell);
            bool apart = true, low = true;
            var at = new Dictionary<float, float>();
            foreach (AreaLine l in area.Lines)
            {
                float2 mid = 0.5f * (l.A + l.B);
                float y = new HostGrid { H = area.H }.At(mid);
                low &= y >= l.YLo && y <= l.YHi && l.YHi - l.YLo < 130f;
                if (l.Class == 0)
                    continue;
                strips += (l.B.x - l.A.x) * l.Width;
                apart &= !at.TryGetValue(l.A.y, out float end) || l.A.x >= end - 0.01f;
                at[l.A.y] = l.B.x;
            }
            Check(apart, "AV-A4", $"{what}: two strips cover the same ground, so their colors add up");
            Check(low, "AV-A4", $"{what}: a line's box misses its ground or is a tower");
            Check(math.abs(strips - raster) <= 0.1 * raster, "AV-A4", $"{what}: the strips cover {strips / 1e6:F2} km2, the areas {raster / 1e6:F2} km2");
        }

        // AV-M6: three classes apart in brightness, readable on snow, on grass and on gray
        private static void AvalancheMapColors()
        {
            float Linear(float c) => c <= 0.04045f ? c / 12.92f : math.pow((c + 0.055f) / 1.055f, 2.4f);
            float Luminance(float3 c) => 0.2126f * Linear(c.x) + 0.7152f * Linear(c.y) + 0.0722f * Linear(c.z);
            float Lightness(float3 c) => 116f * math.pow(Luminance(c), 1f / 3f) - 16f;
            float Contrast(float3 a, float3 b) => (math.max(Luminance(a), Luminance(b)) + 0.05f) / (math.min(Luminance(a), Luminance(b)) + 0.05f);
            foreach (float3 ground in new[] { new float3(0.93f, 0.95f, 0.98f), new float3(0.33f, 0.40f, 0.20f), new float3(0.55f, 0.55f, 0.55f) })
            {
                float3 On(byte cls) => math.lerp(ground, AvalancheZoneColors.Of(cls).xyz, AvalancheZoneColors.Of(cls).w);
                for (byte c = 2; c <= AvalancheAreaRules.Classes; c++)
                    Check(Lightness(On((byte)(c - 1))) - Lightness(On(c)) >= 15f, "AV-M6", $"classes {c - 1} ({Lightness(On((byte)(c - 1))):F0}) and {c} ({Lightness(On(c)):F0}) are too alike in brightness on {ground}");
                for (byte c = 1; c <= AvalancheAreaRules.Classes; c++)
                    Check(math.max(Contrast(On(c), ground), Contrast(On(0), ground)) >= 2f, "AV-M6", $"class {c} is hard to see on {ground}");
            }
            // the legend's swatch is the drawn color to the nearest of 255 steps
            for (byte c = 1; c <= AvalancheAreaRules.Classes; c++)
            {
                string css = AvalancheZoneColors.Css(c);
                bool same = css.Length == 7 && css[0] == '#';
                for (int i = 0; same && i < 3; i++)
                    same = math.abs(Convert.ToInt32(css.Substring(1 + 2 * i, 2), 16) - AvalancheZoneColors.Of(c)[i] * 255f) <= 0.51f;
                Check(same, "AV-M6", $"class {c}: the legend's {css} is not the drawn {AvalancheZoneColors.Of(c)}");
            }
            Check(AvalancheZoneColors.Css(AvalancheAreaRules.Small) == "#ffdb40" && AvalancheZoneColors.Css(AvalancheAreaRules.VeryLarge) == "#540a5c", "AV-M6", "the legend's colors as text");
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
                Exposed(dir, map, g);
            }
        }

        /// <summary>The time of the roads' part of a scan, one thread: each path asks the recorded roads in its box, with nine fixed points and by
        /// the rule. Then the worst case: a 100 m road across the middle of every path.</summary>
        private static void NetTime(string map, HostGrid g, JsonDocument doc)
        {
            var edges = new List<HostEdge>();
            foreach (JsonElement e in doc.RootElement.GetProperty("roads").EnumerateArray())
            {
                float[] v = e.GetProperty("pts").EnumerateArray().Select(x => x.GetSingle()).ToArray();
                float2[] p = Enumerable.Range(0, v.Length / 2).Select(i => new float2(v[2 * i], v[2 * i + 1])).ToArray();
                if (p.Length < 2)
                    continue;
                int n = p.Length - 1;
                float third = math.distance(p[0], p[n]) / 3f;
                edges.Add(new HostEdge { A = p[0], D = p[n], B = p[0] + third * math.normalizesafe(p[1] - p[0]), C = p[n] + third * math.normalizesafe(p[n - 1] - p[n]) });
            }
            var pts = new HostPoints { A = g.Points.ToArray() };
            var asked = new List<(int zone, int edge)>();
            for (int k = 0; k < g.Zones.Count; k++)
            {
                AvalancheZone z = g.Zones[k];
                float2 lo = float.PositiveInfinity, hi = float.NegativeInfinity;
                for (int i = z.From; i < z.From + z.Count; i++)
                {
                    lo = math.min(lo, pts.A[i].xz);
                    hi = math.max(hi, pts.A[i].xz);
                }
                for (int i = 0; i < edges.Count; i++)
                {
                    HostEdge e = edges[i];
                    if (math.all(math.max(math.max(e.A, e.B), math.max(e.C, e.D)) >= lo - z.ReachM) && math.all(math.min(math.min(e.A, e.B), math.min(e.C, e.D)) <= hi + z.ReachM))
                        asked.Add((k, i));
                }
            }
            NetTime(map, $"{edges.Count} recorded roads", ref pts, g, edges, asked);
            edges.Clear();
            asked.Clear();
            for (int k = 0; k < g.Zones.Count; k++)
            {
                AvalancheZone z = g.Zones[k];
                int i = z.From + z.Count / 2;
                if (z.Count < 3)
                    continue;
                float2 along = math.normalizesafe(pts.A[i + 1].xz - pts.A[i - 1].xz, new float2(1f, 0f)), across = 50f * new float2(-along.y, along.x);
                float2 m = pts.A[i].xz;
                asked.Add((k, edges.Count));
                edges.Add(new HostEdge { A = m - across, B = m - across / 3f, C = m + across / 3f, D = m + across });
            }
            NetTime(map, "a road across every path", ref pts, g, edges, asked);
        }

        private static void NetTime(string map, string what, ref HostPoints pts, HostGrid g, List<HostEdge> edges, List<(int zone, int edge)> asked)
        {
            HostRows none = default;
            var was = new List<double>();
            var now = new List<double>();
            int found = 0, nine = 0;
            for (int run = 0; run < 15; run++)
            {
                found = nine = 0;
                var t = Stopwatch.StartNew();
                foreach ((int zone, int edge) in asked)
                    nine += NinePoints(ref pts, ref none, g.Zones[zone], edges[edge]) != 0 ? 1 : 0;
                was.Add(t.Elapsed.TotalMilliseconds);
                t.Restart();
                foreach ((int zone, int edge) in asked)
                {
                    HostEdge e = edges[edge];
                    found += AvalancheAreaRules.Arrives(ref pts, ref none, g.Zones[zone], ref e, e.A, e.B, e.C, e.D) != 0 ? 1 : 0;
                }
                now.Add(t.Elapsed.TotalMilliseconds);
            }
            was.Sort();
            now.Sort();
            Console.WriteLine($"MAP {map}: {what}, {asked.Count} asked by the paths' boxes: {nine} found in {was[7]:F2} ms with nine fixed points, {found} in {now[7]:F2} ms by the rule (medians of 15)");
        }

        /// <summary>The recorded buildings and main roads of the city in the paths, and the areas for the pictures.</summary>
        private static void Exposed(string dir, string map, HostGrid g)
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, map + ".objects.json")));
            var pts = new HostPoints { A = g.Points.ToArray() };
            var houses = new List<(string name, float2[] c)>();
            foreach (JsonElement e in doc.RootElement.GetProperty("buildings").EnumerateArray())
            {
                float[] p = e.GetProperty("p").EnumerateArray().Select(v => v.GetSingle()).ToArray(), q = e.GetProperty("q").EnumerateArray().Select(v => v.GetSingle()).ToArray();
                var half = 0.5f * new float2(e.GetProperty("w").GetSingle(), e.GetProperty("d").GetSingle());
                HazardSlideRules.Footprint(new float3(p[0], p[1], p[2]), new quaternion(q[0], q[1], q[2], q[3]), -half, half, out float2 c0, out float2 c1, out float2 c2, out float2 c3);
                houses.Add((e.GetProperty("name").GetString(), new[] { c0, c1, c2, c3 }));
            }
            var road = new List<float2>();
            foreach (JsonElement e in doc.RootElement.GetProperty("roads").EnumerateArray())
            {
                float[] p = e.GetProperty("pts").EnumerateArray().Select(v => v.GetSingle()).ToArray();
                for (int i = 0; i + 1 < p.Length; i += 2)
                    road.Add(new float2(p[i], p[i + 1]));
            }
            var byHouse = new int[houses.Count];
            int[] zones = new int[4], top = new int[6], hit = new int[4];
            int withHouse = 0, withRoad = 0;
            for (int k = 0; k < g.Zones.Count; k++)
            {
                AvalancheZone z = g.Zones[k];
                int h = 0, r = 0;
                for (int i = 0; i < houses.Count; i++)
                {
                    float2[] c = houses[i].c;
                    if (math.distance(c[0], z.Release) > 1100f)
                        continue;
                    int s = AvalancheAreaRules.Arrives(ref pts, z, c[0], c[1], c[2], c[3]);
                    h = math.max(h, s);
                    byHouse[i] = math.max(byHouse[i], s);
                }
                foreach (float2 p in road)
                    if (math.distance(p, z.Release) < 1100f)
                        r = math.max(r, AvalancheAreaRules.Arrives(ref pts, z, p));
                z.Arrives = (byte)math.max(h, r);
                g.Zones[k] = z;
                withHouse += h > 0 ? 1 : 0;
                withRoad += r > 0 ? 1 : 0;
                zones[AvalancheAreaRules.ClassOf(z.Arrives)]++;
                top[z.Arrives != 0 ? z.Size : 0]++;
            }
            foreach (int s in byHouse)
                hit[AvalancheAreaRules.ClassOf((byte)s)]++;
            NetTime(map, g, doc);
            var t = Stopwatch.StartNew();
            HostArea a = Areas(g);
            double ms = t.Elapsed.TotalMilliseconds;
            CheckLines(map, a);
            Console.WriteLine($"MAP {map}: {g.Zones.Count} paths, {g.Zones.Count - zones[0]} exposed ({withHouse} a building, {withRoad} a road): {zones[1]} small, {zones[2]} large, {zones[3]} very large by what arrives; " +
                              $"by the largest size of the path {top[2]} small, {top[3]} large, {top[4] + top[5]} very large");
            Console.WriteLine($"MAP {map}: exposed paths by the arriving size 1 to 5: " + string.Join(" / ", Enumerable.Range(1, 5).Select(s => g.Zones.Count(z => z.Arrives == s))));
            Console.WriteLine($"MAP {map}: {houses.Count - hit[0]} of {houses.Count} buildings: {hit[1]} small, {hit[2]} large, {hit[3]} very large; " +
                              string.Join(", ", houses.Select((x, i) => (x.name, s: byHouse[i])).Where(x => x.s > 0).GroupBy(x => x.name).OrderByDescending(x => x.Count()).Take(14).Select(x => $"{x.Count()} {x.Key}")));
            Console.WriteLine($"MAP {map}: areas {a.C.Count(c => c != 0) * 0.000196:F2} km2, {a.Lines.Count(l => l.Class != 0)} strips, {a.Lines.Count(l => l.Class == 0)} edges, {ms:F0} ms");
            float[] Rgb(AreaLine l)
            {
                float4 c = AvalancheZoneColors.Of(l.Class);
                return new[] { l.A.x, l.A.y, l.B.x, l.B.y, AvalancheZoneColors.Width(l, 1f), c.x, c.y, c.z, c.w, l.Class };
            }
            File.WriteAllText(Path.Combine(dir, map + ".areas.json"), JsonSerializer.Serialize(new
            {
                lines = a.Lines.Select(Rgb), houses = houses.Select((h, i) => h.c.SelectMany(p => new[] { p.x, p.y }).Append(byHouse[i])),
            }));
        }
    }
}
