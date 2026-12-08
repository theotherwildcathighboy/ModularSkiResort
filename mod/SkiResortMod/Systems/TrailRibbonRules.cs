// The trail ribbon's layout and textures (1.1, PLAN-1.1 T3, the T1 S3 fix list). Pure: no Unity engine types beyond Unity.Mathematics,
// so tests/TrailBatch lays ribbons and writes the texture previews headless (TB-R*). TrailRibbonSystem samples the terrain under the
// plan (a Burst job) and turns it into a mesh with one submesh per surface.
//
// Geometry: rows every RowStepM of arc along the spine, columns evenly across the full width at most MaxColumnSpacingM apart. Each vertex
// is lifted straight up over the terrain (r19: was along the terrain normal, see the drape section): EdgeLiftM at the drawn outline and outside it, up to BaseLiftM plus a depth term (plus the
// trail's OverlapBias) in the middle, the taper over FeatherM inside the outline's wall and thin-snow terms and EndTaperM inside the
// ends, and down to EdgeLiftM near a keep-clear point (a lift station, a gun or mast base: no buried pedestal, no bright sliver at the
// station; r17: not 0, which flickered against the ground). The terrain's world normal is the vertex normal (no faceting on banks).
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
// r21 (the slide look, AvalancheLookRules.cs): the fourth surface now draws a slide's scoured bed and track, flat at BedLiftM, split on
// AvalancheLookRules.Distance's zero (crown, flanks, track, deposit, toe; Lay takes a SlideLook). The crown step and the debris itself are
// separate relief objects (AvalancheLookRules.Curb / Pile). What follows describes T354e-r19, whose blob and toe the deposit still uses
// (DebrisSide, DebrisSpan); its lift, jitter, lumps and gaps are no longer laid (DebrisGapDistance, DebrisAlbedo / DebrisNormal remain for
// the tests of the r19 blob and the "before" previews).
// 1.1 T354e (T354-DESIGN 2.6, critique H4): a fifth look, Debris, for the stretch a slide buried (SkiTrailHazard's span along the spine,
// passed to Lay as <debris>). Opaque and procedural like the others. Geometry: the span's vertices lift DebrisLiftMinM..DebrisLiftMaxM
// (0.2-1.2 m) over the packed lift by a lumpy field (value noise + a hash per vertex, the lump part growing toward the downhill toe), the
// vertices of the span jittered (r17: DebrisJitter, 0.15 of a cell; a third could fold a triangle) so no lattice shows; the span ends wobble across the trail (a tongue: the toe runs 1-3
// rows further in the middle than at the walls, the head is ragged inward at the walls), a few gaps are left empty. The lift ramps over
// DebrisRampRows rows at each end and tapers at the walls and the ends as the snow does. The span ignores the bare-ground and
// thin-snow holes (a slide buries what lay there) but keeps the ragged walls and the keep-clear circles. Textures: jittered, rotated blocks of
// two sizes (a Worley-style field, not a lattice), dirt streaks along the fall line, albedo mean about 0.72. A trail without a slide lays
// exactly as before.
// Debris outline (1.1 r17 follow-up, "we need to smooth that out": the debris met the snow in cell squares and its gaps were square
// holes): a second field per vertex, the debris distance (DebrisDistance: m inside the span, smooth ends across the trail), splits each
// clipped triangle on its zero into a debris part and a snow part (one shared line, no step); the gaps are smooth blobs of a 2-D noise
// in the outline field (DebrisGapShare of the span: one wobbly circle at most per DebrisGapCellM square, wholly DebrisGapMarginM inside
// the span and off the walls, so no gap is ever a sliver), and the lift tapers into them as at a wall. Every field
// is read at the jittered vertex position, so the jitter never shows in an edge. Host gates: TB-R12g.
// r19 (test slot 12): the debris filled the trail wall to wall, so it was cut straight under a neighbor ribbon and read as a pasted
// patch. Its sides now wave DebrisSideMinM..DebrisSideMaxInsetM inside the walls (DebrisSide: two seeded waves, never a straight run)
// and meet the head and toe through a smooth minimum (DebrisRoundM): an irregular round blob; the head stays ragged. The toe pulls
// back toward the walls (DebrisToeBackShare), so a slide wider than it is long ends on a lobe. Ends: each end of
// a trail is a half circle of the end's half width (EndCapRadius, EndCap), drawn inside the trail's square end so no unfelled tree
// stands in it (the felling footprint, RunSourceRules.TrailRing, keeps square ends). Host gates: TB-R12h, TB-R14, TB-R15.

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>A laid ribbon: the plan positions and lifts per vertex, the UVs, one surface per cell and the clipped triangles. Vertices:
    /// the grid first (rows x cols, row-major), then the split points (the debris line inside the drawn area, a slide only), then the
    /// outline points (one per grid edge the outline crosses, plus one where the debris line meets the outline), then one skirt point
    /// under each outline point (same order).</summary>
    internal sealed class RibbonPlan
    {
        public int Rows, Cols;
        public float2[] Xz;
        public float[] Lift;
        public float2[] Uv;
        public float[] Field;          // per grid vertex: the outline field (m, positive draws)
        public float[] Debris;         // per grid vertex: the debris field (m, positive buried); null without a slide
        public byte[] Cell;            // (Rows - 1) x (Cols - 1): TrailRibbonRules.Surface*, or Hole (nothing of the cell draws);
                                       // a cell the debris line splits is Debris when its corners' mean debris field is 0 or more
        public byte[] Part;            // per cell: 0 nothing drawn, 1 clipped by the outline or split by the debris line, 2 whole
        public int[][] Tri;            // per surface: triangles in the (a, e, b) winding (TrailRibbonRules.Triangles flips them)
        public float LengthM;
        public int Holes, Clipped;
        public int SplitStart, SplitPoints;                  // vertex range of the split points (after the grid)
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
        public const float DiagonalErrorM = 0.25f;     // r17: a cell takes its other diagonal when the default misses a round hole's center by more
        public const float CornerRoundM = 3f;          // where a wall meets an end the outline rounds over about this
        private const float FarM = 1e6f, FieldSnapM = 1e-4f, DebrisSnapM = 0.02f;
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
        public const float DebrisGapShare = 0.04f;     // T354e: a share of the span left empty (r17: smooth blobs, not cells)
        public const float DebrisGapCellM = 16f;       // r17: at most one gap per square this size (its center in the middle half)
        public const float DebrisGapRadiusMinM = 2.2f, DebrisGapRadiusMaxM = 3f;   // r17: a gap's radius (it wobbles +-DebrisGapWobble; under 2.2 m the 2 x 2.5 m grid draws it as a chord polygon)
        public const float DebrisGapWobble = 0.15f;
        public const float DebrisGapMarginM = 2.5f;    // r17: a gap lies wholly this far inside the span and the drawn wall
        public const float DebrisEdgeWobbleM = 8f;     // r17: the span ends' noise wavelength across the trail (was a hash per column)
        public const float DebrisJitter = 0.15f;       // r17: a debris vertex moves at most this share of a cell each way (was a third,
                                                       // which could fold a triangle: no fold needs under 1/6)
        public const float DebrisSpillM = 0.5f;        // r17: on bare ground the drawn debris stops this far inside its line (no sliver)
        public const int DebrisBlocksLarge = 5, DebrisBlocksSmall = 13;   // T354e: block cells per tile (2.2 m and 0.86 m across)
        public const float DebrisSideMinM = 1.5f, DebrisSideMaxInsetM = 4.5f;  // r19: the debris sides stay this far inside the walls (DebrisSide)
        public const float DebrisSideWobbleM = 22f;    // r19: the sides' long wave along the spine (the short one is 0.55 of it)
        public const float DebrisSideHalfShare = 0.3f; // r19: a side inset never takes more than this share of the half width
        public const float DebrisToeBackShare = 0.25f, DebrisToeBackSpanShare = 0.35f;   // r19: the toe's pull-back at the walls (DebrisSpan)
        public const float DebrisRoundM = 5f;          // r19: where the toe or the head meets a side the outline rounds over about this

        /// <summary>The column count for a trail whose widest point is <paramref name="maxWidthM"/>.</summary>
        public static int Columns(float maxWidthM) =>
            math.clamp((int)math.ceil(math.max(0f, maxWidthM) / MaxColumnSpacingM) + 1, MinColumns, MaxColumns);

        /// <summary>Lays the ribbon on <paramref name="s"/>. <paramref name="segment"/> gives the segment state at an arc length (m);
        /// <paramref name="keepClear"/>: points (x, z) and radii (w) the ribbon stays off. Deterministic for a seed (the hash).</summary>
        public static RibbonPlan Lay(TrailShape s, Func<float, RibbonSegment> segment, float3[] keepClear, uint seed) =>
            Lay(s, segment, keepClear, seed, true, default(SlideLook));

        /// <summary>Lay with a slide's debris span (1.1 T354e): <paramref name="debris"/> = (from, to) in m along the spine; to at or under
        /// from = none.</summary>
        public static RibbonPlan Lay(TrailShape s, Func<float, RibbonSegment> segment, float3[] keepClear, uint seed, float2 debris) =>
            Lay(s, segment, keepClear, seed, true, SlideLook.Of(debris.x, debris.y));

        /// <summary>Lay with a slide (r21: AvalancheLookRules; the motion's ShownToM, the kind and the dirt accent ride in it).</summary>
        public static RibbonPlan Lay(TrailShape s, Func<float, RibbonSegment> segment, float3[] keepClear, uint seed, SlideLook slide) =>
            Lay(s, segment, keepClear, seed, true, slide);

        public static RibbonPlan Lay(TrailShape s, Func<float, RibbonSegment> segment, float3[] keepClear, uint seed, bool prefilter) =>
            Lay(s, segment, keepClear, seed, prefilter, default(SlideLook));

        public static RibbonPlan Lay(TrailShape s, Func<float, RibbonSegment> segment, float3[] keepClear, uint seed, bool prefilter, float2 debris) =>
            Lay(s, segment, keepClear, seed, prefilter, SlideLook.Of(debris.x, debris.y));

        /// <summary>Lay with the keep-clear points tested per row only when they can reach it (<paramref name="prefilter"/>, the build) or
        /// against every vertex and cell (false: the reference the host compares with, TB-R9). Both give the same plan: a point farther from
        /// a row's center than the row's half width + RowStepM + its radius + KeepClearPadM touches no vertex or cell of that row. The
        /// critic's 117 ms build (1,222 m x 36 columns, 39 points: vertices x points) was the full test.</summary>
        public static RibbonPlan Lay(TrailShape s, Func<float, RibbonSegment> segment, float3[] keepClear, uint seed, bool prefilter, SlideLook slide)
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
            bool hasDebris = slide.Any;
            // the keep-clear points that can reach each row (rows x points, not vertices x points); null = test them all
            int[] candStart = null, cand = null;
            if (prefilter && keepClear != null && keepClear.Length > 0)
                RowCandidates(keepClear, center, half, rows, out candStart, out cand);
            // vertices: position, lift, UV, the outline field and (a slide) the debris field
            var grid = rows * cols;
            var field = new float[grid];
            float[] dField = hasDebris ? new float[grid] : null;
            var hole = new float[grid];                                   // the round-hole terms (keep-clear, debris gaps) per vertex
            float bias = OverlapBias(seed);
            // r19: each end is a half circle of the end's half width (the trail tool's brush is round): its center that far inside the end
            float cap0 = EndCapRadius(half[0], len), cap1 = EndCapRadius(half[rows - 1], len);
            bool tube0 = cap0 < half[0] - 1e-3f, tube1 = cap1 < half[rows - 1] - 1e-3f;   // a short wide trail: a stadium of the cap's width
            for (int k = 0; k < rows; k++)
            {
                float depthLift = math.min(MaxDepthLiftM, DepthLiftPerM * math.max(0f, seg[k].DepthM));
                float cover = Cover(seg[k].DepthM);
                float insetL = WallInset(at[k], 0, seed, half[k]), insetR = WallInset(at[k], 1, seed, half[k]);
                int c0 = candStart != null ? candStart[k] : 0, c1 = candStart != null ? candStart[k + 1] : 0;
                for (int c = 0; c < cols; c++)
                {
                    float u = (float)c / (cols - 1);
                    float off = math.lerp(-half[k], half[k], u);
                    float atV = at[k], offV = off;
                    float iL = insetL, iR = insetR;
                    float fDeb = -FarM, bed = 0f;
                    if (hasDebris)
                    {
                        // r21: the slid area (start zone, track, deposit) is one flat bed in the ribbon; the crown, the flanks and the
                        // debris itself are relief over it (AvalancheLookRules). No jitter, no lumps and no gaps here any more.
                        fDeb = AvalancheLookRules.Distance(atV, offV, half[k], slide, seed);
                        bed = Smooth(math.saturate(0.5f + fDeb / AvalancheLookRules.BedBlendM));
                    }
                    float2 q = center[k] + right[k] * offV + fwd[k] * (atV - at[k]);
                    float fWall = half[k] - math.abs(offV) - (offV < 0f ? iL : iR);
                    float endD = math.min(atV, len - atV);
                    int endI = atV < 0.5f * len ? 0 : 1;
                    float fEnd = endD - EndInset(offV, endI, seed, len);   // straight across: only the lift's end taper reads it now
                    float fCap = EndCap(endD, offV, endI == 0 ? cap0 : cap1, endI, seed, len, offV < 0f ? iL : iR, endI == 0 ? tube0 : tube1);
                    float fSnow = cover >= 1f ? FarM : (cover - math.max(1e-3f, PatchNoise(atV, offV, seed))) * PatchScaleM;
                    // a slide draws over thin snow and bare ground too (the slide line, DebrisSpillM in)
                    float fCover = hasDebris ? math.max(fSnow, fDeb - DebrisSpillM) : fSnow;
                    float fShape = math.min(fWall, fCap);   // the cap meets the wall on a tangent: no corner to round
                    float wallT = math.saturate(math.min(fShape, fCover) / FeatherM);
                    float endT = math.saturate(fEnd / EndTaperM);
                    float keep = candStart != null ? KeepFactor(q, keepClear, cand, c0, c1) : KeepFactor(q, keepClear);
                    // the keep-clear term on the final (jittered) position, so a circle stays round inside a slide too
                    float fKeep = candStart != null ? KeepDistance(q, keepClear, cand, c0, c1) : KeepDistance(q, keepClear);
                    float fv = SmoothMin(fShape, fKeep, CornerRoundM);
                    fv = math.min(fv, fCover);
                    int vi = k * cols + c;
                    field[vi] = math.abs(fv) < FieldSnapM ? -FieldSnapM : fv;   // a vertex on the zero would make a 0-area triangle
                    hole[vi] = fKeep;
                    if (hasDebris)
                    {
                        // r19: pushed DebrisSnapM off the zero, keeping its side: a crossing within a hair of a grid point made two split
                        // points on two edges of that point, and the sliver between them (under 1e-6 m2) dropped out and left a crack
                        dField[vi] = fDeb >= 0f ? math.max(fDeb, DebrisSnapM) : math.min(fDeb, -DebrisSnapM);
                    }
                    float top = math.lerp(BaseLiftM + depthLift, AvalancheLookRules.BedLiftM, bed) + bias;
                    float lift = EdgeLiftM + (top - EdgeLiftM) * Smooth(wallT) * Smooth(endT);
                    p.Xz[vi] = q;
                    p.Lift[vi] = EdgeLiftM + (lift - EdgeLiftM) * keep;
                    p.Uv[vi] = new float2(off / TileM, at[k] / TileM);
                }
            }
            // cells: a surface each, then both triangles clipped at the outline field's zero and split at the debris field's zero
            var o = new Outline(p.Xz, p.Lift, p.Uv, field, dField, grid);
            p.Part = new byte[p.Cell.Length];
            for (int k = 0; k < rows - 1; k++)
            {
                bool thinFirst = seg[k].DepthM <= seg[k + 1].DepthM;
                RibbonSegment sg = thinFirst ? seg[k] : seg[k + 1];   // the thinner row decides
                RibbonSegment other = thinFirst ? seg[k + 1] : seg[k];
                for (int c = 0; c < cols - 1; c++)
                {
                    int ci = p.CellIndex(k, c);
                    byte surface = SurfaceOf(sg);
                    if (surface == Hole)
                        surface = SurfaceOf(other);   // a cell between a bare and a covered row: the field draws its wavy line
                    if (surface == Hole && hasDebris)
                        surface = SurfacePacked;      // bare under a slide: only the debris side draws (the field stops short of the line)
                    int part = 0;
                    int a = k * cols + c, b = a + 1, e = a + cols, f = e + 1;
                    if (surface != Hole)
                    {
                        // near a round hole (a keep-clear circle) cut the cell along the diagonal that best matches the hole
                        // field at its center: the other one can run a chord through a small circle and dent it (r17 follow-up)
                        bool other2 = false;
                        if (math.min(math.min(hole[a], hole[b]), math.min(hole[e], hole[f])) < CornerRoundM)
                        {
                            float2 qc = 0.25f * (p.Xz[a] + p.Xz[b] + p.Xz[e] + p.Xz[f]);
                            float hc = candStart != null ? KeepDistance(qc, keepClear, cand, candStart[k], candStart[k + 1]) : KeepDistance(qc, keepClear);
                            float errBe = math.abs(0.5f * (hole[b] + hole[e]) - hc), errAf = math.abs(0.5f * (hole[a] + hole[f]) - hc);
                            other2 = errBe > DiagonalErrorM && errAf < errBe;   // a big circle bends too little to matter: keep the default
                        }
                        int t1 = other2 ? o.Clip(a, e, f, surface, SurfaceDebris) : o.Clip(a, e, b, surface, SurfaceDebris);
                        int t2 = other2 ? o.Clip(a, f, b, surface, SurfaceDebris) : o.Clip(b, e, f, surface, SurfaceDebris);
                        part = t1 == 2 && t2 == 2 ? 2 : t1 + t2 > 0 ? 1 : 0;
                    }
                    bool buried = hasDebris && dField[a] + dField[b] + dField[e] + dField[f] >= 0f;
                    p.Part[ci] = (byte)part;
                    p.Cell[ci] = part == 0 ? Hole : buried ? SurfaceDebris : surface;
                    if (part == 0)
                        p.Holes++;
                    else if (part == 1)
                        p.Clipped++;
                }
            }
            o.Finish(p);
            p.Field = field;
            p.Debris = dField;
            return p;
        }

        /// <summary>The weight of the debris lift and jitter at debris distance <paramref name="dM"/>: the old ramp over DebrisRampRows
        /// rows (the mean of the in-span flags over +-DebrisRampRows rows), as a line: 0 from DebrisRampRows + 1 rows outside, 1 from
        /// DebrisRampRows rows inside.</summary>
        public static float DebrisWeight(float dM) =>
            math.saturate((dM + (DebrisRampRows + 1) * RowStepM) / ((2 * DebrisRampRows + 1) * RowStepM));

        /// <summary>A slide's span ends at offset <paramref name="offM"/> across a trail of half width <paramref name="halfM"/> (m along
        /// the spine): a tongue (the toe runs 1 to DebrisTongueRows rows past debris.y in the middle, a round lobe), the head ragged
        /// inward at the walls (0.5-2 rows past debris.x); both wobble by smooth noise across the trail (DebrisEdgeWobbleM). r19: the toe also
        /// pulls back toward the walls by up to DebrisToeBackShare of the half width (at most DebrisToeBackSpanShare of the span), so a wide
        /// short slide ends on a lobe, not on a straight line across the trail.</summary>
        public static void DebrisSpan(float offM, float halfM, float2 debris, uint seed, out float from, out float to)
        {
            float x = math.clamp(offM / math.max(halfM, 1e-3f), -1f, 1f);
            float tongue = 1f - x * x;   // r17: a round lobe (was 1 - |x|, a pointed tip)
            float nTo = Noise1(offM / DebrisEdgeWobbleM + 17.3f, seed ^ 0xD3B15u), nFrom = Noise1(offM / DebrisEdgeWobbleM + 41.7f, seed ^ 0xD3B16u);
            float back = math.min(DebrisToeBackShare * halfM, DebrisToeBackSpanShare * math.max(0f, debris.y - debris.x));
            to = debris.y + tongue * (1f + (DebrisTongueRows - 1f) * nTo) * RowStepM - (1f - tongue) * back * (0.6f + 0.4f * nTo);
            from = debris.x + (1f - tongue) * (0.5f + 1.5f * nFrom) * RowStepM;
        }

        /// <summary>The debris gaps' field at (arc, offset): the distance to the nearest gap's rim (negative inside), FarM for none near.
        /// A gap per DebrisGapCellM square by a hash (chance set so the gaps cover about DebrisGapShare), its center in the middle half of the
        /// square (two gaps never touch), radius DebrisGapRadiusMinM..MaxM wobbling +-DebrisGapWobble over two lobes; a gap that would reach within
        /// DebrisGapMarginM of the span's ends or the debris line (r19: DebrisDistance, the sides included) is dropped whole.</summary>
        public static float DebrisGapDistance(float atM, float offM, float2 debris, uint seed, float[] half, float lenM)
        {
            float cell = DebrisGapCellM;
            float rMean = 0.5f * (DebrisGapRadiusMinM + DebrisGapRadiusMaxM);
            float chance = DebrisGapShare * cell * cell / (math.PI * rMean * rMean);
            int ia = (int)math.floor(atM / cell), io = (int)math.floor(offM / cell);
            float best = FarM;
            for (int da = -1; da <= 1; da++)
                for (int dob = -1; dob <= 1; dob++)
                {
                    uint ca = (uint)(ia + da), co = (uint)(io + dob);
                    if (Hash01(ca, co, seed ^ 0x6A9Du) >= chance)
                        continue;
                    float2 c = new float2(((ia + da) + 0.25f + 0.5f * Hash01(ca, co, seed ^ 0x6A9Eu)) * cell,
                                          ((io + dob) + 0.25f + 0.5f * Hash01(ca, co, seed ^ 0x6A9Fu)) * cell);
                    float r = math.lerp(DebrisGapRadiusMinM, DebrisGapRadiusMaxM, Hash01(ca, co, seed ^ 0x6AA0u));
                    float reach = r * (1f + DebrisGapWobble) + DebrisGapMarginM;
                    int k = math.clamp((int)math.round(c.x / math.max(1e-3f, lenM) * (half.Length - 1)), 0, half.Length - 1);
                    if (c.x - reach < debris.x + 2f * RowStepM || c.x + reach > debris.y ||
                        DebrisBlob(c.x, c.y, half[k], debris, seed) < reach + 0.5f)
                        continue;   // wholly inside the span (the head is at most 2 rows ragged) and inside the debris line (r19: its sides too)
                    float2 d = new float2(atM, offM) - c;
                    float len = math.length(d);
                    if (len - reach > best + DebrisGapMarginM)
                        continue;
                    float phase = 6.2832f * Hash01(ca, co, seed ^ 0x6AA1u);
                    float theta = len > 1e-4f ? math.atan2(d.y, d.x) : 0f;
                    best = math.min(best, len - r * (1f + DebrisGapWobble * math.cos(2f * theta + phase)));
                }
            return best;
        }

        /// <summary>The debris field at (arc, offset): m inside the slide's debris (negative outside). Its zero is the debris line: the
        /// ragged head, the toe lobe and (r19, test slot 12 "a straight cut where the debris overlaps another trail ... reads like a pasted
        /// patch") two sides that stay DebrisSideMinM..DebrisSideMaxInsetM inside the trail's walls, wobbling by two octaves of smooth noise along
        /// the spine; the toe and the head meet the sides through a smooth minimum (DebrisRoundM), so the outline is one irregular round
        /// blob with no straight stretch along a wall (the old span ran wall to wall: under a neighbor's ribbon its edge followed that wall).</summary>
        public static float DebrisDistance(float atM, float offM, float halfM, float2 debris, uint seed) =>
            AvalancheLookRules.Distance(atM, offM, halfM, SlideLook.Of(debris.x, debris.y), seed);   // r21: crown to toe

        /// <summary>The r19 debris blob alone (the saved span, wall to wall less the side insets): what the gaps' margin read.</summary>
        public static float DebrisBlob(float atM, float offM, float halfM, float2 debris, uint seed)
        {
            DebrisSpan(offM, halfM, debris, seed, out float from, out float to);
            float side = halfM - math.abs(offM) - DebrisSide(atM, offM < 0f ? 0 : 1, seed, halfM);
            return SmoothMin(math.min(atM - from, to - atM), side, DebrisRoundM);
        }

        /// <summary>The debris side's distance inside wall <paramref name="side"/> at arc <paramref name="atM"/> (r19): DebrisSideMinM to
        /// DebrisSideMaxInsetM by two waves of seeded phase and length (about DebrisSideWobbleM and 0.55 of it, the short one weak: the line turns little between 2 m rows), the range scaled down on a
        /// narrow trail (DebrisSideScale: at most DebrisSideHalfShare of the half width, the wobble kept). Waves, not value noise: value
        /// noise runs nearly straight between two lattice values that happen to be close, and a straight side reads as a pasted patch.</summary>
        public static float DebrisSide(float atM, int side, uint seed, float halfM)
        {
            uint s = seed ^ (side == 0 ? 0x5D1Eu : 0x5D2Eu);
            float p1 = DebrisSideWobbleM * (0.85f + 0.3f * Hash01(1u, 0xD5u, s)), p2 = 0.55f * DebrisSideWobbleM * (0.85f + 0.3f * Hash01(2u, 0xD5u, s));
            float t = 0.5f + 0.35f * math.sin(2f * math.PI * (atM / p1 + Hash01(3u, 0xD5u, s))) +
                      0.1f * math.sin(2f * math.PI * (atM / p2 + Hash01(4u, 0xD5u, s)));
            return math.lerp(DebrisSideMinM, DebrisSideMaxInsetM, t) * DebrisSideScale(halfM);
        }

        /// <summary>The share of the side insets a trail of half width <paramref name="halfM"/> keeps: 1, or less on a narrow trail so the
        /// largest inset is DebrisSideHalfShare of the half width (the range shrinks, the wobble stays).</summary>
        public static float DebrisSideScale(float halfM) => math.min(1f, DebrisSideHalfShare * math.max(0f, halfM) / DebrisSideMaxInsetM);

        /// <summary>The outline mesher: clips a triangle at the outline field's zero, one shared point per crossed grid edge, splits what
        /// is left at the debris field's zero (a slide: the debris part and the snow part share one straight line per triangle), and folds
        /// every outline segment down into a skirt (Finish).</summary>
        private sealed class Outline
        {
            private readonly float2[] m_Xz, m_Uv;
            private readonly float[] m_Lift, m_F, m_D;
            private readonly int m_Grid;
            private readonly List<float2> m_EXz = new List<float2>(), m_EUv = new List<float2>();
            private readonly List<float> m_ELift = new List<float>(), m_ED = new List<float>();
            private readonly List<bool> m_ESplit = new List<bool>();      // a point on the debris line inside the drawn area (no skirt)
            private readonly List<long> m_ECarrier = new List<long>();    // the grid edge (lo * grid + hi) the point lies on, -1 inside a triangle
            private readonly Dictionary<long, int> m_OnEdge = new Dictionary<long, int>();
            private readonly List<int>[] m_Tris = new List<int>[Surfaces];
            private readonly List<int> m_Segments = new List<int>();   // (from, to, surface) in the polygon's order
            private readonly List<int> m_P = new List<int>(8), m_A = new List<int>(8), m_B = new List<int>(8);
            private readonly List<bool> m_POut = new List<bool>(8);    // the polygon edge from this point to the next is outline

            public Outline(float2[] xz, float[] lift, float2[] uv, float[] f, float[] d, int grid)
            {
                m_Xz = xz; m_Lift = lift; m_Uv = uv; m_F = f; m_D = d; m_Grid = grid;
                for (int s = 0; s < Surfaces; s++)
                    m_Tris[s] = new List<int>();
            }

            private float2 X(int i) => i < m_Grid ? m_Xz[i] : m_EXz[i - m_Grid];
            private float L(int i) => i < m_Grid ? m_Lift[i] : m_ELift[i - m_Grid];
            private float2 U(int i) => i < m_Grid ? m_Uv[i] : m_EUv[i - m_Grid];
            private float D(int i) => i < m_Grid ? m_D[i] : m_ED[i - m_Grid];

            private int Add(int i, int j, float t, float d, bool split, long carrier)
            {
                int v = m_Grid + m_EXz.Count;
                m_EXz.Add(math.lerp(X(i), X(j), t));
                m_ELift.Add(math.lerp(L(i), L(j), t));
                m_EUv.Add(math.lerp(U(i), U(j), t));
                m_ED.Add(d);
                m_ESplit.Add(split);
                m_ECarrier.Add(carrier);
                return v;
            }

            /// <summary>The outline point on grid edge (i, j) (one in, one out), made once: the outline field's zero along the edge.</summary>
            private int Cross(int i, int j)
            {
                int lo = math.min(i, j), hi = math.max(i, j);
                long key = (long)lo * m_Grid + hi;
                if (m_OnEdge.TryGetValue(key, out int v))
                    return v;
                float t = m_F[lo] / (m_F[lo] - m_F[hi]);
                v = Add(lo, hi, t, m_D != null ? math.lerp(m_D[lo], m_D[hi], t) : -1f, false, key);
                m_OnEdge[key] = v;
                return v;
            }

            /// <summary>The split point on grid edge (lo, hi), made once: the debris field's zero along the edge.</summary>
            private int CrossD(long key)
            {
                if (m_OnEdge.TryGetValue(-key - 1, out int v))
                    return v;
                int lo = (int)(key / m_Grid), hi = (int)(key % m_Grid);
                float t = m_D[lo] / (m_D[lo] - m_D[hi]);
                v = Add(lo, hi, t, 0f, true, key);
                m_OnEdge[-key - 1] = v;
                return v;
            }

            /// <summary>Where the debris line crosses polygon edge (u, v): on the grid edge under it (shared with the neighbor), or on an
            /// outline segment inside the triangle (an outline point of this triangle only).</summary>
            private int Split(int u, int v, bool outline)
            {
                if (outline)
                {
                    float du = D(u), dv = D(v);
                    return Add(u, v, du / (du - dv), 0f, false, -1);
                }
                long key;
                if (u < m_Grid && v < m_Grid)
                    key = (long)math.min(u, v) * m_Grid + math.max(u, v);
                else
                    key = m_ECarrier[(u >= m_Grid ? u : v) - m_Grid];
                return CrossD(key);
            }

            /// <summary>Clips triangle (i0, i1, i2) at the outline field's zero (the winding kept); with a slide, the part where the debris
            /// field is 0 or more draws <paramref name="debris"/>, the rest <paramref name="snow"/>. 0 = nothing drawn, 1 = clipped or
            /// split, 2 = whole in one surface.</summary>
            public int Clip(int i0, int i1, int i2, int snow, int debris)
            {
                bool in0 = m_F[i0] >= 0f, in1 = m_F[i1] >= 0f, in2 = m_F[i2] >= 0f;
                if (!in0 && !in1 && !in2)
                    return 0;
                if (in0 && in1 && in2)
                {   // the common case: whole, on one side of the debris line
                    bool d0 = m_D != null && m_D[i0] >= 0f;
                    if (m_D == null || (m_D[i1] >= 0f) == d0 && (m_D[i2] >= 0f) == d0)
                    {
                        List<int> t = m_Tris[d0 ? debris : snow];
                        t.Add(i0); t.Add(i1); t.Add(i2);
                        return 2;
                    }
                }
                m_P.Clear();
                m_POut.Clear();
                bool whole = true;
                Walk(i0, i1, ref whole);
                Walk(i1, i2, ref whole);
                Walk(i2, i0, ref whole);
                int n = m_P.Count;
                if (n < 3)
                    return 0;
                int pos = 0;
                if (m_D != null)
                    for (int j = 0; j < n; j++)
                        if (D(m_P[j]) >= 0f)
                            pos++;
                if (m_D == null || pos == 0 || pos == n)
                {
                    int s = m_D != null && pos == n ? debris : snow;
                    Fan(m_P, s);
                    for (int j = 0; j < n; j++)
                        if (m_POut[j])
                            Segment(m_P[j], m_P[(j + 1) % n], s);
                    return whole ? 2 : 1;
                }
                m_A.Clear();
                m_B.Clear();
                for (int j = 0; j < n; j++)
                {
                    int u = m_P[j], v = m_P[(j + 1) % n];
                    bool du = D(u) >= 0f, dv = D(v) >= 0f;
                    (du ? m_A : m_B).Add(u);
                    if (du != dv)
                    {
                        int x = Split(u, v, m_POut[j]);
                        m_A.Add(x);
                        m_B.Add(x);
                        if (m_POut[j])
                        {
                            Segment(u, x, du ? debris : snow);
                            Segment(x, v, dv ? debris : snow);
                        }
                    }
                    else if (m_POut[j])
                        Segment(u, v, du ? debris : snow);
                }
                Fan(m_A, debris);
                Fan(m_B, snow);
                return 1;
            }

            /// <summary>One triangle edge (u to v) of the polygon walk: u when it draws, then the crossing when the field changes sign (an
            /// exit crossing starts an outline edge).</summary>
            private void Walk(int u, int v, ref bool whole)
            {
                bool iu = m_F[u] >= 0f, iv = m_F[v] >= 0f;
                if (iu)
                {
                    m_P.Add(u);
                    m_POut.Add(false);
                }
                else
                    whole = false;
                if (iu != iv)
                {
                    m_P.Add(Cross(u, v));
                    m_POut.Add(iu);
                }
            }

            /// <summary>A convex polygon as a fan in surface <paramref name="s"/>; a sliver under 1e-6 m2 is left out (a crossing right at a
            /// vertex: its edges are shared or on the outline, so the sheet stays closed).</summary>
            private void Fan(List<int> poly, int s)
            {
                List<int> t = m_Tris[s];
                for (int j = 1; j + 1 < poly.Count; j++)
                {
                    float2 a = X(poly[0]), b = X(poly[j]), c = X(poly[j + 1]);
                    if (math.abs((b.x - a.x) * (c.y - a.y) - (c.x - a.x) * (b.y - a.y)) < 2e-6f)
                        continue;
                    t.Add(poly[0]); t.Add(poly[j]); t.Add(poly[j + 1]);
                }
            }

            private void Segment(int a, int b, int s)
            {
                m_Segments.Add(a); m_Segments.Add(b); m_Segments.Add(s);
            }

            /// <summary>The vertex arrays (grid, split points, outline points, skirt points) and the triangle lists into the plan. A skirt
            /// quad shares its outline segment walked the other way, so it keeps the top face's winding and faces outward.</summary>
            public void Finish(RibbonPlan p)
            {
                int e = m_EXz.Count, splits = 0;
                for (int i = 0; i < e; i++)
                    if (m_ESplit[i])
                        splits++;
                int outs = e - splits, total = m_Grid + splits + 2 * outs;
                var map = new int[e];
                int si = 0, oi = 0;
                for (int i = 0; i < e; i++)
                    map[i] = m_ESplit[i] ? m_Grid + si++ : m_Grid + splits + oi++;
                var xz = new float2[total];
                var lift = new float[total];
                var uv = new float2[total];
                Array.Copy(m_Xz, xz, m_Grid);
                Array.Copy(m_Lift, lift, m_Grid);
                Array.Copy(m_Uv, uv, m_Grid);
                for (int i = 0; i < e; i++)
                {
                    int v = map[i];
                    xz[v] = m_EXz[i];
                    uv[v] = m_EUv[i];
                    lift[v] = m_ELift[i];
                    if (!m_ESplit[i])
                    {
                        xz[v + outs] = m_EXz[i];
                        uv[v + outs] = m_EUv[i];
                        lift[v + outs] = m_ELift[i] - SkirtDepthM;
                    }
                }
                p.TopTriangles = 0;
                for (int s = 0; s < Surfaces; s++)
                {
                    List<int> t = m_Tris[s];
                    if (splits > 0)   // else the map is the identity
                        for (int i = 0; i < t.Count; i++)
                            if (t[i] >= m_Grid)
                                t[i] = map[t[i] - m_Grid];
                    p.TopTriangles += t.Count / 3;
                }
                p.OutlineSegments = m_Segments.Count / 3;
                p.Segments = new int[2 * p.OutlineSegments];
                for (int i = 0; i < m_Segments.Count; i += 3)
                {
                    int a = map[m_Segments[i] - m_Grid], b = map[m_Segments[i + 1] - m_Grid];
                    int a2 = a + outs, b2 = b + outs;
                    List<int> t = m_Tris[m_Segments[i + 2]];
                    t.Add(b); t.Add(a); t.Add(a2);
                    t.Add(b); t.Add(a2); t.Add(b2);
                    p.Segments[2 * (i / 3)] = a;
                    p.Segments[2 * (i / 3) + 1] = b;
                }
                p.Xz = xz;
                p.Lift = lift;
                p.Uv = uv;
                p.Tri = new int[Surfaces][];
                for (int s = 0; s < Surfaces; s++)
                    p.Tri[s] = m_Tris[s].ToArray();
                p.SplitStart = m_Grid;
                p.SplitPoints = splits;
                p.OutlineStart = m_Grid + splits;
                p.OutlinePoints = outs;
                p.SkirtStart = m_Grid + splits + outs;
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

        /// <summary>The radius of a trail's round end (r19): the half width at that end, at most half the length (a short wide trail
        /// draws as a round-ended blob).</summary>
        public static float EndCapRadius(float halfM, float lenM) => math.max(0.5f, math.min(halfM, 0.5f * lenM));

        /// <summary>The round end's field (r19, test slot 12 "a squared corner at one trail end"): m inside the half circle of radius
        /// <paramref name="r"/> whose center lies r inside the end, less an inset that turns from EndInset at the tip to the wall's inset
        /// <paramref name="wallInset"/> where the circle meets the wall (by the angle from the spine), so the drawn edge has no step. FarM
        /// farther than r from the end, or with <paramref name="tube"/> (r under the end's half width: a trail shorter than its width) the
        /// circle's tangent band, so the two ends join into one stadium. <paramref name="endD"/> = m from the nearer end along the spine.</summary>
        public static float EndCap(float endD, float offM, float r, int end, uint seed, float lenM, float wallInset, bool tube = false)
        {
            if (endD >= r)
                return tube ? r - wallInset - math.abs(offM) : FarM;
            float dx = r - endD;
            float rho = math.sqrt(offM * offM + dx * dx);
            float w = rho > 1e-4f ? math.abs(offM) / rho : 0f;
            float inset = math.lerp(math.min(EndInset(offM, end, seed, lenM), InsetHalfShare * r), wallInset, w * w);
            return r - inset - rho;
        }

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

        // ---- the drape (r19, test slot 12 "V-notches on a curved stroke wall", "thin dark slivers just inside the wall")
        //
        // TerrainUtils.SampleHeight(ref data, pos, out normal) (1.7.0f1 TerrainUtils.cs:139-157) returns the normal of the HEIGHTMAP space:
        // normalizesafe(float3(h00 - h10, 1, ...)) with raw 16-bit height steps over one texel. With the default height scale (4,096 m;
        // TerrainSystem.cs:2422) a step is 1/16 m and a texel 3.5 m (4,096 texels over 14,336 m, TerrainSystem.cs:2749-2750), so its slope
        // reads 56 times steeper than the world's: on a 30 % slope it tilts 86.6 degrees. T3 lifted every vertex along it: the lift went
        // almost sideways (downhill) and the ribbon kept 0.27-0.38 of its lift above the ground on 5-50 % slopes (the 5 cm edge: about
        // 1.5 cm), and the mesh normals lay almost flat. Now the lift is vertical (no vertex moves in plan, so no triangle can turn over)
        // and the shading normal is the world normal (WorldNormal). The ribbon's triangles are planar over vertices up to 3.2 m apart, and
        // the terrain is bilinear over 3.5 m texels (kinks at every texel line): where it bulges over a triangle's chord by more than the
        // lift it still shows through, so SagNeed raises each top triangle's corners until the triangle clears the terrain by
        // SagClearanceM at SagProbes points (edge quarters and the centroid), at most SagMaxM. Host gates: TB-R14.

        /// <summary>The clearance (m) the sag check keeps between the ribbon and the terrain at its probe points.</summary>
        public const float SagClearanceM = 0.02f;
        /// <summary>The most a vertex is raised for a bulge under its triangles (m): a cliff's chord is left to the skirt.</summary>
        public const float SagMaxM = 0.75f;

        /// <summary>The terrain's height at a plan point (TrailRibbonSystem: TerrainUtils.SampleHeight; tests: the host terrain).</summary>
        internal interface ITerrainHeight
        {
            float Height(float2 xz);
        }

        /// <summary>The world normal from the heightmap-space normal SampleHeight returns and TerrainHeightData.scale (world to heightmap):
        /// a normal transforms with the scale itself (the inverse transpose of a world-to-heightmap point scale is heightmap-to-world).</summary>
        public static float3 WorldNormal(float3 heightmapNormal, float3 scale)
        {
            float3 n = math.normalizesafe(heightmapNormal * scale, new float3(0f, 1f, 0f));
            return n.y > 0f ? n : new float3(0f, 1f, 0f);
        }

        /// <summary>r21: the draped height of a relief vertex <paramref name="offset"/> (plan m) from its anchor: the terrain's height at
        /// the anchor, the terrain's plane there (its world normal; at most 3 m of rise per m), plus the vertex's lift. A vertex that is
        /// its own anchor (offset 0) is the plain drape. Here (not in AvalancheLookRules) because the Burst drape job calls it.</summary>
        public static float DrapedHeight(float anchorHeight, float3 terrainNormal, float2 offset, float lift)
        {
            float ny = math.max(terrainNormal.y, 0.05f);
            float2 slope = math.clamp(new float2(terrainNormal.x, terrainNormal.z) / ny, -3f, 3f);
            return anchorHeight - math.dot(slope, offset) + lift;
        }

        /// <summary>r21: the draped normal of a relief vertex: the terrain's slope (its world normal) plus the relief's own slope (rel, the
        /// normal over flat ground). Exact for a vertical lift over the terrain's tangent plane.</summary>
        public static float3 DrapedNormal(float3 terrainNormal, float3 rel)
        {
            float ty = math.max(terrainNormal.y, 0.05f), ry = math.max(rel.y, 0.05f);
            return math.normalize(new float3(terrainNormal.x / ty + rel.x / ry, 1f, terrainNormal.z / ty + rel.z / ry));
        }

        // ---- r21: tangents and bounds without Mesh.RecalculateTangents / RecalculateBounds (test slot 14: those two calls were the ribbon's
        // slowest main-thread stage, 5.2 ms on Corwen's cold load for 48,822 triangles). The same math as the engine's (per triangle the
        // direction of +u and +v, summed per vertex, made square to the normal), run by a Burst job behind the drape (TrailRibbonSystem's
        // MeshFrameJob) and by Tangents below in the test host.

        /// <summary>One triangle's tangent directions from its positions and UVs: <paramref name="s"/> along +u, <paramref name="t"/>
        /// along +v (not normalized: a larger triangle weighs more). Zero for a triangle with no UV area.</summary>
        public static void TriangleTangent(float3 p0, float3 p1, float3 p2, float2 w0, float2 w1, float2 w2, out float3 s, out float3 t)
        {
            float3 e1 = p1 - p0, e2 = p2 - p0;
            float x1 = w1.x - w0.x, x2 = w2.x - w0.x, y1 = w1.y - w0.y, y2 = w2.y - w0.y;
            float det = x1 * y2 - x2 * y1;
            if (!(math.abs(det) > 1e-12f))
            {
                s = t = float3.zero;
                return;
            }
            float r = 1f / det;
            s = (e1 * y2 - e2 * y1) * r;
            t = (e2 * x1 - e1 * x2) * r;
        }

        /// <summary>A vertex's tangent: the summed +u direction made square to the normal (xyz, unit) and the handedness (w: -1 when
        /// the summed +v direction lies against cross(n, tangent)). A vertex without a usable sum gets any direction square to n.</summary>
        public static float4 VertexTangent(float3 n, float3 s, float3 t)
        {
            float3 tan = s - n * math.dot(n, s);
            float l = math.length(tan);
            if (!(l > 1e-6f) || !math.isfinite(l))
            {
                float3 a = math.abs(n.x) < 0.9f ? new float3(1f, 0f, 0f) : new float3(0f, 0f, 1f);
                return new float4(math.normalizesafe(a - n * math.dot(n, a), new float3(1f, 0f, 0f)), 1f);
            }
            tan /= l;
            return new float4(tan, math.dot(math.cross(n, tan), t) < 0f ? -1f : 1f);
        }

        /// <summary>The tangents of a mesh (the first <paramref name="vertices"/> of the arrays, every triangle of <paramref name="tri"/>)
        /// and its bounds. The managed twin of the game's Burst job (the host's test and its timing).</summary>
        public static float4[] Tangents(float3[] pos, float3[] nrm, float2[] uv, int[] tri, int vertices, out float3 min, out float3 max)
        {
            var s = new float3[vertices];
            var t = new float3[vertices];
            for (int i = 0; i + 2 < tri.Length; i += 3)
            {
                int a = tri[i], b = tri[i + 1], c = tri[i + 2];
                TriangleTangent(pos[a], pos[b], pos[c], uv[a], uv[b], uv[c], out float3 ds, out float3 dt);
                s[a] += ds; s[b] += ds; s[c] += ds;
                t[a] += dt; t[b] += dt; t[c] += dt;
            }
            var tan = new float4[vertices];
            min = new float3(float.MaxValue);
            max = new float3(float.MinValue);
            for (int i = 0; i < vertices; i++)
            {
                tan[i] = VertexTangent(nrm[i], s[i], t[i]);
                min = math.min(min, pos[i]);
                max = math.max(max, pos[i]);
            }
            return tan;
        }

        /// <summary>The top triangles of a plan (every surface, no skirt) as one flat (a, e, b) list: what the sag check walks.</summary>
        public static int[] TopTriangles(RibbonPlan p)
        {
            if (p == null || p.Tri == null)
                return new int[0];
            var top = new List<int>(p.TopTriangles * 3);
            foreach (int[] t in p.Tri)
                for (int i = 0; i + 2 < t.Length; i += 3)
                    if (t[i] < p.SkirtStart && t[i + 1] < p.SkirtStart && t[i + 2] < p.SkirtStart)
                    {
                        top.Add(t[i]); top.Add(t[i + 1]); top.Add(t[i + 2]);
                    }
            return top.ToArray();
        }

        /// <summary>How far each corner of one top triangle must rise (m, 0 or more) so that the triangle clears the terrain by
        /// SagClearanceM at its probe points: the quarters of each edge (both of its corners) and the centroid (all three). Corners at plan
        /// a, e, b with heights ya, ye, yb (terrain + lift).</summary>
        public static float3 SagNeed<T>(ref T terrain, float2 a, float2 e, float2 b, float ya, float ye, float yb) where T : struct, ITerrainHeight
        {
            float na = 0f, ne = 0f, nb = 0f;
            EdgeNeed(ref terrain, a, e, ya, ye, ref na, ref ne);
            EdgeNeed(ref terrain, e, b, ye, yb, ref ne, ref nb);
            EdgeNeed(ref terrain, b, a, yb, ya, ref nb, ref na);
            float c = terrain.Height((a + e + b) * (1f / 3f)) + SagClearanceM - (ya + ye + yb) * (1f / 3f);
            return math.max(new float3(na, ne, nb), c);
        }

        private static void EdgeNeed<T>(ref T terrain, float2 p, float2 q, float yp, float yq, ref float np, ref float nq) where T : struct, ITerrainHeight
        {
            for (int k = 1; k <= 3; k++)
            {
                float u = 0.25f * k;
                float need = terrain.Height(math.lerp(p, q, u)) + SagClearanceM - math.lerp(yp, yq, u);
                np = math.max(np, need);
                nq = math.max(nq, need);
            }
        }

        /// <summary>The sag raise per vertex (host form of TrailRibbonSystem's jobs): <paramref name="y"/> = each vertex's height (terrain
        /// + lift), <paramref name="top"/> = TopTriangles. Each vertex rises by the largest need of its triangles, capped at SagMaxM.</summary>
        public static float[] SagRaise<T>(RibbonPlan p, int[] top, float[] y, ref T terrain) where T : struct, ITerrainHeight
        {
            var raise = new float[y.Length];
            for (int i = 0; i + 2 < top.Length; i += 3)
            {
                int a = top[i], e = top[i + 1], b = top[i + 2];
                float3 n = SagNeed(ref terrain, p.Xz[a], p.Xz[e], p.Xz[b], y[a], y[e], y[b]);
                raise[a] = math.max(raise[a], n.x);
                raise[e] = math.max(raise[e], n.y);
                raise[b] = math.max(raise[b], n.z);
            }
            for (int i = 0; i < raise.Length; i++)
                raise[i] = math.min(raise[i], SagMaxM);
            return raise;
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
            surface == SurfaceIcy ? 0.7f : surface == SurfacePacked ? 0.2f : surface == SurfaceDebris ? AvalancheLookRules.ScourSmoothness : 0.25f;   // r21: the slide surface is the scoured bed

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
