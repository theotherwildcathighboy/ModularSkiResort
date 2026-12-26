// SkiRiderSystem.LunchWalk: the custody side of the visible walk to lunch (pure rules LunchWalkRules.cs, the walk itself
// SkiCarrierSystem.BootWalk.cs). SeatLunch asks WalkToLunch first: a guest in its lift's line leaves the table onto a walk carrier and holds
// its seat in m_LunchWalks. At the door LunchWalkDone sits it down (SitAtLunch). A walk that ends in no lunch gives the seat back and ends as
// a lunch does (EndLunch). The guest is on a carrier or an anchor of ours all the way. No route, a cap, the camera or the time: the hidden walk.
// Memory only: a walk to lunch is saved like a walk to the line it came from, and loads as one.
// Engine notes: EngineNotes/SkiRiderSystem.Lunch.md. Main thread.

using System;
using System.Collections.Generic;
using Game.Objects;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        private readonly LunchWalkBook<Entity, Entity> m_LunchWalks = new LunchWalkBook<Entity, Entity>();
        private readonly List<Entity> m_LunchWalkLost = new List<Entity>();
        private Func<Entity, bool> m_LunchWalkKnown;
        private readonly List<(Entity Lodge, Entity Base)> m_LunchRoutes = new List<(Entity, Entity)>();   // the base lunch pairs of the links
        private int m_LunchRouteRev = int.MinValue, m_LunchRouteNext;

        private void ForgetLunchWalks()
        {
            m_LunchWalks.Clear();
            m_LunchRoutes.Clear();
            m_LunchRouteRev = int.MinValue;
            m_LunchRouteNext = 0;
        }

        /// <summary>The seats taken by ours at this lodge: at lunch on its lunch seat, and walking to it.</summary>
        private int LunchSeatsTaken(Entity lodge) =>
            (m_LunchSeats.TryGetValue(lodge, out Anchor seat) ? LoadOf(seat.Entity) : 0) + m_LunchWalks.At(lodge);

        /// <summary>A guest in the line of <paramref name="baseStation"/> walks to its lunch at <paramref name="lodge"/> in sight, side by
        /// side with its family (the party's lanes). <paramref name="standing"/>: it stood in the line before (a member hidden past the drawn
        /// slots keeps the hidden walk); an arrival is shown. False: nothing changed, the caller seats it with the hidden walk.
        /// True: the guest left the table.</summary>
        private bool WalkToLunch(Rider r, Entity lodge, Entity baseStation, uint now, uint walk, uint end, bool standing)
        {
            m_LunchWalks.Ask();
            BootWalkStartFn start = BootWalkStart;
            Func<Entity, Entity, float> length = BootRouteLength;
            bool hooks = start != null && length != null, stands = LodgeStands(lodge);
            bool inLine = r.State == CustodyState.Line && r.Host == baseStation && !r.Down;
            bool unseen = EntityManager.HasComponent<Unspawned>(r.Body), pastSlots = unseen && standing;
            float m = hooks && stands && inLine && !pastSlots ? length(lodge, baseStation) : -1f;
            HomeRefuse why = LunchWalkRules.Gate(hooks, stands, inLine, pastSlots, m, walk, end - now, out uint budget);
            if (why != HomeRefuse.None)
            {
                m_LunchWalks.Refuse(why);
                return false;
            }
            var day = new CarrierDay
            {
                Base = baseStation, Lodge = r.Lodge, Citizen = r.Citizen, Deadline = r.Deadline, Day = r.Day, Outing = r.Outing, Walk = true,
                Lunch = true, LunchLodge = lodge, LunchArrive = now + walk, LunchEnd = end,
            };
            Entity body = r.Body;
            float lane = BootWalkRules.LaneOf(PartyIndexOf(body), math.hash(new int2(body.Index, body.Version)));
            WalkRefuse refuse = start(body, lodge, baseStation, BootWalkGoal.Lunch, lane, day.LunchArrive, BootWalkRules.LatestFrame(now, budget));
            if (refuse != WalkRefuse.None)
            {
                m_LunchWalks.Refuse(refuse);
                return refuse == WalkRefuse.Lost;   // Lost: the guest is no longer ours, nobody is left to seat
            }
            m_OnCarrier[body] = day;
            m_LunchWalks.Start(body, day.Citizen, lodge);
            m_LunchedToday.Add(day.Citizen);   // not asked again, and its family counts it as gone to lunch
            m_LunchedBodies.Add(body);
            m_LunchTallyRev++;
            m_DirtyLines.Add(baseStation);
            if (unseen)
                ShowWalker(body);
            return true;
        }

        /// <summary>The lodges a guest from this lift base may walk to for lunch: a walk in a save names only the lift base. Empty until the
        /// lodge list of the load is known. Main thread.</summary>
        internal void CopyLunchLodgesOf(Entity baseStation, List<Entity> into)
        {
            RefreshLunchLinks(m_Simulation.frameIndex);
            if (m_LunchLinks.TryGetValue(baseStation, out List<LunchLinkTo> links))
                foreach (LunchLinkTo k in links)
                    into.Add(k.Lodge);
        }

        /// <summary>The walk carrier's walk to lunch is over: at the door, or the lodge or the lift base is gone. The guest sits down
        /// (LunchWalkRules.AtDoor), hidden until its lunch pass finds a deck seat, or gives up. False when it is no such walker on that
        /// carrier (the caller releases it).</summary>
        internal bool LunchWalkDone(Entity creature, Entity carrier, Entity baseStation, Entity lodge)
        {
            if (!m_InGame || m_Disabled || !m_OnCarrier.TryGetValue(creature, out CarrierDay d) || !d.Lunch || !OnCarrier(creature, carrier))
                return false;
            uint now = m_Simulation.frameIndex;
            m_OnCarrier.Remove(creature);
            Rider r = Adopted(creature, carrier, Live(baseStation) ? baseStation : lodge, CustodyState.SkiCarrier);
            TakeDayNote(r, d);
            try
            {
                if (LunchWalkRules.AtDoor(LunchOn, LodgeStands(lodge), now, d.LunchEnd, d.Deadline) == LunchDoor.Seat &&
                    SitAtLunch(r, lodge, baseStation, baseStation, false, now, SkiLunchRules.AtOrAfter(now, d.LunchArrive) ? 0u : d.LunchArrive - now, d.LunchEnd))
                {
                    m_LunchWalks.End(creature, true, out _);
                    return true;
                }
            }
            catch (Exception e)
            {
                LunchPutOut(r, "lunch door", e);
                LunchWalkLost(creature);
                return true;
            }
            LunchWalkLost(creature);
            // no lunch: from here as at the end of one (its line, another lift's line, or the way home), never a release on the spot
            r.State = CustodyState.DeckSeat;
            r.Host = lodge;
            r.LunchStation = r.LunchBase = baseStation;
            r.LunchTop = false;
            r.DeckSlot = -1;
            r.DeckTried = true;
            r.ArriveAt = r.LunchEnd = now;
            r.LunchSeatedAt = now == 0u ? 1u : now;
            EndLunchSafe(r, now, false);
            return true;
        }

        /// <summary>A walk that ended in no lunch: the seat is free and the guest may be asked for lunch again today.</summary>
        private void LunchWalkLost(Entity body)
        {
            if (!m_LunchWalks.End(body, false, out Entity citizen))
                return;
            m_LunchedToday.Remove(citizen);
            m_LunchedBodies.Remove(body);
            m_LunchTallyRev++;
        }

        /// <summary>In the lunch pass: the seats of walkers that left their carrier without LunchWalkDone (Delete all, the citizen gone, the
        /// ski carriers off) are free. At most BootWalkRules.MaxWalkers dictionary reads.</summary>
        private void PruneLunchWalks()
        {
            if (m_LunchWalks.Count == 0)
                return;
            m_LunchWalkKnown = m_LunchWalkKnown ?? (b => m_OnCarrier.TryGetValue(b, out CarrierDay d) && d.Lunch && StillOnCarrier(b));
            m_LunchWalks.CopyLost(m_LunchWalkKnown, m_LunchWalkLost);
            foreach (Entity b in m_LunchWalkLost)
                LunchWalkLost(b);
        }

        /// <summary>In the lunch pass around noon: asks for the route of one linked (lodge, lift base) pair, so it is built when the first
        /// guest walks. A kept route answers at once; a build stays within the route budget of the frame.</summary>
        private void WarmLunchRoutes(int minute)
        {
            Func<Entity, Entity, float> length = BootRouteLength;
            if (length == null || !LunchWalkRules.WarmsRoutes(minute))
                return;
            RefreshLunchLinks(m_Simulation.frameIndex);
            if (m_LunchRouteRev != m_LunchLinkRev)
            {
                m_LunchRouteRev = m_LunchLinkRev;
                m_LunchRoutes.Clear();
                foreach (KeyValuePair<Entity, List<LunchLinkTo>> kv in m_LunchLinks)
                    if (m_BaseLoop.ContainsKey(kv.Key))
                        foreach (LunchLinkTo k in kv.Value)
                            m_LunchRoutes.Add((k.Lodge, kv.Key));
            }
            if (m_LunchRoutes.Count == 0)
                return;
            m_LunchRouteNext = (m_LunchRouteNext + 1) % m_LunchRoutes.Count;
            (Entity lodge, Entity at) = m_LunchRoutes[m_LunchRouteNext];
            length(lodge, at);
        }
    }
}
