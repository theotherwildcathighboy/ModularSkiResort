// tools/testbridge/TestBridgeSystem.HazardLook.cs - the slide look. Dev bridge code, never player code. One action of the
// op {op:"hazard"} (the switch in TestBridgeSystem.Hazard.cs):
//
//   look {trail (optional: a name substring or "index:version"), control false}: read only without `control`. Replies the ribbon system's
//        status line (ribbons, builds, the slowest main-thread stage in ms, the slides drawn, the slowest relief stage) and, with a trail,
//        the slide look the ribbon draws on it now (SkiHazardSystem.LookJson: kind, crown / span / head, the stage shown, the pile's
//        share, in motion or not, the controlled release counters).
//        `control` true: a FORCED controlled release on that trail first (SkiHazardSystem.DebugControlRelease: past the control flag and
//        the hour, never past the occupancy read). A look only: it writes no component, so a save after it is the same save; the look
//        ends with the trail's control closure, or after 2 game hours without one.
using System;
using Newtonsoft.Json.Linq;
using Unity.Entities;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        /// <summary>load {trail, m (optional), count (optional)}: the snow load of the trail's start zone (SkiHazardSystem.DebugLoad). With m it is set to that many
        /// meters first, and the next update runs a pass. With count true it counts what a size 5 slide reaches at once: countMs. The counts
        /// in slices: sliceMaxMs, slices, slicedMs, parts, due.</summary>
        private JObject HazardLoad(JObject args)
        {
            HazardSystem();
            Entity trail = HazardFindTrail((string)args["trail"] ?? throw new ArgumentException("hazard load needs a trail"));
            var reply = JObject.Parse((string)HzCall("DebugLoad", trail, (float?)args["m"] ?? -1f, (bool?)args["count"] == true));
            reply["trail"] = EntityId(trail);
            reply["name"] = HazardTrailName(trail);
            return reply;
        }

        private JObject HazardLook(JObject args)
        {
            HazardSystem();
            object ribbons = R21System("TrailRibbonSystem");
            var reply = new JObject
            {
                ["ribbon"] = (string)(ribbons.GetType().GetProperty("Status", kAny) ?? throw new InvalidOperationException("TrailRibbonSystem has no Status"))
                    .GetValue(ribbons),
            };
            string key = (string)args["trail"];
            if (key == null)
                return reply;
            Entity trail = HazardFindTrail(key);
            reply["trail"] = EntityId(trail);
            reply["name"] = HazardTrailName(trail);
            if ((bool?)args["control"] == true)
                reply["control"] = (string)HzCall("DebugControlRelease", trail);
            reply["look"] = JObject.Parse((string)HzCall("LookJson", trail));
            return reply;
        }
    }
}
