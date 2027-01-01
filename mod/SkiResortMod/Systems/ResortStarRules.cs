// The pure rules of the resort stars: 1 to 5 per ski area, each with the things it needs. A star needs every star below it.
// What an area has opens the door (AttractionGoal, TrailGoal, LiftGoal, LodgeGoal, a school, a patrol, a hotel), the seasons it ran do the rest:
// guests in one month, a year with a profit, good months (GoodMonths). Money builds the first part in a day and buys nothing of the second.
// The counts take what stands, open or closed: a closed season, a night or a closed lift takes nothing away. Tests: RS-*.

using System;
using System.Collections.Generic;

namespace SkiResortMod.Systems
{
    /// <summary>What a player can build for a star. The numbers go to the hub (bindings.ts STAR_PART): append only.</summary>
    internal enum StarPart : byte
    {
        None = 0,
        Lift = 1,
        Trail = 2,
        Lodge = 3,
        RoadFreeLodge = 4,   // a lodge that can stand without a road
        School = 5,
        Patrol = 6,
        Park = 7,
        Lights = 8,          // on one more trail
        BusStop = 9,         // sent, not shown yet: the area can become known for its Ski Bus (Specialty.ByBus)
    }

    /// <summary>One thing a star needs. The numbers go to the hub (bindings.ts STAR_NEED): append only.</summary>
    internal enum StarNeedKind : byte
    {
        None = 0,
        Lift = 1,
        Lodge = 2,
        Trail = 3,
        FirstGuest = 4,
        Attraction = 5,
        MonthGuests = 6,
        YearProfit = 8,
        MountainLodge = 10,  // a lodge that no road reaches
        School = 11,
        Patrol = 12,
        Extra = 13,          // a terrain park, night skiing, a specialty: Goal of them
        Hotel = 14,          // within its walk to a lodge
        GoodMonths = 15,
        Green = 16,          // a trail of the color, one row each: the hub names the one that is missing
        Blue = 17,
        Black = 18,          // black or harder, or a terrain park: a flat map has no ground for a black trail
        Lit = 19,            // no need of a star: what is missing for the night skiing of Extra (UseOf)
    }

    internal struct StarNeed : IEquatable<StarNeed>
    {
        public StarNeedKind Kind;
        public int Now, Goal;        // YearProfit: Now = the result of the months on record, Goal = 0
        public int Months;           // YearProfit: the months it counts so far, up to MonthsNeeded, else 0
        public int MonthsNeeded;
        public bool Done;

        public bool Equals(StarNeed o) =>
            Kind == o.Kind && Now == o.Now && Goal == o.Goal && Months == o.Months && MonthsNeeded == o.MonthsNeeded && Done == o.Done;
    }

    /// <summary>What an area has: the now, and the best its records show.</summary>
    internal struct StarFacts
    {
        public int Lifts, Lodges, Trails;   // finished lifts, lodges with the merged ones, trails (ResortStarRules.TrailCounts)
        public int MountainLodges, Hotels;
        public bool School, Patrol;
        public int Parks, Lit;              // trails with a terrain park, with lights
        public int Specialties;             // SpecialtyRules.Of
        public int Attraction;              // with everything open
        public int ShortTrails, ShortLifts; // shorter than CountFromM
        public int Bands;                   // SkiResortScore.VarietyGreen, VarietyBlue and VarietyBlack: the colors of its trails
        public int BestMonth;               // guests, the month in progress too
        public StarRecord Record;
    }

    /// <summary>The closed months of an area, worked out once per change.</summary>
    internal struct StarRecord
    {
        public int BestMonth;        // guests
        public int YearMonths;       // the newest months in a row on record, at most 12
        public long YearNet;         // their result
        public bool YearProfit;      // twelve months in a row with a profit in total, at any time
        public int GoodMonths, GreatMonths;   // the good months of the fourth and of the fifth star, from every season on record
        public int Season, GoodInSeason, GreatInSeason;   // of these, those of the newest season year on record (GoodMonthsASeason)
    }

    /// <summary>One closed month, oldest first.</summary>
    internal struct StarMonth
    {
        public int Key;
        public int Guests;
        public int Net;
        public bool Known;           // every cost of it is on record
        public int SkiDays;          // -1 = not known
    }

    /// <summary>What a good month looks at.</summary>
    internal struct StarMonthLook
    {
        public int Key;
        public int Guests;
        public int OpenPct;          // the lifts' hours open, percent of those the player did not close, -1 = from before anybody watched them
        public int FullPct;          // the part of the daylight hours without room for one more guest, 0 also for a month nobody watched
        public SkiDayLimit FullBy;   // what set the room then, None = not known
    }

    internal static class ResortStarRules
    {
        public const int MaxStars = 5;
        public const int YearMonths = 12;
        public const int LiftOpenPct = 80;
        /// <summary>A season's lift hours count from this many months on: one good month is no season.</summary>
        public const int WatchMonthsNeeded = 3;

        /// <summary>Per star (1..5): the attraction with everything open, and the guests of the best month.</summary>
        public static readonly int[] AttractionGoal = { 0, 0, 50, 100, 150, 200 };
        public static readonly int[] GuestGoal = { 0, 1, 100, 250, 500, 1000 };

        /// <summary>Per star (1..5): what stands in the area.</summary>
        public static readonly int[] TrailGoal = { 0, 1, 5, 10, 18, 30 };
        public static readonly int[] LiftGoal = { 0, 1, 2, 3, 5, 8 };
        public static readonly int[] LodgeGoal = { 0, 1, 1, 2, 3, 5 };
        /// <summary>Of a terrain park, night skiing and the specialties, so many. Which ones is the player's choice: a famous hill can do without a park.</summary>
        public static readonly int[] ExtraGoal = { 0, 0, 0, 0, 1, 2 };

        /// <summary>A shorter trail or lift is a link, no trail of its own. It also keeps a trail cut into short pieces from counting as many.</summary>
        public const float CountFromM = 300f;
        /// <summary>One lit trail is a trial, three are night skiing.</summary>
        public const int LitGoal = SpecialtyRules.NightLit;

        /// <summary>Per star (4, 5): a good month has so many guests, its lifts open in LiftOpenPct of their hours and, for the fifth, room for its guests.</summary>
        public static readonly int[] GoodMonthGuests = { 0, 0, 0, 0, 300, 750 };
        public static readonly int[] GoodMonthGoal = { 0, 0, 0, 0, 4, 8 };
        /// <summary>The fifth star: no room for one more guest in at most this part of the lift hours in daylight. After it the lit trails are full of the day's guests.</summary>
        public const int FullMaxPct = 25;
        /// <summary>One season year gives at most so many good months: the fifth star takes two winters on every map and with any season dates.</summary>
        public const int GoodMonthsASeason = 4;

        public static int Clamp(int stars) => stars < 0 ? 0 : stars > MaxStars ? MaxStars : stars;

        /// <summary>Of <paramref name="saved"/> stars those that <paramref name="attraction"/> (with everything open) reaches today: a resort torn down
        /// keeps its stars as a record and gets nothing for them.</summary>
        public static int Holding(int saved, int attraction)
        {
            int stars = Clamp(saved);
            while (stars > 0 && attraction < AttractionGoal[stars])
                stars--;
            return stars;
        }

        /// <summary>Each star that counts brings so many more skiers, %. It stands beside the tourism bonus (TourismBonusRules.PerStarPct).</summary>
        public const double SkiersPerStarPct = 2.0;

        /// <summary>The factor on every ski-day chance of the area for its stars (<paramref name="holding"/>: Holding). 1 = no star.</summary>
        public static double SkierDraw(int holding) => 1.0 + SkiersPerStarPct * Clamp(holding) / 100.0;

        // Stars without a Welcome Sign: when a sign is bulldozed its lifts keep its stars (SkiSetting.StarsKept) under one mark. The first sign without
        // stars of its own that gets one of these lifts takes them, and every row with the mark goes: two new signs never both get them.

        /// <summary>The row a lift keeps: the stars in the lowest three bits, above them the mark of the sign that is gone.</summary>
        public static int KeptRow(int stars, uint frame, int sign) => (int)((frame * 31u + (uint)sign) & 0x0FFFFFFFu) << 3 | Clamp(stars);

        public static int KeptStars(int row) => Clamp(row & 7);

        /// <summary>Two rows of one sign that is gone.</summary>
        public static bool SameKept(int a, int b) => a >> 3 == b >> 3;

        // The records go with the stars (SkiSetting.StarsGood, StarsBest): the new sign's months count on from them, in the same season year too.

        /// <summary>Good months 4 bits each (the goals are 4 and 8), those of the newest season year 3 bits each, above them that year.</summary>
        public static int PackGood(in StarRecord r) =>
            Math.Min(15, r.GoodMonths) | Math.Min(15, r.GreatMonths) << 4 | Math.Min(7, r.GoodInSeason) << 8 | Math.Min(7, r.GreatInSeason) << 11 | Math.Max(0, Math.Min(4095, r.Season)) << 14;

        /// <summary>The best month with the year in profit below it.</summary>
        public static int PackBest(in StarRecord r) => Math.Max(0, Math.Min(int.MaxValue >> 1, r.BestMonth)) << 1 | (r.YearProfit ? 1 : 0);

        public static StarRecord Unpack(int good, int best) => new StarRecord
        {
            GoodMonths = good & 15, GreatMonths = good >> 4 & 15, GoodInSeason = good >> 8 & 7, GreatInSeason = good >> 11 & 7, Season = good >> 14 & 4095,
            BestMonth = Math.Max(0, best >> 1), YearProfit = (best & 1) != 0,
        };

        /// <summary>A trail counts when a lift can serve it, it is no cat track and not flat (its value with everything open is above 0), and it has the length.</summary>
        public static bool TrailCounts(bool catTrack, double valueWhenOpen, float lengthM) => !catTrack && valueWhenOpen > 0.0 && lengthM >= CountFromM;

        /// <summary>One trail that a lift can serve, no cat track, into what stands in the area. It has no open state to look at, on purpose.
        /// <paramref name="band"/>: the catalog's, below 0 = not rated.</summary>
        public static void AddTrail(ref GoalFacts f, int band, float lengthM, bool groomed, bool guns, bool lights, bool park)
        {
            int color = band < 0 ? 0 : SkiResortScore.VarietyBitOf((byte)band);
            f.Green += color == SkiResortScore.VarietyGreen ? 1 : 0;
            f.Blue += color == SkiResortScore.VarietyBlue ? 1 : 0;
            f.Black += color == SkiResortScore.VarietyBlack ? 1 : 0;
            bool counts = TrailCounts(false, color != 0 ? 1.0 : 0.0, lengthM);
            f.Trails += counts ? 1 : 0;
            f.ShortTrails += color != 0 && !counts ? 1 : 0;
            if (!groomed)
                return;
            f.WithGuns += guns ? 1 : 0;
            f.NoGuns += guns ? 0 : 1;
            f.Lit += lights ? 1 : 0;
            f.Parks += park ? 1 : 0;
        }

        /// <summary>What the area offers beyond trails, lifts and lodges. Night skiing and the parks count once, by what stands there or by the name.</summary>
        public static int Extras(in StarFacts f)
        {
            int n = f.Parks > 0 ? 1 : 0;
            n += f.Lit >= LitGoal || SpecialtyRules.Has(f.Specialties, Specialty.Night) ? 1 : 0;
            for (Specialty s = Specialty.Families; s <= SpecialtyRules.Last; s++)
                n += s != Specialty.Night && s != Specialty.Parks && SpecialtyRules.Has(f.Specialties, s) ? 1 : 0;
            return n;
        }

        /// <summary>What star <paramref name="star"/> (1..5) needs, in the order the hub shows it.</summary>
        public static void Needs(int star, in StarFacts f, List<StarNeed> into)
        {
            into.Clear();
            if (star < 1 || star > MaxStars)
                return;
            if (star == 1)
            {
                Count(into, StarNeedKind.Lift, f.Lifts, 1);
                Count(into, StarNeedKind.Lodge, f.Lodges, 1);
                Count(into, StarNeedKind.Trail, f.Trails, 1);
                Count(into, StarNeedKind.FirstGuest, BestMonth(f), 1);
                return;
            }
            Count(into, StarNeedKind.Attraction, f.Attraction, AttractionGoal[star]);
            Count(into, StarNeedKind.MonthGuests, BestMonth(f), GuestGoal[star]);
            Count(into, StarNeedKind.Trail, f.Trails, TrailGoal[star]);
            Count(into, StarNeedKind.Lift, f.Lifts, LiftGoal[star]);
            if (LodgeGoal[star] > LodgeGoal[star - 1])
                Count(into, StarNeedKind.Lodge, f.Lodges, LodgeGoal[star]);
            if (star == 3)
            {
                Has(into, StarNeedKind.Green, (f.Bands & SkiResortScore.VarietyGreen) != 0);
                Has(into, StarNeedKind.Blue, (f.Bands & SkiResortScore.VarietyBlue) != 0);
                Has(into, StarNeedKind.Black, (f.Bands & SkiResortScore.VarietyBlack) != 0 || f.Parks > 0);
                Has(into, StarNeedKind.School, f.School);
                Has(into, StarNeedKind.Patrol, f.Patrol);
            }
            if (star < 4)
                return;
            Count(into, StarNeedKind.Extra, Extras(f), ExtraGoal[star]);
            Count(into, StarNeedKind.GoodMonths, star == 4 ? f.Record.GoodMonths : f.Record.GreatMonths, GoodMonthGoal[star]);
            if (star == 4)
            {
                Count(into, StarNeedKind.MountainLodge, f.MountainLodges, 1);
                into.Add(new StarNeed
                {
                    Kind = StarNeedKind.YearProfit, Now = Int(f.Record.YearNet), Months = f.Record.YearMonths, MonthsNeeded = YearMonths, Done = f.Record.YearProfit,
                });
            }
            else
                Count(into, StarNeedKind.Hotel, f.Hotels, 1);
        }

        public const StarPart LastPart = StarPart.BusStop;

        /// <summary>The open need of the next star (<paramref name="needs"/>) that one more <paramref name="part"/> brings nearer. Kind None = it helps no need now:
        /// the need is met, the star does not ask for it, or there is no next star. A lodge that can stand without a road serves two needs: ask for both parts.
        /// One lit trail is no extra yet, so the lights count toward LitGoal.</summary>
        public static StarNeed UseOf(StarPart part, List<StarNeed> needs, in StarFacts f)
        {
            switch (part)
            {
                case StarPart.Lift: return Open(needs, StarNeedKind.Lift);
                case StarPart.Trail: return Open(needs, StarNeedKind.Trail, StarNeedKind.Green, StarNeedKind.Blue, StarNeedKind.Black);
                case StarPart.Lodge: return Open(needs, StarNeedKind.Lodge);
                case StarPart.RoadFreeLodge: return Open(needs, StarNeedKind.MountainLodge);
                case StarPart.School: return Open(needs, StarNeedKind.School);
                case StarPart.Patrol: return Open(needs, StarNeedKind.Patrol);
                case StarPart.Park: return f.Parks > 0 ? default : Open(needs, StarNeedKind.Black, StarNeedKind.Extra);
                case StarPart.Lights:
                    return f.Lit >= LitGoal || SpecialtyRules.Has(f.Specialties, Specialty.Night) || Open(needs, StarNeedKind.Extra).Kind == StarNeedKind.None
                        ? default : new StarNeed { Kind = StarNeedKind.Lit, Now = f.Lit, Goal = LitGoal };
                case StarPart.BusStop:
                    StarNeed guests = Open(needs, StarNeedKind.FirstGuest, StarNeedKind.MonthGuests);
                    return guests.Kind != StarNeedKind.None ? guests : SpecialtyRules.Room(f.Specialties, Specialty.ByBus) ? Open(needs, StarNeedKind.Extra) : default;
                default: return default;
            }
        }

        /// <summary>The lifts or trails of the area that are too short to count for <paramref name="use"/> (UseOf).</summary>
        public static int TooShort(StarPart part, in StarNeed use, in StarFacts f) =>
            part == StarPart.Lift && use.Kind == StarNeedKind.Lift ? f.ShortLifts : part == StarPart.Trail && use.Kind == StarNeedKind.Trail ? f.ShortTrails : 0;

        /// <summary>The first of these kinds that is not met.</summary>
        private static StarNeed Open(List<StarNeed> needs, params StarNeedKind[] kinds)
        {
            foreach (StarNeedKind kind in kinds)
                foreach (StarNeed n in needs)
                    if (n.Kind == kind && !n.Done)
                        return n;
            return default;
        }

        /// <summary>The stars the facts are worth, 0..5.</summary>
        public static int Earned(in StarFacts f, List<StarNeed> scratch)
        {
            int stars = 0;
            while (stars < MaxStars)
            {
                Needs(stars + 1, f, scratch);
                foreach (StarNeed n in scratch)
                    if (!n.Done)
                        return stars;
                stars++;
            }
            return stars;
        }

        /// <summary>The records of an area. <paramref name="months"/> = its closed months without gaps in the list (a missing key is a gap),
        /// <paramref name="watched"/> = its watched months in service (SeasonReportRules.InService), both oldest first. <paramref name="firstMonth"/> = the
        /// first month of a season year (SkiClimateCalendar.SeasonFirstMonth). <paramref name="before"/> = the records of a Welcome Sign that is gone
        /// (Unpack).</summary>
        // A month without all its costs is no part of a year with a profit: the count starts again after it.
        public static StarRecord Record(List<StarMonth> months, List<SkiSeasonMonthRow> watched, int firstMonth = 1, in StarRecord before = default)
        {
            StarRecord r = before;
            CountGood(4, months, watched, firstMonth, ref r.Season, ref r.GoodInSeason, ref r.GoodMonths);
            r.Season = before.Season;
            CountGood(5, months, watched, firstMonth, ref r.Season, ref r.GreatInSeason, ref r.GreatMonths);
            for (int end = 0; end < months.Count; end++)
            {
                r.BestMonth = Math.Max(r.BestMonth, months[end].Guests);
                int n = 0;
                long net = 0;
                while (n < YearMonths && n <= end && months[end - n].Known && months[end - n].Key == months[end].Key - n)
                    net += months[end - n++].Net;
                r.YearProfit |= n == YearMonths && net > 0;
                r.YearMonths = n;    // the last pass leaves the newest months
                r.YearNet = net;
            }
            return r;
        }

        /// <summary>The good months for star <paramref name="star"/> (4 or 5), at most GoodMonthsASeason of one season year. They add up over the years and
        /// need no row: a bad month is only no good one. A month from before anybody watched the lift hours counts by its guests.</summary>
        private static void CountGood(int star, List<StarMonth> months, List<SkiSeasonMonthRow> watched, int firstMonth, ref int season, ref int inSeason, ref int sum)
        {
            foreach (StarMonth m in months)
            {
                int s = SeasonReportRules.SeasonOfKey(m.Key, firstMonth);
                if (s != season)
                {
                    season = s;
                    inSeason = 0;
                }
                if (inSeason >= GoodMonthsASeason || !GoodMonth(star, Look(m, watched)))
                    continue;
                inSeason++;
                sum++;
            }
        }

        public static bool GoodMonth(int star, in StarMonthLook m) =>
            m.Guests >= GoodMonthGuests[star] && (m.OpenPct < 0 || m.OpenPct >= LiftOpenPct) && (star < 5 || m.FullPct <= FullMaxPct);

        /// <summary>A month's numbers. Only a month from before the first row was never watched. A later one without lift hours had none open, and one that fell
        /// out of a full record (<paramref name="watched"/> is without the month that runs) is not known any more: neither of them is a good month.</summary>
        public static StarMonthLook Look(in StarMonth m, List<SkiSeasonMonthRow> watched)
        {
            bool before = watched.Count == 0 || (m.Key < watched[0].Key && watched.Count < SeasonReportRules.AreaMonths - 1);
            var look = new StarMonthLook { Key = m.Key, Guests = m.Guests, OpenPct = before ? -1 : 0 };
            for (int i = watched.Count - 1; i >= 0 && watched[i].Key >= m.Key; i--)
            {
                SkiSeasonMonthRow w = watched[i];
                if (w.Key != m.Key || w.Day <= 0)
                    continue;
                look.OpenPct = (int)(100L * Math.Max(0L, w.Day - ((long)w.Snow + w.Storm + w.Off)) / w.Day);
                look.FullPct = (int)(100L * Math.Min(w.Full, w.Day) / w.Day);
                look.FullBy = w.FullBy;
            }
            return look;
        }

        /// <summary>The newest <paramref name="count"/> months with guests, oldest first.</summary>
        public static List<StarMonthLook> Newest(List<StarMonth> months, List<SkiSeasonMonthRow> watched, int count)
        {
            var into = new List<StarMonthLook>(count);
            for (int i = months.Count - 1; i >= 0 && into.Count < count; i--)
                if (months[i].Guests > 0)
                    into.Insert(0, Look(months[i], watched));
            return into;
        }

        private static int BestMonth(in StarFacts f) => Math.Max(f.BestMonth, f.Record.BestMonth);

        private static void Count(List<StarNeed> into, StarNeedKind kind, int now, int goal) =>
            into.Add(new StarNeed { Kind = kind, Now = Math.Max(0, now), Goal = goal, Done = now >= goal });

        private static void Has(List<StarNeed> into, StarNeedKind kind, bool there) => Count(into, kind, there ? 1 : 0, 1);

        private static int Int(long v) => (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, v));
    }
}
