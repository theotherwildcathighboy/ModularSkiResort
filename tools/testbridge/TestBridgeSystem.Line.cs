// Op "line": what a new transit line needs, and taking a line away. The line itself is drawn with the game's route tool by real clicks: `br line
// action=create` runs __line of build-helpers.js, which asks this op before every click. `plan` finds the line's and the stop's prefab, the stops that
// already stand near the wanted points and the spot by the road for the others. `tool` reads the route tool: its state, the stop under the
// cursor, and whether its paths are ready, without which the tool ignores a click (RouteToolSystem.Apply and GetPathfindCompleted, decompile
// 1.7.0f1). `delete` does what the delete button of the transport overview does (TransportationOverviewUISystem.DeleteLine). `plan` and
// `tool` only read. Arguments and reply: ref/ops.md.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Colossal.Entities;
using Colossal.Mathematics;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Prefabs;
using Game.Routes;
using Game.Tools;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private const float LineRoadReachM = 300f;    // a point farther from every road stays where it is, and the game refuses the stop
        private const float LineRoadSideM = 6f;       // the cursor this far beside the middle of the road picks the side

        private JObject LineCommand(JObject args)
        {
            if (m_City.City == Entity.Null)
                throw new InvalidOperationException("no city loaded");
            switch ((string)args["action"])
            {
                case "plan": return LinePlan(args);
                case "tool": return LineTool();
                case "delete": return LineDelete(args);
                case "create": throw new InvalidOperationException("create needs real clicks: use `br.mjs line action=create ...`, or __line of build-helpers.js");
                default: throw new ArgumentException("line: action create (with br.mjs) | delete | plan | tool");
            }
        }

        // ---- Plan ----

        private JObject LinePlan(JObject args)
        {
            if (!Enum.TryParse((string)args["type"], true, out TransportType type) || type == TransportType.None)
                throw new ArgumentException("line: type Bus, Tram, Train, Subway, Ship, Ferry or Airplane");
            float reach = (float?)args["reach"] ?? 40f;
            List<string> wanted = LineStops(args["stops"]);

            Dictionary<Entity, int> used = LineUse();
            Entity linePrefab = LinePrefabOf(used, (string)args["prefab"], ComponentType.ReadOnly<TransportLineData>(),
                e => EntityManager.TryGetComponent(e, out TransportLineData line) && line.m_TransportType == type && line.m_PassengerTransport);
            if (linePrefab == Entity.Null)
                throw new ArgumentException($"line: the game has no passenger line of type {type}");
            Entity stopPrefab = LinePrefabOf(used, (string)args["stop"], ComponentType.ReadOnly<TransportStopData>(),
                e => EntityManager.HasComponent<PlaceableObjectData>(e) && !EntityManager.HasComponent<BuildingData>(e) && !EntityManager.HasComponent<OutsideConnectionData>(e) && LineStopFits(e, type));

            List<Entity> standing = LineStandingStops(type);
            var taken = new HashSet<Entity>();
            var stops = new JArray();
            foreach (string text in wanted)
                stops.Add(LineStopPlan(text, reach, standing, taken));
            return new JObject
            {
                ["type"] = type.ToString(), ["linePrefab"] = m_Prefabs.GetPrefabName(linePrefab), ["locked"] = LineLocked(linePrefab),
                ["stopPrefab"] = stopPrefab == Entity.Null ? null : m_Prefabs.GetPrefabName(stopPrefab), ["stops"] = stops,
                ["lines"] = new JArray(LineEntities().Where(e => EntityManager.GetComponentData<PrefabRef>(e).m_Prefab == linePrefab).Select(EntityId)),
            };
        }

        /// <summary>[[x,z], "12:3", "SkiLodgeGrand"], or the same as text with ";" between the stops.</summary>
        private static List<string> LineStops(JToken stops)
        {
            string Text(JToken stop) => stop is JArray pair ? string.Join(",", pair.Select(v => Convert.ToString(((JValue)v).Value, CultureInfo.InvariantCulture))) : (string)stop;
            List<string> list = stops is JArray all ? all.Select(Text).ToList() : ((string)stops ?? "").Split(';').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
            return list.Count >= 2 ? list : throw new ArgumentException("line: stops needs two or more, in the order of the round: [[x,z],[x,z]], or x,z;x,z;12:3");
        }

        private JObject LineStopPlan(string text, float reach, List<Entity> standing, HashSet<Entity> taken)
        {
            Entity stop = Entity.Null;
            float2 at;
            if (text.Contains(","))
            {
                float[] v = text.Split(',').Select(p => float.Parse(p.Trim(), CultureInfo.InvariantCulture)).ToArray();
                at = v.Length == 2 ? new float2(v[0], v[1]) : throw new ArgumentException($"line: '{text}' is no x,z");
            }
            else
            {
                Entity e = PlaceNamed(text);
                if (!PlaceOf(e, out float3 place))
                    throw new ArgumentException($"line: {MarketName(e)} has no place on the map");
                at = place.xz;
                if (standing.Contains(e))
                    stop = e;
                else if (EntityManager.HasComponent<Building>(e) && LineRoad(at, out float2 street))
                    at = street;   // a building's middle is far from any stop: measure from its street
            }
            if (stop == Entity.Null)
            {
                float best = reach;
                foreach (Entity e in standing)
                {
                    float m = taken.Contains(e) || !PlaceOf(e, out float3 p) ? float.PositiveInfinity : math.distance(p.xz, at);
                    if (m <= best)
                    {
                        best = m;
                        stop = e;
                    }
                }
            }
            if (stop == Entity.Null)
            {
                float2 spot = LineRoad(at, out float2 side) ? side : at;
                return new JObject { ["wanted"] = text, ["x"] = Math.Round(spot.x, 1), ["z"] = Math.Round(spot.y, 1), ["entity"] = null };
            }
            taken.Add(stop);
            PlaceOf(stop, out float3 found);
            return new JObject
            {
                ["wanted"] = text, ["x"] = Math.Round(found.x, 1), ["z"] = Math.Round(found.z, 1), ["entity"] = EntityId(stop), ["m"] = Math.Round(math.distance(found.xz, at)),
                ["lines"] = new JArray(LineOnStop(stop).Select(TransitName)),
            };
        }

        /// <summary>The spot for the cursor beside the nearest road, on the side of the point. A point closer to the road's middle stays.</summary>
        private bool LineRoad(float2 point, out float2 spot)
        {
            spot = point;
            using EntityQuery query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Game.Net.Road>(), ComponentType.ReadOnly<Game.Net.Edge>(), ComponentType.ReadOnly<Game.Net.Curve>(),
                ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            using NativeArray<Game.Net.Curve> roads = query.ToComponentDataArray<Game.Net.Curve>(Allocator.Temp);
            float best = LineRoadReachM;
            float2 middle = default;
            foreach (Game.Net.Curve road in roads)
            {
                Bezier4x2 line = road.m_Bezier.xz;
                if (math.distance(line.a, point) - road.m_Length > best)
                    continue;
                float m = MathUtils.Distance(line, point, out float t);
                if (m < best)
                {
                    best = m;
                    middle = MathUtils.Position(line, t);
                }
            }
            if (best >= LineRoadReachM)
                return false;
            if (best > LineRoadSideM)
                spot = middle + (point - middle) / best * LineRoadSideM;
            return true;
        }

        /// <summary>The named prefab, else the one with the most uses in the city, then one of the build menu, unlocked first. Null = none fits.</summary>
        private Entity LinePrefabOf(Dictionary<Entity, int> used, string name, ComponentType data, Func<Entity, bool> fits)
        {
            if (name != null)
            {
                Entity e = FindPrefabEntity(name);
                return fits(e) ? e : throw new ArgumentException($"line: {name} does not fit this type of line");
            }
            using EntityQuery query = EntityManager.CreateEntityQuery(data, ComponentType.ReadOnly<PrefabData>());
            using NativeArray<Entity> prefabs = query.ToEntityArray(Allocator.Temp);
            return prefabs.ToArray().Where(fits).OrderByDescending(e => used.TryGetValue(e, out int n) ? n : 0).ThenByDescending(e => EntityManager.HasComponent<UIObjectData>(e))
                .ThenBy(LineLocked).ThenBy(e => m_Prefabs.GetPrefabName(e), StringComparer.Ordinal).FirstOrDefault();
        }

        private bool LineLocked(Entity prefab) => EntityManager.HasComponent<Locked>(prefab) && EntityManager.IsComponentEnabled<Locked>(prefab);

        private bool LineStopFits(Entity prefab, TransportType type)
            => EntityManager.TryGetComponent(prefab, out TransportStopData stop) && stop.m_TransportType == type && stop.m_PassengerTransport;

        /// <summary>How often each line and stop prefab is used in the city.</summary>
        private Dictionary<Entity, int> LineUse()
        {
            return LineEntities().Concat(LineStopEntities()).GroupBy(e => EntityManager.GetComponentData<PrefabRef>(e).m_Prefab).ToDictionary(g => g.Key, g => g.Count());
        }

        private Entity[] LineEntities()
        {
            using EntityQuery query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Route>(), ComponentType.ReadOnly<TransportLine>(), ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            using NativeArray<Entity> lines = query.ToEntityArray(Allocator.Temp);
            return lines.ToArray();
        }

        private Entity[] LineStopEntities()
        {
            using EntityQuery query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Game.Routes.TransportStop>(), ComponentType.ReadOnly<ConnectedRoute>(), ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            using NativeArray<Entity> stops = query.ToEntityArray(Allocator.Temp);
            return stops.ToArray();
        }

        private List<Entity> LineStandingStops(TransportType type)
            => LineStopEntities().Where(e => !EntityManager.HasComponent<Game.Objects.OutsideConnection>(e) && LineStopFits(EntityManager.GetComponentData<PrefabRef>(e).m_Prefab, type)).ToList();

        /// <summary>The lines that serve a stop.</summary>
        private List<Entity> LineOnStop(Entity stop)
        {
            var lines = new List<Entity>();
            if (!EntityManager.TryGetBuffer(stop, true, out DynamicBuffer<ConnectedRoute> routes))
                return lines;
            for (int i = 0; i < routes.Length; i++)
            {
                if (EntityManager.TryGetComponent(routes[i].m_Waypoint, out Owner owner) && !EntityManager.HasComponent<Temp>(owner.m_Owner) && !EntityManager.HasComponent<Deleted>(owner.m_Owner) && !lines.Contains(owner.m_Owner))
                    lines.Add(owner.m_Owner);
            }
            return lines;
        }

        // ---- The route tool ----

        private JObject LineTool()
        {
            RouteToolSystem tool = World.GetOrCreateSystemManaged<RouteToolSystem>();
            NativeList<ControlPoint> points = tool.GetControlPoints(out JobHandle dependencies);
            dependencies.Complete();
            var o = new JObject { ["active"] = m_Tools.activeTool == tool, ["state"] = tool.state.ToString(), ["tooltip"] = tool.tooltip.ToString(), ["canApply"] = ToolCanApply(), ["pathReady"] = LinePathReady(), ["points"] = points.Length, ["last"] = null };
            if (points.Length > 0)
            {
                ControlPoint last = points[points.Length - 1];
                Entity stop = last.m_OriginalEntity;
                // Over a line that is there already: its waypoint stands for the stop
                if (EntityManager.TryGetBuffer(stop, true, out DynamicBuffer<RouteWaypoint> waypoints))
                {
                    int i = last.m_ElementIndex.x;
                    stop = i >= 0 && i < waypoints.Length && EntityManager.TryGetComponent(waypoints[i].m_Waypoint, out Connected connected) ? connected.m_Connected : Entity.Null;
                }
                bool isStop = EntityManager.HasBuffer<ConnectedRoute>(stop);
                o["last"] = new JObject { ["x"] = Math.Round(last.m_Position.x, 1), ["z"] = Math.Round(last.m_Position.z, 1), ["stop"] = isStop ? EntityId(stop) : null };
            }
            return o;
        }

        /// <summary>RouteToolSystem.GetPathfindCompleted: every way of the preview was searched for the points where it is now. False without a preview.</summary>
        private bool LinePathReady()
        {
            using EntityQuery query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Route>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<RouteWaypoint>(), ComponentType.ReadOnly<RouteSegment>());
            using NativeArray<Entity> previews = query.ToEntityArray(Allocator.Temp);
            foreach (Entity preview in previews)
            {
                DynamicBuffer<RouteWaypoint> waypoints = EntityManager.GetBuffer<RouteWaypoint>(preview, true);
                DynamicBuffer<RouteSegment> segments = EntityManager.GetBuffer<RouteSegment>(preview, true);
                for (int i = 0; i < segments.Length && i < waypoints.Length; i++)
                {
                    if (!EntityManager.TryGetComponent(segments[i].m_Segment, out PathTargets ready))
                        continue;
                    if (EntityManager.TryGetComponent(waypoints[i].m_Waypoint, out Position start) && math.distancesq(ready.m_ReadyStartPosition, start.m_Position) >= 1f)
                        return false;
                    if (EntityManager.TryGetComponent(waypoints[(i + 1) % waypoints.Length].m_Waypoint, out Position end) && math.distancesq(ready.m_ReadyEndPosition, end.m_Position) >= 1f)
                        return false;
                }
            }
            return previews.Length > 0;
        }

        // ---- Delete ----

        /// <summary>{line, stops}: stops = true takes the line's own street stops too, those that no other line serves and no building holds.</summary>
        private JObject LineDelete(JObject args)
        {
            string name = (string)args["line"];
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("line delete: line (\"Bus 3\", its name or its entity)");
            Entity line = TransitFind(TransitLines(TransitVehiclePolicy()), name).Entity;
            string called = TransitName(line);
            var gone = new List<Entity>();
            int kept = 0;
            foreach (RouteWaypoint waypoint in EntityManager.GetBuffer<RouteWaypoint>(line, true))
            {
                if (!EntityManager.TryGetComponent(waypoint.m_Waypoint, out Connected connected) || !EntityManager.HasComponent<Game.Routes.TransportStop>(connected.m_Connected) || gone.Contains(connected.m_Connected))
                    continue;
                bool own = LineOnStop(connected.m_Connected).All(l => l == line) && !EntityManager.HasComponent<Building>(MarketTop(connected.m_Connected));
                if (own && (bool?)args["stops"] == true)
                    gone.Add(connected.m_Connected);
                else
                    kept++;
            }
            EntityCommandBuffer commands = World.GetOrCreateSystemManaged<EndFrameBarrier>().CreateCommandBuffer();
            commands.AddComponent(line, default(Deleted));
            foreach (Entity stop in gone)
                commands.AddComponent(stop, default(Deleted));
            return new JObject
            {
                ["text"] = $"{called} deleted, {gone.Count} stops with it, {kept} stops stay", ["line"] = called, ["entity"] = EntityId(line),
                ["stopsDeleted"] = new JArray(gone.Select(EntityId)), ["stopsKept"] = kept,
            };
        }
    }
}
