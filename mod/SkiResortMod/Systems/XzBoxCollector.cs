// XzBoxCollector: the search-tree iterator that collects every entity whose xz bounds meet a box (the tree's own Intersect test, once
// per node and once per item). The rider's walk-lane search and deck seats, the boot-walk route, the Panorama scans, the Quick runs net
// scan, the coach roads, the hazard sheds, the snow shed tooltip and the lodge parking census share it. Burst-safe (used inside jobs too).

using Colossal.Collections;
using Colossal.Mathematics;
using Game.Common;
using Unity.Collections;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    internal struct XzBoxCollector : INativeQuadTreeIterator<Entity, QuadTreeBoundsXZ>, IUnsafeQuadTreeIterator<Entity, QuadTreeBoundsXZ>
    {
        public Bounds2 Bounds;
        public NativeList<Entity> Results;

        public XzBoxCollector(Bounds2 bounds, NativeList<Entity> results)
        {
            Bounds = bounds;
            Results = results;
        }

        public bool Intersect(QuadTreeBoundsXZ bounds) => MathUtils.Intersect(bounds.m_Bounds.xz, Bounds);

        public void Iterate(QuadTreeBoundsXZ bounds, Entity entity)
        {
            if (MathUtils.Intersect(bounds.m_Bounds.xz, Bounds))
                Results.Add(entity);
        }
    }
}
