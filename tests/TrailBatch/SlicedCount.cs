// The count of what a slide reaches: in small parts and with less work, the answer is the one of the whole count.
//   AV-LC1 Span looks at fewer places of a trail and finds the same stretch as a look at every place (SpanOfAll)
//   AV-LC2 a slide's sides and rows, made in parts, are bit for bit the ones made at once (SidesAtOnce, RowsAtOnce)
//   AV-LC3 the cheap circle test never leaves out a building or a road that the exact tests take
//   AV-LC4 a count that stops after any part, at any time, does every part once and in order, and gives the answer of All
//   AV-LC6 the box of the slide, and the rows near a line, give the lifts of a look at every piece of the runout and at every row
//   AV-LC5 the game's slices and its count at once walk the same steps, and a slice keeps nothing that another count could change

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static void SlicedCountTests()
        {
            List<TrailSlide> slides = TrailSlides();
            CountSpans(slides);
            CountSnow(slides);
            CountCircles(slides);
            CountLifts(slides);
            CountSlices(slides);
            CountCode();
        }

        // ------------------------------------------------------------------------------------------------ AV-LC1

        /// <summary>The whole look: every 2 m of the trail against the whole path.</summary>
        private static bool SpanOfAll(TrailShape trail, float2[] path, float halfM, out float fromM, out float toM)
        {
            fromM = float.PositiveInfinity;
            toM = float.NegativeInfinity;
            float[] arc = TrailRules.Arc(trail.Pos);
            float len = arc[arc.Length - 1];
            int j = 0;
            for (float s = 0f; ; s = math.min(len, s + 2f))
            {
                while (j + 2 < trail.Count && arc[j + 1] < s)
                    j++;
                float t = math.saturate((s - arc[j]) / math.max(1e-4f, arc[j + 1] - arc[j]));
                float2 p = math.lerp(trail.Pos[j], trail.Pos[j + 1], t);
                float reach = halfM + math.max(0f, 0.5f * math.lerp(trail.Width[j], trail.Width[j + 1], t) - SlidePathRules.TouchM);
                if (HazardSlideRules.PolylineDist2(path, p) <= reach * reach)
                {
                    fromM = math.min(fromM, s);
                    toM = math.max(toM, s);
                }
                if (s >= len)
                    break;
            }
            if (!(toM >= fromM))
                return false;
            if (toM - fromM < 2f)
            {
                fromM = math.max(0f, fromM - 1f);
                toM = math.min(len, toM + 1f);
            }
            return true;
        }

        /// <summary>A trail around the slide: it starts somewhere near it and wanders, with points at uneven distances and an uneven width.</summary>
        private static TrailShape TrailNear(TrailSlide d, int k)
        {
            int n = 2 + (int)(40f * d.R(k, 11u));
            var s = new TrailShape(n);
            float2 at = d.Place(d.R(k, 12u), 400f * (2f * d.R(k, 13u) - 1f) * d.R(k, 14u));
            float way = 2f * math.PI * d.R(k, 15u), wide = 5f + 60f * d.R(k, 16u);
            for (int i = 0; i < n; i++)
            {
                s.Pos[i] = at;
                s.Width[i] = wide * (0.5f + d.R(100 * k + i, 17u));
                way += 1.2f * (d.R(100 * k + i, 18u) - 0.5f);
                float step = d.R(100 * k + i, 19u) < 0.05f ? 0f : 60f * d.R(100 * k + i, 20u);   // two points in one place too
                math.sincos(way, out float sin, out float cos);
                at += step * new float2(cos, sin);
            }
            return s;
        }

        private static void CountSpans(List<TrailSlide> slides)
        {
            int reached = 0, missed = 0, differ = 0;
            double now = 0, all = 0;
            foreach (TrailSlide d in slides)
            {
                float half = d.ReachM - AvalancheSizeRules.MarginM(d.Size);
                var shapes = SlideSites().Where(s => d.Name.StartsWith(s.Map + " ", StringComparison.Ordinal)).Select(s => s.Shape).Concat(Enumerable.Range(0, 250).Select(k => TrailNear(d, k))).ToList();
                foreach (TrailShape shape in shapes)
                {
                    long t0 = Stopwatch.GetTimestamp();
                    bool a = SlidePathRules.Span(shape, d.Path, half, out float from, out float to);
                    long t1 = Stopwatch.GetTimestamp();
                    bool b = SpanOfAll(shape, d.Path, half, out float from2, out float to2);
                    now += (t1 - t0) * 1000.0 / Stopwatch.Frequency;
                    all += (Stopwatch.GetTimestamp() - t1) * 1000.0 / Stopwatch.Frequency;
                    differ += a != b || (a && (from != from2 || to != to2)) ? 1 : 0;
                    reached += b ? 1 : 0;
                    missed += b ? 0 : 1;
                }
            }
            Console.WriteLine($"INFO  AV-LC1 {reached + missed} trails around {slides.Count} slides, {reached} reached: {now:F1} ms, with a look at every place {all:F1} ms");
            Check(reached > 1000 && missed > 1000, "AV-LC1", $"only {reached} trails are reached and {missed} missed");
            Check(differ == 0, "AV-LC1", $"{differ} of {reached + missed} trails get another stretch than with a look at every place");
        }

        // ------------------------------------------------------------------------------------------------ AV-LC2

        /// <summary>The sides made in one go.</summary>
        private static float2[] SidesAtOnce(Func<float2, float> h, float2[] path, float halfM, uint seed)
        {
            float OfGround(float2 p, float y, float2 way, float reachM)
            {
                float rise = 0.5f * ((h(p + 0.6f * reachM * way) - y) / (0.6f * reachM) + (h(p + 1.2f * reachM * way) - y) / (1.2f * reachM));
                if (!math.isfinite(rise))
                    return 1f;
                return rise > 0f ? math.lerp(1f, SlideWidthRules.GullyFactor, math.saturate(rise / SlideWidthRules.GullyGrade)) : math.lerp(1f, SlideWidthRules.OpenFactor, math.saturate(-rise / SlideWidthRules.OpenGrade));
            }
            float Smooth(float t)
            {
                t = math.saturate(t);
                return t * t * (3f - 2f * t);
            }
            const float step = SlideWidthRules.StepM;
            var f = new SpineFrame(SlidePathRules.Frame(path, halfM));
            int n = (int)math.ceil(f.LengthM / step) + 1;
            float len = SlidePathRules.Length(path), zone = SlidePathRules.ZoneOf(len), deposit = SlideWidthRules.DepositM(len - zone), head = len - deposit;
            float fan = math.clamp(0.35f * (head - zone), 6f, 60f), reach = math.max(12f, halfM), scale = SlideWidthRules.Scale(halfM);
            var ground = new float2[n];
            var most = new float2[n];
            for (int i = 0; i < n; i++)
            {
                float at = i * step;
                float2 t = f.Tangent(at), p = f.Point(at, 0f), right = new float2(t.y, -t.x);
                float y = h(p);
                ground[i] = new float2(OfGround(p, y, -right, reach), OfGround(p, y, right, reach));
                float2 a = f.Tangent(at - 12f), b = f.Tangent(at + 12f);
                float turn = math.asin(math.clamp(a.x * b.y - a.y * b.x, -1f, 1f)) / 24f;
                float outer = math.min(SlideWidthRules.BendShare, 0.7f * math.abs(turn) * halfM), inner = 0.85f / math.max(1e-4f, math.abs(turn));
                ground[i] *= turn > 0f ? new float2(1f, 1f + outer) : new float2(1f + outer, 1f);
                most[i] = turn > 0f ? new float2(inner, halfM) : new float2(halfM, inner);
            }
            var sides = new float2[n];
            int k = (int)math.round(SlideWidthRules.GroundSmoothM / step);
            for (int i = 0; i < n; i++)
            {
                float2 g = 0f;
                float w = 0f;
                for (int j = math.max(0, i - k); j <= math.min(n - 1, i + k); j++)
                {
                    float c = 1f + math.cos(math.PI * (j - i) / (k + 1));
                    g += c * ground[j];
                    w += c;
                }
                g /= w;
                float at = math.clamp(i * step - SlidePathRules.AboveM, 0f, len);
                float toTrack = Smooth((at - 0.75f * zone) / math.max(8f, 0.6f * zone)), toDeposit = Smooth((at - (head - fan)) / (1.6f * fan)), own = toTrack * (1f - toDeposit);
                float share = math.lerp(math.lerp(math.lerp(SlideWidthRules.CrownShare, SlideWidthRules.StartShare, math.saturate(at / zone)), SlideWidthRules.TrackShare, toTrack),
                    math.lerp(SlideWidthRules.DepositShare, SlideWidthRules.EndShare, Smooth((at - head) / deposit * 1.4f - 0.4f)), toDeposit);
                float even = Smooth(at / (0.5f * zone));
                float swing = SlideWidthRules.SwingShare * (0.3f + 0.7f * own) * SlideWidthRules.Uneven(at, SlideWidthRules.SwingWaveM * scale, seed ^ 0x5319u);
                for (int s = 0; s < 2; s++)
                {
                    float x = share * math.lerp(1f, g[s], 0.45f + 0.55f * own) * (1f + even * (0.8f + 0.2f * own) * SlideWidthRules.Ragged(at, scale, SlideWidthRules.SideSeed(seed, s))) + (s == 0 ? swing : -swing);
                    x = x < 0.75f ? x : 0.75f + 0.25f * (1f - math.exp(-(x - 0.75f) / 0.25f));
                    sides[i][s] = math.min(halfM * math.max(SlideWidthRules.LeastShare, x), most[i][s]);
                }
                sides[i] = math.clamp(sides[i], math.min(SlideWidthRules.LeastM, halfM), halfM);
            }
            for (int i = 1; i < n; i++)
                sides[i] = math.min(sides[i], sides[i - 1] + SlideWidthRules.SlopeMax * step);
            for (int i = n - 2; i >= 0; i--)
                sides[i] = math.min(sides[i], sides[i + 1] + SlideWidthRules.SlopeMax * step);
            var soft = new float2[n];
            for (int i = 0; i < n; i++)
                soft[i] = 0.25f * sides[math.max(0, i - 1)] + 0.5f * sides[i] + 0.25f * sides[math.min(n - 1, i + 1)];
            return soft;
        }

        /// <summary>The rows made in one go, with the part above the starting line cut off.</summary>
        private static List<SlideRow> RowsAtOnce(Func<float2, float> h, float2[] path, float2[] sides, float halfM, uint seed)
        {
            var rows = new List<SlideRow>();
            SlideWidthRules.Rows(h, path, sides, halfM, rows);
            float lengthM = SlidePathRules.Length(path);
            SlideLook k = SlideLook.Of(SlidePathRules.AboveM + SlidePathRules.ZoneOf(lengthM), SlidePathRules.AboveM + lengthM);
            k.HalfCapM = halfM / AvalancheSlabRules.DepositFan;
            k.Sides = sides;
            float room = halfM + AvalancheSlabRules.WallInsetM, deepest = AvalancheLookRules.CrownArchMaxM * 1.44f + AvalancheLookRules.CrownJagM + AvalancheLookRules.CrownStepShare * room;
            const float step = 0.5f;
            int above = 0;
            for (int i = 0; i < rows.Count && rows[i].AtM < deepest; i++)
            {
                SlideRow r = rows[i];
                float2 Part(float2 edge, float side)
                {
                    float w = math.distance(r.Mid.xz, edge), o = 0f;
                    while (o < w && AvalancheLookRules.CrownAt(side * math.min(w, o + step), room, k, seed) <= SlidePathRules.AboveM + r.AtM)
                        o = math.min(w, o + step);
                    return w > 0f ? math.lerp(r.Mid.xz, edge, o / w) : edge;
                }
                if (AvalancheLookRules.CrownAt(0f, room, k, seed) > SlidePathRules.AboveM + r.AtM)
                    above = i + 1;
                r.Left = Part(r.Left, -1f);
                r.Right = Part(r.Right, 1f);
                rows[i] = r;
            }
            rows.RemoveRange(0, above);
            return rows;
        }

        private static SlideRow[] RowsIn(SlideSnow snow)
        {
            object list = typeof(SlideSnow).GetField("m_Rows", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(snow);
            return (SlideRow[])list.GetType().GetField("A").GetValue(list);
        }

        private static SlideSite SiteOf(TrailSlide d) => SlideSites().First(s => d.Name.StartsWith($"{s.Map} trail {s.Trail},", StringComparison.Ordinal));

        private static void CountSnow(List<TrailSlide> slides)
        {
            int rows = 0, sideDiffers = 0, rowDiffers = 0, trimmed = 0;
            foreach (TrailSlide d in slides)
            {
                SlideSite on = SiteOf(d);
                float half = d.ReachM - AvalancheSizeRules.MarginM(d.Size);
                uint seed = SlideWidthRules.SeedOf(d.Path[0]);
                float2[] once = SidesAtOnce(on.Height, d.Path, half, seed), parts = SlideWidthRules.Sides(on.Height, d.Path, half, seed);
                sideDiffers += once.Length == parts.Length && Enumerable.Range(0, once.Length).All(i => once[i].Equals(parts[i])) ? 0 : 1;
                List<SlideRow> want = RowsAtOnce(on.Height, d.Path, once, half, seed);
                SlideRow[] have = RowsIn(SlideSnow.OnTrail(on.Height, d.Path, d.Path[0], half, d.Size, d.Runout, d.ReachM));   // d.Snow has the half width before the margin was added and taken off
                rowDiffers += want.Count == have.Length && Enumerable.Range(0, want.Count).All(i => want[i].Equals(have[i])) ? 0 : 1;
                rows += have.Length;
                trimmed += SlideWidthRules.RowCount(d.LengthM) - have.Length;
            }
            Check(rows > 3000 && trimmed > 0, "AV-LC2", $"only {rows} rows, {trimmed} of them above the starting line");
            Check(sideDiffers == 0 && rowDiffers == 0, "AV-LC2", $"{sideDiffers} slides have other sides and {rowDiffers} other rows than when they are made at once");
        }

        // ------------------------------------------------------------------------------------------------ AV-LC3

        private static void CountCircles(List<TrailSlide> slides)
        {
            const int n = HazardWorldRules.EdgeSamples;
            int out1 = 0, hit1 = 0, lost1 = 0, out2 = 0, hit2 = 0, lost2 = 0, boxLost = 0;
            var hit = new bool[n];
            foreach (TrailSlide d in slides)
            {
                HazardSlideRules.CorridorBounds(d.Runout, d.ReachM + 5f, out float2 lo, out float2 hi);
                for (int k = 0; k < 400; k++)
                {
                    float2 at = d.Place(1.3f * d.R(k, 31u) - 0.1f, 5f * d.ReachM * (2f * d.R(k, 32u) - 1f) * d.R(k, 33u));
                    math.sincos(2f * math.PI * d.R(k, 34u), out float sin, out float cos);
                    float2 u = new float2(cos, sin), v = new float2(-sin, cos), size = 3f + 70f * new float2(d.R(k, 35u), d.R(k, 36u));
                    float2 c0 = at - size.x * u - size.y * v, c1 = at + size.x * u - size.y * v, c2 = at + size.x * u + size.y * v, c3 = at - size.x * u + size.y * v;
                    HazardSlideRules.Circle(c0, c1, c2, c3, out float2 mid, out float radius);
                    bool near = d.Snow.MayHit(mid, radius), exact = HazardSlideRules.QuadInCorridor(d.Runout, d.ReachM, c0, c1, c2, c3);
                    out1 += near ? 0 : 1;
                    hit1 += d.Snow.Hits(c0, c1, c2, c3) ? 1 : 0;
                    lost1 += !near && exact ? 1 : 0;
                    // a bent road or track
                    float2 a = at, b = at + 200f * d.R(k, 37u) * u, c = b + 100f * (d.R(k, 38u) - 0.5f) * v, e = c + 200f * d.R(k, 39u) * u;
                    float3 At(float t) => new float3(math.lerp(math.lerp(math.lerp(a, b, t), math.lerp(b, c, t), t), math.lerp(math.lerp(b, c, t), math.lerp(c, e, t), t), t), 0f).xzy;
                    float3[] samples = Enumerable.Range(0, n).Select(i => At(i / (n - 1f))).ToArray();
                    HazardWorldRules.HitSamples(samples, At, d.Snow.Hits, hit);
                    bool road = hit.Any(x => x);
                    HazardSlideRules.Circle(a, b, c, e, out mid, out radius);
                    near = d.Snow.MayHit(mid, radius);
                    out2 += near ? 0 : 1;
                    hit2 += road ? 1 : 0;
                    lost2 += road && !near ? 1 : 0;
                    boxLost += road && !HazardSlideRules.CurveInBox(a, b, c, e, lo, hi) ? 1 : 0;
                }
            }
            Console.WriteLine($"INFO  AV-LC3 {400 * slides.Count} buildings: {out1} out by the circle, {hit1} hit; as many roads: {out2} out, {hit2} hit");
            Check(out1 > 1000 && hit1 > 1000 && out2 > 1000 && hit2 > 1000, "AV-LC3", "too few buildings or roads on one side of the circle test");
            Check(lost1 == 0 && lost2 == 0 && boxLost == 0, "AV-LC3", $"the circle leaves out {lost1} buildings and {lost2} roads that the slide hits, the box {boxLost}");
        }

        // ------------------------------------------------------------------------------------------------ AV-LC6

        private struct AllRows : ISlideRows
        {
            public SlideRow[] A;
            public SlideRow this[int i] => A[i];
        }

        /// <summary>The whole look: a line against every piece of the runout, then against every row, and each place on it again against every row.</summary>
        private static bool UnderAll(TrailSlide d, AllRows rows, in AvalancheZone z, in SlideToe toe, float2 a, float2 b, ref int fingers)
        {
            bool near = false;
            for (int i = 0; i + 1 < d.Runout.Length; i++)
                near |= HazardSlideRules.SegSegDist2(d.Runout[i], d.Runout[i + 1], a, b) <= d.ReachM * d.ReachM;
            if (!near)
                return false;
            float far = z.HalfM + SlideWidthRules.StepM, lineM = math.distance(a, b);
            for (int i = 0; i + 1 < rows.A.Length; i++)
            {
                SlideRow p = rows.A[i], q = rows.A[i + 1];
                float2 part = new float2(0f, 1f), mid = 0.25f * (p.Left + p.Right + q.Left + q.Right);
                if (HazardSlideRules.PointSegDist2(p.Mid.xz, a, b) > far * far)
                    continue;
                bool on = true;
                float2[] c = { p.Left, p.Right, q.Right, q.Left };
                for (int k = 0; k < 4 && on; k++)
                {
                    float2 n = new float2(c[k].y - c[(k + 1) % 4].y, c[(k + 1) % 4].x - c[k].x);
                    n *= math.dot(mid - c[k], n) < 0f ? -1f : 1f;
                    float at = math.dot(a - c[k], n), to = math.dot(b - c[k], n);
                    if (at < 0f && to < 0f)
                        on = false;
                    else if (at < 0f)
                        part.x = math.max(part.x, at / (at - to));
                    else if (to < 0f)
                        part.y = math.min(part.y, at / (at - to));
                    on &= part.x <= part.y;
                }
                if (!on)
                    continue;
                if (z.LengthM - q.AtM >= toe.DeepestM)
                    return true;
                fingers++;
                int m = math.max(1, (int)math.ceil((part.y - part.x) * lineM));
                for (int k = 0; k <= m; k++)
                    if (AvalancheAreaRules.Covers(ref rows, z, toe, math.lerp(a, b, math.lerp(part.x, part.y, k / (float)m))))
                        return true;
            }
            return false;
        }

        private static void CountLifts(List<TrailSlide> slides)
        {
            const BindingFlags inside = BindingFlags.NonPublic | BindingFlags.Instance;
            int hit = 0, missed = 0, differ = 0, fingers = 0;
            double now = 0, all = 0, longest = 0;
            foreach (TrailSlide d in slides)
            {
                var rows = new AllRows { A = RowsIn(d.Snow) };
                var zone = (AvalancheZone)typeof(SlideSnow).GetField("m_Zone", inside).GetValue(d.Snow);
                var toe = (SlideToe)typeof(SlideSnow).GetField("m_Toe", inside).GetValue(d.Snow);
                for (int k = 0; k < 900; k++)
                {
                    // a third anywhere around the slide, a third at its end, a third at the edge of its box
                    float2 m = k % 3 == 0 ? d.Place(3f * d.R(k, 51u) - 1f, 1500f * (2f * d.R(k, 52u) - 1f) * d.R(k, 53u)) : k % 3 == 1 ? d.Place(1.04f - 0.1f * d.R(k, 51u), 1.3f * d.ReachM * (2f * d.R(k, 52u) - 1f)) :
                        d.Runout[(int)(d.R(k, 51u) * (d.Runout.Length - 1))] + d.ReachM * (0.98f + 0.04f * d.R(k, 52u)) * (d.R(k, 53u) < 0.5f ? new float2(d.R(k, 54u) < 0.5f ? -1f : 1f, 0f) : new float2(0f, d.R(k, 54u) < 0.5f ? -1f : 1f));
                    math.sincos(2f * math.PI * d.R(k, 55u), out float sin, out float cos);
                    float2 way = new float2(cos, sin), a = m - (k % 2 == 0 ? 400f * d.R(k, 56u) : 0f) * way, b = m + (k % 5 == 0 ? 0f : 5f + 300f * d.R(k, 57u)) * way;
                    d.Snow.Under(a, b);
                    long t0 = Stopwatch.GetTimestamp();
                    bool one = d.Snow.Under(a, b);
                    long t1 = Stopwatch.GetTimestamp();
                    bool two = UnderAll(d, rows, zone, toe, a, b, ref fingers);
                    double ms = (t1 - t0) * 1000.0 / Stopwatch.Frequency;
                    now += ms;
                    longest = Math.Max(longest, ms);
                    all += (Stopwatch.GetTimestamp() - t1) * 1000.0 / Stopwatch.Frequency;
                    differ += one != two ? 1 : 0;
                    hit += two ? 1 : 0;
                    missed += two ? 0 : 1;
                }
            }
            Console.WriteLine($"INFO  AV-LC6 {hit + missed} pieces of lift lines around {slides.Count} slides, {hit} over the snow, {fingers} looks between the fingers: {now:F1} ms, the longest {longest:F3} ms; with a look at everything {all:F1} ms");
            Check(hit > 1000 && missed > 1000 && fingers > 200, "AV-LC6", $"only {hit} lines are over the snow, {missed} beside it, {fingers} looks between the fingers");
            Check(differ == 0, "AV-LC6", $"{differ} of {hit + missed} lines get another answer than with a look at everything");
        }

        // ------------------------------------------------------------------------------------------------ AV-LC4

        /// <summary>A count as the game does it, on a made-up town: the same rules in the same order (SkiHazardSystem.Reach.cs).</summary>
        private static IEnumerator<CountPart> TownCount(TrailSlide d, SlideSite on, List<TrailShape> trails, List<float2[]> houses, List<float4> lines, int waits, List<string> into)
        {
            yield return CountPart.Path;
            float2[] path = SlidePathRules.Path(on.Height, d.Path[0], AvalancheSizeRules.PathM(d.Size));
            float half = d.ReachM - AvalancheSizeRules.MarginM(d.Size);
            for (int i = 0; i < trails.Count; i++)
            {
                yield return CountPart.Trails;
                if (SlidePathRules.Span(trails[i], path, half, out float from, out float to))
                    into.Add($"trail {i} {from:R} {to:R}");
            }
            yield return CountPart.Path;
            var work = new SlideSnow.Work(on.Height, path, path[0], half, d.Size, SlidePathRules.Runout(path), d.ReachM);
            do
                yield return CountPart.Snow;
            while (work.Step());
            for (int i = 0; i < waits; i++)
                yield return CountPart.Wait;
            for (int i = 0; i < houses.Count; i++)
            {
                yield return CountPart.Buildings;
                if (work.Snow.Hits(houses[i][0], houses[i][1], houses[i][2], houses[i][3]))
                    into.Add($"house {i}");
            }
            for (int i = 0; i < lines.Count; i++)
            {
                yield return CountPart.Lifts;
                if (work.Snow.Under(lines[i].xy, lines[i].zw))
                    into.Add($"lift {i}");
            }
        }

        /// <summary>The pieces of a city's lift lines: some over the slide, most far from it.</summary>
        private static List<float4> LinesNear(TrailSlide d, int n) => Enumerable.Range(0, n).Select(k =>
        {
            float2 a = d.Place(d.R(k, 45u), 3000f * (2f * d.R(k, 46u) - 1f) * d.R(k, 47u) * d.R(k, 47u));
            math.sincos(2f * math.PI * d.R(k, 48u), out float sin, out float cos);
            return new float4(a, a + 120f * new float2(cos, sin));
        }).ToList();

        private static void CountSlices(List<TrailSlide> slides)
        {
            int differ = 0, late = 0, found = 0, most = 0, waited = 0, runs = 0;
            foreach (TrailSlide d in slides.Where(s => s.Size >= 3))
            {
                SlideSite on = SiteOf(d);
                var trails = Enumerable.Range(0, 20).Select(k => TrailNear(d, k)).ToList();
                var houses = Enumerable.Range(0, 60).Select(k =>
                {
                    float2 c = d.Place(d.R(k, 41u), 2f * d.ReachM * (2f * d.R(k, 42u) - 1f)), s = 4f + 20f * d.R(k, 43u);
                    return new[] { c - s, c + new float2(s.x, -s.y), c + s, c + new float2(-s.x, s.y) };
                }).ToList();
                List<float4> lines = LinesNear(d, 40);
                var whole = new List<string>();
                SlicedCount.All(TownCount(d, on, trails, houses, lines, 0, whole));
                found += whole.Count;
                for (int run = 0; run < 6; run++)
                {
                    // a clock whose parts take 0 to 0.4 ms, some of them a whole frame
                    var rng = new System.Random(runs++);
                    double clock = 0, longest = 0;
                    double Tick()
                    {
                        double part = run == 0 ? 10.0 : rng.NextDouble() < 0.02 ? 1.5 : 0.4 * rng.NextDouble();
                        longest = Math.Max(longest, part);
                        return clock += part;
                    }
                    var parts = new List<string>();
                    int waits = run % 3;
                    var count = new SlicedCount(TownCount(d, on, trails, houses, lines, waits, parts));
                    int frames = 0;
                    double worst = 0;
                    bool early = false;
                    while (true)
                    {
                        double before = count.SumMs;
                        bool done = count.Run(SlicedCount.BudgetMs, Tick);
                        frames++;
                        worst = Math.Max(worst, count.SumMs - before);
                        if (done)
                            break;
                        early |= parts.Count > whole.Count || count.Done;
                    }
                    late += worst > SlicedCount.BudgetMs + longest + 1e-9 || Math.Abs(worst - count.SliceMaxMs) > 1e-9 || Math.Abs(count.PartMs.Sum() - count.SumMs) > 1e-6 ? 1 : 0;
                    differ += early || !parts.SequenceEqual(whole) || !count.Run(SlicedCount.BudgetMs, Tick) || parts.Count != whole.Count ? 1 : 0;
                    most = Math.Max(most, frames);
                    waited += frames - count.Slices;
                }
            }
            Console.WriteLine($"INFO  AV-LC4 {runs} counts in slices, {found} things found, up to {most} frames for one, {waited} frames of waiting");
            Check(found > 200 && most > 20 && waited > 0, "AV-LC4", $"the town is too small for this test: {found} things, {most} frames");
            Check(differ == 0, "AV-LC4", $"{differ} of {runs} counts in slices give another answer than the whole count");
            Check(late == 0, "AV-LC4", $"in {late} of {runs} counts a frame goes on after its time is used, or the times of the slices do not add up");

            // on this computer: the longest slice of a real count
            TrailSlide big = slides.Where(s => s.Size == 5).OrderByDescending(s => s.LengthM).First();
            SlideSite site = SiteOf(big);
            var near = Enumerable.Range(0, 55).Select(k => TrailNear(big, k)).ToList();
            var none = new List<float2[]>();
            List<float4> lifts = LinesNear(big, 200);
            double slice = double.MaxValue, sum = double.MaxValue;
            string split = "";
            var watch = Stopwatch.StartNew();
            for (int k = 0; k < 30; k++)
            {
                var count = new SlicedCount(TownCount(big, site, near, none, lifts, 0, new List<string>()));
                while (!count.Run(SlicedCount.BudgetMs, () => watch.Elapsed.TotalMilliseconds))
                {
                }
                if (count.SumMs < sum)
                    split = count.PartsText();
                slice = Math.Min(slice, count.SliceMaxMs);
                sum = Math.Min(sum, count.SumMs);
            }
            Console.WriteLine($"INFO  AV-LC4 a size 5 slide {big.LengthM:F0} m long among 55 trails and 200 pieces of lift lines: {sum:F2} ms ({split}), the longest slice {slice:F2} ms");
            Check(slice < 1.0 * CiTimingSlack, "AV-LC4", $"a slice takes {slice:F2} ms on this computer");
        }

        // ------------------------------------------------------------------------------------------------ AV-LC5

        private static void CountCode()
        {
            string Read(string file) => File.ReadAllText(Path.Combine(FindRepoRoot(), "mod", "SkiResortMod", "Systems", file)).Replace("\r\n", "\n");
            string Method(string code, string head)
            {
                int at = code.IndexOf(head, StringComparison.Ordinal), end = at < 0 ? -1 : code.IndexOf("\n        }\n", at, StringComparison.Ordinal);
                return end < 0 ? "" : code.Substring(at, end - at);
            }
            string reach = Read("SkiHazardSystem.Reach.cs"), path = Read("SkiHazardSystem.Path.cs"), system = Read("SkiLoadCountSystem.cs"), burst = Read("SlideReachBurst.cs"), slide = Read("SkiHazardSystem.Slide.cs"), tracks = Read("SkiHazardSystem.Tracks.cs");
            string tick = Method(reach, "internal void CountTick("), once = Method(reach, "private TrailMemo CountReach("), steps = Method(reach, "private IEnumerator<CountPart> ReachSteps("), aim = Method(path, "private IEnumerator<CountPart> AimSteps("),
                take = Method(reach, "private void TakeCount("), copy = Method(reach, "private void CopyCity(");
            Check(tick.Contains("new SlicedCount(ReachSteps(run))") && once.Contains("SlicedCount.All(ReachSteps(run))") && steps.Contains("AimSteps(aim)") && Method(path, "private TrailMemo AimNow(").Contains("SlicedCount.All(AimSteps(aim))"), "AV-LC5",
                "the slices, the count at once and the slide itself do not share their steps");
            string lift = Method(slide, "private static bool LiftHit("), targets = Method(slide, "private bool PathTargets(");
            Check(lift.Contains("m.Snow.Under(c.xy, c.zw)") && steps.Contains("yield return CountPart.Lifts;\n                    if (LiftHit(m, bases[i], tops[i], lines[i], hits))") && targets.Contains("!LiftHit(m, b, m_ChordTops[i], m_Chords[i], destroy)") &&
                  steps.Contains("BuildingTargets(m, found, hits, ") && targets.Contains("BuildingTargets(m, found, destroy, ") && !steps.Contains("m_Chord"), "AV-LC5", "the count and the slide do not close the same lifts, or the lifts are one long part");
            foreach (string own in new[] { "run.Trail != next", "run.Size != size", "run.Version != m_Trails.Version", "run.TerrainKey != terrain", "!run.Release.Equals(m.Release)", "!run.ZoneEnd.Equals(m.ZoneEnd)" })
                Check(tick.Contains(own), "AV-LC5", "a count goes on after a change under it: " + own);
            Check(steps.Length > 0 && aim.Length > 0 && !(steps + aim).Contains("m_PathBuildings") && !(steps + aim).Contains("m_High") && !(steps + aim).Contains("m_Memo") && !(steps + aim).Contains("HeightFunc("), "AV-LC5",
                "a slice keeps a list, a trail's facts or heights that another part of the game changes before the next one");
            Check(take.Contains("l.Path = run.Path;") && !steps.Contains(".State") && tick.IndexOf("TakeCount(run, m)", StringComparison.Ordinal) > tick.IndexOf("run.Work.Run(", StringComparison.Ordinal), "AV-LC5", "the hub sees a count that is not complete");
            Check(once.Contains("m_Run.Trail == trail") && tick.Contains("m_SliceHeights = m_Terrain.GetHeightData(false);") && tick.Contains("EndLoadsWhenOff();"), "AV-LC5", "an older count overwrites the one of the player's order, or a slice reads the heights of an earlier frame");
            int facts = tick.IndexOf("if (m_FactsVersion != m_Trails.Version)\n                    return;", StringComparison.Ordinal);
            Check(facts > 0 && facts < tick.IndexOf("NextCount();", StringComparison.Ordinal), "AV-LC5", "after a trail edit a count runs on the start zone from before it");
            Check(take.Contains("l.SeenTrails = run.Version;") && take.Contains("l.SeenTerrain = run.TerrainKey;") && take.Contains("l.SeenZone = new float4(run.Release, run.ZoneEnd);"), "AV-LC5", "a row does not keep the trails, the ground and the start zone of its count");
            foreach (string test in new[] { "HazardSlideRules.InBox(", "HazardSlideRules.CurveInBox(b.a.xz, b.b.xz, b.c.xz, b.d.xz, " })
                Check(burst.Contains(test) && copy.Contains(test) && (slide + tracks).Contains(test), "AV-LC5", "the job, the copy and the slide do not take the same box: " + test);
            Check(system.Contains("m_Hazards.CityBuildings, Dependency)") && system.IndexOf("m_Hazards.CityRoads", StringComparison.Ordinal) < system.IndexOf("m_Hazards.CityTracks", StringComparison.Ordinal) && copy.Contains("new[] { m_RoadQuery, m_TrackQuery }"), "AV-LC5",
                "the job lists other things of the city, or in another order");
            Check(system.Contains("public const int Interval = 16;"), "AV-LC5", "two slices can come in one drawn frame");
        }
    }
}
