// Op "trip": one way through the city by car, by transit and on foot, as the game's own pathfinder answers it: cost, time, waits, lines and the
// parking place. The answer takes some frames: `start` asks, `read` gives it. An end is a point "x,z" or a building's id; `citizen` asks as that
// person (weights, own car, home, cost cap: TripNeededSystem.cs:1106-1232, decompile 1.7.0f1). Without a citizen the car drives off at the start
// (PersonalCarAISystem.FindNewPath), so finding it is not counted. Each request belongs to an entity of ours (PathRequest in
// TestBridgeSystem.PathProbe.cs), so nobody in the city changes. Arguments and reply: ref/ops.md.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Colossal.Entities;
using Game.Buildings;
using Game.Citizens;
using Game.Common;
using Game.Pathfind;
using Game.Prefabs;
using Game.Routes;
using Game.Simulation;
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
        private static readonly string[] s_TripWays = { "car", "transit", "walking" };

        private sealed class TripAsk
        {
            public JToken From, To;
            public string Words, Note, CarNote;
            public float Km, Cap, WalkSpeed, CarSpeed = PathCarSpeed;
            public PathfindWeights Weights;
            public uint Frame;
            public readonly Entity[] Requests = new Entity[s_TripWays.Length];   // Null = this way was not asked
            public readonly List<Entity> Marks = new List<Entity>();             // our points on the map
            public JObject Answer;
        }

        /// <summary>One end: an entity with a place of its own, or a mark of ours that reaches the ways around it.</summary>
        private struct TripEnd
        {
            public Entity Entity;
            public float3 At;
            public float Reach;   // 0 = the building's own entrances
            public JToken Row;
            public string Name;
        }

        private TripAsk m_Trip;

        private JObject TripCommand(JObject args)
        {
            string action = (string)args["action"] ?? (args["to"] != null || args["from"] != null || args["citizen"] != null ? "start" : "read");
            switch (action)
            {
                case "start": return TripStart(args);
                case "read": return TripRead();
                case "clear": TripClear(); return new JObject { ["cleared"] = true };
                default: throw new ArgumentException("trip: action start | read | clear");
            }
        }

        private void TripClear()
        {
            if (m_Trip != null)
                TripFree(m_Trip);
            m_Trip = null;
        }

        private void TripFree(TripAsk trip)
        {
            foreach (Entity e in trip.Requests.Concat(trip.Marks))
            {
                if (EntityManager.Exists(e))
                    EntityManager.DestroyEntity(e);
            }
            trip.Marks.Clear();
        }

        private JObject TripStart(JObject args)
        {
            if (m_City.City == Entity.Null)
                throw new InvalidOperationException("no city loaded");
            float reach = (float?)args["reach"] ?? 100f;
            if (reach <= 0f || reach > 1000f)
                throw new ArgumentException("trip: reach 1 to 1000 (meters from a point to the next street or path)");
            Entity citizen = args["citizen"] != null ? WhyPerson(ParseEntity((string)args["citizen"])) : Entity.Null;
            if (citizen == Entity.Null && args["from"] == null)
                throw new ArgumentException("trip: from (x,z, index:version or a prefab name), or citizen=index:version to start where that person is");
            string goal = (string)args["to"];
            if (goal == null && (citizen == Entity.Null || (goal = TripTargetOf(citizen)) == null))
                throw new ArgumentException("trip: to (x,z, index:version or a prefab name)");

            TripClear();
            var trip = new TripAsk { Frame = m_Simulation.frameIndex, WalkSpeed = PeopleWalkSpeed() };
            m_Trip = trip;   // from here on `clear` and the next start remove what was made
            TripEnd from = args["from"] != null ? TripEndOf(trip, (string)args["from"], reach) : TripPlaceOf(trip, citizen, reach);
            TripEnd to = TripEndOf(trip, goal, reach);
            trip.From = from.Row;
            trip.To = to.Row;
            trip.Words = $"{from.Name} to {to.Name}";
            trip.Km = math.distance(from.At.xz, to.At.xz) / 1000f;

            PathfindParameters common = TripPerson(trip, citizen, args);
            var queue = World.GetOrCreateSystemManaged<PathfindSetupSystem>().GetQueue(this, 64);
            SetupQueueTarget start = TripSetup(from, PathMethod.Pedestrian), end = TripSetup(to, PathMethod.Pedestrian);

            PathfindParameters transit = common;
            transit.m_Methods = PathMethod.Pedestrian | RouteUtils.GetPublicTransportMethods(m_Time.normalizedTime);
            trip.Requests[1] = PathRequest(queue, transit, start, end);
            PathfindParameters walking = common;
            walking.m_Methods = PathMethod.Pedestrian;
            trip.Requests[2] = PathRequest(queue, walking, start, end);
            TripCar(trip, queue, citizen, common, from, args["from"] != null, reach, start, end);
            return new JObject
            {
                ["text"] = $"asked for {trip.Words}, {trip.Km:0.0} km as the crow flies. Read it with `trip` in a moment; the simulation must run",
                ["from"] = trip.From, ["to"] = trip.To, ["asked"] = trip.Requests.Count(e => e != Entity.Null),
            };
        }

        private string TripTargetOf(Entity citizen)
        {
            WhyOutside(citizen, out Entity creature);
            Entity target = PlaceBuilding(WhyTarget(citizen, creature));
            return target == Entity.Null || !EntityManager.Exists(target) ? null : EntityId(target);
        }

        private static SetupQueueTarget TripSetup(TripEnd end, PathMethod methods)
        {
            return new SetupQueueTarget { m_Type = SetupTargetType.CurrentLocation, m_Methods = methods, m_Entity = end.Entity, m_Value2 = end.Reach };
        }

        /// <summary>"x,z", an id or a prefab name. A company or household stands for the building it rents, what has no entrance of its own for its place.</summary>
        private TripEnd TripEndOf(TripAsk trip, string text, float reach)
        {
            if (text.Contains(","))
            {
                float[] v = text.Split(',').Select(p => float.Parse(p.Trim(), CultureInfo.InvariantCulture)).ToArray();
                if (v.Length != 2)
                    throw new ArgumentException($"trip: '{text}' is no x,z");
                return TripMark(trip, new float3(v[0], TerrainHeight(v[0], v[1]), v[1]), reach, $"{v[0]:0},{v[1]:0}");
            }
            Entity e = PlaceNamed(text);
            if (EntityManager.HasComponent<Citizen>(e))
                return TripPlaceOf(trip, e, reach);
            return TripAtEntity(trip, PlaceBuilding(e), reach);
        }

        private TripEnd TripAtEntity(TripAsk trip, Entity e, float reach)
        {
            if (!PlaceOf(e, out float3 at))
                throw new ArgumentException($"trip: {MarketName(e)} has no place on the map");
            if (!EntityManager.HasComponent<Building>(e))
                return TripMark(trip, at, reach, MarketName(e));
            return new TripEnd { Entity = e, At = at, Row = PlaceRow(e), Name = MarketName(e) };
        }

        /// <summary>Where a citizen is: the building, else the spot on the street.</summary>
        private TripEnd TripPlaceOf(TripAsk trip, Entity citizen, float reach)
        {
            if (WhyOutside(citizen, out Entity creature))
                return TripMark(trip, WhyMoveOf(creature).At, reach, "where " + EntityId(citizen) + " is");
            if (EntityManager.TryGetComponent(citizen, out CurrentBuilding inside) && EntityManager.Exists(inside.m_CurrentBuilding))
                return TripAtEntity(trip, inside.m_CurrentBuilding, reach);
            throw new ArgumentException($"trip: citizen {EntityId(citizen)} is in no building and not on the street");
        }

        private TripEnd TripMark(TripAsk trip, float3 at, float reach, string name)
        {
            Entity mark = EntityManager.CreateEntity();
            trip.Marks.Add(mark);
            EntityManager.AddComponentData(mark, new Game.Objects.Transform(at, quaternion.identity));
            EntityManager.AddComponent<LivePath>(mark);   // keeps it out of saves, as in PathRequest
            return new TripEnd { Entity = mark, At = at, Reach = reach, Name = name, Row = new JObject { ["name"] = name, ["x"] = Math.Round(at.x), ["z"] = Math.Round(at.z) } };
        }

        /// <summary>Weights, speed and rights of the person who asks; without one, those of an adult in the middle of the scales.</summary>
        private PathfindParameters TripPerson(TripAsk trip, Entity citizen, JObject args)
        {
            var p = new PathfindParameters { m_MaxSpeed = PathCarSpeed, m_MaxCost = ProbeFreeCost, m_TaxiIgnoredRules = VehicleUtils.GetIgnoredPathfindRulesTaxiDefaults() };
            Entity household = Entity.Null;
            if (citizen != Entity.Null && EntityManager.TryGetComponent(citizen, out HouseholdMember member) && EntityManager.TryGetComponent(member.m_Household, out Household data))
            {
                household = member.m_Household;
                Citizen person = EntityManager.GetComponentData<Citizen>(citizen);
                int size = EntityManager.TryGetBuffer(household, true, out DynamicBuffer<HouseholdCitizen> people) ? people.Length : 1;
                p.m_Weights = CitizenUtils.GetPathfindWeights(person, data, size);
                Purpose purpose = Purpose.Leisure;
                if (args["purpose"] != null && !Enum.TryParse((string)args["purpose"], true, out purpose))
                    throw new ArgumentException($"trip: purpose {args["purpose"]} is not one of the game's (Leisure, Shopping, GoingToWork, GoingHome, ...)");
                TripPriorityParametersData priorities = One<TripPriorityParametersData>();
                trip.Cap = priorities.GetMaxCost(priorities.GetPriority(purpose, person));
                trip.Note = $"as citizen {EntityId(citizen)}, who pays at most {trip.Cap:0} for {purpose}";
                if (EntityManager.TryGetComponent(household, out PropertyRenter home))
                    p.m_Authorization1 = home.m_Property;
                if (EntityManager.TryGetComponent(citizen, out Worker worker))
                    p.m_Authorization2 = PlaceBuilding(worker.m_Workplace);
                if (EntityManager.TryGetComponent(citizen, out CurrentTransport body))
                    trip.WalkSpeed = WhyWalkSpeed(body.m_CurrentTransport);
            }
            else
            {
                p.m_Weights = new PathfindWeights(5.625f, 2f, TripMoneyWeight(), 2f);   // CitizenUtils.cs:81-89 with the leisure counter at 7.5
                trip.Note = "as an adult with middle weights";
            }
            p.m_WalkSpeed = trip.WalkSpeed;
            trip.Weights = p.m_Weights;
            return p;
        }

        /// <summary>The median money weight of up to 300 households with a home.</summary>
        private float TripMoneyWeight()
        {
            using EntityQuery query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Household>(), ComponentType.ReadOnly<HouseholdCitizen>(), ComponentType.ReadOnly<PropertyRenter>(),
                ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            using NativeArray<Entity> homes = query.ToEntityArray(Allocator.Temp);
            var weights = new List<float>();
            for (int i = 0, step = math.max(1, homes.Length / 300); i < homes.Length; i += step)
                weights.Add(2500f * math.max(1, EntityManager.GetBuffer<HouseholdCitizen>(homes[i], true).Length) / math.max(250, (int)EntityManager.GetComponentData<Household>(homes[i]).m_ConsumptionPerDay));
            weights.Sort();
            return weights.Count > 0 ? weights[weights.Count / 2] : 1f;
        }

        /// <summary>The car: the citizen's own where it stands, or one that is on the road at the start. Then parking near the goal and the walk from there.</summary>
        private void TripCar(TripAsk trip, NativeQueue<SetupQueueItem> queue, Entity citizen, PathfindParameters p, TripEnd from, bool otherStart, float reach, SetupQueueTarget start, SetupQueueTarget end)
        {
            Entity car = citizen == Entity.Null ? TripAnyCar() : TripCarOf(citizen, out trip.CarNote);
            if (car == Entity.Null)
            {
                trip.CarNote = citizen == Entity.Null ? "no parked car in the city to take the size from" : "this person has no car to take";
                return;
            }
            PrefabRef prefab = EntityManager.GetComponentData<PrefabRef>(car);
            CarData data = EntityManager.GetComponentData<CarData>(prefab.m_Prefab);
            p.m_MaxSpeed.x = data.m_MaxSpeed;
            trip.CarSpeed = data.m_MaxSpeed;
            p.m_ParkingSize = VehicleUtils.GetParkingSize(EntityManager.GetComponentData<ObjectGeometryData>(prefab.m_Prefab), out _);
            p.m_Methods = VehicleUtils.GetPathMethods(data) | PathMethod.Parking | PathMethod.Pedestrian;
            p.m_IgnoredRules = VehicleUtils.GetIgnoredPathfindRules(data);
            p.m_VehicleTypes = CarTypes.PersonalCar;
            if (citizen != Entity.Null && EntityManager.TryGetComponent(car, out ParkedCar parked))
            {
                p.m_ParkingTarget = parked.m_Lane;   // walk to it first, as TripNeededSystem asks
                p.m_ParkingDelta = parked.m_CurvePosition;
                trip.Requests[0] = PathRequest(queue, p, start, end);
                return;
            }
            // On the road: a building has no lane of its own, so the drive starts from the streets around it
            TripEnd road = from.Reach > 0f ? from : TripMark(trip, from.At, math.max(reach, 100f), from.Name);
            SetupQueueTarget drive = TripSetup(road, VehicleUtils.GetPathMethods(data) | PathMethod.Parking);
            drive.m_RoadTypes = Game.Net.RoadTypes.Car;
            if (citizen != Entity.Null && otherStart)
                trip.CarNote = "the car is on the road now; asked as if it stood at `from`";
            trip.Requests[0] = PathRequest(queue, p, drive, end);
        }

        /// <summary>The car the person holds, else a free one of the household that stands somewhere (the game hands those out at home only).</summary>
        private Entity TripCarOf(Entity citizen, out string note)
        {
            note = null;
            Entity held = EntityManager.HasComponent<CarKeeper>(citizen) && EntityManager.IsComponentEnabled<CarKeeper>(citizen)
                ? EntityManager.GetComponentData<CarKeeper>(citizen).m_Car : Entity.Null;
            if (EntityManager.HasComponent<Game.Vehicles.PersonalCar>(held))
                return held;
            if (!EntityManager.TryGetComponent(citizen, out HouseholdMember member) || !EntityManager.TryGetBuffer(member.m_Household, true, out DynamicBuffer<OwnedVehicle> owned))
                return Entity.Null;
            for (int i = 0; i < owned.Length; i++)
            {
                Entity e = owned[i].m_Vehicle;
                if (EntityManager.TryGetComponent(e, out Game.Vehicles.PersonalCar car) && car.m_Keeper == Entity.Null && EntityManager.HasComponent<ParkedCar>(e) && !EntityManager.HasComponent<Bicycle>(e))
                {
                    note = "the person holds no car now; asked with a free one of the household";
                    return e;
                }
            }
            return Entity.Null;
        }

        private Entity TripAnyCar()
        {
            using EntityQuery query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<ParkedCar>(), ComponentType.ReadOnly<Game.Vehicles.PersonalCar>(), ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.Exclude<Bicycle>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            using NativeArray<Entity> cars = query.ToEntityArray(Allocator.Temp);
            foreach (Entity car in cars)
            {
                Entity prefab = EntityManager.GetComponentData<PrefabRef>(car).m_Prefab;
                if (EntityManager.HasComponent<CarData>(prefab) && EntityManager.HasComponent<ObjectGeometryData>(prefab))
                    return car;
            }
            return Entity.Null;
        }

        private JObject TripRead()
        {
            TripAsk trip = m_Trip ?? throw new InvalidOperationException("no trip asked: trip from=x,z to=x,z");
            if (trip.Answer != null)
                return trip.Answer;
            int pending = 0;
            foreach (Entity e in trip.Requests)
            {
                if (e == Entity.Null)
                    continue;
                if (!EntityManager.TryGetComponent(e, out PathInformation info))
                {
                    TripClear();
                    throw new InvalidOperationException("the city was loaded again since the start: ask again");
                }
                pending += (info.m_State & PathFlags.Pending) != 0 ? 1 : 0;
            }
            if (pending > 0)
            {
                uint waited = m_Simulation.frameIndex - trip.Frame;
                return new JObject { ["text"] = $"no answer yet for {pending} way(s) after {waited} frames" + (waited == 0 ? ": the simulation stands still" : ""), ["pending"] = pending, ["frames"] = waited };
            }

            var words = new List<string>();
            var o = new JObject { ["text"] = null, ["pending"] = 0, ["time"] = TimeState()["dateTime"], ["from"] = trip.From, ["to"] = trip.To, ["km"] = Math.Round(trip.Km, 2), ["asked"] = trip.Note };
            string best = null;
            double least = double.PositiveInfinity;
            for (int i = 0; i < s_TripWays.Length; i++)
            {
                string way = s_TripWays[i];
                if (trip.Requests[i] == Entity.Null)
                {
                    o[way] = new JObject { ["route"] = false, ["why"] = trip.CarNote };
                    words.Add($"{way}: {trip.CarNote}");
                    continue;
                }
                PathInformation info = EntityManager.GetComponentData<PathInformation>(trip.Requests[i]);
                PathReading path = ReadPath(trip.Requests[i], trip.WalkSpeed, trip.CarSpeed);
                if (info.m_Destination == Entity.Null)
                {
                    string why = info.m_TargetAvailability == PathTargetAvailability.NoStartTargets ? "no way starts near `from`"
                        : info.m_TargetAvailability == PathTargetAvailability.NoEndTargets ? "no way ends near `to`" : "the two are not connected";
                    o[way] = new JObject { ["route"] = false, ["why"] = why };
                    words.Add($"{way}: NO ROUTE, {why}");
                    continue;
                }
                double seconds = info.m_Duration + path.Wait, minutes = seconds * TransitClockMinutesPerSecond;   // the game's time has no waits in it
                JObject row = path.Row();
                row.Remove("movingS");
                row["cost"] = Math.Round(info.m_TotalCost);
                row["gameS"] = Math.Round(info.m_Duration);
                row["s"] = Math.Round(seconds);
                row["clockMin"] = Math.Round(minutes);
                if (trip.Cap > 0f)
                    row["tooDear"] = info.m_TotalCost > trip.Cap;
                if (i == 0 && trip.CarNote != null)
                    row["note"] = trip.CarNote;
                o[way] = row;
                // A transit answer without a ride is the walk again
                bool onlyWalk = i == 1 && path.Lines.Count == 0;
                string parks = path.Parks == null ? "" : $", parks at {path.Parks.Value.x:0},{path.Parks.Value.z:0}";
                words.Add(onlyWalk ? "transit: no line is cheaper than walking"
                    : $"{way}: {minutes:0} min on the clock, cost {info.m_TotalCost:0}{(trip.Cap > 0f && info.m_TotalCost > trip.Cap ? " (MORE THAN THIS PERSON PAYS)" : "")}, {PathMeters(path.Meters)}" +
                      (path.Lines.Count > 0 ? $" with {string.Join(", ", path.Lines)}, {path.Wait * TransitClockMinutesPerSecond:0} min waiting" : "") +
                      (i < 2 ? $", {PathMeters(path.WalkM)} on foot{parks}" : ""));
                if (info.m_TotalCost < least)
                {
                    least = info.m_TotalCost;
                    best = onlyWalk ? "walking" : way;
                }
            }
            o["cheapest"] = best;
            o["weights"] = new JObject
            {
                ["time"] = Math.Round(trip.Weights.m_Value.x, 2), ["behavior"] = Math.Round(trip.Weights.m_Value.y, 2),
                ["money"] = Math.Round(trip.Weights.m_Value.z, 2), ["comfort"] = Math.Round(trip.Weights.m_Value.w, 2),
            };
            o["leftOut"] = "taxis, bicycles, a car and transit in one trip, and the random part of up to 30 the game adds at both ends";
            o["text"] = $"{trip.Words}, {trip.Km:0.0} km as the crow flies, {trip.Note}: {string.Join("; ", words)}. " + (best == null ? "No way at all" : $"The game would take: {best}");
            trip.Answer = o;
            TripFree(trip);
            return o;
        }
    }
}
