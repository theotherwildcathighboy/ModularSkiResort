// When a lift station joins the end of a lift line, and where its stub (a short net of its own) lies then. The game joins two net nodes when their
// height bands touch, up to 11 m away. On steep ground that refused good places, and it also took line ends that stood too far off. So the mod
// joins the two by name (StationJoinSystem), by the rules here.
// Consumers: StationJoinSystem, StationMoveNodeSystem, tests/LiftBatch (StationJoinTests: every catalog type, the placements seen in game).
// Heights in meters. Rise = the station's height minus the height of the line's end node.
// Pure file: Unity.Mathematics only.
// Engine notes: EngineNotes/StationJoinSystem.md

using System.Collections.Generic;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class StationJoinRules
    {
        /// <summary>The steepest even slope (rise over run) on which a station still joins.</summary>
        public const float MaxSlope = 0.65f;

        /// <summary>The most a station of these measures can stand over (a top) or under (a base) the line's end on MaxSlope: the game puts it at
        /// the ground's height under its front edge. 0 when a measure is unknown.</summary>
        public static float MaxRiseM(float frontLocalZ, float stubTipLocalZ)
        {
            float run = frontLocalZ - stubTipLocalZ;
            return math.isfinite(run) && run > 0f ? MaxSlope * run : 0f;
        }

        /// <summary>The height of both stub nodes of a station that stands free: its own, as in every station prefab (stub rows at y 0). A joined
        /// stub keeps its outer node at the height of the line's end. A move copies that offset, and it stays when the line is deleted.</summary>
        public static float StubY(float stationY) => stationY;

        /// <summary>The station stands no further over or under the line's end than a slope of MaxSlope brings it.</summary>
        public static bool InReach(float rise, float maxRise) => math.abs(rise) <= maxRise;   // NaN compares false

        /// <summary>The stub's course ends at its tip. The tip is the node further along the station's axis (StationAlign.Axis, toward the line).</summary>
        public static bool TipIsEnd(float2 axis, float2 start, float2 end) => math.dot(end - start, axis) >= 0f;

        /// <summary>A line's end this close to the stub's tip along the station's axis joins it, and to the side within AttachTolM. The object tool
        /// snaps the tip right onto the end. A station placed without the snap or moved along its line stands up to this far off, and a station
        /// joined by its inner node in an older version 3 m. Farther off the stub would run through the station's lot.</summary>
        public const float JoinReachM = StationAlign.StubLengthM + 0.5f;

        /// <summary>The end is in reach of the tip.</summary>
        /// <param name="heldAheadM">For the end that the standing stub of a moved station holds: how far ahead of that station's tip it lies
        /// (Ahead). Versions before 1.2 joined ends farther away. Such an end still joins while the move does not put it farther ahead.</param>
        public static bool Reaches(float2 tip, float2 axis, float2 end, float heldAheadM = 0f)   // NaN compares false
        {
            float2 off = end - tip;
            float ahead = math.dot(off, axis);
            return (math.abs(ahead) <= JoinReachM || ahead > 0f && ahead <= heldAheadM + 0.01f) &&
                math.abs(off.x * axis.y - off.y * axis.x) <= StationAlign.AttachTolM;
        }

        /// <summary>The station takes this line end when it is loose: in reach of the tip, and the line goes on ahead of the stub.</summary>
        /// <param name="next">The line's node after the end.</param>
        public static bool Takes(float2 tip, float2 axis, float2 end, float2 next, float heldAheadM = 0f) =>
            Reaches(tip, axis, end, heldAheadM) && !StationAlign.LineLeavesBackward(axis, end, next);

        /// <summary>The farthest that a stub of versions before 1.2 reached: half the widths of the two nets, most for the tram.</summary>
        public const float OldReachM = 16f;

        /// <summary>How far a line's end lies ahead of the stub's tip of the station that stands there.</summary>
        public static float Ahead(StationDef def, float3 at, quaternion yaw, float2 end) =>
            math.dot(end - StationAlign.StubTip(at, yaw, def.StubTipLocalZ, def.StubTipLocalX).xz, StationAlign.Axis(yaw));

        /// <summary>One net at a node: it ends there (and does not only pass), it is a station's stub, and the station it belongs to.</summary>
        public struct EndEdge<T>
        {
            public bool EndsThere, IsStub, HasOwner;
            public T Owner;
        }

        /// <summary>The station whose stub holds a line's end. Read from the stub and not from the owner of the end: a move in a version before 1.2
        /// took the owner away from the end and left it on the stub.</summary>
        public static bool HolderOf<T>(List<EndEdge<T>> atEnd, out T station)
        {
            foreach (EndEdge<T> e in atEnd)
                if (e.EndsThere && e.IsStub && e.HasOwner)
                {
                    station = e.Owner;
                    return true;
                }
            station = default;
            return false;
        }

        /// <summary>The lift tool can go on from this end of a line: one lift line edge, no owner, and no station's stub ends there (HolderOf). A
        /// stub that only passes near the end does not hold it.</summary>
        public static bool IsLooseEnd(bool hasOwner, int lineEdges, bool held) => !hasOwner && lineEdges == 1 && !held;

        /// <summary>One node a new line could start from at a station: its distance from the stub's tip, and whether a lift line ends there.</summary>
        public struct StubNodeAt
        {
            public float DistM;
            public bool HasLine;
        }

        /// <summary>The station's stub node: one with a lift line, else the nearest within <paramref name="searchM"/>. -1 for none. An old stub
        /// can hold its line farther from the tip than its inner node, and the station then looked free.</summary>
        public static int PickStubNode(List<StubNodeAt> nodes, float searchM)
        {
            int best = -1;
            for (int i = 0; i < nodes.Count; i++)
            {
                StubNodeAt n = nodes[i];
                if (n.DistM <= (n.HasLine ? math.max(searchM, OldReachM) : searchM) &&
                    (best < 0 || (n.HasLine != nodes[best].HasLine ? n.HasLine : n.DistM <= nodes[best].DistM)))
                    best = i;
            }
            return best;
        }

        /// <summary>The stub's inner node after its tip has gone to the line's end. It lies on the station's axis, at least the stub's length behind the
        /// end, so the stub never lies on the line. And it stays farther from the tip's own place than the end: PickStubNode
        /// takes the nearest node for the tip once the line is gone. For an end past JoinReachM (Reaches, heldAheadM) it keeps its own place, as in
        /// the standing stub.</summary>
        public static float2 JoinedInner(float2 tip, float2 axis, float2 end)
        {
            float ahead = math.dot(end - tip, axis);
            if (ahead > JoinReachM)
                return tip - axis * StationAlign.StubLengthM;
            return tip + axis * math.min(ahead - StationAlign.StubLengthM, -math.max(StationAlign.StubLengthM, math.distance(tip, end) + 0.5f));
        }

        /// <summary>Which end of the stub's prefab row (start, end) the object tool may snap: the tip only, the end further to the line side (local
        /// -z), and none when <paramref name="tipSnaps"/> is false. A snap of the inner node puts the station 3 m into the line and turns it away
        /// from the line.</summary>
        public static bool2 TipSnap(float2 start, float2 end, bool tipSnaps)
        {
            bool tipIsEnd = TipIsEnd(new float2(0f, -1f), start, end);
            return tipSnaps & new bool2(!tipIsEnd, tipIsEnd);
        }

        /// <summary>A move deletes the old stub by a definition without a prefab. It gets the stub's prefab when the new stub joins the same line end
        /// again. Never when the station leaves the end: the end would then keep the stub's prefab and get no tower.</summary>
        public static bool NamesOldStub(bool deletes, bool hasPrefab, bool isStub, bool ofStation, bool holdsJoinedEnd) =>
            deletes && !hasPrefab && isStub && ofStation && holdsJoinedEnd;

        /// <summary>The standing end belongs to the standing station: by its owner, or by the station's stub when it has none (HolderOf).</summary>
        public static bool EndIsStations(bool endHasOwner, bool ownerIsStation, bool stubIsStations) => endHasOwner ? ownerIsStation : stubIsStations;

        /// <summary>The preview of a line's end takes the preview of the moved station as its owner: the standing end belongs to that station, and
        /// the game has left the preview without one. Never through a stub that goes (the old one, or a deleted station's): that end stays with the
        /// line.</summary>
        public static bool TakesOwner(bool hasOwner, bool nodeGoes, bool stubGoes, bool standingEndIsStations) =>
            !hasOwner && !nodeGoes && !stubGoes && standingEndIsStations;

        /// <summary>A preview node is a standing tower of a lift line, which the game must not merge away. A node the player adds, deletes or replaces
        /// stays with the game: the apply makes a replaced node the standing one, with everything on it.</summary>
        public static bool KeepsTower(bool ofLiftLine, bool stands, bool goes) => ofLiftLine && stands && !goes;
    }
}
