// The departure board of the Ski Bus Station: what the digits show, when they change, where they sit, and the next bus home.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using SkiResortMod.Systems;
using Board = SkiResortMod.Systems.SkiBusBoard;
using Fleet = SkiResortMod.Systems.SkiBusFleetRules;
using Plan = SkiResortMod.Systems.SkiBusPlanRules;
using Rides = SkiResortMod.Systems.SkiBusRideRules;
using Station = SkiResortMod.Systems.SkiBusStationPlan;

namespace ResortBatch
{
    public static class SkiBusBoardTests
    {
        private const string W = "bus board";

        public static void Run(Func<bool, string, string, bool> check)
        {
            check(Text(405, 49) == "0645 49" && Text(0, 80) == "0000 80" && Text(1435, 7) == "2355 _7" && Text(600, 0) == "1000 _0" && Text(600, 250) == "1000 99" && Text(600, -3) == "1000 _0" &&
                  Text(-1, 80) == "____ __", W, "the digits: " + Text(405, 49) + ", " + Text(1435, 7) + ", " + Text(-1, 80));

            var shown = new Board.Shown();
            bool Take(double at, int seats, double hour) => shown.Take(new Board.Next { Hour = at, Seats = seats }, hour);
            check(Take(6.75, 80, 5.0) && !Take(6.76, 80, 5.01) && !Take(6.75, 60, 5.1) && shown.Seats == 80, W, "the same bus: new seats wait a quarter of an hour");
            check(Take(6.75, 60, 5.25) && shown.Seats == 60 && Take(6.75, 0, 5.3) && shown.Seats == 0, W, "then they show, and a full bus shows at once");
            check(Take(8.5, 80, 5.31) && shown.Minute == 510 && shown.Seats == 80 && Take(-1.0, 80, 5.32) && !Take(-1.0, 3, 5.33) && shown.Minute == -1, W, "another bus, or none, shows at once");
            check(Take(6.5, 80, 23.9) && Take(6.5, 70, 0.1), W, "midnight does not hold the seats back");
            check(new Board.Shown().Take(new Board.Next { Hour = -1.0 }, 12.0), W, "after a load a board without a bus is cleared once");
            check(Math.Abs(Board.NoSooner(17.02) - 17.0 - 5.0 / 60.0) < 1e-9 && Board.NoSooner(17.0 + 1e-6) == 17.0 && Board.NoSooner(16.99) == 17.0, W, "the hour home is never rounded down");

            Town(check);
            NextHome(check);
            Named(check);
            CourseOfDay(check);
            Days(check);
            Places(check);
        }

        private static void Town(Func<bool, string, string, bool> check)
        {
            check(Math.Abs(Board.NoLater(5.99) - 5.0 - 55.0 / 60.0) < 1e-9 && Board.NoLater(6.0) == 6.0 && Board.NoLater(6.0 - 1e-6) == 6.0, W, "the hour in town is never rounded up");
            Rides.RideTimes t = Rides.FromRoad(1.5 * Rides.DriveSecondsPerHour);
            Rides.Day d = Rides.DayOf(true, 9.0, 21.0, t, true);
            double by = Board.NoLater(Rides.LatestLeave(d, t, d.FirstLeave)), stands = 20.0;
            var kept = new Board.Kept();
            Plan.Offer loads = default;
            // one bus at the stop, since the hour `stands`. A stand without a guest starts again
            double Up(double hour, bool ranUp, Rides.People people, int aboard = 0)
            {
                people.Seats = 80;
                people.Named = kept.For(hour, 7);
                var bus = new Fleet.Bus { Where = Plan.At.Stop, Able = true, Loads = true, HasPlace = true, CanStand = true, Up = aboard, Stood = hour - stands + (hour < stands ? 24.0 : 0.0) };
                Rides.Order order = Fleet.Decide(d, t, hour, ranUp, people, default, All(bus), 0, true, out bool parks);
                if (parks)
                    stands = hour;
                bus.Stood = hour - stands + (hour < stands ? 24.0 : 0.0);
                loads = Plan.OfferOf(d, t, hour, Plan.At.Stop, hour - bus.Stood, 0.0, 0.0, 80);
                Plan.Offer offer = loads;
                double shows = Fleet.NextUp(d, t, hour, ranUp, people, All(bus), 0, 7, 0, ref offer, ref loads, ref kept).Hour;
                check(offer.Latest == loads.Latest && (order != Rides.Order.Go || people.Waiting + people.Coming + aboard > 0), W, $"{Rides.Clock(hour)}: the people are told the hour of the board, and no bus leaves without one");
                return shows;
            }
            bool Is(double got, double want) => Math.Abs(got - want) < 1e-6;
            Rides.People Coming(params double[] hours) => new Rides.People { Coming = hours.Length, Comes = hours };
            bool steady = Is(Up(23.0, true, default), 24.0 + by);
            for (double hour = 0.05; hour < by; hour += 0.05)
                steady &= Is(Up(hour, false, default), by);
            check(steady, W, $"in town: the first bus has one hour from the evening before, {Rides.Clock(by)}, also while it waits for its first guest");
            check(Up(by + 0.1, false, default) < 0.0 && Up(by + 1.0, false, default) < 0.0, W, "nobody has come by then: no run is planned, the board is dark");
            double at = by + 1.5, named = Up(at, false, Coming(0.4));
            check(Is(named, Board.NoLater(Rides.LatestLeave(d, t, by + 1.0 + Rides.MinStand))), W, $"the first guest sets out at {Rides.Clock(at)}: the bus leaves by {Rides.Clock(named)}");
            check(Is(Up(at + 0.5, false, Coming(0.1, 0.9), 1), named) && Is(Up(named + 0.12, false, Coming(0.08), 30), named), W, "that hour stays while people come, and in the quarter of an hour in which the bus waits for the last one");
            check(loads.Latest < named + 0.12 && !loads.Runs, W, "nobody else is told then that he can still catch it");
            // the first guest comes shortly before the hour of the first bus
            kept = default;
            stands = 20.0;
            Up(1.0, false, default);
            Up(by - 0.6, false, default);
            check(Is(Up(by - 0.55, false, Coming(0.3)), by) && Is(Up(by - 0.2, false, new Rides.People { Coming = 1, Comes = new[] { 1.0 } }, 1), by) && loads.Latest < by + 0.1, W, "a first guest who comes late does not move the hour");
            Plan.Offer second = Plan.OfferOf(d, t, 7.0, Plan.At.Stop, 6.0, 0.0, 0.0, 80), same = second;
            Board.Kept fresh = default;
            var empty = new Fleet.Bus { Where = Plan.At.Stop, Able = true, Loads = true, Stood = 1.0 };
            check(Fleet.NextUp(d, t, 7.0, true, Coming(0.2), All(empty), 0, 7, 0, ref same, ref second, ref fresh, 10).Seats == 10 && second.Seats == 80, W,
                "70 guests are at the hill and one load goes home in the evening: the empty bus shows 10 free seats, not 80");
            check(Fleet.NextUp(default, t, 6.0, false, default, All(), -1, 0, -1, ref loads, ref loads, ref kept).Hour < 0.0, W, "no bus today: dark");

            // the only bus comes home in a traffic jam from 23:00 on. Its pace swings between a free road and a standstill, the rest of the road barely changes
            int NightChanges(double rest, double until, out double last)
            {
                kept = default;
                int changes = -1;
                last = -99.0;
                for (int i = 0; i < 60 * until; i++)
                {
                    double hour = i / 60.0, pace = i % 7 < 3 ? 0.0 : i % 7 < 5 ? 6.0 : 40.0, left = rest + 0.1 * Math.Sin(i);
                    Plan.Offer offer = Plan.OfferOf(d, t, hour, Plan.At.Down, hour - 6.0, left, pace, 80), none = default;
                    var bus = new Fleet.Bus { Where = Plan.At.Down, Able = true, Rest = left, Stood = 6.0 };
                    double shows = Fleet.NextUp(d, t, hour, false, new Rides.People { Seats = 80 }, All(bus), -1, 0, 0, ref offer, ref none, ref kept).Hour;
                    check(shows < 0.0 || shows + Board.StepMin / 60.0 + 1e-6 >= hour, W, $"{Rides.Clock(hour)}: the board has no hour that is over: {Rides.Clock(shows)}");
                    changes += Board.MinuteOf(shows) != Board.MinuteOf(last) ? 1 : 0;
                    last = shows;
                }
                return changes;
            }
            int near = NightChanges(1.0, 4.0, out double atFour), far = NightChanges(3.5, 5.0, out double atFive);
            check(near == 0 && Is(atFour, by), W, $"a bus in a traffic jam at night, an hour from home: the board keeps {Rides.Clock(by)} ({near} changes)");
            check(far <= 4 && atFive >= 5.0 + 3.0, W, $"it is too far away for the hour of the plan: the board follows in steps of half an hour ({far} changes, {Rides.Clock(atFive)} at 05:00)");

            // a stop that works has the verdict NoBusRun, never None: a board that asks for None stays dark
            string file = Path.Combine("mod", "SkiResortMod", "Systems", "SkiCoachSystem.Desk.cs");
            check(File.Exists(file) && !File.ReadAllText(file).Contains("LodgeReject.None"), W, "the board and the card do not ask for a verdict that a bus stop never has");
        }

        private static string Text(int minute, int seats)
        {
            var d = new int[Board.Fields];
            Board.Digits(minute, seats, d);
            string s = "";
            for (int i = 0; i < d.Length; i++)
                s += (i == 4 ? " " : "") + (d[i] < 0 ? "_" : d[i].ToString(CultureInfo.InvariantCulture));
            return s;
        }

        private static Rides.Home Of(int ready, int waiting, double longest, params double[] ends)
        {
            var home = new Rides.Home { Ready = ready, Waiting = waiting, Skiing = ends.Length, Seats = 80, Longest = longest, Ends = ends };
            foreach (double end in ends)
            {
                home.FirstIn = Rides.Sooner(home.FirstIn, end);
                home.LastIn = Math.Max(home.LastIn, end);
            }
            return home;
        }

        /// <summary>So many days that end one after the other.</summary>
        private static double[] Ends(int guests, double first, double last)
        {
            var ends = new double[guests];
            for (int i = 0; i < guests; i++)
                ends[i] = guests == 1 ? first : first + (last - first) * i / (guests - 1);
            return ends;
        }

        private static Fleet.Bus Hill(int aboard = 0, bool loads = true) =>
            new Fleet.Bus { Where = Plan.At.Hill, Able = true, Loads = loads, HasPlace = true, CanStand = true, Stood = 1.0, Home = aboard };

        private static List<Fleet.Bus> All(params Fleet.Bus[] buses) => new List<Fleet.Bus>(buses);

        /// <summary>The hour at which the next bus home plans to leave. Rides: 1.5 h in the morning, 3 h later, 6 h home.</summary>
        private static void NextHome(Func<bool, string, string, bool> check)
        {
            Rides.RideTimes t = Rides.FromRoad(1.5 * Rides.DriveSecondsPerHour);
            Rides.Day d = Rides.DayOf(true, 9.0, 21.0, t, true);
            double At(double hour, Rides.Home home, int loader, params Fleet.Bus[] buses) => Fleet.NextHome(d, t, hour, home, buses, loader).Hour;
            bool Is(double got, double want) => Math.Abs(got - want) < 1e-6;
            var up = new Fleet.Bus { Where = Plan.At.Up, Able = true, Stood = 1.0, Up = 20 };
            check(At(6.0, Of(0, 0, 0.0), 0, Hill()) < 0.0 && At(16.0, Of(0, 0, 0.0), -1) < 0.0 && At(7.0, Of(0, 0, 0.0), -1, up) < 0.0, W, "no guest at the hill: no ride home is planned, the board is dark");
            check(At(12.0, Of(0, 0, 0.0, 0.0, 0.0), 0, Hill()) < 0.0 && Is(At(12.0, Of(0, 0, 0.0, 0.0, 1.0, 2.0), 0, Hill(), Hill(0, false)), 14.0), W,
                "the planned hours of all guests are over and none is ready: nobody can tell. Else the next plan counts");
            double[] plans = Ends(30, 3.0, 5.0);
            check(Is(At(12.0, Of(0, 0, 0.0, plans), 0, Hill()), 18.0) && Is(At(12.0, Of(0, 0, 0.0, Ends(30, 3.0, 12.0)), 0, Hill()), 23.0), W,
                "the last ride home: when the last guest is ready, at most 8 hours after the first one");
            check(Is(At(12.0, Of(0, 0, 0.0, plans), 0, Hill(), Hill(0, false)), 16.0) && Is(At(12.0, Of(3, 0, 0.5, plans), 0, Hill(3), Hill(0, false)), 12.5), W, "another bus takes the rest: an hour after the first guest");
            double some = At(12.0, Of(0, 0, 0.0, Ends(90, 1.1, 10.0)), 0, Hill(), Hill(0, false));
            check(Is(some, 15.0) && Is(At(12.0, Of(0, 0, 0.0, Ends(70, 1.1, 8.0)), 0, Hill(), up), 15.0), W,
                $"90 guests and one other bus: when 10 of them are ready, at {Rides.Clock(some)}. The same with 70 guests and 20 more on their way up");
            Board.Next all = Fleet.NextHome(d, t, 17.0, Of(25, 5, 2.0), All(Hill(20)), 0);
            check(all.Hour == 17.0 && all.Seats == 55 && Is(At(17.0, Of(80, 0, 0.2, plans), 0, Hill(80)), 17.0), W, "all are ready, or the bus is full: now");
            Fleet.Bus fresh = Hill(5);
            fresh.Stood = 0.05;
            check(Is(At(17.0, Of(5, 0, 2.0), 0, fresh), 17.25), W, "a bus that has just come stands a quarter of an hour first");
            up.Up = 0;
            Board.Next comes = Fleet.NextHome(d, t, 17.0, Of(5, 5, 0.0), All(up), -1);
            check(Is(comes.Hour, 19.25) && comes.Seats == 75, W, "no bus at the hill: the one that comes up");
            up.Stood = 3.5;
            check(At(17.0, Of(5, 5, 0.0), -1, up) < 0.0, W, "it is late: nobody can tell, the board is dark");
            var town = new Fleet.Bus { Where = Plan.At.Stop, Able = true, Stood = 1.0 };
            check(Is(At(17.0, Of(5, 5, 0.0), -1, town, new Fleet.Bus { Where = Plan.At.Down, Able = true, Rest = 0.5, Stood = 1.0 }), 20.5) && Is(At(17.0, Of(5, 5, 0.0), -1, up, town), 20.5), W,
                "or the one that can be there first from the town");
            double Early(double from) => Fleet.NextHome(d, t, 5.0, Of(0, 0, 0.0, 10.0), All(town), -1, up: from).Hour;
            check(Is(Early(-1.0), 18.5) && Is(Early(6.5), 16.0) && Is(Early(30.0), 18.5) && Is(Early(4.0), 18.5), W,
                "a guest is at the hill before the first bus: that bus, which leaves the town at 06:30, takes them home at 16:00. The run of tomorrow does not count");

            // a guest waits at the hill at 05:30, two buses stand in town, and the first one leaves at 08:00
            Fleet.Bus first = town, second = town;
            first.Loads = first.HasPlace = second.HasPlace = true;
            double Waits(int coming, double from) => Fleet.NextHome(d, t, 5.5, Of(1, 0, 0.0), All(first, second), -1, new Rides.People { Seats = 80, Coming = coming }, from).Hour;
            check(Is(Waits(155, 8.0), 9.75) && Is(Waits(20, 8.0), 7.5) && Is(Waits(0, -1.0), 7.5), W,
                $"the second bus keeps the seats of people on the way: he goes home with the first one, at {Rides.Clock(Waits(155, 8.0))}. With seats to spare it comes for him, at {Rides.Clock(Waits(20, 8.0))}");

            // the hour on the board, at the bus
            var people = new Rides.People { Seats = 80 };
            Rides.Order Does(double held, Rides.Home home, params Fleet.Bus[] buses)
            {
                home.Held = Math.Max(0.0, held);
                home.Due = held <= 0.0;
                return Fleet.Decide(d, t, 16.4, true, people, home, buses, 0, true, out _);
            }
            Rides.Home three = Of(20, 0, 2.0, 1.0, 1.0, 1.0), last = Of(20, 0, Rides.MostHomeWait + Rides.LastHomeHold, 1.0);
            check(Does(0.5, three, Hill(20), Hill(0, false)) == Rides.Order.Hold && Does(0.0, three, Hill(20), Hill(0, false)) == Rides.Order.Go && Does(0.0, Of(20, 0, 0.1, 1.0), Hill(20), Hill(0, false)) == Rides.Order.Go, W,
                "the bus leaves at the hour on the board, also when its first guest has come late");
            check(Does(0.5, Of(20, 0, 0.1), Hill(20)) == Rides.Order.Go && Does(0.5, Of(80, 0, 0.1, 1.0), Hill(80), Hill(0, false)) == Rides.Order.Go && Does(0.5, last, Hill(20)) == Rides.Order.Go, W,
                "before it with all its guests, when it is full, and with a guest who has waited 8 hours and a half");
            Fleet.Bus wreck = town;
            wreck.Able = false;
            check(Does(0.0, three, Hill(20)) == Rides.Order.Hold && Does(0.0, three, Hill(20), wreck) == Rides.Order.Hold && Does(0.0, three, Hill(20), town) == Rides.Order.Go && Does(0.5, three, Hill(20), town) == Rides.Order.Hold, W,
                "it never leaves guests behind whom no other bus can fetch in time");
            Rides.Home called = Of(5, 0, 3.5, 2.0);
            called.Held = 2.0;
            check(Rides.CallsAll(d, t, 16.4, called), W, "the last call does not wait for the hour on the board");
            Rides.Home eighty = Of(80, 1, 0.5, Ends(20, 1.0, 2.0));
            eighty.Held = 1.0;
            check(Station.Boards(d, t, 16.0, 1.0, 79, eighty) && !Station.Boards(d, t, 16.0, 1.0, 80, eighty), W, "with one free seat the last guest may still set out from the lodge");
            int runs = 0;
            for (double way = 0.1; way < 4.0; way += 0.1)
                for (double closes = 12.0; closes <= 24.0; closes += 1.0)
                    for (double hour = Rides.HomeFrom; hour < 24.0; hour += 0.25)
                        runs += Rides.Worth(Rides.DayOf(true, 6.0, closes, Rides.FromRoad(way * Rides.DriveSecondsPerHour), true), Rides.FromRoad(way * Rides.DriveSecondsPerHour), hour) ? 1 : 0;
            check(runs == 0, W, $"from 14:00 on no bus leaves the hill for people in town: {runs}");
        }

        private static void Named(Func<bool, string, string, bool> check)
        {
            var kept = new Board.Kept();
            double Say(double at, double hour, int bus = 7, bool ready = true) => kept.Say(new Board.Next { Hour = at, Seats = 80 }, hour, bus, ready).Hour;
            bool Is(double got, double want) => Math.Abs(got - want) < 1e-6;
            check(Is(Say(17.5, 15.0), 17.5) && Is(Say(18.0, 15.1), 17.5) && Is(Say(-1.0, 15.1), 17.5) && Is(Say(16.0, 15.2), 16.0), W, "the hour of a bus that stands there never moves later, only earlier");
            double soon = Say(15.3, 15.3);
            check(Is(soon, 15.0 + 50.0 / 60.0) && Is(Say(15.3, 15.6), soon), W, "and to no hour in less than half an hour");
            check(Is(kept.Left(15.6, 7, out bool due), soon - 15.6) && !due && kept.Left(15.9, 7, out due) == 0.0 && due && kept.Left(15.6, 8, out due) == 0.0 && !due, W, "the hours that are left, for this bus only");
            check(Is(Say(18.0, 15.9), soon) && Is(Say(18.0, 16.0, 7, false), 18.0) && Is(Say(19.0, 16.1, 8), 19.0) && new Board.Kept().Left(12.0, 7, out due) == 0.0 && !due, W,
                "it stays when the bus is late. Another bus has another hour, and so has one without a guest");
            Say(25.0, 23.9, 9);
            check(Is(Say(3.0, 0.1, 9), 1.0) && Is(kept.Left(0.2, 9, out due), 0.8), W, "over midnight");
            Say(23.75, 23.7, 10);
            check(Is(kept.Left(0.1, 10, out due), 0.0) && due && Is(Say(-1.0, 0.0, 10), 23.75) && Say(-1.0, 0.02, 10) < 0.0 && kept.Left(0.03, 10, out due) == 0.0 && !due, W, "an hour before midnight that has passed stays for a quarter of an hour, then the board shows the plan of now: none");
            Board.Next First(double a, bool stands, double b, bool other) => Board.Next.First(new Board.Next { Hour = a, Stands = stands, Seats = 1 }, new Board.Next { Hour = b, Stands = other, Seats = 2 });
            check(First(17.0, true, 16.0, false).Seats == 1 && First(16.0, false, 17.0, true).Seats == 2 && First(17.0, true, 16.0, true).Seats == 2 && First(17.0, false, 16.0, false).Seats == 2, W,
                "two stops with one drop-off: the bus that stands there comes before a guess, of the same kind the first one");
            Board.Hill hill = Board.Hill.None;
            check(hill.Stops == 0 && !hill.Runs && hill.LastBus < 0.0 && hill.Next.Hour < 0.0, W, "a drop-off without a stop has no bus home");
            hill.Add(new Board.Next { Hour = -1.0 }, true, 18.0);
            hill.Add(new Board.Next { Hour = 16.0, Seats = 7 }, true, 21.0);
            hill.Add(new Board.Next { Hour = 17.0, Stands = true, Seats = 9 }, false, 23.0);
            hill.Add(new Board.Next { Hour = -1.0 }, true, 19.0);
            check(hill.Runs && Is(hill.LastBus, 21.0) && hill.Next.Seats == 9, W, "a drop-off has the next bus home of all its stops, and the latest last bus of those that run");
            check(First(-1.0, true, 16.0, false).Seats == 2 && First(16.0, false, -1.0, true).Seats == 1 && First(-1.0, false, -1.0, true).Hour < 0.0, W, "a bus without an hour does not hide the other one");
            check(Is(Say(16.0, 12.0, 0), 16.0) && Is(Say(16.2, 12.1, 0), 16.0) && Is(Say(16.5, 12.2, 0), 16.5) && kept.Left(17.0, 0, out due) == 0.0 && !due && Say(-1.0, 12.3, 0) < 0.0, W,
                "with no bus there it is a guess: small changes do not show, and no bus is bound to it");
        }

        /// <summary>A day at the hill as in the game. One guest is ready at 11:30, and one bus stands there. At 12:51 the next bus comes with 75 people. While they get off they need a ride
        /// home too: the other bus has no seat for all, so the hour on the board stays. EngineNotes/SkiCoachSystem.md.</summary>
        private static void CourseOfDay(Func<bool, string, string, bool> check)
        {
            const double came = 12.85, off = 0.05, step = 0.01;
            var t = new Rides.RideTimes { UpMorning = 5.2, UpLater = 6.7, DownMorning = 4.6, DownLater = 5.8, Home = 11.6, Night = 5.8 };
            Rides.Day d = Rides.DayOf(true, 9.0, 22.0, t, true);
            var random = new Random(475);
            var guests = new List<HillGuest>();
            void Come(int people, double from)
            {
                for (int i = 0; i < people; i++)
                {
                    double plan = 16.5 + 4.0 * random.NextDouble();
                    guests.Add(new HillGuest { From = from, Plan = plan, End = plan + 0.5 });
                }
            }
            Come(76, 11.0);
            var kept = new Board.Kept();
            double shown = -1.0, past = 0.0, called = 0.0, left = 0.0, first = 0.0, least = 99.0;
            int took = 0, moved = 0;
            bool there = false;
            for (double hour = 12.0; left == 0.0 && hour < 24.0; hour += step)
            {
                if (!there && hour >= came + off)
                {
                    there = true;
                    Come(75, hour);
                }
                int ready = 1;
                var ends = new List<double>();
                foreach (HillGuest g in guests)
                {
                    ready += hour >= g.End ? 1 : 0;
                    if (hour < g.End)
                        ends.Add(Math.Max(0.0, (g.Called > 0.0 ? g.Called + Rides.CallHold - Rides.EndsWithin : g.Plan) - hour));
                }
                Rides.Home home = Of(ready, Math.Max(0, ready - 80), hour - 11.5, ends.ToArray());
                Fleet.Bus its = Hill(Math.Min(80, ready)), other = Hill(0, false), town = new Fleet.Bus { Where = Plan.At.Down, Able = true, Stood = hour - 11.18, Rest = Math.Max(0.0, 17.0 - hour) };
                other.Where = hour < came ? Plan.At.Up : Plan.At.Hill;
                other.Stood = hour < came ? hour - 7.17 : hour - came;
                other.Up = there ? 0 : 75;
                List<Fleet.Bus> buses = All(its, other, town);
                double says = kept.Say(Fleet.NextHome(d, t, hour, home, buses, 0), hour, 1, true).Hour;
                home.Held = kept.Left(hour, 1, out home.Due);
                first = first == 0.0 ? says : first;
                least = Math.Min(least, says);
                past = Math.Max(past, says >= 0.0 ? hour - says : 0.0);
                moved += shown >= 0.0 && says > shown ? 1 : 0;
                shown = says;
                if (called == 0.0 && Fleet.CallsAll(d, t, hour, home, buses, 0))
                {
                    called = hour;
                    foreach (HillGuest g in guests)
                        if (hour < g.End)
                        {
                            g.Called = hour;
                            g.End = Math.Min(g.End, hour + 0.3 + 2.0 * random.NextDouble());
                        }
                }
                if (Fleet.Decide(d, t, hour, true, new Rides.People { Seats = 80 }, home, buses, 0, true, out _) == Rides.Order.Go)
                    (left, took) = (hour, its.Home);
            }
            check(least > came + 1.0 && past <= Board.Kept.Past + 0.02 && moved == 0 && called > 0.0 && left > 0.0 && took >= 60, W,
                $"the day of r475: the board names {Rides.Clock(first)}, never an hour before {Rides.Clock(least)}, the last call is at {Rides.Clock(called)}, and the bus leaves at {Rides.Clock(left)} with {took}. No hour stays longer than {past * 60.0:F0} minutes after it has passed");
        }

        private sealed class HillBus
        {
            public Plan.At Where = Plan.At.Hill;
            public int Up, Home, Bring;
            public double Since, Arrives, OffBy;
        }

        private sealed class HillGuest
        {
            public double From, Plan, End, Ready, Called = -1.0;
            public int State;   // 0 skis, 1 waits, 2 in a bus, 3 at home
            public HillBus In;
        }

        private struct Sum
        {
            public int Rides, Guests, Own, Named, Later, Early, Late, Over, Stuck;
            public double Wait, LateHours;
        }

        /// <summary>Whole days at the hill, with 1 to 3 buses that come back for the rest. Guests end their day up to an hour after its planned end, one in five long before.
        /// More guests come up, and a bus drives away for people in town. The same days without a board show what the board costs.</summary>
        private static void Days(Func<bool, string, string, bool> check)
        {
            const int days = 1500;
            foreach (double far in new[] { 3.0, 1.5, 0.7 })
            {
                Sum with = default, without = default;
                for (int i = 0; i < days; i++)
                {
                    HillDay(new Random(4311 + i), far, true, ref with);
                    HillDay(new Random(4311 + i), far, false, ref without);
                }
                check(with.Named > days && with.Later == 0 && with.Early == 0 && with.Over == 0, W,
                    $"{days} days, rides of up to {far + 0.3:F1} h: {with.Named} hours are named for a bus at the hill, {with.Later} move later, {with.Early} buses leave before with a free seat and without all");
                check(with.Stuck == 0, W, $"an hour that has passed stays no longer than a quarter of an hour, {with.Stuck} times longer");
                check(with.Late <= with.Rides / 10, W, $"{with.Late} of {with.Rides} buses leave more than 8 minutes after it, {with.LateHours / Math.Max(1, with.Late):F1} hours on average: the bus for the other guests has gone, or more guests have come");
                check(Math.Abs(with.Rides - without.Rides) <= without.Rides / 50 && with.Guests >= without.Guests * 0.99 && with.Own <= without.Own + without.Guests / 200 && with.Wait / with.Guests <= without.Wait / without.Guests + 0.1, W,
                    $"the board costs nothing: {with.Rides} rides home with {with.Guests} guests after {with.Wait / with.Guests:F2} h, {with.Own} went their own way. Without it {without.Rides}, {without.Guests}, {without.Wait / without.Guests:F2} h, {without.Own}");
            }
        }

        private static void HillDay(Random random, double far, bool board, ref Sum sum)
        {
            const int seats = 80;
            const double step = 0.02;
            Rides.RideTimes t = Rides.FromRoad((0.3 + random.NextDouble() * far) * Rides.DriveSecondsPerHour);
            Rides.Day d = Rides.DayOf(true, 9.0, random.Next(2) == 0 ? 16.5 : 21.0, t, true);
            var guests = new List<HillGuest>();
            void Come(int people, double from)
            {
                for (int i = 0; i < people; i++)
                {
                    double plan = Math.Max(from, Math.Min(d.LastBus - 1.0, from + 2.0 + 8.0 * random.NextDouble()));
                    double end = random.Next(5) == 0 ? from + 0.5 + random.NextDouble() * (plan - from) : plan + 0.9 * random.NextDouble();
                    guests.Add(new HillGuest { From = from, Plan = plan, End = end });
                }
            }
            var cars = new List<HillBus>();
            var order = new List<int>();
            for (int i = random.Next(3); i >= 0; i--)
            {
                Come(2 + random.Next(74), 8.0 + 2.0 * random.NextDouble());
                order.Add(cars.Count);
                cars.Add(new HillBus { Since = 8.0 });
            }
            double together = random.Next(7) == 0 ? 11.0 + 8.0 * random.NextDouble() : 48.0;   // everybody ends the day at this hour
            foreach (HillGuest g in guests)
                g.End = Math.Min(g.End, Math.Max(together, g.From + 0.1));
            double asks = random.Next(2) == 0 ? 9.5 + 3.0 * random.NextDouble() : 48.0;   // people in town want one more run
            int more = random.Next(70), was = -1;
            var kept = new Board.Kept();
            double loads = 0.0, named = -1.0;
            for (double hour = 8.0; hour < 32.0; hour += step)
            {
                foreach (HillBus c in cars)
                {
                    if (c.Where == Plan.At.Hill && c.Up > 0 && hour >= c.OffBy)
                    {
                        Come(c.Up, hour);
                        c.Up = 0;
                    }
                    if (c.Where != Plan.At.Up && c.Where != Plan.At.Down || hour < c.Arrives)
                        continue;
                    c.OffBy = hour + 0.05;   // until then its people are neither on their way nor at the hill
                    c.Up = c.Where == Plan.At.Up ? c.Up : 0;
                    c.Home = 0;
                    c.Where = c.Where == Plan.At.Up ? Plan.At.Hill : Plan.At.Stop;
                    c.Since = hour;
                }
                // the guests
                var home = new Rides.Home { Seats = seats };
                var ends = new List<double>();
                foreach (HillGuest g in guests)
                {
                    if (g.State == 3 || hour < g.From)
                        continue;
                    if (g.State == 0 && hour >= g.End)
                    {
                        g.State = 1;
                        g.Ready = hour;
                    }
                    if (g.State == 1 && hour - g.Ready >= Rides.MostHomeWait)
                    {
                        g.State = 3;
                        sum.Own++;
                        continue;
                    }
                    if (g.State == 0 && (g.Called < 0.0 || hour - g.Called < Rides.CallHold))
                        ends.Add(Math.Max(0.0, g.Called >= 0.0 ? g.Called + Rides.CallHold - Rides.EndsWithin - hour : g.Plan - hour));
                    if (g.State != 1 && !(g.State == 2 && g.In.Where == Plan.At.Hill))
                        continue;
                    home.Ready++;
                    home.Waiting += g.State == 1 ? 1 : 0;
                    home.Longest = Math.Max(home.Longest, hour - g.Ready);
                }
                home.Ends = ends;
                home.Skiing = ends.Count;
                foreach (double end in ends)
                {
                    home.FirstIn = Rides.Sooner(home.FirstIn, end);
                    home.LastIn = Math.Max(home.LastIn, end);
                }
                // the bus that takes them
                var buses = new List<Fleet.Bus>();
                foreach (HillBus c in cars)
                    buses.Add(new Fleet.Bus
                    {
                        Where = c.Where, Able = true, HasPlace = true, CanStand = true, Up = c.Up, Home = c.Home, Stood = hour - c.Since,
                        Rest = c.Where == Plan.At.Down ? Math.Max(0.0, c.Arrives - hour) : 0.0,
                    });
                int loader = Fleet.Loader(buses, order, Plan.At.Hill);
                if (loader != was)
                {
                    loads = hour;
                    named = -1.0;
                    was = loader;
                }
                HillBus its = loader >= 0 ? cars[loader] : null;
                foreach (HillGuest g in guests)
                    if (its != null && g.State == 1 && its.Home < seats)
                    {
                        g.State = 2;
                        g.In = its;
                        its.Home++;
                        home.Waiting--;
                    }
                if (its != null)
                {
                    Fleet.Bus b = buses[loader];
                    b.Loads = true;
                    b.Stood = hour - loads;
                    b.Home = its.Home;
                    buses[loader] = b;
                }
                Board.Next next = Fleet.NextHome(d, t, hour, home, buses, loader);
                if (board)
                {
                    next = kept.Say(next, hour, loader + 1, home.Ready > 0);
                    home.Held = kept.Left(hour, loader + 1, out home.Due);
                }
                if (its != null)
                {
                    sum.Named += named < 0.0 && next.Hour >= 0.0 ? 1 : 0;
                    sum.Later += named >= 0.0 && next.Hour > named + 1e-6 && (named > hour || home.Ready > 0 && hour - named <= Board.Kept.Past) ? 1 : 0;
                    named = next.Hour;
                    sum.Stuck += named >= 0.0 && hour - named > Board.Kept.Past + step ? 1 : 0;
                }
                if (Fleet.CallsAll(d, t, hour, home, buses, loader))
                    foreach (HillGuest g in guests)
                        if (g.State == 0 && g.Called < 0.0 && hour - g.From >= SkiDayRules.MinStayHours)
                        {
                            g.Called = hour;
                            g.End = Math.Min(g.End, hour + 0.3 + 3.5 * random.NextDouble() * random.NextDouble());
                        }
                if (its != null && its.Home > 0 && Fleet.Decide(d, t, hour, true, new Rides.People { Seats = seats }, home, buses, loader, true, out _) == Rides.Order.Go)
                {
                    sum.Rides++;
                    sum.Guests += its.Home;
                    sum.Over += its.Home > seats ? 1 : 0;
                    foreach (HillGuest g in guests)
                    {
                        if (g.State != 2 || g.In != its)
                            continue;
                        g.State = 3;
                        sum.Wait += hour - g.Ready;
                    }
                    bool late = named >= 0.0 && hour > named + 0.14;
                    sum.Late += late ? 1 : 0;
                    sum.LateHours += late ? hour - named : 0.0;
                    sum.Early += named > hour + step && its.Home < seats && home.Skiing > 0 && home.Longest < Rides.MostHomeWait ? 1 : 0;
                    its.Where = Plan.At.Down;
                    its.Since = hour;
                    its.Arrives = hour + t.Down(hour) * (0.85 + 0.3 * random.NextDouble());
                    was = -1;
                }
                // the others
                if (hour >= asks)
                {
                    HillBus away = cars.Find(c => c != its && c.Where == Plan.At.Hill);
                    if (away != null)
                    {
                        asks = 48.0;
                        away.Where = Plan.At.Down;
                        away.Since = hour;
                        away.Arrives = hour + t.Down(hour);
                        away.Bring = more;
                    }
                }
                int fetch = home.Waiting - seats * cars.FindAll(c => c.Where == Plan.At.Up).Count;
                foreach (HillBus c in cars)
                    if (c.Where == Plan.At.Stop && hour - c.Since >= Rides.MinStand && (c.Bring > 0 || fetch > 0 && its == null))
                    {
                        c.Where = Plan.At.Up;
                        c.Since = hour;
                        c.Arrives = hour + t.Up(hour) * (0.85 + 0.3 * random.NextDouble());
                        c.Up = c.Bring;
                        c.Bring = 0;
                        fetch -= seats;
                    }
            }
        }

        /// <summary>The table against the model's data file.</summary>
        private static void Places(Func<bool, string, string, bool> check)
        {
            check(Board.Faces.Length == 10 && Board.PrefabName(0, 0) == "SkiNumTileT6N0" && Board.PrefabName(1, 9) == "SkiNumTileT7N9", W, "ten faces, the names of the digit prefabs");
            string file = Path.Combine("assets", "blender", "ski_bus_station.data.json");
            if (!check(File.Exists(file), W, $"{file} is not there"))
                return;
            string[] fields = { "hour 10", "hour 1", "minute 10", "minute 1", "seats 10", "seats 1" };
            int rows = 0, wrong = 0;
            foreach (Match m in Regex.Matches(File.ReadAllText(file), "\"face\": \"(\\w+)\", \"field\": \"([\\w ]+)\".*?\"at\": \\[([^\\]]+)\\], \"yaw\": (\\d+)"))
            {
                string[] at = m.Groups[3].Value.Split(',');
                double Num(int i) => double.Parse(at[i], CultureInfo.InvariantCulture);
                int field = Array.IndexOf(fields, m.Groups[2].Value), size = m.Groups[1].Value.StartsWith("pylon", StringComparison.Ordinal) ? 0 : 1, found = 0;
                foreach (Board.Face face in Board.Faces)
                {
                    face.At(Math.Max(0, field), out float x, out float y, out float z);
                    found += field >= 0 && face.Size == size && face.Yaw == int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) &&
                             Math.Abs(x - Num(0)) < 0.002 && Math.Abs(y - Num(1)) < 0.002 && Math.Abs(z - Num(2)) < 0.002 ? 1 : 0;
                }
                rows++;
                wrong += found == 1 ? 0 : 1;
            }
            check(rows == 60 && wrong == 0, W, $"{rows} digits of the model, {wrong} of them not in the table");
        }
    }
}
