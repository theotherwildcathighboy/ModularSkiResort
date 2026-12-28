// TrailGuideRules (the suggested line of "Keep to"), TB-GL1..TB-GL11: planes, a cliff band with a gap, closed ground, lots, a hollow, uphill,
// no way, no flicker between equal ways, wide turns, three real mountains (guide-ground.txt), the time of a search.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        private static readonly TrailGuideSolver s_Guide = new TrailGuideSolver();

        private static TrailGuideInput GuideOn(Func<float2, float> ground, SlopeBand target, float2 start = default)
        {
            var q = new TrailGuideInput { Start = start, Target = target };
            TrailGuideRules.Window(q);
            q.H = new float[q.Nx * q.Nz];
            q.Flags = new byte[q.Nx * q.Nz];
            for (int j = 0; j < q.Nz; j++)
                for (int i = 0; i < q.Nx; i++)
                    q.H[j * q.Nx + i] = ground(q.Origin + new float2(i, j) * TrailGuideRules.StepM);
            q.Ground = ground;
            return q;
        }

        /// <summary>The tightest radius over 24 m of line (m).</summary>
        private static float TightestM(float2[] pos)
        {
            float best = float.PositiveInfinity;
            var at = new List<float2>();
            float next = 0f, done = 0f;
            for (int i = 1; i < pos.Length; i++)
            {
                float len = math.distance(pos[i - 1], pos[i]);
                for (; next <= done + len; next += 4f)
                    at.Add(math.lerp(pos[i - 1], pos[i], (next - done) / math.max(len, 1e-6f)));
                done += len;
            }
            for (int i = 6; i < at.Count; i++)
            {
                float2 a = at[i - 6], b = at[i - 3], c = at[i], ab = b - a, ac = c - a;
                float cross = math.abs(ab.x * ac.y - ab.y * ac.x);
                if (cross > 1e-3f)
                    best = math.min(best, math.length(ab) * math.distance(b, c) * math.length(ac) / (2f * cross));
            }
            return best;
        }

        private static float2 EndOf(TrailGuideLine line) => line.Pos[line.Pos.Length - 1];

        private static void GuideTests()
        {
            // GL1: an even slope under the limit: straight down the fall line to the rim
            TrailGuideInput q = GuideOn(p => -0.3f * p.x, SlopeBand.Blue);
            TrailGuideLine a = s_Guide.Solve(q);
            Check(a.Pos != null && a.Band <= SlopeBand.Blue && EndOf(a).x > 285f && math.abs(EndOf(a).y) < 30f, "TB-GL1",
                  a.Pos == null ? "no line on a slope of 30 %" : $"ends at {EndOf(a)}, {a.Band}");
            Check(a.Pos != null && math.all(a.Pos[0] == q.Start), "TB-GL1", "the line does not begin at the start");

            // GL2: an even face of 58 %: a traverse that rates blue, no zigzag; black goes almost straight
            Func<float2, float> face = p => -0.58f * p.x;
            a = s_Guide.Solve(GuideOn(face, SlopeBand.Blue));
            Check(a.Pos != null && a.Band == SlopeBand.Blue && a.LengthM < 340f && a.DropM > 90f, "TB-GL2",
                  a.Pos == null ? "no blue line on a face of 58 %" : $"{a.Band}, {a.LengthM:F0} m, drop {a.DropM:F0} m");
            TrailGuideLine b = s_Guide.Solve(GuideOn(face, SlopeBand.Black));
            Check(b.Pos != null && b.Band <= SlopeBand.Black && b.DropM > a.DropM + 30f, "TB-GL2", "the black line drops no more than the blue one");
            b = s_Guide.Solve(GuideOn(face, SlopeBand.Green));
            Check(b.Pos != null && b.Band <= SlopeBand.Green, "TB-GL2", b.Pos == null ? "no green traverse" : b.Band.ToString());

            // GL3: a cliff band across the slope with one gap: the line goes through the gap
            Func<float2, float> cliff = p => -0.2f * p.x - (p.y > 60f && p.y < 130f ? 0.4f : 1f) * 60f * math.smoothstep(90f, p.y > 60f && p.y < 130f ? 190f : 115f, p.x);
            a = s_Guide.Solve(GuideOn(cliff, SlopeBand.Black));
            Check(a.Pos != null, "TB-GL3", "no line through the gap in the cliff");
            foreach (float2 p in a.Pos ?? new float2[0])
                if (p.x > 95f && p.x < 110f)
                    Check(p.y > 50f && p.y < 140f, "TB-GL3", "the line crosses the cliff at " + p);

            // GL4: closed ground (a lake across the way) is walked around; a lot, too, but not the one at the start
            q = GuideOn(p => -0.2f * p.x, SlopeBand.Green);
            for (int k = 0; k < q.Flags.Length; k++)
            {
                float2 p = q.Origin + new float2(k % q.Nx, k / q.Nx) * TrailGuideRules.StepM;
                if (math.distance(p, new float2(150f, 0f)) < 50f)
                    q.Flags[k] = TrailGuideRules.Closed;
            }
            a = s_Guide.Solve(q);
            Check(a.Pos != null, "TB-GL4", "no line around a lake");
            foreach (float2 p in a.Pos ?? new float2[0])
                Check(math.distance(p, new float2(150f, 0f)) > 58f, "TB-GL4", "the corridor touches the lake at " + p);
            q = GuideOn(p => -0.2f * p.x, SlopeBand.Green);
            var lots = new List<TrailLot>
            {
                TrailLot.Of(float2.zero, new float2(1f, 0f), new float2(0f, 1f), new int2(4, 4), true),
                TrailLot.Of(new float2(140f, 0f), new float2(1f, 0f), new float2(0f, 1f), new int2(8, 8), false),
            };
            TrailGuideRules.Mark(q, lots, null, null);
            a = s_Guide.Solve(q);
            Check(a.Pos != null, "TB-GL4", "no line away from a station's lot");
            foreach (float2 p in a.Pos ?? new float2[0])
                Check(!(math.abs(p.x - 140f) < 40f && math.abs(p.y) < 40f), "TB-GL4", "the line crosses a lot at " + p);
            q = GuideOn(p => -0.2f * p.x, SlopeBand.Green);
            TrailGuideRules.Mark(q, null, new[] { new[] { new float2(100f, -900f), new float2(100f, 900f) } }, null);
            a = s_Guide.Solve(q);
            foreach (float2 p in a.Pos ?? new float2[0])
                Check(p.x < 95f, "TB-GL4", "the line crosses a major road at " + p);

            // GL5: a hollow inside the circle: the line ends on its floor
            a = s_Guide.Solve(GuideOn(p => 0.0012f * math.distancesq(p, new float2(120f, 0f)), SlopeBand.Blue));
            Check(a.Pos != null && math.distance(EndOf(a), new float2(120f, 0f)) < 45f, "TB-GL5", a.Pos == null ? "no line into a hollow" : "ends at " + EndOf(a));

            // GL6: uphill: the same line the other way
            q = GuideOn(face, SlopeBand.Blue);
            q.Up = true;
            a = s_Guide.Solve(q);
            Check(a.Pos != null && a.Band <= SlopeBand.Blue && EndOf(a).x < -150f, "TB-GL6", a.Pos == null ? "no line uphill" : $"ends at {EndOf(a)}, {a.Band}");

            // GL7: no way: a column with walls says so, a plain has nothing to go to
            a = s_Guide.Solve(GuideOn(p => -120f * math.smoothstep(40f, 100f, math.length(p)), SlopeBand.Black));
            Check(a.Pos == null && a.NoWay, "TB-GL7", "a line down a wall");
            a = s_Guide.Solve(GuideOn(p => 0f, SlopeBand.Green));
            Check(a.Pos == null && !a.NoWay, "TB-GL7", "a plain has no line and no message");
            a = s_Guide.Solve(GuideOn(face, SlopeBand.Flat));
            Check(a.Pos == null && !a.NoWay, "TB-GL7", "Any asks for no line");

            // GL8: the stroke's direction: never back; the way shown stays while another one is only as good
            q = GuideOn(face, SlopeBand.Blue);
            q.Ahead = math.normalize(new float2(0.4f, 1f));
            a = s_Guide.Solve(q);
            Check(a.Pos != null && EndOf(a).y > 100f, "TB-GL8", "the line leaves the stroke's direction");
            q.Ahead = float2.zero;
            foreach (float side in new[] { -1f, 1f })
            {
                q.Shown = math.normalize(new float2(1f, side));
                a = s_Guide.Solve(q);
                Check(a.Pos != null && EndOf(a).y * side > 100f, "TB-GL8", "the line jumps to the other side");
            }

            // GL9: real ground: what is found keeps the rating, by the rating of a built trail, too; wide turns
            Dictionary<string, Func<float2, float>> real = GuideGround();
            Check(real.Count == 3, "TB-GL9", real.Count + " grounds, want 3");
            foreach (KeyValuePair<string, Func<float2, float>> g in real)
                for (SlopeBand band = SlopeBand.Green; band <= SlopeBand.Black; band++)
                {
                    a = s_Guide.Solve(GuideOn(g.Value, band));
                    string what = $"ground {g.Key}, {band}: ";
                    // no green way anywhere, ground C has only a black one
                    bool want = band == SlopeBand.Black || (g.Key != "C" && band == SlopeBand.Blue);
                    Check((a.Pos != null) == want && a.NoWay != want, "TB-GL9", what + (want ? "no line" : "a line where none was"));
                    if (a.Pos == null)
                        continue;
                    Check(a.Band <= band, "TB-GL9", what + "rates " + a.Band);
                    Check(TightestM(a.Pos) >= 12f, "TB-GL9", what + $"a turn of {TightestM(a.Pos):F0} m");
                    var width = new float[a.Pos.Length];
                    for (int k = 0; k < width.Length; k++)
                        width[k] = 30f;
                    var raw = new List<float3>();
                    for (int k = 0; k < a.Pos.Length; k++)
                        raw.Add(new float3(a.Pos[k].x, a.Pos[k].y, 30f));
                    SlopeResult built = RateTrail(TrailRules.Smooth(raw), g.Value);
                    Check(built.Band <= band, "TB-GL9", what + $"the trail along it rates {built.Band} (S {built.DropGrade:P0}, P {built.RatingGrade:P0})");
                    if (Environment.GetEnvironmentVariable("TB_GUIDE") != null)
                        Console.WriteLine($"  {what}{a.LengthM:F0} m, drop {a.DropM:F0} m, {a.Band}, turn {TightestM(a.Pos):F0} m, tries {a.Tries}, states {a.States}");
                }

            // GL10: a small move keeps the line (the lattice stands still)
            if (real.TryGetValue("A", out Func<float2, float> ground))
            {
                q = GuideOn(ground, SlopeBand.Blue);
                a = s_Guide.Solve(q);
                TrailGuideInput q2 = GuideOn(ground, SlopeBand.Blue, new float2(2f, 2f));
                q2.Shown = math.normalizesafe(EndOf(a) - q2.Start);
                b = s_Guide.Solve(q2);
                Check(b.Pos != null && math.distance(EndOf(a), EndOf(b)) < 60f, "TB-GL10", "the line jumps after a move of 3 m");
            }

            // GL12: the stroke counts. 25 m of way at 20 %, 50 m at 50 %, then ground of 36 %: the stroke is blue, both together are black
            Func<float2, float> bend = p => p.x < -50f ? 25f - 0.2f * (p.x + 50f) : p.x < 0f ? -0.5f * p.x : -0.36f * p.x;
            q = GuideOn(bend, SlopeBand.Blue);
            q.Ahead = new float2(1f, 0f);
            a = s_Guide.Solve(q);
            q.Stroke = new[] { new float2(-75f, 0f), new float2(-50f, 0f), new float2(-25f, 0f), new float2(0f, 0f) };
            b = s_Guide.Solve(q);
            Check(a.Pos != null && !b.Past, "TB-GL12", "the stroke alone is blue");
            foreach ((string what, TrailGuideLine l, bool want) in new[] { ("alone", a, false), ("with the stroke", b, true) })
            {
                if (l.Pos == null)
                    continue;
                var both = new List<float3>();
                foreach (float2 p in q.Stroke)
                    both.Add(new float3(p.x, p.y, 30f));
                foreach (float2 p in l.Pos)
                    TrailRules.AddRaw(both, p.x, p.y, 30f);
                SlopeBand band = TrailRules.Profile(TrailRules.Smooth(both), bend).Band;
                Check((band <= SlopeBand.Blue) == want, "TB-GL12", $"the line searched {what}: stroke and line rate {band}");
            }
            q.Stroke = new[] { new float2(-120f, 0f), new float2(0f, 0f) };
            q.Target = SlopeBand.Green;
            b = s_Guide.Solve(q);
            Check(b.Pos == null && b.Past && !b.NoWay, "TB-GL12", "a line after a stroke that is past the rating");

            // GL15: the tail: back until 30 m of drop, all of a flat stroke, and the same going up
            var way = new float2[101];
            for (int k = 0; k < way.Length; k++)
                way[k] = new float2(10f * k, 0f);
            Check(math.abs(TrailGuideRules.Tail(way, p => -0.2f * p.x, false).Length - 16) <= 1, "TB-GL15", "a tail on 20 %");
            Check(TrailGuideRules.Tail(way, p => -p.x, false).Length == 7, "TB-GL15", "a tail on a wall is under two lengths of P");
            Check(TrailGuideRules.Tail(way, p => -0.01f * p.x, false).Length == way.Length, "TB-GL15", "a tail on the flat");
            Check(math.abs(TrailGuideRules.Tail(way, p => 0.2f * p.x, true).Length - 16) <= 1, "TB-GL15", "a tail uphill");

            // GL13: only a lift station's lot is free near the start; the trail may begin beside another one
            foreach (bool station in new[] { true, false })
            {
                var lot = new float2(station ? 10f : 20f, 0f);
                q = GuideOn(p => -0.2f * p.x, SlopeBand.Green);
                TrailGuideRules.Mark(q, new[] { TrailLot.Of(lot, new float2(1f, 0f), new float2(0f, 1f), new int2(2, 4), station) }, null, null);
                a = s_Guide.Solve(q);
                bool through = false;
                for (float d = 0f; a.Pos != null && d < 60f; d += 1f)
                {
                    float2 p = math.abs(GuideAt(a.Pos, d) - lot);
                    through |= p.x < 8f && p.y < 16f;
                }
                Check(a.Pos != null && through == station, "TB-GL13", station ? "the line does not leave through the station" : "the line crosses a lodge beside the start");
            }

            // GL14: a step of 10 m in the ground is a cliff, whatever the slope around it
            for (float at = 100f; at < 107f; at += 2f)
            {
                float edge = at;
                a = s_Guide.Solve(GuideOn(p => -0.2f * p.x - (p.x > edge && math.abs(p.y) < 80f ? 10f : p.x > edge ? 10f * math.saturate((p.x - edge) / 60f) : 0f), SlopeBand.Black));
                Check(a.Pos != null, "TB-GL14", "no line around the step");
                foreach (float2 p in a.Pos ?? new float2[0])
                    Check(!(math.abs(p.x - edge) < 6f && math.abs(p.y) < 85f), "TB-GL14", "the line crosses the step at " + p);
            }

            // GL11: the time of a search on a worker (40 ms wanted; the check leaves room for a busy machine)
            double worst = 0.0;
            foreach (KeyValuePair<string, Func<float2, float>> g in real)
                for (SlopeBand band = SlopeBand.Green; band <= SlopeBand.Black; band++)
                {
                    q = GuideOn(g.Value, band);
                    double best = double.PositiveInfinity;
                    for (int k = 0; k < 5; k++)
                    {
                        var w = System.Diagnostics.Stopwatch.StartNew();
                        s_Guide.Solve(q);
                        best = Math.Min(best, w.Elapsed.TotalMilliseconds);
                    }
                    worst = Math.Max(worst, best);
                }
            Console.WriteLine($"  the suggested line: {worst:F1} ms for the slowest search");
            Check(worst < 80.0, "TB-GL11", $"{worst:F0} ms for a search");
        }

        private static float2 GuideAt(float2[] line, float at)
        {
            for (int i = 1; i < line.Length; i++)
            {
                float len = math.distance(line[i - 1], line[i]);
                if (at <= len)
                    return math.lerp(line[i - 1], line[i], at / math.max(len, 1e-4f));
                at -= len;
            }
            return line[line.Length - 1];
        }

        private static Dictionary<string, Func<float2, float>> GuideGround()
        {
            const int N = 95;
            var all = new Dictionary<string, Func<float2, float>>();
            string path = Path.Combine(AppContext.BaseDirectory, "guide-ground.txt");
            if (!File.Exists(path))
                return all;
            string[] lines = File.ReadAllLines(path);
            for (int l = 0; l < lines.Length; l++)
            {
                if (!lines[l].StartsWith("G "))
                    continue;
                var h = new float[N * N];
                for (int j = 0; j < N; j++)
                {
                    string[] w = lines[l + 1 + j].Split(' ');
                    int dm = 0;
                    for (int i = 0; i < N; i++)
                    {
                        dm += int.Parse(w[i], CultureInfo.InvariantCulture);
                        h[j * N + i] = dm / 10f;
                    }
                }
                all[lines[l].Substring(2)] = p =>
                {
                    float2 u = math.clamp(p / 7f + N / 2, 0f, N - 1.001f);
                    int2 c = (int2)math.floor(u);
                    float2 f = u - c;
                    int k = c.y * N + c.x;
                    return math.lerp(math.lerp(h[k], h[k + 1], f.x), math.lerp(h[k + N], h[k + N + 1], f.x), f.y);
                };
            }
            return all;
        }
    }
}
