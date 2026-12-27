// tools/testbridge/TestBridgeSystem.HazardDestroy.cs - the `hazard destroy` op is never silent. Vanilla's DestroySystem (1.7.0f1
// Game.Objects/DestroySystem.cs:112-197) adds Destroyed to any object with a PrefabRef that is not already Destroyed, but a later system
// can take it away again (SubObjectSystem's reuse of a sub-object, :2839-2856), so the op:
//   - refuses (a clear error) a building that is Temp, Deleted or already Destroyed;
//   - replies the building's facts before the events (Owner chain, Temp / Hidden / Deleted, the prefab's geometry flags);
//   - watches the building for DestroyWatchFrames UI frames: one bridge log line per destroy ("Destroyed set", or a "!!!" line with the
//     facts when it was set and removed again, or never set);
//   - `hazard destroyCheck {id}` replies the watch record (state "watching", "destroyed", "healed" or "never").
// Dev bridge code, never player code. A forced state: never save after a destroy.
using System;
using System.Collections.Generic;
using Colossal.Entities;
using Game.Common;
using Game.Prefabs;
using Game.Tools;
using Newtonsoft.Json.Linq;
using Unity.Entities;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        /// <summary>UI frames the op watches a destroyed building (about 2 s at 60 fps; DestroySystem runs in Modification2 every frame).</summary>
        private const int DestroyWatchFrames = 120;

        private sealed class DestroyWatch
        {
            public Entity Building;
            public string Id, Prefab;
            public JObject Facts;
            public int Frames, FirstSeen = -1, RemovedAt = -1;
            public string State = "watching";
        }

        private readonly Dictionary<Entity, DestroyWatch> m_DestroyWatch = new Dictionary<Entity, DestroyWatch>();
        private readonly List<Entity> m_DestroyNext = new List<Entity>();

        /// <summary>Modification1: the Damage + Destroy events of the buildings that the ops named. An op runs in UIUpdate, after the frame's
        /// Modification phases: PrepareCleanUpSystem can remove an event made there before DestroySystem (Modification2) sees it.</summary>
        internal void TickDestroyEvents()
        {
            if (m_DestroyNext.Count == 0)
                return;
            EntityArchetype dmg = EntityManager.CreateArchetype(ComponentType.ReadWrite<Game.Common.Event>(), ComponentType.ReadWrite<Game.Objects.Damage>());
            EntityArchetype des = EntityManager.CreateArchetype(ComponentType.ReadWrite<Game.Common.Event>(), ComponentType.ReadWrite<Game.Objects.Destroy>());
            using (var created = new Unity.Collections.NativeArray<Entity>(1, Unity.Collections.Allocator.Temp))
            {
                foreach (Entity b in m_DestroyNext)
                {
                    if (!EntityManager.Exists(b) || EntityManager.HasComponent<Deleted>(b) || EntityManager.HasComponent<Destroyed>(b))
                        continue;
                    EntityManager.CreateEntity(dmg, created);
                    EntityManager.SetComponentData(created[0], new Game.Objects.Damage(b, new Unity.Mathematics.float3(1f, 0f, 0f)));
                    EntityManager.CreateEntity(des, created);
                    EntityManager.SetComponentData(created[0], new Game.Objects.Destroy(b, Entity.Null));
                }
            }
            m_DestroyNext.Clear();
        }

        /// <summary>The facts that decide whether vanilla's Destroy sticks on a building (see the file header).</summary>
        private JObject DestroyFacts(Entity b)
        {
            var chain = new JArray();
            Entity e = b;
            for (int i = 0; i < 8 && EntityManager.TryGetComponent(e, out Game.Common.Owner o) && o.m_Owner != Entity.Null; i++)
            {
                e = o.m_Owner;
                string kind = EntityManager.HasComponent<Game.Net.Node>(e) ? "node" : EntityManager.HasComponent<Game.Net.Edge>(e) ? "edge" :
                    EntityManager.HasComponent<Game.Buildings.Building>(e) ? "building" : "object";
                chain.Add($"{EntityId(e)} {kind} {PrefabNameOf(e)}");
            }
            string geo = "none";
            if (EntityManager.TryGetComponent(b, out PrefabRef pr) && EntityManager.TryGetComponent(pr.m_Prefab, out ObjectGeometryData g))
                geo = g.m_Flags.ToString();
            return new JObject
            {
                ["owners"] = chain,
                ["temp"] = EntityManager.HasComponent<Temp>(b), ["hidden"] = EntityManager.HasComponent<Hidden>(b),
                ["deleted"] = EntityManager.HasComponent<Deleted>(b), ["destroyed"] = EntityManager.HasComponent<Destroyed>(b),
                ["geometry"] = geo,
            };
        }

        /// <summary>Starts the watch of one destroyed building (HazardDestroy calls it after it queued the events).</summary>
        private void WatchDestroy(Entity b, JObject facts) =>
            m_DestroyWatch[b] = new DestroyWatch { Building = b, Id = EntityId(b), Prefab = PrefabNameOf(b), Facts = facts };

        /// <summary>Every UI frame (OnUpdate): each watched building's Destroyed, then the verdict line after DestroyWatchFrames.</summary>
        private void TickDestroyWatch()
        {
            if (m_DestroyWatch.Count == 0)
                return;
            foreach (DestroyWatch w in m_DestroyWatch.Values)
            {
                if (w.State != "watching")
                    continue;
                w.Frames++;
                bool exists = EntityManager.Exists(w.Building) && !EntityManager.HasComponent<Deleted>(w.Building);
                bool has = exists && EntityManager.HasComponent<Destroyed>(w.Building);
                if (has && w.FirstSeen < 0)
                    w.FirstSeen = w.Frames;
                if (!has && w.FirstSeen >= 0 && w.RemovedAt < 0)
                    w.RemovedAt = w.Frames;
                if (w.Frames < DestroyWatchFrames && exists)
                    continue;
                JObject now = exists ? DestroyFacts(w.Building) : new JObject { ["exists"] = false };
                if (has && w.RemovedAt < 0)
                {
                    w.State = "destroyed";
                    Mod.Log.Info($"hazard destroy {w.Id} {w.Prefab}: Destroyed set {w.FirstSeen} UI frame(s) after the events");
                }
                else if (w.FirstSeen >= 0)
                {
                    w.State = "healed";
                    Mod.Log.Warn($"!!! hazard destroy {w.Id} {w.Prefab}: Destroyed set at UI frame {w.FirstSeen} and gone at {w.RemovedAt} (a later " +
                                 $"system removed it); before {w.Facts.ToString(Newtonsoft.Json.Formatting.None)}; now {now.ToString(Newtonsoft.Json.Formatting.None)}");
                }
                else
                {
                    w.State = "never";
                    Mod.Log.Warn($"!!! hazard destroy {w.Id} {w.Prefab}: NO Destroyed in {w.Frames} UI frame(s) (the events did not reach " +
                                 $"DestroySystem, or it skipped the building); before {w.Facts.ToString(Newtonsoft.Json.Formatting.None)}; now {now.ToString(Newtonsoft.Json.Formatting.None)}");
                }
            }
        }

        /// <summary>{op:"hazard", action:"destroyCheck", id}: the watch record of a `destroy` (state, frames, first seen, removed at, facts).</summary>
        private JObject HazardDestroyCheck(JObject args)
        {
            Entity b = ParseEntity((string)args["id"] ?? throw new ArgumentException("hazard destroyCheck: id"));
            if (!m_DestroyWatch.TryGetValue(b, out DestroyWatch w))
                throw new ArgumentException($"hazard destroyCheck: no destroy of {EntityId(b)} since the bridge started");
            return new JObject
            {
                ["id"] = w.Id, ["prefab"] = w.Prefab, ["state"] = w.State, ["frames"] = w.Frames, ["firstSeen"] = w.FirstSeen,
                ["removedAt"] = w.RemovedAt, ["before"] = w.Facts,
                ["now"] = EntityManager.Exists(w.Building) ? DestroyFacts(w.Building) : new JObject { ["exists"] = false },
            };
        }
    }
}
