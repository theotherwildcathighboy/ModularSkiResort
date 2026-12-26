// tools/testbridge/Ski/TestBridgeSystem.MidStation.cs - the mid stations (MidStationSystem, MidStationSnapSystem). Dev bridge code, never player code.
// Op {op:"midstation"}: `text` = every pair with its gap, offset, turn and step, its lower lift and where the upper base takes its power;
// `snapped`, `partner`, `tooSteep`, `bend`, `offers` = the gondola station on the object tool now. {piece:"<prefab>"} = a stand-in for the piece between
// two halves at an angle until the next load, "" = the real one. {at:[[x,z],...]} = `heights`, the ground as drawn there (lots leveled).
// By reflection: the bridge does not reference the mod.
using System;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private JObject MidStationCommand(JObject args)
        {
            object mid = R21System("MidStationSystem"), snap = R21System("MidStationSnapSystem");
            object Get(string name) => snap.GetType().GetProperty(name, kAny).GetValue(snap);
            string piece = (string)args["piece"];
            string stands = piece == null ? null : (string)mid.GetType().GetMethod("DevBend", kAny).Invoke(mid, new object[] { piece });
            return new JObject
            {
                ["piece"] = stands,
                ["heights"] = args["at"] is JArray at ? new JArray(at.Select(p => Math.Round(TerrainHeight((float)p[0], (float)p[1]), 2))) : null,
                ["text"] = (string)mid.GetType().GetMethod("DevRead", kAny).Invoke(mid, null),
                ["snapped"] = (bool)Get("Snapped"),
                ["partner"] = Get("Partner").ToString(),
                ["tooSteep"] = (bool)Get("TooSteep"),
                ["bend"] = Get("Bend").ToString(),
                ["offers"] = (bool)Get("Offers"),
            };
        }
    }
}
