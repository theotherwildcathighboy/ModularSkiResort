// What a slide on a trail hits is what its snow covers (SlideSnow), on the ground of the 14 recorded trails and for sizes 2 to 5.
//   AV-SS1 roads, tracks and paths: nothing beside the drawn snow is hit; what crosses the middle of the track and was hit by a corridor of one
//   width still is, also where the snow is narrower than the gap between two samples; a shed or a bridge over the hit part is enough
//   AV-SS2 lodges, lifts and skiers: the same, and the slide's targets in its middle are the same as before
//   AV-SS4 the avalanche map finds the roads and tracks of a slide of the map by the same rule as the slide itself, and what it finds for a
//   path is all that its largest slide can hit
//   AV-SS3 the game's code asks the snow for every one of them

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
        /// <summary>A slide on a recorded trail as the game aims it (SkiHazardSystem.Path.cs) and draws it.</summary>
        private sealed class TrailSlide
        {
            public string Name;
            public byte Size;
            public float2[] Path, Runout;
            public float LengthM, ReachM;     // ReachM: the corridor of one width, with the size's margin
            public SlideSnow Snow;
            public SlideField Field;
            public SpineFrame Frame;
            public float R(int k, uint salt) => TrailRibbonRules.Hash01((uint)k, salt, (uint)(977 * Size) ^ SlideWidthRules.SeedOf(Path[0]));
            public bool Corridor(float2 p) => HazardSlideRules.PolylineDist2(Runout, p) <= ReachM * ReachM;
            /// <summary>In the last fifth of the slide, with drawn snow within EndCornerM: the drawing rounds the two outer corners of the end more.</summary>
            public bool AtEnd(float2 p) => Field.Locate(p).x - SlidePathRules.AboveM > 0.8f * LengthM && Enumerable.Range(0, 96).Any(i =>
            {
                math.sincos(2f * math.PI * i / 16f, out float sin, out float cos);
                return Field.At(p + (1 + i / 16) / 6f * EndCornerM * new float2(cos, sin)) > 0f;
            });
            public float2 Place(float share, float offM) => Frame.Point(SlidePathRules.AboveM + share * LengthM, offM);
        }

        private static List<TrailSlide> TrailSlides()
        {
            var all = new List<TrailSlide>();
            foreach (SlideSite s in SlideSites())
                for (byte size = 2; size <= 5; size++)
                {
                    float2 release = SlideRelease(s, out _, out _);
                    float2[] path = SlidePathRules.Path(s.Height, release, AvalancheSizeRules.PathM(size));
                    float len = SlidePathRules.Length(path), top = s.Height(path[0]);
                    float[] arc = TrailRules.Arc(path);
                    if (AvalancheSizeRules.MaxSize(len, at => top - s.Height(TrailRules.PointAt(path, arc, at))) < size)
                        continue;
                    TrailRules.DistanceToSpine(s.Shape, release, out _, out float width);
                    float half = SlidePathRules.HalfWidth(AvalancheSizeRules.HalfWidthM(size, len), 0.5f * width);
                    var d = new TrailSlide { Name = $"{s.Map} trail {s.Trail}, size {size}", Size = size, Path = path, LengthM = len, Runout = SlidePathRules.Runout(path), ReachM = half + AvalancheSizeRules.MarginM(size) };
                    d.Snow = SlideSnow.OnTrail(s.Height, path, release, half, size, d.Runout, d.ReachM);
                    SlideLook k = SlideLook.Of(SlidePathRules.AboveM + SlidePathRules.ZoneOf(len), SlidePathRules.AboveM + len);
                    k.Shape = SlidePathRules.Frame(path, half);
                    k.HalfCapM = half / AvalancheSlabRules.DepositFan;
                    k.Seed = SlideWidthRules.SeedOf(release);
                    GameSides(ref k, s.Height, path, half, k.Seed);
                    k.SizeClass = size;
                    d.Field = new SlideField(k);
                    d.Frame = new SpineFrame(k.Shape);
                    all.Add(d);
                }
            return all;
        }

        private const float EndCornerM = 2.5f;
        private const float CornerM = 1f;   // the drawing rounds the corners of the fingers: up to 0.8 m of a hit lies outside its line there

        private static void SlideSnowTests()
        {
            List<TrailSlide> slides = TrailSlides();
            Check(slides.Count >= 30 && slides.Any(d => d.Size == 5) && slides.Count(d => d.Size == 2) >= 12, "AV-SS1", $"only {slides.Count} slides run on the recorded trails");
            SlideSnowRoads(slides);
            SlideSnowThings(slides);
            SlideSnowCode();
            foreach ((string map, HostGrid grid) in AvalancheMaps())
                SlideSnowMap(map, grid);
            TrailSlide big = slides.Where(d => d.Size == 5).OrderByDescending(d => d.LengthM).First();
            SlideSite on = SlideSites().First(s => big.Name.StartsWith($"{s.Map} trail {s.Trail},", StringComparison.Ordinal));
            double make = double.MaxValue, ask = double.MaxValue;
            for (int k = 0; k < 20; k++)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                SlideSnow snow = SlideSnow.OnTrail(on.Height, big.Path, big.Path[0], big.ReachM - AvalancheSizeRules.MarginM(5), 5, big.Runout, big.ReachM);
                make = Math.Min(make, sw.Elapsed.TotalMilliseconds);
                sw.Restart();
                for (int i = 0; i < 1000; i++)
                    snow.Hits(big.Place(0.001f * i, 10f));
                ask = Math.Min(ask, sw.Elapsed.TotalMilliseconds);
            }
            Console.WriteLine($"INFO  AV-SS1 the snow of a size 5 slide {big.LengthM:F0} m long is made in {make:F2} ms, 1000 places are asked in {ask:F2} ms, once per slide");
            Check(make < 5.0 * CiTimingSlack && ask < 20.0 * CiTimingSlack, "AV-SS1", $"making the snow takes {make:F2} ms, 1000 places {ask:F2} ms");
        }

        private static void SlideSnowRoads(List<TrailSlide> slides)
        {
            const int n = HazardWorldRules.EdgeSamples, last = n - 1;
            int before = 0, after = 0, beside = 0, fresh = 0, freshBeside = 0, middle = 0, middleLost = 0, plainLost = 0, moved = 0, order = 0;
            int part = 0, shedNow = 0, shedThen = 0, deckNow = 0, deckThen = 0, halfShed = 0;
            var hit = new bool[n];
            foreach (TrailSlide d in slides)
                for (int k = 0; k < 300; k++)
                {
                    // a straight edge, 40 to 320 m long, at any angle around the slide
                    float share = d.R(k, 1u), off = 1.3f * d.ReachM * (2f * d.R(k, 2u) - 1f);
                    float2 mid = d.Place(share, off);
                    math.sincos(2f * math.PI * d.R(k, 3u), out float sin, out float cos);
                    float2 way = new float2(cos, sin), a = mid - (20f + 140f * d.R(k, 4u)) * way, b = mid + (20f + 140f * d.R(k, 5u)) * way;
                    float3 At(float t) => new float3(math.lerp(a.x, b.x, t), 0f, math.lerp(a.y, b.y, t));
                    float3[] samples = Enumerable.Range(0, n).Select(i => At(i / (float)last)).ToArray(), was = (float3[])samples.Clone();
                    bool then = was.Any(p => d.Corridor(p.xz)), plain = was.Any(p => d.Snow.Hits(p.xz));
                    HazardWorldRules.HitSamples(samples, At, d.Snow.Hits, hit);
                    bool now = hit.Any(h => h);
                    float length = math.distance(a, b), deepest = float.NegativeInfinity;
                    bool crossesMiddle = false;
                    int places = (int)math.ceil(length / 2f);
                    for (int i = 0; i <= places; i++)
                    {
                        float2 p = math.lerp(a, b, i / (float)places);
                        deepest = math.max(deepest, d.Field.At(p));
                        float down = d.Field.Locate(p).x - SlidePathRules.AboveM;
                        crossesMiddle |= down > SlidePathRules.ZoneOf(d.LengthM) + 5f && down < d.LengthM - SlideWidthRules.DepositM(d.LengthM) && HazardSlideRules.PolylineDist2(d.Path, p) < 4f;
                    }
                    for (int i = 0; i < n; i++)
                        if (hit[i])
                            deepest = math.max(deepest, d.Field.At(samples[i].xz));   // the grid of 2 m can miss a corner
                    before += then ? 1 : 0;
                    after += now ? 1 : 0;
                    fresh += now && !then ? 1 : 0;
                    beside += now && deepest < -CornerM ? 1 : 0;
                    freshBeside += then && deepest < -CornerM ? 1 : 0;
                    middle += then && crossesMiddle ? 1 : 0;
                    middleLost += then && crossesMiddle && !now ? 1 : 0;
                    plainLost += then && crossesMiddle && !plain ? 1 : 0;
                    moved += samples.Where((p, i) => math.any(p != was[i])).Count();
                    for (int i = 0; i < last; i++)
                        order += math.dot(samples[i + 1].xz - samples[i].xz, way) > 0f && math.all(samples[0] == was[0]) && math.all(samples[last] == was[last]) ? 0 : 1;
                    if (!now)
                        continue;
                    // a shed, then a bridge, over the hit part of the road and nowhere else
                    float from = float.MaxValue, to = float.MinValue;
                    for (int i = 0; i <= places; i++)
                        if (d.Snow.Hits(math.lerp(a, b, i / (float)places)))
                        {
                            from = math.min(from, i / (float)places);
                            to = math.max(to, i / (float)places);
                        }
                    if (from > to || (to - from) * length < 6f || from < 0.05f || to > 0.95f)
                        continue;   // cut at an end of the edge: the neighbor edge has the rest
                    part++;
                    from -= 3f / length;
                    to += 3f / length;
                    var sheds = new[] { new ShedBand { Spine = new[] { At(from), At(to) }, Half = 6f } };
                    bool[] corridor = was.Select(p => d.Corridor(p.xz)).ToArray();
                    var flat = new float[n];
                    RoadEdgeFate Fate(float3[] line, bool[] inside, ShedBand[] over)
                    {
                        HazardWorldRules.CountSamples(line, inside, over, flat, out int i, out int u, out int r);
                        return HazardWorldRules.EdgeFate(false, i, u, r);
                    }
                    float3[] Deck(float3[] line) => line.Select(p =>
                    {
                        float t = math.dot(p.xz - a, way) / length;
                        return new float3(p.x, t >= from && t <= to ? 30f : 0f, p.z);
                    }).ToArray();
                    shedNow += Fate(samples, hit, sheds) == RoadEdgeFate.Shed ? 1 : 0;
                    shedThen += Fate(was, corridor, sheds) == RoadEdgeFate.Debris ? 0 : 1;
                    deckNow += Fate(Deck(samples), hit, null) == RoadEdgeFate.Bridge ? 1 : 0;
                    deckThen += Fate(Deck(was), corridor, null) == RoadEdgeFate.Debris ? 0 : 1;
                    // a shed that leaves out the first hit sample protects nothing
                    int first = Array.IndexOf(hit, true);
                    float t0 = math.dot(samples[first].xz - a, way) / length + 8f / length;
                    if (t0 < to)
                        halfShed += Fate(samples, hit, new[] { new ShedBand { Spine = new[] { At(t0), At(to) }, Half = 6f } }) == RoadEdgeFate.Debris ? 0 : 1;
                }
            Console.WriteLine($"INFO  AV-SS1 {slides.Count} slides on 14 trails: {before} of {300 * slides.Count} edges hit by the corridor ({freshBeside} beside the snow), {after} by the snow ({fresh} new); " +
                              $"{middle} cross the middle of the track, {plainLost} of them between two samples ({moved} samples moved); over the hit part of {part} edges a shed is enough on {shedNow} " +
                              $"(corridor: {shedThen}), a bridge on {deckNow} ({deckThen})");
            Check(beside == 0 && after > 500, "AV-SS1", $"{beside} of {after} edges are hit beside the drawn snow");
            Check(middle > 300 && middleLost == 0, "AV-SS1", $"{middleLost} of {middle} edges across the middle of the track are not hit any more");
            Check(plainLost > 0 && moved > 0 && order == 0, "AV-SS1", $"FAULT FIXTURE: fixed samples miss {plainLost} edges across the track; {order} edges have their samples out of order or a moved end");
            Check(fresh <= 0.05f * after, "AV-SS1", $"{fresh} of {after} edges are hit that the corridor left alone");
            Check(part > 200 && shedNow == part && deckNow == part, "AV-SS1", $"over the hit part of {part} edges a shed protects {shedNow} and a bridge {deckNow}");
            Check(shedThen < 0.8f * part && deckThen < 0.8f * part, "AV-SS1", $"FAULT FIXTURE: by the full width a shed over the hit part protects {shedThen} of {part}, a bridge {deckThen}");
            Check(halfShed == 0, "AV-SS1", $"{halfShed} edges are spared by a shed that covers only a part of the hit stretch");
        }

        private struct Tally
        {
            public int Before, BesideBefore, After, Beside, Fresh, Middle, Lost, InSnow, InSnowLost;

            public void Add(bool then, bool now, float deepest, bool middle)
            {
                bool beside = deepest < -CornerM, inSnow = deepest > 1.5f;
                InSnow += then && inSnow ? 1 : 0;
                InSnowLost += then && inSnow && !now ? 1 : 0;
                Before += then ? 1 : 0;
                BesideBefore += then && beside ? 1 : 0;
                After += now ? 1 : 0;
                Beside += now && beside ? 1 : 0;
                Fresh += now && !then ? 1 : 0;
                Middle += then && middle ? 1 : 0;
                Lost += then && middle && !now ? 1 : 0;
            }

            public override string ToString() => $"{Before} hit by the corridor ({BesideBefore} beside the snow), {After} by the snow, {Middle} in the middle of the track";
        }

        private static void SlideSnowThings(List<TrailSlide> slides)
        {
            Tally houses = default, lifts = default, skiers = default;
            int targets = 0, targetsLost = 0, spared = 0;
            foreach (TrailSlide d in slides)
            {
                float toDeposit = d.LengthM - SlideWidthRules.DepositM(d.LengthM);
                bool Middle(float2 p)
                {
                    float down = d.Field.Locate(p).x - SlidePathRules.AboveM;
                    return d.Field.At(p) > 0f && down < toDeposit && HazardSlideRules.PolylineDist2(d.Path, p) < 4f;
                }
                // lodges of 24 x 14 m, in groups of eight: the slide takes the nearest ones, as many as its size may
                int most = AvalancheSizeRules.Buildings(d.Size);
                for (int group = 0; group < 60; group++)
                {
                    var dist2 = new float[8];
                    var then = new bool[8];
                    var now = new bool[8];
                    for (int j = 0; j < 8; j++)
                    {
                        int k = 8 * group + j;
                        float2 m = d.Place(1.1f * d.R(k, 11u) - 0.05f, 1.4f * d.ReachM * (2f * d.R(k, 12u) - 1f));
                        math.sincos(2f * math.PI * d.R(k, 13u), out float sin, out float cos);
                        float2 u = new float2(cos, sin) * 12f, v = new float2(-sin, cos) * 7f;
                        then[j] = HazardSlideRules.QuadInCorridor(d.Runout, d.ReachM, m - u - v, m + u - v, m + u + v, m - u + v);
                        now[j] = d.Snow.Hits(m - u - v, m + u - v, m + u + v, m - u + v);
                        dist2[j] = HazardSlideRules.PolylineDist2(d.Runout, m);
                        float deepest = float.NegativeInfinity;
                        for (int a = -12; a <= 12; a++)
                            for (int b = -7; b <= 7; b++)
                                deepest = math.max(deepest, d.Field.At(m + a / 12f * u + b / 7f * v));
                        for (int i = 0; now[j] && deepest < -CornerM && i < 97 * 57; i++)
                        {
                            float2 q = m + (i % 97 / 48f - 1f) * u + (i / 97 / 28f - 1f) * v;
                            if (d.Snow.Hits(q) && d.AtEnd(q))
                                deepest = -CornerM;
                        }
                        houses.Add(then[j], now[j], deepest, Middle(m));
                    }
                    int[] Take(bool[] hit)
                    {
                        int[] at = Enumerable.Range(0, 8).Where(j => hit[j]).ToArray();
                        return HazardSlideRules.Targets(at.Select(_ => true).ToArray(), at.Select(j => dist2[j]).ToArray(), at.Length, most).Select(i => at[i]).ToArray();
                    }
                    int[] was = Take(then), are = Take(now);
                    targets += was.Length;
                    spared += was.Count(j => !now[j]);
                    targetsLost += was.Count(j => now[j] && !are.Contains(j));
                }
                for (int k = 0; k < 300; k++)
                {
                    float2 m = d.Place(1.1f * d.R(k, 21u) - 0.05f, 1.5f * d.ReachM * (2f * d.R(k, 22u) - 1f));
                    math.sincos(2f * math.PI * d.R(k, 23u), out float sin, out float cos);
                    float2 way = new float2(cos, sin), a = m - 500f * d.R(k, 24u) * way, b = m + (50f + 400f * d.R(k, 25u)) * way;
                    float deepest = float.NegativeInfinity;
                    bool middle = false;
                    for (float s = 0f; s <= math.distance(a, b); s += 0.25f)
                    {
                        deepest = math.max(deepest, d.Field.At(a + s * way));
                        middle |= Middle(a + s * way);
                    }
                    lifts.Add(HazardSlideRules.ChordInCorridor(d.Runout, d.ReachM, a, b), d.Snow.Under(a, b), deepest, middle);
                }
                for (int k = 0; k < 2000; k++)
                {
                    float2 p = d.Place(1.1f * d.R(k, 31u) - 0.05f, 1.3f * d.ReachM * (2f * d.R(k, 32u) - 1f));
                    skiers.Add(d.Corridor(p), d.Snow.Hits(p), d.Field.At(p), Middle(p));
                }
            }
            Console.WriteLine($"INFO  AV-SS2 lodges: {houses}; {targets} targets before, {spared} of them stand beside the snow");
            Console.WriteLine($"INFO  AV-SS2 lifts: {lifts}");
            Console.WriteLine($"INFO  AV-SS2 skiers: {skiers}");
            foreach ((string what, Tally t) in new[] { ("lodges", houses), ("lifts", lifts), ("skiers", skiers) })
            {
                Check(t.Beside == 0 && t.After > 500, "AV-SS2", $"{t.Beside} of {t.After} {what} are hit beside the drawn snow");
                Check(t.Fresh == 0, "AV-SS2", $"{t.Fresh} {what} are hit that were safe before");
                Check(t.Middle > 100 && t.Lost == 0, "AV-SS2", $"{t.Lost} of {t.Middle} {what} in the middle of the track are not hit any more");
                Check(t.InSnow > 500 && t.InSnowLost == 0, "AV-SS2", $"{t.InSnowLost} of {t.InSnow} {what} well inside the snow are not hit any more");
                Check(t.BesideBefore > 0.05f * t.Before, "AV-SS2", $"FAULT FIXTURE: the corridor hits only {t.BesideBefore} of {t.Before} {what} beside the snow");
            }
            Check(targetsLost == 0 && targets > 1000 && spared > 0, "AV-SS2", $"{targetsLost} of {targets} targets in the snow are no targets any more");
        }

        /// <summary>A road's curve as the game keeps it.</summary>
        private struct HostEdge : INetEdge
        {
            public float2 A, B, C, D;
            public float UpM;

            public float3 At(float t)
            {
                float s = 1f - t;
                float2 p = s * s * s * A + 3f * s * s * t * B + 3f * s * t * t * C + t * t * t * D;
                return new float3(p.x, UpM, p.y);
            }

            public float OverM(float3 p) => UpM;
        }

        /// <summary>What the map found with nine fixed points on an edge, and no more.</summary>
        private static byte NinePoints<P>(ref P pts, ref HostRows rows, in AvalancheZone z, in HostEdge e) where P : struct, IZonePoints
        {
            const int last = HazardWorldRules.EdgeSamples - 1;
            SlideToe toe = z.RowCount == 0 ? default : SlideWidthRules.Toe(ref rows, z);
            var tally = new HazardWorldRules.DeckTally();
            for (int i = 0; i <= last; i++)
            {
                float2 p = e.At(i / (float)last).xz;
                tally.Add(i == 0 || i == last, z.Size, z.RowCount == 0 ? AvalancheAreaRules.Arrives(ref pts, z, p) : AvalancheAreaRules.Arrives(ref rows, z, toe, p), e.UpM);
            }
            return tally.Arrives;
        }

        private static void SlideSnowMap(string map, HostGrid g)
        {
            Scan(ref g);
            List<AvalancheZone> large = g.Zones.Where(q => q.Size >= 3).ToList();
            var all = new HostPoints { A = g.Points.ToArray() };
            int slides = 0, edges = 0, slideHits = 0, mapHits = 0, differ = 0, nine = 0, lost = 0, path = 0, pathNine = 0, pathLost = 0, pathLess = 0, scanMissed = 0;
            for (int n = 0; n < 60; n++)
            {
                AvalancheZone z = large[n * (large.Count - 1) / 59];
                for (byte size = 3; size <= z.Size; size++)
                {
                    AvalancheZone s = MapSlideRules.SlideOn(z, size);
                    DrawnSlide d = DrawnSlideOf(g, s);
                    var line = new List<float3>();
                    AvalancheZone laid = s;
                    MapSlideRules.Lay(g.At, ref laid, line);
                    var pts = new HostPoints { A = line.ToArray() };
                    AvalancheZone zone = d.Zone;
                    zone.From = 0;
                    zone.Count = pts.A.Length;
                    var snow = new SlideSnow(d.Zone, d.Rows.A);
                    slides++;
                    for (int k = 0; k < 250; k++)
                    {
                        float R(uint salt) => TrailRibbonRules.Hash01((uint)k, salt, d.Look.Seed + size);
                        float2 mid = d.Frame.Point(SlidePathRules.AboveM + R(1u) * zone.LengthM, 1.5f * zone.HalfM * (2f * R(2u) - 1f));
                        math.sincos(2f * math.PI * R(3u), out float sin, out float cos);
                        float2 way = new float2(cos, sin), side = new float2(-sin, cos);
                        float a = 15f + 170f * R(4u), b = 15f + 170f * R(5u);
                        var e = new HostEdge { A = mid - a * way, D = mid + b * way };
                        e.B = math.lerp(e.A, e.D, 0.33f) + 0.35f * a * (2f * R(6u) - 1f) * side;
                        e.C = math.lerp(e.A, e.D, 0.67f) + 0.35f * b * (2f * R(7u) - 1f) * side;
                        // the slide itself (SkiHazardSystem.Roads.cs)
                        const int count = HazardWorldRules.EdgeSamples;
                        var hit = new bool[count];
                        float3[] samples = Enumerable.Range(0, count).Select(i => e.At(i / (count - 1f))).ToArray();
                        HazardWorldRules.HitSamples(samples, e.At, snow.Hits, hit);
                        bool slide = hit.Any(h => h);
                        byte asked = AvalancheAreaRules.Arrives(ref pts, ref d.Rows, zone, ref e, e.A, e.B, e.C, e.D), was = NinePoints(ref pts, ref d.Rows, zone, e);
                        edges++;
                        slideHits += slide ? 1 : 0;
                        mapHits += asked != 0 ? 1 : 0;
                        nine += was != 0 ? 1 : 0;
                        differ += slide != (asked != 0) ? 1 : 0;
                        lost += was > asked ? 1 : 0;
                        if (size != z.Size)
                            continue;
                        // the scan's own answer for the path, before a slide is known
                        HostRows none = default;
                        byte scan = AvalancheAreaRules.Arrives(ref all, ref none, z, ref e, e.A, e.B, e.C, e.D), scanNine = NinePoints(ref all, ref none, z, e);
                        path += scan != 0 ? 1 : 0;
                        pathNine += scanNine != 0 ? 1 : 0;
                        pathLost += scanNine > scan ? 1 : 0;
                        pathLess += scan == 0 && slide ? 1 : 0;
                        scanMissed += scanNine == 0 && slide ? 1 : 0;
                    }
                }
            }
            Console.WriteLine($"INFO  AV-SS4 {map}: {slides} slides, {edges} edges: the slide hits {slideHits}, the map finds {mapHits} ({nine} with nine fixed points), {differ} differ; " +
                              $"for the paths alone {path} ({pathNine}), of the slide's hits {pathLess} are missing ({scanMissed})");
            Check(slideHits > 1000 && differ == 0, "AV-SS4", $"{map}: the slide and the map disagree on {differ} of {edges} edges");
            Check(lost == 0 && pathLost == 0, "AV-SS4", $"{map}: {lost} edges of a slide and {pathLost} of a path were found by the nine points and are not any more, or with a smaller size");
            Check(mapHits - nine > 50, "AV-SS4", $"FAULT FIXTURE: {map}: nine fixed points miss only {mapHits - nine} edges");
        }

        private static void SlideSnowCode()
        {
            string dir = Path.Combine(FindRepoRoot(), "mod", "SkiResortMod", "Systems");
            string Read(string file) => File.ReadAllText(Path.Combine(dir, file));
            string path = Read("SkiHazardSystem.Path.cs"), roads = Read("SkiHazardSystem.Roads.cs"), tracks = Read("SkiHazardSystem.Tracks.cs"), deck = Read("SkiHazardSystem.Deck.cs"), map = Read("SkiHazardSystem.MapSlide.cs");
            const string hits = "HazardWorldRules.HitSamples(samples, t => MathUtils.Position(b, t), m.Snow.Hits, inSnow);";
            Check(roads.Contains(hits) && tracks.Contains(hits) && !roads.Contains("m.HalfWidthM,") && !tracks.Contains("m.HalfWidthM"), "AV-SS3", "a road, a track or a path is hit by another shape than the snow");
            string scan = Read("SkiHazardSystem.Slide.cs"), day = Read("SkiHazardSystem.Daytime.cs"), carriers = Read("SkiCarrierSystem.Slide.cs");
            Check(scan.Contains("if (!m.Snow.Hits(c0, c1, c2, c3))") && scan.Contains("return stationHit || m.Snow.Under(c.xy, c.zw);") && scan.Contains("HazardSlideRules.FateOf(b.Ours, b.Sign, b.Owned, b.Station") &&
                  day.Contains("SkiersInSnow(trail, m.Snow)") && day.Contains("SkiersInSnow(t, m.Snow)") && day.Contains("Snow = m.Snow,") && carriers.Contains("if (!req.Snow.Hits(c.LastPos.xz))") && carriers.Contains("snow.Hits(c.LastPos.xz)") &&
                  new[] { scan, day, carriers }.All(t => !t.Contains("InCorridor(")), "AV-SS3", "a lodge, a lift or a skier is hit by another shape than the snow");
            Check(path.Contains("SlideSnow.Work work = SnowWork(a.M, h);") && path.Contains("a.M.Snow = work.Snow;") && path.Contains("SlidePathRules.Saved(h, m.Slide.Release, m.Slide.LengthM)") && path.Contains("m.Slide.HalfWidthM, m.Slide.m_Size, m.Runout") && deck.Contains("m.Snow = SnowOf(m);") &&
                  map.Contains("Snow = new SlideSnow(v.Zone, v.Rows)") && Read("SkiMapSlideSystem.cs").Contains("Zone = live.Slide, Rows = live.Snow"), "AV-SS3",
                "the snow that hits is not made from the slide's record, or a slide of the map does not hand over its own rows");
        }
    }
}
