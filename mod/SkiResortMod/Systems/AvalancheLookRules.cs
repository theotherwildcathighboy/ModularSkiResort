// The look of a slide: debris, motion, start and stop areas. Pure: System + Unity.Mathematics + TrailRules / TrailRibbonRules,
// so tests/TrailBatch lays it headless and writes the previews.
// Nothing here is saved: every number derives from the saved debris span (SkiTrailHazard m_DebrisFromCm..m_DebrisToCm), the trail's
// shape and its seed.
//
// A slide reads as four zones along the trail's spine (arc length s, offset o across):
//   Start zone  [CrownM, FromM]: CrownM lies StartZone(span) above the saved span: the hazard rules' steepest window (30 m) plus 10 % of
//               the span (longer on long slides; derived, nothing saved). The crown is an
//               arch across the trail (highest in the middle, CrownAt) with small jags; the flanks run down each side and close in a
//               little. Inside lies the bed surface.
//   Track       [FromM, HeadM]: narrower, with uneven sides.
//   Deposit     [HeadM, toe]: the debris fans out again. HeadM = ToM less SlideWidthRules.DepositM of the span.
//   In the game the spine is the slide's own (SlideLook.Shape) and SlideWidthRules gives its sides and the fingers of its toe.
// Who draws what:
//   The ribbon  (TrailRibbonRules.Lay) splits its triangles on Distance's zero as before. Inside, it draws ONE flat surface at
//               BedLiftM: the scoured bed and track (ScourAlbedo / ScourNormal: hard, a little darker and bluer, fall-line streaks). It is
//               the base under everything else, so no relief vertex ever needs to meet a ribbon vertex.
//   The curb    (Curb) a strip along the crown and the flanks: the snow outside the line rises in a wedge of RimWidthM to a lip
//               RimHeight above it, then drops in a near-vertical crown face to the bed. The terrain is never touched: the step is
//               built upward. The wedge leaves the ribbon's own snow where it rises above it (two opaque surfaces crossing, no seam to
//               stitch); the face's foot ends under the bed. The lip sits FaceInsetM inside the line, so the ribbon's split line
//               (points every 1-2.5 m) is always under the wedge.
//   The pile    (Pile) the debris itself, at most ReliefVertexCap vertices a slide. Two parts in one mesh:
//               the base, a grid (BaseCellM) over the deposit: a solid mound (PileTop, side levees, lobes, a rounded steep front,
//               furrows) on PileGround, at least PileFloorM thick below the head: the bed never shows through it (TrailBatch TB-AL7).
//               Only the ragged film above the head drops to HideLiftM under the ground; no hole is cut, the depth test draws the edge.
//               the blocks, real rounded lumps (0.35-1.5 m x BlockScale on a deep pile, most of them small: the cube of a roll; an irregular outline of 5-7
//               sides, three rings and a center, smooth normals, 16-22 vertices each; small blocks, nothing that
//               reads as a crate): on the mound, denser and larger toward the toe and the middle, single ones at the
//               ragged edge, and along the track's sides as remnants standing on the bed. A block stands on the ground's plane at
//               its center (ReliefPlan.Anchor): the drape samples the terrain once per block, so rough ground cannot shear it.
//               The block textures (BlockAlbedo, BlockNormal) draw what is too small for geometry: lumps 0.6-1.1 m, chunks
//               0.3-0.6 m and a grain, with blue-gray crevices. LOD 1: the base at twice the cell, the blocks from BlockLodM.
// Normals: a relief vertex carries its normal relative to flat ground (Rel); the draped normal adds the terrain's slope (WorldNormal).
// Dirt: the second block albedo (light brown streaks, DirtStrength) only for a slide that crossed thin snow or trees (Dirty).
// Motion (SkiHazardSystem, TrailRibbonSystem): ShownToM draws the slide only down to a line (the start zone first); the pile is a
// separate object that rises out of the bed after the cloud passed and sinks again while the debris is cleared.

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>One slide as the look reads it. All in m along the trail's spine.</summary>
    internal struct SlideLook
    {
        public float FromM, ToM;     // the saved debris span
        public float CrownM;         // the crown (the start zone's top)
        public float HeadM;          // where the deposit begins
        public float ShownToM;       // motion: drawn only down to here; AvalancheLookRules.ShownAll = all of it
        public byte Kind;            // AvalancheLookRules.SlideNatural / SlideControlled
        public byte SizeClass;       // the avalanche's size 1..5 (0: by its length only, the controlled release)
        public bool Dirty;           // the slide ran over thin snow or bare ground: the dirt accent
        // the slide's own frame (SlidePathRules.Frame): the arcs above run along it, off the trail where the slope goes. Null (the
        // tests): the arcs run along the trail's spine. Derived from the terrain, never written after it is set.
        public TrailShape Shape;
        public float HalfCapM;                  // the track's half width cap (0: AvalancheSlabRules.HalfCap of the length)
        public float TrailFromM, TrailToM;      // the stretch of the trail's own spine it covers (with Shape: the snow under it)
        public uint Seed;                       // with Shape: the slide's seed (its release point), the same on every trail it crosses
        public float2[] Sides;                  // with Shape: SlideWidthRules.Sides, the snow's half widths along the frame, and the fingers of its end. Null (the
        public SlideToe Toe;                    // tests on a straight trail): shares of the room between the trail's walls. Never written after they are set
        public TrailShape[] Over;               // with Shape: the trails whose ribbon draws the bed (Curb draws the rest)
        public bool Crossed;                    // the slide came from another trail: this one draws the bed only

        public bool Any => ToM > FromM;

        /// <summary>The slide's length crown to toe (m along the spine): its width caps read it (AvalancheSlabRules).</summary>
        public float LengthM => math.max(0f, ToM - CrownM);

        /// <summary>The track's half width cap (m).</summary>
        public float HalfCap => HalfCapM > 0f ? math.min(HalfCapM, AvalancheSlabRules.HalfCap(LengthM, 2f * HalfCapM)) : AvalancheSlabRules.HalfCap(LengthM);

        /// <summary>The slide of a saved debris span.</summary>
        public static SlideLook Of(float fromM, float toM, byte kind = AvalancheLookRules.SlideNatural)
        {
            var k = new SlideLook { FromM = fromM, ToM = toM, Kind = kind, ShownToM = AvalancheLookRules.ShownAll };
            if (!(toM > fromM))
                return k;
            float span = toM - fromM;
            k.CrownM = math.max(math.min(AvalancheLookRules.CrownMinM, fromM), fromM - AvalancheLookRules.StartZone(span));
            k.HeadM = toM - SlideWidthRules.DepositM(span);
            return k;
        }

        /// <summary>A key of everything the look draws from (0 = no slide).</summary>
        public int Key()
        {
            if (!Any)
                return 0;
            unchecked
            {
                int h = (int)math.round(FromM * 100f) * 31 + (int)math.round(ToM * 100f);
                h = h * 31 + (ShownToM >= AvalancheLookRules.ShownAll ? -1 : (int)math.round(ShownToM * 100f));
                h = (h * 31 + SizeClass) * 31 + Kind * 2 + (Dirty ? 1 : 0);
                if (Shape != null)
                {
                    float2 a = Shape.Pos[0], b = Shape.Pos[Shape.Count / 2], c = Shape.Pos[Shape.Count - 1];
                    h = ((h * 31 + (int)math.round(HalfCapM * 10f)) * 31 + (int)math.hash(new float4(a, b))) * 31 + (int)math.hash(c) + (Crossed ? 1 : 0) + (Over != null ? 2 * Over.Length : 0);
                    if (Sides != null)
                        for (int i = 0; i < Sides.Length; i += 16)   // the ground beside the path changes them too
                            h = h * 31 + (int)math.hash(Sides[i]);
                }
                return h == 0 ? 1 : h;
            }
        }
    }

    /// <summary>A trail's spine as a frame: the plan point at (arc, offset), the half width at an arc. The same mapping as the ribbon's
    /// rows (the tangent over +-6 m).</summary>
    internal sealed class SpineFrame
    {
        private readonly float2[] m_Pos;
        private readonly float[] m_Width, m_Arc;
        public readonly float LengthM;

        public SpineFrame(TrailShape s)
        {
            m_Pos = s.Pos;
            m_Width = s.Width;
            m_Arc = TrailRules.Arc(s.Pos);
            LengthM = m_Arc[m_Arc.Length - 1];
        }

        public float Half(float atM)
        {
            float d = math.clamp(atM, 0f, LengthM);
            int j = TrailRules.SegmentAt(m_Arc, d);
            float span = math.max(1e-4f, m_Arc[j + 1] - m_Arc[j]);
            return 0.5f * math.lerp(m_Width[j], m_Width[j + 1], math.saturate((d - m_Arc[j]) / span));
        }

        /// <summary>The spine's unit tangent at <paramref name="atM"/> (over +-6 m, as Point); +offset is (t.y, -t.x).</summary>
        public float2 Tangent(float atM)
        {
            float d = math.clamp(atM, 0f, LengthM);
            float2 t = TrailRules.PointAt(m_Pos, m_Arc, math.min(LengthM, d + 6f)) - TrailRules.PointAt(m_Pos, m_Arc, math.max(0f, d - 6f));
            float tl = math.length(t);
            return tl > 1e-4f ? t / tl : new float2(0f, 1f);
        }

        public float2 Point(float atM, float offM)
        {
            float d = math.clamp(atM, 0f, LengthM);
            float2 c = TrailRules.PointAt(m_Pos, m_Arc, d);
            float2 t = TrailRules.PointAt(m_Pos, m_Arc, math.min(LengthM, d + 6f)) - TrailRules.PointAt(m_Pos, m_Arc, math.max(0f, d - 6f));
            float tl = math.length(t);
            t = tl > 1e-4f ? t / tl : new float2(0f, 1f);
            return c + new float2(t.y, -t.x) * offM + t * (atM - d);
        }
    }

    /// <summary>A slide with a frame of its own (SlideLook.Shape) as a field over the plan: a ribbon that runs another way asks it per
    /// vertex (worker thread; TrailRibbonRules.Lay).</summary>
    internal sealed class SlideField
    {
        private readonly SlideLook m_Look;
        private readonly SpineFrame m_Frame;
        private readonly float2 m_Lo, m_Hi;
        private readonly float m_Reach;

        public SlideField(in SlideLook k)
        {
            m_Look = k;
            m_Frame = new SpineFrame(k.Shape);
            m_Reach = AvalancheSlabRules.DepositFan * k.HalfCap + 10f;
            HazardSlideRules.CorridorBounds(k.Shape.Pos, m_Reach, out m_Lo, out m_Hi);
        }

        /// <summary>(arc, offset) of a plan point in the slide's frame: SpineFrame.Point turned around, exact where the frame does not fold.</summary>
        public float2 Locate(float2 q)
        {
            TrailRules.DistanceToSpine(m_Look.Shape, q, out float s, out _);
            float o = 0f;
            for (int i = 0; i < 4; i++)
            {
                float2 t = m_Frame.Tangent(s), e = q - m_Frame.Point(s, o);
                s = math.clamp(s + math.dot(e, t), 0f, m_Frame.LengthM);
                o += math.dot(e, new float2(t.y, -t.x));
            }
            return new float2(s, o);
        }

        /// <summary>AvalancheLookRules.Distance at a plan point: m inside the slide, negative outside.</summary>
        public float At(float2 q)
        {
            if (math.any(q < m_Lo) || math.any(q > m_Hi))
                return -TrailRibbonRules.FarM;
            float far = TrailRules.DistanceToSpine(m_Look.Shape, q, out _, out _);
            if (far > m_Reach)
                return m_Reach - far - 1f;
            float2 p = Locate(q);
            return AvalancheLookRules.Distance(p.x, p.y, m_Frame.Half(p.x), m_Look, m_Look.Seed);
        }
    }

    /// <summary>Relief over the ribbon: vertices in plan with a lift over the terrain, UVs, the normal relative to flat ground, and the
    /// triangles per relief surface (final winding: the faces look up).</summary>
    internal sealed class ReliefPlan
    {
        public float2[] Xz;
        public float[] Lift;
        public float2[] Uv;
        public float3[] Rel;
        public float2[] Anchor;    // the plan point whose ground plane the vertex stands on (its own point, or its block's center)
        public int[][] Tri;        // AvalancheLookRules.ReliefSlab / ReliefFace / ReliefBlocks / ReliefBed
        public float CellM;        // the pile's cell (0 for the curb)
        public float TopM;         // the highest lift (the pile's rise and sink travel)
        public int BaseVertices;   // the pile's base grid: its first vertices (0 for the curb)
        public float GroundChordM; // the drape's chord (AvalancheLookRules.PileGround; 0: the plain terrain)
        public float ChordFromM = float.MinValue;   // a vertex with a lift under this stands on the plain terrain all the same (Curb: what ends in the ground)
        public int Vertices => Xz == null ? 0 : Xz.Length;
        public int Triangles => Tri == null ? 0 : (Tri[0].Length + Tri[1].Length + Tri[2].Length + Tri[3].Length) / 3;
    }

    internal static class AvalancheLookRules
    {
        public const byte SlideNatural = 0, SlideControlled = 1;
        public const float ShownAll = 1e9f;
        public const int ReliefSlab = 0, ReliefFace = 1, ReliefBlocks = 2, ReliefBed = 3, ReliefSurfaces = 4;

        // ---- zones
        public const float StartZoneM = 30f;           // = HazardSlideRules' steepest window (TrailRules.GradeWindowM): the start zone above the span
        public const float StartZoneSpanShare = 0.10f; // a long slide's start zone is longer (30 m + 10 % of the saved span)
        public const float CrownMinM = 4f;             // the crown never lies nearer to the trail's top end
        public const float DepositShare = 0.45f, DepositMinM = 22f, DepositMaxM = 110f, DepositLongShare = 0.25f, DepositSpanShare = 0.75f;   // over DepositMaxM a longer slide adds DepositLongShare
        public const float StartShareTop = 0.86f, StartShareLow = 0.74f;   // the slab's half width, as a share of the room, at the crown and at its lower end
        public const float TrackShare = 0.52f, TrackUneven = 0.16f, TrackUnevenM = 30f;
        public const float CrownArchShare = 0.30f, CrownArchMaxM = 7f;     // the crown's arch: its ends lie this far down the trail
        public const float CrownJagM = 0.7f, CrownJagWaveM = 4.5f;
        public const float CrownStepShare = 0.09f, CrownStepWave = 0.55f;   // a large slide's crown also runs up and down in steps (shares of its half width)
        public const float CrownRoundM = 2.5f;         // where the crown meets a flank
        public const float ShownRoundM = 3f;
        public const float DebrisClearM = 12f;         // this far above the deepest notch the toe is not looked at
        // ---- the ribbon's part
        public const float BedLiftM = 0.07f;           // the scoured bed and track over the terrain
        public const float BedOutLiftM = 0.12f, BedCellM = 2f, BedUnderM = 2.5f;   // the bed outside the trails (Bed): its lift, its grid, how far into a trail it dives under the ribbon
        public const float BedHemM = 0.6f;             // its hem: from the slide's line it goes this far out into the ground, so its edge never floats
        public const float BedBlendM = 2f;             // the ribbon's lift turns from snow to bed over this across the line
        // ---- the curb
        public const float RimMinM = 0.6f, RimMaxM = 1.2f, RimControlledM = 0.6f;   // the crown face's height by the slide's size (a thinner face read as a drawn line)
        public const float RimLowShare = 0.45f;        // the flank's height at the start zone's lower end, as a share of the crown's
        public const float RimTailMaxM = 40f, RimTailShare = 0.4f, RimTailMinM = 4f;    // the flanks run out over this much of the track
        public const float RimWidthM = 5.5f;           // the wedge behind the lip
        public const float FaceInsetM = 0.25f;         // the lip lies this far inside the line
        public const float SnowTopM = TrailRibbonRules.BaseLiftM + TrailRibbonRules.MaxDepthLiftM + TrailRibbonRules.OverlapBiasM;   // the ribbon's highest snow
        public const float CurbStepM = 0.75f;          // samples along the line
        public const float WallKeepM = 0.6f;           // no relief vertex nearer to the trail's wall
        // ---- the pile
        // the mound's height at the toe's middle by size: natural PileMinM..PileMaxM, a controlled release PileControlledM..MaxM.
        // UNVERIFIED as a depth: the avalanche size tables give volumes, not depths (EAWS: medium about 1,000 m3, large about
        // 10,000 m3). Over our deposit's plan (about 2,500 m2 for a 150 m slide) that is 0.4 m to 4 m mean; the toe's middle is the deepest.
        public const float PileMinM = 1.5f, PileMaxM = 3.5f, PileControlledM = 1.0f, PileControlledMaxM = 2.0f, PileSize1M = 0.6f, PileSize2M = 1.2f;
        public const float PileHeadShare = 0.30f;      // the mound at the deposit's head, as a share of the toe's
        public const float PileMeanShare = 0.4f;       // the mean height of the whole deposit, as a share of the pile's (VolumeM3)
        public const float PileSideDrop = 0.45f;       // the mound falls this share toward the sides ...
        public const float LeveeShare = 0.32f, LeveeAt = 0.8f, LeveeWide = 0.13f;   // ... then rises again to a levee along each side (across 0..1)
        public const float PileFloorM = 0.35f, FloorRunM = 1.2f;   // below the head the debris is never thinner (reached this far inside the line)
        public const float LobeShare = 0.14f, LobeWaveM = 17f;   // the deposit's sides bulge in lobes (a share of the capped width)
        public const float ToeLobeM = 4f, ToeLobeWaveM = 9f;     // the toe's lobes: up to this far back from the toe line
        public const float FrontMinM = 1.2f, FrontRun = 1.0f;   // the mound's front: its height is reached this far inside the line (m, and per m of height)
        public const float GroundChordM = 3f;          // PileGround: the ribbon's triangles span up to about this (RowStepM rows, the diagonal)
        public const float FurrowShare = 0.2f, FurrowMinM = 5.5f, FurrowMaxM = 8f;
        public const float BlockLatticeM = 1.15f;       // one block per lattice cell at most
        public const float BlockDensity = 0.9f;       // the share of cells with a block where the debris is dense
        public const float BlockMinM = 0.35f, BlockMaxM = 1.5f, BlockHeightM = 0.7f;   // a block's long side; most are small (the cube of a roll: owner pick "more, smaller blocks")
        public const float BlockScaleRefM = 1.5f, BlockScaleMax = 1.4f;   // a deeper pile has larger blocks: x pile / BlockScaleRefM, 1 to BlockScaleMax
        public const float BlockMaxHeightM = 1.0f;     // no block is taller over its base (HazardWorldRules.BridgeClearanceM reads it)
        public const float BlockEdgeM = 0.5f;          // no block's center nearer to the slide's line
        public const float BlockLodM = 0.8f;           // LOD 1 keeps the blocks from this size
        public const float BlockSinkM = 0.35f;         // a block's foot under the mound's surface
        public const int BlockSidesMin = 5, BlockSidesMax = 7;   // an irregular outline, never a square
        public const int BlockVertices = 19;           // three rings and a center at 6 sides (the cap's estimate; BlockVerticesMax is the bound)
        public const int BlockVerticesMax = 3 * BlockSidesMax + 1;
        public const float ControlledBlockShare = 0.75f;
        public const int LeveeLanes = 4;
        public const float DenseM = 3.5f;              // full debris cover from this far inside the line
        public const float RaggedMaxM = 14f;           // the debris thins out this far above the deposit's head
        public const float LeveeWidthM = 4.5f;         // side remnants along the track
        public const float HideLiftM = -0.35f;         // "no debris here": under the bed and the ground
        public const float BaseCellM = 0.8f;           // the mound's grid
        public const float BaseBudget = 0.25f;         // the base's share of the cap at most
        public const float PileMostM = 4.9f;           // no part of the pile stands higher: it lies under a bridge (HazardWorldRules.BridgeClearanceM)
        public const float BaseJitterM = 0.14f;        // the base's vertices move up or down by this (LOD 0's grid; LOD 1 has its own)
        public const float BaseShowM = 0.1f;           // the mound shows from this height (under it the bed shows)
        public const int ReliefVertexCap = 32000;      // LOD 0, per slide
        // ---- textures
        public const float BlockTileM = 19.2f;         // 512 px: 3.75 cm a pixel
        public const int BlocksMedium = 21, BlocksSmall = 37;   // cells per tile: lumps 0.6-1.1 m, chunks 0.3-0.6 m (texture only)
        public const int BlockTextureSize = 512;
        public const float ScourSmoothness = 0.45f, BlockSmoothness = 0.15f;
        /// <summary>The pile's color: a block's top is ScourLinear times BlockTop (LINEAR), a crevice is the top's sRGB value times
        /// BlockCrevice. The pile takes its hue from the bed: the game's snow is bluish, and a pure white pile beside it looks pink. With
        /// the crevices the mean is about 10 % darker than the bed and a little grayer (TrailBatch TB-AL6); the game draws the rough pile
        /// about 5 % darker still.</summary>
        public static readonly float3 BlockTop = new float3(1.14f, 1.115f, 1.08f), BlockCrevice = new float3(0.80f, 0.81f, 0.825f);
        public const float DirtStrength = 0.22f;       // owner pick "light": the dirt accent's share where a streak is (was 0.55)
        public const float DirtSnowM = 0.25f;          // "only where it fits": a slide is dirty when it crossed snow thinner than this, or trees
        // ---- motion (game seconds on the simulation clock, as the cloud) and cleanup (game hours)
        public const float PileRiseS = 6f;             // the pile rises out of the bed over this, after the front reached the toe
        public const float PileTravelM = 0.5f;         // the hidden pile lies this far under its own height
        public const float SinkPatrolH = 6f, SinkNoPatrolH = 12f, SinkControlledH = 1f;   // the pile sinks over the last hours before the debris is cleared
        public const float ForestDirtBelow = 0.98f;    // the hazard rules' forest anchor under this = trees stood in the start zone
        public const float LodFarM = 165f, LodNearM = 135f;   // the pile's LOD 1 from LodFarM, back to LOD 0 under LodNearM (150 m with hysteresis)
        // a controlled release runs this far past the start zone, by the danger: 110 m + its 41 m start zone = 151 m crown to toe,
        // AvalancheSlabRules.ControlLengthM (the median overall length of human-triggered slabs)
        public const float ControlRunMinM = 110f, ControlRunMaxM = 200f;

        /// <summary>The start zone's length above a saved span of <paramref name="spanM"/>: the hazard rules' steepest window plus
        /// StartZoneSpanShare of the span (nothing saved: the crown derives from the span).</summary>
        public static float StartZone(float spanM) => StartZoneM + StartZoneSpanShare * math.max(0f, spanM);

        /// <summary>0 for the smallest slide (60 m crown to toe) to 1 from 300 m.</summary>
        public static float Size(in SlideLook k) => math.saturate((k.ToM - k.CrownM - 60f) / 240f);

        /// <summary>The mound's height at the toe's middle (m): PileMinM..PileMaxM by length, a controlled release PileControlledM..MaxM, a
        /// size 1 or 2 slide PileSize1M / PileSize2M. The large sizes grow in length and width, not in height (the bridge clearance).</summary>
        public static float PileTop(in SlideLook k) =>
            k.Kind == SlideControlled ? math.lerp(PileControlledM, PileControlledMaxM, Size(k)) :
            k.SizeClass == 1 ? PileSize1M : k.SizeClass == 2 ? PileSize2M : math.lerp(PileMinM, PileMaxM, Size(k));

        /// <summary>The snow (m³) of a slide that comes down by itself, as its debris lies: the deposit's length x the slide's width x the pile's height x PileMeanShare
        /// (the mound falls toward its head and its sides, and the slide is narrower in places; TrailBatch AV-SW7 measures the drawn one).</summary>
        public static int VolumeM3(byte size, float lengthM, float halfWidthM)
        {
            float zone = SlidePathRules.ZoneOf(lengthM);
            float top = PileTop(new SlideLook { CrownM = 0f, ToM = lengthM, Kind = SlideNatural, SizeClass = size });
            return math.max(1, (int)math.round(SlideWidthRules.DepositM(math.max(0f, lengthM - zone)) * 2f * halfWidthM * PileMeanShare * top));
        }

        /// <summary>The blocks' size factor on a pile <paramref name="pileTopM"/> high: 1 up to BlockScaleRefM, at most BlockScaleMax.</summary>
        public static float BlockScale(float pileTopM) => math.clamp(pileTopM / BlockScaleRefM, 1f, BlockScaleMax);

        private static float Smooth(float t) => t * t * (3f - 2f * t);

        // ------------------------------------------------------------------------------------------------ motion, cleanup, LOD

        /// <summary>The stages of a slide <paramref name="elapsedS"/> game seconds after its release, the cloud's front reaching the
        /// toe after <paramref name="frontS"/> (AvalancheCloudRules.StaggerS). First the start zone alone (the crown breaks first), from
        /// half the front's run the whole bed (under the cloud), then the pile rises over PileRiseS. <paramref name="pile"/> 0..1.</summary>
        public static void Motion(float elapsedS, float frontS, float fromM, out float shownToM, out float pile, out bool moving)
        {
            shownToM = elapsedS < 0.5f * frontS ? fromM : ShownAll;
            pile = math.saturate((elapsedS - frontS) / PileRiseS);
            moving = elapsedS < frontS + PileRiseS;
        }

        /// <summary>The game hours over which the pile sinks before the debris is cleared.</summary>
        public static float SinkHours(byte kind, bool patrol, byte size = AvalancheSizeRules.Legacy) =>
            kind == SlideControlled ? SinkControlledH : math.min(patrol ? SinkPatrolH : SinkNoPatrolH, 0.5f * (float)AvalancheSizeRules.ClearHours(size, patrol));

        /// <summary>The pile's share (0..1) with <paramref name="hoursLeft"/> game hours until the debris is cleared.</summary>
        public static float Sink(float hoursLeft, float sinkHours) => math.saturate(hoursLeft / math.max(0.01f, sinkHours));

        /// <summary>The pile object's vertical offset (m, 0 or negative) at share <paramref name="share"/> of a pile <paramref name="topM"/>
        /// high: at 0 the whole pile lies PileTravelM under the ground.</summary>
        public static float PileOffset(float share, float topM) => -(1f - Smooth(math.saturate(share))) * (math.max(0f, topM) + PileTravelM);

        /// <summary>The pile's LOD at camera distance <paramref name="distM"/>: 1 from LodFarM, 0 under LodNearM, else as it was.</summary>
        public static int Lod(int was, float distM) => distM >= LodFarM ? 1 : distM <= LodNearM ? 0 : was;

        /// <summary>The dirt accent (light, only where it fits) only for a slide that crossed thin snow
        /// (<paramref name="minSnowM"/>: the thinnest snow on its span) or trees (the hazard rules' forest anchor of its start zone).</summary>
        public static bool Dirty(float minSnowM, float forestAnchor) => minSnowM < DirtSnowM || forestAnchor < ForestDirtBelow;

        /// <summary>How far a controlled release runs past the start zone (m), by the danger H.</summary>
        public static float ControlRun(double h) => math.lerp(ControlRunMinM, ControlRunMaxM, math.saturate((float)h));

        // ------------------------------------------------------------------------------------------------ the outline

        /// <summary>The slide's edge on side <paramref name="side"/> (0 left, 1 right) at arc <paramref name="atM"/>: m from the spine.
        /// SlideLook.Sides in the game. Without them the room is the half width less the debris side inset; the slab takes StartShareTop..Low
        /// of it, the track TrackShare (uneven), the deposit all of it.</summary>
        public static float Edge(float atM, int side, float halfM, in SlideLook k, uint seed)
        {
            if (k.Sides != null)
                return SlideWidthRules.At(k.Sides, atM, side);
            float wall = halfM - TrailRibbonRules.DebrisSide(atM, side, seed, halfM);
            float room = math.max(0.5f, wall);
            float tStart = math.saturate((atM - k.CrownM) / math.max(1f, k.FromM - k.CrownM));
            float share = math.lerp(StartShareTop, StartShareLow, tStart);
            float toTrack = Smooth(math.saturate((atM - (k.FromM - 8f)) / 18f));
            float uneven = TrackUneven * SlideWidthRules.Uneven(atM, TrackUnevenM, SlideWidthRules.SideSeed(seed, side));
            share = math.lerp(share, TrackShare * (1f + uneven), toTrack);
            float fan = math.clamp(0.35f * (k.HeadM - k.FromM), 8f, 30f);
            float toDeposit = Smooth(math.saturate((atM - (k.HeadM - fan)) / (fan + 6f)));
            share = math.lerp(share, 1f, toDeposit);
            // a slide is long and narrow (AvalancheSlabRules: at most 50 m and a third of its length wide, the deposit fanned 1.2 x)
            // the cap wobbles with the side insets (CapWobble at the deepest inset), so a capped side is never a straight line
            float ds = TrailRibbonRules.DebrisSide(atM, side, seed, halfM), dsMax = TrailRibbonRules.DebrisSideMaxInsetM * TrailRibbonRules.DebrisSideScale(halfM);
            float cap = k.HalfCap * math.lerp(1f, AvalancheSlabRules.DepositFan, toDeposit) *
                        (1f - AvalancheSlabRules.CapWobble * math.saturate(ds / math.max(0.01f, dsMax)));
            // the deposit's sides in lobes: the cap pulls in by up to LobeShare between them (never out: the caps hold)
            float lobe = 1f - LobeShare * toDeposit * TrailRibbonRules.Noise1(atM / LobeWaveM + (side == 0 ? 3.1f : 7.9f), seed ^ 0x10BEu);
            return math.min(room * math.min(1f, share), cap * lobe);
        }

        /// <summary>The half width (m) the slide's shares are read against: the trail's, or less on a wide trail (the slab's cap over
        /// StartShareTop), so the crown's arch and the toe's lobe scale with the slide, not the trail.</summary>
        private static float SlideHalf(float halfM, in SlideLook k, float fan) =>
            math.min(halfM, fan * k.HalfCap / StartShareTop);

        /// <summary>The crown's arc at offset <paramref name="offM"/>: an arch (the middle highest up the trail) with small jags.</summary>
        public static float CrownAt(float offM, float halfM, in SlideLook k, uint seed)
        {
            float e = math.max(1f, StartShareTop * SlideHalf(halfM, k, 1f));
            float x = math.clamp(offM / e, -1.2f, 1.2f);
            float arch = math.min(CrownArchShare * e, CrownArchMaxM);
            float jag = CrownJagM * (2f * TrailRibbonRules.Noise1(offM / CrownJagWaveM + 9.1f, seed ^ 0xC2A9u) - 1f);
            if (k.Sides != null)
                jag += CrownStepShare * halfM * SlideWidthRules.Uneven(offM, CrownStepWave * halfM, seed ^ 0xC2AAu, 1.8f);
            return k.CrownM + arch * x * x + jag;
        }

        /// <summary>About how far (m) a place lies inside the fingers of the toe, negative beyond them.</summary>
        private static float ToToe(float atM, float offM, in SlideLook k)
        {
            float notch = k.ToM - k.Toe.DeepestM - atM;
            if (notch > DebrisClearM)
                return notch;   // above every notch
            // a finger's side runs nearly along the slide: the way to it is across, not down
            float slope = k.Toe.BackM(offM + 0.5f) - k.Toe.BackM(offM - 0.5f);
            return (k.ToM - k.Toe.BackM(offM) - atM) / math.sqrt(1f + slope * slope);
        }

        /// <summary>The toe's arc at offset <paramref name="offM"/> (the fingers, or the toe lobe).</summary>
        public static float ToeAt(float offM, float halfM, in SlideLook k, uint seed)
        {
            if (k.Sides != null)
                return k.ToM - k.Toe.BackM(offM);
            TrailRibbonRules.DebrisSpan(offM, SlideHalf(halfM, k, AvalancheSlabRules.DepositFan), new float2(k.FromM, k.ToM), seed,
                out _, out float to);
            // the toe's lobes: stretches of the front lie back from the line by up to ToeLobeM (never past it)
            float lobe = math.min(ToeLobeM, 0.1f * math.max(0f, k.ToM - k.HeadM));
            return to - lobe * TrailRibbonRules.Noise1(offM / ToeLobeWaveM + 5.3f, seed ^ 0x70E1u);
        }

        /// <summary>The slide's field at (arc, offset): m inside the slid area (negative outside). Its zero is the line the ribbon
        /// splits on: crown, flanks, the track's sides, the deposit's blob and toe; with ShownToM, only down to that line.</summary>
        public static float Distance(float atM, float offM, float halfM, in SlideLook k, uint seed)
        {
            float side = Edge(atM, offM < 0f ? 0 : 1, halfM, k, seed) - math.abs(offM);
            float up = atM - CrownAt(offM, halfM, k, seed);
            float toe = k.Sides == null ? ToeAt(offM, halfM, k, seed) - atM : ToToe(atM, offM, k);
            float d = TrailRibbonRules.SmoothMin(TrailRibbonRules.SmoothMin(up, side, CrownRoundM), toe, TrailRibbonRules.DebrisRoundM);
            if (k.ShownToM < ShownAll)
            {
                float wob = 2f * TrailRibbonRules.Noise1(offM / 6f + 3.7f, seed ^ 0x5407u) - 1f;
                d = TrailRibbonRules.SmoothMin(d, k.ShownToM + 1.5f * wob - atM, ShownRoundM);
            }
            return d;
        }

        /// <summary>The crown face's height at arc <paramref name="atM"/> along the line: full at the crown, RimLowShare of it at the
        /// start zone's lower end, running out over the first part of the track.</summary>
        public static float RimHeight(float atM, in SlideLook k)
        {
            float hc = k.Kind == SlideControlled ? RimControlledM : math.lerp(RimMinM, RimMaxM, Size(k));
            if (atM <= k.FromM)
                return hc * math.lerp(1f, RimLowShare, math.saturate((atM - k.CrownM) / math.max(1f, k.FromM - k.CrownM)));
            return hc * RimLowShare * (1f - math.saturate((atM - k.FromM) / RimTail(k)));
        }

        public static float RimTail(in SlideLook k) => math.clamp(RimTailShare * (k.HeadM - k.FromM), RimTailMinM, RimTailMaxM);

        // ------------------------------------------------------------------------------------------------ the relief

        private sealed class Builder
        {
            public readonly List<float2> Xz = new List<float2>(), Uv = new List<float2>(), Anchor = new List<float2>();
            public readonly List<float> Lift = new List<float>();
            public readonly List<float3> Rel = new List<float3>();
            public readonly List<int>[] Tri = { new List<int>(), new List<int>(), new List<int>(), new List<int>() };
            public float Top;

            /// <summary>A rows x cols grid (row-major arrays). Normals: central differences over the grid in flat space (x, lift, z).
            /// Each triangle is wound so that its face looks up (Unity: cross(p1 - p0, p2 - p0).y &gt; 0). A quad with every corner
            /// hidden is left out.</summary>
            public void Grid(int rows, int cols, float2[] xz, float[] lift, float2[] uv, int surface)
            {
                int at = Xz.Count;
                for (int r = 0; r < rows; r++)
                    for (int c = 0; c < cols; c++)
                    {
                        int i = r * cols + c;
                        int r0 = math.max(r - 1, 0), r1 = math.min(r + 1, rows - 1), c0 = math.max(c - 1, 0), c1 = math.min(c + 1, cols - 1);
                        float3 dr = P(xz, lift, r1 * cols + c) - P(xz, lift, r0 * cols + c), dc = P(xz, lift, r * cols + c1) - P(xz, lift, r * cols + c0);
                        float3 n = math.cross(dr, dc);
                        if (n.y < 0f)
                            n = -n;
                        Xz.Add(xz[i]);
                        Anchor.Add(xz[i]);
                        Lift.Add(lift[i]);
                        Uv.Add(uv[i]);
                        Rel.Add(math.normalizesafe(n, new float3(0f, 1f, 0f)));
                        Top = math.max(Top, lift[i]);
                    }
                List<int> t = Tri[surface];
                for (int r = 0; r + 1 < rows; r++)
                    for (int c = 0; c + 1 < cols; c++)
                    {
                        int a = r * cols + c, b = a + 1, e = a + cols, f = e + 1;
                        if (lift[a] <= HideLiftM && lift[b] <= HideLiftM && lift[e] <= HideLiftM && lift[f] <= HideLiftM)
                            continue;
                        Add(t, xz, at, a, e, b);
                        Add(t, xz, at, b, e, f);
                    }
            }

            private static float3 P(float2[] xz, float[] lift, int i) => new float3(xz[i].x, lift[i], xz[i].y);

            private static void Add(List<int> t, float2[] xz, int at, int i0, int i1, int i2)
            {
                float2 u = xz[i1] - xz[i0], v = xz[i2] - xz[i0];
                float up = u.y * v.x - u.x * v.y;   // cross(p1 - p0, p2 - p0).y in (x, lift, z)
                if (math.abs(up) < 1e-9f)
                    return;
                t.Add(at + i0);
                if (up > 0f)
                {
                    t.Add(at + i1); t.Add(at + i2);
                }
                else
                {
                    t.Add(at + i2); t.Add(at + i1);
                }
            }

            private int Add(float3 p, float2 uv, float3 rel, float2 anchor)
            {
                Xz.Add(p.xz);
                Anchor.Add(anchor);
                Lift.Add(p.y);
                Uv.Add(uv);
                Rel.Add(rel);
                Top = math.max(Top, p.y);
                return Xz.Count - 1;
            }

            private float3 At(int i) => new float3(Xz[i].x, Lift[i], Xz[i].y);

            /// <summary>A triangle whose face looks along <paramref name="n"/> (cross(p1 - p0, p2 - p0) on n's side).</summary>
            private void Face(int surface, int i0, int i1, int i2, float3 n)
            {
                bool keep = math.dot(math.cross(At(i1) - At(i0), At(i2) - At(i0)), n) >= 0f;
                List<int> t = Tri[surface];
                t.Add(i0);
                t.Add(keep ? i1 : i2);
                t.Add(keep ? i2 : i1);
            }

            /// <summary>One block: a rounded lump with an irregular outline of BlockSidesMin..Max sides (nothing
            /// that reads as a crate). Three rings (the foot BlockSinkM under its base lift, a shoulder, a smaller tilted top) and a
            /// center, smooth normals that turn from sideways at the foot to up at the top. Every vertex carries the block's center as
            /// its anchor: the drape puts the whole block on the ground's plane at that point, so rough ground cannot shear it.
            /// UVs: the top in plan, the sides folded out.</summary>
            public void Block(SpineFrame f, in BlockSpot q, float2 shift)
            {
                uint id = q.Id;
                float R(uint salt) => TrailRibbonRules.Hash01(id, salt, 0xB0C6u);
                int n = BlockSides(id);
                float2 c = f.Point(q.S, q.O);
                float2 along = math.normalizesafe(f.Point(q.S + 0.5f, q.O) - c, new float2(0f, 1f));
                float2 across = new float2(along.y, -along.x);
                float ra = 0.5f * q.A, rb = 0.5f * q.B;
                float3 up = new float3(0f, 1f, 0f);
                float2 uvc = new float2(q.O, q.S) / BlockTileM + shift;
                int first = Xz.Count;
                // ring 0 the foot, ring 1 the shoulder, ring 2 the top
                for (int ring = 0; ring < 3; ring++)
                    for (int j = 0; j < n; j++)
                    {
                        float ang = q.Rot + 2f * math.PI * (j + 0.6f * (R((uint)(0x51 + j)) - 0.5f)) / n;
                        float rho = 0.75f + 0.5f * R((uint)(0x61 + j));   // the outline: each corner nearer or farther
                        float ca = math.cos(ang), sa = math.sin(ang);
                        float shrink, y, side, fold;
                        if (ring == 0)
                        {
                            shrink = 1f;
                            y = q.BaseLift - BlockSinkM;
                            side = 0.15f;
                            fold = q.H + BlockSinkM;
                        }
                        else if (ring == 1)
                        {
                            shrink = 0.84f + 0.12f * R((uint)(0x71 + j));
                            y = q.BaseLift + q.H * (0.45f + 0.25f * R((uint)(0x81 + j)));
                            side = 0.75f;
                            fold = 0.45f * q.H;
                        }
                        else
                        {
                            shrink = 0.42f + 0.2f * R((uint)(0x91 + j));
                            y = q.BaseLift + math.max(0.1f, q.H * (1f + q.Tx * ca + q.Ty * sa) * (0.88f + 0.12f * R((uint)(0xA1 + j))));
                            side = 2.6f;
                            fold = 0f;
                        }
                        float2 l = new float2(ca * ra, sa * rb) * (rho * shrink);   // (along, across)
                        float2 w = c + along * l.x + across * l.y;
                        float2 outL = math.normalizesafe(new float2(ca / math.max(ra, 0.05f), sa / math.max(rb, 0.05f)), new float2(1f, 0f));
                        float2 outW = along * outL.x + across * outL.y;
                        float3 nrm = math.normalize(new float3(outW.x, side, outW.y));
                        float2 uv = uvc + (new float2(l.y, l.x) + new float2(outL.y, outL.x) * fold) / BlockTileM;
                        Add(new float3(w.x, y, w.y), uv, nrm, c);
                    }
                float3 tilt = math.normalize(new float3(-(along.x * q.Tx + across.x * q.Ty), 1.6f, -(along.y * q.Tx + across.y * q.Ty)));
                int mid = Add(new float3(c.x, q.BaseLift + q.H, c.y), uvc, tilt, c);
                for (int j = 0; j < n; j++)
                {
                    int j1 = (j + 1) % n;
                    int f0 = first + j, f1 = first + j1, s0 = first + n + j, s1 = first + n + j1, t0 = first + 2 * n + j, t1 = first + 2 * n + j1;
                    float3 outN = 0.5f * (At(s0) + At(s1)) - new float3(c.x, At(s0).y, c.y);
                    outN.y = 0.3f * math.length(outN.xz);
                    Face(ReliefBlocks, f0, f1, s1, outN);
                    Face(ReliefBlocks, f0, s1, s0, outN);
                    outN.y = math.length(outN.xz);
                    Face(ReliefBlocks, s0, s1, t1, outN);
                    Face(ReliefBlocks, s0, t1, t0, outN);
                    Face(ReliefBlocks, t0, t1, mid, up);
                }
            }

            public ReliefPlan Finish(float cellM) => new ReliefPlan
            {
                Xz = Xz.ToArray(), Lift = Lift.ToArray(), Uv = Uv.ToArray(), Rel = Rel.ToArray(), Anchor = Anchor.ToArray(),
                Tri = new[] { Tri[0].ToArray(), Tri[1].ToArray(), Tri[2].ToArray(), Tri[3].ToArray() }, CellM = cellM, TopM = Top,
            };
        }

        private static SlideLook Whole(in SlideLook k)
        {
            SlideLook w = k;
            w.ShownToM = ShownAll;
            return w;
        }

        /// <summary>The crown and flank curb of slide <paramref name="k"/> on <paramref name="shape"/>: the wedge (ReliefSlab) and the
        /// crown face (ReliefFace). With ShownToM the flanks end there. About 6 vertices per CurbStepM of line.
        /// <paramref name="covered"/>: how far (m) a plan point lies inside a trail's ribbon, which draws the bed there; given, the bed
        /// outside the trails joins the plan (Bed). A slide with no ribbon under it (Over empty: a bowl) stands on PileGround, as nothing
        /// else hides the ground's bulges between the bed's vertices.</summary>
        public static ReliefPlan Curb(TrailShape shape, in SlideLook k, uint seed, Func<float2, float> covered = null)
        {
            ReliefPlan plan = Lines(shape, k, seed, covered);
            if (covered != null && (k.Over == null || k.Over.Length == 0))
            {
                plan.GroundChordM = BedCellM;
                plan.ChordFromM = 0f;
            }
            return plan;
        }

        private static ReliefPlan Lines(TrailShape shape, in SlideLook k, uint seed, Func<float2, float> covered)
        {
            var b = new Builder();
            if (shape == null || shape.Count < 2 || !k.Any)
                return b.Finish(0f);
            var f = new SpineFrame(shape);
            SlideLook w = Whole(k);
            if (covered != null)
                Bed(b, f, k, seed, covered);
            float sEnd = math.min(math.min(k.FromM + RimTail(k), f.LengthM - 1f), k.ShownToM);
            float halfC = f.Half(k.CrownM);
            float eL = Edge(k.CrownM, 0, halfC, w, seed), eR = Edge(k.CrownM, 1, halfC, w, seed);
            // the line, unrounded: up the left flank, across the crown, down the right flank
            var line = new List<float2>();   // (arc, offset)
            float cornerL = CrownAt(-eL, halfC, w, seed), cornerR = CrownAt(eR, halfC, w, seed);
            for (float s = sEnd; s > cornerL; s -= CurbStepM)
                line.Add(new float2(s, -Edge(s, 0, f.Half(s), w, seed)));
            for (float o = -eL; o < eR; o += CurbStepM)
                line.Add(new float2(CrownAt(o, halfC, w, seed), o));
            for (float s = cornerR; s <= sEnd; s += CurbStepM)
                line.Add(new float2(s, Edge(s, 1, f.Half(s), w, seed)));
            // onto the field's zero (the rounded corners), with the outward direction
            var pts = new List<float2>();
            var outs = new List<float2>();
            foreach (float2 p0 in line)
            {
                float2 p = p0, g = default;
                for (int it = 0; it < 3; it++)
                {
                    float d = Distance(p.x, p.y, f.Half(p.x), w, seed);
                    g = Gradient(p, f, w, seed);
                    float gg = math.lengthsq(g);
                    if (gg < 1e-6f)
                        break;
                    p -= g * (d / gg);
                }
                float gl = math.length(g);
                if (gl < 1e-3f || (pts.Count > 0 && math.distance(pts[pts.Count - 1], p) < 0.2f))
                    continue;
                pts.Add(p);
                outs.Add(-g / gl);
            }
            int n = pts.Count;
            if (n < 2)
                return b.Finish(0f);
            float[] across = { 1f, 0.72f, 0.45f, 0.2f, 0.05f, 0f };   // the wedge, from its outer edge to the lip
            int wc = across.Length;
            var xz = new float2[n * wc];
            var lift = new float[n * wc];
            var uv = new float2[n * wc];
            var fxz = new float2[n * 2];
            var flift = new float[n * 2];
            var fuv = new float2[n * 2];
            float run = 0f;
            for (int i = 0; i < n; i++)
            {
                if (i > 0)
                    run += math.distance(pts[i - 1], pts[i]);
                float h = RimHeight(pts[i].x, k);
                float lip = h + SnowTopM * math.saturate(h / 0.15f);
                for (int j = 0; j < wc; j++)
                {
                    float d = across[j] * RimWidthM - FaceInsetM;
                    float2 q = Keep(pts[i] + outs[i] * d, f);
                    float t = across[j];
                    xz[i * wc + j] = f.Point(q.x, q.y);
                    lift[i * wc + j] = lip * (1f - Smooth(t)) - 0.05f * t;
                    uv[i * wc + j] = new float2(q.y, q.x) / TrailRibbonRules.TileM;
                }
                float2 top = Keep(pts[i] - outs[i] * FaceInsetM, f), foot = Keep(pts[i] - outs[i] * (FaceInsetM + 0.1f + 0.1f * h), f);
                fxz[2 * i] = f.Point(top.x, top.y);
                flift[2 * i] = lip;
                fuv[2 * i] = new float2(run / TrailRibbonRules.TileM, 0.5f);
                fxz[2 * i + 1] = f.Point(foot.x, foot.y);
                flift[2 * i + 1] = lip > 0.02f ? -0.12f : lip - 0.02f;
                fuv[2 * i + 1] = new float2(run / TrailRibbonRules.TileM, 0.5f - (lip + 0.12f) / TrailRibbonRules.TileM);
            }
            b.Grid(n, wc, xz, lift, uv, ReliefSlab);
            b.Grid(n, 2, fxz, flift, fuv, ReliefFace);
            return b.Finish(0f);
        }

        /// <summary>The bed outside the trails (ReliefBed): a grid from the crown to the toe between the slide's edges, over the ground.
        /// Inside a trail it dives under the ribbon, whose own bed draws there (TrailRibbonRules.Lay). The outermost rows and columns are
        /// the hem (BedHemM).</summary>
        private static void Bed(Builder b, SpineFrame f, in SlideLook k, uint seed, Func<float2, float> covered)
        {
            SlideLook w = Whole(k);
            float end = math.min(k.ToM, k.ShownToM), len = end - k.CrownM;
            if (!(len > 1f))
                return;
            float cell = math.max(BedCellM, len / 400f);
            int inRows = math.max(2, (int)math.ceil(len / cell) + 1), inCols = math.max(3, (int)math.ceil(2f * AvalancheSlabRules.DepositFan * k.HalfCap / cell) + 1);
            int rows = inRows + 2, cols = inCols + 2;
            var xz = new float2[rows * cols];
            var lift = new float[rows * cols];
            var uv = new float2[rows * cols];
            for (int r = 0; r < rows; r++)
            {
                int hemS = r == 0 ? -1 : r == rows - 1 ? 1 : 0;
                float t = math.saturate((r - 1f) / (inRows - 1)), s0 = k.CrownM + len * t, half = f.Half(s0);
                float eL = Edge(s0, 0, half, w, seed), eR = Edge(s0, 1, half, w, seed);
                for (int c = 0; c < cols; c++)
                {
                    int hemO = c == 0 ? -1 : c == cols - 1 ? 1 : 0;
                    float u = math.saturate((c - 1f) / (inCols - 1)), o = math.lerp(-eL, eR, u);
                    // between the fingers the grid stays even and dives into the ground: rows drawn into a notch would be long thin triangles
                    float s = math.lerp(CrownAt(o, half, w, seed), k.Sides != null ? end : math.min(end, ToeAt(o, half, w, seed)), t);
                    // the crown's arch and the toe's lobes moved the vertex along the slide: the edge at its real place
                    o = math.lerp(-Edge(s, 0, f.Half(s), w, seed), Edge(s, 1, f.Half(s), w, seed), u);
                    float past = k.Sides == null ? 0f : math.saturate(-ToToe(s, o, k) - 0.75f * cell);
                    o += BedHemM * hemO;
                    s += BedHemM * hemS;
                    int i = r * cols + c;
                    xz[i] = f.Point(s, o);
                    uv[i] = new float2(o, s) / TrailRibbonRules.TileM;
                    lift[i] = hemS != 0 || hemO != 0 ? HideLiftM : math.lerp(BedOutLiftM, HideLiftM, math.max(past, math.saturate(covered(xz[i]) / BedUnderM)));
                }
            }
            b.Grid(rows, cols, xz, lift, uv, ReliefBed);
        }

        /// <summary>How far (m) <paramref name="q"/> lies inside the ribbon of the nearest one of <paramref name="trails"/> (negative outside all).</summary>
        public static float Covered(TrailShape[] trails, float2 q)
        {
            float best = float.NegativeInfinity;
            if (trails != null)
                foreach (TrailShape s in trails)
                {
                    float d = TrailRules.DistanceToSpine(s, q, out _, out float width);
                    best = math.max(best, 0.5f * width - 0.5f - d);   // the ribbon's outline wobbles about half a meter in from the wall
                }
            return best;
        }

        private static float2 Gradient(float2 p, SpineFrame f, in SlideLook k, uint seed)
        {
            const float e = 0.1f;
            return new float2(Distance(p.x + e, p.y, f.Half(p.x + e), k, seed) - Distance(p.x - e, p.y, f.Half(p.x - e), k, seed),
                              Distance(p.x, p.y + e, f.Half(p.x), k, seed) - Distance(p.x, p.y - e, f.Half(p.x), k, seed)) / (2f * e);
        }

        /// <summary>(arc, offset) kept on the trail: WallKeepM inside the walls and 0.5 m inside the ends.</summary>
        private static float2 Keep(float2 p, SpineFrame f)
        {
            float s = math.clamp(p.x, 0.5f, f.LengthM - 0.5f);
            float lim = math.max(0f, f.Half(s) - WallKeepM);
            return new float2(s, math.clamp(p.y, -lim, lim));
        }

        /// <summary>The pile's base cell (m) for <paramref name="lod"/> (0 or 1) on a deposit of this plan size: BaseCellM, more when
        /// the base's share of the vertex cap asks for it; LOD 1 doubles it.</summary>
        public static float PileCell(float lengthM, float widthM, int lod)
        {
            float cap = ReliefVertexCap * BaseBudget;
            float cell = math.max(BaseCellM, math.sqrt(math.max(1f, lengthM * widthM) / cap));
            return lod > 0 ? 2f * cell : cell;
        }

        /// <summary>The mound at (arc, offset): its height over the bed (m, 0 outside the slide's line). Higher toward the middle and
        /// the toe, a rounded steep front at the line, furrows along the flow, a rough top. <paramref name="grow"/> 0..1 = how much
        /// pile lies here (the blocks' size), <paramref name="cover"/> 0..1 = how dense the debris is (the blocks' number).</summary>
        private static float Mound(float s, float o, float half, float eL, float eR, in SlideLook w, uint seed, float pileTop, float furrowM,
                                   float sTop, out float d, out float grow, out float cover)
        {
            d = Distance(s, o, half, w, seed);
            grow = 0f;
            cover = 0f;
            if (d <= 0f)
                return 0f;
            float up = Smooth(math.saturate((s - sTop) / math.max(1f, w.HeadM - sTop)));
            float toe = ToeAt(o, half, w, seed);
            float tToe = math.saturate((s - w.HeadM) / math.max(1f, toe - w.HeadM));
            float xn = math.abs(2f * (o + eL) / math.max(1f, eL + eR) - 1f);   // across the slide
            xn = math.saturate(xn);
            float levee = (xn - LeveeAt) / LeveeWide;
            float across = 1f - PileSideDrop * xn * xn + LeveeShare * math.exp(-levee * levee);   // a dip inside each levee
            float mound = (PileHeadShare + (1f - PileHeadShare) * Smooth(tToe)) * across;
            float full = pileTop * mound * up;
            float x = math.saturate(d / math.max(FrontMinM, FrontRun * full));
            float front = 1f - (1f - x) * (1f - x);   // steep at the line, rounding over to the top
            // furrows along the flow: two wave trains across the trail whose phases wander down it, so no furrow runs straight for long
            float bend = 1.1f * TrailRibbonRules.Noise1(s / 23f, seed ^ 0xF1u), bend2 = 1.4f * TrailRibbonRules.Noise1(s / 14f, seed ^ 0xF2u);
            float furrow = 1f + FurrowShare * (0.65f * math.sin(2f * math.PI * (o / furrowM + bend)) +
                                               0.35f * math.sin(2f * math.PI * (o / (0.47f * furrowM) + bend2)));
            float rough = 0.5f * (TrailRibbonRules.ValueNoise(s / 3f, o / 3f, seed ^ 0xC07u) - 0.5f) +
                          0.24f * (TrailRibbonRules.ValueNoise(s / 1.3f, o / 1.3f, seed ^ 0xC08u) - 0.5f);
            grow = mound * front * up;
            cover = math.saturate(d / DenseM + 0.5f * Smooth(tToe)) * up;   // the toe is blocky right up to its front
            // the floor: below the deposit's head the debris never thins to a film (the ragged film above the head lets the bed show)
            float floor = PileFloorM * Smooth(math.saturate(d / FloorRunM)) * up * up;
            return math.max(floor, full * front * furrow + rough * math.saturate(full * front / 0.4f));
        }

        /// <summary>The sides of block <paramref name="id"/>'s outline (BlockSidesMin..Max); it has 3 x sides + 1 vertices.</summary>
        private static int BlockSides(uint id) =>
            math.min(BlockSidesMax, BlockSidesMin + (int)(TrailRibbonRules.Hash01(id, 0x41u, 0xB0C6u) * (BlockSidesMax - BlockSidesMin + 1)));

        private struct BlockSpot
        {
            public float S, O, A, B, H, Rot, Tx, Ty, BaseLift;
            public uint Id;
        }

        /// <summary>The debris of slide <paramref name="k"/> (ReliefBlocks): a base grid over the deposit (the mound) and angular
        /// blocks on it and along the track's sides (the remnants). Each block is its own hard-edged solid: a top face and four
        /// sides, 20 vertices. LOD 1: the base at twice the cell and only the blocks from BlockLodM. At most ReliefVertexCap
        /// vertices: a large deposit gets a coarser base and fewer blocks (thinned evenly). Deterministic for a seed.</summary>
        public static ReliefPlan Pile(TrailShape shape, in SlideLook k, uint seed, int lod)
        {
            var b = new Builder();
            if (shape == null || shape.Count < 2 || !k.Any)
                return b.Finish(0f);
            var f = new SpineFrame(shape);
            SlideLook w = Whole(k);
            bool small = k.Kind == SlideControlled;
            float scale = small ? ControlledBlockShare : 1f;
            float pileTop = PileTop(k);
            float bs = BlockScale(pileTop);   // a deeper pile has larger blocks
            float2 shift = new float2(TrailRibbonRules.Hash01(seed, 0xB10Cu, 1u), TrailRibbonRules.Hash01(seed, 0xB10Cu, 2u));
            float furrowM = math.lerp(FurrowMinM, FurrowMaxM, TrailRibbonRules.Hash01(seed, 0xF0u, 3u));
            float sTop = k.HeadM - math.clamp(0.5f * (k.HeadM - k.FromM), 3f, RaggedMaxM);
            float sEnd = math.min(f.LengthM, k.ToM + (TrailRibbonRules.DebrisTongueRows + 1f) * TrailRibbonRules.RowStepM);
            float len = sEnd - sTop, width = 0f, maxE = 0f;
            for (float s = sTop; s <= sEnd; s += 4f)
            {
                float h = f.Half(s);
                float eL = Edge(s, 0, h, w, seed), eR = Edge(s, 1, h, w, seed);
                width = math.max(width, eL + eR);
                maxE = math.max(maxE, math.max(eL, eR));
            }
            // ---- the base: the mound as a grid
            float cell = PileCell(len, width, lod);
            int rows = math.max(2, (int)math.ceil(len / cell) + 1), cols = math.max(2, (int)math.ceil(width / cell) + 1);
            var xz = new float2[rows * cols];
            var lift = new float[rows * cols];
            var uv = new float2[rows * cols];
            for (int r = 0; r < rows; r++)
            {
                float s = sTop + len * r / (rows - 1);
                float half = f.Half(s);
                float eL = Edge(s, 0, half, w, seed), eR = Edge(s, 1, half, w, seed);
                for (int c = 0; c < cols; c++)
                {
                    float o = math.lerp(-eL, eR, (float)c / (cols - 1));
                    int i = r * cols + c;
                    xz[i] = f.Point(s, o);
                    uv[i] = new float2(o, s) / BlockTileM + shift;
                    float h = Mound(s, o, half, eL, eR, w, seed, pileTop, furrowM, sTop, out _, out _, out _);
                    // rubble: each vertex a little off the smooth mound
                    h += BaseJitterM * 2f * (TrailRibbonRules.Hash01((uint)r, (uint)c, seed ^ 0x9B1u) - 0.5f) * math.saturate(h / 0.4f);
                    lift[i] = math.min(PileMostM, math.lerp(HideLiftM, BedLiftM + h, math.saturate(h / BaseShowM)));   // a film of debris is no debris: the bed shows
                }
            }
            b.Grid(rows, cols, xz, lift, uv, ReliefBlocks);
            int baseVertices = rows * cols;
            // ---- the blocks: one per lattice cell at most, on the deposit ...
            var spots = new List<BlockSpot>();
            float lat = BlockLatticeM * (small ? 0.8f : 1f);
            int nS = math.max(1, (int)math.ceil(len / lat)), nO = math.max(1, (int)math.ceil(maxE / lat));
            for (int si = 0; si < nS; si++)
                for (int oi = -nO; oi < nO; oi++)
                {
                    uint id = (uint)(si * 4099 + (oi + 2048));
                    float R(uint salt) => TrailRibbonRules.Hash01(id, salt, seed ^ 0xB0C5u);
                    float s = sTop + (si + 0.15f + 0.7f * R(1u)) * lat, o = (oi + 0.15f + 0.7f * R(2u)) * lat;
                    if (s >= sEnd)
                        continue;
                    float half = f.Half(s);
                    float eL = Edge(s, 0, half, w, seed), eR = Edge(s, 1, half, w, seed);
                    float h = Mound(s, o, half, eL, eR, w, seed, pileTop, furrowM, sTop, out float d, out float grow, out float cover);
                    if (d < BlockEdgeM)
                        continue;
                    float cluster = 0.55f + 0.9f * TrailRibbonRules.ValueNoise(s / 9f, o / 9f, seed ^ 0xC1u);   // blocks bunch up
                    if (!(R(3u) < BlockDensity * (0.12f + 0.88f * cover) * cluster))
                        continue;
                    float a = math.lerp(BlockMinM, BlockMaxM, R(4u) * R(4u) * R(4u)) * (0.55f + 0.45f * grow) * scale * bs;
                    spots.Add(new BlockSpot
                    {
                        S = s, O = o, A = a, B = a * math.lerp(0.6f, 1f, R(5u)), H = math.clamp(a * math.lerp(0.6f, 1f, R(5u)) * math.lerp(0.4f, 0.62f, R(6u)), 0.12f, BlockHeightM * bs),   // by the short side: no standing stones
                        Rot = 2f * math.PI * R(7u), Tx = 0.45f * (R(8u) - 0.5f), Ty = 0.45f * (R(9u) - 0.5f), BaseLift = BedLiftM + h, Id = id,
                    });
                }
            // ... and the remnants along the track's sides: blocks on the bed, more of them toward the edge
            float lFrom = k.FromM - 4f, lTo = sTop + 2f;
            if (lTo - lFrom > 10f)
            {
                float step = 0.55f * lat;
                int lr = (int)math.ceil((lTo - lFrom) / step);
                for (int side = 0; side < 2; side++)
                    for (int r = 0; r < lr; r++)
                        for (int lane = 0; lane < LeveeLanes; lane++)
                        {
                            uint id = (uint)(0x40000000 + side * 0x10000000 + r * 8 + lane);
                            float R(uint salt) => TrailRibbonRules.Hash01(id, salt, seed ^ 0x1E7u);
                            float s = lFrom + (r + R(1u)) * step;
                            float half = f.Half(s);
                            float e = Edge(s, side, half, w, seed);
                            float wide = math.min(LeveeWidthM, 0.45f * e);
                            float t = (lane + R(2u)) / LeveeLanes;
                            float o = (side == 0 ? -1f : 1f) * (e - 0.5f - t * (wide - 0.5f));
                            float ends = Smooth(math.saturate((s - lFrom) / 6f)) * Smooth(math.saturate((lTo - s) / 6f));
                            // clumps: stretches with many blocks and stretches with none
                            float clump = Smooth(math.saturate((TrailRibbonRules.Noise1(s / 9f, seed ^ (side == 0 ? 0x1E7u : 0x1E8u)) - 0.42f) / 0.2f));
                            if (!(R(3u) < (0.25f + 0.75f * math.pow(1f - t, 1.5f)) * clump * ends) || Distance(s, o, half, w, seed) < 0.4f)
                                continue;
                            float a = math.lerp(BlockMinM, 0.7f * BlockMaxM, R(4u) * R(4u) * R(4u)) * scale;
                            spots.Add(new BlockSpot
                            {
                                S = s, O = o, A = a, B = a * math.lerp(0.6f, 1f, R(5u)), H = math.clamp(a * math.lerp(0.6f, 1f, R(5u)) * math.lerp(0.4f, 0.62f, R(6u)), 0.12f, BlockHeightM),   // by the short side: no standing stones
                                Rot = 2f * math.PI * R(7u), Tx = 0.45f * (R(8u) - 0.5f), Ty = 0.45f * (R(9u) - 0.5f), BaseLift = BedLiftM, Id = id,
                            });
                        }
            }
            // the cap: thinned evenly (by each block's own hash, so LOD 1 keeps a subset of LOD 0's blocks)
            float cell0 = PileCell(len, width, 0);
            int base0 = math.max(2, (int)math.ceil(len / cell0) + 1) * math.max(2, (int)math.ceil(width / cell0) + 1);
            int room = math.max(0, (ReliefVertexCap - base0) / BlockVertices);   // LOD 0's base counts for both LODs: LOD 1 keeps a subset
            float keepShare = spots.Count > room ? (float)room / spots.Count : 1f;
            int v0 = base0;   // LOD 0's vertices so far: the same walk for both LODs, so LOD 1 keeps a subset of LOD 0's blocks
            foreach (BlockSpot q in spots)
            {
                if (keepShare < 1f && !(TrailRibbonRules.Hash01(q.Id, 0xCA9u, seed) < keepShare))
                    continue;
                int verts = 3 * BlockSides(q.Id) + 1;
                if (v0 + verts > ReliefVertexCap)
                    break;   // the hard bound (the estimate above uses the average block)
                v0 += verts;
                if (lod > 0 && q.A < BlockLodM)
                    continue;
                BlockSpot on = q;
                on.BaseLift = math.min(q.BaseLift, PileMostM - q.H - 0.25f * q.A);   // its tilt lifts a corner
                b.Block(f, on, shift);
            }
            ReliefPlan plan = b.Finish(cell);
            plan.BaseVertices = baseVertices;
            plan.GroundChordM = GroundChordM;
            return plan;
        }

        /// <summary>The draped normal of a relief vertex: the terrain's slope (its world normal) plus the relief's own slope (Rel, the
        /// normal over flat ground). Exact for a vertical lift over the terrain's tangent plane.</summary>
        public static float3 DrapedNormal(float3 terrainNormal, float3 rel) => TrailRibbonRules.DrapedNormal(terrainNormal, rel);

        /// <summary>The ground a pile vertex stands on at plan point <paramref name="a"/> (the drape's anchor height; ReliefPlan.GroundChordM).
        /// The ribbon under the pile is a coarser mesh (RowStepM rows) with its own sag raise (TrailRibbonRules.SagNeed): over a hollow
        /// its chord lies above the terrain, beside a bump its corners rose. So the pile stands on the terrain raised by the most of: the
        /// chords over the point (a hollow) and the bump over each chord from the point (a raised corner), in four directions at half
        /// and full <paramref name="chordM"/>, at most TrailRibbonRules.SagMaxM. A plane gives 0; chord 0 is the plain terrain.</summary>
        public static float PileGround<T>(ref T terrain, float2 a, float chordM) where T : struct, TrailRibbonRules.ITerrainHeight
        {
            float h0 = terrain.Height(a);
            if (!(chordM > 0f))
                return h0;
            float r = 0.5f * chordM, need = 0f;
            for (int k = 0; k < 4; k++)
            {
                float2 e = k == 0 ? new float2(1f, 0f) : k == 1 ? new float2(0f, 1f) : k == 2 ? new float2(0.70710678f, 0.70710678f) : new float2(0.70710678f, -0.70710678f);
                float hp = terrain.Height(a + e * r), hm = terrain.Height(a - e * r), hp2 = terrain.Height(a + e * chordM), hm2 = terrain.Height(a - e * chordM);
                need = math.max(need, math.max(0.5f * (hp + hm), 0.5f * (hp2 + hm2)) - h0);
                need = math.max(need, math.max(hp - 0.5f * (h0 + hp2), hm - 0.5f * (h0 + hm2)));
            }
            return h0 + math.min(need, TrailRibbonRules.SagMaxM) + TrailRibbonRules.SagClearanceM * math.saturate(need / 0.05f);
        }

        /// <summary>The draped height of a relief vertex <paramref name="offset"/> (plan m) from its anchor: the terrain's height at the
        /// anchor, the terrain's plane there (its world normal; at most 3 m of rise per m), plus the vertex's lift. A vertex that is its
        /// own anchor (offset 0) is the plain drape.</summary>
        public static float DrapedHeight(float anchorHeight, float3 terrainNormal, float2 offset, float lift) =>
            TrailRibbonRules.DrapedHeight(anchorHeight, terrainNormal, offset, lift);

        // ------------------------------------------------------------------------------------------------ the block field

        private sealed class BlockTable
        {
            public readonly int N;
            public readonly float EdgeShare;
            public readonly float[] Px, Py, Ax, Ay, C, S, H, Tx, Ty;

            public BlockTable(int n, uint seed, float edgeShare)
            {
                N = n;
                EdgeShare = edgeShare;
                int m = n * n;
                Px = new float[m]; Py = new float[m]; Ax = new float[m]; Ay = new float[m]; C = new float[m]; S = new float[m];
                H = new float[m]; Tx = new float[m]; Ty = new float[m];
                for (uint y = 0; y < n; y++)
                    for (uint x = 0; x < n; x++)
                    {
                        int i = (int)(y * n + x);
                        float R(uint salt) => TrailRibbonRules.Hash01(x, y, seed ^ salt);
                        H[i] = R(1u) < 0.18f ? 0f : 0.3f + 0.7f * R(2u) * R(2u);   // one cell in six is empty; few blocks are tall
                        Px[i] = 0.25f + 0.5f * R(3u);
                        Py[i] = 0.25f + 0.5f * R(4u);
                        Ax[i] = 0.34f + 0.28f * R(5u);
                        Ay[i] = 0.34f + 0.28f * R(6u);
                        float ang = 2f * math.PI * R(7u);
                        C[i] = math.cos(ang);
                        S[i] = math.sin(ang);
                        Tx[i] = 0.9f * (R(8u) - 0.5f);
                        Ty[i] = 0.9f * (R(9u) - 0.5f);
                    }
            }

            /// <summary>0..1: the highest block over (u, v) (tile coordinates, wraps). A block is a rounded box (a superellipse of
            /// power 4), turned, with steep sides and a tilted top.</summary>
            public float At(float u, float v)
            {
                int n = N;
                float x = (u - math.floor(u)) * n, y = (v - math.floor(v)) * n;
                int cx = math.min((int)x, n - 1), cy = math.min((int)y, n - 1);
                float best = 0f;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int gx = cx + dx, gy = cy + dy;
                        int i = ((gy + n) % n) * n + (gx + n) % n;
                        if (H[i] <= 0f)
                            continue;
                        float ddx = x - (gx + Px[i]), ddy = y - (gy + Py[i]);
                        float qa = (C[i] * ddx + S[i] * ddy) / Ax[i], qb = (-S[i] * ddx + C[i] * ddy) / Ay[i];
                        float a2 = qa * qa, b2 = qb * qb;
                        float d4 = a2 * a2 + b2 * b2;
                        if (d4 >= 1f)
                            continue;
                        float e = math.saturate((1f - math.sqrt(math.sqrt(d4))) / EdgeShare);
                        float top = H[i] * (1f + Tx[i] * qa + Ty[i] * qb);
                        best = math.max(best, math.max(0f, top) * e * e * (3f - 2f * e));
                    }
                return math.saturate(best);
            }
        }

        private static readonly BlockTable s_Medium = new BlockTable(BlocksMedium, 0x3ED1u, 0.7f);
        private static readonly BlockTable s_Small = new BlockTable(BlocksSmall, 0xC4A7u, 0.6f);

        /// <summary>The lumps' height 0..1 at tile coordinates (u, v) (texture only: the pile's blocks are geometry).</summary>
        public static float BlockHeight(float u, float v) => s_Medium.At(u, v);

        /// <summary>The small chunks' height 0..1 (texture only).</summary>
        public static float ChunkHeight(float u, float v) => s_Small.At(u, v);

        /// <summary>Value noise 0..1 that wraps over <paramref name="n"/> lattice cells per tile.</summary>
        private static float TileNoise(float u, float v, int n, uint seed)
        {
            float x = (u - math.floor(u)) * n, y = (v - math.floor(v)) * n;
            int ix = math.min((int)x, n - 1), iy = math.min((int)y, n - 1);
            float tx = Smooth(x - ix), ty = Smooth(y - iy);
            uint x0 = (uint)ix, x1 = (uint)((ix + 1) % n), y0 = (uint)iy, y1 = (uint)((iy + 1) % n);
            float a = math.lerp(TrailRibbonRules.Hash01(x0, y0, seed), TrailRibbonRules.Hash01(x1, y0, seed), tx);
            float b = math.lerp(TrailRibbonRules.Hash01(x0, y1, seed), TrailRibbonRules.Hash01(x1, y1, seed), tx);
            return math.lerp(a, b, ty);
        }

        // ------------------------------------------------------------------------------------------------ textures (RGBA32, bottom-up, linear)

        /// <summary>The debris albedo: dull gray-white on the blocks' tops, blue-gray in the crevices between blocks and chunks (the shading
        /// a crevice has under the open sky), a faint tint per block. <paramref name="dirty"/> adds the dirt accent: brown streaks along
        /// the fall line in the low spots, about a tenth of the area.</summary>
        public static byte[] BlockAlbedo(int size, bool dirty)
        {
            var px = new byte[size * size * 4];
            float3 top = ScourLinear * BlockTop, dirt = new float3(0.47f, 0.41f, 0.35f);
            float3 snow = new float3(TrailRibbonRules.LinearToSrgb(top.x), TrailRibbonRules.LinearToSrgb(top.y), TrailRibbonRules.LinearToSrgb(top.z));
            float3 shade = snow * BlockCrevice;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size, v = (y + 0.5f) / size;
                    float l = BlockHeight(u, v), s = ChunkHeight(u, v);
                    // the lows between the lumps and the gaps between the chunks shade a little toward blue-gray (soft: the blocks'
                    // own shadows do the rest)
                    float open = 1f - 0.34f * (1f - Smooth(math.saturate(1.5f * l))) - 0.2f * (1f - Smooth(math.saturate(2.2f * s)));
                    float tint = 1f + 0.05f * (TileNoise(u, v, 9, 0x71u) - 0.5f) + 0.02f * (TileNoise(u, v, 96, 0x72u) - 0.5f);
                    float3 col = math.lerp(shade, snow, open) * tint;
                    if (dirty)
                    {
                        float streak = TileNoise(u, v * 0.25f, 24, 0x73u);
                        float mask = math.saturate((streak - 0.6f) / 0.15f) * (1f - 0.6f * l);
                        col = math.lerp(col, dirt * (0.85f + 0.3f * l), DirtStrength * mask);
                    }
                    Put(px, x, y, size, col);
                }
            return px;
        }

        /// <summary>The debris normal map (tangent space, x across, y along): the slope of the blocks' edges (part of it: the pile's
        /// vertices carry the blocks themselves), the chunks and a grain, in real meters over BlockTileM.</summary>
        public static byte[] BlockNormal(int size)
        {
            var h = new float[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size, v = (y + 0.5f) / size;
                    h[y * size + x] = 0.16f * BlockHeight(u, v) + 0.1f * ChunkHeight(u, v) + 0.03f * TileNoise(u, v, 128, 0x74u);
                }
            return NormalOf(h, size, BlockTileM);
        }

        /// <summary>The bed's mean albedo (LINEAR): TrailRibbonRules.SnowLinear darkened about 10 % and shifted to blue, so the bed reads
        /// as hard old snow beside the trail and the terrain snow, never as a gray-brown sheet (a tint warmer than the snow did).</summary>
        public static readonly float3 ScourLinear = TrailRibbonRules.SnowLinear * new float3(0.86f, 0.90f, 0.96f);

        /// <summary>The bed and track albedo (sRGB bytes of ScourLinear): hard scoured snow, darker and bluer than the trail, with
        /// streaks down the fall line (whole cycles across the tile: it wraps).</summary>
        public static byte[] ScourAlbedo(int size)
        {
            var px = new byte[size * size * 4];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size, v = (y + 0.5f) / size;
                    float3 lin = math.saturate(ScourLinear * (1f + 2.6f * ScourHeight(u, v)));
                    Put(px, x, y, size, new float3(TrailRibbonRules.LinearToSrgb(lin.x), TrailRibbonRules.LinearToSrgb(lin.y),
                        TrailRibbonRules.LinearToSrgb(lin.z)));
                }
            return px;
        }

        /// <summary>The bed and track normal map: shallow grooves down the fall line.</summary>
        public static byte[] ScourNormal(int size)
        {
            var h = new float[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    h[y * size + x] = ScourHeight((x + 0.5f) / size, (y + 0.5f) / size);
            return NormalOf(h, size, TrailRibbonRules.TileM);
        }

        /// <summary>The scour grooves' height (m, about +-0.015) at tile coordinates: three wave trains across the trail whose phase
        /// drifts slowly down it.</summary>
        private static float ScourHeight(float u, float v)
        {
            const float tau = 2f * math.PI;
            float drift = 0.05f * math.sin(tau * v) + 0.03f * math.sin(tau * 2f * v + 1.3f);
            return 0.005f * math.sin(tau * (5f * u + drift)) + 0.004f * math.sin(tau * (13f * u - 1.7f * drift + 0.31f)) +
                   0.0025f * math.sin(tau * (31f * u + 2.3f * drift + 0.77f));
        }

        private static byte[] NormalOf(float[] h, int size, float tileM)
        {
            var px = new byte[size * size * 4];
            float perM = size / (2f * tileM);   // central difference over two pixels, in m
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = (h[y * size + (x + 1) % size] - h[y * size + (x + size - 1) % size]) * perM;
                    float dy = (h[((y + 1) % size) * size + x] - h[((y + size - 1) % size) * size + x]) * perM;
                    Put(px, x, y, size, 0.5f + 0.5f * math.normalize(new float3(-dx, -dy, 1f)));
                }
            return px;
        }

        private static void Put(byte[] px, int x, int y, int size, float3 rgb)
        {
            int i = (y * size + x) * 4;
            px[i] = (byte)math.round(math.saturate(rgb.x) * 255f);
            px[i + 1] = (byte)math.round(math.saturate(rgb.y) * 255f);
            px[i + 2] = (byte)math.round(math.saturate(rgb.z) * 255f);
            px[i + 3] = 255;
        }
    }
}
