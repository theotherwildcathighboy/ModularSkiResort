// tools/testbridge/TestBridgeSystem.LunchLinks.cs - {op:"rider", action:"lunchlinks"}: the lunch links of every station with their meters,
// read from SkiRiderSystem's private m_LunchLinks (station -> List<LunchLinkTo {Lodge, DistM}>) by reflection after DevLunchRead has
// refreshed them. Read-only; dev bridge code, never player code.
// Replies `stations`: per station its id, prefab, position, and `links` (lodge id, prefab, position, distM = the mod's own link distance,
// planM / dy = the transform-to-transform plan distance and height difference, for comparison), sorted by distM; `nearest` (the lodge
// with the smallest distM) and `inReach` (the lodges within the nearest + reachExtraM, the PickLodgeBySeats rule, seats aside), and
// `reachExtraM` (SkiLunchRules.ReachExtraM).

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Newtonsoft.Json.Linq;
using Unity.Entities;
using Unity.Mathematics;
using OTransform = Game.Objects.Transform;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private JObject RiderLunchLinks()
        {
            object system = RiderSystem();
            RiderCall("DevLunchRead");   // refreshes m_LunchLinks (RefreshLunchLinks) like the lunchread action
            FieldInfo f = m_RiderType.GetField("m_LunchLinks", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new InvalidOperationException("SkiRiderSystem has no m_LunchLinks");
            var dict = (IDictionary)f.GetValue(system);
            Type rules = m_RiderType.Assembly.GetType("SkiResortMod.Systems.SkiLunchRules");
            object extraObj = rules?.GetField("ReachExtraM", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
            float extra = extraObj != null ? Convert.ToSingle(extraObj) : 150f;
            var stations = new JArray();
            foreach (DictionaryEntry kv in dict)
            {
                var station = (Entity)kv.Key;
                float3 sp = EntityManager.HasComponent<OTransform>(station) ? EntityManager.GetComponentData<OTransform>(station).m_Position : float3.zero;
                var links = new List<(Entity lodge, float distM)>();
                foreach (object k in (IEnumerable)kv.Value)
                {
                    Type kt = k.GetType();
                    var lodge = (Entity)kt.GetField("Lodge").GetValue(k);
                    float d = (float)kt.GetField("DistM").GetValue(k);
                    links.Add((lodge, d));
                }
                links.Sort((a, b) => a.distM.CompareTo(b.distM));
                float best = links.Count > 0 ? links[0].distM : float.MaxValue;
                var arr = new JArray();
                var inReach = new JArray();
                foreach ((Entity lodge, float d) in links)
                {
                    float3 lp = EntityManager.HasComponent<OTransform>(lodge) ? EntityManager.GetComponentData<OTransform>(lodge).m_Position : float3.zero;
                    arr.Add(new JObject { ["lodge"] = EntityId(lodge), ["prefab"] = PrefabNameOf(lodge), ["pos"] = Vec(lp), ["distM"] = Math.Round(d, 1),
                        ["planM"] = Math.Round(math.distance(sp.xz, lp.xz), 1), ["dy"] = Math.Round(lp.y - sp.y, 1) });
                    if (d <= best + extra)
                        inReach.Add(EntityId(lodge));
                }
                stations.Add(new JObject { ["station"] = EntityId(station), ["prefab"] = PrefabNameOf(station), ["pos"] = Vec(sp), ["links"] = arr,
                    ["nearest"] = links.Count > 0 ? EntityId(links[0].lodge) : null, ["inReach"] = inReach });
            }
            return new JObject { ["stations"] = stations, ["count"] = stations.Count, ["reachExtraM"] = extra, ["frame"] = m_Simulation.frameIndex };
        }
    }
}
