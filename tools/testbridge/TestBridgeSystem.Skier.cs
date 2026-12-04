// S1a dev op on the PRODUCTION ski carrier API (SkiCarrierSystem, reflection: the bridge does not reference the mod). Dev bridge code,
// never player code. Skiers start at lift tops (L1's TopHandoff), so a test seats riders with the rider op first (rideOn false).
// Op {op:"skier", action:...}:
//   read     SkiCarrierSystem.DevRead (skiers by phase, laps, home, events, spines, stance, cost) + the rider op's read under "riders".
//   check    SkiCarrierSystem.DevCheck: skiers on the spine part standing outside their run's outline, skiers in a clear turn leaning out
//            of it (the merge-pass "lanes inside the run edges" and "lean into the turn" asserts: both must stay 0).
//   endless  {on (true)}: every skier whose bottom lift takes riders goes another lap (the 99-lap soak); on:false = the time budget.
//   timing   {on (true)}: the job completes right after scheduling and DevRead reports its time as jobMs (perf runs only).
//   counts   {run (id)}: the T3 hook, skiers per 10 m segment of that run.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using Unity.Entities;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private object m_CarrierSystem;
        private Type m_CarrierType;

        private object CarrierSystem()
        {
            if (m_CarrierSystem != null)
                return m_CarrierSystem;
            m_CarrierType = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("SkiResortMod.Systems.SkiCarrierSystem")).FirstOrDefault(t => t != null)
                ?? throw new InvalidOperationException("SkiCarrierSystem is not loaded (the mod is older than 1.1 S1a)");
            m_CarrierSystem = World.GetExistingSystemManaged(m_CarrierType) ?? throw new InvalidOperationException("SkiCarrierSystem is not registered");
            return m_CarrierSystem;
        }

        private object CarrierCall(string method, params object[] args) =>
            m_CarrierType.GetMethod(method, BindingFlags.Instance | BindingFlags.Public).Invoke(CarrierSystem(), args);

        private JObject SkierCommand(JObject args)
        {
            CarrierSystem();
            string action = (string)args["action"] ?? "read";
            switch (action)
            {
                case "read":
                    {
                        JObject r = JObject.Parse((string)CarrierCall("DevRead"));
                        r["riders"] = RiderRead();
                        return r;
                    }
                case "check": return JObject.Parse((string)CarrierCall("DevCheck"));
                case "endless":
                    CarrierCall("DevEndless", (bool?)args["on"] ?? true);
                    return new JObject { ["endless"] = (bool?)args["on"] ?? true, ["frame"] = m_Simulation.frameIndex };
                case "timing":
                    CarrierCall("DevSyncTiming", (bool?)args["on"] ?? true);
                    return new JObject { ["timing"] = (bool?)args["on"] ?? true, ["frame"] = m_Simulation.frameIndex };
                case "counts":
                    {
                        Entity run = ParseEntity((string)args["run"] ?? throw new ArgumentException("skier counts: run"));
                        var into = new List<int>();
                        int total = (int)CarrierCall("SkierCounts", run, into);
                        return new JObject { ["run"] = EntityId(run), ["total"] = total, ["segments"] = new JArray(into) };
                    }
                default: throw new ArgumentException($"skier: unknown action '{action}' (read, check, endless, timing, counts)");
            }
        }
    }
}
