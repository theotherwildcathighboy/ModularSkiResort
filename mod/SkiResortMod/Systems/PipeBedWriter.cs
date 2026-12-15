// The halfpipe bed's terrain access: the one door from the trail tool to the base heightmap. Trail files never name HeightmapWriter
// (gate TRAILTERRAIN); TrailSystem.PipeEarth.cs is the one trail file that may name this class. It holds the pipe's own HeightmapWriter
// (the cat track tool's read, write, verify) and reads what the guards need: building lots from the static object search tree, and water.
// Engine notes: EngineNotes/TrailSystem.PipeEarth.md

using System.Collections.Generic;
using Colossal.Collections;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    internal sealed class PipeBedWriter
    {
        private readonly EntityManager m_Em;
        private readonly HeightmapWriter m_Writer;
        private readonly WaterSystem m_Water;
        private readonly Game.Objects.SearchSystem m_Search;

        public PipeBedWriter(World world, TerrainSystem terrain)
        {
            m_Em = world.EntityManager;
            m_Water = world.GetOrCreateSystemManaged<WaterSystem>();
            m_Search = world.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();
            m_Writer = new HeightmapWriter(terrain, m_Water);
        }

        public void ResetGate() => m_Writer.ResetGate();

        /// <summary>The base map's texel frame, when the heightmap gate passes (logged once per distinct result by HeightmapWriter).</summary>
        public bool TryMap(out GradeMap map, out string gate) => m_Writer.TryMap(out map, out gate);

        public ushort[] Read(int4 rect, string why) => m_Writer.Read(rect, why);

        /// <summary>Writes and verifies (HeightmapWriter.Write). The caller restores the pre-image on a mismatch and tells the catalog.</summary>
        public bool Write(GradeMap map, int4 rect, ushort[] data, string why, out int mismatches) => m_Writer.Write(map, rect, data, why, out mismatches);

        public static Bounds2 WorldBounds(GradeMap map, int4 rect) => HeightmapWriter.WorldBounds(map, rect);

        /// <summary>The changed texels (zone != 0) under water deeper than <paramref name="depthM"/>.</summary>
        public void WetTexels(GradeMap map, PipeEarthRaster r, float depthM, ICollection<int2> into)
        {
            WaterSurfaceData<SurfaceWater> surface = m_Water.GetSurfaceData(out JobHandle deps);
            deps.Complete();
            if (!surface.depths.IsCreated)
                return;
            for (int j = 0; j < r.H; j++)
                for (int i = 0; i < r.W; i++)
                {
                    if (r.Zone[j * r.W + i] == 0)
                        continue;
                    float2 c = map.TexelCenter(r.X0 + i, r.Z0 + j);
                    if (WaterUtils.SampleDepth(ref surface, new float3(c.x, 0f, c.y)) > depthM)
                        into.Add(new int2(r.X0 + i, r.Z0 + j));
                }
        }

        private struct LotIterator : INativeQuadTreeIterator<Entity, QuadTreeBoundsXZ>, IUnsafeQuadTreeIterator<Entity, QuadTreeBoundsXZ>
        {
            public Bounds2 m_Bounds;
            public NativeList<Entity> m_Results;

            public bool Intersect(QuadTreeBoundsXZ bounds) => MathUtils.Intersect(bounds.m_Bounds.xz, m_Bounds);

            public void Iterate(QuadTreeBoundsXZ bounds, Entity entity)
            {
                if (Intersect(bounds))
                    m_Results.Add(entity);
            }
        }

        /// <summary>The building lots in <paramref name="area"/>, as the cat track tool collects them (CatTrackGradeToolSystem.CollectObstacles:
        /// the lot rectangle of 8 m cells and the terraform window GradeObstacles.LotWindow).</summary>
        public void CollectLots(Bounds2 area, List<GradeObstacles.Lot> into)
        {
            NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = m_Search.GetStaticSearchTree(readOnly: true, out JobHandle deps);
            deps.Complete();
            var found = new NativeList<Entity>(64, Allocator.Temp);
            try
            {
                var it = new LotIterator { m_Bounds = area, m_Results = found };
                tree.Iterate(ref it);
                for (int k = 0; k < found.Length; k++)
                {
                    Entity e = found[k];
                    if (m_Em.HasComponent<Deleted>(e) || m_Em.HasComponent<Temp>(e))
                        continue;
                    if (!m_Em.HasComponent<Game.Buildings.Building>(e) && !m_Em.HasComponent<Game.Buildings.Extension>(e))
                        continue;
                    if (!m_Em.TryGetComponent(e, out PrefabRef pr) || !m_Em.TryGetComponent(pr.m_Prefab, out BuildingData bd) ||
                        !m_Em.TryGetComponent(e, out Game.Objects.Transform tr))
                        continue;
                    float3 right = math.mul(tr.m_Rotation, new float3(1f, 0f, 0f));
                    float3 fwd = math.mul(tr.m_Rotation, new float3(0f, 0f, 1f));
                    var lot = new GradeObstacles.Lot
                    {
                        Center = tr.m_Position.xz,
                        Right = math.normalizesafe(right.xz, new float2(1f, 0f)),
                        Forward = math.normalizesafe(fwd.xz, new float2(0f, 1f)),
                        Half = (float2)bd.m_LotSize * 4f,
                    };
                    if (m_Em.TryGetComponent(pr.m_Prefab, out BuildingTerraformData td))
                        lot.HasWindow = GradeObstacles.LotWindow(td.m_Smooth, td.m_FlatX0.y, td.m_FlatZ0.y, td.m_FlatX1.y, td.m_FlatZ1.y,
                                                                 td.m_DontRaise, td.m_DontLower, out lot.WinMin, out lot.WinMax);
                    into.Add(lot);
                }
            }
            finally
            {
                found.Dispose();
            }
        }
    }
}
