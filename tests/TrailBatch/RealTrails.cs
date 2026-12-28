// TB-RT: real trails with their real ground (real-trails.txt). Each must keep its band, rated as the game rates it: the ring
// (RunSourceRules.TrailRing) and the center line (SkiSlopeClassifier.AddSpine). The live estimate (TrailRules.Profile) sees the center line
// only: it may miss the band by one step at most, on one trail of the eleven at most (H, whose center line runs over a steeper roll than
// its easiest line). Then trails on made ground, where the center line is the easier way: zigzags, a traverse.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal sealed class RealTrail
    {
        public string Name;
        public SlopeBand Band;
        public TrailShape Shape;
        public readonly Dictionary<(int, int), float> Cells = new Dictionary<(int, int), float>();

        private const float StepM = 3.5f;

        /// <summary>The ground at a plan point: bilinear on the lattice; exactly the cell on a cell.</summary>
        public float HeightAt(float2 p)
        {
            double u = p.x / StepM, v = p.y / StepM;
            int i = (int)Math.Floor(u + 1e-4), j = (int)Math.Floor(v + 1e-4);
            float fx = (float)(u - i), fz = (float)(v - j);
            if (Math.Abs(fx) < 1e-3f && Math.Abs(fz) < 1e-3f)
                return Cell(i, j);
            return (Cell(i, j) * (1 - fx) + Cell(i + 1, j) * fx) * (1 - fz) + (Cell(i, j + 1) * (1 - fx) + Cell(i + 1, j + 1) * fx) * fz;
        }

        private float Cell(int i, int j) => Cells.TryGetValue((i, j), out float h) ? h : float.NaN;
    }

    internal struct GroundSampler : IHeightSampler
    {
        public Func<float2, float> HeightAt;

        public float Sample(float3 world) => HeightAt(world.xz);
    }

    internal static partial class Program
    {
        private static List<RealTrail> LoadRealTrails(string path)
        {
            var list = new List<RealTrail>();
            RealTrail t = null;
            foreach (string line in File.ReadLines(path))
            {
                string[] w = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (w.Length == 0 || w[0] == "#")
                    continue;
                if (w[0] == "T")
                {
                    list.Add(t = new RealTrail { Name = w[1], Band = (SlopeBand)int.Parse(w[2], CultureInfo.InvariantCulture) });
                }
                else if (w[0] == "P")
                {
                    t.Shape = new TrailShape(w.Length - 1);
                    for (int k = 1; k < w.Length; k++)
                    {
                        string[] c = w[k].Split(',');
                        t.Shape.Pos[k - 1] = new float2(float.Parse(c[0], CultureInfo.InvariantCulture), float.Parse(c[1], CultureInfo.InvariantCulture));
                        t.Shape.Width[k - 1] = float.Parse(c[2], CultureInfo.InvariantCulture);
                    }
                }
                else if (w[0] == "H")
                {
                    int j = int.Parse(w[1], CultureInfo.InvariantCulture), i = int.Parse(w[2], CultureInfo.InvariantCulture), cm = 0;
                    for (int k = 3; k < w.Length; k++)
                    {
                        cm += int.Parse(w[k], CultureInfo.InvariantCulture);
                        t.Cells[(i + k - 3, j)] = cm / 100f;
                    }
                }
            }
            return list;
        }

        private static void RealTrailTests()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "real-trails.txt");
            Check(File.Exists(path), "TB-RT1", "real-trails.txt is not beside the test host");
            if (!File.Exists(path))
                return;
            List<RealTrail> trails = LoadRealTrails(path);
            Check(trails.Count == 11, "TB-RT1", trails.Count + " trails, want 11");
            int missed = 0;
            foreach (RealTrail t in trails)
            {
                SlopeResult res = RateTrail(t.Shape, t.HeightAt);
                Check(res.Connected && res.Band == t.Band, "TB-RT2",
                      $"trail {t.Name}: {res.Band}, want {t.Band} (S {res.DropGrade:P1}, P {res.RatingGrade:P1}, connected {res.Connected})");
                TrailProfile p = TrailRules.Profile(t.Shape, t.HeightAt);
                int off = Math.Abs((int)p.Band - (int)res.Band);
                OneWindow("trail " + t.Name, t.Shape, t.HeightAt, res, p);
                Check(off <= 1, "TB-RT3", $"trail {t.Name}: the estimate reads {p.Band}, the rating {res.Band}");
                if (off != 0)
                    missed++;
            }
            Check(missed <= 1, "TB-RT4", missed + " of " + trails.Count + " estimates miss the band, want 1 at most");
            CenterLineTests();
        }

        /// <summary>A trail rated as the game rates it: the ring, then the center line (<paramref name="spine"/> false: the ring alone).</summary>
        private static SlopeResult RateTrail(TrailShape shape, Func<float2, float> heightAt, bool spine = true)
        {
            float2[] plan = RunSourceRules.TrailRing(shape);
            var ring = new float3[plan.Length];
            for (int k = 0; k < plan.Length; k++)
                ring[k] = new float3(plan[k].x, heightAt(plan[k]), plan[k].y);
            var ground = new GroundSampler { HeightAt = heightAt };
            var res = new SlopeResult();
            SkiRunRater.Rate(ring, ring.Length, new double2(0.0, 0.0), ref ground, 3.5f, 0, new SlopeGrid(), null, res, out _, out _, out _);
            if (spine)
                SkiSlopeClassifier.AddSpine(res, TrailRules.SpineOf(shape.Pos), heightAt);
            return res;
        }

        /// <summary>Five legs of 120 m, <paramref name="angleDeg"/> off the fall line (down = +x), drawn with the trail brush.</summary>
        private static TrailShape Zigzag(double angleDeg, float widthM)
        {
            const double Leg = 120.0;
            double c = Math.Cos(angleDeg * Math.PI / 180.0), s = Math.Sin(angleDeg * Math.PI / 180.0);
            var raw = new List<float3>();
            for (int k = 0; k < 5; k++)
                for (double d = 0.0; d < Leg; d += 4.0)
                    raw.Add(new float3((float)((k * Leg + d) * c), (float)((k % 2 == 0 ? d : Leg - d) * s), widthM));
            return TrailRules.Smooth(raw);
        }

        /// <summary>One window for P (RatingBandRules.PitchM): the finished trail never reads steeper or rates harder than the live estimate.</summary>
        private static void OneWindow(string what, TrailShape shape, Func<float2, float> heightAt, SlopeResult built, TrailProfile live)
        {
            float ring = RateTrail(shape, heightAt, spine: false).RatingGrade, want = math.min(ring, math.max(live.MaxGrade, SkiSlopeClassifier.GradeGreen));
            Check(math.abs(built.RatingGrade - want) < 1e-5f && built.Band <= live.Band, "TB-RT9",
                  $"{what}: built P {built.RatingGrade:P2} {built.Band}, drawn P {live.MaxGrade:P2} {live.Band}, the ring's P {ring:P2}");
        }

        /// <summary>The center line is a way down (SkiSlopeClassifier.AddSpine).</summary>
        private static void CenterLineTests()
        {
            // Along the legs an even face falls face x cos(angle). The straight way down across a wide bend is as steep as the face.
            foreach (var (face, angle, want) in new[]
                     {
                         (0.30f, 57.0, SlopeBand.Green), (0.50f, 57.0, SlopeBand.Blue),                               // S decides
                         (0.40f, 70.0, SlopeBand.Green), (0.50f, 70.0, SlopeBand.Green), (0.65f, 57.0, SlopeBand.Blue), // the ring's P alone is a band harder
                     })
                foreach (float width in new[] { 16f, 24f, 40f })
                {
                    TrailShape z = Zigzag(angle, width);
                    Func<float2, float> h = p => 1000f - face * p.x;
                    SlopeResult ring = RateTrail(z, h, spine: false), res = RateTrail(z, h);
                    TrailProfile p = TrailRules.Profile(z, h);
                    string w = $"zigzag on a {face:P0} face, {angle:F0} deg, {width:F0} m wide";
                    Console.WriteLine($"INFO  TB-RT5 {w}: ring S {ring.DropGrade:P1} P {ring.RatingGrade:P1} {ring.Band}; center line S {p.DropGrade:P1}; rated S {res.DropGrade:P1} P {res.RatingGrade:P1} {res.Band}");
                    Check(res.Connected && res.Band == want && p.Band == want, "TB-RT5", $"{w}: {res.Band}, the center line {p.Band}, want {want}");
                    Check(res.DropGrade <= p.DropGrade + 1e-5f && res.DropGrade <= res.RatingGrade, "TB-RT5", $"{w}: S {res.DropGrade:P1}, the center line {p.DropGrade:P1}, P {res.RatingGrade:P1}");
                }

            // Straight down the slope the ring reads the pitch over 20 m, the center line over 30 m: 24 m of 66 % are P 58 %, blue; 28 m are black
            TrailShape line = TrailRules.Line(new float2(0f, 0f), new float2(500f, 0f), 24f);
            Func<float2, float> pitch = p => 1000f - 0.25f * p.x - 0.41f * math.clamp(p.x - 240f, 0f, 24f);
            SlopeResult bare = RateTrail(line, pitch, spine: false), both = RateTrail(line, pitch);
            OneWindow("a 24 m pitch of 66 %", line, pitch, both, TrailRules.Profile(line, pitch));
            Check(bare.Band == SlopeBand.Black && both.Band == SlopeBand.Blue, "TB-RT6", $"a 24 m pitch of 66 %: ring {bare.Band} P {bare.RatingGrade:P1}, with the center line {both.Band} P {both.RatingGrade:P1}");

            // A trail along the slope: its center line hardly falls. Easier than the face it crosses, never Flat
            Func<float2, float> side = p => 1000f - 0.02f * p.x - 0.30f * p.y;
            SlopeResult across = RateTrail(line, side);
            Check(across.Band == SlopeBand.Green, "TB-RT7", $"a traverse at 2 % on a 30 % slope: {across.Band}, want Green");

            // No height on the center line, no center line: the ring's rating stays
            pitch = p => 1000f - 0.25f * p.x - 0.41f * math.clamp(p.x - 240f, 0f, 28f);
            SlopeResult kept = RateTrail(line, pitch);
            OneWindow("a 28 m pitch of 66 %", line, pitch, kept, TrailRules.Profile(line, pitch));
            float s0 = kept.DropGrade, p0 = kept.RatingGrade;
            SkiSlopeClassifier.AddSpine(kept, TrailRules.SpineOf(line.Pos), p => float.NaN);
            SkiSlopeClassifier.AddSpine(kept, null, p => 0f);
            Check(kept.DropGrade == s0 && kept.RatingGrade == p0 && kept.Band == SlopeBand.Black, "TB-RT8", "a spine without heights, or none, changed the rating");
        }
    }
}
