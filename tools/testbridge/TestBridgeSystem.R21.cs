// tools/testbridge/TestBridgeSystem.R21.cs - 1.1 r21/avaworld (avalanches in the world). Dev bridge code, never player code. Two actions of
// the op {op:"hazard"} (the switch in TestBridgeSystem.Slot8.cs). Every write action is a FORCED state: never save the city after one.
//
//   dayslide {trail (a name substring or "index:version"), dry false}: the DAYTIME slide on that trail now (SkiHazardSystem.DaySlide with
//        forced = true, chance 1, dice 0): past the dice and the DayGate (the bridge skips the lift hours, coverage, the injury option and
//        the city's Natural disasters), but NOT past custody: the occupancy check without the trail's skiers runs first, and an occupied
//        trail does not slide (the reply says why). Then Slide (debris, lifts, buildings, roads) and the catch request (at most 2 skiers, 1
//        with an active patrol building in the area; SkiCarrierSystem applies it in its next frame). `dry` replies the skiers in the corridor
//        and the path without the slide. A slide on a trail without skiers in the corridor hurts nobody (start a ski day first).
//   world: read only. The injury counters (SkiHurtSystem, SkiRiderSystem.ReleaseHurt, SkiCarrierSystem's catches), the citizens injured last
//        with their vanilla HealthProblem (flags, the healthcare request and its Dispatched handler = the ambulance, whether the creature sits
//        in a vehicle), the road edges with debris (per car lane: the wear now, the wear before the slide, vanilla's speed factor) and the
//        cut-off Welcome Signs, plus the daytime counters.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Colossal.Entities;
using Game.Citizens;
using Game.Net;
using Game.Simulation;
using Newtonsoft.Json.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private object R21System(string type)
        {
            HazardSystem();
            Type t = m_HazardType.Assembly.GetType("SkiResortMod.Systems." + type) ?? throw new InvalidOperationException($"{type} is not in this build (older than r21)");
            return World.GetExistingSystemManaged(t) ?? throw new InvalidOperationException($"{type} is not registered");
        }

        private static string R21Call(object sys, string method) =>
            (string)(sys.GetType().GetMethod(method, kAny) ?? throw new InvalidOperationException($"{sys.GetType().Name} has no {method}")).Invoke(sys, null);

        private JObject HazardDaySlide(JObject args)
        {
            HazardSystem();
            Entity trail = HazardFindTrail((string)args["trail"] ?? throw new ArgumentException("hazard dayslide: trail"));
            var memo = (IDictionary)HzField("m_Memo");
            object m = memo[trail];
            var runout = (float2[])F(m, "Runout");
            if (runout == null || runout.Length == 0)
                throw new InvalidOperationException($"trail {HazardTrailName(trail)} has no runout (no start zone)");
            object hz = HazardComp(trail) ?? throw new InvalidOperationException("the trail has no SkiTrailHazard yet (wait for the first pass)");
            object carriers = HzField("m_Carriers");
            int onRunout = (int)carriers.GetType().GetMethod("SkiersInCorridor", kAny).Invoke(carriers, new object[] { trail, runout, (float)F(m, "HalfWidthM") });
            var reply = new JObject
            {
                ["trail"] = EntityId(trail), ["name"] = HazardTrailName(trail), ["skiersInCorridor"] = onRunout, ["covered"] = (bool)F(m, "Covered"),
                ["danger"] = Math.Round((double)F(m, "H"), 3), ["halfWidthM"] = Math.Round((float)F(m, "HalfWidthM"), 1),
                ["terrain"] = Math.Round((float)F(m, "Terrain"), 3), ["forestAnchor"] = Math.Round((float)F(m, "Anchor"), 3),
            };
            if ((bool?)args["dry"] == true)
            {
                reply["slid"] = false;
                return reply;
            }
            int before = (int)HzField("m_DaySlides");
            int above = (int)carriers.GetType().GetMethod("SkiersAbove", kAny).Invoke(carriers, new object[] { trail, (float)F(m, "ZoneBottomY") });
            reply["skiersOnStartZone"] = above;
            bool changed = (bool)HzCall("DaySlide", trail, m, hz, m_Simulation.frameIndex, 1.0, 0.0, true, above);
            reply["slid"] = (int)HzField("m_DaySlides") > before;
            reply["changed"] = changed;
            reply["note"] = (bool)reply["slid"] ? "the catch runs in SkiCarrierSystem's next frame, the injury a frame after the release: read `world`"
                                                : "held back by custody (see the Hazard [slide] log line)";
            if (changed)
                HzCall("Published");
            return reply;
        }

        private JObject HazardWorld()
        {
            HazardSystem();
            object hurt = R21System("SkiHurtSystem"), riders = R21System("SkiRiderSystem"), carriers = HzField("m_Carriers");
            var counts = JObject.Parse("{" + R21Call(hurt, "CountsJson") + "," + R21Call(riders, "HurtCountsJson") + "," +
                                       R21Call(carriers, "SlideCountsJson") + "}");
            var injured = new JArray();
            foreach (Entity c in (IEnumerable<Entity>)hurt.GetType().GetProperty("RecentInjured", kAny).GetValue(hurt))
            {
                var row = new JObject { ["citizen"] = EntityId(c), ["exists"] = EntityManager.Exists(c) };
                if (EntityManager.Exists(c) && EntityManager.TryGetComponent(c, out HealthProblem hp))
                {
                    row["flags"] = hp.m_Flags.ToString();
                    row["request"] = hp.m_HealthcareRequest == Entity.Null ? null : EntityId(hp.m_HealthcareRequest);
                    if (hp.m_HealthcareRequest != Entity.Null && EntityManager.Exists(hp.m_HealthcareRequest) &&
                        EntityManager.TryGetComponent(hp.m_HealthcareRequest, out Dispatched d))
                        row["ambulance"] = d.m_Handler == Entity.Null ? null : EntityId(d.m_Handler) + " " + PrefabNameOf(d.m_Handler);
                }
                else
                    row["flags"] = "no HealthProblem (cured, or never applied)";
                if (EntityManager.Exists(c) && EntityManager.TryGetComponent(c, out CurrentTransport ct) && EntityManager.Exists(ct.m_CurrentTransport))
                    row["inVehicle"] = EntityManager.HasComponent<Game.Creatures.CurrentVehicle>(ct.m_CurrentTransport);
                injured.Add(row);
            }
            var roads = new JArray();
            foreach (DictionaryEntry e in (IDictionary)HzField("m_RoadDebris"))
            {
                var edge = (Entity)e.Key;
                object rd = e.Value;
                var lanes = (Entity[])F(rd, "Lanes");
                var beforeW = (float[])F(rd, "Before");
                var lr = new JArray();
                for (int i = 0; i < lanes.Length; i++)
                {
                    float w = EntityManager.Exists(lanes[i]) && EntityManager.TryGetComponent(lanes[i], out LaneCondition lc) ? lc.m_Wear : float.NaN;
                    float s = math.saturate((w - 2.5f) * (2f / 15f));
                    lr.Add(new JObject { ["lane"] = EntityId(lanes[i]), ["wear"] = Math.Round(w, 2), ["before"] = Math.Round(beforeW[i], 2),
                        ["speedFactor"] = Math.Round(1f - s * s * 0.5f, 3) });
                }
                roads.Add(new JObject { ["edge"] = EntityId(edge), ["prefab"] = PrefabNameOf(edge), ["trail"] = EntityId((Entity)F(rd, "Trail")),
                    ["fallbackFrame"] = (int)F(rd, "FallbackFrame"), ["lanes"] = lr });
            }
            var cut = new JArray();
            foreach (Entity s in (IEnumerable<Entity>)HzField("m_CutOff"))
                cut.Add(new JObject { ["sign"] = EntityId(s), ["prefab"] = PrefabNameOf(s) });
            return new JObject
            {
                ["frame"] = m_Simulation.frameIndex, ["counts"] = counts, ["injured"] = injured, ["roads"] = roads, ["cutOff"] = cut,
                ["day"] = (string)HzCall("DayCounters"),
            };
        }
    }
}
