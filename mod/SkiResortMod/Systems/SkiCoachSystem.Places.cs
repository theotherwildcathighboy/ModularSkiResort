// SkiCoachSystem.Places: where the buses stand at a building (SkiBusPlaceRules), how they get there and how the curb stays free of parked cars.
// The game knows one place at a building, the middle of the lot's front edge. That is the sidewalk, a vehicle stops there with the heading it
// comes with, and all stand there one inside the other. So the last meters are ours: the job writes the CarNavigation that CarMoveSystem
// carries out later in the frame, as the game does for a parallel parking space. CarCurrentLane stays on the building, so a save has nothing of it.
// At a station the places are its bays, and a bus stands in the lane of its bay (FindBays): no curb, no parked cars.
// A marker per place (Transform, AccessLane, LivePath: not saved) is what a road search starts from and ends at: the lane at the curb.
// Parked cars: a LaneOverlap on the parking lane, as at a driveway. Main thread, but for the job's part. Engine notes: EngineNotes/SkiCoachSystem.md

using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Objects;
using Game.Pathfind;
using Game.Prefabs;
using Game.Routes;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCoachSystem
    {
        /// <summary>Elapsed frames before the road piece of an end is measured again. A new road edge, a new lane or a moved building is seen at once.</summary>
        private const uint PlacesRefreshFrames = 16384;

        /// <summary>A station whose lanes are not found is looked at again after this: the game makes them after the building.</summary>
        private const uint BaysRetryFrames = 512;

        /// <summary>A bus this near to a place stands on it.</summary>
        private const float OnPlaceM = 4f;

        /// <summary>Ticks between two looks at the curbs, about a tenth of an hour.</summary>
        private const uint CurbTicks = 64;

        /// <summary>A parking lane farther than this from the lane's middle is not the one at this curb.</summary>
        private const float MostCurbM = 9f;

        /// <summary>The places at one building, for every stop whose buses go there.</summary>
        private sealed class EndPlaces
        {
            public Entity Building, Edge;
            public bool Own, Bays;    // Own: places of ours, not the game's place only. Bays: those of a station, each in a lane of its own
            public int NoBays;        // looks at a station that found no lanes, one after the other
            public float3 Front;
            public uint Frame, Seen;   // measured, looked at
            public int Count;
            public int Held;           // the places whose curb is kept free of parked cars now, a bit each
            public readonly float3[] At = new float3[SkiBusFleetRules.MaxBuses];
            public readonly quaternion[] Along = new quaternion[SkiBusFleetRules.MaxBuses];
            public readonly float[] Curve = new float[SkiBusFleetRules.MaxBuses], PullInM = new float[SkiBusFleetRules.MaxBuses];
            public readonly Entity[] Lane = new Entity[SkiBusFleetRules.MaxBuses], SearchLane = new Entity[SkiBusFleetRules.MaxBuses];   // the lane, and the one a road search knows it by
            public readonly Entity[] LaneEdge = new Entity[SkiBusFleetRules.MaxBuses];   // the net piece of that lane
            public readonly Entity[] Marker = new Entity[SkiBusFleetRules.MaxBuses];
            public readonly AccessLane[] MarkerOn = new AccessLane[SkiBusFleetRules.MaxBuses];   // what the marker has now
            public readonly List<Curb> Curbs = new List<Curb>(SkiBusFleetRules.MaxBuses);
        }

        /// <summary>The part of a parking lane that a place covers.</summary>
        private struct Curb
        {
            public Entity Lane;
            public LaneOverlap Keep;
            public float At, HalfM;   // the middle on that lane, and half a bus
            public int Place;
            public bool Free;         // it goes back to the parked cars
        }

        /// <summary>What the job needs to bring a bus to its place, hold it there, and send it off the last one.</summary>
        private struct PlaceOrder
        {
            public Entity Building, Marker, Edge;   // Marker Null: the game's own place
            public Entity LeftMarker;               // Null: it left no place of ours
            public float3 At;
            public quaternion Along;
            public float2 ToCurb;
            public float PullInM;
            public bool Stays;                      // it stands and has no place: it stays where it is until it leaves
        }

        /// <summary>The bus's own numbers, for the job.</summary>
        private struct BusBody
        {
            public float LengthM, Acceleration, Braking;
        }

        private readonly Dictionary<Entity, EndPlaces> m_Places = new Dictionary<Entity, EndPlaces>(4);
        private readonly float[] m_AlongM = new float[SkiBusFleetRules.MaxBuses];
        private float m_BusM = 12f;   // its length
        private readonly List<Curb> m_FreeCurbs = new List<Curb>(4);
        private EntityArchetype m_PlaceArchetype;
        private ComponentLookup<Transform> m_TransformRO;
        private NativeParallelHashMap<Entity, PlaceOrder> m_JobPlaces;
        private NativeList<Curb> m_JobCurbs;

        private void CreatePlaces()
        {
            // the first take of a type in an update waits for every job that uses it (FIRSTSYNC)
            GetComponentLookup<Owner>(isReadOnly: true);
            GetComponentLookup<Game.Objects.SpawnLocation>(isReadOnly: true);
            GetComponentLookup<MasterLane>(isReadOnly: true);
            GetComponentLookup<Game.Net.ParkingLane>(isReadOnly: true);
            GetComponentLookup<ParkedCar>(isReadOnly: true);
            GetComponentLookup<Unspawned>(isReadOnly: true);
            GetComponentLookup<ObjectGeometryData>(isReadOnly: true);
            GetComponentLookup<CarNavigation>(isReadOnly: false);
            GetBufferLookup<SpawnLocationElement>(isReadOnly: true);
            GetBufferLookup<Game.Net.SubNet>(isReadOnly: true);
            GetBufferLookup<Game.Net.SubLane>(isReadOnly: true);
            GetBufferLookup<LaneOverlap>(isReadOnly: true);
            GetBufferLookup<LaneObject>(isReadOnly: true);
            m_TransformRO = GetComponentLookup<Transform>(isReadOnly: true);
            m_PlaceArchetype = EntityManager.CreateArchetype(ComponentType.ReadWrite<Transform>(), ComponentType.ReadWrite<PrefabRef>(),
                ComponentType.ReadWrite<Owner>(), ComponentType.ReadWrite<AccessLane>(), ComponentType.ReadWrite<LivePath>());
            m_JobPlaces = new NativeParallelHashMap<Entity, PlaceOrder>(8, Allocator.Persistent);
            m_JobCurbs = new NativeList<Curb>(8, Allocator.Persistent);
        }

        /// <summary>The places at this building as they are now. Null: a road end, where a bus only turns around.</summary>
        private EndPlaces PlacesOf(Entity building, uint frame)
        {
            if (m_Places.TryGetValue(building, out EndPlaces places) && places.Seen == frame)
                return places;
            // a building's own parts: no simulation job writes them, so the read-only lookups wait for none
            m_BuildingRO.Update(this);
            m_TransformRO.Update(this);
            if (!Alive(building) || !m_TransformRO.TryGetComponent(building, out Transform at))
                return null;
            Entity edge = m_BuildingRO.TryGetComponent(building, out Building its) && Alive(its.m_RoadEdge) ? its.m_RoadEdge : Entity.Null;
            if (places == null)
                m_Places[building] = places = new EndPlaces { Building = building };
            places.Seen = frame;
            float3 front = EntityManager.TryGetComponent(building, out PrefabRef prefab) && EntityManager.TryGetComponent(prefab.m_Prefab, out BuildingData data)
                ? BuildingUtils.CalculateFrontPosition(at, data.m_LotSize.y) : at.m_Position;
            bool station = m_StationPrefab != Entity.Null && prefab.m_Prefab == m_StationPrefab;
            if (places.Count > 0 && places.Edge == edge && places.Front.Equals(front) && frame - places.Frame < (station && !places.Bays ? BaysRetryFrames : PlacesRefreshFrames) && LanesStand(places))
                return places;
            int was = places.Count;
            bool own = places.Own, bays = places.Bays;
            FreeCurbs(places);
            places.Edge = edge;
            places.Frame = frame;
            places.Front = places.At[0] = front;
            places.Count = 1;
            places.Own = places.Bays = station && FindBays(places, at);
            if (!places.Own && edge != Entity.Null && !HasRoadDoor(building))
                Measure(places);
            for (int i = 0; i < SkiBusFleetRules.MaxBuses; i++)
                if (places.Marker[i] != Entity.Null && !places.MarkerOn[i].Equals(MarkerLane(places, i)))
                    SetMarker(places, i);
            if (places.Count != was || own != places.Own || bays != places.Bays)
                Mod.Log.Info($"SkiBus [places] {SkiLog.Ent(building)}: room for {places.Count} bus(es), " +
                             (!places.Own ? "at the building's own place" : places.Bays ? "in the bays of the station" : $"at the curb of road {SkiLog.Ent(edge)}, the first at ({places.At[0].x:F1}, {places.At[0].z:F1}), {places.Curbs.Count} piece(s) of parking lane"));
            return places;
        }

        private bool LanesStand(EndPlaces places)
        {
            for (int i = 0; places.Own && i < places.Count; i++)
                if (!Alive(places.Lane[i]))
                    return false;
            return true;
        }

        /// <summary>The bays of a station (SkiBusStationPlan.Bays): each is a place on the lane of the station's own nets that leads through it. False: a lane
        /// is not there (yet), and the buses use the street as at a stop.</summary>
        private bool FindBays(EndPlaces places, in Transform at)
        {
            if (!EntityManager.TryGetBuffer(places.Building, true, out DynamicBuffer<Game.Net.SubNet> nets) || !EntityManager.TryGetComponent(m_BusPrefab, out ObjectGeometryData bus))
                return false;
            var middle = new float3((bus.m_Bounds.max.x + bus.m_Bounds.min.x) * 0.5f, 0f, (bus.m_Bounds.max.z + bus.m_Bounds.min.z) * 0.5f);
            for (int b = 0; b < SkiBusStationPlan.Bays.Length; b++)
            {
                SkiBusStationPlan.Bay bay = SkiBusStationPlan.Bays[b];
                float3 on = at.m_Position + math.rotate(at.m_Rotation, new float3(bay.X, 0f, bay.Z));
                float3 heading = math.rotate(at.m_Rotation, new float3(math.sin(math.radians(bay.Heading)), 0f, math.cos(math.radians(bay.Heading))));
                float best = SkiBusStationPlan.LaneM;
                places.Lane[b] = Entity.Null;
                for (int n = 0; n < nets.Length; n++)
                {
                    if (!EntityManager.TryGetBuffer(nets[n].m_SubNet, true, out DynamicBuffer<Game.Net.SubLane> lanes))
                        continue;
                    for (int i = 0; i < lanes.Length; i++)
                    {
                        Entity lane = lanes[i].m_SubLane;
                        if (EntityManager.HasComponent<MasterLane>(lane) || !CarryBus(lane) || !EntityManager.TryGetComponent(lane, out Curve its))
                            continue;
                        float d = MathUtils.Distance(its.m_Bezier.xz, on.xz, out float t);
                        float3 ahead = math.normalizesafe(MathUtils.Tangent(its.m_Bezier, t));
                        if (d > best || math.dot(math.normalizesafe(ahead.xz), math.normalizesafe(heading.xz)) < math.cos(math.radians(SkiBusStationPlan.LaneTurn)))
                            continue;
                        best = d;
                        places.Lane[b] = lane;
                        places.SearchLane[b] = EntityManager.TryGetComponent(lane, out SlaveLane slave) && slave.m_MasterIndex < lanes.Length ? lanes[slave.m_MasterIndex].m_SubLane : lane;
                        places.LaneEdge[b] = nets[n].m_SubNet;
                        places.Curve[b] = t;
                        places.PullInM[b] = 0f;
                        places.Along[b] = quaternion.LookRotationSafe(ahead, math.up());
                        places.At[b] = MathUtils.Position(its.m_Bezier, t) - math.rotate(places.Along[b], middle);
                    }
                }
                if (places.Lane[b] == Entity.Null)
                {
                    if (++places.NoBays == 2)
                        Mod.Log.Info($"SkiBus [places] station {SkiLog.Ent(places.Building)}: no lane leads through bay {b + 1}, the buses use the street");
                    places.At[0] = places.Front;
                    return false;
                }
            }
            places.Count = SkiBusStationPlan.Bays.Length;
            places.NoBays = 0;
            return true;
        }

        /// <summary>The lot has a car entrance of its own: the game leads a bus there, and not to the front edge (PathfindTargetSeeker, 1.7.0f1).</summary>
        private bool HasRoadDoor(Entity building)
        {
            if (!EntityManager.TryGetBuffer(building, true, out DynamicBuffer<SpawnLocationElement> doors))
                return false;
            for (int i = 0; i < doors.Length; i++)
                if (EntityManager.TryGetComponent(doors[i].m_SpawnLocation, out Game.Objects.SpawnLocation door) && door.m_ConnectedLane1 != Entity.Null &&
                    EntityManager.TryGetComponent(doors[i].m_SpawnLocation, out PrefabRef its) && EntityManager.TryGetComponent(its.m_Prefab, out SpawnLocationData data) &&
                    data.m_ConnectionType == RouteConnectionType.Road && (data.m_RoadTypes & RoadTypes.Car) != 0)
                    return true;
            return false;
        }

        /// <summary>The places at the curb, along the car lane nearest the lot. A lane goes from crossing to crossing at most, so no bus stands on one, and
        /// cars drive it from 0 to 1.</summary>
        private void Measure(EndPlaces places)
        {
            if (!EntityManager.TryGetBuffer(places.Edge, true, out DynamicBuffer<Game.Net.SubLane> lanes) || !EntityManager.TryGetComponent(m_BusPrefab, out ObjectGeometryData bus))
                return;
            float best = float.PositiveInfinity, mid = 0f;
            Entity nearest = Entity.Null;
            Curve curve = default;
            for (int i = 0; i < lanes.Length; i++)
            {
                Entity lane = lanes[i].m_SubLane;
                if (EntityManager.HasComponent<MasterLane>(lane) || !CarryBus(lane) || !EntityManager.TryGetComponent(lane, out Curve its))
                    continue;
                float d = MathUtils.Distance(its.m_Bezier.xz, places.Front.xz, out float t);
                if (d >= best)
                    continue;
                best = d;
                mid = t;
                curve = its;
                nearest = lane;
            }
            if (!(best <= SkiBusPlaceRules.MostSideM) || !(curve.m_Length > 1f))
                return;
            places.Own = true;
            Entity search = nearest;
            if (EntityManager.TryGetComponent(nearest, out SlaveLane slave) && slave.m_MasterIndex < lanes.Length)
                search = lanes[slave.m_MasterIndex].m_SubLane;   // a road search knows only this one (PathfindTargetSeeker.AddLaneTarget)
            float busM = bus.m_Bounds.max.z - bus.m_Bounds.min.z, widthM = bus.m_Bounds.max.x - bus.m_Bounds.min.x, laneM = curve.m_Length;
            m_BusM = busM;
            float side = math.dot(RightOf(curve, mid), places.Front.xz - MathUtils.Position(curve.m_Bezier, mid).xz) < 0f ? -1f : 1f;
            int room = SkiBusPlaceRules.Along(mid * laneM, laneM, busM, m_AlongM);
            places.Count = 0;
            for (int i = 0; i < room; i++)
            {
                float t = m_AlongM[i] / laneM;
                float3 on = MathUtils.Position(curve.m_Bezier, t), ahead = math.normalizesafe(MathUtils.Tangent(curve.m_Bezier, t));
                float2 toCurb = RightOf(curve, t) * side;
                float curbM = CurbOf(places, lanes, nearest, on, ahead, toCurb, t, busM, laneM, out float height);
                quaternion along = quaternion.LookRotationSafe(ahead, math.up());
                float3 at = on;
                at.xz += toCurb * SkiBusPlaceRules.Side(curbM, widthM);
                at.y += height;
                at -= math.rotate(along, new float3((bus.m_Bounds.max.x + bus.m_Bounds.min.x) * 0.5f, 0f, (bus.m_Bounds.max.z + bus.m_Bounds.min.z) * 0.5f));
                bool free = true;
                for (int k = 0; k < places.Count; k++)   // a bent road
                    free &= !SkiBusPlaceRules.Overlap(math.distance(at.xz, places.At[k].xz), busM);
                if (!free)
                {
                    places.Curbs.RemoveAll(c => c.Place == places.Count);
                    continue;
                }
                places.At[places.Count] = at;
                places.Lane[places.Count] = nearest;
                places.SearchLane[places.Count] = search;
                places.LaneEdge[places.Count] = places.Edge;
                places.Curve[places.Count] = t;
                places.PullInM[places.Count] = math.min(SkiBusPlaceRules.PullInM, m_AlongM[i]);
                places.Along[places.Count++] = along;
            }
        }

        /// <summary>From the lane's middle to the curb beside a place: the far side of the parking lane there, else the side of the lane. The parking lanes
        /// that the bus covers go into the list of places.Curbs.</summary>
        private float CurbOf(EndPlaces places, DynamicBuffer<Game.Net.SubLane> lanes, Entity lane, float3 on, float3 ahead, float2 toCurb, float t, float busM, float laneM, out float height)
        {
            float half = busM * 0.5f + 0.5f, curb = 0f;
            height = 0f;
            for (int i = 0; i < lanes.Length; i++)
            {
                Entity parking = lanes[i].m_SubLane;
                if (!EntityManager.TryGetComponent(parking, out Game.Net.ParkingLane its) || (its.m_Flags & ParkingLaneFlags.VirtualLane) != 0 ||
                    !EntityManager.TryGetComponent(parking, out PrefabRef prefab) || !EntityManager.TryGetComponent(prefab.m_Prefab, out ParkingLaneData data) ||
                    (data.m_RoadTypes & RoadTypes.Car) == 0 || !EntityManager.TryGetComponent(parking, out Curve curve))
                    continue;
                MathUtils.Distance(curve.m_Bezier.xz, on.xz, out float beside);
                float3 there = MathUtils.Position(curve.m_Bezier, beside);
                float d = math.dot(there.xz - on.xz, toCurb);
                MathUtils.Distance(curve.m_Bezier.xz, on.xz + ahead.xz * half, out float front);
                MathUtils.Distance(curve.m_Bezier.xz, on.xz - ahead.xz * half, out float rear);
                if (d <= 0f || d > MostCurbM || !SkiBusPlaceRules.Covers(front, rear, curve.m_Length, 0.3f, out byte start, out byte end))
                    continue;
                float far = d + (data.m_SlotAngle > 0.25f ? data.m_SlotSize.y * math.sin(data.m_SlotAngle) : data.m_SlotSize.x) * 0.5f;
                if (far > curb)
                {
                    curb = far;
                    height = there.y - on.y;
                }
                SkiBusPlaceRules.Covers(t - half / laneM, t + half / laneM, laneM, 0f, out byte laneStart, out byte laneEnd);
                places.Curbs.Add(new Curb
                {
                    Lane = parking, Place = places.Count, At = (front + rear) * 0.5f, HalfM = half,
                    Keep = new LaneOverlap { m_Other = lane, m_ThisStart = start, m_ThisEnd = end, m_OtherStart = laneStart, m_OtherEnd = laneEnd },
                });
            }
            if (curb > 0f)
                return curb;
            return EntityManager.TryGetComponent(lane, out PrefabRef road) && EntityManager.TryGetComponent(road.m_Prefab, out NetLaneData width) ? width.m_Width * 0.5f : 1.5f;
        }

        private static float2 RightOf(in Curve curve, float t) => MathUtils.Right(math.normalizesafe(MathUtils.Tangent(curve.m_Bezier, t).xz));

        /// <summary>The first free place for <paramref name="bus"/> at this end: the lowest one, at a drop-off the highest (SkiBusStationPlan.PlaceAt). -1: none.</summary>
        private int FreePlace(Entity end, Coach bus, uint frame)
        {
            EndPlaces places = PlacesOf(end, frame);
            if (places == null)
                return 0;
            for (int k = 0; k < places.Count; k++)
            {
                int i = SkiBusStationPlan.PlaceAt(k, places.Count, atHill: places.Bays && !m_Stops.ContainsKey(end));
                if (IsFree(end, bus, i))
                    return i;
            }
            return -1;
        }

        private bool IsFree(Entity end, Coach bus, int place)
        {
            foreach (Coach other in m_Coaches.Values)
                if (other != bus && Holds(other, end, place))
                    return false;
            return true;
        }

        /// <summary>It stands on this place or drives to it, or to one of another building on the same curb that lies in it.</summary>
        private bool Holds(Coach bus, Entity end, int place)
        {
            if (bus.Removed || bus.Place < 0)
                return false;
            if (bus.Target == end)
                return bus.Place == place;
            return m_Places.TryGetValue(end, out EndPlaces places) && m_Places.TryGetValue(bus.Target, out EndPlaces others) && bus.Place < others.Count &&
                   AreOne(places, place, others, bus.Place);
        }

        private bool AreOne(EndPlaces places, int place, EndPlaces others, int other) =>
            places.Own && others.Own && places.Lane[place] == others.Lane[other] && SkiBusPlaceRules.Overlap(math.distance(places.At[place].xz, others.At[other].xz), m_BusM);

        /// <summary>The places at a stop that the buses of the other stops on the same curb leave to it.</summary>
        private int PlacesFor(Entity stop, uint frame)
        {
            EndPlaces places = PlacesOf(stop, frame);
            if (places == null)
                return 1;
            int free = 0;
            for (int i = 0; i < places.Count; i++)
            {
                bool taken = false;
                foreach (EndPlaces others in m_Places.Values)
                    for (int k = 0; others != places && k < math.min(others.Count, BusesAt(others)); k++)
                        taken |= AreOne(places, i, others, k);
                free += taken ? 0 : 1;
            }
            return free;
        }

        /// <summary>Every bus gets a place when it starts (SetOff). Here: the buses of a save, those that found none, and those whose place is another one
        /// now, because the building moved or the road piece changed. Who stands goes first: it takes the nearest place along the curb, or
        /// drives to one farther away. With none free it stays where it is (Stay), or the game would lead it onto the sidewalk.</summary>
        private void TendPlaces(uint frame, double hour)
        {
            m_Moved.Clear();
            foreach (Coach coach in m_Coaches.Values)
            {
                if (coach.Removed || coach.MissingSince != 0 || coach.Crashed)
                    continue;
                EndPlaces places = PlacesOf(coach.Target, frame);
                bool stands = coach.AtEnd || (coach.Row.LaneFlags & Game.Vehicles.CarLaneFlags.TransformTarget) != 0 && coach.Row.Lane == coach.Target;
                if (!stands || places == null)
                {
                    coach.Front = NoFront;
                    continue;
                }
                bool atCurb = places.Own, had = coach.Place >= 0 && !math.isnan(coach.Front.x);
                float far = !atCurb ? had ? math.distance(coach.Front.xz, places.Front.xz) : 0f
                    : coach.Place >= 0 && coach.Place < places.Count ? math.distance(coach.Row.At.xz, places.At[coach.Place].xz) : float.PositiveInfinity;
                if (!had)
                    coach.Front = places.Front;
                if (atCurb ? far > (coach.AtEnd ? OnPlaceM : SkiBusPlaceRules.MostPullM) : far > SkiBusPlaceRules.SlideM)
                {
                    m_Moved.Add(new KeyValuePair<Coach, bool>(coach, had));
                    coach.Place = -1;
                }
            }
            foreach (KeyValuePair<Coach, bool> moved in m_Moved)
            {
                Coach coach = moved.Key;
                EndPlaces places = PlacesOf(coach.Target, frame);
                int near = !places.Own ? -1 : NearestPlace(coach, places);
                if (near >= 0)
                {
                    foreach (Coach other in m_Coaches.Values)
                        if (other != coach && Holds(other, coach.Target, near))
                            other.Place = -1;   // it is on the road, and gets another one below
                    coach.Place = near;
                }
                else if (moved.Value && FreePlace(coach.Target, coach, frame) < 0)
                    Mod.Log.Info($"SkiBus [places] {Who(coach)}: its place at {SkiLog.Ent(coach.Target)} is gone and no other is free, it stays at {PlaceText(coach)} until it leaves");
                else if (moved.Value)
                {
                    Mod.Log.Info($"SkiBus [places] {Who(coach)}: its place at {SkiLog.Ent(coach.Target)} has moved, it stands at {PlaceText(coach)} and drives there");
                    coach.AtEnd = false;
                    coach.LeftMarker = Entity.Null;
                    coach.Stops++;
                    m_PeopleRead = false;
                    SetOff(coach, coach.Calls, frame, hour);
                    m_JobAgain.Add(coach.Vehicle);
                }
            }
            foreach (Coach coach in m_Coaches.Values)
            {
                if (coach.Removed || coach.MissingSince != 0)
                    continue;
                EndPlaces places = PlacesOf(coach.Target, frame);
                if (places == null)
                    coach.Place = 0;
                else if ((coach.Place < 0 || coach.Place >= places.Count) && !(coach.AtEnd && places.Own))
                    coach.Place = FreePlace(coach.Target, coach, frame);
            }
        }

        private static readonly float3 NoFront = new float3(float.NaN);

        /// <summary>The buses whose place has moved, and whether they had one before.</summary>
        private readonly List<KeyValuePair<Coach, bool>> m_Moved = new List<KeyValuePair<Coach, bool>>(SkiBusFleetRules.MaxBuses);

        /// <summary>The nearest place that a bus which stands can move over to. The one it stands on is its own, also when a bus on the road has it. -1: none.</summary>
        private int NearestPlace(Coach coach, EndPlaces places)
        {
            int near = -1;
            float best = places.Bays ? OnPlaceM : SkiBusPlaceRules.SlideM;   // between two bays there is a platform
            for (int i = 0; i < places.Count; i++)
            {
                float d = math.distance(coach.Row.At.xz, places.At[i].xz);
                if (d > best)
                    continue;
                bool free = true;
                foreach (Coach other in m_Coaches.Values)
                    free &= other == coach || !Holds(other, places.Building, i) || d <= OnPlaceM && !other.AtEnd;
                if (!free)
                    continue;
                best = d;
                near = i;
            }
            return near;
        }

        /// <summary>For the job: each bus with the place it drives to or stands on, and the one it left.</summary>
        private void GivePlaces(uint frame)
        {
            foreach (Coach coach in m_Coaches.Values)
            {
                if (coach.Removed)
                    continue;
                EndPlaces to = coach.Place >= 0 ? PlacesOf(coach.Target, frame) : null;
                bool own = to != null && to.Own && coach.Place < to.Count, stays = coach.AtEnd && coach.Place < 0;
                if (!own && !stays && coach.LeftMarker == Entity.Null)
                    continue;
                PlaceOrder order = own ? OrderOf(to, coach.Place) : default;
                order.LeftMarker = coach.LeftMarker;
                order.Stays = stays;
                m_JobPlaces.Add(coach.Vehicle, order);
            }
            GiveNewPlaces(frame);
        }

        private PlaceOrder OrderOf(EndPlaces places, int place)
        {
            float2 toCurb = MathUtils.Right(math.normalizesafe(math.forward(places.Along[place]).xz));
            return new PlaceOrder
            {
                Building = places.Building, Marker = MarkerOf(places, place), Edge = places.LaneEdge[place], At = places.At[place], Along = places.Along[place], PullInM = places.PullInM[place],
                ToCurb = toCurb * (math.dot(toCurb, places.Front.xz - places.At[place].xz) < 0f ? -1f : 1f),
            };
        }

        /// <summary>Where a road search to this building ends: the lane at its curb, so that a bus comes on the building's side of the road.</summary>
        private Entity SearchEndOf(Entity building, uint frame)
        {
            EndPlaces places = PlacesOf(building, frame);
            return places == null || !places.Own ? building : MarkerOf(places, 0);
        }

        /// <summary>Where the road of a new bus starts: in a free bay of a station, else in front of the building.</summary>
        private Entity SearchStartOf(Entity building, uint frame)
        {
            EndPlaces places = PlacesOf(building, frame);
            int bay = places == null || !places.Bays ? -1 : FreePlace(building, null, frame);
            return bay < 0 ? building : MarkerOf(places, bay);
        }

        private Entity MarkerOf(EndPlaces places, int place)
        {
            if (places.Marker[place] != Entity.Null)
                return places.Marker[place];
            using (var created = new NativeArray<Entity>(1, Allocator.Temp))
            {
                EntityManager.CreateEntity(m_PlaceArchetype, created);   // the single-entity overload needs ReadOnlySpan, absent from this target
                places.Marker[place] = created[0];
            }
            EntityManager.SetComponentData(places.Marker[place], new PrefabRef(m_BusPrefab));
            EntityManager.SetComponentData(places.Marker[place], new Owner(places.Building));
            SetMarker(places, place);
            return places.Marker[place];
        }

        /// <summary>What a road search finds at a marker. Nothing: it goes on to the Owner, the building.</summary>
        private static AccessLane MarkerLane(EndPlaces places, int place) => places.Own && place < places.Count ? new AccessLane(places.SearchLane[place], places.Curve[place]) : default;

        private void SetMarker(EndPlaces places, int place)
        {
            places.MarkerOn[place] = MarkerLane(places, place);
            bool own = places.MarkerOn[place].m_Lane != Entity.Null;
            EntityManager.SetComponentData(places.Marker[place], own ? new Transform(places.At[place], places.Along[place]) : new Transform(places.Front, quaternion.identity));
            EntityManager.SetComponentData(places.Marker[place], places.MarkerOn[place]);
        }

        /// <summary>The places of buildings that are gone. A bus that stands on one finds its lane again (the job's Obsolete).</summary>
        private void DropPlaces(bool all)
        {
            m_Gone.Clear();
            foreach (EndPlaces places in m_Places.Values)
                if (all || !Alive(places.Building))
                    m_Gone.Add(places.Building);
            foreach (Entity gone in m_Gone)
            {
                foreach (Entity marker in m_Places[gone].Marker)
                    if (marker != Entity.Null && EntityManager.Exists(marker))
                        EntityManager.DestroyEntity(marker);
                FreeCurbs(m_Places[gone]);
                m_Places.Remove(gone);
            }
            if (all)
                m_FreeCurbs.Clear();   // the next save makes its own lane overlaps
        }

        private void FreeCurbs(EndPlaces places)
        {
            foreach (Curb curb in places.Curbs)
                m_FreeCurbs.Add(new Curb { Lane = curb.Lane, Keep = curb.Keep, Free = true });
            places.Curbs.Clear();
            places.Held = 0;
        }

        /// <summary>How many places at this building the buses need: as many at a stop as it owns, one at a stop that rides along, and at a lodge as the stops own
        /// that go there. None for a stop that does not work or whose area is closed.</summary>
        private int BusesAt(EndPlaces places)
        {
            int buses = 0;
            foreach (Stop stop in m_Stops.Values)
                buses += stop.Working && (stop.AreaOpen || !stop.Known) && (stop.Entity == places.Building || stop.End == places.Building)
                    ? stop.Home != null && stop.Entity == places.Building ? 1 : stop.Buses : 0;
            return buses;
        }

        /// <summary>A curb is still kept free or not given back yet: the job must run, also when no stop works.</summary>
        private bool HoldsCurbs()
        {
            if (m_FreeCurbs.Count > 0)
                return true;
            foreach (EndPlaces places in m_Places.Values)
                if (places.Held != 0)
                    return true;
            return false;
        }

        /// <summary>The curbs that stay free of parked cars: for the buses the building needs, and under each bus that is there or on its way.</summary>
        private int CurbsOf(EndPlaces places)
        {
            int buses = BusesAt(places), held = 0;
            foreach (Curb curb in places.Curbs)
                held |= curb.Place < buses || !IsFree(places.Building, null, curb.Place) ? 1 << curb.Place : 0;
            return held;
        }

        /// <summary>For the job, at each change and now and then.</summary>
        private void GiveCurbs()
        {
            bool due = m_FreeCurbs.Count > 0 || m_Tick % CurbTicks == 1;
            foreach (EndPlaces places in m_Places.Values)
                due |= CurbsOf(places) != places.Held;
            if (!due)
                return;
            foreach (Curb free in m_FreeCurbs)
                m_JobCurbs.Add(free);
            m_FreeCurbs.Clear();
            foreach (EndPlaces places in m_Places.Values)
            {
                places.Held = CurbsOf(places);
                foreach (Curb curb in places.Curbs)
                {
                    Curb its = curb;
                    its.Free = (places.Held & 1 << curb.Place) == 0;
                    m_JobCurbs.Add(its);
                }
            }
        }

        private partial struct TendCoachesJob
        {
            private const float TickSeconds = 4f / 15f;   // CarMoveSystem's step

            /// <summary>It does not move in this step.</summary>
            private void Stay(Entity vehicle)
            {
                if (!Transforms.TryGetComponent(vehicle, out Transform at) || !Navigations.TryGetComponent(vehicle, out CarNavigation navigation))
                    return;
                navigation.m_TargetPosition = at.m_Position;
                navigation.m_TargetRotation = at.m_Rotation;
                navigation.m_MaxSpeed = 0f;
                Navigations[vehicle] = navigation;
            }

            /// <summary>The navigation has the end of the way in its list: the last lane, that lane's end once more (GroupTarget), and the building itself
            /// (CarNavigationSystem.FillNavigationPaths, 1.7.0f1). The bus leaves the lane before its place instead of in front of the building.
            /// True: the lane has changed.</summary>
            private bool PullOver(Entity vehicle, in PlaceOrder place, ref CarCurrentLane lane)
            {
                if (place.Marker == Entity.Null || !Ahead.TryGetBuffer(vehicle, out DynamicBuffer<CarNavigationLane> ahead) || ahead.Length == 0)
                    return false;
                int last = ahead.Length - 1;
                CarNavigationLane end = ahead[last];
                if (end.m_Lane != place.Building && end.m_Lane != place.Marker || (end.m_Flags & Game.Vehicles.CarLaneFlags.TransformTarget) == 0)
                    return false;
                end.m_Lane = place.Building;   // the marker when the answer of a search came within one tick, while it still was the target
                ahead[last] = end;
                int first = last;
                while (first > 0 && IsOn(ahead[first - 1].m_Lane, place.Edge))
                    first--;
                for (int i = last - 1; i >= first; i--)
                {
                    CarNavigationLane at = ahead[i];
                    float from = at.m_CurvePosition.x, to = at.m_CurvePosition.y;
                    bool again = (at.m_Flags & Game.Vehicles.CarLaneFlags.GroupTarget) != 0;   // the lane's end once more. Cars drive a lane from 0 to 1
                    if (again)
                        at.m_CurvePosition = PullInOn(at.m_Lane, place, 0f, 1f);
                    else
                        at.m_CurvePosition.y = PullInOn(at.m_Lane, place, from, from == to ? 1f : to);
                    ahead[i] = at;
                    if (!again)
                        return false;
                }
                if (first > 0 || (lane.m_LaneFlags & NoRoadLane) != 0 || !IsOn(lane.m_Lane, place.Edge) || lane.m_CurvePosition.x == lane.m_CurvePosition.z)
                    return false;
                lane.m_CurvePosition.z = PullInOn(lane.m_Lane, place, lane.m_CurvePosition.x, lane.m_CurvePosition.z);
                return true;
            }

            private float PullInOn(Entity lane, in PlaceOrder place, float from, float to)
            {
                Curve curve = Curves[lane];
                MathUtils.Distance(curve.m_Bezier.xz, place.At.xz, out float t);
                return SkiBusPlaceRules.PullIn(t, from, to, curve.m_Length, place.PullInM);
            }

            private bool IsOn(Entity lane, Entity edge) => Curves.HasComponent(lane) && Owners.TryGetComponent(lane, out Owner owner) && owner.m_Owner == edge;

            /// <summary>The last meters and the stand. The navigation drives to the building with the heading the bus came with. This writes the next step to the
            /// place over it: CarMoveSystem takes a target rotation as it is and moves straight to the target position. The bus has arrived when it
            /// stands in its pose, not when it is near the building. One that came against the traffic of the curb's lane keeps its direction.</summary>
            private void Pose(Entity vehicle, in PlaceOrder place, ref CarCurrentLane lane)
            {
                if (!Transforms.TryGetComponent(vehicle, out Transform at) || !Navigations.TryGetComponent(vehicle, out CarNavigation navigation))
                    return;
                float3 heading = math.forward(at.m_Rotation), ahead = math.forward(place.Along), curb = new float3(place.ToCurb.x, 0f, place.ToCurb.y);
                ahead *= math.dot(heading.xz, ahead.xz) < 0f ? -1f : 1f;
                float2 way = math.normalizesafe(ahead.xz), left = place.At.xz - at.m_Position.xz;
                var now = new SkiBusPlaceRules.Pose
                {
                    AheadM = math.dot(left, way), SideM = math.dot(left, place.ToCurb), Turn = math.atan2(math.dot(heading.xz, place.ToCurb), math.dot(heading.xz, way)),
                    Speed = Movings.TryGetComponent(vehicle, out Moving moving) ? math.length(moving.m_Velocity) : 0f,
                };
                SkiBusPlaceRules.Pose next = SkiBusPlaceRules.Next(now, place.PullInM, Bus.LengthM, Bus.Acceleration, Bus.Braking, TickSeconds);
                float3 to = place.At;
                to.xz -= way * next.AheadM + place.ToCurb * next.SideM;
                float far = math.length(left);
                to.y += far > 0.01f ? (at.m_Position.y - place.At.y) * math.saturate(math.length(new float2(next.AheadM, next.SideM)) / far) : 0f;
                navigation.m_TargetPosition = to;
                navigation.m_TargetRotation = quaternion.LookRotationSafe(ahead * math.cos(next.Turn) + curb * math.sin(next.Turn), math.up());
                navigation.m_MaxSpeed = math.distance(to, at.m_Position) / TickSeconds;
                Navigations[vehicle] = navigation;
                lane.m_LaneFlags = next.There ? lane.m_LaneFlags | Game.Vehicles.CarLaneFlags.EndReached : lane.m_LaneFlags & ~Game.Vehicles.CarLaneFlags.EndReached;
                Lanes[vehicle] = lane;
            }

            /// <summary>The curbs: no car parks where a lane overlap is (ParkingLaneDataSystem, VehicleUtils.FindFreeParkingSpace), and the game makes the
            /// overlaps new with the lanes and after a load, without ours. A car that stood there before gets another space, as when a road is
            /// rebuilt (FixParkingLocationSystem).</summary>
            private void TendCurbs()
            {
                for (int i = 0; i < Curbs.Length; i++)
                {
                    Entity lane = Curbs[i].Lane;
                    bool first = true;
                    for (int k = 0; k < i; k++)
                        first &= Curbs[k].Lane != lane;
                    if (!first || DeletedTags.HasComponent(lane) || !Overlaps.TryGetBuffer(lane, out DynamicBuffer<LaneOverlap> was))
                        continue;
                    var now = new NativeList<LaneOverlap>(was.Length + 4, Allocator.Temp);
                    for (int k = 0; k < was.Length; k++)
                        if (!IsOurs(lane, was[k]))
                            now.Add(was[k]);
                    for (int k = i; k < Curbs.Length; k++)
                        if (Curbs[k].Lane == lane && !Curbs[k].Free)
                        {
                            now.Add(Curbs[k].Keep);
                            ClearCurb(Curbs[k]);
                        }
                    now.Sort();
                    bool same = now.Length == was.Length;
                    for (int k = 0; same && k < now.Length; k++)
                        same = now[k].CompareTo(was[k]) == 0 && now[k].m_Other == was[k].m_Other;
                    if (!same)
                    {
                        Commands.SetBuffer<LaneOverlap>(lane).CopyFrom(now.AsArray());
                        Commands.AddComponent(lane, default(PathfindUpdated));   // its free space
                    }
                    now.Dispose();
                }
            }

            private bool IsOurs(Entity lane, in LaneOverlap overlap)
            {
                for (int i = 0; i < Curbs.Length; i++)
                    if (Curbs[i].Lane == lane && Curbs[i].Keep.m_Other == overlap.m_Other && Curbs[i].Keep.CompareTo(overlap) == 0 && overlap.m_Flags == 0)
                        return true;
                return false;
            }

            private void ClearCurb(in Curb curb)
            {
                if (!LaneObjects.TryGetBuffer(curb.Lane, out DynamicBuffer<LaneObject> there) || !Curves.TryGetComponent(curb.Lane, out Curve curve))
                    return;
                for (int i = 0; i < there.Length; i++)
                {
                    Entity car = there[i].m_LaneObject;
                    if (!Parked.HasComponent(car) || UnspawnedTags.HasComponent(car) || DeletedTags.HasComponent(car) ||
                        !PrefabRefs.TryGetComponent(car, out PrefabRef its) || !Geometries.TryGetComponent(its.m_Prefab, out ObjectGeometryData size) ||
                        math.abs(there[i].m_CurvePosition.x - curb.At) * curve.m_Length >= curb.HalfM + (size.m_Bounds.max.z - size.m_Bounds.min.z) * 0.5f)
                        continue;
                    if (Controllers.TryGetComponent(car, out Controller controller) && controller.m_Controller != Entity.Null)
                        car = controller.m_Controller;
                    Commands.AddComponent(car, new FixParkingLocation(Entity.Null, car));
                    Commands.AddComponent(car, default(Updated));
                }
            }
        }
    }
}
