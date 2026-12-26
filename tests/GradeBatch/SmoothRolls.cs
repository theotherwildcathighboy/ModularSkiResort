// GR-35: the Smooth rolls profile (GradeProfileMode.SmoothRolls) and the warning's remedies.
//   (a) never uphill from the higher end to the lower one, inside the grade limit, both drawing directions, level ends, random ground
//   (b) less earth than Even slope on rolling ground
//   (c) Dig only: never over the ground, no climb but the one out of a dip under the lower end
//   (d) held places: kept, and no climb while they allow it
//   (e) a valley too deep to fill: the 20 m bind
//   (f) the remedies in their order, and a lift that stands already

using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace GradeBatch
{
    internal static partial class Program
    {
        /// <summary>The height gained on the way from the higher end to the lower one.</summary>
        private static float Uphill(float[] y)
        {
            float up = 0f, sign = y[y.Length - 1] > y[0] ? -1f : 1f;
            for (int i = 1; i < y.Length; i++)
                up += math.max(0f, sign * (y[i] - y[i - 1]) - 1e-3f);
            return up;
        }

        private static float Earth(GradeProfile p) => p.Y.Zip(p.Ground, (a, b) => math.abs(a - b)).Sum();

        private static GradeParams Smooth(bool digOnly = false)
        {
            GradeParams p = digOnly ? GradeParams.SkiWay(new GradeParams()) : new GradeParams();
            p.Mode = GradeProfileMode.SmoothRolls;
            return p;
        }

        private static void SmoothRollsTests()
        {
            const string W = "GR-35";
            float G = new GradeParams().MaxGrade;
            Solved Run(float len, Func<float2, float> ground, GradeParams p, bool back = false)
            {
                float2 a = float2.zero, b = new float2(len, 0f);
                return Solve(back ? Line(b, a) : Line(a, b), ground, p, false);
            }

            Check((byte)GradeProfileMode.FollowGround == 0 && (byte)GradeProfileMode.ConstantGrade == 1 && (byte)GradeProfileMode.SmoothRolls == 2 && new GradeParams().Mode == GradeProfileMode.FollowGround,
                  W + " mode", "appended, off by default");
            Check(GradeParams.SkiWay(Smooth()).Mode == GradeProfileMode.SmoothRolls, W + " mode", "Dig only keeps it");

            // (a) and (c) on random ground
            var rnd = new System.Random(35);
            float R(float a, float b) => a + (float)rnd.NextDouble() * (b - a);
            int bound = 0, more = 0, runs = 0, digBad = 0;
            float worstUp = 0f, worstGrade = 0f, worstMirror = 0f, worstOver = 0f, worstDig = 0f;
            double earthSmooth = 0, earthEven = 0, earthFollow = 0;
            for (int k = 0; k < 400; k++)
            {
                float len = R(60f, 1500f), trend = k % 10 == 0 ? 0f : R(-0.2f, 0.2f);
                var waves = Enumerable.Range(0, 4).Select(_ => (A: R(0f, 6f), L: R(60f, 700f), F: R(0f, 6.3f))).ToArray();
                float Ground(float2 x) => 1000f + trend * x.x + waves.Sum(w => w.A * math.sin(x.x * 2f * math.PI / w.L + w.F));
                Solved s = Run(len, Ground, Smooth()), f = Run(len, Ground, new GradeParams()), e = Run(len, Ground, new GradeParams { Mode = GradeProfileMode.ConstantGrade });
                if (!s.Prof.Feasible)
                    continue;
                runs++;
                int n = s.Prof.Y.Length;
                worstGrade = math.max(worstGrade, s.Prof.MaxGradeAbs);
                float far = s.Prof.Y.Zip(f.Prof.Y, (a, b) => math.abs(a - b)).Max();
                Check(math.abs(s.Prof.Y[0] - s.Prof.Ground[0]) < 0.01f && math.abs(s.Prof.Y[n - 1] - s.Prof.Ground[n - 1]) < 0.01f && far <= GradeParams.MaxRollEarthM + 0.01f, W + " random",
                      $"case {k}: ends, {far:F1} m from the normal line");
                if (far > GradeParams.MaxRollEarthM - 0.01f)
                    bound++;
                else
                    worstUp = math.max(worstUp, Uphill(s.Prof.Y));
                Solved m = Run(len, Ground, Smooth(), true);
                for (int i = 0; i < n && m.Prof.Y.Length == n; i++)
                    worstMirror = math.max(worstMirror, math.abs(m.Prof.Y[n - 1 - i] - s.Prof.Y[i]));
                earthSmooth += Earth(s.Prof);
                earthEven += Earth(e.Prof);
                earthFollow += Earth(f.Prof);
                more += Earth(s.Prof) > Earth(e.Prof) * 1.02f + 1f ? 1 : 0;

                Solved d = Run(len, Ground, Smooth(true)), dn = Run(len, Ground, GradeParams.SkiWay(new GradeParams()));   // on ground steeper than the limit at an end, both leave the ground there
                float dip = math.max(0f, math.min(d.Prof.Ground[0], d.Prof.Ground[n - 1]) - d.Prof.Ground.Min()), up = Uphill(d.Prof.Y);
                if (d.Prof.Feasible && d.Prof.Y.Zip(dn.Prof.Y, (a, b) => math.abs(a - b)).Max() < GradeParams.MaxRollEarthM - 0.01f)
                {
                    worstOver = math.max(worstOver, d.Prof.MaxFillM - dn.Prof.MaxFillM);
                    worstDig = math.max(worstDig, up - dip);
                    digBad += up > dip + 0.3f ? 1 : 0;
                }
            }
            Console.WriteLine($"INFO  {W} {runs} random grounds: uphill at most {worstUp:F3} m ({bound} at the 20 m), steepest {worstGrade * 100f:F1} %, the other way {worstMirror:F3} m; earth {earthFollow / earthEven:P0} (normal), {earthSmooth / earthEven:P0} (Smooth rolls) of Even slope, more than it in {more}");
            Console.WriteLine($"INFO  {W} Dig only: over the ground at most {worstOver:F3} m more than without the check, uphill beyond the dip at most {worstDig:F2} m");
            Check(runs > 300 && worstUp < 0.05f, W + " never uphill", $"{worstUp:F3} m in {runs} grounds");
            Check(worstGrade <= G * 1.002f, W + " grade limit", $"{worstGrade:F4}, limit {G:F4}");
            Check(worstMirror < 0.05f, W + " drawn the other way", $"{worstMirror:F3} m");
            Check(earthSmooth < 0.8 * earthEven && earthFollow <= earthSmooth, W + " earth", $"{earthFollow:F0}, {earthSmooth:F0}, {earthEven:F0}");
            Check(worstOver < 0.02f && digBad == 0, W + " Dig only", $"{worstOver:F3} m over the ground, {digBad} with another climb");

            // (b) named grounds: rolls on a descent, and a slope that changes (a ramp is far from both)
            foreach (var (name, len, ground) in new (string, float, Func<float2, float>)[]
                     {
                         ("rolls of 8 m on 6 %", 900f, x => 1000f - 0.06f * x.x + 4f * math.sin(x.x * 2f * math.PI / 120f)),
                         ("steep, then a rolling flat", 900f, x => Knots(0, 1000, 300, 940, 900, 930)(x) + 2f * math.sin(x.x * 2f * math.PI / 80f)),
                         ("level ends over rolls", 600f, x => 1000f + 3f * math.sin(x.x * 2f * math.PI / 150f)),
                     })
            {
                Solved s = Run(len, ground, Smooth()), e = Run(len, ground, new GradeParams { Mode = GradeProfileMode.ConstantGrade });
                Check(Uphill(s.Prof.Y) < 0.05f && Earth(s.Prof) <= Earth(e.Prof) * 1.02f && !TrackClimbRules.Of(s.Path, s.Prof).Warn, W + " less earth", $"{name}: {Earth(s.Prof):F0} against {Earth(e.Prof):F0}, uphill {Uphill(s.Prof.Y):F3} m");
                Console.WriteLine($"INFO  {W} {name}: earth {Earth(s.Prof) / Earth(e.Prof):P0} of Even slope, cut {s.Prof.MaxCutM:F1} m, fill {s.Prof.MaxFillM:F1} m");
            }
            {
                float[] slope = Enumerable.Range(0, 50).Select(i => 1000f - i).ToArray();
                Check(GradeProfile.WithoutRolls(slope, false).SequenceEqual(slope) && GradeProfile.WithoutRolls(slope, true).SequenceEqual(slope), W + " a steady slope", "stays as it is");
                Check(GradeProfile.WithoutRolls(new[] { 10f, 4f, 6f, 0f }, false).SequenceEqual(new[] { 10f, 5f, 5f, 0f }) && GradeProfile.WithoutRolls(new[] { 0f, 6f, 4f, 10f }, false).SequenceEqual(new[] { 0f, 5f, 5f, 10f })
                      && GradeProfile.WithoutRolls(new[] { 10f, 4f, 6f, 0f }, true).SequenceEqual(new[] { 10f, 4f, 4f, 0f }) && GradeProfile.WithoutRolls(new[] { 10f, -5f, 6f, 0f }, true).SequenceEqual(new[] { 10f, -5f, 0f, 0f }), W + " by hand", "a roll, both ways, Dig only");
            }

            // (d) held places
            Func<float2, float> valley = Knots(0, 1000, 100, 980, 200, 995);
            {
                Func<float2, float> rolling = x => 1000f - 0.08f * x.x + 2f * math.sin(x.x * 2f * math.PI / 90f);
                GradePath path = GradePath.Build(Line(float2.zero, new float2(600f, 0f)), 2f);
                GradeProfile Held(Func<float2, float> ground, float at, float tol)
                {
                    float[] g = path.Xz.Select(ground).ToArray();
                    float[] pins = path.S.Select(s => math.abs(s - at) <= 8f ? tol : float.NaN).ToArray();
                    GradeProfile p = GradeProfile.Solve(path, g, Smooth(), pins);
                    for (int i = 0; i < g.Length; i++)
                        if (!float.IsNaN(pins[i]) && math.abs(p.Y[i] - g[i]) > tol + 0.02f)
                            Check(false, W + " held", $"{path.S[i]:F0} m: {p.Y[i] - g[i]:F2} m from the ground, {tol:F1} m allowed");
                    return p;
                }
                foreach (float at in new[] { 150f, 200f, 300f, 430f })
                {
                    GradeProfile p = Held(rolling, at, 2f);
                    Check(p.Feasible && Uphill(p.Y) < 0.05f && p.MaxGradeAbs <= G * 1.002f, W + " held", $"at {at:F0} m: uphill {Uphill(p.Y):F2} m, steepest {p.MaxGradeAbs * 100f:F0} %");
                }
                // held at the bottom of a valley 15 m under the lower end: one climb of 15 m, no more
                GradeProfile v = Held(Knots(0, 1000, 300, 975, 600, 990), 300f, 0f);
                Check(v.Feasible && Uphill(v.Y) > 14f && Uphill(v.Y) < 15.5f && v.MaxGradeAbs <= G * 1.002f, W + " held", $"in the valley: uphill {Uphill(v.Y):F1} m");
            }

            // (e) the 20 m
            {
                Func<float2, float> gorge = Knots(0, 1000, 350, 940, 700, 990);
                Solved s = Run(700f, gorge, Smooth()), f = Run(700f, gorge, new GradeParams());
                Check(s.Prof.Feasible && s.Prof.MaxFillM > 19f && s.Prof.MaxFillM < 23f && s.Prof.MaxGradeAbs <= G * 1.002f && Uphill(s.Prof.Y) > 20f && Uphill(s.Prof.Y) < Uphill(f.Prof.Y) - 5f, W + " deep valley",
                      $"fill {s.Prof.MaxFillM:F1} m, uphill {Uphill(s.Prof.Y):F0} m, {Uphill(f.Prof.Y):F0} m without the check");
            }

            // (f) the remedies
            {
                var help = new ClimbHelp { TBar = true };
                string Of(float len, Func<float2, float> ground, GradeParams p, bool tbar = true)
                {
                    Solved s = Run(len, ground, p);
                    help.Height = ground;
                    help.TBar = tbar;
                    TrackClimb c = TrackClimbRules.Of(s.Path, s.Prof);
                    GradeMsg m = TrackClimbRules.Msg(s.Path, s.Prof, p, c, help);
                    Check(m.IsEmpty == !c.Warn && (m.IsEmpty || (m.Key == "UPHILL_HELP" && m.Remedy != null && TrackClimbRules.IsClimb(m))), W + " remedy", m.Signature);
                    return m.Remedy;
                }
                void Want(string got, string want, string what) => Check(got == want, W + " remedy", $"{what}: {got ?? "no warning"}, want {want ?? "no warning"}");
                Func<float2, float> gorge = Knots(0, 1000, 350, 940, 700, 990), hump = Knots(0, 1000, 100, 1000, 220, 1014, 400, 980);
                Want(Of(200f, valley, new GradeParams()), "REMEDY_SMOOTH", "a valley of 15 m");
                Want(Of(200f, valley, Smooth()), null, "the same with the check on");
                Want(Of(200f, Knots(0, 1000, 100, 980, 200, 999), new GradeParams()), "REMEDY_SMOOTH", "level ends");
                Want(Of(200f, valley, GradeParams.SkiWay(new GradeParams())), "REMEDY_FILL", "Dig only in a valley");
                Want(Of(200f, valley, Smooth(true)), "REMEDY_FILL", "Dig only in a valley, the check on");
                Want(Of(400f, hump, GradeParams.SkiWay(new GradeParams())), "REMEDY_SMOOTH", "Dig only over a hump");
                Want(Of(700f, gorge, new GradeParams()), "REMEDY_TBAR", "a gorge");
                Want(Of(700f, gorge, Smooth()), "REMEDY_TBAR", "a gorge, the check on");
                Want(Of(700f, gorge, Smooth(), false), "REMEDY_DEEP", "a gorge, no T-bar");
                Want(Of(700f, gorge, new GradeParams(), false), "REMEDY_AROUND", "a gorge, no T-bar, the check off");

                // trails: the T-bar's own limits
                string Trail(float len, Func<float2, float> ground, bool tbar = true, params float4[] lifts)
                {
                    GradePath path = GradePath.Build(Line(float2.zero, new float2(len, 0f)), 2f);
                    var h = new ClimbHelp { TBar = tbar, Height = ground };
                    TrackClimb c = TrackClimbRules.OnGround(path, ground, TrackClimbRules.SpeedCap(false), lifts, out float[] y);
                    return TrackClimbRules.Msg(c, path, y, h).Remedy;
                }
                Func<float2, float> toLift = Knots(0, 1000, 400, 960, 700, 978);
                Want(Trail(700f, toLift), "REMEDY_TBAR", "a trail, 6 % up for 300 m");
                Want(Trail(700f, toLift, false), "REMEDY_AROUND", "the same, no T-bar to build");
                Want(Trail(280f, Knots(0, 1000, 200, 940, 280, 980)), "REMEDY_AROUND", "80 m at 50 %: too steep and too short");
                Want(Trail(400f, Knots(0, 1000, 200, 940, 400, 998)), "REMEDY_TBAR", "29 % up");
                Want(Trail(420f, Knots(0, 1000, 200, 900, 420, 1010)), "REMEDY_AROUND", "over 45 %");
                Want(Trail(700f, x => toLift(x) + 0.25f * x.y), "REMEDY_AROUND", "a side slope of 25 %");
                Want(Trail(2000f, Knots(0, 1100, 400, 960, 2000, 1050)), "REMEDY_AROUND", "longer than a T-bar can be");
                Want(Trail(1400f, Knots(0, 1000, 300, 950, 500, 970, 900, 900, 1100, 925, 1400, 890)), "REMEDY_AROUND", "two climbs: one T-bar is not enough");

                // a lift that stands already
                Want(Trail(700f, toLift, true, new float4(410f, 20f, 690f, 20f)), null, "a lift beside the climb");
                Want(Trail(700f, toLift, true, new float4(690f, 20f, 410f, 20f)), "REMEDY_TBAR", "a lift that comes down there");
                Want(Trail(700f, toLift, true, new float4(410f, 20f, 560f, 20f)), "REMEDY_TBAR", "a lift that ends halfway");
                Want(Trail(700f, toLift, true, new float4(410f, 90f, 690f, 90f)), "REMEDY_TBAR", "a lift 90 m away");
                Want(Trail(700f, toLift, true, new float4(0f, 0f, 1f, 1f), new float4(410f, 20f, 690f, 20f)), null, "the second lift of the list");
                Want(Trail(1400f, Knots(0, 1000, 300, 950, 500, 970, 900, 900, 1100, 925, 1400, 890), true, new float4(300f, 10f, 500f, 10f)), "REMEDY_TBAR", "two climbs, one with a lift");

                // after the build
                GradeMsg m = GradeMsg.Of("UPHILL_HELP", ("CLIMB", 12f));
                Check(TrackClimbRules.Built(m.With("REMEDY_AROUND")).Key == "UPHILL" && TrackClimbRules.Built(m.With("REMEDY_AROUND")).Remedy == null && TrackClimbRules.Built(m.With("REMEDY_DEEP")).Key == "UPHILL"
                      && TrackClimbRules.Built(m.With("REMEDY_TBAR")).Remedy == "REMEDY_TBAR" && TrackClimbRules.Built(m.With("REMEDY_SMOOTH")).Remedy == "REMEDY_SMOOTH" && TrackClimbRules.Built(GradeMsg.Empty).IsEmpty
                      && m.With("REMEDY_TBAR").Signature != m.With("REMEDY_SMOOTH").Signature, W + " after the build", "no way around any more");
            }
        }
    }
}
