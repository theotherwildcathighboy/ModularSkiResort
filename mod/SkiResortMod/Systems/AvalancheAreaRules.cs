// The hazard areas of the map's avalanche view: the ground that avalanches cover on their way to a building, a road or a track. Pure: the same
// code runs in SkiAvalancheMapSystem's Burst jobs and in tests/TrailBatch (AV-A*).
//   Class   the size a slide still has at a place (SizeAt), in three classes: small (1, 2), large (3), very large (4, 5).
//   Areas   the exposed paths go into one raster of classes (Paint), and the gaps between neighbors close (Close). So a slope is one area.
//   Shape   the areas as strips with smooth ends and as an outer edge, each with the heights it spans: the renderer's boxes stay low.
// Paths that reach nothing of the city are not drawn. EngineNotes/AvalancheAreaRules.md

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One line of the drawn areas: a strip of the fill (Class 1 to 3), or a piece of the outer edge (Class 0).</summary>
    internal struct AreaLine
    {
        public float2 A, B;
        public float YLo, YHi, Width;
        public byte Class;
    }

    internal interface IAreaGrid
    {
        float Height(int cell);
        byte Class(int cell);
        void SetClass(int cell, byte c);
        byte Spare(int cell);              // the second raster of Close
        void SetSpare(int cell, byte c);
        void AddLine(in AreaLine line);
    }

    /// <summary>One row of the raster between its cells (Shape).</summary>
    internal interface IAreaRow
    {
        float this[int x] { get; set; }
    }

    /// <summary>A road or a track as the rules see it.</summary>
    internal interface INetEdge
    {
        float3 At(float t);                // its curve, 0 to 1
        float OverM(float3 p);             // how high it stands over the ground there; 0 for a road on the ground
    }

    internal static class AvalancheAreaRules
    {
        public const byte Small = 1, Large = 2, VeryLarge = 3, Classes = 3;
        /// <summary>Gaps up to twice this many cells close (56 m): the strips between neighboring paths.</summary>
        public const int CloseCells = 2;
        public const int SubRows = 2;             // strips per cell row
        public const float RiseM = 40f;           // a strip is cut where the ground under it rises more than this
        public const float BoxM = 12f;            // the box reaches this far over and under the ground's cells

        private const int N = AvalancheZoneRules.Cells;

        public static byte ClassOf(byte size) => size == 0 ? (byte)0 : size <= 2 ? Small : size == 3 ? Large : VeryLarge;

        /// <summary>The size a path's largest slide has after <paramref name="m"/> meters, where the ground is at <paramref name="y"/>. It grows
        /// with the slope above, as far as that slope alone could carry it (AvalancheSizeRules.MaxSize), and it dies out toward its end: with
        /// only as far to go as a smaller slide runs, it is that smaller slide.</summary>
        public static byte SizeAt(in AvalancheZone z, float m, float y)
        {
            byte size = AvalancheSizeRules.Min;
            for (byte s = 2; s <= z.Size; s++)
            {
                float runs = AvalancheSizeRules.RunoutM((byte)(s - 1));
                if (m - AvalancheSizeRules.SlideStartZoneM <= runs || z.LengthM - m <= runs || !(z.TopY - y >= AvalancheSizeRules.DropM(s)))
                    break;
                size = s;
            }
            return size;
        }

        /// <summary>The size that arrives at a building (its plan corners in order), 0 when the path does not reach it. Taken where the path
        /// comes closest; on the building itself, the largest. 0 also where only a size 1 slide arrives, which hurts nothing: at the
        /// start of a path (a building on the ridge above the slide) and at its very end.</summary>
        public static byte Arrives<P>(ref P pts, in AvalancheZone z, float2 c0, float2 c1, float2 c2, float2 c3) where P : struct, IZonePoints =>
            Arrives(ref pts, z, c0, c1, c2, c3, false, out _, out _);

        /// <summary>The same, with what a slide of this path does there: its <paramref name="force"/> (0 to 1, MapSlideRules.Force) where it is
        /// highest on the building, and how far down the path that is (m).</summary>
        public static byte Arrives<P>(ref P pts, in AvalancheZone z, float2 c0, float2 c1, float2 c2, float2 c3, out float force, out float alongM) where P : struct, IZonePoints =>
            Arrives(ref pts, z, c0, c1, c2, c3, false, out force, out alongM);

        /// <summary>The same for a point of a road or a track.</summary>
        public static byte Arrives<P>(ref P pts, in AvalancheZone z, float2 p) where P : struct, IZonePoints => Arrives(ref pts, z, p, p, p, p, true, out _, out _);

        private static byte Arrives<P>(ref P pts, in AvalancheZone z, float2 c0, float2 c1, float2 c2, float2 c3, bool point, out float force, out float alongM) where P : struct, IZonePoints
        {
            float reach2 = z.ReachM * z.ReachM, near = reach2, arc = 0f;
            force = alongM = 0f;
            byte size = 0;
            for (int i = z.From; i + 1 < z.From + z.Count; i++)
            {
                float3 a = pts[i], b = pts[i + 1];
                float len = math.distance(a.xz, b.xz);
                int steps = math.max(1, (int)math.ceil(len / AvalancheZoneRules.CellM));
                for (int k = i == z.From ? 0 : 1; k <= steps; k++)
                {
                    float3 p = math.lerp(a, b, k / (float)steps);
                    float d2 = point ? math.distancesq(p.xz, c0) : HazardSlideRules.InQuad(p.xz, c0, c1, c2, c3) ? 0f :
                        math.min(math.min(HazardSlideRules.PointSegDist2(p.xz, c0, c1), HazardSlideRules.PointSegDist2(p.xz, c1, c2)),
                                 math.min(HazardSlideRules.PointSegDist2(p.xz, c2, c3), HazardSlideRules.PointSegDist2(p.xz, c3, c0)));
                    if (d2 > reach2)
                        continue;
                    float m = arc + len * k / steps, f = MapSlideRules.Force(m, z.LengthM, d2 / math.max(1e-3f, reach2));
                    if (f > force)
                    {
                        force = f;
                        alongM = m;
                    }
                    if (d2 > near)
                        continue;
                    byte s = SizeAt(z, m, p.y);
                    size = d2 < near ? s : (byte)math.max((int)size, s);
                    near = d2;
                }
                arc += len;
            }
            return AvalancheSizeRules.Harms(size) ? size : (byte)0;
        }

        /// <summary>The same for one slide, by the rows of its own snow (SlideWidthRules.Rows): nothing beside the drawn snow or in a notch of its
        /// end is hit, and the force is 0 at the snow's edge.</summary>
        public static byte Arrives<R>(ref R rows, in AvalancheZone z, in SlideToe toe, float2 c0, float2 c1, float2 c2, float2 c3, out float force, out float alongM) where R : struct, ISlideRows
        {
            float2 mid = 0.25f * (c0 + c1 + c2 + c3);
            float far = z.HalfM + math.sqrt(math.max(math.max(math.distancesq(mid, c0), math.distancesq(mid, c1)), math.max(math.distancesq(mid, c2), math.distancesq(mid, c3)))), near = float.PositiveInfinity;
            force = alongM = 0f;
            byte size = 0;
            for (int i = z.RowFrom; i < z.RowFrom + z.RowCount; i++)
            {
                SlideRow r = rows[i];
                if (math.distancesq(r.Mid.xz, mid) > far * far || !Crosses(r.Left, r.Right, mid, c0, c1, c2, c3, out float2 on))
                    continue;
                float left = math.distance(r.Mid.xz, r.Left), right = math.distance(r.Mid.xz, r.Right);
                float2 span = on * (left + right) - left;   // the building's stretch of this row, m beside the path
                if (!InSnow(toe, z.LengthM - r.AtM, span, out float off))
                    continue;
                float side = off / math.max(1e-3f, off < 0f ? left : right), side2 = side * side, f = MapSlideRules.Force(r.AtM, z.LengthM, side2);
                if (f > force)
                {
                    force = f;
                    alongM = r.AtM;
                }
                if (side2 > near)
                    continue;
                byte s = SizeAt(z, r.AtM, r.Mid.y);
                size = side2 < near ? s : (byte)math.max((int)size, s);
                near = side2;
            }
            return AvalancheSizeRules.Harms(size) ? size : (byte)0;
        }

        /// <summary>The same for a point of a road or a track.</summary>
        public static byte Arrives<R>(ref R rows, in AvalancheZone z, in SlideToe toe, float2 p) where R : struct, ISlideRows
        {
            byte size = On(ref rows, z, toe, p, out float m, out float y) ? SizeAt(z, m, y) : (byte)0;
            return AvalancheSizeRules.Harms(size) ? size : (byte)0;
        }

        /// <summary>The slide's snow lies on this point, whatever its size there.</summary>
        public static bool Covers<R>(ref R rows, in AvalancheZone z, in SlideToe toe, float2 p) where R : struct, ISlideRows => On(ref rows, z, toe, p, out _, out _);

        /// <summary>The size that arrives at a road or a track, 0 when nothing does or when the slide passes under its deck. <paramref name="a"/> to
        /// <paramref name="d"/>: the control points of its curve. The same samples as the slide itself takes (HazardWorldRules.HitSamples), and
        /// where the path passes between two of them, the same search. With rows (z.RowCount) by the slide's own snow, else by the path.</summary>
        public static byte Arrives<P, R, E>(ref P pts, ref R rows, in AvalancheZone z, ref E edge, float2 a, float2 b, float2 c, float2 d)
            where P : struct, IZonePoints where R : struct, ISlideRows where E : struct, INetEdge
        {
            // the curve lies inside the circle around its control points: most edges of the path's box are far off
            float2 mid = 0.25f * (a + b + c + d);
            float round = math.sqrt(math.max(math.max(math.distancesq(mid, a), math.distancesq(mid, b)), math.max(math.distancesq(mid, c), math.distancesq(mid, d))));
            if (!Near(ref pts, z, mid, mid, round))
                return 0;
            const int last = HazardWorldRules.EdgeSamples - 1;
            float bow = 0.75f / (last * last) * math.max(math.length(a - 2f * b + c), math.length(b - 2f * c + d));   // the curve leaves the line between two samples by this at most
            var on = new EdgeProbe<P, R, E> { Pts = pts, Rows = rows, Zone = z, Toe = z.RowCount == 0 ? default : SlideWidthRules.Toe(ref rows, z), Edge = edge };
            var tally = new HazardWorldRules.DeckTally();
            float2 from = 0f;
            bool before = false;
            for (int i = 0; i <= last; i++)
            {
                float3 p = edge.At(i / (float)last);
                byte size = on.Size(p.xz);
                tally.Add(i == 0 || i == last, z.Size, size, size != 0 ? edge.OverM(p) : 0f);
                bool hit = size != 0;
                if (i > 0 && !hit && !before && Near(ref pts, z, from, p.xz, bow) && HazardWorldRules.Crossing(ref on, i - 1, last, math.distance(from, p.xz), out float t, out int move))
                {
                    float3 q = edge.At(t);
                    size = on.Size(q.xz);
                    tally.Add(false, z.Size, size, edge.OverM(q));
                    hit = move == i;
                }
                before = hit;
                from = p.xz;
            }
            return tally.Arrives;
        }

        private struct EdgeProbe<P, R, E> : IEdgeSnow where P : struct, IZonePoints where R : struct, ISlideRows where E : struct, INetEdge
        {
            public P Pts;
            public R Rows;
            public AvalancheZone Zone;
            public SlideToe Toe;
            public E Edge;

            public byte Size(float2 p) => Zone.RowCount == 0 ? Arrives(ref Pts, Zone, p) : Arrives(ref Rows, Zone, Toe, p);

            public bool Covers(float t) => Size(Edge.At(t).xz) != 0;
        }

        /// <summary>The line from <paramref name="p"/> to <paramref name="q"/> comes as near to the path as its snow can reach, give or take
        /// <paramref name="moreM"/> and the step of the rows.</summary>
        private static bool Near<P>(ref P pts, in AvalancheZone z, float2 p, float2 q, float moreM) where P : struct, IZonePoints
        {
            float reach = z.ReachM + SlideWidthRules.StepM + moreM;
            for (int i = z.From; i + 1 < z.From + z.Count; i++)
                if (HazardSlideRules.SegSegDist2(pts[i].xz, pts[i + 1].xz, p, q) <= reach * reach)
                    return true;
            return false;
        }

        /// <summary>The place of the path (m down it, and its height) whose snow lies on this point. In a bend where two rows meet: the nearer one.</summary>
        private static bool On<R>(ref R rows, in AvalancheZone z, in SlideToe toe, float2 p, out float m, out float y) where R : struct, ISlideRows
        {
            float far = z.HalfM + SlideWidthRules.StepM, near = float.PositiveInfinity;
            m = y = 0f;
            for (int i = z.RowFrom; i + 1 < z.RowFrom + z.RowCount; i++)
            {
                SlideRow a = rows[i], b = rows[i + 1];
                if (math.distancesq(a.Mid.xz, p) > far * far || !HazardSlideRules.InQuad(p, a.Left, a.Right, b.Right, b.Left))
                    continue;
                float2 way = b.Mid.xz - a.Mid.xz;
                float t = math.saturate(math.dot(p - a.Mid.xz, way) / math.max(1e-3f, math.lengthsq(way))), at = math.lerp(a.AtM, b.AtM, t);
                float off = math.dot(p - math.lerp(a.Mid.xz, b.Mid.xz, t), math.normalizesafe(a.Right - a.Left));
                if (toe.BackM(off) > z.LengthM - at || math.abs(off) > near)
                    continue;
                near = math.abs(off);
                m = at;
                y = math.lerp(a.Mid.y, b.Mid.y, t);
            }
            return near < float.PositiveInfinity;
        }

        /// <summary>The slide's snow touches a footprint (its plan corners in order), whatever its size there.</summary>
        public static bool Touches<R>(ref R rows, in AvalancheZone z, in SlideToe toe, float2 c0, float2 c1, float2 c2, float2 c3) where R : struct, ISlideRows
        {
            float2 mid = 0.25f * (c0 + c1 + c2 + c3);
            float far = z.HalfM + math.sqrt(math.max(math.max(math.distancesq(mid, c0), math.distancesq(mid, c1)), math.max(math.distancesq(mid, c2), math.distancesq(mid, c3))));
            for (int i = z.RowFrom; i < z.RowFrom + z.RowCount; i++)
            {
                SlideRow a = rows[i], b = i + 1 < z.RowFrom + z.RowCount ? rows[i + 1] : a;
                if (math.distancesq(a.Mid.xz, mid) > (far + SlideWidthRules.StepM) * (far + SlideWidthRules.StepM))
                    continue;
                int steps = z.LengthM - b.AtM < toe.DeepestM ? 4 : 1;   // the tip of a finger may end between two rows
                for (int k = 0; k < steps; k++)
                {
                    float t = k / (float)steps;
                    float2 mark = math.lerp(a.Mid.xz, b.Mid.xz, t), l = math.lerp(a.Left, b.Left, t), r = math.lerp(a.Right, b.Right, t);
                    if (!Crosses(l, r, mid, c0, c1, c2, c3, out float2 on))
                        continue;
                    float left = math.distance(mark, l), right = math.distance(mark, r);
                    if (InSnow(toe, z.LengthM - math.lerp(a.AtM, b.AtM, t), on * (left + right) - left, out _))
                        return true;
                }
            }
            return false;
        }

        /// <summary>The line from <paramref name="a"/> to <paramref name="b"/> (a lift) runs over the slide's snow.</summary>
        public static bool Over<R>(ref R rows, in AvalancheZone z, in SlideToe toe, float2 a, float2 b) where R : struct, ISlideRows
        {
            float far = z.HalfM + SlideWidthRules.StepM, lineM = math.distance(a, b), wide = far + 0.1f;   // 0.1: more than the rounding
            // the rows near the line: no other one can lie under a place on it, so Covers asks only these
            int first = -1, last = -1;
            for (int i = z.RowFrom; i + 1 < z.RowFrom + z.RowCount; i++)
                if (HazardSlideRules.PointSegDist2(rows[i].Mid.xz, a, b) <= wide * wide)
                {
                    first = first < 0 ? i : first;
                    last = i;
                }
            if (first < 0)
                return false;
            AvalancheZone near = z;
            near.RowFrom = first;
            near.RowCount = last - first + 2;
            for (int i = first; i <= last; i++)
            {
                SlideRow p = rows[i], q = rows[i + 1];
                if (HazardSlideRules.PointSegDist2(p.Mid.xz, a, b) > far * far || !Crosses(a, b, 0.25f * (p.Left + p.Right + q.Left + q.Right), p.Left, p.Right, q.Right, q.Left, out float2 on))
                    continue;
                if (z.LengthM - q.AtM >= toe.DeepestM)
                    return true;
                int n = math.max(1, (int)math.ceil((on.y - on.x) * lineM));   // between the fingers: every meter
                for (int k = 0; k <= n; k++)
                    if (Covers(ref rows, near, toe, math.lerp(a, b, math.lerp(on.x, on.y, k / (float)n))))
                        return true;
            }
            return false;
        }

        /// <summary>The place on a row nearest to the path, within <paramref name="span"/> (m beside it), where the snow comes this far down.</summary>
        private static bool InSnow(in SlideToe toe, float leftM, float2 span, out float off)
        {
            off = math.clamp(0f, span.x, span.y);
            if (leftM >= toe.DeepestM || toe.BackM(off) <= leftM)
                return true;
            bool any = false;
            float best = float.PositiveInfinity;
            int n = math.max(1, (int)math.ceil(span.y - span.x));
            for (int i = 0; i <= n; i++)
            {
                float o = math.lerp(span.x, span.y, i / (float)n);
                if (math.abs(o) >= best || toe.BackM(o) > leftM)
                    continue;
                best = math.abs(o);
                off = o;
                any = true;
            }
            return any;
        }

        /// <summary>The part of the line from <paramref name="a"/> to <paramref name="b"/> (0 to 1) inside a convex footprint.</summary>
        private static bool Crosses(float2 a, float2 b, float2 mid, float2 c0, float2 c1, float2 c2, float2 c3, out float2 part)
        {
            part = new float2(0f, 1f);
            return Clip(a, b, mid, c0, c1, ref part) && Clip(a, b, mid, c1, c2, ref part) && Clip(a, b, mid, c2, c3, ref part) && Clip(a, b, mid, c3, c0, ref part);
        }

        private static bool Clip(float2 a, float2 b, float2 mid, float2 p, float2 q, ref float2 part)
        {
            float2 n = new float2(p.y - q.y, q.x - p.x);
            n *= math.dot(mid - p, n) < 0f ? -1f : 1f;   // inward, for either order of the corners
            float at = math.dot(a - p, n), to = math.dot(b - p, n);
            if (at < 0f && to < 0f)
                return false;
            if (at < 0f)
                part.x = math.max(part.x, at / (at - to));
            else if (to < 0f)
                part.y = math.min(part.y, at / (at - to));
            return part.x <= part.y;
        }

        /// <summary>Puts an exposed path into the raster: each cell of its corridor gets the class the slide has there, the highest one wins.</summary>
        public static void Paint<T, P>(ref T g, ref P pts, in AvalancheZone z) where T : struct, IAreaGrid where P : struct, IZonePoints
        {
            float r = z.ReachM, arc = 0f;
            for (int i = z.From; i + 1 < z.From + z.Count; i++)
            {
                float3 a = pts[i], b = pts[i + 1];
                float2 d = b.xz - a.xz;
                float len = math.length(d);
                int2 lo = math.clamp((int2)math.ceil((math.min(a.xz, b.xz) - r - AvalancheZoneRules.FirstM) / AvalancheZoneRules.CellM), 0, N - 1),
                     hi = math.clamp((int2)math.floor((math.max(a.xz, b.xz) + r - AvalancheZoneRules.FirstM) / AvalancheZoneRules.CellM), 0, N - 1);
                for (int zz = lo.y; zz <= hi.y; zz++)
                    for (int x = lo.x; x <= hi.x; x++)
                    {
                        float2 p = AvalancheZoneRules.FirstM + new float2(x, zz) * AvalancheZoneRules.CellM;
                        float t = math.saturate(math.dot(p - a.xz, d) / math.max(1e-3f, len * len));
                        if (math.distancesq(p, a.xz + t * d) > r * r)
                            continue;
                        int cell = zz * N + x;
                        byte c = ClassOf(SizeAt(z, arc + t * len, math.lerp(a.y, b.y, t)));
                        if (c > g.Class(cell))
                            g.SetClass(cell, c);
                    }
                arc += len;
            }
        }

        public const int ClosePasses = 4;

        /// <summary>One of the four passes that close the gaps: the highest class around each cell along a row, along a column, then the
        /// lowest. What was one area keeps its outline.</summary>
        public static void Close<T>(ref T g, int pass) where T : struct, IAreaGrid
        {
            bool rows = (pass & 1) == 0, top = pass < 2;
            for (int z = 0; z < N; z++)
                for (int x = 0; x < N; x++)
                {
                    int cell = z * N + x, at = rows ? x : z, step = rows ? 1 : N, best = top ? 0 : Classes;
                    for (int k = math.max(-CloseCells, -at); k <= math.min(CloseCells, N - 1 - at); k++)
                    {
                        int v = rows ? g.Class(cell + k * step) : g.Spare(cell + k * step);
                        best = top ? math.max(best, v) : math.min(best, v);
                    }
                    if (rows)
                        g.SetSpare(cell, (byte)best);
                    else
                        g.SetClass(cell, (byte)best);
                }
        }

        /// <summary>The raster blurred over 3 x 3 cells (weights 1, 2, 1): its lines at half classes have no stairs.</summary>
        private static float Smooth<T>(ref T g, int x, int z) where T : struct, IAreaGrid
        {
            float sum = 0f;
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                    sum += g.Class(math.clamp(z + dz, 0, N - 1) * N + math.clamp(x + dx, 0, N - 1)) * (2 - math.abs(dx)) * (2 - math.abs(dz));
            return sum / 16f;
        }

        /// <summary>The strips and edges between the cell rows <paramref name="fromZ"/> and <paramref name="toZ"/> (exclusive). The two rows
        /// hold Cells entries each.</summary>
        public static void Shape<T, R>(ref T g, int fromZ, int toZ, ref R low, ref R high) where T : struct, IAreaGrid where R : struct, IAreaRow
        {
            toZ = math.min(toZ, N - 1);
            if (fromZ >= toZ)
                return;
            bool any = Row(ref g, fromZ, ref high);
            for (int z = fromZ; z < toZ; z++)
            {
                (low, high) = (high, low);
                bool below = any;
                any = Row(ref g, z + 1, ref high);
                if (!below && !any)
                    continue;
                for (int k = 0; k < SubRows; k++)
                    Strips(ref g, z, (k + 0.5f) / SubRows, ref low, ref high);
                for (int x = 0; x < N - 1; x++)
                    Edge(ref g, x, z, new float4(low[x], low[x + 1], high[x + 1], high[x]));
            }
        }

        private static bool Row<T, R>(ref T g, int z, ref R row) where T : struct, IAreaGrid where R : struct, IAreaRow
        {
            bool any = false;
            for (int x = 0; x < N; x++)
            {
                row[x] = Smooth(ref g, x, z);
                any |= row[x] > 0f;
            }
            return any;
        }

        private static float X(float cells) => AvalancheZoneRules.FirstM + cells * AvalancheZoneRules.CellM;

        private static void Strips<T, R>(ref T g, int z, float up, ref R low, ref R high) where T : struct, IAreaGrid where R : struct, IAreaRow
        {
            var line = new AreaLine { Width = AvalancheZoneRules.CellM / SubRows };
            line.A.y = line.B.y = X(z + up);
            float v0 = math.lerp(low[0], high[0], up);
            int cls = 0;
            for (int x = 0; x < N - 1; x++)
            {
                float v1 = math.lerp(low[x + 1], high[x + 1], up);
                if (cls == 0 && v0 < 0.5f && v1 < 0.5f)
                {
                    v0 = v1;
                    continue;
                }
                Span(ref g, x, z, out float lo, out float hi);
                if (cls != 0 && math.max(line.YHi, hi) - math.min(line.YLo, lo) > RiseM + 2f * BoxM)
                {
                    End(ref g, ref line, X(x), (byte)cls);
                    Begin(ref line, X(x), lo, hi);
                }
                // the half classes crossed inside this cell, in the order they come
                int to = (int)math.floor(v1 + 0.5f), dir = to > cls ? 1 : -1;
                if (cls != 0)
                {
                    line.YLo = math.min(line.YLo, lo);
                    line.YHi = math.max(line.YHi, hi);
                }
                while (cls != to)
                {
                    float at = X(x + math.saturate((math.max(cls, cls + dir) - 0.5f - v0) / (v1 - v0)));
                    if (cls != 0)
                        End(ref g, ref line, at, (byte)cls);
                    cls += dir;
                    Begin(ref line, at, lo, hi);
                }
                v0 = v1;
            }
            if (cls != 0)
                End(ref g, ref line, X(N - 1), (byte)cls);
        }

        private static void Begin(ref AreaLine line, float x, float lo, float hi)
        {
            line.A.x = x;
            line.YLo = lo;
            line.YHi = hi;
        }

        private static void End<T>(ref T g, ref AreaLine line, float x, byte cls) where T : struct, IAreaGrid
        {
            line.B.x = x;
            line.Class = cls;
            if (line.B.x - line.A.x > 0.1f)
                g.AddLine(line);
        }

        /// <summary>The heights at a grid square's corners, with the box's margin.</summary>
        private static void Span<T>(ref T g, int x, int z, out float lo, out float hi) where T : struct, IAreaGrid
        {
            int c = z * N + x;
            var h = new float4(g.Height(c), g.Height(c + 1), g.Height(c + N), g.Height(c + N + 1));
            lo = math.cmin(h) - BoxM;
            hi = math.cmax(h) + BoxM;
        }

        /// <summary>The outer edge through one grid square (<paramref name="v"/>: its corners in order around it).</summary>
        private static void Edge<T>(ref T g, int x, int z, float4 v) where T : struct, IAreaGrid
        {
            const float level = 0.5f;
            bool4 inside = v >= level;
            if (math.all(inside) || !math.any(inside))
                return;
            float2 first = default;
            int found = 0;
            var line = new AreaLine();
            Span(ref g, x, z, out line.YLo, out line.YHi);
            for (int k = 0; k < 4; k++)
            {
                int n = (k + 1) & 3;
                if (inside[k] == inside[n])
                    continue;
                float2 p = math.lerp(Corner(k), Corner(n), (level - v[k]) / (v[n] - v[k]));
                p = AvalancheZoneRules.FirstM + (new float2(x, z) + p) * AvalancheZoneRules.CellM;
                if ((found++ & 1) == 0)
                    first = p;
                else
                {
                    line.A = first;
                    line.B = p;
                    g.AddLine(line);
                }
            }
        }

        private static float2 Corner(int k) => new float2(k == 1 || k == 2 ? 1f : 0f, k >= 2 ? 1f : 0f);
    }
}
