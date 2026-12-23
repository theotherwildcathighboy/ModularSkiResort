// What a day at this ski area is worth to a guest: the one number (Q) every price rule reads. 1 at an attraction of 100 or less, then one
// hundredth more per point, 2 at 200. A better resort can charge more; a small one keeps the plain curves.
// Q comes from the attraction the area has when fully open (SkiResortAttractivenessSystem PresaleResult: every trail open, every installed
// lodge and the school active, full staffing). So a thaw, a closed trail, the night or a missing worker never moves the price guests accept;
// building, removing and the power of the lifts do. How much is open today still counts in full in the chance to come (SnowFactor). No smoothing, no state, nothing saved.
// Readers: SkiLiftTicketSystem.Compose works Q out once per tick and area (AreaPrice.Worth). The ski days, the party price check, the
// destination pass, the pass and lesson demand and the hub read it there. A guest's own factor would multiply Q here, in one place.
// Pure file: `using Unity.Mathematics;` only, Burst-callable. Mirror: hubRules.ts dayWorth / judgedTicket. Tests: tests/ResortBatch WorthTests.

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class SkiWorthRules
    {
        /// <summary>The attraction worth exactly 1, and the most the score reaches (SkiResortScore.MaxAttraction).</summary>
        public const int ParAttraction = 100, MaxAttraction = 200;

        /// <summary>The highest day ticket a pass or a lesson is judged against, at a worth of 1 (it grows with the worth).</summary>
        public const int JudgedTicketAtPar = 200;

        /// <summary>Q = clamp(attraction, 100, 200) / 100.</summary>
        public static double DayWorth(int attraction)
            => math.clamp(attraction, ParAttraction, MaxAttraction) / (double)ParAttraction;

        /// <summary>A worth as the curves read it: a value that is not finite or not above 0 reads 1.</summary>
        public static double Clean(double worth) => worth > 0.0 && math.isfinite(worth) ? worth : 1.0;

        /// <summary>The day ticket a season pass and a lesson are judged against: the ticket itself, but no more than 200 x Q. A ticket set
        /// beyond that sells no extra passes or lessons. Every ticket up to 200 reads as itself.</summary>
        public static int JudgedTicket(int ticket, double worth)
            => ticket <= 0 ? 0 : math.min(ticket, (int)math.floor(JudgedTicketAtPar * Clean(worth) + 0.5));

        // ---- The lodge that carries the area's attraction ----
        // The game's sightseeing tourists choose a building by its own attractiveness, and the city's tourism sums the squares of them. One lodge
        // with the whole attraction adds what N lodges with 1 / sqrt(N) each added, and it is the one that draws visitors as the resort it
        // stands for. The others carry 0.

        /// <summary>An active lodge as the choice reads it. Index = its entity index (the older building first in a tie).</summary>
        public struct Carrier
        {
            public bool Road, Merged;
            public int Capacity, Index;
        }

        /// <summary><paramref name="a"/> carries the attraction before <paramref name="b"/>: a lodge that takes arrivals by road, like the ski days' targets, then
        /// one of the mod's own lodges before a merged building, then the bigger one, then the lower entity index.</summary>
        public static bool CarriesBefore(in Carrier a, in Carrier b)
            => a.Road != b.Road ? a.Road : a.Merged != b.Merged ? !a.Merged : a.Capacity != b.Capacity ? a.Capacity > b.Capacity : a.Index < b.Index;
    }
}
