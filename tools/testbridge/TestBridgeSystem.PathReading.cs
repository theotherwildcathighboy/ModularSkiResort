// Reads a path that the game's pathfinder made (the PathElement buffer) for the ops "why" and "trip": meters by way, the lines it rides, the
// waits at their stops, where the car is left, and the time. The driving time is the pathfinder's own (PathUtils.CalculateSpeed, decompile
// 1.7.0f1): length by speed limit, less the traffic it has learned. The game's PathInformation.m_Duration holds only that: waits are part of
// the cost, not of the time. So `Wait` adds what the pathfinder expects at a stop (PathUtils.GetTransportStopSpecification). Read only.

using System;
using System.Collections.Generic;
using System.Linq;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Buildings;
using Game.Common;
using Game.Pathfind;
using Game.Prefabs;
using Game.Routes;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private const float PathFootLimit = 5.555556f;    // the lanes' limit on foot (PathUtils.cs:1404). People are slower: PeopleWalkSpeed
        private const float PathCarSpeed = 277.77777f;    // no limit of its own: the lane's limit counts

        /// <summary>One path, or the rest of one. Seconds are simulation seconds (60 frames).</summary>
        private sealed class PathReading
        {
            public int Elements;
            public double WalkM, DriveM, RideM, Moving, Wait;
            public float3? Parks;
            public readonly List<string> Lines = new List<string>();

            public double Meters => WalkM + DriveM + RideM;
            public double Seconds => Moving + Wait;

            /// <summary>The way of travel in plain words. A path does not tell a car from a taxi or a bicycle: all three use car lanes.</summary>
            public string Way
            {
                get
                {
                    var parts = new List<string>();
                    if (DriveM > 0.0)
                        parts.Add("road vehicle");
                    parts.AddRange(Lines);
                    return parts.Count > 0 ? string.Join(" + ", parts) : WalkM > 0.0 ? "on foot" : "no path";
                }
            }

            public JObject Row() => new JObject
            {
                ["way"] = Way, ["m"] = Math.Round(Meters), ["walkM"] = Math.Round(WalkM), ["driveM"] = Math.Round(DriveM), ["rideM"] = Math.Round(RideM),
                ["movingS"] = Math.Round(Moving), ["waitS"] = Math.Round(Wait), ["s"] = Math.Round(Seconds), ["clockMin"] = Math.Round(Seconds * TransitClockMinutesPerSecond),
                ["lines"] = new JArray(Lines), ["parksAt"] = Parks == null ? null : new JArray(Math.Round(Parks.Value.x), Math.Round(Parks.Value.z)),
            };

            public string Words() => $"{Way}, {PathMeters(Meters)} ({PathMeters(WalkM)} on foot), {Seconds * TransitClockMinutesPerSecond:0} min on the clock" +
                (Wait > 0.0 ? $", {Wait * TransitClockMinutesPerSecond:0} of them at stops" : "");
        }

        private static string PathMeters(double m) => m < 1000.0 ? $"{m:0} m" : $"{m / 1000.0:0.0} km";

        private float m_PeopleWalkSpeed;

        /// <summary>Meters per second on foot: the middle of the resident prefabs (6 km/h by default, HumanPrefab.cs:14).</summary>
        private float PeopleWalkSpeed()
        {
            if (m_PeopleWalkSpeed > 0f)
                return m_PeopleWalkSpeed;
            using EntityQuery query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<HumanData>(), ComponentType.ReadOnly<ResidentData>());
            using NativeArray<HumanData> people = query.ToComponentDataArray<HumanData>(Allocator.Temp);
            List<float> speeds = people.Select(p => p.m_WalkSpeed).Where(s => s > 0f).OrderBy(s => s).ToList();
            return speeds.Count == 0 ? 6f / 3.6f : m_PeopleWalkSpeed = speeds[speeds.Count / 2];
        }

        /// <summary>walkSpeed 0 = that of most people.</summary>
        private PathReading ReadPath(Entity owner, float walkSpeed = 0f, float carSpeed = PathCarSpeed)
        {
            var path = new PathReading();
            if (walkSpeed <= 0f)
                walkSpeed = PeopleWalkSpeed();
            if (!EntityManager.TryGetBuffer(owner, true, out DynamicBuffer<PathElement> elements))
                return path;
            int from = EntityManager.TryGetComponent(owner, out PathOwner state) ? math.max(0, state.m_ElementIndex) : 0;   // before it: already done
            for (int i = from; i < elements.Length; i++)
            {
                path.Elements++;
                ReadPathElement(elements[i], path, walkSpeed, carSpeed);
            }
            return path;
        }

        private void ReadPathElement(PathElement element, PathReading path, float walkSpeed, float carSpeed)
        {
            Entity target = element.m_Target;
            float part = math.abs(element.m_TargetDelta.y - element.m_TargetDelta.x);
            if (EntityManager.HasComponent<Segment>(target))
            {
                if (EntityManager.TryGetComponent(target, out RouteInfo ride))
                {
                    path.RideM += ride.m_Distance * part;
                    path.Moving += ride.m_Duration * part;
                }
                return;
            }
            if (EntityManager.HasComponent<Waypoint>(target))
            {
                if (element.m_TargetDelta.y > element.m_TargetDelta.x)   // forward = from the street into the vehicle, backward = out of it
                    ReadPathStop(target, path);
                return;
            }
            if (!EntityManager.TryGetComponent(target, out Game.Net.Curve curve))
                return;
            float m = curve.m_Length * part;
            if (EntityManager.HasComponent<Game.Net.ParkingLane>(target) || EntityManager.HasComponent<Game.Net.GarageLane>(target))
            {
                path.Parks = MathUtils.Position(curve.m_Bezier, element.m_TargetDelta.y);
            }
            else if (EntityManager.HasComponent<Game.Net.PedestrianLane>(target))
            {
                path.WalkM += m;
                path.Moving += m / math.clamp(walkSpeed, 0.1f, PathFootLimit);
            }
            else if (EntityManager.TryGetComponent(target, out Game.Net.CarLane road))
            {
                float speed = math.min(carSpeed, road.m_SpeedLimit);
                path.DriveM += m;
                path.Moving += m / math.max(0.1f, speed - road.m_FlowOffset / 256f * speed);
            }
            else if (EntityManager.TryGetComponent(target, out Game.Net.ConnectionLane link) &&
                     (link.m_Flags & (Game.Net.ConnectionLaneFlags.Inside | Game.Net.ConnectionLaneFlags.Area)) != 0)
            {
                // Ways over a lot. The other links have no length for the pathfinder (PathUtils.cs:1401-1409)
                bool onFoot = (link.m_Flags & Game.Net.ConnectionLaneFlags.Pedestrian) != 0;
                path.Moving += m / (onFoot ? math.clamp(walkSpeed, 0.1f, PathFootLimit) : 3f);
                if (onFoot)
                    path.WalkM += m;
                else
                    path.DriveM += m;
            }
        }

        /// <summary>Getting in at a stop: the line, and the larger of half its interval and the mean wait measured there.</summary>
        private void ReadPathStop(Entity waypoint, PathReading path)
        {
            if (!EntityManager.TryGetComponent(waypoint, out Owner owner) || !EntityManager.TryGetComponent(owner.m_Owner, out TransportLine line))
                return;
            float measured = EntityManager.TryGetComponent(waypoint, out WaitingPassengers waiting) ? waiting.m_AverageWaitingTime : 0f;
            path.Wait += math.max(line.m_VehicleInterval * 0.5f, measured);
            path.Lines.Add(TransitName(owner.m_Owner));
        }

        /// <summary>Where something is: its own place, else the building it rents (a company, a household) or belongs to.</summary>
        private bool PlaceOf(Entity e, out float3 at)
        {
            at = default;
            for (int i = 0; i < 4 && e != Entity.Null; i++)
            {
                if (EntityManager.TryGetComponent(e, out Game.Objects.Transform transform))
                {
                    at = transform.m_Position;
                    return true;
                }
                if (EntityManager.TryGetComponent(e, out Position position))
                {
                    at = position.m_Position;
                    return true;
                }
                e = EntityManager.TryGetComponent(e, out PropertyRenter renter) ? renter.m_Property : EntityManager.TryGetComponent(e, out Owner owner) ? owner.m_Owner : Entity.Null;
            }
            return false;
        }

        /// <summary>An entity by "index:version", or the one thing in the city whose prefab has this name (else: holds this text). Buildings go first.</summary>
        private Entity PlaceNamed(string text)
        {
            if (text.Contains(":"))
                return ParseEntity(text);
            RefreshPrefabNames();
            HashSet<Entity> Named(Func<string, bool> fits) => new HashSet<Entity>(m_PrefabEntities.Where(p => fits(p.Key)).Select(p => p.Value));
            HashSet<Entity> prefabs = Named(n => string.Equals(n, text, StringComparison.OrdinalIgnoreCase));
            if (prefabs.Count == 0)
                prefabs = Named(n => n.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0);
            if (prefabs.Count == 0)
                throw new ArgumentException($"no prefab has '{text}' in its name; an entity id has the form index:version");
            using EntityQuery query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Game.Objects.Transform>(),
                ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Game.Tools.Temp>());
            using NativeArray<Entity> entities = query.ToEntityArray(Allocator.Temp);
            using NativeArray<PrefabRef> refs = query.ToComponentDataArray<PrefabRef>(Allocator.Temp);
            var found = new List<Entity>();
            for (int i = 0; i < refs.Length; i++)
            {
                if (prefabs.Contains(refs[i].m_Prefab))
                    found.Add(entities[i]);
            }
            if (found.Any(e => EntityManager.HasComponent<Building>(e)))
                found.RemoveAll(e => !EntityManager.HasComponent<Building>(e));
            if (found.Count == 1)
                return found[0];
            string At(Entity e) => PlaceOf(e, out float3 at) ? $"{MarketName(e)} at {at.x:0},{at.z:0}" : MarketName(e);
            throw new ArgumentException(found.Count == 0 ? $"no '{text}' stands in the city"
                : $"{found.Count} things in the city match '{text}', use an id: {string.Join("; ", found.Take(10).Select(At))}");
        }

        /// <summary>A place for a reply: name, x, z. Null for nothing.</summary>
        private JObject PlaceRow(Entity e)
        {
            if (e == Entity.Null || !EntityManager.Exists(e))
                return null;
            var row = new JObject { ["name"] = MarketName(e) };
            if (PlaceOf(e, out float3 at))
            {
                row["x"] = Math.Round(at.x);
                row["z"] = Math.Round(at.z);
            }
            return row;
        }
    }
}
