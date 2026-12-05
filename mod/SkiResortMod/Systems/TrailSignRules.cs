// Pure rules of the trail signs (1.1, PLAN-1.1 T7; critique W5, forum #29, V2-IDEAS A34 / A59, OPP #4). The signs are DERIVED from the
// trails every time they are built (a load, a trail change, a grading change): nothing about a sign is saved (W8). A trail with
// SkiTrail.m_Flags FlagSignsOff gets none of its own signs; there is no per-sign removal (W5: that needs a persisted list; the layout keeps
// SkiTrailPoint bit 3 "no sign here" reserved for it).
// What stands where (all positions in plan; the system puts them on the terrain):
//   * SIGNPOST (vanilla ParkSignpost01) at each decision point: where two or more trails leave one spot downhill (a branch leaving a trail's
//     spine, two trails starting at one spot, a chain whose end is also a branch). With an approach trail (the trail the skier is on) it
//     stands SignpostSetbackM uphill of the fork beside the approach's wall, on the branch's side, facing uphill; without one (trails that
//     start together, a lift top) SignpostAheadM down the mean exit direction, beside the first exit's wall. Owner: the approach, else the
//     first exit.
//   * DIFFICULTY marker (our small sign set, by the grading in use, A13): DifficultyInM down each trail from its top (a start on nothing
//     but a lift or open snow), from each decision point it leaves (the branch, and the trail that goes on), then every DifficultyEveryM
//     along a long trail. On the skier's right wall. A trail whose band is unknown (not rated yet) gets none until it is rated.
//   * BOARD (vanilla ParkInfosign01) at each trail bottom: an end that runs into no other trail (two trails ending at one spot share one
//     board), BottomBackM up from the end on the right wall, facing uphill.
//   * EDGE POLES (our small sign set) along both walls of groomed trails and cat tracks every PoleSpacingM, PoleOffsetM outside the wall:
//     not within EndClearM of either end, not within PoleClearM of another sign, not inside another trail, not at a lift station. North
//     American grading: the orange pole; European: the pole in the trail's class color.
//   * Natural trails get signposts, difficulty markers and boards but no poles. Bowls get no signs (their outline is a brushed mask, not a
//     corridor with walls). Nothing stands within StationClearM of a lift station.
// Decision points (wave 4, 2026-12-04 slot: converted Corwen planned 313 spots and 0 signposts): FindJunctions finds only ends within
// TrailEditRules.HoldM (1 m) of another trail, the drawn and snapped case. Converted trails (and unsnapped strokes) meet loosely: an end
// lies inside the other trail's corridor, not on its spine, so they had no junction at all. Two more sources now, each the skiers' own rule:
//   * LOOSE junctions: an end within half the other trail's width + LooseJoinM of its spine (the run graph's "Run" exit,
//     where a skier really goes on): a start near the other's start = a shared start, near its middle = a branch (Split), near its end =
//     a chain; an end near the other's start = a chain, near its middle = a merge (no board: the skier goes on). Ends already in an
//     exact junction are left to it.
//   * LIFT TOPS: every trail a skier can start from a lift top (the nearest spine point within TopReachM, at least TopMinRunM left
//     below it: SkiCarrierSystem.CandidatesAt) is an exit of one decision point at the top. Two or more: a
//     signpost SignpostAheadM from the top station toward the exits, facing the station (the unloading skier reads it).
// Lift lines (T324; wave-5 slot: a signpost stood by a gondola line and a tower): with the lift-line chords given, a signpost or a board
// within SignLineClearM of a line moves in LiftNudgeM steps (along its trail, then sideways; never into a trail or onto a station) or
// goes; a marker or a pole within PoleTowerClearM of a chord end (a tower) goes. Decision points go out in SignPlanOut.Decisions for the
// junction gantries (JunctionSignRules), and each signpost carries its decision (SignSpot.Decision) so a gantry can replace it.
// Obstacles (T336, import slot 2026-12-04: gantries against snow guns and a lodge wall, two decision points with no sign at all): with the
// obstacles given (SignObstacles: building footprints, props, tree trunks from the static search tree), a signpost or a board in one
// searches a clear spot the same way, and the search is wider (Relocate): a signpost walks its approach +-40 m on both walls before the
// nudges and rings; a marker or a pole in a footprint goes. Settle is the system's re-plan debounce (one plan after the load's ratings
// settle, not eight).
// Determinism: trails in list order, junctions in TrailEditRules.FindJunctions order, then loose junctions in (trail, end, other trail)
// order, then lift tops in list order; the same input gives the same spots.
// Pure: System, System.Collections.Generic, Unity.Mathematics. Linked into tests/TrailBatch (TB-S*).

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>What a sign spot is (never saved).</summary>
    public enum SignKind : byte
    {
        Signpost = 1,
        Board = 2,
        Difficulty = 3,
        Pole = 4,
    }

    /// <summary>The look of a difficulty marker or an edge pole (never saved). None for a signpost or a board.</summary>
    public enum SignStyle : byte
    {
        None = 0,
        NaGreen = 1,     // green circle
        NaBlue = 2,      // blue square
        NaBlack = 3,     // black diamond
        NaDouble = 4,    // double black diamond
        EuGreen = 5,
        EuBlue = 6,
        EuRed = 7,
        EuBlack = 8,
        EuRoute = 9,     // ski route (yellow-orange)
        NaPole = 10,     // the North American orange edge pole
    }

    /// <summary>One trail as the sign rules read it.</summary>
    public struct SignTrail
    {
        public TrailShape Shape;
        public byte Kind;
        public int Flags;
        /// <summary>SlopeBand as int (0 flat .. 4 double black), -1 = not rated yet.</summary>
        public int Band;
        /// <summary>The rating grade in percent (the European green / blue split).</summary>
        public float GradePct;
    }

    /// <summary>One sign to stand: kind, look, plan position, facing (yaw in radians about +Y, 0 = facing +Z) and the owner trail index.
    /// Decision: a signpost's decision point, 1-based into SignPlanOut.Decisions (0 = none; T324 drops the signpost where a gantry
    /// stands). Not part of Key.</summary>
    public struct SignSpot
    {
        public SignKind Kind;
        public SignStyle Style;
        public float2 Pos;
        public float Yaw;
        public int Trail;
        public int Decision;
    }

    /// <summary>One decision point as the plan found it (never saved; T324 hangs a junction gantry there). Exits in plan order.</summary>
    public sealed class SignDecision
    {
        /// <summary>The cluster point (a lift top: the station).</summary>
        public float2 Pos;
        public bool Top;
        /// <summary>The trail the reader arrives on and the arc where it arrives; -1 = none (a lift top, trails that start together).</summary>
        public int Approach = -1;
        public float ApproachArc;
        /// <summary>A second approach from the other side (its heading more than 90 degrees off the first): the back face's reader. -1 = none.</summary>
        public int Approach2 = -1;
        public float Approach2Arc;
        /// <summary>The reader's heading at the decision: the approach's direction at the fork, else the mean exit direction.</summary>
        public float2 ReadDir;
        /// <summary>T7's owner of the signpost (the approach, else the first exit, a lift top: the first exit with signs on).</summary>
        public int Owner;
        public readonly List<int> Exits = new List<int>();
        public readonly List<float> ExitArcs = new List<float>();
    }

    /// <summary>What Plan reports beside the spots (null = not wanted).</summary>
    public sealed class SignPlanOut
    {
        public readonly List<SignDecision> Decisions = new List<SignDecision>();
        /// <summary>Signposts and boards moved off a lift line, and signs dropped there (no clear spot nearby).</summary>
        public int MovedForLifts, DroppedForLifts;
        /// <summary>T336: signposts and boards moved off a building, a prop or a tree trunk; signs dropped there.</summary>
        public int MovedForObstacles, DroppedForObstacles;

        public void Clear()
        {
            Decisions.Clear();
            MovedForLifts = DroppedForLifts = MovedForObstacles = DroppedForObstacles = 0;
        }
    }

    /// <summary>T336: what an obstacle is. Buildings and props block a sign by their footprint plus a margin; a tree blocks only by its
    /// trunk (a sign may stand under branches), and the gantry search prefers spots with no tree near.</summary>
    public enum ObstacleKind : byte { Building = 0, Prop = 1, Tree = 2 }

    /// <summary>T336: one thing a sign must not stand in (never saved; the system reads it from the static object search tree before each
    /// plan). A building or a prop: an oriented rectangle in plan (Center, unit Axis = its local x, Half extents). A tree: its trunk point
    /// (Half zero).</summary>
    public struct SignObstacle
    {
        public float2 Center;
        public float2 Axis;
        public float2 Half;
        public ObstacleKind Kind;

        /// <summary>Plan distance from <paramref name="p"/> to the footprint (0 inside).</summary>
        public float Distance(float2 p)
        {
            float2 d = p - Center;
            float2 ax = math.lengthsq(Axis) > 1e-6f ? Axis : new float2(1f, 0f);
            float2 local = new float2(math.dot(d, ax), math.dot(d, new float2(-ax.y, ax.x)));
            return math.length(math.max(math.abs(local) - Half, 0f));
        }

        /// <summary>The plan box the footprint covers: min x, min y, max x, max y.</summary>
        public float4 Box()
        {
            float2 ax = math.lengthsq(Axis) > 1e-6f ? math.abs(Axis) : new float2(1f, 0f);
            float2 ext = new float2(ax.x * Half.x + ax.y * Half.y, ax.y * Half.x + ax.x * Half.y);
            return new float4(Center - ext, Center + ext);
        }
    }

    /// <summary>T336: the obstacles near the signs, in a CellM grid for the point queries of the plan (thousands of trees in a forest).</summary>
    public sealed class SignObstacles
    {
        public const float CellM = 16f;
        public readonly List<SignObstacle> Items = new List<SignObstacle>();
        private readonly Dictionary<long, List<int>> m_Cells = new Dictionary<long, List<int>>();
        public int Buildings, Props, Trees;

        public void Clear()
        {
            Items.Clear();
            m_Cells.Clear();
            Buildings = Props = Trees = 0;
        }

        private static long KeyOf(int x, int y) => ((long)x << 32) ^ (uint)y;

        public void Add(SignObstacle o)
        {
            if (!math.all(math.isfinite(o.Center)) || !math.all(math.isfinite(o.Half)))
                return;
            int index = Items.Count;
            Items.Add(o);
            if (o.Kind == ObstacleKind.Building)
                Buildings++;
            else if (o.Kind == ObstacleKind.Prop)
                Props++;
            else
                Trees++;
            float4 b = o.Box();
            int x0 = (int)math.floor(b.x / CellM), y0 = (int)math.floor(b.y / CellM), x1 = (int)math.floor(b.z / CellM), y1 = (int)math.floor(b.w / CellM);
            if ((long)(x1 - x0 + 1) * (y1 - y0 + 1) > 4096)
                return;   // a guard: a footprint over 1 km across is no sign's obstacle
            for (int x = x0; x <= x1; x++)
                for (int y = y0; y <= y1; y++)
                {
                    long k = KeyOf(x, y);
                    if (!m_Cells.TryGetValue(k, out List<int> list))
                        m_Cells[k] = list = new List<int>();
                    list.Add(index);
                }
        }

        /// <summary>A building closer than <paramref name="building"/>, a prop closer than <paramref name="prop"/> or a tree trunk closer
        /// than <paramref name="trunk"/> (each from the footprint's edge).</summary>
        public bool Blocked(float2 p, float building, float prop, float trunk)
        {
            float r = math.max(building, math.max(prop, trunk));
            int x0 = (int)math.floor((p.x - r) / CellM), y0 = (int)math.floor((p.y - r) / CellM);
            int x1 = (int)math.floor((p.x + r) / CellM), y1 = (int)math.floor((p.y + r) / CellM);
            for (int x = x0; x <= x1; x++)
                for (int y = y0; y <= y1; y++)
                {
                    if (!m_Cells.TryGetValue(KeyOf(x, y), out List<int> list))
                        continue;
                    foreach (int i in list)
                    {
                        SignObstacle o = Items[i];
                        float clear = o.Kind == ObstacleKind.Building ? building : o.Kind == ObstacleKind.Prop ? prop : trunk;
                        if (o.Distance(p) < clear)
                            return true;
                    }
                }
            return false;
        }

        /// <summary>The trees within <paramref name="r"/> of <paramref name="p"/> (a tree lies in one cell: counted once).</summary>
        public int TreesNear(float2 p, float r)
        {
            int n = 0;
            float r2 = r * r;
            int x0 = (int)math.floor((p.x - r) / CellM), y0 = (int)math.floor((p.y - r) / CellM);
            int x1 = (int)math.floor((p.x + r) / CellM), y1 = (int)math.floor((p.y + r) / CellM);
            for (int x = x0; x <= x1; x++)
                for (int y = y0; y <= y1; y++)
                {
                    if (!m_Cells.TryGetValue(KeyOf(x, y), out List<int> list))
                        continue;
                    foreach (int i in list)
                        if (Items[i].Kind == ObstacleKind.Tree && math.distancesq(Items[i].Center, p) < r2)
                            n++;
                }
            return n;
        }
    }

    /// <summary>T336: the re-plan debounce state (TrailSignRules.Settle).</summary>
    public struct PlanSettle
    {
        /// <summary>The input hash of the last plan started, the hash seen at the last check, checks it stayed the same, checks since the
        /// first change not planned yet.</summary>
        public ulong Planned, Seen;
        public int Stable, Waited;
    }

    public static class TrailSignRules
    {
        public const float ClusterM = 20f;            // junction points closer than this are one decision point / one bottom
        public const float MinContinueM = 30f;        // a trail goes on past a branch when this much of it is left
        public const float SignpostSetbackM = 8f;     // a signpost stands this far uphill of the fork, on the approach
        public const float SignpostAheadM = 18f;      // without an approach: this far down the exits (below a lift top)
        public const float WallOffsetM = 1.5f;        // signs stand this far outside the wall
        public const float DifficultyInM = 15f;       // a difficulty marker this far into a trail from its top or a fork
        public const float DifficultyEveryM = 400f;   // and again every this much along a long trail
        public const float DifficultyGapM = 120f;     // never two markers of one trail closer than this along it
        public const float BottomBackM = 10f;         // the bottom board this far up from the end
        public const float PoleSpacingM = 50f;        // edge poles along each wall
        public const float PoleOffsetM = 1f;          // outside the wall
        public const float PoleClearM = 12f;          // no pole this close to another sign
        public const float EndClearM = 10f;           // no pole this close to a trail end
        public const float StationClearM = 14f;       // nothing this close to a lift station (TrailRibbonSystem's footprint radius)
        public const float LooseJoinM = 12f;          // = SkiRunGraphRules.JoinMarginM (a run end joins a spine within half its width + this)
        public const float TopReachM = 150f;          // = SkiCarrierRules.GlideMaxM (a skier at a lift top starts a spine this close)
        public const float TopMinRunM = 60f;          // = SkiCarrierRules.MinRunM (with at least this much of it below the entry)
        public const float SignLineClearM = 6f;       // T324 (wave-5 slot: a signpost by a gondola line and tower): a signpost or a board
                                                      // stands this far (plan) from every lift line, else it moves (LiftNudgeM steps) or goes
        public const float LiftNudgeM = 4f;
        public const int ApproachSearchSteps = 10;    // T336: a blocked signpost searches its approach +-ApproachSearchSteps x LiftNudgeM, both walls
        public const float ObstacleClearM = 1.5f;     // T336: a signpost or a board from a building or a prop footprint
        public const float TrunkClearM = 1f;          // T336: from a tree trunk
        public const float SmallClearM = 0.5f;        // T336: a marker or a pole from a building or a prop footprint (it is dropped)
        public const float ObstacleReachM = 60f;      // T336: the system reads obstacles this far around trail ends and lift stations
        public const int SettleChecks = 2;            // T336: re-plan once the input hash held for this many checks (the load churn)
        public const int MaxWaitChecks = 16;          // ... or this many checks after the first change (a long edit still gets signs)
        public const float PoleTowerClearM = 4f;      // a marker or a pole never stands this close to a lift tower or a line end
        public const int MaxSpotsPerTrail = 600;      // a guard: 600 spots = 14 km of poled trail
        public const int MaxSpots = 20000;            // a guard for the whole city

        // ---- the prefabs (vanilla first; our small set only where no vanilla prop reads as a piste sign: T7 report, call 3)
        public const string SignpostPrefab = "ParkSignpost01";     // vanilla: a post with direction arms
        public const string BoardPrefab = "ParkInfosign01";        // vanilla: an information board
        public const string MarkerCircle = "SkiTrailSignCircle";   // ours (meshes letter B, imported 2026-12-04): NA green circle plate on a post
        public const string MarkerSquare = "SkiTrailSignSquare";   // NA blue square
        public const string MarkerDiamond = "SkiTrailSignDiamond"; // NA black diamond
        public const string MarkerDouble = "SkiTrailSignDouble";   // NA double black diamond
        public const string MarkerDisc = "SkiTrailSignDisc";       // EU disc, color variations in EuDiscColors order
        public const string PolePrefab = "SkiTrailPole";           // edge pole, color variations in PoleColors order

        /// <summary>The color variation order of SkiTrailSignDisc (its ColorProperties rows).</summary>
        public static readonly SignStyle[] EuDiscColors = { SignStyle.EuGreen, SignStyle.EuBlue, SignStyle.EuRed, SignStyle.EuBlack, SignStyle.EuRoute };

        /// <summary>The color variation order of SkiTrailPole (its ColorProperties rows): NA orange first.</summary>
        public static readonly SignStyle[] PoleColors =
            { SignStyle.NaPole, SignStyle.EuGreen, SignStyle.EuBlue, SignStyle.EuRed, SignStyle.EuBlack, SignStyle.EuRoute };

        /// <summary>The prefab name of a spot and the color variation it must show (-1 = the prefab has one look). Null for a style that
        /// has no prefab.</summary>
        public static string PrefabOf(SignKind kind, SignStyle style, out int variation, out int variations)
        {
            variation = -1;
            variations = 0;
            switch (kind)
            {
                case SignKind.Signpost: return SignpostPrefab;
                case SignKind.Board: return BoardPrefab;
                case SignKind.Difficulty:
                    switch (style)
                    {
                        case SignStyle.NaGreen: return MarkerCircle;
                        case SignStyle.NaBlue: return MarkerSquare;
                        case SignStyle.NaBlack: return MarkerDiamond;
                        case SignStyle.NaDouble: return MarkerDouble;
                    }
                    variation = Array.IndexOf(EuDiscColors, style);
                    variations = EuDiscColors.Length;
                    return variation >= 0 ? MarkerDisc : null;
                case SignKind.Pole:
                    variation = Array.IndexOf(PoleColors, style);
                    variations = PoleColors.Length;
                    return variation >= 0 ? PolePrefab : null;
            }
            return null;
        }

        /// <summary>Every prefab name the signs can use (the system resolves them once per load).</summary>
        public static readonly string[] AllPrefabs =
            { SignpostPrefab, BoardPrefab, MarkerCircle, MarkerSquare, MarkerDiamond, MarkerDouble, MarkerDisc, PolePrefab };

        /// <summary>Do signs stand on this trail kind at all (corridors: groomed, natural, cat track)?</summary>
        public static bool Signed(byte kind) =>
            kind == TrailRules.TrailGroomed || kind == TrailRules.TrailNatural || kind == TrailRules.TrailCatTrack;

        /// <summary>Edge poles stand on groomed trails and cat tracks.</summary>
        public static bool Poled(byte kind) => kind == TrailRules.TrailGroomed || kind == TrailRules.TrailCatTrack;

        /// <summary>The difficulty marker of a band in a grading scheme. Flat reads as the easiest class. None for an unknown band.</summary>
        public static SignStyle DifficultyStyle(GradeScheme scheme, int band, float gradePct)
        {
            if (band < 0 || band > 4)
                return SignStyle.None;
            if (scheme == GradeScheme.European)
            {
                switch (DisplayUnits.EuClassOf(band, gradePct))
                {
                    case EuClass.Blue: return SignStyle.EuBlue;
                    case EuClass.Red: return SignStyle.EuRed;
                    case EuClass.Black: return SignStyle.EuBlack;
                    case EuClass.Route: return SignStyle.EuRoute;
                    default: return SignStyle.EuGreen;   // Flat and Green
                }
            }
            switch (band)
            {
                case 2: return SignStyle.NaBlue;
                case 3: return SignStyle.NaBlack;
                case 4: return SignStyle.NaDouble;
                default: return SignStyle.NaGreen;       // Flat and Green
            }
        }

        /// <summary>The edge pole of a trail: North American orange, European the class color (green for an unknown band).</summary>
        public static SignStyle PoleStyle(GradeScheme scheme, int band, float gradePct)
        {
            if (scheme != GradeScheme.European)
                return SignStyle.NaPole;
            SignStyle s = DifficultyStyle(scheme, band, gradePct);
            return s == SignStyle.None ? SignStyle.EuGreen : s;
        }

        /// <summary>Yaw (radians about +Y) that turns +Z to face <paramref name="dir"/> (plan).</summary>
        public static float YawOf(float2 dir) => math.lengthsq(dir) > 1e-12f ? math.atan2(dir.x, dir.y) : 0f;

        /// <summary>Every sign spot of the trails, without lift-top decision points (the tests' exact fixtures).</summary>
        public static void Plan(IReadOnlyList<SignTrail> trails, IReadOnlyList<float2> stations, GradeScheme scheme, List<SignSpot> into) =>
            Plan(trails, stations, null, scheme, into);

        /// <summary>Every sign spot of the trails (file header). <paramref name="into"/> is cleared first. <paramref name="stations"/> =
        /// lift station plan positions (null = none); <paramref name="tops"/> = the lift top stations among them (null = none), each a
        /// decision point when two or more trails start from it.</summary>
        public static void Plan(IReadOnlyList<SignTrail> trails, IReadOnlyList<float2> stations, IReadOnlyList<float2> tops, GradeScheme scheme,
            List<SignSpot> into) =>
            Plan(trails, stations, tops, null, scheme, into, null);

        /// <summary>Plan with the lift lines (T324): <paramref name="lines"/> = plan chords (xz of A, xz of B) of every lift-line section
        /// (null = none). A signpost or a board closer than SignLineClearM to a line moves (LiftNudgeM steps along and across its facing,
        /// never into a trail or onto a station) or goes; a marker or a pole within PoleTowerClearM of a chord end (a tower) goes.
        /// <paramref name="report"/> (null = not wanted) gets the decision points and the lift counts.</summary>
        public static void Plan(IReadOnlyList<SignTrail> trails, IReadOnlyList<float2> stations, IReadOnlyList<float2> tops,
            IReadOnlyList<float4> lines, GradeScheme scheme, List<SignSpot> into, SignPlanOut report) =>
            Plan(trails, stations, tops, lines, scheme, into, report, null);

        /// <summary>T336: the re-plan debounce. Call once per input check with the current input hash; true = plan now (Planned is then that
        /// hash). A change plans once the hash held SettleChecks checks (the ratings that arrive one by one after a load make one plan, not
        /// eight), or MaxWaitChecks checks after the first change at the latest.</summary>
        public static bool Settle(ref PlanSettle s, ulong hash)
        {
            if (hash == s.Planned)
            {
                s.Seen = hash;
                s.Stable = s.Waited = 0;
                return false;
            }
            if (hash != s.Seen)
            {
                s.Seen = hash;
                s.Stable = 0;
            }
            else
                s.Stable++;
            s.Waited++;
            if (s.Stable < SettleChecks && s.Waited < MaxWaitChecks)
                return false;
            s.Planned = hash;
            s.Stable = s.Waited = 0;
            return true;
        }

        /// <summary>Plan with the obstacles (T336, null = none): a signpost or a board within ObstacleClearM of a building or a prop footprint,
        /// or TrunkClearM of a tree trunk, searches a clear spot like a lift line (Relocate); a marker or a pole in a footprint goes.</summary>
        public static void Plan(IReadOnlyList<SignTrail> trails, IReadOnlyList<float2> stations, IReadOnlyList<float2> tops,
            IReadOnlyList<float4> lines, GradeScheme scheme, List<SignSpot> into, SignPlanOut report, SignObstacles obstacles)
        {
            into.Clear();
            report?.Clear();
            int n = trails == null ? 0 : trails.Count;
            if (n == 0)
                return;
            var shapes = new TrailShape[n];
            var arcs = new float[n][];
            var lens = new float[n];
            var on = new bool[n];
            for (int i = 0; i < n; i++)
            {
                TrailShape s = trails[i].Shape;
                if (s == null || s.Count < 2 || !Signed(trails[i].Kind))
                    continue;
                shapes[i] = s;
                arcs[i] = TrailRules.Arc(s.Pos);
                lens[i] = arcs[i][s.Count - 1];
                on[i] = (trails[i].Flags & TrailRules.FlagSignsOff) == 0;
            }
            var js = new List<TrailJunction>();
            TrailEditRules.FindJunctions(shapes, js);

            // ---- what each end touches
            var startTaken = new bool[n];   // the start is a branch, a chain's next trail or a shared start: no "top"
            var endTouches = new bool[n];   // the end runs into another trail (merge or chain): no bottom
            foreach (TrailJunction j in js)
            {
                switch (j.Kind)
                {
                    case JunctionKind.Split: startTaken[j.From] = true; break;
                    case JunctionKind.Merge: endTouches[j.From] = true; break;
                    case JunctionKind.Chain: endTouches[j.From] = true; startTaken[j.To] = true; break;
                    case JunctionKind.SharedStart: startTaken[j.From] = true; startTaken[j.To] = true; break;
                }
            }

            // ---- loose junctions (file header): ends that lie in another trail's corridor, not on its spine
            var exactEnd = new bool[n, 2];   // [trail, 0 start / 1 end] already in an exact junction
            foreach (TrailJunction j in js)
            {
                exactEnd[j.From, j.FromStart ? 0 : 1] = true;
                if (j.Kind == JunctionKind.Chain)
                    exactEnd[j.To, 0] = true;
                else if (j.Kind == JunctionKind.SharedStart)
                    exactEnd[j.To, 0] = true;
                else if (j.Kind == JunctionKind.SharedEnd)
                    exactEnd[j.To, 1] = true;
            }
            var loose = new List<TrailJunction>();
            for (int i = 0; i < n; i++)
            {
                if (shapes[i] == null)
                    continue;
                for (int e = 0; e < 2; e++)
                {
                    if (exactEnd[i, e])
                        continue;
                    bool fromStart = e == 0;
                    float2 p = fromStart ? shapes[i].Pos[0] : shapes[i].Pos[shapes[i].Count - 1];
                    for (int j = 0; j < n; j++)
                    {
                        if (j == i || shapes[j] == null)
                            continue;
                        float d = TrailRules.DistanceToSpine(shapes[j], p, out float at, out float w);
                        if (d > 0.5f * w + LooseJoinM)
                            continue;
                        bool nearStart = at <= ClusterM, nearEnd = at >= lens[j] - ClusterM;
                        JunctionKind kind;
                        if (fromStart)
                            kind = nearStart ? JunctionKind.SharedStart : nearEnd ? JunctionKind.Chain : JunctionKind.Split;
                        else
                            kind = nearStart ? JunctionKind.Chain : nearEnd ? JunctionKind.SharedEnd : JunctionKind.Merge;
                        if (kind == JunctionKind.SharedEnd)
                            continue;   // two bottoms together share one board (below): no junction needed
                        // FindJunctions' convention: a Chain runs From (the upper trail, its end) To (the lower trail, its start)
                        if (kind == JunctionKind.Chain && fromStart)
                            loose.Add(new TrailJunction { Kind = kind, From = j, To = i, FromStart = false, AtM = 0f, Pos = p });
                        else
                            loose.Add(new TrailJunction { Kind = kind, From = i, To = j, FromStart = fromStart, AtM = at, Pos = p });
                    }
                }
            }
            foreach (TrailJunction j in loose)
            {
                switch (j.Kind)
                {
                    case JunctionKind.Split: startTaken[j.From] = true; break;
                    case JunctionKind.Merge: endTouches[j.From] = true; break;
                    case JunctionKind.Chain: endTouches[j.From] = true; startTaken[j.To] = true; break;
                    case JunctionKind.SharedStart: startTaken[j.From] = true; startTaken[j.To] = true; break;
                }
            }
            js.AddRange(loose);

            // ---- decision points: clusters of exits (trail, arc where it leaves) and approaches (trail, arc where it arrives)
            var clusters = new List<Cluster>();
            foreach (TrailJunction j in js)
            {
                switch (j.Kind)
                {
                    case JunctionKind.Split:
                    {
                        Cluster c = ClusterAt(clusters, j.Pos);
                        c.AddExit(j.From, 0f);
                        if (j.AtM < lens[j.To] - MinContinueM)
                            c.AddExit(j.To, j.AtM);
                        c.AddApproach(j.To, j.AtM);
                        break;
                    }
                    case JunctionKind.SharedStart:
                    {
                        Cluster c = ClusterAt(clusters, j.Pos);
                        c.AddExit(j.From, 0f);
                        c.AddExit(j.To, 0f);
                        break;
                    }
                    case JunctionKind.Chain:
                    {
                        Cluster c = ClusterAt(clusters, j.Pos);
                        c.AddExit(j.To, j.AtM);
                        c.AddApproach(j.From, lens[j.From]);
                        break;
                    }
                    case JunctionKind.Merge:
                    {
                        // the arriving trail approaches, the joined trail goes on: one way on, so a decision only when another trail
                        // leaves at the same spot (a branch within ClusterM)
                        Cluster c = ClusterAt(clusters, j.Pos);
                        if (j.AtM < lens[j.To] - MinContinueM)
                            c.AddExit(j.To, j.AtM);
                        c.AddApproach(j.From, lens[j.From]);
                        break;
                    }
                }
            }
            // ---- lift tops (file header): every trail a skier can start there is an exit
            if (tops != null)
                for (int t = 0; t < tops.Count; t++)
                {
                    Cluster c = null;
                    for (int i = 0; i < n; i++)
                    {
                        if (shapes[i] == null)
                            continue;
                        float d = TrailRules.DistanceToSpine(shapes[i], tops[t], out float at, out float _);
                        if (d > TopReachM || lens[i] - at < TopMinRunM)
                            continue;
                        if (c == null)
                            c = TopCluster(clusters, tops[t]);
                        c.AddExit(i, at);
                    }
                }
            var marks = new List<float>[n];   // difficulty marker arcs per trail
            for (int i = 0; i < n; i++)
                marks[i] = new List<float>();
            var spots = new List<SignSpot>[n];
            for (int i = 0; i < n; i++)
                spots[i] = new List<SignSpot>();
            var dps = new List<SignDecision>();
            foreach (Cluster c in clusters)
            {
                if (c.ExitTrails.Count < 2)
                    continue;   // one way on: no decision (a chain is one line in two trails)
                // the signpost
                int owner = c.ApproachTrails.Count > 0 ? c.ApproachTrails[0] : c.ExitTrails[0];
                if (c.Top)   // a lift top's signpost serves every exit: the first exit whose signs are on owns it
                    foreach (int e in c.ExitTrails)
                        if (on[e])
                        {
                            owner = e;
                            break;
                        }
                // the decision point (T324): every cluster with two or more ways on, whatever the owner's signs flag. T336: numbered
                // whether or not a report is wanted (the keep-clear search reads its approach).
                var dp = new SignDecision { Pos = c.Pos, Top = c.Top, Owner = owner };
                dp.Exits.AddRange(c.ExitTrails);
                dp.ExitArcs.AddRange(c.ExitArcs);
                dps.Add(dp);
                report?.Decisions.Add(dp);
                int decision = dps.Count;
                float2 readDir;
                if (c.ApproachTrails.Count > 0)
                {
                    int a0 = c.ApproachTrails[0];
                    Frame(shapes[a0], arcs[a0], c.ApproachArcs[0], out float2 _, out readDir, out float _);
                    if (dp != null)
                    {
                        dp.Approach = a0;
                        dp.ApproachArc = c.ApproachArcs[0];
                        for (int k = 1; k < c.ApproachTrails.Count; k++)
                        {
                            int a2 = c.ApproachTrails[k];
                            Frame(shapes[a2], arcs[a2], c.ApproachArcs[k], out float2 _, out float2 d2, out float _);
                            if (math.dot(d2, readDir) < 0f)
                            {
                                dp.Approach2 = a2;
                                dp.Approach2Arc = c.ApproachArcs[k];
                                break;
                            }
                        }
                    }
                }
                else
                    readDir = c.Top ? TopMean(c, shapes, arcs) : ExitMean(c, shapes, arcs);
                if (dp != null)
                    dp.ReadDir = readDir;
                if (on[owner])
                {
                    if (c.ApproachTrails.Count > 0)
                    {
                        int a = c.ApproachTrails[0];
                        float at = Math.Max(0f, c.ApproachArcs[0] - SignpostSetbackM);
                        Frame(shapes[a], arcs[a], at, out float2 p, out float2 d, out float w);
                        int branch = FirstOther(c, a);
                        float side = 1f;
                        if (branch >= 0)
                        {
                            float bAt = Math.Min(lens[branch], ArcOfExit(c, branch) + 20f);
                            float2 probe = TrailRules.PointAt(shapes[branch].Pos, arcs[branch], bAt);
                            side = math.dot(Left(d), probe - p) >= 0f ? 1f : -1f;
                        }
                        Add(spots[a], SignKind.Signpost, SignStyle.None, p + Left(d) * side * (0.5f * w + WallOffsetM), YawOf(-d), a, decision);
                    }
                    else if (c.Top)
                    {
                        // toward the exits from the station: the mean of the directions to each entry point (the spine direction where
                        // the entry is at the station itself), SignpostAheadM out, facing back to the station
                        float2 mean = readDir;
                        Add(spots[owner], SignKind.Signpost, SignStyle.None, c.Pos + mean * SignpostAheadM, YawOf(-mean), owner, decision);
                    }
                    else
                    {
                        float2 mean = readDir;
                        int f = c.ExitTrails[0];
                        Frame(shapes[f], arcs[f], Math.Min(lens[f], c.ExitArcs[0] + SignpostAheadM), out float2 _, out float2 _, out float wf);
                        float2 p = c.Pos + mean * SignpostAheadM + Left(mean) * (0.5f * wf + WallOffsetM);
                        Add(spots[owner], SignKind.Signpost, SignStyle.None, p, YawOf(-mean), owner, decision);
                    }
                }
                // a difficulty marker into each exit
                for (int k = 0; k < c.ExitTrails.Count; k++)
                    AddMark(marks[c.ExitTrails[k]], Math.Min(lens[c.ExitTrails[k]], c.ExitArcs[k] + DifficultyInM));
            }

            // ---- tops, repeats, bottoms
            for (int i = 0; i < n; i++)
            {
                if (shapes[i] == null)
                    continue;
                if (!startTaken[i])
                    AddMark(marks[i], Math.Min(lens[i], DifficultyInM));
                marks[i].Sort();
                if (marks[i].Count > 0)
                {
                    for (float at = marks[i][0] + DifficultyEveryM; at < lens[i] - 0.5f * DifficultyEveryM; at += DifficultyEveryM)
                        AddMark(marks[i], at);
                    marks[i].Sort();
                }
            }
            var bottoms = new List<float2>();
            for (int i = 0; i < n; i++)
            {
                if (shapes[i] == null || !on[i])
                    continue;
                SignStyle style = DifficultyStyle(scheme, trails[i].Band, trails[i].GradePct);
                if (style != SignStyle.None)
                    foreach (float at in marks[i])
                    {
                        Frame(shapes[i], arcs[i], at, out float2 p, out float2 d, out float w);
                        Add(spots[i], SignKind.Difficulty, style, p - Left(d) * (0.5f * w + WallOffsetM), YawOf(-d), i);
                    }
                if (!endTouches[i])
                {
                    float2 end = shapes[i].Pos[shapes[i].Count - 1];
                    bool shared = false;
                    foreach (float2 b in bottoms)
                        if (math.distance(b, end) <= ClusterM)
                        {
                            shared = true;
                            break;
                        }
                    if (!shared)
                    {
                        bottoms.Add(end);
                        Frame(shapes[i], arcs[i], Math.Max(0f, lens[i] - BottomBackM), out float2 p, out float2 d, out float w);
                        Add(spots[i], SignKind.Board, SignStyle.None, p - Left(d) * (0.5f * w + WallOffsetM), YawOf(-d), i);
                    }
                }
            }

            // ---- stations: nothing stands on a lift station
            for (int i = 0; i < n; i++)
                spots[i].RemoveAll(s => NearStation(s.Pos, stations));

            // ---- lift lines (T324): a signpost or a board moves off a line; none of them stands by a tower
            var boxes = new float4[n];   // min x, min y, max x, max y, padded by half the widest width
            for (int i = 0; i < n; i++)
                boxes[i] = BoxOf(shapes[i]);
            // T336: and none in a building, a prop or a tree trunk (obstacles); a blocked signpost or board searches a clear spot
            // (Relocate: along its approach on both walls first), a blocked marker or pole goes
            if ((lines != null && lines.Count > 0) || obstacles != null)
            {
                var keep = new Keep { Lines = lines, Stations = stations, Shapes = shapes, Arcs = arcs, Lens = lens, Boxes = boxes, Obstacles = obstacles };
                for (int i = 0; i < n; i++)
                {
                    List<SignSpot> list = spots[i];
                    for (int k = list.Count - 1; k >= 0; k--)
                    {
                        SignSpot s = list[k];
                        bool post = s.Kind == SignKind.Signpost || s.Kind == SignKind.Board;
                        bool byLine = post ? NearLine(s.Pos, lines, SignLineClearM) : NearLineEnd(s.Pos, lines, PoleTowerClearM);
                        bool byObstacle = obstacles != null && (post ? obstacles.Blocked(s.Pos, ObstacleClearM, ObstacleClearM, TrunkClearM)
                                                                     : obstacles.Blocked(s.Pos, SmallClearM, SmallClearM, 0f));
                        if (!byLine && !byObstacle)
                            continue;
                        SignDecision d = s.Decision > 0 && s.Decision <= dps.Count ? dps[s.Decision - 1] : null;
                        bool moved = post && Relocate(ref s, keep, d);
                        if (moved)
                            list[k] = s;
                        else
                            list.RemoveAt(k);
                        if (report == null)
                            continue;
                        if (byLine)
                        {
                            if (moved)
                                report.MovedForLifts++;
                            else
                                report.DroppedForLifts++;
                        }
                        else if (moved)
                            report.MovedForObstacles++;
                        else
                            report.DroppedForObstacles++;
                    }
                }
            }

            // ---- edge poles (the other signs and each trail's box collected once: a big resort plans in milliseconds)
            var fixedSigns = new List<float2>();
            foreach (List<SignSpot> list in spots)
                foreach (SignSpot s in list)
                    fixedSigns.Add(s.Pos);
            for (int i = 0; i < n; i++)
            {
                if (shapes[i] == null || !on[i] || !Poled(trails[i].Kind))
                    continue;
                SignStyle style = PoleStyle(scheme, trails[i].Band, trails[i].GradePct);
                for (float at = 0.5f * PoleSpacingM; at <= lens[i] - EndClearM; at += PoleSpacingM)
                {
                    if (at < EndClearM)
                        continue;
                    Frame(shapes[i], arcs[i], at, out float2 c, out float2 d, out float w);
                    for (int side = 0; side < 2; side++)
                    {
                        if (spots[i].Count >= MaxSpotsPerTrail)
                            break;
                        float2 p = c + Left(d) * (side == 0 ? 1f : -1f) * (0.5f * w + PoleOffsetM);
                        if (NearStation(p, stations) || NearAny(p, fixedSigns, PoleClearM) || InsideOther(p, shapes, boxes, i) ||
                            NearLineEnd(p, lines, PoleTowerClearM))
                            continue;
                        Add(spots[i], SignKind.Pole, style, p, YawOf(-d), i);
                    }
                }
            }

            for (int i = 0; i < n && into.Count < MaxSpots; i++)
            {
                List<SignSpot> s = spots[i];
                int take = Math.Min(Math.Min(s.Count, MaxSpotsPerTrail), MaxSpots - into.Count);
                for (int k = 0; k < take; k++)
                    into.Add(s[k]);
            }
        }

        /// <summary>A hash of one trail's spots (the system rebuilds a trail's signs only when it changed). Positions at 1 cm.</summary>
        public static ulong Key(List<SignSpot> spots, int trail)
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
            foreach (SignSpot s in spots)
            {
                if (s.Trail != trail)
                    continue;
                U((uint)s.Kind);
                U((uint)s.Style);
                U((uint)(int)math.round(s.Pos.x * 100f));
                U((uint)(int)math.round(s.Pos.y * 100f));
                U((uint)(int)math.round(s.Yaw * 1000f));
            }
            return h;
        }

        // ---------------------------------------------------------------- helpers

        private sealed class Cluster
        {
            public float2 Pos;
            public int Points;
            /// <summary>A lift top's decision point: Pos is the top station.</summary>
            public bool Top;
            public readonly List<int> ExitTrails = new List<int>(), ApproachTrails = new List<int>();
            public readonly List<float> ExitArcs = new List<float>(), ApproachArcs = new List<float>();

            public void AddExit(int t, float at)
            {
                if (ExitTrails.Contains(t))
                    return;
                ExitTrails.Add(t);
                ExitArcs.Add(at);
            }

            public void AddApproach(int t, float at)
            {
                if (ApproachTrails.Contains(t))
                    return;
                ApproachTrails.Add(t);
                ApproachArcs.Add(at);
            }
        }

        private static Cluster ClusterAt(List<Cluster> clusters, float2 p)
        {
            foreach (Cluster c in clusters)
                if (math.distance(c.Pos, p) <= ClusterM)
                    return c;
            var nc = new Cluster { Pos = p, Points = 1 };
            clusters.Add(nc);
            return nc;
        }

        /// <summary>The decision point of a lift top: a junction cluster within ClusterM of the station becomes it (one signpost), else a new one.</summary>
        private static Cluster TopCluster(List<Cluster> clusters, float2 top)
        {
            foreach (Cluster c in clusters)
                if (math.distance(c.Pos, top) <= ClusterM && c.ApproachTrails.Count == 0)
                {
                    c.Pos = top;
                    c.Top = true;
                    return c;
                }
            var nc = new Cluster { Pos = top, Points = 1, Top = true };
            clusters.Add(nc);
            return nc;
        }

        private static int FirstOther(Cluster c, int t)
        {
            foreach (int e in c.ExitTrails)
                if (e != t)
                    return e;
            return -1;
        }

        private static float ArcOfExit(Cluster c, int t)
        {
            int k = c.ExitTrails.IndexOf(t);
            return k >= 0 ? c.ExitArcs[k] : 0f;
        }

        private static void AddMark(List<float> marks, float at)
        {
            foreach (float m in marks)
                if (Math.Abs(m - at) < DifficultyGapM)
                    return;
            marks.Add(at);
        }

        /// <summary>The spine point, the unit direction (skiing) and the full width at arc length <paramref name="at"/>.</summary>
        private static void Frame(TrailShape s, float[] arc, float at, out float2 p, out float2 dir, out float width)
        {
            int k = TrailRules.SegmentAt(arc, at);
            float seg = arc[k + 1] - arc[k];
            float f = seg > 1e-6f ? math.saturate((at - arc[k]) / seg) : 0f;
            p = math.lerp(s.Pos[k], s.Pos[k + 1], f);
            dir = math.normalizesafe(s.Pos[k + 1] - s.Pos[k], new float2(0f, 1f));
            width = math.lerp(s.Width[k], s.Width[k + 1], f);
        }

        private static float2 Left(float2 d) => new float2(-d.y, d.x);

        private static void Add(List<SignSpot> list, SignKind kind, SignStyle style, float2 pos, float yaw, int trail, int decision = 0)
        {
            if (list.Count >= MaxSpotsPerTrail || !math.all(math.isfinite(pos)))
                return;
            list.Add(new SignSpot { Kind = kind, Style = style, Pos = pos, Yaw = yaw, Trail = trail, Decision = decision });
        }

        /// <summary>A lift top's reading direction: the mean of the directions from the station to each entry point (the spine direction
        /// where the entry is at the station itself).</summary>
        private static float2 TopMean(Cluster c, TrailShape[] shapes, float[][] arcs)
        {
            float2 mean = float2.zero;
            for (int k = 0; k < c.ExitTrails.Count; k++)
            {
                int e = c.ExitTrails[k];
                Frame(shapes[e], arcs[e], c.ExitArcs[k], out float2 pe, out float2 de, out float _);
                float2 to = pe - c.Pos;
                mean += math.lengthsq(to) > 25f ? math.normalize(to) : de;
            }
            return math.normalizesafe(mean, new float2(0f, 1f));
        }

        /// <summary>Trails that start together: the mean of the exits' directions where they leave.</summary>
        private static float2 ExitMean(Cluster c, TrailShape[] shapes, float[][] arcs)
        {
            float2 mean = float2.zero;
            for (int k = 0; k < c.ExitTrails.Count; k++)
            {
                int e = c.ExitTrails[k];
                Frame(shapes[e], arcs[e], c.ExitArcs[k], out float2 _, out float2 de, out float _);
                mean += de;
            }
            return math.normalizesafe(mean, new float2(0f, 1f));
        }

        /// <summary>Plan distance from <paramref name="p"/> to the segment a-b.</summary>
        public static float SegmentDistance(float2 p, float2 a, float2 b)
        {
            float2 ab = b - a;
            float len2 = math.lengthsq(ab);
            float t = len2 > 1e-8f ? math.saturate(math.dot(p - a, ab) / len2) : 0f;
            return math.distance(p, a + ab * t);
        }

        /// <summary>A lift line (chord xz A, xz B) passes closer than <paramref name="r"/> in plan.</summary>
        public static bool NearLine(float2 p, IReadOnlyList<float4> lines, float r)
        {
            if (lines == null)
                return false;
            for (int i = 0; i < lines.Count; i++)
                if (SegmentDistance(p, lines[i].xy, lines[i].zw) < r)
                    return true;
            return false;
        }

        /// <summary>A chord end (a tower or a station's line end) lies closer than <paramref name="r"/>.</summary>
        public static bool NearLineEnd(float2 p, IReadOnlyList<float4> lines, float r)
        {
            if (lines == null)
                return false;
            float r2 = r * r;
            for (int i = 0; i < lines.Count; i++)
                if (math.distancesq(p, lines[i].xy) < r2 || math.distancesq(p, lines[i].zw) < r2)
                    return true;
            return false;
        }

        /// <summary>What the keep-clear search reads (T324 lift lines, T336 obstacles).</summary>
        private sealed class Keep
        {
            public IReadOnlyList<float4> Lines;
            public IReadOnlyList<float2> Stations;
            public TrailShape[] Shapes;
            public float[][] Arcs;
            public float[] Lens;
            public float4[] Boxes;
            public SignObstacles Obstacles;
        }

        /// <summary>Finds a blocked signpost or board a clear spot (clear of every lift line, tower, station, trail and obstacle; SpotClear).
        /// T336 (import slot: 2 of 10 decision points ended with no sign): a signpost with an approach first walks its approach
        /// ApproachSearchSteps x LiftNudgeM up and down from the setback (never past the fork), its own wall first, then the other wall, at
        /// the approach's frame (facing uphill); a trail-bottom board walks its trail up from the end on both walls. Then, for every kind,
        /// the T324 nudges: LiftNudgeM steps along its facing (+-12 m), sideways (+-8 m), then rings of 6, 10 and 14 m. False when none is
        /// clear (the sign goes).</summary>
        private static bool Relocate(ref SignSpot s, Keep k, SignDecision d)
        {
            if (s.Kind == SignKind.Signpost && d != null && d.Approach >= 0 && d.Approach < k.Shapes.Length && k.Shapes[d.Approach] != null)
            {
                int a = d.Approach;
                float maxAt = Math.Max(0f, d.ApproachArc - 2f);
                Frame(k.Shapes[a], k.Arcs[a], math.clamp(d.ApproachArc - SignpostSetbackM, 0f, maxAt), out float2 p0, out float2 d0, out float _);
                float own = math.dot(Left(d0), s.Pos - p0) >= 0f ? 1f : -1f;
                for (int w = 0; w < 2; w++)
                {
                    float side = w == 0 ? own : -own;
                    float last = -1f;
                    for (int j = 0; j <= 2 * ApproachSearchSteps; j++)
                    {
                        float at = math.clamp(d.ApproachArc - SignpostSetbackM + LiftNudgeM * Seq(j), 0f, maxAt);
                        if (j > 0 && math.abs(at - last) < 0.01f)
                            continue;
                        last = at;
                        Frame(k.Shapes[a], k.Arcs[a], at, out float2 p, out float2 dir, out float wd);
                        if (TryAt(ref s, p + Left(dir) * side * (0.5f * wd + WallOffsetM), YawOf(-dir), k))
                            return true;
                    }
                }
            }
            else if (s.Kind == SignKind.Board && s.Trail >= 0 && s.Trail < k.Shapes.Length && k.Shapes[s.Trail] != null)
            {
                int t = s.Trail;
                for (int w = 0; w < 2; w++)
                {
                    float side = w == 0 ? -1f : 1f;   // the right wall first (where the board stood)
                    for (int j = 0; j <= 6; j++)
                    {
                        float at = Math.Max(0f, k.Lens[t] - BottomBackM - LiftNudgeM * j);
                        Frame(k.Shapes[t], k.Arcs[t], at, out float2 p, out float2 dir, out float wd);
                        if (TryAt(ref s, p + Left(dir) * side * (0.5f * wd + WallOffsetM), YawOf(-dir), k))
                            return true;
                    }
                }
            }
            float2 face = new float2(math.sin(s.Yaw), math.cos(s.Yaw));   // toward the reader (uphill on a trail)
            float2 lat = Left(face);
            float2 from = s.Pos;
            for (int j = 1; j <= 6; j++)
                if (TryAt(ref s, from + face * (LiftNudgeM * Seq(j)), s.Yaw, k))    // +4, -4, +8, -8, +12, -12
                    return true;
            for (int j = 1; j <= 4; j++)
                if (TryAt(ref s, from + lat * (LiftNudgeM * Seq(j)), s.Yaw, k))     // +4, -4, +8, -8 sideways
                    return true;
            foreach (float r in new[] { 6f, 10f, 14f })
                for (int j = 0; j < 8; j++)
                {
                    float ang = j * (math.PI / 4f);
                    if (TryAt(ref s, from + r * new float2(math.cos(ang), math.sin(ang)), s.Yaw, k))
                        return true;
                }
            return false;
        }

        /// <summary>0, +1, -1, +2, -2, ...</summary>
        private static int Seq(int k) => k == 0 ? 0 : ((k + 1) / 2) * (k % 2 == 1 ? 1 : -1);

        private static bool TryAt(ref SignSpot s, float2 p, float yaw, Keep k)
        {
            if (!SpotClear(p, k))
                return false;
            s.Pos = p;
            s.Yaw = yaw;
            return true;
        }

        /// <summary>A signpost or board spot clear of the lift lines (SignLineClearM), the towers (PoleTowerClearM), the stations, every trail
        /// and the obstacles (ObstacleClearM, TrunkClearM).</summary>
        private static bool SpotClear(float2 p, Keep k) =>
            math.all(math.isfinite(p)) && !NearLine(p, k.Lines, SignLineClearM) && !NearLineEnd(p, k.Lines, PoleTowerClearM) &&
            !NearStation(p, k.Stations) && !InsideOther(p, k.Shapes, k.Boxes, -1) &&
            (k.Obstacles == null || !k.Obstacles.Blocked(p, ObstacleClearM, ObstacleClearM, TrunkClearM));

        private static bool NearStation(float2 p, IReadOnlyList<float2> stations)
        {
            if (stations == null)
                return false;
            for (int i = 0; i < stations.Count; i++)
                if (math.distance(p, stations[i]) < StationClearM)
                    return true;
            return false;
        }

        private static bool NearAny(float2 p, List<float2> points, float r)
        {
            float r2 = r * r;
            for (int i = 0; i < points.Count; i++)
                if (math.distancesq(p, points[i]) < r2)
                    return true;
            return false;
        }

        private static float4 BoxOf(TrailShape s)
        {
            if (s == null || s.Count < 2)
                return new float4(float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);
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

        private static bool InsideOther(float2 p, TrailShape[] shapes, float4[] boxes, int self)
        {
            for (int j = 0; j < shapes.Length; j++)
            {
                if (j == self || shapes[j] == null)
                    continue;
                float4 b = boxes[j];
                if (p.x < b.x || p.y < b.y || p.x > b.z || p.y > b.w)
                    continue;
                if (TrailRules.Hits(shapes[j], p, 0.5f, out float _))
                    return true;
            }
            return false;
        }
    }
}
