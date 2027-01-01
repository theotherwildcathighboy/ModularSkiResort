// Tests for the routes of the Ski Bus (SkiBusRouteRules): more stops on the buses of one stop.
//   bus answers   a stop with its own buses gets the answers of the build before the routes, bit for bit
//   bus homes     whose buses serve which stop, also from a save that makes no sense
//   bus order     the shortest order of the calls, the hours to the hill, which route a new stop joins
//   bus calls     who has a seat, where a bus calls, what the people of a stop are told
//   bus seats     who comes too late for a bus on the road needs a seat of the one at the home, and that one waits for its own guests
//   bus route     weeks of a route with 1 to 4 stops: everybody comes home, no bus too full, every stop gets its guests

using System;
using System.Collections.Generic;
using SkiResortMod.Systems;
using Fleet = SkiResortMod.Systems.SkiBusFleetRules;
using Plan = SkiResortMod.Systems.SkiBusPlanRules;
using Rides = SkiResortMod.Systems.SkiBusRideRules;
using Routes = SkiResortMod.Systems.SkiBusRouteRules;
using Order = SkiResortMod.Systems.SkiBusRideRules.Order;

namespace ResortBatch
{
    public static class SkiBusRouteTests
    {
        private static Func<bool, string, string, bool> s_Check;

        public static void Run(Func<bool, string, string, bool> check)
        {
            s_Check = check;
            AsBefore();
            OneStop();
            Homes();
            Order4();
            Join();
            Calls();
            Seats();
            Weeks();
            TownBoards();
            WayToTheBay();
            NextAt();
        }

        /// <summary>The board of a stop on the way.</summary>
        private static void NextAt()
        {
            const string w = "bus board";
            var kept = new SkiBusBoard.Kept();
            var share = new Routes.Both(0.5, 0.5);
            var its = new Plan.Offer { Ready = 6.6, Latest = 6.6, Seats = 12 };
            double At(double hour, bool passing, double leaves, int bus = 0) => Routes.NextAt(its, passing, leaves, 1.0, share, hour, bus, ref kept).Hour;
            s_Check(At(5.0, false, -1.0) < 0.0 && Math.Abs(At(5.0, false, 5.75) - 6.25) < 1e-9 && Math.Abs(At(20.0, false, 29.75) - 30.25) < 1e-9, w, "a stop on the way: no run from the first stop, no hour. Else its hour and the ride between");
            kept = default;
            double first = At(6.0, true, 5.75);
            its.Ready = 6.7;
            double soon = At(6.1, true, 5.75);
            its.Ready = 6.9;
            double late = At(6.4, true, 5.75), there = At(6.95, true, 5.75, 7);
            s_Check(Math.Abs(Routes.ToCall(double.NaN, 9000.0, 3.0, 1.0, 0.8) - 0.6) < 1e-9 && Math.Abs(Routes.ToCall(double.NaN, 9000.0, 3.0, 0.8, 0.5) - 0.9) < 1e-9 && Routes.ToCall(double.NaN, 9000.0, 3.0, 0.2, 0.2) == 0.0 &&
                    Math.Abs(Routes.ToCall(1500.0, 9000.0, 3.0, 1.0, 0.8) - 0.5) < 1e-9, w, "right after a departure the next call is as far as its part of the ride, not the whole ride");
            var full = new Rides.People { Waiting = 0, Coming = 1, Aboard = 60, OnWay = 20, Seats = 80 };
            Rides.RideTimes t = Rides.FromRoad(182.0);
            Rides.Day d = Rides.DayOf(true, 9.0, 16.5, t, true);
            Rides.Order With(double meters)
            {
                full.Comes = new[] { Plan.ComesIn(meters, 0.0) };
                return Rides.AtStop(d, t, d.FirstLeave + 0.5, 1.0, full);
            }
            s_Check(double.IsInfinity(Plan.ComesIn(501.0, 0.0)) && Math.Abs(Plan.ComesIn(400.0, 0.3) - Plan.WalkHours(400.0) + 0.3) < 1e-9 && Plan.ComesIn(20.0, 9.0) == 0.0 && With(4000.0) == Order.Hold && With(100.0) == Order.Hold, w,
                    "a guest who still walks to his car 4 km away can come: the bus waits for him until its hour");
            s_Check(Math.Abs(first - 6.0 - 35.0 / 60.0) < 1e-9 && soon == first && late > first + 0.249 && there == late && At(7.1, true, 5.75, 7) == late, w,
                    $"a late bus on the road moves its hour by a quarter of an hour at least, and the hour stays while it stands there: {Rides.Clock(first)}, {Rides.Clock(late)}");
        }

        /// <summary>The answers to the same 200,000 states with 0 to 4 buses, as the build before the routes gave them. Since then five rules changed on purpose:
        /// no first run without a guest (Parks), the first run waits with free seats (AtStop), the last ride home waits for everybody (GoesHome, CallsAll), after the
        /// last bus the guests at the hill come before somebody on the way to a stop (AtStop), and an empty bus does not drive up for guests at the hill while people are on the way to its
        /// seats (KeepsSeats).</summary>
        private const ulong Before = 4013290406816287797;

        private static void AsBefore()
        {
            const string w = "bus answers";
            var random = new Random(4320);
            ulong hash = 14695981039346656037UL;
            void Add(double value) => hash = (hash ^ (ulong)BitConverter.DoubleToInt64Bits(value)) * 1099511628211UL;
            const int states = 200000;
            for (int i = 0; i < states; i++)
            {
                Rides.RideTimes t = Rides.FromRoad((0.1 + 2.0 * random.NextDouble()) * 182.0);
                double hour = 24.0 * random.NextDouble();
                Rides.Day d = Rides.DayOf(random.Next(8) != 0, 9.0, random.Next(3) == 0 ? 22.0 : 16.5, t, random.Next(2) == 0);
                bool ranUp = random.Next(2) == 0, free = random.Next(3) != 0;
                var people = new Rides.People { Waiting = Some(random), Coming = Some(random), Asking = Some(random), Seats = 80, Fetch = Some(random) };
                var home = new Rides.Home { Waiting = people.Fetch, Skiing = Some(random), Seats = 80, Longest = 8.0 * random.NextDouble() };
                home.Ready = home.Waiting;
                var buses = new List<Fleet.Bus>();
                var order = new List<int>();
                for (int k = random.Next(5); k > 0; k--)
                {
                    var bus = new Fleet.Bus
                    {
                        Where = (Plan.At)(1 + random.Next(4)), Able = random.Next(8) != 0, HasPlace = random.Next(4) != 0, CanStand = random.Next(4) != 0,
                        Stood = 3.0 * random.NextDouble(), Rest = 2.0 * random.NextDouble(),
                    };
                    int aboard = random.Next(2) == 0 ? random.Next(81) : 0;
                    bus.Up = bus.Where == Plan.At.Stop || bus.Where == Plan.At.Up ? aboard : 0;
                    bus.Home = bus.Up == 0 && aboard > 0 ? aboard : 0;
                    home.Ready += bus.Where == Plan.At.Hill ? bus.Home : 0;
                    order.Add(buses.Count);
                    buses.Add(bus);
                }
                people.Up = home.Ready + home.Skiing;
                int stop = Fleet.Loader(buses, order, Plan.At.Stop), hill = Fleet.Loader(buses, order, Plan.At.Hill);
                for (int k = 0; k < buses.Count; k++)
                {
                    Fleet.Bus b = buses[k];
                    b.Loads = k == stop || k == hill;
                    buses[k] = b;
                }
                for (int k = 0; k < buses.Count; k++)
                    if (buses[k].Where == Plan.At.Stop || buses[k].Where == Plan.At.Hill)
                    {
                        Add((int)Fleet.Decide(d, t, hour, ranUp, people, home, buses, k, free, out bool parks));
                        Add(parks ? 1 : 0);
                    }
                Add(Fleet.Due(d, t, hour, ranUp, people, home, buses, free) ? 1 : 0);
                Add(Fleet.CallsAll(d, t, hour, home, buses, hill) ? 1 : 0);
                Fleet.Lead lead = Fleet.LeadOf(people, buses, Math.Max(buses.Count, 1 + random.Next(4)), stop, 160, free);
                Add((int)lead.Where + 8 * lead.Bus);
                Add(lead.Seats);
                Add(lead.MoreSeats);
                Plan.Offer o = Plan.OfferOf(d, t, hour, lead.Where, hour - random.NextDouble(), random.NextDouble(), random.NextDouble(), lead.Seats);
                Add(o.Ready);
                Add(o.Latest);
                Add(o.Up);
                Add(o.Home);
                Add((o.Runs ? 1 : 0) + (o.Sure ? 2 : 0));
                Add((int)Plan.Judge(o, hour, 2.0 * random.NextDouble(), 21.0 + 4.0 * random.NextDouble(), 16.5));
            }
            s_Check(hash == Before, w, $"{states} states: the answers are {hash}, before the routes they were {Before}");
        }

        private static int Some(Random random) => random.Next(2) == 0 ? 0 : random.Next(120);

        /// <summary>A route of one stop changes no number on its way through the route's rules.</summary>
        private static void OneStop()
        {
            const string w = "bus answers";
            var random = new Random(4321);
            int wrong = 0;
            for (int i = 0; i < 50000; i++)
            {
                double road = 0.1 + 2.0 * random.NextDouble(), hour = 24.0 * random.NextDouble();
                var order = new List<int>();
                var rest = new List<Routes.Both>();
                var legs = new double[2, 2];
                legs[0, 1] = road;
                double whole = Routes.BestOrder(legs, order);
                Routes.Way(legs, order, rest);
                Rides.RideTimes t = Rides.FromRoad(road * 182.0), scaled = Routes.Scaled(t, Routes.Share(rest, 0));
                var people = new Rides.People { Waiting = Some(random), Coming = Some(random), Asking = Some(random), Aboard = Some(random), Fetch = Some(random), Up = Some(random), Seats = 80 };
                var home = new Rides.Home { Ready = Some(random), Waiting = Some(random), Skiing = Some(random), Seats = 80, Longest = random.NextDouble() };
                var up = new List<Routes.OnRoad> { new Routes.OnRoad { Next = random.Next(3), Free = random.Next(80) } };
                Rides.Day day = Rides.DayOf(true, 9.0, 16.5, t, true);
                Plan.Offer offer = Plan.OfferOf(day, t, hour, (Plan.At)random.Next(5), hour, 0.3, 0.2, random.Next(80));
                wrong += Routes.DayOf(day, 1).Equals(day) && whole == road && order.Count == 1 && rest.Count == 1 && rest[0].Up == road && rest[0].Home == road && scaled.Equals(t) && Routes.Combine(new[] { people }, up).Equals(people) &&
                         Routes.Combine(new[] { home }).Equals(home) && Routes.SeatsHere(people) == 80 && Routes.SeatsAt(offer.Seats - 40, new[] { people }, 0) == offer.Seats - 40 && Routes.OfferAt(offer, hour, Routes.Share(rest, 0)).Equals(offer) &&
                         Routes.NextUp(0, new[] { people }, 80) == 1 && Routes.NextDown(1, new[] { 5 }) == 0 && Routes.RestHome(0.4, Routes.Share(rest, 0).Home, t.Home) == 0.4 ? 0 : 1;
            }
            s_Check(wrong == 0, w, $"a route of one stop: {wrong} of 50000 are changed on their way through the route's rules");
        }

        private static void Homes()
        {
            const string w = "bus homes";
            var homes = new List<int>();
            string Of(params (int home, int area)[] stops)
            {
                var links = new List<Routes.Link>();
                foreach ((int home, int area) in stops)
                    links.Add(new Routes.Link { Home = home, Area = area });
                Routes.Resolve(links, homes);
                return string.Join(" ", homes);
            }
            string s;
            s_Check((s = Of((-1, 1), (-1, 1), (-1, 2))) == "0 1 2", w, $"no stop has joined: each has its own buses: {s}");
            s_Check((s = Of((2, 1), (2, 1), (-1, 1), (-1, 1))) == "2 2 2 3", w, $"two stops ride with a third: {s}");
            s_Check((s = Of((1, 1), (-1, 2))) == "0 1", w, $"a home at another ski area does not count: {s}");
            s_Check((s = Of((1, 1), (2, 1), (-1, 1))) == "0 2 2" && (s = Of((1, 1), (0, 1))) == "0 1" && (s = Of((0, 1), (99, 1), (-5, 1))) == "0 1 2", w, $"a home that rides itself, a ring, itself or no stop at all: {s}");
            s_Check((s = Of((-1, 1), (0, 1), (0, 1), (0, 1), (0, 1))) == "0 0 0 0 4", w, $"never more than {Routes.MostStops} stops on one route: {s}");
            var random = new Random(4322);
            int wrong = 0;
            for (int i = 0; i < 20000; i++)
            {
                var stops = new (int, int)[1 + random.Next(9)];
                for (int k = 0; k < stops.Length; k++)
                    stops[k] = (random.Next(-2, stops.Length + 1), random.Next(2));
                Of(stops);
                for (int k = 0; k < stops.Length; k++)
                    wrong += homes[homes[k]] != homes[k] || homes.FindAll(h => h == homes[k]).Count > Routes.MostStops || stops[homes[k]].Item2 != stops[k].Item2 ? 1 : 0;
            }
            s_Check(wrong == 0, w, $"20000 saves with any numbers in them: {wrong} stops without a home that has buses of its own");
        }

        private static void Order4()
        {
            const string w = "bus order";
            var random = new Random(4323);
            int wrong = 0, moved = 0;
            var order = new List<int>();
            var rest = new List<Routes.Both>();
            for (int i = 0; i < 5000; i++)
            {
                int n = 1 + random.Next(4);
                var legs = new double[n + 1, n + 1];
                for (int a = 0; a <= n; a++)
                    for (int b = 0; b <= n; b++)
                        legs[a, b] = random.Next(12) == 0 ? double.PositiveInfinity : 0.05 + random.NextDouble();
                double got = Routes.BestOrder(legs, order), least = double.PositiveInfinity;
                // each number with n digits in base n+1 that is an order
                for (int code = 0; code < Math.Pow(n, n - 1); code++)
                {
                    var tried = new List<int> { 0 };
                    for (int k = 1, c = code; k < n; k++, c /= n)
                        tried.Add(c % n);
                    if (new HashSet<int>(tried).Count != n)
                        continue;
                    double hours = legs[tried[n - 1], n];
                    for (int k = 1; k < n; k++)
                        hours += legs[tried[k - 1], tried[k]];
                    least = Math.Min(least, hours);
                }
                bool none = double.IsInfinity(least);
                if (none ? !double.IsInfinity(got) || order.Count != 0 : Math.Abs(got - least) > 1e-9 || order.Count != n || order[0] != 0)
                    wrong++;
                if (none)
                    continue;
                Routes.Way(legs, order, rest);
                moved += n > 2 && order[1] != 1 ? 1 : 0;
                wrong += Math.Abs(rest[0].Up - got - (n - 1) * Routes.CallHours) > 1e-9 || Math.Abs(rest[0].Home - got - (n - 1) * Routes.CallHomeHours) > 1e-9 || Routes.Share(rest, 0).Up != 1.0 || Routes.Share(rest, 0).Home != 1.0 ? 1 : 0;
                for (int k = 1; k < n; k++)
                {
                    Routes.Both share = Routes.Share(rest, k);
                    wrong += rest[k].Up >= rest[k - 1].Up || rest[k].Home >= rest[k - 1].Home || !(share.Up > 0.0) || !(share.Up < 1.0) || !(share.Home > 0.0) || !(share.Home < 1.0) ? 1 : 0;
                }
            }
            s_Check(wrong == 0 && moved > 500, w, $"5000 routes with 1 to 4 stops and missing roads: {wrong} are not the shortest one, {moved} do not call in the order in which the stops were placed");
        }

        private static void Join()
        {
            const string w = "bus order";
            Rides.RideTimes t = Rides.FromRoad(1.5 * 182.0);
            s_Check(Routes.MayJoin(1, 1.5, 1.75, t, 9.0, 16.5) == Routes.Joining.Joins && Routes.MayJoin(3, 1.5, 2.0, t, 9.0, 16.5) == Routes.Joining.Joins, w, "a stop joins when the ride grows by half an hour or less");
            s_Check(Routes.MayJoin(1, 1.5, 2.01, t, 9.0, 16.5) == Routes.Joining.Detour && Routes.MayJoin(1, 1.5, double.PositiveInfinity, t, 9.0, 16.5) == Routes.Joining.Detour &&
                    Routes.MayJoin(1, double.PositiveInfinity, double.PositiveInfinity, t, 9.0, 16.5) == Routes.Joining.Detour, w, "not with a longer detour, and not without a road");
            s_Check(Routes.MayJoin(4, 1.5, 1.6, t, 9.0, 16.5) == Routes.Joining.Full, w, "not as the fifth stop");
            Rides.RideTimes longer = Routes.Scaled(t, new Routes.Both(1.2, 1.1));
            s_Check(Math.Abs(longer.UpMorning - 1.2 * t.UpMorning) < 1e-9 && Math.Abs(longer.UpLater - 1.2 * t.UpLater) < 1e-9 && Math.Abs(longer.Home - 1.1 * t.Home) < 1e-9 && Math.Abs(longer.Night - 1.1 * t.Night) < 1e-9 &&
                    Math.Abs(longer.DownMorning - 1.1 * t.DownMorning) < 1e-9 && Routes.CallHours > Routes.CallHomeHours, w, "a call makes the way up longer than the way home");
            Rides.RideTimes slow = t;
            slow.UpMorning = 8.6;
            s_Check(Rides.DayOf(true, 9.0, 16.5, slow, true).Runs && Routes.MayJoin(1, 1.5, 1.9, slow, 9.0, 16.5) == Routes.Joining.NoDay, w, "not when the first bus would come too late to ski");
            s_Check(Routes.MayChoose(1, 1.5, 2.4, t, 9.0, 16.5) == Routes.Joining.Joins && Routes.MayChoose(4, 1.5, 1.6, t, 9.0, 16.5) == Routes.Joining.Full && Routes.MayChoose(1, 1.5, 1.9, slow, 9.0, 16.5) == Routes.Joining.NoDay &&
                    Routes.MayChoose(1, 1.5, double.PositiveInfinity, t, 9.0, 16.5) == Routes.Joining.NoDay, w, "the player may pick a longer detour, but no full route, no day without skiing and no stop without a road");
            s_Check(Routes.Pick(new[] { 0.4, 0.25, 0.3 }) == 1 && Routes.Pick(new[] { double.NaN, 0.6 }) == -1 && Routes.Pick(new double[0]) == -1 && Routes.Pick(new[] { double.NaN, 0.5 }) == 1, w,
                    "of more routes the one that grows least, of none its own bus");
        }

        private static void Calls()
        {
            const string w = "bus calls";
            Rides.People P(int waiting, int coming) => new Rides.People { Waiting = waiting, Coming = coming, Seats = 80 };
            Routes.OnRoad B(int next, int free) => new Routes.OnRoad { Next = next, Free = free };
            var stops = new[] { P(50, 0), P(10, 20), P(0, 0), P(5, 0) };
            s_Check(Routes.Uncovered(stops, new Routes.OnRoad[0]) == 35 && Routes.Uncovered(stops, new[] { B(1, 80) }) == 0 && Routes.Uncovered(stops, new[] { B(1, 12) }) == 23 &&
                    Routes.Uncovered(stops, new[] { B(2, 80) }) == 30 && Routes.Uncovered(stops, new[] { B(4, 80) }) == 35 && Routes.Uncovered(stops, new[] { B(2, 80), B(1, 7) }) == 23, w,
                    "a bus on the road takes the people ahead of it, never those behind");
            Rides.People all = Routes.Combine(stops, new Routes.OnRoad[0]);
            s_Check(all.Waiting == 50 && all.OnWay == 35 && Routes.SeatsHere(all) == 45 && Routes.SeatsHere(new Rides.People { Seats = 80, OnWay = 130 }) == 0, w, "at the home 45 people get on, 35 seats are for the stops ahead");
            Rides.People Asks(int coming, int asking) => new Rides.People { Coming = coming, Asking = asking, Seats = 80 };
            var ask = new[] { Asks(20, 500), Asks(10, 100), Asks(0, 5), Asks(0, 0) };
            s_Check(Routes.SeatsAt(50, ask, 0) == 35 && Routes.SeatsAt(50, ask, 1) == 45 && Routes.SeatsAt(50, ask, 2) == 40 && Routes.SeatsAt(50, ask, 3) == 35 && Routes.SeatsAt(3, ask, 3) == 0, w,
                    "each stop keeps 20 of 80 seats while people ask there, and what nobody asks for goes to the others");
            s_Check(Routes.Combine(ask, new Routes.OnRoad[0]).Asking == 605 && Routes.Combine(ask, new[] { B(1, 80) }).Asking == 535 && Routes.Combine(ask, new[] { B(2, 80) }).Asking == 600 &&
                    Routes.Combine(ask, new[] { B(4, 80) }).Asking == 605, w, "people who want to go and can still catch a bus on the road ask for no other one");
            s_Check(Routes.NextUp(0, new[] { Asks(0, 0), Asks(0, 0), Asks(0, 3) }, 5) == 2, w, "up: it calls where people want to go, who set out only when it comes near");
            s_Check(Routes.NextUp(0, stops, 5) == 1 && Routes.NextUp(1, stops, 5) == 3 && Routes.NextUp(1, stops, 0) == 4 && Routes.NextUp(3, stops, 5) == 4, w, "up: it calls where people are, and drives past when it is full");
            s_Check(Routes.NextDown(4, new[] { 9, 3, 0, 1 }) == 3 && Routes.NextDown(3, new[] { 9, 3, 0, 1 }) == 1 && Routes.NextDown(1, new[] { 9, 3, 0, 1 }) == 0 && Routes.NextDown(4, new[] { 0, 0, 0, 0 }) == 0, w,
                    "home: it calls where somebody gets off, and ends at the home");
            s_Check(!Routes.LeavesCall(true, 0.1, P(3, 0), 40, 80, 0) && Routes.LeavesCall(true, 0.1, P(3, 0), 80, 80, 0) && !Routes.LeavesCall(true, 0.1, P(0, 2), 40, 80, 0) &&
                    Routes.LeavesCall(true, 0.25, P(0, 2), 40, 80, 0) && !Routes.LeavesCall(true, 0.25, P(3, 0), 40, 80, 0) && Routes.LeavesCall(true, 0.5, P(3, 0), 40, 80, 0), w, "up: it waits a quarter of an hour, longer only for the doors");
            s_Check(!Routes.LeavesCall(false, 3.0, P(9, 9), 40, 80, 1) && Routes.LeavesCall(false, 0.0, P(9, 9), 40, 80, 0), w, "home: it waits until they have got off, and for nobody else");
            s_Check(Routes.GetOffAt(3) == 2 && Routes.GetOffAt(1) == 0 && Routes.GetOffAt(0) == -1, w, "a stop is gone: its people get off at the next one");
            Rides.RideTimes t = Rides.FromRoad(182.0);
            Rides.Day day = Rides.DayOf(true, 9.0, 16.5, t, true);
            Plan.Offer home = Plan.OfferOf(day, t, 6.0, Plan.At.Stop, 2.0, 0.0, 0.0, 30), way = Routes.OfferAt(home, 6.0, new Routes.Both(0.6, 0.7)), late = Routes.OfferAt(home, home.Ready + 0.5, new Routes.Both(0.6, 0.7));
            s_Check(way.Runs && way.Sure && way.Seats == 30 && Math.Abs(way.Ready - home.Ready - 0.4 * home.Up) < 1e-9 && Math.Abs(way.Ready + way.Up - home.Ready - home.Up) < 1e-9 && Math.Abs(way.Home - 0.7 * home.Home) < 1e-9 && Math.Abs(way.Night - 0.7 * home.Night) < 1e-9, w,
                    "a stop on the way: the bus comes later, it is at the hill at the same time, and the way home is shorter");
            s_Check(Math.Abs(late.Ready - home.Ready - 0.5 - 0.4 * home.Up) < 1e-9, w, "the bus still waits at the home: it comes that much later");
            var road = new[] { new Routes.OnRoad { Next = 1, Free = 40, ToNext = 0.3 }, new Routes.OnRoad { Next = 3, Free = 30, ToNext = 0.1 }, B(2, 0) };
            s_Check(Routes.Passing(stops, road, 1, out int one) == 0 && one == 5 && Routes.Passing(stops, road, 3, out int three) == 0 && three == 35 && Routes.Passing(stops, road, 0, out _) == -1 &&
                    Routes.Passing(stops, new[] { road[1] }, 2, out _) == -1 && Routes.Passing(stops, new[] { road[1] }, 3, out _) == -1, w, "the seats of a bus that is still to come, less all who wait for one");
            Plan.Offer pass = Routes.OfferOf(home, 12.0, new Routes.Both(0.6, 0.7), 0.4, 5);
            s_Check(pass.Runs && pass.Sure && pass.Ready == 12.4 && pass.Latest == 12.4 && pass.Seats == 5 && pass.MoreSeats == 0 && Math.Abs(pass.Up - 0.6 * home.Up) < 1e-9, w, "a passing bus is there at its hour and does not wait");
        }

        /// <summary>A morning from the game (r473): two buses drive past the second stop with free seats, 53 people get there an hour later, and 45 guests of
        /// the home have the seats of the last bus.</summary>
        private static void Seats()
        {
            const string w = "bus seats";
            double[] Times(int n, double hours) => System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Repeat(hours, n));
            double[] Join(params double[][] parts) => System.Linq.Enumerable.ToArray(System.Linq.Enumerable.SelectMany(parts, p => p));
            Rides.People P(int waiting, double part, params double[] comes) => new Rides.People { Waiting = waiting, Coming = comes.Length, Comes = comes, Part = part, Seats = 80 };
            Routes.OnRoad B(int next, int free, double to) => new Routes.OnRoad { Next = next, Free = free, ToNext = to, Leaves = to + Routes.CallStand, Ride = 3.0 };
            Fleet.Bus Stands(int aboard, bool loads = true) => new Fleet.Bus { Where = Plan.At.Stop, Able = true, HasPlace = true, CanStand = true, Loads = loads, Up = aboard, Stood = 1.0 };

            Rides.People late = P(0, 0.8, Times(53, 1.2)), soon = P(0, 0.8, Times(53, 0.1)), number = new Rides.People { Coming = 53, Seats = 80 };
            var passing = new[] { B(1, 39, 0.1), B(1, 66, 0.3) };
            var home = P(0, 1.0, Times(27, 0.4));
            s_Check(Routes.Uncovered(new[] { home, late }, passing) == 53 && Routes.Uncovered(new[] { home, soon }, passing) == 0 && Routes.Uncovered(new[] { home, number }, passing) == 0, w,
                    "53 people who come an hour after the buses on the road have no seat in them");
            var one = new List<Fleet.Bus> { Stands(0) };
            int then = Fleet.LeadOf(Routes.Combine(new[] { home, late }, passing), one, 1, 0, 1000, false).Seats, gone = Fleet.LeadOf(Routes.Combine(new[] { home, late }, new Routes.OnRoad[0]), one, 1, 0, 1000, false).Seats;
            s_Check(then == 0 && gone == 0, w, $"so the bus at the home has {then} seats left for more guests while the others drive past, and {gone} when they are gone");

            Rides.People three = P(0, 0.8, Join(Times(10, 0.3), Times(20, 0.5), Times(23, 2.0), Times(4, double.PositiveInfinity)));
            s_Check(Routes.Uncovered(new[] { home, three }, new[] { B(1, 5, 0.1), B(1, 80, 0.3) }) == 27 && Routes.Uncovered(new[] { home, three }, new[] { B(1, 80, 0.1), B(1, 5, 0.3) }) == 42 &&
                    Routes.Uncovered(new[] { home, three }, new[] { B(1, 80, 0.3), B(1, 5, 0.1) }) == 27, w, "10 people reach the first bus and 20 only the second. Nobody counts on 4 people who are not out of the door");
            var far = new[] { home, P(0, 0.8), P(3, 0.5, 1.2, 1.3) };
            s_Check(Routes.Uncovered(far, new[] { B(1, 80, 0.1) }) == 1 && Routes.Uncovered(far, new[] { B(1, 80, 0.3) }) == 0 && Routes.Uncovered(far, new[] { B(2, 80, 0.1) }) == 2, w,
                    "a stop further on: the ride between the stops is time to walk");

            Rides.RideTimes t = Rides.FromRoad(182.0);
            Rides.Day day = Routes.DayOf(Rides.DayOf(true, 9.0, 16.5, t, true), 3);
            double ready = day.FirstLeave, latest = Rides.LatestLeave(day, t, ready);
            var guests = new Rides.Home { Seats = 80 };
            Order At(double hour, int aboard, int onWay, Rides.People its, params Fleet.Bus[] others)
            {
                its.OnWay = onWay;
                Fleet.Bus bus = Stands(aboard);
                bus.Stood = hour - ready + Rides.MinStand;
                var buses = new List<Fleet.Bus> { bus };
                buses.AddRange(others);
                return Fleet.Decide(day, t, hour, true, its, guests, buses, 0, true, out _);
            }
            Rides.People walk = P(0, 1.0, Times(18, 0.1)), slow = P(0, 1.0, Times(18, 1.0)), door = P(0, 1.0, double.PositiveInfinity), far0 = P(0, 1.0, 0.36), count = new Rides.People { Coming = 18, Seats = 80 };
            double early = latest - 0.25;
            s_Check(latest == ready + Routes.HomeHold && At(early, 27, 53, walk) == Order.Hold && At(early, 27, 53, door) == Order.Hold && At(early, 27, 53, P(2, 1.0)) == Order.Hold, w,
                    "full with the people further on: it waits for its own guests who can be there by the hour on the board");
            s_Check(At(early, 27, 53, slow) == Order.Go && At(early, 27, 53, count) == Order.Go && At(early, 80, 0, walk) == Order.Go && At(early, 27, 53, P(0, 1.0)) == Order.Go, w,
                    "it does not wait for those who come later, and not when every seat is taken");
            s_Check(At(early, 27, 53, walk, Stands(0, false)) == Order.Go, w, "another bus at the stop takes them: the full one leaves");
            s_Check(At(latest + 0.1, 27, 0, walk) == Order.Hold && At(latest + 0.1, 27, 0, P(1, 1.0)) == Order.Hold && At(latest + 0.3, 27, 0, walk) == Order.Hold && At(latest + 0.45, 27, 0, walk) == Order.Go && At(latest + 0.1, 27, 0, far0) == Order.Go && At(latest + Rides.LastWait, 27, 0, P(1, 1.0)) == Order.Go &&
                    At(latest + 0.1, 27, 0, door) == Order.Go && At(latest + 0.1, 80, 0, walk) == Order.Go && At(latest + 0.1, 27, 0, count) == Order.Go, w, "after its hour it waits half an hour at most, for guests who are nearly there");
            double last = day.LastArrive - t.Up(day.LastArrive);
            Rides.Day noon = day;
            noon.FirstLeave = noon.EarlyLeave = last - 0.1;
            s_Check(!Rides.WaitsForLast(noon, t, last + 0.01, 1.0, walk) && Rides.WaitsForLast(day, t, latest, latest - ready + Rides.MinStand, walk), w, "and never so long that it is too late at the hill");

            Rides.People full = P(5, 1.0, Times(13, 0.1));
            full.OnWay = 53;
            var bay = new List<Fleet.Bus> { Stands(27) };
            int alone = Fleet.SeatsHere(day, t, early, full, bay, 0);
            bay.Add(Stands(0, false));
            int two = Fleet.SeatsHere(day, t, early, full, bay, 0);
            s_Check(alone == 45 && two == 27 && Fleet.SeatsHere(day, t, early, full, bay, -1) == 27, w, $"the last bus gives its own guests {alone} seats, with another one at the stop {two}");
        }

        private sealed class Man
        {
            public int Stop, State;   // 0 at home, 1 walks to the stop, 2 waits there, 3 rides up, 4 skis, 5 waits for a ride home, 6 rides home, 7 home, 8 walked home from the stop
            public double Walk, Wakes, Bed, At, Until;
            public Car In;
        }

        private sealed class Car
        {
            public bool Down, AtEnd;    // AtEnd: at the home or at the hill
            public int Call;            // where it stands, or the last one it left. The number of stops = the hill
            public int To;              // where it drives to
            public bool Stands;         // at a call on the way
            public double Since, LoadsSince, Arrives, CallSince;
            public int Id, Up, Home;
        }

        /// <summary>What the board in town did in these weeks.</summary>
        private struct Town
        {
            public int Named, Later, Early, Late, Left, Steps;
            public double Way, Told, Slow;   // in, hours: the way on to the bay, how much of it the plan knows, and how much later than that somebody comes at most
        }

        private static void Weeks()
        {
            const string w = "bus route";
            for (int stops = 1; stops <= Routes.MostStops; stops++)
                for (int owned = 1; owned <= 4; owned++)
                {
                    var brought = new int[stops];
                    int stay = 0, full = 0, own = 0, left = 0, late = 0, most = 0;
                    Town town = default;
                    for (int city = 0; city < 8; city++)
                        Week(new Random(4400 + city), stops, owned, 450, true, brought, ref stay, ref full, ref own, ref left, ref late, ref most, ref town);
                    int all = 0, least = int.MaxValue;
                    foreach (int n in brought)
                    {
                        all += n;
                        least = Math.Min(least, n);
                    }
                    s_Check(stay == 0 && full == 0 && most <= owned && own * 50 <= all && (left + late) * 20 <= all && least * stops * 2 >= all, w,
                            $"{stops} stop(s), {owned} bus(es): {all / 40} people a day, by stop {string.Join(" / ", Array.ConvertAll(brought, n => n / 40))}, {stay} not home at the end, {own} went home by other ways, " +
                            $"{left} walked home from a stop, {late} waited more than {Plan.MostStopWait:F0} hours there, {full} too full, at most {most} buses");
                }
        }

        /// <summary>The board in town in small and big cities: a promise, and the same weeks without it bring as many people to the hill.</summary>
        private static void TownBoards()
        {
            foreach (int people in new[] { 6, 60, 450 })
                for (int stops = 1; stops <= 3; stops++)
                    for (int owned = 1; owned <= 3; owned++)
                    {
                        int[] brought = new int[stops], without = new int[stops];
                        int stay = 0, full = 0, own = 0, left = 0, late = 0, most = 0, own0 = 0, left0 = 0, late0 = 0, all = 0, all0 = 0;
                        Town town = default, none = default;
                        for (int city = 0; city < 6; city++)
                        {
                            Week(new Random(4500 + city), stops, owned, people, true, brought, ref stay, ref full, ref own, ref left, ref late, ref most, ref town);
                            Week(new Random(4500 + city), stops, owned, people, false, without, ref stay, ref full, ref own0, ref left0, ref late0, ref most, ref none);
                        }
                        for (int i = 0; i < stops; i++)
                        {
                            all += brought[i];
                            all0 += without[i];
                        }
                        string w = $"in town, {people} skiers, {stops} stop(s), {owned} bus(es): ";
                        s_Check(town.Named >= 30 && town.Left >= 15 && town.Later == 0 && town.Early == 0 && town.Late == 0 && town.Steps == 0, "bus board",
                                w + $"{town.Named} hours are named for a bus at the stop, {town.Later} move later, {town.Early} of {town.Left} buses leave before with a free seat and somebody on the way, " +
                                $"{town.Late} more than half an hour after it. The hour of a bus on the road moves {town.Steps} times by less than a quarter of an hour");
                        s_Check(stay == 0 && full == 0 && all >= all0 * 0.99 && left + late <= left0 + late0 + all0 / 100 + 1 && own <= own0 + all0 / 200, "bus board",
                                w + $"the board costs nothing: {all} people, {left} walked home from a stop, {late} waited long, {own} went home by other ways. Without it {all0}, {left0}, {late0}, {own0}");
                    }
        }

        /// <summary>The last bus of a February morning (r475): named 06:55, and it left at 07:10 while three of its guests were on the walk 10 to 15 m from their platform. A fourth
        /// was a few minutes behind them.</summary>
        private static void LastBus(string w)
        {
            const double named = 6.0 + 55.0 / 60.0;
            Rides.RideTimes t = Rides.FromRoad(2.0 * 182.0);
            Rides.Day day = Routes.DayOf(Rides.DayOf(true, 9.0, 16.5, t, true), 3);
            double[] there = { named + 0.29, named + 0.3, named + 0.31, named + 0.42 };
            double left = 0.0;
            int missed = 0;
            for (double hour = named - 0.2; left == 0.0 && hour < 9.0; hour += 0.01)
            {
                var comes = new List<double>();
                foreach (double at in there)
                    if (at > hour)
                        comes.Add(at - hour);
                var people = new Rides.People { Coming = comes.Count, Comes = comes, Aboard = 48 - comes.Count, Seats = 80, Part = 1.0, Named = named };
                var bus = new Fleet.Bus { Where = Plan.At.Stop, Able = true, HasPlace = true, Loads = true, Up = people.Aboard, Stood = hour - 6.0 - 22.0 / 60.0 };
                if (Fleet.Decide(day, t, hour, true, people, new Rides.Home { Seats = 80 }, new List<Fleet.Bus> { bus }, 0, true, out _) == Order.Go)
                    (left, missed) = (hour, comes.Count);
            }
            s_Check(missed == 0 && left >= there[3] && left < there[3] + 0.02, w, $"the last bus of r475 leaves at {Rides.Clock(left)}, right after its last guest, and {missed} come to an empty bay");
            double latest = 7.0;
            var offer = new Plan.Offer { Runs = true, Sure = true, Ready = 6.8, Latest = latest, Up = 2.0, Seats = 5, Waits = Rides.LastWait };
            BusAnswer Asks(double way, double on) => Plan.Judge(offer, latest - way + on - 0.001, way, 24.0, 16.5, on);
            bool waits = Asks(0.5, 0.08) == BusAnswer.Planned && Plan.Judge(offer, latest - 0.4, 0.5, 24.0, 16.5, 0.08) == BusAnswer.NoTimeUp;
            offer.Waits = 0.0;
            s_Check(waits && Asks(0.5, 0.08) == BusAnswer.NoTimeUp && Asks(0.5, 0.0) == BusAnswer.Planned, w, "the way on to the bay counts in full for a bus that cannot wait");
            Plan.Offer whole = Plan.OfferOf(day, t, 6.0, Plan.At.Stop, 5.0, 0.0, 0.0, 9), end = Plan.OfferOf(day, t, day.LastArrive - t.Up(day.LastArrive) - 0.3, Plan.At.Stop, day.LastArrive - t.Up(day.LastArrive) - 0.3, 0.0, 0.0, 9);
            s_Check(whole.Waits == Rides.LastWait && end.Runs && end.Waits < 0.01 && Routes.OfferAt(whole, 6.0, new Routes.Both(0.5, 0.5)).Waits == Routes.CallStand, w,
                    "a bus that would come too late to the hill cannot wait, and at a stop on the way it stands for a quarter of an hour");
        }

        /// <summary>Every bus stands in the farthest bay, and people come up to 12 minutes later than planned. The last bus waits for those who are nearly there, and the plan
        /// counts the way on to the bay only where the bus cannot wait. So nobody of a stop with its own buses comes to an empty bay, and it costs no rides.</summary>
        private static void WayToTheBay()
        {
            const string w = "way to the bay";
            LastBus(w);
            double way = Plan.WalkHours(SkiBusStationPlan.OnM(SkiBusStationPlan.Bays.Length - 1));
            int all = 0, all0 = 0, missed = 0, missed0 = 0;
            foreach (int people in new[] { 6, 60, 250 })
                for (int stops = 1; stops <= 2; stops++)
                    for (int owned = 1; owned <= 3; owned++)
                    {
                        int[] brought = new int[stops], without = new int[stops];
                        int stay = 0, full = 0, own = 0, left = 0, late = 0, most = 0, left0 = 0, late0 = 0, its = 0, its0 = 0;
                        Town knows = new Town { Way = way, Told = way, Slow = 0.2 }, no = new Town { Way = way, Slow = 0.2 };
                        for (int city = 0; city < 12; city++)
                        {
                            Week(new Random(4500 + city), stops, owned, people, true, brought, ref stay, ref full, ref own, ref left, ref late, ref most, ref knows);
                            Week(new Random(4500 + city), stops, owned, people, true, without, ref stay, ref full, ref own, ref left0, ref late0, ref most, ref no);
                        }
                        for (int i = 0; i < stops; i++)
                        {
                            its += brought[i];
                            its0 += without[i];
                        }
                        s_Check(stay == 0 && full == 0 && knows.Late == 0 && knows.Early == 0 && (stops > 1 || left == 0 && its >= its0 * 0.995), w,
                                $"{people} skiers, {stops} stop(s), {owned} bus(es): {its} people, {left} found no bus, {late} waited long, {knows.Late} buses waited more than half an hour. When the plan does not know the way {its0}, {left0}, {late0}");
                        all += its;
                        all0 += its0;
                        missed += left + late;
                        missed0 += left0 + late0;
                    }
            s_Check(all >= all0 * 0.99 && missed <= missed0, w, $"in all {all} people and {missed} without a bus or with a long wait. When the plan does not know the way {all0} and {missed0}");
        }

        /// <summary>Five days of a route. Everybody plans, walks, rides, skis and comes home by the rules that the game uses.</summary>
        private static void Week(Random random, int stops, int owned, int count, bool board, int[] brought, ref int stay, ref int full, ref int own, ref int left, ref int late, ref int most, ref Town town)
        {
            const int days = 5, seats = 80, step = 3;
            const double close = 16.5;
            var legs = new double[stops + 1, stops + 1];
            for (int a = 0; a <= stops; a++)
                for (int b = 0; b <= stops; b++)
                    legs[a, b] = Math.Abs(a - b) * 1.2 / stops;
            var order = new List<int>();
            var rest = new List<Routes.Both>();
            Routes.BestOrder(legs, order);
            Routes.Way(legs, order, rest);
            Rides.RideTimes times = Routes.Scaled(Rides.FromRoad(1.2 * 182.0), new Routes.Both(rest[0].Up / 1.2, rest[0].Home / 1.2));
            Routes.Both Share(int call) => call >= stops ? default : Routes.Share(rest, call);
            var men = new List<Man>();
            for (int i = 0; i < count; i++)
                men.Add(new Man { Stop = i % stops, Walk = Plan.WalkHours(500.0 * Math.Sqrt(random.NextDouble())), State = 7 });
            var cars = new List<Car>();
            var buses = new List<Fleet.Bus>();
            var ids = new List<int>();
            var people = new Rides.People[stops];
            var homes = new Rides.Home[stops];
            var up = new List<Routes.OnRoad>();
            bool ranUp = false;
            var asks = new HashSet<Man>();
            int nextId = 0, wasStop = -1, wasHill = -1, shownFor = 0;
            var kept = new SkiBusBoard.Kept();
            double shown = -1.0;

            // the people of the route, with the hour that the board has named for the bus at the first stop
            Rides.People All(double hour, int loader)
            {
                Rides.People all = Routes.Combine(people, up);
                all.Named = board && loader >= 0 ? kept.For(hour, cars[loader].Id + 1) : 0.0;
                return all;
            }

            void Look(double now)
            {
                for (int s = 0; s < stops; s++)
                {
                    people[s] = new Rides.People { Seats = seats, Comes = new List<double>(), Part = Share(s).Up };
                    homes[s] = new Rides.Home { Seats = seats };
                }
                foreach (Man m in men)
                {
                    people[m.Stop].Waiting += m.State == 2 ? 1 : 0;
                    people[m.Stop].Coming += m.State == 1 ? 1 : 0;
                    if (m.State == 1)
                        ((List<double>)people[m.Stop].Comes).Add(Math.Max(0.0, m.At - now));
                    people[m.Stop].Asking += m.State == 0 && asks.Contains(m) ? 1 : 0;
                    people[m.Stop].Fetch += m.State == 5 ? 1 : 0;
                    people[m.Stop].Up += m.State == 4 || m.State == 5 || m.State == 6 && m.In.AtEnd && !m.In.Down ? 1 : 0;
                    homes[m.Stop].Skiing += m.State == 4 ? 1 : 0;
                    homes[m.Stop].Waiting += m.State == 5 ? 1 : 0;
                    if (m.State == 5 || m.State == 6 && m.In.AtEnd && !m.In.Down)
                    {
                        homes[m.Stop].Ready++;
                        homes[m.Stop].Longest = Math.Max(homes[m.Stop].Longest, now - m.At);
                    }
                }
                up.Clear();
                foreach (Car c in cars)
                {
                    if (c.AtEnd || c.Down)
                        continue;
                    double to = c.Stands ? 0.0 : Math.Max(0.0, c.Arrives - now);
                    up.Add(new Routes.OnRoad
                    {
                        Next = c.Stands ? c.Call : c.To, Free = seats - c.Up, ToNext = to, Ride = times.Up(now % 24.0),
                        Leaves = c.Stands ? Math.Max(0.0, Routes.CallStand - (now - c.CallSince)) : to + Routes.CallStand,
                    });
                }
            }

            int Fill(double now, Plan.At end, ref int was)
            {
                buses.Clear();
                ids.Clear();
                foreach (Car c in cars)
                {
                    buses.Add(new Fleet.Bus
                    {
                        Where = c.AtEnd ? c.Down ? Plan.At.Stop : Plan.At.Hill : c.Down ? Plan.At.Down : Plan.At.Up, Able = true, HasPlace = true, CanStand = true, Up = c.Up, Home = c.Home,
                        Stood = now - Math.Max(c.Since, c.LoadsSince), Rest = c.AtEnd || !c.Down ? 0.0 : Routes.RestHome(Math.Max(0.0, c.Arrives - now), Share(c.To).Home, times.Down(now % 24.0)),
                    });
                    ids.Add(c.Id);
                }
                int loader = Fleet.Loader(buses, ids, end), id = loader < 0 ? -1 : cars[loader].Id;
                if (loader >= 0 && was >= 0 && was != id)
                    cars[loader].LoadsSince = now;
                was = id;
                return loader;
            }

            void Loads(int i, double now)
            {
                if (i < 0)
                    return;
                Fleet.Bus b = buses[i];
                b.Loads = true;
                b.Stood = now - Math.Max(cars[i].Since, cars[i].LoadsSince);
                buses[i] = b;
            }

            void Leave(Car c, int to, double now)
            {
                double hour = now % 24.0, part = c.Down ? Math.Abs(Share(c.Call).Home - Share(to).Home) : Math.Abs(Share(c.Call).Up - Share(to).Up);
                c.Arrives = now + part * (c.Down ? times.Down(hour) : times.Up(hour)) * (0.85 + 0.3 * random.NextDouble());
                c.To = to;
                c.Stands = c.AtEnd = false;
            }

            int[] GetOff(Car c)
            {
                var off = new int[stops];
                foreach (Man m in men)
                    if (m.In == c && c.Down)
                        off[m.Stop]++;
                return off;
            }

            for (int minute = 0; minute < days * 1440 + 720; minute += step)
            {
                double now = minute / 60.0, hour = now % 24.0;
                bool open = minute < days * 1440;
                if (minute % 1440 == 0)
                {
                    shown -= shown >= 24.0 ? 24.0 : 0.0;
                    ranUp = false;
                    asks.Clear();
                    foreach (Man m in men)
                        if (open && (m.State == 7 || m.State == 8 || m.State == 0))
                        {
                            m.State = 0;
                            m.Wakes = now + 4.2 + 4.8 * random.NextDouble();
                            m.Bed = 21.0 + 4.8 * random.NextDouble();
                        }
                }
                Rides.Day day = Routes.DayOf(Rides.DayOf(open, 9.0, close, times, cars.Count > 0), stops);
                foreach (Man m in men)
                {
                    if (m.State == 1 && now >= m.At)
                        m.State = 2;
                    if (m.State == 4 && now >= m.Until)
                    {
                        m.State = 5;
                        m.At = now;
                    }
                    if (m.State == 5 && now - m.At >= Rides.MostHomeWait)
                    {
                        m.State = 7;
                        own++;
                    }
                }
                // the rides and the calls
                foreach (Car c in cars)
                {
                    if (c.AtEnd)
                        continue;
                    if (!c.Stands)
                    {
                        if (now < c.Arrives)
                            continue;
                        c.Call = c.To;
                        c.Stands = c.Call > 0 && c.Call < stops;
                        c.CallSince = now;
                        c.AtEnd = !c.Stands;
                        c.Since = c.AtEnd ? now : c.Since;
                        foreach (Man m in men)
                        {
                            if (m.In != c || c.Down && m.Stop != c.Call || !c.Down && c.Stands)
                                continue;
                            m.In = null;
                            if (c.Down)
                            {
                                m.State = 7;
                                c.Home--;
                                continue;
                            }
                            c.Up--;
                            m.State = 4;
                            m.Until = now + Math.Max(Rides.LeastSki, Math.Min(2.0 + 5.0 * random.NextDouble(), close - hour));
                            brought[m.Stop]++;
                        }
                    }
                    if (!c.Stands)
                        continue;
                    if (!c.Down)
                        foreach (Man m in men)
                            if (m.State == 2 && m.Stop == c.Call && c.Up < seats)
                            {
                                m.State = 3;
                                m.In = c;
                                c.Up++;
                                late += now - m.At > Plan.MostStopWait ? 1 : 0;
                            }
                    Look(now);
                    if (!Routes.LeavesCall(!c.Down, now - c.CallSince, people[c.Call], c.Up + c.Home, seats, GetOff(c)[c.Call]))
                        continue;
                    Leave(c, c.Down ? Routes.NextDown(c.Call, GetOff(c)) : Routes.NextUp(c.Call, people, seats - c.Up), now);
                }
                // the orders at both ends
                int stop = -1, hill = -1;
                for (int i = 0; i < cars.Count; i++)
                {
                    Car c = cars[i];
                    if (!c.AtEnd)
                        continue;
                    Look(now);
                    stop = Fill(now, Plan.At.Stop, ref wasStop);
                    hill = Fill(now, Plan.At.Hill, ref wasHill);
                    Loads(stop, now);
                    Loads(hill, now);
                    Order o = Fleet.Decide(day, times, hour, ranUp, All(hour, stop), Routes.Combine(homes), buses, i, true, out bool parks);
                    if (parks)
                        c.Since = now;
                    if (board && o == Order.Go && i == stop && c.Up > 0 && kept.For(hour, c.Id + 1) is double said && said > 0.0)
                    {
                        town.Left++;
                        town.Late += hour > said + Rides.LastWait + step / 60.0 ? 1 : 0;
                        town.Early += hour < said - 0.01 && c.Up + All(hour, stop).OnWay < seats && people[0].Waiting + people[0].Coming > 0 ? 1 : 0;
                    }
                    if (o == Order.Remove)
                    {
                        stay += c.Up + c.Home > 0 ? 1000 : 0;
                        cars.RemoveAt(i);
                        break;
                    }
                    if (o != Order.Go)
                        continue;
                    ranUp |= c.Down && day.Runs && hour >= day.Start && hour < day.LastBus;
                    c.Down = !c.Down;
                    c.Since = now;
                    c.LoadsSince = 0.0;
                    Leave(c, c.Down ? Routes.NextDown(stops, GetOff(c)) : Routes.NextUp(0, people, seats - c.Up), now);
                }
                Look(now);
                stop = Fill(now, Plan.At.Stop, ref wasStop);
                hill = Fill(now, Plan.At.Hill, ref wasHill);
                Loads(stop, now);
                Loads(hill, now);
                Rides.People route = All(hour, stop);
                Rides.Home guests = Routes.Combine(homes);
                if (cars.Count < owned && Fleet.Due(day, times, hour, ranUp, route, guests, buses, true))
                {
                    var made = new Car { Id = nextId++, Down = true, Since = now, Call = stops };
                    Leave(made, 0, now);
                    cars.Add(made);
                }
                most = Math.Max(most, cars.Count);
                // who gets on at the ends
                Car first = stop >= 0 ? cars[stop] : null, down = hill >= 0 ? cars[hill] : null;
                bool calls = Fleet.CallsAll(day, times, hour, guests, buses, hill);
                int firstSeats = Fleet.SeatsHere(day, times, hour, route, buses, stop);   // for all who are at the stop now
                foreach (Man m in men)
                {
                    if (m.State == 2 && m.Stop == 0 && first != null && first.AtEnd && first.Up < firstSeats)
                    {
                        m.State = 3;
                        m.In = first;
                        first.Up++;
                        late += now - m.At > Plan.MostStopWait ? 1 : 0;
                    }
                    else if (m.State == 5 && down != null && down.AtEnd && down.Home < seats)
                    {
                        m.State = 6;
                        m.In = down;
                        down.Home++;
                    }
                    else if (calls && m.State == 4)
                        m.Until = Math.Min(m.Until, now + 0.3);
                }
                foreach (Car c in cars)
                    full += c.Up > seats || c.Home > seats ? 1 : 0;
                // who sets out
                Look(now);
                stop = Fill(now, Plan.At.Stop, ref wasStop);
                Loads(stop, now);
                route = All(hour, stop);
                int busy = 0, aboard = 0;
                foreach (Man m in men)
                    busy += m.State >= 1 && m.State <= 5 || m.State == 6 && m.In.AtEnd && !m.In.Down ? 1 : 0;
                foreach (Car c in cars)
                    aboard += c.Up;
                Fleet.Lead lead = Fleet.LeadOf(route, buses, owned, stop, Rides.EveningSeats(times, seats) * owned - busy, Rides.Worth(day, times, hour));
                double since = lead.Bus < 0 ? hour : hour - buses[lead.Bus].Stood, left0 = lead.Bus >= 0 ? buses[lead.Bus].Rest : 0.0;
                Plan.Offer offer = Plan.OfferOf(day, times, hour, lead.Where, since, left0, left0, lead.Seats);
                offer.MoreSeats = lead.MoreSeats;
                if (board)
                {
                    int id = stop < 0 ? 0 : cars[stop].Id + 1;
                    Plan.Offer loads = stop < 0 ? default : Plan.OfferOf(day, times, hour, Plan.At.Stop, hour - buses[stop].Stood, 0.0, 0.0, 0);
                    bool here = stop >= 0 && route.Keeps(hour) || shown > hour;
                    double says = Fleet.NextUp(day, times, hour, ranUp, route, buses, stop, id, lead.Bus, ref offer, ref loads, ref kept).Hour;
                    int its = says >= 0.0 && kept.For(hour, id) > 0.0 ? id : 0;
                    town.Named += its != 0 && its != shownFor ? 1 : 0;
                    town.Later += its != 0 && its == shownFor && here && says > shown + 1e-6 ? 1 : 0;
                    town.Steps += its == 0 && shownFor == 0 && shown > hour && says >= 0.0 && says != shown && Math.Abs(says - shown) < 0.249 ? 1 : 0;
                    shown = says;
                    shownFor = its;
                }
                foreach (Man m in men)
                {
                    Plan.Offer its = Routes.OfferAt(offer, hour, Share(m.Stop));
                    if (m.State == 0 && now >= m.Wakes && minute % 15 == 0)
                    {
                        its.Seats = Math.Max(0, Routes.SeatsAt(offer.Seats, people, m.Stop));
                        BusAnswer a = BusAnswer.NoSeat;
                        int passing = Routes.Passing(people, up, m.Stop, out int left1);
                        if (passing >= 0)
                            a = Plan.Judge(Routes.OfferOf(offer, hour, Share(m.Stop), up[passing].ToNext + (Share(up[passing].Next).Up - Share(m.Stop).Up) * times.Up(hour), left1), hour, m.Walk + town.Told, m.Bed, close, town.Told);
                        bool catches = a == BusAnswer.Planned;
                        if (!catches)
                            a = Plan.Judge(its, hour, m.Walk + town.Told, m.Bed, close, town.Told);
                        if (a == BusAnswer.Early)
                            asks.Add(m);
                        else
                            asks.Remove(m);
                        if (a != BusAnswer.Planned)
                            continue;
                        m.State = 1;
                        m.At = now + m.Walk + town.Way + (town.Slow > 0.0 ? town.Slow * random.NextDouble() : 0.0);
                        offer.Seats -= catches ? 0 : 1;
                        people[m.Stop].Coming++;
                    }
                    else if (m.State == 2 && !its.Runs && now - m.At > 0.2 && !cars.Exists(c => c.Down || c.Call < m.Stop || c.Call == 0))
                    {
                        m.State = 8;
                        left++;
                    }
                }
            }
            foreach (Man m in men)
                stay += m.State >= 1 && m.State <= 6 ? 1 : 0;
        }
    }
}
