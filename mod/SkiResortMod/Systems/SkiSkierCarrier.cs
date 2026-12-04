// The ride carrier prefab SkiSkierCarrierA (1.1 L1), made in code: a clone of a grip prefab of ours under a new name, registered by
// SkiRiderSystem in OnGamePreload (before the save's prefab list is resolved, the LiftLineIconAsset precedent, GameManager.cs:1021-1028),
// so a saved carrier finds its prefab at load. A carrier entity is the clone's archetype minus Static, plus Stopped, Unspawned (never drawn),
// AmusementRideCart (ResidentAISystem leaves its riders alone) and SkiCustodyVehicle (the kind and m_Host). It has no Owner component at all
// (ownerless: no Owner(Entity.Null), the engine-contract Owner audit) and no LivePath. Uses: line anchors and holding anchors at a base
// station (L1), ski carriers (S1a).
// 1.0.6 does not know the name: a 1.1 save loaded there shows the carrier as a missing-prefab placeholder, and its SkiCustodyHeal releases
// the riders and deletes the placeholder (R1).
// Prefab ID: StaticObjectPrefab:SkiSkierCarrierA, name-only (no asset, so no hash). It comes from the name, so it is the same on every
// load, and a saved carrier resolves by it. Released 1.0.x saves hold no carrier (the prefab is new in 1.1). The clone drops the grip's
// ObsoleteIdentifiers: PrefabBase.Clone copies every component, and a pack grip (version 0) carries its own legacy ID
// StaticObjectPrefab:<grip> there (OnDeserialized -> MarkCurrentPrefabObsolete). PrefabSystem.AddPrefab files those rows as aliases of
// the clone, finds that the grip already holds them and logs "Duplicate prefab ID: ... (SkiSkierCarrierA)" (decompile 1.7.0f1,
// PrefabBase.cs:80-112 and :399-413, PrefabSystem.cs:156-181). The alias never resolved to the clone, so no save refers to it.
// Gate: preflight PREFABID (tools/check-prefab-id.js, rule CLONE).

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
                clone.Remove<ObsoleteIdentifiers>();   // the grip's legacy IDs stay the grip's, never an alias of the clone (header)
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
