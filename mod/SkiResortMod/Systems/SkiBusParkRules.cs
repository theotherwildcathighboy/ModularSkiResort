// Park and ride at a Ski Bus Station: who drives there, how many cars, and which homes are asked. The rest of his day is a bus guest's
// (SkiBusPlanRules), with the drive in place of the walk to the stop.
// One person per car and household: the guests get off the evening bus one by one, and the game would send the family of the driver home on foot.
// Pure file: System only, Burst-safe (tests/ResortBatch SkiBusParkTests).
// Engine notes: EngineNotes/SkiCoachSystem.md

namespace SkiResortMod.Systems
{
    public static class SkiBusParkRules
    {
        /// <summary>The game's own parking spaces within this straight distance (m) of a station count. hubRules.ts RULE_DIST_M.busParking is its
        /// mirror (test-hub-rules T-units.3).</summary>
        public const float SpacesM = 150f;

        /// <summary>People up to this far (m) from a station drive there. Who lives within SkiBusPlanRules.WalkM of a stop walks.</summary>
        public const float DriveM = 3000f;

        /// <summary>After a load: a parked car this near (m) to a stop brought its keeper to the bus. Wider than SpacesM, because the game parks him
        /// farther away when the near spaces are taken.</summary>
        public const float CarAtStopM = SkiParkingRules.RadiusM;

        /// <summary>At most this many buildings per station and day are asked. The parking spaces and the seats are gone long before.</summary>
        public const int MostHomes = 400;

        /// <summary>Of <paramref name="found"/> buildings around a station, is this one asked today? At most MostHomes of them, spread evenly over the
        /// list and others the next day.</summary>
        public static bool IsAsked(int index, int found, int day)
        {
            if (index < 0 || index >= found)
                return false;
            if (found <= MostHomes)
                return true;
            long from = (long)index + (day % found + found) % found;
            return (from + 1) * MostHomes / found != from * MostHomes / found;
        }

        /// <summary>The cars that may still set out. <paramref name="coming"/>: the guests of the station who drive and are not at the hill yet. Those among
        /// them who have parked count twice, so a car too few is sent and never one too many.</summary>
        public static int Room(int spaces, int parked, int coming) => SkiDayRules.CarRoom(spaces, parked, coming);
    }
}
