// Plane geometry for the spikes: ring area, point in ring, ray and distance to a ring, and a boolean raster with polygon / triangle
// fill, XOR and a symmetric Hausdorff distance of two regions' outlines (exact Euclidean distance transform, Felzenszwalb).
using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace TrailSpikes
{
    internal static class Geo
    {
        public static double SignedArea(IReadOnlyList<float2> p)
        {
            double a = 0.0;
            for (int i = 0, j = p.Count - 1; i < p.Count; j = i++)
                a += (double)p[j].x * p[i].y - (double)p[i].x * p[j].y;
            return 0.5 * a;
        }

        public static double Area(IReadOnlyList<float2> p) => Math.Abs(SignedArea(p));

        public static double Perimeter(IReadOnlyList<float2> p)
        {
            double s = 0.0;
            for (int i = 0, j = p.Count - 1; i < p.Count; j = i++)
                s += math.distance((double2)p[j], (double2)p[i]);
            return s;
        }

        public static bool Inside(double2 q, IReadOnlyList<float2> ring)
        {
            bool inside = false;
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            {
                double ax = ring[i].x, ay = ring[i].y, bx = ring[j].x, by = ring[j].y;
                if ((ay > q.y) != (by > q.y) && q.x < (bx - ax) * (q.y - ay) / (by - ay) + ax)
                    inside = !inside;
            }
            return inside;
        }

        /// <summary>Distance from q to the nearest ring edge.</summary>
        public static double DistToRing(double2 q, IReadOnlyList<float2> ring)
        {
            double best = double.MaxValue;
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
                best = Math.Min(best, DistToSegment(q, ring[j], ring[i]));
            return best;
        }

        public static double DistToSegment(double2 q, double2 a, double2 b)
        {
            double2 ab = b - a;
            double l2 = math.dot(ab, ab);
            double t = l2 > 0.0 ? math.saturate(math.dot(q - a, ab) / l2) : 0.0;
            return math.distance(q, a + t * ab);
        }

        /// <summary>The first hit of the ray o + t d (t &gt; eps) with a ring edge, or +inf.</summary>
        public static double Ray(double2 o, double2 d, IReadOnlyList<float2> ring, double eps = 1e-6)
        {
            double best = double.PositiveInfinity;
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            {
                double2 a = ring[j], b = ring[i];
                double2 e = b - a;
                double den = d.x * e.y - d.y * e.x;
                if (Math.Abs(den) < 1e-12)
                    continue;
                double2 ao = a - o;
                double t = (ao.x * e.y - ao.y * e.x) / den;
                double u = (ao.x * d.y - ao.y * d.x) / den;
                if (t > eps && u >= 0.0 && u <= 1.0 && t < best)
                    best = t;
            }
            return best;
        }
    }

    /// <summary>A boolean raster over a rectangle, cell centers at x0 + (i + 0.5) cell.</summary>
    internal sealed class Raster
    {
        public readonly double X0, Z0, Cell;
        public readonly int Nx, Nz;
        public readonly bool[] M;

        public Raster(double x0, double z0, double cell, int nx, int nz)
        {
            X0 = x0; Z0 = z0; Cell = cell; Nx = nx; Nz = nz;
            M = new bool[nx * nz];
        }

        public static Raster Around(IEnumerable<float2> pts, double cell, double margin)
        {
            double minX = double.MaxValue, minZ = double.MaxValue, maxX = double.MinValue, maxZ = double.MinValue;
            foreach (float2 p in pts)
            {
                minX = Math.Min(minX, p.x); maxX = Math.Max(maxX, p.x);
                minZ = Math.Min(minZ, p.y); maxZ = Math.Max(maxZ, p.y);
            }
            minX -= margin; minZ -= margin; maxX += margin; maxZ += margin;
            int nx = (int)Math.Ceiling((maxX - minX) / cell) + 1, nz = (int)Math.Ceiling((maxZ - minZ) / cell) + 1;
            return new Raster(minX, minZ, cell, nx, nz);
        }

        public Raster Blank() => new Raster(X0, Z0, Cell, Nx, Nz);

        /// <summary>Scanline fill of a simple polygon (even-odd), cells whose center is inside.</summary>
        public void FillPolygon(IReadOnlyList<float2> ring)
        {
            var xs = new List<double>();
            for (int k = 0; k < Nz; k++)
            {
                double z = Z0 + (k + 0.5) * Cell;
                xs.Clear();
                for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
                {
                    double ay = ring[i].y, by = ring[j].y;
                    if ((ay > z) != (by > z))
                        xs.Add(ring[i].x + (z - ay) * (ring[j].x - ring[i].x) / (by - ay));
                }
                xs.Sort();
                for (int p = 0; p + 1 < xs.Count; p += 2)
                    FillSpan(k, xs[p], xs[p + 1]);
            }
        }

        private void FillSpan(int k, double xa, double xb)
        {
            int i0 = Math.Max(0, (int)Math.Ceiling((xa - X0) / Cell - 0.5));
            int i1 = Math.Min(Nx - 1, (int)Math.Floor((xb - X0) / Cell - 0.5));
            for (int i = i0; i <= i1; i++)
                M[k * Nx + i] = true;
        }

        public void FillTriangle(double2 a, double2 b, double2 c)
        {
            double minZ = Math.Min(a.y, Math.Min(b.y, c.y)), maxZ = Math.Max(a.y, Math.Max(b.y, c.y));
            int k0 = Math.Max(0, (int)Math.Ceiling((minZ - Z0) / Cell - 0.5)), k1 = Math.Min(Nz - 1, (int)Math.Floor((maxZ - Z0) / Cell - 0.5));
            Span<double> xs = stackalloc double[3];
            for (int k = k0; k <= k1; k++)
            {
                double z = Z0 + (k + 0.5) * Cell;
                int n = 0;
                Edge(a, b, z, xs, ref n);
                Edge(b, c, z, xs, ref n);
                Edge(c, a, z, xs, ref n);
                if (n < 2)
                    continue;
                double lo = Math.Min(xs[0], xs[1]), hi = Math.Max(xs[0], xs[1]);
                if (n == 3)
                {
                    lo = Math.Min(lo, xs[2]);
                    hi = Math.Max(hi, xs[2]);
                }
                FillSpan(k, lo, hi);
            }
        }

        private static void Edge(double2 p, double2 q, double z, Span<double> xs, ref int n)
        {
            if ((p.y > z) != (q.y > z) && n < 3)
                xs[n++] = p.x + (z - p.y) * (q.x - p.x) / (q.y - p.y);
        }

        public long Count()
        {
            long c = 0;
            foreach (bool b in M)
                if (b)
                    c++;
            return c;
        }

        public double AreaM2 => Count() * Cell * Cell;

        public static long XorCount(Raster a, Raster b)
        {
            long c = 0;
            for (int i = 0; i < a.M.Length; i++)
                if (a.M[i] != b.M[i])
                    c++;
            return c;
        }

        private bool[] Boundary()
        {
            var o = new bool[M.Length];
            for (int k = 0; k < Nz; k++)
                for (int i = 0; i < Nx; i++)
                {
                    int id = k * Nx + i;
                    if (!M[id])
                        continue;
                    if (i == 0 || i == Nx - 1 || k == 0 || k == Nz - 1 || !M[id - 1] || !M[id + 1] || !M[id - Nx] || !M[id + Nx])
                        o[id] = true;
                }
            return o;
        }

        /// <summary>Symmetric Hausdorff distance (m) between the outlines of the two regions (same grid), and where the worst cell is.</summary>
        public static double Hausdorff(Raster a, Raster b, out double2 worstAt)
        {
            bool[] ba = a.Boundary(), bb = b.Boundary();
            double[] da = Edt(ba, a.Nx, a.Nz), db = Edt(bb, a.Nx, a.Nz);
            double worst = 0.0;
            int worstId = -1;
            for (int i = 0; i < ba.Length; i++)
            {
                if (ba[i] && db[i] > worst) { worst = db[i]; worstId = i; }
                if (bb[i] && da[i] > worst) { worst = da[i]; worstId = i; }
            }
            worstAt = worstId < 0 ? new double2(double.NaN) : new double2(a.X0 + (worstId % a.Nx + 0.5) * a.Cell, a.Z0 + (worstId / a.Nx + 0.5) * a.Cell);
            return Math.Sqrt(worst) * a.Cell;
        }

        /// <summary>Squared Euclidean distance (cells^2) to the nearest set cell.</summary>
        private static double[] Edt(bool[] seed, int nx, int nz)
        {
            const double Inf = 1e20;
            var g = new double[nx * nz];
            int n = Math.Max(nx, nz);
            var f = new double[n];
            var d = new double[n];
            var v = new int[n];
            var zz = new double[n + 1];
            for (int i = 0; i < seed.Length; i++)
                g[i] = seed[i] ? 0.0 : Inf;
            for (int x = 0; x < nx; x++)
            {
                for (int y = 0; y < nz; y++) f[y] = g[y * nx + x];
                Dt1(f, nz, d, v, zz);
                for (int y = 0; y < nz; y++) g[y * nx + x] = d[y];
            }
            for (int y = 0; y < nz; y++)
            {
                for (int x = 0; x < nx; x++) f[x] = g[y * nx + x];
                Dt1(f, nx, d, v, zz);
                for (int x = 0; x < nx; x++) g[y * nx + x] = d[x];
            }
            return g;
        }

        private static void Dt1(double[] f, int n, double[] d, int[] v, double[] z)
        {
            int k = 0;
            v[0] = 0;
            z[0] = double.NegativeInfinity;
            z[1] = double.PositiveInfinity;
            for (int q = 1; q < n; q++)
            {
                double s = ((f[q] + q * (double)q) - (f[v[k]] + v[k] * (double)v[k])) / (2.0 * q - 2.0 * v[k]);
                while (s <= z[k])
                {
                    k--;
                    s = ((f[q] + q * (double)q) - (f[v[k]] + v[k] * (double)v[k])) / (2.0 * q - 2.0 * v[k]);
                }
                k++;
                v[k] = q;
                z[k] = s;
                z[k + 1] = double.PositiveInfinity;
            }
            k = 0;
            for (int q = 0; q < n; q++)
            {
                while (z[k + 1] < q)
                    k++;
                d[q] = (q - v[k]) * (double)(q - v[k]) + f[v[k]];
            }
        }
    }
}
