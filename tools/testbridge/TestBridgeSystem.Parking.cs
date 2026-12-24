// Op "parking": the car places around a point, by lot and by roadside: spaces, taken, free, fee, and whose cars stand there. A place counts when
// the middle of its lane is within the radius. The spaces of a lane are the game's own count (NetUtils.GetParkingSlotCount, decompile 1.7.0f1),
// a garage's its capacity; a roadside without marked slots has meters instead. Private, closed and service places are kept apart by the same
// rules as the ski mod's census (SkiParkingRules.cs). Whose car it is: MarketCarGroup in TestBridgeSystem.Market.Cars.cs, shared with op
// "market". Read only, one pass over the lanes and one over the parked cars per call. Arguments and reply: ref/ops.md.

using System;
using System.Collections.Generic;
using System.Linq;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Game.UI;
using Game.Vehicles;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private const double ParkingNearbyM = 500.0;   // a home this close to the point (or within a larger radius) makes the car a neighbor's

        /// <summary>One lot (its building or decal) or one street, split by who may park.</summary>
        private sealed class ParkingPlace
        {
            public string Name, Access;   // public, private, closed, service
            public bool Lot;
            public int Spaces, Taken, FeeMin = int.MaxValue, FeeMax;
            public double UnmarkedM, Away = double.PositiveInfinity;
            public readonly Dictionary<string, int> Owners = new Dictionary<string, int>();

            public int Free => Math.Max(0, Spaces - Taken);
        }

        private JObject ParkingCommand(JObject args)
        {
            if (m_City.City == Entity.Null)
                throw new InvalidOperationException("no city loaded");
            float3 near = TransitNear(args["near"]) ?? throw new ArgumentException("parking: near=x,z,radius (or an id or prefab name)");
            var places = new Dictionary<(Entity, string), ParkingPlace>();
            var laneTo = new Dictionary<Entity, ParkingPlace>();
            ParkingLanes(near, places, laneTo);
            ParkingGarages(near, places, laneTo);

            var homes = new List<double>();
            var drivers = new Dictionary<string, int>();
            double nearby = Math.Max(ParkingNearbyM, near.z);
            foreach ((Entity car, ParkingPlace place) in ParkingCars(laneTo))
            {
                place.Taken++;
                string group = MarketCarGroup(car, out Entity home);
                if (group == null)
                {
                    double m = math.distance(MarketXz(home), near.xy);
                    group = m <= nearby ? "live nearby" : "residents from farther away";
                    if (place.Access == "public")
                        homes.Add(m / 1000.0);
                }
                Tally(place.Owners, group);
                if (place.Access == "public")
                    Tally(drivers, MarketCarDriver(car));
            }

            List<ParkingPlace> open = places.Values.Where(p => p.Access == "public").ToList();
            JObject lots = ParkingSum(open.Where(p => p.Lot), out string lotWords), roadside = ParkingSum(open.Where(p => !p.Lot), out string roadWords);
            JObject all = ParkingSum(open, out string allWords);
            JObject owners = (JObject)all["owner"];
            JObject kept = new JObject();
            foreach (string access in new[] { "private", "closed", "service" })
                kept[access] = ParkingSum(places.Values.Where(p => p.Access == access), out _);
            string whose = string.Join(", ", owners.Properties().Select(p => $"{p.Value} {p.Name}"));
            return new JObject
            {
                ["text"] = $"public parking within {near.z:0} m of {near.x:0},{near.y:0}: {allWords}. Lots: {lotWords}. Roadside: {roadWords}" +
                    (whose == "" ? "" : $". Whose cars: {whose}") + $". Private besides: {kept["private"]["spaces"]} spaces, {kept["private"]["taken"]} taken",
                ["time"] = TimeState()["dateTime"], ["all"] = all, ["lots"] = lots, ["roadside"] = roadside, ["notPublic"] = kept,
                ["driver"] = Ranked(drivers), ["nearbyM"] = nearby, ["residentsHomeKm"] = MarketSpread(homes),
                ["places"] = new JArray(open.OrderByDescending(p => p.Spaces + p.Taken).ThenBy(p => p.Away).Take(20).Select(ParkingRow)),
                ["placesLeftOut"] = Math.Max(0, open.Count - 20),
            };
        }

        private static void Tally(Dictionary<string, int> map, string key, int n = 1) => map[key] = (map.TryGetValue(key, out int old) ? old : 0) + n;

        private static JObject Ranked(Dictionary<string, int> map)
            => new JObject(map.OrderByDescending(r => r.Value).ThenBy(r => r.Key, StringComparer.Ordinal).Select(r => new JProperty(r.Key, r.Value)));

        private static JToken ParkingFee(int min, int max) => min == int.MaxValue ? null : min == max ? (JToken)min : $"{min} to {max}";

        private static JObject ParkingRow(ParkingPlace p)
        {
            var row = new JObject { ["name"] = p.Name, ["kind"] = p.Lot ? "lot" : "roadside", ["m"] = Math.Round(p.Away), ["spaces"] = p.Spaces, ["taken"] = p.Taken, ["free"] = p.Free, ["fee"] = ParkingFee(p.FeeMin, p.FeeMax) };
            if (p.UnmarkedM > 0.0)
                row["unmarkedM"] = Math.Round(p.UnmarkedM);
            row["owner"] = Ranked(p.Owners);
            return row;
        }

        private static JObject ParkingSum(IEnumerable<ParkingPlace> of, out string words)
        {
            int count = 0, spaces = 0, taken = 0, free = 0, min = int.MaxValue, max = 0;
            double unmarked = 0.0;
            var owners = new Dictionary<string, int>();
            foreach (ParkingPlace p in of)
            {
                count++;
                spaces += p.Spaces;
                taken += p.Taken;
                free += p.Free;
                min = Math.Min(min, p.FeeMin);
                max = Math.Max(max, p.FeeMax);
                unmarked += p.UnmarkedM;
                foreach (KeyValuePair<string, int> owner in p.Owners)
                    Tally(owners, owner.Key, owner.Value);
            }
            JToken fee = ParkingFee(min, max);
            words = count == 0 ? "none" : $"{taken} cars on {spaces} spaces, {free} free, fee {fee}" + (unmarked > 0.0 ? $" (and {unmarked:0} m without marked slots)" : "");
            return new JObject { ["places"] = count, ["spaces"] = spaces, ["taken"] = taken, ["free"] = free, ["fee"] = fee, ["unmarkedM"] = Math.Round(unmarked), ["owner"] = Ranked(owners) };
        }

        private void ParkingLanes(float3 near, Dictionary<(Entity, string), ParkingPlace> places, Dictionary<Entity, ParkingPlace> laneTo)
        {
            using EntityQuery query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Game.Net.ParkingLane>(), ComponentType.ReadOnly<Curve>(), ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            using NativeArray<Entity> lanes = query.ToEntityArray(Allocator.Temp);
            using NativeArray<Curve> curves = query.ToComponentDataArray<Curve>(Allocator.Temp);
            for (int i = 0; i < lanes.Length; i++)
            {
                double away = ParkingAway(curves[i], near);
                if (away > near.z)
                    continue;
                Game.Net.ParkingLane lane = EntityManager.GetComponentData<Game.Net.ParkingLane>(lanes[i]);
                if (!EntityManager.TryGetComponent(EntityManager.GetComponentData<PrefabRef>(lanes[i]).m_Prefab, out ParkingLaneData data) ||
                    (data.m_RoadTypes & RoadTypes.Car) == 0 || (lane.m_Flags & ParkingLaneFlags.VirtualLane) != 0)
                    continue;   // bicycle stands, and lanes for getting in and out only
                const ParkingLaneFlags both = ParkingLaneFlags.AllowEnter | ParkingLaneFlags.AllowExit;
                string access = (lane.m_Flags & ParkingLaneFlags.SpecialVehicles) != 0 ? "service"
                    : lane.m_AccessRestriction != Entity.Null && (lane.m_Flags & both) != both ? "private"
                    : (lane.m_Flags & ParkingLaneFlags.ParkingDisabled) != 0 ? "closed" : "public";
                bool marked = data.m_SlotInterval > 0f;
                ParkingPlace place = ParkingPlaceOf(places, lanes[i], access, away, lane.m_ParkingFee);
                laneTo[lanes[i]] = place;
                if (marked)
                    place.Spaces += math.max(0, NetUtils.GetParkingSlotCount(curves[i], lane, data));
                else
                    place.UnmarkedM += curves[i].m_Length;
            }
        }

        private void ParkingGarages(float3 near, Dictionary<(Entity, string), ParkingPlace> places, Dictionary<Entity, ParkingPlace> laneTo)
        {
            using EntityQuery query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<GarageLane>(), ComponentType.ReadOnly<Game.Net.ConnectionLane>(), ComponentType.ReadOnly<Curve>(),
                ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            using NativeArray<Entity> lanes = query.ToEntityArray(Allocator.Temp);
            using NativeArray<Curve> curves = query.ToComponentDataArray<Curve>(Allocator.Temp);
            for (int i = 0; i < lanes.Length; i++)
            {
                double away = ParkingAway(curves[i], near);
                if (away > near.z)
                    continue;
                Game.Net.ConnectionLane link = EntityManager.GetComponentData<Game.Net.ConnectionLane>(lanes[i]);
                GarageLane garage = EntityManager.GetComponentData<GarageLane>(lanes[i]);
                if ((link.m_RoadTypes & RoadTypes.Car) == 0)
                    continue;
                const ConnectionLaneFlags both = ConnectionLaneFlags.AllowEnter | ConnectionLaneFlags.AllowExit;
                string access = link.m_AccessRestriction != Entity.Null && (link.m_Flags & both) != both ? "private"
                    : (link.m_Flags & ConnectionLaneFlags.Disabled) != 0 ? "closed" : "public";
                ParkingPlace place = ParkingPlaceOf(places, lanes[i], access, away, garage.m_ParkingFee);
                laneTo[lanes[i]] = place;
                place.Spaces += garage.m_VehicleCapacity;
            }
        }

        private static double ParkingAway(Curve curve, float3 near) => math.distance(MathUtils.Position(curve.m_Bezier, 0.5f).xz, near.xy);

        /// <summary>The place a lane belongs to: what stands on the map at the top of its owners (building, lot), else the street of its road.</summary>
        private ParkingPlace ParkingPlaceOf(Dictionary<(Entity, string), ParkingPlace> places, Entity lane, string access, double away, int fee)
        {
            Entity top = MarketTop(lane);
            bool lot = EntityManager.HasComponent<Game.Objects.Transform>(top);
            if (!lot && EntityManager.TryGetComponent(top, out Aggregated street) && EntityManager.Exists(street.m_Aggregate))
                top = street.m_Aggregate;
            if (!places.TryGetValue((top, access), out ParkingPlace place))
            {
                string name = lot || !EntityManager.HasComponent<Aggregate>(top) ? MarketName(top) : World.GetOrCreateSystemManaged<NameSystem>().GetRenderedLabelName(top);
                places[(top, access)] = place = new ParkingPlace { Name = name, Access = access, Lot = lot };
            }
            place.Away = Math.Min(place.Away, away);
            place.FeeMin = Math.Min(place.FeeMin, fee);
            place.FeeMax = Math.Max(place.FeeMax, fee);
            return place;
        }

        /// <summary>The cars on these lanes. A trailer counts with its car, a bicycle not at all.</summary>
        private List<(Entity Car, ParkingPlace Place)> ParkingCars(Dictionary<Entity, ParkingPlace> laneTo)
        {
            var found = new List<(Entity, ParkingPlace)>();
            using EntityQuery query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<ParkedCar>(),
                ComponentType.Exclude<Bicycle>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            using NativeArray<Entity> cars = query.ToEntityArray(Allocator.Temp);
            using NativeArray<ParkedCar> parked = query.ToComponentDataArray<ParkedCar>(Allocator.Temp);
            for (int i = 0; i < cars.Length; i++)
            {
                if (!laneTo.TryGetValue(parked[i].m_Lane, out ParkingPlace place))
                    continue;
                if (EntityManager.TryGetComponent(cars[i], out Controller controller) && controller.m_Controller != Entity.Null && controller.m_Controller != cars[i])
                    continue;
                found.Add((cars[i], place));
            }
            return found;
        }
    }
}
