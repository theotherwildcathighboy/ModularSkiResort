// The homes around a Ski Bus Stop, for two jobs: SkiDaySystem.BusHomesJob (who takes the bus this morning) and SkiBusWalkOverlaySystem.CountJob
// (who would, while the stop is being placed). Both look at the same buildings.
// Burst-safe. Each job holds its own lookups: tools/game-surface-check.js reads them from the job.

using Colossal.Collections;
using Colossal.Mathematics;
using Game.Buildings;
using Game.Common;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    internal static class SkiBusHomes
    {
        /// <summary>The buildings with a lot in the box around <paramref name="at"/>, into an empty list. Without <paramref name="reachM"/>: the walk to a
        /// stop.</summary>
        public static void Around(NativeQuadTree<Entity, QuadTreeBoundsXZ> objects, float2 at, NativeList<Entity> found, float reachM = SkiBusPlanRules.WalkM)
        {
            found.Clear();
            var it = new XzBoxCollector(new Bounds2(at - reachM, at + reachM), found) { Only = BoundsMask.HasLot };
            objects.Iterate(ref it);
        }

        /// <summary>A building with renters, and where it stands.</summary>
        public static bool TryRented(Entity e, in ComponentLookup<Building> buildings, in ComponentLookup<Game.Objects.Transform> transforms,
                                     in BufferLookup<Renter> renters, out DynamicBuffer<Renter> rented, out float2 xz)
        {
            xz = default;
            rented = default;
            if (!buildings.HasComponent(e) || !renters.TryGetBuffer(e, out rented) || rented.Length == 0 || !transforms.TryGetComponent(e, out Game.Objects.Transform t))
                return false;
            xz = t.m_Position.xz;
            return true;
        }
    }
}
