// The trail ribbon's layout and textures. Pure (Unity.Mathematics only), so tests/TrailBatch lays ribbons and writes the texture previews
// headless (TB-R*). TrailRibbonSystem samples the terrain under the plan (a Burst job) and turns it into a mesh with one submesh per surface.
// Each cell has one opaque base surface; chop and ice are patches cut along the state field's band lines, never per 10 m segment.
// Engine notes: EngineNotes/TrailRibbonRules.md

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
        public float[] State;          // per grid vertex: the surface state (TrailRibbonRules.StateValue: under 1 base, 1-2 chop, 2+ ice)
        public float ExtendStartM, ExtendEndM;   // a joined end laid this much past the trail's end (the plan's arc starts ExtendStartM early)
        public byte[] Cell;            // (Rows - 1) x (Cols - 1): the cell's BASE surface (Groomed or Natural; chop and ice patches are
                                       // in Tri, banded by State), or Hole (nothing of the cell draws);
                                       // a cell the debris line splits is Debris when its corners' mean debris field is 0 or more
        public byte[] Part;            // per cell: 0 nothing drawn, 1 clipped by the outline or split by the debris line, 2 whole
        public int[][] Tri;            // per surface: triangles in the (a, e, b) winding (TrailRibbonRules.Triangles flips them)
        public float LengthM;
        public int Holes, Clipped;
        public int SplitStart, SplitPoints;                  // vertex range of the split points (after the grid): the debris line and the
                                                             // state bands' lines inside the drawn area
        public int OutlineStart, OutlinePoints, SkirtStart;   // vertex ranges: outline [OutlineStart, +OutlinePoints), skirts after
        public int OutlineSegments, TopTriangles;
        public int[] Segments;         // outline segments as (from, to) vertex pairs, in the clipped polygon order (the (a, e, b) winding)
        public float[] SagCap;         // per vertex: the most the sag check may raise it (SagCapAt of its outline field; SagEdgeCapM on
                                       // the outline, 0 on the skirts: a raise never lifts the drawn edge into a slab with a step)

        public int GridVertices => Rows * Cols;
        public int CellIndex(int row, int col) => row * (Cols - 1) + col;
    }

    /// <summary>What the ribbon reads of one segment: depth, ice, the groomed base and the wear.</summary>
    internal struct RibbonSegment
    {
        public float DepthM;
        public bool Icy;
        public bool Groomed;   // the base: corduroy (a groomed trail the groomer has worked), else natural snow
        public float Wear;     // 0..1: the share of the surface skiers have chopped up (WearShare); drawn as Packed patches
    }

    /// <summary>One end of a ribbon where it joins another trail: the end reaches ExtendM past the trail's end into the
    /// neighbor, square, with no inset taper and no lift taper. Yield: this trail's surface ranks lower (natural into groomed), so in
    /// the neighbor's corridor it sinks under the neighbor; Win: it ranks higher and rises over the neighbor's top (NeighborTopM).
    /// The neighbor near the join is a straight line in the end's own frame (JoinEnd): its signed distance from the neighbor's spine is
    /// NeighborS0 + NeighborPerX x (m past this trail's end, outward) + NeighborPerOff x (m right of this trail's point order), so the
    /// lift needs no managed shape and runs in Burst (the skiers read the same end). Default: not joined.</summary>
    internal struct RibbonEnd
    {
        public bool Joined;
        public float ExtendM;
        public bool Yield, Win;
        public float NeighborTopM;
        public float NeighborHalfM;
        public float NeighborS0, NeighborPerX, NeighborPerOff;
        public float NeighborNowM;     // the neighbor's top where the end lands, now (the skiers stand on the higher ribbon; 0 unknown)
    }

    /// <summary>What the per-vertex lift needs of a whole ribbon (TrailRibbonRules.LiftAt): the trail's own length, the joined ends'
    /// extensions, the round ends' radii, the fray length, the ends and the seed. Burst-safe: SkierRibbonRules carries one per spine.</summary>
    internal struct RibbonFrame
    {
        public uint Seed;
        public float LenM;              // the trail's own arc length
        public float Ext0, Ext1;        // joined ends laid this much longer (0: not joined)
        public float Cap0, Cap1;        // the round ends' radii (EndCapRadius over the laid length)
        public bool Tube0, Tube1;       // a short wide trail: the caps' tangent band
        public float FrayM;             // a free end dissolves over this
        public float Show;              // 1 drawn, 0 hidden; between, the snow dissolves into patches (a trail closed for lack of snow)
        public float Melt;              // 0..1 the melt look (TrailSnowRules.MeltStepped): the walls recede and fray in patches, wet snow
        public RibbonEnd End0, End1;

        public float LaidM => LenM + Ext0 + Ext1;
    }

    internal static class TrailRibbonRules
    {
        // Surface ids are submesh indices and material slots; Natural comes last (never renumber: the slide code names the others)
        public const byte SurfaceGroomed = 0, SurfacePacked = 1, SurfaceIcy = 2, SurfaceDebris = 3, SurfaceNatural = 4, Hole = 255;
        public const int Surfaces = 5;

        /// <summary>What a ribbon draws of its natural snow. Sheet: the Natural surface (a groomed trail's or cat track's segments the
        /// groomer has not worked yet, once it has worked any). None: a natural trail, or a groomed one or cat track before its first
        /// pass, shows the game's own snow, only a slide's bed draws. Made snow where the game's snow is gone draws the Sheet too
        /// (OwnSnow).</summary>
        public const byte NaturalSheet = 0, NaturalNone = 1;

        /// <summary>The natural look of a trail kind: natural trails None, every other kind Sheet.</summary>
        public static byte NaturalLookOf(byte kind) => kind == TrailRules.TrailNatural ? NaturalNone : NaturalSheet;

        /// <summary>The natural look of a trail with its snow: a groomed trail or cat track with no snow of its own to show (<paramref
        /// name="ownSnow"/> false) shows the game's snow, as a natural trail does (None), until its
        /// first pass; else NaturalLookOf. A cat track needs no grooming shed for that pass.</summary>
        public static byte NaturalLookOf(byte kind, bool ownSnow) =>
            (kind == TrailRules.TrailGroomed || kind == TrailRules.TrailCatTrack) && !ownSnow ? NaturalNone : NaturalLookOf(kind);

        /// <summary>True when a groomer has worked any segment of the model (a grooming stamp, SkiTrailSnow.m_GroomFrame != 0). False for no
        /// model (a trail drawn since the snow system's last pass).</summary>
        public static bool GroomedOnce(TrailSnowModel m)
        {
            if (m == null || m.GroomFrame == null)
                return false;
            for (int i = 0; i < m.Count; i++)
                if (m.GroomFrame[i] != 0)
                    return true;
            return false;
        }

        /// <summary>True when a groomed trail or cat track draws its own snow: a groomer has worked it, or its made snow lies where the game's
        /// snow is gone (TrailSnowRules.MadeShowsNext).</summary>
        public static bool OwnSnow(TrailSnowModel m) => m != null && (m.MadeShows || GroomedOnce(m));

        /// <summary>True when a ribbon in this natural look has nothing to draw: None with no slide on the trail.</summary>
        public static bool DrawsNothing(byte natural, bool slide) => natural == NaturalNone && !slide;

        /// <summary>True for a kind that never has a ribbon: a bowl shows the game's own snow, and its slide draws every part itself
        /// (AvalancheLookRules.Curb with no trail under the bed, and Pile).</summary>
        public static bool NoRibbon(byte kind) => kind == TrailRules.TrailBowl;

        /// <summary>The drawn area of a ribbon in None (m inside, positive draws): a slide's bed (<paramref name="debrisM"/>,
        /// AvalancheLookRules.Distance), else nothing.</summary>
        public static float BareField(float debrisM) => math.max(-FarM, debrisM);

        // ---- tuning
        public const float RowStepM = 2f;
        public const float MaxColumnSpacingM = 2.5f;
        public const int MinColumns = 5, MaxColumns = 41;
        public const int MaxRows = 8192;               // 16 km at 2 m: a guard
        public const float EdgeLiftM = 0.05f;          // at the drawn outline (the skirt hides the step to the wall)
        public const float BaseLiftM = 0.10f;          // the middle of a trail with no snow depth
        public const float DepthLiftPerM = 0.12f, MaxDepthLiftM = 0.15f;
        public const float FeatherM = 4f;              // the lift rises from EdgeLiftM over this inside the outline (shorter reads as a lip)
        public const float EndTaperM = 6f;             // the lift tapers to EdgeLiftM over this at each end
        public const float KeepClearPadM = 2f;         // the lift falls to EdgeLiftM within the radius plus this; nothing draws inside the radius
        // ---- the outline (smooth, wobbling, never a cell staircase)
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
        public const float DiagonalErrorM = 0.25f;     // a cell takes its other diagonal when the default misses a round hole's center by more
        public const float CornerRoundM = 3f;          // where a wall meets an end the outline rounds over about this
        internal const float FarM = 1e6f;
        private const float FieldSnapM = 0.01f, DebrisSnapM = 0.02f;
        public const float PatchyFullM = 0.30f;        // the 1.0.x keep bar: full cover from here
        public const float PatchyNoneM = 0.03f;        // nothing under this
        // ---- the surface state field: wear and ice draw as patches with wavy edges, never per 10 m segment across the trail
        public const float WearPatchFromPermille = 150f; // skier chop starts to show from this wear (permille; TrailSnowRules wear)
        public const float WearPatchFullPermille = 800f; // and covers the whole surface here (the 1.0.x switch at 400 now shows ~40 %)
        public const float IcyFullShare = 0.9f;          // an icy segment shows ice on this share (a few snow patches stay: natural, readable)
        public const float StateBlendM = 5f;             // the wear and ice shares blend over +-this along the spine between 10 m segments
        public const float WearStretch = 2.6f;           // the chop patches run this much longer along the trail (skier lanes; shorter patches read as round stickers)
        /// <summary>The chop and ice noise lattices turn this far (radians) against the trail's own axes, so a patch never follows
        /// the square lattice (axis-aligned value noise drew near-rectangular blobs, "camouflage stickers" at 1400 on a busy run).</summary>
        public const float StateNoiseTurnRad = 0.6f;
        /// <summary>The chop share leans to the middle of the trail, where skiers carve (CenterLean with this gain; the trail's chop
        /// share is kept, the edges keep their corduroy longest).</summary>
        public const float WearCenterGain = 0.35f;
        public const float StateWarpM = 6f;              // the shares are read up to +-this along the spine, varying across the trail (a
        public const float StateWarpWaveM = 7f;          // wave of about this across): an icy stretch's ends meander, not one row across
        public const float StateSnap = 0.01f;            // a state value stays this far off a band's threshold (no 0-area split)
        // ---- joins
        public const float JoinReachM = 6f;              // an end within this of another trail's wall (or inside it) joins it
        public const float JoinOverlapM = 3f;            // a joined end reaches at least this far past the neighbor's wall
        public const float JoinMinExtendM = 2f;          // and at least this far past its own end (end to end: both ends overlap)
        public const float JoinMaxExtendM = 12f;
        public const float JoinInsetTaperM = 8f;         // the wall inset grows from 0 at a joined end over this
        public const float JoinWinM = 0.02f;             // a winning end rises this far over the neighbor's top in its corridor
        public const float JoinYieldLiftM = 0.04f;       // a yielding end sinks to this in the neighbor's corridor (under its edge lift)
        // ---- unjoined ends: the last EndFrayM dissolve into patches like thin snow (no round blob)
        public const float EndFrayM = 9f, EndFrayCoverMin = 0.3f, EndFrayNoiseScale = 2f;
        // ---- the skirt: an apron out and down, lit like the top
        public const float SkirtOutM = 1.0f;           // a 19 degree shoulder; under half a meter the fold reads as a curb
        public const float TileM = 11.2f;              // two groomer passes of 5.6 m
        public const float NaturalTileScale = 0.25f;   // natural snow and chop tile 4 x TileM (44.8 m): no visible repeat from 50-300 m
        public const float GroovePitchM = 0.35f;
        /// <summary>The snow albedo (LINEAR) that renders like vanilla's terrain snow in the same light. Measured on in-game
        /// shots (box means): the old ribbon showed R:G:B 1.03:1.03:1, vanilla snow 0.88-0.96:0.98-1.0:1 at about the
        /// same brightness. Every snow surface's texture mean is this (the corduroy's grooves and the chop shade around it). The
        /// bridge check measures the ribbon against vanilla and tunes this one value.</summary>
        public static readonly float3 SnowLinear = new float3(0.60f, 0.695f, 0.80f);
        /// <summary>The groomed corduroy's mean (LINEAR): SnowLinear x GroomedGain, the same hue. Fresh corduroy is the brightest
        /// snow on the hill; at SnowLinear the groomed trail read as flat gray paint next to vanilla's sparkling snow (overcast and
        /// sun). Natural snow keeps SnowLinear (it meets vanilla's snow at the wall), chop SnowLinear x ChopShade. A warmer corduroy
        /// (1.10:1.08:1.05) read tan at dusk and in storm light, and a 12 % chop step read as a sticker: a 6 % step, one hue.</summary>
        public static readonly float3 GroomedLinear = SnowLinear * GroomedGain;
        public const float GroomedGain = 1.06f;
        /// <summary>The chop's mean against SnowLinear.</summary>
        public const float ChopShade = 1.0f;
        /// <summary>The groomer passes across the corduroy tile (two of 5.6 m in TileM) alternate +-PassShade in brightness, as two
        /// lanes of fresh corduroy catch the light differently, with a PassSeamM wide seam PassSeamShade darker where they overlap. At
        /// +-0.8 % the passes vanished past 100 m; a hard square stripe read as striped fabric, so the steps are soft (PassEdgeM).</summary>
        public const float PassShade = 0.018f, PassSeamShade = 0.03f, PassSeamM = 0.25f, PassEdgeM = 0.6f;
        public static readonly float3 IceLinear = new float3(0.30f, 0.38f, 0.48f);   // ~0.6 in sRGB, blue-gray: reads as ice, not as snow
        public const float DebrisAlbedoMean = 0.72f;   // dirt
        public const float DebrisLiftMinM = 0.2f, DebrisLiftMaxM = 1.2f;   // over the packed lift, a lumpy field
        public const int DebrisRampRows = 2;           // rows at each end of a column's span that ramp the lift (2 m a row)
        public const float DebrisTongueRows = 3f;      // the toe runs up to this many rows further in the middle of the trail
        public const float DebrisGapShare = 0.04f;     // a share of the span left empty (smooth blobs, not cells)
        public const float DebrisGapCellM = 16f;       // at most one gap per square this size (its center in the middle half)
        public const float DebrisGapRadiusMinM = 2.2f, DebrisGapRadiusMaxM = 3f;   // a gap's radius (wobbles +-DebrisGapWobble; under 2.2 m the grid draws it as a chord polygon)
        public const float DebrisGapWobble = 0.15f;
        public const float DebrisGapMarginM = 2.5f;    // a gap lies wholly this far inside the span and the drawn wall
        public const float DebrisEdgeWobbleM = 8f;     // the span ends' noise wavelength across the trail
        public const float DebrisJitter = 0.15f;       // a vertex moves at most this share of a cell each way (a third could fold a triangle; no fold needs under 1/6)
        public const float DebrisSpillM = 0.5f;        // on bare ground the drawn debris stops this far inside its line (no sliver)
        public const int DebrisBlocksLarge = 5, DebrisBlocksSmall = 13;   // block cells per tile (2.2 m and 0.86 m across)
        public const float DebrisSideMinM = 1.5f, DebrisSideMaxInsetM = 4.5f;  // the debris sides stay this far inside the walls (DebrisSide)
        public const float DebrisSideWobbleM = 22f;    // the sides' long wave along the spine (the short one is 0.55 of it)
        public const float DebrisSideHalfShare = 0.3f; // a side inset never takes more than this share of the half width
        public const float DebrisToeBackShare = 0.25f, DebrisToeBackSpanShare = 0.35f;   // the toe's pull-back at the walls (DebrisSpan)
        public const float DebrisRoundM = 5f;          // where the toe or the head meets a side the outline rounds over about this

        /// <summary>The column count for a trail whose widest point is <paramref name="maxWidthM"/>.</summary>
        public static int Columns(float maxWidthM) =>
            math.clamp((int)math.ceil(math.max(0f, maxWidthM) / MaxColumnSpacingM) + 1, MinColumns, MaxColumns);

        /// <summary>Lays the ribbon on <paramref name="s"/>. <paramref name="segment"/> gives the segment state at an arc length (m);
        /// <paramref name="keepClear"/>: points (x, z) and radii (w) the ribbon stays off. Deterministic for a seed (the hash).</summary>
        public static RibbonPlan Lay(TrailShape s, Func<float, RibbonSegment> segment, float3[] keepClear, uint seed) =>
            Lay(s, segment, keepClear, seed, true, default(SlideLook));

        /// <summary>Lay with a slide's debris span: <paramref name="debris"/> = (from, to) in m along the spine; to at or under
        /// from = none.</summary>
        public static RibbonPlan Lay(TrailShape s, Func<float, RibbonSegment> segment, float3[] keepClear, uint seed, float2 debris) =>
            Lay(s, segment, keepClear, seed, true, SlideLook.Of(debris.x, debris.y));

        /// <summary>Lay with a slide (AvalancheLookRules; the motion's ShownToM, the kind and the dirt accent ride in it).</summary>
        public static RibbonPlan Lay(TrailShape s, Func<float, RibbonSegment> segment, float3[] keepClear, uint seed, SlideLook slide) =>
            Lay(s, segment, keepClear, seed, true, slide);

        public static RibbonPlan Lay(TrailShape s, Func<float, RibbonSegment> segment, float3[] keepClear, uint seed, bool prefilter) =>
            Lay(s, segment, keepClear, seed, prefilter, default(SlideLook));

        public static RibbonPlan Lay(TrailShape s, Func<float, RibbonSegment> segment, float3[] keepClear, uint seed, bool prefilter, float2 debris) =>
            Lay(s, segment, keepClear, seed, prefilter, SlideLook.Of(debris.x, debris.y));

        /// <summary>Lay with the keep-clear points tested per row only when they can reach it (<paramref name="prefilter"/>, the build) or
        /// against every vertex and cell (false: the reference the host compares with, TB-R9). Both give the same plan: a point farther from
        /// a row's center than the row's half width + RowStepM + its radius + KeepClearPadM touches no vertex or cell of that row.</summary>
        public static RibbonPlan Lay(TrailShape s, Func<float, RibbonSegment> segment, float3[] keepClear, uint seed, bool prefilter, SlideLook slide) =>
            Lay(s, segment, keepClear, seed, prefilter, slide, default(RibbonEnd), default(RibbonEnd));

        /// <summary>Lay with the trail's joins: <paramref name="end0"/> at the start, <paramref name="end1"/> at the end
        /// (JoinsOf finds them). A joined end is laid ExtendM longer; every lookup along the trail (segments, slide, noise, UVs) keeps the
        /// trail's own arc length, so a join never moves the look of the rest. <paramref name="flatTopM"/> over 0: the interior lift is this
        /// (plus the seed's bias) whatever the depth (a base runout, BaseApronRules). <paramref name="clip"/>: a signed distance to more
        /// obstacles (negative inside), holes like the keep-clear circles. <paramref name="natural"/>: NaturalNone lays a natural trail
        /// over the game's snow (BareField: only a slide's bed, at the edge lift: no Natural surface, no wall).</summary>
        public static RibbonPlan Lay(TrailShape s0, Func<float, RibbonSegment> segment, float3[] keepClear, uint seed, bool prefilter, SlideLook slide,
                                     RibbonEnd end0, RibbonEnd end1, float show = 1f, float melt = 0f, float flatTopM = 0f,
                                     Func<float2, float> clip = null, byte natural = NaturalSheet)
        {
            var p = new RibbonPlan();
            if (s0 == null || s0.Count < 2)
                return p;
            float ext0 = end0.Joined ? math.max(0f, end0.ExtendM) : 0f, ext1 = end1.Joined ? math.max(0f, end1.ExtendM) : 0f;
            TrailShape s = Extended(s0, ext0, ext1);
            float[] arc = TrailRules.Arc(s.Pos);
            float len = arc[arc.Length - 1];
            if (!(len - ext0 - ext1 >= 4f))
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
            var atT = new float[rows];      // the trail's own arc length (the laid one less the start's extension)
            var wearS = new float[rows];    // the wear share and the ice share, blended over +-StateBlendM
            var iceS = new float[rows];
            float len0 = len - ext0 - ext1;
            Func<float, RibbonSegment> segAt = d => segment != null ? segment(math.clamp(d, 0f, len0)) : new RibbonSegment { DepthM = 1f, Groomed = true };
            for (int k = 0; k < rows; k++)
            {
                float d = len * k / (rows - 1);
                at[k] = d;
                atT[k] = d - ext0;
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
                seg[k] = segAt(atT[k]);
                fwd[k] = t;
                // the shares blend across segment borders (a triangle filter), so the patches' noise threshold draws a wavy border
                float w = 0f, ic = 0f;
                for (int j2 = -2; j2 <= 2; j2++)
                {
                    RibbonSegment sj = j2 == 0 ? seg[k] : segAt(atT[k] + j2 * 0.5f * StateBlendM);
                    float wt = 3 - math.abs(j2);
                    bool snow = sj.DepthM >= TrailSnowRules.BareDepthM;
                    w += wt * (snow ? math.saturate(sj.Wear) : 0f);
                    ic += wt * (snow && sj.Icy ? 1f : 0f);
                }
                wearS[k] = w / 9f;
                iceS[k] = ic / 9f;
            }
            bool hasDebris = slide.Any;
            SlideField slideField = hasDebris && slide.Shape != null ? new SlideField(slide) : null;   // the slide runs its own way
            bool bare = natural != NaturalSheet;
            // the keep-clear points that can reach each row (rows x points, not vertices x points); null = test them all
            int[] candStart = null, cand = null;
            if (prefilter && keepClear != null && keepClear.Length > 0)
                RowCandidates(keepClear, center, half, rows, out candStart, out cand);
            // vertices: position, lift, UV, the outline field and (a slide) the debris field
            var grid = rows * cols;
            var field = new float[grid];
            float[] dField = hasDebris ? new float[grid] : null;
            var hole = new float[grid];                                   // the round-hole terms (keep-clear, debris gaps) per vertex
            var state = new float[grid];                                  // the surface state field (StateValue): bands 0 base, 1 chop, 2 ice
            float bias = OverlapBias(seed);
            // the per-vertex lift and outline terms (walls, round or joined ends, fray, thin snow) are LiftAt's: the skiers stand on the
            // same function (SkierRibbonRules)
            RibbonFrame frame = FrameOf(len0, half[0], half[rows - 1], seed, end0, end1, show, melt);
            for (int k = 0; k < rows; k++)
            {
                float depthLift = math.min(MaxDepthLiftM, DepthLiftPerM * math.max(0f, seg[k].DepthM));
                float cover = Cover(seg[k].DepthM);
                int c0 = candStart != null ? candStart[k] : 0, c1 = candStart != null ? candStart[k + 1] : 0;
                for (int c = 0; c < cols; c++)
                {
                    float u = (float)c / (cols - 1);
                    float off = math.lerp(-half[k], half[k], u);
                    float atV = at[k], offV = off, atTV = atT[k];
                    float fDeb = -FarM, bed = 0f;
                    float2 q = center[k] + right[k] * offV + fwd[k] * (atV - at[k]);
                    if (hasDebris)
                    {
                        // the slid area (start zone, track, deposit) is one flat bed in the ribbon; the crown, the flanks and the
                        // debris itself are relief over it (AvalancheLookRules). No jitter, no lumps and no gaps here.
                        fDeb = slideField != null ? slideField.At(q) : AvalancheLookRules.Distance(atTV, offV, half[k], slide, seed);
                        bed = Smooth(math.saturate(0.5f + fDeb / AvalancheLookRules.BedBlendM));
                    }
                    // over the game's snow the marks lie at the edge lift: no wall where they end
                    float snowTop = bare ? EdgeLiftM : BaseLiftM + depthLift;
                    float top = (flatTopM > 0f ? flatTopM : math.lerp(snowTop, AvalancheLookRules.BedLiftM, bed)) + bias;
                    // a slide draws over thin snow and bare ground too (the slide line, DebrisSpillM in)
                    float lift = LiftAt(frame, top, cover, half[k], offV, atTV, hasDebris ? fDeb - DebrisSpillM : -FarM, out float fShape, out float fCover);
                    float rw = k + StateWarp(atTV, offV, seed) / RowStepM;
                    float iceV = RowLerp(iceS, rw) * IcyFullShare - IceNoise(atTV, offV, seed);
                    float wearV = CenterLean(RowLerp(wearS, rw), 2f * u - 1f, WearCenterGain) - WearNoise(atTV, offV, seed);
                    float st = StateValue(iceV, wearV);
                    float keep = candStart != null ? KeepFactor(q, keepClear, cand, c0, c1) : KeepFactor(q, keepClear);
                    // the keep-clear term on the final (jittered) position, so a circle stays round inside a slide too
                    float fKeep = candStart != null ? KeepDistance(q, keepClear, cand, c0, c1) : KeepDistance(q, keepClear);
                    if (clip != null)
                    {
                        float fClip = clip(q);
                        fKeep = math.min(fKeep, fClip);
                        keep = math.min(keep, math.saturate(fClip / KeepClearPadM));
                    }
                    float fv = SmoothMin(fShape, fKeep, CornerRoundM);
                    fv = math.min(fv, fCover);
                    if (bare)
                        fv = math.min(fv, BareField(hasDebris ? fDeb : -FarM));
                    int vi = k * cols + c;
                    // pushed FieldSnapM off the zero, keeping its side (as dField): a vertex within a hair of the zero made two split
                    // points a hair apart on two of its edges, the sliver between them (under 1e-6 m2) dropped out and left a crack. A
                    // steep field (the melt fray) put the hair at 1e-4 m.
                    field[vi] = fv >= 0f ? math.max(fv, FieldSnapM) : math.min(fv, -FieldSnapM);
                    hole[vi] = fKeep;
                    if (hasDebris)
                    {
                        // pushed DebrisSnapM off the zero, keeping its side: a crossing within a hair of a grid point made two split
                        // points on two edges of that point, and the sliver between them (under 1e-6 m2) dropped out and left a crack
                        // in None only the slide draws: all of it is bed, no snow side to split off
                        dField[vi] = fDeb >= 0f || natural == NaturalNone ? math.max(fDeb, DebrisSnapM) : math.min(fDeb, -DebrisSnapM);
                    }
                    p.Xz[vi] = q;
                    p.Lift[vi] = EdgeLiftM + (lift - EdgeLiftM) * keep;
                    p.Uv[vi] = new float2(off / TileM, atTV / TileM);
                    state[vi] = st;
                }
            }
            // cells: a base surface each, then both triangles clipped at the outline field's zero, split at the debris field's zero and
            // banded by the state field (chop and ice patches)
            var o = new Outline(p.Xz, p.Lift, p.Uv, field, dField, state, grid, bare ? SurfaceNatural : -1);
            p.Part = new byte[p.Cell.Length];
            for (int k = 0; k < rows - 1; k++)
            {
                bool thinFirst = seg[k].DepthM <= seg[k + 1].DepthM;
                RibbonSegment sg = thinFirst ? seg[k] : seg[k + 1];   // the thinner row decides
                RibbonSegment other = thinFirst ? seg[k + 1] : seg[k];
                for (int c = 0; c < cols - 1; c++)
                {
                    int ci = p.CellIndex(k, c);
                    byte surface = BaseOf(sg);         // chop and ice come from the state field, per vertex
                    if (surface == Hole)
                        surface = BaseOf(other);   // a cell between a bare and a covered row: the field draws its wavy line
                    if (surface == Hole && hasDebris)
                        surface = SurfaceNatural;     // bare under a slide: only the debris side draws (the field stops short of the line)
                    int part = 0;
                    int a = k * cols + c, b = a + 1, e = a + cols, f = e + 1;
                    if (surface != Hole)
                    {
                        // near a round hole (a keep-clear circle) cut the cell along the diagonal that best matches the hole
                        // field at its center: the other one can run a chord through a small circle and dent it
                        bool other2 = false;
                        if (math.min(math.min(hole[a], hole[b]), math.min(hole[e], hole[f])) < CornerRoundM)
                        {
                            float2 qc = 0.25f * (p.Xz[a] + p.Xz[b] + p.Xz[e] + p.Xz[f]);
                            float hc = candStart != null ? KeepDistance(qc, keepClear, cand, candStart[k], candStart[k + 1]) : KeepDistance(qc, keepClear);
                            if (clip != null)
                                hc = math.min(hc, clip(qc));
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
            p.State = state;
            p.ExtendStartM = ext0;
            p.ExtendEndM = ext1;
            return p;
        }

        /// <summary>The shape laid for a trail with joined ends: the end points pushed out along the end's direction by
        /// <paramref name="ext0"/> / <paramref name="ext1"/> (a new first / last point, the end's width). The shape itself when neither.</summary>
        public static TrailShape Extended(TrailShape s, float ext0, float ext1)
        {
            if (!(ext0 > 1e-3f) && !(ext1 > 1e-3f))
                return s;
            int n = s.Count, add0 = ext0 > 1e-3f ? 1 : 0, add1 = ext1 > 1e-3f ? 1 : 0;
            var x = new TrailShape(n + add0 + add1);
            Array.Copy(s.Pos, 0, x.Pos, add0, n);
            Array.Copy(s.Width, 0, x.Width, add0, n);
            Array.Copy(s.Flags, 0, x.Flags, add0, n);
            if (add0 == 1)
            {
                x.Pos[0] = s.Pos[0] - EndDirection(s, 0) * ext0;
                x.Width[0] = s.Width[0];
                x.Flags[0] = s.Flags[0];
            }
            if (add1 == 1)
            {
                x.Pos[n + add0] = s.Pos[n - 1] - EndDirection(s, 1) * ext1;
                x.Width[n + add0] = s.Width[n - 1];
                x.Flags[n + add0] = s.Flags[n - 1];
            }
            return x;
        }

        /// <summary>The unit direction INTO the trail at end <paramref name="end"/> (0 start, 1 end): over the first (last) 6 m of the
        /// spine, so one short last step does not tip it.</summary>
        public static float2 EndDirection(TrailShape s, int end)
        {
            float[] arc = TrailRules.Arc(s.Pos);
            float len = arc[arc.Length - 1];
            float2 a = end == 0 ? s.Pos[0] : s.Pos[s.Count - 1];
            float2 b = TrailRules.PointAt(s.Pos, arc, end == 0 ? math.min(len, 6f) : math.max(0f, len - 6f));
            float2 d = b - a;
            float l = math.length(d);
            return l > 1e-4f ? d / l : new float2(0f, 1f);
        }

        /// <summary>The surface state at a vertex from the ice term (share x IcyFullShare less the ice noise) and the wear term (share
        /// less the chop noise): 2 and over = ice, 1 to 2 = chop (Packed), under 1 = the base. StateSnap keeps every value off a threshold.</summary>
        public static float StateValue(float ice, float wear)
        {
            if (ice > 0f)
                return 2f + math.max(ice, StateSnap);
            if (wear > 0f)
                return 1f + math.clamp(wear, StateSnap, 1f - StateSnap);
            return 1f + math.min(wear, -StateSnap);
        }

        /// <summary>How far along the spine (m, +-StateWarpM) a vertex reads the wear and ice shares: the thin-snow noise (uniform, so
        /// the whole range shows) squeezed to waves of about StateWarpWaveM across the trail and stretched 3x along it, so a stretch's
        /// border meanders across the trail instead of following a row.</summary>
        public static float StateWarp(float atM, float offM, uint seed) =>
            (2f * PatchNoise(atM / 3f, offM * (PatchCellM / StateWarpWaveM), seed ^ 0x5A17u) - 1f) * StateWarpM;

        /// <summary>A per-row array read at a fractional row (linear, clamped to the ends).</summary>
        public static float RowLerp(float[] a, float r)
        {
            r = math.clamp(r, 0f, a.Length - 1);
            int i = math.min((int)r, a.Length - 2);
            return i < 0 ? a[0] : math.lerp(a[i], a[i + 1], r - i);
        }

        /// <summary>The chop noise: the thin-snow noise (uniform 0..1) stretched WearStretch along the trail (skier lanes).</summary>
        public static float WearNoise(float atM, float offM, uint seed) => TurnedNoise(atM / WearStretch, offM, StateNoiseTurnRad, seed ^ 0x3A7Eu);

        /// <summary>The ice noise: the thin-snow noise on its own seed (ice patches 6-15 m across).</summary>
        public static float IceNoise(float atM, float offM, uint seed) => TurnedNoise(atM, offM, -StateNoiseTurnRad, seed ^ 0x1CE5u);

        /// <summary>The thin-snow noise read on a lattice turned <paramref name="turnRad"/> against (along, across): the stretch above is
        /// applied first, so a patch is long along the fall line but its sides follow no lattice row.</summary>
        public static float TurnedNoise(float aM, float bM, float turnRad, uint seed)
        {
            math.sincos(turnRad, out float sn, out float cs);
            return PatchNoise(aM * cs - bM * sn, aM * sn + bM * cs, seed);
        }

        /// <summary>A share (0..1) leaned to the middle of a trail at <paramref name="u"/> across (-1..1, wall to wall): + a (1 - 3 u^2),
        /// mean 0 over the width, a = <paramref name="gain"/> x 4 s (1 - s) but never so much that the middle passes 1 or a wall drops under
        /// 0. Against a uniform noise the drawn (or chopped) area is the share's, exactly; a share of 0 or 1 stays as it is.</summary>
        public static float CenterLean(float share, float u, float gain)
        {
            if (!(share > 0f) || share >= 1f || !(gain > 0f))
                return share;
            u = math.clamp(u, -1f, 1f);
            float a = math.min(gain * 4f * share * (1f - share), math.min(0.5f * share, 1f - share));
            return share + a * (1f - 3f * u * u);
        }

        /// <summary>The fray of an unjoined end (m inside, negative = not drawn): the cover falls from 1.5 at <paramref name="frayM"/> from
        /// the end to EndFrayCoverMin at the end, against a finer thin-snow noise, so the end dissolves into patches like thin snow.</summary>
        public static float FrayField(float endD, float frayM, float atM, float offM, uint seed)
        {
            float t = math.saturate(endD / math.max(1e-3f, frayM));
            float cover = math.lerp(EndFrayCoverMin, 1.5f, Smooth(t));
            float n = math.max(1e-3f, PatchNoise(atM * EndFrayNoiseScale, offM * EndFrayNoiseScale, seed ^ 0xF7A1u));
            return (cover - n) * PatchScaleM / EndFrayNoiseScale;
        }

        /// <summary>The melt: a spring trail's walls recede by up to MeltInsetM plus MeltFrayM in patches
        /// (PatchNoise at MeltNoiseScale, about 4 m across), at most MeltHalfShare of the half width, so the made-snow strip on the
        /// grass gets a ragged, melting edge instead of a razor one.</summary>
        public const float MeltInsetM = 1.2f, MeltFrayM = 3.5f, MeltNoiseScale = 2.5f, MeltHalfShare = 0.45f;

        /// <summary>How far (m) the melt pulls the wall in at a point: melt x (MeltInsetM + MeltFrayM x patch noise), capped.</summary>
        public static float MeltRecede(float melt, float atM, float offM, uint seed, float halfM)
        {
            float n = PatchNoise(atM * MeltNoiseScale, offM * MeltNoiseScale, seed ^ 0x3E17u);
            return math.min(math.saturate(melt) * (MeltInsetM + MeltFrayM * n), MeltHalfShare * math.max(0f, halfM));
        }

        /// <summary>The wet snow tint of a melt (linear multiplier on the albedo, MaterialPropertyBlock _BaseColor): wet spring snow is
        /// grayer and a touch darker, never brown.</summary>
        public static float3 WetTint(float melt) => math.lerp(new float3(1f, 1f, 1f), WetTintFull, math.saturate(melt));
        public static readonly float3 WetTintFull = new float3(0.80f, 0.82f, 0.86f);

        /// <summary>A joined end's lift at <paramref name="xM"/> past the trail's end (outward) and <paramref name="offM"/> across: in the
        /// neighbor's corridor a yielding end sinks under the neighbor's edge (JoinYieldLiftM) and a winning one rises over its top
        /// (+JoinWinM), both blended over the corridor's edge.</summary>
        public static float JoinLift(float lift, float xM, float offM, in RibbonEnd e)
        {
            float inside = JoinInside(xM, offM, e);
            if (e.Yield)
                return math.lerp(lift, math.min(lift, JoinYieldLiftM), Smooth(math.saturate(inside / FeatherM)));
            return math.max(lift, math.lerp(lift, e.NeighborTopM + JoinWinM, Smooth(math.saturate((inside + 1f) / 2f))));
        }

        /// <summary>How far (m) a point <paramref name="xM"/> past a joined end and <paramref name="offM"/> across lies inside the neighbor's
        /// corridor (negative outside), by the end's linear neighbor model.</summary>
        public static float JoinInside(float xM, float offM, in RibbonEnd e) =>
            e.NeighborHalfM - math.abs(e.NeighborS0 + e.NeighborPerX * xM + e.NeighborPerOff * offM);

        /// <summary>The join fray: over JoinFrayInM inside the neighbor's corridor the wall of a joined end that does not yield
        /// moves in by up to JoinFrayM in patches (PatchNoise at JoinFrayNoiseScale: about 5 m across).</summary>
        public const float JoinFrayM = 3f, JoinFrayInM = 2f, JoinFrayNoiseScale = 2f;

        /// <summary>A joined end of <paramref name="s"/> (end 0 its start, 1 its end) into <paramref name="n"/>, laid
        /// <paramref name="extendM"/> on (JoinOf): the neighbor's spine and half width where the extended end lands, as a line in the
        /// end's frame (RibbonEnd). <paramref name="neighborTopM"/>: the neighbor's highest top.</summary>
        public static RibbonEnd JoinEnd(TrailShape s, int end, TrailShape n, float extendM, bool yield, bool win, float neighborTopM)
        {
            float2 e = end == 0 ? s.Pos[0] : s.Pos[s.Count - 1];
            float2 o = -EndDirection(s, end);                                         // outward
            float2 r = end == 1 ? new float2(o.y, -o.x) : new float2(-o.y, o.x);      // right of the trail's point order
            TrailRules.DistanceToSpine(n, e + o * extendM, out float nAt, out float w);
            float[] arc = TrailRules.Arc(n.Pos);
            float nLen = arc[arc.Length - 1];
            float2 np = TrailRules.PointAt(n.Pos, arc, math.clamp(nAt, 0f, nLen));
            float2 d = TrailRules.PointAt(n.Pos, arc, math.min(nLen, nAt + 6f)) - TrailRules.PointAt(n.Pos, arc, math.max(0f, nAt - 6f));
            float dl = math.length(d);
            d = dl > 1e-4f ? d / dl : new float2(0f, 1f);
            return new RibbonEnd
            {
                Joined = true,
                ExtendM = extendM,
                Yield = yield,
                Win = win,
                NeighborTopM = neighborTopM,
                NeighborHalfM = 0.5f * w,
                NeighborS0 = Cross(d, e - np),
                NeighborPerX = Cross(d, o),
                NeighborPerOff = Cross(d, r),
            };
        }

        private static float Cross(float2 a, float2 b) => a.x * b.y - a.y * b.x;

        /// <summary>The frame of a ribbon of a trail <paramref name="lenM"/> long whose laid ends are <paramref name="half0"/> /
        /// <paramref name="half1"/> wide (half widths), as Lay lays it.</summary>
        public static RibbonFrame FrameOf(float lenM, float half0, float half1, uint seed, RibbonEnd end0, RibbonEnd end1, float show = 1f,
                                          float melt = 0f)
        {
            var f = new RibbonFrame
            {
                Seed = seed,
                LenM = lenM,
                Ext0 = end0.Joined ? math.max(0f, end0.ExtendM) : 0f,
                Ext1 = end1.Joined ? math.max(0f, end1.ExtendM) : 0f,
                FrayM = math.min(EndFrayM, 0.2f * lenM),
                Show = math.saturate(show),
                Melt = math.saturate(melt),
                End0 = end0,
                End1 = end1,
            };
            float laid = f.LaidM;
            // each end is a half circle of the end's half width (the trail tool's brush is round): its center that far inside the end
            f.Cap0 = EndCapRadius(half0, laid);
            f.Cap1 = EndCapRadius(half1, laid);
            f.Tube0 = f.Cap0 < half0 - 1e-3f;   // a short wide trail: a stadium of the cap's width
            f.Tube1 = f.Cap1 < half1 - 1e-3f;
            return f;
        }

        /// <summary>THE ribbon's lift over the terrain at one point (m), shared by Lay (per grid vertex) and the skiers
        /// (SkierRibbonRules, Burst): the interior <paramref name="top"/> feathered at the walls (with the noise insets, tapering to
        /// about 0 at a joined end), at the round or square ends (the end taper on a free end), at the fray of a free end and at the
        /// thin-snow patches (<paramref name="cover"/> x the frame's Show against PatchNoise); a joined end sinks under or rises over its
        /// neighbor. <paramref name="atT"/>: m along the trail from its first point (negative / past its length on a joined end's
        /// extension); <paramref name="offM"/>: right of the point order. <paramref name="coverFloor"/>: a slide's cover term (-FarM
        /// none). <paramref name="fShape"/> / <paramref name="fCover"/>: the outline's terms (m inside; the drawn area is where both
        /// are positive, before the keep-clear points).</summary>
        public static float LiftAt(in RibbonFrame f, float top, float cover, float halfM, float offM, float atT, float coverFloor,
                                   out float fShape, out float fCover)
        {
            float laid = f.LaidM, atV = atT + f.Ext0;
            float endD = math.min(atV, laid - atV);
            int endI = atV < 0.5f * laid ? 0 : 1;
            RibbonEnd je = endI == 0 ? f.End0 : f.End1;
            // a joined end's walls: the inset grows from (about) 0 at the join, so no strip of vanilla snow runs into the neighbor
            float joinT = math.min(f.End0.Joined ? math.saturate(atT / JoinInsetTaperM) : 1f,
                                   f.End1.Joined ? math.saturate((f.LenM - atT) / JoinInsetTaperM) : 1f);
            float inset = math.max(0.05f, WallInset(atT, offM < 0f ? 0 : 1, f.Seed, halfM) * joinT);
            float fWall = halfM - math.abs(offM) - inset;
            if (f.Melt > 0f)
                fWall -= MeltRecede(f.Melt, atT, offM, f.Seed, halfM);
            float fEnd = endD - EndInset(offM, endI, f.Seed, laid);   // straight across: the lift's end taper, a joined end's line
            float fCap, fFray = FarM;
            if (je.Joined && !je.Yield && endD < (endI == 0 ? f.Ext0 : f.Ext1) + JoinMaxExtendM + 2f * halfM)
            {
                // the join fray: inside the neighbor's corridor the wall and the end line of an end that draws over (or level
                // with) its neighbor dissolve into patches, so the overlap shows no straight seam between two corduroy directions
                float inside = JoinInside(endI == 0 ? -atT : atT - f.LenM, offM, je);
                float fray = Smooth(math.saturate(inside / JoinFrayInM)) * JoinFrayM *
                             PatchNoise(atT * JoinFrayNoiseScale, offM * JoinFrayNoiseScale, f.Seed ^ 0x101Au);
                fWall -= fray;
                fEnd -= fray;
            }
            if (je.Joined)
                fCap = fEnd;   // square: it runs on into the neighbor
            else
            {
                fCap = EndCap(endD, offM, endI == 0 ? f.Cap0 : f.Cap1, endI, f.Seed, laid, inset, endI == 0 ? f.Tube0 : f.Tube1);
                if (endD < f.FrayM)
                    fFray = FrayField(endD, f.FrayM, atT, offM, f.Seed);   // the end dissolves into patches (no round blob)
            }
            fShape = math.min(fWall, fCap);   // the cap meets the wall on a tangent: no corner to round
            float shown = cover * f.Show;
            if (f.Show < 1f)
                shown *= ThinFringe(f.Show, fShape);   // thin snow breaks up toward its outline: no stencil edge on the grass
            shown = ThinCenter(shown, offM, halfM);   // and a narrow trail keeps its middle longest: a strip narrows, not a dashed line
            float fSnow = shown >= 1f ? FarM : (shown - math.max(1e-3f, PatchNoise(atT / ThinStretch(halfM), offM, f.Seed))) * PatchScaleM;
            fCover = math.max(fSnow, coverFloor);
            if (fFray < FarM)
                fShape = SmoothMin(fShape, fFray, CornerRoundM);
            float wallT = math.saturate(math.min(fShape, fCover) / FeatherM);
            float endT = je.Joined ? 1f : math.saturate(fEnd / EndTaperM);
            float lift = EdgeLiftM + (top - EdgeLiftM) * Smooth(wallT) * Smooth(endT);
            if (je.Joined && (je.Yield || je.Win) && endD < (endI == 0 ? f.Ext0 : f.Ext1) + JoinMaxExtendM + 2f * halfM)
                lift = JoinLift(lift, endI == 0 ? -atT : atT - f.LenM, offM, je);
            return lift;
        }

        /// <summary>A closed piste's ribbon (closed for lack of snow) dissolves over this much game time, and grows back as long once
        /// reopened (TrailRibbonSystem.Show.cs): the snow thins out into the thin-snow patches, no pop.</summary>
        public const float DissolveGameHours = 3f;
        /// <summary>The shown share moves in this many steps (each step one look rebuild).</summary>
        public const int ShowSteps = 10;

        /// <summary>The shown share after <paramref name="hours"/> of game time: toward 1 when open, toward 0 when closed, at
        /// 1 / DissolveGameHours an hour.</summary>
        public static float NextShow(float show, bool open, float hours)
        {
            float step = math.max(0f, hours) / DissolveGameHours;
            return math.saturate(open ? show + step : show - step);
        }

        /// <summary>The shown share after <paramref name="hours"/> of game time, from the trail's snow state (one truth with the ticket gate, and the early
        /// season): an OPEN trail is drawn at once, whatever the share was (one truth: a trail that takes skiers shows its snow; after a calendar
        /// jump the model opened every run while the ribbons still grew back over 3 game hours, bare ground under open runs). A closed trail
        /// whose guns or groomer build its base (<paramref name="making"/>) moves to BuildShow: thin patches by depth (Cover x BuildShow), not
        /// nothing and not a full sheet. Only a closed trail with no snow being made dissolves.</summary>
        public static float NextShow(float show, bool open, bool making, float hours) =>
            open ? 1f : making ? Toward(show, BuildShow, hours) : NextShow(show, false, hours);

        /// <summary>The share a trail takes at first sight (a load, a new trail): no fade to a state it was already in.</summary>
        public static float FirstShow(bool open, bool making) => open ? 1f : making ? BuildShow : 0f;

        /// <summary>The shown share of a closed trail whose guns or groomer build its base: thin, patchy snow over the grass (about
        /// this share of the trail white, in PatchNoise patches) until the trail opens, then the full sheet. A full sheet on a closed
        /// trail read as a lake or a tarp in October: flat, one color, a hard outline, round islands where the guns had reached.</summary>
        public const float BuildShow = 0.6f;

        /// <summary>A closed trail whose base is built deep draws the full sheet: the built share rises from BuildShow at
        /// BuildSheetFromM of mean depth to 1 at BuildSheetM. A trail closed only by the calendar on a meter of made snow drew 40 % holes
        /// (the October night: gray camouflage between the woods' vanilla snow) where the eye expects a white man-made ribbon on darker ground;
        /// the thin October base (0.5 m) keeps its patches.</summary>
        public const float BuildSheetFromM = 0.6f, BuildSheetM = 1.0f;

        /// <summary>The share a closed trail being built moves to at mean depth <paramref name="meanDepthM"/> (BuildShow .. 1).</summary>
        public static float BuildTarget(float meanDepthM) =>
            float.IsNaN(meanDepthM) ? BuildShow
                : math.lerp(BuildShow, 1f, Smooth(math.saturate((meanDepthM - BuildSheetFromM) / (BuildSheetM - BuildSheetFromM))));

        /// <summary>NextShow with the built share by depth (BuildTarget).</summary>
        public static float NextShow(float show, bool open, bool making, float hours, float meanDepthM) =>
            open ? 1f : making ? Toward(show, BuildTarget(meanDepthM), hours) : NextShow(show, false, hours);

        /// <summary>FirstShow with the built share by depth (BuildTarget).</summary>
        public static float FirstShow(bool open, bool making, float meanDepthM) => open ? 1f : making ? BuildTarget(meanDepthM) : 0f;

        /// <summary>The fringe of thin snow (m inside the outline): the shown share fades from the outline over this, so the patches
        /// thin out toward the grass instead of ending on a stencil line (ThinFringe).</summary>
        public const float ThinFringeM = 6f;

        /// <summary>On a narrow trail thin snow keeps the middle longest (CenterLean with ThinCenterKeep, full at ThinCenterNarrowM
        /// wide and under, none from ThinCenterWideM). The thin-snow patches (PatchCellM) are about as wide as a connector, so a narrow
        /// connector drew a dashed white line; now its cover narrows to a broken strip down the middle. A wide trail keeps its patches.</summary>
        public const float ThinCenterKeep = 0.35f, ThinCenterNarrowM = 12f, ThinCenterWideM = 24f;

        /// <summary>On a narrow trail the thin-snow patches also run up to ThinStretchNarrow x longer along it (by the same narrowness):
        /// long broken strips, not a row of short dashes.</summary>
        public const float ThinStretchNarrow = 3f;

        /// <summary>The along-trail stretch of the thin-snow patches for a trail of half width <paramref name="halfM"/> (1 on a wide one).</summary>
        public static float ThinStretch(float halfM) =>
            1f + (ThinStretchNarrow - 1f) * math.saturate((ThinCenterWideM - 2f * math.max(0f, halfM)) / (ThinCenterWideM - ThinCenterNarrowM));

        /// <summary>The shown share at <paramref name="offM"/> across a trail of half width <paramref name="halfM"/> (ThinCenterKeep).</summary>
        public static float ThinCenter(float shown, float offM, float halfM)
        {
            if (!(shown > 0f) || shown >= 1f || !(halfM > 1e-3f))
                return shown;
            float narrow = math.saturate((ThinCenterWideM - 2f * halfM) / (ThinCenterWideM - ThinCenterNarrowM));
            return narrow > 0f ? CenterLean(shown, offM / halfM, ThinCenterKeep * narrow) : shown;
        }

        /// <summary>How thin a drawn share is (0..1): 0 for a full trail (Show 1), 1 at BuildShow and under.</summary>
        public static float ThinShare(float show) => math.saturate((1f - show) / (1f - BuildShow));

        /// <summary>The shown share's factor at <paramref name="insideM"/> inside the outline: 1 deep inside, toward 0 at the outline,
        /// weighted by ThinShare (a full trail keeps its edge).</summary>
        public static float ThinFringe(float show, float insideM) =>
            math.lerp(1f, Smooth(math.saturate(insideM / ThinFringeM)), ThinShare(show));

        /// <summary>The thin-snow tint (linear multiplier on the albedo, with WetTint): thin made snow over dark ground is grayer than a
        /// deep base. Full at ThinShare 1, none on a full trail.</summary>
        public static float3 ThinTint(float show) => math.lerp(new float3(1f, 1f, 1f), ThinTintFull, ThinShare(show));
        /// <summary>A neutral, slightly cool gray. A warm tint (1.0:0.96:0.88) made closed October trails read tan and khaki next to the
        /// vanilla snow. Grayer, never warmer: the snow's hue is kept, blue / red a touch up.</summary>
        public static readonly float3 ThinTintFull = new float3(0.84f, 0.85f, 0.87f);

        private static float Toward(float show, float target, float hours)
        {
            float step = math.max(0f, hours) / DissolveGameHours;
            return show < target ? math.min(target, show + step) : math.max(target, show - step);
        }

        /// <summary>The step of a shown share (0..ShowSteps; a share just above 0 shows one step, so a dissolving ribbon is gone only
        /// at 0).</summary>
        public static int ShowKey(float show) =>
            show <= 0f ? 0 : show >= 1f ? ShowSteps : math.clamp((int)math.ceil(show * ShowSteps - 1e-4f), 1, ShowSteps);

        /// <summary>The alpha of a trail's name on the hill (SkiRunLabelSystem): the zoom fade's alpha times the trail's shown share step
        /// (<paramref name="showKey"/>, 0..ShowSteps): the name fades with its snow and is gone with it.</summary>
        public static byte LabelAlpha(byte zoomAlpha, int showKey) =>
            (byte)(zoomAlpha * math.clamp(showKey, 0, ShowSteps) / ShowSteps);

        /// <summary>The share a ribbon draws at: its step's share.</summary>
        public static float ShowStepped(float show) => ShowKey(show) / (float)ShowSteps;

        /// <summary>The rank of a segment's base for joins: groomed over natural (the brief: the higher grooming state wins the overlap).</summary>
        public static int JoinRank(RibbonSegment s) => s.Groomed ? 1 : 0;

        /// <summary>The top lift of a trail's ribbon at a segment (no feather): base + depth term + the trail's overlap bias.</summary>
        public static float TopLift(RibbonSegment s, uint seed) => BaseLiftM + math.min(MaxDepthLiftM, DepthLiftPerM * math.max(0f, s.DepthM)) + OverlapBias(seed);

        /// <summary>How end <paramref name="end"/> of <paramref name="s"/> joins <paramref name="n"/> (another trail): joined when the end
        /// point lies inside n's corridor or within JoinReachM of its wall. The extension walks the end's outward direction in 0.5 m steps
        /// until JoinOverlapM past n's wall (at least JoinMinExtendM, at most JoinMaxExtendM). False when not joined.</summary>
        public static bool JoinOf(TrailShape s, int end, TrailShape n, out float extendM, out float neighborAtM)
        {
            extendM = 0f;
            neighborAtM = 0f;
            if (s == null || n == null || s.Count < 2 || n.Count < 2)
                return false;
            float2 e = end == 0 ? s.Pos[0] : s.Pos[s.Count - 1];
            float d = TrailRules.DistanceToSpine(n, e, out float at, out float w);
            if (!(d <= 0.5f * w + JoinReachM))
                return false;
            float2 outward = -EndDirection(s, end);
            float x = 0f;
            for (; x <= JoinMaxExtendM; x += 0.5f)
            {
                float dx = TrailRules.DistanceToSpine(n, e + outward * x, out at, out w);
                if (0.5f * w - dx >= JoinOverlapM)
                    break;
            }
            if (x > JoinMaxExtendM)
            {
                // it never gets JoinOverlapM in (it runs along the neighbor's wall, or the neighbor is narrow): joined only when the end
                // itself is inside the corridor, with the longest extension that stays inside it
                if (!(d <= 0.5f * w))
                    return false;
                x = JoinMinExtendM;
            }
            extendM = math.clamp(x, JoinMinExtendM, JoinMaxExtendM);
            TrailRules.DistanceToSpine(n, e + outward * extendM, out neighborAtM, out _);
            return true;
        }

        /// <summary>The spine of <paramref name="n"/> within <paramref name="radiusM"/> of <paramref name="p"/> along its arc (a copy; the
        /// whole shape when short): what a joined end's lift reads per vertex.</summary>
        public static TrailShape Piece(TrailShape n, float atM, float radiusM)
        {
            float[] arc = TrailRules.Arc(n.Pos);
            int i0 = 0, i1 = n.Count - 1;
            while (i0 < n.Count - 2 && arc[i0 + 1] < atM - radiusM)
                i0++;
            while (i1 > i0 + 1 && arc[i1 - 1] > atM + radiusM)
                i1--;
            var x = new TrailShape(i1 - i0 + 1);
            Array.Copy(n.Pos, i0, x.Pos, 0, x.Count);
            Array.Copy(n.Width, i0, x.Width, 0, x.Count);
            Array.Copy(n.Flags, i0, x.Flags, 0, x.Count);
            return x;
        }

        /// <summary>A slide's span ends at offset <paramref name="offM"/> across a trail of half width <paramref name="halfM"/> (m along
        /// the spine): a tongue (the toe runs 1 to DebrisTongueRows rows past debris.y in the middle, a round lobe), the head ragged
        /// inward at the walls (0.5-2 rows past debris.x); both wobble by smooth noise across the trail (DebrisEdgeWobbleM). The toe also
        /// pulls back toward the walls by up to DebrisToeBackShare of the half width (at most DebrisToeBackSpanShare of the span), so a wide
        /// short slide ends on a lobe, not on a straight line across the trail.</summary>
        public static void DebrisSpan(float offM, float halfM, float2 debris, uint seed, out float from, out float to)
        {
            float x = math.clamp(offM / math.max(halfM, 1e-3f), -1f, 1f);
            float tongue = 1f - x * x;   // a round lobe, not a pointed tip
            float nTo = Noise1(offM / DebrisEdgeWobbleM + 17.3f, seed ^ 0xD3B15u), nFrom = Noise1(offM / DebrisEdgeWobbleM + 41.7f, seed ^ 0xD3B16u);
            float back = math.min(DebrisToeBackShare * halfM, DebrisToeBackSpanShare * math.max(0f, debris.y - debris.x));
            to = debris.y + tongue * (1f + (DebrisTongueRows - 1f) * nTo) * RowStepM - (1f - tongue) * back * (0.6f + 0.4f * nTo);
            from = debris.x + (1f - tongue) * (0.5f + 1.5f * nFrom) * RowStepM;
        }

        /// <summary>The debris gaps' field at (arc, offset): the distance to the nearest gap's rim (negative inside), FarM for none near.
        /// A gap per DebrisGapCellM square by a hash (chance set so the gaps cover about DebrisGapShare), its center in the middle half of the
        /// square (two gaps never touch), radius DebrisGapRadiusMinM..MaxM wobbling +-DebrisGapWobble over two lobes; a gap that would reach within
        /// DebrisGapMarginM of the span's ends or the debris line (DebrisDistance, the sides included) is dropped whole.</summary>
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
                        continue;   // wholly inside the span (the head is at most 2 rows ragged) and inside the debris line (its sides too)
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
        /// ragged head, the toe lobe and two sides that stay DebrisSideMinM..DebrisSideMaxInsetM inside the trail's walls, wobbling by two octaves of smooth noise
        /// along the spine; the toe and the head meet the sides through a smooth minimum (DebrisRoundM), so the outline is one irregular round
        /// blob with no straight stretch along a wall (a span that ran wall to wall would follow the wall under a neighbor's ribbon).</summary>
        public static float DebrisDistance(float atM, float offM, float halfM, float2 debris, uint seed) =>
            AvalancheLookRules.Distance(atM, offM, halfM, SlideLook.Of(debris.x, debris.y), seed);   // crown to toe

        /// <summary>The debris blob alone (the saved span, wall to wall less the side insets): what the gaps' margin read.</summary>
        public static float DebrisBlob(float atM, float offM, float halfM, float2 debris, uint seed)
        {
            DebrisSpan(offM, halfM, debris, seed, out float from, out float to);
            float side = halfM - math.abs(offM) - DebrisSide(atM, offM < 0f ? 0 : 1, seed, halfM);
            return SmoothMin(math.min(atM - from, to - atM), side, DebrisRoundM);
        }

        /// <summary>The debris side's distance inside wall <paramref name="side"/> at arc <paramref name="atM"/>: DebrisSideMinM to
        /// DebrisSideMaxInsetM by two waves of seeded phase and length (about DebrisSideWobbleM and 0.55 of it, the short one weak: the line turns little between 2 m
        /// rows),
        /// the range scaled down on a narrow trail (DebrisSideScale: at most DebrisSideHalfShare of the half width, the wobble kept).
        /// Waves, not value noise: value noise runs nearly
        /// straight between two lattice values that happen to be close, and a straight side reads as a pasted patch.</summary>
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
            private readonly float[] m_Lift, m_F, m_D, m_S;
            private readonly int m_Grid;
            private readonly int m_Dropped;   // a surface that never draws (Natural over the game's snow), -1 none
            private readonly List<float2> m_EXz = new List<float2>(), m_EUv = new List<float2>();
            private readonly List<float> m_ELift = new List<float>(), m_ED = new List<float>(), m_ES = new List<float>(), m_EF = new List<float>();
            // the state bands' points on grid edges, made once per (edge, threshold): both triangles of an edge share them
            private readonly Dictionary<long, int>[] m_OnEdgeS = { new Dictionary<long, int>(), new Dictionary<long, int>() };
            private readonly List<int> m_Lo = new List<int>(8), m_Hi = new List<int>(8), m_Lo2 = new List<int>(8), m_Hi2 = new List<int>(8);
            private readonly List<bool> m_LoOut = new List<bool>(8), m_HiOut = new List<bool>(8), m_Lo2Out = new List<bool>(8), m_Hi2Out = new List<bool>(8);
            private readonly List<bool> m_ESplit = new List<bool>();      // a point on the debris line inside the drawn area (no skirt)
            private readonly List<long> m_ECarrier = new List<long>();    // the grid edge (lo * grid + hi) the point lies on, -1 inside a triangle
            private readonly Dictionary<long, int> m_OnEdge = new Dictionary<long, int>();
            private readonly List<int>[] m_Tris = new List<int>[Surfaces];
            private readonly List<int> m_Segments = new List<int>();   // (from, to, surface) in the polygon's order
            private readonly List<int> m_P = new List<int>(8), m_A = new List<int>(8), m_B = new List<int>(8);
            private readonly List<bool> m_POut = new List<bool>(8);    // the polygon edge from this point to the next is outline

            public Outline(float2[] xz, float[] lift, float2[] uv, float[] f, float[] d, float[] s, int grid, int dropped)
            {
                m_Xz = xz; m_Lift = lift; m_Uv = uv; m_F = f; m_D = d; m_S = s; m_Grid = grid; m_Dropped = dropped;
                for (int i = 0; i < Surfaces; i++)
                    m_Tris[i] = new List<int>();
            }

            private float2 X(int i) => i < m_Grid ? m_Xz[i] : m_EXz[i - m_Grid];
            private float L(int i) => i < m_Grid ? m_Lift[i] : m_ELift[i - m_Grid];
            private float2 U(int i) => i < m_Grid ? m_Uv[i] : m_EUv[i - m_Grid];
            private float D(int i) => i < m_Grid ? m_D[i] : m_ED[i - m_Grid];
            private float S(int i) => i < m_Grid ? m_S[i] : m_ES[i - m_Grid];
            private float F(int i) => i < m_Grid ? m_F[i] : m_EF[i - m_Grid];

            private int Add(int i, int j, float t, float d, bool split, long carrier, float s = float.NaN)
            {
                int v = m_Grid + m_EXz.Count;
                m_EXz.Add(math.lerp(X(i), X(j), t));
                m_ELift.Add(math.lerp(L(i), L(j), t));
                m_EUv.Add(math.lerp(U(i), U(j), t));
                m_ED.Add(d);
                m_ES.Add(float.IsNaN(s) ? (m_S != null ? math.lerp(S(i), S(j), t) : 0f) : s);
                m_EF.Add(math.max(0f, math.lerp(F(i), F(j), t)));
                m_ESplit.Add(split);
                m_ECarrier.Add(carrier);
                return v;
            }

            /// <summary>The band of a state value: 0 base, 1 chop, 2 ice.</summary>
            private static int Band(float s) => s >= 2f ? 2 : s >= 1f ? 1 : 0;

            private static int BandSurface(int band, int baseSurface) => band == 2 ? SurfaceIcy : band == 1 ? SurfacePacked : baseSurface;

            /// <summary>The grid edge polygon edge (u, v) lies on (lo * grid + hi), or -1 (an outline segment or a split line inside one
            /// triangle).</summary>
            private long Carrier(int u, int v)
            {
                if (u < m_Grid && v < m_Grid)
                    return (long)math.min(u, v) * m_Grid + math.max(u, v);
                long cu = u >= m_Grid ? m_ECarrier[u - m_Grid] : -1, cv = v >= m_Grid ? m_ECarrier[v - m_Grid] : -1;
                if (u >= m_Grid && v >= m_Grid)
                    return cu == cv ? cu : -1;
                long c = u >= m_Grid ? cu : cv;
                if (c < 0)
                    return -1;
                int g = u < m_Grid ? u : v;
                return g == (int)(c / m_Grid) || g == (int)(c % m_Grid) ? c : -1;
            }

            /// <summary>The point where the state field crosses <paramref name="th"/> on polygon edge (u, v): on the grid edge under it
            /// (made once, shared with the neighbor), else on the edge itself (an outline segment: an outline point that gets a skirt).</summary>
            private int StatePoint(int u, int v, bool outline, float th)
            {
                long c = outline ? -1 : Carrier(u, v);
                if (c >= 0)
                {
                    Dictionary<long, int> map = m_OnEdgeS[th >= 2f ? 1 : 0];
                    if (map.TryGetValue(c, out int x))
                        return x;
                    int lo = (int)(c / m_Grid), hi = (int)(c % m_Grid);
                    float t = math.saturate((th - m_S[lo]) / (m_S[hi] - m_S[lo]));
                    x = Add(lo, hi, t, m_D != null ? math.lerp(m_D[lo], m_D[hi], t) : -1f, true, c, th);
                    map[c] = x;
                    return x;
                }
                float su = S(u), sv = S(v);
                float tu = math.saturate((th - su) / (sv - su));
                return Add(u, v, tu, m_D != null ? math.lerp(D(u), D(v), tu) : -1f, !outline, -1, th);
            }

            /// <summary>Splits a convex polygon (edge j runs from poly[j] to poly[j + 1]; outs[j]: it is outline) at state <paramref name="th"/>:
            /// the part under it into lo, the rest into hi. The split line between the two crossings is not outline. A linear field
            /// crosses a convex polygon at most twice, and the band lines of one triangle are parallel, so a second split never cuts the
            /// first one's line (no T-junction).</summary>
            private void SplitPoly(List<int> poly, List<bool> outs, float th, List<int> lo, List<bool> loOut, List<int> hi, List<bool> hiOut)
            {
                lo.Clear(); loOut.Clear(); hi.Clear(); hiOut.Clear();
                int n = poly.Count;
                for (int j = 0; j < n; j++)
                {
                    int u = poly[j], v = poly[(j + 1) % n];
                    bool au = S(u) >= th, av = S(v) >= th, o = outs[j];
                    (au ? hi : lo).Add(u);
                    (au ? hiOut : loOut).Add(o);
                    if (au != av)
                    {
                        int x = StatePoint(u, v, o, th);
                        // u's side: u -> x is part of this edge (u's flag above), then x -> the next crossing is the split line
                        (au ? hi : lo).Add(x);
                        (au ? hiOut : loOut).Add(false);
                        (av ? hi : lo).Add(x);
                        (av ? hiOut : loOut).Add(o);
                    }
                }
            }

            /// <summary>A drawn snow polygon in its bands: base under 1, chop 1-2, ice 2 and over (two splits), each fanned with its outline
            /// segments. Without a state field: the base whole.</summary>
            private bool StateFan(List<int> poly, List<bool> outs, int baseSurface)
            {
                if (m_S == null)
                {
                    Emit(poly, outs, baseSurface);
                    return false;
                }
                int b0 = Band(S(poly[0]));
                bool one = true;
                for (int j = 1; j < poly.Count && one; j++)
                    one = Band(S(poly[j])) == b0;
                if (one)
                {
                    Emit(poly, outs, BandSurface(b0, baseSurface));
                    return false;
                }
                SplitPoly(poly, outs, 1f, m_Lo, m_LoOut, m_Hi, m_HiOut);
                Emit(m_Lo, m_LoOut, baseSurface);
                if (m_Hi.Count >= 3)
                {
                    SplitPoly(m_Hi, m_HiOut, 2f, m_Lo2, m_Lo2Out, m_Hi2, m_Hi2Out);
                    Emit(m_Lo2, m_Lo2Out, SurfacePacked);
                    Emit(m_Hi2, m_Hi2Out, SurfaceIcy);
                }
                return true;
            }

            private void Emit(List<int> poly, List<bool> outs, int s)
            {
                int n = poly.Count;
                if (n < 3)
                    return;
                Fan(poly, s);
                for (int j = 0; j < n; j++)
                    if (outs[j])
                        Segment(poly[j], poly[(j + 1) % n], s);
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
                {   // the common case: whole, on one side of the debris line, in one state band
                    bool d0 = m_D != null && m_D[i0] >= 0f;
                    if (m_D == null || (m_D[i1] >= 0f) == d0 && (m_D[i2] >= 0f) == d0)
                    {
                        int b0 = m_S != null ? Band(m_S[i0]) : 0;
                        if (d0 || m_S == null || Band(m_S[i1]) == b0 && Band(m_S[i2]) == b0)
                        {
                            int s = d0 ? debris : BandSurface(b0, snow);
                            if (s == m_Dropped)
                                return 0;
                            List<int> t = m_Tris[s];
                            t.Add(i0); t.Add(i1); t.Add(i2);
                            return 2;
                        }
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
                if (m_D != null && pos == n)
                {
                    Emit(m_P, m_POut, debris);
                    return whole ? 2 : 1;
                }
                if (m_D == null || pos == 0)
                {
                    bool banded = StateFan(m_P, m_POut, snow);
                    return whole && !banded ? 2 : 1;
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
                if (s == m_Dropped)
                    return;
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
                if (s == m_Dropped)
                    return;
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
                var cap = new float[total];   // the skirts keep 0
                for (int i = 0; i < m_Grid; i++)
                    cap[i] = SagCapAt(m_F[i]);
                Array.Copy(m_Xz, xz, m_Grid);
                Array.Copy(m_Lift, lift, m_Grid);
                Array.Copy(m_Uv, uv, m_Grid);
                // each skirt point lies SkirtOutM outward of its outline point, so the skirt is an apron that runs
                // out and down into the terrain instead of a wall that shows as a lit band. Outward: the left normal of the outline
                // segments (every polygon is walked clockwise in plan, the (a, e, b) winding, so the drawn side is on the right)
                var outward = new float2[e];
                for (int i = 0; i < m_Segments.Count; i += 3)
                {
                    int a = m_Segments[i] - m_Grid, b = m_Segments[i + 1] - m_Grid;
                    float2 d = m_EXz[b] - m_EXz[a];
                    float2 nrm = new float2(-d.y, d.x);
                    outward[a] += nrm;
                    outward[b] += nrm;
                }
                for (int i = 0; i < e; i++)
                {
                    int v = map[i];
                    xz[v] = m_EXz[i];
                    uv[v] = m_EUv[i];
                    lift[v] = m_ELift[i];
                    cap[v] = SagCapAt(m_ESplit[i] ? m_EF[i] : 0f);   // an outline point: SagEdgeCapM
                    if (!m_ESplit[i])
                    {
                        float ol = math.length(outward[i]);
                        xz[v + outs] = m_EXz[i] + (ol > 1e-6f ? outward[i] / ol * SkirtOutM : float2.zero);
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
                p.SagCap = cap;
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

        /// <summary>The radius of a trail's round end: the half width at that end, at most half the length (a short wide trail
        /// draws as a round-ended blob).</summary>
        public static float EndCapRadius(float halfM, float lenM) => math.max(0.5f, math.min(halfM, 0.5f * lenM));

        /// <summary>The round end's field: m inside the half circle of radius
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

        /// <summary>The quantiles of PatchRaw over a fixed sample (computed; PatchQuantile holds them baked, TB-X9 checks they agree).</summary>
        public static float[] PatchQuantiles()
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

        /// <summary>Quantile <paramref name="m"/> (0..PatchQuantileSteps) of PatchRaw, baked from PatchQuantiles: a switch, not a managed
        /// array, so PatchNoise runs in Burst (the skiers' lift at the thin-snow patches and the fray).</summary>
        public static float PatchQuantile(int m)
        {
            switch (m)
            {
                case 0: return 0.062124327f;
                case 1: return 0.18518534f;
                case 2: return 0.22827639f;
                case 3: return 0.260276f;
                case 4: return 0.28570053f;
                case 5: return 0.3081986f;
                case 6: return 0.32712072f;
                case 7: return 0.34896606f;
                case 8: return 0.3694351f;
                case 9: return 0.38796023f;
                case 10: return 0.40309227f;
                case 11: return 0.41839314f;
                case 12: return 0.43490413f;
                case 13: return 0.450323f;
                case 14: return 0.46752214f;
                case 15: return 0.48503026f;
                case 16: return 0.5031733f;
                case 17: return 0.51940227f;
                case 18: return 0.5356728f;
                case 19: return 0.5511665f;
                case 20: return 0.56644905f;
                case 21: return 0.58272547f;
                case 22: return 0.59958154f;
                case 23: return 0.61667633f;
                case 24: return 0.6359219f;
                case 25: return 0.6562113f;
                case 26: return 0.6740627f;
                case 27: return 0.69482225f;
                case 28: return 0.71998864f;
                case 29: return 0.74400663f;
                case 30: return 0.7821424f;
                case 31: return 0.81779873f;
                case 32: return 0.9502122f;
                default: return m < 0 ? -1f : 2f;
            }
        }

        /// <summary>The thin-snow noise at (arc, offset) in meters: smooth 2-D value noise made about uniform 0..1 (stable for a seed).
        /// A vertex shows snow where the cover is above it, so the ground shows through as smooth blobs.</summary>
        public static float PatchNoise(float atM, float offM, uint seed)
        {
            float v = PatchRaw(atM, offM, seed);
            if (v <= PatchQuantile(0))
                return 0f;
            if (v >= PatchQuantile(PatchQuantileSteps))
                return 1f;
            int lo = 0, hi = PatchQuantileSteps;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (PatchQuantile(mid) <= v) lo = mid;
                else hi = mid;
            }
            float qLo = PatchQuantile(lo), span = PatchQuantile(hi) - qLo;
            return (lo + (span > 1e-9f ? (v - qLo) / span : 0.5f)) / PatchQuantileSteps;
        }

        /// <summary>The surface that covers most of a segment: Hole when bare, Icy, Packed (more than half chopped up), else its base
        /// (Groomed or Natural). The ribbon draws the base per cell and the chop and ice as patches (the state field).</summary>
        public static byte SurfaceOf(RibbonSegment s)
        {
            if (!(s.DepthM >= TrailSnowRules.BareDepthM))
                return Hole;
            if (s.Icy)
                return SurfaceIcy;
            return s.Wear >= 0.5f ? SurfacePacked : s.Groomed ? SurfaceGroomed : SurfaceNatural;
        }

        /// <summary>The base surface of a segment: Hole when bare, Groomed (corduroy) on a groomed base, else Natural.</summary>
        public static byte BaseOf(RibbonSegment s)
        {
            if (!(s.DepthM >= TrailSnowRules.BareDepthM))
                return Hole;
            return s.Groomed ? SurfaceGroomed : SurfaceNatural;
        }

        /// <summary>The chopped-up share of a surface at a wear (permille): 0 up to WearPatchFromPermille, WearShareMax from WearPatchFullPermille.</summary>
        public static float WearShare(float wearPermille) =>
            WearShareMax * math.saturate((wearPermille - WearPatchFromPermille) / (WearPatchFullPermille - WearPatchFromPermille));

        /// <summary>The chop share of a fully worn surface: the rest keeps its base in patches (less skied spots keep their corduroy; a
        /// skied-off groomer in the afternoon is never chop wall to wall).</summary>
        public const float WearShareMax = 0.88f;

        /// <summary>The depth the ribbon draws for segment <paramref name="i"/>: the model's, but an open trail with no natural read yet
        /// draws at least the bar it opened on (RunSnowRules.TrailOpenBarM). The game does not save the natural snow: after a load it is
        /// unknown until the game's first snow-map read, and the state that opened the trail says there was at least that much.</summary>
        public static float ProvisionalDepthM(TrailSnowModel m, int i)
        {
            float d = m.Depth(i);
            return !m.NaturalKnown && m.State == RunSnowState.Open ? math.max(d, RunSnowRules.TrailOpenBarM(m.Features)) : d;
        }

        /// <summary>The ribbon state of a model segment: depth (ProvisionalDepthM), ice, the base (groomed: a groomed or cat-track trail
        /// the groomer has worked; a natural trail, or a groomed one before its first pass, shows natural snow) and the wear share.</summary>
        public static RibbonSegment SegmentOf(TrailSnowModel m, int i)
        {
            if (m == null || i < 0 || i >= m.Count)
                return new RibbonSegment { DepthM = 1f, Groomed = true };
            return new RibbonSegment
            {
                DepthM = ProvisionalDepthM(m, i),
                Icy = (m.Flags[i] & TrailSnowRules.SegIcy) != 0,
                Groomed = m.Features.Groomed && m.GroomFrame[i] != 0,
                Wear = WearShare(m.Wear[i]),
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

        /// <summary>SegmentAt on a SegmentTable copy: the same answer as SegmentAt on the model it was taken from. With no table (no
        /// model yet) full snow on the base <paramref name="groomedDefault"/> (the trail kind's: a natural trail never shows corduroy).</summary>
        public static RibbonSegment SegmentAt(RibbonSegment[] table, float stepM, float atM, bool groomedDefault = true)
        {
            if (table == null || table.Length == 0 || !(stepM > 0f))
                return new RibbonSegment { DepthM = 1f, Groomed = groomedDefault };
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
                float reach = math.max(half[k], half[kn]) + step + KeepClearPadM + 0.5f + CornerRoundM;   // + the smooth minimum's blend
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

        // ---- the drape
        //
        // TerrainUtils.SampleHeight(ref data, pos, out normal) (1.7.0f1 TerrainUtils.cs:139-157) returns the normal of the HEIGHTMAP space:
        // normalizesafe(float3(h00 - h10, 1, ...)) with raw 16-bit height steps over one texel. With the default height scale (4,096 m;
        // TerrainSystem.cs:2422) a step is 1/16 m and a texel 3.5 m (4,096 texels over 14,336 m, TerrainSystem.cs:2749-2750), so its slope
        // reads 56 times steeper than the world's: on a 30 % slope it tilts 86.6 degrees. A lift along it would go almost sideways. So the
        // lift is vertical (no vertex moves in plan, so no triangle can turn over) and the shading normal is the world normal (WorldNormal).
        // The ribbon's triangles are planar over vertices up to 3.2 m apart, and the terrain is bilinear over 3.5 m texels (kinks at every
        // texel line): where it bulges over a triangle's chord by more than the lift it still shows through, so SagNeed raises each top
        // triangle's corners until the triangle clears the terrain by SagClearanceM at SagProbes points (edge quarters and the centroid), at
        // most SagMaxM. Host gates: TB-R14.

        /// <summary>The clearance (m) the sag check keeps between the ribbon and the terrain at its probe points.</summary>
        public const float SagClearanceM = 0.02f;
        /// <summary>The most a vertex is raised for a bulge under its triangles (m): a cliff's chord is left to the skirt.</summary>
        public const float SagMaxM = 0.75f;
        /// <summary>The raise cap grows from SagEdgeCapM at the drawn outline to SagMaxM this far inside (a ribbon
        /// end on a bulge rose up to 0.75 m at its outline while its skirt stayed down, a raised slab with a hard step).</summary>
        public const float SagFeatherM = 6f;           // shorter, a bulge raise reads as a slab with a lip at the wall
        /// <summary>The most the outline itself is raised: well under the skirt's SkirtDepthM, so the apron still runs into the ground.</summary>
        public const float SagEdgeCapM = 0.1f;

        /// <summary>The most a vertex <paramref name="fieldM"/> inside the drawn outline may be raised: SagEdgeCapM on the outline,
        /// SagMaxM from SagFeatherM in, smooth between.</summary>
        public static float SagCapAt(float fieldM) => SagEdgeCapM + (SagMaxM - SagEdgeCapM) * Smooth(math.saturate(fieldM / SagFeatherM));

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

        /// <summary>The draped height of a relief vertex <paramref name="offset"/> (plan m) from its anchor: the terrain's height at
        /// the anchor, the terrain's plane there (its world normal; at most 3 m of rise per m), plus the vertex's lift. A vertex that is
        /// its own anchor (offset 0) is the plain drape. Here (not in AvalancheLookRules) because the Burst drape job calls it.</summary>
        public static float DrapedHeight(float anchorHeight, float3 terrainNormal, float2 offset, float lift)
        {
            float ny = math.max(terrainNormal.y, 0.05f);
            float2 slope = math.clamp(new float2(terrainNormal.x, terrainNormal.z) / ny, -3f, 3f);
            return anchorHeight - math.dot(slope, offset) + lift;
        }

        /// <summary>The draped normal of a relief vertex: the terrain's slope (its world normal) plus the relief's own slope (rel, the
        /// normal over flat ground). Exact for a vertical lift over the terrain's tangent plane.</summary>
        public static float3 DrapedNormal(float3 terrainNormal, float3 rel)
        {
            float ty = math.max(terrainNormal.y, 0.05f), ry = math.max(rel.y, 0.05f);
            return math.normalize(new float3(terrainNormal.x / ty + rel.x / ry, 1f, terrainNormal.z / ty + rel.z / ry));
        }

        // ---- tangents and bounds without Mesh.RecalculateTangents / RecalculateBounds (the two calls are the slowest main-thread stage of the
        // ribbon build). The same math as the engine's (per triangle the direction of +u and +v, summed per vertex, made square to the normal),
        // run by a Burst job behind the drape (TrailRibbonSystem's MeshFrameJob) and by Tangents below in the test host.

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

        /// <summary>Each skirt point takes its outline point's tangent. A skirt quad has no UV area
        /// (its points share the outline's UVs), so its bottom points got no tangent from their triangles and the normal map turned
        /// their shading any way.</summary>
        public static void CopySkirtTangents(float4[] tan, int outlineStart, int outlinePoints)
        {
            for (int i = 0; i < outlinePoints; i++)
                tan[outlineStart + outlinePoints + i] = tan[outlineStart + i];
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
        /// + lift), <paramref name="top"/> = TopTriangles. Each vertex rises by the largest need of its triangles, capped at its SagCap (SagMaxM inside, SagEdgeCapM on the outline).</summary>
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
                raise[i] = math.min(raise[i], p.SagCap != null && i < p.SagCap.Length ? p.SagCap[i] : SagMaxM);
            return raise;
        }

        // ---- when the ribbon is built again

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
        public const int LookWearSteps = 5;   // the chop share in fifths: a ski day rebuilds a trail about five times (LookRebuildS apart at least)
        public const float LookLiftStepM = 0.03f;

        /// <summary>A key of what the ribbon DRAWS from the model (the model's own LookKey moves at every 5 cm of depth on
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
                    int surface = BaseOf(s) | (s.Icy ? 0x10 : 0);
                    int wear = (int)math.round(math.saturate(s.Wear) * LookWearSteps);   // the chop patches grow in steps, not per permille
                    int cover = (int)math.round(math.saturate((s.DepthM - TrailSnowRules.BareDepthM) /
                                                              (PatchyFullM - TrailSnowRules.BareDepthM)) * LookCoverSteps);
                    int lift = (int)math.round(math.min(MaxDepthLiftM, DepthLiftPerM * math.max(0f, s.DepthM)) / LookLiftStepM);
                    h = h * 31 + (surface | (cover << 8) | (lift << 12) | (wear << 20));
                }
                return (h * 31 + TrailSnowRules.MeltStep(m)) * 2 + (m.MadeShows ? 1 : 0);   // the melt look; the made snow drawn or not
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

        // ---- textures (RGBA32, row-major from the bottom row). Albedo textures are sRGB textures (TrailRibbonSystem.Tex): the snow
        // surfaces write LINEAR values through PutLinear (sRGB-encoded bytes), so SnowLinear is what renders (a byte of 0.88 would read
        // as 0.75 linear).

        public const int NaturalTextureSize = 512;   // natural and chop: 512 px over 44.8 m (natural) and 22.4 m (chop)
        public const float PackedTileScale = 0.5f;   // the chop tiles 2 x TileM (22.4 m): 4.4 cm a pixel for the ski tracks

        /// <summary>The material tiling of a surface's textures (HDRP _BaseColorMap_ST.xy; the mesh UV is meters / TileM).</summary>
        public static float TileScale(byte surface) =>
            surface == SurfaceNatural ? NaturalTileScale : surface == SurfacePacked ? PackedTileScale : 1f;

        /// <summary>The texture size of a surface's textures (the debris pair and the groomed / icy pairs 256, natural and chop 512).</summary>
        public static int TextureSizeOf(byte surface, int baseSize) =>
            surface == SurfaceNatural || surface == SurfacePacked ? NaturalTextureSize : baseSize;

        /// <summary>The corduroy albedo, mean GroomedLinear: across (x) the groomer passes (PassOf, two per tile; soft steps, a
        /// square stripe reads as striped fabric from far away) and grooves every GroovePitchM a touch darker in the bottoms;
        /// along (y) faint low-frequency noise so the tile does not read.</summary>
        public static byte[] CorduroyAlbedo(int size)
        {
            float grooves = TileM / GroovePitchM;
            var m = new float[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size, v = (y + 0.5f) / size;
                    float pass = 1f + PassOf(u * TileM);   // two passes across the tile, soft steps and an overlap seam
                    float groove = 0.5f + 0.5f * math.sin(u * grooves * 2f * math.PI);
                    float g = 1f - 0.03f * (1f - groove);
                    float n = 1f + 0.01f * (math.sin(v * 2f * math.PI * 3f + u * 2f * math.PI) + math.sin(v * 2f * math.PI * 7f));   // whole cycles: tiles
                    m[y * size + x] = pass * g * n;
                }
            return AlbedoOf(m, size, GroomedLinear);
        }

        /// <summary>The corduroy pass shade at <paramref name="acrossM"/> m across the tile (0..TileM): +PassShade on the first pass,
        /// -PassShade on the second, soft steps over PassEdgeM, and -PassSeamShade over PassSeamM at each pass boundary. Wraps at TileM.</summary>
        public static float PassOf(float acrossM)
        {
            float half = 0.5f * TileM;
            float x = acrossM - math.floor(acrossM / TileM) * TileM;
            float d0 = math.min(x, TileM - x), d1 = math.abs(x - half);       // distance to the two boundaries (0 / TileM and the middle)
            float edge = math.min(d0, d1);
            float side = x < half ? 1f : -1f;
            float step = side * math.smoothstep(0f, PassEdgeM, edge);
            float seam = 1f - math.smoothstep(0f, PassSeamM, edge);
            return PassShade * step - PassSeamShade * seam;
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

        /// <summary>The natural snow height (m) at tile coordinates (u, v) of the natural tile (TileM / NaturalTileScale = 44.8 m): five
        /// octaves of wrapping value noise from 9 m wind swells down to 0.46 m grain, prime lattice periods so no octave lines up with
        /// another and nothing repeats inside the tile. No direction.</summary>
        public static float NaturalHeight(float u, float v) =>
            0.08f * TileNoise(u, v, 5, 0xA11u) + 0.035f * TileNoise(u, v, 11, 0xA12u) + 0.012f * TileNoise(u, v, 23, 0xA13u) +
            0.005f * TileNoise(u, v, 47, 0xA14u) + 0.002f * TileNoise(u, v, 97, 0xA15u);

        /// <summary>The natural snow normal map: the gradient of NaturalHeight (soft, non-periodic inside its 44.8 m tile, no direction).</summary>
        public static byte[] NaturalNormal(int size, float relief = 2.5f)
        {
            float tileM = TileM / NaturalTileScale;
            return NormalFromHeight(NaturalHeight, size, tileM, relief);
        }

        /// <summary>The natural albedo, mean SnowLinear: the swells' crests a touch brighter (+-2 %), no pattern.</summary>
        public static byte[] NaturalAlbedo(int size)
        {
            var m = new float[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size, v = (y + 0.5f) / size;
                    m[y * size + x] = 1f + 0.02f * (2f * TileNoise(u, v, 7, 0xB01u) - 1f) + 0.01f * (2f * TileNoise(u, v, 31, 0xB02u) - 1f);
                }
            return AlbedoOf(m, size, SnowLinear);
        }

        /// <summary>The chop height (m) at tile coordinates of the chop tile (TileM / PackedTileScale = 22.4 m): a skied-off groomer in the
        /// afternoon. Loose snow pushed into small round heaps (ChopPiles) with scraped smooth snow between them, a few soft wide ski tracks
        /// down the fall line (v), and whole smooth patches a few meters across where the slope was scraped flat (ChopRough). No narrow
        /// groove and no sharp edge: a 12 cm groove at relief 2.2 drew dark crack lines (dry mud, crumpled foil).</summary>
        public static float ChopHeight(float u, float v)
        {
            float rough = ChopRough(u, v);
            float h = rough * ChopPiles(u, v);
            float tileM = TileM / PackedTileScale;
            for (int i = 0; i < ChopTracks; i++)
            {
                uint s = 0xC100u + (uint)i;
                float x0 = Hash01((uint)i, 1u, s), phase = Hash01((uint)i, 2u, s);
                int turns = 2 + (int)(Hash01((uint)i, 3u, s) * 3f);                          // 2-4 turn pairs per tile: 5.6-11 m apart
                float amp = (0.5f + 1.0f * Hash01((uint)i, 4u, s)) / tileM;                  // 0.5-1.5 m sideways: no flat traverse
                float w = TileNoise1(v * 4f, 4, s ^ 0x77u);                                  // the track comes and goes along the slope
                if (w < 0.4f)
                    continue;
                float cx = x0 + amp * math.sin(2f * math.PI * (v * turns + phase));
                float dxdv = amp * 2f * math.PI * turns * math.cos(2f * math.PI * (v * turns + phase));
                float d = math.abs(Wrap(u - cx)) * tileM / math.sqrt(1f + dxdv * dxdv);   // m across the track
                float t = math.saturate(d / ChopTrackHalfM);
                float profile = 0.5f + 0.5f * math.cos(math.PI * t);                       // a round trough, no edge
                h -= ChopTrackDepthM * Smooth(math.saturate((w - 0.4f) / 0.3f)) * profile;
            }
            return h;
        }

        /// <summary>The heaps of loose snow (m, 0 between them): round mounds 0.6-1.3 m across, up to about 4 cm high, spread evenly (a
        /// cluster of big heaps is remembered and reads as the 22.4 m tile repeating from far away).</summary>
        public static float ChopPiles(float u, float v)
        {
            // a wrapping warp of about half a cell rounds the heaps off the noise lattice (no square blobs)
            float wu = u + 0.035f * (TileNoise(u, v, 7, 0xC04u) - 0.5f), wv = v + 0.035f * (TileNoise(u, v, 7, 0xC05u) - 0.5f);
            float big = Smooth(math.saturate((TileNoise(wu, wv, 17, 0xC01u) - 0.45f) / 0.4f));
            float small = Smooth(math.saturate((TileNoise(wu, wv, 37, 0xC02u) - 0.5f) / 0.4f));
            return 0.03f * big + 0.015f * small + 0.004f * TileNoise(u, v, 61, 0xC03u);
        }

        /// <summary>How rough the chop is, ChopRoughMin (scraped smoother) to 1: a 2 m field, so the heaps vary without a pattern that
        /// repeats visibly every 22.4 m. The larger smooth patches of a fully worn trail are the ribbon's own (WearShareMax).</summary>
        public static float ChopRough(float u, float v) => ChopRoughMin + (1f - ChopRoughMin) * Smooth(math.saturate((TileNoise(u, v, 11, 0xC0Fu) - 0.3f) / 0.4f));

        public const float ChopRoughMin = 0.35f;

        public const int ChopTracks = 14;
        public const float ChopTrackHalfM = 0.3f;     // the trough of a track: 60 cm across (the snow pushed aside)
        public const float ChopTrackDepthM = 0.006f;  // and its depth
        public const float ChopRelief = 1.6f;

        /// <summary>The chop (worn, ungroomed) normal map: the gradient of ChopHeight.</summary>
        public static byte[] PackedNormal(int size, float relief = ChopRelief) => NormalFromHeight(ChopHeight, size, TileM / PackedTileScale, relief);

        /// <summary>The chop albedo: 3 % grayer than the snow (traffic), the loose heaps a touch brighter than the scraped snow between.</summary>
        public static byte[] PackedAlbedo(int size)
        {
            var m = new float[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size, v = (y + 0.5f) / size;
                    m[y * size + x] = 1f + 0.6f * ChopRough(u, v) * ChopPiles(u, v) + 0.012f * (2f * TileNoise(u, v, 9, 0xC21u) - 1f);
                }
            return AlbedoOf(m, size, SnowLinear * ChopShade);
        }

        /// <summary>The icy albedo, mean IceLinear (~0.6 in sRGB, blue-gray, so it does not read as snow): scraped streaks down the
        /// fall line, +-8 %.</summary>
        public static byte[] IcyAlbedo(int size)
        {
            var m = new float[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size, v = (y + 0.5f) / size;
                    m[y * size + x] = 1f + 0.08f * (2f * IceStreaks(u, v) - 1f) + 0.03f * (2f * TileNoise(u, v, 5, 0xD02u) - 1f);
                }
            return AlbedoOf(m, size, IceLinear);
        }

        /// <summary>Ice streak strength at (u, v) 0..1: thin scrapes along the fall line (v), their spacing and length irregular.</summary>
        public static float IceStreaks(float u, float v)
        {
            float x = u * 61f + 0.35f * TileNoise(u, v, 3, 0xD11u) * 61f / 3f;   // the streaks wander a little across
            float fx = x - math.floor(x);
            uint ix = (uint)((int)math.floor(x) % 61 + 61) % 61;
            float line = math.saturate(1f - math.abs(fx - 0.5f) / (0.1f + 0.3f * Hash01(ix, 7u, 0xD12u)));
            return line * TileNoise1(v * 2f + Hash01(ix, 8u, 0xD13u) * 2f, 2, 0xD14u ^ ix);
        }

        /// <summary>The icy normal map: a faint scraped-streak relief (the streaks as shallow grooves), so a low sun draws specular streaks.</summary>
        public static byte[] IcyNormal(int size, float relief = 0.6f) => NormalFromHeight((u, v) => -0.004f * IceStreaks(u, v), size, TileM, relief);

        /// <summary>sRGB encoding of a linear value (IEC 61966-2-1).</summary>
        public static float LinearToSrgb(float c) =>
            c <= 0.0031308f ? 12.92f * c : 1.055f * math.pow(c, 1f / 2.4f) - 0.055f;

        /// <summary>sRGB decoding of a byte value 0..1.</summary>
        public static float SrgbToLinear(float c) =>
            c <= 0.04045f ? c / 12.92f : math.pow((c + 0.055f) / 1.055f, 2.4f);

        /// <summary>The mean linear color of an sRGB albedo texture (what a material samples).</summary>
        public static float3 MeanLinear(byte[] px)
        {
            double r = 0, g = 0, b = 0;
            int n = px.Length / 4;
            for (int i = 0; i < px.Length; i += 4)
            {
                r += SrgbToLinear(px[i] / 255f);
                g += SrgbToLinear(px[i + 1] / 255f);
                b += SrgbToLinear(px[i + 2] / 255f);
            }
            return new float3((float)(r / n), (float)(g / n), (float)(b / n));
        }

        /// <summary>An sRGB albedo texture of <paramref name="mean"/> (linear) times a pattern <paramref name="m"/> normalized to mean 1.</summary>
        private static byte[] AlbedoOf(float[] m, int size, float3 mean)
        {
            double sum = 0;
            for (int i = 0; i < m.Length; i++)
                sum += m[i];
            float k = sum > 0 ? (float)(m.Length / sum) : 1f;
            var px = new byte[size * size * 4];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    PutLinear(px, x, y, size, mean * (m[y * size + x] * k));
            return px;
        }

        /// <summary>A normal map from a height field (m) over a tile of <paramref name="tileM"/> m: central differences that wrap.</summary>
        private static byte[] NormalFromHeight(Func<float, float, float> height, int size, float tileM, float relief)
        {
            var h = new float[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    h[y * size + x] = height((x + 0.5f) / size, (y + 0.5f) / size);
            float pxM = tileM / size;
            var px = new byte[size * size * 4];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = (h[y * size + (x + 1) % size] - h[y * size + (x + size - 1) % size]) / (2f * pxM);
                    float dy = (h[((y + 1) % size) * size + x] - h[((y + size - 1) % size) * size + x]) / (2f * pxM);
                    PutNormal(px, x, y, size, math.normalize(new float3(-dx * relief, -dy * relief, 1f)));
                }
            return px;
        }

        /// <summary>Smooth value noise 0..1 that wraps on the unit tile: <paramref name="period"/> lattice cells per tile.</summary>
        public static float TileNoise(float u, float v, int period, uint seed)
        {
            float x = (u - math.floor(u)) * period, y = (v - math.floor(v)) * period;
            int ix = (int)math.floor(x), iy = (int)math.floor(y);
            float tx = Smooth(x - ix), ty = Smooth(y - iy);
            uint x0 = (uint)(ix % period), x1 = (uint)((ix + 1) % period), y0 = (uint)(iy % period), y1 = (uint)((iy + 1) % period);
            float a = math.lerp(Hash01(x0, y0, seed), Hash01(x1, y0, seed), tx), b = math.lerp(Hash01(x0, y1, seed), Hash01(x1, y1, seed), tx);
            return math.lerp(a, b, ty);
        }

        /// <summary>Smooth 1-D value noise 0..1 that wraps every <paramref name="period"/>.</summary>
        public static float TileNoise1(float x, int period, uint seed)
        {
            float f = x - math.floor(x / period) * period;
            int i = (int)math.floor(f);
            return math.lerp(Hash01((uint)(i % period), 0x71u, seed), Hash01((uint)((i + 1) % period), 0x71u, seed), Smooth(f - i));
        }

        private static float Wrap(float x) => x - math.round(x);

        // ---- debris textures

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

        /// <summary>The smoothness per surface (HDRP _Smoothness): groomed 0.25, chop 0.2, natural 0.3 (a little sparkle), icy 0.85
        /// (specular streaks under a low sun), the scoured bed AvalancheLookRules.ScourSmoothness.</summary>
        public static float Smoothness(byte surface) =>
            surface == SurfaceIcy ? 0.85f : surface == SurfacePacked ? 0.23f : surface == SurfaceNatural ? 0.3f :   // chop near the corduroy's sheen: no sheen step at the patch line
            surface == SurfaceDebris ? AvalancheLookRules.ScourSmoothness : 0.25f;

        private static void Put(byte[] px, int x, int y, int size, float3 rgb, float a)
        {
            int i = (y * size + x) * 4;
            px[i] = (byte)math.round(math.saturate(rgb.x) * 255f);
            px[i + 1] = (byte)math.round(math.saturate(rgb.y) * 255f);
            px[i + 2] = (byte)math.round(math.saturate(rgb.z) * 255f);
            px[i + 3] = (byte)math.round(math.saturate(a) * 255f);
        }

        /// <summary>A linear color into an sRGB texture's bytes (the snow surfaces).</summary>
        private static void PutLinear(byte[] px, int x, int y, int size, float3 rgb) =>
            Put(px, x, y, size, new float3(LinearToSrgb(math.saturate(rgb.x)), LinearToSrgb(math.saturate(rgb.y)), LinearToSrgb(math.saturate(rgb.z))), 1f);

        private static void PutNormal(byte[] px, int x, int y, int size, float3 n) =>
            Put(px, x, y, size, 0.5f + 0.5f * n, 1f);
    }
}
