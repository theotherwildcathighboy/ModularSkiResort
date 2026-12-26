// tools/testbridge/Ski/TestBridgeSystem.MidStation.cs - the mid stations (MidStationSystem, MidStationSnapSystem). Dev bridge code, never player code.
// Op {op:"midstation"}, read only: `text` = every pair with its gap, offset, turn and step, its lower lift and where the upper base takes its power;
// `snapped`, `partner`, `tooSteep` = the gondola station on the object tool now. By reflection: the bridge does not reference the mod.
using System;
using Newtonsoft.Json.Linq;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private JObject MidStationCommand(JObject args)
        {
            object mid = R21System("MidStationSystem"), snap = R21System("MidStationSnapSystem");
            object Get(string name) => snap.GetType().GetProperty(name, kAny).GetValue(snap);
            return new JObject
            {
                ["text"] = (string)mid.GetType().GetMethod("DevRead", kAny).Invoke(mid, null),
                ["snapped"] = (bool)Get("Snapped"),
                ["partner"] = Get("Partner").ToString(),
                ["tooSteep"] = (bool)Get("TooSteep"),
            };
        }
    }
}
