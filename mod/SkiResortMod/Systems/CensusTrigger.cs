// CensusTrigger: the trigger the lift census consumers share (LiftClearanceSystem, TrainPitchSystem, TowerNumberTileSystem). They keep
// LiftCensusSystem's edge list from its last build, a dirty flag with the reason that first set it, and the test "a built lift edge was
// updated" (a tower move or a span edit updates the lift edges; the census only rebuilds on Created / Deleted edges).

using System.Collections.Generic;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    internal sealed class CensusTrigger
    {
        /// <summary>The census's line edges from its last build (main thread).</summary>
        public readonly List<LiftCensus.Edge> Edges = new List<LiftCensus.Edge>();
        public bool Dirty;
        /// <summary>The reason that set Dirty first since the last pass.</summary>
        public string Why = "load";

        /// <summary>A load: not dirty, no edges (Why is kept, as before).</summary>
        public void Reset()
        {
            Dirty = false;
            Edges.Clear();
        }

        /// <summary>LiftCensusSystem built: take its edges and arm.</summary>
        public void TakeCensus(List<LiftCensus.Edge> edges)
        {
            Edges.Clear();
            Edges.AddRange(edges);
            Arm("census");
        }

        public void Arm(string why)
        {
            if (!Dirty)
                Why = why;
            Dirty = true;
        }

        /// <summary>Not dirty yet, edges known, and an edge of updatedEdges (Edge + Updated + PrefabRef, no Temp / Deleted) is a lift
        /// line (SkiPrefabCatalogSystem.LiftLineTypes, read only when the cheap tests pass).</summary>
        public bool LiftEdgeUpdated(World world, EntityQuery updatedEdges)
        {
            if (Dirty || Edges.Count == 0 || updatedEdges.IsEmptyIgnoreFilter)
                return false;
            IReadOnlyDictionary<Entity, LiftTypeDef> lines = world.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>().LiftLineTypes;
            EntityManager em = world.EntityManager;
            using (NativeArray<Entity> upd = updatedEdges.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < upd.Length; i++)
                    if (lines.ContainsKey(em.GetComponentData<PrefabRef>(upd[i]).m_Prefab))
                        return true;
            }
            return false;
        }
    }
}
