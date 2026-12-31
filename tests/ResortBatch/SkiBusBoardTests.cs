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
            var due = new Board.Shown();
            bool Stands(double hour) => due.Take(new Board.Next { Hour = Board.NoLater(hour), Seats = 80, Due = true }, hour);
            check(due.Take(new Board.Next { Hour = 16.75, Seats = 80 }, 16.0) && !Stands(16.8) && !Stands(16.99) && due.Minute == 1005 && Stands(17.02) && due.Minute == 1020 && !Stands(17.2), W,
                "a bus that is due and still stands there: its hour stays for a quarter of an hour, then the clock");
            check(Board.NoLater(16.99) == 16.0 + 55.0 / 60.0 && Board.NoLater(17.0 - 1e-6) == 17.0 && Board.NoLater(-1.0) == -1.0, W, "the hour home is never rounded up");

            Town(check);
            NextHome(check);
            Places(check);
        }

        private static void Town(Func<bool, string, string, bool> check)
        {
            check(Board.LeavesAt(5.25, 5.75, 4.0, false) == 5.25 && Board.LeavesAt(5.25, 5.75, 5.5, false) == 5.75 && Board.LeavesAt(5.25, 5.75, 5.8, false) == 5.8, W,
                "in town: the hour of the card, then the hour by which the bus that loads leaves, then now");
            check(Board.LeavesAt(6.08, 6.5, 5.83, true) == 6.25 && Board.LeavesAt(6.25, 6.5, 6.0, true) == 6.25 && Board.LeavesAt(6.26, 6.5, 6.01, true) == 6.5, W,
                "a bus that waits for its first guest: the next quarter of an hour");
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

        private static void NextHome(Func<bool, string, string, bool> check)
        {
            Rides.RideTimes t = Rides.FromRoad(1.5 * Rides.DriveSecondsPerHour);
            Rides.Day d = Rides.DayOf(true, 9.0, 21.0, t, true);
            Rides.Home Of(int ready, int waiting, int skiing, double longest = 0.0, double firstIn = 0.0, double lastIn = 0.0) =>
                new Rides.Home { Ready = ready, Waiting = waiting, Skiing = skiing, Seats = 80, Longest = longest, FirstIn = firstIn, LastIn = lastIn };
            var hill = new List<Fleet.Bus> { new Fleet.Bus { Where = Plan.At.Hill, Able = true, Loads = true, HasPlace = true, CanStand = true, Stood = 1.0, Home = 20 } };
            var empty = new List<Fleet.Bus> { new Fleet.Bus { Where = Plan.At.Hill, Able = true, Loads = true, HasPlace = true, CanStand = true, Stood = 1.0 } };
            var road = new List<Fleet.Bus>();
            Rides.Day closed = Rides.DayOf(false, 9.0, 21.0, t, true);
            Board.Next none = Fleet.NextHome(d, t, 6.0, Of(0, 0, 0), empty, 0), over = Fleet.NextHome(d, t, 16.0, Of(0, 0, 0), empty, 0), shut = Fleet.NextHome(closed, t, 6.0, Of(0, 0, 0), empty, 0);
            check(none.Hour == Rides.HomeFrom && none.Seats == 80 && none.Guess && over.Hour == 24.0 + Rides.HomeFrom && over.Guess && shut.Hour < 0.0, W,
                "nobody up: the earliest hour of a ride home, today or tomorrow. A closed area: dark");
            var guests = new List<Fleet.Bus> { new Fleet.Bus { Where = Plan.At.Up, Able = true, Stood = 0.5, Up = 30 } };
            check(Fleet.NextHome(d, t, 7.0, Of(0, 0, 0), guests, -1).Hour == 11.25 && Math.Abs(Fleet.NextHome(d, t, 14.1, Of(0, 0, 0), guests, -1).Hour - 16.0 - 50.0 / 60.0) < 1e-9 &&
                  !Fleet.NextHome(d, t, 7.0, Of(0, 0, 0), guests, -1).Guess, W, "guests on the way up: three hours after they can be there, from 14:00 on as soon as they can be there");
            Board.Next saved = Fleet.NextHome(d, t, 5.75, Of(0, 0, 1, 0.0, 15.25, 15.25), empty, 0), town1 = Fleet.NextHome(d, t, 5.75, Of(0, 0, 1, 0.0, 15.25, 15.25), road, -1);
            check(saved.Hour == 11.5 && town1.Hour == 11.5 && !saved.Guess, W, "one guest of the last day who may ski until the lifts close: three hours after the first bus can be there, not 21:00");
            Board.Next skiing = Fleet.NextHome(d, t, 12.0, Of(0, 0, 30, 0.0, 3.0, 5.0), road, -1), overdue = Fleet.NextHome(d, t, 17.1, Of(0, 0, 30), empty, 0);
            check(Math.Abs(skiing.Hour - 15.0) < 1e-9 && skiing.Seats == 80 && !skiing.Guess && !skiing.Due && Math.Abs(overdue.Hour - 17.0 - 5.0 / 60.0) < 1e-9 && overdue.Due, W,
                "everybody still skis: one of them may come now, and the last call is three hours later. They are overdue: now");
            check(Math.Abs(Rides.HomeBy(d, t, 12.0, Of(0, 0, 30, 0.0, 3.0, 5.0)) - 17.0) < 1e-9 && Math.Abs(Rides.HomeBy(d, t, 12.0, Of(0, 0, 30, 0.0, 3.0, 9.0)) - 18.0) < 1e-9 &&
                  Math.Abs(Rides.HomeBy(d, t, 12.0, Of(20, 0, 70, 0.5, 1.0, 9.0)) - 13.0) < 1e-9, W, "as planned: the last guest is ready, the last call, or the bus is full");
            var two = new List<Fleet.Bus> { empty[0], new Fleet.Bus { Where = Plan.At.Hill, Able = true, HasPlace = true, CanStand = true, Stood = 1.0 } };
            check(Fleet.NextHome(d, t, 12.0, Of(0, 0, 30, 0.0, 3.0, 9.0), two, 0).Hour == 13.0 && Math.Abs(Fleet.NextHome(d, t, 14.0, Of(5, 5, 30, 0.25, 1.0, 7.0), two, 0).Hour - 14.75) < 1e-9, W,
                "with another bus for the rest: an hour after the first one is ready");
            Board.Next all = Fleet.NextHome(d, t, 17.0, Of(25, 5, 0), hill, 0), first = Fleet.NextHome(d, t, 17.0, Of(25, 5, 40, 2.0, 0.5, 1.5), hill, 0);
            check(all.Hour == 17.0 && all.Seats == 55 && first.Hour > 17.0 && first.Hour <= 18.5 && first.Hour <= d.LastBus, W, $"all are ready: now, 55 seats free. Some still ski: by {Rides.Clock(first.Hour)}");
            var up = new List<Fleet.Bus> { new Fleet.Bus { Where = Plan.At.Up, Able = true, Stood = 1.0 } };
            Board.Next comes = Fleet.NextHome(d, t, 17.0, Of(5, 5, 0), up, -1);
            check(Math.Abs(comes.Hour - (17.0 + t.Up(16.0) - 1.0 + Rides.MinStand)) < 1e-9 && comes.Seats == 75, W, "no bus at the hill: the one that comes up");
            var town = new List<Fleet.Bus> { new Fleet.Bus { Where = Plan.At.Stop, Able = true, Stood = 1.0 }, new Fleet.Bus { Where = Plan.At.Down, Able = true, Rest = 0.5, Stood = 1.0 } };
            check(Math.Abs(Fleet.NextHome(d, t, 17.0, Of(5, 5, 0), town, -1).Hour - (17.0 + t.Up(17.0) + 2.0 * Rides.MinStand)) < 1e-9, W, "or the one that can be there first from the town");

            // the bus waits for the hour on its board, but not with a guest of 8 hours, and not on the next day. A run for people in town is over by then
            var kept = new Board.Kept();
            kept.Say(new Board.Next { Hour = 17.5 }, 15.0);
            Rides.Home Held(int skiing, double longest, double hour)
            {
                Rides.Home h = Of(5, 0, skiing, longest);
                h.Held = kept.Left(hour);
                return h;
            }
            Rides.Order At(double hour, double longest) => Fleet.Decide(d, t, hour, true, new Rides.People { Seats = 80 }, Held(0, longest, hour), hill, 0, true, out _);
            Board.Next still = Fleet.NextHome(d, t, 16.4, Held(0, 1.0, 16.4), hill, 0);
            check(At(16.4, 1.0) == Rides.Order.Hold && At(17.5, 2.1) == Rides.Order.Go && At(16.4, Rides.MostHomeWait) == Rides.Order.Go && Math.Abs(still.Hour - 17.5) < 1e-9 && !still.Due && kept.Left(0.5) == 0.0 &&
                  !Rides.CallsAll(d, t, 16.4, Held(3, 3.5, 16.4)) && Rides.CallsAll(d, t, 17.5, Held(3, 3.5, 17.5)) && Rides.CallsAll(closed, t, 16.4, Held(3, 0.1, 16.4)), W, "the shown hour is kept");
            Rides.Order With(int aboard, int lodge)
            {
                Rides.Home h = Of(aboard + lodge, lodge, 20, 0.5);
                h.Held = 1.0;
                var bus = new List<Fleet.Bus> { new Fleet.Bus { Where = Plan.At.Hill, Able = true, Loads = true, HasPlace = true, CanStand = true, Stood = 1.0, Home = aboard } };
                return Fleet.Decide(d, t, 16.0, true, new Rides.People { Seats = 80 }, h, bus, 0, true, out _);
            }
            Rides.Home eighty = Of(80, 1, 20, 0.5);
            eighty.Held = 1.0;
            check(With(80, 0) == Rides.Order.Go && With(80, 5) == Rides.Order.Go && With(79, 0) == Rides.Order.Hold && With(79, 1) == Rides.Order.Hold && Station.Boards(d, t, 16.0, 1.0, 79, eighty) &&
                  !Station.Boards(d, t, 16.0, 1.0, 80, eighty), W, "a full bus does not wait for the shown hour. With one free seat it does, and the last guest may still set out from the lodge");
            int runs = 0;
            for (double way = 0.1; way < 4.0; way += 0.1)
                for (double closes = 12.0; closes <= 24.0; closes += 1.0)
                    for (double hour = Rides.HomeFrom; hour < 24.0; hour += 0.25)
                        runs += Rides.Worth(Rides.DayOf(true, 6.0, closes, Rides.FromRoad(way * Rides.DriveSecondsPerHour), true), Rides.FromRoad(way * Rides.DriveSecondsPerHour), hour) ? 1 : 0;
            check(runs == 0, W, $"from 14:00 on no bus leaves the hill for people in town: {runs}");

            // the board never says an hour after the one at which the bus leaves, and that hour never moves back while nothing else changes
            int late = 0, moved = 0;
            var random = new Random(4311);
            for (int i = 0; i < 20000; i++)
            {
                double hour = 10.0 + random.NextDouble() * 12.0, longest = random.NextDouble() * 6.0;
                double firstIn = random.NextDouble() * 4.0;
                Rides.Home h = Of(1 + random.Next(80), 0, random.Next(3) * 20, longest, firstIn, firstIn + random.NextDouble() * 4.0);
                Rides.Home later = h;
                later.Longest += 0.1;
                later.FirstIn = Math.Max(0.0, h.FirstIn - 0.1);
                later.LastIn = Math.Max(0.0, h.LastIn - 0.1);
                double by = Rides.HomeBy(d, t, hour, h), then = Rides.HomeBy(d, t, hour + 0.1, later);
                late += Rides.GoesHome(d, t, hour, h) && by > hour ? 1 : 0;
                moved += by > hour + 0.1 && then < by - 1e-9 ? 1 : 0;
            }
            check(late == 0 && moved == 0, W, $"20,000 evenings: {late} times a leaving bus shows a later hour, {moved} times the hour moved forward");
            Evenings(check);
            TwoBuses(check);
        }

        /// <summary>Whole days at the hill, with a guest who may end his day hours before his plan does, or all of them together. No look at the board from 06:00 on
        /// shows an hour after that at which a bus with free seats leaves or calls the last guests.</summary>
        private static void Evenings(Func<bool, string, string, bool> check)
        {
            var random = new Random(20291);
            int days = 0, late = 0, looks = 0;
            int waits = 0;
            double hours = 0.0, most = 0.0;
            string worst = "";
            for (int i = 0; i < 1500; i++)
            {
                Rides.RideTimes t = Rides.FromRoad((0.3 + random.NextDouble() * 3.0) * Rides.DriveSecondsPerHour);
                Rides.Day d = Rides.DayOf(true, 9.0, 22.0, t, true);
                var ends = new double[2 + random.Next(90)];
                for (int g = 0; g < ends.Length; g++)
                    ends[g] = 14.0 + random.NextDouble() * 7.0;
                var kept = new Board.Kept();
                double was = -1.0;   // the hour at which the bus would leave without a board
                double bird = random.Next(5) < 3 ? Math.Min(ends[0], 10.0 + random.NextDouble() * 8.0) : ends[0], leaves = -1.0;
                bool full = false;
                bool other = random.Next(3) == 0;
                double together = random.Next(4) == 0 ? 11.0 + random.NextDouble() * 9.0 : 24.0;   // everybody ends the day at this hour
                var buses = new List<Fleet.Bus> { new Fleet.Bus { Where = Plan.At.Hill, Able = true, Loads = true, HasPlace = true, CanStand = true } };
                if (other)
                    buses.Add(new Fleet.Bus { Where = Plan.At.Hill, Able = true, HasPlace = true, CanStand = true });
                var shown = new List<double[]>();
                for (double hour = 6.0; hour < 24.0 && leaves < 0.0; hour += 0.02)
                {
                    var h = new Rides.Home { Seats = 80, Covered = false };
                    for (int g = 0; g < ends.Length; g++)
                    {
                        double end = Math.Min(together, g == 0 ? bird : ends[g]), left = ends[g] - hour;
                        if (end <= hour)
                        {
                            h.Ready++;
                            h.Longest = Math.Max(h.Longest, hour - end);
                            continue;
                        }
                        h.FirstIn = h.Skiing == 0 ? left : Math.Min(h.FirstIn, left);
                        h.LastIn = Math.Max(h.LastIn, left);
                        h.Skiing++;
                    }
                    h.Waiting = h.Ready;
                    h.Held = kept.Left(hour);
                    Board.Next next = Fleet.NextHome(d, t, hour, h, buses, 0);
                    kept.Say(next, hour);
                    shown.Add(new[] { hour, next.Hour });
                    h.Covered = other && h.Skiing <= 80;
                    Rides.Home free = h;
                    free.Held = 0.0;
                    was = was < 0.0 && (Rides.GoesHome(d, t, hour, free) || Rides.CallsAll(d, t, hour, free)) ? hour : was;
                    leaves = Rides.GoesHome(d, t, hour, h) || Rides.CallsAll(d, t, hour, h) ? hour : leaves;
                    full = h.Ready >= h.Seats;
                }
                days += leaves > 0.0 ? 1 : 0;
                waits += leaves > was ? 1 : 0;
                hours += leaves - was;
                most = Math.Max(most, leaves - was);
                foreach (double[] at in shown)
                {
                    bool after = leaves > 0.0 && !full && at[1] > leaves + 1e-6;
                    looks++;
                    if (!after)
                        continue;
                    late++;
                    worst = $", at {Rides.Clock(at[0])} it showed {Rides.Clock(at[1])}, the bus left at {Rides.Clock(leaves)}";
                }
            }
            check(days == 1500 && late == 0, W, $"{days} days at the hill, {looks} looks: {late} with an hour after that of the bus{worst}");
            check(waits > 0 && most <= Rides.CallAfter, W, $"{waits} of these days the bus waits for the hour on its board, {hours / waits:F1} hours on average and at most {most:F1}");
        }

        /// <summary>Whole days with two buses and more guests than one of them has seats. A guest who comes by an hour that the board has named finds a seat. Only when a bus
        /// has left full before that hour, and no other one is there, he finds none.</summary>
        private static void TwoBuses(Func<bool, string, string, bool> check)
        {
            const int Seats = 80, Days = 1000;
            const double Step = 0.02;
            var random = new Random(20301);
            int late = 0, missed = 0, soldOut = 0, fullEarly = 0, second = 0, left = 0;
            string worst = "";
            var order = new List<int> { 0, 1 };
            for (int i = 0; i < Days; i++)
            {
                Rides.RideTimes t = Rides.FromRoad((0.3 + random.NextDouble() * 3.0) * Rides.DriveSecondsPerHour);
                Rides.Day d = Rides.DayOf(true, 9.0, 22.0, t, true);
                double together = random.Next(3) == 0 ? 11.0 + random.NextDouble() * 9.0 : 24.0;   // everybody ends the day at this hour
                int people = Seats + 1 + random.Next(Seats);
                double[] plan = new double[people], end = new double[people];
                for (int g = 0; g < people; g++)
                {
                    plan[g] = 14.0 + random.NextDouble() * 7.0;
                    end[g] = Math.Min(together, random.Next(5) == 0 ? Math.Min(plan[g], 10.0 + random.NextDouble() * 8.0) : plan[g]);
                }
                var seat = new int[people];   // 0: none, else the bus and 1
                bool[] gone = new bool[people], counted = new bool[people];
                var since = new[] { 6.0, 6.0 };
                var buses = new List<Fleet.Bus>();
                for (int k = 0; k < 2; k++)
                    buses.Add(new Fleet.Bus { Where = Plan.At.Hill, Able = true, HasPlace = true, CanStand = true });
                var kept = new Board.Kept();
                double named = 0.0, broken = 0.0, full = 0.0;   // the latest hour with free seats on the board, and that hour when a bus left before it
                int loaded = 0;
                bool early = false;
                for (double hour = 6.0; hour < 24.0; hour += Step)
                {
                    int loader = Fleet.Loader(buses, order, Plan.At.Hill);
                    if (loader >= 0 && loader != loaded)
                        since[loader] = hour;
                    loaded = loader >= 0 ? loader : loaded;
                    Fleet.Bus bus;
                    var home = new Rides.Home { Seats = Seats, Held = kept.Left(hour) };
                    for (int g = 0; g < people; g++)
                    {
                        if (gone[g])
                            continue;
                        if (end[g] > hour)
                        {
                            double to = Math.Max(0.0, plan[g] - hour);
                            home.FirstIn = home.Skiing == 0 ? to : Math.Min(home.FirstIn, to);
                            home.LastIn = Math.Max(home.LastIn, to);
                            home.Skiing++;
                            continue;
                        }
                        home.Ready++;
                        home.Longest = Math.Max(home.Longest, hour - end[g]);
                        if (seat[g] == 0 && loader >= 0 && buses[loader].Home < Seats)
                        {
                            bus = buses[loader];
                            bus.Home++;
                            buses[loader] = bus;
                            seat[g] = loader + 1;
                        }
                        if (seat[g] != 0)
                            continue;
                        home.Waiting++;
                        if (counted[g] || buses.Exists(b => b.Where == Plan.At.Hill && b.Home < Seats))
                            continue;
                        counted[g] = true;
                        missed += end[g] <= broken ? 1 : 0;
                        soldOut += end[g] > broken && end[g] <= full ? 1 : 0;
                    }
                    for (int k = 0; k < 2; k++)
                    {
                        bus = buses[k];
                        bus.Loads = k == loader;
                        bus.Stood = hour - since[k];
                        bus.Rest = bus.Where == Plan.At.Down ? Math.Max(0.0, t.Down(since[k]) - bus.Stood) : 0.0;
                        buses[k] = bus;
                    }
                    if (Fleet.CallsAll(d, t, hour, home, buses, loader))
                        for (int g = 0; g < people; g++)
                            if (!gone[g] && end[g] > hour + 0.3)
                                end[g] = plan[g] = hour + 0.3;
                    for (int k = 0; k < 2; k++)
                    {
                        bus = buses[k];
                        if (bus.Where != Plan.At.Hill || Fleet.Decide(d, t, hour, true, new Rides.People { Seats = Seats }, home, buses, k, true, out _) != Rides.Order.Go)
                            continue;
                        if (bus.Home > 0 && named > hour + 1e-6 && bus.Home < Seats)
                        {
                            broken = Math.Max(broken, named);
                            late++;
                            worst = $", at {Rides.Clock(hour)} with {Seats - bus.Home} free seats, before {Rides.Clock(named)}";
                        }
                        else if (bus.Home > 0 && named > hour + 1e-6)
                        {
                            full = Math.Max(full, named);
                            fullEarly++;
                            early = true;
                        }
                        second += bus.Home > 0 && early && bus.Home < Seats ? 1 : 0;
                        left += bus.Home;
                        for (int g = 0; g < people; g++)
                            gone[g] |= seat[g] == k + 1;
                        home.Ready -= bus.Home;
                        bus.Home = 0;
                        bus.Where = Plan.At.Down;
                        bus.Loads = false;
                        bus.Stood = 0.0;
                        bus.Rest = t.Down(hour);
                        since[k] = hour;
                        buses[k] = bus;
                    }
                    loader = Fleet.Loader(buses, order, Plan.At.Hill);
                    if (loader < 0)
                        continue;   // no bus comes back in this test
                    bus = buses[loader];
                    bus.Loads = true;
                    buses[loader] = bus;
                    home.Longest = 0.0;
                    for (int g = 0; g < people; g++)
                        home.Longest = gone[g] ? home.Longest : Math.Max(home.Longest, hour - end[g]);
                    home.Held = kept.Left(hour);
                    Board.Next next = Fleet.NextHome(d, t, hour, home, buses, loader);
                    kept.Say(next, hour);
                    named = next.Seats > 0 && !next.Guess ? Math.Max(named, next.Hour) : named;
                }
            }
            check(late == 0 && missed == 0, W, $"{Days} days with two buses and 81 to 160 guests: {late} buses with free seats leave before the named hour{worst}, {missed} guests who come by that hour find no seat");
            check(fullEarly > 0 && second > 0 && left > Days * Seats, W, $"these days have {fullEarly} buses that leave full before the named hour, {second} buses after one with free seats, {left} guests home, {soldOut} find every bus full");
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
