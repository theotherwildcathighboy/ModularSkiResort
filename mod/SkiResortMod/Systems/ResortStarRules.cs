// The pure rules of the resort stars: 1 to 5 per ski area, each with the things it needs. A star needs every star below it.
// What an area has opens the door (AttractionGoal, TrailGoal, LiftGoal, LodgeGoal, a school, a patrol, a hotel), the seasons it ran do the rest:
// guests in one month, a year with a profit, good months (GoodMonths). Money builds the first part in a day and buys nothing of the second.
// The counts take what stands, open or closed: a closed season, a night or a closed lift takes nothing away. Tests: RS-*.

using System;
using System.Collections.Generic;

namespace SkiResortMod.Systems
{
    /// <summary>One thing a star needs. The numbers go to the hub (bindings.ts STAR_NEED): append only.</summary>
    internal enum StarNeedKind : byte
    {
        None = 0, Lift = 1, Lodge = 2, Trail = 3, FirstGuest = 4, Attraction = 5, MonthGuests = 6, Grades = 7, YearProfit = 8,
        LiftHours = 9,       // in no star's list: GoodMonths asks for the open lifts month by month
        MountainLodge = 10,  // a lodge that no road reaches
        School = 11, Patrol = 12,
        Extra = 13,          // a terrain park, night skiing, a specialty: Goal of them
        Hotel = 14,          // within its walk to a lodge
        GoodMonths = 15,
    }

    internal struct StarNeed : IEquatable<StarNeed>
    {
        public StarNeedKind Kind;
        public int Now, Goal;        // YearProfit: Now = the result of the months on record, Goal = 0
        public int Months;           // YearProfit, LiftHours: the months it counts so far, up to MonthsNeeded, else 0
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
        public int Bands;                   // SkiResortScore.VarietyBands with everything open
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
        public int WatchMonths;      // the months with lift hours in the best (else the newest) twelve
        public int LiftPct;          // the lifts open in them, percent of their hours, -1 = no month watched
    }

    /// <summary>One closed month, oldest first.</summary>
    internal struct StarMonth
    {
        public int Key;
        public int Guests;
        public int Net;
        public bool Known;           // every cost of it is on record
        public int FullPct;          // of the hours in which guests set out, those without room for them. 0 also for a month nobody watched
    }

    internal static class ResortStarRules
    {
        public const int MaxStars = 5;
        public const int YearMonths = 12;
        public const int LiftOpenPct = 80;
        /// <summary>The lift hours count from this many months on: one good month is no year.</summary>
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
        /// <summary>The fifth star: no room for more guests in at most this part of the hours in which they set out.</summary>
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

        // Stars without a Welcome Sign: when a sign is bulldozed its lifts keep its stars (SkiSetting.StarsKept) under one mark. The first sign without
        // stars of its own that gets one of these lifts takes them, and every row with the mark goes: two new signs never both get them.

        /// <summary>The row a lift keeps: the stars in the lowest three bits, above them the mark of the sign that is gone.</summary>
        public static int KeptRow(int stars, uint frame, int sign) => (int)((frame * 31u + (uint)sign) & 0x0FFFFFFFu) << 3 | Clamp(stars);

        public static int KeptStars(int row) => Clamp(row & 7);

        /// <summary>Two rows of one sign that is gone.</summary>
        public static bool SameKept(int a, int b) => a >> 3 == b >> 3;

        /// <summary>A trail counts when a lift can serve it, it is no cat track and not flat (its value with everything open is above 0), and it has the length.</summary>
        public static bool TrailCounts(bool catTrack, double valueWhenOpen, float lengthM) => !catTrack && valueWhenOpen > 0.0 && lengthM >= CountFromM;

        /// <summary>What the area offers beyond trails, lifts and lodges. Night skiing counts once, by its trails or by its name.</summary>
        public static int Extras(in StarFacts f)
        {
            int n = f.Parks > 0 ? 1 : 0;
            n += f.Lit >= LitGoal || SpecialtyRules.Has(f.Specialties, Specialty.Night) ? 1 : 0;
            for (Specialty s = Specialty.Families; s <= Specialty.BigMountain; s++)
                n += s != Specialty.Night && SpecialtyRules.Has(f.Specialties, s) ? 1 : 0;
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
                Count(into, StarNeedKind.Grades, Bits(f.Bands & SkiResortScore.VarietyAll), 3);
                Count(into, StarNeedKind.School, f.School ? 1 : 0, 1);
                Count(into, StarNeedKind.Patrol, f.Patrol ? 1 : 0, 1);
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
        /// first month of a season year (SkiClimateCalendar.SeasonFirstMonth).</summary>
        // A month without all its costs is no part of a year with a profit: the count starts again after it.
        public static StarRecord Record(List<StarMonth> months, List<SkiSeasonMonthRow> watched, int firstMonth = 1)
        {
            var r = new StarRecord { LiftPct = -1, GoodMonths = GoodMonths(4, months, watched, firstMonth), GreatMonths = GoodMonths(5, months, watched, firstMonth) };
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
            bool full = false;
            for (int end = 0; end < watched.Count; end++)
            {
                long day = 0, shut = 0;
                int n = 0;
                for (int i = end; i >= 0 && watched[i].Key > watched[end].Key - YearMonths; i--)
                {
                    if (watched[i].Day <= 0)
                        continue;
                    n++;
                    day += watched[i].Day;
                    shut += (long)watched[i].Snow + watched[i].Storm + watched[i].Off;
                }
                if (day <= 0)
                    continue;
                int pct = (int)(100L * Math.Max(0L, day - shut) / day);
                bool enough = n >= WatchMonthsNeeded;
                // The best twelve months with enough of them watched; without any, the newest ones
                if (enough ? !full || pct >= r.LiftPct : !full)
                {
                    r.WatchMonths = n;
                    r.LiftPct = pct;
                    full = enough;
                }
            }
            return r;
        }

        /// <summary>The good months for star <paramref name="star"/> (4 or 5), at most GoodMonthsASeason of one season year. They add up over the years and
        /// need no row: a bad month is only no good one. A month whose lift hours nobody watched (from before they were) counts by its guests.</summary>
        public static int GoodMonths(int star, List<StarMonth> months, List<SkiSeasonMonthRow> watched, int firstMonth)
        {
            int sum = 0, season = int.MinValue, inSeason = 0;
            foreach (StarMonth m in months)
            {
                int s = SeasonReportRules.SeasonOfKey(m.Key, firstMonth);
                if (s != season)
                {
                    season = s;
                    inSeason = 0;
                }
                if (inSeason >= GoodMonthsASeason || !GoodMonth(star, m, OpenPct(m.Key, watched)))
                    continue;
                inSeason++;
                sum++;
            }
            return sum;
        }

        /// <summary>One month. <paramref name="openPct"/> = its lifts' hours open in percent, -1 = not watched.</summary>
        public static bool GoodMonth(int star, in StarMonth m, int openPct) =>
            m.Guests >= GoodMonthGuests[star] && (openPct < 0 || openPct >= LiftOpenPct) && (star < 5 || m.FullPct <= FullMaxPct);

        private static int OpenPct(int key, List<SkiSeasonMonthRow> watched)
        {
            foreach (SkiSeasonMonthRow w in watched)
                if (w.Key == key && w.Day > 0)
                    return (int)(100L * Math.Max(0L, w.Day - ((long)w.Snow + w.Storm + w.Off)) / w.Day);
            return -1;
        }

        private static int BestMonth(in StarFacts f) => Math.Max(f.BestMonth, f.Record.BestMonth);

        private static void Count(List<StarNeed> into, StarNeedKind kind, int now, int goal) =>
            into.Add(new StarNeed { Kind = kind, Now = Math.Max(0, now), Goal = goal, Done = now >= goal });

        private static int Bits(int mask) => (mask & 1) + ((mask >> 1) & 1) + ((mask >> 2) & 1);

        private static int Int(long v) => (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, v));
    }
}
