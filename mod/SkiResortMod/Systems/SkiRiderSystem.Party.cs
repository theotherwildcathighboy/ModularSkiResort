// SkiRiderSystem.Party - families at the arrival intercept. A family with a pet or a member without a ski day is split (PlanSplit).
//   census   (step 0) every walking group the intercept meets is looked at once per pass (by its leader) and classified: the first
//            reason that holds of pet, unclaimed member, not in reach, other (SkiPartyRules.FirstReason), or None (its skiers
//            can be taken). Per load: distinct creatures passed over, distinct groups with their last reason and size, distinct solos taken
//            in. DevDayJson "groupCensus" and the day log line. The census answers "do families matter on this city?" before any
//            custody change.
// Main thread. Memory only (nothing saved).

using System;
using System.Collections.Generic;
using Colossal.Entities;
using Game.Citizens;
using Game.Common;
using Game.Creatures;
using Game.Objects;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        /// <summary>The census sets stop growing past this many entries (memory only; a giant city then undercounts, never grows).</summary>
        private const int CensusCap = 200000;

        private readonly HashSet<Entity> m_GroupPassed = new HashSet<Entity>();             // distinct creatures passed over in a group
        private readonly Dictionary<Entity, (byte Why, byte Size)> m_GroupCensus = new Dictionary<Entity, (byte, byte)>();   // leader -> last
        private readonly HashSet<Entity> m_SoloTaken = new HashSet<Entity>();               // distinct solos taken in
        private readonly HashSet<Entity> m_GroupPass = new HashSet<Entity>();               // leaders looked at in this intercept pass
        private readonly List<Entity> m_GroupMembers = new List<Entity>();
        private readonly List<Entity> m_SplitSkiers = new List<Entity>();   // the members ClassifyGroup lets ski (all, or the able ones of a split)
        private readonly List<(bool IsPet, bool Skis)> m_SplitFacts = new List<(bool, bool)>();
        private readonly List<int> m_SplitScratch = new List<int>();
        private readonly List<GroupCut> m_SplitCuts = new List<GroupCut>();
        private PartySplit m_GroupSplit;

        private void ForgetCensus()
        {
            m_GroupPassed.Clear();
            m_GroupCensus.Clear();
            m_SoloTaken.Clear();
            m_GroupPass.Clear();
        }

        /// <summary>The group leader of a creature in a walking group: its GroupMember leader, else itself (a leader with followers).</summary>
        private static Entity GroupLeaderOf(EntityManager em, Entity c) =>
            em.TryGetComponent(c, out GroupMember gm) ? gm.m_Leader : c;

        /// <summary>The members of the group led by <paramref name="leader"/> into m_GroupMembers (leader first, then its GroupCreature
        /// buffer). False when the leader is gone or has no buffer (a broken record: the group is passed over as Other).</summary>
        private bool GroupMembersOf(Entity leader)
        {
            m_GroupMembers.Clear();
            EntityManager em = EntityManager;
            if (!Live(leader) || !em.TryGetBuffer(leader, true, out DynamicBuffer<GroupCreature> followers))
                return false;
            m_GroupMembers.Add(leader);
            for (int i = 0; i < followers.Length; i++)
                m_GroupMembers.Add(followers[i].m_Creature);
            return true;
        }

        /// <summary>Classifies the group in m_GroupMembers (GroupMembersOf first) for the intercept at <paramref name="lodge"/>: the first
        /// reason of SkiPartyRules.FirstReason, None when every member could be taken, or the able ones of a group with a pet or a member
        /// without a ski day (m_GroupSplit, m_SplitSkiers). A member counts as claimed when its ski-day Leisure
        /// aims at the lodge, or when it is a sightseeing tourist the outing scan would take (option on, outing on its way to the lodge in
        /// the snapshot, price paid); those members go into m_GroupOuting. On None, <paramref name="deadline"/> is the earliest member
        /// deadline (DayDeadline, or an outing's stay: OutingDeadline), <paramref name="walk"/> the longest member walk to the lift's load
        /// point and <paramref name="lift"/> the lift.</summary>
        private PartySkip ClassifyGroup(Entity leader, Entity lodge, uint now, out uint deadline, out uint walk, out Entity lift)
        {
            deadline = 0u;
            walk = 0u;
            lift = Entity.Null;
            EntityManager em = EntityManager;
            bool pet = false, unclaimed = false, reach = false, other = m_GroupMembers.Count < 2;
            m_SplitFacts.Clear();
            m_SplitSkiers.Clear();
            m_GroupSplit = PartySplit.None;
            float farthest = 0f;
            bool anyDeadline = false, anyClaimed = false;
            m_GroupOuting.Clear();   // the members taken as sightseeing tourists (TakeParty reads it)
            float3 lodgePos = Live(lodge) && em.HasComponent<Transform>(lodge) ? em.GetComponentData<Transform>(lodge).m_Position : default;
            if (!Live(lodge) || !em.HasComponent<Transform>(lodge))
                other = true;
            foreach (Entity m in m_GroupMembers)
            {
                if (!Live(m))
                {
                    other = true;
                    continue;
                }
                if (!em.HasComponent<Game.Creatures.Resident>(m))
                {
                    pet = true;
                    m_SplitFacts.Add((true, false));
                    if (m == leader || !em.TryGetComponent(m, out GroupMember pm) || pm.m_Leader != leader || em.HasComponent<TripSource>(m))
                        other = true;
                    continue;
                }
                // a consistent record: the leader follows nobody, every follower follows the leader; no TripSource (GroupSystem would pair it)
                if (m == leader ? em.HasComponent<GroupMember>(m) : !em.TryGetComponent(m, out GroupMember gm) || gm.m_Leader != leader)
                    other = true;
                if (em.HasComponent<TripSource>(m))
                    other = true;
                Entity citizen = em.GetComponentData<Game.Creatures.Resident>(m).m_Citizen;
                // a claimed ski day (its Leisure at this lodge), else a sightseeing tourist whose outing heads here
                bool claimedHere = citizen != Entity.Null && m_Claimed.IsCreated && m_Claimed.Contains(citizen) &&
                                   em.TryGetComponent(citizen, out Leisure leisure) && leisure.m_TargetAgent == lodge;
                bool outingHere = !claimedHere && m_OutingPassOn && citizen != Entity.Null && OutingHeadsTo(citizen, lodge) &&
                                  !m_OutingTaken.Contains(citizen) &&    // a member taken (or adopted) today walks in, no second ride
                                  !OutingTurnedAway(citizen, lodge);   // a party the price turns away rides no lift
                m_SplitFacts.Add((false, claimedHere || outingHere));
                if (!claimedHere && !outingHere)
                {
                    unclaimed = true;
                    // it goes on to the same lodge on its own feet, or nobody of the group is taken
                    reach |= !em.HasComponent<HumanCurrentLane>(m) || em.HasComponent<CurrentVehicle>(m) || em.HasComponent<Temp>(m) ||
                             m_Riders.ContainsKey(m) || !em.TryGetComponent(m, out Target its) || its.m_Target != lodge;
                    continue;
                }
                if (!em.HasComponent<HumanCurrentLane>(m) || em.HasComponent<CurrentVehicle>(m) || em.HasComponent<Unspawned>(m) ||
                    em.HasComponent<Temp>(m) || m_Riders.ContainsKey(m) || !em.TryGetComponent(m, out Target target) || target.m_Target != lodge)
                {
                    reach = true;
                    continue;
                }
                float d = math.distance(em.GetComponentData<Transform>(m).m_Position.xz, lodgePos.xz);
                if (d > SkiLiftDayRules.InterceptRadiusM)
                {
                    reach = true;
                    continue;
                }
                farthest = math.max(farthest, d);
                uint dl;
                anyClaimed |= claimedHere;
                if (claimedHere)
                    dl = DayDeadline(em.GetComponentData<Leisure>(citizen).m_LastPossibleFrame);
                else
                {
                    dl = OutingDeadline(citizen, lodge);
                    m_GroupOuting.Add(m);
                }
                if (!anyDeadline || SkiLiftDayRules.AtOrAfter(deadline, dl))
                    deadline = dl;
                anyDeadline = true;
            }
            if (!reach && !other)
            {
                m_GroupSplit = SkiPartyRules.PlanSplit(m_SplitFacts, m_SplitScratch);
                foreach (int i in m_SplitScratch)
                    m_SplitSkiers.Add(m_GroupMembers[i]);
            }
            if (m_GroupSplit != PartySplit.None)
            {
                pet = unclaimed = false;   // the able members ski, the others go in as the game leads them
                Entity leaderCitizen = em.HasComponent<Game.Creatures.Resident>(leader) ? em.GetComponentData<Game.Creatures.Resident>(leader).m_Citizen : Entity.Null;
                Entity nearest = EntryLiftOf(lodge, leaderCitizen);
                lift = nearest;
                if (!SkiLiftDayRules.Intercept(farthest, lift != Entity.Null, true, now, deadline))
                    other = true;
                else
                {
                    // the party walks to one entry lift together (one draw on the leader's hash); a farther one that fails MayBoard falls
                    // back to the nearest
                    lift = EntryLift(lodge, nearest, CitizenHash(leaderCitizen), now);
                    walk = IntakeWalk(now, GroupWalk(lodge, lift));   // The lodge wait before the 08:30 intake counts as walk
                    if (lift != nearest && !SkiLiftDayRules.MayBoard(now + walk, deadline, RideFramesAt(lift)))
                    {
                        lift = nearest;
                        walk = IntakeWalk(now, GroupWalk(lodge, lift));
                    }
                    if (!SkiLiftDayRules.MayBoard(now + walk, deadline, RideFramesAt(lift)))
                        other = true;
                    else if (!anyClaimed && m_GroupOuting.Count > 0)
                    {
                        // a party of sightseeing tourists taken in before the first chair: one staggered start (the leader's draw), the
                        // stays from then (SkiOutingRules.StartAt, ShiftDeadline)
                        uint start = OutingStartAt(leaderCitizen, now + walk);
                        uint shift = start - (now + walk);
                        if (shift > 0u && OutingClosing(lodge, out uint closing))
                        {
                            uint later = SkiOutingRules.ShiftDeadline(deadline, shift, closing);
                            if (SkiLiftDayRules.MayBoard(start, later, RideFramesAt(lift)))
                            {
                                walk += shift;
                                deadline = later;
                            }
                        }
                    }
                }
            }
            return SkiPartyRules.FirstReason(pet, unclaimed, reach, other);
        }

        /// <summary>A walk of <paramref name="walk"/> frames from <paramref name="now"/> stretched so it ends no earlier than the 08:30
        /// intake (SkiLiftDayRules.IntakeReadyAt): the party waits inside the lodge, its boot walk planned to end then.</summary>
        private uint IntakeWalk(uint now, uint walk) => SkiLiftDayRules.IntakeReadyAt(now, walk, SkiDayRules.HourOf(m_Time.normalizedTime)) - now;

        /// <summary>The longest walk of the group's skiers (m_SplitSkiers) to this lift's load point, frames; never shorter than the route
        /// from the lodge's door (EntryWalkFrames).</summary>
        private uint GroupWalk(Entity lodge, Entity lift)
        {
            EntityManager em = EntityManager;
            float3 load = LoadPointOf(lift);
            uint walk = 0u;
            foreach (Entity m in m_SplitSkiers)
                if (Live(m) && em.HasComponent<Transform>(m))
                    walk = math.max(walk, SkiLiftDayRules.WalkFrames(math.distance(em.GetComponentData<Transform>(m).m_Position.xz, load.xz)));
            return EntryWalkFrames(lodge, lift, walk);
        }

        /// <summary>The intercept met <paramref name="creature"/> walking in a group toward <paramref name="lodge"/>: the group is looked
        /// at once per pass (by its leader), classified and counted. A group with no reason to walk on (PartySkip.None) is taken as a party
        /// (TakeParty) while the pass has room for all its members; any other walks on as vanilla does. Two callers: the claimed ski days'
        /// intercept and the outing scan (SkiRiderSystem.Outings.cs), which counts a group that walks on as "group could not ride". A
        /// member may be a claimed ski day or, with the option on, a sightseeing tourist whose outing heads to this lodge and whose party
        /// the ticket price does not turn away (ClassifyGroup); each member keeps its own kind (Rider.Outing), the party the earliest
        /// deadline. A family that could be taken walks on to the lodge's door first, watched by its leader (SkiRiderSystem.Door.cs), which
        /// calls again with <paramref name="atDoor"/>.</summary>
        private void InterceptGroup(Entity creature, Entity lodge, uint now, ref int taken, bool atDoor = false)
        {
            try
            {
                InterceptGroupNow(creature, lodge, now, ref taken, atDoor);
            }
            catch (Exception e)
            {
                if (!PutOut(creature, "family intake", e))   // the group walks on as the game leads it
                    throw;
            }
        }

        private void InterceptGroupNow(Entity creature, Entity lodge, uint now, ref int taken, bool atDoor)
        {
            EntityManager em = EntityManager;
            Entity leader = GroupLeaderOf(em, creature);
            if (!atDoor && m_DoorWatched.Contains(leader))
                return;   // on its way to the door
            if (!m_GroupPass.Add(leader) && !atDoor)
            {
                m_GroupSkipped++;
                return;
            }
            PartySkip why;
            uint deadline = 0u, walk = 0u;
            Entity lift = Entity.Null;
            if (!GroupMembersOf(leader))
            {
                m_GroupMembers.Clear();
                m_GroupMembers.Add(creature);
                why = PartySkip.Other;
            }
            else
                why = ClassifyGroup(leader, lodge, now, out deadline, out walk, out lift);
            if (!atDoor && why == PartySkip.None && m_PartiesOn && FamilyWalksOn(leader, lodge, deadline, now))
                return;
            bool took = why == PartySkip.None && m_PartiesOn && taken + m_SplitSkiers.Count <= InterceptCap &&
                        TakeParty(leader, lodge, now, deadline, walk, lift, ref taken);
            CensusGroup(leader, why, !took);
            if (!took)
                m_GroupSkipped++;
        }

        /// <summary>WatchToDoor for a family by its leader: true while the leader walks on to the door.</summary>
        private bool FamilyWalksOn(Entity leader, Entity lodge, uint deadline, uint now)
        {
            EntityManager em = EntityManager;
            float3 at = em.GetComponentData<Transform>(leader).m_Position;
            float toLodge = math.distance(at.xz, em.GetComponentData<Transform>(lodge).m_Position.xz);
            return WatchToDoor(leader, em.GetComponentData<Game.Creatures.Resident>(leader).m_Citizen, lodge, at, toLodge, deadline,
                               m_GroupOuting.Contains(leader), true, now);
        }

        // ================================================================ the party table (memory only, rebuilt at a load)

        /// <summary>A family in custody: the members of one dissolved walking group (or, after a load, the day riders of one household at
        /// one lodge). Memory only. A member leaves the party when it leaves custody (ReleaseRider, vanished, lost); a party of one is gone.</summary>
        private sealed class Party
        {
            public int Id, Key;                 // Key: the leader's entity index at the intercept (the line order's party key)
            public Entity Household, Lodge;
            public uint Deadline;               // the members' earliest DayDeadline
            public readonly List<Entity> Members = new List<Entity>();
            public bool Waiting;                // (step 3) regrouping in a line since WaitSince
            public uint WaitSince;
            public Entity WaitAt;               // the base station of that wait: a wait at another station starts again (WaitStart)
            public Entity BoardingAt;           // (step 3) boarding at this base since BoardingSince (a party larger than a carrier)
            public uint BoardingSince;
            public bool Leaving;                // (step 3) one member started home: the rest of the line follows in the same pass
            public bool HomeWait;               // (step 4) going home: members wait at HomeBase until complete or the regroup cap
            public uint HomeSince;
            public Entity HomeBase;
            public bool Rerouted;               // Close lift rerouted a member from RerouteFrom to RerouteTo (NoteReroute)
            public uint ReroutedAt;             // the arrival at RerouteTo (the reroute frame plus the walk): the hold counts from it
            public Entity RerouteFrom, RerouteTo;
            public uint RerouteWalk;            // the walk between the two lines (frames)
            public int RerouteHeldPeak;         // the most members held at once in this reroute (regroupRerouteHeld counts the rise)
        }

        private readonly Dictionary<int, Party> m_Parties = new Dictionary<int, Party>();
        private readonly Dictionary<Entity, int> m_PartyOf = new Dictionary<Entity, int>();   // creature -> party id
        private readonly List<Party> m_PartyScratch = new List<Party>();
        private int m_NextParty = 1;
        private bool m_PartiesOn = true;   // dev seam (bridge rider parties): off = groups walk on without family parties
        private int m_PartiesTaken, m_PartyMembersTaken, m_PartyRefused, m_PartyPartial, m_PartiesEnded, m_PartiesSplit, m_PartyStayed;
        private string m_FirstPartyLine;   // the first family's line, written after the frame's timer (FlushTakeLines)

        /// <summary>The take's once-per-load line, after the frame's timer (the take's own cost holds no log write).</summary>
        private void FlushTakeLines()
        {
            if (m_FirstPartyLine == null)
                return;
            Mod.Log.Info(m_FirstPartyLine);
            m_FirstPartyLine = null;
        }

        private void ForgetParties()
        {
            m_Parties.Clear();
            m_PartyOf.Clear();
            m_NextParty = 1;
            m_PartiesTaken = m_PartyMembersTaken = m_PartyRefused = m_PartyPartial = m_PartiesEnded = m_PartiesSplit = m_PartyStayed = 0;
            ForgetPartyLine();
            ForgetPartyLoad();
        }

        /// <summary>The party id of a creature in custody (0 = none). SkiCarrierSystem reads it at the top handoff and at a run's end.</summary>
        internal int PartyOf(Entity creature) => m_PartyOf.TryGetValue(creature, out int id) ? id : 0;

        /// <summary>The members of party <paramref name="id"/> (none when it is gone).</summary>
        internal void PartyMembers(int id, List<Entity> into)
        {
            into.Clear();
            if (m_Parties.TryGetValue(id, out Party p))
                into.AddRange(p.Members);
        }

        private Party PartyOfRider(Entity creature) =>
            m_PartyOf.TryGetValue(creature, out int id) && m_Parties.TryGetValue(id, out Party p) ? p : null;

        private Party NewParty(Entity household, Entity lodge, uint deadline, int key)
        {
            var p = new Party { Id = m_NextParty++, Key = key, Household = household, Lodge = lodge, Deadline = deadline };
            if (m_NextParty <= 0)
                m_NextParty = 1;   // never 0 (= no party) after a wrap
            m_Parties[p.Id] = p;
            return p;
        }

        private void JoinParty(Party p, Entity creature)
        {
            if (p.Members.Contains(creature))
                return;
            p.Members.Add(creature);
            m_PartyOf[creature] = p.Id;
        }

        /// <summary>A member leaves custody (released, vanished, lost): it leaves its party; a party left with one member is gone (the
        /// last member rides on as a solo).</summary>
        private void LeaveParty(Entity creature)
        {
            if (!m_PartyOf.TryGetValue(creature, out int id))
                return;
            m_PartyOf.Remove(creature);
            if (!m_Parties.TryGetValue(id, out Party p))
                return;
            p.Members.Remove(creature);
            if (p.Members.Count < 2)
                EndParty(p);
        }

        private void EndParty(Party p)
        {
            foreach (Entity m in p.Members)
                if (m_PartyOf.TryGetValue(m, out int id) && id == p.Id)
                    m_PartyOf.Remove(m);
            p.Members.Clear();
            if (m_Parties.Remove(p.Id))
                m_PartiesEnded++;
        }

        /// <summary>The household of a creature's citizen (Null when unknown).</summary>
        private Entity HouseholdOf(Entity creature)
        {
            EntityManager em = EntityManager;
            if (!Live(creature) || !em.TryGetComponent(creature, out Game.Creatures.Resident res) || res.m_Citizen == Entity.Null ||
                !em.Exists(res.m_Citizen) || !em.TryGetComponent(res.m_Citizen, out HouseholdMember hm))
                return Entity.Null;
            return hm.m_Household;
        }

        /// <summary>Takes the skiers of the classified group (ClassifyGroup said None; m_SplitSkiers, m_GroupSplit) as a party in ONE frame: the group is
        /// dissolved (DissolveGroup, all or nothing) or its skiers are cut out (CutFromGroups),
        /// then every skier is seated hidden on the line anchor of <paramref name="lift"/> as a
        /// day rider with the party's deadline (the earliest) and ReadyAt (the longest walk). A member the seat refuses after the dissolve
        /// walks on as a solo walker (safe: it is in no group any more; counted). False when nothing was taken (the group walks on).</summary>
        private bool TakeParty(Entity leader, Entity lodge, uint now, uint deadline, uint walk, Entity lift, ref int taken)
        {
            Anchor a = AnchorAt(lift, SkiCustodyRules.KindLineAnchor);
            if (a == null)
                return false;
            DissolveRefusal refused = DissolveRefusal.None;
            if (m_GroupSplit == PartySplit.Cut)
            {
                m_SplitCuts.Clear();
                foreach (Entity m in m_SplitSkiers)
                    m_SplitCuts.Add(new GroupCut { Follower = m, Leader = leader });
                CutFromGroups(m_SplitCuts);   // one it did not cut still walks in the group: CanSeat refuses it below
            }
            else
                refused = DissolveGroup(leader, m_GroupMembers);
            if (refused != DissolveRefusal.None)
            {
                m_PartyRefused++;
                if (m_PartyRefused <= 20)
                    Mod.Log.Info($"Riders [party]: group of {leader.Index}:{leader.Version} ({m_GroupMembers.Count} members) not dissolved ({refused}): " +
                                 $"it walks on, at frame {now}");
                return false;
            }
            Party p = NewParty(HouseholdOf(leader), lodge, deadline, leader.Index);
            bool outingParty = false;
            if (m_GroupSplit != PartySplit.All)
            {
                m_PartiesSplit++;
                m_PartyStayed += m_GroupMembers.Count - m_SplitSkiers.Count;
                if (m_PartiesSplit == 1)
                    LogAfterFrame($"Riders [party]: first family split at frame {now}: {m_SplitSkiers.Count} ski, {m_GroupMembers.Count - m_SplitSkiers.Count} go in " +
                                  $"({m_GroupSplit}, group of {leader.Index}:{leader.Version})");
            }
            foreach (Entity m in m_SplitSkiers)
            {
                try
                {
                    if (!CanSeat(m))
                    {
                        m_PartyPartial++;   // dissolved: it walks on as a solo walker
                        continue;
                    }
                    var r = new Rider
                    {
                        Body = m, State = CustodyState.Line, Vehicle = a.Entity, Host = lift, HeldSince = now, Day = true, Deadline = deadline,
                        ReadyAt = now + walk,
                        Outing = m_GroupOuting.Contains(m),
                    };
                    Board(r, a.Entity, float3.zero, ActivityType.Standing);
                    Hide(r);
                    PlanBootWalk(r, lodge, now, walk, p.Members.Count, false);   // side by side, one lane per member
                    JoinParty(p, m);
                    m_Intercepted++;
                    BookGuest(r.Citizen, lodge, lift);
                    if (r.Outing)
                        NoteOutingTaken(r.Citizen, !outingParty);   // one party counted once
                    outingParty |= r.Outing;
                    NoteEntry(lift, m_LodgeLift.TryGetValue(lodge, out Entity nearest) ? nearest : lift);
                    m_PartyMembersTaken++;
                    taken++;
                }
                catch (Exception e)
                {
                    if (!PutOut(m, "family intake", e))
                        throw;
                }
            }
            m_DirtyLines.Add(lift);
            if (p.Members.Count < 2)
            {
                EndParty(p);   // one member seated: a solo rider
                return true;
            }
            m_PartiesTaken++;
            if (m_PartiesTaken == 1)   // written after the frame's timer (FlushTakeLines; no log line in a timed region)
                m_FirstPartyLine = $"Riders [party]: first family taken into a lift line ({p.Members.Count} members, group of {leader.Index}:{leader.Version} " +
                                   $"dissolved) at frame {now}";
            return true;
        }

        /// <summary>Dev (bridge op rider groupline): takes the walking group of <paramref name="anyMember"/> into this base
        /// station's line as a party, as the intercept does (DissolveGroup, then CanSeat + Board each member, in line at once, visible),
        /// without the claim and reach checks: every member must already have a live Target (its lodge) and a Leisure. Returns the members
        /// seated (0 when the group is no group, the dissolve refused or the station has no lift). Main thread.</summary>
        public int DevSeatPartyInLine(Entity anyMember, Entity baseStation)
        {
            if (!m_InGame || m_Disabled || !Live(anyMember) || !Live(baseStation) || !m_BaseLoop.ContainsKey(baseStation))
                return 0;
            if (!m_PartiesOn)
            {
                Mod.Log.Info("Riders [dev]: groupline refused: families are switched off (rider parties {on:false})");
                return 0;   // no party exists while off
            }
            EntityManager em = EntityManager;
            Entity leader = GroupLeaderOf(em, anyMember);
            if (!GroupMembersOf(leader) || m_GroupMembers.Count < 2)
                return 0;
            uint now = m_Simulation.frameIndex;
            uint deadline = 0u;
            bool any = false;
            Entity lodge = Entity.Null;
            foreach (Entity m in m_GroupMembers)
            {
                if (!em.TryGetComponent(m, out Game.Creatures.Resident res) || !em.TryGetComponent(m, out Target t) || !Live(t.m_Target) ||
                    res.m_Citizen == Entity.Null || !em.TryGetComponent(res.m_Citizen, out Leisure l))
                    return 0;
                lodge = t.m_Target;
                uint dl = DayDeadline(l.m_LastPossibleFrame);
                deadline = any ? SkiPartyRules.EarlierDeadline(deadline, dl) : dl;
                any = true;
            }
            Anchor a = AnchorAt(baseStation, SkiCustodyRules.KindLineAnchor);
            if (a == null || DissolveGroup(leader, m_GroupMembers) != DissolveRefusal.None)
                return 0;
            Party p = NewParty(HouseholdOf(leader), lodge, deadline, leader.Index);
            int seated = 0;
            foreach (Entity m in m_GroupMembers)
            {
                if (!CanSeat(m))
                    continue;
                var r = new Rider { Body = m, State = CustodyState.Line, Vehicle = a.Entity, Host = baseStation, Day = true, Deadline = deadline,
                                    HeldSince = now, ReadyAt = now };
                Board(r, a.Entity, SkiCustodyRules.SlotOffset(a.NextSlot++), ActivityType.WaitingAccess);
                JoinParty(p, m);
                seated++;
            }
            if (p.Members.Count < 2)
                EndParty(p);
            else
                m_PartiesTaken++;
            m_DirtyLines.Add(baseStation);
            Mod.Log.Info($"Riders [dev]: group of {leader.Index}:{leader.Version} taken as a party into the line of {baseStation.Index}:{baseStation.Version}: " +
                         $"{seated} of {m_GroupMembers.Count} seated, at frame {now}");
            return seated;
        }

        /// <summary>Dev seam (bridge rider parties): on = the intercept takes families, off = groups walk on (the A/B and the step 0
        /// baseline on the same build).: off also ends every party in custody (its members ride on as solos: no regroup wait, no
        /// timeout, a member waiting to go home goes now), and while off no party is rebuilt at a load or rejoined. Switching it off
        /// after a load keeps the rebuilt parties from regrouping. Returns the new value.</summary>
        public bool DevParties(bool on)
        {
            int ended = 0, members = 0;
            if (!on)
            {
                m_PartyScratch.Clear();
                m_PartyScratch.AddRange(m_Parties.Values);
                foreach (Party p in m_PartyScratch)
                {
                    members += p.Members.Count;
                    p.Waiting = p.HomeWait = false;   // ended, not sampled: a wait the switch cut is no regroup wait
                    EndParty(p);
                    ended++;
                }
            }
            m_PartiesOn = on;
            Mod.Log.Info($"Riders [dev]: families at the intercept {(on ? "taken as parties" : "passed over (baseline)")}" +
                         (on ? "" : $"; {ended} famil{(ended == 1 ? "y" : "ies")} in custody ended ({members} members ride on solo), " +
                                    "no family is rebuilt or rejoined at a load while off"));
            return on;
        }

        private string PartyJson()
        {
            int members = 0;
            foreach (Party p in m_Parties.Values)
                members += p.Members.Count;
            return $"\"parties\":{m_Parties.Count},\"partyMembers\":{members},\"partiesTaken\":{m_PartiesTaken},\"partyMembersTaken\":{m_PartyMembersTaken}," +
                   $"\"partyRefused\":{m_PartyRefused},\"partyPartial\":{m_PartyPartial},\"partiesEnded\":{m_PartiesEnded},\"partiesSplit\":{m_PartiesSplit},\"partyStayed\":{m_PartyStayed},\"dissolved\":{m_Dissolved}," +
                   $"\"partiesOn\":{(m_PartiesOn ? "true" : "false")}," + PartyLineJson() + PartyLoadJson();
        }

        /// <summary>Census of one group looked at in this pass (its last reason and size per load) and, when it walks on, its members as
        /// distinct creatures passed over.</summary>
        private void CensusGroup(Entity leader, PartySkip why, bool passedOver)
        {
            int size = math.max(1, m_GroupMembers.Count);
            if (m_GroupCensus.Count < CensusCap || m_GroupCensus.ContainsKey(leader))
                m_GroupCensus[leader] = ((byte)why, (byte)math.min(size, 255));
            if (!passedOver)
                return;
            foreach (Entity m in m_GroupMembers)
                if (m_GroupPassed.Count < CensusCap)
                    m_GroupPassed.Add(m);
        }

        private void CensusSolo(Entity creature)
        {
            if (m_SoloTaken.Count < CensusCap)
                m_SoloTaken.Add(creature);
        }

        /// <summary>The census as JSON fields (DevDayJson): groups by last reason and by size, members by reason, distinct passed over.</summary>
        private string CensusJson()
        {
            var groups = new int[(int)PartySkip.Count];
            var members = new int[(int)PartySkip.Count];
            var sizes = new int[SkiPartyRules.SizeBins];
            int memberSum = 0;
            foreach (KeyValuePair<Entity, (byte Why, byte Size)> kv in m_GroupCensus)
            {
                groups[kv.Value.Why]++;
                members[kv.Value.Why] += kv.Value.Size;
                sizes[SkiPartyRules.SizeBin(kv.Value.Size)]++;
                memberSum += kv.Value.Size;
            }
            return $"\"groupCensus\":{{\"groups\":{m_GroupCensus.Count},\"members\":{memberSum},\"passedDistinct\":{m_GroupPassed.Count}," +
                   $"\"soloTakenDistinct\":{m_SoloTaken.Count},\"sizes\":[{string.Join(",", sizes)}]," +
                   $"\"why\":{{\"eligible\":{groups[0]},\"pet\":{groups[1]},\"unclaimed\":{groups[2]},\"reach\":{groups[3]},\"other\":{groups[4]}}}," +
                   $"\"whyMembers\":{{\"eligible\":{members[0]},\"pet\":{members[1]},\"unclaimed\":{members[2]},\"reach\":{members[3]},\"other\":{members[4]}}}}},";
        }

        /// <summary>The census in one phrase for the day log line.</summary>
        private string CensusText()
        {
            int eligible = 0, pet = 0, members = 0;
            foreach (KeyValuePair<Entity, (byte Why, byte Size)> kv in m_GroupCensus)
            {
                members += kv.Value.Size;
                if (kv.Value.Why == (byte)PartySkip.None) eligible++;
                else if (kv.Value.Why == (byte)PartySkip.Pet) pet++;
            }
            return $"{m_GroupCensus.Count} distinct groups ({members} members, {eligible} could ride, {pet} with a pet), " +
                   $"{m_GroupPassed.Count} distinct walkers passed over, {m_SoloTaken.Count} distinct solos taken in";
        }
    }
}
