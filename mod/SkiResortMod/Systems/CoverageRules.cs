// Pure rules of the bowls (1.1, PLAN-1.1 T4): the coverage mask a Bowl-kind trail owns (SkiCoverageRow, row 20), the area brush, the
// facts a bowl is judged by (area, pieces, holes, span), its outline and its generated fall lines. Every number the trail system and the
// tool need about a bowl comes from here, so tests/TrailBatch and tests/SaveBatch can pin it:
//   * THE MASK IS THE TRUTH. A world-aligned grid of StepCm cells (DefaultStepCm 3.5 m), one byte of coverage per cell (0..255, inside
//     from InsideValue on). Holes are allowed (a tree island is a hole). The saved rows: SkiCoverageRow.cs "THE SAVE CONTRACT".
//   * The bowl's SkiTrailPoint buffer is DERIVED: the main fall line (FallLines), regenerated on every mask edit, so the spine-based
//     consumers (binding gate, profile, name, census) keep working unchanged. A later build may route the lines better without a
//     layout change.
//   * The brush paints a feathered disc (the outer FeatherShare of the radius fades to 0), erasing lowers the cells the same way.
//   * One bowl is one connected piece (8-neighbor). A brush stroke that splits it is refused (REFUSE_BOWL_SPLIT), never auto-split.
// Pure file: System + Unity.Mathematics only (net48 mod and the net8 hosts). No ECS, no Unity engine types.

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One saved mask row, the plain side of SkiCoverageRow: 64 cells of one grid row, cell 8j + b in byte b of Cj.</summary>
    public struct MaskRow
    {
        public int Key;
        public long C0, C1, C2, C3, C4, C5, C6, C7;

        public long Word(int j)
        {
            switch (j)
            {
                case 0: return C0;
                case 1: return C1;
                case 2: return C2;
                case 3: return C3;
                case 4: return C4;
                case 5: return C5;
                case 6: return C6;
                default: return C7;
            }
        }

        public void SetWord(int j, long v)
        {
            switch (j)
            {
                case 0: C0 = v; break;
                case 1: C1 = v; break;
                case 2: C2 = v; break;
                case 3: C3 = v; break;
                case 4: C4 = v; break;
                case 5: C5 = v; break;
                case 6: C6 = v; break;
                default: C7 = v; break;
            }
        }
    }

    /// <summary>A bowl's coverage mask in memory: 64-cell chunks of a world-aligned grid, keyed like SkiCoverageRow.m_Key.</summary>
    public sealed class CoverageMask
    {
        public const int ChunkCells = 64;
        public const int MaxRow = short.MaxValue, MinRow = short.MinValue;

        public readonly int StepCm;
        private readonly Dictionary<int, byte[]> m_Chunks = new Dictionary<int, byte[]>();

        public CoverageMask(int stepCm)
        {
            StepCm = stepCm >= CoverageRules.MinStepCm && stepCm <= CoverageRules.MaxStepCm ? stepCm : CoverageRules.DefaultStepCm;
        }

        /// <summary>The cell size in meters.</summary>
        public float CellM => StepCm / 100f;

        public int ChunkCount => m_Chunks.Count;

        public IEnumerable<KeyValuePair<int, byte[]>> Chunks => m_Chunks;

        public static int Key(int row, int chunk) => (row << 16) | (chunk & 0xFFFF);
        public static int RowOf(int key) => key >> 16;
        public static int ChunkOf(int key) => (short)(key & 0xFFFF);

        /// <summary>The cell index of a world coordinate (m).</summary>
        public int CellOf(float m) => (int)Math.Floor(m * 100.0 / StepCm);

        /// <summary>The world plan center (m) of cell (cx, cz).</summary>
        public float2 CenterOf(int cx, int cz) => new float2((float)((cx + 0.5) * StepCm / 100.0), (float)((cz + 0.5) * StepCm / 100.0));

        public byte Get(int cx, int cz)
        {
            if (cz < MinRow || cz > MaxRow)
                return 0;
            return m_Chunks.TryGetValue(Key(cz, cx >> 6), out byte[] c) ? c[cx & 63] : (byte)0;
        }

        /// <summary>The coverage at a world plan point (the cell it lies in).</summary>
        public byte At(float2 p) => Get(CellOf(p.x), CellOf(p.y));

        public void Set(int cx, int cz, byte v)
        {
            if (cz < MinRow || cz > MaxRow || (cx >> 6) < short.MinValue || (cx >> 6) > short.MaxValue)
                return;
            int key = Key(cz, cx >> 6);
            if (!m_Chunks.TryGetValue(key, out byte[] c))
            {
                if (v == 0)
                    return;
                c = new byte[ChunkCells];
                m_Chunks.Add(key, c);
            }
            c[cx & 63] = v;
        }

        /// <summary>Drops every all-zero chunk (the saved rows never hold one).</summary>
        public void Compact()
        {
            List<int> drop = null;
            foreach (KeyValuePair<int, byte[]> kv in m_Chunks)
            {
                bool any = false;
                for (int i = 0; i < ChunkCells && !any; i++)
                    any = kv.Value[i] != 0;
                if (!any)
                    (drop ??= new List<int>()).Add(kv.Key);
            }
            if (drop != null)
                foreach (int k in drop)
                    m_Chunks.Remove(k);
        }

        /// <summary>The cell bounds (inclusive) of every non-zero cell. False for an empty mask.</summary>
        public bool Bounds(out int x0, out int z0, out int x1, out int z1)
        {
            x0 = z0 = int.MaxValue;
            x1 = z1 = int.MinValue;
            foreach (KeyValuePair<int, byte[]> kv in m_Chunks)
            {
                int row = RowOf(kv.Key), baseX = ChunkOf(kv.Key) * ChunkCells;
                for (int i = 0; i < ChunkCells; i++)
                {
                    if (kv.Value[i] == 0)
                        continue;
                    int cx = baseX + i;
                    if (cx < x0) x0 = cx;
                    if (cx > x1) x1 = cx;
                    if (row < z0) z0 = row;
                    if (row > z1) z1 = row;
                }
            }
            return x0 <= x1;
        }

        public CoverageMask Clone()
        {
            var m = new CoverageMask(StepCm);
            foreach (KeyValuePair<int, byte[]> kv in m_Chunks)
                m.m_Chunks.Add(kv.Key, (byte[])kv.Value.Clone());
            return m;
        }
    }

    /// <summary>The facts a bowl is judged by (never saved).</summary>
    public struct MaskFacts
    {
        public float AreaM2;           // sum of coverage x cell area
        public int InsideCells;        // cells at or above InsideValue
        public int Pieces;             // 8-connected pieces of inside cells
        public int Holes;              // enclosed 4-connected empty regions of the largest piece
        public float SpanM;            // the larger side of the bounds
        public float2 Min, Max;        // plan bounds (m) of the non-zero cells
    }

    /// <summary>A dense copy of a mask over its bounds plus a margin: the grid the analyses run on.</summary>
    public sealed class MaskGrid
    {
        public int X0, Z0, W, H;
        public float CellM;
        public byte[] V;
        /// <summary>Piece label per cell (0 = not inside), set by CoverageRules.Label.</summary>
        public int[] Piece;
        public int Pieces;
        public int Largest;     // the label of the largest piece (0 when none)
        public int LargestCells;

        public int Index(int i, int j) => j * W + i;
        public bool Valid(int i, int j) => i >= 0 && j >= 0 && i < W && j < H;
        public bool In(int i, int j) => Valid(i, j) && V[j * W + i] >= CoverageRules.InsideValue;
        public bool InLargest(int i, int j) => Valid(i, j) && Piece != null && Largest != 0 && Piece[j * W + i] == Largest;
        public float2 Center(int i, int j) => new float2((X0 + i + 0.5f) * CellM, (Z0 + j + 0.5f) * CellM);
        public float2 Corner(int i, int j) => new float2((X0 + i) * CellM, (Z0 + j) * CellM);
        public int CellI(float x) => (int)math.floor(x / CellM) - X0;
        public int CellJ(float z) => (int)math.floor(z / CellM) - Z0;
    }

    /// <summary>A bowl's generated lines: the main fall line first (the trail's SkiTrailPoint buffer), then the other entries.</summary>
    public sealed class BowlLines
    {
        public readonly List<TrailShape> Lines = new List<TrailShape>();
        public float TopM, BottomM;
        public float2 Exit;
        public TrailShape Main => Lines.Count > 0 ? Lines[0] : null;
    }

    public static class CoverageRules
    {
        /// <summary>SkiTrail.m_StepCm of a new bowl: the cell size (3.5 m: a quarter of the 14 m vanilla snow texel, fine enough for a
        /// 6 m brush edge, 20 ha = about 16,000 cells = about 400 rows of 69 bytes).</summary>
        public const int DefaultStepCm = 350;
        public const int MinStepCm = 100, MaxStepCm = 2000;

        /// <summary>A cell is inside the bowl from this coverage on (the outline, the pieces, the fall lines, the hit test).</summary>
        public const byte InsideValue = 128;

        /// <summary>The outer share of the brush radius that feathers from 255 to 0.</summary>
        public const float FeatherShare = 0.25f;

        /// <summary>Brush diameter range (m): the trail tool's width range.</summary>
        public const float MinBrushM = TrailRules.MinWidthM, MaxBrushM = TrailRules.MaxWidthM;

        /// <summary>Bowl size limits: smaller is a corridor's job, larger is a guard (4 km2 = about 330,000 cells, 400 KB of rows).</summary>
        public const float MinAreaM2 = 2500f, MaxAreaM2 = 4000000f, MaxSpanM = 6000f;

        /// <summary>The route grid of the fall lines holds at most about this many nodes (bigger masks route on coarser nodes).</summary>
        public const int RouteNodes = 40000;

        /// <summary>Meters of route length one meter of climb costs (a fall line never climbs where it can go around).</summary>
        public const float UphillPenalty = 25f;

        /// <summary>Route cost factor of a node at the mask edge (lines keep off the edge where the bowl is wide enough).</summary>
        public const float EdgeFactor = 2f;

        /// <summary>One more entry per this much area, up to MaxEntries.</summary>
        public const float AreaPerEntryM2 = 30000f;
        public const int MaxEntries = 6;

        /// <summary>The top band entries start in: the upper share of the bowl's drop.</summary>
        public const float TopBandShare = 0.2f;

        /// <summary>Two entries closer than this (plan, m) are one.</summary>
        public const float MinEntryGapM = 40f;

        /// <summary>The outline's simplification tolerance in cells.</summary>
        public const float OutlineToleranceCells = 0.6f;

        // ---- the brush

        /// <summary>Paints (or erases) a feathered stroke segment from a to b with a brush of <paramref name="sizeM"/> diameter. Paint
        /// keeps the higher value per cell, erase lowers a cell to at most 255 minus the brush's value. Returns the cells changed.</summary>
        public static int Stroke(CoverageMask mask, float2 a, float2 b, float sizeM, bool erase)
        {
            if (mask == null || !math.isfinite(sizeM))
                return 0;
            return StrokeRadius(mask, a, b, math.clamp(sizeM, MinBrushM, MaxBrushM) * 0.5f, erase);
        }

        /// <summary>The area (m2) a feathered disc of radius <paramref name="radiusM"/> covers (the core plus the linear feather ring's
        /// integral); the radius for an area is found by RadiusForAreaM2.</summary>
        public static float DiscAreaM2(float radiusM)
        {
            double r = radiusM, ri = r * (1.0 - FeatherShare);
            if (!(r > 0.0))
                return 0f;
            double ring = r > ri ? 2.0 * Math.PI / (r - ri) * (r * r * r / 6.0 - r * ri * ri / 2.0 + ri * ri * ri / 3.0) : 0.0;
            return (float)(Math.PI * ri * ri + ring);
        }

        /// <summary>The radius of the feathered disc that covers <paramref name="areaM2"/> (DiscAreaM2 is r squared times a constant).</summary>
        public static float RadiusForAreaM2(float areaM2) => areaM2 > 0f ? (float)Math.Sqrt(areaM2 / DiscAreaM2(1f)) : 0f;
        /// <summary>A disc of any radius with the brush's feather (dev fills and tests: a 20 ha bowl is wider than the largest brush).</summary>
        public static int Disc(CoverageMask mask, float2 center, float radiusM, bool erase) => StrokeRadius(mask, center, center, radiusM, erase);

        private static int StrokeRadius(CoverageMask mask, float2 a, float2 b, float r, bool erase)
        {
            if (mask == null || !math.all(math.isfinite(a)) || !math.all(math.isfinite(b)) || !(r > 0f) || !math.isfinite(r))
                return 0;
            float inner = r * (1f - FeatherShare);
            float2 lo = math.min(a, b) - r, hi = math.max(a, b) + r;
            int x0 = mask.CellOf(lo.x), x1 = mask.CellOf(hi.x), z0 = mask.CellOf(lo.y), z1 = mask.CellOf(hi.y);
            float2 ab = b - a;
            float len2 = math.lengthsq(ab);
            int changed = 0;
            for (int cz = z0; cz <= z1; cz++)
            {
                for (int cx = x0; cx <= x1; cx++)
                {
                    float2 p = mask.CenterOf(cx, cz);
                    float t = len2 > 1e-8f ? math.saturate(math.dot(p - a, ab) / len2) : 0f;
                    float d = math.distance(p, a + ab * t);
                    if (d >= r)
                        continue;
                    int v = d <= inner ? 255 : (int)math.round(255f * (r - d) / math.max(1e-4f, r - inner));
                    if (v <= 0)
                        continue;
                    byte old = mask.Get(cx, cz);
                    int nv = erase ? math.min(old, 255 - v) : math.max(old, v);
                    if (nv != old)
                    {
                        mask.Set(cx, cz, (byte)nv);
                        changed++;
                    }
                }
            }
            return changed;
        }

        /// <summary>A disc stamp (one brush dab).</summary>
        public static int Dab(CoverageMask mask, float2 center, float sizeM, bool erase) => Stroke(mask, center, center, sizeM, erase);

        // ---- facts

        /// <summary>The bowl area (m2): every cell's coverage share x the cell area (the feathered edge counts by its share).</summary>
        public static float AreaM2(CoverageMask mask)
        {
            if (mask == null)
                return 0f;
            long sum = 0;
            foreach (KeyValuePair<int, byte[]> kv in mask.Chunks)
                for (int i = 0; i < CoverageMask.ChunkCells; i++)
                    sum += kv.Value[i];
            double cell = mask.CellM;
            return (float)(sum / 255.0 * cell * cell);
        }

        /// <summary>True when <paramref name="p"/> lies inside the bowl (its cell at or above InsideValue).</summary>
        public static bool Hits(CoverageMask mask, float2 p) => mask != null && mask.At(p) >= InsideValue;

        /// <summary>The dense grid over the mask's bounds plus <paramref name="margin"/> empty cells each side, labeled. Null for an empty
        /// mask or one whose bounds pass MaxSpanM by more than a cell (the grid would be too big to build).</summary>
        public static MaskGrid Grid(CoverageMask mask, int margin = 1)
        {
            if (mask == null || !mask.Bounds(out int x0, out int z0, out int x1, out int z1))
                return null;
            int spanCells = (int)math.ceil(MaxSpanM / mask.CellM) + 2;
            if (x1 - x0 + 1 > spanCells || z1 - z0 + 1 > spanCells)
                return null;
            var g = new MaskGrid
            {
                X0 = x0 - margin,
                Z0 = z0 - margin,
                W = x1 - x0 + 1 + 2 * margin,
                H = z1 - z0 + 1 + 2 * margin,
                CellM = mask.CellM,
            };
            g.V = new byte[g.W * g.H];
            foreach (KeyValuePair<int, byte[]> kv in mask.Chunks)
            {
                int row = CoverageMask.RowOf(kv.Key), baseX = CoverageMask.ChunkOf(kv.Key) * CoverageMask.ChunkCells;
                int j = row - g.Z0;
                for (int k = 0; k < CoverageMask.ChunkCells; k++)
                {
                    if (kv.Value[k] == 0)
                        continue;
                    int i = baseX + k - g.X0;
                    g.V[j * g.W + i] = kv.Value[k];
                }
            }
            Label(g);
            return g;
        }

        private static readonly int[] s_Di8 = { 1, 1, 0, -1, -1, -1, 0, 1 };
        private static readonly int[] s_Dj8 = { 0, 1, 1, 1, 0, -1, -1, -1 };
        private static readonly int[] s_Di4 = { 1, 0, -1, 0 };
        private static readonly int[] s_Dj4 = { 0, 1, 0, -1 };

        /// <summary>Labels the 8-connected pieces of inside cells (MaskGrid.Piece, Pieces, Largest).</summary>
        public static void Label(MaskGrid g)
        {
            g.Piece = new int[g.W * g.H];
            g.Pieces = 0;
            g.Largest = 0;
            g.LargestCells = 0;
            var stack = new Stack<int>();
            for (int s = 0; s < g.V.Length; s++)
            {
                if (g.Piece[s] != 0 || g.V[s] < InsideValue)
                    continue;
                int label = ++g.Pieces, count = 0;
                g.Piece[s] = label;
                stack.Push(s);
                while (stack.Count > 0)
                {
                    int c = stack.Pop();
                    count++;
                    int ci = c % g.W, cj = c / g.W;
                    for (int d = 0; d < 8; d++)
                    {
                        int ni = ci + s_Di8[d], nj = cj + s_Dj8[d];
                        if (!g.Valid(ni, nj))
                            continue;
                        int n = nj * g.W + ni;
                        if (g.Piece[n] != 0 || g.V[n] < InsideValue)
                            continue;
                        g.Piece[n] = label;
                        stack.Push(n);
                    }
                }
                if (count > g.LargestCells)
                {
                    g.LargestCells = count;
                    g.Largest = label;
                }
            }
        }

        /// <summary>The enclosed empty regions of the largest piece: 4-connected regions of cells outside it that do not reach the grid
        /// border (the margin is empty, so the outside is one region that does).</summary>
        public static int Holes(MaskGrid g)
        {
            if (g == null || g.Largest == 0)
                return 0;
            var seen = new bool[g.W * g.H];
            var stack = new Stack<int>();
            int holes = 0;
            for (int s = 0; s < seen.Length; s++)
            {
                if (seen[s] || g.Piece[s] == g.Largest)
                    continue;
                bool border = false;
                seen[s] = true;
                stack.Push(s);
                while (stack.Count > 0)
                {
                    int c = stack.Pop();
                    int ci = c % g.W, cj = c / g.W;
                    if (ci == 0 || cj == 0 || ci == g.W - 1 || cj == g.H - 1)
                        border = true;
                    for (int d = 0; d < 4; d++)
                    {
                        int ni = ci + s_Di4[d], nj = cj + s_Dj4[d];
                        if (!g.Valid(ni, nj))
                            continue;
                        int n = nj * g.W + ni;
                        if (seen[n] || g.Piece[n] == g.Largest)
                            continue;
                        seen[n] = true;
                        stack.Push(n);
                    }
                }
                if (!border)
                    holes++;
            }
            return holes;
        }

        /// <summary>The facts of a mask (area, inside cells, pieces, holes, span, bounds).</summary>
        public static MaskFacts Facts(CoverageMask mask)
        {
            var f = new MaskFacts { AreaM2 = AreaM2(mask) };
            if (mask == null || !mask.Bounds(out int x0, out int z0, out int x1, out int z1))
                return f;
            float c = mask.CellM;
            f.Min = new float2(x0 * c, z0 * c);
            f.Max = new float2((x1 + 1) * c, (z1 + 1) * c);
            f.SpanM = math.cmax(f.Max - f.Min);
            MaskGrid g = Grid(mask);
            if (g == null)
                return f;
            for (int k = 0; k < g.V.Length; k++)
                if (g.V[k] >= InsideValue)
                    f.InsideCells++;
            f.Pieces = g.Pieces;
            f.Holes = Holes(g);
            return f;
        }

        /// <summary>Why a mask cannot be a bowl, or null when it can. The key names a LocaleEN line SkiResort.Trail.REFUSE_*.</summary>
        public static string Refusal(MaskFacts f)
        {
            if (f.SpanM > MaxSpanM || f.AreaM2 > MaxAreaM2)
                return "REFUSE_BOWL_LARGE";
            if (f.InsideCells == 0 || f.AreaM2 < MinAreaM2)
                return "REFUSE_BOWL_SMALL";
            if (f.Pieces > 1)
                return "REFUSE_BOWL_SPLIT";
            return null;
        }

        // ---- the outline

        /// <summary>The boundary loops of the largest piece in world plan meters, simplified: the outer loop first (counter-clockwise,
        /// x right and z up), then one loop per hole (clockwise). Diagonal neighbors stay joined (8-connected pieces: a right turn is
        /// preferred where two loops touch at a corner). Empty for an empty grid.</summary>
        public static List<float2[]> Outline(MaskGrid g)
        {
            var loops = new List<float2[]>();
            if (g == null || g.Largest == 0)
                return loops;
            // directed edges with the piece on the left: from vertex (vi, vj) in direction d (0 +x, 1 +z, 2 -x, 3 -z)
            var outgoing = new Dictionary<long, List<int>>();
            var edgeFrom = new List<long>();
            var edgeDir = new List<int>();
            void Add(int vi, int vj, int dir)
            {
                long key = VKey(vi, vj);
                if (!outgoing.TryGetValue(key, out List<int> list))
                    outgoing.Add(key, list = new List<int>(2));
                list.Add(edgeFrom.Count);
                edgeFrom.Add(key);
                edgeDir.Add(dir);
            }
            for (int j = 0; j < g.H; j++)
            {
                for (int i = 0; i < g.W; i++)
                {
                    if (!g.InLargest(i, j))
                        continue;
                    if (!g.InLargest(i, j - 1)) Add(i, j, 0);          // bottom, +x
                    if (!g.InLargest(i + 1, j)) Add(i + 1, j, 1);      // right, +z
                    if (!g.InLargest(i, j + 1)) Add(i + 1, j + 1, 2);  // top, -x
                    if (!g.InLargest(i - 1, j)) Add(i, j + 1, 3);      // left, -z
                }
            }
            var used = new bool[edgeFrom.Count];
            for (int e0 = 0; e0 < edgeFrom.Count; e0++)
            {
                if (used[e0])
                    continue;
                var pts = new List<int2>();
                int e = e0;
                while (!used[e])
                {
                    used[e] = true;
                    int2 v = VOf(edgeFrom[e]);
                    pts.Add(v);
                    int d = edgeDir[e];
                    int2 to = v + Step(d);
                    if (!outgoing.TryGetValue(VKey(to.x, to.y), out List<int> next))
                        break;
                    int pick = -1, pickRank = int.MaxValue;
                    foreach (int n in next)
                    {
                        if (used[n] && n != e0)
                            continue;
                        // rank by turn: right (d - 1) first, then straight, then left
                        int turn = (edgeDir[n] - d + 4) % 4;   // 0 straight, 1 left, 3 right
                        int rank = turn == 3 ? 0 : turn == 0 ? 1 : 2;
                        if (rank < pickRank)
                        {
                            pickRank = rank;
                            pick = n;
                        }
                    }
                    if (pick < 0)
                        break;
                    e = pick;
                }
                if (pts.Count < 4)
                    continue;
                var world = new float2[pts.Count];
                for (int k = 0; k < pts.Count; k++)
                    world[k] = g.Corner(pts[k].x, pts[k].y);
                loops.Add(SimplifyLoop(world, OutlineToleranceCells * g.CellM));
            }
            // the outer loop (the largest positive area) first
            int outer = -1;
            float best = float.MinValue;
            for (int k = 0; k < loops.Count; k++)
            {
                float a = SignedArea(loops[k]);
                if (a > best)
                {
                    best = a;
                    outer = k;
                }
            }
            if (outer > 0)
            {
                float2[] o = loops[outer];
                loops.RemoveAt(outer);
                loops.Insert(0, o);
            }
            return loops;
        }

        private static long VKey(int i, int j) => ((long)i << 32) | (uint)j;
        private static int2 VOf(long key) => new int2((int)(key >> 32), (int)(key & 0xFFFFFFFF));

        private static int2 Step(int d)
        {
            switch (d)
            {
                case 0: return new int2(1, 0);
                case 1: return new int2(0, 1);
                case 2: return new int2(-1, 0);
                default: return new int2(0, -1);
            }
        }

        /// <summary>Signed area (m2) of a closed loop: positive counter-clockwise.</summary>
        public static float SignedArea(float2[] loop)
        {
            double a = 0.0;
            for (int i = 0, n = loop.Length; i < n; i++)
            {
                float2 p = loop[i], q = loop[(i + 1) % n];
                a += (double)p.x * q.y - (double)q.x * p.y;
            }
            return (float)(a * 0.5);
        }

        /// <summary>Douglas-Peucker on a closed loop: split at the point farthest from the first, simplify both halves.</summary>
        public static float2[] SimplifyLoop(float2[] loop, float tolerance)
        {
            int n = loop.Length;
            if (n < 4)
                return loop;
            int far = 0;
            float farD = -1f;
            for (int i = 1; i < n; i++)
            {
                float d = math.distancesq(loop[0], loop[i]);
                if (d > farD)
                {
                    farD = d;
                    far = i;
                }
            }
            var keep = new bool[n + 1];
            var pts = new float2[n + 1];
            Array.Copy(loop, pts, n);
            pts[n] = loop[0];
            keep[0] = keep[far] = keep[n] = true;
            Dp(pts, 0, far, tolerance, keep);
            Dp(pts, far, n, tolerance, keep);
            var result = new List<float2>();
            for (int i = 0; i < n; i++)
                if (keep[i])
                    result.Add(pts[i]);
            return result.Count >= 3 ? result.ToArray() : loop;
        }

        private static void Dp(float2[] pts, int a, int b, float tol, bool[] keep)
        {
            if (b - a < 2)
                return;
            float2 p = pts[a], q = pts[b], pq = q - p;
            float len2 = math.lengthsq(pq);
            int best = -1;
            float bestD = tol;
            for (int i = a + 1; i < b; i++)
            {
                float t = len2 > 1e-8f ? math.saturate(math.dot(pts[i] - p, pq) / len2) : 0f;
                float d = math.distance(pts[i], p + pq * t);
                if (d > bestD)
                {
                    bestD = d;
                    best = i;
                }
            }
            if (best < 0)
                return;
            keep[best] = true;
            Dp(pts, a, best, tol, keep);
            Dp(pts, best, b, tol, keep);
        }

        // ---- the fall lines

        /// <summary>The bowl's lines over the terrain (<paramref name="heightAt"/> = the terrain height at a plan point): the exit is the
        /// lowest inside point of the largest piece; every line runs from an entry in the top band down to the exit along the cheapest
        /// route (8-neighbor, climbing costs UphillPenalty m per m, edge nodes EdgeFactor), smoothed and resampled to the trail point
        /// step, each point's width the mask's cross-section there. The main line starts at the highest point; more entries (one per
        /// AreaPerEntryM2, up to MaxEntries) spread over the top band. Null when no line of TrailRules.MinLengthM fits.</summary>
        public static BowlLines FallLines(MaskGrid g, Func<float2, float> heightAt)
        {
            if (g == null || g.Largest == 0 || heightAt == null)
                return null;
            int s = math.max(1, (int)math.ceil(math.sqrt(g.LargestCells / (double)RouteNodes)));
            int nw = (g.W + s - 1) / s, nh = (g.H + s - 1) / s;
            int count = nw * nh;
            var inside = new bool[count];
            var h = new float[count];
            var pos = new float2[count];
            for (int nj = 0; nj < nh; nj++)
            {
                for (int ni = 0; ni < nw; ni++)
                {
                    int ci = math.min(g.W - 1, ni * s + s / 2), cj = math.min(g.H - 1, nj * s + s / 2);
                    int k = nj * nw + ni;
                    if (!g.InLargest(ci, cj))
                        continue;
                    inside[k] = true;
                    pos[k] = g.Center(ci, cj);
                    float y = heightAt(pos[k]);
                    h[k] = math.isfinite(y) ? y : 0f;
                }
            }
            int exit = -1, top = -1;
            for (int k = 0; k < count; k++)
            {
                if (!inside[k])
                    continue;
                if (exit < 0 || h[k] < h[exit])
                    exit = k;
            }
            if (exit < 0)
                return null;
            var edge = new bool[count];
            for (int k = 0; k < count; k++)
            {
                if (!inside[k])
                    continue;
                int ki = k % nw, kj = k / nw;
                for (int d = 0; d < 8 && !edge[k]; d++)
                {
                    int ni = ki + s_Di8[d], nj = kj + s_Dj8[d];
                    edge[k] = ni < 0 || nj < 0 || ni >= nw || nj >= nh || !inside[nj * nw + ni];
                }
            }
            // Dijkstra from the exit: dist[u] = the cost from u down to the exit, next[u] = the next node toward it
            var dist = new float[count];
            var next = new int[count];
            for (int k = 0; k < count; k++)
            {
                dist[k] = float.PositiveInfinity;
                next[k] = -1;
            }
            dist[exit] = 0f;
            var heap = new MinHeap(1024);
            heap.Push(0f, exit);
            while (heap.Count > 0)
            {
                heap.Pop(out float dv, out int v);
                if (dv > dist[v])
                    continue;
                int vi = v % nw, vj = v / nw;
                for (int d = 0; d < 8; d++)
                {
                    int ui = vi + s_Di8[d], uj = vj + s_Dj8[d];
                    if (ui < 0 || uj < 0 || ui >= nw || uj >= nh)
                        continue;
                    int u = uj * nw + ui;
                    if (!inside[u])
                        continue;
                    float len = math.distance(pos[u], pos[v]) * (edge[v] ? EdgeFactor : 1f);
                    float cost = len + UphillPenalty * math.max(0f, h[v] - h[u]);
                    float nd = dv + cost;
                    if (nd < dist[u])
                    {
                        dist[u] = nd;
                        next[u] = v;
                        heap.Push(nd, u);
                    }
                }
            }
            for (int k = 0; k < count; k++)
                if (inside[k] && !float.IsPositiveInfinity(dist[k]) && (top < 0 || h[k] > h[top] || (h[k] == h[top] && dist[k] > dist[top])))
                    top = k;
            if (top < 0 || top == exit)
                return null;
            // (a flat bowl: the highest ties everywhere, so the entry is the node farthest from the exit)
            var lines = new BowlLines { TopM = h[top], BottomM = h[exit], Exit = pos[exit] };
            // entries: the highest node, then farthest-point picks over the top band
            float band = h[top] - TopBandShare * (h[top] - h[exit]);
            int wanted = math.clamp((int)(LargestAreaM2(g) / AreaPerEntryM2) + 1, 1, MaxEntries);
            var entries = new List<int> { top };
            while (entries.Count < wanted)
            {
                int pick = -1;
                float pickD = MinEntryGapM;
                for (int k = 0; k < count; k++)
                {
                    if (!inside[k] || h[k] < band || float.IsPositiveInfinity(dist[k]))
                        continue;
                    float dmin = float.MaxValue;
                    foreach (int e in entries)
                        dmin = math.min(dmin, math.distance(pos[k], pos[e]));
                    if (dmin > pickD)
                    {
                        pickD = dmin;
                        pick = k;
                    }
                }
                if (pick < 0)
                    break;
                entries.Add(pick);
            }
            foreach (int e in entries)
            {
                var raw = new List<float2>();
                int guard = count + 1;
                for (int k = e; k >= 0 && guard-- > 0; k = next[k])
                    raw.Add(pos[k]);
                TrailShape line = LineOf(g, raw);
                if (line != null)
                    lines.Lines.Add(line);
            }
            return lines.Lines.Count > 0 ? lines : null;
        }

        /// <summary>The area (m2) of the largest piece, by coverage.</summary>
        public static float LargestAreaM2(MaskGrid g)
        {
            if (g == null || g.Largest == 0)
                return 0f;
            long sum = 0;
            for (int k = 0; k < g.V.Length; k++)
                if (g.Piece[k] == g.Largest)
                    sum += g.V[k];
            return (float)(sum / 255.0 * g.CellM * g.CellM);
        }

        /// <summary>A route (node centers, top to exit) to a trail shape: a 3-pass moving average (ends fixed; a smoothed point that leaves
        /// the mask keeps its route point), resampled to about TrailRules.PointStepM, widths from the mask's cross-section, control
        /// nodes at both ends and about every ControlEveryM. Null when shorter than TrailRules.MinLengthM.</summary>
        public static TrailShape LineOf(MaskGrid g, List<float2> route)
        {
            if (route == null || route.Count < 2)
                return null;
            int m = route.Count;
            float2[] p = route.ToArray();
            for (int pass = 0; pass < 3; pass++)
            {
                var np = new float2[m];
                np[0] = p[0];
                np[m - 1] = p[m - 1];
                for (int k = 1; k < m - 1; k++)
                {
                    int a = math.max(0, k - 2), b = math.min(m - 1, k + 2);
                    float2 sum = 0f;
                    for (int j = a; j <= b; j++)
                        sum += p[j];
                    float2 c = sum / (b - a + 1);
                    np[k] = g.InLargest(g.CellI(c.x), g.CellJ(c.y)) ? c : p[k];
                }
                p = np;
            }
            float[] arc = TrailRules.Arc(p);
            float total = arc[m - 1];
            if (!(total >= TrailRules.MinLengthM))
                return null;
            int pc = math.clamp((int)math.ceil(total / TrailRules.PointStepM) + 1, 2, TrailRules.MaxPoints);
            var shape = new TrailShape(pc);
            int controlEvery = math.max(1, (int)math.round(TrailRules.ControlEveryM / (total / (pc - 1))));
            for (int k = 0; k < pc; k++)
            {
                float2 q = TrailRules.PointAt(p, arc, math.min(total, k * total / (pc - 1)));
                shape.Pos[k] = q;
                int k0 = math.max(0, k - 1), k1 = math.min(pc - 1, k + 1);
                float2 dir = k1 > k0 ? TrailRules.PointAt(p, arc, math.min(total, k1 * total / (pc - 1))) -
                                       TrailRules.PointAt(p, arc, k0 * total / (pc - 1)) : new float2(0f, 1f);
                shape.Width[k] = CrossSection(g, q, dir);
                shape.Flags[k] = k == 0 || k == pc - 1 || k % controlEvery == 0 ? TrailRules.PointControl : 0;
            }
            return shape;
        }

        /// <summary>The mask's width (m) across <paramref name="dir"/> through <paramref name="p"/>: inside cells walked both ways in
        /// half-cell steps, clamped to the trail width range.</summary>
        public static float CrossSection(MaskGrid g, float2 p, float2 dir)
        {
            float len = math.length(dir);
            float2 n = len > 1e-5f ? new float2(-dir.y, dir.x) / len : new float2(1f, 0f);
            float step = g.CellM * 0.5f, reach = TrailRules.MaxWidthM;
            float w = 0f;
            for (int side = -1; side <= 1; side += 2)
            {
                float d = 0f;
                while (d < reach)
                {
                    float2 q = p + n * (side * (d + step));
                    if (!g.InLargest(g.CellI(q.x), g.CellJ(q.y)))
                        break;
                    d += step;
                }
                w += d;
            }
            return math.clamp(w, TrailRules.MinWidthM, TrailRules.MaxWidthM);
        }

        // ---- snow sampling

        /// <summary>Plan sample points over the bowl every <paramref name="spacingM"/> (cell centers on that pitch), each with its coverage
        /// share as the weight (inside cells only). The snow measure samples the vanilla grid at these.</summary>
        public static List<float3> SamplePoints(CoverageMask mask, float spacingM)
        {
            var list = new List<float3>();
            if (mask == null || !mask.Bounds(out int x0, out int z0, out int x1, out int z1))
                return list;
            int every = math.max(1, (int)math.round(spacingM / mask.CellM));
            int sx = FloorDiv(x0, every) * every, sz = FloorDiv(z0, every) * every;
            for (int cz = sz; cz <= z1; cz += every)
            {
                for (int cx = sx; cx <= x1; cx += every)
                {
                    byte v = mask.Get(cx, cz);
                    if (v < InsideValue)
                        continue;
                    float2 c = mask.CenterOf(cx, cz);
                    list.Add(new float3(c.x, c.y, v / 255f));
                }
            }
            return list;
        }

        private static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);

        /// <summary>The bowl's skiable share: the coverage-weighted share of the samples whose measured depth (m) reaches
        /// <paramref name="barM"/>, and their weighted mean depth. A NaN depth is a sample without a measure (off the map) and counts
        /// nowhere. NaN share and depth when no sample was measured (the caller falls back to the estimate).</summary>
        public static float SnowShare(IReadOnlyList<float3> samples, float[] depthM, float barM, out float meanDepthM)
        {
            double w = 0.0, ok = 0.0, depth = 0.0;
            int n = samples == null || depthM == null ? 0 : math.min(samples.Count, depthM.Length);
            for (int i = 0; i < n; i++)
            {
                float d = depthM[i], wi = samples[i].z;
                if (float.IsNaN(d) || !(wi > 0f))
                    continue;
                w += wi;
                depth += wi * d;
                if (d >= barM)
                    ok += wi;
            }
            if (!(w > 0.0))
            {
                meanDepthM = float.NaN;
                return float.NaN;
            }
            meanDepthM = (float)(depth / w);
            return (float)(ok / w);
        }

        // ---- the drape (the look's mesh data; never saved)

        /// <summary>The draped look's mesh data over the mask: one vertex per cell corner of every cell with coverage (plan m, the caller
        /// sets the height), its alpha the mean coverage of the up to four cells around it (0..1), and two triangles per covered cell.
        /// Cells on a coarser <paramref name="every"/> pitch for big bowls. The renderer that consumes it lives with the trail ribbon
        /// (T3's material); see the T4 report.</summary>
        public static void Drape(CoverageMask mask, int every, List<float2> vertices, List<float> alpha, List<int> triangles)
        {
            vertices.Clear();
            alpha.Clear();
            triangles.Clear();
            if (mask == null || !mask.Bounds(out int x0, out int z0, out int x1, out int z1))
                return;
            every = math.max(1, every);
            int sx = FloorDiv(x0, every), sz = FloorDiv(z0, every), ex = FloorDiv(x1, every), ez = FloorDiv(z1, every);
            int w = ex - sx + 2, hgt = ez - sz + 2;
            var index = new int[w * hgt];
            for (int k = 0; k < index.Length; k++)
                index[k] = -1;
            int Vertex(int vi, int vj)
            {
                int k = vj * w + vi;
                if (index[k] >= 0)
                    return index[k];
                int gx = (sx + vi) * every, gz = (sz + vj) * every;
                float a = (mask.Get(gx, gz) + mask.Get(gx - every, gz) + mask.Get(gx, gz - every) + mask.Get(gx - every, gz - every)) / (4f * 255f);
                index[k] = vertices.Count;
                vertices.Add(new float2(gx * mask.CellM, gz * mask.CellM));
                alpha.Add(a);
                return index[k];
            }
            for (int j = 0; j < hgt - 1; j++)
            {
                for (int i = 0; i < w - 1; i++)
                {
                    if (mask.Get((sx + i) * every, (sz + j) * every) == 0)
                        continue;
                    int a = Vertex(i, j), b = Vertex(i + 1, j), d = Vertex(i + 1, j + 1), e = Vertex(i, j + 1);
                    triangles.Add(a); triangles.Add(e); triangles.Add(d);
                    triangles.Add(a); triangles.Add(d); triangles.Add(b);
                }
            }
        }

        // ---- rows (the save side)

        /// <summary>The mask as saved rows: sorted by (row, chunk), all-zero chunks dropped.</summary>
        public static MaskRow[] ToRows(CoverageMask mask)
        {
            if (mask == null)
                return Array.Empty<MaskRow>();
            var keys = new List<int>();
            foreach (KeyValuePair<int, byte[]> kv in mask.Chunks)
            {
                bool any = false;
                for (int i = 0; i < CoverageMask.ChunkCells && !any; i++)
                    any = kv.Value[i] != 0;
                if (any)
                    keys.Add(kv.Key);
            }
            keys.Sort((a, b) =>
            {
                int ra = CoverageMask.RowOf(a), rb = CoverageMask.RowOf(b);
                return ra != rb ? ra.CompareTo(rb) : CoverageMask.ChunkOf(a).CompareTo(CoverageMask.ChunkOf(b));
            });
            var rows = new MaskRow[keys.Count];
            var lookup = new Dictionary<int, byte[]>();
            foreach (KeyValuePair<int, byte[]> kv in mask.Chunks)
                lookup[kv.Key] = kv.Value;
            for (int r = 0; r < keys.Count; r++)
            {
                byte[] c = lookup[keys[r]];
                var row = new MaskRow { Key = keys[r] };
                for (int j = 0; j < 8; j++)
                {
                    ulong word = 0;
                    for (int b = 7; b >= 0; b--)
                        word = (word << 8) | c[8 * j + b];
                    row.SetWord(j, unchecked((long)word));
                }
                rows[r] = row;
            }
            return rows;
        }

        /// <summary>The mask of saved rows (any order). A duplicate key: the later row wins and counts in <paramref name="duplicates"/>.</summary>
        public static CoverageMask FromRows(IReadOnlyList<MaskRow> rows, int stepCm, out int duplicates)
        {
            var mask = new CoverageMask(stepCm);
            duplicates = 0;
            if (rows == null)
                return mask;
            var seen = new HashSet<int>();
            foreach (MaskRow row in rows)
            {
                if (!seen.Add(row.Key))
                    duplicates++;
                int r = CoverageMask.RowOf(row.Key), baseX = CoverageMask.ChunkOf(row.Key) * CoverageMask.ChunkCells;
                for (int j = 0; j < 8; j++)
                {
                    ulong word = unchecked((ulong)row.Word(j));
                    for (int b = 0; b < 8; b++)
                    {
                        byte v = (byte)(word >> (8 * b));
                        int cx = baseX + 8 * j + b;
                        if (v != 0 || mask.Get(cx, r) != 0)
                            mask.Set(cx, r, v);
                    }
                }
            }
            mask.Compact();
            return mask;
        }

        /// <summary>A checksum of the mask's content (FNV-1a over the sorted rows): equal masks give equal sums.</summary>
        public static ulong Checksum(CoverageMask mask)
        {
            ulong hsh = 14695981039346656037UL;
            foreach (MaskRow row in ToRows(mask))
            {
                hsh = Mix(hsh, unchecked((ulong)row.Key));
                for (int j = 0; j < 8; j++)
                    hsh = Mix(hsh, unchecked((ulong)row.Word(j)));
            }
            return hsh;
        }

        private static ulong Mix(ulong h, ulong v)
        {
            for (int b = 0; b < 8; b++)
            {
                h ^= (v >> (8 * b)) & 0xFF;
                h *= 1099511628211UL;
            }
            return h;
        }

        /// <summary>Saved bytes of a mask: 69 per row (SkiCoverageRow v1) plus the buffer's 4-byte length.</summary>
        public static int SavedBytes(int rows) => 4 + rows * 69;

        // ---- a tiny binary heap (net48 has no PriorityQueue)

        private sealed class MinHeap
        {
            private float[] m_Key;
            private int[] m_Val;
            public int Count { get; private set; }

            public MinHeap(int capacity)
            {
                m_Key = new float[capacity];
                m_Val = new int[capacity];
            }

            public void Push(float key, int val)
            {
                if (Count == m_Key.Length)
                {
                    Array.Resize(ref m_Key, Count * 2);
                    Array.Resize(ref m_Val, Count * 2);
                }
                int i = Count++;
                while (i > 0)
                {
                    int p = (i - 1) >> 1;
                    if (m_Key[p] <= key)
                        break;
                    m_Key[i] = m_Key[p];
                    m_Val[i] = m_Val[p];
                    i = p;
                }
                m_Key[i] = key;
                m_Val[i] = val;
            }

            public void Pop(out float key, out int val)
            {
                key = m_Key[0];
                val = m_Val[0];
                float lk = m_Key[--Count];
                int lv = m_Val[Count];
                int i = 0;
                while (true)
                {
                    int c = 2 * i + 1;
                    if (c >= Count)
                        break;
                    if (c + 1 < Count && m_Key[c + 1] < m_Key[c])
                        c++;
                    if (m_Key[c] >= lk)
                        break;
                    m_Key[i] = m_Key[c];
                    m_Val[i] = m_Val[c];
                    i = c;
                }
                if (Count > 0)
                {
                    m_Key[i] = lk;
                    m_Val[i] = lv;
                }
            }
        }
    }
}
