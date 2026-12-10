// SkiRiderSystem.Group - no walking group in custody (wave 1, WAVE1-MERGE section 5.8; PIPELINE "custody never takes a group member").
//
// Vanilla walks a household as a group: the leader carries a GroupCreature buffer, each follower a GroupMember { m_Leader }, and
// ResidentAISystem keeps a follower with its leader (decompile 1.7.0f1): on foot, with the leader in a vehicle, the follower boards the
// LEADER'S vehicle (TickGroupMemberWalking :1386-1401; TryEnterVehicle then runs `m_Passengers[vehicle].Add` with no HasBuffer check,
// :3984, and our custody vehicles have no Passenger buffer); in a vehicle, with the leader out of one, it exits (TickGroupMemberInVehicle
// :1122-1129, vanilla's ExitVehicle puts it into its leader's lane's LaneObject buffer). Either one under a custody rider leaves a stale
// entry once custody moves it, and a release build (Burst, no safety checks) dies with no exception, dump or event: the wave-1 silent
// exits, every one with day riders in custody. L2's intercept took real arrivals, families included; S1a's ski carriers then split a
// group across custody (a follower released at a run's end while its leader still rode a chair: the repro, WAVE1-MERGE 5.8). L1's seat
// op never seats a group (TestBridgeSystem.Seat.cs filters GroupMember and leaders): the L1 windows never exited.
//
// The rule: a creature in a group (GroupMember, or a non-empty GroupCreature buffer) is never taken into custody (CanSeat), and one
// already in custody (a save of the wave-1 builds) is released back to its group, from the rider table every frame and from every custody
// vehicle (the ski carriers' skiers are in no table) in the frame of the load and every SeatedScanEvery frames. The same scan asserts the
// custody invariant (no Disembarking, Relative kept: `Riders [assert]`). Dev seam DevGroupGuard(false) turns the release off and logs the
// trigger instead (the A/B of section 5.8).
// T335 (families ride): the arrival intercept takes a whole family by dissolving its group first (DissolveGroup, all or nothing, the
// leader buffer cleared, never removed) and seating every member as a solo rider in the same frame. Custody still never holds a group
// member: the family is a memory-only party of ours (SkiRiderSystem.Party.cs). Gate GROUPCUT (tools/check-custody.js): no other code
// writes GroupMember / GroupCreature, and DissolveGroup is called only from a method that calls CanSeat and Board.
// r75 (the r73 crash): vanilla GroupSystem forms new groups in Modification5, AFTER GroupGuard, and a follower of a seated rider boarded
// our vehicle before the guard's next frame. SkiGroupCutSystem (ModificationEnd) now cuts such a follower out in the same frame, through
// CutFromGroups (the second GROUPCUT writer: removes only). GroupGuard stays as the backstop (a save of an older build).

using System.Collections.Generic;
using Colossal.Entities;
using Game.Creatures;
using Game.Objects;
using Game.Pathfind;
using Unity.Collections;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        private bool m_GroupGuard = true;
        private int m_GroupSkipped, m_GroupReleased;
        private readonly HashSet<Entity> m_GroupLogged = new HashSet<Entity>();
        private readonly List<Rider> m_GroupScratch = new List<Rider>();

        /// <summary>A creature that walks in a group: a follower (GroupMember) or a leader with followers (a non-empty GroupCreature
        /// buffer). Custody never takes one (header).</summary>
        internal static bool InWalkingGroup(EntityManager em, Entity c) =>
            em.HasComponent<GroupMember>(c) || (em.TryGetBuffer(c, true, out DynamicBuffer<GroupCreature> group) && group.Length > 0);

        /// <summary>Every frame with riders: a rider in a walking group is released (guard on) or logged (guard off, dev). Every
        /// SeatedScanEvery frames, and in the frame a group rider was released, the creatures on every custody vehicle are checked as well:
        /// the ski carriers' skiers are in no rider table (SkiRiderSystem.Carriers.cs), and the custody invariant is asserted.</summary>
        private void GroupGuard()
        {
            int released = 0;
            if (m_Riders.Count > 0)
            {
                EntityManager em = EntityManager;
                m_GroupScratch.Clear();
                foreach (Rider r in m_Riders.Values)
                    if (Live(r.Body) && InWalkingGroup(em, r.Body))
                        m_GroupScratch.Add(r);
                if (m_GroupScratch.Count > 0)
                {
                    if (!m_GroupGuard)
                        foreach (Rider r in m_GroupScratch)
                            LogGroupTrigger(r);
                    else
                    {
                        foreach (Rider r in m_GroupScratch)
                            ReleaseRider(r, null);
                        released = m_GroupScratch.Count;
                    }
                }
            }
            int skiers = 0;
            if (m_AdoptPending)
                return;   // the save's riders are not in the table yet: the first scan runs in the frame they are adopted
            if (released > 0 || !m_SeatsScanned || m_Frame % SeatedScanEvery == 0 || (m_DevDayOff & DayAssertEveryFrame) != 0)
            {
                m_SeatsScanned = true;
                skiers = ScanCustodySeats();
            }
            if (released + skiers == 0)
                return;
            m_GroupReleased += released + skiers;
            Mod.Log.Info($"Riders [group]: {released} rider(s) and {skiers} skier(s) in a walking group released back to their group (custody " +
                         $"never holds a group member: vanilla walks a follower out of our vehicle when its leader leaves, under our feet); " +
                         $"{m_GroupReleased} this load, at frame {m_Simulation.frameIndex}");
        }

        private const int SeatedScanEvery = 16;   // vanilla ticks a creature once per 16 frames (UpdateFrame)

        /// <summary>Every creature on a custody vehicle (SkiCustodyVehicle): (1) the invariant asserted - custody owns it, so vanilla
        /// never exits it (no ResidentFlags.Disembarking) and it keeps its Relative; a breach is logged once per creature with its group
        /// role (the wave-1 silent exits: vanilla's exit put the follower into its leader's LaneObject buffer, then our release moved it
        /// away and left a stale entry); (2) guard on, a skier on a ski carrier that walks in a group is released through the carriers'
        /// handback. Returns the skiers released.</summary>
        private int ScanCustodySeats()
        {
            EntityManager em = EntityManager;
            int released = 0;
            m_GroupSkiers.Clear();
            using (NativeArray<Entity> bodies = m_Seated.ToEntityArray(Allocator.Temp))
            using (NativeArray<CurrentVehicle> seats = m_Seated.ToComponentDataArray<CurrentVehicle>(Allocator.Temp))
            {
                for (int i = 0; i < bodies.Length; i++)
                {
                    Entity c = bodies[i], v = seats[i].m_Vehicle;
                    if (!em.HasComponent<SkiCustodyVehicle>(v))
                        continue;
                    Game.Creatures.Resident res = em.GetComponentData<Game.Creatures.Resident>(c);
                    if (m_GroupGuard && (res.m_Flags & ResidentFlags.Disembarking) != 0 && em.HasComponent<Relative>(c))
                    {
                        // a rider seated before the seat cleared the flag (a save of the wave-1 builds): healed before vanilla exits it
                        res.m_Flags &= ~SkiCustodyRelease.SeatClearFlags;
                        em.SetComponentData(c, res);
                        m_DisembarkHealed++;
                    }
                    bool exiting = (res.m_Flags & ResidentFlags.Disembarking) != 0 || !em.HasComponent<Relative>(c);
                    bool group = InWalkingGroup(em, c);
                    if (exiting && m_AssertLogged.Add(c))
                    {
                        m_AssertBreaches++;
                        string role = !group ? "not in a group" : em.TryGetComponent(c, out GroupMember gm)
                            ? $"a follower of {gm.m_Leader.Index}:{gm.m_Leader.Version} (leader in a vehicle: {em.HasComponent<CurrentVehicle>(gm.m_Leader)})"
                            : "a group leader";
                        Mod.Log.Warn($"Riders [assert]: {c.Index}:{c.Version} on custody vehicle {v.Index}:{v.Version} (kind " +
                                     $"{em.GetComponentData<SkiCustodyVehicle>(v).m_Kind}) is being exited by vanilla (Disembarking " +
                                     $"{(res.m_Flags & ResidentFlags.Disembarking) != 0}, Relative {em.HasComponent<Relative>(c)}); it is {role}; " +
                                     $"in the rider table {m_Riders.ContainsKey(c)}; at frame {m_Simulation.frameIndex}");
                    }
                    if (group && m_GroupGuard && !m_Riders.ContainsKey(c))
                        m_GroupSkiers.Add((c, v));
                }
            }
            foreach ((Entity c, Entity v) in m_GroupSkiers)
                if (ReleaseFromCarrier(c, v, Entity.Null))
                    released++;
            return released;
        }

        private readonly List<(Entity, Entity)> m_GroupSkiers = new List<(Entity, Entity)>();
        private readonly HashSet<Entity> m_AssertLogged = new HashSet<Entity>();
        private int m_AssertBreaches, m_DisembarkHealed;
        private bool m_SeatsScanned;

        /// <summary>Guard off (dev): one line per rider in a group, and one per follower that reached its lane end while its leader sits
        /// in our vehicle (the next ResidentAISystem pass boards it there and writes a Passenger buffer the vehicle does not have).</summary>
        private void LogGroupTrigger(Rider r)
        {
            EntityManager em = EntityManager;
            if (m_GroupLogged.Add(r.Body))
            {
                string role = em.TryGetComponent(r.Body, out GroupMember gm)
                    ? $"a follower of {gm.m_Leader.Index}:{gm.m_Leader.Version}"
                    : $"a leader of {em.GetBuffer<GroupCreature>(r.Body, true).Length}";
                Mod.Log.Warn($"Riders [group]: GUARD OFF - rider {r.Body.Index}:{r.Body.Version} ({r.State}, vehicle {r.Vehicle.Index}:{r.Vehicle.Version}) " +
                             $"is {role}, at frame {m_Simulation.frameIndex}");
            }
            if (!em.TryGetBuffer(r.Body, true, out DynamicBuffer<GroupCreature> followers))
                return;
            for (int i = 0; i < followers.Length; i++)
            {
                Entity f = followers[i].m_Creature;
                if (!em.Exists(f) || em.HasComponent<CurrentVehicle>(f) || !em.TryGetComponent(f, out HumanCurrentLane lane) ||
                    (lane.m_Flags & CreatureLaneFlags.EndReached) == 0 || !m_GroupLogged.Add(f))
                    continue;
                Mod.Log.Warn($"Riders [group]: GUARD OFF - follower {f.Index}:{f.Version} of rider {r.Body.Index}:{r.Body.Version} reached its lane end; " +
                             $"vanilla boards it into our vehicle {r.Vehicle.Index}:{r.Vehicle.Version} (Passenger buffer: " +
                             $"{em.HasBuffer<Game.Vehicles.Passenger>(r.Vehicle)}) at frame {m_Simulation.frameIndex}");
            }
        }

        /// <summary>Dev seam (bridge rider groupguard): the guard on (release group riders) or off (log the trigger only).</summary>
        public bool DevGroupGuard(bool on)
        {
            m_GroupGuard = on;
            m_GroupLogged.Clear();
            Mod.Log.Info($"Riders [group]: guard {(on ? "ON" : "OFF (dev A/B: group riders stay, the trigger is logged)")}");
            return on;
        }

        private void ForgetGroups()
        {
            m_GroupSkipped = m_GroupReleased = m_AssertBreaches = m_DisembarkHealed = m_Dissolved = 0;
            m_SeatsScanned = false;
            m_GroupLogged.Clear();
            ForgetCensus();
            m_AssertLogged.Clear();   // m_GroupGuard stays: the dev A/B sets it in the menu, before the load adopts a save's riders
        }

        private readonly List<GroupMemberFacts> m_DissolveFacts = new List<GroupMemberFacts>();
        private readonly List<(int Member, DissolveOp Op)> m_DissolveOps = new List<(int, DissolveOp)>();

        /// <summary>T335 (gate GROUPCUT: the only place that writes vanilla group state): dissolves the walking group whose members are
        /// <paramref name="members"/> (index 0 = <paramref name="leader"/>) the way GroupSystem.ComposeGroup dissolves a singleton, all or
        /// nothing (SkiPartyRules.PlanDissolve checks every member before any write: risk 1, a follower left with GroupMember next to a
        /// seated leader boards our vehicle). Each follower loses GroupMember and its path is reset like RemoveGroupMember
        /// (GroupSystem.cs:495-509, 1.7.0f1); the leader's GroupCreature buffer is CLEARED, never removed (risk 2: a stray follower that
        /// still points at it finds a buffer at load, GroupCreatureSystem.cs:34, and InWalkingGroup then flags the leader for GroupGuard).
        /// A member with TripSource is refused (GroupSystem would pair it again). The caller seats every member in the same frame
        /// (CanSeat + Board). Main thread, EntityManager.</summary>
        private DissolveRefusal DissolveGroup(Entity leader, List<Entity> members)
        {
            EntityManager em = EntityManager;
            m_DissolveFacts.Clear();
            foreach (Entity m in members)
            {
                bool live = Live(m);
                m_DissolveFacts.Add(new GroupMemberFacts
                {
                    Exists = live,
                    Resident = live && em.HasComponent<Game.Creatures.Resident>(m),
                    HasGroupMember = live && em.HasComponent<GroupMember>(m),
                    FollowsLeader = live && em.TryGetComponent(m, out GroupMember gm) && gm.m_Leader == leader,
                    HasTripSource = live && em.HasComponent<TripSource>(m),
                    HasBuffer = live && em.HasBuffer<GroupCreature>(m),
                });
            }
            if (members.Count == 0 || members[0] != leader)
                return DissolveRefusal.BrokenRecord;
            DissolveRefusal why = SkiPartyRules.PlanDissolve(m_DissolveFacts, m_DissolveOps);
            if (why != DissolveRefusal.None)
                return why;
            foreach ((int i, DissolveOp op) in m_DissolveOps)
            {
                Entity m = members[i];
                switch (op)
                {
                    case DissolveOp.RemoveGroupMember:
                        em.RemoveComponent<GroupMember>(m);
                        break;
                    case DissolveOp.ResetPath:
                        if (em.TryGetComponent(m, out PathOwner owner))
                        {
                            owner.m_ElementIndex = 0;
                            owner.m_State |= PathFlags.Obsolete;
                            em.SetComponentData(m, owner);
                        }
                        if (em.HasBuffer<PathElement>(m))
                            em.GetBuffer<PathElement>(m).Clear();
                        break;
                    case DissolveOp.ClearLeaderBuffer:
                        em.GetBuffer<GroupCreature>(m).Clear();   // cleared, never removed (risk 2)
                        break;
                }
            }
            m_Dissolved++;
            return DissolveRefusal.None;
        }

        private int m_Dissolved;
        private readonly List<GroupCut> m_CutLive = new List<GroupCut>();

        /// <summary>r75 (gate GROUPCUT: the second writer of vanilla group state; the r73 crash, SkiGroupCutSystem.cs): each follower in
        /// <paramref name="cuts"/> leaves its group the way GroupSystem.RemoveGroupMember takes a member out (GroupSystem.cs:495-509,
        /// 1.7.0f1): GroupMember off, and a walking follower's path reset (element 0, Obsolete, elements cleared: it paths on its own). A
        /// seated follower keeps its path (custody owns it until the release resets the walker). The leader's GroupCreature buffer loses the
        /// follower's entry; the buffer itself stays, empty or not (risk 2 of T335). Only removes: it never adds a group. A follower that is
        /// gone or follows another leader by now is skipped. Called from SkiGroupCutSystem in ModificationEnd. Returns the followers cut.</summary>
        internal int CutFromGroups(List<GroupCut> cuts)
        {
            EntityManager em = EntityManager;
            m_CutLive.Clear();
            foreach (GroupCut c in cuts)
                if (Live(c.Follower) && em.TryGetComponent(c.Follower, out GroupMember gm) && gm.m_Leader == c.Leader)
                    m_CutLive.Add(c);
            if (m_CutLive.Count == 0)
                return 0;
            using (NativeArray<Entity> followers = new NativeArray<Entity>(m_CutLive.Count, Allocator.Temp))
            {
                NativeArray<Entity> f = followers;
                for (int i = 0; i < m_CutLive.Count; i++)
                    f[i] = m_CutLive[i].Follower;
                em.RemoveComponent<GroupMember>(f);   // one structural change for the frame's cuts
            }
            foreach (GroupCut c in m_CutLive)
            {
                if (SkiPartyRules.CutResetsPath(c.Seated) && em.TryGetComponent(c.Follower, out PathOwner owner))
                {
                    owner.m_ElementIndex = 0;
                    owner.m_State |= PathFlags.Obsolete;
                    em.SetComponentData(c.Follower, owner);
                    if (em.HasBuffer<PathElement>(c.Follower))
                        em.GetBuffer<PathElement>(c.Follower).Clear();
                }
                if (!Live(c.Leader) || !em.HasBuffer<GroupCreature>(c.Leader))
                    continue;
                DynamicBuffer<GroupCreature> group = em.GetBuffer<GroupCreature>(c.Leader);   // fresh after the structural change
                for (int k = group.Length - 1; k >= 0; k--)
                    if (group[k].m_Creature == c.Follower)
                        group.RemoveAt(k);
            }
            return m_CutLive.Count;
        }

        /// <summary>Guard off (dev): an intercept that takes a walking group member is logged at once, before vanilla's next boarding
        /// pass (it runs before this system in the frame, so a follower already at its lane end boards our vehicle on the next frame).</summary>
        private void LogGroupIntercept(Entity creature, Entity anchor)
        {
            EntityManager em = EntityManager;
            string role = em.TryGetComponent(creature, out GroupMember gm)
                ? $"a follower of {gm.m_Leader.Index}:{gm.m_Leader.Version}"
                : $"a leader of {em.GetBuffer<GroupCreature>(creature, true).Length}";
            Mod.Log.Warn($"Riders [group]: GUARD OFF - intercept takes {creature.Index}:{creature.Version}, {role}, into anchor {anchor.Index}:{anchor.Version} " +
                         $"(Passenger buffer: {em.HasBuffer<Game.Vehicles.Passenger>(anchor)}) at frame {m_Simulation.frameIndex}");
        }
    }
}
