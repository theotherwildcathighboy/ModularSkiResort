// tools/testbridge/TestBridgeSystem.Signs.cs - the hand-placed trail signs (P14). Dev bridge code, never player code.
// Op {op:"signs"}, read only: the production PlacedSignSystem makes the sign prefabs placeable and the hub's placeSign trigger arms the
// vanilla object tool (fire it with the bridge's trigger step, then place with `seq` move + click). Reflection for our types: the bridge
// does not reference the mod.
//
//   state: PlacedSignSystem (ChangesThisLoad, Revision), the hub (SignsArmed, the active kind), the object tool (prefab, mode, color
//          number), and per sign prefab name: loaded, its PlaceableObjectData cost (-1 = none), the placed objects (Static, not Temp, not
//          Deleted) and, for the European disc, the placed count per MeshColorVariation number (1 = green ... 5 = route; 0 = random).
using System;
using System.Collections.Generic;
using System.Reflection;
using Colossal.Entities;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Rendering;
using Game.Tools;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private JObject SignsCommand(JObject args)
        {
            switch ((string)args["action"] ?? "state")
            {
                case "state": return SignsState();
                default: throw new ArgumentException("signs: action state");
            }
        }

        private JObject SignsState()
        {
            object sys = R21System("PlacedSignSystem");
            Type rulesType = sys.GetType().Assembly.GetType("SkiResortMod.Systems.PlacedSignRules") ??
                             throw new InvalidOperationException("PlacedSignRules is not in this build");
            var names = (string[])rulesType.GetField("Prefabs", BindingFlags.Public | BindingFlags.Static).GetValue(null);
            object hub = R21System("SkiResortHubUISystem");
            var objectTool = World.GetExistingSystemManaged<ObjectToolSystem>();
            var tools = World.GetExistingSystemManaged<ToolSystem>();
            var prefabs = World.GetExistingSystemManaged<PrefabSystem>();
            Func<string, bool> loaded = (Func<string, bool>)Delegate.CreateDelegate(typeof(Func<string, bool>), sys,
                sys.GetType().GetMethod("Loaded", kAny));

            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            var discColors = new Dictionary<int, int>();
            EntityQuery q = EntityManager.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Objects.Object>(), ComponentType.ReadOnly<Static>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            var wanted = new HashSet<string>(names, StringComparer.Ordinal);
            using (NativeArray<Entity> all = q.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity e in all)
                {
                    string name = prefabs.GetPrefabName(EntityManager.GetComponentData<PrefabRef>(e).m_Prefab);
                    if (name == null || !wanted.Contains(name))
                        continue;
                    counts[name] = counts.TryGetValue(name, out int n) ? n + 1 : 1;
                    if (name == "SkiTrailSignDisc")
                    {
                        int number = EntityManager.TryGetComponent(e, out MeshColorVariation v) ? v.m_Number : -1;
                        discColors[number] = discColors.TryGetValue(number, out int c) ? c + 1 : 1;
                    }
                }
            }
            q.Dispose();

            var rows = new JArray();
            foreach (string name in names)
            {
                Entity pe = (Entity)sys.GetType().GetMethod("PrefabOf", kAny).Invoke(sys, new object[] { name });
                int cost = pe != Entity.Null && EntityManager.TryGetComponent(pe, out PlaceableObjectData p) ? (int)p.m_ConstructionCost : -1;
                rows.Add(new JObject { ["prefab"] = name, ["loaded"] = loaded(name), ["cost"] = cost, ["placed"] = counts.TryGetValue(name, out int n) ? n : 0 });
            }
            var disc = new JObject();
            foreach (KeyValuePair<int, int> kv in discColors)
                disc[kv.Key.ToString()] = kv.Value;
            int active = (int)hub.GetType().GetMethod("ActiveSignKind", kAny).Invoke(hub, null);
            return new JObject
            {
                ["changesThisLoad"] = (int)sys.GetType().GetProperty("ChangesThisLoad", kAny).GetValue(sys),
                ["colorsStamped"] = (int)(sys.GetType().GetProperty("ColorsStamped", kAny)?.GetValue(sys) ?? -1),   // -1: a mod without the color stamp
                ["revision"] = (int)sys.GetType().GetProperty("Revision", kAny | BindingFlags.Static).GetValue(null),
                ["signsArmed"] = (int)hub.GetType().GetField("SignsArmed", kAny).GetValue(hub),
                ["activeKind"] = active,
                ["tool"] = tools.activeTool?.toolID ?? "",
                ["toolPrefab"] = objectTool.prefab != null ? objectTool.prefab.name : "",
                ["toolMode"] = objectTool.actualMode.ToString(),
                ["toolColor"] = objectTool.colorVariationNumber,
                ["prefabs"] = rows,
                ["discByColor"] = disc,   // key -1 = no MeshColorVariation (a seed-random row: a disc placed without the color stamp)
            };
        }
    }
}
