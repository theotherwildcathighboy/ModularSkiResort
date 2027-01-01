// Tests for ResortStarRules.cs (resort stars). Oracles are literal hand values.
//   RS-1 star 1   RS-2 the list and the goals of the stars 2 to 5   RS-3 the records: best month, a year in a row   RS-4 a farm of 300 m trails
//   RS-5 the cities as the game measured them (small, middle, large, many short runs)   RS-6 the stars that count, the ones a lift keeps
//   RS-7 what counts: trails, night skiing, a park, the specialties   RS-8 April with everything closed takes nothing from the counts
//   RS-9 good months: guests, open lifts, room, at most four of one season   RS-10 all the money on the first day, other winters, two areas
//   RS-11 a long game: a bad month stays bad when its lift hours fall out of the record   RS-12 what a bulldozed Welcome Sign hands on
//   RS-13 what one more lift, trail, lodge, school, patrol, park or lit trail does for the next star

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

        private static StarFacts Facts(int attraction, int guests, int bands = 7, bool profit = false, int good = 0, int great = 0) => new StarFacts
        {
            Lifts = 40, Lodges = 17, Trails = 200, MountainLodges = 1, Hotels = 1, School = true, Patrol = true, Parks = 1, Lit = 3, Attraction = attraction, Bands = bands, BestMonth = guests,
            Record = new StarRecord { YearProfit = profit, YearMonths = profit ? 12 : 3, GoodMonths = good, GreatMonths = great },
        };

        private static StarFacts City(int attraction, int guests, int bands, int trails, int lifts, int lodges, int mountain, int specialties, int parks, int hotels, bool profit, int good, int great) => new StarFacts
        {
            Lifts = lifts, Lodges = lodges, Trails = trails, MountainLodges = mountain, Hotels = hotels, School = true, Patrol = true, Parks = parks, Specialties = specialties,
            Attraction = attraction, Bands = bands, BestMonth = guests,
            Record = new StarRecord { YearProfit = profit, YearMonths = 12, GoodMonths = good, GreatMonths = great },
        };

        private static string Shown(int star, StarFacts f)
        {
            R.Needs(star, f, s_Needs);
            return string.Join(" ", s_Needs.Where(n => !n.Done).Select(n => $"{n.Kind} {n.Now}/{n.Goal}"));
        }

        private static string Missing(int star, StarFacts f)
        {
            R.Needs(star, f, s_Needs);
            return string.Join(",", s_Needs.Where(n => !n.Done).Select(n => n.Kind));
        }

        private static int Stars(StarFacts f) => R.Earned(f, new List<StarNeed>());

        private static List<StarMonth> Months(int first, params int[] nets) => nets.Select((n, i) => new StarMonth { Key = first + i, Guests = 10 * i, Net = n, Known = true }).ToList();

        private static SkiSeasonMonthRow Watched(int key, int day, int shut) => new SkiSeasonMonthRow { Key = key, Day = day, Snow = shut };

        /// <summary>Four runs (green, blue, black, a lit one is the blue) and two lifts as they stand, then as if open: SkiResortAttractivenessSystem.ComputePresale's steps.</summary>
        private static SkiResortScore.Result WhenOpen(double open, bool shut)
        {
            var runs = new List<SkiResortScore.RunInput>();
            foreach (byte band in new byte[] { SkiResortScore.BandGreen, SkiResortScore.BandBlue, SkiResortScore.BandBlack, SkiResortScore.BandGreen })
                runs.Add(SkiResortScore.AsIfOpen(new SkiResortScore.RunInput
                {
                    Kind = runs.Count == 3 ? SkiResortScore.KindCatTrack : band == SkiResortScore.BandBlue ? SkiResortScore.KindNight : SkiResortScore.KindGroomed, Band = band, AreaM2 = 30000, OpenFactor = open,
                    Served = !shut, TopM = 900, BottomM = 600,
                }, true, false));
            var lifts = new List<SkiResortScore.LiftInput>
            {
                SkiResortScore.AsIfOpen(new SkiResortScore.LiftInput { Complete = true, Powered = !shut, SeasonHeld = shut }),
                SkiResortScore.AsIfOpen(new SkiResortScore.LiftInput { Complete = true, Powered = !shut, SeasonHeld = shut, PlayerClosed = shut }),
            };
            var area = new SkiResortScore.AreaInput
            {
                ActiveLodges = 2, Efficiency = 1.0, SchoolActive = true, Settings = new SkiResortScore.ScoreSettings { K = 4, SnowGating = false },
                Lodges = new List<SkiResortScore.LodgeInput> { new SkiResortScore.LodgeInput(), new SkiResortScore.LodgeInput { LodgeIndex = 1 } },
            };
            return SkiResortScore.Compute(area, runs, lifts, null);
        }

        /// <summary>A hill of <paramref name="trails"/> equal trails in three colors with everything else the fifth star counts, as if open.</summary>
        private static SkiResortScore.Result Farm(int trails, double areaM2, double vertical)
        {
            var runs = new List<SkiResortScore.RunInput>();
            for (int i = 0; i < trails; i++)
                runs.Add(new SkiResortScore.RunInput
                {
                    Kind = SkiResortScore.KindGroomed, Band = (byte)(SkiResortScore.BandGreen + i % 3), AreaM2 = areaM2, OpenFactor = 1.0, Served = true, TopM = 600 + vertical, BottomM = 600,
                });
            var lifts = new List<SkiResortScore.LiftInput>();
            for (int i = 0; i < R.LiftGoal[5]; i++)
                lifts.Add(new SkiResortScore.LiftInput { Complete = true, Powered = true });
            var lodges = new List<SkiResortScore.LodgeInput>();
            for (int i = 0; i < R.LodgeGoal[5]; i++)
                lodges.Add(new SkiResortScore.LodgeInput());
            var area = new SkiResortScore.AreaInput { ActiveLodges = lodges.Count, Efficiency = 1.0, SchoolActive = true, Settings = new SkiResortScore.ScoreSettings { K = 4, SnowGating = false }, Lodges = lodges };
            return SkiResortScore.Compute(area, runs, lifts, null);
        }

        /// <summary>The months until star <paramref name="star"/> when everything stands from <paramref name="first"/> on and every ski month (from
        /// <paramref name="open"/> to <paramref name="close"/>, 0 = January) is perfect. <paramref name="firstMonth"/> = the season year's first.</summary>
        private static int Fastest(int first, int star, int open = 11, int close = 3, int firstMonth = 7)
        {
            var months = new List<StarMonth>();
            for (int n = 0; n < 60; n++)
            {
                StarFacts f = Facts(300, 5000);
                f.Record = R.Record(months, new List<SkiSeasonMonthRow>(), firstMonth);
                if (Stars(f) >= star)
                    return n;
                int month = (first + n) % 12;   // 0 = January
                months.Add(new StarMonth { Key = first + n, Guests = (open <= close ? month >= open && month <= close : month >= open || month <= close) ? 5000 : 0, Net = 1000, Known = true });
            }
            return -1;
        }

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
            C(Stars(Facts(100, 249)) == 2 && Stars(Facts(99, 250)) == 2 && Stars(Facts(100, 250, 1)) == 2 && Stars(Facts(100, 250)) == 3, W2, "star 3: 100, 250, green and blue");
            StarFacts flat = Facts(100, 250, 3);
            C(Stars(flat) == 3, W2, "no black trail: a terrain park counts in its place");
            flat.Parks = 0;
            C(Stars(flat) == 2 && Shown(3, flat) == "Black 0/1", W2, "neither a black trail nor a park");
            flat.Bands = 7;
            C(Stars(flat) == 3, W2, "a black trail without a park");
            C(Stars(Facts(150, 500, good: 4)) == 3 && Stars(Facts(150, 500, profit: true, good: 3)) == 3 && Stars(Facts(149, 500, profit: true, good: 4)) == 3 &&
              Stars(Facts(150, 500, profit: true, good: 4)) == 4, W2, "star 4: 150, 500, a year with a profit, four good months");
            C(Stars(Facts(200, 1000, profit: true, good: 4, great: 7)) == 4 && Stars(Facts(200, 999, profit: true, good: 4, great: 8)) == 4 &&
              Stars(Facts(199, 1000, profit: true, good: 4, great: 8)) == 4 && Stars(Facts(200, 1000, profit: true, good: 4, great: 8)) == 5, W2, "star 5: 200, 1,000, eight good months");
            C(Stars(Facts(300, 5000)) == 3, W2, "no year with a profit: the fifth star's guests do not skip the fourth");
            C(Missing(4, Facts(122, 410)) == "Attraction,MonthGuests,GoodMonths,YearProfit", W2, "what is missing goes to the hub by name");
            C(Missing(2, default) == "Attraction,MonthGuests,Trail,Lift" && Missing(3, default) == "Attraction,MonthGuests,Trail,Lift,Lodge,Green,Blue,Black,School,Patrol" &&
              Missing(4, default) == "Attraction,MonthGuests,Trail,Lift,Lodge,Extra,GoodMonths,MountainLodge,YearProfit" &&
              Missing(5, default) == "Attraction,MonthGuests,Trail,Lift,Lodge,Extra,GoodMonths,Hotel", W2, "the list of each star");
            StarFacts all = Facts(300, 5000, profit: true, good: 4, great: 8);
            C(Stars(all) == 5, W2, "everything there: five");
            StarFacts one = all;
            one.Trails = 17;
            C(Stars(one) == 3 && Shown(4, one) == "Trail 17/18", W2, "one trail short of the fourth star");
            one = all;
            one.Lifts = 7;
            C(Stars(one) == 4 && Shown(5, one) == "Lift 7/8", W2, "one lift short of the fifth");
            one = all;
            one.MountainLodges = 0;
            C(Stars(one) == 3 && Shown(4, one) == "MountainLodge 0/1", W2, "every lodge at a road");
            one = all;
            one.Hotels = 0;
            C(Stars(one) == 4 && Shown(5, one) == "Hotel 0/1", W2, "no hotel within its walk");
            one = all;
            one.Patrol = false;
            C(Stars(one) == 2 && Shown(3, one) == "Patrol 0/1", W2, "no ski patrol");
            one = all;
            one.Parks = one.Lit = 0;
            one.Specialties = 1 << (int)Specialty.Experts;
            C(Stars(one) == 4 && Shown(5, one) == "Extra 1/2", W2, "a hill for experts without a park or lights: four stars");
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

            const string W4 = "stars RS-4 a farm of short trails";
            // 300 m by 30 m: 0.9 ha each. Ten green, ten blue and ten black ones side by side below 8 lifts on 120 m of vertical, 5 lodges
            SkiResortScore.Result farm = Farm(30, 9000, 120), mountain = Farm(30, 45000, 800);
            C(farm.RunsCounted == 30 && farm.VarietyBands == 7 && farm.Attraction < R.AttractionGoal[4], W4, "thirty stubs on one slope: attraction " + farm.Attraction + ", the fourth star asks for 150");
            C(mountain.Attraction >= R.AttractionGoal[4], W4, "thirty real trails of 1.5 km: attraction " + mountain.Attraction);
            SkiResortScore.Result spread = Farm(30, 9000, 600);   // the same stubs from the foot to the top of a tall hill
            C(spread.Attraction < R.AttractionGoal[5] && spread.RunsCapacity < R.GuestGoal[5] && mountain.RunsCapacity > R.GuestGoal[5], W4,
              "stubs on a tall hill: attraction " + spread.Attraction + ", room for " + (int)spread.RunsCapacity + " skiers a day, real trails " + (int)mountain.RunsCapacity);
            Console.WriteLine($"STARS  thirty 300 m stubs: attraction {farm.Attraction} on 120 m, {spread.Attraction} on 600 m of vertical, room for {farm.RunsCapacity:F0} skiers a day; " +
                              $"thirty 1.5 km trails on 800 m: {mountain.Attraction}, {mountain.RunsCapacity:F0}");
            StarFacts stubs = Facts(farm.Attraction, 5000, profit: true, good: 4, great: 8);
            stubs.Trails = 30;
            C(Stars(stubs) == 3 && Missing(4, stubs) == "Attraction", W4, "with everything else there the farm has three stars: the count is all it gains");

            const string W5 = "stars RS-5 three mountains";
            StarFacts small = City(86, 218, 7, trails: 7, lifts: 2, lodges: 2, mountain: 1, specialties: 0, parks: 0, hotels: 0, profit: false, good: 0, great: 0);
            C(Stars(small) == 2 && Shown(3, small) == "Attraction 86/100 MonthGuests 218/250 Trail 7/10 Lift 2/3", W5, "small town, two lifts: two stars, three in sight");
            StarFacts middle = City(159, 921, 7, trails: 7, lifts: 5, lodges: 6, mountain: 2, specialties: 0, parks: 0, hotels: 0, profit: true, good: 4, great: 3);
            C(Stars(middle) == 2 && Shown(3, middle) == "Trail 7/10", W5, "middle, 921 guests on seven trails: two stars, three trails from the third");
            middle.Trails = 10;
            C(Stars(middle) == 3 && Shown(4, middle) == "Trail 10/18 Extra 0/1", W5, "... and then the fourth asks for trails and something of its own");
            StarFacts large = City(208, 1133, 6, trails: 17, lifts: 9, lodges: 5, mountain: 2, specialties: 1 << (int)Specialty.Experts | 1 << (int)Specialty.BigMountain, parks: 0, hotels: 0,
                                   profit: true, good: 4, great: 4);
            C(Stars(large) == 2 && Shown(3, large) == "Green 0/1", W5, "large without a green trail: two stars");
            large.Bands = 7;
            large.Trails = 18;
            C(Stars(large) == 4 && Shown(5, large) == "Trail 18/30 GoodMonths 4/8 Hotel 0/1", W5, "... one green trail later four");
            StarFacts many = City(253, 461, 6, trails: 40, lifts: 8, lodges: 10, mountain: 2, specialties: 1 << (int)Specialty.BigMountain, parks: 0, hotels: 0, profit: false, good: 1, great: 0);
            C(Stars(many) == 2 && Shown(3, many) == "Green 0/1", W5, "many runs, none green: two stars");

            const string W6 = "stars RS-6 the stars that count";
            C(R.Holding(5, 200) == 5 && R.Holding(5, 199) == 4 && R.Holding(5, 149) == 3 && R.Holding(4, 60) == 2 && R.Holding(4, 49) == 1 && R.Holding(1, 0) == 1 && R.Holding(2, 300) == 2 && R.Holding(0, 300) == 0,
              W6, "of the saved stars the highest whose attraction stands today");
            C(R.SkierDraw(0) == 1.0 && Math.Abs(R.SkierDraw(1) - 1.02) < 1e-12 && Math.Abs(R.SkierDraw(5) - 1.10) < 1e-12 && R.SkierDraw(9) == R.SkierDraw(5) && R.SkierDraw(-1) == 1.0,
              W6, "each star that counts brings 2 % more skiers, five 10 %");
            bool good = true;
            for (int stars = 1; stars <= R.MaxStars; stars++)
                foreach (uint frame in new[] { 0u, 1u, 512u, 4000000000u })
                    foreach (int sign in new[] { 1, 7, 900000 })
                        good &= R.KeptStars(R.KeptRow(stars, frame, sign)) == stars && R.KeptRow(stars, frame, sign) > 0 && R.SameKept(R.KeptRow(stars, frame, sign), R.KeptRow(1, frame, sign));
            C(good, W6, "a kept row gives back its stars, and the rows of one sign belong together");
            C(!R.SameKept(R.KeptRow(3, 512, 7), R.KeptRow(3, 512, 8)) && !R.SameKept(R.KeptRow(3, 512, 7), R.KeptRow(3, 513, 7)) && R.KeptStars(0) == 0, W6, "another sign or a later day is another mark; no row, no stars");

            const string W7 = "stars RS-7 what counts";
            C(R.TrailCounts(false, 4.2, 300f) && !R.TrailCounts(false, 4.2, 299f) && !R.TrailCounts(true, 4.2, 900f) && !R.TrailCounts(false, 0.0, 900f), W7,
              "300 m with a lift: a trail; a link, a cat track, a flat one or one that no lift serves: none");
            C(R.Extras(new StarFacts { Lit = 2 }) == 0 && R.Extras(new StarFacts { Lit = 3 }) == 1 && R.Extras(new StarFacts { Parks = 4 }) == 1, W7, "three lit trails are night skiing, four parks count once");
            C(R.Extras(new StarFacts { Lit = 9, Specialties = 1 << (int)Specialty.Night }) == 1, W7, "night skiing counts once, by trails and by name");
            C(R.Extras(new StarFacts { Specialties = 1 << (int)Specialty.Night | 1 << (int)Specialty.Families }) == 2, W7, "two specialties are two");
            C(R.Extras(new StarFacts { Parks = 2, Specialties = 1 << (int)Specialty.Parks }) == 1, W7, "the parks count once, by what stands there and by name");

            const string W8 = "stars RS-8 April, everything closed";
            SkiResortScore.Result winter = WhenOpen(1.0, false), april = WhenOpen(0.0, true);
            C(winter.VarietyBands == 7 && winter.RunsCounted == 4 && winter.LiftsCounted == 2 && winter.ActiveLodges == 2 && winter.SchoolActive && winter.Attraction > 0, W8,
              "in winter: three colors, three trails and a cat track, two lifts, two lodges, the school");
            C(april.VarietyBands == winter.VarietyBands && april.RunsCounted == winter.RunsCounted && april.LiftsCounted == winter.LiftsCounted && april.ActiveLodges == winter.ActiveLodges &&
              april.Attraction == winter.Attraction && april.NightRunsCounted == winter.NightRunsCounted && april.VerticalM == winter.VerticalM, W8,
              "no snow, lifts held for the season, no power, lodges and school shut: the same with everything open");
            C((april.BandsWhenOpen & SkiResortScore.VarietyAll) == april.VarietyBands, W8, "with everything open both masks say the same");

            const string W9 = "stars RS-9 good months";
            var unwatched = new List<SkiSeasonMonthRow>();
            StarMonth G(int key, int guests) => new StarMonth { Key = key, Guests = guests, Known = true };
            StarMonthLook L(int guests, int open, int full = 0) => new StarMonthLook { Guests = guests, OpenPct = open, FullPct = full };
            C(R.GoodMonth(4, L(300, 80)) && !R.GoodMonth(4, L(299, 100)) && !R.GoodMonth(4, L(900, 79)) && R.GoodMonth(4, L(300, -1)), W9, "300 guests, lifts open 80 %; a month before the lift hours were watched counts by its guests");
            C(R.GoodMonth(5, L(750, 80, 25)) && !R.GoodMonth(5, L(750, 80, 26)) && !R.GoodMonth(5, L(749, 80)) && R.GoodMonth(4, L(750, 80, 90)), W9, "the fifth star: 750 guests and room for them");
            StarMonthLook look = R.Look(G(24336, 800), new List<SkiSeasonMonthRow> { new SkiSeasonMonthRow { Key = 24335, Day = 9, Full = 9 }, new SkiSeasonMonthRow { Key = 24336, Day = 1000, Snow = 100, Storm = 50, Off = 50, Full = 250, FullBy = SkiDayLimit.Lodges } });
            C(look.Guests == 800 && look.OpenPct == 80 && look.FullPct == 25 && look.FullBy == SkiDayLimit.Lodges && R.Look(G(24336, 800), unwatched).OpenPct == -1, W9, "its own row: 1,000 - 200 = 80 % open, 250 = 25 % full; without a row not watched");
            SkiSeasonMonthRow served = SeasonReportRules.InService(new SkiSeasonMonthRow { Day = 1000, Off = 500, Closed = 500, Full = 400 });
            C(served.Day == 500 && served.Full == 200, W9, "half of the lifts closed by the player: half of the hours, and half of the full ones");
            List<StarMonthLook> newest = R.Newest(new List<StarMonth> { G(1, 5), G(2, 0), G(3, 7), G(4, 9), G(5, 0) }, unwatched, 2);
            C(newest.Count == 2 && newest[0].Key == 3 && newest[1].Key == 4, W9, "the newest two months with guests, oldest first");
            // A season year from July on: keys 24318 = July 2026, December = 24323
            var five = new List<StarMonth> { G(24323, 800), G(24324, 800), G(24325, 800), G(24326, 800), G(24327, 800) };
            C(R.Record(five, unwatched, 7).GreatMonths == 4, W9, "five good months of one season count as four");
            five.AddRange(new[] { G(24335, 100), G(24336, 800), G(24337, 800) });
            C(R.Record(five, unwatched, 7).GreatMonths == 6 && R.Record(five, new List<SkiSeasonMonthRow> { Watched(24336, 1000, 300), Watched(24337, 1000, 200) }, 7).GreatMonths == 5, W9, "the next season adds up; a month with lifts open 70 % does not");

            const string W11 = "stars RS-11 a long game";
            // Every winter month has 800 guests and lifts that stand half of the time. The sign keeps its newest AreaMonths rows, one of them the month that runs.
            foreach (int played in new[] { 36, 37, 60, 239, 240, 241, 300, 1000 })
            {
                var closedMonths = new List<StarMonth>();
                var rows = new List<SkiSeasonMonthRow>();
                for (int k = 24318; k < 24318 + played; k++)
                {
                    int month = k % 12;
                    bool winterMonth = month <= 3 || month == 11;
                    closedMonths.Add(G(k, winterMonth ? 800 : 0));
                    rows.Add(Watched(k, 1000, winterMonth ? 500 : 1000));
                }
                rows.RemoveRange(0, Math.Max(0, rows.Count - (SeasonReportRules.AreaMonths - 1)));
                StarRecord poor = R.Record(closedMonths, rows, 7);
                C(poor.GoodMonths == 0 && poor.GreatMonths == 0, W11, played + " months with bad lift hours: " + poor.GoodMonths + " and " + poor.GreatMonths + " good ones");
            }
            C(SeasonReportRules.AreaMonths == 240 && SeasonReportRules.HubMonths == 36, W11, "a sign keeps twenty years, the hub reads three");
            var older = new List<StarMonth> { G(24323, 800), G(24324, 800), G(24335, 800), G(24336, 800) };
            C(R.Record(older, new List<SkiSeasonMonthRow> { Watched(24335, 1000, 0) }, 7).GreatMonths == 3, W11, "two months from before the watch and a good one count; one without lift hours after it does not");

            const string W12 = "stars RS-12 the next sign";
            StarRecord gone = R.Record(new List<StarMonth> { G(24323, 1200), G(24324, 800), G(24325, 400) }, unwatched, 7), kept = R.Unpack(R.PackGood(gone), R.PackBest(gone));
            C(kept.GoodMonths == 3 && kept.GreatMonths == 2 && kept.GoodInSeason == 3 && kept.GreatInSeason == 2 && kept.Season == gone.Season && kept.BestMonth == 1200 && !kept.YearProfit, W12, "what it had goes into two numbers and comes back");
            StarRecord on = R.Record(new List<StarMonth> { G(24326, 800), G(24327, 800), G(24335, 800) }, unwatched, 7, kept);
            C(on.GoodMonths == 5 && on.GreatMonths == 5 && on.BestMonth == 1200, W12, "one more of the same season (four of it at most), one of the next: five; for the fifth star two more, and one of the next: five");
            C(R.Record(new List<StarMonth>(), unwatched, 7, kept).Equals(kept), W12, "without a month of its own it hands on the same");
            StarRecord rich = R.Unpack(R.PackGood(new StarRecord { GoodMonths = 99, GreatMonths = 99, Season = 2199, GoodInSeason = 4, GreatInSeason = 4 }), R.PackBest(new StarRecord { BestMonth = int.MaxValue, YearProfit = true }));
            C(rich.GoodMonths == 15 && rich.GreatMonths == 15 && rich.Season == 2199 && rich.GoodInSeason == 4 && rich.BestMonth == int.MaxValue >> 1 && rich.YearProfit, W12, "large numbers stop at the goals and above");
            C(R.Unpack(0, 0).Equals(default(StarRecord)) && R.Record(older, unwatched, 7, default).Equals(R.Record(older, unwatched, 7)), W12, "no rows, no records");
            C(R.Record(new List<StarMonth> { G(24400, 5) }, unwatched, 7, R.Unpack(0, 1)).YearProfit, W12, "the year with a profit stays");

            const string W13 = "stars RS-13 what a part does";
            string Use(int star, StarFacts f, StarPart part)
            {
                R.Needs(star, f, s_Needs);
                StarNeed n = R.UseOf(part, s_Needs, f);
                return n.Kind == K.None ? "" : $"{n.Kind} {n.Now}/{n.Goal}";
            }
            string All(int star, StarFacts f) => string.Join(", ", Enumerable.Range(1, (int)R.LastPart).Select(p => ((StarPart)p, use: Use(star, f, (StarPart)p))).Where(x => x.use != "").Select(x => $"{x.Item1}: {x.use}"));
            C(All(1, default) == "Lift: Lift 0/1, Trail: Trail 0/1, Lodge: Lodge 0/1, BusStop: FirstGuest 0/1", W13, "nothing built: " + All(1, default));
            var three = new StarFacts { Lifts = 2, Trails = 10, Lodges = 1, Bands = SkiResortScore.VarietyGreen };
            C(All(3, three) == "Lift: Lift 2/3, Trail: Blue 0/1, Lodge: Lodge 1/2, School: School 0/1, Patrol: Patrol 0/1, Park: Black 0/1, BusStop: MonthGuests 0/250", W13, "the third star: " + All(3, three));
            three.Trails = 9;
            three.Parks = 1;
            C(Use(3, three, StarPart.Trail) == "Trail 9/10" && Use(3, three, StarPart.Park) == "" && Use(3, three, StarPart.Lights) == "", W13, "the number of trails first; a park stands already; the third star asks for no lights");
            var four = new StarFacts { Lifts = 5, Trails = 18, Lodges = 3, Bands = 7 };
            C(All(4, four) == "RoadFreeLodge: MountainLodge 0/1, Park: Extra 0/1, Lights: Lit 0/3, BusStop: MonthGuests 0/500", W13, "the fourth: " + All(4, four));
            four.Lodges = 2;
            four.Lit = 1;
            C(Use(4, four, StarPart.Lodge) == "Lodge 2/3" && Use(4, four, StarPart.RoadFreeLodge) == "MountainLodge 0/1" && Use(4, four, StarPart.Lights) == "Lit 1/3", W13, "a lodge without a road serves two needs; one lit trail is no night skiing");
            four.Record.BestMonth = 100000;
            C(Use(4, four, StarPart.BusStop) == "Extra 0/1", W13, "guests enough: the buses can still make a name");
            four.Specialties = 1 << (int)Specialty.ByBus;
            C(Use(5, four, StarPart.BusStop) == "", W13, "known for its ski bus already");
            four.Specialties = 1 << (int)Specialty.Families;
            C(Use(5, four, StarPart.BusStop) == "Extra 1/2", W13, "room for a second name");
            four.Specialties |= 1 << (int)Specialty.Lunches;
            C(Use(5, four, StarPart.BusStop) == "", W13, "two names are the most");
            var links = default(GoalFacts);
            R.AddTrail(ref links, SkiResortScore.BandGreen, 299f, true, false, false, false);
            R.AddTrail(ref links, SkiResortScore.BandGreen, 300f, true, false, false, false);
            R.AddTrail(ref links, -1, 100f, true, false, false, false);
            C(links.Trails == 1 && links.ShortTrails == 1, W13, "a rated trail of 299 m is left out by its length, one without a rating is not");
            var few = new StarFacts { Lifts = 2, Trails = 9, ShortLifts = 1, ShortTrails = 4 };
            StarNeed U(StarPart p) => new StarNeed { Kind = p == StarPart.Lift ? K.Lift : K.Trail };
            C(R.TooShort(StarPart.Lift, U(StarPart.Lift), few) == 1 && R.TooShort(StarPart.Trail, U(StarPart.Trail), few) == 4 && R.TooShort(StarPart.Trail, new StarNeed { Kind = K.Green }, few) == 0 &&
              R.TooShort(StarPart.Lodge, new StarNeed { Kind = K.Lodge }, few) == 0, W13, "the length says something about the number of lifts and trails only");
            four.Lit = 2;
            four.Specialties = 1 << (int)Specialty.Night;
            C(Use(4, four, StarPart.Lights) == "" && Use(4, four, StarPart.Park) == "", W13, "known for its nights: the extra is there");
            StarFacts full = Facts(200, 1000, profit: true, good: 4, great: 8);
            C(All(5, full) == "" && All(6, full) == "" && All(5, new StarFacts { Lit = 3, Parks = 1, Lifts = 8, Trails = 30, Lodges = 5 }) == "BusStop: MonthGuests 0/1000", W13, "everything is there, no next star, and guests that only a bus brings: " + All(5, new StarFacts { Lit = 3, Parks = 1, Lifts = 8, Trails = 30, Lodges = 5 }));
            s_Needs.Clear();
            C(R.UseOf(StarPart.Lift, s_Needs, default).Kind == K.None, W13, "old runs wait for their conversion: no needs, so nothing to say");

            const string W10 = "stars RS-10 all the money on the first day";
            C(Fastest(24323, 4) == 12 && Fastest(24323, 5) == 16, W10, "built on December 1: the fourth star after 12 months, the fifth after 16");
            C(Fastest(24328, 4) == 12 && Fastest(24328, 5) == 23, W10, "built on May 1: 12 and 23");
            C(Fastest(24324, 5, 0, 11) == 12 && Fastest(24328, 5, 0, 11) == 16 && Fastest(24318, 5, 0, 11) == 16, W10, "snow all year: at most four months of a season year count, so 12 months from January, 16 from May or July");
            C(Fastest(24317, 5, 5, 9, 1) == 16 && Fastest(24317, 4, 5, 9, 1) == 12, W10, "a winter from June on, built on June 1: the season year is the calendar year, 12 and 16 as in the north");
            C(Fastest(24317, 5, 5, 4, 7) == 16, W10, "season dates from June to the next May: one month of the old season year, four of the next, three of the one after it");
            StarFacts built = Facts(300, 5000, profit: true, good: 4, great: 8), next = Facts(60, 120);
            var shared = new List<StarNeed>();
            C(R.Earned(built, shared) == 5 && R.Earned(next, shared) == 2 && R.Earned(built, shared) == 5, W10, "two areas of one city: each by its own facts, whichever is asked first");
            string system = System.IO.File.ReadAllText(System.IO.Path.Combine("mod", "SkiResortMod", "Systems", "ResortStarSystem.cs"));
            C(system.Contains("row.Gate != sign") && system.Contains("view.Sign == sign") && system.Contains("lift.Sign == sign"), W10, "... and the stock takes only the trails and the lifts of its own sign");
        }
    }
}
