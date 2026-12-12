// tools/testbridge/TestBridgeSystem.Outfits.cs - the winter outfits of our skiers. Dev bridge code, never player code.
// Reflection on the production SkiRiderSystem (the bridge does not reference the mod).
//
//   {op:"outfits"}                       read: SkiRiderSystem.DevOutfitRead(false): per human prefab the warm pool of its winter set
//                                        (warm / size, rejected, no warm top, no long legs), the dress counters of this load, and the
//                                        riders now: total, Cold, warm by the rule, coldShare / warmShare, and for the drawn ones whether
//                                        vanilla's MeshGroup pick equals the rule's prediction (drawnMatch / drawnMismatch + up to 10 rows).
//   {op:"outfits", detail:true}          the same with every character of each winter set: meshes, overlays, verdict, why, weight.
//   {op:"outfits", action:"on", on:false}  SkiRiderSystem.DevOutfits: the outfits off (A/B); a dressed creature keeps its outfit.
using System;
using Newtonsoft.Json.Linq;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private JObject OutfitsCommand(JObject args)
        {
            switch ((string)args["action"] ?? "read")
            {
                case "read":
                    {
                        JObject r = JObject.Parse((string)RiderCall("DevOutfitRead", (bool?)args["detail"] ?? false));
                        r["frame"] = m_Simulation.frameIndex;
                        return r;
                    }
                case "on":
                    return new JObject { ["on"] = (bool)RiderCall("DevOutfits", (bool?)args["on"] ?? true), ["frame"] = m_Simulation.frameIndex };
                default:
                    throw new ArgumentException("outfits: action read {detail} | on {on}");
            }
        }
    }
}
