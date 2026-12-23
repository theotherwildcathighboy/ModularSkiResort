// TestBridgeSystem.HazardMap.cs - the avalanche paths of the whole map (SkiAvalancheMapSystem, by reflection). Dev bridge code, never
// player code. Op {op:"hazard", action:"map"}, writes nothing to the city. It replies the numbers of the last scan (SkiAvalancheMapSystem.Report:
// the paths by size; how many reach a building, a road or a track, by the size that arrives; main thread ms, jobs, memory, overlayShown).
//   view: bool     opens the game's Disaster Control info view, or closes the open one. The option itself: op modsetting, AvalanchesWholeMap.
//   scan: true     a scan starts at the next frame (then ask again: scans moves when it is done).
//   list: N        the first N paths that reach something, the largest arriving size first (release, end, what is in them): places for the camera.
using System;
using System.Collections.Generic;
using System.Reflection;
using Game.Prefabs;
using Game.Tools;
using Newtonsoft.Json.Linq;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private JObject HazardMap(JObject args)
        {
            HazardSystem();   // the mod's types
            Type t = m_HazardType.Assembly.GetType("SkiResortMod.Systems.SkiAvalancheMapSystem") ?? throw new InvalidOperationException("the mod has no SkiAvalancheMapSystem (older than R280)");
            object map = World.GetExistingSystemManaged(t) ?? throw new InvalidOperationException("SkiAvalancheMapSystem is not registered");
            var tools = World.GetExistingSystemManaged<ToolSystem>();
            if (args["view"] != null)
            {
                InfoviewPrefab view = null;
                if ((bool)args["view"])
                {
                    var prefabs = World.GetExistingSystemManaged<PrefabSystem>();
                    var name = (string)t.GetField("ViewName", BindingFlags.Static | BindingFlags.Public).GetValue(null);
                    // PrefabID name-only: vanilla
                    if (!prefabs.TryGetPrefab(new PrefabID(nameof(InfoviewPrefab), name), out PrefabBase p) || (view = p as InfoviewPrefab) == null)
                        throw new InvalidOperationException($"the game has no info view {name}");
                }
                tools.infoview = view;
            }
            if ((bool?)args["scan"] == true)
                t.GetMethod("RequestScan", kAny).Invoke(map, null);
            var reply = new JObject();
            foreach (KeyValuePair<string, double> kv in (Dictionary<string, double>)t.GetMethod("Report", kAny).Invoke(map, null))
                reply[kv.Key] = Math.Round(kv.Value, 3);
            InfoviewPrefab open = tools.activeInfoview;
            reply["infoview"] = open != null ? open.name : null;
            if (args["list"] != null)
            {
                var list = new JArray();
                foreach (float[] z in (List<float[]>)t.GetMethod("ExposedList", kAny).Invoke(map, new object[] { (int)args["list"] }))
                    list.Add(new JObject
                    {
                        ["x"] = Math.Round(z[0], 1), ["z"] = Math.Round(z[1], 1), ["arrives"] = (int)z[2], ["size"] = (int)z[8], ["building"] = ((int)z[3] & 1) != 0, ["road"] = ((int)z[3] & 2) != 0,
                        ["track"] = ((int)z[3] & 4) != 0, ["lengthM"] = Math.Round(z[4]), ["dropM"] = Math.Round(z[5]), ["endX"] = Math.Round(z[6], 1), ["endZ"] = Math.Round(z[7], 1),
                    });
                reply["list"] = list;
            }
            return reply;
        }
    }
}
