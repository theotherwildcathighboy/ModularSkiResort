// TrailFit (T0 spike S1 draft, host only): a run polygon -> one or more spines, each a center polyline with a width per point, joined
// at junctions (branches). The start is GroomerCenterline's chordal axis: the triangulation of the outline (the shipped code, called by
// reflection so the draft and the groomer share one triangulation) and the longest walk through the triangle tree. New here:
//   1. branches: every side subtree of the walk whose reach beyond the main corridor's half width is long enough becomes a branch
//      spine anchored at the junction (depth <= MaxDepth), instead of being dropped as the groomer does;
//   2. the free ends run out to the outline (the groomer trims them);
//   3. a width per sample from two perpendicular rays to the outline, each side capped at WidthCapR x the inscribed radius (so a
//      branch mouth or a bay does not blow the width up), with the sample re-centered between the two hits;
//   4. storage: a Douglas-Peucker pass over (x, z, width) with a position and a width tolerance, the points T2a would save
//      (SkiTrailPoint: x, z, width).
// The regenerated outline = the ribbon of each stored spine (linear width between points, butt ends), unioned.
// Pure: System, System.Collections.Generic, System.Reflection, Unity.Mathematics. If T5 adopts it, GroomerCenterline should expose
// its triangulation as an internal method instead of the reflection below.
using System;
using System.Collections.Generic;
using System.Reflection;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailSpikes
{
    internal sealed class TrailFitOptions
    {
        public double SampleStepM = 4.0;
        public bool Branches = true;
        public int MaxDepth = 2;
        public double BranchMinReachM = 30.0;          // a branch reaches at least this far past the parent's edge
        public double BranchReachPerWidth = EnvD("TRAILFIT_BRANCH_W", 1.0);     // ... and at least this many of its own mean widths
        public double WidthCapR = 1.6;                 // a side's ray is capped at this many inscribed radii
        public double PosTolM = 1.0;                   // storage: center line tolerance
        public double WidthTolM = 2.0;                 // storage: width tolerance
        public bool HalfWidths;                        // store two half widths (left, right) instead of one width; no re-centering
        public double MinAreaM2 = 200.0;
        public double EndTrimWidths = EnvD("TRAILFIT_END_TRIM", 0.75);   // free ends: cut this many mean widths of the chordal axis

        private static double EnvD(string name, double dflt) =>
            double.TryParse(Environment.GetEnvironmentVariable(name), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) ? v : dflt;
    }

    internal sealed class Spine
    {
        public List<double2> P = new List<double2>();
        public List<double> W = new List<double>();
        public List<double> L;           // two half widths: the left one per point (null = symmetric, W / 2 each side)
        public int Parent = -1;
        public bool Anchored;            // P[0] is the junction on the parent
        public int Depth;
        public double LengthM
        {
            get
            {
                double s = 0.0;
                for (int i = 1; i < P.Count; i++) s += math.distance(P[i - 1], P[i]);
                return s;
            }
        }
        public double AreaM2
        {
            get
            {
                double a = 0.0;
                for (int i = 1; i < P.Count; i++) a += 0.5 * (W[i - 1] + W[i]) * math.distance(P[i - 1], P[i]);
                return a;
            }
        }
    }

    internal sealed class TrailFitResult
    {
        public string Fail;                       // null = fitted
        public GroomerPathFail Groomer;           // what the shipped groomer path says about the same ring
        public double AreaM2, PerimeterM, MainRouteM, Aspect;
        public int Triangles, SideSubtrees, BranchesRejected;
        public List<Spine> Spines = new List<Spine>();   // dense (SampleStepM)
        public List<Spine> Stored = new List<Spine>();   // after the storage simplification
        public int StoredPoints
        {
            get
            {
                int n = 0;
                foreach (Spine s in Stored) n += s.P.Count;
                return n;
            }
        }
    }

    internal static class TrailFit
    {
        private static readonly Type G = typeof(GroomerCenterline);
        private const BindingFlags Priv = BindingFlags.NonPublic | BindingFlags.Static;
        private static readonly MethodInfo s_Clean = G.GetMethod("Clean", Priv);
        private static readonly MethodInfo s_SignedArea = G.GetMethod("SignedArea", Priv);
        private static readonly MethodInfo s_IsSimple = G.GetMethod("IsSimple", Priv);
        private static readonly MethodInfo s_Perimeter = G.GetMethod("Perimeter", Priv);
        private static readonly MethodInfo s_Subdivide = G.GetMethod("Subdivide", Priv);
        private static readonly MethodInfo s_EarClip = G.GetMethod("EarClip", Priv);
        private static readonly MethodInfo s_BuildNeighbors = G.GetMethod("BuildNeighbors", Priv);
        private static readonly MethodInfo s_MakeDelaunay = G.GetMethod("MakeDelaunay", Priv);

        public static TrailFitResult Fit(float2[] outline, TrailFitOptions o)
        {
            var r = new TrailFitResult();
            GroomerCenterline.Build(outline, out r.Groomer);
            // ---- the shipped triangulation
            object[] args = { outline, null };
            var ring = (double2[])s_Clean.Invoke(null, args);
            if (ring == null)
            {
                r.Fail = ((GroomerPathFail)args[1]).ToString();
                return r;
            }
            double area = (double)s_SignedArea.Invoke(null, new object[] { ring });
            if (area < 0.0)
                Array.Reverse(ring);
            area = Math.Abs(area);
            r.AreaM2 = area;
            var ringF = new float2[ring.Length];
            for (int i = 0; i < ring.Length; i++) ringF[i] = (float2)ring[i];
            if (area < o.MinAreaM2)
            {
                r.Fail = "NoArea";
                return r;
            }
            if (!(bool)s_IsSimple.Invoke(null, new object[] { ring }))
            {
                r.Fail = "NotSimple";
                return r;
            }
            double perimeter = (double)s_Perimeter.Invoke(null, new object[] { ring });
            r.PerimeterM = perimeter;
            var fine = (double2[])s_Subdivide.Invoke(null, new object[] { ring, perimeter, area });
            var tris = new List<int>(3 * fine.Length);
            if (!(bool)s_EarClip.Invoke(null, new object[] { fine, tris }))
            {
                r.Fail = "NoTriangulation";
                return r;
            }
            int[] t = tris.ToArray();
            var nbr = (int[])s_BuildNeighbors.Invoke(null, new object[] { t });
            if (nbr == null)
            {
                r.Fail = "NoTriangulation";
                return r;
            }
            s_MakeDelaunay.Invoke(null, new object[] { fine, t, nbr });
            int n = t.Length / 3;
            r.Triangles = n;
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
            int tb = w.Farthest(ta0, c[ta0], fine, t, nbr, c, blocked, out _, out double mainLen);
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
            foreach (int q in mainTris) blocked[q] = true;
            r.MainRouteM = PolyLen(mainPts);
            r.Aspect = r.MainRouteM * r.MainRouteM / area;

            var raw = new List<(List<double2> Pts, int Parent, int Depth, double WEst)> { (mainPts, -1, 0, area / Math.Max(1.0, r.MainRouteM)) };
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
                        r.SideSubtrees++;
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
                        double halfParent = Geo.DistToRing(c[rt], ringF);
                        double wBranch = compArea / Math.Max(1.0, lf);
                        double reach = branchLen - halfParent;
                        bool accept = o.Branches && depth < o.MaxDepth && reach >= Math.Max(o.BranchMinReachM, o.BranchReachPerWidth * wBranch);
                        if (!accept)
                        {
                            if (reach >= o.BranchMinReachM)
                                r.BranchesRejected++;
                            foreach (int q in comp) blocked[q] = true;
                            continue;
                        }
                        var path = new List<int>();
                        for (int q = f; q != -1; q = w.Parent[q])
                            path.Add(q);
                        path.Reverse();   // u .. f
                        var pts = new List<double2> { c[rt] };
                        foreach (int q in path) pts.Add(w.Entry[q]);
                        pts.Add(c[f]);
                        foreach (int q in path) blocked[q] = true;
                        raw.Add((pts, si, depth + 1, wBranch));
                        int newIndex = raw.Count - 1;
                        // the rest of this subtree is explored from the branch's own walk
                        queue.Enqueue((newIndex, path, depth + 1));
                    }
                }
            }

            // ---- spines: resample, smooth, run the free ends out, widths
            for (int i = 0; i < raw.Count; i++)
            {
                var (pts, parent, depth, wEst) = raw[i];
                var s = new Spine { Parent = parent, Anchored = parent >= 0, Depth = depth };
                // the chordal axis fans toward the corners in the last width of a free end (the groomer trims half of it): cut it,
                // then run the end out straight along the trimmed direction
                double rawLen = PolyLen(pts);
                double trim = Math.Min(Math.Max(o.EndTrimWidths * wEst, 4.0), 0.3 * rawLen);
                List<double2> p = Resample(pts, o.SampleStepM);
                p = TrimEnd(p, trim, atStart: false);
                if (parent < 0)
                    p = TrimEnd(p, trim, atStart: true);
                double window = Math.Min(Math.Max(0.5 * wEst, 4.0), 12.0);
                int half = (int)Math.Round(window / o.SampleStepM);
                if (half > 0 && p.Count > 4)
                    p = Smooth(p, half, 3);
                if (!s.Anchored)
                    p = Extend(p, true, ringF, wEst, o.SampleStepM);
                p = Extend(p, false, ringF, wEst, o.SampleStepM);
                s.P = p;
                Widths(s, ringF, o, recenter: true);
                if (half > 0 && s.P.Count > 4)
                    s.P = Smooth(s.P, half, 1, s.Anchored);
                Widths(s, ringF, o, recenter: false);
                FixEnds(s, raw, r.Spines);
                r.Spines.Add(s);
            }
            foreach (Spine s in r.Spines)
                r.Stored.Add(Simplify(s, o.PosTolM, o.WidthTolM));
            return r;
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

            /// <summary>GroomerCenterline.Farthest over the triangles not blocked, from <paramref name="start"/> entered at
            /// <paramref name="startPoint"/>. Dist &gt;= 0 marks the triangles reached.</summary>
            public int Farthest(int start, double2 startPoint, double2[] p, int[] t, int[] nbr, double2[] c, bool[] blocked, out int visited, out double bestScore)
            {
                for (int i = 0; i < Dist.Length; i++) Dist[i] = -1.0;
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
            for (int i = 1; i < p.Count; i++) s += math.distance(p[i - 1], p[i]);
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

        private static List<double2> Smooth(List<double2> p, int half, int passes, bool keepFirst = true)
        {
            int n = p.Count;
            var a = p.ToArray();
            var sum = new double2[n + 1];
            for (int pass = 0; pass < passes; pass++)
            {
                for (int i = 0; i < n; i++) sum[i + 1] = sum[i] + a[i];
                var b = new double2[n];
                for (int i = 0; i < n; i++)
                {
                    int h = Math.Min(half, Math.Min(i, n - 1 - i));
                    b[i] = (sum[i + h + 1] - sum[i - h]) / (2 * h + 1);
                }
                a = b;
            }
            if (keepFirst) a[0] = p[0];
            return new List<double2>(a);
        }

        private static List<double2> TrimEnd(List<double2> p, double dist, bool atStart)
        {
            if (p.Count < 3 || !(dist > 0.0))
                return p;
            var o = new List<double2>(p);
            if (atStart) o.Reverse();
            double acc = 0.0;
            while (o.Count > 2)
            {
                double seg = math.distance(o[o.Count - 1], o[o.Count - 2]);
                if (acc + seg > dist)
                    break;
                acc += seg;
                o.RemoveAt(o.Count - 1);
            }
            if (atStart) o.Reverse();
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
            double hit = Geo.Ray(end, d, ring);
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

        private static void Widths(Spine s, float2[] ring, TrailFitOptions o, bool recenter)
        {
            int n = s.P.Count;
            var w = new double[n];
            var left = new double[n];
            var shift = new double2[n];
            for (int i = 0; i < n; i++)
            {
                double2 a = s.P[Math.Max(0, i - 1)], b = s.P[Math.Min(n - 1, i + 1)];
                double2 tg = b - a;
                double l = math.length(tg);
                if (l < 1e-9) { w[i] = left[i] = double.NaN; continue; }
                tg /= l;
                double2 nm = new double2(-tg.y, tg.x);
                double2 q = s.P[i];
                if (!Geo.Inside(q, ring)) { w[i] = left[i] = double.NaN; continue; }
                double rIn = Geo.DistToRing(q, ring);
                double cap = Math.Max(o.WidthCapR * rIn, 0.5);
                double tl = Math.Min(Geo.Ray(q, nm, ring), cap), tr = Math.Min(Geo.Ray(q, -nm, ring), cap);
                w[i] = tl + tr;
                left[i] = tl;
                shift[i] = nm * (0.5 * (tl - tr));
            }
            FillNaN(w);
            FillNaN(left);
            if (recenter && !o.HalfWidths)
                for (int i = s.Anchored ? 1 : 0; i < n; i++)
                    s.P[i] += shift[i];
            s.W = SmoothWidths(w);
            if (o.HalfWidths)
            {
                // two half widths: the spine stays on the chordal axis, the left side is stored, the right is W - L
                List<double> l = SmoothWidths(left);
                s.L = new List<double>(n);
                for (int i = 0; i < n; i++) s.L.Add(Math.Min(l[i], s.W[i]));
            }
            else
            {
                s.L = null;
            }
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
                        if (i - d >= 0 && !double.IsNaN(src[i - d])) v = src[i - d];
                        else if (i + d < n && !double.IsNaN(src[i + d])) v = src[i + d];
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
                    if (i + d >= 0 && i + d < n) win.Add(w[i + d]);
                win.Sort();
                m[i] = win[win.Count / 2];
            }
            var o = new List<double>(n);
            for (int i = 0; i < n; i++)
            {
                double sum = 0.0;
                int k = 0;
                for (int d = -1; d <= 1; d++)
                    if (i + d >= 0 && i + d < n) { sum += m[i + d]; k++; }
                o.Add(sum / k);
            }
            return o;
        }

        private static void CopyWidth(Spine s, int to, int from)
        {
            s.W[to] = s.W[from];
            if (s.L != null) s.L[to] = s.L[from];
        }

        /// <summary>The left half width at point i (the right one is W - L).</summary>
        public static double LeftOf(Spine s, int i) => s.L != null ? s.L[i] : 0.5 * s.W[i];

        /// <summary>Butt ends: the last half width before a free end (where the rays run along the end edge) takes the width just inside it;
        /// an anchored root takes the width just outside the parent's corridor.</summary>
        private static void FixEnds(Spine s, List<(List<double2> Pts, int Parent, int Depth, double WEst)> raw, List<Spine> done)
        {
            int n = s.P.Count;
            if (n < 3)
                return;
            var sorted = new List<double>(s.W);
            sorted.Sort();
            double med = sorted[n / 2];
            // far end (always free)
            double acc = 0.0;
            int k = n - 1;
            while (k > 0 && acc < 0.5 * med)
            {
                acc += math.distance(s.P[k], s.P[k - 1]);
                k--;
            }
            for (int i = k + 1; i < n; i++) CopyWidth(s, i, k);
            if (!s.Anchored)
            {
                acc = 0.0;
                k = 0;
                while (k < n - 1 && acc < 0.5 * med)
                {
                    acc += math.distance(s.P[k], s.P[k + 1]);
                    k++;
                }
                for (int i = 0; i < k; i++) CopyWidth(s, i, k);
            }
            else if (s.Parent >= 0 && s.Parent < done.Count)
            {
                // the parent's half width at the junction
                Spine par = done[s.Parent];
                int best = 0;
                double bd = double.MaxValue;
                for (int i = 0; i < par.P.Count; i++)
                {
                    double d = math.distance(par.P[i], s.P[0]);
                    if (d < bd) { bd = d; best = i; }
                }
                double halfParent = 0.5 * par.W[best];
                acc = 0.0;
                k = 0;
                while (k < n - 1 && acc < halfParent)
                {
                    acc += math.distance(s.P[k], s.P[k + 1]);
                    k++;
                }
                for (int i = 0; i < k; i++) CopyWidth(s, i, k);
            }
        }

        /// <summary>Douglas-Peucker over (x, z, width): a point stays when its distance to the chord exceeds posTol or its width differs
        /// from the chord's linear width by more than widthTol.</summary>
        public static Spine Simplify(Spine s, double posTol, double widthTol)
        {
            int n = s.P.Count;
            var keep = new bool[n];
            keep[0] = keep[n - 1] = true;
            var stack = new Stack<(int, int)>();
            stack.Push((0, n - 1));
            var arc = new double[n];
            for (int i = 1; i < n; i++) arc[i] = arc[i - 1] + math.distance(s.P[i - 1], s.P[i]);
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
                    double e = Math.Max(Geo.DistToSegment(s.P[i], s.P[a], s.P[b]) / posTol, Math.Abs(s.W[i] - wl) / widthTol);
                    if (s.L != null)
                        e = Math.Max(e, Math.Abs(s.L[i] - (s.L[a] + f * (s.L[b] - s.L[a]))) / widthTol);
                    if (e > worst) { worst = e; wi = i; }
                }
                if (wi < 0)
                    continue;
                keep[wi] = true;
                stack.Push((a, wi));
                stack.Push((wi, b));
            }
            var o = new Spine { Parent = s.Parent, Anchored = s.Anchored, Depth = s.Depth, L = s.L != null ? new List<double>() : null };
            for (int i = 0; i < n; i++)
                if (keep[i])
                {
                    o.P.Add(s.P[i]);
                    o.W.Add(s.W[i]);
                    o.L?.Add(s.L[i]);
                }
            return o;
        }

        /// <summary>Fills the ribbon of every spine (linear width between points, densified to 2 m, butt ends) into <paramref name="r"/>.</summary>
        public static void Rasterize(IEnumerable<Spine> spines, Raster r)
        {
            foreach (Spine s in spines)
            {
                var p = new List<double2>();
                var w = new List<double>();
                var lw = new List<double>();
                for (int i = 0; i + 1 < s.P.Count; i++)
                {
                    int k = Math.Max(1, (int)Math.Ceiling(math.distance(s.P[i], s.P[i + 1]) / 2.0));
                    for (int j = 0; j < k; j++)
                    {
                        double f = (double)j / k;
                        p.Add(math.lerp(s.P[i], s.P[i + 1], f));
                        w.Add(s.W[i] + f * (s.W[i + 1] - s.W[i]));
                        lw.Add(LeftOf(s, i) + f * (LeftOf(s, i + 1) - LeftOf(s, i)));
                    }
                }
                p.Add(s.P[s.P.Count - 1]);
                w.Add(s.W[s.W.Count - 1]);
                lw.Add(LeftOf(s, s.W.Count - 1));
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
                    double2 nm = new double2(-tg.y, tg.x);
                    left[i] = p[i] + nm * lw[i];
                    right[i] = p[i] - nm * (w[i] - lw[i]);
                }
                for (int i = 0; i + 1 < n; i++)
                {
                    r.FillTriangle(left[i], left[i + 1], right[i + 1]);
                    r.FillTriangle(left[i], right[i + 1], right[i]);
                }
            }
        }
    }
}
