// Op "skidays": the open ski days of the city, one short row each, with `near` = only guests who set out from there (a village, a quarter).
// Read only and by reflection, as in TestBridgeSystem.Why.Ski.cs. The mod drops a day when it ends, so a whole day is counted by reading every 20
// seconds and joining the rows by `key` (citizen and the frame of the start).

using System;
using Game.Objects;
using Newtonsoft.Json.Linq;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private JObject SkiDaysCommand(JObject args)
        {
            float3? near = TransitNear(args["near"]);
            object claims = WhyClaims(WhyModSystem("SkiDaySystem")) ?? throw new ArgumentException("skidays: the ski mod keeps no list of ski days here");
            Entity[] citizens = WhyColumn<Entity>(claims, "Citizen"), lodges = WhyColumn<Entity>(claims, "Lodge"), origins = WhyColumn<Entity>(claims, "Origin");
            uint[] sent = WhyColumn<uint>(claims, "ClaimFrame"), arrived = WhyColumn<uint>(claims, "ArrivalFrame"), ended = WhyColumn<uint>(claims, "EndFrame");
            byte[] states = WhyColumn<byte>(claims, "State"), classes = WhyColumn<byte>(claims, "Class"), kinds = WhyColumn<byte>(claims, "Kinds");
            // 1 = a pass holder's own plan. null on a build without them
            byte[] planned = claims.GetType().GetGenericArguments()[0].GetField("Planned", MarketAny) == null ? null : WhyColumn<byte>(claims, "Planned");
            var rows = new JArray();
            int unplaced = 0;
            for (int i = 0; i < citizens.Length; i++)
            {
                if (near.HasValue)
                {
                    if (!EntityManager.Exists(origins[i]) || !EntityManager.HasComponent<Transform>(origins[i]))
                    {
                        unplaced++;
                        continue;
                    }
                    float2 at = EntityManager.GetComponentData<Transform>(origins[i]).m_Position.xz;
                    if (math.distance(at, near.Value.xy) > near.Value.z)
                        continue;
                }
                rows.Add(new JArray
                {
                    $"{citizens[i].Index}:{sent[i]}", states[i], WhyName(s_WhyClaimClasses, classes[i]), WhyClockAt(sent[i]),
                    arrived[i] == 0 ? null : WhyClockAt(arrived[i]), ended[i] == 0 ? null : WhyClockAt(ended[i]), kinds[i], $"{lodges[i].Index}:{lodges[i].Version}", planned?[i],
                });
            }
            return new JObject
            {
                ["columns"] = new JArray("key", "state", "sentAs", "sentAt", "arrivedAt", "endedAt", "kinds", "lodge", "planned"), ["all"] = citizens.Length,
                ["unplaced"] = unplaced, ["rows"] = rows,
            };
        }
    }
}
