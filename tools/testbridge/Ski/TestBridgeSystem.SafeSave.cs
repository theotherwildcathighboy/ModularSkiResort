// The safe save (SafeSaveSystem): read, switch and break it, and follow named guests through a save and a load, with or without the mod.
// Dev bridge code, never player code. Op {op:"safesave", action:...}:
//   read    SafeSaveSystem.DevRead: off, pending, guestsNow, printNow (one number over every guest's state: the same before and after a
//           save in a paused city), saves, savesThatDiffer (must stay 0), seatedAgain and boxesDeleted at the last load.
//   switch  {on (true)}: turns the safe save off, or on again after a fault.
//   fault   {site: read | flags | take | give, times (1)}: that step of the next save throws.
//   census  works without the mod: seated (residents on a vehicle of ours or on a missing prefab's box), boxes (missing-prefab objects
//           without Static), engaged (citizens with the activity tag), orphans (those not on a ride cart).
//   pick    {n (10)}: guests of ours at different places, each with the key that finds the citizen again after a load.
//   where   {keys: [...]}: works without the mod: what each citizen does now: seated, walking, in a building, or gone.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Game.Citizens;
using Game.Common;
using Game.Creatures;
using Game.Objects;
using Game.Prefabs;
using Game.Vehicles;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private JObject SafeSaveCommand(JObject args)
        {
            switch ((string)args["action"] ?? "read")
            {
                case "read": return SafeSaveCall("DevRead");
                case "switch": return SafeSaveCall("DevSwitch", (bool?)args["on"] ?? true);
                case "fault": return SafeSaveCall("DevFault", (string)args["site"] ?? "", (int?)args["times"] ?? 1);
                case "census": return SafeSaveCensus();
                case "pick": return SafeSavePick((int?)args["n"] ?? 10);
                case "where": return SafeSaveWhere(args["keys"]?.Select(k => (string)k).ToList() ?? new List<string>());
                default: throw new ArgumentException("safesave: action read | switch | fault | census | pick | where");
            }
        }

        private static Type SkiType(string name) =>
            AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("SkiResortMod.Systems." + name)).FirstOrDefault(t => t != null);

        private JObject SafeSaveCall(string method, params object[] args)
        {
            Type type = SkiType("SafeSaveSystem") ?? throw new InvalidOperationException("SafeSaveSystem is not loaded (no mod, or an older one)");
            object system = World.GetExistingSystemManaged(type) ?? throw new InvalidOperationException("SafeSaveSystem is not registered");
            MethodInfo m = type.GetMethod(method, BindingFlags.Instance | BindingFlags.Public) ?? throw new InvalidOperationException("no " + method + " (a Release build?)");
            JObject r = JObject.Parse((string)m.Invoke(system, args));
            r["frame"] = m_Simulation.frameIndex;
            return r;
        }

        /// <summary>The kind byte of our marker, or null: no marker, or no mod.</summary>
        private byte? SafeSaveKind(Entity v)
        {
            Type marker = SkiType("SkiCustodyVehicle");
            if (marker == null || v == Entity.Null || !EntityManager.Exists(v) || !EntityManager.HasComponent(v, new ComponentType(marker)))
                return null;
            object value = typeof(EntityManager).GetMethods().First(m => m.Name == "GetComponentData" && m.IsGenericMethod && m.GetParameters().Length == 1 &&
                                                                         m.GetParameters()[0].ParameterType == typeof(Entity)).MakeGenericMethod(marker)
                .Invoke(EntityManager, new object[] { v });
            return (byte)marker.GetField("m_Kind").GetValue(value);
        }

        private bool SafeSaveIsBox(Entity v)
        {
            EntityManager em = EntityManager;
            if (v == Entity.Null || !em.Exists(v) || !em.HasComponent<PrefabRef>(v))
                return false;
            Entity p = em.GetComponentData<PrefabRef>(v).m_Prefab;
            return em.HasComponent<PrefabData>(p) && !em.IsComponentEnabled<PrefabData>(p);
        }

        private JObject SafeSaveCensus()
        {
            EntityManager em = EntityManager;
            int onOurs = 0, onBox = 0, gettingOff = 0, boxes = 0;
            EntityQuery riders = GetEntityQuery(ComponentType.ReadOnly<Game.Creatures.Resident>(), ComponentType.ReadOnly<CurrentVehicle>(), ComponentType.Exclude<Deleted>());
            using (NativeArray<Entity> all = riders.ToEntityArray(Allocator.Temp))
                foreach (Entity c in all)
                {
                    Entity v = em.GetComponentData<CurrentVehicle>(c).m_Vehicle;
                    bool ours = SafeSaveKind(v) != null, box = SafeSaveIsBox(v);
                    onOurs += ours ? 1 : 0;
                    onBox += box ? 1 : 0;
                    if ((ours || box) && (em.GetComponentData<Game.Creatures.Resident>(c).m_Flags & ResidentFlags.Disembarking) != 0)
                        gettingOff++;
                }
            EntityQuery objects = GetEntityQuery(ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Stopped>(), ComponentType.Exclude<Deleted>());
            using (NativeArray<Entity> all = objects.ToEntityArray(Allocator.Temp))
                foreach (Entity o in all)
                    boxes += SafeSaveIsBox(o) ? 1 : 0;
            int orphans = HookOrphans(out int engaged);
            return new JObject
            {
                ["mod"] = SkiType("SafeSaveSystem") != null, ["seatedOnOurs"] = onOurs, ["seatedOnBox"] = onBox, ["gettingOff"] = gettingOff,
                ["boxes"] = boxes, ["engaged"] = engaged, ["orphans"] = orphans, ["frame"] = m_Simulation.frameIndex,
            };
        }

        private static string SafeSaveKey(Citizen c) => $"{c.m_PseudoRandom}.{c.m_BirthDay}";

        private JObject SafeSavePick(int n)
        {
            EntityManager em = EntityManager;
            var byKind = new Dictionary<byte, Queue<Entity>>();
            EntityQuery riders = GetEntityQuery(ComponentType.ReadOnly<Game.Creatures.Resident>(), ComponentType.ReadOnly<CurrentVehicle>(), ComponentType.Exclude<Deleted>());
            using (NativeArray<Entity> all = riders.ToEntityArray(Allocator.Temp))
                foreach (Entity c in all)
                {
                    byte? kind = SafeSaveKind(em.GetComponentData<CurrentVehicle>(c).m_Vehicle);
                    if (kind == null)
                        continue;
                    if (!byKind.TryGetValue(kind.Value, out Queue<Entity> q))
                        byKind[kind.Value] = q = new Queue<Entity>();
                    q.Enqueue(c);
                }
            var picked = new JArray();
            while (picked.Count < n && byKind.Values.Any(q => q.Count > 0))
                foreach (KeyValuePair<byte, Queue<Entity>> q in byKind)
                {
                    if (q.Value.Count == 0 || picked.Count >= n)
                        continue;
                    Entity z = em.GetComponentData<Game.Creatures.Resident>(q.Value.Dequeue()).m_Citizen;
                    if (em.HasComponent<Citizen>(z))
                        picked.Add(new JObject { ["key"] = SafeSaveKey(em.GetComponentData<Citizen>(z)), ["kind"] = q.Key, ["entity"] = EntityId(z) });
                }
            return new JObject { ["guests"] = picked, ["byKind"] = JObject.FromObject(byKind.ToDictionary(k => k.Key.ToString(), k => k.Value.Count)), ["frame"] = m_Simulation.frameIndex };
        }

        private JObject SafeSaveWhere(List<string> keys)
        {
            EntityManager em = EntityManager;
            var want = new HashSet<string>(keys);
            var found = new Dictionary<string, JArray>();
            EntityQuery citizens = GetEntityQuery(ComponentType.ReadOnly<Citizen>(), ComponentType.Exclude<Deleted>());
            using (NativeArray<Entity> all = citizens.ToEntityArray(Allocator.Temp))
            using (NativeArray<Citizen> data = citizens.ToComponentDataArray<Citizen>(Allocator.Temp))
                for (int i = 0; i < all.Length; i++)
                {
                    string key = SafeSaveKey(data[i]);
                    if (!want.Contains(key))
                        continue;
                    if (!found.TryGetValue(key, out JArray rows))
                        found[key] = rows = new JArray();   // two citizens can share a key: both are listed
                    rows.Add(SafeSaveState(all[i]));
                }
            var r = new JObject();
            foreach (string key in keys)
                r[key] = found.TryGetValue(key, out JArray rows) ? (JToken)rows : "gone";
            return new JObject { ["guests"] = r, ["frame"] = m_Simulation.frameIndex };
        }

        private JObject SafeSaveState(Entity z)
        {
            EntityManager em = EntityManager;
            Entity c = em.HasComponent<CurrentTransport>(z) ? em.GetComponentData<CurrentTransport>(z).m_CurrentTransport : Entity.Null;
            Entity b = em.HasComponent<CurrentBuilding>(z) ? em.GetComponentData<CurrentBuilding>(z).m_CurrentBuilding : Entity.Null;
            Entity v = em.Exists(c) && em.HasComponent<CurrentVehicle>(c) ? em.GetComponentData<CurrentVehicle>(c).m_Vehicle : Entity.Null;
            string at = SafeSaveKind(v) != null ? "seat" : SafeSaveIsBox(v) ? "BOX" : v != Entity.Null ? "vehicle" : b != Entity.Null ? "building" : em.Exists(c) ? "walking" : "NOWHERE";
            return new JObject
            {
                ["entity"] = EntityId(z), ["at"] = at, ["engaged"] = em.HasComponent<EngagedInActivity>(z),
                ["purpose"] = em.HasComponent<TravelPurpose>(z) ? em.GetComponentData<TravelPurpose>(z).m_Purpose.ToString() : null,
                ["tourist"] = (em.GetComponentData<Citizen>(z).m_State & CitizenFlags.Tourist) != 0,
            };
        }
    }
}
