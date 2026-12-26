// SkiRiderSystem.PartyLine - families in the lift line, on the way home and after a load. The pure rules are SkiPartyRules.cs
// (tests/LiftBatch PT-1..PT-7).
//   line       the line order keeps a party together (SkiPartyRules.LineOrder: holding, the party's first ready frame, the party key,
//              the index), in BoardFrom and in the corral (LayOutLine).
//   regroup    a party boards only when every member still in custody is ready in this line (RegroupGate), or after
//              SkiPartyRules.RegroupMaxFrames: then the members here board and the others leave the party for good (a split). A member out
//              of custody leaves its party. A member on its way home (Leaving, HomeWait) holds nobody up. a member that cannot reach this
//              line soon (on this lift or a far one, in another line, skiing farther than ReachM; PlaceAt) leaves the party at once, no
//              wait. a wait counts from the first member ready at its station (WaitAt), so a Close lift reroute starts it again at the new
//              line after the walk; a member ready only after the cap leaves at once (HereLate); at the new line, from the arrival
//              (Party.ReroutedAt) for the cap, the gate waits for a member still on its way to the closed line when it can walk here in
//              time (ViaClosed, FramesToClosed). SkiPartyRules.TimedPlace, then GatePlan, decides.
//   seats      SkiPartyRules.PlanSeats: a party boards whole, a party larger than the carrier fills an empty one and the rest boards the
//              next (the boarding episode, Party.BoardingAt), solos fill the seats a party leaves.
//   leave      one decision per party: the first member that leaves from a line (its deadline, the party's earliest) takes every member
//              in a line with it in the same pass; a member at a top while its party leaves goes home too. Close lift reroutes the
//              party to one lift (a per-pass memo).
//   home       (step 4) a member whose run ends at a base with no lap (SkiCarrierSystem.Finish: home) waits in that base's corral
//              (TakeIntoLineHome, HomeWait); members in that line join it; when every member in custody waits there, or after the regroup
//              cap, all are released in ONE frame at the base walk lanes (today's spot), each with its practice day (HomePractice).
//   load       (step 5) nothing is saved: Adopt rebuilds parties from the day riders of one household at one lodge that can meet
//              (SkiPartyRules.GroupByHousehold, CanMeet); a skier adopted on a run joins its household's party when TakeIntoLine
//              brings it back, or forms one with another member of the save still in custody (SkiPartyRules.Rejoin), only with
//              members that can reach that line.
//   off        families switched off (DevParties): every party ends, no regroup wait, no rebuild, no rejoin.
// Main thread. Memory only.

using System;
using System.Collections.Generic;
using Game.Creatures;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        /// <summary>SkiCarrierSystem's practice day for a member released by the party home path (the citizen-per-day guard makes a second call harmless). Null: none.</summary>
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
            m_PartyReroutes, m_PartyHomes, m_PartyHomeTimeouts, m_PartyHomeWaits, m_RegroupUnreachable, m_RegroupReleased;
        private readonly List<Entity> m_UnreachScratch = new List<Entity>();   // members a regroup gate drops (they cannot reach the line)
        private readonly List<Entity> m_GateMembers = new List<Entity>();      // the members of the gate's party (GatePlan order)
        private readonly List<MemberPlace> m_GatePlaces = new List<MemberPlace>();
        private readonly List<GateAct> m_GateActs = new List<GateAct>();
        private int m_HomeWaitClosedEnds;   // Family home waits ended early because the base lift closed (its line holds nobody)
        private int m_HomeWaitClosedSkips;  // Members at a closed lift's base sent home instead of into its line
        private int m_RegroupRerouteHeld;   // members a rerouted party waits for on their way to the closed line (ViaClosed), once per reroute
        private int m_RegroupRerouteBoards; // rerouted parties that boarded at the new line inside the hold (with every member that could come)
        private int m_RegroupWaitMoved;     // waits that moved to the new line with a Close lift reroute (started again there)
        private bool m_GateKnown;     // m_GatePos holds the base of the gate being checked (one Transform read per gate)
        private float3 m_GatePos;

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
            m_HomeWaitClosedEnds = m_HomeWaitClosedSkips = 0;
            m_RegroupUnreachable = m_RegroupReleased = m_RegroupRerouteHeld = m_RegroupRerouteBoards = m_RegroupWaitMoved = 0;
            m_UnreachScratch.Clear();
            m_GateMembers.Clear();
            m_GatePlaces.Clear();
            m_GateActs.Clear();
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

        /// <summary>Whether party <paramref name="p"/> boards at <paramref name="baseStation"/> now (SkiPartyRules.Regroup). The plan per
        /// member is SkiPartyRules.GatePlan over PlaceAt: members out of custody leave the party (Leave). so do members that cannot reach
        /// this line soon (Drop: on this lift or a far one, in another line, skiing farther than ReachM): the party never waits for them
        /// (no timeout). After a Close lift reroute (RerouteHolds) they are waited for, capped. A split at the cap drops the
        /// members not ready here.</summary>
        private bool RegroupGate(Party p, Entity baseStation, int readyHere, uint now)
        {
            if (p.BoardingAt == baseStation && (int)(now - p.BoardingSince) < (int)SkiPartyRules.RegroupMaxFrames)
                return true;   // the rest of a party larger than a carrier: it takes the next one
            p.BoardingAt = Entity.Null;
            m_MemberScratch.Clear();
            m_UnreachScratch.Clear();
            m_GateMembers.Clear();
            m_GatePlaces.Clear();
            m_GateKnown = false;
            // a wait that moved here (Close lift rerouted its members) starts again at this first ready member, so the walk between the
            // lines never counts against the cap. The same wait: no second regroupWaits.
            bool sameStation = p.WaitAt == baseStation;
            uint start = SkiPartyRules.WaitStart(p.Waiting, sameStation, p.WaitSince, now);
            if (p.Waiting && !sameStation)
            {
                p.WaitSince = start;
                p.WaitAt = baseStation;
                if (p.Rerouted && p.RerouteTo == baseStation)
                    m_RegroupWaitMoved++;
            }
            uint deadline = SkiPartyRules.WaitDeadline(start);
            // the hold: this is the new line, inside the window from the arrival, and a walk short enough to wait for anyone over it
            bool rerouteHere = p.RerouteTo == baseStation && SkiPartyRules.RerouteHolds(p.Rerouted, p.ReroutedAt, now);
            bool hold = rerouteHere && p.RerouteWalk <= SkiPartyRules.RegroupMaxFrames;
            int held = 0;
            foreach (Entity m in p.Members)
            {
                MemberPlace at = PlaceAt(m, baseStation, m_ReadyBodies.Contains(m), now);
                uint toClosed = hold && SkiPartyRules.ViaClosedCandidate(at) ? FramesToClosed(m, p.RerouteFrom, now) : uint.MaxValue;
                at = SkiPartyRules.TimedPlace(at, m_Riders.TryGetValue(m, out Rider mr) ? mr.ReadyAt : now, now, deadline, hold, toClosed,
                                              p.RerouteWalk);
                if (at == MemberPlace.ViaClosed)
                    held++;
                m_GateMembers.Add(m);
                m_GatePlaces.Add(at);
            }
            if (held > p.RerouteHeldPeak)
            {
                m_RegroupRerouteHeld += held - p.RerouteHeldPeak;   // each member held once per reroute, waiting or not
                p.RerouteHeldPeak = held;
            }
            SkiPartyRules.GatePlan(m_GatePlaces, m_GateActs, out _, out int elsewhere, out _, out _);
            for (int i = 0; i < m_GateActs.Count; i++)
            {
                if (m_GateActs[i] == GateAct.Leave)
                    m_MemberScratch.Add(m_GateMembers[i]);
                else if (m_GateActs[i] == GateAct.Drop)
                    m_UnreachScratch.Add(m_GateMembers[i]);
            }
            foreach (Entity gone in m_MemberScratch)
                LeaveParty(gone);
            if (m_UnreachScratch.Count > 0 && m_Parties.ContainsKey(p.Id))
                DropUnreachable(p, now, elsewhere);
            if (!m_Parties.ContainsKey(p.Id))
                return true;   // one member left: a solo
            switch (SkiPartyRules.Regroup(readyHere, elsewhere, p.Waiting ? p.WaitSince : now, now, m_PartiesOn))
            {
                case RegroupDecision.Board:
                    if (rerouteHere)
                        m_RegroupRerouteBoards++;   // a rerouted family boards at its new line, every member that could come with it
                    if (p.RerouteTo == baseStation)
                        p.Rerouted = false;         // the reroute ends with this boarding (a lap back here is a new wait)
                    EndWait(p, now);
                    StartBoarding(p, baseStation, now);
                    return true;
                case RegroupDecision.Split:
                    if (p.RerouteTo == baseStation)
                        p.Rerouted = false;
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
                        p.WaitAt = baseStation;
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
            m_WaitSamples.Add(SkiPartyRules.WaitSample(p.WaitSince, now));   // the wait for the members ends at the cap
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

        /// <summary>The members in m_UnreachScratch cannot reach this line before the cap: they leave the party for good (solos again,
        /// counted as splits and regroupUnreachable). When nobody else is on the way (<paramref name="reach"/> 0), a wait it was in ends now with its
        /// real length (regroupReleased), never at the cap.</summary>
        private void DropUnreachable(Party p, uint now, int reach)
        {
            bool waiting = p.Waiting;
            foreach (Entity m in m_UnreachScratch)
            {
                if (!p.Members.Remove(m))
                    continue;
                m_PartyOf.Remove(m);
                m_PartySplits++;
                m_RegroupUnreachable++;
            }
            if (p.Members.Count < 2)
            {
                EndWait(p, now);
                EndParty(p);
            }
            if (waiting && (reach == 0 || !m_Parties.ContainsKey(p.Id)))
                m_RegroupReleased++;   // the wait ends now (Regroup boards the members here), not at the cap
        }

        /// <summary>Where member <paramref name="m"/> is, seen from the line of <paramref name="baseStation"/> (SkiPartyRules.PlaceOf).
        /// A skier's distance is measured flat to the base station (one Transform read per gate, only for a member skiing). A member on a
        /// lift carrier (its Host is that lift's base) can reach when SkiPartyRules.LiftCanReach holds for its lift's top.</summary>
        private MemberPlace PlaceAt(Entity m, Entity baseStation, bool readyHere, uint now)
        {
            if (readyHere)
                return MemberPlace.ReadyHere;
            if (m_Riders.TryGetValue(m, out Rider mr))
            {
                if (mr.State == CustodyState.DeckSeat)
                {
                    // at lunch (SkiPartyRules AtLunch, GateAct.Ignore): it holds nobody up and is never dropped. A family lunches as
                    // one (SkiLunchRules.PartySeats: the decision waits until every member that needs lunch can come), so a member at lunch
                    // seen from a gate is rare. A member the family lunch counted on and that did not come left the party at that point
                    // (SkiRiderSystem.Lunch.cs LunchSplit, lunchSplits), so the return gate finds no member a lap away for a lunch reason.
                    return SkiPartyRules.PlaceOf(false, true, mr.Leaving || mr.HomeWait, false, false, false, 0f, false, atLunch: true);
                }
                bool onLift = mr.State == CustodyState.Chair;
                bool here = mr.Host == baseStation && !mr.Down && (mr.State == CustodyState.Line || mr.State == CustodyState.Holding);
                bool liftReach = onLift && !mr.Leaving && !mr.HomeWait && LiftReach(mr, baseStation, now);
                return SkiPartyRules.PlaceOf(false, true, mr.Leaving || mr.HomeWait, onLift, here, false, 0f, liftReach);
            }
            if (!OnCustodyVehicle(m))
                return MemberPlace.Gone;
            if (m_OnCarrier.TryGetValue(m, out CarrierDay walk) && walk.Walk)
            {
                // a boot walker is where its hidden walk was: at lunch, in this line not ready yet, in another line, or on its way home
                if (walk.Lunch)
                    return SkiPartyRules.PlaceOf(false, true, false, false, false, false, 0f, false, atLunch: true);
                if (walk.Home)
                    return MemberPlace.GoingHome;
                return walk.Base == baseStation ? MemberPlace.HereNotReady : MemberPlace.OtherLine;
            }
            EntityManager em = EntityManager;
            if (!m_GateKnown)
            {
                m_GateKnown = true;
                m_GatePos = Live(baseStation) && em.HasComponent<Transform>(baseStation) ? em.GetComponentData<Transform>(baseStation).m_Position
                                                                                          : new float3(float.NaN);
            }
            float d = math.isnan(m_GatePos.x) ? float.MaxValue : math.distance(Compose(em, m).m_Position.xz, m_GatePos.xz);
            return SkiPartyRules.PlaceOf(false, false, false, false, false, true, d);
        }

        /// <summary>Rider <paramref name="mr"/> on a lift carrier can reach the line of <paramref name="baseStation"/> before
        /// the cap (SkiPartyRules.LiftCanReach): another lift, its top within ReachM, the ride left (RideFramesOf, from BoardedAt) plus the
        /// ski down in time. An unknown lift: no.</summary>
        private bool LiftReach(Rider mr, Entity baseStation, uint now)
        {
            if (mr.Host == baseStation)
                return false;   // this line's own lift: a whole lap away
            if (!m_BaseLoop.TryGetValue(mr.Host, out int l))
                return false;
            RideLoop loop = m_Loops[l];
            if (!Live(loop.Top) || !Live(baseStation))
                return false;
            float topToLine = DistanceTo(loop.Top, baseStation);
            if (!(topToLine <= SkiPartyRules.ReachM))
                return false;
            return SkiPartyRules.LiftCanReach(false, topToLine, SkiPartyRules.RideLeft(RideFramesOf(loop), mr.BoardedAt, now));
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
        /// one lift). The party stamp is NoteReroute. <paramref name="openOnly"/>: no lift that only waits for its own opening. Null also
        /// when the guest would come after that lift's last ride (ReachesInTime).</summary>
        private Entity RerouteTarget(Rider r, Entity from, bool openOnly)
        {
            Party p = PartyOfRider(r.Body);
            if (p != null && m_RerouteMemo.TryGetValue((p.Id, from), out Entity memo))
            {
                m_PartyReroutes++;
                return memo;
            }
            // a member rerouted in a later pass (the pass budget, or a skier reaching the closed line later) follows its party's target
            // while that line still takes riders, so the family never ends at two lifts
            if (p != null && p.Rerouted && p.RerouteFrom == from && SkiPartyRules.RerouteHolds(true, p.ReroutedAt, m_Simulation.frameIndex) &&
                Live(p.RerouteTo) && m_BaseLoop.ContainsKey(p.RerouteTo) && AcceptsRiders(p.RerouteTo) && !ClosedForRiders(p.RerouteTo) &&
                ReachesInTime(r, from, p.RerouteTo))
            {
                m_PartyReroutes++;
                m_RerouteMemo[(p.Id, from)] = p.RerouteTo;
                return p.RerouteTo;
            }
            Entity near = Live(r.Lodge) ? r.Lodge : from;
            Entity to = openOnly ? NearestLift(near, from, false) : NearestOpenLift(near, from);
            if (to != Entity.Null && !ReachesInTime(r, from, to))
                to = Entity.Null;   // too late for its last ride: home now, no walk to a line that sends it home
            if (p != null)
                m_RerouteMemo[(p.Id, from)] = to;
            return to;
        }

        /// <summary>Close lift rerouted member <paramref name="r"/> from <paramref name="from"/> to the line of
        /// <paramref name="to"/>, a walk of <paramref name="walk"/> frames. The party is stamped with the arrival there (ReroutedAt), so the
        /// hold (SkiPartyRules.RerouteHolds) runs from the arrival, not from the closing. A later member of the same reroute moves the
        /// arrival on; a new reroute (another line, or after the hold) counts its held members again.</summary>
        private void NoteReroute(Rider r, Entity from, Entity to, uint walk, uint now)
        {
            Party p = PartyOfRider(r.Body);
            if (p == null)
                return;
            uint arrive = now + walk;
            bool same = p.Rerouted && p.RerouteTo == to && SkiPartyRules.RerouteHolds(true, p.ReroutedAt, now);
            if (!same)
                p.RerouteHeldPeak = 0;
            p.ReroutedAt = same && SkiLiftDayRules.AtOrAfter(p.ReroutedAt, arrive) ? p.ReroutedAt : arrive;
            p.Rerouted = true;
            p.RerouteFrom = from;
            p.RerouteTo = to;
            p.RerouteWalk = walk;
        }

        /// <summary>The frames member <paramref name="m"/> needs to reach the line of <paramref name="closed"/> (the closed lift of a
        /// reroute, where the line pass sends it on), or uint.MaxValue when it will not come there: in that line, until it is ready;
        /// skiing, the flat distance at the slowest pace; on a lift, the ride left plus the ski down from its top
        /// (SkiPartyRules.LiftToLineFrames). In another line or on its way home: never. Never either once the lift opened again (its line
        /// boards there).</summary>
        private uint FramesToClosed(Entity m, Entity closed, uint now)
        {
            if (!Live(closed) || !ClosedForRiders(closed))
                return uint.MaxValue;
            if (m_Riders.TryGetValue(m, out Rider mr))
            {
                if (mr.Leaving || mr.HomeWait)
                    return uint.MaxValue;
                if (mr.State == CustodyState.Chair)
                {
                    if (!m_BaseLoop.TryGetValue(mr.Host, out int l))
                        return uint.MaxValue;
                    RideLoop loop = m_Loops[l];
                    if (!Live(loop.Top) || !EntityManager.HasComponent<Transform>(loop.Top) || !EntityManager.HasComponent<Transform>(closed))
                        return uint.MaxValue;   // DistanceTo reads 0 m without a Transform: never estimate from that
                    return SkiPartyRules.LiftToLineFrames(SkiPartyRules.RideLeft(RideFramesOf(loop), mr.BoardedAt, now), DistanceTo(loop.Top, closed));
                }
                if (mr.Host == closed && (mr.State == CustodyState.Line || mr.State == CustodyState.Holding))
                    return SkiLiftDayRules.AtOrAfter(now, mr.ReadyAt) ? 0u : mr.ReadyAt - now;
                return uint.MaxValue;
            }
            if (!OnCustodyVehicle(m))
                return uint.MaxValue;
            EntityManager em = EntityManager;
            if (!em.HasComponent<Transform>(closed))
                return uint.MaxValue;
            float d = math.distance(Compose(em, m).m_Position.xz, em.GetComponentData<Transform>(closed).m_Position.xz);
            return SkiPartyRules.SkiFrames(d);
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
            if (!SkiPartyRules.HomeWaitInLine(AcceptsRiders(baseStation)))
            {
                m_HomeWaitClosedSkips++;
                return false;   // A closed lift's line holds nobody (the caller sends it home)
            }
            Anchor a = AnchorAt(baseStation, SkiCustodyRules.KindLineAnchor);
            if (a == null)
                return false;
            uint now = m_Simulation.frameIndex;
            Rider r = Adopted(creature, fromCarrier, baseStation, CustodyState.Line);
            if (m_OnCarrier.TryGetValue(creature, out CarrierDay d) && d.Day)
                TakeDayNote(r, d);
            else
                AdoptDay(r);
            m_CardBook.EndLap(r.Citizen);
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
                        else if (mr.State == CustodyState.DeckSeat)
                            continue;   // at lunch, not waited for; its lunch ends home (the party goes home)
                        else if (mr.Host == p.HomeBase && !mr.Down && mr.State == CustodyState.Line && SkiLiftDayRules.AtOrAfter(now, mr.ReadyAt))
                        {
                            mr.HomeWait = true;   // in this line: it joins the way home
                            waiting++;
                            m_DirtyLines.Add(p.HomeBase);
                        }
                        else
                            elsewhere++;
                    }
                    else if (m_OnCarrier.TryGetValue(m, out CarrierDay at) && at.Lunch)
                        continue;   // walking to lunch: as at lunch
                    else if (OnCustodyVehicle(m))
                        elsewhere++;
                    else
                        m_MemberScratch.Add(m);
                }
                foreach (Entity gone in m_MemberScratch)
                    LeaveParty(gone);
                bool timeout = (int)(now - p.HomeSince) >= (int)SkiPartyRules.RegroupMaxFrames;
                bool takes = AcceptsRiders(p.HomeBase);
                if (!SkiPartyRules.HomeWaitEnds(elsewhere, timeout, takes) && m_Parties.ContainsKey(p.Id))
                    continue;
                if (m_ReleaseBudget < waiting)
                {
                    m_LineBacklog = true;   // one frame for the whole party: the next pass
                    continue;
                }
                if (elsewhere > 0 && !timeout && !takes)
                    m_HomeWaitClosedEnds++;   // The lift closed: no wait in its line
                else if (elsewhere > 0)
                    m_PartyHomeTimeouts++;
                m_PartyHomes++;
                m_MemberScratch.Clear();
                m_MemberScratch.AddRange(p.Members);
                foreach (Entity m in m_MemberScratch)
                {
                    try
                    {
                        if (m_Riders.TryGetValue(m, out Rider mr) && mr.HomeWait)
                            HomeFromBase(mr, now, HomeExit.Party);   // the visible way home side by side, else released here
                    }
                    catch (Exception e)
                    {
                        if (!PutOut(m, "way home", e))
                            throw;
                    }
                }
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
        private void ReleaseHome(Rider r, uint now, bool practice = true)
        {
            if (!RiderLive(r))
                return;
            if (m_ReleaseBudget != int.MaxValue)
                m_ReleaseBudget--;
            if (practice)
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
        // every creature of the save in custody at the load, by household (line, chair and holding riders from Adopt, skiers on a
        // run from NoteAdoptedSkier). A skier of the save that comes back into a line looks here for the rest of its family.
        private readonly Dictionary<Entity, List<(Entity Body, bool Skier)>> m_LoadHouseholds = new Dictionary<Entity, List<(Entity, bool)>>();
        private int m_PartiesRebuilt, m_PartyRejoin, m_PartyRejoinAlone;

        private void ForgetPartyLoad()
        {
            m_AdoptedSkiers.Clear();
            m_LoadHouseholds.Clear();
            m_PartiesRebuilt = m_PartyRejoin = m_PartyRejoinAlone = 0;
        }

        private void NoteLoadMember(Entity body, Entity household, bool skier)
        {
            if (household == Entity.Null)
                return;
            if (!m_LoadHouseholds.TryGetValue(household, out List<(Entity, bool)> list))
                m_LoadHouseholds[household] = list = new List<(Entity, bool)>(2);
            list.Add((body, skier));
        }

        /// <summary>Adopt's party rebuild (no saved data): the day riders of one household at one lodge on one lift that can
        /// meet form one party (SkiPartyRules.GroupByHousehold, CanMeet: the same carrier or line, or carriers within MeetM); its deadline
        /// is the members' earliest. before, every same-household rider of a lift was one party, also on chairs minutes apart. Families off
        /// (DevParties): no party.</summary>
        private void RebuildParties()
        {
            var riders = new List<Rider>();
            var keys = new List<LoadRider>();
            var households = new List<Entity>();
            EntityManager em = EntityManager;
            foreach (Rider r in m_Riders.Values)
            {
                if (!r.Day || r.Down || PartyOf(r.Body) != 0)
                    continue;   // a rider in the line at a top rides down alone
                Entity h = HouseholdOf(r.Body);
                NoteLoadMember(r.Body, h, false);
                riders.Add(r);
                households.Add(h);
                bool onCarrier = r.State == CustodyState.Chair || r.State == CustodyState.DeckSeat;
                bool shuttle = onCarrier && m_VehicleLoop.TryGetValue(r.Vehicle, out int l) && m_Loops[l].Shuttle;
                float3 pos = onCarrier && Live(r.Vehicle) && em.HasComponent<Transform>(r.Vehicle) ? em.GetComponentData<Transform>(r.Vehicle).m_Position
                                                                                                    : default;
                // one lift (Host = its base station). the carrier or anchor it sits on, and where that carrier is.
                keys.Add(new LoadRider(h.Index, r.Lodge.Index, r.Host.Index, true, r.Vehicle.Index, onCarrier, shuttle, pos));
            }
            if (riders.Count < 2)
                return;
            var ids = new int[riders.Count];
            int n = SkiPartyRules.GroupByHousehold(keys, ids, m_PartiesOn);
            if (!m_PartiesOn)
                Mod.Log.Info("Riders [party]: families are switched off (bridge rider parties): no family rebuilt from the save, every rider rides solo");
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

        /// <summary>NoteAdoptedSkier's step 5 half: a skier on a run at the load is a member of the save.</summary>
        private void NoteLoadSkier(Entity creature) => NoteLoadMember(creature, HouseholdOf(creature), true);

        /// <summary>TakeIntoLine's step 5: a skier adopted on a run at the load joins its household's party at this lodge, or forms one
        /// with another member of its household from the save that is still in custody without a party (SkiPartyRules.Rejoin): in a line,
        /// on a chair or skiing.: before, only another skier of the save that was back in a line counted, so a two-member family split
        /// between a chair and a run at the save (the rebuild leaves the chair member alone) never came together again.</summary>
        private void RejoinParty(Rider r)
        {
            if (!r.Day || PartyOf(r.Body) != 0 || r.Lodge == Entity.Null)
                return;
            Entity h = HouseholdOf(r.Body);
            Party existing = null;
            RejoinPartner kind = RejoinPartner.None;
            Entity partner = Entity.Null;
            uint partnerDeadline = r.Deadline;
            if (h != Entity.Null && m_PartiesOn)
            {
                m_GateKnown = false;   // PlaceAt measures from this line (r.Host = its base station)
                foreach (Party p in m_Parties.Values)
                    if (p.Household == h && p.Lodge == r.Lodge && AnyCanReach(p, r.Host))
                    {
                        existing = p;
                        break;
                    }
                if (existing == null)
                    partner = SavePartner(r, h, out kind, out partnerDeadline);
            }
            switch (SkiPartyRules.Rejoin(m_PartiesOn, h != Entity.Null, existing != null, kind))
            {
                case RejoinAction.Join:
                    JoinParty(existing, r.Body);
                    existing.Deadline = SkiPartyRules.EarlierDeadline(existing.Deadline, r.Deadline);
                    r.Deadline = existing.Deadline;
                    m_PartyRejoin++;
                    break;
                case RejoinAction.Form:
                {
                    Party p = NewParty(h, r.Lodge, SkiPartyRules.EarlierDeadline(partnerDeadline, r.Deadline), Math.Min(partner.Index, r.Body.Index));
                    JoinParty(p, partner);
                    JoinParty(p, r.Body);
                    r.Deadline = p.Deadline;
                    if (m_Riders.TryGetValue(partner, out Rider o))
                        o.Deadline = p.Deadline;
                    else if (m_OnCarrier.TryGetValue(partner, out CarrierDay d))
                    {
                        d.Deadline = p.Deadline;   // a partner still skiing brings the party deadline back to its next line
                        m_OnCarrier[partner] = d;
                    }
                    m_PartyRejoin += 2;
                    break;
                }
                default:
                    if (m_PartiesOn)
                        m_PartyRejoinAlone++;   // nobody of its household from the save is in custody now (or the household is unknown)
                    return;
            }
            if (m_PartyRejoin <= 2)
                Mod.Log.Info($"Riders [party]: a skier of the save is back with its family at the line ({(existing != null ? "joined a rebuilt party" : $"formed one with a {(kind == RejoinPartner.ReturnedSkier ? "skier" : "rider")} of the save")}), at frame {m_Simulation.frameIndex}");
        }

        /// <summary>Whether a member of party <paramref name="p"/> can reach the line of <paramref name="baseStation"/> soon (CanReach:
        /// in it, or skiing near it). A party whose members are on a chair or in another line is no party to join here.</summary>
        private bool AnyCanReach(Party p, Entity baseStation)
        {
            foreach (Entity m in p.Members)
                if (SkiPartyRules.CanReach(PlaceAt(m, baseStation, false, m_Simulation.frameIndex)))
                    return true;
            return false;
        }

        /// <summary>Another member of household <paramref name="h"/> from the save, for lodge r.Lodge, still in custody and in no party, that
        /// can reach this line soon (CanReach): a day rider in this line (or walking to it; not on its way home) or a day skier near it.
        /// One on a chair or in another line is a lap away, so a party formed with it must not wait for it. Null when none.</summary>
        private Entity SavePartner(Rider r, Entity h, out RejoinPartner kind, out uint deadline)
        {
            kind = RejoinPartner.None;
            deadline = r.Deadline;
            if (!m_LoadHouseholds.TryGetValue(h, out List<(Entity Body, bool Skier)> members))
                return Entity.Null;
            foreach ((Entity body, bool skier) in members)
            {
                if (body == r.Body || PartyOf(body) != 0 || !Live(body))
                    continue;
                if (!SkiPartyRules.CanReach(PlaceAt(body, r.Host, false, m_Simulation.frameIndex)))
                    continue;
                if (m_Riders.TryGetValue(body, out Rider o))
                {
                    if (!o.Day || o.Lodge != r.Lodge || o.Leaving || o.HomeWait || o.Down)
                        continue;
                    kind = skier ? RejoinPartner.ReturnedSkier : RejoinPartner.SaveRider;
                    deadline = o.Deadline;
                    return body;
                }
                if (m_OnCarrier.TryGetValue(body, out CarrierDay d) && d.Day && d.Lodge == r.Lodge && StillOnCarrier(body))
                {
                    kind = RejoinPartner.SaveRider;
                    deadline = d.Deadline;
                    return body;
                }
            }
            return Entity.Null;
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
                   $"\"partyHomes\":{m_PartyHomes},\"partyHomeTimeouts\":{m_PartyHomeTimeouts}," +
                   $"\"homeWaitClosedEnds\":{m_HomeWaitClosedEnds},\"homeWaitClosedSkips\":{m_HomeWaitClosedSkips}," +
                   $"\"regroupUnreachable\":{m_RegroupUnreachable},\"regroupReleased\":{m_RegroupReleased},\"regroupRerouteHeld\":{m_RegroupRerouteHeld}," +
                   $"\"regroupRerouteBoards\":{m_RegroupRerouteBoards},\"regroupWaitMoved\":{m_RegroupWaitMoved},";
        }

        private string PartyLoadJson() =>
            $"\"partiesRebuilt\":{m_PartiesRebuilt},\"partyRejoin\":{m_PartyRejoin},\"partyRejoinAlone\":{m_PartyRejoinAlone}," +
            $"\"skiersOfSaveOut\":{m_AdoptedSkiers.Count},";

        /// <summary>The families in one phrase for the day log line.</summary>
        private string PartyText() =>
            $"families: {m_PartiesTaken} taken ({m_PartyMembersTaken} members), {m_Parties.Count} in custody, {m_Regroups} boardings after " +
            $"{m_RegroupWaits} regroup waits ({m_RegroupTimeouts} timed out, {m_RegroupReleased} released early), " +
            $"{m_RegroupUnreachable} members dropped that could not reach the line, {m_PartyApart} apart, {m_PartyHomes} went home together " +
            $"({m_PartyHomeTimeouts} timed out, {m_HomeWaitClosedEnds} left at once at a closed lift, {m_HomeWaitClosedSkips} sent home " +
            $"from a closed lift's base), {m_PartiesRebuilt} rebuilt at the load, {m_PartyRejoin} rejoined";
    }
}
