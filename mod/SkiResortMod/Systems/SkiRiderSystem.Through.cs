// Guests who stay seated at a mid station while its cabins run through (ChairPinSystem.Seam.cs). They decide where a guest who changes
// decides, at the station (StayUp, StayDown): Rider.Through. At the seam the two cabins trade places, so the guest changes the cabin too
// (CrossSeam), in the same frame, on the same seat: the eye sees one ride. Everybody else gets off there, as at any station.
// One boarding is one ride. The second lift adds only its height (Rider.Leg).
// A mid station that stops this (SeamClosed) lets the guests off in the next pass, at the station they are in. Nothing is saved: after a
// load a guest in a cabin gets off at the next station, as in any lift.

using System;
using System.Collections.Generic;
using Game.Objects;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        /// <summary>Which part of a ride through a mid station the guest is on.</summary>
        private const byte LegOnly = 0, LegCounted = 1, LegSecond = 2;   // LegCounted: the first lift's part is on the skier card

        private int m_ThroughUp, m_ThroughDown, m_ThroughLeft;   // this load: guests over a seam, and guests put off by a seam that closed
        private readonly List<Rider> m_CrossScratch = new List<Rider>();

        private void ForgetThrough() => m_ThroughUp = m_ThroughDown = m_ThroughLeft = 0;

        internal string ThroughText() => m_ThroughUp + " guests rode through up, " + m_ThroughDown + " down, " + m_ThroughLeft + " let off by a seam that closed";

        /// <summary>This guest can stay seated from the lift at the first station to the lift at the second one, the other half of its mid
        /// station.</summary>
        private bool CanStay(Rider r, Entity from, Entity to) =>
            r.State == CustodyState.Chair && !r.RideOn && m_ChairPin.SeamAhead(r.Vehicle, from, to);

        /// <summary>CanStay for a guest on the way up. The upper lift takes nobody new while it is closed.</summary>
        internal bool CanStayUp(Entity creature, Entity top, Entity upperBase) =>
            m_Riders.TryGetValue(creature, out Rider r) && !r.Down && CanStay(r, top, upperBase) && !ClosedForRiders(upperBase);

        /// <summary>The guest goes on with the upper lift and stays seated for it. False: it gets off and changes.</summary>
        internal bool StayUp(Entity creature, Entity top, Entity upperBase)
        {
            if (!CanStayUp(creature, top, upperBase))
                return false;
            m_Riders[creature].Through = true;
            return true;
        }

        /// <summary>A guest who came down to a mid station and goes on down with the lift below (RideOnDown's rule) stays seated for it.</summary>
        private bool StayDown(in RideLoop loop, Rider r)
        {
            if (!r.Down || !r.Day || !GoesOnDown(r.Body, r.Lodge, loop.Base, r.DownHome, out RideLoop lower) || !CanStay(r, loop.Base, lower.Top))
                return false;
            r.Through = true;
            return true;
        }

        /// <summary>The ride of a guest off at a top: on the card and as this lift's observed ride. A ride through a mid station counts once, with the
        /// height of both lifts.</summary>
        private void CountRideUp(in RideLoop loop, Rider r)
        {
            if (r.Leg == LegCounted)
                return;   // it wanted to ride on, and the seam closed before it got there
            NoteRide(loop.Base, r.BoardedAt);
            if (r.Day)
            {
                SkiResortDaySystem ledger = SkiResortDaySystem.Current;
                float day = m_CardBook.Ride(r.Citizen, ledger?.RiseOf(loop.Base) ?? 0f, sameRide: r.Leg == LegSecond);
                ledger?.NoteSkierVertical(loop.Base, r.Citizen, day);
            }
            r.Leg = LegCounted;
        }

        /// <summary>The guests whose cabin has no open seam ahead any more get off at the next station, whatever happened to the seam. Before each
        /// Proximity pass.</summary>
        private void DropMissedSeams()
        {
            foreach (Rider r in m_Riders.Values)
                if (r.Through && !m_ChairPin.SeamStillAhead(r.Vehicle))
                {
                    r.Through = false;
                    m_ThroughLeft++;
                }
        }

        /// <summary>The guest rode over the seam and its cabin still comes closer to the upper base station: no ride ends there. A long stop on this
        /// way looks like a full ride to RideDownRules.OffAtBase.</summary>
        private bool ComesOverSeam(Rider r) => r.Leg == LegSecond && !r.Down && m_ChairPin.SeamJustBehind(r.Vehicle);

        /// <summary>One cabin of the lower lift and one of the upper lift trade places at the seam of a mid station: those who ride on trade
        /// cabins. ChairPinSystem calls it in the frame in which the cabins move. Never throws: an error here stops the guests, not the lifts.</summary>
        internal void CrossSeam(Entity lowerCabin, Entity upperCabin, Entity lowerBase, Entity upperBase)
        {
            if (!m_InGame || m_Disabled)
                return;
            try
            {
                Cross(lowerCabin, upperCabin, lowerBase, upperBase);
            }
            catch (Exception e)
            {
                StopCustody(e);
            }
        }

        private void Cross(Entity lowerCabin, Entity upperCabin, Entity lowerBase, Entity upperBase)
        {
            if (LoadOf(lowerCabin) + LoadOf(upperCabin) == 0)
                return;
            if (!m_VehicleLoop.TryGetValue(lowerCabin, out int lowerLoop) || !m_VehicleLoop.TryGetValue(upperCabin, out int upperLoop) ||
                m_Loops[lowerLoop].Base != lowerBase || m_Loops[upperLoop].Base != upperBase)
            {
                // The lifts are being read again: these guests get off here
                foreach (Rider r in m_Riders.Values)
                    if (r.Vehicle == lowerCabin || r.Vehicle == upperCabin)
                        r.Through = false;
                return;
            }
            RideLoop lower = m_Loops[lowerLoop], upper = m_Loops[upperLoop];
            EntityManager em = EntityManager;
            int seats = math.min(SeatsOf(lower), SeatsOf(upper));
            ulong inLower = 0UL, inUpper = 0UL;   // the seats of those who stay in their cabin
            m_CrossScratch.Clear();
            foreach (Rider r in m_Riders.Values)
            {
                if (r.Vehicle != lowerCabin && r.Vehicle != upperCabin)
                    continue;
                if (r.Through && r.Down == (r.Vehicle == upperCabin))
                {
                    m_CrossScratch.Add(r);
                    continue;
                }
                r.Through = false;
                if (em.Exists(r.Body) && em.HasComponent<Relative>(r.Body))
                {
                    if (r.Vehicle == lowerCabin)
                        inLower = SkiCustodyRules.Take(inLower, SeatOf(lower, r, seats));
                    else
                        inUpper = SkiCustodyRules.Take(inUpper, SeatOf(upper, r, seats));
                }
            }
            if (m_CrossScratch.Count == 0)
                return;
            EnsureTagged(lowerCabin, KindOf(lower));
            EnsureTagged(upperCabin, KindOf(upper));
            uint now = m_Simulation.frameIndex;
            int up = 0;
            foreach (Rider r in m_CrossScratch)
            {
                try
                {
                    if (!RiderLive(r))
                        continue;
                    ref ulong taken = ref (r.Down ? ref inLower : ref inUpper);
                    RideLoop to = r.Down ? lower : upper;
                    int own = SeatOf(r.Down ? upper : lower, r, seats);
                    int seat = own < 0 || (taken & (1UL << own)) != 0UL ? SkiCustodyRules.FreeSeat(taken, seats) : own;
                    if (seat < 0)
                    {
                        r.Through = false;   // no seat: it gets off in the next pass
                        continue;
                    }
                    taken = SkiCustodyRules.Take(taken, seat);
                    Hand(r, r.Down ? lowerCabin : upperCabin, SeatAt(to, seat), ActivityOf(to), SeatTurn(to));
                    r.Host = to.Base;
                    r.BoardedAt = now;
                    r.Leg = LegSecond;
                    if (r.Down)
                    {
                        m_DownCabins.Add(lowerCabin);
                        m_ThroughDown++;
                    }
                    else
                    {
                        m_ThroughUp++;
                        up++;
                    }
                }
                catch (Exception e)
                {
                    if (!PutOut(r.Body, "mid station", e))
                        throw;
                }
            }
            if (up > 0)
            {
                SkiResortDaySystem.Current?.NoteRodeOn(upperBase, up);
                SkiSeasonReportSystem.Current?.NoteRodeOn(upperBase, up);
            }
        }

        private int SeatOf(in RideLoop loop, Rider r, int seats)
        {
            SkiCustodyRules.SeatLook look = LookOf(loop);
            bool known = loop.TypeIndex >= 0 && loop.TypeIndex < SkiCatalog.Lifts.Count;
            return SkiCustodyRules.SeatIndexOf(EntityManager.GetComponentData<Relative>(r.Body).m_Position, seats, look,
                                               known ? SkiCatalog.Lifts[loop.TypeIndex].SeatTopM : 0f, known ? SkiCatalog.Lifts[loop.TypeIndex].SeatZM : 0f);
        }

        /// <summary>The cabins of this mid station turn again: nobody stays seated there. The guests get off as at any station.
        /// Never throws.</summary>
        internal void SeamClosed(Entity lowerBase, Entity upperBase)
        {
            if (m_Disabled)
                return;
            try
            {
                foreach (Rider r in m_Riders.Values)
                    if (r.Through && (r.Host == lowerBase || r.Host == upperBase))
                    {
                        r.Through = false;
                        m_ThroughLeft++;
                    }
            }
            catch (Exception e)
            {
                StopCustody(e);
            }
        }

        /// <summary>The rope speed of this lift, m/s. At a mid station it is a little beside its type's.</summary>
        internal static float SpeedOf(in RideLoop loop) =>
            loop.SpeedMps > 0f ? loop.SpeedMps : loop.TypeIndex >= 0 && loop.TypeIndex < SkiCatalog.Lifts.Count ? SkiCatalog.Lifts[loop.TypeIndex].SpeedMps : 0f;
    }
}
