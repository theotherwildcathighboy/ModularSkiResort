// tools/testbridge/TestBridgeSystem.TrailMap.cs - the `trailMap` op (r17 trees round, R17-ARTFIX open call: "the exact slot 11 Plan layout
// is unverified: a trailMap dump op would let the harness replay any field map").
// {op: "trailMap", action: "dump", dir, name}: the hub's `trailMap` payload as the UI last received it (SkiResortHubUISystem.DumpBindingJson,
// the HubWriterGuard's last good payload rendered as JSON), written indented to <dir>\<name>.json. The map must be open in the hub (the
// binding builds only while open and observed); the op pushes the binding once first, so the file is the current layout.
// {op: "trailMap", action: "read"}: the same payload inline (small maps; the file is the usual route).
// The load counterpart is the harness: mod/SkiResortUI/harness/index.html?mapDump=<url> shows the dumped payload in the "Trail map open"
// scenario (ref/our-cities.md "Replay a field map"). Read-only: nothing is written into the game, nothing is saved.
using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private JObject TrailMapCommand(JObject args)
        {
            string action = (string)args["action"] ?? "dump";
            Type t = FindTypeByName("SkiResortMod.Systems.SkiResortHubUISystem")
                ?? throw new InvalidOperationException("SkiResortHubUISystem is not loaded");
            object sys = World.GetExistingSystemManaged(t) ?? throw new InvalidOperationException("SkiResortHubUISystem is not registered");
            var m = t.GetMethod("DumpBindingJson") ?? throw new InvalidOperationException("the mod has no DumpBindingJson (older than r17 trees)");
            string json = (string)m.Invoke(sys, new object[] { "trailMap" });
            if (json == null)
                throw new InvalidOperationException("trailMap: no payload yet: open the hub's trail map (the binding builds only while open)");
            JToken map = JToken.Parse(json);   // a malformed render fails here, never as a bad file
            var reply = new JObject
            {
                ["frame"] = m_Simulation.frameIndex,
                ["open"] = map["open"],
                ["view"] = map["view"],
                ["trails"] = (map["trails"] as JArray)?.Count ?? 0,
                ["lifts"] = (map["lifts"] as JArray)?.Count ?? 0,
                ["bytes"] = json.Length,
            };
            switch (action)
            {
                case "read":
                    reply["trailMap"] = map;
                    return reply;
                case "dump":
                {
                    string name = (string)args["name"] ?? "trailmap-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
                    if (name.Length == 0 || name.Trim('.').Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                        throw new ArgumentException($"trailMap: name '{name}' must be a bare file name; put the folder in dir");
                    string dir = (string)args["dir"];
                    if (dir != null && !Path.IsPathRooted(dir))
                        throw new ArgumentException($"trailMap: dir '{dir}' must be an absolute path");
                    string folder = Path.GetFullPath(dir ?? Path.Combine(Application.persistentDataPath, "SkiTestBridge", "field"));
                    Directory.CreateDirectory(folder);
                    string path = Path.Combine(folder, name + ".json");
                    File.WriteAllText(path, map.ToString(Formatting.Indented), new System.Text.UTF8Encoding(false));
                    reply["path"] = path;
                    return reply;
                }
                default:
                    throw new ArgumentException($"trailMap: action '{action}' is not dump or read");
            }
        }
    }
}
