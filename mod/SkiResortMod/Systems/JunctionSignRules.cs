// Pure rules of the junction sign gantries and the lift-base status boards (the art contract is
// assets/blender/junction_signs.manifest.json, letter B).
// Like the T7 trail signs, everything here is DERIVED and never saved: TrailSignSystem plans it with the T7 plan, stands it as LivePath
// props and plans it again on a load, a trail edit, a lift edit or a grading change.
//   * GANTRY at each T7 decision point (TrailSignRules: SignPlanOut.Decisions; forks, loose junctions, lift tops): a timber log gantry with
//     a stack of blades, one per way on. It replaces the T7 signpost there; where no gantry fits (or the gantry prefabs are not loaded)
//     the T7 signpost stays.
//   * ROWS (Rows): one trail blade per exit with its signs on (a trail with FlagSignsOff gives no row), plus one lift blade for each lift
//     whose base lies within LiftReachM of an exit's end (one hop, the run graph's LiftBase rule; owned by that exit). Order: lifts first,
//     then easiest to hardest (band, then grade; unrated last), then by name (names on) or trail order. More than MaxRows: keep every lift
//     and the first trail of each look, then the rest in order (RowsDropped).
//   * ARROW (SideOf): the heading change from the reader's direction (the approach at the fork; a lift top or trails that start together:
//     the mean exit direction) to the exit, measured to the exit's spine ArrowProbeM past where it leaves: within StraightDeg = C (up
//     arrow), else L or R. Plan Left(d) = (-d.y, d.x) is the reader's left.
//   * SYMBOL PLATE (PlateOf): North American circle / square / diamond / double, the lift icon on lift rows; European grading: the disc
//     plate in the class color (SkiSignPlateDisc, EuDiscColors rows; NOT in art round B: skipped as a missing prefab, one log line).
//   * NAMES OFF = NO GANTRY (GantriesOn: gantries never ship with stub blades). Without Write Everywhere
//     (JunctionSignSeam.NamesAvailable false) the system plans no gantry: every decision point keeps its T7 signpost and markers, a complete
//     vanilla read, and the lift bases get the plain board (complete without text). The 0.9 m stub path below stays in the rules, dormant.
//   * WIDTH (BladeWidth, GantryFor): names off = every row the 0.9 m stub on a Gantry18 (dormant, see above). Names on = 1.6 m blades on a
//     Gantry18, the 2.0 m blades on a Gantry24 when a name does not fit the 1.6 name field (NameCharM estimate). One width per gantry, so
//     arrows and symbols form columns.
//   * STACKS: at most StackMax rows per face. More: two gantries side by side (L rows on the reader's left one, R rows on the right one,
//     C rows on the shorter). A second approach from the other side (SignDecision.Approach2) reads the BACK face: Pair = one Gantry24
//     with both faces at one width when the row counts differ by at most one and names are on, standing AT the fork (both readers meet
//     it before they turn; the side away from the exits first, within JunctionSlideSteps steps); else a second gantry of its own.
//   * PLACEMENT (Place): beside the approach's wall GantrySetbackM uphill of the fork on the branch side (T7's side rule), at a lift top
//     GantryAheadM down the mean exit direction; candidates slide SlideStepM along the trail (and across, at a top) up to SlideSteps
//     steps, then the other wall. At a lift top the wide trails often cover the open snow below the station (2 of 7 Corwen tops): then
//     each exit's walls from its entry down, still GantryStationClearM from the top. A candidate is clear when the posts and the center stand FootMarginM outside every trail, GantryLineClearM
//     (plan) from every lift line (a signpost stood by a gondola line and tower), GantryStationClearM from every station,
//     GantrySpacingM from every other gantry or board, and the ground falls at most MaxFallM across the posts (the posts sink 0.75 m).
//     No clear candidate: no gantry (the T7 signpost stays; NoSpot).
//   * OBSTACLES (gantries against snow guns, a gantry about 2 m from a lodge wall, gantries inside forest,
//     a board against a station wall): with SignObstacles given, a candidate also keeps GantryBuildingClearM from every building
//     footprint, GantryPropClearM from every prop and GantryTrunkClearM from every tree trunk (center, posts, beam ends; boards the
//     Board* values), and a gantry takes the first candidate with no tree within TreeNearM, else the clear one with the fewest (NearTrees).
//     The approach search runs at the wall gap and 3 m farther out (WallGapsM); boards also try BoardSideSteps. Merge: rows that would
//     print the same blade (kind, arrow, symbol, name) are one row. Unsigned: decision points left with neither a gantry nor a signpost.
//   * Wide clearance (a trunk between a gantry's posts, a gantry under a crown, a gantry on a fence line, a board with a mast
//     right behind it): the obstacle test covers the whole footprint (the beam between the posts, the posts' depth: GapToRect) instead of
//     five points, nets (fences, roads, paths) keep GantryNetClearM, and the tree score counts trunks within TreeNearM, crowns over the
//     blades (CrownWeight each) and trunks in the reader's view corridor (ViewDepthM in front of the face, CrownWeight each). A decision
//     with no clear spot widens the search (PlaceWide: farther up the approach, every exit's walls, farther out) and then relaxes the
//     clearances once (Relaxed*); the reason of each failure is kept for the unsigned list (Reasons).
//   * PlanAll: the whole plan (canonical input order, T7, junctions, DropReplaced, Unsigned) as the system's worker runs it; the
//     tests call the same entry.
//   * BOARD (PlanBoards) at each complete lift's base station: SkiLiftBoardPlain (names off) or SkiLiftBoard (names on, the WE rows),
//     BoardBackM behind the station on the reader's left of the line (the corral lies on the right), facing down the line; the lamp
//     (SkiLiftBoardLampOpen / Closed, swapped by the system) from LampOpen: the lift is complete, powered, not closed by the player or its
//     area, and the lift hours run (LiftsOpenHour to the last ride).
//   * LODGE rows (DerivedKinds.Lodge, the A2 lodge art): an exit whose end has a lodge door within LodgeReachM gets that lodge's
//     blade (one hop, as a lift), ordered lifts, lodges, trails; the gantry's blades then take three color rows (BladeRows, in the key).
//     SASHES (Parts with a closed predicate, the live layer): a closed trail's blade gets Sash16 / Sash20 in front of it. PlanAll runs
//     TrailSignRules.PlanDerived after DropReplaced (TrailSignRules.Derived.cs).
// Pure: System, System.Collections.Generic, Unity.Mathematics. Linked into tests/TrailBatch (TB-JS*) and tests/MigrationBatch (MB-JS).

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The arrow of a blade (the blade prefab's side): to the reader's left, right, or ahead.</summary>
    public enum BladeSide : byte { L = 0, R = 1, C = 2 }

    /// <summary>What a blade names. The value is the blade mesh's ColorProperties row (0 Lift charcoal, 1 Trail, 2 Lodge wood brown,
    /// a row the A2 blades add), picked by seed.</summary>
    public enum RowKind : byte { Lift = 0, Trail = 1, Lodge = 2 }

    public enum GantryKind : byte { G18 = 0, G24 = 1 }

    /// <summary>A back face's fate: no back rows, both faces on one Gantry24, or a gantry of its own.</summary>
    public enum PairLayout : byte { Single = 0, Paired = 1, Split = 2 }

    public enum SignPartRole : byte { Gantry = 0, Blade = 1, Plate = 2, Board = 3, Lamp = 4, Sash = 5, Sign = 6, Digit = 7, NameStrip = 8 }

    /// <summary>The seam to the Write Everywhere integration (Integrations/WriteEverywhereIntegration.cs, its only writer). False (the
    /// default, and whenever WE is absent or its bind failed) = no names on any sign: no gantry (the T7 signposts stand, GantriesOn) and the
    /// plain board. True once WE took our layouts; the sign system's input hash reads it, so the next check plans again with name blades and
    /// the WE board.</summary>
    public static class JunctionSignSeam
    {
        public static volatile bool NamesAvailable;
    }

    /// <summary>One blade of a gantry face.</summary>
    public struct BladeRow
    {
        public RowKind Kind;
        public BladeSide Side;
        /// <summary>The trail's look (Trail rows); None for a lift row and an unrated trail (no plate).</summary>
        public SignStyle Style;
        /// <summary>The trail index (Trail rows), the lift index (Lift rows) or the lodge index (Lodge rows) in the caller's lists.</summary>
        public int Target;
        /// <summary>The exit trail whose signs flag the row follows.</summary>
        public int Owner;
        public float AngleDeg;
        public int Band;
        public float GradePct;
        /// <summary>The destination's name when names are on (the WE text), else null.</summary>
        public string Name;
        /// <summary>The trail's number when the blade text is "12 Name" (European grading), else 0. The width plan counts its digits.</summary>
        public int Number;
    }

    /// <summary>One gantry to stand.</summary>
    public sealed class GantryPlan
    {
        /// <summary>The decision point, 1-based into SignPlanOut.Decisions.</summary>
        public int Decision;
        public GantryKind Kind;
        /// <summary>Blade width class: 9 (0.9 m stub), 16 or 20.</summary>
        public int Width;
        public float2 Pos;
        /// <summary>Facing: +Z (the readable side) toward the reader.</summary>
        public float Yaw;
        /// <summary>The blades' ColorProperties row count: 2 (Lift, Trail), 3 once the A2 blades carry the Lodge row (lodge rows on).</summary>
        public int BladeRows = 2;
        public readonly List<BladeRow> Front = new List<BladeRow>(), Back = new List<BladeRow>();
    }

    /// <summary>A lift as the sign rules read it (one census row).</summary>
    public struct SignLift
    {
        public float2 Base;
        /// <summary>The direction the line leaves the base station (uphill), unit; zero when unknown.</summary>
        public float2 Axis;
        public bool HasBase, Complete;
        public string Name;
    }

    /// <summary>A lodge as the gantry rows read it: its door (the footprint center, [I]: the door is not read) and its name (names on).</summary>
    public struct SignLodge
    {
        public float2 Door;
        public string Name;
    }

    /// <summary>One lift-base status board to stand (the lamp is the system's live part).</summary>
    public sealed class BoardPlan
    {
        public int Lift;
        public float2 Pos;
        public float Yaw;
        public bool Names;
    }

    /// <summary>One prop of a gantry or a board, in world space (y = the ground height given).</summary>
    public struct SignPart
    {
        public string Prefab;
        /// <summary>The ColorProperties row to show (-1 = the prefab has one look) and the row count.</summary>
        public int Variation, Variations;
        public float3 Pos;
        public quaternion Rot;
        public SignPartRole Role;
        public int Row;
        public bool Back;
    }

    /// <summary>The result of one junction plan.</summary>
    public sealed class JunctionPlanOut
    {
        public readonly List<GantryPlan> Gantries = new List<GantryPlan>();
        public readonly List<BoardPlan> Boards = new List<BoardPlan>();
        /// <summary>Decision points that got a gantry (1-based, SignPlanOut.Decisions).</summary>
        public readonly HashSet<int> Signed = new HashSet<int>();
        /// <summary>Decision points with no clear spot (1-based): their T7 signpost stays.</summary>
        public readonly List<int> Unplaced = new List<int>();
        /// <summary>Decisions with fewer than two rows (the T7 signpost stays), decisions with no clear spot, rows dropped over MaxRows,
        /// faces paired on a Gantry24, lifts with no clear board spot.</summary>
        public int FewRows, NoSpot, RowsDropped, Paired, BoardNoSpot;
        /// <summary>Rows merged into an identical one (same kind, arrow, symbol and name), gantries that stand with a tree within
        /// TreeNearM (no tree-free spot in reach).</summary>
        public int RowsMerged, NearTrees;
        /// <summary>Decision points (1-based) with neither a gantry nor a signpost after the whole plan (Unsigned); a decision whose
        /// owner trail has its signs off is not counted.</summary>
        public readonly List<int> Unsigned = new List<int>();
        /// <summary>Why each unsigned decision point has no sign (same order as Unsigned): where it is, the gantry's and the
        /// signpost's rejected candidates by cause.</summary>
        public readonly List<string> UnsignedWhy = new List<string>();
        /// <summary>Why a decision point got no gantry (1-based decision -> the rejected candidates by cause).</summary>
        public readonly Dictionary<int, string> Reasons = new Dictionary<int, string>();
        /// <summary>Gantries and boards that stand only by the relaxed clearances.</summary>
        public int Relaxed;
        /// <summary>Lodge rows on the planned gantries (both faces).</summary>
        public int LodgeRows;

        public void Clear()
        {
            Gantries.Clear();
            Boards.Clear();
            Signed.Clear();
            Unplaced.Clear();
            Unsigned.Clear();
            UnsignedWhy.Clear();
            Reasons.Clear();
            FewRows = NoSpot = RowsDropped = Paired = BoardNoSpot = RowsMerged = NearTrees = Relaxed = LodgeRows = 0;
        }
    }

    /// <summary>Everything one sign plan reads (JunctionSignRules.PlanAll). PlanAll reorders the lists in place.</summary>
    public sealed class SignPlanInput
    {
        public readonly List<SignTrail> Trails = new List<SignTrail>();
        /// <summary>Per trail (parallel to Trails), read only when Names is on.</summary>
        public readonly List<string> TrailNames = new List<string>();
        public readonly List<float2> Stations = new List<float2>(), Tops = new List<float2>();
        public readonly List<float4> Lines = new List<float4>();
        public readonly List<SignLift> Lifts = new List<SignLift>();
        public GradeScheme Scheme;
        public bool Names, Gantries, Boards;
        /// <summary>The terrain height (null = flat) for the gantries' fall check.</summary>
        public Func<float2, float> Height;
        /// <summary>Null = none.</summary>
        public SignObstacles Obstacles;
        /// <summary>The derived kinds whose prefabs are loaded (TrailSignRules.KindsLoaded); None = the plan without derived kinds.</summary>
        public DerivedKinds Derived;
        /// <summary>The lodges for the Lodge blade rows (read with DerivedKinds.Lodge only). PlanAll sorts them (LodgeOrder).</summary>
        public readonly List<SignLodge> Lodges = new List<SignLodge>();
        /// <summary>The park gate slots (filled by the terrain park rules; empty without parks).</summary>
        public readonly List<ParkGateSlot> ParkGates = new List<ParkGateSlot>();
    }

    /// <summary>One sign plan's result (JunctionSignRules.PlanAll).</summary>
    public sealed class SignPlanResult
    {
        public readonly List<SignSpot> Spots = new List<SignSpot>();
        public readonly SignPlanOut Report = new SignPlanOut();
        public readonly JunctionPlanOut Junctions = new JunctionPlanOut();
        /// <summary>The canonical order: new index -> the caller's index (trails, lifts).</summary>
        public int[] TrailOrder = new int[0], LiftOrder = new int[0];
        /// <summary>The lodges' canonical order (new index -> the caller's index).</summary>
        public int[] LodgeOrder = new int[0];
    }

    public static class JunctionSignRules
    {
        // ---- the art contract (junction_signs.manifest.json, letter B, game frame: +Z readable, y up)
        public const int StackMax = 5;                 // rows per face (stack_max)
        public const int MaxRows = 10;                 // rows per reader (two gantries side by side)
        public const float PitchM = 0.38f;             // blade k hangs at the hang row origin - (0, k x pitch, 0)
        public const float HangY = 3.905f;             // hang row origin height
        public const float BackRowZ = 0.03f;           // Gantry24: the front row at +z, the back row at -z (yaw 180)
        public const float FaceY = -0.22f, FaceZ = 0.0125f;   // a plate's origin (its back center) on the blade's front face
        public const float Half18 = 1.33f, Post18 = 1.03f;    // Gantry18: half width (bounds), post centers
        public const float Half24 = 1.63f, Post24 = 1.33f;
        public const float BoardHalf = 0.82f, BoardPost = 0.7f;   // SkiLiftBoard footprint 1.64 x 0.575

        // ---- rows and arrows
        public const float ArrowProbeM = 40f;          // an exit's direction: to its spine this far past where it leaves
        public const float StraightDeg = 20f;          // within this of the reader's heading: the up arrow (C)
        public const float LiftReachM = 150f;          // = SkiRunGraphRules.BottomReachM: an exit whose end has a lift base this close
        public const float NameCharM = 0.048f;         // [U] a name's width per character at the WE cap height (unverified in game)
        public const float Field16M = 0.645f, Field20M = 1.045f;   // the name fields (name_field_width_m)

        // ---- placement
        public const float GantrySetbackM = 16f;       // uphill of the fork on the approach (reading time; T7's post uses 8)
        public const float GantryAheadM = 22f;         // below a lift top, out of the unload zone (T7's post uses 18)
        public const float SlideStepM = 2.5f;
        public const int SlideSteps = 6;               // +-15 m
        public const int JunctionSlideSteps = 2;       // a paired Gantry24 stays within +-5 m of the fork
        public const float WallGapM = 1.5f;            // from the wall to the nearest gantry edge
        public const float MemberGapM = 0.6f;          // between two gantries side by side
        public const float FootMarginM = 1f;           // posts and center this far outside every trail
        public const float GantryLineClearM = 8f;      // from every lift line (plan)
        public const float GantryStationClearM = 20f;  // from every lift station
        public const float GantrySpacingM = 6f;        // from every other gantry or board
        public const float MaxFallM = 1.5f;            // ground fall across the posts (they sink 0.75 m)
        public const float SignClearM = 6f;            // a T7 pole or marker this close to a gantry or a board goes
        // Obstacles from the static search tree (SignObstacles): gantries against snow guns, a gantry near a lodge wall, gantries hidden in forest;
        // a board against a station wall
        public const float GantryBuildingClearM = 4f;  // posts, center and beam ends from a building footprint
        public const float GantryPropClearM = 2.5f;    // ... from a prop (a snow gun, a mast, a bench)
        public const float GantryTrunkClearM = 1.5f;   // ... from a tree trunk
        public const float TreeNearM = 5f;             // a tree this close to a gantry's center or posts hides it: the search prefers none
        public const float BoardBuildingClearM = 2.5f;
        public const float BoardPropClearM = 3f;       // From 2 m, now from the whole footprint
        public const float BoardTrunkClearM = 1.2f;
        public const float GantryNetClearM = 1.5f;     // From a net's strip (a fence, a road, a path)
        public const float BoardNetClearM = 1f;
        public const float GantryHalfDepthM = 0.5f;    // The footprint's half depth (the posts and the hanging blades)
        public const float BoardHalfDepthM = 0.35f;
        public const float CrownMarginM = 0.3f;        // A crown this close to the blades counts as over them
        public const float ViewDepthM = 8f;            // The reader's view corridor in front of the face
        public const int CrownWeight = 3;              // A crown over the blades or a trunk in the view corridor counts as this many trees
        public const float WideBackM = 48f;            // PlaceWide walks the approach this far uphill of the fork
        public const float WideExitM = 40f;            // ... and each exit's walls this far down
        public static readonly float[] WideGapsM = { WallGapM, WallGapM + 3f, WallGapM + 6f };
        public const float RelaxedLineClearM = 5f, RelaxedStationClearM = 14f, RelaxedObstacleShare = 0.6f;   // The second pass
        public static readonly float[] WallGapsM = { WallGapM, WallGapM + 3f };   // the approach search: at the wall gap, then 3 m farther out
        public static readonly float[] BoardSideSteps = { BoardSideM, BoardSideM + 4f, BoardSideM + 8f };

        // ---- boards
        public static readonly float[] BoardBackM = { 16f, 20f, 12f, 24f };
        public const float BoardSideM = 7f;
        public const float BoardLineClearM = 4f;
        public const float BoardOwnClearM = 12f;       // from its own station
        public const float BoardStationClearM = 14f;   // from every other station (T7's StationClearM)
        public const float BoardFootMarginM = 0.5f;
        public static readonly float3 LampOnBoard = new float3(0.45f, 2f, 0.1156f);       // lamp_origin_game, SkiLiftBoard
        public static readonly float3 LampOnPlain = new float3(-0.4f, 1.91f, 0.1156f);    // lamp_origin_game, SkiLiftBoardPlain

        // ---- the prefabs (the 27 object prefabs of the art contract; PlateDisc is not in art B)
        public const string Gantry18 = "SkiSignGantry18";
        public const string Gantry24 = "SkiSignGantry24";
        public const string PlateCircle = "SkiSignPlateCircle";
        public const string PlateSquare = "SkiSignPlateSquare";
        public const string PlateDiamond = "SkiSignPlateDiamond";
        public const string PlateDouble = "SkiSignPlateDouble";
        public const string PlateLift = "SkiSignPlateLift";
        public const string PlateDisc = "SkiSignPlateDisc";   // EU disc in the class color (EuDiscColors rows): an art follow-up
        public const string Board = "SkiLiftBoard";
        public const string BoardPlain = "SkiLiftBoardPlain";
        public const string LampOpen = "SkiLiftBoardLampOpen";
        public const string LampClosed = "SkiLiftBoardLampClosed";
        // The lodge plate and the closed sashes (not in AllPrefabs: TrailSignRules.DerivedPrefabs resolves them)
        public const string PlateLodge = "SkiSignPlateLodge";
        public const string Sash16 = "SkiSignSashClosed16";
        public const string Sash20 = "SkiSignSashClosed20";
        // T355b2 (A2 art C): the trailhead's own plates, 0.40 m, on the header's socket (TrailSignRules.TrailheadPlate); the disc carries the EU rows
        public const string TrailheadPlateCircle = "SkiTrailheadPlateCircle";
        public const string TrailheadPlateSquare = "SkiTrailheadPlateSquare";
        public const string TrailheadPlateDiamond = "SkiTrailheadPlateDiamond";
        public const string TrailheadPlateDouble = "SkiTrailheadPlateDouble";
        public const string TrailheadPlateDisc = "SkiTrailheadPlateDisc";
        public static readonly string[] TrailheadPlates =
            { TrailheadPlateCircle, TrailheadPlateSquare, TrailheadPlateDiamond, TrailheadPlateDouble, TrailheadPlateDisc };
        public const float SashZ = 0.02f;   // the sash's origin in front of the blade's origin (A2 contract: it covers the blade's front face)
        public const float LodgeReachM = 150f;   // A lodge whose door lies this close to an exit's end gets a row (one hop, as LiftReachM)

        private static readonly string[] Sides = { "L", "R", "C" };

        /// <summary>The blade prefab: SkiSignBlade09{L,R,C} (stubs, both colorways by row) or SkiSignBlade{16,20}{Lift,Trail}{L,R,C}. A Lodge
        /// row takes the Lift object prefab (T355b2, A2 art C: light ink and the single-plate name start; its third color row is the wood brown).</summary>
        public static string BladePrefab(int width, RowKind kind, BladeSide side) =>
            width == 9 ? "SkiSignBlade09" + Sides[(int)side]
                       : "SkiSignBlade" + (width == 20 ? "20" : "16") + (kind == RowKind.Trail ? "Trail" : "Lift") + Sides[(int)side];

        /// <summary>Every prefab name the gantries and boards can use (resolved once per load).</summary>
        public static readonly string[] AllPrefabs = BuildAll();

        private static string[] BuildAll()
        {
            var all = new List<string> { Gantry18, Gantry24 };
            foreach (BladeSide s in new[] { BladeSide.L, BladeSide.R, BladeSide.C })
            {
                all.Add(BladePrefab(9, RowKind.Trail, s));
                foreach (int w in new[] { 16, 20 })
                {
                    all.Add(BladePrefab(w, RowKind.Lift, s));
                    all.Add(BladePrefab(w, RowKind.Trail, s));
                }
            }
            all.AddRange(new[] { PlateCircle, PlateSquare, PlateDiamond, PlateDouble, PlateLift, PlateDisc, Board, BoardPlain, LampOpen, LampClosed });
            return all.ToArray();
        }

        /// <summary>The symbol plate of a row and its color row (-1 = one look). Null for a trail with no look (unrated).</summary>
        public static string PlateOf(RowKind kind, SignStyle style, out int variation, out int variations)
        {
            variation = -1;
            variations = 0;
            if (kind == RowKind.Lift)
                return PlateLift;
            if (kind == RowKind.Lodge)
                return PlateLodge;
            switch (style)
            {
                case SignStyle.NaGreen: return PlateCircle;
                case SignStyle.NaBlue: return PlateSquare;
                case SignStyle.NaBlack: return PlateDiamond;
                case SignStyle.NaDouble: return PlateDouble;
            }
            variation = Array.IndexOf(TrailSignRules.EuDiscColors, style);
            variations = TrailSignRules.EuDiscColors.Length;
            return variation >= 0 ? PlateDisc : null;
        }

        /// <summary>The trailhead's plate of a trail's look (the 0.40 m A2 plates; the EU disc in the class color row); null = unrated.</summary>
        public static string TrailheadPlateOf(SignStyle style, out int variation, out int variations)
        {
            variation = -1;
            variations = 0;
            switch (style)
            {
                case SignStyle.NaGreen: return TrailheadPlateCircle;
                case SignStyle.NaBlue: return TrailheadPlateSquare;
                case SignStyle.NaBlack: return TrailheadPlateDiamond;
                case SignStyle.NaDouble: return TrailheadPlateDouble;
            }
            variation = Array.IndexOf(TrailSignRules.EuDiscColors, style);
            variations = TrailSignRules.EuDiscColors.Length;
            return variation >= 0 ? TrailheadPlateDisc : null;
        }

        /// <summary>The plate's x on the blade's front face (single_symbol_origin / double_symbol_origin per blade, game frame).</summary>
        public static float PlateX(int width, BladeSide side, bool wide)
        {
            float x;
            if (width == 9)
                x = wide ? 0.21f : 0.14f;
            else if (width == 20)
                x = wide ? 0.34f : 0.41f;
            else
                x = wide ? 0.14f : 0.21f;
            // the arrow end: +X on L and C blades of 16 / 20 (the symbol sits left of the name), the stubs mirror it
            bool plus = width == 9 ? side == BladeSide.R : side != BladeSide.R;
            return plus ? x : -x;
        }

        /// <summary>The arrow of an exit from the reader's heading: within StraightDeg = C, a left turn (counter-clockwise in plan) = L.</summary>
        public static BladeSide SideOf(float2 readDir, float2 toExit, out float angleDeg)
        {
            float2 a = math.normalizesafe(readDir, new float2(0f, 1f)), b = math.normalizesafe(toExit, a);
            angleDeg = math.degrees(math.atan2(a.x * b.y - a.y * b.x, math.dot(a, b)));
            if (math.abs(angleDeg) <= StraightDeg)
                return BladeSide.C;
            return angleDeg > 0f ? BladeSide.L : BladeSide.R;
        }

        /// <summary>The blade width of a face: 9 without names; with names 16, or 20 when a name is wider than the 1.6 name field.
        /// A numbered row's text is "12 Name" (BladeLabel), so its digits and the space count too, as long as the text still fits the
        /// 2.0 field; a text that would not fit it falls back to the name alone (BladeLabel), and the name decides the width.</summary>
        public static int BladeWidth(bool names, IReadOnlyList<BladeRow> rows)
        {
            if (!names)
                return 9;
            if (rows != null)
                foreach (BladeRow r in rows)
                    if (r.Name != null && LabelChars(r.Number, r.Name) * NameCharM > Field16M)
                        return 20;
            return 16;
        }

        /// <summary>The characters of the text a blade prints: "12 Name" while it fits the 2.0 name field, else the name alone.</summary>
        public static int LabelChars(int number, string name)
        {
            if (name == null)
                return 0;
            if (number >= 1)
            {
                int withNumber = name.Length + NumberChars(number);
                if (withNumber * NameCharM <= Field20M)
                    return withNumber;
            }
            return name.Length;
        }

        /// <summary>The digits of a number and the space after it.</summary>
        public static int NumberChars(int number)
        {
            int n = 2;
            for (int v = number; v >= 10; v /= 10)
                n++;
            return n;
        }

        /// <summary>The text a blade prints for a trail: "12 Name" when it fits the 2.0 name field, else the name alone (the number stays on
        /// the sign's disc). Null in, null out.</summary>
        public static string BladeLabel(int number, string name)
        {
            if (name == null || number < 1 || LabelChars(number, name) == name.Length)
                return name;
            return TrailNumberRule.Label(number, name);
        }

        /// <summary>Gantry24 for the 2.0 blades and for two faces back to back; else Gantry18 (the stubs always hang on a Gantry18).</summary>
        public static GantryKind GantryFor(int width, bool paired) => width == 20 || paired ? GantryKind.G24 : GantryKind.G18;

        /// <summary>The art's pairing rule: back rows pair with the front rows on ONE Gantry24 at one width when names are on and the counts
        /// differ by at most one; stubs never pair (they look lost on the 2.4 m gantry), two or more rows apart = a gantry of its own.</summary>
        public static PairLayout Pair(int front, int back, bool names)
        {
            if (back <= 0)
                return PairLayout.Single;
            if (!names || front <= 0 || front > StackMax || back > StackMax || Math.Abs(front - back) > 1)
                return PairLayout.Split;
            return PairLayout.Paired;
        }

        /// <summary>The ordering: lifts first, then lodges, then easiest to hardest (band, then grade; unrated last), then name, then
        /// target.</summary>
        public static int Compare(BladeRow a, BladeRow b)
        {
            if (a.Kind != b.Kind)
                return RankOf(a.Kind).CompareTo(RankOf(b.Kind));
            if (a.Kind == RowKind.Trail)
            {
                int ba = a.Band < 0 ? 99 : a.Band, bb = b.Band < 0 ? 99 : b.Band;
                if (ba != bb)
                    return ba.CompareTo(bb);
                if (a.GradePct != b.GradePct)
                    return a.GradePct.CompareTo(b.GradePct);
            }
            int n = string.CompareOrdinal(a.Name ?? "", b.Name ?? "");
            return n != 0 ? n : a.Target.CompareTo(b.Target);
        }

        private static int RankOf(RowKind k) => k == RowKind.Lift ? 0 : k == RowKind.Lodge ? 1 : 2;

        /// <summary>Over MaxRows: every lift, then the first trail of each look, then the rest in order, MaxRows in all; the order is kept.
        /// Returns the rows dropped.</summary>
        public static int Cap(List<BladeRow> rows)
        {
            if (rows.Count <= MaxRows)
                return 0;
            var keep = new bool[rows.Count];
            int kept = 0;
            for (int i = 0; i < rows.Count && kept < MaxRows; i++)
                if (rows[i].Kind == RowKind.Lift)
                {
                    keep[i] = true;
                    kept++;
                }
            for (int i = 0; i < rows.Count && kept < MaxRows; i++)   // Then every lodge
                if (!keep[i] && rows[i].Kind == RowKind.Lodge)
                {
                    keep[i] = true;
                    kept++;
                }
            var looks = new HashSet<SignStyle>();
            for (int i = 0; i < rows.Count && kept < MaxRows; i++)
                if (!keep[i] && rows[i].Kind == RowKind.Trail && looks.Add(rows[i].Style))
                {
                    keep[i] = true;
                    kept++;
                }
            for (int i = 0; i < rows.Count && kept < MaxRows; i++)
                if (!keep[i])
                {
                    keep[i] = true;
                    kept++;
                }
            int dropped = 0;
            for (int i = rows.Count - 1; i >= 0; i--)
                if (!keep[i])
                {
                    rows.RemoveAt(i);
                    dropped++;
                }
            return dropped;
        }

        /// <summary>Rows over StackMax split onto two faces side by side: L rows to the left gantry, R rows to the right one, C rows to the
        /// shorter (left on a tie); an overfull side passes its last rows to the other. Each list keeps the order.</summary>
        public static void SplitLeftRight(List<BladeRow> rows, List<BladeRow> left, List<BladeRow> right)
        {
            left.Clear();
            right.Clear();
            foreach (BladeRow r in rows)
            {
                if (r.Side == BladeSide.L)
                    left.Add(r);
                else if (r.Side == BladeSide.R)
                    right.Add(r);
            }
            foreach (BladeRow r in rows)
                if (r.Side == BladeSide.C)
                    (left.Count <= right.Count ? left : right).Add(r);
            while (left.Count > StackMax && right.Count < StackMax)
            {
                right.Add(left[left.Count - 1]);
                left.RemoveAt(left.Count - 1);
            }
            while (right.Count > StackMax && left.Count < StackMax)
            {
                left.Add(right[right.Count - 1]);
                right.RemoveAt(right.Count - 1);
            }
            left.Sort(Compare);
            right.Sort(Compare);
        }

        /// <summary>Gantries stand only with names (Write Everywhere bound) and a gantry prefab loaded. Without names the T7 signpost
        /// Keeps every decision point: no blank or stub blades.</summary>
        public static bool GantriesOn(bool names, bool gantryPrefab) => names && gantryPrefab;

        // ---- the board rows Write Everywhere prints (the formulas are in Integrations/WriteEverywhereIntegration.cs)

        /// <summary>The static methods of SkiResortMod.SkiSignWe the layouts name (assets/we/junction/K45_WE/layouts; TB-JS16 checks every
        /// formula there is one of these, the integration checks each one exists before it binds).</summary>
        public static readonly string[] WeFormulas = { "BladeText", "LiftName", "LiftStatus", "LiftWait", "LastRide", "TrailheadName" };

        /// <summary>Below this wait the board counts minutes one by one; from it on, in WaitStepMin steps.</summary>
        public const int WaitFineMin = 5;
        public const int WaitStepMin = 5;
        /// <summary>A shown step wait holds until the real wait leaves it by more than this (minutes): no flicker at a step's edge.</summary>
        public const float WaitHoldMin = 3.5f;

        /// <summary>The wait the board shows, in whole minutes: 0 = no wait (no line), -1 = none shown (unknown capacity, or not open).
        /// Under WaitFineMin: the minutes rounded up (1..4). From it on: the nearest WaitStepMin step, held while the real wait stays within
        /// WaitHoldMin of the shown step (<paramref name="shownBefore"/>, -1 = nothing shown yet). <paramref name="waitS"/> = LiftRiderRules.WaitSeconds.</summary>
        public static int WaitShownMin(bool open, int line, float waitS, int shownBefore)
        {
            if (!open)
                return -1;
            if (line <= 0)
                return 0;
            if (!(waitS >= 0f) || float.IsInfinity(waitS))
                return -1;
            float min = waitS / 60f;
            if (min < WaitFineMin - 0.5f)
                return Math.Max(1, (int)Math.Ceiling(min - 1e-4f));
            if (shownBefore >= WaitFineMin && Math.Abs(min - shownBefore) <= WaitHoldMin)
                return shownBefore;
            int step = (int)Math.Round(min / WaitStepMin, MidpointRounding.AwayFromZero) * WaitStepMin;
            return Math.Max(WaitFineMin, step);
        }

        /// <summary>A minute of the day as the game's clock shows it (the hub's clockText, trailMapRules.ts): "16:20" or "4:20 PM". Null
        /// for a negative minute.</summary>
        public static string ClockText(int minuteOfDay, bool twelveHour)
        {
            if (minuteOfDay < 0)
                return null;
            int m = minuteOfDay % 1440, h = m / 60, mm = m % 60;
            if (!twelveHour)
                return h.ToString("00", System.Globalization.CultureInfo.InvariantCulture) + ":" + mm.ToString("00", System.Globalization.CultureInfo.InvariantCulture);
            int h12 = h % 12 == 0 ? 12 : h % 12;
            return h12.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + mm.ToString("00", System.Globalization.CultureInfo.InvariantCulture) +
                   (h < 12 ? " AM" : " PM");
        }

        /// <summary>The lamp: green while the lift takes riders. Complete, powered, not closed by the player (Close lift) nor by its area
        /// (no open run), and inside the lift hours: from <paramref name="openHour"/> (SkiDayRules.LiftsOpenHour) through the last ride
        /// minute (<paramref name="lastRideMin"/>, minutes after midnight, the hub's "Last ride").</summary>
        public static bool IsLampOpen(bool complete, bool powered, bool playerClosed, bool areaClosed, double hour, double openHour, int lastRideMin) =>
            complete && powered && !playerClosed && !areaClosed && hour >= openHour && hour * 60.0 < lastRideMin + 1;

        // ---------------------------------------------------------------- the plan

        private sealed class Ctx
        {
            public IReadOnlyList<SignTrail> Trails;
            public TrailShape[] Shapes;
            public float[][] Arcs;
            public float[] Lens;
            public float4[] Boxes;
            public IReadOnlyList<SignLift> Lifts;
            public IReadOnlyList<float4> Lines;
            public IReadOnlyList<float2> Stations;
            public IReadOnlyList<string> Names;
            public GradeScheme Scheme;
            public bool NamesOn;
            public Func<float2, float> Height;
            public SignObstacles Obstacles;
            /// <summary>The lodges for Lodge rows (null = none: lodge rows off).</summary>
            public IReadOnlyList<SignLodge> Lodges;
            public int LodgeRows;
            public readonly List<float2> Placed = new List<float2>();
            // The best clear candidate so far (fewest trees near), used when no candidate is tree-free
            public int BestTrees = int.MaxValue;
            public readonly List<float2> BestPos = new List<float2>();
            public float BestYaw;
            public int Merged, NearTrees, Relaxed;
            /// <summary>The second pass (Relaxed* clearances) and the rejected candidates by cause since ResetRejects.</summary>
            public bool Relax;
            public int Tried, ByObstacle, BySpacing, ByTrail, ByLine, ByStation, BySlope, ByTrees;

            public void ResetRejects() => Tried = ByObstacle = BySpacing = ByTrail = ByLine = ByStation = BySlope = ByTrees = 0;

            public string RejectText() =>
                $"{Tried} spot(s) tried: {ByTrail} in a trail, {ByLine} by a lift line, {ByStation} by a station, {ByObstacle} in an obstacle, " +
                $"{BySpacing} by another sign, {BySlope} too steep, {ByTrees} among trees";
        }

        /// <summary>Gantries at the decision points and boards at the lift bases (file header). <paramref name="trailNames"/> (null = none)
        /// and SignLift.Name feed the rows only when <paramref name="names"/> is on. <paramref name="height"/> (null = flat) samples the
        /// terrain for the fall check. <paramref name="into"/> is cleared first.</summary>
        public static void Plan(IReadOnlyList<SignTrail> trails, IReadOnlyList<SignDecision> decisions, IReadOnlyList<SignLift> lifts,
            IReadOnlyList<float4> lines, IReadOnlyList<float2> stations, GradeScheme scheme, bool names, IReadOnlyList<string> trailNames,
            Func<float2, float> height, bool gantries, bool boards, JunctionPlanOut into) =>
            Plan(trails, decisions, lifts, lines, stations, scheme, names, trailNames, height, gantries, boards, into, null);

        /// <summary>Plan with the obstacles (null = none): every gantry and board candidate keeps GantryBuildingClearM / GantryPropClearM /
        /// GantryTrunkClearM (boards: the Board* values) from them, and a gantry prefers a candidate with no tree within TreeNearM.</summary>
        public static void Plan(IReadOnlyList<SignTrail> trails, IReadOnlyList<SignDecision> decisions, IReadOnlyList<SignLift> lifts,
            IReadOnlyList<float4> lines, IReadOnlyList<float2> stations, GradeScheme scheme, bool names, IReadOnlyList<string> trailNames,
            Func<float2, float> height, bool gantries, bool boards, JunctionPlanOut into, SignObstacles obstacles) =>
            Plan(trails, decisions, lifts, lines, stations, scheme, names, trailNames, height, gantries, boards, into, obstacles, null);

        /// <summary>With <paramref name="lodges"/> (null = no lodge art: no lodge rows, two blade color rows; a list, even empty = the
        /// A2 blades with three color rows): an exit whose end has a lodge door within LodgeReachM gets
        /// that lodge's blade (one hop, as a lift), after the lifts and before the trails; the gantry's blades then take three color rows.</summary>
        public static void Plan(IReadOnlyList<SignTrail> trails, IReadOnlyList<SignDecision> decisions, IReadOnlyList<SignLift> lifts,
            IReadOnlyList<float4> lines, IReadOnlyList<float2> stations, GradeScheme scheme, bool names, IReadOnlyList<string> trailNames,
            Func<float2, float> height, bool gantries, bool boards, JunctionPlanOut into, SignObstacles obstacles, IReadOnlyList<SignLodge> lodges)
        {
            into.Clear();
            int n = trails == null ? 0 : trails.Count;
            var c = new Ctx
            {
                Trails = trails, Lifts = lifts, Lines = lines, Stations = stations, Names = names ? trailNames : null, Scheme = scheme,
                NamesOn = names, Height = height, Obstacles = obstacles, Lodges = lodges,
                Shapes = new TrailShape[n], Arcs = new float[n][], Lens = new float[n], Boxes = new float4[n],
            };
            for (int i = 0; i < n; i++)
            {
                TrailShape s = trails[i].Shape;
                if (s == null || s.Count < 2 || !TrailSignRules.Signed(trails[i].Kind))
                    continue;
                c.Shapes[i] = s;
                c.Arcs[i] = TrailRules.Arc(s.Pos);
                c.Lens[i] = c.Arcs[i][s.Count - 1];
                c.Boxes[i] = BoxOf(s);
            }
            if (gantries && decisions != null)
                for (int d = 0; d < decisions.Count; d++)
                    PlanDecision(c, decisions[d], d + 1, into);
            if (boards && lifts != null)
                for (int l = 0; l < lifts.Count; l++)
                    PlanBoard(c, l, into);
            into.RowsMerged = c.Merged;
            into.NearTrees = c.NearTrees;
            into.Relaxed = c.Relaxed;
            into.LodgeRows = c.LodgeRows;
        }

        /// <summary>The decision points left with no sign at all (neither a gantry nor a T7 signpost in <paramref name="spots"/>, the
        /// final list after DropReplaced) into <paramref name="into"/>.Unsigned. A decision whose owner trail has its signs off (FlagSignsOff,
        /// the player's choice) is not counted. Returns the count.</summary>
        public static int Unsigned(IReadOnlyList<SignTrail> trails, IReadOnlyList<SignDecision> decisions, List<SignSpot> spots, JunctionPlanOut into) =>
            Unsigned(trails, decisions, spots, into, null);

        /// <summary>Unsigned, and why (UnsignedWhy, same order): the point, then the gantry's reason (JunctionPlanOut.Reasons; none
        /// planned without names) and the signpost's (SignPlanOut.DropReasons from <paramref name="report"/>, null = not kept).</summary>
        public static int Unsigned(IReadOnlyList<SignTrail> trails, IReadOnlyList<SignDecision> decisions, List<SignSpot> spots, JunctionPlanOut into,
            SignPlanOut report)
        {
            into.Unsigned.Clear();
            into.UnsignedWhy.Clear();
            if (decisions == null)
                return 0;
            var posted = new HashSet<int>();
            foreach (SignSpot s in spots)
                if (s.Kind == SignKind.Signpost && s.Decision > 0)
                    posted.Add(s.Decision);
            for (int d = 0; d < decisions.Count; d++)
            {
                int id = d + 1;
                SignDecision dp = decisions[d];
                int owner = dp.Owner;
                bool off = trails != null && owner >= 0 && owner < trails.Count && (trails[owner].Flags & TrailRules.FlagSignsOff) != 0;
                if (off || into.Signed.Contains(id) || posted.Contains(id))
                    continue;
                into.Unsigned.Add(id);
                string kind = dp.Top ? "lift top" : dp.Approach >= 0 ? "fork" : "shared start";
                string gantry = into.Reasons.TryGetValue(id, out string g) ? g : "none planned";
                string post = report != null && report.DropReasons.TryGetValue(id, out string p) ? p : "not planned";
                into.UnsignedWhy.Add(FormattableString.Invariant($"{id} {kind} ({dp.Pos.x:F0}, {dp.Pos.y:F0}), {dp.Exits.Count} exits: gantry {gantry}; signpost {post}"));
            }
            return into.Unsigned.Count;
        }

        /// <summary>The whole sign plan as TrailSignSystem's worker runs it and the tests call it: the inputs in canonical order
        /// (TrailSignRules.CanonicalOrder; stations, tops and lift lines by position, lifts by base), the T7 plan, the junction plan,
        /// DropReplaced and Unsigned. The input lists are reordered in place; <paramref name="into"/>.TrailOrder / LiftOrder say where each
        /// came from (new index -> old index) so the caller can reorder its own parallel lists (entities).</summary>
        public static void PlanAll(SignPlanInput input, SignPlanResult into)
        {
            into.Spots.Clear();
            OrientDownhill(input);
            into.TrailOrder = TrailSignRules.CanonicalOrder(input.Trails, input.Names ? input.TrailNames : null);
            TrailSignRules.Permute(input.Trails, into.TrailOrder);
            if (input.TrailNames != null && input.TrailNames.Count == input.Trails.Count)
                TrailSignRules.Permute(input.TrailNames, into.TrailOrder);
            RemapParkGates(input.ParkGates, into.TrailOrder);
            input.Stations.Sort(TrailSignRules.ComparePoints);
            input.Tops.Sort(TrailSignRules.ComparePoints);
            input.Lines.Sort(TrailSignRules.CompareLines);
            int nl = input.Lifts.Count;
            into.LiftOrder = new int[nl];
            for (int i = 0; i < nl; i++)
                into.LiftOrder[i] = i;
            List<SignLift> lifts = input.Lifts;
            Array.Sort(into.LiftOrder, (x, y) =>
            {
                SignLift a = lifts[x], b = lifts[y];
                int c = b.HasBase.CompareTo(a.HasBase);
                if (c == 0 && a.HasBase)
                    c = TrailSignRules.ComparePoints(a.Base, b.Base);
                if (c == 0)
                    c = TrailSignRules.ComparePoints(a.Axis, b.Axis);
                if (c == 0)
                    c = b.Complete.CompareTo(a.Complete);
                if (c == 0)
                    c = string.CompareOrdinal(a.Name, b.Name);
                return c != 0 ? c : x.CompareTo(y);
            });
            TrailSignRules.Permute(input.Lifts, into.LiftOrder);
            // The lodges by door, then name
            int nd = input.Lodges.Count;
            into.LodgeOrder = new int[nd];
            for (int i = 0; i < nd; i++)
                into.LodgeOrder[i] = i;
            List<SignLodge> lodges = input.Lodges;
            Array.Sort(into.LodgeOrder, (x, y) =>
            {
                int c = TrailSignRules.ComparePoints(lodges[x].Door, lodges[y].Door);
                if (c == 0)
                    c = string.CompareOrdinal(lodges[x].Name, lodges[y].Name);
                return c != 0 ? c : x.CompareTo(y);
            });
            TrailSignRules.Permute(input.Lodges, into.LodgeOrder);
            TrailSignRules.Plan(input.Trails, input.Stations, input.Tops, input.Lines, input.Scheme, into.Spots, into.Report, input.Obstacles);
            bool lodgeRows = (input.Derived & DerivedKinds.Lodge) != 0;   // the A2 lodge art: three blade color rows, lodges or not
            Plan(input.Trails, into.Report.Decisions, input.Lifts, input.Lines, input.Stations, input.Scheme, input.Names,
                input.Names ? input.TrailNames : null, input.Height, input.Gantries, input.Boards, into.Junctions, input.Obstacles,
                lodgeRows ? input.Lodges : null);
            // the T7 signposts a gantry replaces and the poles / markers by a gantry or a board go
            DropReplaced(into.Spots, into.Junctions);
            // The derived kinds (trailheads, closure ropes, slow, merge, caution, park gates) and the European disc digits
            TrailSignRules.PlanDerived(input, into.Spots, into.Report, into.Junctions);
            Unsigned(input.Trails, into.Report.Decisions, into.Spots, into.Junctions, into.Report);
        }

        /// <summary>The plan reads every trail in the skier's direction (2026-12-11 playtest P11: a trail drawn uphill had every sign facing
        /// away, its trailhead at the bottom and its forks read backward). A trail whose first point stands lower than its last
        /// (TrailRules.DrawnUphill, the rule SkiCarrierSystem's spine uses) gets a reversed copy of its shape (the saved shape is not
        /// touched), and the park gate slots on it, arc lengths from its drawn first point, move to the length less the slot. No height
        /// (input.Height null: flat) and bowls keep the drawn order.</summary>
        public static void OrientDownhill(SignPlanInput input)
        {
            if (input.Height == null)
                return;
            for (int i = 0; i < input.Trails.Count; i++)
            {
                SignTrail t = input.Trails[i];
                TrailShape s = t.Shape;
                if (s == null || s.Count < 2 || t.Kind == TrailRules.TrailBowl ||
                    !TrailRules.DrawnUphill(input.Height(s.Pos[0]), input.Height(s.Pos[s.Count - 1])))
                    continue;
                float[] arc = TrailRules.Arc(s.Pos);
                float len = arc[arc.Length - 1];
                t.Shape = TrailRules.Reversed(s);
                input.Trails[i] = t;
                for (int g = 0; g < input.ParkGates.Count; g++)
                {
                    ParkGateSlot slot = input.ParkGates[g];
                    if (slot.Trail != i)
                        continue;
                    slot.AtM = math.clamp(len - slot.AtM, 0f, len);
                    input.ParkGates[g] = slot;
                }
            }
        }

        /// <summary>A park gate slot holds the caller's trail index (the gather order); PlanAll reorders the
        /// trails into the canonical order, so each slot's Trail is moved to the new index (<paramref name="order"/>: new -> old). A slot whose
        /// index is out of range keeps -1 (PlanDerived skips it).</summary>
        public static void RemapParkGates(List<ParkGateSlot> gates, int[] order)
        {
            if (gates == null || gates.Count == 0)
                return;
            var newOf = new int[order.Length];
            for (int k = 0; k < order.Length; k++)
                newOf[order[k]] = k;
            for (int i = 0; i < gates.Count; i++)
            {
                ParkGateSlot g = gates[i];
                g.Trail = g.Trail >= 0 && g.Trail < newOf.Length ? newOf[g.Trail] : -1;
                gates[i] = g;
            }
        }

        private static void PlanDecision(Ctx c, SignDecision dp, int decision, JunctionPlanOut into)
        {
            var rows = new List<BladeRow>();
            into.RowsDropped += Rows(c, dp, dp.ReadDir, rows);
            if (rows.Count < 2)
            {
                into.FewRows++;
                into.Reasons[decision] = $"{rows.Count} row(s) to show (under 2: the signpost stays)";
                return;
            }
            var back = new List<BladeRow>();
            float2 read2 = float2.zero;
            if (dp.Approach2 >= 0 && c.Shapes[dp.Approach2] != null)
            {
                Frame(c, dp.Approach2, dp.Approach2Arc, out float2 _, out read2, out float _);
                into.RowsDropped += Rows(c, dp, read2, back);
                if (back.Count < 2)
                    back.Clear();
            }
            PairLayout pair = Pair(rows.Count, back.Count, c.NamesOn);
            var group = new List<GantryPlan>();
            if (pair == PairLayout.Paired)
            {
                int width = Math.Max(BladeWidth(true, rows), BladeWidth(true, back));
                var g = new GantryPlan { Decision = decision, Kind = GantryKind.G24, Width = width };
                g.Front.AddRange(rows);
                g.Back.AddRange(back);
                group.Add(g);
                // both readers must meet it before the fork: it stands AT the junction (PlaceAtJunction); no spot = each its own gantry
                if (PlaceAtJunction(c, dp, group))
                {
                    into.Paired++;
                    Commit(c, group, decision, into);
                    return;
                }
                pair = PairLayout.Split;
            }
            if (!Group(c, dp, dp.Approach, dp.ApproachArc, dp.ReadDir, rows, decision, into))
                return;
            if (pair == PairLayout.Split && dp.Approach2 >= 0)
                Group(c, dp, dp.Approach2, dp.Approach2Arc, read2, back, decision, into);
        }

        /// <summary>One reader's rows on one gantry, or on two side by side; placed and committed. False when no spot is clear.</summary>
        private static bool Group(Ctx c, SignDecision dp, int approach, float approachArc, float2 read, List<BladeRow> rows, int decision,
            JunctionPlanOut into)
        {
            int width = BladeWidth(c.NamesOn, rows);
            GantryKind kind = GantryFor(width, false);
            var group = new List<GantryPlan>();
            if (rows.Count <= StackMax)
            {
                var g = new GantryPlan { Decision = decision, Kind = kind, Width = width };
                g.Front.AddRange(rows);
                group.Add(g);
            }
            else
            {
                var left = new List<BladeRow>();
                var right = new List<BladeRow>();
                SplitLeftRight(rows, left, right);
                var gl = new GantryPlan { Decision = decision, Kind = kind, Width = width };
                var gr = new GantryPlan { Decision = decision, Kind = kind, Width = width };
                gl.Front.AddRange(left);
                gr.Front.AddRange(right);
                group.Add(gl);
                group.Add(gr);
            }
            if (!Place(c, dp, approach, approachArc, read, group))
            {
                into.NoSpot++;
                if (!into.Unplaced.Contains(decision))
                    into.Unplaced.Add(decision);
                into.Reasons[decision] = c.RejectText();
                return false;
            }
            Commit(c, group, decision, into);
            return true;
        }

        private static void Commit(Ctx c, List<GantryPlan> group, int decision, JunctionPlanOut into)
        {
            foreach (GantryPlan g in group)
            {
                g.BladeRows = c.Lodges != null ? 3 : 2;   // The A2 blades carry the Lodge row
                foreach (BladeRow r in g.Front)
                    if (r.Kind == RowKind.Lodge)
                        c.LodgeRows++;
                foreach (BladeRow r in g.Back)
                    if (r.Kind == RowKind.Lodge)
                        c.LodgeRows++;
                into.Gantries.Add(g);
                c.Placed.Add(g.Pos);
            }
            into.Signed.Add(decision);
        }

        /// <summary>The rows one reader sees (file header), sorted and capped. Returns the rows dropped over MaxRows.</summary>
        private static int Rows(Ctx c, SignDecision dp, float2 read, List<BladeRow> rows)
        {
            rows.Clear();
            var lifts = new HashSet<int>();
            var lodges = new HashSet<int>();
            var liftRows = new List<BladeRow>();
            for (int k = 0; k < dp.Exits.Count; k++)
            {
                int e = dp.Exits[k];
                if (e < 0 || e >= c.Shapes.Length || c.Shapes[e] == null || (c.Trails[e].Flags & TrailRules.FlagSignsOff) != 0)
                    continue;
                float at = dp.ExitArcs[k];
                float2 probe = TrailRules.PointAt(c.Shapes[e].Pos, c.Arcs[e], Math.Min(c.Lens[e], at + ArrowProbeM));
                float2 to = probe - dp.Pos;
                if (math.lengthsq(to) < 1f)
                {
                    Frame(c, e, at, out float2 _, out float2 de, out float _);
                    to = de;
                }
                BladeSide side = SideOf(read, to, out float angle);
                SignTrail t = c.Trails[e];
                rows.Add(new BladeRow
                {
                    Kind = RowKind.Trail, Side = side, Style = TrailSignRules.DifficultyStyle(c.Scheme, t.Band, t.GradePct), Target = e, Owner = e,
                    AngleDeg = angle, Band = t.Band, GradePct = t.GradePct, Name = c.Names != null && e < c.Names.Count ? c.Names[e] : null,
                    Number = t.Number,
                });
                // one hop to a lift: the nearest complete lift base within LiftReachM of the exit's end
                int lift = NearestLift(c, c.Shapes[e].Pos[c.Shapes[e].Count - 1]);
                if (lift >= 0 && lifts.Add(lift))
                    liftRows.Add(new BladeRow
                    {
                        Kind = RowKind.Lift, Side = side, Style = SignStyle.None, Target = lift, Owner = e, AngleDeg = angle, Band = -1,
                        Name = c.NamesOn ? c.Lifts[lift].Name : null,
                    });
                // One hop to a lodge: the nearest lodge door within LodgeReachM of the exit's end
                int lodge = NearestLodge(c, c.Shapes[e].Pos[c.Shapes[e].Count - 1]);
                if (lodge >= 0 && lodges.Add(lodge))
                    liftRows.Add(new BladeRow
                    {
                        Kind = RowKind.Lodge, Side = side, Style = SignStyle.None, Target = lodge, Owner = e, AngleDeg = angle, Band = -1,
                        Name = c.NamesOn ? c.Lodges[lodge].Name : null,
                    });
            }
            rows.AddRange(liftRows);
            rows.Sort(Compare);
            c.Merged += Merge(rows);
            return Cap(rows);
        }

        /// <summary>Rows that would print the same blade
        /// (same kind, arrow, symbol and name; names off = no name) become one, the first in order. Returns the rows removed.</summary>
        public static int Merge(List<BladeRow> rows)
        {
            int removed = 0;
            for (int i = 0; i < rows.Count; i++)
                for (int k = rows.Count - 1; k > i; k--)
                {
                    BladeRow a = rows[i], b = rows[k];
                    if (a.Kind == b.Kind && a.Side == b.Side && a.Style == b.Style && string.Equals(a.Name, b.Name, StringComparison.Ordinal) && a.Number == b.Number)
                    {
                        rows.RemoveAt(k);
                        removed++;
                    }
                }
            return removed;
        }

        /// <summary>The nearest lodge whose door lies within LodgeReachM of <paramref name="end"/>; -1 = none (or lodge rows off).</summary>
        private static int NearestLodge(Ctx c, float2 end)
        {
            if (c.Lodges == null)
                return -1;
            int best = -1;
            float bestD = LodgeReachM;
            for (int i = 0; i < c.Lodges.Count; i++)
            {
                float d = math.distance(end, c.Lodges[i].Door);
                if (d <= bestD)
                {
                    bestD = d;
                    best = i;
                }
            }
            return best;
        }

        private static int NearestLift(Ctx c, float2 end)
        {
            if (c.Lifts == null)
                return -1;
            int best = -1;
            float bestD = LiftReachM;
            for (int i = 0; i < c.Lifts.Count; i++)
            {
                SignLift l = c.Lifts[i];
                if (!l.HasBase || !l.Complete)
                    continue;
                float d = math.distance(end, l.Base);
                if (d <= bestD)
                {
                    bestD = d;
                    best = i;
                }
            }
            return best;
        }

        // ---------------------------------------------------------------- placement

        private static float HalfOf(GantryKind k) => k == GantryKind.G24 ? Half24 : Half18;
        private static float PostOf(GantryKind k) => k == GantryKind.G24 ? Post24 : Post18;

        /// <summary>Finds the first clear candidate for a group (one or two gantries side by side) and writes Pos and Yaw. The approach
        /// case slides along the approach's wall (branch side first, then the other wall); a lift top slides along and across the mean
        /// exit direction; trails that start together slide beside the first exit's wall. Then the wide search (PlaceWide), then
        /// both once more with the relaxed clearances, then the clear candidate with the fewest trees (TakeBest).</summary>
        private static bool Place(Ctx c, SignDecision dp, int approach, float approachArc, float2 read, List<GantryPlan> group)
        {
            c.BestTrees = int.MaxValue;
            c.ResetRejects();
            c.Relax = false;
            if (PlaceFirst(c, dp, approach, approachArc, read, group) || PlaceWide(c, dp, approach, approachArc, read, group))
                return true;
            c.Relax = true;
            bool ok = PlaceFirst(c, dp, approach, approachArc, read, group) || PlaceWide(c, dp, approach, approachArc, read, group);
            c.Relax = false;
            if (ok)
            {
                c.Relaxed += group.Count;
                return true;
            }
            return TakeBest(c, group);
        }

        /// <summary>The wide search after PlaceFirst found nothing: with an approach, farther up it (to WideBackM above the fork) on
        /// both walls at WideGapsM; without one (a lift top, trails that start together), every exit's walls from where it leaves down
        /// WideExitM at WideGapsM, still GantryStationClearM from a top.</summary>
        private static bool PlaceWide(Ctx c, SignDecision dp, int approach, float approachArc, float2 read, List<GantryPlan> group)
        {
            if (approach >= 0 && c.Shapes[approach] != null)
            {
                Frame(c, approach, Math.Max(0f, approachArc - GantrySetbackM), out float2 p0, out float2 d0, out float _);
                float pref = BranchSide(c, dp, approach, p0, d0);
                foreach (float gap in WideGapsM)
                    for (int s = 0; s < 2; s++)
                    {
                        float side = s == 0 ? pref : -pref;
                        for (float back = GantrySetbackM + SlideStepM * (SlideSteps + 1); back <= WideBackM; back += SlideStepM)
                        {
                            float at = approachArc - back;
                            if (at < 0f)
                                break;
                            Frame(c, approach, at, out float2 p, out float2 d, out float w);
                            float2 outward = Left(d) * side;
                            if (TryGroup(c, group, p + outward * (0.5f * w + gap), outward, d))
                                return true;
                        }
                    }
                return false;
            }
            float2 mean = math.normalizesafe(read, new float2(0f, 1f));
            float2 lat = Left(mean);
            for (int x = 0; x < dp.Exits.Count; x++)
            {
                int e = dp.Exits[x];
                if (e < 0 || c.Shapes[e] == null)
                    continue;
                foreach (float gap in WideGapsM)
                    for (int s = 0; s < 2; s++)
                    {
                        float side = s == 0 ? 1f : -1f;
                        for (float at = dp.ExitArcs[x]; at <= Math.Min(c.Lens[e], dp.ExitArcs[x] + WideExitM); at += SlideStepM)
                        {
                            Frame(c, e, at, out float2 p, out float2 de, out float w);
                            float2 wall = p + Left(de) * side * (0.5f * w + gap);
                            float2 outward = lat * (math.dot(Left(de) * side, lat) >= 0f ? 1f : -1f);
                            if ((!dp.Top || math.distance(wall, dp.Pos) >= GantryStationClearM) && TryGroup(c, group, wall, outward, mean))
                                return true;
                        }
                    }
            }
            return false;
        }

        /// <summary>No tree-free candidate: the clear one with the fewest trees near (counted in JunctionPlanOut.NearTrees).</summary>
        private static bool TakeBest(Ctx c, List<GantryPlan> group)
        {
            if (c.BestTrees == int.MaxValue || c.BestPos.Count != group.Count)
                return false;
            for (int i = 0; i < group.Count; i++)
            {
                group[i].Pos = c.BestPos[i];
                group[i].Yaw = c.BestYaw;
            }
            c.NearTrees += group.Count;
            return true;
        }

        private static bool PlaceFirst(Ctx c, SignDecision dp, int approach, float approachArc, float2 read, List<GantryPlan> group)
        {
            float total = 0f;
            foreach (GantryPlan g in group)
                total += 2f * HalfOf(g.Kind);
            total += MemberGapM * (group.Count - 1);
            if (approach >= 0 && c.Shapes[approach] != null)
            {
                float baseAt = Math.Max(0f, approachArc - GantrySetbackM);
                float maxAt = Math.Max(0f, approachArc - 4f);
                Frame(c, approach, baseAt, out float2 p0, out float2 d0, out float _);
                float pref = BranchSide(c, dp, approach, p0, d0);
                // At the wall gap on both walls, then 3 m farther out (a lift line or a building at the wall)
                foreach (float gap in WallGapsM)
                    for (int s = 0; s < 2; s++)
                    {
                        float side = s == 0 ? pref : -pref;
                        float lastAt = -1f;
                        for (int k = 0; k <= 2 * SlideSteps; k++)
                        {
                            float at = math.clamp(baseAt + SlideStepM * Seq(k), 0f, maxAt);
                            if (k > 0 && math.abs(at - lastAt) < 0.01f)
                                continue;
                            lastAt = at;
                            Frame(c, approach, at, out float2 p, out float2 d, out float w);
                            float2 outward = Left(d) * side;
                            if (TryGroup(c, group, p + outward * (0.5f * w + gap), outward, d))
                                return true;
                        }
                    }
                return false;
            }
            float2 mean = math.normalizesafe(read, new float2(0f, 1f));
            float2 lat = Left(mean);
            if (dp.Top)
            {
                for (int k = 0; k <= 2 * SlideSteps; k++)
                    for (int j = 0; j <= 8; j++)
                    {
                        float2 anchor = dp.Pos + mean * (GantryAheadM + SlideStepM * Seq(k)) + lat * (SlideStepM * Seq(j));
                        if (TryGroup(c, group, anchor - lat * (0.5f * total), lat, mean))
                            return true;
                    }
                // wide trails cover the open snow below the top: stand at an exit's wall instead (still facing the station side), from
                // its entry down, either wall, the first exit first
                for (int x = 0; x < dp.Exits.Count; x++)
                {
                    int e = dp.Exits[x];
                    if (e < 0 || c.Shapes[e] == null)
                        continue;
                    for (int s = 0; s < 2; s++)
                    {
                        float side = s == 0 ? 1f : -1f;
                        for (int k = 0; k <= 2 * SlideSteps; k++)
                        {
                            float at = math.clamp(dp.ExitArcs[x] + SlideStepM * k, 0f, c.Lens[e]);
                            Frame(c, e, at, out float2 p, out float2 de, out float w);
                            float2 wall = p + Left(de) * side * (0.5f * w + WallGapM);
                            float2 outward = lat * (math.dot(Left(de) * side, lat) >= 0f ? 1f : -1f);
                            if (math.distance(wall, dp.Pos) >= GantryStationClearM && TryGroup(c, group, wall, outward, mean))
                                return true;
                        }
                    }
                }
                return false;
            }
            int f = dp.Exits.Count > 0 ? dp.Exits[0] : -1;
            float wf = 0f;
            if (f >= 0 && c.Shapes[f] != null)
                Frame(c, f, Math.Min(c.Lens[f], dp.ExitArcs[0] + TrailSignRules.SignpostAheadM), out float2 _, out float2 _, out wf);
            for (int s = 0; s < 2; s++)
            {
                float side = s == 0 ? 1f : -1f;
                for (int k = 0; k <= 2 * SlideSteps; k++)
                {
                    float2 anchor = dp.Pos + mean * (TrailSignRules.SignpostAheadM + SlideStepM * Seq(k)) + lat * side * (0.5f * wf + WallGapM);
                    if (TryGroup(c, group, anchor, lat * side, mean))
                        return true;
                }
            }
            return false;
        }

        /// <summary>A paired Gantry24 (two readers from opposite sides): beside the first approach AT the fork, on the side away from the
        /// exits first (the exits stay free), sliding at most JunctionSlideSteps steps either way. False when nothing there is clear.</summary>
        private static bool PlaceAtJunction(Ctx c, SignDecision dp, List<GantryPlan> group)
        {
            c.BestTrees = int.MaxValue;
            c.ResetRejects();
            return PlaceAtJunctionFirst(c, dp, group) || TakeBest(c, group);
        }

        private static bool PlaceAtJunctionFirst(Ctx c, SignDecision dp, List<GantryPlan> group)
        {
            int a = dp.Approach;
            if (a < 0 || c.Shapes[a] == null)
                return false;
            float len = c.Lens[a];
            Frame(c, a, dp.ApproachArc, out float2 p0, out float2 d0, out float _);
            float pref = -BranchSide(c, dp, a, p0, d0);
            for (int s = 0; s < 2; s++)
            {
                float side = s == 0 ? pref : -pref;
                for (int k = 0; k <= 2 * JunctionSlideSteps; k++)
                {
                    float at = math.clamp(dp.ApproachArc + SlideStepM * Seq(k), 0f, len);
                    Frame(c, a, at, out float2 p, out float2 d, out float w);
                    float2 outward = Left(d) * side;
                    if (TryGroup(c, group, p + outward * (0.5f * w + WallGapM), outward, dp.ReadDir))
                        return true;
                }
            }
            return false;
        }

        /// <summary>0, +1, -1, +2, -2, ...</summary>
        private static int Seq(int k) => k == 0 ? 0 : ((k + 1) / 2) * (k % 2 == 1 ? 1 : -1);

        /// <summary>T7's side rule: the side of the approach the first other exit leaves to (+1 = the reader's left).</summary>
        private static float BranchSide(Ctx c, SignDecision dp, int approach, float2 p, float2 d)
        {
            for (int k = 0; k < dp.Exits.Count; k++)
            {
                int e = dp.Exits[k];
                if (e == approach || c.Shapes[e] == null)
                    continue;
                float2 probe = TrailRules.PointAt(c.Shapes[e].Pos, c.Arcs[e], Math.Min(c.Lens[e], dp.ExitArcs[k] + 20f));
                return math.dot(Left(d), probe - p) >= 0f ? 1f : -1f;
            }
            return 1f;
        }

        /// <summary>Lays the group out from <paramref name="edge"/> outward (member 0 nearest) and writes it when every member is clear. Side
        /// by side: the L rows go on the member farther to the reader's left.</summary>
        private static bool TryGroup(Ctx c, List<GantryPlan> group, float2 edge, float2 outward, float2 read)
        {
            float run = 0f;
            var centers = new float2[group.Count];
            for (int i = 0; i < group.Count; i++)
            {
                float h = HalfOf(group[i].Kind);
                centers[i] = edge + outward * (run + h);
                run += 2f * h + MemberGapM;
                if (!Clear(c, centers[i], outward, PostOf(group[i].Kind), h, FootMarginM, GantryLineClearM, GantryStationClearM, -1, false))
                    return false;
            }
            float yaw = TrailSignRules.YawOf(-read);
            // A tree near a member keeps the search going; the best such candidate is the fallback.
            // The score also counts crowns over the blades and trunks in the reader's view corridor.
            int trees = 0;
            if (c.Obstacles != null)
            {
                float2 toReader = -math.normalizesafe(read, new float2(0f, 1f));
                for (int i = 0; i < group.Count; i++)
                {
                    float h = HalfOf(group[i].Kind);
                    trees += c.Obstacles.TreesNear(centers[i], TreeNearM + PostOf(group[i].Kind));
                    trees += CrownWeight * c.Obstacles.CrownsOver(centers[i], outward, new float2(h, GantryHalfDepthM), CrownMarginM);
                    trees += CrownWeight * c.Obstacles.TrunksIn(centers[i] + toReader * (GantryHalfDepthM + 0.5f * ViewDepthM), outward,
                                                                new float2(h, 0.5f * ViewDepthM));
                }
            }
            float2[] order = group.Count == 2 && math.dot(outward, Left(read)) >= 0f ? new[] { centers[1], centers[0] } : centers;
            if (trees > 0)
            {
                c.ByTrees++;
                if (trees < c.BestTrees)
                {
                    c.BestTrees = trees;
                    c.BestPos.Clear();
                    c.BestPos.AddRange(order);
                    c.BestYaw = yaw;
                }
                return false;
            }
            if (group.Count == 2 && math.dot(outward, Left(read)) < 0f)
            {
                // outward points to the reader's right: member 0 is the left one
                group[0].Pos = centers[0];
                group[1].Pos = centers[1];
            }
            else if (group.Count == 2)
            {
                // outward points left: member 1 (farther out) is the left one; group[0] holds the L rows
                group[0].Pos = centers[1];
                group[1].Pos = centers[0];
            }
            else
                group[0].Pos = centers[0];
            foreach (GantryPlan g in group)
                g.Yaw = yaw;
            return true;
        }

        /// <summary>A footprint (center and the two posts on the lateral axis) clear of the trails, lines, stations, the placed signs, the
        /// obstacles (the whole rectangle, the beam between the posts and the posts' depth) and too steep ground. <paramref name="own"/>
        /// = a station index exempt from the station rule (-1 none). The relaxed pass (Ctx.Relax) keeps RelaxedLineClearM,
        /// RelaxedStationClearM and RelaxedObstacleShare of the obstacle clearances. Counts the first cause of each rejection.</summary>
        private static bool Clear(Ctx c, float2 center, float2 lateral, float post, float half, float margin, float lineClear, float stationClear,
            int own, bool board)
        {
            c.Tried++;
            if (c.Relax)
            {
                lineClear = Math.Min(lineClear, RelaxedLineClearM);
                stationClear = Math.Min(stationClear, RelaxedStationClearM);
            }
            float2 a = center + lateral * post, b = center - lateral * post;
            if (!math.all(math.isfinite(center)) || !math.all(math.isfinite(lateral)))
                return false;
            for (int i = 0; i < c.Placed.Count; i++)
                if (math.distance(center, c.Placed[i]) < GantrySpacingM)
                {
                    c.BySpacing++;
                    return false;
                }
            if (c.Stations != null)
                for (int i = 0; i < c.Stations.Count; i++)
                    if (i != own && (math.distance(center, c.Stations[i]) < stationClear || math.distance(a, c.Stations[i]) < stationClear ||
                                     math.distance(b, c.Stations[i]) < stationClear))
                    {
                        c.ByStation++;
                        return false;
                    }
            if (InTrail(c, center, margin) || InTrail(c, a, margin) || InTrail(c, b, margin))
            {
                c.ByTrail++;
                return false;
            }
            if (TrailSignRules.NearLine(center, c.Lines, lineClear) || TrailSignRules.NearLine(a, c.Lines, lineClear) ||
                TrailSignRules.NearLine(b, c.Lines, lineClear))
            {
                c.ByLine++;
                return false;
            }
            if (c.Obstacles != null)
            {
                float k = c.Relax ? RelaxedObstacleShare : 1f;
                var clear = board ? new ObstacleClear(BoardBuildingClearM * k, BoardPropClearM * k, BoardTrunkClearM * k, BoardNetClearM * k)
                                  : new ObstacleClear(GantryBuildingClearM * k, GantryPropClearM * k, GantryTrunkClearM * k, GantryNetClearM * k);
                if (c.Obstacles.BlockedRect(center, lateral, new float2(half, board ? BoardHalfDepthM : GantryHalfDepthM), clear))
                {
                    c.ByObstacle++;
                    return false;
                }
            }
            if (c.Height != null)
            {
                float ha = c.Height(a), hb = c.Height(b);
                if (!(math.abs(ha - hb) <= MaxFallM))
                {
                    c.BySlope++;
                    return false;
                }
            }
            return true;
        }

        private static bool InTrail(Ctx c, float2 p, float margin)
        {
            if (!math.all(math.isfinite(p)))
                return true;
            for (int i = 0; i < c.Shapes.Length; i++)
            {
                if (c.Shapes[i] == null)
                    continue;
                float4 bx = c.Boxes[i];
                if (p.x < bx.x - margin || p.y < bx.y - margin || p.x > bx.z + margin || p.y > bx.w + margin)
                    continue;
                if (TrailRules.Hits(c.Shapes[i], p, margin, out float _))
                    return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- boards

        private static void PlanBoard(Ctx c, int l, JunctionPlanOut into)
        {
            SignLift lift = c.Lifts[l];
            if (!lift.HasBase || !lift.Complete || !(math.lengthsq(lift.Axis) > 0.5f))
                return;
            float2 axis = math.normalize(lift.Axis);
            int own = -1;
            if (c.Stations != null)
                for (int i = 0; i < c.Stations.Count; i++)
                    if (math.distance(c.Stations[i], lift.Base) < 0.5f)
                    {
                        own = i;
                        break;
                    }
            // Farther sideways too (BoardSideSteps) when the station's own walls or props block the first spots; then once more
            // with the relaxed clearances
            for (int pass = 0; pass < 2; pass++)
            {
                c.Relax = pass == 1;
                foreach (float lat in BoardSideSteps)
                    for (int s = 0; s < 2; s++)
                    {
                        float side = s == 0 ? 1f : -1f;   // the reader's left of the line first (the corral lies on the right)
                        foreach (float back in BoardBackM)
                        {
                            float2 p = lift.Base - axis * back + Left(axis) * side * lat;
                            if (math.distance(p, lift.Base) < BoardOwnClearM)
                                continue;
                            if (!Clear(c, p, Left(axis), BoardPost, BoardHalf, BoardFootMarginM, BoardLineClearM, BoardStationClearM, own, true))
                                continue;
                            into.Boards.Add(new BoardPlan { Lift = l, Pos = p, Yaw = TrailSignRules.YawOf(-axis), Names = c.NamesOn });
                            c.Placed.Add(p);
                            if (c.Relax)
                                c.Relaxed++;
                            c.Relax = false;
                            return;
                        }
                    }
            }
            c.Relax = false;
            into.BoardNoSpot++;
        }

        // ---------------------------------------------------------------- parts and keys

        /// <summary>The lateral axis of a facing (local +X in world plan): the reader's left.</summary>
        public static float2 LateralOf(float yaw) => new float2(math.cos(yaw), -math.sin(yaw));

        /// <summary>The two post feet of a gantry (for the ground height: the system stands it at their mean).</summary>
        public static void Posts(GantryPlan g, out float2 a, out float2 b)
        {
            float2 lat = LateralOf(g.Yaw) * PostOf(g.Kind);
            a = g.Pos + lat;
            b = g.Pos - lat;
        }

        /// <summary>Every prop of a gantry: the frame, then per face each blade and its plate. <paramref name="groundY"/> = the gantry's
        /// origin height. <paramref name="into"/> is appended to.</summary>
        public static void Parts(GantryPlan g, float groundY, List<SignPart> into) => Parts(g, groundY, into, null);

        /// <summary>Parts, and a closed sash (Sash16 / Sash20, SashZ in front of the blade) over every trail blade whose row
        /// <paramref name="closed"/> says is closed (null = none; the stub blades take none).</summary>
        public static void Parts(GantryPlan g, float groundY, List<SignPart> into, Func<BladeRow, bool> closed)
        {
            quaternion rot = quaternion.RotateY(g.Yaw);
            var origin = new float3(g.Pos.x, groundY, g.Pos.y);
            into.Add(new SignPart { Prefab = g.Kind == GantryKind.G24 ? Gantry24 : Gantry18, Variation = -1, Pos = origin, Rot = rot, Role = SignPartRole.Gantry, Row = -1 });
            Face(g, g.Front, false, origin, rot, into, closed);
            Face(g, g.Back, true, origin, rot, into, closed);
        }

        private static void Face(GantryPlan g, List<BladeRow> rows, bool back, float3 origin, quaternion rot, List<SignPart> into, Func<BladeRow, bool> closed)
        {
            float z = g.Kind == GantryKind.G24 ? (back ? -BackRowZ : BackRowZ) : 0f;
            quaternion bladeRot = back ? math.mul(rot, quaternion.RotateY(math.PI)) : rot;
            for (int k = 0; k < rows.Count && k < StackMax; k++)
            {
                BladeRow r = rows[k];
                float3 at = origin + math.mul(rot, new float3(0f, HangY - k * PitchM, z));
                into.Add(new SignPart
                {
                    Prefab = BladePrefab(g.Width, r.Kind, r.Side), Variation = (int)r.Kind, Variations = Math.Max(2, g.BladeRows), Pos = at, Rot = bladeRot,
                    Role = SignPartRole.Blade, Row = k, Back = back,
                });
                if (closed != null && r.Kind == RowKind.Trail && g.Width != 9 && closed(r))
                    into.Add(new SignPart
                    {
                        Prefab = g.Width == 20 ? Sash20 : Sash16, Variation = -1, Pos = at + math.mul(bladeRot, new float3(0f, 0f, SashZ)), Rot = bladeRot,
                        Role = SignPartRole.Sash, Row = k, Back = back,
                    });
                string plate = PlateOf(r.Kind, r.Style, out int v, out int vs);
                if (plate == null)
                    continue;
                float x = PlateX(g.Width, r.Side, plate == PlateDouble);
                into.Add(new SignPart
                {
                    Prefab = plate, Variation = v, Variations = vs, Pos = at + math.mul(bladeRot, new float3(x, FaceY, FaceZ)), Rot = bladeRot,
                    Role = SignPartRole.Plate, Row = k, Back = back,
                });
            }
        }

        /// <summary>The board prop of a board plan.</summary>
        public static SignPart BoardPart(BoardPlan b, float groundY) => new SignPart
        {
            Prefab = b.Names ? Board : BoardPlain, Variation = -1, Pos = new float3(b.Pos.x, groundY, b.Pos.y), Rot = quaternion.RotateY(b.Yaw),
            Role = SignPartRole.Board, Row = -1,
        };

        /// <summary>The lamp prop of a board plan in its state.</summary>
        public static SignPart LampPart(BoardPlan b, float groundY, bool open)
        {
            quaternion rot = quaternion.RotateY(b.Yaw);
            float3 local = b.Names ? LampOnBoard : LampOnPlain;
            return new SignPart
            {
                Prefab = open ? LampOpen : LampClosed, Variation = -1, Pos = new float3(b.Pos.x, groundY, b.Pos.y) + math.mul(rot, local), Rot = rot,
                Role = SignPartRole.Lamp, Row = -1,
            };
        }

        /// <summary>A gantry's identity (the system re-stands it only when this changed): kind, width, position at 1 cm, facing, each row's
        /// look and target, and the names when on.</summary>
        public static ulong Key(GantryPlan g)
        {
            ulong h = 14695981039346656037UL;
            void U(uint v)
            {
                for (int b = 0; b < 4; b++)
                {
                    h ^= (v >> (8 * b)) & 0xFFu;
                    h *= 1099511628211UL;
                }
            }
            void S(string s)
            {
                if (s == null)
                {
                    U(0xFFFFFFFFu);
                    return;
                }
                foreach (char ch in s)
                    U(ch);
                U((uint)s.Length);
            }
            U((uint)g.Kind);
            U((uint)g.Width);
            if (g.BladeRows != 2)
                U((uint)g.BladeRows | 0x100u);   // A gantry with two blade rows keeps its key
            U((uint)(int)math.round(g.Pos.x * 100f));
            U((uint)(int)math.round(g.Pos.y * 100f));
            U((uint)(int)math.round(g.Yaw * 1000f));
            foreach (List<BladeRow> face in new[] { g.Front, g.Back })
            {
                U((uint)face.Count);
                foreach (BladeRow r in face)
                {
                    U((uint)r.Kind | ((uint)r.Side << 4) | ((uint)r.Style << 8));
                    U((uint)r.Target);
                    S(r.Name);
                    U((uint)r.Number);
                }
            }
            return h == 0 ? 1 : h;
        }

        /// <summary>A board's identity (the lamp is not part of it).</summary>
        public static ulong Key(BoardPlan b, string name)
        {
            ulong h = 1469598103934665603UL ^ (ulong)(b.Names ? 0x5A5A : 0);
            h = (h ^ (uint)(int)math.round(b.Pos.x * 100f)) * 1099511628211UL;
            h = (h ^ (uint)(int)math.round(b.Pos.y * 100f)) * 1099511628211UL;
            h = (h ^ (uint)(int)math.round(b.Yaw * 1000f)) * 1099511628211UL;
            if (b.Names && name != null)
                foreach (char ch in name)
                    h = (h ^ ch) * 1099511628211UL;
            return h == 0 ? 1 : h;
        }

        /// <summary>The T7 spots a gantry or a board replaces: the signpost of each decision with a gantry, and every pole or marker within
        /// SignClearM of a gantry or a board. Returns the spots removed.</summary>
        public static int DropReplaced(List<SignSpot> spots, JunctionPlanOut plan)
        {
            if (plan.Gantries.Count == 0 && plan.Boards.Count == 0)
                return 0;
            float r2 = SignClearM * SignClearM;
            return spots.RemoveAll(s =>
            {
                if (s.Kind == SignKind.Signpost && s.Decision > 0 && plan.Signed.Contains(s.Decision))
                    return true;
                if (s.Kind != SignKind.Pole && s.Kind != SignKind.Difficulty)
                    return false;
                foreach (GantryPlan g in plan.Gantries)
                    if (math.distancesq(s.Pos, g.Pos) < r2)
                        return true;
                foreach (BoardPlan b in plan.Boards)
                    if (math.distancesq(s.Pos, b.Pos) < r2)
                        return true;
                return false;
            });
        }

        // ---------------------------------------------------------------- helpers

        private static void Frame(Ctx c, int t, float at, out float2 p, out float2 dir, out float width)
        {
            TrailShape s = c.Shapes[t];
            float[] arc = c.Arcs[t];
            int k = TrailRules.SegmentAt(arc, at);
            float seg = arc[k + 1] - arc[k];
            float f = seg > 1e-6f ? math.saturate((at - arc[k]) / seg) : 0f;
            p = math.lerp(s.Pos[k], s.Pos[k + 1], f);
            dir = math.normalizesafe(s.Pos[k + 1] - s.Pos[k], new float2(0f, 1f));
            width = math.lerp(s.Width[k], s.Width[k + 1], f);
        }

        private static float2 Left(float2 d) => new float2(-d.y, d.x);

        private static float4 BoxOf(TrailShape s)
        {
            float2 lo = s.Pos[0], hi = s.Pos[0];
            float half = 0f;
            for (int k = 0; k < s.Count; k++)
            {
                lo = math.min(lo, s.Pos[k]);
                hi = math.max(hi, s.Pos[k]);
                half = math.max(half, 0.5f * s.Width[k]);
            }
            return new float4(lo - half - 1f, hi + half + 1f);
        }
    }
}
