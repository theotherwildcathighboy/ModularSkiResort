// SkiRiderSystem.BusBay: on the way up, a guest who comes to a Ski Bus Station on foot walks on to the bay of his bus. The game's own way ends in the
// nearest place to wait, which is the plaza at bay 1. For another bay the game's pathfinder looks for a way to the platform there, once per guest, on an
// entity of our own. Only a whole way that fits the guest's place replaces the rest of his. His Target stays the station. In every other case he keeps the
// way he has. The ways home do not come here. Nothing is saved. Main thread. Notes: EngineNotes/SkiRiderSystem.md.
// - BesideBus: who gets off at a station stands on the platform beside his bus.

using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Areas;
using Game.Citizens;
using Game.Common;
using Game.Creatures;
using Game.Net;
using Game.Objects;
using Game.Pathfind;
using Game.Routes;
using Game.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        /// <summary>Searches that start, and ways that are handed over, in one step. And the searches that may run at a time.</summary>
        private const int BayWaysPerStep = 2, BayWaysMost = 16;

        /// <summary>A search without an answer for this long is dropped (about 25 s of walking).</summary>
        private const uint BayWayFrames = 1500;

        /// <summary>A guest whose way cannot be changed now is looked at again after this.</summary>
        private const uint BayLookFrames = 64;

        /// <summary>A search for the way of one guest to the platform of his bus.</summary>
        private struct BayWay
        {
            public Entity Search, Creature, Citizen, Stop, Area;
            public uint Since;
            public int Bay;
        }

        /// <summary>What came of a way that was found. All but Led keep the way they had.</summary>
        private enum BayEnd { Led, Gone, OtherBay, NotWalking, NotOnIt, NotOnFoot, EndsElsewhere, Count }

        private static readonly string[] s_BayEnds =
        {
            "do", "are gone, or their station is", "had their bus in another bay by then", "no longer walked to the station", "were not on the new way when it came",
            "got a way that is not all on foot", "got a way that ends outside the platform",
        };

        private readonly List<BayWay> m_BayWays = new List<BayWay>(BayWaysMost);
        private PathfindSetupSystem m_BayPaths;
        private EntityArchetype m_BayArchetype;
        private uint m_BaySince;
        private int m_BayAsked, m_BayNone;   // for the log: searches, and those without a way
        private readonly int[] m_BayEnds = new int[(int)BayEnd.Count];
        private Entity m_BayPart;            // the last part of a way that was no walk

        private void ForgetBays()
        {
            foreach (BayWay way in m_BayWays)
                if (EntityManager.Exists(way.Search) && EntityManager.GetChunk(way.Search).Archetype == m_BayArchetype)   // after a load the number may belong to another entity
                    EntityManager.DestroyEntity(way.Search);   // perf-sync-ok: at a load
            m_BayWays.Clear();
            ForgetBayCounts();
        }

        private void ForgetBayCounts()
        {
            m_BayAsked = m_BayNone = 0;
            System.Array.Clear(m_BayEnds, 0, m_BayEnds.Length);
            m_BayPart = Entity.Null;
        }

        /// <summary>A guest near his stop who still walks: a search for him, when his bus is at a bay with a platform of its own.</summary>
        private void AskForBay(BusWalker w, Entity c, uint now, ref int asked)
        {
            if (w.Home || w.BayAsked || asked >= BayWaysPerStep || m_BayWays.Count >= BayWaysMost || (int)(now - w.BayLookAt) < 0)
                return;
            int bay = ViewOf(w.Stop).UpBay;
            if (bay <= 0)
                return;   // bay 1: his own way ends there
            w.BayLookAt = now + BayLookFrames;
            if (GroupLeaderOf(EntityManager, c) != c || !WalksToTheEnd(c, w.Stop, out _, out _))
                return;   // the others of a walking group follow their leader
            w.BayAsked = true;
            Entity area = PlatformOf(w.Stop, bay);
            DynamicBuffer<PathElement> his = EntityManager.GetBuffer<PathElement>(c, true);
            if (area == Entity.Null || IsIn(his[his.Length - 1].m_Target, area))
                return;   // the second: his own way ends there
            asked++;
            if (m_BayAsked++ == 0)
                m_BaySince = now;
            m_BayWays.Add(new BayWay { Search = SearchWay(c, area), Creature = c, Citizen = w.Citizen, Stop = w.Stop, Area = area, Since = now, Bay = bay });
        }

        /// <summary>On his own feet, on a whole way to this stop that has only walks left. Not: a car or a bus is still to come, or he is about to arrive.</summary>
        private bool WalksToTheEnd(Entity c, Entity stop, out HumanCurrentLane lane, out PathOwner owner)
        {
            EntityManager em = EntityManager;
            lane = default;
            owner = default;
            const PathFlags unsettled = PathFlags.Pending | PathFlags.Failed | PathFlags.Obsolete | PathFlags.Updated | PathFlags.Stuck | PathFlags.Divert | PathFlags.DivertObsolete;
            const CreatureLaneFlags elsewhere = CreatureLaneFlags.EndOfPath | CreatureLaneFlags.EndReached | CreatureLaneFlags.TransformTarget | CreatureLaneFlags.ParkingSpace |
                                                CreatureLaneFlags.Transport | CreatureLaneFlags.Taxi | CreatureLaneFlags.Action;
            if (em.HasComponent<CurrentVehicle>(c) || em.HasComponent<Divert>(c) || !em.TryGetComponent(c, out Target target) || target.m_Target != stop ||
                !em.TryGetComponent(c, out lane) || lane.m_Lane == Entity.Null || (lane.m_Flags & elsewhere) != 0 ||
                !em.TryGetComponent(c, out owner) || (owner.m_State & unsettled) != 0 ||
                !em.TryGetBuffer(c, true, out DynamicBuffer<PathElement> path) || owner.m_ElementIndex >= path.Length)
                return false;
            for (int i = owner.m_ElementIndex; i < path.Length; i++)
                if (path[i].m_Flags != 0 && path[i].m_Flags != PathElementFlags.Leader || !IsWalk(path[i].m_Target))
                    return false;
            return true;
        }

        /// <summary>A part of a way that people walk on, or an access mark between two of them. The mark itself is a part of the way (RoutesModifiedSystem.cs:163),
        /// and people pass over it (HumanNavigationSystem.cs:1168-1172, 1.7.0f1).</summary>
        private bool IsWalk(Entity part)
        {
            EntityManager em = EntityManager;
            if (!Live(part))
                return false;
            if (em.HasComponent<Game.Routes.TakeoffLocation>(part))
                return em.TryGetComponent(part, out Game.Prefabs.PrefabRef mark) && em.TryGetComponent(mark.m_Prefab, out Game.Prefabs.RouteConnectionData joins) &&
                       joins.m_AccessConnectionType == Game.Prefabs.RouteConnectionType.Pedestrian && joins.m_RouteConnectionType == Game.Prefabs.RouteConnectionType.Pedestrian;
            return em.HasComponent<Game.Net.PedestrianLane>(part) ||
                   em.TryGetComponent(part, out Game.Net.ConnectionLane link) && (link.m_Flags & (ConnectionLaneFlags.Pedestrian | ConnectionLaneFlags.Parking)) == ConnectionLaneFlags.Pedestrian;
        }

        private bool IsIn(Entity lane, Entity area) => EntityManager.TryGetComponent(lane, out Owner its) && its.m_Owner == area;

        /// <summary>The area of the station where people wait for a bus in this bay (SkiBusStationPlan.WaitAt). The order of the areas in the prefab is free.</summary>
        private Entity PlatformOf(Entity station, int bay)
        {
            EntityManager em = EntityManager;
            if (bay >= SkiBusStationPlan.Bays.Length || !em.TryGetComponent(station, out Transform at) || !em.TryGetBuffer(station, true, out DynamicBuffer<SubArea> areas))
                return Entity.Null;
            SkiBusStationPlan.WaitAt(bay, out float x, out float z);
            float2 here = (at.m_Position + math.rotate(at.m_Rotation, new float3(x, 0f, z))).xz;
            foreach (SubArea its in areas)
            {
                if (!Live(its.m_Area) || !em.HasComponent<HangaroundLocation>(its.m_Area) || !em.TryGetBuffer(its.m_Area, true, out DynamicBuffer<Game.Areas.Node> ring))
                    continue;
                bool inside = false;
                for (int i = 0, k = ring.Length - 1; i < ring.Length; k = i++)
                    inside ^= SkiBusStationPlan.Crosses(here.x, here.y, ring[k].m_Position.x, ring[k].m_Position.z, ring[i].m_Position.x, ring[i].m_Position.z);
                if (inside)
                    return its.m_Area;
            }
            return Entity.Null;
        }

        private int m_SteppedOff;

        /// <summary>For one who gets off his bus at this station: a place on the platform of the bay where the bus stands. It lies in a triangle of the area with a
        /// lane for people, because the game looks for his lane there (HumanNavigationHelpers.FindLaneIterator, 1.7.0f1). Null: no station, no bus in a bay,
        /// or no such place.</summary>
        private float3? BesideBus(Rider r, Entity station)
        {
            EntityManager em = EntityManager;
            if (m_Coaches == null || !Live(station) || !m_Coaches.StandsInBay(AnchorHost(r), station, out int bay) || !em.TryGetComponent(station, out Transform at))
                return null;
            Entity area = PlatformOf(station, bay);
            if (area == Entity.Null || !em.TryGetBuffer(area, true, out DynamicBuffer<Game.Areas.Node> ring) ||
                !em.TryGetBuffer(area, true, out DynamicBuffer<Game.Areas.Triangle> triangles) || !em.TryGetBuffer(area, true, out DynamicBuffer<Game.Net.SubLane> lanes))
                return null;
            SkiBusStationPlan.StepOff(bay, m_SteppedOff, out float x, out float z);
            float2 here = (at.m_Position + math.rotate(at.m_Rotation, new float3(x, 0f, z))).xz;
            foreach (Game.Areas.Triangle its in triangles)
            {
                Triangle3 triangle = AreaUtils.GetTriangle3(ring, its);
                if (!MathUtils.Intersect(triangle.xz, here, out float2 t))
                    continue;
                foreach (Game.Net.SubLane lane in lanes)
                    if (Live(lane.m_SubLane) && em.TryGetComponent(lane.m_SubLane, out Game.Net.ConnectionLane link) && (link.m_Flags & ConnectionLaneFlags.Pedestrian) != 0 &&
                        em.TryGetComponent(lane.m_SubLane, out Curve curve) &&
                        (MathUtils.Intersect(triangle.xz, curve.m_Bezier.a.xz, out float2 _) || MathUtils.Intersect(triangle.xz, curve.m_Bezier.d.xz, out float2 _)))
                    {
                        m_SteppedOff = (m_SteppedOff + 1) % SkiBusStationPlan.StepOffPlaces;
                        return MathUtils.Position(triangle, t);
                    }
            }
            return null;
        }

        /// <summary>From the lane he walks on to a place in this area (AreaPathfindSetup, 1.7.0f1). Its answer is on the entity.</summary>
        private Entity SearchWay(Entity creature, Entity area)
        {
            if (m_BayPaths == null)
            {
                m_BayPaths = World.GetOrCreateSystemManaged<PathfindSetupSystem>();
                // LivePath keeps the entity out of the save (SerializerSystem)
                m_BayArchetype = EntityManager.CreateArchetype(ComponentType.ReadWrite<PathInformation>(), ComponentType.ReadWrite<PathElement>(), ComponentType.ReadWrite<LivePath>());
            }
            Entity search;
            using (NativeArray<Entity> created = new NativeArray<Entity>(1, Allocator.Temp))
            {
                EntityManager.CreateEntity(m_BayArchetype, created);   // perf-sync-ok: at most BayWaysPerStep. The single-entity overload needs ReadOnlySpan, absent from this target
                search = created[0];
            }
            EntityManager.SetComponentData(search, new PathInformation { m_State = PathFlags.Pending });
            var parameters = new PathfindParameters
            {
                m_MaxSpeed = SkiLiftDayRules.WalkMps, m_WalkSpeed = SkiLiftDayRules.WalkMps, m_Methods = PathMethod.Pedestrian, m_Weights = new PathfindWeights(1f, 1f, 1f, 1f),
            };
            var from = new SetupQueueTarget { m_Type = SetupTargetType.CurrentLocation, m_Methods = PathMethod.Pedestrian, m_Entity = creature };
            var to = new SetupQueueTarget { m_Type = SetupTargetType.AreaLocation, m_Methods = PathMethod.Pedestrian, m_Entity = area };
            // 64: with less than 48 frames for the answer the game slows its clock down until it is there (SimulationSystem.cs:231-243, 1.7.0f1)
            m_BayPaths.GetQueue(this, 64).Enqueue(new SetupQueueItem(search, parameters, from, to));
            return search;
        }

        /// <summary>The answers of the searches. Every search ends here, and at most BayWaysPerStep guests get a new way in one step.</summary>
        private void ReadBayWays(uint now)
        {
            int led = 0;
            for (int i = m_BayWays.Count - 1; i >= 0 && led < BayWaysPerStep; i--)
            {
                BayWay way = m_BayWays[i];
                bool there = EntityManager.Exists(way.Search);
                PathInformation answer = there ? EntityManager.GetComponentData<PathInformation>(way.Search) : default;   // perf-sync-ok: at most 16 searches run
                if (there && (answer.m_State & PathFlags.Pending) != 0 && now - way.Since < BayWayFrames)
                    continue;
                if (!there || (answer.m_State & PathFlags.Pending) != 0 || answer.m_Origin == Entity.Null)
                    m_BayNone++;
                else
                {
                    BayEnd end = Lead(way);
                    m_BayEnds[(int)end]++;
                    led += end == BayEnd.Led ? 1 : 0;
                }
                if (there)
                    EntityManager.DestroyEntity(way.Search);   // perf-sync-ok: once per search
                m_BayWays.RemoveAt(i);
            }
            SayBays(now);
        }

        /// <summary>He goes on by the new way, from the lane he is on now. Else he keeps his own.</summary>
        private BayEnd Lead(in BayWay way)
        {
            EntityManager em = EntityManager;
            if (!Live(way.Creature) || !Live(way.Area) || !Live(way.Stop))
                return BayEnd.Gone;
            if (ViewOf(way.Stop).UpBay != way.Bay)
                return BayEnd.OtherBay;
            if (m_BusAboard.Contains(way.Citizen) || GroupLeaderOf(em, way.Creature) != way.Creature || !WalksToTheEnd(way.Creature, way.Stop, out HumanCurrentLane lane, out PathOwner owner))
                return BayEnd.NotWalking;
            var found = new NativeList<PathElement>(16, Allocator.Temp);
            try
            {
                DynamicBuffer<PathElement> all = em.GetBuffer<PathElement>(way.Search, true);
                bool on = false;
                for (int i = 0; i < all.Length; i++)
                {
                    PathElement e = all[i];
                    if (!IsWalk(e.m_Target))
                    {
                        m_BayPart = e.m_Target;
                        return BayEnd.NotOnFoot;
                    }
                    if (!on && e.m_Target != lane.m_Lane)
                        continue;
                    if (!on)
                        e.m_TargetDelta.x = lane.m_CurvePosition.y;   // where his step on this lane ends
                    on = true;
                    found.Add(e);
                }
                if (!on)
                    return BayEnd.NotOnIt;
                if (!IsIn(found[found.Length - 1].m_Target, way.Area))
                    return BayEnd.EndsElsewhere;
                DynamicBuffer<PathElement> his = em.GetBuffer<PathElement>(way.Creature);   // perf-sync-ok: at most BayWaysPerStep guests a step, once each
                his.Clear();
                his.AddRange(found.AsArray());
                owner.m_ElementIndex = 0;
                owner.m_State |= PathFlags.Updated;   // as after a search of the game: it looks at the way, and picks a random place in the area
                em.SetComponentData(way.Creature, owner);   // perf-sync-ok: the same guest
                return BayEnd.Led;
            }
            finally
            {
                found.Dispose();
            }
        }

        /// <summary>One line an hour for the searches of that hour.</summary>
        private void SayBays(uint now)
        {
            if (m_BayAsked == 0 || m_BayWays.Count > 0 || now - m_BaySince < SkiDayRules.FramesPerHour)
                return;
            var ends = new System.Text.StringBuilder();
            for (int i = 0; i < m_BayEnds.Length; i++)
                if (m_BayEnds[i] > 0 || i == (int)BayEnd.Led)
                    ends.Append(m_BayEnds[i]).Append(' ').Append(s_BayEnds[i]).Append(", ");
            Mod.Log.Info($"SkiBus [bay] {m_BayAsked} guests near a station were to walk on to the bay of their bus: {ends}{m_BayNone} got no way there. Those who do not walk on keep the way they had" +
                         (m_BayPart == Entity.Null ? "" : $". The last part of a way that was not on foot: {SkiLog.Ent(m_BayPart)}"));
            ForgetBayCounts();
        }
    }
}
