// r57: the patrol's read of today's ski-day trip measure (r53 L3, SkiDayTripDay). The patrol sweep's call times a called-in patroller's trip
// by this city's own trips (PatrolSweepRules.TripMemory): the guests' door-to-arrival time from moving off to the arrival, the four phases
// of every trip cell summed. Its own file so the [trips] cells (SkiDayTripDay.cs, SkiDaySystem.Jobs.cs TripMeasure) stay untouched.
// Main thread only (TripDayPass writes m_TripDay on the main thread). Reads only; nothing is saved.

namespace SkiResortMod.Systems
{
    public sealed partial class SkiDaySystem
    {
        /// <summary>r57: today's trip day for the patrol: its day key (SkiDayTripDay.NoDay before the first pass after a load), the arrived
        /// trips and their hours with each cell's mean capped (PatrolSweepRules.GuestDaySum). False with no trip counted today.</summary>
        internal bool TryTripSample(out int dayKey, out int trips, out double cappedHours)
        {
            dayKey = m_TripDay.DayKey;
            PatrolSweepRules.GuestDaySum(m_TripDay.N, m_TripDay.WalkTo, m_TripDay.Wait, m_TripDay.Ride, m_TripDay.WalkFrom, out trips, out cappedHours);
            return dayKey != SkiDayTripDay.NoDay && trips > 0;
        }
    }
}
