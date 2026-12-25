// How far a lift station's stub reaches down (and up) to join the end of a lift line. The game joins two net nodes only when their height
// bands touch, and a station on steep ground stands well over the line's end. StationJoinSystem lowers the stub's band by BandMin.
// Consumers: StationJoinSystem, tests/LiftBatch (StationJoinTests: every catalog type, the prefab bands, the placements seen in game).
// Heights in meters. A band is relative to its own node. Rise = the station's height minus the height of the line's end node.
// Pure file: Unity.Mathematics only.
// Engine notes: EngineNotes/StationJoinSystem.md

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class StationJoinRules
    {
        /// <summary>The steepest even slope (rise over run) on which a top station still joins.</summary>
        public const float MaxSlope = 0.65f;

        /// <summary>How far the two bands overlap after BandMin. It is what the detachable has on level ground, which always joined. It also
        /// covers the edge's fall over the length of the stub (3 m) at MaxSlope.</summary>
        public const float OverlapM = 3.5f;

        /// <summary>The game's test for a stub that cannot move up or down (CourseSplitSystem IsUnder / IsOver): the bands join when neither lies
        /// wholly above the other. Touching is not enough.</summary>
        public static bool Joins(float stubMin, float stubMax, float lineMin, float lineMax, float rise) =>
            rise + stubMax - lineMin > 0f && lineMax - rise - stubMin > 0f;

        /// <summary>The highest a station of these measures can stand over the line's end on MaxSlope: the game puts it at the ground's height
        /// under its front edge. 0 when a measure is unknown.</summary>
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

        /// <summary>The lowest limit BandMin can give a station type.</summary>
        public static float LowestMin(float stubMin, float lineMax, float maxRise) => BandMin(stubMin, lineMax, maxRise, maxRise);
    }
}
