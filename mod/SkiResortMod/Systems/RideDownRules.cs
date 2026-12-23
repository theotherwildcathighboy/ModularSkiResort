// The ride down: a guest at the top of a gondola or a tram with no way to ski waits in a line at the TOP station and rides a cabin back
// to the base. Chairs never carry anyone down. Riding down has no hours: closing, the deadline, the dark and the player's Close stop the
// boarding at the base only, and the lift runs while somebody waits at its top. Whatever stops the lift itself (DownStop) sends the line
// on the hidden trip home (SkiRiderSystem.DayAtTop), so nobody is left at the top. Applied by SkiRiderSystem.Down.cs. Pure: linked into
// tests/LiftBatch (RideDownTests).

namespace SkiResortMod.Systems
{
    /// <summary>Why a lift takes nobody down (RideDownRules.StopOf). None = its top line rides.</summary>
    public enum DownStop : byte { None = 0, StationGone = 1, NoLift = 2, Ruin = 3, Debris = 4, Storm = 5, NoPower = 6, TimedOut = 7 }

    public static class RideDownRules
    {
        /// <summary>A lift that carries riders down: gondola cabins and tram cabins, never chairs.</summary>
        public static bool Carries(byte carrierKind) =>
            carrierKind == SkiCustodyRules.KindCabin || carrierKind == SkiCustodyRules.KindCarriage;

        /// <summary>What stops the lift itself. The player's Close, the hours, a closed area, closed trails and the dark are no stop: the
        /// lift still brings its top line down, then holds.</summary>
        public static DownStop StopOf(bool baseStands, bool topStands, bool liftKnown, bool ruin, bool debris, bool storm, bool noPower)
        {
            if (!baseStands || !topStands)
                return DownStop.StationGone;
            if (!liftKnown)
                return DownStop.NoLift;
            if (ruin)
                return DownStop.Ruin;
            if (debris)
                return DownStop.Debris;
            if (storm)
                return DownStop.Storm;
            return noPower ? DownStop.NoPower : DownStop.None;
        }

        /// <summary>Whether a day rider at the top that no ski carrier took rides down, for another lap or for home. A family (not
        /// <paramref name="alone"/>) keeps the hidden trip.</summary>
        public static bool Rides(bool carries, bool boardingPlaceKnown, DownStop stop, bool alone) =>
            carries && boardingPlaceKnown && stop == DownStop.None && alone;

        /// <summary>Whether a rider whose day ends at the top skis down once more: the run fits (<paramref name="fits"/>,
        /// SkiPaceRules.LastRunFits) and a trail is open for it now (<paramref name="openWay"/>). On a dark trail only where no lift brings it
        /// down (<paramref name="ridesDown"/>): from a chairlift skiing is the only way. A family keeps the hidden trip.</summary>
        public static bool SkisLastRun(bool fits, bool alone, bool ridesDown, bool openWay) => fits && alone && (openWay || !ridesDown);

        /// <summary>Whether a leaving rider still has a way to ski from this top: an open trail in reach (<paramref name="open"/>), in the lift
        /// hours, and after sunset one with lights (<paramref name="lit"/>). A tram counts like a gondola here: it runs on in the dark, but
        /// its trails do not.</summary>
        public static bool OpenWay(bool open, bool lit, DarkPhase phase, bool outOfHours) => open && !outOfHours && (lit || phase == DarkPhase.Day);

        /// <summary>Whether this rider can ride down at all: a day rider outside a family. The others keep the ways they had before.</summary>
        public static bool Fits(bool day, bool alone) => day && alone;

        /// <summary>Whether a rider found in the line of a top station waits there for the ride down (a load, or a lift that started at this
        /// station is gone): not one on its way home, and no member of a family.</summary>
        public static bool WaitsForRide(bool leaving, bool homeWait, bool alone) => !leaving && !homeWait && alone;

        /// <summary>Whether a rider in the top line boards a cabin at the boarding place: the cabins move and the rider stood in the line
        /// (SkiLiftDayRules.MayBoardFromLine). No hour, deadline or close is asked.</summary>
        public static bool MayBoard(bool liftHeld, uint stoodAt, uint readyAt, uint now) =>
            !liftHeld && SkiLiftDayRules.AtOrAfter(now, readyAt) && SkiLiftDayRules.MayBoardFromLine(stoodAt, readyAt, now);

        /// <summary>Whether a rider gets off at the base: one on its way down always (also a short ride, also when no pass saw the cabin come
        /// closer), any other by SkiLiftDayRules.OffAtBase.</summary>
        public static bool OffAtBase(bool down, bool comingDown, uint boardedAt, uint now, uint rideFrames) =>
            down || SkiLiftDayRules.OffAtBase(comingDown, boardedAt, now, rideFrames);

        /// <summary>The lift must run: riders on its carriers, or riders at its top who wait for a cabin (the last cabin). The occupied input
        /// of LiftLoopHold.ClosedForGate.</summary>
        public static bool Occupied(int onCarriers, int waitingAtTop) => onCarriers > 0 || waitingAtTop > 0;

        /// <summary>The longest a top line stands with nobody boarding: one game hour. A tram has two cabins only, so its line also gets the
        /// time of one trip up and one down (<paramref name="rideFrames"/> one way).</summary>
        public static uint WaitFrames(bool shuttle, uint rideFrames) => SkiCustodyRules.HoldWindowFrames + (shuttle ? 2u * rideFrames : 0u);

        /// <summary>The rider waits longer than <paramref name="waitFrames"/> and nobody boarded at this top for as long
        /// (<paramref name="lastBoardAt"/>, 0 = never).</summary>
        public static bool TimedOut(uint waitsSince, uint lastBoardAt, uint waitFrames, uint now)
        {
            uint from = lastBoardAt != 0u && SkiLiftDayRules.AtOrAfter(lastBoardAt, waitsSince) ? lastBoardAt : waitsSince;
            return SkiLiftDayRules.AtOrAfter(now, from + waitFrames);
        }

        /// <summary>The exit of a rider whose ride down ended without a cabin: the way home when it was leaving or its day ended while it
        /// waited, else the hidden lap.</summary>
        public static TopExit FallbackExit(bool leaving, TopExit now) => leaving ? TopExit.Leave : now;
    }
}
