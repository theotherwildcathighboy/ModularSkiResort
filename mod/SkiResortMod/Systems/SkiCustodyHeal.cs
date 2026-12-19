// Custody heal (downgrade insurance, shared with the custody core's periodic pass). A save made by a newer build can hold citizens in
// custody: seated on our chairs, cabins and tram carriages, or held by 1.1 carriers and anchors. This build does not drive them, so
// without this pass they would sit forever (a seated rider keeps EngagedInActivity, and CitizenBehaviorSystem, TripNeededSystem,
// WorkerSystem and StudentSystem all skip a citizen with that tag). The heal runs at each game load, once more 64 simulation frames later,
// and every 4096 simulation frames after that. KEEP RULE: a rider on a live carrier of ours (unmarked chair prefab with the cart tag, or
// marked kinds 1-3) or on a marked anchor / carrier whose m_Host stands is SkiRiderSystem's and stays seated; only riders on placeholders,
// kind-0 vehicles and anchors whose host is gone are released. A custody system that switches itself off after an exception releases its
// own riders and calls NoteCustodyOff (a pass runs at once). Release = the vanilla recipe at the composed seat pose, never by hand.
// Phase: Modification4B, UpdateBefore AmusementRideDeletedBuildingCleanupSystem (Mod.cs): the slot of vanilla's own ride release, and its
// barrier (ModificationBarrier4B plays after every 4B system, SystemOrder.cs:83/:91). Game mode only. Burst IJobs over entity lists taken
// once per pass (4 frames per load; nothing per frame otherwise), structural changes through the barrier's command buffer. The layout guard
// (GameLayoutGuardSystem) switches the system off when a vanilla struct its jobs read changed size.
// LOG DISCIPLINE: "Custody heal" lines: created, ARMED per load, one line per pass (zeros included), an EXCEPTION line that disables it
// for the load.
// Engine notes: EngineNotes/SkiCustodyHeal.md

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
        // Cost: a periodic pass is skipped while the city has no marked custody vehicle, no ride cart and no citizen
        // with EngagedInActivity (nothing it could release, delete or heal). Its jobs are not completed on the main thread (the barrier plays
        // them this frame; the pass line is written at the next update); the occupied set holds marked vehicles only, not every vehicle.
        /// <summary>Simulation frames between the load pass and the second pass.</summary>
        internal const uint SecondPassFrames = 64;

        /// <summary>Simulation frames between the periodic passes after the second one ("at load and every 4096 frames").</summary>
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
            public bool RidersOff, SkiersOff;   // a custody system switched itself off; its riders are no longer kept
            public bool LunchOff;               // a lunch release threw; LunchStuck holds those riders
            [ReadOnly] public NativeParallelHashSet<Entity> LunchStuck;   // the lunch riders whose release threw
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
                // only the lunch rider whose own release threw (a double fault). The other lunchers on that seat stay kept: the
                // lunch drain ends them through the lunch path, at their lift base. The heal releases at the seat, which is the lodge; a
                // roadless lodge has no walk lanes, so that release may despawn the rider. Accepted for a double fault only.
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
                    if (v != Entity.Null && Markers.HasComponent(v))   // only marked vehicles are asked below (not every vehicle of the city)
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
        private ErrorLatch m_Error;
        private int m_Pass;              // 1 = the load pass, 2 = the second pass
        private uint m_DueFrame;         // simulation frame the next Release step may run at
        private int m_TerrainWaits;
        private bool m_RidersOff, m_SkiersOff, m_PassNow;
        private JobHandle m_PassJob;     // the last Release / Sweep job (not completed for a periodic pass)
        private bool m_CompleteNow;      // this pass completes its jobs at once (the load passes, a pass asked for at once)
        private int m_LogPass;           // the pass whose line is owed (0 = none)
        private int m_Skipped;           // periodic passes skipped this load (nothing of ours in the city)
        private readonly int[] m_StatsCopy = new int[SCount];
        private readonly HashSet<Entity> m_LunchStuck = new HashSet<Entity>();

        /// <summary>The release of lunch rider <paramref name="rider"/> threw after the lunch break switched itself off (a double
        /// fault). From now on the keep rule no longer keeps that rider, and a pass runs at the next frame. Only that rider: the other
        /// lunchers end through the lunch drain. Custody stays on. Cleared at every load.</summary>
        internal void NoteLunchOff(Entity rider)
        {
            m_LunchStuck.Add(rider);
            m_PassNow = true;
        }

        /// <summary>The backstop: SkiRiderSystem (<paramref name="riders"/>: chairs, cabins, carriages, anchors) or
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
            // FIRSTSYNC (tools/check-first-sync.js): take here each type that an update takes later. The first take of a type in an update
            // completes every job of every type this system uses (SystemState.AddReaderWriter), once per game.
            GetComponentLookup<Relative>(isReadOnly: true);
            GetComponentLookup<Game.Pathfind.PathOwner>(isReadOnly: true);
            GetBufferLookup<Game.Pathfind.PathElement>(isReadOnly: true);
            GetComponentLookup<Blocker>(isReadOnly: true);
            GetComponentLookup<Transform>(isReadOnly: true);
            GetComponentLookup<PrefabRef>(isReadOnly: true);
            GetComponentLookup<PrefabData>(isReadOnly: true);
            GetComponentLookup<Owner>(isReadOnly: true);
            GetComponentLookup<PropertyRenter>(isReadOnly: true);
            GetComponentLookup<Game.Buildings.AmusementRideBuilding>(isReadOnly: true);
            GetComponentLookup<CurrentTransport>(isReadOnly: true);
            GetComponentLookup<ExpectedRidePassenger>(isReadOnly: true);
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
            m_PassJob.Complete();
            if (m_Stats.IsCreated)
                m_Stats.Dispose();
            base.OnDestroy();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_PassJob.Complete();
            m_LogPass = 0;
            m_Skipped = 0;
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

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiCustodyHeal), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_Step == Step.Idle)
                return;
            try
            {
                if (m_LogPass != 0)
                {
                    m_PassJob.Complete();   // played by the barrier last frame: no wait
                    LogPass(m_LogPass);
                    m_LogPass = 0;
                }
                if (m_Step == Step.Release)
                {
                    bool asked = m_PassNow;
                    if (m_PassNow)
                    {
                        m_PassNow = false;
                        m_DueFrame = 0;   // a custody system switched off: release its riders now, not at the next periodic pass
                    }
                    if (m_Simulation.frameIndex < m_DueFrame)
                        return;
                    if (!PerfScaleRules.HealPassRuns(m_Pass, asked, !m_Marked.IsEmptyIgnoreFilter, !m_Carts.IsEmptyIgnoreFilter,
                            !m_Engaged.IsEmptyIgnoreFilter))
                    {
                        m_Skipped++;   // nothing of ours, no ride, no engaged citizen: no pass, no line
                        m_DueFrame = m_Simulation.frameIndex + PeriodicFrames;
                        m_Pass++;
                        return;
                    }
                    TerrainHeightData heights = m_Terrain.GetHeightData();
                    if (!heights.isCreated && m_TerrainWaits++ < TerrainWaitLimit)
                        return;
                    m_CompleteNow = PerfScaleRules.HealCompletesAtOnce(m_Pass) || asked;
                    RunRelease(heights);
                    m_Step = Step.Sweep;
                }
                else
                {
                    RunSweep();
                    if (m_CompleteNow)
                        LogPass(m_Pass);
                    else
                        m_LogPass = m_Pass;   // written at the next update, after the barrier played the jobs
                    // 1.1: the load pass, the second pass 64 frames later, then a periodic pass every PeriodicFrames (cheap queries).
                    m_DueFrame = m_Simulation.frameIndex + (m_Pass == 1 ? SecondPassFrames : PeriodicFrames);
                    m_Pass++;
                    m_Step = Step.Release;
                }
            }
            catch (Exception e)
            {
                m_Step = Step.Idle;
                m_Error.Fail(nameof(SkiCustodyHeal), $" in pass {m_Pass} — heal off until the next load", e);
            }
        }

        private void RunRelease(TerrainHeightData heights)
        {
            m_PassJob.Complete();
            for (int i = 0; i < SCount; i++)
                m_Stats[i] = 0;
            var carriers = new NativeParallelHashSet<Entity>(16, Allocator.TempJob);
            var stuck = new NativeParallelHashSet<Entity>(math.max(1, m_LunchStuck.Count), Allocator.TempJob);
            NativeArray<Entity> riders = m_Riders.ToEntityArray(Allocator.TempJob);
            bool scheduled = false;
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
                if (m_CompleteNow)
                    h.Complete();   // the load passes: the counts go into the pass line
                riders.Dispose(h);
                carriers.Dispose(h);
                stuck.Dispose(h);
                scheduled = true;
                Dependency = h;
                m_PassJob = h;
            }
            finally
            {
                if (!scheduled)
                {
                    riders.Dispose();
                    carriers.Dispose();
                    stuck.Dispose();
                }
            }
        }

        private void RunSweep()
        {
            m_PassJob.Complete();   // the Release job, played by the barrier last frame
            NativeArray<Entity> occupants = m_Occupants.ToEntityArray(Allocator.TempJob);
            NativeArray<Entity> marked = m_Marked.ToEntityArray(Allocator.TempJob);
            NativeArray<Entity> carts = m_Carts.ToEntityArray(Allocator.TempJob);
            NativeArray<Entity> engaged = m_Engaged.ToEntityArray(Allocator.TempJob);
            var occupied = new NativeParallelHashSet<Entity>(math.max(16, marked.Length), Allocator.TempJob);   // marked vehicles only
            bool scheduled = false;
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
                if (m_CompleteNow)
                    h.Complete();
                occupants.Dispose(h);
                marked.Dispose(h);
                carts.Dispose(h);
                engaged.Dispose(h);
                occupied.Dispose(h);
                scheduled = true;
                Dependency = h;
                m_PassJob = h;
            }
            finally
            {
                if (!scheduled)
                {
                    occupants.Dispose();
                    marked.Dispose();
                    carts.Dispose();
                    engaged.Dispose();
                    occupied.Dispose();
                }
            }
        }

        private void LogPass(int pass)
        {
            int[] s = m_StatsCopy;
            m_Stats.CopyTo(s);
            bool quiet = pass > 2 && s[SReleased] == 0 && s[SDeleted] == 0 && s[SHealed] == 0 && s[SHeld] == 0 && s[SNoTerrain] == 0;
            if (quiet && LastLine != null)
                return;   // a quiet periodic pass: no line, no string (the dev read keeps the last line)
            string when = pass == 1 ? "load" : pass == 2 ? $"+{SecondPassFrames}" : "periodic";
            LastLine = $"Custody heal [{when}]: released {s[SReleased]}, deleted {s[SDeleted]} placeholders, healed {s[SHealed]} tags, " +
                       $"left alone {s[SForeign]} foreign riders (by marker {s[SByMarker]}, our chairs {s[SByChair]}, ownerless placeholder " +
                       $"carts {s[SByPlaceholder]}; placeholder riders {s[SPhRiders]}: marker {s[SPhRidersMarker]}, cart {s[SPhRidersCart]}; " +
                       $"marked vehicles {s[SMarked]}, placeholders {s[SMarkedPh]} (with cart {s[SMarkedPhCart]}), held {s[SHeld]}; " +
                       $"unmarked placeholder carts {s[SPhCartUnmarked]}; engaged citizens {s[SEngaged]}; no citizen {s[SNoCitizen]}; " +
                       $"no terrain {s[SNoTerrain]}; kept {s[SKept]} riders SkiRiderSystem drives) at frame {m_Simulation.frameIndex}" +
                       (m_Skipped > 0 ? $"; [cost] {m_Skipped} periodic pass(es) skipped this load (nothing of ours)" : "");
            if (quiet)
                return;   // a periodic pass with nothing to do: no line (every 4096 frames would spam at speed 8)
            if (s[SHeld] > 0 || s[SNoTerrain] > 0)
                Mod.Log.Warn(LastLine);
            else
                Mod.Log.Info(LastLine);
        }
    }
}
