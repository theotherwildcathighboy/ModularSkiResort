// SkiRiderSystem.Pitch: the line wait of a lift at its live ride pitch. A RideLoop copy (ChairPinSystem.CopyRideLoops) carries
// the carriers riding and half the loop (LengthM), so loop / carriers = the pitch the hub shows (SkiResortStatsSystem, ChairPin's
// TryGetLoop: the same loop and count). LiftPitchRules.LineWaitS turns it into seconds; a tram (Shuttle) waits on its people per hour.
// Readers: SkiRiderSystem.EntryWaitS (the entry pick) and SkiCarrierSystem.LiftNumbersAt (the lap budget). Main thread.
using Colossal.Entities;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace SkiResortMod.Systems
{
    public sealed partial class SkiRiderSystem
    {
        /// <summary>The line wait (s) for <paramref name="ridersAhead"/> at <paramref name="loop"/>. <paramref name="stationDistanceM"/> is
        /// the one-way length when the loop has none (the tram: LengthM 0); below 0 = measured here (station to station).</summary>
        internal float LineWaitAtS(in RideLoop loop, int ridersAhead, float stationDistanceM = -1f)
        {
            LiftTypeDef def = SkiCatalog.LiftByIndex(loop.TypeIndex);
            int riding = loop.Shuttle || loop.Vehicles == null ? 0 : loop.Vehicles.Length;
            float pitch = LiftPitchRules.RidePitchM(riding, 2.0 * loop.LengthM, def, loop.SpeedMps);
            double oneWay = loop.LengthM > 0f ? loop.LengthM : stationDistanceM >= 0f ? stationDistanceM : StationDistanceM(loop);
            return LiftPitchRules.LineWaitS(ridersAhead, def, oneWay, pitch);
        }

        /// <summary>Base to top station, m (0 when either is gone).</summary>
        private float StationDistanceM(in RideLoop loop)
        {
            if (!Live(loop.Base) || !Live(loop.Top) ||
                !EntityManager.TryGetComponent<Transform>(loop.Base, out var b) || !EntityManager.TryGetComponent<Transform>(loop.Top, out var t))
                return 0f;
            return math.distance(b.m_Position, t.m_Position);
        }
    }
}
