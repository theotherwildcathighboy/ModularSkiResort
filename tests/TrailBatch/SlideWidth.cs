// The outline of a slide and the ground it hits are one shape (SlideWidthRules), on the recorded ground of two cities.
//   AV-SW1 no row of bows: the gaps between the bulges of a side differ, and no distance repeats; the single sine fails it
//   AV-SW2 nothing beside the drawn snow is hit, for points and buildings and all five sizes, and what stands in the snow is; a corridor with
//   the size's margin fails it; AV-SW3 the width follows the ground, the deposit the length, the end has its fingers
//   AV-SW4 the same saved row gives the same outline; AV-SW5 the game's code: drawn, warned, hit and spared by the same rows; AV-SW6 the cost
//   AV-SW7 the volume in the records (AvalancheLookRules.VolumeM3) is that of the drawn pile, and of one width the larger size has more snow

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private struct HostRows : ISlideRows
        {
            public List<SlideRow> A;
            public SlideRow this[int i] => A[i];
        }

        /// <summary>A slide as the game draws it (SkiHazardSystem.LookOf) and as it hits (SkiAvalancheMapSystem's job).</summary>
        private sealed class DrawnSlide
        {
            public SlideLook Look;
            public SlideField Field;
            public SpineFrame Frame;
            public AvalancheZone Zone;
            public float2[] Path;
            public HostRows Rows;
            public bool Hit(float2 p) => AvalancheAreaRules.Arrives(ref Rows, Zone, SlideWidthRules.Toe(ref Rows, Zone), p) > 0;
        }

        /// <summary>The sides and the end the game gives a look (SkiHazardSystem.LookOf), for looks the tests build by hand.</summary>
        private static void GameSides(ref SlideLook k, Func<float2, float> h, float2[] path, float half, uint seed)
        {
            k.Sides = SlideWidthRules.Sides(h, path, half, seed);
            k.Toe = SlideWidthRules.Toe(k.Sides, SlidePathRules.Length(path), seed);
        }

        private static DrawnSlide DrawnSlideOf(HostGrid g, AvalancheZone s)
        {
            var d = new DrawnSlide { Rows = new HostRows { A = new List<SlideRow>() } };
            d.Path = MapSlideRules.Lay(g.At, ref s, new List<float3>());
            float2[] sides = MapSlideRules.Cover(g.At, ref s, d.Path, d.Rows.A);
            float len = SlidePathRules.Length(d.Path);
            SlideLook k = SlideLook.Of(SlidePathRules.AboveM + SlidePathRules.ZoneOf(len), SlidePathRules.AboveM + len);
            k.Shape = SlidePathRules.Frame(d.Path, s.HalfM);
            k.HalfCapM = s.HalfM / AvalancheSlabRules.DepositFan;
            k.Seed = SlideWidthRules.SeedOf(s.Release);
            k.Sides = sides;
            k.Toe = SlideWidthRules.Toe(sides, len, k.Seed);
            k.SizeClass = s.Size;
            d.Look = k;
            d.Field = new SlideField(k);
            d.Frame = new SpineFrame(k.Shape);
            d.Zone = s;
            return d;
        }

        private static void SlideWidthTests()
        {
            foreach ((string map, HostGrid grid) in AvalancheMaps())
            {
                HostGrid g = grid;
                Scan(ref g);
                List<AvalancheZone> large = g.Zones.Where(z => z.Size == 5 && z.LengthM > 600f).ToList();
                SlideWidthBows(map, g, Enumerable.Range(0, 40).Select(i => large[i * (large.Count - 1) / 39]).ToList());
                SlideWidthReach(map, g, Enumerable.Range(0, 4).Select(i => large[i * (large.Count - 1) / 3]).ToList());
                SlideVolume(map, g, Enumerable.Range(0, 12).Select(i => large[i * (large.Count - 1) / 11]).ToList());
            }
            SlideWidthShape();
            SlideVolumeOrder();
            SlideWidthCode();
            SlideSnowTests();
        }

        /// <summary>One side of a track every 2 m (m from its middle line), measured for a rhythm: its bulges over 1 m (their gaps' spread over
        /// their mean), and the highest peak of its autocorrelation past the first zero (1 = it repeats itself).</summary>
        private static void Rhythm(float[] side, out int bows, out float spread, out float repeat)
        {
            const int around = 30;   // the slow changes of the width (over 120 m) are no bows
            int n = side.Length;
            var e = new float[n];
            for (int i = 0; i < n; i++)
            {
                int a = math.max(0, i - around), b = math.min(n - 1, i + around);
                e[i] = side[i] - side.Skip(a).Take(b - a + 1).Average();
            }
            var tops = new List<int>();
            int top = 0, low = 0;
            bool up = true;
            for (int i = 1; i < n; i++)
            {
                if (up ? e[i] > e[top] : e[i] < e[low])
                    top = low = i;
                else if (up && e[top] - e[i] > 1f)
                {
                    tops.Add(top);
                    up = false;
                    low = i;
                }
                else if (!up && e[i] - e[low] > 1f)
                {
                    up = true;
                    top = i;
                }
            }
            bows = tops.Count;
            float[] gaps = tops.Zip(tops.Skip(1), (a, b) => 2f * (b - a)).ToArray();
            float mean = gaps.Length > 0 ? gaps.Average() : 0f;
            spread = gaps.Length > 2 ? math.sqrt(gaps.Average(x => (x - mean) * (x - mean))) / mean : float.NaN;
            float all = e.Sum(x => x * x);
            bool past = false;
            repeat = 0f;
            for (int lag = 1; lag < n / 2; lag++)
            {
                float c = 0f;
                for (int i = 0; i + lag < n; i++)
                    c += e[i] * e[i + lag];
                c *= n / (all * (n - lag));
                past |= c < 0f;
                if (past)
                    repeat = math.max(repeat, c);
            }
        }

        private static void SlideWidthBows(string map, HostGrid g, List<AvalancheZone> zones)
        {
            var spreads = new List<float>();
            var repeats = new List<float>();
            int sides = 0, bowsMost = 0;
            var chance = new List<float>();   // the same measure on plain smoothed chance: what no rhythm at all looks like
            float sineSpread = 0f, sineRepeat = 1f;
            foreach (AvalancheZone z in zones)
            {
                DrawnSlide d = DrawnSlideOf(g, z);
                float from = d.Look.FromM + 40f, half = 0.5f * d.Look.Shape.Width[0];
                int n = (int)((d.Look.HeadM - 60f - from) / 2f);
                if (n < 100)
                    continue;   // under 200 m of track
                for (int side = 0; side < 2; side++)
                {
                    Rhythm(Enumerable.Range(0, n).Select(i => AvalancheLookRules.Edge(from + 2f * i, side, half, d.Look, d.Look.Seed)).ToArray(), out int bows, out float spread, out float repeat);
                    sides++;
                    bowsMost = math.max(bowsMost, bows);
                    if (math.isfinite(spread))
                        spreads.Add(spread);
                    repeats.Add(repeat);
                    float Noise(int i) => TrailRibbonRules.Hash01((uint)(i + 100), 0xC4u, d.Look.Seed + (uint)side);
                    float Even(int i) => Enumerable.Range(-9, 19).Sum(j => (10f - math.abs(j)) * (Noise(i + j) - 0.5f)) * 0.4f;
                    Rhythm(Enumerable.Range(0, n).Select(Even).ToArray(), out _, out float c0, out _);
                    if (math.isfinite(c0))
                        chance.Add(c0);
                    float wave = 41f * (0.85f + 0.3f * TrailRibbonRules.Hash01(1u, 0xA7u, d.Look.Seed + (uint)side));
                    Rhythm(Enumerable.Range(0, n).Select(i => 25f * (1f + 0.16f * math.sin(2f * math.PI * 2f * i / wave))).ToArray(), out _, out float s0, out float r0);
                    sineSpread = math.max(sineSpread, s0);
                    sineRepeat = math.min(sineRepeat, r0);
                }
            }
            spreads.Sort();
            repeats.Sort();
            chance.Sort();
            float byChance = chance[chance.Count / 2], mid = spreads[spreads.Count / 2], calm = spreads[spreads.Count / 10], high = repeats[(int)(0.9f * repeats.Count)], usual = repeats[repeats.Count / 2];
            Console.WriteLine($"INFO  AV-SW1 {map}: {sides} sides of size 5 tracks, up to {bowsMost} bulges; the gaps' spread {mid:P0} of their mean ({calm:P0} in the calmest tenth), " +
                              $"the strongest repeat {usual:F2} (one in ten over {high:F2}); pure chance: {byChance:P0}; a sine: {sineSpread:P0}, {sineRepeat:F2}");
            Check(sides >= 40 && mid >= 0.9f * byChance && calm >= 2.5f * sineSpread && usual <= 0.5f && high <= 0.7f, "AV-SW1",
                $"{map}: the bulges of a side come in a rhythm: gaps' spread {mid:P0} (pure chance has {byChance:P0}), {calm:P0} in the calmest tenth, repeat {usual:F2} (0.5 at most), {high:F2} (0.7)");
            Check(sineSpread < 0.5f * byChance && sineRepeat > 0.7f, "AV-SW1", $"FAULT FIXTURE: one sine a side passes for uneven (spread {sineSpread:P0}, repeat {sineRepeat:F2})");
        }

        private static void SlideWidthReach(string map, HostGrid g, List<AvalancheZone> zones)
        {
            for (byte size = 1; size <= 5; size++)
            {
                int hits = 0, beside = 0, inside = 0, missed = 0, houses = 0, housesBeside = 0, housesMissed = 0, wideBeside = 0;
                float drawn = 0f, reach = 0f, wide = 0f;
                foreach (AvalancheZone z in zones)
                {
                    DrawnSlide d = DrawnSlideOf(g, MapSlideRules.SlideOn(z, size));
                    AvalancheZone margin = d.Zone;   // the fault fixture: a corridor of one width with the size's margin
                    margin.HalfM = d.Zone.ApartM;
                    var pts = new HostPoints { A = d.Path.Select(p => new float3(p.x, g.At(p), p.y)).ToArray() };
                    margin.From = 0;
                    margin.Count = pts.A.Length;
                    SlideToe toe = SlideWidthRules.Toe(ref d.Rows, d.Zone);
                    HazardSlideRules.CorridorBounds(d.Path, 80f, out float2 lo, out float2 hi);
                    float Off(float2 p) => math.sqrt(HazardSlideRules.PolylineDist2(d.Path, p));
                    for (float y = lo.y; y < hi.y; y += 3f)
                        for (float x = lo.x; x < hi.x; x += 3f)
                        {
                            var p = new float2(x, y);
                            float field = d.Field.At(p);
                            bool hit = d.Hit(p);
                            if (field > 0f)
                                drawn = math.max(drawn, Off(p));
                            if (hit)
                            {
                                hits++;
                                reach = math.max(reach, Off(p));
                                beside += field < -0.6f ? 1 : 0;   // the drawn corners are rounded by this much
                            }
                            float2 at = d.Field.Locate(p);
                            float down = at.x - SlidePathRules.AboveM;
                            if (field > 1.5f && AvalancheSizeRules.Harms(AvalancheAreaRules.SizeAt(d.Zone, down, g.At(d.Frame.Point(at.x, 0f)))) && down < d.Zone.LengthM - 35f)
                            {
                                inside++;
                                missed += hit ? 0 : 1;
                            }
                            wideBeside += field < -0.6f && AvalancheAreaRules.Arrives(ref pts, margin, p) > 0 ? 1 : 0;
                        }
                    // houses of 14 x 10 m at any angle around the slide
                    for (int k = 0; k < 1500; k++)
                    {
                        float R(uint salt) => TrailRibbonRules.Hash01((uint)k, salt, d.Look.Seed);
                        float2 m = d.Frame.Point(SlidePathRules.AboveM + R(1u) * d.Zone.LengthM, 0f) + 75f * (2f * new float2(R(2u), R(3u)) - 1f);
                        math.sincos(2f * math.PI * R(4u), out float sin, out float cos);
                        float2 u = new float2(cos, sin) * 7f, v = new float2(-sin, cos) * 5f;
                        byte arrives = AvalancheAreaRules.Arrives(ref d.Rows, d.Zone, toe, m - u - v, m + u - v, m + u + v, m - u + v, out float force, out _);
                        float deep = float.NegativeInfinity;
                        for (int a = -7; a <= 7; a++)
                            for (int b = -5; b <= 5; b++)
                                deep = math.max(deep, d.Field.At(m + a / 7f * u + b / 5f * v));
                        bool harmed = arrives > 0 && MapSlideRules.DamageOf(size, force, 12000f) >= MapSlideRules.DamageFrom;
                        houses += harmed ? 1 : 0;
                        housesBeside += arrives > 0 && deep < -0.6f ? 1 : 0;
                        float mid = d.Field.Locate(m).x - SlidePathRules.AboveM;
                        if (size >= 3 && d.Field.At(m) > 6f && mid > 0.35f * d.Zone.LengthM && mid < 0.65f * d.Zone.LengthM && !(force > 0f))
                            housesMissed++;
                    }
                    wide = math.max(wide, d.Zone.ApartM);
                }
                Console.WriteLine($"INFO  AV-SW2 {map}, size {size}: the snow reaches {drawn:F0} m from the middle line, the hits {reach:F0} m; {hits} points hit, {beside} beside the snow; {houses} houses harmed, " +
                                  $"{housesBeside} beside it; a corridor of {wide:F0} m would hit {wideBeside} points beside it");
                Check(beside == 0 && reach <= drawn + 0.6f && housesBeside == 0, "AV-SW2", $"{map}, size {size}: {beside} of {hits} hit points and {housesBeside} hit houses lie beside the drawn snow");
                Check(missed <= 0.005f * inside && housesMissed == 0, "AV-SW2", $"{map}, size {size}: {missed} of {inside} points and {housesMissed} houses in the snow are not hit");
                // a size 2 is a size 1 again over its first and last 60 m, and it runs no farther (AvalancheAreaRules.SizeAt)
                Check(size <= 2 ? hits == 0 && houses == 0 : hits > 200 && houses > 20, "AV-SW2", $"{map}, size {size}: {hits} points hit, {houses} houses harmed");
                if (size >= 3)
                    Check(wideBeside > 0.3f * hits, "AV-SW2", $"FAULT FIXTURE: {map}, size {size}: a corridor with the size's margin hits only {wideBeside} points beside the snow");
            }
        }

        private static void SlideVolume(string map, HostGrid g, List<AvalancheZone> zones)
        {
            for (byte size = 1; size <= 5; size++)
            {
                double drawn = 0.0, told = 0.0;
                var shares = new List<double>();
                foreach (AvalancheZone z in zones)
                {
                    DrawnSlide d = DrawnSlideOf(g, MapSlideRules.SlideOn(z, size));
                    ReliefPlan pile = AvalancheLookRules.Pile(d.Look.Shape, d.Look, d.Look.Seed, 0);
                    int[] tri = pile.Tri[AvalancheLookRules.ReliefBlocks];
                    double v = 0.0;
                    for (int i = 0; i + 2 < tri.Length; i += 3)
                    {
                        int a = tri[i], b = tri[i + 1], c = tri[i + 2];
                        if (a < pile.BaseVertices && b < pile.BaseVertices && c < pile.BaseVertices)
                            v += 0.5 * math.abs(Cross2(pile.Xz[b] - pile.Xz[a], pile.Xz[c] - pile.Xz[a])) *
                                 (math.max(0f, pile.Lift[a]) + math.max(0f, pile.Lift[b]) + math.max(0f, pile.Lift[c])) / 3.0;
                    }
                    int m3 = AvalancheLookRules.VolumeM3(size, d.Zone.LengthM, d.Zone.HalfM);
                    drawn += v / zones.Count;
                    told += (double)m3 / zones.Count;
                    shares.Add(v / m3);
                }
                Console.WriteLine($"INFO  AV-SW7 {map}, size {size}: {told:F0} m³ in the records, {drawn:F0} m³ drawn, {shares.Min():F2} to {shares.Max():F2} of it");
                // the thin pile of a size 1 is mostly its floor (PileFloorM)
                Check(drawn > 0.8 * told && drawn < (size == 1 ? 1.5 : 1.25) * told, "AV-SW7", $"{map}, size {size}: the records tell {told:F0} m³, the drawn piles have {drawn:F0} m³");
            }
        }

        private static void SlideVolumeOrder()
        {
            var most = new int[6];
            for (int half = 8; half <= 45; half++)
                for (byte size = 1; size <= 5; size++)
                {
                    int Snow(byte s, float len) => AvalancheLookRules.VolumeM3(s, len, math.min(half, AvalancheSizeRules.HalfWidthM(s, len)));
                    float from = size == 1 ? SlidePathRules.MinPathM : AvalancheSizeRules.PathM((byte)(size - 1)), to = AvalancheSizeRules.PathM(size);
                    int least = int.MaxValue;
                    most[size] = 0;
                    for (float len = from; len <= to; len += 1f)
                    {
                        least = math.min(least, Snow(size, len));
                        most[size] = math.max(most[size], Snow(size, len));
                    }
                    Check(size == 1 || least >= most[size - 1], "AV-SW7", $"on one width of {2 * half} m a size {size} has {least} m³ and a size {size - 1} up to {most[size - 1]} m³");
                }
            Console.WriteLine($"INFO  AV-SW7 the most snow on a wide slope: {string.Join(" / ", most.Skip(1))} m³");
        }

        private static void SlideWidthShape()
        {
            // a gully, an even slope and a spur, all falling 50 % along +x
            float Mean(Func<float2, float> h, uint seed)
            {
                float2[] path = SlidePathRules.Path(h, float2.zero, 830f);
                float2[] sides = SlideWidthRules.Sides(h, path, 45f, seed);
                float len = SlidePathRules.Length(path);
                Check(sides.All(w => math.all(w <= 45f) && math.all(w >= SlideWidthRules.LeastM)), "AV-SW3", "a side is wider than the slide's half width, or nothing");
                int a = (int)((SlidePathRules.AboveM + 0.3f * len) / SlideWidthRules.StepM), b = (int)((SlidePathRules.AboveM + 0.6f * len) / SlideWidthRules.StepM);
                return sides.Skip(a).Take(b - a).Average(w => 0.5f * (w.x + w.y));
            }
            float gully = 0f, even = 0f, spur = 0f;
            for (uint k = 1; k <= 12; k++)
            {
                gully += Mean(p => 900f - 0.5f * p.x + 0.25f * math.abs(p.y), k) / 12f;
                even += Mean(p => 900f - 0.5f * p.x, k) / 12f;
                spur += Mean(p => 900f - 0.5f * p.x - 0.2f * math.max(0f, math.abs(p.y) - 6f), k) / 12f;
            }
            Console.WriteLine($"INFO  AV-SW3 a size 5 track's half width: {gully:F0} m in a gully, {even:F0} m on an even slope, {spur:F0} m on a spur");
            Check(gully < 0.7f * even && spur > 1.1f * even, "AV-SW3", $"the width does not follow the ground: {gully:F1} / {even:F1} / {spur:F1} m");
            float D(byte size)
            {
                float len = AvalancheSizeRules.PathM(size);
                return SlideWidthRules.DepositM(len - SlidePathRules.ZoneOf(len));
            }
            Check(D(3) > 95f && D(3) <= 112f && D(4) > 145f && D(4) < 170f && D(5) > 215f && D(5) < 245f && D(1) < D(2) && D(2) < D(3), "AV-SW3",
                $"the deposits of size 1 to 5 are {D(1):F0} / {D(2):F0} / {D(3):F0} / {D(4):F0} / {D(5):F0} m long");
            int split = 0, fingersMost = 0;
            for (uint k = 1; k <= 40; k++)
            {
                var toe = new SlideToe { LeftM = 30f, RightM = 36f, DepthM = 45f, Seed = HazardSlideRules.Fmix32(k) };
                float[] back = Enumerable.Range(-60, 133).Select(i => toe.BackM(0.5f * i)).ToArray();
                int fingers = 0;
                float low = back[0], high = back[0];
                bool down = true;
                foreach (float b in back)
                {
                    if (down && b > low + 4f)
                    {
                        fingers++;
                        down = false;
                        high = b;
                    }
                    else if (!down && b < high - 4f)
                    {
                        down = true;
                        low = b;
                    }
                    low = math.min(low, b);
                    high = math.max(high, b);
                }
                fingers += down ? 1 : 0;
                fingersMost = math.max(fingersMost, fingers);
                split += fingers >= 2 ? 1 : 0;
                Check(back.Min() >= 0f && back.Min() < 6f && back.Max() <= toe.DeepestM + 1e-3f, "AV-SW3", $"an end lies {back.Min():F1} to {back.Max():F1} m above the slide's length");
            }
            Check(split >= 30 && fingersMost <= 4, "AV-SW3", $"{split} of 40 large deposits end in fingers, {fingersMost} at most");
        }

        private static void SlideWidthCode()
        {
            // AV-SW4: the row of a save holds whole centimeters
            HostGrid g = AvalancheMaps()[0].g;
            Scan(ref g);
            AvalancheZone z = g.Zones.First(q => q.Size == 5);
            AvalancheZone Saved(AvalancheZone q) => new AvalancheZone
            {
                Release = new float2((int)math.round(q.Release.x * 100f), (int)math.round(q.Release.y * 100f)) / 100f, LengthM = (int)math.round(q.LengthM * 100f) / 100f,
                HalfM = (int)math.round(q.HalfM * 100f) / 100f, Size = q.Size,
            };
            DrawnSlide first = DrawnSlideOf(g, z), saved = DrawnSlideOf(g, Saved(z)), loaded = DrawnSlideOf(g, Saved(Saved(z)));
            Check(saved.Look.Sides.SequenceEqual(loaded.Look.Sides) && saved.Look.Toe.Equals(loaded.Look.Toe) && saved.Look.Key() == loaded.Look.Key(), "AV-SW4", "a slide has another outline after a load");
            float apart = first.Look.Sides.Zip(saved.Look.Sides, (a, b) => math.cmax(math.abs(a - b))).Max();
            Check(first.Look.Seed == saved.Look.Seed && apart < 0.1f, "AV-SW4", $"the slide that was asked and its row differ by {apart:F2} m");
            var bumpy = first.Look;
            bumpy.Sides = first.Look.Sides.Select(w => w + 1f).ToArray();
            Check(bumpy.Key() != first.Look.Key(), "AV-SW4", "a look with other sides keeps its old mesh");

            // AV-SW5
            string dir = Path.Combine(FindRepoRoot(), "mod", "SkiResortMod", "Systems");
            string Read(string file) => File.ReadAllText(Path.Combine(dir, file));
            string sys = Read("SkiMapSlideSystem.cs"), hour = Read("SkiMapSlideSystem.Hour.cs"), test = Read("SkiMapSlideSystem.Test.cs"), warn = Read("SkiMapSlideSystem.Warning.cs"), jobs = Read("SkiAvalancheMapSystem.Jobs.cs"),
                   host = Read("SkiHazardSystem.MapSlide.cs"), path = Read("SkiHazardSystem.Path.cs");
            Check(sys.Contains("live.Sides = MapSlideRules.Cover(h, ref live.Slide, live.Path, live.Snow);") && sys.Contains("m_Rows.AddRange(live.Snow);") && sys.Contains("Sides = live.Sides") &&
                  host.Contains("LookOf(path, s, AvalancheLookRules.SlideNatural, v.Sides)") && path.Contains("look.Sides = sides;") && path.Contains("SlideWidthRules.Toe(sides, len, look.Seed)"), "AV-SW5",
                "a slide of the map is drawn with other sides than it hits with");
            Check(hour.Contains("MapSlideRules.Cover(h, ref s, line, m_Rows);") && test.Contains("MapSlideRules.Cover(map.Ground(), ref s, line, m_Rows);") && warn.Contains("foreach (MapSlideHit h in m_Hits)"), "AV-SW5",
                "the sizes that are asked, or the people that are warned, go by another width");
            Check(jobs.Contains("AvalancheAreaRules.Arrives(ref rows, z, SlideWidthRules.Toe(ref rows, z), c0") && jobs.Contains("return AvalancheAreaRules.Arrives(ref pts, ref rows, z, ref edge, b.a.xz, b.b.xz, b.c.xz, b.d.xz);") && jobs.Contains("Hit.Add(e);") &&
                  host.Contains("HalfWidthM = v.HalfM,"), "AV-SW5", "a building, a road or the debris goes by a corridor again");

            // AV-SW6
            float2[] line = first.Path;
            var into = new List<SlideRow>();
            double best = double.MaxValue;
            for (int k = 0; k < 20; k++)
            {
                into.Clear();
                var sw = System.Diagnostics.Stopwatch.StartNew();
                SlideWidthRules.Rows(g.At, line, SlideWidthRules.Sides(g.At, line, z.HalfM, first.Look.Seed), z.HalfM, into);
                best = Math.Min(best, sw.Elapsed.TotalMilliseconds);
            }
            double mesh = double.MaxValue;
            for (int k = 0; k < 5; k++)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                AvalancheLookRules.Pile(first.Look.Shape, first.Look, first.Look.Seed, 0);
                AvalancheLookRules.Curb(first.Look.Shape, first.Look, first.Look.Seed, p => -1e9f);
                mesh = Math.Min(mesh, sw.Elapsed.TotalMilliseconds);
            }
            Console.WriteLine($"INFO  AV-SW6 the sides and {into.Count} rows of a slide {z.LengthM:F0} m long: {best:F2} ms, its pile and bed {mesh:F0} ms, each once per slide");
            Check(best < 3.0 * CiTimingSlack, "AV-SW6", $"the sides of one slide take {best:F2} ms");
        }
    }
}
