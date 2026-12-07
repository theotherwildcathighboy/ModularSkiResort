// tools/testbridge/TestBridgeSystem.Slot10.cs - the `chairdump` op (test slot 10, R15-BATCH7-MERGE check 1): the chair system's dev
// numbers without the developer tab. Reads ChairPinSystem's ride-view counters by reflection (riderRevision, sameRideView,
// reorderedRideView, loop-cache rebuilds) and, with `log` true (the default), also calls its DumpDiagnostics so the full block lands in
// the mod log as the tab's Dump button writes it. Read-only: the dump only reads, nothing is saved.
using System;
using System.Reflection;
using Newtonsoft.Json.Linq;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private JObject ChairDumpCommand(JObject args)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            Type type = FindTypeByName("SkiResortMod.Systems.ChairPinSystem")
                ?? throw new InvalidOperationException("ChairPinSystem not found");
            object chairs = World.GetExistingSystemManaged(type)
                ?? throw new InvalidOperationException("ChairPinSystem is not registered");
            var result = new JObject { ["frame"] = m_Simulation.frameIndex };
            foreach (string name in new[] { "m_RiderRevision", "m_DiagRideSkips", "m_DiagRideReorders", "m_DiagRebuilds" })
            {
                FieldInfo field = type.GetField(name, flags);
                result[name] = field == null ? null : JToken.FromObject(field.GetValue(chairs));
            }
            if (args.Value<bool?>("log") ?? true)
            {
                MethodInfo dump = type.GetMethod("DumpDiagnostics", flags, null, new[] { typeof(string) }, null)
                    ?? throw new InvalidOperationException("ChairPinSystem has no DumpDiagnostics(string)");
                dump.Invoke(chairs, new object[] { "bridge chairdump" });
                result["logged"] = true;
            }
            return result;
        }
    }
}
