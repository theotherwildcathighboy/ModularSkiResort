// GR-34: how far skiers climb on foot on a cat track (TrackClimbRules), on the solved profile of tracks over made-up ground.
//   (a) a hike-out: down 20 m and up 15 m, a long climb at the end, a hump after a flat start, many rolls
//   (b) none: a short hike out of a valley, a steady descent, rolls the momentum carries, a flat traverse, terrain noise, a gentle rise the skater manages
//   (c) both drawing directions give one answer; level ends take the better direction
//   (d) heights that are not numbers, very short tracks, null
//   (e) the text names Even slope only where it solves it
//   (f) cost on a 5 km track
//   (g) a trail on the ground as it is: the higher speed carries skiers over rolls and benches

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace GradeBatch
{
    internal static partial class Program
    {
        /// <summary>Straight lines through (x, height) knots.</summary>
        private static Func<float2, float> Knots(params float[] xh) => p =>
        {
            for (int i = 2; i < xh.Length; i += 2)
                if (p.x <= xh[i] || i + 2 >= xh.Length)
                    return math.lerp(xh[i - 1], xh[i + 1], math.saturate((p.x - xh[i - 2]) / (xh[i] - xh[i - 2])));
            return xh[1];
        };

        private static TrackClimb ClimbOf(float lengthM, Func<float2, float> ground, bool back = false, GradeParams p = null)
        {
            float2 a = float2.zero, b = new float2(lengthM, 0f);
            Solved s = Solve(back ? Line(b, a) : Line(a, b), ground, p ?? new GradeParams(), false);
            return TrackClimbRules.Of(s.Path, s.Prof);
        }

        private static void TrackClimbTests()
        {
            const string W = "GR-34";
            Func<float2, float> valley = Knots(0, 1000, 100, 980, 200, 995);          // 20 % down, 15 % up
            Func<float2, float> toLift = Knots(0, 1000, 400, 960, 700, 978);          // a 6 % climb of 18 m at the end
            Func<float2, float> hump = Knots(0, 1000, 100, 1000, 220, 1014, 400, 980);  // over a hill first
            Func<float2, float> rolls = x => 1000f - 0.02f * x.x + 4f * math.sin(x.x * 2f * math.PI / 100f);   // 8 m rolls, 100 m apart
            foreach (var (name, len, ground, least, most) in new[]
                     { ("valley 20 m down, 15 m up", 200f, valley, 10f, 14.5f), ("18 m up to a lift", 700f, toLift, 12f, 18f), ("a hump of 14 m", 400f, hump, 11f, 14.5f), ("rolls of 8 m", 600f, rolls, 10f, 40f) })
            {
                TrackClimb c = ClimbOf(len, ground), r = ClimbOf(len, ground, true);
                Console.WriteLine($"INFO  {W} {name}: {c.ClimbM:F1} m on foot in {c.Stretches.Count}, worst {(c.Worst < 0 ? "none" : $"{c.Stretches[c.Worst].FromM:F0} to {c.Stretches[c.Worst].ToM:F0} m")}; drawn the other way {r.ClimbM:F1} m");
                Check(c.Warn && c.ClimbM >= least && c.ClimbM <= most, W + " warns", $"{name}: {c.ClimbM:F1} m on foot, want {least:F0} to {most:F1}");
                Check(r.Warn && math.abs(r.ClimbM - c.ClimbM) < 0.05f && r.Stretches.Count == c.Stretches.Count, W + " drawn the other way", $"{name}: {r.ClimbM:F2} m, {c.ClimbM:F2} m");
                TrackClimb.Stretch a = c.Stretches[c.Worst], b = r.Stretches[r.Worst];
                Check(a.FromM < a.ToM && (c.Stretches.Count > 1 || (math.abs(a.FromM - (len - b.ToM)) < 3f && math.abs(a.ToM - (len - b.FromM)) < 3f)), W + " place",
                      $"{name}: {a.FromM:F0} to {a.ToM:F0} m, the other way {b.FromM:F0} to {b.ToM:F0} m");
            }
            // the place: on the far side of the valley
            {
                Solved s = Solve(Line(float2.zero, new float2(200f, 0f)), valley, new GradeParams(), false);
                TrackClimb c = TrackClimbRules.Of(s.Path, s.Prof);
                TrackClimb.Stretch w = c.Stretches[c.Worst];
                float2 at = c.SpotOn(s.Path);
                Check(w.FromM > 105f && w.ToM > 190f && at.x > 140f && at.x < 180f, W + " place", $"{w.FromM:F0} to {w.ToM:F0} m, spot {at.x:F0} m");
                Check(c.Covers((w.From + w.To) / 2) && !c.Covers(10), W + " covers", "the climb and not the way down");
            }

            var rnd = new System.Random(7);
            var noise = Enumerable.Range(0, 2000).Select(_ => (float)(rnd.NextDouble() * 0.6 - 0.3)).ToArray();   // +-0.3 m per 3.5 m cell
            float Noise(float2 p) => noise[math.clamp((int)(p.x / 3.5f), 0, 1999)];
            foreach (var (name, len, ground) in new (string, float, Func<float2, float>)[]
                     {
                         ("a valley 15 m down, 10 m up: a short hike", 200f, Knots(0, 1000, 100, 985, 200, 995)),
                         ("a steady 8 % descent", 800f, p => 1000f - 0.08f * p.x),
                         ("2 m rolls on a 6 % descent", 800f, p => 1000f - 0.06f * p.x + math.sin(p.x * 2f * math.PI / 80f)),
                         ("one 3 m roll after a drop", 400f, Knots(0, 1000, 200, 980, 230, 983, 400, 970)),
                         ("a flat traverse", 800f, p => 1000f),
                         ("a flat traverse, rough cells", 800f, p => 1000f + Noise(p)),
                         ("a 6 % descent, rough cells", 2000f, p => 1000f - 0.06f * p.x + Noise(p)),
                         ("a short bank, then a 1 % rise", 900f, Knots(0, 1000, 100, 992, 400, 992, 430, 993.8f, 670, 996, 900, 985)),
                         ("a 3 % rise of 3 m after a descent", 400f, Knots(0, 1000, 300, 975, 400, 978)),
                     })
            {
                TrackClimb c = ClimbOf(len, ground), r = ClimbOf(len, ground, true);
                Console.WriteLine($"INFO  {W} {name}: {c.ClimbM:F1} m on foot");
                Check(!c.Warn && !r.Warn, W + " stays quiet", $"{name}: {c.ClimbM:F1} m on foot, the other way {r.ClimbM:F1} m");
            }
            // a built track is read off the ground: the same quiet answer without the solve
            GradePath long2 = GradePath.Build(Line(float2.zero, new float2(2000f, 0f)), 2f);
            Check(!TrackClimbRules.OnGround(long2, p => 1000f - 0.06f * p.x + Noise(p)).Warn && !TrackClimbRules.OnGround(long2, p => 1000f + Noise(p)).Warn, W + " built", "rough cells");
            Check(TrackClimbRules.OnGround(GradePath.Build(Line(float2.zero, new float2(200f, 0f)), 2f), valley).Warn, W + " built", "the valley");

            // level ends: the direction with less climbing (a long gentle way up and a steep way down on the other side)
            {
                Func<float2, float> dent = Knots(0, 1000, 60, 988, 1000, 1000.5f);
                float2[] ab = Line(float2.zero, new float2(1000f, 0f));
                Solved s = Solve(ab, dent, new GradeParams(), false);
                TrackClimb c = TrackClimbRules.Of(s.Path, s.Prof);
                float[] lower = s.Prof.Y.ToArray(), higher = s.Prof.Y.ToArray();
                for (int i = 0; i < lower.Length; i++)   // the same profile with one end clearly higher
                {
                    lower[i] -= 3f * i / (lower.Length - 1);
                    higher[i] += 3f * i / (higher.Length - 1);
                }
                float there = TrackClimbRules.Of(s.Path.S, lower).ClimbM, back = TrackClimbRules.Of(s.Path.S, higher).ClimbM;
                Check(c.ClimbM <= math.max(there, back) && math.abs(there - back) > 1f, W + " level ends", $"{c.ClimbM:F1} m, one way {there:F1} m, the other {back:F1} m");
            }

            // heights that are not numbers, short tracks, nothing at all
            {
                float[] arc = Enumerable.Range(0, 101).Select(i => 2f * i).ToArray();
                float[] y = arc.Select(x => valley(new float2(x, 0f))).ToArray();
                float want = TrackClimbRules.Of(arc, y).ClimbM;
                foreach (int i in new[] { 0, 1, 49, 50, 51, 75, 100 })
                    y[i] = i == 75 ? float.PositiveInfinity : float.NaN;
                TrackClimb c = TrackClimbRules.Of(arc, y);
                Check(math.isfinite(c.ClimbM) && math.abs(c.ClimbM - want) < 1.5f, W + " NaN", $"{c.ClimbM:F1} m, {want:F1} m without the holes");
                Check(!TrackClimbRules.Of(arc, arc.Select(_ => float.NaN).ToArray()).Warn, W + " NaN", "no height at all");
                Check(ReferenceEquals(TrackClimbRules.Of((float[])null, null), TrackClimb.None) && ReferenceEquals(TrackClimbRules.Of(new[] { 0f, 1f }, new[] { 0f, 9f }), TrackClimb.None)
                      && ReferenceEquals(TrackClimbRules.Of(new float[5], new float[5]), TrackClimb.None) && ReferenceEquals(TrackClimbRules.Of(new float[4], new float[5]), TrackClimb.None)
                      && ReferenceEquals(TrackClimbRules.OnGround(null, valley), TrackClimb.None), W + " short", "null, two points, no length, uneven arrays");
                Check(!ClimbOf(3f, p => 1000f + 0.2f * p.x).Warn && !ClimbOf(10f, p => 1000f + math.abs(p.x - 5f)).Warn, W + " short", "3 m and 10 m");
            }

            // the text
            {
                GradeMsg Text(float len, Func<float2, float> ground, GradeParams p)
                {
                    Solved s = Solve(Line(float2.zero, new float2(len, 0f)), ground, p, false);
                    return TrackClimbRules.Msg(s.Path, s.Prof, p, TrackClimbRules.Of(s.Path, s.Prof));
                }
                Check(Text(200f, valley, new GradeParams()).Key == "UPHILL_EVEN", W + " text", "5 m between the ends: Even slope helps");
                Check(Text(200f, Knots(0, 1000, 100, 980, 200, 999), new GradeParams()).Key == "UPHILL", W + " text", "level ends");
                Check(Text(200f, valley, GradeParams.SkiWay(new GradeParams())).Key == "UPHILL", W + " text", "Dig only fills no valley");
                Check(Text(700f, Knots(0, 1000, 350, 940, 700, 990), new GradeParams()).Key == "UPHILL", W + " text", "a dam of 55 m is no help");
                Check(Text(200f, valley, new GradeParams { Mode = GradeProfileMode.ConstantGrade }).IsEmpty, W + " text", "Even slope on: no climb");
                Check(Text(800f, p => 1000f - 0.08f * p.x, new GradeParams()).IsEmpty, W + " text", "nothing to say");
                GradeMsg m = Text(200f, valley, new GradeParams());
                Check(m.Args.Length == 1 && m.Args[0].Name == "CLIMB" && m.Args[0].Value >= TrackClimbRules.WarnClimbM && TrackClimbRules.IsClimb(m) && !TrackClimbRules.IsClimb(GradeMsg.Empty),
                      W + " text", m.Signature);
                // held ground at a lot in the valley: the ramp cannot pass over it
                Solved v = Solve(Line(float2.zero, new float2(200f, 0f)), valley, new GradeParams(), false);
                GradeLots lots = GradeLots.Of(Map, new List<GradeObstacles.Lot> { LotAt(new float2(100f, 0f), new float2(12f, 12f)) });
                Check(TrackClimbRules.Msg(v.Path, v.Prof, new GradeParams(), TrackClimbRules.Of(v.Path, v.Prof), lots.Pins(v.Path, v.Prof.Ground, new GradeParams())).Key == "UPHILL",
                      W + " text", "a lot holds the ground in the valley");
            }

            // a trail: faster skiers, the ground as it is
            {
                float trail = TrackClimbRules.SpeedCap(false);
                TrackClimb On(float len, Func<float2, float> ground, float speed, bool back = false)
                {
                    float2 a = float2.zero, b = new float2(len, 0f);
                    return TrackClimbRules.OnGround(GradePath.Build(back ? Line(b, a) : Line(a, b), 2f), ground, speed);
                }
                Func<float2, float> bigRoll = Knots(0, 1000, 200, 960, 260, 964.5f, 500, 920);   // 4.5 m up after a 20 % pitch
                foreach (var (name, len, ground, warn) in new[]
                         {
                             ("a 20 % trail", 800f, p => 1000f - 0.2f * p.x, false),
                             ("a 4.5 m roll after a pitch", 500f, bigRoll, false),
                             ("a bench of 150 m", 600f, Knots(0, 1000, 200, 950, 350, 950, 600, 890), false),
                             ("3 m rolls on a 15 % trail", 800f, p => 1000f - 0.15f * p.x + 1.5f * math.sin(p.x * 2f * math.PI / 60f), false),
                             ("rough cells", 2000f, p => 1000f - 0.1f * p.x + Noise(p), false),
                             ("a valley, 30 m down and 15 m up", 400f, Knots(0, 1000, 200, 970, 400, 985), true),
                             ("18 m up to a lift", 700f, toLift, true),
                         })
                {
                    TrackClimb c = On(len, ground, trail), r = On(len, ground, trail, true);
                    Console.WriteLine($"INFO  {W} trail, {name}: {c.ClimbM:F1} m on foot; at a cat track's speed {On(len, ground, TrackClimbRules.SpeedCap(true)).ClimbM:F1} m");
                    Check(c.Warn == warn && r.Warn == warn && math.abs(c.ClimbM - r.ClimbM) < 0.05f, W + " trail", $"{name}: {c.ClimbM:F1} m on foot, the other way {r.ClimbM:F1} m, want {(warn ? "a warning" : "none")}");
                }
                Check(On(500f, bigRoll, TrackClimbRules.SpeedCap(true)).ClimbM > On(500f, bigRoll, trail).ClimbM, W + " trail", "the same roll costs more on a cat track");
                Check(TrackClimbRules.Msg(On(700f, toLift, trail)).Key == "UPHILL" && TrackClimbRules.Msg(On(500f, bigRoll, trail)).IsEmpty && TrackClimbRules.Msg(null).IsEmpty, W + " trail", "the text never names Even slope");
            }

            // cost: a 5 km track, the walk alone and with the Even slope test
            {
                Solved s = Solve(Line(float2.zero, new float2(5000f, 0f)), p => 1000f - 0.02f * p.x + 6f * math.sin(p.x * 2f * math.PI / 150f), new GradeParams(), false);
                TrackClimb c = null;
                double Best(Action a)
                {
                    double best = double.MaxValue;
                    for (int i = 0; i < 40; i++)
                    {
                        var sw = Stopwatch.StartNew();
                        a();
                        best = Math.Min(best, sw.Elapsed.TotalMilliseconds);
                    }
                    return best;
                }
                double rule = Best(() => c = TrackClimbRules.Of(s.Path, s.Prof));
                double text = Best(() => TrackClimbRules.Msg(s.Path, s.Prof, new GradeParams(), c));
                Console.WriteLine($"INFO  {W} cost on 5 km ({s.Path.Count} samples): rule {rule:F3} ms, text with the Even slope test {text:F3} ms, {c.ClimbM:F0} m on foot in {c.Stretches.Count} climbs");
                Check(c.Warn && rule < 2.0 && text < 10.0, W + " cost", $"rule {rule:F3} ms, text {text:F3} ms");
            }
        }
    }
}
