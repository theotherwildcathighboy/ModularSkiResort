// SkiRiderSystem, the skier card's read (SkiResortHubUISystem.SkierCard.cs). A guest is in one table at a time: m_Riders in line, on a lift,
// at lunch and on a hidden way; SkiCarrierSystem's states on a trail and on a boot walk; after the release in none, only its own
// components and m_CardBook know it. CardFacts asks them in that order for one citizen (SkierCardRules.Of decides).
// m_CardBook counts each guest's day, at events only. Memory only. Main thread.

using Colossal.Entities;
using Game.Citizens;
using Game.Common;
using Game.Creatures;
using Unity.Entities;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        private readonly SkierDayBook<Entity> m_CardBook = new SkierDayBook<Entity>();

        /// <summary>Taken in at its lodge's door for <paramref name="lift"/>. A summer tram's sightseer has no ski day.</summary>
        private void BookGuest(Entity citizen, Entity lodge, Entity lift)
        {
            if (citizen != Entity.Null && !SeasonClosedStation(lift))
                m_CardBook.Begin(EntryDayNow(), citizen, lodge);
        }

        /// <summary>SkiCarrierSystem.NoteDayRun: the skier skied this much of the trail. A person not in the book (a patroller) stays out.</summary>
        internal void NoteTrail(Entity citizen, Entity run, float meters)
        {
            if (citizen != Entity.Null && run != Entity.Null)
                m_CardBook.Run(citizen, run, meters);
        }

        /// <summary>The counts of this citizen's day. False: none.</summary>
        internal bool TryCardDay(Entity citizen, out SkierDayBook<Entity>.Entry day) => m_CardBook.TryGet(EntryDayNow(), citizen, out day);

        /// <summary>What the tables and the citizen's own components say about it now, with the lift, trail or lodge that goes with it
        /// (SkierCardRules.PlaceOf). False: it is here for no ski day (a patroller at work, a summer tram's sightseer).</summary>
        internal bool CardFacts(Entity citizen, SkiCarrierSystem carriers, out SkierFacts f, out Entity place, out Entity lodge)
        {
            EntityManager em = EntityManager;
            f = default;
            place = lodge = Entity.Null;
            uint now = m_Simulation.frameIndex;
            Entity body = em.TryGetComponent(citizen, out CurrentTransport transport) && Live(transport.m_CurrentTransport) ? transport.m_CurrentTransport : Entity.Null;
            f.Booked = m_CardBook.TryGet(EntryDayNow(), citizen, out SkierDayBook<Entity>.Entry day);
            f.Released = day.Released;
            f.Since = now - day.ReleasedAt;
            lodge = day.Lodge;
            if (body != Entity.Null && m_Riders.TryGetValue(body, out Rider r))
            {
                if (r.Patrol || SeasonClosedStation(r.State == CustodyState.DeckSeat ? r.LunchBase : r.Host))
                    return false;
                f.InTable = true;
                f.State = r.State;
                f.Ready = SkiLiftDayRules.AtOrAfter(now, r.ReadyAt);
                f.Inside = r.WalkPlanned && !SkiLiftDayRules.AtOrAfter(now, r.WalkAt);
                f.RunDown = r.RunDownTo != 0u && r.RunDownTo == r.ReadyAt;
                f.Leaving = r.Leaving;
                f.Waits = r.HomeWait;
                f.Down = r.Down;
                f.AtTable = SkiLunchRules.AtOrAfter(now, r.ArriveAt);
                place = r.Host;
                if (r.Lodge != Entity.Null)
                    lodge = r.Lodge;
                if (r.State == CustodyState.DeckSeat)
                    lodge = r.Host;
                return true;
            }
            if (body != Entity.Null && m_BusRiders.TryGetValue(body, out Rider onBus))
            {
                f.InTable = true;
                f.State = onBus.State;
                f.BusRides = onBus.Riding;
                f.BusHome = onBus.Home;
                place = onBus.Host;
                return true;
            }
            if (body != Entity.Null && carriers != null && carriers.CardState(body, ref f, out Entity run, out Entity baseStation, out Entity walkLodge))
            {
                if ((SkiPatrolSweepSystem.Current != null && SkiPatrolSweepSystem.Current.IsOnPatrol(body)) ||
                    (baseStation != Entity.Null && SeasonClosedStation(baseStation)))
                    return false;
                place = f.HasRun ? run : baseStation;
                if (walkLodge != Entity.Null)
                    lodge = walkLodge;
                return true;
            }
            if (!f.Released && m_Claimed.IsCreated && m_Claimed.Contains(citizen) && em.TryGetComponent(citizen, out Leisure leisure) &&
                leisure.m_TargetAgent != Entity.Null && !f.Booked)
            {
                f.Claimed = true;
                lodge = leisure.m_TargetAgent;
                Entity sign = m_SkiDays != null ? m_SkiDays.SignOfLodge(lodge) : Entity.Null;
                if (m_Seasons == null)
                    m_Seasons = World.GetExistingSystemManaged<SkiSeasonSystem>();
                if (sign != Entity.Null && m_Seasons != null && !m_Seasons.IsOpen(sign))
                    return false;   // a summer visit
            }
            Entity building = em.TryGetComponent(citizen, out CurrentBuilding at) ? at.m_CurrentBuilding : Entity.Null;
            f.Moving = body != Entity.Null;
            f.InBuilding = !f.Moving && building != Entity.Null;
            f.InLodge = f.InBuilding && building == lodge;
            f.HeadsToLodge = f.Moving && lodge != Entity.Null && em.TryGetComponent(body, out Target target) && target.m_Target == lodge;
            f.GoesHome = em.TryGetComponent(citizen, out TravelPurpose trip) && trip.m_Purpose == Purpose.GoingHome;
            return true;
        }
    }
}
