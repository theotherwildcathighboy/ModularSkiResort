// One lift as somebody asks for it: a lift type, the two spots its stations take, the stations that stand already. The lift build queue
// builds an order for the Resort Planner, the lift tool plans and prices the same thing under the cursor. Pure: no World.
// LiftOrder: the order. LiftActRules: its price, the station poses of a drawn line, what a failed build leaves. LiftLivePace: when the
// line under the cursor is planned again. LiftBatch LA-1..LA-9.

using System;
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
    /// more where it rests. A slow plan (a long line) waits longer, so planning takes at most one part in PlanShare of the time.</summary>
    public static class LiftLivePace
    {
        public const float MoveM = 4f;
        /// <summary>Under this the plan stands for the cursor's spot.</summary>
        public const float RestMoveM = 0.5f;
        public const float EveryS = 0.2f;
        public const float RestS = 0.15f;
        /// <summary>The cursor rests this long: the game's own preview (towers, ropes, error icons, price) replaces the overlay.</summary>
        public const float PreviewRestS = 0.35f;
        public const float PlanShare = 8f;

        public static float GapS(float lastPlanS) => math.max(EveryS, PlanShare * math.max(0f, SkiMath.IsFinite(lastPlanS) ? lastPlanS : 0f));

        /// <param name="movedM">From the planned end to the cursor's end. Infinity = another end (a station, a loose end) or no plan.</param>
        /// <param name="sincePlanS">Since the last plan.</param>
        /// <param name="lastPlanS">How long the last plan took.</param>
        /// <param name="stillS">Since the cursor's end last moved.</param>
        public static bool PlanNow(float movedM, float sincePlanS, float lastPlanS, float stillS)
        {
            if (!(movedM > RestMoveM) || sincePlanS < GapS(lastPlanS))
                return false;
            return movedM > MoveM || stillS >= RestS;
        }

        public static bool PreviewNow(float movedM, float stillS) => movedM <= RestMoveM && stillS >= PreviewRestS;
    }
}
