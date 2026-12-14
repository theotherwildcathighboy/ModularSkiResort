// SkiCarrierSystem, families skiing together. The party itself is SkiRiderSystem's (memory only, PartyOf / PartyMembers); this side keeps
// per-party caches, also memory only:
//   top        PartyTop at the top handoff: the party's pick skill (the members' minimum, per member: a kid's green wins) and speed
//              cap (the slowest member's SkiLine.SpeedMps), then ONE pick per party and top within SkiPartyRules.CacheFrames: the first
//              member picks (PickTop with the party skill), the next members (same chair, or the next chair seconds later) take the
//              cached run or transfer when it is still offered. Each member keeps its own SkiLine (lane, turns, skis or board), its speed
//              capped at the party's. CarrierState.Skill (and m_Aux) is the party skill, so the junction picks and a replan stay at
//              the family's level.
//   decision   PartyDecide at a run's end: the first member to decide on a spine writes the party's choice (lap at base X, chain to
//              spine Y, home); later members on that spine within the window take it when it is still valid. A member on another spine
//              (cache missed) decides alone; the regroup cap at the line covers it. A fork (TryPartyFork): the same per spine and fork.
//   home       Finish: a party member whose day ends at a base goes into that base's corral (SkiRiderSystem.TakeIntoLineHome) and
//              is released with its party; dead ends and refused lines release one by one as before.
// Counters in DevRead ("party"). Main thread (the callers completed m_Job).

using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCarrierSystem
    {
        private struct PartyPick
        {
            public Entity Top;
            public uint At;
            public TopPickKind Kind;
            public int SpineId;        // Kind Run: the spine picked
            public Entity Transfer;    // Kind Transfer: the target base
        }

        private struct PartyDecision
        {
            public int SpineId;        // the spine the decision was made on (the hop)
            public uint At;
            public byte Phase;         // PhaseLeadOut (lap), PhaseChain, PhaseHome, PhaseHomeOut
            public Entity Base;
            public int NextSpine;
            public float NextEntry;
            public bool RunOut;
        }

        /// <summary>The party's choice at a fork (ChooseFork): on spine SpineId at the fork at ForkAt, the branch's spine (0 = stay).</summary>
        private struct PartyFork
        {
            public int SpineId;
            public float ForkAt;
            public uint At;
            public int Branch;
        }

        private const int PartyCacheCap = 4096;   // entries per cache before it is dropped whole (memory only)
        private readonly Dictionary<int, PartyPick> m_PartyPicks = new Dictionary<int, PartyPick>();
        private readonly Dictionary<int, PartyDecision> m_PartyDecisions = new Dictionary<int, PartyDecision>();
        private readonly Dictionary<int, PartyFork> m_PartyForks = new Dictionary<int, PartyFork>();
        private readonly List<Entity> m_PartyMembers = new List<Entity>();
        private System.Action<Entity> m_HomePractice;
        private long m_PartyTop, m_PartyTopCached, m_PartyTopMiss, m_PartySpeedCapped, m_PartySkillLowered, m_PartyDecide, m_PartyDecideCached,
            m_PartyDecideMiss, m_PartyHomeWait;

        private void ForgetParty()
        {
            m_PartyPicks.Clear();
            m_PartyDecisions.Clear();
            m_PartyForks.Clear();
            m_PartyTop =m_PartyTopCached = m_PartyTopMiss = m_PartySpeedCapped = m_PartySkillLowered = 0;
            m_PartyDecide = m_PartyDecideCached = m_PartyDecideMiss = m_PartyHomeWait = 0;
        }

        /// <summary>The party's pick skill (its members' minimum) and speed cap (its members' slowest line) for a member of party
        /// <paramref name="party"/> with skill <paramref name="ownSkill"/>. Members not live are skipped. No counters (ReadSkill).</summary>
        private void PartyNumbers(int party, Entity creature, int ownSkill, uint ownHash, out int pickSkill, out float speedCap)
        {
            pickSkill = ownSkill;
            speedCap = 0f;
            m_Riders.PartyMembers(party, m_PartyMembers);
            EntityManager em = EntityManager;
            foreach (Entity m in m_PartyMembers)
            {
                if (!Live(m) || !em.HasComponent<Game.Creatures.Resident>(m))
                    continue;
                int skill;
                uint h;
                if (m == creature)
                {
                    skill = ownSkill;
                    h = ownHash;
                }
                else
                    skill = ReadSkill(m, out h, out _, out _, out _);
                pickSkill = SkiPartyRules.MinSkill(pickSkill, skill);
                float speed = SkiAbilityRules.LineOf(skill, h).SpeedMps;
                speedCap = speedCap <= 0f ? speed : math.min(speedCap, speed);
            }
        }

        /// <summary>The party's cached top pick for this top when it holds (SkiPartyRules.CacheHit) and is still offered: the spine among
        /// <paramref name="list"/>, the transfer among m_XferBase.</summary>
        private bool TryPartyPick(int party, Entity topStation, List<Candidate> list, out TopPick pick)
        {
            pick = TopPick.None;
            if (!m_PartyPicks.TryGetValue(party, out PartyPick pp) || !SkiPartyRules.CacheHit(pp.Top == topStation, pp.At, m_Simulation.frameIndex))
                return false;
            if (pp.Kind == TopPickKind.Run)
            {
                for (int i = 0; i < list.Count; i++)
                    if (list[i].Spine.Id == pp.SpineId)
                    {
                        pick = TopPick.RunAt(i);
                        return true;
                    }
            }
            else if (pp.Kind == TopPickKind.Transfer)
            {
                int i = m_XferBase.IndexOf(pp.Transfer);
                if (i >= 0)
                {
                    pick = TopPick.TransferAt(i);
                    return true;
                }
            }
            m_PartyTopMiss++;   // the cached route is no longer offered: this member picks alone
            return false;
        }

        private void NotePartyPick(int party, Entity topStation, TopPick pick, List<Candidate> list)
        {
            if (m_PartyPicks.Count >= PartyCacheCap)
                m_PartyPicks.Clear();
            m_PartyPicks[party] = new PartyPick
            {
                Top = topStation, At = m_Simulation.frameIndex, Kind = pick.Kind,
                SpineId = pick.Kind == TopPickKind.Run ? list[pick.Index].Spine.Id : 0,
                Transfer = pick.Kind == TopPickKind.Transfer ? m_XferBase[pick.Index] : Entity.Null,
            };
        }

        /// <summary>Decide with the party's cache: a valid cached choice of a member on the same spine is taken; else the skier decides
        /// alone (DecideOwn) and, in a party, writes the choice for the others.</summary>
        private void Decide(ref CarrierState c)
        {
            int party = m_Riders.PartyOf(c.Body);
            int spine = c.SpineId;
            uint now = m_Simulation.frameIndex;
            if (party != 0)
            {
                m_PartyDecide++;
                if (m_PartyDecisions.TryGetValue(party, out PartyDecision d) && SkiPartyRules.CacheHit(d.SpineId == spine, d.At, now))
                {
                    if (DecideAs(ref c, d))
                    {
                        m_PartyDecideCached++;
                        return;
                    }
                    m_PartyDecideMiss++;
                }
            }
            DecideOwn(ref c);
            if (party == 0)
                return;
            if (m_PartyDecisions.Count >= PartyCacheCap)
                m_PartyDecisions.Clear();
            m_PartyDecisions[party] = new PartyDecision
            {
                SpineId = spine, At = now, Phase = c.Phase, Base = c.Base, NextSpine = c.NextSpine, NextEntry = c.NextEntry,
                RunOut = (c.Flags & FlagRunOut) != 0,
            };
        }

        /// <summary>Applies a party member's decision on the same spine (Decide's three outcomes). False when it no longer holds (the
        /// lap's base gone or taking no line for this skier, the chained spine closed, the hop limit): the caller decides alone.</summary>
        private bool DecideAs(ref CarrierState c, in PartyDecision d)
        {
            if (!m_SpineById.TryGetValue(c.SpineId, out Spine sp) || sp.U.Pos == null)
                return false;
            sp.U.Sample(sp.Length, out float2 end, out _, out _);
            switch (d.Phase)
            {
                case PhaseLeadOut:
                    if (d.Base == Entity.Null || !Live(d.Base) || !m_Riders.LapAtBottom(c.Body, d.Base))
                        return false;
                    c.Decided = 1;
                    c.Flags &= unchecked((byte)~FlagNearEnd);
                    c.Base = d.Base;
                    LeadOut(ref c, end, d.Base, d.RunOut, PhaseLeadOut);
                    if (d.RunOut)
                        c.Flags |= FlagRunOut;
                    return true;
                case PhaseChain:
                    if (c.Hops >= SkiRunGraphRules.MaxHops || !m_SpineById.TryGetValue(d.NextSpine, out Spine next) || next.Slice < 0 || !next.Owner.Open)
                        return false;
                    c.Decided = 1;
                    c.Flags &= unchecked((byte)~FlagNearEnd);
                    c.Base = d.Base;
                    c.Phase = PhaseChain;
                    c.NextSpine = d.NextSpine;
                    c.NextEntry = d.NextEntry;
                    return true;
                case PhaseHomeOut:
                    if (d.Base == Entity.Null || !Live(d.Base))
                        return false;
                    c.Decided = 1;
                    c.Flags &= unchecked((byte)~FlagNearEnd);
                    c.Base = d.Base;
                    LeadOut(ref c, end, d.Base, true, PhaseHomeOut);
                    return true;
                case PhaseHome:
                    c.Decided = 1;
                    c.Flags &= unchecked((byte)~FlagNearEnd);
                    c.Base = d.Base != Entity.Null && Live(d.Base) ? d.Base : Entity.Null;
                    c.Phase = PhaseHome;
                    return true;
            }
            return false;
        }

        /// <summary>The party's choice at this fork (the same spine and fork, within SkiPartyRules.CacheHit): the branch's spine id, 0 =
        /// stay. False: this member chooses (and writes it for the others).</summary>
        private bool TryPartyFork(int party, int spineId, float forkAt, out int branch)
        {
            branch = 0;
            if (!m_PartyForks.TryGetValue(party, out PartyFork f) ||
                !SkiPartyRules.CacheHit(f.SpineId == spineId && math.abs(f.ForkAt - forkAt) < 1f, f.At, m_Simulation.frameIndex))
                return false;
            branch = f.Branch;
            return true;
        }

        private void NotePartyFork(int party, int spineId, float forkAt, int branch)
        {
            if (m_PartyForks.Count >= PartyCacheCap)
                m_PartyForks.Clear();
            m_PartyForks[party] = new PartyFork { SpineId = spineId, ForkAt = forkAt, At = m_Simulation.frameIndex, Branch = branch };
        }

        /// <summary>Finish's home path for a party member: into its base's corral to go home with its party (TakeIntoLineHome). False: the
        /// caller releases it as before (no party, a dead end, no line at that base).</summary>
        private bool PartyHome(ref CarrierState c)
        {
            if ((c.Phase != PhaseHome && c.Phase != PhaseHomeOut) || c.Base == Entity.Null || m_Riders.PartyOf(c.Body) == 0)
                return false;
            if (!m_Riders.TakeIntoLineHome(c.Body, c.Carrier, c.Base))
                return false;
            m_PartyHomeWait++;
            return true;
        }

        private string PartyJson() =>
            $",\"party\":{{\"topHandoffs\":{m_PartyTop},\"topCached\":{m_PartyTopCached},\"topMiss\":{m_PartyTopMiss},\"routeSame\":{m_PartyTop - m_PartyTopMiss}," +
            $"\"speedCapped\":{m_PartySpeedCapped},\"skillLowered\":{m_PartySkillLowered},\"decisions\":{m_PartyDecide},\"decisionsCached\":{m_PartyDecideCached}," +
            $"\"decisionsMiss\":{m_PartyDecideMiss},\"homeWait\":{m_PartyHomeWait},\"pickCache\":{m_PartyPicks.Count},\"decisionCache\":{m_PartyDecisions.Count}}}";
    }
}
