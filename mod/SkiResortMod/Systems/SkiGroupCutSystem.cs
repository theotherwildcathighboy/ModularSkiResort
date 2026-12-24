// SkiGroupCutSystem: keeps vanilla's boarding job away from a vehicle it cannot read. A walking follower boards the vehicle of its group
// leader with no check (ResidentAISystem.cs:1386-1401, 1.7.0f1), so a follower is cut from its group before the frame's simulation when
// 1. it, or its leader, sits in a vehicle without a Passenger buffer (our custody vehicles, ride carts), or
// 2. the vehicle its leader sits in, or that vehicle's controller, is removed (any city, also without skiers).
// Phase ModificationEnd is load-bearing: after GroupSystem (Modification5) and before Cleanup destroys the frame's Deleted entities and
// LateUpdate runs the simulation steps. Main thread, a structural change only in a frame that cuts. Memory only: nothing saved.
// Log: "Riders [groupcut]". The engine facts, the paths and the cost: EngineNotes/SkiGroupCutSystem.md.

using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Creatures;
using Game.Pathfind;
using Game.Simulation;
using Game.Tools;
using Game.Vehicles;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Purpose = Colossal.Serialization.Entities.Purpose;

namespace SkiResortMod.Systems
{
    /// <summary>One cut: a follower leaves its group. Seated: the follower itself sits in a vehicle (no path reset, custody owns it).</summary>
    public struct GroupCut
    {
        public Entity Follower, Leader;
        public bool Seated;
    }

    // Cost of part 1: nothing runs while the city has no custody vehicle and no amusement ride cart (no vehicle a creature
    // can sit in without a Passenger buffer) and no vehicle with passengers was removed in the last 32 simulation steps. Otherwise a
    // Burst job reads the changed chunks (the crash's test, on lookups) and hands the main thread only the followers to cut; it completes
    // at once (the cut must land this frame). The first frame with a custody vehicle is a full pass (the change filter lost the frames
    // in between).
    // Cost of part 2: one empty-query check per frame. A frame that removes vehicles reads the passengers of those vehicles only.
    public sealed partial class SkiGroupCutSystem : GameSystemBase
    {
        private EntityQuery m_Members;
        private EntityQuery m_Custody;         // SkiCustodyVehicle: every vehicle of ours that seats a creature
        private EntityQuery m_Carts;           // AmusementRideCart: our chairs (and vanilla ride carts) carry no Passenger buffer
        private EntityQuery m_GoneVehicles;    // vehicles tagged Deleted this frame that can carry passengers
        private bool m_NoneLastFrame;          // the last frame had no custody vehicle and no cart
        private bool m_AnyRemoved;             // a vehicle with passengers was removed, at step m_RemovedAt (or the load's first step)
        private uint m_RemovedAt;
        private NativeList<Entity> m_Candidates;   // (follower, leader) pairs, flat
        private NativeArray<int> m_Read;           // members the job read
        private SkiRiderSystem m_Riders;
        private SimulationSystem m_Simulation;
        private Game.Prefabs.PrefabSystem m_Prefabs;
        private bool m_InGame, m_FullPending;
        private readonly List<GroupCut> m_Cuts = new List<GroupCut>();
        private int m_Frames, m_CutTotal, m_LeaderSeated, m_FollowerSeated, m_Ours, m_Pets, m_Lines;
        private long m_Scanned;

        /// <summary>One removed vehicle whose passengers led walking followers: the followers to cut sit in m_Cuts.</summary>
        private struct GoneVehicle
        {
            public Entity Vehicle;
            public int Leaders, Followers;
        }

        private readonly List<GoneVehicle> m_Gone = new List<GoneVehicle>();
        private int m_GoneTotal, m_GoneFollowers, m_GoneLinesToday, m_GoneUnlogged;
        private uint m_GoneDay;

        protected override void OnCreate()
        {
            base.OnCreate();
            // FIRSTSYNC (tools/check-first-sync.js): take here each type that an update takes later. The first take of a type in an update
            // completes every job of every type this system uses (SystemState.AddReaderWriter), once per game.
            GetComponentLookup<CurrentVehicle>(isReadOnly: true);
            GetBufferLookup<Passenger>(isReadOnly: true);
            GetComponentLookup<Controller>(isReadOnly: true);
            GetBufferTypeHandle<Passenger>(isReadOnly: true);
            GetBufferLookup<GroupCreature>(isReadOnly: true);
            m_Riders = World.GetOrCreateSystemManaged<SkiRiderSystem>();
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Prefabs = World.GetOrCreateSystemManaged<Game.Prefabs.PrefabSystem>();
            m_Members = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Creature>(), ComponentType.ReadOnly<GroupMember>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            m_Members.SetChangedVersionFilter(ComponentType.ReadOnly<GroupMember>());
            m_Custody = GetEntityQuery(ComponentType.ReadOnly<SkiCustodyVehicle>());   // Deleted ones count: the frame the last one is deleted still cuts
            m_Carts = GetEntityQuery(ComponentType.ReadOnly<Game.Vehicles.AmusementRideCart>());   // Deleted ones count (see m_Custody)
            m_GoneVehicles = GetEntityQuery(ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Passenger>(), ComponentType.Exclude<Temp>());
            m_Candidates = new NativeList<Entity>(16, Allocator.Persistent);
            m_Read = new NativeArray<int>(1, Allocator.Persistent);
            Mod.Log.Info($"{nameof(SkiGroupCutSystem)} created");
        }

        protected override void OnDestroy()
        {
            if (m_Candidates.IsCreated)
                m_Candidates.Dispose();
            if (m_Read.IsCreated)
                m_Read.Dispose();
            base.OnDestroy();
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            if (m_InGame && m_GoneTotal > 0)
                Mod.Log.Info($"Riders [groupcut]: the city closes with {m_GoneTotal} removed vehicles whose leader still had walking followers, " +
                             $"{m_GoneFollowers} followers cut, {m_GoneUnlogged} vehicles since the last line");
            m_InGame = false;
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_InGame = mode == GameMode.Game;
            m_FullPending = m_InGame;
            m_NoneLastFrame = false;
            m_AnyRemoved = m_InGame;   // a save can hold the passengers of a removed vehicle
            m_RemovedAt = m_Simulation.frameIndex;
            m_Frames = m_CutTotal = m_LeaderSeated = m_FollowerSeated = m_Ours = m_Pets = m_Lines = 0;
            m_Scanned = 0;
            m_GoneTotal = m_GoneFollowers = m_GoneLinesToday = m_GoneUnlogged = 0;
            m_GoneDay = 0;
            if (m_InGame)
                CutStaleAtLoad();
            if (m_InGame)
                SkiLog.Armed("Riders [groupcut]", "Riders [groupcut]: ARMED - a walking group member whose leader or itself sits in a vehicle without a Passenger " +
                             "buffer is cut from its group in ModificationEnd, before the frame's simulation boards it (0 cuts this load); so is a walking " +
                             "follower whose leader's vehicle is removed, in every city");
        }

        private int m_PerfSlot;   // SkiPerfMeter: this system's slot in the perf self-report (0 until its first update)

        protected override void OnUpdate()
        {
            long perfT0 = SkiPerfMeter.Begin();
            OnUpdateBody();
            SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiGroupCutSystem), perfT0);
        }

        private void OnUpdateBody()
        {
            if (m_InGame && !m_GoneVehicles.IsEmptyIgnoreFilter)
                CutOnVehicleGone();
            bool anyOurs = m_InGame && (!m_Custody.IsEmptyIgnoreFilter || !m_Carts.IsEmptyIgnoreFilter);
            bool holds = PerfScaleRules.GoneHolds(m_AnyRemoved, m_RemovedAt, m_Simulation.frameIndex);
            bool runs = PerfScaleRules.GroupCutRuns(m_InGame, anyOurs, holds, m_NoneLastFrame, m_FullPending, out bool full);
            m_AnyRemoved = holds;
            m_NoneLastFrame = m_InGame && !anyOurs;   // a full pass when the first custody vehicle comes
            if (!runs)
                return;
            m_FullPending = false;
            if (full)
                m_Members.ResetFilter();
            try
            {
                if (m_Members.IsEmpty)
                    return;
                Collect();
            }
            finally
            {
                if (full)
                    m_Members.SetChangedVersionFilter(ComponentType.ReadOnly<GroupMember>());
            }
            if (m_Cuts.Count == 0)
                return;
            int cut = m_Riders.CutFromGroups(m_Cuts);
            m_CutTotal += cut;
            m_Frames++;
            if (m_Lines < 20 || m_CutTotal / 50 != (m_CutTotal - cut) / 50)
            {
                m_Lines++;
                Mod.Log.Info($"Riders [groupcut]: {cut} of {m_Cuts.Count} follower(s) cut from a walking group at frame {m_Simulation.frameIndex} " +
                             $"(full pass {full}); this load {m_CutTotal} cut in {m_Frames} frames: leader seated {m_LeaderSeated}, follower " +
                             $"seated {m_FollowerSeated}, on a custody vehicle or ride cart {m_Ours}, pets {m_Pets}; {m_Scanned} members read");
            }
        }

        // ---------------------------------------------------------------- part 2: the leader's vehicle is removed

        /// <summary>The vehicles tagged Deleted this frame (they stand until Cleanup): each walking follower of a passenger that leads a
        /// group leaves the group now. The next simulation step would let it board the destroyed vehicle.</summary>
        private void CutOnVehicleGone()
        {
            EntityManager em = EntityManager;
            m_Cuts.Clear();
            m_Gone.Clear();
            em.CompleteDependencyBeforeRO<Passenger>();
            em.CompleteDependencyBeforeRO<GroupCreature>();
            EntityTypeHandle entityType = GetEntityTypeHandle();
            BufferTypeHandle<Passenger> passengerType = GetBufferTypeHandle<Passenger>(true);
            BufferLookup<GroupCreature> groups = GetBufferLookup<GroupCreature>(true);
            using (NativeArray<ArchetypeChunk> chunks = m_GoneVehicles.ToArchetypeChunkArray(Allocator.Temp))
            {
                foreach (ArchetypeChunk chunk in chunks)
                {
                    NativeArray<Entity> vehicles = chunk.GetNativeArray(entityType);
                    BufferAccessor<Passenger> passengers = chunk.GetBufferAccessor(ref passengerType);
                    for (int i = 0; i < vehicles.Length; i++)
                    {
                        DynamicBuffer<Passenger> aboard = passengers[i];
                        if (aboard.Length > 0)
                        {
                            m_AnyRemoved = true;   // a passenger can become a leader before vanilla deletes it: part 1 watches the new groups
                            m_RemovedAt = m_Simulation.frameIndex;
                        }
                        var gone = new GoneVehicle { Vehicle = vehicles[i] };
                        for (int p = 0; p < aboard.Length; p++)
                        {
                            Entity leader = aboard[p].m_Passenger;
                            if (!groups.TryGetBuffer(leader, out DynamicBuffer<GroupCreature> group) || group.Length == 0 || !LeaderVehicleGone(em, leader))
                                continue;
                            int before = m_Cuts.Count;
                            for (int g = 0; g < group.Length; g++)
                                if (CutsGone(em, group[g].m_Creature, leader))
                                    m_Cuts.Add(new GroupCut { Follower = group[g].m_Creature, Leader = leader, Seated = false });
                            if (m_Cuts.Count == before)
                                continue;
                            gone.Leaders++;
                            gone.Followers += m_Cuts.Count - before;
                        }
                        if (gone.Followers > 0)
                            m_Gone.Add(gone);
                    }
                }
            }
            if (m_Cuts.Count == 0)
                return;
            m_GoneFollowers += m_Riders.CutFromGroups(m_Cuts);
            m_GoneTotal += m_Gone.Count;
            foreach (GoneVehicle gone in m_Gone)
                LogGone(gone);
        }

        /// <summary>One line per removed vehicle, at most SkiPartyRules.GoneLinesPerDay per game day. The totals stand in every line, so a
        /// vehicle without a line still counts in the next one (or in the line when the city closes).</summary>
        private void LogGone(GoneVehicle gone)
        {
            if (!SkiPartyRules.GoneLogs(m_Simulation.frameIndex, ref m_GoneDay, ref m_GoneLinesToday))
            {
                m_GoneUnlogged++;
                return;
            }
            EntityManager em = EntityManager;
            Entity v = gone.Vehicle;
            string prefab = em.TryGetComponent(v, out Game.Prefabs.PrefabRef pr) && pr.m_Prefab != Entity.Null ? m_Prefabs.GetPrefabName(pr.m_Prefab) : "?";
            Entity driver = em.TryGetComponent(v, out Controller ctl) && ctl.m_Controller != Entity.Null && em.Exists(ctl.m_Controller) ? ctl.m_Controller : v;
            string stuck = !em.TryGetComponent(driver, out PathOwner path) ? "no path" : (path.m_State & PathFlags.Stuck) != 0 ? "stuck" : "not stuck";
            Mod.Log.Info($"Riders [groupcut]: '{prefab}' {SkiLog.Ent(v)} ({stuck}) was removed while a group was getting in: {gone.Followers} " +
                         $"follower(s) of {gone.Leaders} leader(s) cut at frame {m_Simulation.frameIndex}; this load {m_GoneTotal} vehicles, " +
                         $"{m_GoneFollowers} followers, {m_GoneUnlogged} vehicles without a line");
            m_GoneUnlogged = 0;
        }

        /// <summary>A save can hold a leader whose vehicle is gone (saved, or paused, before vanilla removed the leader). One pass over all
        /// group members, before the first simulation step of the load. A failure never stops the load: part 1 reads all members once more
        /// in the first frame.</summary>
        private void CutStaleAtLoad()
        {
            try
            {
                CutStale();
            }
            catch (System.Exception e)
            {
                m_Cuts.Clear();
                Mod.Log.Error($"!!! Riders [groupcut]: the load check failed ({e.GetType().Name}: {e.Message}); the load goes on, and the first " +
                              "frame reads the groups again");
            }
        }

        private void CutStale()
        {
            EntityManager em = EntityManager;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            int read, cut = 0;
            m_Cuts.Clear();
            m_Members.ResetFilter();
            try
            {
                using (NativeArray<Entity> bodies = m_Members.ToEntityArray(Allocator.Temp))
                using (NativeArray<GroupMember> members = m_Members.ToComponentDataArray<GroupMember>(Allocator.Temp))
                {
                    read = bodies.Length;
                    for (int i = 0; i < bodies.Length; i++)
                        if (LeaderVehicleGone(em, members[i].m_Leader) && CutsGone(em, bodies[i], members[i].m_Leader))
                            m_Cuts.Add(new GroupCut { Follower = bodies[i], Leader = members[i].m_Leader, Seated = false });
                }
            }
            finally
            {
                m_Members.SetChangedVersionFilter(ComponentType.ReadOnly<GroupMember>());
            }
            if (m_Cuts.Count > 0)
                cut = m_Riders.CutFromGroups(m_Cuts);
            Mod.Log.Info($"Riders [groupcut]: load check read {read} group members in {SkiFrameCost.Ms(t0):F2} ms, {cut} cut from a leader whose " +
                         "vehicle is gone");
        }

        /// <summary>The creature sits in a vehicle that is gone or goes this frame, or whose controller (the one vanilla boards) does.</summary>
        internal static bool LeaderVehicleGone(EntityManager em, Entity creature)
        {
            if (creature == Entity.Null || !em.Exists(creature) || !em.TryGetComponent(creature, out CurrentVehicle cv))
                return false;
            bool lives = Stands(em, cv.m_Vehicle);
            bool controlled = lives && em.TryGetComponent(cv.m_Vehicle, out Controller ctl) && ctl.m_Controller != Entity.Null;
            return SkiPartyRules.VehicleGone(true, lives, controlled, controlled && Stands(em, em.GetComponentData<Controller>(cv.m_Vehicle).m_Controller));
        }

        private static bool Stands(EntityManager em, Entity e) => e != Entity.Null && em.Exists(e) && !em.HasComponent<Deleted>(e);

        /// <summary>This follower of a leader whose vehicle is gone is cut (SkiPartyRules.CutsOnVehicleGone).</summary>
        private static bool CutsGone(EntityManager em, Entity follower, Entity leader) =>
            Stands(em, follower) && em.TryGetComponent(follower, out GroupMember gm) && gm.m_Leader == leader &&
            SkiPartyRules.CutsOnVehicleGone(true, em.HasComponent<Game.Creatures.Resident>(follower), em.HasComponent<CurrentVehicle>(follower));

        // ---------------------------------------------------------------- part 1: a vehicle without a Passenger buffer

        /// <summary>The followers to cut, from the changed chunks (or all, on the load's full pass) into m_Cuts. The Burst job applies the
        /// crash's test (CutJob.Unboardable = Unboardable below, on lookups); the main thread re-checks only its candidates.</summary>
        private void Collect()
        {
            m_Cuts.Clear();
            m_Candidates.Clear();
            m_Read[0] = 0;
            if (!GameLayoutGuardSystem.BurstOk(nameof(SkiGroupCutBurst)))
            {
                CollectManaged();   // a game patch resized a struct the Burst job reads: the same test on the main thread
                return;
            }
            new SkiGroupCutBurst.CutJob
            {
                EntityType = GetEntityTypeHandle(),
                MemberType = GetComponentTypeHandle<GroupMember>(true),
                Vehicles = GetComponentLookup<CurrentVehicle>(true),
                Passengers = GetBufferLookup<Passenger>(true),
                Controllers = GetComponentLookup<Controller>(true),
                Exists = GetEntityStorageInfoLookup(),
                Candidates = m_Candidates,
                Read = m_Read,
            }.Schedule(m_Members, Dependency).Complete();   // the cut must land this frame
            m_Scanned += m_Read[0];
            ResolveCandidates();
        }

        /// <summary>The fallback of the Burst job: the same members, the same test (Unboardable on EntityManager), on the main thread.</summary>
        private void CollectManaged()
        {
            EntityManager em = EntityManager;
            using (NativeArray<Entity> bodies = m_Members.ToEntityArray(Allocator.Temp))
            using (NativeArray<GroupMember> members = m_Members.ToComponentDataArray<GroupMember>(Allocator.Temp))
            {
                m_Scanned += bodies.Length;
                for (int i = 0; i < bodies.Length; i++)
                {
                    if (Unboardable(em, bodies[i], out _) || Unboardable(em, members[i].m_Leader, out _) || LeaderVehicleGone(em, members[i].m_Leader))
                    {
                        m_Candidates.Add(bodies[i]);
                        m_Candidates.Add(members[i].m_Leader);
                    }
                }
            }
            ResolveCandidates();
        }

        private void ResolveCandidates()
        {
            EntityManager em = EntityManager;
            for (int i = 0; i + 1 < m_Candidates.Length; i += 2)
            {
                Entity f = m_Candidates[i], l = m_Candidates[i + 1];
                bool followerSeated = Unboardable(em, f, out bool fOurs);
                bool leaderSeated = Unboardable(em, l, out bool lOurs);
                bool leaderGone = LeaderVehicleGone(em, l) && CutsGone(em, f, l);   // a new group around a leader whose vehicle is gone
                if (!SkiPartyRules.CutsFollower(followerSeated, leaderSeated) && !leaderGone)
                    continue;
                m_Cuts.Add(new GroupCut { Follower = f, Leader = l, Seated = em.HasComponent<CurrentVehicle>(f) });
                if (leaderSeated) m_LeaderSeated++;
                if (followerSeated) m_FollowerSeated++;
                if (fOurs || lOurs) m_Ours++;
                if (!em.HasComponent<Game.Creatures.Resident>(f)) m_Pets++;
            }
        }

        /// <summary>A creature that sits in a vehicle a follower cannot board: the vehicle, or its controller (the one vanilla boards),
        /// has no Passenger buffer. Ours: the vehicle carries SkiCustodyVehicle or is an amusement ride cart (our chairs).</summary>
        internal static bool Unboardable(EntityManager em, Entity creature, out bool ours)
        {
            ours = false;
            if (creature == Entity.Null || !em.Exists(creature) || !em.TryGetComponent(creature, out CurrentVehicle cv) || cv.m_Vehicle == Entity.Null ||
                !em.Exists(cv.m_Vehicle))
                return false;
            Entity v = cv.m_Vehicle;
            ours = em.HasComponent<SkiCustodyVehicle>(v) || em.HasComponent<Game.Vehicles.AmusementRideCart>(v);
            bool controlled = em.TryGetComponent(v, out Controller ctl) && ctl.m_Controller != Entity.Null && em.Exists(ctl.m_Controller);
            return SkiPartyRules.Unboardable(true, em.HasBuffer<Passenger>(v), controlled, controlled && em.HasBuffer<Passenger>(ctl.m_Controller));
        }
    }

    /// <summary>The Burst part of the group cut, in a class of its own (not a system): the layout guard never switches it off. When a
    /// game patch resized a struct the job reads (GameLayoutGuardSystem.BurstOk is false), SkiGroupCutSystem walks the same members
    /// on the main thread instead, so the crash guard keeps working.</summary>
    internal static class SkiGroupCutBurst
    {
        /// <summary>The worker part of Collect: every member of a changed chunk whose follower or leader sits in an unboardable vehicle
        /// goes to Candidates as (follower, leader), and so does one whose leader's vehicle no longer exists.</summary>
        [BurstCompile]
        internal struct CutJob : IJobChunk
        {
            [ReadOnly] public EntityTypeHandle EntityType;
            [ReadOnly] public ComponentTypeHandle<GroupMember> MemberType;
            [ReadOnly] public ComponentLookup<CurrentVehicle> Vehicles;
            [ReadOnly] public BufferLookup<Passenger> Passengers;
            [ReadOnly] public ComponentLookup<Controller> Controllers;
            [ReadOnly] public EntityStorageInfoLookup Exists;
            public NativeList<Entity> Candidates;
            public NativeArray<int> Read;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Entity> bodies = chunk.GetNativeArray(EntityType);
                NativeArray<GroupMember> members = chunk.GetNativeArray(ref MemberType);
                Read[0] += bodies.Length;
                for (int i = 0; i < bodies.Length; i++)
                {
                    Entity f = bodies[i], l = members[i].m_Leader;
                    if (Unboardable(f) || Unboardable(l) || Gone(l))   // = SkiPartyRules.CutsFollower, and VehicleGone
                    {
                        Candidates.Add(f);
                        Candidates.Add(l);
                    }
                }
            }

            /// <summary>The managed LeaderVehicleGone on lookups, without the Deleted test (part 2 sees every vehicle in its Deleted frame).</summary>
            private bool Gone(Entity creature)
            {
                if (creature == Entity.Null || !Exists.Exists(creature) || !Vehicles.TryGetComponent(creature, out CurrentVehicle cv))
                    return false;
                return cv.m_Vehicle == Entity.Null || !Exists.Exists(cv.m_Vehicle) ||
                       (Controllers.TryGetComponent(cv.m_Vehicle, out Controller ctl) && ctl.m_Controller != Entity.Null && !Exists.Exists(ctl.m_Controller));
            }

            /// <summary>The managed Unboardable above on lookups (SkiPartyRules.Unboardable inlined: Burst calls no managed class).</summary>
            private bool Unboardable(Entity creature)
            {
                if (creature == Entity.Null || !Exists.Exists(creature) || !Vehicles.TryGetComponent(creature, out CurrentVehicle cv) ||
                    cv.m_Vehicle == Entity.Null || !Exists.Exists(cv.m_Vehicle))
                    return false;
                Entity v = cv.m_Vehicle;
                bool controlled = Controllers.TryGetComponent(v, out Controller ctl) && ctl.m_Controller != Entity.Null && Exists.Exists(ctl.m_Controller);
                return !Passengers.HasBuffer(v) || (controlled && !Passengers.HasBuffer(ctl.m_Controller));
            }
        }
    }
}
