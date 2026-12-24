// The parked cars of op "market": whose cars stand near the ski areas' road lodges, where the mod's parking census counts them (within
// SkiParkingRules.RadiusM of a lodge). Read only. The distance is the car's own position, the census takes the lane's nearest point, so the
// two totals can differ by a few cars.

using System;
using System.Collections.Generic;
using System.Linq;
using Game.Buildings;
using Game.Citizens;
using Game.Common;
using Game.Tools;
using Game.Vehicles;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        /// <summary>Every parked car near a lodge by who owns it, by what its driver does now and by the lot it stands in. Read it
        /// at 04:00 (nobody skis or works), at 08:00 and at noon. Cars that stay the whole day belong to neighbors or guests of hotels.</summary>
        private JToken MarketParkedCars()
        {
            object parking = MarketSystem("SkiLodgeParkingSystem");
            if (parking == null)
                return null;
            var lodges = new List<Entity>();
            var at = new List<float2>();
            parking.GetType().GetMethod("CopyLodgePositions", MarketAny).Invoke(parking, new object[] { lodges, at });
            double radius = Convert.ToDouble(FindTypeByName("SkiResortMod.Systems.SkiParkingRules").GetField("RadiusM", MarketAny).GetRawConstantValue());

            var owners = new SortedDictionary<string, int>();
            var drivers = new SortedDictionary<string, int>();
            var lots = new SortedDictionary<string, int>();
            void Add(SortedDictionary<string, int> map, string key) => map[key] = (map.TryGetValue(key, out int n) ? n : 0) + 1;
            int all = 0;

            EntityQuery q = EntityManager.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<ParkedCar>(), ComponentType.ReadOnly<Game.Objects.Transform>() },
                None = new[] { ComponentType.ReadOnly<Bicycle>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            NativeArray<Entity> cars = q.ToEntityArray(Allocator.Temp);
            foreach (Entity car in cars)
            {
                if (MarketNearest(at, PositionXz(car)) > radius)
                    continue;
                all++;
                Add(owners, MarketCarOwner(car, at, radius));
                Add(drivers, CarDriverDoing(car));
                Add(lots, TopOwnerName(EntityManager.GetComponentData<ParkedCar>(car).m_Lane));
            }
            cars.Dispose();
            q.Dispose();
            JObject Rows(SortedDictionary<string, int> map) => new JObject(map.OrderByDescending(r => r.Value).Take(12).Select(r => new JProperty(r.Key, r.Value)));
            return new JObject { ["lodges"] = lodges.Count, ["withinM"] = radius, ["cars"] = all, ["owner"] = Rows(owners), ["driver"] = Rows(drivers), ["lot"] = Rows(lots) };
        }

        private static double MarketNearest(List<float2> to, float2 p)
        {
            double best = double.PositiveInfinity;
            foreach (float2 t in to)
                best = Math.Min(best, math.distance(t, p));
            return best;
        }

        /// <summary>Who the car belongs to. A resident counts by the way from home to the nearest lodge.</summary>
        private string MarketCarOwner(Entity car, List<float2> lodges, double radius)
        {
            string group = CarOwnerKind(car, out Entity home);
            if (group != null)
                return group;
            double m = MarketNearest(lodges, PositionXz(home));
            return m <= radius ? "residents, home beside the lodge" : m <= 1500.0 ? "residents, home within 1.5 km" : "residents, home farther away";
        }
    }
}
