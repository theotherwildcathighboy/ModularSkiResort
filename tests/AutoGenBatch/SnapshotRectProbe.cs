// The name under which the frozen scorecard probes (RunsFirstScoreTests.cs, never edited) call PlanGeometry.SnapshotRect.

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    internal static class SkiRunAutoPlanner
    {
        public static bool SnapshotRect(float2[] region, int resX, int resZ, float3 scale, float3 offset, out int x0, out int z0, out int width, out int depth) =>
            PlanGeometry.SnapshotRect(region, resX, resZ, scale, offset, out x0, out z0, out width, out depth);
    }
}
