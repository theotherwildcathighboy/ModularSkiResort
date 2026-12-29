// Op "census": everything that could pile up over repeated loads, compared with the last mark (1.1.2, the save / reload audit).
//   {op:"census", action:"mark"}   remember the counts and the prefab fingerprints now
//   {op:"census", action:"diff"}   what differs from the mark: city entities per component type and per prefab, buffer elements per type, and
//                                  prefab entities whose component bytes changed. `limit` rows per list (default 40).
//   {op:"census", action:"types", of:"451,247"}   the component type of each number (a crash dump shows types as numbers; flag bits are ignored)
// Run it paused, at the same point after each load. Read-only. The marks live in memory until the game quits.

using System;
using System.Collections.Generic;
using System.Linq;
using Game.Prefabs;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private sealed class CensusMark
        {
            public readonly Dictionary<string, long> Types = new Dictionary<string, long>();
            public readonly Dictionary<string, long> Elements = new Dictionary<string, long>();
            public readonly Dictionary<string, long> Prefabs = new Dictionary<string, long>();
            public readonly Dictionary<(int, Entity), ulong> PrefabBytes = new Dictionary<(int, Entity), ulong>();
            public int City, PrefabEntities;
        }

        private CensusMark m_CensusMark;

        /// <summary>The names of component type numbers. The numbers belong to this playset: another set of mods shifts them.</summary>
        private static JObject CensusTypes(string of)
        {
            var result = new JObject { ["count"] = TypeManager.GetTypeCount() };
            foreach (string part in (of ?? "").Split(','))
            {
                if (!int.TryParse(part.Trim(), out int raw))
                    continue;
                int index = raw & TypeManager.ClearFlagsMask;
                if (index <= 0 || index >= TypeManager.GetTypeCount())
                    continue;
                TypeManager.TypeInfo info = TypeManager.GetTypeInfo(new TypeIndex { Value = index });
                result[part.Trim()] = $"{info.Type?.FullName} (0x{info.TypeIndex.Value:x8}, {info.TypeSize} bytes)";
            }
            return result;
        }

        private JObject CensusCommand(JObject args)
        {
            string action = (string)args["action"] ?? "diff";
            if (action == "types")
                return CensusTypes((string)args["of"]);
            CensusMark now = TakeCensus();
            var result = new JObject { ["cityEntities"] = now.City, ["prefabEntities"] = now.PrefabEntities };
            if (action == "diff")
            {
                if (m_CensusMark == null)
                    throw new InvalidOperationException("no mark yet: run census action=mark first");
                int limit = (int?)args["limit"] ?? 40;
                result["cityEntitiesBefore"] = m_CensusMark.City;
                result["prefabEntitiesBefore"] = m_CensusMark.PrefabEntities;
                result["types"] = CensusDiff(m_CensusMark.Types, now.Types, limit);
                result["elements"] = CensusDiff(m_CensusMark.Elements, now.Elements, limit);
                result["prefabs"] = CensusDiff(m_CensusMark.Prefabs, now.Prefabs, limit);
                var changed = new Dictionary<int, List<Entity>>();
                foreach (KeyValuePair<(int, Entity), ulong> kv in now.PrefabBytes)
                {
                    if (m_CensusMark.PrefabBytes.TryGetValue(kv.Key, out ulong old) && old == kv.Value)
                        continue;
                    if (!changed.TryGetValue(kv.Key.Item1, out List<Entity> list))
                        changed[kv.Key.Item1] = list = new List<Entity>();
                    list.Add(kv.Key.Item2);
                }
                var bytes = new JObject();
                foreach (KeyValuePair<int, List<Entity>> kv in changed.OrderByDescending(k => k.Value.Count).Take(limit))
                    bytes[CensusName(kv.Key)] = $"{kv.Value.Count}: " + string.Join(", ", kv.Value.Take(4).Select(CensusPrefabName));
                result["prefabData"] = bytes;
            }
            else if (action == "mark")
                m_CensusMark = now;
            else
                throw new ArgumentException("action must be mark, diff or types");
            return result;
        }

        private static JObject CensusDiff(Dictionary<string, long> before, Dictionary<string, long> now, int limit)
        {
            var rows = before.Keys.Union(now.Keys)
                .Select(k => (k, a: before.TryGetValue(k, out long x) ? x : 0, b: now.TryGetValue(k, out long y) ? y : 0))
                .Where(r => r.a != r.b).OrderByDescending(r => Math.Abs(r.b - r.a)).ToList();
            var o = new JObject { ["_differ"] = rows.Count };
            foreach ((string k, long a, long b) in rows.Take(limit))
                o[k] = $"{a} -> {b}";
            return o;
        }

        private static string CensusName(int typeIndex) => TypeManager.GetType(new TypeIndex { Value = typeIndex })?.FullName ?? typeIndex.ToString();

        private string CensusPrefabName(Entity e)
        {
            return World.GetExistingSystemManaged<PrefabSystem>().TryGetPrefab(e, out PrefabBase p) && p != null ? p.name : $"{e.Index}:{e.Version}";
        }

        private unsafe CensusMark TakeCensus()
        {
            var m = new CensusMark();
            EntityManager.CompleteAllTrackedJobs();
            var names = new Dictionary<int, string>();
            var prefabCounts = new Dictionary<Entity, long>();
            ComponentTypeHandle<PrefabRef> refHandle = GetComponentTypeHandle<PrefabRef>(isReadOnly: true);
            EntityTypeHandle entityHandle = GetEntityTypeHandle();
            using (EntityQuery q = EntityManager.CreateEntityQuery(new EntityQueryDesc
                   { All = new ComponentType[0], Options = EntityQueryOptions.IncludeDisabledEntities | EntityQueryOptions.IgnoreComponentEnabledState }))
            using (NativeArray<ArchetypeChunk> chunks = q.ToArchetypeChunkArray(Allocator.TempJob))
            {
                foreach (ArchetypeChunk chunk in chunks)
                {
                    bool prefab = chunk.Has<PrefabData>();
                    if (prefab) m.PrefabEntities += chunk.Count; else m.City += chunk.Count;
                    NativeArray<Entity> entities = chunk.GetNativeArray(entityHandle);
                    if (!prefab && chunk.Has<PrefabRef>())
                        foreach (PrefabRef r in chunk.GetNativeArray(ref refHandle))
                            prefabCounts[r.m_Prefab] = (prefabCounts.TryGetValue(r.m_Prefab, out long c) ? c : 0) + 1;
                    using (NativeArray<ComponentType> types = chunk.Archetype.GetComponentTypes(Allocator.Temp))
                    {
                        foreach (ComponentType t in types)
                        {
                            int id = t.TypeIndex.Value;
                            if (!names.TryGetValue(id, out string name))
                                names[id] = name = CensusName(id);
                            if (!prefab)
                                m.Types[name] = (m.Types.TryGetValue(name, out long c) ? c : 0) + chunk.Count;
                            if (t.IsZeroSized || t.IsSharedComponent || t.IsManagedComponent || t.IsChunkComponent || name == "Unity.Entities.Entity")
                                continue;
                            if (t.IsBuffer)
                            {
                                DynamicComponentTypeHandle h = EntityManager.GetDynamicComponentTypeHandle(ComponentType.ReadOnly(t.TypeIndex));
                                var buffers = chunk.GetUntypedBufferAccessor(ref h);
                                long total = 0;
                                int size = TypeManager.GetTypeInfo(t.TypeIndex).ElementSize;
                                for (int i = 0; i < buffers.Length; i++)
                                {
                                    byte* p = (byte*)buffers.GetUnsafeReadOnlyPtrAndLength(i, out int length);
                                    total += length;
                                    if (prefab)
                                        m.PrefabBytes[(id, entities[i])] = CensusHash(p, length * size) ^ (ulong)length;
                                }
                                if (!prefab)
                                    m.Elements[name] = (m.Elements.TryGetValue(name, out long c) ? c : 0) + total;
                            }
                            else if (prefab)
                            {
                                DynamicComponentTypeHandle h = EntityManager.GetDynamicComponentTypeHandle(ComponentType.ReadOnly(t.TypeIndex));
                                int size = TypeManager.GetTypeInfo(t.TypeIndex).TypeSize;
                                NativeArray<byte> data = chunk.GetDynamicComponentDataArrayReinterpret<byte>(ref h, size);
                                byte* p = (byte*)Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(data);
                                for (int i = 0; i < chunk.Count; i++)
                                    m.PrefabBytes[(id, entities[i])] = CensusHash(p + i * size, size);
                            }
                        }
                    }
                }
            }
            foreach (KeyValuePair<Entity, long> kv in prefabCounts)
            {
                string name = CensusPrefabName(kv.Key);
                m.Prefabs[name] = (m.Prefabs.TryGetValue(name, out long c) ? c : 0) + kv.Value;
            }
            return m;
        }

        private static unsafe ulong CensusHash(byte* p, int n)
        {
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < n; i++)
                h = unchecked((h ^ p[i]) * 1099511628211UL);
            return h;
        }
    }
}
