// How far a lift station's stub reaches down and up to join the end of a lift line. The game joins two net nodes only when their height
// bands touch. On steep ground a top station stands well over the line's end and a base station well under it. StationJoinSystem widens
// the stub's band to BandMin and BandMax.
// Consumers: StationJoinSystem, tests/LiftBatch (StationJoinTests: every catalog type, the prefab bands, the placements seen in game).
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

        /// <summary>The highest limit BandMax can give a station type.</summary>
        public static float HighestMax(float stubMax, float lineMin, float maxRise) => BandMax(stubMax, lineMin, -maxRise, maxRise);

        /// <summary>The lowest limit BandMin can give a station type.</summary>
        public static float LowestMin(float stubMin, float lineMax, float maxRise) => BandMin(stubMin, lineMax, maxRise, maxRise);
    }
}
