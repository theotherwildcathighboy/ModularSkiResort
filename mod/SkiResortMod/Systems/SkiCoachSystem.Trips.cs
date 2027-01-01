// SkiCoachSystem.Trips: what the hub's card of a stop shows of each bus (SkiBusTripRules). A read on demand, only while a card or the
// Buildings page is open (SkiCoachSystem.Desk TryCard): it changes nothing of the stop, not even which bus loads.

using System;
using System.Collections.Generic;
using Unity.Mathematics;
using At = SkiResortMod.Systems.SkiBusPlanRules.At;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiCoachSystem
    {
        private readonly List<SkiBusFleetRules.Bus> m_CardBuses = new List<SkiBusFleetRules.Bus>(SkiBusFleetRules.MaxBuses);
        private readonly List<bool> m_CardStuck = new List<bool>(SkiBusFleetRules.MaxBuses);
        private readonly List<BusTrip> m_CardTrips = new List<BusTrip>(SkiBusFleetRules.MaxBuses);
        private readonly List<BusSpot> m_CardSpots = new List<BusSpot>(SkiBusFleetRules.MaxBuses);

        /// <summary>The rows and the places of the buses that serve this stop. One that shares the buses of another stop has one row: the run that comes by.</summary>
        private void CardTrips(Stop its, bool planned, ref SkiBusCard card)
        {
            uint frame = m_SimulationSystem.frameIndex;
            double hour = SkiDayRules.HourOf(m_Time.normalizedTime);
            Stop home = its.Home ?? its;
            int loader = -1, offered = -1;
            m_CardBuses.Clear();
            m_CardStuck.Clear();
            foreach (Coach coach in m_Coaches.Values)
            {
                if (coach.Stop != home.Entity || coach.Removed)
                    continue;
                bool ends = coach.AtEnd && !coach.Calls;
                At where = ends ? coach.Target == coach.Stop ? At.Stop : At.Hill : coach.Up ? At.Up : At.Down;
                m_Loads.TryGetValue(coach.Vehicle, out int2 load);
                if (where == At.Stop && coach.Vehicle == home.LoadsUp)
                    loader = m_CardBuses.Count;
                if (where == At.Down && coach.Vehicle == home.ComesNext)
                    offered = m_CardBuses.Count;
                m_CardBuses.Add(new SkiBusFleetRules.Bus
                {
                    Where = where, Able = coach.CanDrive, Up = load.x, Home = load.y,
                    Rest = where != At.Down || !home.Times.Known ? 0.0 : RestOf(home, coach, home.Times.Down(LeftAt(coach, frame))),
                });
                m_CardStuck.Add(!ends && home.Times.Known && IsStuck(home, coach, RideHours(coach, frame), frame));
            }
            // not on the road: in the lodge at the hill, or a new one that will stand at the stop
            for (int off = home.Buses - m_CardBuses.Count, i = 0; i < off; i++)
            {
                m_CardBuses.Add(new SkiBusFleetRules.Bus { Where = i < home.InLodge ? At.Hill : At.Stop, Able = true });
                m_CardStuck.Add(false);
            }
            SkiBusTripRules.Places(m_CardSpots, m_CardBuses, m_CardStuck);
            card.Spots = m_CardSpots.ToArray();
            if (!planned || its.NextUp.Hour < 0.0 && m_Riders.CustodyOff)
                return;
            if (its.Home != null)
                card.Trips = new[] { new BusTrip { State = its.NextUp.Hour < 0.0 ? BusTripState.WithGuests : BusTripState.Leaves, Hour = its.NextUp.Hour, Free = its.NextUp.Seats } };
            else
            {
                SkiBusTripRules.Fill(m_CardTrips, its.Day, its.Times, hour, its.NextUp, m_CardBuses, m_CardStuck, loader, m_Seats, its.Booked, its.Room, offered);
                card.Trips = m_CardTrips.ToArray();
            }
        }

        /// <summary>This bus on the road is in a traffic jam. Another cause than traffic does not count.</summary>
        private bool IsStuck(Stop stop, Coach coach, double rode, uint frame)
        {
            if (coach.NoRoadSince != 0 || coach.Crashed || coach.MissingSince != 0)
                return false;
            double left = (LeftAt(coach, frame) + 48.0) % 24.0;
            return SkiBusRideRules.IsStuck(rode, coach.Up ? stop.Times.Up(left) : stop.Times.Down(left), stop.Times.Taught(coach.Up, left));
        }
    }
}
