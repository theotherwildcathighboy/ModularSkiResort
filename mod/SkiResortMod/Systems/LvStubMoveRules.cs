// LvStubMoveRules - the pure half of LvStubMoveSystem (r142). 1.1 moves the fixed-grip base station's LV service (the vanilla pole, the
// ElectricalBox02, the 3 insulator anchors, the riser and the LV stub) off the loading deck to the front corner, by (-0.3, 0, +12)
// prefab-local. Meshes and single-point anchor rows are read live from the prefab, so an old save shows the pole at the new corner at
// once. Three things are saved entities and stay at the 1.0.x corner until something moves them:
//   - the LV stub: two sub-net nodes and one edge the station owns. Only a NEW placement builds sub-nets from the prefab rows; a move
//     (relocate) copies the old ones at their old local spot (Game.Tools/ObjectToolBaseSystem.cs:1753-1754, then :1835-1859 and
//     :1921-1933 in the 1.7.0f1 decompile).
//   - the riser: a lane entity the station owns, built from its two-point row on Created / Updated only (Game.Net/LaneSystem.cs:9268-9287 the
//     owner query, :754-765 the rows, CreateObjectLane :4558-4648).
//   - the player's LV edges that end on a stub node: their curve ends at the old node, and their wire lanes sit on the old insulators.
// These rules say which station needs the move and where each moved point goes. The system writes it the way vanilla applies a moved
// node (Game.Tools/ApplyNetSystem.cs:396-399 Node, :457 Curve, Applied + Updated :909) and a re-seated lane (LaneSystem.cs:4737-4793:
// the kept lane gets the new Curve, then Updated in UpdateLanes :2174-2181). Host tests: LiftBatch LS142-*.

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>Where a placed station's LV stub is, against the prefab row (the target) and the 1.0.x row (the shipped spot).</summary>
    public enum LvStubSpot
    {
        /// <summary>At the prefab's row (a new placement, a station moved before, or a game whose prefab is still the 1.0.x one).</summary>
        AtTarget,
        /// <summary>At the 1.0.x row, and the prefab row is elsewhere: the station needs the move.</summary>
        AtShipped,
        /// <summary>Neither (a stub some other mod or tool reshaped): left alone and counted.</summary>
        Elsewhere,
    }

    public static class LvStubMoveRules
    {
        /// <summary>The FG base LV stub as 1.0.4 - 1.0.x shipped it (SkiBaseStationBuilding.Prefab sub-net row 1, curve a and d,
        /// node indexes 2 and 3). History: frozen.</summary>
        public static readonly float3 ShippedStubA = new float3(6f, 0f, -7.5f), ShippedStubD = new float3(6f, 0f, -10.5f);

        /// <summary>The FG base riser as 1.0.4 - 1.0.x shipped it (the two-point LV wire row, node indexes 13 and 14). History: frozen.</summary>
        public static readonly float3 ShippedRiserA = new float3(7.5f, 7.7f, -7.67f), ShippedRiserD = new float3(7.5f, 0f, -7.67f);

        /// <summary>A stub node matches a row point when it is this close in plan (prefab-local xz). The height is not compared: the
        /// node's y is the station's y plus whatever the placement gave it, and the move keeps it.</summary>
        public const float MatchM = 0.1f;

        /// <summary>A riser lane end matches a row point when it is this close (prefab-local, all three axes: a lane of a ParentMesh
        /// row is never put on the terrain, LaneSystem.cs:4633-4647).</summary>
        public const float RiserMatchM = 0.1f;

        /// <summary>A player's edge counts as drawn straight (vanilla NetUtils.StraightCurve with the prefab's hanging,
        /// Game.Net/NetUtils.cs:178-191) when its inner points are this close to that curve.</summary>
        public const float StraightTolM = 0.05f;

        /// <summary>ObjectUtils.WorldToLocal with the station's inverse (Game.Objects/ObjectUtils.cs:240-246, :300-303).</summary>
        public static float3 ToLocal(float3 stationPos, quaternion stationRot, float3 world) =>
            math.mul(math.inverse(stationRot), world - stationPos);

        /// <summary>ObjectUtils.LocalToWorld (Game.Objects/ObjectUtils.cs:248-256).</summary>
        public static float3 ToWorld(float3 stationPos, quaternion stationRot, float3 local) => stationPos + math.mul(stationRot, local);

        /// <summary>Plan distance (xz) of two prefab-local points.</summary>
        public static float PlanDistance(float3 a, float3 b) => math.distance(a.xz, b.xz);

        /// <summary>Where the stub of one station is. <paramref name="startLocal"/> / <paramref name="endLocal"/> = its edge's start and
        /// end node, prefab-local. <paramref name="targetA"/> / <paramref name="targetD"/> = the prefab's LV row now (live).
        /// <paramref name="reversed"/>: the edge runs d -> a (start node at the row's d).</summary>
        public static LvStubSpot Classify(float3 startLocal, float3 endLocal, float3 targetA, float3 targetD, out bool reversed)
        {
            reversed = false;
            if (Matches(startLocal, endLocal, targetA, targetD, out reversed))
                return LvStubSpot.AtTarget;
            if (Matches(startLocal, endLocal, ShippedStubA, ShippedStubD, out reversed))
                return LvStubSpot.AtShipped;
            reversed = false;
            return LvStubSpot.Elsewhere;
        }

        private static bool Matches(float3 s, float3 e, float3 a, float3 d, out bool reversed)
        {
            reversed = false;
            if (PlanDistance(s, a) <= MatchM && PlanDistance(e, d) <= MatchM)
                return true;
            if (PlanDistance(s, d) <= MatchM && PlanDistance(e, a) <= MatchM)
            {
                reversed = true;
                return true;
            }
            return false;
        }

        /// <summary>The world move of a stub point from its 1.0.x row point to the prefab's: the prefab-local offset turned by the station.
        /// The local height offset is the rows' (0 for the FG rows), so a node keeps the height it was placed at.</summary>
        public static float3 WorldDelta(quaternion stationRot, float3 shippedLocal, float3 targetLocal) =>
            math.mul(stationRot, targetLocal - shippedLocal);

        /// <summary>The world moves of an edge's start and end node, for a stub classified AtShipped.</summary>
        public static void StubDeltas(quaternion stationRot, float3 targetA, float3 targetD, bool reversed, out float3 startDelta, out float3 endDelta)
        {
            float3 da = WorldDelta(stationRot, ShippedStubA, targetA), dd = WorldDelta(stationRot, ShippedStubD, targetD);
            startDelta = reversed ? dd : da;
            endDelta = reversed ? da : dd;
        }

        /// <summary>A curve whose ends move by <paramref name="startDelta"/> / <paramref name="endDelta"/>: each control point moves by the
        /// linear blend at its parameter (1, 2/3, 1/3, 0 of the start's move). A rigid translation when both moves are equal; a
        /// straight curve stays straight.</summary>
        public static void Blend(ref float3 a, ref float3 b, ref float3 c, ref float3 d, float3 startDelta, float3 endDelta)
        {
            a += startDelta;
            b += math.lerp(startDelta, endDelta, 1f / 3f);
            c += math.lerp(startDelta, endDelta, 2f / 3f);
            d += endDelta;
        }

        /// <summary>NetUtils.StraightCurve(a, d, hanging) (Game.Net/NetUtils.cs:178-191): the curve vanilla gives a straight power line.</summary>
        public static void StraightCurve(float3 a, float3 d, float hanging, out float3 b, out float3 c)
        {
            b = math.lerp(a, d, 1f / 3f);
            c = math.lerp(a, d, 2f / 3f);
            float drop = math.distance(a.xz, d.xz) * hanging * 1.3333334f;
            b.y -= drop;
            c.y -= drop;
        }

        /// <summary>True when b and c are StraightCurve(a, d, hanging)'s within StraightTolM.</summary>
        public static bool IsStraight(float3 a, float3 b, float3 c, float3 d, float hanging)
        {
            StraightCurve(a, d, hanging, out float3 sb, out float3 sc);
            return math.distance(b, sb) <= StraightTolM && math.distance(c, sc) <= StraightTolM;
        }

        /// <summary>A player's edge with a moved end: a straight edge is re-drawn straight between its new ends with its prefab's hanging
        /// (what the net tool would draw); any other curve keeps its shape by the linear blend. Returns true when it re-drew it straight.</summary>
        public static bool Recurve(ref float3 a, ref float3 b, ref float3 c, ref float3 d, float3 startDelta, float3 endDelta, float hanging)
        {
            if (IsStraight(a, b, c, d, hanging))
            {
                a += startDelta;
                d += endDelta;
                StraightCurve(a, d, hanging, out b, out c);
                return true;
            }
            Blend(ref a, ref b, ref c, ref d, startDelta, endDelta);
            return false;
        }

        /// <summary>Where one riser lane of the station is (prefab-local ends), against the prefab's riser curve (RiserRowCurve) and the
        /// 1.0.x row; either direction. <paramref name="reversed"/>: the lane runs d -> a.</summary>
        public static LvStubSpot ClassifyRiser(float3 aLocal, float3 dLocal, float3 rowA, float3 rowD, out bool reversed)
        {
            if (RiserMatches(aLocal, dLocal, rowA, rowD, out reversed))
                return LvStubSpot.AtTarget;
            if (RiserMatches(aLocal, dLocal, ShippedRiserA, ShippedRiserD, out reversed))
                return LvStubSpot.AtShipped;
            reversed = false;
            return LvStubSpot.Elsewhere;
        }

        private static bool RiserMatches(float3 la, float3 ld, float3 a, float3 d, out bool reversed)
        {
            reversed = false;
            if (math.distance(la, a) <= RiserMatchM && math.distance(ld, d) <= RiserMatchM)
                return true;
            if (math.distance(la, d) <= RiserMatchM && math.distance(ld, a) <= RiserMatchM)
            {
                reversed = true;
                return true;
            }
            return false;
        }

        /// <summary>The riser lane at the prefab's row: CreateObjectLane's curve (LaneSystem.cs:4597-4619): the row's points, and with a
        /// hanging lane b / c on the straight line, sagged by the plan length x hanging x 4/3 (0 for a vertical riser). Prefab-local;
        /// the system turns it to world with ToWorld (plan lengths are the same in both frames: stations turn about y only).</summary>
        public static void RiserRowCurve(float3 rowA, float3 rowB, float3 rowC, float3 rowD, float hanging, out float3 a, out float3 b, out float3 c, out float3 d)
        {
            a = rowA;
            d = rowD;
            if (hanging != 0f)
            {
                StraightCurve(rowA, rowD, hanging, out b, out c);
            }
            else
            {
                b = rowB;
                c = rowC;
            }
        }

        /// <summary>What one load's pass found and did (the load line, the bridge's lvstub op).</summary>
        public struct Counts
        {
            public int Bases, Moved, AtTarget, Elsewhere, NoStub, NoRow, MidNodes, WireEdges, StraightEdges;
            public int RisersMoved, RisersInPlace, RisersElsewhere, RisersNone, Tagged;
            /// <summary>The loaded prefab's LV row is still the 1.0.x one (its game copy was not carried): nothing can move.</summary>
            public bool PrefabOld;
        }

        /// <summary>The one log line per Game load. Always written, also with no FG base station placed (silence must be impossible).</summary>
        public static string LoadLine(Counts n)
        {
            if (n.Bases == 0)
                return "LvStubMove: no fixed-grip base station placed; nothing to move";
            string line = "LvStubMove: " + n.Bases + " fixed-grip base station(s): " + n.Moved + " LV stub(s) moved from the 1.0.x corner (" +
                          n.WireEdges + " wire edge(s), " + n.StraightEdges + " redrawn straight, " + n.MidNodes + " mid-stub node(s)), " +
                          n.AtTarget + " already at the new corner, " + n.Elsewhere + " elsewhere (left alone)";
            if (n.NoStub > 0)
                line += ", " + n.NoStub + " without a stub";
            if (n.NoRow > 0)
                line += ", " + n.NoRow + " prefab(s) without an LV row";
            line += "; risers: " + n.RisersMoved + " moved, " + n.RisersInPlace + " in place, " + n.RisersNone +
                    " none (placed before 1.0.4, kept without)";
            if (n.RisersElsewhere > 0)
                line += ", " + n.RisersElsewhere + " elsewhere (left alone)";
            line += "; " + n.Tagged + " entities tagged Updated";
            if (n.PrefabOld)
                line += "; the loaded prefab still has the 1.0.x LV row (its game copy is the old one): nothing to move";
            return line;
        }
    }
}
