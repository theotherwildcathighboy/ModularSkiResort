// Op "transit": public transport as a test needs it. The lines with their target, their real vehicles and the people who wait, and the
// depots that feed them. Every line of a type draws on the same depots, so with empty depots a raised line gets its vehicles from the
// others. `read` writes nothing. `set` changes a line's vehicles through the policy of the line panel's slider, a saved value of the city.
// The target, the least and the most follow VehicleCountSection.CalculateVehicleCountJob, the depot numbers TransportDepotAISystem.Tick
// (decompile 1.7.0f1). Arguments and reply: ref/ops.md. How lines work: ref/playing.md.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Colossal.Entities;
using Game.Buildings;
using Game.Common;
using Game.Pathfind;
using Game.Policies;
using Game.Prefabs;
using Game.Routes;
using Game.Simulation;
using Game.Tools;
using Game.UI;
using Game.UI.InGame;
using Game.Vehicles;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        /// <summary>One second of the simulation (60 frames) in minutes of the game clock: a day has 262,144 frames.</summary>
        private const double TransitClockMinutesPerSecond = 60.0 * 1440.0 / 262144.0;
        private const float TransitNearDefaultM = 300f;

        private sealed class TransitLine
        {
            public Entity Entity;
            public string Name, TypeAndNumber, Runs;   // Runs: always, day, night, off
            public TransportType Type;
            public bool Cargo, Short;                  // Short: the game shows its "not enough vehicles" icon
            public int Target, Least, Most, Active, Riders, Capacity, StopCount;
            public float DefaultInterval, Duration, Interval;
            public readonly List<TransitStop> Stops = new List<TransitStop>();
        }

        private struct TransitStop
        {
            public float3 Position;
            public int Waiting, WaitSeconds;
        }

        private sealed class TransitDepots
        {
            public int Count, Owned, Usable, Out, Free, InMaintenance;
            public readonly JArray Rows = new JArray();

            /// <summary>What the depots can have on the road at once.</summary>
            public int CanSend => Math.Max(0, Usable - InMaintenance);
        }

        /// <summary>The policy behind the slider "assigned vehicles": it changes the interval, and the interval gives the count.</summary>
        private struct TransitPolicy
        {
            public Entity Entity;
            public RouteModifierData Modifier;
            public PolicySliderData Slider;

            private float Interval(float defaultInterval, float adjustment)
            {
                float t = Slider.m_Range.min == Slider.m_Range.max
                    ? 0f : math.saturate((adjustment - Slider.m_Range.min) / (Slider.m_Range.max - Slider.m_Range.min));
                RouteModifier change = default;
                RouteModifierInitializeSystem.RouteModifierRefreshData.AddModifierData(ref change, Modifier, math.lerp(Modifier.m_Range.min, Modifier.m_Range.max, t));
                float interval = defaultInterval + change.m_Delta.x;
                return interval + interval * change.m_Delta.y;
            }

            public int CountAt(TransitLine line, float adjustment)
            {
                return TransportLineSystem.CalculateVehicleCount(Interval(line.DefaultInterval, adjustment), line.Duration);
            }

            /// <summary>The slider value for a count, clamped to the slider (CalculateAdjustmentFromVehicleCount).</summary>
            public float AdjustmentFor(TransitLine line, int count)
            {
                float interval = TransportLineSystem.CalculateVehicleInterval(line.Duration, count);
                RouteModifier change = default;
                if (Modifier.m_Mode == ModifierValueMode.Absolute)
                    change.m_Delta.x = interval - line.DefaultInterval;
                else
                    change.m_Delta.y = (interval - line.DefaultInterval) / line.DefaultInterval;
                float delta = RouteModifierInitializeSystem.RouteModifierRefreshData.GetDeltaFromModifier(change, Modifier);
                return RouteModifierInitializeSystem.RouteModifierRefreshData.GetPolicyAdjustmentFromModifierDelta(Modifier, delta, Slider);
            }
        }

        private JObject TransitCommand(JObject args)
        {
            if (m_City.City == Entity.Null)
                throw new InvalidOperationException("no city loaded");
            switch ((string)args["action"] ?? "read")
            {
                case "read": return TransitRead(args);
                case "set": return TransitSet(args);
                default: throw new ArgumentException("action: read, set");
            }
        }

        private JObject TransitRead(JObject args)
        {
            TransitPolicy policy = TransitVehiclePolicy();
            List<TransitLine> all = TransitLines(policy);
            Dictionary<TransportType, TransitDepots> depots = TransitDepotsByType();
            string type = (string)args["type"], name = (string)args["line"];
            float3? near = TransitNear(args["near"]);   // x, z, radius
            IEnumerable<TransitLine> shown = name != null ? new List<TransitLine> { TransitFind(all, name) } : all;
            if (type != null)
                shown = shown.Where(l => string.Equals(l.Type.ToString(), type, StringComparison.OrdinalIgnoreCase));
            bool withStops = near != null || name != null || (bool?)args["stops"] == true;

            var rows = new JArray();
            var text = new JArray();
            var queues = new List<(string Line, int Waiting, int Seats)>();
            foreach (TransitLine line in shown)
            {
                List<TransitStop> stops = near == null ? line.Stops : line.Stops.Where(s => TransitDistance(s, near.Value) <= near.Value.z).ToList();
                if (near != null && stops.Count == 0)
                    continue;
                rows.Add(TransitRow(line, stops, withStops, near, out string words));
                text.Add(words);
                if (!line.Cargo)
                    queues.Add((line.Name, stops.Sum(s => s.Waiting), TransitFreeSeatsPerHour(line)));
            }
            var pools = new JArray();
            var warnings = new JArray();
            foreach (TransportType t in all.Select(l => l.Type).Union(depots.Keys).OrderBy(t => t.ToString()))
            {
                if (type != null && !string.Equals(t.ToString(), type, StringComparison.OrdinalIgnoreCase))
                    continue;
                depots.TryGetValue(t, out TransitDepots pool);
                pools.Add(TransitPool(t, pool, all, out string words));
                text.Add(words);
                string warning = TransitShortage(t, pool, all);
                if (warning != null)
                    warnings.Add(warning);
            }
            foreach (JToken warning in warnings)
                text.Add("WARNING " + (string)warning);
            foreach (string words in TransitQueues(queues))
                text.Add(words);
            return new JObject { ["time"] = TimeState()["dateTime"], ["lines"] = rows, ["depots"] = pools, ["warnings"] = warnings, ["text"] = text };
        }

        /// <summary>The free seats that pass a stop of the line in one hour on the clock, as full as its vehicles are now. Who gets out frees more.</summary>
        private static int TransitFreeSeatsPerHour(TransitLine line)
        {
            double round = TransitRoundNow(line);
            return line.Active == 0 || round <= 0.0 ? 0 : (int)Math.Round(60.0 / TransitClockMinutesPerSecond / round * Math.Max(0, line.Capacity - line.Riders));
        }

        /// <summary>Seconds of a round as the vehicles drive it now: the game's interval is the measured round shared by the target (TransportLineSystem.cs:190).</summary>
        private static double TransitRoundNow(TransitLine line) => Math.Max(line.Duration, (double)line.Interval * line.Target);

        /// <summary>More people wait than the free seats take in an hour: how much more, and what helps. Null when the line can cope, or when no vehicle runs.</summary>
        private static JObject TransitOverload(TransitLine line, List<string> problems)
        {
            int waiting = line.Stops.Sum(s => s.Waiting), free = TransitFreeSeatsPerHour(line);
            if (line.Cargo || line.Active == 0 || waiting <= free)
                return null;
            double round = TransitRoundNow(line), use = line.Capacity > 0 ? 100.0 * line.Riders / line.Capacity : 0.0;
            int seats = (int)Math.Round(60.0 / TransitClockMinutesPerSecond / round * line.Capacity);
            TransitStop worst = line.Stops.OrderByDescending(s => s.Waiting).First();
            var help = new List<string>();
            if (line.Active < line.Target)
                help.Add($"the {line.Target - line.Active} vehicles that are missing");
            if (line.Target < line.Most)
                help.Add($"more vehicles: transit action=set vehicles={line.Most} (now {line.Target})");
            if (round > 1.3 * line.Duration)
                help.Add($"a free road: a round takes {round:0} s, without delays {line.Duration:0} s");
            // The most vehicles follow the length of the round, so a shorter route alone keeps the same seats per hour
            help.Add("a second line over the busiest stops, or this one split in two: each gets its own vehicles");
            help.Add($"larger vehicles (now {line.Capacity / line.Active} seats each), or a type that carries more");
            if (line.Target >= line.Most)
                help.Add("NOT the vehicle slider, it is at its end; a shorter route alone gets fewer vehicles and the same seats per hour");
            problems.Add($"overloaded: {waiting} people wait, and {free} free seats pass a stop in an hour ({seats} seats, {use:0} % taken); " +
                $"worst stop {worst.Waiting} at {worst.Position.x:0},{worst.Position.z:0}. What helps: {string.Join("; ", help)}");
            return new JObject
            {
                ["waiting"] = waiting, ["freeSeatsPerHour"] = free, ["seatsPerHour"] = seats, ["usePct"] = Math.Round(use, 1), ["hoursForTheQueue"] = free > 0 ? (JToken)Math.Round((double)waiting / free, 1) : null,
                ["roundS"] = Math.Round(line.Duration), ["roundNowS"] = Math.Round(round), ["max"] = line.Most, ["help"] = new JArray(help),
            };
        }

        /// <summary>Where the people wait: the five longest queues, and every line that cannot take its own within an hour.</summary>
        private static IEnumerable<string> TransitQueues(List<(string Line, int Waiting, int Seats)> queues)
        {
            List<(string Line, int Waiting, int Seats)> waiting = queues.Where(q => q.Waiting > 0).OrderByDescending(q => q.Waiting).ToList();
            if (waiting.Count == 0)
                yield break;
            yield return "MOST PEOPLE WAITING: " + string.Join(", ", waiting.Take(5).Select(q => $"{q.Line} {q.Waiting}"));
            string[] over = waiting.Where(q => q.Waiting > q.Seats).Select(q => $"{q.Line} ({q.Waiting} wait, {q.Seats} free seats)").ToArray();
            if (over.Length > 0)
                yield return "MORE WAITING THAN FREE SEATS PASS IN AN HOUR: " + string.Join(", ", over);
        }

        /// <summary>{line, vehicles: a number or "max"}. The target counts at once; vehicles come and go while the simulation runs.</summary>
        private JObject TransitSet(JObject args)
        {
            string name = (string)args["line"], wanted = (string)args["vehicles"];
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(wanted))
                throw new ArgumentException("set needs line (\"Tram 1\") and vehicles (a number or max)");
            TransitPolicy policy = TransitVehiclePolicy();
            List<TransitLine> all = TransitLines(policy);
            TransitLine line = TransitFind(all, name);
            if (!EntityManager.HasBuffer<Policy>(line.Entity))
                throw new InvalidOperationException($"{line.Name} takes no policy, so its vehicles cannot be set");
            if (line.Duration <= 0f)
                throw new InvalidOperationException($"{line.Name} has no travel time yet (no path): let the simulation run first");
            bool most = string.Equals(wanted, "max", StringComparison.OrdinalIgnoreCase);
            if (!most && !int.TryParse(wanted, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                throw new ArgumentException($"vehicles: a whole number or max, not '{wanted}'");
            int asked = most ? line.Most : int.Parse(wanted, NumberStyles.Integer, CultureInfo.InvariantCulture);
            float adjustment = policy.AdjustmentFor(line, Math.Max(1, asked));
            int before = line.Target;
            line.Target = policy.CountAt(line, adjustment);
            World.GetOrCreateSystemManaged<PoliciesUISystem>().SetPolicy(line.Entity, policy.Entity, true, adjustment);

            var warnings = new JArray();
            if (line.Target != asked)
                warnings.Add($"{line.Name}: asked for {asked}, the game allows {line.Least} to {line.Most}");
            if (line.Runs == "off")
                warnings.Add($"{line.Name} is out of service: it runs no vehicles");
            Dictionary<TransportType, TransitDepots> depots = TransitDepotsByType();
            depots.TryGetValue(line.Type, out TransitDepots pool);
            string shortage = TransitShortage(line.Type, pool, all);
            if (shortage != null)
                warnings.Add(shortage);
            int more = line.Target - line.Active, free = pool?.Free ?? 0;
            if (shortage == null && more > free)
                warnings.Add($"{more} more vehicles to come, {free} free in the depots now: the rest has to return from other lines or from maintenance first");
            return new JObject
            {
                ["line"] = line.Name, ["entity"] = EntityId(line.Entity), ["before"] = before, ["after"] = line.Target, ["least"] = line.Least, ["max"] = line.Most,
                ["active"] = line.Active, ["freeInDepots"] = free, ["warnings"] = warnings,
                ["text"] = $"{line.Name}: {before} -> {line.Target} vehicles (max {line.Most}), {line.Active} on the line now, {free} free in the depots",
            };
        }

        // ---- Lines ----

        private TransitPolicy TransitVehiclePolicy()
        {
            EntityQuery query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<UITransportConfigurationData>());
            try
            {
                Entity entity = m_Prefabs.GetEntity(m_Prefabs.GetSingletonPrefab<UITransportConfigurationPrefab>(query).m_VehicleCountPolicy);
                foreach (RouteModifierData modifier in EntityManager.GetBuffer<RouteModifierData>(entity, true))
                {
                    if (modifier.m_Type == RouteModifierType.VehicleInterval)
                        return new TransitPolicy { Entity = entity, Modifier = modifier, Slider = EntityManager.GetComponentData<PolicySliderData>(entity) };
                }
                throw new InvalidOperationException("the vehicle count policy changes no interval (game update?)");
            }
            finally
            {
                query.Dispose();
            }
        }

        /// <summary>All lines by type and number, cargo last.</summary>
        private List<TransitLine> TransitLines(TransitPolicy policy)
        {
            var lines = new List<TransitLine>();
            EntityQuery query = EntityManager.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Route>(), ComponentType.ReadOnly<TransportLine>(), ComponentType.ReadOnly<RouteWaypoint>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            try
            {
                using NativeArray<Entity> entities = query.ToEntityArray(Allocator.Temp);
                foreach (Entity entity in entities)
                {
                    if (EntityManager.HasComponent<TransportLineData>(EntityManager.GetComponentData<PrefabRef>(entity).m_Prefab))
                        lines.Add(TransitLineOf(entity, policy));
                }
            }
            finally
            {
                query.Dispose();
            }
            return lines.OrderBy(l => l.Cargo).ThenBy(l => l.Type.ToString(), StringComparer.Ordinal).ThenBy(l => TransitNumber(l.Entity)).ToList();
        }

        private int TransitNumber(Entity line)
        {
            return EntityManager.TryGetComponent(line, out RouteNumber number) ? number.m_Number : 0;
        }

        private string TransitTypeAndNumber(Entity line, TransportLineData data)
        {
            return (data.m_CargoTransport ? "Cargo " : "") + data.m_TransportType + " " + TransitNumber(line);
        }

        /// <summary>The name the player gave the line, else "Tram 1".</summary>
        private string TransitName(Entity line)
        {
            if (World.GetOrCreateSystemManaged<NameSystem>().TryGetCustomName(line, out string custom))
                return custom;
            return EntityManager.TryGetComponent(line, out PrefabRef prefab) && EntityManager.TryGetComponent(prefab.m_Prefab, out TransportLineData data)
                ? TransitTypeAndNumber(line, data) : "line " + EntityId(line);
        }

        private TransitLine TransitLineOf(Entity entity, TransitPolicy policy)
        {
            TransportLineData data = EntityManager.GetComponentData<TransportLineData>(EntityManager.GetComponentData<PrefabRef>(entity).m_Prefab);
            TransportLine state = EntityManager.GetComponentData<TransportLine>(entity);
            Route route = EntityManager.GetComponentData<Route>(entity);
            var line = new TransitLine
            {
                Entity = entity,
                Type = data.m_TransportType,
                Cargo = data.m_CargoTransport,
                TypeAndNumber = TransitTypeAndNumber(entity, data),
                Runs = RouteUtils.CheckOption(route, RouteOption.Inactive) ? "off" : RouteUtils.CheckOption(route, RouteOption.Day) ? "day"
                    : RouteUtils.CheckOption(route, RouteOption.Night) ? "night" : "always",
                Short = (state.m_Flags & TransportLineFlags.NotEnoughVehicles) != 0,
                DefaultInterval = data.m_DefaultVehicleInterval,
                Duration = TransitDuration(entity, data.m_StopDuration),
                Interval = state.m_VehicleInterval,
                StopCount = TransportUIUtils.GetStopCount(EntityManager, entity),
            };
            line.Name = TransitName(entity);
            line.Active = TransportUIUtils.GetRouteVehiclesCount(EntityManager, entity, ref line.Riders, ref line.Capacity);
            float interval = data.m_DefaultVehicleInterval;
            if (EntityManager.TryGetBuffer(entity, true, out DynamicBuffer<RouteModifier> modifiers))
                RouteUtils.ApplyModifier(ref interval, modifiers, RouteModifierType.VehicleInterval);
            line.Target = TransportLineSystem.CalculateVehicleCount(interval, line.Duration);
            int a = policy.CountAt(line, policy.Slider.m_Range.min), b = policy.CountAt(line, policy.Slider.m_Range.max);
            line.Least = Math.Min(a, b);
            line.Most = Math.Max(a, b);
            foreach (RouteWaypoint point in EntityManager.GetBuffer<RouteWaypoint>(entity, true))
            {
                Entity waypoint = point.m_Waypoint;
                if (!EntityManager.TryGetComponent(waypoint, out Connected connected) || !EntityManager.TryGetComponent(waypoint, out Position position)
                    || !EntityManager.HasComponent<Game.Routes.TransportStop>(connected.m_Connected) || EntityManager.HasComponent<TaxiStand>(connected.m_Connected))
                    continue;
                var stop = new TransitStop { Position = position.m_Position };
                if (EntityManager.TryGetComponent(waypoint, out WaitingPassengers waiting))
                {
                    stop.Waiting = waiting.m_Count;
                    stop.WaitSeconds = waiting.m_AverageWaitingTime;
                }
                line.Stops.Add(stop);
            }
            return line;
        }

        /// <summary>One round of the line without delays, in seconds (CalculateStableDuration: every way once, a stop time per timed stop).</summary>
        private float TransitDuration(Entity line, float stopSeconds)
        {
            float sum = 0f;
            foreach (RouteSegment segment in EntityManager.GetBuffer<RouteSegment>(line, true))
            {
                if (EntityManager.TryGetComponent(segment.m_Segment, out PathInformation path))
                    sum += path.m_Duration;
            }
            foreach (RouteWaypoint waypoint in EntityManager.GetBuffer<RouteWaypoint>(line, true))
            {
                if (EntityManager.HasComponent<VehicleTiming>(waypoint.m_Waypoint))
                    sum += stopSeconds;
            }
            return sum;
        }

        /// <summary>By name, by type and number ("Tram 1"), or by "index:version".</summary>
        private static TransitLine TransitFind(List<TransitLine> lines, string name)
        {
            foreach (Func<TransitLine, string> key in new Func<TransitLine, string>[] { l => l.Name, l => l.TypeAndNumber, l => EntityId(l.Entity) })
            {
                List<TransitLine> found = lines.Where(l => string.Equals(key(l), name.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
                if (found.Count == 1)
                    return found[0];
                if (found.Count > 1)
                    throw new ArgumentException($"{found.Count} lines are called '{name}': use the entity ({string.Join(", ", found.Select(l => EntityId(l.Entity)))})");
            }
            throw new ArgumentException($"no line '{name}'. Lines: {string.Join(", ", lines.Select(l => l.Name))}");
        }

        /// <summary>"x,z,radius", or something that stands in the city, by id or prefab name, with or without a radius: "TrainStation01,500".
        /// Returns x, z, radius. Shared by the ops transit, why and parking.</summary>
        private float3? TransitNear(JToken near)
        {
            if (near == null)
                return null;
            string[] parts = near is JArray list ? list.Select(x => Convert.ToString(((JValue)x).Value, CultureInfo.InvariantCulture)).ToArray()
                : ((string)near).Split(',').Select(p => p.Trim()).ToArray();
            bool Number(string text, out float value) => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
            float3 found = new float3(0f, 0f, TransitNearDefaultM);
            bool point = Number(parts[0], out found.x);
            bool good = point ? parts.Length == 3 && Number(parts[1], out found.y) && Number(parts[2], out found.z) : parts.Length == 1 || (parts.Length == 2 && Number(parts[1], out found.z));
            if (!good || parts[0].Length == 0 || found.z <= 0f)
                throw new ArgumentException("near: x,z,radius in meters, or an entity id or a prefab name with an optional radius (346188:3,300)");
            if (!point)
            {
                Entity e = PlaceNamed(parts[0]);
                if (!PlaceOf(e, out float3 at))
                    throw new ArgumentException($"near: {NameAndId(e)} has no place on the map");
                found.xy = at.xz;
            }
            return found;
        }

        private static float TransitDistance(TransitStop stop, float3 near)
        {
            return math.distance(stop.Position.xz, near.xy);
        }

        private JObject TransitRow(TransitLine line, List<TransitStop> stops, bool withStops, float3? near, out string words)
        {
            int waiting = stops.Sum(s => s.Waiting);
            // The mean over the people who wait; over the stops when nobody does (the game keeps the last waits of each stop)
            double wait = waiting > 0 ? stops.Sum(s => (double)s.Waiting * s.WaitSeconds) / waiting : stops.Count > 0 ? stops.Average(s => s.WaitSeconds) : 0.0;
            TransitStop worst = stops.Count > 0 ? stops.OrderByDescending(s => s.Waiting).First() : default;
            // The game's interval counts the target. With fewer vehicles on the line, people wait longer than it says
            double real = line.Active > 0 ? (double)line.Interval * line.Target / line.Active : 0.0;
            var row = new JObject
            {
                ["line"] = line.Name, ["entity"] = EntityId(line.Entity), ["type"] = line.Type.ToString(), ["cargo"] = line.Cargo, ["runs"] = line.Runs,
                ["target"] = line.Target, ["active"] = line.Active, ["least"] = line.Least, ["max"] = line.Most, ["notEnoughVehicles"] = line.Short,
                ["riders"] = line.Riders, ["capacity"] = line.Capacity, ["usePct"] = line.Capacity > 0 ? (JToken)Math.Round(100.0 * line.Riders / line.Capacity, 1) : null,
                ["intervalS"] = Math.Round(line.Interval), ["intervalNowS"] = line.Active > 0 ? (JToken)Math.Round(real) : null,
                ["roundS"] = Math.Round(line.Duration), ["stopCount"] = line.StopCount, ["waiting"] = waiting, ["freeSeatsPerHour"] = TransitFreeSeatsPerHour(line), ["waitS"] = Math.Round(wait),
                ["worstStop"] = worst.Waiting > 0 ? TransitStopRow(worst, near) : null,
            };
            if (withStops)
                row["stops"] = new JArray(stops.Select(s => TransitStopRow(s, near)));
            string every = line.Active > 0 ? $"every {real:0} s ({real * TransitClockMinutesPerSecond:0} min on the clock)" : "no vehicle on the line";
            words = $"{line.Name}: {line.Active} of {line.Target} vehicles (max {line.Most}), {every}, " +
                $"{(line.Capacity > 0 ? 100.0 * line.Riders / line.Capacity : 0.0):0} % full, " +
                (near == null ? $"{line.StopCount} stops" : $"{stops.Count} of {line.StopCount} stops here") + $", {waiting} waiting" +
                (worst.Waiting > 0 ? $" (worst stop {worst.Waiting} at {worst.Position.x:0},{worst.Position.z:0})" : "") + $", wait {wait:0} s" +
                (line.Runs == "always" ? "" : line.Runs == "off" ? ", OUT OF SERVICE" : $", runs by {line.Runs}") + (line.Short ? ", NOT ENOUGH VEHICLES" : "");
            return row;
        }

        private static JObject TransitStopRow(TransitStop stop, float3? near)
        {
            var row = new JObject { ["x"] = Math.Round(stop.Position.x), ["z"] = Math.Round(stop.Position.z), ["waiting"] = stop.Waiting, ["waitS"] = stop.WaitSeconds };
            if (near != null)
                row["distance"] = Math.Round(TransitDistance(stop, near.Value));
            return row;
        }

        // ---- Depots ----

        private Dictionary<TransportType, TransitDepots> TransitDepotsByType()
        {
            var pools = new Dictionary<TransportType, TransitDepots>();
            EntityQuery query = EntityManager.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Buildings.TransportDepot>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            try
            {
                using NativeArray<Entity> entities = query.ToEntityArray(Allocator.Temp);
                foreach (Entity entity in entities)
                {
                    // Lines ask only depots whose own prefab names the type (TransportPathfindSetup.SetupTransportVehiclesJob)
                    if (!EntityManager.TryGetComponent(EntityManager.GetComponentData<PrefabRef>(entity).m_Prefab, out TransportDepotData data))
                        continue;
                    UpgradeUtils.TryCombineData(EntityManager, entity, ref data);
                    if (data.m_TransportType == TransportType.None)
                        continue;   // keeps vehicles for something else: no line can ask it
                    if (!pools.TryGetValue(data.m_TransportType, out TransitDepots pool))
                        pools[data.m_TransportType] = pool = new TransitDepots();
                    TransitDepot(entity, data, pool);
                }
            }
            finally
            {
                query.Dispose();
            }
            return pools;
        }

        private void TransitDepot(Entity entity, TransportDepotData data, TransitDepots pool)
        {
            Game.Buildings.TransportDepot depot = EntityManager.GetComponentData<Game.Buildings.TransportDepot>(entity);
            // Through a lookup: with one argument the compiler also looks at the Span overload, which the game's mscorlib does not know (CS7069)
            BufferLookup<Efficiency> lookup = GetBufferLookup<Efficiency>(true);
            float efficiency = EntityManager.TryGetBuffer(entity, true, out DynamicBuffer<Efficiency> factors)
                ? math.min(BuildingUtils.GetEfficiency(entity, ref lookup), BuildingUtils.GetImmediateEfficiency(factors)) : 1f;
            int usable = BuildingUtils.GetVehicleCapacity(efficiency, data.m_VehicleCapacity);
            int maintenance = data.m_MaintenanceDuration > 0f ? Math.Max(0, (int)math.ceil(depot.m_MaintenanceRequirement - 0.001f)) : 0;
            int driving = 0;
            if (EntityManager.TryGetBuffer(entity, true, out DynamicBuffer<OwnedVehicle> vehicles))
            {
                foreach (OwnedVehicle vehicle in vehicles)
                    driving += TransitIsDriving(vehicle.m_Vehicle) ? 1 : 0;
            }
            bool outside = EntityManager.HasComponent<Game.Objects.OutsideConnection>(entity);
            pool.Count++;
            pool.Owned += data.m_VehicleCapacity;
            pool.Usable += usable;
            pool.Out += driving;
            pool.Free += depot.m_AvailableVehicles;
            pool.InMaintenance += maintenance;
            var row = new JObject
            {
                ["entity"] = EntityId(entity), ["prefab"] = PrefabNameOf(entity), ["owned"] = data.m_VehicleCapacity, ["usable"] = usable, ["out"] = driving,
                ["free"] = depot.m_AvailableVehicles, ["inMaintenance"] = maintenance, ["outOfService"] = usable == 0,
            };
            if (outside)
                row["outsideConnection"] = true;
            if (EntityManager.TryGetComponent(entity, out Game.Objects.Transform transform))
            {
                row["x"] = Math.Round(transform.m_Position.x);
                row["z"] = Math.Round(transform.m_Position.z);
            }
            pool.Rows.Add(row);
        }

        /// <summary>A vehicle the depot counts as sent: not parked, and not the traffic that only looks busy.</summary>
        private bool TransitIsDriving(Entity vehicle)
        {
            if (EntityManager.TryGetComponent(vehicle, out Game.Vehicles.PublicTransport people))
            {
                if ((people.m_State & PublicTransportFlags.DummyTraffic) != 0)
                    return false;
            }
            else if (EntityManager.TryGetComponent(vehicle, out Game.Vehicles.CargoTransport cargo))
            {
                if ((cargo.m_State & CargoTransportFlags.DummyTraffic) != 0)
                    return false;
            }
            else if (!EntityManager.HasComponent<Game.Vehicles.Taxi>(vehicle))
            {
                return false;
            }
            return !EntityManager.HasComponent<ParkedCar>(vehicle) && !EntityManager.HasComponent<ParkedTrain>(vehicle);
        }

        /// <summary>The vehicles all lines of a type want at once. Day lines and night lines never run together.</summary>
        private static int TransitWanted(TransportType type, List<TransitLine> lines)
        {
            int Sum(string runs) => lines.Where(l => l.Type == type && l.Runs == runs).Sum(l => l.Target);
            return Sum("always") + Math.Max(Sum("day"), Sum("night"));
        }

        private static JObject TransitPool(TransportType type, TransitDepots pool, List<TransitLine> lines, out string words)
        {
            pool = pool ?? new TransitDepots();
            int wanted = TransitWanted(type, lines);
            words = $"{type} depots: {pool.Count} with {pool.Owned} vehicles, {pool.Out} out, {pool.Free} free, {pool.InMaintenance} in maintenance" +
                (pool.Usable < pool.Owned ? $", only {pool.Usable} usable (budget, power or staff)" : "") + $"; the lines want {wanted}";
            return new JObject
            {
                ["type"] = type.ToString(), ["count"] = pool.Count, ["owned"] = pool.Owned, ["usable"] = pool.Usable, ["out"] = pool.Out, ["free"] = pool.Free,
                ["inMaintenance"] = pool.InMaintenance, ["wanted"] = wanted, ["short"] = Math.Max(0, wanted - pool.CanSend), ["rows"] = pool.Rows,
            };
        }

        /// <summary>Null when the depots can fill every line of the type.</summary>
        private static string TransitShortage(TransportType type, TransitDepots pool, List<TransitLine> lines)
        {
            int wanted = TransitWanted(type, lines), can = pool?.CanSend ?? 0;
            if (wanted > can)
                return $"{type}: the lines want {wanted} vehicles, the depots can send {can}. A raised line takes its vehicles from the others: add a depot or lower a line";
            string[] stuck = lines.Where(l => l.Type == type && l.Short && l.Runs != "off").Select(l => l.Name).ToArray();
            return stuck.Length == 0 ? null
                : $"{type}: the depots have enough vehicles, but the game finds none for {string.Join(", ", stuck)}: is a depot connected to the line?";
        }
    }
}
