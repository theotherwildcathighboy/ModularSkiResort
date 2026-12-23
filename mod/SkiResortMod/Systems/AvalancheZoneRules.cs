// The map's avalanche paths: every place on the terrain where a slide can start, how far it can run and how large it can get. Pure:
// System + Unity.Mathematics; the same code runs in SkiAvalancheMapSystem's Burst jobs and in tests/TrailBatch (AV-M*).
//   Mark    a CellM cell is a start cell when its slope reaches the terrain factor a slide needs (StartFactor) and it is not under water.
//   Find    from the highest start cell down: a path from it (SlidePathRules, the same path code as a trail's slide), the largest size the
//           path carries (AvalancheSizeRules), then the start cells beside it are taken, so the paths lie next to each other.
//   Kept    sizes 2 to 5. A slope for size 1 only is no path: such a slide hurts nothing.
// Snow, forest and weather are not read: this is what the terrain allows. The numbers: EngineNotes/AvalancheZoneRules.md.

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One avalanche path of the map: its largest slide.</summary>
    internal struct AvalancheZone
    {
        public const byte Building = 1, Road = 2, Track = 4;   // Exposed bits

        public float2 Release;
        public float TopY, LengthM, DropM, HalfM;   // HalfM: the deposit's half width (m)
        public int From, Count;                     // its points in the scan's point list
        public byte Size, Exposed;

        /// <summary>The corridor's half width (m): what a slide of this size reaches.</summary>
        public float ReachM => HalfM + AvalancheSizeRules.MarginM(Size);
    }

    /// <summary>The scan's grid as the rules see it (arrays in the test host, native memory in the job).</summary>
    internal interface IZoneGrid
    {
        float Height(int cell);
        byte Flags(int cell);
        void SetFlags(int cell, byte flags);
        int Order(int i);
        void SetOrder(int i, int cell);
        void AddZone(in AvalancheZone zone);
        void AddPoint(float3 p);
    }

    /// <summary>A finished scan's paths and their points (lists in the test host, native memory in the jobs).</summary>
    internal interface IZoneList
    {
        int Count { get; }
        AvalancheZone Zone(int i);
        float3 Point(int i);
    }

    /// <summary>Counters for the sort by height.</summary>
    internal interface IZoneBuckets
    {
        int this[int i] { get; set; }
    }

    /// <summary>What one scan found (the log and the test bridge).</summary>
    internal struct ZoneCounts
    {
        public int StartCells, Zones, Points, Small, Size2, Size3, Size4, Size5;
        public int Next;    // the start cell to go on with
        public bool Full;   // MaxZones reached: the lower slopes are missing
        public bool Done => Full || Next >= StartCells;
    }

    internal static class AvalancheZoneRules
    {
        public const int Cells = 1024;                  // per side
        public const int TexelsPerCell = 4;             // of the game's 4096 x 4096 heights
        public const float CellM = 14f, MapM = Cells * CellM;
        /// <summary>The cell's height is one texel's: the middle one of its TexelsPerCell (texel centers lie at half a texel).</summary>
        public const int Texel = 2;
        public const float FirstM = -0.5f * MapM + (Texel + 0.5f) * CellM / TexelsPerCell;

        /// <summary>The terrain factor a start cell needs. At full load the danger is this factor, and no slide runs under SlideFrom
        /// (HazardSlideRules): about 30 degrees.</summary>
        public const float StartFactor = (float)HazardSlideRules.SlideFrom;
        /// <summary>A start needs this many start cells among the 5 x 5 around it (about 40 x 40 m): a lone cut bank is no slope.</summary>
        public const int MinStartCells = 8;
        public const int EdgeCells = 4;                 // no start this close to the map's edge
        public const int MaxZones = 8192;
        public const float StraightShare = 0.1f;        // the kept points hold the path's line within this share of its half width
        public const float TakeShare = 2f, TakeSmallM = 20f;   // the start cells within 2 half widths of a path are taken
        public const float WetM = 0.5f;                 // water deeper than this: no start, and a slide ends there

        public const byte Start = 1, Taken = 2, Wet = 4;

        public static float2 CellAt(int cell) => new float2(FirstM + (cell % Cells) * CellM, FirstM + (cell / Cells) * CellM);

        /// <summary>The steepest grade at a cell, over one cell each way.</summary>
        public static float Grade<T>(ref T g, int cell) where T : struct, IZoneGrid
        {
            int x = cell % Cells, z = cell / Cells;
            int w = cell - math.min(x, 1), e = cell + math.min(Cells - 1 - x, 1), s = cell - Cells * math.min(z, 1), n = cell + Cells * math.min(Cells - 1 - z, 1);
            float2 d = new float2((g.Height(e) - g.Height(w)) / math.max(1, e - w), (g.Height(n) - g.Height(s)) / math.max(1, (n - s) / Cells));
            return math.length(d) / CellM;
        }

        /// <summary>Marks the start cells of the rows <paramref name="fromZ"/>..<paramref name="toZ"/> (exclusive). Keeps the Wet flag.</summary>
        public static void Mark<T>(ref T g, int fromZ, int toZ) where T : struct, IZoneGrid
        {
            for (int c = fromZ * Cells; c < toZ * Cells; c++)
            {
                int x = c % Cells, z = c / Cells;
                byte f = (byte)(g.Flags(c) & Wet);
                if (f == 0 && x >= EdgeCells && z >= EdgeCells && x < Cells - EdgeCells && z < Cells - EdgeCells &&
                    AvalancheRules.Terrain(Grade(ref g, c), HazardRules.TrailKindNatural) >= StartFactor)
                    f |= Start;
                g.SetFlags(c, f);
            }
        }

        /// <summary>The start cells by height, highest first, equal heights (to a meter) by cell. <paramref name="buckets"/> has HeightBuckets
        /// entries. Returns their number.</summary>
        public static int Sort<T, B>(ref T g, ref B buckets) where T : struct, IZoneGrid where B : struct, IZoneBuckets
        {
            for (int i = 0; i < HeightBuckets; i++)
                buckets[i] = 0;
            int n = 0;
            for (int c = 0; c < Cells * Cells; c++)
                if ((g.Flags(c) & Start) != 0)
                {
                    buckets[Bucket(g.Height(c))]++;
                    n++;
                }
            int at = 0;
            for (int i = 0; i < HeightBuckets; i++)
            {
                int k = buckets[i];
                buckets[i] = at;
                at += k;
            }
            for (int c = 0; c < Cells * Cells; c++)
                if ((g.Flags(c) & Start) != 0)
                    g.SetOrder(buckets[Bucket(g.Height(c))]++, c);
            return n;
        }

        public const int HeightBuckets = 8192;

        private static int Bucket(float y) => HeightBuckets - 1 - math.clamp((int)math.floor(y) + HeightBuckets / 2, 0, HeightBuckets - 1);

        /// <summary>The grid's height at a plan point, between its cells. Past the edge: the edge's.</summary>
        private struct Ground<T> : ISlideGround where T : struct, IZoneGrid
        {
            public T G;

            public float At(float2 p)
            {
                float2 f = math.clamp((p - FirstM) / CellM, 0f, Cells - 1.001f);
                int2 c = (int2)f;
                f -= c;
                int i = c.y * Cells + c.x;
                return math.lerp(math.lerp(G.Height(i), G.Height(i + 1), f.x), math.lerp(G.Height(i + Cells), G.Height(i + Cells + 1), f.x), f.y);
            }
        }

        /// <summary>The height lost along a path's profile (ISlidePoints: distance, height).</summary>
        private struct Drop<P> : ISlideDrop where P : struct, ISlidePoints
        {
            public P Line;
            public int Count;

            public float DropAt(float m)
            {
                for (int i = 1; i < Count; i++)
                    if (Line[i].x >= m)
                        return Line[0].y - math.lerp(Line[i - 1].y, Line[i].y, math.saturate((m - Line[i - 1].x) / math.max(1e-3f, Line[i].x - Line[i - 1].x)));
                return Line[0].y - Line[Count - 1].y;
            }
        }

        /// <summary>The next paths of the marked and sorted grid, at most <paramref name="walks"/> tried; <paramref name="c"/> starts with its
        /// StartCells and says when it is Done. The three buffers hold SlidePathRules.WalkPoints(PathM(5)) points each.</summary>
        public static void Find<T, P>(ref T g, ref ZoneCounts c, int walks, ref P raw, ref P path, ref P line) where T : struct, IZoneGrid where P : struct, ISlidePoints
        {
            var ground = new Ground<T> { G = g };
            float maxM = AvalancheSizeRules.PathM(AvalancheSizeRules.Max);
            while (walks > 0 && !c.Done)
            {
                int cell = g.Order(c.Next++);
                if ((g.Flags(cell) & Taken) != 0 || StartsAround(ref g, cell) < MinStartCells)
                    continue;
                walks--;
                float2 release = CellAt(cell);
                int n = SlidePathRules.WalkInto(ref ground, release, maxM, ref raw, ref path);
                if (n < 2)
                    continue;
                float arc = 0f;
                int dry = 0;
                for (; dry < n && !IsWet(ref g, path[dry]); dry++)
                {
                    arc += dry > 0 ? math.distance(path[dry - 1], path[dry]) : 0f;
                    line[dry] = new float2(arc, ground.At(path[dry]));
                }
                float len = dry < 2 ? 0f : SlidePathRules.EndOf(ref line, dry, maxM);
                int last = 0;
                while (last + 1 < dry && line[last + 1].x <= len + 0.05f)
                    last++;
                var drop = new Drop<P> { Line = line, Count = last + 1 };
                byte size = len < SlidePathRules.MinPathM ? (byte)0 : AvalancheSizeRules.MaxSize(len, ref drop);
                float half = size == 0 ? 0f : AvalancheSizeRules.HalfWidthM(size, len);
                Take(ref g, ref path, last, size >= 2 ? TakeShare * half : TakeSmallM);
                if (size < 2)
                {
                    c.Small++;
                    continue;
                }
                if (c.Zones == MaxZones)
                {
                    c.Full = true;
                    return;
                }
                var zone = new AvalancheZone
                {
                    Release = release, TopY = line[0].y, LengthM = line[last].x, DropM = line[0].y - line[last].y, HalfM = half, Size = size, From = c.Points,
                };
                for (int i = 0; ; i = Straight(ref path, i, last, StraightShare * half))
                {
                    g.AddPoint(new float3(path[i].x, line[i].y, path[i].y));
                    zone.Count++;
                    if (i == last)
                        break;
                }
                c.Points += zone.Count;
                c.Zones++;
                c.Size2 += size == 2 ? 1 : 0;
                c.Size3 += size == 3 ? 1 : 0;
                c.Size4 += size == 4 ? 1 : 0;
                c.Size5 += size == 5 ? 1 : 0;
                g.AddZone(zone);
            }
        }

        /// <summary>The farthest point a straight line from point <paramref name="from"/> reaches with every point between within <paramref name="offM"/>.</summary>
        private static int Straight<P>(ref P path, int from, int last, float offM) where P : struct, ISlidePoints
        {
            int to = from + 1;
            for (int next = to + 1; next <= last; next++)
            {
                for (int i = from + 1; i < next; i++)
                    if (HazardSlideRules.PointSegDist2(path[i], path[from], path[next]) > offM * offM)
                        return to;
                to = next;
            }
            return to;
        }

        private static int StartsAround<T>(ref T g, int cell) where T : struct, IZoneGrid
        {
            int n = 0;
            for (int dz = -2; dz <= 2; dz++)
                for (int dx = -2; dx <= 2; dx++)
                    n += g.Flags(cell + dz * Cells + dx) & Start;   // EdgeCells keeps this inside the grid
            return n;
        }

        private static bool IsWet<T>(ref T g, float2 p) where T : struct, IZoneGrid
        {
            int2 c = math.clamp((int2)math.round((p - FirstM) / CellM), 0, Cells - 1);
            return (g.Flags(c.y * Cells + c.x) & Wet) != 0;
        }

        /// <summary>Takes the start cells within <paramref name="reachM"/> of the path's points 0..<paramref name="last"/>.</summary>
        private static void Take<T, P>(ref T g, ref P path, int last, float reachM) where T : struct, IZoneGrid where P : struct, ISlidePoints
        {
            int step = math.max(1, (int)(0.5f * reachM / SlidePathRules.StepM));
            for (int i = 0; ; i = math.min(last, i + step))
            {
                float2 at = (path[i] - FirstM) / CellM;
                float r = reachM / CellM;
                int2 lo = math.clamp((int2)math.ceil(at - r), 0, Cells - 1), hi = math.clamp((int2)math.floor(at + r), 0, Cells - 1);
                for (int z = lo.y; z <= hi.y; z++)
                    for (int x = lo.x; x <= hi.x; x++)
                    {
                        int cell = z * Cells + x;
                        byte f = g.Flags(cell);
                        if ((f & Start) != 0 && math.lengthsq(new float2(x, z) - at) <= r * r)
                            g.SetFlags(cell, (byte)(f | Taken));
                    }
                if (i == last)
                    break;
            }
        }

        // ---- what stands in a path ----------------------------------------------------------------------------------------------------

        /// <summary>The squared distance from <paramref name="p"/> to a path (its points From..From + Count).</summary>
        public static float Dist2<P>(ref P pts, in AvalancheZone z, float2 p) where P : struct, ISlidePoints
        {
            float best = float.PositiveInfinity;
            for (int i = z.From; i + 1 < z.From + z.Count; i++)
                best = math.min(best, HazardSlideRules.PointSegDist2(p, pts[i], pts[i + 1]));
            return best;
        }

        /// <summary>A building's footprint (its plan corners in order) touches the path's corridor.</summary>
        public static bool Reaches<P>(ref P pts, in AvalancheZone z, float2 c0, float2 c1, float2 c2, float2 c3) where P : struct, ISlidePoints
        {
            float r2 = z.ReachM * z.ReachM;
            for (int i = z.From; i + 1 < z.From + z.Count; i++)
            {
                float2 a = pts[i], b = pts[i + 1];
                if (HazardSlideRules.InQuad(a, c0, c1, c2, c3) || HazardSlideRules.SegSegDist2(a, b, c0, c1) <= r2 || HazardSlideRules.SegSegDist2(a, b, c1, c2) <= r2 ||
                    HazardSlideRules.SegSegDist2(a, b, c2, c3) <= r2 || HazardSlideRules.SegSegDist2(a, b, c3, c0) <= r2)
                    return true;
            }
            return false;
        }
    }
}
