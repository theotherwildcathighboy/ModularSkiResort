// SkiGroupCutSystem (r75, the r73 field crash): no vanilla walking group keeps a member that sits in a vehicle without a Passenger
// buffer (our custody vehicles: anchors, chairs, cabins, carriages, ski carriers) when the frame's simulation steps run.
//
// The crash (four dumps of 2026-12-10, r73-check): an access violation in Burst's shared memcpy inside ResidentAISystem.BoardingJob,
// TryEnterVehicle `m_Passengers[vehicle].Add` (ResidentAISystem.cs:3984, 1.7.0f1: no HasBuffer check; the job's BufferLookup at
// offset 0x3c0 is m_Passengers). A release build has no safety checks: the lookup of a vehicle without the buffer returns a garbage
// header, and the grow copy reads it. The boarding is a follower's (TickGroupMemberWalking :1386-1401: the leader has CurrentVehicle, the
// follower reached its lane end) or a pet's (PetAISystem's own m_Passengers). The group itself is new: vanilla GroupSystem pairs creatures
// with TripSource, the same source and the same target (GroupSystem.cs:140-372), and TripResetSystem (Modification4, :243) puts TripSource
// on an EXISTING creature when its citizen gets a new trip (TripNeededSystem.cs:1677) - a rider in our custody included. GroupSystem runs
// in Modification5 and its barrier plays there (SystemOrder.cs:84/:92/:207), after SkiRiderSystem's GroupGuard (Modification4B): the
// guard released such riders one frame late ("Riders [group]" lines seconds before two of the crashes), and a follower whose update
// slot came in between boarded our vehicle. Outings (r69) made it frequent: a meeting moves a whole household at once.
//
// The fix: ModificationEnd runs after ModificationBarrier5 played and before the frame's GameSimulation steps (MainLoop, then Cleanup,
// then LateUpdate with SimulationSystem: GameManager.cs:2493-2509, SystemOrder.cs:60/:74, SimulationSystem.cs:272-293), so every group
// GroupSystem formed this frame is seen before any boarding. A follower whose leader, or which itself, sits in
// a vehicle without a Passenger buffer (or whose vehicle's controller has none: vanilla boards the controller, :1392-1399) is cut from
// its group (SkiRiderSystem.CutFromGroups: the second writer of gate GROUPCUT). The test is the crash's own precondition, so it covers
// every vehicle kind of ours and never touches a vanilla vehicle group (vanilla vehicles carry the buffer). Only chunks whose GroupMember
// changed since the last update are read (a new member is a structural add; a new leader is a lookup write: both bump the chunk), plus
// one full pass per load.
// Phase: ModificationEnd (Mod.cs), LOAD-BEARING: it must run after Modification5 and before the frame's GameSimulation. Main thread,
// EntityManager (a structural change only in a frame that cuts). Memory only: nothing saved.
// LOG: "Riders [groupcut]" per frame that cuts (the first 20 of a load, then every 50th cut), totals included; one ARMED line per load.

using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Creatures;
using Game.Simulation;
using Game.Tools;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Purpose = Colossal.Serialization.Entities.Purpose;

namespace SkiResortMod.Systems
{
    /// <summary>One cut: a follower leaves its group (r75). Seated: the follower itself sits in a vehicle (no path reset, custody owns it).</summary>
    public struct GroupCut
    {
        public Entity Follower, Leader;
        public bool Seated;
    }

    public sealed partial class SkiGroupCutSystem : GameSystemBase
    {
        private EntityQuery m_Members;
        private SkiRiderSystem m_Riders;
        private SimulationSystem m_Simulation;
        private bool m_InGame, m_FullPending;
        private readonly List<GroupCut> m_Cuts = new List<GroupCut>();
        private int m_Frames, m_CutTotal, m_LeaderSeated, m_FollowerSeated, m_Ours, m_Pets, m_Lines;
        private long m_Scanned;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Riders = World.GetOrCreateSystemManaged<SkiRiderSystem>();
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Members = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Creature>(), ComponentType.ReadOnly<GroupMember>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            m_Members.SetChangedVersionFilter(ComponentType.ReadOnly<GroupMember>());
            Mod.Log.Info($"{nameof(SkiGroupCutSystem)} created");
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            m_InGame = false;
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_InGame = mode == GameMode.Game;
            m_FullPending = m_InGame;
            m_Frames = m_CutTotal = m_LeaderSeated = m_FollowerSeated = m_Ours = m_Pets = m_Lines = 0;
            m_Scanned = 0;
            if (m_InGame)
                SkiLog.Armed("Riders [groupcut]", "Riders [groupcut]: ARMED - a walking group member whose leader or itself sits in a vehicle without a Passenger " +
                             "buffer is cut from its group in ModificationEnd, before the frame's simulation boards it (0 cuts this load)");
        }

        protected override void OnUpdate()
        {
            if (!m_InGame)
                return;
            bool full = m_FullPending;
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

        /// <summary>The followers to cut, from the changed chunks (or all, on the load's full pass) into m_Cuts.</summary>
        private void Collect()
        {
            m_Cuts.Clear();
            EntityManager em = EntityManager;
            using (NativeArray<Entity> bodies = m_Members.ToEntityArray(Allocator.Temp))
            using (NativeArray<GroupMember> members = m_Members.ToComponentDataArray<GroupMember>(Allocator.Temp))
            {
                m_Scanned += bodies.Length;
                for (int i = 0; i < bodies.Length; i++)
                {
                    Entity f = bodies[i], l = members[i].m_Leader;
                    bool followerSeated = Unboardable(em, f, out bool fOurs);
                    bool leaderSeated = Unboardable(em, l, out bool lOurs);
                    if (!SkiPartyRules.CutsFollower(followerSeated, leaderSeated))
                        continue;
                    m_Cuts.Add(new GroupCut { Follower = f, Leader = l, Seated = em.HasComponent<CurrentVehicle>(f) });
                    if (leaderSeated) m_LeaderSeated++;
                    if (followerSeated) m_FollowerSeated++;
                    if (fOurs || lOurs) m_Ours++;
                    if (!em.HasComponent<Game.Creatures.Resident>(f)) m_Pets++;
                }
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
}
