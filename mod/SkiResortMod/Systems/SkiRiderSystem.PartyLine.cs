// SkiRiderSystem.PartyLine - families in the lift line, on the way home and after a load (T335 steps 3-5, T335-PLAN.md 4.3, 4.4, 4.8).
// The pure rules are SkiPartyRules.cs (tests/LiftBatch PT-1..PT-7).
//   line       the line order keeps a party together (SkiPartyRules.LineOrder: holding, the party's first ready frame, the party key,
//              the index), in BoardFrom and in the corral (LayOutLine).
//   regroup    a party boards only when every member still in custody is ready in this line (RegroupGate), or after
//              SkiPartyRules.RegroupMaxFrames: then the members here board and the others leave the party for good (a split). A member
//              out of custody leaves its party. A member on its way home (Leaving, HomeWait) holds nobody up.
//   seats      SkiPartyRules.PlanSeats: a party boards whole, a party larger than the carrier fills an empty one and the rest boards the
//              next (the boarding episode, Party.BoardingAt), solos fill the seats a party leaves.
//   leave      one decision per party: the first member that leaves from a line (its deadline, the party's earliest) takes every member
//              in a line with it in the same pass; a member at a top while its party leaves goes home too. Close lift reroutes the
//              party to one lift (a per-pass memo).
//   home       (step 4) a member whose run ends at a base with no lap (SkiCarrierSystem.Finish: home) waits in that base's corral
//              (TakeIntoLineHome, HomeWait); members in that line join it; when every member in custody waits there, or after the regroup
//              cap, all are released in ONE frame at the base walk lanes (today's spot), each with its practice day (HomePractice).
//   load       (step 5) nothing is saved: Adopt rebuilds parties from the day riders of one household at one lodge
//              (SkiPartyRules.GroupByHousehold); a skier adopted on a run joins its household's party when TakeIntoLine brings it back.
// Main thread. Memory only.

using System;
using System.Collections.Generic;
using Game.Creatures;
using Game.Prefabs;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        /// <summary>SkiCarrierSystem's practice day for a member released by the party home path (T332: Finish calls NotePractice; the
        /// citizen-per-day guard makes a second call harmless). Null: none.</summary>
        internal Action<Entity> HomePractice { get; set; }

        private readonly Dictionary<int, uint> m_LineReady = new Dictionary<int, uint>();   // party -> its first ready frame in this line
        private readonly Dictionary<int, bool> m_MayBoard = new Dictionary<int, bool>();
        private readonly Dictionary<int, int> m_ReadyCount = new Dictionary<int, int>();
        private readonly Dictionary<int, int> m_BoardedCount = new Dictionary<int, int>();
        private readonly HashSet<Entity> m_ReadyBodies = new HashSet<Entity>();
        private readonly List<int> m_PlanParty = new List<int>();
        private readonly List<bool> m_PlanMay = new List<bool>();
        private readonly List<int> m_BoardPlan = new List<int>();
        private readonly List<Entity> m_MemberScratch = new List<Entity>();
        private readonly Dictionary<(int, Entity), Entity> m_RerouteMemo = new Dictionary<(int, Entity), Entity>();
        private readonly List<uint> m_WaitSamples = new List<uint>();
        private const int WaitSampleCap = 4096;
        private int m_Regroups, m_RegroupWaits, m_RegroupTimeouts, m_PartySplits, m_PartyApart, m_PartyLeaves, m_PartyLeaveSplit,
            m_PartyReroutes, m_PartyHomes, m_PartyHomeTimeouts, m_PartyHomeWaits;

        private void ForgetPartyLine()
        {
            m_LineReady.Clear();
            m_MayBoard.Clear();
            m_ReadyCount.Clear();
            m_BoardedCount.Clear();
            m_ReadyBodies.Clear();
            m_RerouteMemo.Clear();
            m_WaitSamples.Clear();
            m_Regroups = m_RegroupWaits = m_RegroupTimeouts = m_PartySplits = m_PartyApart = m_PartyLeaves = m_PartyLeaveSplit = 0;
            m_PartyReroutes = m_PartyHomes = m_PartyHomeTimeouts = m_PartyHomeWaits = 0;
        }

        // ================================================================ line order

        /// <summary>The first ready frame per party among <paramref name="riders"/> (the party's place in the line), into m_LineReady.</summary>
        private void PartyLineKeys(List<Rider> riders)
        {
            m_LineReady.Clear();
            foreach (Rider r in riders)
            {
                Party p = PartyOfRider(r.Body);
                if (p == null)
                    continue;
                m_LineReady[p.Id] = m_LineReady.TryGetValue(p.Id, out uint first) ? SkiPartyRules.EarlierDeadline(first, r.ReadyAt) : r.ReadyAt;
            }
        }

        /// <summary>The line order with families (SkiPartyRules.LineOrder) over the keys of the last PartyLineKeys.</summary>
        private int CompareLine(Rider a, Rider b, bool useHolding)
        {
            Party pa = PartyOfRider(a.Body), pb = PartyOfRider(b.Body);
            uint ra = pa != null && m_LineReady.TryGetValue(pa.Id, out uint fa) ? fa : a.ReadyAt;
            uint rb = pb != null && m_LineReady.TryGetValue(pb.Id, out uint fb) ? fb : b.ReadyAt;
            return SkiPartyRules.LineOrder(useHolding && a.State == CustodyState.Holding, ra, SkiPartyRules.PartyKey(pa != null, pa?.Key ?? 0, a.Body.Index), a.Body.Index,
                                           useHolding && b.State == CustodyState.Holding, rb, SkiPartyRules.PartyKey(pb != null, pb?.Key ?? 0, b.Body.Index), b.Body.Index);
        }

        // ================================================================ seats and regroup (BoardFrom)

        /// <summary>The seat plan for carrier boarding at <paramref name="baseStation"/> over m_Scratch (sorted): the regroup answer per
        /// party, then SkiPartyRules.PlanSeats. Indices into m_Scratch go to m_BoardPlan.</summary>
        private void PlanPartySeats(Entity baseStation, int used, int seats, uint now)
        {
            m_PlanParty.Clear();
            m_PlanMay.Clear();
            m_ReadyCount.Clear();
            m_MayBoard.Clear();
            m_ReadyBodies.Clear();
            foreach (Rider r in m_Scratch)
            {
                Party p = PartyOfRider(r.Body);
                int id = p?.Id ?? 0;
                m_PlanParty.Add(id);
                if (id == 0)
                    continue;
                m_ReadyBodies.Add(r.Body);
                m_ReadyCount[id] = (m_ReadyCount.TryGetValue(id, out int n) ? n : 0) + 1;
            }
            foreach (KeyValuePair<int, int> kv in m_ReadyCount)
                if (m_Parties.TryGetValue(kv.Key, out Party p))
                    m_MayBoard[kv.Key] = RegroupGate(p, baseStation, kv.Value, now);
            foreach (int id in m_PlanParty)
                m_PlanMay.Add(id == 0 || !m_MayBoard.TryGetValue(id, out bool may) || may);
            SkiPartyRules.PlanSeats(used, seats, m_PlanParty, m_PlanMay, m_BoardPlan);
        }

        /// <summary>Whether party <paramref name="p"/> boards at <paramref name="baseStation"/> now (SkiPartyRules.Regroup). Members out of
        /// custody leave the party first; a split drops the members not ready here from the party.</summary>
        private bool RegroupGate(Party p, Entity baseStation, int readyHere, uint now)
        {
            if (p.BoardingAt == baseStation && (int)(now - p.BoardingSince) < (int)SkiPartyRules.RegroupMaxFrames)
                return true;   // the rest of a party larger than a carrier: it takes the next one
            p.BoardingAt = Entity.Null;
            int elsewhere = 0;
            m_MemberScratch.Clear();
            foreach (Entity m in p.Members)
            {
                if (m_ReadyBodies.Contains(m))
                    continue;
                if (m_Riders.TryGetValue(m, out Rider mr))
                {
                    if (!mr.Leaving && !mr.HomeWait)
                        elsewhere++;   // walking to a line, in another line, on a chair
                }
                else if (OnCustodyVehicle(m))
                    elsewhere++;       // skiing
                else
                    m_MemberScratch.Add(m);
            }
            foreach (Entity gone in m_MemberScratch)
                LeaveParty(gone);
            if (!m_Parties.ContainsKey(p.Id))
                return true;   // one member left: a solo
            switch (SkiPartyRules.Regroup(readyHere, elsewhere, p.Waiting ? p.WaitSince : now, now))
            {
                case RegroupDecision.Board:
                    EndWait(p, now);
                    StartBoarding(p, baseStation, now);
                    return true;
                case RegroupDecision.Split:
                    EndWait(p, now);
                    m_RegroupTimeouts++;
                    SplitOff(p);
                    if (m_Parties.ContainsKey(p.Id))
                        StartBoarding(p, baseStation, now);
                    return true;
                default:
                    if (!p.Waiting)
                    {
                        p.Waiting = true;
                        p.WaitSince = now;
                        m_RegroupWaits++;
                    }
                    return false;
            }
        }

        private void StartBoarding(Party p, Entity baseStation, uint now)
        {
            m_Regroups++;
            p.BoardingAt = baseStation;
            p.BoardingSince = now;
        }

        private void EndWait(Party p, uint now)
        {
            if (!p.Waiting)
                return;
            p.Waiting = false;
            if (m_WaitSamples.Count >= WaitSampleCap)
                m_WaitSamples.RemoveAt(0);
            m_WaitSamples.Add(now - p.WaitSince);
        }

        /// <summary>A regroup timeout: the members not ready in this line leave the party for good (they ride on as solos).</summary>
        private void SplitOff(Party p)
        {
            m_MemberScratch.Clear();
            foreach (Entity m in p.Members)
                if (!m_ReadyBodies.Contains(m))
                    m_MemberScratch.Add(m);
            foreach (Entity m in m_MemberScratch)
            {
                p.Members.Remove(m);
                m_PartyOf.Remove(m);
                m_PartySplits++;
            }
            if (p.Members.Count < 2)
                EndParty(p);
        }

        /// <summary>After BoardFrom boarded m_BoardPlan: a party with members still ready here keeps its boarding episode (the rest takes
        /// the next carrier) only when it is larger than the carrier; a party that fits a carrier and boarded on two counts partyApart
        /// (expected 0: PlanSeats boards a fitting party whole).</summary>
        private void AfterPartyBoard(List<Rider> boardedRiders, int seats)
        {
            m_BoardedCount.Clear();
            foreach (Rider r in boardedRiders)
            {
                Party p = PartyOfRider(r.Body);
                if (p != null)
                    m_BoardedCount[p.Id] = (m_BoardedCount.TryGetValue(p.Id, out int n) ? n : 0) + 1;
            }
            foreach (KeyValuePair<int, int> kv in m_BoardedCount)
            {
                if (!m_Parties.TryGetValue(kv.Key, out Party p))
                    continue;
                int ready = m_ReadyCount.TryGetValue(kv.Key, out int n) ? n : kv.Value;
                if (kv.Value >= ready)
                    p.BoardingAt = Entity.Null;   // all on board: the episode ends
                else if (ready <= seats)
                    m_PartyApart++;
            }
        }

        /// <summary>A creature that sits on one of our custody vehicles outside the rider table (a skier on a ski carrier).</summary>
        private bool OnCustodyVehicle(Entity creature)
        {
            EntityManager em = EntityManager;
            if (!Live(creature) || !em.HasComponent<CurrentVehicle>(creature))
                return false;
            Entity v = em.GetComponentData<CurrentVehicle>(creature).m_Vehicle;
            return Live(v) && em.HasComponent<SkiCustodyVehicle>(v);
        }

        // ================================================================ leave and reroute (LinePass)

        private bool PartyLeaving(Entity creature)
        {
            Party p = PartyOfRider(creature);
            return p != null && p.Leaving;
        }

        /// <summary>Member <paramref name="first"/> started home from a line: its party leaves (one decision per party). Every other member in
        /// a line (any base, walking to it or standing) starts home in this pass; one the visibility budget cannot take counts
        /// partyLeaveSplit and follows in the next pass (Party.Leaving).</summary>
        private void PartyFollowsHome(Rider first, uint now)
        {
            Party p = PartyOfRider(first.Body);
            if (p == null || p.Leaving)
                return;
            p.Leaving = true;
            m_PartyLeaves++;
            m_MemberScratch.Clear();
            m_MemberScratch.AddRange(p.Members);
            foreach (Entity m in m_MemberScratch)
            {
                if (m == first.Body || !m_Riders.TryGetValue(m, out Rider mr) || !mr.Day || mr.Leaving || mr.HomeWait ||
                    (mr.State != CustodyState.Line && mr.State != CustodyState.Holding))
                    continue;
                if (m_VisBudget <= 0)
                {
                    m_PartyLeaveSplit++;
                    m_LineBacklog = true;
                    continue;
                }
                if (!RiderLive(mr))
                    continue;
                StartLeaving(mr, now, mr.Host);
            }
        }

        /// <summary>Close lift: the lift a party member is rerouted to, one per party and station per pass (members at one station go to
        /// one lift).</summary>
        private Entity RerouteTarget(Rider r, Entity from)
        {
            Party p = PartyOfRider(r.Body);
            if (p != null && m_RerouteMemo.TryGetValue((p.Id, from), out Entity memo))
            {
                m_PartyReroutes++;
                return memo;
            }
            Entity to = NearestOpenLift(Live(r.Lodge) ? r.Lodge : from, from);
            if (p != null)
                m_RerouteMemo[(p.Id, from)] = to;
            return to;
        }

        // ================================================================ the party way home (step 4)

        /// <summary>A party member whose run ended at <paramref name="baseStation"/> with no lap (SkiCarrierSystem.Finish: home) waits in that
        /// base's corral for its party (HomeWait, standing, never boarding). False when it is in no party, the base has no lift of ours,
        /// the anchor is missing, custody is off, or its party already waits at another base: the caller releases it as today.</summary>
        internal bool TakeIntoLineHome(Entity creature, Entity fromCarrier, Entity baseStation)
        {
            if (!m_InGame || m_Disabled || !Live(baseStation) || !m_BaseLoop.ContainsKey(baseStation) || !OnCarrier(creature, fromCarrier))
                return false;
            Party p = PartyOfRider(creature);
            if (p == null || (p.HomeWait && p.HomeBase != baseStation && Live(p.HomeBase)))
                return false;
            Anchor a = AnchorAt(baseStation, SkiCustodyRules.KindLineAnchor);
            if (a == null)
                return false;
            uint now = m_Simulation.frameIndex;
            Rider r = Adopted(creature, fromCarrier, baseStation, CustodyState.Line);
            if (m_OnCarrier.TryGetValue(creature, out CarrierDay d) && d.Day)
            {
                r.Day = true;
                r.Lodge = d.Lodge;
                r.Deadline = d.Deadline;
            }
            else
                AdoptDay(r);
            m_OnCarrier.Remove(creature);
            r.ReadyAt = now;
            r.HomeWait = true;
            if (!p.HomeWait)
            {
                p.HomeWait = true;
                p.HomeSince = now;
                p.HomeBase = baseStation;
            }
            Hand(r, a.Entity, SkiCustodyRules.SlotOffset(a.NextSlot++), ActivityType.Standing);
            m_DirtyLines.Add(baseStation);
            m_Handoffs++;
            m_PartyHomeWaits++;
            return true;
        }

        /// <summary>The line pass's party home step: per party going home, the members in its home base's line join the wait; when every
        /// member in custody waits there, or after the regroup cap, all waiting members are released in one frame (the pass's release
        /// budget must hold all of them, else the next pass). A HomeWait rider whose party is gone is released alone.</summary>
        private void PartyHomePass(uint now)
        {
            m_PartyScratch.Clear();
            foreach (Party p in m_Parties.Values)
                if (p.HomeWait)
                    m_PartyScratch.Add(p);
            foreach (Party p in m_PartyScratch)
            {
                if (!m_Parties.ContainsKey(p.Id))
                    continue;
                int waiting = 0, elsewhere = 0;
                m_MemberScratch.Clear();
                foreach (Entity m in p.Members)
                {
                    if (m_Riders.TryGetValue(m, out Rider mr))
                    {
                        if (mr.HomeWait)
                            waiting++;
                        else if (mr.Leaving)
                            continue;   // walking home on its own (its deadline): not waited for
                        else if (mr.Host == p.HomeBase && mr.State == CustodyState.Line && SkiLiftDayRules.AtOrAfter(now, mr.ReadyAt))
                        {
                            mr.HomeWait = true;   // in this line: it joins the way home
                            waiting++;
                            m_DirtyLines.Add(p.HomeBase);
                        }
                        else
                            elsewhere++;
                    }
                    else if (OnCustodyVehicle(m))
                        elsewhere++;
                    else
                        m_MemberScratch.Add(m);
                }
                foreach (Entity gone in m_MemberScratch)
                    LeaveParty(gone);
                bool timeout = (int)(now - p.HomeSince) >= (int)SkiPartyRules.RegroupMaxFrames;
                if (elsewhere > 0 && !timeout && m_Parties.ContainsKey(p.Id))
                    continue;
                if (m_ReleaseBudget < waiting)
                {
                    m_LineBacklog = true;   // one frame for the whole party: the next pass
                    continue;
                }
                if (elsewhere > 0)
                    m_PartyHomeTimeouts++;
                m_PartyHomes++;
                m_MemberScratch.Clear();
                m_MemberScratch.AddRange(p.Members);
                foreach (Entity m in m_MemberScratch)
                    if (m_Riders.TryGetValue(m, out Rider mr) && mr.HomeWait)
                        ReleaseHome(mr, now);
                if (m_Parties.ContainsKey(p.Id) && elsewhere > 0)
                {
                    p.HomeWait = false;   // the late members go home on their own (their run's end releases them as today)
                    SplitOffAll(p);
                }
            }
        }

        /// <summary>After a timed-out party home release: the members still in custody elsewhere leave the party (solos again).</summary>
        private void SplitOffAll(Party p)
        {
            m_PartySplits += p.Members.Count;
            EndParty(p);
        }

        /// <summary>A HomeWait rider released at its base's walk lanes (ReleaseFromCarrier's spot and counters), with its practice day.</summary>
        private void ReleaseHome(Rider r, uint now)
        {
            if (!RiderLive(r))
                return;
            if (m_ReleaseBudget != int.MaxValue)
                m_ReleaseBudget--;
            HomePractice?.Invoke(r.Body);
            bool endVisit = r.Day && SkiLiftDayRules.AtOrAfter(now, r.Deadline);
            bool day = r.Day;
            ReleaseRider(r, null, r.Host, endVisit: endVisit);
            if (day)
            {
                m_Leaving++;
                m_LeftDay++;
                m_SkiHome++;
            }
        }

        // ================================================================ load (step 5)

        private readonly HashSet<Entity> m_AdoptedSkiers = new HashSet<Entity>();   // skiers adopted on a run at the load, not yet back
        private readonly Dictionary<(Entity, Entity), Entity> m_RejoinWaiting = new Dictionary<(Entity, Entity), Entity>();
        private int m_PartiesRebuilt, m_PartyRejoin;

        private void ForgetPartyLoad()
        {
            m_AdoptedSkiers.Clear();
            m_RejoinWaiting.Clear();
            m_PartiesRebuilt = m_PartyRejoin = 0;
        }

        /// <summary>Adopt's party rebuild (no saved data, owner call 4): the day riders of one household at one lodge form one party
        /// (SkiPartyRules.GroupByHousehold); its deadline is the members' earliest.</summary>
        private void RebuildParties()
        {
            var riders = new List<Rider>();
            var keys = new List<(int, int, bool)>();
            var households = new List<Entity>();
            foreach (Rider r in m_Riders.Values)
            {
                if (!r.Day || PartyOf(r.Body) != 0)
                    continue;
                Entity h = HouseholdOf(r.Body);
                riders.Add(r);
                households.Add(h);
                keys.Add((h.Index, r.Lodge.Index, true));
            }
            if (riders.Count < 2)
                return;
            var ids = new int[riders.Count];
            int n = SkiPartyRules.GroupByHousehold(keys, ids);
            if (n == 0)
                return;
            var made = new Dictionary<int, Party>();
            for (int i = 0; i < riders.Count; i++)
            {
                if (ids[i] == 0)
                    continue;
                Rider r = riders[i];
                if (!made.TryGetValue(ids[i], out Party p))
                    made[ids[i]] = p = NewParty(households[i], r.Lodge, r.Deadline, r.Body.Index);
                JoinParty(p, r.Body);
                p.Key = Math.Min(p.Key, r.Body.Index);
                p.Deadline = SkiPartyRules.EarlierDeadline(p.Deadline, r.Deadline);
            }
            foreach (Party p in made.Values)
                foreach (Entity m in p.Members)
                    if (m_Riders.TryGetValue(m, out Rider mr))
                        mr.Deadline = p.Deadline;
            m_PartiesRebuilt += n;
            Mod.Log.Info($"Riders [party]: {n} famil{(n == 1 ? "y" : "ies")} rebuilt from the save by household and lodge (no saved data)");
        }

        /// <summary>TakeIntoLine's step 5: a skier adopted on a run at the load joins its household's party at this lodge (or forms one
        /// with another such skier of its household that came back before it).</summary>
        private void RejoinParty(Rider r)
        {
            if (!r.Day || PartyOf(r.Body) != 0 || r.Lodge == Entity.Null)
                return;
            Entity h = HouseholdOf(r.Body);
            if (h == Entity.Null)
                return;
            foreach (Party p in m_Parties.Values)
            {
                if (p.Household != h || p.Lodge != r.Lodge)
                    continue;
                JoinParty(p, r.Body);
                p.Deadline = SkiPartyRules.EarlierDeadline(p.Deadline, r.Deadline);
                r.Deadline = p.Deadline;
                m_PartyRejoin++;
                return;
            }
            var key = (h, r.Lodge);
            if (m_RejoinWaiting.TryGetValue(key, out Entity other) && other != r.Body && m_Riders.TryGetValue(other, out Rider o) &&
                o.Day && PartyOf(other) == 0)
            {
                m_RejoinWaiting.Remove(key);
                Party p = NewParty(h, r.Lodge, SkiPartyRules.EarlierDeadline(o.Deadline, r.Deadline), Math.Min(other.Index, r.Body.Index));
                JoinParty(p, other);
                JoinParty(p, r.Body);
                o.Deadline = r.Deadline = p.Deadline;
                m_PartyRejoin += 2;
                return;
            }
            m_RejoinWaiting[key] = r.Body;
        }

        // ================================================================ counters

        private string PartyLineJson()
        {
            uint p95 = 0u, max = 0u;
            if (m_WaitSamples.Count > 0)
            {
                var s = new List<uint>(m_WaitSamples);
                s.Sort();
                p95 = s[Math.Min(s.Count - 1, (int)(s.Count * 0.95))];
                max = s[s.Count - 1];
            }
            return $"\"regroups\":{m_Regroups},\"regroupWaits\":{m_RegroupWaits},\"regroupTimeouts\":{m_RegroupTimeouts},\"regroupWaitP95\":{p95}," +
                   $"\"regroupWaitMax\":{max},\"partySplits\":{m_PartySplits},\"partyApart\":{m_PartyApart},\"partyLeaves\":{m_PartyLeaves}," +
                   $"\"partyLeaveSplit\":{m_PartyLeaveSplit},\"partyReroutes\":{m_PartyReroutes},\"partyHomeWaits\":{m_PartyHomeWaits}," +
                   $"\"partyHomes\":{m_PartyHomes},\"partyHomeTimeouts\":{m_PartyHomeTimeouts},";
        }

        private string PartyLoadJson() => $"\"partiesRebuilt\":{m_PartiesRebuilt},\"partyRejoin\":{m_PartyRejoin},";

        /// <summary>The families in one phrase for the day log line.</summary>
        private string PartyText() =>
            $"families: {m_PartiesTaken} taken ({m_PartyMembersTaken} members), {m_Parties.Count} in custody, {m_Regroups} boardings after " +
            $"{m_RegroupWaits} regroup waits ({m_RegroupTimeouts} timed out), {m_PartyApart} apart, {m_PartyHomes} went home together " +
            $"({m_PartyHomeTimeouts} timed out), {m_PartiesRebuilt} rebuilt at the load, {m_PartyRejoin} rejoined";
    }
}
