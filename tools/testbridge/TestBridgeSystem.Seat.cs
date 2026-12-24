// Synthetic custody riders for the 1.1 test rounds (R0b, docs/research/1.1/PLAN-1.1.md). Dev bridge code, never player code.
// Ported from the skier ride spike: the seat write is vanilla's ride-passenger primitive (AmusementRideOnboardingSystem.cs:390-427,
// 1.7.0f1), the walker leaves its lane buffer OR the moving tree as vanilla boarding does (ResidentAISystem.cs:4098-4104), and the
// release is AmusementRideDeletedBuildingCleanupSystem.DetachOccupant. Never delete a seated creature while its vehicle exists.
//
// Op {op:"seat", action:...}:
//   seat    {n, on:"chairs" (default) | "anchors" | "skis", perCarrier (chairs 4, cabins 8), perAnchor (16), at:[x, z], walkers (true), spawn (true),
//           mark (true)}. Riders are outdoor walkers first, then (spawn) residents made for citizens who are inside a building, the way
//           ObjectEmergeSystem.SpawnResident does it. chairs fills the riding carriers one seat per pass; anchors and skis spawn
//           invisible tagged objects (a grip prefab) near `at`, or near the lowest carrier of each lift.
//   read    custody riders in the world by vehicle kind, plus the held list: vanished (the game removed the citizen) and gaps
//           (a held rider without a live tagged vehicle).
//   release releases every custody rider on one of our vehicles (found by a world scan, so it works after a load) and deletes the
//           spawned anchors / carriers.
//   cycle   {n, after (sim frames, 0 = same frame), cycles (1), plus the seat args}: release every custody rider, then seat n again `after`
//           sim frames later, `cycles` times (R1 crash lead: a release followed closely by a reseat). The result and read carry the log.
//   gear    {prefab, per (2)}: a perf stand-in for skier gear, `per` static objects of any prefab at each custody rider. They do
//           not follow the rider (draw cost only). Without prefab: deletes them. release deletes them too; never save with gear on.
// Op {op:"fixture", action:"register" | "spawn" {n (200), at}}: register clones a grip prefab at run time as SkiFixtureCarrier; spawn
// puts one rider on each of n such carriers. A save made then, loaded without register, holds carriers whose prefab is missing (the
// stand-in for 1.1 carriers in 1.0.6). Both ops add SkiCustodyVehicle to the vehicle when the loaded mod has that type.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Colossal.Collections;
using Game;
using Game.Citizens;
using Game.Common;
using Game.Creatures;
using Game.Net;
using Game.Objects;
using Game.Pathfind;
using Game.Prefabs;
using Game.Rendering;
using Game.Vehicles;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using OTransform = Game.Objects.Transform;

namespace SkiTestBridge
{
    public partial class TestBridgeSystem
    {
        private const string kFixtureName = "SkiFixtureCarrier";
        private const string kCustodyType = "SkiResortMod.Systems.SkiCustodyVehicle";
        private static readonly Regex s_SeatCarrier = new Regex(@"^Ski(LiftChair|GondolaCabin|TramCabin|TramCarriage)(?!.*Grip)");
        private static readonly string[] s_GripPrefabs = { "SkiLiftChairDQ4Grip", "SkiLiftChair4Grip", "SkiGondolaCabin8Grip" };

        private readonly Dictionary<Entity, Entity> m_SeatHeld = new Dictionary<Entity, Entity>();   // creature -> citizen
        private readonly HashSet<Entity> m_SeatGapLogged = new HashSet<Entity>();
        private int m_SeatVanished, m_SeatGaps, m_SeatTick;

        protected override void OnGamePreload(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            m_SeatGear.Clear();
            ForgetSeats();   // entity ids of the old world mean nothing in the next one
        }

        private void ForgetSeats()
        {
            m_SeatHeld.Clear();
            m_SeatGapLogged.Clear();
            m_SeatVanished = m_SeatGaps = 0;
        }

        /// <summary>Every 30 UI frames: count held riders the game removed, and held riders that lost their vehicle.</summary>
        private void TickSeat()
        {
            TickCycle();
            if (m_SeatHeld.Count == 0 || ++m_SeatTick < 30)
                return;
            m_SeatTick = 0;
            EntityManager em = EntityManager;
            List<Entity> gone = null;
            foreach (KeyValuePair<Entity, Entity> held in m_SeatHeld)
            {
                Entity c = held.Key;
                if (!em.Exists(c) || em.HasComponent<Deleted>(c))
                {
                    (gone ?? (gone = new List<Entity>())).Add(c);
                    m_SeatVanished++;
                    Mod.Log.Info($"SeatOp vanished: creature {EntityId(c)} citizen {EntityId(held.Value)} (citizen exists {em.Exists(held.Value)}) at frame {m_Simulation.frameIndex}");
                    continue;
                }
                Entity v = em.HasComponent<CurrentVehicle>(c) ? em.GetComponentData<CurrentVehicle>(c).m_Vehicle : Entity.Null;
                if (v != Entity.Null && em.Exists(v) && !em.HasComponent<Deleted>(v) && em.HasComponent<AmusementRideCart>(v))
                    continue;
                if (m_SeatGapLogged.Add(c))
                {
                    m_SeatGaps++;
                    Mod.Log.Info($"SeatOp gap: creature {EntityId(c)} vehicle {EntityId(v)} at frame {m_Simulation.frameIndex}");
                }
            }
            if (gone != null)
                foreach (Entity c in gone)
                    m_SeatHeld.Remove(c);
        }

        private JObject SeatCommand(JObject args)
        {
            string action = (string)args["action"] ?? "read";
            switch (action)
            {
                case "seat": return SeatRiders(args);
                case "read": return SeatRead();
                case "release": return SeatRelease();
                case "gear": return SeatGear(args);
                case "cycle": return SeatCycle(args);
                default: throw new ArgumentException($"seat: unknown action '{action}' (seat, read, release, gear, cycle)");
            }
        }

        // ---------------------------------------------------------------- riders

        /// <summary>A lone walker: Resident + HumanCurrentLane, drawn, no vehicle, no group, no companions.</summary>
        private List<Entity> SeatPickWalkers(float2 near, int count)
        {
            EntityQuery q = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Creatures.Resident>(), ComponentType.ReadOnly<HumanCurrentLane>(), ComponentType.ReadOnly<Human>(),
                    ComponentType.ReadOnly<InterpolatedTransform>() },
                None = new[] { ComponentType.ReadOnly<CurrentVehicle>(), ComponentType.ReadOnly<GroupMember>(), ComponentType.ReadOnly<Unspawned>(),
                    ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Game.Tools.Temp>() },
            });
            var found = new List<(float d, Entity e)>();
            using (NativeArray<Entity> all = q.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity e in all)
                {
                    if (EntityManager.HasBuffer<GroupCreature>(e) && EntityManager.GetBuffer<GroupCreature>(e, true).Length > 0)
                        continue;
                    Entity citizen = EntityManager.GetComponentData<Game.Creatures.Resident>(e).m_Citizen;
                    if (citizen == Entity.Null || !EntityManager.Exists(citizen))
                        continue;
                    found.Add((math.distance(EntityManager.GetComponentData<InterpolatedTransform>(e).m_Position.xz, near), e));
                }
            }
            found.Sort((a, b) => a.d.CompareTo(b.d));
            return found.Take(count).Select(f => f.e).ToList();
        }

        /// <summary>Residents for citizens who are inside a building (adults and teens, healthy, not traveling), as
        /// ObjectEmergeSystem.SpawnResident makes them. Their target is the building they were in.</summary>
        private List<Entity> SeatSpawnResidents(int count)
        {
            var made = new List<Entity>();
            if (count <= 0)
                return made;
            EntityManager em = EntityManager;
            EntityQuery citizens = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Citizen>(), ComponentType.ReadOnly<HouseholdMember>(), ComponentType.ReadOnly<CurrentBuilding>() },
                None = new[] { ComponentType.ReadOnly<CurrentTransport>(), ComponentType.ReadOnly<EngagedInActivity>(), ComponentType.ReadOnly<HealthProblem>(),
                    ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Game.Tools.Temp>() },
            });
            var picked = new List<(Entity citizen, Entity building)>();
            using (NativeArray<Entity> all = citizens.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity z in all)
                {
                    if (picked.Count >= count)
                        break;
                    CitizenAge age = em.GetComponentData<Citizen>(z).GetAge();
                    if (age != CitizenAge.Adult && age != CitizenAge.Teen)
                        continue;
                    Entity b = em.GetComponentData<CurrentBuilding>(z).m_CurrentBuilding;
                    if (b != Entity.Null && em.Exists(b) && em.HasComponent<OTransform>(b))
                        picked.Add((z, b));
                }
            }
            // Choose every prefab first: creating entities invalidates the chunk list and the type handles.
            var plans = new List<(Entity citizen, Entity building, Entity prefab, PseudoRandomSeed seed)>();
            EntityQuery creatures = GetEntityQuery(ComponentType.ReadOnly<CreatureData>(), ComponentType.ReadOnly<PrefabData>());
            NativeList<ArchetypeChunk> chunks = creatures.ToArchetypeChunkListAsync(Allocator.TempJob, out JobHandle handle);
            try
            {
                handle.Complete();
                EntityTypeHandle entityType = GetEntityTypeHandle();
                ComponentTypeHandle<CreatureData> creatureType = GetComponentTypeHandle<CreatureData>(true);
                ComponentTypeHandle<ResidentData> residentType = GetComponentTypeHandle<ResidentData>(true);
                foreach (var p in picked)
                {
                    Entity prefab = Game.Objects.ObjectEmergeSystem.SelectResidentPrefab(em.GetComponentData<Citizen>(p.citizen), chunks, entityType,
                        ref creatureType, ref residentType, out CreatureData _, out PseudoRandomSeed seed);
                    if (prefab != Entity.Null)
                        plans.Add((p.citizen, p.building, prefab, seed));
                }
            }
            finally
            {
                chunks.Dispose();
            }
            foreach (var p in plans)
            {
                Entity e = SeatCreate(p.prefab);
                OTransform at = em.GetComponentData<OTransform>(p.building);
                SeatSet(e, at);
                SeatSet(e, new PrefabRef(p.prefab));
                SeatSet(e, new Game.Creatures.Resident { m_Citizen = p.citizen });
                SeatSet(e, new PathOwner(PathFlags.Obsolete));
                SeatSet(e, p.seed);
                SeatSet(e, new Game.Common.Target { m_Target = p.building });
                SeatSet(e, new InterpolatedTransform(at));
                em.AddComponentData(p.citizen, new CurrentTransport(e));
                em.RemoveComponent<CurrentBuilding>(p.citizen);
                made.Add(e);
            }
            return made;
        }

        // The one-entity overload binds ReadOnlySpan in this reference set, so create through a NativeArray.
        private Entity SeatCreate(Entity prefab)
        {
            EntityArchetype archetype = EntityManager.GetComponentData<ObjectData>(prefab).m_Archetype;
            using (var one = new NativeArray<Entity>(1, Allocator.Temp))
            {
                EntityManager.CreateEntity(archetype, one);
                return one[0];
            }
        }

        private void SeatSet<T>(Entity e, T value) where T : unmanaged, IComponentData
        {
            if (EntityManager.HasComponent<T>(e))
                EntityManager.SetComponentData(e, value);
            else
                EntityManager.AddComponentData(e, value);
        }

        private void SeatOn(Entity c, Entity vehicle, float3 offset, ActivityType activity)
        {
            EntityManager em = EntityManager;
            if (!em.HasComponent<AmusementRideCart>(vehicle))
                em.AddComponent<AmusementRideCart>(vehicle);
            Entity citizen = em.GetComponentData<Game.Creatures.Resident>(c).m_Citizen;
            Game.Creatures.Resident res = em.GetComponentData<Game.Creatures.Resident>(c);
            // = SkiCustodyRelease.SeatClearFlags: Disembarking left on a rider makes vanilla walk it out of our vehicle (WAVE1-MERGE 5.8)
            res.m_Flags &= ~(ResidentFlags.WaitingTransport | ResidentFlags.Arrived | ResidentFlags.Hangaround | ResidentFlags.Disembarking);
            res.m_Flags |= ResidentFlags.InVehicle;
            res.m_Timer = 0;
            em.SetComponentData(c, res);
            // Leave the walker's place the way vanilla boarding does: out of its lane's LaneObject buffer when it walks on a lane,
            // else out of the moving search tree. A stale lane entry ends the game after the release (spike problem 1).
            Entity lane = em.HasComponent<HumanCurrentLane>(c) ? em.GetComponentData<HumanCurrentLane>(c).m_Lane : Entity.Null;
            if (lane != Entity.Null && em.Exists(lane) && em.HasBuffer<LaneObject>(lane))
                NetUtils.RemoveLaneObject(em.GetBuffer<LaneObject>(lane), c);
            else
            {
                NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = World.GetOrCreateSystemManaged<Game.Objects.SearchSystem>().GetMovingSearchTree(false, out JobHandle deps);
                deps.Complete();
                tree.TryRemove(c);
            }
            SeatSet(c, new CurrentVehicle(vehicle, CreatureVehicleFlags.Ready));
            SeatSet(c, new Relative { m_Position = offset, m_Rotation = quaternion.identity, m_BoneIndex = new int3(0, -1, -1) });
            SeatSet(c, new RidePassengerAnimation { m_Activity = (byte)activity });
            em.RemoveComponent<Moving>(c);
            em.RemoveComponent<TransformFrame>(c);
            em.RemoveComponent<HumanNavigation>(c);
            em.RemoveComponent<HumanCurrentLane>(c);
            em.AddComponent<Updated>(c);
            em.AddComponent<BatchesUpdated>(c);
            if (citizen != Entity.Null && em.Exists(citizen) && !em.HasComponent<EngagedInActivity>(citizen))
                em.AddComponent<EngagedInActivity>(citizen);
            m_SeatHeld[c] = citizen;
        }

        /// <summary>Vanilla-exact release (AmusementRideDeletedBuildingCleanupSystem.DetachOccupant) at the composed seat pose, on the terrain.</summary>
        private void SeatReleaseVanilla(Entity c)
        {
            EntityManager em = EntityManager;
            OTransform world = em.GetComponentData<OTransform>(c);
            Entity v = em.GetComponentData<CurrentVehicle>(c).m_Vehicle;
            if (em.Exists(v) && em.HasComponent<Relative>(c))
                world = ObjectUtils.LocalToWorld(em.GetComponentData<OTransform>(v), em.GetComponentData<Relative>(c).ToTransform());
            world.m_Position.y = TerrainHeight(world.m_Position.x, world.m_Position.z);
            float3 forward = math.forward(world.m_Rotation);
            world.m_Rotation = quaternion.LookRotationSafe(math.normalizesafe(new float3(forward.x, 0f, forward.z), new float3(0, 0, 1)), math.up());
            Game.Creatures.Resident res = em.GetComponentData<Game.Creatures.Resident>(c);
            if (res.m_Citizen != Entity.Null && em.Exists(res.m_Citizen))
                em.RemoveComponent<EngagedInActivity>(res.m_Citizen);
            em.RemoveComponent<Relative>(c);
            em.RemoveComponent<Unspawned>(c);
            em.AddComponent(c, new ComponentTypeSet(ComponentType.ReadWrite<Moving>(), ComponentType.ReadWrite<TransformFrame>(),
                ComponentType.ReadWrite<HumanNavigation>(), ComponentType.ReadWrite<HumanCurrentLane>()));
            em.SetComponentData(c, new HumanCurrentLane(CreatureLaneFlags.Obsolete));
            em.SetComponentData(c, world);
            em.AddComponent<Updated>(c);
            em.RemoveComponent<CurrentVehicle>(c);
            em.RemoveComponent<RidePassengerAnimation>(c);
            em.AddComponent<BatchesUpdated>(c);
            res.m_Flags &= ~(ResidentFlags.WaitingTransport | ResidentFlags.Arrived | ResidentFlags.Hangaround | ResidentFlags.InVehicle
                | ResidentFlags.PreferredLeader | ResidentFlags.NoLateDeparture | ResidentFlags.IgnoreBenches | ResidentFlags.IgnoreAreas
                | ResidentFlags.CannotIgnore);
            res.m_Timer = 0;
            em.SetComponentData(c, res);
            m_SeatHeld.Remove(c);
        }

        // ---------------------------------------------------------------- vehicles

        private List<(Entity e, Entity owner, string name, float3 p)> SeatCarriers()
        {
            var list = new List<(Entity, Entity, string, float3)>();
            var names = new Dictionary<Entity, string>();
            EntityQuery q = GetEntityQuery(ComponentType.ReadOnly<Static>(), ComponentType.ReadOnly<Owner>(), ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.ReadOnly<InterpolatedTransform>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Game.Tools.Temp>());
            using (NativeArray<Entity> all = q.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity e in all)
                {
                    Entity prefab = EntityManager.GetComponentData<PrefabRef>(e).m_Prefab;
                    if (!names.TryGetValue(prefab, out string name))
                        names[prefab] = name = m_Prefabs.GetPrefabName(prefab) ?? "";
                    if (s_SeatCarrier.IsMatch(name))
                        list.Add((e, EntityManager.GetComponentData<Owner>(e).m_Owner, name, EntityManager.GetComponentData<InterpolatedTransform>(e).m_Position));
                }
            }
            return list;
        }

        private Entity SeatGripPrefab()
        {
            foreach (string name in s_GripPrefabs)
            {
                try { return FindPrefabEntity(name); }
                catch (ArgumentException) { }
            }
            throw new InvalidOperationException("no grip prefab of the mod is loaded");
        }

        /// <summary>An invisible vehicle that vanilla saves: the grip prefab's archetype without Static, with Stopped, InterpolatedTransform,
        /// Unspawned and the cart tag. No Owner, no LivePath (the spike's carrier).</summary>
        private Entity SeatSpawnVehicle(Entity prefab, float3 position)
        {
            EntityManager em = EntityManager;
            Entity e = SeatCreate(prefab);
            var pose = new OTransform(position, quaternion.identity);
            em.RemoveComponent<Static>(e);
            em.AddComponent<Stopped>(e);
            em.AddComponent<Unspawned>(e);
            em.AddComponent<AmusementRideCart>(e);
            SeatSet(e, new PrefabRef(prefab));
            SeatSet(e, pose);
            SeatSet(e, new InterpolatedTransform(pose));
            return e;
        }

        /// <summary>Where spawned vehicles go: `at`, else the lowest carrier of each lift (cycled), 3 m apart on the terrain.</summary>
        private List<float3> SeatSpots(JObject args, int count)
        {
            var bases = new List<float2>();
            if (args["at"] is JArray a)
                bases.Add(new float2((float)a[0], (float)a[1]));
            else
                bases.AddRange(SeatCarriers().GroupBy(c => c.owner).Select(g => g.OrderBy(c => c.p.y).First().p.xz));
            if (bases.Count == 0)
                throw new InvalidOperationException("no lift carriers in this city: pass at:[x, z]");
            var spots = new List<float3>(count);
            for (int i = 0; i < count; i++)
            {
                int k = i / bases.Count;
                float2 p = bases[i % bases.Count] + new float2(3f * (k % 20), 3f * (k / 20));
                spots.Add(new float3(p.x, TerrainHeight(p.x, p.y), p.y));
            }
            return spots;
        }

        private static Type CustodyType()
        {
            return AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(kCustodyType)).FirstOrDefault(t => t != null);
        }

        /// <summary>Adds SkiCustodyVehicle {m_Kind} to the vehicle when the loaded mod has the type (1.0.6 on). False when it has not.</summary>
        private bool SeatMark(Entity vehicle, byte kind, Entity host = default)
        {
            Type type = CustodyType();
            if (type == null)
                return false;
            object value = Activator.CreateInstance(type);
            type.GetField("m_Kind")?.SetValue(value, kind);
            type.GetField("m_Host")?.SetValue(value, host);
            typeof(TestBridgeSystem).GetMethod(nameof(SeatSetBoxed), BindingFlags.Instance | BindingFlags.NonPublic)
                .MakeGenericMethod(type).Invoke(this, new[] { vehicle, value });
            return true;
        }

        private void SeatSetBoxed<T>(Entity e, object value) where T : unmanaged, IComponentData
        {
            SeatSet(e, (T)value);
        }

        private static byte SeatKind(string prefabName)
        {
            return (byte)(prefabName.StartsWith("SkiGondola") ? 2 : prefabName.StartsWith("SkiTram") ? 3 : 1);
        }

        // ---------------------------------------------------------------- actions

        private JObject SeatRiders(JObject args)
        {
            int n = (int?)args["n"] ?? throw new ArgumentException("seat: n");
            string on = (string)args["on"] ?? "chairs";
            bool spawn = (bool?)args["spawn"] ?? true;
            bool mark = (bool?)args["mark"] ?? true;
            bool marked = false;
            // The slots: (vehicle, seat offset, activity). Vehicles first, so a missing lift fails before any rider is made.
            var slots = new List<(Entity vehicle, float3 offset, ActivityType activity)>();
            if (on == "chairs")
            {
                var carriers = SeatCarriers();
                if (carriers.Count == 0)
                    throw new InvalidOperationException("no riding lift carriers in this city");
                var taken = new Dictionary<Entity, int>();
                EntityQuery seated = GetEntityQuery(ComponentType.ReadOnly<Game.Creatures.Resident>(), ComponentType.ReadOnly<CurrentVehicle>());
                using (NativeArray<CurrentVehicle> cvs = seated.ToComponentDataArray<CurrentVehicle>(Allocator.Temp))
                {
                    foreach (CurrentVehicle cv in cvs)
                        taken[cv.m_Vehicle] = (taken.TryGetValue(cv.m_Vehicle, out int t) ? t : 0) + 1;
                }
                int Capacity(string name) => (int?)args["perCarrier"] ?? (name.StartsWith("SkiLiftChair") ? 4 : 8);
                for (int seat = 0; slots.Count < n; seat++)
                {
                    bool any = false;
                    foreach (var c in carriers)
                    {
                        int used = taken.TryGetValue(c.e, out int t) ? t : 0;
                        int index = used + seat, cap = Capacity(c.name);
                        if (index >= cap || slots.Count >= n)
                            continue;
                        any = true;
                        bool chair = c.name.StartsWith("SkiLiftChair");
                        float3 offset = chair
                            ? new float3((index % 4 - 1.5f) * 0.6f, 0f, 0.1f + 0.3f * (index / 4))
                            : new float3((index % 4 - 1.5f) * 0.45f, 0f, (index / 4 - 0.5f) * 0.6f);
                        slots.Add((c.e, offset, chair ? ActivityType.JoyRideSitting : ActivityType.Standing));
                    }
                    if (!any)
                        break;
                }
                if (mark)
                {
                    var names = carriers.ToDictionary(c => c.e, c => c.name);
                    foreach (Entity v in slots.Select(s => s.vehicle).Distinct().ToList())
                        marked |= SeatMark(v, SeatKind(names[v]));
                }
            }
            else if (on == "anchors" || on == "skis")
            {
                int per = on == "skis" ? 1 : math.max(1, (int?)args["perAnchor"] ?? 16);
                Entity prefab = SeatGripPrefab();
                foreach (float3 spot in SeatSpots(args, (n + per - 1) / per))
                {
                    Entity v = SeatSpawnVehicle(prefab, spot);
                    if (mark)
                        marked |= SeatMark(v, (byte)(on == "skis" ? 6 : 4));
                    for (int i = 0; i < per && slots.Count < n; i++)
                        slots.Add((v, new float3(0f, 0f, -0.8f * i), ActivityType.Standing));
                }
            }
            else
                throw new ArgumentException($"seat: on '{on}' (chairs, anchors, skis)");
            JObject result = SeatFill(args, slots, spawn);
            result["on"] = on;
            result["asked"] = n;
            result["slots"] = slots.Count;
            result["marked"] = marked;
            return result;
        }

        private JObject SeatFill(JObject args, List<(Entity vehicle, float3 offset, ActivityType activity)> slots, bool spawn)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            float2 near = args["at"] is JArray a ? new float2((float)a[0], (float)a[1]) : float2.zero;
            List<Entity> riders = (bool?)args["walkers"] ?? true ? SeatPickWalkers(near, slots.Count) : new List<Entity>();
            int walkers = riders.Count;
            if (spawn)
                riders.AddRange(SeatSpawnResidents(slots.Count - walkers));
            for (int i = 0; i < riders.Count && i < slots.Count; i++)
                SeatOn(riders[i], slots[i].vehicle, slots[i].offset, slots[i].activity);
            Mod.Log.Info($"SeatOp seated {riders.Count} of {slots.Count} ({walkers} walkers, {riders.Count - walkers} spawned) in {watch.ElapsedMilliseconds} ms at frame {m_Simulation.frameIndex}");
            return new JObject { ["seated"] = riders.Count, ["walkers"] = walkers, ["spawned"] = riders.Count - walkers, ["ms"] = watch.ElapsedMilliseconds, ["held"] = m_SeatHeld.Count };
        }

        /// <summary>Residents seated on one of our vehicles: a Ski prefab or a SkiCustodyVehicle mark. Vanilla ride guests are left out.</summary>
        private List<(Entity creature, Entity vehicle, string name)> SeatScan(out int foreign)
        {
            EntityManager em = EntityManager;
            var list = new List<(Entity, Entity, string)>();
            foreign = 0;
            Type custody = CustodyType();
            EntityQuery q = GetEntityQuery(ComponentType.ReadOnly<Game.Creatures.Resident>(), ComponentType.ReadOnly<CurrentVehicle>(),
                ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Game.Tools.Temp>());
            using (NativeArray<Entity> all = q.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity c in all)
                {
                    Entity v = em.GetComponentData<CurrentVehicle>(c).m_Vehicle;
                    if (v == Entity.Null || !em.Exists(v) || !em.HasComponent<AmusementRideCart>(v))
                        continue;
                    string name = PrefabNameOf(v) ?? "";
                    if (name.StartsWith("Ski") || (custody != null && em.HasComponent(v, ComponentType.ReadOnly(custody))))
                        list.Add((c, v, name));
                    else
                        foreign++;
                }
            }
            return list;
        }

        private JObject SeatRead()
        {
            var riders = SeatScan(out int foreign);
            var byPrefab = new JObject();
            foreach (var g in riders.GroupBy(r => r.name))
                byPrefab[g.Key] = g.Count();
            return new JObject
            {
                ["riders"] = riders.Count, ["byPrefab"] = byPrefab, ["vehicles"] = riders.Select(r => r.vehicle).Distinct().Count(), ["otherCartRiders"] = foreign,
                ["held"] = m_SeatHeld.Count, ["vanished"] = m_SeatVanished, ["gaps"] = m_SeatGaps, ["frame"] = m_Simulation.frameIndex,
                ["cycle"] = new JObject { ["pending"] = m_CycleArgs != null, ["log"] = m_CycleLog.DeepClone() },
            };
        }

        // ---------------------------------------------------------------- release then reseat

        private JObject m_CycleArgs;
        private uint m_CycleReleasedAt;
        private int m_CycleAfter, m_CycleLeft;
        private readonly JArray m_CycleLog = new JArray();

        private JObject SeatCycle(JObject args)
        {
            m_CycleArgs = args;
            m_CycleAfter = math.max(0, (int?)args["after"] ?? 1);
            m_CycleLeft = math.max(1, (int?)args["cycles"] ?? 1);
            m_CycleLog.Clear();
            CycleRelease();
            return new JObject { ["after"] = m_CycleAfter, ["pending"] = m_CycleArgs != null, ["log"] = m_CycleLog.DeepClone() };
        }

        private void CycleRelease()
        {
            JObject released = SeatRelease();
            m_CycleReleasedAt = m_Simulation.frameIndex;
            m_CycleLog.Add(new JObject { ["released"] = released["released"], ["frame"] = m_CycleReleasedAt });
            Mod.Log.Info($"SeatOp cycle: released {released["released"]} at frame {m_CycleReleasedAt}, reseat after {m_CycleAfter}");
            if (m_CycleAfter == 0)
                CycleSeat();
        }

        private void CycleSeat()
        {
            JObject seated = SeatRiders(m_CycleArgs);
            uint gap = m_Simulation.frameIndex - m_CycleReleasedAt;
            m_CycleLog.Add(new JObject { ["seated"] = seated["seated"], ["frame"] = m_Simulation.frameIndex, ["gap"] = gap });
            Mod.Log.Info($"SeatOp cycle: seated {seated["seated"]} at frame {m_Simulation.frameIndex}, gap {gap}");
            if (--m_CycleLeft <= 0)
                m_CycleArgs = null;
            else
                CycleRelease();
        }

        /// <summary>Every UI frame: the pending reseat of a cycle, once `after` sim frames passed since its release.</summary>
        private void TickCycle()
        {
            if (m_CycleArgs == null || m_Simulation.frameIndex - m_CycleReleasedAt < (uint)m_CycleAfter)
                return;
            try { CycleSeat(); }
            catch (Exception e) { m_CycleArgs = null; m_CycleLog.Add(new JObject { ["error"] = e.Message }); Mod.Log.Info($"SeatOp cycle failed: {e}"); }
        }

        private readonly HashSet<Entity> m_DeleteQueued = new HashSet<Entity>();
        private int m_DeleteFrame = -1;

        /// <summary>Deletes a game entity from an op, the way the game's own UI does: EndFrameBarrier adds the tag at the start of the next
        /// frame, before the Modification phases. A tag added directly in UIUpdate is destroyed in that same frame, and no clean-up system
        /// sees it. False: already queued in this frame.</summary>
        private bool DeleteNextFrame(Entity e)
        {
            int frame = UnityEngine.Time.frameCount;
            if (m_DeleteFrame != frame)
            {
                m_DeleteFrame = frame;
                m_DeleteQueued.Clear();
            }
            if (!m_DeleteQueued.Add(e))
                return false;
            World.GetOrCreateSystemManaged<EndFrameBarrier>().CreateCommandBuffer().AddComponent(e, default(Deleted));
            return true;
        }

        private readonly List<Entity> m_SeatGear = new List<Entity>();

        private int SeatDropGear()
        {
            int dropped = 0;
            foreach (Entity e in m_SeatGear)
            {
                if (!EntityManager.Exists(e) || EntityManager.HasComponent<Deleted>(e))
                    continue;
                if (DeleteNextFrame(e))
                    dropped++;
            }
            m_SeatGear.Clear();
            return dropped;
        }

        private JObject SeatGear(JObject args)
        {
            int dropped = SeatDropGear();
            string name = (string)args["prefab"];
            if (string.IsNullOrEmpty(name))
                return new JObject { ["gear"] = 0, ["removed"] = dropped };
            Entity prefab = FindPrefabEntity(name);
            int per = (int?)args["per"] ?? 2;
            EntityManager em = EntityManager;
            foreach (var r in SeatScan(out int _))
            {
                OTransform vehicle = em.HasComponent<InterpolatedTransform>(r.vehicle)
                    ? em.GetComponentData<InterpolatedTransform>(r.vehicle).ToTransform() : em.GetComponentData<OTransform>(r.vehicle);
                OTransform at = ObjectUtils.LocalToWorld(vehicle, em.GetComponentData<Relative>(r.creature).ToTransform());
                for (int i = 0; i < per; i++)
                {
                    Entity e = SeatCreate(prefab);
                    if (em.HasComponent<Static>(e))
                        em.RemoveComponent<Static>(e);
                    em.AddComponent<Stopped>(e);
                    var pose = new OTransform(at.m_Position + math.rotate(at.m_Rotation, new float3(0.2f * (i - (per - 1) * 0.5f), 0f, 0f)), at.m_Rotation);
                    SeatSet(e, new PrefabRef(prefab));
                    SeatSet(e, pose);
                    SeatSet(e, new InterpolatedTransform(pose));
                    m_SeatGear.Add(e);
                }
            }
            return new JObject { ["gear"] = m_SeatGear.Count, ["removed"] = dropped };
        }

        private JObject SeatRelease()
        {
            SeatDropGear();
            var riders = SeatScan(out int foreign);
            foreach (var r in riders)
                SeatReleaseVanilla(r.creature);
            // Our spawned vehicles carry the tag and have neither Owner nor Static. Their riders are off now.
            EntityQuery q = GetEntityQuery(ComponentType.ReadOnly<AmusementRideCart>(), ComponentType.ReadOnly<Stopped>(), ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.Exclude<Owner>(), ComponentType.Exclude<Static>(), ComponentType.Exclude<Deleted>());
            var spawned = new List<Entity>();
            using (NativeArray<Entity> all = q.ToEntityArray(Allocator.Temp))
                spawned.AddRange(all.Where(e => (PrefabNameOf(e) ?? "").StartsWith("Ski")));
            int deleted = spawned.Count(DeleteNextFrame);
            ForgetSeats();
            Mod.Log.Info($"SeatOp released {riders.Count}, deleted {deleted} vehicles, left {foreign} other cart riders at frame {m_Simulation.frameIndex}");
            return new JObject { ["released"] = riders.Count, ["vehiclesDeleted"] = deleted, ["otherCartRiders"] = foreign };
        }

        // ---------------------------------------------------------------- fixture

        private JObject FixtureCommand(JObject args)
        {
            string action = (string)args["action"] ?? throw new ArgumentException("fixture: action (register, spawn)");
            Entity prefab = Entity.Null;
            try { prefab = FindPrefabEntity(kFixtureName); }
            catch (ArgumentException) { }
            if (action == "register")
            {
                if (prefab != Entity.Null)
                    return new JObject { ["prefab"] = kFixtureName, ["added"] = false };
                if (!m_Prefabs.TryGetPrefab(SeatGripPrefab(), out PrefabBase grip))
                    throw new InvalidOperationException("the grip prefab has no prefab object");
                PrefabBase clone = grip.Clone(kFixtureName);
                clone.Remove<ObsoleteIdentifiers>();   // the grip's legacy IDs stay the grip's (SkiSkierCarrier.cs header, PREFABID CLONE)
                if (!m_Prefabs.AddPrefab(clone))
                    throw new InvalidOperationException($"AddPrefab refused {kFixtureName}");
                Mod.Log.Info($"SeatOp fixture: registered {kFixtureName} from {grip.name}");
                return new JObject { ["prefab"] = kFixtureName, ["added"] = true, ["from"] = grip.name };
            }
            if (action != "spawn")
                throw new ArgumentException($"fixture: unknown action '{action}' (register, spawn)");
            if (prefab == Entity.Null || !EntityManager.HasComponent<ObjectData>(prefab) || !EntityManager.GetComponentData<ObjectData>(prefab).m_Archetype.Valid)
                throw new InvalidOperationException($"{kFixtureName} is not ready: run fixture register, then spawn a moment later");
            int n = (int?)args["n"] ?? 200;
            var slots = new List<(Entity vehicle, float3 offset, ActivityType activity)>();
            bool marked = false;
            foreach (float3 spot in SeatSpots(args, n))
            {
                Entity v = SeatSpawnVehicle(prefab, spot);
                marked |= SeatMark(v, 6);
                slots.Add((v, float3.zero, ActivityType.Standing));
            }
            JObject result = SeatFill(args, slots, (bool?)args["spawn"] ?? true);
            result["carriers"] = slots.Count;
            result["marked"] = marked;
            return result;
        }
    }
}
