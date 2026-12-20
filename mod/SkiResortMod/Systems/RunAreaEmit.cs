// The run-area idioms shared by the tools and systems that read or delete run areas: the terrain y of a point, an area's node ring, and
// the bulldozer-shape and owner-cascade deletes. No state: the callers keep their own phases, queries and logs.
// Engine notes: EngineNotes/QuickRunsToolSystem.md

using Colossal.Mathematics;
using Game.Common;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    internal static class RunAreaEmit
    {
        /// <summary>The terrain point under xz (y 0 while the height data is not created).</summary>
        public static float3 Ground(ref TerrainHeightData hd, float2 xz)
        {
            var p = new float3(xz.x, 0f, xz.y);
            if (hd.isCreated)
                p.y = TerrainUtils.SampleHeight(ref hd, p);
            return p;
        }

        /// <summary>The outline of a run or other area as xz points plus its bounds. Null (bounds default) under 3 nodes. The one reader of
        /// an area's Node buffer for the scan, the cat track tool's obstacles and the tree filler's holes (RunOutlineRules is a pure file
        /// and cannot take an EntityManager).</summary>
        public static float2[] ReadRing(EntityManager em, Entity e, out Bounds2 bounds)
        {
            bounds = default;
            DynamicBuffer<Game.Areas.Node> nodes = em.GetBuffer<Game.Areas.Node>(e, true);
            if (nodes.Length < 3)
                return null;
            var ring = new float2[nodes.Length];
            float2 mn = new float2(float.MaxValue), mx = new float2(float.MinValue);
            for (int k = 0; k < nodes.Length; k++)
            {
                ring[k] = nodes[k].m_Position.xz;
                mn = math.min(mn, ring[k]);
                mx = math.max(mx, ring[k]);
            }
            bounds = new Bounds2(mn, mx);
            return ring;
        }

        /// <summary>ReadRing with the node heights (the glade planner's hole rings are float3). Bounds are still xz.</summary>
        public static float3[] ReadRing3(EntityManager em, Entity e, out Bounds2 bounds)
        {
            bounds = default;
            DynamicBuffer<Game.Areas.Node> nodes = em.GetBuffer<Game.Areas.Node>(e, true);
            if (nodes.Length < 3)
                return null;
            var ring = new float3[nodes.Length];
            float2 mn = new float2(float.MaxValue), mx = new float2(float.MinValue);
            for (int k = 0; k < nodes.Length; k++)
            {
                ring[k] = nodes[k].m_Position;
                mn = math.min(mn, ring[k].xz);
                mx = math.max(mx, ring[k].xz);
            }
            bounds = new Bounds2(mn, mx);
            return ring;
        }

        /// <summary>Plain Deleted with Applied / Created / Updated stripped (the SkiRunGateCascadeSystem idiom, and CleanUpSystem destroys
        /// it at frame end), through the EntityManager on the main thread. The caller checks that the entity is still the one it
        /// means.</summary>
        public static void DeleteLikeBulldozer(EntityManager em, Entity e)
        {
            if (em.HasComponent<Applied>(e))
                em.RemoveComponent<Applied>(e);
            if (em.HasComponent<Created>(e))
                em.RemoveComponent<Created>(e);
            if (em.HasComponent<Updated>(e))
                em.RemoveComponent<Updated>(e);
            em.AddComponent<Deleted>(e);
        }

        /// <summary>The vanilla owner-cascade shape (SubElementDeleteSystem.cs:78-79, SubObjectSystem.cs:1241-1242) for a batch: remove
        /// Applied / Created / Updated where present, add Deleted, through the EntityManager array overloads (precedents: AddComponent
        /// over a NativeList, DebugSystem.cs:2900; RemoveComponent over an array, MapTileSystem.cs:142). Each remove batch holds only
        /// entities that have the component, so no call depends on how the batch API treats a missing one (unverified). The caller
        /// collects entities from a query that excludes Deleted, so none has it yet.</summary>
        public static void DeleteLikeOwnerCascade(EntityManager em, NativeList<Entity> entities)
        {
            if (entities.Length == 0)
                return;
            var applied = new NativeList<Entity>(4, Allocator.Temp);
            var created = new NativeList<Entity>(4, Allocator.Temp);
            var updated = new NativeList<Entity>(4, Allocator.Temp);
            try
            {
                for (int i = 0; i < entities.Length; i++)
                {
                    Entity e = entities[i];
                    if (em.HasComponent<Applied>(e))
                        applied.Add(e);
                    if (em.HasComponent<Created>(e))
                        created.Add(e);
                    if (em.HasComponent<Updated>(e))
                        updated.Add(e);
                }
                if (applied.Length > 0)
                    em.RemoveComponent<Applied>(applied.AsArray());
                if (created.Length > 0)
                    em.RemoveComponent<Created>(created.AsArray());
                if (updated.Length > 0)
                    em.RemoveComponent<Updated>(updated.AsArray());
                em.AddComponent<Deleted>(entities.AsArray());
            }
            finally
            {
                applied.Dispose();
                created.Dispose();
                updated.Dispose();
            }
        }
    }
}
