// The width-profile fit of the old-run conversion (1.1, PLAN-1.1 T5; T0-SPIKES.md S1): a run polygon -> one or more spines, each a center
// polyline with one width per point (W16), joined at junctions (branches). It is the spike's TrailFit (tests/TrailSpikes/TrailFit.cs)
// without the reflection and without the two-half-widths variant, so the game and the host classify a run the same way. MigrationBatch
// MB-F1 holds the two to the same class and area error on every corpus run.
//   1. The chordal axis: GroomerCenterline's triangulation of the outline (Clean, Subdivide, EarClip, MakeDelaunay) and the longest walk
//      through the triangle tree = the main spine.
//   2. Branches: a side subtree whose reach past the parent's half width is at least max(30 m, 1 x its own width) becomes a branch spine
//      anchored at the junction (depth <= 2). A Y-run fits only this way.
//   3. Free ends: trimmed by 0.75 x the width, then run out straight to the outline.
//   4. Widths: two perpendicular rays to the outline, each capped at 1.6 x the inscribed radius; the spine re-centered between the walls.
//   5. Storage: Douglas-Peucker over (x, z, width) at 1 m / 2 m.
// The regenerated outline (the ribbons of the stored spines) is compared with the old polygon on a raster (ConvertRaster): signed area
// error, XOR share and the symmetric Hausdorff distance of the outlines. TrailConvertRules routes on those numbers.
// Pure: System, System.Collections.Generic, Unity.Mathematics. Linked into tests/MigrationBatch.

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One fitted spine: center points, one full width per point. Parent = the index of the spine it branches from (-1 = main).</summary>
    public sealed class ConvertSpine
    {
        public List<double2> P = new List<double2>();
        public List<double> W = new List<double>();
        public int Parent = -1;
        public bool Anchored;
        public int Depth;
    }

    /// <summary>The fit of one outline. Fail = null when fitted (else a GroomerPathFail name or "NoArea").</summary>
    public sealed class ConvertFitResult
    {
        public string Fail;
        public double AreaM2, MainRouteM, Aspect;
        public int BranchesRejected;
        public readonly List<ConvertSpine> Spines = new List<ConvertSpine>();
        public readonly List<ConvertSpine> Stored = new List<ConvertSpine>();
    }

    /// <summary>How the stored spines match the old outline (ConvertFit.Compare).</summary>
    public struct ConvertMatch
    {
        public double AreaErr, Xor, HausdorffM, TrailAreaM2, MeanWidthM;
    }

    public static class ConvertFit
    {
        public const double SampleStepM = 4.0;
        public const int MaxDepth = 2;
        public const double BranchMinReachM = 30.0;
        public const double BranchReachPerWidth = 1.0;
        public const double WidthCapR = 1.6;
        public const double PosTolM = 1.0;
        public const double WidthTolM = 2.0;
        public const double MinAreaM2 = 200.0;
        public const double EndTrimWidths = 0.75;

        /// <summary>The fit of <paramref name="outline"/> (plan ring, any winding). Never throws on a bad ring: Fail names it.</summary>
        public static ConvertFitResult Fit(float2[] outline)
        {
            var r = new ConvertFitResult();
            double2[] ring = GroomerCenterline.Clean(outline, out GroomerPathFail cleanFail);
            if (ring == null)
            {
                r.Fail = cleanFail.ToString();
                return r;
            }
            double area = GroomerCenterline.SignedArea(ring);
            if (area < 0.0)
                Array.Reverse(ring);
            area = Math.Abs(area);
            r.AreaM2 = area;
            var ringF = new float2[ring.Length];
            for (int i = 0; i < ring.Length; i++)
                ringF[i] = (float2)ring[i];
            if (area < MinAreaM2)
            {
                r.Fail = "NoArea";
                return r;
            }
            if (!GroomerCenterline.IsSimple(ring))
            {
                r.Fail = "NotSimple";
                return r;
            }
            double perimeter = GroomerCenterline.Perimeter(ring);
            double2[] fine = GroomerCenterline.Subdivide(ring, perimeter, area);
            var tris = new List<int>(3 * fine.Length);
            if (!GroomerCenterline.EarClip(fine, tris))
            {
                r.Fail = "NoTriangulation";
                return r;
            }
            int[] t = tris.ToArray();
            int[] nbr = GroomerCenterline.BuildNeighbors(t);
            if (nbr == null)
            {
                r.Fail = "NoTriangulation";
                return r;
            }
            GroomerCenterline.MakeDelaunay(fine, t, nbr);
            int n = t.Length / 3;
            var c = new double2[n];
            var ta = new double[n];
            for (int i = 0; i < n; i++)
            {
                double2 a = fine[t[3 * i]], b = fine[t[3 * i + 1]], d = fine[t[3 * i + 2]];
                c[i] = (a + b + d) / 3.0;
                ta[i] = 0.5 * Math.Abs((b.x - a.x) * (d.y - a.y) - (b.y - a.y) * (d.x - a.x));
            }

            // ---- the tree walks
            var w = new Walk(n);
            var blocked = new bool[n];
            int ta0 = w.Farthest(0, c[0], fine, t, nbr, c, blocked, out int visited, out _);
            if (visited != n)
            {
                r.Fail = "NoTriangulation";
                return r;
            }
            int tb = w.Farthest(ta0, c[ta0], fine, t, nbr, c, blocked, out _, out double _);
            if (ta0 == tb)
            {
                r.Fail = "NotACorridor";
                return r;
            }
            var mainTris = new List<int>();
            var mainPts = new List<double2> { c[tb] };
            for (int q = tb; q != ta0; q = w.Parent[q])
            {
                mainTris.Add(q);
                mainPts.Add(w.Entry[q]);
            }
            mainTris.Add(ta0);
            mainPts.Add(c[ta0]);
            foreach (int q in mainTris)
                blocked[q] = true;
            r.MainRouteM = PolyLen(mainPts);
            r.Aspect = r.MainRouteM * r.MainRouteM / area;

            var raw = new List<RawSpine> { new RawSpine(mainPts, -1, 0, area / Math.Max(1.0, r.MainRouteM)) };
            var queue = new Queue<(int Spine, List<int> Tris, int Depth)>();
            queue.Enqueue((0, mainTris, 0));
            while (queue.Count > 0)
            {
                var (si, routeTris, depth) = queue.Dequeue();
                foreach (int rt in routeTris)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        int u = nbr[3 * rt + k];
                        if (u < 0 || blocked[u])
                            continue;
                        double2 mouth = 0.5 * (fine[t[3 * rt + k]] + fine[t[3 * rt + (k + 1) % 3]]);
                        int f = w.Farthest(u, mouth, fine, t, nbr, c, blocked, out _, out double lf);
                        double compArea = 0.0;
                        var comp = new List<int>();
                        for (int q = 0; q < n; q++)
                            if (w.Dist[q] >= 0.0)
                            {
                                compArea += ta[q];
                                comp.Add(q);
                            }
                        double branchLen = math.distance(c[rt], mouth) + lf;
                        double halfParent = ConvertGeo.DistToRing(c[rt], ringF);
                        double wBranch = compArea / Math.Max(1.0, lf);
                        double reach = branchLen - halfParent;
                        bool accept = depth < MaxDepth && reach >= Math.Max(BranchMinReachM, BranchReachPerWidth * wBranch);
                        if (!accept)
                        {
                            if (reach >= BranchMinReachM)
                                r.BranchesRejected++;
                            foreach (int q in comp)
                                blocked[q] = true;
                            continue;
                        }
                        var path = new List<int>();
                        for (int q = f; q != -1; q = w.Parent[q])
                            path.Add(q);
                        path.Reverse();
                        var pts = new List<double2> { c[rt] };
                        foreach (int q in path)
                            pts.Add(w.Entry[q]);
                        pts.Add(c[f]);
                        foreach (int q in path)
                            blocked[q] = true;
                        raw.Add(new RawSpine(pts, si, depth + 1, wBranch));
                        queue.Enqueue((raw.Count - 1, path, depth + 1));
                    }
                }
            }

            // ---- spines: resample, smooth, run the free ends out, widths
            for (int i = 0; i < raw.Count; i++)
            {
                RawSpine rs = raw[i];
                var s = new ConvertSpine { Parent = rs.Parent, Anchored = rs.Parent >= 0, Depth = rs.Depth };
                double rawLen = PolyLen(rs.Pts);
                double trim = Math.Min(Math.Max(EndTrimWidths * rs.WEst, 4.0), 0.3 * rawLen);
                List<double2> p = Resample(rs.Pts, SampleStepM);
                p = TrimEnd(p, trim, false);
                if (rs.Parent < 0)
                    p = TrimEnd(p, trim, true);
                double window = Math.Min(Math.Max(0.5 * rs.WEst, 4.0), 12.0);
                int half = (int)Math.Round(window / SampleStepM);
                if (half > 0 && p.Count > 4)
                    p = Smooth(p, half, 3, true);
                if (!s.Anchored)
                    p = Extend(p, true, ringF, rs.WEst, SampleStepM);
                p = Extend(p, false, ringF, rs.WEst, SampleStepM);
                s.P = p;
                Widths(s, ringF, true);
                if (half > 0 && s.P.Count > 4)
                    s.P = Smooth(s.P, half, 1, s.Anchored);
                Widths(s, ringF, false);
                FixEnds(s, r.Spines);
                r.Spines.Add(s);
            }
            foreach (ConvertSpine s in r.Spines)
                r.Stored.Add(Simplify(s, PosTolM, WidthTolM));
            return r;
        }

        private sealed class RawSpine
        {
            public readonly List<double2> Pts;
            public readonly int Parent, Depth;
            public readonly double WEst;
            public RawSpine(List<double2> pts, int parent, int depth, double wEst)
            {
                Pts = pts;
                Parent = parent;
                Depth = depth;
                WEst = wEst;
            }
        }

        /// <summary>The stored spines' ribbons against the old outline on one raster: area error, XOR share, Hausdorff (T0 S1's measure).
        /// The cell is the mean width / 12 within 0.5-2 m.</summary>
        public static ConvertMatch Compare(float2[] ring, ConvertFitResult fit)
        {
            var m = new ConvertMatch { AreaErr = double.NaN, Xor = double.NaN, HausdorffM = double.NaN };
            double area = ConvertGeo.Area(ring);
            m.MeanWidthM = fit.MainRouteM > 0 ? area / fit.MainRouteM : 2.0 * area / Math.Max(1e-6, ConvertGeo.Perimeter(ring));
            if (fit.Fail != null || fit.Stored.Count == 0)
                return m;
            double cell = Math.Min(Math.Max(m.MeanWidthM / 12.0, 0.5), 2.0);
            var pts = new List<float2>(ring);
            double maxW = 0.0;
            foreach (ConvertSpine sp in fit.Stored)
            {
                foreach (double2 p in sp.P)
                    pts.Add((float2)p);
                foreach (double wv in sp.W)
                    maxW = Math.Max(maxW, wv);
            }
            ConvertRaster a = ConvertRaster.Around(pts, cell, 0.6 * maxW + 4.0 * cell);
            ConvertRaster b = a.Blank();
            a.FillPolygon(ring);
            Rasterize(fit.Stored, b);
            double aa = a.AreaM2, bb = b.AreaM2;
            m.TrailAreaM2 = bb;
            m.AreaErr = aa > 0 ? (bb - aa) / aa : double.NaN;
            m.Xor = aa > 0 ? ConvertRaster.XorCount(a, b) * cell * cell / aa : double.NaN;
            m.HausdorffM = bb > 0 ? ConvertRaster.Hausdorff(a, b) : double.NaN;
            return m;
        }

        // ------------------------------------------------------------------ walks
        private sealed class Walk
        {
            public readonly int[] Parent;
            public readonly double[] Dist;
            public readonly double2[] Entry;
            private readonly int[] m_Stack;

            public Walk(int n)
            {
                Parent = new int[n];
                Dist = new double[n];
                Entry = new double2[n];
                m_Stack = new int[n];
            }

            /// <summary>The farthest triangle (path length) from <paramref name="start"/> entered at <paramref name="startPoint"/>, over the
            /// triangles not blocked. Dist &gt;= 0 marks the triangles reached.</summary>
            public int Farthest(int start, double2 startPoint, double2[] p, int[] t, int[] nbr, double2[] c, bool[] blocked, out int visited, out double bestScore)
            {
                for (int i = 0; i < Dist.Length; i++)
                    Dist[i] = -1.0;
                int top = 0, best = start;
                bestScore = -1.0;
                m_Stack[top++] = start;
                Parent[start] = -1;
                Dist[start] = 0.0;
                Entry[start] = startPoint;
                visited = 0;
                while (top > 0)
                {
                    int tri = m_Stack[--top];
                    visited++;
                    double score = Dist[tri] + math.distance(Entry[tri], c[tri]);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = tri;
                    }
                    for (int k = 0; k < 3; k++)
                    {
                        int u = nbr[3 * tri + k];
                        if (u < 0 || Dist[u] >= 0.0 || blocked[u])
                            continue;
                        Parent[u] = tri;
                        Entry[u] = 0.5 * (p[t[3 * tri + k]] + p[t[3 * tri + (k + 1) % 3]]);
                        Dist[u] = Dist[tri] + math.distance(Entry[tri], Entry[u]);
                        m_Stack[top++] = u;
                    }
                }
                return best;
            }
        }

        // ------------------------------------------------------------------ polylines
        public static double PolyLen(IReadOnlyList<double2> p)
        {
            double s = 0.0;
            for (int i = 1; i < p.Count; i++)
                s += math.distance(p[i - 1], p[i]);
            return s;
        }

        public static List<double2> Resample(IReadOnlyList<double2> p, double step)
        {
            double len = PolyLen(p);
            int count = Math.Max(2, (int)Math.Ceiling(len / step) + 1);
            var o = new List<double2>(count);
            int seg = 0;
            double segStart = 0.0, segLen = p.Count > 1 ? math.distance(p[0], p[1]) : 0.0;
            for (int i = 0; i < count; i++)
            {
                double s = len * i / (count - 1);
                while (s > segStart + segLen && seg < p.Count - 2)
                {
                    segStart += segLen;
                    seg++;
                    segLen = math.distance(p[seg], p[seg + 1]);
                }
                double f = segLen > 0.0 ? math.saturate((s - segStart) / segLen) : 0.0;
                o.Add(math.lerp(p[seg], p[Math.Min(seg + 1, p.Count - 1)], f));
            }
            return o;
        }

        private static List<double2> Smooth(List<double2> p, int half, int passes, bool keepFirst)
        {
            int n = p.Count;
            double2[] a = p.ToArray();
            var sum = new double2[n + 1];
            for (int pass = 0; pass < passes; pass++)
            {
                for (int i = 0; i < n; i++)
                    sum[i + 1] = sum[i] + a[i];
                var b = new double2[n];
                for (int i = 0; i < n; i++)
                {
                    int h = Math.Min(half, Math.Min(i, n - 1 - i));
                    b[i] = (sum[i + h + 1] - sum[i - h]) / (2 * h + 1);
                }
                a = b;
            }
            if (keepFirst)
                a[0] = p[0];
            return new List<double2>(a);
        }

        private static List<double2> TrimEnd(List<double2> p, double dist, bool atStart)
        {
            if (p.Count < 3 || !(dist > 0.0))
                return p;
            var o = new List<double2>(p);
            if (atStart)
                o.Reverse();
            double acc = 0.0;
            while (o.Count > 2)
            {
                double seg = math.distance(o[o.Count - 1], o[o.Count - 2]);
                if (acc + seg > dist)
                    break;
                acc += seg;
                o.RemoveAt(o.Count - 1);
            }
            if (atStart)
                o.Reverse();
            return o;
        }

        /// <summary>Runs a free end out along its own direction to the outline (at most 4 estimated widths).</summary>
        private static List<double2> Extend(List<double2> p, bool atStart, float2[] ring, double wEst, double step)
        {
            if (p.Count < 2)
                return p;
            int n = p.Count;
            int back = Math.Min(n - 1, Math.Max(3, (int)Math.Round(0.5 * wEst / step)));
            double2 end = atStart ? p[0] : p[n - 1];
            double2 prev = atStart ? p[back] : p[n - 1 - back];
            double2 d = end - prev;
            double len = math.length(d);
            if (len < 1e-6)
                return p;
            d /= len;
            double hit = ConvertGeo.Ray(end, d, ring);
            if (double.IsInfinity(hit) || hit > 4.0 * Math.Max(wEst, 10.0))
                return p;
            var add = new List<double2>();
            int k = Math.Max(1, (int)Math.Ceiling(hit / step));
            for (int i = 1; i <= k; i++)
                add.Add(end + d * (hit * i / k - (i == k ? 0.05 : 0.0)));
            var o = new List<double2>(n + k);
            if (atStart)
            {
                add.Reverse();
                o.AddRange(add);
                o.AddRange(p);
            }
            else
            {
                o.AddRange(p);
                o.AddRange(add);
            }
            return o;
        }

        private static void Widths(ConvertSpine s, float2[] ring, bool recenter)
        {
            int n = s.P.Count;
            var w = new double[n];
            var shift = new double2[n];
            for (int i = 0; i < n; i++)
            {
                double2 a = s.P[Math.Max(0, i - 1)], b = s.P[Math.Min(n - 1, i + 1)];
                double2 tg = b - a;
                double l = math.length(tg);
                if (l < 1e-9)
                {
                    w[i] = double.NaN;
                    continue;
                }
                tg /= l;
                var nm = new double2(-tg.y, tg.x);
                double2 q = s.P[i];
                if (!ConvertGeo.Inside(q, ring))
                {
                    w[i] = double.NaN;
                    continue;
                }
                double rIn = ConvertGeo.DistToRing(q, ring);
                double cap = Math.Max(WidthCapR * rIn, 0.5);
                double tl = Math.Min(ConvertGeo.Ray(q, nm, ring), cap), tr = Math.Min(ConvertGeo.Ray(q, -nm, ring), cap);
                w[i] = tl + tr;
                shift[i] = nm * (0.5 * (tl - tr));
            }
            FillNaN(w);
            if (recenter)
                for (int i = s.Anchored ? 1 : 0; i < n; i++)
                    s.P[i] += shift[i];
            s.W = SmoothWidths(w);
        }

        /// <summary>NaN gaps (outside, degenerate): the nearest valid value.</summary>
        private static void FillNaN(double[] w)
        {
            int n = w.Length;
            var src = (double[])w.Clone();
            for (int i = 0; i < n; i++)
                if (double.IsNaN(src[i]))
                {
                    double v = double.NaN;
                    for (int d = 1; d < n && double.IsNaN(v); d++)
                    {
                        if (i - d >= 0 && !double.IsNaN(src[i - d]))
                            v = src[i - d];
                        else if (i + d < n && !double.IsNaN(src[i + d]))
                            v = src[i + d];
                    }
                    w[i] = double.IsNaN(v) ? 1.0 : v;
                }
        }

        /// <summary>Median of 5, then mean of 3.</summary>
        private static List<double> SmoothWidths(double[] w)
        {
            int n = w.Length;
            var m = new double[n];
            var win = new List<double>(5);
            for (int i = 0; i < n; i++)
            {
                win.Clear();
                for (int d = -2; d <= 2; d++)
                    if (i + d >= 0 && i + d < n)
                        win.Add(w[i + d]);
                win.Sort();
                m[i] = win[win.Count / 2];
            }
            var o = new List<double>(n);
            for (int i = 0; i < n; i++)
            {
                double sum = 0.0;
                int k = 0;
                for (int d = -1; d <= 1; d++)
                    if (i + d >= 0 && i + d < n)
                    {
                        sum += m[i + d];
                        k++;
                    }
                o.Add(sum / k);
            }
            return o;
        }

        /// <summary>Butt ends: the last half width before a free end takes the width just inside it; an anchored root takes the width just
        /// outside the parent's corridor.</summary>
        private static void FixEnds(ConvertSpine s, List<ConvertSpine> done)
        {
            int n = s.P.Count;
            if (n < 3)
                return;
            var sorted = new List<double>(s.W);
            sorted.Sort();
            double med = sorted[n / 2];
            double acc = 0.0;
            int k = n - 1;
            while (k > 0 && acc < 0.5 * med)
            {
                acc += math.distance(s.P[k], s.P[k - 1]);
                k--;
            }
            for (int i = k + 1; i < n; i++)
                s.W[i] = s.W[k];
            if (!s.Anchored)
            {
                acc = 0.0;
                k = 0;
                while (k < n - 1 && acc < 0.5 * med)
                {
                    acc += math.distance(s.P[k], s.P[k + 1]);
                    k++;
                }
                for (int i = 0; i < k; i++)
                    s.W[i] = s.W[k];
            }
            else if (s.Parent >= 0 && s.Parent < done.Count)
            {
                ConvertSpine par = done[s.Parent];
                int best = 0;
                double bd = double.MaxValue;
                for (int i = 0; i < par.P.Count; i++)
                {
                    double d = math.distance(par.P[i], s.P[0]);
                    if (d < bd)
                    {
                        bd = d;
                        best = i;
                    }
                }
                double halfParent = 0.5 * par.W[best];
                acc = 0.0;
                k = 0;
                while (k < n - 1 && acc < halfParent)
                {
                    acc += math.distance(s.P[k], s.P[k + 1]);
                    k++;
                }
                for (int i = 0; i < k; i++)
                    s.W[i] = s.W[k];
            }
        }

        /// <summary>Douglas-Peucker over (x, z, width): a point stays when its distance to the chord exceeds posTol or its width differs from
        /// the chord's linear width by more than widthTol.</summary>
        public static ConvertSpine Simplify(ConvertSpine s, double posTol, double widthTol)
        {
            int n = s.P.Count;
            var keep = new bool[n];
            keep[0] = keep[n - 1] = true;
            var stack = new Stack<(int, int)>();
            stack.Push((0, n - 1));
            var arc = new double[n];
            for (int i = 1; i < n; i++)
                arc[i] = arc[i - 1] + math.distance(s.P[i - 1], s.P[i]);
            while (stack.Count > 0)
            {
                var (a, b) = stack.Pop();
                if (b - a < 2)
                    continue;
                double worst = 1.0;
                int wi = -1;
                for (int i = a + 1; i < b; i++)
                {
                    double f = arc[b] > arc[a] ? (arc[i] - arc[a]) / (arc[b] - arc[a]) : 0.0;
                    double wl = s.W[a] + f * (s.W[b] - s.W[a]);
                    double e = Math.Max(ConvertGeo.DistToSegment(s.P[i], s.P[a], s.P[b]) / posTol, Math.Abs(s.W[i] - wl) / widthTol);
                    if (e > worst)
                    {
                        worst = e;
                        wi = i;
                    }
                }
                if (wi < 0)
                    continue;
                keep[wi] = true;
                stack.Push((a, wi));
                stack.Push((wi, b));
            }
            var o = new ConvertSpine { Parent = s.Parent, Anchored = s.Anchored, Depth = s.Depth };
            for (int i = 0; i < n; i++)
                if (keep[i])
                {
                    o.P.Add(s.P[i]);
                    o.W.Add(s.W[i]);
                }
            return o;
        }

        /// <summary>Fills the ribbon of every spine (linear width between points, densified to 2 m, butt ends) into <paramref name="r"/>.</summary>
        public static void Rasterize(IEnumerable<ConvertSpine> spines, ConvertRaster r)
        {
            foreach (ConvertSpine s in spines)
            {
                var p = new List<double2>();
                var w = new List<double>();
                for (int i = 0; i + 1 < s.P.Count; i++)
                {
                    int k = Math.Max(1, (int)Math.Ceiling(math.distance(s.P[i], s.P[i + 1]) / 2.0));
                    for (int j = 0; j < k; j++)
                    {
                        double f = (double)j / k;
                        p.Add(math.lerp(s.P[i], s.P[i + 1], f));
                        w.Add(s.W[i] + f * (s.W[i + 1] - s.W[i]));
                    }
                }
                p.Add(s.P[s.P.Count - 1]);
                w.Add(s.W[s.W.Count - 1]);
                int n = p.Count;
                if (n < 2)
                    continue;
                var left = new double2[n];
                var right = new double2[n];
                for (int i = 0; i < n; i++)
                {
                    double2 tg = p[Math.Min(n - 1, i + 1)] - p[Math.Max(0, i - 1)];
                    double l = math.length(tg);
                    tg = l > 1e-9 ? tg / l : new double2(1, 0);
                    var nm = new double2(-tg.y, tg.x);
                    left[i] = p[i] + nm * (0.5 * w[i]);
                    right[i] = p[i] - nm * (0.5 * w[i]);
                }
                for (int i = 0; i + 1 < n; i++)
                {
                    r.FillTriangle(left[i], left[i + 1], right[i + 1]);
                    r.FillTriangle(left[i], right[i + 1], right[i]);
                }
            }
        }
    }

    /// <summary>Plane geometry of the fit: ring area, point in ring, ray and distance to a ring.</summary>
    public static class ConvertGeo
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

    /// <summary>A boolean raster over a rectangle, cell centers at x0 + (i + 0.5) cell (the fit's measure).</summary>
    public sealed class ConvertRaster
    {
        public readonly double X0, Z0, Cell;
        public readonly int Nx, Nz;
        public readonly bool[] M;

        public ConvertRaster(double x0, double z0, double cell, int nx, int nz)
        {
            X0 = x0;
            Z0 = z0;
            Cell = cell;
            Nx = nx;
            Nz = nz;
            M = new bool[nx * nz];
        }

        public static ConvertRaster Around(IEnumerable<float2> pts, double cell, double margin)
        {
            double minX = double.MaxValue, minZ = double.MaxValue, maxX = double.MinValue, maxZ = double.MinValue;
            foreach (float2 p in pts)
            {
                minX = Math.Min(minX, p.x);
                maxX = Math.Max(maxX, p.x);
                minZ = Math.Min(minZ, p.y);
                maxZ = Math.Max(maxZ, p.y);
            }
            minX -= margin;
            minZ -= margin;
            maxX += margin;
            maxZ += margin;
            int nx = (int)Math.Ceiling((maxX - minX) / cell) + 1, nz = (int)Math.Ceiling((maxZ - minZ) / cell) + 1;
            return new ConvertRaster(minX, minZ, cell, nx, nz);
        }

        public ConvertRaster Blank() => new ConvertRaster(X0, Z0, Cell, Nx, Nz);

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
            var xs = new double[3];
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

        private static void Edge(double2 p, double2 q, double z, double[] xs, ref int n)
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

        public static long XorCount(ConvertRaster a, ConvertRaster b)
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

        /// <summary>Symmetric Hausdorff distance (m) between the outlines of the two regions (same grid).</summary>
        public static double Hausdorff(ConvertRaster a, ConvertRaster b)
        {
            bool[] ba = a.Boundary(), bb = b.Boundary();
            double[] da = Edt(ba, a.Nx, a.Nz), db = Edt(bb, a.Nx, a.Nz);
            double worst = 0.0;
            for (int i = 0; i < ba.Length; i++)
            {
                if (ba[i] && db[i] > worst)
                    worst = db[i];
                if (bb[i] && da[i] > worst)
                    worst = da[i];
            }
            return Math.Sqrt(worst) * a.Cell;
        }

        /// <summary>Squared Euclidean distance (cells^2) to the nearest set cell (Felzenszwalb).</summary>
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
                for (int y = 0; y < nz; y++)
                    f[y] = g[y * nx + x];
                Dt1(f, nz, d, v, zz);
                for (int y = 0; y < nz; y++)
                    g[y * nx + x] = d[y];
            }
            for (int y = 0; y < nz; y++)
            {
                for (int x = 0; x < nx; x++)
                    f[x] = g[y * nx + x];
                Dt1(f, nx, d, v, zz);
                for (int x = 0; x < nx; x++)
                    g[y * nx + x] = d[x];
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
