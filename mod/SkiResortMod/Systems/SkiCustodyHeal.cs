// Custody heal (1.0.6, R1 "downgrade insurance"; shared with 1.1's custody core, which adds a periodic pass). A save made by a newer build
// can hold citizens in custody: seated on our chairs, cabins and tram carriages, or held by 1.1 carriers and anchors. This build does not
// drive them, so without this pass they would sit forever (spike Q6: a seated rider keeps EngagedInActivity, and CitizenBehaviorSystem,
// TripNeededSystem, WorkerSystem and StudentSystem all skip a citizen with that tag), and the 1.1-only vehicles would show as checkered
// placeholder boxes. The heal runs at each game load, once more 64 simulation frames later, and (1.1 L1) every 4096 simulation frames after
// that. 1.1 KEEP RULE (L1; the merge to main takes this version): a rider on a live carrier of ours (unmarked chair prefab with the cart tag,
// or marked kinds 1-3) or on a marked anchor / carrier whose m_Host stands is SkiRiderSystem's and stays seated; only riders on placeholders,
// kind-0 vehicles and anchors whose host is gone are released. A custody system that switches itself off after an exception
// (critic 2026-12-04 item 4) releases its own riders and calls NoteCustodyOff: its riders are no longer kept and a pass runs at once,
// the backstop for a release that threw. Each pass takes two frames:
//   frame A  1. A resident creature with CurrentVehicle = V is ours when V has SkiCustodyVehicle, OR V's prefab is one of our carrier
//               prefabs (chair, cabin, carriage: SkiPrefabCatalogSystem.CarrierGripTops) and V has AmusementRideCart, OR V's prefab is a
//               missing-prefab placeholder (PrefabData disabled, ResolvePrefabsSystem.cs:536-544, 1.7.0f1) and V has AmusementRideCart with
//               no Owner that is a vanilla ride building (the owner rule of AmusementRideSeatInitSystem.cs:44-52). Anything else is left
//               alone: vanilla and DLC ride guests, other mods' carts; riders on an AmusementRideCart are counted as "foreign".
//            2. Release ours with the vanilla recipe (AmusementRideDeletedBuildingCleanupSystem.DetachOccupant, :97-116, plus the
//               RidePassengerAnimation removal of AmusementRideReleaseUtils.DetachOccupant, :131-135): grounded locomotion set back,
//               HumanCurrentLane Obsolete (vanilla finds the lane), CurrentVehicle / Relative / RidePassengerAnimation / Unspawned off, trip
//               flags cleared (InVehicle), the citizen's EngagedInActivity and CurrentBuilding off. The pose is the composed seat pose,
//               parent Transform x Relative (a culled rider's own transform is stale, spike Q1), dropped to the terrain. Never by hand
//               (lane buffers, search trees): the seat took the walker out the vanilla way, vanilla puts it back (spike problem 1).
//   frame A+1 (the riders are off: ModificationBarrier4B played frame A's commands)
//            3. Delete every vehicle that carries SkiCustodyVehicle and whose prefab is a placeholder (1.1 carriers and anchors), unless a
//               creature still sits in it: never delete a vehicle with a seated creature (spike problem 2, trap 2 is the mirror case).
//            4. A citizen with EngagedInActivity whose creature is on no AmusementRideCart and who has no ExpectedRidePassenger loses the
//               tag (vanilla's rule: the tag exists only during a ride, AmusementRideOnboardingSystem.cs:393-394 adds it with the seat).
//            5. One log line per pass: released N, deleted M placeholders, healed K tags, left alone J foreign riders, plus the
//               placeholder census (whether a placeholder kept AmusementRideCart and SkiCustodyVehicle).
// Phase: Modification4B, UpdateBefore AmusementRideDeletedBuildingCleanupSystem (Mod.cs): the slot of vanilla's own ride release, and its
// barrier (ModificationBarrier4B plays after every 4B system, SystemOrder.cs:83/:91). Game mode only. Burst IJobs over entity lists taken
// once per pass (4 frames per load; nothing per frame otherwise), structural changes through the barrier's command buffer. The layout guard
// (GameLayoutGuardSystem) switches the system off when a vanilla struct its jobs read changed size.
// LOG DISCIPLINE: "Custody heal" lines: created, ARMED per load, one line per pass (zeros included), an EXCEPTION line that disables it
// for the load.

using System;
using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.Citizens;
using Game.Common;
using Game.Creatures;
using Game.Objects;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Game.Vehicles;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;
using Purpose = Colossal.Serialization.Entities.Purpose;   // Game.Citizens has a Purpose too

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCustodyHeal : GameSystemBase
    {
        /// <summary>Simulation frames between the load pass and the second pass.</summary>
        internal const uint SecondPassFrames = 64;

        /// <summary>Simulation frames between the periodic passes after the second one (1.1 L1: "at load and every 4096 frames").</summary>
        internal const uint PeriodicFrames = 4096;

        /// <summary>Updates the release step waits for the CPU terrain heights after a load before it releases without the terrain drop.</summary>
        private const int TerrainWaitLimit = 300;

        // Stats slots (one NativeArray shared by the jobs of a pass).
        private const int SReleased = 0, SByMarker = 1, SByChair = 2, SByPlaceholder = 3, SForeign = 4, SNoCitizen = 5,
            SPhRiders = 6, SPhRidersMarker = 7, SPhRidersCart = 8,
            SDeleted = 9, SHeld = 10, SMarked = 11, SMarkedPh = 12, SMarkedPhCart = 13, SPhCartUnmarked = 14,
            SHealed = 15, SEngaged = 16, SNoTerrain = 17, SKept = 18, SCount = 19;

        /// <summary>The newest pass line (dev read by the bridge, reflection). Null before the first pass of a load.</summary>
        public static string LastLine { get; private set; }

        private enum Step : byte { Idle, Release, Sweep }

        [BurstCompile]
        private struct ReleaseJob : IJob
        {
            [ReadOnly] public NativeArray<Entity> Riders;
            [ReadOnly] public NativeParallelHashSet<Entity> OurCarriers;
            [ReadOnly] public ComponentLookup<CurrentVehicle> CurrentVehicles;
            [ReadOnly] public ComponentLookup<Game.Creatures.Resident> Residents;
            [ReadOnly] public ComponentLookup<Relative> Relatives;
            [ReadOnly] public ComponentLookup<Game.Pathfind.PathOwner> PathOwners;
            [ReadOnly] public BufferLookup<Game.Pathfind.PathElement> Paths;
            [ReadOnly] public ComponentLookup<Blocker> Blockers;
            [ReadOnly] public ComponentLookup<Transform> Transforms;
            [ReadOnly] public ComponentLookup<PrefabRef> PrefabRefs;
            [ReadOnly] public ComponentLookup<PrefabData> PrefabDatas;
            [ReadOnly] public ComponentLookup<AmusementRideCart> Carts;
            [ReadOnly] public ComponentLookup<SkiCustodyVehicle> Markers;
            [ReadOnly] public ComponentLookup<Owner> Owners;
            [ReadOnly] public ComponentLookup<PropertyRenter> Renters;
            [ReadOnly] public ComponentLookup<Game.Buildings.AmusementRideBuilding> RideBuildings;
            [ReadOnly] public ComponentLookup<Deleted> Deleteds;
            [ReadOnly] public EntityStorageInfoLookup Exists;
            [ReadOnly] public TerrainHeightData Heights;
            public bool HaveHeights;
            public bool RidersOff, SkiersOff;   // critic item 4: a custody system switched itself off; its riders are no longer kept
            public bool LunchOff;               // T351a (critique H2): a lunch release threw; LunchStuck holds those riders
            [ReadOnly] public NativeParallelHashSet<Entity> LunchStuck;   // the lunch riders whose release threw (fix check item 2)
            public ComponentTypeSet Grounded;
            public EntityCommandBuffer Commands;
            public NativeArray<int> Stats;

            public void Execute()
            {
                for (int i = 0; i < Riders.Length; i++)
                {
                    Entity c = Riders[i];
                    Entity v = CurrentVehicles[c].m_Vehicle;
                    if (v == Entity.Null || !Exists.Exists(v) || Deleteds.HasComponent(v) || !PrefabRefs.TryGetComponent(v, out PrefabRef pr))
                        continue;   // no vehicle: vanilla's TickInVehicle handles that passenger (ResidentAISystem.cs:1136-1140)
                    bool cart = Carts.HasComponent(v);
                    bool marked = Markers.HasComponent(v);
                    bool placeholder = IsPlaceholder(pr.m_Prefab);
                    bool ours;
                    if (marked) { ours = true; Stats[SByMarker]++; }
                    else if (cart && OurCarriers.Contains(pr.m_Prefab)) { ours = true; Stats[SByChair]++; }
                    else if (placeholder && cart && !HasVanillaRideOwner(v)) { ours = true; Stats[SByPlaceholder]++; }
                    else ours = false;
                    if (!ours)
                    {
                        if (cart)
                            Stats[SForeign]++;
                        continue;
                    }
                    // 1.1: a rider SkiRiderSystem drives stays seated (a live carrier of ours, or an anchor whose station stands).
                    if (!placeholder && Keeps(v, marked, c))
                    {
                        Stats[SKept]++;
                        continue;
                    }
                    if (placeholder)
                    {
                        Stats[SPhRiders]++;
                        if (marked) Stats[SPhRidersMarker]++;
                        if (cart) Stats[SPhRidersCart]++;
                    }
                    Release(c, v);
                }
            }

            private bool IsPlaceholder(Entity prefab) =>
                PrefabDatas.HasComponent(prefab) && !PrefabDatas.IsComponentEnabled(prefab);

            /// <summary>1.1's keep rule (SkiRiderSystem custody): our chair / cabin / tram cabin (unmarked: our carrier prefab with the cart
            /// tag; marked: kinds 1-3), or a marked anchor or carrier whose m_Host stands. An anchor whose host is gone, a kind 0 or a
            /// placeholder is released.</summary>
            private bool Keeps(Entity v, bool marked, Entity c)
            {
                if (!marked)
                    return !RidersOff;
                SkiCustodyVehicle m = Markers[v];
                if (m.m_Kind == SkiCustodyRules.KindSkiCarrier ? SkiersOff : RidersOff)
                    return false;   // nobody drives it this load: release (SkiRiderSystem / SkiCarrierSystem released what they could first)
                // T351a (fix check item 2): only the lunch rider whose own release threw (a double fault). The other lunchers on that seat
                // stay kept: the lunch drain ends them through the lunch path, at their lift base. The heal releases at the seat, which is
                // the lodge; a roadless lodge has no walk lanes, so that release may despawn the rider. Accepted for a double fault only.
                if (m.m_Kind == SkiCustodyRules.KindDeckSeat && LunchOff && LunchStuck.Contains(c))
                    return false;
                if (m.m_Kind >= SkiCustodyRules.KindChair && m.m_Kind <= SkiCustodyRules.KindCarriage)
                    return true;
                return m.m_Kind != 0 && m.m_Host != Entity.Null && Exists.Exists(m.m_Host) && !Deleteds.HasComponent(m.m_Host);
            }

            /// <summary>Vanilla's cart owner rule (AmusementRideSeatInitSystem.cs:44-52): the owner, or the property its renter rents, is a
            /// ride building.</summary>
            private bool HasVanillaRideOwner(Entity v)
            {
                if (!Owners.TryGetComponent(v, out Owner o) || o.m_Owner == Entity.Null)
                    return false;
                Entity b = o.m_Owner;
                if (Renters.TryGetComponent(b, out PropertyRenter r))
                    b = r.m_Property;
                return RideBuildings.HasComponent(b);
            }

            private void Release(Entity c, Entity v)
            {
                // The composed seat pose: parent Transform x Relative (as AmusementRideReleaseUtils.TryGetSeatTransform, :189-199), upright,
                // on the terrain.
                Transform world = Transforms.HasComponent(c) ? Transforms[c] : default;
                if (Relatives.TryGetComponent(c, out Relative rel) && Transforms.TryGetComponent(v, out Transform parent))
                    world = ObjectUtils.LocalToWorld(parent, rel.ToTransform());
                if (HaveHeights)
                    world.m_Position.y = TerrainUtils.SampleHeight(ref Heights, world.m_Position);
                else
                    Stats[SNoTerrain]++;
                float3 fwd = math.forward(world.m_Rotation);
                world.m_Rotation = quaternion.LookRotationSafe(math.normalizesafe(new float3(fwd.x, 0f, fwd.z), new float3(0f, 0f, 1f)), math.up());

                Entity z = Residents[c].m_Citizen;
                if (z != Entity.Null && Exists.Exists(z))
                {
                    Commands.RemoveComponent<EngagedInActivity>(z);
                    Commands.RemoveComponent<CurrentBuilding>(z);
                }
                else
                    Stats[SNoCitizen]++;

                Commands.RemoveComponent<Relative>(c);
                Commands.RemoveComponent<Unspawned>(c);
                Commands.AddComponent(c, Grounded);
                Commands.SetComponent(c, new HumanCurrentLane(CreatureLaneFlags.Obsolete));
                SkiCustodyRelease.ResetWalker(Commands, c, PathOwners, Paths, Blockers);   // gate CUSTODYRESET
                Commands.SetComponent(c, world);
                Commands.AddComponent<Updated>(c);
                Commands.RemoveComponent<CurrentVehicle>(c);
                Commands.RemoveComponent<RidePassengerAnimation>(c);
                Commands.AddComponent<BatchesUpdated>(c);
                // AmusementRideReleaseUtils.ClearRiderTripFlags (:40-48)
                Game.Creatures.Resident res = Residents[c];
                res.m_Flags &= ~(ResidentFlags.WaitingTransport | ResidentFlags.Arrived | ResidentFlags.Hangaround | ResidentFlags.InVehicle |
                                 ResidentFlags.PreferredLeader | ResidentFlags.NoLateDeparture | ResidentFlags.IgnoreBenches |
                                 ResidentFlags.IgnoreAreas | ResidentFlags.CannotIgnore);
                res.m_Timer = 0;
                Commands.SetComponent(c, res);
                Stats[SReleased]++;
            }
        }

        [BurstCompile]
        private struct SweepJob : IJob
        {
            [ReadOnly] public NativeArray<Entity> Occupants;     // every creature with CurrentVehicle
            [ReadOnly] public NativeArray<Entity> Marked;        // every vehicle with SkiCustodyVehicle
            [ReadOnly] public NativeArray<Entity> Carts;         // every vehicle with AmusementRideCart (placeholder census)
            [ReadOnly] public NativeArray<Entity> Engaged;       // every citizen with EngagedInActivity
            [ReadOnly] public ComponentLookup<CurrentVehicle> CurrentVehicles;
            [ReadOnly] public ComponentLookup<CurrentTransport> CurrentTransports;
            [ReadOnly] public ComponentLookup<ExpectedRidePassenger> Expected;
            [ReadOnly] public ComponentLookup<PrefabRef> PrefabRefs;
            [ReadOnly] public ComponentLookup<PrefabData> PrefabDatas;
            [ReadOnly] public ComponentLookup<AmusementRideCart> CartTags;
            [ReadOnly] public ComponentLookup<SkiCustodyVehicle> Markers;
            [ReadOnly] public ComponentLookup<Deleted> Deleteds;
            [ReadOnly] public EntityStorageInfoLookup Exists;
            public NativeParallelHashSet<Entity> Occupied;
            public EntityCommandBuffer Commands;
            public NativeArray<int> Stats;

            public void Execute()
            {
                for (int i = 0; i < Occupants.Length; i++)
                {
                    Entity v = CurrentVehicles[Occupants[i]].m_Vehicle;
                    if (v != Entity.Null)
                        Occupied.Add(v);
                }
                // 3. marked placeholders
                for (int i = 0; i < Marked.Length; i++)
                {
                    Entity v = Marked[i];
                    Stats[SMarked]++;
                    if (!PrefabRefs.TryGetComponent(v, out PrefabRef pr) || !IsPlaceholder(pr.m_Prefab))
                        continue;
                    Stats[SMarkedPh]++;
                    if (CartTags.HasComponent(v))
                        Stats[SMarkedPhCart]++;
                    if (Occupied.Contains(v))
                    {
                        Stats[SHeld]++;   // never delete a vehicle with a seated creature
                        continue;
                    }
                    Commands.AddComponent<Deleted>(v);
                    Stats[SDeleted]++;
                }
                // census: placeholder carts without our marker (did a placeholder drop the marker?)
                for (int i = 0; i < Carts.Length; i++)
                {
                    Entity v = Carts[i];
                    if (!Markers.HasComponent(v) && PrefabRefs.TryGetComponent(v, out PrefabRef pr) && IsPlaceholder(pr.m_Prefab))
                        Stats[SPhCartUnmarked]++;
                }
                // 4. orphaned EngagedInActivity
                for (int i = 0; i < Engaged.Length; i++)
                {
                    Entity z = Engaged[i];
                    Stats[SEngaged]++;
                    if (Expected.HasComponent(z))
                        continue;   // queued for a vanilla ride
                    if (CurrentTransports.TryGetComponent(z, out CurrentTransport ct) && ct.m_CurrentTransport != Entity.Null &&
                        Exists.Exists(ct.m_CurrentTransport) && !Deleteds.HasComponent(ct.m_CurrentTransport) &&
                        CurrentVehicles.TryGetComponent(ct.m_CurrentTransport, out CurrentVehicle cv) && cv.m_Vehicle != Entity.Null &&
                        Exists.Exists(cv.m_Vehicle) && CartTags.HasComponent(cv.m_Vehicle))
                        continue;   // seated on a ride cart
                    Commands.RemoveComponent<EngagedInActivity>(z);
                    Stats[SHealed]++;
                }
            }

            private bool IsPlaceholder(Entity prefab) =>
                PrefabDatas.HasComponent(prefab) && !PrefabDatas.IsComponentEnabled(prefab);
        }

        private SimulationSystem m_Simulation;
        private TerrainSystem m_Terrain;
        private SkiPrefabCatalogSystem m_Catalog;
        private ModificationBarrier4B m_Barrier;
        private EntityQuery m_Riders, m_Occupants, m_Marked, m_Carts, m_Engaged;
        private ComponentTypeSet m_Grounded;
        private NativeArray<int> m_Stats;

        private Step m_Step;
        private int m_Pass;              // 1 = the load pass, 2 = the second pass
        private uint m_DueFrame;         // simulation frame the next Release step may run at
        private int m_TerrainWaits;
        private bool m_RidersOff, m_SkiersOff, m_PassNow;
        private readonly HashSet<Entity> m_LunchStuck = new HashSet<Entity>();

        /// <summary>T351a (critique H2, the lunch backstop): the release of lunch rider <paramref name="rider"/> threw after the lunch break
        /// switched itself off (a double fault). From now on the keep rule no longer keeps that rider, and a pass runs at the next frame.
        /// Only that rider (fix check item 2): the other lunchers end through the lunch drain. Custody stays on. Cleared at every load.</summary>
        internal void NoteLunchOff(Entity rider)
        {
            m_LunchStuck.Add(rider);
            m_PassNow = true;
        }

        /// <summary>Critic item 4 (the backstop): SkiRiderSystem (<paramref name="riders"/>: chairs, cabins, carriages, anchors) or
        /// SkiCarrierSystem (<paramref name="skiers"/>: ski carriers) switched itself off for this load after an exception. It released its
        /// riders through its own release path first; from now on the keep rule no longer keeps that system's riders, and a pass runs at
        /// the next frame, so a rider whose release threw is not left seated with EngagedInActivity. Cleared at every load.</summary>
        internal void NoteCustodyOff(bool riders, bool skiers)
        {
            m_RidersOff |= riders;
            m_SkiersOff |= skiers;
            m_PassNow = true;
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Catalog = World.GetOrCreateSystemManaged<SkiPrefabCatalogSystem>();
            m_Barrier = World.GetOrCreateSystemManaged<ModificationBarrier4B>();
            ComponentType[] none = { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() };
            m_Riders = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Creatures.Resident>(), ComponentType.ReadOnly<CurrentVehicle>() },
                None = none,
            });
            m_Occupants = GetEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<CurrentVehicle>() }, None = none });
            m_Marked = GetEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<SkiCustodyVehicle>() }, None = none });
            m_Carts = GetEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<AmusementRideCart>() }, None = none });
            m_Engaged = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Citizen>(), ComponentType.ReadOnly<EngagedInActivity>() },
                None = none,
            });
            // AmusementRideDeletedBuildingCleanupSystem's grounded locomotion set (:243-249)
            m_Grounded = new ComponentTypeSet(new[]
            {
                ComponentType.ReadWrite<Moving>(), ComponentType.ReadWrite<TransformFrame>(),
                ComponentType.ReadWrite<HumanNavigation>(), ComponentType.ReadWrite<HumanCurrentLane>(),
            });
            m_Stats = new NativeArray<int>(SCount, Allocator.Persistent);
            // Job reflection data and JIT before the first Schedule (the PrewarmJit precedent). Schedules nothing.
            IJobExtensions.EarlyJobInit<ReleaseJob>();
            IJobExtensions.EarlyJobInit<SweepJob>();
            Mod.Log.Info($"{nameof(SkiCustodyHeal)} created");
        }

        protected override void OnDestroy()
        {
            if (m_Stats.IsCreated)
                m_Stats.Dispose();
            base.OnDestroy();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_Step = Step.Idle;
            m_Pass = 0;
            m_TerrainWaits = 0;
            m_RidersOff = m_SkiersOff = m_PassNow = false;
            m_LunchStuck.Clear();
            LastLine = null;
            if (mode != GameMode.Game)
                return;
            m_Step = Step.Release;
            m_Pass = 1;
            m_DueFrame = 0;
            SkiLog.Armed("Custody heal", $"Custody heal: ARMED — releases riders of custody vehicles (SkiCustodyVehicle v{SkiCustodyVehicle.CurrentVersion}, our " +
                         $"chairs with AmusementRideCart, ownerless placeholder carts) that SkiRiderSystem does not drive, at load, {SecondPassFrames} frames later and every {PeriodicFrames} frames");
        }

        protected override void OnUpdate()
        {
            if (m_Step == Step.Idle)
                return;
            try
            {
                if (m_Step == Step.Release)
                {
                    if (m_PassNow)
                    {
                        m_PassNow = false;
                        m_DueFrame = 0;   // a custody system switched off: release its riders now, not at the next periodic pass
                    }
                    if (m_Simulation.frameIndex < m_DueFrame)
                        return;
                    TerrainHeightData heights = m_Terrain.GetHeightData();
                    if (!heights.isCreated && m_TerrainWaits++ < TerrainWaitLimit)
                        return;
                    RunRelease(heights);
                    m_Step = Step.Sweep;
                }
                else
                {
                    RunSweep();
                    LogPass();
                    // 1.1: the load pass, the second pass 64 frames later, then a periodic pass every PeriodicFrames (cheap queries).
                    m_DueFrame = m_Simulation.frameIndex + (m_Pass == 1 ? SecondPassFrames : PeriodicFrames);
                    m_Pass++;
                    m_Step = Step.Release;
                }
            }
            catch (Exception e)
            {
                m_Step = Step.Idle;
                Mod.Log.Error($"!!! {nameof(SkiCustodyHeal)} EXCEPTION in pass {m_Pass} — heal off until the next load:\n{e}");
            }
        }

        private void RunRelease(TerrainHeightData heights)
        {
            for (int i = 0; i < SCount; i++)
                m_Stats[i] = 0;
            var carriers = new NativeParallelHashSet<Entity>(16, Allocator.TempJob);
            var stuck = new NativeParallelHashSet<Entity>(math.max(1, m_LunchStuck.Count), Allocator.TempJob);
            NativeArray<Entity> riders = m_Riders.ToEntityArray(Allocator.TempJob);
            try
            {
                foreach (Entity p in m_Catalog.CarrierGripTops.Keys)
                    carriers.Add(p);
                foreach (Entity s in m_LunchStuck)
                    stuck.Add(s);
                JobHandle h = new ReleaseJob
                {
                    Riders = riders,
                    OurCarriers = carriers,
                    CurrentVehicles = GetComponentLookup<CurrentVehicle>(true),
                    Residents = GetComponentLookup<Game.Creatures.Resident>(true),
                    Relatives = GetComponentLookup<Relative>(true),
                    PathOwners = GetComponentLookup<Game.Pathfind.PathOwner>(true),
                    Paths = GetBufferLookup<Game.Pathfind.PathElement>(true),
                    Blockers = GetComponentLookup<Blocker>(true),
                    Transforms = GetComponentLookup<Transform>(true),
                    PrefabRefs = GetComponentLookup<PrefabRef>(true),
                    PrefabDatas = GetComponentLookup<PrefabData>(true),
                    Carts = GetComponentLookup<AmusementRideCart>(true),
                    Markers = GetComponentLookup<SkiCustodyVehicle>(true),
                    Owners = GetComponentLookup<Owner>(true),
                    Renters = GetComponentLookup<PropertyRenter>(true),
                    RideBuildings = GetComponentLookup<Game.Buildings.AmusementRideBuilding>(true),
                    Deleteds = GetComponentLookup<Deleted>(true),
                    Exists = GetEntityStorageInfoLookup(),
                    Heights = heights,
                    HaveHeights = heights.isCreated,
                    RidersOff = m_RidersOff,
                    SkiersOff = m_SkiersOff,
                    LunchOff = m_LunchStuck.Count > 0,
                    LunchStuck = stuck,
                    Grounded = m_Grounded,
                    Commands = m_Barrier.CreateCommandBuffer(),
                    Stats = m_Stats,
                }.Schedule(Dependency);
                if (heights.isCreated)
                    m_Terrain.AddCPUHeightReader(h);
                m_Barrier.AddJobHandleForProducer(h);
                h.Complete();   // twice per load: the counts go into the pass line
            }
            finally
            {
                riders.Dispose();
                carriers.Dispose();
                stuck.Dispose();
            }
        }

        private void RunSweep()
        {
            NativeArray<Entity> occupants = m_Occupants.ToEntityArray(Allocator.TempJob);
            NativeArray<Entity> marked = m_Marked.ToEntityArray(Allocator.TempJob);
            NativeArray<Entity> carts = m_Carts.ToEntityArray(Allocator.TempJob);
            NativeArray<Entity> engaged = m_Engaged.ToEntityArray(Allocator.TempJob);
            var occupied = new NativeParallelHashSet<Entity>(math.max(16, occupants.Length), Allocator.TempJob);
            try
            {
                JobHandle h = new SweepJob
                {
                    Occupants = occupants,
                    Marked = marked,
                    Carts = carts,
                    Engaged = engaged,
                    CurrentVehicles = GetComponentLookup<CurrentVehicle>(true),
                    CurrentTransports = GetComponentLookup<CurrentTransport>(true),
                    Expected = GetComponentLookup<ExpectedRidePassenger>(true),
                    PrefabRefs = GetComponentLookup<PrefabRef>(true),
                    PrefabDatas = GetComponentLookup<PrefabData>(true),
                    CartTags = GetComponentLookup<AmusementRideCart>(true),
                    Markers = GetComponentLookup<SkiCustodyVehicle>(true),
                    Deleteds = GetComponentLookup<Deleted>(true),
                    Exists = GetEntityStorageInfoLookup(),
                    Occupied = occupied,
                    Commands = m_Barrier.CreateCommandBuffer(),
                    Stats = m_Stats,
                }.Schedule(Dependency);
                m_Barrier.AddJobHandleForProducer(h);
                h.Complete();
            }
            finally
            {
                occupants.Dispose();
                marked.Dispose();
                carts.Dispose();
                engaged.Dispose();
                occupied.Dispose();
            }
        }

        private void LogPass()
        {
            int[] s = m_Stats.ToArray();
            string when = m_Pass == 1 ? "load" : m_Pass == 2 ? $"+{SecondPassFrames}" : "periodic";
            bool quiet = m_Pass > 2 && s[SReleased] == 0 && s[SDeleted] == 0 && s[SHealed] == 0 && s[SHeld] == 0 && s[SNoTerrain] == 0;
            LastLine = $"Custody heal [{when}]: released {s[SReleased]}, deleted {s[SDeleted]} placeholders, healed {s[SHealed]} tags, " +
                       $"left alone {s[SForeign]} foreign riders (by marker {s[SByMarker]}, our chairs {s[SByChair]}, ownerless placeholder " +
                       $"carts {s[SByPlaceholder]}; placeholder riders {s[SPhRiders]}: marker {s[SPhRidersMarker]}, cart {s[SPhRidersCart]}; " +
                       $"marked vehicles {s[SMarked]}, placeholders {s[SMarkedPh]} (with cart {s[SMarkedPhCart]}), held {s[SHeld]}; " +
                       $"unmarked placeholder carts {s[SPhCartUnmarked]}; engaged citizens {s[SEngaged]}; no citizen {s[SNoCitizen]}; " +
                       $"no terrain {s[SNoTerrain]}; kept {s[SKept]} riders SkiRiderSystem drives) at frame {m_Simulation.frameIndex}";
            if (quiet)
                return;   // a periodic pass with nothing to do: no line (every 4096 frames would spam at speed 8)
            if (s[SHeld] > 0 || s[SNoTerrain] > 0)
                Mod.Log.Warn(LastLine);
            else
                Mod.Log.Info(LastLine);
        }
    }
}
