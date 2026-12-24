// TestBridgeSystem.HazardMapSlide.cs - an avalanche outside the ski areas (SkiMapSlideSystem, by reflection). Dev bridge code, never player
// code. Op {op:"hazard", action:"mapslide"}. The simulation must run (the answer needs a few updates): send it, then send it again without
// x until done is true. Needs the options Mountain hazards, Avalanches and AvalanchesWholeMap (op modsetting).
//   {x, z, size 1..5, dry: true}   lists what a slide of this size would hit on the nearest path that carries it. Writes nothing.
//   {x, z, size}                   the slide itself. A FORCED state: never save the city after it. warn: true = with the warning first.
//   {}                             the last answer and the system's numbers (rows: state 1 due, 2 running, 3 lying; ran, damaged, destroyed, maxMs).
using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json.Linq;
using Unity.Mathematics;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private JObject HazardMapSlide(JObject args)
        {
            HazardSystem();   // the mod's types
            Type t = m_HazardType.Assembly.GetType("SkiResortMod.Systems.SkiMapSlideSystem") ?? throw new InvalidOperationException("the mod has no SkiMapSlideSystem (older than R299)");
            object sys = World.GetExistingSystemManaged(t) ?? throw new InvalidOperationException("SkiMapSlideSystem is not registered");
            var reply = new JObject();
            if (args["x"] != null)
            {
                int size = (int?)args["size"] ?? 3;
                if (size < 1 || size > 5)
                    throw new ArgumentException("mapslide: size 1 to 5");
                bool dry = (bool?)args["dry"] ?? false;
                var why = (string)t.GetMethod("Test", kAny).Invoke(sys, new object[] { new float2((float)args["x"], (float)args["z"]), size, dry, (bool?)args["warn"] ?? false });
                reply["asked"] = why == null;
                if (why != null)
                    reply["why"] = why;
            }
            var lines = (List<string>)t.GetProperty("TestReply", kAny).GetValue(sys);
            reply["done"] = lines.Count > 0 && lines[lines.Count - 1] == "done";
            JArray buildings = new JArray(), edges = new JArray();
            double N(string s) => double.Parse(s, CultureInfo.InvariantCulture);
            foreach (string line in lines)
            {
                string[] f = line.Split('|');
                if (f[0] == "path")
                    reply["path"] = new JObject { ["x"] = N(f[1]), ["z"] = N(f[2]), ["lengthM"] = N(f[3]), ["dropM"] = N(f[4]), ["largestSize"] = N(f[5]), ["distanceM"] = N(f[6]) };
                else if (f[0] == "building")
                    buildings.Add(new JObject
                    {
                        ["name"] = f[1], ["entity"] = f[2], ["x"] = N(f[3]), ["z"] = N(f[4]), ["damagePct"] = N(f[5]), ["totalPct"] = N(f[6]), ["fate"] = f[7], ["alongM"] = N(f[8]),
                    });
                else if (f[0] == "edge")
                    edges.Add(f[2] + " " + f[1]);
                else if (f[0] == "own")
                    reply["own"] = f[1];
            }
            reply["buildings"] = buildings;
            reply["edges"] = edges;
            foreach (KeyValuePair<string, double> kv in (Dictionary<string, double>)t.GetMethod("Report", kAny).Invoke(sys, null))
                reply[kv.Key] = Math.Round(kv.Value, 3);
            return reply;
        }
    }
}
