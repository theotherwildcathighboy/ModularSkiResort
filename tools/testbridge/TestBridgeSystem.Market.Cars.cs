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
                if (MarketNearest(at, MarketXz(car)) > radius)
                    continue;
                all++;
                Add(owners, MarketCarOwner(car, at, radius));
                Add(drivers, MarketCarDriver(car));
                Add(lots, MarketTopOwner(EntityManager.GetComponentData<ParkedCar>(car).m_Lane));
            }
            cars.Dispose();
            q.Dispose();
            JObject Rows(SortedDictionary<string, int> map) => new JObject(map.OrderByDescending(r => r.Value).Take(12).Select(r => new JProperty(r.Key, r.Value)));
            return new JObject { ["lodges"] = lodges.Count, ["withinM"] = radius, ["cars"] = all, ["owner"] = Rows(owners), ["driver"] = Rows(drivers), ["lot"] = Rows(lots) };
        }

        private float2 MarketXz(Entity e) => EntityManager.GetComponentData<Game.Objects.Transform>(e).m_Position.xz;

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
            string group = MarketCarGroup(car, out Entity home);
            if (group != null)
                return group;
            double m = MarketNearest(lodges, MarketXz(home));
            return m <= radius ? "residents, home beside the lodge" : m <= 1500.0 ? "residents, home within 1.5 km" : "residents, home farther away";
        }

        /// <summary>The kind of owner, or null and the home when the car belongs to residents with one. Shared with op "parking".</summary>
        private string MarketCarGroup(Entity car, out Entity home)
        {
            home = Entity.Null;
            if (!EntityManager.HasComponent<PersonalCar>(car))
                return "company or city service";
            Entity household = EntityManager.HasComponent<Owner>(car) ? EntityManager.GetComponentData<Owner>(car).m_Owner : Entity.Null;
            if (household == Entity.Null || !EntityManager.Exists(household))
                return "nobody";
            if (EntityManager.HasComponent<TouristHousehold>(household))
                return "tourists";
            if (EntityManager.HasComponent<CommuterHousehold>(household))
                return "commuters from outside";
            home = EntityManager.HasComponent<PropertyRenter>(household) ? EntityManager.GetComponentData<PropertyRenter>(household).m_Property : Entity.Null;
            if (home == Entity.Null || !EntityManager.HasComponent<Game.Objects.Transform>(home))
                return "residents without a home";
            return null;
        }

        /// <summary>What the driver (the car's keeper) does now. No keeper = the car waits for its household, as at home.</summary>
        private string MarketCarDriver(Entity car)
        {
            Entity keeper = EntityManager.HasComponent<PersonalCar>(car) ? EntityManager.GetComponentData<PersonalCar>(car).m_Keeper : Entity.Null;
            if (keeper == Entity.Null || !EntityManager.Exists(keeper))
                return "no driver now";
            Entity building = EntityManager.HasComponent<CurrentBuilding>(keeper) ? EntityManager.GetComponentData<CurrentBuilding>(keeper).m_CurrentBuilding : Entity.Null;
            if (building == Entity.Null)
                return "on the way";
            bool ski = MarketName(building).StartsWith("Ski", StringComparison.Ordinal);
            if (EntityManager.HasComponent<Worker>(keeper) && MarketTop(EntityManager.GetComponentData<Worker>(keeper).m_Workplace) == MarketTop(building))
                return ski ? "at work in a ski building" : "at work elsewhere";
            return ski ? "guest in a ski building" : "in another building";
        }

        private Entity MarketTop(Entity e)
        {
            for (int i = 0; i < 8 && e != Entity.Null && EntityManager.Exists(e) && EntityManager.HasComponent<Owner>(e); i++)
            {
                Entity up = EntityManager.GetComponentData<Owner>(e).m_Owner;
                if (up == Entity.Null)
                    break;
                e = up;
            }
            return e;
        }

        private string MarketTopOwner(Entity lane)
        {
            Entity top = MarketTop(lane);
            return top == Entity.Null || !EntityManager.Exists(top) ? "?" : MarketName(top);
        }
    }
}
