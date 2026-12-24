// Op "devtree": the progression panel. Without arguments it lists every node that can be bought now, with its price and service, and the points
// left; all=true lists the bought and the locked ones too. action=buy name="ParkingAreasNode" buys one the way the panel does
// (DevTreeSystem.Purchase: checks the points, the service and the nodes before it). Arguments and reply: ref/ops.md.

using System;
using System.Collections.Generic;
using System.Linq;
using Colossal.Entities;
using Game.City;
using Game.Prefabs;
using Newtonsoft.Json.Linq;
using Unity.Entities;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private JObject DevTreeCommand(JObject args)
        {
            RefreshPrefabNames();
            var tree = World.GetOrCreateSystemManaged<DevTreeSystem>();
            string action = (string)args["action"] ?? "list";
            if (action == "buy")
            {
                string name = (string)args["name"] ?? throw new ArgumentException("name is missing: a node, as `devtree` lists it");
                Entity node = FindPrefabEntity(name);
                if (!EntityManager.TryGetComponent(node, out DevTreeNodeData data))
                    throw new ArgumentException($"'{name}' is no node of the progression panel");
                string state = DevTreeState(node, data, tree.points);
                if (state != "can be bought")
                    return new JObject { ["bought"] = false, ["refused"] = $"{name}: {state}", ["points"] = tree.points };
                tree.Purchase(node);
                return new JObject { ["bought"] = true, ["name"] = name, ["cost"] = data.m_Cost };
            }
            if (action != "list")
                throw new ArgumentException("action is list or buy");
            bool all = (bool?)args["all"] == true;
            var lines = new List<string>();
            foreach (KeyValuePair<string, Entity> p in m_PrefabEntities.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                if (!EntityManager.TryGetComponent(p.Value, out DevTreeNodeData data))
                    continue;
                string state = DevTreeState(p.Value, data, tree.points);
                if (all || state == "can be bought")
                    lines.Add($"{p.Key}: {data.m_Cost} point(s), {DevTreeName(data.m_Service)}, {state}");
            }
            return new JObject { ["points"] = tree.points, ["text"] = $"{tree.points} points left\n" + string.Join("\n", lines) };
        }

        private string DevTreeState(Entity node, DevTreeNodeData data, int points)
        {
            if (!EntityManager.HasEnabledComponent<Locked>(node))
                return "bought";
            if (EntityManager.HasEnabledComponent<Locked>(data.m_Service))
                return "its service is locked";
            if (EntityManager.TryGetBuffer(node, true, out DynamicBuffer<DevTreeNodeRequirement> before) && before.Length > 0)
            {
                var missing = new List<string>();
                for (int i = 0; i < before.Length; i++)
                {
                    if (before[i].m_Node == Entity.Null || !EntityManager.HasEnabledComponent<Locked>(before[i].m_Node))
                        return points >= data.m_Cost ? "can be bought" : "too few points";
                    missing.Add(DevTreeName(before[i].m_Node));
                }
                return "needs " + string.Join(" or ", missing);
            }
            return points >= data.m_Cost ? "can be bought" : "too few points";
        }

        private string DevTreeName(Entity prefab) => m_Prefabs.TryGetPrefab(prefab, out PrefabBase p) ? p.name : prefab.ToString();
    }
}
