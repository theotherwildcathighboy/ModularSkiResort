// tools/testbridge/Ski/TestBridgeSystem.MidSeam.cs - the cabins at a mid station (ChairPinSystem.Seam.cs). Dev bridge code, never player code.
// Op {op:"midseam", action:"on" | "off" | "read"}: "off" makes the cabins turn at every mid station until the next load or "on". `text` = per mid station
// the state, the time between cabins, the speeds, the seam and camera spots for op pm. The text of "on" and "off" is the state before the rebuild: read again a second later.
using Newtonsoft.Json.Linq;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private JObject MidSeamCommand(JObject args)
        {
            object pin = R21System("ChairPinSystem");
            return new JObject { ["text"] = (string)pin.GetType().GetMethod("DevSeam", kAny).Invoke(pin, new object[] { (string)args["action"] ?? "read" }) };
        }
    }
}
