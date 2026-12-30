// SkiRiderSystem.Group - no walking group in custody (custody never takes a group member).
//
// Vanilla walks a household as a group: the leader carries a GroupCreature buffer, each follower a GroupMember { m_Leader }, and
// ResidentAISystem keeps a follower with its leader (decompile 1.7.0f1): on foot, with the leader in a vehicle, the follower boards the
// LEADER'S vehicle (TickGroupMemberWalking :1386-1401; TryEnterVehicle then runs `m_Passengers[vehicle].Add` with no HasBuffer check,
// :3984, and our custody vehicles have no Passenger buffer); in a vehicle, with the leader out of one, it exits (TickGroupMemberInVehicle
// :1122-1129, vanilla's ExitVehicle puts it into its leader's lane's LaneObject buffer). Either one under a custody rider leaves a stale
// entry once custody moves it, and a release build (Burst, no safety checks) dies with no exception, dump or event: a silent
// exit with day riders in custody. The intercept takes real arrivals, families included, and the ski carriers can split a
// group across custody (a follower released at a run's end while its leader still rode a chair). The seat op of the bridge never
// seats a group (TestBridgeSystem.Seat.cs filters GroupMember and leaders).
//
// The rule: a creature in a group (GroupMember, or a non-empty GroupCreature buffer) is never taken into custody (CanSeat), and one
// already in custody (from an older build's save) is released back to its group, from the rider table every frame and from every custody
// vehicle (the ski carriers' skiers are in no table) in the frame of the load and every SeatedScanEvery frames. The same scan asserts the
// custody invariant (no Disembarking, Relative kept: `Riders [assert]`). Dev seam DevGroupGuard(false) turns the release off and logs the
// trigger instead (the A/B of section 5.8).
// Families ride: the arrival intercept dissolves the group (DissolveGroup) or, with a pet or a leader who does not ski, cuts the skiing
// followers out (CutFromGroups; SkiPartyRules.PlanSplit), and seats every skier as a solo rider in the same frame. Custody still never holds a group
// member: the family is a memory-only party of ours (SkiRiderSystem.Party.cs). Gate GROUPCUT (tools/check-custody.js): no other code
// writes GroupMember / GroupCreature, and DissolveGroup is called only from a method that calls CanSeat and Board.
// vanilla GroupSystem forms new groups in Modification5, AFTER GroupGuard, and a follower of a seated rider boarded our vehicle before the
// guard's next frame. SkiGroupCutSystem (ModificationEnd) now cuts such a follower out in the same frame, through CutFromGroups (the second
// GROUPCUT writer: removes only). GroupGuard stays as the backstop (a save of an older build).

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Game.Common;
using Game.Creatures;
using Game.Objects;
using Game.Pathfind;
using Game.Tools;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;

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
            if (m_Riders.Count + m_BusRiders.Count > 0)
            {
                EntityManager em = EntityManager;
                m_GroupScratch.Clear();
                foreach (Rider r in m_Riders.Values)
                    if (Live(r.Body) && InWalkingGroup(em, r.Body))
                        m_GroupScratch.Add(r);
                foreach (Rider r in m_BusRiders.Values)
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
                        {
                            try
                            {
                                ReleaseRider(r, null);
                            }
                            catch (Exception e)
                            {
                                if (!PutOut(r.Body, "walking group", e))
                                    throw;
                            }
                        }
                        released = m_GroupScratch.Count;
                    }
                }
            }
            int skiers = 0;
            if (m_AdoptPending)
                return;   // the save's riders are not in the table yet: the first scan runs in the frame they are adopted
            bool due = released > 0 || !m_SeatsScanned || m_Frame % SeatedScanEvery == 0 || (m_DevDayOff & DayAssertEveryFrame) != 0;
            PerfScaleRules.SeatScan action = PerfScaleRules.SeatScanAction(!CustodyQuery().IsEmptyIgnoreFilter, due, !m_SeatsScanned,
                (m_DevDayOff & DayAssertEveryFrame) != 0);
            if (action != PerfScaleRules.SeatScan.None)
            {
                m_SeatsScanned = true;
                skiers = ScanCustodySeats(action);
            }
            else if (due)
                DropSeatScan();   // no custody vehicle left: a job in flight is stale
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
        /// role (the silent exits: vanilla's exit put the follower into its leader's LaneObject buffer, then our release moved it
        /// away and left a stale entry); (2) guard on, a skier on a ski carrier that walks in a group is released through the carriers'
        /// handback. Returns the skiers released.
        /// Cost: a Burst job walks the city's seated residents (Resident + CurrentVehicle) on a worker and keeps
        /// only the few on a custody vehicle that need the main thread (Disembarking, no Relative, in a walking group). The scan acts
        /// on the job of the previous scan (finished long ago: no wait) and schedules the next; the first scan of a load (and the dev
        /// every-frame assert) completes at once. No custody vehicle in the city: nothing runs.</summary>
        private int ScanCustodySeats(PerfScaleRules.SeatScan action)
        {
            EntityManager em = EntityManager;
            int released = 0;
            m_GroupSkiers.Clear();
            bool burstOk = GameLayoutGuardSystem.BurstOk(nameof(SkiSeatScanBurst));
            if (!burstOk)
            {
                // a game patch resized a struct the Burst job reads: the old main-thread walk over every seated resident, same hits
                DropSeatScan();
                m_SeatHitsLive.Clear();
                using (NativeArray<Entity> bodies = m_Seated.ToEntityArray(Allocator.Temp))
                using (NativeArray<CurrentVehicle> seats = m_Seated.ToComponentDataArray<CurrentVehicle>(Allocator.Temp))
                {
                    for (int i = 0; i < bodies.Length; i++)
                        if (em.HasComponent<SkiCustodyVehicle>(seats[i].m_Vehicle))
                            m_SeatHitsLive.Add((bodies[i], seats[i].m_Vehicle));
                }
            }
            if (burstOk && action == PerfScaleRules.SeatScan.Now)
            {
                DropSeatScan();
                ScheduleSeatScan();
            }
            if (burstOk && m_SeatScanPending)
            {
                m_SeatScanJob.Complete();
                m_SeatScanPending = false;
                m_SeatHitsLive.Clear();
                for (int i = 0; i + 1 < m_SeatHits.Length; i += 2)
                    m_SeatHitsLive.Add((m_SeatHits[i], m_SeatHits[i + 1]));
            }
            if (burstOk && action == PerfScaleRules.SeatScan.HarvestAndSchedule)
                ScheduleSeatScan();
            {
                for (int i = 0; i < m_SeatHitsLive.Count; i++)
                {
                    (Entity c, Entity v) = m_SeatHitsLive[i];
                    // the hit is one scan old: still on that custody vehicle?
                    if (!Live(c) || !em.TryGetComponent(c, out CurrentVehicle seat) || seat.m_Vehicle != v || !em.HasComponent<SkiCustodyVehicle>(v) ||
                        !em.HasComponent<Game.Creatures.Resident>(c))
                        continue;
                    Game.Creatures.Resident res = em.GetComponentData<Game.Creatures.Resident>(c);
                    if (m_GroupGuard && (res.m_Flags & ResidentFlags.Disembarking) != 0 && em.HasComponent<Relative>(c))
                    {
                        // a rider seated before the seat cleared the flag (a save of an older build): healed before vanilla exits it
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
                                     $"in the rider table {TryRider(c, out _)}; at frame {m_Simulation.frameIndex}");
                    }
                    if (group && m_GroupGuard && !TryRider(c, out _))
                        m_GroupSkiers.Add((c, v));
                }
            }
            m_SeatHitsLive.Clear();
            foreach ((Entity c, Entity v) in m_GroupSkiers)
            {
                try
                {
                    if (ReleaseFromCarrier(c, v, Entity.Null))
                        released++;
                }
                catch (Exception e)
                {
                    if (!PutOut(c, "walking group", e))
                        throw;
                }
            }
            return released;
        }

        // Seat scan job state. m_SeatHits: (body, vehicle) pairs, flat. Completed before every reuse; disposed in OnDestroy.
        private EntityQuery m_CustodyQuery;
        private bool m_CustodyQueryMade, m_SeatScanPending;
        private JobHandle m_SeatScanJob;
        private NativeList<Entity> m_SeatHits;
        private readonly List<(Entity, Entity)> m_SeatHitsLive = new List<(Entity, Entity)>();

        /// <summary>Every live custody vehicle (SkiCustodyVehicle). IsEmptyIgnoreFilter on it is the "no lift, no carrier" early-out.</summary>
        internal EntityQuery CustodyQuery()
        {
            if (!m_CustodyQueryMade)
            {
                m_CustodyQuery = GetEntityQuery(ComponentType.ReadOnly<SkiCustodyVehicle>(), ComponentType.Exclude<Temp>());   // Deleted ones count: the last-deleted frame still scans
                m_CustodyQueryMade = true;
            }
            return m_CustodyQuery;
        }

        private void ScheduleSeatScan()
        {
            if (!m_SeatHits.IsCreated)
                m_SeatHits = new NativeList<Entity>(16, Allocator.Persistent);
            m_SeatHits.Clear();
            m_SeatScanJob = new SkiSeatScanBurst.SeatScanJob
            {
                EntityType = GetEntityTypeHandle(),
                SeatType = GetComponentTypeHandle<CurrentVehicle>(true),
                ResidentType = GetComponentTypeHandle<Game.Creatures.Resident>(true),
                Custody = GetComponentLookup<SkiCustodyVehicle>(true),
                Relatives = GetComponentLookup<Relative>(true),
                Members = GetComponentLookup<GroupMember>(true),
                Groups = GetBufferLookup<GroupCreature>(true),
                Guard = m_GroupGuard,
                Hits = m_SeatHits,
            }.Schedule(m_Seated, Dependency);
            Dependency = m_SeatScanJob;
            m_SeatScanPending = true;
        }

        /// <summary>Completes and forgets a scan in flight (load, the custody vehicles gone, a scan that must run now).</summary>
        private void DropSeatScan()
        {
            m_SeatScanJob.Complete();
            m_SeatScanPending = false;
            m_SeatHitsLive.Clear();
        }

        private void DisposeSeatScan()
        {
            m_SeatScanJob.Complete();
            m_SeatScanPending = false;
            if (m_SeatHits.IsCreated)
                m_SeatHits.Dispose();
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
            DropSeatScan();
            m_GroupLogged.Clear();
            ForgetCensus();
            m_AssertLogged.Clear();   // m_GroupGuard stays: the dev A/B sets it in the menu, before the load adopts a save's riders
        }

        private readonly List<GroupMemberFacts> m_DissolveFacts = new List<GroupMemberFacts>();
        private readonly List<(int Member, DissolveOp Op)> m_DissolveOps = new List<(int, DissolveOp)>();

        /// <summary>Gate GROUPCUT: the only place that writes vanilla group state. Dissolves the walking group whose members are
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

        /// <summary>Gate GROUPCUT: the second writer of vanilla group state (SkiGroupCutSystem.cs). Each follower in
        /// <paramref name="cuts"/> leaves its group the way GroupSystem.RemoveGroupMember takes a member out (GroupSystem.cs:495-509,
        /// 1.7.0f1): GroupMember off, and a walking follower's path reset (element 0, Obsolete, elements cleared: it paths on its own). A
        /// seated follower keeps its path (custody owns it until the release resets the walker). The leader's GroupCreature buffer loses the
        /// follower's entry; the buffer itself stays, empty or not. Only removes: it never adds a group. A follower that is
        /// gone or follows another leader by now is skipped. Called from SkiGroupCutSystem in ModificationEnd and TakeParty. Returns the followers cut.</summary>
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

        /// <summary>FIRSTSYNC: the types that this file's updates take, taken once from OnCreate (tools/check-first-sync.js).</summary>
        private void TakeGroupTypes()
        {
            GetComponentLookup<Relative>(isReadOnly: true);
            GetComponentLookup<GroupMember>(isReadOnly: true);
            GetBufferLookup<GroupCreature>(isReadOnly: true);
        }
    }

    /// <summary>The Burst part of the custody seat scan, in a class of its own (not a system): the layout guard never switches it off.
    /// When a game patch resized a struct the job reads (GameLayoutGuardSystem.BurstOk is false), SkiRiderSystem walks the seated
    /// residents on the main thread instead.</summary>
    internal static class SkiSeatScanBurst
    {
        /// <summary>The seat scan's worker part: a seated resident on a custody vehicle that needs the main thread (Disembarking, no
        /// Relative, or in a walking group while the guard is on) goes to Hits as (body, vehicle). Every other seated resident of the city
        /// costs one lookup here and nothing on the main thread.</summary>
        [BurstCompile]
        internal struct SeatScanJob : IJobChunk
        {
            [ReadOnly] public EntityTypeHandle EntityType;
            [ReadOnly] public ComponentTypeHandle<CurrentVehicle> SeatType;
            [ReadOnly] public ComponentTypeHandle<Game.Creatures.Resident> ResidentType;
            [ReadOnly] public ComponentLookup<SkiCustodyVehicle> Custody;
            [ReadOnly] public ComponentLookup<Relative> Relatives;
            [ReadOnly] public ComponentLookup<GroupMember> Members;
            [ReadOnly] public BufferLookup<GroupCreature> Groups;
            public bool Guard;
            public NativeList<Entity> Hits;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Entity> bodies = chunk.GetNativeArray(EntityType);
                NativeArray<CurrentVehicle> seats = chunk.GetNativeArray(ref SeatType);
                NativeArray<Game.Creatures.Resident> residents = chunk.GetNativeArray(ref ResidentType);
                for (int i = 0; i < bodies.Length; i++)
                {
                    Entity v = seats[i].m_Vehicle;
                    if (!Custody.HasComponent(v))
                        continue;
                    Entity c = bodies[i];
                    bool disembarking = (residents[i].m_Flags & ResidentFlags.Disembarking) != 0;
                    bool group = Members.HasComponent(c) || (Groups.TryGetBuffer(c, out DynamicBuffer<GroupCreature> g) && g.Length > 0);
                    if (disembarking || !Relatives.HasComponent(c) || (group && Guard))
                    {
                        Hits.Add(c);
                        Hits.Add(v);
                    }
                }
            }
        }
    }
}
