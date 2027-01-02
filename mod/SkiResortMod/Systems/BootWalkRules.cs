// BootWalkRules: the pure rules of the visible boot walk. A day skier that the arrival intercept takes in at its lodge walks in ski boots,
// skis on the shoulder, from the lodge door to the corral of its lift on a ski carrier (SkiCarrierSystem.BootWalk.cs), and joins the line
// there; the same walk runs the other way at the day's end and after a lunch at a base lodge. The route is ours (no vanilla pathfinding):
// a straight or gently bent line that keeps clear of buildings, towers, water and roadways (PlanRoute), built in budgeted steps (LegMemo).
// Everything past a cap (MaxWalkers, WalkStartsPerPass, MaxVisibleWalkM, CullM) is the hidden walk: nothing is lost, only not drawn.
// Engine notes: EngineNotes/BootWalkRules.md
// Pure file: System and Unity.Mathematics only. Host tests: tests/LiftBatch BootWalkTests (BW-1..BW-15), RouteMemoTests (BW81-*).

using System;
using System.Collections.Generic;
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

    /// <summary>A road in plan for the walk planner: one straight piece of a road edge's centerline (A -> B), the roadway's half
    /// width (Half: no walk runs inside it) and the crossing point's distance from the centerline (Curb: the sidewalk's middle, where a
    /// walker steps off to cross).</summary>
    public struct WalkRoad
    {
        public float2 A, B;
        public float Half, Curb;

        public WalkRoad(float2 a, float2 b, float half, float curb)
        {
            A = a;
            B = b;
            Half = half;
            Curb = curb;
        }

        /// <summary>The roadway of this piece as a box (no end caps: the next piece of the same road continues it).</summary>
        public WalkBox Strip
        {
            get
            {
                float2 d = B - A;
                float len = math.length(d);
                float2 f = len > 1e-4f ? d / len : new float2(0f, 1f);
                return new WalkBox((A + B) * 0.5f, new float2(f.y, -f.x), f, new float2(Half, len * 0.5f));
            }
        }
    }

    /// <summary>A vanilla crosswalk in plan (a node's pedestrian lane with PedestrianLaneFlags.Crosswalk: from sidewalk to sidewalk).</summary>
    public struct WalkCrossing
    {
        public float2 A, B;

        public WalkCrossing(float2 a, float2 b)
        {
            A = a;
            B = b;
        }
    }

    /// <summary>The leg verdicts of one route build (BootWalkRules.PlanRoute with a memo), kept by the leg's exact end points and
    /// whether the road rule applies, and the step budget that spreads a long search over frames. The obstacles, roads and the leg test
    /// must stay the same for the life of the memo (one lodge / base pair, one collection): Clear before the next build. Main thread and
    /// host only.</summary>
    public sealed class LegMemo
    {
        private readonly Dictionary<LegKey, bool> m_Known = new Dictionary<LegKey, bool>(1024);
        private int m_StepLeft;
        private long m_StepEnd;
        private int m_StepComputed;
        private long m_LegStart, m_StepStart;

        /// <summary>False: count only, keep nothing (the host's measure of the search without the memo).</summary>
        public bool Keep = true;

        /// <summary>Legs computed (each a full leg test) and legs answered from the memo, over the whole build.</summary>
        public int Computed, Hits;

        /// <summary>Plan steps run (BeginStep) over the whole build.</summary>
        public int Steps;

        /// <summary>This step met its budget: at least one leg went untested, so the step's plan must be thrown away.</summary>
        public bool OutOfBudget;

        /// <summary>Legs kept now.</summary>
        public int Count => m_Known.Count;

        /// <summary>The longest leg test of this build (Stopwatch ticks, Clock). A leg starts only when this much still fits before
        /// the step's end (BootWalkRules.UnitFits), so a step stops before its budget, not after.</summary>
        public long LongestLegTicks;

        /// <summary>The last timed step's replay, from BeginStep to its first new leg (Stopwatch ticks): every step plans again from
        /// the start over the kept verdicts before it meets a new leg (BW83-3: about 0.5 ms on the host for a Corwen-like pair). A step's
        /// first new leg always runs, so a step that starts with less time left than this and a leg runs past its end (StepRoute's check).</summary>
        public long ReplayTicks;

        /// <summary>Legs that ended after their step's end although they were not the step's first (a leg longer than any before in
        /// the build). The host's measure; 0 when every leg of a build costs at most its longest so far.</summary>
        public int LateLegs;

        /// <summary>The clock (Stopwatch ticks). Null: Stopwatch.GetTimestamp. The test host sets a fake clock.</summary>
        public Func<long> Clock;

        private long Now() => Clock != null ? Clock() : System.Diagnostics.Stopwatch.GetTimestamp();

        public void Clear()
        {
            m_Known.Clear();
            Computed = Hits = Steps = 0;
            OutOfBudget = false;
            LongestLegTicks = 0;
            ReplayTicks = 0;
            LateLegs = 0;
            m_StepLeft = -1;
            m_StepEnd = 0;
            m_StepComputed = 0;
        }

        /// <summary>Starts a plan step: at most <paramref name="legs"/> leg tests (below 0: no count limit) and none after the
        /// Stopwatch tick <paramref name="endTicks"/> (0: no time limit). The first leg test of a step always runs (the search ends).</summary>
        public void BeginStep(int legs, long endTicks)
        {
            Steps++;
            OutOfBudget = false;
            m_StepLeft = legs;
            m_StepEnd = endTicks;
            m_StepComputed = 0;
            m_StepStart = endTicks != 0 ? Now() : 0L;
        }

        /// <summary>The leg's kept verdict; false when it was never tested.</summary>
        internal bool TryGet(in LegKey key, out bool clear)
        {
            if (Keep && m_Known.TryGetValue(key, out clear))
            {
                Hits++;
                return true;
            }
            clear = false;
            return false;
        }

        /// <summary>May the step test one more leg: false past the leg count, or when the build's longest leg no longer fits before
        /// the step's end (sets OutOfBudget), never for the step's first.</summary>
        internal bool MayCompute()
        {
            long now = m_StepEnd != 0 ? Now() : 0L;
            if (m_StepComputed > 0 && (m_StepLeft == 0 || (m_StepEnd != 0 && !BootWalkRules.UnitFits(now, LongestLegTicks, m_StepEnd))))
            {
                OutOfBudget = true;
                return false;
            }
            if (m_StepComputed == 0 && m_StepEnd != 0)
                ReplayTicks = now - m_StepStart;
            m_LegStart = now;
            return true;
        }

        internal void Put(in LegKey key, bool clear)
        {
            if (m_StepEnd != 0)
            {
                long now = Now();
                LongestLegTicks = Math.Max(LongestLegTicks, now - m_LegStart);
                if (m_StepComputed > 0 && now > m_StepEnd)
                    LateLegs++;
            }
            Computed++;
            m_StepComputed++;
            if (m_StepLeft > 0)
                m_StepLeft--;
            if (Keep)
                m_Known[key] = clear;
        }
    }

    /// <summary>A leg by the bits of its end points (an exact match, never a near one) and whether the road rule applies.</summary>
    internal readonly struct LegKey : IEquatable<LegKey>
    {
        private readonly int m_Ax, m_Ay, m_Bx, m_By;
        private readonly bool m_Roads;

        public LegKey(float2 a, float2 b, bool roads)
        {
            m_Ax = math.asint(a.x);
            m_Ay = math.asint(a.y);
            m_Bx = math.asint(b.x);
            m_By = math.asint(b.y);
            m_Roads = roads;
        }

        public bool Equals(LegKey o) => m_Ax == o.m_Ax && m_Ay == o.m_Ay && m_Bx == o.m_Bx && m_By == o.m_By && m_Roads == o.m_Roads;

        public override bool Equals(object obj) => obj is LegKey o && Equals(o);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = m_Ax;
                h = h * 397 ^ m_Ay;
                h = h * 397 ^ m_Bx;
                h = h * 397 ^ m_By;
                return h * 2 + (m_Roads ? 1 : 0);
            }
        }
    }

    /// <summary>A walk polyline in plan: up to MaxPoints points, its length and the walker's lane (a sideways offset, meters).</summary>
    public struct WalkPath
    {
        public const int MaxPoints = 8;   // 6 -> 8 (a road crossing adds two curb points)
        public float2 P0, P1, P2, P3, P4, P5, P6, P7;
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
                case 5: return P5;
                case 6: return P6;
                default: return P7;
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
                case 5: P5 = p; break;
                case 6: P6 = p; break;
                default: P7 = p; break;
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

    /// <summary>What a route plan found. Straight, Detour and Crossing (over a road at a right angle, or on a vanilla crosswalk) are
    /// walkable.</summary>
    public enum WalkRoute : byte { Straight = 0, Detour = 1, Blocked = 2, TooLong = 3, NoDoor = 4, Crossing = 5 }

    /// <summary>Why a walk start was refused (the old hidden walk runs instead).
    /// Lost: the start failed after the guest had left the rider table. It was released, so the caller is done with it.</summary>
    public enum WalkRefuse : byte { None = 0, Cap = 1, PassCap = 2, Far = 3, NoRoute = 4, Timing = 5, Off = 6, Lost = 7 }

    /// <summary>Where a boot walk goes: to a lift's line, home to the lodge door, or to the door of the lunch lodge.</summary>
    public enum BootWalkGoal : byte { ToLine = 1, Home = 2, Lunch = 3 }

    /// <summary>Why a rider leaving its corral keeps the hidden way home (BootWalkRules.HomeGate). None = it walks home.</summary>
    public enum HomeRefuse : byte { None = 0, Off = 1, NotDay = 2, NoLodge = 3, NotInLine = 4, Hidden = 5, NoRoute = 6, Late = 7 }

    /// <summary>The first thing on the straight line that refused a route (the Mod.log line names it).</summary>
    public enum WalkBlock : byte { None = 0, Building = 1, Tower = 2, Water = 3, Grade = 4, Road = 5 }

    /// <summary>How a day rider's day ended (the home walk's exit paths, each counted: "0 home walks" is never silent).
    /// Line = StartLeaving from a corral; Top = at a lift top with no ski carrier (hidden run down, then the base); Base = a solo skier's
    /// run ending at a lift base; Party = a family released together at its base; RunEnd = released where its run ended (no lift base
    /// there, or the walk refused); Lunch = home from a lunch seat; Down = at the base after the ride down from a top.</summary>
    public enum HomeExit : byte { Line = 0, Top = 1, Base = 2, Party = 3, RunEnd = 4, Lunch = 5, Down = 6 }

    public static class BootWalkRules
    {
        /// <summary>Whether a standing body still blends the walk clip of a boot walk that is over (SkiRiderComposeSystem's WalkJob set it).
        /// The game clears that blend only when it changes the body clip, and a walker and a rider in line stand on the same one.</summary>
        public static bool WalkLeft(short body, short nextBody, short blend, short walk) => walk >= 0 && blend == walk && body != walk && nextBody == -1;

        /// <summary>A rider still inside its lodge (its walk to the line planned, <paramref name="walkPlanned"/>, and its hidden walk not
        /// over, !<paramref name="ready"/>) whose lift closed for riders (<paramref name="liftClosed"/>: the player's Close, a blocked top,
        /// its area closed; a timed wait is no close) never walks out to it: the line pass turns it to another lift or home now, as it does
        /// a rider standing in that line. Before, it walked to the closed lift ("On the way 41" after a summer tram closed) and turned back
        /// only at the corral. A rider already out of the door walks on to the corral and turns there.</summary>
        public static bool TurnsBackInLodge(bool walkPlanned, bool ready, bool liftClosed) => walkPlanned && !ready && liftClosed;

        /// <summary>One row of the bridge op's "facing" report (skier walk) as JSON text. A format spec next to a closing brace
        /// in an interpolated string ({w:F2}}}) is read as the format "F2}" and writes those letters into the JSON, so every number
        /// goes through one invariant formatter here, and a number that is not finite is written as 0.</summary>
        public static string FacingRowJson(string body, bool home, int board, float carrierYaw, float bodyOff, float gearOff, int activity,
            int body0, int body0I, int body1, float w)
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            string N(float v, string f) => (float.IsNaN(v) || float.IsInfinity(v) ? 0f : v).ToString(f, ci);
            return "{\"body\":\"" + body + "\",\"home\":" + (home ? "true" : "false") + ",\"board\":" + board.ToString(ci) +
                ",\"carrierYaw\":" + N(carrierYaw, "F0") + ",\"bodyOff\":" + N(bodyOff, "F0") + ",\"gearOff\":" + N(gearOff, "F0") +
                ",\"activity\":" + activity.ToString(ci) + ",\"body0\":" + body0.ToString(ci) + ",\"body0I\":" + body0I.ToString(ci) +
                ",\"body1\":" + body1.ToString(ci) + ",\"w\":" + N(w, "F2") + "}";
        }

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

        /// <summary>A car parking building whose meshes stand no higher than this (m above its origin) is a surface lot: walkers cross it
        /// (a lodge beyond its lot keeps its visible walk to the line). A garage is taller and stays an obstacle,
        /// and so does a lodge whose parking extension gives it CarParkingFacility too (its own meshes are tall).</summary>
        public const float LotWalkTopM = 3f;

        /// <summary>Whether a building is walked across, not around: a car parking facility with known meshes at most LotWalkTopM
        /// tall.</summary>
        public static bool WalkableBuilding(bool carParking, bool meshKnown, float meshTopM) =>
            carParking && meshKnown && meshTopM <= LotWalkTopM;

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

        /// <summary>The turn allowed around a building's corner when no gentle route and no road crossing exists (deg): a walker who turns
        /// sharply at a corner is better than one who vanishes. A curb point allows more (CrossTurnDeg).</summary>
        public const float SharpTurnDeg = 90f;

        /// <summary>A short walk may detour this much more than MaxDetourShare allows (m): around one building beside a lift, a
        /// 56 m walk may come out 90 m. The timing gate (TimingOk, EndsBy) still keeps every shown walk within 5 % of the hidden one.</summary>
        public const float DetourAllowanceM = 40f;

        /// <summary>An obstacle corner waypoint stands this far past the (grown) corner on both axes (m), so a leg along the face
        /// passes it clear.</summary>
        public const float CornerPadM = 0.5f;

        /// <summary>Corner waypoints tried per route, the nearest to the straight line first (bounds the two-corner search).</summary>
        public const int MaxCornerWaypoints = 48;

        /// <summary>No waypoint (grid or corner) lies farther than this from the straight line (m): the largest grid offset. The
        /// system collects obstacles around the line with more than this margin, so every leg of a route stays among known obstacles.</summary>
        public const float MaxAsideM = 50f;

        /// <summary>The longest route (m) allowed for a straight line of <paramref name="straightM"/>: MaxDetourShare x it or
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

        /// <summary>Route builds per simulation frame (the first intercept after a load and the season-end lift closing ask for every pair at once).
        /// A lift-list change
        /// (LiftsRevision) or the first intercept asks for every lodge / base pair at once; each build collects obstacles and roads, waits
        /// for the water surface and runs the detour search. Past the budget the ask gets no route this frame (RouteAsk.Later): the rider
        /// takes the hidden walk, as any pair without a route does, and a later ask builds it.</summary>
        public const int RouteBuildsPerFrame = 1;

        /// <summary>A walk plan that found no route (mostly a route still being built: RouteOf answers Later, one build per frame) asks
        /// again at later line passes, at most WalkPlanRetries times, while the hidden walk still lasts (without it, one deferred
        /// build keeps the first walks of the day hidden).</summary>
        public const int WalkPlanRetries = 6;

        /// <summary>Whether a walk plan with no route asks again: tries left and hidden time left (<paramref name="hiddenLeft"/> frames).</summary>
        public static bool RetryWalkPlan(int triesSoFar, uint hiddenLeft) => triesSoFar < WalkPlanRetries && hiddenLeft > 0u;

        /// <summary>Route work per simulation frame (ms):
        /// the collection and the plan steps of the build under way, all asks and the carrier system's own step together. A build that
        /// needs more goes on in the next frames (its leg verdicts kept: LegMemo); a step always does one unit (one stage or one leg).</summary>
        public const double RouteStepMs = 1.5;

        /// <summary>A unit of route work whose last measured cost is <paramref name="unitTicks"/> may start at <paramref name="now"/> only when it
        /// ends before <paramref name="end"/> (all Stopwatch ticks; end 0: no limit). A step's first unit always runs (the build moves on).</summary>
        public static bool UnitFits(long now, long unitTicks, long end) => end == 0L || now + Math.Max(0L, unitTicks) < end;

        /// <summary>What RouteOf does with an ask. Fresh: the kept route. Build: build it now. Stale: the kept route although its
        /// RouteKeepFrames ran out (the budget is spent; only its age is stale, the lift list is the same). Later: no route this frame.
        /// <paramref name="force"/>: the load's walker adoption (once per walker; a refusal would cut its walk short).</summary>
        public enum RouteAsk : byte { Fresh = 0, Build = 1, Stale = 2, Later = 3 }

        public static RouteAsk AskRoute(bool kept, bool sameLifts, bool young, int builtThisFrame, bool force)
        {
            if (kept && sameLifts && young)
                return RouteAsk.Fresh;
            if (force || builtThisFrame < RouteBuildsPerFrame)
                return RouteAsk.Build;
            return kept && sameLifts ? RouteAsk.Stale : RouteAsk.Later;
        }

        /// <summary>Lanes across the route (m): family members walk side by side, solo walkers spread by their hash.</summary>
        public static readonly float[] LaneOffsetsM = { 0f, 0.7f, -0.7f, 1.4f, -1.4f };

        /// <summary>The lane offset shrinks to 0 over this distance before the end (m): a family joins the line (or enters the lodge door) in
        /// single file.</summary>
        public const float LaneTaperM = 4f;

        /// <summary>The lane offset grows from 0 over
        /// this distance after the start (m), so a party fans out side by side within two steps of the door instead of four meters.</summary>
        public const float LaneTaperInM = 1.5f;

        /// <summary>Walkers that start from one door (a lodge to the line, a corral home) on one lane start at least this many seconds
        /// apart (sim seconds, FramesPerSecond). A party takes one lane per member and starts together, side by side.</summary>
        public const float StartGapS = 1.5f;

        /// <summary>The start delay (frames) of a walker on a lane whose last start from this door was at <paramref name="lastStart"/>
        /// (<paramref name="any"/> false: none yet; a later start already queued counts from its own frame): 0 when StartGapS has passed,
        /// else the rest of the gap (wrap-safe).</summary>
        public static uint StartDelayFrames(uint now, uint lastStart, bool any)
        {
            if (!any)
                return 0u;
            int gap = (int)math.ceil(StartGapS * SkiLiftDayRules.FramesPerSecond);
            int need = (int)(lastStart - now) + gap;
            return need > 0 ? (uint)need : 0u;
        }

        /// <summary>The walk's first s (m): a start <paramref name="delayFrames"/> from now at <paramref name="pace"/> stands at
        /// -delay x pace (PoseAt poses it at the door; the walk clip starts at s 0).</summary>
        public static float StartS(uint delayFrames, float pace) => -(delayFrames / (float)SkiLiftDayRules.FramesPerSecond) * pace;

        /// <summary>The lane key of a lane offset (one start slot per lane and door).</summary>
        public static int LaneKey(float lane) => (int)math.round(lane * 10f);

        // ------------------------------------------------------------ the carry (the gear entity in the body frame)

        /// <summary>An adult's right shoulder top in the body frame (x right, y up, z forward), m: the point the carried skis rest on, and
        /// the head (a sphere) they pass. Estimates from adult proportions: the acromion, half a 0.38-0.40 m shoulder breadth out, where a
        /// real carry rests the skis beside the head (shoulder height ~0.81 x a 1.77 m stature, the shoulder line falling from the neck);
        /// UNVERIFIED against the vanilla walk clip's joints (no clip data in the repo). A rest at x 0.15, 4 cm
        /// beside the side of the head, reads as passing through the head from the front and the quarter views.</summary>
        public static readonly float3 ShoulderTop = new float3(0.19f, 1.43f, 0f), HeadCenter = new float3(0f, 1.63f, 0.03f);
        public const float HeadR = 0.09f;   // an adult head breadth ~0.155 m, plus hair
        /// <summary>The head-and-neck capsule the carried gear clears (people/CARRY-HEAD): from the neck's base on the shoulder line to the
        /// head's center, HeadR thick, scaled with the body (CarryScale).</summary>
        public static readonly float3 NeckBase = new float3(0f, 1.45f, 0f);
        /// <summary>The least gap between the carried gear and the head-and-neck capsule, m at adult scale.</summary>
        public const float CarryHeadGapM = 0.05f;

        /// <summary>Skis on the right shoulder (the real carry): the pair on edge, resting on the shoulder top along the walk, the bindings
        /// (the mesh origin) SkisCarryBackM behind it, the tips forward and down SkisCarryPitchDeg (a ski hangs nose-heavy from the
        /// shoulder). The roll is -90 deg, so the top sheet (the worn color, the bindings) faces outward (+x). The worn pair's base is
        /// fixed black (SKIS-POLES-ASSET-SPEC: `ski_black`); a roll of +90 would turn that base outward, the face every side camera sees.
        /// The vanilla walk clip swings both arms (ActivityType has no carry clip), so no hand holds the front: the bundle rests on the
        /// shoulder alone. Nose down: from the raised camera of the game a pair 18 deg down projects near level and a walker seen from
        /// the side or a quarter reads as carrying it across the shoulders (wings). 30 deg puts the tips at chest height ahead and
        /// the tails towering behind the head; 20 deg is a relaxed real carry: tips ahead at about
        /// elbow height, tails level with the head behind. The wider rest (ShoulderTop x 0.19) keeps the wings reading away.</summary>
        public const float SkisCarryPitchDeg = 20f, SkisCarryRollDeg = -90f, SkisCarryBackM = 0.14f;
        /// <summary>The bundle's half height on edge, m: a ski's widest half width (RiderGearRules.SkiHalfWidthM).</summary>
        public const float SkisCarryHalfM = 0.0637f;
        /// <summary>The carry offset in the body frame: the bundle's lower edge touches ShoulderTop where it crosses the shoulder (z of
        /// ShoulderTop), over the shoulder's x (SkisCarryContact pins it).</summary>
        public static readonly float3 SkisCarryOffset = SkisRestOffset();

        private static float3 SkisRestOffset()
        {
            float p = math.radians(SkisCarryPitchDeg);
            // the lower edge: origin + s x the long axis (0, -sin p, cos p) + the half height x (0, -cos p, -sin p); it reaches the
            // shoulder's z at s = (back + half x sin p) / cos p
            float s = (SkisCarryBackM + SkisCarryHalfM * math.sin(p)) / math.cos(p);
            float y = ShoulderTop.y + s * math.sin(p) + SkisCarryHalfM * math.cos(p);
            return new float3(ShoulderTop.x, y, ShoulderTop.z - SkisCarryBackM);
        }

        /// <summary>The carried bundle's lower edge height at body z <paramref name="z"/> (the carry pose at scale 1), m.</summary>
        public static float SkisCarryEdgeY(float z)
        {
            quaternion r = CarryRotation(false, 0f);
            float3 axis = math.mul(r, new float3(0f, 0f, 1f));
            float3 down = math.mul(r, new float3(1f, 0f, 0f));   // the ski's width (mesh x) turned on edge: -y before the pitch
            if (down.y > 0f)
                down = -down;
            float3 edge0 = SkisCarryOffset + down * SkisCarryHalfM;
            float s = (z - edge0.z) / axis.z;
            return edge0.y + s * axis.y;
        }

        /// <summary>The least gap, m, between the carried skis (the bundle at its rest, a box SkiTailM..SkiTipM long, 2 x SkisCarryHalfM
        /// tall on edge, two skis and the clamp gap thick) and the head-and-neck capsule (NeckBase to HeadCenter, HeadR) of a body of
        /// size <paramref name="scale"/> (CarryScale: the carry offset and the body scale, the gear mesh does not). Sampled every 1 cm
        /// along the bundle, 9 x 3 across its section.</summary>
        public static float CarryHeadGap(float scale)
        {
            quaternion r = CarryRotation(false, 0f);
            float3 axis = math.mul(r, new float3(0f, 0f, 1f)), across = math.mul(r, new float3(1f, 0f, 0f)), thick = math.mul(r, new float3(0f, 1f, 0f));
            float3 off = SkisCarryOffset * scale, a = NeckBase * scale, b = HeadCenter * scale;
            float half = CarryBundleGapM * 0.5f + RiderGearRules.SkiThickM, gap = float.MaxValue;
            for (float s = -RiderGearRules.SkiTailM; s <= RiderGearRules.SkiTipM + 1e-4f; s += 0.01f)
                for (int w = -4; w <= 4; w++)
                    for (int t = -1; t <= 1; t++)
                    {
                        float3 p = off + axis * s + across * (w / 4f * SkisCarryHalfM) + thick * (t * half);
                        float3 ab = b - a;
                        float u = math.saturate(math.dot(p - a, ab) / math.dot(ab, ab));
                        gap = math.min(gap, math.distance(p, a + ab * u) - HeadR * scale);
                    }
            return gap;
        }

        /// <summary>A snowboard under the right arm: on edge, nose forward and a little down, at hip height. Top sheet outward, as the
        /// skis.</summary>
        public static readonly float3 BoardCarryOffset = new float3(0.3f, 0.95f, 0.05f);
        public const float BoardCarryPitchDeg = 12f, BoardCarryRollDeg = -90f;

        /// <summary>The carry bundle (prefab SkiSkierSkisCarry, the pair clamped base to base). The gap between the two bases in the mesh
        /// (assets/blender/skier_gear.py SKI_BUNDLE_GAP, LiftBatch BW-14b reads it), and the owner's limit for "skis together". Roll and pitch
        /// are the shoulder carry's: the bundle's thickness is the mesh y axis, so the roll puts one top sheet outward (+x) and the other
        /// toward the body (-x), and the pair reads as one bundle over the shoulder.</summary>
        public const float CarryBundleGapM = 0.002f, CarryBundleLimitM = 0.05f;

        /// <summary>The gear's top-sheet normal (mesh +y) in the body frame under the carry: outward (+x, away from the body) for every
        /// carry. LiftBatch BW-14 pins it.</summary>
        public static float3 CarryTopNormal(bool board, float meshYawRad) =>
            math.mul(CarryRotation(board, meshYawRad), new float3(0f, 1f, 0f));

        /// <summary>The gear's rotation in the body frame: rolled on edge, then pitched nose-down (quaternion.RotateX: +z goes down).
        /// <paramref name="meshYawRad"/>: the board mesh's own yaw against the ski frame (SkiCarrierRules.BoardMeshYawRad), 0 for skis.</summary>
        public static quaternion CarryRotation(bool board, float meshYawRad)
        {
            float pitch = math.radians(board ? BoardCarryPitchDeg : SkisCarryPitchDeg);
            float roll = math.radians(board ? BoardCarryRollDeg : SkisCarryRollDeg);
            return math.mul(quaternion.RotateX(pitch), math.mul(quaternion.RotateZ(roll), quaternion.RotateY(meshYawRad)));
        }

        public static float3 CarryOffset(bool board) => board ? BoardCarryOffset : SkisCarryOffset;

        /// <summary>The carry height by the citizen's age (vanilla CitizenAge: 0 child, 1 teen, 2 adult, 3 elderly): a child's shoulder is
        /// lower. An estimate from the vanilla body sizes; the slot judges it.</summary>
        public static float CarryScale(byte age) => age == 0 ? 0.7f : age == 1 ? 0.93f : 1f;

        // ------------------------------------------------------------ the corral end

        /// <summary>The route's corral point in the line anchor's frame (SkiLiftDayRules.CorralSlot: +z = the carriers' travel, +x = the
        /// corral's side): behind the middle of the corral's ApproachLanes-th lane, ApproachBackM farther back.</summary>
        public static float2 ApproachLocal(float sideM)
        {
            float step = SkiCustodyRules.SlotSpacingM;
            float2 lastLane = SkiLiftDayRules.CorralSlot((ApproachLanes - 1) * SkiLiftDayRules.LaneSlots, sideM, out _);
            return new float2(sideM + (SkiLiftDayRules.LaneSlots - 1) * step * 0.5f, lastLane.y - ApproachBackM);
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

        /// <summary>The frames an arrival taken at the lodge door stays out of its line: the straight walk's (<paramref name="straight"/>), or
        /// the route's from the door (<paramref name="routeM"/>, below 0 = none) when that is longer. Taken at the door, the straight walk is
        /// no longer than the route, and TimingOk would refuse to show nearly every walk around a corner.</summary>
        public static uint HiddenFor(uint straight, float routeM) =>
            routeM >= 0f && routeM <= MaxVisibleWalkM + DetourAllowanceM ? math.max(straight, WalkFrames(routeM)) : straight;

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

        /// <summary>The way home's start gate (SkiRiderSystem.TryHomeWalk), in its order: the hooks armed, a day rider, its lodge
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

        /// <summary>A building in plan from bounds in its own frame (x along <paramref name="right"/>, y along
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

        /// <summary>A walker from a save goes on along a route only this close to it (m): the lanes lie up to 1.4 m aside. The way from farther
        /// off to the route is not checked for buildings.</summary>
        public const float ResumeWithinM = 3f;

        /// <summary>Where a walker from a save at <paramref name="p"/> goes on along a lodge -> line route: the index of the next route point
        /// (<paramref name="count"/> = the line's tail), from the leg nearest it. -1 when it does not stand on this route.</summary>
        public static int ResumeLeg(float2[] pts, int count, float2 tail, float2 p)
        {
            int leg = -1;
            float best = ResumeWithinM;
            for (int i = 1; i <= count; i++)
            {
                float d = DistanceToSegment(p, pts[i - 1], i < count ? pts[i] : tail);
                if (d < best)
                {
                    best = d;
                    leg = i;
                }
            }
            return leg;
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

        /// <summary>PlanRoute without roads (the planner without roads; host tests and a world without roads near the line).</summary>
        public static WalkRoute PlanRoute(float2 start, float2 end, WalkBox[] boxes, int nBoxes, WalkCircle[] circles, int nCircles,
            Func<float2, float2, bool> legBlocked, float2[] pts, out int count, out float length) =>
            PlanRoute(start, end, boxes, nBoxes, circles, nCircles, null, 0, null, 0, legBlocked, pts, out count, out length);

        /// <summary>PlanCore with the roads as
        /// obstacles that allow a crossing. A leg may enter a roadway only to cross it (LegRoadsOk: both ends outside it, within CrossSkewDeg
        /// of a right angle). When the best plan without a crossing is not straight, the crossing search runs too (CrossingPlan: sidewalk to
        /// sidewalk at a right angle at the shortest place, or a vanilla crosswalk when its route is at most CrosswalkPreferM longer), and
        /// the shorter route wins. <paramref name="pts"/> needs at least 6 slots when roads or crosswalks are given.</summary>
        public static WalkRoute PlanRoute(float2 start, float2 end, WalkBox[] boxes, int nBoxes, WalkCircle[] circles, int nCircles,
            WalkRoad[] roads, int nRoads, WalkCrossing[] crossings, int nCrossings, Func<float2, float2, bool> legBlocked, float2[] pts,
            out int count, out float length) =>
            PlanRoute(start, end, boxes, nBoxes, circles, nCircles, roads, nRoads, crossings, nCrossings, legBlocked, pts, out count, out length, null);

        /// <summary>PlanRoute with the build's LegMemo (null: none). With a memo whose step ran out (memo.OutOfBudget after the
        /// call) the result is not a plan: the caller plans again in a later step with the same memo and the same inputs.</summary>
        public static WalkRoute PlanRoute(float2 start, float2 end, WalkBox[] boxes, int nBoxes, WalkCircle[] circles, int nCircles,
            WalkRoad[] roads, int nRoads, WalkCrossing[] crossings, int nCrossings, Func<float2, float2, bool> legBlocked, float2[] pts,
            out int count, out float length, LegMemo memo)
        {
            WalkRoute k = PlanCore(start, end, boxes, nBoxes, circles, nCircles, roads, nRoads, legBlocked, pts, out count, out length, memo);
            if (k == WalkRoute.Straight || k == WalkRoute.TooLong || Spent(memo))
                return k;   // Spent: not a plan, the caller throws it away
            float2[] cross = s_CrossPts;
            int cn = 0;
            float cl = 0f;
            if ((nRoads <= 0 && nCrossings <= 0) ||
                !CrossingPlan(start, end, boxes, nBoxes, circles, nCircles, roads, nRoads, crossings, nCrossings, legBlocked, cross, out cn, out cl, memo))
                return k == WalkRoute.Blocked && !Spent(memo)
                    ? SharpPlan(start, end, boxes, nBoxes, circles, nCircles, roads, nRoads, legBlocked, pts, out count, out length, memo)
                    : k;
            if (k == WalkRoute.Detour && length <= cl)
                return k;
            for (int i = 0; i < cn; i++)
                pts[i] = cross[i];
            count = cn;
            length = cl;
            return WalkRoute.Crossing;
        }

        // ------------------------------------------------------------ roads

        /// <summary>A leg may cross a roadway only this close to a right angle (deg off the road's normal).</summary>
        public const float CrossSkewDeg = 15f;

        /// <summary>The turn allowed at a curb point (deg): a walker on the sidewalk turns square to cross (MaxTurnDeg stays the limit
        /// everywhere else).</summary>
        public const float CrossTurnDeg = 120f;

        /// <summary>Crossing places along a road piece every this many meters.</summary>
        public const float CrossStepM = 4f;

        /// <summary>A vanilla crosswalk is taken when its route is at most this much longer (m) than the shortest crossing elsewhere.</summary>
        public const float CrosswalkPreferM = 25f;

        /// <summary>The roadway ends this far inside the sidewalk's middle (m): Half = Curb - SidewalkInsetM.</summary>
        public const float SidewalkInsetM = 0.5f;

        /// <summary>A road without a sidewalk: its crossing points stand this far outside its composition width (m).</summary>
        public const float NoSidewalkCurbM = 1f;

        /// <summary>A road edge's centerline is cut into straight pieces of at most this length (m).</summary>
        public const float RoadPieceM = 12f;

        /// <summary>The roadway half width and the crossing offset of a road edge: from the sidewalks' middle (the edge's innermost
        /// pedestrian lane offset, <paramref name="sidewalkM"/> > 0) or, with none, from the composition width.</summary>
        public static void RoadWidths(float compositionWidthM, float sidewalkM, out float half, out float curb)
        {
            if (sidewalkM > 1f && sidewalkM <= compositionWidthM * 0.5f + 0.01f)
            {
                curb = sidewalkM;
                half = math.max(0.5f, sidewalkM - SidewalkInsetM);
                return;
            }
            half = math.max(0.5f, compositionWidthM * 0.5f);
            curb = half + NoSidewalkCurbM;
        }

        /// <summary>The pieces of one road edge's centerline (a polyline of <paramref name="n"/> points), at most RoadPieceM each, written
        /// from <paramref name="at"/>; trimmed by <paramref name="trimStart"/> / <paramref name="trimEnd"/> meters at a junction (the
        /// crossing road's roadway, where the crosswalks stand). Returns the count written (stops at the array's end).</summary>
        public static int RoadPieces(float2[] line, int n, float half, float curb, float trimStart, float trimEnd, WalkRoad[] into, int at)
        {
            float total = 0f;
            for (int i = 1; i < n; i++)
                total += math.distance(line[i - 1], line[i]);
            float from = math.max(0f, trimStart), to = total - math.max(0f, trimEnd);
            if (to - from < 0.5f)
                return 0;
            int written = 0;
            float acc = 0f;
            for (int i = 1; i < n && at + written < into.Length; i++)
            {
                float2 a = line[i - 1], b = line[i];
                float l = math.distance(a, b);
                float s0 = math.max(acc, from), s1 = math.min(acc + l, to);
                if (l > 1e-4f && s1 - s0 > 1e-3f)
                {
                    float2 p0 = math.lerp(a, b, (s0 - acc) / l), p1 = math.lerp(a, b, (s1 - acc) / l);
                    int parts = math.max(1, (int)math.ceil((s1 - s0) / RoadPieceM));
                    for (int k = 0; k < parts && at + written < into.Length; k++)
                        into[at + written++] = new WalkRoad(math.lerp(p0, p1, k / (float)parts), math.lerp(p0, p1, (k + 1) / (float)parts), half, curb);
                }
                acc += l;
            }
            return written;
        }

        /// <summary>The leg's road rule: it enters no roadway, or crosses it: both ends outside and within CrossSkewDeg of a right angle.
        /// <paramref name="index"/> = the first piece it breaks (-1 when none).</summary>
        public static bool LegRoadsOk(float2 a, float2 b, WalkRoad[] roads, int nRoads, out int index)
        {
            index = -1;
            if (roads == null || nRoads <= 0)
                return true;
            float2 d = b - a;
            float len = math.length(d);
            float2 u = len > 1e-4f ? d / len : float2.zero;
            float maxAlong = math.sin(math.radians(CrossSkewDeg));
            for (int i = 0; i < nRoads; i++)
            {
                WalkBox s = roads[i].Strip;
                if (!SegmentHitsBox(a, b, s))
                    continue;
                // Curb 0: a highway, never crossed on foot
                if (roads[i].Curb <= 0f || len < 1e-4f || InBox(a, s) || InBox(b, s) || math.abs(math.dot(u, s.Forward)) > maxAlong)
                {
                    index = i;
                    return false;
                }
            }
            return true;
        }

        /// <summary>LegClear with the road rule (LegRoadsOk) first.</summary>
        public static bool LegClear(float2 a, float2 b, WalkBox[] boxes, int nBoxes, WalkCircle[] circles, int nCircles, WalkRoad[] roads, int nRoads,
            Func<float2, float2, bool> legBlocked) =>
            LegRoadsOk(a, b, roads, nRoads, out _) && LegClear(a, b, boxes, nBoxes, circles, nCircles, legBlocked);

        /// <summary>The plan distance between two segments (0 when they cross).</summary>
        public static float SegmentDistance(float2 a, float2 b, float2 c, float2 d)
        {
            float2 r = b - a, s = d - c;
            float den = r.x * s.y - r.y * s.x;
            if (math.abs(den) > 1e-9f)
            {
                float2 ca = c - a;
                float t = (ca.x * s.y - ca.y * s.x) / den, u = (ca.x * r.y - ca.y * r.x) / den;
                if (t >= 0f && t <= 1f && u >= 0f && u <= 1f)
                    return 0f;
            }
            return math.min(math.min(DistanceToSegment(a, c, d), DistanceToSegment(b, c, d)), math.min(DistanceToSegment(c, a, b), DistanceToSegment(d, a, b)));
        }

        /// <summary>The shortest route that crosses one road square or on a crosswalk: start, [a corner], c1, c2, [a corner], end. c1 /
        /// c2 are the curb points (the sidewalks' middle) on both sides at a crossing place every CrossStepM along each road piece within
        /// MaxAsideM of the line that has the start and the end on its two sides, or a crosswalk's ends. The crossing leg itself: square by
        /// construction (it still passes LegRoadsOk for every other road), a crosswalk's leg is vanilla's own and skips the road rule.
        /// Turns: at most CrossTurnDeg at c1 / c2, MaxTurnDeg at a corner; the whole within DetourCapM. A crosswalk route wins when it is at
        /// most CrosswalkPreferM longer than the best mid-block crossing. False when none.</summary>
        public static bool CrossingPlan(float2 start, float2 end, WalkBox[] boxes, int nBoxes, WalkCircle[] circles, int nCircles,
            WalkRoad[] roads, int nRoads, WalkCrossing[] crossings, int nCrossings, Func<float2, float2, bool> legBlocked, float2[] pts,
            out int count, out float length) =>
            CrossingPlan(start, end, boxes, nBoxes, circles, nCircles, roads, nRoads, crossings, nCrossings, legBlocked, pts, out count, out length, null);

        /// <summary>CrossingPlan with the build's LegMemo (null: none).</summary>
        public static bool CrossingPlan(float2 start, float2 end, WalkBox[] boxes, int nBoxes, WalkCircle[] circles, int nCircles,
            WalkRoad[] roads, int nRoads, WalkCrossing[] crossings, int nCrossings, Func<float2, float2, bool> legBlocked, float2[] pts,
            out int count, out float length, LegMemo memo)
        {
            count = 0;
            length = 0f;
            float straight = math.distance(start, end);
            float cap = DetourCapM(straight);
            int nCorners = CornerWaypoints(start, end, cap, boxes, nBoxes, s_Corners);
            var ctx = new CrossCtx
            {
                Start = start, End = end, Boxes = boxes, NBoxes = nBoxes, Circles = circles, NCircles = nCircles, Roads = roads, NRoads = nRoads,
                Blocked = legBlocked, Corners = s_Corners, NCorners = nCorners, Cap = cap, Memo = memo,
            };
            float bestMid = float.MaxValue, bestX = float.MaxValue;
            float2[] mid = s_CrossMid, xw = s_CrossX;
            int nMid = 0, nX = 0;
            for (int pass = 0; pass < 2; pass++)   // pass 0: straight sub-legs only; pass 1 (none found): one corner on either side
            {
                ctx.Corner = pass == 1;
                for (int i = 0; i < nRoads && !Spent(memo); i++)
                {
                    WalkRoad r = roads[i];
                    float2 d = r.B - r.A;
                    float plen = math.length(d);
                    if (plen < 1e-3f || r.Curb <= 0f || SegmentDistance(r.A, r.B, start, end) > MaxAsideM)
                        continue;
                    float2 f = d / plen, nrm = new float2(f.y, -f.x);
                    int steps = math.max(1, (int)math.ceil(plen / CrossStepM));
                    for (int k = 0; k <= steps; k++)
                    {
                        float2 c = r.A + f * (plen * k / steps);
                        float ss = math.dot(start - c, nrm), se = math.dot(end - c, nrm);
                        if (ss * se >= 0f)
                            continue;   // this road does not run between the start and the end here
                        float2 c1 = c + nrm * (math.sign(ss) * r.Curb), c2 = c + nrm * (math.sign(se) * r.Curb);
                        TryCrossing(ref ctx, c1, c2, false, mid, ref nMid, ref bestMid);
                    }
                }
                for (int i = 0; i < nCrossings && !Spent(memo); i++)
                {
                    WalkCrossing x = crossings[i];
                    bool aFirst = math.distance(start, x.A) + math.distance(x.B, end) <= math.distance(start, x.B) + math.distance(x.A, end);
                    TryCrossing(ref ctx, aFirst ? x.A : x.B, aFirst ? x.B : x.A, true, xw, ref nX, ref bestX);
                }
                if (nMid > 0 || nX > 0 || Spent(memo))
                    break;
            }
            if (nMid == 0 && nX == 0)
                return false;
            bool useX = nX > 0 && (nMid == 0 || bestX <= bestMid + CrosswalkPreferM);
            float2[] src = useX ? xw : mid;
            count = useX ? nX : nMid;
            length = useX ? bestX : bestMid;
            for (int i = 0; i < count; i++)
                pts[i] = src[i];
            return true;
        }

        private struct CrossCtx
        {
            public float2 Start, End;
            public WalkBox[] Boxes;
            public int NBoxes;
            public WalkCircle[] Circles;
            public int NCircles;
            public WalkRoad[] Roads;
            public int NRoads;
            public Func<float2, float2, bool> Blocked;
            public float2[] Corners;
            public int NCorners;
            public float Cap;
            public bool Corner;
            public LegMemo Memo;
        }

        /// <summary>One crossing c1 -> c2 between ctx.Start and ctx.End: the best sub-route on each side (straight, or with ctx.Corner one
        /// corner waypoint), kept in <paramref name="best"/> when shorter.</summary>
        private static void TryCrossing(ref CrossCtx ctx, float2 c1, float2 c2, bool crosswalk, float2[] best, ref int bestN, ref float bestLen)
        {
            float cross = math.distance(c1, c2);
            float lower = math.distance(ctx.Start, c1) + cross + math.distance(c2, ctx.End);
            if (lower >= bestLen || lower > ctx.Cap)
                return;
            bool crossOk = crosswalk
                ? Leg(ctx.Memo, c1, c2, ctx.Boxes, ctx.NBoxes, ctx.Circles, ctx.NCircles, null, 0, ctx.Blocked)
                : Leg(ctx.Memo, c1, c2, ctx.Boxes, ctx.NBoxes, ctx.Circles, ctx.NCircles, ctx.Roads, ctx.NRoads, ctx.Blocked);
            if (!crossOk)
                return;
            if (!SubRoute(ref ctx, ctx.Start, c1, c2, true, out bool w1, out float2 p1, out float l1))
                return;
            if (l1 + cross + math.distance(c2, ctx.End) >= bestLen)
                return;
            if (!SubRoute(ref ctx, ctx.End, c2, c1, false, out bool w2, out float2 p2, out float l2))
                return;
            float len = l1 + cross + l2;
            if (len >= bestLen || len > ctx.Cap)
                return;
            int n = 0;
            best[n++] = ctx.Start;
            if (w1)
                best[n++] = p1;
            best[n++] = c1;
            best[n++] = c2;
            if (w2)
                best[n++] = p2;
            best[n++] = ctx.End;
            bestN = n;
            bestLen = len;
        }

        /// <summary>The shortest clear way between <paramref name="far"/> (the route's start or end) and the curb point
        /// <paramref name="curb"/> whose other curb point is <paramref name="other"/>: straight, else (ctx.Corner) through one corner
        /// waypoint. <paramref name="outbound"/>: walked far -> curb (the start side), else curb -> far. The turn at the curb point is at
        /// most CrossTurnDeg, at the corner MaxTurnDeg.</summary>
        private static bool SubRoute(ref CrossCtx ctx, float2 far, float2 curb, float2 other, bool outbound, out bool via, out float2 w, out float len)
        {
            via = false;
            w = default;
            len = float.MaxValue;
            float2 a0 = outbound ? far : curb, a1 = outbound ? curb : far;
            float turn = outbound ? TurnDeg(far, curb, other) : TurnDeg(other, curb, far);
            if (turn <= CrossTurnDeg && Leg(ctx.Memo, a0, a1, ctx.Boxes, ctx.NBoxes, ctx.Circles, ctx.NCircles, ctx.Roads, ctx.NRoads, ctx.Blocked))
            {
                len = math.distance(far, curb);
                return true;
            }
            if (!ctx.Corner)
                return false;
            for (int i = 0; i < ctx.NCorners; i++)
            {
                float2 c = ctx.Corners[i];
                float l = math.distance(far, c) + math.distance(c, curb);
                if (l >= len)
                    continue;
                float tc = outbound ? TurnDeg(c, curb, other) : TurnDeg(other, curb, c);
                float tw = outbound ? TurnDeg(far, c, curb) : TurnDeg(curb, c, far);
                if (tc > CrossTurnDeg || tw > MaxTurnDeg)
                    continue;
                // The leg at the far end (start -> c or c -> end, the same for every crossing) first: the memo answers it
                bool farClear = outbound
                    ? Leg(ctx.Memo, far, c, ctx.Boxes, ctx.NBoxes, ctx.Circles, ctx.NCircles, ctx.Roads, ctx.NRoads, ctx.Blocked)
                    : Leg(ctx.Memo, c, far, ctx.Boxes, ctx.NBoxes, ctx.Circles, ctx.NCircles, ctx.Roads, ctx.NRoads, ctx.Blocked);
                if (!farClear || (outbound
                        ? !Leg(ctx.Memo, c, curb, ctx.Boxes, ctx.NBoxes, ctx.Circles, ctx.NCircles, ctx.Roads, ctx.NRoads, ctx.Blocked)
                        : !Leg(ctx.Memo, curb, c, ctx.Boxes, ctx.NBoxes, ctx.Circles, ctx.NCircles, ctx.Roads, ctx.NRoads, ctx.Blocked)))
                    continue;
                len = l;
                w = c;
                via = true;
            }
            return via;
        }

        private static readonly float2[] s_CrossPts = new float2[8], s_CrossMid = new float2[8], s_CrossX = new float2[8];

        /// <summary>Plans the route from <paramref name="start"/> (the lodge door) to <paramref name="end"/> (the corral point): the straight
        /// line when it is clear, else the shortest clear detour through one waypoint (DetourShares x DetourOffsetsM, both sides, or an
        /// obstacle corner) or two (a bypass on one side at a PairShares pair, any two offsets; or two obstacle corners), each turn at most
        /// MaxTurnDeg and the whole at most DetourCapM of the straight line. Clear: no leg crosses a box or a circle and
        /// <paramref name="legBlocked"/> (water, grade; null = none) passes every leg. A start or end inside an obstacle makes that obstacle
        /// the caller's to drop (it is never avoidable). The route goes to <paramref name="pts"/> (at least 4 slots), its point count to
        /// <paramref name="count"/>, its length to <paramref name="length"/>.</summary>
        private static WalkRoute PlanCore(float2 start, float2 end, WalkBox[] boxes, int nBoxes, WalkCircle[] circles, int nCircles,
            WalkRoad[] roads, int nRoads, Func<float2, float2, bool> legBlocked, float2[] pts, out int count, out float length, LegMemo memo)
        {
            count = 0;
            length = 0f;
            float straight = math.distance(start, end);
            if (straight > MaxVisibleWalkM)
                return WalkRoute.TooLong;
            if (Leg(memo, start, end, boxes, nBoxes, circles, nCircles, roads, nRoads, legBlocked))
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
            // Around a building's corner first (the natural way round), then the offset grid
            float2[] corners = s_Corners;
            int nCorners = CornerWaypoints(start, end, cap, boxes, nBoxes, corners);
            CornerSearch(start, end, cap, MaxTurnDeg, corners, nCorners, boxes, nBoxes, circles, nCircles, roads, nRoads, legBlocked, memo,
                         ref best, ref b1, ref b2, ref bestN);
            if (Spent(memo))
                return WalkRoute.Blocked;   // Not a plan (memo.OutOfBudget): the caller throws it away
            // one waypoint
            foreach (float share in DetourShares)
                foreach (float off in DetourOffsetsM)
                    for (int sgn = -1; sgn <= 1; sgn += 2)
                    {
                        float2 w = start + dir * (straight * share) + side * (off * sgn);
                        float len = math.distance(start, w) + math.distance(w, end);
                        if (len >= best || len > cap || TurnDeg(start, w, end) > MaxTurnDeg)
                            continue;
                        if (!Leg(memo, start, w, boxes, nBoxes, circles, nCircles, roads, nRoads, legBlocked) ||
                            !Leg(memo, w, end, boxes, nBoxes, circles, nCircles, roads, nRoads, legBlocked))
                            continue;
                        best = len;
                        b1 = w;
                        bestN = 1;
                    }
            if (Spent(memo))
                return WalkRoute.Blocked;
            // two waypoints on one side: a bypass (any two offsets at a pair of shares), around one long lot or two in a row
            for (int pair = 0; pair < PairShares.Length && !Spent(memo); pair += 2)
                foreach (float off1 in DetourOffsetsM)
                    foreach (float off2 in DetourOffsetsM)
                        for (int sgn = -1; sgn <= 1; sgn += 2)
                        {
                            float2 w1 = start + dir * (straight * PairShares[pair]) + side * (off1 * sgn);
                            float2 w2 = start + dir * (straight * PairShares[pair + 1]) + side * (off2 * sgn);
                            float len = math.distance(start, w1) + math.distance(w1, w2) + math.distance(w2, end);
                            if (len >= best || len > cap || TurnDeg(start, w1, w2) > MaxTurnDeg || TurnDeg(w1, w2, end) > MaxTurnDeg)
                                continue;
                            if (!Leg(memo, start, w1, boxes, nBoxes, circles, nCircles, roads, nRoads, legBlocked) ||
                                !Leg(memo, w2, end, boxes, nBoxes, circles, nCircles, roads, nRoads, legBlocked) ||
                                !Leg(memo, w1, w2, boxes, nBoxes, circles, nCircles, roads, nRoads, legBlocked))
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

        /// <summary>The shortest clear way through one or two of the corner waypoints, each turn at most <paramref name="maxTurn"/>, shorter than
        /// <paramref name="best"/>.</summary>
        private static void CornerSearch(float2 start, float2 end, float cap, float maxTurn, float2[] corners, int nCorners, WalkBox[] boxes, int nBoxes,
            WalkCircle[] circles, int nCircles, WalkRoad[] roads, int nRoads, Func<float2, float2, bool> legBlocked, LegMemo memo, ref float best,
            ref float2 b1, ref float2 b2, ref int bestN)
        {
            for (int i = 0; i < nCorners && !Spent(memo); i++)
            {
                float2 w = corners[i];
                float len = math.distance(start, w) + math.distance(w, end);
                if (len >= best || len > cap || TurnDeg(start, w, end) > maxTurn)
                    continue;
                if (!Leg(memo, start, w, boxes, nBoxes, circles, nCircles, roads, nRoads, legBlocked) || !Leg(memo, w, end, boxes, nBoxes, circles, nCircles, roads, nRoads, legBlocked))
                    continue;
                best = len;
                b1 = w;
                bestN = 1;
            }
            for (int i = 0; i < nCorners && !Spent(memo); i++)
            {
                float2 w1 = corners[i];
                float l1 = math.distance(start, w1);
                for (int j = 0; j < nCorners; j++)
                {
                    if (j == i)
                        continue;
                    float2 w2 = corners[j];
                    float len = l1 + math.distance(w1, w2) + math.distance(w2, end);
                    if (len >= best || len > cap || TurnDeg(start, w1, w2) > maxTurn || TurnDeg(w1, w2, end) > maxTurn)
                        continue;
                    // The two end legs (kept by the memo across the pairs) before the middle one
                    if (!Leg(memo, start, w1, boxes, nBoxes, circles, nCircles, roads, nRoads, legBlocked) ||
                        !Leg(memo, w2, end, boxes, nBoxes, circles, nCircles, roads, nRoads, legBlocked) ||
                        !Leg(memo, w1, w2, boxes, nBoxes, circles, nCircles, roads, nRoads, legBlocked))
                        continue;
                    best = len;
                    b1 = w1;
                    b2 = w2;
                    bestN = 2;
                }
            }
        }

        /// <summary>The last search, only when everything gentler found no route: around the corners with turns up to SharpTurnDeg, within the
        /// same cap and past the same obstacles. A lift base close to its lodge stands across the way to its own line, and the short
        /// way around it turns by 64 to 82 deg.</summary>
        private static WalkRoute SharpPlan(float2 start, float2 end, WalkBox[] boxes, int nBoxes, WalkCircle[] circles, int nCircles,
            WalkRoad[] roads, int nRoads, Func<float2, float2, bool> legBlocked, float2[] pts, out int count, out float length, LegMemo memo)
        {
            count = 0;
            length = 0f;
            float cap = DetourCapM(math.distance(start, end)), best = float.MaxValue;
            float2 b1 = default, b2 = default;
            int bestN = 0;
            int nCorners = CornerWaypoints(start, end, cap, boxes, nBoxes, s_Corners);
            CornerSearch(start, end, cap, SharpTurnDeg, s_Corners, nCorners, boxes, nBoxes, circles, nCircles, roads, nRoads, legBlocked, memo,
                         ref best, ref b1, ref b2, ref bestN);
            if (bestN == 0 || Spent(memo))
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

        /// <summary>The step of <paramref name="memo"/> ran out (its plan is thrown away): the search stops enumerating.</summary>
        private static bool Spent(LegMemo memo) => memo != null && memo.OutOfBudget;

        /// <summary>LegClear through the build's memo: a kept verdict when the leg was tested before in this build, else the test
        /// (kept); past the step budget false without a test (the caller throws the step's plan away: memo.OutOfBudget). Roads null or 0:
        /// the leg without the road rule. Null memo: LegClear.</summary>
        private static bool Leg(LegMemo memo, float2 a, float2 b, WalkBox[] boxes, int nBoxes, WalkCircle[] circles, int nCircles,
            WalkRoad[] roads, int nRoads, Func<float2, float2, bool> legBlocked)
        {
            if (memo == null)
                return LegClear(a, b, boxes, nBoxes, circles, nCircles, roads, nRoads, legBlocked);
            if (memo.OutOfBudget)
                return false;   // The step's plan is thrown away: no lookups, no tests after the budget
            var key = new LegKey(a, b, roads != null && nRoads > 0);
            if (memo.TryGet(key, out bool clear))
                return clear;
            if (!memo.MayCompute())
                return false;
            clear = LegClear(a, b, boxes, nBoxes, circles, nCircles, roads, nRoads, legBlocked);
            memo.Put(key, clear);
            return clear;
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

        /// <summary>The corner waypoints of the boxes: each corner pushed CornerPadM past the box on both of its axes, kept when a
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

        /// <summary>What the leg a-b crosses first (the obstacle nearest <paramref name="a"/> along it): a box (Building, its index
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
        /// lane (to the right of the heading; grown over LaneTaperInM after the start, shrunk over LaneTaperM before the end). The heading
        /// turns smoothly over CornerBlendM before and after each waypoint. An s below 0 (a staggered start waiting at the door) poses
        /// at the start.</summary>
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
            float lane = path.Lane * math.saturate(s / LaneTaperInM) * math.saturate((path.Length - s) / LaneTaperM);
            position = math.lerp(a, b, t) + new float2(h.y, -h.x) * lane;
        }
    }
}
