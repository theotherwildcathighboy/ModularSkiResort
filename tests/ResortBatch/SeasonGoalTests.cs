// Tests for SeasonGoalRules.cs (season goals). Oracles are literal hand values.
//   SG-1 saved rows, SG-2 the record of a season, SG-3 the goal to build, SG-4 guests, SG-5 running the hill
//   SG-6 one set and one reward per season year: a load in the middle, other season dates, a skipped year
//   SG-7 what is reached stays, money and lift hours count at the end
//   SG-8 the reward: 3 % a goal, never added up, one crowd
//   SG-9 twenty years of a small, a middle and a large hill
//   SG-10 the full ski months: summer guests, a pass sale, the edges of a season, months without ski days on record
//   SG-11 the Ski Bus, the groomed trails and the avalanches: the record, when each is asked for, that it can be reached, and the turns

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;
using K = SkiResortMod.Systems.SeasonGoalKind;
using R = SkiResortMod.Systems.SeasonGoalRules;

namespace ResortBatch
{
    public static class SeasonGoalTests
    {
        private static Func<bool, string, string, bool> s_Check;
        private static void C(bool ok, string where, string msg) => s_Check(ok, "goals " + where, msg);

        private const int First = 2027 * 12 + 6;   // July 2027
        private static readonly GoalFacts Full = new GoalFacts { Pump = true, School = true, WithGuns = 9, Green = 4, Blue = 3, Black = 5, Parks = 1, Lit = 4, Lifts = 6 };

        private static StarMonth Month(int key, int guests, int net, bool known = true) => Ski(key, guests, guests, net, known);
        private static StarMonth Ski(int key, int guests, int skiDays, int net, bool known = true) => new StarMonth { Key = key, Guests = guests, SkiDays = skiDays, Net = net, Known = known };
        private static SkiSeasonMonthRow Watch(int key, int day, int shut, int rides) => new SkiSeasonMonthRow { Key = key, Day = day, Snow = shut, Rides = rides };
        private static bool Is(in SeasonGoal g, K kind, int number) => g.Kind == kind && g.Number == number && !g.Reached;

        /// <summary>What a save keeps of it.</summary>
        private static SeasonGoals Reload(in SeasonGoals g)
        {
            int season = R.PackSeason(g.Season, g.CrowdDay);
            return new SeasonGoals
            {
                Set = true, Season = R.SeasonOf(season), CrowdDay = R.CrowdDayOf(season),
                Build = R.Unpack(R.Pack(g.Build)), Guests = R.Unpack(R.Pack(g.Guests)), Run = R.Unpack(R.Pack(g.Run)),
                LastBuild = R.Unpack(R.Pack(g.LastBuild)), LastGuests = R.Unpack(R.Pack(g.LastGuests)), LastRun = R.Unpack(R.Pack(g.LastRun)),
            };
        }

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            Rows();
            Record();
            Build();
            Guests();
            Hill();
            OneSet();
            Reached();
            Reward();
            Years();
            FullMonths();
            BusGroomSlides();
            string system = System.IO.File.ReadAllText(System.IO.Path.Combine("mod", "SkiResortMod", "Systems", "SeasonGoalSystem.cs"));
            C(system.Contains("SkiClimateCalendar.SeasonFirstMonth(") && !system.Contains("SkiSeasonSystem") && !system.Contains("SeasonWindow"), "SG-6", "the season year is the climate's, not the player's dates");
            C(system.Split("DatesOf(").Length == 2 && system.Contains("MonthsAhead(m_Counter.Ledger.MonthKey, season, firstMonth, open, close)"), "SG-6", "the player's dates are read once, for the months ahead of a goal that is chosen");
        }

        private static void Rows()
        {
            foreach (K kind in new[] { K.Guns, K.Guests, K.Net, K.Patrol, K.BusGuests, K.Groomed, K.Avalanches })
                foreach (int number in new[] { 0, 1, 6650, R.NumberMax })
                    foreach (bool reached in new[] { false, true })
                    {
                        int row = R.Pack(new SeasonGoal { Kind = kind, Number = number, Reached = reached });
                        SeasonGoal back = R.Unpack(row);
                        C(row > 0 && back.Kind == kind && back.Number == number && back.Reached == reached, "SG-1", $"{kind} {number} {reached} did not come back");
                    }
            C(R.Unpack(0).Kind == K.None && R.Unpack(31).Kind == K.None && R.Unpack(R.Pack(new SeasonGoal { Kind = K.Net, Number = int.MaxValue })).Number == R.NumberMax, "SG-1", "no row, a kind of a later build, a number too large");
            C(R.SeasonOf(R.PackSeason(2027, 1023)) == 2027 && R.CrowdDayOf(R.PackSeason(2027, 1023)) == 1023 && R.CrowdDayOf(R.PackSeason(2027, 0)) == 0, "SG-1", "the season row");
            C(R.DayMark(0) == 1 && R.DayMark(1022) == 1023 && R.DayMark(1023) == 1 && R.DayMark(-1) == 1023, "SG-1", "a day is never 0");
        }

        private static void Record()
        {
            var months = new List<StarMonth> { Month(First - 1, 900, 5000), Month(First + 1, 0, 40000), Month(First + 5, 100, -2000), Month(First + 6, 300, 9000), Month(First + 12, 700, 1) };
            var watch = new List<SkiSeasonMonthRow> { Watch(First + 5, 1000, 500, 250), Watch(First + 6, 1000, 100, 700), Watch(First + 7, 0, 0, 0), Watch(First + 12, 1000, 0, 9000) };
            GoalSeason s = R.Season(First, months, watch);
            C(s.Months == 3 && s.Guests == 400 && s.BestMonth == 300 && s.Net == 47000 && s.NetKnown && s.GuestMonths == 2 && s.FullMonths == 0 && s.LossMonths == 0, "SG-2", "guests 100 + 300, net 40,000 - 2,000 + 9,000, two ski months are both edges");
            C(s.Rides == 950 && s.WatchMonths == 2 && s.LiftPct == 70, "SG-2", "rides 250 + 700; (2,000 - 600) / 2,000 = 70 % open");
            C(R.Season(First, months, watch.GetRange(1, 3)).Rides == -1, "SG-2", "watched from its second month on: no number of rides");
            months[2] = Month(First + 5, 100, -2000, false);
            C(!R.Season(First, months, watch).NetKnown, "SG-2", "a month without all its costs: the net is not known");
            GoalSeason none = R.Season(First + 24, months, watch);
            C(none.Months == 0 && !none.NetKnown && none.Rides == -1 && none.LiftPct == -1, "SG-2", "no month on record");
        }

        private static void Build()
        {
            GoalFacts f = Full;
            f.NoGuns = 5;
            C(Is(R.BuildGoal(f, K.None), K.Guns, 12), "SG-3", "five trails without guns: three more");
            f.NoGuns = 1;
            C(Is(R.BuildGoal(f, K.None), K.Guns, 10), "SG-3", "one trail without: that one");
            f.Pump = false;
            C(R.BuildGoal(f, K.None).Kind != K.Guns, "SG-3", "no pump house works: no guns");
            f = new GoalFacts { Blue = 2, Lifts = 1 };
            C(Is(R.BuildGoal(f, K.None), K.Green, 1) && Is(R.BuildGoal(f, K.Green), K.Black, 1), "SG-3", "two blue trails: a green one, and the year after it a black one");
            f = new GoalFacts { Green = 1, Blue = 2, Black = 1, Lifts = 2 };
            C(Is(R.BuildGoal(f, K.None), K.School, 1), "SG-3", "all three colors: the school");
            f.School = true;
            C(Is(R.BuildGoal(f, K.None), K.Black, 2) && Is(R.BuildGoal(f, K.Black), K.Park, 1), "SG-3", "then a second black trail, then a park");
            C(Is(R.BuildGoal(Full, K.None), K.Lifts, 7) && Is(R.BuildGoal(Full, K.Lifts), K.Blue, 4), "SG-3", "everything there: one more lift, one more trail of the rarest color, in turn");
            f = Full;
            f.Lit = 1;
            C(Is(R.BuildGoal(f, K.None), K.Lit, 2), "SG-3", "one lit trail: one more");
            // What the next star misses comes first, one thing in turn; three more trails a season at most
            List<StarNeed> star = Star(new StarFacts { Attraction = 208, BestMonth = 1133, Trails = 17, Lifts = 9, Lodges = 5, Bands = 6, School = true, Patrol = true }, 3);
            C(Is(R.BuildGoal(new GoalFacts { Pump = true, NoGuns = 9, Blue = 7, Black = 12, School = true, Lifts = 9 }, K.None, star), K.Green, 1), "SG-3", "a large hill without a green trail: that one, before nine trails without guns");
            // a flat hill has no ground for a black trail: the park is the other way to the third star
            star = Star(new StarFacts { Attraction = 120, BestMonth = 300, Trails = 10, Lifts = 3, Lodges = 2, Bands = 3, School = true, Patrol = true }, 3);
            f = new GoalFacts { Green = 6, Blue = 4, School = true, Trails = 10, Lifts = 3, Lodges = 2 };
            C(Is(R.BuildGoal(f, K.None, star), K.Black, 1) && Is(R.BuildGoal(f, K.Black, star), K.Park, 1), "SG-3", "no black trail and no park: a black trail, a season later a park");
            star = Star(new StarFacts { Attraction = 159, BestMonth = 921, Trails = 10, Lifts = 4, Lodges = 6, Parks = 0 }, 4);
            f = new GoalFacts { Green = 1, Blue = 2, Black = 4, School = true, Trails = 10, Lifts = 4, Lodges = 6 };
            C(Is(R.BuildGoal(f, K.None, star), K.Trails, 13) && Is(R.BuildGoal(f, K.Trails, star), K.Lifts, 5) && Is(R.BuildGoal(f, K.Lifts, star), K.Trails, 13), "SG-3", "10 of 18 trails and 4 of 5 lifts: three trails, a lift, three trails");
            f.Trails = 17;
            C(Is(R.BuildGoal(f, K.None, star), K.Trails, 18), "SG-3", "never more than the star asks for");
            star = Star(new StarFacts { Attraction = 159, BestMonth = 921, Trails = 18, Lifts = 5, Lodges = 6 }, 4);
            C(Is(R.BuildGoal(f, K.None, star), K.MountainLodge, 1) && Is(R.BuildGoal(f, K.MountainLodge, star), K.Park, 1), "SG-3", "then the lodge without a road, then a park");
            star = Star(new StarFacts { Attraction = 159, BestMonth = 921, Trails = 18, Lifts = 5, Lodges = 6, MountainLodges = 1, Parks = 1 }, 4);
            C(R.BuildGoal(f, K.None, star).Equals(R.BuildGoal(f, K.None)), "SG-3", "only guests and good months are missing: the hill's own next thing");
        }

        private static List<StarNeed> Star(in StarFacts f, int star)
        {
            var needs = new List<StarNeed>();
            ResortStarRules.Needs(star, f, needs);
            return needs;
        }

        private static void Guests()
        {
            GoalSeason none = R.Season(First, new List<StarMonth>(), new List<SkiSeasonMonthRow>());
            C(Is(R.GuestGoal(none, none, 0, K.None), K.Guests, 200), "SG-4", "a new hill: 200 guests");
            GoalSeason last = none;
            last.Guests = 700;
            C(Is(R.GuestGoal(last, none, 218, K.None), K.Guests, 800), "SG-4", "700 + 10 % = 770, in steps of 50");
            C(Is(R.GuestGoal(last, none, 218, K.Guests), K.MonthGuests, 240), "SG-4", "the best month 218 + 10 % = 239.8, in steps of 10");
            last.Guests = 6383;
            last.Rides = 21000;
            C(Is(R.GuestGoal(last, none, 921, K.None), K.Guests, 6750) && Is(R.GuestGoal(last, none, 921, K.Guests), K.MonthGuests, 970), "SG-4", "a large hill 5 %: 6,703 and 968");
            C(Is(R.GuestGoal(last, none, 921, K.MonthGuests), K.Rides, 23100) && Is(R.GuestGoal(last, none, 921, K.Rides), K.Guests, 6750), "SG-4", "then the rides, then again the guests");
            GoalSeason now = none;
            now.Guests = 900;
            last.Guests = 700;
            C(R.GuestGoal(last, now, 0, K.None).Number == 1000, "SG-4", "set in the middle of a season: above what is there");
        }

        private static void Hill()
        {
            GoalSeason none = R.Season(First, new List<StarMonth>(), new List<SkiSeasonMonthRow>());
            C(Is(R.RunGoal(none, K.None), K.Profit, 0), "SG-5", "no season on record: a profit");
            GoalSeason loss = new GoalSeason { Months = 12, NetKnown = true, Net = -48000, GuestMonths = 4, LossMonths = 2, LiftPct = 72, WatchMonths = 5 };
            C(Is(R.RunGoal(loss, K.None), K.Profit, 0) && Is(R.RunGoal(loss, K.Profit), K.LiftHours, 77) && Is(R.RunGoal(loss, K.LiftHours), K.NoLoss, 0), "SG-5", "a loss: a profit, then the lift hours, then no month with a loss");
            loss.WatchMonths = 0;
            C(Is(R.RunGoal(loss, K.Profit), K.NoLoss, 0), "SG-5", "nobody watched the lifts: money again, but another goal");
            GoalSeason good = new GoalSeason { Months = 12, NetKnown = true, Net = 1500400, GuestMonths = 6, LiftPct = 82, WatchMonths = 6 };
            C(Is(R.RunGoal(good, K.None), K.LiftHours, 87) && Is(R.RunGoal(good, K.LiftHours), K.Net, 1501000), "SG-5", "a good hill: lift hours, then a higher net");
            good.LiftPct = 87;
            C(R.RunGoal(good, K.None).Number == 90, "SG-5", "at most 90 %");
            good.LiftPct = 95;
            C(Is(R.RunGoal(good, K.Net), K.Net, 1501000), "SG-5", "nothing else fits: the net again");
        }

        private static void OneSet()
        {
            GoalSeason none = R.Season(First, new List<StarMonth>(), new List<SkiSeasonMonthRow>()), good = new GoalSeason { Months = 12, NetKnown = true, Net = 90000, Guests = 700, BestMonth = 218, GuestMonths = 4 };
            SeasonGoals g = R.Next(default, 2027, Full, none, good, none, 218);
            C(g.Set && g.Season == 2027 && g.Build.Kind == K.Lifts && g.Guests.Number == 800 && g.LastReached == 0, "SG-6", "an old save gets a set for the season that runs, without a reward");
            // the hill changes in the season, the game is saved and loaded: the same set. The player's season dates are no input of the rule at all
            GoalFacts later = Full;
            later.Lifts = 12;
            later.NoGuns = 4;
            GoalSeason more = good;
            more.Guests = 5000;
            SeasonGoals again = Reload(g);
            for (int i = 0; i < 5; i++)
                again = Reload(R.Next(again, 2027, later, none, more, more, 900));
            C(again.Equals(g), "SG-6", "a load or a change in the middle of a season makes no new set");
            C(R.Next(g, 2026, later, none, more, more, 900).Equals(g), "SG-6", "nor does a season that lies before it");
            SeasonGoals next = R.Next(R.Step(g, later, more), 2028, later, good, good, none, 218);
            C(next.Season == 2028 && next.LastBuild.Reached && next.LastGuests.Reached && next.LastReached == 2 && next.Build.Kind == K.Guns && next.Guests.Kind == K.MonthGuests, "SG-6",
              "the next season year: a new set, the old one kept as last season's");
            // The first goals: December winter, a season year from July on. January runs, March (the winter is over) is for the season ahead
            C(R.FirstSeason(First + 6, 7, 11f / 12f, 14f / 12f) == 2027 && R.FirstSeason(First + 7, 7, 11f / 12f, 14f / 12f) == 2027 && R.FirstSeason(First + 8, 7, 11f / 12f, 14f / 12f) == 2028 &&
              R.FirstSeason(First + 11, 7, 11f / 12f, 14f / 12f) == 2028 && R.FirstSeason(First, 7, 11f / 12f, 14f / 12f) == 2027, "SG-6", "January and February: this season; March to June: the next one; July: the one that begins");
            bool never = true;
            for (int m = 0; m < 12; m++)
                never &= R.FirstSeason(First + m, 7, 11f / 12f, 23f / 12f) == 2027;
            C(never && R.FirstSeason(2028 * 12 + 8, 1, 5f / 12f, 8f / 12f) == 2029 && R.FirstSeason(2028 * 12 + 7, 1, 5f / 12f, 8f / 12f) == 2028, "SG-6", "a winter that lasts all year is never over; a June winter is over in September");
            SeasonGoals coming = R.Next(default, 2028, Full, none, good, none, 218);
            GoalFacts nine = Full;
            nine.Lifts = coming.Build.Number;
            coming = R.Step(coming, nine, none);
            C(coming.Season == 2028 && coming.Build.Reached && !coming.Guests.Reached && !coming.Run.Reached && R.WordOfMouth(coming, 2027) == 1.0, "SG-6", "set in spring: a lift built in summer counts, no guests and no money yet, no reward");
            C(R.Next(coming, 2028, later, more, more, more, 900).Equals(coming), "SG-6", "its season begins: the same goals, nothing asked twice");
            SeasonGoals skipped = R.Next(g, 2030, later, good, none, none, 218);
            C(skipped.Season == 2030 && skipped.LastBuild.Kind == K.None && skipped.LastReached == 0, "SG-6", "years without a look: nothing is paid for them");
        }

        private static void Reached()
        {
            var g = new SeasonGoals
            {
                Set = true, Season = 2027, Build = new SeasonGoal { Kind = K.Lifts, Number = 7 }, Guests = new SeasonGoal { Kind = K.Guests, Number = 800 }, Run = new SeasonGoal { Kind = K.Profit },
            };
            GoalFacts seven = Full;
            seven.Lifts = 7;
            var mid = new GoalSeason { Months = 6, NetKnown = true, Net = 47000, Guests = 799, GuestMonths = 1 };
            SeasonGoals s = R.Step(g, seven, mid);
            C(s.Build.Reached && !s.Guests.Reached && !s.Run.Reached && R.Holds(s.Run, seven, mid), "SG-7", "the lift counts at once, the profit is only one so far");
            s = R.Step(s, Full, mid);
            C(s.Build.Reached, "SG-7", "a lift bulldozed later takes nothing back");
            var end = new GoalSeason { Months = 12, NetKnown = true, Net = -1, Guests = 800, GuestMonths = 4 };
            C(!R.Next(R.Step(s, Full, end), 2028, Full, end, end, default, 0).LastRun.Reached, "SG-7", "a profit in November and a loss at the end: not reached");
            end.Net = 1;
            C(R.Next(R.Step(s, Full, end), 2028, Full, end, end, default, 0).LastReached == 3, "SG-7", "all three");
            end.NetKnown = false;
            C(!R.Next(R.Step(s, Full, end), 2028, Full, end, end, default, 0).LastRun.Reached, "SG-7", "a net that is not known is no profit");
            var hours = new SeasonGoal { Kind = K.LiftHours, Number = 80 };
            C(!R.Holds(hours, Full, new GoalSeason { LiftPct = 99, WatchMonths = 2 }) && R.Holds(hours, Full, new GoalSeason { LiftPct = 80, WatchMonths = 3 }), "SG-7", "lift hours need three months");
        }

        private static void Reward()
        {
            var g = new SeasonGoals { Set = true, Season = 2028 };
            C(R.WordOfMouth(g, 2028) == 1.0 && !R.CrowdDue(g, 2028), "SG-8", "nothing reached, nothing paid");
            g.LastBuild.Reached = g.LastRun.Reached = true;
            C(Math.Abs(R.WordOfMouth(g, 2028) - 1.06) < 1e-12 && !R.CrowdDue(g, 2028), "SG-8", "two goals: 6 %, no crowd");
            g.LastGuests.Reached = true;
            C(Math.Abs(R.WordOfMouth(g, 2028) - 1.09) < 1e-12 && R.CrowdDue(g, 2028) && R.WordOfMouth(g, 2029) == 1.0 && R.WordOfMouth(default, 2028) == 1.0, "SG-8", "three: 9 % and a crowd, in this season only");
            g.CrowdDay = R.DayMark(24340);
            C(!R.CrowdDue(Reload(g), 2028) && R.CrowdOn(Reload(g), 2028, 24340) && !R.CrowdOn(g, 2028, 24341), "SG-8", "one crowd a season, whatever the player does to the dates; a load in that morning keeps it");
        }

        private static void Years()
        {
            foreach ((string name, int guests, long net, GoalFacts facts) in new[]
                     { ("small", 140, 37000L, new GoalFacts { Blue = 2, Lifts = 1 }), ("middle", 6383, 1500000L, Full), ("large", 4887, 1600000L, Full) })
            {
                GoalFacts f = facts;
                f.NoGuns = 4;
                var g = default(SeasonGoals);
                var last = R.Season(First, new List<StarMonth>(), new List<SkiSeasonMonthRow>());
                double most = 1.0;
                for (int year = 2027; year < 2047; year++)
                {
                    SeasonGoals before = g;
                    g = Reload(R.Next(g, year, f, last, last, default, last.BestMonth));
                    bool three = g.Build.Kind != K.None && g.Guests.Kind != K.None && g.Run.Kind != K.None;
                    C(three && !R.Holds(g.Build, f, default) && g.Build.Kind != before.Build.Kind && (year == 2027 || g.Guests.Kind != before.Guests.Kind), "SG-9", $"{name} {year}: three new goals, none true already");
                    double more = R.WordOfMouth(g, year);
                    most = Math.Max(most, more);
                    // the player builds what the goal asks for every other year; the word of mouth is on the hill's own guests, not on last year's
                    if (year % 2 == 0)
                        f = Built(f, g.Build);
                    int came = (int)(guests * more);
                    last = new GoalSeason { Months = 12, NetKnown = true, Guests = came, BestMonth = came / 4, GuestMonths = 5, Rides = came * 3, LiftPct = 80, WatchMonths = 5, Net = (long)(net * more) };
                    g = R.Step(g, f, last);
                }
                C(most <= 1.09 + 1e-9 && last.Guests <= guests * 1.09, "SG-9", name + ": never more than 9 % above the hill's own guests");
            }
        }

        private static void FullMonths()
        {
            var goal = new SeasonGoal { Kind = K.NoLoss };
            GoalSeason Of(int first, params StarMonth[] months) => R.Season(first, new List<StarMonth>(months), new List<SkiSeasonMonthRow>());
            bool At(in GoalSeason s, int full, int losses) => s.FullMonths == full && s.LossMonths == losses && R.Now(K.NoLoss, Full, s) == losses && R.Holds(goal, Full, s) == (full > 0 && losses == 0);

            // A long test game, 2029: a summer gondola with sightseers and a pass sale in August, a winter from December on
            const int July = 2029 * 12 + 6;
            StarMonth jul = Ski(July, 425, 0, -60618), aug = Ski(July + 1, 510, 0, 1044680 - 61000), sep = Ski(July + 2, 390, 0, -60100), oct = Ski(July + 3, 340, 0, 0), octClosed = Ski(July + 3, 340, 0, -59000);
            C(At(Of(July, jul), 0, 0) && At(Of(July, jul, aug), 0, 0) && At(Of(July, jul, aug, sep, oct), 0, 0), "SG-10", "summer guests ski no day: no loss in July, no full month yet");
            StarMonth nov = Ski(July + 4, 0, 0, -48000), dec = Ski(July + 5, 640, 180, -22000), jan = Ski(July + 6, 1900, 900, 91000), feb = Ski(July + 7, 2100, 1100, 120000), mar = Ski(July + 8, 1500, 700, 64000);
            StarMonth apr = Ski(July + 9, 300, 40, -31000), may = Ski(July + 10, 410, 0, -57000), jun = Ski(July + 11, 430, 0, -60000);
            GoalSeason year = Of(July, jul, aug, sep, octClosed, nov, dec, jan, feb, mar, apr, may, jun);
            C(At(year, 3, 0) && year.GuestMonths == 11 && year.Guests == 8945, "SG-10", "the winter: December and April are edges, January to March make money");
            C(At(Of(July, jul, aug, sep, octClosed, nov, dec), 0, 0) && At(Of(July, jul, dec, jan), 0, 0) && At(Of(July, jul, dec, jan, Ski(July + 7, 3, 1, 0)), 1, 0), "SG-10", "January is a full month from the first ski day of February on");
            StarMonth bad = Ski(July + 6, 1900, 900, -1);
            C(At(Of(July, jul, dec, bad), 0, 0) && At(Of(July, jul, dec, bad, Ski(July + 7, 0, 0, 0)), 0, 0) && At(Of(July, jul, dec, bad, Ski(July + 7, 3, 1, 0)), 1, 1), "SG-10", "a loss in the newest ski month waits for a later one");
            C(At(Of(July, dec, bad, feb, mar, apr, jun), 3, 1) && R.RunGoal(Of(July, dec, bad, feb, mar, apr), K.Profit).Kind == K.NoLoss, "SG-10", "a loss in January: the goal of the year after a profit");
            C(At(Of(July, dec, jan, Ski(July + 7, 200, 0, -90000), mar, apr), 2, 0), "SG-10", "a month without a ski day in the middle is no ski month");

            // The spring before: February with 10 ski days and a melting May lose, March and April do not
            const int Spring = July - 12;
            GoalSeason before = Of(Spring, Ski(Spring + 7, 60, 10, -96000), Ski(Spring + 8, 1500, 800, 184000), Ski(Spring + 9, 1300, 700, 149000), Ski(Spring + 10, 400, 120, -15411), Ski(Spring + 11, 420, 0, -60000));
            C(At(before, 2, 0) && before.Net == 161589 && R.RunGoal(before, K.Profit).Kind != K.NoLoss, "SG-10", "the edges lose, the goal is reached and not asked for");

            // A goal that an older release set and saved: the same row, the new count
            SeasonGoal saved = R.Unpack(13);
            C(saved.Kind == K.NoLoss && saved.Number == 0 && !saved.Reached && R.Pack(saved) == 13, "SG-10", "the saved row stays");
            var g = new SeasonGoals { Set = true, Season = 2029, Run = saved };
            g = Reload(R.Step(g, Full, Of(July, jul)));
            C(Is(g.Run, K.NoLoss, 0) && Is(R.Step(g, Full, year).Run, K.NoLoss, 0), "SG-10", "never reached before the end");
            C(R.Next(g, 2030, Full, year, year, default, 0).LastRun.Reached && !R.Next(g, 2030, Full, Of(July, dec, bad, feb), year, default, 0).LastRun.Reached && !R.Next(g, 2030, Full, Of(July, jul, dec, jan), year, default, 0).LastRun.Reached,
              "SG-10", "at the end: no loss is reached, a loss or no full month is not");

            // Months of older releases have no ski days on record: the guests count, unless the watch saw no hour of a ski season
            GoalSeason old = Of(July, Ski(July + 5, 100, -1, -500), Ski(July + 6, 300, -1, -200), Ski(July + 7, 250, -1, 900), Ski(July + 8, 90, -1, -700), Ski(July + 9, 0, -1, -900));
            C(At(old, 2, 1), "SG-10", "without ski days and without a watch the guests are the skiers");
            var months = new List<StarMonth> { Ski(July, 425, -1, -60618), Ski(July + 1, 425, -1, -60618), Ski(July + 5, 640, -1, -22000), Ski(July + 6, 1900, 900, 91000), Ski(July + 7, 10, 1, 0) };
            var watch = new List<SkiSeasonMonthRow> { Watch(July, 0, 0, 900), Watch(July + 1, 0, 0, 900), Watch(July + 5, 1000, 0, 900) };
            C(At(R.Season(July, months, watch), 1, 0), "SG-10", "July and August without ski season hours are no ski months, December is one");
            watch.RemoveAt(1);
            C(At(R.Season(July, months, watch), 1, 0) && At(R.Season(July, months, watch.GetRange(1, 1)), 3, 2), "SG-10", "no row after the first one: nothing ran; before the first one nobody watched, so July is the edge and August and December are a loss");
        }

        private static void BusGroomSlides()
        {
            // The record of a season
            var months = new List<StarMonth> { Month(First + 5, 400, 100), Month(First + 6, 900, 100), Month(First + 7, 800, 100) };
            var watch = new List<SkiSeasonMonthRow>
            {
                new SkiSeasonMonthRow { Key = First - 1, Day = 9, BusGuests = 999, GroomDue = 9, Groomed = 9, Avalanche = true }, new SkiSeasonMonthRow { Key = First + 5, Day = 1000, BusGuests = 40, GroomDue = 30, Groomed = 30 },
                new SkiSeasonMonthRow { Key = First + 6, Day = 1000, BusGuests = 210, GroomDue = 60, Groomed = 21, Avalanche = true }, new SkiSeasonMonthRow { Key = First + 7, Day = 1000, BusGuests = 150, GroomDue = 10, Groomed = 10, Avalanche = true },
            };
            GoalSeason s = R.Season(First, months, watch);
            C(s.BusGuests == 400 && s.GroomPct == 61 && s.AvalancheMonths == 2 && s.WatchMonths == 3, "SG-11", $"40 + 210 + 150 by bus; 61 of 100 trails; two months: {s.BusGuests} {s.GroomPct} {s.AvalancheMonths}");
            GoalSeason none = R.Season(First, new List<StarMonth>(), new List<SkiSeasonMonthRow>());
            C(none.GroomPct == -1 && none.BusGuests == 0 && none.AvalancheMonths == 0 && R.Now(K.Groomed, Full, s) == 61 && R.Now(K.BusGuests, Full, s) == 400 && R.Now(K.Avalanches, Full, s) == 2, "SG-11", "no night on record is not 0 %");

            // The bus: only with a stop, one turn of four
            GoalSeason last = none;
            last.Guests = 700;
            last.Rides = 5000;
            C(Is(R.GuestGoal(last, none, 218, K.Guests, 1), K.BusGuests, 100) && R.GuestGoal(last, none, 218, K.Guests).Kind == K.MonthGuests, "SG-11", "a stop: 100 guests by bus; no stop: never");
            C(R.GuestGoal(last, none, 218, K.BusGuests, 1).Kind == K.MonthGuests && R.GuestGoal(last, none, 218, K.MonthGuests, 1).Kind == K.Rides && R.GuestGoal(last, none, 218, K.Rides, 1).Kind == K.Guests, "SG-11", "then the month, the rides and the guests again");
            last.BusGuests = 700;
            C(Is(R.GuestGoal(last, none, 218, K.Guests, 2), K.BusGuests, 770) && Is(R.GuestGoal(last, new GoalSeason { BusGuests = 1000 }, 218, K.Guests, 2), K.BusGuests, 1050), "SG-11", "10 % more, a large number 5 %; above what is there");
            C(R.GuestGoal(last, none, 218, K.BusGuests).Kind == K.MonthGuests && !R.AtTheEnd(K.BusGuests), "SG-11", "the stop was bulldozed: the turn goes on, and the goal counts as soon as it is met");

            // Grooming: a shed, or trails left out last season; never above 90 %
            GoalSeason good = new GoalSeason { Months = 12, NetKnown = true, Net = 1500400, GuestMonths = 6, LiftPct = 95, WatchMonths = 6, GroomPct = -1 };
            var shed = new GoalFacts { Shed = true, GroomCounts = true, NoGuns = 4, SeasonMonths = 6 };
            var trails = new GoalFacts { GroomCounts = true, WithGuns = 4, SeasonMonths = 6 };   // no shed
            C(Is(R.RunGoal(good, K.LiftHours, shed), K.Groomed, 80) && R.RunGoal(good, K.LiftHours, trails).Kind == K.Net && R.RunGoal(good, K.LiftHours, new GoalFacts { Shed = true, NoGuns = 4, SeasonMonths = 6 }).Kind == K.Net, "SG-11",
              "a new shed: 80 %; no shed and nothing on record, or grooming needs none here: no such goal");
            good.GroomPct = 64;
            C(Is(R.RunGoal(good, K.LiftHours, trails), K.Groomed, 74), "SG-11", "trails were left out last season: 10 more, also without a shed");
            good.GroomPct = 12;
            C(R.RunGoal(good, K.LiftHours, shed).Number == 50, "SG-11", "at least 50 %");
            good.GroomPct = 85;
            C(R.RunGoal(good, K.LiftHours, shed).Number == 90, "SG-11", "at most 90 %");
            good.GroomPct = 90;
            C(R.RunGoal(good, K.LiftHours, shed).Kind == K.Net, "SG-11", "90 % and more: nothing to ask");
            GoalFacts noTrails = shed, brief = shed;
            noTrails.NoGuns = 0;
            brief.SeasonMonths = 2;
            foreach (int pct in new[] { -1, 64 })
            {
                good.GroomPct = pct;
                C(R.RunGoal(good, K.LiftHours, noTrails).Kind == K.Net && R.RunGoal(good, K.LiftHours, brief).Kind == K.Net, "SG-11", $"no groomed trail, or a season of two months: no such goal (last season {pct} %)");
            }
            GoalSeason two = good;
            two.WatchMonths = 2;
            C(R.RunGoal(two, K.LiftHours, shed).Kind == K.Net, "SG-11", "a record of two months: no such goal");
            good.GroomPct = 90;
            var clean = new SeasonGoal { Kind = K.Groomed, Number = 80 };
            C(R.AtTheEnd(K.Groomed) && R.Holds(clean, shed, new GoalSeason { GroomPct = 80, WatchMonths = 3 }) && !R.Holds(clean, shed, new GoalSeason { GroomPct = 79, WatchMonths = 6 }) && !R.Holds(clean, shed, new GoalSeason { GroomPct = 100, WatchMonths = 2 }), "SG-11", "three months, as the lift hours");

            // Avalanches: only with a start zone and with months lost before, and never one that is lost already
            var steep = new GoalFacts { AvalancheTrails = 2, SeasonMonths = 6 };
            var flat = new GoalFacts { SeasonMonths = 6 };
            GoalSeason lost = good;
            lost.AvalancheMonths = 3;
            C(Is(R.RunGoal(lost, K.Net, steep), K.Avalanches, 1) && R.RunGoal(good, K.Net, steep).Kind == K.Net && R.RunGoal(lost, K.Net, flat).Kind == K.Net, "SG-11", "three months lost: at most one; none lost, or no zone (a flat map, avalanches off): no such goal");
            foreach (int length in new[] { 1, 2, 3 })
            {
                GoalSeason of = lost;
                of.WatchMonths = length;
                GoalFacts dates = steep;
                dates.SeasonMonths = length;
                C(R.RunGoal(of, K.Net, steep).Kind == (length < 3 ? K.Net : K.Avalanches) && R.RunGoal(lost, K.Net, dates).Kind == (length < 3 ? K.Net : K.Avalanches), "SG-11", $"{length} month(s), last season or by the dates now");
            }
            lost.AvalancheMonths = 1;
            C(Is(R.RunGoal(lost, K.Net, steep), K.Avalanches, 0) && R.RunGoal(lost, K.Net, steep, new GoalSeason { AvalancheMonths = 1 }).Kind == K.Net, "SG-11", "one month lost: none; the season that runs has one already: not asked for");
            var calm = new SeasonGoal { Kind = K.Avalanches, Number = 1 };
            C(R.AtTheEnd(K.Avalanches) && R.Holds(calm, steep, new GoalSeason { AvalancheMonths = 1, GuestMonths = 4, WatchMonths = 5 }) && !R.Holds(calm, steep, new GoalSeason { AvalancheMonths = 2, GuestMonths = 4, WatchMonths = 5 }) &&
              !R.Holds(calm, steep, new GoalSeason { WatchMonths = 12 }) && !R.Holds(calm, steep, new GoalSeason { GuestMonths = 2, WatchMonths = 2 }), "SG-11", "a year without guests or two watched months reach nothing");

            // The months of the season still ahead. Its first month is First (firstMonth = its place in the year); December to February, all year, never, and a season over the turn
            int start = SkiMoneyRules.MonthOfKey(First), at = start - 1, year0 = SeasonReportRules.SeasonOfKey(First, start);
            int Ahead(int from, int open, int close) => R.MonthsAhead(First + from, year0, start, (at + open) % 12, (at + close) % 12);
            C(Ahead(0, 5, 7) == 3 && Ahead(-12, 5, 7) == 3 && Ahead(5, 5, 7) == 3 && Ahead(6, 5, 7) == 2 && Ahead(8, 5, 7) == 0 && Ahead(0, 5, 5) == 1, "SG-11", "three months, from the one that runs on");
            C(Ahead(0, 0, 11) == 12 && Ahead(0, 10, 13) == 4 && Ahead(2, 10, 13) == 2 && R.MonthsAhead(First, year0, start, -1, -1) == 0, "SG-11", "all year; over the turn of the season year; never");

            // Money does not follow money while something else fits
            GoalSeason loss = lost;
            loss.Net = -5000;
            loss.LossMonths = 2;
            loss.LiftPct = 70;
            loss.GroomPct = 40;
            foreach (K before in new[] { K.Profit, K.NoLoss, K.Net })
                C(R.RunGoal(loss, before, steep).Kind == K.LiftHours || R.RunGoal(loss, before, steep).Kind == K.Avalanches, "SG-11", $"after {before} no money: {R.RunGoal(loss, before, steep).Kind}");

            // Thirty years of every mix of a stop, a shed and avalanches: never the same subject twice, each open one comes up, each is within reach
            for (int mix = 0; mix < 8; mix++)
            {
                var f = new GoalFacts { BusStops = mix & 1, Shed = (mix & 2) != 0, GroomCounts = (mix & 2) != 0, AvalancheTrails = mix & 4, NoGuns = 5, SeasonMonths = 5 };
                var seen = new HashSet<K>();
                K guests = K.None, run = K.None;
                for (int year = 0; year < 30; year++)
                {
                    GoalSeason y = new GoalSeason
                    {
                        Months = 12, NetKnown = true, Net = year % 3 == 0 ? -9000 : 90000, Guests = 3000, GuestMonths = 5, Rides = 9000, BestMonth = 900, LossMonths = year % 5 < 3 ? 1 : 0, LiftPct = 80, WatchMonths = 5,
                        BusGuests = f.BusStops > 0 ? 500 : 0, GroomPct = f.Shed ? 70 : -1, AvalancheMonths = f.AvalancheTrails > 0 ? 2 : 0,
                    };
                    SeasonGoal a = R.GuestGoal(y, default, 900, guests, f.BusStops), b = R.RunGoal(y, run, f);
                    C(a.Kind != guests && b.Kind != run && a.Kind != K.None && b.Kind != K.None, "SG-11", $"mix {mix}, year {year}: {a.Kind} after {guests}, {b.Kind} after {run}");
                    C(b.Kind != K.LiftHours && b.Kind != K.Groomed || b.Number <= 90, "SG-11", $"mix {mix}: {b.Kind} {b.Number}");
                    seen.Add(guests = a.Kind);
                    seen.Add(run = b.Kind);
                }
                C(seen.Contains(K.BusGuests) == ((mix & 1) != 0) && seen.Contains(K.Groomed) == ((mix & 2) != 0) && seen.Contains(K.Avalanches) == ((mix & 4) != 0) && seen.Contains(K.LiftHours) && seen.Contains(K.NoLoss) && seen.Contains(K.Rides), "SG-11", $"mix {mix}: {string.Join(" ", seen)}");
            }
        }

        private static GoalFacts Built(GoalFacts f, in SeasonGoal g)
        {
            switch (g.Kind)
            {
                case K.Guns: f.NoGuns -= g.Number - f.WithGuns; f.WithGuns = g.Number; break;
                case K.Green: f.Green = g.Number; break;
                case K.Blue: f.Blue = g.Number; break;
                case K.Black: f.Black = g.Number; break;
                case K.School: f.School = true; break;
                case K.Park: f.Parks = g.Number; break;
                case K.Lit: f.Lit = g.Number; break;
                case K.Lifts: f.Lifts = g.Number; break;
            }
            return f;
        }
    }
}
