// tools/testbridge/TestBridgeSystem.R15.cs - the `hubWriterFault` op (R15 robust, docs/research/1.1/R15-ROBUST-REPORT.md).
// {op: "hubWriterFault", binding: "trailMap"}: the named raw hub writer throws ONCE after it started an object (the cut-object case),
// then goes back to normal. The reply says what the UI got instead: outcome "last-good" (the previous payload was replayed), "empty"
// ([] because the binding had no good payload yet) or "fresh" (the fault did not fire: the binding is not observed, open its panel
// first). The fault needs an observed binding (RawValueBinding.Update pushes only then). Calls SkiResortHubUISystem.FaultWriterOnce by
// reflection (the bridge never references the mod). It saves nothing and changes no game state.
using System;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private JObject HubWriterFault(JObject args)
        {
            string binding = (string)args["binding"] ?? throw new ArgumentException("hubWriterFault: binding is required (build, resorts, runs, lifts, trailMap, skiDay, ...)");
            Type t = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("SkiResortMod.Systems.SkiResortHubUISystem")).FirstOrDefault(x => x != null)
                ?? throw new InvalidOperationException("SkiResortHubUISystem is not loaded");
            object sys = World.GetExistingSystemManaged(t) ?? throw new InvalidOperationException("SkiResortHubUISystem is not registered");
            var m = t.GetMethod("FaultWriterOnce") ?? throw new InvalidOperationException("the mod has no FaultWriterOnce (older than R15)");
            return JObject.Parse((string)m.Invoke(sys, new object[] { binding }));
        }
    }
}
