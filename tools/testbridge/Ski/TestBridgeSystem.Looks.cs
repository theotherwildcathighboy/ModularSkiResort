// Op "looks" (r18/looks, 1.1: T304 Grand Lodge lighting, T305 tram top lights). Runtime A/B switches for look picks. Dev only, nothing
// is saved: every change lives in this run of the game. Never save after it (a save keeps the swapped sub-objects). "reset" puts
// everything back; quitting does too.
// Report: docs/research/1.1/R18-LOOKS-REPORT.md (slot steps, candidates, what the code below rests on). Citations: decompile 1.7.0f1.
// r21 looks: the owner's picks shipped (T304 H windows, T305 SkiPisteFloodlightLow). The `spray` action went with the SkiSnowGunSpray
// prefab (T323 keeps the vapor; a VFX prefab must exist at load, VFXSystem.cs:134-169, so the op had nothing left to drive). The `rock`
// action went with OPP #6 (closed: both test maps share one rock color set).
//
//   state  : the swapped light rows and mesh rows.
//   lights : {building: "SkiTramTopStationBuilding", from: "SkiPisteFloodlightLow", to: "<prefab name>", yaw (deg, 0), dy (m, 0)}
//            points the building prefab's SubObject rows of `from` at `to` (position kept; yaw added) and stamps Updated on its
//            placed buildings, so SubObjectSystem replaces the props (SubObjectSystem.cs:4116-4124 query, :1282 removes the unused
//            old ones). {to: "reset"} puts the rows back. Since r21 the tram stations ship SkiPisteFloodlightLow; `from:
//            "SkiPisteFloodlightLow", to: "LightpoleParkRandom01"` shows the 1.0.5 look.
//   mesh   : {prefab: "SkiLodgeGrand", from: "<mesh prefab name>", to: "<mesh prefab name>" | "reset", updated (false)}
//            points the object prefab's SubMesh rows at another RenderPrefab and stamps BatchesUpdated (Updated with updated: true)
//            on its placed objects, so the batches are built again.
//   reset  : everything above back.
using System;
using System.Collections.Generic;
using Game.Common;
using Game.Prefabs;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private readonly Dictionary<(Entity, int), SubObject> m_LooksSubSaved = new Dictionary<(Entity, int), SubObject>();
        private readonly Dictionary<(Entity, int), Entity> m_LooksMeshSaved = new Dictionary<(Entity, int), Entity>();

        private JObject LooksCommand(JObject args)
        {
            string action = (string)args["action"] ?? "state";
            switch (action)
            {
                case "state": return LooksState();
                case "lights": return LooksLights(args);
                case "mesh": return LooksMesh(args);
                case "reset": return LooksReset();
                default: throw new ArgumentException("looks action: state, lights, mesh, reset");
            }
        }

        private JObject LooksState()
        {
            return new JObject
            {
                ["lightRowsSwapped"] = m_LooksSubSaved.Count,
                ["meshRowsSwapped"] = m_LooksMeshSaved.Count,
            };
        }

        private JObject LooksLights(JObject args)
        {
            string building = (string)args["building"] ?? "SkiTramTopStationBuilding";
            string to = (string)args["to"] ?? throw new ArgumentException("lights: give `to` (a prefab name or \"reset\")");
            Entity bp = FindPrefabEntity(building);
            if (!EntityManager.HasBuffer<SubObject>(bp))
                throw new ArgumentException(building + " has no SubObject buffer");
            if (to == "reset")
            {
                int back = LooksLightsReset(bp);
                int st = LooksStamp(new HashSet<Entity> { bp }, updated: true);
                return new JObject { ["building"] = building, ["restored"] = back, ["placedStamped"] = st };
            }
            string from = (string)args["from"] ?? "SkiPisteFloodlightLow";
            Entity fromE = FindPrefabEntity(from);
            Entity toE = FindPrefabEntity(to);
            float yaw = (float?)args["yaw"] ?? 0f;
            float dy = (float?)args["dy"] ?? 0f;
            LooksLightsReset(bp);   // always from the shipped rows, so candidates never stack
            DynamicBuffer<SubObject> subs = EntityManager.GetBuffer<SubObject>(bp);
            var rows = new JArray();
            for (int i = 0; i < subs.Length; i++)
            {
                SubObject so = subs[i];
                if (so.m_Prefab != fromE)
                    continue;
                m_LooksSubSaved[(bp, i)] = so;
                so.m_Prefab = toE;
                so.m_Position = so.m_Position + new float3(0f, dy, 0f);
                so.m_Rotation = math.mul(quaternion.RotateY(math.radians(yaw)), so.m_Rotation);
                subs[i] = so;
                rows.Add(new JArray(i, Math.Round(so.m_Position.x, 2), Math.Round(so.m_Position.y, 2), Math.Round(so.m_Position.z, 2)));
            }
            int stamped = LooksStamp(new HashSet<Entity> { bp }, updated: true);
            Mod.Log.Info($"looks lights: {building} {rows.Count} row(s) {from} -> {to} (yaw {yaw}, dy {dy}), {stamped} placed stamped");
            return new JObject { ["building"] = building, ["from"] = from, ["to"] = to, ["rows"] = rows, ["placedStamped"] = stamped };
        }

        private int LooksLightsReset(Entity onlyPrefab)
        {
            int n = 0;
            var done = new List<(Entity, int)>();
            foreach (KeyValuePair<(Entity, int), SubObject> kv in m_LooksSubSaved)
            {
                (Entity prefab, int i) = kv.Key;
                if (onlyPrefab != Entity.Null && prefab != onlyPrefab)
                    continue;
                done.Add(kv.Key);
                if (!EntityManager.Exists(prefab) || !EntityManager.HasBuffer<SubObject>(prefab))
                    continue;
                DynamicBuffer<SubObject> subs = EntityManager.GetBuffer<SubObject>(prefab);
                if (i < subs.Length)
                {
                    subs[i] = kv.Value;
                    n++;
                }
            }
            foreach ((Entity, int) k in done)
                m_LooksSubSaved.Remove(k);
            return n;
        }

        private JObject LooksMesh(JObject args)
        {
            string prefab = (string)args["prefab"] ?? "SkiLodgeGrand";
            string to = (string)args["to"] ?? throw new ArgumentException("mesh: give `to` (a mesh prefab name or \"reset\")");
            bool updated = (bool?)args["updated"] ?? false;
            Entity op = FindPrefabEntity(prefab);
            if (!EntityManager.HasBuffer<SubMesh>(op))
                throw new ArgumentException(prefab + " has no SubMesh buffer");
            int back = LooksMeshReset(op);
            if (to == "reset")
            {
                int st = LooksStamp(new HashSet<Entity> { op }, updated);
                return new JObject { ["prefab"] = prefab, ["restored"] = back, ["placedStamped"] = st };
            }
            string from = (string)args["from"] ?? throw new ArgumentException("mesh: give `from` (the mesh prefab name to replace)");
            Entity fromE = FindPrefabEntity(from);
            Entity toE = FindPrefabEntity(to);
            DynamicBuffer<SubMesh> meshes = EntityManager.GetBuffer<SubMesh>(op);
            int n = 0;
            for (int i = 0; i < meshes.Length; i++)
            {
                SubMesh sm = meshes[i];
                if (sm.m_SubMesh != fromE)
                    continue;
                m_LooksMeshSaved[(op, i)] = sm.m_SubMesh;
                sm.m_SubMesh = toE;
                meshes[i] = sm;
                n++;
            }
            int stamped = LooksStamp(new HashSet<Entity> { op }, updated);
            Mod.Log.Info($"looks mesh: {prefab} {n} row(s) {from} -> {to}, {stamped} placed stamped ({(updated ? "Updated" : "BatchesUpdated")})");
            return new JObject { ["prefab"] = prefab, ["from"] = from, ["to"] = to, ["rows"] = n, ["placedStamped"] = stamped };
        }

        private int LooksMeshReset(Entity onlyPrefab)
        {
            int n = 0;
            var done = new List<(Entity, int)>();
            foreach (KeyValuePair<(Entity, int), Entity> kv in m_LooksMeshSaved)
            {
                (Entity prefab, int i) = kv.Key;
                if (onlyPrefab != Entity.Null && prefab != onlyPrefab)
                    continue;
                done.Add(kv.Key);
                if (!EntityManager.Exists(prefab) || !EntityManager.HasBuffer<SubMesh>(prefab))
                    continue;
                DynamicBuffer<SubMesh> meshes = EntityManager.GetBuffer<SubMesh>(prefab);
                if (i < meshes.Length)
                {
                    SubMesh sm = meshes[i];
                    sm.m_SubMesh = kv.Value;
                    meshes[i] = sm;
                    n++;
                }
            }
            foreach ((Entity, int) k in done)
                m_LooksMeshSaved.Remove(k);
            return n;
        }

        /// <summary>Stamps BatchesUpdated (or Updated) on every placed object of those prefabs.</summary>
        private int LooksStamp(HashSet<Entity> prefabs, bool updated)
        {
            if (prefabs.Count == 0)
                return 0;
            EntityQuery q = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Game.Objects.Object>());
            NativeArray<Entity> ents = q.ToEntityArray(Allocator.Temp);
            var hit = new List<Entity>();
            try
            {
                for (int i = 0; i < ents.Length; i++)
                    if (prefabs.Contains(EntityManager.GetComponentData<PrefabRef>(ents[i]).m_Prefab))
                        hit.Add(ents[i]);
            }
            finally
            {
                ents.Dispose();
                q.Dispose();
            }
            foreach (Entity e in hit)
            {
                if (updated)
                {
                    if (!EntityManager.HasComponent<Updated>(e))
                        EntityManager.AddComponent<Updated>(e);
                }
                else if (!EntityManager.HasComponent<BatchesUpdated>(e))
                {
                    EntityManager.AddComponent<BatchesUpdated>(e);
                }
            }
            return hit.Count;
        }

        private JObject LooksReset()
        {
            var subPrefabs = new HashSet<Entity>();
            foreach ((Entity, int) k in m_LooksSubSaved.Keys)
                subPrefabs.Add(k.Item1);
            int lights = LooksLightsReset(Entity.Null);
            int lightStamped = LooksStamp(subPrefabs, updated: true);
            var meshPrefabs = new HashSet<Entity>();
            foreach ((Entity, int) k in m_LooksMeshSaved.Keys)
                meshPrefabs.Add(k.Item1);
            int meshes = LooksMeshReset(Entity.Null);
            int meshStamped = LooksStamp(meshPrefabs, updated: false);
            return new JObject
            {
                ["lightRows"] = lights, ["lightStamped"] = lightStamped, ["meshRows"] = meshes, ["meshStamped"] = meshStamped,
            };
        }
    }
}
