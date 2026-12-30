// SkiCoachSystem.Places: where the buses stand when a stop owns more than one (SkiBusPlaceRules). The game knows one place at a building, the middle
// of the lot's front edge, and every vehicle that comes stands there, one inside the other. So the places 1 and up are entities of our own
// beside the same road piece, and the job puts one into the end of a bus's way instead of the building.
// Such an entity has a Transform (the navigation drives there), the bus's PrefabRef (no BuildingData: the place is its Transform) and the building
// as Owner (a road search that starts there starts at the building). LivePath keeps it out of the save: a bus saved on one finds its lane again
// after the load and comes back. Place 0 stays the game's. Main thread, but for the job's part. Engine notes: EngineNotes/SkiCoachSystem.md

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
        /// <summary>Elapsed frames before the road piece of an end is measured again. A new road edge or a moved building is seen at once.</summary>
        private const uint PlacesRefreshFrames = 16384;

        /// <summary>A bus this near to a place stands on it.</summary>
        private const float OnPlaceM = 4f;

        /// <summary>The places at one building, for every stop whose buses go there.</summary>
        private sealed class EndPlaces
        {
            public Entity Building, Edge;
            public uint Frame;
            public int Count;
            public readonly float3[] At = new float3[SkiBusFleetRules.MaxBuses];
            public readonly quaternion[] Along = new quaternion[SkiBusFleetRules.MaxBuses];
            public readonly Entity[] Marker = new Entity[SkiBusFleetRules.MaxBuses];
        }

        /// <summary>What the job needs to bring a bus to its place, and off the last one.</summary>
        private struct PlaceOrder
        {
            public Entity Building, Marker, Edge;   // Marker Null: it goes to the building's own place
            public float3 At;
            public Entity LeftEdge;                 // Null: it left a building's own place
            public float3 LeftAt;
        }

        private readonly Dictionary<Entity, EndPlaces> m_Places = new Dictionary<Entity, EndPlaces>(4);
        private readonly float[] m_AlongM = new float[SkiBusFleetRules.MaxBuses - 1];
        private EntityArchetype m_PlaceArchetype;
        private ComponentLookup<Transform> m_TransformRO;
        private NativeParallelHashMap<Entity, PlaceOrder> m_JobPlaces;

        private void CreatePlaces()
        {
            // the first take of a type in an update waits for every job that uses it (FIRSTSYNC)
            GetComponentLookup<Owner>(isReadOnly: true);
            GetComponentLookup<Game.Objects.SpawnLocation>(isReadOnly: true);
            GetComponentLookup<MasterLane>(isReadOnly: true);
            GetBufferLookup<SpawnLocationElement>(isReadOnly: true);
            GetBufferLookup<Game.Net.SubLane>(isReadOnly: true);
            m_TransformRO = GetComponentLookup<Transform>(isReadOnly: true);
            m_PlaceArchetype = EntityManager.CreateArchetype(ComponentType.ReadWrite<Transform>(), ComponentType.ReadWrite<PrefabRef>(),
                ComponentType.ReadWrite<Owner>(), ComponentType.ReadWrite<LivePath>());
            m_JobPlaces = new NativeParallelHashMap<Entity, PlaceOrder>(8, Allocator.Persistent);
        }

        /// <summary>The places at this building as they are now. Null: a road end, where a bus only turns around.</summary>
        private EndPlaces PlacesOf(Entity building, uint frame)
        {
            // a building's own parts: no simulation job writes them, so the read-only lookups wait for none
            m_BuildingRO.Update(this);
            m_TransformRO.Update(this);
            if (!Alive(building) || !m_TransformRO.TryGetComponent(building, out Transform at))
                return null;
            Entity edge = m_BuildingRO.TryGetComponent(building, out Building its) && Alive(its.m_RoadEdge) ? its.m_RoadEdge : Entity.Null;
            if (!m_Places.TryGetValue(building, out EndPlaces places))
                m_Places[building] = places = new EndPlaces { Building = building };
            float3 front = EntityManager.TryGetComponent(building, out PrefabRef prefab) && EntityManager.TryGetComponent(prefab.m_Prefab, out BuildingData data)
                ? BuildingUtils.CalculateFrontPosition(at, data.m_LotSize.y) : at.m_Position;
            if (places.Count > 0 && places.Edge == edge && places.At[0].Equals(front) && frame - places.Frame < PlacesRefreshFrames)
                return places;
            int was = places.Count;
            var old = (float3[])places.At.Clone();
            places.Edge = edge;
            places.Frame = frame;
            places.At[0] = front;
            places.Count = 1;
            if (edge != Entity.Null && !HasRoadDoor(building))
                Measure(places);
            for (int i = 1; i < places.Count; i++)
                if (places.Marker[i] != Entity.Null && !places.At[i].Equals(old[i]))
                    EntityManager.SetComponentData(places.Marker[i], new Transform(places.At[i], places.Along[i]));
            if (places.Count != was)
                Mod.Log.Info($"SkiBus [places] {SkiLog.Ent(building)}: room for {places.Count} bus(es) beside road {SkiLog.Ent(edge)}");
            return places;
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

        /// <summary>The places 1 and up, along the car lane nearest the lot. A lane goes from crossing to crossing at most, so no bus stands on one.</summary>
        private void Measure(EndPlaces places)
        {
            if (!EntityManager.TryGetBuffer(places.Edge, true, out DynamicBuffer<Game.Net.SubLane> lanes) || !EntityManager.TryGetComponent(m_BusPrefab, out ObjectGeometryData bus))
                return;
            float3 front = places.At[0];
            float best = float.PositiveInfinity, mid = 0f;
            Curve curve = default;
            for (int i = 0; i < lanes.Length; i++)
            {
                Entity lane = lanes[i].m_SubLane;
                if (EntityManager.HasComponent<MasterLane>(lane) || !CarryBus(lane) || !EntityManager.TryGetComponent(lane, out Curve its))
                    continue;
                float d = MathUtils.Distance(its.m_Bezier.xz, front.xz, out float t);
                if (d >= best)
                    continue;
                best = d;
                mid = t;
                curve = its;
            }
            if (!(best <= SkiBusPlaceRules.MostSideM))
                return;
            float busM = bus.m_Bounds.max.z - bus.m_Bounds.min.z, laneM = curve.m_Length;
            float3 beside = MathUtils.Position(curve.m_Bezier, mid);
            float side = math.sign(math.dot(RightOf(curve, mid), front.xz - beside.xz)) * SkiBusPlaceRules.Side(best, bus.m_Bounds.max.x - bus.m_Bounds.min.x);
            int room = SkiBusPlaceRules.Along(mid * laneM, laneM, busM, m_AlongM);
            for (int i = 1; i < room; i++)
            {
                float t = m_AlongM[i - 1] / laneM;
                float3 at = MathUtils.Position(curve.m_Bezier, t);
                at.xz += RightOf(curve, t) * side;
                at.y += front.y - beside.y;
                bool free = true;
                for (int k = 0; k < places.Count; k++)   // a bent road
                    free &= math.distance(at.xz, places.At[k].xz) > busM + 0.5f;
                if (!free)
                    continue;
                places.At[places.Count] = at;
                places.Along[places.Count++] = quaternion.LookRotationSafe(MathUtils.Tangent(curve.m_Bezier, t), math.up());
            }
        }

        private static float2 RightOf(in Curve curve, float t) => MathUtils.Right(math.normalizesafe(MathUtils.Tangent(curve.m_Bezier, t).xz));

        /// <summary>The lowest free place for <paramref name="bus"/> at this end. -1: none.</summary>
        private int FreePlace(Entity end, Coach bus, uint frame)
        {
            EndPlaces places = PlacesOf(end, frame);
            if (places == null)
                return 0;
            for (int i = 0; i < places.Count; i++)
                if (IsFree(end, bus, i))
                    return i;
            return -1;
        }

        private bool IsFree(Entity end, Coach bus, int place)
        {
            foreach (Coach other in m_Coaches.Values)
                if (other != bus && !other.Removed && other.Target == end && other.Place == place)
                    return false;
            return true;
        }

        /// <summary>Every bus gets a place when it starts (Drive). Here: the buses of a save, those that found none, and those whose road piece has become
        /// shorter. Who stands goes first.</summary>
        private void TendPlaces(uint frame)
        {
            for (int pass = 0; pass < 2; pass++)
                foreach (Coach coach in m_Coaches.Values)
                {
                    if (coach.Removed || coach.MissingSince != 0 || coach.AtEnd != (pass == 0))
                        continue;
                    EndPlaces places = PlacesOf(coach.Target, frame);
                    if (places == null)
                    {
                        coach.Place = 0;
                        continue;
                    }
                    if (coach.AtEnd)
                    {
                        // it stands on the building's own place although another one is its: too short a way for the job's edit, or none was free
                        int on = -1;
                        for (int i = places.Count - 1; i >= 0; i--)
                            on = math.distance(coach.Row.At.xz, places.At[i].xz) < OnPlaceM && IsFree(coach.Target, coach, i) ? i : on;
                        coach.Place = on >= 0 ? on : coach.Place == NoPlaceYet ? FreePlace(coach.Target, coach, frame) : coach.Place;
                    }
                    else if (coach.Place < 0 || coach.Place >= places.Count)
                        coach.Place = FreePlace(coach.Target, coach, frame);
                }
        }

        /// <summary>For the job: each bus on the road with the place it drives to and the one it left.</summary>
        private void GivePlaces(uint frame)
        {
            m_JobPlaces.Clear();
            foreach (Coach coach in m_Coaches.Values)
            {
                if (coach.Removed || coach.AtEnd || !coach.CanDrive && coach.WreckSince == 0)
                    continue;
                EndPlaces to = coach.Place > 0 ? PlacesOf(coach.Target, frame) : null;
                bool own = to != null && coach.Place < to.Count;
                if (!own && coach.LeftEdge == Entity.Null)
                    continue;
                var order = new PlaceOrder { LeftEdge = coach.LeftEdge, LeftAt = coach.LeftAt };
                if (own)
                {
                    order.Building = to.Building;
                    order.Marker = MarkerOf(to, coach.Place);
                    order.Edge = to.Edge;
                    order.At = to.At[coach.Place];
                }
                m_JobPlaces.Add(coach.Vehicle, order);
            }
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
            EntityManager.SetComponentData(places.Marker[place], new Transform(places.At[place], places.Along[place]));
            EntityManager.SetComponentData(places.Marker[place], new PrefabRef(m_BusPrefab));
            EntityManager.SetComponentData(places.Marker[place], new Owner(places.Building));
            return places.Marker[place];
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
                m_Places.Remove(gone);
            }
        }

        private partial struct TendCoachesJob
        {
            /// <summary>The navigation has the end of the way in its list: the last lane, that lane's end once more (GroupTarget), and the building itself
            /// (CarNavigationSystem.FillNavigationPaths, 1.7.0f1). The place takes the building's position in it, and the bus leaves the lane before the
            /// place instead of in front of the building. Once per ride: the building is not in the list after that. True: the lane has changed.</summary>
            private bool PullOver(Entity vehicle, in PlaceOrder place, ref CarCurrentLane lane)
            {
                if (place.Marker == Entity.Null || !Ahead.TryGetBuffer(vehicle, out DynamicBuffer<CarNavigationLane> ahead) || ahead.Length == 0)
                    return false;
                int last = ahead.Length - 1;
                CarNavigationLane end = ahead[last];
                if (end.m_Lane != place.Building || (end.m_Flags & Game.Vehicles.CarLaneFlags.TransformTarget) == 0)
                    return false;
                end.m_Lane = place.Marker;
                ahead[last] = end;
                int first = last;
                while (first > 0 && IsOn(ahead[first - 1].m_Lane, place.Edge))
                    first--;
                for (int i = last - 1; i >= first; i--)
                {
                    CarNavigationLane at = ahead[i];
                    float from = at.m_CurvePosition.x, to = at.m_CurvePosition.y;
                    if (from == to)   // the lane's end once more. Cars drive a lane from 0 to 1
                    {
                        at.m_CurvePosition = PullInOn(at.m_Lane, place.At, 0f, 1f);
                        ahead[i] = at;
                        continue;
                    }
                    at.m_CurvePosition.y = PullInOn(at.m_Lane, place.At, from, to);
                    ahead[i] = at;
                    return false;
                }
                if (first > 0 || (lane.m_LaneFlags & NoRoadLane) != 0 || !IsOn(lane.m_Lane, place.Edge) || lane.m_CurvePosition.x == lane.m_CurvePosition.z)
                    return false;
                lane.m_CurvePosition.z = PullInOn(lane.m_Lane, place.At, lane.m_CurvePosition.x, lane.m_CurvePosition.z);
                return true;
            }

            /// <summary>Every road search from a building starts in front of it. A bus that stood ahead of there would turn back for that point, so its lane
            /// begins beside it.</summary>
            private bool PullOut(Entity vehicle, in PlaceOrder place, ref CarCurrentLane lane)
            {
                if (place.LeftEdge == Entity.Null || (lane.m_LaneFlags & NoRoadLane) != 0 || !IsOn(lane.m_Lane, place.LeftEdge) ||
                    !Transforms.TryGetComponent(vehicle, out Transform at) || math.distance(at.m_Position.xz, place.LeftAt.xz) > OnPlaceM)
                    return false;
                float from = lane.m_CurvePosition.x, to = lane.m_CurvePosition.z;
                MathUtils.Distance(Curves[lane.m_Lane].m_Bezier.xz, at.m_Position.xz, out float beside);
                float start = to > from ? math.clamp(beside, from, to) : math.clamp(beside, to, from);
                if (start == from)
                    return false;
                lane.m_CurvePosition.xy = start;
                return true;
            }

            private float PullInOn(Entity lane, float3 place, float from, float to)
            {
                Curve curve = Curves[lane];
                MathUtils.Distance(curve.m_Bezier.xz, place.xz, out float t);
                return SkiBusPlaceRules.PullIn(t, from, to, curve.m_Length);
            }

            private bool IsOn(Entity lane, Entity edge) => Curves.HasComponent(lane) && Owners.TryGetComponent(lane, out Owner owner) && owner.m_Owner == edge;
        }
    }
}
