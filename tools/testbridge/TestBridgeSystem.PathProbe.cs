// Why a trip from home to a building finds no route. The op asks the game's own pathfinder for the leisure trip TripNeededSystem would ask for
// (TripNeededSystem.cs:1106-1232, 1.7.0f1), for a sample of residents, once per variant:
//   cap        the game's own budget (TripPriorityParametersData.GetMaxCost of the leisure priority)
//   free       no practical budget (100,000), traffic counted: a failure here means that no route exists
//   freeNoFlow the same with PathfindFlags.IgnoreFlow: what the trip costs on empty roads
// Read only for the city: each request is owned by a probe entity of ours, and no citizen changes. Bicycles are left out.
// The op's actions and keys: ref/ops.md, pathprobe.

using System;
using System.Collections.Generic;
using System.Linq;
using Game.Buildings;
using Game.Citizens;
using Game.Objects;
using Game.Pathfind;
using Game.Prefabs;
using Game.Routes;
using Game.Simulation;
using Game.Vehicles;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private const float ProbeFreeCost = 100000f;
        private static readonly string[] s_ProbeVariants = { "cap", "free", "freeNoFlow" };

        private sealed class PathProbe
        {
            public Entity Citizen;
            public bool Car;
            public float Km, Cap;
            public int Leisure;
            public readonly Entity[] Requests = new Entity[s_ProbeVariants.Length];
        }

        private readonly List<PathProbe> m_PathProbes = new List<PathProbe>();

        private JObject PathProbeCommand(JObject args)
        {
            switch ((string)args["action"] ?? "status")
            {
                case "start": return PathProbeStart(args);
                case "status": return PathProbeStatus();
                case "clear": PathProbeClear(); return new JObject { ["cleared"] = true };
                default: throw new ArgumentException("pathprobe: action start | status | clear");
            }
        }

        private void PathProbeClear()
        {
            foreach (PathProbe p in m_PathProbes)
                foreach (Entity e in p.Requests)
                    if (EntityManager.Exists(e))
                        EntityManager.DestroyEntity(e);
            m_PathProbes.Clear();
        }

        private JObject PathProbeStart(JObject args)
        {
            PathProbeClear();
            Entity to = ParseEntity((string)args["to"] ?? throw new ArgumentException("pathprobe start: to (index:version)"));
            int count = math.clamp((int?)args["count"] ?? 60, 1, 200);
            float minKm = (float?)args["minKm"] ?? 0f, maxKm = (float?)args["maxKm"] ?? 7f;
            string car = (string)args["car"] ?? "any";
            float3 target = EntityManager.GetComponentData<Game.Objects.Transform>(to).m_Position;

            TripPriorityParametersData priorities = One<TripPriorityParametersData>();
            HumanData human = One<HumanData>(ComponentType.ReadOnly<ResidentData>());
            var prefabRefs = GetComponentLookup<PrefabRef>(true);
            var geometry = GetComponentLookup<ObjectGeometryData>(true);
            Unity.Mathematics.Random random = new Unity.Mathematics.Random(math.max(1u, (uint?)args["seed"] ?? 7u));

            using EntityQuery query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Citizen>(), ComponentType.ReadOnly<HouseholdMember>(),
                ComponentType.ReadOnly<CarKeeper>(), ComponentType.Exclude<Game.Common.Deleted>(), ComponentType.Exclude<Game.Tools.Temp>());
            using NativeArray<Entity> citizens = query.ToEntityArray(Allocator.Temp);
            var queue = World.GetOrCreateSystemManaged<PathfindSetupSystem>().GetQueue(this, 64);
            for (int tries = 0; citizens.Length > 0 && tries < 200000 && m_PathProbes.Count < count; tries++)
            {
                Entity citizen = citizens[random.NextInt(citizens.Length)];
                Citizen data = EntityManager.GetComponentData<Citizen>(citizen);
                Entity household = EntityManager.GetComponentData<HouseholdMember>(citizen).m_Household;
                if (data.GetAge() != CitizenAge.Adult || !EntityManager.HasComponent<PropertyRenter>(household) || !EntityManager.HasComponent<Household>(household))
                    continue;
                Entity home = EntityManager.GetComponentData<PropertyRenter>(household).m_Property;
                if (!EntityManager.Exists(home) || !EntityManager.HasComponent<Game.Objects.Transform>(home))
                    continue;
                float km = math.distance(EntityManager.GetComponentData<Game.Objects.Transform>(home).m_Position.xz, target.xz) / 1000f;
                if (km < minKm || km > maxKm)
                    continue;

                Entity vehicle = EntityManager.IsComponentEnabled<CarKeeper>(citizen) ? EntityManager.GetComponentData<CarKeeper>(citizen).m_Car : Entity.Null;
                bool hasCar = vehicle != Entity.Null && EntityManager.HasComponent<ParkedCar>(vehicle);
                if ((car == "yes" && !hasCar) || (car == "no" && hasCar))
                    continue;

                float cap = priorities.GetMaxCost(priorities.GetPriority(Purpose.Leisure, data));
                PathfindParameters parameters = new PathfindParameters
                {
                    m_MaxSpeed = 277.77777f,
                    m_WalkSpeed = human.m_WalkSpeed,
                    m_Weights = CitizenUtils.GetPathfindWeights(data, EntityManager.GetComponentData<Household>(household),
                                                               EntityManager.GetBuffer<HouseholdCitizen>(household, true).Length),
                    m_Methods = PathMethod.Pedestrian | PathMethod.Taxi | RouteUtils.GetPublicTransportMethods(m_Time.normalizedTime),
                    m_TaxiIgnoredRules = VehicleUtils.GetIgnoredPathfindRulesTaxiDefaults(),
                    m_Authorization1 = home,
                };
                if (hasCar)
                {
                    ParkedCar parked = EntityManager.GetComponentData<ParkedCar>(vehicle);
                    CarData carData = EntityManager.GetComponentData<CarData>(prefabRefs[vehicle].m_Prefab);
                    parameters.m_MaxSpeed.x = carData.m_MaxSpeed;
                    parameters.m_ParkingTarget = parked.m_Lane;
                    parameters.m_ParkingDelta = parked.m_CurvePosition;
                    parameters.m_ParkingSize = VehicleUtils.GetParkingSize(vehicle, ref prefabRefs, ref geometry);
                    parameters.m_Methods |= VehicleUtils.GetPathMethods(carData) | PathMethod.Parking;
                    parameters.m_IgnoredRules = VehicleUtils.GetIgnoredPathfindRules(carData);
                    parameters.m_VehicleTypes = CarTypes.PersonalCar;
                }

                PathProbe probe = new PathProbe { Citizen = citizen, Car = hasCar, Km = km, Cap = cap, Leisure = data.GetLeisureCounter() };
                for (int v = 0; v < s_ProbeVariants.Length; v++)
                {
                    PathfindParameters p = parameters;
                    p.m_MaxCost = v == 0 ? cap : ProbeFreeCost;
                    if (v == 2)
                        p.m_PathfindFlags |= PathfindFlags.IgnoreFlow;
                    SetupQueueTarget origin = new SetupQueueTarget { m_Type = SetupTargetType.CurrentLocation, m_Methods = PathMethod.Pedestrian, m_Entity = home, m_RandomCost = 30f };
                    SetupQueueTarget destination = new SetupQueueTarget { m_Type = SetupTargetType.CurrentLocation, m_Methods = PathMethod.Pedestrian, m_Entity = to, m_RandomCost = 30f };
                    probe.Requests[v] = PathRequest(queue, p, origin, destination);
                    prefabRefs.Update(this);   // a structural change invalidates the lookups
                    geometry.Update(this);
                }
                m_PathProbes.Add(probe);
            }
            return new JObject { ["residents"] = m_PathProbes.Count, ["requests"] = m_PathProbes.Count * s_ProbeVariants.Length, ["baseMaxCost"] = priorities.m_BaseMaxCost };
        }

        /// <summary>Asks the game's pathfinder. The answer comes some frames later in the PathInformation and the PathElement buffer of the returned
        /// entity, which the caller destroys.</summary>
        private Entity PathRequest(NativeQueue<SetupQueueItem> queue, PathfindParameters parameters, SetupQueueTarget origin, SetupQueueTarget destination)
        {
            Entity request = EntityManager.CreateEntity();
            EntityManager.AddComponentData(request, new PathInformation { m_State = PathFlags.Pending });
            EntityManager.AddBuffer<PathElement>(request);
            EntityManager.AddComponent<LivePath>(request);   // the saver leaves these out (SerializerSystem.cs:200-212)
            queue.Enqueue(new SetupQueueItem(request, parameters, origin, destination));
            return request;
        }

        private JObject PathProbeStatus()
        {
            int pending = 0;
            JArray rows = new JArray();
            var found = new List<double>[s_ProbeVariants.Length];
            for (int v = 0; v < found.Length; v++)
                found[v] = new List<double>();
            int overBudget = 0, overOnlyByTraffic = 0;
            var caps = new List<double>();
            foreach (PathProbe p in m_PathProbes)
            {
                JObject row = new JObject { ["citizen"] = $"{p.Citizen.Index}:{p.Citizen.Version}", ["car"] = p.Car, ["km"] = Math.Round(p.Km, 2), ["leisure"] = p.Leisure, ["cap"] = Math.Round(p.Cap) };
                caps.Add(p.Cap);
                var cost = new double[s_ProbeVariants.Length];
                for (int v = 0; v < s_ProbeVariants.Length; v++)
                {
                    PathInformation info = EntityManager.GetComponentData<PathInformation>(p.Requests[v]);
                    if ((info.m_State & PathFlags.Pending) != 0)
                    {
                        pending++;
                        cost[v] = double.NaN;
                        continue;
                    }
                    bool route = info.m_Origin != Entity.Null;   // PathfindResultSystem leaves the origin empty when no route came back
                    cost[v] = route ? info.m_TotalCost : double.PositiveInfinity;
                    if (route)
                        found[v].Add(info.m_TotalCost);
                    row[s_ProbeVariants[v]] = route
                        ? new JObject { ["cost"] = Math.Round(info.m_TotalCost), ["m"] = Math.Round(info.m_Distance), ["s"] = Math.Round(info.m_Duration), ["by"] = info.m_Methods.ToString() }
                        : (JToken)"no route";
                }
                if (cost[1] > p.Cap && !double.IsPositiveInfinity(cost[1]))
                {
                    overBudget++;
                    if (cost[2] <= p.Cap)
                        overOnlyByTraffic++;
                }
                rows.Add(row);
            }
            JObject summary = new JObject { ["residents"] = m_PathProbes.Count, ["medianCap"] = Median(caps), ["overBudget"] = overBudget, ["overOnlyByTraffic"] = overOnlyByTraffic };
            for (int v = 0; v < s_ProbeVariants.Length; v++)
                summary[s_ProbeVariants[v]] = new JObject { ["routes"] = found[v].Count, ["medianCost"] = Median(found[v]) };
            return new JObject { ["pending"] = pending, ["time"] = m_Time.normalizedTime, ["summary"] = summary, ["rows"] = pending == 0 ? rows : null };
        }

        private static double Median(List<double> values) => values.Count == 0 ? 0 : Math.Round(values.OrderBy(x => x).ElementAt(values.Count / 2));

        /// <summary>The first entity's component of a type that the game keeps one of, or whose first will do.</summary>
        private T One<T>(params ComponentType[] also) where T : unmanaged, IComponentData
        {
            using EntityQuery query = EntityManager.CreateEntityQuery(also.Append(ComponentType.ReadOnly<T>()).ToArray());
            using NativeArray<T> all = query.ToComponentDataArray<T>(Allocator.Temp);
            return all.Length > 0 ? all[0] : throw new InvalidOperationException($"no {typeof(T).Name} in this world");
        }
    }
}
