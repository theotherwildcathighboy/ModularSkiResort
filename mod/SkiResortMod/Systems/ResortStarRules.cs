// The pure rules of the resort stars: 1 to 5 per ski area, each with the things it needs. A star needs every star below it.
//   1  a lift, a lodge, a trail and the first guest
//   2  attraction 50 with everything open,  100 guests in one month
//   3  attraction 100,                      250 guests, green, blue and black trails
//   4  attraction 150,                      500 guests, a profit over twelve months in a row
//   5  attraction 200,                    1,000 guests, lifts open in 80 % of their hours over twelve months
// The attraction is the one with everything open, the rest the best months on record: a closed season counts against no area. Tests: RS-*.

using System;
using System.Collections.Generic;

namespace SkiResortMod.Systems
{
    /// <summary>One thing a star needs. The numbers go to the hub (bindings.ts STAR_NEED): append only.</summary>
    internal enum StarNeedKind : byte
    {
        None = 0, Lift = 1, Lodge = 2, Trail = 3, FirstGuest = 4, Attraction = 5, MonthGuests = 6, Grades = 7, YearProfit = 8, LiftHours = 9,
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
        public int Lifts, Lodges, Trails;   // finished lifts, lodges, trails that count, with everything open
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
            if (star == 3)
                Count(into, StarNeedKind.Grades, Bits(f.Bands & SkiResortScore.VarietyAll), 3);
            else if (star == 4)
                into.Add(new StarNeed
                {
                    Kind = StarNeedKind.YearProfit, Now = Int(f.Record.YearNet), Months = f.Record.YearMonths, MonthsNeeded = YearMonths, Done = f.Record.YearProfit,
                });
            else if (star == 5)
                into.Add(new StarNeed
                {
                    Kind = StarNeedKind.LiftHours, Now = Math.Max(0, f.Record.LiftPct), Goal = LiftOpenPct, Months = Math.Min(f.Record.WatchMonths, WatchMonthsNeeded),
                    MonthsNeeded = WatchMonthsNeeded, Done = f.Record.WatchMonths >= WatchMonthsNeeded && f.Record.LiftPct >= LiftOpenPct,
                });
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
        /// <paramref name="watched"/> = its watched months in service (SeasonReportRules.InService), both oldest first.</summary>
        // A month without all its costs is no part of a year with a profit: the count starts again after it.
        public static StarRecord Record(List<StarMonth> months, List<SkiSeasonMonthRow> watched)
        {
            var r = new StarRecord { LiftPct = -1 };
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

        private static int BestMonth(in StarFacts f) => Math.Max(f.BestMonth, f.Record.BestMonth);

        private static void Count(List<StarNeed> into, StarNeedKind kind, int now, int goal) =>
            into.Add(new StarNeed { Kind = kind, Now = Math.Max(0, now), Goal = goal, Done = now >= goal });

        private static int Bits(int mask) => (mask & 1) + ((mask >> 1) & 1) + ((mask >> 2) & 1);

        private static int Int(long v) => (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, v));
    }
}
