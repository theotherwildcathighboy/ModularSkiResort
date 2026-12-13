// tools/testbridge/TestBridgeSystem.RibbonRender.cs - r144: the trail ribbon's renderer settings, live A/B. Dev bridge code, never player code.
// Reflection on the production TrailRibbonSystem (the bridge does not reference the mod).
//
//   {op:"ribbonRender"}                                   read: the settings every runtime snow renderer uses now, and how many exist
//   {op:"ribbonRender", probes:"blend"|"off", layers:"all"|"default", reflections:"off"|"blend"}
//                                                         sets them (any subset) and re-applies them to every live ribbon, runout, slide
//                                                         part and shed roof strip (TrailRibbonSystem.DevRender). Nothing is saved; a load
//                                                         starts from the shipped defaults (blend, all, off). The r144 game check photographs
//                                                         one frame per setting (dusk, storm, night) to see which input made the tan.
using System;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private JObject RibbonRenderCommand(JObject args)
        {
            Type t = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("SkiResortMod.Systems.TrailRibbonSystem")).FirstOrDefault(x => x != null)
                ?? throw new InvalidOperationException("TrailRibbonSystem is not loaded");
            object system = World.GetExistingSystemManaged(t) ?? throw new InvalidOperationException("TrailRibbonSystem is not registered");
            MethodInfo m = t.GetMethod("DevRender", BindingFlags.Instance | BindingFlags.Public)
                ?? throw new InvalidOperationException("TrailRibbonSystem has no DevRender (the mod is older than r144)");
            string state = (string)m.Invoke(system, new object[] { (string)args["probes"], (string)args["layers"], (string)args["reflections"] });
            return new JObject { ["state"] = state, ["frame"] = m_Simulation.frameIndex };
        }
    }
}
