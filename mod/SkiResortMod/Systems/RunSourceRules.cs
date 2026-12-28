// Pure rules of the run seam: what a run consumer needs to treat a trail as "a run" the
// way it treats a 1.0.x run area. The seam itself (IRunSource, RunSourceView, TrailRunSource) is in TrailRunSource.cs; the catalog
// (SkiRunCatalogSystem) is the union source every consumer reads: area rows and trail rows, shadowed areas left out.
//   * The kind: a trail's 1.0.x run kind (RunKind) is the snow kind of its features (TrailRules.FeaturesOf), so every kind table, the
//     name group, the score kind and the snow estimate read the same values as for a run area with those features.
//   * The outline: a trail's ring = the left wall forward, the right wall back (one width per point, spine centered). The catalog
//     rates it with the SAME rater as a run area (SkiRunRater on the ring), so a run converted to a trail keeps its band.
//     The served rule, the run links, the lodge distance, the labels and the glade tool read the ring like an area's node ring.
//   * The ring facts: the catalog's area-run node metrics (length estimate, drop, top, bottom, rating keys, top node) over a float ring.
//   * Shadowing: an old run area that a live trail names as SkiTrail.m_Source, or one carrying SkiConverted (the saved mark on a converted
//     area), is invisible to every consumer, so a converted run never counts twice.
// Pure file: System, System.Collections.Generic + Unity.Mathematics only (net48 mod and the net8 hosts, tests/TrailBatch parity tests). No ECS, no Unity engine types.

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class RunSourceRules
    {
        /// <summary>The miter of a ring corner is capped at this many half widths (a hairpin must not throw a spike across the slope).</summary>
        public const float MiterCap = 2f;

        /// <summary>A trail's 1.0.x run kind (RunKind as int): the snow kind of its features. -1 for an unknown trail kind.</summary>
        public static int KindOf(byte trailKind, int flags)
        {
            RunFeatures f = TrailRules.FeaturesOf(trailKind, flags);
            return f.Known ? (int)f.SnowKind : -1;
        }

        /// <summary><paramref name="previous"/> when <paramref name="next"/> holds the same values, else <paramref name="next"/>.
        /// TrailRunSource keeps a trail's ring this way across a TrailSystem.Version bump. So a trail change that leaves the ring as it was
        /// (a rename, a flag, a kind, any other trail's edit) keeps the very same array. Then the reference test of
        /// LiftServedRule.RunLinks sees "unchanged" and the run-link graph is not rebuilt (a hub rename must not trigger a rebuild).
        /// A NaN never compares equal (the new array wins, so the graph is rebuilt: safe).</summary>
        public static float2[] KeepSame(float2[] previous, float2[] next)
        {
            if (previous == null || next == null || previous.Length != next.Length)
                return next;
            for (int k = 0; k < next.Length; k++)
            {
                if (!(previous[k].x == next[k].x && previous[k].y == next[k].y))
                    return next;
            }
            return previous;
        }

        /// <summary>KeepSame for a ring's heights.</summary>
        public static float[] KeepSame(float[] previous, float[] next)
        {
            if (previous == null || next == null || previous.Length != next.Length)
                return next;
            for (int k = 0; k < next.Length; k++)
            {
                if (!(previous[k] == next[k]))
                    return next;
            }
            return previous;
        }

        /// <summary>The trail's outline ring in plan (m): the left wall from the top to the bottom, then the right wall back up. Left =
        /// the left of the skiing direction. Each wall point sits half the point's width off the spine along the corner's bisector normal,
        /// the miter capped at MiterCap. 2n points for n spine points (n &gt;= 2); null for fewer. Wall points closer than 1 cm to the
        /// previous one are kept (the rater and the ring walkers tolerate a duplicated vertex).</summary>
        public static float2[] TrailRing(TrailShape s)
        {
            int n = s == null ? 0 : s.Count;
            if (n < 2)
                return null;
            var ring = new float2[2 * n];
            for (int i = 0; i < n; i++)
            {
                float2 normal = NormalAt(s.Pos, i, out float miter);
                float half = 0.5f * s.Width[i] * miter;
                ring[i] = s.Pos[i] + normal * half;              // left wall, top to bottom
                ring[2 * n - 1 - i] = s.Pos[i] - normal * half;  // right wall, bottom to top
            }
            return ring;
        }

        /// <summary>The trail's top for the lift-served rule: the higher end of the spine, read from a TrailRing (2n points, so the walls of
        /// the start are points 0 and 2n - 1, those of the end n - 1 and n) as the middle of the two walls. Not the ring's highest point: on
        /// a side slope that is the bank of the uphill wall, which can lie far above the station the trail starts at. NaN without a ring.</summary>
        public static float3 EndTop(float2[] ring, float[] y)
        {
            int m = ring?.Length ?? 0;
            if (m < 4 || (m & 1) != 0 || y == null || y.Length < m)
                return new float3(float.NaN);
            int n = m / 2;
            float3 start = MidWall(ring, y, 0, m - 1), end = MidWall(ring, y, n - 1, n);
            return end.y > start.y ? end : start;
        }

        private static float3 MidWall(float2[] ring, float[] y, int a, int b)
        {
            float2 at = 0.5f * (ring[a] + ring[b]);
            return new float3(at.x, 0.5f * (y[a] + y[b]), at.y);
        }

        /// <summary>The unit left normal at spine point i (the bisector of the two segment directions at an inner point) and the miter
        /// factor 1 / cos(half the turn), capped at MiterCap. A degenerate point (zero-length segments) takes the nearest usable segment.</summary>
        public static float2 NormalAt(float2[] pos, int i, out float miter)
        {
            int n = pos.Length;
            float2 dIn = i > 0 ? Dir(pos[i - 1], pos[i]) : float2.zero;
            float2 dOut = i < n - 1 ? Dir(pos[i], pos[i + 1]) : float2.zero;
            float2 d = dIn + dOut;
            miter = 1f;
            if (math.lengthsq(d) < 1e-12f)
                d = math.lengthsq(dOut) > 0f ? dOut : dIn;
            else
            {
                d = math.normalize(d);
                if (math.lengthsq(dIn) > 0f && math.lengthsq(dOut) > 0f)
                {
                    float c = math.dot(d, dOut);
                    miter = c > 1f / MiterCap ? 1f / c : MiterCap;
                }
            }
            if (math.lengthsq(d) < 1e-12f)
                return new float2(0f, 0f);
            return new float2(-d.y, d.x);
        }

        private static float2 Dir(float2 a, float2 b)
        {
            float2 v = b - a;
            float l = math.length(v);
            return l > 1e-6f ? v / l : float2.zero;
        }

        /// <summary>The plan centroid of a ring (area weighted; the vertex mean for a degenerate ring). (0, 0) for null or empty.</summary>
        public static float2 Centroid(float2[] ring)
        {
            int n = ring == null ? 0 : ring.Length;
            if (n == 0)
                return float2.zero;
            double ax = 0.0, az = 0.0, a2 = 0.0, mx = 0.0, mz = 0.0;
            double x0 = ring[0].x, z0 = ring[0].y;
            for (int i = 0; i < n; i++)
            {
                double xi = ring[i].x - x0, zi = ring[i].y - z0;
                double xj = ring[(i + 1) % n].x - x0, zj = ring[(i + 1) % n].y - z0;
                double cr = xi * zj - xj * zi;
                a2 += cr;
                ax += (xi + xj) * cr;
                az += (zi + zj) * cr;
                mx += ring[i].x;
                mz += ring[i].y;
            }
            if (Math.Abs(a2) < 1e-9)
                return new float2((float)(mx / n), (float)(mz / n));
            return new float2((float)(x0 + ax / (3.0 * a2)), (float)(z0 + az / (3.0 * a2)));
        }

        /// <summary>The plan area of a ring (shoelace, m2; 0 for null).</summary>
        public static double RingArea(float2[] ring)
        {
            int n = ring == null ? 0 : ring.Length;
            if (n < 3)
                return 0.0;
            double s2 = 0.0, x0 = ring[0].x, z0 = ring[0].y;
            for (int i = 0; i < n; i++)
            {
                double ax = ring[i].x - x0, az = ring[i].y - z0;
                double bx = ring[(i + 1) % n].x - x0, bz = ring[(i + 1) % n].y - z0;
                s2 += ax * bz - bx * az;
            }
            return Math.Abs(0.5 * s2);
        }

        /// <summary>The catalog's node metrics over a float ring (SkiRunCatalogSystem.RingMetrics on a Node buffer, the same arithmetic):
        /// LengthRect = (P + sqrt(max(0, P^2 - 16 A))) / 4, the height span and extremes, the rating keys (x/z and y), the top node (the
        /// first highest). Non-finite results read 0. A missing height array reads every y as 0.</summary>
        public static void RingFacts(float2[] xz, float[] y, out float length, out float drop, out float top, out float bottom,
            out ulong key, out ulong yKey, out float3 topNode)
        {
            var at = new PlanPoints(xz, y);
            RingFacts(xz == null ? 0 : xz.Length, ref at, out length, out drop, out top, out bottom, out key, out yKey, out topNode);
        }

        /// <summary>A plan ring with its heights: point k = (xz[k].x, y[k], xz[k].y); a missing height reads 0.</summary>
        private struct PlanPoints : IRingPoints
        {
            private readonly float2[] m_Xz;
            private readonly float[] m_Y;
            public PlanPoints(float2[] xz, float[] y) { m_Xz = xz; m_Y = y; }
            public float3 At(int k) => new float3(m_Xz[k].x, m_Y != null && k < m_Y.Length ? m_Y[k] : 0f, m_Xz[k].y);
        }

        /// <summary>RingFacts over m points read through at (SkiRunCatalogSystem passes its Node buffer).</summary>
        public static void RingFacts<T>(int m, ref T at, out float length, out float drop, out float top, out float bottom,
            out ulong key, out ulong yKey, out float3 topNode) where T : struct, IRingPoints
        {
            length = drop = top = bottom = 0f;
            topNode = float3.zero;
            SkiRunRatingRules.Begin(out key, out yKey);
            if (m < 1)
            {
                SkiRunRatingRules.Finish(ref key, ref yKey, 0);
                return;
            }
            float minY = at.At(0).y, maxY = minY;
            int topIndex = 0;
            for (int k = 0; k < m; k++)
            {
                float3 pk = at.At(k);
                SkiRunRatingRules.AddNode(ref key, ref yKey, pk);
                if (pk.y < minY) minY = pk.y;
                if (pk.y > maxY)
                {
                    maxY = pk.y;
                    topIndex = k;
                }
            }
            SkiRunRatingRules.Finish(ref key, ref yKey, m);
            length = SkiMath.Fin((float)RingMath.RectLength(m, ref at));
            drop = SkiMath.Fin(maxY - minY);
            top = SkiMath.Fin(maxY);
            bottom = SkiMath.Fin(minY);
            topNode = at.At(topIndex);
        }

        /// <summary>Is an old run area invisible to the run consumers? It carries SkiConverted (the saved mark) or a live trail names it as
        /// SkiTrail.m_Source (converted, before "Keep trails" deletes it). A shadowed area is no row, no score, no snow and no bill: its trails
        /// stand for it.</summary>
        public static bool Shadowed(bool converted, bool sourceOfLiveTrail) => converted || sourceOfLiveTrail;

        /// <summary>Even-odd point in ring (plan).</summary>
        public static bool Inside(float2[] ring, float2 p) => RingMath.Inside(ring, p);

        /// <summary>Plan distance from p to the ring: 0 inside, else the nearest edge (float.PositiveInfinity for fewer than 2 points).</summary>
        public static float DistanceToRing(float2[] ring, float2 p)
        {
            int n = ring == null ? 0 : ring.Length;
            if (n < 2)
                return float.PositiveInfinity;
            if (n >= 3 && Inside(ring, p))
                return 0f;
            float best = float.PositiveInfinity;
            for (int i = 0; i < n; i++)
            {
                float2 a = ring[i], b = ring[(i + 1) % n];
                float2 ab = b - a;
                float t = math.lengthsq(ab) > 0f ? math.saturate(math.dot(p - a, ab) / math.lengthsq(ab)) : 0f;
                best = math.min(best, math.distance(p, a + ab * t));
            }
            return best;
        }
    }

    /// <summary>The terrain-sampled part of a trail's run view: the profile on the terrain, the outline ring and its heights, the ring's
    /// top and bottom and the lift-served test point (RunSourceRules.EndTop; a bowl's highest outline point).</summary>
    public struct TrailGeom
    {
        public TrailProfile Profile;
        public SpineLine Spine;   // null for a bowl
        public float2[] Ring;
        public float[] RingY;
        public float RingTop, RingBottom;
        public float3 TopNode;
    }

    /// <summary>TrailRunSource's memory of each trail's TrailGeom across view rebuilds. A trail whose spine points and widths are the same
    /// values as at its last build, at the same terrain key (TrailSystem.TerrainKey: the load, the catalog's terrain epoch), keeps its geometry: the same values
    /// a new build would sample, so a trail edit samples the terrain under that trail only. A new build keeps the old ring and heights
    /// arrays when their values did not move (RunSourceRules.KeepSame: consumers test the references). One pass per rebuild: Begin, then
    /// TryReuse or Store per trail, then End drops the trails the pass did not see.</summary>
    public sealed class TrailGeomCache<T>
    {
        private sealed class Slot
        {
            public float2[] Pos;
            public float[] Width;
            public int Epoch;
            public TrailGeom Geom;
        }

        private Dictionary<T, Slot> m_Slots = new Dictionary<T, Slot>();
        private Dictionary<T, Slot> m_Next = new Dictionary<T, Slot>();

        /// <summary>Trails built (sampled) in the current or last pass; Reused, the ones kept.</summary>
        public int Built { get; private set; }
        public int Reused { get; private set; }

        public void Begin()
        {
            m_Next.Clear();
            Built = Reused = 0;
        }

        /// <summary>The kept geometry of <paramref name="key"/> when its shape holds the same values at the same epoch.</summary>
        public bool TryReuse(T key, TrailShape shape, int epoch, out TrailGeom geom)
        {
            if (m_Slots.TryGetValue(key, out Slot s) && s.Epoch == epoch && Same(s, shape))
            {
                m_Next[key] = s;
                Reused++;
                geom = s.Geom;
                return true;
            }
            geom = default;
            return false;
        }

        /// <summary>Keeps a new build of <paramref name="key"/> (its ring and heights arrays replaced by the old ones when equal); returns it.</summary>
        public TrailGeom Store(T key, TrailShape shape, int epoch, TrailGeom fresh)
        {
            if (m_Slots.TryGetValue(key, out Slot old))
            {
                fresh.Ring = RunSourceRules.KeepSame(old.Geom.Ring, fresh.Ring);
                fresh.RingY = ReferenceEquals(fresh.Ring, old.Geom.Ring) ? RunSourceRules.KeepSame(old.Geom.RingY, fresh.RingY) : fresh.RingY;
            }
            m_Next[key] = new Slot
            {
                Pos = shape?.Pos == null ? null : (float2[])shape.Pos.Clone(),
                Width = shape?.Width == null ? null : (float[])shape.Width.Clone(),
                Epoch = epoch,
                Geom = fresh,
            };
            Built++;
            return fresh;
        }

        public void End()
        {
            Dictionary<T, Slot> swap = m_Slots;
            m_Slots = m_Next;
            m_Next = swap;
            m_Next.Clear();
        }

        private static bool Same(Slot s, TrailShape shape)
        {
            if (shape == null || s.Pos == null || shape.Pos == null || shape.Width == null || s.Pos.Length != shape.Pos.Length ||
                s.Width.Length != shape.Width.Length)
                return false;
            for (int k = 0; k < s.Pos.Length; k++)
                if (!(s.Pos[k].x == shape.Pos[k].x && s.Pos[k].y == shape.Pos[k].y && s.Width[k] == shape.Width[k]))
                    return false;
            return true;
        }
    }
}
