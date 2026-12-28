// TB-RT: real trails with their real ground (real-trails.txt). Each must keep its band (S and P of the easiest line), on the ring that the game rates (RunSourceRules.TrailRing). The live estimate (TrailRules.Profile) sees the spine only:
// it may miss the band by one step at most, on two trails of the eleven at most (H, whose spine runs over a steeper roll than its
// easiest line, and C, whose easiest line cuts the inside of a bend).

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

    internal struct RealTrailSampler : IHeightSampler
    {
        public RealTrail Trail;

        public float Sample(float3 world) => Trail.HeightAt(world.xz);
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
            var grid = new SlopeGrid();
            var res = new SlopeResult();
            int missed = 0;
            foreach (RealTrail t in trails)
            {
                float2[] plan = RunSourceRules.TrailRing(t.Shape);
                var ring = new float3[plan.Length];
                for (int k = 0; k < plan.Length; k++)
                    ring[k] = new float3(plan[k].x, t.HeightAt(plan[k]), plan[k].y);
                var ground = new RealTrailSampler { Trail = t };
                SkiRunRater.Rate(ring, ring.Length, new double2(0.0, 0.0), ref ground, 3.5f, 0, grid, null, res, out _, out _, out _);
                Check(res.Connected && res.Band == t.Band, "TB-RT2",
                      $"trail {t.Name}: {res.Band}, want {t.Band} (S {res.DropGrade:P1}, P {res.RatingGrade:P1}, connected {res.Connected})");
                TrailProfile p = TrailRules.Profile(t.Shape, t.HeightAt);
                int off = Math.Abs((int)p.Band - (int)res.Band);
                Check(off <= 1, "TB-RT3", $"trail {t.Name}: the estimate reads {p.Band}, the rating {res.Band}");
                if (off != 0)
                    missed++;
            }
            Check(missed <= 2, "TB-RT4", missed + " of " + trails.Count + " estimates miss the band, want 2 at most");
        }
    }
}
