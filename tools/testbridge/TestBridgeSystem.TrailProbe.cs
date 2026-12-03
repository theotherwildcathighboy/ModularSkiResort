// T1 trail-entity probe census (round r8/t1-spikes, PLAN-1.1 T1, LQ1 / LQ3 / LQ4). Read-only, and independent of the ski mod's assembly, so
// the same op runs in a 1.1 dev load, a mod-less load and a 1.0.5 / 1.0.6 load of the same save.
// Op: {op:"trailprobe", names: ["Probe Trail Alpha", ...] (optional), limit: 40}
//   entities         every entity in the world (sum over all chunks of EntityManager.UniversalQuery, Prefab and Disabled included)
//   emptyEntities    entities whose archetype has no component at all: what a load leaves of an entity whose every saved block was
//                    skipped (EntityDeserializer creates each saved entity with the archetype of its KNOWN types only)
//   smallArchetypes  archetypes with at most 3 component types, their types and entity counts (the probe husks show up here)
//   probeTypes       entity count per component type whose name holds "Probe" or "SkiTrail" (absent when the type is not loaded)
//   customNames      every NameSystem custom name on an entity without PrefabRef (prefab-less), with its component types; plus the
//                    count of all custom names. With `names`, also the entities holding exactly those names, prefab or not.
// Cost: one pass over the chunks (no per-entity call); call it once per load, never per frame.

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Game.Prefabs;
using Game.UI;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private JObject TrailProbeCommand(JObject args)
        {
            int limit = args["limit"] != null ? (int)args["limit"] : 40;
            var wanted = new HashSet<string>();
            if (args["names"] is JArray na)
                foreach (JToken t in na)
                    wanted.Add((string)t);

            long total = 0, empty = 0;
            var small = new Dictionary<string, long>();
            var probeTypes = new Dictionary<string, long>();
            using (NativeArray<ArchetypeChunk> chunks = EntityManager.UniversalQuery.ToArchetypeChunkArray(Allocator.Temp))
            {
                for (int i = 0; i < chunks.Length; i++)
                {
                    ArchetypeChunk c = chunks[i];
                    total += c.Count;
                    using (NativeArray<ComponentType> types = c.Archetype.GetComponentTypes(Allocator.Temp))
                    {
                        var names = new List<string>();
                        for (int k = 0; k < types.Length; k++)
                        {
                            Type mt = types[k].GetManagedType();
                            string n = mt != null ? mt.FullName : types[k].ToString();
                            if (n == "Unity.Entities.Simulate")
                                continue;
                            names.Add(n);
                            if (n.Contains("Probe") || n.Contains("SkiTrail"))
                            {
                                probeTypes.TryGetValue(n, out long pc);
                                probeTypes[n] = pc + c.Count;
                            }
                        }
                        if (names.Count == 0)
                            empty += c.Count;
                        if (names.Count <= 3)
                        {
                            names.Sort(StringComparer.Ordinal);
                            string key = names.Count == 0 ? "(none)" : string.Join(" + ", names);
                            small.TryGetValue(key, out long sc);
                            small[key] = sc + c.Count;
                        }
                    }
                }
            }

            var smallArr = new JArray();
            foreach (KeyValuePair<string, long> kv in small)
                smallArr.Add(new JObject { ["types"] = kv.Key, ["entities"] = kv.Value });
            var probeArr = new JObject();
            foreach (KeyValuePair<string, long> kv in probeTypes)
                probeArr[kv.Key] = kv.Value;

            NameSystem names2 = World.GetOrCreateSystemManaged<NameSystem>();
            var named = new JArray();
            int allNamed = 0;
            using (EntityQuery q = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<CustomName>()))
            using (NativeArray<Entity> es = q.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < es.Length; i++)
                {
                    Entity e = es[i];
                    bool has = names2.TryGetCustomName(e, out string custom);
                    if (has)
                        allNamed++;
                    bool prefabLess = !EntityManager.HasComponent<PrefabRef>(e);
                    if (!(prefabLess || (has && wanted.Contains(custom))) || named.Count >= limit)
                        continue;
                    var types = new JArray();
                    using (NativeArray<ComponentType> ct = EntityManager.GetComponentTypes(e, Allocator.Temp))
                        for (int k = 0; k < ct.Length; k++)
                        {
                            Type mt = ct[k].GetManagedType();
                            types.Add(mt != null ? mt.Name : ct[k].ToString());
                        }
                    named.Add(new JObject
                    {
                        ["id"] = $"{e.Index}:{e.Version}",
                        ["name"] = has ? custom : null,
                        ["prefabLess"] = prefabLess,
                        ["types"] = types,
                    });
                }
            }
            return new JObject
            {
                ["entities"] = total,
                ["emptyEntities"] = empty,
                ["smallArchetypes"] = smallArr,
                ["probeTypes"] = probeArr,
                ["customNamesTotal"] = allNamed,
                ["customNames"] = named,
            };
        }
    }
}
