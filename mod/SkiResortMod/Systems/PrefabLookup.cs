// PrefabLookup: our prefabs by name (PIPELINE.md section 6, PREFABID idiom), one shared copy for every system that resolves them.
//
// The PrefabID fast path finds a prefab without an asset hash only (tools/check-prefab-id.js header). The Editor-saved pack prefabs
// (runs, lodges, carriers) and every prefab on a dev world miss it, so each miss falls back to a name scan over a caller's query.
// The scan takes ONE snapshot of that query per call and walks it once for every missed name (first match in query order wins),
// as SkiRunLayerRules.Resolve did. Callers keep their own cache / retry rule (some cache forever, some retry while nothing resolved).

using System;
using System.Collections.Generic;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    internal static class PrefabLookup
    {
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
