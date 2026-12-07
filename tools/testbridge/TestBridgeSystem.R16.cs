// tools/testbridge/TestBridgeSystem.R16.cs - r16 (test slot 10 FAIL 1): the `hazard destroy` op is never silent.
// Slot 10: `hazard destroy 5000533:3` (a SkiTopStationBuilding) twice queued vanilla's Damage + Destroy and replied "queued", but the station
// never got Destroyed, and no line said so. Vanilla's DestroySystem (1.7.0f1 Game.Objects/DestroySystem.cs:112-197) adds Destroyed to any
// object with a PrefabRef that is not already Destroyed; it has no filter by prefab. So either the component was added and a later system
// took it away (the one vanilla path that removes Destroyed from a live building is SubObjectSystem's reuse of a sub-object, :2839-2856,
// and a net node or edge owner passes isDestroyed false, :1089 / :1094), or the event never reached DestroySystem. Cause unverified.
// So the op now:
//   - refuses (a clear error) a building that is Temp, Deleted or already Destroyed;
//   - replies the building's facts before the events (Owner chain to the top, Temp / Hidden / Deleted, the prefab's geometry flags,
//     Physical + HasLot = vanilla's collapse path);
//   - watches the building for DestroyWatchFrames UI frames after the events: the first frame Destroyed shows, a removal after it, and the
//     verdict. One bridge log line per destroy: "hazard destroy <id> <prefab>: Destroyed set ..." or "!!! hazard destroy <id> <prefab>: NO
//     Destroyed ..." (with the facts, so slot 11 reads the cause from one line);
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
