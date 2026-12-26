// The terrain read that every run and trail rating uses, with the two limits its callers share.

using Game.Simulation;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    /// <summary>The game's IHeightSampler for SkiRunRater: the 2-argument TerrainUtils.SampleHeight (TerrainUtils.cs:82-137, plain
    /// bilinear), at the world point the rater passes (FillHeights' expression). Holds a COPY of the TerrainHeightData the caller
    /// fetched this frame with GetHeightData() (TerrainSystem.cs:2603, 1.6.2 :2615). Never keep an instance across frames
    /// (EnsureCPUHeights can dispose and reallocate the heights, TerrainSystem.cs:3538-3552, engine notes TERRAIN READ). SampleHeight is a
    /// pure function of that data and the point, so copying the struct changes no value. Internal (not private):
    /// SkiRunCatalogSystem's rating cache reads terrain through the same struct.</summary>
    internal struct TerrainHeightSampler : IHeightSampler
    {
        /// <summary>Below this heightmap width the rating is skipped.</summary>
        public const int MinHeightmapResolution = 4096;
        /// <summary>Log one WARN per load when a recompute exceeds this.</summary>
        public const float SlowRecomputeWarnMs = 4f;

        private TerrainHeightData m_Data;

        public TerrainHeightSampler(TerrainHeightData data)
        {
            m_Data = data;
        }

        public float Sample(float3 world)
        {
            return TerrainUtils.SampleHeight(ref m_Data, world);
        }
    }
}
