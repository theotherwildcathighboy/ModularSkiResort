// Op "why" for buildings and lines: `building=` names what is missing (road, power, water, staff, a depot's vehicles), `line=` why no vehicle
// comes. The rules (decompile 1.7.0f1): a road within 8.4 m of the front (RoadConnectionSystem.cs:516), power and water over the building's
// own pipe or its road (DispatchElectricitySystem.cs:67-130, DispatchWaterSystem.cs), a depot's free vehicles (TransportDepotAISystem.cs:
// 240-353), a line's request and its growing wait (SimulationUtils.cs:170-188). Trains need lanes that join: the pathfinder joins two lanes
// when they share a PathNode, so the groups here are built from the same nodes. Read only. Arguments and reply: ref/ops.md.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Notifications;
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
        private const float WhyRoadReachM = 8.4f;         // RoadConnectionSystem.cs:516
        private const float WhyRoadSearchM = 500f;
        private const float WhyRequestRoundS = 128f / 60f;   // TransportVehicleDispatchSystem: every 16 frames one of 8 groups

        // ---- One building ----

        private JObject WhyBuilding(string text)
        {
            Entity e = WhyBuildingAt(text);
            var problems = new List<string>();
            PlaceOf(e, out float3 at);
            var o = new JObject { ["text"] = null, ["building"] = NameAndId(e), ["x"] = Math.Round(at.x), ["z"] = Math.Round(at.z), ["time"] = TimeState()["dateTime"], ["problems"] = null };
            WhyState(e, problems);
            BuildingData data = EntityManager.TryGetComponent(EntityManager.GetComponentData<PrefabRef>(e).m_Prefab, out BuildingData found) ? found : default;
            o["road"] = WhyRoad(e, data, problems);
            o["power"] = WhyPower(e, data, problems);
            o["water"] = WhyWater(e, problems);
            o["efficiency"] = WhyEfficiency(e, problems, out JObject factors);
            o["factors"] = factors;
            o["depot"] = WhyDepot(e, problems);
            string[] icons = WhyIcons(e);
            o["icons"] = new JArray(icons);
            o["problems"] = new JArray(problems);
            o["text"] = $"{o["building"]} at {at.x:0},{at.z:0}: " + (problems.Count == 0 ? "nothing wrong found" : string.Join("; ", problems)) +
                (icons.Length > 0 ? $". Icons: {string.Join(", ", icons)}" : "");
            return o;
        }

        /// <summary>"x,z" = the building whose middle is nearest, else an id or a prefab name. A part of a building or a renter gives its building.</summary>
        private Entity WhyBuildingAt(string text)
        {
            string[] parts = text.Split(',');
            Entity e = Entity.Null;
            if (parts.Length == 2)
            {
                var at = new float2(float.Parse(parts[0].Trim(), CultureInfo.InvariantCulture), float.Parse(parts[1].Trim(), CultureInfo.InvariantCulture));
                using EntityQuery query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Game.Objects.Transform>(), ComponentType.ReadOnly<PrefabRef>(),
                    ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
                using NativeArray<Entity> all = query.ToEntityArray(Allocator.Temp);
                e = all.ToArray().OrderBy(b => math.distancesq(PositionXz(b), at)).FirstOrDefault();
            }
            else
            {
                e = PlaceBuilding(PlaceNamed(text));
                while (!EntityManager.HasComponent<Building>(e) && EntityManager.TryGetComponent(e, out Owner owner) && owner.m_Owner != Entity.Null)
                    e = owner.m_Owner;
            }
            return EntityManager.HasComponent<Building>(e) ? e : throw new ArgumentException($"why: '{text}' is no building");
        }

        private void WhyState(Entity e, List<string> problems)
        {
            if (EntityManager.HasComponent<Destroyed>(e))
                problems.Add("destroyed");
            if (EntityManager.HasComponent<Abandoned>(e))
                problems.Add("abandoned");
            if (EntityManager.HasComponent<Condemned>(e))
                problems.Add("condemned: its zone is gone");
            if (EntityManager.HasComponent<Game.Events.OnFire>(e))
                problems.Add("on fire");
            if (EntityManager.TryGetComponent(e, out Game.Objects.UnderConstruction work))
                problems.Add($"under construction ({work.m_Progress} %)");
            if (BuildingUtils.CheckOption(EntityManager.GetComponentData<Building>(e), BuildingOption.Inactive))
                problems.Add("switched off");
        }

        private JObject WhyRoad(Entity e, BuildingData data, List<string> problems)
        {
            Entity edge = EntityManager.GetComponentData<Building>(e).m_RoadEdge;
            if (edge != Entity.Null)
                return new JObject { ["edge"] = NameAndId(edge) };
            if ((data.m_Flags & Game.Prefabs.BuildingFlags.NoRoadConnection) != 0)
                return new JObject { ["edge"] = null, ["needed"] = false };
            Game.Objects.Transform transform = EntityManager.GetComponentData<Game.Objects.Transform>(e);
            const Game.Prefabs.BuildingFlags on = Game.Prefabs.BuildingFlags.CanBeOnRoad | Game.Prefabs.BuildingFlags.CanBeOnRoadArea;
            bool onRoad = (data.m_Flags & on) != 0 && (data.m_Flags & Game.Prefabs.BuildingFlags.CanBeRoadSide) == 0;
            float3 front = onRoad ? transform.m_Position : BuildingUtils.CalculateFrontPosition(transform, data.m_LotSize.y);
            var o = new JObject
            {
                ["edge"] = null, ["needed"] = (data.m_Flags & Game.Prefabs.BuildingFlags.RequireRoad) != 0, ["front"] = new JArray(Math.Round(front.x, 1), Math.Round(front.z, 1)),
            };
            string words = $"no road: one must lie within {WhyRoadReachM:0.0} m of its front at {front.x:0},{front.z:0}; ";
            if (RoadNear(front.xz, WhyRoadSearchM, true, out Entity road, out float m, out _))
            {
                float side = math.max(0f, m - RoadHalfWidth(road));
                o["nearest"] = NameAndId(road);
                o["nearestM"] = Math.Round(side, 1);
                words += $"the nearest is {NameAndId(road)}, {side:0.0} m away";
            }
            else
            {
                words += $"there is none within {WhyRoadSearchM:0} m";
            }
            problems.Add(words);
            return o;
        }

        private float RoadHalfWidth(Entity edge)
            => EntityManager.TryGetComponent(EntityManager.GetComponentData<PrefabRef>(edge).m_Prefab, out NetGeometryData shape) ? shape.m_DefaultWidth / 2f : 0f;

        /// <summary>The road whose middle is nearest, with the distance to it and the place on its curve. joins: only roads that a building can join.</summary>
        private bool RoadNear(float2 point, float reach, bool joins, out Entity road, out float meters, out float t)
        {
            road = Entity.Null;
            meters = reach;
            t = 0f;
            using EntityQuery query = EntityManager.CreateEntityQuery(joins ? ComponentType.ReadOnly<ConnectedBuilding>() : ComponentType.ReadOnly<Road>(), ComponentType.ReadOnly<Game.Net.Edge>(),
                ComponentType.ReadOnly<Curve>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            using NativeArray<Entity> edges = query.ToEntityArray(Allocator.Temp);
            using NativeArray<Curve> curves = query.ToComponentDataArray<Curve>(Allocator.Temp);
            for (int i = 0; i < edges.Length; i++)
            {
                Bezier4x2 line = curves[i].m_Bezier.xz;
                if (math.distance(line.a, point) - curves[i].m_Length > meters)
                    continue;
                float m = MathUtils.Distance(line, point, out float on);
                if (m >= meters)
                    continue;
                meters = m;
                road = edges[i];
                t = on;
            }
            return road != Entity.Null;
        }

        private JObject WhyPower(Entity e, BuildingData data, List<string> problems)
        {
            if (!EntityManager.TryGetComponent(e, out ElectricityConsumer use))
                return null;
            var o = new JObject { ["wanted"] = use.m_WantedConsumption, ["got"] = use.m_FulfilledConsumption };
            BufferLookup<ConnectedFlowEdge> links = GetBufferLookup<ConnectedFlowEdge>(true);
            ComponentLookup<ElectricityFlowEdge> flows = GetComponentLookup<ElectricityFlowEdge>(true);
            Entity road = EntityManager.GetComponentData<Building>(e).m_RoadEdge;
            ElectricityFlowEdge flow = default;
            bool own = EntityManager.TryGetComponent(e, out ElectricityBuildingConnection pipe) && pipe.m_ConsumerEdge != Entity.Null;
            bool linked = own ? flows.TryGetComponent(pipe.m_ConsumerEdge, out flow)
                : EntityManager.TryGetComponent(road, out ElectricityNodeConnection node) &&
                  ElectricityGraphUtils.TryGetFlowEdge(node.m_ElectricityNode, World.GetOrCreateSystemManaged<ElectricityFlowSystem>().sinkNode, ref links, ref flows, out flow);
            o["over"] = !linked ? null : own ? "its own cable" : "the road";
            if (use.m_WantedConsumption <= 0 ? use.electricityConnected : use.m_FulfilledConsumption >= use.m_WantedConsumption)
                return o;
            if (!linked && road == Entity.Null)
            {
                problems.Add("no power: it comes over the road, and the building has none");
                return o;
            }
            ElectricityStatisticsSystem city = World.GetOrCreateSystemManaged<ElectricityStatisticsSystem>();
            string cause = !linked ? "no cable reaches it" : flow.isDisconnected ? "its cable or road has no way to a power plant"
                : flow.isBeyondBottleneck ? "a cable or transformer on the way is full"
                : city.fulfilledConsumption < city.consumption ? $"the city makes {city.production} and wants {city.consumption}" : "no cause found";
            problems.Add($"{(use.m_FulfilledConsumption > 0 ? "too little" : "no")} power ({use.m_FulfilledConsumption} of {use.m_WantedConsumption}): {cause}" +
                ((data.m_Flags & Game.Prefabs.BuildingFlags.OptionalElectricity) != 0 ? " (it runs without)" : ""));
            return o;
        }

        private JObject WhyWater(Entity e, List<string> problems)
        {
            if (!EntityManager.TryGetComponent(e, out WaterConsumer use))
                return null;
            var o = new JObject { ["wanted"] = use.m_WantedConsumption, ["fresh"] = use.m_FulfilledFresh, ["sewage"] = use.m_FulfilledSewage, ["pollution"] = Math.Round(use.m_Pollution, 3) };
            BufferLookup<ConnectedFlowEdge> links = GetBufferLookup<ConnectedFlowEdge>(true);
            ComponentLookup<WaterPipeEdge> flows = GetComponentLookup<WaterPipeEdge>(true);
            Entity road = EntityManager.GetComponentData<Building>(e).m_RoadEdge;
            WaterPipeEdge flow = default;
            bool own = EntityManager.TryGetComponent(e, out WaterPipeBuildingConnection pipe) && pipe.m_ConsumerEdge != Entity.Null;
            bool linked = own ? flows.TryGetComponent(pipe.m_ConsumerEdge, out flow)
                : EntityManager.TryGetComponent(road, out WaterPipeNodeConnection node) &&
                  WaterPipeGraphUtils.TryGetFlowEdge(node.m_WaterPipeNode, World.GetOrCreateSystemManaged<WaterPipeFlowSystem>().sinkNode, ref links, ref flows, out flow);
            o["over"] = !linked ? null : own ? "its own pipe" : "the road";
            bool freshOk = use.m_WantedConsumption <= 0 ? use.waterConnected : use.m_FulfilledFresh >= use.m_WantedConsumption;
            bool sewageOk = use.m_WantedConsumption <= 0 ? use.sewageConnected : use.m_FulfilledSewage >= use.m_WantedConsumption;
            if (freshOk && sewageOk)
                return o;
            if (!linked && road == Entity.Null)
            {
                problems.Add("no water and no sewer: they come over the road, and the building has none");
                return o;
            }
            WaterStatisticsSystem city = World.GetOrCreateSystemManaged<WaterStatisticsSystem>();
            string Cause(WaterPipeEdgeFlags cut, WaterPipeEdgeFlags full, string end, int makes, int wants) => !linked ? "no pipe reaches it"
                : (flow.m_Flags & cut) != 0 ? $"its pipe has no way to {end}"
                : makes < wants ? $"the city can do {makes} and wants {wants}"
                : (flow.m_Flags & full) != 0 ? "a pipe on the way is full" : "no cause found";
            if (!freshOk)
                problems.Add($"{(use.m_FulfilledFresh > 0 ? "too little" : "no")} water ({use.m_FulfilledFresh} of {use.m_WantedConsumption}): " +
                    Cause(WaterPipeEdgeFlags.WaterDisconnected, WaterPipeEdgeFlags.WaterShortage, "a water source", city.freshCapacity, city.freshConsumption));
            if (!sewageOk)
                problems.Add($"{(use.m_FulfilledSewage > 0 ? "too little" : "no")} sewer ({use.m_FulfilledSewage} of {use.m_WantedConsumption}): " +
                    Cause(WaterPipeEdgeFlags.SewageDisconnected, WaterPipeEdgeFlags.SewageBackup, "an outlet", city.sewageCapacity, city.sewageConsumption));
            return o;
        }

        /// <summary>Percent, or null for a building without one. factors: every factor that is not 100 %.</summary>
        private JToken WhyEfficiency(Entity e, List<string> problems, out JObject factors)
        {
            factors = new JObject();
            if (!EntityManager.TryGetBuffer(e, true, out DynamicBuffer<Efficiency> all))
                return null;
            var low = new List<string>();
            foreach (Efficiency factor in all)
            {
                int percent = (int)math.round(factor.m_Efficiency * 100f);
                if (percent == 100)
                    continue;
                factors[factor.m_Factor.ToString()] = percent;
                if (percent < 100)
                    low.Add($"{factor.m_Factor} {percent} %");
            }
            BufferLookup<Efficiency> lookup = GetBufferLookup<Efficiency>(true);
            int total = (int)math.round(BuildingUtils.GetEfficiency(e, ref lookup) * 100f);
            if (total <= 0)
                problems.Add($"out of service: {string.Join(", ", low)}");
            else if (total < 70)
                problems.Add($"works at {total} %: {string.Join(", ", low)}");
            return total;
        }

        private string[] WhyIcons(Entity e) => !EntityManager.TryGetBuffer(e, true, out DynamicBuffer<IconElement> icons) ? new string[0]
            : icons.AsNativeArray().ToArray().Where(i => EntityManager.HasComponent<PrefabRef>(i.m_Icon)).Select(i => PrefabNameOf(i.m_Icon)).ToArray();

        // ---- A depot ----

        private JObject WhyDepot(Entity e, List<string> problems)
        {
            if (!EntityManager.HasComponent<Game.Buildings.TransportDepot>(e) || !EntityManager.TryGetComponent(EntityManager.GetComponentData<PrefabRef>(e).m_Prefab, out TransportDepotData data))
                return null;
            UpgradeUtils.TryCombineData(EntityManager, e, ref data);
            var one = new TransitDepots();
            TransitDepot(e, data, one);
            JObject o = (JObject)one.Rows[0];
            o["type"] = data.m_TransportType.ToString();
            if (one.Usable == 0)
                problems.Add("sends no vehicle: it is out of service");
            else if (one.Free == 0)
                problems.Add($"no free vehicle: {one.Out} of {one.Usable} are out, {one.InMaintenance} in maintenance");
            else if (one.Free < one.Usable - one.Out - one.InMaintenance)
                problems.Add($"{one.Free} free vehicles: the count follows within some seconds");
            List<TransitLine> lines = TransitLines(TransitVehiclePolicy()).Where(l => l.Type == data.m_TransportType && l.Runs != "off").ToList();
            if (lines.Count == 0 && data.m_TransportType != TransportType.None && data.m_TransportType != TransportType.Taxi)
            {
                problems.Add($"no {data.m_TransportType} line asks for a vehicle");
                return o;
            }
            TrackTypes track = WhyTrackType(data.m_TransportType);
            if (track == TrackTypes.None)
                return o;
            WhyTracks tracks = WhyTracksOf(track);
            var rows = new JArray();
            foreach (TransitLine line in lines)
            {
                JObject row = WhyLink(tracks, line, e);
                rows.Add(row);
                if ((string)row["link"] != "yes")
                    problems.Add($"{line.Name}: {row["words"]}");
            }
            o["lines"] = rows;
            return o;
        }

        // ---- Tracks: which lanes join ----

        private static TrackTypes WhyTrackType(TransportType type) => type == TransportType.Train ? TrackTypes.Train : type == TransportType.Tram ? TrackTypes.Tram
            : type == TransportType.Subway ? TrackTypes.Subway : TrackTypes.None;

        /// <summary>Every lane of one kind of track: the nodes at its ends, whether it runs both ways, and the lanes that begin at a node.</summary>
        private sealed class WhyTracks
        {
            public readonly Dictionary<Entity, (PathNode Start, PathNode End, bool Both)> Lanes = new Dictionary<Entity, (PathNode, PathNode, bool)>();
            public readonly Dictionary<PathNode, List<Entity>> At = new Dictionary<PathNode, List<Entity>>();

            /// <summary>The lanes from which a train gets to one of these, or with anyWay all that hang together with them.</summary>
            public HashSet<Entity> Behind(IEnumerable<Entity> to, bool anyWay)
            {
                var found = new HashSet<Entity>(to.Where(Lanes.ContainsKey));
                var open = new Queue<Entity>(found);
                while (open.Count > 0)
                {
                    Entity lane = open.Dequeue();
                    (PathNode start, PathNode end, bool both) = Lanes[lane];
                    foreach (Entity next in At[start])
                    {
                        if ((anyWay || Lanes[next].Both || Lanes[next].End.Equals(start)) && found.Add(next))
                            open.Enqueue(next);
                    }
                    if (!anyWay && !both)
                        continue;
                    foreach (Entity next in At[end])
                    {
                        if ((anyWay || Lanes[next].Both || Lanes[next].End.Equals(end)) && found.Add(next))
                            open.Enqueue(next);
                    }
                }
                return found;
            }
        }

        private WhyTracks WhyTracksOf(TrackTypes type)
        {
            var tracks = new WhyTracks();
            using EntityQuery query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Game.Net.TrackLane>(), ComponentType.ReadOnly<Lane>(), ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            using NativeArray<Entity> entities = query.ToEntityArray(Allocator.Temp);
            using NativeArray<Lane> lanes = query.ToComponentDataArray<Lane>(Allocator.Temp);
            using NativeArray<Game.Net.TrackLane> kinds = query.ToComponentDataArray<Game.Net.TrackLane>(Allocator.Temp);
            using NativeArray<PrefabRef> prefabs = query.ToComponentDataArray<PrefabRef>(Allocator.Temp);
            for (int i = 0; i < entities.Length; i++)
            {
                if (!EntityManager.TryGetComponent(prefabs[i].m_Prefab, out TrackLaneData data) || (data.m_TrackTypes & type) == 0)
                    continue;
                PathNode start = lanes[i].m_StartNode.StripCurvePos(), end = lanes[i].m_EndNode.StripCurvePos();
                tracks.Lanes[entities[i]] = (start, end, (kinds[i].m_Flags & TrackLaneFlags.Twoway) != 0);
                foreach (PathNode node in new[] { start, end })
                {
                    if (!tracks.At.TryGetValue(node, out List<Entity> at))
                        tracks.At[node] = at = new List<Entity>();
                    at.Add(entities[i]);
                }
            }
            return tracks;
        }

        /// <summary>Whether a train of this depot gets to a stop of the line. link: yes, one way, no, unknown.</summary>
        private JObject WhyLink(WhyTracks tracks, TransitLine line, Entity depot)
        {
            var stops = new HashSet<Entity>();
            int without = 0;
            foreach (RouteWaypoint point in EntityManager.GetBuffer<RouteWaypoint>(line.Entity, true))
            {
                if (!EntityManager.HasComponent<Connected>(point.m_Waypoint) || !EntityManager.TryGetComponent(point.m_Waypoint, out RouteLane lane))
                    continue;
                bool on = tracks.Lanes.ContainsKey(lane.m_StartLane) || tracks.Lanes.ContainsKey(lane.m_EndLane);
                without += on ? 0 : 1;
                stops.Add(lane.m_StartLane);
                stops.Add(lane.m_EndLane);
            }
            var row = new JObject { ["line"] = line.Name, ["depot"] = NameAndId(depot), ["stopsWithoutTrack"] = without };
            List<Entity> parked = WhyParkedTrains(depot);
            HashSet<Entity> from = WhyDepotLanes(tracks, depot, parked);
            HashSet<Entity> way = tracks.Behind(stops, false), group = tracks.Behind(stops, true);
            int Linked(HashSet<Entity> lanes) => parked.Count(t => EntityManager.TryGetComponent(t, out ParkedTrain p) && (lanes.Contains(p.m_FrontLane) || lanes.Contains(p.m_RearLane)));
            row["parked"] = parked.Count;
            row["parkedLinked"] = Linked(way);
            row["groupLanes"] = group.Count;
            string link = from.Count == 0 ? "unknown" : from.Any(way.Contains) ? "yes" : from.Any(group.Contains) ? "one way" : "no";
            string words = link == "no" ? "the depot's track does not join the line's track: no train can leave for it"
                : link == "one way" ? "the depot's track joins the line's track only against its direction: a link or a switch is missing"
                : link == "unknown" ? "no track found at the depot"
                : (int)row["parkedLinked"] < parked.Count ? $"{parked.Count - (int)row["parkedLinked"]} of {parked.Count} parked trains stand on track that does not lead to the line" : "linked";
            row["link"] = link;
            row["words"] = words + (without > 0 ? $"; {without} stops have no track" : "");
            return row;
        }

        private List<Entity> WhyParkedTrains(Entity depot)
        {
            var parked = new List<Entity>();
            if (EntityManager.TryGetBuffer(depot, true, out DynamicBuffer<OwnedVehicle> vehicles))
            {
                foreach (OwnedVehicle vehicle in vehicles)
                {
                    if (EntityManager.HasComponent<ParkedTrain>(vehicle.m_Vehicle))
                        parked.Add(vehicle.m_Vehicle);
                }
            }
            return parked;
        }

        /// <summary>The track lanes a train of this depot starts from: the lanes of the building, of its own track, of its parking places and under its parked trains.</summary>
        private HashSet<Entity> WhyDepotLanes(WhyTracks tracks, Entity depot, List<Entity> parked)
        {
            var found = new HashSet<Entity>();
            void Add(Entity lane)
            {
                if (tracks.Lanes.ContainsKey(lane))
                    found.Add(lane);
            }
            void AddLanesOf(Entity owner)
            {
                if (EntityManager.TryGetBuffer(owner, true, out DynamicBuffer<Game.Net.SubLane> lanes))
                {
                    foreach (Game.Net.SubLane lane in lanes)
                        Add(lane.m_SubLane);
                }
            }
            AddLanesOf(depot);
            if (EntityManager.TryGetBuffer(depot, true, out DynamicBuffer<Game.Net.SubNet> nets))
            {
                foreach (Game.Net.SubNet net in nets)
                    AddLanesOf(net.m_SubNet);
            }
            if (EntityManager.TryGetBuffer(depot, true, out DynamicBuffer<SpawnLocationElement> places))
            {
                foreach (SpawnLocationElement place in places)
                {
                    if (!EntityManager.TryGetComponent(place.m_SpawnLocation, out Game.Objects.SpawnLocation spot))
                        continue;
                    Add(spot.m_ConnectedLane1);
                    Add(spot.m_ConnectedLane2);
                }
            }
            foreach (Entity train in parked)
            {
                ParkedTrain stand = EntityManager.GetComponentData<ParkedTrain>(train);
                Add(stand.m_FrontLane);
                Add(stand.m_RearLane);
            }
            return found;
        }

        // ---- One line ----

        private JObject WhyLine(string name)
        {
            List<TransitLine> all = TransitLines(TransitVehiclePolicy());
            TransitLine line = TransitFind(all, name);
            var problems = new List<string>();
            var o = new JObject
            {
                ["text"] = null, ["line"] = line.Name, ["entity"] = EntityId(line.Entity), ["type"] = line.Type.ToString(), ["time"] = TimeState()["dateTime"], ["problems"] = null,
                ["target"] = line.Target, ["active"] = line.Active,
            };
            if (line.Runs == "off")
                problems.Add("the line is switched off");
            else if (line.Runs != "always")
                problems.Add($"the line runs by {line.Runs} only");
            int broken = 0;
            foreach (RouteSegment segment in EntityManager.GetBuffer<RouteSegment>(line.Entity, true))
            {
                if (!EntityManager.TryGetBuffer(segment.m_Segment, true, out DynamicBuffer<PathElement> path) || path.Length == 0)
                    broken++;
            }
            if (broken > 0)
                problems.Add($"{broken} of the ways between its stops have no path");
            o["request"] = WhyRequest(line, problems);
            TransitDepotsByType().TryGetValue(line.Type, out TransitDepots pool);
            o["depots"] = pool == null ? new JArray() : pool.Rows;
            if (pool == null)
                problems.Add($"no depot with {line.Type} vehicles");
            else if (line.Active < line.Target && pool.Free == 0)
                problems.Add($"no free vehicle in {pool.Count} depots: {pool.Out} out, {pool.InMaintenance} in maintenance, {pool.Usable} of {pool.Owned} usable");
            o["overload"] = TransitOverload(line, problems);
            TrackTypes track = WhyTrackType(line.Type);
            if (track != TrackTypes.None && pool != null)
            {
                WhyTracks tracks = WhyTracksOf(track);
                List<JObject> links = pool.Rows.Where(r => r["outsideConnection"] == null).Select(r => WhyLink(tracks, line, ParseEntity((string)r["entity"]))).ToList();
                o["links"] = new JArray(links);
                problems.AddRange(links.Where(l => (string)l["words"] != "linked").Select(l => $"{l["depot"]}: {l["words"]}"));
            }
            o["problems"] = new JArray(problems);
            o["text"] = $"{line.Name}: {line.Active} of {line.Target} vehicles. " + (problems.Count == 0 ? "Nothing wrong found" : string.Join("; ", problems));
            return o;
        }

        /// <summary>The line's open call for a vehicle: how often it failed, and when it asks again (2 to the power of the fails, less one round, at most 255).</summary>
        private JObject WhyRequest(TransitLine line, List<string> problems)
        {
            Entity request = EntityManager.GetComponentData<TransportLine>(line.Entity).m_VehicleRequest;
            if (request == Entity.Null || !EntityManager.TryGetComponent(request, out ServiceRequest state))
                return null;
            double next = state.m_Cooldown * WhyRequestRoundS * TransitClockMinutesPerSecond;
            var o = new JObject { ["entity"] = EntityId(request), ["fails"] = state.m_FailCount, ["roundsLeft"] = state.m_Cooldown, ["nextTryClockMin"] = Math.Round(next) };
            if (EntityManager.TryGetComponent(request, out Dispatched sent) && sent.m_Handler != Entity.Null)
            {
                o["sentTo"] = NameAndId(sent.m_Handler);
                return o;
            }
            if (state.m_FailCount > 0)
                problems.Add($"its call for a vehicle failed {state.m_FailCount} times (no depot or vehicle with a way to it); the next try comes in {next:0} min on the clock");
            return o;
        }
    }
}
