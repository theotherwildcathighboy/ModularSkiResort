// How far a lift station's stub reaches down and up to join the end of a lift line. The game joins two net nodes only when their height
// bands touch. On steep ground a top station stands well over the line's end and a base station well under it. StationJoinSystem widens
// the stub's band to BandMin and BandMax.
// Consumers: StationJoinSystem, StationMoveNodeSystem, tests/LiftBatch (StationJoinTests: every catalog type, the prefab bands, the placements seen in game).
// Heights in meters. A band is relative to its own node. Rise = the station's height minus the height of the line's end node.
// Pure file: Unity.Mathematics only.
// Engine notes: EngineNotes/StationJoinSystem.md

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class StationJoinRules
    {
        /// <summary>The steepest even slope (rise over run) on which a station still joins.</summary>
        public const float MaxSlope = 0.65f;

        /// <summary>How far the two bands overlap at least after BandMin and BandMax. It is what the detachable has on level ground, which always joined. It also
        /// covers the edge's fall over the length of the stub (3 m) at MaxSlope.</summary>
        public const float OverlapM = 3.5f;

        /// <summary>The game's test for a stub that cannot move up or down (CourseSplitSystem IsUnder / IsOver): the bands join when neither lies
        /// wholly above the other. Touching is not enough.</summary>
        public static bool Joins(float stubMin, float stubMax, float lineMin, float lineMax, float rise) =>
            rise + stubMax - lineMin > 0f && lineMax - rise - stubMin > 0f;

        /// <summary>The most a station of these measures can stand over (a top) or under (a base) the line's end on MaxSlope: the game puts it at
        /// the ground's height under its front edge. 0 when a measure is unknown.</summary>
        public static float MaxRiseM(float frontLocalZ, float stubTipLocalZ)
        {
            float run = frontLocalZ - stubTipLocalZ;
            return math.isfinite(run) && run > 0f ? MaxSlope * run : 0f;
        }

        /// <summary>The stub's lower limit for this placement. Never above <paramref name="stubMin"/>, and unchanged when the station stands
        /// higher than <paramref name="maxRise"/> or a value is not finite.</summary>
        public static float BandMin(float stubMin, float lineMax, float rise, float maxRise)
        {
            if (!(rise <= maxRise) || !math.isfinite(rise) || !math.isfinite(lineMax))
                return stubMin;
            return math.min(stubMin, lineMax - rise - OverlapM);
        }

        /// <summary>The stub's upper limit for this placement. Never under <paramref name="stubMax"/>, and unchanged when the station stands
        /// deeper than <paramref name="maxRise"/> under the line's end or a value is not finite.</summary>
        public static float BandMax(float stubMax, float lineMin, float rise, float maxRise)
        {
            if (!(-rise <= maxRise) || !math.isfinite(rise) || !math.isfinite(lineMin))
                return stubMax;
            return math.max(stubMax, lineMin - rise + OverlapM);
        }

        /// <summary>The height of both stub nodes of a station that stands free: its own, as in every station prefab (stub rows at y 0). A joined
        /// stub keeps its outer node at the height of the line's end. A move copies that offset, and it stays when the line is deleted.</summary>
        public static float StubY(float stationY) => stationY;

        /// <summary>A stub node that carries an offset from an old join.</summary>
        public static bool OffStation(float nodeY, float stationY) => math.abs(nodeY - StubY(stationY)) > 0.01f;

        /// <summary>The station stands no further over or under the line's end than a slope of MaxSlope brings it.</summary>
        public static bool InReach(float rise, float maxRise) => math.abs(rise) <= maxRise;   // NaN compares false

        /// <summary>The stub's course ends at its tip. The tip is the node further along the station's axis (StationAlign.Axis, toward the line).</summary>
        public static bool TipIsEnd(float2 axis, float2 start, float2 end) => math.dot(end - start, axis) >= 0f;

        /// <summary>A line's end this close to the stub's tip along the station's axis joins it, and to the side within AttachTolM. The object tool
        /// snaps the tip right onto the end. A station placed without the snap or moved along its line stands up to this far off, and a station
        /// joined by its inner node in an older version 3 m. Farther off the stub would run through the station's lot.</summary>
        public const float JoinReachM = StationAlign.StubLengthM + 0.5f;

        public static bool Reaches(float2 tip, float2 axis, float2 end)   // NaN compares false
        {
            float2 off = end - tip;
            return math.abs(math.dot(off, axis)) <= JoinReachM && math.abs(off.x * axis.y - off.y * axis.x) <= StationAlign.AttachTolM;
        }

        /// <summary>The stub's inner node after its tip has gone to the line's end. It lies on the station's axis, at least the stub's length behind the
        /// end, so the stub never lies on the line. And it stays farther from the tip's own place than the end: LiftLineToolSystem.TryStubNode
        /// takes the nearest node for the tip.</summary>
        public static float2 JoinedInner(float2 tip, float2 axis, float2 end)
        {
            float ahead = math.dot(end - tip, axis);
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

        /// <summary>The game's own join with the line's end ON the stub's tip takes the stub's inner node as well (CourseSplitSystem CheckNodeGeometry
        /// :587): the end reaches back along the stub by half the width of the line's net, measured from 99 % of the stub.
        /// <paramref name="stubM"/> = the length of the stub on the ground, so it is longer on a slope.</summary>
        public static bool TipJoinTakesInner(float stubM, float lineWidth) => 0.99f * stubM <= 0.5f * lineWidth;

        /// <summary>A move deletes the old stub by a definition without a prefab. It gets the stub's prefab when the new stub joins the same line end
        /// again. Never when the station leaves the end: the end would then keep the stub's prefab and get no tower.</summary>
        public static bool NamesOldStub(bool deletes, bool hasPrefab, bool isStub, bool ofStation, bool holdsJoinedEnd) =>
            deletes && !hasPrefab && isStub && ofStation && holdsJoinedEnd;

        /// <summary>The preview of a line's end takes the preview of the moved station as its owner: the standing end belongs to that station, and
        /// the game has left the preview without one. Never through a stub that goes (the old one, or a deleted station's): that end stays with the
        /// line.</summary>
        public static bool TakesOwner(bool hasOwner, bool nodeGoes, bool stubGoes, bool standingEndIsStations) =>
            !hasOwner && !nodeGoes && !stubGoes && standingEndIsStations;

        /// <summary>A preview node is a standing tower of a lift line, which the game must not merge away. A node the player adds, deletes or replaces
        /// stays with the game: the apply makes a replaced node the standing one, with everything on it.</summary>
        public static bool KeepsTower(bool ofLiftLine, bool stands, bool goes) => ofLiftLine && stands && !goes;

        /// <summary>The highest limit BandMax can give a station type.</summary>
        public static float HighestMax(float stubMax, float lineMin, float maxRise) => BandMax(stubMax, lineMin, -maxRise, maxRise);

        /// <summary>The lowest limit BandMin can give a station type.</summary>
        public static float LowestMin(float stubMin, float lineMax, float maxRise) => BandMin(stubMin, lineMax, maxRise, maxRise);
    }
}
