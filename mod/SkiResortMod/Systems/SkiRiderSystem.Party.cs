// SkiRiderSystem.Party - families at the arrival intercept (T335, docs/research/1.1/T335-PLAN.md; pure rules SkiPartyRules.cs).
//   census   (step 0) every walking group the intercept meets is looked at once per pass (by its leader) and classified: the first
//            reason that holds of pet, unclaimed member, not in reach, other (SkiPartyRules.FirstReason), or None (every member could
//            be taken). Per load: distinct creatures passed over, distinct groups with their last reason and size, distinct solos taken
//            in. DevDayJson "groupCensus" and the day log line. The census answers "do families matter on this city?" before any
//            custody change.
// Main thread. Memory only (nothing saved).

using System.Collections.Generic;
using Colossal.Entities;
using Game.Citizens;
using Game.Common;
using Game.Creatures;
using Game.Objects;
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
        /// reason of SkiPartyRules.FirstReason, None when every member could be taken. On None, <paramref name="deadline"/> is the earliest
        /// member DayDeadline, <paramref name="walk"/> the longest member walk to the lift's load point and <paramref name="lift"/> the lift.</summary>
        private PartySkip ClassifyGroup(Entity leader, Entity lodge, uint now, out uint deadline, out uint walk, out Entity lift)
        {
            deadline = 0u;
            walk = 0u;
            lift = Entity.Null;
            EntityManager em = EntityManager;
            bool pet = false, unclaimed = false, reach = false, other = m_GroupMembers.Count < 2;
            float farthest = 0f;
            bool anyDeadline = false;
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
                    continue;
                }
                // a consistent record: the leader follows nobody, every follower follows the leader; no TripSource (GroupSystem would pair it)
                if (m == leader ? em.HasComponent<GroupMember>(m) : !em.TryGetComponent(m, out GroupMember gm) || gm.m_Leader != leader)
                    other = true;
                if (em.HasComponent<TripSource>(m))
                    other = true;
                Entity citizen = em.GetComponentData<Game.Creatures.Resident>(m).m_Citizen;
                if (citizen == Entity.Null || !m_Claimed.IsCreated || !m_Claimed.Contains(citizen) || !em.TryGetComponent(citizen, out Leisure leisure) ||
                    leisure.m_TargetAgent != lodge)
                {
                    unclaimed = true;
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
                uint dl = DayDeadline(leisure.m_LastPossibleFrame);
                if (!anyDeadline || SkiLiftDayRules.AtOrAfter(deadline, dl))
                    deadline = dl;
                anyDeadline = true;
            }
            if (!pet && !unclaimed && !reach && !other)
            {
                if (!m_LodgeLift.TryGetValue(lodge, out lift))
                    m_LodgeLift[lodge] = lift = NearestOpenLift(lodge, Entity.Null);
                if (!SkiLiftDayRules.Intercept(farthest, lift != Entity.Null, true, now, deadline))
                    other = true;
                else
                {
                    float3 load = LoadPointOf(lift);
                    foreach (Entity m in m_GroupMembers)
                        walk = math.max(walk, SkiLiftDayRules.WalkFrames(math.distance(em.GetComponentData<Transform>(m).m_Position.xz, load.xz)));
                    if (!SkiLiftDayRules.MayBoard(now + walk, deadline, RideFramesAt(lift)))
                        other = true;
                }
            }
            return SkiPartyRules.FirstReason(pet, unclaimed, reach, other);
        }

        /// <summary>The intercept met <paramref name="creature"/> walking in a group toward <paramref name="lodge"/>: the group is looked at
        /// once per pass (by its leader), classified and counted. It walks on as vanilla does (custody never holds a group member).</summary>
        private void InterceptGroup(Entity creature, Entity lodge, uint now)
        {
            EntityManager em = EntityManager;
            Entity leader = GroupLeaderOf(em, creature);
            if (!m_GroupPass.Add(leader))
                return;
            PartySkip why;
            if (!GroupMembersOf(leader))
            {
                m_GroupMembers.Clear();
                m_GroupMembers.Add(creature);
                why = PartySkip.Other;
            }
            else
                why = ClassifyGroup(leader, lodge, now, out _, out _, out _);
            CensusGroup(leader, why, true);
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
