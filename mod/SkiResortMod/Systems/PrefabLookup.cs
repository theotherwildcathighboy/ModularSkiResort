// PrefabLookup: our prefabs by name (PIPELINE.md section 6, PREFABID idiom), one shared copy for every system that resolves them.
//
// The PrefabID fast path finds a prefab without an asset hash only (tools/check-prefab-id.js header). The Editor-saved pack prefabs
// (runs, lodges, carriers) and every prefab on a dev world miss it, so each miss falls back to a name scan over a caller's query.
// The scan takes ONE snapshot of that query per call and walks it once for every missed name (first match in query order wins),
// as SkiRunLayerRules.Resolve did. Callers keep their own cache / retry rule (some cache forever, some retry while nothing resolved).
// FindGear: the gear prefabs the ski carrier and the rider gear systems both create live entities of. SpawnLiveProp: never-saved props.

using System;
using System.Collections.Generic;
using System.Reflection;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Rendering;
using Game.Routes;   // LivePath
using Unity.Collections;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    /// <summary>One resolved gear object prefab (skis, board, poles) of the ski carrier and the rider gear systems.</summary>
    internal struct GearPrefab
    {
        public Entity Prefab;
        public EntityArchetype Archetype;
        /// <summary>Archetype without Static, with Stopped and LivePath: the never-saved gear entity in one structural change. Default
        /// (not Valid) when it could not be made: the creator then makes those changes one by one.</summary>
        public EntityArchetype Live;
    }

    internal static class PrefabLookup
    {
        /// <summary>A gear object prefab by name (Resolve over <paramref name="objects"/>, a PrefabData + ObjectData query) and its live
        /// archetype; default when the prefab is missing or has no object archetype. Callers resolve once per load.</summary>
        public static GearPrefab FindGear(PrefabSystem prefabs, EntityQuery objects, EntityManager em, string name)
        {
            Entity e = Resolve(prefabs, objects, nameof(StaticObjectPrefab), name);
            if (e == Entity.Null || !em.HasComponent<ObjectData>(e))
                return default;
            EntityArchetype a = em.GetComponentData<ObjectData>(e).m_Archetype;
            return a.Valid ? new GearPrefab { Prefab = e, Archetype = a, Live = LiveGearArchetype(em, a) } : default;
        }

        /// <summary>The prefab archetype minus Static, plus Stopped, InterpolatedTransform and LivePath (SkiCarrierRules.SwapTypes); default on
        /// any failure. CreateGearOf sets InterpolatedTransform right after the create: in the archetype, that set is no second structural
        /// change (a gear prop's prefab archetype has none).</summary>
        private static EntityArchetype LiveGearArchetype(EntityManager em, EntityArchetype prefab) =>
            SwappedArchetype(em, prefab, new[] { ComponentType.ReadWrite<Stopped>(), ComponentType.ReadWrite<InterpolatedTransform>() });

        /// <summary>The never-saved prop archetype of a prefab archetype (the TrailSignSystem.SignArchetypeOf idiom): minus Static, plus
        /// Stopped (the culling query takes Moving or Stopped), InterpolatedTransform (the render copy) and LivePath (the saver's skip).
        /// Default on any failure: SpawnLiveProp then takes the five-call path. CreateArchetype waits for the jobs in flight like a
        /// structural change (EntityManager.CreateArchetype: PrepareForAdditiveStructuralChanges), so make it once per prefab per load.</summary>
        public static EntityArchetype LivePropArchetype(EntityManager em, EntityArchetype prefab) =>
            SwappedArchetype(em, prefab, new[] { ComponentType.ReadWrite<Stopped>(), ComponentType.ReadWrite<InterpolatedTransform>() });

        /// <summary>One never-saved prop of <paramref name="prefab"/>: ONE structural change with a valid <paramref name="live"/> archetype
        /// (LivePropArchetype), else the prefab archetype and four more. Created and Updated come with the archetype (the first culling pass).
        /// The PseudoRandomSeed is written when the archetype has one.</summary>
        public static Entity SpawnLiveProp(EntityManager em, Entity prefab, EntityArchetype live, EntityArchetype prefabArchetype,
            Transform transform, ushort seed)
        {
            Entity prop;
            using (var one = new NativeArray<Entity>(1, Allocator.Temp))
            {
                em.CreateEntity(live.Valid ? live : prefabArchetype, one);
                prop = one[0];
            }
            if (!live.Valid)
            {
                em.RemoveComponent<Static>(prop);
                em.AddComponent<Stopped>(prop);
                em.AddComponent<InterpolatedTransform>(prop);
                em.AddComponent<LivePath>(prop);
            }
            em.SetComponentData(prop, new PrefabRef(prefab));
            em.SetComponentData(prop, transform);
            em.SetComponentData(prop, new InterpolatedTransform(transform));
            if (em.HasComponent<PseudoRandomSeed>(prop))
                em.SetComponentData(prop, new PseudoRandomSeed(seed));
            return prop;
        }

        /// <summary>The prefab archetype minus Static, plus <paramref name="add"/> and LivePath (SkiCarrierRules.SwapTypes; every live
        /// object made here is never saved, gate NEVERSAVED); default on any failure.</summary>
        private static EntityArchetype SwappedArchetype(EntityManager em, EntityArchetype prefab, ComponentType[] add)
        {
            try
            {
                if (!prefab.Valid)
                    return default;
                using (NativeArray<ComponentType> types = prefab.GetComponentTypes(Allocator.Temp))
                {
                    var list = new List<ComponentType>(types.Length + add.Length);
                    foreach (ComponentType t in types)
                        list.Add(t);
                    var added = new List<ComponentType>(add);
                    List<ComponentType> swapped = SkiCarrierRules.SwapTypes(list, t => t.TypeIndex, ComponentType.ReadWrite<Static>(),
                        Plus(added, ComponentType.ReadWrite<LivePath>()));
                    return ArchetypeOf(em, swapped);
                }
            }
            catch (Exception)
            {
                return default;
            }
        }

        private static EntityArchetype ArchetypeOf(EntityManager em, List<ComponentType> types)
        {
            MethodInfo create = SkiCarrierSystem.NativeArchetypeOverload();
            if (create == null)
                return default;
            using (var native = new NativeArray<ComponentType>(types.ToArray(), Allocator.Temp))
                return (EntityArchetype)create.Invoke(em, new object[] { native });
        }

        /// <summary>The archetype <paramref name="from"/> plus those of <paramref name="more"/> it lacks (<paramref name="added"/> of them), for
        /// buildings that are saved like any other. The same archetype when it lacks none, default on any failure.</summary>
        public static EntityArchetype WithTypes(EntityManager em, EntityArchetype from, List<ComponentType> more, out int added)
        {
            added = 0;
            try
            {
                if (!from.Valid)
                    return default;
                using (NativeArray<ComponentType> types = from.GetComponentTypes(Allocator.Temp))
                {
                    var list = new List<ComponentType>(types.Length + more.Count);
                    foreach (ComponentType t in types)
                        list.Add(t);
                    foreach (ComponentType m in more)
                    {
                        bool has = false;
                        foreach (ComponentType t in list)
                            has |= t.TypeIndex == m.TypeIndex;
                        if (has)
                            continue;
                        list.Add(m);
                        added++;
                    }
                    return added == 0 ? from : ArchetypeOf(em, list);
                }
            }
            catch (Exception)
            {
                return default;
            }
        }

        private static ComponentType[] Plus(List<ComponentType> types, ComponentType more)
        {
            types.Add(more);
            return types.ToArray();
        }

        /// <summary>Each name to its prefab entity (Entity.Null when missing). The scan matches by name alone.</summary>
        public static Entity[] Resolve(PrefabSystem prefabs, EntityQuery scan, string type, IReadOnlyList<string> names)
        {
            var entities = new Entity[names.Count];
            Resolve<PrefabBase>(prefabs, scan, type, names, entities, null);
            return entities;
        }

        /// <summary>One name; Entity.Null when missing.</summary>
        public static Entity Resolve(PrefabSystem prefabs, EntityQuery scan, string type, string name) =>
            Resolve(prefabs, scan, type, new[] { name })[0];

        /// <summary>Fills entities (and bases when given) per name; returns the number still missing. With bases, a match counts only
        /// when its managed prefab is a T (fast path and scan alike); without, the scan matches by name alone.</summary>
        public static int Resolve<T>(PrefabSystem prefabs, EntityQuery scan, string type, IReadOnlyList<string> names, Entity[] entities,
            T[] bases) where T : PrefabBase
        {
            int missing = 0;
            for (int i = 0; i < names.Count; i++)
            {
                entities[i] = Entity.Null;
                if (prefabs.TryGetPrefab(new PrefabID(type, names[i]), out PrefabBase p) && p is T t && prefabs.TryGetEntity(p, out Entity e) &&
                    e != Entity.Null)
                {
                    entities[i] = e;
                    if (bases != null)
                        bases[i] = t;
                }
                else
                    missing++;
            }
            if (missing == 0)
                return 0;
            using (NativeArray<Entity> candidates = scan.ToEntityArray(Allocator.Temp))
            {
                for (int c = 0; c < candidates.Length && missing > 0; c++)
                {
                    string name = prefabs.GetPrefabName(candidates[c]);
                    for (int i = 0; i < names.Count; i++)
                    {
                        if (entities[i] != Entity.Null || name != names[i])
                            continue;
                        if (bases != null)
                        {
                            if (!prefabs.TryGetPrefab(candidates[c], out PrefabBase scanned) || !(scanned is T st))
                                continue;
                            bases[i] = st;
                        }
                        entities[i] = candidates[c];
                        missing--;
                    }
                }
            }
            return missing;
        }

        /// <summary>Resolve, then each found prefab goes into found. A missing name logs "{missLog} '{name}' not found (tolerated)", a
        /// found one "{foundLog} '{name}'" when foundLog is set. Returns the number found.</summary>
        public static int ResolveInto(PrefabSystem prefabs, EntityQuery scan, string type, IReadOnlyList<string> names, ICollection<Entity> found,
            string missLog, string foundLog = null) =>
            ResolveInto(prefabs, scan, type, names, _ => found, missLog, foundLog);

        /// <summary>As ResolveInto, with one set per name (sets[i] takes names[i]).</summary>
        public static int ResolveInto(PrefabSystem prefabs, EntityQuery scan, string type, IReadOnlyList<string> names,
            IReadOnlyList<ICollection<Entity>> sets, string missLog, string foundLog = null) =>
            ResolveInto(prefabs, scan, type, names, i => sets[i], missLog, foundLog);

        private static int ResolveInto(PrefabSystem prefabs, EntityQuery scan, string type, IReadOnlyList<string> names,
            Func<int, ICollection<Entity>> setOf, string missLog, string foundLog)
        {
            Entity[] entities = Resolve(prefabs, scan, type, names);
            int found = 0;
            for (int i = 0; i < names.Count; i++)
            {
                if (entities[i] == Entity.Null)
                {
                    Mod.Log.Info($"{missLog} '{names[i]}' not found (tolerated)");
                    continue;
                }
                setOf(i).Add(entities[i]);
                found++;
                if (foundLog != null)
                    Mod.Log.Info($"{foundLog} '{names[i]}'");
            }
            return found;
        }
    }
}
