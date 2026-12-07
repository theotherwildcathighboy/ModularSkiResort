// The trail ribbon's layout and textures (1.1, PLAN-1.1 T3, the T1 S3 fix list). Pure: no Unity engine types beyond Unity.Mathematics,
// so tests/TrailBatch lays ribbons and writes the texture previews headless (TB-R*). TrailRibbonSystem samples the terrain under the
// plan (a Burst job) and turns it into a mesh with one submesh per surface.
//
// Geometry: rows every RowStepM of arc along the spine, columns evenly across the full width at most MaxColumnSpacingM apart. Each vertex
// is lifted over the terrain along its normal: EdgeLiftM at the drawn outline and outside it, up to BaseLiftM plus a depth term (plus the
// trail's OverlapBias) in the middle, the taper over FeatherM inside the outline's wall and thin-snow terms and EndTaperM inside the
// ends, and down to EdgeLiftM near a keep-clear point (a lift station, a gun or mast base: no buried pedestal, no bright sliver at the
// station; r17: not 0, which flickered against the ground). The terrain normal is the vertex normal (no faceting on banks).
// Cells: each quad between two rows and two columns gets one surface from the segment under it: Groomed (corduroy), Packed (worn or
// never groomed), Icy (or T354e's Debris). Opaque surfaces only: no sorting, no transparency overdraw, no alpha fringe (T1 S3 found the
// transparent ribbon's edge fringe and its cost).
// Outline (1.1 r17, test slot 11: "the trail snow edge is a saw-tooth of squares"): the old feather dropped whole 2 x 2.5 m cells by a
// hash, and patchy snow and keep-clear circles dropped whole cells too, so every edge was a staircase. Now one smooth field per vertex,
// in meters, positive where snow draws: the minimum of the wall (the distance inside the wall less a wobbling inset of WallInsetMinM to
// WallInsetMaxM, two octaves of 1-D value noise along the spine), the ends (the same across), the snow (thin snow: a 2-D value noise
// against the cover by depth, so patches are smooth blobs and a bare stretch ends on a wavy line) and the keep-clear circles (distance
// less the radius); wall, end and keep-clear meet through a smooth minimum (CornerRoundM), so corners are round. Each cell's two
// triangles are clipped at the field's zero (marching triangles: exact for the linear field on a triangle, no saddle case), so the
// drawn outline is a polyline with a point on every grid edge it crosses (about every 1-2 m), never a step. Every outline segment folds
// down SkirtDepthM under its lift (a skirt in the same surface, same normal), so the terrain never bites into the edge (T3 lifted the
// wall only 0.03 m; the slot 11 close-ups show slivers where the ground pokes through, unverified as the cause). Host gates: TB-R13.
// UVs: meters along and across the trail over TileM (two groomer passes), so the corduroy keeps its scale at any width and runs down the
// fall line (the spine is the fall line of a trail).
// Textures (procedural, RGBA32, linear): the corduroy albedo (snow albedo 0.88 with the vanilla snow's cool tint, a +-3 % stripe per
// groomer pass that reads at 250 m, groove bottoms a touch darker), its normal map (strong grooves every GroovePitchM across), the packed
// normal (low chopped bumps) and the icy albedo (gray-blue, never darker than 0.78).
// 1.1 T354e (T354-DESIGN 2.6, critique H4): a fifth look, Debris, for the stretch a slide buried (SkiTrailHazard's span along the spine,
// passed to Lay as <debris>). Opaque and procedural like the others. Geometry: the span's vertices lift DebrisLiftMinM..DebrisLiftMaxM
// (0.2-1.2 m) over the packed lift by a lumpy field (value noise + a hash per vertex, the lump part growing toward the downhill toe), the
// vertices of the span jittered a third of a cell so no lattice shows; each column has its own span ends (a tongue: the toe runs 1-3 rows
// further in the middle than at the walls, the head is ragged inward at the walls), a few cells are left empty. The lift ramps over
// DebrisRampRows rows at each column's ends and tapers at the walls and the ends as the snow does. The span ignores the bare-ground and
// thin-snow holes (a slide buries what lay there) but keeps the ragged walls and the keep-clear circles. Textures: jittered, rotated blocks of
// two sizes (a Worley-style field, not a lattice), dirt streaks along the fall line, albedo mean about 0.72. A trail without a slide lays
// exactly as before.

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>A laid ribbon: the plan positions and lifts per vertex, the UVs, one surface per cell and the clipped triangles. Vertices:
    /// the grid first (rows x cols, row-major), then the outline points (one per grid edge the outline crosses), then one skirt point
    /// under each outline point (same order).</summary>
    internal sealed class RibbonPlan
    {
        public int Rows, Cols;
        public float2[] Xz;
        public float[] Lift;
        public float2[] Uv;
        public float[] Field;          // per grid vertex: the outline field (m, positive draws)
        public byte[] Cell;            // (Rows - 1) x (Cols - 1): TrailRibbonRules.Surface*, or Hole (nothing of the cell draws)
        public byte[] Part;            // per cell: 0 nothing drawn, 1 clipped by the outline, 2 whole
        public int[][] Tri;            // per surface: triangles in the (a, e, b) winding (TrailRibbonRules.Triangles flips them)
        public float LengthM;
        public int Holes, Clipped;
        public int OutlineStart, OutlinePoints, SkirtStart;   // vertex ranges: outline [OutlineStart, +OutlinePoints), skirts after
        public int OutlineSegments, TopTriangles;
        public int[] Segments;         // outline segments as (from, to) vertex pairs, in the clipped polygon order (the (a, e, b) winding)

        public int GridVertices => Rows * Cols;
        public int CellIndex(int row, int col) => row * (Cols - 1) + col;
    }

    /// <summary>What the ribbon reads of one segment: depth, ice, groomed.</summary>
    internal struct RibbonSegment
    {
        public float DepthM;
        public bool Icy;
        public bool Groomed;
    }

    internal static class TrailRibbonRules
    {
        public const byte SurfaceGroomed = 0, SurfacePacked = 1, SurfaceIcy = 2, SurfaceDebris = 3, Hole = 255;
        public const int Surfaces = 4;

        // ---- tuning (made over the weekend, owner to review; the Fable critique and the phone verdict decide the look)
        public const float RowStepM = 2f;
        public const float MaxColumnSpacingM = 2.5f;
        public const int MinColumns = 5, MaxColumns = 41;
        public const int MaxRows = 8192;               // 16 km at 2 m: a guard
        public const float EdgeLiftM = 0.05f;          // at the drawn outline (r17: was 0.03 at the wall; the skirt hides the step)
        public const float BaseLiftM = 0.10f;          // the middle of a trail with no snow depth
        public const float DepthLiftPerM = 0.12f, MaxDepthLiftM = 0.15f;
        public const float FeatherM = 2.5f;            // the lift rises from EdgeLiftM over this inside the outline
        public const float EndTaperM = 6f;             // the lift tapers to EdgeLiftM over this at each end
        public const float KeepClearPadM = 2f;         // the lift falls to EdgeLiftM within the radius plus this; nothing draws inside the radius
        // ---- the outline (1.1 r17: smooth, wobbling, never a cell staircase)
        public const float WallInsetMinM = 0.15f, WallInsetMaxM = 1.35f;   // the drawn edge's distance inside the trail wall
        public const float WallWobbleLongM = 23f, WallWobbleShortM = 8.5f; // the inset's two noise wavelengths along the spine
        public const float WallWobbleShortShare = 0.3f;
        public const float EndInsetMinM = 0.2f, EndInsetMaxM = 1.2f, EndWobbleM = 9f;
        public const float InsetHalfShare = 0.4f;      // an inset never takes more than this share of the half width (narrow trails)
        public const float PatchCellM = 11f;           // the thin-snow noise lattice: patches about 6-15 m across (the 2-2.5 m grid draws them round)
        public const float PatchScaleM = 7f;           // the patch field in about meters (the lift taper reads it)
        public const int PatchQuantileSteps = 32;      // the patch noise is made uniform through this quantile table
        public const float SkirtDepthM = 0.35f;        // every outline segment folds down this far under its own lift
        public const float OverlapBiasM = 0.015f;      // up to this much more lift inside a trail, by its seed: two trails on one path do not z-fight
        public const float CornerRoundM = 3f;          // where a wall meets an end the outline rounds over about this
        private const float FarM = 1e6f, FieldSnapM = 1e-4f;
        public const float PatchyFullM = 0.30f;        // the 1.0.x keep bar: full cover from here
        public const float PatchyNoneM = 0.03f;        // nothing under this
        public const float GroomedWearMax = 400f;      // worn past this a groomed segment draws packed
        public const float TileM = 11.2f;              // two groomer passes of 5.6 m
        public const float GroovePitchM = 0.35f;
        public const float SnowAlbedo = 0.88f;
        public const float DebrisAlbedoMean = 0.72f;   // T354e (design 0.80, critique H4: dirt)
        public const float DebrisLiftMinM = 0.2f, DebrisLiftMaxM = 1.2f;   // T354e: over the packed lift, a lumpy field
        public const int DebrisRampRows = 2;           // T354e: rows at each end of a column's span that ramp the lift (2 m a row)
        public const float DebrisTongueRows = 3f;      // T354e: the toe runs up to this many rows further in the middle of the trail
        public const float DebrisGapShare = 0.04f;     // T354e: a share of span cells left empty
        public const int DebrisBlocksLarge = 5, DebrisBlocksSmall = 13;   // T354e: block cells per tile (2.2 m and 0.86 m across)

        /// <summary>The column count for a trail whose widest point is <paramref name="maxWidthM"/>.</summary>
        public static int Columns(float maxWidthM) =>
            math.clamp((int)math.ceil(math.max(0f, maxWidthM) / MaxColumnSpacingM) + 1, MinColumns, MaxColumns);

        /// <summary>Lays the ribbon on <paramref name="s"/>. <paramref name="segment"/> gives the segment state at an arc length (m);
        /// <paramref name="keepClear"/>: points (x, z) and radii (w) the ribbon stays off. Deterministic for a seed (the hash).</summary>
        public static RibbonPlan Lay(TrailShape s, Func<float, RibbonSegment> segment, float3[] keepClear, uint seed) =>
            Lay(s, segment, keepClear, seed, true, default(float2));

        /// <summary>Lay with a slide's debris span (1.1 T354e): <paramref name="debris"/> = (from, to) in m along the spine; to at or under
        /// from = none.</summary>
        public static RibbonPlan Lay(TrailShape s, Func<float, RibbonSegment> segment, float3[] keepClear, uint seed, float2 debris) =>
            Lay(s, segment, keepClear, seed, true, debris);

        public static RibbonPlan Lay(TrailShape s, Func<float, RibbonSegment> segment, float3[] keepClear, uint seed, bool prefilter) =>
            Lay(s, segment, keepClear, seed, prefilter, default(float2));

        /// <summary>Lay with the keep-clear points tested per row only when they can reach it (<paramref name="prefilter"/>, the build) or
        /// against every vertex and cell (false: the reference the host compares with, TB-R9). Both give the same plan: a point farther from
        /// a row's center than the row's half width + RowStepM + its radius + KeepClearPadM touches no vertex or cell of that row. The
        /// critic's 117 ms build (1,222 m x 36 columns, 39 points: vertices x points) was the full test.</summary>
        public static RibbonPlan Lay(TrailShape s, Func<float, RibbonSegment> segment, float3[] keepClear, uint seed, bool prefilter, float2 debris)
        {
            var p = new RibbonPlan();
            if (s == null || s.Count < 2)
                return p;
            float[] arc = TrailRules.Arc(s.Pos);
            float len = arc[arc.Length - 1];
            if (!(len >= 4f))
                return p;
            float maxW = 0f;
            for (int i = 0; i < s.Count; i++)
                maxW = math.max(maxW, s.Width[i]);
            int rows = math.clamp((int)math.ceil(len / RowStepM) + 1, 2, MaxRows);
            int cols = Columns(maxW);
            p.Rows = rows;
            p.Cols = cols;
            p.LengthM = len;
            p.Xz = new float2[rows * cols];
            p.Lift = new float[rows * cols];
            p.Uv = new float2[rows * cols];
            p.Cell = new byte[(rows - 1) * (cols - 1)];
            var center = new float2[rows];
            var right = new float2[rows];
            var half = new float[rows];
            var at = new float[rows];
            var seg = new RibbonSegment[rows];
            var fwd = new float2[rows];
            for (int k = 0; k < rows; k++)
            {
                float d = len * k / (rows - 1);
                at[k] = d;
                int j = TrailRules.SegmentAt(arc, d);
                float span = math.max(1e-4f, arc[j + 1] - arc[j]);
                float f = math.saturate((d - arc[j]) / span);
                center[k] = math.lerp(s.Pos[j], s.Pos[j + 1], f);
                half[k] = 0.5f * math.lerp(s.Width[j], s.Width[j + 1], f);
                // the tangent over +-6 m (smooth through the 10 m points)
                float2 t = TrailRules.PointAt(s.Pos, arc, math.min(len, d + 6f)) - TrailRules.PointAt(s.Pos, arc, math.max(0f, d - 6f));
                float tl = math.length(t);
                t = tl > 1e-4f ? t / tl : new float2(0f, 1f);
                right[k] = new float2(t.y, -t.x);
                seg[k] = segment != null ? segment(d) : new RibbonSegment { DepthM = 1f, Groomed = true };
                fwd[k] = t;
            }
            // the debris span per column (a tongue: the toe runs further in the middle, the head is ragged inward at the walls)
            bool hasDebris = debris.y > debris.x;
            float[] spanFrom = null, spanTo = null;
            if (hasDebris)
            {
                spanFrom = new float[cols];
                spanTo = new float[cols];
                for (int c = 0; c < cols; c++)
                {
                    float tongue = 1f - math.abs(2f * c / (cols - 1) - 1f);
                    spanTo[c] = debris.y + tongue * (1f + (DebrisTongueRows - 1f) * Hash01((uint)c, 77u, seed ^ 0xD3B15u)) * RowStepM;
                    spanFrom[c] = debris.x + (1f - tongue) * (0.5f + 1.5f * Hash01((uint)c, 78u, seed ^ 0xD3B15u)) * RowStepM;
                }
            }
            // the keep-clear points that can reach each row (rows x points, not vertices x points); null = test them all
            int[] candStart = null, cand = null;
            if (prefilter && keepClear != null && keepClear.Length > 0)
                RowCandidates(keepClear, center, half, rows, out candStart, out cand);
            // vertices: position, lift, UV and the outline field
            var grid = rows * cols;
            var field = new float[grid];
            float bias = OverlapBias(seed);
            for (int k = 0; k < rows; k++)
            {
                float depthLift = math.min(MaxDepthLiftM, DepthLiftPerM * math.max(0f, seg[k].DepthM));
                float cover = Cover(seg[k].DepthM);
                float insetL = WallInset(at[k], 0, seed, half[k]), insetR = WallInset(at[k], 1, seed, half[k]);
                float endD = math.min(at[k], len - at[k]);
                int endSide = at[k] < 0.5f * len ? 0 : 1;
                int c0 = candStart != null ? candStart[k] : 0, c1 = candStart != null ? candStart[k + 1] : 0;
                for (int c = 0; c < cols; c++)
                {
                    float u = (float)c / (cols - 1);
                    float off = math.lerp(-half[k], half[k], u);
                    float2 q = center[k] + right[k] * off;
                    float fWall = half[k] - math.abs(off) - (off < 0f ? insetL : insetR);
                    float fEnd = endD - EndInset(off, endSide, seed, len);
                    bool inSpan = hasDebris && at[k] >= spanFrom[c] && at[k] <= spanTo[c];   // a slide buries thin snow and bare ground
                    float fSnow = inSpan || cover >= 1f ? FarM : (cover - math.max(1e-3f, PatchNoise(at[k], off, seed))) * PatchScaleM;
                    float wallT = math.saturate(math.min(fWall, fSnow) / FeatherM);
                    float endT = math.saturate(fEnd / EndTaperM);
                    float keep = candStart != null ? KeepFactor(q, keepClear, cand, c0, c1) : KeepFactor(q, keepClear);
                    float debrisLift = 0f;
                    if (hasDebris)
                    {
                        // the column's span weight (the mean of the in-span flags over +-DebrisRampRows rows: a ramp at each end)
                        int n = 0, on = 0;
                        for (int j = math.max(0, k - DebrisRampRows); j <= math.min(rows - 1, k + DebrisRampRows); j++)
                        {
                            n++;
                            if (at[j] >= spanFrom[c] && at[j] <= spanTo[c])
                                on++;
                        }
                        float w = (float)on / n;
                        if (w > 0f)
                        {
                            float tToe = math.saturate((at[k] - spanFrom[c]) / math.max(1f, spanTo[c] - spanFrom[c]));
                            float lump = math.saturate((0.6f * ValueNoise(k * 0.5f, c * 0.8f, seed ^ 0xB10Cu) + 0.4f * Hash01((uint)k, (uint)c, seed ^ 0xA7u) - 0.5f) * 1.8f + 0.5f);
                            debrisLift = w * (DebrisLiftMinM + (DebrisLiftMaxM - DebrisLiftMinM) * lump * (0.45f + 0.55f * tToe));
                            if (c > 0 && c < cols - 1)
                            {   // jitter the vertex (a third of a cell), so the span is no lattice
                                float colStep = 2f * half[k] / (cols - 1);
                                q += right[k] * ((Hash01((uint)k, (uint)c, seed ^ 0x3Bu) - 0.5f) * 0.66f * colStep * w) +
                                     fwd[k] * ((Hash01((uint)k, (uint)c, seed ^ 0x3Cu) - 0.5f) * 0.66f * RowStepM * w);
                            }
                        }
                    }
                    // the keep-clear term on the final (jittered) position, so a circle stays round inside a slide too
                    float fKeep = candStart != null ? KeepDistance(q, keepClear, cand, c0, c1) : KeepDistance(q, keepClear);
                    float fv = SmoothMin(SmoothMin(fWall, fEnd, CornerRoundM), fKeep, CornerRoundM);
                    fv = math.min(fv, fSnow);
                    field[k * cols + c] = math.abs(fv) < FieldSnapM ? -FieldSnapM : fv;   // a vertex on the zero would make a 0-area triangle
                    float lift = EdgeLiftM + (BaseLiftM + bias + depthLift + debrisLift - EdgeLiftM) * Smooth(wallT) * Smooth(endT);
                    int vi = k * cols + c;
                    p.Xz[vi] = q;
                    p.Lift[vi] = EdgeLiftM + (lift - EdgeLiftM) * keep;
                    p.Uv[vi] = new float2(off / TileM, at[k] / TileM);
                }
            }
            // cells: a surface each, then both triangles clipped at the field's zero
            var o = new Outline(p.Xz, p.Lift, p.Uv, field, grid);
            p.Part = new byte[p.Cell.Length];
            for (int k = 0; k < rows - 1; k++)
            {
                bool thinFirst = seg[k].DepthM <= seg[k + 1].DepthM;
                RibbonSegment sg = thinFirst ? seg[k] : seg[k + 1];   // the thinner row decides
                RibbonSegment other = thinFirst ? seg[k + 1] : seg[k];
                for (int c = 0; c < cols - 1; c++)
                {
                    int ci = p.CellIndex(k, c);
                    bool buried = false;   // T354e: a slide buried this cell (it keeps its wall and the keep-clear)
                    if (hasDebris)
                    {
                        int inn = 0;
                        for (int dc = 0; dc <= 1; dc++)
                            for (int dk = 0; dk <= 1; dk++)
                                if (at[k + dk] >= spanFrom[c + dc] && at[k + dk] <= spanTo[c + dc])
                                    inn++;
                        buried = inn >= 2;
                    }
                    byte surface = buried ? SurfaceDebris : SurfaceOf(sg);
                    if (surface == Hole)
                        surface = SurfaceOf(other);   // a cell between a bare and a covered row: the field draws its wavy line
                    if (buried && Hash01((uint)k, (uint)c, seed ^ 0x5EEDu) < DebrisGapShare)
                        surface = Hole;               // the debris gaps stay whole cells (the debris vertices are jittered, no lattice shows)
                    int part = 0;
                    if (surface != Hole)
                    {
                        int a = k * cols + c, b = a + 1, e = a + cols, f = e + 1;
                        int t1 = o.Clip(a, e, b, surface), t2 = o.Clip(b, e, f, surface);
                        part = t1 == 2 && t2 == 2 ? 2 : t1 + t2 > 0 ? 1 : 0;
                    }
                    p.Part[ci] = (byte)part;
                    p.Cell[ci] = part == 0 ? Hole : surface;
                    if (part == 0)
                        p.Holes++;
                    else if (part == 1)
                        p.Clipped++;
                }
            }
            o.Finish(p);
            p.Field = field;
            return p;
        }

        /// <summary>The outline mesher: clips a triangle at the field's zero, one shared point per crossed grid edge, and folds every
        /// outline segment down into a skirt (Finish).</summary>
        private sealed class Outline
        {
            private readonly float2[] m_Xz, m_Uv;
            private readonly float[] m_Lift, m_F;
            private readonly int m_Grid;
            private readonly List<float2> m_EXz = new List<float2>(), m_EUv = new List<float2>();
            private readonly List<float> m_ELift = new List<float>();
            private readonly Dictionary<long, int> m_OnEdge = new Dictionary<long, int>();
            private readonly List<int>[] m_Tris = new List<int>[Surfaces];
            private readonly List<int> m_Segments = new List<int>();   // (from, to, surface) in the polygon's order

            public Outline(float2[] xz, float[] lift, float2[] uv, float[] f, int grid)
            {
                m_Xz = xz; m_Lift = lift; m_Uv = uv; m_F = f; m_Grid = grid;
                for (int s = 0; s < Surfaces; s++)
                    m_Tris[s] = new List<int>();
            }

            /// <summary>The outline point on grid edge (i, j) (one in, one out), made once: the field's zero along the edge.</summary>
            private int Cross(int i, int j)
            {
                int lo = math.min(i, j), hi = math.max(i, j);
                long key = (long)lo * m_Grid + hi;
                if (m_OnEdge.TryGetValue(key, out int v))
                    return v;
                float t = m_F[lo] / (m_F[lo] - m_F[hi]);
                v = m_Grid + m_EXz.Count;
                m_EXz.Add(math.lerp(m_Xz[lo], m_Xz[hi], t));
                m_ELift.Add(math.lerp(m_Lift[lo], m_Lift[hi], t));
                m_EUv.Add(math.lerp(m_Uv[lo], m_Uv[hi], t));
                m_OnEdge[key] = v;
                return v;
            }

            /// <summary>Clips triangle (i0, i1, i2) at the field's zero into surface <paramref name="s"/> (the winding kept). 0 = nothing
            /// drawn, 1 = clipped, 2 = whole.</summary>
            public int Clip(int i0, int i1, int i2, int s)
            {
                bool in0 = m_F[i0] >= 0f, in1 = m_F[i1] >= 0f, in2 = m_F[i2] >= 0f;
                int n = (in0 ? 1 : 0) + (in1 ? 1 : 0) + (in2 ? 1 : 0);
                List<int> t = m_Tris[s];
                if (n == 3)
                {
                    t.Add(i0); t.Add(i1); t.Add(i2);
                    return 2;
                }
                if (n == 0)
                    return 0;
                if (n == 1)
                {
                    if (in1) Rotate(ref i0, ref i1, ref i2);
                    else if (in2) { Rotate(ref i0, ref i1, ref i2); Rotate(ref i0, ref i1, ref i2); }
                    int ab = Cross(i0, i1), ca = Cross(i2, i0);   // polygon (A, AB, CA)
                    t.Add(i0); t.Add(ab); t.Add(ca);
                    m_Segments.Add(ab); m_Segments.Add(ca); m_Segments.Add(s);
                }
                else
                {
                    if (!in0) Rotate(ref i0, ref i1, ref i2);
                    else if (!in1) { Rotate(ref i0, ref i1, ref i2); Rotate(ref i0, ref i1, ref i2); }
                    int bc = Cross(i1, i2), ca = Cross(i2, i0);   // polygon (A, B, BC, CA)
                    t.Add(i0); t.Add(i1); t.Add(bc);
                    t.Add(i0); t.Add(bc); t.Add(ca);
                    m_Segments.Add(bc); m_Segments.Add(ca); m_Segments.Add(s);
                }
                return 1;
            }

            private static void Rotate(ref int a, ref int b, ref int c)
            {
                int x = a;
                a = b; b = c; c = x;
            }

            /// <summary>The vertex arrays (grid, outline points, skirt points) and the triangle lists into the plan. A skirt quad shares
            /// its outline segment walked the other way, so it keeps the top face's winding and faces outward.</summary>
            public void Finish(RibbonPlan p)
            {
                int e = m_EXz.Count, total = m_Grid + 2 * e;
                var xz = new float2[total];
                var lift = new float[total];
                var uv = new float2[total];
                Array.Copy(m_Xz, xz, m_Grid);
                Array.Copy(m_Lift, lift, m_Grid);
                Array.Copy(m_Uv, uv, m_Grid);
                for (int i = 0; i < e; i++)
                {
                    xz[m_Grid + i] = xz[m_Grid + e + i] = m_EXz[i];
                    uv[m_Grid + i] = uv[m_Grid + e + i] = m_EUv[i];
                    lift[m_Grid + i] = m_ELift[i];
                    lift[m_Grid + e + i] = m_ELift[i] - SkirtDepthM;
                }
                p.TopTriangles = 0;
                for (int s = 0; s < Surfaces; s++)
                    p.TopTriangles += m_Tris[s].Count / 3;
                for (int i = 0; i < m_Segments.Count; i += 3)
                {
                    int a = m_Segments[i], b = m_Segments[i + 1];
                    int a2 = a + e, b2 = b + e;
                    List<int> t = m_Tris[m_Segments[i + 2]];
                    t.Add(b); t.Add(a); t.Add(a2);
                    t.Add(b); t.Add(a2); t.Add(b2);
                }
                p.Xz = xz;
                p.Lift = lift;
                p.Uv = uv;
                p.Tri = new int[Surfaces][];
                for (int s = 0; s < Surfaces; s++)
                    p.Tri[s] = m_Tris[s].ToArray();
                p.OutlineStart = m_Grid;
                p.OutlinePoints = e;
                p.SkirtStart = m_Grid + e;
                p.OutlineSegments = m_Segments.Count / 3;
                p.Segments = new int[2 * p.OutlineSegments];
                for (int i = 0; i < p.OutlineSegments; i++)
                {
                    p.Segments[2 * i] = m_Segments[3 * i];
                    p.Segments[2 * i + 1] = m_Segments[3 * i + 1];
                }
            }
        }

        /// <summary>The extra interior lift of the trail with this seed (0..OverlapBiasM): where two trails share a path, the one with the
        /// larger bias draws on top instead of both flickering at the same height. The outline keeps EdgeLiftM.</summary>
        public static float OverlapBias(uint seed) => OverlapBiasM * Hash01(seed, 0x0B1Au, 0x5EEDu);

        /// <summary>A smooth minimum (polynomial, blend width <paramref name="k"/>): equal to min(a, b) once they differ by k or more,
        /// lower where they meet, so the outline rounds the corner where a wall meets an end.</summary>
        public static float SmoothMin(float a, float b, float k)
        {
            float h = math.max(k - math.abs(a - b), 0f) / k;
            return math.min(a, b) - h * h * k * 0.25f;
        }

        /// <summary>The snow cover a depth draws (0..1): none under BareDepthM, then the 1.0.x patchy band up to full at PatchyFullM.</summary>
        public static float Cover(float depthM) =>
            !(depthM >= TrailSnowRules.BareDepthM) ? 0f : math.saturate((depthM - PatchyNoneM) / (PatchyFullM - PatchyNoneM));

        /// <summary>The drawn edge's distance inside wall <paramref name="side"/> (0 left, 1 right) at arc length <paramref name="atM"/>:
        /// WallInsetMinM..WallInsetMaxM by two octaves of smooth 1-D noise (stable for a seed), at most InsetHalfShare of the half width.</summary>
        public static float WallInset(float atM, int side, uint seed, float halfM)
        {
            uint s = seed ^ (side == 0 ? 0x1F3Du : 0x7A51u);
            float t = (1f - WallWobbleShortShare) * Noise1(atM / WallWobbleLongM, s) + WallWobbleShortShare * Noise1(atM / WallWobbleShortM, s ^ 0x2C9u);
            return math.min(math.lerp(WallInsetMinM, WallInsetMaxM, t), InsetHalfShare * math.max(0f, halfM));
        }

        /// <summary>The drawn end's distance inside end <paramref name="end"/> (0 start, 1 end) at offset <paramref name="offM"/> across:
        /// EndInsetMinM..EndInsetMaxM by smooth 1-D noise, at most a fifth of the length.</summary>
        public static float EndInset(float offM, int end, uint seed, float lenM) =>
            math.min(math.lerp(EndInsetMinM, EndInsetMaxM, Noise1(offM / EndWobbleM, seed ^ (end == 0 ? 0xE11Du : 0xE22Du))), 0.2f * math.max(0f, lenM));

        /// <summary>Smooth 1-D value noise 0..1 (Smooth between lattice values), stable for a seed.</summary>
        public static float Noise1(float x, uint seed)
        {
            float fx = math.floor(x);
            uint ix = (uint)(int)fx;
            return math.lerp(Hash01(ix, 0x51u, seed), Hash01(ix + 1u, 0x51u, seed), Smooth(x - fx));
        }

        private static float PatchRaw(float atM, float offM, uint seed) =>
            0.8f * ValueNoise(atM / PatchCellM, offM / PatchCellM, seed ^ 0x9E37u) +
            0.2f * ValueNoise(atM / (0.6f * PatchCellM), offM / (0.6f * PatchCellM), seed ^ 0x51EDu);

        private static readonly float[] s_PatchQuantiles = PatchQuantiles();

        /// <summary>The quantiles of PatchRaw (a fixed sample), so PatchNoise is close to uniform: a cover of x draws about x of the area.</summary>
        private static float[] PatchQuantiles()
        {
            const int n = 96;
            var v = new float[n * n];
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                    v[j * n + i] = PatchRaw(i * 2.31f + 0.13f, j * 1.87f + 0.29f, 0xC0FFEEu);
            Array.Sort(v);
            var q = new float[PatchQuantileSteps + 1];
            for (int m = 0; m <= PatchQuantileSteps; m++)
                q[m] = v[(int)((long)m * (v.Length - 1) / PatchQuantileSteps)];
            return q;
        }

        /// <summary>The thin-snow noise at (arc, offset) in meters: smooth 2-D value noise made about uniform 0..1 (stable for a seed).
        /// A vertex shows snow where the cover is above it, so the ground shows through as smooth blobs.</summary>
        public static float PatchNoise(float atM, float offM, uint seed)
        {
            float v = PatchRaw(atM, offM, seed);
            float[] q = s_PatchQuantiles;
            if (v <= q[0])
                return 0f;
            if (v >= q[PatchQuantileSteps])
                return 1f;
            int lo = 0, hi = PatchQuantileSteps;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (q[mid] <= v) lo = mid;
                else hi = mid;
            }
            float span = q[hi] - q[lo];
            return (lo + (span > 1e-9f ? (v - q[lo]) / span : 0.5f)) / PatchQuantileSteps;
        }

        /// <summary>The surface a segment draws: Hole when bare, Icy, Groomed (a groomed segment not yet worn), else Packed.</summary>
        public static byte SurfaceOf(RibbonSegment s)
        {
            if (!(s.DepthM >= TrailSnowRules.BareDepthM))
                return Hole;
            if (s.Icy)
                return SurfaceIcy;
            return s.Groomed ? SurfaceGroomed : SurfacePacked;
        }

        /// <summary>The ribbon state of a model segment: depth, ice, groomed (a groomed or cat-track trail, groomed and not worn).</summary>
        public static RibbonSegment SegmentOf(TrailSnowModel m, int i)
        {
            if (m == null || i < 0 || i >= m.Count)
                return new RibbonSegment { DepthM = 1f, Groomed = true };
            return new RibbonSegment
            {
                DepthM = m.Depth(i),
                Icy = (m.Flags[i] & TrailSnowRules.SegIcy) != 0,
                Groomed = m.Features.Groomed && m.GroomFrame[i] != 0 && m.Wear[i] < GroomedWearMax,
            };
        }

        /// <summary>The segment under arc length <paramref name="atM"/> of a model (its 10 m segments).</summary>
        public static RibbonSegment SegmentAt(TrailSnowModel m, float atM)
        {
            if (m == null || m.Count == 0 || !(m.StepM > 0f))
                return new RibbonSegment { DepthM = 1f, Groomed = true };
            return SegmentOf(m, math.clamp((int)(atM / m.StepM), 0, m.Count - 1));
        }

        /// <summary>A copy of what the ribbon reads of each model segment (SegmentOf per segment), so a layout can run off the main thread
        /// while the model steps on. Null for no model (every lookup then reads full groomed snow, as SegmentAt does).</summary>
        public static RibbonSegment[] SegmentTable(TrailSnowModel m)
        {
            if (m == null || m.Count == 0 || !(m.StepM > 0f))
                return null;
            var t = new RibbonSegment[m.Count];
            for (int i = 0; i < m.Count; i++)
                t[i] = SegmentOf(m, i);
            return t;
        }

        /// <summary>SegmentAt on a SegmentTable copy: the same answer as SegmentAt on the model it was taken from.</summary>
        public static RibbonSegment SegmentAt(RibbonSegment[] table, float stepM, float atM)
        {
            if (table == null || table.Length == 0 || !(stepM > 0f))
                return new RibbonSegment { DepthM = 1f, Groomed = true };
            return table[math.clamp((int)(atM / stepM), 0, table.Length - 1)];
        }

        private static float KeepFactor(float2 q, float3[] keep)
        {
            if (keep == null)
                return 1f;
            float f = 1f;
            for (int i = 0; i < keep.Length; i++)
            {
                float d = math.distance(q, keep[i].xy);
                f = math.min(f, math.saturate((d - keep[i].z) / KeepClearPadM));
            }
            return f;
        }

        /// <summary>The keep-clear term of the outline field: the distance to the nearest circle's rim (negative inside), FarM for none.</summary>
        private static float KeepDistance(float2 q, float3[] keep)
        {
            float f = FarM;
            if (keep == null)
                return f;
            for (int i = 0; i < keep.Length; i++)
                f = math.min(f, math.distance(q, keep[i].xy) - keep[i].z);
            return f;
        }

        /// <summary>Per row k, the keep-clear points that can touch a vertex of row k or a cell between rows k and k + 1:
        /// cand[candStart[k] .. candStart[k + 1]). A vertex lies within half[k] of its row's center and a cell center within the row step
        /// plus the wider half of its two rows, so a point farther than that plus its radius and KeepClearPadM (+ 0.5 m of float slack)
        /// gives a keep factor of 1 and no hole there.</summary>
        private static void RowCandidates(float3[] keep, float2[] center, float[] half, int rows, out int[] candStart, out int[] cand)
        {
            candStart = new int[rows + 1];
            var list = new List<int>();
            for (int k = 0; k < rows; k++)
            {
                candStart[k] = list.Count;
                int kn = math.min(k + 1, rows - 1);
                float step = math.distance(center[k], center[kn]);
                float reach = math.max(half[k], half[kn]) + step + KeepClearPadM + 0.5f + CornerRoundM;   // r17: + the smooth minimum's blend
                for (int i = 0; i < keep.Length; i++)
                {
                    float r = reach + math.max(0f, keep[i].z);
                    if (math.distancesq(center[k], keep[i].xy) <= r * r)
                        list.Add(i);
                }
            }
            candStart[rows] = list.Count;
            cand = list.ToArray();
        }

        private static float KeepFactor(float2 q, float3[] keep, int[] cand, int from, int to)
        {
            float f = 1f;
            for (int j = from; j < to; j++)
            {
                float3 p = keep[cand[j]];
                float d = math.distance(q, p.xy);
                f = math.min(f, math.saturate((d - p.z) / KeepClearPadM));
            }
            return f;
        }

        /// <summary>KeepDistance over a row's candidates. A point that cannot reach the row is farther from every vertex of it than the
        /// wall term there (RowCandidates), so the field is the same bit for bit (TB-R9).</summary>
        private static float KeepDistance(float2 q, float3[] keep, int[] cand, int from, int to)
        {
            float f = FarM;
            for (int j = from; j < to; j++)
            {
                float3 p = keep[cand[j]];
                f = math.min(f, math.distance(q, p.xy) - p.z);
            }
            return f;
        }

        // ---- when the ribbon is built again (critic 2026-12-04 item 1)

        /// <summary>Plan points sampled for the terrain signature: along the spine every SignatureStepM, at the center and at
        /// +-SignatureAcross of the half width. A terraform under the trail moves at least one of them.</summary>
        public const float SignatureStepM = 8f;
        public static readonly float[] SignatureAcross = { -0.8f, -0.4f, 0f, 0.4f, 0.8f };
        /// <summary>Heights are compared in steps of this (m): under the edge lift, so a change the ribbon would show (sunk or floating)
        /// is a new signature, and a readback's float noise is not.</summary>
        public const float SignatureQuantumM = 0.05f;

        /// <summary>The signature points of a trail (appended to <paramref name="into"/>, plan x, z). Count = rows x 5.</summary>
        public static int SignaturePoints(TrailShape s, List<float2> into)
        {
            if (s == null || s.Count < 2)
                return 0;
            float[] arc = TrailRules.Arc(s.Pos);
            float len = arc[arc.Length - 1];
            if (!(len > 0f))
                return 0;
            int rows = math.clamp((int)math.ceil(len / SignatureStepM) + 1, 2, MaxRows);
            int before = into.Count;
            for (int k = 0; k < rows; k++)
            {
                float d = len * k / (rows - 1);
                int j = TrailRules.SegmentAt(arc, d);
                float span = math.max(1e-4f, arc[j + 1] - arc[j]);
                float f = math.saturate((d - arc[j]) / span);
                float2 c = math.lerp(s.Pos[j], s.Pos[j + 1], f);
                float h = 0.5f * math.lerp(s.Width[j], s.Width[j + 1], f);
                float2 t = s.Pos[j + 1] - s.Pos[j];
                float tl = math.length(t);
                t = tl > 1e-4f ? t / tl : new float2(0f, 1f);
                float2 right = new float2(t.y, -t.x);
                foreach (float a in SignatureAcross)
                    into.Add(c + right * (a * h));
            }
            return into.Count - before;
        }

        /// <summary>The terrain signature of <paramref name="count"/> sampled heights from <paramref name="from"/>: each height rounded to
        /// SignatureQuantumM, hashed in order. Equal heights give an equal signature; a step of a quantum or more at any point changes it
        /// (barring a hash collision).</summary>
        public static uint TerrainSignature(float[] heights, int from, int count)
        {
            uint h = 2166136261u;
            for (int i = 0; i < count; i++)
            {
                float y = heights[from + i];
                int q = math.isfinite(y) ? (int)math.round(y / SignatureQuantumM) : int.MinValue;
                h = (h ^ (uint)q) * 16777619u;
                h = (h ^ (h >> 15)) * 2246822519u;
            }
            return h == 0u ? 1u : h;
        }

        /// <summary>Depth steps of the look key: the patchy cover from BareDepthM to PatchyFullM, the lift's depth term in steps of
        /// LookLiftStepM.</summary>
        public const int LookCoverSteps = 5;
        public const float LookLiftStepM = 0.03f;

        /// <summary>A key of what the ribbon DRAWS from the model (critic item 1: the model's own LookKey moves at every 5 cm of depth on
        /// any segment, so a trail under running guns rebuilt every MinRebuildS): per segment its surface (bare, icy, groomed, packed, from
        /// SegmentOf), its patchy cover in LookCoverSteps and its depth lift in LookLiftStepM. Deeper than PatchyFullM + the lift cap the
        /// ribbon draws the same, so the key stops moving.</summary>
        public static int DrawKey(TrailSnowModel m)
        {
            if (m == null)
                return 0;
            unchecked
            {
                int h = 17 + m.Count;
                for (int i = 0; i < m.Count; i++)
                {
                    RibbonSegment s = SegmentOf(m, i);
                    int surface = SurfaceOf(s);
                    int cover = (int)math.round(math.saturate((s.DepthM - TrailSnowRules.BareDepthM) /
                                                              (PatchyFullM - TrailSnowRules.BareDepthM)) * LookCoverSteps);
                    int lift = (int)math.round(math.min(MaxDepthLiftM, DepthLiftPerM * math.max(0f, s.DepthM)) / LookLiftStepM);
                    h = h * 31 + (surface | (cover << 8) | (lift << 12));
                }
                return h;
            }
        }

        private static float Smooth(float t) => t * t * (3f - 2f * t);

        /// <summary>Smooth value noise 0..1 on an integer lattice (bilinear over Smooth), stable for a seed.</summary>
        public static float ValueNoise(float x, float y, uint seed)
        {
            float fx = math.floor(x), fy = math.floor(y);
            uint ix = (uint)(int)fx, iy = (uint)(int)fy;
            float tx = Smooth(x - fx), ty = Smooth(y - fy);
            float a = math.lerp(Hash01(ix, iy, seed), Hash01(ix + 1u, iy, seed), tx), b = math.lerp(Hash01(ix, iy + 1u, seed), Hash01(ix + 1u, iy + 1u, seed), tx);
            return math.lerp(a, b, ty);
        }

        public static float Hash01(uint x, uint y, uint seed)
        {
            uint h = x * 374761393u + y * 668265263u + seed * 2246822519u;
            h = (h ^ (h >> 13)) * 1274126177u;
            return (h ^ (h >> 16)) / 4294967295f;
        }

        /// <summary>The triangle lists per surface (copies of the plan's): the clipped cells, whose whole triangles are (a, e, b) and
        /// (b, e, f) with a = (row, col), b = (row, col + 1), e = (row + 1, col), f = (row + 1, col + 1), then the skirts.
        /// <paramref name="flip"/> reverses the winding (the caller picks it so the faces look up).</summary>
        public static int[][] Triangles(RibbonPlan p, bool flip)
        {
            var tris = new int[Surfaces][];
            for (int s = 0; s < Surfaces; s++)
            {
                int[] src = p.Tri != null ? p.Tri[s] : null;
                if (src == null)
                {
                    tris[s] = new int[0];
                    continue;
                }
                var t = (int[])src.Clone();
                if (flip)
                    for (int i = 0; i < t.Length; i += 3)
                    {
                        int x = t[i + 1];
                        t[i + 1] = t[i + 2];
                        t[i + 2] = x;
                    }
                tris[s] = t;
            }
            return tris;
        }

        /// <summary>Whether the (a, e, b) winding faces up for a ribbon whose columns run along <paramref name="right"/> and rows along
        /// <paramref name="forward"/> (plan vectors). Unity's front face is clockwise seen from the front: the face looks up when
        /// cross(e - a, b - a).y &gt; 0, i.e. cross(forward, right).y &gt; 0.</summary>
        public static bool UpWinding(float2 forward, float2 right)
        {
            float3 f = new float3(forward.x, 0f, forward.y), r = new float3(right.x, 0f, right.y);
            return math.cross(f, r).y > 0f;
        }

        // ---- textures (RGBA32, row-major from the bottom row, linear)

        /// <summary>The corduroy albedo: snow white with a cool tint; across (x) a +-3 % stripe per groomer pass (two passes per tile) and
        /// grooves every GroovePitchM a touch darker in the bottoms; along (y) faint low-frequency noise so the tile does not read.</summary>
        public static byte[] CorduroyAlbedo(int size)
        {
            var px = new byte[size * size * 4];
            float grooves = TileM / GroovePitchM;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size, v = (y + 0.5f) / size;
                    float pass = math.sin(u * 2f * math.PI * 2f) >= 0f ? 1.03f : 0.97f;   // two passes across the tile
                    float groove = 0.5f + 0.5f * math.sin(u * grooves * 2f * math.PI);
                    float g = 1f - 0.035f * (1f - groove);
                    float n = 1f + 0.01f * (math.sin(v * 2f * math.PI * 3f + u * 2f * math.PI) + math.sin(v * 2f * math.PI * 7f));   // whole cycles: tiles
                    float a = SnowAlbedo * pass * g * n;
                    Put(px, x, y, size, new float3(a * 0.985f, a * 0.995f, math.min(1f, a * 1.03f)), 1f);
                }
            return px;
        }

        /// <summary>The corduroy normal map (tangent space, x across, y along): grooves every GroovePitchM across, strong.</summary>
        public static byte[] CorduroyNormal(int size, float strength = 0.9f)
        {
            var px = new byte[size * size * 4];
            float grooves = TileM / GroovePitchM;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size;
                    float slope = math.cos(u * grooves * 2f * math.PI);
                    float3 n = math.normalize(new float3(-slope * strength, 0f, 1f));
                    PutNormal(px, x, y, size, n);
                }
            return px;
        }

        /// <summary>The packed (worn, ungroomed) normal: low chopped bumps, about 1.6 m across (7 per tile), no direction. Every term has a
        /// whole number of cycles per tile, so the tile wraps without a seam.</summary>
        public static byte[] PackedNormal(int size, float strength = 0.35f)
        {
            var px = new byte[size * size * 4];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size * 2f * math.PI, v = (y + 0.5f) / size * 2f * math.PI;
                    float dx = math.cos(7f * u) * math.sin(5f * v + 1.3f) + 0.5f * math.cos(16f * u + 7f * v);
                    float dy = math.sin(6f * u + 0.4f) * math.cos(7f * v) + 0.5f * math.cos(7f * u + 13f * v);
                    PutNormal(px, x, y, size, math.normalize(new float3(-dx * strength, -dy * strength, 1f)));
                }
            return px;
        }

        /// <summary>The packed albedo: snow, a little grayer than the corduroy (traffic), faint mottling.</summary>
        public static byte[] PackedAlbedo(int size)
        {
            var px = new byte[size * size * 4];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size, v = (y + 0.5f) / size;
                    float m = 1f + 0.02f * math.sin(u * 2f * math.PI * 5f + math.sin(v * 2f * math.PI * 3f) * 2f);
                    float a = SnowAlbedo * 0.97f * m;
                    Put(px, x, y, size, new float3(a * 0.99f, a, math.min(1f, a * 1.02f)), 1f);
                }
            return px;
        }

        /// <summary>The icy albedo: a gray-blue glaze, never darker than 0.78 (the band is never darker than the snow by much).</summary>
        public static byte[] IcyAlbedo(int size)
        {
            var px = new byte[size * size * 4];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size, v = (y + 0.5f) / size;
                    float s = 1f + 0.03f * math.sin(u * 2f * math.PI * 2f + v * 2f * math.PI * 9f);
                    Put(px, x, y, size, new float3(0.78f * s, 0.82f * s, 0.88f * s), 1f);
                }
            return px;
        }

        // ---- 1.1 T354e: debris textures

        /// <summary>The height of the debris block field at (u, v) in 0..1 (tile coordinates, wraps): two Worley-style fields of jittered,
        /// rotated, stretched blocks (DebrisBlocksLarge and DebrisBlocksSmall cells per tile, a block may be tiny or missing), the larger
        /// carrying 65 %. 0..1.</summary>
        public static float DebrisHeight(float u, float v) => 0.65f * Blocks(u, v, DebrisBlocksLarge, 11u) + 0.35f * Blocks(u, v, DebrisBlocksSmall, 29u);

        private static float Blocks(float u, float v, int n, uint seed)
        {
            float x = (u - math.floor(u)) * n, y = (v - math.floor(v)) * n;
            int cx = (int)math.floor(x), cy = (int)math.floor(y);
            float best = 0f;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int gx = cx + dx, gy = cy + dy;
                    uint ix = (uint)((gx % n + n) % n), iy = (uint)((gy % n + n) % n);
                    float hgt = Hash01(ix, iy, seed ^ 0x31u);
                    if (hgt < 0.12f)
                        continue;   // an empty cell
                    float px = gx + 0.15f + 0.7f * Hash01(ix, iy, seed), py = gy + 0.15f + 0.7f * Hash01(ix, iy, seed ^ 0x1234u);
                    float r = 0.45f + 0.5f * Hash01(ix, iy, seed ^ 0x77u);
                    float ang = 2f * math.PI * Hash01(ix, iy, seed ^ 0x99u);
                    float asp = 0.6f + 0.9f * Hash01(ix, iy, seed ^ 0x55u);
                    float ddx = x - px, ddy = y - py;
                    float ra = math.cos(ang) * ddx + math.sin(ang) * ddy, rb = -math.sin(ang) * ddx + math.cos(ang) * ddy;
                    float d = math.pow(math.pow(math.abs(ra / asp), 2.6f) + math.pow(math.abs(rb * asp), 2.6f), 1f / 2.6f) / r;
                    float t = math.saturate(1f - d);
                    best = math.max(best, (0.3f + 0.7f * hgt) * t * t * (3f - 2f * t));
                }
            return best;
        }

        private static float[] DebrisField(int size)
        {
            var f = new float[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    f[y * size + x] = DebrisHeight((x + 0.5f) / size, (y + 0.5f) / size);
            return f;
        }

        /// <summary>The debris albedo: snow gone dirty, mean about 0.72 (DebrisAlbedoMean). Dirt streaks run along the fall line (v), the low
        /// spots between blocks are dirtier, a block tint varies from cool gray to warm brown-gray; the darkest streaks reach about 0.5.</summary>
        public static byte[] DebrisAlbedo(int size)
        {
            float[] field = DebrisField(size);
            var px = new byte[size * size * 4];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size, v = (y + 0.5f) / size;
                    float hgt = math.saturate(field[y * size + x] * 2.2f);
                    float streak = 0.5f + 0.25f * math.sin(2f * math.PI * (6f * u + 0.9f * math.sin(2f * math.PI * 2f * v + 0.7f))) +
                                   0.25f * math.sin(2f * math.PI * (11f * u + 1.3f * math.sin(2f * math.PI * v + 2.1f)));
                    float cellTint = Hash01((uint)math.floor(u * DebrisBlocksLarge), (uint)math.floor(v * DebrisBlocksLarge), 71u) - 0.5f;
                    float dirt = math.saturate(0.62f * streak + 0.55f * (1f - hgt) - 0.15f + 0.2f * cellTint);
                    float3 snow = new float3(0.80f * 0.985f, 0.80f * 0.995f, 0.80f * 1.03f) * (0.92f + 0.18f * hgt);
                    float3 mud = new float3(0.44f, 0.38f, 0.32f) * (0.9f + 0.2f * hgt);
                    Put(px, x, y, size, math.lerp(snow, mud, dirt * 0.62f), 1f);
                }
            return px;
        }

        /// <summary>The debris normal map (tangent space): the gradient of DebrisHeight (jittered chunky blocks, wraps).</summary>
        public static byte[] DebrisNormal(int size, float strength = 1.6f)
        {
            float[] f = DebrisField(size);
            var px = new byte[size * size * 4];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = (f[y * size + (x + 1) % size] - f[y * size + (x + size - 1) % size]) * size * 0.5f;
                    float dy = (f[((y + 1) % size) * size + x] - f[((y + size - 1) % size) * size + x]) * size * 0.5f;
                    PutNormal(px, x, y, size, math.normalize(new float3(-dx * strength / DebrisBlocksSmall, -dy * strength / DebrisBlocksSmall, 1f)));
                }
            return px;
        }

        /// <summary>A flat normal map (the icy glaze).</summary>
        public static byte[] FlatNormal(int size)
        {
            var px = new byte[size * size * 4];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    PutNormal(px, x, y, size, new float3(0f, 0f, 1f));
            return px;
        }

        /// <summary>The smoothness per surface (HDRP _Smoothness): groomed 0.25, packed 0.2, icy 0.7, debris 0.15.</summary>
        public static float Smoothness(byte surface) =>
            surface == SurfaceIcy ? 0.7f : surface == SurfacePacked ? 0.2f : surface == SurfaceDebris ? 0.15f : 0.25f;

        private static void Put(byte[] px, int x, int y, int size, float3 rgb, float a)
        {
            int i = (y * size + x) * 4;
            px[i] = (byte)math.round(math.saturate(rgb.x) * 255f);
            px[i + 1] = (byte)math.round(math.saturate(rgb.y) * 255f);
            px[i + 2] = (byte)math.round(math.saturate(rgb.z) * 255f);
            px[i + 3] = (byte)math.round(math.saturate(a) * 255f);
        }

        private static void PutNormal(byte[] px, int x, int y, int size, float3 n) =>
            Put(px, x, y, size, 0.5f + 0.5f * n, 1f);
    }
}
