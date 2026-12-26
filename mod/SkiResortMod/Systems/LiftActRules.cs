// One lift as somebody asks for it: a lift type, the two spots its stations take, the stations that stand already. The lift build queue
// builds an order for the Resort Planner, the lift tool plans and prices the same thing under the cursor. Pure: no World.
// LiftOrder: the order. LiftActRules: its price, the station poses of a drawn line, what a failed build leaves. LiftLivePace: when the
// line under the cursor is planned again. LiftStartRules: how the first station stands before there is a line. LiftBatch LA-1..LA-15.

using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>A whole lift to build. The spots are lot centers (StationAlign.PoseLift). Null type rows = the type cannot be built.</summary>
    public sealed class LiftOrder
    {
        public readonly string Name;
        public readonly LiftTypeDef Type;
        public readonly StationDef BaseDef, TopDef;
        public readonly float2 Bottom, Top;
        /// <summary>What the whole lift costs about, stations that stand already included.</summary>
        public readonly long Cost;

        public LiftOrder(string name, LiftTypeDef type, float2 bottom, float2 top, long cost)
        {
            Name = name;
            Type = type;
            BaseDef = type != null ? SkiCatalog.StationOf(type.Index, StationRole.Base) : null;
            TopDef = type != null ? SkiCatalog.StationOf(type.Index, StationRole.Top) : null;
            Bottom = bottom;
            Top = top;
            Cost = cost;
        }

        public bool Known => Type != null && BaseDef != null && TopDef != null;

        /// <summary>What the city still pays when one or both stations stand already.</summary>
        public long StillToPay(bool hasBase, bool hasTop) =>
            Type == null ? 0L : Math.Max(0L, Cost - (hasBase ? Type.StationCostBase : 0) - (hasTop ? Type.StationCostTop : 0));

        public StationAlign.LiftPose Pose() => StationAlign.PoseLift(Bottom, Top, BaseDef, TopDef);

        /// <summary>The order of a line drawn from stub to stub: its stations stand as LiftActRules.PoseFromTips says.</summary>
        public static LiftOrder FromTips(string name, LiftTypeDef type, float2 baseTip, float2 topTip, long cost)
        {
            if (type == null || !LiftActRules.SpotsOf(baseTip, topTip, SkiCatalog.StationOf(type.Index, StationRole.Base),
                                                      SkiCatalog.StationOf(type.Index, StationRole.Top), out float2 bottom, out float2 top))
                return new LiftOrder(name, type, baseTip, topTip, cost);
            return new LiftOrder(name, type, bottom, top, cost);
        }
    }

    /// <summary>The tool in hand when an act wants to take it: the default tool or none, the station placer, the lift tool, any other tool.</summary>
    public enum ActTool : byte { Free, Placer, LiftTool, Other }

    /// <summary>What an act needs the tool for. Top = the top station after a base of its own.</summary>
    public enum ActTake : byte { FirstStation, Top, Line, Reopen }

    /// <summary>What happens to a station of an act that an error ended.</summary>
    public enum ActStation : byte { Keep, Take, TakeWhenPlaced }

    /// <summary>One icon of the game on a part of the ghost.</summary>
    public struct GhostMark
    {
        public string Error;   // ErrorType
        public int Priority;   // IconPriority
        public bool OwnPart;   // it names another new part of the ghost
        public StationRole? On;   // the coming station it lies on, null = the line
    }

    /// <summary>What a lift that was not built fails on, for the player's sentence.</summary>
    public enum ActReason : byte { Other, Money, Base, Top }

    public static class LiftActRules
    {
        /// <summary>What a line of <paramref name="lengthM"/> costs about, with the stations that come with it. The game's own price at the
        /// cursor is exact (it adds the tower heights).</summary>
        public static long Cost(LiftTypeDef type, float lengthM, bool withBase, bool withTop)
        {
            if (type == null || !SkiMath.IsFinite(lengthM) || lengthM < 0f)
                return -1L;
            return (withBase ? type.StationCostBase : 0) + (withTop ? type.StationCostTop : 0) + (long)Math.Round(type.LinePerKm * (double)lengthM / 1000.0);
        }

        /// <summary>The role of the station a ground end takes: the other end's station decides, else the lower end is the base (equal
        /// heights: the end clicked first).</summary>
        public static StationRole RoleOfGroundEnd(StationRole? other, float y, float otherY, bool first)
        {
            if (other.HasValue)
                return other.Value == StationRole.Base ? StationRole.Top : StationRole.Base;
            return y < otherY || (y == otherY && first) ? StationRole.Base : StationRole.Top;
        }

        /// <summary>The side of the built line behind a loose end: walks from node to node to the far end. <paramref name="role"/> = the role of
        /// the station there, null when that end is loose too. <paramref name="far"/> = the far end. <paramref name="next"/> writes a node's
        /// neighbors on the line into the list.</summary>
        public static void FarEnd<T>(T end, Action<T, List<T>> next, Func<T, StationRole?> roleOf, out StationRole? role, out T far) where T : IEquatable<T>
        {
            role = null;
            far = end;
            T from = end;
            var around = new List<T>(4);
            for (int step = 0; step < MaxWalk; step++)
            {
                around.Clear();
                next(far, around);
                int to = -1, ways = 0;
                for (int i = 0; i < around.Count; i++)
                    if (!around[i].Equals(from) && !around[i].Equals(far))
                    {
                        to = i;
                        ways++;
                    }
                if (ways != 1)
                    return;   // the far end, or a branch
                from = far;
                far = around[to];
                role = roleOf(far);
                if (role != null || far.Equals(end))
                    return;
            }
        }

        private const int MaxWalk = 1000;   // spans of one lift

        /// <summary>May an act take the tool in hand? Another tool is the player's own, and so is a lift tool that is open between the act's two
        /// stations. At the line the lift tool puts the player's own line aside first (LiftLineToolSystem.StashLine).</summary>
        public static bool MayTake(ActTake step, ActTool inHand) => inHand != ActTool.Other && !(step == ActTake.Top && inHand == ActTool.LiftTool);

        /// <summary>The planner's lifts and an act never run together. The hub's notice for a build call that cannot start, null = go.</summary>
        public static string StartRefusal(bool actRuns, bool plannerBusy) => actRuns ? "Busy" : plannerBusy ? "RunsBusy" : null;

        /// <summary>The build system stops on an error. A station the act placed goes, a request still with the placer goes once it stands. A
        /// station that stood before stays, and so does a finished lift.</summary>
        public static ActStation AfterError(bool stoodBefore, bool lineBuilt, bool alreadyTaken, bool stands, bool requested) =>
            stoodBefore || lineBuilt || alreadyTaken ? ActStation.Keep : stands ? ActStation.Take : requested ? ActStation.TakeWhenPlaced : ActStation.Keep;

        public const int ErrorPriority = 200;   // IconPriority.Error

        /// <summary>What the game holds against the ghost, null = nothing: the first error, one on a station before one on the line. A warning does
        /// not count. An overlap between two new parts does not count: they are built one after the other. Marks without any error icon at
        /// all are an unknown error, because the game flagged the part.</summary>
        public static string GhostError(IReadOnlyList<GhostMark> marks, out StationRole? role)
        {
            role = null;
            string error = null;
            bool own = false;
            for (int i = 0; i < marks.Count; i++)
            {
                GhostMark m = marks[i];
                if (m.Priority < ErrorPriority)
                    continue;
                if (m.OwnPart && m.Error == "OverlapExisting")
                {
                    own = true;
                    continue;
                }
                if (error == null || (role == null && m.On != null))
                {
                    error = m.Error;
                    role = m.On;
                }
            }
            return error ?? (own ? null : "Other");
        }

        /// <summary>The game's price of one span (NetUtils.GetConstructionCost): pieces of 8 m, dearer by the higher end's height in steps of 10 m.</summary>
        public static long SpanCost(float lengthM, float highEndM, long perPiece, long perPieceAndStep) =>
            Math.Max(1L, (long)Math.Round(lengthM / 8f)) * (perPiece + Math.Max(0L, (long)Math.Round(highEndM / 10f)) * perPieceAndStep);

        /// <summary>An order's whole price from what the city still pays (LiftOrder.StillToPay turned around).</summary>
        public static long WholeCost(LiftTypeDef type, long toPay, bool hasBase, bool hasTop) =>
            toPay + (hasBase ? type.StationCostBase : 0) + (hasTop ? type.StationCostTop : 0);

        /// <summary>Something <paramref name="topY"/> high stands in the box the game gives a span from node a to node b (it starts
        /// <paramref name="boxMinM"/> over the straight line). <paramref name="distanceM"/>: from a spot of the line to the thing in plan view.</summary>
        public static bool InSpan(float3 a, float3 b, float halfWidthM, float boxMinM, float topY, Func<float2, float> distanceM)
        {
            int n = Math.Max(1, (int)math.ceil(math.distance(a.xz, b.xz) / 2f));
            for (int i = 0; i <= n; i++)
            {
                float3 p = math.lerp(a, b, i / (float)n);
                if (topY > p.y + boxMinM && distanceM(p.xz) < halfWidthM)
                    return true;
            }
            return false;
        }

        /// <summary>The two stations of a line drawn from tip to tip: each stands beyond its end, on the line's axis, its stub on the end. So
        /// the line that was planned is the line that is built.</summary>
        public static StationAlign.LiftPose PoseFromTips(float2 baseTip, float2 topTip, StationDef baseDef, StationDef topDef)
        {
            return SpotsOf(baseTip, topTip, baseDef, topDef, out float2 bottom, out float2 top) ? StationAlign.PoseLift(bottom, top, baseDef, topDef)
                : new StationAlign.LiftPose { SpotDistanceM = math.distance(baseTip, topTip) };
        }

        /// <summary>The lot centers of those two stations. False when the ends are too close together or a row is missing.</summary>
        public static bool SpotsOf(float2 baseTip, float2 topTip, StationDef baseDef, StationDef topDef, out float2 bottom, out float2 top)
        {
            bottom = baseTip;
            top = topTip;
            float2 d = topTip - baseTip;
            float len = math.length(d);
            if (baseDef == null || topDef == null || !SkiMath.IsFinite(len) || len < StationAlign.MinTipGapM)
                return false;
            d /= len;
            bottom = baseTip - d * math.abs(baseDef.StubTipLocalZ);
            top = topTip + d * math.abs(topDef.StubTipLocalZ);
            return true;
        }

        /// <summary>The ghost leaves out the span beside a station that is not built: the game would put a tower on its open end, in the lot.</summary>
        public static bool GhostLeavesOut(int span, int spans, bool stationAComes, bool stationBComes) =>
            (stationAComes && span == 0) || (stationBComes && span == spans - 1);

        /// <summary>The queue's reason key in parts: "BASE[OverlapExisting]" is the base station and the game's error. A station that is gone
        /// (GONE) or an unknown key is Other.</summary>
        public static ActReason ReasonOf(string reasonKey, out string error)
        {
            error = null;
            int open = reasonKey?.IndexOf('[') ?? -1;
            string head = open > 0 ? reasonKey.Substring(0, open) : reasonKey;
            if (open > 0 && reasonKey.EndsWith("]", StringComparison.Ordinal))
                error = reasonKey.Substring(open + 1, reasonKey.Length - open - 2);
            if (head == "MONEY")
                return ActReason.Money;
            if (error == "GONE")
                return ActReason.Other;
            return head == "BASE" ? ActReason.Base : head == "TOP" ? ActReason.Top : ActReason.Other;
        }

        /// <summary>What a build that ended without its line takes away again. All or nothing: every station it placed itself, never one
        /// that stood before. Otherwise nothing.</summary>
        public static void Leftovers(bool allOrNothing, bool lineBuilt, bool placedBase, bool placedTop, out bool removeBase, out bool removeTop)
        {
            bool undo = allOrNothing && !lineBuilt;
            removeBase = undo && placedBase;
            removeTop = undo && placedTop;
        }
    }

    /// <summary>When the line to the cursor is planned again: at once for a new line, after a move of MoveM while the mouse travels, and once
    /// more where it rests. A slow plan (a long line) waits longer, so planning takes at most one part in PlanShare of the time. While the mouse
    /// travels the plan is a draft (LiftLineEdit.Draft): the exact one follows at rest.</summary>
    public static class LiftLivePace
    {
        public const float MoveM = 4f;
        /// <summary>Under this the plan stands for the cursor's spot.</summary>
        public const float RestMoveM = 0.5f;
        public const float EveryS = 0.1f;
        /// <summary>Between two plans the station models follow the cursor this often (s). It costs what the game's own building tool costs.</summary>
        public const float FollowS = 0.05f;
        public const float RestS = 0.15f;
        /// <summary>The cursor rests this long: the game's own preview (towers, ropes, error icons, price) replaces the overlay.</summary>
        public const float PreviewRestS = 0.35f;
        public const float PlanShare = 8f;

        public static float GapS(float lastPlanS) => math.max(EveryS, PlanShare * math.max(0f, SkiMath.IsFinite(lastPlanS) ? lastPlanS : 0f));

        /// <param name="movedM">From the planned end to the cursor's end. Infinity = another end (a station, a loose end) or no plan.</param>
        /// <param name="sincePlanS">Since the last plan.</param>
        /// <param name="lastPlanS">How long the last plan took.</param>
        /// <param name="stillS">Since the cursor's end last moved.</param>
        /// <param name="draft">The last plan was a draft, so the cursor's rest asks for the exact one, moved or not.</param>
        public static bool PlanNow(float movedM, float sincePlanS, float lastPlanS, float stillS, bool draft = false)
        {
            if (!(movedM > RestMoveM || (draft && movedM >= 0f)) || sincePlanS < GapS(lastPlanS))
                return false;
            return movedM > MoveM || stillS >= RestS;
        }

        /// <summary>The plan made now is a draft: the cursor still travels.</summary>
        public static bool DraftNow(float stillS) => !(stillS >= RestS);

        /// <summary>The line to the cursor is looked at this frame. A mouse that left the ground (over the hub) still rests: its last spot gets the
        /// exact plan.</summary>
        public static bool LooksNow(bool onGround, bool lineStands) => onGround || lineStands;

        public static bool FollowNow(float movedM, float sinceShownS) => movedM > RestMoveM && sinceShownS >= FollowS;

        public static bool PreviewNow(float movedM, float stillS) => movedM <= RestMoveM && stillS >= PreviewRestS;
    }

    /// <summary>The first station of a lift before a line leads to the cursor: where it faces and which role it has. A small change of the ground or
    /// of the cursor never turns it.</summary>
    public static class LiftStartRules
    {
        /// <summary>Under this grade the ground says no direction.</summary>
        public const float FlatGrade = 0.03f;
        /// <summary>The station keeps its facing for a slope that points less than this away from it.</summary>
        public const float KeepDeg = 15f;
        public const float TurnDegPerS = 240f;
        /// <summary>A cursor nearer than this to the station's spot does not turn it.</summary>
        public const float FaceFromM = 8f;
        /// <summary>The station becomes the top only when the cursor is this far below it.</summary>
        public const float SwapM = 1f;
        /// <summary>The far end of the pose of a single station: any length a lift can have.</summary>
        public const float PoseM = 200f;
        private static readonly float[] RingsM = { 20f, 50f, 90f };
        private const int Around = 8;

        /// <summary>The way up the slope around <paramref name="at"/> (a unit vector). <paramref name="now"/>: the facing that stands, which stays on
        /// flat ground and for a small turn. Zero = none yet.</summary>
        public static float2 Uphill(float2 at, Func<float2, float> ground, float2 now)
        {
            // the plane through rings of samples: every ring is even, so its gradient is the weighted mean of the offsets
            float2 sum = 0f;
            float weight = 0f;
            foreach (float r in RingsM)
                for (int k = 0; k < Around; k++)
                {
                    float a = 2f * math.PI * k / Around;
                    float2 d = r * new float2(math.cos(a), math.sin(a));
                    sum += d * ground(at + d);
                    weight += 0.5f * r * r;
                }
            float2 up = sum / weight;
            float grade = math.length(up);
            if (!SkiMath.IsFinite(grade) || grade < FlatGrade)
                return now;
            up /= grade;
            return math.dot(up, now) > math.cos(math.radians(KeepDeg)) ? now : up;
        }

        /// <summary><paramref name="from"/> turned toward <paramref name="to"/> by <paramref name="maxDeg"/> at most, the short way.</summary>
        public static float2 Turn(float2 from, float2 to, float maxDeg)
        {
            float cross = from.x * to.y - from.y * to.x, deg = math.degrees(math.atan2(cross, math.dot(from, to)));
            if (math.lengthsq(from) == 0f || math.abs(deg) <= maxDeg)
                return to;
            math.sincos(math.radians(deg < 0f ? -maxDeg : maxDeg), out float s, out float c);
            return new float2(from.x * c - from.y * s, from.x * s + from.y * c);
        }

        public static StationRole Role(StationRole now, float ownY, float cursorY) =>
            cursorY < ownY - SwapM ? StationRole.Top : cursorY >= ownY ? StationRole.Base : now;
    }
}
