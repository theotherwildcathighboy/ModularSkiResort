// Tests for ResortStarRules.cs (resort stars). Oracles are literal hand values.
//   RS-1 star 1: a lift, a lodge, a trail, a guest; each alone is missing by name
//   RS-2 the goals of the stars 2 to 5, one below and at each; a star needs every star below it
//   RS-3 the records: best month, twelve months in a row, a gap breaks them, a bad year after a good one takes nothing back
//   RS-4 the lift hours: at least three watched months, the best twelve count, closed lifts are not in the hours
//   RS-6 the stars that count for the tourism bonus, and the ones a lift keeps for the next Welcome Sign
//   RS-5 three mountains as the game measured them (small, middle, large)

using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using K = SkiResortMod.Systems.StarNeedKind;
using R = SkiResortMod.Systems.ResortStarRules;

namespace ResortBatch
{
    public static class ResortStarTests
    {
        private static readonly List<StarNeed> s_Needs = new List<StarNeed>();

        private static StarFacts Facts(int attraction, int guests, int bands = 7, bool profit = false, int watch = 0, int pct = -1) => new StarFacts
        {
            Lifts = 1, Lodges = 1, Trails = 1, Attraction = attraction, Bands = bands, BestMonth = guests,
            Record = new StarRecord { YearProfit = profit, YearMonths = profit ? 12 : 3, WatchMonths = watch, LiftPct = pct },
        };

        private static string Missing(int star, StarFacts f)
        {
            R.Needs(star, f, s_Needs);
            return string.Join(",", s_Needs.Where(n => !n.Done).Select(n => n.Kind));
        }

        private static int Stars(StarFacts f) => R.Earned(f, new List<StarNeed>());

        private static List<StarMonth> Months(int first, params int[] nets) => nets.Select((n, i) => new StarMonth { Key = first + i, Guests = 10 * i, Net = n, Known = true }).ToList();

        private static SkiSeasonMonthRow Watched(int key, int day, int shut) => new SkiSeasonMonthRow { Key = key, Day = day, Snow = shut };

        public static void Run(Func<bool, string, string, bool> check)
        {
            void C(bool ok, string where, string msg) => check(ok, where, msg);

            const string W1 = "stars RS-1 the first star";
            C(Missing(1, default) == "Lift,Lodge,Trail,FirstGuest" && Stars(default) == 0, W1, "nothing built: all four are missing");
            C(Missing(1, new StarFacts { Lifts = 2, Lodges = 1, Trails = 3 }) == "FirstGuest", W1, "built, no guest yet");
            C(Stars(new StarFacts { Lifts = 1, Lodges = 1, Trails = 1, BestMonth = 1 }) == 1, W1, "the first guest: one star");
            C(Stars(new StarFacts { Lodges = 1, Trails = 1, BestMonth = 900, Attraction = 200 }) == 0, W1, "no lift: none, whatever the guests");

            const string W2 = "stars RS-2 the goals";
            C(Stars(Facts(49, 100)) == 1 && Stars(Facts(50, 99)) == 1 && Stars(Facts(50, 100)) == 2, W2, "star 2: attraction 50, 100 guests in one month");
            C(Stars(Facts(100, 249)) == 2 && Stars(Facts(99, 250)) == 2 && Stars(Facts(100, 250, 3)) == 2 && Stars(Facts(100, 250)) == 3, W2, "star 3: 100, 250, three trail colors");
            C(Stars(Facts(150, 500)) == 3 && Stars(Facts(149, 500, profit: true)) == 3 && Stars(Facts(150, 500, profit: true)) == 4, W2, "star 4: 150, 500, a year with a profit");
            C(Stars(Facts(200, 1000, profit: true, watch: 3, pct: 79)) == 4 && Stars(Facts(200, 1000, profit: true, watch: 2, pct: 95)) == 4 &&
              Stars(Facts(200, 1000, profit: true, watch: 3, pct: 80)) == 5 && Stars(Facts(199, 1000, profit: true, watch: 12, pct: 99)) == 4, W2, "star 5: 200, 1,000, lifts open 80 % over three or more months");
            C(Stars(Facts(300, 5000)) == 3, W2, "no year with a profit: the fifth star's guests do not skip the fourth");
            C(Missing(4, Facts(122, 410)) == "Attraction,MonthGuests,YearProfit", W2, "what is missing goes to the hub by name");
            R.Needs(6, Facts(300, 5000), s_Needs);
            C(s_Needs.Count == 0, W2, "five stars: nothing more");
            C(R.Clamp(-1) == 0 && R.Clamp(9) == 5 && R.Clamp(3) == 3, W2, "a saved number out of range is clamped");

            const string W3 = "stars RS-3 the records";
            StarRecord year = R.Record(Months(100, 5, 5, 5, -10, -10, 5, 5, 5, 5, 5, 5, 5), new List<SkiSeasonMonthRow>());
            C(year.YearMonths == 12 && year.YearNet == 30 && year.YearProfit && year.BestMonth == 110, W3, "twelve months, 10 x 5 - 20 = 30: a profit; best month 110");
            StarRecord eleven = R.Record(Months(100, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9), new List<SkiSeasonMonthRow>());
            C(eleven.YearMonths == 11 && eleven.YearNet == 99 && !eleven.YearProfit, W3, "eleven months are no year");
            var gap = Months(100, 9, 9, 9, 9, 9, 9);
            gap.AddRange(Months(107, 9, 9, 9, 9, 9, 9, 9));
            C(R.Record(gap, new List<SkiSeasonMonthRow>()).YearMonths == 7, W3, "a missing month starts the count again");
            var bad = Months(100, Enumerable.Repeat(5, 12).Concat(Enumerable.Repeat(-50, 12)).ToArray());
            StarRecord after = R.Record(bad, new List<SkiSeasonMonthRow>());
            C(after.YearProfit && after.YearNet == -600, W3, "the good year stays, the hub shows the last twelve months");
            var thirteen = Months(100, Enumerable.Repeat(5, 14).ToArray());
            StarMonth unknown = thirteen[1];
            unknown.Known = false;
            thirteen[1] = unknown;
            StarRecord part = R.Record(thirteen, new List<SkiSeasonMonthRow>());
            C(part.YearMonths == 12 && part.YearProfit && part.BestMonth == 130, W3, "a month without all its costs: twelve months after it make a year");
            unknown = thirteen[3];
            unknown.Known = false;
            thirteen[3] = unknown;
            part = R.Record(thirteen, new List<SkiSeasonMonthRow>());
            C(part.YearMonths == 10 && !part.YearProfit && part.BestMonth == 130, W3, "... ten after it do not, and its guests still count");

            const string W4 = "stars RS-4 lift hours";
            var none = new List<StarMonth>();
            C(R.Record(none, new List<SkiSeasonMonthRow>()).LiftPct == -1, W4, "no month watched: unknown");
            StarRecord two = R.Record(none, new List<SkiSeasonMonthRow> { Watched(5, 1000, 0), Watched(6, 1000, 100) });
            C(two.WatchMonths == 2 && two.LiftPct == 95, W4, "two months: (2,000 - 100) / 2,000 = 95 %, too few");
            var winters = new List<SkiSeasonMonthRow> { Watched(10, 1000, 100), Watched(11, 1000, 100), Watched(12, 1000, 100), Watched(22, 1000, 900), Watched(23, 1000, 900), Watched(24, 1000, 900) };
            StarRecord best = R.Record(none, winters);
            C(best.WatchMonths == 3 && best.LiftPct == 90, W4, "a good winter, then a bad one: the good one counts");
            C(R.Record(none, new List<SkiSeasonMonthRow> { Watched(1, 1000, 0), Watched(2, 0, 0), Watched(3, 1000, 0) }).WatchMonths == 2, W4, "a month without lift hours is not watched");

            const string W5 = "stars RS-5 three mountains";
            C(Stars(Facts(86, 218, profit: true)) == 2 && Missing(3, Facts(86, 218)) == "Attraction,MonthGuests", W5, "small: attraction 86, 218 guests: two stars");
            C(Stars(Facts(159, 818, profit: true, watch: 6, pct: 90)) == 4, W5, "middle: 159, 818: four");
            C(Stars(Facts(208, 1133, profit: true, watch: 6, pct: 90)) == 5 && Missing(5, Facts(208, 1133, profit: true, watch: 6, pct: 71)) == "LiftHours", W5, "large: 208, 1,133: five, or four while its lifts stand too often");

            const string W6 = "stars RS-6 the stars that count";
            C(R.Holding(5, 200) == 5 && R.Holding(5, 199) == 4 && R.Holding(5, 149) == 3 && R.Holding(4, 60) == 2 && R.Holding(4, 49) == 1 && R.Holding(1, 0) == 1 && R.Holding(2, 300) == 2 && R.Holding(0, 300) == 0,
              W6, "of the saved stars the highest whose attraction stands today");
            bool good = true;
            for (int stars = 1; stars <= R.MaxStars; stars++)
                foreach (uint frame in new[] { 0u, 1u, 512u, 4000000000u })
                    foreach (int sign in new[] { 1, 7, 900000 })
                        good &= R.KeptStars(R.KeptRow(stars, frame, sign)) == stars && R.KeptRow(stars, frame, sign) > 0 && R.SameKept(R.KeptRow(stars, frame, sign), R.KeptRow(1, frame, sign));
            C(good, W6, "a kept row gives back its stars, and the rows of one sign belong together");
            C(!R.SameKept(R.KeptRow(3, 512, 7), R.KeptRow(3, 512, 8)) && !R.SameKept(R.KeptRow(3, 512, 7), R.KeptRow(3, 513, 7)) && R.KeptStars(0) == 0, W6, "another sign or a later day is another mark; no row, no stars");
        }
    }
}
