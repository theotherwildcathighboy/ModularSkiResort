// Op "perf" with action `mod`: the ski mod's own frame meter, by reflection. The other actions: TestBridgeSystem.Perf.cs.

using System;
using System.Reflection;
using Newtonsoft.Json.Linq;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        /// <summary>The ski mod's own meter now (SkiPerfMeter.Window, the source of its "Perf [self-report]" log line): sums since the mod last
        /// reset the window, every 300 s. A caller takes the difference of two reads; fewer frames than before means a new window. By name, so
        /// a mod without the meter gives an error reply and nothing else.</summary>
        private JObject PerfMod()
        {
            object w = WorldPickModType("SkiPerfMeter").GetField("Window", BindingFlags.Public | BindingFlags.Static)?.GetValue(null)
                ?? throw new InvalidOperationException("perf mod: this build of the mod has no SkiPerfMeter.Window");
            double Read(string name) => Convert.ToDouble((w.GetType().GetProperty(name)
                ?? throw new InvalidOperationException($"perf mod: SkiPerfWindow has no {name}")).GetValue(w));
            return new JObject
            {
                ["frames"] = (int)Read("Frames"),
                ["modSumMs"] = Math.Round(Read("ModSumMs"), 3),
                ["modMaxMs"] = Math.Round(Read("ModMaxMs"), 3),
                ["frameSumMs"] = Math.Round(Read("FrameSumMs"), 1),
                ["worstFrameMs"] = Math.Round(Read("WorstFrameMs"), 1),
                ["hitches"] = (int)Read("Hitches"),
            };
        }
    }
}
