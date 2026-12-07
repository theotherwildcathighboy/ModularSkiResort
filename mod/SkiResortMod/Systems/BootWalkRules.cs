// BootWalkRules (1.1 S4 r18, DECISIONS 740 option D, 741): the pure rules of the visible boot walk. A day skier that the arrival intercept
// takes in at its lodge (L2, SkiRiderSystem.Day.cs) used to walk hidden to the lift's corral. Now it steps out of the lodge door after the
// hidden part of the old walk ("inside the lodge": boots on), walks visibly in ski boots with its skis on the shoulder to the corral of its
// lift on a ski carrier (SkiSkierCarrierA kind 6, PhaseWalk in SkiCarrierSystem.BootWalk.cs), and joins the line there (TakeIntoLine).
// No vanilla pathfinding and no player paths: the route is ours, a straight or gently bent line over the terrain that keeps clear of
// building footprints, lift towers and water (PlanRoute). The same walk runs the other way at the day's end (corral -> lodge door, then the
// old hidden rest and the release at the lodge) and after a lunch at a base lodge (lodge door -> corral).
// Timing (the host check): the walk is shown only when it ends no later than MaxLateShare x the old hidden walk; the hidden part before
// the door absorbs a shorter route (InsideFrames). The path at the start (the line's tail moved meanwhile) is walked slower when it came out
// shorter (PaceFor, down to MinWalkMps) and refused when it would end past MaxLateShare (EndsBy): the arrival stays within 5 % late.
// Caps: at most MaxWalkers walk carriers at once, WalkStartsPerPass starts per line pass, a route no longer than MaxVisibleWalkM, and no
// walk whose route lies farther than CullM from the camera at its start (vanilla draws walkers out to about 540 m: SPIKE-RESULTS Q3).
// Everything past a cap is the old hidden walk: nothing is lost, only not drawn.
// r20 (test slot 13: Corwen's Grand Lodge walk refused, the A-Frame's lot on the line): a lodge lot is walkable ground (forecourt,
// plaza); the obstacle is the building itself (its meshes in plan, FootprintFromBounds), and the door sits on the building, not on the lot
// edge. The planner also turns at an obstacle's corner (CornerWaypoints), not only on the fixed offset grid, and a short walk may detour
// DetourAllowanceM more than MaxDetourShare allows (DetourCapM). The way home (HomeGate) names every refusal, none silent.
// Pure file: System and Unity.Mathematics only. Host tests: tests/LiftBatch BootWalkTests (BW-1..BW-12).

using System;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>A building footprint in plan: center, unit axes and the half extents along them (meters).</summary>
    public struct WalkBox
    {
        public float2 Center, Right, Forward, Half;

        public WalkBox(float2 center, float2 right, float2 forward, float2 half)
        {
            Center = center;
            Right = right;
            Forward = forward;
            Half = half;
        }

        /// <summary>The same footprint grown by <paramref name="m"/> on every side.</summary>
        public WalkBox Grown(float m) => new WalkBox(Center, Right, Forward, Half + m);
    }

    /// <summary>A round obstacle in plan (a lift tower, a pole).</summary>
    public struct WalkCircle
    {
        public float2 Center;
        public float Radius;

        public WalkCircle(float2 center, float radius)
        {
            Center = center;
            Radius = radius;
        }
    }

    /// <summary>A walk polyline in plan: up to MaxPoints points, its length and the walker's lane (a sideways offset, meters).</summary>
    public struct WalkPath
    {
        public const int MaxPoints = 6;
        public float2 P0, P1, P2, P3, P4, P5;
        public int Count;
        public float Length;
        public float Lane;

        public float2 Point(int i)
        {
            switch (i)
            {
                case 0: return P0;
                case 1: return P1;
                case 2: return P2;
                case 3: return P3;
                case 4: return P4;
                default: return P5;
            }
        }

        public void SetPoint(int i, float2 p)
        {
            switch (i)
            {
                case 0: P0 = p; break;
                case 1: P1 = p; break;
                case 2: P2 = p; break;
                case 3: P3 = p; break;
                case 4: P4 = p; break;
                default: P5 = p; break;
            }
        }

        /// <summary>A path through <paramref name="count"/> points of <paramref name="pts"/> (at most MaxPoints; a point within 0.05 m of
        /// the one before is dropped), its length measured.</summary>
        public static WalkPath Of(float2[] pts, int count, float lane)
        {
            var p = new WalkPath { Lane = lane };
            for (int i = 0; i < count && p.Count < MaxPoints; i++)
            {
                if (p.Count > 0 && math.distance(p.Point(p.Count - 1), pts[i]) < 0.05f)
                    continue;
                p.SetPoint(p.Count, pts[i]);
                p.Count++;
            }
            float len = 0f;
            for (int i = 1; i < p.Count; i++)
                len += math.distance(p.Point(i - 1), p.Point(i));
            p.Length = len;
            return p;
        }
    }

    /// <summary>What a route plan found. Straight and Detour are walkable.</summary>
    public enum WalkRoute : byte { Straight = 0, Detour = 1, Blocked = 2, TooLong = 3, NoDoor = 4 }

    /// <summary>Why a walk start was refused (the old hidden walk runs instead).</summary>
    public enum WalkRefuse : byte { None = 0, Cap = 1, PassCap = 2, Far = 3, NoRoute = 4, Timing = 5, Off = 6 }

    /// <summary>r20: why a rider leaving its corral keeps the hidden way home (BootWalkRules.HomeGate). None = it walks home.</summary>
    public enum HomeRefuse : byte { None = 0, Off = 1, NotDay = 2, NoLodge = 3, NotInLine = 4, Hidden = 5, NoRoute = 6, Late = 7 }

    /// <summary>r20: the first thing on the straight line that refused a route (the Mod.log line names it).</summary>
    public enum WalkBlock : byte { None = 0, Building = 1, Tower = 2, Water = 3, Grade = 4 }

    public static class BootWalkRules
    {
        /// <summary>Walking pace: the hidden walk's own (SkiLiftDayRules.WalkMps), so a walk of the same length takes the same frames.</summary>
        public const float WalkMps = SkiLiftDayRules.WalkMps;

        /// <summary>A visible walk may end at most this share later than the old hidden walk (the host check allows 10 %).</summary>
        public const float MaxLateShare = 1.05f;

        /// <summary>A route longer than this (m) stays hidden ("hidden again past a distance").</summary>
        public const float MaxVisibleWalkM = 800f;

        /// <summary>Walk carriers at once, city wide. Each costs about what a skier costs (one Burst move item, one compose item, one
        /// Live check a frame); 64 is under 7 % of the 1,000-skier load the skier budget is measured at.</summary>
        public const int MaxWalkers = 64;

        /// <summary>Walk starts per line pass (each makes a carrier and a gear entity: two structural changes).</summary>
        public const int WalkStartsPerPass = 8;

        /// <summary>No walk starts whose route lies farther than this (m, plan) from the camera: vanilla draws a walker out to ~540 m.</summary>
        public const float CullM = 650f;

        /// <summary>Clearance kept around a building footprint and a tower (m).</summary>
        public const float ObstacleMarginM = 1.5f;

        /// <summary>A static object owned by a net node this tall or more is a tower or pole to walk around (m).</summary>
        public const float TowerMinHeightM = 5f;

        /// <summary>The door point stands this far outside the lodge's footprint (m).</summary>
        public const float DoorMarginM = 2f;

        /// <summary>The route's corral point stands this far behind the corral's fourth lane (m): the walker joins the line from behind.</summary>
        public const float ApproachBackM = 6f;

        /// <summary>The corral lanes the corral point clears (a longer line's tail is reached from the corral point in one short leg).</summary>
        public const int ApproachLanes = 4;

        /// <summary>Detour waypoints: sideways offsets (m) at these shares of the straight line.</summary>
        public static readonly float[] DetourOffsetsM = { 8f, 16f, 25f, 35f, 50f };
        public static readonly float[] DetourShares = { 0.3f, 0.5f, 0.7f };

        /// <summary>Two-waypoint bypasses: the share pairs along the straight line (first, second).</summary>
        public static readonly float[] PairShares = { 0.25f, 0.5f, 0.33f, 0.67f, 0.5f, 0.75f, 0.2f, 0.8f };

        /// <summary>"Gently curved": no turn sharper than this at a waypoint (deg), and a route at most MaxDetourShare x the straight line.</summary>
        public const float MaxTurnDeg = 50f;
        public const float MaxDetourShare = 1.35f;

        /// <summary>r20: a short walk may detour this much more than MaxDetourShare allows (m): around one building beside a lift, a
        /// 56 m walk may come out 90 m. The timing gate (TimingOk, EndsBy) still keeps every shown walk within 5 % of the hidden one.</summary>
        public const float DetourAllowanceM = 40f;

        /// <summary>r20: an obstacle corner waypoint stands this far past the (grown) corner on both axes (m), so a leg along the face
        /// passes it clear.</summary>
        public const float CornerPadM = 0.5f;

        /// <summary>r20: corner waypoints tried per route, the nearest to the straight line first (bounds the two-corner search).</summary>
        public const int MaxCornerWaypoints = 48;

        /// <summary>r20: no waypoint (grid or corner) lies farther than this from the straight line (m): the largest grid offset. The
        /// system collects obstacles around the line with more than this margin, so every leg of a route stays among known obstacles.</summary>
        public const float MaxAsideM = 50f;

        /// <summary>r20: the longest route (m) allowed for a straight line of <paramref name="straightM"/>: MaxDetourShare x it or
        /// DetourAllowanceM more, whichever is longer, never past MaxVisibleWalkM.</summary>
        public static float DetourCapM(float straightM) =>
            math.min(MaxVisibleWalkM, math.max(straightM * MaxDetourShare, straightM + DetourAllowanceM));

        /// <summary>Water and grade samples along a leg every this many meters; wet at this depth (m); no walk up or down a grade over MaxGrade.</summary>
        public const float SampleStepM = 4f;
        public const float WetDepthM = 0.25f;
        public const float MaxGrade = 0.8f;

        /// <summary>The heading turns over this distance (m) before and after a waypoint (no snap at a corner).</summary>
        public const float CornerBlendM = 1.5f;

        /// <summary>A route is planned again after this many simulation frames (1.5 game hours), or when the lift list changes.</summary>
        public const uint RouteKeepFrames = 16384;

        /// <summary>Lanes across the route (m): family members walk side by side, solo walkers spread by their hash.</summary>
        public static readonly float[] LaneOffsetsM = { 0f, 0.7f, -0.7f, 1.4f, -1.4f };

        /// <summary>The lane offset grows from 0 over this distance after the door and shrinks to 0 over it before the end (m): a family
        /// steps out of one door and joins the line in single file.</summary>
        public const float LaneTaperM = 4f;

        // ------------------------------------------------------------ the carry (the gear entity in the body frame)

        /// <summary>Skis on the right shoulder: the pair turned on edge (base to base), the bindings (the mesh origin) just behind the
        /// shoulder, tips forward and down. Offsets in the body frame (x right, y up, z forward), meters; an adult's shoulder.</summary>
        public static readonly float3 SkisCarryOffset = new float3(0.2f, 1.47f, -0.12f);
        public const float SkisCarryPitchDeg = 22f, SkisCarryRollDeg = 90f;

        /// <summary>A snowboard under the right arm: on edge, base outward, nose forward and a little down, at hip height.</summary>
        public static readonly float3 BoardCarryOffset = new float3(0.3f, 0.95f, 0.05f);
        public const float BoardCarryPitchDeg = 12f, BoardCarryRollDeg = 90f;

        /// <summary>r20 option (test slot 13: on the shoulder the skis float beside the head, the vanilla walk clip lets the arm hang): the
        /// skis in the right hand at the side, the "suitcase" carry. The pair on edge, the bindings (the mesh origin) at the hanging hand
        /// (outside the thigh, at an adult's wrist height), tips forward and a little up. The clip's arm swings about the hand's mean place:
        /// the slot judges whether that reads. Dev switch only (bridge op skier walk "carry"), shoulder stays the default.</summary>
        public static readonly float3 SkisHandOffset = new float3(0.27f, 0.78f, 0.02f);
        public const float SkisHandPitchDeg = -8f, SkisHandRollDeg = 90f;

        /// <summary>The gear's rotation in the body frame: rolled on edge, then pitched nose-down (quaternion.RotateX: +z goes down).
        /// <paramref name="meshYawRad"/>: the board mesh's own yaw against the ski frame (SkiCarrierRules.BoardMeshYawRad), 0 for skis.
        /// <paramref name="hand"/>: the r20 hand carry for skis (a board stays under the arm).</summary>
        public static quaternion CarryRotation(bool board, float meshYawRad, bool hand = false)
        {
            float pitch = math.radians(board ? BoardCarryPitchDeg : hand ? SkisHandPitchDeg : SkisCarryPitchDeg);
            float roll = math.radians(board ? BoardCarryRollDeg : hand ? SkisHandRollDeg : SkisCarryRollDeg);
            return math.mul(quaternion.RotateX(pitch), math.mul(quaternion.RotateZ(roll), quaternion.RotateY(meshYawRad)));
        }

        public static float3 CarryOffset(bool board, bool hand = false) => board ? BoardCarryOffset : hand ? SkisHandOffset : SkisCarryOffset;

        /// <summary>The carry height by the citizen's age (vanilla CitizenAge: 0 child, 1 teen, 2 adult, 3 elderly): a child's shoulder is
        /// lower. An estimate from the vanilla body sizes; the slot judges it.</summary>
        public static float CarryScale(byte age) => age == 0 ? 0.7f : age == 1 ? 0.93f : 1f;

        // ------------------------------------------------------------ the corral end

        /// <summary>The route's corral point in the line anchor's frame (SkiLiftDayRules.CorralSlot: +z = the carriers' travel, +x = the
        /// corral's side): behind the middle of the corral's ApproachLanes-th lane, ApproachBackM farther back.</summary>
        public static float2 ApproachLocal(float terminalDepthM)
        {
            float step = SkiCustodyRules.SlotSpacingM;
            int inTerminal = terminalDepthM > 0f ? (int)math.floor(terminalDepthM / step) : 0;
            float2 lastLane = SkiLiftDayRules.CorralSlot(inTerminal + 1 + (ApproachLanes - 1) * SkiLiftDayRules.LaneSlots, terminalDepthM, out _);
            return new float2((SkiLiftDayRules.LaneSlots - 1) * step * 0.5f, lastLane.y - ApproachBackM);
        }

        /// <summary>A point of the line anchor's frame in plan (world xz): the anchor's position plus the yawed local point (+x = right of
        /// the anchor's forward).</summary>
        public static float2 CorralToWorld(float2 anchorXZ, float2 anchorForwardXZ, float2 local)
        {
            float2 f = math.normalizesafe(anchorForwardXZ, new float2(0f, 1f));
            float2 r = new float2(f.y, -f.x);
            return anchorXZ + r * local.x + f * local.y;
        }

        // ------------------------------------------------------------ timing

        /// <summary>Frames of a walk over this distance (SkiLiftDayRules.WalkFrames: the hidden walk's clock).</summary>
        public static uint WalkFrames(float distanceM) => SkiLiftDayRules.WalkFrames(distanceM);

        /// <summary>The visible walk may replace the hidden one: it ends at most MaxLateShare x the hidden walk after the start.</summary>
        public static bool TimingOk(uint routeFrames, uint hiddenFrames) =>
            hiddenFrames > 0u && routeFrames <= (uint)math.floor(hiddenFrames * (double)MaxLateShare);

        /// <summary>The hidden part before the door ("inside the lodge"): the old walk's frames the route does not use.</summary>
        public static uint InsideFrames(uint hiddenFrames, uint routeFrames) => hiddenFrames > routeFrames ? hiddenFrames - routeFrames : 0u;

        /// <summary>When the walker reaches the corral, in frames after the intercept: the hidden part plus the route.</summary>
        public static uint ArrivalFrames(uint hiddenFrames, uint routeFrames) => InsideFrames(hiddenFrames, routeFrames) + routeFrames;

        /// <summary>The slowest pace a walker takes to arrive on time when its path came out shorter than planned (m/s, a stroll in boots).</summary>
        public const float MinWalkMps = 1.3f;

        /// <summary>Frames of a walk over this distance at this pace.</summary>
        public static uint FramesAt(float distanceM, float mps) =>
            (uint)math.ceil(math.max(0f, distanceM) / math.max(0.1f, mps) * SkiLiftDayRules.FramesPerSecond);

        /// <summary>The last frame a walk replacing a hidden walk of <paramref name="hiddenFrames"/> (from <paramref name="from"/>) may end.</summary>
        public static uint LatestFrame(uint from, uint hiddenFrames) => from + (uint)math.floor(hiddenFrames * (double)MaxLateShare);

        /// <summary>The pace that ends a walk of <paramref name="lengthM"/> at <paramref name="framesLeft"/> frames from now: WalkMps when
        /// that is too short a time, never below MinWalkMps (then it arrives early).</summary>
        public static float PaceFor(float lengthM, uint framesLeft)
        {
            if (framesLeft == 0u || lengthM <= 0f)
                return WalkMps;
            float mps = lengthM / (framesLeft / (float)SkiLiftDayRules.FramesPerSecond);
            return math.clamp(mps, MinWalkMps, WalkMps);
        }

        /// <summary>The start's timing check: a walk of <paramref name="lengthM"/> starting at <paramref name="now"/> at full pace ends by
        /// <paramref name="latest"/> (wrap-safe).</summary>
        public static bool EndsBy(uint now, float lengthM, uint latest) => (int)(latest - (now + FramesAt(lengthM, WalkMps))) >= 0;

        /// <summary>The start gate: the city-wide cap, the per-pass cap and the camera distance (unknown camera: no limit).</summary>
        public static WalkRefuse MayStart(int walkers, int startsThisPass, bool cameraKnown, float cameraDistM)
        {
            if (walkers >= MaxWalkers)
                return WalkRefuse.Cap;
            if (startsThisPass >= WalkStartsPerPass)
                return WalkRefuse.PassCap;
            if (cameraKnown && cameraDistM > CullM)
                return WalkRefuse.Far;
            return WalkRefuse.None;
        }

        /// <summary>r20: the way home's start gate (SkiRiderSystem.TryHomeWalk), in its order: the hooks armed, a day rider, its lodge
        /// standing, standing in its line (state Line), drawn (not hidden past the visible slots), a route from the lodge door to this corral
        /// (<paramref name="routeM"/> below 0 = none: the same lodge / base pair as the morning walk, walked backward), and the route's
        /// walk within MaxLateShare of the hidden way home (<paramref name="hiddenFrames"/>). Every refusal is counted by its reason.</summary>
        public static HomeRefuse HomeGate(bool hooks, bool day, bool lodgeLive, bool inLine, bool hidden, float routeM, uint hiddenFrames)
        {
            if (!hooks)
                return HomeRefuse.Off;
            if (!day)
                return HomeRefuse.NotDay;
            if (!lodgeLive)
                return HomeRefuse.NoLodge;
            if (!inLine)
                return HomeRefuse.NotInLine;
            if (hidden)
                return HomeRefuse.Hidden;
            if (routeM < 0f)
                return HomeRefuse.NoRoute;
            if (!TimingOk(WalkFrames(routeM), hiddenFrames))
                return HomeRefuse.Late;
            return HomeRefuse.None;
        }

        /// <summary>The lane of member <paramref name="index"/> of a party, or of a solo walker by its hash (index &lt; 0).</summary>
        public static float LaneOf(int index, uint hash)
        {
            int k = index >= 0 ? index : (int)(hash % (uint)LaneOffsetsM.Length);
            return LaneOffsetsM[k % LaneOffsetsM.Length];
        }

        // ------------------------------------------------------------ geometry

        /// <summary>The lodge door toward a target: where the ray from the footprint's center toward <paramref name="toward"/> leaves the
        /// footprint, DoorMarginM out from that face. A target inside the footprint has no door (NaN).</summary>
        public static float2 DoorPoint(in WalkBox lodge, float2 toward)
        {
            float2 d = toward - lodge.Center;
            float len = math.length(d);
            if (len < 1e-3f || InBox(toward, lodge))
                return new float2(float.NaN);
            float2 dir = d / len;
            float dr = math.abs(math.dot(dir, lodge.Right)), df = math.abs(math.dot(dir, lodge.Forward));
            float tr = dr > 1e-6f ? lodge.Half.x / dr : float.MaxValue;
            float tf = df > 1e-6f ? lodge.Half.y / df : float.MaxValue;
            // the exit point on the footprint's edge, then DoorMarginM out along that face's normal (never closer to the wall than that)
            float2 exit = lodge.Center + dir * math.min(tr, tf);
            float2 normal = tr <= tf ? lodge.Right * math.sign(math.dot(dir, lodge.Right)) : lodge.Forward * math.sign(math.dot(dir, lodge.Forward));
            return exit + normal * DoorMarginM;
        }

        /// <summary>r20: a building in plan from bounds in its own frame (x along <paramref name="right"/>, y along
        /// <paramref name="forward"/>; the union of its meshes): the box's center moves to the bounds' middle. Each half at least 0.5 m.</summary>
        public static WalkBox FootprintFromBounds(float2 position, float2 right, float2 forward, float2 localMin, float2 localMax)
        {
            float2 mid = (localMin + localMax) * 0.5f;
            float2 half = math.max(new float2(0.5f), (localMax - localMin) * 0.5f);
            return new WalkBox(position + right * mid.x + forward * mid.y, right, forward, half);
        }

        public static bool InBox(float2 p, in WalkBox b)
        {
            float2 d = p - b.Center;
            return math.abs(math.dot(d, b.Right)) <= b.Half.x && math.abs(math.dot(d, b.Forward)) <= b.Half.y;
        }

        public static bool InCircle(float2 p, in WalkCircle c) => math.distancesq(p, c.Center) <= c.Radius * c.Radius;

        /// <summary>Whether segment a-b crosses the box (the slab test in the box's frame; touching counts).</summary>
        public static bool SegmentHitsBox(float2 a, float2 b, in WalkBox box)
        {
            float2 la = new float2(math.dot(a - box.Center, box.Right), math.dot(a - box.Center, box.Forward));
            float2 lb = new float2(math.dot(b - box.Center, box.Right), math.dot(b - box.Center, box.Forward));
            float2 d = lb - la;
            float t0 = 0f, t1 = 1f;
            for (int axis = 0; axis < 2; axis++)
            {
                float p = axis == 0 ? la.x : la.y, dd = axis == 0 ? d.x : d.y, h = axis == 0 ? box.Half.x : box.Half.y;
                if (math.abs(dd) < 1e-7f)
                {
                    if (p < -h || p > h)
                        return false;
                    continue;
                }
                float u0 = (-h - p) / dd, u1 = (h - p) / dd;
                if (u0 > u1)
                {
                    float s = u0;
                    u0 = u1;
                    u1 = s;
                }
                t0 = math.max(t0, u0);
                t1 = math.min(t1, u1);
                if (t0 > t1)
                    return false;
            }
            return true;
        }

        /// <summary>Whether segment a-b passes within the circle.</summary>
        public static bool SegmentHitsCircle(float2 a, float2 b, in WalkCircle c) => DistanceToSegment(c.Center, a, b) <= c.Radius;

        public static float DistanceToSegment(float2 p, float2 a, float2 b)
        {
            float2 ab = b - a;
            float l2 = math.lengthsq(ab);
            float t = l2 > 1e-9f ? math.saturate(math.dot(p - a, ab) / l2) : 0f;
            return math.distance(p, a + ab * t);
        }

        /// <summary>The plan distance from a point to the path (the camera cull).</summary>
        public static float DistanceToPath(in WalkPath path, float2 p)
        {
            if (path.Count == 0)
                return float.MaxValue;
            if (path.Count == 1)
                return math.distance(p, path.P0);
            float best = float.MaxValue;
            for (int i = 1; i < path.Count; i++)
                best = math.min(best, DistanceToSegment(p, path.Point(i - 1), path.Point(i)));
            return best;
        }

        /// <summary>The turn at b between legs a-b and b-c (deg, 0 = straight on).</summary>
        public static float TurnDeg(float2 a, float2 b, float2 c)
        {
            float2 u = math.normalizesafe(b - a), v = math.normalizesafe(c - b);
            return math.degrees(math.acos(math.clamp(math.dot(u, v), -1f, 1f)));
        }

        // ------------------------------------------------------------ the route

        /// <summary>Plans the route from <paramref name="start"/> (the lodge door) to <paramref name="end"/> (the corral point): the straight
        /// line when it is clear, else the shortest clear detour through one waypoint (DetourShares x DetourOffsetsM, both sides, or an
        /// obstacle corner) or two (a bypass on one side at a PairShares pair, any two offsets; or two obstacle corners), each turn at most
        /// MaxTurnDeg and the whole at most DetourCapM of the straight line. Clear: no leg crosses a box or a circle and
        /// <paramref name="legBlocked"/> (water, grade; null = none) passes every leg. A start or end inside an obstacle makes that obstacle
        /// the caller's to drop (it is never avoidable). The route goes to <paramref name="pts"/> (at least 4 slots), its point count to
        /// <paramref name="count"/>, its length to <paramref name="length"/>.</summary>
        public static WalkRoute PlanRoute(float2 start, float2 end, WalkBox[] boxes, int nBoxes, WalkCircle[] circles, int nCircles,
            Func<float2, float2, bool> legBlocked, float2[] pts, out int count, out float length)
        {
            count = 0;
            length = 0f;
            float straight = math.distance(start, end);
            if (straight > MaxVisibleWalkM)
                return WalkRoute.TooLong;
            if (LegClear(start, end, boxes, nBoxes, circles, nCircles, legBlocked))
            {
                pts[0] = start;
                pts[1] = end;
                count = 2;
                length = straight;
                return WalkRoute.Straight;
            }
            float2 dir = straight > 1e-3f ? (end - start) / straight : new float2(0f, 1f);
            float2 side = new float2(dir.y, -dir.x);
            float best = float.MaxValue;
            float2 b1 = default, b2 = default;
            int bestN = 0;
            float cap = DetourCapM(straight);
            // r20: around a building's corner first (the natural way round), then the offset grid
            float2[] corners = s_Corners;
            int nCorners = CornerWaypoints(start, end, cap, boxes, nBoxes, corners);
            for (int i = 0; i < nCorners; i++)
            {
                float2 w = corners[i];
                float len = math.distance(start, w) + math.distance(w, end);
                if (len >= best || len > cap || TurnDeg(start, w, end) > MaxTurnDeg)
                    continue;
                if (!LegClear(start, w, boxes, nBoxes, circles, nCircles, legBlocked) || !LegClear(w, end, boxes, nBoxes, circles, nCircles, legBlocked))
                    continue;
                best = len;
                b1 = w;
                bestN = 1;
            }
            for (int i = 0; i < nCorners; i++)
            {
                float2 w1 = corners[i];
                float l1 = math.distance(start, w1);
                for (int j = 0; j < nCorners; j++)
                {
                    if (j == i)
                        continue;
                    float2 w2 = corners[j];
                    float len = l1 + math.distance(w1, w2) + math.distance(w2, end);
                    if (len >= best || len > cap || TurnDeg(start, w1, w2) > MaxTurnDeg || TurnDeg(w1, w2, end) > MaxTurnDeg)
                        continue;
                    if (!LegClear(start, w1, boxes, nBoxes, circles, nCircles, legBlocked) ||
                        !LegClear(w1, w2, boxes, nBoxes, circles, nCircles, legBlocked) ||
                        !LegClear(w2, end, boxes, nBoxes, circles, nCircles, legBlocked))
                        continue;
                    best = len;
                    b1 = w1;
                    b2 = w2;
                    bestN = 2;
                }
            }
            // one waypoint
            foreach (float share in DetourShares)
                foreach (float off in DetourOffsetsM)
                    for (int sgn = -1; sgn <= 1; sgn += 2)
                    {
                        float2 w = start + dir * (straight * share) + side * (off * sgn);
                        float len = math.distance(start, w) + math.distance(w, end);
                        if (len >= best || len > cap || TurnDeg(start, w, end) > MaxTurnDeg)
                            continue;
                        if (!LegClear(start, w, boxes, nBoxes, circles, nCircles, legBlocked) ||
                            !LegClear(w, end, boxes, nBoxes, circles, nCircles, legBlocked))
                            continue;
                        best = len;
                        b1 = w;
                        bestN = 1;
                    }
            // two waypoints on one side: a bypass (any two offsets at a pair of shares), around one long lot or two in a row
            for (int pair = 0; pair < PairShares.Length; pair += 2)
                foreach (float off1 in DetourOffsetsM)
                    foreach (float off2 in DetourOffsetsM)
                        for (int sgn = -1; sgn <= 1; sgn += 2)
                        {
                            float2 w1 = start + dir * (straight * PairShares[pair]) + side * (off1 * sgn);
                            float2 w2 = start + dir * (straight * PairShares[pair + 1]) + side * (off2 * sgn);
                            float len = math.distance(start, w1) + math.distance(w1, w2) + math.distance(w2, end);
                            if (len >= best || len > cap || TurnDeg(start, w1, w2) > MaxTurnDeg || TurnDeg(w1, w2, end) > MaxTurnDeg)
                                continue;
                            if (!LegClear(start, w1, boxes, nBoxes, circles, nCircles, legBlocked) ||
                                !LegClear(w1, w2, boxes, nBoxes, circles, nCircles, legBlocked) ||
                                !LegClear(w2, end, boxes, nBoxes, circles, nCircles, legBlocked))
                                continue;
                            best = len;
                            b1 = w1;
                            b2 = w2;
                            bestN = 2;
                        }
            if (bestN == 0)
                return WalkRoute.Blocked;
            pts[0] = start;
            pts[1] = b1;
            if (bestN == 2)
                pts[2] = b2;
            pts[bestN + 1] = end;
            count = bestN + 2;
            length = best;
            return WalkRoute.Detour;
        }

        /// <summary>A leg crosses no box, no circle, and passes the extra test (null = none).</summary>
        public static bool LegClear(float2 a, float2 b, WalkBox[] boxes, int nBoxes, WalkCircle[] circles, int nCircles, Func<float2, float2, bool> legBlocked)
        {
            for (int i = 0; i < nBoxes; i++)
                if (SegmentHitsBox(a, b, boxes[i]))
                    return false;
            for (int i = 0; i < nCircles; i++)
                if (SegmentHitsCircle(a, b, circles[i]))
                    return false;
            return legBlocked == null || !legBlocked(a, b);
        }

        // PlanRoute's scratch (main thread and host only: never from a job)
        private static readonly float2[] s_Corners = new float2[MaxCornerWaypoints];
        private static readonly float[] s_CornerLens = new float[MaxCornerWaypoints];

        /// <summary>r20: the corner waypoints of the boxes: each corner pushed CornerPadM past the box on both of its axes, kept when a
        /// walk through it fits <paramref name="cap"/>, at most MaxCornerWaypoints, the shortest walks through them first. Written to
        /// <paramref name="corners"/>; returns the count.</summary>
        public static int CornerWaypoints(float2 start, float2 end, float cap, WalkBox[] boxes, int nBoxes, float2[] corners)
        {
            int n = 0;
            int max = math.min(corners.Length, MaxCornerWaypoints);
            float[] lens = s_CornerLens;
            for (int b = 0; b < nBoxes; b++)
            {
                WalkBox box = boxes[b];
                float2 hx = box.Right * (box.Half.x + CornerPadM), hz = box.Forward * (box.Half.y + CornerPadM);
                for (int k = 0; k < 4; k++)
                {
                    float2 w = box.Center + ((k & 1) == 0 ? hx : -hx) + ((k & 2) == 0 ? hz : -hz);
                    float len = math.distance(start, w) + math.distance(w, end);
                    if (len > cap || DistanceToSegment(w, start, end) > MaxAsideM)
                        continue;   // within MaxAsideM of the line: the route stays inside the obstacle search (SkiCarrierSystem)
                    // insertion into the sorted list (shortest first); full: drop the longest
                    if (n == max && len >= lens[n - 1])
                        continue;
                    int at = n < max ? n++ : n - 1;
                    while (at > 0 && lens[at - 1] > len)
                    {
                        lens[at] = lens[at - 1];
                        corners[at] = corners[at - 1];
                        at--;
                    }
                    lens[at] = len;
                    corners[at] = w;
                }
            }
            return n;
        }

        /// <summary>r20: what the leg a-b crosses first (the obstacle nearest <paramref name="a"/> along it): a box (Building, its index
        /// in <paramref name="index"/>), a circle (Tower), or None (then the caller's water / grade test refused it).</summary>
        public static WalkBlock FirstBlock(float2 a, float2 b, WalkBox[] boxes, int nBoxes, WalkCircle[] circles, int nCircles, out int index)
        {
            index = -1;
            WalkBlock kind = WalkBlock.None;
            float bestD = float.MaxValue;
            for (int i = 0; i < nBoxes; i++)
                if (SegmentHitsBox(a, b, boxes[i]))
                {
                    float d = DistanceToSegment(boxes[i].Center, a, b) + math.distance(a, boxes[i].Center);
                    if (d < bestD)
                    {
                        bestD = d;
                        index = i;
                        kind = WalkBlock.Building;
                    }
                }
            for (int i = 0; i < nCircles; i++)
                if (SegmentHitsCircle(a, b, circles[i]))
                {
                    float d = DistanceToSegment(circles[i].Center, a, b) + math.distance(a, circles[i].Center);
                    if (d < bestD)
                    {
                        bestD = d;
                        index = i;
                        kind = WalkBlock.Tower;
                    }
                }
            return kind;
        }

        /// <summary>Sample points of a leg every SampleStepM, both ends included (the water and grade checks).</summary>
        public static int SampleCount(float2 a, float2 b) => math.max(2, (int)math.ceil(math.distance(a, b) / SampleStepM) + 1);

        /// <summary>The grade between two samples (rise over run), 0 for a zero run.</summary>
        public static float Grade(float h0, float h1, float runM) => runM > 1e-3f ? math.abs(h1 - h0) / runM : 0f;

        // ------------------------------------------------------------ the pose

        /// <summary>The walker's plan position and heading at <paramref name="s"/> meters along the path, offset sideways by the path's
        /// lane (to the right of the heading). The heading turns smoothly over CornerBlendM before and after each waypoint.</summary>
        public static void PoseAt(in WalkPath path, float s, out float2 position, out float2 heading)
        {
            if (path.Count < 2)
            {
                position = path.Count > 0 ? path.P0 : float2.zero;
                heading = new float2(0f, 1f);
                return;
            }
            s = math.clamp(s, 0f, path.Length);
            float acc = 0f;
            int seg = path.Count - 2;
            float segStart = 0f, segLen = 0f;
            for (int i = 1; i < path.Count; i++)
            {
                float l = math.distance(path.Point(i - 1), path.Point(i));
                if (s <= acc + l || i == path.Count - 1)
                {
                    seg = i - 1;
                    segStart = acc;
                    segLen = l;
                    break;
                }
                acc += l;
            }
            float2 a = path.Point(seg), b = path.Point(seg + 1);
            float t = segLen > 1e-4f ? math.saturate((s - segStart) / segLen) : 1f;
            float2 dir = math.normalizesafe(b - a, new float2(0f, 1f));
            float2 h = dir;
            float into = s - segStart, left = segStart + segLen - s;
            if (seg > 0 && into < CornerBlendM)
            {
                float2 prev = math.normalizesafe(a - path.Point(seg - 1), dir);
                h = math.normalizesafe(math.lerp(prev, dir, 0.5f + 0.5f * into / CornerBlendM), dir);
            }
            else if (seg + 2 < path.Count && left < CornerBlendM)
            {
                float2 next = math.normalizesafe(path.Point(seg + 2) - b, dir);
                h = math.normalizesafe(math.lerp(next, dir, 0.5f + 0.5f * left / CornerBlendM), dir);
            }
            heading = h;
            float lane = path.Lane * math.saturate(s / LaneTaperM) * math.saturate((path.Length - s) / LaneTaperM);
            position = math.lerp(a, b, t) + new float2(h.y, -h.x) * lane;
        }
    }
}
