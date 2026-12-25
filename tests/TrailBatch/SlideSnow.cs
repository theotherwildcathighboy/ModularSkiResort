// What a slide on a trail hits is what its snow covers (SlideSnow), on the ground of the 14 recorded trails and for sizes 2 to 5.
//   AV-SS1 roads, tracks and paths: nothing beside the drawn snow is hit; what crosses the middle of the track and was hit by a corridor of one
//   width still is, also where the snow is narrower than the gap between two samples; a shed or a bridge over the hit part is enough
//   AV-SS2 the game's code asks the snow for every one of them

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

        private const float CornerM = 1f;   // the drawing rounds the corners of the fingers: up to 0.8 m of a hit lies outside its line there

        private static void SlideSnowTests()
        {
            List<TrailSlide> slides = TrailSlides();
            Check(slides.Count >= 30 && slides.Any(d => d.Size == 5) && slides.Count(d => d.Size == 2) >= 12, "AV-SS1", $"only {slides.Count} slides run on the recorded trails");
            SlideSnowRoads(slides);
            SlideSnowCode();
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

        private static void SlideSnowCode()
        {
            string dir = Path.Combine(FindRepoRoot(), "mod", "SkiResortMod", "Systems");
            string Read(string file) => File.ReadAllText(Path.Combine(dir, file));
            string path = Read("SkiHazardSystem.Path.cs"), roads = Read("SkiHazardSystem.Roads.cs"), tracks = Read("SkiHazardSystem.Tracks.cs"), deck = Read("SkiHazardSystem.Deck.cs"), map = Read("SkiHazardSystem.MapSlide.cs");
            const string hits = "HazardWorldRules.HitSamples(samples, t => MathUtils.Position(b, t), m.Snow.Hits, inSnow);";
            Check(roads.Contains(hits) && tracks.Contains(hits) && !roads.Contains("m.HalfWidthM,") && !tracks.Contains("m.HalfWidthM"), "AV-SS2", "a road, a track or a path is hit by another shape than the snow");
            Check(path.Contains("m.Snow = SnowOf(m);") && path.Contains("SlidePathRules.Saved(h, m.Slide.Release, m.Slide.LengthM)") && path.Contains("m.Slide.HalfWidthM, m.Slide.m_Size, m.Runout") && deck.Contains("m.Snow = SnowOf(m);") &&
                  map.Contains("Snow = new SlideSnow(v.Zone, v.Rows)") && Read("SkiMapSlideSystem.cs").Contains("Zone = live.Slide, Rows = live.Snow"), "AV-SS2",
                "the snow that hits is not made from the slide's record, or a slide of the map does not hand over its own rows");
        }
    }
}
