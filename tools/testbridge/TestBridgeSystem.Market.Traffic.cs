// The city's road traffic for op "market" (`city.traffic`): do our guests slow the roads down? The game keeps for every road how far its
// vehicles got and how far they would get at full speed, for four times of the day (midnight, 06:00, 12:00, 18:00). The numbers follow about
// the last day (TrafficFlowSystem). The traffic view averages all roads alike, and an empty road counts as 100 %, so jams hardly show in it.
// `speedPct` weighs each road by its traffic instead. Read only.

using System;
using System.Collections.Generic;
using System.Linq;
using Game.Common;
using Game.Net;
using Game.Tools;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private const float MarketRoadsNearM = 1000f;
        private const float MarketJamBelow = 0.5f;   // under half of the full speed

        /// <summary>One group of roads: sums per time of the day.</summary>
        private struct RoadSums
        {
            public int Roads, Used;
            public float4 View, Free, Driven, Jammed;

            public void Add(in Road road)
            {
                float4 free = road.m_TrafficFlowDuration0 + road.m_TrafficFlowDuration1;       // the way at full speed
                float4 driven = road.m_TrafficFlowDistance0 + road.m_TrafficFlowDistance1;     // the way they made
                float4 speed = math.select(1f, math.saturate(driven / math.max(free, 1e-6f)), free > 1e-6f);
                Roads++;
                Used += math.any(free > 1e-6f) ? 1 : 0;
                View += speed;
                Free += free;
                Driven += driven;
                Jammed += math.select(0f, driven, speed < MarketJamBelow);
            }

            public JObject Read()
            {
                float all = Math.Max(1, Roads);
                float free = math.csum(Free), driven = math.csum(Driven);
                JArray Each(float4 v, double times, int digits) =>
                    new JArray(Enumerable.Range(0, 4).Select(i => math.isfinite(v[i]) ? (JToken)Math.Round(v[i] * times, digits) : null).ToArray());
                return new JObject
                {
                    ["roads"] = Roads,
                    ["roadsUsed"] = Used,
                    ["speedPct"] = free > 0f ? (JToken)Math.Round(100.0 * driven / free, 1) : null,       // of the full speed, all vehicles
                    ["speedPctByTime"] = Each(Driven / Free, 100.0, 1),
                    ["volume"] = Math.Round((double)driven),                                            // vehicle way, only good to compare
                    ["volumeByTime"] = Each(Driven, 1.0, 0),
                    ["jammedPct"] = driven > 0f ? (JToken)Math.Round(100.0 * math.csum(Jammed) / driven, 1) : null,   // of the way, on roads under half speed
                    ["viewPct"] = Math.Round(100.0 * math.csum(View) / (4.0 * all), 1),                   // the game's own average
                };
            }
        }

        /// <summary>All roads of the city, and the ones within MarketRoadsNearM of a road lodge.</summary>
        private JObject MarketTraffic(List<float2> targets)
        {
            // the game's own choice of roads (TrafficInfoviewUISystem, TrafficFlowSystem.m_AllRoadsQuery)
            EntityQuery q = EntityManager.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Road>(), ComponentType.ReadOnly<Aggregated>(), ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Native>() },
            });
            NativeArray<Road> roads = q.ToComponentDataArray<Road>(Allocator.Temp);
            NativeArray<Curve> curves = q.ToComponentDataArray<Curve>(Allocator.Temp);
            RoadSums city = default, near = default;
            for (int i = 0; i < roads.Length; i++)
            {
                Road road = roads[i];
                city.Add(in road);
                if (targets.Count > 0 && MarketNearest(targets, (curves[i].m_Bezier.a.xz + curves[i].m_Bezier.d.xz) * 0.5f) <= MarketRoadsNearM)
                    near.Add(in road);
            }
            roads.Dispose();
            curves.Dispose();
            q.Dispose();
            return new JObject { ["times"] = "0:00, 6:00, 12:00, 18:00", ["city"] = city.Read(), ["nearLodges"] = near.Read(), ["nearM"] = MarketRoadsNearM };
        }
    }
}
