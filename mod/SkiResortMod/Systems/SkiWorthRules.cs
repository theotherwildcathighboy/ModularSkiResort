// What a day at this ski area is worth to a guest: the one number (Q) every price rule reads. 1 at an attraction of 100 or less, then one
// hundredth more per point, 2 at 200, 3 at 300. A better resort can charge more; a small one keeps the plain curves.
// Q comes from the attraction the area has when fully open (SkiResortAttractivenessSystem.ComputePresale): every trail, lodge, patrol hut and the
// school open, full staffing, every finished lift powered. So only building and removing move it, never a thaw, a power cut or a missing worker.
// What is open today still counts in full in the chance to come (SnowFactor). Nothing is saved.
// SkiLiftTicketSystem.Compose works Q out once per tick and area (AreaPrice.Worth); every other rule and the hub read it there.
// Pure file: Unity.Mathematics and SkiDayRules' price numbers only, Burst-callable. Mirror: hubRules.ts dayWorth / judgedTicket / passTicket.
// Tests: tests/ResortBatch WorthTests.

using Unity.Mathematics;

namespace SkiResortMod.Systems
{
    public static class SkiWorthRules
    {
        /// <summary>The attraction worth exactly 1, and the most the score reaches (SkiResortScore.MaxAttraction).</summary>
        public const int ParAttraction = 100, MaxAttraction = 300;

        /// <summary>The highest day ticket a lesson is judged against, at a worth of 1 (it grows with the worth).</summary>
        public const int JudgedTicketAtPar = 200;

        /// <summary>Q = clamp(attraction, 100, 300) / 100.</summary>
        public static double DayWorth(int attraction)
            => math.clamp(attraction, ParAttraction, MaxAttraction) / (double)ParAttraction;

        /// <summary>A worth as the curves read it: a value that is not finite or not above 0 reads 1.</summary>
        public static double Clean(double worth) => worth > 0.0 && math.isfinite(worth) ? worth : 1.0;

        /// <summary>The day ticket a lesson and the lodge spend are judged against: the ticket itself, but no more than 200 x Q. A ticket set
        /// beyond that sells no extra lessons. Every ticket up to 200 reads as itself.</summary>
        public static int JudgedTicket(int ticket, double worth)
            => ticket <= 0 ? 0 : math.min(ticket, (int)math.floor(JudgedTicketAtPar * Clean(worth) + 0.5));

        /// <summary>The ticket that earns the most from ski days at the area: price x (240 Q + tolerance - price) is highest at half of the
        /// price that leaves no guest. 120 at Q 1, 246 at Q 1.88 and 380 at Q 3 with a luxury lodge (tolerance 40).</summary>
        public static int BestTicket(int tolerance, double worth)
            => math.min(SkiDayRules.PriceMax, (int)math.floor((SkiDayRules.PriceFullAt * Clean(worth) + math.max(0, tolerance)) / 2.0 + 0.5));

        /// <summary>The day ticket a season pass and a destination pass are judged against: the ticket itself, but no more than the area's
        /// BestTicket. A buyer compares the pass with a ticket guests really pay. A ticket set far above that for the sale, and lowered once the
        /// passes are sold, sells no pass more.</summary>
        public static int PassTicket(int ticket, int tolerance, double worth)
            => ticket <= 0 ? 0 : math.min(ticket, BestTicket(tolerance, worth));

        /// <summary>The worth while the area's score is not ready (the first moments after a load): the ticket set is accepted as 200 is at a
        /// worth of 1, so nothing reads it as too dear. No guest is priced in that time (the gate and the ski days wait for the score).</summary>
        public static double UnknownWorth(int ticket)
            => math.clamp(ticket / (double)JudgedTicketAtPar, 1.0, MaxAttraction / (double)ParAttraction);

        // ---- The lodge that carries the area's attraction ----
        // The game's sightseeing tourists choose a building by its own attractiveness, and the city's tourism sums the squares of them. One lodge
        // with the whole attraction adds what N lodges with 1 / sqrt(N) each added, and it is the one that draws visitors as the resort it
        // stands for. The others carry 0.

        /// <summary>An active lodge as the choice reads it. Index = its entity index (the older building first in a tie).</summary>
        public struct Carrier
        {
            public bool Reachable, Merged;
            public int Capacity, Index;
        }

        /// <summary><paramref name="a"/> carries the attraction before <paramref name="b"/>: a lodge visitors reach (a road at its door and near the runs), then
        /// one of the mod's own lodges before a merged building, then the bigger one, then the lower entity index.</summary>
        public static bool CarriesBefore(in Carrier a, in Carrier b)
            => a.Reachable != b.Reachable ? a.Reachable : a.Merged != b.Merged ? !a.Merged : a.Capacity != b.Capacity ? a.Capacity > b.Capacity : a.Index < b.Index;
    }
}
