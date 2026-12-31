// SkiCoachSystem.NewBus: a new bus that begins at its stop, in a bay or at the curb, and the number of people that the game shows for a bus.
// When it begins there and when at the hill: SkiBusFleetRules.StartNow. It is made as it will stand (no Unspawned, no TripSource): the game
// leaves a vehicle on its Transform when CarCurrentLane is the building with TransformTarget (InitializeSystem, 1.7.0f1).
// The look for vehicles on that place needs the lanes' and the search tree's lists after the navigation, so a job of its own makes the bus, one
// bus a tick. The next tick knows of it (ReadStart), the one after that has the vehicle (ReadRows).
// Engine notes: EngineNotes/SkiCoachSystem.md

using Colossal.Collections;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Objects;
using Game.Pathfind;
using Game.Prefabs;
using Game.Vehicles;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Start = SkiResortMod.Systems.SkiBusFleetRules.Start;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCoachSystem
    {
        /// <summary>A place at the stop with traffic on it for this long, about half an hour: the bus begins at the hill, until midnight.</summary>
        private const uint StartWaitFrames = 5461;

        /// <summary>No look for this long: the bus was not needed any more, and its wait begins again.</summary>
        private const uint StartAgainFrames = 1024;

        private Game.Objects.SearchSystem m_ObjectSearch;
        private NativeArray<bool> m_JobMade;   // the last job made the bus of m_Starting
        private Stop m_Starting;
        private int m_StartPlace;
        private ushort[] m_Seeds = System.Array.Empty<ushort>();   // by the number of people aboard (SkiBusSeedRules)

        private void CreateStarts()
        {
            m_ObjectSearch = World.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();
            m_JobMade = new NativeArray<bool>(1, Allocator.Persistent);
            GetComponentLookup<Game.Net.Edge>(isReadOnly: true);   // FIRSTSYNC
        }

        /// <summary>The stop has places of its own, where a bus that is not on the road can begin.</summary>
        private bool BeginsHere(Stop stop, uint frame) =>
            stop.Home == null && !stop.FromHill && stop.InLodge < stop.Buses && PlacesOf(stop.Entity, frame) is EndPlaces places && places.Own;

        /// <summary>The stop owns more than are on the road: whether one is made now, and where.</summary>
        private Start NewBusAt(Stop stop, uint frame, double hour)
        {
            if (!stop.Known || stop.Spawned || stop.Home != null || IsUndecided(stop.Entity))
                return Start.None;
            ReadFleet(stop, frame);
            if (m_Fleet.Count >= stop.Buses)
                return Start.None;
            EndPlaces places = PlacesOf(stop.Entity, frame);
            if (places != null && !places.Bays && places.NoBays == 1 && !stop.FromHill)
                return Start.None;   // a new station: the game has not made its lanes yet
            PeopleOf(stop, out SkiBusRideRules.People people, out SkiBusRideRules.Home home);
            bool free = FreePlace(stop.Entity, null, frame) >= 0;
            return SkiBusFleetRules.StartNow(stop.Day, stop.Times, hour, stop.RanUp, people, home, m_Fleet, math.min(stop.InLodge, stop.Buses - m_Fleet.Count), free,
                free && !stop.FromHill && places != null && places.Own);
        }

        /// <summary>The stop that has its turn: one a tick, the one that has waited longest since its last look.</summary>
        private void ScheduleStart()
        {
            uint frame = m_SimulationSystem.frameIndex;
            EndPlaces places = m_Starting == null ? null : PlacesOf(m_Starting.Entity, frame);
            int place = places == null || !places.Own ? -1 : FreePlace(m_Starting.Entity, null, frame);   // a bus may have taken it in this tick
            if (place < 0 || !EntityManager.TryGetComponent(m_BusPrefab, out ObjectGeometryData body))
            {
                m_Starting = null;
                return;
            }
            if (m_Starting.StartSince == 0 || frame - m_Starting.StartTried > StartAgainFrames)
                m_Starting.StartSince = math.max(1u, frame);
            m_Starting.StartTried = frame;
            m_StartPlace = place;
            m_JobMade[0] = false;
            NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = m_ObjectSearch.GetMovingSearchTree(readOnly: true, out JobHandle treeReady);
            m_JobHandle = new MakeBusJob
            {
                Stop = m_Starting.Entity, Piece = places.LaneEdge[place], BusPrefab = m_BusPrefab, At = new Transform(places.At[place], places.Along[place]), Bounds = body.m_Bounds,
                Archetype = EntityManager.GetComponentData<ObjectData>(m_BusPrefab).m_Archetype, Seed = new PseudoRandomSeed(SeedOf(0)), Color = new Game.Routes.Color(CoachColor),
                Tree = tree, Made = m_JobMade, Commands = m_Barrier.CreateCommandBuffer(),
                Edges = GetComponentLookup<Game.Net.Edge>(isReadOnly: true),
                SubLanes = GetBufferLookup<Game.Net.SubLane>(isReadOnly: true),
                LaneObjects = GetBufferLookup<LaneObject>(isReadOnly: true),
                Lanes = GetComponentLookup<CarCurrentLane>(isReadOnly: true),
                Parked = GetComponentLookup<ParkedCar>(isReadOnly: true),
                Controllers = GetComponentLookup<Controller>(isReadOnly: true),
                Transforms = GetComponentLookup<Transform>(isReadOnly: true),
                PrefabRefs = GetComponentLookup<PrefabRef>(isReadOnly: true),
                Geometries = GetComponentLookup<ObjectGeometryData>(isReadOnly: true),
            }.Schedule(JobHandle.CombineDependencies(Dependency, treeReady));
            m_ObjectSearch.AddMovingSearchTreeReader(m_JobHandle);
            m_Barrier.AddJobHandleForProducer(m_JobHandle);
            Dependency = m_JobHandle;
        }

        /// <summary>What the last tick's job made of it.</summary>
        private void ReadStart(uint frame)
        {
            Stop stop = m_Starting;
            m_Starting = null;
            if (stop == null)
                return;
            if (!m_JobMade[0])
            {
                stop.FromHill = frame - stop.StartSince >= StartWaitFrames;
                if (stop.FromHill)
                    Mod.Log.Info($"Coach [spawn] stop {SkiLog.Ent(stop.Entity)}: vehicles have stood on its free place for {StartWaitFrames / SkiDayRules.FramesPerHour:F1} h, its new bus begins at the hill");
                return;
            }
            stop.StartSince = 0;
            stop.Spawned = true;
            stop.NewAt = m_StartPlace;
            stop.RetryFrame = frame + SpawnGuardFrames;
            m_Spawns++;
            Mod.Log.Info($"Coach [spawn] stop {SkiLog.Ent(stop.Entity)}: {SkiBusRideRules.Clock(SkiDayRules.HourOf(m_Time.normalizedTime))} at the stop, place {m_StartPlace + 1}; {PlanText(stop)}; spawn {m_Spawns} since the load");
        }

        /// <summary>The place of a bus that the job makes or sees for the first time, under its stop: its own entity is not known yet.</summary>
        private void GiveNewPlaces(uint frame)
        {
            foreach (Stop stop in m_Stops.Values)
                if (stop.Spawned && stop.NewAt >= 0 && PlacesOf(stop.Entity, frame) is EndPlaces places && places.Own && stop.NewAt < places.Count)
                    m_JobPlaces.Add(stop.Entity, OrderOf(places, stop.NewAt));
        }

        // ---------------------------------------------------------------- the people that the game shows

        private ushort SeedOf(int people) => m_Seeds.Length == 0 ? (ushort)0 : m_Seeds[math.clamp(people, 0, m_Seeds.Length - 1)];

        /// <summary>The vehicle panel and the lit windows show the number of people aboard: written when it changes.</summary>
        private void TellGame()
        {
            foreach (Coach coach in m_Coaches.Values)
            {
                m_Loads.TryGetValue(coach.Vehicle, out int2 load);
                int people = load.x + load.y;
                if (coach.Shown == people || coach.Removed || !Alive(coach.Vehicle) || !EntityManager.HasComponent<PseudoRandomSeed>(coach.Vehicle))
                    continue;
                coach.Shown = people;
                m_Barrier.CreateCommandBuffer().SetComponent(coach.Vehicle, new PseudoRandomSeed(SeedOf(people)));
            }
        }

        /// <summary>What every new bus has, wherever it begins.</summary>
        private static Entity Make(EntityCommandBuffer commands, EntityArchetype archetype, Entity prefab, Entity stop, Transform at, PseudoRandomSeed seed, Game.Routes.Color color)
        {
            Entity bus = commands.CreateEntity(archetype);
            commands.SetComponent(bus, at);
            commands.SetComponent(bus, new PrefabRef(prefab));
            commands.SetComponent(bus, seed);
            commands.SetComponent(bus, new Game.Vehicles.PublicTransport { m_State = PublicTransportFlags.DummyTraffic });
            commands.SetComponent(bus, new Target(stop));
            commands.AddComponent(bus, new Owner(stop));
            commands.AddComponent(bus, default(PassengerTransport));
            commands.AddComponent(bus, color);
            return bus;
        }

        /// <summary>Makes the bus on its place, when no vehicle is there.</summary>
        [BurstCompile]
        private struct MakeBusJob : IJob
        {
            public Entity Stop, Piece, BusPrefab;   // Piece: the net piece of the lane at the place
            public Transform At;
            public Bounds3 Bounds;
            public EntityArchetype Archetype;
            public PseudoRandomSeed Seed;
            public Game.Routes.Color Color;
            [ReadOnly] public NativeQuadTree<Entity, QuadTreeBoundsXZ> Tree;
            [ReadOnly] public ComponentLookup<Game.Net.Edge> Edges;
            [ReadOnly] public BufferLookup<Game.Net.SubLane> SubLanes;
            [ReadOnly] public BufferLookup<LaneObject> LaneObjects;
            [ReadOnly] public ComponentLookup<CarCurrentLane> Lanes;
            [ReadOnly] public ComponentLookup<ParkedCar> Parked;
            [ReadOnly] public ComponentLookup<Controller> Controllers;
            [ReadOnly] public ComponentLookup<Transform> Transforms;
            [ReadOnly] public ComponentLookup<PrefabRef> PrefabRefs;
            [ReadOnly] public ComponentLookup<ObjectGeometryData> Geometries;
            public NativeArray<bool> Made;
            public EntityCommandBuffer Commands;

            public void Execute()
            {
                SkiBusPlaceRules.Body its = BodyOf(At, Bounds);
                // those on the lanes of this piece of road and of its two ends, and the others, which stand beside a road or change lanes
                bool free = IsClear(Piece, its);
                if (free && Edges.TryGetComponent(Piece, out Game.Net.Edge edge))
                    free = IsClear(edge.m_Start, its) && IsClear(edge.m_End, its);
                var near = new NativeList<Entity>(16, Allocator.Temp);
                var it = new XzBoxCollector(new Bounds2(At.m_Position.xz - its.HalfM, At.m_Position.xz + its.HalfM), near);
                Tree.Iterate(ref it);
                for (int i = 0; free && i < near.Length; i++)
                    free = !Touches(near[i], its);
                near.Dispose();
                if (!free)
                    return;
                Entity bus = Make(Commands, Archetype, BusPrefab, Stop, At, Seed, Color);
                Commands.SetComponent(bus, new CarCurrentLane { m_Lane = Stop, m_LaneFlags = Game.Vehicles.CarLaneFlags.TransformTarget | Game.Vehicles.CarLaneFlags.EndReached });
                Made[0] = true;
            }

            private bool IsClear(Entity net, in SkiBusPlaceRules.Body its)
            {
                if (!SubLanes.TryGetBuffer(net, out DynamicBuffer<Game.Net.SubLane> lanes))
                    return true;
                for (int i = 0; i < lanes.Length; i++)
                    if (LaneObjects.TryGetBuffer(lanes[i].m_SubLane, out DynamicBuffer<LaneObject> there))
                        for (int k = 0; k < there.Length; k++)
                            if (Touches(there[k].m_LaneObject, its))
                                return false;
                return true;
            }

            /// <summary>A vehicle, not a person, and it is where the bus would be.</summary>
            private bool Touches(Entity other, in SkiBusPlaceRules.Body its) =>
                (Lanes.HasComponent(other) || Parked.HasComponent(other) || Controllers.HasComponent(other)) && Transforms.TryGetComponent(other, out Transform at) &&
                PrefabRefs.TryGetComponent(other, out PrefabRef prefab) && Geometries.TryGetComponent(prefab.m_Prefab, out ObjectGeometryData size) &&
                SkiBusPlaceRules.Touch(its, BodyOf(at, size.m_Bounds));

            private static SkiBusPlaceRules.Body BodyOf(in Transform at, in Bounds3 size)
            {
                float3 middle = at.m_Position + math.rotate(at.m_Rotation, (size.min + size.max) * 0.5f);
                float2 ahead = math.normalizesafe(math.forward(at.m_Rotation).xz, new float2(0f, 1f));
                return new SkiBusPlaceRules.Body { X = middle.x, Y = middle.y, Z = middle.z, AheadX = ahead.x, AheadZ = ahead.y, HalfM = (size.max.z - size.min.z) * 0.5f, HalfWideM = (size.max.x - size.min.x) * 0.5f };
            }
        }
    }
}
