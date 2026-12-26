// The T-bar look test: drives TBarLookSystem of a dev build by reflection. Test only, on a copy of a city. Op {op:"tbar", action:...}:
//   start  line [x1, z1, x2, z2] (50 to 400 m), meshes (the file of tbar-look-meshes.mjs), and optional riders, poses, speed or speeds, rake,
//          ahead, lean, tower: defaults and units in ref/ops-ski.md. A wrong argument is refused before any rider is made. The riders are
//          residents made for citizens inside buildings, then lone walkers near the line. The test starts on the next frame: read tells.
//   read   state, riders, reach, the worst gap between feet and snow, and three places for the camera: loadAt, towerAt, unloadAt.
//   stop   releases the riders and removes everything on the next frame; then read says "idle" and 0 objects.
// A save, an autosave or a load ends the test by itself. Nothing of it is saved.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private object LookCall(string method, params object[] args)
        {
            Type type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("SkiResortMod.Systems.TBarLookSystem")).FirstOrDefault(t => t != null)
                ?? throw new InvalidOperationException("no TBarLookSystem: the loaded ski mod is not a dev build with the T-bar look test");
            object system = World.GetExistingSystemManaged(type) ?? throw new InvalidOperationException("TBarLookSystem is not registered");
            MethodInfo m = type.GetMethod(method, BindingFlags.Instance | BindingFlags.Public)
                ?? throw new InvalidOperationException($"TBarLookSystem has no public method {method}");
            try
            {
                return m.Invoke(system, args);
            }
            catch (TargetInvocationException e) when (e.InnerException != null)
            {
                throw new InvalidOperationException(e.InnerException.Message, e.InnerException);
            }
        }

        private JObject TBarCommand(JObject args)
        {
            string action = (string)args["action"] ?? "read";
            switch (action)
            {
                case "start": return TBarStart(args);
                case "read": return JObject.Parse((string)LookCall("Read"));
                case "stop": return JObject.Parse((string)LookCall("Stop"));
                default: throw new ArgumentException($"tbar: unknown action '{action}' (start, read, stop)");
            }
        }

        private JObject TBarStart(JObject args)
        {
            float[] line = (args["line"] as JArray)?.Select(v => (float)v).ToArray() ?? throw new ArgumentException("tbar: line:[x1, z1, x2, z2]");
            string meshes = (string)args["meshes"] ??
                            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkiTestBridge", "tbar-look.bin");
            float[] speeds = args["speed"] != null ? new[] { (float)args["speed"] }
                : (args["speeds"] as JArray)?.Select(v => (float)v).ToArray() ?? new[] { 1.5f, 2.5f, 3.5f };
            int count = math.clamp((int?)args["riders"] ?? 4, 1, 4);
            string[] poses = (args["poses"] as JArray)?.Select(v => (string)v).ToArray() ?? new[] { "standing", "standing", "knees", "knees" };
            var knees = new bool[count];
            for (int i = 0; i < count; i++)
            {
                string pose = poses.Length == 0 ? "standing" : poses[i % poses.Length];
                knees[i] = pose == "knees" || (pose == "standing" ? false : throw new ArgumentException($"tbar: unknown pose '{pose}' (standing, knees)"));
            }
            LookCall("Prepare", meshes, line, speeds, (float?)args["rake"] ?? 15f, (float?)args["ahead"] ?? 0.18f, (float?)args["lean"] ?? 0f, (int?)args["tower"] ?? 0);
            List<Entity> riders = SeatSpawnResidents(count);
            if (riders.Count < count)
                riders.AddRange(SeatPickWalkers(new float2(line[0], line[1]), count - riders.Count));
            if (riders.Count == 0)
                throw new InvalidOperationException("tbar: no citizen inside a building and no lone walker in this city");
            Array.Resize(ref knees, riders.Count);
            return JObject.Parse((string)LookCall("Start", riders.ToArray(), knees));
        }
    }
}
