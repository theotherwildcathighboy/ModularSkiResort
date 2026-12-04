// The ride carrier prefab SkiSkierCarrierA (1.1 L1), made in code: a clone of a grip prefab of ours under a new name, registered by
// SkiRiderSystem in OnGamePreload (before the save's prefab list is resolved, the LiftLineIconAsset precedent, GameManager.cs:1021-1028),
// so a saved carrier finds its prefab at load. A carrier entity is the clone's archetype minus Static, plus Stopped, Unspawned (never drawn),
// AmusementRideCart (ResidentAISystem leaves its riders alone) and SkiCustodyVehicle (the kind and m_Host). It has no Owner component at all
// (ownerless: no Owner(Entity.Null), the engine-contract Owner audit) and no LivePath. Uses: line anchors and holding anchors at a base
// station (L1), ski carriers (S1a).
// 1.0.6 does not know the name: a 1.1 save loaded there shows the carrier as a missing-prefab placeholder, and its SkiCustodyHeal releases
// the riders and deletes the placeholder (R1).

using System.Collections.Generic;
using Game.Prefabs;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    internal static class SkiSkierCarrier
    {
        internal const string PrefabName = "SkiSkierCarrierA";

        /// <summary>The grip prefabs the clone may come from, in order (the first one loaded wins). All invisible once Unspawned.</summary>
        private static readonly string[] s_Sources =
        {
            SkiCatalog.Names.GripDetachable, SkiCatalog.Names.GripFixedGrip, SkiCatalog.Names.GripGondola,
        };

        /// <summary>The registered prefab's entity, or Entity.Null.</summary>
        internal static Entity Find(PrefabSystem prefabs)
        {
            // PrefabID name-only: code-made (AddPrefab below: no asset, so no hash)
            if (prefabs.TryGetPrefab(new PrefabID(nameof(StaticObjectPrefab), PrefabName), out PrefabBase p) && p != null &&
                prefabs.TryGetEntity(p, out Entity e))
                return e;
            return Entity.Null;
        }

        /// <summary>Clones the first loaded grip prefab as SkiSkierCarrierA. The grips come from the catalog's resolved grip view (a pack
        /// prefab is filed under its asset hash: never a name-only PrefabID, PIPELINE PREFABID). <paramref name="report"/> is one log
        /// sentence either way.</summary>
        internal static bool Register(PrefabSystem prefabs, IEnumerable<Entity> grips, out string report)
        {
            if (Find(prefabs) != Entity.Null)
            {
                report = $"{PrefabName} already registered this session";
                return true;
            }
            var byName = new Dictionary<string, PrefabBase>();
            foreach (Entity e in grips)
                if (prefabs.TryGetPrefab(e, out PrefabBase p) && p != null)
                    byName[p.name] = p;
            foreach (string source in s_Sources)
            {
                if (!byName.TryGetValue(source, out PrefabBase grip))
                    continue;
                PrefabBase clone = grip.Clone(PrefabName);
                if (!prefabs.AddPrefab(clone))
                {
                    report = $"PrefabSystem.AddPrefab rejected {PrefabName} (from {source})";
                    return false;
                }
                report = $"registered {PrefabName} (a clone of {source}; drawn never: Unspawned)";
                return true;
            }
            report = $"no grip prefab of ours is loaded ({string.Join(", ", s_Sources)}); {PrefabName} not registered";
            return false;
        }

        /// <summary>True once the prefab's archetype is set (the PrefabSystem update after AddPrefab).</summary>
        internal static bool Ready(EntityManager em, Entity prefab) =>
            prefab != Entity.Null && em.HasComponent<ObjectData>(prefab) && em.GetComponentData<ObjectData>(prefab).m_Archetype.Valid;
    }
}
