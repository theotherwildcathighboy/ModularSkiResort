// The pass holders' own ski days (SkiPassDayRules.cs).
// PD-1 the share: three days in ten, over a winter. PD-2 snow, weather, open trails and the two settings. PD-3 the pick is a function of the
// person, the day and the area: a load in the middle of the morning neither repeats nor loses anybody. PD-4 the spread over the morning.
// PD-5 the room: a cap that holds in a big town and does nothing in a small one. PD-6 two areas, and the days nobody is planned.
// PD-7 every home slice meets every citizen slice, clear of CitizenBehaviorSystem. PD-8 the game's own leisure deadline.
// PD-9 from asked to skiing in the two measured cities: about one holder in ten skis on a good day.

using System;
using System.Collections.Generic;
using System.Linq;
using SkiResortMod.Systems;
using Area = SkiResortMod.Systems.SkiDayRules.AreaState;
using R = SkiResortMod.Systems.SkiPassDayRules;

namespace ResortBatch
{
    public static class PassDayTests
    {
        private const int Interval = 64, BehaviorInterval = 16, BehaviorOffset = 11;
        private const int Locals = SkiDayRules.LocalsPctDefault, Powder = SkiDayRules.PowderPctDefault;
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            ThreeInTen();
            Factors();
            Stateless();
            Morning();
            Room();
            TwoAreas();
            SliceMeetings();
            Deadline();
            Measured();
            s_Check = null;
        }

        private static bool Check(bool ok, string where, string msg) => s_Check(ok, where, msg);

        /// <summary>People as the game makes them: a random 16-bit number and a birthday.</summary>
        private static List<ulong> People(int n, int seed)
        {
            var random = new Random(seed);
            return Enumerable.Range(0, n).Select(_ => R.PersonKey((ushort)random.Next(65536), (short)random.Next(-900, 60))).ToList();
        }

        private static double Plain(int locals = Locals) => R.Share(1.0, 0.0, SkiSky.Fair, locals, Powder);

        private static void ThreeInTen()
        {
            double share = Plain();
            Check(share == R.DayShare, "PD-1", $"an ordinary day with the trails open: {share}, expected {R.DayShare}");
            List<ulong> town = People(2500, 1);
            var days = Enumerable.Range(24000, 60).Select(d => town.Count(p => R.DayRoll(p, d) < share)).ToList();
            double mean = days.Average();
            Check(Math.Abs(mean - 750.0) < 15.0, "PD-1", $"2,500 people: {mean:F1} picked a day over 60 days, expected about 750");
            Check(days.Min() > 640 && days.Max() < 860, "PD-1", $"a single day lies between {days.Min()} and {days.Max()}");
            // six days of one winter: most people plan once or twice, about one in eight not at all (0.7^6)
            double never = town.Count(p => Enumerable.Range(24000, 6).All(d => R.DayRoll(p, d) >= share)) / 2500.0;
            double expected = Math.Pow(1.0 - R.DayShare, 6);
            Check(Math.Abs(never - expected) < 0.03, "PD-1", $"{never:P1} never plan in six days, expected {expected:P1}: the days must not hang together");
        }

        private static void Factors()
        {
            double plain = Plain();
            Check(R.Share(1.0, 1.0, SkiSky.Fair, Locals, Powder) == R.MaxShare && R.Share(0.4, 1.0, SkiSky.Fair, Locals, Powder) == plain * 0.5 * (1.0 + R.PowderGain), "PD-2", "a full powder day brings the whole gain, up to half of the holders");
            Check(R.Share(1.0, 1.0, SkiSky.Fair, Locals, 0) == plain, "PD-2", "with the powder setting at 0 fresh snow brings nobody more");
            Check(R.Share(1.0, double.NaN, SkiSky.Fair, Locals, Powder) == plain, "PD-2", "unknown fresh snow is none");
            Check(R.Share(1.0, 0.0, SkiSky.Rain, Locals, Powder) == plain * R.RainFactor, "PD-2", "rain");
            Check(R.Share(1.0, 0.0, SkiSky.HeavySnow, Locals, Powder) == plain * R.HeavySnowFactor, "PD-2", "heavy snowfall");
            Check(R.Share(1.0, 1.0, SkiSky.HeavySnow, Locals, Powder) > plain, "PD-2", "a storm that brings a full powder day still beats an ordinary day");
            Check(R.Share(0.8, 0.0, SkiSky.Fair, Locals, Powder) == plain, "PD-2", "from 80 % open the trails count as open");
            Check(Math.Abs(R.Share(0.2, 0.0, SkiSky.Fair, Locals, Powder) - plain / 4.0) < 1e-12, "PD-2", "20 % open: a quarter of the holders");
            Check(R.Share(0.0, 1.0, SkiSky.Fair, Locals, Powder) == 0.0 && R.Share(double.NaN, 1.0, SkiSky.Fair, Locals, Powder) == 0.0, "PD-2", "nothing open or unknown: nobody");
            Check(Plain(0) == 0.0, "PD-2", "Residents who ski at 0 turns the plans off");
            Check(R.Share(1.0, 1.0, SkiSky.Fair, SkiDayRules.LocalsPctMax, SkiDayRules.PowderPctMax) <= R.MaxShare, "PD-2", "never more than the largest share");
            for (double open = 0.0; open < 1.0; open += 0.05)
            {
                for (double powder = 0.0; powder < 1.0; powder += 0.1)
                {
                    double here = R.Share(open, powder, SkiSky.Fair, Locals, Powder);
                    if (R.Share(open + 0.05, powder, SkiSky.Fair, Locals, Powder) < here || R.Share(open, powder + 0.1, SkiSky.Fair, Locals, Powder) < here)
                        Check(false, "PD-2", $"more trails or more fresh snow lower the share at open {open:F2}, powder {powder:F1}");
                }
            }
            Check(R.SkyOf(0.0f, true) == SkiSky.Fair && R.SkyOf(float.NaN, false) == SkiSky.Fair, "PD-2", "a dry hour, and an unknown one, are fair");
            Check(R.SkyOf(0.2f, true) == SkiSky.Fair && R.SkyOf(0.2f, false) == SkiSky.Rain, "PD-2", "light snow is fair, rain is rain");
            Check(R.SkyOf(StormRules.MinPrecip, true) == SkiSky.HeavySnow, "PD-2", "snowfall as a storm hold needs it is heavy");
        }

        private struct Plan
        {
            public int Pass;
            public ulong Person;
        }

        /// <summary>A morning of a town: every pass, one slice of the homes, whoever is due and not yet sent leaves. A load at
        /// <paramref name="loadAt"/> forgets who was sent (memory only), while people on the way stay on the way (saved by the game).</summary>
        private static List<Plan> RunMorning(List<ulong> town, int day, double share, int loadAt)
        {
            var sent = new HashSet<int>();
            var away = new HashSet<int>();
            var plans = new List<Plan>();
            uint start = 5000u * Interval;
            int passes = (int)Math.Ceiling(24.0 * SkiDayRules.FramesPerHour / Interval);
            for (int k = 0; k < passes; k++)
            {
                if (k == loadAt)
                    sent.Clear();
                double hour = k * (double)Interval / SkiDayRules.FramesPerHour;
                int turn = R.TurnOf(start + (uint)(k * Interval), Interval);
                if (!R.PlanHours(hour) || turn >= R.Slices)
                    continue;
                for (int i = turn; i < town.Count; i += R.Slices)
                {
                    if (sent.Contains(i) || away.Contains(i) || R.DayRoll(town[i], day) >= share || !R.Due(hour, R.DepartHour(R.HourRoll(town[i], day), 7.0)))
                        continue;
                    sent.Add(i);
                    away.Add(i);
                    plans.Add(new Plan { Pass = k, Person = town[i] });
                }
            }
            return plans;
        }

        private static void Stateless()
        {
            List<ulong> town = People(2500, 2);
            const int day = 24007;
            int due = town.Count(p => R.DayRoll(p, day) < R.DayShare);
            List<Plan> plain = RunMorning(town, day, R.DayShare, -1);
            Check(plain.Count == due, "PD-3", $"{plain.Count} leave in the morning, {due} are picked: each picked and free person leaves once");
            foreach (double hour in new[] { 5.5, 7.0, 7.4, 7.9, 8.5 })
            {
                List<Plan> loaded = RunMorning(town, day, R.DayShare, (int)(hour * SkiDayRules.FramesPerHour / Interval));
                Check(loaded.Select(p => (p.Pass, p.Person)).SequenceEqual(plain.Select(p => (p.Pass, p.Person))), "PD-3", $"a load at {hour}: the same people at the same time");
            }
            Check(R.PersonKey(7, -1) != R.PersonKey(7, 1) && R.PersonKey(7, 1) != R.PersonKey(8, 1), "PD-3", "both saved numbers count in the person's key");
            Check(R.DayRoll(1, 5) != R.DayRoll(1, 6) && R.DayRoll(1, 5) != R.HourRoll(1, 5), "PD-3", "another day and another question are another roll");
        }

        private static void Morning()
        {
            List<Plan> plans = RunMorning(People(2500, 3), 24011, R.DayShare, -1);
            Check(plans.All(p => p.Pass * (double)Interval / SkiDayRules.FramesPerHour < R.LastHour + R.StepHours(Interval)), "PD-4", "whoever is free sets out by 08:00");
            var byMinute = plans.GroupBy(p => (int)(p.Pass * (double)Interval / SkiDayRules.FramesPerHour * 60.0)).ToDictionary(g => g.Key, g => g.Count());
            Check(byMinute.Values.Max() <= 40, "PD-4", $"at most {byMinute.Values.Max()} of {plans.Count} leave in one minute, all awake at 07:00");
            for (int k = 0; k < 4; k++)
            {
                int inQuarter = byMinute.Where(m => m.Key / 15 == 28 + k).Sum(m => m.Value);
                Check(inQuarter > plans.Count / 7 && inQuarter < plans.Count * 2 / 5, "PD-4", $"{inQuarter} of {plans.Count} leave from 7:{15 * k:D2}");
            }
            Check(R.DepartHour(0.0, 3.0) == R.FirstHour && R.DepartHour(1.0, 3.0) == R.LastHour, "PD-4", "awake before 05:00: from 05:00 to 08:00");
            Check(R.DepartHour(0.0, 7.0) == 7.0 && R.DepartHour(1.0, 7.0) == R.LastHour, "PD-4", "awake at 07:00: from 07:00 to 08:00");
            Check(R.DepartHour(0.0, 9.0) == 9.0 && R.DepartHour(1.0, 9.0) == 9.0 && R.DepartHour(0.5, R.LastHour) == R.LastHour, "PD-4", "awake after 08:00: on waking up");
            Check(R.DepartHour(0.0, 14.0) == R.FirstHour && R.DepartHour(0.0, double.NaN) == R.FirstHour, "PD-4", "a night worker keeps the plain spread");
            Check(!R.PlanHours(4.99) && R.PlanHours(5.0) && R.PlanHours(10.99) && !R.PlanHours(11.0), "PD-4", "plans from 05:00 to 11:00");
            // each person who is not free is asked until 11:00 and booked once: exactly one look is the last one
            double step = R.StepHours(Interval);
            for (double depart = 5.0; depart < 10.0; depart += 0.0371)
            {
                int last = 0, looks = 0;
                for (double hour = 4.6; hour < 12.0; hour += step)
                {
                    if (!R.Due(hour, depart))
                        continue;
                    looks++;
                    last += R.LastLook(hour, step) ? 1 : 0;
                }
                if (last != 1 || looks < 9)
                    Check(false, "PD-4", $"departure {depart:F2}: {looks} looks, {last} of them the last");
            }
        }

        private static void Room()
        {
            // Old Tappan: 2,500 people, room for 1,100. A small town: 60 people, the same hill.
            double capped = R.Capped(R.DayShare * 1.75, 2500, 1100);
            Check(Math.Abs(capped * 2500 - R.PlanRoomShare * 1100) < 1e-9, "PD-5", $"a powder day in a big town: {capped * 2500:F0} plans, the cap is {R.PlanRoomShare * 1100:F0}");
            Check(R.HolderRoom(0, 100) && R.HolderRoom(44, 100) && !R.HolderRoom(45, 100) && !R.HolderRoom(0, 0), "PD-5", "45 holders may set out for a hill with room for 100");
            Check(R.Capped(R.DayShare, 60, 1100) == R.DayShare, "PD-5", "a small town never meets the cap");
            Check(R.RoomShare < 0.5, "PD-5", "the ticket guests keep more than half of the room");
            Check(R.Capped(R.DayShare, 0, 1100) == 0.0 && R.Capped(R.DayShare, -1, 1100) == 0.0 && R.Capped(R.DayShare, 60, 0) == 0.0, "PD-5", "not counted yet, or no room: nobody");
            List<ulong> town = People(2500, 4);
            for (int day = 24000; day < 24030; day++)
            {
                int n = town.Count(p => R.DayRoll(p, day) < capped);
                if (n > R.PlanRoomShare * 1100 * 1.15)
                    Check(false, "PD-5", $"day {day}: {n} picked, far over the cap");
                // a lower share only drops people: nobody new is picked when the room shrinks
                if (town.Any(p => R.DayRoll(p, day) < capped / 2 && !(R.DayRoll(p, day) < capped)))
                    Check(false, "PD-5", "a smaller room must not pick other people");
            }
        }

        private static void TwoAreas()
        {
            const double share = R.DayShare;
            // the pass is for A: planned at A alone, whatever B does
            Check(R.Plans(true, Area.Open, 100, 0.1, share) && !R.Plans(false, Area.Open, 100, 0.1, share), "PD-6", "only the area of the pass");
            Check(R.Plans(true, Area.Full, 100, 0.1, share), "PD-6", "a full hill is picked, so the line can say: no room");
            foreach (Area closed in Enum.GetValues(typeof(Area)).Cast<Area>().Where(s => s != Area.Open && s != Area.Full))
                Check(!R.Plans(true, closed, 100, 0.0, share), "PD-6", $"{closed}: nobody is planned");
            Check(!R.Plans(true, Area.Open, 0, 0.0, share) && !R.Plans(true, Area.Open, -1, 0.0, share), "PD-6", "no lift runs: nobody is planned");
            // a pass good at two areas: one roll, so the better day decides and nobody gets two days
            List<ulong> town = People(2500, 5);
            double a = R.Share(1.0, 0.0, SkiSky.Fair, Locals, Powder), b = R.Share(0.4, 0.0, SkiSky.Fair, Locals, Powder);
            int either = town.Count(p => R.DayRoll(p, 24002) < a || R.DayRoll(p, 24002) < b), better = town.Count(p => R.DayRoll(p, 24002) < Math.Max(a, b));
            Check(either == better, "PD-6", $"two areas pick {either}, the better one alone {better}");
            // the room of two areas that share their pass: everybody picked for both prefers the better one, and its cap still holds
            foreach (int roomB in new[] { 1100, 600, 100 })
            {
                double powderA = R.Capped(R.Share(1.0, 1.0, SkiSky.Fair, Locals, Powder), town.Count, 1100);
                double powderB = R.Capped(R.Share(1.0, 0.9, SkiSky.Fair, Locals, Powder), town.Count, roomB);
                double atA = 0, atB = 0;
                for (int day = 24000; day < 24040; day++)
                {
                    atA += town.Count(p => R.DayRoll(p, day) < powderA) / 40.0;
                    atB += town.Count(p => R.DayRoll(p, day) < powderB) / 40.0;   // if all of them preferred B
                }
                Check(atA < R.PlanRoomShare * 1100 * 1.03 && atB < R.PlanRoomShare * roomB * 1.05, "PD-6",
                      $"shared pass, rooms 1100 and {roomB}: {atA:F0} and {atB:F0} plans a day, the caps are {R.PlanRoomShare * 1100:F0} and {R.PlanRoomShare * roomB:F0}");
            }
            // which pass is good where: the mod's one rule (own area; the shared plan's areas; an old pass everywhere)
            Check(SkiPassPlanRules.PassValidAt(true, 0, true, false, false, true, 0, 0) && !SkiPassPlanRules.PassValidAt(true, 0, false, false, true, true, 0, 0), "PD-6", "an area's own pass is good there and nowhere else");
        }

        private static void SliceMeetings()
        {
            // An hour of looks: every pair of home slice and citizen slice gets several with CitizenBehaviorSystem out of the way
            uint start = 12345u * Interval;
            int passes = (int)(SkiDayRules.FramesPerHour / Interval), fewest = int.MaxValue;
            for (int home = 0; home < R.Slices; home++)
            {
                for (uint person = 0; person < 16; person++)
                {
                    int clear = 0;
                    for (int k = 0; k < passes; k++)
                    {
                        uint frame = start + (uint)(k * Interval);
                        if (R.TurnOf(frame, Interval) == home && R.ClearOfBehavior(person, frame + Interval, BehaviorInterval, BehaviorOffset))
                            clear++;
                    }
                    fewest = Math.Min(fewest, clear);
                }
            }
            Check(fewest >= 5, "PD-7", $"the worst pair of slices has {fewest} clear looks in an hour");
            // by brute force: a slice is clear when the game does not handle it within 8 frames before or after
            for (uint frame = 100000; frame < 100000 + 512; frame++)
            {
                for (uint person = 0; person < 16; person++)
                {
                    bool near = false;
                    for (uint f = frame - 8; f <= frame + 8; f++)
                        near |= f % BehaviorInterval == BehaviorOffset && ((f / BehaviorInterval) & 15u) == person;
                    if (R.ClearOfBehavior(person, frame, BehaviorInterval, BehaviorOffset) == near)
                        Check(false, "PD-7", $"slice {person} at frame {frame}: clear although the game handles it within 8 frames, or the other way around");
                }
            }
            Check(!R.ClearOfBehavior(0, 1000, 0, 11) && !R.ClearOfBehavior(0, 1000, 16, -1), "PD-7", "an unknown schedule is never clear");
            Check(Enumerable.Range(0, R.Turns).Select(k => R.TurnOf(start + (uint)(k * Interval), Interval)).Distinct().Count() == R.Turns, "PD-7", "a round has every turn once");
        }

        /// <summary>A day played in the game with one plan in five, departures until 10:00 and the plans capped at 45 % of the room. Of the picked
        /// people NotFree and NoTrip never set out. Others: the claims an hour of everybody else from 05:00 on, fitted to the "no room" of that day.
        /// Arrive: how many of those who set out skied.</summary>
        private struct City
        {
            public string Name;
            public int People, Room, Sent;
            public double Day, NotFree, NoTrip, Others, Arrive;   // Day: the day's factor on the share (open trails, fresh snow)
        }

        private static readonly City[] Cities =
        {
            new City { Name = "Old Tappan, ordinary day", People = 2871, Room = 1129, Sent = 176, Day = 1.0, NotFree = 99 / 457.0, NoTrip = 64 / 457.0, Others = 250.0, Arrive = 134 / 212.0 },
            new City { Name = "Old Tappan, some fresh snow", People = 3024, Room = 1364, Sent = 212, Day = 1.1, NotFree = 0.22, NoTrip = 0.11, Others = 312.0, Arrive = 134 / 212.0 },
            new City { Name = "Corwen", People = 1209, Room = 740, Sent = 124, Day = 0.875, NotFree = 67 / 204.0, NoTrip = 13 / 204.0, Others = 40.0, Arrive = 83 / 124.0 },
        };

        /// <summary>The holders a morning sends, mean of 30 days. A person who is not free counts as not free all morning, so the second look
        /// adds nothing here.</summary>
        private static double SentOf(City c, double dayShare, double planRoom, double sentRoom, double lastHour)
        {
            List<ulong> town = People(c.People, 6);
            var awake = new Random(7);
            double[] wakes = town.Select(_ => 4.2 + 4.8 * awake.NextDouble()).ToArray();   // CitizenBehaviorSystem.GetSleepTime, an adult
            double share = Math.Min(dayShare * c.Day, planRoom * c.Room / c.People), sum = 0.0;
            for (int day = 24000; day < 24030; day++)
            {
                var why = new Random(day);
                var departs = new List<double>();
                for (int i = 0; i < town.Count; i++)
                {
                    if (R.DayRoll(town[i], day) >= share || why.NextDouble() < c.NotFree + c.NoTrip)
                        continue;
                    double roll = R.HourRoll(town[i], day), from = Math.Max(R.FirstHour, wakes[i]);
                    departs.Add(lastHour == R.LastHour ? R.DepartHour(roll, wakes[i]) : from + (lastHour - from) * roll);
                }
                departs.Sort();
                int sent = 0;
                foreach (double hour in departs)
                {
                    if (sent + c.Others * (hour - R.FirstHour) < c.Room && sent < sentRoom * c.Room)
                        sent++;
                }
                sum += sent;
            }
            return sum / 30.0;
        }

        private static void Measured()
        {
            foreach (City c in Cities)
            {
                double before = SentOf(c, 0.20, 0.45, 1.0, 10.0);
                Check(Math.Abs(before - c.Sent) < c.Sent * 0.08, "PD-9", $"{c.Name}: with the rules of the measured day {before:F0} set out, measured {c.Sent}");
                double sent = SentOf(c, R.DayShare, R.PlanRoomShare, R.RoomShare, R.LastHour), ski = sent * c.Arrive / c.People;
                Check(ski > 0.075 && ski < 0.115, "PD-9", $"{c.Name}: {sent:F0} of {c.People} set out and {ski:P1} ski, expected about one in ten");
                Check(sent <= R.RoomShare * c.Room, "PD-9", $"{c.Name}: {sent:F0} holders set out, more than their part of the room for {c.Room}");
            }
        }

        private static void Deadline()
        {
            uint day = SkiDayRules.TicksPerDay;
            Check(R.LeisureDeadline(1000, 0.25f, 0.875f, float.NaN) == 1000 + day * 5 / 8, "PD-8", "06:00, bed at 21:00: fifteen hours");
            Check(R.LeisureDeadline(1000, 0.25f, 0.875f, 0.5f) == 1000 + day / 4, "PD-8", "work at 12:00 comes first");
            Check(R.LeisureDeadline(1000, 0.25f, 0.125f, float.NaN) == 1000 + day * 7 / 8, "PD-8", "a night owl's bedtime at 03:00 is tomorrow");
        }
    }
}
