// The pure rules of the season goals: three per ski area and season year, one to build, one about guests, one about running the hill.
//   Next     a new season year sets the three goals and keeps the old ones as last season's. The season comes from the map's climate, never from the
//            player's dates, so a year has one set and one reward. The same season changes nothing: a load in its middle keeps the set.
//   Step     a goal that is reached stays reached. Goals about money and lift hours count when the season year is over (AtTheEnd).
//   Reward   word of mouth: PerGoalPct more skiers in the next season for each, and with all three its first morning brings a crowd.
// A missed goal costs nothing. Saved as SkiSetting rows (GoalSeason, Goals, LastGoals). Tests: ResortBatch SG-*.

using System;
using System.Collections.Generic;

namespace SkiResortMod.Systems
{
    /// <summary>One kind of goal. The numbers are saved and go to the hub (bindings.ts SEASON_GOAL): append only.</summary>
    internal enum SeasonGoalKind : byte
    {
        None = 0,
        Guns = 1,          // trails with snow guns
        Green = 2,         // trails of a color with a lift
        Blue = 3,
        Black = 4,         // black or harder
        School = 5,
        Park = 6,
        Lit = 7,           // lit trails
        Lifts = 8,
        Guests = 9,        // of the season
        MonthGuests = 10,  // of one month of it
        Rides = 11,
        Profit = 12,       // the season's net is above 0
        NoLoss = 13,       // no full ski month makes a loss
        LiftHours = 14,    // percent of the lifts' hours open
        Net = 15,
        Trails = 16,       // that count for a star (ResortStarRules.TrailCounts)
        Lodges = 17,
        MountainLodge = 18,
        Patrol = 19,
        BusGuests = 20,    // of the season, brought by the Ski Bus
        Groomed = 21,      // percent of the trails whose turn it was that were groomed in full, over all nights
        Avalanches = 22,   // at most so many months with a trail shut for avalanches
    }

    internal struct SeasonGoal
    {
        public SeasonGoalKind Kind;
        public int Number;
        public bool Reached;
    }

    /// <summary>What stands in the area.</summary>
    internal struct GoalFacts
    {
        public bool Pump, School;
        public int WithGuns, NoGuns;           // trails with a lift that can carry guns: the groomed ones
        public int Green, Blue, Black;
        public int Parks, Lit, Lifts;
        public int Lodges;                     // SpecialtyRules reads this and VerticalM too
        public double VerticalM;
        public int Trails, MountainLodges, Patrols, Attraction;   // ResortStarRules
        public int ShortTrails, ShortLifts;    // what CountFromM leaves out
        public bool Shed, GroomCounts;         // a grooming shed stands; grooming needs one here now (OperationsRules.InForceFor)
        public int SeasonMonths;               // of the season the goals are for: its months from now on that the area's dates open (MonthsAhead)
        public int BusStops;                   // Ski Bus Stops and Stations where people get on and a bus can run (BusStopsThatRun)
        public int AvalancheTrails;            // trails with an avalanche start zone, 0 on a flat map
        public int BusGuests, BusPct;          // SpecialtyRules.BusMonth
    }

    /// <summary>One season year of an area's record.</summary>
    internal struct GoalSeason
    {
        public int Months;                     // on record, the one in progress too
        public int Guests, BestMonth;
        public int Rides;                      // -1 = not watched from its first guest on
        public int LiftPct, WatchMonths;       // -1 = not watched
        public long Net;
        public bool NetKnown;                  // every month of it has all its costs
        public int GuestMonths;
        /// <summary>The ski months between the first and the last one so far, and those of them with a loss. The season opens and closes in the edge months, and
        /// summer guests are no skiers: a loss there is no fault. The newest ski month becomes a full one when a later one begins.</summary>
        public int FullMonths, LossMonths;
        public int BusGuests;
        public int GroomPct;                   // -1 = no night with a trail to groom on record
        public int AvalancheMonths;            // with a trail shut for avalanches in the lift hours
    }

    /// <summary>The goals of an area as they are saved.</summary>
    internal struct SeasonGoals
    {
        public bool Set;
        public int Season;
        public int CrowdDay;                   // the day of the season's opening crowd (SeasonGoalRules.DayMark), 0 = not yet
        public SeasonGoal Build, Guests, Run;
        public SeasonGoal LastBuild, LastGuests, LastRun;   // of the season before, None = none

        public int LastReached => (LastBuild.Reached ? 1 : 0) + (LastGuests.Reached ? 1 : 0) + (LastRun.Reached ? 1 : 0);
        public int Reached => (Build.Reached ? 1 : 0) + (Guests.Reached ? 1 : 0) + (Run.Reached ? 1 : 0);
    }

    internal static class SeasonGoalRules
    {
        public const int Slots = 3;
        /// <summary>More skiers in the next season for each goal reached, in percent. It does not add up over the seasons.</summary>
        public const int PerGoalPct = 3;
        public const int FirstGuests = 200, MaxLiftPct = 90, LiftPctStep = 5, GunsStep = 3, LitEnough = 4, SeasonMonths = 12;
        /// <summary>One season's goal asks for at most so many more trails, however many the next star misses.</summary>
        public const int TrailsStep = 3;
        public const int NumberMax = (1 << 25) - 1;
        public const int FirstBusGuests = 100;
        /// <summary>The grooming goal: 80 % for a hill without a record, else 10 more than last season, from 50 to 90.</summary>
        public const int FirstGroomPct = 80, GroomStep = 10, LeastGroomPct = 50, MaxGroomPct = 90;

        // ---- Saved rows

        /// <summary>One goal in one number: the kind in bits 0 to 4, reached in bit 5, the number above.</summary>
        public static int Pack(in SeasonGoal g) => (int)g.Kind & 31 | (g.Reached ? 32 : 0) | Clamp(g.Number) << 6;

        public static SeasonGoal Unpack(int row)
        {
            var g = new SeasonGoal { Kind = (SeasonGoalKind)(row & 31), Reached = (row & 32) != 0, Number = row >> 6 & NumberMax };
            return Known(g.Kind) ? g : default;
        }

        /// <summary>The season in one number: the day of the opening crowd in bits 0 to 9, the season year above.</summary>
        public static int PackSeason(int season, int crowdDay) => season << 10 | crowdDay & 1023;
        public static int SeasonOf(int row) => row >> 10;
        public static int CrowdDayOf(int row) => row & 1023;

        /// <summary>A day as the crowd's row keeps it, 1 to 1,023.</summary>
        public static int DayMark(int dayKey) => (dayKey % 1023 + 1023) % 1023 + 1;

        private static bool Known(SeasonGoalKind k) => k > SeasonGoalKind.None && k <= SeasonGoalKind.Avalanches;
        private static int Clamp(long n) => (int)Math.Max(0L, Math.Min(NumberMax, n));

        // ---- The record

        /// <summary>The season that starts at <paramref name="firstKey"/>. <paramref name="months"/> = the area's months on record with the one in
        /// progress, <paramref name="watched"/> = its watched months in service (SeasonReportRules.InService), both oldest first.</summary>
        public static GoalSeason Season(int firstKey, List<StarMonth> months, List<SkiSeasonMonthRow> watched)
        {
            var s = new GoalSeason { Rides = -1, LiftPct = -1, GroomPct = -1, NetKnown = true };
            int firstGuest = int.MaxValue, ski = 0;
            bool newestLoses = false;
            foreach (StarMonth m in months)
            {
                if (m.Key < firstKey || m.Key >= firstKey + SeasonMonths)
                    continue;
                s.Months++;
                s.Guests += m.Guests;
                s.BestMonth = Math.Max(s.BestMonth, m.Guests);
                s.Net += m.Net;
                s.NetKnown &= m.Known;
                if (m.Guests <= 0)
                    continue;
                firstGuest = Math.Min(firstGuest, m.Key);
                s.GuestMonths++;
                if (!SkiMonth(m, watched))
                    continue;
                if (ski++ >= 2)
                {
                    s.FullMonths++;
                    s.LossMonths += newestLoses ? 1 : 0;
                }
                newestLoses = m.Net < 0;
            }
            s.NetKnown &= s.Months > 0;
            long day = 0, shut = 0, rides = 0, bus = 0, due = 0, groomed = 0;
            bool fromFirst = false;
            foreach (SkiSeasonMonthRow w in watched)
            {
                fromFirst |= w.Key <= firstGuest;
                if (w.Key < firstKey || w.Key >= firstKey + SeasonMonths)
                    continue;
                rides += w.Rides;
                bus += w.BusGuests;
                due += w.GroomDue;
                groomed += w.Groomed;
                s.AvalancheMonths += w.Avalanche ? 1 : 0;
                if (w.Day <= 0)
                    continue;
                s.WatchMonths++;
                day += w.Day;
                shut += (long)w.Snow + w.Storm + w.Off;
            }
            if (day > 0)
                s.LiftPct = (int)(100L * Math.Max(0L, day - shut) / day);
            if (s.GuestMonths > 0 && fromFirst)
                s.Rides = Clamp(rides);
            s.BusGuests = Clamp(bus);
            if (due > 0)
                s.GroomPct = (int)(100L * Math.Min(groomed, due) / due);
            return s;
        }

        /// <summary>A month with skiers. Where the ski days are not known (months of older releases), its guests count as skiers. From the first watched month on
        /// it also needs an hour of the ski season with a lift in service (a month without hours and rides has no row).</summary>
        internal static bool SkiMonth(in StarMonth m, List<SkiSeasonMonthRow> watched)
        {
            if (m.SkiDays >= 0)
                return m.SkiDays > 0;
            int key = m.Key, at = watched.FindIndex(w => w.Key == key);
            return m.Guests > 0 && (at >= 0 ? watched[at].Day > 0 : watched.Count == 0 || key < watched[0].Key);
        }

        /// <summary>The months from <paramref name="fromKey"/> to the end of season year <paramref name="season"/> that lie in the area's dates
        /// (<paramref name="openMonth"/> to <paramref name="closeMonth"/>, 0..11, -1 = never).</summary>
        public static int MonthsAhead(int fromKey, int season, int firstMonth, int openMonth, int closeMonth)
        {
            int first = SeasonReportRules.FirstKey(season, firstMonth), n = 0;
            if (openMonth < 0 || closeMonth < 0)
                return 0;
            for (int key = Math.Max(first, fromKey); key < first + SeasonMonths; key++)
                n += (SkiMoneyRules.MonthOfKey(key) - 1 - openMonth + SeasonMonths) % SeasonMonths <= (closeMonth - openMonth + SeasonMonths) % SeasonMonths ? 1 : 0;
            return n;
        }

        // ---- The goals

        /// <summary>The season year of an area's first goals: the one that runs, after its winter the next one, for the summer is there to build. The winter is the climate's (normalized
        /// year, SkiClimateCalendar.WinterWindow); one that lasts to the end of the season year or longer never ends in it.</summary>
        public static int FirstSeason(int monthKey, int firstMonth, float winterStart, float winterEnd)
        {
            int season = SeasonReportRules.SeasonOfKey(monthKey, firstMonth), place = monthKey - SeasonReportRules.FirstKey(season, firstMonth);
            int months = (int)Math.Round((winterEnd - winterStart) * SeasonMonths);
            return place >= SkiMoneyRules.SeasonMonthsBeforeWinter + Math.Max(1, months) ? season + 1 : season;
        }

        /// <summary>The goals at season year <paramref name="season"/>. Unchanged while it is the one they are for, or an older one (a map with other
        /// winters). <paramref name="ended"/> = the record of the season that they were for, <paramref name="last"/> = of the season before this one,
        /// <paramref name="now"/> = of this one, <paramref name="bestMonth"/> = the most guests of any month on record,
        /// <paramref name="star"/> = what the next resort star needs (ResortStarRules.Needs).</summary>
        public static SeasonGoals Next(in SeasonGoals g, int season, in GoalFacts f, in GoalSeason ended, in GoalSeason last, in GoalSeason now, int bestMonth, List<StarNeed> star = null)
        {
            if (g.Set && season <= g.Season)
                return g;
            var next = new SeasonGoals { Set = true, Season = season };
            if (g.Set && season == g.Season + 1)
            {
                next.LastBuild = Settle(g.Build, f, ended, true);
                next.LastGuests = Settle(g.Guests, f, ended, true);
                next.LastRun = Settle(g.Run, f, ended, true);
            }
            next.Build = BuildGoal(f, next.LastBuild.Kind, star);
            next.Guests = GuestGoal(last, now, bestMonth, next.LastGuests.Kind, f.BusStops);
            next.Run = RunGoal(last, next.LastRun.Kind, f, now);
            return next;
        }

        /// <summary>The goals after a look at the area: what is reached now stays reached.</summary>
        public static SeasonGoals Step(SeasonGoals g, in GoalFacts f, in GoalSeason now)
        {
            g.Build = Settle(g.Build, f, now, false);
            g.Guests = Settle(g.Guests, f, now, false);
            g.Run = Settle(g.Run, f, now, false);
            return g;
        }

        private static SeasonGoal Settle(SeasonGoal g, in GoalFacts f, in GoalSeason s, bool over)
        {
            g.Reached |= (over || !AtTheEnd(g.Kind)) && Holds(g, f, s);
            return g;
        }

        /// <summary>A goal that a later month can undo: it counts when the season year is over.</summary>
        public static bool AtTheEnd(SeasonGoalKind k) =>
            (k >= SeasonGoalKind.Profit && k <= SeasonGoalKind.Net) || k == SeasonGoalKind.Groomed || k == SeasonGoalKind.Avalanches;

        /// <summary>It is reached as things stand. For AtTheEnd kinds: so far.</summary>
        public static bool Holds(in SeasonGoal g, in GoalFacts f, in GoalSeason s)
        {
            switch (g.Kind)
            {
                case SeasonGoalKind.None: return false;
                case SeasonGoalKind.Profit: return s.NetKnown && s.Net > 0;
                case SeasonGoalKind.NoLoss: return s.NetKnown && s.FullMonths > 0 && s.LossMonths == 0;
                case SeasonGoalKind.LiftHours: return s.WatchMonths >= ResortStarRules.WatchMonthsNeeded && s.LiftPct >= g.Number;
                case SeasonGoalKind.Net: return s.NetKnown && s.Net >= g.Number;
                case SeasonGoalKind.Groomed: return s.WatchMonths >= ResortStarRules.WatchMonthsNeeded && s.GroomPct >= g.Number;
                case SeasonGoalKind.Avalanches: return s.WatchMonths >= ResortStarRules.WatchMonthsNeeded && s.GuestMonths > 0 && s.AvalancheMonths <= g.Number;
                default: return Now(g.Kind, f, s) >= g.Number;
            }
        }

        /// <summary>The number beside the goal's. -1 = not known. Profit and Net can be below 0.</summary>
        public static long Now(SeasonGoalKind k, in GoalFacts f, in GoalSeason s)
        {
            switch (k)
            {
                case SeasonGoalKind.Guns: return f.WithGuns;
                case SeasonGoalKind.Green: return f.Green;
                case SeasonGoalKind.Blue: return f.Blue;
                case SeasonGoalKind.Black: return f.Black;
                case SeasonGoalKind.School: return f.School ? 1 : 0;
                case SeasonGoalKind.Park: return f.Parks;
                case SeasonGoalKind.Lit: return f.Lit;
                case SeasonGoalKind.Lifts: return f.Lifts;
                case SeasonGoalKind.Trails: return f.Trails;
                case SeasonGoalKind.Lodges: return f.Lodges;
                case SeasonGoalKind.MountainLodge: return f.MountainLodges;
                case SeasonGoalKind.Patrol: return f.Patrols;
                case SeasonGoalKind.Guests: return s.Guests;
                case SeasonGoalKind.MonthGuests: return s.BestMonth;
                case SeasonGoalKind.Rides: return s.GuestMonths > 0 ? s.Rides : 0;
                case SeasonGoalKind.NoLoss: return s.LossMonths;
                case SeasonGoalKind.LiftHours: return s.LiftPct;
                case SeasonGoalKind.BusGuests: return s.BusGuests;
                case SeasonGoalKind.Groomed: return s.GroomPct;
                case SeasonGoalKind.Avalanches: return s.AvalancheMonths;
                default: return s.Net;
            }
        }

        // ---- Which goal comes next. Each slot takes the first line that fits and was not there last season. No dice.

        private static bool Take(ref SeasonGoal into, SeasonGoalKind before, SeasonGoalKind kind, bool fits, long number)
        {
            if (into.Kind != SeasonGoalKind.None || !fits || kind == before)
                return false;
            into = new SeasonGoal { Kind = kind, Number = Clamp(number) };
            return true;
        }

        /// <summary>What the next resort star still misses, else the next thing a hill of this size has.</summary>
        public static SeasonGoal BuildGoal(in GoalFacts f, SeasonGoalKind before, List<StarNeed> star = null)
        {
            var g = default(SeasonGoal);
            bool Misses(StarNeedKind kind) => star != null && star.Exists(n => n.Kind == kind && !n.Done);
            int Goal(StarNeedKind kind) => star.Find(n => n.Kind == kind).Goal;
            Take(ref g, before, SeasonGoalKind.Green, Misses(StarNeedKind.Green), 1);
            Take(ref g, before, SeasonGoalKind.Blue, Misses(StarNeedKind.Blue), 1);
            Take(ref g, before, SeasonGoalKind.Black, Misses(StarNeedKind.Black), 1);
            Take(ref g, before, SeasonGoalKind.Park, Misses(StarNeedKind.Black), 1);   // the other way to it, a season later
            Take(ref g, before, SeasonGoalKind.School, Misses(StarNeedKind.School), 1);
            Take(ref g, before, SeasonGoalKind.Patrol, Misses(StarNeedKind.Patrol), 1);
            if (Misses(StarNeedKind.Trail))
                Take(ref g, before, SeasonGoalKind.Trails, true, Math.Min(f.Trails + TrailsStep, Goal(StarNeedKind.Trail)));
            Take(ref g, before, SeasonGoalKind.Lifts, Misses(StarNeedKind.Lift), f.Lifts + 1);
            Take(ref g, before, SeasonGoalKind.MountainLodge, Misses(StarNeedKind.MountainLodge), 1);
            Take(ref g, before, SeasonGoalKind.Lodges, Misses(StarNeedKind.Lodge), f.Lodges + 1);
            Take(ref g, before, SeasonGoalKind.Park, Misses(StarNeedKind.Extra) && f.Parks == 0, 1);
            Take(ref g, before, SeasonGoalKind.Lit, Misses(StarNeedKind.Extra) && f.Lit < ResortStarRules.LitGoal, ResortStarRules.LitGoal);
            SeasonGoalKind fewest = f.Blue <= f.Black && f.Blue <= f.Green ? SeasonGoalKind.Blue : f.Black <= f.Green ? SeasonGoalKind.Black : SeasonGoalKind.Green;
            long least = Now(fewest, f, default);
            Take(ref g, before, SeasonGoalKind.Guns, f.Pump && f.NoGuns > 0, f.WithGuns + Math.Min(GunsStep, f.NoGuns));
            Take(ref g, before, SeasonGoalKind.Green, f.Green == 0, 1);
            Take(ref g, before, SeasonGoalKind.Blue, f.Blue == 0, 1);
            Take(ref g, before, SeasonGoalKind.Black, f.Black == 0, 1);
            Take(ref g, before, SeasonGoalKind.School, !f.School, 1);
            Take(ref g, before, fewest, least == 1, 2);
            Take(ref g, before, SeasonGoalKind.Park, f.Parks == 0, 1);
            Take(ref g, before, SeasonGoalKind.Lit, f.Lit < LitEnough, f.Lit + 1);
            Take(ref g, before, SeasonGoalKind.Lifts, true, f.Lifts + 1);
            Take(ref g, before, fewest, true, least + 1);
            return g;
        }

        private static readonly SeasonGoalKind[] GuestRing = { SeasonGoalKind.Guests, SeasonGoalKind.BusGuests, SeasonGoalKind.MonthGuests, SeasonGoalKind.Rides };
        private static readonly SeasonGoalKind[] RunRing =
            { SeasonGoalKind.Profit, SeasonGoalKind.LiftHours, SeasonGoalKind.NoLoss, SeasonGoalKind.Groomed, SeasonGoalKind.Net, SeasonGoalKind.Avalanches };   // money every other time

        /// <summary>The lines take turns, so each one that fits comes up. <paramref name="busStops"/> = GoalFacts.BusStops: without one nobody can come by Ski Bus.</summary>
        public static SeasonGoal GuestGoal(in GoalSeason last, in GoalSeason now, int bestMonth, SeasonGoalKind before, int busStops = 0)
        {
            int from = Array.IndexOf(GuestRing, before) + 1;
            for (int i = 0; i < GuestRing.Length; i++)
                switch (GuestRing[(from + i) % GuestRing.Length])
                {
                    case SeasonGoalKind.BusGuests when busStops > 0:
                        return new SeasonGoal { Kind = SeasonGoalKind.BusGuests, Number = Math.Max(FirstBusGuests, Raise(Math.Max(last.BusGuests, now.BusGuests), 1000, 10)) };
                    case SeasonGoalKind.MonthGuests when bestMonth > 0:
                        return new SeasonGoal { Kind = SeasonGoalKind.MonthGuests, Number = Raise(bestMonth, 750, 10) };
                    case SeasonGoalKind.Rides when last.Rides > 0:
                        return new SeasonGoal { Kind = SeasonGoalKind.Rides, Number = Raise(Math.Max(last.Rides, now.Rides), int.MaxValue, 100) };
                    case SeasonGoalKind.Guests:
                        return new SeasonGoal { Kind = SeasonGoalKind.Guests, Number = Math.Max(FirstGuests, Raise(Math.Max(last.Guests, now.Guests), 3000, 50)) };
                }
            return default;
        }

        /// <summary>The lines take turns here too, and money never comes twice in a row while something else fits.</summary>
        public static SeasonGoal RunGoal(in GoalSeason last, SeasonGoalKind before, in GoalFacts f = default, in GoalSeason now = default)
        {
            int from = Array.IndexOf(RunRing, before) + 1;
            for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < RunRing.Length; i++)
                {
                    SeasonGoalKind kind = RunRing[(from + i) % RunRing.Length];
                    if (kind != before && !(pass == 0 && IsMoney(kind) && IsMoney(before)) && RunFits(kind, last, now, f, out long number))
                        return new SeasonGoal { Kind = kind, Number = Clamp(number) };
                }
            // Nothing else fits: the same line again
            SeasonGoalKind same = last.NetKnown && last.Net > 0 ? SeasonGoalKind.Net : SeasonGoalKind.Profit;
            RunFits(same, last, now, f, out long again);
            return new SeasonGoal { Kind = same, Number = Clamp(again) };
        }

        private static bool IsMoney(SeasonGoalKind k) => k == SeasonGoalKind.Profit || k == SeasonGoalKind.NoLoss || k == SeasonGoalKind.Net;

        /// <summary>Never a goal that is out of reach on the day it is set.</summary>
        private static bool RunFits(SeasonGoalKind kind, in GoalSeason last, in GoalSeason now, in GoalFacts f, out long number)
        {
            const int Months = ResortStarRules.WatchMonthsNeeded;   // Holds asks for so many: an area with a shorter season never gets there
            bool profit = last.NetKnown && last.Net > 0;
            number = 0;
            switch (kind)
            {
                case SeasonGoalKind.Profit: return !profit;
                case SeasonGoalKind.NoLoss: return last.LossMonths > 0;
                case SeasonGoalKind.LiftHours:
                    number = Math.Min(MaxLiftPct, last.LiftPct + LiftPctStep);
                    return last.WatchMonths >= Months && last.LiftPct < MaxLiftPct;
                case SeasonGoalKind.Groomed:
                    bool record = last.WatchMonths > 0 && last.GroomPct >= 0;
                    number = record ? Math.Max(LeastGroomPct, Math.Min(MaxGroomPct, last.GroomPct + GroomStep)) : FirstGroomPct;
                    return f.GroomCounts && f.WithGuns + f.NoGuns > 0 && f.SeasonMonths >= Months && (record ? last.WatchMonths >= Months && last.GroomPct < MaxGroomPct : f.Shed);
                case SeasonGoalKind.Net:
                    number = (last.Net / 1000 + 1) * 1000;
                    return profit;
                case SeasonGoalKind.Avalanches:
                    number = last.AvalancheMonths / 2;
                    return f.AvalancheTrails > 0 && f.SeasonMonths >= Months && last.WatchMonths >= Months && last.AvalancheMonths > 0 && now.AvalancheMonths <= number;
                default: return false;
            }
        }

        /// <summary>10 % more, 5 % from <paramref name="large"/> on, up to the next whole <paramref name="step"/>.</summary>
        private static int Raise(int n, int large, int step)
        {
            long more = ((long)n * (n < large ? 110 : 105) + 99) / 100;
            return Clamp((Math.Max(more, n + 1L) + step - 1) / step * step);
        }

        // ---- The reward

        /// <summary>The factor on every ski-day chance of the area this season.</summary>
        public static double WordOfMouth(in SeasonGoals g, int season) =>
            g.Set && g.Season == season ? 1.0 + PerGoalPct * g.LastReached / 100.0 : 1.0;

        /// <summary>The season's first morning brings a crowd: all three goals of the last season are reached and it has not been yet.</summary>
        public static bool CrowdDue(in SeasonGoals g, int season) => g.Set && g.Season == season && g.CrowdDay == 0 && g.LastReached == Slots;

        public static bool CrowdOn(in SeasonGoals g, int season, int dayKey) => g.Set && g.Season == season && g.CrowdDay == DayMark(dayKey);
    }
}
